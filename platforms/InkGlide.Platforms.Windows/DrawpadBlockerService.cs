using Microsoft.Extensions.Logging;

namespace InkGlide.Platforms.Windows;

/// <summary>
/// 第三方桌面画板温和避让服务（默认关闭）：
/// 仅在用户明确开启并勾选白名单目标时，对第三方抢焦点批注浮窗执行温和隐藏避让，
/// 绝不强杀进程或篡改系统文件，关闭开关或退出程序时立即无损恢复。
/// </summary>
public sealed class DrawpadBlockerService : IDisposable
{
    private readonly ILogger<DrawpadBlockerService> _logger;
    private readonly HashSet<nint> _hiddenWindows = [];
    private readonly object _sync = new();
    private Timer? _timer;
    private bool _enabled;
    private HashSet<string> _targets = new(StringComparer.OrdinalIgnoreCase);

    public int SuppressedWindowCount
    {
        get
        {
            lock (_sync)
            {
                return _hiddenWindows.Count;
            }
        }
    }

    public DrawpadBlockerService(ILogger<DrawpadBlockerService> logger)
    {
        _logger = logger;
    }

    public void Configure(bool enabled, IReadOnlyCollection<string>? targetKeys)
    {
        lock (_sync)
        {
            _enabled = enabled;
            _targets = new HashSet<string>(targetKeys ?? [], StringComparer.OrdinalIgnoreCase);

            if (!_enabled || _targets.Count == 0)
            {
                _timer?.Dispose();
                _timer = null;
                RestoreAllLocked();
                return;
            }

            _timer ??= new Timer(_ => SweepOnce(), null, TimeSpan.FromMilliseconds(400), TimeSpan.FromSeconds(2));
        }
    }

    public void RestoreAll()
    {
        lock (_sync)
        {
            RestoreAllLocked();
        }
    }

    private void SweepOnce()
    {
        lock (_sync)
        {
            if (!_enabled || _targets.Count == 0)
            {
                return;
            }

            try
            {
                var windows = Win32InteropExtensions.EnumerateVisibleTopLevelWindows();
                foreach (var win in windows)
                {
                    if (!MatchesConfiguredTarget(win, _targets))
                    {
                        continue;
                    }

                    if (Win32WindowHelper.ShowWindow(win.Hwnd, Win32WindowHelper.SwHide))
                    {
                        _hiddenWindows.Add(win.Hwnd);
                        _logger.LogInformation("已温和避让第三方桌面画板浮窗：{Proc} ({Title})", win.ProcessName, win.Title);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "扫描第三方桌面画板浮窗失败。");
            }
        }
    }

    private static bool MatchesConfiguredTarget(LocalWindowSnapshot win, HashSet<string> targets)
    {
        var proc = win.ProcessName;
        var title = win.Title;

        if (targets.Contains("SeewoFloating") &&
            (proc.Contains("Seewo", StringComparison.OrdinalIgnoreCase) ||
             proc.Contains("EasiNote", StringComparison.OrdinalIgnoreCase) ||
             proc.Contains("BoardService", StringComparison.OrdinalIgnoreCase)) &&
            !win.IsFullscreen)
        {
            return true;
        }

        if (targets.Contains("HiteVisionFloating") &&
            (proc.Contains("Hite", StringComparison.OrdinalIgnoreCase) ||
             proc.Contains("Honghe", StringComparison.OrdinalIgnoreCase)) &&
            !win.IsFullscreen)
        {
            return true;
        }

        if (targets.Contains("WindowsInkWorkspace") &&
            (proc.Equals("ScreenClippingHost", StringComparison.OrdinalIgnoreCase) ||
             title.Contains("Windows Ink", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    private void RestoreAllLocked()
    {
        foreach (var hwnd in _hiddenWindows)
        {
            try
            {
                _ = Win32WindowHelper.ShowWindow(hwnd, Win32WindowHelper.SwShowNoActivate);
            }
            catch
            {
                // 已销毁窗口忽略恢复失败。
            }
        }

        _hiddenWindows.Clear();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _timer?.Dispose();
            _timer = null;
            RestoreAllLocked();
        }
    }
}
