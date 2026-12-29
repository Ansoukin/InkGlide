using InkGlide.Core.Models;
using InkGlide.Ink.Engine;
using InkGlide.Ink.Models;
using InkGlide.Ink.Rendering;
using SkiaSharp;

namespace InkGlide.Ink.Export;

/// <summary>
/// 板书高清导出服务：支持单页 PNG、全部页分卷 PNG、长图 PNG 与 Skia 原生多页矢量 PDF，
/// 并提供过期自动备份清理机制。
/// </summary>
public static class InkExportService
{
    public static byte[] RenderPageToPngBytes(
        InkDocumentSession session,
        InkGlideSettings settings,
        int width = 1920,
        int height = 1080,
        bool drawOpaqueBackground = true,
        SKBitmap? customBackground = null)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var renderer = new InkSkiaRenderer();
        renderer.RenderPage(surface.Canvas, width, height, session, settings, drawOpaqueBackground, customBackground);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static void ExportCurrentPagePng(
        string outputPath,
        InkDocumentSession session,
        InkGlideSettings settings,
        int width = 1920,
        int height = 1080,
        bool drawOpaqueBackground = true,
        SKBitmap? customBackground = null)
    {
        EnsureParentDirectory(outputPath);
        var bytes = RenderPageToPngBytes(session, settings, width, height, drawOpaqueBackground, customBackground);
        File.WriteAllBytes(outputPath, bytes);
    }

    public static void ExportAllPagesLongPng(
        string outputPath,
        InkDocumentSession session,
        InkGlideSettings settings,
        int pageWidth = 1920,
        int pageHeight = 1080)
    {
        EnsureParentDirectory(outputPath);
        var savedIdx = session.CurrentPageIndex;
        var count = Math.Max(1, session.Pages.Count);
        var totalHeight = pageHeight * count;

        using var surface = SKSurface.Create(new SKImageInfo(pageWidth, totalHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var renderer = new InkSkiaRenderer();
        try
        {
            for (var i = 0; i < count; i++)
            {
                session.SelectPage(i);
                surface.Canvas.Save();
                surface.Canvas.ClipRect(new SKRect(0, i * pageHeight, pageWidth, (i + 1) * pageHeight));
                surface.Canvas.Translate(0, i * pageHeight);
                renderer.RenderPage(surface.Canvas, pageWidth, pageHeight, session, settings, drawOpaqueBackground: true);
                surface.Canvas.Restore();
            }

            using var image = surface.Snapshot();
            using var data = image.Encode(SKEncodedImageFormat.Png, 95);
            using var fs = File.OpenWrite(outputPath);
            data.SaveTo(fs);
        }
        finally
        {
            session.SelectPage(savedIdx);
        }
    }

    public static void ExportAllPagesPdf(
        string outputPath,
        InkDocumentSession session,
        InkGlideSettings settings,
        int pageWidth = 1920,
        int pageHeight = 1080)
    {
        EnsureParentDirectory(outputPath);
        var savedIdx = session.CurrentPageIndex;
        var metadata = new SKDocumentPdfMetadata
        {
            Title = "InkGlide 课堂板书导出",
            Creator = "InkGlide",
            Creation = DateTime.Now
        };

        using var stream = File.Create(outputPath);
        using var pdf = SKDocument.CreatePdf(stream, metadata);
        using var renderer = new InkSkiaRenderer();
        try
        {
            for (var i = 0; i < session.Pages.Count; i++)
            {
                session.SelectPage(i);
                var pageCanvas = pdf.BeginPage(pageWidth, pageHeight);
                renderer.RenderPage(pageCanvas, pageWidth, pageHeight, session, settings, drawOpaqueBackground: true);
                pdf.EndPage();
            }
            pdf.Close();
        }
        finally
        {
            session.SelectPage(savedIdx);
        }
    }

    /// <summary>
    /// 将 BGRA32 原始像素数组编码为 PNG（供屏幕冻结截图、区域截屏与展台拍照复用）。
    /// </summary>
    public static byte[] EncodeBgraToPng(int width, int height, byte[] bgraPixels, bool compressIfLarge = false)
    {
        using var bmp = CreateBitmapFromBgra(width, height, bgraPixels);
        SKBitmap target = bmp;
        SKBitmap? resized = null;
        try
        {
            if (compressIfLarge && (width > 1920 || height > 1080))
            {
                var scale = Math.Min(1920.0 / width, 1080.0 / height);
                var nw = Math.Max(1, (int)Math.Round(width * scale));
                var nh = Math.Max(1, (int)Math.Round(height * scale));
                resized = bmp.Resize(new SKImageInfo(nw, nh, SKColorType.Bgra8888, SKAlphaType.Premul), SKSamplingOptions.Default);
                if (resized is not null) target = resized;
            }

            using var image = SKImage.FromBitmap(target);
            using var data = image.Encode(SKEncodedImageFormat.Png, 95);
            return data.ToArray();
        }
        finally
        {
            resized?.Dispose();
        }
    }

    public static SKBitmap CreateBitmapFromBgra(int width, int height, byte[] bgraPixels)
    {
        var bmp = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        var ptr = bmp.GetPixels();
        System.Runtime.InteropServices.Marshal.Copy(bgraPixels, 0, ptr, Math.Min(bgraPixels.Length, bmp.ByteCount));
        return bmp;
    }

    public static void PruneExpiredAutoSaves(string boardsDirectory, int retentionDays)
    {
        if (retentionDays <= 0 || !Directory.Exists(boardsDirectory)) return;

        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
        foreach (var file in Directory.EnumerateFiles(boardsDirectory, "*.uink", SearchOption.AllDirectories))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
            catch
            {
                // 跳过正在占用的文件。
            }
        }
    }

    private static void EnsureParentDirectory(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }
}
