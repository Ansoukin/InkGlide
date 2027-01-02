using InkGlide.Core.Models;
using SkiaSharp;

namespace InkGlide.Booth.Imaging;

/// <summary>
/// 零 OpenCV 的 Skia GPU 文档图像处理引擎：
/// 1. 基于 SkSL（SKRuntimeEffect）实现原图 / 增亮去阴影 / 黑白试卷增强三档实时滤镜；
/// 2. 纯 C# 高斯消元求解 3x3 单应性透视矩阵，通过 SKCanvas 硬件投影展开倾斜试卷。
/// </summary>
public sealed class BoothDocumentProcessor : IDisposable
{
    private const string BrightenDeShadowSkSl = """
        uniform shader image;
        half4 main(float2 coord) {
            half4 c = image.eval(coord);
            // 自适应抬升暗部并压缩阴影底灰，保留彩色红批注清晰度
            half lum = dot(c.rgb, half3(0.299, 0.587, 0.114));
            half lift = smoothstep(0.18, 0.85, lum);
            half3 boosted = mix(c.rgb * 1.12, pow(clamp(c.rgb, 0.0, 1.0), half3(0.76)) * 1.18, lift);
            boosted = clamp((boosted - 0.06) * 1.12, 0.0, 1.0);
            return half4(boosted, c.a);
        }
        """;

    private const string HighContrastPaperSkSl = """
        uniform shader image;
        half4 main(float2 coord) {
            half4 c = image.eval(coord);
            half lum = dot(c.rgb, half3(0.299, 0.587, 0.114));
            // 纸张漂白与印刷字迹高对比增强
            half paper = smoothstep(0.32, 0.74, lum);
            half3 mono = half3(paper);
            // 保留明显红/蓝批注色相便于讲评试卷
            half chroma = max(max(c.r, c.g), c.b) - min(min(c.r, c.g), c.b);
            half3 result = mix(mono, clamp(c.rgb * 1.15, 0.0, 1.0), smoothstep(0.22, 0.45, chroma));
            return half4(result, c.a);
        }
        """;

    private readonly SKRuntimeEffect? _brightenEffect;
    private readonly SKRuntimeEffect? _highContrastEffect;

    public BoothDocumentProcessor()
    {
        _brightenEffect = SKRuntimeEffect.CreateShader(BrightenDeShadowSkSl, out _);
        _highContrastEffect = SKRuntimeEffect.CreateShader(HighContrastPaperSkSl, out _);
    }

    /// <summary>
    /// 将源位图按指定旋转、镜像、四角透视锚点（归一化 0..1）与扫描滤镜渲染至目标位图。
    /// </summary>
    public SKBitmap ProcessDocument(
        SKBitmap source,
        BoothScanFilter filter,
        int rotationDegrees,
        bool mirrorHorizontal,
        bool mirrorVertical,
        IReadOnlyList<(float X, float Y)>? normalizedCorners = null)
    {
        var oriented = ApplyOrientation(source, rotationDegrees, mirrorHorizontal, mirrorVertical);
        SKBitmap? warped = null;
        SKBitmap? returned = null;

        try
        {
            warped = normalizedCorners is { Count: 4 } && !IsDefaultFullQuad(normalizedCorners)
                ? ApplyPerspectiveWarp(oriented, normalizedCorners)
                : oriented;

            if (filter == BoothScanFilter.Original)
            {
                returned = warped;
                return returned;
            }

            returned = ApplyScanFilter(warped, filter);
            return returned;
        }
        finally
        {
            if (warped is not null && !ReferenceEquals(warped, oriented) && !ReferenceEquals(warped, returned))
            {
                warped.Dispose();
            }
            if (!ReferenceEquals(oriented, source) && !ReferenceEquals(oriented, returned))
            {
                oriented.Dispose();
            }
        }
    }

    public SKBitmap ApplyScanFilter(SKBitmap source, BoothScanFilter filter)
    {
        var effect = filter switch
        {
            BoothScanFilter.BrightenDeShadow => _brightenEffect,
            BoothScanFilter.HighContrastPaper => _highContrastEffect,
            _ => null
        };

        var result = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(result);
        if (effect is null)
        {
            canvas.DrawBitmap(source, 0, 0);
            return result;
        }

        using var imgShader = SKShader.CreateBitmap(source);
        var children = new SKRuntimeEffectChildren(effect) { ["image"] = imgShader };
        using var shader = effect.ToShader(new SKRuntimeEffectUniforms(effect), children);
        using var paint = new SKPaint { Shader = shader };
        canvas.DrawRect(0, 0, source.Width, source.Height, paint);
        return result;
    }

