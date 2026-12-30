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
using InkGlide.Desktop.Services;
using InkGlide.FRandom.Services;
using InkGlide.Platforms.Windows;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop.Views;

public sealed partial class FRandomSettingsWindow : FAAppWindow
{
    public const string WindowId = "inkglide.frandom-settings";

    private sealed record PageMeta(string Id, string Title, string Subtitle, bool IsFullHeight = false);
    private sealed record SearchEntry(string PageId, string Title, string Description, string[] Keywords, int? SubTab = null);

    // 精简为 7 个核心导航目的地，消除深层嵌套与多页跳转负担；旧路由 ID 通过 ResolvePageRoute 自动兼容映射。
    private static readonly Dictionary<string, PageMeta> PageCatalog = new(StringComparer.OrdinalIgnoreCase)
    {
        ["overview"] = new("overview", "概览与常规", "名册与抽选态势一览、主界面布局偏好及极速闪抽入口"),
        ["rosters"] = new("rosters", "成员名单", string.Empty, IsFullHeight: true),
        ["pools"] = new("pools", "抽奖奖池", string.Empty, IsFullHeight: true),
        ["draw-experience"] = new("draw-experience", "抽取与展示", "统一调校抽取动效、公平加权算法、结果舞台样式与课表联动"),
        ["audio-text"] = new("audio-text", "语音、音效与文案", "双轨语音播报、过程音乐与揭晓音效，以及自定义趣味文案库"),
        ["verification-history"] = new("verification-history", "公平验证与历史", "ChaCha20 透明随机校验凭证重演、历史留存与报表导出"),
        ["security-orchestration"] = new("security-orchestration", "安全与保护", "教师身份保护口令与敏感操作权限防护")
    };

    private static readonly SearchEntry[] SearchIndex =
    [
        new("overview", "简洁模式与常规布局", "精简侧栏、窗口置顶、控制面板左右停靠与辅助按钮", ["简洁", "精简", "置顶", "左右", "布局", "常规"]),
        new("overview", "长按滑轨闪抽与迷你窗", "批注栏长按 1–6 人闪抽、防连点冷却与独立迷你悬浮窗", ["闪抽", "长按", "滑轨", "悬浮窗", "防误触"]),
        new("rosters", "成员名单管理", "增删成员、请假跳过、导入导出名册与批量头像匹配", ["名单", "名册", "学生", "成员", "导入", "请假", "头像", "Excel"]),
        new("pools", "抽奖奖池管理", "管理奖池、新增奖品、调整权重与一键补货", ["抽奖", "奖池", "奖品", "库存"]),
        new("draw-experience", "抽取动画与公平算法", "滚动揭晓模式、多人悬念动效、公平保底轮换与数字区间", ["动画", "滚动", "公平", "权重", "不重复", "冷却", "数字", "区间"], SubTab: 0),
        new("draw-experience", "舞台样式与结果浮窗", "实时舞台预览、姓名字号、卡片边框、悬浮卡位置与全屏大幕", ["字号", "头像", "卡片", "标签", "编号", "悬浮", "全屏", "岛条"], SubTab: 1),
        new("draw-experience", "课表联动与课间防护", "按 ClassFabric 当前学科自动切名单、课间防乱抽限制", ["课表", "学科", "课间", "联动", "ClassFabric"], SubTab: 2),
        new("audio-text", "语音播报与音效", "开启点名朗读、复用宿主语音、语速试听与揭晓提示音", ["语音", "朗读", "播报", "音效", "音乐", "BGM"], SubTab: 0),
        new("audio-text", "趣味播报文案库", "自定义点名与抽奖播报模板、占位符预览与轮播顺序", ["文案", "模板", "占位符", "播报"], SubTab: 1),
        new("verification-history", "抽取验证与重演", "复核 ChaCha20 公平校验凭证并独立重演验算", ["验证", "校验", "证明", "公平", "重演", "ChaCha20"], SubTab: 0),
        new("verification-history", "历史记录与报表导出", "留存天数、导出 CSV 报表与受保护清空记录", ["历史", "导出", "清空", "保留", "报表"], SubTab: 1),
        new("security-orchestration", "教师口令与安全保护", "保护清空历史与敏感操作，未设本地口令时联动宿主认证", ["密码", "口令", "安全", "锁", "保护"])
    ];

    private readonly Dictionary<string, FANavigationViewItem> _navItems = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<string> _backStack = new();

