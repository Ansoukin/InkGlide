using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using InkGlide.Core.Models;

namespace InkGlide.Desktop.Controls;

/// <summary>
/// 自由白板默认外观实时预览画布。
/// </summary>
public sealed class WhiteboardAppearancePreviewControl : Control
{
    public static readonly StyledProperty<WhiteboardBackgroundPreset> BackgroundPresetProperty =
        AvaloniaProperty.Register<WhiteboardAppearancePreviewControl, WhiteboardBackgroundPreset>(
            nameof(BackgroundPreset), WhiteboardBackgroundPreset.ClassicChalkGreen);

    public static readonly StyledProperty<WhiteboardGridPreset> GridPresetProperty =
        AvaloniaProperty.Register<WhiteboardAppearancePreviewControl, WhiteboardGridPreset>(
            nameof(GridPreset), WhiteboardGridPreset.None);

    public static readonly StyledProperty<bool> ShowClockProperty =
        AvaloniaProperty.Register<WhiteboardAppearancePreviewControl, bool>(nameof(ShowClock));

    public static readonly StyledProperty<bool> ShowQuoteProperty =
        AvaloniaProperty.Register<WhiteboardAppearancePreviewControl, bool>(nameof(ShowQuote));

    static WhiteboardAppearancePreviewControl()
    {
        AffectsRender<WhiteboardAppearancePreviewControl>(
            BackgroundPresetProperty,
            GridPresetProperty,
            ShowClockProperty,
            ShowQuoteProperty);
    }

    public WhiteboardBackgroundPreset BackgroundPreset
    {
        get => GetValue(BackgroundPresetProperty);
        set => SetValue(BackgroundPresetProperty, value);
    }

    public WhiteboardGridPreset GridPreset
    {
        get => GetValue(GridPresetProperty);
        set => SetValue(GridPresetProperty, value);
    }

    public bool ShowClock
    {
        get => GetValue(ShowClockProperty);
        set => SetValue(ShowClockProperty, value);
    }

