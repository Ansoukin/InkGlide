using System.Diagnostics;
using System.Threading.Channels;
using InkGlide.Core.Models;
using InkGlide.Ink.Models;
using InkGlide.Ink.Serialization;

namespace InkGlide.Ink.Engine;

/// <summary>
/// 撤回/重做历史命令记录，原生支持笔尾停顿成图后的「两段式撤回」与清屏撤回。
/// </summary>
public abstract record InkUndoAction;

public sealed record AddStrokeAction(InkStroke Stroke) : InkUndoAction;
public sealed record AddShapeAction(InkShapeElement Shape) : InkUndoAction;
public sealed record AddImageAction(InkImageElement Image) : InkUndoAction;
public sealed record SnappedShapeAction(InkShapeElement SnappedShape, InkStroke OriginalRawStroke) : InkUndoAction;
public sealed record EraseAction(
    List<InkStroke> RemovedStrokes,
    List<InkShapeElement> RemovedShapes,
    List<InkStroke>? AddedSplitStrokes = null,
    List<InkImageElement>? RemovedImages = null) : InkUndoAction;
public sealed record ClearAction(List<InkStroke> ClearedStrokes, List<InkShapeElement> ClearedShapes, List<InkImageElement> ClearedImages) : InkUndoAction;
public sealed record CloneSelectionAction(List<InkStroke> AddedStrokes, List<InkShapeElement> AddedShapes, List<InkImageElement> AddedImages) : InkUndoAction;
public sealed record StrokeGeometrySnapshot(InkStroke Target, List<InkPoint> Points);
public sealed record ShapeGeometrySnapshot(InkShapeElement Target, float StartX, float StartY, float EndX, float EndY, List<(float X, float Y)> Vertices, float StrokeWidth);
public sealed record ImageGeometrySnapshot(InkImageElement Target, float X, float Y, float Width, float Height, float RotationDeg, bool FlipX, bool FlipY);
public sealed record SelectionGeometrySnapshot(
    List<StrokeGeometrySnapshot> Strokes,
    List<ShapeGeometrySnapshot> Shapes,
    List<ImageGeometrySnapshot> Images);
public sealed record TransformSelectionAction(SelectionGeometrySnapshot Before, SelectionGeometrySnapshot After) : InkUndoAction;

public enum SelectionDragMode
{
    None = 0,
    Move = 1,
    ScaleTopLeft = 2,
    ScaleTopRight = 3,
    ScaleBottomLeft = 4,
    ScaleBottomRight = 5,
    Rotate = 6
}

/// <summary>
/// 单一触控/笔尖正在进行中的湿墨迹状态。
/// </summary>
public sealed class ActivePointerStroke
{
    public uint PointerId { get; init; }
    public InputDeviceKind DeviceKind { get; init; }
    public bool IsEraserTail { get; init; }
    public bool IsPalmErasing { get; set; }
    public float ActiveEraserRadiusPx { get; set; } = 32f;
    public SpringStrokeModeler Modeler { get; } = new();
    public InkStroke Stroke { get; set; } = new();
    public List<InkPoint> PredictedPoints { get; } = [];
    public float AnchorHoldX { get; set; }
    public float AnchorHoldY { get; set; }
    public double HoldStartMs { get; set; }
    public InkShapeElement? SnappedPreview { get; set; }
    public List<InkStroke> ErasedStrokesThisDrag { get; } = [];
    public List<InkStroke> SplitAddedStrokesThisDrag { get; } = [];
    public List<InkShapeElement> ErasedShapesThisDrag { get; } = [];
}

/// <summary>
/// InkGlide 统一画布文档会话引擎（支撑桌面批注层、多页自由白板与 PPT 逐页墨迹）：
/// 封装无锁 ContactSample 通道、弹簧笔锋建模、断触接续、物理手掌擦、停顿成图两段撤回、
/// 套索选区、激光笔渐隐波纹、分设备漫游惯性与 UInk v11 崩溃恢复刷盘。
/// </summary>
public sealed class InkDocumentSession
{
    private const int MaxUndoDepth = 100;

    private readonly Channel<ContactSample> _sampleChannel = Channel.CreateUnbounded<ContactSample>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly object _recoveryFileSync = new();
    private readonly object _recoveryQueueSync = new();
    private long _recoveryVersion;
    private long _lastFlushedRecoveryVersion;
    private (string Path, List<InkCanvasPage> Snapshot, bool HasContent, long Version)? _pendingRecoveryJob;
    private bool _recoveryWorkerActive;

    private readonly Dictionary<uint, ActivePointerStroke> _activePointers = [];
    private readonly TouchReconnectTracker _reconnectTracker = new();
    private readonly PalmEraserDetector _palmDetector = new();
    private readonly Dictionary<string, BoundedUndoStack> _undoStacks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BoundedUndoStack> _redoStacks = new(StringComparer.Ordinal);
    private readonly List<LaserRipple> _laserRipples = [];
    private readonly List<InkStroke> _activeLaserStrokes = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private uint _nextContentId;
    private uint _nextUndoId;
    private string? _recoveryUinkPath;
    private string? _currentSubjectName;
    private double _lastEraserUseMs = -1;
    private float _pixelsPerMm = 3.78f;

    // 几何绘图拖拽预览
    private InkShapeElement? _activeGeometricDrag;

    // 套索圈选与选区自由变换（移动、四角缩放、顶部旋转手柄）
    private readonly List<(float X, float Y)> _lassoPolygon = [];
    private SelectionDragMode _selectionDragMode = SelectionDragMode.None;
    private SelectionGeometrySnapshot? _selectionDragStartSnapshot;
    private float _selectionDragAnchorX;
    private float _selectionDragAnchorY;
    private float _selectionDragStartBoxMinX;
    private float _selectionDragStartBoxMinY;
    private float _selectionDragStartBoxMaxX;
    private float _selectionDragStartBoxMaxY;
    private float _selectionDragStartAngleRad;
    private float _activeSelectionRotateDeg;

    public bool IsSelectionInteracting => _selectionDragMode != SelectionDragMode.None;
    public SelectionDragMode ActiveSelectionDragMode => _selectionDragMode;
    public float ActiveSelectionRotateDegrees => _activeSelectionRotateDeg;

    // 分设备漫游惯性
    private float _panVelocityX;
    private float _panVelocityY;
    private InputDeviceKind _lastPanDevice = InputDeviceKind.Touch;

    // 分设备实时光标状态
    public float CursorX { get; private set; }
    public float CursorY { get; private set; }
    public InputDeviceKind LastHoverDevice { get; private set; } = InputDeviceKind.Mouse;
    public bool IsAnyPointerDown => _activePointers.Count > 0;
    public bool HasActiveEraserIndicator { get; private set; }
    public float EraserIndicatorX { get; private set; }
    public float EraserIndicatorY { get; private set; }
    public float EraserIndicatorRadiusPx { get; private set; }

    private CanvasWorkTool _activeTool = CanvasWorkTool.Select;

    public List<InkCanvasPage> Pages { get; } = [];
    public int CurrentPageIndex { get; private set; }
    public InkCanvasPage CurrentPage => Pages[CurrentPageIndex];

    public CanvasWorkTool ActiveTool
    {
        get => _activeTool;
        set
        {
            if (_activeTool == value) return;
            _activeTool = value;
            // 每次主动切换工具时重置橡皮空闲计时，避免残留旧时间戳导致刚切入橡皮就误触发自动回跳画笔
            _lastEraserUseMs = -1;
            if (value != CanvasWorkTool.Eraser)
            {
                HasActiveEraserIndicator = false;
            }
        }
    }

    public float CurrentToolEraserRadiusPx => ComputeToolEraserRadiusPx();
    public PenToolType ActivePenType { get; set; } = PenToolType.HardPen;
    public EraserToolMode ActiveEraserMode { get; set; } = EraserToolMode.AreaBlock;
    public GeometricShapeKind ActiveShapeKind { get; set; } = GeometricShapeKind.Line;
    public uint ActiveColorArgb { get; set; } = 0xFFE53935;
    public float ActivePenWidthOverride { get; set; }
    public int ActiveEraserSizeLevel { get; set; } = 2;

    public IReadOnlyCollection<ActivePointerStroke> ActivePointerStrokes => _activePointers.Values;
    public IReadOnlyList<InkStroke> ActiveLaserStrokes => _activeLaserStrokes;
    public IReadOnlyList<LaserRipple> ActiveLaserRipples => _laserRipples;
    public InkShapeElement? ActiveGeometricDrag => _activeGeometricDrag;
    public IReadOnlyList<(float X, float Y)> LassoPolygon => _lassoPolygon;

    public bool CanUndo => GetUndoStack(CurrentPage.PageGuid).Count > 0;
    public bool CanRedo => GetRedoStack(CurrentPage.PageGuid).Count > 0;
    public bool HasSelectedElements =>
        CurrentPage.Strokes.Any(s => s.IsSelected) ||
        CurrentPage.Shapes.Any(s => s.IsSelected) ||
        CurrentPage.Images.Any(i => i.IsSelected);

    public double CurrentClockMs => _clock.Elapsed.TotalMilliseconds;

    public event Action? ContentMutated;
    public event Action<bool>? StrokeCommitted;
    public event Action<CanvasWorkTool>? ToolAutoSwitched;
    public event Action<string>? StatusHintRequested;

    public InkDocumentSession(InkGlideSettings? initialSettings = null)
    {
        var page = new InkCanvasPage
        {
            PageIndex = 0,
            Background = initialSettings?.WhiteboardDefaultBg ?? WhiteboardBackgroundPreset.ClassicChalkGreen,
            Grid = initialSettings?.WhiteboardDefaultGrid ?? WhiteboardGridPreset.None
        };
        Pages.Add(page);

        if (initialSettings is not null)
        {
            ActivePenType = initialSettings.DefaultPenType;
            ActiveEraserMode = initialSettings.DefaultEraserMode;
            ActiveEraserSizeLevel = initialSettings.EraserSizeLevel;
        }
    }

    public void ConfigureEnvironment(float pixelsPerMm, string? recoveryUinkPath, string? currentSubjectName = null)
    {
        _pixelsPerMm = Math.Clamp(pixelsPerMm, 1.0f, 30.0f);
        _recoveryUinkPath = recoveryUinkPath;
        _currentSubjectName = currentSubjectName;
    }

    public void SetCurrentSubject(string? subjectName) => _currentSubjectName = subjectName;

    public void EnqueueSample(in ContactSample sample) => _sampleChannel.Writer.TryWrite(sample);

    public void UpdateHoverCursor(float x, float y, InputDeviceKind device)
    {
        CursorX = x;
        CursorY = y;
        LastHoverDevice = device;
    }

