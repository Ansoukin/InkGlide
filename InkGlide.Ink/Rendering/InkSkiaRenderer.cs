using InkGlide.Core.Models;
using InkGlide.Ink.Engine;
using InkGlide.Ink.Models;
using SkiaSharp;

namespace InkGlide.Ink.Rendering;

/// <summary>
/// 基于 Skia GPU 的高性能画布渲染器：
/// 支持教学底板与网格底纹、荧光笔单层防重叠叠加（SaveLayer 合成）、激光笔渐隐与点击波纹、
/// 几何图形（含箭头/圆心/2D与3D坐标系刻度）、套索选区与分设备光标绘制，并自动执行闲置图片缓存释放。
/// </summary>
public sealed class InkSkiaRenderer : IDisposable
{
    private readonly Dictionary<string, (SKBitmap Bitmap, DateTimeOffset LastUsedUtc)> _imageCache = new(StringComparer.Ordinal);
    private DateTimeOffset _lastCacheSweepUtc = DateTimeOffset.UtcNow;

    public void RenderPage(
        SKCanvas canvas,
        int pixelWidth,
        int pixelHeight,
        InkDocumentSession session,
        InkGlideSettings settings,
        bool drawOpaqueBackground,
        SKBitmap? customBackgroundBitmap = null,
        SKMatrix? customBackgroundTransform = null,
        SKColor? customBackdropColor = null,
        bool clearCanvas = true)
    {
        var page = session.CurrentPage;

        if (drawOpaqueBackground)
        {
            DrawBackgroundAndGrid(canvas, pixelWidth, pixelHeight, page);
        }
        else if (customBackdropColor.HasValue)
        {
            canvas.Clear(customBackdropColor.Value);
        }
        else if (clearCanvas)
        {
            canvas.Clear(SKColors.Transparent);
        }

        if (customBackgroundBitmap is not null)
        {
            canvas.Save();
            if (customBackgroundTransform.HasValue)
            {
                var mat = customBackgroundTransform.Value;
                canvas.Concat(in mat);
            }
            canvas.DrawBitmap(customBackgroundBitmap, 0, 0);
            canvas.Restore();
        }

        // 进入页面逻辑视口坐标系（墨迹、图形与图片随漫游缩放同步变换）
        canvas.Save();
        canvas.Translate(page.ViewportX, page.ViewportY);
        canvas.Scale(page.ViewportScale);

        // 1. 插入图片层
        foreach (var img in page.Images)
        {
            DrawImageElement(canvas, img);
        }

        // 2. 荧光笔层（开启防重叠时统一在独立图层以不透明笔划绘制，再一次性按 alpha 合成，绝不糊底）
        DrawHighlighterLayer(canvas, page.Strokes, session.ActivePointerStrokes, settings);

        // 3. 普通笔迹层（硬笔与软笔）
        foreach (var stroke in page.Strokes)
        {
            if (stroke.PenType == PenToolType.Highlighter) continue;
            DrawStroke(canvas, stroke, null, 1f);
        }

        // 4. 矢量几何图形层
        foreach (var shape in page.Shapes)
        {
            DrawShape(canvas, shape, isPreview: false);
        }

        // 5. 湿墨迹、前瞻预测尾段与笔尾停顿成图预览
        foreach (var active in session.ActivePointerStrokes)
        {
            if (active.IsPalmErasing) continue;

            if (active.SnappedPreview is not null)
            {
                DrawShape(canvas, active.SnappedPreview, isPreview: true);
            }
            else if (active.Stroke.PenType != PenToolType.Highlighter)
            {
                DrawStroke(canvas, active.Stroke, active.PredictedPoints, 1f);
            }
        }

        if (session.ActiveGeometricDrag is not null)
        {
            DrawShape(canvas, session.ActiveGeometricDrag, isPreview: true);
        }

        // 6. 激光笔渐隐尾迹与点击波纹
        DrawLaserEffects(canvas, session, settings);

        // 7. 套索虚线与选区外框
        DrawLassoAndSelection(canvas, session);

        canvas.Restore();

        // 8. 屏幕空间覆盖层：黑板擦实时指示框与分设备光标
        DrawEraserIndicator(canvas, session);
        DrawDeviceCursor(canvas, session, settings);

        SweepIdleImageCache(settings.PerformanceIdleTextureReleaseSec);
    }

    public static void DrawBackgroundAndGrid(SKCanvas canvas, int width, int height, InkCanvasPage page)
    {
        var bgColor = page.Background switch
        {
            WhiteboardBackgroundPreset.PureWhite => new SKColor(0xFF, 0xFF, 0xFF),
            WhiteboardBackgroundPreset.WarmEyeCare => new SKColor(0xF6, 0xF1, 0xE2),
            WhiteboardBackgroundPreset.DeepDark => new SKColor(0x16, 0x19, 0x1F),
            _ => new SKColor(0x16, 0x29, 0x24)
        };
        canvas.Clear(bgColor);

        if (page.Grid == WhiteboardGridPreset.None)
        {
            return;
        }

        var isDark = page.Background is WhiteboardBackgroundPreset.ClassicChalkGreen or WhiteboardBackgroundPreset.DeepDark;
        var gridColor = isDark ? new SKColor(255, 255, 255, 34) : new SKColor(30, 40, 60, 32);
        var accentGridColor = isDark ? new SKColor(255, 170, 170, 56) : new SKColor(220, 70, 70, 58);

        using var paint = new SKPaint
        {
            Color = gridColor,
            StrokeWidth = 1f,
            IsAntialias = false,
            Style = SKPaintStyle.Stroke
        };

        var step = Math.Clamp(36f * page.ViewportScale, 16f, 96f);
        var offsetX = ((page.ViewportX % step) + step) % step;
        var offsetY = ((page.ViewportY % step) + step) % step;

        switch (page.Grid)
        {
            case WhiteboardGridPreset.Dots:
                paint.Style = SKPaintStyle.Fill;
                for (var x = offsetX; x < width; x += step)
                {
                    for (var y = offsetY; y < height; y += step)
                    {
                        canvas.DrawCircle(x, y, 1.5f, paint);
                    }
                }
                break;

            case WhiteboardGridPreset.Grid:
                for (var x = offsetX; x < width; x += step)
                {
                    canvas.DrawLine(x, 0, x, height, paint);
                }
                for (var y = offsetY; y < height; y += step)
                {
                    canvas.DrawLine(0, y, width, y, paint);
                }
                break;

            case WhiteboardGridPreset.EnglishFourLine:
            {
                var lineGap = Math.Clamp(22f * page.ViewportScale, 12f, 44f);
                var groupHeight = lineGap * 5.2f;
                using var redPaint = new SKPaint { Color = accentGridColor, StrokeWidth = 1.1f };
                for (var y = 40f; y < height; y += groupHeight)
                {
                    canvas.DrawLine(0, y, width, y, paint);
                    canvas.DrawLine(0, y + lineGap, width, y + lineGap, paint);
                    canvas.DrawLine(0, y + lineGap * 2, width, y + lineGap * 2, redPaint);
                    canvas.DrawLine(0, y + lineGap * 3, width, y + lineGap * 3, paint);
                }
                break;
            }

            case WhiteboardGridPreset.TianZiGe:
            {
                var cell = Math.Clamp(72f * page.ViewportScale, 42f, 140f);
                using var dashEffect = SKPathEffect.CreateDash([4f, 4f], 0f);
                using var dashPaint = new SKPaint
                {
                    Color = gridColor,
                    StrokeWidth = 1f,
                    Style = SKPaintStyle.Stroke,
                    PathEffect = dashEffect
                };
                for (var x = offsetX; x < width; x += cell)
                {
                    canvas.DrawLine(x, 0, x, height, paint);
                    canvas.DrawLine(x + cell * 0.5f, 0, x + cell * 0.5f, height, dashPaint);
                }
                for (var y = offsetY; y < height; y += cell)
                {
                    canvas.DrawLine(0, y, width, y, paint);
                    canvas.DrawLine(0, y + cell * 0.5f, width, y + cell * 0.5f, dashPaint);
                }
                break;
            }
        }
    }

