using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using InkGlide.Core.Models;
using InkGlide.Ink.Engine;
using InkGlide.Ink.Models;
using InkGlide.Ink.Performance;
using InkGlide.Ink.Rendering;
using SkiaSharp;

namespace InkGlide.Desktop.Controls;

/// <summary>
/// 高帧率 Skia GPU 画布表面控件：
/// 1. 使用 Avalonia ICustomDrawOperation 直连 Skia GPU 上下文渲染墨迹与底图；
/// 2. 将鼠标、触摸与触控笔输入统一封装为值类型 ContactSample 写入无锁队列；
/// 3. 将真实每帧渲染耗时回传至 PerformanceTelemetryService，为设置中心性能卡片提供实时遥测。
/// </summary>
public sealed class InkCanvasSurfaceControl : Control, IDisposable
{
    private readonly InkSkiaRenderer _renderer = new();
    private readonly Stopwatch _frameClock = Stopwatch.StartNew();
    private readonly DispatcherTimer _renderTimer;
    private readonly Dictionary<int, Point> _activeTouchPoints = [];
    private readonly HashSet<int> _pressedPointers = [];

    private InkDocumentSession _session;
    private Func<InkGlideSettings> _settingsProvider;
    private PerformanceTelemetryService? _telemetry;
    private double _lastTickMs;
    private bool _isPanningWithMiddleButton;
    private Point _lastPanPoint;
    private bool _isPinching;
    private double _lastPinchDist;
    private double _lastPinchAngleRad;
    private Point _lastPinchMid;
    private bool _disposed;

    public bool DrawOpaqueBackground { get; set; }
    public SKColor? CustomBackdropColor { get; set; }
    public bool AllowViewportPanZoom { get; set; } = true;
    public bool AllowTwoFingerTouchGestures { get; set; } = true;
    public bool IsRoamingMode { get; set; }
    public bool IsCanvasFrozen { get; set; }
    public Func<(SKBitmap? Bitmap, bool Owned)>? CustomBackgroundProvider { get; set; }
    public Func<RetainedSkBitmap.Lease?>? CustomBackgroundLeaseProvider { get; set; }

    public InkDocumentSession Session
    {
        get => _session;
        set
        {
            _session = value;
            InvalidateVisual();
        }
    }

    public event Action? CanvasPointerPressed;
    public event Action? PointerStrokeStarted;
    public event Action? PointerEraseStarted;

    public InkCanvasSurfaceControl()
        : this(new InkDocumentSession(), () => new InkGlideSettings(), null)
    {
    }