    /// <summary>
    /// 每帧由渲染循环驱动：排空无锁输入通道、推进笔尾停顿成图判定、激光笔渐隐、橡皮自动切回与漫游惯性。
    /// 返回是否需要继续请求下一帧重绘。
    /// </summary>
    public bool TickFrame(InkGlideSettings settings, float deltaTimeSec)
    {
        var dirty = false;
        while (_sampleChannel.Reader.TryRead(out var sample))
        {
            ProcessSample(sample, settings);
            dirty = true;
        }

        var nowMs = CurrentClockMs;

        // 1. 笔尾停顿成图（Hold-to-Snap）实时检测
        if (settings.ShapeSnapMode == ShapeSnapMode.HoldToSnap &&
            ShapeRecognitionEngine.IsShapeSnapAllowedForSubject(settings, _currentSubjectName))
        {
            foreach (var active in _activePointers.Values)
            {
                if (active.IsPalmErasing || active.SnappedPreview is not null ||
                    active.Stroke.PenType is PenToolType.Highlighter or PenToolType.Laser)
                {
                    continue;
                }

                if (nowMs - active.HoldStartMs >= settings.ShapeHoldDelayMs && active.Stroke.Points.Count >= 10)
                {
                    var snapped = ShapeRecognitionEngine.TryRecognize(active.Stroke, CurrentPage.Shapes, settings);
                    if (snapped is not null)
                    {
                        active.SnappedPreview = snapped;
                        dirty = true;
                    }
                }
            }
        }

        // 2. 激光笔平滑渐隐（Active -> Hold -> Smoothstep Fade）与波纹生命周期
        var fadeDurationMs = 650.0;
        var totalLifeMs = Math.Max(300, settings.LaserHoldMs) + fadeDurationMs;
        for (var i = _activeLaserStrokes.Count - 1; i >= 0; i--)
        {
            var age = nowMs - _activeLaserStrokes[i].CreatedMs;
            if (age >= totalLifeMs)
            {
                _activeLaserStrokes.RemoveAt(i);
            }
            dirty = true;
        }

        for (var i = _laserRipples.Count - 1; i >= 0; i--)
        {
            if (nowMs - _laserRipples[i].CreatedMs >= 600.0)
            {
                _laserRipples.RemoveAt(i);
            }
            dirty = true;
        }

        // 3. 橡皮用完自动切回画笔
        if (ActiveTool == CanvasWorkTool.Eraser &&
            settings.EraserAutoSwitchBack &&
            !IsAnyPointerDown &&
            _lastEraserUseMs > 0 &&
            nowMs - _lastEraserUseMs >= settings.EraserAutoSwitchBackSec * 1000.0)
        {
            _lastEraserUseMs = -1;
            ActiveTool = CanvasWorkTool.Pen;
            ToolAutoSwitched?.Invoke(CanvasWorkTool.Pen);
            dirty = true;
        }

        // 4. 分设备画布漫游惯性衰减
        if (settings.PanInertiaEnabled && (MathF.Abs(_panVelocityX) > 4f || MathF.Abs(_panVelocityY) > 4f))
        {
            var deviceAllowed = _lastPanDevice switch
            {
                InputDeviceKind.Mouse => settings.PanInertiaDevices.HasFlag(PanInertiaDevices.Mouse),
                InputDeviceKind.Touchpad => settings.PanInertiaDevices.HasFlag(PanInertiaDevices.Touchpad),
                InputDeviceKind.Touch => settings.PanInertiaDevices.HasFlag(PanInertiaDevices.Touch),
                InputDeviceKind.ScreenPen or InputDeviceKind.Tablet => settings.PanInertiaDevices.HasFlag(PanInertiaDevices.Pen),
                _ => false
            };

            if (deviceAllowed)
            {
                CurrentPage.ViewportX += _panVelocityX * deltaTimeSec;
                CurrentPage.ViewportY += _panVelocityY * deltaTimeSec;
                var decay = MathF.Exp(-6.5f * deltaTimeSec);
                _panVelocityX *= decay;
                _panVelocityY *= decay;
                dirty = true;
            }
            else
            {
                _panVelocityX = 0;
                _panVelocityY = 0;
            }
        }

        return dirty || _activePointers.Count > 0 || _activeLaserStrokes.Count > 0 || _laserRipples.Count > 0;
    }

    public (float CanvasX, float CanvasY) ScreenToCanvas(float sx, float sy)
    {
        var scale = Math.Max(0.1f, CurrentPage.ViewportScale);
        return ((sx - CurrentPage.ViewportX) / scale, (sy - CurrentPage.ViewportY) / scale);
    }

    public void ApplyPan(float dx, float dy, InputDeviceKind device, float velocityX = 0, float velocityY = 0)
    {
        CurrentPage.ViewportX += dx;
        CurrentPage.ViewportY += dy;
        _lastPanDevice = device;
        _panVelocityX = velocityX;
        _panVelocityY = velocityY;
        ContentMutated?.Invoke();
    }

    public void ApplyZoom(float factor, float pivotScreenX, float pivotScreenY)
    {
        var prevScale = CurrentPage.ViewportScale;
        var nextScale = Math.Clamp(prevScale * factor, 0.25f, 5.0f);
        if (MathF.Abs(nextScale - prevScale) < 0.0001f) return;

        var ratio = nextScale / prevScale;
        CurrentPage.ViewportX = pivotScreenX - (pivotScreenX - CurrentPage.ViewportX) * ratio;
        CurrentPage.ViewportY = pivotScreenY - (pivotScreenY - CurrentPage.ViewportY) * ratio;
        CurrentPage.ViewportScale = nextScale;
        ContentMutated?.Invoke();
    }

    public void ResetViewport()
    {
        CurrentPage.ViewportX = 0;
        CurrentPage.ViewportY = 0;
        CurrentPage.ViewportScale = 1f;
        _panVelocityX = 0;
        _panVelocityY = 0;
        ContentMutated?.Invoke();
    }

    /// <summary>
    /// 取消当前尚未落笔提交的全部湿墨迹触点，用于双指手势接管瞬间避免首指残留误触短点。
    /// </summary>
    public void CancelActivePointers()
    {
        while (_sampleChannel.Reader.TryRead(out _)) { }
        _activePointers.Clear();
        _activeGeometricDrag = null;
        _lassoPolygon.Clear();
        _selectionDragMode = SelectionDragMode.None;
        _selectionDragStartSnapshot = null;
        HasActiveEraserIndicator = false;
    }

    /// <summary>
    /// 执行双指独立手势变换（支持分别启用平移、缩放与旋转）：
    /// 若当前存在套索选区，则变换作用于选中对象；否则平移与缩放作用于视口，旋转绕枢轴旋转整页板书内容。
    /// </summary>
    public void ApplyTwoFingerTransform(
        float dxScreen,
        float dyScreen,
        float scaleFactor,
        float rotationDeltaDeg,
        float pivotScreenX,
        float pivotScreenY,
        bool allowTranslate,
        bool allowZoom,
        bool allowRotate)
    {
        if (!allowTranslate && !allowZoom && !allowRotate) return;

        var hasSelection = HasSelectedElements;
        var (pivotCanvasX, pivotCanvasY) = ScreenToCanvas(pivotScreenX, pivotScreenY);
        var invScale = 1f / MathF.Max(0.1f, CurrentPage.ViewportScale);

        if (hasSelection)
        {
            var dxCanvas = allowTranslate ? dxScreen * invScale : 0f;
            var dyCanvas = allowTranslate ? dyScreen * invScale : 0f;
            var effScale = allowZoom ? Math.Clamp(scaleFactor, 0.5f, 2.0f) : 1f;
            var effRotDeg = allowRotate ? rotationDeltaDeg : 0f;
            TransformPageElements(
                selectedOnly: true,
                pivotCanvasX,
                pivotCanvasY,
                dxCanvas,
                dyCanvas,
                effScale,
                effRotDeg);
            ContentMutated?.Invoke();
            return;
        }

        if (allowTranslate && (MathF.Abs(dxScreen) > 0.01f || MathF.Abs(dyScreen) > 0.01f))
        {
            ApplyPan(dxScreen, dyScreen, InputDeviceKind.Touch, dxScreen * 18f, dyScreen * 18f);
        }

        if (allowZoom && MathF.Abs(scaleFactor - 1f) > 0.002f)
        {
            ApplyZoom(scaleFactor, pivotScreenX, pivotScreenY);
        }

        if (allowRotate && MathF.Abs(rotationDeltaDeg) > 0.05f)
        {
            var (rotPivotX, rotPivotY) = ScreenToCanvas(pivotScreenX, pivotScreenY);
            TransformPageElements(
                selectedOnly: false,
                rotPivotX,
                rotPivotY,
                dxCanvas: 0f,
                dyCanvas: 0f,
                scale: 1f,
                rotationDeg: rotationDeltaDeg);
            ContentMutated?.Invoke();
        }
    }

    private void TransformPageElements(
        bool selectedOnly,
        float pivotX,
        float pivotY,
        float dxCanvas,
        float dyCanvas,
        float scale,
        float rotationDeg)
    {
        var rad = rotationDeg * (MathF.PI / 180f);
        var cos = MathF.Cos(rad);
        var sin = MathF.Sin(rad);

        (float X, float Y) MapPoint(float x, float y)
        {
            var rx = (x - pivotX) * scale;
            var ry = (y - pivotY) * scale;
            var nx = rx * cos - ry * sin + pivotX + dxCanvas;
            var ny = rx * sin + ry * cos + pivotY + dyCanvas;
            return (nx, ny);
        }

        foreach (var stroke in CurrentPage.Strokes)
        {
            if (selectedOnly && !stroke.IsSelected) continue;
            for (var i = 0; i < stroke.Points.Count; i++)
            {
                var p = stroke.Points[i];
                var (nx, ny) = MapPoint(p.X, p.Y);
                stroke.Points[i] = new InkPoint(nx, ny, Math.Clamp(p.Width * scale, 0.8f, 96f));
            }
        }

        foreach (var shape in CurrentPage.Shapes)
        {
            if (selectedOnly && !shape.IsSelected) continue;
            var (sx, sy) = MapPoint(shape.StartX, shape.StartY);
            var (ex, ey) = MapPoint(shape.EndX, shape.EndY);
            shape.StartX = sx;
            shape.StartY = sy;
            shape.EndX = ex;
            shape.EndY = ey;
            for (var i = 0; i < shape.Vertices.Count; i++)
            {
                var (vx, vy) = MapPoint(shape.Vertices[i].X, shape.Vertices[i].Y);
                shape.Vertices[i] = (vx, vy);
            }
            shape.StrokeWidth = Math.Clamp(shape.StrokeWidth * scale, 0.8f, 48f);
        }

        foreach (var img in CurrentPage.Images)
        {
            if (selectedOnly && !img.IsSelected) continue;
            if (!selectedOnly && img.IsLockedBottom) continue;
            var cx = img.X + img.Width * 0.5f;
            var cy = img.Y + img.Height * 0.5f;
            var (ncx, ncy) = MapPoint(cx, cy);
            img.Width = Math.Clamp(img.Width * scale, 32f, 4096f);
            img.Height = Math.Clamp(img.Height * scale, 32f, 4096f);
            img.X = ncx - img.Width * 0.5f;
            img.Y = ncy - img.Height * 0.5f;
            img.RotationDeg = (img.RotationDeg + rotationDeg) % 360f;
        }
    }

    public int AddPage(WhiteboardBackgroundPreset? bg = null, WhiteboardGridPreset? grid = null)
    {
        var page = new InkCanvasPage
        {
            PageIndex = (uint)Pages.Count,
            Background = bg ?? CurrentPage.Background,
            Grid = grid ?? CurrentPage.Grid
        };
        Pages.Add(page);
        CurrentPageIndex = Pages.Count - 1;
        ContentMutated?.Invoke();
        return CurrentPageIndex;
    }

