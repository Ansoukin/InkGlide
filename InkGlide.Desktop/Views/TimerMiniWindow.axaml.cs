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
using InkGlide.Desktop.Services;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 桌面紧凑悬浮计时窗口：采用无激活工具窗属性避免抢占前台焦点，仅通过背景层调节透明度。
/// </summary>
public sealed partial class TimerMiniWindow : Window
{
    public const string WindowId = "inkglide.timer-mini";

    private bool _registeredZeroFlash;
    private bool _consumerAttached;

    private ClassroomTimerService Timer => App.CurrentApp.TimerService;

    public TimerMiniWindow()
    {
        InitializeComponent();

        RestoreButton.Content = CreateGlyph(FluentIcons.WindowFilled, 13.5);
        FullScreenButton.Content = CreateGlyph(FluentIcons.FullScreenMaximizeFilled, 13.5);
        CloseButton.Content = CreateGlyph(FluentIcons.DismissFilled, 12.5);
        ToggleButton.Content = CreateGlyph(FluentIcons.PlayFilled, 15.5);
        ResetButton.Content = CreateGlyph(FluentIcons.ArrowResetFilled, 15);

        Timer.StateChanged += OnTimerStateChanged;
        App.CurrentApp.ActualThemeVariantChanged += OnThemeChanged;
        Closed += async (_, _) =>
        {
            DetachIfNeeded();
            Timer.StateChanged -= OnTimerStateChanged;
            App.CurrentApp.ActualThemeVariantChanged -= OnThemeChanged;
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        PositionAtErgonomicLowerZone();
        ApplyThemeChrome();
        SyncFromTimer();
    }

    public void ShowZeroFlash()
    {
        AttachIfNeeded();
        ApplyThemeChrome();
        SyncFromTimer();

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
                        SuiteWindowRole.SuiteUtilityOverlay,
                        isOpaqueFullscreen: false,
                        activate: false);
                }
            }

            Opacity = 1.0;
            App.CurrentApp.WindowCoordinator.RestackAll();
        }, DispatcherPriority.Loaded);
    }

    public void HideSilently()
    {
        DetachIfNeeded();
        if (IsVisible)
        {
            Hide();
        }
    }

    private void AttachIfNeeded()
    {
        if (_consumerAttached) return;
        _consumerAttached = true;
        Timer.AttachConsumer();
    }

    private void DetachIfNeeded()
    {
        if (!_consumerAttached) return;
        _consumerAttached = false;
        Timer.DetachConsumer();
    }

    private void OnTimerStateChanged() => SyncFromTimer();

    private void OnThemeChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        ApplyThemeChrome();
        SyncFromTimer();
    });

    private void ApplyThemeChrome()
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var bgAlpha = (byte)Math.Clamp(Math.Round(App.CurrentApp.SettingsService.Current.FRandomTimerMiniWindowOpacity * 255.0), 224, 250);

        // 使用中性灰（R == G == B）避免表面偏蓝
        CardSurfaceBorder.Background = new SolidColorBrush(isDark
            ? Color.FromArgb(bgAlpha, 0x28, 0x28, 0x28)
            : Color.FromArgb(bgAlpha, 0xF9, 0xF9, 0xF9));
        CardSurfaceBorder.BorderBrush = new SolidColorBrush(isDark
            ? Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x16, 0x00, 0x00, 0x00));
        TopRimHighlight.Background = new SolidColorBrush(isDark
            ? Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF));

        var subtleFg = new SolidColorBrush(isDark
            ? Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x9E, 0x00, 0x00, 0x00));
        ModeBadgeText.Foreground = subtleFg;
        DateLunarSubText.Foreground = subtleFg;

        foreach (var topBtn in new[] { RestoreButton, FullScreenButton, CloseButton })
        {
            topBtn.Foreground = subtleFg;
        }

        ResetButton.Background = new SolidColorBrush(isDark
            ? Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF));
        ResetButton.BorderBrush = new SolidColorBrush(isDark
            ? Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x18, 0x00, 0x00, 0x00));
        ResetButton.Foreground = new SolidColorBrush(isDark
            ? Color.FromArgb(0xEE, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0xE4, 0x00, 0x00, 0x00));

        MiniProgressBar.Background = new SolidColorBrush(isDark
            ? Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x12, 0x00, 0x00, 0x00));
    }

    private void SyncFromTimer()
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var mode = Timer.Mode;
        var isClock = mode == ClassroomTimerMode.Clock;

        ModeBadgeText.Text = isClock ? string.Empty : Timer.ModeDisplayName;
        ModeBadgeText.IsVisible = !isClock;

        TimeReadoutText.Text = Timer.DisplayTimeText;
        TimeReadoutText.FontSize = isClock ? 38 : 42;

        ControlButtonsRow.IsVisible = !isClock;
        DateLunarSubText.IsVisible = isClock;
        ToggleButton.Content = CreateGlyph(Timer.IsRunning ? FluentIcons.PauseFilled : FluentIcons.PlayFilled, 15.5);

        // 依据模式在两个严格固定高度间切换，留足上下边距避免底部文字或按钮贴边裁切
        var targetH = isClock ? 142.0 : 168.0;
        if (Math.Abs(Height - targetH) > 0.5)
        {
            MinHeight = targetH;
            MaxHeight = targetH;
            Height = targetH;
        }

        var primaryFg = new SolidColorBrush(isDark
            ? Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0xE8, 0x00, 0x00, 0x00));
        var accentBrush = ResolveAccentBrush();

        if (mode == ClassroomTimerMode.Countdown)
        {
            var pct = Timer.CountdownProgress * 100.0;
            MiniProgressBar.IsVisible = true;
            MiniProgressBar.Value = Timer.IsFinished ? 0 : Math.Clamp(pct, 0, 100);

            var critical = Timer.IsFinished || (Timer.CountdownRemaining > TimeSpan.Zero && Timer.CountdownRemaining <= TimeSpan.FromSeconds(10));
            var warning = !critical && pct < 25.0 && Timer.CountdownRemaining > TimeSpan.Zero;
            var statusBrush = critical
                ? new SolidColorBrush(Color.Parse("#FFE53935"))
                : (warning ? new SolidColorBrush(Color.Parse("#FFD97706")) : accentBrush);

            MiniProgressBar.Foreground = statusBrush;
            TimeReadoutText.Foreground = critical ? new SolidColorBrush(Color.Parse("#FFE53935")) : primaryFg;
        }
        else if (isClock)
        {
            var now = Timer.CurrentClockTime;
            var lunarShort = Timer.CompactLunarDateText;
            DateLunarSubText.Text = string.IsNullOrEmpty(lunarShort)
                ? $"{now:M月d日 ddd}"
                : $"{now:M月d日} · {lunarShort}";
            MiniProgressBar.IsVisible = false;
            TimeReadoutText.Foreground = primaryFg;
        }
        else
        {
            MiniProgressBar.IsVisible = false;
            TimeReadoutText.Foreground = primaryFg;
        }
    }

    private IBrush ResolveAccentBrush()
    {
        if (Application.Current is { } app &&
            app.TryFindResource("AccentFillColorDefaultBrush", ActualThemeVariant, out var res) &&
            res is IBrush brush)
        {
            return brush;
        }

        return new SolidColorBrush(Color.Parse("#FF0067C0"));
    }

    /// <summary>
    /// 面向大屏教学的人体工程学默认落位：停靠在工作区右下安全区（任务栏与批注栏上方），避免跑去 2 米高的屏幕顶部角落。
    /// </summary>
    private void PositionAtErgonomicLowerZone()
    {
        var screen = Screens.Primary;
        if (screen is null) return;

        var area = screen.WorkingArea;
        var scale = screen.Scaling > 0 ? screen.Scaling : 1.0;
        var winW = (int)Math.Round(276 * scale);
        var winH = (int)Math.Round(168 * scale);
        var rightMargin = (int)Math.Round(24 * scale);
        var bottomMargin = (int)Math.Round(96 * scale);

        Position = new PixelPoint(
            Math.Max(area.X + 16, area.Right - winW - rightMargin),
            Math.Max(area.Y + 48, area.Bottom - winH - bottomMargin));
    }

    private static TextBlock CreateGlyph(string glyph, double fontSize) => new()
    {
        Text = glyph,
        FontFamily = SuiteUiResources.FluentIconsFontFamily,
        FontSize = fontSize,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private void OnDragPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is Border or Grid or TextBlock or StackPanel)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnRestoreClick(object? sender, RoutedEventArgs e)
    {
        HideSilently();
        App.CurrentApp.ShowTimerMainWindow(startFullScreen: false);
    }

    private void OnFullScreenClick(object? sender, RoutedEventArgs e)
    {
        HideSilently();
        App.CurrentApp.ShowTimerMainWindow(startFullScreen: true);
    }

    private void OnToggleClick(object? sender, RoutedEventArgs e) => Timer.ToggleStartPause();
    private void OnResetClick(object? sender, RoutedEventArgs e) => Timer.Reset();
    private void OnCloseClick(object? sender, RoutedEventArgs e) => HideSilently();
}
