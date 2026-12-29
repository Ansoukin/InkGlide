using ClassIsland.Suite.Protocol.Models;

namespace InkGlide.Core.Suite;

/// <summary>
/// InkGlide 向 Fabric Bus 声明的权威套件身份、能力清单、事件 ID、状态键与联合备份白名单。
/// </summary>
public static class InkGlideCapabilitiesCatalog
{
    public const string AppId = "inkglide";
    public const string DisplayName = "InkGlide";
    public const string AppVersion = "1.0.0.0";

    // 权威能力 ID（action.invoke / ProvidedCapabilities）
    public const string CapCanvasSaveAndClear = "inkglide.canvas.saveAndClear";
    public const string CapToolbarSetMode = "inkglide.toolbar.setMode";
    public const string CapToolbarSetFolded = "inkglide.toolbar.setFolded";
    public const string CapBoothToggle = "inkglide.booth.toggle";
    public const string CapFRandomPick = "inkglide.frandom.pick";
    public const string CapFRandomPickAlias = "rollcall.pick";
    public const string CapFRandomLottery = "inkglide.frandom.lottery";
    public const string CapFRandomSwitchProfile = "inkglide.frandom.switchProfile";
    public const string CapTimerStart = "inkglide.timer.start";
    public const string CapPalmCalibrate = "inkglide.palm.calibrate";

    // 权威事件 ID（automation.emitEvent · 统一小写点分三段式）
    public const string EventPptEntered = "inkglide.ppt.slideshow.entered";
    public const string EventPptExited = "inkglide.ppt.slideshow.exited";
    public const string EventWhiteboardEntered = "inkglide.whiteboard.entered";
    public const string EventWhiteboardExited = "inkglide.whiteboard.exited";
    public const string EventBoothEntered = "inkglide.booth.entered";
    public const string EventBoothExited = "inkglide.booth.exited";
    public const string EventFRandomPicked = "inkglide.frandom.picked";
    public const string EventTimerFinished = "inkglide.timer.finished";

    // 权威状态键（automation.reportState）
    public const string StateMode = "inkglide.mode";
    public const string StatePptSlideshowActive = "inkglide.ppt.isSlideshowActive";
    public const string StateFRandomOpen = "inkglide.frandom.isOpen";

    /// <summary>
    /// ClassFabric WebDAV 联合备份纳入的轻量白名单（严格排除庞大板书与展台临时照片）。
    /// </summary>
    public static IReadOnlyList<string> BackupIncludePatterns { get; } =
    [
        "settings.json",
        "toolbar-layout.json",
        "rosters/**",
        "lotteries/**",
        "frandom/history/**",
        "frandom/text-libraries/**",
        "frandom/orchestration/**"
    ];

    public static IReadOnlyDictionary<string, string> QuickLaunchArgs { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CapToolbarSetMode] = "--whiteboard",
            [CapBoothToggle] = "--booth",
            [CapFRandomPick] = "--quick-pick --count {count}",
            [CapFRandomPickAlias] = "--quick-pick --count {count}",
            [CapPalmCalibrate] = "--open-settings ink"
        };

    public static IReadOnlyList<SuiteCapabilityDescriptor> BuildCapabilities() =>
    [
        CreateCap(CapCanvasSaveAndClear, "保存当前批注并清屏", "Save and clear annotations", supportsRevert: false, supportsColdLaunch: false),
        CreateCap(CapToolbarSetMode, "切换批注、白板、展台或主栏形态", "Switch InkGlide mode or toolbar style", supportsRevert: true, supportsColdLaunch: true),
        CreateCap(CapToolbarSetFolded, "展开或收纳桌面悬浮栏", "Expand or fold floating toolbar", supportsRevert: true, supportsColdLaunch: false),
        CreateCap(CapBoothToggle, "一键直开或退出视频展台", "Toggle video booth directly", supportsRevert: true, supportsColdLaunch: true),
        CreateCap(CapFRandomPick, "执行课堂随机点名或闪抽", "Run FRandom roll call or quick pick", supportsRevert: false, supportsColdLaunch: true),
        CreateCap(CapFRandomPickAlias, "执行随机点名（兼容别名）", "Run roll call (compat alias)", supportsRevert: false, supportsColdLaunch: true),
        CreateCap(CapFRandomLottery, "执行指定奖池课堂抽奖", "Run FRandom lottery draw", supportsRevert: false, supportsColdLaunch: false),
        CreateCap(CapFRandomSwitchProfile, "切换指定班级名单或编排方案", "Switch FRandom roster or profile", supportsRevert: true, supportsColdLaunch: false),
        CreateCap(CapTimerStart, "启动三合一课堂计时器", "Start classroom timer", supportsRevert: false, supportsColdLaunch: false),
        CreateCap(CapPalmCalibrate, "打开物理尺寸手掌擦校准面板", "Open physical palm eraser calibration", supportsRevert: false, supportsColdLaunch: true)
    ];

    private static SuiteCapabilityDescriptor CreateCap(
        string id,
        string zhHans,
        string en,
        bool supportsRevert,
        bool supportsColdLaunch) =>
        new(
            Id: id,
            Kind: "action",
            Risk: SuiteCapabilityRisk.InvokeUi,
            SupportsRevert: supportsRevert,
            SupportsColdLaunch: supportsColdLaunch,
            LocalizedTitle: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["zh-Hans"] = zhHans,
                ["en"] = en
            });
}
