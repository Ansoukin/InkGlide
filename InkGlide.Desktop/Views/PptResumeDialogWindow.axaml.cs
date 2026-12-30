using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

public sealed partial class PptResumeDialogWindow : Window
{
    public const string WindowId = "inkglide.ppt-resume-dialog";

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly ScaleTransform _cardScale = new(1.04, 1.04);

    private Action? _onConfirm;
    private Action? _onDecline;
    private double _animProgress;
    private double _lastFrameMs;
    private bool _isClosingAnim;
    private bool _animLoopActive;
    private bool _frameScheduled;
    private int _showGeneration;

    public PptResumeDialogWindow()
    {
        InitializeComponent();

        DialogCard.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        DialogCard.RenderTransform = _cardScale;

        CloseBtn.Content = new TextBlock
        {
            Text = FluentIcons.DismissRegular,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        DialogCard.SizeChanged += (_, _) => PositionCentered();
        SizeChanged += (_, _) => PositionCentered();
        ActualThemeVariantChanged += (_, _) => ApplyVisualTheme();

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
                e.Handled = true;
                BeginAnimatedDismiss(invokeDecline: false);
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                var action = _onConfirm;
                _onConfirm = null;
                _onDecline = null;
                BeginAnimatedDismiss(invokeDecline: false);
                action?.Invoke();
            }
        };

