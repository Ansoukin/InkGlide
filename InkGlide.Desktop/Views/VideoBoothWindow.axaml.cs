using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Booth.Session;
using InkGlide.Core.Models;
using InkGlide.Core.Suite;
using InkGlide.Desktop.Controls;
using InkGlide.Ink.Models;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 全屏视频展台窗口（无 OpenCV 依赖）：
/// 采用全屏投影视口与底部三段式胶囊栏，支持虚拟分页（直播页 + 拍照相册）、
/// 同步仿射墨迹批注、SkSL GPU 文档扫描增强、四角透视矫正锚点拖拽、摄像头 UVC 参数调节与合图导出。
/// </summary>
public sealed partial class VideoBoothWindow : Window
{
    public const string WindowId = "inkglide.video-booth";

    private enum BoothPopupKind
    {
        None = 0,
        BoothMenu,
        Pen,
        Roaming,
        Eraser,
        Tools,
        AlbumLeft,
        AlbumRight
    }

    private enum TileSegmentPosition
    {
        Single,
        First,
        Middle,
        Last
    }

    private sealed class BoothTileHandle
    {
        public required string Key { get; init; }
        public required Border RootBorder { get; init; }
        public required TextBlock IconText { get; init; }
        public required TextBlock LabelText { get; init; }
        public bool IsRedEmphasis { get; init; }
        public bool IsSelected { get; set; }
        public bool IsEnabled { get; set; } = true;
        public bool IsPointerOver { get; set; }
    }

    private static readonly Color BarBg = Color.Parse("#FFF4F4F5");
    private static readonly Color BarBorder = Color.Parse("#FFA1A1AA");
    private static readonly Color BarFg = Color.Parse("#FF18181B");
    private static readonly Color BarHover = Color.Parse("#222563EB");
    private static readonly Color BarSelectedBg = Color.Parse("#FF2563EB");
    private static readonly Color BarRedFg = Color.Parse("#FFB91C1C");

    private readonly BoothSessionManager _booth;
    private readonly InkCanvasSurfaceControl _surface;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _shutterTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly List<BoothTileHandle> _allTiles = [];
    private readonly Dictionary<string, List<BoothTileHandle>> _tileMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly ScaleTransform _leftScale = new(1, 1);
    private readonly ScaleTransform _centerScale = new(1, 1);
    private readonly ScaleTransform _rightScale = new(1, 1);

    private BoothPopupKind _activePopup = BoothPopupKind.None;
    private bool _registeredZeroFlash;
    private bool _isEditingPerspective;
    private int _draggingCornerIndex = -1;
    private double _shutterAlpha;

    public event Action? ExitedToDesktop;
    public event Action<byte[], float, float>? SendCompositeToWhiteboardRequested;

