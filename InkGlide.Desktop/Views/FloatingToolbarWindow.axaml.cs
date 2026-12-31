using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;
using InkGlide.Desktop.Controls;
using InkGlide.Desktop.Settings;
using InkGlide.Ink.Models;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

public sealed partial class FloatingToolbarWindow : Window
{
    public const string WindowId = "inkglide.floating-toolbar";

    private readonly DispatcherTimer _longPressTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly DispatcherTimer _radialAnimTimer = new() { Interval = TimeSpan.FromMilliseconds(8) };
    private readonly Stopwatch _animClock = Stopwatch.StartNew();
    private readonly Dictionary<string, ClassicTileHandle> _classicTiles = new(StringComparer.Ordinal);
    private readonly List<ClassicSlotNode> _classicMainNodes = [];
    private readonly List<ClassicSlotNode> _classicSeparateNodes = [];
    private readonly Dictionary<string, ClassicSlotNode> _classicNodeByKey = new(StringComparer.Ordinal);
    private readonly List<(string ToolId, Avalonia.Controls.Shapes.Path Slice, TextBlock Icon)> _radialSlotVisuals = [];
    private readonly List<(uint Argb, TextBlock CheckIcon)> _quickColorChecks = [];

    private sealed class ClassicSlotNode
    {
        public required string Key { get; init; }
        public required ToolbarComponentDescriptor Descriptor { get; init; }
        public required Control Control { get; init; }
        public required Thickness NormalMargin { get; init; }
        public required double SlotWidth { get; init; }
        public required TranslateTransform Translate { get; init; }
        public required ScaleTransform Scale { get; init; }
        public bool IsSeparate => Descriptor.SeparateCapsule;
        public bool IsPresent { get; set; }
        public bool IsExiting { get; set; }
        public double LayoutX { get; set; }
        public double FromX { get; set; }
        public double ToX { get; set; }
        public double FromScale { get; set; } = 1.0;
        public double ToScale { get; set; } = 1.0;
        public double FromOpacity { get; set; } = 1.0;
        public double ToOpacity { get; set; } = 1.0;
        public double FadeDelay { get; set; }
        public bool IsEnteringAnim { get; set; }
        public bool IsExitingAnim { get; set; }
        public bool IsMovingAnim { get; set; }
    }

    private sealed class ClassicTileHandle
    {
        public required string Id { get; init; }
        public required Border OuterCell { get; init; }
        public required Border InnerButton { get; init; }
        public Viewbox? VectorIcon { get; init; }
        public TextBlock? GlyphIcon { get; init; }
        public required TextBlock Label { get; init; }
        public bool IsRedEmphasis { get; init; }
        public bool IsSeparateCapsule { get; init; }
        public bool IsHover { get; set; }
    }

    private bool _gripPointerDown;
    private bool _gripDragged;
    private bool _classicDragFromRoot;
    private (int X, int Y) _gripDownCursorPx;
    private double _classicDragStartOffsetDip;
    private int _classicDragStartWinY;

    // 经典模式保持恒定宽度透明窗口，展开/收起与横向拖动只改动内部布局与 RenderTransform，配合 VSync 帧回调避免残影。
    private readonly TranslateTransform _classicBarUserTransform = new(0, 0);
    private readonly TranslateTransform _classicExpandTranslate = new(0, 0);
    private readonly ScaleTransform _classicGripScale = new(1, 1);
    private double _classicUserOffsetDip;
    private double _classicViewportWidthDip = 1280.0;
    private double _classicBarHeightDip = 56.0;
    private double _cachedDpiScale = 1.0;
    private nint _cachedHwnd;

    private double _classicExpandCurrentWidth;
    private double _classicExpandTargetWidth;
    private double _classicTrayCurrentWidth;
    private double _classicTrayFullWidth;
    private double _classicExpandFullWidth;
    private double _classicAnimProgress = 1.0;
    private double _classicAnimDurationSec = 0.30;
    private double _classicAnimStartWidth;
    private double _classicAnimEndWidth;
    private double _classicSeparateStartWidth;
    private double _classicSeparateEndWidth;
    private bool _classicAnimCollapsing;
    private bool _classicExtentAnimActive;
    private bool _classicWidthMorphOnly;
    private bool _classicAnimFirstFrame;
    private bool _classicSlideAnimActive;
    private bool _classicFrameLoopActive;
    private double _classicLastFrameMs;

    private double _classicSlideCurrentX;
    private double _classicSlideVelocityX;
    private double _classicSlideTargetX;
    private double _classicSlideCurrentW;
    private double _classicSlideTargetW;
    private bool _classicSlideHasPos;
    private bool _lastClassicAnnotationMode;

    private RegionHitTestWindowHook? _regionHitHook;
    private ToolFlyoutPopupWindow? _toolFlyoutWindow;
    private bool _isFolded;
    private bool _isRadialExpanded;
    private bool _registeredZeroFlash;
    private bool _isInPptSlideshow;
    private bool _temporarilyForcedClassicForPpt;
    private PixelPoint? _radialOriginBeforeShift;
    private InkGlideSettings _settings;

    private Grid? _radialRingLayer;
    private ScaleTransform? _radialRingScale;
    private Border? _radialCenterBall;
    private ScaleTransform? _radialCenterScale;
    private Control? _radialCenterLogo;
    private TextBlock? _radialCenterCloseIcon;
    private RotateTransform? _radialCloseRotate;
    private Ellipse? _radialStatusDot;
    private double _radialCanvasDip = 280;
    private double _radialBallRadiusDip = 28;
    private double _radialOuterDiscDip = 120;
    private double _radialAnimProgress;
    private double _radialAnimTarget;
    private double _radialAnimLastMs;

    private bool _ballPointerDown;
    private bool _ballNativeDragTriggered;
    private (int X, int Y) _ballDownCursorPx;
    private bool _isBottomEdgeWeakened;
    private bool _isPointerInsideClassicBar;
    private string _lastWindowRegionSig = string.Empty;

    private bool _isHoldingFRandom;
    private bool _quickPickRailActive;
    private DateTimeOffset _holdStartUtc;
    private Point _holdOrigin;
    private int _selectedQuickPickCount = 1;
    private List<int> _quickPickPresets = [1, 2, 3, 4, 5, 6];
    private bool _hasInitializedPlacement;
    private bool _lastEffectiveRadialMode;
    private PixelPoint? _lastRadialCenterScreenPx;

    public bool IsClassicFolded => _isFolded;
    public bool IsEffectiveRadialMode => EffectiveIsRadialMode();

    public nint ActiveFlyoutHwnd =>
        _toolFlyoutWindow is { IsVisible: true }
            ? _toolFlyoutWindow.TryGetPlatformHandle()?.Handle ?? nint.Zero
            : nint.Zero;

    public FloatingToolbarWindow() : this(false)
    {
    }