    public int DuplicateCurrentPage()
    {
        var src = CurrentPage;
        var copy = new InkCanvasPage
        {
            PageIndex = (uint)Pages.Count,
            Background = src.Background,
            Grid = src.Grid,
            ViewportX = src.ViewportX,
            ViewportY = src.ViewportY,
            ViewportScale = src.ViewportScale
        };
        foreach (var st in src.Strokes) copy.Strokes.Add(st.Clone());
        foreach (var sh in src.Shapes) copy.Shapes.Add(sh.Clone());
        foreach (var im in src.Images)
        {
            copy.Images.Add(new InkImageElement
            {
                ResourceName = im.ResourceName,
                PngBytes = im.PngBytes,
                X = im.X,
                Y = im.Y,
                Width = im.Width,
                Height = im.Height,
                RotationDeg = im.RotationDeg,
                IsLockedBottom = im.IsLockedBottom
            });
        }
        Pages.Insert(CurrentPageIndex + 1, copy);
        CurrentPageIndex++;
        ReindexPages();
        ContentMutated?.Invoke();
        return CurrentPageIndex;
    }

    public void DeleteCurrentPage()
    {
        if (Pages.Count <= 1)
        {
            ClearCurrentPage(keepImages: false);
            return;
        }

        var removedGuid = CurrentPage.PageGuid;
        Pages.RemoveAt(CurrentPageIndex);
        _undoStacks.Remove(removedGuid);
        _redoStacks.Remove(removedGuid);
        CurrentPageIndex = Math.Clamp(CurrentPageIndex, 0, Pages.Count - 1);
        ReindexPages();
        TryFlushRecoveryAfterCommit();
        ContentMutated?.Invoke();
    }

    public void SelectPage(int index)
    {
        if (index < 0 || index >= Pages.Count) return;
        ClearSelection();
        CurrentPageIndex = index;
        ContentMutated?.Invoke();
    }

    public void SwitchOrCreateSlidePage(int position, int? slideId)
    {
        ClearSelection();
        var existing = Pages.FindIndex(p =>
            (slideId.HasValue && p.SlideId == slideId.Value) ||
            (!slideId.HasValue && p.PageIndex == (uint)Math.Max(0, position)));
        if (existing >= 0)
        {
            CurrentPageIndex = existing;
            ContentMutated?.Invoke();
            return;
        }

        var page = new InkCanvasPage
        {
            PageIndex = (uint)Math.Max(0, position),
            SlideId = slideId,
            Background = WhiteboardBackgroundPreset.DeepDark
        };
        Pages.Add(page);
        CurrentPageIndex = Pages.Count - 1;
        ContentMutated?.Invoke();
    }

    public void InsertImage(byte[] pngBytes, float width, float height, string resourceName = "image.png")
    {
        if (pngBytes.Length == 0 || width <= 0 || height <= 0) return;

        var img = new InkImageElement
        {
            UndoId = _nextUndoId++,
            ResourceName = resourceName,
            PngBytes = pngBytes,
            X = -CurrentPage.ViewportX / CurrentPage.ViewportScale + 120f,
            Y = -CurrentPage.ViewportY / CurrentPage.ViewportScale + 90f,
            Width = width,
            Height = height
        };
        CurrentPage.Images.Add(img);
        PushUndo(new AddImageAction(img));
        ContentMutated?.Invoke();
    }

    public void ClearCurrentPage(bool keepImages)
    {
        var removedStrokes = CurrentPage.Strokes.ToList();
        var removedShapes = CurrentPage.Shapes.ToList();
        var removedImages = keepImages
            ? []
            : CurrentPage.Images.Where(i => !i.IsLockedBottom).ToList();

        if (removedStrokes.Count == 0 && removedShapes.Count == 0 && removedImages.Count == 0)
        {
            return;
        }

        CurrentPage.Strokes.Clear();
        CurrentPage.Shapes.Clear();
        if (!keepImages)
        {
            CurrentPage.Images.RemoveAll(i => !i.IsLockedBottom);
        }

        PushUndo(new ClearAction(removedStrokes, removedShapes, removedImages));
        TryAppendClearRecovery();
        ContentMutated?.Invoke();
    }

    public void ClearAllPages(bool keepImages)
    {
        var anyCleared = false;
        foreach (var page in Pages)
        {
            var removedStrokes = page.Strokes.ToList();
            var removedShapes = page.Shapes.ToList();
            var removedImages = keepImages
                ? []
                : page.Images.Where(i => !i.IsLockedBottom).ToList();

            if (removedStrokes.Count == 0 && removedShapes.Count == 0 && removedImages.Count == 0)
            {
                continue;
            }

            page.Strokes.Clear();
            page.Shapes.Clear();
            if (!keepImages)
            {
                page.Images.RemoveAll(i => !i.IsLockedBottom);
            }

            GetUndoStack(page.PageGuid).Push(new ClearAction(removedStrokes, removedShapes, removedImages));
            GetRedoStack(page.PageGuid).Clear();
            anyCleared = true;
        }

        if (!anyCleared)
        {
            return;
        }

        ClearSelection();
        TryAppendClearRecovery();
        ContentMutated?.Invoke();
    }

    /// <summary>
    /// 撤回操作（原生支持图形矫正的两段式撤回：第 1 次还原手绘原迹，第 2 次删整笔）。
    /// </summary>
    public bool Undo(bool twoStageEnabled = true)
    {
        var stack = GetUndoStack(CurrentPage.PageGuid);
        if (stack.Count == 0) return false;

        var action = stack.Pop();
        var redo = GetRedoStack(CurrentPage.PageGuid);

        switch (action)
        {
            case SnappedShapeAction snap when twoStageEnabled:
                CurrentPage.Shapes.Remove(snap.SnappedShape);
                CurrentPage.Strokes.Add(snap.OriginalRawStroke);
                // 压入原手绘 AddStrokeAction，使第 2 次撤回删除原始手绘
                stack.Push(new AddStrokeAction(snap.OriginalRawStroke));
                redo.Push(snap);
                StatusHintRequested?.Invoke("已还原为原始手绘（再按一次撤回可删除整笔）");
                break;

            case SnappedShapeAction snap:
                CurrentPage.Shapes.Remove(snap.SnappedShape);
                redo.Push(snap);
                break;

            case AddStrokeAction add:
                CurrentPage.Strokes.Remove(add.Stroke);
                redo.Push(add);
                break;

            case AddShapeAction addShape:
                CurrentPage.Shapes.Remove(addShape.Shape);
                redo.Push(addShape);
                break;

            case AddImageAction addImg:
                CurrentPage.Images.Remove(addImg.Image);
                redo.Push(addImg);
                break;

            case EraseAction erase:
                if (erase.AddedSplitStrokes is not null)
                {
                    foreach (var split in erase.AddedSplitStrokes) CurrentPage.Strokes.Remove(split);
                }
                CurrentPage.Strokes.AddRange(erase.RemovedStrokes);
                CurrentPage.Shapes.AddRange(erase.RemovedShapes);
                if (erase.RemovedImages is not null)
                {
                    CurrentPage.Images.AddRange(erase.RemovedImages);
                }
                redo.Push(erase);
                break;

            case CloneSelectionAction cloneAct:
                foreach (var s in cloneAct.AddedStrokes) CurrentPage.Strokes.Remove(s);
                foreach (var sh in cloneAct.AddedShapes) CurrentPage.Shapes.Remove(sh);
                foreach (var im in cloneAct.AddedImages) CurrentPage.Images.Remove(im);
                redo.Push(cloneAct);
                break;

            case TransformSelectionAction txAct:
                ApplySelectionSnapshot(txAct.Before);
                redo.Push(txAct);
                break;

            case ClearAction clear:
                CurrentPage.Strokes.AddRange(clear.ClearedStrokes);
                CurrentPage.Shapes.AddRange(clear.ClearedShapes);
                CurrentPage.Images.AddRange(clear.ClearedImages);
                redo.Push(clear);
                break;
        }

        TryFlushRecoveryAfterCommit();
        ContentMutated?.Invoke();
        return true;
    }

    public bool Redo()
    {
        var redo = GetRedoStack(CurrentPage.PageGuid);
        if (redo.Count == 0) return false;

        var action = redo.Pop();
        var undo = GetUndoStack(CurrentPage.PageGuid);

        switch (action)
        {
            case SnappedShapeAction snap:
                CurrentPage.Strokes.Remove(snap.OriginalRawStroke);
                CurrentPage.Shapes.Add(snap.SnappedShape);
                undo.Push(snap);
                break;

            case AddStrokeAction add:
                CurrentPage.Strokes.Add(add.Stroke);
                undo.Push(add);
                break;

            case AddShapeAction addShape:
                CurrentPage.Shapes.Add(addShape.Shape);
                undo.Push(addShape);
                break;

            case AddImageAction addImg:
                CurrentPage.Images.Add(addImg.Image);
                undo.Push(addImg);
                break;

            case EraseAction erase:
                foreach (var s in erase.RemovedStrokes) CurrentPage.Strokes.Remove(s);
                foreach (var sh in erase.RemovedShapes) CurrentPage.Shapes.Remove(sh);
                if (erase.RemovedImages is not null)
                {
                    foreach (var im in erase.RemovedImages) CurrentPage.Images.Remove(im);
                }
                if (erase.AddedSplitStrokes is not null)
                {
                    CurrentPage.Strokes.AddRange(erase.AddedSplitStrokes);
                }
                undo.Push(erase);
                break;

            case CloneSelectionAction cloneAct:
                CurrentPage.Strokes.AddRange(cloneAct.AddedStrokes);
                CurrentPage.Shapes.AddRange(cloneAct.AddedShapes);
                CurrentPage.Images.AddRange(cloneAct.AddedImages);
                undo.Push(cloneAct);
                break;

            case TransformSelectionAction txAct:
                ApplySelectionSnapshot(txAct.After);
                undo.Push(txAct);
                break;

            case ClearAction clear:
                foreach (var s in clear.ClearedStrokes) CurrentPage.Strokes.Remove(s);
                foreach (var sh in clear.ClearedShapes) CurrentPage.Shapes.Remove(sh);
                foreach (var im in clear.ClearedImages) CurrentPage.Images.Remove(im);
                undo.Push(clear);
                break;
        }

        TryFlushRecoveryAfterCommit();
        ContentMutated?.Invoke();
        return true;
    }

    public void DeleteSelection()
    {
        var remStrokes = CurrentPage.Strokes.Where(s => s.IsSelected).ToList();
        var remShapes = CurrentPage.Shapes.Where(s => s.IsSelected).ToList();
        var remImages = CurrentPage.Images.Where(i => i.IsSelected && !i.IsLockedBottom).ToList();
        if (remStrokes.Count == 0 && remShapes.Count == 0 && remImages.Count == 0) return;

        foreach (var s in remStrokes) CurrentPage.Strokes.Remove(s);
        foreach (var sh in remShapes) CurrentPage.Shapes.Remove(sh);
        foreach (var im in remImages) CurrentPage.Images.Remove(im);
        PushUndo(new EraseAction(remStrokes, remShapes, null, remImages));
        TryFlushRecoveryAfterCommit();
        ContentMutated?.Invoke();
    }

