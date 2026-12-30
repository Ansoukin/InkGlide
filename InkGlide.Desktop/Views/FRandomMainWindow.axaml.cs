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
using FluentAvalonia.UI.Controls;
using FluentAvalonia.UI.Windowing;
using InkGlide.Core.Models;
using InkGlide.Desktop.Services;
using InkGlide.FRandom.Models;
using InkGlide.FRandom.Services;
using InkGlide.Platforms.Windows;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop.Views;

public sealed partial class FRandomMainWindow : FAAppWindow
{
    public const string WindowId = "inkglide.frandom-main";
    private const string NumberModeRosterTag = "__number__";

    private sealed record RailEntry(string Id, string Label, string RegularGlyph, string FilledGlyph, bool IsAction = false);

    private sealed class StageSlotVisual
    {
        public required Border Frame { get; init; }
        public required TextBlock RollingText { get; init; }
        public required TranslateTransform Translate { get; init; }
        public required ScaleTransform Scale { get; init; }
        public required RotateTransform Rotate { get; init; }
        public bool IsLocked { get; set; }
    }

    private readonly DispatcherTimer _infoBarHideTimer = new() { Interval = TimeSpan.FromSeconds(4) };

    private string _activePageId = "rollcall";

    // 点名状态
    private string _selectedRosterId = "default";
    private string _selectedGroup = "全部";
    private string _selectedGender = "全部";
    private int _rollCallCount = 1;
    private int _numberMin = 1;
    private int _numberMax = 50;
    private IReadOnlyList<DrawPickedItem> _lastRollCallItems = [];

    // 抽奖状态
    private string _selectedPoolId = "default";
    private int _lotteryCount = 1;
    private IReadOnlyList<DrawPickedItem> _lastLotteryItems = [];

    // 历史记录状态
    private int _historySubTab; // 0=点名历史, 1=抽奖历史
    private string _historyRosterFilter = "default";
    private string _historyPoolFilter = "all";
    private int _historyViewMode; // 0=成员统计, 1=逐次记录
    private string _historySubjectFilter = "全部";
    private int _historyPageIndex = 1;
    private const int HistoryPageSize = 15;

    // 多槽位等宽原位悬念动画状态
    private bool _isRolling;
    private bool _isManualStopRoll;
    private string _rollingTargetPage = "rollcall";
    private CancellationTokenSource? _rollSessionCts;
    private TaskCompletionSource<bool>? _manualStopSignal;
    private readonly List<StageSlotVisual> _stageSlots = [];
    private Border? _stageHostContainer;
    private Button? _activeStartButton;
    private TextBlock? _activeCountSummaryText;

    // 临时倒计时迷你窗兼容引用（待独立计时器专项改造后迁移）
    private TimerMiniWindow? _fallbackTimerMini;
    private DispatcherTimer? _fallbackTimerTick;
    private TimeSpan _fallbackTotal = TimeSpan.FromMinutes(5);
    private TimeSpan _fallbackRemaining = TimeSpan.FromMinutes(5);
    private DateTimeOffset _fallbackEndUtc;
    private bool _fallbackRunning;

    private InkGlideSettings CurrentSettings => App.CurrentApp.SettingsService.Current;
    private FRandomStoreService Store => App.CurrentApp.FRandomStore;
    private FRandomCoordinatorService Coordinator => App.CurrentApp.FRandomCoordinator;

    public FRandomMainWindow() : this("rollcall")
    {
    }

