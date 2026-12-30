using System.Collections.Concurrent;
using InkGlide.Core.Models;
using InkGlide.Ppt.Models;
using InkGlide.Ppt.Providers;

namespace InkGlide.Ppt;

/// <summary>
/// InkGlide 三级零插件 PPT/WPS 放映协调器：
/// 所有 COM 探测、事件与翻页命令统一收敛在单一专用 STA 线程执行，
/// 受 ppt.linkMode（Auto / RotComOnly / WindowFallback）策略控制，
/// 并维护单调递增的 ShowSessionRevision 场次代次，杜绝快速翻页导致跨页错写墨迹。
/// </summary>
public sealed class PptLinkCoordinator : IDisposable
{
    private readonly Func<InkGlideSettings> _settingsProvider;
    private readonly Func<PptForegroundWindowEvidence?>? _hostForegroundProvider;
    private readonly ConcurrentQueue<Func<IPptLinkProvider?, bool>> _commandQueue = new();
    private readonly ConcurrentQueue<(long Revision, int SlidePosition, string OutputPath, int WidthPx, int HeightPx, Action<int, string> OnExported)> _thumbnailQueue = new();
    private readonly AutoResetEvent _wakeSignal = new(false);

    private Thread? _staThread;
    private volatile bool _running;
    private long _sessionRevision;
    private PptSlideshowState _currentState = PptSlideshowState.Inactive;
    private string? _lastOpenDeckKey;
    private bool _disposed;

    public PptSlideshowState CurrentState => _currentState;
    public bool IsSlideshowActive => _currentState.IsActive;

    public event Action<PptOpenPresentationInfo>? PresentationOpened;
    public event Action? PresentationClosed;
    public event Action<PptSlideshowState>? SlideshowEntered;
    public event Action<PptSlideshowState>? SlideshowExited;
    public event Action<PptSlideshowState>? SlideChanged;
    public event Action<PptSlideshowState>? StateUpdated;

    public PptLinkCoordinator(
        Func<InkGlideSettings> settingsProvider,
        Func<PptForegroundWindowEvidence?>? hostForegroundProvider = null)
    {
        _settingsProvider = settingsProvider;
        _hostForegroundProvider = hostForegroundProvider;
    }

    public void Start()
    {
        if (_running || _disposed || !OperatingSystem.IsWindows())
        {
            return;
        }

        _running = true;
        _staThread = new Thread(RunStaLoop)
        {
            IsBackground = true,
            Name = "InkGlide.Ppt.StaOwner"
        };
        _staThread.SetApartmentState(ApartmentState.STA);
        _staThread.Start();
    }

    public void Stop()
    {
        _running = false;
        _wakeSignal.Set();
        if (_staThread is { IsAlive: true })
        {
            _staThread.Join(1500);
        }
        _staThread = null;
    }

    public void RequestNextSlide() => EnqueueCommand(p => p?.TryNextSlide() ?? false);

    public void RequestPreviousSlide() => EnqueueCommand(p => p?.TryPreviousSlide() ?? false);

    public void RequestGoToSlide(int slidePosition) => EnqueueCommand(p => p?.TryGoToSlide(slidePosition) ?? false);

    public void RequestGoToEditOrSlideshowSlide(int slidePosition) => EnqueueCommand(p =>
        p is not null && (p.TryGoToSlide(slidePosition) || p.TryGoToEditSlide(slidePosition)));

    public void RequestEndSlideshow() => EnqueueCommand(p => p?.TryEndSlideshow() ?? false);

    public void RequestSlideThumbnail(
        long sessionRevision,
        int slidePosition,
        string outputPngPath,
        int widthPx,
        int heightPx,
        Action<int, string> onExported)
    {
        if (slidePosition <= 0 || string.IsNullOrWhiteSpace(outputPngPath)) return;
        _thumbnailQueue.Enqueue((sessionRevision, slidePosition, outputPngPath, widthPx, heightPx, onExported));
        _wakeSignal.Set();
    }

    public void ClearPendingThumbnailRequests()
    {
        while (_thumbnailQueue.TryDequeue(out _)) { }
    }

    public void PulseProbeNow() => _wakeSignal.Set();

    private void EnqueueCommand(Func<IPptLinkProvider?, bool> cmd)
    {
        _commandQueue.Enqueue(cmd);
        _wakeSignal.Set();
    }

    private void RunStaLoop()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var rotProvider = new RotDispatchPptProvider(PulseProbeNow);
        using var activeObjProvider = new ActiveObjectComPptProvider();
        using var windowProvider = new WindowEvidenceKeyboardPptProvider(_hostForegroundProvider);

        IPptLinkProvider? activeProvider = null;