    public void CloneSelection(float offsetX = 28f, float offsetY = 28f)
    {
        var selStrokes = CurrentPage.Strokes.Where(s => s.IsSelected).ToList();
        var selShapes = CurrentPage.Shapes.Where(s => s.IsSelected).ToList();
        var selImages = CurrentPage.Images.Where(i => i.IsSelected).ToList();
        if (selStrokes.Count == 0 && selShapes.Count == 0 && selImages.Count == 0) return;

        var invScale = 1f / MathF.Max(0.25f, CurrentPage.ViewportScale);
        var dx = offsetX * invScale;
        var dy = offsetY * invScale;

        ClearSelection();
        var addedStrokes = new List<InkStroke>(selStrokes.Count);
        var addedShapes = new List<InkShapeElement>(selShapes.Count);
        var addedImages = new List<InkImageElement>(selImages.Count);

        foreach (var s in selStrokes)
        {
            var copy = s.Clone();
            copy.UndoId = _nextUndoId++;
            copy.Offset(dx, dy);
            copy.IsSelected = true;
            CurrentPage.Strokes.Add(copy);
            addedStrokes.Add(copy);
        }

        foreach (var sh in selShapes)
        {
            var copy = sh.Clone();
            copy.UndoId = _nextUndoId++;
            copy.Offset(dx, dy);
            copy.IsSelected = true;
            CurrentPage.Shapes.Add(copy);
            addedShapes.Add(copy);
        }

        foreach (var im in selImages)
        {
            var copy = im.Clone();
            copy.UndoId = _nextUndoId++;
            copy.X += dx;
            copy.Y += dy;
            copy.IsSelected = true;
            CurrentPage.Images.Add(copy);
            addedImages.Add(copy);
        }

        PushUndo(new CloneSelectionAction(addedStrokes, addedShapes, addedImages));
        ContentMutated?.Invoke();
    }

    /// <summary>
    /// 将当前选中的笔迹、图形与图片克隆到一张新建白板页并自动切换过去。
    /// </summary>
    public bool CloneSelectionToNewPage()
    {
        var selStrokes = CurrentPage.Strokes.Where(s => s.IsSelected).ToList();
        var selShapes = CurrentPage.Shapes.Where(s => s.IsSelected).ToList();
        var selImages = CurrentPage.Images.Where(i => i.IsSelected).ToList();
        if (selStrokes.Count == 0 && selShapes.Count == 0 && selImages.Count == 0) return false;

        var curBg = CurrentPage.Background;
        var curGrid = CurrentPage.Grid;
        var newPage = new InkCanvasPage
        {
            PageIndex = (uint)Pages.Count,
            Background = curBg,
            Grid = curGrid,
            ViewportX = CurrentPage.ViewportX,
            ViewportY = CurrentPage.ViewportY,
            ViewportScale = CurrentPage.ViewportScale
        };

        foreach (var s in selStrokes)
        {
            var copy = s.Clone();
            copy.UndoId = _nextUndoId++;
            copy.IsSelected = true;
            newPage.Strokes.Add(copy);
        }

        foreach (var sh in selShapes)
        {
            var copy = sh.Clone();
            copy.UndoId = _nextUndoId++;
            copy.IsSelected = true;
            newPage.Shapes.Add(copy);
        }

        foreach (var im in selImages)
        {
            var copy = im.Clone();
            copy.UndoId = _nextUndoId++;
            copy.IsSelected = true;
            newPage.Images.Add(copy);
        }

        ClearSelection();
        Pages.Insert(CurrentPageIndex + 1, newPage);
        CurrentPageIndex++;
        ReindexPages();
        ContentMutated?.Invoke();
        return true;
    }

    public void RotateSelectionByDegrees(float degrees)
    {
        if (!TryGetSelectionBounds(out var minX, out var minY, out var maxX, out var maxY)) return;
        var before = CaptureSelectionSnapshot();
        var cx = (minX + maxX) * 0.5f;
        var cy = (minY + maxY) * 0.5f;
        TransformPageElements(selectedOnly: true, cx, cy, 0f, 0f, 1f, degrees);
        var after = CaptureSelectionSnapshot();
        PushUndo(new TransformSelectionAction(before, after));
        ContentMutated?.Invoke();
    }

    public void FlipSelectionHorizontal()
    {
        if (!TryGetSelectionBounds(out var minX, out var minY, out var maxX, out var maxY)) return;
        var before = CaptureSelectionSnapshot();
        var cx = (minX + maxX) * 0.5f;

        foreach (var s in CurrentPage.Strokes.Where(s => s.IsSelected))
        {
            for (var i = 0; i < s.Points.Count; i++)
            {
                var p = s.Points[i];
                s.Points[i] = new InkPoint(cx * 2f - p.X, p.Y, p.Width);
            }
        }

        foreach (var sh in CurrentPage.Shapes.Where(s => s.IsSelected))
        {
            sh.StartX = cx * 2f - sh.StartX;
            sh.EndX = cx * 2f - sh.EndX;
            for (var i = 0; i < sh.Vertices.Count; i++)
            {
                sh.Vertices[i] = (cx * 2f - sh.Vertices[i].X, sh.Vertices[i].Y);
            }
        }

        foreach (var im in CurrentPage.Images.Where(i => i.IsSelected && !i.IsLockedBottom))
        {
            var icx = im.X + im.Width * 0.5f;
            im.X = (cx * 2f - icx) - im.Width * 0.5f;
            im.FlipX = !im.FlipX;
            im.RotationDeg = (-im.RotationDeg) % 360f;
        }

        var after = CaptureSelectionSnapshot();
        PushUndo(new TransformSelectionAction(before, after));
        ContentMutated?.Invoke();
    }

    public void FlipSelectionVertical()
    {
        if (!TryGetSelectionBounds(out var minX, out var minY, out var maxX, out var maxY)) return;
        var before = CaptureSelectionSnapshot();
        var cy = (minY + maxY) * 0.5f;

        foreach (var s in CurrentPage.Strokes.Where(s => s.IsSelected))
        {
            for (var i = 0; i < s.Points.Count; i++)
            {
                var p = s.Points[i];
                s.Points[i] = new InkPoint(p.X, cy * 2f - p.Y, p.Width);
            }
        }

        foreach (var sh in CurrentPage.Shapes.Where(s => s.IsSelected))
        {
            sh.StartY = cy * 2f - sh.StartY;
            sh.EndY = cy * 2f - sh.EndY;
            for (var i = 0; i < sh.Vertices.Count; i++)
            {
                sh.Vertices[i] = (sh.Vertices[i].X, cy * 2f - sh.Vertices[i].Y);
            }
        }

        foreach (var im in CurrentPage.Images.Where(i => i.IsSelected && !i.IsLockedBottom))
        {
            var icy = im.Y + im.Height * 0.5f;
            im.Y = (cy * 2f - icy) - im.Height * 0.5f;
            im.FlipY = !im.FlipY;
            im.RotationDeg = (-im.RotationDeg) % 360f;
        }

        var after = CaptureSelectionSnapshot();
        PushUndo(new TransformSelectionAction(before, after));
        ContentMutated?.Invoke();
    }

    public bool TryGetSelectionScreenBounds(out float left, out float top, out float right, out float bottom)
    {
        if (!HasSelectedElements || !TryGetSelectionBounds(out var minX, out var minY, out var maxX, out var maxY))
        {
            left = top = right = bottom = 0;
            return false;
        }

        var scale = MathF.Max(0.1f, CurrentPage.ViewportScale);
        var pad = 10f;
        left = minX * scale + CurrentPage.ViewportX - pad;
        top = minY * scale + CurrentPage.ViewportY - pad;
        right = maxX * scale + CurrentPage.ViewportX + pad;
        bottom = maxY * scale + CurrentPage.ViewportY + pad;
        return true;
    }

    private SelectionGeometrySnapshot CaptureSelectionSnapshot()
    {
        var strokes = CurrentPage.Strokes
            .Where(s => s.IsSelected)
            .Select(s => new StrokeGeometrySnapshot(s, [.. s.Points]))
            .ToList();
        var shapes = CurrentPage.Shapes
            .Where(s => s.IsSelected)
            .Select(s => new ShapeGeometrySnapshot(s, s.StartX, s.StartY, s.EndX, s.EndY, [.. s.Vertices], s.StrokeWidth))
            .ToList();
        var images = CurrentPage.Images
            .Where(i => i.IsSelected && !i.IsLockedBottom)
            .Select(i => new ImageGeometrySnapshot(i, i.X, i.Y, i.Width, i.Height, i.RotationDeg, i.FlipX, i.FlipY))
            .ToList();
        return new SelectionGeometrySnapshot(strokes, shapes, images);
    }

    private static void ApplySelectionSnapshot(SelectionGeometrySnapshot snap)
    {
        foreach (var s in snap.Strokes)
        {
            s.Target.Points = [.. s.Points];
        }
        foreach (var sh in snap.Shapes)
        {
            sh.Target.StartX = sh.StartX;
            sh.Target.StartY = sh.StartY;
            sh.Target.EndX = sh.EndX;
            sh.Target.EndY = sh.EndY;
            sh.Target.Vertices = [.. sh.Vertices];
            sh.Target.StrokeWidth = sh.StrokeWidth;
        }
        foreach (var im in snap.Images)
        {
            im.Target.X = im.X;
            im.Target.Y = im.Y;
            im.Target.Width = im.Width;
            im.Target.Height = im.Height;
            im.Target.RotationDeg = im.RotationDeg;
            im.Target.FlipX = im.FlipX;
            im.Target.FlipY = im.FlipY;
        }
    }

    public void RecolorSelection(uint argb)
    {
        foreach (var s in CurrentPage.Strokes.Where(s => s.IsSelected)) s.ColorArgb = argb;
        foreach (var sh in CurrentPage.Shapes.Where(s => s.IsSelected)) sh.ColorArgb = argb;
        ContentMutated?.Invoke();
    }

    public void ScaleSelection(float factor)
    {
        if (!TryGetSelectionBounds(out var minX, out var minY, out var maxX, out var maxY)) return;
        var cx = (minX + maxX) * 0.5f;
        var cy = (minY + maxY) * 0.5f;
        foreach (var s in CurrentPage.Strokes.Where(s => s.IsSelected)) s.ScaleAround(cx, cy, factor);
        foreach (var sh in CurrentPage.Shapes.Where(s => s.IsSelected)) sh.ScaleAround(cx, cy, factor);
        foreach (var im in CurrentPage.Images.Where(i => i.IsSelected))
        {
            im.X = cx + (im.X - cx) * factor;
            im.Y = cy + (im.Y - cy) * factor;
            im.Width = Math.Clamp(im.Width * factor, 32f, 4096f);
            im.Height = Math.Clamp(im.Height * factor, 32f, 4096f);
        }
        ContentMutated?.Invoke();
    }

    public void ClearSelection()
    {
        foreach (var s in CurrentPage.Strokes) s.IsSelected = false;
        foreach (var sh in CurrentPage.Shapes) sh.IsSelected = false;
        foreach (var im in CurrentPage.Images) im.IsSelected = false;
        _lassoPolygon.Clear();
        _selectionDragMode = SelectionDragMode.None;
        _selectionDragStartSnapshot = null;
        _activeSelectionRotateDeg = 0f;
    }