    public bool ShowQuote
    {
        get => GetValue(ShowQuoteProperty);
        set => SetValue(ShowQuoteProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 60 || h < 40) return;

        var (bgTop, bgBottom, isDarkBoard) = BackgroundPreset switch
        {
            WhiteboardBackgroundPreset.PureWhite => (Color.Parse("#FFFFFFFF"), Color.Parse("#FFF8F8F8"), false),
            WhiteboardBackgroundPreset.WarmEyeCare => (Color.Parse("#FFF7F1E3"), Color.Parse("#FFF1E7D2"), false),
            WhiteboardBackgroundPreset.DeepDark => (Color.Parse("#FF1C1C1C"), Color.Parse("#FF151515"), true),
            _ => (Color.Parse("#FF234B3D"), Color.Parse("#FF1B3B30"), true)
        };

        var rect = new Rect(0, 0, w, h);
        var clipGeom = new RectangleGeometry(rect, 10, 10);
        using (context.PushGeometryClip(clipGeom))
        {
            var bgBrush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(bgTop, 0),
                    new GradientStop(bgBottom, 1)
                }
            };
            context.FillRectangle(bgBrush, rect);
            DrawGridPattern(context, w, h, isDarkBoard);
            DrawAuthenticClassroomSketch(context, w, h, isDarkBoard);
            DrawCornerOverlays(context, w, h, isDarkBoard);
            DrawMiniWhiteboardControls(context, w, h, isDarkBoard);
        }

        var frameBrush = new SolidColorBrush(isDarkBoard ? Color.Parse("#24FFFFFF") : Color.Parse("#1F000000"));
        context.DrawRectangle(null, new Pen(frameBrush, 1), rect.Deflate(0.5), 10, 10);
    }

    private void DrawGridPattern(DrawingContext context, double w, double h, bool isDark)
    {
        var lineColor = isDark ? Color.Parse("#22FFFFFF") : Color.Parse("#1E000000");
        var pen = new Pen(new SolidColorBrush(lineColor), 1);

        switch (GridPreset)
        {
            case WhiteboardGridPreset.Dots:
                var dotBrush = new SolidColorBrush(isDark ? Color.Parse("#38FFFFFF") : Color.Parse("#2E000000"));
                for (var y = 20.0; y < h - 12; y += 20)
                {
                    for (var x = 20.0; x < w - 12; x += 20)
                    {
                        context.DrawEllipse(dotBrush, null, new Point(x, y), 1.15, 1.15);
                    }
                }
                break;

            case WhiteboardGridPreset.Grid:
                for (var x = 24.0; x < w; x += 24)
                {
                    context.DrawLine(pen, new Point(x, 0), new Point(x, h));
                }
                for (var y = 24.0; y < h; y += 24)
                {
                    context.DrawLine(pen, new Point(0, y), new Point(w, y));
                }
                break;

            case WhiteboardGridPreset.EnglishFourLine:
                var basePen = new Pen(new SolidColorBrush(isDark ? Color.Parse("#4CF87171") : Color.Parse("#4CDC2626")), 1);
                var dashPen = new Pen(new SolidColorBrush(lineColor), 0.9, new DashStyle([3, 3], 0));
                for (var top = 34.0; top + 34 < h - 30; top += 50)
                {
                    context.DrawLine(pen, new Point(18, top), new Point(w - 18, top));
                    context.DrawLine(dashPen, new Point(18, top + 11), new Point(w - 18, top + 11));
                    context.DrawLine(basePen, new Point(18, top + 22), new Point(w - 18, top + 22));
                    context.DrawLine(pen, new Point(18, top + 33), new Point(w - 18, top + 33));
                }
                break;

            case WhiteboardGridPreset.TianZiGe:
                var boxSize = 46.0;
                var gap = 10.0;
                var innerDash = new Pen(new SolidColorBrush(isDark ? Color.Parse("#1EFFFFFF") : Color.Parse("#1A000000")), 0.85, new DashStyle([2.5, 2.5], 0));
                for (var y = 32.0; y + boxSize < h - 34; y += boxSize + gap)
                {
                    for (var x = 28.0; x + boxSize < w - 24; x += boxSize + gap)
                    {
                        var cell = new Rect(x, y, boxSize, boxSize);
                        context.DrawRectangle(null, pen, cell);
                        context.DrawLine(innerDash, new Point(x, y + boxSize * 0.5), new Point(x + boxSize, y + boxSize * 0.5));
                        context.DrawLine(innerDash, new Point(x + boxSize * 0.5, y), new Point(x + boxSize * 0.5, y + boxSize));
                    }
                }
                break;
        }
    }

    private static void DrawAuthenticClassroomSketch(DrawingContext context, double w, double h, bool isDark)
    {
        var primaryInk = new SolidColorBrush(isDark ? Color.Parse("#E6F8FAFC") : Color.Parse("#DE1F2937"));
        var subtleInk = new SolidColorBrush(isDark ? Color.Parse("#80FFFFFF") : Color.Parse("#661F2937"));
        var warmAccent = new SolidColorBrush(isDark ? Color.Parse("#E0FBBF24") : Color.Parse("#D90078D4"));
        var axisPen = new Pen(subtleInk, 1.2, lineCap: PenLineCap.Round);

        // 左侧：简洁直角坐标系与抛物线示意
        var originX = w * 0.27;
        var originY = h * 0.62;
        var axisLeft = w * 0.11;
        var axisRight = w * 0.45;
        var axisTop = h * 0.26;
        var axisBottom = h * 0.74;

        context.DrawLine(axisPen, new Point(axisLeft, originY), new Point(axisRight, originY));
        context.DrawLine(axisPen, new Point(originX, axisBottom), new Point(originX, axisTop));
        context.DrawLine(axisPen, new Point(axisRight - 5, originY - 3), new Point(axisRight, originY));
        context.DrawLine(axisPen, new Point(axisRight - 5, originY + 3), new Point(axisRight, originY));
        context.DrawLine(axisPen, new Point(originX - 3, axisTop + 5), new Point(originX, axisTop));
        context.DrawLine(axisPen, new Point(originX + 3, axisTop + 5), new Point(originX, axisTop));

        var parabola = new StreamGeometry();
        using (var ctx = parabola.Open())
        {
            ctx.BeginFigure(new Point(originX - w * 0.11, h * 0.30), isFilled: false);
            ctx.QuadraticBezierTo(new Point(originX, h * 0.88), new Point(originX + w * 0.11, h * 0.30));
        }
        context.DrawGeometry(null, new Pen(primaryInk, 2.2, lineCap: PenLineCap.Round), parabola);

        var formulaTf = new Typeface(FontFamily.Default, FontStyle.Italic, FontWeight.Medium);
        var formulaFt = new FormattedText("y = ax² + bx + c", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, formulaTf, 13, primaryInk);
        context.DrawText(formulaFt, new Point(w * 0.56, h * 0.30));

        // 右侧：辅助标注圆与切线几何示意
        var center = new Point(w * 0.72, h * 0.56);
        var r = Math.Min(w, h) * 0.15;
        context.DrawEllipse(null, new Pen(warmAccent, 1.9), center, r, r);
        context.DrawEllipse(warmAccent, null, center, 2.2, 2.2);
        var dashPen = new Pen(subtleInk, 1.1, new DashStyle([3, 3], 0));
        context.DrawLine(dashPen, center, new Point(center.X + r * 0.82, center.Y - r * 0.57));
    }

    private void DrawCornerOverlays(DrawingContext context, double w, double h, bool isDark)
    {
        var textBrush = new SolidColorBrush(isDark ? Color.Parse("#B0FFFFFF") : Color.Parse("#8C1E293B"));
        var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Medium);

        if (ShowClock)
        {
            var now = DateTime.Now;
            var clockFt = new FormattedText(
                $"{now:HH:mm}  {now:M月d日}",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                tf,
                12,
                textBrush);
            context.DrawText(clockFt, new Point(16, 12));
        }

        if (ShowQuote)
        {
            var quoteFt = new FormattedText(
                "学而不思则罔，思而不学则殆",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                tf,
                11.5,
                textBrush);
            context.DrawText(quoteFt, new Point(w - quoteFt.Width - 16, 12));
        }
    }

    private static void DrawMiniWhiteboardControls(DrawingContext context, double w, double h, bool isDark)
    {
        var barBg = new SolidColorBrush(isDark ? Color.Parse("#D8262626") : Color.Parse("#F0FFFFFF"));
        var barStroke = new Pen(new SolidColorBrush(isDark ? Color.Parse("#24FFFFFF") : Color.Parse("#1F000000")), 1);
        var dotBrush = new SolidColorBrush(isDark ? Color.Parse("#A6FFFFFF") : Color.Parse("#80222222"));
        var activeBrush = new SolidColorBrush(Color.Parse("#FF0078D4"));

        // 左下角退出胶囊 + 底部居中主栏 + 右下角翻页胶囊，还原真实白板布局
        context.DrawRectangle(barBg, barStroke, new Rect(14, h - 30, 36, 18), 6, 6);
        context.DrawEllipse(dotBrush, null, new Point(32, h - 21), 2.4, 2.4);

        var barW = Math.Min(164, w * 0.36);
        var barRect = new Rect((w - barW) * 0.5, h - 31, barW, 20);
        context.DrawRectangle(barBg, barStroke, barRect, 8, 8);
        var count = 6;
        var spacing = (barW - 26) / (count - 1);
        for (var i = 0; i < count; i++)
        {
            var cx = barRect.Left + 13 + i * spacing;
            context.DrawEllipse(i == 1 ? activeBrush : dotBrush, null, new Point(cx, barRect.Center.Y), i == 1 ? 3.2 : 2.2, i == 1 ? 3.2 : 2.2);
        }

        context.DrawRectangle(barBg, barStroke, new Rect(w - 64, h - 30, 50, 18), 6, 6);
        var pageFt = new FormattedText("1 / 3", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default), 9.5, dotBrush);
        context.DrawText(pageFt, new Point(w - 39 - pageFt.Width * 0.5, h - 21 - pageFt.Height * 0.5));
    }
}

