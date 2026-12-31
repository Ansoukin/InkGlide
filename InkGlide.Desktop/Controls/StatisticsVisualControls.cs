using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace InkGlide.Desktop.Controls;

public sealed record DonutSliceItem(string Label, double Value, Color Color);

/// <summary>
/// 平滑多段环形占比图：以无重叠锐利切缝弧段呈现各类占比，支持悬停任意弧段即时在圆心显示精确百分比与类别名。
/// </summary>
public sealed class SmoothDonutRingControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<DonutSliceItem>> SlicesProperty =
        AvaloniaProperty.Register<SmoothDonutRingControl, IReadOnlyList<DonutSliceItem>>(nameof(Slices), []);

    public static readonly StyledProperty<string> CenterValueTextProperty =
        AvaloniaProperty.Register<SmoothDonutRingControl, string>(nameof(CenterValueText), "0");

    public static readonly StyledProperty<string> CenterSubtitleTextProperty =
        AvaloniaProperty.Register<SmoothDonutRingControl, string>(nameof(CenterSubtitleText), string.Empty);

    public static readonly StyledProperty<IBrush?> TrackBrushProperty =
        AvaloniaProperty.Register<SmoothDonutRingControl, IBrush?>(nameof(TrackBrush));

    public static readonly StyledProperty<IBrush?> PrimaryTextBrushProperty =
        AvaloniaProperty.Register<SmoothDonutRingControl, IBrush?>(nameof(PrimaryTextBrush));

    public static readonly StyledProperty<IBrush?> SecondaryTextBrushProperty =
        AvaloniaProperty.Register<SmoothDonutRingControl, IBrush?>(nameof(SecondaryTextBrush));

    private readonly List<(double StartDeg, double EndDeg, DonutSliceItem Item, double Pct)> _sliceAngles = [];
    private int _hoveredSliceIndex = -1;

    static SmoothDonutRingControl()
    {
        AffectsRender<SmoothDonutRingControl>(
            SlicesProperty,
            CenterValueTextProperty,
            CenterSubtitleTextProperty,
            TrackBrushProperty,
            PrimaryTextBrushProperty,
            SecondaryTextBrushProperty);
    }

    public IReadOnlyList<DonutSliceItem> Slices
    {
        get => GetValue(SlicesProperty);
        set
        {
            _hoveredSliceIndex = -1;
            SetValue(SlicesProperty, value);
        }
    }
    public string CenterValueText { get => GetValue(CenterValueTextProperty); set => SetValue(CenterValueTextProperty, value); }
    public string CenterSubtitleText { get => GetValue(CenterSubtitleTextProperty); set => SetValue(CenterSubtitleTextProperty, value); }
    public IBrush? TrackBrush { get => GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public IBrush? PrimaryTextBrush { get => GetValue(PrimaryTextBrushProperty); set => SetValue(PrimaryTextBrushProperty, value); }
    public IBrush? SecondaryTextBrush { get => GetValue(SecondaryTextBrushProperty); set => SetValue(SecondaryTextBrushProperty, value); }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_sliceAngles.Count == 0)
        {
            UpdateHoveredSlice(-1);
            return;
        }

        var pos = e.GetPosition(this);
        var cx = Bounds.Width * 0.5;
        var cy = Bounds.Height * 0.5;
        var diameter = Math.Min(Bounds.Width, Bounds.Height);
        var dx = pos.X - cx;
        var dy = pos.Y - cy;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        var outerR = diameter * 0.5;
        var innerR = outerR * 0.54;

        if (dist < innerR || dist > outerR + 4)
        {
            UpdateHoveredSlice(-1);
            return;
        }

        // 转为以 12 点方向（-90°）顺时针起算的 [0, 360) 角度
        var deg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        var rel = (deg + 90.0 + 360.0) % 360.0;

        var hit = -1;
        for (var i = 0; i < _sliceAngles.Count; i++)
        {
            var s = _sliceAngles[i].StartDeg + 90.0;
            var en = _sliceAngles[i].EndDeg + 90.0;
            if (rel >= s && rel <= en)
            {
                hit = i;
                break;
            }
        }

        UpdateHoveredSlice(hit);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        UpdateHoveredSlice(-1);
    }

    private void UpdateHoveredSlice(int idx)
    {
        if (idx == _hoveredSliceIndex) return;
        _hoveredSliceIndex = idx;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        _sliceAngles.Clear();

        var w = Bounds.Width;
        var h = Bounds.Height;
        var diameter = Math.Min(w, h);
        if (diameter < 32) return;

        var cx = w * 0.5;
        var cy = h * 0.5;
        var strokeW = Math.Clamp(diameter * 0.105, 7.5, 11.5);
        var radius = diameter * 0.5 - strokeW * 0.5 - 3.0;

        var trackBrush = TrackBrush ?? new SolidColorBrush(Color.Parse("#1F888888"));
        context.DrawEllipse(null, new Pen(trackBrush, strokeW), new Point(cx, cy), radius, radius);

        var nonZero = Slices.Where(s => s.Value > 0.0001).ToList();
        var total = nonZero.Sum(s => s.Value);

        if (total > 0.0001)
        {
            // 采用平切端头 + 2.6° 干净径向间隙，杜绝小扇区圆头互相压盖错位
            var gapDeg = nonZero.Count > 1 ? 2.6 : 0.0;
            var startDeg = -90.0;

            for (var i = 0; i < nonZero.Count; i++)
            {
                var slice = nonZero[i];
                var pct = slice.Value / total * 100.0;
                var rawSweep = (slice.Value / total) * 360.0;
                _sliceAngles.Add((startDeg, startDeg + rawSweep, slice, pct));

                var isHovered = i == _hoveredSliceIndex;
                var activeStrokeW = isHovered ? strokeW + 2.4 : strokeW;

                if (nonZero.Count == 1)
                {
                    context.DrawEllipse(null, new Pen(new SolidColorBrush(slice.Color), activeStrokeW), new Point(cx, cy), radius, radius);
                    break;
                }

                var sweep = Math.Max(1.8, rawSweep - gapDeg);
                var arcStart = startDeg + gapDeg * 0.5;
                var arcEnd = arcStart + sweep;

                var geom = BuildArcGeometry(cx, cy, radius, arcStart, arcEnd);
                context.DrawGeometry(null, new Pen(new SolidColorBrush(slice.Color), activeStrokeW, lineCap: PenLineCap.Flat), geom);
                startDeg += rawSweep;
            }
        }

        var primaryBrush = PrimaryTextBrush ?? Brushes.White;
        var secondaryBrush = SecondaryTextBrush ?? new SolidColorBrush(Color.Parse("#99FFFFFF"));
        var tfBold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var tfReg = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

        string displayValue;
        string displaySub;
        IBrush valueBrush = primaryBrush;

        if (_hoveredSliceIndex >= 0 && _hoveredSliceIndex < _sliceAngles.Count)
        {
            var hovered = _sliceAngles[_hoveredSliceIndex];
            displayValue = $"{Math.Round(hovered.Pct):0}%";
            displaySub = hovered.Item.Label;
            valueBrush = new SolidColorBrush(hovered.Item.Color);
        }
        else
        {
            displayValue = CenterValueText ?? string.Empty;
            displaySub = CenterSubtitleText ?? string.Empty;
        }

        var valSize = Math.Clamp(diameter * 0.195, 13.5, 21.0);
        var subSize = Math.Clamp(diameter * 0.108, 9.5, 11.5);

        var valFt = new FormattedText(displayValue, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfBold, valSize, valueBrush);
        if (string.IsNullOrWhiteSpace(displaySub))
        {
            context.DrawText(valFt, new Point(cx - valFt.Width * 0.5, cy - valFt.Height * 0.5));
            return;
        }

        var subFt = new FormattedText(displaySub, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfReg, subSize, secondaryBrush);
        var totalH = valFt.Height + 1.5 + subFt.Height;
        var topY = cy - totalH * 0.5;
        context.DrawText(valFt, new Point(cx - valFt.Width * 0.5, topY));
        context.DrawText(subFt, new Point(cx - subFt.Width * 0.5, topY + valFt.Height + 1.5));
    }

    private static StreamGeometry BuildArcGeometry(double cx, double cy, double r, double startDeg, double endDeg)
    {
        var startRad = startDeg * Math.PI / 180.0;
        var endRad = endDeg * Math.PI / 180.0;
        var pStart = new Point(cx + r * Math.Cos(startRad), cy + r * Math.Sin(startRad));
        var pEnd = new Point(cx + r * Math.Cos(endRad), cy + r * Math.Sin(endRad));
        var isLargeArc = (endDeg - startDeg) > 180.0;

        var geom = new StreamGeometry();
        using var ctx = geom.Open();
        ctx.BeginFigure(pStart, isFilled: false);
        ctx.ArcTo(pEnd, new Size(r, r), 0, isLargeArc, SweepDirection.Clockwise);
        return geom;
    }
}

