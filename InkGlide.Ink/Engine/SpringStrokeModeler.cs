using InkGlide.Core.Models;
using InkGlide.Ink.Models;

namespace InkGlide.Ink.Engine;

/// <summary>
/// 弹簧-阻尼笔迹建模器：
/// 通过虚拟弹簧质点滤除教室红外触控框锯齿，结合硬件压感与运动速度计算自然笔锋，
/// 并支持 1-2 帧前瞻位置外推以降低大屏书写体感拖尾。
/// </summary>
public sealed class SpringStrokeModeler
{
    private float _posX;
    private float _posY;
    private float _velX;
    private float _velY;
    private float _lastWidth;
    private double _lastTimestampMs;
    private bool _initialized;

    public void Reset(float x, float y, float initialWidth, double timestampMs)
    {
        _posX = x;
        _posY = y;
        _velX = 0;
        _velY = 0;
        _lastWidth = initialWidth;
        _lastTimestampMs = timestampMs;
        _initialized = true;
    }

    /// <summary>
    /// 输入新采样点，返回平滑后的正式笔迹点与可选前瞻预测尾段点。
    /// </summary>
    public (InkPoint Filtered, IReadOnlyList<InkPoint> Predicted) PushSample(
        in ContactSample sample,
        PenToolType penType,
        float baseWidth,
        InkGlideSettings settings)
    {
        if (!_initialized)
        {
            Reset(sample.X, sample.Y, baseWidth, sample.TimestampMs);
            return (new InkPoint(sample.X, sample.Y, baseWidth), []);
        }

        var dtSec = (float)Math.Clamp((sample.TimestampMs - _lastTimestampMs) / 1000.0, 0.001, 0.05);
        _lastTimestampMs = sample.TimestampMs;

        // smoothingStrength 越大阻尼越柔和、越抗锯齿；设为 0 则近乎直通原始采样
        var smooth = (float)Math.Clamp(settings.SmoothingStrength, 0.0, 1.0);
        var stiffness = 240f - smooth * 140f;
        var damping = 2.0f * MathF.Sqrt(stiffness) * 0.92f;

        var ax = (sample.X - _posX) * stiffness - _velX * damping;
        var ay = (sample.Y - _posY) * stiffness - _velY * damping;
        _velX += ax * dtSec;
        _velY += ay * dtSec;
        _posX += _velX * dtSec;
        _posY += _velY * dtSec;

        // 防止低频采样步长下过冲偏离真实落点
        var blend = Math.Clamp(1.0f - smooth * 0.62f, 0.25f, 1.0f);
        _posX = _posX + (sample.X - _posX) * blend;
        _posY = _posY + (sample.Y - _posY) * blend;

        var speedPxPerSec = float.Hypot(_velX, _velY);
        var targetWidth = ComputeDynamicWidth(penType, baseWidth, sample.Pressure, speedPxPerSec, settings);
        _lastWidth = _lastWidth + (targetWidth - _lastWidth) * 0.35f;

        var filtered = new InkPoint(_posX, _posY, _lastWidth);
        var predicted = BuildPredictions(filtered, settings.PredictionLevel);
        return (filtered, predicted);
    }

    private static float ComputeDynamicWidth(
        PenToolType penType,
        float baseWidth,
        float pressure,
        float speedPxPerSec,
        InkGlideSettings settings)
    {
        if (penType is PenToolType.Highlighter or PenToolType.Laser)
        {
            return baseWidth;
        }

        if (penType == PenToolType.HardPen && !settings.VelocityTipEnabled)
        {
            return baseWidth;
        }

        var pressureFactor = 1.0f;
        var hasValidPressure = pressure is > 0.01f and < 0.999f;
        if (settings.PressureMode != PressureInputMode.Disabled)
        {
            if (settings.PressureMode == PressureInputMode.HardwarePressure ||
                (settings.PressureMode == PressureInputMode.Auto && hasValidPressure))
            {
                pressureFactor = 0.52f + Math.Clamp(pressure, 0.05f, 1.0f) * 0.85f;
            }
        }

        var velocityFactor = 1.0f;
        if (settings.VelocityTipEnabled &&
            (penType == PenToolType.SoftPen || settings.PressureMode == PressureInputMode.VelocitySimulated))
        {
            var strength = (float)Math.Clamp(settings.VelocityTipStrength, 0.0, 1.0);
            var normalizedSpeed = Math.Clamp(speedPxPerSec / 1800f, 0f, 1f);
            velocityFactor = 1.0f + strength * (0.28f - normalizedSpeed * 0.72f);
        }

        var combined = baseWidth * pressureFactor * velocityFactor;
        return Math.Clamp(combined, Math.Max(0.8f, baseWidth * 0.35f), baseWidth * 1.75f);
    }

    private IReadOnlyList<InkPoint> BuildPredictions(InkPoint current, InkPredictionLevel level)
    {
        var steps = level switch
        {
            InkPredictionLevel.Conservative => 1,
            InkPredictionLevel.Balanced => 2,
            InkPredictionLevel.Aggressive => 3,
            _ => 0
        };

        if (steps == 0 || float.Hypot(_velX, _velY) < 40f)
        {
            return [];
        }

        var list = new List<InkPoint>(steps);
        const float frameSec = 0.008f;
        for (var i = 1; i <= steps; i++)
        {
            var decay = MathF.Pow(0.75f, i - 1);
            var px = current.X + _velX * frameSec * i * decay;
            var py = current.Y + _velY * frameSec * i * decay;
            list.Add(new InkPoint(px, py, current.Width * MathF.Pow(0.95f, i)));
        }

        return list;
    }
}

