using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;
using InkGlide.Desktop.Controls;
using InkGlide.Ink.Models;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

public enum ToolFlyoutKind
{
    Pen = 0,
    Eraser = 1,
    Shapes = 2,
    More = 3,
    Gesture = 4
}

public sealed partial class ToolFlyoutPopupWindow : Window
{
    private readonly Stopwatch _animClock = Stopwatch.StartNew();
    private readonly TransformGroup _cardTransform = new();
    private readonly ScaleTransform _cardScale = new(0.45, 0.45);
    private readonly TranslateTransform _cardSlide = new(0, 22);
    private ToolFlyoutKind? _currentKind;
    private double _animProgress;
    private double _animLastMs;
    private bool _animClosing;
    private bool _animRunning;
    private PixelRect _lastAnchorPx;
    private bool _preferHorizontalSide;

    public ToolFlyoutKind? ActiveKind => IsVisible && !_animClosing ? _currentKind : null;

    public event Action? ToolVisualStateChanged;

    public ToolFlyoutPopupWindow()
    {
        InitializeComponent();
        _cardTransform.Children.Add(_cardScale);
        _cardTransform.Children.Add(_cardSlide);
        CardRoot.RenderTransform = _cardTransform;
        CloseBtn.Content = BoardVectorIcons.CreateIcon(BoardVectorIcons.CloseCrossBold, 14, new SolidColorBrush(Color.Parse("#FFDC2626")));

        CardRoot.PointerPressed += (_, e) => e.Handled = true;
        CardRoot.PointerMoved += (_, e) => e.Handled = true;
        CardRoot.PointerReleased += (_, e) => e.Handled = true;

        Closed += (_, _) => _animRunning = false;
    }

    public void ShowOrToggle(ToolFlyoutKind kind, PixelRect anchorWindowPx, bool preferHorizontalSide = false)
    {
        if (IsVisible && !_animClosing && _currentKind == kind)
        {
            Dismiss();
            return;
        }

        _currentKind = kind;
        _lastAnchorPx = anchorWindowPx;
        _preferHorizontalSide = preferHorizontalSide;
        _animClosing = false;
        ApplyThemeSurface();
        RebuildContent(kind);

        var animate = App.CurrentApp.SettingsService.Current.AnimationsEnabled;
        if (!IsVisible)
        {
            _animProgress = animate ? 0.0 : 1.0;
            ApplyPopupAnimFrame(_animProgress);
            Show();
        }

        Dispatcher.UIThread.Post(() =>
        {
            var hwnd = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (hwnd != nint.Zero)
            {
                Win32InteropExtensions.SetNoActivateToolWindow(hwnd);
            }

            PositionSmartlyAroundAnchor(_lastAnchorPx);
            EnsureAboveToolbarAndCanvas();

            if (!animate)
            {
                _animRunning = false;
                _animProgress = 1.0;
                ApplyPopupAnimFrame(1.0);
                return;
            }

            _animClosing = false;
            StartPopupAnimLoop();
        }, DispatcherPriority.Loaded);
    }

    public void Dismiss()
    {
        if (!IsVisible)
        {
            _animRunning = false;
            _currentKind = null;
            return;
        }

        if (!App.CurrentApp.SettingsService.Current.AnimationsEnabled)
        {
            _animRunning = false;
            _animClosing = false;
            _currentKind = null;
            Hide();
            return;
        }

        _animClosing = true;
        StartPopupAnimLoop();
    }

    private void StartPopupAnimLoop()
    {
        _animLastMs = _animClock.Elapsed.TotalMilliseconds;
        if (_animRunning) return;
        _animRunning = true;
        RequestAnimationFrame(OnPopupAnimFrame);
    }

