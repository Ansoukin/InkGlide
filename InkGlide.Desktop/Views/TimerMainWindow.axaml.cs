using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Windowing;
using InkGlide.Desktop.Services;
using InkGlide.Platforms.Windows;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 独立三合一课堂计时器主窗口（倒计时 / 秒表 / 时钟）：
/// 面向大屏远距离清晰阅读，去除多余装饰表盘与说明文案，仅保留高对比大数字与触控快捷操作。
/// </summary>
public sealed partial class TimerMainWindow : FAAppWindow
{
    public const string WindowId = "inkglide.timer-main";

    private static readonly TimeSpan ExitHoldDuration = TimeSpan.FromMilliseconds(1500);
    private readonly Stopwatch _exitHoldClock = new();
    private readonly DispatcherTimer _exitHoldTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };

    private bool _isFullScreen;
    private bool _showRecentPresets;
    private WindowState _stateBeforeFullScreen = WindowState.Normal;
    private IPointer? _exitHoldPointer;

    private ClassroomTimerService Timer => App.CurrentApp.TimerService;

    public TimerMainWindow()
    {
        InitializeComponent();
        TitleBar.ExtendsContentIntoTitleBar = true;
        TitleBar.Height = 42;

        TrySetWindowIcon();

        HourPlusBtn.Content = CreateIcon(FluentIcons.AddFilled, 16);
        HourMinusBtn.Content = CreateIcon(FluentIcons.SubtractFilled, 16);
        MinutePlusBtn.Content = CreateIcon(FluentIcons.AddFilled, 16);
        MinuteMinusBtn.Content = CreateIcon(FluentIcons.SubtractFilled, 16);
        SecondPlusBtn.Content = CreateIcon(FluentIcons.AddFilled, 16);
        SecondMinusBtn.Content = CreateIcon(FluentIcons.SubtractFilled, 16);

        ToMiniWindowButton.Content = CreateIcon(FluentIcons.PictureInPictureEnterFilled, 18);
        FullScreenToggleButton.Content = CreateIcon(FluentIcons.FullScreenMaximizeFilled, 18);
        ExitFullScreenButton.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                CreateIcon(FluentIcons.FullScreenMinimizeFilled, 15),
                new TextBlock { Text = "长按退出全屏", FontSize = 13, VerticalAlignment = VerticalAlignment.Center }
            }
        };

        ExitFullScreenButton.AddHandler(PointerPressedEvent, OnExitFullScreenPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        ExitFullScreenButton.AddHandler(PointerMovedEvent, OnExitFullScreenMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        ExitFullScreenButton.AddHandler(PointerReleasedEvent, OnExitFullScreenReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        ExitFullScreenButton.AddHandler(PointerCaptureLostEvent, OnExitFullScreenCaptureLost, RoutingStrategies.Bubble, handledEventsToo: true);
        _exitHoldTimer.Tick += OnExitHoldTick;

        Timer.StateChanged += OnTimerStateChanged;
        App.CurrentApp.ActualThemeVariantChanged += OnThemeChanged;
        SizeChanged += (_, _) => ApplyResponsiveScale();

        Opened += (_, _) =>
        {
            Timer.AttachConsumer();
            ApplyResponsiveScale();
            SyncFromTimer();
        };

        Closed += async (_, _) =>
        {
            CancelExitHold();
            Timer.StateChanged -= OnTimerStateChanged;
            App.CurrentApp.ActualThemeVariantChanged -= OnThemeChanged;
            Timer.DetachConsumer();
            DebugConsoleService.WriteLog(LogLevel.Information, "Timer", "课堂计时器主窗体已关闭。");
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        SyncFromTimer();
    }

    public void ShowZeroFlash(bool startFullScreen = false)
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        var elevateAboveBoard = App.CurrentApp.WindowCoordinator.IsFullscreenBoardActive;
        Topmost = elevateAboveBoard;

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        if (startFullScreen && !_isFullScreen)
        {
            SetFullScreen(true);
        }

        Dispatcher.UIThread.Post(async () =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle != nint.Zero)
            {
                if (elevateAboveBoard)
                {
                    await App.CurrentApp.ZOrderManager.RegisterAndShowZeroFlashAsync(
                        WindowId,
                        handle,
                        SuiteWindowRole.SuiteUtilityOverlay,
                        isOpaqueFullscreen: false,
                        activate: true);
                }
                else
                {
                    await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
                }

                var wasMinimized = Win32WindowHelper.BringToForegroundAndRestore(handle, elevateAboveBoard);
                DebugConsoleService.WriteLog(
                    LogLevel.Information,
                    "Window",
                    $"唤起课堂计时器主窗体（模式={Timer.ModeDisplayName}, 置顶={elevateAboveBoard}, 从最小化还原={wasMinimized}）");
            }

            Opacity = 1;
            Activate();
            App.CurrentApp.WindowCoordinator.RestackAll();
            SyncFromTimer();
        }, DispatcherPriority.Loaded);
    }

    public void SetFullScreen(bool enable)
    {
        if (_isFullScreen == enable) return;
        _isFullScreen = enable;
        CancelExitHold();

        if (enable)
        {
            _stateBeforeFullScreen = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState;
            TitleBarRegion.IsVisible = false;
            TitleBar.Height = 0;
            MainStageFrame.Margin = new Thickness(0);
            MainStageFrame.CornerRadius = new CornerRadius(0);
            MainStageFrame.BorderThickness = new Thickness(0);
            MainStageFrame.Padding = new Thickness(48, 32, 48, 36);
            WindowState = WindowState.FullScreen;
            Topmost = true;

            CountdownColumnsGrid.ColumnDefinitions = ColumnDefinitions.Parse("*");
            CountdownColumnsGrid.ColumnSpacing = 0;
            CountdownPresetColumn.IsVisible = false;
            CountdownDivider.IsVisible = false;
        }
        else
        {
            TitleBarRegion.IsVisible = true;
            TitleBar.Height = 42;
            MainStageFrame.Margin = new Thickness(16, 4, 16, 16);
            MainStageFrame.CornerRadius = new CornerRadius(12);
            MainStageFrame.BorderThickness = new Thickness(1);
            MainStageFrame.Padding = new Thickness(32, 24);
            WindowState = _stateBeforeFullScreen;
            Topmost = App.CurrentApp.WindowCoordinator.IsFullscreenBoardActive;

            CountdownColumnsGrid.ColumnDefinitions = ColumnDefinitions.Parse("1.22*,Auto,0.78*");
            CountdownColumnsGrid.ColumnSpacing = 30;
            CountdownPresetColumn.IsVisible = true;
            CountdownDivider.IsVisible = true;
        }

        ExitFullScreenHost.IsVisible = enable;
        FullScreenToggleButton.IsVisible = !enable;
        App.CurrentApp.WindowCoordinator.RestackAll();
        Dispatcher.UIThread.Post(() =>
        {
            ApplyResponsiveScale();
            SyncFromTimer();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// 按当前窗口/全屏实际宽高动态缩放数字、卡片与底部触控栏，保证 1080P 全屏及 4K 教室大屏下比例饱满舒展。
    /// </summary>
    private void ApplyResponsiveScale()
    {
        var w = Bounds.Width > 200 ? Bounds.Width : (_isFullScreen ? 1920.0 : 980.0);
        var h = Bounds.Height > 200 ? Bounds.Height : (_isFullScreen ? 1080.0 : 620.0);

        if (_isFullScreen)
        {
            // 全屏单列居中：以 1920×1080 为基准铺开到屏幕 ~65% 宽度的视觉黄金占比
            var fs = Math.Clamp(Math.Min(w / 1920.0, h / 1080.0), 0.72, 1.8);

            var digitFont = Math.Round(208.0 * fs);
            var cardMinW = Math.Round(328.0 * fs);
            var padX = Math.Round(36.0 * fs);
            var padY = Math.Round(20.0 * fs);
            var radius = Math.Round(26.0 * fs);

            CountdownDigitsRow.Spacing = Math.Round(24.0 * fs);
            HourGroup.MinWidth = cardMinW;
            MinuteGroup.MinWidth = cardMinW;
            SecondGroup.MinWidth = cardMinW;
            HourBox.Padding = new Thickness(padX, padY);
            MinuteBox.Padding = new Thickness(padX, padY);
            SecondBox.Padding = new Thickness(padX, padY);
            HourBox.CornerRadius = new CornerRadius(radius);
            MinuteBox.CornerRadius = new CornerRadius(radius);
            SecondBox.CornerRadius = new CornerRadius(radius);
            HourDigitText.FontSize = digitFont;
            MinuteDigitText.FontSize = digitFont;
            SecondDigitText.FontSize = digitFont;
            Colon1Text.FontSize = Math.Round(156.0 * fs);
            Colon2Text.FontSize = Math.Round(156.0 * fs);
            CountdownProgressBar.Width = Math.Round(1100.0 * fs);
            CountdownProgressBar.Height = Math.Round(12.0 * fs);
            CountdownProgressBar.CornerRadius = new CornerRadius(Math.Round(6.0 * fs));

            StopwatchReadoutText.FontSize = Math.Round(214.0 * fs);
            StopwatchMsCheckBox.FontSize = Math.Round(18.0 * fs);
            AddLapButton.Height = Math.Round(48.0 * fs);
            AddLapButton.FontSize = Math.Round(18.0 * fs);
            ClearLapsButton.Height = Math.Round(48.0 * fs);
            ClearLapsButton.FontSize = Math.Round(18.0 * fs);

            ClockReadoutText.FontSize = Math.Round(236.0 * fs);
            ClockDateText.FontSize = Math.Round(40.0 * fs);
            ClockLunarText.FontSize = Math.Round(30.0 * fs);

            // 全屏底部触控坞同步放大至大屏舒适触控尺寸
            var modeH = Math.Round(48.0 * fs);
            var modeFont = Math.Round(17.0 * fs);
            var modeW = Math.Round(102.0 * fs);
            foreach (var btn in new[] { ModeCountdownBtn, ModeStopwatchBtn, ModeClockBtn })
            {
                btn.Height = modeH;
                btn.MinWidth = modeW;
                btn.FontSize = modeFont;
            }

            ResetButton.Width = Math.Round(156.0 * fs);
            ResetButton.Height = Math.Round(56.0 * fs);
            ResetButton.FontSize = Math.Round(19.0 * fs);
            StartPauseButton.Width = Math.Round(216.0 * fs);
            StartPauseButton.Height = Math.Round(56.0 * fs);
            StartPauseButton.FontSize = Math.Round(20.0 * fs);

            ExitFullScreenButton.Height = Math.Round(50.0 * fs);
            ToMiniWindowButton.Width = Math.Round(50.0 * fs);
            ToMiniWindowButton.Height = Math.Round(50.0 * fs);
            ToMiniWindowButton.Content = CreateIcon(FluentIcons.PictureInPictureEnterFilled, Math.Round(22.0 * fs));
            return;
        }

        // 窗口/最大化模式：随窗口拉伸平滑等比放大，杜绝最大化时缩在中间一小坨
        var ws = Math.Clamp(Math.Min(w / 980.0, h / 620.0), 0.88, 1.65);

        var wDigit = Math.Round(76.0 * ws);
        var wCardMinW = Math.Round(136.0 * ws);
        CountdownDigitsRow.Spacing = Math.Round(12.0 * ws);
        HourGroup.MinWidth = wCardMinW;
        MinuteGroup.MinWidth = wCardMinW;
        SecondGroup.MinWidth = wCardMinW;
        HourBox.Padding = new Thickness(Math.Round(18.0 * ws), Math.Round(10.0 * ws));
        MinuteBox.Padding = new Thickness(Math.Round(18.0 * ws), Math.Round(10.0 * ws));
        SecondBox.Padding = new Thickness(Math.Round(18.0 * ws), Math.Round(10.0 * ws));
        HourBox.CornerRadius = new CornerRadius(16);
        MinuteBox.CornerRadius = new CornerRadius(16);
        SecondBox.CornerRadius = new CornerRadius(16);
        HourDigitText.FontSize = wDigit;
        MinuteDigitText.FontSize = wDigit;
        SecondDigitText.FontSize = wDigit;
        Colon1Text.FontSize = Math.Round(64.0 * ws);
        Colon2Text.FontSize = Math.Round(64.0 * ws);
        CountdownProgressBar.Width = Math.Round(474.0 * ws);
        CountdownProgressBar.Height = Math.Round(7.0 * ws);
        CountdownProgressBar.CornerRadius = new CornerRadius(3.5);

        StopwatchReadoutText.FontSize = Math.Round(106.0 * ws);
        StopwatchMsCheckBox.FontSize = Math.Round(15.0 * ws);
        AddLapButton.Height = Math.Round(40.0 * ws);
        AddLapButton.FontSize = Math.Round(15.0 * ws);
        ClearLapsButton.Height = Math.Round(40.0 * ws);
        ClearLapsButton.FontSize = Math.Round(15.0 * ws);

        ClockReadoutText.FontSize = Math.Round(126.0 * ws);
        ClockDateText.FontSize = Math.Round(24.0 * ws);
        ClockLunarText.FontSize = Math.Round(19.0 * ws);

        foreach (var btn in new[] { ModeCountdownBtn, ModeStopwatchBtn, ModeClockBtn })
        {
            btn.Height = Math.Round(38.0 * Math.Min(ws, 1.25));
            btn.MinWidth = Math.Round(80.0 * Math.Min(ws, 1.25));
            btn.FontSize = Math.Round(14.5 * Math.Min(ws, 1.2));
        }

        var btnScale = Math.Min(ws, 1.25);
        ResetButton.Width = Math.Round(120.0 * btnScale);
        ResetButton.Height = Math.Round(46.0 * btnScale);
        ResetButton.FontSize = Math.Round(15.5 * btnScale);
        StartPauseButton.Width = Math.Round(164.0 * btnScale);
        StartPauseButton.Height = Math.Round(46.0 * btnScale);
        StartPauseButton.FontSize = Math.Round(16.5 * btnScale);

        ToMiniWindowButton.Width = Math.Round(42.0 * btnScale);
        ToMiniWindowButton.Height = Math.Round(42.0 * btnScale);
        ToMiniWindowButton.Content = CreateIcon(FluentIcons.PictureInPictureEnterFilled, Math.Round(18.0 * btnScale));
        FullScreenToggleButton.Width = Math.Round(42.0 * btnScale);
        FullScreenToggleButton.Height = Math.Round(42.0 * btnScale);
        FullScreenToggleButton.Content = CreateIcon(FluentIcons.FullScreenMaximizeFilled, Math.Round(18.0 * btnScale));
    }

    private void OnTimerStateChanged() => SyncFromTimer();
    private void OnThemeChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(SyncFromTimer);

    private void SyncFromTimer()
    {
        var mode = Timer.Mode;
        var isCountdown = mode == ClassroomTimerMode.Countdown;
        var isStopwatch = mode == ClassroomTimerMode.Stopwatch;
        var isClock = mode == ClassroomTimerMode.Clock;

        UpdateModeButtonStyles(mode);

        CountdownColumnsGrid.IsVisible = isCountdown;
        StopwatchStage.IsVisible = isStopwatch;
        ClockStage.IsVisible = isClock;

        BottomMainActions.IsVisible = !isClock;
        StartPauseButton.Content = Timer.IsRunning ? "暂停" : "开始";

        var primaryFg = ResolveBrush("TextFillColorPrimaryBrush", "#FF1C1C1C");
        var accentBrush = ResolveBrush("AccentFillColorDefaultBrush", "#FF0067C0");

        if (isCountdown)
        {
            var span = Timer.CountdownRemaining <= TimeSpan.Zero
                ? TimeSpan.Zero
                : TimeSpan.FromSeconds(Math.Ceiling(Timer.CountdownRemaining.TotalSeconds));
            HourDigitText.Text = ((int)span.TotalHours).ToString("D2");
            MinuteDigitText.Text = span.Minutes.ToString("D2");
            SecondDigitText.Text = span.Seconds.ToString("D2");

            var showSteppers = !Timer.IsRunning && !_isFullScreen;
            HourPlusBtn.IsVisible = showSteppers;
            HourMinusBtn.IsVisible = showSteppers;
            MinutePlusBtn.IsVisible = showSteppers;
            MinuteMinusBtn.IsVisible = showSteppers;
            SecondPlusBtn.IsVisible = showSteppers;
            SecondMinusBtn.IsVisible = showSteppers;

            var pct = Timer.CountdownProgress * 100.0;
            var critical = Timer.IsFinished || (Timer.CountdownRemaining > TimeSpan.Zero && Timer.CountdownRemaining <= TimeSpan.FromSeconds(10));
            var warning = !critical && pct < 25.0 && Timer.CountdownRemaining > TimeSpan.Zero;
            var statusBrush = critical
                ? new SolidColorBrush(Color.Parse("#FFE53935"))
                : (warning ? new SolidColorBrush(Color.Parse("#FFD97706")) : accentBrush);

            var digitFg = critical ? new SolidColorBrush(Color.Parse("#FFE53935")) : primaryFg;
            HourDigitText.Foreground = digitFg;
            MinuteDigitText.Foreground = digitFg;
            SecondDigitText.Foreground = digitFg;

            CountdownProgressBar.Value = Timer.IsFinished ? 0 : Math.Clamp(pct, 0, 100);
            CountdownProgressBar.Foreground = statusBrush;
            UpdatePresetTabs();
        }
        else if (isStopwatch)
        {
            StopwatchReadoutText.Text = Timer.DisplayTimeText;
            StopwatchReadoutText.Foreground = primaryFg;
            if (StopwatchMsCheckBox.IsChecked != Timer.ShowStopwatchMilliseconds)
            {
                StopwatchMsCheckBox.IsChecked = Timer.ShowStopwatchMilliseconds;
            }

            var hasLaps = Timer.Laps.Count > 0 && !_isFullScreen;
            ClearLapsButton.IsVisible = Timer.Laps.Count > 0;
            StopwatchLapsDivider.IsVisible = hasLaps;
            StopwatchLapsCard.IsVisible = hasLaps;
            StopwatchStage.ColumnSpacing = hasLaps ? 24 : 0;
            StopwatchStage.ColumnDefinitions = ColumnDefinitions.Parse(hasLaps ? "*,Auto,Auto" : "*");
            if (hasLaps)
            {
                RebuildLapsList();
            }
        }
        else
        {
            var now = Timer.CurrentClockTime;
            ClockReadoutText.Text = now.ToString("HH:mm:ss");
            ClockReadoutText.Foreground = primaryFg;
            ClockDateText.Text = ClassroomTimerService.FormatSolarDateLine(now);
            ClockLunarText.Text = Timer.LunarDateText;
            ClockLunarText.IsVisible = !string.IsNullOrEmpty(ClockLunarText.Text);
        }
    }

    private void UpdateModeButtonStyles(ClassroomTimerMode active)
    {
        var activeBg = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF");
        var activeFg = ResolveBrush("AccentFillColorDefaultBrush", "#FF0067C0");
        var normalFg = ResolveBrush("TextFillColorSecondaryBrush", "#FF5C5C5C");

        ApplyModeBtn(ModeCountdownBtn, active == ClassroomTimerMode.Countdown, activeBg, activeFg, normalFg);
        ApplyModeBtn(ModeStopwatchBtn, active == ClassroomTimerMode.Stopwatch, activeBg, activeFg, normalFg);
        ApplyModeBtn(ModeClockBtn, active == ClassroomTimerMode.Clock, activeBg, activeFg, normalFg);
    }

    private static void ApplyModeBtn(Button btn, bool selected, IBrush activeBg, IBrush activeFg, IBrush normalFg)
    {
        btn.Background = selected ? activeBg : Brushes.Transparent;
        btn.Foreground = selected ? activeFg : normalFg;
        btn.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
    }

    private void UpdatePresetTabs()
    {
        var activeBg = ResolveBrush("SubtleFillColorSecondaryBrush", "#14000000");
        var activeFg = ResolveBrush("AccentFillColorDefaultBrush", "#FF0067C0");
        var normalFg = ResolveBrush("TextFillColorSecondaryBrush", "#FF5C5C5C");

        PresetCommonTabBtn.Background = !_showRecentPresets ? activeBg : Brushes.Transparent;
        PresetCommonTabBtn.Foreground = !_showRecentPresets ? activeFg : normalFg;
        PresetRecentTabBtn.Background = _showRecentPresets ? activeBg : Brushes.Transparent;
        PresetRecentTabBtn.Foreground = _showRecentPresets ? activeFg : normalFg;

        CommonPresetsGrid.IsVisible = !_showRecentPresets;
        RecentPresetsGrid.IsVisible = _showRecentPresets;

        if (_showRecentPresets)
        {
            RecentPresetsGrid.Children.Clear();
            if (Timer.RecentPresets.Count == 0)
            {
                RecentPresetsGrid.Columns = 1;
                RecentPresetsGrid.Rows = 1;
                RecentPresetsGrid.Children.Add(new TextBlock
                {
                    Text = "暂无记录",
                    FontSize = 13.5,
                    Opacity = 0.6,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else
            {
                RecentPresetsGrid.Columns = 3;
                RecentPresetsGrid.Rows = 2;
                foreach (var preset in Timer.RecentPresets)
                {
                    var captured = preset;
                    var btn = new Button
                    {
                        Content = captured.Label,
                        Height = 48,
                        FontSize = 15.5,
                        FontWeight = FontWeight.SemiBold,
                        CornerRadius = new CornerRadius(8),
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    };
                    btn.Click += (_, _) => Timer.SetCountdownDuration(TimeSpan.FromSeconds(captured.Seconds), rememberPreset: true);
                    RecentPresetsGrid.Children.Add(btn);
                }
            }
        }
    }

    private void RebuildLapsList()
    {
        LapsListPanel.Children.Clear();
        var dividerBrush = ResolveBrush("DividerStrokeColorDefaultBrush", "#18888888");
        var primaryFg = ResolveBrush("TextFillColorPrimaryBrush", "#FF1C1C1C");

        foreach (var lap in Timer.Laps)
        {
            var row = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("42,*,*"), Margin = new Thickness(12, 7) };
            row.Children.Add(new TextBlock { Text = $"#{lap.Index}", FontSize = 12.5, Foreground = primaryFg, Opacity = 0.65, [Grid.ColumnProperty] = 0 });
            row.Children.Add(new TextBlock { Text = lap.LapText, FontSize = 13.5, FontWeight = FontWeight.SemiBold, Foreground = primaryFg, [Grid.ColumnProperty] = 1 });
            row.Children.Add(new TextBlock { Text = lap.TotalText, FontSize = 13, Foreground = primaryFg, Opacity = 0.8, HorizontalAlignment = HorizontalAlignment.Right, [Grid.ColumnProperty] = 2 });

            LapsListPanel.Children.Add(new Border
            {
                BorderBrush = dividerBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = row
            });
        }
    }

    private IBrush ResolveBrush(string resourceKey, string fallbackHex)
    {
        if (Application.Current is { } app &&
            app.TryFindResource(resourceKey, ActualThemeVariant, out var res) &&
            res is IBrush brush)
        {
            return brush;
        }

        return new SolidColorBrush(Color.Parse(fallbackHex));
    }

    private static TextBlock CreateIcon(string glyph, double fontSize) => new()
    {
        Text = glyph,
        FontFamily = SuiteUiResources.FluentIconsFontFamily,
        FontSize = fontSize,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private void TrySetWindowIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://InkGlide/Assets/AppLogo.ico"));
            Icon = new Bitmap(stream);
        }
        catch
        {
            // 图标缺失时回退默认窗口图标。
        }
    }

    private void OnModeCountdownClick(object? sender, RoutedEventArgs e) => Timer.SetMode(ClassroomTimerMode.Countdown);
    private void OnModeStopwatchClick(object? sender, RoutedEventArgs e) => Timer.SetMode(ClassroomTimerMode.Stopwatch);
    private void OnModeClockClick(object? sender, RoutedEventArgs e) => Timer.SetMode(ClassroomTimerMode.Clock);

    private void OnPresetCommonTabClick(object? sender, RoutedEventArgs e)
    {
        _showRecentPresets = false;
        UpdatePresetTabs();
    }

    private void OnPresetRecentTabClick(object? sender, RoutedEventArgs e)
    {
        _showRecentPresets = true;
        UpdatePresetTabs();
    }

    private void OnPresetButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string raw } && int.TryParse(raw, out var seconds))
        {
            Timer.SetCountdownDuration(TimeSpan.FromSeconds(seconds), rememberPreset: true);
        }
    }

    private void OnAdjustSecondsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string raw } && int.TryParse(raw, out var delta))
        {
            Timer.AdjustCountdownSeconds(delta);
        }
    }

    private void OnStopwatchMsCheckedChanged(object? sender, RoutedEventArgs e) =>
        Timer.ShowStopwatchMilliseconds = StopwatchMsCheckBox.IsChecked == true;

    private void OnAddLapClick(object? sender, RoutedEventArgs e) => Timer.AddLap();
    private void OnClearLapsClick(object? sender, RoutedEventArgs e) => Timer.ClearLaps();
    private void OnResetClick(object? sender, RoutedEventArgs e) => Timer.Reset();
    private void OnStartPauseClick(object? sender, RoutedEventArgs e) => Timer.ToggleStartPause();

    private void OnToMiniWindowClick(object? sender, RoutedEventArgs e)
    {
        if (_isFullScreen)
        {
            SetFullScreen(false);
        }

        Hide();
        App.CurrentApp.ShowTimerMiniWindow();
    }

    private void OnToggleFullScreenClick(object? sender, RoutedEventArgs e) => SetFullScreen(!_isFullScreen);

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _isFullScreen)
        {
            SetFullScreen(false);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Space && Timer.Mode != ClassroomTimerMode.Clock)
        {
            Timer.ToggleStartPause();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.R && Timer.Mode != ClassroomTimerMode.Clock)
        {
            Timer.Reset();
            e.Handled = true;
            return;
        }

        if (Timer.Mode == ClassroomTimerMode.Countdown && !Timer.IsRunning && e.Key is Key.Up or Key.Down)
        {
            Timer.AdjustCountdownSeconds(e.Key == Key.Up ? 10 : -10);
            e.Handled = true;
        }
    }

    private void OnExitFullScreenPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_isFullScreen || _exitHoldPointer is not null || !e.GetCurrentPoint(ExitFullScreenButton).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true;
        _exitHoldPointer = e.Pointer;
        e.Pointer.Capture(ExitFullScreenButton);
        ExitHoldProgressBar.Value = 0;
        ExitHoldProgressBar.IsVisible = true;
        _exitHoldClock.Restart();
        _exitHoldTimer.Start();
    }

    private void OnExitFullScreenMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer == _exitHoldPointer && !new Rect(ExitFullScreenButton.Bounds.Size).Contains(e.GetPosition(ExitFullScreenButton)))
        {
            CancelExitHold();
        }
    }

    private void OnExitFullScreenReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer == _exitHoldPointer) CancelExitHold();
    }

    private void OnExitFullScreenCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (e.Pointer == _exitHoldPointer) CancelExitHold();
    }

    private void OnExitHoldTick(object? sender, EventArgs e)
    {
        var ratio = Math.Clamp(_exitHoldClock.Elapsed.TotalMilliseconds / ExitHoldDuration.TotalMilliseconds, 0.0, 1.0);
        ExitHoldProgressBar.Value = ratio;
        if (ratio >= 1.0)
        {
            CancelExitHold();
            SetFullScreen(false);
        }
    }

    private void CancelExitHold()
    {
        _exitHoldTimer.Stop();
        _exitHoldClock.Reset();
        ExitHoldProgressBar.IsVisible = false;
        ExitHoldProgressBar.Value = 0;
        var ptr = _exitHoldPointer;
        _exitHoldPointer = null;
        if (ptr?.Captured == ExitFullScreenButton)
        {
            ptr.Capture(null);
        }
    }
}
