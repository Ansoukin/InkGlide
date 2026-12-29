using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;
using InkGlide.Platforms.Windows;
using InkGlide.Ppt.Models;

namespace InkGlide.Desktop.Views;

/// <summary>
/// PPT/WPS 放映专属双侧悬浮翻页控件窗（Zero-Flash SuiteToolbar + WS_EX_NOACTIVATE 不抢焦点）：
/// 实时显示页码、支持底/中双组翻页、闲置柔淡、页码速跳网格以及一键结束放映。
/// </summary>
public sealed partial class PptControlsOverlayWindow : Window
{
    public const string WindowId = "inkglide.ppt-controls";

    private readonly DispatcherTimer _idleFadeTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private PptSlideshowState _state = PptSlideshowState.Inactive;
    private bool _registeredZeroFlash;

    public event Action? PrevSlideRequested;
    public event Action? NextSlideRequested;
    public event Action<int>? GoToSlideRequested;
    public event Action? EndSlideshowRequested;

    public PptControlsOverlayWindow()
    {
        InitializeComponent();
        SetupIcons();

        _idleFadeTimer.Tick += (_, _) =>
        {
            _idleFadeTimer.Stop();
            if (App.CurrentApp.SettingsService.Current.PptFlipButtonsIdleFade && !JumpPagePopup.IsVisible)
            {
                Opacity = Math.Max(0.32, App.CurrentApp.SettingsService.Current.PptFlipButtonsOpacity * 0.55);
            }
        };

        PointerEntered += (_, _) => WakeOpacity();
        PointerPressed += (_, _) => WakeOpacity();

        Closed += async (_, _) =>
        {
            _idleFadeTimer.Stop();
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        ApplySettings(App.CurrentApp.SettingsService.Current);
        StretchToPrimaryMonitor();
    }

    private void SetupIcons()
    {
        SetGlyph(LeftMidPrevBtn, FluentIcons.ChevronLeftRegular, "上一页");
        SetGlyph(LeftMidNextBtn, FluentIcons.ChevronRightRegular, "下一页");
        SetGlyph(RightMidPrevBtn, FluentIcons.ChevronLeftRegular, "上一页");
        SetGlyph(RightMidNextBtn, FluentIcons.ChevronRightRegular, "下一页");
        SetGlyph(LeftBotPrevBtn, FluentIcons.ChevronLeftRegular, "上一页");
        SetGlyph(LeftBotNextBtn, FluentIcons.ChevronRightRegular, "下一页");
        SetGlyph(RightBotPrevBtn, FluentIcons.ChevronLeftRegular, "上一页");
        SetGlyph(RightBotNextBtn, FluentIcons.ChevronRightRegular, "下一页");
        SetGlyph(EndShowBtn, FluentIcons.DismissRegular, "结束放映");
    }

    private static void SetGlyph(Button btn, string glyph, string tip)
    {
        btn.Content = new TextBlock
        {
            Text = glyph,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 18,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(btn, tip);
    }

    public void UpdateSlideshowState(PptSlideshowState state)
    {
        _state = state;
        var text = $"{Math.Max(1, state.CurrentPosition)} / {Math.Max(1, state.TotalSlides)}";
        LeftPagePillBtn.Content = text;
        RightPagePillBtn.Content = text;
        JumpPopupHeader.Text = $"{state.PresentationName}（{state.ProviderName}）";

        if (state.IsActive)
        {
            ShowZeroFlash();
        }
        else
        {
            HideSlideshowControls();
        }
    }

    public void ApplySettings(InkGlideSettings settings)
    {
        LeftBottomCluster.IsVisible = settings.PptShowBottomFlipButtons;
        RightBottomCluster.IsVisible = settings.PptShowBottomFlipButtons;
        LeftMiddleCluster.IsVisible = settings.PptShowMiddleFlipButtons;
        RightMiddleCluster.IsVisible = settings.PptShowMiddleFlipButtons;
        Opacity = Math.Clamp(settings.PptFlipButtonsOpacity, 0.35, 1.0);
    }

    public void ShowZeroFlash()
    {
        StretchToPrimaryMonitor();
        ApplySettings(App.CurrentApp.SettingsService.Current);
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
                Win32InteropExtensions.SetNoActivateToolWindow(handle);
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

            WakeOpacity();
        }, DispatcherPriority.Loaded);
    }

    public async void HideSlideshowControls()
    {
        _idleFadeTimer.Stop();
        JumpPagePopup.IsVisible = false;
        if (_registeredZeroFlash)
        {
            _registeredZeroFlash = false;
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        }
        Hide();
    }

    private void WakeOpacity()
    {
        Opacity = Math.Clamp(App.CurrentApp.SettingsService.Current.PptFlipButtonsOpacity, 0.35, 1.0);
        _idleFadeTimer.Stop();
        if (App.CurrentApp.SettingsService.Current.PptFlipButtonsIdleFade)
        {
            _idleFadeTimer.Start();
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

    private void OnPrevSlideClick(object? sender, RoutedEventArgs e)
    {
        WakeOpacity();
        PrevSlideRequested?.Invoke();
    }

    private void OnNextSlideClick(object? sender, RoutedEventArgs e)
    {
        WakeOpacity();
        NextSlideRequested?.Invoke();
    }

    private void OnEndShowClick(object? sender, RoutedEventArgs e) => EndSlideshowRequested?.Invoke();

    private void OnToggleJumpPopupClick(object? sender, RoutedEventArgs e)
    {
        if (!App.CurrentApp.SettingsService.Current.PptLongPressFlipJumpPage)
        {
            return;
        }

        JumpPagePopup.IsVisible = !JumpPagePopup.IsVisible;
        if (JumpPagePopup.IsVisible)
        {
            JumpButtonsWrap.Children.Clear();
            var total = Math.Clamp(_state.TotalSlides, 1, 150);
            for (var i = 1; i <= total; i++)
            {
                var pageNum = i;
                var isCur = pageNum == _state.CurrentPosition;
                var b = new Button
                {
                    Width = 44,
                    Height = 36,
                    Margin = new Thickness(3),
                    CornerRadius = new CornerRadius(8),
                    Content = pageNum.ToString(),
                    Background = new SolidColorBrush(isCur ? Color.Parse("#FF0078D4") : Color.Parse("#22FFFFFF")),
                    Foreground = Brushes.White
                };
                b.Click += (_, _) =>
                {
                    JumpPagePopup.IsVisible = false;
                    GoToSlideRequested?.Invoke(pageNum);
                };
                JumpButtonsWrap.Children.Add(b);
            }
        }
    }

    private void OnCloseJumpPopupClick(object? sender, RoutedEventArgs e) => JumpPagePopup.IsVisible = false;
}
