using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;
using InkGlide.Desktop.Controls;
using InkGlide.Desktop.Services;
using InkGlide.Ink.Engine;
using InkGlide.Ink.Export;
using InkGlide.Ink.Models;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 全屏透明桌面批注覆盖层，同时承载 PPT 逐页批注层与屏幕冻结定格批注层。
/// </summary>
public sealed partial class AnnotationCanvasWindow : Window
{
    public const string WindowId = "inkglide.annotation-canvas";
    private const string FreezeToastTag = "screen-freeze";

    private readonly InkDocumentSession _session;
    private readonly InkCanvasSurfaceControl _surface;
    private readonly object _freezeBitmapLock = new();

    private IslandAvoidanceWindowHook? _islandHook;
    private RetainedSkBitmap? _frozenScreenBitmap;
    private bool _registeredZeroFlash;
    private bool _isFrozen;

    public InkDocumentSession Session => _session;
    public bool IsScreenFrozen => _isFrozen;

    public event Action? DrawingStarted;
    public event Action? ErasingStarted;
    public event Action<CanvasWorkTool>? ToolAutoSwitched;

    public AnnotationCanvasWindow()
    {
        InitializeComponent();
        _session = new InkDocumentSession(App.CurrentApp.SettingsService.Current);

        var metrics = DisplayPhysicalMetrics.QueryMetrics(App.CurrentApp.SettingsService.Current.OverrideDiagonalInches);
        var recoveryFile = Path.Combine(App.CurrentApp.Paths.RecoveryDirectory, "recovery-session.uink");
        _session.ConfigureEnvironment(
            (float)((metrics.PixelsPerMmX + metrics.PixelsPerMmY) * 0.5),
            recoveryFile,
            App.CurrentApp.FabricBus.LatestLessons?.CurrentSubjectName);

        _surface = new InkCanvasSurfaceControl(
            _session,
            () => App.CurrentApp.SettingsService.Current,
            App.CurrentApp.PerformanceTelemetry)
        {
            DrawOpaqueBackground = false,
            AllowViewportPanZoom = false,
            CustomBackgroundLeaseProvider = AcquireFrozenBitmapLease
        };
        _surface.CanvasPointerPressed += () =>
        {
            if (SelectionMoreCard.IsVisible)
            {
                SelectionMoreCard.IsVisible = false;
            }
            App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();
        };
        _surface.PointerStrokeStarted += () =>
        {
            App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();
            DrawingStarted?.Invoke();
        };
        _surface.PointerEraseStarted += () =>
        {
            App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();
            ErasingStarted?.Invoke();
        };
        SurfaceHost.Content = _surface;

        SelectionActionBar.PointerPressed += (_, e) => e.Handled = true;
        SelectionActionBar.PointerMoved += (_, e) => e.Handled = true;
        SelectionActionBar.PointerReleased += (_, e) => e.Handled = true;
        SelectionMoreCard.PointerPressed += (_, e) => e.Handled = true;
        SelectionMoreCard.PointerMoved += (_, e) => e.Handled = true;
        SelectionMoreCard.PointerReleased += (_, e) => e.Handled = true;

        ActualThemeVariantChanged += (_, _) => ApplySelectionBarTheme();
        ApplySelectionBarTheme();

        Opened += (_, _) =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle != nint.Zero)
            {
                Win32InteropExtensions.SetNoActivateToolWindow(handle);
            }
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (SelectionMoreCard.IsVisible)
                {
                    SelectionMoreCard.IsVisible = false;
                    e.Handled = true;
                }
                else if (_session.HasSelectedElements)
                {
                    _session.ClearSelection();
                    SyncSelectionBarVisibility();
                    _surface.RequestImmediateRepaint();
                    e.Handled = true;
                }
                else if (_isFrozen)
                {
                    ExitScreenFreeze();
                    e.Handled = true;
                }
                else if (_session.ActiveTool != CanvasWorkTool.Select)
                {
                    App.CurrentApp.SwitchDesktopTool(CanvasWorkTool.Select);
                    e.Handled = true;
                }
                else if (App.CurrentApp.PptCoordinator.IsSlideshowActive)
                {
                    App.CurrentApp.PptCoordinator.RequestEndSlideshow();
                    e.Handled = true;
                }
            }
            else if (e.Key == Key.Delete && _session.HasSelectedElements)
            {
                SelectionMoreCard.IsVisible = false;
                _session.DeleteSelection();
                SyncSelectionBarVisibility();
                _surface.RequestImmediateRepaint();
                e.Handled = true;
            }
        };

        _session.ContentMutated += () => Dispatcher.UIThread.Post(() =>
        {
            SyncSelectionBarVisibility();
            _surface.RequestImmediateRepaint();
        });
        _session.ToolAutoSwitched += tool => Dispatcher.UIThread.Post(() =>
        {
            ApplyClickThroughState();
            ToolAutoSwitched?.Invoke(tool);
        });
        _session.StatusHintRequested += msg => Dispatcher.UIThread.Post(() => ShowStatusBanner(msg));

        Closed += async (_, _) =>
        {
            App.CurrentApp.Notifications.DismissByTag(FreezeToastTag);
            _islandHook?.Dispose();
            ReleaseFrozenBitmap();
            _surface.Dispose();
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        StretchToPrimaryMonitor();
    }

    public void RequestImmediateRepaint() => _surface.RequestImmediateRepaint();

    private RetainedSkBitmap.Lease? AcquireFrozenBitmapLease()
    {
        lock (_freezeBitmapLock)
        {
            return _frozenScreenBitmap?.TryAcquireLease();
        }
    }

    private void ReleaseFrozenBitmap()
    {
        RetainedSkBitmap? old;
        lock (_freezeBitmapLock)
        {
            old = _frozenScreenBitmap;
            _frozenScreenBitmap = null;
        }
        old?.Release();
    }

    public void SuspendForFullscreenScene()
    {
        if (IsVisible)
        {
            Hide();
        }
    }

    public void ResumeFromFullscreenScene()
    {
        if (!IsVisible)
        {
            ShowZeroFlash();
        }
        else
        {
            ApplyClickThroughState();
        }
    }

    public void ShowZeroFlash()
    {
        StretchToPrimaryMonitor();
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        Dispatcher.UIThread.Post(async () =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle != nint.Zero)
            {
                Win32InteropExtensions.SetNoActivateToolWindow(handle);
                _islandHook ??= new IslandAvoidanceWindowHook(
                    handle,
                    () => App.CurrentApp.FabricBus.LatestIslandBounds,
                    App.CurrentApp.ShouldAnnotationCanvasPassThroughAtScreenPx,
                    preventActivation: true);
                ApplyClickThroughState();

                if (!_registeredZeroFlash)
                {
                    _registeredZeroFlash = true;
                    await App.CurrentApp.ZOrderManager.RegisterAndShowZeroFlashAsync(
                        WindowId,
                        handle,
                        SuiteWindowRole.SuiteCanvas,
                        isOpaqueFullscreen: false,
                        activate: false);
                }
            }

            Opacity = 1;
            App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();
        }, DispatcherPriority.Loaded);
    }

    public void SetTool(CanvasWorkTool tool)
    {
        if (tool != CanvasWorkTool.Lasso && _session.HasSelectedElements)
        {
            _session.ClearSelection();
        }
        SelectionMoreCard.IsVisible = false;
        _session.ActiveTool = tool;
        ApplyClickThroughState();
        SyncSelectionBarVisibility();
        _surface.RequestImmediateRepaint();
    }

    public void ApplySettings(InkGlideSettings settings)
    {
        var metrics = DisplayPhysicalMetrics.QueryMetrics(settings.OverrideDiagonalInches);
        var recoveryFile = Path.Combine(App.CurrentApp.Paths.RecoveryDirectory, "recovery-session.uink");
        _session.ConfigureEnvironment(
            (float)((metrics.PixelsPerMmX + metrics.PixelsPerMmY) * 0.5),
            settings.CrashRecoveryEnabled ? recoveryFile : null,
            App.CurrentApp.FabricBus.LatestLessons?.CurrentSubjectName);
        _surface.ReconfigureTargetFps(settings.PerformanceCanvasFps);
        _surface.RequestImmediateRepaint();
    }

    public void EnterScreenFreeze(CapturedScreenFrame frame)
    {
        var next = new RetainedSkBitmap(InkExportService.CreateBitmapFromBgra(frame.Width, frame.Height, frame.BgraPixels));
        RetainedSkBitmap? old;
        lock (_freezeBitmapLock)
        {
            old = _frozenScreenBitmap;
            _frozenScreenBitmap = next;
        }
        old?.Release();

        _isFrozen = true;
        if (App.CurrentApp.SettingsService.Current.FreezeAllowAnnotation && _session.ActiveTool == CanvasWorkTool.Select)
        {
            _session.ActiveTool = CanvasWorkTool.Pen;
        }

        ShowZeroFlash();
        ApplyClickThroughState();
        _surface.RequestImmediateRepaint();

        App.CurrentApp.Notifications.ShowInteractiveCard(
            title: "屏幕画面已冻结",
            message: "可直接在定格画面上批注，点击右侧或底部「冻结」按钮解除",
            severity: InkGlideNotificationSeverity.Info,
            primaryActionText: "退出冻结",
            primaryAction: ExitScreenFreeze,
            sticky: true,
            tag: FreezeToastTag);
    }

    public void ExitScreenFreeze()
    {
        if (!_isFrozen)
        {
            ReleaseFrozenBitmap();
            return;
        }

        _isFrozen = false;
        ReleaseFrozenBitmap();
        App.CurrentApp.Notifications.DismissByTag(FreezeToastTag);
        ApplyClickThroughState();
        _surface.RequestImmediateRepaint();
        ToolAutoSwitched?.Invoke(_session.ActiveTool);
    }

    public void ShowStatusBanner(string text, string? actionText = null, Action? action = null, bool sticky = false)
    {
        if (!string.IsNullOrWhiteSpace(actionText) && action is not null)
        {
            App.CurrentApp.Notifications.ShowInteractiveCard(
                title: text,
                message: null,
                severity: InkGlideNotificationSeverity.Info,
                primaryActionText: actionText,
                primaryAction: action,
                sticky: sticky);
        }
        else
        {
            _ = App.CurrentApp.Notifications.NotifyAsync(text, null, InkGlideNotificationSeverity.Info, 3200);
        }
    }

    public void ApplyClickThroughState()
    {
        var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (handle == nint.Zero) return;

        var clickThrough = _session.ActiveTool == CanvasWorkTool.Select && !_isFrozen;
        Win32InteropExtensions.SetClickThrough(handle, clickThrough);
        if (!clickThrough)
        {
            App.CurrentApp.EnsureToolbarAboveAnnotationCanvas();
        }
    }

    private void ApplySelectionBarTheme()
    {
        var isDark = (Application.Current?.ActualThemeVariant ?? ActualThemeVariant) == ThemeVariant.Dark;
        SelectionActionBar.Background = new SolidColorBrush(isDark ? Color.Parse("#F226272B") : Color.Parse("#F9FFFFFF"));
        SelectionActionBar.BorderBrush = new SolidColorBrush(isDark ? Color.Parse("#44FFFFFF") : Color.Parse("#22000000"));
        SelectionMoreCard.Background = new SolidColorBrush(isDark ? Color.Parse("#F6232428") : Color.Parse("#FCFFFFFF"));
        SelectionMoreCard.BorderBrush = new SolidColorBrush(Color.Parse("#FF2563EB"));
        RebuildSelectionActionBar(isDark);
    }

    private void RebuildSelectionActionBar(bool isDark)
    {
        SelectionActionHost.Children.Clear();
        var fg = new SolidColorBrush(isDark ? Colors.White : Color.Parse("#FF18181B"));
        var dangerFg = new SolidColorBrush(Color.Parse("#FFDC2626"));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelClone, 19, fg),
            "克隆",
            () =>
            {
                _session.CloneSelection();
                _surface.RequestImmediateRepaint();
                SyncSelectionBarVisibility();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelCloneNewPage, 19, fg),
            "发送到自由白板",
            () =>
            {
                SelectionMoreCard.IsVisible = false;
                App.CurrentApp.SendDesktopSelectionToWhiteboard();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateRotateBadgeIcon("45", fg),
            "顺时针旋转 45°",
            () =>
            {
                _session.RotateSelectionByDegrees(45f);
                _surface.RequestImmediateRepaint();
                SyncSelectionBarVisibility();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateRotateBadgeIcon("90", fg),
            "顺时针旋转 90°",
            () =>
            {
                _session.RotateSelectionByDegrees(90f);
                _surface.RequestImmediateRepaint();
                SyncSelectionBarVisibility();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelFlipH, 19, fg),
            "水平翻转",
            () =>
            {
                _session.FlipSelectionHorizontal();
                _surface.RequestImmediateRepaint();
                SyncSelectionBarVisibility();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelFlipV, 19, fg),
            "垂直翻转",
            () =>
            {
                _session.FlipSelectionVertical();
                _surface.RequestImmediateRepaint();
                SyncSelectionBarVisibility();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelDelete, 19, dangerFg),
            "删除选中内容",
            () =>
            {
                SelectionMoreCard.IsVisible = false;
                _session.DeleteSelection();
                _surface.RequestImmediateRepaint();
                SyncSelectionBarVisibility();
            }));

        SelectionActionHost.Children.Add(CreateSelectionActionButton(
            BoardVectorIcons.CreateIcon(BoardVectorIcons.SelMore, 19, fg),
            "更多操作（换色 / 缩放 / 取消选中）",
            ToggleSelectionMoreCard));
    }

    private static Button CreateSelectionActionButton(Control icon, string tooltip, Action onClick)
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

    private void ToggleSelectionMoreCard()
    {
        if (SelectionMoreCard.IsVisible)
        {
            SelectionMoreCard.IsVisible = false;
            return;
        }

        var isDark = (Application.Current?.ActualThemeVariant ?? ActualThemeVariant) == ThemeVariant.Dark;
        var fg = new SolidColorBrush(isDark ? Colors.White : Color.Parse("#FF18181B"));

        SelectionMoreHost.Children.Clear();
        SelectionMoreHost.Children.Add(new TextBlock
        {
            Text = "批量修改选中墨色",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = fg,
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
                _session.RecolorSelection(argb);
                _surface.RequestImmediateRepaint();
                SelectionMoreCard.IsVisible = false;
            };
            palette.Children.Add(dotBtn);
        }
        SelectionMoreHost.Children.Add(palette);

        var scaleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var zoomOutBtn = CreateMoreMiniButton(FluentIcons.ZoomOutRegular, "缩小", fg, () =>
        {
            _session.ScaleSelection(0.86f);
            _surface.RequestImmediateRepaint();
            SyncSelectionBarVisibility();
        });
        var zoomInBtn = CreateMoreMiniButton(FluentIcons.ZoomInRegular, "放大", fg, () =>
        {
            _session.ScaleSelection(1.15f);
            _surface.RequestImmediateRepaint();
            SyncSelectionBarVisibility();
        });
        var cancelBtn = CreateMoreMiniButton(FluentIcons.DismissRegular, "取消选中", fg, () =>
        {
            _session.ClearSelection();
            SelectionMoreCard.IsVisible = false;
            SyncSelectionBarVisibility();
            _surface.RequestImmediateRepaint();
        });
        scaleRow.Children.Add(zoomOutBtn);
        scaleRow.Children.Add(zoomInBtn);
        scaleRow.Children.Add(cancelBtn);
        SelectionMoreHost.Children.Add(scaleRow);

        SelectionMoreCard.IsVisible = true;
        Dispatcher.UIThread.Post(PositionSelectionMoreCard, DispatcherPriority.Render);
    }

    private static Button CreateMoreMiniButton(string glyph, string label, IBrush fg, Action onClick)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 13,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center
        });
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center
        });

        var btn = new Button
        {
            Padding = new Thickness(8, 4),
            CornerRadius = new CornerRadius(6),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = panel
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void SyncSelectionBarVisibility()
    {
        if (_session.ActiveTool != CanvasWorkTool.Lasso ||
            !_session.HasSelectedElements ||
            _session.IsSelectionInteracting ||
            !_session.TryGetSelectionScreenBounds(out var left, out var top, out var right, out var bottom))
        {
            SelectionActionBar.IsVisible = false;
            SelectionMoreCard.IsVisible = false;
            return;
        }

        SelectionActionBar.IsVisible = true;
        var barW = SelectionActionBar.Bounds.Width > 10 ? SelectionActionBar.Bounds.Width : 316.0;
        var barH = SelectionActionBar.Bounds.Height > 10 ? SelectionActionBar.Bounds.Height : 44.0;
        var winW = Math.Max(400.0, RootGrid.Bounds.Width);
        var winH = Math.Max(300.0, RootGrid.Bounds.Height);

        var targetX = Math.Clamp((left + right) * 0.5 - barW * 0.5, 10.0, Math.Max(10.0, winW - barW - 10.0));
        var maxBottomY = winH - 92.0 - barH;
        var targetY = bottom + 12.0;
        if (targetY > maxBottomY)
        {
            var aboveY = top - 44.0 - barH;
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
        var barW = SelectionActionBar.Bounds.Width > 10 ? SelectionActionBar.Bounds.Width : 316.0;
        var cardW = SelectionMoreCard.Bounds.Width > 10 ? SelectionMoreCard.Bounds.Width : 244.0;
        var cardH = SelectionMoreCard.Bounds.Height > 10 ? SelectionMoreCard.Bounds.Height : 104.0;
        var winW = Math.Max(400.0, RootGrid.Bounds.Width);

        var x = Math.Clamp(barX + barW - cardW, 10.0, Math.Max(10.0, winW - cardW - 10.0));
        var y = barY - cardH - 8.0;
        if (y < 10.0) y = barY + 50.0;

        Canvas.SetLeft(SelectionMoreCard, Math.Round(x));
        Canvas.SetTop(SelectionMoreCard, Math.Round(y));
    }

    private void StretchToPrimaryMonitor()
    {
        var screen = Screens.Primary;
        if (screen is null) return;

        Position = new PixelPoint(screen.Bounds.X, screen.Bounds.Y);
        Width = screen.Bounds.Width / screen.Scaling;
        Height = screen.Bounds.Height / screen.Scaling;
    }
}
