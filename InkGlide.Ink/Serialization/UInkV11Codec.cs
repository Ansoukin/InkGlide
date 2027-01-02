using InkGlide.Core.Models;
using InkGlide.Ink.Models;

namespace InkGlide.Ink.Serialization;

/// <summary>
/// 原生 UInk v11（version 11）标准核心子集编解码器：
/// 完整实现 Header(array 7)、Canvas(type 2)、Ink(type 3，相对位移坐标)、Shape(type 5)、Clear(type 6) 与增量追加写盘，
/// 完整读写标准 UInk v11 增量分块格式，并支撑崩溃与热更新恢复。
/// </summary>
public static class UInkV11Codec
{
    public const ushort FormatVersion = 11;
    private const ushort BlockTypeHeader = 0;
    private const ushort BlockTypeCanvas = 2;
    private const ushort BlockTypeInk = 3;
    private const ushort BlockTypeShape = 5;
    private const ushort BlockTypeClear = 6;

    /// <summary>
    /// 完整写出所有页面至标准 UInk v11 文件（原子替换，防止半写损坏）。
    /// </summary>
    public static void SaveDocument(string filePath, IReadOnlyList<InkCanvasPage> pages)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                SaveDocument(fs, pages);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, filePath, overwrite: true);
            tempPath = null;
        }
        finally
        {
            if (tempPath is not null)
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch
                {
                    // 忽略临时文件清理异常。
                }
            }
        }
    }

    public static void SaveDocument(Stream stream, IReadOnlyList<InkCanvasPage> pages)
    {
        var w = new CompactMessagePackWriter(stream);

        // Header（固定 7 元素数组）
        w.WriteArrayHeader(7);
        w.WriteUInt16(BlockTypeHeader);
        w.WriteUInt16(FormatVersion);
        w.WriteString(Guid.NewGuid().ToString("D"));
        w.WriteUInt32(1);
        w.WriteUInt32(1);
        w.WriteUInt32((uint)Math.Max(1, pages.Count));
        w.WriteUInt64((ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            WriteCanvasBlock(w, page, (uint)i, (uint)pages.Count);

            uint contentId = 0;
            uint undoId = 0;

            foreach (var stroke in page.Strokes)
            {
                if (stroke.Points.Count == 0) continue;
                WriteInkBlock(w, stroke, contentId++, undoId++);
            }

            foreach (var shape in page.Shapes)
            {
                WriteShapeBlock(w, shape, contentId++, undoId++);
            }
        }
    }

    /// <summary>
    /// 增量追加单条笔划至现有恢复文件并刷盘。
    /// </summary>
    public static void AppendStroke(string filePath, InkStroke stroke, uint contentId, uint undoId)
    {
        if (!File.Exists(filePath) || stroke.Points.Count == 0)
        {
            return;
        }

        using var fs = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.Read);
        var w = new CompactMessagePackWriter(fs);
        WriteInkBlock(w, stroke, contentId, undoId);
        fs.Flush(flushToDisk: true);
    }

    /// <summary>
    /// 增量追加清屏块（独立占用撤回编号）并刷盘。
    /// </summary>
    public static void AppendClear(string filePath, uint contentId, uint undoId)
    {
        if (!File.Exists(filePath))
        {
            return;
        }

        using var fs = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.Read);
        var w = new CompactMessagePackWriter(fs);
        w.WriteMapHeader(3);
        w.WriteString("type");
        w.WriteUInt16(BlockTypeClear);
        w.WriteString("contentId");
        w.WriteUInt32(contentId);
        w.WriteString("undoId");
        w.WriteUInt32(undoId);
        fs.Flush(flushToDisk: true);
    }

    /// <summary>
    /// 读取标准 UInk v11 文件并还原为可编辑页面列表；若尾部存在断电截断块，则保留已完整解码的前序内容。
    /// </summary>
    public static List<InkCanvasPage> LoadDocument(string filePath)
    {
        var bytes = File.ReadAllBytes(filePath);
        var reader = new CompactMessagePackReader(bytes);
        var pages = new List<InkCanvasPage>();
        InkCanvasPage? current = null;
        var decodedAnyBlock = false;

        while (!reader.IsEnd)
        {
            object? obj;
            try
            {
                obj = reader.ReadObject();
            }
            catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException)
            {
                if (decodedAnyBlock)
                {
                    break;
                }

                throw;
            }

            if (obj is List<object?> headerArr && headerArr.Count >= 2)
            {
                var headerType = headerArr[0] switch
                {
                    long l => (int)l,
                    ulong ul => (int)ul,
                    int iv => iv,
                    _ => -1
                };
                if (headerType == BlockTypeHeader)
                {
                    decodedAnyBlock = true;
                    continue;
                }
            }

            if (obj is not Dictionary<string, object?> map)
            {
                continue;
            }

            var blockType = ToInt(map, "type", -1);
            switch (blockType)
            {
                case BlockTypeCanvas:
                {
                    decodedAnyBlock = true;
                    var guid = ToStr(map, "pageGuid");
                    current = new InkCanvasPage
                    {
                        PageGuid = string.IsNullOrWhiteSpace(guid) ? Guid.NewGuid().ToString("D") : guid,
                        PageIndex = (uint)Math.Max(0, ToInt(map, "pageIndex", pages.Count)),
                        SlideId = map.ContainsKey("slideId") ? ToInt(map, "slideId", 0) : null
                    };
                    if (map.TryGetValue("viewport", out var vpObj) && vpObj is Dictionary<string, object?> vp)
                    {
                        current.ViewportX = ToFloat(vp, "x", 0f);
                        current.ViewportY = ToFloat(vp, "y", 0f);
                        current.ViewportScale = Math.Clamp(ToFloat(vp, "scale", 1f), 0.1f, 8f);
                    }
                    pages.Add(current);
                    break;
                }

                case BlockTypeInk:
                {
                    decodedAnyBlock = true;
                    current ??= CreateFallbackPage(pages);
                    var stroke = DecodeInkBlock(map);
                    if (stroke is not null && stroke.Points.Count > 0)
                    {
                        current.Strokes.Add(stroke);
                    }
                    break;
                }

                case BlockTypeShape:
                {
                    decodedAnyBlock = true;
                    current ??= CreateFallbackPage(pages);
                    var shape = DecodeShapeBlock(map);
                    if (shape is not null)
                    {
                        current.Shapes.Add(shape);
                    }
                    break;
                }

                case BlockTypeClear:
                {
                    decodedAnyBlock = true;
                    current?.Strokes.Clear();
                    current?.Shapes.Clear();
                    break;
                }
            }
        }

        if (pages.Count == 0)
        {
            pages.Add(new InkCanvasPage());
        }

        return pages;
    }

    private static InkCanvasPage CreateFallbackPage(List<InkCanvasPage> pages)
    {
        var p = new InkCanvasPage { PageIndex = (uint)pages.Count };
        pages.Add(p);
        return p;
    }

    private static void WriteCanvasBlock(CompactMessagePackWriter w, InkCanvasPage page, uint pageIndex, uint pageCount)
    {
        var fieldCount = 7 + (page.SlideId.HasValue ? 1 : 0);
        w.WriteMapHeader(fieldCount);
        w.WriteString("type");
        w.WriteUInt16(BlockTypeCanvas);
        w.WriteString("pageGuid");
        w.WriteString(page.PageGuid);
        w.WriteString("pageIndex");
        w.WriteUInt32(pageIndex);
        w.WriteString("pageNumber");
        w.WriteUInt32(pageCount);
        w.WriteString("layerIndex");
        w.WriteUInt32(0);
        w.WriteString("layerNumber");
        w.WriteUInt32(1);
        if (page.SlideId.HasValue)
        {
            w.WriteString("slideId");
            w.WriteInt32(page.SlideId.Value);
        }
        w.WriteString("viewport");
        w.WriteMapHeader(3);
        w.WriteString("x");
        w.WriteSingle(page.ViewportX);
        w.WriteString("y");
        w.WriteSingle(page.ViewportY);
        w.WriteString("scale");
        w.WriteSingle(page.ViewportScale);
    }

    private static void WriteInkBlock(CompactMessagePackWriter w, InkStroke stroke, uint contentId, uint undoId)
    {
        var inkType = stroke.PenType switch
        {
            PenToolType.Highlighter => 2,
            _ => 1
        };

        w.WriteMapHeader(8);
        w.WriteString("type");
        w.WriteUInt16(BlockTypeInk);
        w.WriteString("contentId");
        w.WriteUInt32(contentId);
        w.WriteString("undoId");
        w.WriteUInt32(undoId);
        w.WriteString("inkType");
        w.WriteInt32(inkType);
        w.WriteString("color");
        WriteColor(w, stroke.ColorArgb);
        w.WriteString("opacity");
        w.WriteSingle(stroke.Opacity);
        w.WriteString("texture");
        w.WriteInt32(0);
        w.WriteString("points");
        w.WriteArrayHeader(stroke.Points.Count);

        // 按 UInk v11 规范使用相对位移坐标（首点绝对，后续点为相对前一点的增量）
        float prevX = 0;
        float prevY = 0;
        for (var i = 0; i < stroke.Points.Count; i++)
        {
            var pt = stroke.Points[i];
            var dx = i == 0 ? pt.X : pt.X - prevX;
            var dy = i == 0 ? pt.Y : pt.Y - prevY;
            prevX = pt.X;
            prevY = pt.Y;

            w.WriteMapHeader(3);
            w.WriteString("x");
            w.WriteSingle(dx);
            w.WriteString("y");
            w.WriteSingle(dy);
            w.WriteString("width");
            w.WriteSingle(pt.Width);
        }
    }

    private static void WriteShapeBlock(CompactMessagePackWriter w, InkShapeElement shape, uint contentId, uint undoId)
    {
        var uinkShapeType = shape.Kind switch
        {
            GeometricShapeKind.Rectangle => 2,
            GeometricShapeKind.Ellipse => 4,
            GeometricShapeKind.Circle => 5,
            GeometricShapeKind.Triangle or GeometricShapeKind.Parallelogram => 6,
            _ => 0
        };

        w.WriteMapHeader(6);
        w.WriteString("type");
        w.WriteUInt16(BlockTypeShape);
        w.WriteString("contentId");
        w.WriteUInt32(contentId);
        w.WriteString("undoId");
        w.WriteUInt32(undoId);
        w.WriteString("shapeType");
        w.WriteInt32(uinkShapeType);
        w.WriteString("geometry");

        switch (uinkShapeType)
        {
            case 2:
            case 4:
                w.WriteMapHeader(4);
                w.WriteString("centerX");
                w.WriteSingle((shape.StartX + shape.EndX) * 0.5f);
                w.WriteString("centerY");
                w.WriteSingle((shape.StartY + shape.EndY) * 0.5f);
                w.WriteString("width");
                w.WriteSingle(MathF.Abs(shape.EndX - shape.StartX));
                w.WriteString("height");
                w.WriteSingle(MathF.Abs(shape.EndY - shape.StartY));
                break;

            case 5:
                w.WriteMapHeader(3);
                w.WriteString("centerX");
                w.WriteSingle((shape.StartX + shape.EndX) * 0.5f);
                w.WriteString("centerY");
                w.WriteSingle((shape.StartY + shape.EndY) * 0.5f);
                w.WriteString("radius");
                w.WriteSingle(MathF.Max(MathF.Abs(shape.EndX - shape.StartX), MathF.Abs(shape.EndY - shape.StartY)) * 0.5f);
                break;

            case 6 when shape.Vertices.Count >= 3:
                w.WriteMapHeader(1);
                w.WriteString("points");
                w.WriteArrayHeader(shape.Vertices.Count);
                foreach (var (vx, vy) in shape.Vertices)
                {
                    w.WriteMapHeader(2);
                    w.WriteString("x");
                    w.WriteSingle(vx);
                    w.WriteString("y");
                    w.WriteSingle(vy);
                }
                break;

            default:
                w.WriteMapHeader(1);
                w.WriteString("points");
                w.WriteArrayHeader(2);
                w.WriteMapHeader(2);
                w.WriteString("x");
                w.WriteSingle(shape.StartX);
                w.WriteString("y");
                w.WriteSingle(shape.StartY);
                w.WriteMapHeader(2);
                w.WriteString("x");
                w.WriteSingle(shape.EndX);
                w.WriteString("y");
                w.WriteSingle(shape.EndY);
                break;
        }

        w.WriteString("stroke");
        var strokeFields = shape.Kind is GeometricShapeKind.Arrow or GeometricShapeKind.DoubleArrow ? 4 : 3;
        w.WriteMapHeader(strokeFields);
        w.WriteString("color");
        WriteColor(w, shape.ColorArgb);
        w.WriteString("opacity");
        w.WriteSingle(shape.Opacity);
        w.WriteString("width");
        w.WriteSingle(shape.StrokeWidth);
        if (strokeFields == 4)
        {
            w.WriteString("endMarker");
            w.WriteInt32(1);
        }
    }

    private static void WriteColor(CompactMessagePackWriter w, uint argb)
    {
        w.WriteMapHeader(1);
        w.WriteString("fallback");
        w.WriteUInt32(argb & 0x00FFFFFF);
    }

    private static InkStroke? DecodeInkBlock(Dictionary<string, object?> map)
    {
        if (!map.TryGetValue("points", out var ptsObj) || ptsObj is not List<object?> rawPts || rawPts.Count == 0)
        {
            return null;
        }

        var inkType = ToInt(map, "inkType", 1);
        var colorRgb = ReadColorFallback(map.GetValueOrDefault("color"));
        var opacity = ToFloat(map, "opacity", 1f);
        var alpha = (uint)Math.Clamp((int)Math.Round(opacity * 255), 1, 255);

        var stroke = new InkStroke
        {
            UndoId = (uint)ToInt(map, "undoId", 0),
            PenType = inkType is 2 or 3 ? PenToolType.Highlighter : PenToolType.HardPen,
            ColorArgb = (alpha << 24) | colorRgb,
            Opacity = opacity
        };

        float accX = 0;
        float accY = 0;
        for (var i = 0; i < rawPts.Count; i++)
        {
            if (rawPts[i] is not Dictionary<string, object?> pm) continue;
            var dx = ToFloat(pm, "x", 0f);
            var dy = ToFloat(pm, "y", 0f);
            var width = Math.Clamp(ToFloat(pm, "width", 3f), 0.5f, 80f);
            accX = i == 0 ? dx : accX + dx;
            accY = i == 0 ? dy : accY + dy;
            stroke.Points.Add(new InkPoint(accX, accY, width));
        }

        return stroke;
    }

    private static InkShapeElement? DecodeShapeBlock(Dictionary<string, object?> map)
    {
        if (!map.TryGetValue("geometry", out var geoObj) || geoObj is not Dictionary<string, object?> geo)
        {
            return null;
        }

        var shapeType = ToInt(map, "shapeType", 0);
        uint colorRgb = 0x1E88E5;
        float opacity = 1f;
        float width = 3f;
        var hasEndMarker = false;

        if (map.TryGetValue("stroke", out var strokeObj) && strokeObj is Dictionary<string, object?> sm)
        {
            colorRgb = ReadColorFallback(sm.GetValueOrDefault("color"));
            opacity = ToFloat(sm, "opacity", 1f);
            width = ToFloat(sm, "width", 3f);
            hasEndMarker = ToInt(sm, "endMarker", 0) > 0;
        }

        var argb = 0xFF000000u | colorRgb;
        switch (shapeType)
        {
            case 2:
            case 4:
            {
                var cx = ToFloat(geo, "centerX", 0f);
                var cy = ToFloat(geo, "centerY", 0f);
                var w = ToFloat(geo, "width", 40f) * 0.5f;
                var h = ToFloat(geo, "height", 40f) * 0.5f;
                return new InkShapeElement
                {
                    Kind = shapeType == 2 ? GeometricShapeKind.Rectangle : GeometricShapeKind.Ellipse,
                    StartX = cx - w,
                    StartY = cy - h,
                    EndX = cx + w,
                    EndY = cy + h,
                    ColorArgb = argb,
                    StrokeWidth = width,
                    Opacity = opacity
                };
            }

            case 5:
            {
                var cx = ToFloat(geo, "centerX", 0f);
                var cy = ToFloat(geo, "centerY", 0f);
                var r = ToFloat(geo, "radius", 24f);
                return new InkShapeElement
                {
                    Kind = GeometricShapeKind.Circle,
                    StartX = cx - r,
                    StartY = cy - r,
                    EndX = cx + r,
                    EndY = cy + r,
                    ColorArgb = argb,
                    StrokeWidth = width,
                    Opacity = opacity
                };
            }

            case 6:
            {
                var verts = ReadShapePoints(geo);
                if (verts.Count < 3) return null;
                return new InkShapeElement
                {
                    Kind = verts.Count == 3 ? GeometricShapeKind.Triangle : GeometricShapeKind.Parallelogram,
                    Vertices = verts,
                    StartX = verts.Min(v => v.X),
                    StartY = verts.Min(v => v.Y),
                    EndX = verts.Max(v => v.X),
                    EndY = verts.Max(v => v.Y),
                    ColorArgb = argb,
                    StrokeWidth = width,
                    Opacity = opacity
                };
            }

            default:
            {
                var pts = ReadShapePoints(geo);
                if (pts.Count < 2) return null;
                return new InkShapeElement
                {
                    Kind = hasEndMarker ? GeometricShapeKind.Arrow : GeometricShapeKind.Line,
                    StartX = pts[0].X,
                    StartY = pts[0].Y,
                    EndX = pts[^1].X,
                    EndY = pts[^1].Y,
                    ColorArgb = argb,
                    StrokeWidth = width,
                    Opacity = opacity
                };
            }
        }
    }

    private static List<(float X, float Y)> ReadShapePoints(Dictionary<string, object?> geo)
    {
        var result = new List<(float X, float Y)>();
        if (geo.TryGetValue("points", out var obj) && obj is List<object?> list)
        {
            foreach (var item in list)
            {
                if (item is Dictionary<string, object?> pm)
                {
                    result.Add((ToFloat(pm, "x", 0f), ToFloat(pm, "y", 0f)));
                }
            }
        }
        return result;
    }

    private static uint ReadColorFallback(object? colorObj)
    {
        if (colorObj is Dictionary<string, object?> cm)
        {
            return (uint)ToInt(cm, "fallback", 0x1E1E1E) & 0x00FFFFFFu;
        }
        return 0x1E1E1E;
    }

    private static int ToInt(Dictionary<string, object?> map, string key, int fallback)
    {
        if (!map.TryGetValue(key, out var val) || val is null) return fallback;
        return val switch
        {
            long l => (int)l,
            ulong ul => (int)ul,
            int i => i,
            double d => (int)d,
            float f => (int)f,
            _ => fallback
        };
    }

    private static float ToFloat(Dictionary<string, object?> map, string key, float fallback)
    {
        if (!map.TryGetValue(key, out var val) || val is null) return fallback;
        return val switch
        {
            float f => f,
            double d => (float)d,
            long l => l,
            ulong ul => ul,
            int i => i,
            _ => fallback
        };
    }

    private static string ToStr(Dictionary<string, object?> map, string key) =>
        map.TryGetValue(key, out var val) ? val?.ToString() ?? string.Empty : string.Empty;
}
