using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Ui;
using InkGlide.Desktop.Controls;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 统一管理根托盘菜单及其级联子菜单的生命周期、焦点归属与一键关闭。
/// </summary>
public sealed class FluentTrayMenuSession
{
    private readonly List<FluentTrayMenuWindow> _chain = [];
    private DispatcherTimer? _deactivateCheckTimer;
    private bool _isClosing;

    public bool IsOpen => _chain.Count > 0 && !_isClosing;

    public void ShowRoot(IReadOnlyList<FluentTrayMenuItem> items, Win32WindowHelper.Win32Rect? anchorRect, (int X, int Y) cursorPx)
    {
        CloseAll();
        _isClosing = false;

        var root = new FluentTrayMenuWindow(this, items, depth: 0);
        _chain.Add(root);
        root.PrepareAndShowAtAnchor(anchorRect, cursorPx);
    }

    internal void OpenChild(int parentDepth, IReadOnlyList<FluentTrayMenuItem> items, FluentTrayMenuWindow parentWindow, Border anchorRow)
    {
        if (_isClosing) return;

        CloseFromDepth(parentDepth + 1);
        var child = new FluentTrayMenuWindow(this, items, depth: parentDepth + 1);
        _chain.Add(child);
        child.PrepareAndShowAtSubMenuRow(parentWindow, anchorRow);
        parentWindow.SetExpandedSubMenuRow(anchorRow);
    }

    internal void CloseFromDepth(int minDepth)
    {
        for (var i = _chain.Count - 1; i >= 0; i--)
        {
            var win = _chain[i];
            if (win.MenuDepth >= minDepth)
            {
                _chain.RemoveAt(i);
                win.CloseSilently();
            }
        }

        if (minDepth > 0)
        {
            var parent = _chain.LastOrDefault(w => w.MenuDepth == minDepth - 1);
            parent?.SetExpandedSubMenuRow(null);
        }
    }

    internal void CancelPendingDeactivateClose()
    {
        _deactivateCheckTimer?.Stop();
    }

    internal void ScheduleDeactivateCheck()
    {
        if (_isClosing) return;

        if (_deactivateCheckTimer is null)
        {
            _deactivateCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            _deactivateCheckTimer.Tick += (_, _) =>
            {
                _deactivateCheckTimer.Stop();
                if (_isClosing || _chain.Count == 0) return;

                var fg = Win32WindowHelper.GetCurrentForegroundWindow();
                if (!ContainsHwnd(fg))
                {
                    CloseAll();
                }
            };
        }

        _deactivateCheckTimer.Stop();
        _deactivateCheckTimer.Start();
    }

    internal void HandleMenuItemActivated(Action? action)
    {
        CloseAll();
        if (action is not null)
        {
            Dispatcher.UIThread.Post(action, DispatcherPriority.Input);
        }
    }

    internal bool ContainsHwnd(nint hwnd)
    {
        if (hwnd == nint.Zero) return false;
        foreach (var win in _chain)
        {
            var handle = win.TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle == hwnd) return true;
        }
        return false;
    }

    internal FluentTrayMenuWindow? GetWindowAtDepth(int depth) =>
        _chain.FirstOrDefault(w => w.MenuDepth == depth);

    public void CloseAll()
    {
        if (_isClosing) return;
        _isClosing = true;
        _deactivateCheckTimer?.Stop();

        for (var i = _chain.Count - 1; i >= 0; i--)
        {
            _chain[i].CloseSilently();
        }
        _chain.Clear();
    }
}

public sealed partial class FluentTrayMenuWindow : Window
{
    private const double ShadowMarginDip = 16.0;
    private const double SurfacePaddingV = 5.0;
    private const double SubMenuOverlapDip = 1.0;
    private const double ScreenEdgeMarginDip = 8.0;
    private const double TaskbarAnchorGapDip = 2.0;
    private const int HoverSubMenuDelayMs = 140;
    private const double RootOpenAnimDurationMs = 310.0;
    private const double SubMenuOpenAnimDurationMs = 260.0;

    private static readonly FontFamily MenuFontFamily = new("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");
    private static readonly Geometry CheckmarkGeometry = Geometry.Parse("M 0.5,4.8 L 3.8,8.2 L 10.5,1.2");
    private static readonly Geometry ChevronRightGeometry = Geometry.Parse("M 0.5,0.5 L 4.8,4.8 L 0.5,9.1");
    private static readonly Dictionary<string, Geometry?> IconGeometryCache = new(StringComparer.Ordinal);

