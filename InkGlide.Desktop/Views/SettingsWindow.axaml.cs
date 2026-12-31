using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Controls;
using FluentAvalonia.UI.Windowing;
using InkGlide.Core.Models;
using InkGlide.Core.Suite;
using InkGlide.Desktop.Controls;
using InkGlide.Desktop.Services;
using InkGlide.Desktop.Settings;
using InkGlide.Platforms.Windows;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop.Views;

public sealed partial class SettingsWindow : FAAppWindow
{
    public const string WindowId = "inkglide.settings";

    private const double SidebarCompactWidth = 60;
    private const double SidebarDefaultExpandedWidth = 244;
    private const double SidebarMinExpandedWidth = 192;
    private const double SidebarMaxExpandedWidth = 300;
    private const double SidebarCollapseThreshold = 132;
    private const double AutoCollapseWindowWidth = 920;
    private const double AutoExpandWindowWidth = 980;

    private sealed record RouteState(string PageId, string? SubPageId);

    private sealed record NavButtonEntry(
        string PageId,
        string Title,
        string IconGlyph,
        Color LightIconColor,
        Color DarkIconColor,
        Button Button,
        Border IndicatorBar,
        TextBlock IconText,
        TextBlock LabelText);

    private readonly Dictionary<string, NavButtonEntry> _navEntriesById = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<RouteState> _navigationBackStack = new();
    private Bitmap? _sidebarAvatarBitmap;
    private readonly DispatcherTimer _telemetryTimer;

    private string _currentPageId = "overview";
    private string? _currentSubPageId;
    private bool _userPinnedTopmost;
    private bool _elevateAboveCanvas;
    private bool _isDashboardEditMode;
    private bool _themeRefreshPending;
    private string _onlineChangelogStatus = "尚未拉取在线更新日志。点击「检查在线更新日志」实时获取。";

    // 侧栏自动伸缩与分界线拖拽状态
    private bool _isSidebarCompact;
    private bool _hasManualSidebarOverride;
    private double _preferredExpandedSidebarWidth = SidebarDefaultExpandedWidth;
    private bool _isDraggingSplitter;
    private double _splitterDragStartScreenX;
    private double _splitterDragStartWidth;

    // 实时遥测控件引用
    private SegmentedDialControl? _dashboardHealthDial;
    private TextBlock? _dashboardHealthFpsText;
    private TextBlock? _dashboardHealthSummaryText;
    private SegmentedDialControl? _perfHealthDial;
    private TextBlock? _perfLoadText;
    private TextBlock? _perfBadgeText;
    private TextBlock? _perfFpsText;
    private TextBlock? _perfSummaryText;

    private InkGlideSettings CurrentSettings => App.CurrentApp.SettingsService.Current;

    private bool IsDarkTheme => ResolveEffectiveThemeVariant() == ThemeVariant.Dark;

    public SettingsWindow() : this(null)
    {
    }

    public SettingsWindow(string? initialPageId)
    {
        InitializeComponent();
        TitleBar.ExtendsContentIntoTitleBar = true;
        TitleBar.Height = 44;

        TrySetWindowIcon();

        BackButton.Content = CreateIconText(FluentIcons.ArrowLeftRegular, 14);
        SearchBoxIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        SearchBoxIcon.Text = FluentIcons.SearchRegular;
        CompactSearchButton.Content = CreateIconText(FluentIcons.SearchRegular, 16);
        MoreActionsButton.Content = CreateIconText(FluentIcons.MoreHorizontalRegular, 16);

        AccountAvatarIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        AccountAvatarIcon.Text = FluentIcons.PersonFilled;

#if DEBUG
        MenuDebugDiag.IsVisible = true;
        MenuTestCrash.IsVisible = true;
        MenuTestHang.IsVisible = true;
#endif

        BuildSidebarNavigation();
        ApplySurfaceTheme();
        UpdatePinButtonVisual();
        UpdateThemeToggleIcon();
        UpdateAccountCardVisual();
        ApplySidebarLayout(compact: false, width: SidebarDefaultExpandedWidth);

        SizeChanged += OnWindowSizeChanged;
        ActualThemeVariantChanged += OnWindowThemeVariantChanged;
        App.CurrentApp.ActualThemeVariantChanged += OnAppThemeVariantChanged;
        App.CurrentApp.FabricBus.ConnectionStateChanged += OnFabricBusConnectionStateChanged;
        App.CurrentApp.FabricBus.HostAppearanceChanged += OnHostAppearanceSynced;
        App.CurrentApp.FRandomStore.DataChanged += OnFRandomDataChanged;
        App.CurrentApp.UsageStats.StatisticsChanged += OnUsageStatisticsChanged;

        _telemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _telemetryTimer.Tick += (_, _) => RefreshLiveTelemetryWidgets();
        _telemetryTimer.Start();

        Closed += async (_, _) =>
        {
            StopDashboardWiggleLoop();
            _telemetryTimer.Stop();
            _sidebarAvatarBitmap?.Dispose();
            _sidebarAvatarBitmap = null;
            DisposeAccountPageAvatar();
            SizeChanged -= OnWindowSizeChanged;
            ActualThemeVariantChanged -= OnWindowThemeVariantChanged;
            App.CurrentApp.ActualThemeVariantChanged -= OnAppThemeVariantChanged;
            App.CurrentApp.FabricBus.ConnectionStateChanged -= OnFabricBusConnectionStateChanged;
            App.CurrentApp.FabricBus.HostAppearanceChanged -= OnHostAppearanceSynced;
            App.CurrentApp.FRandomStore.DataChanged -= OnFRandomDataChanged;
            App.CurrentApp.UsageStats.StatisticsChanged -= OnUsageStatisticsChanged;
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        var resolved = ResolveRoute(initialPageId);
        NavigateToRoute(resolved.PageId, resolved.SubPageId, recordHistory: false);
    }

    private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (_isDraggingSplitter || _hasManualSidebarOverride)
        {
            return;
        }

        if (!_isSidebarCompact && e.NewSize.Width < AutoCollapseWindowWidth)
        {
            ApplySidebarLayout(compact: true, width: SidebarCompactWidth);
        }
        else if (_isSidebarCompact && e.NewSize.Width >= AutoExpandWindowWidth)
        {
            ApplySidebarLayout(compact: false, width: _preferredExpandedSidebarWidth);
        }
    }