/// <summary>
/// PPT 四方位翻页条实时示意图。
/// </summary>
public sealed class PptFlipBarsPreviewControl : Control
{
    public static readonly StyledProperty<bool> ShowLeftBottomProperty =
        AvaloniaProperty.Register<PptFlipBarsPreviewControl, bool>(nameof(ShowLeftBottom), true);
    public static readonly StyledProperty<bool> ShowRightBottomProperty =
        AvaloniaProperty.Register<PptFlipBarsPreviewControl, bool>(nameof(ShowRightBottom), true);
    public static readonly StyledProperty<bool> ShowLeftSideProperty =
        AvaloniaProperty.Register<PptFlipBarsPreviewControl, bool>(nameof(ShowLeftSide), true);
    public static readonly StyledProperty<bool> ShowRightSideProperty =
        AvaloniaProperty.Register<PptFlipBarsPreviewControl, bool>(nameof(ShowRightSide), true);
    public static readonly StyledProperty<bool> ShowPageNumberProperty =
        AvaloniaProperty.Register<PptFlipBarsPreviewControl, bool>(nameof(ShowPageNumber), true);
    public static readonly StyledProperty<bool> DarkCardBackgroundProperty =
        AvaloniaProperty.Register<PptFlipBarsPreviewControl, bool>(nameof(DarkCardBackground));
    public static readonly StyledProperty<double> BarOpacityProperty =
        AvaloniaProperty.Register<PptFlipBarsPreviewControl, double>(nameof(BarOpacity), 0.85);
    public static readonly StyledProperty<bool> IsAppDarkThemeProperty =
        AvaloniaProperty.Register<PptFlipBarsPreviewControl, bool>(nameof(IsAppDarkTheme));

    static PptFlipBarsPreviewControl()
    {
        AffectsRender<PptFlipBarsPreviewControl>(
            ShowLeftBottomProperty,
            ShowRightBottomProperty,
            ShowLeftSideProperty,
            ShowRightSideProperty,
            ShowPageNumberProperty,
            DarkCardBackgroundProperty,
            BarOpacityProperty,
            IsAppDarkThemeProperty);
    }

    public bool ShowLeftBottom { get => GetValue(ShowLeftBottomProperty); set => SetValue(ShowLeftBottomProperty, value); }
    public bool ShowRightBottom { get => GetValue(ShowRightBottomProperty); set => SetValue(ShowRightBottomProperty, value); }
    public bool ShowLeftSide { get => GetValue(ShowLeftSideProperty); set => SetValue(ShowLeftSideProperty, value); }
    public bool ShowRightSide { get => GetValue(ShowRightSideProperty); set => SetValue(ShowRightSideProperty, value); }
    public bool ShowPageNumber { get => GetValue(ShowPageNumberProperty); set => SetValue(ShowPageNumberProperty, value); }
    public bool DarkCardBackground { get => GetValue(DarkCardBackgroundProperty); set => SetValue(DarkCardBackgroundProperty, value); }
    public double BarOpacity { get => GetValue(BarOpacityProperty); set => SetValue(BarOpacityProperty, value); }
    public bool IsAppDarkTheme { get => GetValue(IsAppDarkThemeProperty); set => SetValue(IsAppDarkThemeProperty, value); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 60 || h < 40) return;

