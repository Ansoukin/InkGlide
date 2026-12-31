using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using InkGlide.Booth.Session;
using InkGlide.Core.Models;
using InkGlide.Core.Suite;
using InkGlide.Desktop.Controls;
using InkGlide.Ink.Engine;
using InkGlide.Ink.Export;
using InkGlide.Ink.Models;
using InkGlide.Platforms.Windows;
using SkiaSharp;

namespace InkGlide.Desktop.Views;

public sealed partial class WhiteboardWindow : Window
{
    public const string WindowId = "inkglide.whiteboard";

    private enum BoardPopupKind
    {
        None = 0,
        Gesture,
        Background,
        Pen,
        Roaming,
        Eraser,
        Shapes,
        Tools,
        PagesLeft,
        PagesRight,
        BoothMenu,
        BoothAlbum
    }

    private enum TileSegmentPosition
    {
        Single,
        First,
        Middle,
        Last
    }

    private sealed class BoardTileHandle
    {
        public required string Key { get; init; }
        public required Border RootBorder { get; init; }
        public Viewbox? VectorIcon { get; init; }
        public TextBlock? CounterText { get; init; }
        public required TextBlock LabelText { get; init; }
        public TileSegmentPosition Segment { get; init; }
        public bool IsSelected { get; set; }
        public bool IsEnabled { get; set; } = true;
        public bool IsPointerOver { get; set; }
    }

    private static readonly string[] ClassroomQuotes =
    [
        "有志者能使石头长出青草来",
        "书山有路勤为径，学海无涯苦作舟",
        "博学之，审问之，慎思之，明辨之，笃行之",
        "不积跬步，无以至千里；不积小流，无以成江海",
        "长风破浪会有时，直挂云帆济沧海",
        "敏而好学，不耻下问",
        "知之者不如好之者，好之者不如乐之者",
        "锲而舍之，朽木不折；锲而不舍，金石可镂",
        "纸上得来终觉浅，绝知此事要躬行",
        "志当存高远，行必积微功"
    ];

    private static readonly Color BarLightBg = Color.Parse("#FFEFEFF2");
    private static readonly Color BarLightFg = Color.Parse("#FF18181B");
    private static readonly Color BarLightHover = Color.Parse("#222563EB");

    private static readonly Color BarDarkBg = Color.Parse("#FF26272B");
    private static readonly Color BarDarkFg = Color.Parse("#FFFFFFFF");
    private static readonly Color BarDarkHover = Color.Parse("#2266CCFF");

    private static readonly Color BarSelectedBg = Color.Parse("#FF2563EB");
    private static readonly Color PopupAccentBorder = Color.Parse("#FF2563EB");
    private static readonly Color PopupLightTitleFg = Color.Parse("#FF2563EB");
    private static readonly Color PopupDarkTitleFg = Color.Parse("#FF60A5FA");
    private static readonly Color PopupCloseRedFg = Color.Parse("#FFDC2626");
    private static readonly Color PopupLightBg = Color.Parse("#FFF4F4F6");
    private static readonly Color PopupLightInnerBg = Color.Parse("#FFFFFFFF");
    private static readonly Color PopupLightInnerBorder = Color.Parse("#FFE2E4E9");
    private static readonly Color PopupDarkBg = Color.Parse("#FF1E1F22");
    private static readonly Color PopupDarkInnerBg = Color.Parse("#FF2A2B30");
    private static readonly Color PopupDarkInnerBorder = Color.Parse("#FF3F4046");

    private readonly InkDocumentSession _whiteboardSession;
    private readonly BoothSessionManager _booth;
    private readonly InkCanvasSurfaceControl _surface;
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _shutterTimer = new() { Interval = TimeSpan.FromMilliseconds(22) };
    private readonly List<BoardTileHandle> _allTiles = [];
    private readonly List<Border> _groupBorders = [];
    private readonly Dictionary<string, BoardTileHandle> _tileMap = new(StringComparer.Ordinal);
    private readonly ScaleTransform _leftScale = new(1, 1);
    private readonly ScaleTransform _centerScale = new(1, 1);
    private readonly ScaleTransform _rightScale = new(1, 1);
    private readonly TranslateTransform _popupTranslate = new(0, 0);
    private readonly ScaleTransform _popupScale = new(1, 1);
    private readonly TransformGroup _popupTransform = new();
    private readonly System.Diagnostics.Stopwatch _popupClock = System.Diagnostics.Stopwatch.StartNew();
    private double _popupAnimProgress;
    private double _popupAnimLastMs;
    private bool _popupAnimClosing;
    private bool _popupAnimRunning;

    private InkDocumentSession? _wiredSession;
    private BoardPopupKind _activePopup = BoardPopupKind.None;
    private string? _toolsSubView;
    private bool _isBoothMode;
    private bool _isEditingPerspective;
    private int _draggingCornerIndex = -1;
    private double _shutterAlpha;
    private bool _registeredZeroFlash;
    private bool _useLightBarTheme = true;
    private int _visibilityGeneration;

    public InkDocumentSession Session => _whiteboardSession;
    public bool IsBoothMode => _isBoothMode;
    private InkDocumentSession ActiveSession => _isBoothMode ? _booth.ActiveInkSession : _whiteboardSession;

    public event Action? ExitedToDesktop;

