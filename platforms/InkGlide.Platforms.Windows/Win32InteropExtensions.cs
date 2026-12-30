using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ClassIsland.Suite.Protocol.Models;

namespace InkGlide.Platforms.Windows;

/// <summary>
/// 本地前景窗口信息快照，供离线 PPT 窗口探测与画板拦截器使用。
/// </summary>
public sealed record LocalWindowSnapshot(
    nint Hwnd,
    int ProcessId,
    string ProcessName,
    string ClassName,
    string Title,
    SuiteRectPx Bounds,
    bool IsFullscreen);

/// <summary>
/// 窗口穿透、岛条物理矩形避让钩子、前景窗口探测与标准虚拟键输入等 Win32 底层能力。
/// </summary>
public static class Win32InteropExtensions
{
    public const int GwlExStyle = -20;
    public const int GwlWndProc = -4;

    public const long WsExLayered = 0x00080000L;
    public const long WsExTransparent = 0x00000020L;
    public const long WsExToolWindow = 0x00000080L;
    public const long WsExNoActivate = 0x08000000L;

    public const uint WmMouseActivate = 0x0021;
    public const int MaNoActivate = 3;
    public const uint WmPointerActivate = 0x024B;
    public const int PaNoActivate = 3;
    public const uint WmNcHitTest = 0x0084;
    public const int HtTransparent = -1;

    public const ushort VkPrior = 0x21;
    public const ushort VkNext = 0x22;
    public const ushort VkEscape = 0x1B;
    public const ushort VkRight = 0x27;
    public const ushort VkLeft = 0x25;

    private const uint InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;
    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct InputUnion
    {
        public uint Type;
        public KeyboardInput Ki;
        public long Padding1;
        public long Padding2;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort WVk;
        public ushort WScan;
        public uint DwFlags;
        public uint Time;
        public nuint DwExtraInfo;
    }