        try
        {
            while (_running)
            {
                var settings = _settingsProvider();
                if (!settings.PptEnabled)
                {
                    if (_currentState.IsActive)
                    {
                        var ended = _currentState;
                        _currentState = PptSlideshowState.Inactive;
                        activeProvider?.ReleaseComResources();
                        activeProvider = null;
                        SlideshowExited?.Invoke(ended);
                        StateUpdated?.Invoke(_currentState);
                    }
                    _wakeSignal.WaitOne(800);
                    continue;
                }

                // 执行挂起的翻页、编辑态跳页或退出放映命令
                while (_commandQueue.TryDequeue(out var cmd))
                {
                    try
                    {
                        if (activeProvider is not null)
                        {
                            cmd(activeProvider);
                        }
                        else
                        {
                            var fallbackChain = BuildProviderChain(settings.PptLinkMode, rotProvider, activeObjProvider, windowProvider);
                            foreach (var candidate in fallbackChain)
                            {
                                if (cmd(candidate))
                                {
                                    break;
                                }
                            }
                        }
                    }
                    catch
                    {
                        // 忽略单次翻页命令失败，下一轮探测自动同步最新状态。
                    }
                }

                var chain = BuildProviderChain(settings.PptLinkMode, rotProvider, activeObjProvider, windowProvider);
                var found = false;
                var probed = PptSlideshowState.Inactive;
                IPptLinkProvider? matchedProvider = null;

                foreach (var candidate in chain)
                {
                    if (candidate.TryProbeSlideshow(out var candidateState))
                    {
                        found = true;
                        probed = candidateState;
                        matchedProvider = candidate;
                        break;
                    }
                }

                if (found && matchedProvider is not null)
                {
                    if (activeProvider is not null && !ReferenceEquals(activeProvider, matchedProvider))
                    {
                        activeProvider.ReleaseComResources();
                    }
                    activeProvider = matchedProvider;

                    var wasActive = _currentState.IsActive;
                    var revision = wasActive ? _sessionRevision : Interlocked.Increment(ref _sessionRevision);
                    var nextState = probed with { ShowSessionRevision = revision };

                    if (settings.PptAutoTakeoverNativeAnnotation && nextState.NativeAnnotationDetected)
                    {
                        activeProvider.TryTakeoverNativeAnnotation();
                    }

                    var slideMoved = wasActive &&
                                     (nextState.CurrentPosition != _currentState.CurrentPosition ||
                                      nextState.SlideId != _currentState.SlideId);
                    var metaChanged = nextState != _currentState;
                    _currentState = nextState;
                    if (!string.IsNullOrWhiteSpace(nextState.PresentationName) && nextState.TotalSlides > 0)
                    {
                        _lastOpenDeckKey = BuildOpenDeckKey(nextState.PresentationName, nextState.TotalSlides);
                    }

                    if (!wasActive)
                    {
                        SlideshowEntered?.Invoke(nextState);
                    }
                    else if (slideMoved)
                    {
                        SlideChanged?.Invoke(nextState);
                    }

                    if (metaChanged)
                    {
                        StateUpdated?.Invoke(nextState);
                    }
                }
                else
                {
                    if (_currentState.IsActive)
                    {
                        var ended = _currentState;
                        _currentState = PptSlideshowState.Inactive;
                        activeProvider?.ReleaseComResources();
                        activeProvider = null;
                        SlideshowExited?.Invoke(ended);
                        StateUpdated?.Invoke(_currentState);
                    }

                    // 探测非放映态下 PowerPoint/WPS 打开或切换的演示文稿，用于启动课件时即刻续播提醒。
                    PptOpenPresentationInfo openInfo = default!;
                    var hasOpenPresentation = false;
                    foreach (var candidate in chain)
                    {
                        if (candidate.TryProbeOpenPresentation(out openInfo))
                        {
                            hasOpenPresentation = true;
                            break;
                        }
                    }

                    if (hasOpenPresentation)
                    {
                        var openKey = BuildOpenDeckKey(openInfo.PresentationName, openInfo.TotalSlides);
                        if (!string.Equals(_lastOpenDeckKey, openKey, StringComparison.OrdinalIgnoreCase))
                        {
                            _lastOpenDeckKey = openKey;
                            PresentationOpened?.Invoke(openInfo);
                        }
                    }
                    else if (_lastOpenDeckKey is not null)
                    {
                        _lastOpenDeckKey = null;
                        PresentationClosed?.Invoke();
                    }
                }

                // 低优先级导出幻灯片缩略图，单轮最多导出 2 页，确保翻页命令始终零阻塞。
                if (_currentState.IsActive && activeProvider is not null && _commandQueue.IsEmpty)
                {
                    var exportedThisTick = 0;
                    while (exportedThisTick < 2 && _commandQueue.IsEmpty && _thumbnailQueue.TryDequeue(out var req))
                    {
                        if (req.Revision != _sessionRevision) continue;
                        try
                        {
                            if (File.Exists(req.OutputPath) ||
                                activeProvider.TryExportSlideThumbnail(req.SlidePosition, req.OutputPath, req.WidthPx, req.HeightPx))
                            {
                                req.OnExported(req.SlidePosition, req.OutputPath);
                            }
                        }
                        catch
                        {
                            // 单页缩略图导出失败时跳过，保留页码直选能力。
                        }
                        exportedThisTick++;
                    }
                }

                // 放映中 260ms 高频响应，待机时 650ms 低耗巡检
                var waitMs = _currentState.IsActive
                    ? (_thumbnailQueue.IsEmpty ? 260 : 35)
                    : 650;
                _wakeSignal.WaitOne(waitMs);
            }
        }
        finally
        {
            rotProvider.ReleaseComResources();
            activeObjProvider.ReleaseComResources();
            windowProvider.ReleaseComResources();
        }
    }

    private static string BuildOpenDeckKey(string presentationName, int totalSlides) =>
        $"{presentationName.Trim()}|{Math.Max(0, totalSlides)}";

    private static IReadOnlyList<IPptLinkProvider> BuildProviderChain(
        PptLinkMode mode,
        IPptLinkProvider rot,
        IPptLinkProvider activeObj,
        IPptLinkProvider windowFallback) =>
        mode switch
        {
            PptLinkMode.RotComOnly => [rot, activeObj],
            PptLinkMode.WindowFallback => [windowFallback],
            _ => [rot, activeObj, windowFallback]
        };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _wakeSignal.Dispose();
    }
}
