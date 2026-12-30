using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Desktop.Services;

namespace InkGlide.Desktop.Controls;

/// <summary>
/// 嵌入自由白板与视频展台的原生课堂计时组件：
/// 采用全实心 Fluent 图标、明暗双主题显式前景隔离、公历与传统农历展示，以及触手可及的底部悬浮小卡。
/// </summary>
public sealed partial class BoardTimerWidget : UserControl
{
    private static readonly Color BoardAccentBlue = Color.Parse("#FF2563EB");
    private static readonly Color BoardLightOuterBg = Color.Parse("#FFF4F5F7");
    private static readonly Color BoardLightInnerBg = Color.Parse("#FFFFFFFF");
    private static readonly Color BoardLightInnerBorder = Color.Parse("#FFE2E4E9");
    private static readonly Color BoardDarkOuterBg = Color.Parse("#FF1E1F22");
    private static readonly Color BoardDarkInnerBg = Color.Parse("#FF2A2B30");
    private static readonly Color BoardDarkInnerBorder = Color.Parse("#FF3F4046");

    private readonly TranslateTransform _expandedDrag = new(0, 0);
    private readonly TranslateTransform _compactDrag = new(0, 0);

    private bool _consumerAttached;
    private bool _useLightTheme = true;
    private bool _isCompactMode;
    private bool _showRecentPresets;
    private bool _isDragging;
    private Control? _dragTarget;
    private Point _dragStartPoint;
    private double _dragStartX;
    private double _dragStartY;

    private ClassroomTimerService Timer => App.CurrentApp.TimerService;

    public event Action? PopOutMainRequested;

    public BoardTimerWidget()
    {
        InitializeComponent();

        ExpandedCard.RenderTransform = _expandedDrag;
        CompactCard.RenderTransform = _compactDrag;

        ExpandedHeaderIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        ExpandedHeaderIcon.Text = FluentIcons.TimerFilled;

        MinimizeToCompactBtn.Content = CreateIcon(FluentIcons.PictureInPictureEnterFilled, 17);
        PopOutMainBtn.Content = CreateIcon(FluentIcons.WindowFilled, 17);
        CloseExpandedBtn.Content = CreateIcon(FluentIcons.DismissFilled, 15.5);

        HourPlusBtn.Content = CreateIcon(FluentIcons.AddFilled, 17);
        HourMinusBtn.Content = CreateIcon(FluentIcons.SubtractFilled, 17);
        MinutePlusBtn.Content = CreateIcon(FluentIcons.AddFilled, 17);
        MinuteMinusBtn.Content = CreateIcon(FluentIcons.SubtractFilled, 17);
        SecondPlusBtn.Content = CreateIcon(FluentIcons.AddFilled, 17);
        SecondMinusBtn.Content = CreateIcon(FluentIcons.SubtractFilled, 17);

        BigStartPauseBtn.Content = CreateIcon(FluentIcons.PlayFilled, 24);
        CompactExpandBtn.Content = CreateIcon(FluentIcons.FullScreenMaximizeFilled, 14);
        CompactCloseBtn.Content = CreateIcon(FluentIcons.DismissFilled, 13);
        CompactResetBtn.Content = CreateIcon(FluentIcons.ArrowResetFilled, 15.5);
        CompactStartPauseBtn.Content = CreateIcon(FluentIcons.PlayFilled, 16);

        Timer.StateChanged += OnTimerStateChanged;
        DetachedFromVisualTree += (_, _) => DetachIfNeeded();
        ApplyBoardTheme(useLightTheme: true);
    }

    public void OpenInBoard(bool expandSetupPanel)
    {
        IsVisible = true;
        _isCompactMode = !expandSetupPanel;
        ExpandedCard.IsVisible = !_isCompactMode;
        CompactCard.IsVisible = _isCompactMode;

        if (!_isCompactMode)
        {
            _expandedDrag.X = 0;
            _expandedDrag.Y = 0;
        }

        AttachIfNeeded();
        SyncFromTimer();
    }

    public void CloseInBoard()
    {
        IsVisible = false;
        DetachIfNeeded();
    }