public sealed record CalendarHeatmapDay(
    DateOnly Date,
    int ActivityScore,
    string TooltipTitle,
    string TooltipDetail);

/// <summary>
/// 全年 365 天日历热力图控件（按周列 × 星期行排布），悬停任意日期原地浮出当日教学明细。
/// </summary>
public sealed class AnnualCalendarHeatmapControl : Control
{
    public static readonly StyledProperty<int> YearProperty =
        AvaloniaProperty.Register<AnnualCalendarHeatmapControl, int>(nameof(Year), DateTime.Now.Year);

    public static readonly StyledProperty<IReadOnlyList<CalendarHeatmapDay>> DaysProperty =
        AvaloniaProperty.Register<AnnualCalendarHeatmapControl, IReadOnlyList<CalendarHeatmapDay>>(nameof(Days), []);

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<AnnualCalendarHeatmapControl, bool>(nameof(IsDarkTheme));

    private int _hoveredDayIndex = -1;
    private readonly List<(Rect Rect, int DayIndex)> _hitCells = [];

    static AnnualCalendarHeatmapControl()
    {
        AffectsRender<AnnualCalendarHeatmapControl>(YearProperty, DaysProperty, IsDarkThemeProperty);
    }

    public int Year { get => GetValue(YearProperty); set => SetValue(YearProperty, value); }
    public IReadOnlyList<CalendarHeatmapDay> Days
    {
        get => GetValue(DaysProperty);
        set
        {
            _hoveredDayIndex = -1;
            SetValue(DaysProperty, value);
        }
    }
    public bool IsDarkTheme { get => GetValue(IsDarkThemeProperty); set => SetValue(IsDarkThemeProperty, value); }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);
        var hit = -1;
        for (var i = 0; i < _hitCells.Count; i++)
        {
            if (_hitCells[i].Rect.Contains(pos))
            {
                hit = _hitCells[i].DayIndex;
                break;
            }
        }

        if (hit != _hoveredDayIndex)
        {
            _hoveredDayIndex = hit;
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hoveredDayIndex != -1)
        {
            _hoveredDayIndex = -1;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        _hitCells.Clear();

        var w = Bounds.Width;
        var h = Bounds.Height;
        var days = Days;
        if (w < 260 || h < 96 || days.Count == 0) return;

        var dark = IsDarkTheme;
        var axisBrush = new SolidColorBrush(dark ? Color.Parse("#94FFFFFF") : Color.Parse("#FF6B7280"));
        var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

        const double leftLabelW = 24.0;
        const double topLabelH = 18.0;
        const double bottomLegendH = 20.0;
        var gridW = Math.Max(100, w - leftLabelW - 4);
        var gridH = Math.Max(56, h - topLabelH - bottomLegendH);

        // 周一=0 .. 周日=6
        var jan1 = new DateOnly(Year, 1, 1);
        var firstDow = ((int)jan1.DayOfWeek + 6) % 7;
        var totalWeeks = (int)Math.Ceiling((firstDow + days.Count) / 7.0);

        var gap = 3.0;
        var cellByW = (gridW - gap * (totalWeeks - 1)) / totalWeeks;
        var cellByH = (gridH - gap * 6) / 7.0;
        var cellSize = Math.Clamp(Math.Min(cellByW, cellByH), 6.0, 14.0);
        var actualGridW = totalWeeks * cellSize + (totalWeeks - 1) * gap;
        var startX = leftLabelW + Math.Max(0, (gridW - actualGridW) * 0.5);
        var startY = topLabelH;

        // 左侧星期提示（一、三、五）
        (int Row, string Label)[] dowHints = [(0, "一"), (2, "三"), (4, "五")];
        foreach (var hint in dowHints)
        {
            var ft = new FormattedText(hint.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 9.5, axisBrush);
            var ry = startY + hint.Row * (cellSize + gap) + (cellSize - ft.Height) * 0.5;
            context.DrawText(ft, new Point(startX - ft.Width - 6, ry));
        }

        var palette = dark
            ? new[]
            {
                Color.Parse("#FF333333"),
                Color.Parse("#FF14533C"),
                Color.Parse("#FF167954"),
                Color.Parse("#FF1FA872"),
                Color.Parse("#FF34D399")
            }
            : new[]
            {
                Color.Parse("#FFEAEAEA"),
                Color.Parse("#FFBAE6CE"),
                Color.Parse("#FF6EE7B7"),
                Color.Parse("#FF10B981"),
                Color.Parse("#FF047857")
            };

        var positiveScores = days.Where(d => d.ActivityScore > 0).Select(d => d.ActivityScore).OrderBy(x => x).ToList();
        var maxScore = positiveScores.Count > 0 ? positiveScores[^1] : 1;

        var drawnMonths = new HashSet<int>();
        Rect hoveredRect = default;

        for (var i = 0; i < days.Count; i++)
        {
            var item = days[i];
            var offset = firstDow + i;
            var col = offset / 7;
            var row = offset % 7;

            var x = startX + col * (cellSize + gap);
            var y = startY + row * (cellSize + gap);
            var cellRect = new Rect(x, y, cellSize, cellSize);
            _hitCells.Add((cellRect, i));

            if (item.Date.Day <= 7 && drawnMonths.Add(item.Date.Month))
            {
                var mFt = new FormattedText($"{item.Date.Month}月", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 9.5, axisBrush);
                context.DrawText(mFt, new Point(x, 1));
            }

            var level = item.ActivityScore <= 0
                ? 0
                : Math.Clamp((int)Math.Ceiling(item.ActivityScore / (double)maxScore * 4.0), 1, 4);

            var isHovered = i == _hoveredDayIndex;
            var stroke = isHovered
                ? new Pen(new SolidColorBrush(dark ? Colors.White : Color.Parse("#FF18181B")), 1.4)
                : null;
            context.DrawRectangle(new SolidColorBrush(palette[level]), stroke, cellRect, 2.5, 2.5);

            if (isHovered)
            {
                hoveredRect = cellRect;
            }
        }

        // 右下角强度图例（少 □□□□□ 多）
        var legendY = startY + 7 * (cellSize + gap) + 4;
        var moreFt = new FormattedText("多", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 9.5, axisBrush);
        var lessFt = new FormattedText("少", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 9.5, axisBrush);
        var rx = startX + actualGridW - moreFt.Width;
        context.DrawText(moreFt, new Point(rx, legendY));
        rx -= 5;
        for (var lv = palette.Length - 1; lv >= 0; lv--)
        {
            rx -= 10;
            context.DrawRectangle(new SolidColorBrush(palette[lv]), null, new Rect(rx, legendY + 1.5, 9, 9), 2, 2);
            rx -= 3;
        }
        context.DrawText(lessFt, new Point(rx - lessFt.Width - 2, legendY));

        if (_hoveredDayIndex >= 0 && _hoveredDayIndex < days.Count)
        {
            DrawTooltip(context, days[_hoveredDayIndex], hoveredRect.Center.X, hoveredRect.Top, w, h, dark);
        }
    }

    private static void DrawTooltip(DrawingContext context, CalendarHeatmapDay day, double anchorX, double anchorY, double totalW, double totalH, bool dark)
    {
        var tfBold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var tfReg = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);
        var fg1 = new SolidColorBrush(dark ? Color.Parse("#FFF4F4F4") : Color.Parse("#FF18181B"));
        var fg2 = new SolidColorBrush(dark ? Color.Parse("#B8FFFFFF") : Color.Parse("#FF5F6368"));

        var titleFt = new FormattedText(day.TooltipTitle, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfBold, 11, fg1);
        var detailFt = new FormattedText(day.TooltipDetail, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfReg, 10.5, fg2);

        var padX = 9.0;
        var padY = 5.5;
        var boxW = Math.Max(titleFt.Width, detailFt.Width) + padX * 2;
        var boxH = titleFt.Height + detailFt.Height + padY * 2 + 2;
        var boxX = Math.Clamp(anchorX - boxW * 0.5, 4, Math.Max(4, totalW - boxW - 4));
        var boxY = anchorY - boxH - 8;
        if (boxY < 2) boxY = Math.Min(totalH - boxH - 2, anchorY + 16);

        var bg = new SolidColorBrush(dark ? Color.Parse("#F2323232") : Color.Parse("#FAFFFFFF"));
        var border = new Pen(new SolidColorBrush(dark ? Color.Parse("#2BFFFFFF") : Color.Parse("#22000000")), 1);
        context.DrawRectangle(bg, border, new Rect(boxX, boxY, boxW, boxH), 6, 6);
        context.DrawText(titleFt, new Point(boxX + padX, boxY + padY));
        context.DrawText(detailFt, new Point(boxX + padX, boxY + padY + titleFt.Height + 2));
    }
}

