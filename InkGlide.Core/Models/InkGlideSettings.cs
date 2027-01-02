using System.Text.Json;
using System.Text.Json.Serialization;
using ClassIsland.Suite.Protocol.Models;

namespace InkGlide.Core.Models;

/// <summary>
/// InkGlide 全量配置模型，属性通过平坦点分键双向映射，确保与 SuiteSettingsFileStore 无缝互通。
/// </summary>
public sealed class InkGlideSettings
{
    public static readonly IReadOnlyList<string> DefaultToolbarVisibleTools =
        ToolbarComponentCatalog.DefaultClassicLayout;

    public static readonly IReadOnlyList<string> DefaultRadialSlots =
    [
        "pen", "eraser", "select", "clear",
        "whiteboard", "booth", "frandom", "toggleClassicBar"
    ];

    public static readonly IReadOnlyList<string> DefaultDashboardCardIds =
    [
        "quick_toolbar",
        "quick_ppt",
        "teaching_hub",
        "render_health",
        "linkage_status",
        "frandom_summary",
        "toolbar_preset",
        "classroom_activity"
    ];

    public static readonly IReadOnlyList<string> DefaultColorPalette =
    [
        "#FF1E1E1E", "#FFFFFFFF", "#FFE53935", "#FF1E88E5",
        "#FF43A047", "#FFFB8C00", "#FF8E24AA", "#FFFDD835"
    ];

    // 语言与全局基础
    [JsonPropertyName("general.languageCode")]
    public string LanguageCode { get; set; } = "zh-Hans";

    [JsonPropertyName("general.followHostLanguage")]
    public bool FollowHostLanguage { get; set; } = true;

    [JsonPropertyName("general.oobeCompleted")]
    public bool OobeCompleted { get; set; }

    [JsonPropertyName("general.dashboardCardIds")]
    public List<string> DashboardCardIds { get; set; } = [.. DefaultDashboardCardIds];

    // 常规
    [JsonPropertyName("general.autoStartMode")]
    public AutoStartMode AutoStartMode { get; set; } = AutoStartMode.FollowHostOrSelf;

    [JsonPropertyName("general.startupState")]
    public StartupVisualState StartupState { get; set; } = StartupVisualState.Folded;

    [JsonPropertyName("general.showTrayIcon")]
    public bool ShowTrayIcon { get; set; } = true;

    [JsonPropertyName("general.closeToTray")]
    public bool CloseToTray { get; set; } = true;

    [JsonPropertyName("general.silentBackgroundUpdate")]
    public bool SilentBackgroundUpdate { get; set; } = true;

    [JsonPropertyName("general.forbidUpdateInstallInClass")]
    public bool ForbidUpdateInstallInClass { get; set; } = true;

    [JsonPropertyName("general.losslessInkHotUpdate")]
    public bool LosslessInkHotUpdate { get; set; } = true;

    [JsonPropertyName("security.authProvider")]
    public SecurityAuthProvider SecurityAuthProvider { get; set; } = SecurityAuthProvider.AutoHostOrLocal;

    [JsonPropertyName("security.protectScope")]
    public SecurityProtectScope SecurityProtectScope { get; set; } =
        SecurityProtectScope.ModifyRoster | SecurityProtectScope.Orchestration;

    [JsonPropertyName("general.statusIndicator.enabled")]
    public bool StatusIndicatorEnabled { get; set; } = true;

    [JsonPropertyName("general.statusIndicator.showFabricBus")]
    public bool StatusIndicatorShowFabricBus { get; set; } = true;

    [JsonPropertyName("general.statusIndicator.showPpt")]
    public bool StatusIndicatorShowPpt { get; set; } = true;

    [JsonPropertyName("general.statusIndicator.showSuperTop")]
    public bool StatusIndicatorShowSuperTop { get; set; } = true;

    // 外观
    [JsonPropertyName("appearance.toolbarMode")]
    public ToolbarMode ToolbarMode { get; set; } = ToolbarMode.ClassicBar;

    [JsonPropertyName("appearance.startupPlacement")]
    public ToolbarPlacement StartupPlacement { get; set; } = ToolbarPlacement.BottomCenter;

    [JsonPropertyName("appearance.toolbarScale")]
    public double ToolbarScale { get; set; } = 1.10;

    [JsonPropertyName("appearance.toolbarOpacity")]
    public double ToolbarOpacity { get; set; } = 0.94;

    [JsonPropertyName("appearance.foldStyle")]
    public ToolbarFoldStyle FoldStyle { get; set; } = ToolbarFoldStyle.ClearCapsule;

    [JsonPropertyName("appearance.edgeSwipeWakeEnabled")]
    public bool EdgeSwipeWakeEnabled { get; set; } = true;

    [JsonPropertyName("appearance.foldAnchorPulseEnabled")]
    public bool FoldAnchorPulseEnabled { get; set; } = true;

    [JsonPropertyName("appearance.exitButtonLayout")]
    public ExitButtonLayout ExitButtonLayout { get; set; } = ExitButtonLayout.BothBottomLeftAndCenter;

    [JsonPropertyName("appearance.toolbarVisibleTools")]
    public List<string> ToolbarVisibleTools { get; set; } = [.. DefaultToolbarVisibleTools];

    [JsonPropertyName("appearance.toolbarActiveProfile")]
    public string ToolbarActiveProfile { get; set; } = ToolbarComponentCatalog.DefaultProfileName;

    [JsonPropertyName("appearance.toolbarProfiles")]
    public Dictionary<string, List<string>> ToolbarProfiles { get; set; } = new(StringComparer.Ordinal)
    {
        [ToolbarComponentCatalog.DefaultProfileName] = [.. DefaultToolbarVisibleTools]
    };

