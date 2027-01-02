namespace InkGlide.Ink.Performance;

public enum PerformanceHealthLevel
{
    Abundant = 0,
    Balanced = 1,
    Tight = 2
}

public sealed record PerformanceTelemetrySnapshot(
    int LoadPercent,
    PerformanceHealthLevel HealthLevel,
    string HealthBadgeText,
    string SummaryText,
    double AverageRenderFps,
    double ComputeFps,
    double TheoreticalUnboundedFps,
    int MonitorRefreshRateHz,
    string ActiveBackendDescription);

/// <summary>
/// 2 秒滑动窗渲染遥测服务，为设置中心性能页的健康卡片提供帧率与负载指标。
/// 未开启画布时以极低开销静态基线评估硬件余量，书写期接入 Skia GPU 帧计时器实时更新。
/// </summary>
public sealed class PerformanceTelemetryService
{
    private readonly Queue<double> _frameCostMsWindow = new();
    private readonly object _sync = new();
    private int _monitorRefreshRateHz = 60;
    private string _activeBackend = "Direct3D / ANGLE 硬件加速（自动）";

    public void UpdateHardwareBaseline(int monitorRefreshRateHz, string backendDescription)
    {
        lock (_sync)
        {
            _monitorRefreshRateHz = Math.Clamp(monitorRefreshRateHz, 30, 600);
            _activeBackend = backendDescription;
        }
    }

    public void RecordFrameCost(double frameCostMs)
    {
        if (!double.IsFinite(frameCostMs) || frameCostMs <= 0)
        {
            return;
        }

        lock (_sync)
        {
            _frameCostMsWindow.Enqueue(frameCostMs);
            while (_frameCostMsWindow.Count > 120)
            {
                _frameCostMsWindow.Dequeue();
            }
        }
    }

    public PerformanceTelemetrySnapshot GetSnapshot(int configuredCanvasFps)
    {
        lock (_sync)
        {
            var targetFps = configuredCanvasFps <= 0 ? _monitorRefreshRateHz : Math.Min(configuredCanvasFps, _monitorRefreshRateHz);
            targetFps = Math.Max(30, targetFps);

            double avgCostMs;
            if (_frameCostMsWindow.Count == 0)
            {
                // 空载待机态估算极低开销（约 0.35ms），避免未书写时误报高负载。
                avgCostMs = 0.35;
            }
            else
            {
                avgCostMs = _frameCostMsWindow.Average();
            }

            var frameBudgetMs = 1000.0 / targetFps;
            var loadPercent = (int)Math.Clamp(Math.Round(avgCostMs / frameBudgetMs * 100.0), 1, 99);
            var unboundedFps = Math.Clamp(1000.0 / Math.Max(0.15, avgCostMs), 1.0, 9999.0);
            var effectiveFps = Math.Min(targetFps, unboundedFps);

            var level = loadPercent switch
            {
                <= 45 => PerformanceHealthLevel.Abundant,
                <= 75 => PerformanceHealthLevel.Balanced,
                _ => PerformanceHealthLevel.Tight
            };

            var badge = level switch
            {
                PerformanceHealthLevel.Abundant => "充裕",
                PerformanceHealthLevel.Balanced => "适中",
                _ => "吃紧"
            };

            var summary = level switch
            {
                PerformanceHealthLevel.Abundant => "设备非常轻松，当前帧率下还有大量余量。",
                PerformanceHealthLevel.Balanced => "设备负载平稳，可流畅满足日常课堂书写与演示。",
                _ => "当前画布负载偏高，建议适当降低画布帧率或切换兼容回退模式。"
            };

            return new PerformanceTelemetrySnapshot(
                LoadPercent: loadPercent,
                HealthLevel: level,
                HealthBadgeText: badge,
                SummaryText: summary,
                AverageRenderFps: Math.Round(effectiveFps, 1),
                ComputeFps: Math.Round(effectiveFps, 1),
                TheoreticalUnboundedFps: Math.Round(unboundedFps, 0),
                MonitorRefreshRateHz: _monitorRefreshRateHz,
                ActiveBackendDescription: _activeBackend);
        }
    }
}