    public void ApplyBoardTheme(bool useLightTheme)
    {
        _useLightTheme = useLightTheme;
        WidgetThemeScope.RequestedThemeVariant = useLightTheme ? ThemeVariant.Light : ThemeVariant.Dark;

        var primaryFg = new SolidColorBrush(useLightTheme ? Color.Parse("#FF18181B") : Color.Parse("#FFF4F4F5"));
        var secondaryFg = new SolidColorBrush(useLightTheme ? Color.Parse("#FF52525B") : Color.Parse("#FFB4B4BC"));
        var tertiaryFg = new SolidColorBrush(useLightTheme ? Color.Parse("#FF71717A") : Color.Parse("#FF9696A0"));
        var dividerBrush = new SolidColorBrush(useLightTheme ? Color.Parse("#FFE4E6EB") : Color.Parse("#FF3A3B42"));
        var accentBorder = new SolidColorBrush(BoardAccentBlue);
        var outerBg = new SolidColorBrush(useLightTheme ? BoardLightOuterBg : BoardDarkOuterBg);
        var innerBg = new SolidColorBrush(useLightTheme ? BoardLightInnerBg : BoardDarkInnerBg);
        var innerBorder = new SolidColorBrush(useLightTheme ? BoardLightInnerBorder : BoardDarkInnerBorder);
        var titleFg = new SolidColorBrush(useLightTheme ? BoardAccentBlue : Color.Parse("#FF60A5FA"));
        var digitBoxBg = new SolidColorBrush(useLightTheme ? Color.Parse("#FFF8FAFC") : Color.Parse("#FF222328"));

        // 显式覆写继承前景色，彻底杜绝深色系统下浅色卡片内文字变白隐身
        TextElement.SetForeground(ScopeRootGrid, primaryFg);

        ExpandedCard.Background = outerBg;
        ExpandedCard.BorderBrush = accentBorder;
        ExpandedInnerFrame.Background = innerBg;
        ExpandedInnerFrame.BorderBrush = innerBorder;
        ExpandedHeaderIcon.Foreground = titleFg;
        ExpandedHeaderTitle.Foreground = titleFg;

        ModeSwitchShell.Background = innerBg;
        ModeSwitchShell.BorderBrush = innerBorder;
        CountdownStageDivider.Background = dividerBrush;
        BoardStopwatchDivider.Background = dividerBrush;
        BoardLapsCard.Background = digitBoxBg;
        BoardLapsCard.BorderBrush = innerBorder;

        HourDigitBox.Background = digitBoxBg;
        HourDigitBox.BorderBrush = innerBorder;
        MinuteDigitBox.Background = digitBoxBg;
        MinuteDigitBox.BorderBrush = innerBorder;
        SecondDigitBox.Background = digitBoxBg;
        SecondDigitBox.BorderBrush = innerBorder;
        Colon1Text.Foreground = primaryFg;
        Colon2Text.Foreground = primaryFg;

        BoardClockDateText.Foreground = secondaryFg;
        BoardClockLunarText.Foreground = tertiaryFg;

        // 白板内紧凑小卡使用中性灰（R == G == B）避免表面偏蓝
        CompactCard.Background = new SolidColorBrush(useLightTheme
            ? Color.FromArgb(0xF5, 0xF9, 0xF9, 0xF9)
            : Color.FromArgb(0xF2, 0x28, 0x28, 0x28));
        CompactCard.BorderBrush = new SolidColorBrush(useLightTheme
            ? Color.FromArgb(0x18, 0x00, 0x00, 0x00)
            : Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
        CompactTopHighlight.Background = new SolidColorBrush(useLightTheme
            ? Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));

        var compactSubtleFg = new SolidColorBrush(useLightTheme
            ? Color.FromArgb(0x9E, 0x00, 0x00, 0x00)
            : Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF));
        CompactModeText.Foreground = compactSubtleFg;
        CompactDateSubText.Foreground = compactSubtleFg;
        CompactExpandBtn.Foreground = compactSubtleFg;
        CompactCloseBtn.Foreground = compactSubtleFg;

        CompactResetBtn.Background = new SolidColorBrush(useLightTheme
            ? Color.FromArgb(0xB8, 0xFF, 0xFF, 0xFF)
            : Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
        CompactResetBtn.BorderBrush = new SolidColorBrush(useLightTheme
            ? Color.FromArgb(0x18, 0x00, 0x00, 0x00)
            : Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF));
        CompactResetBtn.Foreground = primaryFg;

