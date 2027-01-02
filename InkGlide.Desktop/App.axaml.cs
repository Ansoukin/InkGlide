using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.Styling;
using InkGlide.Core.Cli;
using InkGlide.Core.Localization;
using InkGlide.Core.Models;
using InkGlide.Core.Paths;
using InkGlide.Core.Services;
using InkGlide.Core.Suite;
using InkGlide.Desktop.Controls;
using InkGlide.Desktop.Services;
using InkGlide.Desktop.Views;
using InkGlide.FRandom.Models;
using InkGlide.FRandom.Services;
using InkGlide.Ink.Engine;
using InkGlide.Ink.Export;
using InkGlide.Ink.Models;
using InkGlide.Ink.Performance;
using InkGlide.Ink.Serialization;
using InkGlide.Platforms.Windows;
using InkGlide.Ppt;
using InkGlide.Ppt.Models;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop;

public sealed partial class App : Application
{
    public static App CurrentApp => (App)Current!;

    public InkGlidePathResolver Paths { get; private set; } = null!;
    public InkGlideSettingsService SettingsService { get; private set; } = null!;
    public InkGlideLocalizationService LocalizationService { get; private set; } = null!;
    public InkGlideDiagnosticsService DiagnosticsService { get; private set; } = null!;
    public InkGlideFabricBusService FabricBus { get; private set; } = null!;
    public ZeroFlashZOrderManager ZOrderManager { get; private set; } = null!;
    public InkGlideWindowCoordinator WindowCoordinator { get; private set; } = null!;
    public InkGlideNotificationService Notifications { get; private set; } = null!;
    public PerformanceTelemetryService PerformanceTelemetry { get; private set; } = null!;
    public FRandomStoreService FRandomStore { get; private set; } = null!;
    public FRandomSecurityService FRandomSecurity { get; private set; } = null!;
    public FRandomSpeechService FRandomSpeech { get; private set; } = null!;
    public FRandomAudioService FRandomAudio { get; private set; } = null!;
    public FRandomCoordinatorService FRandomCoordinator { get; private set; } = null!;
    public ClassroomTimerService TimerService { get; private set; } = null!;
    public ClassroomUsageStatisticsService UsageStats { get; private set; } = null!;
    public PptLinkCoordinator PptCoordinator { get; private set; } = null!;
    public PptPlaybackHistoryStore PptPlaybackHistory { get; private set; } = null!;
    public DrawpadBlockerService DrawpadBlocker { get; private set; } = null!;
    public GlobalHotkeyService GlobalHotkeys { get; private set; } = null!;
    public ILoggerFactory LoggerFactory { get; private set; } = null!;