    private string _currentPageId = "overview";
    private int _drawExperienceTab;
    private int _audioTextTab;
    private int _verificationHistoryTab;
    private string _selectedRosterId = "default";
    private string _rosterSearchKeyword = string.Empty;
    private string _selectedPoolId = "default";
    private bool _orchestrationSessionUnlocked;
    private int _stealthTapCount;
    private DateTimeOffset _lastStealthTapUtc = DateTimeOffset.MinValue;
    private bool _stealthDialogOpen;
    private string? _selectedOrchestrationProfileId;
    private int _orchestrationRuleTab;
    private string _orchestrationSearchKeyword = string.Empty;
    private bool _orchestrationOnlyModified;
    private CancellationTokenSource? _verificationAnimCts;
    private bool _themeRefreshPending;

    private InkGlideSettings CurrentSettings => App.CurrentApp.SettingsService.Current;
    private FRandomStoreService Store => App.CurrentApp.FRandomStore;
    private FRandomCoordinatorService Coordinator => App.CurrentApp.FRandomCoordinator;
    private FRandomSecurityService Security => App.CurrentApp.FRandomSecurity;

    private bool IsDarkTheme
    {
        get
        {
            var theme = ActualThemeVariant != ThemeVariant.Default
                ? ActualThemeVariant
                : (Application.Current?.ActualThemeVariant ?? ThemeVariant.Light);
            return theme == ThemeVariant.Dark;
        }
    }

    public FRandomSettingsWindow() : this("overview")
    {
    }

