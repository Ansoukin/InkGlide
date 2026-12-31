using System.Runtime.InteropServices;

namespace InkGlide.Platforms.Windows;

/// <summary>
/// 屏幕抓帧像素结果（BGRA32 预乘格式，可直接零拷贝包装进 SKBitmap）。
/// </summary>
public sealed record CapturedScreenFrame(
    int Width,
    int Height,
    int Left,
    int Top,
    byte[] BgraPixels,
    bool UsedMagnificationExclusion);

/// <summary>
/// 基于 Windows Magnification API 的无痕抓屏辅助器：
/// 在抓取桌面/视频底层画面时通过 MagSetWindowFilterList 自动排除 InkGlide 自身全部窗口，
/// 若在远程桌面或受限会话中 Magnification 初始化不可用，自动无痕降级至 GDI BitBlt。
/// </summary>
public static class MagnificationCaptureHelper
{
    private const uint MwFilterModeExclude = 0;
    private const uint Srccopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;
    private const int DibRgbColors = 0;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;
    private const uint WsChild = 0x40000000;
    private const uint WsPopup = 0x80000000;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExToolWindow = 0x00000080;

    [StructLayout(LayoutKind.Sequential)]
    private struct MagImageHeader
    {
        public uint Width;
        public uint Height;
        public Guid Format;
        public uint Stride;
        public uint Offset;
        public nuint CbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectStruct
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint BiSize;
        public int BiWidth;
        public int BiHeight;
        public ushort BiPlanes;
        public ushort BiBitCount;
        public uint BiCompression;
        public uint BiSizeImage;
        public int BiXPelsPerMeter;
        public int BiYPelsPerMeter;
        public uint BiClrUsed;
        public uint BiClrImportant;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool MagImageScalingCallback(
        nint hwnd,
        nint srcdata,
        MagImageHeader srcheader,
        nint destdata,
        MagImageHeader destheader,
        RectStruct unclipped,
        RectStruct clipped,
        nint dirty);

    [DllImport("Magnification.dll", SetLastError = true)]
    private static extern bool MagInitialize();

    [DllImport("Magnification.dll", SetLastError = true)]
    private static extern bool MagUninitialize();

    [DllImport("Magnification.dll", SetLastError = true)]
    private static extern bool MagSetWindowSource(nint hwnd, RectStruct rect);

    [DllImport("Magnification.dll", SetLastError = true)]
    private static extern bool MagSetWindowFilterList(nint hwnd, uint dwFilterMode, int count, nint[] pHWND);

