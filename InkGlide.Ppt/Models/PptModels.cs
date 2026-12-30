namespace InkGlide.Ppt.Models;

/// <summary>
/// 逐页墨迹唯一绑定键：PowerPoint 下优先按稳定 SlideId 索引防止中途插删页串墨，
/// WPS 或窗口兜底模式无 SlideId 时自动降级按页码 Position 索引。
/// </summary>
public readonly record struct PptPageKey(int Position, int? SlideId)
{
    public string ToStorageKey() =>
        SlideId.HasValue ? $"sid:{SlideId.Value}" : $"pos:{Math.Max(1, Position)}";
}

/// <summary>
/// PPT/WPS 当前放映快照（含场次代次 ShowSessionRevision 防止连按翻页错写墨迹）。
/// </summary>
public sealed record PptSlideshowState(
    bool IsActive,
    string ProviderName,
    string PresentationName,
    int CurrentPosition,
    int TotalSlides,
    int? SlideId,
    long ShowSessionRevision,
    bool IsWps,
    bool NativeAnnotationDetected)
{
    public static PptSlideshowState Inactive { get; } = new(
        IsActive: false,
        ProviderName: "未放映",
        PresentationName: string.Empty,
        CurrentPosition: 0,
        TotalSlides: 0,
        SlideId: null,
        ShowSessionRevision: 0,
        IsWps: false,
        NativeAnnotationDetected: false);

    public PptPageKey PageKey => new(Math.Max(1, CurrentPosition), SlideId);
}

public sealed record PptOpenPresentationInfo(
    string PresentationName,
    int TotalSlides,
    int CurrentSlidePosition,
    bool IsWps);

/// <summary>
/// 前台窗口证据抽象，用于第 3 级窗口兜底在联机时优先复用 Fabric Bus 宿主窗口探测。
/// </summary>
public sealed record PptForegroundWindowEvidence(
    nint Hwnd,
    string ProcessName,
    string ClassName,
    string Title,
    bool IsFullscreen);

/// <summary>
/// 三级零插件 PPT/WPS 放映联动提供者统一接口。
/// 所有方法均在 PptLinkCoordinator 的单一专用 STA 线程中串行调用。
/// </summary>
public interface IPptLinkProvider : IDisposable
{
    string ProviderName { get; }

    bool TryProbeSlideshow(out PptSlideshowState state);

    bool TryNextSlide();

    bool TryPreviousSlide();

    bool TryGoToSlide(int slidePosition);

    bool TryEndSlideshow();

    bool TryTakeoverNativeAnnotation();

    bool TryExportSlideThumbnail(int slidePosition, string outputPngPath, int widthPx, int heightPx) => false;

    bool TryProbeOpenPresentation(out PptOpenPresentationInfo info)
    {
        info = new PptOpenPresentationInfo(string.Empty, 0, 0, false);
        return false;
    }

    bool TryGoToEditSlide(int slidePosition) => false;

    void ReleaseComResources();
}
