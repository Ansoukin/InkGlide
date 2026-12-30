using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;
using InkGlide.Desktop.Controls;
using InkGlide.Ink.Models;

namespace InkGlide.Desktop.Views;

public sealed partial class WhiteboardWindow
{
    private void RebuildSelectionActionBar()
    {
        SelectionActionHost.Children.Clear();
        var fg = new SolidColorBrush(_useLightBarTheme ? BarLightFg : BarDarkFg);
        var dangerFg = new SolidColorBrush(Color.Parse("#FFDC2626"));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelClone, 19, fg),
            "克隆",
            () =>
            {
                ActiveSession.CloneSelection();
                _surface.RequestImmediateRepaint();
                UpdateSelectionActionBarLayout();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelCloneNewPage, 19, fg),
            _isBoothMode ? "发送到自由白板" : "克隆到新页面",
            OnCloneSelectionToNewPageAction));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateRotateBadgeIcon("45", fg),
            "顺时针旋转 45°",
            () =>
            {
                ActiveSession.RotateSelectionByDegrees(45f);
                _surface.RequestImmediateRepaint();
                UpdateSelectionActionBarLayout();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateRotateBadgeIcon("90", fg),
            "顺时针旋转 90°",
            () =>
            {
                ActiveSession.RotateSelectionByDegrees(90f);
                _surface.RequestImmediateRepaint();
                UpdateSelectionActionBarLayout();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelFlipH, 19, fg),
            "水平翻转",
            () =>
            {
                ActiveSession.FlipSelectionHorizontal();
                _surface.RequestImmediateRepaint();
                UpdateSelectionActionBarLayout();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelFlipV, 19, fg),
            "垂直翻转",
            () =>
            {
                ActiveSession.FlipSelectionVertical();
                _surface.RequestImmediateRepaint();
                UpdateSelectionActionBarLayout();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelDelete, 19, dangerFg),
            "删除选中内容",
            () =>
            {
                SelectionMoreCard.IsVisible = false;
                ActiveSession.DeleteSelection();
                _surface.RequestImmediateRepaint();
                UpdateSelectionActionBarLayout();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelMore, 19, fg),
            "更多操作（换色 / 取消选中）",
            ToggleSelectionMoreCard));
    }

    private Button CreateSelectionActionButton(Control icon, string tooltip, Action onClick)
    {
        var btn = new Button
        {
            Width = 36,
            Height = 36,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(7),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = icon
        };
        ToolTip.SetTip(btn, tooltip);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void OnCloneSelectionToNewPageAction()
    {
        SelectionMoreCard.IsVisible = false;
        if (_isBoothMode)
        {
            var bytes = _booth.ExportCompositePngBytes();
            SwitchWorkMode(enterBooth: false, restartCameraIfNeeded: false);
            AddNewWhiteboardPageWithCurrentDefaults();
            _whiteboardSession.InsertImage(bytes, 1180f, 664f, $"booth_{DateTime.Now:HHmmss}.png");
            SyncBarThemeWithBackground();
            RefreshAllIndicators();
            _surface.RequestImmediateRepaint();
            ShowToast("已将当前展台批注画面克隆到新白板页");
            return;
        }

        if (_whiteboardSession.CloneSelectionToNewPage())
        {
            SyncBarThemeWithBackground();
            RefreshAllIndicators();
            UpdateSelectionActionBarLayout();
            _surface.RequestImmediateRepaint();
            ShowToast($"已克隆选中内容到第 {_whiteboardSession.CurrentPageIndex + 1} 页");
        }
    }

    private void ToggleSelectionMoreCard()
    {
        if (SelectionMoreCard.IsVisible)
        {
            SelectionMoreCard.IsVisible = false;
            return;
        }

        SelectionMoreHost.Children.Clear();
        SelectionMoreHost.Children.Add(new TextBlock
        {
            Text = "批量修改选中墨色",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = ResolvePopupPrimaryBrush(),
            Opacity = 0.78
        });

        var palette = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        foreach (var hex in App.CurrentApp.SettingsService.Current.CustomColorPalette.Take(8))
        {
            if (!Color.TryParse(hex, out var c)) continue;
            var argb = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
            var dotBtn = new Button
            {
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(c),
                BorderBrush = new SolidColorBrush(Color.Parse("#66888888")),
                BorderThickness = new Thickness(1)
            };
            dotBtn.Click += (_, _) =>
            {
                ActiveSession.RecolorSelection(argb);
                _surface.RequestImmediateRepaint();
                SelectionMoreCard.IsVisible = false;
            };
            palette.Children.Add(dotBtn);
        }
        SelectionMoreHost.Children.Add(palette);

        var clearSelBtn = CreatePopupActionButton(FluentIcons.DismissRegular, "取消选择", () =>
        {
            ActiveSession.ClearSelection();
            SelectionMoreCard.IsVisible = false;
            UpdateSelectionActionBarLayout();
            _surface.RequestImmediateRepaint();
        });
        SelectionMoreHost.Children.Add(clearSelBtn);

        SelectionMoreCard.IsVisible = true;
        Dispatcher.UIThread.Post(PositionSelectionMoreCard, DispatcherPriority.Render);
    }

    private void UpdateSelectionActionBarLayout()
    {
        var session = ActiveSession;
        if (!session.HasSelectedElements ||
            session.IsSelectionInteracting ||
            !session.TryGetSelectionScreenBounds(out var left, out var top, out var right, out var bottom))
        {
            SelectionActionBar.IsVisible = false;
            SelectionMoreCard.IsVisible = false;
            return;
        }

        SelectionActionBar.IsVisible = true;
        var barW = SelectionActionBar.Bounds.Width > 1 ? SelectionActionBar.Bounds.Width : 316.0;
        var barH = SelectionActionBar.Bounds.Height > 1 ? SelectionActionBar.Bounds.Height : 44.0;
        var winW = Math.Max(400.0, RootGrid.Bounds.Width);
        var winH = Math.Max(300.0, RootGrid.Bounds.Height);

        var targetX = Math.Clamp((left + right) * 0.5 - barW * 0.5, 10, Math.Max(10, winW - barW - 10));
        var maxBottomY = winH - 66 - barH;
        double targetY = bottom + 12.0;
        if (targetY > maxBottomY)
        {
            // 若选区贴近底栏，优先移至选区旋转柄上方，再不行则紧贴底栏之上
            double aboveY = top - 44.0 - barH;
            targetY = aboveY >= 12.0 ? aboveY : Math.Max(12.0, maxBottomY);
        }

        Canvas.SetLeft(SelectionActionBar, Math.Round(targetX));
        Canvas.SetTop(SelectionActionBar, Math.Round(targetY));

        if (SelectionMoreCard.IsVisible)
        {
            PositionSelectionMoreCard();
        }
    }

    private void PositionSelectionMoreCard()
    {
        var barX = Canvas.GetLeft(SelectionActionBar);
        var barY = Canvas.GetTop(SelectionActionBar);
        var barW = SelectionActionBar.Bounds.Width > 1 ? SelectionActionBar.Bounds.Width : 316.0;
        var cardW = SelectionMoreCard.Bounds.Width > 1 ? SelectionMoreCard.Bounds.Width : 240.0;
        var cardH = SelectionMoreCard.Bounds.Height > 1 ? SelectionMoreCard.Bounds.Height : 96.0;
        var winW = Math.Max(400.0, RootGrid.Bounds.Width);

        var x = Math.Clamp(barX + barW - cardW, 10, Math.Max(10, winW - cardW - 10));
        var y = barY - cardH - 8;
        if (y < 10) y = barY + 50;

        Canvas.SetLeft(SelectionMoreCard, Math.Round(x));
        Canvas.SetTop(SelectionMoreCard, Math.Round(y));
    }

    private void TogglePopup(BoardPopupKind kind)
    {
        if (_activePopup == kind && !_popupAnimClosing)
        {
            CloseActivePopup();
            return;
        }

        _activePopup = kind;
        _toolsSubView = null;
        _popupAnimClosing = false;
        BuildPopupContent(kind);

        var animate = App.CurrentApp.SettingsService.Current.AnimationsEnabled;
        if (!ActivePopupCard.IsVisible)
        {
            _popupAnimProgress = animate ? 0.0 : 1.0;
            ApplyBoardPopupAnimFrame(_popupAnimProgress);
            ActivePopupCard.IsVisible = true;
        }

        Dispatcher.UIThread.Post(() =>
        {
            PositionPopupOverAnchor(kind);
            if (!animate)
            {
                _popupAnimRunning = false;
                _popupAnimProgress = 1.0;
                ApplyBoardPopupAnimFrame(1.0);
                return;
            }

            StartBoardPopupAnimLoop();
        }, DispatcherPriority.Render);
        RefreshAllIndicators();
    }

    private void CloseActivePopup()
    {
        _activePopup = BoardPopupKind.None;
        _toolsSubView = null;
        if (!ActivePopupCard.IsVisible)
        {
            _popupAnimRunning = false;
            _popupAnimClosing = false;
            RefreshAllIndicators();
            return;
        }

        if (!App.CurrentApp.SettingsService.Current.AnimationsEnabled)
        {
            _popupAnimRunning = false;
            _popupAnimClosing = false;
            ActivePopupCard.IsVisible = false;
            RefreshAllIndicators();
            return;
        }

        _popupAnimClosing = true;
        StartBoardPopupAnimLoop();
        RefreshAllIndicators();
    }

    private void StartBoardPopupAnimLoop()
    {
        _popupAnimLastMs = _popupClock.Elapsed.TotalMilliseconds;
        if (_popupAnimRunning) return;
        _popupAnimRunning = true;
        RequestAnimationFrame(OnBoardPopupAnimFrame);
    }

    private void OnBoardPopupAnimFrame(TimeSpan _)
    {
        if (!_popupAnimRunning || !ActivePopupCard.IsVisible)
        {
            _popupAnimRunning = false;
            return;
        }

        var nowMs = _popupClock.Elapsed.TotalMilliseconds;
        var dtSec = Math.Clamp((nowMs - _popupAnimLastMs) / 1000.0, 0.004, 0.040);
        _popupAnimLastMs = nowMs;

        var durationSec = _popupAnimClosing ? 0.18 : 0.26;
        var delta = dtSec / durationSec;
        _popupAnimProgress = _popupAnimClosing
            ? Math.Max(0.0, _popupAnimProgress - delta)
            : Math.Min(1.0, _popupAnimProgress + delta);

        ApplyBoardPopupAnimFrame(_popupAnimProgress);

        if (_popupAnimClosing && _popupAnimProgress <= 0.001)
        {
            _popupAnimRunning = false;
            _popupAnimClosing = false;
            ActivePopupCard.IsVisible = false;
            return;
        }

        if (!_popupAnimClosing && _popupAnimProgress >= 0.999)
        {
            _popupAnimRunning = false;
            ApplyBoardPopupAnimFrame(1.0);
            return;
        }

        RequestAnimationFrame(OnBoardPopupAnimFrame);
    }

    private void ApplyBoardPopupAnimFrame(double progress)
    {
        var p = Math.Clamp(progress, 0.0, 1.0);
        var s = p - 1.0;
        const double back = 1.30;
        var travel = 1.0 + (back + 1.0) * s * s * s + back * s * s;

        const double startScale = 0.46;
        var scale = startScale + (1.0 - startScale) * travel;
        _popupScale.ScaleX = Math.Max(0.15, scale);
        _popupScale.ScaleY = Math.Max(0.15, scale);
        _popupTranslate.Y = 18.0 * (1.0 - travel);

        var sine = 0.5 * (1.0 - Math.Cos(p * Math.PI));
        ActivePopupCard.Opacity = 0.20 + 0.80 * sine;
    }

    private string ResolvePopupAnchorKey(BoardPopupKind kind) => kind switch
    {
        BoardPopupKind.Gesture => "gesture",
        BoardPopupKind.Background => "background",
        BoardPopupKind.Pen => "pen",
        BoardPopupKind.Roaming => "roaming",
        BoardPopupKind.Eraser => "eraser",
        BoardPopupKind.Shapes => "shapes",
        BoardPopupKind.Tools => "tools",
        BoardPopupKind.PagesLeft => "pageInfo.left",
        BoardPopupKind.PagesRight => "pageInfo.right",
        BoardPopupKind.BoothMenu => "booth.menu",
        BoardPopupKind.BoothAlbum => "album.right",
        _ => "pen"
    };

    private void PositionPopupOverAnchor(BoardPopupKind kind)
    {
        if (RootGrid.Bounds.Width <= 0) return;

        var anchorKey = ResolvePopupAnchorKey(kind);
        var popupWidth = ActivePopupCard.Bounds.Width > 1
            ? ActivePopupCard.Bounds.Width
            : ActivePopupCard.DesiredSize.Width;
        if (popupWidth < 150) popupWidth = 200;

        double targetX;
        if (_tileMap.TryGetValue(anchorKey, out var tile) &&
            tile.RootBorder.TranslatePoint(new Point(tile.RootBorder.Bounds.Width * 0.5, 0), RootGrid) is { } anchorCenter)
        {
            targetX = anchorCenter.X - popupWidth * 0.5;
        }
        else
        {
            targetX = (RootGrid.Bounds.Width - popupWidth) * 0.5;
        }

        var maxLeft = Math.Max(8, RootGrid.Bounds.Width - popupWidth - 8);
        _popupTranslate.X = Math.Round(Math.Clamp(targetX, 8, maxLeft));
    }

    private void BuildPopupContent(BoardPopupKind kind)
    {
        PopupBodyHost.Children.Clear();
        ActivePopupCard.MaxWidth = kind == BoardPopupKind.Shapes ? 680 : 420;
        ActivePopupCard.MinWidth = kind switch
        {
            BoardPopupKind.Gesture => 192,
            BoardPopupKind.Tools => 186,
            BoardPopupKind.Eraser => 236,
            BoardPopupKind.Shapes => 600,
            BoardPopupKind.BoothMenu => 300,
            BoardPopupKind.BoothAlbum => 320,
            _ => 248
        };

        switch (kind)
        {
            case BoardPopupKind.Gesture:
                PopupHeaderTitle.Text = "手势";
                BuildGesturePopup();
                break;

            case BoardPopupKind.Background:
                PopupHeaderTitle.Text = "背景";
                BuildBackgroundPopup();
                break;

            case BoardPopupKind.Pen:
                PopupHeaderTitle.Text = "画笔与墨色";
                BuildPenPopup();
                break;

            case BoardPopupKind.Roaming:
                PopupHeaderTitle.Text = "漫游";
                BuildRoamingPopup();
                break;

            case BoardPopupKind.Eraser:
                PopupHeaderTitle.Text = "橡皮选项";
                BuildEraserPopup();
                break;

            case BoardPopupKind.Shapes:
                PopupHeaderTitle.Text = "几何";
                BuildShapesPopup();
                break;

            case BoardPopupKind.Tools:
                PopupHeaderTitle.Text = _toolsSubView switch
                {
                    "export" => "导出板书",
                    "display" => "显示与视口",
                    _ => "更多功能"
                };
                BuildToolsPopup();
                break;

            case BoardPopupKind.PagesLeft:
            case BoardPopupKind.PagesRight:
                PopupHeaderTitle.Text = $"页面（{_whiteboardSession.CurrentPageIndex + 1}/{_whiteboardSession.Pages.Count}）";
                BuildPagesPopup();
                break;

            case BoardPopupKind.BoothMenu:
                PopupHeaderTitle.Text = "视频展台";
                BuildBoothMenuPopup();
                break;

            case BoardPopupKind.BoothAlbum:
                PopupHeaderTitle.Text = $"展台相册（{_booth.PhotoPages.Count} 张）";
                BuildBoothAlbumPopup();
                break;
        }
    }

    private void BuildGesturePopup()
    {
        var s = App.CurrentApp.SettingsService.Current;

        PopupBodyHost.Children.Add(CreateGestureSwitchRow(
            BoardVectorIcons.Gesture,
            "多指书写",
            s.MultiTouchWriteEnabled,
            v =>
            {
                _ = App.CurrentApp.SettingsService.SaveAsync(CloneAndMutate(m =>
                {
                    m.MultiTouchWriteEnabled = v;
                    if (v)
                    {
                        m.TwoFingerTranslateEnabled = false;
                        m.TwoFingerZoomEnabled = false;
                        m.TwoFingerRotateEnabled = false;
                        m.TwoFingerPanZoom = false;
                    }
                }), ["ink.multiTouchWriteEnabled", "ink.gestures.twoFingerTranslate", "ink.gestures.twoFingerZoom", "ink.gestures.twoFingerRotate"]);
                Dispatcher.UIThread.Post(() =>
                {
                    if (_activePopup == BoardPopupKind.Gesture) BuildPopupContent(BoardPopupKind.Gesture);
                });
            }));

        PopupBodyHost.Children.Add(CreateGestureSwitchRow(
            BoardVectorIcons.Roaming,
            "双指移动",
            s.TwoFingerTranslateEnabled,
            v => SaveTwoFingerGestureFlag(m => m.TwoFingerTranslateEnabled = v, "ink.gestures.twoFingerTranslate", v)));

        PopupBodyHost.Children.Add(CreateGestureSwitchRow(
            FluentIcons.ZoomInFilled,
            "双指缩放",
            s.TwoFingerZoomEnabled,
            v => SaveTwoFingerGestureFlag(m => m.TwoFingerZoomEnabled = v, "ink.gestures.twoFingerZoom", v),
            isFontIcon: true));

        PopupBodyHost.Children.Add(CreateGestureSwitchRow(
            BoardVectorIcons.BoothRotate,
            "双指旋转",
            s.TwoFingerRotateEnabled,
            v => SaveTwoFingerGestureFlag(m => m.TwoFingerRotateEnabled = v, "ink.gestures.twoFingerRotate", v)));
    }

    private void SaveTwoFingerGestureFlag(Action<InkGlideSettings> setter, string changedKey, bool enabled)
    {
        _ = App.CurrentApp.SettingsService.SaveAsync(CloneAndMutate(m =>
        {
            setter(m);
            if (enabled)
            {
                m.MultiTouchWriteEnabled = false;
            }
            m.TwoFingerPanZoom = m.TwoFingerTranslateEnabled || m.TwoFingerZoomEnabled || m.TwoFingerRotateEnabled;
        }), [changedKey, "ink.multiTouchWriteEnabled", "ink.gestures.twoFingerPanZoom"]);

        Dispatcher.UIThread.Post(() =>
        {
            if (_activePopup == BoardPopupKind.Gesture) BuildPopupContent(BoardPopupKind.Gesture);
        });
    }

    private Grid CreateGestureSwitchRow(string iconDataOrGlyph, string label, bool isChecked, Action<bool> onChanged, bool isFontIcon = false)
    {
        var row = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("22,*,Auto"),
            Margin = new Thickness(4, 1)
        };

        Control iconControl = isFontIcon
            ? new TextBlock
            {
                Text = iconDataOrGlyph,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 17,
                Foreground = ResolvePopupPrimaryBrush(),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
            : BoardVectorIcons.CreateIcon(iconDataOrGlyph, 18, ResolvePopupPrimaryBrush());
        row.Children.Add(iconControl);

        var title = new TextBlock
        {
            Text = label,
            FontSize = 13,
            Foreground = ResolvePopupPrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7, 0, 12, 0)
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

    private void BuildBackgroundPopup()
    {
        PopupBodyHost.Children.Add(CreatePopupSectionLabel("教学底板样式"));
        var bgGrid = new UniformGrid { Columns = 4 };
        (WhiteboardBackgroundPreset Preset, string Name, Color Swatch)[] bgs =
        [
            (WhiteboardBackgroundPreset.ClassicChalkGreen, "黑板绿", Color.Parse("#FF162924")),
            (WhiteboardBackgroundPreset.PureWhite, "纯净白", Color.Parse("#FFFFFFFF")),
            (WhiteboardBackgroundPreset.WarmEyeCare, "护眼米", Color.Parse("#FFF6F1E2")),
            (WhiteboardBackgroundPreset.DeepDark, "深邃黑", Color.Parse("#FF16191F"))
        ];

        foreach (var (preset, name, swatch) in bgs)
        {
            var isCur = _whiteboardSession.CurrentPage.Background == preset;
            var btn = CreatePopupSelectableTile(isCur, new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new Border
                    {
                        Width = 34,
                        Height = 20,
                        CornerRadius = new CornerRadius(4),
                        Background = new SolidColorBrush(swatch),
                        BorderBrush = new SolidColorBrush(Color.Parse("#66888888")),
                        BorderThickness = new Thickness(1)
                    },
                    new TextBlock { Text = name, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center }
                }
            });
            btn.Click += (_, _) =>
            {
                ApplyPageBackgroundPreset(preset);
                BuildPopupContent(BoardPopupKind.Background);
            };
            bgGrid.Children.Add(btn);
        }
        PopupBodyHost.Children.Add(bgGrid);

        PopupBodyHost.Children.Add(CreatePopupSectionLabel("辅助教学底纹"));
        var gridRow = new UniformGrid { Columns = 5 };
        (WhiteboardGridPreset Preset, string Name)[] grids =
        [
            (WhiteboardGridPreset.None, "无底纹"),
            (WhiteboardGridPreset.Dots, "点阵"),
            (WhiteboardGridPreset.Grid, "方格"),
            (WhiteboardGridPreset.EnglishFourLine, "四线格"),
            (WhiteboardGridPreset.TianZiGe, "田字格")
        ];

        foreach (var (preset, name) in grids)
        {
            var isCur = _whiteboardSession.CurrentPage.Grid == preset;
            var btn = CreatePopupSelectableTile(isCur, new TextBlock
            {
                Text = name,
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
            btn.Padding = new Thickness(4, 7);
            btn.Click += (_, _) =>
            {
                _whiteboardSession.CurrentPage.Grid = preset;
                _surface.RequestImmediateRepaint();
                BuildPopupContent(BoardPopupKind.Background);
            };
            gridRow.Children.Add(btn);
        }
        PopupBodyHost.Children.Add(gridRow);
    }

    private void BuildPenPopup()
    {
        var session = ActiveSession;
        var settings = App.CurrentApp.SettingsService.Current;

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
            var btn = CreatePopupSelectableTile(isCur, new StackPanel
            {
                Spacing = 3,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = glyph, FontFamily = SuiteUiResources.FluentIconsFontFamily, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = name, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center }
                }
            });
            btn.Click += (_, _) =>
            {
                session.ActivePenType = type;
                session.ActivePenWidthOverride = 0;
                session.ActiveTool = CanvasWorkTool.Pen;
                _surface.IsRoamingMode = false;
                RefreshAllIndicators();
                BuildPopupContent(BoardPopupKind.Pen);
            };
            typeGrid.Children.Add(btn);
        }
        PopupBodyHost.Children.Add(typeGrid);

        var paletteGrid = new UniformGrid { Columns = 8 };
        foreach (var hex in settings.CustomColorPalette.Take(8))
        {
            if (!Color.TryParse(hex, out var color)) continue;
            var argb = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
            var isCur = session.ActiveColorArgb == argb;

            var ringBtn = new Button
            {
                Width = 32,
                Height = 32,
                Margin = new Thickness(1.5),
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(16),
                Background = Brushes.Transparent,
                BorderBrush = isCur ? new SolidColorBrush(BarSelectedBg) : Brushes.Transparent,
                BorderThickness = new Thickness(2.2),
                Content = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(11),
                    Background = new SolidColorBrush(color),
                    BorderBrush = new SolidColorBrush(Color.Parse("#55888888")),
                    BorderThickness = new Thickness(1)
                }
            };
            ringBtn.Click += (_, _) =>
            {
                session.ActiveColorArgb = argb;
                session.ActiveTool = CanvasWorkTool.Pen;
                _surface.IsRoamingMode = false;
                RefreshAllIndicators();
                BuildPopupContent(BoardPopupKind.Pen);
            };
            paletteGrid.Children.Add(ringBtn);
        }
        PopupBodyHost.Children.Add(paletteGrid);

        var isHighlighter = session.ActivePenType == PenToolType.Highlighter;
        var currentWidth = session.ActivePenWidthOverride > 0.5f
            ? session.ActivePenWidthOverride
            : isHighlighter ? (float)settings.HighlighterWidth : (float)settings.HardPenWidth;
        var maxWidth = isHighlighter ? 44.0 : 18.0;
        var presets = isHighlighter ? new[] { 14.0, 20.0, 26.0, 34.0, 42.0 } : new[] { 2.0, 3.5, 5.5, 8.5, 13.0 };

        var closestIdx = FindClosestIndex(presets, currentWidth);
        var quickRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center };
        var quickHandles = new List<(Button Btn, Border Dot)>(presets.Length);

        for (var i = 0; i < presets.Length; i++)
        {
            var w = presets[i];
            var dia = Math.Clamp(4 + (w / maxWidth) * 14, 5, 18);
            var isSel = i == closestIdx;
            var dot = new Border
            {
                Width = dia,
                Height = dia,
                CornerRadius = new CornerRadius(dia / 2),
                Background = isSel ? Brushes.White : ResolvePopupPrimaryBrush()
            };
            var btn = CreatePopupSelectableTile(isSel, dot);
            btn.Width = 36;
            btn.Height = 30;
            btn.Padding = new Thickness(0);
            btn.Margin = new Thickness(0);
            btn.Click += (_, _) =>
            {
                session.ActivePenWidthOverride = (float)w;
                BuildPopupContent(BoardPopupKind.Pen);
            };
            quickHandles.Add((btn, dot));
            quickRow.Children.Add(btn);
        }
        PopupBodyHost.Children.Add(quickRow);

        var slider = new Slider
        {
            Minimum = isHighlighter ? 10 : 1.5,
            Maximum = maxWidth,
            Value = Math.Clamp(currentWidth, isHighlighter ? 10 : 1.5, maxWidth)
        };
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property != Slider.ValueProperty) return;
            session.ActivePenWidthOverride = (float)slider.Value;
            var idx = FindClosestIndex(presets, slider.Value);
            for (var k = 0; k < quickHandles.Count; k++)
            {
                var sel = k == idx;
                ApplyPopupTileSelection(quickHandles[k].Btn, sel);
                quickHandles[k].Dot.Background = sel ? Brushes.White : ResolvePopupPrimaryBrush();
            }
        };
        PopupBodyHost.Children.Add(slider);
    }

    private void BuildRoamingPopup()
    {
        var session = ActiveSession;
        var pct = Math.Round(session.CurrentPage.ViewportScale * 100);
        PopupBodyHost.Children.Add(new TextBlock
        {
            Text = $"当前缩放：{pct:0}% · 拖拽平移、滚轮缩放",
            FontSize = 12,
            Foreground = ResolvePopupPrimaryBrush(),
            HorizontalAlignment = HorizontalAlignment.Center
        });

        var zoomRow = new UniformGrid { Columns = 3 };
        zoomRow.Children.Add(CreatePopupActionButton(FluentIcons.ZoomOutRegular, "缩小", () =>
        {
            session.ApplyZoom(0.82f, (float)(Bounds.Width * 0.5), (float)(Bounds.Height * 0.5));
            _surface.RequestImmediateRepaint();
            BuildPopupContent(BoardPopupKind.Roaming);
        }));
        zoomRow.Children.Add(CreatePopupActionButton(FluentIcons.ArrowResetRegular, "100%", () =>
        {
            session.ResetViewport();
            _surface.RequestImmediateRepaint();
            BuildPopupContent(BoardPopupKind.Roaming);
        }));
        zoomRow.Children.Add(CreatePopupActionButton(FluentIcons.ZoomInRegular, "放大", () =>
        {
            session.ApplyZoom(1.22f, (float)(Bounds.Width * 0.5), (float)(Bounds.Height * 0.5));
            _surface.RequestImmediateRepaint();
            BuildPopupContent(BoardPopupKind.Roaming);
        }));
        PopupBodyHost.Children.Add(zoomRow);
    }

    private void BuildEraserPopup()
    {
        var session = ActiveSession;

        var shapeGrid = new UniformGrid { Columns = 2 };
        (EraserToolMode Mode, string Label, Control Icon)[] shapes =
        [
            (EraserToolMode.AreaCircle, "圆形擦", new TextBlock
            {
                Text = FluentIcons.CircleFilled,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center
            }),
            (EraserToolMode.AreaBlock, "黑板擦", BoardVectorIcons.CreateIcon(
                BoardVectorIcons.Eraser,
                17,
                session.ActiveEraserMode == EraserToolMode.AreaBlock ? Brushes.White : ResolvePopupPrimaryBrush()))
        ];

        foreach (var (mode, label, icon) in shapes)
        {
            var isCur = session.ActiveEraserMode == mode;
            var btn = CreatePopupSelectableTile(isCur, new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    icon,
                    new TextBlock { Text = label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center }
                }
            });
            btn.Click += (_, _) =>
            {
                session.ActiveEraserMode = mode;
                session.ActiveTool = CanvasWorkTool.Eraser;
                _surface.IsRoamingMode = false;
                RefreshAllIndicators();
                BuildPopupContent(BoardPopupKind.Eraser);
            };
            shapeGrid.Children.Add(btn);
        }
        PopupBodyHost.Children.Add(shapeGrid);

        var sizeGrid = new UniformGrid { Columns = 5 };
        var isCircle = session.ActiveEraserMode == EraserToolMode.AreaCircle;
        double[] visualH = [12, 16, 20, 24, 28];
        for (var i = 0; i < 5; i++)
        {
            var lv = i;
            var isCur = session.ActiveEraserSizeLevel == lv;
            var h = visualH[i];
            var w = isCircle ? h : Math.Round(h * 0.68);
            var btn = CreatePopupSelectableTile(isCur, new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(isCircle ? h / 2 : 3),
                Background = new SolidColorBrush(Color.Parse("#FFF2EEEB")),
                BorderBrush = new SolidColorBrush(Color.Parse("#FF9E9E9E")),
                BorderThickness = new Thickness(1)
            });
            btn.Height = 38;
            btn.Padding = new Thickness(0);
            btn.Click += (_, _) =>
            {
                session.ActiveEraserSizeLevel = lv;
                session.ActiveTool = CanvasWorkTool.Eraser;
                BuildPopupContent(BoardPopupKind.Eraser);
            };
            sizeGrid.Children.Add(btn);
        }
        PopupBodyHost.Children.Add(sizeGrid);

        PopupBodyHost.Children.Add(BuildClearPageButton());
    }

    private Control BuildClearPageButton()
    {
        var normalBg = new SolidColorBrush(Color.Parse("#FFDC2626"));
        var hoverBg = new SolidColorBrush(Color.Parse("#FFB91C1C"));
        var pressedBg = new SolidColorBrush(Color.Parse("#FF991B1B"));

        var clearCard = new Border
        {
            Height = 40,
            CornerRadius = new CornerRadius(10),
            Background = normalBg,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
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
                        Text = "清空当前页墨迹",
                        FontSize = 13,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = Brushes.White,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                }
            }
        };
        clearCard.PointerEntered += (_, _) => clearCard.Background = hoverBg;
        clearCard.PointerExited += (_, _) => clearCard.Background = normalBg;
        clearCard.PointerPressed += (_, e) =>
        {
            if (e.Pointer.Type == PointerType.Mouse &&
                !e.GetCurrentPoint(clearCard).Properties.IsLeftButtonPressed)
            {
                return;
            }
            clearCard.Background = pressedBg;
            e.Handled = true;
            ActiveSession.ClearCurrentPage(App.CurrentApp.SettingsService.Current.ClearKeepsInsertedImages);
            _surface.RequestImmediateRepaint();
            CloseActivePopup();
            ShowToast("已清空当前页墨迹（可点击撤销恢复）");
        };
        return clearCard;
    }

    private void BuildShapesPopup()
    {
        var session = ActiveSession;
        var settings = App.CurrentApp.SettingsService.Current;

        StackPanel BuildGeoRow((GeometricShapeKind Kind, string Label)[] items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var (kind, name) in items)
            {
                var isCur = session.ActiveShapeKind == kind && session.ActiveTool == CanvasWorkTool.Shape;
                var fg = isCur ? Brushes.White : ResolvePopupPrimaryBrush();
                var tile = CreatePopupSelectableTile(isCur, new StackPanel
                {
                    Spacing = 3,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        GeometryPreviewIcons.CreatePreview(kind, 24, fg),
                        new TextBlock
                        {
                            Text = name,
                            FontSize = 10.5,
                            Foreground = fg,
                            HorizontalAlignment = HorizontalAlignment.Center
                        }
                    }
                });
                tile.Width = 56;
                tile.Height = 52;
                tile.Padding = new Thickness(2, 4);
                tile.Margin = new Thickness(1);
                tile.Click += (_, _) =>
                {
                    session.ActiveShapeKind = kind;
                    session.ActiveTool = CanvasWorkTool.Shape;
                    _surface.IsRoamingMode = false;
                    _surface.IsCanvasFrozen = false;
                    CloseActivePopup();
                    RefreshAllIndicators();
                };
                row.Children.Add(tile);
            }
            return row;
        }

        PopupBodyHost.Children.Add(BuildGeoRow(GeometryPreviewIcons.Row1Plane));
        PopupBodyHost.Children.Add(BuildGeoRow(GeometryPreviewIcons.Row2Analytic));

        var row3 = BuildGeoRow(GeometryPreviewIcons.Row3Solid);
        var centerSwitchRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 4, 0)
        };
        centerSwitchRow.Children.Add(new TextBlock
        {
            Text = "绘制圆时显示圆心标记",
            FontSize = 12,
            Foreground = ResolvePopupPrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        });
        var centerToggle = new ToggleSwitch
        {
            IsChecked = settings.ShapeShowCircleCenter,
            OnContent = "",
            OffContent = "",
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        centerToggle.IsCheckedChanged += (_, _) =>
        {
            var val = centerToggle.IsChecked == true;
            _ = App.CurrentApp.SettingsService.SaveAsync(
                CloneAndMutate(m => m.ShapeShowCircleCenter = val),
                ["ink.shapeShowCircleCenter"]);
        };
        centerSwitchRow.Children.Add(centerToggle);
        row3.Children.Add(centerSwitchRow);

        PopupBodyHost.Children.Add(row3);
    }

    private void BuildToolsPopup()
    {
        if (_toolsSubView == "export")
        {
            PopupBodyHost.Children.Add(CreatePopupActionButton(FluentIcons.ImageFilled, _isBoothMode ? "导出展台合图 PNG" : "导出当前页 PNG", () => { ExportPng(); CloseActivePopup(); }));
            if (!_isBoothMode)
            {
                PopupBodyHost.Children.Add(CreatePopupActionButton(FluentIcons.DocumentPdfFilled, "导出多页 PDF", () => { ExportPdf(); CloseActivePopup(); }));
            }
            PopupBodyHost.Children.Add(CreatePopupActionButton(FluentIcons.ChevronLeftFilled, "返回更多功能", () =>
            {
                _toolsSubView = null;
                BuildPopupContent(BoardPopupKind.Tools);
                Dispatcher.UIThread.Post(() => PositionPopupOverAnchor(BoardPopupKind.Tools), DispatcherPriority.Render);
            }));
            return;
        }

        if (_toolsSubView == "display")
        {
            var s = App.CurrentApp.SettingsService.Current;
            PopupBodyHost.Children.Add(CreateGestureSwitchRow(
                BoardVectorIcons.MenuDisplay,
                "左上角时钟",
                s.WhiteboardShowClock,
                v => _ = App.CurrentApp.SettingsService.SaveAsync(CloneAndMutate(m => m.WhiteboardShowClock = v), ["appearance.whiteboardShowClock"])));
            PopupBodyHost.Children.Add(CreateGestureSwitchRow(
                FluentIcons.SparkleFilled,
                "右上角名言",
                s.WhiteboardShowQuote,
                v => _ = App.CurrentApp.SettingsService.SaveAsync(CloneAndMutate(m => m.WhiteboardShowQuote = v), ["appearance.whiteboardShowQuote"]),
                isFontIcon: true));
            PopupBodyHost.Children.Add(CreatePopupActionButton(FluentIcons.ArrowResetFilled, "复位画布视口（100%）", () =>
            {
                ActiveSession.ResetViewport();
                _surface.RequestImmediateRepaint();
                CloseActivePopup();
            }));
            PopupBodyHost.Children.Add(CreatePopupActionButton(FluentIcons.ChevronLeftFilled, "返回更多功能", () =>
            {
                _toolsSubView = null;
                BuildPopupContent(BoardPopupKind.Tools);
                Dispatcher.UIThread.Post(() => PositionPopupOverAnchor(BoardPopupKind.Tools), DispatcherPriority.Render);
            }));
            return;
        }

        var grid = new UniformGrid { Columns = 3 };
        (string Title, string IconPath, Action Click)[] tools =
        [
            ("计时器", BoardVectorIcons.MenuTimer, () => { CloseActivePopup(); ShowBoardTimer(expandSetup: !App.CurrentApp.TimerService.IsRunning); }),
            ("随机抽", BoardVectorIcons.MenuRandomDraw, () => { CloseActivePopup(); App.CurrentApp.ShowFRandomWindow("rollcall"); }),
            ("单次抽", BoardVectorIcons.MenuSingleDraw, () => { CloseActivePopup(); _ = App.CurrentApp.TriggerQuickPickAsync(1); }),
            ("保存", BoardVectorIcons.MenuSave, () => { SaveUInk(); CloseActivePopup(); }),
            ("打开...", BoardVectorIcons.MenuOpen, () => { _ = OpenUInkPickerAsync(); CloseActivePopup(); }),
            ("导出", BoardVectorIcons.MenuExport, () =>
            {
                _toolsSubView = "export";
                BuildPopupContent(BoardPopupKind.Tools);
                Dispatcher.UIThread.Post(() => PositionPopupOverAnchor(BoardPopupKind.Tools), DispatcherPriority.Render);
            }),
            ("截屏", BoardVectorIcons.MenuScreenshot, () => { CloseActivePopup(); App.CurrentApp.StartScreenCapture(); }),
            ("显示", BoardVectorIcons.MenuDisplay, () =>
            {
                _toolsSubView = "display";
                BuildPopupContent(BoardPopupKind.Tools);
                Dispatcher.UIThread.Post(() => PositionPopupOverAnchor(BoardPopupKind.Tools), DispatcherPriority.Render);
            }),
            ("设置", BoardVectorIcons.MenuSettings, () => { CloseActivePopup(); App.CurrentApp.ShowSettingsWindow("ink"); })
        ];

        foreach (var (title, iconPath, action) in tools)
        {
            grid.Children.Add(CreateToolGridTile(iconPath, title, action));
        }
        PopupBodyHost.Children.Add(grid);
    }

    private Button CreateToolGridTile(string iconPath, string label, Action onClick)
    {
        var fg = ResolvePopupPrimaryBrush();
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
            Cursor = new Cursor(StandardCursorType.Hand),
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
                    new TextBlock
                    {
                        Text = label,
                        FontSize = 12.5,
                        Foreground = fg,
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                }
            }
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void BuildPagesPopup()
    {
        var actionBar = new UniformGrid { Columns = 3 };
        actionBar.Children.Add(CreatePopupActionButton(FluentIcons.AddRegular, "新建页", () =>
        {
            OnAddPageAction();
            BuildPopupContent(_activePopup);
        }));
        actionBar.Children.Add(CreatePopupActionButton(FluentIcons.CopyRegular, "复制页", () =>
        {
            _whiteboardSession.DuplicateCurrentPage();
            RefreshAllIndicators();
            _surface.RequestImmediateRepaint();
            BuildPopupContent(_activePopup);
        }));
        actionBar.Children.Add(CreatePopupActionButton(FluentIcons.DeleteRegular, "删除页", () =>
        {
            _whiteboardSession.DeleteCurrentPage();
            SyncBarThemeWithBackground();
            RefreshAllIndicators();
            _surface.RequestImmediateRepaint();
            BuildPopupContent(_activePopup);
        }));
        PopupBodyHost.Children.Add(actionBar);

        var listStack = new StackPanel { Spacing = 4 };
        for (var i = 0; i < _whiteboardSession.Pages.Count; i++)
        {
            var idx = i;
            var page = _whiteboardSession.Pages[i];
            var isCur = idx == _whiteboardSession.CurrentPageIndex;
            var count = page.Strokes.Count + page.Shapes.Count + page.Images.Count;
            var bgName = page.Background switch
            {
                WhiteboardBackgroundPreset.PureWhite => "纯净白",
                WhiteboardBackgroundPreset.WarmEyeCare => "护眼米",
                WhiteboardBackgroundPreset.DeepDark => "深邃黑",
                _ => "黑板绿"
            };

            var rowBtn = CreatePopupSelectableTile(isCur, new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                Children =
                {
                    new TextBlock { Text = $"第 {idx + 1} 页 · {bgName}", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center },
                    SetGridColumn(new TextBlock { Text = $"{count} 项元素", FontSize = 11.5, Opacity = 0.78, VerticalAlignment = VerticalAlignment.Center }, 1)
                }
            });
            rowBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            rowBtn.Padding = new Thickness(10, 7);
            rowBtn.Click += (_, _) =>
            {
                _whiteboardSession.SelectPage(idx);
                SyncBarThemeWithBackground();
                RefreshAllIndicators();
                _surface.RequestImmediateRepaint();
                CloseActivePopup();
            };
            listStack.Children.Add(rowBtn);
        }

        PopupBodyHost.Children.Add(new ScrollViewer { MaxHeight = 260, Content = listStack });
    }

    private void BuildBoothMenuPopup()
    {
        var settings = App.CurrentApp.SettingsService.Current;

        PopupBodyHost.Children.Add(CreatePopupSectionLabel("摄像头设备"));
        var camRow = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,6,Auto") };
        var camCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var camNames = _booth.DiscoveredCameras.Select(c => c.DisplayName).ToList();
        if (camNames.Count == 0) camNames.Add("未检测到可用摄像头");
        camCombo.ItemsSource = camNames;
        var activeCamIdx = _booth.DiscoveredCameras.ToList()
            .FindIndex(c => string.Equals(c.DeviceId, _booth.ActiveCameraId, StringComparison.OrdinalIgnoreCase));
        var suppressCam = true;
        camCombo.SelectedIndex = Math.Max(0, activeCamIdx);
        suppressCam = false;
        camCombo.SelectionChanged += async (_, _) =>
        {
            if (suppressCam || camCombo.SelectedIndex < 0 || camCombo.SelectedIndex >= _booth.DiscoveredCameras.Count) return;
            var chosen = _booth.DiscoveredCameras[camCombo.SelectedIndex];
            await App.CurrentApp.SettingsService.SaveAsync(CloneAndMutate(m => m.BoothPreferredCameraId = chosen.DeviceId), ["booth.preferredCameraId"]);
            await StartCameraPreviewAsync(chosen.DeviceId);
        };
        var refreshBtn = new Button
        {
            Width = 34,
            Height = 32,
            Padding = new Thickness(0),
            Content = new TextBlock
            {
                Text = FluentIcons.ArrowSyncRegular,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        ToolTip.SetTip(refreshBtn, "重新检测摄像头");
        refreshBtn.Click += async (_, _) => await StartCameraPreviewAsync();
        camRow.Children.Add(camCombo);
        Grid.SetColumn(refreshBtn, 2);
        camRow.Children.Add(refreshBtn);
        PopupBodyHost.Children.Add(camRow);

        PopupBodyHost.Children.Add(CreatePopupSectionLabel("原生分辨率与帧率"));
        var formats = _booth.SupportedFormats;
        var resCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var resKeys = new List<string> { "" };
        var resLabels = new List<string> { "自动最优（优先最高清晰度）" };
        foreach (var fmt in formats)
        {
            resKeys.Add(fmt.Key);
            resLabels.Add(fmt.DisplayText);
        }
        resCombo.ItemsSource = resLabels;
        var savedKey = settings.BoothLastResolutionKey ?? "";
        var selectedResIdx = string.IsNullOrWhiteSpace(savedKey)
            ? 0
            : resKeys.FindIndex(k => string.Equals(k, savedKey, StringComparison.OrdinalIgnoreCase));
        if (selectedResIdx < 0 && _booth.ActiveFormat is not null)
        {
            selectedResIdx = resKeys.FindIndex(k => string.Equals(k, _booth.ActiveFormat.Key, StringComparison.OrdinalIgnoreCase));
        }

        var suppressRes = true;
        resCombo.SelectedIndex = Math.Max(0, selectedResIdx);
        suppressRes = false;
        resCombo.IsEnabled = formats.Count > 0;
        resCombo.SelectionChanged += async (_, _) =>
        {
            if (suppressRes || resCombo.SelectedIndex < 0 || resCombo.SelectedIndex >= resKeys.Count) return;
            var chosenKey = resKeys[resCombo.SelectedIndex];
            var clone = CloneAndMutate(m => m.BoothLastResolutionKey = string.IsNullOrWhiteSpace(chosenKey) ? null : chosenKey);
            await App.CurrentApp.SettingsService.SaveAsync(clone, ["booth.lastResolutionKey"]);
            _booth.UpdateSettings(clone);
            var switched = await _booth.SwitchFormatAsync(clone.BoothLastResolutionKey);
            Dispatcher.UIThread.Post(() =>
            {
                if (_activePopup == BoardPopupKind.BoothMenu) BuildPopupContent(BoardPopupKind.BoothMenu);
                var active = _booth.ActiveFormat;
                ShowToast(active is not null
                    ? $"已切换分辨率：{active.DisplayText}"
                    : switched ? "已更新展台分辨率" : "摄像头不支持切换到该档位");
            });
        };
        PopupBodyHost.Children.Add(resCombo);

        PopupBodyHost.Children.Add(CreatePopupSectionLabel("画面镜像与扫描方案"));
        var mirrorGrid = new UniformGrid { Columns = 2 };
        var isMirrorH = _booth.CurrentVirtualPageIndex >= 0
            ? _booth.PhotoPages[_booth.CurrentVirtualPageIndex].MirrorHorizontal
            : _booth.LiveMirrorHorizontal;
        var isMirrorV = _booth.CurrentVirtualPageIndex >= 0
            ? _booth.PhotoPages[_booth.CurrentVirtualPageIndex].MirrorVertical
            : _booth.LiveMirrorVertical;

        var hBtn = CreatePopupSelectableTile(isMirrorH, new TextBlock { Text = "水平镜像", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
        hBtn.Click += (_, _) => { _booth.ToggleMirrorHorizontal(); BuildPopupContent(BoardPopupKind.BoothMenu); };
        var vBtn = CreatePopupSelectableTile(isMirrorV, new TextBlock { Text = "垂直镜像", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
        vBtn.Click += (_, _) => { _booth.ToggleMirrorVertical(); BuildPopupContent(BoardPopupKind.BoothMenu); };
        mirrorGrid.Children.Add(hBtn);
        mirrorGrid.Children.Add(vBtn);
        PopupBodyHost.Children.Add(mirrorGrid);

        var scanGrid = new UniformGrid { Columns = 3 };
        var curFilter = _booth.CurrentVirtualPageIndex >= 0
            ? _booth.PhotoPages[_booth.CurrentVirtualPageIndex].Filter
            : _booth.LiveFilter;
        (BoothScanFilter Filter, string Name)[] filters =
        [
            (BoothScanFilter.Original, "原图"),
            (BoothScanFilter.BrightenDeShadow, "增亮去阴影"),
            (BoothScanFilter.HighContrastPaper, "黑白试卷")
        ];
        foreach (var (filter, name) in filters)
        {
            var btn = CreatePopupSelectableTile(curFilter == filter, new TextBlock { Text = name, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center });
            btn.Click += (_, _) => { _booth.SetScanFilter(filter); RefreshAllIndicators(); BuildPopupContent(BoardPopupKind.BoothMenu); };
            scanGrid.Children.Add(btn);
        }
        PopupBodyHost.Children.Add(scanGrid);

        var ranges = _booth.QueryCameraAdjustments();
        var proStack = new StackPanel { Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
        if (!ranges.SupportsBrightness && !ranges.SupportsContrast && !ranges.SupportsExposure && !ranges.SupportsWhiteBalance)
        {
            proStack.Children.Add(new TextBlock
            {
                Text = "当前摄像头未开放硬件画质调参，可使用上方扫描增强方案优化试卷清晰度。",
                FontSize = 11.5,
                Foreground = ResolvePopupPrimaryBrush(),
                Opacity = 0.72,
                TextWrapping = TextWrapping.Wrap
            });
        }
        else
        {
            proStack.Children.Add(BuildCameraSliderRow("亮度", ranges.SupportsBrightness, ranges.BrightnessMin, ranges.BrightnessMax, ranges.BrightnessValue,
                v => _booth.ApplyCameraAdjustments(brightness: v)));
            proStack.Children.Add(BuildCameraSliderRow("对比度", ranges.SupportsContrast, ranges.ContrastMin, ranges.ContrastMax, ranges.ContrastValue,
                v => _booth.ApplyCameraAdjustments(contrast: v)));
            proStack.Children.Add(BuildCameraSliderRow("曝光", ranges.SupportsExposure, ranges.ExposureMin, ranges.ExposureMax, ranges.ExposureValue,
                v => _booth.ApplyCameraAdjustments(exposure: v)));
            proStack.Children.Add(BuildCameraSliderRow("白平衡", ranges.SupportsWhiteBalance, ranges.WhiteBalanceMin, ranges.WhiteBalanceMax, ranges.WhiteBalanceValue,
                v => _booth.ApplyCameraAdjustments(whiteBalance: v)));
        }

        PopupBodyHost.Children.Add(new Expander
        {
            Header = "专业画质调节（亮度 / 对比度 / 曝光）",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsExpanded = false,
            Content = proStack
        });
    }

    private static Grid BuildCameraSliderRow(string label, bool enabled, double min, double max, double current, Action<double> onChanged)
    {
        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("44,*,38") };
        grid.Children.Add(new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        var valText = new TextBlock { Text = current.ToString("0"), FontSize = 11.5, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider
        {
            IsEnabled = enabled,
            Minimum = min,
            Maximum = Math.Max(min + 1, max),
            Value = Math.Clamp(current, min, Math.Max(min + 1, max)),
            Margin = new Thickness(6, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property != Slider.ValueProperty) return;
            valText.Text = slider.Value.ToString("0");
            onChanged(slider.Value);
        };
        Grid.SetColumn(slider, 1);
        Grid.SetColumn(valText, 2);
        grid.Children.Add(slider);
        grid.Children.Add(valText);
        return grid;
    }

    private void BuildBoothAlbumPopup()
    {
        var topActions = new UniformGrid { Columns = 3 };
        topActions.Children.Add(CreatePopupActionButton(FluentIcons.VideoFilled, "直播画面", () =>
        {
            ExitPerspectiveEditMode();
            _booth.SelectVirtualPage(-1);
            CloseActivePopup();
        }));
        topActions.Children.Add(CreatePopupActionButton(FluentIcons.CameraFilled, "拍照留存", () =>
        {
            OnBoothCapturePhotoAction();
            BuildPopupContent(BoardPopupKind.BoothAlbum);
        }));
        topActions.Children.Add(CreatePopupActionButton(FluentIcons.ImageAddFilled, "导入照片", OnBoothImportPhotoAction));
        PopupBodyHost.Children.Add(topActions);

        if (_booth.PhotoPages.Count > 0)
        {
            var confirmArmed = false;
            var idleBg = new SolidColorBrush(Color.Parse("#1CDC2626"));
            var idleHoverBg = new SolidColorBrush(Color.Parse("#2CDC2626"));
            var armedBg = new SolidColorBrush(Color.Parse("#FFDC2626"));
            var armedHoverBg = new SolidColorBrush(Color.Parse("#FFB91C1C"));
            var redFg = new SolidColorBrush(Color.Parse("#FFDC2626"));

            var clearLabel = new TextBlock
            {
                Text = $"清空全部照片（{_booth.PhotoPages.Count} 张）",
                FontSize = 12.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = redFg,
                VerticalAlignment = VerticalAlignment.Center
            };
            var clearIcon = new TextBlock
            {
                Text = FluentIcons.DeleteFilled,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 14,
                Foreground = redFg,
                VerticalAlignment = VerticalAlignment.Center
            };
            var clearAllCard = new Border
            {
                Height = 36,
                CornerRadius = new CornerRadius(8),
                Background = idleBg,
                BorderBrush = new SolidColorBrush(Color.Parse("#44DC2626")),
                BorderThickness = new Thickness(1),
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { clearIcon, clearLabel }
                }
            };
            clearAllCard.PointerEntered += (_, _) => clearAllCard.Background = confirmArmed ? armedHoverBg : idleHoverBg;
            clearAllCard.PointerExited += (_, _) => clearAllCard.Background = confirmArmed ? armedBg : idleBg;
            clearAllCard.PointerPressed += async (_, e) =>
            {
                if (e.Pointer.Type == PointerType.Mouse &&
                    !e.GetCurrentPoint(clearAllCard).Properties.IsLeftButtonPressed)
                {
                    return;
                }
                e.Handled = true;
                if (!confirmArmed)
                {
                    confirmArmed = true;
                    clearAllCard.Background = armedBg;
                    clearLabel.Foreground = Brushes.White;
                    clearIcon.Foreground = Brushes.White;
                    clearLabel.Text = $"再次点击确认清空全部 {_booth.PhotoPages.Count} 张";
                    await Task.Delay(3200);
                    if (confirmArmed && _activePopup == BoardPopupKind.BoothAlbum)
                    {
                        confirmArmed = false;
                        clearAllCard.Background = idleBg;
                        clearLabel.Foreground = redFg;
                        clearIcon.Foreground = redFg;
                        clearLabel.Text = $"清空全部照片（{_booth.PhotoPages.Count} 张）";
                    }
                    return;
                }

                confirmArmed = false;
                ExitPerspectiveEditMode();
                var removed = _booth.ClearAllPhotoPages();
                BuildPopupContent(BoardPopupKind.BoothAlbum);
                if (removed > 0)
                {
                    ShowToast($"已清空全部 {removed} 张展台照片");
                }
            };
            PopupBodyHost.Children.Add(clearAllCard);
        }

        var cardsPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        cardsPanel.Children.Add(CreateBoothThumbCard(
            title: "实时直播",
            subtitle: _booth.IsStreaming ? "正在采集" : "未连设备",
            tooltip: "切换回实时摄像头画面",
            thumbPng: null,
            isActive: _booth.CurrentVirtualPageIndex < 0,
            onSelect: () => { ExitPerspectiveEditMode(); _booth.SelectVirtualPage(-1); CloseActivePopup(); },
            onDelete: null));

        for (var i = 0; i < _booth.PhotoPages.Count; i++)
        {
            var idx = i;
            var page = _booth.PhotoPages[i];
            var png = _booth.CreatePhotoThumbnailPng(idx);
            var label = string.IsNullOrWhiteSpace(page.DisplayName)
                ? $"照片 {idx + 1}"
                : $"{idx + 1}. {page.DisplayName}";
            var sourceTag = page.IsImported ? "导入" : "拍摄";
            var sub = $"{sourceTag} · {page.RawBitmap.Width}×{page.RawBitmap.Height}";
            cardsPanel.Children.Add(CreateBoothThumbCard(
                title: label,
                subtitle: sub,
                tooltip: string.IsNullOrWhiteSpace(page.DisplayName) ? label : $"{page.DisplayName}（{page.CapturedAt:HH:mm:ss}）",
                thumbPng: png,
                isActive: _booth.CurrentVirtualPageIndex == idx,
                onSelect: () => { ExitPerspectiveEditMode(); _booth.SelectVirtualPage(idx); CloseActivePopup(); },
                onDelete: () =>
                {
                    ExitPerspectiveEditMode();
                    _booth.DeletePhotoPage(idx);
                    BuildPopupContent(BoardPopupKind.BoothAlbum);
                }));
        }

        PopupBodyHost.Children.Add(new ScrollViewer { MaxHeight = 250, Content = cardsPanel });
    }

    private Border CreateBoothThumbCard(
        string title,
        string subtitle,
        string? tooltip,
        byte[]? thumbPng,
        bool isActive,
        Action onSelect,
        Action? onDelete)
    {
        Control preview;
        if (thumbPng is { Length: > 0 })
        {
            using var ms = new MemoryStream(thumbPng);
            preview = new Image { Source = new Bitmap(ms), Stretch = Stretch.UniformToFill };
        }
        else
        {
            preview = new TextBlock
            {
                Text = FluentIcons.VideoFilled,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 24,
                Foreground = new SolidColorBrush(Color.Parse("#FF9CA3AF")),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        var footer = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"), Margin = new Thickness(5, 4) };
        footer.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock
                {
                    Text = title,
                    FontSize = 11.5,
                    FontWeight = FontWeight.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = ResolvePopupPrimaryBrush()
                },
                new TextBlock
                {
                    Text = subtitle,
                    FontSize = 10,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = ResolvePopupPrimaryBrush(),
                    Opacity = 0.65
                }
            }
        });
        if (onDelete is not null)
        {
            var del = new Button
            {
                Width = 34,
                Height = 34,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.Parse("#18DC2626")),
                BorderThickness = new Thickness(0),
                Cursor = new Cursor(StandardCursorType.Hand),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = new TextBlock
                {
                    Text = FluentIcons.DeleteRegular,
                    FontFamily = SuiteUiResources.FluentIconsFontFamily,
                    FontSize = 15,
                    Foreground = new SolidColorBrush(Color.Parse("#FFDC2626"))
                }
            };
            ToolTip.SetTip(del, "删除此照片页");
            del.PointerPressed += (_, e) => e.Handled = true;
            del.Click += (_, e) => { e.Handled = true; onDelete(); };
            Grid.SetColumn(del, 1);
            footer.Children.Add(del);
        }

        var card = new Border
        {
            Width = 138,
            Margin = new Thickness(3),
            CornerRadius = new CornerRadius(7),
            Background = ResolvePopupSubtleBrush(),
            BorderBrush = isActive ? new SolidColorBrush(BarSelectedBg) : new SolidColorBrush(Color.Parse("#33888888")),
            BorderThickness = new Thickness(isActive ? 2 : 1),
            ClipToBounds = true,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel
            {
                Children =
                {
                    new Border { Height = 76, Background = new SolidColorBrush(Color.Parse("#FF26272B")), Child = preview },
                    footer
                }
            }
        };
        if (!string.IsNullOrWhiteSpace(tooltip))
        {
            ToolTip.SetTip(card, tooltip);
        }
        card.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(card).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            onSelect();
        };
        return card;
    }

    private TextBlock CreatePopupSectionLabel(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        FontWeight = FontWeight.SemiBold,
        Foreground = ResolvePopupPrimaryBrush(),
        Opacity = 0.75
    };

    private Button CreatePopupSelectableTile(bool isSelected, Control content)
    {
        var btn = new Button
        {
            Margin = new Thickness(2),
            Padding = new Thickness(6, 7),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(0),
            Content = content
        };
        ApplyPopupTileSelection(btn, isSelected);
        return btn;
    }

    private void ApplyPopupTileSelection(Button btn, bool isSelected)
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
            btn.Background = ResolvePopupSubtleBrush();
            btn.Foreground = ResolvePopupPrimaryBrush();
        }
    }

    private Button CreatePopupActionButton(string glyph, string label, Action onClick)
    {
        var btn = new Button
        {
            Margin = new Thickness(2),
            Padding = new Thickness(9, 7),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(6),
            Background = ResolvePopupSubtleBrush(),
            Foreground = ResolvePopupPrimaryBrush(),
            BorderThickness = new Thickness(0),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = glyph, FontFamily = SuiteUiResources.FluentIconsFontFamily, FontSize = 15, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private IBrush ResolvePopupPrimaryBrush() => new SolidColorBrush(_useLightBarTheme ? BarLightFg : BarDarkFg);

    private IBrush ResolvePopupSubtleBrush() => new SolidColorBrush(_useLightBarTheme ? Color.Parse("#12000000") : Color.Parse("#1EFFFFFF"));

    private static Control SetGridColumn(Control c, int col)
    {
        Grid.SetColumn(c, col);
        return c;
    }

    private static int FindClosestIndex(double[] values, double target)
    {
        var best = 0;
        var minDiff = double.MaxValue;
        for (var i = 0; i < values.Length; i++)
        {
            var d = Math.Abs(target - values[i]);
            if (d < minDiff)
            {
                minDiff = d;
                best = i;
            }
        }
        return best;
    }
}
