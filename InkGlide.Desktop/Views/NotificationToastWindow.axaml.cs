using System.Diagnostics;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;
using InkGlide.Desktop.Services;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

public sealed partial class NotificationToastWindow : Window
{
    public const string WindowId = "inkglide.notification-toast";

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly TransformGroup _enterTransform = new();
    private readonly ScaleTransform _enterScale = new(0.92, 0.92);
    private readonly TranslateTransform _enterSlide = new(0, -18);

    private Action? _primaryAction;
    private Action? _secondaryAction;
    private Action? _dismissAction;
    private string? _activeTag;
    private InkGlideNotificationSeverity _currentSeverity = InkGlideNotificationSeverity.Info;
    private double _totalDurationMs;
    private double _remainingMs;
    private double _enterProgress;
    private double _exitProgress;
    private double _lastFrameMs;
    private double _ringPerimeter;
    private bool _sticky;
    private bool _isHovering;
    private bool _isClosingAnim;
    private bool _animLoopActive;
    private bool _frameScheduled;
    private bool _placedAtBottom;
    private int _showGeneration;

    public string? ActiveTag => _activeTag;

    public NotificationToastWindow()
    {
        InitializeComponent();

        _enterTransform.Children.Add(_enterScale);
        _enterTransform.Children.Add(_enterSlide);
        ToastRootContainer.RenderTransformOrigin = new RelativePoint(0.5, 0.0, RelativeUnit.Relative);
        ToastRootContainer.RenderTransform = _enterTransform;

        BadgeIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        CloseBtn.Content = new TextBlock
        {
            Text = FluentIcons.DismissRegular,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        ToastRootContainer.PointerEntered += (_, _) => _isHovering = true;
        ToastRootContainer.PointerExited += (_, _) => _isHovering = false;
        ToastRootContainer.SizeChanged += (_, _) =>
        {
            RebuildCountdownRingGeometry();
            PositionToast();
        };
        Opened += (_, _) =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle != nint.Zero)
            {
                Win32InteropExtensions.SetNoActivateToolWindow(handle);
            }
        };

        ActualThemeVariantChanged += (_, _) => ApplyVisualTheme();

