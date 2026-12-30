using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Windowing;
using SkiaSharp;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 交互式圆形头像裁切对话框：
/// 支持拖拽构图、滚轮/滑块缩放（1.0×–4.0×）与点名舞台/名册列表双场景实时预览，
/// 通过 SkiaSharp 线性抗锯齿输出 256×256 PNG。
/// </summary>
public sealed partial class AvatarCropDialog : FAAppWindow
{
    private const double ViewportSize = 332.0;
    private const double CropDiameter = 248.0;
    private const double CropMargin = (ViewportSize - CropDiameter) / 2.0; // 42.0
    private const double LargePreviewSize = 76.0;
    private const double SmallPreviewSize = 30.0;
    private const int OutputSizePx = 256;

    private readonly string _sourcePath;
    private readonly string _cacheDirectory;
    private Bitmap? _previewBitmap;
    private int _sourceWidth;
    private int _sourceHeight;
    private double _baseScale = 1.0;
    private double _zoom = 1.0;
    private double _panX;
    private double _panY;
    private bool _isDragging;
    private Point _dragStartPoint;
    private double _dragStartPanX;
    private double _dragStartPanY;
    private bool _updatingSlider;

    public AvatarCropDialog() : this(string.Empty, string.Empty, null)
    {
    }

    public AvatarCropDialog(string sourceImagePath, string cacheDirectory, string? memberDisplayName)
    {
        _sourcePath = sourceImagePath;
        _cacheDirectory = cacheDirectory;

        InitializeComponent();
        TitleBar.ExtendsContentIntoTitleBar = true;
        TitleBar.Height = 46;

        if (!string.IsNullOrWhiteSpace(memberDisplayName))
        {
            var cleanName = memberDisplayName.Trim();
            HeaderTitleText.Text = $"调整「{cleanName}」的头像";
            PreviewNameText.Text = cleanName;
            PreviewRowNameText.Text = cleanName;
        }

        ZoomOutButton.Content = new TextBlock
        {
            Text = FluentIcons.ZoomOutRegular,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 14,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        ZoomInButton.Content = new TextBlock
        {
            Text = FluentIcons.ZoomInRegular,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 14,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };

        CropMaskPath.Data = new CombinedGeometry(
            GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(0, 0, ViewportSize, ViewportSize)),
            new EllipseGeometry(new Rect(CropMargin, CropMargin, CropDiameter, CropDiameter)));

        ZoomSlider.PropertyChanged += (_, args) =>
        {
            if (!_updatingSlider && args.Property == Slider.ValueProperty)
            {
                SetZoom(ZoomSlider.Value);
            }
        };

        Closed += (_, _) =>
        {
            _previewBitmap?.Dispose();
            _previewBitmap = null;
        };

        LoadSourceImage();
    }

    private void LoadSourceImage()
    {
        if (string.IsNullOrWhiteSpace(_sourcePath) || !File.Exists(_sourcePath))
        {
            ConfirmButton.IsEnabled = false;
            StatusHintText.Text = "未找到所选照片文件，请重新选择。";
            return;
        }

        try
        {
            var bytes = File.ReadAllBytes(_sourcePath);
            using var ms = new MemoryStream(bytes, writable: false);
            _previewBitmap = new Bitmap(ms);
            _sourceWidth = _previewBitmap.PixelSize.Width;
            _sourceHeight = _previewBitmap.PixelSize.Height;

            if (_sourceWidth <= 0 || _sourceHeight <= 0)
            {
                ConfirmButton.IsEnabled = false;
                StatusHintText.Text = "这张照片无法正常读取，请换一张图片。";
                return;
            }

            _baseScale = CropDiameter / Math.Min(_sourceWidth, _sourceHeight);
            _zoom = 1.0;
            _panX = 0;
            _panY = 0;

            StageImage.Source = _previewBitmap;
            PreviewLargeImage.Source = _previewBitmap;
            PreviewSmallImage.Source = _previewBitmap;

            ApplyTransformToViews();
        }
        catch
        {
            ConfirmButton.IsEnabled = false;
            StatusHintText.Text = "无法打开所选图片，请确认格式为常见图片文件。";
        }
    }

    private void SetZoom(double nextZoom)
    {
        var clamped = Math.Clamp(nextZoom, 1.0, 4.0);
        if (Math.Abs(clamped - _zoom) < 0.0001) return;

        var ratio = clamped / _zoom;
        _zoom = clamped;
        _panX *= ratio;
        _panY *= ratio;

        _updatingSlider = true;
        ZoomSlider.Value = _zoom;
        _updatingSlider = false;

        ApplyTransformToViews();
    }