    public FRandomMainWindow(string initialPageId)
    {
        InitializeComponent();
        TitleBar.ExtendsContentIntoTitleBar = true;
        TitleBar.Height = 42;

        TrySetWindowIcon();
        DrawerCloseButton.Content = CreateIconText(FluentIcons.DismissRegular, 14);

        _selectedRosterId = CurrentSettings.FRandomDefaultRosterId ?? "default";
        _selectedPoolId = CurrentSettings.FRandomDefaultLotteryId ?? "default";
        _historyRosterFilter = _selectedRosterId;
        _numberMin = CurrentSettings.FRandomNumberRangeMin;
        _numberMax = CurrentSettings.FRandomNumberRangeMax;

        _activePageId = NormalizePageId(initialPageId);
        if (string.Equals(initialPageId, "randomnum", StringComparison.OrdinalIgnoreCase))
        {
            _selectedRosterId = NumberModeRosterTag;
        }

        _infoBarHideTimer.Tick += (_, _) =>
        {
            _infoBarHideTimer.Stop();
            TransientInfoBar.IsOpen = false;
            TransientInfoBar.IsVisible = false;
        };

        Coordinator.CourseLinkageNotified += OnCourseLinkageNotified;
        Store.DataChanged += OnStoreDataChanged;
        App.CurrentApp.SettingsService.SettingsChanged += OnSettingsChanged;
        App.CurrentApp.ActualThemeVariantChanged += OnThemeVariantChanged;

        Closed += async (_, _) =>
        {
            CancelRollingIfActive();
            _infoBarHideTimer.Stop();
            _fallbackTimerTick?.Stop();
            _fallbackTimerMini?.Close();
            Coordinator.CourseLinkageNotified -= OnCourseLinkageNotified;
            Store.DataChanged -= OnStoreDataChanged;
            App.CurrentApp.SettingsService.SettingsChanged -= OnSettingsChanged;
            App.CurrentApp.ActualThemeVariantChanged -= OnThemeVariantChanged;
            DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", "FRandom 主窗体已关闭。");
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
            await App.CurrentApp.FabricBus.ReportRuntimeStatesAsync(frandomOpen: false);
        };

        UpdateSubjectBadge();
        BuildLeftRail();
        RenderActivePage();
    }