        Closed += async (_, _) =>
        {
            _animLoopActive = false;
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };
    }

    public void ShowToast(
        string title,
        string? message,
        InkGlideNotificationSeverity severity,
        int durationMs,
        string? primaryActionText = null,
        Action? primaryAction = null,
        string? secondaryActionText = null,
        Action? secondaryAction = null,
        Action? onDismissed = null,
        bool sticky = false,
        string? tag = null)
    {
        _currentSeverity = severity;
        _activeTag = tag;
        _isClosingAnim = false;
        _isHovering = false;
        _exitProgress = 0;
        var showGen = ++_showGeneration;

        var hasActions = (!string.IsNullOrWhiteSpace(primaryActionText) && primaryAction is not null) ||
                         (!string.IsNullOrWhiteSpace(secondaryActionText) && secondaryAction is not null);
        var placement = App.CurrentApp.SettingsService.Current.NotificationToastPlacement;
        _placedAtBottom = placement switch
        {
            NotificationToastPlacement.BottomCenter => true,
            NotificationToastPlacement.TopCenter => false,
            _ => hasActions || sticky
        };
        ToastRootContainer.RenderTransformOrigin = new RelativePoint(0.5, _placedAtBottom ? 1.0 : 0.0, RelativeUnit.Relative);

        TitleText.Text = title;
        MessageText.Text = message ?? string.Empty;
        MessageText.IsVisible = !string.IsNullOrWhiteSpace(message);

        _primaryAction = primaryAction;
        PrimaryActionBtn.Content = primaryActionText ?? string.Empty;
        PrimaryActionBtn.IsVisible = !string.IsNullOrWhiteSpace(primaryActionText) && primaryAction is not null;

        _secondaryAction = secondaryAction;
        SecondaryActionBtn.Content = secondaryActionText ?? string.Empty;
        SecondaryActionBtn.IsVisible = !string.IsNullOrWhiteSpace(secondaryActionText) && secondaryAction is not null;

        _dismissAction = onDismissed;
        _sticky = sticky;
        _totalDurationMs = Math.Clamp(durationMs <= 0 ? 3400 : durationMs, 1400, 15000);
        _remainingMs = _totalDurationMs;
        _enterProgress = 0;

        ApplyVisualTheme();
        CountdownRingPath.IsVisible = !sticky;

        Opacity = 1.0;
        ToastRootContainer.Opacity = 0.0;
        _enterScale.ScaleX = 0.88;
        _enterScale.ScaleY = 0.88;
        _enterSlide.Y = _placedAtBottom ? 20.0 : -20.0;

        if (!IsVisible)
        {
            Show();
        }

        Dispatcher.UIThread.Post(async () =>
        {
            if (showGen != _showGeneration || !IsVisible) return;
            RebuildCountdownRingGeometry();
            PositionToast();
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
        _isHovering = false;
        _activeTag = null;
        _primaryAction = null;
        _secondaryAction = null;
        _dismissAction = null;
        CountdownRingPath.IsVisible = false;
        Hide();
    }

    private void BeginAnimatedDismiss(Action? afterClosed = null)
    {
        if (!IsVisible)
        {
            afterClosed?.Invoke();
            return;
        }

        if (_isClosingAnim)
        {
            StartFrameLoop();
            return;
        }

        _isClosingAnim = true;
        _exitProgress = 0;
        _dismissAction = afterClosed;
        CountdownRingPath.IsVisible = false;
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
        if (!_animLoopActive || _frameScheduled || !IsVisible)
        {
            return;
        }

        _frameScheduled = true;
        RequestAnimationFrame(OnAnimationFrame);
    }

    private void OnAnimationFrame(TimeSpan _)
    {
        _frameScheduled = false;
        if (!_animLoopActive || !IsVisible)
        {
            _animLoopActive = false;
            return;
        }

        var nowMs = _clock.Elapsed.TotalMilliseconds;
        var dtMs = Math.Clamp(nowMs - _lastFrameMs, 1.0, 40.0);
        _lastFrameMs = nowMs;

        if (_isClosingAnim)
        {
            _exitProgress = Math.Min(1.0, _exitProgress + dtMs / 170.0);
            var eased = _exitProgress * _exitProgress;
            var scale = 1.0 - 0.10 * eased;
            _enterScale.ScaleX = scale;
            _enterScale.ScaleY = scale;
            _enterSlide.Y = (_placedAtBottom ? 14.0 : -14.0) * eased;
            ToastRootContainer.Opacity = Math.Clamp(1.0 - eased, 0.0, 1.0);

            if (_exitProgress >= 1.0)
            {
                var dismiss = _dismissAction;
                DismissSilently();
                dismiss?.Invoke();
                return;
            }

            ScheduleNextFrame();
            return;
        }

        if (_enterProgress < 1.0)
        {
            _enterProgress = Math.Min(1.0, _enterProgress + dtMs / 260.0);
            var s = _enterProgress - 1.0;
            const double back = 1.20;
            var eased = 1.0 + (back + 1.0) * s * s * s + back * s * s;
            var scale = 0.88 + 0.12 * eased;
            _enterScale.ScaleX = scale;
            _enterScale.ScaleY = scale;
            _enterSlide.Y = (_placedAtBottom ? 20.0 : -20.0) * (1.0 - eased);
            ToastRootContainer.Opacity = Math.Clamp(Math.Sin(_enterProgress * Math.PI * 0.5) * 1.15, 0.0, 1.0);
        }

        if (!_sticky && !_isHovering)
        {
            _remainingMs -= dtMs;
            var ratio = Math.Clamp(_remainingMs / _totalDurationMs, 0.0, 1.0);
            UpdateCountdownRingDash(ratio);

            if (_remainingMs <= 0)
            {
                BeginAnimatedDismiss(_dismissAction);
                return;
            }
        }
        else if (_sticky && _enterProgress >= 1.0)
        {
            _animLoopActive = false;
            return;
        }

        ScheduleNextFrame();
    }

    private void RebuildCountdownRingGeometry()
    {
        var width = ToastCard.Bounds.Width;
        var height = ToastCard.Bounds.Height;
        if (width <= 12 || height <= 12) return;

        var stroke = CountdownRingPath.StrokeThickness;
        var inset = stroke * 0.5;
        var radius = Math.Max(4.0, Math.Min(23.0 - inset, Math.Min(width, height) * 0.5 - inset));
        var left = inset;
        var top = inset;
        var right = Math.Max(left, width - inset);
        var bottom = Math.Max(top, height - inset);
        var hLen = Math.Max(0.0, right - left - radius * 2.0);
        var vLen = Math.Max(0.0, bottom - top - radius * 2.0);
        _ringPerimeter = hLen * 2.0 + vLen * 2.0 + Math.PI * radius * 2.0;

        var start = new Point((left + right) * 0.5, top);
        var fig = new PathFigure { StartPoint = start, IsClosed = true, IsFilled = false };
        fig.Segments!.Add(new LineSegment { Point = new Point(right - radius, top) });
        fig.Segments.Add(new ArcSegment { Point = new Point(right, top + radius), Size = new Size(radius, radius), SweepDirection = SweepDirection.Clockwise });
        fig.Segments.Add(new LineSegment { Point = new Point(right, bottom - radius) });
        fig.Segments.Add(new ArcSegment { Point = new Point(right - radius, bottom), Size = new Size(radius, radius), SweepDirection = SweepDirection.Clockwise });
        fig.Segments.Add(new LineSegment { Point = new Point(left + radius, bottom) });
        fig.Segments.Add(new ArcSegment { Point = new Point(left, bottom - radius), Size = new Size(radius, radius), SweepDirection = SweepDirection.Clockwise });
        fig.Segments.Add(new LineSegment { Point = new Point(left, top + radius) });
        fig.Segments.Add(new ArcSegment { Point = new Point(left + radius, top), Size = new Size(radius, radius), SweepDirection = SweepDirection.Clockwise });
        fig.Segments.Add(new LineSegment { Point = start });

        var geom = new PathGeometry();
        geom.Figures!.Add(fig);
        CountdownRingPath.Data = geom;

        if (!_sticky)
        {
            var ratio = _totalDurationMs > 0 ? Math.Clamp(_remainingMs / _totalDurationMs, 0.0, 1.0) : 1.0;
            UpdateCountdownRingDash(ratio);
        }
    }

    private void UpdateCountdownRingDash(double ratio)
    {
        if (_sticky || _isClosingAnim || ratio <= 0.002)
        {
            CountdownRingPath.IsVisible = false;
            return;
        }

        if (_ringPerimeter <= 1.0)
        {
            RebuildCountdownRingGeometry();
            if (_ringPerimeter <= 1.0) return;
        }

        CountdownRingPath.IsVisible = true;
        var stroke = Math.Max(1.0, CountdownRingPath.StrokeThickness);
        var totalUnits = _ringPerimeter / stroke;
        var visibleUnits = Math.Max(0.0, totalUnits * ratio);
        CountdownRingPath.StrokeDashArray = new AvaloniaList<double> { visibleUnits, totalUnits + 2.0 };
        CountdownRingPath.StrokeDashOffset = 0;
    }

    private void ApplyVisualTheme()
    {
        var isDark = (Application.Current?.ActualThemeVariant ?? ActualThemeVariant) == ThemeVariant.Dark;

        var (bg, border, accent, fg, subFg, iconBg, iconGlyph) = ResolvePalette(_currentSeverity, isDark);
        ToastCard.Background = new SolidColorBrush(bg);
        ToastCard.BorderBrush = new SolidColorBrush(border);
        BadgeCircle.Background = new SolidColorBrush(iconBg);
        BadgeIcon.Text = iconGlyph;
        BadgeIcon.Foreground = new SolidColorBrush(isDark ? Colors.White : accent);
        TitleText.Foreground = new SolidColorBrush(fg);
        MessageText.Foreground = new SolidColorBrush(subFg);
        CloseBtn.Foreground = new SolidColorBrush(subFg);
        CountdownRingPath.Stroke = new SolidColorBrush(accent);
    }

    private static (Color Bg, Color Border, Color Accent, Color Fg, Color SubFg, Color IconBg, string Glyph) ResolvePalette(
        InkGlideNotificationSeverity severity,
        bool isDark)
    {
        if (isDark)
        {
            var darkBg = Color.Parse("#FF23252A");
            var darkBorder = Color.Parse("#2CFFFFFF");
            return severity switch
            {
                InkGlideNotificationSeverity.Success => (
                    darkBg, darkBorder, Color.Parse("#FF34D399"), Colors.White, Color.Parse("#CCFFFFFF"),
                    Color.Parse("#3634D399"), FluentIcons.CheckmarkCircleFilled),
                InkGlideNotificationSeverity.Warning => (
                    darkBg, darkBorder, Color.Parse("#FFFBBF24"), Colors.White, Color.Parse("#CCFFFFFF"),
                    Color.Parse("#36FBBF24"), FluentIcons.WarningFilled),
                InkGlideNotificationSeverity.Recovery => (
                    darkBg, darkBorder, Color.Parse("#FFA78BFA"), Colors.White, Color.Parse("#CCFFFFFF"),
                    Color.Parse("#36A78BFA"), FluentIcons.HistoryRegular),
                _ => (
                    darkBg, darkBorder, Color.Parse("#FF4EA8FF"), Colors.White, Color.Parse("#CCFFFFFF"),
                    Color.Parse("#324EA8FF"), FluentIcons.InfoFilled)
            };
        }

        var lightBg = Colors.White;
        var lightBorder = Color.Parse("#20000000");
        var lightFg = Color.Parse("#FF111827");
        var lightSubFg = Color.Parse("#FF4B5563");
        return severity switch
        {
            InkGlideNotificationSeverity.Success => (
                lightBg, lightBorder, Color.Parse("#FF16A34A"), lightFg, lightSubFg,
                Color.Parse("#1F16A34A"), FluentIcons.CheckmarkCircleFilled),
            InkGlideNotificationSeverity.Warning => (
                lightBg, lightBorder, Color.Parse("#FFD97706"), lightFg, lightSubFg,
                Color.Parse("#1FD97706"), FluentIcons.WarningFilled),
            InkGlideNotificationSeverity.Recovery => (
                lightBg, lightBorder, Color.Parse("#FF7C3AED"), lightFg, lightSubFg,
                Color.Parse("#1F7C3AED"), FluentIcons.HistoryRegular),
            _ => (
                lightBg, lightBorder, Color.Parse("#FF2563EB"), lightFg, lightSubFg,
                Color.Parse("#1F2563EB"), FluentIcons.InfoFilled)
        };
    }

    private void PositionToast()
    {
        var screen = Screens.Primary;
        if (screen is null) return;

        var scale = screen.Scaling;
        var useFullBounds = App.CurrentApp.WindowCoordinator.IsFullscreenBoardActive ||
                            App.CurrentApp.PptCoordinator.IsSlideshowActive;
        var wa = useFullBounds ? screen.Bounds : screen.WorkingArea;
        var w = Bounds.Width > 1 ? Bounds.Width : DesiredSize.Width;
        var h = Bounds.Height > 1 ? Bounds.Height : DesiredSize.Height;
        if (w < 200) w = 320;
        if (h < 40) h = 88;

        var leftPx = wa.X + (int)Math.Round((wa.Width - w * scale) * 0.5);
        int topPx;
        if (_placedAtBottom)
        {
            var bottomClearanceDip = App.CurrentApp.WindowCoordinator.IsFullscreenBoardActive ? 64.0 : 84.0;
            topPx = wa.Bottom - (int)Math.Round((h + bottomClearanceDip) * scale);
            topPx = Math.Max(wa.Y + (int)Math.Round(12 * scale), topPx);
        }
        else
        {
            topPx = wa.Y + (int)Math.Round(12 * scale);
        }

        Position = new PixelPoint(leftPx, topPx);
    }

    private void OnPrimaryActionClick(object? sender, RoutedEventArgs e)
    {
        var act = _primaryAction;
        DismissSilently();
        act?.Invoke();
    }

    private void OnSecondaryActionClick(object? sender, RoutedEventArgs e)
    {
        var act = _secondaryAction;
        DismissSilently();
        act?.Invoke();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        BeginAnimatedDismiss(_dismissAction);
    }
}