    public VideoBoothWindow()
    {
        InitializeComponent();

        var settings = App.CurrentApp.SettingsService.Current;
        _booth = new BoothSessionManager(settings);
        // 展台讲评默认配置鲜明课堂批注红笔，开窗提笔即批改试卷
        _booth.LiveInkSession.ActiveTool = CanvasWorkTool.Pen;
        _booth.LiveInkSession.ActiveColorArgb = 0xFFE53935;

        _surface = new InkCanvasSurfaceControl(
            _booth.ActiveInkSession,
            () => App.CurrentApp.SettingsService.Current,
            App.CurrentApp.PerformanceTelemetry)
        {
            DrawOpaqueBackground = false,
            AllowViewportPanZoom = true,
            CustomBackgroundProvider = () => _booth.AcquireCurrentDisplayBitmap()
        };
        _surface.CanvasPointerPressed += () =>
        {
            if (_activePopup != BoothPopupKind.None)
            {
                CloseActivePopup();
            }
        };
        SurfaceHost.Content = _surface;

        LeftZoneHost.RenderTransform = _leftScale;
        CenterZoneHost.RenderTransform = _centerScale;
        RightZoneHost.RenderTransform = _rightScale;

        CameraPlaceholderIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        CameraPlaceholderIcon.Text = FluentIcons.VideoRegular;

        PopupHeaderIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        PopupCloseBtn.Content = new TextBlock
        {
            Text = FluentIcons.DismissRegular,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        // 弹层严格阻断指针事件穿透到底层画面
        ActivePopupCard.PointerPressed += (_, e) => e.Handled = true;
        ActivePopupCard.PointerMoved += (_, e) => e.Handled = true;
        ActivePopupCard.PointerReleased += (_, e) => e.Handled = true;

        _booth.FrameUpdated += () => Dispatcher.UIThread.Post(() =>
        {
            UpdateCameraPlaceholder();
            _surface.RequestImmediateRepaint();
        });
        _booth.PagesChanged += () => Dispatcher.UIThread.Post(OnBoothPagesChanged);

        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBorder.IsVisible = false;
        };
        _shutterTimer.Tick += OnShutterFlashTick;

        SizeChanged += (_, _) =>
        {
            ApplyResponsiveDockScale();
            if (_isEditingPerspective) RenderPerspectiveHandles();
        };
        KeyDown += OnWindowKeyDown;

        Closed += async (_, _) =>
        {
            _toastTimer.Stop();
            _shutterTimer.Stop();
            _surface.Dispose();
            await _booth.DisposeAsync();
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        RebuildBottomDock(settings);
        ApplySettings(settings);
        RefreshAllIndicators();
        StretchToPrimaryMonitor();
    }

    public async void ShowZeroFlash()
    {
        StretchToPrimaryMonitor();
        var settings = App.CurrentApp.SettingsService.Current;
        _booth.UpdateSettings(settings);
        ApplySettings(settings);

        if (!settings.BoothRememberLastPage)
        {
            _booth.SelectVirtualPage(-1);
        }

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
                _registeredZeroFlash = true;
                await App.CurrentApp.ZOrderManager.RegisterAndShowZeroFlashAsync(
                    WindowId,
                    handle,
                    SuiteWindowRole.SuiteCanvas,
                    isOpaqueFullscreen: true,
                    activate: true);
            }

            Opacity = 1;
            ApplyResponsiveDockScale();
            _ = App.CurrentApp.FabricBus.EmitEventAsync(InkGlideCapabilitiesCatalog.EventBoothEntered);
            _ = App.CurrentApp.FabricBus.ReportRuntimeStatesAsync(mode: "Booth");
        }, DispatcherPriority.Loaded);

        await StartCameraPreviewAsync();
    }

    public void ApplySettings(InkGlideSettings settings)
    {
        RebuildBottomDock(settings);
        _surface.ReconfigureTargetFps(settings.PerformanceCanvasFps);
        RefreshAllIndicators();
        ApplyResponsiveDockScale();
    }

    private async Task StartCameraPreviewAsync(string? specificDeviceId = null)
    {
        CameraPlaceholderTitle.Text = "正在查找展台设备...";
        CameraPlaceholderDesc.Text = "正在初始化摄像头采集通道，请稍候。";
        UpdateCameraPlaceholder();

        var ok = await _booth.StartPreviewAsync(specificDeviceId);
        Dispatcher.UIThread.Post(() =>
        {
            UpdateCameraPlaceholder();
            if (!ok && _booth.CurrentVirtualPageIndex == -1)
            {
                CameraPlaceholderTitle.Text = "未连接展台摄像头";
                CameraPlaceholderDesc.Text = _booth.CameraStatusMessage;
            }
            if (_activePopup == BoothPopupKind.BoothMenu)
            {
                BuildPopupContent(BoothPopupKind.BoothMenu);
            }
        });
    }

    private void UpdateCameraPlaceholder()
    {
        var hasContent = _booth.CurrentVirtualPageIndex >= 0 || _booth.IsStreaming;
        CameraPlaceholderPanel.IsVisible = !hasContent;
    }

    private void OnBoothPagesChanged()
    {
        var session = _booth.ActiveInkSession;
        // 切换拍照页后沿用红笔批注习惯，避免默认黑笔落在深色试卷阴影上看不清
        if (session.ActiveColorArgb == 0xFF1E1E1E && session.CurrentPage.Strokes.Count == 0)
        {
            session.ActiveColorArgb = 0xFFE53935;
        }

        _surface.Session = session;
        if (_booth.CurrentVirtualPageIndex < 0 && _isEditingPerspective)
        {
            ExitPerspectiveEditMode();
        }
        else if (_isEditingPerspective)
        {
            RenderPerspectiveHandles();
        }

        if (_activePopup is BoothPopupKind.AlbumLeft or BoothPopupKind.AlbumRight)
        {
            BuildPopupContent(_activePopup);
        }

        UpdateCameraPlaceholder();
        RefreshAllIndicators();
        _surface.RequestImmediateRepaint();
    }

    // 底部三段式胶囊构建

    private void RebuildBottomDock(InkGlideSettings settings)
    {
        LeftZoneHost.Children.Clear();
        CenterZoneHost.Children.Clear();
        RightZoneHost.Children.Clear();
        _allTiles.Clear();
        _tileMap.Clear();

        var leftIds = BoothToolbarCatalog.NormalizeZone(settings.BoothToolbarLeftItems, BoothToolbarCatalog.DefaultLeftItems, allowEmpty: true);
        var centerIds = BoothToolbarCatalog.NormalizeZone(settings.BoothToolbarCenterItems, BoothToolbarCatalog.DefaultCenterItems, allowEmpty: false);
        var rightIds = BoothToolbarCatalog.NormalizeZone(settings.BoothToolbarRightItems, BoothToolbarCatalog.DefaultRightItems, allowEmpty: true);

        // 兼容全局「左下角退出按钮」偏好：若左区尚未显式摆放退出按钮且设置启用了左下角退出，则在左端自动补齐
        var showBottomLeftExit = settings.ExitButtonLayout is ExitButtonLayout.BothBottomLeftAndCenter or ExitButtonLayout.BottomLeftOnly;
        if (showBottomLeftExit && !leftIds.Any(id => string.Equals(id, "exit", StringComparison.OrdinalIgnoreCase)))
        {
            leftIds.Insert(0, BoothToolbarCatalog.SeparatorId);
            leftIds.Insert(0, "exit");
        }

        BuildZoneCapsules(LeftZoneHost, leftIds, settings, isLeftZone: true);
        BuildZoneCapsules(CenterZoneHost, centerIds, settings, isLeftZone: false);
        BuildZoneCapsules(RightZoneHost, rightIds, settings, isLeftZone: false);
    }

    private void BuildZoneCapsules(
        StackPanel zoneHost,
        IReadOnlyList<string> itemIds,
        InkGlideSettings settings,
        bool isLeftZone)
    {
        var currentSegment = new List<(string Key, string Icon, string Label, bool IsRed, Action Click)>();

        void FlushSegment()
        {
            if (currentSegment.Count == 0) return;
            zoneHost.Children.Add(BuildGroupCapsule(currentSegment));
            currentSegment.Clear();
        }

        foreach (var id in itemIds)
        {
            if (string.Equals(id, BoothToolbarCatalog.SeparatorId, StringComparison.OrdinalIgnoreCase))
            {
                FlushSegment();
                continue;
            }

            if (string.Equals(id, "correction", StringComparison.OrdinalIgnoreCase) && !settings.BoothEnablePerspectiveCrop)
            {
                continue;
            }

            if (TryCreateBoothItemSpec(id, isLeftZone, out var spec))
            {
                currentSegment.Add(spec);
            }
        }

        FlushSegment();
    }

    private bool TryCreateBoothItemSpec(
        string id,
        bool isLeftZone,
        out (string Key, string Icon, string Label, bool IsRed, Action Click) spec)
    {
        switch (id)
        {
            case "prevPage":
                spec = ("prevPage", FluentIcons.ArrowLeftFilled, "上一页", false, OnPrevVirtualPageAction);
                return true;
            case "pageInfo":
                spec = ("pageInfo", "直播", "页面", false, () => TogglePopup(isLeftZone ? BoothPopupKind.AlbumLeft : BoothPopupKind.AlbumRight));
                return true;
            case "nextPage":
                spec = ("nextPage", FluentIcons.ArrowRightFilled, "下一页", false, OnNextVirtualPageAction);
                return true;
            case "boothMenu":
                spec = ("boothMenu", FluentIcons.SettingsFilled, "展台设置", false, () => TogglePopup(BoothPopupKind.BoothMenu));
                return true;
            case "capture":
                spec = ("capture", FluentIcons.CameraFilled, "拍照", false, OnCapturePhotoAction);
                return true;
            case "freeze":
                spec = ("freeze", FluentIcons.WeatherSnowflakeFilled, "冻结", false, OnToggleFreezeAction);
                return true;
            case "rotate":
                spec = ("rotate", FluentIcons.ArrowRotateClockwiseFilled, "旋转", false, OnRotateAction);
                return true;
            case "correction":
                spec = ("correction", FluentIcons.CropFilled, "矫正", false, OnTogglePerspectiveAction);
                return true;
            case "scan":
                spec = ("scan", FluentIcons.SparkleFilled, "扫描", false, OnCycleScanFilterAction);
                return true;
            case "import":
                spec = ("import", FluentIcons.ImageAddFilled, "导入", false, OnImportPhotoAction);
                return true;
            case "pen":
                spec = ("pen", FluentIcons.EditFilled, "批注", false, OnPenToolAction);
                return true;
            case "roaming":
                spec = ("roaming", FluentIcons.HandRightFilled, "漫游", false, OnRoamingToolAction);
                return true;
            case "eraser":
                spec = ("eraser", FluentIcons.EraserFilled, "橡皮", false, OnEraserToolAction);
                return true;
            case "strokeEraser":
                spec = ("strokeEraser", FluentIcons.EraserSegmentFilled, "线擦", false, OnStrokeEraserToolAction);
                return true;
            case "undo":
                spec = ("undo", FluentIcons.ArrowUndoFilled, "撤销", false, OnUndoAction);
                return true;
            case "redo":
                spec = ("redo", FluentIcons.ArrowRedoFilled, "重做", false, OnRedoAction);
                return true;
            case "clearInk":
                spec = ("clearInk", FluentIcons.DeleteFilled, "清墨", true, OnClearInkAction);
                return true;
            case "tools":
                spec = ("tools", FluentIcons.GridFilled, "工具", false, () => TogglePopup(BoothPopupKind.Tools));
                return true;
            case "exit":
                spec = ("exit", isLeftZone ? FluentIcons.ArrowExitFilled : FluentIcons.DismissCircleFilled, "退出", false, OnExitBoothAction);
                return true;
            case "livePage":
                spec = ("livePage", FluentIcons.VideoFilled, "直播页", false, OnReturnToLiveAction);
                return true;
            case "album":
                spec = ("album", FluentIcons.ImageMultipleFilled, "相册", false, () => TogglePopup(isLeftZone ? BoothPopupKind.AlbumLeft : BoothPopupKind.AlbumRight));
                return true;
            default:
                spec = default;
                return false;
        }
    }

    private Border BuildGroupCapsule(IReadOnlyList<(string Key, string Icon, string Label, bool IsRed, Action Click)> items)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        for (var i = 0; i < items.Count; i++)
        {
            var seg = items.Count == 1
                ? TileSegmentPosition.Single
                : i == 0
                    ? TileSegmentPosition.First
                    : i == items.Count - 1
                        ? TileSegmentPosition.Last
                        : TileSegmentPosition.Middle;

            var tile = CreateBoothTile(items[i].Key, items[i].Icon, items[i].Label, seg, items[i].IsRed, items[i].Click);
            stack.Children.Add(tile.RootBorder);
            _allTiles.Add(tile);
            if (!_tileMap.TryGetValue(tile.Key, out var list))
            {
                list = [];
                _tileMap[tile.Key] = list;
            }
            list.Add(tile);
        }

        var groupBorder = new Border
        {
            CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(0),
            ClipToBounds = true,
            Background = new SolidColorBrush(BarBg),
            BoxShadow = new BoxShadows(new BoxShadow { OffsetX = 0, OffsetY = 2, Blur = 6, Color = Color.Parse("#30000000") }),
            Child = stack
        };
        groupBorder.PointerPressed += (_, e) => e.Handled = true;
        groupBorder.PointerMoved += (_, e) => e.Handled = true;
        groupBorder.PointerReleased += (_, e) => e.Handled = true;
        return groupBorder;
    }

    private BoothTileHandle CreateBoothTile(
        string key,
        string iconOrText,
        string label,
        TileSegmentPosition segment,
        bool isRedEmphasis,
        Action onClick)
    {
        var isPageCounter = key == "pageInfo";
        var iconText = new TextBlock
        {
            Text = iconOrText,
            FontFamily = isPageCounter ? FontFamily.Default : SuiteUiResources.FluentIconsFontFamily,
            FontSize = isPageCounter ? 14 : 19,
            FontWeight = isPageCounter ? FontWeight.Bold : FontWeight.Normal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, isPageCounter ? 2 : 0, 0, 0)
        };

        var labelText = new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom
        };

        var contentGrid = new Grid { Margin = new Thickness(0, 6, 0, 4) };
        contentGrid.Children.Add(iconText);
        contentGrid.Children.Add(labelText);

        var corner = segment switch
        {
            TileSegmentPosition.Single => new CornerRadius(5),
            TileSegmentPosition.First => new CornerRadius(5, 0, 0, 5),
            TileSegmentPosition.Last => new CornerRadius(0, 5, 5, 0),
            _ => new CornerRadius(0)
        };

        var border = new Border
        {
            Width = key is "boothMenu" or "livePage" ? 58 : 54,
            Height = 50,
            CornerRadius = corner,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = contentGrid
        };

        var handle = new BoothTileHandle
        {
            Key = key,
            RootBorder = border,
            IconText = iconText,
            LabelText = labelText,
            IsRedEmphasis = isRedEmphasis
        };

        border.PointerEntered += (_, _) =>
        {
            handle.IsPointerOver = true;
            ApplyTileVisual(handle);
        };
        border.PointerExited += (_, _) =>
        {
            handle.IsPointerOver = false;
            ApplyTileVisual(handle);
        };
        border.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(border).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            if (!handle.IsEnabled) return;
            onClick();
        };

        return handle;
    }

    private void ApplyTileVisual(BoothTileHandle tile)
    {
        tile.RootBorder.Opacity = tile.IsEnabled ? 1.0 : 0.34;
        if (tile.IsSelected)
        {
            tile.RootBorder.Background = new SolidColorBrush(BarSelectedBg);
            tile.IconText.Foreground = Brushes.White;
            tile.LabelText.Foreground = Brushes.White;
            return;
        }

        tile.RootBorder.Background = tile.IsPointerOver && tile.IsEnabled
            ? new SolidColorBrush(BarHover)
            : Brushes.Transparent;

        var fg = new SolidColorBrush(tile.IsRedEmphasis ? BarRedFg : BarFg);
        tile.IconText.Foreground = fg;
        tile.LabelText.Foreground = fg;
    }

    private void RefreshAllIndicators()
    {
        var cur = _booth.CurrentVirtualPageIndex;
        var totalPhotos = _booth.PhotoPages.Count;
        var session = _booth.ActiveInkSession;
        var activeFilter = cur >= 0 ? _booth.PhotoPages[cur].Filter : _booth.LiveFilter;

        if (_tileMap.TryGetValue("pageInfo", out var infoList))
        {
            foreach (var info in infoList)
            {
                info.IconText.Text = cur < 0 ? "直播" : $"{cur + 1}/{totalPhotos}";
                info.LabelText.Text = cur < 0 ? $"相册({totalPhotos})" : "照片页";
            }
        }

        SetTileState("prevPage", false, cur > -1);
        SetTileState("pageInfo", _activePopup is BoothPopupKind.AlbumLeft or BoothPopupKind.AlbumRight, true);
        SetTileState("nextPage", false, cur < totalPhotos - 1);
        SetTileState("boothMenu", _activePopup == BoothPopupKind.BoothMenu, true);

        SetTileState("capture", false, cur < 0 && _booth.IsStreaming);
        SetTileState("freeze", cur < 0 && _booth.IsLiveFrozen, cur < 0 && _booth.IsStreaming);
        SetTileState("correction", _isEditingPerspective, cur >= 0);
        SetTileState("scan", activeFilter != BoothScanFilter.Original, true);

        SetTileState("pen", !_surface.IsRoamingMode && session.ActiveTool == CanvasWorkTool.Pen, true);
        SetTileState("roaming", _surface.IsRoamingMode, true);
        SetTileState("eraser", !_surface.IsRoamingMode && session.ActiveTool == CanvasWorkTool.Eraser && session.ActiveEraserMode != EraserToolMode.StrokeErase, true);
        SetTileState("strokeEraser", !_surface.IsRoamingMode && session.ActiveTool == CanvasWorkTool.Eraser && session.ActiveEraserMode == EraserToolMode.StrokeErase, true);
        SetTileState("undo", false, session.CanUndo);
        SetTileState("redo", false, session.CanRedo);
        SetTileState("tools", _activePopup == BoothPopupKind.Tools, true);

        SetTileState("livePage", cur < 0, true);
        SetTileState("album", _activePopup is BoothPopupKind.AlbumLeft or BoothPopupKind.AlbumRight, true);
    }

    private void SetTileState(string key, bool selected, bool enabled)
    {
        if (!_tileMap.TryGetValue(key, out var tiles)) return;
        foreach (var tile in tiles)
        {
            tile.IsSelected = selected;
            tile.IsEnabled = enabled;
            ApplyTileVisual(tile);
        }
    }

    // 核心底栏工具动作

    private void OnPrevVirtualPageAction()
    {
        if (_booth.CurrentVirtualPageIndex > -1)
        {
            _booth.SelectVirtualPage(_booth.CurrentVirtualPageIndex - 1);
        }
    }

    private void OnNextVirtualPageAction()
    {
        if (_booth.CurrentVirtualPageIndex < _booth.PhotoPages.Count - 1)
        {
            _booth.SelectVirtualPage(_booth.CurrentVirtualPageIndex + 1);
        }
    }

    private void OnReturnToLiveAction()
    {
        CloseActivePopup();
        _booth.SelectVirtualPage(-1);
    }

    private void OnCapturePhotoAction()
    {
        CloseActivePopup();
        var captured = _booth.CapturePhoto();
        if (captured is null)
        {
            ShowToast("暂无实时展台画面可拍摄，请先连接摄像头或导入照片");
            return;
        }

        TriggerShutterFlash();
        ShowToast($"已拍摄第 {_booth.PhotoPages.Count} 张试卷照片");
    }

    private void OnToggleFreezeAction()
    {
        CloseActivePopup();
        if (_booth.CurrentVirtualPageIndex >= 0)
        {
            ShowToast("当前已在静态拍照页，可直接书写批注");
            return;
        }
        _booth.ToggleFreezeLive();
        RefreshAllIndicators();
        ShowToast(_booth.IsLiveFrozen ? "已冻结实时展台画面" : "已恢复实时画面");
    }

    private void OnRotateAction()
    {
        _booth.RotateCurrent90();
        if (_isEditingPerspective) RenderPerspectiveHandles();
    }

    private void OnTogglePerspectiveAction()
    {
        CloseActivePopup();
        if (_booth.CurrentVirtualPageIndex < 0)
        {
            ShowToast("请先拍照或切换到照片页，再进行四角透视矫正");
            return;
        }

        _isEditingPerspective = !_isEditingPerspective;
        PerspectiveOverlayCanvas.IsVisible = _isEditingPerspective;
        PerspectiveActionBar.IsVisible = _isEditingPerspective;
        if (_isEditingPerspective)
        {
            RenderPerspectiveHandles();
        }
        RefreshAllIndicators();
    }

    private void ExitPerspectiveEditMode()
    {
        _isEditingPerspective = false;
        PerspectiveOverlayCanvas.IsVisible = false;
        PerspectiveActionBar.IsVisible = false;
        RefreshAllIndicators();
    }

    private void OnCycleScanFilterAction()
    {
        var cur = _booth.CurrentVirtualPageIndex >= 0
            ? _booth.PhotoPages[_booth.CurrentVirtualPageIndex].Filter
            : _booth.LiveFilter;
        var next = cur switch
        {
            BoothScanFilter.Original => BoothScanFilter.BrightenDeShadow,
            BoothScanFilter.BrightenDeShadow => BoothScanFilter.HighContrastPaper,
            _ => BoothScanFilter.Original
        };
        _booth.SetScanFilter(next);
        RefreshAllIndicators();

        var name = next switch
        {
            BoothScanFilter.BrightenDeShadow => "增亮去阴影",
            BoothScanFilter.HighContrastPaper => "黑白试卷增强",
            _ => "原图模式"
        };
        ShowToast($"文档扫描增强：{name}");
    }

    private async void OnImportPhotoAction()
    {
        CloseActivePopup();
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择要导入展台的试卷照片",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("图片文件") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp"] }]
        });
        if (files.Count == 0) return;

        var importedCount = 0;
        foreach (var file in files)
        {
            if (_booth.ImportPhotoFromFile(file.Path.LocalPath) is not null)
            {
                importedCount++;
            }
        }

        if (importedCount > 0)
        {
            ShowToast($"已导入 {importedCount} 张照片至展台相册");
        }
    }

    private void OnPenToolAction()
    {
        var session = _booth.ActiveInkSession;
        var alreadyPen = !_surface.IsRoamingMode && session.ActiveTool == CanvasWorkTool.Pen;
        _surface.IsRoamingMode = false;
        session.ActiveTool = CanvasWorkTool.Pen;
        if (alreadyPen)
        {
            TogglePopup(BoothPopupKind.Pen);
        }
        else
        {
            CloseActivePopup();
        }
        RefreshAllIndicators();
    }

    private void OnRoamingToolAction()
    {
        if (_surface.IsRoamingMode)
        {
            TogglePopup(BoothPopupKind.Roaming);
        }
        else
        {
            CloseActivePopup();
            _surface.IsRoamingMode = true;
            ShowToast("已进入漫游模式：拖拽画面平移，滚轮或双指缩放（墨迹同步跟随）");
        }
        RefreshAllIndicators();
    }

    private void OnEraserToolAction()
    {
        var session = _booth.ActiveInkSession;
        var alreadyAreaEraser = !_surface.IsRoamingMode &&
                                session.ActiveTool == CanvasWorkTool.Eraser &&
                                session.ActiveEraserMode != EraserToolMode.StrokeErase;
        _surface.IsRoamingMode = false;
        session.ActiveTool = CanvasWorkTool.Eraser;
        if (session.ActiveEraserMode == EraserToolMode.StrokeErase)
        {
            session.ActiveEraserMode = EraserToolMode.AreaBlock;
        }
        if (alreadyAreaEraser)
        {
            TogglePopup(BoothPopupKind.Eraser);
        }
        else
        {
            CloseActivePopup();
        }
        RefreshAllIndicators();
    }

    private void OnStrokeEraserToolAction()
    {
        var session = _booth.ActiveInkSession;
        _surface.IsRoamingMode = false;
        session.ActiveTool = CanvasWorkTool.Eraser;
        session.ActiveEraserMode = EraserToolMode.StrokeErase;
        CloseActivePopup();
        RefreshAllIndicators();
    }

    private void OnUndoAction()
    {
        CloseActivePopup();
        _booth.ActiveInkSession.Undo(App.CurrentApp.SettingsService.Current.TwoStageUndoForSnapped);
        RefreshAllIndicators();
        _surface.RequestImmediateRepaint();
    }

    private void OnRedoAction()
    {
        CloseActivePopup();
        _booth.ActiveInkSession.Redo();
        RefreshAllIndicators();
        _surface.RequestImmediateRepaint();
    }

    private void OnClearInkAction()
    {
        CloseActivePopup();
        _booth.ActiveInkSession.ClearCurrentPage(keepImages: true);
        RefreshAllIndicators();
        _surface.RequestImmediateRepaint();
        ShowToast("已清空当前展台页批注墨迹");
    }

    // 向上弹层构建

    private void TogglePopup(BoothPopupKind kind)
    {
        if (_activePopup == kind)
        {
            CloseActivePopup();
            return;
        }

        _activePopup = kind;
        ActivePopupCard.HorizontalAlignment = kind switch
        {
            BoothPopupKind.BoothMenu or BoothPopupKind.AlbumLeft => HorizontalAlignment.Left,
            BoothPopupKind.AlbumRight => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center
        };

        BuildPopupContent(kind);
        ActivePopupCard.IsVisible = true;
        RefreshAllIndicators();
    }

    private void CloseActivePopup()
    {
        _activePopup = BoothPopupKind.None;
        ActivePopupCard.IsVisible = false;
        RefreshAllIndicators();
    }

    private void BuildPopupContent(BoothPopupKind kind)
    {
        PopupBodyHost.Children.Clear();
        switch (kind)
        {
            case BoothPopupKind.BoothMenu:
                PopupHeaderIcon.Text = FluentIcons.SettingsRegular;
                PopupHeaderTitle.Text = "视频展台设备与画质设置";
                BuildBoothMenuPopup();
                break;

            case BoothPopupKind.Pen:
                PopupHeaderIcon.Text = FluentIcons.EditFilled;
                PopupHeaderTitle.Text = "展台批注画笔";
                BuildPenPopup();
                break;

            case BoothPopupKind.Roaming:
                PopupHeaderIcon.Text = FluentIcons.HandRightRegular;
                PopupHeaderTitle.Text = "画面缩放与视口复位";
                BuildRoamingPopup();
                break;

            case BoothPopupKind.Eraser:
                PopupHeaderIcon.Text = FluentIcons.EraserRegular;
                PopupHeaderTitle.Text = "橡皮擦与清墨";
                BuildEraserPopup();
                break;

            case BoothPopupKind.Tools:
                PopupHeaderIcon.Text = FluentIcons.GridRegular;
                PopupHeaderTitle.Text = "合图导出与联动工具";
                BuildToolsPopup();
                break;

            case BoothPopupKind.AlbumLeft:
            case BoothPopupKind.AlbumRight:
                PopupHeaderIcon.Text = FluentIcons.ImageMultipleRegular;
                PopupHeaderTitle.Text = $"展台相册（直播 + {_booth.PhotoPages.Count} 张照片）";
                BuildAlbumPopup();
                break;
        }
    }

    private void BuildBoothMenuPopup()
    {
        var settings = App.CurrentApp.SettingsService.Current;

        // 1. 摄像头设备选择 + 刷新按钮
        PopupBodyHost.Children.Add(CreateSectionLabel("摄像头与高拍仪设备"));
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
            var clone = settings.Clone();
            clone.BoothPreferredCameraId = chosen.DeviceId;
            await App.CurrentApp.SettingsService.SaveAsync(clone, ["booth.preferredCameraId"]);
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
        ToolTip.SetTip(refreshBtn, "重新枚举并连接摄像头");
        refreshBtn.Click += async (_, _) => await StartCameraPreviewAsync();
        camRow.Children.Add(camCombo);
        Grid.SetColumn(refreshBtn, 2);
        camRow.Children.Add(refreshBtn);
        PopupBodyHost.Children.Add(camRow);

        // 2. 原生分辨率与帧率自主选择（直接读取摄像头驱动上报的全部可用档位）
        PopupBodyHost.Children.Add(CreateSectionLabel("原生分辨率与帧率"));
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
            var clone = settings.Clone();
            clone.BoothLastResolutionKey = string.IsNullOrWhiteSpace(chosenKey) ? null : chosenKey;
            await App.CurrentApp.SettingsService.SaveAsync(clone, ["booth.lastResolutionKey"]);
            _booth.UpdateSettings(clone);

            var switched = await _booth.SwitchFormatAsync(clone.BoothLastResolutionKey);
            Dispatcher.UIThread.Post(() =>
            {
                if (_activePopup == BoothPopupKind.BoothMenu)
                {
                    BuildPopupContent(BoothPopupKind.BoothMenu);
                }

                var active = _booth.ActiveFormat;
                ShowToast(active is not null
                    ? $"已切换分辨率：{active.DisplayText}"
                    : switched ? "已更新展台采集分辨率" : "该高拍仪拒绝切换此分辨率，已保持当前画面");
            });
        };
        PopupBodyHost.Children.Add(resCombo);

        var activeFmt = _booth.ActiveFormat;
        PopupBodyHost.Children.Add(new TextBlock
        {
            Text = activeFmt is not null
                ? $"当前实际输出：{activeFmt.DisplayText} · {activeFmt.Subtype}（共 {formats.Count} 档原生模式）"
                : "连接摄像头后将自动读取全部支持的原生分辨率与帧率",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#FF52525B")),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, -4, 0, 2)
        });

        // 3. 镜像翻转
        PopupBodyHost.Children.Add(CreateSectionLabel("画面镜像翻转"));
        var mirrorGrid = new UniformGrid { Columns = 2 };
        var isMirrorH = _booth.CurrentVirtualPageIndex >= 0
            ? _booth.PhotoPages[_booth.CurrentVirtualPageIndex].MirrorHorizontal
            : _booth.LiveMirrorHorizontal;
        var isMirrorV = _booth.CurrentVirtualPageIndex >= 0
            ? _booth.PhotoPages[_booth.CurrentVirtualPageIndex].MirrorVertical
            : _booth.LiveMirrorVertical;

        var hBtn = CreateSelectableTile(isMirrorH, CreateIconLabelRow(FluentIcons.FlipHorizontalRegular, "水平镜像"));
        hBtn.Click += (_, _) => { _booth.ToggleMirrorHorizontal(); BuildPopupContent(BoothPopupKind.BoothMenu); };
        var vBtn = CreateSelectableTile(isMirrorV, CreateIconLabelRow(FluentIcons.FlipVerticalRegular, "垂直镜像"));
        vBtn.Click += (_, _) => { _booth.ToggleMirrorVertical(); BuildPopupContent(BoothPopupKind.BoothMenu); };
        mirrorGrid.Children.Add(hBtn);
        mirrorGrid.Children.Add(vBtn);
        PopupBodyHost.Children.Add(mirrorGrid);

        // 4. 文档扫描方案
        PopupBodyHost.Children.Add(CreateSectionLabel("文档扫描增强方案"));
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
            var btn = CreateSelectableTile(curFilter == filter, new TextBlock
            {
                Text = name,
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            btn.Click += (_, _) =>
            {
                _booth.SetScanFilter(filter);
                RefreshAllIndicators();
                BuildPopupContent(BoothPopupKind.BoothMenu);
            };
            scanGrid.Children.Add(btn);
        }
        PopupBodyHost.Children.Add(scanGrid);

        // 5. 可折叠硬件画质调节（亮度 / 对比度 / 曝光 / 白平衡）
        var ranges = _booth.QueryCameraAdjustments();
        var proStack = new StackPanel { Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        if (!ranges.SupportsBrightness && !ranges.SupportsContrast && !ranges.SupportsExposure && !ranges.SupportsWhiteBalance)
        {
            proStack.Children.Add(new TextBlock
            {
                Text = "当前摄像头未开放 UVC 硬件调参接口，可优先使用上方扫描增强方案优化试卷清晰度。",
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.Parse("#FF525866")),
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
            Header = "专业硬件成像调节（亮度 / 对比度 / 曝光 / 白平衡）",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsExpanded = false,
            Content = proStack
        });
    }

    private static Grid BuildCameraSliderRow(string label, bool enabled, double min, double max, double current, Action<double> onChanged)
    {
        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("48,*,42") };
        grid.Children.Add(new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        var valText = new TextBlock { Text = current.ToString("0"), FontSize = 11.5, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider
        {
            IsEnabled = enabled,
            Minimum = min,
            Maximum = Math.Max(min + 1, max),
            Value = Math.Clamp(current, min, Math.Max(min + 1, max)),
            Margin = new Thickness(8, 0),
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

    private void BuildPenPopup()
    {
        var session = _booth.ActiveInkSession;
        var settings = App.CurrentApp.SettingsService.Current;

        var typeGrid = new UniformGrid { Columns = 4 };
        (PenToolType Type, string Name, string Glyph)[] penTypes =
        [
            (PenToolType.HardPen, "硬笔", FluentIcons.EditFilled),
            (PenToolType.SoftPen, "软笔", FluentIcons.CalligraphyPenRegular),
            (PenToolType.Highlighter, "荧光笔", FluentIcons.HighlightFilled),
            (PenToolType.Laser, "激光笔", FluentIcons.FlashFilled)
        ];
        foreach (var (type, name, glyph) in penTypes)
        {
            var btn = CreateSelectableTile(session.ActivePenType == type, new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = glyph, FontFamily = SuiteUiResources.FluentIconsFontFamily, FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center },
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
                BuildPopupContent(BoothPopupKind.Pen);
            };
            typeGrid.Children.Add(btn);
        }
        PopupBodyHost.Children.Add(typeGrid);

        var paletteGrid = new UniformGrid { Columns = 8 };
        foreach (var hex in settings.CustomColorPalette.Take(8))
        {
            if (!Color.TryParse(hex, out var c)) continue;
            var argb = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
            var isCur = session.ActiveColorArgb == argb;
            var ringBtn = new Button
            {
                Width = 34,
                Height = 34,
                Margin = new Thickness(2),
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(17),
                Background = Brushes.Transparent,
                BorderBrush = isCur ? new SolidColorBrush(BarSelectedBg) : Brushes.Transparent,
                BorderThickness = new Thickness(2.2),
                Content = new Border
                {
                    Width = 24,
                    Height = 24,
                    CornerRadius = new CornerRadius(12),
                    Background = new SolidColorBrush(c),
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
                BuildPopupContent(BoothPopupKind.Pen);
            };
            paletteGrid.Children.Add(ringBtn);
        }
        PopupBodyHost.Children.Add(paletteGrid);

        var isHighlighter = session.ActivePenType == PenToolType.Highlighter;
        var currentW = session.ActivePenWidthOverride > 0.5f
            ? session.ActivePenWidthOverride
            : isHighlighter ? (float)settings.HighlighterWidth : (float)settings.HardPenWidth;
        var slider = new Slider
        {
            Minimum = isHighlighter ? 10 : 1.5,
            Maximum = isHighlighter ? 44 : 18,
            Value = Math.Clamp(currentW, isHighlighter ? 10 : 1.5, isHighlighter ? 44 : 18)
        };
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property == Slider.ValueProperty)
            {
                session.ActivePenWidthOverride = (float)slider.Value;
            }
        };
        PopupBodyHost.Children.Add(slider);
    }

    private void BuildRoamingPopup()
    {
        var pct = Math.Round(_booth.ActiveInkSession.CurrentPage.ViewportScale * 100);
        PopupBodyHost.Children.Add(new TextBlock
        {
            Text = $"当前画面缩放：{pct:0}% · 批注墨迹与画面自动锁死对齐",
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        var row = new UniformGrid { Columns = 3 };
        row.Children.Add(CreateActionButton(FluentIcons.ZoomOutRegular, "缩小", () =>
        {
            _booth.ActiveInkSession.ApplyZoom(0.82f, (float)(Bounds.Width * 0.5), (float)(Bounds.Height * 0.5));
            _surface.RequestImmediateRepaint();
            BuildPopupContent(BoothPopupKind.Roaming);
        }));
        row.Children.Add(CreateActionButton(FluentIcons.ArrowResetRegular, "100% 复位", () =>
        {
            _booth.ActiveInkSession.ResetViewport();
            _surface.RequestImmediateRepaint();
            BuildPopupContent(BoothPopupKind.Roaming);
        }));
        row.Children.Add(CreateActionButton(FluentIcons.ZoomInRegular, "放大", () =>
        {
            _booth.ActiveInkSession.ApplyZoom(1.22f, (float)(Bounds.Width * 0.5), (float)(Bounds.Height * 0.5));
            _surface.RequestImmediateRepaint();
            BuildPopupContent(BoothPopupKind.Roaming);
        }));
        PopupBodyHost.Children.Add(row);
    }

    private void BuildEraserPopup()
    {
        var session = _booth.ActiveInkSession;
        var modeGrid = new UniformGrid { Columns = 3 };
        (EraserToolMode Mode, string Label, string Glyph)[] modes =
        [
            (EraserToolMode.AreaBlock, "黑板擦", FluentIcons.EraserRegular),
            (EraserToolMode.AreaCircle, "圆形擦", FluentIcons.CircleRegular),
            (EraserToolMode.StrokeErase, "线条擦", FluentIcons.EraserSegmentRegular)
        ];
        foreach (var (mode, label, glyph) in modes)
        {
            var btn = CreateSelectableTile(session.ActiveEraserMode == mode, new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = glyph, FontFamily = SuiteUiResources.FluentIconsFontFamily, FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = label, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center }
                }
            });
            btn.Click += (_, _) =>
            {
                session.ActiveEraserMode = mode;
                session.ActiveTool = CanvasWorkTool.Eraser;
                _surface.IsRoamingMode = false;
                RefreshAllIndicators();
                BuildPopupContent(BoothPopupKind.Eraser);
            };
            modeGrid.Children.Add(btn);
        }
        PopupBodyHost.Children.Add(modeGrid);

        var clearBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(12, 9),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.Parse("#FFDC2626")),
            Foreground = Brushes.White,
            FontWeight = FontWeight.SemiBold,
            Content = "清空当前展台页全部批注墨迹"
        };
        clearBtn.Click += (_, _) => OnClearInkAction();
        PopupBodyHost.Children.Add(clearBtn);
    }

    private void BuildToolsPopup()
    {
        var grid = new UniformGrid { Columns = 2 };
        grid.Children.Add(CreateActionButton(FluentIcons.SaveRegular, "导出高清合图 PNG", () => { ExportCompositePng(); CloseActivePopup(); }));
        grid.Children.Add(CreateActionButton(FluentIcons.WhiteboardRegular, "一键送入自由白板", () => { SendCompositeToWhiteboard(); CloseActivePopup(); }));
        grid.Children.Add(CreateActionButton(FluentIcons.ArrowResetRegular, "复位缩放与视角", () =>
        {
            _booth.ActiveInkSession.ResetViewport();
            _surface.RequestImmediateRepaint();
            CloseActivePopup();
        }));
        grid.Children.Add(CreateActionButton(FluentIcons.ImageAddRegular, "导入本地试卷照片", () => OnImportPhotoAction()));
        grid.Children.Add(CreateActionButton(FluentIcons.PeopleRegular, "课堂点名与计时", () => { CloseActivePopup(); App.CurrentApp.ShowFRandomWindow(); }));
        grid.Children.Add(CreateActionButton(FluentIcons.SettingsRegular, "展台偏好设置", () => { CloseActivePopup(); App.CurrentApp.ShowSettingsWindow("booth"); }));
        PopupBodyHost.Children.Add(grid);
    }

    private void BuildAlbumPopup()
    {
        var topRow = new UniformGrid { Columns = 2 };
        topRow.Children.Add(CreateActionButton(FluentIcons.CameraRegular, "拍摄当前画面", () => OnCapturePhotoAction()));
        topRow.Children.Add(CreateActionButton(FluentIcons.ImageAddRegular, "导入试卷照片", () => OnImportPhotoAction()));
        PopupBodyHost.Children.Add(topRow);

        var cardsPanel = new WrapPanel { Orientation = Orientation.Horizontal };

        // Page -1：实时直播页卡片
        var liveCard = BuildAlbumCard(
            title: "实时直播页",
            subtitle: _booth.IsStreaming ? "摄像头实时投影" : "待命",
            thumbnailBytes: null,
            isSelected: _booth.CurrentVirtualPageIndex < 0,
            canDelete: false,
            onSelect: () => { _booth.SelectVirtualPage(-1); CloseActivePopup(); },
            onDelete: null);
        cardsPanel.Children.Add(liveCard);

        for (var i = 0; i < _booth.PhotoPages.Count; i++)
        {
            var idx = i;
            var page = _booth.PhotoPages[i];
            var thumbBytes = _booth.CreatePhotoThumbnailPng(idx, maxWidth: 200);
            var card = BuildAlbumCard(
                title: $"照片 {idx + 1}",
                subtitle: $"{page.CapturedAt:HH:mm:ss} · {page.InkSession.CurrentPage.Strokes.Count} 笔",
                thumbnailBytes: thumbBytes,
                isSelected: _booth.CurrentVirtualPageIndex == idx,
                canDelete: true,
                onSelect: () => { _booth.SelectVirtualPage(idx); CloseActivePopup(); },
                onDelete: () => _booth.DeletePhotoPage(idx));
            cardsPanel.Children.Add(card);
        }

        PopupBodyHost.Children.Add(new ScrollViewer
        {
            MaxHeight = 300,
            Content = cardsPanel
        });
    }

    private Border BuildAlbumCard(
        string title,
        string subtitle,
        byte[]? thumbnailBytes,
        bool isSelected,
        bool canDelete,
        Action onSelect,
        Action? onDelete)
    {
        Control previewContent;
        if (thumbnailBytes is not null)
        {
            using var ms = new MemoryStream(thumbnailBytes);
            var bmp = new Bitmap(ms);
            previewContent = new Image
            {
                Source = bmp,
                Stretch = Stretch.UniformToFill
            };
        }
        else
        {
            previewContent = new TextBlock
            {
                Text = FluentIcons.VideoRegular,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 26,
                Foreground = new SolidColorBrush(Color.Parse("#FF6B7280")),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        var previewBox = new Border
        {
            Width = 140,
            Height = 80,
            CornerRadius = new CornerRadius(6),
            ClipToBounds = true,
            Background = new SolidColorBrush(Color.Parse("#FF262A32")),
            Child = previewContent
        };

        var footerGrid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"), Margin = new Thickness(0, 6, 0, 0) };
        footerGrid.Children.Add(new StackPanel
        {
            Spacing = 1,
            Children =
            {
                new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(BarFg) },
                new TextBlock { Text = subtitle, FontSize = 10.5, Foreground = new SolidColorBrush(Color.Parse("#FF525866")) }
            }
        });

        if (canDelete && onDelete is not null)
        {
            var delBtn = new Button
            {
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = new TextBlock
                {
                    Text = FluentIcons.DeleteRegular,
                    FontFamily = SuiteUiResources.FluentIconsFontFamily,
                    FontSize = 13,
                    Foreground = new SolidColorBrush(BarRedFg),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            ToolTip.SetTip(delBtn, "删除此照片页");
            delBtn.Click += (_, e) => { e.Handled = true; onDelete(); };
            Grid.SetColumn(delBtn, 1);
            footerGrid.Children.Add(delBtn);
        }

        var card = new Border
        {
            Width = 154,
            Margin = new Thickness(4),
            Padding = new Thickness(6),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(isSelected ? Color.Parse("#202563EB") : Color.Parse("#0D000000")),
            BorderBrush = new SolidColorBrush(isSelected ? BarSelectedBg : Color.Parse("#22000000")),
            BorderThickness = new Thickness(isSelected ? 1.8 : 1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel { Children = { previewBox, footerGrid } }
        };
        card.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(card).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            onSelect();
        };
        return card;
    }

    // 四角透视矫正交互

    private void RenderPerspectiveHandles()
    {
        PerspectiveOverlayCanvas.Children.Clear();
        if (_booth.CurrentVirtualPageIndex < 0) return;

        var page = _booth.PhotoPages[_booth.CurrentVirtualPageIndex];
        var w = Math.Max(1.0, Bounds.Width);
        var h = Math.Max(1.0, Bounds.Height);

        var polygon = new Polygon
        {
            Stroke = new SolidColorBrush(Color.Parse("#FF38BDF8")),
            StrokeThickness = 2.4,
            Fill = new SolidColorBrush(Color.Parse("#2238BDF8")),
            IsHitTestVisible = false,
            Points = new Points(page.PerspectiveCorners.Select(c => new Point(c.X * w, c.Y * h)))
        };
        PerspectiveOverlayCanvas.Children.Add(polygon);

        for (var i = 0; i < 4; i++)
        {
            var idx = i;
            var c = page.PerspectiveCorners[i];
            var handle = new Ellipse
            {
                Width = 26,
                Height = 26,
                Fill = new SolidColorBrush(BarSelectedBg),
                Stroke = Brushes.White,
                StrokeThickness = 2.5,
                Cursor = new Cursor(StandardCursorType.SizeAll)
            };
            Canvas.SetLeft(handle, c.X * w - 13);
            Canvas.SetTop(handle, c.Y * h - 13);

            handle.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed) return;
                _draggingCornerIndex = idx;
                e.Pointer.Capture(handle);
                e.Handled = true;
            };
            handle.PointerMoved += (_, e) =>
            {
                if (_draggingCornerIndex != idx) return;
                var pos = e.GetPosition(PerspectiveOverlayCanvas);
                var nx = (float)Math.Clamp(pos.X / w, 0.02, 0.98);
                var ny = (float)Math.Clamp(pos.Y / h, 0.02, 0.98);
                _booth.UpdatePhotoCorner(idx, nx, ny);
                RenderPerspectiveHandles();
                e.Handled = true;
            };
            handle.PointerReleased += (_, e) =>
            {
                if (_draggingCornerIndex != idx) return;
                _draggingCornerIndex = -1;
                e.Pointer.Capture(null);
                e.Handled = true;
            };

            PerspectiveOverlayCanvas.Children.Add(handle);
        }
    }

    // 导出、快门、缩放与窗口事件

    private void ExportCompositePng()
    {
        var bytes = _booth.ExportCompositePngBytes();
        var dir = App.CurrentApp.SettingsService.Current.BoardsRootDir;
        if (string.IsNullOrWhiteSpace(dir)) dir = App.CurrentApp.Paths.DefaultBoardsDirectory;
        Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, $"Booth_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        File.WriteAllBytes(path, bytes);
        ShowToast($"已导出展台合图：{System.IO.Path.GetFileName(path)}");
    }

    private void SendCompositeToWhiteboard()
    {
        var bytes = _booth.ExportCompositePngBytes();
        SendCompositeToWhiteboardRequested?.Invoke(bytes, 1280f, 720f);
        ShowToast("已将展台合图送入自由白板");
    }

    private void TriggerShutterFlash()
    {
        _shutterAlpha = 0.65;
        ShutterFlashOverlay.Opacity = _shutterAlpha;
        ShutterFlashOverlay.IsVisible = true;
        _shutterTimer.Start();
    }

    private void OnShutterFlashTick(object? sender, EventArgs e)
    {
        _shutterAlpha -= 0.09;
        if (_shutterAlpha <= 0.02)
        {
            _shutterTimer.Stop();
            ShutterFlashOverlay.Opacity = 0;
            ShutterFlashOverlay.IsVisible = false;
            return;
        }
        ShutterFlashOverlay.Opacity = _shutterAlpha;
    }

    private void ApplyResponsiveDockScale()
    {
        var w = Bounds.Width;
        if (w <= 0) return;
        var scale = Math.Clamp((w - 24) / 1320.0, 0.72, 1.0);
        _leftScale.ScaleX = _leftScale.ScaleY = scale;
        _centerScale.ScaleX = _centerScale.ScaleY = scale;
        _rightScale.ScaleX = _rightScale.ScaleY = scale;
    }

    private void StretchToPrimaryMonitor()
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        Position = new PixelPoint(screen.Bounds.X, screen.Bounds.Y);
        Width = screen.Bounds.Width / screen.Scaling;
        Height = screen.Bounds.Height / screen.Scaling;
    }

    private void ShowToast(string text)
    {
        ToastText.Text = text;
        ToastBorder.IsVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private static TextBlock CreateSectionLabel(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        FontWeight = FontWeight.SemiBold,
        Foreground = new SolidColorBrush(Color.Parse("#FF525866"))
    };

    private static StackPanel CreateIconLabelRow(string glyph, string text) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            new TextBlock { Text = glyph, FontFamily = SuiteUiResources.FluentIconsFontFamily, FontSize = 15, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }
        }
    };

    private static Button CreateSelectableTile(bool isSelected, Control content)
    {
        var btn = new Button
        {
            Margin = new Thickness(2.5),
            Padding = new Thickness(6, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(0),
            Content = content
        };
        if (isSelected)
        {
            btn.Classes.Add("accent");
        }
        else
        {
            btn.Background = new SolidColorBrush(Color.Parse("#14000000"));
            btn.Foreground = new SolidColorBrush(BarFg);
        }
        return btn;
    }

    private static Button CreateActionButton(string glyph, string label, Action onClick)
    {
        var btn = new Button
        {
            Margin = new Thickness(2.5),
            Padding = new Thickness(10, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.Parse("#14000000")),
            Foreground = new SolidColorBrush(BarFg),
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

    private async void OnRetryCameraClick(object? sender, RoutedEventArgs e) => await StartCameraPreviewAsync();
    private void OnImportPhotoEmptyClick(object? sender, RoutedEventArgs e) => OnImportPhotoAction();
    private void OnResetPerspectiveClick(object? sender, RoutedEventArgs e)
    {
        _booth.ResetPhotoCorners();
        RenderPerspectiveHandles();
    }
    private void OnFinishPerspectiveClick(object? sender, RoutedEventArgs e) => ExitPerspectiveEditMode();
    private void OnClosePopupClick(object? sender, RoutedEventArgs e) => CloseActivePopup();

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (_activePopup != BoothPopupKind.None)
        {
            CloseActivePopup();
            e.Handled = true;
        }
        else if (_isEditingPerspective)
        {
            ExitPerspectiveEditMode();
            e.Handled = true;
        }
    }

    private async void OnExitBoothAction()
    {
        CloseActivePopup();
        ExitPerspectiveEditMode();
        await _booth.StopPreviewAsync();
        if (_registeredZeroFlash)
        {
            _registeredZeroFlash = false;
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        }

        Hide();
        _ = App.CurrentApp.FabricBus.EmitEventAsync(InkGlideCapabilitiesCatalog.EventBoothExited);
        _ = App.CurrentApp.FabricBus.ReportRuntimeStatesAsync(mode: "Mouse");
        ExitedToDesktop?.Invoke();
    }
}