        Closed += async (_, _) =>
        {
            _animLoopActive = false;
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };
    }

    public void ShowPrompt(
        int targetPage,
        Action onConfirm,
        Action onDecline)
    {
        _onConfirm = onConfirm;
        _onDecline = onDecline;
        _isClosingAnim = false;
        _animProgress = 0;
        var showGen = ++_showGeneration;

        PromptText.Text = $"上次播放到了第 {targetPage} 页，是否立即跳转？";
        PrimaryBtn.Content = "是";
        SecondaryBtn.Content = "否";

        ApplyVisualTheme();

        Opacity = 1.0;
        DialogCard.Opacity = 0.0;
        _cardScale.ScaleX = 1.04;
        _cardScale.ScaleY = 1.04;

        if (!IsVisible)
        {
            Show();
        }

        Dispatcher.UIThread.Post(async () =>
        {
            if (showGen != _showGeneration || !IsVisible) return;
            PositionCentered();
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle != nint.Zero)
            {
                Win32InteropExtensions.SetNoActivateToolWindow(handle);
                await App.CurrentApp.ZOrderManager.RegisterAndShowZeroFlashAsync(
                    WindowId,
                    handle,
                    SuiteWindowRole.SuiteUtilityOverlay,
                    isOpaqueFullscreen: false,
                    activate: false);
                Win32WindowHelper.SetWindowPos(
                    handle,
                    Win32WindowHelper.HwndTopMost,
                    0, 0, 0, 0,
                    Win32WindowHelper.SwpNoMove | Win32WindowHelper.SwpNoSize | Win32WindowHelper.SwpNoActivate | Win32WindowHelper.SwpShowWindow);
            }

            if (showGen != _showGeneration || !IsVisible)
            {
                if (handle != nint.Zero)
                {
                    Win32WindowHelper.ShowWindow(handle, Win32WindowHelper.SwHide);
                }
                return;
            }

            App.CurrentApp.WindowCoordinator.RestackAll();
        }, DispatcherPriority.Render);

        StartFrameLoop();
    }

    public void DismissSilently()
    {
        _showGeneration++;
        _animLoopActive = false;
        _isClosingAnim = false;
        _onConfirm = null;
        _onDecline = null;
        if (IsVisible)
        {
            Hide();
        }
    }

    private void BeginAnimatedDismiss(bool invokeDecline)
    {
        var decline = invokeDecline ? _onDecline : null;
        _onConfirm = null;
        _onDecline = null;
        decline?.Invoke();

        if (!IsVisible)
        {
            _animLoopActive = false;
            return;
        }

        if (_isClosingAnim) return;
        _isClosingAnim = true;
        _animProgress = 0;
        StartFrameLoop();
    }

    private void StartFrameLoop()
    {
        _lastFrameMs = _clock.Elapsed.TotalMilliseconds;
        _animLoopActive = true;
        ScheduleNextFrame();
    }

    private void ScheduleNextFrame()
    {
        if (!_animLoopActive || _frameScheduled) return;
        _frameScheduled = true;
        Dispatcher.UIThread.Post(OnAnimationFrame, DispatcherPriority.Render);
    }

    private void OnAnimationFrame()
    {
        _frameScheduled = false;
        if (!_animLoopActive) return;

        var nowMs = _clock.Elapsed.TotalMilliseconds;
        var dt = Math.Clamp(nowMs - _lastFrameMs, 1.0, 50.0);
        _lastFrameMs = nowMs;

        if (_isClosingAnim)
        {
            _animProgress = Math.Min(1.0, _animProgress + dt / 150.0);
            var eased = 1.0 - Math.Pow(1.0 - _animProgress, 3.0);
            DialogCard.Opacity = Math.Clamp(1.0 - eased, 0.0, 1.0);
            var scale = 1.0 - 0.03 * eased;
            _cardScale.ScaleX = scale;
            _cardScale.ScaleY = scale;

            if (_animProgress >= 1.0)
            {
                _animLoopActive = false;
                _isClosingAnim = false;
                Hide();
                return;
            }

            ScheduleNextFrame();
            return;
        }

        _animProgress = Math.Min(1.0, _animProgress + dt / 190.0);
        var enterEased = 1.0 - Math.Pow(1.0 - _animProgress, 3.0);
        DialogCard.Opacity = Math.Clamp(enterEased, 0.0, 1.0);
        var enterScale = 1.04 - 0.04 * enterEased;
        _cardScale.ScaleX = enterScale;
        _cardScale.ScaleY = enterScale;

        if (_animProgress >= 1.0)
        {
            _animLoopActive = false;
            return;
        }

        ScheduleNextFrame();
    }

    private void PositionCentered()
    {
        var hasHost = Win32WindowHelper.TryGetActivePresentationHostWindowRect(out var hostRect);
        var hostCenter = hasHost
            ? new PixelPoint((hostRect.Left + hostRect.Right) / 2, (hostRect.Top + hostRect.Bottom) / 2)
            : default;

        var screen = (hasHost ? Screens.ScreenFromPoint(hostCenter) : null)
                     ?? Screens.ScreenFromWindow(this)
                     ?? Screens.Primary;
        if (screen is null) return;

        var scale = RenderScaling > 0 ? RenderScaling : (screen.Scaling <= 0 ? 1.0 : screen.Scaling);
        var bounds = screen.Bounds;

        // 优先居中于当前可见的 PowerPoint/WPS 主窗口（窗口化模式下不会相对演示窗口视觉偏左），否则回退至屏幕正中。
        var anchorCenterX = hasHost
            ? (hostRect.Left + hostRect.Right) * 0.5
            : bounds.X + bounds.Width * 0.5;
        var anchorCenterY = hasHost
            ? (hostRect.Top + hostRect.Bottom) * 0.5
            : bounds.Y + bounds.Height * 0.5;

        var cardW = DialogCard.Bounds.Width > 10 ? DialogCard.Bounds.Width : 348.0;
        var cardH = DialogCard.Bounds.Height > 10 ? DialogCard.Bounds.Height : 158.0;
        var cardCenterOffsetX = (24.0 + cardW * 0.5) * scale;
        var cardCenterOffsetY = (20.0 + cardH * 0.5) * scale;

        var totalPxW = (int)Math.Round((cardW + 48.0) * scale);
        var totalPxH = (int)Math.Round((cardH + 48.0) * scale);

        var x = (int)Math.Round(anchorCenterX - cardCenterOffsetX);
        var y = (int)Math.Round(anchorCenterY - cardCenterOffsetY);
        x = Math.Clamp(x, bounds.X, Math.Max(bounds.X, bounds.Right - totalPxW));
        y = Math.Clamp(y, bounds.Y, Math.Max(bounds.Y, bounds.Bottom - totalPxH));
        Position = new PixelPoint(x, y);
    }

    private void ApplyVisualTheme()
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;

        DialogCard.Background = new SolidColorBrush(isDark ? Color.Parse("#2B2B2F") : Color.Parse("#FFFFFF"));
        DialogCard.BorderBrush = new SolidColorBrush(isDark ? Color.Parse("#3D3D42") : Color.Parse("#D8DADF"));
        FooterDivider.Background = new SolidColorBrush(isDark ? Color.Parse("#3A3A40") : Color.Parse("#E6E8EC"));
        FooterSurface.Background = new SolidColorBrush(isDark ? Color.Parse("#202024") : Color.Parse("#F3F4F6"));

        var fg = new SolidColorBrush(isDark ? Color.Parse("#F5F6FA") : Color.Parse("#181A1F"));
        HeaderBrandIcon.Foreground = fg;
        TitleText.Foreground = fg;
        PromptText.Foreground = fg;
        CloseBtn.Foreground = new SolidColorBrush(isDark ? Color.Parse("#AEB3BE") : Color.Parse("#646B7A"));
    }

    private void OnPrimaryClick(object? sender, RoutedEventArgs e)
    {
        var action = _onConfirm;
        _onConfirm = null;
        _onDecline = null;
        BeginAnimatedDismiss(invokeDecline: false);
        action?.Invoke();
    }

    private void OnSecondaryClick(object? sender, RoutedEventArgs e)
    {
        BeginAnimatedDismiss(invokeDecline: true);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        BeginAnimatedDismiss(invokeDecline: false);
    }
}
