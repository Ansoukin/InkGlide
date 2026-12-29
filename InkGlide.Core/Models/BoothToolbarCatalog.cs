namespace InkGlide.Core.Models;

/// <summary>
/// 视频展台底部三段式工具栏模块化组件定义，供展台窗口与设置中心三区编排器共享。
/// </summary>
public sealed record BoothToolbarComponentDescriptor(
    string Id,
    string Name,
    string Description,
    string Category,
    bool AllowMultiple = false,
    bool IsRedEmphasis = false);

public static class BoothToolbarCatalog
{
    public const string SeparatorId = "separator";

    public static readonly IReadOnlyList<string> DefaultLeftItems =
    [
        "prevPage",
        "pageInfo",
        "nextPage",
        SeparatorId,
        "boothMenu"
    ];

    public static readonly IReadOnlyList<string> DefaultCenterItems =
    [
        "capture",
        "freeze",
        "rotate",
        "correction",
        "scan",
        "import",
        SeparatorId,
        "pen",
        "roaming",
        "eraser",
        "undo",
        "clearInk",
        SeparatorId,
        "tools",
        "exit"
    ];

    public static readonly IReadOnlyList<string> DefaultRightItems =
    [
        "livePage",
        "album"
    ];

    public static readonly IReadOnlyList<BoothToolbarComponentDescriptor> All =
    [
        // 展台控制
        new("capture", "拍照", "定格当前直播画面并生成一张独立可批改的试卷照片页", "展台控制"),
        new("freeze", "冻结", "暂停/恢复实时视频流画面以便稳定讲解", "展台控制"),
        new("rotate", "旋转", "将当前展台画面顺时针旋转 90°", "展台控制"),
        new("correction", "矫正", "对拍照页拖拽四角锚点进行透视拉正", "展台控制"),
        new("scan", "扫描", "循环切换原图、增亮去阴影与黑白试卷增强滤镜", "展台控制"),
        new("import", "导入", "从本地导入试卷或作业照片进入展台讲评", "展台控制"),
        new("boothMenu", "展台设置", "展开摄像头、原生分辨率/帧率、镜像与硬件画质微调面板", "展台控制"),

        // 批注工具
        new("pen", "批注", "画笔书写批改，再次点击展开笔型、墨色与线宽面板", "批注工具"),
        new("roaming", "漫游", "单指拖动与双指缩放画面，墨迹随画面同步锁定跟随", "批注工具"),
        new("eraser", "面积擦", "局部擦除笔迹，再次点击切换面积擦档位", "批注工具"),
        new("strokeEraser", "线擦", "轻触笔迹即可整笔擦除", "批注工具"),
        new("undo", "撤销", "撤回上一步批改笔迹", "批注工具"),
        new("redo", "重做", "恢复刚才撤回的笔迹", "批注工具"),
        new("clearInk", "清墨", "清空当前页面上的全部批注墨迹（红色警示）", "批注工具", IsRedEmphasis: true),

        // 分页与系统
        new("prevPage", "上一页", "切换到上一张拍照页或返回直播页", "分页与系统"),
        new("pageInfo", "页码/直播", "显示当前直播或照片页码，点击展开相册快速切换", "分页与系统"),
        new("nextPage", "下一页", "切换到下一张拍照页", "分页与系统"),
        new("livePage", "直播页", "一键切回实时摄像头直播画面", "分页与系统"),
        new("album", "相册", "展开本节展台全部拍照页缩略图，支持跳转与删除", "分页与系统"),
        new("tools", "工具", "导出合图、将当前画面发往白板或打开展台设置", "分页与系统"),
        new("exit", "退出", "关闭视频展台并直接返回桌面", "分页与系统", AllowMultiple: true),
        new(SeparatorId, "分组间隔", "在同一底栏区域内将相邻按钮切分为独立的圆角胶囊段", "分页与系统", AllowMultiple: true)
    ];

    private static readonly Dictionary<string, BoothToolbarComponentDescriptor> ById =
        All.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);

    public static BoothToolbarComponentDescriptor? Find(string id) =>
        ById.TryGetValue(id, out var d) ? d : null;

    /// <summary>
    /// 清洗并规范化单个底栏区域的组件序列，自动折叠首尾与连续重复的分组间隔。
    /// </summary>
    public static List<string> NormalizeZone(IEnumerable<string>? raw, IReadOnlyList<string> fallback, bool allowEmpty = false)
    {
        var result = new List<string>();
        var seenUnique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (raw is not null)
        {
            foreach (var item in raw)
            {
                if (string.IsNullOrWhiteSpace(item)) continue;
                var desc = Find(item);
                if (desc is null) continue;

                if (string.Equals(desc.Id, SeparatorId, StringComparison.OrdinalIgnoreCase))
                {
                    if (result.Count == 0 || string.Equals(result[^1], SeparatorId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    result.Add(SeparatorId);
                    continue;
                }

                if (!desc.AllowMultiple && !seenUnique.Add(desc.Id)) continue;
                result.Add(desc.Id);
            }
        }

        while (result.Count > 0 && string.Equals(result[^1], SeparatorId, StringComparison.OrdinalIgnoreCase))
        {
            result.RemoveAt(result.Count - 1);
        }

        if (result.Count == 0 && !allowEmpty)
        {
            result.AddRange(fallback);
        }

        return result;
    }
}
