using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using InkGlide.Platforms.Windows;
using SkiaSharp;

namespace InkGlide.Desktop.Controls;

/// <summary>
/// 基于局部抓屏与 SkiaSharp 的离线磨砂背景生成器：
/// 对背景出血区域执行高斯模糊、饱和度补偿、Luminosity 亮度混合与半透明覆层合成，
/// 供固定尺寸透明弹出窗口直接贴图，避免系统合成器属性冲突。
/// </summary>
public static class AcrylicBackdropGenerator
{
    public static WriteableBitmap? CaptureFrostedBackdrop(
        int screenXpx,
        int screenYpx,
        int widthPx,
        int heightPx,
        double dpiScale,
        bool isDarkTheme)
    {
        if (widthPx <= 0 || heightPx <= 0) return null;

        try
        {
            var safeDpi = Math.Clamp(dpiScale, 0.75, 4.0);
            // 预留模糊核出血边距，确保卡片四边高斯模糊不出现暗边衰减。
            var padPx = Math.Clamp((int)Math.Ceiling(36.0 * safeDpi), 24, 96);
            var capW = widthPx + padPx * 2;
            var capH = heightPx + padPx * 2;

            var frame = MagnificationCaptureHelper.CaptureRegionFastGdi(
                screenXpx - padPx,
                screenYpx - padPx,
                capW,
                capH);
            if (frame.Width <= 0 || frame.Height <= 0 || frame.BgraPixels.Length < frame.Width * frame.Height * 4)
            {
                return null;
            }

            var srcInfo = new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var srcBitmap = new SKBitmap(srcInfo);
            Marshal.Copy(frame.BgraPixels, 0, srcBitmap.GetPixels(), frame.Width * frame.Height * 4);

            // 降采样 1/4 执行高斯模糊与饱和度补偿，降低单次采样耗时。
            var quarterW = Math.Max(1, (int)Math.Ceiling(frame.Width * 0.25));
            var quarterH = Math.Max(1, (int)Math.Ceiling(frame.Height * 0.25));
            var quarterInfo = new SKImageInfo(quarterW, quarterH, SKColorType.Bgra8888, SKAlphaType.Premul);

            using var blurSurface = SKSurface.Create(quarterInfo);
            if (blurSurface is null) return null;

            var sigma = (float)(8.0 * safeDpi);
            using var blurFilter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
            using var satFilter = CreateSaturationFilter(1.28f);
            using var blurPaint = new SKPaint
            {
                IsAntialias = true,
                ImageFilter = blurFilter,
                ColorFilter = satFilter
            };

            using var srcImage = SKImage.FromBitmap(srcBitmap);
            var linearSampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
            blurSurface.Canvas.DrawImage(
                srcImage,
                new SKRect(0, 0, frame.Width, frame.Height),
                new SKRect(0, 0, quarterW, quarterH),
                linearSampling,
                blurPaint);

            using var blurredImage = blurSurface.Snapshot();

            var dstInfo = new SKImageInfo(widthPx, heightPx, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var finalSurface = SKSurface.Create(dstInfo);
            if (finalSurface is null) return null;

            var canvas = finalSurface.Canvas;
            var cropRect = new SKRect(
                padPx * 0.25f,
                padPx * 0.25f,
                (padPx + widthPx) * 0.25f,
                (padPx + heightPx) * 0.25f);
            canvas.DrawImage(
                blurredImage,
                cropRect,
                new SKRect(0, 0, widthPx, heightPx),
                linearSampling);

            // Luminosity 亮度融合：保留背后壁纸真实色相与饱和度，同时统一可读明暗基准。
            using (var lumPaint = new SKPaint
            {
                BlendMode = SKBlendMode.Luminosity,
                Color = isDarkTheme
                    ? new SKColor(0x28, 0x28, 0x28, 0xDC)
                    : new SKColor(0xEE, 0xEE, 0xEE, 0xD4)
            })
            {
                canvas.DrawRect(0, 0, widthPx, heightPx, lumPaint);
            }

            // 叠加半透明覆层，保证前景文字在亮暗壁纸上均具备足够对比度。
            using (var tintPaint = new SKPaint
            {
                BlendMode = SKBlendMode.SrcOver,
                Color = isDarkTheme
                    ? new SKColor(0x22, 0x22, 0x22, 0x85)
                    : new SKColor(0xFC, 0xFC, 0xFC, 0x5C)
            })
            {
                canvas.DrawRect(0, 0, widthPx, heightPx, tintPaint);
            }

            var wb = new WriteableBitmap(
                new PixelSize(widthPx, heightPx),
                new Vector(96.0 * safeDpi, 96.0 * safeDpi),
                PixelFormat.Bgra8888,
                AlphaFormat.Premul);

            using (var fb = wb.Lock())
            {
                var ok = finalSurface.ReadPixels(dstInfo, fb.Address, fb.RowBytes, 0, 0);
                if (!ok)
                {
                    wb.Dispose();
                    return null;
                }
            }

            return wb;
        }
        catch
        {
            return null;
        }
    }

    private static SKColorFilter CreateSaturationFilter(float saturation)
    {
        var inv = 1.0f - saturation;
        var r = 0.2126f * inv;
        var g = 0.7152f * inv;
        var b = 0.0722f * inv;

        float[] matrix =
        [
            r + saturation, g,              b,              0, 0,
            r,              g + saturation, b,              0, 0,
            r,              g,              b + saturation, 0, 0,
            0,              0,              0,              1, 0
        ];
        return SKColorFilter.CreateColorMatrix(matrix);
    }
}