    private void ApplySidebarLayout(bool compact, double width)
    {
        _isSidebarCompact = compact;
        SidebarHost.Width = compact ? SidebarCompactWidth : Math.Clamp(width, SidebarMinExpandedWidth, SidebarMaxExpandedWidth);

        AccountTextPanel.IsVisible = !compact;
        AccountCardButton.Padding = compact ? new Thickness(2, 4) : new Thickness(6, 6);
        AccountCardButton.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        ToolTip.SetTip(AccountCardButton, compact ? "本地教室终端 · ASKCLOUD 问云" : null);

        GlobalSearchBox.IsVisible = !compact;
        CompactSearchButton.IsVisible = compact;
        if (compact)
        {
            SearchResultsOverlay.IsVisible = false;
        }

        foreach (var entry in _navEntriesById.Values)
        {
            entry.LabelText.IsVisible = !compact;
            entry.Button.Padding = compact ? new Thickness(0, 8) : new Thickness(10, 8);
            ToolTip.SetTip(entry.Button, compact ? entry.Title : null);
        }
    }

    private void OnCompactSearchClick(object? sender, RoutedEventArgs e)
    {
        _hasManualSidebarOverride = true;
        ApplySidebarLayout(compact: false, width: _preferredExpandedSidebarWidth);
        Dispatcher.UIThread.Post(() => GlobalSearchBox.Focus(), DispatcherPriority.Input);
    }

    // 分界线悬停与拖拽展开/收缩交互

    private void OnSplitterPointerEntered(object? sender, PointerEventArgs e)
    {
        SplitterIndicatorPill.Background = ResolveAccentBrush();
        SplitterIndicatorPill.Opacity = 0.65;
    }

    private void OnSplitterPointerExited(object? sender, PointerEventArgs e)
    {
        if (!_isDraggingSplitter)
        {
            SplitterIndicatorPill.Opacity = 0;
        }
    }