    public InkDocumentSession DesktopAnnotationSession => EnsureAnnotationWindow().Session;

    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private AnnotationCanvasWindow? _annotationWindow;
    private FloatingToolbarWindow? _toolbarWindow;
    private WhiteboardWindow? _whiteboardWindow;
    private PptControlsOverlayWindow? _pptControlsWindow;
    private PptResumeDialogWindow? _pptResumeDialog;
    private string? _promptedResumeDeckKey;
    private string? _pendingResumeDeckKey;
    private int _pendingResumeTargetPage;
    private SettingsWindow? _settingsWindow;
    private FirstRunOobeWindow? _oobeWindow;
    private FRandomMainWindow? _frandomMainWindow;
    private FRandomSettingsWindow? _frandomSettingsWindow;
    private FRandomResultOverlayWindow? _frandomResultOverlay;
    private FRandomMiniFloatWindow? _frandomMiniFloat;
    private TimerMainWindow? _timerMainWindow;
    private TimerMiniWindow? _timerMiniWindow;
    private Timer? _usageSamplingTimer;
    private DateTimeOffset _lastClassroomInteractionUtc = DateTimeOffset.MinValue;
    private int _knownFRandomHistoryCount;
    private bool _lastTimerRunningState;
    private bool _wasInHostClass;
    private string? _lastInClassSubjectName;
    private string? _lastInClassLessonKey;
    private DateTimeOffset _overtimeWindowStartUtc = DateTimeOffset.MinValue;
    private bool _overtimeSessionCountedForLastClass;
    private DevBuildWatermarkWindow? _devWatermarkWindow;
    private CrashWindow? _activeCrashWindow;
    private UiHangWatchdogService? _hangWatchdog;
    private Win32TrayIconHost? _trayIcon;
    private FluentTrayMenuSession? _trayMenuSession;
    private bool _preserveRecoveryOnExit;
    private bool _isStartupCompleted;
    private ILogger<App>? _appLogger;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Resources["InkGlideFluentIconsFont"] = SuiteUiResources.FluentIconsFontFamily;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime crashDesktop &&
            Program.InitialLaunchOptions.Target == InkGlideLaunchTarget.CrashReport)
        {
            crashDesktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var reportText = "未能读取无响应诊断报告。";
            var reportPath = Program.InitialLaunchOptions.CrashReportPath;
            if (!string.IsNullOrWhiteSpace(reportPath) && File.Exists(reportPath))
            {
                try
                {
                    const int maxReportBytes = 512 * 1024;
                    using var fs = new FileStream(reportPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    var toRead = (int)Math.Min(fs.Length, maxReportBytes);
                    var buffer = new byte[toRead];
                    var offset = 0;
                    while (offset < toRead)
                    {
                        var read = fs.Read(buffer, offset, toRead - offset);
                        if (read <= 0) break;
                        offset += read;
                    }
                    var decoded = Encoding.UTF8.GetString(buffer, 0, offset);
                    if (fs.Length > maxReportBytes)
                    {
                        decoded += Environment.NewLine + "...（诊断报告超出 512 KB，已截断尾部内容）";
                    }
                    reportText = InkGlideDiagnosticsService.SanitizeText(decoded);
                }
                catch
                {
                    // 读取失败时保留兜底文本。
                }
            }

            crashDesktop.MainWindow = new CrashWindow(
                reportText,
                allowIgnore: true,
                isCritical: false,
                hungProcessId: Program.InitialLaunchOptions.HungProcessId);
            base.OnFrameworkInitializationCompleted();
            return;
        }

        Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.Exit += OnDesktopExit;

            InitializeRuntimeServices();
            InitializeTrayIcon();

            if (Program.SingleInstanceService is not null)
            {
                Program.SingleInstanceService.SecondaryLaunchReceived += options =>
                    Dispatcher.UIThread.Post(() => HandleLaunchOptions(options, isInitialStartup: false));
            }

            HandleLaunchOptions(Program.InitialLaunchOptions, isInitialStartup: true);
            EnsureDevBuildWatermark();
            _isStartupCompleted = true;
            _hangWatchdog = new UiHangWatchdogService();
            _hangWatchdog.Start();
            _appLogger?.LogInformation("InkGlide {Version} 初始化完成，已就绪。", InkGlideBuildInfo.DisplayVersion);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnDispatcherUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        var logPath = Program.TryWriteFatalCrashLog(e.Exception, "Dispatcher.UIThread.UnhandledException");
        _appLogger?.LogCritical(e.Exception, "UI 线程捕获未处理异常。");
        ProcessUnhandledException(e.Exception, "UI 线程未处理异常", isCritical: false, existingLogPath: logPath);
    }

    public void ProcessUnhandledException(
        Exception exception,
        string sourceLabel,
        bool isCritical = false,
        string? existingLogPath = null)
    {
        var logPath = existingLogPath ?? Program.TryWriteFatalCrashLog(exception, sourceLabel);
        DebugConsoleService.WriteLog(LogLevel.Critical, sourceLabel, exception.Message, exception);

        void ShowCrashDialog()
        {
            if (_activeCrashWindow is { IsVisible: true })
            {
                _activeCrashWindow.Activate();
                return;
            }

            try
            {
                var report = CrashWindow.BuildDiagnosticReport(exception, sourceLabel, logPath);
                var win = new CrashWindow(report, allowIgnore: _isStartupCompleted && !isCritical, isCritical: isCritical);
                _activeCrashWindow = win;
                win.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_activeCrashWindow, win))
                    {
                        _activeCrashWindow = null;
                    }
                };
                win.Show();
                win.Activate();
            }
            catch
            {
                Win32DebugConsoleHelper.ShowNativeFatalMessageBox(
                    $"InkGlide {InkGlideBuildInfo.DisplayVersion} 发生错误",
                    $"异常来源：{sourceLabel}\n错误信息：{exception.Message}\n\n日志文件：{logPath ?? "(写入失败)"}");
            }
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            ShowCrashDialog();
        }
        else
        {
            try
            {
                Dispatcher.UIThread.Post(ShowCrashDialog);
            }
            catch
            {
                Win32DebugConsoleHelper.ShowNativeFatalMessageBox(
                    $"InkGlide {InkGlideBuildInfo.DisplayVersion} 发生严重错误",
                    $"异常来源：{sourceLabel}\n错误信息：{exception.Message}\n\n日志文件：{logPath ?? "(写入失败)"}");
            }
        }
    }

    private void InitializeRuntimeServices()
    {
        var launch = Program.InitialLaunchOptions;
        Paths = new InkGlidePathResolver(
            customDataDir: launch.DataDirectoryOverride,
            forcePortable: launch.Portable);
        Paths.EnsureDirectories();

        SettingsService = new InkGlideSettingsService(Paths);
        SettingsService.LoadAsync().GetAwaiter().GetResult();

        LoggerFactory = Microsoft.Extensions.Logging.LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Debug);
            builder.AddProvider(new InkGlideFileLoggerProvider(
                Paths.LogsDirectory,
                () => SettingsService.Current.LogsMinLevel));
            builder.AddProvider(new InkGlideConsoleLoggerProvider(
                () => SettingsService.Current.LogsMinLevel));
        });
        _appLogger = LoggerFactory.CreateLogger<App>();
        _appLogger.LogInformation("数据目录：{DataDir} | 日志目录：{LogsDir}", Paths.DataDirectory, Paths.LogsDirectory);

        DiagnosticsService = new InkGlideDiagnosticsService(Paths);
        DiagnosticsService.PruneExpiredLogs(SettingsService.Current.LogsRetentionDays);
        DiagnosticsService.InitializeSentry(SettingsService.Current.TelemetrySentryEnabled);
        InkExportService.PruneExpiredAutoSaves(SettingsService.Current.BoardsRootDir, SettingsService.Current.AutoSaveRetentionDays);

        LocalizationService = new InkGlideLocalizationService();
        LocalizationService.ApplyLanguage(SettingsService.Current.LanguageCode);

        PerformanceTelemetry = new PerformanceTelemetryService();
        var hz = Win32WindowHelper.GetPrimaryDisplayRefreshRateHz();
        var backendDesc = SettingsService.Current.PerformanceRenderBackend switch
        {
            RenderBackendPreference.ForceGpu => "Direct3D / ANGLE 硬件加速（强制 GPU）",
            RenderBackendPreference.SoftwareCompat => "Skia 软件光栅（老核显兼容回退）",
            _ => "Direct3D / ANGLE 硬件加速（自动）"
        };
        PerformanceTelemetry.UpdateHardwareBaseline(hz, backendDesc);

        FabricBus = new InkGlideFabricBusService(
            Paths,
            SettingsService,
            LoggerFactory.CreateLogger<InkGlideFabricBusService>(),
            hasUIAccess: false);

        ZOrderManager = new ZeroFlashZOrderManager(
            FabricBus,
            LoggerFactory.CreateLogger<ZeroFlashZOrderManager>());

        Notifications = new InkGlideNotificationService(SettingsService, FabricBus);

        WindowCoordinator = new InkGlideWindowCoordinator(
            getAnnotationWindow: () => _annotationWindow,
            getToolbarWindow: () => _toolbarWindow,
            getWhiteboardWindow: () => _whiteboardWindow,
            getPptControlsWindow: () => _pptControlsWindow,
            getPptResumeDialog: () => _pptResumeDialog,
            getSettingsWindow: () => _settingsWindow,
            getFRandomMainWindow: () => _frandomMainWindow,
            getFRandomMiniFloat: () => _frandomMiniFloat,
            getFRandomResultOverlay: () => _frandomResultOverlay,
            getNotificationToastHwnd: () => Notifications.ActiveToastHwnd,
            getDevWatermarkWindow: () => _devWatermarkWindow,
            getFRandomSettingsWindow: () => _frandomSettingsWindow,
            getTimerMainWindow: () => _timerMainWindow,
            getTimerMiniWindow: () => _timerMiniWindow);

        FRandomStore = new FRandomStoreService(Paths, SettingsService);
        FRandomStore.LoadAllAsync().GetAwaiter().GetResult();
        FRandomSecurity = new FRandomSecurityService(Paths, SettingsService, FabricBus);
        FRandomSpeech = new FRandomSpeechService(SettingsService, FabricBus);
        FRandomAudio = new FRandomAudioService(Paths, SettingsService);
        FRandomCoordinator = new FRandomCoordinatorService(SettingsService, FabricBus, FRandomStore, FRandomSpeech, FRandomAudio);
        TimerService = new ClassroomTimerService();
        UsageStats = new ClassroomUsageStatisticsService(Paths, ResolveCurrentLessonContext);
        UsageStats.MergeHistoricalRollCalls(FRandomStore.History.Select(h => h.TimestampUtc));
        _knownFRandomHistoryCount = FRandomStore.History.Count;
        FRandomStore.DataChanged += () =>
        {
            var nextCount = FRandomStore.History.Count;
            if (nextCount > _knownFRandomHistoryCount)
            {
                UsageStats.RecordRollCall(nextCount - _knownFRandomHistoryCount);
                MarkClassroomInteraction();
            }
            _knownFRandomHistoryCount = nextCount;
        };
        TimerService.StateChanged += () =>
        {
            var running = TimerService.IsRunning;
            if (running && !_lastTimerRunningState)
            {
                UsageStats.RecordTimerStarted();
                MarkClassroomInteraction();
            }
            _lastTimerRunningState = running;
        };
        _usageSamplingTimer = new Timer(_ => SampleClassroomUsageTick(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));

        // 三级零插件 PPT/WPS 协调器：联机时优先通过 Fabric Bus 复用宿主前台窗口探测，离线自动退回本地 Win32
        PptPlaybackHistory = new PptPlaybackHistoryStore(Paths.DataDirectory);
        PptCoordinator = new PptLinkCoordinator(
            () => SettingsService.Current,
            TryQueryHostForegroundEvidence);
        PptCoordinator.PresentationOpened += OnPptPresentationOpened;
        PptCoordinator.PresentationClosed += OnPptPresentationClosed;
        PptCoordinator.SlideshowEntered += state =>
        {
            UsageStats.RecordPptSlideshowEntered();
            MarkClassroomInteraction();
            OnPptSlideshowEntered(state);
        };
        PptCoordinator.SlideshowExited += OnPptSlideshowExited;
        PptCoordinator.SlideChanged += state =>
        {
            UsageStats.RecordPptSlideFlipped();
            MarkClassroomInteraction();
            OnPptSlideChanged(state);
        };
        PptCoordinator.StateUpdated += OnPptStateUpdated;

        DrawpadBlocker = new DrawpadBlockerService(LoggerFactory.CreateLogger<DrawpadBlockerService>());
        DrawpadBlocker.Configure(
            SettingsService.Current.DrawpadBlockerEnabled,
            SettingsService.Current.DrawpadBlockerTargets);

        GlobalHotkeys = new GlobalHotkeyService();
        GlobalHotkeys.HotkeyTriggered += actionId => Dispatcher.UIThread.Post(() => HandleGlobalHotkey(actionId));

        FabricBus.HostSynchronized += OnHostSynchronized;
        FabricBus.HostAppearanceChanged += OnHostAppearanceChanged;
        FabricBus.LessonsStateChanged += OnHostLessonsChanged;
        FabricBus.ActionRequested += OnHostActionRequestedAsync;
        FabricBus.PrepareLifecycleRequested += OnHostLifecyclePrepareAsync;
        SettingsService.SettingsChanged += OnSettingsChanged;

        ApplyAppearanceFromSettings(SettingsService.Current);
        _ = Task.Run(() => FabricBus.InitializeAndStartAsync());
        if (launch.Target != InkGlideLaunchTarget.RollCallOnly)
        {
            PptCoordinator.Start();
        }
    }

    private PptForegroundWindowEvidence? TryQueryHostForegroundEvidence()
    {
        if (!FabricBus.IsConnected) return null;
        try
        {
            var snap = FabricBus.GetForegroundWindowAsync().WaitAsync(TimeSpan.FromMilliseconds(180)).GetAwaiter().GetResult();
            if (snap is null || snap.Hwnd == 0) return null;
            var procName = string.Empty;
            if (snap.ProcessId > 0)
            {
                try
                {
                    using var p = Process.GetProcessById(snap.ProcessId);
                    procName = p.ProcessName;
                }
                catch
                {
                    // 忽略无权访问的进程名查询。
                }
            }
            return new PptForegroundWindowEvidence(
                new nint(snap.Hwnd),
                procName,
                snap.ClassName ?? string.Empty,
                snap.Title ?? string.Empty,
                snap.IsMaximized || string.Equals(snap.ClassName, "screenClass", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    private void HandleLaunchOptions(InkGlideLaunchOptions options, bool isInitialStartup)
    {
        if (options.Target == InkGlideLaunchTarget.SuiteBootstrap)
        {
            EnsureAnnotationWindow();
            EnsureToolbarWindow(startFolded: true);
            return;
        }

        if (SettingsService.Current.FRandomStandaloneFloatWindow)
        {
            SyncStandaloneFRandomFloat(SettingsService.Current);
        }

        if (options.Target == InkGlideLaunchTarget.RollCallOnly)
        {
            ShowFRandomWindow("rollcall");
            return;
        }

        if (options.Target == InkGlideLaunchTarget.QuickPick)
        {
            _ = TriggerQuickPickAsync(options.QuickPickCount);
            return;
        }

        if (options.ForceOobe || (isInitialStartup && !SettingsService.Current.OobeCompleted))
        {
            ShowOobeWindow();
            return;
        }

        switch (options.Target)
        {
            case InkGlideLaunchTarget.OpenSettings:
                EnsureAnnotationWindow();
                EnsureToolbarWindow(startFolded: SettingsService.Current.StartupState != StartupVisualState.Expanded);
                ShowSettingsWindow(options.SettingsPageId);
                break;

            case InkGlideLaunchTarget.Whiteboard:
                EnsureAnnotationWindow();
                EnsureToolbarWindow(startFolded: true);
                OpenWhiteboard();
                break;

            case InkGlideLaunchTarget.Booth:
                EnsureAnnotationWindow();
                EnsureToolbarWindow(startFolded: true);
                OpenVideoBooth();
                break;

            case InkGlideLaunchTarget.OpenFile when !string.IsNullOrWhiteSpace(options.OpenFilePath):
                EnsureAnnotationWindow();
                EnsureToolbarWindow(startFolded: true);
                OpenWhiteboard(options.OpenFilePath);
                break;

            case InkGlideLaunchTarget.RestoreSession when !string.IsNullOrWhiteSpace(options.RestoreSessionPath):
                EnsureAnnotationWindow();
                EnsureToolbarWindow(startFolded: false);
                RestoreSessionFromFile(options.RestoreSessionPath);
                break;

            default:
                EnsureAnnotationWindow();
                EnsureToolbarWindow(startFolded: isInitialStartup && SettingsService.Current.StartupState == StartupVisualState.Folded);
                if (isInitialStartup)
                {
                    CheckCrashRecoveryBanner();
                }
                break;
        }
    }

    private AnnotationCanvasWindow EnsureAnnotationWindow()
    {
        if (_annotationWindow is null)
        {
            _annotationWindow = new AnnotationCanvasWindow();
            _annotationWindow.DrawingStarted += () => _toolbarWindow?.HandleAutoCollapseTrigger(isDrawing: true, isErasing: false);
            _annotationWindow.ErasingStarted += () =>
            {
                UsageStats.RecordEraserUsed();
                MarkClassroomInteraction();
                _toolbarWindow?.HandleAutoCollapseTrigger(isDrawing: false, isErasing: true);
            };
            _annotationWindow.ToolAutoSwitched += _ => _toolbarWindow?.RefreshActiveToolVisuals();
            _annotationWindow.Session.StrokeCommitted += isSnapped =>
            {
                UsageStats.RecordStroke(isWhiteboard: false, isSnappedShape: isSnapped);
                MarkClassroomInteraction();
            };
            _annotationWindow.ShowZeroFlash();
        }
        return _annotationWindow;
    }

    public void MarkClassroomInteraction() => _lastClassroomInteractionUtc = DateTimeOffset.UtcNow;

    private LessonContextInfo ResolveCurrentLessonContext()
    {
        var lessons = FabricBus?.LatestLessons;
        if (FabricBus is { IsConnected: true } && lessons is not null)
        {
            if (!string.IsNullOrWhiteSpace(lessons.CurrentSubjectName))
            {
                var subject = lessons.CurrentSubjectName.Trim();
                var endSlot = lessons.CurrentStateEndUtc?.ToLocalTime().ToString("HHmm") ?? "slot";
                return new LessonContextInfo($"host:{subject}:{endSlot}", subject, true);
            }

            if (lessons.CurrentState == 2)
            {
                return new LessonContextInfo("host:break", "课间自习", true);
            }
        }

        return new LessonContextInfo("local:free", "日常自由授课", false);
    }

    private void SampleClassroomUsageTick()
    {
        try
        {
            UsageStats.RecordAppUptimeTick(15);

            var recentInteraction = (DateTimeOffset.UtcNow - _lastClassroomInteractionUtc).TotalSeconds <= 20;
            var isClassroomSceneActive = recentInteraction ||
                                         IsWhiteboardRunning ||
                                         IsBoothRunning ||
                                         PptCoordinator.IsSlideshowActive ||
                                         TimerService.IsRunning;
            if (!isClassroomSceneActive)
            {
                return;
            }

            var snap = PerformanceTelemetry.GetSnapshot(SettingsService.Current.PerformanceCanvasFps);
            UsageStats.RecordActiveSample(15, snap.AverageRenderFps, snap.LoadPercent);

            // 下课后 15 分钟内仍持续板书/批注/放映时，判定为拖堂并归入刚刚下课的对应学科
            var currentLessonState = FabricBus?.LatestLessons?.CurrentState ?? 0;
            if (FabricBus is { IsConnected: true } &&
                currentLessonState != 1 &&
                !string.IsNullOrWhiteSpace(_lastInClassSubjectName) &&
                _overtimeWindowStartUtc != DateTimeOffset.MinValue)
            {
                var elapsedSinceBell = (DateTimeOffset.UtcNow - _overtimeWindowStartUtc).TotalMinutes;
                if (elapsedSinceBell is >= 0 and <= 15.0)
                {
                    var isNewEvent = !_overtimeSessionCountedForLastClass;
                    _overtimeSessionCountedForLastClass = true;
                    UsageStats.RecordOvertimeSample(15, _lastInClassSubjectName, _lastInClassLessonKey ?? string.Empty, isNewEvent);
                }
                else if (elapsedSinceBell > 15.0)
                {
                    _overtimeWindowStartUtc = DateTimeOffset.MinValue;
                }
            }
        }
        catch
        {
            // 忽略退出竞态下的统计采样异常。
        }
    }

    public void SwitchDesktopTool(CanvasWorkTool tool)
    {
        var canvas = EnsureAnnotationWindow();
        canvas.SetTool(tool);
        EnsureToolbarAboveAnnotationCanvas();
        _toolbarWindow?.RefreshActiveToolVisuals();
        _ = FabricBus.ReportRuntimeStatesAsync(mode: tool == CanvasWorkTool.Select ? "Mouse" : "Annotating");
    }

    // 透明批注层在 WM_NCHITTEST 中始终对悬浮栏、二级面板、PPT 控件与通知卡片放行，防止任何 Z-Order 竞态下在控件上落笔。
    public bool ShouldAnnotationCanvasPassThroughAtScreenPx(int xPx, int yPx)
    {
        if (_toolbarWindow is { IsVisible: true } && _toolbarWindow.IsScreenPointInsideInteractiveArea(xPx, yPx))
        {
            return true;
        }

        if (_pptControlsWindow is { IsVisible: true } && _pptControlsWindow.HitTestVisibleControlsPx(xPx, yPx))
        {
            return true;
        }

        if (IsPointInsideWindowHwnd(_toolbarWindow?.ActiveFlyoutHwnd ?? nint.Zero, xPx, yPx) ||
            IsPointInsideWindowHwnd(Notifications?.ActiveToastHwnd ?? nint.Zero, xPx, yPx) ||
            IsPointInsideVisibleWindow(_pptResumeDialog, xPx, yPx) ||
            IsPointInsideVisibleWindow(_frandomMiniFloat, xPx, yPx) ||
            IsPointInsideVisibleWindow(_frandomResultOverlay, xPx, yPx) ||
            IsPointInsideVisibleWindow(_frandomMainWindow, xPx, yPx) ||
            IsPointInsideVisibleWindow(_frandomSettingsWindow, xPx, yPx) ||
            IsPointInsideVisibleWindow(_settingsWindow, xPx, yPx))
        {
            return true;
        }

        return false;
    }

    private static bool IsPointInsideVisibleWindow(Window? window, int xPx, int yPx)
    {
        if (window is not { IsVisible: true }) return false;
        var hwnd = window.TryGetPlatformHandle()?.Handle ?? nint.Zero;
        return IsPointInsideWindowHwnd(hwnd, xPx, yPx);
    }

    private static bool IsPointInsideWindowHwnd(nint hwnd, int xPx, int yPx)
    {
        if (hwnd == nint.Zero || !Win32WindowHelper.IsWindowVisible(hwnd)) return false;
        if (!Win32WindowHelper.GetWindowRect(hwnd, out var r)) return false;
        return xPx >= r.Left && xPx <= r.Right && yPx >= r.Top && yPx <= r.Bottom;
    }

    public void EnsureToolbarAboveAnnotationCanvas()
    {
        WindowCoordinator?.RestackAll();
    }

    public bool IsScreenFrozen => _annotationWindow?.IsScreenFrozen ?? false;
    public bool IsToolbarExpandedOnDesktop =>
        _toolbarWindow is { IsVisible: true } tb && (tb.IsEffectiveRadialMode || !tb.IsClassicFolded);
    public bool IsWhiteboardRunning => _whiteboardWindow is { IsVisible: true, IsBoothMode: false };
    public bool IsBoothRunning => _whiteboardWindow is { IsVisible: true, IsBoothMode: true };
    public bool IsFRandomRunning => _frandomMainWindow is { IsVisible: true };
    public bool IsTimerRunning => _timerMainWindow is { IsVisible: true } || _timerMiniWindow is { IsVisible: true } || TimerService.IsRunning;

    public void SetToolbarDesktopExpanded(bool expanded)
    {
        if (expanded)
        {
            EnsureToolbarWindow(startFolded: false);
            return;
        }

        if (_toolbarWindow is { IsVisible: true })
        {
            if (_toolbarWindow.IsEffectiveRadialMode)
            {
                _toolbarWindow.Hide();
            }
            else
            {
                _toolbarWindow.SetFolded(true);
            }
        }
    }

    public void UndoDesktopAnnotation()
    {
        var canvas = EnsureAnnotationWindow();
        canvas.Session.Undo(SettingsService.Current.TwoStageUndoForSnapped);
        canvas.RequestImmediateRepaint();
    }

    public void RedoDesktopAnnotation()
    {
        var canvas = EnsureAnnotationWindow();
        canvas.Session.Redo();
        canvas.RequestImmediateRepaint();
    }

    public void ClearDesktopAnnotation()
    {
        var canvas = EnsureAnnotationWindow();
        canvas.Session.ClearCurrentPage(SettingsService.Current.ClearKeepsInsertedImages);
        canvas.RequestImmediateRepaint();
        UsageStats.RecordScreenCleared();
        MarkClassroomInteraction();
    }

    public void SaveDesktopAnnotationUInk()
    {
        var canvas = EnsureAnnotationWindow();
        var dir = SettingsService.Current.BoardsRootDir;
        if (string.IsNullOrWhiteSpace(dir)) dir = Paths.DefaultBoardsDirectory;
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"Annotation_{DateTime.Now:yyyyMMdd_HHmmss}.uink");
        canvas.Session.SaveToUInk(path);
        canvas.ShowStatusBanner($"已保存批注板书：{Path.GetFileName(path)}");
    }

    public void ExportDesktopAnnotationPng()
    {
        var canvas = EnsureAnnotationWindow();
        var dir = SettingsService.Current.BoardsRootDir;
        if (string.IsNullOrWhiteSpace(dir)) dir = Paths.DefaultBoardsDirectory;
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"Annotation_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        InkExportService.ExportCurrentPagePng(path, canvas.Session, SettingsService.Current, drawOpaqueBackground: false);
        canvas.ShowStatusBanner($"已导出透明批注图：{Path.GetFileName(path)}");
    }

    public void OpenWhiteboard(string? uinkFilePath = null)
    {
        EnsureWhiteboardWindow();
        WindowCoordinator.EnterFullscreenBoardScene();

        if (!string.IsNullOrWhiteSpace(uinkFilePath) && File.Exists(uinkFilePath))
        {
            _whiteboardWindow!.OpenUInkFile(uinkFilePath);
        }

        _whiteboardWindow!.ShowZeroFlash(startInBoothMode: false);
    }

    public void SendDesktopSelectionToWhiteboard()
    {
        var canvas = EnsureAnnotationWindow();
        var page = canvas.Session.CurrentPage;
        var strokes = page.Strokes.Where(s => s.IsSelected).ToList();
        var shapes = page.Shapes.Where(s => s.IsSelected).ToList();
        var images = page.Images.Where(i => i.IsSelected).ToList();
        if (strokes.Count == 0 && shapes.Count == 0 && images.Count == 0) return;

        OpenWhiteboard();
        _whiteboardWindow?.ImportElementsToNewPage(strokes, shapes, images);
    }

    public void OpenVideoBooth()
    {
        EnsureWhiteboardWindow();
        WindowCoordinator.EnterFullscreenBoardScene();
        UsageStats.RecordBoothOpened();
        MarkClassroomInteraction();
        _whiteboardWindow!.ShowZeroFlash(startInBoothMode: true);
    }

    public void ToggleVideoBooth()
    {
        if (_whiteboardWindow is { IsVisible: true, IsBoothMode: true })
        {
            _whiteboardWindow.ExitToDesktop();
        }
        else
        {
            OpenVideoBooth();
        }
    }

    private void EnsureWhiteboardWindow()
    {
        if (_whiteboardWindow is null)
        {
            _whiteboardWindow = new WhiteboardWindow();
            _whiteboardWindow.Session.StrokeCommitted += isSnapped =>
            {
                UsageStats.RecordStroke(isWhiteboard: true, isSnappedShape: isSnapped);
                MarkClassroomInteraction();
            };
            _whiteboardWindow.ExitedToDesktop += () =>
            {
                WindowCoordinator.ExitFullscreenBoardScene();
                if (_toolbarWindow is null)
                {
                    EnsureToolbarWindow(startFolded: false);
                }
            };
        }
    }

    public void ToggleScreenFreeze()
    {
        var canvas = EnsureAnnotationWindow();
        if (canvas.IsScreenFrozen)
        {
            canvas.ExitScreenFreeze();
            _toolbarWindow?.RefreshActiveToolVisuals();
            return;
        }

        var exclude = CollectOwnWindowHandles();
        var frame = MagnificationCaptureHelper.CapturePrimaryScreen(exclude);
        canvas.EnterScreenFreeze(frame);
        _toolbarWindow?.RefreshActiveToolVisuals();
        UsageStats.RecordScreenFrozen();
        MarkClassroomInteraction();
    }

    public void StartScreenCapture()
    {
        var exclude = CollectOwnWindowHandles();
        var frame = MagnificationCaptureHelper.CapturePrimaryScreen(exclude);
        UsageStats.RecordScreenshotCaptured();
        MarkClassroomInteraction();
        var captureWin = new ScreenRegionCaptureWindow(frame);
        captureWin.InsertToWhiteboardRequested += (png, w, h) =>
        {
            OpenWhiteboard();
            _whiteboardWindow?.InsertCapturedImage(png, w, h);
        };
        captureWin.Show();
        captureWin.Activate();
    }

    private IReadOnlyList<nint> CollectOwnWindowHandles()
    {
        var handles = new List<nint>();
        Window?[] candidates =
        [
            _annotationWindow, _toolbarWindow, _whiteboardWindow,
            _pptControlsWindow, _pptResumeDialog, _frandomMainWindow, _frandomSettingsWindow, _frandomResultOverlay, _frandomMiniFloat, _devWatermarkWindow
        ];
        foreach (var w in candidates)
        {
            if (w is { IsVisible: true })
            {
                var h = w.TryGetPlatformHandle()?.Handle ?? nint.Zero;
                if (h != nint.Zero) handles.Add(h);
            }
        }
        return handles;
    }

    private static string BuildPptDeckKey(string? presentationName, int totalSlides) =>
        $"{(presentationName ?? string.Empty).Trim()}|{Math.Max(0, totalSlides)}";

    private void OnPptPresentationOpened(PptOpenPresentationInfo openInfo)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!SettingsService.Current.PptRememberLastPage || openInfo.TotalSlides <= 1)
            {
                return;
            }

            var deckKey = BuildPptDeckKey(openInfo.PresentationName, openInfo.TotalSlides);
            if (string.Equals(_promptedResumeDeckKey, deckKey, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var savedLastPage = PptPlaybackHistory.TryGetLastPage(openInfo.PresentationName, openInfo.TotalSlides);
            var pptLogger = LoggerFactory.CreateLogger("InkGlide.Ppt.Ui");
            pptLogger.LogInformation(
                "检测到课件打开：doc={Doc}, curPos={CurPos}/{Total}, savedLastPage={SavedPage}",
                openInfo.PresentationName, openInfo.CurrentSlidePosition, openInfo.TotalSlides, savedLastPage);

            if (savedLastPage is <= 1 || savedLastPage is null || savedLastPage > openInfo.TotalSlides)
            {
                return;
            }

            if (savedLastPage.Value == openInfo.CurrentSlidePosition)
            {
                _promptedResumeDeckKey = deckKey;
                return;
            }

            var targetPage = savedLastPage.Value;
            _promptedResumeDeckKey = deckKey;
            ShowPptResumeDialog(
                targetPage,
                onConfirm: () =>
                {
                    _pendingResumeDeckKey = deckKey;
                    _pendingResumeTargetPage = targetPage;
                    PptCoordinator.RequestGoToEditOrSlideshowSlide(targetPage);
                },
                onDecline: () =>
                {
                    _pendingResumeDeckKey = null;
                    _pendingResumeTargetPage = 0;
                });
        });
    }

    private void OnPptPresentationClosed()
    {
        Dispatcher.UIThread.Post(() =>
        {
            _promptedResumeDeckKey = null;
            _pendingResumeDeckKey = null;
            _pendingResumeTargetPage = 0;
            _pptResumeDialog?.DismissSilently();
        });
    }

    private void OnPptSlideshowEntered(PptSlideshowState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var canvas = EnsureAnnotationWindow();
            if (SettingsService.Current.PptSaveInkPerSlide)
            {
                canvas.Session.SwitchOrCreateSlidePage(state.CurrentPosition, state.SlideId);
            }

            _pptControlsWindow ??= CreatePptControlsOverlay();
            _pptControlsWindow.UpdateSlideshowState(state);
            _toolbarWindow?.SetPptSlideshowActive(true);

            var docName = string.IsNullOrWhiteSpace(state.PresentationName) ? "演示文稿" : state.PresentationName;
            var deckKey = BuildPptDeckKey(state.PresentationName, state.TotalSlides);
            var sessionRev = state.ShowSessionRevision;
            var savedLastPage = SettingsService.Current.PptRememberLastPage && state.TotalSlides > 1
                ? PptPlaybackHistory.TryGetLastPage(state.PresentationName, state.TotalSlides)
                : null;
            var pptLogger = LoggerFactory.CreateLogger("InkGlide.Ppt.Ui");
            pptLogger.LogInformation(
                "进入放映联动：doc={Doc}, pos={Pos}/{Total}, savedLastPage={SavedPage}, provider={Provider}",
                docName, state.CurrentPosition, state.TotalSlides, savedLastPage, state.ProviderName);

            // 若老师在编辑态已点击同意跳转，进入从头放映（F5）时自动补跳至上次页码。
            if (string.Equals(_pendingResumeDeckKey, deckKey, StringComparison.OrdinalIgnoreCase) &&
                _pendingResumeTargetPage > 1 &&
                _pendingResumeTargetPage <= state.TotalSlides)
            {
                var pendingTarget = _pendingResumeTargetPage;
                _pendingResumeDeckKey = null;
                _pendingResumeTargetPage = 0;
                if (state.CurrentPosition != pendingTarget)
                {
                    PptCoordinator.RequestGoToSlide(pendingTarget);
                }
            }

            // 延后至 PowerPoint/WPS 全屏放映窗完成层级拉升后再处理兜底续播提示并重排置顶栈。
            _ = Task.Run(async () =>
            {
                await Task.Delay(550);
                Dispatcher.UIThread.Post(() =>
                {
                    var cur = PptCoordinator.CurrentState;
                    if (!cur.IsActive || cur.ShowSessionRevision != sessionRev) return;

                    var curDeckKey = BuildPptDeckKey(cur.PresentationName, cur.TotalSlides);
                    var showedResumePrompt = false;
                    if (!string.Equals(_promptedResumeDeckKey, curDeckKey, StringComparison.OrdinalIgnoreCase) &&
                        savedLastPage is > 1 &&
                        savedLastPage <= cur.TotalSlides &&
                        savedLastPage != cur.CurrentPosition)
                    {
                        var targetPage = savedLastPage.Value;
                        _promptedResumeDeckKey = curDeckKey;
                        showedResumePrompt = true;
                        pptLogger.LogInformation("直入放映兜底触发续播对话框：targetPage={TargetPage}, curPos={CurPos}", targetPage, cur.CurrentPosition);
                        ShowPptResumeDialog(
                            targetPage,
                            onConfirm: () => PptCoordinator.RequestGoToSlide(targetPage),
                            onDecline: () => PptPlaybackHistory.RecordPage(cur.PresentationName, cur.TotalSlides, cur.CurrentPosition, flushNow: true));
                    }
                    else if (_pptResumeDialog is { IsVisible: true } && savedLastPage == cur.CurrentPosition)
                    {
                        _pptResumeDialog.DismissSilently();
                    }

                    if (!showedResumePrompt)
                    {
                        if (cur.CurrentPosition > 1)
                        {
                            PptPlaybackHistory.RecordPage(cur.PresentationName, cur.TotalSlides, cur.CurrentPosition, flushNow: false);
                        }

                        if (SettingsService.Current.PptShowSlideshowEntryToast)
                        {
                            _ = Notifications.NotifyAsync(
                                $"已进入放映联动（{docName}）",
                                $"第 {Math.Max(1, cur.CurrentPosition)} / {Math.Max(1, cur.TotalSlides)} 页 · 点击页码可快速跳页",
                                InkGlideNotificationSeverity.Info,
                                durationMs: 2800);
                        }
                    }

                    WindowCoordinator.RestackAll();
                });

                await Task.Delay(450);
                Dispatcher.UIThread.Post(() =>
                {
                    if (PptCoordinator.IsSlideshowActive && PptCoordinator.CurrentState.ShowSessionRevision == sessionRev)
                    {
                        WindowCoordinator.RestackAll();
                    }
                });
            });

            _ = FabricBus.EmitEventAsync(InkGlideCapabilitiesCatalog.EventPptEntered);
            _ = FabricBus.ReportRuntimeStatesAsync(pptSlideshowActive: true);
        });
    }

    private void OnPptSlideChanged(PptSlideshowState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _pptResumeDialog?.DismissSilently();
            if (state.CurrentPosition > 1)
            {
                PptPlaybackHistory.RecordPage(state.PresentationName, state.TotalSlides, state.CurrentPosition, flushNow: false);
            }

            var canvas = EnsureAnnotationWindow();
            if (SettingsService.Current.PptSaveInkPerSlide)
            {
                canvas.Session.SwitchOrCreateSlidePage(state.CurrentPosition, state.SlideId);
            }
            _pptControlsWindow?.UpdateSlideshowState(state);
        });
    }

    private void OnPptStateUpdated(PptSlideshowState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (state.IsActive)
            {
                _pptControlsWindow?.UpdateSlideshowState(state);
            }
        });
    }

    private void OnPptSlideshowExited(PptSlideshowState ended)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _pptResumeDialog?.DismissSilently();
            if (SettingsService.Current.PptRememberLastPage && ended.CurrentPosition > 1)
            {
                PptPlaybackHistory.RecordPage(ended.PresentationName, ended.TotalSlides, ended.CurrentPosition, flushNow: true);
            }

            _pptControlsWindow?.HideSlideshowControls();
            _toolbarWindow?.SetPptSlideshowActive(false);

            var canvas = EnsureAnnotationWindow();
            var endAction = SettingsService.Current.PptOnSlideshowEndInkAction;
            var hasInk = canvas.Session.Pages.Any(p => p.HasAnyContent);
            if (endAction == PptEndInkAction.AutoSaveUInk && hasInk)
            {
                SaveDesktopAnnotationUInk();
                canvas.Session.ClearAllPages(keepImages: false);
                canvas.RequestImmediateRepaint();
            }
            else if (endAction == PptEndInkAction.PromptUser && hasInk)
            {
                Notifications.ShowInteractiveCard(
                    "放映已结束，是否保存课件批注？",
                    "可以将本节课的幻灯片批注归档为板书文件，或直接清空画布。",
                    InkGlideNotificationSeverity.Info,
                    primaryActionText: "保存并清空",
                    primaryAction: () =>
                    {
                        SaveDesktopAnnotationUInk();
                        canvas.Session.ClearAllPages(keepImages: false);
                        canvas.RequestImmediateRepaint();
                    },
                    secondaryActionText: "直接清空",
                    secondaryAction: () =>
                    {
                        canvas.Session.ClearAllPages(keepImages: false);
                        canvas.RequestImmediateRepaint();
                    },
                    sticky: true,
                    tag: "ppt-end-save");
            }
            else if (endAction == PptEndInkAction.ClearSilently)
            {
                canvas.Session.ClearAllPages(keepImages: false);
                canvas.RequestImmediateRepaint();
            }

            SwitchDesktopTool(CanvasWorkTool.Select);
            _ = FabricBus.EmitEventAsync(InkGlideCapabilitiesCatalog.EventPptExited);
            _ = FabricBus.ReportRuntimeStatesAsync(mode: "Mouse", pptSlideshowActive: false);
        });
    }

    private void EnsureDevBuildWatermark()
    {
        if (!InkGlideBuildInfo.IsDebugBuild)
        {
            return;
        }

        if (_devWatermarkWindow is null)
        {
            var win = new DevBuildWatermarkWindow();
            win.Closed += (_, _) =>
            {
                if (ReferenceEquals(_devWatermarkWindow, win))
                {
                    _devWatermarkWindow = null;
                }
            };
            _devWatermarkWindow = win;
        }

        if (!_devWatermarkWindow.IsVisible)
        {
            _devWatermarkWindow.Show();
        }
    }

    private PptControlsOverlayWindow CreatePptControlsOverlay()
    {
        var win = new PptControlsOverlayWindow();
        win.PrevSlideRequested += () => PptCoordinator.RequestPreviousSlide();
        win.NextSlideRequested += () => PptCoordinator.RequestNextSlide();
        win.GoToSlideRequested += page => PptCoordinator.RequestGoToSlide(page);
        win.Closed += (_, _) =>
        {
            if (ReferenceEquals(_pptControlsWindow, win))
            {
                _pptControlsWindow = null;
            }
        };
        return win;
    }

    private void ShowPptResumeDialog(
        int targetPage,
        Action onConfirm,
        Action onDecline)
    {
        if (_pptResumeDialog is null)
        {
            var dialog = new PptResumeDialogWindow();
            dialog.Closed += (_, _) =>
            {
                if (ReferenceEquals(_pptResumeDialog, dialog))
                {
                    _pptResumeDialog = null;
                }
            };
            _pptResumeDialog = dialog;
        }

        _pptResumeDialog.ShowPrompt(targetPage, onConfirm, onDecline);
    }

    private void CheckCrashRecoveryBanner()
    {
        if (!SettingsService.Current.CrashRecoveryEnabled) return;
        var recoveryFile = Path.Combine(Paths.RecoveryDirectory, "recovery-session.uink");
        if (!File.Exists(recoveryFile)) return;

        // 校验恢复文件确实包含有效笔迹或元素；空文件或损坏残留直接静默清理，避免每次正常启动误弹打扰
        var hasValidContent = false;
        try
        {
            var info = new FileInfo(recoveryFile);
            if (info.Length >= 16)
            {
                var pages = UInkV11Codec.LoadDocument(recoveryFile);
                hasValidContent = pages.Any(p => p.HasAnyContent);
            }
        }
        catch
        {
            hasValidContent = false;
        }

        if (!hasValidContent)
        {
            TryDeleteFileQuietly(recoveryFile);
            return;
        }

        Notifications.ShowInteractiveCard(
            title: "检测到上次意外中断的未保存板书",
            message: "是否将上次中断前的批注板书无损恢复到画布？",
            severity: InkGlideNotificationSeverity.Recovery,
            primaryActionText: "立即恢复",
            primaryAction: () => RestoreSessionFromFile(recoveryFile),
            secondaryActionText: "丢弃",
            secondaryAction: () => TryDeleteFileQuietly(recoveryFile),
            onDismissed: () => TryDeleteFileQuietly(recoveryFile),
            sticky: true);
    }

    private void RestoreSessionFromFile(string recoveryFile)
    {
        if (string.IsNullOrWhiteSpace(recoveryFile) || !File.Exists(recoveryFile)) return;
        var isManagedRecoveryFile = IsInsideRecoveryDirectory(recoveryFile);
        try
        {
            var canvas = EnsureAnnotationWindow();
            canvas.Session.LoadFromUInk(recoveryFile);
            canvas.RequestImmediateRepaint();
            if (isManagedRecoveryFile)
            {
                TryDeleteFileQuietly(recoveryFile);
            }
            _ = Notifications.NotifyAsync("板书已恢复", "已无损还原上次意外中断的课堂板书", InkGlideNotificationSeverity.Success);
        }
        catch (Exception ex)
        {
            _appLogger?.LogWarning(ex, "恢复板书文件失败，已保留原文件避免数据丢失。");
            _ = Notifications.NotifyAsync("板书恢复失败", "文件可能损坏或正被占用，原文件已保留。", InkGlideNotificationSeverity.Warning);
        }
    }

    private bool IsInsideRecoveryDirectory(string filePath)
    {
        try
        {
            var recoveryRoot = Path.GetFullPath(Paths.RecoveryDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var fullTarget = Path.GetFullPath(filePath);
            return fullTarget.StartsWith(recoveryRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteFileQuietly(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
        catch
        {
            // 忽略文件被占用的清理异常。
        }
    }

    private void RegisterHotkeysForToolbarWindow()
    {
        var hwnd = _toolbarWindow?.TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (hwnd == nint.Zero) return;

        var s = SettingsService.Current;
        GlobalHotkeys.AttachWindow(hwnd);
        GlobalHotkeys.ApplyBindings(s.HotkeysGlobalEnabled, new Dictionary<string, string>
        {
            ["toggleAnnotation"] = s.HotkeyToggleAnnotation,
            ["openWhiteboard"] = s.HotkeyOpenWhiteboard,
            ["openBooth"] = s.HotkeyOpenBooth,
            ["frandomQuickPick"] = s.HotkeyFRandomQuickPick,
            ["freezeScreen"] = s.HotkeyFreezeScreen,
            ["captureScreenshot"] = s.HotkeyCaptureScreenshot
        });
    }

    private void HandleGlobalHotkey(string actionId)
    {
        switch (actionId)
        {
            case "toggleAnnotation":
                var cur = DesktopAnnotationSession.ActiveTool;
                SwitchDesktopTool(cur == CanvasWorkTool.Select ? CanvasWorkTool.Pen : CanvasWorkTool.Select);
                break;
            case "openWhiteboard":
                OpenWhiteboard();
                break;
            case "openBooth":
                OpenVideoBooth();
                break;
            case "frandomQuickPick":
                _ = TriggerQuickPickAsync(1);
                break;
            case "freezeScreen":
                ToggleScreenFreeze();
                break;
            case "captureScreenshot":
                StartScreenCapture();
                break;
        }
    }

    public void ShowOobeWindow()
    {
        if (_oobeWindow is { IsVisible: true })
        {
            _oobeWindow.Activate();
            return;
        }

        _oobeWindow = new FirstRunOobeWindow();
        _oobeWindow.Completed += () =>
        {
            _oobeWindow = null;
            _ = FRandomStore.SyncDefaultRosterFromPlainTextAsync();
            EnsureAnnotationWindow();
            EnsureToolbarWindow(startFolded: false);
        };
        _oobeWindow.Show();
        _oobeWindow.Activate();
    }

    public void EnsureToolbarWindow(bool startFolded = false)
    {
        var inFullscreenBoard = WindowCoordinator.CurrentScene == InkGlideWorkspaceScene.FullscreenBoard;
        if (_toolbarWindow is null)
        {
            _toolbarWindow = new FloatingToolbarWindow(startFolded);
            if (!inFullscreenBoard)
            {
                _toolbarWindow.ShowZeroFlash();
            }
            Dispatcher.UIThread.Post(RegisterHotkeysForToolbarWindow, DispatcherPriority.Loaded);
        }
        else
        {
            if (startFolded)
            {
                _toolbarWindow.SetFolded(true);
            }
            else if (!inFullscreenBoard)
            {
                _toolbarWindow.SetFolded(false);
                _toolbarWindow.ShowZeroFlash();
            }
        }
    }

    public void ShowFRandomWindow(string? tabId = null)
    {
        if (string.Equals(tabId, "timer", StringComparison.OrdinalIgnoreCase))
        {
            ShowTimer();
            return;
        }

        if (_frandomMainWindow is null)
        {
            _frandomMainWindow = new FRandomMainWindow(tabId ?? "rollcall");
            _frandomMainWindow.Closed += (_, _) => _frandomMainWindow = null;
        }

        _frandomMainWindow.ShowZeroFlash(tabId);
    }

    public void ShowTimer(bool preferMini = false)
    {
        if (WindowCoordinator.IsFullscreenBoardActive && _whiteboardWindow is not null)
        {
            _whiteboardWindow.ShowBoardTimer(expandSetup: !TimerService.IsRunning);
            return;
        }

        if (preferMini)
        {
            ShowTimerMiniWindow();
        }
        else
        {
            ShowTimerMainWindow(startFullScreen: false);
        }
    }

    public void ShowTimerMainWindow(bool startFullScreen = false)
    {
        _timerMiniWindow?.HideSilently();
        if (_timerMainWindow is null)
        {
            _timerMainWindow = new TimerMainWindow();
            _timerMainWindow.Closed += (_, _) => _timerMainWindow = null;
        }

        _timerMainWindow.ShowZeroFlash(startFullScreen);
    }

    public void ShowTimerMiniWindow()
    {
        if (WindowCoordinator.IsFullscreenBoardActive && _whiteboardWindow is not null)
        {
            _whiteboardWindow.ShowBoardTimer(expandSetup: false);
            return;
        }

        if (_timerMiniWindow is null)
        {
            _timerMiniWindow = new TimerMiniWindow();
            _timerMiniWindow.Closed += (_, _) => _timerMiniWindow = null;
        }

        _timerMiniWindow.ShowZeroFlash();
    }

    public void StartCountdownFromExternal(int seconds, bool autoStart = true)
    {
        TimerService.StartExternalCountdown(seconds, autoStart);
        if (WindowCoordinator.IsFullscreenBoardActive && _whiteboardWindow is not null)
        {
            _whiteboardWindow.ShowBoardTimer(expandSetup: false);
        }
        else
        {
            ShowTimerMiniWindow();
        }
    }

    public void ShowFRandomSettingsWindow(string? initialPageId = null)
    {
        var elevateAboveWhiteboard = _whiteboardWindow is { IsVisible: true };
        if (_frandomSettingsWindow is not null)
        {
            if (!string.IsNullOrWhiteSpace(initialPageId))
            {
                _frandomSettingsWindow.NavigateToPage(initialPageId);
            }

            _frandomSettingsWindow.PresentWithContextZOrder(elevateAboveWhiteboard);
            return;
        }

        _frandomSettingsWindow = new FRandomSettingsWindow(initialPageId);
        _frandomSettingsWindow.Closed += (_, _) => _frandomSettingsWindow = null;
        _frandomSettingsWindow.PresentWithContextZOrder(elevateAboveWhiteboard);
    }

    public void PresentFRandomResult(
        DrawHistoryEntry entry,
        string announcement,
        IReadOnlyList<string>? rollPool = null,
        int? remainingCount = null,
        int? totalCount = null,
        bool forcePreview = false)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _frandomResultOverlay ??= new FRandomResultOverlayWindow();
            _frandomResultOverlay.PresentResult(entry, announcement, rollPool, remainingCount, totalCount, forcePreview);
        });
    }

    public async Task TriggerQuickPickAsync(int count = 1)
    {
        var outcome = await FRandomCoordinator.ExecuteStudentDrawAsync(
            FRandomDrawMode.QuickDraw,
            Math.Clamp(count, 1, 30));
        if (outcome.Succeeded && outcome.Entry is not null)
        {
            var roster = FRandomStore.GetActiveRoster();
            var activeStudents = roster.Students.Where(s => s.IsActive).ToList();
            var poolNames = activeStudents.Select(s => s.Name).ToArray();
            var drawnKeys = roster.DrawnStudentKeys.ToHashSet(StringComparer.Ordinal);
            var remaining = activeStudents.Count(s => !drawnKeys.Contains(ClassRoster.GetStudentKey(s)));
            PresentFRandomResult(outcome.Entry, outcome.AnnouncementText ?? string.Empty, poolNames, remaining, activeStudents.Count);
        }
        else if (!string.IsNullOrWhiteSpace(outcome.StatusMessage))
        {
            await Notifications.NotifyAsync("课堂点名提示", outcome.StatusMessage, InkGlideNotificationSeverity.Warning, 3200);
        }
    }

    public void ShowSettingsWindow(string? initialPageId = null)
    {
        var elevateAboveWhiteboard = _whiteboardWindow is { IsVisible: true };
        if (_settingsWindow is not null)
        {
            if (!string.IsNullOrWhiteSpace(initialPageId))
            {
                _settingsWindow.NavigateToPage(initialPageId);
            }

            _settingsWindow.PresentWithContextZOrder(elevateAboveWhiteboard);
            return;
        }

        _settingsWindow = new SettingsWindow(initialPageId);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.PresentWithContextZOrder(elevateAboveWhiteboard);
    }

    public void ToggleQuickTheme()
    {
        var current = SettingsService.Current;
        var next = ActualThemeVariant == ThemeVariant.Dark ? AppThemeMode.Light : AppThemeMode.Dark;
        current.FollowHostTheme = false;
        current.ThemeMode = next;
        ApplyAppearanceFromSettings(current);
        _ = SettingsService.SaveAsync(current, ["appearance.followHostTheme", "appearance.themeMode"]);
    }

    public void ApplyAppearanceFromSettings(InkGlideSettings settings)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (settings.FollowHostTheme && FabricBus.LatestHostAppearance is { } hostApp)
            {
                ApplyHostAppearance(hostApp);
            }
            else
            {
                RequestedThemeVariant = settings.ThemeMode switch
                {
                    AppThemeMode.Light => ThemeVariant.Light,
                    AppThemeMode.Dark => ThemeVariant.Dark,
                    _ => ThemeVariant.Default
                };

                if (Styles.OfType<FluentAvaloniaTheme>().FirstOrDefault() is { } faTheme)
                {
                    if (!string.IsNullOrWhiteSpace(settings.AccentColorHex) &&
                        Color.TryParse(settings.AccentColorHex, out var accent))
                    {
                        faTheme.CustomAccentColor = accent;
                    }
                    else
                    {
                        faTheme.CustomAccentColor = null;
                    }
                }
            }

            if (_trayIcon is not null)
            {
                _trayIcon.IsVisible = settings.ShowTrayIcon;
            }
        });
    }

    private void OnHostSynchronized(SuiteHelloResponse snapshot)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (SettingsService.Current.FollowHostTheme)
            {
                ApplyHostAppearance(snapshot.Appearance);
            }

            if (SettingsService.Current.FollowHostLanguage &&
                !string.IsNullOrWhiteSpace(snapshot.Appearance.LanguageCode))
            {
                LocalizationService.ApplyLanguage(snapshot.Appearance.LanguageCode);
            }

            TrackHostLessonOvertimeTransition(snapshot.Lessons);
            _annotationWindow?.Session.SetCurrentSubject(snapshot.Lessons.CurrentSubjectName);
            _whiteboardWindow?.Session.SetCurrentSubject(snapshot.Lessons.CurrentSubjectName);
        });
    }

    private void OnHostAppearanceChanged(SuiteAppearanceSnapshot appearance)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (SettingsService.Current.FollowHostTheme)
            {
                ApplyHostAppearance(appearance);
            }

            if (SettingsService.Current.FollowHostLanguage &&
                !string.IsNullOrWhiteSpace(appearance.LanguageCode))
            {
                LocalizationService.ApplyLanguage(appearance.LanguageCode);
            }
        });
    }

    private void OnHostLessonsChanged(SuiteLessonsSnapshot lessons)
    {
        Dispatcher.UIThread.Post(() =>
        {
            TrackHostLessonOvertimeTransition(lessons);
            _annotationWindow?.Session.SetCurrentSubject(lessons.CurrentSubjectName);
            _whiteboardWindow?.Session.SetCurrentSubject(lessons.CurrentSubjectName);
        });
    }

    private void TrackHostLessonOvertimeTransition(SuiteLessonsSnapshot lessons)
    {
        if (lessons.CurrentState == 1 && !string.IsNullOrWhiteSpace(lessons.CurrentSubjectName))
        {
            var subject = lessons.CurrentSubjectName.Trim();
            var endSlot = lessons.CurrentStateEndUtc?.ToLocalTime().ToString("HHmm") ?? "slot";
            _lastInClassSubjectName = subject;
            _lastInClassLessonKey = $"host:{subject}:{endSlot}";
            _wasInHostClass = true;
            _overtimeWindowStartUtc = DateTimeOffset.MinValue;
            _overtimeSessionCountedForLastClass = false;
            return;
        }

        if (_wasInHostClass && lessons.CurrentState is 0 or 2)
        {
            _wasInHostClass = false;
            _overtimeWindowStartUtc = DateTimeOffset.UtcNow;
            _overtimeSessionCountedForLastClass = false;
        }
    }

    private void ApplyHostAppearance(SuiteAppearanceSnapshot appearance)
    {
        RequestedThemeVariant = appearance.EffectiveIsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        if (Styles.OfType<FluentAvaloniaTheme>().FirstOrDefault() is { } faTheme &&
            appearance.AccentColorArgb != 0)
        {
            var argb = appearance.AccentColorArgb;
            faTheme.CustomAccentColor = Color.FromArgb(
                (byte)((argb >> 24) & 0xFF),
                (byte)((argb >> 16) & 0xFF),
                (byte)((argb >> 8) & 0xFF),
                (byte)(argb & 0xFF));
        }
    }

    private void OnSettingsChanged(InkGlideSettings settings, IReadOnlyCollection<string> changedKeys)
    {
        ApplyAppearanceFromSettings(settings);

        if (changedKeys.Contains(InkGlideSettingsService.DefaultRosterSettingKey))
        {
            _ = FRandomStore.SyncDefaultRosterFromPlainTextAsync();
        }

        if (changedKeys.Count > 0)
        {
            DebugConsoleService.WriteLog(LogLevel.Information, "Settings", $"配置已保存：{string.Join(", ", changedKeys)}");
        }

        if (changedKeys.Contains("linkage.fabricBusEnabled"))
        {
            _ = FabricBus.SetEnabledAsync(settings.FabricBusEnabled);
        }

        if (changedKeys.Contains("window.drawpadBlocker.enabled") || changedKeys.Contains("window.drawpadBlocker.targets"))
        {
            DrawpadBlocker.Configure(settings.DrawpadBlockerEnabled, settings.DrawpadBlockerTargets);
        }

        if (changedKeys.Contains("general.autoStartMode"))
        {
            try
            {
                var shouldSelfStart = settings.AutoStartMode is AutoStartMode.SelfAutoStart or AutoStartMode.FollowHostOrSelf;
                Win32WindowHelper.SetSelfAutoStart(shouldSelfStart, Paths.ExecutablePath);
            }
            catch
            {
                // 写注册表失败不阻断设置保存。
            }
        }

        Dispatcher.UIThread.Post(() =>
        {
            _toolbarWindow?.ApplySettings(settings);
            _annotationWindow?.ApplySettings(settings);
            _whiteboardWindow?.ApplySettings(settings);
            _pptControlsWindow?.ApplySettings(settings);
            SyncStandaloneFRandomFloat(settings);
            if (changedKeys.Any(k => k.StartsWith("hotkeys.", StringComparison.Ordinal)))
            {
                RegisterHotkeysForToolbarWindow();
            }
        });
    }

    private void SyncStandaloneFRandomFloat(InkGlideSettings settings)
    {
        if (settings.FRandomStandaloneFloatWindow)
        {
            _frandomMiniFloat ??= new FRandomMiniFloatWindow();
            _frandomMiniFloat.ApplySettings(settings);
        }
        else
        {
            _frandomMiniFloat?.Hide();
        }
    }

    private async ValueTask<SuiteActionInvokeResponse> OnHostActionRequestedAsync(
        SuiteActionInvokeRequest request,
        CancellationToken cancellationToken)
    {
        switch (request.ActionId)
        {
            case InkGlideCapabilitiesCatalog.CapFRandomPick:
            case InkGlideCapabilitiesCatalog.CapFRandomPickAlias:
            {
                var count = Math.Clamp(TryReadIntArg(request.ArgsJson, "count", 1), 1, 50);
                var outcome = await FRandomCoordinator.ExecuteStudentDrawAsync(
                    FRandomDrawMode.QuickDraw,
                    count,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (outcome.Succeeded && outcome.Entry is not null)
                {
                    PresentFRandomResult(outcome.Entry, outcome.AnnouncementText ?? string.Empty);
                    var resultJson = JsonSerializer.Serialize(new
                    {
                        picked = outcome.Entry.Items.Select(i => i.DisplayName).ToArray(),
                        batchId = outcome.Entry.BatchId
                    });
                    return new SuiteActionInvokeResponse(true, ResultJson: resultJson);
                }
                return new SuiteActionInvokeResponse(false, Error: outcome.StatusMessage);
            }

            case InkGlideCapabilitiesCatalog.CapFRandomLottery:
            {
                var count = Math.Clamp(TryReadIntArg(request.ArgsJson, "count", 1), 1, 50);
                var outcome = await FRandomCoordinator.ExecuteLotteryDrawAsync(count, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (outcome.Succeeded && outcome.Entry is not null)
                {
                    PresentFRandomResult(outcome.Entry, outcome.AnnouncementText ?? string.Empty);
                    return new SuiteActionInvokeResponse(true);
                }
                return new SuiteActionInvokeResponse(false, Error: outcome.StatusMessage);
            }

            case InkGlideCapabilitiesCatalog.CapFRandomSwitchProfile:
            {
                var rosterId = TryReadStringArg(request.ArgsJson, "rosterId")?.Trim();
                if (!string.IsNullOrWhiteSpace(rosterId))
                {
                    var exists = FRandomStore.Rosters.Any(r =>
                        string.Equals(r.RosterId, rosterId, StringComparison.OrdinalIgnoreCase));
                    if (!exists)
                    {
                        return new SuiteActionInvokeResponse(false, Error: $"未找到指定名册：{rosterId}");
                    }

                    SettingsService.Current.FRandomDefaultRosterId = rosterId;
                    await SettingsService.SaveAsync(SettingsService.Current, ["frandom.defaultRosterId"], cancellationToken)
                        .ConfigureAwait(false);
                }
                return new SuiteActionInvokeResponse(true);
            }

            case InkGlideCapabilitiesCatalog.CapTimerStart:
            {
                var seconds = TryReadIntArg(request.ArgsJson, "seconds", 300);
                Dispatcher.UIThread.Post(() => StartCountdownFromExternal(seconds, autoStart: true));
                return new SuiteActionInvokeResponse(true);
            }

            case InkGlideCapabilitiesCatalog.CapCanvasSaveAndClear:
                Dispatcher.UIThread.Post(() =>
                {
                    if (_annotationWindow?.Session.Pages.Any(p => p.HasAnyContent) == true)
                    {
                        SaveDesktopAnnotationUInk();
                        _annotationWindow.Session.ClearAllPages(SettingsService.Current.ClearKeepsInsertedImages);
                        _annotationWindow.RequestImmediateRepaint();
                        UsageStats.RecordScreenCleared();
                        MarkClassroomInteraction();
                    }
                    if (_whiteboardWindow?.Session.Pages.Any(p => p.HasAnyContent) == true)
                    {
                        var dir = SettingsService.Current.BoardsRootDir;
                        if (string.IsNullOrWhiteSpace(dir)) dir = Paths.DefaultBoardsDirectory;
                        Directory.CreateDirectory(dir);
                        _whiteboardWindow.Session.SaveToUInk(Path.Combine(dir, $"Whiteboard_{DateTime.Now:yyyyMMdd_HHmmss}.uink"));
                        _whiteboardWindow.Session.ClearAllPages(SettingsService.Current.ClearKeepsInsertedImages);
                    }
                });
                return new SuiteActionInvokeResponse(true);

            case InkGlideCapabilitiesCatalog.CapBoothToggle:
                Dispatcher.UIThread.Post(ToggleVideoBooth);
                return new SuiteActionInvokeResponse(true);

            case InkGlideCapabilitiesCatalog.CapToolbarSetFolded:
                Dispatcher.UIThread.Post(() =>
                {
                    EnsureToolbarWindow();
                    _toolbarWindow?.SetFolded(!request.IsRevert);
                });
                return new SuiteActionInvokeResponse(true);

            case InkGlideCapabilitiesCatalog.CapPalmCalibrate:
                Dispatcher.UIThread.Post(() => ShowSettingsWindow("ink"));
                return new SuiteActionInvokeResponse(true);

            case InkGlideCapabilitiesCatalog.CapToolbarSetMode:
                Dispatcher.UIThread.Post(() =>
                {
                    var targetMode = TryReadStringArg(request.ArgsJson, "mode");
                    if (string.Equals(targetMode, "Whiteboard", StringComparison.OrdinalIgnoreCase))
                    {
                        OpenWhiteboard();
                    }
                    else if (string.Equals(targetMode, "Booth", StringComparison.OrdinalIgnoreCase))
                    {
                        OpenVideoBooth();
                    }
                    else if (string.Equals(targetMode, "Pen", StringComparison.OrdinalIgnoreCase))
                    {
                        SwitchDesktopTool(CanvasWorkTool.Pen);
                    }
                    else if (string.Equals(targetMode, "RadialBall", StringComparison.OrdinalIgnoreCase))
                    {
                        SettingsService.Current.ToolbarMode = ToolbarMode.RadialBall;
                        _ = SettingsService.SaveAsync(SettingsService.Current, ["appearance.toolbarMode"]);
                    }
                    else if (string.Equals(targetMode, "ClassicBar", StringComparison.OrdinalIgnoreCase))
                    {
                        SettingsService.Current.ToolbarMode = ToolbarMode.ClassicBar;
                        _ = SettingsService.SaveAsync(SettingsService.Current, ["appearance.toolbarMode"]);
                    }
                    else
                    {
                        EnsureToolbarWindow(startFolded: false);
                    }
                });
                return new SuiteActionInvokeResponse(true);

            default:
                return new SuiteActionInvokeResponse(false, Error: $"未受支持的宿主动作：{request.ActionId}");
        }
    }

    private ValueTask<SuiteLifecyclePrepareResponse> OnHostLifecyclePrepareAsync(
        SuiteLifecyclePrepareRequest request,
        CancellationToken cancellationToken)
    {
        // 热更新或冷恢复前先执行无损墨迹刷盘并标记保留恢复文件，再安全退出释放句柄
        _preserveRecoveryOnExit = true;
        Dispatcher.UIThread.Post(() =>
        {
            _annotationWindow?.Session.FlushRecoverySnapshot();
            _whiteboardWindow?.Session.FlushRecoverySnapshot();
            _desktop?.Shutdown();
        });
        return ValueTask.FromResult(new SuiteLifecyclePrepareResponse(true));
    }

    private static int TryReadIntArg(string? json, string propertyName, int fallback)
    {
        if (string.IsNullOrWhiteSpace(json)) return fallback;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty(propertyName, out var prop) && prop.TryGetInt32(out var val))
            {
                return val;
            }
        }
        catch
        {
            // 参数解析失败采用默认值。
        }
        return fallback;
    }

    private static string? TryReadStringArg(string? json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString();
            }
        }
        catch
        {
            // 忽略解析失败。
        }
        return null;
    }

    public void RestartApplication()
    {
        // 先释放单实例互斥锁与命名管道，避免新进程检测到旧实例存活而转发参数后自行退出。
        UsageStats?.FlushIfDirty();
        Program.ReleaseSingleInstanceForRestart();

        try
        {
            var args = new List<string>();
            if (Program.InitialLaunchOptions.Portable)
            {
                args.Add("--portable");
            }
            if (!string.IsNullOrWhiteSpace(Program.InitialLaunchOptions.DataDirectoryOverride))
            {
                args.Add("--data-dir");
                args.Add(Program.InitialLaunchOptions.DataDirectoryOverride);
            }

            var psi = new ProcessStartInfo
            {
                FileName = Paths.ExecutablePath,
                WorkingDirectory = Paths.AppBaseDirectory,
                UseShellExecute = false
            };
            foreach (var arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            try
            {
                Process.Start(psi);
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 740)
            {
                // 启用 UIAccess 或提权清单时 CreateProcess 会返回 740，回退 ShellExecute。
                var fallbackArgs = string.Join(" ", args.Select(a =>
                    a.Contains(' ') || a.Contains('"') ? $"\"{a.Replace("\"", "\\\"", StringComparison.Ordinal)}\"" : a));
                Process.Start(new ProcessStartInfo
                {
                    FileName = Paths.ExecutablePath,
                    Arguments = fallbackArgs,
                    WorkingDirectory = Paths.AppBaseDirectory,
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // 忽略拉起异常。
        }

        _desktop?.Shutdown();
    }

    public void ShutdownApplication() => _desktop?.Shutdown();

    private void InitializeTrayIcon()
    {
        byte[] icoBytes = [];
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://InkGlide/Assets/AppLogo.ico"));
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            icoBytes = copy.ToArray();
        }
        catch
        {
            // 资源读取失败时交由 Win32TrayIconHost 尝试从磁盘图标路径兜底加载。
        }

        var fallbackIcoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppLogo.ico");
        _trayMenuSession = new FluentTrayMenuSession();
        _trayIcon = new Win32TrayIconHost(
            icoBytes,
            $"InkGlide v{InkGlideCapabilitiesCatalog.AppVersion}",
            SettingsService.Current.ShowTrayIcon,
            fallbackIcoPath);

        _trayIcon.LeftClicked += () => Dispatcher.UIThread.Post(() =>
        {
            _trayMenuSession?.CloseAll();
            DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘图标：打开 InkGlide 设置");
            ShowSettingsWindow();
        });

        _trayIcon.ContextMenuRequested += (anchorRect, cursorPx) => Dispatcher.UIThread.Post(() =>
            ShowTrayContextMenu(anchorRect, cursorPx));
    }

    private void ShowTrayContextMenu(Win32WindowHelper.Win32Rect? anchorRect, (int X, int Y) cursorPx)
    {
        _trayMenuSession ??= new FluentTrayMenuSession();
        var settings = SettingsService.Current;

        var isToolbarShownAndExpanded = _toolbarWindow is { IsVisible: true } tb &&
                                        (tb.IsEffectiveRadialMode || !tb.IsClassicFolded);
        var toggleToolbarText = isToolbarShownAndExpanded ? "隐藏批注栏" : "显示批注栏";
        var isRadial = settings.ToolbarMode == ToolbarMode.RadialBall;
        var isAutoStartEnabled = settings.AutoStartMode is AutoStartMode.SelfAutoStart or AutoStartMode.FollowHostOrSelf;

        var items = new List<FluentTrayMenuItem>
        {
            FluentTrayMenuItem.BrandHeader("InkGlide", null, () =>
            {
                DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：InkGlide");
                ShowSettingsWindow("about");
            }),
            FluentTrayMenuItem.Separator(),
            FluentTrayMenuItem.Action(toggleToolbarText, FluentIcons.EyeRegular, () =>
            {
                DebugConsoleService.WriteLog(LogLevel.Information, "Tray", $"点击托盘菜单：{toggleToolbarText}");
                if (_toolbarWindow is null || !_toolbarWindow.IsVisible)
                {
                    EnsureToolbarWindow(startFolded: false);
                }
                else
                {
                    _toolbarWindow.ToggleClassicFoldOrRadial();
                }
            }),
            FluentTrayMenuItem.SubMenu("批注栏形态", FluentIcons.WindowRegular,
            [
                FluentTrayMenuItem.Radio("经典条状批注栏", !isRadial, () =>
                {
                    DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：经典条状批注栏");
                    settings.ToolbarMode = ToolbarMode.ClassicBar;
                    _ = SettingsService.SaveAsync(settings, ["appearance.toolbarMode"]);
                }),
                FluentTrayMenuItem.Radio("环形悬浮球", isRadial, () =>
                {
                    DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：环形悬浮球");
                    settings.ToolbarMode = ToolbarMode.RadialBall;
                    _ = SettingsService.SaveAsync(settings, ["appearance.toolbarMode"]);
                })
            ]),
            FluentTrayMenuItem.Action("自由白板", FluentIcons.WhiteboardRegular, () =>
            {
                DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：自由白板");
                OpenWhiteboard();
            }),
            FluentTrayMenuItem.Action("视频展台", FluentIcons.VideoRegular, () =>
            {
                DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：视频展台");
                OpenVideoBooth();
            }),
            FluentTrayMenuItem.SubMenu("课堂工具", FluentIcons.GridRegular,
            [
                FluentTrayMenuItem.Action("课堂点名", FluentIcons.PeopleRegular, () =>
                {
                    DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：课堂点名");
                    ShowFRandomWindow("rollcall");
                }),
                FluentTrayMenuItem.Action("单次闪抽", FluentIcons.SparkleRegular, () =>
                {
                    DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：单次闪抽");
                    _ = TriggerQuickPickAsync(1);
                }),
                FluentTrayMenuItem.Action("FRandom 设置", FluentIcons.OptionsRegular, () =>
                {
                    DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：FRandom 设置");
                    ShowFRandomSettingsWindow("basic");
                }),
                FluentTrayMenuItem.Action("课堂计时器", FluentIcons.TimerRegular, () =>
                {
                    DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：课堂计时器");
                    ShowTimer();
                }),
                FluentTrayMenuItem.Separator(),
                FluentTrayMenuItem.Action("区域 / 全屏截屏", FluentIcons.ScreenshotRegular, () =>
                {
                    DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：区域 / 全屏截屏");
                    StartScreenCapture();
                }),
                FluentTrayMenuItem.Toggle("冻结当前屏幕", IsScreenFrozen, () =>
                {
                    DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：冻结当前屏幕");
                    ToggleScreenFreeze();
                })
            ]),
            FluentTrayMenuItem.Separator(),
            FluentTrayMenuItem.Action("InkGlide 设置", FluentIcons.SettingsRegular, () =>
            {
                DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：InkGlide 设置");
                ShowSettingsWindow();
            }),
            FluentTrayMenuItem.SubMenu("更多操作", FluentIcons.MoreHorizontalRegular,
            [
                FluentTrayMenuItem.Action("打开配置数据目录", FluentIcons.FolderOpenRegular, () =>
                {
                    DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：打开配置数据目录");
                    try
                    {
                        Process.Start(new ProcessStartInfo { FileName = Paths.DataDirectory, UseShellExecute = true });
                    }
                    catch
                    {
                        // 忽略资源管理器拉起异常。
                    }
                }),
                FluentTrayMenuItem.Action("重新打开欢迎向导", FluentIcons.CompassNorthwestRegular, () =>
                {
                    DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：重新打开欢迎向导");
                    ShowOobeWindow();
                }),
                FluentTrayMenuItem.Separator(),
                FluentTrayMenuItem.Toggle("开机自启", isAutoStartEnabled, () =>
                {
                    var nextEnabled = !isAutoStartEnabled;
                    DebugConsoleService.WriteLog(LogLevel.Information, "Tray", $"点击托盘菜单：开机自启 -> {(nextEnabled ? "开" : "关")}");
                    settings.AutoStartMode = nextEnabled ? AutoStartMode.FollowHostOrSelf : AutoStartMode.Disabled;
                    _ = SettingsService.SaveAsync(settings, ["general.autoStartMode"]);
                })
            ]),
            FluentTrayMenuItem.Separator(),
            FluentTrayMenuItem.Action("重启", FluentIcons.ArrowResetRegular, () =>
            {
                DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：重启");
                RestartApplication();
            }),
            FluentTrayMenuItem.Action("退出", FluentIcons.PowerRegular, () =>
            {
                DebugConsoleService.WriteLog(LogLevel.Information, "Tray", "点击托盘菜单：退出");
                ShutdownApplication();
            })
        };

        _trayMenuSession.ShowRoot(items, anchorRect, cursorPx);
    }

    private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        _hangWatchdog?.Dispose();
        _hangWatchdog = null;
        // 正常退出时自动清理临时崩溃恢复文件，仅在异常崩溃或热更新交接时保留恢复快照
        if (!_preserveRecoveryOnExit)
        {
            TryDeleteFileQuietly(Path.Combine(Paths.RecoveryDirectory, "recovery-session.uink"));
            TryDeleteFileQuietly(Path.Combine(Paths.RecoveryDirectory, "whiteboard-recovery.uink"));
        }

        Notifications?.Dispose();
        TimerService?.Dispose();
        _usageSamplingTimer?.Dispose();
        _usageSamplingTimer = null;
        UsageStats?.Dispose();
        _trayMenuSession?.CloseAll();
        _trayIcon?.Dispose();
        GlobalHotkeys.Dispose();
        DrawpadBlocker.Dispose();
        PptCoordinator.Dispose();
        FRandomCoordinator.Dispose();
        FRandomAudio.Dispose();
        ZOrderManager.Dispose();
        FabricBus.DisposeAsync().AsTask().GetAwaiter().GetResult();
        DiagnosticsService.Dispose();
        LoggerFactory.Dispose();
    }
}