    [JsonPropertyName("appearance.radial.ballSizeDip")]
    public int RadialBallSizeDip { get; set; } = 56;

    [JsonPropertyName("appearance.radial.ringRadiusDip")]
    public int RadialRingRadiusDip { get; set; } = 104;

    [JsonPropertyName("appearance.radial.idleOpacity")]
    public double RadialIdleOpacity { get; set; } = 0.78;

    [JsonPropertyName("appearance.radial.edgeSnapMode")]
    public RadialEdgeSnapMode RadialEdgeSnapMode { get; set; } = RadialEdgeSnapMode.Free;

    [JsonPropertyName("appearance.radial.edgeExpandPolicy")]
    public RadialEdgeExpandPolicy RadialEdgeExpandPolicy { get; set; } = RadialEdgeExpandPolicy.ShiftInsideFullRing;

    [JsonPropertyName("appearance.radial.autoCollapseOnAction")]
    public bool RadialAutoCollapseOnAction { get; set; } = true;

    [JsonPropertyName("appearance.radial.slots")]
    public List<string> RadialSlots { get; set; } = [.. DefaultRadialSlots];

    [JsonPropertyName("appearance.radial.keepInPptSlideshow")]
    public bool RadialKeepInPptSlideshow { get; set; } = true;

    [JsonPropertyName("appearance.followHostTheme")]
    public bool FollowHostTheme { get; set; } = true;

    [JsonPropertyName("appearance.themeMode")]
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.FollowSystem;

    [JsonPropertyName("appearance.accentColorHex")]
    public string? AccentColorHex { get; set; }

    [JsonPropertyName("appearance.whiteboardDefaultBg")]
    public WhiteboardBackgroundPreset WhiteboardDefaultBg { get; set; } = WhiteboardBackgroundPreset.ClassicChalkGreen;

    [JsonPropertyName("appearance.whiteboardDefaultGrid")]
    public WhiteboardGridPreset WhiteboardDefaultGrid { get; set; } = WhiteboardGridPreset.None;

    [JsonPropertyName("appearance.whiteboardShowClock")]
    public bool WhiteboardShowClock { get; set; }

    [JsonPropertyName("appearance.whiteboardShowQuote")]
    public bool WhiteboardShowQuote { get; set; }

    [JsonPropertyName("appearance.animationsEnabled")]
    public bool AnimationsEnabled { get; set; } = true;

    [JsonPropertyName("appearance.backdropStyle")]
    public WindowBackdropStyle BackdropStyle { get; set; } = WindowBackdropStyle.Mica;

    // 绘制与白板
    [JsonPropertyName("ink.devicePreset")]
    public DevicePresetKind DevicePreset { get; set; } = DevicePresetKind.ClassroomTouchBoard;

    [JsonPropertyName("ink.defaultPenType")]
    public PenToolType DefaultPenType { get; set; } = PenToolType.HardPen;

    [JsonPropertyName("ink.hardPenWidth")]
    public double HardPenWidth { get; set; } = 2.8;

    [JsonPropertyName("ink.softPenWidth")]
    public double SoftPenWidth { get; set; } = 4.0;

    [JsonPropertyName("ink.velocityTipEnabled")]
    public bool VelocityTipEnabled { get; set; } = true;

    [JsonPropertyName("ink.velocityTipStrength")]
    public double VelocityTipStrength { get; set; } = 0.45;

    [JsonPropertyName("ink.pressureMode")]
    public PressureInputMode PressureMode { get; set; } = PressureInputMode.Auto;

    [JsonPropertyName("ink.highlighterWidth")]
    public double HighlighterWidth { get; set; } = 22.0;

    [JsonPropertyName("ink.highlighterAlpha")]
    public double HighlighterAlpha { get; set; } = 0.45;

    [JsonPropertyName("ink.highlighterNoOverlap")]
    public bool HighlighterNoOverlap { get; set; } = true;

    [JsonPropertyName("ink.laserWidth")]
    public double LaserWidth { get; set; } = 5.0;

    [JsonPropertyName("ink.laserHoldMs")]
    public int LaserHoldMs { get; set; } = 1500;

    [JsonPropertyName("ink.laserClickWaveEnabled")]
    public bool LaserClickWaveEnabled { get; set; } = true;

    [JsonPropertyName("ink.smoothingStrength")]
    public double SmoothingStrength { get; set; } = 0.55;

    [JsonPropertyName("ink.predictionLevel")]
    public InkPredictionLevel PredictionLevel { get; set; } = InkPredictionLevel.Balanced;

    [JsonPropertyName("ink.brushAutoRestoreEnabled")]
    public bool BrushAutoRestoreEnabled { get; set; }

    [JsonPropertyName("ink.brushAutoRestoreDelaySec")]
    public int BrushAutoRestoreDelaySec { get; set; } = 30;

    [JsonPropertyName("ink.customColorPalette")]
    public List<string> CustomColorPalette { get; set; } = [.. DefaultColorPalette];

    [JsonPropertyName("ink.multiTouchWriteEnabled")]
    public bool MultiTouchWriteEnabled { get; set; }

    [JsonPropertyName("ink.touchReconnectEnabled")]
    public bool TouchReconnectEnabled { get; set; } = true;

    [JsonPropertyName("ink.touchReconnectMaxGapMs")]
    public int TouchReconnectMaxGapMs { get; set; } = 45;

    [JsonPropertyName("ink.touchReconnectMaxDistMm")]
    public double TouchReconnectMaxDistMm { get; set; } = 8.0;

