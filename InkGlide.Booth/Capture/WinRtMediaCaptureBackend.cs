using System.Runtime.InteropServices;
using InkGlide.Core.Models;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace InkGlide.Booth.Capture;

/// <summary>
/// Windows 10/11 原生 WinRT MediaCapture + MediaFrameReader 首选摄像头后端：
/// 零额外第三方体积，硬件低延迟采集 BGRA8 帧并复用像素缓冲区降低 GC，原生支持亮度/对比度/曝光/白平衡调节。
/// </summary>
public sealed class WinRtMediaCaptureBackend : ICameraCaptureBackend
{
    private readonly object _bufferLock = new();
    private MediaCapture? _capture;
    private MediaFrameSource? _colorSource;
    private MediaFrameReader? _frameReader;
    private byte[] _reusableBgra = [];
    private int _isProcessingFrame;
    private IReadOnlyList<CameraFormatDescriptor> _supportedFormats = [];
    private Dictionary<string, MediaFrameFormat> _formatLookup = new(StringComparer.OrdinalIgnoreCase);

    public string BackendName => "WinRT MediaCapture";
    public bool IsStreaming { get; private set; }
    public string? ActiveDeviceId { get; private set; }
    public IReadOnlyList<CameraFormatDescriptor> SupportedFormats => _supportedFormats;
    public CameraFormatDescriptor? ActiveFormat { get; private set; }

    public event Action<CameraFrameEventArgs>? FrameArrived;