/// <summary>
/// 24 小时授课作息柱状条控件，呈现全天授课高峰分布与悬停明细。
/// </summary>
public sealed class HourlyRhythmBarControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<int>> HourlyScoresProperty =
        AvaloniaProperty.Register<HourlyRhythmBarControl, IReadOnlyList<int>>(nameof(HourlyScores), []);

    public static readonly StyledProperty<IReadOnlyList<string>> HourlyDetailsProperty =
        AvaloniaProperty.Register<HourlyRhythmBarControl, IReadOnlyList<string>>(nameof(HourlyDetails), []);

    public static readonly StyledProperty<Color> BarColorProperty =
        AvaloniaProperty.Register<HourlyRhythmBarControl, Color>(nameof(BarColor), Color.Parse("#FF38BDF8"));

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<HourlyRhythmBarControl, bool>(nameof(IsDarkTheme));

    private int _hoveredHour = -1;

    static HourlyRhythmBarControl()
    {
        AffectsRender<HourlyRhythmBarControl>(HourlyScoresProperty, HourlyDetailsProperty, BarColorProperty, IsDarkThemeProperty);
    }

    public IReadOnlyList<int> HourlyScores { get => GetValue(HourlyScoresProperty); set => SetValue(HourlyScoresProperty, value); }
    public IReadOnlyList<string> HourlyDetails { get => GetValue(HourlyDetailsProperty); set => SetValue(HourlyDetailsProperty, value); }
    public Color BarColor { get => GetValue(BarColorProperty); set => SetValue(BarColorProperty, value); }
    public bool IsDarkTheme { get => GetValue(IsDarkThemeProperty); set => SetValue(IsDarkThemeProperty, value); }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Bounds.Width < 40) return;
        var idx = Math.Clamp((int)(e.GetPosition(this).X / (Bounds.Width / 24.0)), 0, 23);
        if (idx != _hoveredHour)
        {
            _hoveredHour = idx;
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_hoveredHour != -1)
        {
            _hoveredHour = -1;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        var scores = HourlyScores;
        if (w < 120 || h < 54 || scores.Count < 24) return;

        var dark = IsDarkTheme;
        var slotW = w / 24.0;
        var barW = Math.Clamp(slotW * 0.54, 6, 18);
        const double topPad = 8.0;
        const double axisH = 18.0;
        var plotBottom = h - axisH;
        var plotH = Math.Max(20, plotBottom - topPad);
        var maxVal = Math.Max(1, scores.Max());

        var emptyBrush = new SolidColorBrush(dark ? Color.Parse("#1FFFFFFF") : Color.Parse("#16000000"));
        var axisBrush = new SolidColorBrush(dark ? Color.Parse("#94FFFFFF") : Color.Parse("#FF6B7280"));
        var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

        double hoveredX = -1;
        double hoveredY = topPad;

        for (var hr = 0; hr < 24; hr++)
        {
            var cx = slotW * (hr + 0.5);
            var isHov = hr == _hoveredHour;
            var val = Math.Max(0, scores[hr]);

            if (val <= 0)
            {
                context.DrawRectangle(emptyBrush, null, new Rect(cx - barW * 0.5, plotBottom - 3, barW, 3), 1.5, 1.5);
            }
            else
            {
                var bh = Math.Max(6, (val / (double)maxVal) * plotH);
                var alpha = isHov ? (byte)0xFF : (byte)Math.Clamp(120 + (int)(135.0 * val / maxVal), 120, 255);
                var brush = new SolidColorBrush(Color.FromArgb(alpha, BarColor.R, BarColor.G, BarColor.B));
                var r = Math.Min(4.0, barW * 0.4);
                context.DrawRectangle(brush, null, new Rect(cx - barW * 0.5, plotBottom - bh, barW, bh), r, r);
                if (isHov) hoveredY = plotBottom - bh;
            }

            if (isHov) hoveredX = cx;

            if (hr % 4 == 0 || hr == 23)
            {
                var ft = new FormattedText($"{hr:00}", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 10, isHov ? new SolidColorBrush(BarColor) : axisBrush);
                var lx = Math.Clamp(cx - ft.Width * 0.5, 0, Math.Max(0, w - ft.Width));
                context.DrawText(ft, new Point(lx, plotBottom + 3));
            }
        }

        if (_hoveredHour >= 0 && _hoveredHour < 24 && hoveredX >= 0)
        {
            var detail = _hoveredHour < HourlyDetails.Count ? HourlyDetails[_hoveredHour] : $"活跃度 {scores[_hoveredHour]}";
            var tfBold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
            var fg1 = new SolidColorBrush(dark ? Color.Parse("#FFF4F4F4") : Color.Parse("#FF18181B"));
            var fg2 = new SolidColorBrush(dark ? Color.Parse("#B8FFFFFF") : Color.Parse("#FF5F6368"));
            var tFt = new FormattedText($"{_hoveredHour:00}:00 — {_hoveredHour:00}:59", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfBold, 11, fg1);
            var dFt = new FormattedText(detail, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 10.5, fg2);

            var boxW = Math.Max(tFt.Width, dFt.Width) + 18;
            var boxH = tFt.Height + dFt.Height + 13;
            var boxX = Math.Clamp(hoveredX - boxW * 0.5, 4, Math.Max(4, w - boxW - 4));
            var boxY = Math.Max(2, hoveredY - boxH - 8);

            var bg = new SolidColorBrush(dark ? Color.Parse("#F2323232") : Color.Parse("#FAFFFFFF"));
            var border = new Pen(new SolidColorBrush(dark ? Color.Parse("#2BFFFFFF") : Color.Parse("#22000000")), 1);
            context.DrawRectangle(bg, border, new Rect(boxX, boxY, boxW, boxH), 6, 6);
            context.DrawText(tFt, new Point(boxX + 9, boxY + 5));
            context.DrawText(dFt, new Point(boxX + 9, boxY + 7 + tFt.Height));
        }
    }
}