    [JsonPropertyName("ink.touchReconnectPenTail")]
    public bool TouchReconnectPenTail { get; set; } = true;

    [JsonPropertyName("ink.palmEraserEnabled")]
    public bool PalmEraserEnabled { get; set; } = true;

    [JsonPropertyName("ink.palmAreaThresholdMm2")]
    public double PalmAreaThresholdMm2 { get; set; } = 420.0;

    [JsonPropertyName("ink.palmSizeMultiplier")]
    public double PalmSizeMultiplier { get; set; } = 1.15;

    [JsonPropertyName("ink.speedEraserEnabled")]
    public bool SpeedEraserEnabled { get; set; }

    [JsonPropertyName("ink.defaultEraserMode")]
    public EraserToolMode DefaultEraserMode { get; set; } = EraserToolMode.AreaBlock;

    [JsonPropertyName("ink.eraserSizeLevel")]
    public int EraserSizeLevel { get; set; } = 2;

    [JsonPropertyName("ink.eraserAutoSwitchBack")]
    public bool EraserAutoSwitchBack { get; set; } = true;

    [JsonPropertyName("ink.eraserAutoSwitchBackSec")]
    public int EraserAutoSwitchBackSec { get; set; } = 10;

    [JsonPropertyName("ink.cursor.mouseStyle")]
    public CursorStyleKind MouseCursorStyle { get; set; } = CursorStyleKind.Arrow;

    [JsonPropertyName("ink.cursor.touchStyle")]
    public CursorStyleKind TouchCursorStyle { get; set; } = CursorStyleKind.None;

    [JsonPropertyName("ink.cursor.screenPenStyle")]
    public CursorStyleKind ScreenPenCursorStyle { get; set; } = CursorStyleKind.Dot;

    [JsonPropertyName("ink.cursor.tabletStyle")]
    public CursorStyleKind TabletCursorStyle { get; set; } = CursorStyleKind.HighlightDot;

    [JsonPropertyName("ink.cursor.hideDotOnContact")]
    public HideDotOnContactMode HideDotOnContact { get; set; } = HideDotOnContactMode.ScreenPen;

    [JsonPropertyName("ink.cursor.opacityPercent")]
    public int CursorOpacityPercent { get; set; } = 50;

    [JsonPropertyName("ink.cursor.injectedMouseAsTablet")]
    public bool InjectedMouseAsTablet { get; set; }

    [JsonPropertyName("ink.shapeSnapMode")]
    public ShapeSnapMode ShapeSnapMode { get; set; } = ShapeSnapMode.HoldToSnap;

    [JsonPropertyName("ink.shapeHoldDelayMs")]
    public int ShapeHoldDelayMs { get; set; } = 350;

    [JsonPropertyName("ink.shapeSubjectAutoProfile")]
    public bool ShapeSubjectAutoProfile { get; set; }

    [JsonPropertyName("ink.shapeSubjectAllowList")]
    public List<string> ShapeSubjectAllowList { get; set; } = ["数学", "物理", "化学"];

    [JsonPropertyName("ink.shapeEndpointSnapping")]
    public bool ShapeEndpointSnapping { get; set; } = true;

    [JsonPropertyName("ink.shapeShowCircleCenter")]
    public bool ShapeShowCircleCenter { get; set; } = true;

    [JsonPropertyName("ink.shapeShowAxisTicks")]
    public bool ShapeShowAxisTicks { get; set; } = true;

    [JsonPropertyName("ink.twoStageUndoForSnapped")]
    public bool TwoStageUndoForSnapped { get; set; } = true;

    [JsonPropertyName("ink.clearKeepsInsertedImages")]
    public bool ClearKeepsInsertedImages { get; set; } = true;

    [JsonPropertyName("ink.longPressUndoClear")]
    public bool LongPressUndoClear { get; set; }

    [JsonPropertyName("ink.gestures.twoFingerPanZoom")]
    public bool TwoFingerPanZoom { get; set; } = true;

    [JsonPropertyName("ink.gestures.twoFingerTranslate")]
    public bool TwoFingerTranslateEnabled { get; set; } = true;

    [JsonPropertyName("ink.gestures.twoFingerZoom")]
    public bool TwoFingerZoomEnabled { get; set; } = true;

    [JsonPropertyName("ink.gestures.twoFingerRotate")]
    public bool TwoFingerRotateEnabled { get; set; }

    [JsonPropertyName("ink.gestures.threeFingerClear")]
    public bool ThreeFingerClear { get; set; }

    [JsonPropertyName("ink.panInertia.enabled")]
    public bool PanInertiaEnabled { get; set; } = true;

    [JsonPropertyName("ink.panInertia.devices")]
    public PanInertiaDevices PanInertiaDevices { get; set; } =
        PanInertiaDevices.Touch | PanInertiaDevices.Touchpad | PanInertiaDevices.Pen;

    [JsonPropertyName("ink.freezeAllowAnnotation")]
    public bool FreezeAllowAnnotation { get; set; } = true;

    [JsonPropertyName("ink.boardsRootDir")]
    public string BoardsRootDir { get; set; } = string.Empty;

    [JsonPropertyName("ink.autoSaveEnabled")]
    public bool AutoSaveEnabled { get; set; } = true;

    [JsonPropertyName("ink.autoSaveRetentionDays")]
    public int AutoSaveRetentionDays { get; set; } = 30;

    [JsonPropertyName("ink.crashRecoveryEnabled")]
    public bool CrashRecoveryEnabled { get; set; } = true;

    [JsonPropertyName("ink.defaultExportFormat")]
    public QuickExportFormat DefaultExportFormat { get; set; } = QuickExportFormat.Png;

