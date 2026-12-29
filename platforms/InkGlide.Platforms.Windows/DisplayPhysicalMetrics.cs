using System.Runtime.InteropServices;

namespace InkGlide.Platforms.Windows;

/// <summary>
/// 显示器物理尺寸度量结果，用于手掌擦除面积阈值与断触接续物理毫米容差换算。
/// </summary>
public readonly record struct PhysicalScreenMetrics(
    int PixelWidth,
    int PixelHeight,
    double WidthMm,
    double HeightMm,
    double PixelsPerMmX,
    double PixelsPerMmY,
    double DiagonalInches,
    bool IsEstimated);

/// <summary>
/// 通过 Win32 设备能力读取显示器物理宽高（毫米），并支持按用户手动输入的对角线英寸数校正，
/// 解决 14 寸笔记本与 86 寸教室交互大屏的手掌接触面积与断触距离差异。
/// </summary>
public static class DisplayPhysicalMetrics
{
    private const int HorzSize = 4;
    private const int VertSize = 6;
    private const int HorzRes = 8;
    private const int VertRes = 10;
    private const int LogPixelsX = 88;
    private const int LogPixelsY = 90;

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hWnd, nint hDC);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(nint hdc, int nIndex);

    /// <summary>
    /// 获取当前主屏幕或目标窗口所在屏幕的物理尺寸度量。
    /// </summary>
    public static PhysicalScreenMetrics QueryMetrics(double? overrideDiagonalInches = null)
    {
        var hdc = GetDC(nint.Zero);
        try
        {
            var pxW = Math.Max(640, GetDeviceCaps(hdc, HorzRes));
            var pxH = Math.Max(480, GetDeviceCaps(hdc, VertRes));
            var rawMmW = GetDeviceCaps(hdc, HorzSize);
            var rawMmH = GetDeviceCaps(hdc, VertSize);
            var dpiX = Math.Max(96, GetDeviceCaps(hdc, LogPixelsX));
            var dpiY = Math.Max(96, GetDeviceCaps(hdc, LogPixelsY));

            if (overrideDiagonalInches is { } diagIn and >= 7.0 and <= 150.0)
            {
                var diagMm = diagIn * 25.4;
                var aspect = (double)pxW / pxH;
                var heightMm = diagMm / Math.Sqrt(1.0 + aspect * aspect);
                var widthMm = heightMm * aspect;
                return new PhysicalScreenMetrics(
                    pxW,
                    pxH,
                    widthMm,
                    heightMm,
                    pxW / widthMm,
                    pxH / heightMm,
                    diagIn,
                    IsEstimated: false);
            }

            // 过滤廉价投影或虚拟显卡返回的异常 EDID 物理尺寸（过小或比例严重畸变）
            var validEdid = rawMmW is >= 120 and <= 3500 && rawMmH is >= 80 and <= 2200;
            if (validEdid)
            {
                var pxAspect = (double)pxW / pxH;
                var mmAspect = (double)rawMmW / rawMmH;
                if (Math.Abs(pxAspect - mmAspect) / pxAspect > 0.35)
                {
                    validEdid = false;
                }
            }

            double finalMmW;
            double finalMmH;
            bool estimated;

            if (validEdid)
            {
                finalMmW = rawMmW;
                finalMmH = rawMmH;
                estimated = false;
            }
            else
            {
                finalMmW = pxW / (dpiX / 25.4);
                finalMmH = pxH / (dpiY / 25.4);
                estimated = true;
            }

            var diagonalInches = Math.Sqrt(finalMmW * finalMmW + finalMmH * finalMmH) / 25.4;
            return new PhysicalScreenMetrics(
                pxW,
                pxH,
                finalMmW,
                finalMmH,
                pxW / finalMmW,
                pxH / finalMmH,
                Math.Round(diagonalInches, 1),
                estimated);
        }
        finally
        {
            if (hdc != nint.Zero)
            {
                ReleaseDC(nint.Zero, hdc);
            }
        }
    }

    public static double ConvertPixelsToMm(double pixels, PhysicalScreenMetrics metrics)
    {
        var avg = (metrics.PixelsPerMmX + metrics.PixelsPerMmY) * 0.5;
        return avg > 0.01 ? pixels / avg : pixels / 3.78;
    }

    public static double ConvertMmToPixels(double mm, PhysicalScreenMetrics metrics)
    {
        var avg = (metrics.PixelsPerMmX + metrics.PixelsPerMmY) * 0.5;
        return avg > 0.01 ? mm * avg : mm * 3.78;
    }

    public static double ConvertPixelAreaToMm2(double widthPx, double heightPx, PhysicalScreenMetrics metrics)
    {
        var wMm = metrics.PixelsPerMmX > 0.01 ? widthPx / metrics.PixelsPerMmX : widthPx / 3.78;
        var hMm = metrics.PixelsPerMmY > 0.01 ? heightPx / metrics.PixelsPerMmY : heightPx / 3.78;
        return Math.Max(0, wMm * hMm);
    }
}
