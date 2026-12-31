using System.Diagnostics;
using System.Runtime.InteropServices;
using ClassIsland.Suite.Protocol.Models;
using Microsoft.Win32;

namespace InkGlide.Platforms.Windows;

/// <summary>
/// Windows 原生窗口层级、显示器物理刷新率、开机自启与桌面快捷方式辅助封装。
/// </summary>
public static class Win32WindowHelper
{
    public const int SwHide = 0;
    public const int SwShowNoActivate = 4;
    public const int SwShow = 5;
    public const int SwRestore = 9;

    public const uint SwpNoSize = 0x0001;
    public const uint SwpNoMove = 0x0002;
    public const uint SwpNoZOrder = 0x0004;
    public const uint SwpNoActivate = 0x0010;
    public const uint SwpShowWindow = 0x0040;
    public const uint SwpAsyncWindowPos = 0x4000;

    public static readonly nint HwndTopMost = new(-1);
    public static readonly nint HwndNoTopMost = new(-2);
    public static readonly nint HwndTop = nint.Zero;

    private const uint MonitorDefaultToNearest = 2;
    private const int EnumCurrentSettings = -1;
    private const string RunRegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutoStartValueName = "InkGlide";

    [StructLayout(LayoutKind.Sequential)]
    public struct Win32Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevModeW
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Win32Point
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Win32Point lpPoint);

    public static (int X, int Y) GetCursorScreenPosPx() =>
        GetCursorPos(out var pt) ? (pt.X, pt.Y) : (0, 0);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    private const uint WmNcLButtonDown = 0x00A1;
    private const int HtCaption = 2;

    /// <summary>
    /// 将拖拽移交 Windows 桌面合成器原生接管（同步阻塞至松开左键），
    /// 避免高速拖动时指针脱离窗口句柄。
    /// </summary>
    public static void BeginNativeCaptionDrag(nint hwnd)
    {
        if (hwnd == nint.Zero) return;
        _ = ReleaseCapture();
        _ = SendMessageW(hwnd, WmNcLButtonDown, new nint(HtCaption), nint.Zero);
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(
        nint hWnd,
        nint hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint BeginDeferWindowPos(int nNumWindows);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint DeferWindowPos(
        nint hWinPosInfo,
        nint hWnd,
        nint hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool EndDeferWindowPos(nint hWinPosInfo);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetWindowRect(nint hWnd, out Win32Rect lpRect);

    [DllImport("user32.dll")]
    public static extern nint MonitorFromWindow(nint hWnd, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct DwmMargins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint hwnd, ref DwmMargins margins);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    /// <summary>
    /// 为弹出菜单窗口扩展玻璃边框并启用原生暗色模式、平滑圆角与瞬态亚克力背景材质。
    /// </summary>
    public static bool ApplyFluentPopupBackdrop(nint hwnd, bool isDarkTheme)
    {
        if (hwnd == nint.Zero) return false;

        try
        {
            var margins = new DwmMargins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);

            const int dwmwaUseImmersiveDarkMode = 20;
            const int dwmwaWindowCornerPreference = 33;
            const int dwmwaSystemBackdropType = 38;
            const int dwmwcpRound = 2;
            const int dwmsbtTransientWindow = 3;

            var dark = isDarkTheme ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, dwmwaUseImmersiveDarkMode, ref dark, sizeof(int));

            var corner = dwmwcpRound;
            _ = DwmSetWindowAttribute(hwnd, dwmwaWindowCornerPreference, ref corner, sizeof(int));

            var backdrop = dwmsbtTransientWindow;
            return DwmSetWindowAttribute(hwnd, dwmwaSystemBackdropType, ref backdrop, sizeof(int)) == 0;
        }
        catch
        {
            return false;
        }
    }

    public static void ActivatePopupForeground(nint hwnd)
    {
        if (hwnd == nint.Zero) return;
        _ = SetForegroundWindow(hwnd);
    }

    public static nint GetCurrentForegroundWindow() => GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    public static bool TryGetActivePresentationHostWindowRect(out Win32Rect hostRect)
    {
        hostRect = default;

        static bool IsPresentationProcess(nint hwnd)
        {
            if (hwnd == nint.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;
            _ = GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return false;
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                var name = proc.ProcessName;
                return string.Equals(name, "POWERPNT", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(name, "wpp", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        var fg = GetForegroundWindow();
        if (IsPresentationProcess(fg) && GetWindowRect(fg, out var fgRect) &&
            fgRect.Right - fgRect.Left >= 400 && fgRect.Bottom - fgRect.Top >= 300)
        {
            hostRect = fgRect;
            return true;
        }

        Win32Rect bestRect = default;
        long bestArea = 0;
        EnumWindows((hwnd, _) =>
        {
            if (!IsPresentationProcess(hwnd)) return true;
            if (!GetWindowRect(hwnd, out var r)) return true;
            var w = r.Right - r.Left;
            var h = r.Bottom - r.Top;
            if (w < 400 || h < 300) return true;
            var area = (long)w * h;
            if (area > bestArea)
            {
                bestArea = area;
                bestRect = r;
            }
            return true;
        }, nint.Zero);

        if (bestArea > 0)
        {
            hostRect = bestRect;
            return true;
        }

        return false;
    }

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BringWindowToTop(nint hWnd);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

    /// <summary>
    /// 统一还原最小化窗口并突破 Windows 前台锁将其可靠置前激活（不破坏置顶/非置顶状态）。
    /// </summary>
    public static bool BringToForegroundAndRestore(nint hwnd, bool keepTopMost)
    {
        if (hwnd == nint.Zero) return false;

        var wasMinimized = IsIconic(hwnd);
        ShowWindow(hwnd, wasMinimized ? SwRestore : SwShow);

        var fgHwnd = GetForegroundWindow();
        var currentTid = GetCurrentThreadId();
        var fgTid = fgHwnd != nint.Zero ? GetWindowThreadProcessId(fgHwnd, out _) : 0;
        var attached = fgTid != 0 && fgTid != currentTid && AttachThreadInput(currentTid, fgTid, true);
        try
        {
            const uint posFlags = SwpNoMove | SwpNoSize | SwpShowWindow;
            if (keepTopMost)
            {
                SetWindowPos(hwnd, HwndTopMost, 0, 0, 0, 0, posFlags);
            }
            else
            {
                // 通过瞬时置顶再撤回置顶的方式可靠突破系统 Z-Order 锁定，确保窗口浮到最前且不粘滞置顶。
                SetWindowPos(hwnd, HwndTopMost, 0, 0, 0, 0, posFlags);
                SetWindowPos(hwnd, HwndNoTopMost, 0, 0, 0, 0, posFlags);
            }

            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(currentTid, fgTid, false);
            }
        }

        return wasMinimized;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(nint hWnd, nint hRgn, [MarshalAs(UnmanagedType.Bool)] bool bRedraw);

    [DllImport("gdi32.dll")]
    private static extern nint CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

    [DllImport("gdi32.dll")]
    private static extern int CombineRgn(nint hrgnDest, nint hrgnSrc1, nint hrgnSrc2, int fnCombineMode);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint hObject);

    /// <summary>
    /// 通过 Win32 SetWindowRgn 仅保留指定窗口局部像素矩形集合作为有效命中与合成区域，
    /// 使矩形之外的透明区域在跨进程场景（PowerPoint / 桌面 / 任务栏）中也能彻底点击穿透。
    /// </summary>
    public static void SetWindowRegionRects(nint hwnd, IReadOnlyList<(int Left, int Top, int Right, int Bottom)> localRects)
    {
        if (hwnd == nint.Zero) return;

        const int rgnOr = 2;
        nint combined = nint.Zero;

        for (var i = 0; i < localRects.Count; i++)
        {
            var r = localRects[i];
            if (r.Right <= r.Left || r.Bottom <= r.Top) continue;
            var part = CreateRectRgn(r.Left, r.Top, r.Right, r.Bottom);
            if (part == nint.Zero) continue;

            if (combined == nint.Zero)
            {
                combined = part;
            }
            else
            {
                CombineRgn(combined, combined, part, rgnOr);
                DeleteObject(part);
            }
        }

        if (combined == nint.Zero)
        {
            combined = CreateRectRgn(0, 0, 0, 0);
        }

        if (SetWindowRgn(hwnd, combined, true) == 0 && combined != nint.Zero)
        {
            DeleteObject(combined);
        }
    }

    public static void ClearWindowRegion(nint hwnd)
    {
        if (hwnd == nint.Zero) return;
        _ = SetWindowRgn(hwnd, nint.Zero, true);
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    /// <summary>
    /// 查询当前 DPI 下 Windows 任务栏系统托盘小图标的原生像素边长（SM_CXSMICON）。
    /// </summary>
    public static int GetSmallIconSizePx()
    {
        const int smCxSmIcon = 49;
        var px = GetSystemMetrics(smCxSmIcon);
        return px > 0 ? px : 24;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsW(string? lpszDeviceName, int iModeNum, ref DevModeW lpDevMode);

    public static SuiteRectPx GetWindowRectPx(nint hwnd)
    {
        if (hwnd == nint.Zero || !GetWindowRect(hwnd, out var rect))
        {
            return new SuiteRectPx(0, 0, 0, 0);
        }

        return new SuiteRectPx(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    public static long GetMonitorHandle(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return 0;
        }

        return MonitorFromWindow(hwnd, MonitorDefaultToNearest).ToInt64();
    }

    /// <summary>
    /// 查询主显示器的真实物理刷新率（Hz），用于性能页健康卡片展示。
    /// </summary>
    public static int GetPrimaryDisplayRefreshRateHz()
    {
        var dm = new DevModeW { dmSize = (ushort)Marshal.SizeOf<DevModeW>() };
        if (EnumDisplaySettingsW(null, EnumCurrentSettings, ref dm) && dm.dmDisplayFrequency is >= 24 and <= 600)
        {
            return (int)dm.dmDisplayFrequency;
        }

        return 60;
    }

    /// <summary>
    /// 设置或取消当前用户开机自启（HKCU\...\Run）。
    /// </summary>
    public static void SetSelfAutoStart(bool enabled, string executablePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunRegistryKeyPath, writable: true);
        if (key is null)
        {
            return;
        }

        if (enabled)
        {
            key.SetValue(AutoStartValueName, $"\"{executablePath}\"");
        }
        else if (key.GetValue(AutoStartValueName) is not null)
        {
            key.DeleteValue(AutoStartValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>
    /// 创建或移除桌面 .lnk 快捷方式（使用系统自带 WScript.Shell COM，零第三方依赖）。
    /// </summary>
    public static void SetDesktopShortcut(
        string shortcutName,
        bool create,
        string targetExePath,
        string? arguments = null,
        string? description = null,
        string? iconPath = null)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var linkPath = Path.Combine(desktop, $"{shortcutName}.lnk");

        if (!create)
        {
            if (File.Exists(linkPath))
            {
                File.Delete(linkPath);
            }
            return;
        }

        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null)
        {
            return;
        }

        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell is null)
        {
            return;
        }

        try
        {
            dynamic shortcut = shell.CreateShortcut(linkPath);
            shortcut.TargetPath = targetExePath;
            shortcut.WorkingDirectory = Path.GetDirectoryName(targetExePath) ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(arguments))
            {
                shortcut.Arguments = arguments;
            }
            if (!string.IsNullOrWhiteSpace(description))
            {
                shortcut.Description = description;
            }
            if (!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath))
            {
                shortcut.IconLocation = iconPath;
            }
            shortcut.Save();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    public static bool DesktopShortcutExists(string shortcutName)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return File.Exists(Path.Combine(desktop, $"{shortcutName}.lnk"));
    }
}