    [JsonPropertyName("ink.compressInsertedImages")]
    public bool CompressInsertedImages { get; set; } = true;

    [JsonPropertyName("ink.screenshotCopyToClipboard")]
    public bool ScreenshotCopyToClipboard { get; set; } = true;

    [JsonPropertyName("ink.screenshotAutoSave")]
    public bool ScreenshotAutoSave { get; set; } = true;

    // 视频展台
    [JsonPropertyName("booth.preferredCameraId")]
    public string? BoothPreferredCameraId { get; set; }

    [JsonPropertyName("booth.captureBackend")]
    public BoothCaptureBackend BoothCaptureBackend { get; set; } = BoothCaptureBackend.Auto;

    [JsonPropertyName("booth.resolutionPreset")]
    public BoothResolutionPreset BoothResolutionPreset { get; set; } = BoothResolutionPreset.Fhd1080p30;

    [JsonPropertyName("booth.defaultRotation")]
    public int BoothDefaultRotation { get; set; }

    [JsonPropertyName("booth.mirrorHorizontal")]
    public bool BoothMirrorHorizontal { get; set; }

    [JsonPropertyName("booth.mirrorVertical")]
    public bool BoothMirrorVertical { get; set; }

    [JsonPropertyName("booth.defaultScanFilter")]
    public BoothScanFilter BoothDefaultScanFilter { get; set; } = BoothScanFilter.Original;

    [JsonPropertyName("booth.enablePerspectiveCrop")]
    public bool BoothEnablePerspectiveCrop { get; set; } = true;

    [JsonPropertyName("booth.rememberCameraAdjustments")]
    public bool BoothRememberCameraAdjustments { get; set; } = true;

    [JsonPropertyName("booth.jumpToPhotoAfterCapture")]
    public bool BoothJumpToPhotoAfterCapture { get; set; } = true;

    [JsonPropertyName("booth.rememberLastPage")]
    public bool BoothRememberLastPage { get; set; } = true;

    [JsonPropertyName("booth.photoAutoCleanupDays")]
    public int BoothPhotoAutoCleanupDays { get; set; } = 14;

    [JsonPropertyName("booth.lastResolutionKey")]
    public string? BoothLastResolutionKey { get; set; }

    [JsonPropertyName("booth.toolbarLeftItems")]
    public List<string> BoothToolbarLeftItems { get; set; } = [.. BoothToolbarCatalog.DefaultLeftItems];

    [JsonPropertyName("booth.toolbarCenterItems")]
    public List<string> BoothToolbarCenterItems { get; set; } = [.. BoothToolbarCatalog.DefaultCenterItems];

    [JsonPropertyName("booth.toolbarRightItems")]
    public List<string> BoothToolbarRightItems { get; set; } = [.. BoothToolbarCatalog.DefaultRightItems];

    // PPT 与放映
    [JsonPropertyName("ppt.enabled")]
    public bool PptEnabled { get; set; } = true;

    [JsonPropertyName("ppt.linkMode")]
    public PptLinkMode PptLinkMode { get; set; } = PptLinkMode.Auto;

    [JsonPropertyName("ppt.autoEnterPenOnExpand")]
    public bool PptAutoEnterPenOnExpand { get; set; } = true;

    [JsonPropertyName("ppt.autoDockToolbarOnSlideshow")]
    public bool PptAutoDockToolbarOnSlideshow { get; set; } = true;

    [JsonPropertyName("ppt.autoTakeoverNativeAnnotation")]
    public bool PptAutoTakeoverNativeAnnotation { get; set; } = true;

    [JsonPropertyName("ppt.saveInkPerSlide")]
    public bool PptSaveInkPerSlide { get; set; } = true;

    [JsonPropertyName("ppt.onSlideshowEndInkAction")]
    public PptEndInkAction PptOnSlideshowEndInkAction { get; set; } = PptEndInkAction.ClearSilently;

    [JsonPropertyName("ppt.showBottomFlipButtons")]
    public bool PptShowBottomFlipButtons { get; set; } = true;

    [JsonPropertyName("ppt.showMiddleFlipButtons")]
    public bool PptShowMiddleFlipButtons { get; set; } = true;

    [JsonPropertyName("ppt.showLeftBottomBar")]
    public bool PptShowLeftBottomBar { get; set; } = true;

    [JsonPropertyName("ppt.showRightBottomBar")]
    public bool PptShowRightBottomBar { get; set; } = true;

    [JsonPropertyName("ppt.showLeftSideBar")]
    public bool PptShowLeftSideBar { get; set; } = true;

    [JsonPropertyName("ppt.showRightSideBar")]
    public bool PptShowRightSideBar { get; set; } = true;

    [JsonPropertyName("ppt.navBarShowPageNumber")]
    public bool PptNavBarShowPageNumber { get; set; } = true;

    [JsonPropertyName("ppt.navBarDarkBackground")]
    public bool PptNavBarDarkBackground { get; set; }

    [JsonPropertyName("ppt.navBarLongPressContinuousFlip")]
    public bool PptNavBarLongPressContinuousFlip { get; set; } = true;

    [JsonPropertyName("ppt.showSlideshowEntryToast")]
    public bool PptShowSlideshowEntryToast { get; set; } = true;

    [JsonPropertyName("ppt.rememberLastPage")]
    public bool PptRememberLastPage { get; set; } = true;

    [JsonPropertyName("ppt.leftSideOffsetY")]
    public double PptLeftSideOffsetY { get; set; }

    [JsonPropertyName("ppt.rightSideOffsetY")]
    public double PptRightSideOffsetY { get; set; }

