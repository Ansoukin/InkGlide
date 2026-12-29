using System.Collections.Concurrent;
using ClassIsland.Suite.Protocol.Models;
using InkGlide.Core.Services;
using Microsoft.Extensions.Logging;

namespace InkGlide.Platforms.Windows;

/// <summary>
/// Zero-Flash Windows 窗口层级协调器：
/// 先以隐藏态创建 HWND -> 注册至 Fabric Bus 获取 InsertAfterHwnd 与 Epoch ->
/// 校验 HasUIAccess == ExpectUIAccessBand -> 带着正确 Z 序原子显形（避免闪压岛条），
/// 并在后续变更中通过 BeginDeferWindowPos / DeferWindowPos / EndDeferWindowPos 单帧排齐。
/// </summary>
public sealed class ZeroFlashZOrderManager : IDisposable
{
    private sealed record ManagedWindowEntry(
        string WindowId,
        nint Hwnd,
        SuiteWindowRole Role,
        bool IsOpaqueFullscreen,
        bool HasUIAccess);

    private readonly InkGlideFabricBusService _bus;
    private readonly ILogger<ZeroFlashZOrderManager> _logger;
    private readonly ConcurrentDictionary<string, ManagedWindowEntry> _windows = new(StringComparer.Ordinal);
    private long _lastAppliedEpoch;

    public event Action<string>? BandMismatchWarning;

    public ZeroFlashZOrderManager(
        InkGlideFabricBusService bus,
        ILogger<ZeroFlashZOrderManager> logger)
    {
        _bus = bus;
        _logger = logger;
        _bus.RegisterActiveWindowsProvider(SnapshotActiveWindows);
        _bus.ZOrderBatchReceived += OnZOrderBatchReceived;
    }

    /// <summary>
    /// Zero-Flash 原子显形流程：要求调用方先持有隐藏态原生 HWND，再调用本方法登记并显形。
    /// </summary>
    public async Task RegisterAndShowZeroFlashAsync(
        string windowId,
        nint hwnd,
        SuiteWindowRole role,
        bool isOpaqueFullscreen,
        bool activate = false,
        CancellationToken cancellationToken = default)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        var entry = new ManagedWindowEntry(windowId, hwnd, role, isOpaqueFullscreen, _bus.HasUIAccess);
        _windows[windowId] = entry;

        var bounds = Win32WindowHelper.GetWindowRectPx(hwnd);
        var monitor = Win32WindowHelper.GetMonitorHandle(hwnd);
        var insertAfter = Win32WindowHelper.HwndTopMost;

        try
        {
            var placement = await _bus.RegisterWindowAsync(
                new SuiteZOrderRegisterRequest(
                    WindowId: windowId,
                    Hwnd: hwnd.ToInt64(),
                    MonitorHwnd: monitor,
                    Role: role,
                    IsOpaqueFullscreen: isOpaqueFullscreen,
                    HasUIAccess: _bus.HasUIAccess,
                    IsVisible: true,
                    Bounds: bounds),
                cancellationToken).ConfigureAwait(false);

            if (placement is not null)
            {
                if (placement.ExpectUIAccessBand != _bus.HasUIAccess)
                {
                    var warn = $"窗口 '{windowId}' 的权限带与宿主不一致（本端 UIAccess={_bus.HasUIAccess}，期望={placement.ExpectUIAccessBand}），已安全保持在当前权限带防闪压。";
                    _logger.LogWarning(warn);
                    BandMismatchWarning?.Invoke(warn);
                }
                else if (placement.InsertAfterHwnd != 0)
                {
                    insertAfter = new nint(placement.InsertAfterHwnd);
                }

                Interlocked.Exchange(ref _lastAppliedEpoch, Math.Max(_lastAppliedEpoch, placement.Epoch));
            }
        }
        catch (Exception ex)
        {
            // 离线或总线暂不可用时无缝回落本地置顶策略。
            _logger.LogDebug(ex, "Zero-Flash 登记回退至单机自治层级：{WindowId}", windowId);
        }

        var flags = Win32WindowHelper.SwpNoMove | Win32WindowHelper.SwpNoSize | Win32WindowHelper.SwpShowWindow;
        if (!activate)
        {
            flags |= Win32WindowHelper.SwpNoActivate;
        }

        Win32WindowHelper.SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0, flags);
    }

    public async Task UnregisterAsync(string windowId)
    {
        _windows.TryRemove(windowId, out _);
        await _bus.UnregisterWindowAsync(windowId).ConfigureAwait(false);
    }

    private void OnZOrderBatchReceived(SuiteZOrderBatchDirective directive)
    {
        if (directive.Epoch < Interlocked.Read(ref _lastAppliedEpoch))
        {
            return;
        }

        if (directive.ExpectUIAccessBand != _bus.HasUIAccess)
        {
            return;
        }

        var ownedHwnds = _windows.Values.Select(w => w.Hwnd.ToInt64()).ToHashSet();
        var targets = directive.OrderedTargetHwnds.Where(h => h != 0 && ownedHwnds.Contains(h)).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        Interlocked.Exchange(ref _lastAppliedEpoch, directive.Epoch);

        var dwp = Win32WindowHelper.BeginDeferWindowPos(targets.Count);
        if (dwp == nint.Zero)
        {
            return;
        }

        var previous = directive.AnchorHwnd != 0 ? new nint(directive.AnchorHwnd) : Win32WindowHelper.HwndTopMost;
        var flags = Win32WindowHelper.SwpNoMove | Win32WindowHelper.SwpNoSize | Win32WindowHelper.SwpNoActivate;
        foreach (var targetLong in targets)
        {
            var target = new nint(targetLong);
            dwp = Win32WindowHelper.DeferWindowPos(dwp, target, previous, 0, 0, 0, 0, flags);
            if (dwp == nint.Zero)
            {
                return;
            }
            previous = target;
        }

        Win32WindowHelper.EndDeferWindowPos(dwp);
    }

    private IReadOnlyList<SuiteWindowState> SnapshotActiveWindows()
    {
        var list = new List<SuiteWindowState>(_windows.Count);
        foreach (var entry in _windows.Values)
        {
            list.Add(new SuiteWindowState(
                WindowId: entry.WindowId,
                Hwnd: entry.Hwnd.ToInt64(),
                MonitorHwnd: Win32WindowHelper.GetMonitorHandle(entry.Hwnd),
                Role: entry.Role,
                IsOpaqueFullscreen: entry.IsOpaqueFullscreen,
                HasUIAccess: entry.HasUIAccess,
                IsVisible: Win32WindowHelper.IsWindowVisible(entry.Hwnd),
                Bounds: Win32WindowHelper.GetWindowRectPx(entry.Hwnd)));
        }

        return list;
    }

    public void Dispose()
    {
        _bus.ZOrderBatchReceived -= OnZOrderBatchReceived;
    }
}
