using InkGlide.Booth.Capture;
using InkGlide.Booth.Imaging;
using InkGlide.Core.Models;
using InkGlide.Ink.Engine;
using InkGlide.Ink.Export;
using InkGlide.Ink.Rendering;
using SkiaSharp;

namespace InkGlide.Booth.Session;

/// <summary>
/// 展台单张拍照页模型：独立持有原始帧、滤镜、四角透视锚点与专属批注墨迹会话。
/// </summary>
public sealed class BoothPhotoPage : IDisposable
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; init; } = string.Empty;
    public bool IsImported { get; init; }
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.Now;
    public SKBitmap RawBitmap { get; }
    public SKBitmap? ProcessedBitmap { get; set; }
    public byte[]? CachedThumbnailPng { get; set; }
    public BoothScanFilter Filter { get; set; }
    public int RotationDegrees { get; set; }
    public bool MirrorHorizontal { get; set; }
    public bool MirrorVertical { get; set; }

    /// <summary>
    /// 归一化四角透视锚点（顺序：左上、右上、右下、左下）。
    /// </summary>
    public (float X, float Y)[] PerspectiveCorners { get; } =
    [
        (0f, 0f),
        (1f, 0f),
        (1f, 1f),
        (0f, 1f)
    ];

    public InkDocumentSession InkSession { get; }

    public BoothPhotoPage(SKBitmap rawBitmap, InkGlideSettings settings)
    {
        RawBitmap = rawBitmap;
        Filter = settings.BoothDefaultScanFilter;
        RotationDegrees = settings.BoothDefaultRotation;
        MirrorHorizontal = settings.BoothMirrorHorizontal;
        MirrorVertical = settings.BoothMirrorVertical;
        InkSession = new InkDocumentSession(settings);
    }

    public void Dispose()
    {
        ProcessedBitmap?.Dispose();
        RawBitmap.Dispose();
    }
}

/// <summary>
/// 视频展台统一会话管理器：
/// 1. 虚拟分页模型：Page -1 为实时直播页，Page 0..N-1 为拍照页，每页独立保持墨迹与视口矩阵；
/// 2. 墨迹同步跟随：平移/缩放视频或照片时，叠加墨迹按同一仿射变换矩阵同步锁定位置；
/// 3. 懒加载双引擎摄像头：仅在调用 StartPreviewAsync 时按策略启用 WinRT 首选或 Media Foundation 回退。
/// </summary>
public sealed class BoothSessionManager : IAsyncDisposable
{
    private readonly BoothDocumentProcessor _processor = new();
    private readonly List<BoothPhotoPage> _photoPages = [];
    private readonly object _liveFrameLock = new();
    private readonly object _photoBitmapLock = new();

    private ICameraCaptureBackend? _activeBackend;
    private SKBitmap? _liveFrameBitmap;
    private SKBitmap? _frozenLiveBitmap;
    private InkGlideSettings _settings;
    private int _captureSequence;

    /// <summary>
    /// 当前虚拟页索引：-1 = 实时直播页，>= 0 = 拍照页索引。
    /// </summary>
    public int CurrentVirtualPageIndex { get; private set; } = -1;
    public bool IsLiveFrozen { get; private set; }
    public int LiveRotationDegrees { get; set; }
    public bool LiveMirrorHorizontal { get; set; }
    public bool LiveMirrorVertical { get; set; }
    public BoothScanFilter LiveFilter { get; set; }

    public InkDocumentSession LiveInkSession { get; }
    public IReadOnlyList<BoothPhotoPage> PhotoPages => _photoPages;
    public IReadOnlyList<CameraDeviceDescriptor> DiscoveredCameras { get; private set; } = [];
    public IReadOnlyList<CameraFormatDescriptor> SupportedFormats => _activeBackend?.SupportedFormats ?? [];
    public CameraFormatDescriptor? ActiveFormat => _activeBackend?.ActiveFormat;
    public string? ActiveCameraId => _activeBackend?.ActiveDeviceId;
    public bool IsStreaming => _activeBackend?.IsStreaming ?? false;
    public string CameraStatusMessage { get; private set; } = "尚未开启展台画面";