    public delegate bool EnumWindowsProc(nint hWnd, nint lParam);
    public delegate nint WndProcDelegate(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr64(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(nint hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr64(nint hWnd, int nIndex, nint dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(nint hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern nint CallWindowProcW(nint lpPrevWndFunc, nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, InputUnion[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(nint hWnd);

    public static nint GetWindowLongPtr(nint hWnd, int nIndex) =>
        nint.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new nint(GetWindowLong32(hWnd, nIndex));

    public static nint SetWindowLongPtr(nint hWnd, int nIndex, nint newLong) =>
        nint.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, newLong) : new nint(SetWindowLong32(hWnd, nIndex, newLong.ToInt32()));

    public static void SetClickThrough(nint hwnd, bool clickThrough)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        // 透明批注层始终保持 WS_EX_NOACTIVATE，避免书写或触控时激活并顶升到悬浮批注栏上方。
        var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        exStyle |= WsExLayered | WsExToolWindow | WsExNoActivate;
        if (clickThrough)
        {
            exStyle |= WsExTransparent;
        }
        else
        {
            exStyle &= ~WsExTransparent;
        }

        SetWindowLongPtr(hwnd, GwlExStyle, new nint(exStyle));
    }

    /// <summary>
    /// 将悬浮条或翻页控件标记为不抢焦点工具窗，避免点击时打断 PowerPoint / WPS 放映焦点。
    /// </summary>
    public static void SetNoActivateToolWindow(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        exStyle |= WsExToolWindow | WsExNoActivate;
        SetWindowLongPtr(hwnd, GwlExStyle, new nint(exStyle));
    }

    public static string GetWindowClassName(nint hwnd)
    {
        if (hwnd == nint.Zero) return string.Empty;
        var sb = new StringBuilder(256);
        var len = GetClassNameW(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : string.Empty;
    }

    public static string GetWindowTitle(nint hwnd)
    {
        if (hwnd == nint.Zero) return string.Empty;
        var sb = new StringBuilder(512);
        var len = GetWindowTextW(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : string.Empty;
    }

    public static LocalWindowSnapshot? TryCaptureWindowSnapshot(nint hwnd)
    {
        if (hwnd == nint.Zero || !Win32WindowHelper.IsWindowVisible(hwnd))
        {
            return null;
        }

        _ = GetWindowThreadProcessId(hwnd, out var pid);
        var processName = string.Empty;
        if (pid != 0)
        {
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                processName = proc.ProcessName;
            }
            catch
            {
                // 跨权限或已退出进程忽略进程名读取失败。
            }
        }

        var bounds = Win32WindowHelper.GetWindowRectPx(hwnd);
        var screenW = Math.Max(640, GetSystemMetrics(SmCxScreen));
        var screenH = Math.Max(480, GetSystemMetrics(SmCyScreen));
        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        var isFullscreen = width >= screenW - 12 && height >= screenH - 12;

        return new LocalWindowSnapshot(
            hwnd,
            (int)pid,
            processName,
            GetWindowClassName(hwnd),
            GetWindowTitle(hwnd),
            bounds,
            isFullscreen);
    }

    public static LocalWindowSnapshot? GetForegroundWindowSnapshot()
    {
        var fg = GetForegroundWindow();
        return TryCaptureWindowSnapshot(fg);
    }

    public static IReadOnlyList<LocalWindowSnapshot> EnumerateVisibleTopLevelWindows()
    {
        var list = new List<LocalWindowSnapshot>(32);
        EnumWindows((hwnd, _) =>
        {
            if (Win32WindowHelper.IsWindowVisible(hwnd) && !IsIconic(hwnd))
            {
                var snap = TryCaptureWindowSnapshot(hwnd);
                if (snap is not null)
                {
                    list.Add(snap);
                }
            }
            return true;
        }, nint.Zero);
        return list;
    }

    /// <summary>
    /// 投递单次标准键盘按键（按下 + 抬起），供窗口兜底模式翻页使用。
    /// </summary>
    public static void SendVirtualKey(ushort vk)
    {
        var inputs = new InputUnion[2];
        inputs[0].Type = InputKeyboard;
        inputs[0].Ki.WVk = vk;
        inputs[1].Type = InputKeyboard;
        inputs[1].Ki.WVk = vk;
        inputs[1].Ki.DwFlags = KeyEventFKeyUp;
        _ = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<InputUnion>());
    }
}

public sealed class IslandAvoidanceWindowHook : IDisposable
{
    private readonly nint _hwnd;
    private readonly Func<SuiteIslandBoundsSnapshot?> _boundsProvider;
    private readonly Func<int, int, bool>? _extraPassThroughProvider;
    private readonly bool _preventActivation;
    private readonly Win32InteropExtensions.WndProcDelegate _hookDelegate;
    private nint _prevWndProc;
    private bool _disposed;

    public IslandAvoidanceWindowHook(nint hwnd, Func<SuiteIslandBoundsSnapshot?> boundsProvider)
        : this(hwnd, boundsProvider, null, preventActivation: true)
    {
    }

    public IslandAvoidanceWindowHook(
        nint hwnd,
        Func<SuiteIslandBoundsSnapshot?> boundsProvider,
        Func<int, int, bool>? extraPassThroughProvider,
        bool preventActivation = true)
    {
        _hwnd = hwnd;
        _boundsProvider = boundsProvider;
        _extraPassThroughProvider = extraPassThroughProvider;
        _preventActivation = preventActivation;
        _hookDelegate = HookWndProc;

        if (_hwnd != nint.Zero)
        {
            var hookPtr = Marshal.GetFunctionPointerForDelegate(_hookDelegate);
            _prevWndProc = Win32InteropExtensions.SetWindowLongPtr(_hwnd, Win32InteropExtensions.GwlWndProc, hookPtr);
        }
    }

    private nint HookWndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (_preventActivation)
        {
            if (msg == Win32InteropExtensions.WmMouseActivate)
            {
                return new nint(Win32InteropExtensions.MaNoActivate);
            }
            if (msg == Win32InteropExtensions.WmPointerActivate)
            {
                return new nint(Win32InteropExtensions.PaNoActivate);
            }
        }

        if (msg == Win32InteropExtensions.WmNcHitTest)
        {
            var x = unchecked((short)(lParam.ToInt64() & 0xFFFF));
            var y = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));

            if (_extraPassThroughProvider is not null && _extraPassThroughProvider(x, y))
            {
                return new nint(Win32InteropExtensions.HtTransparent);
            }

            var island = _boundsProvider();
            if (island is { ShouldAvoidIslandRect: true, IsVisible: true, IsTopmost: true })
            {
                var monitor = Win32WindowHelper.GetMonitorHandle(hWnd);
                if (island.MonitorHwnd == 0 || island.MonitorHwnd == monitor)
                {
                    var r = island.PhysicalRect;
                    if (x >= r.Left && x <= r.Right && y >= r.Top && y <= r.Bottom)
                    {
                        return new nint(Win32InteropExtensions.HtTransparent);
                    }
                }
            }
        }

        return _prevWndProc != nint.Zero
            ? Win32InteropExtensions.CallWindowProcW(_prevWndProc, hWnd, msg, wParam, lParam)
            : nint.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_hwnd != nint.Zero && _prevWndProc != nint.Zero)
        {
            Win32InteropExtensions.SetWindowLongPtr(_hwnd, Win32InteropExtensions.GwlWndProc, _prevWndProc);
            _prevWndProc = nint.Zero;
        }
    }
}

/// <summary>
/// 圆形窗口穿透钩子：
/// 使环形悬浮球在保持恒定窗口尺寸的同时，
/// 对当前生效圆盘范围之外的全部透明区域在 WM_NCHITTEST 阶段返回 HTTRANSPARENT，
/// 确保收起态周围无隐形遮挡区域，展开态圆盘内部拦截输入不穿透到底层画布。
/// </summary>
public sealed class CircularHitTestWindowHook : IDisposable
{
    private readonly nint _hwnd;
    private readonly Func<(bool Enabled, int RadiusPx)> _regionProvider;
    private readonly Win32InteropExtensions.WndProcDelegate _hookDelegate;
    private nint _prevWndProc;
    private bool _disposed;

