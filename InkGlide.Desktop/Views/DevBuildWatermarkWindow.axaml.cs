using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Threading;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

public sealed partial class DevBuildWatermarkWindow : Window
{
    public DevBuildWatermarkWindow()
    {
        InitializeComponent();

        WatermarkText.Inlines!.Add(new Run(InkGlideBuildInfo.WatermarkNotice));
        WatermarkText.Inlines.Add(new LineBreak());
        WatermarkText.Inlines.Add(new Run(InkGlideBuildInfo.WatermarkVersionLine));

        SizeChanged += (_, _) => PositionBottomLeft();
        Opened += (_, _) =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle != nint.Zero)
            {
                Win32InteropExtensions.SetClickThrough(handle, true);
            }

            Dispatcher.UIThread.Post(() =>
            {
                PositionBottomLeft();
                var h = TryGetPlatformHandle()?.Handle ?? nint.Zero;
                if (h != nint.Zero)
                {
                    Win32InteropExtensions.SetClickThrough(h, true);
                    Win32WindowHelper.SetWindowPos(
                        h,
                        Win32WindowHelper.HwndTopMost,
                        0, 0, 0, 0,
                        Win32WindowHelper.SwpNoMove | Win32WindowHelper.SwpNoSize | Win32WindowHelper.SwpNoActivate | Win32WindowHelper.SwpShowWindow);
                }
            }, DispatcherPriority.Render);
        };
    }

    public void PositionBottomLeft()
    {
        var screen = Screens.Primary;
        if (screen is null) return;

        var scale = RenderScaling > 0 ? RenderScaling : (screen.Scaling <= 0 ? 1.0 : screen.Scaling);
        var wa = screen.WorkingArea;

        var dipH = Bounds.Height > 4 ? Bounds.Height : 44.0;
        var pxH = (int)Math.Round(dipH * scale);
        var marginX = (int)Math.Round(4 * scale);
        var marginBottom = (int)Math.Round(2 * scale);

        Position = new PixelPoint(wa.X + marginX, Math.Max(wa.Y, wa.Bottom - pxH - marginBottom));
    }
}
