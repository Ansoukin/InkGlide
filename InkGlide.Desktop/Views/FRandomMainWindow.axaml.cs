using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Controls;
using FluentAvalonia.UI.Windowing;
using InkGlide.FRandom.Models;
using InkGlide.FRandom.Services;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

/// <summary>
/// InkGlide 课堂点名与计时主窗体：
/// 采用与设置中心一致的 FAAppWindow + Mica + FANavigationView 视觉体系，
/// 涵盖课堂点名、极速闪抽、课堂抽奖、随机数、三合一计时器、历史统计、公平校验与文案编排。
/// </summary>
public sealed partial class FRandomMainWindow : FAAppWindow
{
    public const string WindowId = "inkglide.frandom-main";

    private sealed record NavTab(string Id, string Title, string IconGlyph, bool ShowInSimpleMode);

    private static readonly NavTab[] Tabs =
    [
        new("rollcall", "课堂点名", FluentIcons.PeopleRegular, true),
        new("quickdraw", "极速闪抽", FluentIcons.FlashRegular, true),
        new("lottery", "课堂抽奖", FluentIcons.GiftRegular, true),
        new("randomnum", "随机数", FluentIcons.NumberSymbolRegular, false),
        new("timer", "课堂计时器", FluentIcons.TimerRegular, true),
        new("history", "历史统计", FluentIcons.HistoryRegular, false),
        new("proof", "公平校验", FluentIcons.ShieldCheckmarkRegular, false),
        new("orchestration", "文案与编排", FluentIcons.LockClosedRegular, false)
    ];

