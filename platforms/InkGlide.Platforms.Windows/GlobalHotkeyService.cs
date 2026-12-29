using System.Runtime.InteropServices;

namespace InkGlide.Platforms.Windows;

/// <summary>
/// 全局热键管理器：通过 Win32 RegisterHotKey 挂接指定窗口消息，支持热更新全部快捷键配置。
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const uint WmHotKey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    private readonly Dictionary<int, string> _idToAction = [];
    private nint _hwnd;
    private Win32InteropExtensions.WndProcDelegate? _hookDelegate;
    private nint _prevWndProc;
    private int _nextId = 9100;
    private bool _disposed;

    public event Action<string>? HotkeyTriggered;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);

    public void AttachWindow(nint hwnd)
    {
        if (hwnd == nint.Zero || _hwnd == hwnd)
        {
            return;
        }

        DetachWindow();
        _hwnd = hwnd;
        _hookDelegate = HookWndProc;
        var ptr = Marshal.GetFunctionPointerForDelegate(_hookDelegate);
        _prevWndProc = Win32InteropExtensions.SetWindowLongPtr(_hwnd, Win32InteropExtensions.GwlWndProc, ptr);
    }

    public void ApplyBindings(bool enabled, IReadOnlyDictionary<string, string> actionToGesture)
    {
        ClearRegistrations();
        if (!enabled || _hwnd == nint.Zero)
        {
            return;
        }

        foreach (var (actionId, gesture) in actionToGesture)
        {
            if (!TryParseGesture(gesture, out var modifiers, out var vk))
            {
                continue;
            }

            var id = _nextId++;
            if (RegisterHotKey(_hwnd, id, modifiers | ModNoRepeat, vk))
            {
                _idToAction[id] = actionId;
            }
        }
    }

    private void ClearRegistrations()
    {
        if (_hwnd != nint.Zero)
        {
            foreach (var id in _idToAction.Keys)
            {
                _ = UnregisterHotKey(_hwnd, id);
            }
        }
        _idToAction.Clear();
    }

    private nint HookWndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WmHotKey && _idToAction.TryGetValue(wParam.ToInt32(), out var actionId))
        {
            HotkeyTriggered?.Invoke(actionId);
            return nint.Zero;
        }

        return _prevWndProc != nint.Zero
            ? Win32InteropExtensions.CallWindowProcW(_prevWndProc, hWnd, msg, wParam, lParam)
            : nint.Zero;
    }

    private static bool TryParseGesture(string? gesture, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(gesture))
        {
            return false;
        }

        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= ModControl;
                    break;
                case "ALT":
                    modifiers |= ModAlt;
                    break;
                case "SHIFT":
                    modifiers |= ModShift;
                    break;
                case "WIN":
                case "META":
                    modifiers |= ModWin;
                    break;
                case "DELETE":
                case "DEL":
                    vk = 0x2E;
                    break;
                case "ESC":
                case "ESCAPE":
                    vk = 0x1B;
                    break;
                case "SPACE":
                    vk = 0x20;
                    break;
                default:
                    if (part.Length == 1 && char.IsLetterOrDigit(part[0]))
                    {
                        vk = char.ToUpperInvariant(part[0]);
                    }
                    else if (part.StartsWith("F", StringComparison.OrdinalIgnoreCase) &&
                             int.TryParse(part[1..], out var fNum) && fNum is >= 1 and <= 12)
                    {
                        vk = (uint)(0x6F + fNum);
                    }
                    break;
            }
        }

        // 全局热键必须至少带有一个修饰键，避免劫持正常打字输入。
        return modifiers != 0 && vk != 0;
    }

    private void DetachWindow()
    {
        ClearRegistrations();
        if (_hwnd != nint.Zero && _prevWndProc != nint.Zero)
        {
            Win32InteropExtensions.SetWindowLongPtr(_hwnd, Win32InteropExtensions.GwlWndProc, _prevWndProc);
            _prevWndProc = nint.Zero;
        }
        _hwnd = nint.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DetachWindow();
    }
}
