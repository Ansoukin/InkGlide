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
    private readonly ConcurrentQueue<Action<IPptLinkProvider?>> _commandQueue = new();
    private readonly AutoResetEvent _wakeSignal = new(false);

    private Thread? _staThread;
    private volatile bool _running;
    private long _sessionRevision;
    private PptSlideshowState _currentState = PptSlideshowState.Inactive;
    private bool _disposed;

    public PptSlideshowState CurrentState => _currentState;
    public bool IsSlideshowActive => _currentState.IsActive;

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

    public void RequestNextSlide() => EnqueueCommand(p => p?.TryNextSlide());

    public void RequestPreviousSlide() => EnqueueCommand(p => p?.TryPreviousSlide());

    public void RequestGoToSlide(int slidePosition) => EnqueueCommand(p => p?.TryGoToSlide(slidePosition));

    public void RequestEndSlideshow() => EnqueueCommand(p => p?.TryEndSlideshow());

    public void PulseProbeNow() => _wakeSignal.Set();

    private void EnqueueCommand(Action<IPptLinkProvider?> cmd)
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

                // 执行挂起的翻页或退出放映命令
                while (_commandQueue.TryDequeue(out var cmd))
                {
                    try
                    {
                        cmd(activeProvider);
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
                }

                // 放映中 260ms 高频响应，待机时 650ms 低耗巡检
                _wakeSignal.WaitOne(_currentState.IsActive ? 260 : 650);
            }
        }
        finally
        {
            rotProvider.ReleaseComResources();
            activeObjProvider.ReleaseComResources();
            windowProvider.ReleaseComResources();
        }
    }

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