    private void OnSplitterPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(SidebarSplitter).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _isDraggingSplitter = true;
        _splitterDragStartScreenX = e.GetPosition(this).X;
        _splitterDragStartWidth = SidebarHost.Width;
        SplitterIndicatorPill.Background = ResolveAccentBrush();
        SplitterIndicatorPill.Opacity = 1.0;
        e.Pointer.Capture(SidebarSplitter);
        e.Handled = true;
    }

    private void OnSplitterPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDraggingSplitter)
        {
            return;
        }

        var deltaX = e.GetPosition(this).X - _splitterDragStartScreenX;
        var rawWidth = _splitterDragStartWidth + deltaX;
        _hasManualSidebarOverride = true;

        if (rawWidth < SidebarCollapseThreshold)
        {
            if (!_isSidebarCompact)
            {
                ApplySidebarLayout(compact: true, width: SidebarCompactWidth);
            }
        }
        else
        {
            var clamped = Math.Clamp(rawWidth, SidebarMinExpandedWidth, SidebarMaxExpandedWidth);
            _preferredExpandedSidebarWidth = clamped;
            ApplySidebarLayout(compact: false, width: clamped);
        }
    }

    private void OnSplitterPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDraggingSplitter)
        {
            return;
        }

        _isDraggingSplitter = false;
        if (ReferenceEquals(e.Pointer.Captured, SidebarSplitter))
        {
            e.Pointer.Capture(null);
        }

        SplitterIndicatorPill.Opacity = SidebarSplitter.IsPointerOver ? 0.65 : 0;
        e.Handled = true;
    }

    private void OnSplitterDoubleTapped(object? sender, TappedEventArgs e)
    {
        _hasManualSidebarOverride = true;
        if (_isSidebarCompact)
        {
            ApplySidebarLayout(compact: false, width: _preferredExpandedSidebarWidth);
        }
        else
        {
            ApplySidebarLayout(compact: true, width: SidebarCompactWidth);
        }
    }

    private void OnWindowThemeVariantChanged(object? sender, EventArgs e) => ScheduleThemeRefresh();

    private void OnAppThemeVariantChanged(object? sender, EventArgs e) => ScheduleThemeRefresh();

    private void OnHostAppearanceSynced(SuiteAppearanceSnapshot appearance) => ScheduleThemeRefresh();

    private void OnFRandomDataChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_currentPageId is "overview" or "statistics" or "tools" && !_isDashboardEditMode)
            {
                RenderCurrentPage();
            }
        });
    }

    private void OnUsageStatisticsChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_currentPageId is "overview" or "statistics" && !_isDashboardEditMode)
            {
                RenderCurrentPage();
            }
        });
    }

    private void OnFabricBusConnectionStateChanged(SuiteClientConnectionState _)
    {
        Dispatcher.UIThread.Post(() =>
        {
            UpdateAccountCardVisual();
            if (_currentPageId is "window" or "overview" or "statistics")
            {
                RenderCurrentPage();
            }
        });
    }

    private void ScheduleThemeRefresh()
    {
        if (_themeRefreshPending)
        {
            return;
        }

        _themeRefreshPending = true;
        // 延迟到本轮主题资源传播完成后再刷新动态画刷，避免读到旧主题值。
        Dispatcher.UIThread.Post(() =>
        {
            _themeRefreshPending = false;
            ApplySurfaceTheme();
            UpdatePinButtonVisual();
            UpdateThemeToggleIcon();
            UpdateAccountCardVisual();
            UpdateSidebarSelectionVisuals();
            RenderCurrentPage();
        }, DispatcherPriority.Background);
    }

    private void ApplySurfaceTheme()
    {
        ContentSurfaceBorder.Background = ResolveContentCanvasBrush();
        ContentSurfaceBorder.BorderBrush = ResolveCardStrokeBrush();
        SplitterIndicatorPill.Background = ResolveAccentBrush();
    }

    public void PresentWithContextZOrder(bool elevateAboveCanvas)
    {
        _elevateAboveCanvas = elevateAboveCanvas;
        var effectiveTopmost = elevateAboveCanvas || _userPinnedTopmost;

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Topmost = effectiveTopmost;
        if (!IsVisible)
        {
            Show();
        }

        Dispatcher.UIThread.Post(async () =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle == nint.Zero) return;

            if (effectiveTopmost)
            {
                await App.CurrentApp.ZOrderManager.RegisterAndShowZeroFlashAsync(
                    WindowId,
                    handle,
                    SuiteWindowRole.SuiteUtilityOverlay,
                    isOpaqueFullscreen: false,
                    activate: true);
            }
            else
            {
                await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
            }

            var wasMinimized = Win32WindowHelper.BringToForegroundAndRestore(handle, effectiveTopmost);
            Activate();
            App.CurrentApp.WindowCoordinator.RestackAll();
            DebugConsoleService.WriteLog(
                LogLevel.Information,
                "Window",
                $"唤起 InkGlide 设置窗口（页面={_currentPageId}/{_currentSubPageId ?? "root"}, 置顶={effectiveTopmost}, 从最小化还原={wasMinimized}）");
        }, DispatcherPriority.Loaded);
    }

    public void NavigateToPage(string pageId, int subTabIndex = 0)
    {
        var resolved = ResolveRoute(pageId, subTabIndex);
        NavigateToRoute(resolved.PageId, resolved.SubPageId, recordHistory: true);
    }

    private void NavigateToRoute(string pageId, string? subPageId = null, bool recordHistory = true)
    {
        var targetPage = string.Equals(pageId, "account", StringComparison.OrdinalIgnoreCase)
            ? new SettingsNavigationCatalog.SettingsPageDescriptor("account", "账户与 ASKCLOUD 问云", "登录 ASKCLOUD 问云账号，或配置本机离线账户头像、UID 与显示名称", FluentIcons.PersonRegular, ["system", "statistics"])
            : (SettingsNavigationCatalog.Pages
                .FirstOrDefault(p => string.Equals(p.Id, pageId, StringComparison.OrdinalIgnoreCase))
                ?? SettingsNavigationCatalog.Pages[0]);

        var nextSub = string.IsNullOrWhiteSpace(subPageId) ? null : subPageId.Trim().ToLowerInvariant();

        var isSameRoute = string.Equals(_currentPageId, targetPage.Id, StringComparison.OrdinalIgnoreCase) &&
                          string.Equals(_currentSubPageId, nextSub, StringComparison.OrdinalIgnoreCase);

        if (recordHistory && !isSameRoute)
        {
            _navigationBackStack.Push(new RouteState(_currentPageId, _currentSubPageId));
        }

        _currentPageId = targetPage.Id;
        _currentSubPageId = nextSub;

        if (!string.Equals(_currentPageId, "overview", StringComparison.OrdinalIgnoreCase))
        {
            _isDashboardEditMode = false;
            StopDashboardWiggleLoop();
        }

        SearchResultsOverlay.IsVisible = false;
        UpdateSidebarSelectionVisuals();
        UpdateBackButtonState();

        DebugConsoleService.WriteLog(
            LogLevel.Information,
            "Navigation",
            $"InkGlide 设置切换路由：{_currentPageId}" + (_currentSubPageId is null ? string.Empty : $"/{_currentSubPageId}"));

        RenderCurrentPage();
        ContentScrollViewer.Offset = Vector.Zero;
    }

    private static RouteState ResolveRoute(string? rawPageId, int subTabIndex = 0)
    {
        if (string.IsNullOrWhiteSpace(rawPageId))
        {
            return new RouteState("overview", null);
        }

        var normalized = rawPageId.Trim().ToLowerInvariant();
        if (normalized.Contains('/', StringComparison.Ordinal))
        {
            var parts = normalized.Split('/', 2, StringSplitOptions.RemoveEmptyEntries);
            return new RouteState(parts[0], parts.Length > 1 ? parts[1] : null);
        }

        return normalized switch
        {
            "overview" => new RouteState("overview", null),
            "statistics" => new RouteState("statistics", null),
            "appearance" => subTabIndex switch
            {
                1 => new RouteState("appearance", "toolbar-layout"),
                2 => new RouteState("appearance", "whiteboard-look"),
                _ => new RouteState("appearance", null)
            },
            "ink" => subTabIndex switch
            {
                1 => new RouteState("ink", "touch-eraser"),
                2 or 3 => new RouteState("ink", "shapes-save"),
                _ => new RouteState("ink", null)
            },
            "ppt" => subTabIndex == 1
                ? new RouteState("ppt", "flip-bars")
                : new RouteState("ppt", null),
            "booth" => subTabIndex == 1
                ? new RouteState("booth", "booth-layout")
                : new RouteState("booth", null),
            "tools" => subTabIndex == 1
                ? new RouteState("tools", "hotkeys")
                : new RouteState("tools", null),
            "frandom" => new RouteState("tools", null),
            "hotkeys" => new RouteState("tools", "hotkeys"),
            "window" => subTabIndex == 1
                ? new RouteState("window", "zorder-display")
                : new RouteState("window", null),
            "system" => new RouteState("system", null),
            "general" => subTabIndex switch
            {
                1 => new RouteState("system", "security"),
                2 => new RouteState("system", "shortcuts"),
                _ => new RouteState("system", null)
            },
            "performance" => new RouteState("system", null),
            "logs" => new RouteState("system", "logs-backup"),
            "about" => new RouteState("about", null),
            _ => new RouteState("overview", null)
        };
    }

    private void TrySetWindowIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://InkGlide/Assets/AppLogo.ico"));
            Icon = new Bitmap(stream);
        }
        catch
        {
            // 图标资源缺失时回退默认图标。
        }
    }

    private void BuildSidebarNavigation()
    {
        SidebarNavPanel.Children.Clear();
        while (SidebarFooterPanel.Children.Count > 1)
        {
            SidebarFooterPanel.Children.RemoveAt(1);
        }
        _navEntriesById.Clear();

        AddSidebarNavItem(SidebarNavPanel, "overview", "首页", FluentIcons.HomeFilled, "#FF0078D4", "#FF60CDFF");
        AddSidebarNavItem(SidebarNavPanel, "statistics", "课堂统计", FluentIcons.DataPieFilled, "#FF0EA5E9", "#FF38BDF8");

        SidebarNavPanel.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(8, 5, 8, 5),
            Background = ResolveCardStrokeBrush()
        });

        AddSidebarNavItem(SidebarNavPanel, "appearance", "外观与悬浮栏", FluentIcons.ColorFilled, "#FFD97706", "#FFFBBF24");
        AddSidebarNavItem(SidebarNavPanel, "ink", "绘制与白板", FluentIcons.WhiteboardFilled, "#FF10B981", "#FF34D399");
        AddSidebarNavItem(SidebarNavPanel, "ppt", "PPT 与放映", FluentIcons.SlideTextFilled, "#FFEA580C", "#FFFB923C");
        AddSidebarNavItem(SidebarNavPanel, "booth", "视频展台", FluentIcons.CameraFilled, "#FF8B5CF6", "#FFA78BFA");
        AddSidebarNavItem(SidebarNavPanel, "tools", "课堂工具与快捷键", FluentIcons.AppsFilled, "#FF0284C7", "#FF38BDF8");
        AddSidebarNavItem(SidebarNavPanel, "window", "协同与窗口", FluentIcons.PlugConnectedFilled, "#FF16A34A", "#FF4ADE80");
        AddSidebarNavItem(SidebarNavPanel, "system", "系统与性能", FluentIcons.SettingsFilled, "#FF4B5563", "#FFD1D5DB");

        AddSidebarNavItem(SidebarFooterPanel, "about", "关于 InkGlide", FluentIcons.InfoFilled, "#FF0078D4", "#FF60CDFF");
    }

    private void AddSidebarNavItem(
        StackPanel container,
        string pageId,
        string title,
        string iconGlyph,
        string lightIconHex,
        string darkIconHex)
    {
        var indicator = new Border
        {
            Width = 3,
            Height = 16,
            CornerRadius = new CornerRadius(1.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent
        };

        var iconText = CreateIconText(iconGlyph, 17);
        iconText.Width = 22;

        var labelText = new TextBlock
        {
            Text = title,
            FontSize = 13.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var contentGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("Auto,*"),
            Children =
            {
                indicator,
                SetCol(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 11,
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { iconText, labelText }
                }, 1)
            }
        };

        var btn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 8),
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = contentGrid
        };
        var capturedId = pageId;
        btn.Click += (_, _) => NavigateToRoute(capturedId, null, recordHistory: true);

        _navEntriesById[pageId] = new NavButtonEntry(
            pageId,
            title,
            iconGlyph,
            Color.Parse(lightIconHex),
            Color.Parse(darkIconHex),
            btn,
            indicator,
            iconText,
            labelText);
        container.Children.Add(btn);
    }

    private void UpdateSidebarSelectionVisuals()
    {
        var accent = ResolveAccentBrush();
        var primary = ResolvePrimaryTextBrush();
        var dark = IsDarkTheme;
        var selectedBg = new SolidColorBrush(dark ? Color.Parse("#1CFFFFFF") : Color.Parse("#10000000"));

        foreach (var entry in _navEntriesById.Values)
        {
            var selected = string.Equals(entry.PageId, _currentPageId, StringComparison.OrdinalIgnoreCase);
            entry.Button.Background = selected ? selectedBg : Brushes.Transparent;
            entry.IndicatorBar.Background = selected ? accent : Brushes.Transparent;
            entry.IconText.Foreground = new SolidColorBrush(dark ? entry.DarkIconColor : entry.LightIconColor);
            entry.LabelText.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            entry.LabelText.Foreground = primary;
        }
    }

    private void OnBackButtonClick(object? sender, RoutedEventArgs e)
    {
        if (_navigationBackStack.Count > 0)
        {
            var previous = _navigationBackStack.Pop();
            NavigateToRoute(previous.PageId, previous.SubPageId, recordHistory: false);
            return;
        }

        if (_currentSubPageId is not null)
        {
            NavigateToRoute(_currentPageId, null, recordHistory: false);
        }
    }

    private void UpdateBackButtonState()
    {
        var canGoBack = _navigationBackStack.Count > 0 || _currentSubPageId is not null;
        BackButton.IsEnabled = canGoBack;
        BackButton.Opacity = canGoBack ? 1.0 : 0.35;
    }

    private void OnPinTopmostToggleClick(object? sender, RoutedEventArgs e)
    {
        _userPinnedTopmost = !_userPinnedTopmost;
        UpdatePinButtonVisual();
        PresentWithContextZOrder(_elevateAboveCanvas);
    }

    private void UpdatePinButtonVisual()
    {
        PinTopmostButton.Content = CreateIconText(
            _userPinnedTopmost ? FluentIcons.PinFilled : FluentIcons.PinRegular,
            15,
            _userPinnedTopmost ? ResolveAccentTextBrush() : null);
        PinTopmostButton.Background = _userPinnedTopmost
            ? new SolidColorBrush(IsDarkTheme ? Color.Parse("#2460CDFF") : Color.Parse("#1A0078D4"))
            : Brushes.Transparent;
        ToolTip.SetTip(PinTopmostButton, _userPinnedTopmost ? "取消窗口置顶" : "固定窗口置顶");
    }

    private void UpdateThemeToggleIcon()
    {
        ThemeToggleButton.Content = CreateIconText(
            IsDarkTheme ? FluentIcons.WeatherSunnyRegular : FluentIcons.WeatherMoonRegular,
            15);
    }

    private void UpdateAccountCardVisual()
    {
        var isConnected = App.CurrentApp.FabricBus.IsConnected;
        var dark = IsDarkTheme;
        var s = CurrentSettings;

        AccountAvatarBadge.Background = new SolidColorBrush(
            dark ? Color.Parse("#FF3B3B3B") : Color.Parse("#FFE5E5E5"));
        AccountAvatarBadge.BorderBrush = new SolidColorBrush(
            dark ? Color.Parse("#22FFFFFF") : Color.Parse("#14000000"));
        AccountAvatarIcon.Foreground = new SolidColorBrush(
            dark ? Color.Parse("#FFF3F3F3") : Color.Parse("#FF383838"));

        _sidebarAvatarBitmap?.Dispose();
        _sidebarAvatarBitmap = TryLoadBitmapSafe(s.AccountAvatarPath);
        if (_sidebarAvatarBitmap is not null)
        {
            AccountAvatarImage.Source = _sidebarAvatarBitmap;
            AccountAvatarImage.IsVisible = true;
            AccountAvatarIcon.IsVisible = false;
        }
        else
        {
            AccountAvatarImage.Source = null;
            AccountAvatarImage.IsVisible = false;
            AccountAvatarIcon.IsVisible = true;
        }

        AccountTitleText.Text = string.IsNullOrWhiteSpace(s.AccountUsername) ? "本地教室终端" : s.AccountUsername;
        AccountSubtitleText.Text = $"UID {s.AccountUid}";
        ToolTip.SetTip(AccountCardButton, $"ASKCLOUD 问云 · 本地账户 · UID {s.AccountUid}");
        AccountOnlineDot.Background = new SolidColorBrush(
            isConnected ? Color.Parse("#FF10B981") : (dark ? Color.Parse("#FF767676") : Color.Parse("#FFA3A3A3")));
        AccountOnlineDot.BorderBrush = ResolveBrush("SolidBackgroundFillColorBaseBrush", "#FFF3F3F3", "#FF202020");
    }

    private void OnAccountCardClick(object? sender, RoutedEventArgs e)
    {
        NavigateToRoute("account", null, recordHistory: true);
    }

    private void RenderCurrentPage()
    {
        StopDashboardWiggleLoop();

        _dashboardHealthDial = null;
        _dashboardHealthFpsText = null;
        _dashboardHealthSummaryText = null;
        _perfHealthDial = null;
        _perfLoadText = null;
        _perfBadgeText = null;
        _perfFpsText = null;
        _perfSummaryText = null;

        PageBodyPanel.Children.Clear();
        BreadcrumbPanel.Children.Clear();
        PageHeaderActionsHost.Children.Clear();
        RelatedLinksPanel.Children.Clear();

        var page = string.Equals(_currentPageId, "account", StringComparison.OrdinalIgnoreCase)
            ? new SettingsNavigationCatalog.SettingsPageDescriptor("account", "账户与 ASKCLOUD 问云", "登录 ASKCLOUD 问云账号，或配置本机离线账户头像、UID 与显示名称", FluentIcons.PersonRegular, ["system", "statistics"])
            : (SettingsNavigationCatalog.Pages
                .FirstOrDefault(p => string.Equals(p.Id, _currentPageId, StringComparison.OrdinalIgnoreCase))
                ?? SettingsNavigationCatalog.Pages[0]);

        var subPageMeta = ResolveSubPageDisplay(page.Id, _currentSubPageId);
        RenderBreadcrumbHeader(page, subPageMeta);

        if (string.Equals(page.Id, "overview", StringComparison.OrdinalIgnoreCase))
        {
            RelatedSectionPanel.IsVisible = false;
            BuildDashboardPage(PageBodyPanel, PageHeaderActionsHost);
            return;
        }

        BuildPageBody(page.Id, _currentSubPageId, PageBodyPanel, PageHeaderActionsHost);

        var showRelated = _currentSubPageId is null && page.RelatedPageIds.Length > 0;
        RelatedSectionPanel.IsVisible = showRelated;
        if (showRelated)
        {
            foreach (var relatedId in page.RelatedPageIds)
            {
                var target = SettingsNavigationCatalog.Pages.FirstOrDefault(p => p.Id == relatedId);
                if (target is null) continue;

                var linkBtn = new Button
                {
                    Margin = new Thickness(0, 0, 8, 8),
                    Padding = new Thickness(12, 6),
                    CornerRadius = new CornerRadius(8),
                    Content = CreateIconLabel(target.IconGlyph, target.Title)
                };
                var captured = target.Id;
                linkBtn.Click += (_, _) => NavigateToRoute(captured, null, recordHistory: true);
                RelatedLinksPanel.Children.Add(linkBtn);
            }
        }
    }

    private void RenderBreadcrumbHeader(
        SettingsNavigationCatalog.SettingsPageDescriptor page,
        (string Title, string Subtitle)? subPageMeta)
    {
        if (subPageMeta is null)
        {
            BreadcrumbPanel.Children.Add(new TextBlock
            {
                Text = page.Title,
                FontSize = 26,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            PageSubtitleText.Text = page.Subtitle;
            PageSubtitleText.IsVisible = !string.IsNullOrWhiteSpace(page.Subtitle);
            return;
        }

        var parentBtn = new Button
        {
            Padding = new Thickness(4, 2),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Content = new TextBlock
            {
                Text = page.Title,
                FontSize = 24,
                FontWeight = FontWeight.SemiBold,
                Foreground = ResolveSecondaryTextBrush()
            }
        };
        parentBtn.Click += (_, _) => NavigateToRoute(page.Id, null, recordHistory: true);

        BreadcrumbPanel.Children.Add(parentBtn);
        BreadcrumbPanel.Children.Add(new TextBlock
        {
            Text = FluentIcons.ChevronRightRegular,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 15,
            Foreground = ResolveSecondaryTextBrush(),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0)
        });
        BreadcrumbPanel.Children.Add(new TextBlock
        {
            Text = subPageMeta.Value.Title,
            FontSize = 24,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });

        PageSubtitleText.Text = subPageMeta.Value.Subtitle;
        PageSubtitleText.IsVisible = !string.IsNullOrWhiteSpace(subPageMeta.Value.Subtitle);
    }

    private (string Title, string Subtitle)? ResolveSubPageDisplay(string pageId, string? subPageId)
    {
        if (string.IsNullOrWhiteSpace(subPageId))
        {
            return null;
        }

        return (pageId.ToLowerInvariant(), subPageId.ToLowerInvariant()) switch
        {
            ("statistics", "annual-review") => ($"{_annualReviewYear} 年度教学回顾", "回顾全年板书足迹、授课作息、主力学科与画布护航成绩单"),
            ("statistics", "achievements") => ("课堂成就", "累计解锁的板书、互动、节律与性能护航教学徽章"),
            ("appearance", "toolbar-layout") => ("批注栏组件编排", "自由拖拽增删条状批注栏按钮，并管理多套课堂布局方案"),
            ("appearance", "radial-ball") => ("环形悬浮球与槽位", "调节悬浮球尺寸、停靠策略，并可视化编辑外圈 6–8 个快捷工具槽位"),
            ("appearance", "whiteboard-look") => ("自由白板默认外观", "配置首次新建白板页时的默认底板颜色、学科底纹与角落信息水印"),
            ("ink", "touch-eraser") => ("触控防断触与手掌擦", "针对红外触控大屏优化短时断触接续、手掌面积擦除与笔速橡皮"),
            ("ink", "shapes-save") => ("图形矫正与板书保存", "控制笔尾停顿图形拉直、清屏留图、定时增量存档与默认导出格式"),
            ("ppt", "flip-bars") => ("四方位翻页条与外观", "自定义底部与两侧翻页按钮的开关、页码缩略图、缩放比例与透明度"),
            ("booth", "booth-layout") => ("展台底栏组件编排", "自定义视频展台底部左、中、右三区按钮排列与胶囊分组"),
            ("tools", "hotkeys") => ("全局快捷键", "自定义批注切换、自由白板、视频展台、课堂闪抽、冻结与区域截屏热键"),
            ("window", "zorder-display") => ("窗口层叠与多显示器", "配置课表岛条防遮挡关系、书写自动收起、冲突浮窗隐藏与目标屏幕"),
            ("system", "security") => ("教师安全锁", "配置教师身份验证方式、受保护操作范围及本地教师保护口令"),
            ("system", "shortcuts") => ("桌面快捷方式", "一键在桌面创建或移除常用教学模式的直达快捷方式"),
            ("system", "logs-backup") => ("日志、备份与重置", "管理本地运行日志、匿名崩溃报告、联合备份、欢迎向导与恢复默认设置"),
            _ => null
        };
    }

    private void SaveSetting(string key, Action<InkGlideSettings> mutator, bool rebuildPage = false)
    {
        var settings = CurrentSettings;
        mutator(settings);
        _ = App.CurrentApp.SettingsService.SaveAsync(settings, [key]);
        if (rebuildPage)
        {
            Dispatcher.UIThread.Post(RenderCurrentPage);
        }
    }

    private void RefreshLiveTelemetryWidgets()
    {
        var snap = App.CurrentApp.PerformanceTelemetry.GetSnapshot(CurrentSettings.PerformanceCanvasFps);
        var loadRatio = Math.Clamp(snap.LoadPercent / 100.0, 0.0, 1.0);
        var dialBrush = ResolveHealthAccentBrush(snap.LoadPercent);

        if (_currentPageId == "overview" && _dashboardHealthDial is not null)
        {
            _dashboardHealthDial.Progress = loadRatio;
            _dashboardHealthDial.ActiveBrush = dialBrush;
            _dashboardHealthDial.CenterValueText = $"{snap.LoadPercent}%";
            _dashboardHealthDial.CenterSubtitleText = snap.HealthBadgeText;
            if (_dashboardHealthFpsText is not null)
            {
                _dashboardHealthFpsText.Text = $"{snap.AverageRenderFps:0}";
            }
            if (_dashboardHealthSummaryText is not null)
            {
                _dashboardHealthSummaryText.Text = $"FPS · 屏幕 {snap.MonitorRefreshRateHz} Hz";
            }
        }

        if (_currentPageId == "system" && _currentSubPageId is null)
        {
            if (_perfHealthDial is not null)
            {
                _perfHealthDial.Progress = loadRatio;
                _perfHealthDial.ActiveBrush = dialBrush;
                _perfHealthDial.CenterValueText = $"{snap.LoadPercent}%";
                _perfHealthDial.CenterSubtitleText = snap.HealthBadgeText;
            }
            if (_perfLoadText is not null)
            {
                _perfLoadText.Text = $"{snap.LoadPercent}%";
            }
            if (_perfBadgeText is not null)
            {
                _perfBadgeText.Text = snap.HealthBadgeText;
            }
            if (_perfFpsText is not null)
            {
                _perfFpsText.Text = $"实时渲染约 {snap.AverageRenderFps:0} FPS · 计算约 {snap.ComputeFps:0} FPS · 屏幕刷新率 {snap.MonitorRefreshRateHz} Hz";
            }
            if (_perfSummaryText is not null)
            {
                _perfSummaryText.Text = snap.SummaryText;
            }
        }
    }

    private void OnQuickThemeToggleClick(object? sender, RoutedEventArgs e) => App.CurrentApp.ToggleQuickTheme();

    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        var query = GlobalSearchBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            SearchResultsOverlay.IsVisible = false;
            return;
        }

        var hits = SettingsNavigationCatalog.Search(query);
        SearchResultsPanel.Children.Clear();

        if (hits.Count == 0)
        {
            SearchResultsPanel.Children.Add(new TextBlock
            {
                Text = $"未找到与「{query}」匹配的设置项。",
                FontSize = 12.5,
                Foreground = ResolveSecondaryTextBrush(),
                Margin = new Thickness(10, 8)
            });
        }
        else
        {
            foreach (var hit in hits)
            {
                var targetPage = SettingsNavigationCatalog.Pages.FirstOrDefault(p => p.Id == hit.PageId);
                var pageTitle = targetPage?.Title ?? hit.PageId;
                var subMeta = ResolveSubPageDisplay(hit.PageId, hit.SubPageId);
                var pathLabel = subMeta is null ? pageTitle : $"{pageTitle} › {subMeta.Value.Title}";

                var btn = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(10, 7),
                    CornerRadius = new CornerRadius(6),
                    Content = new Grid
                    {
                        ColumnDefinitions = ColumnDefinitions.Parse("Auto,10,*"),
                        Children =
                        {
                            CreateIconText(targetPage?.IconGlyph ?? FluentIcons.OptionsRegular, 15, ResolveAccentTextBrush()),
                            SetCol(new StackPanel
                            {
                                Spacing = 2,
                                Children =
                                {
                                    new TextBlock { Text = hit.Title, FontSize = 13, FontWeight = FontWeight.Medium },
                                    new TextBlock
                                    {
                                        Text = $"{pathLabel} · {hit.Description}",
                                        FontSize = 11.5,
                                        Foreground = ResolveSecondaryTextBrush(),
                                        TextWrapping = TextWrapping.Wrap
                                    }
                                }
                            }, 2)
                        }
                    }
                };
                var captured = hit;
                btn.Click += (_, _) =>
                {
                    GlobalSearchBox.Text = string.Empty;
                    NavigateToRoute(captured.PageId, captured.SubPageId, recordHistory: true);
                };
                SearchResultsPanel.Children.Add(btn);
            }
        }

        SearchResultsOverlay.IsVisible = true;
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            GlobalSearchBox.Text = string.Empty;
            SearchResultsOverlay.IsVisible = false;
        }
    }

    private void OnRerunOobeClick(object? sender, RoutedEventArgs e) => App.CurrentApp.ShowOobeWindow();

    private void OnOpenDataDirClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = App.CurrentApp.Paths.DataDirectory, UseShellExecute = true });
        }
        catch
        {
            // 忽略资源管理器打开异常。
        }
    }

    private void OnDebugDiagClick(object? sender, RoutedEventArgs e) => NavigateToRoute("system", "logs-backup", recordHistory: true);

    private void OnTestCrashClick(object? sender, RoutedEventArgs e) =>
        throw new InvalidOperationException("调试菜单手动触发的崩溃弹窗自检异常。");

    private void OnTestHangClick(object? sender, RoutedEventArgs e) =>
        Thread.Sleep(10000);

    private void OnRestartAppClick(object? sender, RoutedEventArgs e) => App.CurrentApp.RestartApplication();
    private void OnExitAppClick(object? sender, RoutedEventArgs e) => App.CurrentApp.ShutdownApplication();
}