    public FRandomSettingsWindow(string? initialPageId)
    {
        InitializeComponent();
        TitleBar.ExtendsContentIntoTitleBar = true;
        TitleBar.Height = 48;

        TrySetWindowIcon();
        VersionBadgeText.Text = InkGlideBuildInfo.DisplayVersion;
        VersionBadgeText.PointerPressed += (_, _) => RegisterStealthEntryTap();
        KeyDown += OnWindowKeyDown;

        BackButton.Content = CreateIconText(FluentIcons.ArrowLeftRegular, 14);
        DrawerCloseButton.Content = CreateIconText(FluentIcons.DismissRegular, 14);
        SearchBoxIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        SearchBoxIcon.Text = FluentIcons.SearchRegular;
        MoreActionsButton.Content = CreateIconText(FluentIcons.MoreHorizontalRegular, 16);

        BuildNavigationTree();
        UpdateThemeToggleIcon();

        ActualThemeVariantChanged += OnThemeChanged;
        App.CurrentApp.ActualThemeVariantChanged += OnThemeChanged;
        App.CurrentApp.FabricBus.HostAppearanceChanged += OnHostAppearanceChanged;
        Store.DataChanged += OnStoreDataChanged;
        Closed += async (_, _) =>
        {
            CancelVerificationAnimations();
            ActualThemeVariantChanged -= OnThemeChanged;
            App.CurrentApp.ActualThemeVariantChanged -= OnThemeChanged;
            App.CurrentApp.FabricBus.HostAppearanceChanged -= OnHostAppearanceChanged;
            Store.DataChanged -= OnStoreDataChanged;
            App.CurrentApp.FRandomAudio.StopPreview();
            DebugConsoleService.WriteLog(LogLevel.Information, "FRandomSettings", "FRandom 设置窗口已关闭。");
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        var (resolvedPage, subTab) = ResolvePageRoute(initialPageId);
        ApplySubTab(resolvedPage, subTab);
        NavigateToPage(resolvedPage, recordHistory: false);
    }

    public void PresentWithContextZOrder(bool elevateAboveCanvas)
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Topmost = elevateAboveCanvas;
        if (!IsVisible)
        {
            Show();
        }

        Dispatcher.UIThread.Post(async () =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle == nint.Zero) return;

            if (elevateAboveCanvas)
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

            var wasMinimized = Win32WindowHelper.BringToForegroundAndRestore(handle, elevateAboveCanvas);
            Activate();
            App.CurrentApp.WindowCoordinator.RestackAll();
            DebugConsoleService.WriteLog(
                LogLevel.Information,
                "Window",
                $"唤起 FRandom 设置窗口（页面={_currentPageId}, 置顶={elevateAboveCanvas}, 从最小化还原={wasMinimized}）");
        }, DispatcherPriority.Loaded);
    }

    public void NavigateToPage(string pageId, bool recordHistory = true)
    {
        var (resolvedId, subTab) = ResolvePageRoute(pageId);
        ApplySubTab(resolvedId, subTab);

        if (recordHistory && !string.Equals(_currentPageId, resolvedId, StringComparison.OrdinalIgnoreCase))
        {
            _backStack.Push(_currentPageId);
        }

        _currentPageId = resolvedId;
        SearchResultsOverlay.IsVisible = false;
        SettingsDrawerOverlay.IsVisible = false;

        if (_navItems.TryGetValue(_currentPageId, out var navItem))
        {
            NavView.SelectedItem = navItem;
        }

        var meta = PageCatalog[_currentPageId];
        DebugConsoleService.WriteLog(LogLevel.Information, "FRandomSettings", $"切换设置页：{meta.Title} ({_currentPageId})");

        RenderCurrentPage();
        ContentScrollViewer.Offset = Vector.Zero;
    }

    private static (string PageId, int? SubTab) ResolvePageRoute(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId))
        {
            return ("overview", null);
        }

        return rawId.Trim().ToLowerInvariant() switch
        {
            "overview" or "basic" or "quick-float" => ("overview", null),
            "rosters" => ("rosters", null),
            "pools" => ("pools", null),
            "draw-experience" or "draw-strategy" => ("draw-experience", 0),
            "presentation" => ("draw-experience", 1),
            "linkage" => ("draw-experience", 2),
            "audio-text" or "voice-text" => ("audio-text", null),
            "verification-history" or "verification" => ("verification-history", 0),
            "history-manage" => ("verification-history", 1),
            "security-orchestration" or "security" or "orchestration" => ("security-orchestration", null),
            _ => ("overview", null)
        };
    }

    private void ApplySubTab(string pageId, int? subTab)
    {
        if (!subTab.HasValue) return;
        switch (pageId)
        {
            case "draw-experience":
                _drawExperienceTab = Math.Clamp(subTab.Value, 0, 2);
                break;
            case "audio-text":
                _audioTextTab = Math.Clamp(subTab.Value, 0, 1);
                break;
            case "verification-history":
                _verificationHistoryTab = Math.Clamp(subTab.Value, 0, 1);
                break;
        }
    }

    private void OpenDrawer(string title, string subtitle, IReadOnlyList<Control> controls)
    {
        DrawerTitleText.Text = title;
        DrawerSubtitleText.Text = subtitle;
        DrawerBodyPanel.Children.Clear();
        foreach (var c in controls)
        {
            DrawerBodyPanel.Children.Add(c);
        }
        SettingsDrawerOverlay.IsVisible = true;
    }

    private void CloseDrawer() => SettingsDrawerOverlay.IsVisible = false;

    private void OnDrawerScrimPressed(object? sender, PointerPressedEventArgs e) => CloseDrawer();
    private void OnDrawerCloseClick(object? sender, RoutedEventArgs e) => CloseDrawer();

    private void OnHostAppearanceChanged(SuiteAppearanceSnapshot _) => ScheduleThemeRefresh();

    private void OnThemeChanged(object? sender, EventArgs e) => ScheduleThemeRefresh();

    private void ScheduleThemeRefresh()
    {
        if (_themeRefreshPending) return;
        _themeRefreshPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _themeRefreshPending = false;
            UpdateThemeToggleIcon();
            RenderCurrentPage();
        }, DispatcherPriority.Background);
    }

    private void OnStoreDataChanged() =>
        Dispatcher.UIThread.Post(() =>
        {
            if (_currentPageId is "overview" or "verification-history")
            {
                RenderCurrentPage();
            }
        });

    private void TrySetWindowIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://InkGlide/Assets/AppLogo.ico"));
            Icon = new Bitmap(stream);
        }
        catch
        {
            // 图标缺失时回退默认图标。
        }
    }

    private void BuildNavigationTree()
    {
        NavView.MenuItems.Clear();
        NavView.FooterMenuItems.Clear();
        _navItems.Clear();

        NavView.MenuItems.Add(CreateNavLeaf("overview", "概览与常规", FluentIcons.HomeRegular));
        NavView.MenuItems.Add(new FANavigationViewItemSeparator());
        NavView.MenuItems.Add(CreateNavLeaf("rosters", "成员名单", FluentIcons.PeopleRegular));
        NavView.MenuItems.Add(CreateNavLeaf("pools", "抽奖奖池", FluentIcons.GiftRegular));
        NavView.MenuItems.Add(new FANavigationViewItemSeparator());
        NavView.MenuItems.Add(CreateNavLeaf("draw-experience", "抽取与展示", FluentIcons.SparkleRegular));
        NavView.MenuItems.Add(CreateNavLeaf("audio-text", "语音与文案", FluentIcons.Speaker2Regular));
        NavView.MenuItems.Add(CreateNavLeaf("verification-history", "公平验证与历史", FluentIcons.ShieldCheckmarkRegular));

        NavView.FooterMenuItems.Add(CreateNavLeaf("security-orchestration", "安全与保护", FluentIcons.ShieldLockRegular));
        RefreshDynamicNavigationChrome();
    }

    private void RefreshDynamicNavigationChrome()
    {
        var hideVerification = CurrentSettings.FRandomOrchestrationEnabled;
        if (_navItems.TryGetValue("verification-history", out var vhItem))
        {
            vhItem.Content = hideVerification ? "抽选历史" : "公平验证与历史";
            vhItem.IconSource = CreateNavIconSource(
                hideVerification ? FluentIcons.HistoryRegular : FluentIcons.ShieldCheckmarkRegular);
        }

        SearchBox.PlaceholderText = hideVerification
            ? "搜索 FRandom 设置、名册或历史..."
            : "搜索 FRandom 设置、名册或验证...";
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.O &&
            e.KeyModifiers.HasFlag(KeyModifiers.Control) &&
            e.KeyModifiers.HasFlag(KeyModifiers.Shift) &&
            e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            e.Handled = true;
            _ = TriggerStealthOrchestrationEntryAsync();
        }
    }

    private void RegisterStealthEntryTap()
    {
        var now = DateTimeOffset.UtcNow;
        if ((now - _lastStealthTapUtc).TotalMilliseconds > 900)
        {
            _stealthTapCount = 0;
        }

        _lastStealthTapUtc = now;
        _stealthTapCount++;
        if (_stealthTapCount < 5)
        {
            return;
        }

        _stealthTapCount = 0;
        _ = TriggerStealthOrchestrationEntryAsync();
    }

    private FANavigationViewItem CreateNavLeaf(string pageId, string title, string iconGlyph)
    {
        var item = new FANavigationViewItem
        {
            Content = title,
            Tag = pageId,
            IconSource = CreateNavIconSource(iconGlyph)
        };
        _navItems[pageId] = item;
        return item;
    }

    private static FAFontIconSource CreateNavIconSource(string glyph) => new()
    {
        FontFamily = SuiteUiResources.FluentIconsFontFamily,
        Glyph = glyph
    };

    private static TextBlock CreateIconText(string glyph, double fontSize) => new()
    {
        Text = glyph,
        FontFamily = SuiteUiResources.FluentIconsFontFamily,
        FontSize = fontSize,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private void UpdateThemeToggleIcon()
    {
        ThemeToggleButton.Content = CreateIconText(
            IsDarkTheme ? FluentIcons.WeatherSunnyRegular : FluentIcons.WeatherMoonRegular,
            15);
    }

    private void CancelVerificationAnimations()
    {
        if (_verificationAnimCts is null) return;
        try
        {
            _verificationAnimCts.Cancel();
            _verificationAnimCts.Dispose();
        }
        catch
        {
            // 忽略已释放的取消令牌异常。
        }
        finally
        {
            _verificationAnimCts = null;
        }
    }

    private CancellationToken ResetVerificationAnimationToken()
    {
        CancelVerificationAnimations();
        _verificationAnimCts = new CancellationTokenSource();
        return _verificationAnimCts.Token;
    }

    private void RenderCurrentPage()
    {
        CancelVerificationAnimations();
        RefreshDynamicNavigationChrome();
        var meta = PageCatalog.GetValueOrDefault(_currentPageId) ?? PageCatalog["overview"];

        if (meta.IsFullHeight)
        {
            ContentScrollViewer.IsVisible = false;
            FullHeightHostGrid.IsVisible = true;
            FullHeightHostGrid.Children.Clear();
            BuildFullHeightPage(_currentPageId, FullHeightHostGrid);
            return;
        }

        FullHeightHostGrid.IsVisible = false;
        ContentScrollViewer.IsVisible = true;
        PageBodyPanel.Children.Clear();
        if (string.Equals(_currentPageId, "verification-history", StringComparison.OrdinalIgnoreCase) &&
            CurrentSettings.FRandomOrchestrationEnabled)
        {
            PageTitleText.Text = "抽选历史与报表";
            PageSubtitleText.Text = "查看近期课堂点名与抽奖历史、管理留存天数与导出报表";
        }
        else
        {
            PageTitleText.Text = meta.Title;
            PageSubtitleText.Text = meta.Subtitle;
        }
        BuildPageBody(_currentPageId, PageBodyPanel);
    }

    private async void SaveSetting(string key, Action<InkGlideSettings> mutate, bool rebuildPage = false)
    {
        var next = CurrentSettings.Clone();
        mutate(next);
        DebugConsoleService.WriteLog(LogLevel.Information, "Settings", $"保存 FRandom 设置：{key}");
        await App.CurrentApp.SettingsService.SaveAsync(next, [key]);
        if (rebuildPage)
        {
            Dispatcher.UIThread.Post(RenderCurrentPage);
        }
    }

    private void OnNavigationItemInvoked(object? sender, FANavigationViewItemInvokedEventArgs e)
    {
        if (e.InvokedItemContainer is FANavigationViewItem { Tag: string pageId })
        {
            NavigateToPage(pageId);
        }
    }

    private void OnBackClick(object? sender, RoutedEventArgs e)
    {
        if (SettingsDrawerOverlay.IsVisible)
        {
            CloseDrawer();
            return;
        }

        if (_backStack.Count > 0)
        {
            NavigateToPage(_backStack.Pop(), recordHistory: false);
            return;
        }

        App.CurrentApp.ShowFRandomWindow("rollcall");
    }

    private void OnQuickThemeToggleClick(object? sender, RoutedEventArgs e) =>
        App.CurrentApp.ToggleQuickTheme();

    private void OnOpenMainWindowClick(object? sender, RoutedEventArgs e) =>
        App.CurrentApp.ShowFRandomWindow("rollcall");

    private void OnOpenInkGlideSettingsClick(object? sender, RoutedEventArgs e) =>
        App.CurrentApp.ShowSettingsWindow("frandom");

    private void OnOpenFRandomDataDirClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(App.CurrentApp.Paths.FRandomDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = App.CurrentApp.Paths.FRandomDirectory,
                UseShellExecute = true
            });
        }
        catch
        {
            // 忽略打开目录异常。
        }
    }

    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text?.Trim() ?? string.Empty;
        SearchResultsPanel.Children.Clear();

        if (string.IsNullOrWhiteSpace(query))
        {
            SearchResultsOverlay.IsVisible = false;
            return;
        }

        var hideVerification = CurrentSettings.FRandomOrchestrationEnabled;
        var hits = SearchIndex
            .Where(entry =>
                !(hideVerification &&
                  string.Equals(entry.PageId, "verification-history", StringComparison.OrdinalIgnoreCase) &&
                  entry.SubTab == 0) &&
                (entry.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 entry.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 entry.Keywords.Any(k => k.Contains(query, StringComparison.OrdinalIgnoreCase))))
            .Take(8)
            .ToArray();

        if (hits.Length == 0)
        {
            SearchResultsPanel.Children.Add(new TextBlock
            {
                Text = "未找到匹配的 FRandom 设置项",
                FontSize = 12.5,
                Opacity = 0.65,
                Margin = new Thickness(10, 8)
            });
        }
        else
        {
            foreach (var hit in hits)
            {
                var targetPage = hit.PageId;
                var targetTab = hit.SubTab;
                var btn = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(10, 7),
                    CornerRadius = new CornerRadius(6),
                    Content = new StackPanel
                    {
                        Spacing = 2,
                        Children =
                        {
                            new TextBlock { Text = hit.Title, FontSize = 13, FontWeight = FontWeight.SemiBold },
                            new TextBlock
                            {
                                Text = hit.Description,
                                FontSize = 11.5,
                                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                                TextTrimming = TextTrimming.CharacterEllipsis
                            }
                        }
                    }
                };
                btn.Click += (_, _) =>
                {
                    SearchBox.Text = string.Empty;
                    ApplySubTab(targetPage, targetTab);
                    NavigateToPage(targetPage);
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
            SearchBox.Text = string.Empty;
            SearchResultsOverlay.IsVisible = false;
        }
    }

    private IBrush ResolveBrush(string resourceKey, string lightFallbackHex, string? darkFallbackHex = null)
    {
        var theme = ActualThemeVariant != ThemeVariant.Default
            ? ActualThemeVariant
            : (Application.Current?.ActualThemeVariant ?? ThemeVariant.Light);
        if (Resources.TryGetResource(resourceKey, theme, out var ownVal) && ownVal is IBrush ownBrush)
        {
            return ownBrush;
        }

        if (Application.Current is { } app &&
            app.TryFindResource(resourceKey, theme, out var value) &&
            value is IBrush brush)
        {
            return brush;
        }

        var fallback = theme == ThemeVariant.Dark
            ? (darkFallbackHex ?? lightFallbackHex)
            : lightFallbackHex;
        return new SolidColorBrush(Color.Parse(fallback));
    }
}