    public CircularHitTestWindowHook(nint hwnd, Func<(bool Enabled, int RadiusPx)> regionProvider)
    {
        _hwnd = hwnd;
        _regionProvider = regionProvider;
        _hookDelegate = HookWndProc;

        if (_hwnd != nint.Zero)
        {
            var hookPtr = Marshal.GetFunctionPointerForDelegate(_hookDelegate);
            _prevWndProc = Win32InteropExtensions.SetWindowLongPtr(_hwnd, Win32InteropExtensions.GwlWndProc, hookPtr);
        }
    }

    private nint HookWndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        const uint wmMouseActivate = 0x0021;
        const int maNoActivate = 3;

        if (msg == wmMouseActivate)
        {
            return new nint(maNoActivate);
        }

        if (msg == Win32InteropExtensions.WmNcHitTest)
        {
            var (enabled, radiusPx) = _regionProvider();
            if (enabled && radiusPx > 0 && Win32WindowHelper.GetWindowRect(hWnd, out var rect))
            {
                var x = unchecked((short)(lParam.ToInt64() & 0xFFFF));
                var y = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
                var cx = (rect.Left + rect.Right) * 0.5;
                var cy = (rect.Top + rect.Bottom) * 0.5;
                var dx = x - cx;
                var dy = y - cy;
                if (dx * dx + dy * dy > (double)radiusPx * radiusPx)
                {
                    return new nint(Win32InteropExtensions.HtTransparent);
                }
            }
        }

        return _prevWndProc != nint.Zero
            ? Win32InteropExtensions.CallWindowProcW(_prevWndProc, hWnd, msg, wParam, lParam)
            : nint.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hwnd != nint.Zero && _prevWndProc != nint.Zero)
        {
            Win32InteropExtensions.SetWindowLongPtr(_hwnd, Win32InteropExtensions.GwlWndProc, _prevWndProc);
            _prevWndProc = nint.Zero;
        }
    }
}

public sealed class RegionHitTestWindowHook : IDisposable
{
    private readonly nint _hwnd;
    private readonly Func<int, int, bool> _hitTestScreenPx;
    private readonly Win32InteropExtensions.WndProcDelegate _hookDelegate;
    private nint _prevWndProc;
    private bool _disposed;

    public RegionHitTestWindowHook(nint hwnd, Func<int, int, bool> hitTestScreenPx)
    {
        _hwnd = hwnd;
        _hitTestScreenPx = hitTestScreenPx;
        _hookDelegate = HookWndProc;

        if (_hwnd != nint.Zero)
        {
            var hookPtr = Marshal.GetFunctionPointerForDelegate(_hookDelegate);
            _prevWndProc = Win32InteropExtensions.SetWindowLongPtr(_hwnd, Win32InteropExtensions.GwlWndProc, hookPtr);
        }
    }

    private nint HookWndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        const uint wmMouseActivate = 0x0021;
        const int maNoActivate = 3;

        if (msg == wmMouseActivate)
        {
            return new nint(maNoActivate);
        }

        if (msg == Win32InteropExtensions.WmNcHitTest)
        {
            var x = unchecked((short)(lParam.ToInt64() & 0xFFFF));
            var y = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
            if (!_hitTestScreenPx(x, y))
            {
                return new nint(Win32InteropExtensions.HtTransparent);
            }
        }

        return _prevWndProc != nint.Zero
            ? Win32InteropExtensions.CallWindowProcW(_prevWndProc, hWnd, msg, wParam, lParam)
            : nint.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hwnd != nint.Zero && _prevWndProc != nint.Zero)
        {
            Win32InteropExtensions.SetWindowLongPtr(_hwnd, Win32InteropExtensions.GwlWndProc, _prevWndProc);
            _prevWndProc = nint.Zero;
        }
    }
}