    public InkDocumentSession ActiveInkSession
    {
        get
        {
            var idx = CurrentVirtualPageIndex;
            if (idx < 0) return LiveInkSession;
            lock (_photoBitmapLock)
            {
                return idx < _photoPages.Count ? _photoPages[idx].InkSession : LiveInkSession;
            }
        }
    }

    public event Action? FrameUpdated;
    public event Action? PagesChanged;

    public BoothSessionManager(InkGlideSettings settings)
    {
        _settings = settings;
        LiveInkSession = new InkDocumentSession(settings);
        LiveRotationDegrees = settings.BoothDefaultRotation;
        LiveMirrorHorizontal = settings.BoothMirrorHorizontal;
        LiveMirrorVertical = settings.BoothMirrorVertical;
        LiveFilter = settings.BoothDefaultScanFilter;
    }

    public void UpdateSettings(InkGlideSettings settings) => _settings = settings;

    public async Task<bool> StartPreviewAsync(string? deviceId = null, CancellationToken cancellationToken = default)
    {
        await StopPreviewAsync().ConfigureAwait(false);

        var candidates = _settings.BoothCaptureBackend switch
        {
            BoothCaptureBackend.WinRtOnly => new ICameraCaptureBackend[] { new WinRtMediaCaptureBackend() },
            BoothCaptureBackend.Win32MfDirectShow => new ICameraCaptureBackend[] { new Win32MediaFoundationFallbackBackend() },
            _ => new ICameraCaptureBackend[] { new WinRtMediaCaptureBackend(), new Win32MediaFoundationFallbackBackend() }
        };

        var preferred = deviceId ?? _settings.BoothPreferredCameraId;
        foreach (var backend in candidates)
        {
            var devices = await backend.EnumerateDevicesAsync(cancellationToken).ConfigureAwait(false);
            if (devices.Count > 0)
            {
                DiscoveredCameras = devices;
            }

            backend.FrameArrived += OnBackendFrameArrived;
            var started = await backend.StartAsync(
                preferred,
                _settings.BoothResolutionPreset,
                _settings.BoothLastResolutionKey,
                cancellationToken).ConfigureAwait(false);
            if (started)
            {
                _activeBackend = backend;
                var activeName = devices.FirstOrDefault(d => d.DeviceId == backend.ActiveDeviceId)?.DisplayName ?? "展台摄像头";
                CameraStatusMessage = $"已连接：{activeName}（{backend.BackendName}）";
                FrameUpdated?.Invoke();
                return true;
            }

            backend.FrameArrived -= OnBackendFrameArrived;
            await backend.DisposeAsync().ConfigureAwait(false);
        }

        CameraStatusMessage = DiscoveredCameras.Count == 0
            ? "未检测到可用摄像头或高拍仪，请检查 USB 连接或点击「导入照片」直接讲评试卷。"
            : "摄像头正被其它软件占用，请关闭其它拍照软件后点击重试。";
        FrameUpdated?.Invoke();
        return false;
    }

    public async Task<bool> SwitchFormatAsync(string? formatKey, CancellationToken cancellationToken = default)
    {
        if (_activeBackend is null) return false;
        var ok = await _activeBackend.SetFormatAsync(formatKey, _settings.BoothResolutionPreset, cancellationToken).ConfigureAwait(false);
        FrameUpdated?.Invoke();
        return ok;
    }

    public async Task StopPreviewAsync()
    {
        if (_activeBackend is not null)
        {
            _activeBackend.FrameArrived -= OnBackendFrameArrived;
            await _activeBackend.DisposeAsync().ConfigureAwait(false);
            _activeBackend = null;
        }
    }

    public CameraAdjustmentRanges QueryCameraAdjustments() =>
        _activeBackend?.QueryAdjustments() ??
        new CameraAdjustmentRanges(false, 0, 100, 50, false, 0, 100, 50, false, -10, 0, -5, false, 2800, 6500, 4600);