    public WhiteboardWindow()
    {
        InitializeComponent();

        var settings = App.CurrentApp.SettingsService.Current;
        var initialBg = settings.WhiteboardDefaultBg;
        var initialInkColor = IsDarkBackground(initialBg) ? 0xFFFFFFFFu : 0xFF1E1E1Eu;

        _whiteboardSession = new InkDocumentSession(settings)
        {
            ActiveTool = CanvasWorkTool.Pen,
            ActivePenType = settings.DefaultPenType,
            ActiveColorArgb = initialInkColor
        };
        _whiteboardSession.CurrentPage.Background = initialBg;
        _whiteboardSession.CurrentPage.Grid = settings.WhiteboardDefaultGrid;

        var metrics = DisplayPhysicalMetrics.QueryMetrics(settings.OverrideDiagonalInches);
        var recovery = System.IO.Path.Combine(App.CurrentApp.Paths.RecoveryDirectory, "whiteboard-recovery.uink");
        _whiteboardSession.ConfigureEnvironment(
            (float)((metrics.PixelsPerMmX + metrics.PixelsPerMmY) * 0.5),
            settings.CrashRecoveryEnabled ? recovery : null,
            App.CurrentApp.FabricBus.LatestLessons?.CurrentSubjectName);

        _booth = new BoothSessionManager(settings);
        BoardTimerHost.PopOutMainRequested += () =>
        {
            BoardTimerHost.CloseInBoard();
            App.CurrentApp.ShowTimerMainWindow(startFullScreen: false);
        };
        // 展台批注默认启用高对比朱红笔，便于在黑灰底与白底试卷上醒目标记
        _booth.LiveInkSession.ActiveTool = CanvasWorkTool.Pen;
        _booth.LiveInkSession.ActiveColorArgb = 0xFFE53935;

        _surface = new InkCanvasSurfaceControl(
            _whiteboardSession,
            () => App.CurrentApp.SettingsService.Current,
            App.CurrentApp.PerformanceTelemetry)
        {
            DrawOpaqueBackground = true,
            AllowViewportPanZoom = true
        };
        _surface.CanvasPointerPressed += () =>
        {
            if (_activePopup != BoardPopupKind.None)
            {
                CloseActivePopup();
            }
            if (SelectionMoreCard.IsVisible)
            {
                SelectionMoreCard.IsVisible = false;
            }
        };
        SurfaceHost.Content = _surface;

        WireActiveSession(_whiteboardSession);

        _booth.FrameUpdated += () => Dispatcher.UIThread.Post(() =>
        {
            if (!_isBoothMode) return;
            UpdateBoothNoCameraHint();
            _surface.RequestImmediateRepaint();
        });
        _booth.PagesChanged += () => Dispatcher.UIThread.Post(OnBoothPagesChanged);

        LeftZoneHost.RenderTransform = _leftScale;
        CenterZoneHost.RenderTransform = _centerScale;
        RightZoneHost.RenderTransform = _rightScale;
        _popupTransform.Children.Add(_popupScale);
        _popupTransform.Children.Add(_popupTranslate);
        ActivePopupCard.RenderTransformOrigin = new RelativePoint(0.5, 1.0, RelativeUnit.Relative);
        ActivePopupCard.RenderTransform = _popupTransform;

        PopupCloseBtn.Content = BoardVectorIcons.CreateIcon(BoardVectorIcons.CloseCrossBold, 14, new SolidColorBrush(PopupCloseRedFg));

        // 弹窗与选区操作条严格阻断指针穿透，防止点击按钮时在画布底层误画笔迹
        ActivePopupCard.PointerPressed += (_, e) => e.Handled = true;
        ActivePopupCard.PointerMoved += (_, e) => e.Handled = true;
        ActivePopupCard.PointerReleased += (_, e) => e.Handled = true;
        ActivePopupCard.SizeChanged += (_, _) =>
        {
            if (_activePopup != BoardPopupKind.None)
            {
                PositionPopupOverAnchor(_activePopup);
            }
        };

        SelectionActionBar.PointerPressed += (_, e) => e.Handled = true;
        SelectionActionBar.PointerMoved += (_, e) => e.Handled = true;
        SelectionActionBar.PointerReleased += (_, e) => e.Handled = true;
        SelectionMoreCard.PointerPressed += (_, e) => e.Handled = true;
        SelectionMoreCard.PointerMoved += (_, e) => e.Handled = true;
        SelectionMoreCard.PointerReleased += (_, e) => e.Handled = true;

        QuoteText.Text = ClassroomQuotes[Random.Shared.Next(ClassroomQuotes.Length)];

        RebuildSelectionActionBar();
        RebuildBottomDock(settings);
        ApplySettings(settings);
        SyncBarThemeWithBackground();
        RefreshAllIndicators();

        _clockTimer.Tick += (_, _) => UpdateClockWatermark();
        _shutterTimer.Tick += OnShutterFlashTick;

        SizeChanged += (_, _) =>
        {
            ApplyResponsiveDockScale();
            UpdateSelectionActionBarLayout();
            if (_isEditingPerspective) RenderPerspectiveHandles();
        };
        KeyDown += OnWindowKeyDown;

        Closed += async (_, _) =>
        {
            _clockTimer.Stop();
            _shutterTimer.Stop();
            _surface.Dispose();
            await _booth.DisposeAsync();
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        StretchToPrimaryMonitor();
    }

    private void WireActiveSession(InkDocumentSession session)
    {
        if (ReferenceEquals(_wiredSession, session)) return;
        if (_wiredSession is not null)
        {
            _wiredSession.ContentMutated -= OnActiveSessionMutated;
            _wiredSession.StatusHintRequested -= OnActiveSessionStatusHint;
        }

        _wiredSession = session;
        _wiredSession.ContentMutated += OnActiveSessionMutated;
        _wiredSession.StatusHintRequested += OnActiveSessionStatusHint;
        _surface.Session = session;
    }

    private void OnActiveSessionMutated() => Dispatcher.UIThread.Post(() =>
    {
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
        _surface.RequestImmediateRepaint();
    });

    private void OnActiveSessionStatusHint(string msg) => Dispatcher.UIThread.Post(() => ShowToast(msg));

    public void ShowZeroFlash(bool startInBoothMode = false)
    {
        StretchToPrimaryMonitor();
        var settings = App.CurrentApp.SettingsService.Current;
        _booth.UpdateSettings(settings);

        if (startInBoothMode)
        {
            SwitchWorkMode(enterBooth: true, restartCameraIfNeeded: true);
        }
        else if (_isBoothMode)
        {
            SwitchWorkMode(enterBooth: false, restartCameraIfNeeded: false);
        }

        ApplySettings(settings);
        SyncBarThemeWithBackground();
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();

        var showGen = ++_visibilityGeneration;
        ShowInTaskbar = false;
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        Dispatcher.UIThread.Post(async () =>
        {
            if (showGen != _visibilityGeneration || !IsVisible) return;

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

            if (showGen != _visibilityGeneration || !IsVisible) return;

            Opacity = 1;
            App.CurrentApp.WindowCoordinator.RestackAll();
            ApplyResponsiveDockScale();
            UpdateSelectionActionBarLayout();
            var modeTag = _isBoothMode ? "Booth" : "Whiteboard";
            var evt = _isBoothMode ? InkGlideCapabilitiesCatalog.EventBoothEntered : InkGlideCapabilitiesCatalog.EventWhiteboardEntered;
            _ = App.CurrentApp.FabricBus.EmitEventAsync(evt);
            _ = App.CurrentApp.FabricBus.ReportRuntimeStatesAsync(mode: modeTag);
        }, DispatcherPriority.Loaded);
    }

    private void SwitchWorkMode(bool enterBooth, bool restartCameraIfNeeded)
    {
        var changed = _isBoothMode != enterBooth;
        CloseActivePopup();
        ExitPerspectiveEditMode();
        _surface.IsRoamingMode = false;
        _isBoothMode = enterBooth;

        var settings = App.CurrentApp.SettingsService.Current;
        if (_isBoothMode)
        {
            Title = "InkGlide 视频展台";
            _surface.DrawOpaqueBackground = false;
            _surface.CustomBackdropColor = new SKColor(0x36, 0x36, 0x36);
            _surface.CustomBackgroundProvider = () => _booth.AcquireCurrentDisplayBitmap();
            if (!settings.BoothRememberLastPage && changed)
            {
                _booth.SelectVirtualPage(-1);
            }

            var boothSession = _booth.ActiveInkSession;
            if (boothSession.ActiveTool == CanvasWorkTool.Select)
            {
                boothSession.ActiveTool = CanvasWorkTool.Pen;
            }
            if (boothSession.ActiveColorArgb == 0xFF1E1E1E && boothSession.CurrentPage.Strokes.Count == 0)
            {
                boothSession.ActiveColorArgb = 0xFFE53935;
            }
            WireActiveSession(boothSession);
            UpdateBoothNoCameraHint();

            if (restartCameraIfNeeded && !_booth.IsStreaming)
            {
                _ = StartCameraPreviewAsync();
            }
        }
        else
        {
            Title = "InkGlide 自由白板";
            BoothNoCameraHint.IsVisible = false;
            _surface.CustomBackgroundProvider = null;
            _surface.CustomBackdropColor = null;
            _surface.DrawOpaqueBackground = true;
            WireActiveSession(_whiteboardSession);
        }

        RebuildBottomDock(settings);
        SyncBarThemeWithBackground();
        RefreshAllIndicators();
        ApplyResponsiveDockScale();
        UpdateSelectionActionBarLayout();
        _surface.RequestImmediateRepaint();

        if (changed && IsVisible)
        {
            var modeTag = _isBoothMode ? "Booth" : "Whiteboard";
            var evt = _isBoothMode ? InkGlideCapabilitiesCatalog.EventBoothEntered : InkGlideCapabilitiesCatalog.EventWhiteboardEntered;
            _ = App.CurrentApp.FabricBus.EmitEventAsync(evt);
            _ = App.CurrentApp.FabricBus.ReportRuntimeStatesAsync(mode: modeTag);
        }
    }

    private async Task StartCameraPreviewAsync(string? specificDeviceId = null)
    {
        var ok = await _booth.StartPreviewAsync(specificDeviceId);
        Dispatcher.UIThread.Post(() =>
        {
            UpdateBoothNoCameraHint();
            if (_activePopup == BoardPopupKind.BoothMenu)
            {
                BuildPopupContent(BoardPopupKind.BoothMenu);
            }
            if (!ok && _isBoothMode && _booth.CurrentVirtualPageIndex < 0)
            {
                BoothNoCameraHint.Text = "未检测到摄像头设备";
            }
        });
    }

    private void UpdateBoothNoCameraHint()
    {
        if (!_isBoothMode)
        {
            BoothNoCameraHint.IsVisible = false;
            return;
        }

        var hasVisual = _booth.CurrentVirtualPageIndex >= 0 || _booth.IsStreaming;
        BoothNoCameraHint.IsVisible = !hasVisual;
    }

    private void OnBoothPagesChanged()
    {
        if (_isBoothMode)
        {
            var session = _booth.ActiveInkSession;
            if (session.ActiveColorArgb == 0xFF1E1E1E && session.CurrentPage.Strokes.Count == 0)
            {
                session.ActiveColorArgb = 0xFFE53935;
            }
            if (session.ActiveTool == CanvasWorkTool.Select)
            {
                session.ActiveTool = CanvasWorkTool.Pen;
            }
            WireActiveSession(session);
            UpdateBoothNoCameraHint();
            RefreshAllIndicators();
            UpdateSelectionActionBarLayout();
            _surface.RequestImmediateRepaint();
            if (_activePopup == BoardPopupKind.BoothAlbum)
            {
                BuildPopupContent(BoardPopupKind.BoothAlbum);
            }
        }
    }

    public void OpenUInkFile(string filePath)
    {
        try
        {
            SwitchWorkMode(enterBooth: false, restartCameraIfNeeded: false);
            _whiteboardSession.LoadFromUInk(filePath);
            SyncBarThemeWithBackground();
            RefreshAllIndicators();
            _surface.RequestImmediateRepaint();
            ShowToast($"已打开板书：{System.IO.Path.GetFileName(filePath)}");
        }
        catch (Exception ex)
        {
            ShowToast($"打开板书失败：{ex.Message}");
        }
    }

    public void InsertCapturedImage(byte[] pngBytes, float width, float height)
    {
        ActiveSession.InsertImage(pngBytes, width, height, $"capture_{DateTime.Now:HHmmss}.png");
        _surface.RequestImmediateRepaint();
        ShowToast("已将图像插入当前页面");
    }

    public void ImportElementsToNewPage(
        IReadOnlyList<InkStroke> strokes,
        IReadOnlyList<InkShapeElement> shapes,
        IReadOnlyList<InkImageElement> images)
    {
        if (strokes.Count == 0 && shapes.Count == 0 && images.Count == 0) return;

        SwitchWorkMode(enterBooth: false, restartCameraIfNeeded: false);
        AddNewWhiteboardPageWithCurrentDefaults();
        var page = _whiteboardSession.CurrentPage;
        foreach (var s in strokes)
        {
            var copy = s.Clone();
            copy.IsSelected = true;
            page.Strokes.Add(copy);
        }
        foreach (var sh in shapes)
        {
            var copy = sh.Clone();
            copy.IsSelected = true;
            page.Shapes.Add(copy);
        }
        foreach (var im in images)
        {
            var copy = im.Clone();
            copy.IsSelected = true;
            page.Images.Add(copy);
        }
        _whiteboardSession.ActiveTool = CanvasWorkTool.Lasso;
        SyncBarThemeWithBackground();
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
        _surface.RequestImmediateRepaint();
        ShowToast($"已将桌面选中批注发送到自由白板第 {_whiteboardSession.CurrentPageIndex + 1} 页");
    }

    public void ApplySettings(InkGlideSettings settings)
    {
        _booth.UpdateSettings(settings);
        RebuildBottomDock(settings);
        SyncBarThemeWithBackground();

        ClockPanel.IsVisible = settings.WhiteboardShowClock;
        QuoteText.IsVisible = settings.WhiteboardShowQuote;
        if (settings.WhiteboardShowClock)
        {
            UpdateClockWatermark();
            if (!_clockTimer.IsEnabled) _clockTimer.Start();
        }
        else
        {
            _clockTimer.Stop();
        }

        _surface.ReconfigureTargetFps(settings.PerformanceCanvasFps);
        RefreshAllIndicators();
        ApplyResponsiveDockScale();
        UpdateSelectionActionBarLayout();
        _surface.RequestImmediateRepaint();
    }

    private void RebuildBottomDock(InkGlideSettings settings)
    {
        LeftZoneHost.Children.Clear();
        CenterZoneHost.Children.Clear();
        RightZoneHost.Children.Clear();
        _allTiles.Clear();
        _groupBorders.Clear();
        _tileMap.Clear();

        var showBottomLeftExit = settings.ExitButtonLayout is ExitButtonLayout.BothBottomLeftAndCenter or ExitButtonLayout.BottomLeftOnly;
        var showCenterExit = settings.ExitButtonLayout is ExitButtonLayout.BothBottomLeftAndCenter or ExitButtonLayout.CenterOnly;

        if (showBottomLeftExit)
        {
            LeftZoneHost.Children.Add(BuildGroupCapsule(
            [
                ("exit.left", BoardVectorIcons.ExitDoor, null, "退出", OnExitWhiteboardClick)
            ]));
        }

        LeftZoneHost.Children.Add(BuildGroupCapsule(
        [
            ("prev.left", BoardVectorIcons.PrevPage, null, "上一页", OnPrevPageAction),
            ("pageInfo.left", null, "1/1", "页面", OnLeftPageInfoClick),
            ("next.left", BoardVectorIcons.NextPage, null, _isBoothMode ? "下一页" : "新页面", OnNextOrAddPageAction)
        ]));

        LeftZoneHost.Children.Add(BuildGroupCapsule(
        [
            ("booth", _isBoothMode ? BoardVectorIcons.ClassicWhiteboard : BoardVectorIcons.VideoBooth, null, _isBoothMode ? "白板" : "视频展台", OnToggleBoothModeAction)
        ]));

        CenterZoneHost.Children.Add(BuildGroupCapsule(
        [
            ("gesture", BoardVectorIcons.Gesture, null, "手势", () => TogglePopup(BoardPopupKind.Gesture)),
            ("background", BoardVectorIcons.Background, null, "背景", () => TogglePopup(BoardPopupKind.Background))
        ]));

        CenterZoneHost.Children.Add(BuildGroupCapsule(
        [
            ("select", BoardVectorIcons.Select, null, "选择", OnSelectToolAction),
            ("pen", BoardVectorIcons.Pen, null, "笔", OnPenToolAction),
            ("freeze", BoardVectorIcons.Freeze, null, "冻结", OnToggleFreezeAction),
            ("roaming", BoardVectorIcons.Roaming, null, "漫游", OnRoamingToolAction),
            ("eraser", BoardVectorIcons.Eraser, null, "橡皮", OnAreaEraserToolAction),
            ("strokeEraser", BoardVectorIcons.StrokeEraser, null, "线擦", OnStrokeEraserToolAction),
            ("shapes", BoardVectorIcons.Shapes, null, "几何", () => TogglePopup(BoardPopupKind.Shapes)),
            ("insertImage", BoardVectorIcons.InsertFile, null, "插入文件", OnInsertImageAction),
            ("undo", BoardVectorIcons.Undo, null, "撤销", OnUndoAction),
            ("redo", BoardVectorIcons.Redo, null, "重做", OnRedoAction)
        ]));

        var systemItems = new List<(string Key, string? IconPath, string? Counter, string Label, Action Click)>
        {
            ("tools", BoardVectorIcons.Tools, null, "工具", () => TogglePopup(BoardPopupKind.Tools))
        };
        if (showCenterExit)
        {
            systemItems.Add(("exit.center", BoardVectorIcons.ExitCircle, null, "退出", OnExitWhiteboardClick));
        }
        CenterZoneHost.Children.Add(BuildGroupCapsule(systemItems));

        if (_isBoothMode)
        {
            var boothGroup = new List<(string Key, string? IconPath, string? Counter, string Label, Action Click)>
            {
                ("booth.capture", BoardVectorIcons.BoothCapture, null, "拍照", OnBoothCapturePhotoAction),
                ("booth.rotate", BoardVectorIcons.BoothRotate, null, "旋转", OnBoothRotateAction)
            };
            if (settings.BoothEnablePerspectiveCrop)
            {
                boothGroup.Add(("booth.correction", BoardVectorIcons.BoothCorrection, null, "矫正", OnBoothTogglePerspectiveAction));
            }
            boothGroup.Add(("booth.import", BoardVectorIcons.BoothImport, null, "导入", OnBoothImportPhotoAction));
            boothGroup.Add(("booth.scan", BoardVectorIcons.BoothScan, null, "扫描", OnBoothCycleScanFilterAction));
            boothGroup.Add(("booth.menu", BoardVectorIcons.BoothMenu, null, "展台菜单", () => TogglePopup(BoardPopupKind.BoothMenu)));
            CenterZoneHost.Children.Add(BuildGroupCapsule(boothGroup));
        }

        if (_isBoothMode)
        {
            RightZoneHost.Children.Add(BuildGroupCapsule(
            [
                ("album.right", BoardVectorIcons.BoothAlbumExpand, null, "展开相册", () => TogglePopup(BoardPopupKind.BoothAlbum))
            ]));
        }
        else
        {
            RightZoneHost.Children.Add(BuildGroupCapsule(
            [
                ("addPage.right", BoardVectorIcons.NewPage, null, "新页面", OnAddPageAction)
            ]));
        }

        RightZoneHost.Children.Add(BuildGroupCapsule(
        [
            ("prev.right", BoardVectorIcons.PrevPage, null, "上一页", OnPrevPageAction),
            ("pageInfo.right", null, "1/1", "页面", OnRightPageInfoClick),
            ("next.right", BoardVectorIcons.NextPage, null, _isBoothMode ? "下一页" : "新页面", OnNextOrAddPageAction)
        ]));
    }

    private Border BuildGroupCapsule(
        IReadOnlyList<(string Key, string? IconPath, string? Counter, string Label, Action Click)> items)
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

            var tile = CreateBoardTile(items[i].Key, items[i].IconPath, items[i].Counter, items[i].Label, seg, items[i].Click);
            stack.Children.Add(tile.RootBorder);
            _allTiles.Add(tile);
            _tileMap[tile.Key] = tile;
        }