    public bool TryGetSelectionBounds(out float minX, out float minY, out float maxX, out float maxY)
    {
        minX = float.MaxValue;
        minY = float.MaxValue;
        maxX = float.MinValue;
        maxY = float.MinValue;
        var found = false;

        foreach (var s in CurrentPage.Strokes.Where(s => s.IsSelected))
        {
            foreach (var p in s.Points)
            {
                found = true;
                minX = MathF.Min(minX, p.X);
                minY = MathF.Min(minY, p.Y);
                maxX = MathF.Max(maxX, p.X);
                maxY = MathF.Max(maxY, p.Y);
            }
        }

        foreach (var sh in CurrentPage.Shapes.Where(s => s.IsSelected))
        {
            found = true;
            var (sMinX, sMinY, sMaxX, sMaxY) = GetShapeWorldBounds(sh);
            minX = MathF.Min(minX, sMinX);
            minY = MathF.Min(minY, sMinY);
            maxX = MathF.Max(maxX, sMaxX);
            maxY = MathF.Max(maxY, sMaxY);
        }

        foreach (var im in CurrentPage.Images.Where(i => i.IsSelected))
        {
            found = true;
            minX = MathF.Min(minX, im.X);
            minY = MathF.Min(minY, im.Y);
            maxX = MathF.Max(maxX, im.X + im.Width);
            maxY = MathF.Max(maxY, im.Y + im.Height);
        }

        return found;
    }

    public void SaveToUInk(string path) => UInkV11Codec.SaveDocument(path, Pages);

    public void LoadFromUInk(string path)
    {
        var loaded = UInkV11Codec.LoadDocument(path);
        Pages.Clear();
        Pages.AddRange(loaded);
        CurrentPageIndex = 0;
        _undoStacks.Clear();
        _redoStacks.Clear();
        ContentMutated?.Invoke();
    }

    public void FlushRecoverySnapshot()
    {
        var path = _recoveryUinkPath;
        if (string.IsNullOrWhiteSpace(path)) return;

        var snapshot = CreateRecoverySnapshot();
        var hasContent = snapshot.Any(p => p.HasAnyContent);
        var version = Interlocked.Increment(ref _recoveryVersion);
        lock (_recoveryQueueSync)
        {
            if (_pendingRecoveryJob is { Version: var pendingVer } && pendingVer < version)
            {
                _pendingRecoveryJob = null;
            }
        }

        WriteRecoverySnapshotIfLatest(path, snapshot, hasContent, version);
    }

    private void ProcessSample(in ContactSample sample, InkGlideSettings settings)
    {
        CursorX = sample.X;
        CursorY = sample.Y;
        LastHoverDevice = sample.DeviceKind;

        if (sample.DeviceKind == InputDeviceKind.Touch)
        {
            if (sample.IsUp) _palmDetector.RemoveContact(sample.PointerId);
            else _palmDetector.UpdateContact(sample.PointerId, sample.X, sample.Y, sample.ContactWidthMm, sample.ContactHeightMm);
        }

        var (cx, cy) = ScreenToCanvas(sample.X, sample.Y);

        if (ActiveTool == CanvasWorkTool.Lasso)
        {
            HandleLassoSample(sample, cx, cy);
            return;
        }

        if (ActiveTool == CanvasWorkTool.Shape)
        {
            HandleGeometricShapeSample(sample, cx, cy, settings);
            return;
        }

        if (sample.IsDown)
        {
            HandlePointerDown(sample, cx, cy, settings);
        }
        else if (sample.IsUp)
        {
            HandlePointerUp(sample, cx, cy, settings);
        }
        else
        {
            HandlePointerMove(sample, cx, cy, settings);
        }
    }

    private void HandlePointerDown(in ContactSample sample, float cx, float cy, InkGlideSettings settings)
    {
        if (!settings.MultiTouchWriteEnabled && _activePointers.Count > 0)
        {
            return;
        }

        var (isPalm, palmRadius) = _palmDetector.Evaluate(sample, settings, _pixelsPerMm);
        var isErasing = ActiveTool == CanvasWorkTool.Eraser || sample.IsEraserTail || isPalm;

        var active = new ActivePointerStroke
        {
            PointerId = sample.PointerId,
            DeviceKind = sample.DeviceKind,
            IsEraserTail = sample.IsEraserTail,
            IsPalmErasing = isErasing,
            ActiveEraserRadiusPx = isPalm ? palmRadius : ComputeToolEraserRadiusPx(),
            AnchorHoldX = cx,
            AnchorHoldY = cy,
            HoldStartMs = CurrentClockMs
        };

        if (isErasing)
        {
            HasActiveEraserIndicator = true;
            EraserIndicatorX = sample.X;
            EraserIndicatorY = sample.Y;
            EraserIndicatorRadiusPx = active.ActiveEraserRadiusPx;
            PerformEraseAt(active, cx, cy, settings);
            _activePointers[sample.PointerId] = active;
            return;
        }

        // 激光笔轻点波纹
        if (ActivePenType == PenToolType.Laser && settings.LaserClickWaveEnabled)
        {
            _laserRipples.Add(new LaserRipple(cx, cy, CurrentClockMs, ActiveColorArgb));
        }

        var baseWidth = ResolveBasePenWidth(settings);
        var canvasSample = sample with { X = cx, Y = cy };

        // 断触接续检测
        var reconnected = ActivePenType != PenToolType.Laser
            ? _reconnectTracker.TryClaimReconnect(canvasSample, settings, _pixelsPerMm)
            : null;
        if (reconnected is not null)
        {
            CurrentPage.Strokes.Remove(reconnected);
            active.Stroke = reconnected;
            active.Modeler.Reset(cx, cy, baseWidth, sample.TimestampMs);
            active.Stroke.Points.Add(new InkPoint(cx, cy, baseWidth));
        }
        else
        {
            var opacity = ActivePenType == PenToolType.Highlighter
                ? (float)Math.Clamp(settings.HighlighterAlpha, 0.15, 0.85)
                : 1.0f;

            active.Stroke = new InkStroke
            {
                UndoId = _nextUndoId++,
                PenType = ActivePenType,
                ColorArgb = ActiveColorArgb,
                Opacity = opacity,
                CreatedMs = CurrentClockMs
            };
            active.Modeler.Reset(cx, cy, baseWidth, sample.TimestampMs);
            active.Stroke.Points.Add(new InkPoint(cx, cy, baseWidth));
        }

        _activePointers[sample.PointerId] = active;
    }

    private void HandlePointerMove(in ContactSample sample, float cx, float cy, InkGlideSettings settings)
    {
        if (!_activePointers.TryGetValue(sample.PointerId, out var active))
        {
            return;
        }

        // 书写中途手掌贴屏动态转为手掌擦
        if (!active.IsPalmErasing && sample.DeviceKind == InputDeviceKind.Touch)
        {
            var (isPalm, palmRadius) = _palmDetector.Evaluate(sample, settings, _pixelsPerMm);
            if (isPalm)
            {
                active.IsPalmErasing = true;
                active.ActiveEraserRadiusPx = palmRadius;
                active.Stroke.Points.Clear();
                active.PredictedPoints.Clear();
            }
        }

        if (active.IsPalmErasing)
        {
            HasActiveEraserIndicator = true;
            EraserIndicatorX = sample.X;
            EraserIndicatorY = sample.Y;
            EraserIndicatorRadiusPx = active.ActiveEraserRadiusPx;
            PerformEraseAt(active, cx, cy, settings);
            return;
        }

        // 已触发停顿预览后继续拖动端点微调图形大小与方向
        if (active.SnappedPreview is { } preview)
        {
            preview.EndX = cx;
            preview.EndY = cy;
            return;
        }

        var baseWidth = ResolveBasePenWidth(settings);
        var canvasSample = sample with { X = cx, Y = cy };
        var (filtered, predicted) = active.Modeler.PushSample(canvasSample, active.Stroke.PenType, baseWidth, settings);

        if (active.Stroke.Points.Count == 0 ||
            float.Hypot(filtered.X - active.Stroke.Points[^1].X, filtered.Y - active.Stroke.Points[^1].Y) >= 0.65f)
        {
            active.Stroke.Points.Add(filtered);
        }

        active.PredictedPoints.Clear();
        active.PredictedPoints.AddRange(predicted);

        // 移动超过 6px 即重置停顿计时锚点，防止慢写误触发停顿成图
        if (float.Hypot(cx - active.AnchorHoldX, cy - active.AnchorHoldY) > 6.0f)
        {
            active.AnchorHoldX = cx;
            active.AnchorHoldY = cy;
            active.HoldStartMs = CurrentClockMs;
        }
    }

    private void HandlePointerUp(in ContactSample sample, float cx, float cy, InkGlideSettings settings)
    {
        if (!_activePointers.Remove(sample.PointerId, out var active))
        {
            return;
        }

        if (active.IsPalmErasing)
        {
            HasActiveEraserIndicator = false;
            _lastEraserUseMs = CurrentClockMs;
            if (active.ErasedStrokesThisDrag.Count > 0 ||
                active.SplitAddedStrokesThisDrag.Count > 0 ||
                active.ErasedShapesThisDrag.Count > 0)
            {
                PushUndo(new EraseAction(
                    [.. active.ErasedStrokesThisDrag],
                    [.. active.ErasedShapesThisDrag],
                    active.SplitAddedStrokesThisDrag.Count > 0 ? [.. active.SplitAddedStrokesThisDrag] : null));
                TryFlushRecoveryAfterCommit();
                ContentMutated?.Invoke();
            }
            return;
        }

        active.PredictedPoints.Clear();

        if (active.Stroke.PenType == PenToolType.Laser)
        {
            if (active.Stroke.Points.Count > 1)
            {
                active.Stroke.CreatedMs = CurrentClockMs;
                _activeLaserStrokes.Add(active.Stroke);
            }
            return;
        }

        // 若处于抬笔自动成图模式，则此时执行识别
        var snapped = active.SnappedPreview;
        if (snapped is null &&
            settings.ShapeSnapMode == ShapeSnapMode.AutoOnLift &&
            ShapeRecognitionEngine.IsShapeSnapAllowedForSubject(settings, _currentSubjectName) &&
            active.Stroke.PenType != PenToolType.Highlighter)
        {
            snapped = ShapeRecognitionEngine.TryRecognize(active.Stroke, CurrentPage.Shapes, settings);
        }

        if (snapped is not null)
        {
            snapped.UndoId = _nextUndoId++;
            CurrentPage.Shapes.Add(snapped);
            PushUndo(new SnappedShapeAction(snapped, active.Stroke));
            _reconnectTracker.Clear();
            TryFlushRecoveryAfterCommit();
            StrokeCommitted?.Invoke(true);
            ContentMutated?.Invoke();
            return;
        }

        if (active.Stroke.Points.Count > 0)
        {
            CurrentPage.Strokes.Add(active.Stroke);
            PushUndo(new AddStrokeAction(active.Stroke));
            _reconnectTracker.RecordStrokeLift(active.Stroke, sample.TimestampMs, active.DeviceKind, active.IsEraserTail);
            TryAppendStrokeRecovery(active.Stroke);
            StrokeCommitted?.Invoke(false);
            ContentMutated?.Invoke();
        }
    }