/// <summary>
/// 年度回顾横幅与封面背景视觉层：以超大裁切年份水印字标、丝带曲线与柔和双色光晕营造层次张力。
/// </summary>
public sealed class AnnualReviewBackdropControl : Control
{
    public static readonly StyledProperty<string> WatermarkTextProperty =
        AvaloniaProperty.Register<AnnualReviewBackdropControl, string>(nameof(WatermarkText), string.Empty);

    public static readonly StyledProperty<Color> PrimaryAccentProperty =
        AvaloniaProperty.Register<AnnualReviewBackdropControl, Color>(nameof(PrimaryAccent), Color.Parse("#FF38BDF8"));

    public static readonly StyledProperty<Color> SecondaryAccentProperty =
        AvaloniaProperty.Register<AnnualReviewBackdropControl, Color>(nameof(SecondaryAccent), Color.Parse("#FFF59E0B"));

    public static readonly StyledProperty<bool> IsCompactRibbonProperty =
        AvaloniaProperty.Register<AnnualReviewBackdropControl, bool>(nameof(IsCompactRibbon));

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<AnnualReviewBackdropControl, bool>(nameof(IsDarkTheme));

    static AnnualReviewBackdropControl()
    {
        AffectsRender<AnnualReviewBackdropControl>(
            WatermarkTextProperty,
            PrimaryAccentProperty,
            SecondaryAccentProperty,
            IsCompactRibbonProperty,
            IsDarkThemeProperty);
    }

