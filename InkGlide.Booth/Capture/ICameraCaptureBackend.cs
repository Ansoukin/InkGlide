using InkGlide.Core.Models;

namespace InkGlide.Booth.Capture;

public sealed record CameraDeviceDescriptor(
    string DeviceId,
    string DisplayName,
    string BackendTag);

public sealed record CameraFormatDescriptor(
    int Width,
    int Height,
    int FrameRate,
    string Subtype,
    string Key)
{
    public string DisplayText => $"{Width} × {Height} @ {FrameRate} fps";
}

public sealed record CameraAdjustmentRanges(
    bool SupportsBrightness,
    double BrightnessMin,
    double BrightnessMax,
    double BrightnessValue,
    bool SupportsContrast,
    double ContrastMin,
    double ContrastMax,
    double ContrastValue,
    bool SupportsExposure,
    double ExposureMin,
    double ExposureMax,
    double ExposureValue,
    bool SupportsWhiteBalance,
    double WhiteBalanceMin,
    double WhiteBalanceMax,
    double WhiteBalanceValue);

public sealed record CameraFrameEventArgs(
    int Width,
    int Height,
    byte[] BgraBuffer,
    long TimestampTicks);

/// <summary>
/// 展台摄像头采集轻量双引擎抽象，完全基于系统原生媒体管线实现零第三方原生依赖，
/// 且在用户实际打开视频展台前绝不触发任何摄像头枚举或设备占用。
/// </summary>
public interface ICameraCaptureBackend : IAsyncDisposable
{
    string BackendName { get; }
    bool IsStreaming { get; }
    string? ActiveDeviceId { get; }
    IReadOnlyList<CameraFormatDescriptor> SupportedFormats { get; }
    CameraFormatDescriptor? ActiveFormat { get; }

    event Action<CameraFrameEventArgs>? FrameArrived;

    Task<IReadOnlyList<CameraDeviceDescriptor>> EnumerateDevicesAsync(CancellationToken cancellationToken = default);

    Task<bool> StartAsync(
        string? preferredDeviceId,
        BoothResolutionPreset resolutionPreset,
        string? preferredFormatKey = null,
        CancellationToken cancellationToken = default);

    Task<bool> SetFormatAsync(
        string? formatKey,
        BoothResolutionPreset fallbackPreset,
        CancellationToken cancellationToken = default);

    Task StopAsync();

    CameraAdjustmentRanges QueryAdjustments();

    void ApplyAdjustments(double? brightness = null, double? contrast = null, double? exposure = null, double? whiteBalance = null);
}