    private void DrawImageElement(SKCanvas canvas, InkImageElement img)
    {
        var bmp = GetOrDecodeBitmap(img);
        if (bmp is null) return;

        canvas.Save();
        var cx = img.X + img.Width * 0.5f;
        var cy = img.Y + img.Height * 0.5f;
        if (MathF.Abs(img.RotationDeg) > 0.01f)
        {
            canvas.RotateDegrees(img.RotationDeg, cx, cy);
        }
        if (img.FlipX || img.FlipY)
        {
            canvas.Scale(img.FlipX ? -1f : 1f, img.FlipY ? -1f : 1f, cx, cy);
        }
        canvas.DrawBitmap(bmp, new SKRect(img.X, img.Y, img.X + img.Width, img.Y + img.Height));
        canvas.Restore();
    }

    private static void DrawHighlighterLayer(
        SKCanvas canvas,
        IReadOnlyList<InkStroke> committedStrokes,
        IReadOnlyCollection<ActivePointerStroke> activePointers,
        InkGlideSettings settings)
    {
        var hasHighlighters = committedStrokes.Any(s => s.PenType == PenToolType.Highlighter) ||
                              activePointers.Any(a => !a.IsPalmErasing && a.Stroke.PenType == PenToolType.Highlighter);
        if (!hasHighlighters) return;

        if (settings.HighlighterNoOverlap)
        {
            var alphaByte = (byte)Math.Clamp((int)Math.Round(settings.HighlighterAlpha * 255), 35, 220);
            using var layerPaint = new SKPaint { Color = new SKColor(255, 255, 255, alphaByte) };
            canvas.SaveLayer(layerPaint);

            foreach (var st in committedStrokes)
            {
                if (st.PenType == PenToolType.Highlighter)
                {
                    DrawStroke(canvas, st, null, forceAlpha: 1f);
                }
            }
            foreach (var active in activePointers)
            {
                if (!active.IsPalmErasing && active.Stroke.PenType == PenToolType.Highlighter)
                {
                    DrawStroke(canvas, active.Stroke, active.PredictedPoints, forceAlpha: 1f);
                }
            }
            canvas.Restore();
        }
        else
        {
            foreach (var st in committedStrokes)
            {
                if (st.PenType == PenToolType.Highlighter)
                {
                    DrawStroke(canvas, st, null, forceAlpha: st.Opacity);
                }
            }
            foreach (var active in activePointers)
            {
                if (!active.IsPalmErasing && active.Stroke.PenType == PenToolType.Highlighter)
                {
                    DrawStroke(canvas, active.Stroke, active.PredictedPoints, forceAlpha: active.Stroke.Opacity);
                }
            }
        }
    }

    private static void DrawStroke(
        SKCanvas canvas,
        InkStroke stroke,
        IReadOnlyList<InkPoint>? predicted,
        float forceAlpha)
    {
        var pts = stroke.Points;
        if (pts.Count == 0) return;

        var baseColor = new SKColor(stroke.ColorArgb);
        var finalAlpha = (byte)Math.Clamp((int)Math.Round(forceAlpha * 255), 0, 255);
        var color = baseColor.WithAlpha(finalAlpha);

        using var paint = new SKPaint
        {
            Color = color,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeCap = stroke.PenType == PenToolType.Highlighter ? SKStrokeCap.Square : SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round
        };

        if (pts.Count == 1 && (predicted is null || predicted.Count == 0))
        {
            paint.Style = SKPaintStyle.Fill;
            canvas.DrawCircle(pts[0].X, pts[0].Y, MathF.Max(1f, pts[0].Width * 0.5f), paint);
            return;
        }

        if (stroke.PenType == PenToolType.SoftPen)
        {
            // 软笔逐段变宽绘制以还原自然笔锋粗细变化
            for (var i = 1; i < pts.Count; i++)
            {
                paint.StrokeWidth = (pts[i - 1].Width + pts[i].Width) * 0.5f;
                canvas.DrawLine(pts[i - 1].X, pts[i - 1].Y, pts[i].X, pts[i].Y, paint);
            }
        }
        else
        {
            paint.StrokeWidth = pts[0].Width;
            using var path = new SKPath();
            path.MoveTo(pts[0].X, pts[0].Y);
            for (var i = 1; i < pts.Count - 1; i++)
            {
                var midX = (pts[i].X + pts[i + 1].X) * 0.5f;
                var midY = (pts[i].Y + pts[i + 1].Y) * 0.5f;
                path.QuadTo(pts[i].X, pts[i].Y, midX, midY);
            }
            if (pts.Count > 1)
            {
                path.LineTo(pts[^1].X, pts[^1].Y);
            }
            if (predicted is { Count: > 0 })
            {
                foreach (var pp in predicted)
                {
                    path.LineTo(pp.X, pp.Y);
                }
            }
            canvas.DrawPath(path, paint);
        }

        if (stroke.IsSelected)
        {
            using var glow = new SKPaint
            {
                Color = new SKColor(0x00, 0x78, 0xD4, 110),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = pts[0].Width + 5f,
                StrokeCap = SKStrokeCap.Round
            };
            using var selPath = new SKPath();
            selPath.MoveTo(pts[0].X, pts[0].Y);
            for (var i = 1; i < pts.Count; i++) selPath.LineTo(pts[i].X, pts[i].Y);
            canvas.DrawPath(selPath, glow);
        }
    }

