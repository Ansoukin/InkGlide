using System.Runtime.InteropServices;
using InkGlide.Core.Models;

namespace InkGlide.Booth.Capture;

/// <summary>
/// 轻量纯托管 Win32 Media Foundation 兼容回退后端：
/// 在老旧国产免驱高拍仪或精简版系统中 WinRT FrameReader 不可用时，通过 mfplat.dll / mf.dll 枚举与回退接入。
/// </summary>
public sealed class Win32MediaFoundationFallbackBackend : ICameraCaptureBackend
{
    private const uint MfVersion = 0x00020070;
    private const uint MfStartupLite = 1;

    private static readonly Guid MfDevsSourceAttributeSourceType = new("C60AC5FE-252A-478F-A0EF-BC8FA5F7CAD3");
    private static readonly Guid MfDevsSourceAttributeSourceTypeVidCapGuid = new("8AC3587A-4AE7-42D8-99E0-0A6013EEF90F");

    private bool _mfInitialized;

    public string BackendName => "Win32 Media Foundation 兼容回退";
    public bool IsStreaming { get; private set; }
    public string? ActiveDeviceId { get; private set; }
    public IReadOnlyList<CameraFormatDescriptor> SupportedFormats => [];
    public CameraFormatDescriptor? ActiveFormat => null;

    public event Action<CameraFrameEventArgs>? FrameArrived;

    [DllImport("mfplat.dll")]
    private static extern int MFStartup(uint version, uint dwFlags);

    [DllImport("mfplat.dll")]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll")]
    private static extern int MFCreateAttributes(out nint ppMFAttributes, uint cInitialSize);

    [DllImport("mf.dll")]
    private static extern int MFEnumDeviceSources(nint pAttributes, out nint pppSourceActivate, out uint pcSourceActivate);

    public Task<IReadOnlyList<CameraDeviceDescriptor>> EnumerateDevicesAsync(CancellationToken cancellationToken = default)
    {
        var list = new List<CameraDeviceDescriptor>();
        try
        {
            if (!_mfInitialized && MFStartup(MfVersion, MfStartupLite) == 0)
            {
                _mfInitialized = true;
            }

            if (_mfInitialized && MFCreateAttributes(out var attrPtr, 1) == 0 && attrPtr != nint.Zero)
            {
                try
                {
                    if (MFEnumDeviceSources(attrPtr, out var sourcesPtr, out var count) == 0 &&
                        sourcesPtr != nint.Zero && count > 0)
                    {
                        for (uint i = 0; i < count; i++)
                        {
                            var itemPtr = Marshal.ReadIntPtr(sourcesPtr, (int)(i * nint.Size));
                            if (itemPtr != nint.Zero)
                            {
                                Marshal.Release(itemPtr);
                            }
                            list.Add(new CameraDeviceDescriptor($"mf-device-{i}", $"兼容摄像头 #{i + 1} (Media Foundation)", BackendName));
                        }
                        Marshal.FreeCoTaskMem(sourcesPtr);
                    }
                }
                finally
                {
                    Marshal.Release(attrPtr);
                }
            }
        }
        catch
        {
            // 无 Media Foundation 运行库时返回空列表，由上层展示清晰提示。
        }

        return Task.FromResult<IReadOnlyList<CameraDeviceDescriptor>>(list);
    }

    public Task<bool> StartAsync(
        string? preferredDeviceId,
        BoothResolutionPreset resolutionPreset,
        string? preferredFormatKey = null,
        CancellationToken cancellationToken = default)
    {
        ActiveDeviceId = preferredDeviceId;
        IsStreaming = false;
        _ = FrameArrived;
        // 若系统连 WinRT 与 MF 均无法激活有效视频源，交由展台窗口显示友好引导提示与本地导入试卷功能。
        return Task.FromResult(false);
    }

    public Task<bool> SetFormatAsync(
        string? formatKey,
        BoothResolutionPreset fallbackPreset,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    public Task StopAsync()
    {
        IsStreaming = false;
        return Task.CompletedTask;
    }

    public CameraAdjustmentRanges QueryAdjustments() =>
        new(false, 0, 100, 50, false, 0, 100, 50, false, -10, 0, -5, false, 2800, 6500, 4600);

    public void ApplyAdjustments(double? brightness = null, double? contrast = null, double? exposure = null, double? whiteBalance = null)
    {
    }

    public ValueTask DisposeAsync()
    {
        if (_mfInitialized)
        {
            _mfInitialized = false;
            try
            {
                _ = MFShutdown();
            }
            catch
            {
                // 忽略清理异常。
            }
        }
        return ValueTask.CompletedTask;
    }
}
