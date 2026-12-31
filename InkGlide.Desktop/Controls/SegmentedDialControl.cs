using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace InkGlide.Desktop.Controls;

/// <summary>
/// 分段刻度圆环指示器，以径向刻度呈现比例数值与中心状态摘要。
/// </summary>
public sealed class SegmentedDialControl : Control
{
    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<SegmentedDialControl, double>(nameof(Progress), 0.0);

    public static readonly StyledProperty<int> SegmentCountProperty =
        AvaloniaProperty.Register<SegmentedDialControl, int>(nameof(SegmentCount), 36);

    public static readonly StyledProperty<IBrush?> ActiveBrushProperty =
        AvaloniaProperty.Register<SegmentedDialControl, IBrush?>(nameof(ActiveBrush));

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<SegmentedDialControl, IBrush?>(nameof(TrackBrush));

    public static readonly StyledProperty<IBrush?> PrimaryTextBrushProperty =
        AvaloniaProperty.Register<SegmentedDialControl, IBrush?>(nameof(PrimaryTextBrush));

    public static readonly StyledProperty<IBrush?> SecondaryTextBrushProperty =
        AvaloniaProperty.Register<SegmentedDialControl, IBrush?>(nameof(SecondaryTextBrush));

    public static readonly StyledProperty<string> CenterValueTextProperty =
        AvaloniaProperty.Register<SegmentedDialControl, string>(nameof(CenterValueText), "0%");

    public static readonly StyledProperty<string> CenterSubtitleTextProperty =
        AvaloniaProperty.Register<SegmentedDialControl, string>(nameof(CenterSubtitleText), string.Empty);

    static SegmentedDialControl()
    {
        AffectsRender<SegmentedDialControl>(
            ProgressProperty,
            SegmentCountProperty,
            ActiveBrushProperty,
            TrackBrushProperty,
            PrimaryTextBrushProperty,
            SecondaryTextBrushProperty,
            CenterValueTextProperty,
            CenterSubtitleTextProperty);
    }

    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, Math.Clamp(value, 0.0, 1.0));
    }

    public int SegmentCount
    {
        get => GetValue(SegmentCountProperty);
        set => SetValue(SegmentCountProperty, Math.Clamp(value, 12, 72));
    }

    public IBrush? ActiveBrush
    {
        get => GetValue(ActiveBrushProperty);
        set => SetValue(ActiveBrushProperty, value);
    }

    public IBrush? TrackBrush
    {
        get => GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public IBrush? PrimaryTextBrush
    {
        get => GetValue(PrimaryTextBrushProperty);
        set => SetValue(PrimaryTextBrushProperty, value);
    }

    public IBrush? SecondaryTextBrush
    {
        get => GetValue(SecondaryTextBrushProperty);
        set => SetValue(SecondaryTextBrushProperty, value);
    }

    public string CenterValueText
    {
        get => GetValue(CenterValueTextProperty);
        set => SetValue(CenterValueTextProperty, value);
    }

    public string CenterSubtitleText
    {
        get => GetValue(CenterSubtitleTextProperty);
        set => SetValue(CenterSubtitleTextProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var width = Bounds.Width;
        var height = Bounds.Height;
        var diameter = Math.Min(width, height);
        if (diameter < 24)
        {
            return;
        }

        var cx = width * 0.5;
        var cy = height * 0.5;
        var outerR = diameter * 0.5 - 2.0;
        var tickLength = Math.Clamp(diameter * 0.115, 6.0, 11.0);
        var innerR = outerR - tickLength;
        var strokeWidth = Math.Clamp(diameter * 0.024, 1.6, 2.5);

        var segments = Math.Clamp(SegmentCount, 12, 72);
        var clamped = Math.Clamp(Progress, 0.0, 1.0);
        var activeCount = clamped <= 0.001 ? 0 : Math.Max(1, (int)Math.Round(clamped * segments));

        var activeBrush = ActiveBrush ?? new SolidColorBrush(Color.Parse("#FF0078D4"));
        var trackBrush = TrackBrush ?? new SolidColorBrush(Color.Parse("#26888888"));
        var activePen = new Pen(activeBrush, strokeWidth, lineCap: PenLineCap.Round);
        var trackPen = new Pen(trackBrush, strokeWidth, lineCap: PenLineCap.Round);

        // 从 12 点钟方向顺时针绘制径向刻度
        for (var i = 0; i < segments; i++)
        {
            var angle = -Math.PI * 0.5 + (2.0 * Math.PI * i / segments);
            var cos = Math.Cos(angle);
            var sin = Math.Sin(angle);
            var p1 = new Point(cx + innerR * cos, cy + innerR * sin);
            var p2 = new Point(cx + outerR * cos, cy + outerR * sin);
            context.DrawLine(i < activeCount ? activePen : trackPen, p1, p2);
        }

        var primaryBrush = PrimaryTextBrush ?? Brushes.White;
        var secondaryBrush = SecondaryTextBrush ?? new SolidColorBrush(Color.Parse("#A0FFFFFF"));
        var typefaceBold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var typefaceRegular = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

        var valueFontSize = Math.Clamp(diameter * 0.195, 13.0, 21.0);
        var subFontSize = Math.Clamp(diameter * 0.112, 9.5, 12.0);

        var valueFt = new FormattedText(
            CenterValueText ?? string.Empty,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typefaceBold,
            valueFontSize,
            primaryBrush);

        var hasSub = !string.IsNullOrWhiteSpace(CenterSubtitleText);
        if (!hasSub)
        {
            context.DrawText(valueFt, new Point(cx - valueFt.Width * 0.5, cy - valueFt.Height * 0.5));
            return;
        }

        var subFt = new FormattedText(
            CenterSubtitleText,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typefaceRegular,
            subFontSize,
            secondaryBrush);

        const double gap = 1.0;
        var totalHeight = valueFt.Height + gap + subFt.Height;
        var topY = cy - totalHeight * 0.5;
        context.DrawText(valueFt, new Point(cx - valueFt.Width * 0.5, topY));
        context.DrawText(subFt, new Point(cx - subFt.Width * 0.5, topY + valueFt.Height + gap));
    }
}