        // 零外框线 + 圆角裁切，杜绝选中态与边框抗锯齿叠加渗出彩色细线
        var groupBorder = new Border
        {
            CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(0),
            ClipToBounds = true,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetX = 0, OffsetY = 2, Blur = 6, Color = Color.Parse("#30000000") }),
            Child = stack
        };
        groupBorder.PointerPressed += (_, e) => e.Handled = true;
        groupBorder.PointerMoved += (_, e) => e.Handled = true;
        groupBorder.PointerReleased += (_, e) => e.Handled = true;

        _groupBorders.Add(groupBorder);
        return groupBorder;
    }

    private BoardTileHandle CreateBoardTile(
        string key,
        string? iconPath,
        string? counterText,
        string label,
        TileSegmentPosition segment,
        Action onClick)
    {
        var contentGrid = new Grid { Margin = new Thickness(0, 6, 0, 4) };
        Viewbox? vectorIcon = null;
        TextBlock? counterBlock = null;

        if (iconPath is not null)
        {
            vectorIcon = BoardVectorIcons.CreateIcon(iconPath, 20, Brushes.Black);
            vectorIcon.VerticalAlignment = VerticalAlignment.Top;
            vectorIcon.Margin = new Thickness(0, 1, 0, 0);
            contentGrid.Children.Add(vectorIcon);
        }
        else
        {
            counterBlock = new TextBlock
            {
                Text = counterText ?? "1/1",
                FontSize = 15,
                FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 0, 0)
            };
            contentGrid.Children.Add(counterBlock);
        }

        var labelText = new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        contentGrid.Children.Add(labelText);

        var corner = segment switch
        {
            TileSegmentPosition.Single => new CornerRadius(5),
            TileSegmentPosition.First => new CornerRadius(5, 0, 0, 5),
            TileSegmentPosition.Last => new CornerRadius(0, 5, 5, 0),
            _ => new CornerRadius(0)
        };

        var tileWidth = label.Length >= 4 ? 56 : 50;
        var border = new Border
        {
            Width = tileWidth,
            Height = 50,
            CornerRadius = corner,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = contentGrid
        };

        var handle = new BoardTileHandle
        {
            Key = key,
            RootBorder = border,
            VectorIcon = vectorIcon,
            CounterText = counterBlock,
            LabelText = labelText,
            Segment = segment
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

    private void SyncBarThemeWithBackground()
    {
        var isDarkBg = _isBoothMode || IsDarkBackground(_whiteboardSession.CurrentPage.Background);
        _useLightBarTheme = isDarkBg;

        Background = new SolidColorBrush(_isBoothMode
            ? Color.Parse("#FF333333")
            : _whiteboardSession.CurrentPage.Background switch
            {
                WhiteboardBackgroundPreset.PureWhite => Color.Parse("#FFFFFFFF"),
                WhiteboardBackgroundPreset.WarmEyeCare => Color.Parse("#FFF6F1E2"),
                WhiteboardBackgroundPreset.DeepDark => Color.Parse("#FF16191F"),
                _ => Color.Parse("#FF162924")
            });

        var groupBg = new SolidColorBrush(_useLightBarTheme ? BarLightBg : BarDarkBg);
        foreach (var group in _groupBorders)
        {
            group.Background = groupBg;
        }

        var watermarkBrush = new SolidColorBrush(isDarkBg ? Colors.White : Color.Parse("#FF1F2937"));
        ClockTimeText.Foreground = watermarkBrush;
        ClockDateText.Foreground = watermarkBrush;
        QuoteText.Foreground = watermarkBrush;

        PopupThemeScope.RequestedThemeVariant = _useLightBarTheme ? ThemeVariant.Light : ThemeVariant.Dark;
        ActivePopupCard.Background = new SolidColorBrush(_useLightBarTheme ? PopupLightBg : PopupDarkBg);
        ActivePopupCard.BorderBrush = new SolidColorBrush(PopupAccentBorder);
        PopupInnerFrame.Background = new SolidColorBrush(_useLightBarTheme ? PopupLightInnerBg : PopupDarkInnerBg);
        PopupInnerFrame.BorderBrush = new SolidColorBrush(_useLightBarTheme ? PopupLightInnerBorder : PopupDarkInnerBorder);
        PopupHeaderTitle.Foreground = new SolidColorBrush(_useLightBarTheme ? PopupLightTitleFg : PopupDarkTitleFg);

        SelectionActionBar.Background = new SolidColorBrush(_useLightBarTheme ? Color.Parse("#FFF9FAFB") : Color.Parse("#FF26272B"));
        SelectionMoreCard.Background = new SolidColorBrush(_useLightBarTheme ? Color.Parse("#FFFFFFFF") : Color.Parse("#FF232428"));
        SelectionMoreCard.BorderBrush = new SolidColorBrush(PopupAccentBorder);
        PerspectiveActionBar.Background = new SolidColorBrush(_useLightBarTheme ? Color.Parse("#F5F8FAFC") : Color.Parse("#F0202227"));
        PerspectiveActionBar.BorderBrush = new SolidColorBrush(Color.FromArgb(128, PopupAccentBorder.R, PopupAccentBorder.G, PopupAccentBorder.B));
        PerspectiveHintText.Foreground = new SolidColorBrush(_useLightBarTheme ? BarLightFg : BarDarkFg);
        BoardTimerHost.ApplyBoardTheme(_useLightBarTheme);
        RebuildSelectionActionBar();

        foreach (var tile in _allTiles)
        {
            ApplyTileVisual(tile);
        }
    }

    private void ApplyTileVisual(BoardTileHandle tile)
    {
        tile.RootBorder.Opacity = tile.IsEnabled ? 1.0 : 0.40;
        if (tile.IsSelected)
        {
            tile.RootBorder.Background = new SolidColorBrush(BarSelectedBg);
            if (tile.VectorIcon is not null) BoardVectorIcons.SetIconFill(tile.VectorIcon, Brushes.White);
            if (tile.CounterText is not null) tile.CounterText.Foreground = Brushes.White;
            tile.LabelText.Foreground = Brushes.White;
            return;
        }

        tile.RootBorder.Background = tile.IsPointerOver && tile.IsEnabled
            ? new SolidColorBrush(_useLightBarTheme ? BarLightHover : BarDarkHover)
            : Brushes.Transparent;

        var normalFg = new SolidColorBrush(_useLightBarTheme ? BarLightFg : BarDarkFg);
        if (tile.VectorIcon is not null) BoardVectorIcons.SetIconFill(tile.VectorIcon, normalFg);
        if (tile.CounterText is not null) tile.CounterText.Foreground = normalFg;
        tile.LabelText.Foreground = normalFg;
    }

    private void RefreshAllIndicators()
    {
        var session = ActiveSession;
        if (_isBoothMode)
        {
            var photoCount = _booth.PhotoPages.Count;
            var idx = _booth.CurrentVirtualPageIndex;
            var counterText = photoCount == 0
                ? "0/0"
                : idx < 0
                    ? $"直播"
                    : $"{idx + 1}/{photoCount}";
            var hasPrev = idx >= 0;
            var hasNext = photoCount > 0 && idx < photoCount - 1;
            UpdatePageSide("left", counterText, hasPrev, hasNext, nextLabel: "下一页");
            UpdatePageSide("right", counterText, hasPrev, hasNext, nextLabel: "下一页");
        }
        else
        {
            var cur = _whiteboardSession.CurrentPageIndex + 1;
            var total = _whiteboardSession.Pages.Count;
            var hasPrev = _whiteboardSession.CurrentPageIndex > 0;
            var isLastPage = cur >= total;
            UpdatePageSide("left", $"{cur}/{total}", hasPrev, true, nextLabel: isLastPage ? "新页面" : "下一页");
            UpdatePageSide("right", $"{cur}/{total}", hasPrev, true, nextLabel: isLastPage ? "新页面" : "下一页");
        }

        var liveSettings = App.CurrentApp.SettingsService.Current;
        var anyGestureActive = liveSettings.MultiTouchWriteEnabled ||
                               liveSettings.TwoFingerTranslateEnabled ||
                               liveSettings.TwoFingerZoomEnabled ||
                               liveSettings.TwoFingerRotateEnabled;

        SetTileState("booth", false, true);
        SetTileState("gesture", anyGestureActive || _activePopup == BoardPopupKind.Gesture, true);
        if (_tileMap.TryGetValue("gesture", out var gestureTile) && gestureTile.VectorIcon is not null)
        {
            IBrush gestureFg = gestureTile.IsSelected
                ? Brushes.White
                : new SolidColorBrush(_useLightBarTheme ? BarLightFg : BarDarkFg);
            BoardVectorIcons.SetGestureIconState(gestureTile.VectorIcon, anyGestureActive, gestureFg);
        }
        SetTileState("background", _activePopup == BoardPopupKind.Background, !_isBoothMode);
        SetTileState("select", !_surface.IsRoamingMode && session.ActiveTool is CanvasWorkTool.Select or CanvasWorkTool.Lasso, true);
        SetTileState("pen", !_surface.IsRoamingMode && session.ActiveTool == CanvasWorkTool.Pen, true);
        SetTileState("freeze", _isBoothMode ? _booth.IsLiveFrozen : _surface.IsCanvasFrozen, true);
        SetTileState("roaming", _surface.IsRoamingMode, true);
        SetTileState("eraser", !_surface.IsRoamingMode && session.ActiveTool == CanvasWorkTool.Eraser && session.ActiveEraserMode != EraserToolMode.StrokeErase, true);
        SetTileState("strokeEraser", !_surface.IsRoamingMode && session.ActiveTool == CanvasWorkTool.Eraser && session.ActiveEraserMode == EraserToolMode.StrokeErase, true);
        SetTileState("shapes", !_surface.IsRoamingMode && (session.ActiveTool == CanvasWorkTool.Shape || _activePopup == BoardPopupKind.Shapes), true);
        SetTileState("undo", false, session.CanUndo);
        SetTileState("redo", false, session.CanRedo);
        SetTileState("tools", _activePopup == BoardPopupKind.Tools, true);

        if (_isBoothMode)
        {
            var curFilter = _booth.CurrentVirtualPageIndex >= 0
                ? _booth.PhotoPages[_booth.CurrentVirtualPageIndex].Filter
                : _booth.LiveFilter;
            SetTileState("booth.correction", _isEditingPerspective, _booth.CurrentVirtualPageIndex >= 0);
            SetTileState("booth.scan", curFilter != BoothScanFilter.Original, true);
            SetTileState("booth.menu", _activePopup == BoardPopupKind.BoothMenu, true);
            SetTileState("album.right", _activePopup == BoardPopupKind.BoothAlbum, true);
        }
    }

    private void UpdatePageSide(string side, string counterText, bool hasPrev, bool hasNext, string nextLabel)
    {
        if (_tileMap.TryGetValue($"prev.{side}", out var prev))
        {
            prev.IsEnabled = hasPrev;
            ApplyTileVisual(prev);
        }

        if (_tileMap.TryGetValue($"pageInfo.{side}", out var info))
        {
            if (info.CounterText is not null) info.CounterText.Text = counterText;
            info.IsSelected = _isBoothMode
                ? _activePopup == BoardPopupKind.BoothAlbum
                : (side == "left" && _activePopup == BoardPopupKind.PagesLeft) ||
                  (side == "right" && _activePopup == BoardPopupKind.PagesRight);
            ApplyTileVisual(info);
        }

        if (_tileMap.TryGetValue($"next.{side}", out var next))
        {
            next.LabelText.Text = nextLabel;
            next.IsEnabled = hasNext;
            ApplyTileVisual(next);
        }
    }

    private void SetTileState(string key, bool selected, bool enabled)
    {
        if (!_tileMap.TryGetValue(key, out var tile)) return;
        tile.IsSelected = selected;
        tile.IsEnabled = enabled;
        ApplyTileVisual(tile);
    }

    private void OnToggleBoothModeAction() => SwitchWorkMode(enterBooth: !_isBoothMode, restartCameraIfNeeded: true);

    private void OnLeftPageInfoClick() => TogglePopup(_isBoothMode ? BoardPopupKind.BoothAlbum : BoardPopupKind.PagesLeft);

    private void OnRightPageInfoClick() => TogglePopup(_isBoothMode ? BoardPopupKind.BoothAlbum : BoardPopupKind.PagesRight);

    private void OnSelectToolAction()
    {
        CloseActivePopup();
        _surface.IsRoamingMode = false;
        _surface.IsCanvasFrozen = false;
        ActiveSession.ActiveTool = CanvasWorkTool.Lasso;
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
    }

    private void OnPenToolAction()
    {
        var session = ActiveSession;
        var alreadyPen = !_surface.IsRoamingMode && session.ActiveTool == CanvasWorkTool.Pen;
        _surface.IsRoamingMode = false;
        _surface.IsCanvasFrozen = false;
        session.ClearSelection();
        session.ActiveTool = CanvasWorkTool.Pen;
        if (alreadyPen)
        {
            TogglePopup(BoardPopupKind.Pen);
        }
        else
        {
            CloseActivePopup();
        }
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
    }

    private void OnToggleFreezeAction()
    {
        CloseActivePopup();
        if (_isBoothMode)
        {
            if (_booth.CurrentVirtualPageIndex >= 0)
            {
                ShowToast("当前已在静态拍照页，可直接书写批注");
                return;
            }
            _booth.ToggleFreezeLive();
            ShowToast(_booth.IsLiveFrozen ? "已冻结实时展台画面" : "已恢复实时画面");
        }
        else
        {
            _surface.IsCanvasFrozen = !_surface.IsCanvasFrozen;
            ShowToast(_surface.IsCanvasFrozen ? "已冻结画布写入（防误触）" : "已解除画布冻结");
        }
        RefreshAllIndicators();
    }

    private void OnRoamingToolAction()
    {
        if (_surface.IsRoamingMode)
        {
            TogglePopup(BoardPopupKind.Roaming);
        }
        else
        {
            CloseActivePopup();
            ActiveSession.ClearSelection();
            _surface.IsRoamingMode = true;
            ShowToast("已进入漫游模式：单指或左键拖动画布，滚轮缩放");
        }
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
    }

    private void OnAreaEraserToolAction()
    {
        var session = ActiveSession;
        var alreadyAreaEraser = !_surface.IsRoamingMode &&
                                session.ActiveTool == CanvasWorkTool.Eraser &&
                                session.ActiveEraserMode != EraserToolMode.StrokeErase;
        _surface.IsRoamingMode = false;
        _surface.IsCanvasFrozen = false;
        session.ClearSelection();
        if (session.ActiveEraserMode == EraserToolMode.StrokeErase)
        {
            session.ActiveEraserMode = EraserToolMode.AreaBlock;
        }
        session.ActiveTool = CanvasWorkTool.Eraser;

        if (alreadyAreaEraser)
        {
            TogglePopup(BoardPopupKind.Eraser);
        }
        else
        {
            CloseActivePopup();
        }
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
    }

    private void OnStrokeEraserToolAction()
    {
        CloseActivePopup();
        _surface.IsRoamingMode = false;
        _surface.IsCanvasFrozen = false;
        ActiveSession.ClearSelection();
        ActiveSession.ActiveEraserMode = EraserToolMode.StrokeErase;
        ActiveSession.ActiveTool = CanvasWorkTool.Eraser;
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
    }

    private void OnUndoAction()
    {
        CloseActivePopup();
        ActiveSession.Undo(App.CurrentApp.SettingsService.Current.TwoStageUndoForSnapped);
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
        _surface.RequestImmediateRepaint();
    }

    private void OnRedoAction()
    {
        CloseActivePopup();
        ActiveSession.Redo();
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
        _surface.RequestImmediateRepaint();
    }

    private void OnPrevPageAction()
    {
        if (_isBoothMode)
        {
            ExitPerspectiveEditMode();
            if (_booth.CurrentVirtualPageIndex > 0) _booth.SelectVirtualPage(_booth.CurrentVirtualPageIndex - 1);
            else if (_booth.CurrentVirtualPageIndex == 0) _booth.SelectVirtualPage(-1);
            return;
        }

        if (_whiteboardSession.CurrentPageIndex <= 0) return;
        _whiteboardSession.SelectPage(_whiteboardSession.CurrentPageIndex - 1);
        SyncBarThemeWithBackground();
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
        _surface.RequestImmediateRepaint();
    }

    private void OnNextOrAddPageAction()
    {
        if (_isBoothMode)
        {
            ExitPerspectiveEditMode();
            if (_booth.CurrentVirtualPageIndex < _booth.PhotoPages.Count - 1)
            {
                _booth.SelectVirtualPage(_booth.CurrentVirtualPageIndex + 1);
            }
            return;
        }

        if (_whiteboardSession.CurrentPageIndex + 1 < _whiteboardSession.Pages.Count)
        {
            _whiteboardSession.SelectPage(_whiteboardSession.CurrentPageIndex + 1);
        }
        else
        {
            AddNewWhiteboardPageWithCurrentDefaults();
        }
        SyncBarThemeWithBackground();
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
        _surface.RequestImmediateRepaint();
    }

    private void OnAddPageAction()
    {
        AddNewWhiteboardPageWithCurrentDefaults();
        SyncBarThemeWithBackground();
        RefreshAllIndicators();
        UpdateSelectionActionBarLayout();
        _surface.RequestImmediateRepaint();
    }

    private void AddNewWhiteboardPageWithCurrentDefaults()
    {
        var curBg = _whiteboardSession.CurrentPage.Background;
        var curGrid = _whiteboardSession.CurrentPage.Grid;
        _whiteboardSession.AddPage();
        App.CurrentApp.UsageStats.RecordWhiteboardPageAdded();
        App.CurrentApp.MarkClassroomInteraction();
        _whiteboardSession.CurrentPage.Background = curBg;
        _whiteboardSession.CurrentPage.Grid = curGrid;
    }

    private async void OnInsertImageAction()
    {
        CloseActivePopup();
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择要插入画布的图片",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("图片文件") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp"] }
            ]
        });

        var file = files.FirstOrDefault();
        if (file is null) return;

        try
        {
            await using var stream = await file.OpenReadAsync();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            var rawBytes = ms.ToArray();
            using var bmp = SKBitmap.Decode(rawBytes);
            if (bmp is null) return;

            var targetW = Math.Min(900f, bmp.Width);
            var targetH = targetW * ((float)bmp.Height / Math.Max(1, bmp.Width));
            ActiveSession.InsertImage(rawBytes, targetW, targetH, file.Name);
            _surface.RequestImmediateRepaint();
            ShowToast($"已插入图片：{file.Name}");
        }
        catch (Exception ex)
        {
            ShowToast($"插入图片失败：{ex.Message}");
        }
    }

    private void OnBoothCapturePhotoAction()
    {
        CloseActivePopup();
        var captured = _booth.CapturePhoto();
        if (captured is null)
        {
            ShowToast("暂无实时展台画面可拍摄，请先连接摄像头或导入照片");
            return;
        }

        TriggerShutterFlash();
        App.CurrentApp.UsageStats.RecordBoothPhotoCaptured();
        App.CurrentApp.MarkClassroomInteraction();
        ShowToast($"已拍摄第 {_booth.PhotoPages.Count} 张试卷照片");
    }

    private void OnBoothRotateAction()
    {
        _booth.RotateCurrent90();
        if (_isEditingPerspective) RenderPerspectiveHandles();
    }

    private void OnBoothTogglePerspectiveAction()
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

    private void OnConfirmPerspectiveClick(object? sender, RoutedEventArgs e)
    {
        ExitPerspectiveEditMode();
        ShowToast("已应用四角透视矫正");
    }

    private void OnResetPerspectiveClick(object? sender, RoutedEventArgs e)
    {
        _booth.ResetPhotoCorners();
        RenderPerspectiveHandles();
    }

    private void OnCancelPerspectiveClick(object? sender, RoutedEventArgs e) => ExitPerspectiveEditMode();

    private void RenderPerspectiveHandles()
    {
        PerspectiveOverlayCanvas.Children.Clear();
        if (!_isBoothMode || _booth.CurrentVirtualPageIndex < 0) return;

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

    private void OnBoothCycleScanFilterAction()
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

    private bool _isImportingBoothPhotos;
    private async void OnBoothImportPhotoAction()
    {
        CloseActivePopup();
        if (_isImportingBoothPhotos)
        {
            ShowToast("正在后台导入上一批照片，请稍候");
            return;
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择要导入展台的试卷照片",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("图片文件") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp"] }]
        });
        if (files.Count == 0) return;

        var localPaths = files
            .Select(f => f.Path.LocalPath)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToList();
        if (localPaths.Count == 0) return;

        _isImportingBoothPhotos = true;
        try
        {
            if (localPaths.Count > 3)
            {
                ShowToast($"正在后台导入 {localPaths.Count} 张照片...");
            }

            var count = await _booth.ImportPhotosBatchAsync(localPaths);
            if (count > 0)
            {
                ShowToast($"已导入 {count} 张照片至展台相册");
            }
            else
            {
                ShowToast("未能解析选中的图片文件");
            }
        }
        catch (Exception ex)
        {
            ShowToast($"导入照片失败：{ex.Message}");
        }
        finally
        {
            _isImportingBoothPhotos = false;
        }
    }

    private void TriggerShutterFlash()
    {
        _shutterAlpha = 0.62;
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

    private void ApplyPageBackgroundPreset(WhiteboardBackgroundPreset preset)
    {
        _whiteboardSession.CurrentPage.Background = preset;
        if (!IsDarkBackground(preset) && _whiteboardSession.ActiveColorArgb == 0xFFFFFFFF)
        {
            _whiteboardSession.ActiveColorArgb = 0xFF1E1E1E;
        }
        else if (IsDarkBackground(preset) && _whiteboardSession.ActiveColorArgb == 0xFF1E1E1E)
        {
            _whiteboardSession.ActiveColorArgb = 0xFFFFFFFF;
        }

        SyncBarThemeWithBackground();
        _surface.RequestImmediateRepaint();
    }

    private void SaveUInk()
    {
        var dir = GetExportRootDir();
        var prefix = _isBoothMode ? "Booth" : "Whiteboard";
        var path = System.IO.Path.Combine(dir, $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}.uink");
        ActiveSession.SaveToUInk(path);
        ShowToast($"已保存板书：{System.IO.Path.GetFileName(path)}");
    }

    private async Task OpenUInkPickerAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "打开 .uink 板书文件",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("UInk 板书文件") { Patterns = ["*.uink"] }]
        });
        var file = files.FirstOrDefault();
        if (file is null) return;
        OpenUInkFile(file.Path.LocalPath);
    }

    private void ExportPng()
    {
        var dir = GetExportRootDir();
        if (_isBoothMode)
        {
            var bytes = _booth.ExportCompositePngBytes();
            var path = System.IO.Path.Combine(dir, $"Booth_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            File.WriteAllBytes(path, bytes);
            ShowToast($"已导出展台合图：{System.IO.Path.GetFileName(path)}");
            return;
        }

        var wbPath = System.IO.Path.Combine(dir, $"Whiteboard_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        InkExportService.ExportCurrentPagePng(wbPath, _whiteboardSession, App.CurrentApp.SettingsService.Current);
        ShowToast($"已导出高清 PNG：{System.IO.Path.GetFileName(wbPath)}");
    }

    private void ExportPdf()
    {
        var dir = GetExportRootDir();
        var path = System.IO.Path.Combine(dir, $"Whiteboard_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
        InkExportService.ExportAllPagesPdf(path, _whiteboardSession, App.CurrentApp.SettingsService.Current);
        ShowToast($"已导出多页 PDF：{System.IO.Path.GetFileName(path)}");
    }

    private string GetExportRootDir()
    {
        var dir = App.CurrentApp.SettingsService.Current.BoardsRootDir;
        if (string.IsNullOrWhiteSpace(dir)) dir = App.CurrentApp.Paths.DefaultBoardsDirectory;
        Directory.CreateDirectory(dir);
        return dir;
    }

    private void UpdateClockWatermark()
    {
        var now = DateTime.Now;
        var period = now.Hour < 12 ? "上午" : "下午";
        var hour12 = now.Hour % 12;
        if (hour12 == 0) hour12 = 12;
        ClockTimeText.Text = $"{period} {hour12:00}时{now.Minute:00}分{now.Second:00}秒";

        string[] weekNames = ["星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"];
        ClockDateText.Text = $"{now:yyyy年MM月dd日} {weekNames[(int)now.DayOfWeek]}";
    }

    private void ApplyResponsiveDockScale()
    {
        var w = Bounds.Width;
        if (w <= 0) return;

        // 展台模式右侧多出一组 6 键胶囊，按实际内容总宽动态计算阈值；普通白板在 1280px 及以上零缩放保持像素锐利
        var designWidth = _isBoothMode ? 1560.0 : 1220.0;
        var scale = w >= designWidth + 16.0 ? 1.0 : Math.Clamp((w - 16) / designWidth, 0.68, 1.0);
        _leftScale.ScaleX = _leftScale.ScaleY = scale;
        _centerScale.ScaleX = _centerScale.ScaleY = scale;
        _rightScale.ScaleX = _rightScale.ScaleY = scale;
        if (_activePopup != BoardPopupKind.None)
        {
            PositionPopupOverAnchor(_activePopup);
        }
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
        _ = App.CurrentApp.Notifications.NotifyAsync(text, null, Services.InkGlideNotificationSeverity.Info, 2800);
    }

    private void OnClosePopupClick(object? sender, RoutedEventArgs e) => CloseActivePopup();

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (SelectionMoreCard.IsVisible)
            {
                SelectionMoreCard.IsVisible = false;
                e.Handled = true;
            }
            else if (_activePopup != BoardPopupKind.None)
            {
                CloseActivePopup();
                e.Handled = true;
            }
            else if (_isEditingPerspective)
            {
                ExitPerspectiveEditMode();
                e.Handled = true;
            }
            else if (ActiveSession.HasSelectedElements)
            {
                ActiveSession.ClearSelection();
                UpdateSelectionActionBarLayout();
                _surface.RequestImmediateRepaint();
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Delete && ActiveSession.HasSelectedElements)
        {
            ActiveSession.DeleteSelection();
            UpdateSelectionActionBarLayout();
            _surface.RequestImmediateRepaint();
            e.Handled = true;
        }
    }

    public bool IsBoardTimerVisible => BoardTimerHost.IsVisible;

    public void ShowBoardTimer(bool expandSetup)
    {
        BoardTimerHost.ApplyBoardTheme(_useLightBarTheme);
        BoardTimerHost.OpenInBoard(expandSetup);
    }

    public void CloseBoardTimer() => BoardTimerHost.CloseInBoard();

    public void ExitToDesktop() => OnExitWhiteboardClick();

    private async void OnExitWhiteboardClick()
    {
        _visibilityGeneration++;
        CloseActivePopup();
        ExitPerspectiveEditMode();
        ShowInTaskbar = false;
        Hide();
        var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (handle != nint.Zero)
        {
            Win32WindowHelper.ShowWindow(handle, Win32WindowHelper.SwHide);
        }

        if (_isBoothMode)
        {
            await _booth.StopPreviewAsync();
        }
        if (_registeredZeroFlash)
        {
            _registeredZeroFlash = false;
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        }

        var exitEvt = _isBoothMode ? InkGlideCapabilitiesCatalog.EventBoothExited : InkGlideCapabilitiesCatalog.EventWhiteboardExited;
        _ = App.CurrentApp.FabricBus.EmitEventAsync(exitEvt);
        _ = App.CurrentApp.FabricBus.ReportRuntimeStatesAsync(mode: "Mouse");
        ExitedToDesktop?.Invoke();
    }

    private static bool IsDarkBackground(WhiteboardBackgroundPreset preset) =>
        preset is WhiteboardBackgroundPreset.ClassicChalkGreen or WhiteboardBackgroundPreset.DeepDark;

    private static InkGlideSettings CloneAndMutate(Action<InkGlideSettings> mutate)
    {
        var clone = App.CurrentApp.SettingsService.Current.Clone();
        mutate(clone);
        return clone;
    }
}
