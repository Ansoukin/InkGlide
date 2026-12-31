using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace InkGlide.Desktop.Controls;

public enum UsageChartRenderMode
{
    StackedBar,
    SmoothAreaLine
}

public sealed record UsageBarChartItem(
    string AxisLabel,
    bool ShowAxisLabel,
    double PrimaryValue,
    double SecondaryValue,
    string TooltipTitle,
    string TooltipDetail);

/// <summary>
/// 交互式 Fluent 统计图表控件：支持圆头堆叠柱状图与平滑渐变面积折线图，悬停时在数据点上方原地浮出气泡明细。
/// </summary>
public sealed class UsageBarChartControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<UsageBarChartItem>> ItemsProperty =
        AvaloniaProperty.Register<UsageBarChartControl, IReadOnlyList<UsageBarChartItem>>(nameof(Items), []);

    public static readonly StyledProperty<UsageChartRenderMode> RenderModeProperty =
        AvaloniaProperty.Register<UsageBarChartControl, UsageChartRenderMode>(nameof(RenderMode), UsageChartRenderMode.StackedBar);

    public static readonly StyledProperty<IBrush?> PrimaryBarBrushProperty =
        AvaloniaProperty.Register<UsageBarChartControl, IBrush?>(nameof(PrimaryBarBrush));

    public static readonly StyledProperty<IBrush?> SecondaryBarBrushProperty =
        AvaloniaProperty.Register<UsageBarChartControl, IBrush?>(nameof(SecondaryBarBrush));

    public static readonly StyledProperty<IBrush?> EmptySlotBrushProperty =
        AvaloniaProperty.Register<UsageBarChartControl, IBrush?>(nameof(EmptySlotBrush));

    public static readonly StyledProperty<IBrush?> GridLineBrushProperty =
        AvaloniaProperty.Register<UsageBarChartControl, IBrush?>(nameof(GridLineBrush));

    public static readonly StyledProperty<IBrush?> AxisTextBrushProperty =
        AvaloniaProperty.Register<UsageBarChartControl, IBrush?>(nameof(AxisTextBrush));

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<UsageBarChartControl, bool>(nameof(IsDarkTheme));

    public static readonly StyledProperty<string> UnitSuffixProperty =
        AvaloniaProperty.Register<UsageBarChartControl, string>(nameof(UnitSuffix), string.Empty);

    public static readonly StyledProperty<double?> FixedMaxScaleProperty =
        AvaloniaProperty.Register<UsageBarChartControl, double?>(nameof(FixedMaxScale));

    private int _hoveredIndex = -1;

    public event Action<UsageBarChartItem?>? HoveredItemChanged;

    static UsageBarChartControl()
    {
        AffectsRender<UsageBarChartControl>(
            ItemsProperty,
            RenderModeProperty,
            PrimaryBarBrushProperty,
            SecondaryBarBrushProperty,
            EmptySlotBrushProperty,
            GridLineBrushProperty,
            AxisTextBrushProperty,
            IsDarkThemeProperty,
            UnitSuffixProperty,
            FixedMaxScaleProperty);
    }

    public IReadOnlyList<UsageBarChartItem> Items
    {
        get => GetValue(ItemsProperty);
        set
        {
            _hoveredIndex = -1;
            SetValue(ItemsProperty, value);
        }
    }

    public UsageChartRenderMode RenderMode { get => GetValue(RenderModeProperty); set => SetValue(RenderModeProperty, value); }
    public IBrush? PrimaryBarBrush { get => GetValue(PrimaryBarBrushProperty); set => SetValue(PrimaryBarBrushProperty, value); }
    public IBrush? SecondaryBarBrush { get => GetValue(SecondaryBarBrushProperty); set => SetValue(SecondaryBarBrushProperty, value); }
    public IBrush? EmptySlotBrush { get => GetValue(EmptySlotBrushProperty); set => SetValue(EmptySlotBrushProperty, value); }
    public IBrush? GridLineBrush { get => GetValue(GridLineBrushProperty); set => SetValue(GridLineBrushProperty, value); }
    public IBrush? AxisTextBrush { get => GetValue(AxisTextBrushProperty); set => SetValue(AxisTextBrushProperty, value); }
    public bool IsDarkTheme { get => GetValue(IsDarkThemeProperty); set => SetValue(IsDarkThemeProperty, value); }
    public string UnitSuffix { get => GetValue(UnitSuffixProperty); set => SetValue(UnitSuffixProperty, value); }
    public double? FixedMaxScale { get => GetValue(FixedMaxScaleProperty); set => SetValue(FixedMaxScaleProperty, value); }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var items = Items;
        if (items.Count == 0 || Bounds.Width < 20)
        {
            UpdateHover(-1);
            return;
        }

        var pos = e.GetPosition(this);
        var plotLeft = 36.0;
        var plotW = Math.Max(20, Bounds.Width - plotLeft);
        var slotW = plotW / items.Count;
        var idx = Math.Clamp((int)((pos.X - plotLeft) / slotW), 0, items.Count - 1);
        UpdateHover(idx);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        UpdateHover(-1);
    }

    private void UpdateHover(int nextIdx)
    {
        if (nextIdx == _hoveredIndex) return;
        _hoveredIndex = nextIdx;
        InvalidateVisual();
        var items = Items;
        HoveredItemChanged?.Invoke(nextIdx >= 0 && nextIdx < items.Count ? items[nextIdx] : null);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var items = Items;
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 60 || h < 64 || items.Count == 0)
        {
            return;
        }

        const double plotLeft = 36.0;
        const double topPad = 18.0;
        const double bottomAxisH = 22.0;
        var plotW = Math.Max(20, w - plotLeft);
        var plotBottom = h - bottomAxisH;
        var plotH = Math.Max(24, plotBottom - topPad);

        var dataMax = RenderMode == UsageChartRenderMode.SmoothAreaLine
            ? items.Max(i => Math.Max(0, i.PrimaryValue))
            : items.Max(i => Math.Max(0, i.PrimaryValue) + Math.Max(0, i.SecondaryValue));
        var scaleMax = FixedMaxScale ?? (dataMax <= 0 ? 4.0 : Math.Ceiling(dataMax * 1.15));

        var axisBrush = AxisTextBrush ?? new SolidColorBrush(Color.Parse("#90888888"));
        var gridBrush = GridLineBrush ?? new SolidColorBrush(Color.Parse("#22888888"));
        var primaryBrush = PrimaryBarBrush ?? new SolidColorBrush(Color.Parse("#FF0078D4"));
        var secondaryBrush = SecondaryBarBrush ?? new SolidColorBrush(Color.Parse("#FF10B981"));
        var emptyBrush = EmptySlotBrush ?? new SolidColorBrush(Color.Parse("#24888888"));
        var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

        // 左轴 3 档刻度与水平参考线
        DrawHorizontalGrid(context, plotLeft, w, topPad, $"{Math.Round(scaleMax, 1):0.#}{UnitSuffix}", gridBrush, axisBrush, tf, dashed: false);
        DrawHorizontalGrid(context, plotLeft, w, topPad + plotH * 0.5, $"{Math.Round(scaleMax * 0.5, 1):0.#}{UnitSuffix}", gridBrush, axisBrush, tf, dashed: true);
        DrawHorizontalGrid(context, plotLeft, w, plotBottom, $"0{UnitSuffix}", gridBrush, axisBrush, tf, dashed: false);

        var count = items.Count;
        var slotW = plotW / count;
        double hoveredAnchorX = -1;
        double hoveredAnchorY = topPad;

        if (RenderMode == UsageChartRenderMode.SmoothAreaLine)
        {
            DrawSmoothLineSeries(
                context, items, plotLeft, slotW, topPad, plotBottom, plotH, scaleMax,
                primaryBrush, secondaryBrush, axisBrush, tf,
                out hoveredAnchorX, out hoveredAnchorY);
        }
        else
        {
            DrawStackedBarSeries(
                context, items, plotLeft, slotW, topPad, plotBottom, plotH, scaleMax,
                primaryBrush, secondaryBrush, emptyBrush, axisBrush, tf,
                out hoveredAnchorX, out hoveredAnchorY);
        }

        if (_hoveredIndex >= 0 && _hoveredIndex < count && hoveredAnchorX >= 0)
        {
            DrawFloatingTooltip(context, items[_hoveredIndex], hoveredAnchorX, hoveredAnchorY, w);
        }
    }

    private static void DrawHorizontalGrid(
        DrawingContext context,
        double plotLeft,
        double rightX,
        double y,
        string label,
        IBrush gridBrush,
        IBrush axisBrush,
        Typeface tf,
        bool dashed)
    {
        var ft = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 10.5, axisBrush);
        context.DrawText(ft, new Point(Math.Max(0, plotLeft - ft.Width - 6), y - ft.Height * 0.5));
        var pen = dashed
            ? new Pen(gridBrush, 0.85, new DashStyle([3, 3], 0))
            : new Pen(gridBrush, 0.9);
        context.DrawLine(pen, new Point(plotLeft, y), new Point(rightX, y));
    }

    private void DrawStackedBarSeries(
        DrawingContext context,
        IReadOnlyList<UsageBarChartItem> items,
        double plotLeft,
        double slotW,
        double topPad,
        double plotBottom,
        double plotH,
        double scaleMax,
        IBrush primaryBrush,
        IBrush secondaryBrush,
        IBrush emptyBrush,
        IBrush axisBrush,
        Typeface tf,
        out double hoveredAnchorX,
        out double hoveredAnchorY)
    {
        hoveredAnchorX = -1;
        hoveredAnchorY = topPad;
        var count = items.Count;
        var barW = Math.Clamp(slotW * 0.56, 7, 26);
        var radius = Math.Min(4.5, barW * 0.36);

        for (var i = 0; i < count; i++)
        {
            var item = items[i];
            var xCenter = plotLeft + slotW * (i + 0.5);
            var xLeft = xCenter - barW * 0.5;
            var isHovered = i == _hoveredIndex;

            if (isHovered)
            {
                context.DrawRectangle(
                    new SolidColorBrush(IsDarkTheme ? Color.Parse("#16FFFFFF") : Color.Parse("#10000000")),
                    null,
                    new Rect(plotLeft + slotW * i + 1, topPad - 4, Math.Max(4, slotW - 2), plotH + 6),
                    6,
                    6);
            }

            var pVal = Math.Max(0, item.PrimaryValue);
            var sVal = Math.Max(0, item.SecondaryValue);
            var total = pVal + sVal;
            var barTopY = plotBottom - 4;

            if (total <= 0.0001)
            {
                context.DrawRectangle(emptyBrush, null, new Rect(xLeft, plotBottom - 3, barW, 3), 1.5, 1.5);
            }
            else
            {
                var totalH = Math.Max(6, (total / scaleMax) * plotH);
                barTopY = plotBottom - totalH;
                var primaryH = pVal > 0 ? Math.Max(4, (pVal / total) * totalH) : 0;
                var secondaryH = sVal > 0 ? Math.Max(4, totalH - primaryH) : 0;

                // 上层（次类别）完整底托，下层（主类别）叠加并保留 1.5px 细分隔呼吸缝
                if (secondaryH > 0)
                {
                    context.DrawRectangle(secondaryBrush, null, new Rect(xLeft, barTopY, barW, totalH), radius, radius);
                }

                if (primaryH > 0)
                {
                    var yPrimary = plotBottom - primaryH;
                    context.DrawRectangle(primaryBrush, null, new Rect(xLeft, yPrimary, barW, primaryH), radius, radius);
                    if (secondaryH > 0 && primaryH < totalH - 3)
                    {
                        var gapBrush = new SolidColorBrush(IsDarkTheme ? Color.Parse("#FF2B2B2B") : Color.Parse("#FFFFFFFF"));
                        context.DrawRectangle(gapBrush, null, new Rect(xLeft, yPrimary - 1, barW, 1.5));
                    }
                }
            }

            if (isHovered)
            {
                hoveredAnchorX = xCenter;
                hoveredAnchorY = barTopY;
            }

            if (item.ShowAxisLabel && !string.IsNullOrEmpty(item.AxisLabel))
            {
                var labelFt = new FormattedText(item.AxisLabel, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 10.5, isHovered ? primaryBrush : axisBrush);
                var lx = Math.Clamp(xCenter - labelFt.Width * 0.5, plotLeft, Math.Max(plotLeft, Bounds.Width - labelFt.Width));
                context.DrawText(labelFt, new Point(lx, plotBottom + 5));
            }
        }
    }

    private void DrawSmoothLineSeries(
        DrawingContext context,
        IReadOnlyList<UsageBarChartItem> items,
        double plotLeft,
        double slotW,
        double topPad,
        double plotBottom,
        double plotH,
        double scaleMax,
        IBrush primaryBrush,
        IBrush secondaryBrush,
        IBrush axisBrush,
        Typeface tf,
        out double hoveredAnchorX,
        out double hoveredAnchorY)
    {
        hoveredAnchorX = -1;
        hoveredAnchorY = topPad;

        var sampledPoints = new List<(int Index, Point Pt)>();
        for (var i = 0; i < items.Count; i++)
        {
            var xCenter = plotLeft + slotW * (i + 0.5);
            if (items[i].ShowAxisLabel && !string.IsNullOrEmpty(items[i].AxisLabel))
            {
                var isHov = i == _hoveredIndex;
                var labelFt = new FormattedText(items[i].AxisLabel, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 10.5, isHov ? primaryBrush : axisBrush);
                var lx = Math.Clamp(xCenter - labelFt.Width * 0.5, plotLeft, Math.Max(plotLeft, Bounds.Width - labelFt.Width));
                context.DrawText(labelFt, new Point(lx, plotBottom + 5));
            }

            if (items[i].PrimaryValue > 0.01)
            {
                var y = plotBottom - Math.Clamp(items[i].PrimaryValue / scaleMax, 0.02, 1.0) * plotH;
                sampledPoints.Add((i, new Point(xCenter, y)));
            }
        }

        if (_hoveredIndex >= 0 && _hoveredIndex < items.Count)
        {
            var hx = plotLeft + slotW * (_hoveredIndex + 0.5);
            context.DrawLine(new Pen(new SolidColorBrush(IsDarkTheme ? Color.Parse("#30FFFFFF") : Color.Parse("#24000000")), 1, new DashStyle([3, 3], 0)),
                new Point(hx, topPad), new Point(hx, plotBottom));
            hoveredAnchorX = hx;
            var matched = sampledPoints.FirstOrDefault(p => p.Index == _hoveredIndex);
            hoveredAnchorY = matched.Pt != default ? matched.Pt.Y : topPad + plotH * 0.45;
        }

        if (sampledPoints.Count == 0)
        {
            var emptyFt = new FormattedText("暂无性能采样曲线，批注或白板授课时自动记录", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 12, axisBrush);
            context.DrawText(emptyFt, new Point(plotLeft + (Bounds.Width - plotLeft - emptyFt.Width) * 0.5, topPad + plotH * 0.5 - emptyFt.Height * 0.5));
            return;
        }

        var lineColor = primaryBrush is ISolidColorBrush scb ? scb.Color : Color.Parse("#FF0EA5E9");
        if (sampledPoints.Count >= 2)
        {
            var lineGeom = new StreamGeometry();
            var areaGeom = new StreamGeometry();
            using (var lctx = lineGeom.Open())
            using (var actx = areaGeom.Open())
            {
                lctx.BeginFigure(sampledPoints[0].Pt, false);
                actx.BeginFigure(new Point(sampledPoints[0].Pt.X, plotBottom), true);
                actx.LineTo(sampledPoints[0].Pt);

                for (var i = 1; i < sampledPoints.Count; i++)
                {
                    var prev = sampledPoints[i - 1].Pt;
                    var curr = sampledPoints[i].Pt;
                    var midX = (prev.X + curr.X) * 0.5;
                    lctx.CubicBezierTo(new Point(midX, prev.Y), new Point(midX, curr.Y), curr);
                    actx.CubicBezierTo(new Point(midX, prev.Y), new Point(midX, curr.Y), curr);
                }

                actx.LineTo(new Point(sampledPoints[^1].Pt.X, plotBottom));
                actx.EndFigure(true);
            }

            var areaBrush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(IsDarkTheme ? (byte)0x42 : (byte)0x30, lineColor.R, lineColor.G, lineColor.B), 0),
                    new GradientStop(Colors.Transparent, 1)
                }
            };
            context.DrawGeometry(areaBrush, null, areaGeom);
            context.DrawGeometry(null, new Pen(primaryBrush, 2.2, lineCap: PenLineCap.Round), lineGeom);
        }

        // 数据点圆环与次级负载柱微影
        var dotFill = new SolidColorBrush(IsDarkTheme ? Color.Parse("#FF2B2B2B") : Color.Parse("#FFFFFFFF"));
        foreach (var (idx, pt) in sampledPoints)
        {
            var loadVal = items[idx].SecondaryValue;
            if (loadVal > 0)
            {
                var loadH = Math.Clamp(loadVal / 100.0, 0.03, 1.0) * (plotH * 0.35);
                context.DrawRectangle(secondaryBrush, null, new Rect(pt.X - 3, plotBottom - loadH, 6, loadH), 3, 3);
            }

            var isHov = idx == _hoveredIndex;
            context.DrawEllipse(isHov ? primaryBrush : dotFill, new Pen(primaryBrush, isHov ? 2.4 : 2.0), pt, isHov ? 4.5 : 3.5, isHov ? 4.5 : 3.5);
        }
    }

    private void DrawFloatingTooltip(DrawingContext context, UsageBarChartItem item, double anchorX, double anchorY, double totalW)
    {
        var tfBold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var tfReg = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);
        var primaryText = new SolidColorBrush(IsDarkTheme ? Color.Parse("#FFF5F5F5") : Color.Parse("#FF1C1C1C"));
        var secondaryText = new SolidColorBrush(IsDarkTheme ? Color.Parse("#C4FFFFFF") : Color.Parse("#FF5A5A5A"));

        var titleFt = new FormattedText(item.TooltipTitle, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfBold, 11.5, primaryText);
        var detailFt = new FormattedText(item.TooltipDetail, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfReg, 11, secondaryText);

        var padX = 10.0;
        var padY = 6.0;
        var boxW = Math.Max(titleFt.Width, detailFt.Width) + padX * 2;
        var boxH = titleFt.Height + detailFt.Height + padY * 2 + 2;

        var boxX = Math.Clamp(anchorX - boxW * 0.5, 4, Math.Max(4, totalW - boxW - 4));
        var boxY = anchorY - boxH - 10;
        if (boxY < 2)
        {
            boxY = Math.Min(Bounds.Height - boxH - 24, anchorY + 12);
        }

        var bg = new SolidColorBrush(IsDarkTheme ? Color.Parse("#F2323232") : Color.Parse("#FAFFFFFF"));
        var stroke = new Pen(new SolidColorBrush(IsDarkTheme ? Color.Parse("#2BFFFFFF") : Color.Parse("#22000000")), 1);
        context.DrawRectangle(bg, stroke, new Rect(boxX, boxY, boxW, boxH), 6, 6);
        context.DrawText(titleFt, new Point(boxX + padX, boxY + padY));
        context.DrawText(detailFt, new Point(boxX + padX, boxY + padY + titleFt.Height + 2));
    }
}