    [JsonPropertyName("ppt.flipButtonsScale")]
    public double PptFlipButtonsScale { get; set; } = 1.0;

    [JsonPropertyName("ppt.flipButtonsUnifiedScale")]
    public bool PptFlipButtonsUnifiedScale { get; set; } = true;

    [JsonPropertyName("ppt.flipButtonsOpacity")]
    public double PptFlipButtonsOpacity { get; set; } = 0.85;

    [JsonPropertyName("ppt.flipButtonsIdleFade")]
    public bool PptFlipButtonsIdleFade { get; set; } = true;

    [JsonPropertyName("ppt.flipButtonsRememberPos")]
    public bool PptFlipButtonsRememberPos { get; set; } = true;

    [JsonPropertyName("ppt.longPressFlipJumpPage")]
    public bool PptLongPressFlipJumpPage { get; set; } = true;

    [JsonPropertyName("ppt.touchSwipeFlipEnabled")]
    public bool PptTouchSwipeFlipEnabled { get; set; }

    // FRandom 点名与计时
    [JsonPropertyName("frandom.defaultRosterId")]
    public string? FRandomDefaultRosterId { get; set; } = "default";

    [JsonPropertyName("frandom.defaultLotteryId")]
    public string? FRandomDefaultLotteryId { get; set; } = "default";

    [JsonPropertyName("frandom.linkage.followHostSubject")]
    public bool FRandomFollowHostSubject { get; set; } = true;

    [JsonPropertyName("frandom.batchAvatarEnabled")]
    public bool FRandomBatchAvatarEnabled { get; set; } = true;

    [JsonPropertyName("frandom.randomAlgorithm")]
    public FRandomAlgorithm FRandomAlgorithm { get; set; } = FRandomAlgorithm.FairWeighted;

    [JsonPropertyName("frandom.fairness.firstRoundFullCover")]
    public bool FRandomFirstRoundFullCover { get; set; } = true;

    [JsonPropertyName("frandom.fairness.maxLeadTiers")]
    public int FRandomMaxLeadTiers { get; set; } = 2;

    [JsonPropertyName("frandom.fairness.cooldownRounds")]
    public int FRandomCooldownRounds { get; set; } = 1;

    [JsonPropertyName("frandom.repeatPolicy")]
    public FRandomRepeatPolicy FRandomRepeatPolicy { get; set; } = FRandomRepeatPolicy.NoRepeatUntilExhausted;

    [JsonPropertyName("frandom.quickPickDebounceMs")]
    public int FRandomQuickPickDebounceMs { get; set; } = 800;

    [JsonPropertyName("frandom.longPressSlideQuickPick")]
    public bool FRandomLongPressSlideQuickPick { get; set; } = true;

    [JsonPropertyName("frandom.quickPickCountPresets")]
    public List<int> FRandomQuickPickCountPresets { get; set; } = [1, 2, 3, 4, 5, 6];

    [JsonPropertyName("frandom.standaloneFloatWindow")]
    public bool FRandomStandaloneFloatWindow { get; set; }

    [JsonPropertyName("frandom.standaloneFloatButtons")]
    public List<string> FRandomStandaloneFloatButtons { get; set; } = ["quickPick", "rollCall", "timer"];

    [JsonPropertyName("frandom.standaloneFloatOpacity")]
    public double FRandomStandaloneFloatOpacity { get; set; } = 0.85;

    [JsonPropertyName("frandom.simpleModeEnabled")]
    public bool FRandomSimpleModeEnabled { get; set; }

    [JsonPropertyName("frandom.ui.controlPanelOnLeft")]
    public bool FRandomControlPanelOnLeft { get; set; }

    [JsonPropertyName("frandom.ui.resultFontSize")]
    public int FRandomResultFontSize { get; set; } = 44;

    [JsonPropertyName("frandom.ui.resultCardStyle")]
    public bool FRandomResultCardStyle { get; set; }

    [JsonPropertyName("frandom.ui.showStudentTags")]
    public bool FRandomShowStudentTags { get; set; }

    [JsonPropertyName("frandom.ui.showStudentWeight")]
    public bool FRandomShowStudentWeight { get; set; }

    [JsonPropertyName("frandom.ui.mainWindowTopmost")]
    public bool FRandomMainWindowTopmost { get; set; }

    [JsonPropertyName("frandom.ui.showResetButton")]
    public bool FRandomShowResetButton { get; set; } = true;

    [JsonPropertyName("frandom.ui.showRemainingButton")]
    public bool FRandomShowRemainingButton { get; set; } = true;

    [JsonPropertyName("frandom.ui.showCountSummary")]
    public bool FRandomShowCountSummary { get; set; } = true;

    [JsonPropertyName("frandom.ui.animationMode")]
    public int FRandomAnimationMode { get; set; }

    [JsonPropertyName("frandom.ui.animationStyle")]
    public int FRandomAnimationStyle { get; set; }

    [JsonPropertyName("frandom.ui.showIdInStage")]
    public bool FRandomShowIdInStage { get; set; } = true;

    [JsonPropertyName("frandom.ui.fullscreenOnMainWindow")]
    public bool FRandomFullscreenOnMainWindow { get; set; }

    [JsonPropertyName("frandom.number.rangeMin")]
    public int FRandomNumberRangeMin { get; set; } = 1;

    [JsonPropertyName("frandom.number.rangeMax")]
    public int FRandomNumberRangeMax { get; set; } = 50;

    [JsonPropertyName("frandom.linkage.drawPolicyInBreak")]
    public BreakDrawPolicy FRandomDrawPolicyInBreak { get; set; } = BreakDrawPolicy.Allow;