    public void ApplyCameraAdjustments(double? brightness = null, double? contrast = null, double? exposure = null, double? whiteBalance = null) =>
        _activeBackend?.ApplyAdjustments(brightness, contrast, exposure, whiteBalance);

    public void ToggleFreezeLive()
    {
        lock (_liveFrameLock)
        {
            if (IsLiveFrozen)
            {
                IsLiveFrozen = false;
                _frozenLiveBitmap?.Dispose();
                _frozenLiveBitmap = null;
            }
            else if (_liveFrameBitmap is not null)
            {
                _frozenLiveBitmap = _liveFrameBitmap.Copy();
                IsLiveFrozen = true;
            }
        }
        FrameUpdated?.Invoke();
    }

    /// <summary>
    /// 拍摄当前直播画面生成新拍照页，并按配置自动跳转至新页或停留在直播页。
    /// </summary>
    public BoothPhotoPage? CapturePhoto()
    {
        SKBitmap? snapshot;
        lock (_liveFrameLock)
        {
            var src = IsLiveFrozen ? _frozenLiveBitmap : _liveFrameBitmap;
            snapshot = src?.Copy();
        }

        if (snapshot is null)
        {
            return null;
        }

        return AddPhotoFromBitmap(snapshot, displayName: null, isImported: false);
    }

    public BoothPhotoPage? ImportPhotoFromFile(string imagePath)
    {
        if (!File.Exists(imagePath)) return null;
        var bmp = DecodeBoundedBitmap(imagePath, maxEdgePx: 2560);
        if (bmp is null) return null;
        var baseName = Path.GetFileNameWithoutExtension(imagePath);
        return AddPhotoFromBitmap(bmp, displayName: baseName, isImported: true);
    }

    // 批量导入在后台解码并限制最长边至 2560px，避免多张高像素照片阻塞 UI 线程或瞬时耗尽内存。
    public async Task<int> ImportPhotosBatchAsync(
        IReadOnlyList<string> imagePaths,
        IProgress<(int Done, int Total)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (imagePaths.Count == 0) return 0;

        var total = imagePaths.Count;
        var settingsSnapshot = _settings;
        var filterSnapshot = LiveFilter;
        var rotationSnapshot = LiveRotationDegrees;
        var mirrorHSnapshot = LiveMirrorHorizontal;
        var mirrorVSnapshot = LiveMirrorVertical;
        HashSet<string> existingNames;
        lock (_photoBitmapLock)
        {
            existingNames = new HashSet<string>(
                _photoPages.Select(p => p.DisplayName).Where(n => !string.IsNullOrWhiteSpace(n)),
                StringComparer.OrdinalIgnoreCase);
        }

        var builtPages = await Task.Run(() =>
        {
            var results = new List<BoothPhotoPage>(total);
            using var workerProcessor = new BoothDocumentProcessor();
            for (var i = 0; i < total; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = imagePaths[i];
                if (File.Exists(path))
                {
                    var raw = DecodeBoundedBitmap(path, maxEdgePx: 2560);
                    if (raw is not null)
                    {
                        var baseName = Path.GetFileNameWithoutExtension(path);
                        var uniqueName = ResolveUniqueDisplayName(baseName, existingNames);
                        var page = new BoothPhotoPage(raw, settingsSnapshot)
                        {
                            DisplayName = uniqueName,
                            IsImported = true,
                            Filter = filterSnapshot,
                            RotationDegrees = rotationSnapshot,
                            MirrorHorizontal = mirrorHSnapshot,
                            MirrorVertical = mirrorVSnapshot
                        };

                        if (page.Filter != BoothScanFilter.Original ||
                            page.RotationDegrees != 0 ||
                            page.MirrorHorizontal ||
                            page.MirrorVertical)
                        {
                            page.ProcessedBitmap = workerProcessor.ProcessDocument(
                                page.RawBitmap,
                                page.Filter,
                                page.RotationDegrees,
                                page.MirrorHorizontal,
                                page.MirrorVertical,
                                page.PerspectiveCorners);
                        }

                        page.CachedThumbnailPng = BuildThumbnailBytes(page.ProcessedBitmap ?? page.RawBitmap, maxWidth: 220);
                        results.Add(page);
                    }
                }
                progress?.Report((i + 1, total));
            }
            return results;
        }, cancellationToken).ConfigureAwait(false);

        if (builtPages.Count == 0) return 0;

        int firstNewIndex;
        lock (_photoBitmapLock)
        {
            firstNewIndex = _photoPages.Count;
            _photoPages.AddRange(builtPages);
        }
        if (_settings.BoothJumpToPhotoAfterCapture)
        {
            CurrentVirtualPageIndex = firstNewIndex;
        }

        PagesChanged?.Invoke();
        FrameUpdated?.Invoke();
        return builtPages.Count;
    }