    private void HandleLassoSample(in ContactSample sample, float cx, float cy)
    {
        var invScale = 1f / MathF.Max(0.1f, CurrentPage.ViewportScale);
        var pad = 10f * invScale;
        var handleHitR = 18f * invScale;
        var rotStemLen = 28f * invScale;

        if (sample.IsDown)
        {
            if (HasSelectedElements && TryGetSelectionBounds(out var minX, out var minY, out var maxX, out var maxY))
            {
                var left = minX - pad;
                var top = minY - pad;
                var right = maxX + pad;
                var bottom = maxY + pad;
                var midX = (left + right) * 0.5f;
                var rotX = midX;
                var rotY = top - rotStemLen;

                var hitMode = SelectionDragMode.None;
                if (float.Hypot(cx - rotX, cy - rotY) <= handleHitR)
                {
                    hitMode = SelectionDragMode.Rotate;
                }
                else if (float.Hypot(cx - left, cy - top) <= handleHitR)
                {
                    hitMode = SelectionDragMode.ScaleTopLeft;
                }
                else if (float.Hypot(cx - right, cy - top) <= handleHitR)
                {
                    hitMode = SelectionDragMode.ScaleTopRight;
                }
                else if (float.Hypot(cx - left, cy - bottom) <= handleHitR)
                {
                    hitMode = SelectionDragMode.ScaleBottomLeft;
                }
                else if (float.Hypot(cx - right, cy - bottom) <= handleHitR)
                {
                    hitMode = SelectionDragMode.ScaleBottomRight;
                }
                else if (cx >= left && cx <= right && cy >= top && cy <= bottom)
                {
                    hitMode = SelectionDragMode.Move;
                }

                if (hitMode != SelectionDragMode.None)
                {
                    _selectionDragMode = hitMode;
                    _selectionDragStartSnapshot = CaptureSelectionSnapshot();
                    _selectionDragAnchorX = cx;
                    _selectionDragAnchorY = cy;
                    _selectionDragStartBoxMinX = minX;
                    _selectionDragStartBoxMinY = minY;
                    _selectionDragStartBoxMaxX = maxX;
                    _selectionDragStartBoxMaxY = maxY;
                    var boxCx = (minX + maxX) * 0.5f;
                    var boxCy = (minY + maxY) * 0.5f;
                    _selectionDragStartAngleRad = MathF.Atan2(cy - boxCy, cx - boxCx);
                    _activeSelectionRotateDeg = 0f;
                    ContentMutated?.Invoke();
                    return;
                }
            }

            ClearSelection();
            _lassoPolygon.Add((cx, cy));
            ContentMutated?.Invoke();
        }
        else if (sample.IsUp)
        {
            if (_selectionDragMode != SelectionDragMode.None)
            {
                var before = _selectionDragStartSnapshot;
                _selectionDragMode = SelectionDragMode.None;
                _selectionDragStartSnapshot = null;
                _activeSelectionRotateDeg = 0f;
                if (before is not null)
                {
                    var after = CaptureSelectionSnapshot();
                    PushUndo(new TransformSelectionAction(before, after));
                }
                ContentMutated?.Invoke();
            }
            else if (_lassoPolygon.Count >= 3)
            {
                var first = _lassoPolygon[0];
                var movedEnough = _lassoPolygon.Any(p => float.Hypot(p.X - first.X, p.Y - first.Y) >= 12f * invScale);
                if (movedEnough)
                {
                    SelectElementsInsidePolygon(_lassoPolygon);
                }
                else
                {
                    TrySelectSingleElementAt(cx, cy, 16f * invScale);
                }
                _lassoPolygon.Clear();
                ContentMutated?.Invoke();
            }
            else
            {
                if (_lassoPolygon.Count > 0)
                {
                    TrySelectSingleElementAt(cx, cy, 16f * invScale);
                }
                _lassoPolygon.Clear();
                ContentMutated?.Invoke();
            }
        }
        else
        {
            if (_selectionDragMode != SelectionDragMode.None && _selectionDragStartSnapshot is { } snap)
            {
                ApplySelectionSnapshot(snap);
                var boxW = MathF.Max(16f, _selectionDragStartBoxMaxX - _selectionDragStartBoxMinX);
                var boxH = MathF.Max(16f, _selectionDragStartBoxMaxY - _selectionDragStartBoxMinY);
                var boxCx = (_selectionDragStartBoxMinX + _selectionDragStartBoxMaxX) * 0.5f;
                var boxCy = (_selectionDragStartBoxMinY + _selectionDragStartBoxMaxY) * 0.5f;

                switch (_selectionDragMode)
                {
                    case SelectionDragMode.Move:
                    {
                        var dx = cx - _selectionDragAnchorX;
                        var dy = cy - _selectionDragAnchorY;
                        TransformPageElements(selectedOnly: true, boxCx, boxCy, dx, dy, 1f, 0f);
                        break;
                    }
                    case SelectionDragMode.Rotate:
                    {
                        var curAngle = MathF.Atan2(cy - boxCy, cx - boxCx);
                        var deg = (curAngle - _selectionDragStartAngleRad) * (180f / MathF.PI);
                        _activeSelectionRotateDeg = deg;
                        TransformPageElements(selectedOnly: true, boxCx, boxCy, 0f, 0f, 1f, deg);
                        break;
                    }
                    case SelectionDragMode.ScaleTopLeft:
                    case SelectionDragMode.ScaleTopRight:
                    case SelectionDragMode.ScaleBottomLeft:
                    case SelectionDragMode.ScaleBottomRight:
                    {
                        var pivotX = _selectionDragMode is SelectionDragMode.ScaleTopLeft or SelectionDragMode.ScaleBottomLeft
                            ? _selectionDragStartBoxMaxX
                            : _selectionDragStartBoxMinX;
                        var pivotY = _selectionDragMode is SelectionDragMode.ScaleTopLeft or SelectionDragMode.ScaleTopRight
                            ? _selectionDragStartBoxMaxY
                            : _selectionDragStartBoxMinY;

                        var newW = MathF.Max(20f, MathF.Abs(cx - pivotX));
                        var newH = MathF.Max(20f, MathF.Abs(cy - pivotY));
                        var sx = Math.Clamp(newW / boxW, 0.15f, 8.0f);
                        var sy = Math.Clamp(newH / boxH, 0.15f, 8.0f);
                        ApplyNonUniformSelectionScale(pivotX, pivotY, sx, sy);
                        break;
                    }
                }
            }
            else if (_lassoPolygon.Count > 0)
            {
                _lassoPolygon.Add((cx, cy));
            }
        }
    }

    private void ApplyNonUniformSelectionScale(float pivotX, float pivotY, float sx, float sy)
    {
        var uniformStroke = MathF.Sqrt(sx * sy);
        foreach (var s in CurrentPage.Strokes.Where(s => s.IsSelected))
        {
            for (var i = 0; i < s.Points.Count; i++)
            {
                var p = s.Points[i];
                s.Points[i] = new InkPoint(
                    pivotX + (p.X - pivotX) * sx,
                    pivotY + (p.Y - pivotY) * sy,
                    Math.Clamp(p.Width * uniformStroke, 0.8f, 96f));
            }
        }

        foreach (var sh in CurrentPage.Shapes.Where(s => s.IsSelected))
        {
            sh.StartX = pivotX + (sh.StartX - pivotX) * sx;
            sh.StartY = pivotY + (sh.StartY - pivotY) * sy;
            sh.EndX = pivotX + (sh.EndX - pivotX) * sx;
            sh.EndY = pivotY + (sh.EndY - pivotY) * sy;
            for (var i = 0; i < sh.Vertices.Count; i++)
            {
                sh.Vertices[i] = (
                    pivotX + (sh.Vertices[i].X - pivotX) * sx,
                    pivotY + (sh.Vertices[i].Y - pivotY) * sy);
            }
            sh.StrokeWidth = Math.Clamp(sh.StrokeWidth * uniformStroke, 0.8f, 48f);
        }

        foreach (var im in CurrentPage.Images.Where(i => i.IsSelected && !i.IsLockedBottom))
        {
            var nx1 = pivotX + (im.X - pivotX) * sx;
            var ny1 = pivotY + (im.Y - pivotY) * sy;
            im.X = nx1;
            im.Y = ny1;
            im.Width = Math.Clamp(im.Width * sx, 24f, 4096f);
            im.Height = Math.Clamp(im.Height * sy, 24f, 4096f);
        }
    }

    private void TrySelectSingleElementAt(float cx, float cy, float hitRadius)
    {
        for (var i = CurrentPage.Strokes.Count - 1; i >= 0; i--)
        {
            if (HitTestStrokeCircle(CurrentPage.Strokes[i], cx, cy, hitRadius))
            {
                CurrentPage.Strokes[i].IsSelected = true;
                return;
            }
        }

        for (var i = CurrentPage.Shapes.Count - 1; i >= 0; i--)
        {
            if (HitTestShape(CurrentPage.Shapes[i], cx, cy, hitRadius))
            {
                CurrentPage.Shapes[i].IsSelected = true;
                return;
            }
        }

        for (var i = CurrentPage.Images.Count - 1; i >= 0; i--)
        {
            var im = CurrentPage.Images[i];
            if (!im.IsLockedBottom && cx >= im.X && cx <= im.X + im.Width && cy >= im.Y && cy <= im.Y + im.Height)
            {
                im.IsSelected = true;
                return;
            }
        }
    }

    private void HandleGeometricShapeSample(in ContactSample sample, float cx, float cy, InkGlideSettings settings)
    {
        if (sample.IsDown)
        {
            _activeGeometricDrag = new InkShapeElement
            {
                UndoId = _nextUndoId++,
                Kind = ActiveShapeKind,
                StartX = cx,
                StartY = cy,
                EndX = cx,
                EndY = cy,
                ColorArgb = ActiveColorArgb,
                StrokeWidth = ResolveBasePenWidth(settings),
                Opacity = 1f,
                ShowCircleCenter = settings.ShapeShowCircleCenter,
                ShowAxisTicks = settings.ShapeShowAxisTicks
            };
        }
        else if (sample.IsUp)
        {
            if (_activeGeometricDrag is { } shape)
            {
                _activeGeometricDrag = null;
                if (float.Hypot(shape.EndX - shape.StartX, shape.EndY - shape.StartY) >= 8f)
                {
                    BuildPolygonVerticesIfNeeded(shape);
                    CurrentPage.Shapes.Add(shape);
                    PushUndo(new AddShapeAction(shape));
                    TryFlushRecoveryAfterCommit();
                    ContentMutated?.Invoke();
                }
            }
        }
        else if (_activeGeometricDrag is not null)
        {
            _activeGeometricDrag.EndX = cx;
            _activeGeometricDrag.EndY = cy;
            BuildPolygonVerticesIfNeeded(_activeGeometricDrag);
        }
    }

    private static void BuildPolygonVerticesIfNeeded(InkShapeElement shape)
    {
        if (shape.Kind == GeometricShapeKind.Triangle)
        {
            var topX = (shape.StartX + shape.EndX) * 0.5f;
            shape.Vertices =
            [
                (topX, shape.StartY),
                (shape.EndX, shape.EndY),
                (shape.StartX, shape.EndY)
            ];
        }
        else if (shape.Kind == GeometricShapeKind.Parallelogram)
        {
            var skew = (shape.EndX - shape.StartX) * 0.22f;
            shape.Vertices =
            [
                (shape.StartX + skew, shape.StartY),
                (shape.EndX, shape.StartY),
                (shape.EndX - skew, shape.EndY),
                (shape.StartX, shape.EndY)
            ];
        }
    }