    private readonly Dictionary<string, FANavigationViewItem> _navItems = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };

    private string _activeTabId = "rollcall";
    private bool _suppressSimpleToggle = true;

    // 点名/抽奖/随机数瞬态选择与最近展示状态
    private string _selectedRosterId = "default";
    private string _selectedGroup = "全部";
    private string _selectedGender = "全部";
    private int _rollCallCount = 1;
    private IReadOnlyList<DrawPickedItem> _lastRollCallItems = [];
    private IReadOnlyList<DrawPickedItem> _lastQuickDrawItems = [];
    private IReadOnlyList<DrawPickedItem> _lastLotteryItems = [];
    private string _selectedPoolId = "default";
    private int _lotteryCount = 1;
    private int _numMin = 1;
    private int _numMax = 50;
    private int _numStep = 1;
    private int _numCount = 1;
    private bool _numAllowRepeat;
    private string _numExcludedText = string.Empty;
    private IReadOnlyList<int> _lastRandomNumbers = [];
    private readonly Dictionary<int, int> _randomNumberDistribution = [];

    // 三合一计时器运行状态
    private int _timerSubMode; // 0=倒计时, 1=秒表, 2=时钟
    private TimeSpan _countdownTotal = TimeSpan.FromMinutes(5);
    private TimeSpan _countdownRemaining = TimeSpan.FromMinutes(5);
    private bool _countdownRunning;
    private DateTimeOffset _countdownEndUtc;
    private TimeSpan _stopwatchAccumulated = TimeSpan.Zero;
    private bool _stopwatchRunning;
    private DateTimeOffset _stopwatchStartUtc;
    private readonly List<string> _stopwatchLaps = [];
    private TimerMiniWindow? _timerMiniWindow;

    // 编排三步确认门控状态
    private int _orchestrationGateStep;
    private bool _orchestrationSessionUnlocked;

    // 实时局部刷新引用（计时器）
    private TextBlock? _timerBigReadout;
    private ProgressBar? _timerProgressBar;
    private Canvas? _analogClockCanvas;
    private TextBlock? _timerDateSubtitle;

    private FRandomStoreService Store => App.CurrentApp.FRandomStore;
    private FRandomCoordinatorService Coordinator => App.CurrentApp.FRandomCoordinator;
    private FRandomSecurityService Security => App.CurrentApp.FRandomSecurity;

    public FRandomMainWindow() : this("rollcall")
    {
    }

    public FRandomMainWindow(string initialTabId)
    {
        InitializeComponent();
        TitleBar.ExtendsContentIntoTitleBar = true;
        TitleBar.Height = 48;

        TrySetWindowIcon();
        OpenSettingsButton.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                new TextBlock
                {
                    Text = FluentIcons.SettingsRegular,
                    FontFamily = SuiteUiResources.FluentIconsFontFamily,
                    FontSize = 14,
                    VerticalAlignment = VerticalAlignment.Center
                },
                new TextBlock { Text = "设置", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center }
            }
        };

        _activeTabId = string.IsNullOrWhiteSpace(initialTabId) ? "rollcall" : initialTabId;

        _suppressSimpleToggle = true;
        SimpleModeToggle.IsChecked = App.CurrentApp.SettingsService.Current.FRandomSimpleModeEnabled;
        _suppressSimpleToggle = false;

        BuildNavList();
        Coordinator.CourseLinkageNotified += msg => Dispatcher.UIThread.Post(() =>
        {
            StatusFooterText.Text = msg;
            UpdateSubjectBadge();
        });
        Store.DataChanged += () => Dispatcher.UIThread.Post(() =>
        {
            if (_activeTabId is "rollcall" or "lottery" or "history" or "proof")
            {
                RenderActivePage();
            }
        });

        _clockTimer.Tick += OnClockTimerTick;
        _clockTimer.Start();

        Closed += async (_, _) =>
        {
            _clockTimer.Stop();
            _timerMiniWindow?.Close();
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
            await App.CurrentApp.FabricBus.ReportRuntimeStatesAsync(frandomOpen: false);
        };

        UpdateSubjectBadge();
        SelectTab(_activeTabId);
    }

    public void ShowZeroFlash(string? targetTabId = null)
    {
        if (!string.IsNullOrWhiteSpace(targetTabId))
        {
            SelectTab(targetTabId);
        }

        var elevateAboveBoard = App.CurrentApp.WindowCoordinator.IsFullscreenBoardActive;
        Topmost = elevateAboveBoard;
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        Activate();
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
                    Win32WindowHelper.SetWindowPos(
                        handle,
                        Win32WindowHelper.HwndNoTopMost,
                        0, 0, 0, 0,
                        Win32WindowHelper.SwpNoMove | Win32WindowHelper.SwpNoSize | Win32WindowHelper.SwpShowWindow);
                }
            }

            Opacity = 1;
            Activate();
            App.CurrentApp.WindowCoordinator.RestackAll();
            await App.CurrentApp.FabricBus.ReportRuntimeStatesAsync(frandomOpen: true);
            await Coordinator.RefreshHostClockOffsetAsync();
        }, DispatcherPriority.Loaded);
    }

    public void StartCountdownFromExternal(int durationSeconds)
    {
        _timerSubMode = 0;
        _countdownTotal = TimeSpan.FromSeconds(Math.Clamp(durationSeconds, 5, 36000));
        _countdownRemaining = _countdownTotal;
        _countdownEndUtc = DateTimeOffset.UtcNow + _countdownRemaining;
        _countdownRunning = true;
        SelectTab("timer");
        OpenTimerMiniWindow();
    }

    public void SelectTab(string tabId)
    {
        _activeTabId = _navItems.ContainsKey(tabId) ? tabId : "rollcall";
        if (_navItems.TryGetValue(_activeTabId, out var navItem))
        {
            NavView.SelectedItem = navItem;
        }
        RenderActivePage();
        MainScrollViewer.Offset = Vector.Zero;
    }

    private void TrySetWindowIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://InkGlide/Assets/AppLogo.ico"));
            Icon = new Bitmap(stream);
        }
        catch
        {
            // 忽略图标加载异常。
        }
    }

    private void BuildNavList()
    {
        NavView.MenuItems.Clear();
        _navItems.Clear();
        var isSimple = App.CurrentApp.SettingsService.Current.FRandomSimpleModeEnabled;

        foreach (var tab in Tabs)
        {
            if (isSimple && !tab.ShowInSimpleMode)
            {
                continue;
            }

            var item = new FANavigationViewItem
            {
                Content = tab.Title,
                Tag = tab.Id,
                IconSource = new FAFontIconSource
                {
                    FontFamily = SuiteUiResources.FluentIconsFontFamily,
                    Glyph = tab.IconGlyph
                }
            };
            _navItems[tab.Id] = item;
            NavView.MenuItems.Add(item);
        }

        if (!_navItems.ContainsKey(_activeTabId))
        {
            _activeTabId = "rollcall";
        }
    }

    private void OnNavigationItemInvoked(object? sender, FANavigationViewItemInvokedEventArgs e)
    {
        if (e.InvokedItemContainer is FANavigationViewItem { Tag: string tabId })
        {
            SelectTab(tabId);
        }
    }

    private void UpdateSubjectBadge()
    {
        if (!string.IsNullOrWhiteSpace(Coordinator.ActiveSubjectName))
        {
            SubjectLinkageBadge.IsVisible = true;
            SubjectLinkageText.Text = $"当前学科 · {Coordinator.ActiveSubjectName}";
        }
        else
        {
            SubjectLinkageBadge.IsVisible = false;
        }
    }

    private void RenderActivePage()
    {
        _timerBigReadout = null;
        _timerProgressBar = null;
        _analogClockCanvas = null;
        _timerDateSubtitle = null;

        PageContentHost.Children.Clear();
        BuildFRandomTabBody(_activeTabId, PageContentHost);
    }

    private void OnClockTimerTick(object? sender, EventArgs e)
    {
        var now = Coordinator.GetSynchronizedLocalNow();
        ClockFooterText.Text = $"{now:HH:mm:ss} · {Coordinator.ClockSyncSummary}";

        if (_countdownRunning)
        {
            var left = _countdownEndUtc - DateTimeOffset.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                _countdownRunning = false;
                _countdownRemaining = TimeSpan.Zero;
                StatusFooterText.Text = "课堂倒计时已结束！";
                _ = Coordinator.NotifyTimerFinishedAsync("课堂倒计时");
            }
            else
            {
                _countdownRemaining = left;
            }
        }

        var currentStopwatch = _stopwatchRunning
            ? _stopwatchAccumulated + (DateTimeOffset.UtcNow - _stopwatchStartUtc)
            : _stopwatchAccumulated;

        string miniLabel;
        string miniReadout;
        bool miniRunning;
        double? miniProgress = null;

        if (_timerSubMode == 0)
        {
            miniLabel = "倒计时";
            miniReadout = FormatTimeSpan(_countdownRemaining, showMs: false);
            miniRunning = _countdownRunning;
            var pct = _countdownTotal.TotalSeconds > 0
                ? Math.Clamp(_countdownRemaining.TotalSeconds / _countdownTotal.TotalSeconds * 100.0, 0, 100)
                : 0;
            miniProgress = pct;

            if (_timerBigReadout is not null)
            {
                _timerBigReadout.Text = miniReadout;
            }
            if (_timerProgressBar is not null)
            {
                _timerProgressBar.Value = pct;
                _timerProgressBar.Foreground = pct < 15
                    ? new SolidColorBrush(Color.Parse("#FFE53935"))
                    : (pct < 35 ? new SolidColorBrush(Color.Parse("#FFFB8C00")) : new SolidColorBrush(Color.Parse("#FF10B981")));
            }
        }
        else if (_timerSubMode == 1)
        {
            var showMs = App.CurrentApp.SettingsService.Current.FRandomTimerStopwatchShowMs;
            miniLabel = "秒表";
            miniReadout = FormatTimeSpan(currentStopwatch, showMs);
            miniRunning = _stopwatchRunning;
            if (_timerBigReadout is not null)
            {
                _timerBigReadout.Text = miniReadout;
            }
            if (_analogClockCanvas is not null)
            {
                DrawAnalogHands(_analogClockCanvas, currentStopwatch.Minutes, currentStopwatch.Seconds + currentStopwatch.Milliseconds / 1000.0, isStopwatch: true);
            }
        }
        else
        {
            miniLabel = "校时时钟";
            miniReadout = now.ToString("HH:mm:ss");
            miniRunning = true;
            if (_timerBigReadout is not null)
            {
                _timerBigReadout.Text = miniReadout;
            }
            if (_timerDateSubtitle is not null)
            {
                _timerDateSubtitle.Text = $"{now:yyyy年MM月dd日 dddd} · {Coordinator.ClockSyncSummary}";
            }
            if (_analogClockCanvas is not null)
            {
                DrawAnalogHands(_analogClockCanvas, now.Hour % 12 * 5 + now.Minute / 12.0, now.Second + now.Millisecond / 1000.0, isStopwatch: false, minuteHand: now.Minute + now.Second / 60.0);
            }
        }

        if (_timerMiniWindow is { IsVisible: true })
        {
            _timerMiniWindow.UpdateDisplay(miniLabel, miniReadout, miniRunning, Coordinator.IsHostClockSynced, miniProgress);
        }
    }

    private void OpenTimerMiniWindow()
    {
        if (_timerMiniWindow is null)
        {
            _timerMiniWindow = new TimerMiniWindow();
            _timerMiniWindow.RestoreRequested += () =>
            {
                _timerMiniWindow.Hide();
                ShowZeroFlash("timer");
            };
            _timerMiniWindow.ToggleRunRequested += ToggleCurrentTimerRun;
            _timerMiniWindow.ResetRequested += ResetCurrentTimer;
        }

        _timerMiniWindow.ShowZeroFlash();
    }

    private void ToggleCurrentTimerRun()
    {
        if (_timerSubMode == 0)
        {
            if (_countdownRunning)
            {
                _countdownRemaining = TimeSpan.FromSeconds(Math.Max(0, (_countdownEndUtc - DateTimeOffset.UtcNow).TotalSeconds));
                _countdownRunning = false;
            }
            else
            {
                if (_countdownRemaining <= TimeSpan.Zero)
                {
                    _countdownRemaining = _countdownTotal;
                }
                _countdownEndUtc = DateTimeOffset.UtcNow + _countdownRemaining;
                _countdownRunning = true;
            }
        }
        else if (_timerSubMode == 1)
        {
            if (_stopwatchRunning)
            {
                _stopwatchAccumulated += DateTimeOffset.UtcNow - _stopwatchStartUtc;
                _stopwatchRunning = false;
            }
            else
            {
                _stopwatchStartUtc = DateTimeOffset.UtcNow;
                _stopwatchRunning = true;
            }
        }

        if (_activeTabId == "timer")
        {
            RenderActivePage();
        }
    }

    private void ResetCurrentTimer()
    {
        if (_timerSubMode == 0)
        {
            _countdownRunning = false;
            _countdownRemaining = _countdownTotal;
        }
        else if (_timerSubMode == 1)
        {
            _stopwatchRunning = false;
            _stopwatchAccumulated = TimeSpan.Zero;
            _stopwatchLaps.Clear();
        }

        if (_activeTabId == "timer")
        {
            RenderActivePage();
        }
    }

    private static string FormatTimeSpan(TimeSpan ts, bool showMs)
    {
        if (ts.TotalHours >= 1)
        {
            return showMs
                ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds / 10:D2}"
                : $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}";
        }

        return showMs
            ? $"{ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds / 10:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    private void OnSimpleModeChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressSimpleToggle) return;
        var settings = App.CurrentApp.SettingsService.Current;
        settings.FRandomSimpleModeEnabled = SimpleModeToggle.IsChecked == true;
        _ = App.CurrentApp.SettingsService.SaveAsync(settings, ["frandom.simpleModeEnabled"]);
        BuildNavList();
        SelectTab(_activeTabId);
    }

    private void OnOpenSettingsClick(object? sender, RoutedEventArgs e) =>
        App.CurrentApp.ShowSettingsWindow("frandom");
}