    public string WatermarkText { get => GetValue(WatermarkTextProperty); set => SetValue(WatermarkTextProperty, value); }
    public Color PrimaryAccent { get => GetValue(PrimaryAccentProperty); set => SetValue(PrimaryAccentProperty, value); }
    public Color SecondaryAccent { get => GetValue(SecondaryAccentProperty); set => SetValue(SecondaryAccentProperty, value); }
    public bool IsCompactRibbon { get => GetValue(IsCompactRibbonProperty); set => SetValue(IsCompactRibbonProperty, value); }
    public bool IsDarkTheme { get => GetValue(IsDarkThemeProperty); set => SetValue(IsDarkThemeProperty, value); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 120 || h < 48) return;

        var dark = IsDarkTheme;
        var rect = new Rect(0, 0, w, h);
        var clip = new RectangleGeometry(rect, 8, 8);
        var p = PrimaryAccent;
        var s = SecondaryAccent;

        using (context.PushGeometryClip(clip))
        {
            var baseBg = dark ? Color.Parse("#FF2B2B2B") : Color.Parse("#FFFFFFFF");
            context.FillRectangle(new SolidColorBrush(baseBg), rect);

            // 克制的中性 Fluent 建筑感单弧线与超大年份字标水印，避免喧宾夺主的顶部光带与霓虹晕染
            var subtleLineColor = dark ? Color.Parse("#14FFFFFF") : Color.Parse("#12000000");
            var arc1 = new StreamGeometry();
            using (var ctx = arc1.Open())
            {
                ctx.BeginFigure(new Point(w * 0.48, h + 14), false);
                ctx.CubicBezierTo(new Point(w * 0.66, h * 0.24), new Point(w * 0.84, h * 0.72), new Point(w + 16, -8));
            }
            context.DrawGeometry(null, new Pen(new SolidColorBrush(subtleLineColor), 1.0), arc1);

            if (!string.IsNullOrWhiteSpace(WatermarkText))
            {
                var fontSize = IsCompactRibbon ? Math.Clamp(h * 0.88, 44, 68) : Math.Clamp(h * 0.84, 70, 112);
                var wmBrush = new SolidColorBrush(dark ? Color.Parse("#10FFFFFF") : Color.Parse("#0B000000"));
                var wmTf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
                var wmFt = new FormattedText(WatermarkText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, wmTf, fontSize, wmBrush);
                var wx = w - wmFt.Width - (IsCompactRibbon ? 132 : 168);
                var wy = (h - wmFt.Height) * 0.5 + (IsCompactRibbon ? 2 : 5);
                context.DrawText(wmFt, new Point(Math.Max(w * 0.42, wx), wy));
            }
        }
    }
}