    public InkCanvasSurfaceControl(
        InkDocumentSession session,
        Func<InkGlideSettings> settingsProvider,
        PerformanceTelemetryService? telemetry = null)
    {
        _session = session;
        _settingsProvider = settingsProvider;
        _telemetry = telemetry;
        ClipToBounds = true;

        var fps = Math.Clamp(_settingsProvider().PerformanceCanvasFps, 30, 240);
        _renderTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(1000.0 / fps)
        };
        _renderTimer.Tick += OnRenderTick;
        _renderTimer.Start();
    }

    public void ReconfigureTargetFps(int canvasFps)
    {
        var fps = Math.Clamp(canvasFps <= 0 ? 120 : canvasFps, 30, 240);
        _renderTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / fps);
    }

    public void RequestImmediateRepaint() => InvalidateVisual();

    private void OnRenderTick(object? sender, EventArgs e)
    {
        if (!IsVisible || _disposed) return;

        var nowMs = _frameClock.Elapsed.TotalMilliseconds;
        var dtSec = (float)Math.Clamp((nowMs - _lastTickMs) / 1000.0, 0.001, 0.1);
        _lastTickMs = nowMs;

        var needsDraw = _session.TickFrame(_settingsProvider(), dtSec);
        if (needsDraw)
        {
            InvalidateVisual();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        CanvasPointerPressed?.Invoke();
        var pt = e.GetCurrentPoint(this);
        var pos = pt.Position;

        if (AllowViewportPanZoom && (pt.Properties.IsMiddleButtonPressed ||
            (IsRoamingMode && (e.Pointer.Type != PointerType.Mouse || pt.Properties.IsLeftButtonPressed))))
        {
            _isPanningWithMiddleButton = true;
            _lastPanPoint = pos;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (e.Pointer.Type == PointerType.Touch)
        {
            _activeTouchPoints[e.Pointer.Id] = pos;
            var settings = _settingsProvider();
            var anyTwoFingerGesture = settings.TwoFingerTranslateEnabled ||
                                      settings.TwoFingerZoomEnabled ||
                                      settings.TwoFingerRotateEnabled;
            if ((AllowViewportPanZoom || AllowTwoFingerTouchGestures) && !settings.MultiTouchWriteEnabled && anyTwoFingerGesture && _activeTouchPoints.Count == 2)
            {
                _pressedPointers.Clear();
                _session.CancelActivePointers();
                BeginTwoFingerGesture();
                InvalidateVisual();
                e.Handled = true;
                return;
            }
        }

        if (IsCanvasFrozen || _session.ActiveTool == CanvasWorkTool.Select)
        {
            return;
        }

        if (e.Pointer.Type == PointerType.Mouse && !pt.Properties.IsLeftButtonPressed)
        {
            return;
        }

        _pressedPointers.Add(e.Pointer.Id);
        e.Pointer.Capture(this);
        var sample = CreateSample(e, pt, isDown: true, isUp: false);
        _session.EnqueueSample(sample);

        if (_session.ActiveTool == CanvasWorkTool.Eraser || sample.IsEraserTail)
        {
            PointerEraseStarted?.Invoke();
        }
        else if (_session.ActiveTool is CanvasWorkTool.Pen or CanvasWorkTool.Shape)
        {
            PointerStrokeStarted?.Invoke();
        }

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pt = e.GetCurrentPoint(this);
        var pos = pt.Position;

        if (_isPanningWithMiddleButton)
        {
            var dx = (float)(pos.X - _lastPanPoint.X);
            var dy = (float)(pos.Y - _lastPanPoint.Y);
            _lastPanPoint = pos;
            var panDevice = ResolveDeviceKind(e.Pointer.Type);
            _session.ApplyPan(dx, dy, panDevice, dx * 24f, dy * 24f);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (e.Pointer.Type == PointerType.Touch && _activeTouchPoints.ContainsKey(e.Pointer.Id))
        {
            _activeTouchPoints[e.Pointer.Id] = pos;
            if (_isPinching && _activeTouchPoints.Count == 2)
            {
                UpdateTwoFingerGesture();
                InvalidateVisual();
                e.Handled = true;
                return;
            }
        }

        var deviceKind = ResolveDeviceKind(e.Pointer.Type);
        _session.UpdateHoverCursor((float)pos.X, (float)pos.Y, deviceKind);

        if (_session.ActiveTool == CanvasWorkTool.Select)
        {
            return;
        }

        // 严禁任何悬停移动（未按下鼠标左键 / 触控笔悬停未触屏）触发书写或擦除采样
        if (!_pressedPointers.Contains(e.Pointer.Id) ||
            (e.Pointer.Type == PointerType.Mouse && !pt.Properties.IsLeftButtonPressed))
        {
            InvalidateVisual();
            return;
        }

        _session.EnqueueSample(CreateSample(e, pt, isDown: false, isUp: false));
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pt = e.GetCurrentPoint(this);

        if (_isPanningWithMiddleButton)
        {
            _isPanningWithMiddleButton = false;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        if (e.Pointer.Type == PointerType.Touch)
        {
            _activeTouchPoints.Remove(e.Pointer.Id);
            if (_activeTouchPoints.Count < 2)
            {
                _isPinching = false;
            }
        }

        if (_session.ActiveTool == CanvasWorkTool.Select)
        {
            return;
        }

        if (!_pressedPointers.Remove(e.Pointer.Id))
        {
            return;
        }

        _session.EnqueueSample(CreateSample(e, pt, isDown: false, isUp: true));
        e.Pointer.Capture(null);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!AllowViewportPanZoom) return;

        var pos = e.GetPosition(this);
        var factor = e.Delta.Y > 0 ? 1.12f : 0.89f;
        _session.ApplyZoom(factor, (float)pos.X, (float)pos.Y);
        InvalidateVisual();
        e.Handled = true;
    }

    private void BeginTwoFingerGesture()
    {
        var pts = _activeTouchPoints.Values.ToArray();
        if (pts.Length < 2) return;
        _isPinching = true;
        _lastPinchDist = Math.Max(8.0, double.Hypot(pts[1].X - pts[0].X, pts[1].Y - pts[0].Y));
        _lastPinchAngleRad = Math.Atan2(pts[1].Y - pts[0].Y, pts[1].X - pts[0].X);
        _lastPinchMid = new Point((pts[0].X + pts[1].X) * 0.5, (pts[0].Y + pts[1].Y) * 0.5);
    }

    private void UpdateTwoFingerGesture()
    {
        var pts = _activeTouchPoints.Values.ToArray();
        if (pts.Length < 2) return;

        var settings = _settingsProvider();
        var dist = Math.Max(8.0, double.Hypot(pts[1].X - pts[0].X, pts[1].Y - pts[0].Y));
        var angleRad = Math.Atan2(pts[1].Y - pts[0].Y, pts[1].X - pts[0].X);
        var mid = new Point((pts[0].X + pts[1].X) * 0.5, (pts[0].Y + pts[1].Y) * 0.5);

        var dx = (float)(mid.X - _lastPinchMid.X);
        var dy = (float)(mid.Y - _lastPinchMid.Y);
        var scaleFactor = (float)(dist / _lastPinchDist);

        // 归一化双指角度增量到 [-π, π]，防止跨越 ±180° 时出现跳变翻转
        var deltaRad = angleRad - _lastPinchAngleRad;
        while (deltaRad > Math.PI) deltaRad -= 2 * Math.PI;
        while (deltaRad < -Math.PI) deltaRad += 2 * Math.PI;
        var deltaDeg = (float)(deltaRad * (180.0 / Math.PI));

        _session.ApplyTwoFingerTransform(
            dx,
            dy,
            scaleFactor,
            deltaDeg,
            (float)mid.X,
            (float)mid.Y,
            settings.TwoFingerTranslateEnabled,
            settings.TwoFingerZoomEnabled,
            settings.TwoFingerRotateEnabled);

        _lastPinchDist = dist;
        _lastPinchAngleRad = angleRad;
        _lastPinchMid = mid;
    }

    private ContactSample CreateSample(PointerEventArgs e, PointerPoint pt, bool isDown, bool isUp)
    {
        var pos = pt.Position;
        var props = pt.Properties;
        var deviceKind = ResolveDeviceKind(e.Pointer.Type);
        var pressure = props.Pressure is > 0f and <= 1f ? props.Pressure : 0.5f;
        var isEraserTail = props.IsEraser;

        // 触控接触面积从物理像素/近似值换算，大屏触摸驱动上报大面积时可触发手掌擦
        float contactWmm = 6f;
        float contactHmm = 6f;
        if (deviceKind == InputDeviceKind.Touch && props.IsInverted)
        {
            contactWmm = 30f;
            contactHmm = 30f;
        }

        return new ContactSample(
            PointerId: (uint)e.Pointer.Id,
            X: (float)pos.X,
            Y: (float)pos.Y,
            TimestampMs: _frameClock.Elapsed.TotalMilliseconds,
            Pressure: pressure,
            ContactWidthMm: contactWmm,
            ContactHeightMm: contactHmm,
            DeviceKind: deviceKind,
            IsEraserTail: isEraserTail,
            IsDown: isDown,
            IsUp: isUp);
    }

    private InputDeviceKind ResolveDeviceKind(PointerType type)
    {
        if (type == PointerType.Touch) return InputDeviceKind.Touch;
        if (type == PointerType.Pen) return InputDeviceKind.ScreenPen;
        return _settingsProvider().InjectedMouseAsTablet ? InputDeviceKind.Tablet : InputDeviceKind.Mouse;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(0, 0, Bounds.Width, Bounds.Height);
        if (bounds.Width <= 1 || bounds.Height <= 1) return;

        context.Custom(new SkiaCanvasDrawOp(
            bounds,
            _renderer,
            _session,
            _settingsProvider(),
            DrawOpaqueBackground,
            CustomBackdropColor,
            CustomBackgroundProvider,
            CustomBackgroundLeaseProvider,
            _telemetry));
    }

    private sealed class SkiaCanvasDrawOp : ICustomDrawOperation
    {
        private readonly InkSkiaRenderer _renderer;
        private readonly InkDocumentSession _session;
        private readonly InkGlideSettings _settings;
        private readonly bool _drawOpaqueBg;
        private readonly SKColor? _customBackdropColor;
        private readonly Func<(SKBitmap? Bitmap, bool Owned)>? _bgProvider;
        private readonly Func<RetainedSkBitmap.Lease?>? _bgLeaseProvider;
        private readonly PerformanceTelemetryService? _telemetry;

        public Rect Bounds { get; }

        public SkiaCanvasDrawOp(
            Rect bounds,
            InkSkiaRenderer renderer,
            InkDocumentSession session,
            InkGlideSettings settings,
            bool drawOpaqueBg,
            SKColor? customBackdropColor,
            Func<(SKBitmap? Bitmap, bool Owned)>? bgProvider,
            Func<RetainedSkBitmap.Lease?>? bgLeaseProvider,
            PerformanceTelemetryService? telemetry)
        {
            Bounds = bounds;
            _renderer = renderer;
            _session = session;
            _settings = settings;
            _drawOpaqueBg = drawOpaqueBg;
            _customBackdropColor = customBackdropColor;
            _bgProvider = bgProvider;
            _bgLeaseProvider = bgLeaseProvider;
            _telemetry = telemetry;
        }

        public void Dispose() { }
        public bool Equals(ICustomDrawOperation? other) => false;
        public bool HitTest(Point p) => Bounds.Contains(p);

        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) as ISkiaSharpApiLeaseFeature;
            if (leaseFeature is null) return;

            var sw = Stopwatch.StartNew();
            using var lease = leaseFeature.Lease();
            var skCanvas = lease.SkCanvas;
            var w = Math.Max(1, (int)Math.Ceiling(Bounds.Width));
            var h = Math.Max(1, (int)Math.Ceiling(Bounds.Height));

            SKBitmap? bgBmp = null;
            var ownedBg = false;
            RetainedSkBitmap.Lease? bgLease = null;
            try
            {
                if (_bgLeaseProvider is not null)
                {
                    bgLease = _bgLeaseProvider();
                    bgBmp = bgLease?.Bitmap;
                }
                else if (_bgProvider is not null)
                {
                    (bgBmp, ownedBg) = _bgProvider();
                }

                SKMatrix? bgTransform = null;
                if (bgBmp is not null && bgBmp.Handle != nint.Zero && bgBmp.Width > 0 && bgBmp.Height > 0)
                {
                    var page = _session.CurrentPage;
                    var scale = MathF.Min((float)w / bgBmp.Width, (float)h / bgBmp.Height);
                    var fitW = bgBmp.Width * scale;
                    var fitH = bgBmp.Height * scale;
                    var offsetX = (w - fitW) * 0.5f;
                    var offsetY = (h - fitH) * 0.5f;

                    var fitMatrix = SKMatrix.CreateScaleTranslation(scale, scale, offsetX, offsetY);
                    var vpMatrix = SKMatrix.CreateScaleTranslation(page.ViewportScale, page.ViewportScale, page.ViewportX, page.ViewportY);
                    bgTransform = vpMatrix.PreConcat(fitMatrix);
                }
                else
                {
                    bgBmp = null;
                }

                _renderer.RenderPage(skCanvas, w, h, _session, _settings, _drawOpaqueBg, bgBmp, bgTransform, _customBackdropColor);
            }
            finally
            {
                bgLease?.Dispose();
                if (ownedBg) bgBmp?.Dispose();
                sw.Stop();
                _telemetry?.RecordFrameCost(sw.Elapsed.TotalMilliseconds);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _renderTimer.Stop();
        _renderer.Dispose();
    }
}