        var slideBg = new SolidColorBrush(IsAppDarkTheme ? Color.Parse("#FF1A1A1A") : Color.Parse("#FFFFFFFF"));
        var stroke = new SolidColorBrush(IsAppDarkTheme ? Color.Parse("#22FFFFFF") : Color.Parse("#1A000000"));
        var rect = new Rect(0, 0, w, h);
        context.DrawRectangle(slideBg, new Pen(stroke, 1), rect.Deflate(0.5), 10, 10);

        // 课件排版抽象示意
        var accentLine = new SolidColorBrush(Color.Parse("#FF0078D4"));
        var titleBlock = new SolidColorBrush(IsAppDarkTheme ? Color.Parse("#2AFFFFFF") : Color.Parse("#1E000000"));
        var lineBlock = new SolidColorBrush(IsAppDarkTheme ? Color.Parse("#16FFFFFF") : Color.Parse("#10000000"));
        context.DrawRectangle(accentLine, null, new Rect(w * 0.14, h * 0.18, 28, 4), 2, 2);
        context.DrawRectangle(titleBlock, null, new Rect(w * 0.14, h * 0.25, w * 0.44, 13), 4, 4);
        context.DrawRectangle(lineBlock, null, new Rect(w * 0.14, h * 0.41, w * 0.56, 7), 3, 3);
        context.DrawRectangle(lineBlock, null, new Rect(w * 0.14, h * 0.51, w * 0.48, 7), 3, 3);
        context.DrawRectangle(lineBlock, null, new Rect(w * 0.14, h * 0.61, w * 0.36, 7), 3, 3);

        var useDarkBar = DarkCardBackground || IsAppDarkTheme;
        var alpha = (byte)Math.Clamp(Math.Round(BarOpacity * 242), 68, 248);
        var barFill = new SolidColorBrush(useDarkBar
            ? Color.FromArgb(alpha, 38, 38, 38)
            : Color.FromArgb(alpha, 255, 255, 255));
        var barStroke = new Pen(new SolidColorBrush(useDarkBar ? Color.Parse("#34FFFFFF") : Color.Parse("#24000000")), 1);
        var barText = new SolidColorBrush(useDarkBar ? Color.Parse("#FFF3F3F3") : Color.Parse("#FF222222"));

        var label = ShowPageNumber ? "‹  5/24  ›" : "‹   ›";
        var hWidth = ShowPageNumber ? 76.0 : 50.0;

        if (ShowLeftBottom)
        {
            DrawMiniFlipPill(context, new Rect(14, h - 32, hWidth, 21), label, barFill, barStroke, barText);
        }

        if (ShowRightBottom)
        {
            DrawMiniFlipPill(context, new Rect(w - hWidth - 14, h - 32, hWidth, 21), label, barFill, barStroke, barText);
        }

        var vHeight = ShowPageNumber ? 68.0 : 48.0;
        var vY = (h - vHeight) * 0.5;
        if (ShowLeftSide)
        {
            DrawMiniVerticalPill(context, new Rect(12, vY, 22, vHeight), ShowPageNumber, barFill, barStroke, barText);
        }

        if (ShowRightSide)
        {
            DrawMiniVerticalPill(context, new Rect(w - 34, vY, 22, vHeight), ShowPageNumber, barFill, barStroke, barText);
        }
    }

    private static void DrawMiniFlipPill(DrawingContext context, Rect rect, string text, IBrush fill, IPen stroke, IBrush fg)
    {
        context.DrawRectangle(fill, stroke, rect, 6, 6);
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Medium),
            10,
            fg);
        context.DrawText(ft, new Point(rect.Center.X - ft.Width * 0.5, rect.Center.Y - ft.Height * 0.5));
    }

    private static void DrawMiniVerticalPill(DrawingContext context, Rect rect, bool showPage, IBrush fill, IPen stroke, IBrush fg)
    {
        context.DrawRectangle(fill, stroke, rect, 6, 6);
        var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Medium);
        var up = new FormattedText("ˆ", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 11, fg);
        var dn = new FormattedText("ˇ", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 11, fg);
        context.DrawText(up, new Point(rect.Center.X - up.Width * 0.5, rect.Top + 4));
        context.DrawText(dn, new Point(rect.Center.X - dn.Width * 0.5, rect.Bottom - dn.Height - 2));
        if (showPage)
        {
            var mid = new FormattedText("5", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, 9.5, fg);
            context.DrawText(mid, new Point(rect.Center.X - mid.Width * 0.5, rect.Center.Y - mid.Height * 0.5));
        }
    }
}

/// <summary>
/// ClassFabric 折叠双块品牌标志矢量绘制控件。
/// </summary>
public sealed class ClassFabricBrandMark : Control
{
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var s = Math.Min(Bounds.Width, Bounds.Height);
        if (s < 12) return;