/// <summary>
/// 220° 平滑开放式性能弧形仪表：以饱满连续弧轨呈现画布实时/平均帧率与硬件流畅余量。
/// </summary>
public sealed class PerformanceArcGaugeControl : Control
{
    public static readonly StyledProperty<double> RatioProperty =
        AvaloniaProperty.Register<PerformanceArcGaugeControl, double>(nameof(Ratio), 0.0);

    public static readonly StyledProperty<string> PrimaryValueTextProperty =
        AvaloniaProperty.Register<PerformanceArcGaugeControl, string>(nameof(PrimaryValueText), "--");

    public static readonly StyledProperty<string> UnitTextProperty =
        AvaloniaProperty.Register<PerformanceArcGaugeControl, string>(nameof(UnitText), "FPS");

    public static readonly StyledProperty<string> BottomCaptionTextProperty =
        AvaloniaProperty.Register<PerformanceArcGaugeControl, string>(nameof(BottomCaptionText), "待采样");

    public static readonly StyledProperty<Color> AccentColorProperty =
        AvaloniaProperty.Register<PerformanceArcGaugeControl, Color>(nameof(AccentColor), Color.Parse("#FF34D399"));

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<PerformanceArcGaugeControl, bool>(nameof(IsDarkTheme));

    static PerformanceArcGaugeControl()
    {
        AffectsRender<PerformanceArcGaugeControl>(
            RatioProperty,
            PrimaryValueTextProperty,
            UnitTextProperty,
            BottomCaptionTextProperty,
            AccentColorProperty,
            IsDarkThemeProperty);
    }