    private void ApplyTransformToViews()
    {
        if (_sourceWidth <= 0 || _sourceHeight <= 0) return;

        var scale = _baseScale * _zoom;
        var dispW = _sourceWidth * scale;
        var dispH = _sourceHeight * scale;

        var maxPanX = Math.Max(0, (dispW - CropDiameter) / 2.0);
        var maxPanY = Math.Max(0, (dispH - CropDiameter) / 2.0);
        _panX = Math.Clamp(_panX, -maxPanX, maxPanX);
        _panY = Math.Clamp(_panY, -maxPanY, maxPanY);

        var imgLeft = (ViewportSize - dispW) / 2.0 + _panX;
        var imgTop = (ViewportSize - dispH) / 2.0 + _panY;

        StageImage.Width = dispW;
        StageImage.Height = dispH;
        Canvas.SetLeft(StageImage, imgLeft);
        Canvas.SetTop(StageImage, imgTop);

        UpdateCircularPreview(PreviewLargeImage, LargePreviewSize, imgLeft, imgTop, dispW, dispH);
        UpdateCircularPreview(PreviewSmallImage, SmallPreviewSize, imgLeft, imgTop, dispW, dispH);

        ZoomLabelText.Text = $"{_zoom:0.0}×";
    }

    private static void UpdateCircularPreview(
        Image target,
        double previewDiameter,
        double imgLeft,
        double imgTop,
        double dispW,
        double dispH)
    {
        var k = previewDiameter / CropDiameter;
        target.Width = dispW * k;
        target.Height = dispH * k;
        Canvas.SetLeft(target, (imgLeft - CropMargin) * k);
        Canvas.SetTop(target, (imgTop - CropMargin) * k);
    }

    private void OnViewportPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(CropViewport).Properties.IsLeftButtonPressed) return;
        _isDragging = true;
        _dragStartPoint = e.GetPosition(CropViewport);
        _dragStartPanX = _panX;
        _dragStartPanY = _panY;
        GuideLinesCanvas.Opacity = 1.0;
        e.Pointer.Capture(CropViewport);
        e.Handled = true;
    }

    private void OnViewportPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging) return;
        var pt = e.GetPosition(CropViewport);
        _panX = _dragStartPanX + (pt.X - _dragStartPoint.X);
        _panY = _dragStartPanY + (pt.Y - _dragStartPoint.Y);
        ApplyTransformToViews();
        e.Handled = true;
    }

    private void OnViewportPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        GuideLinesCanvas.Opacity = 0.0;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnViewportPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _isDragging = false;
        GuideLinesCanvas.Opacity = 0.0;
    }

    private void OnViewportPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        var step = e.Delta.Y > 0 ? 0.15 : -0.15;
        SetZoom(_zoom + step);
        e.Handled = true;
    }

    private void OnZoomOutClick(object? sender, RoutedEventArgs e) => SetZoom(_zoom - 0.2);
    private void OnZoomInClick(object? sender, RoutedEventArgs e) => SetZoom(_zoom + 0.2);

    private void OnResetClick(object? sender, RoutedEventArgs e)
    {
        _zoom = 1.0;
        _panX = 0;
        _panY = 0;
        _updatingSlider = true;
        ZoomSlider.Value = 1.0;
        _updatingSlider = false;
        ApplyTransformToViews();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var scale = _baseScale * _zoom;
            var dispW = _sourceWidth * scale;
            var dispH = _sourceHeight * scale;
            var imgLeft = (ViewportSize - dispW) / 2.0 + _panX;
            var imgTop = (ViewportSize - dispH) / 2.0 + _panY;

            var srcX = (float)Math.Clamp((CropMargin - imgLeft) / scale, 0, Math.Max(0, _sourceWidth - 1));
            var srcY = (float)Math.Clamp((CropMargin - imgTop) / scale, 0, Math.Max(0, _sourceHeight - 1));
            var srcSize = (float)Math.Clamp(CropDiameter / scale, 1, Math.Min(_sourceWidth - srcX, _sourceHeight - srcY));

            var rawBytes = File.ReadAllBytes(_sourcePath);
            using var skImage = SKImage.FromEncodedData(rawBytes);
            if (skImage is null)
            {
                Close(null);
                return;
            }

            using var surface = SKSurface.Create(new SKImageInfo(OutputSizePx, OutputSizePx, SKColorType.Bgra8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);

            var srcRect = new SKRect(srcX, srcY, srcX + srcSize, srcY + srcSize);
            var dstRect = new SKRect(0, 0, OutputSizePx, OutputSizePx);
            canvas.DrawImage(skImage, srcRect, dstRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

            Directory.CreateDirectory(_cacheDirectory);
            var outputPath = Path.Combine(_cacheDirectory, $"avatar_crop_{Guid.NewGuid():N}.png");
            using var snapshot = surface.Snapshot();
            using var encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100);
            using (var fs = File.Create(outputPath))
            {
                encoded.SaveTo(fs);
            }

            Close(outputPath);
        }
        catch
        {
            StatusHintText.Text = "保存裁切结果时出现问题，请重试。";
        }
    }
}
