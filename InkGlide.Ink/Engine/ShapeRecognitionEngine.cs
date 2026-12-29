using InkGlide.Core.Models;
using InkGlide.Ink.Models;

namespace InkGlide.Ink.Engine;

/// <summary>
/// 几何图形识别与端点吸附引擎：
/// 支持笔尾停顿触发（Hold-to-Snap）或抬笔自动识别直线、箭头、圆形/椭圆、三角形与矩形，
/// 并支持按学科白名单动态启停，防止语文/生物课堂圈划误触发。
/// </summary>
public static class ShapeRecognitionEngine
{
    public static bool IsShapeSnapAllowedForSubject(InkGlideSettings settings, string? currentSubjectName)
    {
        if (settings.ShapeSnapMode == ShapeSnapMode.Off)
        {
            return false;
        }

        if (!settings.ShapeSubjectAutoProfile || string.IsNullOrWhiteSpace(currentSubjectName))
        {
            return true;
        }

        return settings.ShapeSubjectAllowList.Any(s =>
            !string.IsNullOrWhiteSpace(s) &&
            currentSubjectName.Contains(s, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 尝试将一条手绘笔划识别为精准几何图形；未命中几何特征时返回 null 保留原手绘。
    /// </summary>
    public static InkShapeElement? TryRecognize(
        InkStroke rawStroke,
        IReadOnlyList<InkShapeElement> existingShapes,
        InkGlideSettings settings)
    {
        var pts = rawStroke.Points;
        if (pts.Count < 8)
        {
            return null;
        }

        var pathLen = ComputePathLength(pts);
        if (pathLen < 36f)
        {
            return null;
        }

        var first = pts[0];
        var last = pts[^1];
        var directDist = float.Hypot(last.X - first.X, last.Y - first.Y);
        var avgWidth = Math.Clamp(pts.Average(p => p.Width), 1.5f, 24f);

        // 1. 直线检测：总路径长度接近首尾直线距离，且最大垂直偏差小
        if (directDist > 28f && pathLen / directDist < 1.12f)
        {
            var maxDev = ComputeMaxDeviationFromLine(pts, first.X, first.Y, last.X, last.Y);
            if (maxDev < MathF.Max(10f, directDist * 0.055f))
            {
                var (sx, sy) = SnapEndpoint(first.X, first.Y, existingShapes, settings.ShapeEndpointSnapping);
                var (ex, ey) = SnapEndpoint(last.X, last.Y, existingShapes, settings.ShapeEndpointSnapping);
                // 接近水平或竖直时轻度吸附正交角
                if (MathF.Abs(ey - sy) < MathF.Abs(ex - sx) * 0.06f) ey = sy;
                else if (MathF.Abs(ex - sx) < MathF.Abs(ey - sy) * 0.06f) ex = sx;

                return new InkShapeElement
                {
                    Kind = GeometricShapeKind.Line,
                    StartX = sx,
                    StartY = sy,
                    EndX = ex,
                    EndY = ey,
                    ColorArgb = rawStroke.ColorArgb,
                    StrokeWidth = avgWidth,
                    Opacity = rawStroke.Opacity,
                    OriginalRawStroke = rawStroke.Clone()
                };
            }
        }

        // 2. 闭合图形检测：首尾距离较近
        var (minX, minY, maxX, maxY) = ComputeBounds(pts);
        var boxW = maxX - minX;
        var boxH = maxY - minY;
        var diag = float.Hypot(boxW, boxH);
        if (diag < 32f)
        {
            return null;
        }

        if (directDist <= MathF.Max(34f, diag * 0.28f))
        {
            // 2a. 圆 / 椭圆检测
            var cx = (minX + maxX) * 0.5f;
            var cy = (minY + maxY) * 0.5f;
            var rx = MathF.Max(8f, boxW * 0.5f);
            var ry = MathF.Max(8f, boxH * 0.5f);

            double ellipseErrSum = 0;
            foreach (var p in pts)
            {
                var nx = (p.X - cx) / rx;
                var ny = (p.Y - cy) / ry;
                ellipseErrSum += Math.Abs(Math.Sqrt(nx * nx + ny * ny) - 1.0);
            }
            var meanEllipseErr = ellipseErrSum / pts.Count;
            if (meanEllipseErr < 0.145)
            {
                var isCircle = Math.Abs(rx - ry) / Math.Max(rx, ry) < 0.20f;
                var r = (rx + ry) * 0.5f;
                return new InkShapeElement
                {
                    Kind = isCircle ? GeometricShapeKind.Circle : GeometricShapeKind.Ellipse,
                    StartX = isCircle ? cx - r : minX,
                    StartY = isCircle ? cy - r : minY,
                    EndX = isCircle ? cx + r : maxX,
                    EndY = isCircle ? cy + r : maxY,
                    ColorArgb = rawStroke.ColorArgb,
                    StrokeWidth = avgWidth,
                    Opacity = rawStroke.Opacity,
                    ShowCircleCenter = settings.ShapeShowCircleCenter,
                    OriginalRawStroke = rawStroke.Clone()
                };
            }

            // 2b. 多边形简化（Ramer-Douglas-Peucker）区分三角形与矩形
            var simplified = SimplifyRdp(pts, MathF.Max(10f, diag * 0.055f));
            if (simplified.Count >= 2 &&
                float.Hypot(simplified[0].X - simplified[^1].X, simplified[0].Y - simplified[^1].Y) < diag * 0.24f)
            {
                simplified.RemoveAt(simplified.Count - 1);
            }

            if (simplified.Count == 3)
            {
                return new InkShapeElement
                {
                    Kind = GeometricShapeKind.Triangle,
                    StartX = minX,
                    StartY = minY,
                    EndX = maxX,
                    EndY = maxY,
                    Vertices = simplified.Select(p => (p.X, p.Y)).ToList(),
                    ColorArgb = rawStroke.ColorArgb,
                    StrokeWidth = avgWidth,
                    Opacity = rawStroke.Opacity,
                    OriginalRawStroke = rawStroke.Clone()
                };
            }

            if (simplified.Count is 4 or 5)
            {
                return new InkShapeElement
                {
                    Kind = GeometricShapeKind.Rectangle,
                    StartX = minX,
                    StartY = minY,
                    EndX = maxX,
                    EndY = maxY,
                    ColorArgb = rawStroke.ColorArgb,
                    StrokeWidth = avgWidth,
                    Opacity = rawStroke.Opacity,
                    OriginalRawStroke = rawStroke.Clone()
                };
            }
        }

        return null;
    }

    private static (float X, float Y) SnapEndpoint(
        float x,
        float y,
        IReadOnlyList<InkShapeElement> existingShapes,
        bool enabled)
    {
        if (!enabled || existingShapes.Count == 0)
        {
            return (x, y);
        }

        const float snapRadius = 18f;
        var bestDist = snapRadius;
        var bestX = x;
        var bestY = y;

        foreach (var shape in existingShapes)
        {
            CheckCandidate(shape.StartX, shape.StartY);
            CheckCandidate(shape.EndX, shape.EndY);
            foreach (var v in shape.Vertices)
            {
                CheckCandidate(v.X, v.Y);
            }
        }

        return (bestX, bestY);

        void CheckCandidate(float cx, float cy)
        {
            var d = float.Hypot(cx - x, cy - y);
            if (d < bestDist)
            {
                bestDist = d;
                bestX = cx;
                bestY = cy;
            }
        }
    }

    private static float ComputePathLength(IReadOnlyList<InkPoint> pts)
    {
        float len = 0;
        for (var i = 1; i < pts.Count; i++)
        {
            len += float.Hypot(pts[i].X - pts[i - 1].X, pts[i].Y - pts[i - 1].Y);
        }
        return len;
    }

    private static float ComputeMaxDeviationFromLine(
        IReadOnlyList<InkPoint> pts,
        float x1,
        float y1,
        float x2,
        float y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var len = float.Hypot(dx, dy);
        if (len < 0.001f) return 0;

        float maxD = 0;
        foreach (var p in pts)
        {
            var d = MathF.Abs(dy * p.X - dx * p.Y + x2 * y1 - y2 * x1) / len;
            if (d > maxD) maxD = d;
        }
        return maxD;
    }

    private static (float MinX, float MinY, float MaxX, float MaxY) ComputeBounds(IReadOnlyList<InkPoint> pts)
    {
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        foreach (var p in pts)
        {
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }
        return (minX, minY, maxX, maxY);
    }

    private static List<InkPoint> SimplifyRdp(IReadOnlyList<InkPoint> points, float epsilon)
    {
        if (points.Count < 3)
        {
            return [.. points];
        }

        float maxDist = 0;
        var index = 0;
        var first = points[0];
        var last = points[^1];
        for (var i = 1; i < points.Count - 1; i++)
        {
            var d = DistanceToSegment(points[i], first, last);
            if (d > maxDist)
            {
                maxDist = d;
                index = i;
            }
        }

        if (maxDist > epsilon)
        {
            var left = SimplifyRdp(points.Take(index + 1).ToList(), epsilon);
            var right = SimplifyRdp(points.Skip(index).ToList(), epsilon);
            left.RemoveAt(left.Count - 1);
            left.AddRange(right);
            return left;
        }

        return [first, last];
    }

    private static float DistanceToSegment(InkPoint p, InkPoint a, InkPoint b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var lenSq = dx * dx + dy * dy;
        if (lenSq < 0.0001f)
        {
            return float.Hypot(p.X - a.X, p.Y - a.Y);
        }

        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lenSq, 0f, 1f);
        return float.Hypot(p.X - (a.X + t * dx), p.Y - (a.Y + t * dy));
    }
}