    public double Ratio { get => GetValue(RatioProperty); set => SetValue(RatioProperty, Math.Clamp(value, 0, 1)); }
    public string PrimaryValueText { get => GetValue(PrimaryValueTextProperty); set => SetValue(PrimaryValueTextProperty, value); }
    public string UnitText { get => GetValue(UnitTextProperty); set => SetValue(UnitTextProperty, value); }
    public string BottomCaptionText { get => GetValue(BottomCaptionTextProperty); set => SetValue(BottomCaptionTextProperty, value); }
    public Color AccentColor { get => GetValue(AccentColorProperty); set => SetValue(AccentColorProperty, value); }
    public bool IsDarkTheme { get => GetValue(IsDarkThemeProperty); set => SetValue(IsDarkThemeProperty, value); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        var size = Math.Min(w, h);
        if (size < 64) return;

        var dark = IsDarkTheme;
        var cx = w * 0.5;
        var cy = h * 0.54;
        var strokeW = Math.Clamp(size * 0.088, 7.5, 11.0);
        var radius = size * 0.44 - strokeW * 0.5;

        const double startDeg = 160.0;
        const double totalSweep = 220.0;

        // 柔和底轨
        var trackGeom = BuildArc(cx, cy, radius, startDeg, startDeg + totalSweep);
        var trackColor = dark ? Color.Parse("#24FFFFFF") : Color.Parse("#18000000");
        context.DrawGeometry(null, new Pen(new SolidColorBrush(trackColor), strokeW, lineCap: PenLineCap.Round), trackGeom);

        var clamped = Math.Clamp(Ratio, 0.0, 1.0);
        if (clamped > 0.005)
        {
            var endDeg = startDeg + Math.Max(4.0, totalSweep * clamped);
            var activeGeom = BuildArc(cx, cy, radius, startDeg, endDeg);
            context.DrawGeometry(null, new Pen(new SolidColorBrush(AccentColor), strokeW, lineCap: PenLineCap.Round), activeGeom);
        }

        // 中央大字读数 + 单位 + 底部流畅状态标签
        var fg1 = new SolidColorBrush(dark ? Color.Parse("#FFF6F6F6") : Color.Parse("#FF18181B"));
        var fg2 = new SolidColorBrush(dark ? Color.Parse("#A6FFFFFF") : Color.Parse("#FF5F6368"));
        var tfBold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        var tfMed = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);

        var valFt = new FormattedText(PrimaryValueText ?? "--", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfBold, Math.Clamp(size * 0.23, 18, 28), fg1);
        var unitFt = new FormattedText(UnitText ?? string.Empty, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfMed, Math.Clamp(size * 0.095, 10, 12), fg2);
        var capFt = new FormattedText(BottomCaptionText ?? string.Empty, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfMed, Math.Clamp(size * 0.092, 10, 11.5), new SolidColorBrush(AccentColor));

        var valY = cy - valFt.Height * 0.62;
        context.DrawText(valFt, new Point(cx - valFt.Width * 0.5, valY));
        context.DrawText(unitFt, new Point(cx - unitFt.Width * 0.5, valY + valFt.Height - 2));
        context.DrawText(capFt, new Point(cx - capFt.Width * 0.5, cy + radius * 0.56));
    }

    private static StreamGeometry BuildArc(double cx, double cy, double r, double startDeg, double endDeg)
    {
        var sRad = startDeg * Math.PI / 180.0;
        var eRad = endDeg * Math.PI / 180.0;
        var p1 = new Point(cx + r * Math.Cos(sRad), cy + r * Math.Sin(sRad));
        var p2 = new Point(cx + r * Math.Cos(eRad), cy + r * Math.Sin(eRad));
        var largeArc = (endDeg - startDeg) > 180.0;

        var geom = new StreamGeometry();
        using var ctx = geom.Open();
        ctx.BeginFigure(p1, isFilled: false);
        ctx.ArcTo(p2, new Size(r, r), 0, largeArc, SweepDirection.Clockwise);
        return geom;
    }
}