    [JsonPropertyName("frandom.timer.syncHostTime")]
    public bool FRandomTimerSyncHostTime { get; set; } = true;

    [JsonPropertyName("frandom.timer.miniWindowOpacity")]
    public double FRandomTimerMiniWindowOpacity { get; set; } = 0.85;

    [JsonPropertyName("frandom.timer.quickPresetsSec")]
    public List<int> FRandomTimerQuickPresetsSec { get; set; } = [60, 180, 300, 600, 900, 2700];

    [JsonPropertyName("frandom.timer.endSoundEnabled")]
    public bool FRandomTimerEndSoundEnabled { get; set; } = true;

    [JsonPropertyName("frandom.timer.endSpeakEnabled")]
    public bool FRandomTimerEndSpeakEnabled { get; set; } = true;

    [JsonPropertyName("frandom.timer.pushEndToHostIsland")]
    public bool FRandomTimerPushEndToHostIsland { get; set; } = true;

    [JsonPropertyName("frandom.timer.stopwatchShowMs")]
    public bool FRandomTimerStopwatchShowMs { get; set; } = true;

    [JsonPropertyName("frandom.result.displayMode")]
    public FRandomResultDisplayMode FRandomResultDisplayMode { get; set; } = FRandomResultDisplayMode.FloatingCard;

    [JsonPropertyName("frandom.result.cardPosition")]
    public ScreenNineGridPosition FRandomResultCardPosition { get; set; } = ScreenNineGridPosition.TopCenter;

    [JsonPropertyName("frandom.result.cardScale")]
    public double FRandomResultCardScale { get; set; } = 1.0;

    [JsonPropertyName("frandom.result.showMetaTags")]
    public StudentMetaTagFlags FRandomResultShowMetaTags { get; set; } =
        StudentMetaTagFlags.StudentId | StudentMetaTagFlags.Group;

    [JsonPropertyName("frandom.result.autoCloseSec")]
    public int FRandomResultAutoCloseSec { get; set; } = 6;

    [JsonPropertyName("frandom.result.fullscreenBgStyle")]
    public FullscreenBackgroundStyle FRandomResultFullscreenBgStyle { get; set; } = FullscreenBackgroundStyle.ThemeBlur;

    [JsonPropertyName("frandom.result.fullscreenRollMs")]
    public int FRandomResultFullscreenRollMs { get; set; } = 1800;

    [JsonPropertyName("frandom.result.pushToHostIsland")]
    public bool FRandomResultPushToHostIsland { get; set; }

    [JsonPropertyName("frandom.voice.enabled")]
    public bool FRandomVoiceEnabled { get; set; } = true;

    [JsonPropertyName("frandom.voice.preferHostSpeech")]
    public bool FRandomVoicePreferHostSpeech { get; set; } = true;

    [JsonPropertyName("frandom.voice.localVoiceName")]
    public string? FRandomVoiceLocalVoiceName { get; set; }

    [JsonPropertyName("frandom.voice.localVoiceRate")]
    public double FRandomVoiceLocalVoiceRate { get; set; } = 1.0;

    [JsonPropertyName("frandom.voice.localVoiceVolume")]
    public int FRandomVoiceLocalVoiceVolume { get; set; } = 100;

    [JsonPropertyName("frandom.voice.textLibraryEnabled")]
    public bool FRandomVoiceTextLibraryEnabled { get; set; } = true;

    [JsonPropertyName("frandom.audio.bgmEnabled")]
    public bool FRandomAudioBgmEnabled { get; set; }

    [JsonPropertyName("frandom.audio.bgmPath")]
    public string? FRandomAudioBgmPath { get; set; }

    [JsonPropertyName("frandom.audio.bgmVolume")]
    public int FRandomAudioBgmVolume { get; set; } = 60;

    [JsonPropertyName("frandom.audio.revealSfxEnabled")]
    public bool FRandomAudioRevealSfxEnabled { get; set; } = true;

    [JsonPropertyName("frandom.audio.revealSfxPath")]
    public string? FRandomAudioRevealSfxPath { get; set; }

    [JsonPropertyName("frandom.audio.revealSfxVolume")]
    public int FRandomAudioRevealSfxVolume { get; set; } = 80;

    [JsonPropertyName("frandom.history.retentionDays")]
    public int FRandomHistoryRetentionDays { get; set; } = 180;

    [JsonPropertyName("frandom.verification.proofPlayback")]
    public bool FRandomProofPlaybackEnabled { get; set; } = true;

    [JsonPropertyName("frandom.verification.witnessMode")]
    public int FRandomVerificationWitnessMode { get; set; }

    [JsonPropertyName("frandom.verification.customNotaryUrl")]
    public string? FRandomVerificationCustomNotaryUrl { get; set; }

    [JsonPropertyName("frandom.verification.fallbackToLocal")]
    public bool FRandomVerificationFallbackToLocal { get; set; } = true;

    [JsonPropertyName("frandom.orchestration.enabled")]
    public bool FRandomOrchestrationEnabled { get; set; }

    [JsonPropertyName("frandom.orchestration.followHostCourse")]
    public bool FRandomOrchestrationFollowHostCourse { get; set; }

    [JsonPropertyName("frandom.orchestration.markHistory")]
    public bool FRandomOrchestrationMarkHistory { get; set; }

    // 窗口与协同
    [JsonPropertyName("linkage.fabricBusEnabled")]
    public bool FabricBusEnabled { get; set; } = true;

    [JsonPropertyName("linkage.allowHostConfigControl")]
    public bool AllowHostConfigControl { get; set; } = true;

