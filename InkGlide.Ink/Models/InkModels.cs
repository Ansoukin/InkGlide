using InkGlide.Core.Models;

namespace InkGlide.Ink.Models;

public enum InputDeviceKind
{
    Mouse = 0,
    Touch = 1,
    ScreenPen = 2,
    Tablet = 3,
    Touchpad = 4
}

public enum CanvasWorkTool
{
    Select = 0,
    Pen = 1,
    Eraser = 2,
    Lasso = 3,
    Shape = 4
}

public enum GeometricShapeKind
{
    Line = 0,
    DashedLine = 1,
    Arrow = 2,
    DoubleArrow = 3,
    Rectangle = 4,
    Ellipse = 5,
    Circle = 6,
    Triangle = 7,
    Parallelogram = 8,
    Axis2D = 9,
    Axis3D = 10,
    DottedLine = 11,
    ParallelLines = 12,
    CenteredSquare = 13,
    CenteredCircle = 14,
    CenteredDashedCircle = 15,
    CenteredEllipse = 16,
    CenteredEllipseWithFocal = 17,
    CoordinateRight = 18,
    CoordinateTop = 19,
    CoordinateFirstQuadrant = 20,
    Hyperbola = 21,
    HyperbolaWithFocal = 22,
    ParabolaUp = 23,
    ParabolaRightWithFocal = 24,
    ParabolaRight = 25,
    Cuboid = 26,
    Cylinder = 27,
    Cone = 28
}

/// <summary>
/// 零堆分配值类型触控/笔尖采样点，供无锁通道高速传输。
/// </summary>
public readonly record struct ContactSample(
    uint PointerId,
    float X,
    float Y,
    double TimestampMs,
    float Pressure,
    float ContactWidthMm,
    float ContactHeightMm,
    InputDeviceKind DeviceKind,
    bool IsEraserTail,
    bool IsDown,
    bool IsUp);

/// <summary>
/// 画布坐标下的笔迹节点（含动态笔锋宽度）。
/// </summary>
public readonly record struct InkPoint(float X, float Y, float Width);

/// <summary>
/// 单条墨迹笔划模型。
/// </summary>
public sealed class InkStroke
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public uint UndoId { get; set; }
    public PenToolType PenType { get; set; } = PenToolType.HardPen;
    public uint ColorArgb { get; set; } = 0xFF1E1E1E;
    public float Opacity { get; set; } = 1f;
    public List<InkPoint> Points { get; set; } = [];
    public double CreatedMs { get; set; }
    public bool IsSelected { get; set; }

    public void Offset(float dx, float dy)
    {
        for (var i = 0; i < Points.Count; i++)
        {
            var p = Points[i];
            Points[i] = new InkPoint(p.X + dx, p.Y + dy, p.Width);
        }
    }

    public void ScaleAround(float cx, float cy, float scale)
    {
        for (var i = 0; i < Points.Count; i++)
        {
            var p = Points[i];
            Points[i] = new InkPoint(
                cx + (p.X - cx) * scale,
                cy + (p.Y - cy) * scale,
                Math.Clamp(p.Width * scale, 0.8f, 80f));
        }
    }

    public InkStroke Clone() => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        UndoId = UndoId,
        PenType = PenType,
        ColorArgb = ColorArgb,
        Opacity = Opacity,
        Points = [.. Points],
        CreatedMs = CreatedMs
    };
}

/// <summary>
/// 矢量几何图形元素（含由笔尾停顿矫正生成的图形，支持保留原手绘笔划用于两段撤回）。
/// </summary>
public sealed class InkShapeElement
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public uint UndoId { get; set; }
    public GeometricShapeKind Kind { get; set; } = GeometricShapeKind.Line;
    public float StartX { get; set; }
    public float StartY { get; set; }
    public float EndX { get; set; }
    public float EndY { get; set; }
    public List<(float X, float Y)> Vertices { get; set; } = [];
    public uint ColorArgb { get; set; } = 0xFF1E88E5;
    public float StrokeWidth { get; set; } = 3f;
    public float Opacity { get; set; } = 1f;
    public bool ShowCircleCenter { get; set; } = true;
    public bool ShowAxisTicks { get; set; } = true;
    public bool IsSelected { get; set; }

    /// <summary>
    /// 若该图形由自由手绘经停顿矫正生成，保留原始手绘笔划以支持两段式撤回。
    /// </summary>
    public InkStroke? OriginalRawStroke { get; set; }

    public void Offset(float dx, float dy)
    {
        StartX += dx;
        StartY += dy;
        EndX += dx;
        EndY += dy;
        for (var i = 0; i < Vertices.Count; i++)
        {
            Vertices[i] = (Vertices[i].X + dx, Vertices[i].Y + dy);
        }
    }

    public void ScaleAround(float cx, float cy, float scale)
    {
        StartX = cx + (StartX - cx) * scale;
        StartY = cy + (StartY - cy) * scale;
        EndX = cx + (EndX - cx) * scale;
        EndY = cy + (EndY - cy) * scale;
        for (var i = 0; i < Vertices.Count; i++)
        {
            Vertices[i] = (
                cx + (Vertices[i].X - cx) * scale,
                cy + (Vertices[i].Y - cy) * scale);
        }
    }

    public InkShapeElement Clone() => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        UndoId = UndoId,
        Kind = Kind,
        StartX = StartX,
        StartY = StartY,
        EndX = EndX,
        EndY = EndY,
        Vertices = [.. Vertices],
        ColorArgb = ColorArgb,
        StrokeWidth = StrokeWidth,
        Opacity = Opacity,
        ShowCircleCenter = ShowCircleCenter,
        ShowAxisTicks = ShowAxisTicks
    };
}

/// <summary>
/// 画布中插入的图片或截图元素。
/// </summary>
public sealed class InkImageElement
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public uint UndoId { get; set; }
    public string ResourceName { get; set; } = string.Empty;
    public byte[] PngBytes { get; set; } = [];
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public float RotationDeg { get; set; }
    public bool FlipX { get; set; }
    public bool FlipY { get; set; }
    public bool IsLockedBottom { get; set; }
    public bool IsSelected { get; set; }

    public InkImageElement Clone() => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        UndoId = UndoId,
        ResourceName = ResourceName,
        PngBytes = PngBytes,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height,
        RotationDeg = RotationDeg,
        FlipX = FlipX,
        FlipY = FlipY,
        IsLockedBottom = false
    };
}

/// <summary>
/// 激光笔点击波纹动画项。
/// </summary>
public readonly record struct LaserRipple(float X, float Y, double CreatedMs, uint ColorArgb);

/// <summary>
/// 单页画布模型（白板页、桌面批注层或 PPT 单页均复用同一结构）。
/// </summary>
public sealed class InkCanvasPage
{
    public string PageGuid { get; init; } = Guid.NewGuid().ToString("D");
    public uint PageIndex { get; set; }
    public int? SlideId { get; set; }
    public WhiteboardBackgroundPreset Background { get; set; } = WhiteboardBackgroundPreset.ClassicChalkGreen;
    public WhiteboardGridPreset Grid { get; set; } = WhiteboardGridPreset.None;
    public float ViewportX { get; set; }
    public float ViewportY { get; set; }
    public float ViewportScale { get; set; } = 1f;

    public List<InkStroke> Strokes { get; } = [];
    public List<InkShapeElement> Shapes { get; } = [];
    public List<InkImageElement> Images { get; } = [];

    public bool HasAnyContent => Strokes.Count > 0 || Shapes.Count > 0 || Images.Count > 0;
}