    private void OnPopupAnimFrame(TimeSpan _)
    {
        if (!_animRunning || !IsVisible)
        {
            _animRunning = false;
            return;
        }

        var nowMs = _animClock.Elapsed.TotalMilliseconds;
        var dtSec = Math.Clamp((nowMs - _animLastMs) / 1000.0, 0.004, 0.040);
        _animLastMs = nowMs;

        var durationSec = _animClosing ? 0.20 : 0.28;
        var delta = dtSec / durationSec;
        _animProgress = _animClosing
            ? Math.Max(0.0, _animProgress - delta)
            : Math.Min(1.0, _animProgress + delta);

        ApplyPopupAnimFrame(_animProgress);

        if (_animClosing && _animProgress <= 0.001)
        {
            _animRunning = false;
            _animClosing = false;
            _currentKind = null;
            Hide();
            return;
        }

        if (!_animClosing && _animProgress >= 0.999)
        {
            _animRunning = false;
            ApplyPopupAnimFrame(1.0);
            return;
        }

        RequestAnimationFrame(OnPopupAnimFrame);
    }

    // 打开用 EaseOutBack 产生 5% 过冲回弹，关闭按同一曲线时间倒放呈现先微张再缩回按钮的手感。
    private void ApplyPopupAnimFrame(double progress)
    {
        var p = Math.Clamp(progress, 0.0, 1.0);
        var s = p - 1.0;
        const double back = 1.35;
        var travel = 1.0 + (back + 1.0) * s * s * s + back * s * s;

        const double startScale = 0.42;
        var scale = startScale + (1.0 - startScale) * travel;
        _cardScale.ScaleX = Math.Max(0.15, scale);
        _cardScale.ScaleY = Math.Max(0.15, scale);
        _cardSlide.Y = 22.0 * (1.0 - travel);

        var sine = 0.5 * (1.0 - Math.Cos(p * Math.PI));
        Opacity = 0.20 + 0.80 * sine;
    }

    private void PositionSmartlyAroundAnchor(PixelRect anchorPx)
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        var wa = screen.WorkingArea;
        var scale = screen.Scaling;
        var myW = Math.Max(190, (int)Math.Ceiling(Bounds.Width * scale));
        var myH = Math.Max(160, (int)Math.Ceiling(Bounds.Height * scale));
        var gap = (int)Math.Round(10 * scale);
        var anchorCenterX = anchorPx.X + anchorPx.Width / 2;
        var anchorCenterY = anchorPx.Y + anchorPx.Height / 2;
        var screenCenterX = wa.X + wa.Width / 2;

        int targetX;
        int targetY;

        if (_preferHorizontalSide)
        {
            // 环形悬浮球模式：优先紧贴大圆盘内侧水平方向（球在右半屏贴左侧，球在左半屏贴右侧）并与球心垂直精准居中
            var preferLeft = anchorCenterX >= screenCenterX;
            if (preferLeft && anchorPx.X - myW - gap >= wa.X + 8)
            {
                targetX = anchorPx.X - myW - gap;
                targetY = anchorCenterY - myH / 2;
            }
            else if (!preferLeft && anchorPx.Right + myW + gap <= wa.Right - 8)
            {
                targetX = anchorPx.Right + gap;
                targetY = anchorCenterY - myH / 2;
            }
            else if (anchorPx.X - myW - gap >= wa.X + 8)
            {
                targetX = anchorPx.X - myW - gap;
                targetY = anchorCenterY - myH / 2;
            }
            else if (anchorPx.Right + myW + gap <= wa.Right - 8)
            {
                targetX = anchorPx.Right + gap;
                targetY = anchorCenterY - myH / 2;
            }
            else
            {
                targetX = anchorCenterX - myW / 2;
                targetY = anchorPx.Y - myH - gap >= wa.Y + 8 ? anchorPx.Y - myH - gap : anchorPx.Bottom + gap;
            }
        }
        else
        {
            // 经典底栏模式：优先紧贴条状栏正上方居中
            if (anchorPx.Y - myH - gap >= wa.Y + 8)
            {
                targetX = anchorCenterX - myW / 2;
                targetY = anchorPx.Y - myH - gap;
            }
            else
            {
                targetX = anchorCenterX - myW / 2;
                targetY = anchorPx.Bottom + gap;
            }
        }

