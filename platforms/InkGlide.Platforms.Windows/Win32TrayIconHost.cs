using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace InkGlide.Platforms.Windows;

/// <summary>
/// 原生系统托盘图标宿主：使用独立隐藏顶层消息窗处理 Shell_NotifyIcon 通知，
/// 支持高 DPI 图标动态重载、Explorer 重启自动恢复及右键图标矩形查询。
/// </summary>
public sealed class Win32TrayIconHost : IDisposable
{
    private const uint WmApp = 0x8000;
    private const uint WmTrayCallback = WmApp + 0x101;
    private const uint WmSettingChange = 0x001A;
    private const uint WmDisplayChange = 0x007E;
    private const uint WmDpiChanged = 0x02E0;
    private const uint WmContextMenu = 0x007B;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonUp = 0x0205;
    private const uint NinSelect = 0x0400;
    private const uint NinKeySelect = 0x0401;

    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NimSetVersion = 0x00000004;

    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NotifyIconVersion4 = 4;

    private const uint TrayIconId = 1;
    private const uint WsPopup = 0x80000000;
    private const uint ImageIcon = 1;
    private const uint LrLoadFromFile = 0x0010;
    private const uint DefaultResourceVersion = 0x00030000;
    private const long DebounceMs = 120;

    private delegate nint WndProcDelegate(nint hWnd, uint msg, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassExW
    {
        public uint CbSize;
        public uint Style;
        public nint LpfnWndProc;
        public int CbClsExtra;
        public int CbWndExtra;
        public nint HInstance;
        public nint HIcon;
        public nint HCursor;
        public nint HbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? LpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string LpszClassName;
        public nint HIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconDataW
    {
        public uint CbSize;
        public nint HWnd;
        public uint UId;
        public uint UFlags;
        public uint UCallbackMessage;
        public nint HIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string SzTip;
        public uint DwState;
        public uint DwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string SzInfo;
        public uint UTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string SzInfoTitle;
        public uint DwInfoFlags;
        public Guid GuidItem;
        public nint HBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier
    {
        public uint CbSize;
        public nint HWnd;
        public uint UId;
        public Guid GuidItem;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassExW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClassW(string lpClassName, nint hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        nint hWndParent,
        nint hMenu,
        nint hInstance,
        nint lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CreateIconFromResourceEx(
        byte[] pbIconBits,
        uint cbIconBits,
        [MarshalAs(UnmanagedType.Bool)] bool fIcon,
        uint dwVersion,
        int cxDesired,
        int cyDesired,
        uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImageW(
        nint hInst,
        string lpszName,
        uint uType,
        int cxDesired,
        int cyDesired,
        uint fuLoad);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NotifyIconDataW lpData);

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier identifier, out Win32WindowHelper.Win32Rect iconLocation);

    private readonly byte[] _icoBytes;
    private readonly string? _fallbackIcoPath;
    private readonly string _className;
    private readonly nint _hInstance;
    private readonly WndProcDelegate _wndProcDelegate;
    private readonly uint _taskbarCreatedMessage;

    private nint _hWnd;
    private nint _hIcon;
    private bool _visiblePreference;
    private bool _isAdded;
    private string _toolTipText;
    private long _lastLeftClickTick;
    private long _lastContextMenuTick;
    private bool _disposed;

    public event Action? LeftClicked;
    public event Action<Win32WindowHelper.Win32Rect?, (int X, int Y)>? ContextMenuRequested;

    public bool IsVisible
    {
        get => _visiblePreference;
        set
        {
            if (_disposed || _visiblePreference == value) return;
            _visiblePreference = value;
            if (value)
            {
                AddIconToShell();
            }
            else
            {
                RemoveIconFromShell();
            }
        }
    }

    public string ToolTipText
    {
        get => _toolTipText;
        set
        {
            var next = value ?? string.Empty;
            if (next.Length > 127) next = next[..127];
            if (string.Equals(_toolTipText, next, StringComparison.Ordinal)) return;
            _toolTipText = next;
            if (_isAdded && !_disposed)
            {
                var data = CreateBaseIconData();
                data.UFlags = NifTip;
                _ = Shell_NotifyIconW(NimModify, ref data);
            }
        }
    }

    public Win32TrayIconHost(byte[] icoBytes, string toolTipText, bool initiallyVisible = true, string? fallbackIcoPath = null)
    {
        _icoBytes = icoBytes;
        _fallbackIcoPath = fallbackIcoPath;
        _toolTipText = toolTipText.Length > 127 ? toolTipText[..127] : toolTipText;
        _hInstance = GetModuleHandleW(null);
        _className = $"InkGlideTrayMsgWnd_{Guid.NewGuid():N}";
        _wndProcDelegate = WndProc;
        _taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");

        CreateMessageWindow();
        ReloadIcon();

        _visiblePreference = initiallyVisible;
        if (initiallyVisible)
        {
            AddIconToShell();
        }
    }

    public bool TryGetTrayRectPx(out Win32WindowHelper.Win32Rect rect)
    {
        rect = default;
        if (_disposed || _hWnd == nint.Zero || !_isAdded) return false;

        var id = new NotifyIconIdentifier
        {
            CbSize = (uint)Marshal.SizeOf<NotifyIconIdentifier>(),
            HWnd = _hWnd,
            UId = TrayIconId,
            GuidItem = Guid.Empty
        };
        return Shell_NotifyIconGetRect(ref id, out rect) == 0;
    }

    private void CreateMessageWindow()
    {
        var wc = new WndClassExW
        {
            CbSize = (uint)Marshal.SizeOf<WndClassExW>(),
            LpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            HInstance = _hInstance,
            LpszClassName = _className
        };

        if (RegisterClassExW(ref wc) == 0)
        {
            throw new InvalidOperationException($"注册托盘消息窗口类失败（Win32 错误 {Marshal.GetLastWin32Error()}）。");
        }

        // 使用隐藏顶层 WS_POPUP 而非 HWND_MESSAGE，以接收 Explorer 重启时的 TaskbarCreated 广播。
        _hWnd = CreateWindowExW(
            0,
            _className,
            "InkGlideTrayHost",
            WsPopup,
            0, 0, 0, 0,
            nint.Zero,
            nint.Zero,
            _hInstance,
            nint.Zero);

        if (_hWnd == nint.Zero)
        {
            var err = Marshal.GetLastWin32Error();
            _ = UnregisterClassW(_className, _hInstance);
            throw new InvalidOperationException($"创建托盘消息窗口失败（Win32 错误 {err}）。");
        }
    }

    private NotifyIconDataW CreateBaseIconData() => new()
    {
        CbSize = (uint)Marshal.SizeOf<NotifyIconDataW>(),
        HWnd = _hWnd,
        UId = TrayIconId,
        UCallbackMessage = WmTrayCallback,
        HIcon = _hIcon,
        SzTip = _toolTipText,
        SzInfo = string.Empty,
        SzInfoTitle = string.Empty
    };

    private void AddIconToShell()
    {
        if (_disposed || _hWnd == nint.Zero || _isAdded) return;

        var data = CreateBaseIconData();
        data.UFlags = NifMessage | NifTip | (_hIcon != nint.Zero ? NifIcon : 0u);
        if (!Shell_NotifyIconW(NimAdd, ref data)) return;

        data.UFlags = 0;
        data.UTimeoutOrVersion = NotifyIconVersion4;
        _ = Shell_NotifyIconW(NimSetVersion, ref data);
        _isAdded = true;
    }

    private void RemoveIconFromShell()
    {
        if (_hWnd == nint.Zero || !_isAdded) return;

        var data = CreateBaseIconData();
        _ = Shell_NotifyIconW(NimDelete, ref data);
        _isAdded = false;
    }

    private void ReloadIcon()
    {
        var targetPx = Win32WindowHelper.GetSmallIconSizePx();
        var nextIcon = TryCreateIconFromIcoBytes(_icoBytes, targetPx);
        if (nextIcon == nint.Zero && !string.IsNullOrWhiteSpace(_fallbackIcoPath) && File.Exists(_fallbackIcoPath))
        {
            nextIcon = LoadImageW(nint.Zero, _fallbackIcoPath, ImageIcon, targetPx, targetPx, LrLoadFromFile);
        }

        if (nextIcon == nint.Zero) return;

        var prevIcon = _hIcon;
        _hIcon = nextIcon;
        if (_isAdded && !_disposed)
        {
            var data = CreateBaseIconData();
            data.UFlags = NifIcon;
            _ = Shell_NotifyIconW(NimModify, ref data);
        }

        if (prevIcon != nint.Zero)
        {
            _ = DestroyIcon(prevIcon);
        }
    }

    private static nint TryCreateIconFromIcoBytes(byte[] icoBytes, int targetPx)
    {
        if (icoBytes.Length < 6) return nint.Zero;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.AsSpan(4, 2));
        if (count == 0 || icoBytes.Length < 6 + count * 16) return nint.Zero;

        var bestOffset = -1;
        var bestSize = 0;
        var bestScore = int.MaxValue;

        for (var i = 0; i < count; i++)
        {
            var entryOffset = 6 + i * 16;
            var w = icoBytes[entryOffset] == 0 ? 256 : icoBytes[entryOffset];
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(icoBytes.AsSpan(entryOffset + 8, 4));
            var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(icoBytes.AsSpan(entryOffset + 12, 4));
            if (size < 16 || offset < 0 || offset + size > icoBytes.Length) continue;

            var score = w == targetPx
                ? 0
                : w > targetPx
                    ? w - targetPx
                    : 1000 + (targetPx - w);
            if (score < bestScore)
            {
                bestScore = score;
                bestOffset = offset;
                bestSize = size;
            }
        }

        if (bestOffset < 0 || bestSize <= 0) return nint.Zero;

        var frame = new byte[bestSize];
        Buffer.BlockCopy(icoBytes, bestOffset, frame, 0, bestSize);
        return CreateIconFromResourceEx(frame, (uint)frame.Length, true, DefaultResourceVersion, targetPx, targetPx, 0);
    }

    private nint WndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WmTrayCallback)
        {
            var notifyEvent = (uint)(lParam.ToInt64() & 0xFFFF);
            var now = Environment.TickCount64;
            switch (notifyEvent)
            {
                case NinSelect:
                case NinKeySelect:
                case WmLButtonUp:
                    if (now - _lastLeftClickTick >= DebounceMs)
                    {
                        _lastLeftClickTick = now;
                        LeftClicked?.Invoke();
                    }
                    return nint.Zero;

                case WmContextMenu:
                case WmRButtonUp:
                    if (now - _lastContextMenuTick >= DebounceMs)
                    {
                        _lastContextMenuTick = now;
                        var anchor = TryGetTrayRectPx(out var rect) ? rect : (Win32WindowHelper.Win32Rect?)null;
                        var cursor = Win32WindowHelper.GetCursorScreenPosPx();
                        ContextMenuRequested?.Invoke(anchor, cursor);
                    }
                    return nint.Zero;
            }

            return nint.Zero;
        }

        if (msg == WmDpiChanged || msg == WmSettingChange || msg == WmDisplayChange)
        {
            ReloadIcon();
        }
        else if (msg == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
        {
            ReloadIcon();
            // DPI 变更也可能触发此广播，先用 NIM_MODIFY 探测图标是否仍在任务栏内。
            var probe = CreateBaseIconData();
            probe.UFlags = NifIcon;
            _isAdded = Shell_NotifyIconW(NimModify, ref probe);
            if (_visiblePreference && !_isAdded)
            {
                AddIconToShell();
            }

            return nint.Zero;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        RemoveIconFromShell();

        if (_hIcon != nint.Zero)
        {
            _ = DestroyIcon(_hIcon);
            _hIcon = nint.Zero;
        }

        if (_hWnd != nint.Zero)
        {
            _ = DestroyWindow(_hWnd);
            _hWnd = nint.Zero;
        }

        _ = UnregisterClassW(_className, _hInstance);
    }
}