    private static void DrawShape(SKCanvas canvas, InkShapeElement shape, bool isPreview)
    {
        var baseColor = new SKColor(shape.ColorArgb);
        var alpha = (byte)Math.Clamp((int)Math.Round(shape.Opacity * (isPreview ? 225 : 255)), 0, 255);

        using var paint = new SKPaint
        {
            Color = baseColor.WithAlpha(alpha),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = shape.StrokeWidth,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round
        };

        using var pathEffect = shape.Kind switch
        {
            GeometricShapeKind.DashedLine or GeometricShapeKind.CenteredDashedCircle => SKPathEffect.CreateDash([12f, 8f], 0),
            GeometricShapeKind.DottedLine => SKPathEffect.CreateDash([2f, 9f], 0),
            _ => null
        };
        if (pathEffect is not null)
        {
            paint.PathEffect = pathEffect;
        }

        DrawShapeGeometry(canvas, shape, paint, includeFocalDots: true);

        if (shape.IsSelected && !isPreview)
        {
            // 与手绘笔迹保持一致，在图形本体之上叠加柔蓝选中光晕，确保深浅底板均清晰可见。
            using var glow = new SKPaint
            {
                Color = new SKColor(0x00, 0x78, 0xD4, 128),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = shape.StrokeWidth + 5.5f,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round
            };
            DrawShapeGeometry(canvas, shape, glow, includeFocalDots: false);
        }
    }

    private static void DrawShapeGeometry(SKCanvas canvas, InkShapeElement shape, SKPaint paint, bool includeFocalDots)
    {
        var rect = SKRect.Create(
            MathF.Min(shape.StartX, shape.EndX),
            MathF.Min(shape.StartY, shape.EndY),
            MathF.Abs(shape.EndX - shape.StartX),
            MathF.Abs(shape.EndY - shape.StartY));

        switch (shape.Kind)
        {
            case GeometricShapeKind.Line:
            case GeometricShapeKind.DashedLine:
            case GeometricShapeKind.DottedLine:
                canvas.DrawLine(shape.StartX, shape.StartY, shape.EndX, shape.EndY, paint);
                break;

            case GeometricShapeKind.Arrow:
                canvas.DrawLine(shape.StartX, shape.StartY, shape.EndX, shape.EndY, paint);
                DrawArrowHead(canvas, shape.StartX, shape.StartY, shape.EndX, shape.EndY, paint);
                break;

            case GeometricShapeKind.DoubleArrow:
                canvas.DrawLine(shape.StartX, shape.StartY, shape.EndX, shape.EndY, paint);
                DrawArrowHead(canvas, shape.StartX, shape.StartY, shape.EndX, shape.EndY, paint);
                DrawArrowHead(canvas, shape.EndX, shape.EndY, shape.StartX, shape.StartY, paint);
                break;

            case GeometricShapeKind.ParallelLines:
                DrawParallelLines(canvas, rect, paint);
                break;

            case GeometricShapeKind.Rectangle:
                canvas.DrawRect(rect, paint);
                break;

            case GeometricShapeKind.CenteredSquare:
            {
                var half = MathF.Max(MathF.Abs(shape.EndX - shape.StartX), MathF.Abs(shape.EndY - shape.StartY));
                var sq = new SKRect(shape.StartX - half, shape.StartY - half, shape.StartX + half, shape.StartY + half);
                canvas.DrawRect(sq, paint);
                if (includeFocalDots) DrawFocalDot(canvas, shape.StartX, shape.StartY, paint);
                break;
            }

            case GeometricShapeKind.Ellipse:
                canvas.DrawOval(rect, paint);
                break;

            case GeometricShapeKind.CenteredEllipse:
            case GeometricShapeKind.CenteredEllipseWithFocal:
            {
                var rx = MathF.Abs(shape.EndX - shape.StartX);
                var ry = MathF.Abs(shape.EndY - shape.StartY);
                var oval = new SKRect(shape.StartX - rx, shape.StartY - ry, shape.StartX + rx, shape.StartY + ry);
                canvas.DrawOval(oval, paint);
                if (includeFocalDots && shape.Kind == GeometricShapeKind.CenteredEllipseWithFocal)
                {
                    if (rx >= ry)
                    {
                        var c = MathF.Sqrt(MathF.Max(0f, rx * rx - ry * ry));
                        DrawFocalDot(canvas, shape.StartX - c, shape.StartY, paint);
                        DrawFocalDot(canvas, shape.StartX + c, shape.StartY, paint);
                    }
                    else
                    {
                        var c = MathF.Sqrt(MathF.Max(0f, ry * ry - rx * rx));
                        DrawFocalDot(canvas, shape.StartX, shape.StartY - c, paint);
                        DrawFocalDot(canvas, shape.StartX, shape.StartY + c, paint);
                    }
                }
                else if (includeFocalDots && shape.ShowCircleCenter && MathF.Max(rx, ry) >= 12f)
                {
                    DrawFocalDot(canvas, shape.StartX, shape.StartY, paint);
                }
                break;
            }

            case GeometricShapeKind.Circle:
            {
                var cx = rect.MidX;
                var cy = rect.MidY;
                var r = MathF.Max(rect.Width, rect.Height) * 0.5f;
                canvas.DrawCircle(cx, cy, r, paint);
                if (includeFocalDots && shape.ShowCircleCenter && r >= 14f)
                {
                    DrawFocalDot(canvas, cx, cy, paint);
                }
                break;
            }

            case GeometricShapeKind.CenteredCircle:
            case GeometricShapeKind.CenteredDashedCircle:
            {
                var r = float.Hypot(shape.EndX - shape.StartX, shape.EndY - shape.StartY);
                canvas.DrawCircle(shape.StartX, shape.StartY, r, paint);
                if (includeFocalDots && shape.ShowCircleCenter && r >= 12f)
                {
                    DrawFocalDot(canvas, shape.StartX, shape.StartY, paint);
                }
                break;
            }

            case GeometricShapeKind.Triangle:
            case GeometricShapeKind.Parallelogram:
                if (shape.Vertices.Count >= 3)
                {
                    using var poly = new SKPath();
                    poly.MoveTo(shape.Vertices[0].X, shape.Vertices[0].Y);
                    for (var i = 1; i < shape.Vertices.Count; i++)
                    {
                        poly.LineTo(shape.Vertices[i].X, shape.Vertices[i].Y);
                    }
                    poly.Close();
                    canvas.DrawPath(poly, paint);
                }
                break;

            case GeometricShapeKind.Axis2D:
                DrawDirectionalCoordinate(canvas, shape.StartX, shape.StartY, shape.EndX, shape.EndY, shortX: false, shortY: false, shape.ShowAxisTicks, paint);
                break;

            case GeometricShapeKind.CoordinateRight:
                DrawDirectionalCoordinate(canvas, shape.StartX, shape.StartY, shape.EndX, shape.EndY, shortX: true, shortY: false, shape.ShowAxisTicks, paint);
                break;

            case GeometricShapeKind.CoordinateTop:
                DrawDirectionalCoordinate(canvas, shape.StartX, shape.StartY, shape.EndX, shape.EndY, shortX: false, shortY: true, shape.ShowAxisTicks, paint);
                break;

            case GeometricShapeKind.CoordinateFirstQuadrant:
                DrawDirectionalCoordinate(canvas, shape.StartX, shape.StartY, shape.EndX, shape.EndY, shortX: true, shortY: true, shape.ShowAxisTicks, paint);
                break;

            case GeometricShapeKind.Axis3D:
                DrawDirectionalAxis3D(canvas, shape.StartX, shape.StartY, shape.EndX, shape.EndY, shape.ShowAxisTicks, paint);
                break;

            case GeometricShapeKind.Hyperbola:
            case GeometricShapeKind.HyperbolaWithFocal:
                DrawHyperbola(canvas, rect, includeFocalDots && shape.Kind == GeometricShapeKind.HyperbolaWithFocal, paint);
                break;

            case GeometricShapeKind.ParabolaUp:
                DrawParabolaUp(canvas, rect, paint);
                break;

            case GeometricShapeKind.ParabolaRight:
            case GeometricShapeKind.ParabolaRightWithFocal:
                DrawParabolaRight(canvas, rect, includeFocalDots && shape.Kind == GeometricShapeKind.ParabolaRightWithFocal, paint);
                break;

            case GeometricShapeKind.Cuboid:
                DrawCuboid(canvas, rect, paint);
                break;

            case GeometricShapeKind.Cylinder:
                DrawCylinder(canvas, rect, paint);
                break;

            case GeometricShapeKind.Cone:
                DrawCone(canvas, rect, paint);
                break;
        }
    }