/// <summary>
/// 大屏红外触控框断触接续追踪器：
/// 记录刚抬笔的笔迹尾端位置、速度向量与时间戳，在极短时间窗与物理毫米容差内自动续接。
/// </summary>
public sealed class TouchReconnectTracker
{
    private InkStroke? _lastStroke;
    private double _lastUpMs;
    private float _lastX;
    private float _lastY;
    private float _velX;
    private float _velY;
    private InputDeviceKind _lastDevice;
    private bool _lastWasPenTail;

    public void RecordStrokeLift(InkStroke stroke, double upTimestampMs, InputDeviceKind device, bool wasPenTail)
    {
        if (stroke.Points.Count == 0)
        {
            return;
        }

        _lastStroke = stroke;
        _lastUpMs = upTimestampMs;
        var last = stroke.Points[^1];
        _lastX = last.X;
        _lastY = last.Y;
        _lastDevice = device;
        _lastWasPenTail = wasPenTail;

        if (stroke.Points.Count >= 2)
        {
            var prev = stroke.Points[^2];
            _velX = (last.X - prev.X) * 60f;
            _velY = (last.Y - prev.Y) * 60f;
        }
        else
        {
            _velX = 0;
            _velY = 0;
        }
    }

    public InkStroke? TryClaimReconnect(
        in ContactSample downSample,
        InkGlideSettings settings,
        float pixelsPerMm)
    {
        if (_lastStroke is null)
        {
            return null;
        }

        var isTouch = downSample.DeviceKind == InputDeviceKind.Touch;
        var allow = (isTouch && settings.TouchReconnectEnabled) ||
                    (downSample.IsEraserTail && settings.TouchReconnectPenTail);
        if (!allow || downSample.DeviceKind != _lastDevice || downSample.IsEraserTail != _lastWasPenTail)
        {
            return null;
        }

        var gapMs = downSample.TimestampMs - _lastUpMs;
        if (gapMs < 0 || gapMs > settings.TouchReconnectMaxGapMs)
        {
            _lastStroke = null;
            return null;
        }

        var dtSec = (float)(gapMs / 1000.0);
        var extrapolatedX = _lastX + _velX * dtSec * 0.5f;
        var extrapolatedY = _lastY + _velY * dtSec * 0.5f;
        var distPx = Math.Min(
            float.Hypot(downSample.X - _lastX, downSample.Y - _lastY),
            float.Hypot(downSample.X - extrapolatedX, downSample.Y - extrapolatedY));
        var distMm = pixelsPerMm > 0.01f ? distPx / pixelsPerMm : distPx / 3.78f;

        if (distMm <= settings.TouchReconnectMaxDistMm)
        {
            var claimed = _lastStroke;
            _lastStroke = null;
            return claimed;
        }

        return null;
    }

    public void Clear() => _lastStroke = null;
}

/// <summary>
/// 物理毫米尺寸感知与多触点聚类手掌擦除判定器。
/// </summary>
public sealed class PalmEraserDetector
{
    private readonly Dictionary<uint, (float X, float Y, float AreaMm2)> _activeTouchContacts = [];

    public void UpdateContact(uint pointerId, float x, float y, float widthMm, float heightMm)
    {
        var area = MathF.Max(0f, widthMm * heightMm);
        _activeTouchContacts[pointerId] = (x, y, area);
    }

    public void RemoveContact(uint pointerId) => _activeTouchContacts.Remove(pointerId);

    public void Clear() => _activeTouchContacts.Clear();

    /// <summary>
    /// 判定当前触控是否构成手掌擦除（单点大面积接触或手掌侧压裂解出的密集多点聚类）。
    /// </summary>
    public (bool IsPalm, float EraserRadiusPx) Evaluate(
        in ContactSample sample,
        InkGlideSettings settings,
        float pixelsPerMm)
    {
        if (!settings.PalmEraserEnabled || sample.DeviceKind != InputDeviceKind.Touch)
        {
            return (false, 0f);
        }

        var singleArea = MathF.Max(0f, sample.ContactWidthMm * sample.ContactHeightMm);
        if (singleArea >= settings.PalmAreaThresholdMm2)
        {
            var eqRadiusMm = MathF.Sqrt(singleArea / MathF.PI) * (float)settings.PalmSizeMultiplier;
            var radiusPx = Math.Clamp(eqRadiusMm * pixelsPerMm, 26f, 140f);
            return (true, radiusPx);
        }

        // 多触点聚类：若 3 个及以上相邻触点落在 85mm 直径内，视为手掌侧压
        if (_activeTouchContacts.Count >= 3)
        {
            var clusterThresholdPx = 85f * pixelsPerMm;
            var nearby = 0;
            float maxDist = 0;
            foreach (var (_, pt) in _activeTouchContacts)
            {
                var d = float.Hypot(pt.X - sample.X, pt.Y - sample.Y);
                if (d <= clusterThresholdPx)
                {
                    nearby++;
                    if (d > maxDist) maxDist = d;
                }
            }

            if (nearby >= 3)
            {
                var radiusPx = Math.Clamp(MathF.Max(34f, maxDist * 0.65f) * (float)settings.PalmSizeMultiplier, 32f, 130f);
                return (true, radiusPx);
            }
        }

        return (false, 0f);
    }
}
