using ClassIsland.Suite.Ui.Icons;

namespace InkGlide.Desktop.Settings;

/// <summary>
/// 设置中心导航目录、教室场景检索表、页底关联跳转与环形悬浮球工具库的唯一数据源。
/// </summary>
public static class SettingsNavigationCatalog
{
    public sealed record SettingsPageDescriptor(
        string Id,
        string Title,
        string Subtitle,
        string IconGlyph,
        string[] SubTabs,
        string[] RelatedPageIds);

    public sealed record SearchIndexEntry(
        string PageId,
        int SubTabIndex,
        string Title,
        string Description,
        string SettingKey,
        string[] Keywords);

    public sealed record RadialToolDescriptor(
        string ToolId,
        string Label,
        string ShortLabel,
        string Description,
        string IconGlyph);

    public static IReadOnlyList<SettingsPageDescriptor> Pages { get; } =
    [
        new("general", "常规", "语言与启动行为、后台更新、教师安全锁与桌面快捷方式", FluentIcons.OptionsRegular,
            ["基础与更新", "安全与权限", "指示与快捷方式"], ["appearance", "window", "logs"]),
        new("appearance", "外观与悬浮栏", "桌面批注栏形态与按钮编排、环形悬浮球、主题材质与白板默认外观", FluentIcons.ColorRegular,
            ["主栏与形态", "批注栏组件", "主题与白板"], ["ink", "window", "general"]),
        new("ink", "绘制与白板", "书写手感、防断触、手掌黑板擦、智能图形矫正与板书自动保存", FluentIcons.WhiteboardRegular,
            ["书写与笔迹", "触控与橡皮", "图形与画布", "保存与导出"], ["appearance", "ppt", "performance"]),
        new("booth", "视频展台", "高拍仪连接与分辨率、文档扫描增强与展台底栏三区组件编排", FluentIcons.CameraRegular,
            ["展台基础", "底栏组件"], ["appearance", "ink", "hotkeys"]),
        new("ppt", "PPT 与放映", "放映自动识别、批注衔接、逐页板书记忆与双侧翻页按钮", FluentIcons.SlideTextRegular,
            [], ["ink", "appearance", "window"]),
        new("frandom", "课堂点名与计时", "班级名册、公平抽选策略、结果展示与语音播报、计时器与透明校验", FluentIcons.PeopleRegular,
            ["名册与抽选", "结果与播报", "计时与快捷方式", "记录与校验"], ["general", "window", "hotkeys"]),
        new("window", "窗口与协同", "与 ClassFabric 课表联动、窗口防遮挡层级与多屏显示", FluentIcons.PlugConnectedRegular,
            ["ClassFabric 协同", "层叠与显示"], ["appearance", "general", "performance"]),
        new("hotkeys", "快捷键", "批注切换、自由白板、直达展台、课堂闪抽与截屏热键", FluentIcons.KeyboardRegular,
            [], ["booth", "frandom", "ink"]),
        new("performance", "性能", "画布渲染负载监测、帧率上限与老旧设备兼容加速", FluentIcons.GaugeRegular,
            [], ["ink", "window", "logs"]),
        new("logs", "日志与配置", "本地运行日志、隐私遥测开关、云端联合备份与恢复默认", FluentIcons.DocumentRegular,
            ["运行日志", "隐私、备份与重置"], ["general", "about", "window"]),
        new("about", "关于与更新", "版本信息、在线更新日志、开源许可与社区致谢", FluentIcons.InfoRegular,
            [], ["logs", "general"])
    ];