    private static void DrawFocalDot(SKCanvas canvas, float x, float y, SKPaint strokePaint)
    {
        using var dot = new SKPaint { Color = strokePaint.Color, Style = SKPaintStyle.Fill, IsAntialias = true };
        canvas.DrawCircle(x, y, MathF.Max(2.8f, strokePaint.StrokeWidth * 0.95f), dot);
    }

    private static void DrawParallelLines(SKCanvas canvas, SKRect rect, SKPaint paint)
    {
        var h = MathF.Max(12f, rect.Height);
        for (var i = 0; i < 4; i++)
        {
            var y = rect.Top + h * (i / 3f);
            canvas.DrawLine(rect.Left, y, rect.Right, y, paint);
        }
    }

    // 坐标系以起点为原点、终点决定 X/Y 正半轴指向，支持向任意象限拖拽（含 Y 轴朝下与 X 轴朝左）。
    private static void DrawDirectionalCoordinate(
        SKCanvas canvas,
        float originX,
        float originY,
        float endX,
        float endY,
        bool shortX,
        bool shortY,
        bool showTicks,
        SKPaint paint)
    {
        var dx = endX - originX;
        var dy = endY - originY;
        var absDx = MathF.Abs(dx);
        var absDy = MathF.Abs(dy);
        if (absDx < 2f && absDy < 2f) return;

        var signX = dx >= 0f ? 1f : -1f;
        var signY = dy >= 0f ? 1f : -1f;

        var xStartX = shortX ? originX - signX * 24f : originX - dx;
        var yStartY = shortY ? originY - signY * 24f : originY - dy;

        if (absDx >= 2f)
        {
            canvas.DrawLine(xStartX, originY, endX, originY, paint);
            DrawArrowHead(canvas, xStartX, originY, endX, originY, paint);
        }

        if (absDy >= 2f)
        {
            canvas.DrawLine(originX, yStartY, originX, endY, paint);
            DrawArrowHead(canvas, originX, yStartY, originX, endY, paint);
        }

        if (showTicks)
        {
            const float step = 36f;
            if (absDx >= 2f)
            {
                DrawAxisTicks(canvas, originX, originY, xStartX, originY, endX, originY, 0f, 4.5f, step, paint);
            }
            if (absDy >= 2f)
            {
                DrawAxisTicks(canvas, originX, originY, originX, yStartY, originX, endY, 4.5f, 0f, step, paint);
            }
        }
    }

    private static void DrawDirectionalAxis3D(
        SKCanvas canvas,
        float originX,
        float originY,
        float endX,
        float endY,
        bool showTicks,
        SKPaint paint)
    {
        var dx = endX - originX;
        var dy = endY - originY;
        var absDx = MathF.Abs(dx);
        var absDy = MathF.Abs(dy);
        if (absDx < 2f && absDy < 2f) return;

        var signX = dx >= 0f ? 1f : -1f;
        var signY = dy >= 0f ? 1f : -1f;
        var dist = (absDx + absDy) * 0.5f;
        var zEndX = originX - signX * (dist / 1.76f);
        var zEndY = originY - signY * (dist / 1.76f);

        if (absDx >= 2f)
        {
            canvas.DrawLine(originX, originY, endX, originY, paint);
            DrawArrowHead(canvas, originX, originY, endX, originY, paint);
        }

        if (absDy >= 2f)
        {
            canvas.DrawLine(originX, originY, originX, endY, paint);
            DrawArrowHead(canvas, originX, originY, originX, endY, paint);
        }

        if (dist >= 4f)
        {
            canvas.DrawLine(originX, originY, zEndX, zEndY, paint);
            DrawArrowHead(canvas, originX, originY, zEndX, zEndY, paint);
        }

        if (showTicks)
        {
            const float step = 36f;
            if (absDx >= 2f)
            {
                DrawAxisTicks(canvas, originX, originY, originX, originY, endX, originY, 0f, 4.5f, step, paint);
            }
            if (absDy >= 2f)
            {
                DrawAxisTicks(canvas, originX, originY, originX, originY, originX, endY, 4.5f, 0f, step, paint);
            }
            if (dist >= 4f)
            {
                DrawAxisTicks(canvas, originX, originY, originX, originY, zEndX, zEndY, 3.2f, 3.2f, step, paint);
            }
        }
    }

