namespace InkGlide.Core.Models;

public enum AutoStartMode
{
    Disabled = 0,
    SelfAutoStart = 1,
    FollowHost = 2,
    FollowHostOrSelf = 3
}

public enum StartupVisualState
{
    Expanded = 0,
    Folded = 1,
    TrayOnly = 2
}

public enum SecurityAuthProvider
{
    Disabled = 0,
    LocalPassword = 1,
    HostAuthVerify = 2,
    AutoHostOrLocal = 3
}

[Flags]
public enum SecurityProtectScope
{
    None = 0,
    ExitApp = 1 << 0,
    OpenSettings = 1 << 1,
    ResetConfig = 1 << 2,
    ModifyRoster = 1 << 3,
    ClearHistory = 1 << 4,
    Orchestration = 1 << 5
}

public enum ToolbarMode
{
    ClassicBar = 0,
    RadialBall = 1
}

public enum ToolbarPlacement
{
    BottomCenter = 0,
    BottomLeft = 1,
    BottomRight = 2,
    FloatingFree = 3
}

public enum ToolbarFoldStyle
{
    ClearCapsule = 0,
    DualSideEdge = 1,
    EdgeMinimal = 2
}

public enum ExitButtonLayout
{
    BothBottomLeftAndCenter = 0,
    CenterOnly = 1,
    BottomLeftOnly = 2
}

public enum RadialEdgeSnapMode
{
    Free = 0,
    SnapFull = 1,
    SnapHalfPeek = 2
}

public enum RadialEdgeExpandPolicy
{
    ShiftInsideFullRing = 0,
    HalfFanArc = 1
}

public enum AppThemeMode
{
    FollowSystem = 0,
    Light = 1,
    Dark = 2
}

public enum WhiteboardBackgroundPreset
{
    ClassicChalkGreen = 0,
    PureWhite = 1,
    WarmEyeCare = 2,
    DeepDark = 3
}

public enum WhiteboardGridPreset
{
    None = 0,
    Dots = 1,
    Grid = 2,
    EnglishFourLine = 3,
    TianZiGe = 4
}

public enum WindowBackdropStyle
{
    Mica = 0,
    Acrylic = 1,
    Solid = 2
}

public enum DevicePresetKind
{
    ClassroomTouchBoard = 0,
    MinimalClean = 1,
    DesktopTablet = 2
}

public enum PenToolType
{
    HardPen = 0,
    SoftPen = 1,
    Highlighter = 2,
    Laser = 3
}

public enum PressureInputMode
{
    Auto = 0,
    HardwarePressure = 1,
    VelocitySimulated = 2,
    Disabled = 3
}

public enum InkPredictionLevel
{
    Off = 0,
    Conservative = 1,
    Balanced = 2,
    Aggressive = 3
}

public enum EraserToolMode
{
    AreaBlock = 0,
    AreaCircle = 1,
    StrokeErase = 2
}

public enum CursorStyleKind
{
    None = 0,
    Arrow = 1,
    Pen = 2,
    HighlightPen = 3,
    Dot = 4,
    HighlightDot = 5
}

public enum HideDotOnContactMode
{
    Off = 0,
    ScreenPen = 1,
    Tablet = 2,
    Both = 3
}

public enum ShapeSnapMode
{
    HoldToSnap = 0,
    AutoOnLift = 1,
    Off = 2
}

[Flags]
public enum PanInertiaDevices
{
    None = 0,
    Mouse = 1 << 0,
    Touchpad = 1 << 1,
    Touch = 1 << 2,
    Pen = 1 << 3
}

public enum QuickExportFormat
{
    Png = 0,
    Pdf = 1,
    UInk = 2
}

public enum BoothCaptureBackend
{
    Auto = 0,
    WinRtOnly = 1,
    Win32MfDirectShow = 2
}

public enum BoothResolutionPreset
{
    AutoMax = 0,
    Uhd4k30 = 1,
    Fhd1080p30 = 2,
    Hd720p60 = 3
}

public enum BoothScanFilter
{
    Original = 0,
    BrightenDeShadow = 1,
    HighContrastPaper = 2
}

public enum PptLinkMode
{
    Auto = 0,
    RotComOnly = 1,
    WindowFallback = 2
}

public enum PptEndInkAction
{
    ClearSilently = 0,
    AutoSaveUInk = 1,
    PromptUser = 2
}

public enum FRandomAlgorithm
{
    PureCsprng = 0,
    FairWeighted = 1,
    VerifiableChaCha20 = 2
}

public enum FRandomRepeatPolicy
{
    AllowRepeat = 0,
    NoRepeatSession = 1,
    NoRepeatUntilExhausted = 2,
    NoRepeatPersistent = 3
}

public enum BreakDrawPolicy
{
    Allow = 0,
    BlockWithToast = 1,
    RequireAuth = 2
}

public enum FRandomResultDisplayMode
{
    FloatingCard = 0,
    FullscreenGrid = 1,
    FullscreenText = 2,
    InlineOnly = 3
}

public enum ScreenNineGridPosition
{
    TopLeft = 0,
    TopCenter = 1,
    TopRight = 2,
    MiddleLeft = 3,
    MiddleCenter = 4,
    MiddleRight = 5,
    BottomLeft = 6,
    BottomCenter = 7,
    BottomRight = 8
}

[Flags]
public enum StudentMetaTagFlags
{
    None = 0,
    StudentId = 1 << 0,
    Group = 1 << 1,
    Gender = 1 << 2
}

public enum FullscreenBackgroundStyle
{
    ThemeBlur = 0,
    DeepDark = 1,
    CustomImage = 2
}

public enum ToolbarAutoCollapseMode
{
    Off = 0,
    NonBottom = 1,
    Always = 2
}

public enum RenderBackendPreference
{
    Auto = 0,
    ForceGpu = 1,
    SoftwareCompat = 2
}

public enum DiagnosticLogLevel
{
    Warning = 0,
    Information = 1,
    Debug = 2
}

public enum NotificationRouteMode
{
    AutoPreferHost = 0,
    BuiltInOnly = 1,
    Silent = 2
}

public enum NotificationToastPlacement
{
    Smart = 0,
    BottomCenter = 1,
    TopCenter = 2
}