        targetX = Math.Clamp(targetX, wa.X + 8, Math.Max(wa.X + 8, wa.Right - myW - 8));
        targetY = Math.Clamp(targetY, wa.Y + 8, Math.Max(wa.Y + 8, wa.Bottom - myH - 8));
        Position = new PixelPoint(targetX, targetY);
    }

    private void EnsureAboveToolbarAndCanvas() => App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();

    private void RebuildContent(ToolFlyoutKind kind)
    {
        BodyHost.Children.Clear();
        CardRoot.MinWidth = kind switch
        {
            ToolFlyoutKind.More => 186,
            ToolFlyoutKind.Gesture => 226,
            ToolFlyoutKind.Shapes => 600,
            _ => 292
        };
        CardRoot.MaxWidth = kind == ToolFlyoutKind.Shapes ? 680 : 388;

        switch (kind)
        {
            case ToolFlyoutKind.Pen:
                HeaderTitleText.Text = "画笔与墨色";
                BuildPenPanel();
                break;

            case ToolFlyoutKind.Eraser:
                HeaderTitleText.Text = "橡皮选项";
                BuildEraserPanel();
                break;

            case ToolFlyoutKind.Shapes:
                HeaderTitleText.Text = "几何";
                BuildShapesPanel();
                break;

            case ToolFlyoutKind.More:
                HeaderTitleText.Text = "更多功能";
                BuildMorePanel();
                break;

            case ToolFlyoutKind.Gesture:
                HeaderTitleText.Text = "手势";
                BuildGesturePanel();
                break;
        }
    }

    private void BuildPenPanel()
    {
        var session = App.CurrentApp.DesktopAnnotationSession;
        var settings = App.CurrentApp.SettingsService.Current;
        var accent = ResolveAccentBrush();

        // 1. 4 枚等宽笔型选择卡（使用原生 accent 类确保常态/悬停/按下均保持主题强调色，不被默认按钮悬停态覆盖变灰）
        var typeGrid = new UniformGrid { Columns = 4 };
        (PenToolType Type, string Name, string Glyph)[] penTypes =
        [
            (PenToolType.HardPen, "硬笔", FluentIcons.PenFilled),
            (PenToolType.SoftPen, "软笔", FluentIcons.CalligraphyPenRegular),
            (PenToolType.Highlighter, "荧光笔", FluentIcons.HighlightFilled),
            (PenToolType.Laser, "激光笔", FluentIcons.FlashFilled)
        ];

        foreach (var (type, name, glyph) in penTypes)
        {
            var isCur = session.ActivePenType == type;
            var btn = CreateSelectableTileButton(isCur, new Thickness(2.5), new Thickness(4, 8), new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = glyph, FontFamily = SuiteUiResources.FluentIconsFontFamily, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = name, FontSize = 11.5, FontWeight = isCur ? FontWeight.SemiBold : FontWeight.Normal, HorizontalAlignment = HorizontalAlignment.Center }
                }
            });
            btn.Click += (_, _) =>
            {
                session.ActivePenType = type;
                session.ActivePenWidthOverride = 0;
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Pen);
                ToolVisualStateChanged?.Invoke();
                RebuildContent(ToolFlyoutKind.Pen);
            };
            typeGrid.Children.Add(btn);
        }
        BodyHost.Children.Add(typeGrid);

        var paletteGrid = new UniformGrid { Columns = 8 };
        foreach (var hex in settings.CustomColorPalette.Take(8))
        {
            if (!Color.TryParse(hex, out var color)) continue;
            var argb = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
            var isCur = session.ActiveColorArgb == argb;

            var innerDot = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Color.Parse("#44888888")),
                BorderThickness = new Thickness(1)
            };
            var outerRing = new Button
            {
                Width = 34,
                Height = 34,
                Margin = new Thickness(2),
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(17),
                Background = Brushes.Transparent,
                BorderBrush = isCur ? accent : Brushes.Transparent,
                BorderThickness = new Thickness(2.2),
                Content = innerDot
            };
            outerRing.Click += (_, _) =>
            {
                session.ActiveColorArgb = argb;
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Pen);
                ToolVisualStateChanged?.Invoke();
                RebuildContent(ToolFlyoutKind.Pen);
            };
            paletteGrid.Children.Add(outerRing);
        }
        BodyHost.Children.Add(paletteGrid);

        // 3. 5 档大屏一键线宽快选圆点 + 精细滑块与实时直径预览
        var isHighlighter = session.ActivePenType == PenToolType.Highlighter;
        var currentWidth = session.ActivePenWidthOverride > 0.5f
            ? session.ActivePenWidthOverride
            : isHighlighter ? (float)settings.HighlighterWidth : (float)settings.HardPenWidth;
        var maxWidth = isHighlighter ? 44.0 : 18.0;
        var presets = isHighlighter ? new[] { 14.0, 20.0, 26.0, 34.0, 42.0 } : new[] { 2.0, 3.5, 5.5, 8.5, 13.0 };

        var penColor = Color.FromArgb(
            255,
            (byte)((session.ActiveColorArgb >> 16) & 0xFF),
            (byte)((session.ActiveColorArgb >> 8) & 0xFF),
            (byte)(session.ActiveColorArgb & 0xFF));

        var previewDot = new Border
        {
            Width = Math.Clamp(currentWidth * 1.4, 6, 26),
            Height = Math.Clamp(currentWidth * 1.4, 6, 26),
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(penColor),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var previewBox = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(8),
            Background = ResolveSubtleBrush(),
            Child = previewDot
        };

        // 计算唯一最接近的一档线宽索引，彻底避免两颗快选圆点同时点亮
        var closestIndex = 0;
        var minDiff = double.MaxValue;
        for (var i = 0; i < presets.Length; i++)
        {
            var diff = Math.Abs(currentWidth - presets[i]);
            if (diff < minDiff)
            {
                minDiff = diff;
                closestIndex = i;
            }
        }

        var quickRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        var quickButtons = new List<(Button Btn, Border Dot)>(presets.Length);

        void UpdateQuickWidthSelection(double w)
        {
            var bestIdx = 0;
            var bestD = double.MaxValue;
            for (var k = 0; k < presets.Length; k++)
            {
                var d = Math.Abs(w - presets[k]);
                if (d < bestD)
                {
                    bestD = d;
                    bestIdx = k;
                }
            }

            for (var k = 0; k < quickButtons.Count; k++)
            {
                var selected = k == bestIdx;
                ApplyAccentSelectionState(quickButtons[k].Btn, selected);
                quickButtons[k].Dot.Background = selected ? Brushes.White : ResolvePrimaryBrush();
            }
        }

        for (var i = 0; i < presets.Length; i++)
        {
            var capturedW = presets[i];
            var dotDia = Math.Clamp(4 + (capturedW / maxWidth) * 14, 5, 18);
            var isSelected = i == closestIndex;
            var dot = new Border
            {
                Width = dotDia,
                Height = dotDia,
                CornerRadius = new CornerRadius(dotDia / 2),
                Background = isSelected ? Brushes.White : ResolvePrimaryBrush()
            };
            var btn = CreateSelectableTileButton(isSelected, new Thickness(0), new Thickness(0), dot);
            btn.Width = 38;
            btn.Height = 32;
            btn.HorizontalAlignment = HorizontalAlignment.Center;
            btn.Click += (_, _) =>
            {
                session.ActivePenWidthOverride = (float)capturedW;
                RebuildContent(ToolFlyoutKind.Pen);
            };
            quickButtons.Add((btn, dot));
            quickRow.Children.Add(btn);
        }
        BodyHost.Children.Add(quickRow);

        var sliderGrid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"), Margin = new Thickness(2, 0) };
        var slider = new Slider
        {
            Minimum = isHighlighter ? 10 : 1.5,
            Maximum = maxWidth,
            Value = Math.Clamp(currentWidth, isHighlighter ? 10 : 1.5, maxWidth),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property != Slider.ValueProperty) return;
            session.ActivePenWidthOverride = (float)slider.Value;
            var d = Math.Clamp(slider.Value * 1.4, 6, 26);
            previewDot.Width = d;
            previewDot.Height = d;
            UpdateQuickWidthSelection(slider.Value);
        };
        sliderGrid.Children.Add(slider);
        Grid.SetColumn(previewBox, 1);
        sliderGrid.Children.Add(previewBox);
        BodyHost.Children.Add(sliderGrid);
    }

    private void BuildEraserPanel()
    {
        var session = App.CurrentApp.DesktopAnnotationSession;
        var accent = ResolveAccentBrush();

        var modeGrid = new UniformGrid { Columns = 3 };
        (EraserToolMode Mode, string Label, Control Icon)[] modes =
        [
            (EraserToolMode.AreaBlock, "黑板擦", BoardVectorIcons.CreateIcon(BoardVectorIcons.Eraser, 19, session.ActiveEraserMode == EraserToolMode.AreaBlock ? Brushes.White : ResolvePrimaryBrush())),
            (EraserToolMode.AreaCircle, "圆形擦", new TextBlock { Text = FluentIcons.CircleFilled, FontFamily = SuiteUiResources.FluentIconsFontFamily, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center }),
            (EraserToolMode.StrokeErase, "线条擦", BoardVectorIcons.CreateIcon(BoardVectorIcons.StrokeEraser, 19, session.ActiveEraserMode == EraserToolMode.StrokeErase ? Brushes.White : ResolvePrimaryBrush()))
        ];

        foreach (var (mode, label, icon) in modes)
        {
            var isCur = session.ActiveEraserMode == mode;
            var btn = CreateSelectableTileButton(isCur, new Thickness(3), new Thickness(6, 10), new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    icon,
                    new TextBlock { Text = label, FontSize = 12, FontWeight = isCur ? FontWeight.SemiBold : FontWeight.Normal, HorizontalAlignment = HorizontalAlignment.Center }
                }
            });
            btn.Click += (_, _) =>
            {
                session.ActiveEraserMode = mode;
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Eraser);
                ToolVisualStateChanged?.Invoke();
                RebuildContent(ToolFlyoutKind.Eraser);
            };
            modeGrid.Children.Add(btn);
        }
        BodyHost.Children.Add(modeGrid);

        // 2. 5 档可视化黑板擦尺寸快选（直接展示递增大小的实体黑板擦轮廓，所见即所得）
        var sizeGrid = new UniformGrid { Columns = 5 };
        var isCircle = session.ActiveEraserMode == EraserToolMode.AreaCircle;
        double[] visualH = [12, 16, 20, 25, 30];
        for (var i = 0; i < 5; i++)
        {
            var lv = i;
            var isCur = session.ActiveEraserSizeLevel == lv;
            var h = visualH[i];
            var w = isCircle ? h : Math.Round(h * 0.68);
            var previewShape = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(isCircle ? h / 2 : 3),
                Background = new SolidColorBrush(Color.Parse("#FFF2EEEB")),
                BorderBrush = new SolidColorBrush(Color.Parse("#FF9E9E9E")),
                BorderThickness = new Thickness(1)
            };

            var btn = CreateSelectableTileButton(isCur, new Thickness(2.5), new Thickness(0), previewShape);
            btn.Height = 44;
            btn.Click += (_, _) =>
            {
                session.ActiveEraserSizeLevel = lv;
                App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Eraser);
                RebuildContent(ToolFlyoutKind.Eraser);
            };
            sizeGrid.Children.Add(btn);
        }
        BodyHost.Children.Add(sizeGrid);

        BodyHost.Children.Add(BuildClearAndUndoRow());
    }

    private Control BuildClearAndUndoRow()
    {
        var normalBg = new SolidColorBrush(Color.Parse("#FFDC2626"));
        var hoverBg = new SolidColorBrush(Color.Parse("#FFB91C1C"));
        var pressedBg = new SolidColorBrush(Color.Parse("#FF991B1B"));

        var clearBtn = new Border
        {
            Height = 42,
            CornerRadius = new CornerRadius(10),
            Background = normalBg,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = FluentIcons.DeleteFilled,
                        FontFamily = SuiteUiResources.FluentIconsFontFamily,
                        FontSize = 15,
                        Foreground = Brushes.White,
                        VerticalAlignment = VerticalAlignment.Center
                    },
                    new TextBlock
                    {
                        Text = "清空全部批注",
                        FontSize = 13,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = Brushes.White,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                }
            }
        };
        clearBtn.PointerEntered += (_, _) => clearBtn.Background = hoverBg;
        clearBtn.PointerExited += (_, _) => clearBtn.Background = normalBg;
        clearBtn.PointerPressed += (_, e) =>
        {
            if (e.Pointer.Type == Avalonia.Input.PointerType.Mouse &&
                !e.GetCurrentPoint(clearBtn).Properties.IsLeftButtonPressed)
            {
                return;
            }
            clearBtn.Background = pressedBg;
            e.Handled = true;
            App.CurrentApp.ClearDesktopAnnotation();
            Dismiss();
        };

        var undoBtn = new Button
        {
            Width = 42,
            Height = 42,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            Background = ResolveSubtleBrush(),
            BorderThickness = new Thickness(0),
            Content = new TextBlock
            {
                Text = FluentIcons.ArrowUndoRegular,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 17,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        undoBtn.Click += (_, _) => App.CurrentApp.UndoDesktopAnnotation();

        var row = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,8,Auto") };
        row.Children.Add(clearBtn);
        Grid.SetColumn(undoBtn, 2);
        row.Children.Add(undoBtn);
        return row;
    }

    private void BuildShapesPanel()
    {
        var session = App.CurrentApp.DesktopAnnotationSession;
        var settings = App.CurrentApp.SettingsService.Current;

        StackPanel BuildGeoRow((GeometricShapeKind Kind, string Label)[] items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var (kind, name) in items)
            {
                var isCur = session.ActiveShapeKind == kind && session.ActiveTool == CanvasWorkTool.Shape;
                var fg = isCur ? Brushes.White : ResolvePrimaryBrush();
                var btn = CreateSelectableTileButton(isCur, new Thickness(1), new Thickness(2, 4), new StackPanel
                {
                    Spacing = 3,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        GeometryPreviewIcons.CreatePreview(kind, 24, fg),
                        new TextBlock { Text = name, FontSize = 10.5, Foreground = fg, HorizontalAlignment = HorizontalAlignment.Center }
                    }
                });
                btn.Width = 56;
                btn.Height = 52;
                btn.Click += (_, _) =>
                {
                    session.ActiveShapeKind = kind;
                    App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Shape);
                    ToolVisualStateChanged?.Invoke();
                    Dismiss();
                };
                row.Children.Add(btn);
            }
            return row;
        }

        BodyHost.Children.Add(BuildGeoRow(GeometryPreviewIcons.Row1Plane));
        BodyHost.Children.Add(BuildGeoRow(GeometryPreviewIcons.Row2Analytic));

        var row3 = BuildGeoRow(GeometryPreviewIcons.Row3Solid);
        var centerRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 4, 0)
        };
        centerRow.Children.Add(new TextBlock
        {
            Text = "绘制圆时显示圆心标记",
            FontSize = 12,
            Foreground = ResolvePrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        });
        var toggle = new ToggleSwitch
        {
            IsChecked = settings.ShapeShowCircleCenter,
            OnContent = "",
            OffContent = "",
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        toggle.IsCheckedChanged += (_, _) =>
        {
            var clone = settings.Clone();
            clone.ShapeShowCircleCenter = toggle.IsChecked == true;
            _ = App.CurrentApp.SettingsService.SaveAsync(clone, ["ink.shapeShowCircleCenter"]);
        };
        centerRow.Children.Add(toggle);
        row3.Children.Add(centerRow);
        BodyHost.Children.Add(row3);
    }

    private void BuildMorePanel()
    {
        var fg = ResolvePrimaryBrush();
        var grid = new UniformGrid { Columns = 3 };
        (string Title, string IconPath, Action Action)[] tools =
        [
            ("计时器", BoardVectorIcons.MenuTimer, () => App.CurrentApp.ShowFRandomWindow("timer")),
            ("随机抽", BoardVectorIcons.MenuRandomDraw, () => App.CurrentApp.ShowFRandomWindow("rollcall")),
            ("单次抽", BoardVectorIcons.MenuSingleDraw, () => _ = App.CurrentApp.TriggerQuickPickAsync(1)),
            ("保存", BoardVectorIcons.MenuSave, () => App.CurrentApp.SaveDesktopAnnotationUInk()),
            ("打开...", BoardVectorIcons.MenuOpen, () => App.CurrentApp.OpenWhiteboard()),
            ("导出", BoardVectorIcons.MenuExport, () => App.CurrentApp.ExportDesktopAnnotationPng()),
            ("截屏", BoardVectorIcons.MenuScreenshot, () => App.CurrentApp.StartScreenCapture()),
            ("悬浮球", BoardVectorIcons.MenuRadialBall, () =>
            {
                var s = App.CurrentApp.SettingsService.Current.Clone();
                s.ToolbarMode = ToolbarMode.RadialBall;
                _ = App.CurrentApp.SettingsService.SaveAsync(s, ["appearance.toolbarMode"]);
            }),
            ("设置", BoardVectorIcons.MenuSettings, () => App.CurrentApp.ShowSettingsWindow())
        ];

        foreach (var (title, iconPath, action) in tools)
        {
            var btn = new Button
            {
                Width = 56,
                Height = 58,
                Margin = new Thickness(1.5),
                Padding = new Thickness(2, 4),
                CornerRadius = new CornerRadius(5),
                Background = Brushes.Transparent,
                Foreground = fg,
                BorderThickness = new Thickness(0),
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = new StackPanel
                {
                    Spacing = 4,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        BoardVectorIcons.CreateIcon(iconPath, 26, fg),
                        new TextBlock { Text = title, FontSize = 12.5, Foreground = fg, HorizontalAlignment = HorizontalAlignment.Center }
                    }
                }
            };
            var act = action;
            btn.Click += (_, _) =>
            {
                Dismiss();
                act();
            };
            grid.Children.Add(btn);
        }
        BodyHost.Children.Add(grid);
    }

    private void BuildGesturePanel()
    {
        var s = App.CurrentApp.SettingsService.Current;
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(4, 2) };

        panel.Children.Add(CreateGestureSwitchRow(
            BoardVectorIcons.Gesture,
            "多指书写",
            s.MultiTouchWriteEnabled,
            v =>
            {
                var clone = App.CurrentApp.SettingsService.Current.Clone();
                clone.MultiTouchWriteEnabled = v;
                if (v)
                {
                    clone.TwoFingerTranslateEnabled = false;
                    clone.TwoFingerZoomEnabled = false;
                    clone.TwoFingerRotateEnabled = false;
                    clone.TwoFingerPanZoom = false;
                }
                _ = App.CurrentApp.SettingsService.SaveAsync(
                    clone,
                    ["ink.multiTouchWriteEnabled", "ink.gestures.twoFingerTranslate", "ink.gestures.twoFingerZoom", "ink.gestures.twoFingerRotate", "ink.gestures.twoFingerPanZoom"]);
                ToolVisualStateChanged?.Invoke();
                Dispatcher.UIThread.Post(() =>
                {
                    if (_currentKind == ToolFlyoutKind.Gesture && IsVisible && !_animClosing)
                    {
                        RebuildContent(ToolFlyoutKind.Gesture);
                    }
                });
            }));

        panel.Children.Add(CreateGestureSwitchRow(
            BoardVectorIcons.Roaming,
            "双指移动",
            s.TwoFingerTranslateEnabled,
            v => SaveTwoFingerGestureOption(m => m.TwoFingerTranslateEnabled = v, "ink.gestures.twoFingerTranslate", v)));

        panel.Children.Add(CreateGestureSwitchRow(
            FluentIcons.ZoomInFilled,
            "双指缩放",
            s.TwoFingerZoomEnabled,
            v => SaveTwoFingerGestureOption(m => m.TwoFingerZoomEnabled = v, "ink.gestures.twoFingerZoom", v),
            isFontIcon: true));

        panel.Children.Add(CreateGestureSwitchRow(
            BoardVectorIcons.BoothRotate,
            "双指旋转",
            s.TwoFingerRotateEnabled,
            v => SaveTwoFingerGestureOption(m => m.TwoFingerRotateEnabled = v, "ink.gestures.twoFingerRotate", v)));

        BodyHost.Children.Add(panel);
    }

    private void SaveTwoFingerGestureOption(Action<InkGlideSettings> mutator, string changedKey, bool enabled)
    {
        var clone = App.CurrentApp.SettingsService.Current.Clone();
        mutator(clone);
        if (enabled)
        {
            clone.MultiTouchWriteEnabled = false;
        }
        clone.TwoFingerPanZoom = clone.TwoFingerTranslateEnabled || clone.TwoFingerZoomEnabled || clone.TwoFingerRotateEnabled;

        _ = App.CurrentApp.SettingsService.SaveAsync(
            clone,
            [changedKey, "ink.multiTouchWriteEnabled", "ink.gestures.twoFingerPanZoom"]);
        ToolVisualStateChanged?.Invoke();
        Dispatcher.UIThread.Post(() =>
        {
            if (_currentKind == ToolFlyoutKind.Gesture && IsVisible && !_animClosing)
            {
                RebuildContent(ToolFlyoutKind.Gesture);
            }
        });
    }

    private Grid CreateGestureSwitchRow(
        string iconDataOrGlyph,
        string label,
        bool isChecked,
        Action<bool> onChanged,
        bool isFontIcon = false)
    {
        var row = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("22,*,Auto"),
            Margin = new Thickness(4, 2)
        };

        var fg = ResolvePrimaryBrush();
        Control iconControl = isFontIcon
            ? new TextBlock
            {
                Text = iconDataOrGlyph,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 17,
                Foreground = fg,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
            : BoardVectorIcons.CreateIcon(iconDataOrGlyph, 18, fg);
        row.Children.Add(iconControl);

        var title = new TextBlock
        {
            Text = label,
            FontSize = 13,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 14, 0)
        };
        Grid.SetColumn(title, 1);
        row.Children.Add(title);

        var toggle = new ToggleSwitch
        {
            IsChecked = isChecked,
            OnContent = "",
            OffContent = "",
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        toggle.IsCheckedChanged += (_, _) => onChanged(toggle.IsChecked == true);
        Grid.SetColumn(toggle, 2);
        row.Children.Add(toggle);

        return row;
    }

    private Button CreateSelectableTileButton(bool isSelected, Thickness margin, Thickness padding, Control content)
    {
        var btn = new Button
        {
            Margin = margin,
            Padding = padding,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(0),
            Content = content
        };
        ApplyAccentSelectionState(btn, isSelected);
        return btn;
    }

    private void ApplyAccentSelectionState(Button btn, bool isSelected)
    {
        if (isSelected)
        {
            if (!btn.Classes.Contains("accent")) btn.Classes.Add("accent");
            btn.ClearValue(BackgroundProperty);
            btn.ClearValue(ForegroundProperty);
        }
        else
        {
            btn.Classes.Remove("accent");
            btn.Background = ResolveSubtleBrush();
            btn.Foreground = ResolvePrimaryBrush();
        }
    }

    private void ApplyThemeSurface()
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        CardRoot.Background = new SolidColorBrush(isDark ? Color.Parse("#FF1E1F22") : Color.Parse("#FFF4F4F6"));
        CardRoot.BorderBrush = new SolidColorBrush(Color.Parse("#FF2563EB"));
        InnerFrame.Background = new SolidColorBrush(isDark ? Color.Parse("#FF2A2B30") : Color.Parse("#FFFFFFFF"));
        InnerFrame.BorderBrush = new SolidColorBrush(isDark ? Color.Parse("#FF3F4046") : Color.Parse("#FFE2E4E9"));
        HeaderTitleText.Foreground = new SolidColorBrush(isDark ? Color.Parse("#FF60A5FA") : Color.Parse("#FF2563EB"));
    }

    private IBrush ResolveAccentBrush()
    {
        if (App.CurrentApp.TryFindResource("SystemAccentColor", ActualThemeVariant, out var obj) && obj is Color c)
        {
            return new SolidColorBrush(c);
        }
        return new SolidColorBrush(Color.Parse("#FF0078D4"));
    }

    private IBrush ResolvePrimaryBrush() =>
        ActualThemeVariant == ThemeVariant.Dark
            ? new SolidColorBrush(Color.Parse("#FFF3F6FA"))
            : new SolidColorBrush(Color.Parse("#FF1C2430"));

    private IBrush ResolveSubtleBrush() =>
        ActualThemeVariant == ThemeVariant.Dark
            ? new SolidColorBrush(Color.Parse("#1FFFFFFF"))
            : new SolidColorBrush(Color.Parse("#12000000"));

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Dismiss();
}
