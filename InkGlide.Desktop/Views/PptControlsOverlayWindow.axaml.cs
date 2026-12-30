using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using InkGlide.Core.Models;
using InkGlide.Desktop.Controls;
using InkGlide.Platforms.Windows;
using InkGlide.Ppt.Models;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 放映四方位悬浮翻页叠加窗：通过 Win32 WM_NCHITTEST 区域穿透钩子仅拦截四个翻页条矩形，
/// 透明画布区域完全放行至底层批注层或放映窗口，并支持侧栏拖拽调高、长按连翻与缩略图选页。
/// </summary>
public sealed partial class PptControlsOverlayWindow : Window
{
    public const string WindowId = "inkglide.ppt-controls";

    private readonly record struct RectPx(int Left, int Top, int Right, int Bottom);

    private readonly DispatcherTimer _idleFadeTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };
    private readonly TranslateTransform _leftSideTranslate = new(0, 0);
    private readonly TranslateTransform _rightSideTranslate = new(0, 0);
    private readonly PptNavBarControl[] _allBars;
    private readonly Dictionary<int, Bitmap> _thumbnailBitmaps = new();
    private readonly HashSet<int> _requestedThumbs = [];

    private RegionHitTestWindowHook? _regionHitHook;
    private volatile RectPx[] _cachedHitRectsPx = [];
    private string _lastRegionSignature = string.Empty;
    private PptSlideshowState _state = PptSlideshowState.Inactive;
    private long _thumbSessionRevision = -1;
    private int _visibilityGeneration;
    private bool _registeredZeroFlash;
    private double _leftSideOffsetY;
    private double _rightSideOffsetY;

    public event Action? PrevSlideRequested;
    public event Action? NextSlideRequested;
    public event Action<int>? GoToSlideRequested;

    public PptControlsOverlayWindow()
    {
        InitializeComponent();

        LeftBottomBar.Direction = PptNavDirection.LeftBottom;
        RightBottomBar.Direction = PptNavDirection.RightBottom;
        LeftSideBar.Direction = PptNavDirection.LeftSide;
        RightSideBar.Direction = PptNavDirection.RightSide;

        LeftSideBar.RenderTransform = _leftSideTranslate;
        RightSideBar.RenderTransform = _rightSideTranslate;

        _allBars = [LeftBottomBar, RightBottomBar, LeftSideBar, RightSideBar];

        foreach (var bar in _allBars)
        {
            bar.PreviousRequested += () =>
            {
                WakeAllBars();
                PrevSlideRequested?.Invoke();
            };
            bar.NextRequested += () =>
            {
                WakeAllBars();
                NextSlideRequested?.Invoke();
            };
            bar.SlideSelected += page =>
            {
                WakeAllBars();
                CollapseAllPreviews();
                GoToSlideRequested?.Invoke(page);
            };
            bar.UserInteracted += WakeAllBars;
            bar.PreviewExpandedChanged += OnBarPreviewExpandedChanged;
            bar.LayoutUpdated += (_, _) => UpdateCachedHitRectsPx();
        }

        LeftSideBar.SideDragDeltaY += delta => ApplySideDragDelta(isLeft: true, delta);
        RightSideBar.SideDragDeltaY += delta => ApplySideDragDelta(isLeft: false, delta);
        LeftSideBar.SideDragCompleted += PersistSideOffsetsIfEnabled;
        RightSideBar.SideDragCompleted += PersistSideOffsetsIfEnabled;

        _idleFadeTimer.Tick += (_, _) =>
        {
            _idleFadeTimer.Stop();
            if (!App.CurrentApp.SettingsService.Current.PptFlipButtonsIdleFade) return;
            if (HasAnyPreviewExpanded()) return;
            foreach (var bar in _allBars)
            {
                bar.SetIdleDimmed(true);
            }
        };

        Opened += (_, _) =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle != nint.Zero)
            {
                Win32InteropExtensions.SetNoActivateToolWindow(handle);
            }
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (HasAnyPreviewExpanded())
                {
                    CollapseAllPreviews();
                    e.Handled = true;
                }
                else if (App.CurrentApp.PptCoordinator.IsSlideshowActive)
                {
                    App.CurrentApp.PptCoordinator.RequestEndSlideshow();
                    e.Handled = true;
                }
            }
        };

        ActualThemeVariantChanged += (_, _) => ApplySettings(App.CurrentApp.SettingsService.Current);
        LayoutUpdated += (_, _) => UpdateCachedHitRectsPx();

        Closed += async (_, _) =>
        {
            _idleFadeTimer.Stop();
            _regionHitHook?.Dispose();
            _regionHitHook = null;
            ClearThumbnailBitmaps();
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        ApplySettings(App.CurrentApp.SettingsService.Current);
        StretchToPrimaryMonitor();
    }

    public bool HitTestVisibleControlsPx(int screenX, int screenY)
    {
        if (!IsVisible) return false;
        var rects = _cachedHitRectsPx;
        for (var i = 0; i < rects.Length; i++)
        {
            var r = rects[i];
            if (screenX >= r.Left && screenX <= r.Right && screenY >= r.Top && screenY <= r.Bottom)
            {
                return true;
            }
        }
        return false;
    }

    public void UpdateSlideshowState(PptSlideshowState state)
    {
        var sessionChanged = state.ShowSessionRevision != _thumbSessionRevision;
        _state = state;

        if (sessionChanged)
        {
            _thumbSessionRevision = state.ShowSessionRevision;
            ClearThumbnailBitmaps();
            foreach (var bar in _allBars)
            {
                bar.ResetPreviewCache();
            }
        }

        foreach (var bar in _allBars)
        {
            bar.UpdatePage(state.CurrentPosition, state.TotalSlides, state.PresentationName);
        }

        if (state.IsActive)
        {
            ShowZeroFlash();
            if (HasAnyPreviewExpanded())
            {
                RequestThumbnailsNearCurrentSlide();
            }
        }
        else
        {
            HideSlideshowControls();
        }
    }

    public void ApplySettings(InkGlideSettings settings)
    {
        LeftBottomBar.IsVisible = settings.PptShowBottomFlipButtons && settings.PptShowLeftBottomBar;
        RightBottomBar.IsVisible = settings.PptShowBottomFlipButtons && settings.PptShowRightBottomBar;
        LeftSideBar.IsVisible = settings.PptShowMiddleFlipButtons && settings.PptShowLeftSideBar;
        RightSideBar.IsVisible = settings.PptShowMiddleFlipButtons && settings.PptShowRightSideBar;

        var isDarkSurface = settings.PptNavBarDarkBackground || ActualThemeVariant == ThemeVariant.Dark;
        var scale = Math.Clamp(settings.PptFlipButtonsScale, 0.60, 2.00);
        var opacity = Math.Clamp(settings.PptFlipButtonsOpacity, 0.30, 1.00);

        foreach (var bar in _allBars)
        {
            bar.ApplyOptions(
                showPageNumber: settings.PptNavBarShowPageNumber,
                isDarkSurface: isDarkSurface,
                scale: scale,
                collapsedOpacity: opacity,
                enablePageClick: settings.PptLongPressFlipJumpPage,
                enableLongPressContinuous: settings.PptNavBarLongPressContinuousFlip);
        }

        if (settings.PptFlipButtonsRememberPos)
        {
            _leftSideOffsetY = settings.PptLeftSideOffsetY;
            _rightSideOffsetY = settings.PptRightSideOffsetY;
        }
        else
        {
            _leftSideOffsetY = 0;
            _rightSideOffsetY = 0;
        }

        ClampAndApplySideOffsets();
        Dispatcher.UIThread.Post(UpdateCachedHitRectsPx, DispatcherPriority.Render);
    }

    public void ShowZeroFlash()
    {
        var showGen = ++_visibilityGeneration;
        StretchToPrimaryMonitor();
        ApplySettings(App.CurrentApp.SettingsService.Current);

        if (!IsVisible)
        {
            Show();
        }

        Dispatcher.UIThread.Post(async () =>
        {
            if (showGen != _visibilityGeneration || !IsVisible) return;

            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle != nint.Zero)
            {
                Win32InteropExtensions.SetNoActivateToolWindow(handle);
                _regionHitHook ??= new RegionHitTestWindowHook(handle, HitTestVisibleControlsPx);
                if (!_registeredZeroFlash)
                {
                    _registeredZeroFlash = true;
                    await App.CurrentApp.ZOrderManager.RegisterAndShowZeroFlashAsync(
                        WindowId,
                        handle,
                        SuiteWindowRole.SuiteToolbar,
                        isOpaqueFullscreen: false,
                        activate: false);
                }
            }

            if (showGen != _visibilityGeneration || !IsVisible)
            {
                if (handle != nint.Zero)
                {
                    Win32WindowHelper.ShowWindow(handle, Win32WindowHelper.SwHide);
                }
                return;
            }

            UpdateCachedHitRectsPx();
            WakeAllBars();
            App.CurrentApp.WindowCoordinator.RestackAll();
        }, DispatcherPriority.Loaded);
    }

    public async void HideSlideshowControls()
    {
        _visibilityGeneration++;
        _idleFadeTimer.Stop();
        CollapseAllPreviews();
        _cachedHitRectsPx = [];
        App.CurrentApp.PptCoordinator.ClearPendingThumbnailRequests();

        var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (_registeredZeroFlash)
        {
            _registeredZeroFlash = false;
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        }

        Hide();
        if (handle != nint.Zero)
        {
            Win32WindowHelper.ShowWindow(handle, Win32WindowHelper.SwHide);
        }
    }

    private void OnBarPreviewExpandedChanged(object? sender, bool expanded)
    {
        if (expanded && sender is PptNavBarControl activeBar)
        {
            foreach (var bar in _allBars)
            {
                if (!ReferenceEquals(bar, activeBar) && bar.IsPreviewExpanded)
                {
                    bar.IsPreviewExpanded = false;
                }
            }

            foreach (var (slideNum, bmp) in _thumbnailBitmaps)
            {
                activeBar.SetSlideThumbnail(slideNum, bmp);
            }

            RequestThumbnailsNearCurrentSlide();
        }

        WakeAllBars();
        Dispatcher.UIThread.Post(UpdateCachedHitRectsPx, DispatcherPriority.Render);
    }

    private void RequestThumbnailsNearCurrentSlide()
    {
        if (!_state.IsActive || _state.TotalSlides <= 0) return;

        var total = Math.Min(_state.TotalSlides, 120);
        var current = Math.Clamp(_state.CurrentPosition, 1, total);
        var rev = _state.ShowSessionRevision;
        var cacheDir = Path.Combine(App.CurrentApp.Paths.CacheDirectory, "PptThumbs", $"rev_{rev}");

        var order = new List<int>(total) { current };
        for (var offset = 1; offset < total; offset++)
        {
            if (current + offset <= total) order.Add(current + offset);
            if (current - offset >= 1) order.Add(current - offset);
        }

        foreach (var slideNum in order)
        {
            if (!_requestedThumbs.Add(slideNum)) continue;
            var outPath = Path.Combine(cacheDir, $"slide_{slideNum}.png");
            App.CurrentApp.PptCoordinator.RequestSlideThumbnail(
                rev,
                slideNum,
                outPath,
                280,
                158,
                (exportedSlide, filePath) =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (rev != _thumbSessionRevision || !File.Exists(filePath)) return;
                        try
                        {
                            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                            var bmp = new Bitmap(fs);
                            if (_thumbnailBitmaps.TryGetValue(exportedSlide, out var oldBmp))
                            {
                                oldBmp.Dispose();
                            }
                            _thumbnailBitmaps[exportedSlide] = bmp;
                            foreach (var bar in _allBars)
                            {
                                bar.SetSlideThumbnail(exportedSlide, bmp);
                            }
                        }
                        catch
                        {
                            // 忽略损坏或占用中的缩略图文件。
                        }
                    });
                });
        }
    }

    private void ClearThumbnailBitmaps()
    {
        _requestedThumbs.Clear();
        foreach (var bmp in _thumbnailBitmaps.Values)
        {
            bmp.Dispose();
        }
        _thumbnailBitmaps.Clear();
    }

    private void CollapseAllPreviews()
    {
        foreach (var bar in _allBars)
        {
            bar.IsPreviewExpanded = false;
        }
    }

    private bool HasAnyPreviewExpanded() => _allBars.Any(b => b.IsPreviewExpanded);

    private void WakeAllBars()
    {
        foreach (var bar in _allBars)
        {
            bar.SetIdleDimmed(false);
        }

        _idleFadeTimer.Stop();
        if (App.CurrentApp.SettingsService.Current.PptFlipButtonsIdleFade && !HasAnyPreviewExpanded())
        {
            _idleFadeTimer.Start();
        }
    }

    private void ApplySideDragDelta(bool isLeft, double deltaDip)
    {
        if (isLeft)
        {
            _leftSideOffsetY += deltaDip;
        }
        else
        {
            _rightSideOffsetY += deltaDip;
        }
        ClampAndApplySideOffsets();
        UpdateCachedHitRectsPx();
    }

    private void ClampAndApplySideOffsets()
    {
        var maxOffset = Math.Max(120.0, (Height > 100 ? Height : 900.0) * 0.36);
        _leftSideOffsetY = Math.Clamp(_leftSideOffsetY, -maxOffset, maxOffset);
        _rightSideOffsetY = Math.Clamp(_rightSideOffsetY, -maxOffset, maxOffset);
        _leftSideTranslate.Y = _leftSideOffsetY;
        _rightSideTranslate.Y = _rightSideOffsetY;
    }

    private void PersistSideOffsetsIfEnabled()
    {
        var settings = App.CurrentApp.SettingsService.Current;
        if (!settings.PptFlipButtonsRememberPos) return;
        settings.PptLeftSideOffsetY = Math.Round(_leftSideOffsetY, 1);
        settings.PptRightSideOffsetY = Math.Round(_rightSideOffsetY, 1);
        _ = App.CurrentApp.SettingsService.SaveAsync();
    }

    private void UpdateCachedHitRectsPx()
    {
        if (!IsVisible)
        {
            _cachedHitRectsPx = [];
            return;
        }

        var list = new List<RectPx>(4);
        var localRects = new List<(int Left, int Top, int Right, int Bottom)>(4);
        var hwnd = TryGetPlatformHandle()?.Handle ?? nint.Zero;
        Win32WindowHelper.Win32Rect winRect = default;
        var hasWinRect = hwnd != nint.Zero && Win32WindowHelper.GetWindowRect(hwnd, out winRect);

        foreach (var bar in _allBars)
        {
            if (!bar.IsVisible) continue;
            var target = bar.HitTestTarget;
            if (target.Bounds.Width <= 1 || target.Bounds.Height <= 1) continue;

            var topLeft = target.PointToScreen(new Point(0, 0));
            var bottomRight = target.PointToScreen(new Point(target.Bounds.Width, target.Bounds.Height));
            if (bottomRight.X > topLeft.X && bottomRight.Y > topLeft.Y)
            {
                list.Add(new RectPx(topLeft.X - 4, topLeft.Y - 4, bottomRight.X + 4, bottomRight.Y + 4));
                if (hasWinRect)
                {
                    // 为阴影留出适当边界像素，同时保证其余整屏透明区对 PowerPoint/WPS 100% 穿透。
                    localRects.Add((
                        Math.Max(0, topLeft.X - winRect.Left - 14),
                        Math.Max(0, topLeft.Y - winRect.Top - 14),
                        Math.Max(1, bottomRight.X - winRect.Left + 14),
                        Math.Max(1, bottomRight.Y - winRect.Top + 14)));
                }
            }
        }

        _cachedHitRectsPx = list.ToArray();

        if (hasWinRect)
        {
            var sig = string.Join(";", localRects.Select(r => $"{r.Left},{r.Top},{r.Right},{r.Bottom}"));
            if (!string.Equals(sig, _lastRegionSignature, StringComparison.Ordinal))
            {
                _lastRegionSignature = sig;
                Win32WindowHelper.SetWindowRegionRects(hwnd, localRects);
            }
        }
    }

    private void StretchToPrimaryMonitor()
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        Position = new PixelPoint(screen.Bounds.X, screen.Bounds.Y);
        Width = screen.Bounds.Width / screen.Scaling;
        Height = screen.Bounds.Height / screen.Scaling;
    }
}