/// <summary>
/// 几何六角荣誉勋章控件：为课堂成就系统提供具备金属/语义层次的独立徽章形态。
/// </summary>
public sealed class AchievementMedalControl : Control
{
    public static readonly StyledProperty<string> IconGlyphProperty =
        AvaloniaProperty.Register<AchievementMedalControl, string>(nameof(IconGlyph), string.Empty);

    public static readonly StyledProperty<Color> AccentColorProperty =
        AvaloniaProperty.Register<AchievementMedalControl, Color>(nameof(AccentColor), Color.Parse("#FF38BDF8"));

    public static readonly StyledProperty<bool> IsUnlockedProperty =
        AvaloniaProperty.Register<AchievementMedalControl, bool>(nameof(IsUnlocked));

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<AchievementMedalControl, bool>(nameof(IsDarkTheme));

    static AchievementMedalControl()
    {
        AffectsRender<AchievementMedalControl>(IconGlyphProperty, AccentColorProperty, IsUnlockedProperty, IsDarkThemeProperty);
    }

    public string IconGlyph { get => GetValue(IconGlyphProperty); set => SetValue(IconGlyphProperty, value); }
    public Color AccentColor { get => GetValue(AccentColorProperty); set => SetValue(AccentColorProperty, value); }
    public bool IsUnlocked { get => GetValue(IsUnlockedProperty); set => SetValue(IsUnlockedProperty, value); }
    public bool IsDarkTheme { get => GetValue(IsDarkThemeProperty); set => SetValue(IsDarkThemeProperty, value); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size < 24) return;

        var cx = Bounds.Width * 0.5;
        var cy = Bounds.Height * 0.5;
        var outerR = size * 0.47;
        var innerR = size * 0.39;
        var dark = IsDarkTheme;

        var hexOuter = BuildHexagon(cx, cy, outerR);
        var hexInner = BuildHexagon(cx, cy, innerR);

        if (IsUnlocked)
        {
            var c = AccentColor;
            var outerGrad = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(dark ? (byte)0x55 : (byte)0x38, c.R, c.G, c.B), 0),
                    new GradientStop(Color.FromArgb(dark ? (byte)0x20 : (byte)0x14, c.R, c.G, c.B), 1)
                }
            };
            var rimGrad = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0xE8, c.R, c.G, c.B), 0),
                    new GradientStop(Color.FromArgb(0x55, c.R, c.G, c.B), 1)
                }
            };
            context.DrawGeometry(outerGrad, new Pen(rimGrad, 1.5), hexOuter);
            context.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x36, c.R, c.G, c.B)), 0.9), hexInner);
        }
        else
        {
            var lockedFill = new SolidColorBrush(dark ? Color.Parse("#18FFFFFF") : Color.Parse("#10000000"));
            var lockedStroke = new Pen(new SolidColorBrush(dark ? Color.Parse("#24FFFFFF") : Color.Parse("#1A000000")), 1.1, new DashStyle([2.5, 2.5], 0));
            context.DrawGeometry(lockedFill, lockedStroke, hexOuter);
        }

        if (!string.IsNullOrEmpty(IconGlyph))
        {
            var iconFg = IsUnlocked
                ? new SolidColorBrush(AccentColor)
                : new SolidColorBrush(dark ? Color.Parse("#55FFFFFF") : Color.Parse("#55000000"));
            var tf = new Typeface(ClassIsland.Suite.Ui.SuiteUiResources.FluentIconsFontFamily);
            var ft = new FormattedText(IconGlyph, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, size * 0.42, iconFg);
            context.DrawText(ft, new Point(cx - ft.Width * 0.5, cy - ft.Height * 0.5));
        }
    }

    private static StreamGeometry BuildHexagon(double cx, double cy, double r)
    {
        var geom = new StreamGeometry();
        using var ctx = geom.Open();
        for (var i = 0; i < 6; i++)
        {
            var angle = (-90.0 + i * 60.0) * Math.PI / 180.0;
            var pt = new Point(cx + r * Math.Cos(angle), cy + r * Math.Sin(angle));
            if (i == 0) ctx.BeginFigure(pt, isFilled: true);
            else ctx.LineTo(pt);
        }
        ctx.EndFigure(true);
        return geom;
    }
}