    private static void DrawAxisTicks(
        SKCanvas canvas,
        float ox,
        float oy,
        float startX,
        float startY,
        float endX,
        float endY,
        float tickDx,
        float tickDy,
        float step,
        SKPaint paint)
    {
        var vx = endX - ox;
        var vy = endY - oy;
        var posLen = MathF.Sqrt(vx * vx + vy * vy);
        if (posLen < 4f) return;

        var ux = vx / posLen;
        var uy = vy / posLen;
        for (var d = step; d < posLen - 14f; d += step)
        {
            var px = ox + ux * d;
            var py = oy + uy * d;
            canvas.DrawLine(px - tickDx, py - tickDy, px + tickDx, py + tickDy, paint);
        }

        var nvx = startX - ox;
        var nvy = startY - oy;
        var negLen = MathF.Sqrt(nvx * nvx + nvy * nvy);
        if (negLen > step)
        {
            var nux = nvx / negLen;
            var nuy = nvy / negLen;
            for (var d = step; d < negLen - 10f; d += step)
            {
                var px = ox + nux * d;
                var py = oy + nuy * d;
                canvas.DrawLine(px - tickDx, py - tickDy, px + tickDx, py + tickDy, paint);
            }
        }
    }

    private static void DrawHyperbola(SKCanvas canvas, SKRect rect, bool showFocal, SKPaint paint)
    {
        var cx = rect.MidX;
        var cy = rect.MidY;
        var a = MathF.Max(8f, rect.Width * 0.22f);
        var halfH = MathF.Max(10f, rect.Height * 0.5f);
        var b = halfH * 0.55f;

        using var rightPath = new SKPath();
        using var leftPath = new SKPath();
        const int steps = 36;
        for (var i = 0; i <= steps; i++)
        {
            var t = -1.35f + (2.70f * i / steps);
            var rx = a * MathF.Cosh(t);
            var ry = b * MathF.Sinh(t);
            var clampedX = MathF.Min(rx, rect.Width * 0.5f);
            var clampedY = Math.Clamp(ry, -halfH, halfH);
            if (i == 0)
            {
                rightPath.MoveTo(cx + clampedX, cy + clampedY);
                leftPath.MoveTo(cx - clampedX, cy + clampedY);
            }
            else
            {
                rightPath.LineTo(cx + clampedX, cy + clampedY);
                leftPath.LineTo(cx - clampedX, cy + clampedY);
            }
        }
        canvas.DrawPath(rightPath, paint);
        canvas.DrawPath(leftPath, paint);

        if (showFocal)
        {
            var c = MathF.Min(rect.Width * 0.44f, MathF.Sqrt(a * a + b * b));
            DrawFocalDot(canvas, cx - c, cy, paint);
            DrawFocalDot(canvas, cx + c, cy, paint);
        }
    }

    private static void DrawParabolaUp(SKCanvas canvas, SKRect rect, SKPaint paint)
    {
        using var path = new SKPath();
        path.MoveTo(rect.Left, rect.Top);
        path.QuadTo(rect.MidX, rect.Bottom + rect.Height, rect.Right, rect.Top);
        canvas.DrawPath(path, paint);
    }

    private static void DrawParabolaRight(SKCanvas canvas, SKRect rect, bool showFocal, SKPaint paint)
    {
        using var path = new SKPath();
        path.MoveTo(rect.Right, rect.Top);
        path.QuadTo(rect.Left - rect.Width, rect.MidY, rect.Right, rect.Bottom);
        canvas.DrawPath(path, paint);

        if (showFocal)
        {
            var fx = rect.Left + rect.Width * 0.30f;
            DrawFocalDot(canvas, fx, rect.MidY, paint);
        }
    }

    private static void DrawCuboid(SKCanvas canvas, SKRect rect, SKPaint paint)
    {
        var dx = rect.Width * 0.24f;
        var dy = rect.Height * 0.22f;
        var front = new SKRect(rect.Left, rect.Top + dy, rect.Right - dx, rect.Bottom);
        var back = new SKRect(rect.Left + dx, rect.Top, rect.Right, rect.Bottom - dy);

        // 前面与可见顶面/右侧面实线棱
        canvas.DrawRect(front, paint);
        canvas.DrawLine(front.Left, front.Top, back.Left, back.Top, paint);
        canvas.DrawLine(front.Right, front.Top, back.Right, back.Top, paint);
        canvas.DrawLine(front.Right, front.Bottom, back.Right, back.Bottom, paint);
        canvas.DrawLine(back.Left, back.Top, back.Right, back.Top, paint);
        canvas.DrawLine(back.Right, back.Top, back.Right, back.Bottom, paint);

        // 背面三条不可见棱采用虚线表达立体透视
        using var dashEffect = SKPathEffect.CreateDash([8f, 6f], 0);
        using var dashed = paint.Clone();
        dashed.PathEffect = dashEffect;
        canvas.DrawLine(back.Left, back.Top, back.Left, back.Bottom, dashed);
        canvas.DrawLine(back.Left, back.Bottom, back.Right, back.Bottom, dashed);
        canvas.DrawLine(front.Left, front.Bottom, back.Left, back.Bottom, dashed);
    }

    private static void DrawCylinder(SKCanvas canvas, SKRect rect, SKPaint paint)
    {
        var ry = MathF.Max(6f, MathF.Min(rect.Height * 0.16f, rect.Width * 0.24f));
        var topOval = new SKRect(rect.Left, rect.Top, rect.Right, rect.Top + ry * 2f);
        var botOval = new SKRect(rect.Left, rect.Bottom - ry * 2f, rect.Right, rect.Bottom);

        canvas.DrawOval(topOval, paint);
        canvas.DrawLine(rect.Left, topOval.MidY, rect.Left, botOval.MidY, paint);
        canvas.DrawLine(rect.Right, topOval.MidY, rect.Right, botOval.MidY, paint);

        // 底面前半弧实线、后半弧虚线
        using var frontArc = new SKPath();
        frontArc.AddArc(botOval, 0, 180);
        canvas.DrawPath(frontArc, paint);

        using var dashEffect = SKPathEffect.CreateDash([8f, 6f], 0);
        using var dashed = paint.Clone();
        dashed.PathEffect = dashEffect;
        using var backArc = new SKPath();
        backArc.AddArc(botOval, 180, 180);
        canvas.DrawPath(backArc, dashed);
    }