    [JsonPropertyName("linkage.allowHostAutomation")]
    public bool AllowHostAutomation { get; set; } = true;

    [JsonPropertyName("linkage.notificationRouteMode")]
    public NotificationRouteMode NotificationRouteMode { get; set; } = NotificationRouteMode.AutoPreferHost;

    [JsonPropertyName("linkage.notificationToastPlacement")]
    public NotificationToastPlacement NotificationToastPlacement { get; set; } = NotificationToastPlacement.Smart;

    [JsonPropertyName("window.zOrderPolicy")]
    public SuiteIslandOverlayPolicy ZOrderPolicy { get; set; } = SuiteIslandOverlayPolicy.AlwaysOnTop;

    [JsonPropertyName("window.autoCollapse.onDraw")]
    public ToolbarAutoCollapseMode AutoCollapseOnDraw { get; set; } = ToolbarAutoCollapseMode.Off;

    [JsonPropertyName("window.autoCollapse.onErase")]
    public ToolbarAutoCollapseMode AutoCollapseOnErase { get; set; } = ToolbarAutoCollapseMode.Off;

    [JsonPropertyName("window.autoCollapse.onDrag")]
    public ToolbarAutoCollapseMode AutoCollapseOnDrag { get; set; } = ToolbarAutoCollapseMode.Off;

    [JsonPropertyName("window.autoCollapse.onOutsideClick")]
    public ToolbarAutoCollapseMode AutoCollapseOnOutsideClick { get; set; } = ToolbarAutoCollapseMode.Off;

    [JsonPropertyName("window.superTopUiAccess")]
    public bool SuperTopUiAccess { get; set; }

    [JsonPropertyName("window.drawpadBlocker.enabled")]
    public bool DrawpadBlockerEnabled { get; set; }

    [JsonPropertyName("window.drawpadBlocker.targets")]
    public List<string> DrawpadBlockerTargets { get; set; } = ["SeewoFloating"];

    [JsonPropertyName("window.targetMonitorId")]
    public string TargetMonitorId { get; set; } = "Primary";

    [JsonPropertyName("window.overrideDiagonalInches")]
    public double? OverrideDiagonalInches { get; set; }

    // 账户与本地终端资料
    [JsonPropertyName("account.mode")]
    public string AccountMode { get; set; } = "local";

    [JsonPropertyName("account.uid")]
    public string AccountUid { get; set; } = string.Empty;

    [JsonPropertyName("account.username")]
    public string AccountUsername { get; set; } = "本地教室终端";

    [JsonPropertyName("account.signature")]
    public string AccountSignature { get; set; } = string.Empty;

    [JsonPropertyName("account.avatarPath")]
    public string AccountAvatarPath { get; set; } = string.Empty;

    // 快捷键
    [JsonPropertyName("hotkeys.globalEnabled")]
    public bool HotkeysGlobalEnabled { get; set; } = true;

    [JsonPropertyName("hotkeys.toggleAnnotation")]
    public string HotkeyToggleAnnotation { get; set; } = "Ctrl+Alt+X";

    [JsonPropertyName("hotkeys.openWhiteboard")]
    public string HotkeyOpenWhiteboard { get; set; } = "Ctrl+Alt+W";

    [JsonPropertyName("hotkeys.openBooth")]
    public string HotkeyOpenBooth { get; set; } = "Ctrl+Alt+B";

    [JsonPropertyName("hotkeys.frandomQuickPick")]
    public string HotkeyFRandomQuickPick { get; set; } = "Ctrl+Alt+R";

    [JsonPropertyName("hotkeys.freezeScreen")]
    public string HotkeyFreezeScreen { get; set; } = "Ctrl+Alt+F";

    [JsonPropertyName("hotkeys.captureScreenshot")]
    public string HotkeyCaptureScreenshot { get; set; } = "Ctrl+Alt+S";

    [JsonPropertyName("hotkeys.undo")]
    public string HotkeyUndo { get; set; } = "Ctrl+Z";

    [JsonPropertyName("hotkeys.redo")]
    public string HotkeyRedo { get; set; } = "Ctrl+Y";

    [JsonPropertyName("hotkeys.clear")]
    public string HotkeyClear { get; set; } = "Ctrl+Delete";

    // 性能
    [JsonPropertyName("performance.uiFps")]
    public int PerformanceUiFps { get; set; } = 60;

    [JsonPropertyName("performance.canvasFps")]
    public int PerformanceCanvasFps { get; set; } = 120;

    [JsonPropertyName("performance.renderBackend")]
    public RenderBackendPreference PerformanceRenderBackend { get; set; } = RenderBackendPreference.Auto;

    [JsonPropertyName("performance.idleTextureReleaseSec")]
    public int PerformanceIdleTextureReleaseSec { get; set; } = 60;

    // 日志与配置
    [JsonPropertyName("logs.minLevel")]
    public DiagnosticLogLevel LogsMinLevel { get; set; } = DiagnosticLogLevel.Information;

    [JsonPropertyName("logs.retentionDays")]
    public int LogsRetentionDays { get; set; } = 14;

    [JsonPropertyName("telemetry.sentryEnabled")]
    public bool TelemetrySentryEnabled { get; set; } = true;

    [JsonPropertyName("backup.includeInHostWebDav")]
    public bool BackupIncludeInHostWebDav { get; set; } = true;