    private static SKBitmap? DecodeBoundedBitmap(string imagePath, int maxEdgePx)
    {
        try
        {
            using var stream = File.OpenRead(imagePath);
            using var codec = SKCodec.Create(stream);
            if (codec is null)
            {
                return SKBitmap.Decode(imagePath);
            }

            var info = codec.Info;
            if (info.Width <= 0 || info.Height <= 0) return null;

            var maxDim = Math.Max(info.Width, info.Height);
            if (maxDim <= maxEdgePx)
            {
                var fullInfo = new SKImageInfo(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                var fullBmp = new SKBitmap(fullInfo);
                var status = codec.GetPixels(fullInfo, fullBmp.GetPixels());
                if (status is SKCodecResult.Success or SKCodecResult.IncompleteInput)
                {
                    return fullBmp;
                }
                fullBmp.Dispose();
                return null;
            }

            // 先向解码器请求接近目标倍率的缩略解码，再精确缩放到 maxEdgePx，降低峰值内存占用。
            var scale = (float)maxEdgePx / maxDim;
            var scaledDims = codec.GetScaledDimensions(scale);
            var decodeInfo = new SKImageInfo(
                Math.Max(1, scaledDims.Width),
                Math.Max(1, scaledDims.Height),
                SKColorType.Bgra8888,
                SKAlphaType.Premul);
            using var decoded = new SKBitmap(decodeInfo);
            var res = codec.GetPixels(decodeInfo, decoded.GetPixels());
            if (res is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                return null;
            }

            var decodedMax = Math.Max(decoded.Width, decoded.Height);
            if (decodedMax <= maxEdgePx)
            {
                return decoded.Copy();
            }

            var finalScale = (float)maxEdgePx / decodedMax;
            var targetW = Math.Max(1, (int)Math.Round(decoded.Width * finalScale));
            var targetH = Math.Max(1, (int)Math.Round(decoded.Height * finalScale));
            return decoded.Resize(new SKImageInfo(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Premul), SKSamplingOptions.Default);
        }
        catch
        {
            return null;
        }
    }

    private static string ResolveUniqueDisplayName(string? rawName, HashSet<string> usedNames)
    {
        var clean = string.IsNullOrWhiteSpace(rawName) ? "导入图片" : rawName.Trim();
        if (usedNames.Add(clean))
        {
            return clean;
        }

        var suffix = 2;
        while (true)
        {
            var candidate = $"{clean} ({suffix})";
            if (usedNames.Add(candidate))
            {
                return candidate;
            }
            suffix++;
        }
    }

    private BoothPhotoPage AddPhotoFromBitmap(SKBitmap rawBitmap, string? displayName, bool isImported)
    {
        HashSet<string> usedNames;
        lock (_photoBitmapLock)
        {
            usedNames = new HashSet<string>(
                _photoPages.Select(p => p.DisplayName).Where(n => !string.IsNullOrWhiteSpace(n)),
                StringComparer.OrdinalIgnoreCase);
        }
        var resolvedName = isImported
            ? ResolveUniqueDisplayName(displayName, usedNames)
            : $"拍摄 {++_captureSequence}";

        var page = new BoothPhotoPage(rawBitmap, _settings)
        {
            DisplayName = resolvedName,
            IsImported = isImported,
            Filter = LiveFilter,
            RotationDegrees = LiveRotationDegrees,
            MirrorHorizontal = LiveMirrorHorizontal,
            MirrorVertical = LiveMirrorVertical
        };
        RebuildPhotoPageProcessedBitmap(page);

        int newIndex;
        lock (_photoBitmapLock)
        {
            _photoPages.Add(page);
            newIndex = _photoPages.Count - 1;
        }

        if (_settings.BoothJumpToPhotoAfterCapture)
        {
            CurrentVirtualPageIndex = newIndex;
        }

        PagesChanged?.Invoke();
        FrameUpdated?.Invoke();
        return page;
    }

    public void SelectVirtualPage(int virtualIndex)
    {
        int maxIdx;
        lock (_photoBitmapLock)
        {
            maxIdx = _photoPages.Count - 1;
        }
        CurrentVirtualPageIndex = Math.Clamp(virtualIndex, -1, maxIdx);
        PagesChanged?.Invoke();
        FrameUpdated?.Invoke();
    }

    public bool DeletePhotoPage(int photoIndex)
    {
        int remainingCount;
        lock (_photoBitmapLock)
        {
            if (photoIndex < 0 || photoIndex >= _photoPages.Count) return false;
            var page = _photoPages[photoIndex];
            _photoPages.RemoveAt(photoIndex);
            page.Dispose();
            remainingCount = _photoPages.Count;
        }

        if (CurrentVirtualPageIndex >= remainingCount)
        {
            CurrentVirtualPageIndex = remainingCount - 1;
        }

        PagesChanged?.Invoke();
        FrameUpdated?.Invoke();
        return true;
    }

    public int ClearAllPhotoPages()
    {
        int removed;
        lock (_photoBitmapLock)
        {
            removed = _photoPages.Count;
            if (removed == 0) return 0;
            foreach (var page in _photoPages)
            {
                page.Dispose();
            }
            _photoPages.Clear();
        }

        CurrentVirtualPageIndex = -1;
        PagesChanged?.Invoke();
        FrameUpdated?.Invoke();
        return removed;
    }

    public byte[]? CreatePhotoThumbnailPng(int photoIndex, int maxWidth = 220)
    {
        lock (_photoBitmapLock)
        {
            if (photoIndex < 0 || photoIndex >= _photoPages.Count) return null;
            var page = _photoPages[photoIndex];
            if (page.CachedThumbnailPng is { Length: > 0 } cached)
            {
                return cached;
            }

            var src = page.ProcessedBitmap ?? page.RawBitmap;
            if (src.Handle == nint.Zero) return null;
            var bytes = BuildThumbnailBytes(src, maxWidth);
            page.CachedThumbnailPng = bytes;
            return bytes;
        }
    }

    private static byte[]? BuildThumbnailBytes(SKBitmap src, int maxWidth)
    {
        if (src.Width <= 0 || src.Height <= 0) return null;

        var scale = Math.Min(1f, (float)maxWidth / src.Width);
        var tw = Math.Max(1, (int)Math.Round(src.Width * scale));
        var th = Math.Max(1, (int)Math.Round(src.Height * scale));
        using var resized = src.Resize(new SKImageInfo(tw, th, SKColorType.Bgra8888, SKAlphaType.Premul), SKSamplingOptions.Default);
        if (resized is null) return null;

        using var img = SKImage.FromBitmap(resized);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 82);
        return data?.ToArray();
    }