    /// <summary>
    /// 按当前橡皮工作模式执行擦除：
    /// 1. 线条擦（StrokeErase）：命中即整条移除；
    /// 2. 黑板擦（AreaBlock 38:56 矩形）/ 圆形擦（AreaCircle）：真实局部路径切割，仅抹除落入擦面内的笔段并将剩余两端拆分为独立连续子笔划。
    /// </summary>
    private void PerformEraseAt(ActivePointerStroke active, float cx, float cy, InkGlideSettings settings)
    {
        var scale = Math.Max(0.2f, CurrentPage.ViewportScale);
        var radius = active.ActiveEraserRadiusPx / scale;
        var mode = active.IsPalmErasing && ActiveTool != CanvasWorkTool.Eraser
            ? EraserToolMode.AreaBlock
            : ActiveEraserMode;

        if (mode == EraserToolMode.StrokeErase)
        {
            var strokeHitRadius = Math.Clamp(radius * 0.45f, 10f, 26f);
            for (var i = CurrentPage.Strokes.Count - 1; i >= 0; i--)
            {
                var stroke = CurrentPage.Strokes[i];
                if (HitTestStrokeCircle(stroke, cx, cy, strokeHitRadius))
                {
                    CurrentPage.Strokes.RemoveAt(i);
                    RecordRemovedStrokeForUndo(active, stroke);
                }
            }

            for (var i = CurrentPage.Shapes.Count - 1; i >= 0; i--)
            {
                var shape = CurrentPage.Shapes[i];
                if (HitTestShape(shape, cx, cy, strokeHitRadius))
                {
                    CurrentPage.Shapes.RemoveAt(i);
                    active.ErasedShapesThisDrag.Add(shape);
                }
            }
            return;
        }

        // 面积擦（矩形黑板擦 / 圆形擦）：逐点与细分插值切割笔划，擦哪断哪
        var halfH = Math.Clamp(radius, 14f, 140f);
        var halfW = mode == EraserToolMode.AreaBlock ? halfH * (38f / 56f) : halfH;

        bool IsInsideEraser(float px, float py, float pad)
        {
            if (mode == EraserToolMode.AreaCircle)
            {
                return float.Hypot(px - cx, py - cy) <= halfH + pad;
            }
            return MathF.Abs(px - cx) <= halfW + pad && MathF.Abs(py - cy) <= halfH + pad;
        }

        for (var i = CurrentPage.Strokes.Count - 1; i >= 0; i--)
        {
            var stroke = CurrentPage.Strokes[i];
            if (!StrokeQuickBoundsOverlap(stroke, cx, cy, halfW, halfH))
            {
                continue;
            }

            // 对相邻间距较大的采样段做插值细分，确保快速拉出的长直线也能在擦面处平滑断开
            var densePoints = DensifyStrokePoints(stroke.Points, maxStepPx: 5.0f);
            var hitAny = false;
            var survivingSegments = new List<List<InkPoint>>();
            List<InkPoint>? currentSegment = null;

            foreach (var pt in densePoints)
            {
                if (IsInsideEraser(pt.X, pt.Y, pt.Width * 0.35f))
                {
                    hitAny = true;
                    if (currentSegment is { Count: >= 2 })
                    {
                        survivingSegments.Add(currentSegment);
                    }
                    currentSegment = null;
                }
                else
                {
                    currentSegment ??= [];
                    currentSegment.Add(pt);
                }
            }

            if (currentSegment is { Count: >= 2 })
            {
                survivingSegments.Add(currentSegment);
            }

            if (!hitAny)
            {
                continue;
            }

            CurrentPage.Strokes.RemoveAt(i);
            RecordRemovedStrokeForUndo(active, stroke);

            foreach (var seg in survivingSegments)
            {
                var split = new InkStroke
                {
                    UndoId = stroke.UndoId,
                    PenType = stroke.PenType,
                    ColorArgb = stroke.ColorArgb,
                    Opacity = stroke.Opacity,
                    Points = seg,
                    CreatedMs = stroke.CreatedMs
                };
                CurrentPage.Strokes.Add(split);
                active.SplitAddedStrokesThisDrag.Add(split);
            }
        }

        // 几何图形在面积擦大范围覆盖边界时支持清除
        for (var i = CurrentPage.Shapes.Count - 1; i >= 0; i--)
        {
            var shape = CurrentPage.Shapes[i];
            if (HitTestShape(shape, cx, cy, MathF.Min(halfW, halfH) * 0.5f))
            {
                CurrentPage.Shapes.RemoveAt(i);
                active.ErasedShapesThisDrag.Add(shape);
            }
        }
    }

    private static void RecordRemovedStrokeForUndo(ActivePointerStroke active, InkStroke removed)
    {
        // 若被再次切碎的是本次拖拽刚生成的新子段，直接从本次新增列表中剔除，保持一次撤回就能完整还原原始整笔
        if (!active.SplitAddedStrokesThisDrag.Remove(removed))
        {
            active.ErasedStrokesThisDrag.Add(removed);
        }
    }

    private static bool StrokeQuickBoundsOverlap(InkStroke stroke, float cx, float cy, float halfW, float halfH)
    {
        if (stroke.Points.Count == 0) return false;
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        foreach (var p in stroke.Points)
        {
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }
        const float pad = 16f;
        return maxX >= cx - halfW - pad && minX <= cx + halfW + pad &&
               maxY >= cy - halfH - pad && minY <= cy + halfH + pad;
    }

    private static List<InkPoint> DensifyStrokePoints(IReadOnlyList<InkPoint> points, float maxStepPx)
    {
        var result = new List<InkPoint>(points.Count);
        if (points.Count == 0) return result;
        result.Add(points[0]);
        for (var i = 1; i < points.Count; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            var dist = float.Hypot(b.X - a.X, b.Y - a.Y);
            if (dist > maxStepPx)
            {
                var steps = (int)MathF.Ceiling(dist / maxStepPx);
                for (var s = 1; s < steps; s++)
                {
                    var t = (float)s / steps;
                    result.Add(new InkPoint(
                        a.X + (b.X - a.X) * t,
                        a.Y + (b.Y - a.Y) * t,
                        a.Width + (b.Width - a.Width) * t));
                }
            }
            result.Add(b);
        }
        return result;
    }

    private static bool HitTestStrokeCircle(InkStroke stroke, float cx, float cy, float radius)
    {
        foreach (var p in stroke.Points)
        {
            if (float.Hypot(p.X - cx, p.Y - cy) <= radius + p.Width * 0.5f)
            {
                return true;
            }
        }
        return false;
    }

    private static (float MinX, float MinY, float MaxX, float MaxY) GetShapeWorldBounds(InkShapeElement shape)
    {
        if (shape.Vertices.Count > 0)
        {
            var minX = float.MaxValue;
            var minY = float.MaxValue;
            var maxX = float.MinValue;
            var maxY = float.MinValue;
            foreach (var v in shape.Vertices)
            {
                minX = MathF.Min(minX, v.X);
                minY = MathF.Min(minY, v.Y);
                maxX = MathF.Max(maxX, v.X);
                maxY = MathF.Max(maxY, v.Y);
            }
            return (minX, minY, maxX, maxY);
        }

        var dx = shape.EndX - shape.StartX;
        var dy = shape.EndY - shape.StartY;
        var absDx = MathF.Abs(dx);
        var absDy = MathF.Abs(dy);

        switch (shape.Kind)
        {
            case GeometricShapeKind.CenteredCircle:
            case GeometricShapeKind.CenteredDashedCircle:
            {
                var r = float.Hypot(dx, dy);
                return (shape.StartX - r, shape.StartY - r, shape.StartX + r, shape.StartY + r);
            }

            case GeometricShapeKind.CenteredSquare:
            {
                var half = MathF.Max(absDx, absDy);
                return (shape.StartX - half, shape.StartY - half, shape.StartX + half, shape.StartY + half);
            }

            case GeometricShapeKind.CenteredEllipse:
            case GeometricShapeKind.CenteredEllipseWithFocal:
                return (shape.StartX - absDx, shape.StartY - absDy, shape.StartX + absDx, shape.StartY + absDy);

            case GeometricShapeKind.Circle:
            {
                var cx = (shape.StartX + shape.EndX) * 0.5f;
                var cy = (shape.StartY + shape.EndY) * 0.5f;
                var r = MathF.Max(absDx, absDy) * 0.5f;
                return (cx - r, cy - r, cx + r, cy + r);
            }

            case GeometricShapeKind.Axis2D:
            case GeometricShapeKind.CoordinateRight:
            case GeometricShapeKind.CoordinateTop:
            case GeometricShapeKind.CoordinateFirstQuadrant:
            {
                var signX = dx >= 0f ? 1f : -1f;
                var signY = dy >= 0f ? 1f : -1f;
                var shortX = shape.Kind is GeometricShapeKind.CoordinateRight or GeometricShapeKind.CoordinateFirstQuadrant;
                var shortY = shape.Kind is GeometricShapeKind.CoordinateTop or GeometricShapeKind.CoordinateFirstQuadrant;
                var xStart = shortX ? shape.StartX - signX * 24f : shape.StartX - dx;
                var yStart = shortY ? shape.StartY - signY * 24f : shape.StartY - dy;
                return (
                    MathF.Min(MathF.Min(shape.StartX, shape.EndX), xStart),
                    MathF.Min(MathF.Min(shape.StartY, shape.EndY), yStart),
                    MathF.Max(MathF.Max(shape.StartX, shape.EndX), xStart),
                    MathF.Max(MathF.Max(shape.StartY, shape.EndY), yStart));
            }

            case GeometricShapeKind.Axis3D:
            {
                var signX = dx >= 0f ? 1f : -1f;
                var signY = dy >= 0f ? 1f : -1f;
                var dist = (absDx + absDy) * 0.5f;
                var zEndX = shape.StartX - signX * (dist / 1.76f);
                var zEndY = shape.StartY - signY * (dist / 1.76f);
                return (
                    MathF.Min(MathF.Min(shape.StartX, shape.EndX), zEndX),
                    MathF.Min(MathF.Min(shape.StartY, shape.EndY), zEndY),
                    MathF.Max(MathF.Max(shape.StartX, shape.EndX), zEndX),
                    MathF.Max(MathF.Max(shape.StartY, shape.EndY), zEndY));
            }

            default:
                return (
                    MathF.Min(shape.StartX, shape.EndX),
                    MathF.Min(shape.StartY, shape.EndY),
                    MathF.Max(shape.StartX, shape.EndX),
                    MathF.Max(shape.StartY, shape.EndY));
        }
    }

    private static bool HitTestShape(InkShapeElement shape, float cx, float cy, float radius)
    {
        var (minX, minY, maxX, maxY) = GetShapeWorldBounds(shape);
        return cx >= minX - radius && cx <= maxX + radius && cy >= minY - radius && cy <= maxY + radius;
    }

    private void SelectElementsInsidePolygon(List<(float X, float Y)> polygon)
    {
        if (polygon.Count < 3) return;

        foreach (var stroke in CurrentPage.Strokes)
        {
            stroke.IsSelected = IsStrokeHitByPolygon(stroke, polygon);
        }

        foreach (var shape in CurrentPage.Shapes)
        {
            shape.IsSelected = IsShapeHitByPolygon(shape, polygon);
        }

        foreach (var img in CurrentPage.Images)
        {
            img.IsSelected = IsRectHitByPolygon(img.X, img.Y, img.X + img.Width, img.Y + img.Height, polygon);
        }
    }