    public FloatingToolbarWindow(bool startFolded)
    {
        InitializeComponent();
        _isFolded = startFolded;
        _settings = App.CurrentApp.SettingsService.Current;

        ToolbarContentStack.RenderTransform = _classicBarUserTransform;
        ClassicExpandableBody.RenderTransform = _classicExpandTranslate;
        ClassicDragGrip.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        ClassicDragGrip.RenderTransform = _classicGripScale;

        RootHost.PointerMoved += OnRootPointerMoved;
        RootHost.PointerCaptureLost += (_, _) => EndClassicDragIfNeeded();
        ClassicDragGrip.PointerCaptureLost += (_, _) => EndClassicDragIfNeeded();
        PointerEntered += (_, _) =>
        {
            _isPointerInsideClassicBar = true;
            SyncClassicEdgeWeakenOpacity();
        };
        PointerExited += (_, _) =>
        {
            _isPointerInsideClassicBar = false;
            SyncClassicEdgeWeakenOpacity();
        };
        LayoutUpdated += (_, _) => UpdateWindowClickRegion();

        _longPressTimer.Tick += OnLongPressChargeTick;
        _radialAnimTimer.Tick += OnRadialAnimationTick;

        App.CurrentApp.FabricBus.ConnectionStateChanged += _ => Dispatcher.UIThread.Post(UpdateStatusIndicators);
        App.CurrentApp.ActualThemeVariantChanged += (_, _) => Dispatcher.UIThread.Post(RebuildVisualState);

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
                if (_toolFlyoutWindow is { IsVisible: true })
                {
                    CloseSecondaryPopup();
                    e.Handled = true;
                }
                else if (_isInPptSlideshow)
                {
                    App.CurrentApp.PptCoordinator.RequestEndSlideshow();
                    e.Handled = true;
                }
            }
        };

        Closed += async (_, _) =>
        {
            _longPressTimer.Stop();
            _radialAnimTimer.Stop();
            _classicExtentAnimActive = false;
            _classicSlideAnimActive = false;
            _classicFrameLoopActive = false;
            _toolFlyoutWindow?.Close();
            _toolFlyoutWindow = null;
            _regionHitHook?.Dispose();
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        ApplySettings(_settings);
        PositionToConfiguredPlacement();
        _lastEffectiveRadialMode = EffectiveIsRadialMode();
        _hasInitializedPlacement = true;
    }

    public void SuspendForFullscreenScene()
    {
        CloseSecondaryPopup();
        DismissQuickPickRail();
        if (IsVisible)
        {
            Hide();
        }
    }

    public void ResumeFromFullscreenScene()
    {
        if (!IsVisible)
        {
            ShowZeroFlash();
        }
        else
        {
            App.CurrentApp.WindowCoordinator.RestackAll();
        }
    }

    public void ShowZeroFlash()
    {
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        Dispatcher.UIThread.Post(async () =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle != nint.Zero)
            {
                _cachedHwnd = handle;
                Win32InteropExtensions.SetNoActivateToolWindow(handle);
                _regionHitHook ??= new RegionHitTestWindowHook(handle, HitTestToolbarScreenPx);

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

            if (!EffectiveIsRadialMode())
            {
                ConfigureClassicViewportBounds();
            }

            Opacity = EffectiveIsRadialMode() && !_isRadialExpanded
                ? _settings.RadialIdleOpacity
                : GetClassicTargetOpacity();
            UpdateWindowClickRegion();
            App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();
        }, DispatcherPriority.Loaded);
    }

    private double GetClassicTargetOpacity() =>
        !EffectiveIsRadialMode() &&
        _isInPptSlideshow &&
        _isBottomEdgeWeakened &&
        !_isPointerInsideClassicBar &&
        !_gripPointerDown &&
        string.Equals(GetActiveDesktopToolId(), "select", StringComparison.OrdinalIgnoreCase)
            ? Math.Min(_settings.ToolbarOpacity, 0.48)
            : _settings.ToolbarOpacity;

    private static int GetMaxClassicWindowY(PixelRect wa, int winHpx, double dpi) =>
        Math.Max(wa.Y + 4, wa.Bottom - winHpx + (int)Math.Round(4.0 * dpi));

    private void SyncClassicEdgeWeakenOpacity()
    {
        if (EffectiveIsRadialMode() || !IsVisible) return;
        Opacity = GetClassicTargetOpacity();
    }

    private void UpdateBottomEdgeWeakenState()
    {
        if (EffectiveIsRadialMode() || !_isInPptSlideshow)
        {
            _isBottomEdgeWeakened = false;
            SyncClassicEdgeWeakenOpacity();
            return;
        }

        var screen = Screens.Primary;
        if (screen is null) return;
        var wa = GetEffectiveScreenArea(screen);
        var dpi = Math.Max(0.5, screen.Scaling);
        var winHpx = (int)Math.Ceiling((!double.IsNaN(Height) && Height > 20 ? Height : _classicBarHeightDip + 20.0) * dpi);
        var barBottomPx = Position.Y + winHpx - (int)Math.Round(8.0 * dpi);
        // 停靠在屏幕最底缘时于鼠标空闲态轻柔淡化，悬停、上拉或切入书写立即恢复清晰，且始终保持整条栏完整在屏内。
        _isBottomEdgeWeakened = barBottomPx >= wa.Bottom - (int)Math.Round(10.0 * dpi);
        SyncClassicEdgeWeakenOpacity();
    }

    private void UpdateWindowClickRegion()
    {
        if (!IsVisible) return;
        var hwnd = _cachedHwnd != nint.Zero ? _cachedHwnd : TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (hwnd == nint.Zero || !Win32WindowHelper.GetWindowRect(hwnd, out var winRect)) return;

        var winW = Math.Max(1, winRect.Right - winRect.Left);
        var winH = Math.Max(1, winRect.Bottom - winRect.Top);
        var dpi = Math.Max(0.5, _cachedDpiScale);
        var rects = new List<(int Left, int Top, int Right, int Bottom)>(2);

        if (EffectiveIsRadialMode())
        {
            if (QuickPickRailPanel.IsVisible)
            {
                rects.Add((0, 0, winW, winH));
            }
            else
            {
                // 窗口裁剪区域须完整包住外盘/圆球的柔和阴影衰减区，避免边缘出现一刀切硬边；
                // 真实指针点击穿透仍由 HitTestToolbarScreenPx 按紧凑圆形半径精准裁决。
                var rDip = (_isRadialExpanded || _radialAnimProgress > 0.08)
                    ? _radialOuterDiscDip + 46.0
                    : _radialBallRadiusDip + 28.0;
                var rPx = (int)Math.Ceiling(rDip * dpi);
                var cx = winW / 2;
                var cy = winH / 2;
                rects.Add((Math.Max(0, cx - rPx), Math.Max(0, cy - rPx), Math.Min(winW, cx + rPx), Math.Min(winH, cy + rPx)));
            }
        }
        else
        {
            var centerX = winW * 0.5 + _classicBarUserTransform.X * dpi;
            var expandW = ClassicExpandClipHost.IsVisible
                ? (_classicWidthMorphOnly
                    ? _classicExpandCurrentWidth
                    : double.IsInfinity(ClassicExpandClipHost.MaxWidth) ? _classicExpandFullWidth : Math.Max(0.0, ClassicExpandClipHost.MaxWidth)) + ClassicExpandClipHost.Margin.Left
                : 0.0;
            var totalBarW = _classicBarHeightDip + expandW;
            if (!_classicExtentAnimActive && ClassicBarPanel.Bounds.Width > 10.0)
            {
                totalBarW = Math.Max(totalBarW, ClassicBarPanel.Bounds.Width);
            }

            var halfBarWpx = (int)Math.Ceiling(totalBarW * 0.5 * dpi) + 14;
            var barBottom = Math.Min(winH, winH - (int)Math.Round(4.0 * dpi) + 12);
            var barTop = Math.Max(0, barBottom - (int)Math.Ceiling(_classicBarHeightDip * dpi) - 22);
            var left = Math.Max(0, (int)Math.Floor(centerX) - halfBarWpx);
            var right = Math.Min(winW, (int)Math.Ceiling(centerX) + halfBarWpx);
            if (right > left && barBottom > barTop)
            {
                rects.Add((left, barTop, right, barBottom));
            }

            if (QuickPickRailPanel.IsVisible)
            {
                var halfRail = (int)Math.Ceiling(76.0 * dpi);
                rects.Add((Math.Max(0, (int)Math.Floor(centerX) - halfRail), 0, Math.Min(winW, (int)Math.Ceiling(centerX) + halfRail), Math.Max(1, barTop)));
            }
        }

        var sig = string.Join(";", rects.Select(r => $"{r.Left},{r.Top},{r.Right},{r.Bottom}"));
        if (!string.Equals(sig, _lastWindowRegionSig, StringComparison.Ordinal))
        {
            _lastWindowRegionSig = sig;
            Win32WindowHelper.SetWindowRegionRects(hwnd, rects);
        }
    }

    public bool IsScreenPointInsideInteractiveArea(int xPx, int yPx) =>
        IsVisible && HitTestToolbarScreenPx(xPx, yPx);

    // 在 WM_NCHITTEST 中直接用窗口矩形与缓存尺寸计算命中区域，避免在 WndProc 回调里触发 Avalonia 布局重入。
    private bool HitTestToolbarScreenPx(int xPx, int yPx)
    {
        if (_cachedHwnd == nint.Zero || !Win32WindowHelper.GetWindowRect(_cachedHwnd, out var winRect))
        {
            return true;
        }

        if (EffectiveIsRadialMode())
        {
            if (QuickPickRailPanel.IsVisible)
            {
                return true;
            }

            var activeRadiusDip = (_isRadialExpanded || _radialAnimProgress > 0.08)
                ? _radialOuterDiscDip + 6.0
                : _radialBallRadiusDip + 8.0;
            var radiusPx = activeRadiusDip * _cachedDpiScale;
            var cx = (winRect.Left + winRect.Right) * 0.5;
            var cy = (winRect.Top + winRect.Bottom) * 0.5;
            var dx = xPx - cx;
            var dy = yPx - cy;
            return dx * dx + dy * dy <= radiusPx * radiusPx;
        }

        var dpi = _cachedDpiScale;
        var centerX = (winRect.Left + winRect.Right) * 0.5 + _classicBarUserTransform.X * dpi;
        var expandW = ClassicExpandClipHost.IsVisible
            ? (_classicWidthMorphOnly
                ? _classicExpandCurrentWidth
                : double.IsInfinity(ClassicExpandClipHost.MaxWidth) ? _classicExpandFullWidth : Math.Max(0.0, ClassicExpandClipHost.MaxWidth)) + ClassicExpandClipHost.Margin.Left
            : 0.0;
        var totalBarW = _classicBarHeightDip + expandW;
        if (!_classicExtentAnimActive && ClassicBarPanel.Bounds.Width > 10.0)
        {
            totalBarW = Math.Max(totalBarW, ClassicBarPanel.Bounds.Width);
        }
        var halfBarWpx = totalBarW * 0.5 * dpi + 6.0;
        var barBottomPx = winRect.Bottom - 8.0 * dpi + 4.0;
        var barTopPx = barBottomPx - _classicBarHeightDip * dpi - 8.0;

        if (xPx >= centerX - halfBarWpx && xPx <= centerX + halfBarWpx &&
            yPx >= barTopPx && yPx <= barBottomPx)
        {
            return true;
        }

        if (QuickPickRailPanel.IsVisible)
        {
            var halfRailPx = 68.0 * dpi;
            if (xPx >= centerX - halfRailPx && xPx <= centerX + halfRailPx &&
                yPx >= winRect.Top && yPx <= barTopPx)
            {
                return true;
            }
        }

        return false;
    }

    public void ToggleClassicFoldOrRadial()
    {
        if (EffectiveIsRadialMode())
        {
            if (_isRadialExpanded) CollapseRadialBall();
            else ExpandRadialBall();
        }
        else
        {
            SetFolded(!_isFolded, triggeredByUserExpand: _isFolded);
        }
    }

    public void SetFolded(bool folded, bool triggeredByUserExpand = false)
    {
        var wasFolded = _isFolded;
        _isFolded = folded;
        CloseSecondaryPopup();

        if (folded)
        {
            if (_isRadialExpanded) CollapseRadialBall();
            DismissQuickPickRail();
        }
        else if (wasFolded && triggeredByUserExpand && _isInPptSlideshow && _settings.PptAutoEnterPenOnExpand)
        {
            App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Pen);
        }

        if (!EffectiveIsRadialMode())
        {
            AnimateClassicFoldState(folded);
        }
        else
        {
            RebuildVisualState();
        }
    }

    public void SetPptSlideshowActive(bool active)
    {
        var wasRadial = EffectiveIsRadialMode();
        _isInPptSlideshow = active;
        if (active)
        {
            if (_settings.ToolbarMode == ToolbarMode.RadialBall && !_settings.RadialKeepInPptSlideshow)
            {
                _temporarilyForcedClassicForPpt = true;
                if (_isRadialExpanded) CollapseRadialBall();
            }
            else
            {
                _temporarilyForcedClassicForPpt = false;
            }

            if (_settings.PptAutoDockToolbarOnSlideshow && !EffectiveIsRadialMode())
            {
                PositionToBottomCenter();
            }
        }
        else
        {
            _temporarilyForcedClassicForPpt = false;
            _isBottomEdgeWeakened = false;
            SyncClassicEdgeWeakenOpacity();
            Dispatcher.UIThread.Post(ApplyPostDragSnapAndIslandAvoidance, DispatcherPriority.Render);
        }

        UpdateStatusIndicators();
        if (!wasRadial && !EffectiveIsRadialMode() && _classicMainNodes.Count > 0 && !_isFolded)
        {
            SyncClassicVisibility(animate: true);
        }
        else
        {
            RebuildVisualState();
        }
    }

    public void HandleAutoCollapseTrigger(bool isDrawing, bool isErasing)
    {
        var mode = isDrawing ? _settings.AutoCollapseOnDraw
            : isErasing ? _settings.AutoCollapseOnErase
            : ToolbarAutoCollapseMode.Off;

        if (mode == ToolbarAutoCollapseMode.Off) return;
        if (mode == ToolbarAutoCollapseMode.NonBottom && _settings.StartupPlacement == ToolbarPlacement.BottomCenter)
        {
            return;
        }

        CloseSecondaryPopup();
        if (EffectiveIsRadialMode() && _isRadialExpanded)
        {
            CollapseRadialBall();
        }
        else if (!EffectiveIsRadialMode() && !_isFolded)
        {
            SetFolded(true);
        }
    }

    public void RefreshActiveToolVisuals()
    {
        var activeId = GetActiveDesktopToolId();
        SyncClassicEdgeWeakenOpacity();

        if (EffectiveIsRadialMode())
        {
            var isDark = ActualThemeVariant == ThemeVariant.Dark;
            var normalIcon = new SolidColorBrush(isDark ? Color.Parse("#FFF3F3F3") : Color.Parse("#FF1C1C1C"));
            var activeSliceFill = CreateActivePizzaSliceBrush();
            foreach (var (toolId, slice, icon) in _radialSlotVisuals)
            {
                var active = string.Equals(toolId, activeId, StringComparison.OrdinalIgnoreCase);
                slice.Fill = active ? activeSliceFill : Brushes.Transparent;
                icon.Foreground = active ? Brushes.White : normalIcon;
            }
            return;
        }

        var session = App.CurrentApp.DesktopAnnotationSession;
        var isAnnotationMode = session.ActiveTool != CanvasWorkTool.Select;
        if (isAnnotationMode != _lastClassicAnnotationMode)
        {
            _lastClassicAnnotationMode = isAnnotationMode;
            if (!_isFolded && _classicMainNodes.Count > 0)
            {
                SyncClassicVisibility(animate: true);
            }
            else if (_classicMainNodes.Count > 0)
            {
                SyncClassicVisibility(animate: false);
            }
        }

        var normalFg = ResolveClassicPrimaryBrush();
        var iconFg = ResolveClassicIconBrush();
        var redBrush = ResolveClassicRedBrush();
        var selectedIconBrush = new SolidColorBrush(Color.Parse("#FF2563EB"));
        var isScreenFrozen = App.CurrentApp.IsScreenFrozen;
        var liveSettings = App.CurrentApp.SettingsService.Current;
        var anyGestureActive = liveSettings.MultiTouchWriteEnabled ||
                               liveSettings.TwoFingerTranslateEnabled ||
                               liveSettings.TwoFingerZoomEnabled ||
                               liveSettings.TwoFingerRotateEnabled;

        ClassicTileHandle? activeTile = null;
        foreach (var (id, tile) in _classicTiles)
        {
            var isSelected = string.Equals(id, activeId, StringComparison.OrdinalIgnoreCase);
            var isFreezeLit = isScreenFrozen && string.Equals(id, "freeze", StringComparison.OrdinalIgnoreCase);
            var isGestureTile = string.Equals(id, "gesture", StringComparison.OrdinalIgnoreCase);
            var isGestureLit = anyGestureActive && isGestureTile;
            if (isSelected && !tile.IsSeparateCapsule) activeTile = tile;

            var iconBrush = tile.IsRedEmphasis
                ? redBrush
                : (isSelected || isFreezeLit || isGestureLit) ? selectedIconBrush : iconFg;
            if (tile.VectorIcon is not null)
            {
                if (isGestureTile)
                {
                    BoardVectorIcons.SetGestureIconState(tile.VectorIcon, anyGestureActive, iconBrush);
                }
                else
                {
                    BoardVectorIcons.SetIconFill(tile.VectorIcon, iconBrush);
                }
            }
            if (tile.GlyphIcon is not null) tile.GlyphIcon.Foreground = iconBrush;
            tile.Label.Foreground = tile.IsRedEmphasis
                ? redBrush
                : isFreezeLit ? selectedIconBrush : normalFg;
            UpdateClassicTileHoverBg(tile, isFreezeLit);
        }

        foreach (var (argb, checkIcon) in _quickColorChecks)
        {
            checkIcon.IsVisible = session.ActiveColorArgb == argb;
        }

        UpdateClassicSlidingIndicator(activeTile);
    }

    private void UpdateClassicTileHoverBg(ClassicTileHandle tile, bool forceHighlight = false)
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var isFreezeActive = forceHighlight ||
                             (string.Equals(tile.Id, "freeze", StringComparison.OrdinalIgnoreCase) && App.CurrentApp.IsScreenFrozen);
        if (isFreezeActive)
        {
            tile.InnerButton.Background = new SolidColorBrush(isDark ? Color.Parse("#383B82F6") : Color.Parse("#2E2563EB"));
            return;
        }

        tile.InnerButton.Background = tile.IsHover
            ? new SolidColorBrush(isDark ? Color.Parse("#2266CCFF") : Color.Parse("#222563EB"))
            : Brushes.Transparent;
    }

    private void UpdateClassicSlidingIndicator(ClassicTileHandle? activeTile)
    {
        if (activeTile is null)
        {
            ClassicSelectionHighlight.IsVisible = false;
            ClassicSelectionIndicator.IsVisible = false;
            _classicSlideHasPos = false;
            return;
        }

        ClassicSelectionHighlight.Background = new SolidColorBrush(Color.Parse("#303B82F6"));
        ClassicSelectionIndicator.Background = new SolidColorBrush(Color.Parse("#FF2563EB"));

        Dispatcher.UIThread.Post(() =>
        {
            double targetX;
            double targetW;
            double innerTop;
            double innerH;
            var scale = Math.Clamp(_settings.ToolbarScale, 0.80, 1.45);

            if (_classicNodeByKey.TryGetValue(activeTile.Id, out var activeNode) && activeNode.IsPresent)
            {
                targetX = activeNode.LayoutX;
                targetW = activeNode.SlotWidth;
                innerTop = Math.Round(4.0 * scale);
                innerH = Math.Round(43.0 * scale);
            }
            else
            {
                var innerPt = activeTile.InnerButton.TranslatePoint(new Point(0, 0), ClassicBarContentGrid);
                if (!innerPt.HasValue) return;
                targetX = innerPt.Value.X;
                targetW = activeTile.InnerButton.Bounds.Width > 4 ? activeTile.InnerButton.Bounds.Width : activeTile.InnerButton.Width;
                innerTop = innerPt.Value.Y;
                innerH = activeTile.InnerButton.Bounds.Height > 4 ? activeTile.InnerButton.Bounds.Height : activeTile.InnerButton.Height;
            }

            ClassicSelectionHighlight.Height = innerH;
            Canvas.SetTop(ClassicSelectionHighlight, innerTop);
            Canvas.SetTop(ClassicSelectionIndicator, innerTop + innerH + 2.0);

            _classicSlideTargetX = targetX;
            _classicSlideTargetW = targetW;

            if (!_classicSlideHasPos || !_settings.AnimationsEnabled)
            {
                _classicSlideCurrentX = targetX;
                _classicSlideCurrentW = targetW;
                _classicSlideVelocityX = 0;
                _classicSlideHasPos = true;
                _classicSlideAnimActive = false;
                ApplyClassicSlideGeometry();
            }
            else
            {
                _classicSlideAnimActive = true;
                EnsureClassicFrameLoopRunning();
            }

            ClassicSelectionHighlight.IsVisible = true;
            ClassicSelectionIndicator.IsVisible = true;
        }, DispatcherPriority.Loaded);
    }

    private static double EaseOutBack(double t, double back)
    {
        var s = Math.Clamp(t, 0.0, 1.0) - 1.0;
        return 1.0 + (back + 1.0) * s * s * s + back * s * s;
    }

    private static double EaseInBack(double t, double back)
    {
        var p = Math.Clamp(t, 0.0, 1.0);
        return (back + 1.0) * p * p * p - back * p * p;
    }

    private static double EaseOutSine(double t)
    {
        var p = Math.Clamp(t, 0.0, 1.0);
        return Math.Sin(p * Math.PI * 0.5);
    }

    private static double EaseInSine(double t)
    {
        var p = Math.Clamp(t, 0.0, 1.0);
        return 1.0 - Math.Cos(p * Math.PI * 0.5);
    }

    private static double EaseInOutSine(double t)
    {
        var p = Math.Clamp(t, 0.0, 1.0);
        return 0.5 * (1.0 - Math.Cos(p * Math.PI));
    }

    private void EnsureClassicFrameLoopRunning()
    {
        if (!_classicExtentAnimActive && !_classicSlideAnimActive) return;
        if (_classicFrameLoopActive) return;
        _classicFrameLoopActive = true;
        _classicLastFrameMs = _animClock.Elapsed.TotalMilliseconds;
        RequestAnimationFrame(OnClassicAnimationFrame);
    }

    private void OnClassicAnimationFrame(TimeSpan _)
    {
        if (!_classicFrameLoopActive || !IsVisible)
        {
            _classicFrameLoopActive = false;
            return;
        }

        var nowMs = _animClock.Elapsed.TotalMilliseconds;
        double dt;
        if (_classicAnimFirstFrame)
        {
            _classicAnimFirstFrame = false;
            dt = Math.Clamp((nowMs - _classicLastFrameMs) / 1000.0, 0.004, 0.016);
        }
        else
        {
            dt = Math.Clamp((nowMs - _classicLastFrameMs) / 1000.0, 0.001, 0.033);
        }
        _classicLastFrameMs = nowMs;

        if (_classicExtentAnimActive)
        {
            AdvanceClassicExtentAnimation(dt);
        }

        if (_classicSlideAnimActive)
        {
            AdvanceClassicSlideSpring(dt);
        }

        if (_classicExtentAnimActive || _classicSlideAnimActive)
        {
            RequestAnimationFrame(OnClassicAnimationFrame);
        }
        else
        {
            _classicFrameLoopActive = false;
        }
    }

    private void AdvanceClassicSlideSpring(double dt)
    {
        // 半隐式欧拉分步推进欠阻尼弹簧，保证指示条在任意刷新率下过冲手感一致。
        const double omega = 32.0;
        const double zeta = 0.74;
        const double k = omega * omega;
        const double c = 2.0 * zeta * omega;

        var steps = Math.Max(1, (int)Math.Ceiling(dt / (1.0 / 240.0)));
        var subDt = dt / steps;
        for (var i = 0; i < steps; i++)
        {
            var displacement = _classicSlideCurrentX - _classicSlideTargetX;
            var accel = -k * displacement - c * _classicSlideVelocityX;
            _classicSlideVelocityX += accel * subDt;
            _classicSlideCurrentX += _classicSlideVelocityX * subDt;
        }

        var wAlpha = 1.0 - Math.Exp(-24.0 * dt);
        _classicSlideCurrentW += (_classicSlideTargetW - _classicSlideCurrentW) * wAlpha;

        if (Math.Abs(_classicSlideCurrentX - _classicSlideTargetX) < 0.25 &&
            Math.Abs(_classicSlideVelocityX) < 4.0 &&
            Math.Abs(_classicSlideCurrentW - _classicSlideTargetW) < 0.25)
        {
            _classicSlideCurrentX = _classicSlideTargetX;
            _classicSlideCurrentW = _classicSlideTargetW;
            _classicSlideVelocityX = 0;
            _classicSlideAnimActive = false;
            ApplyClassicSlideGeometry();
            return;
        }

        ApplyClassicSlideGeometry();
    }

    private double MeasureClassicTrayWidth()
    {
        ClassicBarTray.Width = double.NaN;
        ClassicBarTray.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Max(48.0, Math.Ceiling(ClassicBarTray.DesiredSize.Width));
    }

    private double MeasureClassicExpandableWidth()
    {
        ClassicBarTray.Width = double.NaN;
        ClassicExpandableBody.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Max(48.0, Math.Ceiling(ClassicExpandableBody.DesiredSize.Width));
    }

    private double ClampClassicOffsetDip(double desiredOffsetDip, double? overrideExpandWidthDip = null)
    {
        var expandW = overrideExpandWidthDip ?? (ClassicExpandClipHost.IsVisible
            ? (double.IsInfinity(ClassicExpandClipHost.MaxWidth) ? _classicExpandFullWidth : Math.Max(0.0, ClassicExpandClipHost.MaxWidth)) + ClassicExpandClipHost.Margin.Left
            : 0.0);
        var totalBarW = _classicBarHeightDip + expandW;
        var maxOffset = Math.Max(0.0, (_classicViewportWidthDip - totalBarW) * 0.5 - 8.0);
        return Math.Clamp(desiredOffsetDip, -maxOffset, maxOffset);
    }

    private PixelRect GetEffectiveScreenArea(Avalonia.Platform.Screen screen) =>
        _isInPptSlideshow ? screen.Bounds : screen.WorkingArea;

    private void ConfigureClassicViewportBounds()
    {
        var screen = Screens.Primary;
        if (screen is null) return;

        var wa = GetEffectiveScreenArea(screen);
        var dpi = Math.Max(0.5, screen.Scaling);
        _cachedDpiScale = dpi;

        if (EffectiveIsRadialMode())
        {
            _classicBarUserTransform.X = 0;
            if (SizeToContent != SizeToContent.WidthAndHeight)
            {
                SizeToContent = SizeToContent.WidthAndHeight;
                Width = double.NaN;
                Height = double.NaN;
            }
            return;
        }

        var railExtraH = QuickPickRailPanel.IsVisible ? 260.0 : 0.0;
        var targetW = Math.Max(640.0, wa.Width / dpi);
        var targetH = Math.Ceiling(_classicBarHeightDip + 20.0 + railExtraH);

        var hasExistingHeight = !double.IsNaN(Height) && Height > 20.0 && SizeToContent == SizeToContent.Manual;
        var oldBottomPx = hasExistingHeight
            ? Position.Y + (int)Math.Round(Height * dpi)
            : wa.Bottom - (int)Math.Round(22.0 * dpi);

        _classicViewportWidthDip = targetW;
        if (SizeToContent != SizeToContent.Manual)
        {
            SizeToContent = SizeToContent.Manual;
        }
        if (Math.Abs(Width - targetW) > 0.5) Width = targetW;
        if (Math.Abs(Height - targetH) > 0.5) Height = targetH;

        var targetHpx = (int)Math.Ceiling(targetH * dpi);
        var maxBottomY = GetMaxClassicWindowY(wa, targetHpx, dpi);
        var nextY = Math.Clamp(oldBottomPx - targetHpx, wa.Y + 4, maxBottomY);
        if (Position.X != wa.X || Math.Abs(Position.Y - nextY) > 1)
        {
            Position = new PixelPoint(wa.X, nextY);
        }

        _classicBarUserTransform.X = ClampClassicOffsetDip(_classicUserOffsetDip);
        UpdateBottomEdgeWeakenState();
        UpdateWindowClickRegion();
    }

    private const double ClassicTrayChromeExtraWidth = 10.0;
    private const double ClassicGroupAnimDurationSec = 0.40;
    private const double ClassicGroupBackOvershoot = 1.10;
    private const double ClassicItemStartScale = 0.82;

    private static Thickness ZeroFootprintMargin(Thickness normal, double slotWidth) =>
        new(normal.Left, normal.Top, normal.Right - slotWidth, normal.Bottom);

    private void FinishClassicMorphNodes()
    {
        foreach (var node in _classicMainNodes.Concat(_classicSeparateNodes))
        {
            node.IsEnteringAnim = false;
            node.IsExitingAnim = false;
            node.IsMovingAnim = false;
            node.Translate.X = 0;
            node.Scale.ScaleX = 1.0;
            node.Scale.ScaleY = 1.0;
            node.Control.Opacity = 1.0;
            node.Control.Margin = node.NormalMargin;
            node.Control.IsHitTestVisible = true;
            if (node.IsExiting || !node.IsPresent)
            {
                node.IsExiting = false;
                node.Control.IsVisible = false;
                node.Control.ZIndex = 0;
            }
        }
        ClassicSeparateCapsulesHost.Width = double.NaN;
        ClassicSeparateCapsulesHost.IsVisible = _classicSeparateNodes.Any(n => n.IsPresent);
    }

    private void AnimateClassicFoldState(bool folded)
    {
        FinishClassicMorphNodes();
        ClassicBarTray.Width = double.NaN;
        _classicWidthMorphOnly = false;

        if (!folded)
        {
            ClassicExpandClipHost.IsVisible = true;
            ClassicExpandClipHost.MaxWidth = double.PositiveInfinity;
            if (_classicMainNodes.Count == 0)
            {
                BuildPersistentClassicBar();
            }
            else
            {
                SyncClassicVisibility(animate: false);
            }
            RefreshActiveToolVisuals();
        }

        _classicTrayFullWidth = ComputePresentTrayWidth();
        _classicTrayCurrentWidth = _classicTrayFullWidth;
        _classicExpandFullWidth = _classicTrayFullWidth + ComputePresentSeparateWidth();
        var startWidth = _classicExtentAnimActive
            ? _classicExpandCurrentWidth
            : (folded ? _classicExpandFullWidth : 0.0);
        var endWidth = folded ? 0.0 : _classicExpandFullWidth;

        _classicAnimStartWidth = startWidth;
        _classicAnimEndWidth = endWidth;
        _classicExpandTargetWidth = endWidth;
        _classicAnimCollapsing = folded;

        if (!_settings.AnimationsEnabled)
        {
            _classicExtentAnimActive = false;
            _classicExpandCurrentWidth = endWidth;
            _classicGripScale.ScaleX = 1.0;
            _classicGripScale.ScaleY = 1.0;
            ClassicExpandClipHost.IsVisible = !folded;
            ClassicExpandClipHost.MaxWidth = double.PositiveInfinity;
            ClassicExpandClipHost.Margin = new Thickness(folded ? 0 : 3, 0, 0, 0);
            _classicExpandTranslate.X = 0;
            ClassicExpandableBody.Opacity = 1.0;
            _classicBarUserTransform.X = ClampClassicOffsetDip(_classicUserOffsetDip);
            return;
        }

        _classicAnimProgress = 0.0;
        _classicAnimDurationSec = folded ? 0.30 : 0.36;
        _classicAnimFirstFrame = true;
        _classicExpandCurrentWidth = startWidth;
        _classicExtentAnimActive = true;
        ApplyClassicFoldOvershootFrame();
        EnsureClassicFrameLoopRunning();
    }

    private double ComputePresentTrayWidth()
    {
        var contentW = 0.0;
        foreach (var node in _classicMainNodes)
        {
            if (node.IsPresent) contentW += node.SlotWidth;
        }
        return Math.Max(48.0, Math.Ceiling(contentW + ClassicTrayChromeExtraWidth));
    }

    private double ComputePresentSeparateWidth()
    {
        var count = 0;
        var sumW = 0.0;
        foreach (var node in _classicSeparateNodes)
        {
            if (node.IsPresent)
            {
                sumW += node.SlotWidth;
                count++;
            }
        }
        if (count == 0) return 0.0;
        return sumW + count * 3.0;
    }

    private bool[] ComputeDesiredMainPresence(bool isAnnotationMode)
    {
        var desired = new bool[_classicMainNodes.Count];
        for (var i = 0; i < _classicMainNodes.Count; i++)
        {
            var desc = _classicMainNodes[i].Descriptor;
            if (desc.DefaultScope == ToolbarComponentScope.AnnotationOnly && !isAnnotationMode)
            {
                desired[i] = false;
            }
            else if (desc.DefaultScope == ToolbarComponentScope.PptOnly && !_isInPptSlideshow)
            {
                desired[i] = false;
            }
            else
            {
                desired[i] = true;
            }
        }

        // 过滤首尾以及相邻重复分割线。
        var seenVisibleNonSep = false;
        var lastVisibleWasSep = false;
        for (var i = 0; i < _classicMainNodes.Count; i++)
        {
            if (!desired[i]) continue;
            var isSep = string.Equals(_classicMainNodes[i].Descriptor.Id, "separator", StringComparison.OrdinalIgnoreCase);
            if (isSep)
            {
                if (!seenVisibleNonSep || lastVisibleWasSep)
                {
                    desired[i] = false;
                    continue;
                }
                lastVisibleWasSep = true;
            }
            else
            {
                seenVisibleNonSep = true;
                lastVisibleWasSep = false;
            }
        }

        for (var i = _classicMainNodes.Count - 1; i >= 0; i--)
        {
            if (!desired[i]) continue;
            if (string.Equals(_classicMainNodes[i].Descriptor.Id, "separator", StringComparison.OrdinalIgnoreCase))
            {
                desired[i] = false;
            }
            else
            {
                break;
            }
        }

        return desired;
    }

    private void SyncClassicVisibility(bool animate)
    {
        if (_classicMainNodes.Count == 0) return;

        var session = App.CurrentApp.DesktopAnnotationSession;
        var isAnnotationMode = session.ActiveTool != CanvasWorkTool.Select;
        _lastClassicAnnotationMode = isAnnotationMode;

        var startTrayW = _classicExtentAnimActive && _classicTrayCurrentWidth > 10.0
            ? _classicTrayCurrentWidth
            : ClassicBarTray.Bounds.Width > 10.0
                ? ClassicBarTray.Bounds.Width
                : ComputePresentTrayWidth();
        var startSepW = _classicExtentAnimActive && _classicWidthMorphOnly
            ? Math.Max(0.0, _classicExpandCurrentWidth - startTrayW)
            : ComputePresentSeparateWidth();

        // 捕获切换前每个主栏节点和独立胶囊的真实当前视觉位置与透明度/缩放，确保打断连续。
        var mainCount = _classicMainNodes.Count;
        var oldVisualX = new double[mainCount];
        var oldOpacity = new double[mainCount];
        var oldScale = new double[mainCount];
        var wasPresent = new bool[mainCount];
        var wasExiting = new bool[mainCount];

        for (var i = 0; i < mainCount; i++)
        {
            var n = _classicMainNodes[i];
            wasPresent[i] = n.IsPresent;
            wasExiting[i] = n.IsExiting;
            oldVisualX[i] = n.LayoutX + n.Translate.X;
            oldOpacity[i] = n.Control.Opacity;
            oldScale[i] = n.Scale.ScaleX;
        }

        var sepCount = _classicSeparateNodes.Count;
        var sepWasPresent = new bool[sepCount];
        var sepWasExiting = new bool[sepCount];
        var sepOldX = new double[sepCount];
        var sepOldOpacity = new double[sepCount];
        var sepOldScale = new double[sepCount];
        for (var i = 0; i < sepCount; i++)
        {
            var n = _classicSeparateNodes[i];
            sepWasPresent[i] = n.IsPresent;
            sepWasExiting[i] = n.IsExiting;
            sepOldX[i] = n.Translate.X;
            sepOldOpacity[i] = n.Control.Opacity;
            sepOldScale[i] = n.Scale.ScaleX;
        }

        var desiredMain = ComputeDesiredMainPresence(isAnnotationMode);
        var desiredSep = new bool[sepCount];
        for (var i = 0; i < sepCount; i++)
        {
            var desc = _classicSeparateNodes[i].Descriptor;
            desiredSep[i] = !(desc.DefaultScope == ToolbarComponentScope.AnnotationOnly && !isAnnotationMode) &&
                            !(desc.DefaultScope == ToolbarComponentScope.PptOnly && !_isInPptSlideshow);
        }

        var doAnimate = animate && _settings.AnimationsEnabled && !_isFolded;

        // 零控件重建：就地更新持久节点显隐、零占位 Margin、叠序与新槽位坐标。
        var cursorX = 0.0;
        var visibleOrder = 0;
        var anyExiting = false;
        var anyEntering = false;

        for (var i = 0; i < mainCount; i++)
        {
            var n = _classicMainNodes[i];
            n.IsEnteringAnim = false;
            n.IsExitingAnim = false;
            n.IsMovingAnim = false;
            n.FadeDelay = 0.0;

            if (desiredMain[i])
            {
                n.IsPresent = true;
                n.IsExiting = false;
                n.LayoutX = cursorX;
                cursorX += n.SlotWidth;
                n.Control.IsVisible = true;
                n.Control.IsHitTestVisible = true;
                n.Control.Margin = n.NormalMargin;
                n.Control.ZIndex = -visibleOrder++;
            }
            else if (doAnimate && (wasPresent[i] || wasExiting[i]))
            {
                n.IsPresent = false;
                n.IsExiting = true;
                n.LayoutX = cursorX;
                n.Control.IsVisible = true;
                n.Control.IsHitTestVisible = false;
                n.Control.Margin = ZeroFootprintMargin(n.NormalMargin, n.SlotWidth);
                n.Control.ZIndex = -1000;
                anyExiting = true;
            }
            else
            {
                n.IsPresent = false;
                n.IsExiting = false;
                n.LayoutX = cursorX;
                n.Control.IsVisible = false;
                n.Control.IsHitTestVisible = true;
                n.Control.Margin = n.NormalMargin;
                n.Control.ZIndex = 0;
                n.Translate.X = 0;
                n.Scale.ScaleX = 1.0;
                n.Scale.ScaleY = 1.0;
                n.Control.Opacity = 1.0;
            }
        }

        for (var i = 0; i < sepCount; i++)
        {
            var n = _classicSeparateNodes[i];
            n.IsEnteringAnim = false;
            n.IsExitingAnim = false;
            n.IsMovingAnim = false;
            n.FadeDelay = 0.0;

            if (desiredSep[i])
            {
                n.IsPresent = true;
                n.IsExiting = false;
                n.Control.IsVisible = true;
                n.Control.IsHitTestVisible = true;
                n.Control.Margin = n.NormalMargin;
                n.Control.ZIndex = 0;

                if (doAnimate && (!sepWasPresent[i] || sepWasExiting[i]))
                {
                    n.IsEnteringAnim = true;
                    n.FromX = sepWasExiting[i] ? sepOldX[i] : -14.0;
                    n.ToX = 0.0;
                    n.FromScale = sepWasExiting[i] ? sepOldScale[i] : ClassicItemStartScale;
                    n.ToScale = 1.0;
                    n.FromOpacity = sepWasExiting[i] ? sepOldOpacity[i] : 0.0;
                    n.ToOpacity = 1.0;
                    anyEntering = true;
                }
                else if (!doAnimate)
                {
                    n.Translate.X = 0;
                    n.Scale.ScaleX = 1.0;
                    n.Scale.ScaleY = 1.0;
                    n.Control.Opacity = 1.0;
                }
            }
            else if (doAnimate && (sepWasPresent[i] || sepWasExiting[i]))
            {
                n.IsPresent = false;
                n.IsExiting = true;
                n.IsExitingAnim = true;
                n.Control.IsVisible = true;
                n.Control.IsHitTestVisible = false;
                n.Control.Margin = ZeroFootprintMargin(n.NormalMargin, n.SlotWidth);
                n.Control.ZIndex = -1000;
                n.FromX = sepOldX[i];
                n.ToX = -14.0;
                n.FromScale = sepOldScale[i];
                n.ToScale = ClassicItemStartScale;
                n.FromOpacity = sepOldOpacity[i];
                n.ToOpacity = 0.0;
                anyExiting = true;
            }
            else
            {
                n.IsPresent = false;
                n.IsExiting = false;
                n.Control.IsVisible = false;
                n.Control.IsHitTestVisible = true;
                n.Control.Margin = n.NormalMargin;
                n.Control.ZIndex = 0;
                n.Translate.X = 0;
                n.Scale.ScaleX = 1.0;
                n.Scale.ScaleY = 1.0;
                n.Control.Opacity = 1.0;
            }
        }

        var nextTrayW = ComputePresentTrayWidth();
        var nextSepW = ComputePresentSeparateWidth();
        _classicTrayFullWidth = nextTrayW;
        _classicExpandFullWidth = nextTrayW + nextSepW;

        if (!doAnimate)
        {
            _classicExtentAnimActive = false;
            _classicWidthMorphOnly = false;
            ClassicBarTray.Width = double.NaN;
            ClassicSeparateCapsulesHost.Width = double.NaN;
            ClassicSeparateCapsulesHost.IsVisible = _classicSeparateNodes.Any(n => n.IsPresent);
            _classicTrayCurrentWidth = nextTrayW;
            _classicExpandCurrentWidth = _classicExpandFullWidth;
            _classicExpandTargetWidth = _classicExpandFullWidth;
            _classicBarUserTransform.X = ClampClassicOffsetDip(_classicUserOffsetDip);
            return;
        }

        // 计算主栏中常驻让位、新入场扇出（锚定左邻旧位置）与退场归位（锚定左邻新位置）的轨道。
        var anchorOldX = 0.0;
        var lastSurvivingNewX = 0.0;
        var enterClusterIndex = 0;
        var exitClusters = new List<List<ClassicSlotNode>>();
        List<ClassicSlotNode>? currentExitCluster = null;

        for (var i = 0; i < mainCount; i++)
        {
            var n = _classicMainNodes[i];
            if (n.IsPresent)
            {
                currentExitCluster = null;
                if (wasPresent[i])
                {
                    enterClusterIndex = 0;
                    anchorOldX = oldVisualX[i];
                    lastSurvivingNewX = n.LayoutX;
                    var deltaX = oldVisualX[i] - n.LayoutX;
                    if (Math.Abs(deltaX) > 0.5)
                    {
                        n.IsMovingAnim = true;
                        n.FromX = deltaX;
                        n.ToX = 0.0;
                    }
                    else
                    {
                        n.Translate.X = 0;
                    }
                    n.Scale.ScaleX = 1.0;
                    n.Scale.ScaleY = 1.0;
                    n.Control.Opacity = 1.0;
                }
                else
                {
                    anyEntering = true;
                    n.IsEnteringAnim = true;
                    var startVisualX = wasExiting[i] ? oldVisualX[i] : anchorOldX;
                    n.FromX = startVisualX - n.LayoutX;
                    n.ToX = 0.0;
                    n.FromScale = wasExiting[i] ? oldScale[i] : ClassicItemStartScale;
                    n.ToScale = 1.0;
                    n.FromOpacity = wasExiting[i] ? oldOpacity[i] : 0.0;
                    n.ToOpacity = 1.0;
                    n.FadeDelay = wasExiting[i] ? 0.0 : Math.Min(0.22, enterClusterIndex * 0.028);
                    enterClusterIndex++;
                }
            }
            else if (n.IsExiting)
            {
                enterClusterIndex = 0;
                n.IsExitingAnim = true;
                n.FromX = oldVisualX[i] - n.LayoutX;
                n.ToX = lastSurvivingNewX - n.LayoutX;
                n.FromScale = oldScale[i];
                n.ToScale = ClassicItemStartScale;
                n.FromOpacity = oldOpacity[i];
                n.ToOpacity = 0.0;

                if (currentExitCluster is null)
                {
                    currentExitCluster = [];
                    exitClusters.Add(currentExitCluster);
                }
                currentExitCluster.Add(n);
            }
        }

        // 收起时同组内靠右组件先微淡收拢、靠左组件最后钻回左邻身下，与展开形成时间反演。
        foreach (var cluster in exitClusters)
        {
            var m = cluster.Count;
            for (var k = 0; k < m; k++)
            {
                cluster[k].FadeDelay = Math.Min(0.18, (m - 1 - k) * 0.024);
            }
        }

        var hasTrayDiff = Math.Abs(nextTrayW - startTrayW) >= 1.5;
        var hasSepDiff = Math.Abs(nextSepW - startSepW) >= 1.5;
        if (!hasTrayDiff && !hasSepDiff && !anyEntering && !anyExiting)
        {
            ClassicBarTray.Width = double.NaN;
            _classicTrayCurrentWidth = nextTrayW;
            _classicExpandCurrentWidth = _classicExpandFullWidth;
            _classicExpandTargetWidth = _classicExpandFullWidth;
            return;
        }

        _classicWidthMorphOnly = true;
        _classicAnimCollapsing = nextTrayW < startTrayW - 0.5 || (anyExiting && !anyEntering);
        _classicAnimStartWidth = startTrayW;
        _classicAnimEndWidth = nextTrayW;
        _classicSeparateStartWidth = startSepW;
        _classicSeparateEndWidth = nextSepW;
        _classicAnimDurationSec = ClassicGroupAnimDurationSec;
        _classicAnimProgress = 0.0;
        _classicAnimFirstFrame = true;
        _classicTrayCurrentWidth = startTrayW;
        _classicExpandCurrentWidth = startTrayW + startSepW;
        _classicExpandTargetWidth = _classicExpandFullWidth;
        _classicExtentAnimActive = true;
        ApplyClassicMorphFrame();
        EnsureClassicFrameLoopRunning();
    }

    private void AdvanceClassicExtentAnimation(double dt)
    {
        _classicAnimProgress = Math.Min(1.0, _classicAnimProgress + dt / Math.Max(0.08, _classicAnimDurationSec));

        if (_classicWidthMorphOnly)
        {
            ApplyClassicMorphFrame();
            if (_classicAnimProgress >= 0.9995)
            {
                _classicExtentAnimActive = false;
                _classicWidthMorphOnly = false;
                _classicAnimProgress = 1.0;
                ClassicBarTray.Width = double.NaN;
                _classicTrayCurrentWidth = _classicTrayFullWidth;
                _classicExpandCurrentWidth = _classicExpandFullWidth;
                _classicExpandTargetWidth = _classicExpandFullWidth;
                FinishClassicMorphNodes();
                _classicExpandTranslate.X = 0;
                ClassicExpandableBody.Opacity = 1.0;
                ClassicExpandClipHost.MaxWidth = double.PositiveInfinity;
                _classicBarUserTransform.X = ClampClassicOffsetDip(_classicUserOffsetDip);
            }
            return;
        }

        ApplyClassicFoldOvershootFrame();

        if (_classicAnimProgress >= 0.9995)
        {
            _classicExtentAnimActive = false;
            _classicAnimProgress = 1.0;
            _classicExpandCurrentWidth = _classicExpandTargetWidth;
            _classicTrayCurrentWidth = _classicTrayFullWidth;
            _classicGripScale.ScaleX = 1.0;
            _classicGripScale.ScaleY = 1.0;
            _classicExpandTranslate.X = 0;
            ClassicExpandableBody.Opacity = 1.0;
            ClassicBarTray.Width = double.NaN;
            ClassicExpandClipHost.MaxWidth = double.PositiveInfinity;
            var foldedDone = _classicExpandTargetWidth <= 0.5;
            ClassicExpandClipHost.Margin = new Thickness(foldedDone ? 0 : 3, 0, 0, 0);
            if (foldedDone)
            {
                ClassicExpandClipHost.IsVisible = false;
            }
            _classicBarUserTransform.X = ClampClassicOffsetDip(_classicUserOffsetDip);
        }
    }

    // 展开走 EaseOutBack 呈现明显过冲回弹，收起走 EaseInBack 先横向微延伸再利落缩回。
    private void ApplyClassicFoldOvershootFrame()
    {
        const double back = 1.30;
        var p = Math.Clamp(_classicAnimProgress, 0.0, 1.0);
        var eased = _classicAnimCollapsing ? EaseInBack(p, back) : EaseOutBack(p, back);
        var curW = Math.Max(0.0, _classicAnimStartWidth + (_classicAnimEndWidth - _classicAnimStartWidth) * eased);
        _classicExpandCurrentWidth = curW;

        var fullW = Math.Max(1.0, _classicExpandFullWidth);
        var trayFull = _classicTrayFullWidth > 1.0 ? _classicTrayFullWidth : fullW;
        var openRatio = Math.Clamp(curW / fullW, 0.0, 1.0);
        var trayW = Math.Max(0.0, curW - Math.Max(0.0, fullW - trayFull));
        var appliedTrayW = curW > fullW ? trayFull + (curW - fullW) : Math.Clamp(trayW, 0.0, trayFull);
        _classicTrayCurrentWidth = appliedTrayW;

        ClassicExpandClipHost.MaxWidth = curW;
        ClassicExpandClipHost.Margin = new Thickness(3.0 * openRatio, 0, 0, 0);
        ClassicBarTray.Width = appliedTrayW;
        _classicExpandTranslate.X = 0;

        var opacityT = _classicAnimCollapsing ? 1.0 - p : p;
        ClassicExpandableBody.Opacity = 0.12 + 0.88 * EaseInOutSine(opacityT);

        var gripBounce = 1.0 + 0.045 * Math.Sin(p * Math.PI) * (_classicAnimCollapsing ? -1.0 : 1.0);
        _classicGripScale.ScaleX = gripBounce;
        _classicGripScale.ScaleY = gripBounce;

        _classicBarUserTransform.X = ClampClassicOffsetDip(_classicUserOffsetDip, curW + 3.0 * openRatio);
    }

    private void ApplyClassicMorphFrame()
    {
        var p = Math.Clamp(_classicAnimProgress, 0.0, 1.0);
        var eased = _classicAnimCollapsing
            ? EaseInBack(p, ClassicGroupBackOvershoot)
            : EaseOutBack(p, ClassicGroupBackOvershoot);

        var curTrayW = Math.Max(48.0, _classicAnimStartWidth + (_classicAnimEndWidth - _classicAnimStartWidth) * eased);
        var curSepW = Math.Max(0.0, _classicSeparateStartWidth + (_classicSeparateEndWidth - _classicSeparateStartWidth) * eased);
        var totalExpandW = curTrayW + curSepW;

        _classicTrayCurrentWidth = curTrayW;
        _classicExpandCurrentWidth = totalExpandW;
        ClassicExpandClipHost.MaxWidth = double.PositiveInfinity;
        ClassicExpandClipHost.Margin = new Thickness(3.0, 0, 0, 0);
        ClassicBarTray.Width = curTrayW;
        var hasAnySepVisual = _classicSeparateNodes.Any(n => n.IsPresent || n.IsExiting);
        ClassicSeparateCapsulesHost.IsVisible = hasAnySepVisual;
        ClassicSeparateCapsulesHost.Width = hasAnySepVisual ? Math.Max(0.0, curSepW - 3.0) : double.NaN;
        _classicExpandTranslate.X = 0;
        ClassicExpandableBody.Opacity = 1.0;

        var remain = 1.0 - eased;
        var enterScaleEased = EaseOutSine(p);
        var exitScaleEased = EaseInSine(p);

        foreach (var n in _classicMainNodes)
        {
            if (n.IsMovingAnim)
            {
                n.Translate.X = n.FromX * remain;
            }
            else if (n.IsEnteringAnim)
            {
                n.Translate.X = n.FromX * remain;
                var sc = n.FromScale + (n.ToScale - n.FromScale) * enterScaleEased;
                n.Scale.ScaleX = sc;
                n.Scale.ScaleY = sc;
                var opT = n.FadeDelay > 0.001
                    ? Math.Clamp((p - n.FadeDelay) / (1.0 - n.FadeDelay), 0.0, 1.0)
                    : p;
                n.Control.Opacity = Math.Clamp(n.FromOpacity + (n.ToOpacity - n.FromOpacity) * EaseOutSine(opT), 0.0, 1.0);
            }
            else if (n.IsExitingAnim)
            {
                n.Translate.X = n.FromX + (n.ToX - n.FromX) * eased;
                var sc = n.FromScale + (n.ToScale - n.FromScale) * exitScaleEased;
                n.Scale.ScaleX = sc;
                n.Scale.ScaleY = sc;
                var opT = n.FadeDelay > 0.001
                    ? Math.Clamp((p - n.FadeDelay) / (1.0 - n.FadeDelay), 0.0, 1.0)
                    : p;
                n.Control.Opacity = Math.Clamp(n.FromOpacity + (n.ToOpacity - n.FromOpacity) * EaseInSine(opT), 0.0, 1.0);
            }
        }

        foreach (var n in _classicSeparateNodes)
        {
            if (n.IsEnteringAnim)
            {
                n.Translate.X = n.FromX * remain;
                var sc = n.FromScale + (n.ToScale - n.FromScale) * enterScaleEased;
                n.Scale.ScaleX = sc;
                n.Scale.ScaleY = sc;
                n.Control.Opacity = Math.Clamp(n.FromOpacity + (n.ToOpacity - n.FromOpacity) * enterScaleEased, 0.0, 1.0);
            }
            else if (n.IsExitingAnim)
            {
                n.Translate.X = n.FromX + (n.ToX - n.FromX) * eased;
                var sc = n.FromScale + (n.ToScale - n.FromScale) * exitScaleEased;
                n.Scale.ScaleX = sc;
                n.Scale.ScaleY = sc;
                n.Control.Opacity = Math.Clamp(n.FromOpacity + (n.ToOpacity - n.FromOpacity) * exitScaleEased, 0.0, 1.0);
            }
        }

        _classicBarUserTransform.X = ClampClassicOffsetDip(_classicUserOffsetDip, totalExpandW + 3.0);
    }

    private void ApplyClassicSlideGeometry()
    {
        ClassicSelectionHighlight.Width = Math.Max(20, _classicSlideCurrentW);
        Canvas.SetLeft(ClassicSelectionHighlight, _classicSlideCurrentX);
        var baseIndW = Math.Round(16 * Math.Clamp(_settings.ToolbarScale, 0.80, 1.45));
        var stretch = Math.Min(22.0, Math.Abs(_classicSlideVelocityX) * 0.018);
        var indW = baseIndW + stretch;
        ClassicSelectionIndicator.Width = indW;
        Canvas.SetLeft(ClassicSelectionIndicator, _classicSlideCurrentX + (_classicSlideCurrentW - indW) * 0.5);
    }

    public void ApplySettings(InkGlideSettings settings)
    {
        _settings = settings;
        _quickPickPresets = settings.FRandomQuickPickCountPresets is { Count: > 0 }
            ? [.. settings.FRandomQuickPickCountPresets]
            : [1, 2, 3, 4, 5, 6];
        RebuildVisualState();
        UpdateStatusIndicators();
    }

    private bool EffectiveIsRadialMode() =>
        _settings.ToolbarMode == ToolbarMode.RadialBall && !_temporarilyForcedClassicForPpt;

    private string GetActiveDesktopToolId()
    {
        var session = App.CurrentApp.DesktopAnnotationSession;
        return session.ActiveTool switch
        {
            CanvasWorkTool.Pen => "pen",
            CanvasWorkTool.Eraser => session.ActiveEraserMode == EraserToolMode.StrokeErase && !EffectiveIsRadialMode()
                ? "strokeEraser"
                : "eraser",
            CanvasWorkTool.Lasso => "lasso",
            CanvasWorkTool.Shape => "shapes",
            _ => "select"
        };
    }

    private void RebuildVisualState()
    {
        var isRadial = EffectiveIsRadialMode();
        var modeChanged = _hasInitializedPlacement && isRadial != _lastEffectiveRadialMode;
        if (modeChanged && !isRadial)
        {
            var screen = Screens.Primary;
            if (screen is not null && IsVisible)
            {
                var wa = GetEffectiveScreenArea(screen);
                var (wPx, hPx) = GetRadialWindowSizePx(_cachedDpiScale);
                var curCx = Position.X + wPx / 2;
                var curCy = Position.Y + hPx / 2;
                if (wa.Contains(new PixelPoint(curCx, curCy)))
                {
                    _lastRadialCenterScreenPx = new PixelPoint(curCx, curCy);
                }
            }

            _isRadialExpanded = false;
            _radialAnimProgress = 0;
            _radialAnimTarget = 0;
        }

        _lastEffectiveRadialMode = isRadial;

        ClassicBarPanel.IsVisible = !isRadial;
        RadialBallCanvas.IsVisible = isRadial;

        Opacity = isRadial && !_isRadialExpanded
            ? _settings.RadialIdleOpacity
            : _settings.ToolbarOpacity;

        ApplyClassicChromeTheme();

        if (isRadial)
        {
            _classicExtentAnimActive = false;
            _classicSlideAnimActive = false;
            FinishClassicMorphNodes();
            if (modeChanged)
            {
                _isRadialExpanded = false;
                _radialAnimProgress = 0;
                _radialAnimTarget = 0;
                _isBottomEdgeWeakened = false;
            }

            BuildRadialVisualTree();
            ConfigureClassicViewportBounds();
            if (modeChanged)
            {
                PositionRadialBallSafely(preferSavedCenter: true);
                Dispatcher.UIThread.Post(() =>
                {
                    if (EffectiveIsRadialMode())
                    {
                        PositionRadialBallSafely(preferSavedCenter: true);
                        UpdateWindowClickRegion();
                    }
                }, DispatcherPriority.Loaded);
            }
        }
        else
        {
            _classicExtentAnimActive = false;
            _classicSlideAnimActive = false;
            FinishClassicMorphNodes();
            _classicGripScale.ScaleX = 1.0;
            _classicGripScale.ScaleY = 1.0;
            ClassicBarTray.Width = double.NaN;
            ClassicExpandClipHost.IsVisible = !_isFolded;
            ClassicExpandClipHost.MaxWidth = double.PositiveInfinity;
            ClassicExpandClipHost.Margin = new Thickness(_isFolded ? 0 : 3, 0, 0, 0);
            _classicExpandTranslate.X = 0;
            ClassicExpandableBody.Opacity = 1.0;
            BuildPersistentClassicBar();
            _classicExpandFullWidth = _classicTrayFullWidth + ComputePresentSeparateWidth();
            _classicExpandCurrentWidth = _isFolded ? 0.0 : _classicExpandFullWidth;
            _classicExpandTargetWidth = _classicExpandCurrentWidth;
            ConfigureClassicViewportBounds();
            if (modeChanged)
            {
                _isBottomEdgeWeakened = false;
                PositionToConfiguredPlacement();
                Dispatcher.UIThread.Post(UpdateWindowClickRegion, DispatcherPriority.Loaded);
            }
            if (!_isFolded)
            {
                RefreshActiveToolVisuals();
            }
        }
    }

    private void ApplyClassicChromeTheme()
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var surfaceBg = new SolidColorBrush(isDark ? Color.Parse("#E61A1C1E") : Color.Parse("#FFFFFFFF"));
        var borderBrush = new SolidColorBrush(isDark ? Color.Parse("#FFFFFFFF") : Color.Parse("#CC000000"));

        ClassicDragGrip.Background = surfaceBg;
        ClassicDragGrip.BorderBrush = borderBrush;
        ClassicGripLogo.Foreground = ResolveClassicIconBrush();
        ClassicBarTray.Background = surfaceBg;
        ClassicBarTray.BorderBrush = borderBrush;
    }

    private IBrush ResolveClassicPrimaryBrush() =>
        ActualThemeVariant == ThemeVariant.Dark
            ? Brushes.White
            : Brushes.Black;

    private IBrush ResolveClassicIconBrush() =>
        ActualThemeVariant == ThemeVariant.Dark
            ? Brushes.White
            : new SolidColorBrush(Color.Parse("#FF18181B"));

    private IBrush ResolveClassicRedBrush() =>
        ActualThemeVariant == ThemeVariant.Dark
            ? new SolidColorBrush(Color.Parse("#FFFF4444"))
            : new SolidColorBrush(Color.Parse("#FFB91C1C"));

    private static ClassicSlotNode AttachSlotTransform(
        string key,
        ToolbarComponentDescriptor desc,
        Control control,
        Thickness normalMargin,
        double slotWidth)
    {
        var scale = new ScaleTransform(1.0, 1.0);
        var translate = new TranslateTransform(0.0, 0.0);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);
        control.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        control.RenderTransform = group;
        control.Margin = normalMargin;
        return new ClassicSlotNode
        {
            Key = key,
            Descriptor = desc,
            Control = control,
            NormalMargin = normalMargin,
            SlotWidth = slotWidth,
            Translate = translate,
            Scale = scale
        };
    }

    private void BuildPersistentClassicBar()
    {
        ClassicButtonsHost.Children.Clear();
        ClassicSeparateCapsulesHost.Children.Clear();
        _classicTiles.Clear();
        _classicMainNodes.Clear();
        _classicSeparateNodes.Clear();
        _classicNodeByKey.Clear();
        _quickColorChecks.Clear();
        _classicSlideHasPos = false;

        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var surfaceBg = new SolidColorBrush(isDark ? Color.Parse("#E61A1C1E") : Color.Parse("#FFFFFFFF"));
        var borderBrush = new SolidColorBrush(isDark ? Color.Parse("#FFFFFFFF") : Color.Parse("#CC000000"));

        var scale = Math.Clamp(_settings.ToolbarScale, 0.80, 1.45);
        var barHeight = Math.Round(56 * scale);
        var cellWidth = Math.Round(44 * scale);
        var cellHeight = Math.Round(52 * scale);
        var innerHeight = Math.Round(43 * scale);
        var iconSize = Math.Round(23 * scale);
        var labelSize = Math.Round(12.5 * scale);

        _classicBarHeightDip = barHeight;
        ClassicDragGrip.Width = barHeight;
        ClassicDragGrip.Height = barHeight;
        ClassicBarTray.Height = barHeight;
        ClassicGripLogo.Width = Math.Round(barHeight - 16);
        ClassicGripLogo.Height = Math.Round(barHeight - 16);

        var orderedItems = ToolbarComponentCatalog.NormalizeLayout(_settings.ToolbarVisibleTools);
        var sepIndex = 0;

        foreach (var itemId in orderedItems)
        {
            var desc = ToolbarComponentCatalog.Find(itemId);
            if (desc is null) continue;

            if (string.Equals(itemId, "separator", StringComparison.OrdinalIgnoreCase))
            {
                var sepKey = $"separator:{sepIndex++}";
                var margin = new Thickness(3, 0);
                var sepBorder = new Border
                {
                    Tag = sepKey,
                    Width = 1,
                    Height = Math.Round(28 * scale),
                    VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(Color.Parse("#FF71717A"))
                };
                var node = AttachSlotTransform(sepKey, desc, sepBorder, margin, 7.0);
                _classicMainNodes.Add(node);
                _classicNodeByKey[sepKey] = node;
                ClassicButtonsHost.Children.Add(sepBorder);
                continue;
            }

            if (string.Equals(itemId, "quickColors", StringComparison.OrdinalIgnoreCase))
            {
                var quickStrip = BuildInlineQuickColorsStrip(scale, cellHeight);
                quickStrip.Tag = "quickColors";
                var dotSize = Math.Round(18 * scale);
                var stripW = dotSize * 4 + 9.0 + 8.0;
                var margin = new Thickness(4, 0);
                var node = AttachSlotTransform("quickColors", desc, quickStrip, margin, stripW);
                _classicMainNodes.Add(node);
                _classicNodeByKey["quickColors"] = node;
                ClassicButtonsHost.Children.Add(quickStrip);
                continue;
            }

            var spec = ResolveClassicComponentSpec(itemId);
            if (spec is null) continue;

            var tileW = desc.SeparateCapsule
                ? Math.Round(50 * scale)
                : spec.Value.ShortLabel.Length >= 4 ? Math.Round(52 * scale) : cellWidth;

            var vectorPath = ResolveClassicVectorIcon(itemId);
            Viewbox? vectorIcon = null;
            TextBlock? glyphIcon = null;
            Control iconVisual;

            if (vectorPath is not null)
            {
                vectorIcon = BoardVectorIcons.CreateIcon(vectorPath, iconSize, ResolveClassicIconBrush());
                vectorIcon.VerticalAlignment = VerticalAlignment.Top;
                vectorIcon.Margin = new Thickness(0, Math.Round(1.5 * scale), 0, 0);
                iconVisual = vectorIcon;
            }
            else
            {
                glyphIcon = new TextBlock
                {
                    Text = spec.Value.Glyph,
                    FontFamily = SuiteUiResources.FluentIconsFontFamily,
                    FontSize = iconSize,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, Math.Round(1.5 * scale), 0, 0)
                };
                iconVisual = glyphIcon;
            }

            var labelBlock = new TextBlock
            {
                Text = spec.Value.ShortLabel,
                FontSize = labelSize,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, Math.Round(1 * scale))
            };

            var contentGrid = new Grid();
            contentGrid.Children.Add(iconVisual);
            contentGrid.Children.Add(labelBlock);

            var innerBtn = new Border
            {
                Width = tileW,
                Height = innerHeight,
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, Math.Round(2 * scale), 0, Math.Round(desc.SeparateCapsule ? 2 * scale : 7 * scale)),
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = contentGrid
            };

            var outerCell = new Border
            {
                Tag = itemId,
                Width = tileW,
                Height = cellHeight,
                Background = Brushes.Transparent,
                Child = innerBtn
            };

            var handle = new ClassicTileHandle
            {
                Id = itemId,
                OuterCell = outerCell,
                InnerButton = innerBtn,
                VectorIcon = vectorIcon,
                GlyphIcon = glyphIcon,
                Label = labelBlock,
                IsRedEmphasis = desc.IsRedEmphasis,
                IsSeparateCapsule = desc.SeparateCapsule
            };

            innerBtn.PointerEntered += (_, _) =>
            {
                handle.IsHover = true;
                UpdateClassicTileHoverBg(handle);
            };
            innerBtn.PointerExited += (_, _) =>
            {
                handle.IsHover = false;
                UpdateClassicTileHoverBg(handle);
            };

            if (string.Equals(itemId, "frandom", StringComparison.OrdinalIgnoreCase))
            {
                AttachLongPressQuickPickBehavior(innerBtn);
            }
            else
            {
                var capturedId = itemId;
                innerBtn.PointerPressed += (_, e) =>
                {
                    if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(innerBtn).Properties.IsLeftButtonPressed) return;
                    e.Handled = true;
                    ExecuteClassicComponentAction(capturedId, outerCell);
                };
            }

            _classicTiles[itemId] = handle;

            if (desc.SeparateCapsule)
            {
                var capsule = new Border
                {
                    Tag = itemId,
                    Width = barHeight,
                    Height = barHeight,
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(2),
                    Background = surfaceBg,
                    BorderBrush = borderBrush,
                    Child = outerCell
                };
                var node = AttachSlotTransform(itemId, desc, capsule, new Thickness(0), barHeight);
                _classicSeparateNodes.Add(node);
                _classicNodeByKey[itemId] = node;
                ClassicSeparateCapsulesHost.Children.Add(capsule);
            }
            else
            {
                var node = AttachSlotTransform(itemId, desc, outerCell, new Thickness(0), tileW);
                _classicMainNodes.Add(node);
                _classicNodeByKey[itemId] = node;
                ClassicButtonsHost.Children.Add(outerCell);
            }
        }

        SyncClassicVisibility(animate: false);
    }

    private Border BuildInlineQuickColorsStrip(double scale, double height)
    {
        // 2 行 × 4 列八色快速调色盘，选中色点内嵌自适应黑白对勾
        (Color Swatch, string Tip, bool DarkCheck)[] palette =
        [
            (Color.Parse("#FF000000"), "黑色", false),
            (Color.Parse("#FFFFFFFF"), "白色", true),
            (Color.Parse("#FFFF0000"), "红色", false),
            (Color.Parse("#FFFFA500"), "橙色", true),
            (Color.Parse("#FFFFFF00"), "黄色", true),
            (Color.Parse("#FF16A34A"), "绿色", true),
            (Color.Parse("#FF2563EB"), "蓝色", false),
            (Color.Parse("#FF9333EA"), "紫色", false)
        ];

        var dotSize = Math.Round(18 * scale);
        var checkSize = Math.Round(11 * scale);
        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };

        for (var i = 0; i < palette.Length; i++)
        {
            var (c, tip, darkCheck) = palette[i];
            var argb = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
            var check = new TextBlock
            {
                Text = FluentIcons.CheckmarkFilled,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = checkSize,
                Foreground = darkCheck ? Brushes.Black : Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = false
            };

            var dot = new Border
            {
                Width = dotSize,
                Height = dotSize,
                CornerRadius = new CornerRadius(dotSize * 0.5),
                Background = new SolidColorBrush(c),
                BorderBrush = new SolidColorBrush(Color.Parse("#6671717A")),
                BorderThickness = new Thickness(1),
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = check
            };
            ToolTip.SetTip(dot, tip);
            dot.PointerPressed += (_, e) =>
            {
                if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(dot).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                var session = App.CurrentApp.DesktopAnnotationSession;
                session.ActiveColorArgb = argb;
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Pen);
                RefreshActiveToolVisuals();
            };

            _quickColorChecks.Add((argb, check));
            if (i < 4) row1.Children.Add(dot);
            else row2.Children.Add(dot);
        }

        return new Border
        {
            Height = height,
            Margin = new Thickness(4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Spacing = 3,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { row1, row2 }
            }
        };
    }

    private static string? ResolveClassicVectorIcon(string id) => id switch
    {
        "select" => BoardVectorIcons.Select,
        "pen" => BoardVectorIcons.Pen,
        "eraser" => BoardVectorIcons.Eraser,
        "strokeEraser" => BoardVectorIcons.StrokeEraser,
        "lasso" => BoardVectorIcons.LassoSelect,
        "clear" => BoardVectorIcons.ClassicClearTrash,
        "clearAndMouse" => BoardVectorIcons.ClearAndMouse,
        "freeze" => BoardVectorIcons.Freeze,
        "gesture" => BoardVectorIcons.Gesture,
        "shapes" => BoardVectorIcons.Shapes,
        "undo" => BoardVectorIcons.Undo,
        "redo" => BoardVectorIcons.Redo,
        "whiteboard" => BoardVectorIcons.ClassicWhiteboard,
        "booth" => BoardVectorIcons.VideoBooth,
        "screenshot" => BoardVectorIcons.BoothCapture,
        "timer" => BoardVectorIcons.MenuTimer,
        "exitPpt" => BoardVectorIcons.ExitDoor,
        "more" => BoardVectorIcons.ClassicToolsGrid,
        "fold" => BoardVectorIcons.ClassicHideEye,
        _ => null
    };

    private static (string ShortLabel, string Tooltip, string Glyph)? ResolveClassicComponentSpec(string id) => id switch
    {
        "select" => ("鼠标", "退出书写，正常点击桌面与课件", FluentIcons.CursorFilled),
        "pen" => ("批注", "画笔书写，再次点击展开笔型与色板", FluentIcons.EditFilled),
        "eraser" => ("橡皮", "局部擦除笔迹，再次点击调节黑板擦大小", FluentIcons.EraserFilled),
        "strokeEraser" => ("线擦", "轻触笔迹即可整笔擦除", FluentIcons.EraserSegmentFilled),
        "clear" => ("清空", "一键清空当前屏幕上的全部批注", FluentIcons.DeleteFilled),
        "clearAndMouse" => ("清并鼠", "清空全部批注并立刻切回鼠标模式", FluentIcons.DeleteDismissFilled),
        "lasso" => ("套索", "圈选已有笔迹进行移动、缩放或删除", FluentIcons.SelectObjectFilled),
        "shapes" => ("几何", "绘制几何图形与坐标系", FluentIcons.ShapesFilled),
        "undo" => ("撤销", "撤回上一步书写或图形矫正", FluentIcons.ArrowUndoFilled),
        "redo" => ("重做", "恢复刚才撤回的操作", FluentIcons.ArrowRedoFilled),
        "freeze" => ("冻结", "定格当前屏幕画面以便批注", FluentIcons.WeatherSnowflakeFilled),
        "gesture" => ("手势", "开关多指书写与双指移动、缩放、旋转手势", FluentIcons.TapDoubleFilled),
        "exitPpt" => ("退出", "结束当前 PPT/WPS 全屏放映", FluentIcons.ArrowExitFilled),
        "screenshot" => ("截屏", "区域或全屏截图并可插入白板", FluentIcons.ScreenshotFilled),
        "whiteboard" => ("白板", "切换至全屏多页自由白板", FluentIcons.WhiteboardFilled),
        "booth" => ("展台", "一步直达实物视频展台", FluentIcons.VideoFilled),
        "frandom" => ("点名", "短按打开点名窗口，长按滑轨快速抽取", FluentIcons.PeopleFilled),
        "quickPick" => ("闪抽", "一键随机抽取一位同学", FluentIcons.SparkleFilled),
        "timer" => ("计时", "唤起课堂倒计时与秒表", FluentIcons.TimerFilled),
        "more" => ("工具", "导出板书、切换形态与打开设置", FluentIcons.GridFilled),
        "fold" => ("隐藏", "将批注栏收拢为左侧品牌手柄", FluentIcons.EyeOffFilled),
        _ => null
    };

    private async void ExecuteClassicComponentAction(string id, Control sourceControl)
    {
        var session = App.CurrentApp.DesktopAnnotationSession;
        switch (id)
        {
            case "select":
                CloseSecondaryPopup();
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Select);
                break;

            case "pen":
                if (session.ActiveTool == CanvasWorkTool.Pen)
                {
                    ShowDetachedFlyout(ToolFlyoutKind.Pen, sourceControl);
                    return;
                }
                CloseSecondaryPopup();
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Pen);
                break;

            case "eraser":
                if (session.ActiveTool == CanvasWorkTool.Eraser && session.ActiveEraserMode != EraserToolMode.StrokeErase)
                {
                    ShowDetachedFlyout(ToolFlyoutKind.Eraser, sourceControl);
                    return;
                }
                CloseSecondaryPopup();
                if (session.ActiveEraserMode == EraserToolMode.StrokeErase)
                {
                    session.ActiveEraserMode = EraserToolMode.AreaBlock;
                }
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Eraser);
                break;

            case "strokeEraser":
                CloseSecondaryPopup();
                session.ActiveEraserMode = EraserToolMode.StrokeErase;
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Eraser);
                break;

            case "clear":
                CloseSecondaryPopup();
                App.CurrentApp.ClearDesktopAnnotation();
                break;

            case "clearAndMouse":
                CloseSecondaryPopup();
                App.CurrentApp.ClearDesktopAnnotation();
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Select);
                break;

            case "lasso":
                CloseSecondaryPopup();
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Lasso);
                break;

            case "shapes":
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Shape);
                RefreshActiveToolVisuals();
                ShowDetachedFlyout(ToolFlyoutKind.Shapes, sourceControl);
                return;

            case "undo":
                App.CurrentApp.UndoDesktopAnnotation();
                break;

            case "redo":
                App.CurrentApp.RedoDesktopAnnotation();
                break;

            case "freeze":
                CloseSecondaryPopup();
                App.CurrentApp.ToggleScreenFreeze();
                break;

            case "gesture":
                ShowDetachedFlyout(ToolFlyoutKind.Gesture, sourceControl);
                return;

            case "exitPpt":
                CloseSecondaryPopup();
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Select);
                App.CurrentApp.PptCoordinator.RequestEndSlideshow();
                break;

            case "screenshot":
                CloseSecondaryPopup();
                App.CurrentApp.StartScreenCapture();
                break;

            case "whiteboard":
                CloseSecondaryPopup();
                App.CurrentApp.OpenWhiteboard();
                break;

            case "booth":
                CloseSecondaryPopup();
                App.CurrentApp.OpenVideoBooth();
                break;

            case "quickPick":
                CloseSecondaryPopup();
                await App.CurrentApp.TriggerQuickPickAsync(1);
                break;

            case "timer":
                CloseSecondaryPopup();
                App.CurrentApp.ShowTimer();
                break;

            case "more":
                ShowDetachedFlyout(ToolFlyoutKind.More, sourceControl);
                return;

            case "fold":
                SetFolded(true);
                return;
        }

        RefreshActiveToolVisuals();
    }

    /// <summary>
    /// 构建恒定尺寸的环形悬浮球视觉树，展开与收起仅驱动 ScaleTransform 与 Opacity，避免改动窗口尺寸导致闪烁。
    /// </summary>
    private void BuildRadialVisualTree()
    {
        RadialBallCanvas.Children.Clear();
        _radialSlotVisuals.Clear();

        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var ballSize = Math.Clamp(_settings.RadialBallSizeDip, 44, 80);
        var ballRadius = ballSize * 0.5;
        var iconOrbitR = Math.Clamp(ballRadius + 46.0, 70.0, Math.Clamp(_settings.RadialRingRadiusDip * 0.84, 74.0, 112.0));
        var outerDiscR = iconOrbitR + 30.0;
        // 预留 46 dip 阴影扩散与展开弹簧过冲余量，确保高斯阴影自然淡出至 0% 而不被窗体边缘裁切。
        var canvasSize = Math.Ceiling((outerDiscR + 46.0) * 2.0);

        _radialBallRadiusDip = ballRadius;
        _radialOuterDiscDip = outerDiscR;
        _radialCanvasDip = canvasSize;

        RadialBallCanvas.Width = canvasSize;
        RadialBallCanvas.Height = canvasSize;

        var cx = canvasSize * 0.5;
        var cy = canvasSize * 0.5;
        var accentColor = ResolveAccentColor();
        var accentBrush = new SolidColorBrush(accentColor);
        var activeToolId = GetActiveDesktopToolId();

        // 外层可动画圆盘容器（围绕画布中心缩放展开与收起）。
        _radialRingScale = new ScaleTransform(0.42, 0.42);
        _radialRingLayer = new Grid
        {
            Width = outerDiscR * 2,
            Height = outerDiscR * 2,
            RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            RenderTransform = _radialRingScale,
            Opacity = 0,
            IsVisible = false
        };

        // 圆盘基底采用中性 Mica 灰阶（深色 #202020 / 浅色 #F3F3F3，零蓝偏）。
        var discBaseFill = isDark
            ? new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0.0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1.0, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(Color.Parse("#F5242424"), 0.0),
                    new GradientStop(Color.Parse("#F5202020"), 0.55),
                    new GradientStop(Color.Parse("#F61C1C1C"), 1.0)
                ]
            }
            : new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0.0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1.0, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(Color.Parse("#F7F6F6F6"), 0.0),
                    new GradientStop(Color.Parse("#F6F3F3F3"), 0.55),
                    new GradientStop(Color.Parse("#F5ECECEC"), 1.0)
                ]
            };

        var discBorder = new Border
        {
            CornerRadius = new CornerRadius(outerDiscR),
            Background = discBaseFill,
            BorderBrush = new SolidColorBrush(isDark ? Color.Parse("#22FFFFFF") : Color.Parse("#24000000")),
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(
                new BoxShadow { OffsetX = 0, OffsetY = 8, Blur = 24, Spread = 0, Color = isDark ? Color.Parse("#4D000000") : Color.Parse("#24000000") },
                [new BoxShadow { OffsetX = 0, OffsetY = 2, Blur = 6, Spread = 0, Color = isDark ? Color.Parse("#2E000000") : Color.Parse("#12000000") }])
        };
        // 圆盘区域拦截指针输入，防止穿透到底层批注画布。
        discBorder.PointerPressed += (_, e) => e.Handled = true;
        discBorder.PointerMoved += (_, e) => e.Handled = true;
        discBorder.PointerReleased += (_, e) => e.Handled = true;
        _radialRingLayer.Children.Add(discBorder);

        // 内描边与中心圆环线。
        _radialRingLayer.Children.Add(new Border
        {
            Margin = new Thickness(1),
            CornerRadius = new CornerRadius(outerDiscR - 1),
            BorderBrush = new SolidColorBrush(isDark ? Color.Parse("#10FFFFFF") : Color.Parse("#99FFFFFF")),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false
        });

        var innerHaloSize = (ballRadius + 8.0) * 2;
        _radialRingLayer.Children.Add(new Ellipse
        {
            Width = innerHaloSize,
            Height = innerHaloSize,
            Stroke = new SolidColorBrush(isDark ? Color.Parse("#18FFFFFF") : Color.Parse("#16000000")),
            StrokeThickness = 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        });

        // 环形扇区交互层：悬停或激活时高亮当前扇区。
        var iconsCanvas = new Canvas { Width = outerDiscR * 2, Height = outerDiscR * 2 };
        var slots = _settings.RadialSlots is { Count: >= 6 and <= 8 }
            ? _settings.RadialSlots
            : InkGlideSettings.DefaultRadialSlots;

        var sliceInnerR = ballRadius + 8.0;
        var sliceOuterR = outerDiscR - 3.0;
        var hoverSliceFill = new SolidColorBrush(isDark ? Color.Parse("#14FFFFFF") : Color.Parse("#0F000000"));
        var activeSliceFill = CreateActivePizzaSliceBrush();
        var normalIconBrush = new SolidColorBrush(isDark ? Color.Parse("#FFF3F3F3") : Color.Parse("#FF1C1C1C"));

        var stepDeg = 360.0 / slots.Count;
        for (var i = 0; i < slots.Count; i++)
        {
            var tool = SettingsNavigationCatalog.GetRadialTool(slots[i]);
            var centerDeg = -90.0 + i * stepDeg;
            var startDeg = centerDeg - stepDeg * 0.5 + 0.9;
            var endDeg = centerDeg + stepDeg * 0.5 - 0.9;
            var isToolActive = string.Equals(tool.ToolId, activeToolId, StringComparison.OrdinalIgnoreCase);

            var slicePath = new Avalonia.Controls.Shapes.Path
            {
                Data = BuildPizzaSliceGeometry(outerDiscR, outerDiscR, sliceInnerR, sliceOuterR, startDeg, endDeg),
                Fill = isToolActive ? activeSliceFill : Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand)
            };

            var rad = centerDeg * Math.PI / 180.0;
            var ix = outerDiscR + iconOrbitR * Math.Cos(rad);
            var iy = outerDiscR + iconOrbitR * Math.Sin(rad);

            var iconScale = new ScaleTransform(1.0, 1.0);
            var iconText = new TextBlock
            {
                Text = tool.IconGlyph,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 23,
                Width = 36,
                Height = 36,
                TextAlignment = TextAlignment.Center,
                Foreground = isToolActive ? Brushes.White : normalIconBrush,
                RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                RenderTransform = iconScale,
                IsHitTestVisible = false
            };

            var capturedId = tool.ToolId;
            slicePath.PointerEntered += (_, _) =>
            {
                iconScale.ScaleX = 1.12;
                iconScale.ScaleY = 1.12;
                if (!string.Equals(capturedId, GetActiveDesktopToolId(), StringComparison.OrdinalIgnoreCase))
                {
                    slicePath.Fill = hoverSliceFill;
                }
            };
            slicePath.PointerExited += (_, _) =>
            {
                iconScale.ScaleX = 1.0;
                iconScale.ScaleY = 1.0;
                if (!string.Equals(capturedId, GetActiveDesktopToolId(), StringComparison.OrdinalIgnoreCase))
                {
                    slicePath.Fill = Brushes.Transparent;
                }
            };

            if (capturedId == "frandom")
            {
                AttachLongPressQuickPickBehavior(slicePath);
            }
            else
            {
                slicePath.PointerPressed += (_, e) =>
                {
                    if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(slicePath).Properties.IsLeftButtonPressed) return;
                    iconScale.ScaleX = 0.92;
                    iconScale.ScaleY = 0.92;
                    e.Handled = true;
                    ExecuteRadialSlotAction(capturedId);
                };
                slicePath.PointerReleased += (_, _) =>
                {
                    iconScale.ScaleX = 1.0;
                    iconScale.ScaleY = 1.0;
                };
            }

            iconsCanvas.Children.Add(slicePath);
            Canvas.SetLeft(iconText, ix - 18);
            Canvas.SetTop(iconText, iy - 14);
            iconsCanvas.Children.Add(iconText);
            _radialSlotVisuals.Add((capturedId, slicePath, iconText));
        }

        _radialRingLayer.Children.Add(iconsCanvas);
        Canvas.SetLeft(_radialRingLayer, cx - outerDiscR);
        Canvas.SetTop(_radialRingLayer, cy - outerDiscR);
        RadialBallCanvas.Children.Add(_radialRingLayer);

        // 中心悬浮圆球容器：采用中性抬升卡片层（深色 #2C2C2C / 浅色 #FFFFFF）。
        var ballFill = isDark
            ? new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0.0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1.0, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(Color.Parse("#FA313131"), 0.0),
                    new GradientStop(Color.Parse("#FA2C2C2C"), 0.65),
                    new GradientStop(Color.Parse("#FC272727"), 1.0)
                ]
            }
            : new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0.5, 0.0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0.5, 1.0, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(Color.Parse("#FCFFFFFF"), 0.0),
                    new GradientStop(Color.Parse("#FBFBFBFB"), 0.65),
                    new GradientStop(Color.Parse("#FAF6F6F6"), 1.0)
                ]
            };

        _radialCenterLogo = new BrandLogoIcon
        {
            Width = ballSize * 0.56,
            Height = ballSize * 0.56,
            Foreground = new SolidColorBrush(isDark ? Color.Parse("#FFF3F3F3") : Color.Parse("#FF1C1C1C")),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 1.0,
            IsHitTestVisible = false
        };

        _radialCloseRotate = new RotateTransform(0);
        _radialCenterCloseIcon = new TextBlock
        {
            Text = FluentIcons.DismissFilled,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = Math.Round(ballSize * 0.36),
            Foreground = new SolidColorBrush(isDark ? Color.Parse("#FFF3F3F3") : Color.Parse("#FF1C1C1C")),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            RenderTransform = _radialCloseRotate,
            Opacity = 0.0,
            IsHitTestVisible = false
        };

        var centerStack = new Grid();
        if (_radialCenterLogo is not null) centerStack.Children.Add(_radialCenterLogo);
        centerStack.Children.Add(_radialCenterCloseIcon);
        // 内描边装饰环。
        centerStack.Children.Add(new Border
        {
            Margin = new Thickness(1),
            CornerRadius = new CornerRadius(ballRadius - 1),
            BorderBrush = new SolidColorBrush(isDark ? Color.Parse("#18FFFFFF") : Color.Parse("#CCFFFFFF")),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false
        });

        _radialCenterScale = new ScaleTransform(1.0, 1.0);
        _radialCenterBall = new Border
        {
            Width = ballSize,
            Height = ballSize,
            CornerRadius = new CornerRadius(ballRadius),
            Background = ballFill,
            BorderBrush = new SolidColorBrush(isDark ? Color.Parse("#24FFFFFF") : Color.Parse("#22000000")),
            BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(
                new BoxShadow { OffsetX = 0, OffsetY = 5, Blur = 16, Spread = 0, Color = isDark ? Color.Parse("#4A000000") : Color.Parse("#1E000000") },
                [new BoxShadow { OffsetX = 0, OffsetY = 1, Blur = 4, Spread = 0, Color = isDark ? Color.Parse("#2A000000") : Color.Parse("#10000000") }]),
            RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            RenderTransform = _radialCenterScale,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = centerStack
        };

        AttachRadialBallDragAndTap(_radialCenterBall);
        Canvas.SetLeft(_radialCenterBall, cx - ballRadius);
        Canvas.SetTop(_radialCenterBall, cy - ballRadius);
        RadialBallCanvas.Children.Add(_radialCenterBall);

        // 中心球右上角状态提示点。
        _radialStatusDot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Stroke = new SolidColorBrush(isDark ? Color.Parse("#FF202020") : Colors.White),
            StrokeThickness = 1.4,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(_radialStatusDot, cx + ballRadius * 0.56);
        Canvas.SetTop(_radialStatusDot, cy - ballRadius * 0.80);
        RadialBallCanvas.Children.Add(_radialStatusDot);

        SyncRadialStatusDot();
        RefreshActiveToolVisuals();
        ApplyRadialAnimationFrame(_isRadialExpanded ? 1.0 : 0.0);
    }

    /// <summary>
    /// 绑定中心球体的原生 DWM 拖拽与点击展开逻辑：移动超过 5px 时移交系统标题栏拖拽，点击则切换展开态。
    /// </summary>
    private void AttachRadialBallDragAndTap(Border ball)
    {
        ball.PointerEntered += (_, _) =>
        {
            if (_radialCenterScale is not null && !_ballPointerDown)
            {
                _radialCenterScale.ScaleX = 1.06;
                _radialCenterScale.ScaleY = 1.06;
            }
            if (!_isRadialExpanded)
            {
                Opacity = Math.Max(_settings.RadialIdleOpacity, 0.96);
            }
        };

        ball.PointerExited += (_, _) =>
        {
            if (_radialCenterScale is not null && !_ballPointerDown)
            {
                _radialCenterScale.ScaleX = 1.0;
                _radialCenterScale.ScaleY = 1.0;
            }
            if (!_isRadialExpanded && !_ballPointerDown)
            {
                Opacity = _settings.RadialIdleOpacity;
            }
        };

        ball.PointerPressed += (_, e) =>
        {
            var props = e.GetCurrentPoint(ball).Properties;
            if (props.IsRightButtonPressed)
            {
                e.Handled = true;
                App.CurrentApp.ShowSettingsWindow("appearance");
                return;
            }

            if (!props.IsLeftButtonPressed) return;

            _ballPointerDown = true;
            _ballNativeDragTriggered = false;
            _ballDownCursorPx = Win32WindowHelper.GetCursorScreenPosPx();
            if (_radialCenterScale is not null)
            {
                _radialCenterScale.ScaleX = 0.93;
                _radialCenterScale.ScaleY = 0.93;
            }
            Opacity = 0.98;
            e.Pointer.Capture(ball);
            e.Handled = true;
        };

        ball.PointerMoved += (_, e) =>
        {
            if (!_ballPointerDown || _ballNativeDragTriggered) return;

            var cur = Win32WindowHelper.GetCursorScreenPosPx();
            if (Math.Abs(cur.X - _ballDownCursorPx.X) <= 5 && Math.Abs(cur.Y - _ballDownCursorPx.Y) <= 5)
            {
                return;
            }

            _ballNativeDragTriggered = true;
            _ballPointerDown = false;
            _radialOriginBeforeShift = null;
            CloseSecondaryPopup();
            e.Pointer.Capture(null);
            if (_radialCenterScale is not null)
            {
                _radialCenterScale.ScaleX = 1.0;
                _radialCenterScale.ScaleY = 1.0;
            }

            var hwnd = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (hwnd != nint.Zero)
            {
                // 移交 Windows DWM 原生接管窗口拖动（同步阻塞至松开左键）。
                Win32WindowHelper.BeginNativeCaptionDrag(hwnd);

                if (Win32WindowHelper.GetWindowRect(hwnd, out var rect))
                {
                    Position = new PixelPoint(rect.Left, rect.Top);
                }
                ApplyPostDragSnapAndIslandAvoidance();
                App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();
                Opacity = _isRadialExpanded ? _settings.ToolbarOpacity : _settings.RadialIdleOpacity;
            }
            e.Handled = true;
        };

        ball.PointerReleased += (_, e) =>
        {
            if (!_ballPointerDown) return;

            _ballPointerDown = false;
            e.Pointer.Capture(null);
            if (_radialCenterScale is not null)
            {
                _radialCenterScale.ScaleX = 1.0;
                _radialCenterScale.ScaleY = 1.0;
            }
            e.Handled = true;

            if (!_ballNativeDragTriggered)
            {
                if (_isRadialExpanded)
                {
                    CollapseRadialBall();
                }
                else
                {
                    ExpandRadialBall();
                }
                App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();
            }
        };
    }

    private void ExpandRadialBall()
    {
        _isRadialExpanded = true;
        Opacity = _settings.ToolbarOpacity;

        if (_settings.RadialEdgeExpandPolicy == RadialEdgeExpandPolicy.ShiftInsideFullRing)
        {
            ShiftInsideScreenIfNeeded();
        }

        StartRadialAnimation(target: 1.0);
    }

    private void CollapseRadialBall()
    {
        _isRadialExpanded = false;
        CloseSecondaryPopup();
        StartRadialAnimation(target: 0.0);

        if (_radialOriginBeforeShift.HasValue)
        {
            Position = _radialOriginBeforeShift.Value;
            _radialOriginBeforeShift = null;
        }
    }

    private void StartRadialAnimation(double target)
    {
        _radialAnimTarget = target;
        if (!_settings.AnimationsEnabled)
        {
            _radialAnimTimer.Stop();
            ApplyRadialAnimationFrame(target);
            if (target <= 0.001) Opacity = _settings.RadialIdleOpacity;
            return;
        }

        _radialAnimLastMs = _animClock.Elapsed.TotalMilliseconds;
        if (_radialRingLayer is not null && target > 0)
        {
            _radialRingLayer.IsVisible = true;
        }
        if (!_radialAnimTimer.IsEnabled)
        {
            _radialAnimTimer.Start();
        }
    }

    private void OnRadialAnimationTick(object? sender, EventArgs e)
    {
        var nowMs = _animClock.Elapsed.TotalMilliseconds;
        var dtMs = Math.Clamp(nowMs - _radialAnimLastMs, 1.0, 40.0);
        _radialAnimLastMs = nowMs;

        var durationMs = _radialAnimTarget > _radialAnimProgress ? 185.0 : 145.0;
        var step = dtMs / durationMs;

        if (_radialAnimTarget > _radialAnimProgress)
        {
            _radialAnimProgress = Math.Min(1.0, _radialAnimProgress + step);
        }
        else
        {
            _radialAnimProgress = Math.Max(0.0, _radialAnimProgress - step);
        }

        ApplyRadialAnimationFrame(_radialAnimProgress);

        if (Math.Abs(_radialAnimProgress - _radialAnimTarget) < 0.001)
        {
            _radialAnimProgress = _radialAnimTarget;
            ApplyRadialAnimationFrame(_radialAnimProgress);
            _radialAnimTimer.Stop();
            if (!_isRadialExpanded)
            {
                Opacity = _settings.RadialIdleOpacity;
            }
        }
    }

    private void ApplyRadialAnimationFrame(double t)
    {
        _radialAnimProgress = Math.Clamp(t, 0.0, 1.0);
        if (_radialRingLayer is null || _radialRingScale is null) return;

        // 展开使用带轻微过冲的 BackOut 曲线，收起使用 CubicOut 曲线。
        double scale;
        if (_radialAnimTarget >= 0.5)
        {
            var inv = 1.0 - _radialAnimProgress;
            var back = 1.0 + 1.25 * Math.Pow(-inv, 3) + 0.25 * Math.Pow(-inv, 2);
            scale = 0.44 + 0.56 * back;
        }
        else
        {
            var eased = 1.0 - Math.Pow(1.0 - _radialAnimProgress, 3);
            scale = 0.44 + 0.56 * eased;
        }

        _radialRingScale.ScaleX = scale;
        _radialRingScale.ScaleY = scale;
        _radialRingLayer.Opacity = Math.Clamp(_radialAnimProgress * 1.15, 0.0, 1.0);
        _radialRingLayer.IsVisible = _radialAnimProgress > 0.01;

        if (_radialCenterLogo is not null)
        {
            _radialCenterLogo.Opacity = Math.Clamp(1.0 - _radialAnimProgress * 1.6, 0.0, 1.0);
        }
        if (_radialCenterCloseIcon is not null && _radialCloseRotate is not null)
        {
            _radialCenterCloseIcon.Opacity = Math.Clamp((_radialAnimProgress - 0.25) * 1.35, 0.0, 1.0);
            _radialCloseRotate.Angle = (1.0 - _radialAnimProgress) * -75.0;
        }
        if (_radialCenterBall is not null)
        {
            var accent = ResolveAccentColor();
            var isDark = ActualThemeVariant == ThemeVariant.Dark;
            _radialCenterBall.BorderBrush = _radialAnimProgress > 0.5
                ? new SolidColorBrush(Color.FromArgb(200, accent.R, accent.G, accent.B))
                : new SolidColorBrush(isDark ? Color.Parse("#54FFFFFF") : Color.Parse("#38000000"));
        }
        UpdateWindowClickRegion();
    }

    private (int WidthPx, int HeightPx) GetRadialWindowSizePx(double scale) =>
        ((int)Math.Ceiling(_radialCanvasDip * scale), (int)Math.Ceiling((_radialCanvasDip + 16.0) * scale));

    private void PositionRadialBallSafely(bool preferSavedCenter)
    {
        var screen = Screens.Primary;
        if (screen is null) return;

        var wa = GetEffectiveScreenArea(screen);
        var dpi = Math.Max(0.5, screen.Scaling);
        _cachedDpiScale = dpi;

        var (winWpx, winHpx) = GetRadialWindowSizePx(dpi);
        var ballRpx = (int)Math.Round(_radialBallRadiusDip * dpi);
        var marginPx = (int)Math.Round(12 * dpi);
        var minCx = wa.X + ballRpx + marginPx;
        var maxCx = Math.Max(minCx, wa.Right - ballRpx - marginPx);
        var minCy = wa.Y + ballRpx + marginPx;
        var maxCy = Math.Max(minCy, wa.Bottom - ballRpx - marginPx);

        int cx;
        int cy;
        if (preferSavedCenter && _lastRadialCenterScreenPx is { } saved)
        {
            cx = Math.Clamp(saved.X, minCx, maxCx);
            cy = Math.Clamp(saved.Y, minCy, maxCy);
        }
        else
        {
            cx = Math.Clamp(wa.Right - ballRpx - (int)Math.Round(28 * dpi), minCx, maxCx);
            cy = Math.Clamp(wa.Y + (int)Math.Round(wa.Height * 0.52), minCy, maxCy);
        }

        var island = App.CurrentApp.FabricBus.LatestIslandBounds;
        if (island is { IsVisible: true })
        {
            var r = island.PhysicalRect;
            if (cx + ballRpx > r.Left && cx - ballRpx < r.Right &&
                cy + ballRpx > r.Top && cy - ballRpx < r.Bottom)
            {
                cy = Math.Clamp(r.Bottom + ballRpx + (int)Math.Round(12 * dpi), minCy, maxCy);
            }
        }

        Position = new PixelPoint(cx - winWpx / 2, cy - winHpx / 2);
        _lastRadialCenterScreenPx = new PixelPoint(cx, cy);
        _radialOriginBeforeShift = null;
    }

    private void ShiftInsideScreenIfNeeded()
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        var wa = GetEffectiveScreenArea(screen);
        var scale = screen.Scaling;
        var (winWpx, winHpx) = GetRadialWindowSizePx(scale);

        var clampedX = Math.Clamp(Position.X, wa.X + 4, Math.Max(wa.X + 4, wa.Right - winWpx - 4));
        var clampedY = Math.Clamp(Position.Y, wa.Y + 4, Math.Max(wa.Y + 4, wa.Bottom - winHpx - 4));
        if (clampedX != Position.X || clampedY != Position.Y)
        {
            _radialOriginBeforeShift = Position;
            Position = new PixelPoint(clampedX, clampedY);
        }
    }

    private void ExecuteRadialSlotAction(string toolId)
    {
        switch (toolId)
        {
            case "select":
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Select);
                break;
            case "pen":
                if (App.CurrentApp.DesktopAnnotationSession.ActiveTool == CanvasWorkTool.Pen)
                {
                    OpenPenPopup();
                    return;
                }
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Pen);
                break;
            case "eraser":
                if (App.CurrentApp.DesktopAnnotationSession.ActiveTool == CanvasWorkTool.Eraser)
                {
                    OpenEraserPopup();
                    return;
                }
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Eraser);
                break;
            case "clear":
                App.CurrentApp.ClearDesktopAnnotation();
                break;
            case "whiteboard":
                App.CurrentApp.OpenWhiteboard();
                break;
            case "booth":
                App.CurrentApp.OpenVideoBooth();
                break;
            case "frandom":
                App.CurrentApp.ShowFRandomWindow("rollcall");
                break;
            case "timer":
                App.CurrentApp.ShowTimer();
                break;
            case "screenshot":
                App.CurrentApp.StartScreenCapture();
                break;
            case "freeze":
                App.CurrentApp.ToggleScreenFreeze();
                break;
            case "shapes":
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Shape);
                OpenShapesPopup();
                return;
            case "undo":
                App.CurrentApp.UndoDesktopAnnotation();
                break;
            case "settings":
                App.CurrentApp.ShowSettingsWindow();
                break;
            case "toggleClassicBar":
                _settings.ToolbarMode = ToolbarMode.ClassicBar;
                _isRadialExpanded = false;
                _ = App.CurrentApp.SettingsService.SaveAsync(_settings, ["appearance.toolbarMode"]);
                return;
        }

        RefreshActiveToolVisuals();
        if (_settings.RadialAutoCollapseOnAction && _isRadialExpanded)
        {
            CollapseRadialBall();
        }
    }

    private void OpenPenPopup() => ShowDetachedFlyout(ToolFlyoutKind.Pen, null);
    private void OpenEraserPopup() => ShowDetachedFlyout(ToolFlyoutKind.Eraser, null);
    private void OpenShapesPopup() => ShowDetachedFlyout(ToolFlyoutKind.Shapes, null);
    private void OpenMoreToolsPopup() => ShowDetachedFlyout(ToolFlyoutKind.More, null);

    private void ShowDetachedFlyout(ToolFlyoutKind kind, Control? sourceControl = null)
    {
        _toolFlyoutWindow ??= CreateToolFlyoutWindow();
        var anchor = GetCurrentAnchorRectPx(sourceControl);
        _toolFlyoutWindow.ShowOrToggle(kind, anchor, preferHorizontalSide: EffectiveIsRadialMode());
    }

    private ToolFlyoutPopupWindow CreateToolFlyoutWindow()
    {
        var win = new ToolFlyoutPopupWindow();
        win.ToolVisualStateChanged += () => Dispatcher.UIThread.Post(RefreshActiveToolVisuals);
        return win;
    }

    private PixelRect GetCurrentAnchorRectPx(Control? sourceControl = null)
    {
        var hwnd = TryGetPlatformHandle()?.Handle ?? nint.Zero;
        var scale = Screens.Primary?.Scaling ?? 1.0;

        // 经典模式优先以触发按钮为锚点，未传入按钮时回退到可见批注栏本体矩形。
        if (!EffectiveIsRadialMode())
        {
            var anchorControl = sourceControl is { Bounds.Width: > 0 } ? sourceControl : ClassicBarPanel;
            if (anchorControl.Bounds.Width > 0)
            {
                var topLeftPx = anchorControl.PointToScreen(new Point(0, 0));
                var wPx = Math.Max(36, (int)Math.Ceiling(anchorControl.Bounds.Width * scale));
                var hPx = Math.Max(36, (int)Math.Ceiling(anchorControl.Bounds.Height * scale));
                return new PixelRect(topLeftPx.X, topLeftPx.Y, wPx, hPx);
            }
        }

        PixelRect rawRect;
        if (hwnd != nint.Zero && Win32WindowHelper.GetWindowRect(hwnd, out var rect))
        {
            rawRect = new PixelRect(rect.Left, rect.Top, Math.Max(40, rect.Right - rect.Left), Math.Max(40, rect.Bottom - rect.Top));
        }
        else
        {
            rawRect = new PixelRect(
                Position.X,
                Position.Y,
                Math.Max(40, (int)Math.Ceiling(Bounds.Width * scale)),
                Math.Max(40, (int)Math.Ceiling(Bounds.Height * scale)));
        }

        // 环形模式下精确剥离窗口外围透明投影留白，返回真实大圆盘边界使二级菜单紧贴圆盘侧边弹出
        if (EffectiveIsRadialMode())
        {
            var cx = rawRect.X + rawRect.Width / 2;
            var cy = rawRect.Y + rawRect.Height / 2;
            var rPx = (int)Math.Round((_isRadialExpanded ? _radialOuterDiscDip : _radialBallRadiusDip) * scale);
            return new PixelRect(cx - rPx, cy - rPx, rPx * 2, rPx * 2);
        }

        return rawRect;
    }

    private IBrush CreateActivePizzaSliceBrush()
    {
        var accent = ResolveAccentColor();
        return new SolidColorBrush(Color.FromArgb(242, accent.R, accent.G, accent.B));
    }

    private static PathGeometry BuildPizzaSliceGeometry(
        double cx,
        double cy,
        double innerR,
        double outerR,
        double startDeg,
        double endDeg)
    {
        var startRad = startDeg * Math.PI / 180.0;
        var endRad = endDeg * Math.PI / 180.0;
        var isLargeArc = (endDeg - startDeg) > 180.0;

        var p1 = new Point(cx + outerR * Math.Cos(startRad), cy + outerR * Math.Sin(startRad));
        var p2 = new Point(cx + outerR * Math.Cos(endRad), cy + outerR * Math.Sin(endRad));
        var p3 = new Point(cx + innerR * Math.Cos(endRad), cy + innerR * Math.Sin(endRad));
        var p4 = new Point(cx + innerR * Math.Cos(startRad), cy + innerR * Math.Sin(startRad));

        var figure = new PathFigure { StartPoint = p1, IsClosed = true, IsFilled = true };
        figure.Segments!.Add(new ArcSegment
        {
            Point = p2,
            Size = new Size(outerR, outerR),
            IsLargeArc = isLargeArc,
            SweepDirection = SweepDirection.Clockwise
        });
        figure.Segments.Add(new LineSegment { Point = p3 });
        figure.Segments.Add(new ArcSegment
        {
            Point = p4,
            Size = new Size(innerR, innerR),
            IsLargeArc = isLargeArc,
            SweepDirection = SweepDirection.CounterClockwise
        });

        var geom = new PathGeometry();
        geom.Figures!.Add(figure);
        return geom;
    }

    private void CloseSecondaryPopup() => _toolFlyoutWindow?.Dismiss();

    private void AttachLongPressQuickPickBehavior(InputElement triggerElement)
    {
        triggerElement.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

            _isHoldingFRandom = true;
            _quickPickRailActive = false;
            _holdStartUtc = DateTimeOffset.UtcNow;
            _holdOrigin = e.GetPosition(this);
            _selectedQuickPickCount = _quickPickPresets[0];

            if (_settings.FRandomLongPressSlideQuickPick)
            {
                LongPressChargeBar.IsVisible = !EffectiveIsRadialMode();
                LongPressChargeBar.Value = 0;
                _longPressTimer.Start();
            }

            e.Pointer.Capture(triggerElement);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        triggerElement.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (!_isHoldingFRandom || !_quickPickRailActive) return;

            var pos = e.GetPosition(this);
            var deltaY = _holdOrigin.Y - pos.Y;
            var stepIndex = Math.Clamp((int)Math.Floor(Math.Max(0, deltaY) / 28.0), 0, _quickPickPresets.Count - 1);
            var nextCount = _quickPickPresets[stepIndex];
            if (nextCount != _selectedQuickPickCount)
            {
                _selectedQuickPickCount = nextCount;
                RefreshQuickPickRailVisuals();
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        triggerElement.AddHandler(PointerReleasedEvent, async (_, e) =>
        {
            if (!_isHoldingFRandom) return;

            e.Pointer.Capture(null);
            var wasRailActive = _quickPickRailActive;
            var pickedCount = _selectedQuickPickCount;
            DismissQuickPickRail();
            if (_isRadialExpanded && _settings.RadialAutoCollapseOnAction)
            {
                CollapseRadialBall();
            }

            if (wasRailActive)
            {
                await App.CurrentApp.TriggerQuickPickAsync(pickedCount);
            }
            else
            {
                App.CurrentApp.ShowFRandomWindow("rollcall");
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    private void OnLongPressChargeTick(object? sender, EventArgs e)
    {
        if (!_isHoldingFRandom)
        {
            _longPressTimer.Stop();
            return;
        }

        var elapsedMs = (DateTimeOffset.UtcNow - _holdStartUtc).TotalMilliseconds;
        LongPressChargeBar.Value = Math.Clamp(elapsedMs / 350.0 * 100.0, 0, 100);

        if (elapsedMs >= 350.0 && !_quickPickRailActive)
        {
            _quickPickRailActive = true;
            _longPressTimer.Stop();
            LongPressChargeBar.IsVisible = false;
            QuickPickRailPanel.IsVisible = true;
            if (!EffectiveIsRadialMode())
            {
                ConfigureClassicViewportBounds();
            }
            RefreshQuickPickRailVisuals();
        }
    }

    private void RefreshQuickPickRailVisuals()
    {
        QuickPickBadgeText.Text = $"{_selectedQuickPickCount}人";
        QuickPickCountItemsPanel.Children.Clear();
        var accent = ResolveAccentBrush();

        foreach (var count in _quickPickPresets.AsEnumerable().Reverse())
        {
            var isSelected = count == _selectedQuickPickCount;
            QuickPickCountItemsPanel.Children.Add(new Border
            {
                Width = 50,
                Height = 26,
                CornerRadius = new CornerRadius(8),
                Background = isSelected ? accent : ResolveSubtleBrush(),
                Child = new TextBlock
                {
                    Text = $"{count} 人",
                    Foreground = isSelected ? Brushes.White : ResolvePrimaryTextBrush(),
                    FontSize = 12,
                    FontWeight = isSelected ? FontWeight.Bold : FontWeight.Normal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
        }
    }

    private void DismissQuickPickRail()
    {
        var wasVisible = QuickPickRailPanel.IsVisible;
        _isHoldingFRandom = false;
        _quickPickRailActive = false;
        _longPressTimer.Stop();
        LongPressChargeBar.IsVisible = false;
        LongPressChargeBar.Value = 0;
        QuickPickRailPanel.IsVisible = false;
        if (wasVisible && !EffectiveIsRadialMode())
        {
            ConfigureClassicViewportBounds();
        }
    }

    private void UpdateStatusIndicators()
    {
        BusStatusDot.IsVisible = _settings.StatusIndicatorEnabled && _settings.StatusIndicatorShowFabricBus;
        BusStatusDot.Fill = App.CurrentApp.FabricBus.IsConnected
            ? new SolidColorBrush(Color.Parse("#FF10B981"))
            : new SolidColorBrush(Color.Parse("#FF94A3B8"));

        PptStatusDot.IsVisible = _settings.StatusIndicatorEnabled &&
                                 _settings.StatusIndicatorShowPpt &&
                                 _isInPptSlideshow;

        SyncRadialStatusDot();
    }

    private void SyncRadialStatusDot()
    {
        if (_radialStatusDot is null) return;
        _radialStatusDot.IsVisible = _settings.StatusIndicatorEnabled &&
                                     (_settings.StatusIndicatorShowFabricBus || _isInPptSlideshow);
        var dotColor = _isInPptSlideshow
            ? Color.Parse("#FFF59E0B")
            : App.CurrentApp.FabricBus.IsConnected
                ? Color.Parse("#FF10B981")
                : Color.Parse("#FF94A3B8");
        _radialStatusDot.Fill = new SolidColorBrush(dotColor);
    }

    private void PositionToConfiguredPlacement()
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        var wa = GetEffectiveScreenArea(screen);
        var scale = screen.Scaling;
        _cachedDpiScale = Math.Max(0.5, scale);

        if (EffectiveIsRadialMode())
        {
            PositionRadialBallSafely(preferSavedCenter: false);
            return;
        }

        ConfigureClassicViewportBounds();
        var barEstDip = _classicBarHeightDip + (_isFolded ? 0.0 : Math.Max(360.0, _classicExpandFullWidth));
        var desiredOffset = _settings.StartupPlacement switch
        {
            ToolbarPlacement.BottomLeft => -(_classicViewportWidthDip - barEstDip) * 0.5 + 24.0,
            ToolbarPlacement.BottomRight => (_classicViewportWidthDip - barEstDip) * 0.5 - 24.0,
            _ => 0.0
        };
        _classicUserOffsetDip = ClampClassicOffsetDip(desiredOffset);
        _classicBarUserTransform.X = _classicUserOffsetDip;

        var winHpx = (int)Math.Ceiling(Height * scale);
        var y = wa.Y + Math.Max(48, wa.Height - winHpx - (int)Math.Round(22 * scale));
        Position = new PixelPoint(wa.X, y);
    }

    private void PositionToBottomCenter()
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        var wa = GetEffectiveScreenArea(screen);
        var scale = screen.Scaling;
        _cachedDpiScale = Math.Max(0.5, scale);

        ConfigureClassicViewportBounds();
        _classicUserOffsetDip = 0.0;
        _classicBarUserTransform.X = 0.0;
        var winHpx = (int)Math.Ceiling(Height * scale);
        var bottomGapDip = _isInPptSlideshow ? 10.0 : 22.0;
        var y = wa.Y + Math.Max(48, wa.Height - winHpx - (int)Math.Round(bottomGapDip * scale));
        Position = new PixelPoint(wa.X, y);
        _isBottomEdgeWeakened = false;
        SyncClassicEdgeWeakenOpacity();
        UpdateWindowClickRegion();
    }

    private void ApplyPostDragSnapAndIslandAvoidance()
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        var wa = GetEffectiveScreenArea(screen);
        var scale = screen.Scaling;
        _cachedDpiScale = Math.Max(0.5, scale);
        var myW = Math.Max(64, (int)Math.Ceiling(Bounds.Width * scale));
        var myH = Math.Max(64, (int)Math.Ceiling(Bounds.Height * scale));

        if (EffectiveIsRadialMode())
        {
            var (radialWpx, radialHpx) = GetRadialWindowSizePx(scale);
            var ballRpx = (int)Math.Round(_radialBallRadiusDip * scale);
            var halfW = radialWpx / 2;
            var halfH = radialHpx / 2;
            var minCenterX = wa.X + ballRpx + 6;
            var maxCenterX = wa.Right - ballRpx - 6;
            var minCenterY = wa.Y + ballRpx + 6;
            var maxCenterY = wa.Bottom - ballRpx - 6;

            var cx = Math.Clamp(Position.X + halfW, minCenterX, Math.Max(minCenterX, maxCenterX));
            var cy = Math.Clamp(Position.Y + halfH, minCenterY, Math.Max(minCenterY, maxCenterY));

            var island = App.CurrentApp.FabricBus.LatestIslandBounds;
            if (island is { IsVisible: true })
            {
                var r = island.PhysicalRect;
                if (cx + ballRpx > r.Left && cx - ballRpx < r.Right &&
                    cy + ballRpx > r.Top && cy - ballRpx < r.Bottom)
                {
                    cy = r.Bottom + ballRpx + (int)Math.Round(12 * scale);
                }
            }

            var visibleCenter = new PixelPoint(cx, cy);
            if (_settings.RadialEdgeSnapMode != RadialEdgeSnapMode.Free)
            {
                var snapZone = (int)Math.Round(68 * scale);
                var peekOffset = _settings.RadialEdgeSnapMode == RadialEdgeSnapMode.SnapHalfPeek
                    ? (int)Math.Round(ballRpx * 0.72)
                    : 0;
                if (cx - wa.X <= snapZone)
                {
                    cx = wa.X + ballRpx + 6 - peekOffset;
                    if (peekOffset == 0) visibleCenter = new PixelPoint(cx, cy);
                }
                else if (wa.Right - cx <= snapZone)
                {
                    cx = wa.Right - ballRpx - 6 + peekOffset;
                    if (peekOffset == 0) visibleCenter = new PixelPoint(cx, cy);
                }
            }

            _lastRadialCenterScreenPx = visibleCenter;
            Position = new PixelPoint(cx - halfW, cy - halfH);
            return;
        }

        if (Math.Abs(_classicUserOffsetDip) <= 36.0)
        {
            _classicUserOffsetDip = 0.0;
        }
        _classicUserOffsetDip = ClampClassicOffsetDip(_classicUserOffsetDip);
        _classicBarUserTransform.X = _classicUserOffsetDip;

        var winHpx = (int)Math.Ceiling((!double.IsNaN(Height) && Height > 20 ? Height : myH / scale) * scale);
        var maxBottomY = GetMaxClassicWindowY(wa, winHpx, scale);
        var y = Math.Clamp(Position.Y, wa.Y + 4, maxBottomY);

        var islandBounds = App.CurrentApp.FabricBus.LatestIslandBounds;
        if (islandBounds is { IsVisible: true })
        {
            var r = islandBounds.PhysicalRect;
            var expandW = ClassicExpandClipHost.IsVisible ? _classicExpandFullWidth + 3.0 : 0.0;
            var barWpx = (_classicBarHeightDip + expandW) * scale;
            var barCenterPx = wa.X + wa.Width * 0.5 + _classicUserOffsetDip * scale;
            var barLeftPx = barCenterPx - barWpx * 0.5;
            var barRightPx = barCenterPx + barWpx * 0.5;
            var barBottomPx = y + winHpx - (int)Math.Round(8 * scale);
            var barTopPx = barBottomPx - (int)Math.Round(_classicBarHeightDip * scale);

            if (barLeftPx < r.Right && barRightPx > r.Left && barTopPx < r.Bottom && barBottomPx > r.Top)
            {
                var barTopOffsetInWin = Math.Max(0, winHpx - (int)Math.Round((_classicBarHeightDip + 8.0) * scale));
                y = Math.Clamp(r.Bottom + (int)Math.Round(12 * scale) - barTopOffsetInWin, wa.Y + 4, Math.Max(wa.Y + 4, maxBottomY));
            }
        }

        Position = new PixelPoint(wa.X, y);
        UpdateBottomEdgeWeakenState();
        UpdateWindowClickRegion();
    }

    private Color ResolveAccentColor()
    {
        if (App.CurrentApp.TryFindResource("SystemAccentColor", ActualThemeVariant, out var obj) && obj is Color c)
        {
            return c;
        }
        return Color.Parse("#FF0078D4");
    }

    private IBrush ResolveAccentBrush() => new SolidColorBrush(ResolveAccentColor());

    private IBrush ResolvePrimaryTextBrush() =>
        ActualThemeVariant == ThemeVariant.Dark
            ? new SolidColorBrush(Color.Parse("#FFF3F6FA"))
            : new SolidColorBrush(Color.Parse("#FF1C2430"));

    private IBrush ResolveSubtleBrush() =>
        ActualThemeVariant == ThemeVariant.Dark
            ? new SolidColorBrush(Color.Parse("#22FFFFFF"))
            : new SolidColorBrush(Color.Parse("#14000000"));

    private void OnDragGripPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        BeginClassicDragTracking(fromRoot: false);
        e.Pointer.Capture(ClassicDragGrip);
        e.Handled = true;
    }

    private void OnDragGripPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_gripPointerDown || _classicDragFromRoot) return;
        UpdateClassicDragTracking();
        e.Handled = true;
    }

    private void OnDragGripPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_gripPointerDown || _classicDragFromRoot) return;
        var wasDragged = _gripDragged;
        _gripPointerDown = false;
        _gripDragged = false;
        e.Pointer.Capture(null);
        if (wasDragged)
        {
            ApplyPostDragSnapAndIslandAvoidance();
            App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();
        }
        else
        {
            SetFolded(!_isFolded, triggeredByUserExpand: _isFolded);
        }
        e.Handled = true;
    }

    private void OnRootPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed)
        {
            App.CurrentApp.ShowSettingsWindow();
            return;
        }

        if (props.IsLeftButtonPressed && !EffectiveIsRadialMode() && e.Source is Border)
        {
            BeginClassicDragTracking(fromRoot: true);
            e.Pointer.Capture(RootHost);
            e.Handled = true;
        }
    }

    private void OnRootPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_gripPointerDown || !_classicDragFromRoot) return;
        UpdateClassicDragTracking();
        e.Handled = true;
    }

    private void OnRootPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_gripPointerDown && _classicDragFromRoot)
        {
            var wasDragged = _gripDragged;
            _gripPointerDown = false;
            _gripDragged = false;
            e.Pointer.Capture(null);
            if (wasDragged)
            {
                ApplyPostDragSnapAndIslandAvoidance();
                App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();
            }
            e.Handled = true;
        }
    }

    private void BeginClassicDragTracking(bool fromRoot)
    {
        _gripPointerDown = true;
        _gripDragged = false;
        _classicDragFromRoot = fromRoot;
        _gripDownCursorPx = Win32WindowHelper.GetCursorScreenPosPx();
        _classicDragStartOffsetDip = _classicUserOffsetDip;
        _classicDragStartWinY = Position.Y;
    }

    private void UpdateClassicDragTracking()
    {
        var cur = Win32WindowHelper.GetCursorScreenPosPx();
        var dxPx = cur.X - _gripDownCursorPx.X;
        var dyPx = cur.Y - _gripDownCursorPx.Y;
        if (!_gripDragged)
        {
            if (Math.Abs(dxPx) < 5 && Math.Abs(dyPx) < 5) return;
            _gripDragged = true;
            CloseSecondaryPopup();
        }

        var screen = Screens.Primary;
        if (screen is null) return;
        var wa = GetEffectiveScreenArea(screen);
        var dpi = Math.Max(0.5, screen.Scaling);
        _cachedDpiScale = dpi;

        _classicUserOffsetDip = ClampClassicOffsetDip(_classicDragStartOffsetDip + dxPx / dpi);
        _classicBarUserTransform.X = _classicUserOffsetDip;

        var winHpx = (int)Math.Ceiling(Height * dpi);
        var maxBottomY = GetMaxClassicWindowY(wa, winHpx, dpi);
        var nextY = Math.Clamp(_classicDragStartWinY + dyPx, wa.Y + 4, maxBottomY);
        if (Position.X != wa.X || Position.Y != nextY)
        {
            Position = new PixelPoint(wa.X, nextY);
        }
        UpdateBottomEdgeWeakenState();
        UpdateWindowClickRegion();
    }

    private void EndClassicDragIfNeeded()
    {
        if (!_gripPointerDown) return;
        var wasDragged = _gripDragged;
        _gripPointerDown = false;
        _gripDragged = false;
        if (wasDragged && !EffectiveIsRadialMode())
        {
            ApplyPostDragSnapAndIslandAvoidance();
            App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();
        }
    }
}