    private BoothPhotoPage? TryGetCurrentPhotoPage()
    {
        var idx = CurrentVirtualPageIndex;
        if (idx < 0) return null;
        lock (_photoBitmapLock)
        {
            return idx < _photoPages.Count ? _photoPages[idx] : null;
        }
    }

    public void RotateCurrent90()
    {
        if (TryGetCurrentPhotoPage() is { } page)
        {
            page.RotationDegrees = (page.RotationDegrees + 90) % 360;
            RebuildPhotoPageProcessedBitmap(page);
        }
        else
        {
            LiveRotationDegrees = (LiveRotationDegrees + 90) % 360;
        }
        FrameUpdated?.Invoke();
    }

    public void ToggleMirrorHorizontal()
    {
        if (TryGetCurrentPhotoPage() is { } page)
        {
            page.MirrorHorizontal = !page.MirrorHorizontal;
            RebuildPhotoPageProcessedBitmap(page);
        }
        else
        {
            LiveMirrorHorizontal = !LiveMirrorHorizontal;
        }
        FrameUpdated?.Invoke();
    }

    public void ToggleMirrorVertical()
    {
        if (TryGetCurrentPhotoPage() is { } page)
        {
            page.MirrorVertical = !page.MirrorVertical;
            RebuildPhotoPageProcessedBitmap(page);
        }
        else
        {
            LiveMirrorVertical = !LiveMirrorVertical;
        }
        FrameUpdated?.Invoke();
    }