    /// <summary>
    /// 纯 C# 求解 3x3 单应性透视矩阵，并通过 Skia GPU 硬件投影展开倾斜试卷。
    /// </summary>
    public static SKBitmap ApplyPerspectiveWarp(SKBitmap source, IReadOnlyList<(float X, float Y)> normalizedCorners)
    {
        var w = source.Width;
        var h = source.Height;
        var srcPts = new SKPoint[4]
        {
            new(normalizedCorners[0].X * w, normalizedCorners[0].Y * h),
            new(normalizedCorners[1].X * w, normalizedCorners[1].Y * h),
            new(normalizedCorners[2].X * w, normalizedCorners[2].Y * h),
            new(normalizedCorners[3].X * w, normalizedCorners[3].Y * h)
        };

        var dstPts = new SKPoint[4]
        {
            new(0, 0),
            new(w, 0),
            new(w, h),
            new(0, h)
        };

        if (!TrySolveHomography(srcPts, dstPts, out var matrix))
        {
            return CopyBitmap(source);
        }

        var output = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(output);
        canvas.Clear(SKColors.White);
        canvas.SetMatrix(matrix);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawBitmap(source, 0, 0, paint);
        return output;
    }

    /// <summary>
    /// 高斯主元消元法求解四对点映射的 3x3 投影变换矩阵（8 自由度，h33 = 1）。
    /// </summary>
    public static bool TrySolveHomography(SKPoint[] src, SKPoint[] dst, out SKMatrix matrix)
    {
        matrix = SKMatrix.Identity;
        if (src.Length != 4 || dst.Length != 4) return false;

        var a = new double[8, 9];
        for (var i = 0; i < 4; i++)
        {
            double x = src[i].X, y = src[i].Y;
            double u = dst[i].X, v = dst[i].Y;

            var r1 = i * 2;
            a[r1, 0] = x; a[r1, 1] = y; a[r1, 2] = 1;
            a[r1, 3] = 0; a[r1, 4] = 0; a[r1, 5] = 0;
            a[r1, 6] = -u * x; a[r1, 7] = -u * y; a[r1, 8] = u;

            var r2 = r1 + 1;
            a[r2, 0] = 0; a[r2, 1] = 0; a[r2, 2] = 0;
            a[r2, 3] = x; a[r2, 4] = y; a[r2, 5] = 1;
            a[r2, 6] = -v * x; a[r2, 7] = -v * y; a[r2, 8] = v;
        }

        for (var col = 0; col < 8; col++)
        {
            var pivot = col;
            var maxVal = Math.Abs(a[col, col]);
            for (var row = col + 1; row < 8; row++)
            {
                var v = Math.Abs(a[row, col]);
                if (v > maxVal)
                {
                    maxVal = v;
                    pivot = row;
                }
            }

            if (maxVal < 1e-9) return false;

            if (pivot != col)
            {
                for (var k = col; k < 9; k++)
                {
                    (a[col, k], a[pivot, k]) = (a[pivot, k], a[col, k]);
                }
            }

            var diag = a[col, col];
            for (var k = col; k < 9; k++) a[col, k] /= diag;

            for (var row = 0; row < 8; row++)
            {
                if (row == col) continue;
                var factor = a[row, col];
                for (var k = col; k < 9; k++) a[row, k] -= factor * a[col, k];
            }
        }

        matrix = new SKMatrix
        {
            ScaleX = (float)a[0, 8],
            SkewX = (float)a[1, 8],
            TransX = (float)a[2, 8],
            SkewY = (float)a[3, 8],
            ScaleY = (float)a[4, 8],
            TransY = (float)a[5, 8],
            Persp0 = (float)a[6, 8],
            Persp1 = (float)a[7, 8],
            Persp2 = 1f
        };
        return true;
    }

    public static SKBitmap ApplyOrientation(SKBitmap source, int rotationDegrees, bool mirrorH, bool mirrorV)
    {
        var normRot = ((rotationDegrees % 360) + 360) % 360;
        if (normRot == 0 && !mirrorH && !mirrorV)
        {
            return CopyBitmap(source);
        }

        var swapDims = normRot is 90 or 270;
        var outW = swapDims ? source.Height : source.Width;
        var outH = swapDims ? source.Width : source.Height;

        var result = new SKBitmap(new SKImageInfo(outW, outH, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(result);
        canvas.Translate(outW * 0.5f, outH * 0.5f);
        canvas.Scale(mirrorH ? -1f : 1f, mirrorV ? -1f : 1f);
        canvas.RotateDegrees(normRot);
        canvas.Translate(-source.Width * 0.5f, -source.Height * 0.5f);
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }

    private static bool IsDefaultFullQuad(IReadOnlyList<(float X, float Y)> c) =>
        MathF.Abs(c[0].X) < 0.01f && MathF.Abs(c[0].Y) < 0.01f &&
        MathF.Abs(c[1].X - 1f) < 0.01f && MathF.Abs(c[1].Y) < 0.01f &&
        MathF.Abs(c[2].X - 1f) < 0.01f && MathF.Abs(c[2].Y - 1f) < 0.01f &&
        MathF.Abs(c[3].X) < 0.01f && MathF.Abs(c[3].Y - 1f) < 0.01f;

    private static SKBitmap CopyBitmap(SKBitmap src)
    {
        var copy = new SKBitmap(src.Info);
        using var canvas = new SKCanvas(copy);
        canvas.DrawBitmap(src, 0, 0);
        return copy;
    }

    public void Dispose()
    {
        _brightenEffect?.Dispose();
        _highContrastEffect?.Dispose();
    }
}