        CompactProgressBar.Background = new SolidColorBrush(useLightTheme
            ? Color.FromArgb(0x12, 0x00, 0x00, 0x00)
            : Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));

        SyncFromTimer();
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

    private void OnTimerStateChanged()
    {
        if (!IsVisible) return;
        SyncFromTimer();
    }

    private void SyncFromTimer()
    {
        var mode = Timer.Mode;
        var isCountdown = mode == ClassroomTimerMode.Countdown;
        var isStopwatch = mode == ClassroomTimerMode.Stopwatch;
        var isClock = mode == ClassroomTimerMode.Clock;

        UpdateModeButtons(mode);
        CountdownStagePanel.IsVisible = isCountdown;
        StopwatchStagePanel.IsVisible = isStopwatch;
        ClockStagePanel.IsVisible = isClock;
        ExpandedBottomControls.IsVisible = !isClock;

        BigStartPauseBtn.Content = CreateIcon(Timer.IsRunning ? FluentIcons.PauseFilled : FluentIcons.PlayFilled, 24);
        CompactStartPauseBtn.Content = CreateIcon(Timer.IsRunning ? FluentIcons.PauseFilled : FluentIcons.PlayFilled, 15.5);
        CompactModeText.Text = isClock ? string.Empty : Timer.ModeDisplayName;
        CompactModeText.IsVisible = !isClock;
        CompactReadoutText.Text = Timer.DisplayTimeText;
        CompactReadoutText.FontSize = isClock ? 38 : 42;
        CompactActionGroup.IsVisible = !isClock;
        CompactDateSubText.IsVisible = isClock;

        var primaryFg = new SolidColorBrush(_useLightTheme ? Color.Parse("#FF18181B") : Color.Parse("#FFF4F4F5"));
        var accentBrush = new SolidColorBrush(BoardAccentBlue);

        if (isCountdown)
        {
            var span = Timer.CountdownRemaining <= TimeSpan.Zero
                ? TimeSpan.Zero
                : TimeSpan.FromSeconds(Math.Ceiling(Timer.CountdownRemaining.TotalSeconds));
            HourDigitText.Text = ((int)span.TotalHours).ToString("D2");
            MinuteDigitText.Text = span.Minutes.ToString("D2");
            SecondDigitText.Text = span.Seconds.ToString("D2");

            var showSteppers = !Timer.IsRunning;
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
            CompactReadoutText.Foreground = digitFg;

            ExpandedProgressBar.Value = Timer.IsFinished ? 0 : Math.Clamp(pct, 0, 100);
            ExpandedProgressBar.Foreground = statusBrush;
            CompactProgressBar.IsVisible = true;
            CompactProgressBar.Value = Timer.IsFinished ? 0 : Math.Clamp(pct, 0, 100);
            CompactProgressBar.Foreground = statusBrush;

            UpdatePresetTabs();
        }
        else if (isStopwatch)
        {
            BoardStopwatchText.Text = Timer.DisplayTimeText;
            BoardStopwatchText.Foreground = primaryFg;
            CompactReadoutText.Foreground = primaryFg;
            CompactProgressBar.IsVisible = false;

            var hasLaps = Timer.Laps.Count > 0;
            BoardClearLapsBtn.IsVisible = hasLaps;
            BoardStopwatchDivider.IsVisible = hasLaps;
            BoardLapsCard.IsVisible = hasLaps;
            StopwatchStagePanel.ColumnSpacing = hasLaps ? 22 : 0;
            StopwatchStagePanel.ColumnDefinitions = ColumnDefinitions.Parse(hasLaps ? "*,Auto,Auto" : "*");
            if (hasLaps)
            {
                RebuildLaps(primaryFg);
            }
        }
        else
        {
            var now = Timer.CurrentClockTime;
            BoardClockText.Text = now.ToString("HH:mm:ss");
            BoardClockText.Foreground = primaryFg;
            BoardClockDateText.Text = ClassroomTimerService.FormatSolarDateLine(now);
            BoardClockLunarText.Text = Timer.LunarDateText;
            BoardClockLunarText.IsVisible = !string.IsNullOrEmpty(BoardClockLunarText.Text);

            var lunarShort = Timer.CompactLunarDateText;
            CompactDateSubText.Text = string.IsNullOrEmpty(lunarShort)
                ? $"{now:M月d日 ddd}"
                : $"{now:M月d日} · {lunarShort}";
            CompactReadoutText.Foreground = primaryFg;
            CompactProgressBar.IsVisible = false;
        }
    }

    private void UpdateModeButtons(ClassroomTimerMode active)
    {
        var activeBg = new SolidColorBrush(BoardAccentBlue);
        var activeFg = Brushes.White;
        var normalFg = new SolidColorBrush(_useLightTheme ? Color.Parse("#FF3F3F46") : Color.Parse("#FFD4D4D8"));

        StyleTab(ModeCountdownBtn, active == ClassroomTimerMode.Countdown, activeBg, activeFg, normalFg);
        StyleTab(ModeStopwatchBtn, active == ClassroomTimerMode.Stopwatch, activeBg, activeFg, normalFg);
        StyleTab(ModeClockBtn, active == ClassroomTimerMode.Clock, activeBg, activeFg, normalFg);
    }

    private void UpdatePresetTabs()
    {
        var activeBg = new SolidColorBrush(Color.Parse(_useLightTheme ? "#1A2563EB" : "#3360A5FA"));
        var activeFg = new SolidColorBrush(_useLightTheme ? BoardAccentBlue : Color.Parse("#FF93C5FD"));
        var normalFg = new SolidColorBrush(_useLightTheme ? Color.Parse("#FF52525B") : Color.Parse("#FFA1A1AA"));

        StyleTab(PresetCommonBtn, !_showRecentPresets, activeBg, activeFg, normalFg);
        StyleTab(PresetRecentBtn, _showRecentPresets, activeBg, activeFg, normalFg);

        CommonPresetGrid.IsVisible = !_showRecentPresets;
        RecentPresetGrid.IsVisible = _showRecentPresets;

        if (_showRecentPresets)
        {
            RecentPresetGrid.Children.Clear();
            var list = Timer.RecentPresets;
            if (list.Count == 0)
            {
                RecentPresetGrid.Columns = 1;
                RecentPresetGrid.Rows = 1;
                RecentPresetGrid.Children.Add(new TextBlock
                {
                    Text = "暂无记录",
                    FontSize = 14,
                    Opacity = 0.6,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else
            {
                RecentPresetGrid.Columns = 3;
                RecentPresetGrid.Rows = 2;
                foreach (var preset in list)
                {
                    var sec = preset.Seconds;
                    var btn = new Button
                    {
                        Content = preset.Label,
                        Height = 52,
                        FontSize = 16.5,
                        FontWeight = FontWeight.SemiBold,
                        CornerRadius = new CornerRadius(8),
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    };
                    btn.Click += (_, _) => Timer.SetCountdownDuration(TimeSpan.FromSeconds(sec), rememberPreset: true);
                    RecentPresetGrid.Children.Add(btn);
                }
            }
        }
    }

    private void RebuildLaps(IBrush primaryFg)
    {
        BoardLapsPanel.Children.Clear();
        foreach (var lap in Timer.Laps)
        {
            var row = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("38,*,*"), Margin = new Thickness(4, 3) };
            row.Children.Add(new TextBlock { Text = $"#{lap.Index}", FontSize = 13, Foreground = primaryFg, Opacity = 0.65, [Grid.ColumnProperty] = 0 });
            row.Children.Add(new TextBlock { Text = lap.LapText, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = primaryFg, [Grid.ColumnProperty] = 1 });
            row.Children.Add(new TextBlock { Text = lap.TotalText, FontSize = 13.5, Foreground = primaryFg, Opacity = 0.8, HorizontalAlignment = HorizontalAlignment.Right, [Grid.ColumnProperty] = 2 });
            BoardLapsPanel.Children.Add(row);
        }
    }

    private static void StyleTab(Button btn, bool active, IBrush activeBg, IBrush activeFg, IBrush normalFg)
    {
        btn.Background = active ? activeBg : Brushes.Transparent;
        btn.Foreground = active ? activeFg : normalFg;
        btn.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
    }

    private static TextBlock CreateIcon(string glyph, double fontSize) => new()
    {
        Text = glyph,
        FontFamily = SuiteUiResources.FluentIconsFontFamily,
        FontSize = fontSize,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private void OnDragPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border card) return;
        if (!e.GetCurrentPoint(card).Properties.IsLeftButtonPressed) return;
        if (IsInsideInteractiveButton(e.Source as Visual)) return;
        if (TopLevel.GetTopLevel(this) is not Visual root) return;

        _isDragging = true;
        _dragTarget = card;
        _dragStartPoint = e.GetPosition(root);
        var tr = ReferenceEquals(card, ExpandedCard) ? _expandedDrag : _compactDrag;
        _dragStartX = tr.X;
        _dragStartY = tr.Y;
        e.Pointer.Capture(card);
        e.Handled = true;
    }

    private void OnDragPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging || _dragTarget is null || TopLevel.GetTopLevel(this) is not Visual root) return;

        var pos = e.GetPosition(root);
        var rawX = _dragStartX + (pos.X - _dragStartPoint.X);
        var rawY = _dragStartY + (pos.Y - _dragStartPoint.Y);

        var hostW = Math.Max(640, root.Bounds.Width);
        var hostH = Math.Max(480, root.Bounds.Height);
        var cardW = Math.Max(220, _dragTarget.Bounds.Width);
        var cardH = Math.Max(100, _dragTarget.Bounds.Height);

        if (ReferenceEquals(_dragTarget, ExpandedCard))
        {
            var maxDx = Math.Max(40, (hostW - cardW) / 2.0 - 16);
            var maxDy = Math.Max(40, (hostH - cardH) / 2.0 - 60);
            _expandedDrag.X = Math.Clamp(rawX, -maxDx, maxDx);
            _expandedDrag.Y = Math.Clamp(rawY, -maxDy, maxDy);
        }
        else
        {
            var minX = -(hostW - cardW - 44);
            var minY = -(hostH - cardH - 96);
            _compactDrag.X = Math.Clamp(rawX, minX, 16);
            _compactDrag.Y = Math.Clamp(rawY, minY, 10);
        }

        e.Handled = true;
    }

    private void OnDragPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        if (_dragTarget is not null && e.Pointer.Captured == _dragTarget)
        {
            e.Pointer.Capture(null);
        }
        _dragTarget = null;
        e.Handled = true;
    }

    private void OnDragPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _isDragging = false;
        _dragTarget = null;
    }

    private static bool IsInsideInteractiveButton(Visual? source)
    {
        var current = source;
        while (current is not null)
        {
            if (current is Button) return true;
            current = current.GetVisualParent();
        }
        return false;
    }

    private void OnModeCountdownClick(object? sender, RoutedEventArgs e) => Timer.SetMode(ClassroomTimerMode.Countdown);
    private void OnModeStopwatchClick(object? sender, RoutedEventArgs e) => Timer.SetMode(ClassroomTimerMode.Stopwatch);
    private void OnModeClockClick(object? sender, RoutedEventArgs e) => Timer.SetMode(ClassroomTimerMode.Clock);

    private void OnPresetCommonClick(object? sender, RoutedEventArgs e)
    {
        _showRecentPresets = false;
        UpdatePresetTabs();
    }

    private void OnPresetRecentClick(object? sender, RoutedEventArgs e)
    {
        _showRecentPresets = true;
        UpdatePresetTabs();
    }

    private void OnPresetClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string raw } && int.TryParse(raw, out var sec))
        {
            Timer.SetCountdownDuration(TimeSpan.FromSeconds(sec), rememberPreset: true);
        }
    }

    private void OnAdjustTimeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string raw } && int.TryParse(raw, out var delta))
        {
            Timer.AdjustCountdownSeconds(delta);
        }
    }

    private void OnStartPauseClick(object? sender, RoutedEventArgs e) => Timer.ToggleStartPause();
    private void OnResetClick(object? sender, RoutedEventArgs e) => Timer.Reset();
    private void OnAddLapClick(object? sender, RoutedEventArgs e) => Timer.AddLap();
    private void OnClearLapsClick(object? sender, RoutedEventArgs e) => Timer.ClearLaps();
    private void OnPopOutMainClick(object? sender, RoutedEventArgs e) => PopOutMainRequested?.Invoke();
    private void OnCloseWidgetClick(object? sender, RoutedEventArgs e) => CloseInBoard();

    private void OnSwitchToCompactClick(object? sender, RoutedEventArgs e)
    {
        _isCompactMode = true;
        ExpandedCard.IsVisible = false;
        CompactCard.IsVisible = true;
        SyncFromTimer();
    }

    private void OnSwitchToExpandedClick(object? sender, RoutedEventArgs e)
    {
        _isCompactMode = false;
        CompactCard.IsVisible = false;
        ExpandedCard.IsVisible = true;
        SyncFromTimer();
    }
}