    public void SetScanFilter(BoothScanFilter filter)
    {
        if (TryGetCurrentPhotoPage() is { } page)
        {
            page.Filter = filter;
            RebuildPhotoPageProcessedBitmap(page);
        }
        else
        {
            LiveFilter = filter;
        }
        FrameUpdated?.Invoke();
    }

    public void UpdatePhotoCorner(int cornerIndex, float normX, float normY)
    {
        if (cornerIndex is < 0 or > 3 || TryGetCurrentPhotoPage() is not { } page)
        {
            return;
        }

        page.PerspectiveCorners[cornerIndex] = (Math.Clamp(normX, 0f, 1f), Math.Clamp(normY, 0f, 1f));
        RebuildPhotoPageProcessedBitmap(page);
        FrameUpdated?.Invoke();
    }

    public void ResetPhotoCorners()
    {
        if (TryGetCurrentPhotoPage() is not { } page) return;
        page.PerspectiveCorners[0] = (0f, 0f);
        page.PerspectiveCorners[1] = (1f, 0f);
        page.PerspectiveCorners[2] = (1f, 1f);
        page.PerspectiveCorners[3] = (0f, 1f);
        RebuildPhotoPageProcessedBitmap(page);
        FrameUpdated?.Invoke();
    }

    /// <summary>
    /// 获取当前页待渲染的画面位图（实时页自动应用旋转/镜像与 SkSL 扫描滤镜，拍照页直接复用预处理结果）。
    /// 调用方使用完毕后若 owned 为 true 需释放。
    /// </summary>
    public (SKBitmap? Bitmap, bool Owned) AcquireCurrentDisplayBitmap()
    {
        var idx = CurrentVirtualPageIndex;
        if (idx >= 0)
        {
            lock (_photoBitmapLock)
            {
                if (idx >= 0 && idx < _photoPages.Count)
                {
                    var page = _photoPages[idx];
                    var src = page.ProcessedBitmap ?? page.RawBitmap;
                    if (src.Handle != nint.Zero)
                    {
                        return (src.Copy(), true);
                    }
                }
            }
            return (null, false);
        }

        SKBitmap? liveCopy;
        lock (_liveFrameLock)
        {
            var src = IsLiveFrozen ? _frozenLiveBitmap : _liveFrameBitmap;
            liveCopy = src?.Copy();
        }

        if (liveCopy is null)
        {
            return (null, false);
        }

        if (LiveRotationDegrees == 0 && !LiveMirrorHorizontal && !LiveMirrorVertical && LiveFilter == BoothScanFilter.Original)
        {
            return (liveCopy, true);
        }

        try
        {
            var processed = _processor.ProcessDocument(
                liveCopy,
                LiveFilter,
                LiveRotationDegrees,
                LiveMirrorHorizontal,
                LiveMirrorVertical);
            return (processed, true);
        }
        finally
        {
            liveCopy.Dispose();
        }
    }