    [DllImport("Magnification.dll", SetLastError = true)]
    private static extern bool MagSetImageScalingCallback(nint hwnd, MagImageScalingCallback? callback);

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
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hWnd, nint hDC);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint hdc, int nWidth, int nHeight);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint hObject);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(
        nint hdcDest,
        int nXDest,
        int nYDest,
        int nWidth,
        int nHeight,
        nint hdcSrc,
        int nXSrc,
        int nYSrc,
        uint dwRop);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        nint hdc,
        nint hbmp,
        uint uStartScan,
        uint cScanLines,
        byte[] lpvBits,
        ref BitmapInfoHeader lpbi,
        uint uUsage);

    /// <summary>
    /// 抓取主屏底层画面，优先使用 Magnification API 排除指定窗口列表，失败时自动降级 GDI BitBlt。
    /// </summary>
    public static CapturedScreenFrame CapturePrimaryScreen(IReadOnlyList<nint>? excludeWindows = null)
    {
        var width = Math.Max(640, GetSystemMetrics(SmCxScreen));
        var height = Math.Max(480, GetSystemMetrics(SmCyScreen));

        if (TryCaptureViaMagnification(0, 0, width, height, excludeWindows, out var magFrame) && magFrame is not null)
        {
            return magFrame;
        }

        return CaptureViaGdi(0, 0, width, height);
    }

    public static CapturedScreenFrame CaptureRegion(
        int left,
        int top,
        int width,
        int height,
        IReadOnlyList<nint>? excludeWindows = null)
    {
        var w = Math.Max(1, width);
        var h = Math.Max(1, height);
        if (TryCaptureViaMagnification(left, top, w, h, excludeWindows, out var magFrame) && magFrame is not null)
        {
            return magFrame;
        }

        return CaptureViaGdi(left, top, w, h);
    }

    /// <summary>
    /// 直接通过 GDI BitBlt 快速抓取指定虚拟桌面像素区域，适用于弹出窗口显现前的离线背景采样。
    /// </summary>
    public static CapturedScreenFrame CaptureRegionFastGdi(int left, int top, int width, int height)
    {
        var w = Math.Max(1, width);
        var h = Math.Max(1, height);
        return CaptureViaGdi(left, top, w, h);
    }

    private static bool TryCaptureViaMagnification(
        int left,
        int top,
        int width,
        int height,
        IReadOnlyList<nint>? excludeWindows,
        out CapturedScreenFrame? frame)
    {
        frame = null;
        var initialized = false;
        var hostHwnd = nint.Zero;
        var magHwnd = nint.Zero;

        try
        {
            if (!MagInitialize())
            {
                return false;
            }
            initialized = true;

            hostHwnd = CreateWindowExW(
                WsExLayered | WsExTransparent | WsExToolWindow,
                "STATIC",
                "InkGlideMagHost",
                WsPopup,
                left,
                top,
                width,
                height,
                nint.Zero,
                nint.Zero,
                nint.Zero,
                nint.Zero);
            if (hostHwnd == nint.Zero)
            {
                return false;
            }

            magHwnd = CreateWindowExW(
                0,
                "Magnifier",
                "InkGlideMagView",
                WsChild,
                0,
                0,
                width,
                height,
                hostHwnd,
                nint.Zero,
                nint.Zero,
                nint.Zero);
            if (magHwnd == nint.Zero)
            {
                return false;
            }

            if (excludeWindows is { Count: > 0 })
            {
                var valid = excludeWindows.Where(h => h != nint.Zero).ToArray();
                if (valid.Length > 0)
                {
                    _ = MagSetWindowFilterList(magHwnd, MwFilterModeExclude, valid.Length, valid);
                }
            }

            byte[]? capturedPixels = null;
            int capturedW = 0;
            int capturedH = 0;

            MagImageScalingCallback callback = (_, srcData, srcHeader, _, _, _, _, _) =>
            {
                if (srcData == nint.Zero || srcHeader.Width == 0 || srcHeader.Height == 0)
                {
                    return false;
                }

                var w = (int)srcHeader.Width;
                var h = (int)srcHeader.Height;
                var rowBytes = w * 4;
                var stride = (int)srcHeader.Stride;
                if (stride < rowBytes)
                {
                    return false;
                }

                var buffer = new byte[rowBytes * h];
                for (var y = 0; y < h; y++)
                {
                    Marshal.Copy(srcData + y * stride, buffer, y * rowBytes, rowBytes);
                }

                capturedW = w;
                capturedH = h;
                capturedPixels = buffer;
                return true;
            };

            if (!MagSetImageScalingCallback(magHwnd, callback))
            {
                return false;
            }

            var srcRect = new RectStruct
            {
                Left = left,
                Top = top,
                Right = left + width,
                Bottom = top + height
            };
            _ = MagSetWindowSource(magHwnd, srcRect);
            GC.KeepAlive(callback);

            if (capturedPixels is null || capturedW <= 0 || capturedH <= 0)
            {
                return false;
            }

            frame = new CapturedScreenFrame(capturedW, capturedH, left, top, capturedPixels, UsedMagnificationExclusion: true);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (magHwnd != nint.Zero)
            {
                _ = MagSetImageScalingCallback(magHwnd, null);
                _ = DestroyWindow(magHwnd);
            }
            if (hostHwnd != nint.Zero)
            {
                _ = DestroyWindow(hostHwnd);
            }
            if (initialized)
            {
                _ = MagUninitialize();
            }
        }
    }

    private static CapturedScreenFrame CaptureViaGdi(int left, int top, int width, int height)
    {
        var screenDc = GetDC(nint.Zero);
        var memDc = nint.Zero;
        var hBitmap = nint.Zero;
        var prevObj = nint.Zero;

        try
        {
            memDc = CreateCompatibleDC(screenDc);
            hBitmap = CreateCompatibleBitmap(screenDc, width, height);
            prevObj = SelectObject(memDc, hBitmap);
            _ = BitBlt(memDc, 0, 0, width, height, screenDc, left, top, Srccopy | CaptureBlt);

            var bmi = new BitmapInfoHeader
            {
                BiSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                BiWidth = width,
                BiHeight = -height, // 负高度请求自顶向下像素行序
                BiPlanes = 1,
                BiBitCount = 32,
                BiCompression = 0
            };

            var pixels = new byte[width * height * 4];
            _ = GetDIBits(memDc, hBitmap, 0, (uint)height, pixels, ref bmi, DibRgbColors);
            // 确保 Alpha 通道完全不透明
            for (var i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }

            return new CapturedScreenFrame(width, height, left, top, pixels, UsedMagnificationExclusion: false);
        }
        finally
        {
            if (prevObj != nint.Zero && memDc != nint.Zero)
            {
                _ = SelectObject(memDc, prevObj);
            }
            if (hBitmap != nint.Zero)
            {
                _ = DeleteObject(hBitmap);
            }
            if (memDc != nint.Zero)
            {
                _ = DeleteDC(memDc);
            }
            if (screenDc != nint.Zero)
            {
                _ = ReleaseDC(nint.Zero, screenDc);
            }
        }
    }
}
