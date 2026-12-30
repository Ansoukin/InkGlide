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
using InkGlide.Desktop.Services;
using InkGlide.Desktop.Settings;
using InkGlide.Platforms.Windows;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop.Views;

public sealed partial class SettingsWindow : FAAppWindow
{
    public const string WindowId = "inkglide.settings";

    private readonly Dictionary<string, FANavigationViewItem> _navItemsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _telemetryTimer;

    private string _currentPageId = "overview";
    private int _currentSubTabIndex;
    private string _onlineChangelogStatus = "尚未拉取在线更新日志。点击「检查在线更新日志」实时获取。";
    private TextBlock? _perfLoadText;
    private TextBlock? _perfBadgeText;
    private TextBlock? _perfFpsText;
    private TextBlock? _perfSummaryText;

    private InkGlideSettings CurrentSettings => App.CurrentApp.SettingsService.Current;

    public SettingsWindow() : this(null)
    {
    }

    public SettingsWindow(string? initialPageId)
    {
        InitializeComponent();
        TitleBar.ExtendsContentIntoTitleBar = true;
        TitleBar.Height = 48;

        TrySetWindowIcon();
        VersionBadgeText.Text = InkGlideBuildInfo.DisplayVersion;

        SearchBoxIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        SearchBoxIcon.Text = FluentIcons.SearchRegular;

        MoreActionsButton.Content = new TextBlock
        {
            Text = FluentIcons.MoreHorizontalRegular,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

#if DEBUG
        MenuDebugDiag.IsVisible = true;
        MenuTestCrash.IsVisible = true;
        MenuTestHang.IsVisible = true;
#endif

        BuildHierarchicalNavigation();
        UpdateThemeToggleIcon();

        ActualThemeVariantChanged += OnWindowThemeVariantChanged;
        App.CurrentApp.ActualThemeVariantChanged += OnAppThemeVariantChanged;
        App.CurrentApp.FabricBus.ConnectionStateChanged += OnFabricBusConnectionStateChanged;
        App.CurrentApp.FabricBus.HostAppearanceChanged += OnHostAppearanceSynced;

        _telemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _telemetryTimer.Tick += (_, _) => RefreshPerformanceCardIfActive();
        _telemetryTimer.Start();
        Closed += async (_, _) =>
        {
            _telemetryTimer.Stop();
            ActualThemeVariantChanged -= OnWindowThemeVariantChanged;
            App.CurrentApp.ActualThemeVariantChanged -= OnAppThemeVariantChanged;
            App.CurrentApp.FabricBus.ConnectionStateChanged -= OnFabricBusConnectionStateChanged;
            App.CurrentApp.FabricBus.HostAppearanceChanged -= OnHostAppearanceSynced;
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        NavigateToPage(string.IsNullOrWhiteSpace(initialPageId) ? "overview" : initialPageId);
    }

    private void OnWindowThemeVariantChanged(object? sender, EventArgs e) => ScheduleThemeRefresh();

    private void OnAppThemeVariantChanged(object? sender, EventArgs e) => ScheduleThemeRefresh();

    private void OnHostAppearanceSynced(SuiteAppearanceSnapshot appearance) => ScheduleThemeRefresh();

    private void OnFabricBusConnectionStateChanged(SuiteClientConnectionState _)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_currentPageId is "window" or "overview")
            {
                RenderCurrentPage();
            }
        });
    }

    private bool _themeRefreshPending;

    private void ScheduleThemeRefresh()
    {
        if (_themeRefreshPending)
        {
            return;
        }

        _themeRefreshPending = true;
        // 延迟到本轮主题资源树传播完成后再重建动态卡片，避免读到切换前的旧画刷。
        Dispatcher.UIThread.Post(() =>
        {
            _themeRefreshPending = false;
            UpdateThemeToggleIcon();
            RenderCurrentPage();
        }, DispatcherPriority.Background);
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
                $"唤起 InkGlide 设置窗口（页面={_currentPageId}, 置顶={elevateAboveCanvas}, 从最小化还原={wasMinimized}）");
        }, DispatcherPriority.Loaded);
    }

    public void NavigateToPage(string pageId, int subTabIndex = 0)
    {
        string pageTitle;
        if (string.Equals(pageId, "overview", StringComparison.OrdinalIgnoreCase))
        {
            _currentPageId = "overview";
            _currentSubTabIndex = 0;
            pageTitle = "概览";
        }
        else
        {
            var page = SettingsNavigationCatalog.Pages
                .FirstOrDefault(p => string.Equals(p.Id, pageId, StringComparison.OrdinalIgnoreCase))
                ?? SettingsNavigationCatalog.Pages[0];
            _currentPageId = page.Id;
            _currentSubTabIndex = Math.Clamp(subTabIndex, 0, Math.Max(0, page.SubTabs.Length - 1));
            pageTitle = page.Title;
        }

        SearchResultsOverlay.IsVisible = false;

        if (_navItemsById.TryGetValue(_currentPageId, out var navItem))
        {
            NavView.SelectedItem = navItem;
        }

        DebugConsoleService.WriteLog(
            LogLevel.Information,
            "Navigation",
            $"InkGlide 设置切换页面：{pageTitle} ({_currentPageId}, 子页 {_currentSubTabIndex})");

        RenderCurrentPage();
        ContentScrollViewer.Offset = Vector.Zero;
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

    private void BuildHierarchicalNavigation()
    {
        NavView.MenuItems.Clear();
        NavView.FooterMenuItems.Clear();
        _navItemsById.Clear();

        // 顶部首页：概览
        var overviewItem = CreateNavLeaf("overview", "概览", FluentIcons.HomeRegular);
        NavView.MenuItems.Add(overviewItem);

        // 分组 1：通用设置
        var generalGroup = CreateNavGroup("通用设置", FluentIcons.SettingsRegular, expanded: true,
        [
            CreateNavLeaf("general", "常规", FluentIcons.OptionsRegular),
            CreateNavLeaf("hotkeys", "快捷键", FluentIcons.KeyboardRegular),
            CreateNavLeaf("performance", "性能", FluentIcons.GaugeRegular)
        ]);
        NavView.MenuItems.Add(generalGroup);

        // 分组 2：外观与交互
        var appearanceGroup = CreateNavGroup("个性化设置", FluentIcons.ColorRegular, expanded: true,
        [
            CreateNavLeaf("appearance", "外观与悬浮栏", FluentIcons.TargetRegular),
            CreateNavLeaf("window", "窗口与协同", FluentIcons.PlugConnectedRegular)
        ]);
        NavView.MenuItems.Add(appearanceGroup);

        // 分组 3：教学核心
        var teachingGroup = CreateNavGroup("教学工具", FluentIcons.PenRegular, expanded: true,
        [
            CreateNavLeaf("ink", "绘制与白板", FluentIcons.WhiteboardRegular),
            CreateNavLeaf("booth", "视频展台", FluentIcons.CameraRegular),
            CreateNavLeaf("ppt", "PPT 与放映", FluentIcons.SlideTextRegular),
            CreateNavLeaf("frandom", "课堂点名与计时", FluentIcons.PeopleRegular)
        ]);
        NavView.MenuItems.Add(teachingGroup);

        // 底部固定区：日志与配置、关于与更新
        NavView.FooterMenuItems.Add(CreateNavLeaf("logs", "日志与配置", FluentIcons.DocumentRegular));
        NavView.FooterMenuItems.Add(CreateNavLeaf("about", "关于 InkGlide", FluentIcons.InfoRegular));
    }

    private FANavigationViewItem CreateNavGroup(
        string title,
        string iconGlyph,
        bool expanded,
        IReadOnlyList<FANavigationViewItem> children)
    {
        var group = new FANavigationViewItem
        {
            Content = title,
            IconSource = CreateNavIconSource(iconGlyph),
            SelectsOnInvoked = false,
            IsExpanded = expanded
        };
        foreach (var child in children)
        {
            group.MenuItems.Add(child);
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
        _navItemsById[pageId] = item;
        return item;
    }

    private static FAFontIconSource CreateNavIconSource(string glyph) => new()
    {
        FontFamily = SuiteUiResources.FluentIconsFontFamily,
        Glyph = glyph
    };

    private void OnNavigationItemInvoked(object? sender, FANavigationViewItemInvokedEventArgs e)
    {
        if (e.InvokedItemContainer is FANavigationViewItem { Tag: string pageId })
        {
            NavigateToPage(pageId);
        }
    }

    private void UpdateThemeToggleIcon()
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        ThemeToggleButton.Content = new TextBlock
        {
            Text = isDark ? FluentIcons.WeatherSunnyRegular : FluentIcons.WeatherMoonRegular,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private void RenderCurrentPage()
    {
        _perfLoadText = null;
        _perfBadgeText = null;
        _perfFpsText = null;
        _perfSummaryText = null;

        PageBodyPanel.Children.Clear();
        SubTabBar.Children.Clear();
        RelatedLinksPanel.Children.Clear();

        if (_currentPageId == "overview")
        {
            PageTitleText.Text = "概览";
            PageSubtitleText.Text = "课堂点名汇总、课表联机状态与设备渲染健康一览";
            SubTabBarBorder.IsVisible = false;
            RelatedSectionPanel.IsVisible = false;
            BuildOverviewPage(PageBodyPanel);
            return;
        }

        var page = SettingsNavigationCatalog.Pages.First(p => p.Id == _currentPageId);
        PageTitleText.Text = page.Title;
        PageSubtitleText.Text = page.Subtitle;

        // 顶部下划线子分页条
        SubTabBarBorder.IsVisible = page.SubTabs.Length > 1;
        for (var i = 0; i < page.SubTabs.Length; i++)
        {
            var idx = i;
            var isSelected = idx == _currentSubTabIndex;
            var underline = new Border
            {
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                Margin = new Thickness(8, 4, 8, 0),
                Background = isSelected
                    ? ResolveBrush("AccentFillColorDefaultBrush", "#FF0078D4")
                    : Brushes.Transparent
            };

            var tabBtn = new Button
            {
                Padding = new Thickness(12, 6, 12, 2),
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = new StackPanel
                {
                    Spacing = 0,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = page.SubTabs[i],
                            FontSize = 13.5,
                            FontWeight = isSelected ? FontWeight.SemiBold : FontWeight.Normal,
                            Opacity = isSelected ? 1.0 : 0.72
                        },
                        underline
                    }
                }
            };
            tabBtn.Click += (_, _) =>
            {
                _currentSubTabIndex = idx;
                RenderCurrentPage();
            };
            SubTabBar.Children.Add(tabBtn);
        }

        BuildPageBody(page.Id, _currentSubTabIndex, PageBodyPanel);

        // 页底相关设置快速跳转
        RelatedSectionPanel.IsVisible = page.RelatedPageIds.Length > 0;
        foreach (var relatedId in page.RelatedPageIds)
        {
            var target = SettingsNavigationCatalog.Pages.FirstOrDefault(p => p.Id == relatedId);
            if (target is null) continue;

            var linkBtn = new Button
            {
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(12, 6),
                CornerRadius = new CornerRadius(6),
                Content = CreateIconLabel(target.IconGlyph, target.Title)
            };
            var captured = target.Id;
            linkBtn.Click += (_, _) => NavigateToPage(captured);
            RelatedLinksPanel.Children.Add(linkBtn);
        }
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

    private static StackPanel CreateIconLabel(string glyph, string text) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 8,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            new TextBlock
            {
                Text = glyph,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center
            },
            new TextBlock
            {
                Text = text,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center
            }
        }
    };

    private ThemeVariant ResolveEffectiveThemeVariant()
    {
        if (ActualThemeVariant != ThemeVariant.Default)
        {
            return ActualThemeVariant;
        }

        if (App.CurrentApp.ActualThemeVariant != ThemeVariant.Default)
        {
            return App.CurrentApp.ActualThemeVariant;
        }

        return ThemeVariant.Light;
    }

    private IBrush ResolveBrush(string resourceKey, string fallbackHex)
    {
        var theme = ResolveEffectiveThemeVariant();
        if (Resources.TryGetResource(resourceKey, theme, out var ownObj) && ownObj is IBrush ownBrush)
        {
            return ownBrush;
        }

        if (App.CurrentApp.TryFindResource(resourceKey, theme, out var obj) && obj is IBrush brush)
        {
            return brush;
        }

        if (theme == ThemeVariant.Dark)
        {
            return resourceKey switch
            {
                "TextFillColorSecondaryBrush" => new SolidColorBrush(Color.Parse("#C5FFFFFF")),
                "TextFillColorTertiaryBrush" => new SolidColorBrush(Color.Parse("#8BFFFFFF")),
                "AccentTextFillColorPrimaryBrush" => new SolidColorBrush(Color.Parse("#FF60CDFF")),
                "AccentFillColorDefaultBrush" => new SolidColorBrush(Color.Parse("#FF60CDFF")),
                "CardStrokeColorDefaultBrush" => new SolidColorBrush(Color.Parse("#19FFFFFF")),
                "SubtleFillColorSecondaryBrush" => new SolidColorBrush(Color.Parse("#12FFFFFF")),
                _ => new SolidColorBrush(Color.Parse(fallbackHex))
            };
        }

        return new SolidColorBrush(Color.Parse(fallbackHex));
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
                FontSize = 13,
                Opacity = 0.7,
                Margin = new Thickness(10, 8)
            });
        }
        else
        {
            foreach (var hit in hits)
            {
                var targetPage = SettingsNavigationCatalog.Pages.FirstOrDefault(p => p.Id == hit.PageId);
                var pageTitle = targetPage?.Title ?? hit.PageId;
                var subTabTitle = targetPage is not null && hit.SubTabIndex >= 0 && hit.SubTabIndex < targetPage.SubTabs.Length
                    ? $" › {targetPage.SubTabs[hit.SubTabIndex]}"
                    : string.Empty;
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
                            new TextBlock { Text = hit.Title, FontSize = 13.5, FontWeight = FontWeight.Medium },
                            new TextBlock
                            {
                                Text = $"{pageTitle}{subTabTitle} · {hit.Description}",
                                FontSize = 11.5,
                                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                                TextWrapping = TextWrapping.Wrap
                            }
                        }
                    }
                };
                var captured = hit;
                btn.Click += (_, _) =>
                {
                    GlobalSearchBox.Text = string.Empty;
                    NavigateToPage(captured.PageId, captured.SubTabIndex);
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

    private void OnDebugDiagClick(object? sender, RoutedEventArgs e) => NavigateToPage("logs", 0);

    private void OnTestCrashClick(object? sender, RoutedEventArgs e) =>
        throw new InvalidOperationException("调试菜单手动触发的崩溃弹窗自检异常。");

    private void OnTestHangClick(object? sender, RoutedEventArgs e) =>
        Thread.Sleep(10000);

    private void OnRestartAppClick(object? sender, RoutedEventArgs e) => App.CurrentApp.RestartApplication();
    private void OnExitAppClick(object? sender, RoutedEventArgs e) => App.CurrentApp.ShutdownApplication();
}