        var ox = (Bounds.Width - s) * 0.5;
        var oy = (Bounds.Height - s) * 0.5;

        // 顶部浅色卡片 + 天蓝强调块
        var topRect = new Rect(ox + s * 0.06, oy + s * 0.12, s * 0.62, s * 0.34);
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#FFF5F5F5")), new Pen(new SolidColorBrush(Color.Parse("#22000000")), 0.8), topRect, s * 0.07, s * 0.07);
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#FFBDBDBD")), null, new Rect(topRect.Left + s * 0.06, topRect.Top + s * 0.07, s * 0.14, s * 0.20), s * 0.02, s * 0.02);
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#FF00B4F0")), null, new Rect(topRect.Left + s * 0.24, topRect.Top + s * 0.07, s * 0.32, s * 0.20), s * 0.02, s * 0.02);

        // 中部折叠连接影
        var foldGeom = new StreamGeometry();
        using (var ctx = foldGeom.Open())
        {
            ctx.BeginFigure(new Point(ox + s * 0.34, oy + s * 0.46), true);
            ctx.LineTo(new Point(ox + s * 0.68, oy + s * 0.46));
            ctx.LineTo(new Point(ox + s * 0.56, oy + s * 0.62));
            ctx.LineTo(new Point(ox + s * 0.28, oy + s * 0.62));
            ctx.EndFigure(true);
        }
        context.DrawGeometry(new SolidColorBrush(Color.Parse("#FF8E8E93")), null, foldGeom);

        // 底部卡片与三连课表块
        var botRect = new Rect(ox + s * 0.28, oy + s * 0.56, s * 0.66, s * 0.32);
        context.DrawRectangle(new SolidColorBrush(Color.Parse("#FFE5E5EA")), new Pen(new SolidColorBrush(Color.Parse("#22000000")), 0.8), botRect, s * 0.07, s * 0.07);
        var cellW = s * 0.15;
        var cellGap = s * 0.05;
        for (var i = 0; i < 3; i++)
        {
            context.DrawRectangle(
                new SolidColorBrush(i == 0 ? Color.Parse("#FF6E6E73") : Color.Parse("#FF8E8E93")),
                null,
                new Rect(botRect.Left + s * 0.06 + i * (cellW + cellGap), botRect.Top + s * 0.07, cellW, s * 0.18),
                s * 0.02,
                s * 0.02);
        }
    }
}

/// <summary>
/// ClassFabric 真实大屏课表岛条与 InkGlide 桌面批注联动展示舞台（右侧独立卡片区域）。
/// </summary>
public sealed class ClassFabricEcosystemIllustration : Control
{
    public static readonly StyledProperty<bool> IsConnectedProperty =
        AvaloniaProperty.Register<ClassFabricEcosystemIllustration, bool>(nameof(IsConnected));

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<ClassFabricEcosystemIllustration, bool>(nameof(IsDarkTheme));

    static ClassFabricEcosystemIllustration()
    {
        AffectsRender<ClassFabricEcosystemIllustration>(IsConnectedProperty, IsDarkThemeProperty);
    }

