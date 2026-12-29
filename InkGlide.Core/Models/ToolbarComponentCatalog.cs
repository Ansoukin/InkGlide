namespace InkGlide.Core.Models;

/// <summary>
/// 批注栏组件可见时机规则。
/// </summary>
public enum ToolbarComponentScope
{
    Always = 0,
    AnnotationOnly = 1,
    PptOnly = 2
}

/// <summary>
/// 批注栏模块化组件元信息定义，供桌面条状批注栏与设置中心布局编辑器共享同一真值目录。
/// </summary>
public sealed record ToolbarComponentDescriptor(
    string Id,
    string Name,
    string Description,
    string Category,
    bool AllowMultiple = false,
    ToolbarComponentScope DefaultScope = ToolbarComponentScope.Always,
    bool SeparateCapsule = false,
    bool IsRedEmphasis = false);

public static class ToolbarComponentCatalog
{
    public const string DefaultProfileName = "默认方案";

    /// <summary>
    /// 默认批注栏组件排列顺序：
    /// 鼠标模式下精简显示常驻核心栏；进入批注态自动展开快捷调色盘、书写编辑组与右侧独立手势框；
    /// PPT 放映态在最右侧自动浮现独立「退出」放映框。
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultClassicLayout =
    [
        "select",
        "pen",
        "quickColors",
        "freeze",
        "clear",
        "eraser",
        "strokeEraser",
        "lasso",
        "shapes",
        "undo",
        "redo",
        "clearAndMouse",
        "separator",
        "whiteboard",
        "booth",
        "frandom",
        "more",
        "fold",
        "gesture",
        "exitPpt"
    ];

    public static readonly IReadOnlyList<ToolbarComponentDescriptor> All =
    [
        new("select", "鼠标", "退出书写，正常点击桌面与课件", "书写与擦除"),
        new("pen", "批注", "画笔书写标注，再点展开笔型与色板", "书写与擦除"),
        new("quickColors", "快捷调色盘", "批注模式下展开 2×4 八色快速选色板", "书写与擦除", DefaultScope: ToolbarComponentScope.AnnotationOnly),
        new("clear", "清空", "一键清空当前屏幕上的全部批注（红色警示）", "书写与擦除", IsRedEmphasis: true),
        new("eraser", "面积擦", "局部擦除笔迹，再点调节黑板擦大小", "书写与擦除", DefaultScope: ToolbarComponentScope.AnnotationOnly),
        new("strokeEraser", "线擦", "轻触笔迹即可整笔擦除", "书写与擦除", DefaultScope: ToolbarComponentScope.AnnotationOnly),
        new("lasso", "套索选", "圈选已有笔迹进行移动、缩放或删除", "书写与擦除", DefaultScope: ToolbarComponentScope.AnnotationOnly),
        new("shapes", "几何", "绘制直线、箭头、圆、矩形与坐标系", "书写与擦除", DefaultScope: ToolbarComponentScope.AnnotationOnly),
        new("undo", "撤销", "撤回上一步书写或图形矫正", "书写与擦除", DefaultScope: ToolbarComponentScope.AnnotationOnly),
        new("redo", "重做", "恢复刚才撤回的操作", "书写与擦除", DefaultScope: ToolbarComponentScope.AnnotationOnly),
        new("clearAndMouse", "清并鼠", "清空全部批注并立刻切回鼠标模式", "书写与擦除", DefaultScope: ToolbarComponentScope.AnnotationOnly),

        new("freeze", "冻结", "定格当前视频或网页画面以便批注", "教学与场景"),
        new("gesture", "手势", "批注模式下以独立框呈现，快捷开关手势与手掌擦", "教学与场景", DefaultScope: ToolbarComponentScope.AnnotationOnly, SeparateCapsule: true),
        new("exitPpt", "退出放映", "PPT/WPS 放映期间以独立框呈现，一键退出放映", "教学与场景", DefaultScope: ToolbarComponentScope.PptOnly, SeparateCapsule: true),
        new("screenshot", "截屏", "区域或全屏截图并可插入白板", "教学与场景"),
        new("whiteboard", "白板", "切换至全屏多页自由白板", "教学与场景"),
        new("booth", "展台", "一步直达实物展台投影与批注", "教学与场景"),
        new("frandom", "点名", "短按打开点名窗，长按滑轨快速抽取", "教学与场景"),
        new("quickPick", "单次抽", "一键随机抽取一位同学回答问题", "教学与场景"),
        new("timer", "计时器", "唤起课堂倒计时与秒表", "教学与场景"),

        new("separator", "分割线", "在相邻按钮间插入一条竖向分隔线", "布局与系统", AllowMultiple: true),
        new("more", "工具", "展开保存导出、设置与扩展入口", "布局与系统"),
        new("fold", "隐藏", "将批注栏收拢为左侧品牌手柄", "布局与系统")
    ];

    private static readonly Dictionary<string, ToolbarComponentDescriptor> ById =
        All.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);

    public static ToolbarComponentDescriptor? Find(string id) =>
        ById.TryGetValue(id, out var d) ? d : null;

    /// <summary>
    /// 将历史遗留键名（如合并版 undoRedo）平滑迁移为模块化标准组件序列。
    /// </summary>
    public static List<string> NormalizeLayout(IEnumerable<string>? raw)
    {
        var result = new List<string>();
        var seenUnique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (raw is not null)
        {
            foreach (var item in raw)
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                if (string.Equals(item, "undoRedo", StringComparison.OrdinalIgnoreCase))
                {
                    if (seenUnique.Add("undo")) result.Add("undo");
                    if (seenUnique.Add("redo")) result.Add("redo");
                    continue;
                }

                var desc = Find(item);
                if (desc is null) continue;
                if (!desc.AllowMultiple && !seenUnique.Add(desc.Id)) continue;
                result.Add(desc.Id);
            }
        }

        if (result.Count == 0)
        {
            result.AddRange(DefaultClassicLayout);
        }

        return result;
    }
}
