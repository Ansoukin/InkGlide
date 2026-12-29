using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using InkGlide.Ink.Export;
using InkGlide.Platforms.Windows;
using SkiaSharp;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 基于 Magnification 无痕抓屏的区域/全屏截屏覆盖窗：
/// 支持框选区域导出 PNG、自动保存并一键插入自由白板继续讲题。
/// </summary>
public sealed partial class ScreenRegionCaptureWindow : Window
{
    private readonly CapturedScreenFrame _frame;
    private readonly SKBitmap _sourceBitmap;
    private bool _dragging;
    private Point _dragStart;
    private Rect _selectedDipRect;

    public event Action<byte[], float, float>? InsertToWhiteboardRequested;

    public ScreenRegionCaptureWindow()
        : this(MagnificationCaptureHelper.CapturePrimaryScreen())
    {
    }

    public ScreenRegionCaptureWindow(CapturedScreenFrame frame)
    {
        InitializeComponent();
        _frame = frame;
        _sourceBitmap = InkExportService.CreateBitmapFromBgra(frame.Width, frame.Height, frame.BgraPixels);

        var png = InkExportService.EncodeBgraToPng(frame.Width, frame.Height, frame.BgraPixels);
        using var ms = new MemoryStream(png);
        BackdropImage.Source = new Bitmap(ms);

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };

        Closed += (_, _) => _sourceBitmap.Dispose();
        StretchToPrimaryMonitor();
    }

    private void StretchToPrimaryMonitor()
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        Position = new PixelPoint(screen.Bounds.X, screen.Bounds.Y);
        Width = screen.Bounds.Width / screen.Scaling;
        Height = screen.Bounds.Height / screen.Scaling;
    }

    private void OnRootPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is Button) return;
        _dragging = true;
        _dragStart = e.GetPosition(SelectionCanvas);
        _selectedDipRect = new Rect(_dragStart, new Size(0, 0));
        SelectionBox.IsVisible = true;
        ActionPanel.IsVisible = false;
        UpdateSelectionBoxVisual();
    }

    private void OnRootPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging) return;
        var current = e.GetPosition(SelectionCanvas);
        var x = Math.Min(_dragStart.X, current.X);
        var y = Math.Min(_dragStart.Y, current.Y);
        var w = Math.Abs(current.X - _dragStart.X);
        var h = Math.Abs(current.Y - _dragStart.Y);
        _selectedDipRect = new Rect(x, y, w, h);
        UpdateSelectionBoxVisual();
    }

    private void OnRootPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        if (_selectedDipRect.Width >= 16 && _selectedDipRect.Height >= 16)
        {
            ActionPanel.IsVisible = true;
        }
        else
        {
            SelectionBox.IsVisible = false;
        }
    }

    private void UpdateSelectionBoxVisual()
    {
        Canvas.SetLeft(SelectionBox, _selectedDipRect.X);
        Canvas.SetTop(SelectionBox, _selectedDipRect.Y);
        SelectionBox.Width = _selectedDipRect.Width;
        SelectionBox.Height = _selectedDipRect.Height;
    }

    private (byte[] PngBytes, int Width, int Height) CropSelectedRegion(bool fullScreen)
    {
        if (fullScreen || _selectedDipRect.Width < 16 || _selectedDipRect.Height < 16)
        {
            using var img = SKImage.FromBitmap(_sourceBitmap);
            using var data = img.Encode(SKEncodedImageFormat.Png, 95);
            return (data.ToArray(), _sourceBitmap.Width, _sourceBitmap.Height);
        }

        var scaleX = _sourceBitmap.Width / Math.Max(1.0, Bounds.Width);
        var scaleY = _sourceBitmap.Height / Math.Max(1.0, Bounds.Height);
        var sx = Math.Clamp((int)Math.Round(_selectedDipRect.X * scaleX), 0, _sourceBitmap.Width - 1);
        var sy = Math.Clamp((int)Math.Round(_selectedDipRect.Y * scaleY), 0, _sourceBitmap.Height - 1);
        var sw = Math.Clamp((int)Math.Round(_selectedDipRect.Width * scaleX), 1, _sourceBitmap.Width - sx);
        var sh = Math.Clamp((int)Math.Round(_selectedDipRect.Height * scaleY), 1, _sourceBitmap.Height - sy);

        var subset = new SKBitmap(new SKImageInfo(sw, sh, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(subset))
        {
            canvas.DrawBitmap(_sourceBitmap, new SKRect(sx, sy, sx + sw, sy + sh), new SKRect(0, 0, sw, sh));
        }

        using (subset)
        using (var img = SKImage.FromBitmap(subset))
        using (var data = img.Encode(SKEncodedImageFormat.Png, 95))
        {
            return (data.ToArray(), sw, sh);
        }
    }

    private string SaveScreenshotToDisk(byte[] pngBytes)
    {
        var root = App.CurrentApp.SettingsService.Current.BoardsRootDir;
        if (string.IsNullOrWhiteSpace(root)) root = App.CurrentApp.Paths.DefaultBoardsDirectory;
        var shotsDir = Path.Combine(root, "Screenshots");
        Directory.CreateDirectory(shotsDir);
        var file = Path.Combine(shotsDir, $"Capture_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        File.WriteAllBytes(file, pngBytes);
        return file;
    }

    private async void OnCaptureFullScreenClick(object? sender, RoutedEventArgs e)
    {
        var (png, _, _) = CropSelectedRegion(fullScreen: true);
        var path = SaveScreenshotToDisk(png);
        if (App.CurrentApp.SettingsService.Current.ScreenshotCopyToClipboard && Clipboard is not null)
        {
            await Clipboard.SetTextAsync(path);
        }
        await App.CurrentApp.FabricBus.NotifyHostAsync("截屏已保存", Path.GetFileName(path), 3000);
        Close();
    }

    private async void OnSaveAndCopyClick(object? sender, RoutedEventArgs e)
    {
        var (png, _, _) = CropSelectedRegion(fullScreen: false);
        var path = SaveScreenshotToDisk(png);
        if (App.CurrentApp.SettingsService.Current.ScreenshotCopyToClipboard && Clipboard is not null)
        {
            await Clipboard.SetTextAsync(path);
        }
        await App.CurrentApp.FabricBus.NotifyHostAsync("区域截屏已保存", Path.GetFileName(path), 3000);
        Close();
    }

    private void OnInsertWhiteboardClick(object? sender, RoutedEventArgs e)
    {
        var (png, w, h) = CropSelectedRegion(fullScreen: false);
        var displayW = Math.Min(960f, w);
        var displayH = displayW * ((float)h / Math.Max(1, w));
        InsertToWhiteboardRequested?.Invoke(png, displayW, displayH);
        Close();
    }

    private void OnReselectClick(object? sender, RoutedEventArgs e)
    {
        SelectionBox.IsVisible = false;
        ActionPanel.IsVisible = false;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();
}