    public bool IsConnected { get => GetValue(IsConnectedProperty); set => SetValue(IsConnectedProperty, value); }
    public bool IsDarkTheme { get => GetValue(IsDarkThemeProperty); set => SetValue(IsDarkThemeProperty, value); }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 200 || h < 110) return;

        var dark = IsDarkTheme;
        var stageRect = new Rect(0, 0, w, h);
        var clip = new RectangleGeometry(stageRect, 8, 8);

        using (context.PushGeometryClip(clip))
        {
            // 模拟真实教室大屏桌面微景舞台（浅中性暖灰 / 深中性炭灰 + 清透天青晨光）
            var wallBg = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(dark ? Color.Parse("#FF1C1C1C") : Color.Parse("#FFEFF5FA"), 0),
                    new GradientStop(dark ? Color.Parse("#FF232323") : Color.Parse("#FFF4F7FA"), 0.55),
                    new GradientStop(dark ? Color.Parse("#FF181818") : Color.Parse("#FFE7F0F7"), 1)
                }
            };
            context.FillRectangle(wallBg, stageRect);

            // 顶部柔和天青漫射光晕，呼应 ClassFabric 标志性浅蓝视觉语言
            var topGlow = new RadialGradientBrush
            {
                Center = new RelativePoint(0.50, 0.14, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(0.50, 0.14, RelativeUnit.Relative),
                RadiusX = new RelativeScalar(0.60, RelativeUnit.Relative),
                RadiusY = new RelativeScalar(0.55, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(dark ? Color.Parse("#2B00B4F0") : Color.Parse("#3638BDF8"), 0),
                    new GradientStop(Colors.Transparent, 1)
                }
            };
            context.FillRectangle(topGlow, stageRect);

            // 细微桌面点阵网格增加屏幕空间感
            var dotBrush = new SolidColorBrush(dark ? Color.Parse("#14FFFFFF") : Color.Parse("#14000000"));
            for (var gy = 18.0; gy < h - 10; gy += 18)
            {
                for (var gx = 18.0; gx < w - 10; gx += 18)
                {
                    context.DrawEllipse(dotBrush, null, new Point(gx, gy), 0.9, 0.9);
                }
            }

            DrawAuthenticClassFabricTopIsland(context, w, h, dark);
            DrawAuthenticNotificationCapsule(context, w, h, dark);
            DrawLinkedInkGlideDockPreview(context, w, h, dark);
        }

        var framePen = new Pen(new SolidColorBrush(dark ? Color.Parse("#1FFFFFFF") : Color.Parse("#18000000")), 1);
        context.DrawRectangle(null, framePen, stageRect.Deflate(0.5), 8, 8);
    }

    private static void DrawAuthenticClassFabricTopIsland(DrawingContext context, double w, double h, bool dark)
    {
        var tfBold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var tfReg = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

        var islandFill = new SolidColorBrush(dark ? Color.Parse("#E6242424") : Color.Parse("#F5FFFFFF"));
        var islandStroke = new Pen(new SolidColorBrush(dark ? Color.Parse("#2CFFFFFF") : Color.Parse("#20000000")), 1);
        var dividerPen = new Pen(new SolidColorBrush(dark ? Color.Parse("#2AFFFFFF") : Color.Parse("#24000000")), 1);
        var primaryText = new SolidColorBrush(dark ? Color.Parse("#FFF4F4F4") : Color.Parse("#FF1A1A1A"));
        var mutedText = new SolidColorBrush(dark ? Color.Parse("#72FFFFFF") : Color.Parse("#68222222"));
        var accent = Color.Parse("#FF00A8E8");
        var accentBrush = new SolidColorBrush(accent);

        // 严格还原 ClassFabric 顶部单排长条课表岛结构：时钟 | 语 [数学 · 剩18分] 英 物 | 化 生 自
        var islandH = 34.0;
        var islandW = Math.Min(w - 24, 344.0);
        var islandX = (w - islandW) * 0.5;
        var islandY = Math.Max(14, h * 0.12);
        var islandRect = new Rect(islandX, islandY, islandW, islandH);

        // 柔和投影托底
        context.DrawRectangle(
            new SolidColorBrush(dark ? Color.Parse("#48000000") : Color.Parse("#14000000")),
            null,
            new Rect(islandX, islandY + 3, islandW, islandH),
            islandH * 0.5,
            islandH * 0.5);
        context.DrawRectangle(islandFill, islandStroke, islandRect, islandH * 0.5, islandH * 0.5);

        var cx = islandRect.Left + 14;
        var cy = islandRect.Center.Y;

        // 1. 左侧时钟组件
        var clockFt = new FormattedText("10:24", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfBold, 11.5, primaryText);
        context.DrawText(clockFt, new Point(cx, cy - clockFt.Height * 0.5));
        cx += clockFt.Width + 10;

        context.DrawLine(dividerPen, new Point(cx, islandRect.Top + 9), new Point(cx, islandRect.Bottom - 9));
        cx += 10;

        // 2. 已结束学科（淡化显示，还原 FadeCompletedClasses）
        var doneFt = new FormattedText("语", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfReg, 11.5, mutedText);
        context.DrawText(doneFt, new Point(cx, cy - doneFt.Height * 0.5));
        cx += doneFt.Width + 9;

        // 3. 当前展开学科高亮块 + 真实 ClassIsland 底部课时进度细条
        var activeW = Math.Min(104.0, Math.Max(82.0, islandW * 0.30));
        var activeRect = new Rect(cx, islandRect.Top + 4, activeW, islandH - 8);
        context.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(dark ? (byte)0x30 : (byte)0x1E, accent.R, accent.G, accent.B)),
            null,
            activeRect,
            13,
            13);

        var curSubjectFt = new FormattedText("数学", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfBold, 11.5, accentBrush);
        var curRemainFt = new FormattedText("18分", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfReg, 10, accentBrush);
        var innerTotalW = curSubjectFt.Width + 6 + curRemainFt.Width;
        var textStartX = activeRect.Center.X - innerTotalW * 0.5;
        context.DrawText(curSubjectFt, new Point(textStartX, activeRect.Center.Y - curSubjectFt.Height * 0.5 - 1));
        context.DrawText(curRemainFt, new Point(textStartX + curSubjectFt.Width + 6, activeRect.Center.Y - curRemainFt.Height * 0.5 - 0.5));

        // 课时进度轨道与进度条
        var progTrack = new Rect(activeRect.Left + 12, activeRect.Bottom - 3.2, activeRect.Width - 24, 2.0);
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x36, accent.R, accent.G, accent.B)), null, progTrack, 1, 1);
        context.DrawRectangle(accentBrush, null, new Rect(progTrack.X, progTrack.Y, progTrack.Width * 0.62, progTrack.Height), 1, 1);

        cx = activeRect.Right + 10;

        // 4. 上午后续学科 + 午休分割线 + 下午学科
        var upcomingMorning = new[] { "英", "物" };
        foreach (var ch in upcomingMorning)
        {
            if (cx + 18 > islandRect.Right - 10) break;
            var sFt = new FormattedText(ch, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfReg, 11.5, primaryText);
            context.DrawText(sFt, new Point(cx, cy - sFt.Height * 0.5));
            cx += sFt.Width + 10;
        }

        if (cx + 14 < islandRect.Right - 12)
        {
            context.DrawLine(dividerPen, new Point(cx, islandRect.Top + 9), new Point(cx, islandRect.Bottom - 9));
            cx += 10;
        }

        var afternoon = new[] { "化", "生", "自" };
        foreach (var ch in afternoon)
        {
            if (cx + 14 > islandRect.Right - 10) break;
            var sFt = new FormattedText(ch, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfReg, 11.5, primaryText);
            context.DrawText(sFt, new Point(cx, cy - sFt.Height * 0.5));
            cx += sFt.Width + 9;
        }
    }

    private void DrawAuthenticNotificationCapsule(DrawingContext context, double w, double h, bool dark)
    {
        var tfBold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var tfReg = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

        var cardW = Math.Min(w - 52, 266.0);
        var cardH = 44.0;
        var cardX = (w - cardW) * 0.5;
        var cardY = Math.Max(56, h * 0.12 + 44);
        var rect = new Rect(cardX, cardY, cardW, cardH);

        var fill = new SolidColorBrush(dark ? Color.Parse("#EB2C2C2C") : Color.Parse("#FCFFFFFF"));
        var stroke = new Pen(new SolidColorBrush(dark ? Color.Parse("#2BFFFFFF") : Color.Parse("#1F000000")), 1);

        context.DrawRectangle(
            new SolidColorBrush(dark ? Color.Parse("#44000000") : Color.Parse("#14000000")),
            null,
            new Rect(cardX, cardY + 3, cardW, cardH),
            12,
            12);
        context.DrawRectangle(fill, stroke, rect, 12, 12);

        // 左侧状态圆点 + 主副标题
        var dotColor = IsConnected ? Color.Parse("#FF10B981") : Color.Parse("#FF00A8E8");
        context.DrawEllipse(new SolidColorBrush(dotColor), null, new Point(rect.Left + 15, rect.Center.Y - 1), 3.6, 3.6);

        var titleText = IsConnected ? "已联机 · 当前课程：数学" : "即将上课 · 数学 10:30";
        var subText = IsConnected ? "自动同步点名名册与分课程板书统计" : "下课提醒与 InkGlide 板书归档自动联动";

        var titleBrush = new SolidColorBrush(dark ? Color.Parse("#FFF4F4F4") : Color.Parse("#FF1A1A1A"));
        var subBrush = new SolidColorBrush(dark ? Color.Parse("#9EFFFFFF") : Color.Parse("#FF5E5E5E"));

        var titleFt = new FormattedText(titleText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfBold, 11, titleBrush);
        var subFt = new FormattedText(subText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfReg, 9.8, subBrush);
        context.DrawText(titleFt, new Point(rect.Left + 26, rect.Top + 7));
        context.DrawText(subFt, new Point(rect.Left + 26, rect.Top + 23));

        // 底部 ClassFabric 标志性提醒倒计时细条
        var barRect = new Rect(rect.Left + 12, rect.Bottom - 3.2, rect.Width - 24, 2.0);
        context.DrawRectangle(new SolidColorBrush(dark ? Color.Parse("#1EFFFFFF") : Color.Parse("#14000000")), null, barRect, 1, 1);
        context.DrawRectangle(new SolidColorBrush(dotColor), null, new Rect(barRect.X, barRect.Y, barRect.Width * 0.72, barRect.Height), 1, 1);
    }

    private static void DrawLinkedInkGlideDockPreview(DrawingContext context, double w, double h, bool dark)
    {
        // 底部示意 InkGlide 批注悬浮栏与顶部 ClassFabric 课表岛呼应
        var dockW = Math.Min(w - 92, 188.0);
        var dockH = 24.0;
        var dockX = (w - dockW) * 0.5;
        var dockY = h - dockH - 12;
        if (dockY < 108) return;

        var dockRect = new Rect(dockX, dockY, dockW, dockH);
        var fill = new SolidColorBrush(dark ? Color.Parse("#D6282828") : Color.Parse("#F0FFFFFF"));
        var stroke = new Pen(new SolidColorBrush(dark ? Color.Parse("#26FFFFFF") : Color.Parse("#1C000000")), 1);
        context.DrawRectangle(fill, stroke, dockRect, 12, 12);

        var dotColors = new[]
        {
            Color.Parse("#FF00A8E8"),
            Color.Parse("#FF10B981"),
            Color.Parse("#FFF59E0B"),
            Color.Parse("#FF8B5CF6"),
            dark ? Color.Parse("#88FFFFFF") : Color.Parse("#88222222")
        };
        var step = (dockW - 36) / (dotColors.Length - 1);
        for (var i = 0; i < dotColors.Length; i++)
        {
            var x = dockRect.Left + 18 + i * step;
            var r = i == 0 ? 3.8 : 2.6;
            context.DrawEllipse(new SolidColorBrush(dotColors[i]), null, new Point(x, dockRect.Center.Y), r, r);
        }
    }
}

