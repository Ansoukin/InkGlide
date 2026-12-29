using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using InkGlide.Ppt.Models;

namespace InkGlide.Ppt.Providers;

/// <summary>
/// 第 3 级回退提供者（窗口证据 + 键盘翻页）：
/// 当面对跨权限 UIPI 提权 PPT 或 COM 彻底损坏的精简 Office 时，
/// 联机优先复用 Fabric Bus 前台窗口探测快照，离线退回本地 Win32 前台窗口检测 screenClass / WPS 全屏放映，
/// 并通过标准翻页虚拟键维持授课翻页与逐页墨迹暂存不断档。
/// </summary>
public sealed class WindowEvidenceKeyboardPptProvider : IPptLinkProvider
{
    private const ushort VkPrior = 0x21;
    private const ushort VkNext = 0x22;
    private const ushort VkEscape = 0x1B;
    private const uint InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;
    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;

    private readonly Func<PptForegroundWindowEvidence?>? _hostForegroundProvider;
    private nint _trackedSlideshowHwnd;
    private int _syntheticPosition = 1;
    private int _maxSeenPosition = 1;

    public string ProviderName => "窗口兼容兜底 (键盘翻页)";

    public WindowEvidenceKeyboardPptProvider(Func<PptForegroundWindowEvidence?>? hostForegroundProvider = null)
    {
        _hostForegroundProvider = hostForegroundProvider;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct InputUnion
    {
        public uint Type;
        public KeyboardInput Ki;
        public long Pad1;
        public long Pad2;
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

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint pid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hWnd, StringBuilder sb, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint hWnd, StringBuilder sb, int max);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hWnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint nInputs, InputUnion[] inputs, int cbSize);

    public bool TryProbeSlideshow(out PptSlideshowState state)
    {
        state = PptSlideshowState.Inactive;
        if (!OperatingSystem.IsWindows()) return false;

        var evidence = _hostForegroundProvider?.Invoke() ?? CaptureLocalForegroundEvidence();
        if (evidence is not null && IsSlideshowEvidence(evidence, out var isWps))
        {
            if (_trackedSlideshowHwnd != evidence.Hwnd)
            {
                _trackedSlideshowHwnd = evidence.Hwnd;
                _syntheticPosition = 1;
                _maxSeenPosition = 1;
            }

            state = new PptSlideshowState(
                IsActive: true,
                ProviderName: ProviderName,
                PresentationName: string.IsNullOrWhiteSpace(evidence.Title) ? "演示文稿放映" : evidence.Title,
                CurrentPosition: _syntheticPosition,
                TotalSlides: Math.Max(_maxSeenPosition, _syntheticPosition),
                SlideId: null,
                ShowSessionRevision: 0,
                IsWps: isWps,
                NativeAnnotationDetected: false);
            return true;
        }

        // 若当前前台是 InkGlide 自身悬浮条/画布，但已追踪的放映窗口仍存活可见，则维持放映状态
        if (_trackedSlideshowHwnd != nint.Zero && IsWindow(_trackedSlideshowHwnd) && IsWindowVisible(_trackedSlideshowHwnd))
        {
            var title = ReadTitle(_trackedSlideshowHwnd);
            state = new PptSlideshowState(
                IsActive: true,
                ProviderName: ProviderName,
                PresentationName: string.IsNullOrWhiteSpace(title) ? "演示文稿放映" : title,
                CurrentPosition: _syntheticPosition,
                TotalSlides: Math.Max(_maxSeenPosition, _syntheticPosition),
                SlideId: null,
                ShowSessionRevision: 0,
                IsWps: false,
                NativeAnnotationDetected: false);
            return true;
        }

        _trackedSlideshowHwnd = nint.Zero;
        return false;
    }

    public bool TryNextSlide()
    {
        if (!FocusTrackedWindow()) return false;
        SendKey(VkNext);
        _syntheticPosition++;
        if (_syntheticPosition > _maxSeenPosition) _maxSeenPosition = _syntheticPosition;
        return true;
    }

    public bool TryPreviousSlide()
    {
        if (!FocusTrackedWindow()) return false;
        SendKey(VkPrior);
        _syntheticPosition = Math.Max(1, _syntheticPosition - 1);
        return true;
    }

    public bool TryGoToSlide(int slidePosition)
    {
        if (!FocusTrackedWindow()) return false;
        var target = Math.Max(1, slidePosition);
        var diff = target - _syntheticPosition;
        var steps = Math.Min(Math.Abs(diff), 30);
        for (var i = 0; i < steps; i++)
        {
            SendKey(diff > 0 ? VkNext : VkPrior);
        }
        _syntheticPosition = target;
        if (_syntheticPosition > _maxSeenPosition) _maxSeenPosition = _syntheticPosition;
        return true;
    }

    public bool TryEndSlideshow()
    {
        if (!FocusTrackedWindow()) return false;
        SendKey(VkEscape);
        _trackedSlideshowHwnd = nint.Zero;
        return true;
    }

    public bool TryTakeoverNativeAnnotation() => false;

    public void ReleaseComResources() => _trackedSlideshowHwnd = nint.Zero;

    public void Dispose() => ReleaseComResources();

    private bool FocusTrackedWindow()
    {
        if (_trackedSlideshowHwnd == nint.Zero || !IsWindow(_trackedSlideshowHwnd)) return false;
        _ = SetForegroundWindow(_trackedSlideshowHwnd);
        return true;
    }

    private static bool IsSlideshowEvidence(PptForegroundWindowEvidence ev, out bool isWps)
    {
        isWps = false;
        if (ev.ClassName.Equals("screenClass", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var procIsWps = ev.ProcessName.Equals("wpp", StringComparison.OrdinalIgnoreCase);
        var procIsPpt = ev.ProcessName.Equals("POWERPNT", StringComparison.OrdinalIgnoreCase);
        if (procIsWps && ev.IsFullscreen)
        {
            isWps = true;
            return true;
        }

        if (procIsPpt && ev.IsFullscreen &&
            (ev.Title.Contains("幻灯片放映", StringComparison.OrdinalIgnoreCase) ||
             ev.Title.Contains("Slide Show", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    private static PptForegroundWindowEvidence? CaptureLocalForegroundEvidence()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == nint.Zero || !IsWindowVisible(hwnd)) return null;

        _ = GetWindowThreadProcessId(hwnd, out var pid);
        var procName = string.Empty;
        if (pid != 0)
        {
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                procName = proc.ProcessName;
            }
            catch
            {
                // 忽略跨权限进程读取失败。
            }
        }

        var classSb = new StringBuilder(128);
        _ = GetClassNameW(hwnd, classSb, classSb.Capacity);
        var title = ReadTitle(hwnd);

        var isFs = false;
        if (GetWindowRect(hwnd, out var r))
        {
            var sw = Math.Max(640, GetSystemMetrics(SmCxScreen));
            var sh = Math.Max(480, GetSystemMetrics(SmCyScreen));
            isFs = (r.Right - r.Left) >= sw - 12 && (r.Bottom - r.Top) >= sh - 12;
        }

        return new PptForegroundWindowEvidence(hwnd, procName, classSb.ToString(), title, isFs);
    }

    private static string ReadTitle(nint hwnd)
    {
        var sb = new StringBuilder(256);
        var len = GetWindowTextW(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : string.Empty;
    }

    private static void SendKey(ushort vk)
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