    /// <summary>
    /// 环形悬浮球外圈 6–8 槽位可用工具目录（供设置页圆盘编辑器与悬浮球共用）。
    /// </summary>
    public static IReadOnlyList<RadialToolDescriptor> RadialTools { get; } =
    [
        new("pen", "画笔", "画笔", "切入桌面批注画笔", FluentIcons.EditFilled),
        new("eraser", "橡皮", "橡皮", "面积擦除或整笔擦除", FluentIcons.EraserFilled),
        new("select", "鼠标", "鼠标", "退回鼠标选择与正常操作", FluentIcons.CursorFilled),
        new("clear", "清空", "清空", "一键清空当前屏幕批注", FluentIcons.DeleteFilled),
        new("whiteboard", "自由白板", "白板", "打开全屏多页自由白板", FluentIcons.WhiteboardFilled),
        new("booth", "视频展台", "展台", "一步直达实物视频展台", FluentIcons.CameraFilled),
        new("frandom", "课堂点名", "点名", "打开点名窗或长按滑轨闪抽", FluentIcons.PeopleFilled),
        new("toggleClassicBar", "切换条状栏", "条状栏", "切换回经典条状悬浮栏", FluentIcons.PanelLeftFilled),
        new("undo", "撤销", "撤销", "撤回上一笔或还原手绘", FluentIcons.ArrowUndoFilled),
        new("redo", "重做", "重做", "恢复刚才撤回的笔迹", FluentIcons.ArrowRedoFilled),
        new("lasso", "套索", "套索", "圈选拖动或缩放已有笔迹", FluentIcons.SelectObjectFilled),
        new("shapes", "几何", "几何", "绘制直线、圆、箭头与坐标系", FluentIcons.ShapesFilled),
        new("freeze", "冻结", "冻结", "定格当前画面以便批注", FluentIcons.WeatherSnowflakeFilled),
        new("screenshot", "截屏", "截屏", "框选截屏并复制归档", FluentIcons.ScreenshotFilled),
        new("settings", "设置", "设置", "打开 InkGlide 设置中心", FluentIcons.SettingsFilled)
    ];

    public static RadialToolDescriptor GetRadialTool(string toolId) =>
        RadialTools.FirstOrDefault(t => string.Equals(t.ToolId, toolId, StringComparison.OrdinalIgnoreCase))
        ?? RadialTools[0];