    private readonly FluentTrayMenuSession _session;
    private readonly IReadOnlyList<FluentTrayMenuItem> _items;
    private readonly List<MenuRowEntry> _interactiveRows = [];
    private readonly DispatcherTimer _hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(HoverSubMenuDelayMs) };
    private readonly ScaleTransform _shadowScale = new(1.0, 1.0);
    private readonly TranslateTransform _itemsTranslate = new(0.0, 0.0);

    private WriteableBitmap? _backdropBitmap;
    private MenuRowEntry? _pendingHoverRow;
    private Border? _expandedSubMenuRow;
    private int _focusedRowIndex = -1;
    private bool _isOpenUpward;
    private bool _closedSilently;
    private bool _animRunning;
    private bool _animHasFirstFrame;
    private TimeSpan _animFirstFrameTime;

    private double _animDurationMs = RootOpenAnimDurationMs;
    private double _cardDipW;
    private double _cardDipH;
    private double _animStartDipH;
    private PixelRect _visibleCardScreenRectPx;

    private sealed class MenuRowEntry
    {
        public required FluentTrayMenuItem Item { get; init; }
        public required Border RowBorder { get; init; }
        public bool IsPointerOver { get; set; }
    }

    public int MenuDepth { get; }

    public FluentTrayMenuWindow() : this(new FluentTrayMenuSession(), [], 0)
    {
    }

    internal FluentTrayMenuWindow(FluentTrayMenuSession session, IReadOnlyList<FluentTrayMenuItem> items, int depth)
    {
        InitializeComponent();
        _session = session;
        _items = items;
        MenuDepth = depth;

        ItemsContentHost.MinWidth = depth == 0 ? 172 : 156;
        ShadowUnderlay.RenderTransform = _shadowScale;
        ItemsContentHost.RenderTransform = _itemsTranslate;

        _hoverTimer.Tick += OnHoverTimerTick;

        Deactivated += (_, _) =>
        {
            if (!_closedSilently)
            {
                _session.ScheduleDeactivateCheck();
            }
        };

        Activated += (_, _) =>
        {
            if (!_closedSilently)
            {
                _session.CancelPendingDeactivateClose();
            }
        };

        PointerEntered += (_, _) =>
        {
            _session.CancelPendingDeactivateClose();
            // 指针进入子菜单时取消父菜单正在倒计时的收起任务。
            if (MenuDepth > 0)
            {
                _session.GetWindowAtDepth(MenuDepth - 1)?.CancelHoverAction();
            }
        };

        KeyDown += OnMenuKeyDown;

        Closed += (_, _) =>
        {
            _hoverTimer.Stop();
            _animRunning = false;
            BackdropImage.Source = null;
            _backdropBitmap?.Dispose();
            _backdropBitmap = null;
            if (!_closedSilently)
            {
                _session.CloseFromDepth(MenuDepth);
            }
        };

        BuildItems();
    }

    internal PixelRect GetVisibleCardScreenRectPx() => _visibleCardScreenRectPx;

    internal void CancelHoverAction()
    {
        _hoverTimer.Stop();
        _pendingHoverRow = null;
    }

    internal void SetExpandedSubMenuRow(Border? row)
    {
        if (ReferenceEquals(_expandedSubMenuRow, row)) return;
        _expandedSubMenuRow = row;
        RefreshAllRowBackgrounds();
    }

    internal void CloseSilently()
    {
        if (_closedSilently) return;
        _closedSilently = true;
        _hoverTimer.Stop();
        _animRunning = false;
        Close();
    }

    internal void PrepareAndShowAtAnchor(Win32WindowHelper.Win32Rect? anchorRect, (int X, int Y) cursorPx)
    {
        ShowActivated = true;
        var refPoint = anchorRect is { } r
            ? new PixelPoint((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2)
            : new PixelPoint(cursorPx.X, cursorPx.Y);

        var screen = ResolveScreenContaining(refPoint);
        var wa = screen.WorkingArea;
        var dpi = Math.Max(0.5, screen.Scaling);

        var (cardDipW, cardDipH, cardWpx, cardHpx) = MeasureCardSize(dpi);
        var edgePx = (int)Math.Round(ScreenEdgeMarginDip * dpi);
        var taskbarGapPx = (int)Math.Round(TaskbarAnchorGapDip * dpi);

        var desiredX = refPoint.X - cardWpx / 2;
        var cardX = Math.Clamp(desiredX, wa.X + edgePx, Math.Max(wa.X + edgePx, wa.Right - cardWpx - edgePx));

        int cardY;
        var minCardY = wa.Y + taskbarGapPx;
        var maxCardY = Math.Max(minCardY, wa.Bottom - cardHpx - taskbarGapPx);

        if (anchorRect is { } ar)
        {
            if (ar.Bottom > wa.Bottom - edgePx || ar.Top >= wa.Bottom - edgePx)
            {
                // 底部任务栏：锚定在托盘图标顶缘上方 2 dip 处向上展开。
                cardY = ar.Top - cardHpx - taskbarGapPx;
                maxCardY = Math.Max(minCardY, screen.Bounds.Bottom - cardHpx - taskbarGapPx);
                _isOpenUpward = true;
            }
            else if (ar.Top < wa.Y + edgePx || ar.Bottom <= wa.Y + edgePx)
            {
                // 顶部任务栏：锚定在托盘图标底缘下方 2 dip 处向下展开。
                cardY = ar.Bottom + taskbarGapPx;
                minCardY = screen.Bounds.Y + taskbarGapPx;
                _isOpenUpward = false;
            }
            else if (wa.Bottom - ar.Bottom >= cardHpx + edgePx)
            {
                cardY = ar.Bottom + taskbarGapPx;
                _isOpenUpward = false;
            }
            else
            {
                cardY = ar.Top - cardHpx - taskbarGapPx;
                _isOpenUpward = true;
            }
        }
        else if (cursorPx.Y >= wa.Bottom - (int)Math.Round(64 * dpi))
        {
            cardY = wa.Bottom - cardHpx - taskbarGapPx;
            _isOpenUpward = true;
        }
        else if (cursorPx.Y <= wa.Y + (int)Math.Round(64 * dpi))
        {
            cardY = wa.Y + taskbarGapPx;
            _isOpenUpward = false;
        }
        else if (wa.Bottom - cursorPx.Y >= cardHpx + edgePx)
        {
            cardY = cursorPx.Y + taskbarGapPx;
            _isOpenUpward = false;
        }
        else
        {
            cardY = cursorPx.Y - cardHpx - taskbarGapPx;
            _isOpenUpward = true;
        }

        cardY = Math.Clamp(cardY, minCardY, Math.Max(minCardY, maxCardY));
        ShowPositioned(cardX, cardY, cardDipW, cardDipH, cardWpx, cardHpx, dpi, activateForeground: true);
    }

    internal void PrepareAndShowAtSubMenuRow(FluentTrayMenuWindow parentWindow, Border anchorRow)
    {
        ShowActivated = false;

        var parentCard = parentWindow.GetVisibleCardScreenRectPx();
        if (parentCard.Width <= 0 || parentCard.Height <= 0)
        {
            return;
        }

        var rowTopLeftPx = anchorRow.PointToScreen(new Point(0, 0));
        var screen = ResolveScreenContaining(new PixelPoint(parentCard.X + parentCard.Width / 2, rowTopLeftPx.Y));
        var wa = screen.WorkingArea;
        var dpi = Math.Max(0.5, screen.Scaling);

        var (cardDipW, cardDipH, childWpx, childHpx) = MeasureCardSize(dpi);
        var edgePx = (int)Math.Round(ScreenEdgeMarginDip * dpi);
        var overlapPx = (int)Math.Round(SubMenuOverlapDip * dpi);

        // 右侧空间充足时向右展开；靠近屏幕右缘时自动向左展开。
        int cardX;
        if (wa.Right - (parentCard.Right - overlapPx) >= childWpx + edgePx)
        {
            cardX = parentCard.Right - overlapPx;
        }
        else
        {
            cardX = parentCard.X - childWpx + overlapPx;
        }

        cardX = Math.Clamp(cardX, wa.X + edgePx, Math.Max(wa.X + edgePx, wa.Right - childWpx - edgePx));

        var yOffsetPx = (int)Math.Round(SurfacePaddingV * dpi);
        var cardY = Math.Clamp(rowTopLeftPx.Y - yOffsetPx, wa.Y + edgePx, Math.Max(wa.Y + edgePx, wa.Bottom - childHpx - edgePx));

        _isOpenUpward = false;
        ShowPositioned(cardX, cardY, cardDipW, cardDipH, childWpx, childHpx, dpi, activateForeground: false);
    }

    private void ShowPositioned(
        int cardXpx,
        int cardYpx,
        double cardDipW,
        double cardDipH,
        int cardWpx,
        int cardHpx,
        double dpi,
        bool activateForeground)
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        _visibleCardScreenRectPx = new PixelRect(cardXpx, cardYpx, cardWpx, cardHpx);
        _animDurationMs = MenuDepth == 0 ? RootOpenAnimDurationMs : SubMenuOpenAnimDurationMs;
        _cardDipW = cardDipW;
        _cardDipH = cardDipH;
        var minRatio = MenuDepth == 0 ? 0.12 : 0.16;
        _animStartDipH = Math.Min(cardDipH, Math.Max(26.0, cardDipH * minRatio));

        // 窗口显现前一次性采样目标屏幕区域并合成光学亚克力底图。
        _backdropBitmap?.Dispose();
        _backdropBitmap = AcrylicBackdropGenerator.CaptureFrostedBackdrop(
            cardXpx,
            cardYpx,
            cardWpx,
            cardHpx,
            dpi,
            isDark);
        ApplyCardChrome(isDark, hasBackdrop: _backdropBitmap is not null);

        if (_backdropBitmap is not null)
        {
            BackdropImage.Source = _backdropBitmap;
            BackdropImage.IsVisible = true;
        }
        else
        {
            BackdropImage.Source = null;
            BackdropImage.IsVisible = false;
        }

        // 固定透明窗口与内部内容尺寸，避免动画期间重建渲染表面或触发布局重排。
        var shadowPx = (int)Math.Round(ShadowMarginDip * dpi);
        Width = cardDipW + ShadowMarginDip * 2.0;
        Height = cardDipH + ShadowMarginDip * 2.0;
        Position = new PixelPoint(cardXpx - shadowPx, cardYpx - shadowPx);

        CardStage.Width = cardDipW;
        CardStage.Height = cardDipH;
        MenuCardContentLayer.Width = cardDipW;
        MenuCardContentLayer.Height = cardDipH;
        BackdropImage.Width = cardDipW;
        BackdropImage.Height = cardDipH;
        ItemsContentHost.Width = cardDipW;
        ItemsContentHost.Height = cardDipH;
        ChromeOuterBorder.Width = cardDipW;

        var anchorAlign = _isOpenUpward ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        ChromeOuterBorder.VerticalAlignment = anchorAlign;
        ShadowUnderlay.RenderTransformOrigin = new RelativePoint(0.5, _isOpenUpward ? 1.0 : 0.0, RelativeUnit.Relative);

        ApplySlideFrameGeometry(_animStartDipH, eased: 0.0);
        CardStage.Opacity = 0.0;

        Show();

        if (activateForeground)
        {
            var hwnd = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (hwnd != nint.Zero)
            {
                Win32WindowHelper.ActivatePopupForeground(hwnd);
            }
        }

        // 以首个合成器帧时间戳作为 t=0 起点，防止窗口冷启动耗时吞掉前段动画。
        _animHasFirstFrame = false;
        _animRunning = true;
        RequestAnimationFrame(OnOpenAnimFrame);
    }

    private void ApplySlideFrameGeometry(double currentDipH, double eased)
    {
        var clampedH = Math.Clamp(currentDipH, 1.0, _cardDipH);
        var hiddenH = Math.Max(0.0, _cardDipH - clampedH);

        _shadowScale.ScaleY = Math.Clamp(clampedH / Math.Max(1.0, _cardDipH), 0.01, 1.0);
        ChromeOuterBorder.Height = clampedH;

        if (_isOpenUpward)
        {
            // 每次赋值新 RectangleGeometry 以通知合成器刷新 Clip；原地修改 Rect 会被视觉树缓存忽略。
            MenuCardContentLayer.Clip = new RectangleGeometry(new Rect(0.0, hiddenH, _cardDipW, clampedH))
            {
                RadiusX = 8.0,
                RadiusY = 8.0
            };
            _itemsTranslate.Y = Math.Min(48.0, hiddenH * 0.36);
        }
        else
        {
            // 向下展开时从顶缘扩展裁剪高度并同步减小条目纵向偏移。
            MenuCardContentLayer.Clip = new RectangleGeometry(new Rect(0.0, 0.0, _cardDipW, clampedH))
            {
                RadiusX = 8.0,
                RadiusY = 8.0
            };
            _itemsTranslate.Y = -Math.Min(36.0, hiddenH * 0.36);
        }
    }

    private void OnOpenAnimFrame(TimeSpan frameTime)
    {
        if (!_animRunning || _closedSilently) return;

        if (!_animHasFirstFrame)
        {
            _animHasFirstFrame = true;
            _animFirstFrameTime = frameTime;
            ApplySlideFrameGeometry(_animStartDipH, eased: 0.0);
            CardStage.Opacity = 0.06;
            RequestAnimationFrame(OnOpenAnimFrame);
            return;
        }

        var elapsedMs = Math.Max(0.0, (frameTime - _animFirstFrameTime).TotalMilliseconds);
        var t = Math.Clamp(elapsedMs / _animDurationMs, 0.0, 1.0);
        var eased = EvaluateFluentDecelerate(t);

        var curH = _animStartDipH + (_cardDipH - _animStartDipH) * eased;
        ApplySlideFrameGeometry(curH, eased);

        var opT = Math.Clamp(t / 0.18, 0.0, 1.0);
        CardStage.Opacity = 1.0 - (1.0 - opT) * (1.0 - opT);

        if (t < 1.0)
        {
            RequestAnimationFrame(OnOpenAnimFrame);
        }
        else
        {
            _animRunning = false;
            ApplySlideFrameGeometry(_cardDipH, eased: 1.0);
            _itemsTranslate.Y = 0.0;
            CardStage.Opacity = 1.0;
        }
    }

    /// <summary>
    /// 求值 CubicBezier(0.22, 1.0, 0.36, 1.0) 减速缓动曲线。
    /// </summary>
    private static double EvaluateFluentDecelerate(double x)
    {
        if (x <= 0.0) return 0.0;
        if (x >= 1.0) return 1.0;

        const double p1x = 0.22;
        const double p1y = 1.0;
        const double p2x = 0.36;
        const double p2y = 1.0;

        // 对给定时间比例 x 用牛顿迭代求解贝塞尔参数 u，再计算 y(u)。
        var u = x;
        for (var i = 0; i < 6; i++)
        {
            var inv = 1.0 - u;
            var curX = 3.0 * inv * inv * u * p1x + 3.0 * inv * u * u * p2x + u * u * u;
            var dx = 3.0 * inv * inv * p1x + 6.0 * inv * u * (p2x - p1x) + 3.0 * u * u * (1.0 - p2x);
            if (Math.Abs(dx) < 1e-6) break;
            u = Math.Clamp(u - (curX - x) / dx, 0.0, 1.0);
        }

        var invU = 1.0 - u;
        return 3.0 * invU * invU * u * p1y + 3.0 * invU * u * u * p2y + u * u * u;
    }

    private (double DipW, double DipH, int WidthPx, int HeightPx) MeasureCardSize(double dpi)
    {
        ItemsContentHost.Width = double.NaN;
        ItemsContentHost.Height = double.NaN;
        ItemsContentHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var desired = ItemsContentHost.DesiredSize;
        var w = Math.Ceiling(Math.Max(ItemsContentHost.MinWidth, desired.Width));
        var h = Math.Ceiling(Math.Max(32.0, desired.Height));
        return (w, h, (int)Math.Ceiling(w * dpi), (int)Math.Ceiling(h * dpi));
    }

    private Screen ResolveScreenContaining(PixelPoint point)
    {
        foreach (var screen in Screens.All)
        {
            if (screen.Bounds.Contains(point))
            {
                return screen;
            }
        }

        return Screens.Primary ?? Screens.All[0];
    }

    private void ApplyCardChrome(bool isDark, bool hasBackdrop)
    {
        if (isDark)
        {
            ChromeOuterBorder.BorderBrush = new SolidColorBrush(Color.Parse("#1AFFFFFF"));
            FallbackSurfaceFill.IsVisible = !hasBackdrop;
            FallbackSurfaceFill.Background = new SolidColorBrush(Color.Parse("#EA262626"));
            ShadowUnderlay.Background = new SolidColorBrush(Color.Parse("#01000000"));
            ShadowUnderlay.BoxShadow = new BoxShadows(
                new BoxShadow { OffsetX = 0, OffsetY = 10, Blur = 28, Spread = 0, Color = Color.Parse("#5C000000") },
                [new BoxShadow { OffsetX = 0, OffsetY = 2, Blur = 8, Spread = 0, Color = Color.Parse("#2E000000") }]);
        }
        else
        {
            ChromeOuterBorder.BorderBrush = new SolidColorBrush(Color.Parse("#14000000"));
            FallbackSurfaceFill.IsVisible = !hasBackdrop;
            FallbackSurfaceFill.Background = new SolidColorBrush(Color.Parse("#EAEAEAEA"));
            ShadowUnderlay.Background = new SolidColorBrush(Color.Parse("#01000000"));
            ShadowUnderlay.BoxShadow = new BoxShadows(
                new BoxShadow { OffsetX = 0, OffsetY = 8, Blur = 24, Spread = 0, Color = Color.Parse("#24000000") },
                [new BoxShadow { OffsetX = 0, OffsetY = 2, Blur = 6, Spread = 0, Color = Color.Parse("#10000000") }]);
        }
    }

    private IBrush ResolvePrimaryTextBrush() =>
        new SolidColorBrush(Color.Parse(ActualThemeVariant == ThemeVariant.Dark ? "#FFFFFFFF" : "#E4000000"));

    private IBrush ResolveIconBrush() =>
        new SolidColorBrush(Color.Parse(ActualThemeVariant == ThemeVariant.Dark ? "#FFFFFFFF" : "#FF161616"));

    private static Geometry? GetOrBuildIconGeometry(string glyph)
    {
        if (IconGeometryCache.TryGetValue(glyph, out var cached))
        {
            return cached;
        }

        var formatted = new FormattedText(
            glyph,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(SuiteUiResources.FluentIconsFontFamily),
            16.5,
            Brushes.Black);
        var geometry = formatted.BuildGeometry(new Point(0, 0));
        IconGeometryCache[glyph] = geometry;
        return geometry;
    }

    private static Control CreateCrispIconControl(string glyph, IBrush iconBrush)
    {
        var geometry = GetOrBuildIconGeometry(glyph);
        if (geometry is null || geometry.Bounds.Width <= 0 || geometry.Bounds.Height <= 0)
        {
            return new TextBlock
            {
                Text = glyph,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 16.5,
                Foreground = iconBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        // 将线性图标字形转为矢量路径并叠加 0.30 dip 描边，缓解小字号亚像素抗锯齿变淡，按几何边界居中。
        const double slotSize = 18.0;
        var bounds = geometry.Bounds;
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = geometry,
            Fill = iconBrush,
            Stroke = iconBrush,
            StrokeThickness = 0.30,
            StrokeJoin = PenLineJoin.Round,
            StrokeLineCap = PenLineCap.Round,
            Stretch = Stretch.None
        };
        Canvas.SetLeft(path, (slotSize - bounds.Width) * 0.5 - bounds.X);
        Canvas.SetTop(path, (slotSize - bounds.Height) * 0.5 - bounds.Y);

        var host = new Canvas
        {
            Width = slotSize,
            Height = slotSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        host.Children.Add(path);
        return host;
    }

    private IBrush ResolveSecondaryTextBrush() =>
        new SolidColorBrush(Color.Parse(ActualThemeVariant == ThemeVariant.Dark ? "#B0FFFFFF" : "#9E000000"));

    private IBrush ResolveHoverBrush(bool pressed)
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        if (pressed)
        {
            return new SolidColorBrush(Color.Parse(isDark ? "#18FFFFFF" : "#16000000"));
        }
        return new SolidColorBrush(Color.Parse(isDark ? "#10FFFFFF" : "#0E000000"));
    }

    private IBrush ResolveSeparatorBrush() =>
        new SolidColorBrush(Color.Parse(ActualThemeVariant == ThemeVariant.Dark ? "#16FFFFFF" : "#14000000"));

    private void OnRootBackgroundPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ReferenceEquals(e.Source, RootShadowHost))
        {
            _session.CloseAll();
            e.Handled = true;
        }
    }

    private void BuildItems()
    {
        ItemsHost.Children.Clear();
        _interactiveRows.Clear();

        var primaryBrush = ResolvePrimaryTextBrush();
        var iconBrush = ResolveIconBrush();
        var secondaryBrush = ResolveSecondaryTextBrush();
        var sepBrush = ResolveSeparatorBrush();

        foreach (var item in _items)
        {
            if (item.Kind == FluentTrayMenuItemKind.Separator)
            {
                ItemsHost.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(-4, 4, -4, 4),
                    Background = sepBrush
                });
                continue;
            }

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("18,*,Auto"),
                ColumnSpacing = 12,
                VerticalAlignment = VerticalAlignment.Center
            };

            Control? leadingControl = item.Kind switch
            {
                FluentTrayMenuItemKind.BrandHeader => new BrandLogoIcon
                {
                    Width = 16,
                    Height = 16,
                    UseBoldSmallVariant = true,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                },
                FluentTrayMenuItemKind.Toggle when item.IsChecked => new Avalonia.Controls.Shapes.Path
                {
                    Data = CheckmarkGeometry,
                    Width = 11,
                    Height = 9.5,
                    Stretch = Stretch.Uniform,
                    Stroke = iconBrush,
                    StrokeThickness = 1.35,
                    StrokeLineCap = PenLineCap.Round,
                    StrokeJoin = PenLineJoin.Round,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                },
                FluentTrayMenuItemKind.Radio when item.IsChecked => new Ellipse
                {
                    Width = 4.5,
                    Height = 4.5,
                    Fill = iconBrush,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                },
                FluentTrayMenuItemKind.Action or FluentTrayMenuItemKind.SubMenu when !string.IsNullOrEmpty(item.IconGlyph) =>
                    CreateCrispIconControl(item.IconGlyph, iconBrush),
                _ => null
            };

            if (leadingControl is not null)
            {
                Grid.SetColumn(leadingControl, 0);
                grid.Children.Add(leadingControl);
            }

            var titleText = new TextBlock
            {
                Text = item.Text,
                FontFamily = MenuFontFamily,
                FontSize = 14,
                FontWeight = item.Kind == FluentTrayMenuItemKind.BrandHeader ? FontWeight.Medium : FontWeight.Normal,
                Foreground = primaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(titleText, 1);
            grid.Children.Add(titleText);

            if (item.Kind == FluentTrayMenuItemKind.SubMenu)
            {
                var chevron = new Avalonia.Controls.Shapes.Path
                {
                    Data = ChevronRightGeometry,
                    Width = 5.5,
                    Height = 10,
                    Stretch = Stretch.Uniform,
                    Stroke = iconBrush,
                    Opacity = 0.78,
                    StrokeThickness = 1.25,
                    StrokeLineCap = PenLineCap.Round,
                    StrokeJoin = PenLineJoin.Round,
                    Margin = new Thickness(24, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(chevron, 2);
                grid.Children.Add(chevron);
            }
            else if (!string.IsNullOrWhiteSpace(item.SecondaryText))
            {
                var secText = new TextBlock
                {
                    Text = item.SecondaryText,
                    FontFamily = MenuFontFamily,
                    FontSize = 12,
                    Foreground = secondaryBrush,
                    Margin = new Thickness(16, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(secText, 2);
                grid.Children.Add(secText);
            }

            var rowBorder = new Border
            {
                Height = 32,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(11, 0, 11, 0),
                Background = Brushes.Transparent,
                Cursor = item.IsEnabled ? new Cursor(StandardCursorType.Hand) : Cursor.Default,
                Opacity = item.IsEnabled ? 1.0 : 0.42,
                IsHitTestVisible = item.IsEnabled,
                Child = grid
            };

            ItemsHost.Children.Add(rowBorder);

            if (!item.IsEnabled) continue;

            var entry = new MenuRowEntry
            {
                Item = item,
                RowBorder = rowBorder
            };
            var rowIndex = _interactiveRows.Count;
            _interactiveRows.Add(entry);

            rowBorder.PointerEntered += (_, _) =>
            {
                entry.IsPointerOver = true;
                _focusedRowIndex = rowIndex;
                RefreshAllRowBackgrounds();
                ScheduleHoverSubMenuAction(entry);
            };

            rowBorder.PointerExited += (_, _) =>
            {
                entry.IsPointerOver = false;
                RefreshAllRowBackgrounds();
            };

            rowBorder.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(rowBorder).Properties.IsLeftButtonPressed)
                {
                    rowBorder.Background = ResolveHoverBrush(pressed: true);
                    e.Handled = true;
                }
            };

            rowBorder.PointerReleased += (_, e) =>
            {
                if (e.InitialPressMouseButton != MouseButton.Left) return;
                e.Handled = true;

                if (entry.Item.Kind == FluentTrayMenuItemKind.SubMenu && entry.Item.Children is { Count: > 0 } children)
                {
                    CancelHoverAction();
                    _session.OpenChild(MenuDepth, children, this, entry.RowBorder);
                }
                else
                {
                    _session.HandleMenuItemActivated(entry.Item.OnClick);
                }
            };
        }
    }

    private void ScheduleHoverSubMenuAction(MenuRowEntry entry)
    {
        _pendingHoverRow = entry;
        _hoverTimer.Stop();
        _hoverTimer.Start();
    }

    private void OnHoverTimerTick(object? sender, EventArgs e)
    {
        _hoverTimer.Stop();
        var target = _pendingHoverRow;
        _pendingHoverRow = null;
        if (_closedSilently || target is null) return;

        if (target.Item.Kind == FluentTrayMenuItemKind.SubMenu && target.Item.Children is { Count: > 0 } children)
        {
            if (!ReferenceEquals(_expandedSubMenuRow, target.RowBorder))
            {
                _session.OpenChild(MenuDepth, children, this, target.RowBorder);
            }
        }
        else if (_expandedSubMenuRow is not null)
        {
            _session.CloseFromDepth(MenuDepth + 1);
        }
    }

    private void RefreshAllRowBackgrounds()
    {
        var hoverBrush = ResolveHoverBrush(pressed: false);
        for (var i = 0; i < _interactiveRows.Count; i++)
        {
            var entry = _interactiveRows[i];
            var highlighted = entry.IsPointerOver ||
                              i == _focusedRowIndex ||
                              ReferenceEquals(_expandedSubMenuRow, entry.RowBorder);
            entry.RowBorder.Background = highlighted ? hoverBrush : Brushes.Transparent;
        }
    }

    private void OnMenuKeyDown(object? sender, KeyEventArgs e)
    {
        if (_interactiveRows.Count == 0 && e.Key != Key.Escape) return;

        switch (e.Key)
        {
            case Key.Escape:
                if (MenuDepth > 0)
                {
                    _session.CloseFromDepth(MenuDepth);
                }
                else
                {
                    _session.CloseAll();
                }
                e.Handled = true;
                break;

            case Key.Down:
                _focusedRowIndex = (_focusedRowIndex + 1 + _interactiveRows.Count) % _interactiveRows.Count;
                RefreshAllRowBackgrounds();
                e.Handled = true;
                break;

            case Key.Up:
                _focusedRowIndex = (_focusedRowIndex - 1 + _interactiveRows.Count) % _interactiveRows.Count;
                RefreshAllRowBackgrounds();
                e.Handled = true;
                break;

            case Key.Right:
                if (_focusedRowIndex >= 0 && _focusedRowIndex < _interactiveRows.Count)
                {
                    var entry = _interactiveRows[_focusedRowIndex];
                    if (entry.Item.Kind == FluentTrayMenuItemKind.SubMenu && entry.Item.Children is { Count: > 0 } children)
                    {
                        CancelHoverAction();
                        _session.OpenChild(MenuDepth, children, this, entry.RowBorder);
                        e.Handled = true;
                    }
                }
                break;

            case Key.Left:
                if (MenuDepth > 0)
                {
                    _session.CloseFromDepth(MenuDepth);
                    e.Handled = true;
                }
                break;

            case Key.Enter:
                if (_focusedRowIndex >= 0 && _focusedRowIndex < _interactiveRows.Count)
                {
                    var entry = _interactiveRows[_focusedRowIndex];
                    if (entry.Item.Kind == FluentTrayMenuItemKind.SubMenu && entry.Item.Children is { Count: > 0 } children)
                    {
                        CancelHoverAction();
                        _session.OpenChild(MenuDepth, children, this, entry.RowBorder);
                    }
                    else
                    {
                        _session.HandleMenuItemActivated(entry.Item.OnClick);
                    }
                    e.Handled = true;
                }
                break;
        }
    }
}