    public void ShowZeroFlash(string? targetTabId = null)
    {
        if (string.Equals(targetTabId, "timer", StringComparison.OrdinalIgnoreCase))
        {
            StartCountdownFromExternal(300, autoStart: false);
            return;
        }

        if (!string.IsNullOrWhiteSpace(targetTabId))
        {
            if (string.Equals(targetTabId, "randomnum", StringComparison.OrdinalIgnoreCase))
            {
                _selectedRosterId = NumberModeRosterTag;
                SelectPage("rollcall");
            }
            else
            {
                SelectPage(NormalizePageId(targetTabId));
            }
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        var elevateAboveBoard = App.CurrentApp.WindowCoordinator.IsFullscreenBoardActive;
        var userTopmost = CurrentSettings.FRandomMainWindowTopmost;
        var keepTopMost = elevateAboveBoard || userTopmost;
        Topmost = keepTopMost;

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

                var wasMinimized = Win32WindowHelper.BringToForegroundAndRestore(handle, keepTopMost);
                DebugConsoleService.WriteLog(
                    LogLevel.Information,
                    "Window",
                    $"唤起 FRandom 主窗体（页面={_activePageId}, 置顶={keepTopMost}, 从最小化还原={wasMinimized}）");
            }

            Opacity = 1;
            Activate();
            App.CurrentApp.WindowCoordinator.RestackAll();
            await App.CurrentApp.FabricBus.ReportRuntimeStatesAsync(frandomOpen: true);
            await Coordinator.RefreshHostClockOffsetAsync();
        }, DispatcherPriority.Loaded);
    }

    public void StartCountdownFromExternal(int durationSeconds, bool autoStart = true)
    {
        _fallbackTotal = TimeSpan.FromSeconds(Math.Clamp(durationSeconds, 5, 36000));
        _fallbackRemaining = _fallbackTotal;
        _fallbackEndUtc = DateTimeOffset.UtcNow + _fallbackRemaining;
        _fallbackRunning = autoStart;

        if (_fallbackTimerMini is null)
        {
            _fallbackTimerMini = new TimerMiniWindow();
            _fallbackTimerMini.RestoreRequested += () => ShowZeroFlash("rollcall");
            _fallbackTimerMini.ToggleRunRequested += () =>
            {
                if (_fallbackRunning)
                {
                    _fallbackRunning = false;
                }
                else
                {
                    if (_fallbackRemaining <= TimeSpan.Zero) _fallbackRemaining = _fallbackTotal;
                    _fallbackEndUtc = DateTimeOffset.UtcNow + _fallbackRemaining;
                    _fallbackRunning = true;
                }
            };
            _fallbackTimerMini.ResetRequested += () =>
            {
                _fallbackRunning = false;
                _fallbackRemaining = _fallbackTotal;
            };
            _fallbackTimerMini.Closed += (_, _) => _fallbackTimerMini = null;
        }

        if (_fallbackTimerTick is null)
        {
            _fallbackTimerTick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _fallbackTimerTick.Tick += (_, _) =>
            {
                if (_fallbackRunning)
                {
                    var left = _fallbackEndUtc - DateTimeOffset.UtcNow;
                    if (left <= TimeSpan.Zero)
                    {
                        _fallbackRunning = false;
                        _fallbackRemaining = TimeSpan.Zero;
                        _ = Coordinator.NotifyTimerFinishedAsync("课堂倒计时");
                    }
                    else
                    {
                        _fallbackRemaining = left;
                    }
                }

                if (_fallbackTimerMini is { IsVisible: true })
                {
                    var pct = _fallbackTotal.TotalSeconds > 0
                        ? Math.Clamp(_fallbackRemaining.TotalSeconds / _fallbackTotal.TotalSeconds * 100.0, 0, 100)
                        : 0;
                    var text = _fallbackRemaining.TotalHours >= 1
                        ? $"{(int)_fallbackRemaining.TotalHours:D2}:{_fallbackRemaining.Minutes:D2}:{_fallbackRemaining.Seconds:D2}"
                        : $"{(int)_fallbackRemaining.TotalMinutes:D2}:{_fallbackRemaining.Seconds:D2}";
                    _fallbackTimerMini.UpdateDisplay("倒计时", text, _fallbackRunning, Coordinator.IsHostClockSynced, pct);
                }
            };
            _fallbackTimerTick.Start();
        }

        _fallbackTimerMini.ShowZeroFlash();
    }

    public void SelectPage(string pageId)
    {
        var normalized = NormalizePageId(pageId);
        if (CurrentSettings.FRandomSimpleModeEnabled && normalized == "lottery")
        {
            normalized = "rollcall";
        }

        CancelRollingIfActive();
        DrawerOverlayGrid.IsVisible = false;
        _activePageId = normalized;
        DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", $"切换主界面视图：{_activePageId}");
        BuildLeftRail();
        RenderActivePage();
    }

    private static string NormalizePageId(string? raw) => raw?.ToLowerInvariant() switch
    {
        "lottery" => "lottery",
        "history" => "history",
        _ => "rollcall"
    };

    private void OnCourseLinkageNotified(string msg) => Dispatcher.UIThread.Post(() =>
    {
        UpdateSubjectBadge();
        ShowTransientNotice(msg, FAInfoBarSeverity.Informational);
    });

    private void OnStoreDataChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (!_isRolling)
        {
            RenderActivePage();
        }
    });

    private void OnSettingsChanged(InkGlideSettings settings, IReadOnlyCollection<string> changedKeys)
    {
        if (!changedKeys.Any(k => k.StartsWith("frandom.", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            _numberMin = settings.FRandomNumberRangeMin;
            _numberMax = settings.FRandomNumberRangeMax;
            if (settings.FRandomSimpleModeEnabled && _activePageId == "lottery")
            {
                _activePageId = "rollcall";
            }

            if (!App.CurrentApp.WindowCoordinator.IsFullscreenBoardActive)
            {
                Topmost = settings.FRandomMainWindowTopmost;
            }

            BuildLeftRail();
            if (!_isRolling)
            {
                RenderActivePage();
            }
        });
    }

    private void OnThemeVariantChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        BuildLeftRail();
        if (!_isRolling)
        {
            RenderActivePage();
        }
    });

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

    private void UpdateSubjectBadge()
    {
        if (!string.IsNullOrWhiteSpace(Coordinator.ActiveSubjectName))
        {
            SubjectLinkageBadge.IsVisible = true;
            SubjectLinkageText.Text = Coordinator.ActiveSubjectName;
        }
        else
        {
            SubjectLinkageBadge.IsVisible = false;
        }
    }

    private void BuildLeftRail()
    {
        LeftRailHost.Children.Clear();
        var isSimple = CurrentSettings.FRandomSimpleModeEnabled;

        var entries = new List<RailEntry>
        {
            new("rollcall", "点名", FluentIcons.PeopleRegular, FluentIcons.PeopleFilled)
        };
        if (!isSimple)
        {
            entries.Add(new("lottery", "抽奖", FluentIcons.GiftRegular, FluentIcons.GiftFilled));
        }
        entries.Add(new("history", "历史记录", FluentIcons.HistoryRegular, FluentIcons.HistoryRegular));
        entries.Add(new("settings", "设置", FluentIcons.SettingsRegular, FluentIcons.SettingsFilled, IsAction: true));

        var accentBrush = ResolveBrush("AccentFillColorDefaultBrush", "#FF0067C0");
        var secondaryText = ResolveBrush("TextFillColorSecondaryBrush", "#FF5C5C5C");
        var selectedBg = ResolveBrush("SubtleFillColorSecondaryBrush", "#12000000");

        foreach (var entry in entries)
        {
            var isSelected = !entry.IsAction && string.Equals(_activePageId, entry.Id, StringComparison.OrdinalIgnoreCase);
            var fg = isSelected ? accentBrush : secondaryText;

            var indicator = new Border
            {
                Width = 3,
                Height = 20,
                CornerRadius = new CornerRadius(1.5),
                Background = accentBrush,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = isSelected ? 1 : 0
            };

            var stack = new StackPanel
            {
                Spacing = 3,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = isSelected ? entry.FilledGlyph : entry.RegularGlyph,
                        FontFamily = SuiteUiResources.FluentIconsFontFamily,
                        FontSize = 20,
                        Foreground = fg,
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    new TextBlock
                    {
                        Text = entry.Label,
                        FontSize = 10.5,
                        FontWeight = isSelected ? FontWeight.SemiBold : FontWeight.Normal,
                        Foreground = fg,
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                }
            };

            var grid = new Grid();
            grid.Children.Add(indicator);
            grid.Children.Add(stack);

            var captured = entry;
            var btn = new Button
            {
                Width = 64,
                MinHeight = 56,
                Padding = new Thickness(0, 6),
                CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                Background = isSelected ? selectedBg : Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = grid
            };
            btn.Click += (_, _) =>
            {
                if (captured.IsAction)
                {
                    DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", "点击侧栏「设置」入口。");
                    App.CurrentApp.ShowFRandomSettingsWindow("basic");
                }
                else
                {
                    SelectPage(captured.Id);
                }
            };

            LeftRailHost.Children.Add(btn);
        }
    }

    private void RenderActivePage()
    {
        PageHostGrid.Children.Clear();
        _stageSlots.Clear();
        _stageHostContainer = null;
        _activeStartButton = null;
        _activeCountSummaryText = null;

        switch (_activePageId)
        {
            case "lottery":
                PageHostGrid.Children.Add(BuildLotteryPage());
                break;
            case "history":
                PageHostGrid.Children.Add(BuildHistoryPage());
                break;
            default:
                PageHostGrid.Children.Add(BuildRollCallPage());
                break;
        }
    }

    private void RequestStopManualRoll()
    {
        if (_isRolling && _isManualStopRoll)
        {
            _manualStopSignal?.TrySetResult(true);
        }
    }

    private void BeginStageRoll(
        string pageId,
        IReadOnlyList<string> candidatePool,
        int targetCount,
        DrawExecutionOutcome outcome,
        IReadOnlyList<string>? externalPoolNames,
        int remainingAfterDraw,
        int totalPoolCount)
    {
        CancelRollingIfActive();

        if (outcome is not { Succeeded: true, Entry: not null })
        {
            return;
        }

        var entry = outcome.Entry;
        var s = CurrentSettings;
        var useFullscreenStage = s.FRandomFullscreenOnMainWindow &&
            s.FRandomResultDisplayMode is FRandomResultDisplayMode.FullscreenGrid or FRandomResultDisplayMode.FullscreenText;

        // 显式开启主窗体全屏大幕时，直接由全屏大幕独自承接完整悬念与揭晓，主窗体静默同步结果不重复播放两遍。
        if (useFullscreenStage)
        {
            CommitDrawResultToState(pageId, outcome);
            RenderActivePage();
            App.CurrentApp.PresentFRandomResult(
                entry,
                outcome.AnnouncementText ?? string.Empty,
                externalPoolNames,
                remainingAfterDraw,
                totalPoolCount,
                forcePreview: false);
            return;
        }

        // 模式 2：无动画直接揭晓
        if (s.FRandomAnimationMode == 2)
        {
            CommitDrawResultToState(pageId, outcome);
            RenderActivePage();
            return;
        }

        var cts = new CancellationTokenSource();
        _rollSessionCts = cts;
        _isRolling = true;
        _isManualStopRoll = s.FRandomAnimationMode == 1;
        _rollingTargetPage = pageId;
        _manualStopSignal = _isManualStopRoll ? new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously) : null;

        if (_activeStartButton is not null)
        {
            _activeStartButton.Content = _isManualStopRoll ? "停止" : "抽取中…";
            _activeStartButton.IsEnabled = _isManualStopRoll;
        }

        var safePool = candidatePool.Count > 0 ? candidatePool : entry.Items.Select(FormatStageItemTitle).ToArray();
        var slotCount = Math.Max(1, entry.Items.Count);
        var slotWidth = ComputeStableSlotWidth(safePool, entry.Items, slotCount, s);

        if (_stageHostContainer is not null)
        {
            _stageHostContainer.Child = BuildStableRollingStage(safePool, slotCount, slotWidth, s);
        }

        _ = RunStageRollSessionAsync(pageId, safePool, outcome, slotWidth, cts.Token);
    }

    private async Task RunStageRollSessionAsync(
        string pageId,
        IReadOnlyList<string> pool,
        DrawExecutionOutcome outcome,
        double slotWidth,
        CancellationToken ct)
    {
        var entry = outcome.Entry!;
        var s = CurrentSettings;
        var style = s.FRandomAnimationStyle;
        var slotCount = _stageSlots.Count;
        var effectiveFontSize = ComputeEffectiveStageFontSize(Math.Clamp(s.FRandomResultFontSize, 24, 96), slotCount);
        var accentBrush = ResolveBrush("AccentFillColorDefaultBrush", "#FF0067C0");
        var defaultBorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#28888888");
        var baseCardBg = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF");

        try
        {
            ShuffleUnlockedSlotLabels(pool);

            if (_isManualStopRoll && _manualStopSignal is not null)
            {
                // 手动启停模式：稳定等宽持续轮换，直到教师点击「停止」
                while (!_manualStopSignal.Task.IsCompleted && !ct.IsCancellationRequested)
                {
                    await Task.Delay(72, ct);
                    if (_manualStopSignal.Task.IsCompleted || ct.IsCancellationRequested) break;
                    ShuffleUnlockedSlotLabels(pool);
                }
            }
            else if (style == 0)
            {
                // 风格 0（默认推荐）：全员平稳共滚制造悬念 + 多人逐个减速定格揭晓
                const int preRollFrames = 8;
                for (var f = 0; f < preRollFrames; f++)
                {
                    var delay = 52 + (int)Math.Round(24.0 * f / preRollFrames);
                    await Task.Delay(delay, ct);
                    ShuffleUnlockedSlotLabels(pool);
                }

                var lockGapMs = slotCount <= 1 ? 0 : Math.Clamp(1020 / slotCount, 130, 220);
                for (var idx = 0; idx < slotCount; idx++)
                {
                    ct.ThrowIfCancellationRequested();
                    LockSlotWithResult(_stageSlots[idx], entry.Items[idx], effectiveFontSize, slotWidth, s, accentBrush, style: 0);

                    if (idx < slotCount - 1 && lockGapMs > 0)
                    {
                        var remainingMs = lockGapMs;
                        while (remainingMs > 0)
                        {
                            var step = Math.Min(58, remainingMs);
                            await Task.Delay(step, ct);
                            remainingMs -= step;
                            ShuffleUnlockedSlotLabels(pool);
                        }
                    }
                }

                await Task.Delay(260, ct);
                SettleLockedSlotBorders(s.FRandomResultCardStyle ? defaultBorderBrush : Brushes.Transparent, baseCardBg, s.FRandomResultCardStyle);
                CompleteStageRollCommit(pageId, outcome);
                return;
            }
            else
            {
                // 风格 1/2/3：统一减速轮换后，按所选动效风格错峰揭晓
                const int totalFrames = 12;
                for (var f = 0; f < totalFrames; f++)
                {
                    var progress = (double)f / totalFrames;
                    var delay = 50 + (int)Math.Round(95.0 * progress * progress);
                    await Task.Delay(delay, ct);
                    ShuffleUnlockedSlotLabels(pool);
                }
            }

            // 手动停止后的收尾定格，或风格 1/2/3 的整体错峰揭晓
            var staggerMs = _isManualStopRoll
                ? (slotCount <= 1 ? 0 : Math.Clamp(420 / slotCount, 45, 85))
                : (style == 3 ? 0 : Math.Min(45, slotCount > 1 ? 220 / slotCount : 0));

            for (var idx = 0; idx < slotCount; idx++)
            {
                ct.ThrowIfCancellationRequested();
                LockSlotWithResult(_stageSlots[idx], entry.Items[idx], effectiveFontSize, slotWidth, s, accentBrush, style);
                if (idx < slotCount - 1 && staggerMs > 0)
                {
                    await Task.Delay(staggerMs, ct);
                    if (_isManualStopRoll)
                    {
                        ShuffleUnlockedSlotLabels(pool);
                    }
                }
            }

            if (style != 3)
            {
                await Task.Delay(260, ct);
                SettleLockedSlotBorders(s.FRandomResultCardStyle ? defaultBorderBrush : Brushes.Transparent, baseCardBg, s.FRandomResultCardStyle);
            }

            CompleteStageRollCommit(pageId, outcome);
        }
        catch (OperationCanceledException)
        {
            // 用户重置、切页或关闭窗口主动取消：静默中止，不补弹任何结果窗口。
        }
        finally
        {
            if (_rollSessionCts is { Token: var currentToken } && currentToken == ct)
            {
                _isRolling = false;
                _isManualStopRoll = false;
                _manualStopSignal = null;
                _rollSessionCts.Dispose();
                _rollSessionCts = null;
            }
        }
    }

    private void ShuffleUnlockedSlotLabels(IReadOnlyList<string> pool)
    {
        if (_stageSlots.Count == 0 || pool.Count == 0) return;

        var unlocked = _stageSlots.Where(slot => !slot.IsLocked).ToList();
        if (unlocked.Count == 0) return;

        var indices = Enumerable.Range(0, pool.Count).OrderBy(_ => Random.Shared.Next()).ToArray();
        var cursor = 0;
        foreach (var slot in unlocked)
        {
            var picked = pool[indices[cursor % indices.Length]];
            if (pool.Count > 1 && string.Equals(picked, slot.RollingText.Text, StringComparison.Ordinal))
            {
                cursor++;
                picked = pool[indices[cursor % indices.Length]];
            }

            slot.RollingText.Text = picked;
            cursor++;
        }
    }

    private void LockSlotWithResult(
        StageSlotVisual slot,
        DrawPickedItem item,
        double fontSize,
        double slotWidth,
        InkGlideSettings s,
        IBrush accentBrush,
        int style)
    {
        slot.IsLocked = true;
        slot.Frame.Child = BuildStageItemContent(item, fontSize, s);
        slot.Frame.MinWidth = slotWidth;
        slot.Frame.Opacity = 1.0;

        if (s.FRandomResultCardStyle)
        {
            slot.Frame.BorderBrush = accentBrush;
            slot.Frame.BorderThickness = new Thickness(1.5);
        }

        if (style == 3)
        {
            slot.Translate.X = 0;
            slot.Translate.Y = 0;
            slot.Scale.ScaleX = 1;
            slot.Scale.ScaleY = 1;
            slot.Rotate.Angle = 0;
            return;
        }

        if (style == 2)
        {
            _ = PlayHorizontalShakeAsync(slot);
            return;
        }

        // 风格 0 / 1：清脆平滑的上浮淡入回弹
        _ = PlayFadeFloatRevealAsync(slot, emphasizeScale: style == 0);
    }

    private static async Task PlayFadeFloatRevealAsync(StageSlotVisual slot, bool emphasizeScale)
    {
        const int steps = 14;
        const int frameMs = 16;
        var startY = emphasizeScale ? 20.0 : 28.0;
        var startScale = emphasizeScale ? 0.92 : 0.96;

        for (var i = 0; i <= steps; i++)
        {
            var t = (double)i / steps;
            var eased = 1.0 - Math.Pow(1.0 - t, 3);
            slot.Frame.Opacity = 0.25 + 0.75 * eased;
            slot.Translate.Y = (1.0 - eased) * startY;
            var scaleVal = startScale + (1.0 - startScale) * eased;
            slot.Scale.ScaleX = scaleVal;
            slot.Scale.ScaleY = scaleVal;
            if (i < steps)
            {
                await Task.Delay(frameMs);
            }
        }

        slot.Frame.Opacity = 1.0;
        slot.Translate.Y = 0;
        slot.Scale.ScaleX = 1.0;
        slot.Scale.ScaleY = 1.0;
    }

    private static async Task PlayHorizontalShakeAsync(StageSlotVisual slot)
    {
        const int steps = 16;
        const int frameMs = 16;

        for (var i = 0; i <= steps; i++)
        {
            var t = (double)i / steps;
            var eased = 1.0 - Math.Pow(1.0 - t, 3);
            var wave = Math.Sin(t * Math.PI * 5.0 - Math.PI / 2.0) * (1.0 - eased);
            slot.Frame.Opacity = 0.35 + 0.65 * eased;
            slot.Translate.X = wave * 24.0;
            slot.Rotate.Angle = wave * 2.2;
            var scaleVal = 0.97 + 0.03 * eased;
            slot.Scale.ScaleX = scaleVal;
            slot.Scale.ScaleY = scaleVal;
            if (i < steps)
            {
                await Task.Delay(frameMs);
            }
        }

        slot.Frame.Opacity = 1.0;
        slot.Translate.X = 0;
        slot.Rotate.Angle = 0;
        slot.Scale.ScaleX = 1.0;
        slot.Scale.ScaleY = 1.0;
    }

    private void SettleLockedSlotBorders(IBrush normalBorder, IBrush cardBg, bool isCardStyle)
    {
        foreach (var slot in _stageSlots)
        {
            if (isCardStyle)
            {
                slot.Frame.BorderBrush = normalBorder;
                slot.Frame.BorderThickness = new Thickness(1);
                slot.Frame.Background = cardBg;
            }
        }
    }

    private void CommitDrawResultToState(string pageId, DrawExecutionOutcome outcome)
    {
        if (outcome is not { Succeeded: true, Entry: not null }) return;

        var pickedNames = string.Join("、", outcome.Entry.Items.Select(i => i.DisplayName));
        DebugConsoleService.WriteLog(
            LogLevel.Information,
            "FRandom",
            $"抽选揭晓 [{outcome.Entry.Mode}]：{pickedNames}（来源={outcome.Entry.SourceName}, 算法={outcome.Entry.AlgorithmLabel}）");

        if (pageId == "lottery")
        {
            _lastLotteryItems = outcome.Entry.Items;
        }
        else
        {
            _lastRollCallItems = outcome.Entry.Items;
        }

        if (!string.IsNullOrWhiteSpace(outcome.StatusMessage) && outcome.StatusMessage.Contains("自动开启新一轮"))
        {
            ShowTransientNotice(outcome.StatusMessage, FAInfoBarSeverity.Success);
        }
    }

    private void CompleteStageRollCommit(string pageId, DrawExecutionOutcome outcome)
    {
        CommitDrawResultToState(pageId, outcome);

        if (_activeStartButton is not null)
        {
            _activeStartButton.Content = "开始";
            _activeStartButton.IsEnabled = true;
        }

        RefreshInlineCountSummary(pageId);
    }

    private void CancelRollingIfActive()
    {
        if (_rollSessionCts is not null)
        {
            try
            {
                _rollSessionCts.Cancel();
            }
            catch
            {
                // 取消令牌已完成时安全忽略。
            }
            _rollSessionCts.Dispose();
            _rollSessionCts = null;
        }

        _manualStopSignal?.TrySetCanceled();
        _manualStopSignal = null;
        _isRolling = false;
        _isManualStopRoll = false;
    }

    private void ShowTransientNotice(string message, FAInfoBarSeverity severity)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        TransientInfoBar.Message = message;
        TransientInfoBar.Severity = severity;
        TransientInfoBar.IsVisible = true;
        TransientInfoBar.IsOpen = true;
        _infoBarHideTimer.Stop();
        _infoBarHideTimer.Start();
    }

    private void OpenRemainingDrawer(string title, string subtitle, IReadOnlyList<Control> cards)
    {
        DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", $"打开剩余抽屉：{title}（{subtitle}）");
        DrawerTitleText.Text = title;
        DrawerSubtitleText.Text = subtitle;
        DrawerItemsWrap.Children.Clear();

        if (cards.Count == 0)
        {
            DrawerItemsWrap.Children.Add(new TextBlock
            {
                Text = "当前筛选条件下已全部抽完。",
                FontSize = 13,
                Opacity = 0.68,
                Margin = new Thickness(8, 24)
            });
        }
        else
        {
            foreach (var card in cards)
            {
                DrawerItemsWrap.Children.Add(card);
            }
        }

        DrawerOverlayGrid.IsVisible = true;
    }

    private void OnDrawerScrimPressed(object? sender, PointerPressedEventArgs e) =>
        DrawerOverlayGrid.IsVisible = false;

    private void OnDrawerCloseClick(object? sender, RoutedEventArgs e) =>
        DrawerOverlayGrid.IsVisible = false;

    private static TextBlock CreateIconText(string glyph, double fontSize) => new()
    {
        Text = glyph,
        FontFamily = SuiteUiResources.FluentIconsFontFamily,
        FontSize = fontSize,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private IBrush ResolveBrush(string resourceKey, string fallbackHex)
    {
        if (Application.Current is { } app &&
            app.TryFindResource(resourceKey, ActualThemeVariant, out var value) &&
            value is IBrush brush)
        {
            return brush;
        }
        return new SolidColorBrush(Color.Parse(fallbackHex));
    }
}