    /// <summary>
    /// 顶部全局搜索索引，覆盖常见教学场景口语关键词，点击直达对应子页。
    /// </summary>
    public static IReadOnlyList<SearchIndexEntry> SearchIndex { get; } =
    [
        new("general", 0, "开机启动与后台更新", "设置随系统或课表自启、上课免打扰更新与板书无损保留", "general.autoStartMode",
            ["开机", "自启", "更新", "静默", "上课", "语言"]),
        new("general", 1, "教师安全锁与本地口令", "保护退出、设置、名册与重置免受课堂误触", "security.authProvider",
            ["密码", "安全锁", "权限", "防误触", "锁定", "口令"]),
        new("general", 2, "桌面快捷方式与状态指示点", "一键创建白板/展台/点名桌面图标，配置角落状态灯", "general.shortcuts",
            ["直达展台", "快捷方式", "桌面图标", "托盘", "指示点", "状态灯"]),
        new("appearance", 0, "桌面主栏形态与悬浮球", "切换经典条状批注栏与环形悬浮球，定制外圈圆盘按钮", "appearance.toolbarMode",
            ["悬浮球", "圆盘", "轮盘", "环形", "贴边", "槽位", "条状栏", "主栏"]),
        new("appearance", 0, "批注栏收纳外观与退出键位置", "高可见胶囊手柄、屏边轻滑唤出，左下角与居中退出兼顾", "appearance.foldStyle",
            ["找不到箭头", "隐藏", "收起", "胶囊", "手柄", "左下角", "退出按钮"]),
        new("appearance", 1, "批注栏按钮组件编排", "自由拖拽排序、增删桌面批注栏按钮并管理多套布局方案", "appearance.toolbarVisibleTools",
            ["批注栏", "组件", "排序", "自定义", "调色盘", "分割线"]),
        new("appearance", 2, "主题外观与自由白板底板", "浅色/深色主题、窗口材质、白板底色底纹及时间名言开关", "appearance.whiteboardDefaultBg",
            ["主题", "深色", "浅色", "白板底色", "田字格", "四线三格", "名言", "时间", "动效"]),
        new("ink", 0, "书写手感与设备预设", "按教室大屏或数位板一键套用笔迹平滑、低延迟预测与荧光笔设置", "ink.devicePreset",
            ["画笔", "平滑", "流畅", "延迟", "荧光笔", "预设"]),
        new("ink", 1, "大屏防断触与物理手掌擦", "自动接续短时断线，按真实手掌面积识别黑板擦", "ink.palmAreaThresholdMm2",
            ["断线", "红外框", "断触", "接续", "黑板擦", "手掌擦", "误触", "橡皮"]),
        new("ink", 2, "智能图形矫正与清屏留图", "默认笔尾停顿触发拉直圆矩，首次撤回还原原始手绘，清屏不删图", "ink.shapeSnapMode",
            ["细胞变圆", "误触图形", "拉直", "停顿", "图形矫正", "两段撤回", "清屏不删图", "惯性"]),
        new("ink", 3, "板书自动保存与导出格式", "定时增量保存防断电丢失，设置快速导出默认格式", "ink.autoSaveEnabled",
            ["保存", "导出", "pdf", "png", "崩溃恢复", "板书"]),
        new("booth", 0, "视频展台采集与分辨率", "切换采集方式、管理记忆的原生分辨率/帧率、扫描滤镜与透视矫正", "booth.captureBackend",
            ["展台", "摄像头", "高拍仪", "分辨率", "帧率", "透视", "去阴影", "拍照"]),
        new("booth", 1, "视频展台底栏组件编排", "自定义展台底部左、中、右三区按钮排列与胶囊分组", "booth.toolbarLayout",
            ["展台底栏", "展台按钮", "展台组件", "底栏自定义"]),
        new("ppt", 0, "PPT / WPS 放映联动与翻页按钮", "自动感知放映、点开批注即写、逐页保留墨迹与双侧翻页控件", "ppt.autoEnterPenOnExpand",
            ["误翻页", "自动画笔", "点批注直接写", "wps", "ppt", "翻页", "联动"]),
        new("frandom", 0, "班级名册与公平抽选策略", "编辑默认班级名单、学科自动切换、保底全覆盖与防连抽冷却", "frandom.randomAlgorithm",
            ["点名", "名单", "公平", "权重", "课间", "头像", "名册"]),
        new("frandom", 1, "抽选结果展示与语音播报", "悬浮结果卡、全屏动画揭晓、课表岛条同步与语音朗读", "frandom.result.displayMode",
            ["悬浮卡", "全屏", "语音", "播报", "音效", "岛条"]),
        new("frandom", 2, "课堂计时器与长按闪抽", "校时时钟、倒计时提醒、秒表毫秒、主栏长按滑轨闪抽与精简模式", "frandom.timer.syncHostTime",
            ["计时器", "倒计时", "秒表", "时钟", "闪抽", "滑轨", "精简模式"]),
        new("frandom", 3, "抽选历史与透明校验", "历史留存天数、公平校验凭证与受控演示编排开关", "frandom.verification.proofPlayback",
            ["历史", "证明", "校验", "编排", "透明"]),
        new("window", 0, "ClassFabric 课表协同", "查看实时联机状态，管理中央控制与课表自动化联动权限", "linkage.fabricBusEnabled",
            ["协同", "联机", "classfabric", "课表", "自动化"]),
        new("window", 1, "窗口防遮挡与多屏显示", "设置课表岛条层叠关系、书写自动收起、第三方画板兼容与目标屏幕", "window.zOrderPolicy",
            ["防遮挡", "吞岛条", "挡课表", "置顶", "拦截", "显示器", "多屏"]),
        new("hotkeys", 0, "全局快捷键配置", "自定义批注、白板、展台、闪抽、冻结与截屏快捷键", "hotkeys.openBooth",
            ["快捷键", "热键", "冻结", "截屏"]),
        new("performance", 0, "渲染性能与帧率控制", "实时查看渲染负载，分别设置界面帧率、画布帧率与兼容加速", "performance.canvasFps",
            ["卡顿", "帧率", "核显", "掉帧", "fps", "gpu", "显存"]),
        new("logs", 0, "本地运行日志", "选择日志记录详略级别、保留天数并快速打开日志目录", "logs.minLevel",
            ["日志", "排错", "目录"]),
        new("logs", 1, "隐私报告、联合备份与重置", "控制匿名崩溃报告、WebDAV 联合备份、重开引导或恢复出厂设置", "telemetry.sentryEnabled",
            ["隐私", "崩溃", "备份", "webdav", "重置", "恢复默认", "引导"]),
        new("about", 0, "版本与在线更新日志", "查看当前版本、在线拉取最新更新日志与开源致谢", "about.version",
            ["关于", "版本", "更新日志", "开源", "致谢"])
    ];

    public static IReadOnlyList<SearchIndexEntry> Search(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var normalized = query.Trim();
        return SearchIndex
            .Where(entry =>
                entry.Title.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                entry.Description.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                entry.Keywords.Any(k => k.Contains(normalized, StringComparison.OrdinalIgnoreCase)))
            .Take(8)
            .ToArray();
    }
}