    private static void DrawCone(SKCanvas canvas, SKRect rect, SKPaint paint)
    {
        var ry = MathF.Max(6f, MathF.Min(rect.Height * 0.16f, rect.Width * 0.24f));
        var botOval = new SKRect(rect.Left, rect.Bottom - ry * 2f, rect.Right, rect.Bottom);
        var apexX = rect.MidX;
        var apexY = rect.Top;

        canvas.DrawLine(apexX, apexY, rect.Left, botOval.MidY, paint);
        canvas.DrawLine(apexX, apexY, rect.Right, botOval.MidY, paint);

        using var frontArc = new SKPath();
        frontArc.AddArc(botOval, 0, 180);
        canvas.DrawPath(frontArc, paint);

        using var dashEffect = SKPathEffect.CreateDash([8f, 6f], 0);
        using var dashed = paint.Clone();
        dashed.PathEffect = dashEffect;
        using var backArc = new SKPath();
        backArc.AddArc(botOval, 180, 180);
        canvas.DrawPath(backArc, dashed);
    }

    private static void DrawArrowHead(SKCanvas canvas, float fromX, float fromY, float toX, float toY, SKPaint paint)
    {
        var angle = MathF.Atan2(toY - fromY, toX - fromX);
        var headLen = Math.Clamp(paint.StrokeWidth * 4.5f, 12f, 28f);
        const float spread = 0.45f;
        canvas.DrawLine(toX, toY, toX - headLen * MathF.Cos(angle - spread), toY - headLen * MathF.Sin(angle - spread), paint);
        canvas.DrawLine(toX, toY, toX - headLen * MathF.Cos(angle + spread), toY - headLen * MathF.Sin(angle + spread), paint);
    }

    private static void DrawLaserEffects(SKCanvas canvas, InkDocumentSession session, InkGlideSettings settings)
    {
        var nowMs = session.CurrentClockMs;
        var holdMs = Math.Max(300.0, settings.LaserHoldMs);
        const double fadeMs = 650.0;

        foreach (var stroke in session.ActiveLaserStrokes)
        {
            var age = nowMs - stroke.CreatedMs;
            float alpha = 1f;
            if (age > holdMs)
            {
                var t = (float)Math.Clamp((age - holdMs) / fadeMs, 0.0, 1.0);
                // Smoothstep 平滑渐隐
                alpha = 1f - (t * t * (3f - 2f * t));
            }

            if (alpha <= 0.01f) continue;

            // 外发光 + 亮白激光核心
            var glowStroke = stroke.Clone();
            for (var i = 0; i < glowStroke.Points.Count; i++)
            {
                var p = glowStroke.Points[i];
                glowStroke.Points[i] = new InkPoint(p.X, p.Y, p.Width * 2.2f);
            }
            DrawStroke(canvas, glowStroke, null, alpha * 0.38f);
            DrawStroke(canvas, stroke, null, alpha);
        }

        foreach (var ripple in session.ActiveLaserRipples)
        {
            var t = (float)Math.Clamp((nowMs - ripple.CreatedMs) / 600.0, 0.0, 1.0);
            var radius = 8f + t * 42f;
            var alpha = (byte)((1f - t) * 210);
            using var paint = new SKPaint
            {
                Color = new SKColor(ripple.ColorArgb).WithAlpha(alpha),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 2.5f * (1f - t * 0.5f),
                IsAntialias = true
            };
            canvas.DrawCircle(ripple.X, ripple.Y, radius, paint);
        }
    }