    /// <summary>
    /// 将当前展台画面（含透视矫正与扫描滤镜）+ 批注墨迹合成导出为 PNG 字节数组。
    /// </summary>
    public byte[] ExportCompositePngBytes(int width = 1920, int height = 1080)
    {
        if (width <= 0 || height <= 0)
        {
            return [];
        }

        var (bmp, owned) = AcquireCurrentDisplayBitmap();
        try
        {
            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
            if (surface is null)
            {
                return [];
            }

            var canvas = surface.Canvas;
            canvas.Clear(new SKColor(0x12, 0x14, 0x18));

            var ink = ActiveInkSession;
            var page = ink.CurrentPage;

            // 先在页面视口矩阵下绘制画面，确保墨迹与画面按同一仿射矩阵精确对齐
            if (bmp is not null)
            {
                canvas.Save();
                canvas.Translate(page.ViewportX, page.ViewportY);
                canvas.Scale(page.ViewportScale);
                var fitRect = ComputeAspectFitRect(bmp.Width, bmp.Height, width, height);
                canvas.DrawBitmap(bmp, fitRect);
                canvas.Restore();
            }

            using var renderer = new InkSkiaRenderer();
            renderer.RenderPage(canvas, width, height, ink, _settings, drawOpaqueBackground: false, clearCanvas: false);

            using var image = surface.Snapshot();
            using var data = image.Encode(SKEncodedImageFormat.Png, 95);
            return data?.ToArray() ?? [];
        }
        finally
        {
            if (owned) bmp?.Dispose();
        }
    }

    public static SKRect ComputeAspectFitRect(int srcW, int srcH, float destW, float destH)
    {
        if (srcW <= 0 || srcH <= 0 || destW <= 0 || destH <= 0)
        {
            return new SKRect(0, 0, destW, destH);
        }

        var scale = MathF.Min(destW / srcW, destH / srcH);
        var w = srcW * scale;
        var h = srcH * scale;
        var left = (destW - w) * 0.5f;
        var top = (destH - h) * 0.5f;
        return new SKRect(left, top, left + w, top + h);
    }

    public static void PruneExpiredBoothPhotos(string boothCacheDir, int retentionDays)
    {
        if (retentionDays <= 0 || !Directory.Exists(boothCacheDir)) return;
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
        foreach (var file in Directory.EnumerateFiles(boothCacheDir, "*.png", SearchOption.AllDirectories))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
            }
            catch
            {
                // 跳过占用文件。
            }
        }
    }

    private void RebuildPhotoPageProcessedBitmap(BoothPhotoPage page)
    {
        var next = _processor.ProcessDocument(
            page.RawBitmap,
            page.Filter,
            page.RotationDegrees,
            page.MirrorHorizontal,
            page.MirrorVertical,
            page.PerspectiveCorners);
        lock (_photoBitmapLock)
        {
            page.ProcessedBitmap?.Dispose();
            page.ProcessedBitmap = next;
            page.CachedThumbnailPng = null;
        }
    }

    private void OnBackendFrameArrived(CameraFrameEventArgs args)
    {
        var bmp = InkExportService.CreateBitmapFromBgra(args.Width, args.Height, args.BgraBuffer);
        lock (_liveFrameLock)
        {
            _liveFrameBitmap?.Dispose();
            _liveFrameBitmap = bmp;
        }

        if (!IsLiveFrozen && CurrentVirtualPageIndex == -1)
        {
            FrameUpdated?.Invoke();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopPreviewAsync().ConfigureAwait(false);
        lock (_liveFrameLock)
        {
            _liveFrameBitmap?.Dispose();
            _liveFrameBitmap = null;
            _frozenLiveBitmap?.Dispose();
            _frozenLiveBitmap = null;
        }
        lock (_photoBitmapLock)
        {
            foreach (var page in _photoPages) page.Dispose();
            _photoPages.Clear();
        }
        _processor.Dispose();
    }
}