    public static JsonSerializerOptions SerializerOptions { get; } = CreateSerializerOptions();

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        var opts = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };
        opts.Converters.Add(new JsonStringEnumConverter());
        return opts;
    }

    public InkGlideSettings Clone()
    {
        var json = JsonSerializer.Serialize(this, SerializerOptions);
        return JsonSerializer.Deserialize<InkGlideSettings>(json, SerializerOptions) ?? new InkGlideSettings();
    }

    /// <summary>
    /// 规范化集合字段与边界值，避免外部配置或老版本文件引入越界参数。
    /// </summary>
    public void Normalize(string defaultBoardsDir)
    {
        if (string.IsNullOrWhiteSpace(BoardsRootDir))
        {
            BoardsRootDir = defaultBoardsDir;
        }

        ToolbarScale = ClampFinite(ToolbarScale, 0.75, 1.80, 1.10);
        ToolbarOpacity = ClampFinite(ToolbarOpacity, 0.50, 1.00, 0.94);
        RadialBallSizeDip = Math.Clamp(RadialBallSizeDip, 44, 80);
        RadialRingRadiusDip = Math.Clamp(RadialRingRadiusDip, 84, 148);
        RadialIdleOpacity = ClampFinite(RadialIdleOpacity, 0.35, 1.00, 0.78);
        if (RadialSlots is null || RadialSlots.Count < 6 || RadialSlots.Count > 8)
        {
            RadialSlots = [.. DefaultRadialSlots];
        }

        ToolbarVisibleTools = ToolbarComponentCatalog.NormalizeLayout(ToolbarVisibleTools);
        ToolbarProfiles ??= new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(ToolbarActiveProfile))
        {
            ToolbarActiveProfile = ToolbarComponentCatalog.DefaultProfileName;
        }

        if (ToolbarProfiles.Count == 0)
        {
            ToolbarProfiles[ToolbarComponentCatalog.DefaultProfileName] = [.. ToolbarVisibleTools];
        }

        if (!ToolbarProfiles.ContainsKey(ToolbarActiveProfile))
        {
            ToolbarProfiles[ToolbarActiveProfile] = [.. ToolbarVisibleTools];
        }
        else
        {
            ToolbarProfiles[ToolbarActiveProfile] = ToolbarComponentCatalog.NormalizeLayout(ToolbarProfiles[ToolbarActiveProfile]);
            ToolbarVisibleTools = [.. ToolbarProfiles[ToolbarActiveProfile]];
        }

        BoothToolbarLeftItems = BoothToolbarCatalog.NormalizeZone(BoothToolbarLeftItems, BoothToolbarCatalog.DefaultLeftItems, allowEmpty: true);
        BoothToolbarCenterItems = BoothToolbarCatalog.NormalizeZone(BoothToolbarCenterItems, BoothToolbarCatalog.DefaultCenterItems, allowEmpty: false);
        BoothToolbarRightItems = BoothToolbarCatalog.NormalizeZone(BoothToolbarRightItems, BoothToolbarCatalog.DefaultRightItems, allowEmpty: true);

        if (CustomColorPalette is null || CustomColorPalette.Count < 4)
        {
            CustomColorPalette = [.. DefaultColorPalette];
        }

        if (DashboardCardIds is null)
        {
            DashboardCardIds = [.. DefaultDashboardCardIds];
        }
        else
        {
            var validSet = DefaultDashboardCardIds.ToHashSet(StringComparer.Ordinal);
            DashboardCardIds = DashboardCardIds
                .Where(id => !string.IsNullOrWhiteSpace(id) && validSet.Contains(id))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        PalmAreaThresholdMm2 = ClampFinite(PalmAreaThresholdMm2, 150.0, 1500.0, 420.0);
        TwoFingerPanZoom = TwoFingerTranslateEnabled || TwoFingerZoomEnabled || TwoFingerRotateEnabled;
        ShapeHoldDelayMs = Math.Clamp(ShapeHoldDelayMs, 200, 800);
        PerformanceIdleTextureReleaseSec = Math.Clamp(PerformanceIdleTextureReleaseSec, 0, 300);
        LogsRetentionDays = Math.Clamp(LogsRetentionDays, 3, 60);
        FRandomResultFontSize = Math.Clamp(FRandomResultFontSize, 24, 96);
        FRandomAnimationMode = Math.Clamp(FRandomAnimationMode, 0, 2);
        FRandomAnimationStyle = Math.Clamp(FRandomAnimationStyle, 0, 3);
        FRandomNumberRangeMin = Math.Clamp(FRandomNumberRangeMin, 0, 99999);
        FRandomNumberRangeMax = Math.Clamp(FRandomNumberRangeMax, Math.Max(FRandomNumberRangeMin + 1, 1), 100000);

        AccountMode = string.Equals(AccountMode, "cloud", StringComparison.OrdinalIgnoreCase) ? "cloud" : "local";
        if (string.IsNullOrWhiteSpace(AccountUid))
        {
            AccountUid = GenerateDefaultAccountUid();
        }
        else
        {
            var trimmedUid = AccountUid.Trim();
            AccountUid = trimmedUid.Length > 24 ? trimmedUid[..24] : trimmedUid;
        }

        if (string.IsNullOrWhiteSpace(AccountUsername))
        {
            AccountUsername = "本地教室终端";
        }
        else
        {
            var trimmedName = AccountUsername.Trim();
            AccountUsername = trimmedName.Length > 24 ? trimmedName[..24] : trimmedName;
        }

        AccountSignature = (AccountSignature ?? string.Empty).Trim();
        if (AccountSignature.Length > 48)
        {
            AccountSignature = AccountSignature[..48];
        }

        AccountAvatarPath = (AccountAvatarPath ?? string.Empty).Trim();
    }

    private static double ClampFinite(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    public static string GenerateDefaultAccountUid() =>
        $"10{Random.Shared.Next(100000, 999999)}";
}
