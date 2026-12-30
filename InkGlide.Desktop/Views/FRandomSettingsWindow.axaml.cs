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
    private sealed record SearchEntry(string PageId, string Title, string Description, string[] Keywords);

    private static readonly Dictionary<string, PageMeta> PageCatalog = new(StringComparer.OrdinalIgnoreCase)
    {
        ["overview"] = new("overview", "概览", "班级名册摘要、近期抽选概况与课表联动状态"),
        ["basic"] = new("basic", "基础", "简洁模式、窗口置顶与主界面布局偏好"),
        ["security"] = new("security", "安全设置", "教师口令保护与敏感操作授权规则"),
        ["verification"] = new("verification", "抽取验证", "公开透明校验凭证与独立重演验算"),
        ["orchestration"] = new("orchestration", "演示编排", "受多步门控保护的本地公开课演示顺序"),
        ["draw-strategy"] = new("draw-strategy", "抽取与公平", "抽取动效模式、公平加权轮换、保底覆盖与数字范围"),
        ["presentation"] = new("presentation", "结果展示", "主舞台排版字号、编号显示、悬浮结果卡与全屏动画"),
        ["voice-text"] = new("voice-text", "语音与文案", "双轨语音播报、提示音效与自定义趣味文案库"),
        ["quick-float"] = new("quick-float", "闪抽与悬浮窗", "批注栏长按滑轨闪抽、防误触冷却与独立迷你浮窗"),
        ["linkage"] = new("linkage", "联动设置", "按课表学科自动切换名册与课间防乱抽限制"),
        ["rosters"] = new("rosters", "成员名单", string.Empty, IsFullHeight: true),
        ["pools"] = new("pools", "抽奖名单", string.Empty, IsFullHeight: true),
        ["history-manage"] = new("history-manage", "历史记录管理", "历史留存天数、导出 CSV 报表与安全清空")
    };

    private static readonly SearchEntry[] SearchIndex =
    [
        new("basic", "简洁模式", "仅保留点名、历史记录与设置入口", ["简洁", "精简", "模式"]),
        new("basic", "控制面板位置", "切换点名按钮栏停靠在右下角或左下角", ["左右", "位置", "控制", "布局"]),
        new("basic", "主窗口置顶", "保持点名窗口位于普通桌面应用上方", ["置顶", "窗口"]),
        new("security", "本地教师口令", "保护名册编辑、清空历史与演示编排", ["密码", "口令", "安全", "锁"]),
        new("verification", "抽取验证与重演", "复核透明随机抽选凭证与结果摘要", ["验证", "校验", "证明", "公平", "重演"]),
        new("orchestration", "公开课演示编排", "三步确认解锁后按顺序演示抽选", ["编排", "公开课", "演示"]),
        new("draw-strategy", "抽取动画模式", "切换自动滚动揭晓、手动点击停止或无动画直出", ["动画", "滚动", "停止", "手感"]),
        new("draw-strategy", "公平加权与保底轮换", "首轮全员覆盖、最大领先差额与冷却轮数", ["公平", "权重", "不重复", "冷却", "算法"]),
        new("draw-strategy", "抽取数字范围", "设置随机数字模式的默认起止区间", ["数字", "随机数", "区间"]),
        new("presentation", "主舞台字号与样式", "调整姓名大字字号、编号显示、卡片样式、头像与标签", ["字号", "头像", "卡片", "标签", "编号"]),
        new("presentation", "悬浮结果卡与全屏动画", "设置闪抽悬浮卡位置、自动关闭与全屏滚动时长", ["悬浮", "全屏", "自动关闭", "岛条"]),
        new("voice-text", "语音播报与趣味文案", "开启点名朗读、语速调节与自定义播报模板", ["语音", "朗读", "播报", "文案", "音效"]),
        new("quick-float", "长按滑轨闪抽与迷你窗", "批注栏长按 1–6 人闪抽、防连点冷却与迷你悬浮窗", ["闪抽", "长按", "滑轨", "悬浮窗", "防误触"]),
        new("linkage", "课表联动与课间策略", "按当前学科自动切换名册，控制课间能否点名", ["课表", "学科", "课间", "联动", "ClassFabric"]),
        new("rosters", "成员名单", "增删成员、勾选存在状态、导入导出 CSV 与批量头像", ["名单", "名册", "学生", "成员", "导入", "请假", "头像", "旧名册"]),
        new("pools", "抽奖名单", "管理奖池、新增奖品、调整权重与一键补货", ["抽奖", "奖池", "奖品", "库存"]),
        new("history-manage", "历史记录管理", "调整保留天数、导出 CSV 报表或清空记录", ["历史", "导出", "清空", "保留"])
    ];

    private readonly Dictionary<string, FANavigationViewItem> _navItems = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FANavigationViewItem> _parentGroups = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<string> _backStack = new();

    private string _currentPageId = "basic";
    private string _selectedRosterId = "default";
    private string _rosterSearchKeyword = string.Empty;
    private string _selectedPoolId = "default";
    private int _orchestrationGateStep;
    private bool _orchestrationSessionUnlocked;

    private InkGlideSettings CurrentSettings => App.CurrentApp.SettingsService.Current;
    private FRandomStoreService Store => App.CurrentApp.FRandomStore;
    private FRandomCoordinatorService Coordinator => App.CurrentApp.FRandomCoordinator;
    private FRandomSecurityService Security => App.CurrentApp.FRandomSecurity;

    public FRandomSettingsWindow() : this("basic")
    {
    }

    public FRandomSettingsWindow(string? initialPageId)
    {
        InitializeComponent();
        TitleBar.ExtendsContentIntoTitleBar = true;
        TitleBar.Height = 48;

        TrySetWindowIcon();
        VersionBadgeText.Text = InkGlideBuildInfo.DisplayVersion;

        BackButton.Content = CreateIconText(FluentIcons.ArrowLeftRegular, 14);
        DrawerCloseButton.Content = CreateIconText(FluentIcons.DismissRegular, 14);
        SearchBoxIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        SearchBoxIcon.Text = FluentIcons.SearchRegular;
        MoreActionsButton.Content = CreateIconText(FluentIcons.MoreHorizontalRegular, 16);

        BuildNavigationTree();
        UpdateThemeToggleIcon();

        App.CurrentApp.ActualThemeVariantChanged += OnThemeChanged;
        Store.DataChanged += OnStoreDataChanged;
        Closed += async (_, _) =>
        {
            App.CurrentApp.ActualThemeVariantChanged -= OnThemeChanged;
            Store.DataChanged -= OnStoreDataChanged;
            DebugConsoleService.WriteLog(LogLevel.Information, "FRandomSettings", "FRandom 设置窗口已关闭。");
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        var startPage = !string.IsNullOrWhiteSpace(initialPageId) && PageCatalog.ContainsKey(initialPageId)
            ? initialPageId
            : "basic";
        NavigateToPage(startPage, recordHistory: false);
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
        if (!PageCatalog.ContainsKey(pageId))
        {
            pageId = "basic";
        }

        if (recordHistory && !string.Equals(_currentPageId, pageId, StringComparison.OrdinalIgnoreCase))
        {
            _backStack.Push(_currentPageId);
        }

        _currentPageId = pageId;
        SearchResultsOverlay.IsVisible = false;
        SettingsDrawerOverlay.IsVisible = false;

        if (_parentGroups.TryGetValue(_currentPageId, out var parentGroup))
        {
            parentGroup.IsExpanded = true;
        }

        if (_navItems.TryGetValue(_currentPageId, out var navItem))
        {
            NavView.SelectedItem = navItem;
        }

        var meta = PageCatalog[_currentPageId];
        DebugConsoleService.WriteLog(LogLevel.Information, "FRandomSettings", $"切换设置页：{meta.Title} ({_currentPageId})");

        RenderCurrentPage();
        ContentScrollViewer.Offset = Vector.Zero;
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

    private void OnThemeChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            UpdateThemeToggleIcon();
            RenderCurrentPage();
        });

    private void OnStoreDataChanged() =>
        Dispatcher.UIThread.Post(() =>
        {
            if (_currentPageId is "overview" or "verification" or "history-manage")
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
        _parentGroups.Clear();

        NavView.MenuItems.Add(CreateNavLeaf("overview", "概览", FluentIcons.HomeRegular));

        NavView.MenuItems.Add(CreateNavGroup("通用设置", FluentIcons.SettingsRegular,
        [
            CreateNavLeaf("basic", "基础", FluentIcons.OptionsRegular),
            CreateNavLeaf("security", "安全设置", FluentIcons.ShieldLockRegular),
            CreateNavLeaf("verification", "抽取验证", FluentIcons.ShieldCheckmarkRegular),
            CreateNavLeaf("orchestration", "演示编排", FluentIcons.LockClosedRegular)
        ]));

        NavView.MenuItems.Add(CreateNavGroup("个性化设置", FluentIcons.ColorRegular,
        [
            CreateNavLeaf("presentation", "结果展示", FluentIcons.SparkleRegular),
            CreateNavLeaf("quick-float", "闪抽与悬浮窗", FluentIcons.FlashRegular)
        ]));

        NavView.MenuItems.Add(CreateNavLeaf("linkage", "联动设置", FluentIcons.PlugConnectedRegular));

        NavView.MenuItems.Add(CreateNavGroup("名单管理", FluentIcons.PeopleRegular,
        [
            CreateNavLeaf("rosters", "成员名单", FluentIcons.PeopleRegular),
            CreateNavLeaf("pools", "抽奖名单", FluentIcons.GiftRegular)
        ]));

        NavView.MenuItems.Add(CreateNavGroup("抽取设置", FluentIcons.SparkleRegular,
        [
            CreateNavLeaf("draw-strategy", "抽取与公平", FluentIcons.GaugeRegular),
            CreateNavLeaf("voice-text", "语音与文案", FluentIcons.Speaker2Regular)
        ]));

        NavView.FooterMenuItems.Add(CreateNavLeaf("history-manage", "历史记录", FluentIcons.HistoryRegular));
    }

    private FANavigationViewItem CreateNavGroup(
        string title,
        string iconGlyph,
        IReadOnlyList<FANavigationViewItem> children)
    {
        var group = new FANavigationViewItem
        {
            Content = title,
            IconSource = CreateNavIconSource(iconGlyph),
            SelectsOnInvoked = false,
            IsExpanded = false
        };
        foreach (var child in children)
        {
            group.MenuItems.Add(child);
            if (child.Tag is string childId)
            {
                _parentGroups[childId] = group;
            }
        }
        return group;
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
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        ThemeToggleButton.Content = CreateIconText(
            isDark ? FluentIcons.WeatherSunnyRegular : FluentIcons.WeatherMoonRegular,
            15);
    }

    private void RenderCurrentPage()
    {
        var meta = PageCatalog.GetValueOrDefault(_currentPageId) ?? PageCatalog["basic"];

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
        PageTitleText.Text = meta.Title;
        PageSubtitleText.Text = meta.Subtitle;
        BuildPageBody(_currentPageId, PageBodyPanel);
    }

    private void SaveSetting(string key, Action<InkGlideSettings> mutate, bool rebuildPage = false)
    {
        var next = CurrentSettings.Clone();
        mutate(next);
        DebugConsoleService.WriteLog(LogLevel.Information, "Settings", $"保存 FRandom 设置：{key}");
        _ = App.CurrentApp.SettingsService.SaveAsync(next, [key]);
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

        var hits = SearchIndex
            .Where(entry =>
                entry.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                entry.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                entry.Keywords.Any(k => k.Contains(query, StringComparison.OrdinalIgnoreCase)))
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
                                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                                TextTrimming = TextTrimming.CharacterEllipsis
                            }
                        }
                    }
                };
                btn.Click += (_, _) =>
                {
                    SearchBox.Text = string.Empty;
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

    private IBrush ResolveBrush(string resourceKey, string fallbackHex)
    {
        if (Application.Current is { } app &&
            app.TryFindResource(resourceKey, ActualThemeVariant, out var value) &&
            value is IBrush brush)
        {
            return brush;
        }
        return new SolidColorBrush(Color.Parse(fallbackHex));
    }
}
