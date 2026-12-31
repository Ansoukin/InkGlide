using ClassIsland.Suite.Ui.Icons;

namespace InkGlide.Desktop.Settings;

/// <summary>
/// 设置中心导航目录、二级钻入路由映射、全局检索表与环形悬浮球工具库。
/// </summary>
public static class SettingsNavigationCatalog
{
    public sealed record SettingsPageDescriptor(
        string Id,
        string Title,
        string Subtitle,
        string IconGlyph,
        string[] RelatedPageIds);

    public sealed record SearchIndexEntry(
        string PageId,
        string? SubPageId,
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
        new("overview", "首页", "可自定义课堂态势仪表盘与高频功能快捷入口", FluentIcons.HomeRegular,
            []),
        new("statistics", "课堂统计", "按日、周、月与课表课程统计本机授课活跃度与画布性能", FluentIcons.DataPieRegular,
            ["system", "window"]),
        new("appearance", "外观与悬浮栏", "桌面主栏形态与组件编排、环形悬浮球、主题材质与白板默认外观", FluentIcons.ColorRegular,
            ["ink", "window", "system"]),
        new("ink", "绘制与白板", "书写手感、红外大屏防断触、手掌黑板擦、智能图形矫正与板书保存", FluentIcons.WhiteboardRegular,
            ["appearance", "ppt", "system"]),
        new("ppt", "PPT 与放映", "放映自动识别、批注衔接、逐页板书记忆与四方位翻页条", FluentIcons.SlideTextRegular,
            ["ink", "appearance", "window"]),
        new("booth", "视频展台", "高拍仪采集方式、记忆分辨率、试卷扫描增强与展台底栏编排", FluentIcons.CameraRegular,
            ["appearance", "ink", "tools"]),
        new("tools", "课堂工具与快捷键", "FRandom 独立设置中心入口、课堂计时器与全局教学快捷键", FluentIcons.AppsRegular,
            ["window", "booth", "system"]),
        new("window", "协同与窗口", "ClassFabric 课表协同权限、提醒投放通道、窗口防遮挡层级与多屏显示", FluentIcons.PlugConnectedRegular,
            ["appearance", "system", "tools"]),
        new("system", "系统与性能", "画布渲染健康与帧率控制、启动与托盘行为、教师安全锁及日志维护", FluentIcons.SettingsRegular,
            ["window", "about", "appearance"]),
        new("about", "关于 InkGlide", "版本信息、环境诊断摘要、在线更新日志与开源许可", FluentIcons.InfoRegular,
            ["system"])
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
    /// 侧栏全局搜索索引，支持直达一级页或具体二级钻入子页。
    /// </summary>
    public static IReadOnlyList<SearchIndexEntry> SearchIndex { get; } =
    [
        new("account", null, "ASKCLOUD 问云与本地账户", "扫码/密码登录 ASKCLOUD 问云，或配置本地账户头像、UID 与用户名", "account.profile",
            ["账户", "账号", "登录", "扫码", "头像", "uid", "用户名", "askcloud", "问云"]),
        new("overview", null, "首页仪表盘与自定义卡片", "编辑首页展示卡片、快捷开关批注栏与 PPT 联动", "general.dashboardCardIds",
            ["首页", "概览", "仪表盘", "卡片", "编辑"]),
        new("statistics", null, "课堂使用与性能统计", "查看按日/周/月/年与课表课程汇总的授课时长、笔画与渲染数据", "statistics.overview",
            ["统计", "笔画", "活跃", "课节", "报表", "图表", "性能", "年度回顾"]),
        new("statistics", "achievements", "课堂成就与荣誉徽章", "查看基于本机授课数据实时解锁的多等级教学成就徽章与进度", "statistics.achievements",
            ["成就", "徽章", "里程碑", "荣誉", "勋章"]),
        new("appearance", null, "桌面主栏形态与主题材质", "切换经典条状栏与环形悬浮球、调整缩放透明度与窗口材质", "appearance.toolbarMode",
            ["主栏", "条状栏", "缩放", "透明度", "主题", "深色", "浅色", "云母", "材质", "动效", "退出按钮"]),
        new("appearance", "toolbar-layout", "批注栏按钮组件编排", "自由拖拽排序、增删桌面批注栏按钮并管理多套布局方案", "appearance.toolbarVisibleTools",
            ["批注栏", "组件", "排序", "自定义", "调色盘", "分割线", "按钮"]),
        new("appearance", "radial-ball", "环形悬浮球与外圈圆盘槽位", "调节悬浮球直径、展开半径、贴边停靠与外圈 6–8 槽位工具", "appearance.radial.slots",
            ["悬浮球", "圆盘", "轮盘", "环形", "贴边", "槽位"]),
        new("appearance", "whiteboard-look", "自由白板默认底板与底纹", "配置黑板底色、数学方格/四线三格/田字格及角落时钟与名言", "appearance.whiteboardDefaultBg",
            ["白板底色", "黑板", "田字格", "四线三格", "点阵", "名言", "时钟"]),
        new("ink", null, "书写手感与设备预设", "按教室大屏或数位板套用平滑度、低延迟预测与荧光笔设置", "ink.devicePreset",
            ["画笔", "平滑", "流畅", "延迟", "荧光笔", "预设"]),
        new("ink", "touch-eraser", "大屏防断触与物理手掌黑板擦", "短时断触自动接续、按真实手掌面积识别擦除与擦后切回画笔", "ink.palmAreaThresholdMm2",
            ["断线", "红外框", "断触", "接续", "黑板擦", "手掌擦", "误触", "橡皮"]),
        new("ink", "shapes-save", "智能图形矫正与板书自动保存", "笔尾停顿拉直圆矩、两段撤回、清屏留图、增量存档与默认导出格式", "ink.shapeSnapMode",
            ["图形矫正", "拉直", "停顿", "两段撤回", "清屏不删图", "惯性", "保存", "导出", "pdf", "png"]),
        new("ppt", null, "PPT / WPS 放映联动与逐页板书", "自动感知放映、点开批注即写、避免画笔冲突与结束放映批注处置", "ppt.autoEnterPenOnExpand",
            ["误翻页", "自动画笔", "wps", "ppt", "联动", "放映"]),
        new("ppt", "flip-bars", "四方位翻页条外观与交互", "配置左下/右下/两侧翻页条、页码缩略图跳转、缩放透明度与自动淡化", "ppt.showBottomFlipButtons",
            ["翻页", "翻页条", "缩略图", "页码", "淡化"]),
        new("booth", null, "视频展台采集与文档扫描", "切换采集方式、管理记忆的原生分辨率/帧率、扫描滤镜与透视矫正", "booth.captureBackend",
            ["展台", "摄像头", "高拍仪", "分辨率", "帧率", "透视", "去阴影", "拍照"]),
        new("booth", "booth-layout", "视频展台底栏组件编排", "自定义展台底部左、中、右三区按钮排列与胶囊分组", "booth.toolbarLayout",
            ["展台底栏", "展台按钮", "展台组件", "底栏自定义"]),
        new("tools", null, "FRandom 课堂点名与课堂计时器", "打开 FRandom 独立设置中心、配置长按闪抽、校时时钟与倒计时提醒", "frandom.longPressSlideQuickPick",
            ["点名", "名单", "公平", "名册", "闪抽", "计时器", "倒计时", "秒表", "时钟"]),
        new("tools", "hotkeys", "全局教学快捷键", "自定义批注切换、自由白板、视频展台、闪抽、冻结与区域截屏热键", "hotkeys.globalEnabled",
            ["快捷键", "热键", "冻结", "截屏"]),
        new("window", null, "ClassFabric 课表协同与提醒通道", "查看联机状态、管理集中控制与课表自动化权限及通知投放方式", "linkage.fabricBusEnabled",
            ["协同", "联机", "classfabric", "课表", "自动化", "提醒", "通知"]),
        new("window", "zorder-display", "窗口防遮挡层级与目标显示器", "设置课表岛条层叠关系、书写自动收起、冲突浮窗隐藏与目标屏幕", "window.zOrderPolicy",
            ["防遮挡", "挡课表", "置顶", "显示器", "多屏", "层叠"]),
        new("system", null, "画布渲染健康、启动与托盘", "查看实时渲染负载、设置界面与画布帧率、GPU 加速、开机自启与状态灯", "performance.canvasFps",
            ["卡顿", "帧率", "fps", "gpu", "显存", "开机", "自启", "更新", "托盘", "指示点", "状态灯"]),
        new("system", "security", "教师安全锁与本地口令", "配置身份验证方式、受保护操作范围及本地教师口令", "security.authProvider",
            ["密码", "安全锁", "权限", "防误触", "锁定", "口令"]),
        new("system", "shortcuts", "桌面快捷方式", "一键创建或移除主程序、自由白板、视频展台与课堂点名桌面图标", "general.shortcuts",
            ["直达展台", "快捷方式", "桌面图标"]),
        new("system", "logs-backup", "运行日志、隐私备份与重置", "日志级别与保留天数、崩溃诊断、WebDAV 联合备份、重开向导与恢复默认", "logs.minLevel",
            ["日志", "排错", "隐私", "崩溃", "备份", "webdav", "重置", "恢复默认", "引导"]),
        new("about", null, "关于 InkGlide 与在线更新日志", "查看版本信息、复制环境诊断摘要、拉取更新日志与开源许可", "about.version",
            ["关于", "版本", "更新日志", "开源", "诊断"])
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