    public async Task<IReadOnlyList<CameraDeviceDescriptor>> EnumerateDevicesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
            return devices
                .Where(d => d.IsEnabled)
                .Select(d => new CameraDeviceDescriptor(d.Id, d.Name, BackendName))
                .ToArray();
        }
        catch
        {
            return [];
        }
    }

    public async Task<bool> StartAsync(
        string? preferredDeviceId,
        BoothResolutionPreset resolutionPreset,
        string? preferredFormatKey = null,
        CancellationToken cancellationToken = default)
    {
        await StopAsync().ConfigureAwait(false);

        try
        {
            var devices = await EnumerateDevicesAsync(cancellationToken).ConfigureAwait(false);
            if (devices.Count == 0)
            {
                return false;
            }

            var target = !string.IsNullOrWhiteSpace(preferredDeviceId)
                ? devices.FirstOrDefault(d => string.Equals(d.DeviceId, preferredDeviceId, StringComparison.OrdinalIgnoreCase)) ?? devices[0]
                : devices[0];

            var settings = new MediaCaptureInitializationSettings
            {
                VideoDeviceId = target.DeviceId,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                SharingMode = MediaCaptureSharingMode.ExclusiveControl,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu
            };

            var capture = new MediaCapture();
            try
            {
                await capture.InitializeAsync(settings);
            }
            catch
            {
                // 独占模式若被其它软件轻度共享占用，回退共享只读模式尝试预览
                settings.SharingMode = MediaCaptureSharingMode.SharedReadOnly;
                await capture.InitializeAsync(settings);
            }

            var colorSource = capture.FrameSources.Values
                .FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color)
                ?? capture.FrameSources.Values.FirstOrDefault();

            if (colorSource is null)
            {
                capture.Dispose();
                return false;
            }

            RebuildSupportedFormats(colorSource);
            await TrySelectFormatAsync(colorSource, resolutionPreset, preferredFormatKey).ConfigureAwait(false);

            var reader = await capture.CreateFrameReaderAsync(colorSource, MediaEncodingSubtypes.Bgra8);
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            reader.FrameArrived += OnFrameArrived;

            var status = await reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success)
            {
                reader.FrameArrived -= OnFrameArrived;
                reader.Dispose();
                capture.Dispose();
                return false;
            }

            _capture = capture;
            _colorSource = colorSource;
            _frameReader = reader;
            ActiveDeviceId = target.DeviceId;
            ActiveFormat = DescribeFormat(colorSource.CurrentFormat);
            IsStreaming = true;
            return true;
        }
        catch
        {
            await StopAsync().ConfigureAwait(false);
            return false;
        }
    }

    public async Task<bool> SetFormatAsync(
        string? formatKey,
        BoothResolutionPreset fallbackPreset,
        CancellationToken cancellationToken = default)
    {
        if (_capture is null || _colorSource is null)
        {
            return false;
        }

        // 先停止旧 FrameReader 再切换分辨率，避免部分 UVC 高拍仪拒绝在流运行中热切格式
        if (_frameReader is not null)
        {
            try
            {
                _frameReader.FrameArrived -= OnFrameArrived;
                await _frameReader.StopAsync();
            }
            catch
            {
                // 忽略停止阶段驱动异常。
            }
            _frameReader.Dispose();
            _frameReader = null;
        }

        var ok = await TrySelectFormatAsync(_colorSource, fallbackPreset, formatKey).ConfigureAwait(false);
        try
        {
            var reader = await _capture.CreateFrameReaderAsync(_colorSource, MediaEncodingSubtypes.Bgra8);
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            reader.FrameArrived += OnFrameArrived;
            var status = await reader.StartAsync();
            if (status == MediaFrameReaderStartStatus.Success)
            {
                _frameReader = reader;
                ActiveFormat = DescribeFormat(_colorSource.CurrentFormat);
                IsStreaming = true;
                return ok;
            }

            reader.FrameArrived -= OnFrameArrived;
            reader.Dispose();
        }
        catch
        {
            // 若单次重建阅读器失败，由下方的完整重启兜底。
        }

        return await StartAsync(ActiveDeviceId, fallbackPreset, formatKey, cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync()
    {
        IsStreaming = false;
        ActiveFormat = null;
        _colorSource = null;
        _supportedFormats = [];
        _formatLookup = new Dictionary<string, MediaFrameFormat>(StringComparer.OrdinalIgnoreCase);

        if (_frameReader is not null)
        {
            try
            {
                _frameReader.FrameArrived -= OnFrameArrived;
                await _frameReader.StopAsync();
            }
            catch
            {
                // 忽略设备已拔出时的停止异常。
            }
            _frameReader.Dispose();
            _frameReader = null;
        }

        if (_capture is not null)
        {
            _capture.Dispose();
            _capture = null;
        }
    }

    public CameraAdjustmentRanges QueryAdjustments()
    {
        var ctrl = _capture?.VideoDeviceController;
        if (ctrl is null)
        {
            return new CameraAdjustmentRanges(false, 0, 100, 50, false, 0, 100, 50, false, -10, 0, -5, false, 2800, 6500, 4600);
        }

        var b = ctrl.Brightness;
        var c = ctrl.Contrast;
        var e = ctrl.Exposure;
        var wb = ctrl.WhiteBalance;

        double bVal = 50, cVal = 50, eVal = -5, wbVal = 4600;
        var bSupported = b.Capabilities.Supported && b.TryGetValue(out bVal);
        var cSupported = c.Capabilities.Supported && c.TryGetValue(out cVal);
        var eSupported = e.Capabilities.Supported && e.TryGetValue(out eVal);
        var wbSupported = wb.Capabilities.Supported && wb.TryGetValue(out wbVal);

        return new CameraAdjustmentRanges(
            bSupported, b.Capabilities.Min, b.Capabilities.Max, bVal,
            cSupported, c.Capabilities.Min, c.Capabilities.Max, cVal,
            eSupported, e.Capabilities.Min, e.Capabilities.Max, eVal,
            wbSupported, wb.Capabilities.Min, wb.Capabilities.Max, wbVal);
    }

    public void ApplyAdjustments(double? brightness = null, double? contrast = null, double? exposure = null, double? whiteBalance = null)
    {
        var ctrl = _capture?.VideoDeviceController;
        if (ctrl is null) return;

        if (brightness.HasValue && ctrl.Brightness.Capabilities.Supported)
        {
            ctrl.Brightness.TrySetValue(Math.Clamp(brightness.Value, ctrl.Brightness.Capabilities.Min, ctrl.Brightness.Capabilities.Max));
        }
        if (contrast.HasValue && ctrl.Contrast.Capabilities.Supported)
        {
            ctrl.Contrast.TrySetValue(Math.Clamp(contrast.Value, ctrl.Contrast.Capabilities.Min, ctrl.Contrast.Capabilities.Max));
        }
        if (exposure.HasValue && ctrl.Exposure.Capabilities.Supported)
        {
            ctrl.Exposure.TrySetAuto(false);
            ctrl.Exposure.TrySetValue(Math.Clamp(exposure.Value, ctrl.Exposure.Capabilities.Min, ctrl.Exposure.Capabilities.Max));
        }
        if (whiteBalance.HasValue && ctrl.WhiteBalance.Capabilities.Supported)
        {
            ctrl.WhiteBalance.TrySetAuto(false);
            ctrl.WhiteBalance.TrySetValue(Math.Clamp(whiteBalance.Value, ctrl.WhiteBalance.Capabilities.Min, ctrl.WhiteBalance.Capabilities.Max));
        }
    }

    private void RebuildSupportedFormats(MediaFrameSource source)
    {
        var formats = source.SupportedFormats;
        if (formats is null || formats.Count == 0)
        {
            _supportedFormats = [];
            _formatLookup = new Dictionary<string, MediaFrameFormat>(StringComparer.OrdinalIgnoreCase);
            return;
        }

        // 同分辨率同帧率下优先选择硬件解码最顺畅的像素子类型，避免下拉框出现重复项
        var bestByKey = new Dictionary<string, (CameraFormatDescriptor Desc, MediaFrameFormat Raw, int Priority)>(StringComparer.OrdinalIgnoreCase);
        foreach (var fmt in formats)
        {
            var desc = DescribeFormat(fmt);
            if (desc is null) continue;
            var priority = ScoreSubtype(desc.Subtype);
            if (!bestByKey.TryGetValue(desc.Key, out var existing) || priority > existing.Priority)
            {
                bestByKey[desc.Key] = (desc, fmt, priority);
            }
        }

        var ordered = bestByKey.Values
            .OrderByDescending(x => (long)x.Desc.Width * x.Desc.Height)
            .ThenByDescending(x => x.Desc.FrameRate)
            .ToArray();

        _supportedFormats = ordered.Select(x => x.Desc).ToArray();
        _formatLookup = ordered.ToDictionary(x => x.Desc.Key, x => x.Raw, StringComparer.OrdinalIgnoreCase);
    }

    private static CameraFormatDescriptor? DescribeFormat(MediaFrameFormat? fmt)
    {
        if (fmt is null || fmt.VideoFormat.Width == 0 || fmt.VideoFormat.Height == 0)
        {
            return null;
        }

        var w = (int)fmt.VideoFormat.Width;
        var h = (int)fmt.VideoFormat.Height;
        var fpsDouble = fmt.FrameRate.Denominator > 0
            ? (double)fmt.FrameRate.Numerator / fmt.FrameRate.Denominator
            : 30.0;
        var fps = Math.Max(1, (int)Math.Round(fpsDouble));
        var subtype = string.IsNullOrWhiteSpace(fmt.Subtype) ? "RAW" : fmt.Subtype.ToUpperInvariant();
        return new CameraFormatDescriptor(w, h, fps, subtype, $"{w}x{h}@{fps}");
    }

    private static int ScoreSubtype(string subtype) => subtype.ToUpperInvariant() switch
    {
        "NV12" => 5,
        "MJPG" => 4,
        "YUY2" => 3,
        "BGRA8" or "ARGB32" or "RGB32" => 2,
        _ => 1
    };

    private async Task<bool> TrySelectFormatAsync(
        MediaFrameSource source,
        BoothResolutionPreset preset,
        string? preferredFormatKey)
    {
        MediaFrameFormat? target = null;

        if (!string.IsNullOrWhiteSpace(preferredFormatKey) &&
            _formatLookup.TryGetValue(preferredFormatKey.Trim(), out var exact))
        {
            target = exact;
        }
        else if (!string.IsNullOrWhiteSpace(preferredFormatKey))
        {
            // 若精确帧率未命中，退回匹配同一分辨率下的最高帧率
            var parts = preferredFormatKey.Split('@', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 1)
            {
                var resPrefix = parts[0] + "@";
                var sameResKey = _supportedFormats
                    .FirstOrDefault(f => f.Key.StartsWith(resPrefix, StringComparison.OrdinalIgnoreCase))?.Key;
                if (sameResKey is not null && _formatLookup.TryGetValue(sameResKey, out var fallbackSameRes))
                {
                    target = fallbackSameRes;
                }
            }
        }

        if (target is null)
        {
            var formats = source.SupportedFormats;
            if (formats is null || formats.Count == 0) return false;

            var (targetW, targetH, targetFps) = preset switch
            {
                BoothResolutionPreset.Uhd4k30 => (3840u, 2160u, 30.0),
                BoothResolutionPreset.Hd720p60 => (1280u, 720u, 60.0),
                BoothResolutionPreset.Fhd1080p30 => (1920u, 1080u, 30.0),
                _ => (3840u, 2160u, 30.0)
            };

            target = formats
                .Where(f => f.VideoFormat.Width > 0 && f.VideoFormat.Height > 0)
                .OrderBy(f =>
                {
                    var fps = f.FrameRate.Denominator > 0 ? (double)f.FrameRate.Numerator / f.FrameRate.Denominator : 30.0;
                    if (preset == BoothResolutionPreset.AutoMax)
                    {
                        return -((double)f.VideoFormat.Width * f.VideoFormat.Height + fps * 1000.0);
                    }

                    var resDiff = Math.Abs((double)f.VideoFormat.Width - targetW) + Math.Abs((double)f.VideoFormat.Height - targetH);
                    var fpsDiff = Math.Abs(fps - targetFps) * 20.0;
                    return resDiff + fpsDiff;
                })
                .FirstOrDefault();
        }

        if (target is null) return false;

        try
        {
            await source.SetFormatAsync(target);
            ActiveFormat = DescribeFormat(source.CurrentFormat ?? target);
            return true;
        }
        catch
        {
            // 部分国产高拍仪不支持动态切分辨率，保留默认格式即可。
            ActiveFormat = DescribeFormat(source.CurrentFormat);
            return false;
        }
    }

    private void OnFrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        if (Interlocked.Exchange(ref _isProcessingFrame, 1) == 1)
        {
            return;
        }

        try
        {
            using var frame = sender.TryAcquireLatestFrame();
            var softwareBmp = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (softwareBmp is null)
            {
                return;
            }

            SoftwareBitmap? converted = null;
            try
            {
                var readable = softwareBmp;
                if (softwareBmp.BitmapPixelFormat != BitmapPixelFormat.Bgra8 ||
                    softwareBmp.BitmapAlphaMode != BitmapAlphaMode.Premultiplied)
                {
                    converted = SoftwareBitmap.Convert(softwareBmp, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                    readable = converted;
                }

                var width = readable.PixelWidth;
                var height = readable.PixelHeight;
                var requiredBytes = width * height * 4;
                if (requiredBytes <= 0) return;

                byte[] snapshotCopy;
                lock (_bufferLock)
                {
                    if (_reusableBgra.Length != requiredBytes)
                    {
                        _reusableBgra = new byte[requiredBytes];
                    }

                    CopySoftwareBitmapToArray(readable, _reusableBgra);
                    snapshotCopy = new byte[requiredBytes];
                    Buffer.BlockCopy(_reusableBgra, 0, snapshotCopy, 0, requiredBytes);
                }

                FrameArrived?.Invoke(new CameraFrameEventArgs(width, height, snapshotCopy, DateTime.UtcNow.Ticks));
            }
            finally
            {
                converted?.Dispose();
                softwareBmp.Dispose();
            }
        }
        catch
        {
            // 丢弃偶发损坏帧，保障预览流不中断。
        }
        finally
        {
            Interlocked.Exchange(ref _isProcessingFrame, 0);
        }
    }

    private static void CopySoftwareBitmapToArray(SoftwareBitmap bitmap, byte[] destination)
    {
        using var buffer = bitmap.LockBuffer(BitmapBufferAccessMode.Read);
        using var reference = buffer.CreateReference();
        var memAccess = reference as IMemoryBufferByteAccess;
        if (memAccess is null) return;

        memAccess.GetBuffer(out var dataPtr, out var capacity);
        var plane = buffer.GetPlaneDescription(0);
        var rowBytes = bitmap.PixelWidth * 4;
        var height = bitmap.PixelHeight;

        if (plane.Stride == rowBytes && capacity >= destination.Length)
        {
            Marshal.Copy(dataPtr + plane.StartIndex, destination, 0, destination.Length);
        }
        else
        {
            for (var y = 0; y < height; y++)
            {
                var srcOffset = plane.StartIndex + y * plane.Stride;
                if (srcOffset + rowBytes > capacity) break;
                Marshal.Copy(dataPtr + srcOffset, destination, y * rowBytes, rowBytes);
            }
        }
    }

    [ComImport]
    [Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMemoryBufferByteAccess
    {
        void GetBuffer(out nint buffer, out uint capacity);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }
}