    private static bool IsStrokeHitByPolygon(InkStroke stroke, IReadOnlyList<(float X, float Y)> polygon)
    {
        var pts = stroke.Points;
        for (var i = 0; i < pts.Count; i++)
        {
            if (IsPointInPolygon(pts[i].X, pts[i].Y, polygon)) return true;
            if (i > 0 && DoesSegmentIntersectPolygon(pts[i - 1].X, pts[i - 1].Y, pts[i].X, pts[i].Y, polygon))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsShapeHitByPolygon(InkShapeElement shape, IReadOnlyList<(float X, float Y)> polygon)
    {
        if (shape.Vertices.Count >= 2)
        {
            for (var i = 0; i < shape.Vertices.Count; i++)
            {
                var a = shape.Vertices[i];
                var b = shape.Vertices[(i + 1) % shape.Vertices.Count];
                if (IsPointInPolygon(a.X, a.Y, polygon)) return true;
                if (DoesSegmentIntersectPolygon(a.X, a.Y, b.X, b.Y, polygon)) return true;
            }
            if (shape.Vertices.Count >= 3 && IsPointInPolygon(polygon[0].X, polygon[0].Y, shape.Vertices))
            {
                return true;
            }
            return false;
        }

        if (shape.Kind is GeometricShapeKind.Line or GeometricShapeKind.DashedLine or GeometricShapeKind.DottedLine
            or GeometricShapeKind.Arrow or GeometricShapeKind.DoubleArrow)
        {
            return IsPointInPolygon(shape.StartX, shape.StartY, polygon) ||
                   IsPointInPolygon(shape.EndX, shape.EndY, polygon) ||
                   DoesSegmentIntersectPolygon(shape.StartX, shape.StartY, shape.EndX, shape.EndY, polygon);
        }

        var (minX, minY, maxX, maxY) = GetShapeWorldBounds(shape);

        if (shape.Kind is GeometricShapeKind.Ellipse or GeometricShapeKind.Circle
            or GeometricShapeKind.CenteredCircle or GeometricShapeKind.CenteredDashedCircle
            or GeometricShapeKind.CenteredEllipse or GeometricShapeKind.CenteredEllipseWithFocal)
        {
            var cx = (minX + maxX) * 0.5f;
            var cy = (minY + maxY) * 0.5f;
            var rx = MathF.Max(1f, (maxX - minX) * 0.5f);
            var ry = MathF.Max(1f, (maxY - minY) * 0.5f);
            if (IsPointInPolygon(cx, cy, polygon)) return true;

            const int samples = 24;
            var prevX = cx + rx;
            var prevY = cy;
            for (var i = 1; i <= samples; i++)
            {
                var ang = i * (2f * MathF.PI / samples);
                var x = cx + rx * MathF.Cos(ang);
                var y = cy + ry * MathF.Sin(ang);
                if (IsPointInPolygon(x, y, polygon) || DoesSegmentIntersectPolygon(prevX, prevY, x, y, polygon))
                {
                    return true;
                }
                prevX = x;
                prevY = y;
            }

            var nx = (polygon[0].X - cx) / rx;
            var ny = (polygon[0].Y - cy) / ry;
            return nx * nx + ny * ny <= 1f;
        }

        return IsRectHitByPolygon(minX, minY, maxX, maxY, polygon);
    }

    private static bool IsRectHitByPolygon(
        float minX,
        float minY,
        float maxX,
        float maxY,
        IReadOnlyList<(float X, float Y)> polygon)
    {
        var cx = (minX + maxX) * 0.5f;
        var cy = (minY + maxY) * 0.5f;
        if (IsPointInPolygon(cx, cy, polygon) ||
            IsPointInPolygon(minX, minY, polygon) ||
            IsPointInPolygon(maxX, minY, polygon) ||
            IsPointInPolygon(maxX, maxY, polygon) ||
            IsPointInPolygon(minX, maxY, polygon))
        {
            return true;
        }

        if (DoesSegmentIntersectPolygon(minX, minY, maxX, minY, polygon) ||
            DoesSegmentIntersectPolygon(maxX, minY, maxX, maxY, polygon) ||
            DoesSegmentIntersectPolygon(maxX, maxY, minX, maxY, polygon) ||
            DoesSegmentIntersectPolygon(minX, maxY, minX, minY, polygon))
        {
            return true;
        }

        var p0 = polygon[0];
        return p0.X >= minX && p0.X <= maxX && p0.Y >= minY && p0.Y <= maxY;
    }

    private static bool DoesSegmentIntersectPolygon(
        float ax,
        float ay,
        float bx,
        float by,
        IReadOnlyList<(float X, float Y)> poly)
    {
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            if (SegmentsIntersect(ax, ay, bx, by, poly[j].X, poly[j].Y, poly[i].X, poly[i].Y))
            {
                return true;
            }
        }
        return false;
    }

    private static bool SegmentsIntersect(
        float ax, float ay, float bx, float by,
        float cx, float cy, float dx, float dy)
    {
        var o1 = Cross(bx - ax, by - ay, cx - ax, cy - ay);
        var o2 = Cross(bx - ax, by - ay, dx - ax, dy - ay);
        var o3 = Cross(dx - cx, dy - cy, ax - cx, ay - cy);
        var o4 = Cross(dx - cx, dy - cy, bx - cx, by - cy);

        if (((o1 > 0f && o2 < 0f) || (o1 < 0f && o2 > 0f)) &&
            ((o3 > 0f && o4 < 0f) || (o3 < 0f && o4 > 0f)))
        {
            return true;
        }

        return (MathF.Abs(o1) < 1e-4f && OnSegment(ax, ay, bx, by, cx, cy)) ||
               (MathF.Abs(o2) < 1e-4f && OnSegment(ax, ay, bx, by, dx, dy)) ||
               (MathF.Abs(o3) < 1e-4f && OnSegment(cx, cy, dx, dy, ax, ay)) ||
               (MathF.Abs(o4) < 1e-4f && OnSegment(cx, cy, dx, dy, bx, by));
    }

    private static float Cross(float ux, float uy, float vx, float vy) => ux * vy - uy * vx;

    private static bool OnSegment(float ax, float ay, float bx, float by, float px, float py) =>
        px >= MathF.Min(ax, bx) - 1e-3f && px <= MathF.Max(ax, bx) + 1e-3f &&
        py >= MathF.Min(ay, by) - 1e-3f && py <= MathF.Max(ay, by) + 1e-3f;

    private static bool IsPointInPolygon(float x, float y, IReadOnlyList<(float X, float Y)> poly)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var xi = poly[i].X;
            var yi = poly[i].Y;
            var xj = poly[j].X;
            var yj = poly[j].Y;
            var intersect = ((yi > y) != (yj > y)) &&
                            (x < (xj - xi) * (y - yi) / ((yj - yi) + 0.00001f) + xi);
            if (intersect) inside = !inside;
        }
        return inside;
    }

    private float ResolveBasePenWidth(InkGlideSettings settings)
    {
        if (ActivePenWidthOverride > 0.5f)
        {
            return ActivePenWidthOverride;
        }

        return ActivePenType switch
        {
            PenToolType.SoftPen => (float)settings.SoftPenWidth,
            PenToolType.Highlighter => (float)settings.HighlighterWidth,
            PenToolType.Laser => (float)settings.LaserWidth,
            _ => (float)settings.HardPenWidth
        };
    }

    private float ComputeToolEraserRadiusPx() => ActiveEraserSizeLevel switch
    {
        0 => 16f,
        1 => 26f,
        2 => 40f,
        3 => 60f,
        _ => 84f
    };

    private BoundedUndoStack GetUndoStack(string pageGuid)
    {
        if (!_undoStacks.TryGetValue(pageGuid, out var s))
        {
            s = new BoundedUndoStack(MaxUndoDepth);
            _undoStacks[pageGuid] = s;
        }
        return s;
    }

    private BoundedUndoStack GetRedoStack(string pageGuid)
    {
        if (!_redoStacks.TryGetValue(pageGuid, out var s))
        {
            s = new BoundedUndoStack(MaxUndoDepth);
            _redoStacks[pageGuid] = s;
        }
        return s;
    }

    private void PushUndo(InkUndoAction action)
    {
        GetUndoStack(CurrentPage.PageGuid).Push(action);
        GetRedoStack(CurrentPage.PageGuid).Clear();
    }

    private sealed class BoundedUndoStack(int capacity)
    {
        private readonly LinkedList<InkUndoAction> _items = new();
        private readonly int _capacity = Math.Max(1, capacity);

        public int Count => _items.Count;

        public void Push(InkUndoAction action)
        {
            _items.AddLast(action);
            while (_items.Count > _capacity)
            {
                _items.RemoveFirst();
            }
        }

        public InkUndoAction Pop()
        {
            var last = _items.Last ?? throw new InvalidOperationException("撤销栈为空。");
            _items.RemoveLast();
            return last.Value;
        }

        public void Clear() => _items.Clear();
    }

    private void ReindexPages()
    {
        for (var i = 0; i < Pages.Count; i++)
        {
            Pages[i].PageIndex = (uint)i;
        }
    }

    private void DrainPendingRecoveryJobs()
    {
        while (true)
        {
            (string Path, List<InkCanvasPage> Snapshot, bool HasContent, long Version) job;
            lock (_recoveryQueueSync)
            {
                if (_pendingRecoveryJob is null)
                {
                    _recoveryWorkerActive = false;
                    return;
                }

                job = _pendingRecoveryJob.Value;
                _pendingRecoveryJob = null;
            }

            WriteRecoverySnapshotIfLatest(job.Path, job.Snapshot, job.HasContent, job.Version);
        }
    }

    private void WriteRecoverySnapshotIfLatest(
        string path,
        List<InkCanvasPage> snapshot,
        bool hasContent,
        long version)
    {
        try
        {
            lock (_recoveryFileSync)
            {
                if (version <= _lastFlushedRecoveryVersion)
                {
                    return;
                }

                if (hasContent)
                {
                    UInkV11Codec.SaveDocument(path, snapshot);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }

                _lastFlushedRecoveryVersion = version;
            }
        }
        catch
        {
            // 恢复文件写入失败不影响前台教学书写。
        }
    }

    private List<InkCanvasPage> CreateRecoverySnapshot()
    {
        var snapshot = new List<InkCanvasPage>(Pages.Count);
        foreach (var p in Pages)
        {
            var copy = new InkCanvasPage
            {
                PageGuid = p.PageGuid,
                PageIndex = p.PageIndex,
                SlideId = p.SlideId,
                Background = p.Background,
                Grid = p.Grid,
                ViewportX = p.ViewportX,
                ViewportY = p.ViewportY,
                ViewportScale = p.ViewportScale
            };
            foreach (var stroke in p.Strokes)
            {
                copy.Strokes.Add(stroke.Clone());
            }

            foreach (var shape in p.Shapes)
            {
                copy.Shapes.Add(shape.Clone());
            }

            foreach (var img in p.Images)
            {
                copy.Images.Add(img.Clone());
            }

            snapshot.Add(copy);
        }
        return snapshot;
    }

    private void TryAppendStrokeRecovery(InkStroke _)
    {
        _nextContentId++;
        TryFlushRecoveryAfterCommit();
    }

    private void TryAppendClearRecovery()
    {
        _nextContentId++;
        _nextUndoId++;
        TryFlushRecoveryAfterCommit();
    }

    private void TryFlushRecoveryAfterCommit()
    {
        var path = _recoveryUinkPath;
        if (string.IsNullOrWhiteSpace(path)) return;

        var snapshot = CreateRecoverySnapshot();
        var hasContent = snapshot.Any(p => p.HasAnyContent);
        var version = Interlocked.Increment(ref _recoveryVersion);
        var shouldStartWorker = false;
        lock (_recoveryQueueSync)
        {
            _pendingRecoveryJob = (path, snapshot, hasContent, version);
            if (!_recoveryWorkerActive)
            {
                _recoveryWorkerActive = true;
                shouldStartWorker = true;
            }
        }

        if (shouldStartWorker)
        {
            _ = Task.Run(DrainPendingRecoveryJobs);
        }
    }
}