    private static void DrawLassoAndSelection(SKCanvas canvas, InkDocumentSession session)
    {
        var invScale = 1f / MathF.Max(0.1f, session.CurrentPage.ViewportScale);
        var accent = new SKColor(0x10, 0xB9, 0x81);

        if (session.LassoPolygon.Count >= 2)
        {
            using var dashEffect = SKPathEffect.CreateDash([7f * invScale, 5f * invScale], 0);
            using var paint = new SKPaint
            {
                Color = accent,
                StrokeWidth = 2.0f * invScale,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                PathEffect = dashEffect
            };
            using var path = new SKPath();
            path.MoveTo(session.LassoPolygon[0].X, session.LassoPolygon[0].Y);
            for (var i = 1; i < session.LassoPolygon.Count; i++)
            {
                path.LineTo(session.LassoPolygon[i].X, session.LassoPolygon[i].Y);
            }
            canvas.DrawPath(path, paint);
        }

        if (session.HasSelectedElements &&
            session.TryGetSelectionBounds(out var minX, out var minY, out var maxX, out var maxY))
        {
            var pad = 10f * invScale;
            var left = minX - pad;
            var top = minY - pad;
            var right = maxX + pad;
            var bottom = maxY + pad;
            var rect = new SKRect(left, top, right, bottom);

            // 青绿色实线自由变换外框
            using var border = new SKPaint
            {
                Color = accent,
                StrokeWidth = 1.8f * invScale,
                Style = SKPaintStyle.Stroke,
                IsAntialias = true
            };
            canvas.DrawRect(rect, border);

            // 顶部旋转连接杆 + 实心青绿白环旋转圆点手柄
            var midX = (left + right) * 0.5f;
            var rotY = top - 28f * invScale;
            canvas.DrawLine(midX, top, midX, rotY, border);

            var rotRadius = 7.2f * invScale;
            using var handleShadow = new SKPaint
            {
                Color = new SKColor(0, 0, 0, 72),
                Style = SKPaintStyle.Fill,
                IsAntialias = true
            };
            using var rotFill = new SKPaint { Color = accent, Style = SKPaintStyle.Fill, IsAntialias = true };
            using var rotRing = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 2.2f * invScale, IsAntialias = true };
            canvas.DrawCircle(midX, rotY + 1.2f * invScale, rotRadius + 0.8f * invScale, handleShadow);
            canvas.DrawCircle(midX, rotY, rotRadius, rotFill);
            canvas.DrawCircle(midX, rotY, rotRadius, rotRing);

            // 四角白底青边缩放圆点手柄
            var cornerRadius = 6.0f * invScale;
            using var cornerFill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
            using var cornerRing = new SKPaint { Color = accent, Style = SKPaintStyle.Stroke, StrokeWidth = 2.0f * invScale, IsAntialias = true };

            (float X, float Y)[] corners = [(left, top), (right, top), (left, bottom), (right, bottom)];
            foreach (var (hx, hy) in corners)
            {
                canvas.DrawCircle(hx, hy + 1.0f * invScale, cornerRadius + 0.6f * invScale, handleShadow);
                canvas.DrawCircle(hx, hy, cornerRadius, cornerFill);
                canvas.DrawCircle(hx, hy, cornerRadius, cornerRing);
            }

            // 旋转拖拽时在顶部手柄旁实时显示当前角度
            if (session.ActiveSelectionDragMode == SelectionDragMode.Rotate)
            {
                var degText = $"{MathF.Round(session.ActiveSelectionRotateDegrees):+0;-0;0}°";
                using var font = new SKFont(SKTypeface.Default, 12.5f * invScale);
                var textW = font.MeasureText(degText);
                var badgeW = textW + 14f * invScale;
                var badgeH = 22f * invScale;
                var badgeRect = new SKRect(midX + 14f * invScale, rotY - badgeH * 0.5f, midX + 14f * invScale + badgeW, rotY + badgeH * 0.5f);
                using var badgeBg = new SKPaint { Color = new SKColor(0x18, 0x18, 0x1B, 224), Style = SKPaintStyle.Fill, IsAntialias = true };
                using var badgeFg = new SKPaint { Color = SKColors.White, IsAntialias = true };
                canvas.DrawRoundRect(badgeRect, 6f * invScale, 6f * invScale, badgeBg);
                canvas.DrawText(degText, badgeRect.Left + 7f * invScale, badgeRect.MidY + 4.5f * invScale, font, badgeFg);
            }
        }
    }

    /// <summary>
    /// 渲染经典实体黑板擦视觉（米白本体 + 柔和投影 + 双道防滑握纹凹槽）：
    /// 仅在触摸按下屏幕或鼠标按下左键实际擦除时显现实体黑板擦，抬手立即隐去不遮挡课件与板书。
    /// </summary>
    private static void DrawEraserIndicator(SKCanvas canvas, InkDocumentSession session)
    {
        if (!session.HasActiveEraserIndicator) return;

        var cx = session.EraserIndicatorX;
        var cy = session.EraserIndicatorY;
        var r = session.EraserIndicatorRadiusPx;
        const byte alpha = 245;

        if (session.ActiveEraserMode == EraserToolMode.StrokeErase)
        {
            // 线条擦：45° 斜立双色小橡皮，左下角擦头对准落点坐标。
            canvas.Save();
            canvas.Translate(cx, cy);
            canvas.RotateDegrees(-45f);

            var totalW = 24f;
            var totalH = 14f;
            var bodyRect = new SKRect(0f, -totalH * 0.5f, totalW, totalH * 0.5f);
            var tipRect = new SKRect(0f, -totalH * 0.5f, totalW * 0.44f, totalH * 0.5f);
            var sleeveRect = new SKRect(totalW * 0.42f, -totalH * 0.5f, totalW, totalH * 0.5f);

            using var stBlur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 2.8f);
            using var stShadow = new SKPaint
            {
                Color = new SKColor(0, 0, 0, 88),
                Style = SKPaintStyle.Fill,
                IsAntialias = true,
                MaskFilter = stBlur
            };
            using var tipFill = new SKPaint { Color = new SKColor(0xF8, 0xF5, 0xF0, 250), Style = SKPaintStyle.Fill, IsAntialias = true };
            using var sleeveFill = new SKPaint { Color = new SKColor(0x3B, 0x82, 0xF6, 248), Style = SKPaintStyle.Fill, IsAntialias = true };
            using var outline = new SKPaint { Color = new SKColor(0x1E, 0x29, 0x3B, 220), Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f, IsAntialias = true };
            using var divider = new SKPaint { Color = new SKColor(0xFF, 0xFF, 0xFF, 160), Style = SKPaintStyle.Stroke, StrokeWidth = 1.0f, IsAntialias = true };

            canvas.DrawRoundRect(new SKRect(bodyRect.Left + 1.5f, bodyRect.Top + 2f, bodyRect.Right + 1.5f, bodyRect.Bottom + 2f), 3f, 3f, stShadow);
            canvas.DrawRoundRect(bodyRect, 3f, 3f, tipFill);
            canvas.Save();
            using var bodyClip = new SKRoundRect(bodyRect, 3f, 3f);
            canvas.ClipRoundRect(bodyClip);
            canvas.DrawRect(sleeveRect, sleeveFill);
            canvas.DrawLine(tipRect.Right, bodyRect.Top, tipRect.Right, bodyRect.Bottom, divider);
            canvas.Restore();
            canvas.DrawRoundRect(bodyRect, 3f, 3f, outline);
            canvas.Restore();
            return;
        }

        // 实体黑板擦通用材质（#FFF2EEEB 本体 + #FFCDCDCD 边框 + #FFD1CFCD 双凹槽握纹）
        using var dropBlur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4.5f);
        using var dropShadow = new SKPaint
        {
            Color = new SKColor(0, 0, 0, 96),
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
            MaskFilter = dropBlur
        };
        using var bodyFill = new SKPaint { Color = new SKColor(0xF2, 0xEE, 0xEB, alpha), Style = SKPaintStyle.Fill, IsAntialias = true };
        using var outerBorder = new SKPaint { Color = new SKColor(0xA6, 0xA6, 0xA6, alpha), Style = SKPaintStyle.Stroke, StrokeWidth = 1.6f, IsAntialias = true };
        using var innerBorder = new SKPaint { Color = new SKColor(0xFF, 0xFF, 0xFF, (byte)(alpha * 0.85)), Style = SKPaintStyle.Stroke, StrokeWidth = 1.0f, IsAntialias = true };
        using var grooveFill = new SKPaint { Color = new SKColor(0xD1, 0xCF, 0xCD, alpha), Style = SKPaintStyle.Fill, IsAntialias = true };
        using var grooveStroke = new SKPaint { Color = new SKColor(0x6F, 0x6F, 0x6F, (byte)(alpha * 0.35)), Style = SKPaintStyle.Stroke, StrokeWidth = 1.0f, IsAntialias = true };

        if (session.ActiveEraserMode == EraserToolMode.AreaCircle)
        {
            var radius = Math.Clamp(r, 18f, 120f);
            canvas.DrawCircle(cx, cy + 3f, radius + 1f, dropShadow);
            canvas.DrawCircle(cx, cy, radius, bodyFill);
            canvas.DrawCircle(cx, cy, radius - 1.2f, innerBorder);
            canvas.DrawCircle(cx, cy, radius, outerBorder);

            var grooveW = MathF.Max(3.5f, radius * 0.16f);
            var grooveH = MathF.Max(12f, radius * 0.72f);
            var grooveOffset = MathF.Max(4.5f, radius * 0.20f);
            DrawEraserGroove(canvas, cx - grooveOffset, cy, grooveW, grooveH, grooveFill, grooveStroke);
            DrawEraserGroove(canvas, cx + grooveOffset, cy, grooveW, grooveH, grooveFill, grooveStroke);
        }
        else
        {
            // 矩形黑板擦保持 38:56 实体宽长比例
            var halfH = Math.Clamp(r, 22f, 130f);
            var halfW = halfH * (38f / 56f);
            var corner = Math.Clamp(halfW * 0.22f, 5f, 12f);

            var shadowRect = new SKRect(cx - halfW, cy - halfH + 3.5f, cx + halfW, cy + halfH + 3.5f);
            var bodyRect = new SKRect(cx - halfW, cy - halfH, cx + halfW, cy + halfH);
            var innerRect = new SKRect(bodyRect.Left + 1.4f, bodyRect.Top + 1.4f, bodyRect.Right - 1.4f, bodyRect.Bottom - 1.4f);

            canvas.DrawRoundRect(shadowRect, corner, corner, dropShadow);
            canvas.DrawRoundRect(bodyRect, corner, corner, bodyFill);
            canvas.DrawRoundRect(innerRect, MathF.Max(2f, corner - 1f), MathF.Max(2f, corner - 1f), innerBorder);
            canvas.DrawRoundRect(bodyRect, corner, corner, outerBorder);

            var grooveW = MathF.Max(3.5f, halfW * 0.25f);
            var grooveH = MathF.Max(12f, halfH * 0.78f);
            var grooveOffset = MathF.Max(4.5f, halfW * 0.27f);
            DrawEraserGroove(canvas, cx - grooveOffset, cy, grooveW, grooveH, grooveFill, grooveStroke);
            DrawEraserGroove(canvas, cx + grooveOffset, cy, grooveW, grooveH, grooveFill, grooveStroke);
        }
    }

    private static void DrawEraserGroove(
        SKCanvas canvas,
        float cx,
        float cy,
        float w,
        float h,
        SKPaint fill,
        SKPaint stroke)
    {
        var rect = new SKRect(cx - w * 0.5f, cy - h * 0.5f, cx + w * 0.5f, cy + h * 0.5f);
        var radius = w * 0.5f;
        canvas.DrawRoundRect(rect, radius, radius, fill);
        canvas.DrawRoundRect(rect, radius, radius, stroke);
    }

    private static void DrawDeviceCursor(SKCanvas canvas, InkDocumentSession session, InkGlideSettings settings)
    {
        if (session.ActiveTool == CanvasWorkTool.Select || session.HasActiveEraserIndicator) return;

        var device = session.LastHoverDevice;
        var style = device switch
        {
            InputDeviceKind.Mouse => settings.MouseCursorStyle,
            InputDeviceKind.Touch => settings.TouchCursorStyle,
            InputDeviceKind.ScreenPen => settings.ScreenPenCursorStyle,
            InputDeviceKind.Tablet => settings.TabletCursorStyle,
            _ => CursorStyleKind.None
        };

        if (style is CursorStyleKind.None or CursorStyleKind.Arrow) return;

        // 屏幕笔或数位板落笔瞬间隐藏圆点不遮挡笔尖
        if (session.IsAnyPointerDown && style is CursorStyleKind.Dot or CursorStyleKind.HighlightDot)
        {
            var shouldHide = settings.HideDotOnContact switch
            {
                HideDotOnContactMode.ScreenPen => device == InputDeviceKind.ScreenPen,
                HideDotOnContactMode.Tablet => device == InputDeviceKind.Tablet,
                HideDotOnContactMode.Both => device is InputDeviceKind.ScreenPen or InputDeviceKind.Tablet,
                _ => false
            };
            if (shouldHide) return;
        }

        var alpha = (byte)Math.Clamp(settings.CursorOpacityPercent * 255 / 100, 30, 255);
        var radius = style is CursorStyleKind.HighlightDot or CursorStyleKind.HighlightPen ? 7f : 4.5f;
        using var fill = new SKPaint
        {
            Color = new SKColor(session.ActiveColorArgb).WithAlpha(alpha),
            Style = SKPaintStyle.Fill,
            IsAntialias = true
        };
        using var ring = new SKPaint
        {
            Color = new SKColor(255, 255, 255, alpha),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.5f,
            IsAntialias = true
        };
        canvas.DrawCircle(session.CursorX, session.CursorY, radius, fill);
        canvas.DrawCircle(session.CursorX, session.CursorY, radius, ring);
    }

    private SKBitmap? GetOrDecodeBitmap(InkImageElement img)
    {
        if (_imageCache.TryGetValue(img.Id, out var cached))
        {
            _imageCache[img.Id] = (cached.Bitmap, DateTimeOffset.UtcNow);
            return cached.Bitmap;
        }

        if (img.PngBytes.Length == 0) return null;
        var decoded = SKBitmap.Decode(img.PngBytes);
        if (decoded is null) return null;
        _imageCache[img.Id] = (decoded, DateTimeOffset.UtcNow);
        return decoded;
    }

    private void SweepIdleImageCache(int idleReleaseSeconds)
    {
        if (idleReleaseSeconds <= 0 || _imageCache.Count == 0) return;

        var now = DateTimeOffset.UtcNow;
        if ((now - _lastCacheSweepUtc).TotalSeconds < 15) return;
        _lastCacheSweepUtc = now;

        var expired = _imageCache
            .Where(kv => (now - kv.Value.LastUsedUtc).TotalSeconds > idleReleaseSeconds)
            .Select(kv => kv.Key)
            .ToList();
        foreach (var key in expired)
        {
            if (_imageCache.Remove(key, out var item))
            {
                item.Bitmap.Dispose();
            }
        }
    }

    public void Dispose()
    {
        foreach (var item in _imageCache.Values)
        {
            item.Bitmap.Dispose();
        }
        _imageCache.Clear();
    }
}