/// <summary>
/// 手掌擦除物理面积阈值（mm²）可视化比例尺预览控件。
/// </summary>
public sealed class PalmAreaPreviewControl : Control
{
    public static readonly StyledProperty<double> ThresholdMm2Property =
        AvaloniaProperty.Register<PalmAreaPreviewControl, double>(nameof(ThresholdMm2), 450.0);

    public static readonly StyledProperty<bool> IsDarkThemeProperty =
        AvaloniaProperty.Register<PalmAreaPreviewControl, bool>(nameof(IsDarkTheme));

    static PalmAreaPreviewControl()
    {
        AffectsRender<PalmAreaPreviewControl>(ThresholdMm2Property, IsDarkThemeProperty);
    }

    public double ThresholdMm2
    {
        get => GetValue(ThresholdMm2Property);
        set => SetValue(ThresholdMm2Property, Math.Clamp(value, 150, 1500));
    }

    public bool IsDarkTheme
    {
        get => GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 160 || h < 80) return;

        var dark = IsDarkTheme;
        var rect = new Rect(0, 0, w, h);
        var bg = new SolidColorBrush(dark ? Color.Parse("#FF262626") : Color.Parse("#FFFAFAFA"));
        var border = new Pen(new SolidColorBrush(dark ? Color.Parse("#1CFFFFFF") : Color.Parse("#16000000")), 1);
        context.DrawRectangle(bg, border, rect.Deflate(0.5), 8, 8);

        var maxRadius = Math.Min(h * 0.40, 48.0);
        // 面积按 sqrt(area / 1500) 线性映射为视觉半径
        double AreaToRadius(double areaMm2) => Math.Max(7.0, Math.Sqrt(Math.Clamp(areaMm2, 60, 1500) / 1500.0) * maxRadius);

        var center = new Point(Math.Min(w * 0.25, 118), h * 0.50);
        var palmRefR = AreaToRadius(1200);
        var fingerRefR = AreaToRadius(140);
        var thresholdR = AreaToRadius(ThresholdMm2);

        // 1. 满掌外参考虚线圈（1200 mm²）
        var outerDash = new Pen(new SolidColorBrush(dark ? Color.Parse("#34FFFFFF") : Color.Parse("#2B000000")), 1.1, new DashStyle([3, 3], 0));
        context.DrawEllipse(null, outerDash, center, palmRefR, palmRefR);

        // 2. 当前阈值高亮圆环
        var accent = Color.Parse("#FF0078D4");
        var thresholdFill = new SolidColorBrush(Color.FromArgb(dark ? (byte)0x30 : (byte)0x20, accent.R, accent.G, accent.B));
        var thresholdStroke = new Pen(new SolidColorBrush(dark ? Color.Parse("#FF38BDF8") : accent), 1.8);
        context.DrawEllipse(thresholdFill, thresholdStroke, center, thresholdR, thresholdR);

        // 3. 粗手指参考内核（140 mm²）
        var fingerFill = new SolidColorBrush(dark ? Color.Parse("#44FFFFFF") : Color.Parse("#2E000000"));
        context.DrawEllipse(fingerFill, null, center, fingerRefR, fingerRefR);

        // 右侧物理直径与触发说明
        var textX = center.X + maxRadius + 28;
        var primaryBrush = new SolidColorBrush(dark ? Color.Parse("#FFF4F4F4") : Color.Parse("#FF18181B"));
        var secondaryBrush = new SolidColorBrush(dark ? Color.Parse("#A8FFFFFF") : Color.Parse("#FF5F6368"));
        var tfBold = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        var tfReg = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

        var diamMm = 2.0 * Math.Sqrt(ThresholdMm2 / Math.PI);
        var sensitivity = ThresholdMm2 <= 320 ? "高灵敏（小手掌易触发）"
            : (ThresholdMm2 >= 850 ? "防误触优先（需明显贴掌）" : "均衡推荐（区分手指与掌心）");

        var titleFt = new FormattedText($"当前触发阈值：{ThresholdMm2:0} mm²（等效直径约 {diamMm:0.0} mm）",
            CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfBold, 13, primaryBrush);
        var descFt = new FormattedText(sensitivity,
            CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfReg, 11.5, new SolidColorBrush(dark ? Color.Parse("#FF38BDF8") : accent));
        var legendFt = new FormattedText("内圆：手指触点参考（140 mm²） · 蓝环：当前触发门槛 · 外虚圈：掌心参考（1200 mm²）",
            CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tfReg, 11, secondaryBrush);

        var startY = (h - (titleFt.Height + descFt.Height + legendFt.Height + 10)) * 0.5;
        context.DrawText(titleFt, new Point(textX, startY));
        context.DrawText(descFt, new Point(textX, startY + titleFt.Height + 4));
        context.DrawText(legendFt, new Point(textX, startY + titleFt.Height + descFt.Height + 9));
    }
}
