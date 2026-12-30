using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Controls;
using InkGlide.Core.Models;
using InkGlide.Core.Suite;
using InkGlide.Desktop.Controls;
using InkGlide.FRandom.Migration;
using InkGlide.Ink.Performance;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 设置中心各功能页的内容构建逻辑：采用清晰的分组标题与统一卡片规范，面向日常课堂使用场景组织文案与交互。
/// </summary>
public sealed partial class SettingsWindow
{
    private static readonly HttpClient OnlineChangelogHttp = new() { Timeout = TimeSpan.FromSeconds(6) };

    private void BuildOverviewPage(StackPanel host)
    {
        var store = App.CurrentApp.FRandomStore;
        var rosters = store.Rosters;
        var activeRoster = store.GetActiveRoster();
        var history = store.History;
        var totalPickedPeople = history.Sum(h => h.Items.Count);
        var bus = App.CurrentApp.FabricBus;
        var ppt = App.CurrentApp.PptCoordinator.CurrentState;
        var perf = App.CurrentApp.PerformanceTelemetry.GetSnapshot(CurrentSettings.PerformanceCanvasFps);

        // 概览大卡片 1：课堂点名汇总
        var openFRandomBtn = new Button { Content = "打开课堂点名", Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(6) };
        openFRandomBtn.Click += (_, _) => App.CurrentApp.ShowFRandomWindow("rollcall");
        host.Children.Add(CreateOverviewMetricCard(
            iconGlyph: FluentIcons.PeopleRegular,
            title: "课堂点名与抽选",
            cornerLabel: "累计统计",
            metrics:
            [
                ("班级名册", $"{rosters.Count} 份"),
                ("抽选次数", $"{history.Count} 次"),
                ("累计点名", $"{totalPickedPeople} 人次")
            ],
            footerText: activeRoster.Students.Count > 0
                ? $"当前名册：{activeRoster.Name}（在册 {activeRoster.Students.Count} 人）"
                : "尚未导入班级名单，可在点名窗口或「课堂点名与计时」页快速粘贴导入",
            footerAction: openFRandomBtn));

        // 概览大卡片 2：协同与课堂状态
        var openAppearanceBtn = new Button { Content = "外观与批注栏", Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(6) };
        openAppearanceBtn.Click += (_, _) => NavigateToPage("appearance", 0);
        host.Children.Add(CreateOverviewMetricCard(
            iconGlyph: FluentIcons.PlugConnectedRegular,
            title: "课堂协同与主栏",
            cornerLabel: bus.IsConnected ? "已联机" : "单机运行",
            metrics:
            [
                ("课表联机", bus.IsConnected ? "已连接" : "独立模式"),
                ("幻灯片放映", ppt.IsActive ? $"第 {ppt.CurrentPosition}/{ppt.TotalSlides} 页" : "未放映"),
                ("桌面主栏", CurrentSettings.ToolbarMode == ToolbarMode.RadialBall ? "环形悬浮球" : "经典条状栏")
            ],
            footerText: bus.IsConnected
                ? $"已实时同步 ClassFabric 外观与课表 · 存储模式：{App.CurrentApp.Paths.GetStorageModeDisplayName()}"
                : $"单机独立运行中 · 存储模式：{App.CurrentApp.Paths.GetStorageModeDisplayName()}",
            footerAction: openAppearanceBtn));

        // 概览大卡片 3：画布渲染健康
        var openPerfBtn = new Button { Content = "查看性能详情", Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(6) };
        openPerfBtn.Click += (_, _) => NavigateToPage("performance", 0);
        host.Children.Add(CreateOverviewMetricCard(
            iconGlyph: FluentIcons.GaugeRegular,
            title: "画布渲染健康",
            cornerLabel: perf.HealthBadgeText,
            metrics:
            [
                ("平均负载", $"{perf.LoadPercent}%"),
                ("当前帧率", $"{perf.AverageRenderFps:0} FPS"),
                ("屏幕刷新率", $"{perf.MonitorRefreshRateHz} Hz")
            ],
            footerText: perf.SummaryText,
            footerAction: openPerfBtn));
    }

    private Border CreateOverviewMetricCard(
        string iconGlyph,
        string title,
        string cornerLabel,
        (string Label, string Value)[] metrics,
        string footerText,
        Button? footerAction = null)
    {
        var titleLeft = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = iconGlyph,
                    FontFamily = SuiteUiResources.FluentIconsFontFamily,
                    FontSize = 18,
                    Foreground = ResolveBrush("AccentTextFillColorPrimaryBrush", "#FF0078D4"),
                    VerticalAlignment = VerticalAlignment.Center
                },
                new TextBlock { Text = title, FontSize = 16.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }
            }
        };

        var headerGrid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
        headerGrid.Children.Add(titleLeft);
        headerGrid.Children.Add(SetCol(new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 3),
            Background = ResolveBrush("SubtleFillColorSecondaryBrush", "#16888888"),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = cornerLabel,
                FontSize = 11.5,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280")
            }
        }, 1));

        var metricsGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse(string.Join(",", Enumerable.Repeat("*", metrics.Length))),
            Margin = new Thickness(0, 14, 0, 14)
        };

        for (var i = 0; i < metrics.Length; i++)
        {
            var colStack = new StackPanel
            {
                Spacing = 5,
                Margin = new Thickness(i == 0 ? 0 : 18, 0, 12, 0),
                Children =
                {
                    new TextBlock
                    {
                        Text = metrics[i].Label,
                        FontSize = 12,
                        Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280")
                    },
                    new TextBlock
                    {
                        Text = metrics[i].Value,
                        FontSize = 22,
                        FontWeight = FontWeight.Bold
                    }
                }
            };

            var cell = new Border
            {
                BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0),
                BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#22000000"),
                Child = colStack
            };
            Grid.SetColumn(cell, i);
            metricsGrid.Children.Add(cell);
        }

        var footerGrid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
        footerGrid.Children.Add(new TextBlock
        {
            Text = footerText,
            FontSize = 12.5,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 12, 0)
        });
        if (footerAction is not null)
        {
            footerGrid.Children.Add(SetCol(footerAction, 1));
        }

        return new Border
        {
            Classes = { "settings-card" },
            Padding = new Thickness(20, 16),
            Margin = new Thickness(0, 0, 0, 4),
            Child = new StackPanel
            {
                Spacing = 4,
                Children = { headerGrid, metricsGrid, footerGrid }
            }
        };
    }

    private void BuildPageBody(string pageId, int subTab, StackPanel host)
    {
        switch (pageId)
        {
            case "general":
                BuildGeneralPage(subTab, host);
                break;
            case "appearance":
                BuildAppearancePage(subTab, host);
                break;
            case "ink":
                BuildInkPage(subTab, host);
                break;
            case "booth":
                BuildBoothPage(subTab, host);
                break;
            case "ppt":
                BuildPptPage(host);
                break;
            case "frandom":
                BuildFRandomPage(subTab, host);
                break;
            case "window":
                BuildWindowPage(subTab, host);
                break;
            case "hotkeys":
                BuildHotkeysPage(host);
                break;
            case "performance":
                BuildPerformancePage(host);
                break;
            case "logs":
                BuildLogsPage(subTab, host);
                break;
            case "about":
                BuildAboutPage(host);
                break;
        }
    }

    // 常规

    private void BuildGeneralPage(int subTab, StackPanel host)
    {
        var s = CurrentSettings;
        if (subTab == 0)
        {
            host.Children.Add(CreateSectionHeader("语言与启动", isFirst: true));

            host.Children.Add(CreateSelectCard("界面语言",
                "选择软件显示语言，接入课表端时可自动保持一致。",
                [("zh-Hans", "简体中文")], s.LanguageCode,
                val => SaveSetting("general.languageCode", m => m.LanguageCode = val)));

            host.Children.Add(CreateToggleCard("跟随 ClassFabric 语言设置",
                "联机时自动同步课表端的语言切换，无需重启软件。",
                s.FollowHostLanguage, v => SaveSetting("general.followHostLanguage", m => m.FollowHostLanguage = v)));

            host.Children.Add(CreateSelectCard("启动方式",
                "决定开机后是否自动启动，或交由 ClassFabric 统一拉起。",
                [
                    (nameof(AutoStartMode.FollowHostOrSelf), "随课表联机或系统自启（推荐）"),
                    (nameof(AutoStartMode.FollowHost), "仅由 ClassFabric 启动"),
                    (nameof(AutoStartMode.SelfAutoStart), "仅随系统开机自启"),
                    (nameof(AutoStartMode.Disabled), "手动启动")
                ],
                s.AutoStartMode.ToString(),
                val => SaveSetting("general.autoStartMode", m => m.AutoStartMode = Enum.Parse<AutoStartMode>(val))));

            host.Children.Add(CreateSelectCard("启动后的初始形态",
                "下次启动软件时按此状态呈现。",
                [
                    (nameof(StartupVisualState.Folded), "收拢为桌面手柄（推荐）"),
                    (nameof(StartupVisualState.Expanded), "直接展开批注栏"),
                    (nameof(StartupVisualState.TrayOnly), "仅驻留系统托盘")
                ],
                s.StartupState.ToString(),
                val => SaveSetting("general.startupState", m => m.StartupState = Enum.Parse<StartupVisualState>(val))));

            host.Children.Add(CreateSectionHeader("后台更新与课堂保护", "确保更新过程不打断授课，不丢失未保存板书"));

            host.Children.Add(CreateToggleCard("课间静默后台更新",
                "有新版本时在后台下载并于空闲时段安静完成安装，不弹出打扰窗口。",
                s.SilentBackgroundUpdate, v => SaveSetting("general.silentBackgroundUpdate", m => m.SilentBackgroundUpdate = v)));

            host.Children.Add(CreateToggleCard("上课期间禁止安装与重启",
                "授课时段仅允许预下载更新包，绝不自动安装或重启软件。",
                s.ForbidUpdateInstallInClass, v => SaveSetting("general.forbidUpdateInstallInClass", m => m.ForbidUpdateInstallInClass = v)));

            host.Children.Add(CreateToggleCard("更新前自动保留未保存板书",
                "重启更新前自动暂存当前板书，重新打开后自动恢复现场。",
                s.LosslessInkHotUpdate, v => SaveSetting("general.losslessInkHotUpdate", m => m.LosslessInkHotUpdate = v)));
        }
        else if (subTab == 1)
        {
            host.Children.Add(CreateSectionHeader("教师安全锁", "防止课间误触退出软件、清空记录或篡改班级名册", isFirst: true));

            host.Children.Add(CreateSelectCard("身份验证方式",
                "执行受保护操作时优先使用的验证途径。",
                [
                    (nameof(SecurityAuthProvider.AutoHostOrLocal), "优先课表端教师认证，离线用本地口令（推荐）"),
                    (nameof(SecurityAuthProvider.HostAuthVerify), "仅使用 ClassFabric 教师认证"),
                    (nameof(SecurityAuthProvider.LocalPassword), "仅使用本地口令"),
                    (nameof(SecurityAuthProvider.Disabled), "关闭安全锁")
                ],
                s.SecurityAuthProvider.ToString(),
                val => SaveSetting("security.authProvider", m => m.SecurityAuthProvider = Enum.Parse<SecurityAuthProvider>(val))));

            var scopeWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            (SecurityProtectScope Flag, string Label)[] scopeItems =
            [
                (SecurityProtectScope.ExitApp, "退出软件"),
                (SecurityProtectScope.OpenSettings, "打开设置"),
                (SecurityProtectScope.ResetConfig, "恢复默认设置"),
                (SecurityProtectScope.ModifyRoster, "修改班级名册"),
                (SecurityProtectScope.ClearHistory, "清空抽选历史"),
                (SecurityProtectScope.Orchestration, "编辑演示编排")
            ];
            foreach (var item in scopeItems)
            {
                var captured = item.Flag;
                var cb = new CheckBox
                {
                    Content = item.Label,
                    IsChecked = s.SecurityProtectScope.HasFlag(captured),
                    Margin = new Thickness(0, 0, 16, 6)
                };
                cb.IsCheckedChanged += (_, _) => SaveSetting("security.protectScope", m =>
                {
                    if (cb.IsChecked == true) m.SecurityProtectScope |= captured;
                    else m.SecurityProtectScope &= ~captured;
                });
                scopeWrap.Children.Add(cb);
            }

            var pwdBox = new TextBox
            {
                Width = 220,
                PasswordChar = '•',
                PlaceholderText = App.CurrentApp.FRandomSecurity.HasLocalPasswordConfigured()
                    ? "输入新口令覆盖（留空可清除）"
                    : "设置本地教师口令"
            };
            var pwdStatus = new TextBlock
            {
                FontSize = 12,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var pwdSaveBtn = new Button { Content = "保存口令", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
            pwdSaveBtn.Click += async (_, _) =>
            {
                await App.CurrentApp.FRandomSecurity.SetLocalPasswordAsync(pwdBox.Text ?? string.Empty);
                pwdStatus.Text = string.IsNullOrWhiteSpace(pwdBox.Text) ? "已清除本地保护口令。" : "本地保护口令已更新。";
                pwdBox.Text = string.Empty;
            };

            host.Children.Add(new Border
            {
                Classes = { "settings-card" },
                Child = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = "需要验证的操作范围", FontWeight = FontWeight.SemiBold, FontSize = 13.5 },
                        scopeWrap,
                        new Separator { Margin = new Thickness(0, 2) },
                        new TextBlock { Text = "本地教师口令", FontWeight = FontWeight.SemiBold, FontSize = 13.5 },
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { pwdBox, pwdSaveBtn, pwdStatus } }
                    }
                }
            });
        }
        else
        {
            host.Children.Add(CreateSectionHeader("系统托盘与角落状态灯", isFirst: true));

            host.Children.Add(CreateToggleCard("在任务栏托盘显示图标",
                "便于随时右键打开白板、展台、点名或设置窗口。",
                s.ShowTrayIcon, v => SaveSetting("general.showTrayIcon", m => m.ShowTrayIcon = v)));

            host.Children.Add(CreateToggleCard("关闭主窗时最小化至托盘",
                "避免误点关闭按钮导致桌面批注栏一并退出。",
                s.CloseToTray, v => SaveSetting("general.closeToTray", m => m.CloseToTray = v)));

            host.Children.Add(CreateToggleCard("主栏角落显示微型状态指示点",
                "以极低调的小圆点提示课表联机与放映联动状态。",
                s.StatusIndicatorEnabled, v => SaveSetting("general.statusIndicator.enabled", m => m.StatusIndicatorEnabled = v, rebuildPage: true)));

            if (s.StatusIndicatorEnabled)
            {
                host.Children.Add(CreateToggleCard("显示课表联机状态点",
                    "绿点表示已连接 ClassFabric，灰点表示独立运行。",
                    s.StatusIndicatorShowFabricBus, v => SaveSetting("general.statusIndicator.showFabricBus", m => m.StatusIndicatorShowFabricBus = v)));

                host.Children.Add(CreateToggleCard("显示幻灯片放映状态点",
                    "检测到全屏放映时亮起柔和提示。",
                    s.StatusIndicatorShowPpt, v => SaveSetting("general.statusIndicator.showPpt", m => m.StatusIndicatorShowPpt = v)));

                host.Children.Add(CreateToggleCard("显示增强置顶状态点",
                    "仅在开启实验性增强置顶模式后显示。",
                    s.StatusIndicatorShowSuperTop, v => SaveSetting("general.statusIndicator.showSuperTop", m => m.StatusIndicatorShowSuperTop = v)));
            }

            host.Children.Add(CreateSectionHeader("一键创建桌面快捷方式", "直接从桌面图标一步打开常用教学界面"));

            host.Children.Add(CreateShortcutActionCard("InkGlide", "", "打开桌面批注主程序"));
            host.Children.Add(CreateShortcutActionCard("InkGlide 自由白板", "--whiteboard", "一步进入全屏多页自由白板"));
            host.Children.Add(CreateShortcutActionCard("InkGlide 视频展台", "--booth", "直接打开实物视频展台，退出直回桌面"));
            host.Children.Add(CreateShortcutActionCard("InkGlide 课堂点名", "--rollcall-only", "直接启动课堂点名与计时窗口"));
        }
    }

    // 外观与悬浮栏

    private void BuildAppearancePage(int subTab, StackPanel host)
    {
        var s = CurrentSettings;
        if (subTab == 0)
        {
            host.Children.Add(CreateSectionHeader("桌面主栏形态与尺寸", isFirst: true));

            host.Children.Add(CreateSelectCard("主栏交互形态",
                "在经典条状批注栏与环形悬浮球之间随时切换，立即生效。",
                [
                    (nameof(ToolbarMode.ClassicBar), "经典条状批注栏（默认）"),
                    (nameof(ToolbarMode.RadialBall), "环形悬浮球")
                ],
                s.ToolbarMode.ToString(),
                val => SaveSetting("appearance.toolbarMode", m => m.ToolbarMode = Enum.Parse<ToolbarMode>(val), rebuildPage: true)));

            host.Children.Add(CreateSliderCard("主栏缩放比例",
                "根据教室大屏尺寸调节按钮与图标大小。",
                0.75, 1.80, 0.05, s.ToolbarScale, "0.00×",
                v => SaveSetting("appearance.toolbarScale", m => m.ToolbarScale = v)));

            host.Children.Add(CreateSliderCard("主栏不透明度",
                "调节批注栏与展开菜单的透底清晰度。",
                0.50, 1.00, 0.02, s.ToolbarOpacity, "P0",
                v => SaveSetting("appearance.toolbarOpacity", m => m.ToolbarOpacity = v)));

            var openLayoutEditorBtn = new Button { Content = "编辑批注栏按钮", Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(6) };
            openLayoutEditorBtn.Click += (_, _) => NavigateToPage("appearance", 1);
            host.Children.Add(CreateActionCard("自定义条状批注栏按钮",
                $"当前方案「{s.ToolbarActiveProfile}」（共 {s.ToolbarVisibleTools.Count(id => !string.Equals(id, "separator", StringComparison.OrdinalIgnoreCase))} 个按钮），支持拖拽排序与多方案管理。",
                openLayoutEditorBtn));

            host.Children.Add(CreateSectionHeader("收纳、呼出与退出按钮位置"));

            host.Children.Add(CreateSelectCard("条状栏收拢后的外观",
                "推荐使用高对比清晰胶囊柄，讲课时一眼即可找到并重新展开。",
                [
                    (nameof(ToolbarFoldStyle.ClearCapsule), "清晰胶囊柄（默认 · 易寻找）"),
                    (nameof(ToolbarFoldStyle.DualSideEdge), "左右双侧贴边手柄"),
                    (nameof(ToolbarFoldStyle.EdgeMinimal), "极简隐藏边条")
                ],
                s.FoldStyle.ToString(),
                val => SaveSetting("appearance.foldStyle", m => m.FoldStyle = Enum.Parse<ToolbarFoldStyle>(val))));

            host.Children.Add(CreateToggleCard("从屏幕边缘向内轻滑唤出",
                "收拢批注栏后，在屏幕边缘向内轻滑即可立刻唤出。",
                s.EdgeSwipeWakeEnabled, v => SaveSetting("appearance.edgeSwipeWakeEnabled", m => m.EdgeSwipeWakeEnabled = v)));

            host.Children.Add(CreateSelectCard("条状栏默认停靠位置",
                "下次启动时停靠在屏幕的默认区域。",
                [
                    (nameof(ToolbarPlacement.BottomCenter), "屏幕底部居中（默认）"),
                    (nameof(ToolbarPlacement.BottomLeft), "屏幕左下角"),
                    (nameof(ToolbarPlacement.BottomRight), "屏幕右下角"),
                    (nameof(ToolbarPlacement.FloatingFree), "记住上次拖动位置")
                ],
                s.StartupPlacement.ToString(),
                val => SaveSetting("appearance.startupPlacement", m => m.StartupPlacement = Enum.Parse<ToolbarPlacement>(val))));

            host.Children.Add(CreateSelectCard("白板与展台的退出按钮位置",
                "兼顾习惯从左下角退出和从底部中间退出的不同老师。",
                [
                    (nameof(ExitButtonLayout.BothBottomLeftAndCenter), "左下角与底部居中同时显示（默认）"),
                    (nameof(ExitButtonLayout.CenterOnly), "仅底部居中"),
                    (nameof(ExitButtonLayout.BottomLeftOnly), "仅左下角")
                ],
                s.ExitButtonLayout.ToString(),
                val => SaveSetting("appearance.exitButtonLayout", m => m.ExitButtonLayout = Enum.Parse<ExitButtonLayout>(val))));

            host.Children.Add(CreateSectionHeader("环形悬浮球与外圈工具盘",
                s.ToolbarMode == ToolbarMode.RadialBall ? "当前已启用环形悬浮球，所有参数实时生效" : "可提前定制外圈 6–8 个快捷工具，切换至环形悬浮球后立即可用"));

            if (s.ToolbarMode == ToolbarMode.RadialBall)
            {
                host.Children.Add(CreateSliderCard("悬浮球直径",
                    "教室触控大屏推荐 56–68 像素。",
                    44, 80, 2, s.RadialBallSizeDip, "0 px",
                    v => SaveSetting("appearance.radial.ballSizeDip", m => m.RadialBallSizeDip = (int)Math.Round(v))));

                host.Children.Add(CreateSliderCard("外圈工具盘展开半径",
                    "调节外圈功能按钮距离中心圆球的展开宽度。",
                    84, 148, 2, s.RadialRingRadiusDip, "0 px",
                    v => SaveSetting("appearance.radial.ringRadiusDip", m => m.RadialRingRadiusDip = (int)Math.Round(v))));

                host.Children.Add(CreateSliderCard("闲置时的淡化不透明度",
                    "未操作时自动半透明减少遮挡，触碰即刻清晰。",
                    0.35, 1.00, 0.05, s.RadialIdleOpacity, "P0",
                    v => SaveSetting("appearance.radial.idleOpacity", m => m.RadialIdleOpacity = v)));

                host.Children.Add(CreateSelectCard("拖动松手后的停靠方式",
                    "默认自由停靠，拖动到哪就停在哪。",
                    [
                        (nameof(RadialEdgeSnapMode.Free), "自由停靠（推荐）"),
                        (nameof(RadialEdgeSnapMode.SnapFull), "拖近屏边时贴边吸附"),
                        (nameof(RadialEdgeSnapMode.SnapHalfPeek), "拖近屏边时半藏露半圆")
                    ],
                    s.RadialEdgeSnapMode.ToString(),
                    val => SaveSetting("appearance.radial.edgeSnapMode", m => m.RadialEdgeSnapMode = Enum.Parse<RadialEdgeSnapMode>(val))));

                host.Children.Add(CreateSelectCard("贴近屏幕边缘时的展开方式",
                    "保证靠边展开时每个外圈按钮都完整留在屏幕内。",
                    [
                        (nameof(RadialEdgeExpandPolicy.ShiftInsideFullRing), "向屏内微移并保持完整圆盘（推荐）"),
                        (nameof(RadialEdgeExpandPolicy.HalfFanArc), "沿屏边呈半圆扇形展开")
                    ],
                    s.RadialEdgeExpandPolicy.ToString(),
                    val => SaveSetting("appearance.radial.edgeExpandPolicy", m => m.RadialEdgeExpandPolicy = Enum.Parse<RadialEdgeExpandPolicy>(val))));

                host.Children.Add(CreateToggleCard("点击外圈工具后自动收拢",
                    "选完画笔或橡皮后立即收起外圈，不遮挡课件。",
                    s.RadialAutoCollapseOnAction, v => SaveSetting("appearance.radial.autoCollapseOnAction", m => m.RadialAutoCollapseOnAction = v)));

                host.Children.Add(CreateToggleCard("落笔书写时自动收起展开的菜单",
                    "在屏幕上开始写字的瞬间自动合上工具盘。",
                    s.AutoCollapseOnDraw != ToolbarAutoCollapseMode.Off,
                    v => SaveSetting("window.autoCollapse.onDraw", m => m.AutoCollapseOnDraw = v ? ToolbarAutoCollapseMode.Always : ToolbarAutoCollapseMode.Off)));

                host.Children.Add(CreateToggleCard("幻灯片放映时保持环形悬浮球",
                    "关闭后将在放映幻灯片时自动切回底部条状批注栏。",
                    s.RadialKeepInPptSlideshow, v => SaveSetting("appearance.radial.keepInPptSlideshow", m => m.RadialKeepInPptSlideshow = v)));
            }

            var wheelEditor = new RadialSlotWheelEditor();
            wheelEditor.LoadSlots(s.RadialSlots);
            wheelEditor.SlotsChanged += updatedSlots =>
                SaveSetting("appearance.radial.slots", m => m.RadialSlots = [.. updatedSlots]);
            host.Children.Add(wheelEditor);
        }
        else if (subTab == 1)
        {
            var layoutEditor = new ToolbarLayoutEditor();
            layoutEditor.LoadState(s.ToolbarActiveProfile, s.ToolbarProfiles, s.ToolbarVisibleTools);
            layoutEditor.LayoutCommitted += (activeProfile, profiles, items) =>
            {
                SaveSetting("appearance.toolbarVisibleTools", m =>
                {
                    m.ToolbarActiveProfile = activeProfile;
                    m.ToolbarProfiles = profiles;
                    m.ToolbarVisibleTools = items;
                });
            };
            host.Children.Add(layoutEditor);
        }
        else
        {
            host.Children.Add(CreateSectionHeader("应用主题与动效", isFirst: true));

            host.Children.Add(CreateToggleCard("跟随 ClassFabric 主题与强调色",
                "联机时自动同步浅色/深色外观与系统强调色。",
                s.FollowHostTheme, v => SaveSetting("appearance.followHostTheme", m => m.FollowHostTheme = v)));

            host.Children.Add(CreateSelectCard("浅色与深色模式",
                "未跟随课表端时使用的独立主题模式。",
                [
                    (nameof(AppThemeMode.FollowSystem), "跟随 Windows 系统"),
                    (nameof(AppThemeMode.Light), "浅色模式"),
                    (nameof(AppThemeMode.Dark), "深色模式")
                ],
                s.ThemeMode.ToString(),
                val => SaveSetting("appearance.themeMode", m => m.ThemeMode = Enum.Parse<AppThemeMode>(val))));

            host.Children.Add(CreateSelectCard("窗口背景材质",
                "控制设置中心与工具窗的背景透光风格。",
                [
                    (nameof(WindowBackdropStyle.Mica), "柔和云母 Mica（推荐）"),
                    (nameof(WindowBackdropStyle.Acrylic), "毛玻璃亚克力"),
                    (nameof(WindowBackdropStyle.Solid), "纯色实底")
                ],
                s.BackdropStyle.ToString(),
                val => SaveSetting("appearance.backdropStyle", m => m.BackdropStyle = Enum.Parse<WindowBackdropStyle>(val))));

            host.Children.Add(CreateToggleCard("启用过渡与回弹动画",
                "在性能较弱的老旧教学一体机上关闭可进一步减轻负载。",
                s.AnimationsEnabled, v => SaveSetting("appearance.animationsEnabled", m => m.AnimationsEnabled = v)));

            host.Children.Add(CreateSectionHeader("自由白板默认外观", "新建或首次打开白板时的默认画布样式"));

            host.Children.Add(CreateSelectCard("默认底板颜色",
                "经典护眼墨绿黑板适合长时间板书讲解。",
                [
                    (nameof(WhiteboardBackgroundPreset.ClassicChalkGreen), "经典护眼墨绿黑板（推荐）"),
                    (nameof(WhiteboardBackgroundPreset.PureWhite), "纯净白板"),
                    (nameof(WhiteboardBackgroundPreset.WarmEyeCare), "暖色护眼纸张"),
                    (nameof(WhiteboardBackgroundPreset.DeepDark), "深邃暗夜板")
                ],
                s.WhiteboardDefaultBg.ToString(),
                val => SaveSetting("appearance.whiteboardDefaultBg", m => m.WhiteboardDefaultBg = Enum.Parse<WhiteboardBackgroundPreset>(val))));

            host.Children.Add(CreateSelectCard("默认学科底纹",
                "新建白板页时自动铺设的辅助格线。",
                [
                    (nameof(WhiteboardGridPreset.None), "空白无底纹"),
                    (nameof(WhiteboardGridPreset.Dots), "点阵"),
                    (nameof(WhiteboardGridPreset.Grid), "数学方格"),
                    (nameof(WhiteboardGridPreset.EnglishFourLine), "英语四线三格"),
                    (nameof(WhiteboardGridPreset.TianZiGe), "语文田字格")
                ],
                s.WhiteboardDefaultGrid.ToString(),
                val => SaveSetting("appearance.whiteboardDefaultGrid", m => m.WhiteboardDefaultGrid = Enum.Parse<WhiteboardGridPreset>(val))));

            host.Children.Add(CreateToggleCard("白板左上角显示时间与日期",
                "默认隐藏保持极简黑板；开启后以柔和半透明文字显示当前时间。",
                s.WhiteboardShowClock,
                v => SaveSetting("appearance.whiteboardShowClock", m => m.WhiteboardShowClock = v)));

            host.Children.Add(CreateToggleCard("白板右上角显示励志名言",
                "默认隐藏；开启后在右上角展示课堂励志名句水印。",
                s.WhiteboardShowQuote,
                v => SaveSetting("appearance.whiteboardShowQuote", m => m.WhiteboardShowQuote = v)));
        }
    }

    // 绘制与白板

    private void BuildInkPage(int subTab, StackPanel host)
    {
        var s = CurrentSettings;
        if (subTab == 0)
        {
            host.Children.Add(CreateSectionHeader("场景预设", "一键套用针对不同书写设备的推荐手感参数", isFirst: true));

            host.Children.Add(CreateSelectCard("书写设备预设",
                "切换预设将同步调整平滑度、预测强度与手掌擦阈值。",
                [
                    (nameof(DevicePresetKind.ClassroomTouchBoard), "教室触控大屏标准预设（推荐）"),
                    (nameof(DevicePresetKind.MinimalClean), "极简纯净批注预设"),
                    (nameof(DevicePresetKind.DesktopTablet), "桌面数位板预设")
                ],
                s.DevicePreset.ToString(),
                val => SaveSetting("ink.devicePreset", m => InkGlidePresetCatalog.ApplyPreset(m, Enum.Parse<DevicePresetKind>(val)), rebuildPage: true)));

            host.Children.Add(CreateSectionHeader("笔迹手感与渲染"));

            host.Children.Add(CreateSliderCard("笔迹平滑强度",
                "滤除红外触控框轻微抖动，设为 0 则保留完全原始轨迹。",
                0.0, 1.0, 0.05, s.SmoothingStrength, "P0",
                v => SaveSetting("ink.smoothingStrength", m => m.SmoothingStrength = v)));

            host.Children.Add(CreateSelectCard("书写跟手预测",
                "提前预测笔尖落点，让大屏快速板书更加跟手。",
                [
                    (nameof(InkPredictionLevel.Off), "关闭"),
                    (nameof(InkPredictionLevel.Conservative), "保守"),
                    (nameof(InkPredictionLevel.Balanced), "均衡（推荐）"),
                    (nameof(InkPredictionLevel.Aggressive), "超低延迟")
                ],
                s.PredictionLevel.ToString(),
                val => SaveSetting("ink.predictionLevel", m => m.PredictionLevel = Enum.Parse<InkPredictionLevel>(val))));

            host.Children.Add(CreateToggleCard("荧光笔重复涂抹不发黑",
                "在同一行重点文字上反复标记时保持通透均匀，不糊底。",
                s.HighlighterNoOverlap, v => SaveSetting("ink.highlighterNoOverlap", m => m.HighlighterNoOverlap = v)));
        }
        else if (subTab == 1)
        {
            host.Children.Add(CreateSectionHeader("红外触控大屏优化", isFirst: true));

            host.Children.Add(CreateToggleCard("大屏书写断触自动接续",
                "遇到触控框短时丢帧或轻微抬笔时自动缝合断点，减少断线。",
                s.TouchReconnectEnabled, v => SaveSetting("ink.touchReconnectEnabled", m => m.TouchReconnectEnabled = v)));

            host.Children.Add(CreateSectionHeader("黑板擦与手掌擦除"));

            host.Children.Add(CreateToggleCard("手掌黑板擦（按真实手掌面积识别）",
                "直接用手背或掌心贴屏擦除板书，不受屏幕分辨率变化影响。",
                s.PalmEraserEnabled, v => SaveSetting("ink.palmEraserEnabled", m => m.PalmEraserEnabled = v, rebuildPage: true)));

            if (s.PalmEraserEnabled)
            {
                host.Children.Add(CreateSliderCard("手掌识别面积阈值",
                    "调大可避免粗手指误触发，调小可让小手掌更灵敏触发。",
                    150, 1500, 10, s.PalmAreaThresholdMm2, "0 mm²",
                    v => SaveSetting("ink.palmAreaThresholdMm2", m => m.PalmAreaThresholdMm2 = v)));
            }

            host.Children.Add(CreateToggleCard("快速来回涂抹擦除（笔速橡皮）",
                "书写状态下用笔尖高速左右来回涂抹即可抹掉局部笔迹（默认关闭）。",
                s.SpeedEraserEnabled, v => SaveSetting("ink.speedEraserEnabled", m => m.SpeedEraserEnabled = v)));

            host.Children.Add(CreateToggleCard("擦完后自动切回画笔",
                "使用橡皮擦除后静置片刻自动恢复书写状态。",
                s.EraserAutoSwitchBack, v => SaveSetting("ink.eraserAutoSwitchBack", m => m.EraserAutoSwitchBack = v)));
        }
        else if (subTab == 2)
        {
            host.Children.Add(CreateSectionHeader("手绘智能图形矫正", "兼顾数学作图效率，避免语文/生物圈画误变几何图形", isFirst: true));

            host.Children.Add(CreateSelectCard("图形矫正触发方式",
                "推荐「笔尾停顿触发」：随手圈画不受影响，需要画标准直线或圆时停顿片刻即刻拉正。",
                [
                    (nameof(ShapeSnapMode.HoldToSnap), "笔尾停顿触发（推荐）"),
                    (nameof(ShapeSnapMode.AutoOnLift), "抬笔自动矫正"),
                    (nameof(ShapeSnapMode.Off), "关闭自动矫正")
                ],
                s.ShapeSnapMode.ToString(),
                val => SaveSetting("ink.shapeSnapMode", m => m.ShapeSnapMode = Enum.Parse<ShapeSnapMode>(val), rebuildPage: true)));

            if (s.ShapeSnapMode == ShapeSnapMode.HoldToSnap)
            {
                host.Children.Add(CreateSliderCard("笔尾停顿触发时长",
                    "画完线条后笔尖在终点停留达到该时长即自动拉正。",
                    200, 800, 25, s.ShapeHoldDelayMs, "0 毫秒",
                    v => SaveSetting("ink.shapeHoldDelayMs", m => m.ShapeHoldDelayMs = (int)Math.Round(v))));
            }

            host.Children.Add(CreateToggleCard("首次撤销先还原原始手绘",
                "图形被误矫正时点一次撤销即可还原成原始手写笔迹，再点一次才删除。",
                s.TwoStageUndoForSnapped, v => SaveSetting("ink.twoStageUndoForSnapped", m => m.TwoStageUndoForSnapped = v)));

            host.Children.Add(CreateSectionHeader("画布交互与保护"));

            host.Children.Add(CreateToggleCard("一键清屏时保留已插入的图片",
                "擦空整页手写板书时，保护已贴入的试卷照片与题目截图不被删掉。",
                s.ClearKeepsInsertedImages, v => SaveSetting("ink.clearKeepsInsertedImages", m => m.ClearKeepsInsertedImages = v)));

            host.Children.Add(CreateToggleCard("画布漫游拖拽惯性",
                "触控屏拖动画布松手后柔和滑行减速（鼠标拖拽保持即停）。",
                s.PanInertiaEnabled, v => SaveSetting("ink.panInertia.enabled", m => m.PanInertiaEnabled = v)));
        }
        else
        {
            host.Children.Add(CreateSectionHeader("板书自动存档与恢复", isFirst: true));

            host.Children.Add(CreateToggleCard("自动增量保存板书与批注",
                "定时保存为通用板书文件，防止教室突然断电丢失授课内容。",
                s.AutoSaveEnabled, v => SaveSetting("ink.autoSaveEnabled", m => m.AutoSaveEnabled = v)));

            host.Children.Add(CreateToggleCard("意外中断后自动恢复未存板书",
                "若软件异常关闭，下次启动时主动提示一键恢复上次板书。",
                s.CrashRecoveryEnabled, v => SaveSetting("ink.crashRecoveryEnabled", m => m.CrashRecoveryEnabled = v)));

            host.Children.Add(CreateSectionHeader("快速导出"));

            host.Children.Add(CreateSelectCard("快速导出默认格式",
                "在白板或工具菜单中点击快速导出时的默认文件类型。",
                [
                    (nameof(QuickExportFormat.Png), "PNG 高清图片"),
                    (nameof(QuickExportFormat.Pdf), "PDF 多页文档"),
                    (nameof(QuickExportFormat.UInk), "可再编辑板书文件 (.uink)")
                ],
                s.DefaultExportFormat.ToString(),
                val => SaveSetting("ink.defaultExportFormat", m => m.DefaultExportFormat = Enum.Parse<QuickExportFormat>(val))));
        }
    }

    // 视频展台

    private void BuildBoothPage(int subTab, StackPanel host)
    {
        var s = CurrentSettings;
        if (subTab == 1)
        {
            var editor = new BoothToolbarLayoutEditor(
                s.BoothToolbarLeftItems,
                s.BoothToolbarCenterItems,
                s.BoothToolbarRightItems,
                (left, center, right) => SaveSetting("booth.toolbarLayout", m =>
                {
                    m.BoothToolbarLeftItems = left;
                    m.BoothToolbarCenterItems = center;
                    m.BoothToolbarRightItems = right;
                }));
            host.Children.Add(editor);
            return;
        }

        host.Children.Add(CreateSectionHeader("摄像头采集与清晰度", isFirst: true));

        host.Children.Add(CreateSelectCard("视频采集方式",
            "优先使用系统原生硬件通道；若老款高拍仪不出图可切换兼容模式。",
            [
                (nameof(BoothCaptureBackend.Auto), "自动选择（推荐）"),
                (nameof(BoothCaptureBackend.WinRtOnly), "仅系统现代媒体通道"),
                (nameof(BoothCaptureBackend.Win32MfDirectShow), "老旧高拍仪兼容通道")
            ],
            s.BoothCaptureBackend.ToString(),
            val => SaveSetting("booth.captureBackend", m => m.BoothCaptureBackend = Enum.Parse<BoothCaptureBackend>(val))));

        var resText = string.IsNullOrWhiteSpace(s.BoothLastResolutionKey)
            ? "当前为自动最优；打开视频展台后可在「展台设置」下拉框中自由选择摄像头支持的任意原生分辨率与帧率。"
            : $"已记住您上次选择的原生档位：{s.BoothLastResolutionKey.Replace("x", " × ").Replace("@", " @ ")} fps";
        var resetResBtn = new Button
        {
            Content = "恢复自动最优",
            IsEnabled = !string.IsNullOrWhiteSpace(s.BoothLastResolutionKey),
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6)
        };
        resetResBtn.Click += (_, _) =>
        {
            SaveSetting("booth.lastResolutionKey", m => m.BoothLastResolutionKey = null);
            RenderCurrentPage();
        };
        host.Children.Add(CreateActionCard("已记忆的原生分辨率与帧率", resText, resetResBtn));

        host.Children.Add(CreateSelectCard("默认试卷扫描增强",
            "实时提亮纸面、去除阴影并强化字迹对比度。",
            [
                (nameof(BoothScanFilter.Original), "原图自然色彩"),
                (nameof(BoothScanFilter.BrightenDeShadow), "增亮去阴影"),
                (nameof(BoothScanFilter.HighContrastPaper), "黑白试卷增强")
            ],
            s.BoothDefaultScanFilter.ToString(),
            val => SaveSetting("booth.defaultScanFilter", m => m.BoothDefaultScanFilter = Enum.Parse<BoothScanFilter>(val))));

        host.Children.Add(CreateSectionHeader("拍照与试卷讲评"));

        host.Children.Add(CreateToggleCard("拍照页启用四角透视矫正",
            "作业或试卷放歪时可拖动四角锚点一键拉正展平。",
            s.BoothEnablePerspectiveCrop, v => SaveSetting("booth.enablePerspectiveCrop", m => m.BoothEnablePerspectiveCrop = v)));

        host.Children.Add(CreateToggleCard("拍照后自动跳转到新照片页",
            "拍下学生作业后直接进入批改页，缩放平移画面时墨迹同步跟随。",
            s.BoothJumpToPhotoAfterCapture, v => SaveSetting("booth.jumpToPhotoAfterCapture", m => m.BoothJumpToPhotoAfterCapture = v)));
    }

    // PPT 与放映

    private void BuildPptPage(StackPanel host)
    {
        var s = CurrentSettings;

        host.Children.Add(CreateSectionHeader("放映识别与联动", isFirst: true));

        host.Children.Add(CreateToggleCard("启用 PowerPoint / WPS 放映联动",
            "自动感知幻灯片全屏放映状态，无需向办公软件安装额外插件。",
            s.PptEnabled, v => SaveSetting("ppt.enabled", m => m.PptEnabled = v)));

        host.Children.Add(CreateSelectCard("放映识别方式",
            "默认自动择优；若个别精简版 WPS 无法识别页码可切换兼容模式。",
            [
                (nameof(PptLinkMode.Auto), "自动择优（推荐）"),
                (nameof(PptLinkMode.RotComOnly), "深度联动（优先获取精确页码）"),
                (nameof(PptLinkMode.WindowFallback), "基础窗口兼容模式")
            ],
            s.PptLinkMode.ToString(),
            val => SaveSetting("ppt.linkMode", m => m.PptLinkMode = Enum.Parse<PptLinkMode>(val))));

        host.Children.Add(CreateSectionHeader("批注衔接与逐页板书"));

        host.Children.Add(CreateToggleCard("展开批注栏时自动切入画笔",
            "放映期间点开批注栏即可直接落笔圈画，避免误触画面翻页。",
            s.PptAutoEnterPenOnExpand, v => SaveSetting("ppt.autoEnterPenOnExpand", m => m.PptAutoEnterPenOnExpand = v)));

        host.Children.Add(CreateToggleCard("放映时批注栏自动停靠至屏幕底部",
            "保持课件视野整洁；若启用了环形悬浮球则遵循其独立开关。",
            s.PptAutoDockToolbarOnSlideshow, v => SaveSetting("ppt.autoDockToolbarOnSlideshow", m => m.PptAutoDockToolbarOnSlideshow = v)));

        host.Children.Add(CreateToggleCard("避免与课件自带画笔冲突",
            "检测到放映界面误启自带墨迹时自动切回指针，防止双层笔迹打架。",
            s.PptAutoTakeoverNativeAnnotation, v => SaveSetting("ppt.autoTakeoverNativeAnnotation", m => m.PptAutoTakeoverNativeAnnotation = v)));

        host.Children.Add(CreateToggleCard("翻页时按页独立记忆批注",
            "翻回上一页幻灯片时自动还原该页之前的圈画笔记。",
            s.PptSaveInkPerSlide, v => SaveSetting("ppt.saveInkPerSlide", m => m.PptSaveInkPerSlide = v)));

        host.Children.Add(CreateSelectCard("结束放映后的批注处理",
            "退出全屏放映时如何处置本节课在课件上的批注。",
            [
                (nameof(PptEndInkAction.ClearSilently), "自动清空"),
                (nameof(PptEndInkAction.AutoSaveUInk), "自动归档保存为板书文件"),
                (nameof(PptEndInkAction.PromptUser), "退出时询问是否保存")
            ],
            s.PptOnSlideshowEndInkAction.ToString(),
            val => SaveSetting("ppt.onSlideshowEndInkAction", m => m.PptOnSlideshowEndInkAction = Enum.Parse<PptEndInkAction>(val))));

        host.Children.Add(CreateSectionHeader("四方位翻页条外观与交互"));

        host.Children.Add(CreateToggleCard("启用底部翻页条",
            "放映时在屏幕左下角与右下角显示横向翻页条与页码。",
            s.PptShowBottomFlipButtons, v => SaveSetting("ppt.showBottomFlipButtons", m => m.PptShowBottomFlipButtons = v)));

        host.Children.Add(CreateToggleCard("显示左下角翻页条",
            "底部左侧水平翻页与选页入口。",
            s.PptShowLeftBottomBar, v => SaveSetting("ppt.showLeftBottomBar", m => m.PptShowLeftBottomBar = v)));

        host.Children.Add(CreateToggleCard("显示右下角翻页条",
            "底部右侧水平翻页与选页入口。",
            s.PptShowRightBottomBar, v => SaveSetting("ppt.showRightBottomBar", m => m.PptShowRightBottomBar = v)));

        host.Children.Add(CreateToggleCard("启用两侧中部翻页条",
            "方便站在大屏左右两侧讲解时顺手上下翻页，顶部手柄支持上下拖动调高。",
            s.PptShowMiddleFlipButtons, v => SaveSetting("ppt.showMiddleFlipButtons", m => m.PptShowMiddleFlipButtons = v)));

        host.Children.Add(CreateToggleCard("显示左侧中部翻页条",
            "屏幕左缘竖向翻页条。",
            s.PptShowLeftSideBar, v => SaveSetting("ppt.showLeftSideBar", m => m.PptShowLeftSideBar = v)));

        host.Children.Add(CreateToggleCard("显示右侧中部翻页条",
            "屏幕右缘竖向翻页条。",
            s.PptShowRightSideBar, v => SaveSetting("ppt.showRightSideBar", m => m.PptShowRightSideBar = v)));

        host.Children.Add(CreateToggleCard("在翻页条中显示页码",
            "显示「当前页 / 总页数」，点击可原地展开幻灯片缩略图选页。",
            s.PptNavBarShowPageNumber, v => SaveSetting("ppt.navBarShowPageNumber", m => m.PptNavBarShowPageNumber = v)));

        host.Children.Add(CreateToggleCard("翻页条使用深色卡片外观",
            "强制以深灰实底呈现翻页条；关闭时跟随应用浅色/深色主题。",
            s.PptNavBarDarkBackground, v => SaveSetting("ppt.navBarDarkBackground", m => m.PptNavBarDarkBackground = v)));

        host.Children.Add(CreateSliderCard("翻页条缩放比例",
            "按教室屏幕尺寸缩放四方位翻页条。",
            0.60, 2.00, 0.05, s.PptFlipButtonsScale, "0.00×",
            v => SaveSetting("ppt.flipButtonsScale", m => m.PptFlipButtonsScale = v)));

        host.Children.Add(CreateSliderCard("翻页条不透明度",
            "降低数值可减少对课件边缘文字的遮挡，展开选页时自动恢复清晰。",
            0.30, 1.00, 0.05, s.PptFlipButtonsOpacity, "P0",
            v => SaveSetting("ppt.flipButtonsOpacity", m => m.PptFlipButtonsOpacity = v)));

        host.Children.Add(CreateToggleCard("无操作时自动淡化翻页条",
            "几秒未点击后轻柔淡化，触碰即刻恢复清晰。",
            s.PptFlipButtonsIdleFade, v => SaveSetting("ppt.flipButtonsIdleFade", m => m.PptFlipButtonsIdleFade = v)));

        host.Children.Add(CreateToggleCard("点击页码原地展开选页与缩略图预览",
            "从当前翻页条卡片内直接展开幻灯片列表，一键跳转至任意页。",
            s.PptLongPressFlipJumpPage, v => SaveSetting("ppt.longPressFlipJumpPage", m => m.PptLongPressFlipJumpPage = v)));

        host.Children.Add(CreateToggleCard("长按翻页按钮连续翻页",
            "按住上一页或下一页不放时自动连续翻阅长课件。",
            s.PptNavBarLongPressContinuousFlip, v => SaveSetting("ppt.navBarLongPressContinuousFlip", m => m.PptNavBarLongPressContinuousFlip = v)));

        host.Children.Add(CreateToggleCard("记忆两侧翻页条拖动高度",
            "保存手动拖动调整后的左右翻页条垂直位置。",
            s.PptFlipButtonsRememberPos, v => SaveSetting("ppt.flipButtonsRememberPos", m => m.PptFlipButtonsRememberPos = v)));

        host.Children.Add(CreateToggleCard("记住上次放映页码并提示跳转",
            "再次放映同一份课件时自动询问是否跳回上次讲解到的页码。",
            s.PptRememberLastPage, v => SaveSetting("ppt.rememberLastPage", m => m.PptRememberLastPage = v)));

        host.Children.Add(CreateToggleCard("进入放映时弹出顶部轻提示",
            "首次识别到幻灯片进入全屏放映时显示简短胶囊提醒。",
            s.PptShowSlideshowEntryToast, v => SaveSetting("ppt.showSlideshowEntryToast", m => m.PptShowSlideshowEntryToast = v)));

        host.Children.Add(CreateToggleCard("支持屏幕左右滑动翻页",
            "鼠标模式下在画面左右轻滑即可切换幻灯片（默认关闭防误触）。",
            s.PptTouchSwipeFlipEnabled, v => SaveSetting("ppt.touchSwipeFlipEnabled", m => m.PptTouchSwipeFlipEnabled = v)));

        var resetSidePosBtn = new Button { Content = "恢复居中", Padding = new Thickness(14, 6) };
        resetSidePosBtn.Click += (_, _) =>
        {
            SaveSetting("ppt.leftSideOffsetY", m =>
            {
                m.PptLeftSideOffsetY = 0;
                m.PptRightSideOffsetY = 0;
            });
            _ = App.CurrentApp.Notifications.NotifyAsync("已恢复两侧翻页条居中位置", severity: Services.InkGlideNotificationSeverity.Success, durationMs: 2200);
        };
        host.Children.Add(CreateActionCard("重置两侧翻页条高度",
            "将左右中部翻页条一键恢复至屏幕垂直居中位置。",
            resetSidePosBtn));
    }

    // 课堂点名与计时

    private void BuildFRandomPage(int subTab, StackPanel host)
    {
        var s = CurrentSettings;
        if (subTab == 0)
        {
            host.Children.Add(CreateSectionHeader("默认班级名册", "每行一位同学姓名，保存后自动与课表端同步", isFirst: true));

            var rosterText = App.CurrentApp.SettingsService.ReadDefaultRosterTextAsync().GetAwaiter().GetResult();
            var rosterBox = new TextBox
            {
                AcceptsReturn = true,
                Height = 136,
                Text = rosterText,
                PlaceholderText = "每行输入一位同学姓名，例如：\n张明\n李华\n王芳"
            };
            var saveRosterBtn = new Button { Content = "保存默认名册", Classes = { "accent" }, Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
            var statusLbl = new TextBlock
            {
                FontSize = 12,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                VerticalAlignment = VerticalAlignment.Center
            };
            saveRosterBtn.Click += async (_, _) =>
            {
                var normalized = LegacyRosterMigrationScanner.NormalizeRosterLines(rosterBox.Text ?? string.Empty);
                rosterBox.Text = normalized;
                await App.CurrentApp.SettingsService.SaveDefaultRosterTextAsync(normalized);
                var count = string.IsNullOrWhiteSpace(normalized) ? 0 : normalized.Split('\n').Length;
                statusLbl.Text = $"已保存 {count} 位同学到默认班级名册。";
            };

            host.Children.Add(new Border
            {
                Classes = { "settings-card" },
                Child = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        rosterBox,
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { saveRosterBtn, statusLbl } }
                    }
                }
            });

            host.Children.Add(CreateToggleCard("按当前上课学科自动切换名册",
                "联机时根据课表当前学科自动切换对应班级或分组名册。",
                s.FRandomFollowHostSubject, v => SaveSetting("frandom.linkage.followHostSubject", m => m.FRandomFollowHostSubject = v)));

            host.Children.Add(CreateToggleCard("在点名结果中展示学生头像",
                "配合批量导入的学生头像目录，抽中时显示圆形头像。",
                s.FRandomBatchAvatarEnabled, v => SaveSetting("frandom.batchAvatarEnabled", m => m.FRandomBatchAvatarEnabled = v)));

            host.Children.Add(CreateSectionHeader("公平抽选与课间策略"));

            host.Children.Add(CreateSelectCard("抽选公平策略",
                "默认采用保底全覆盖加权，既保持随机悬念又避免个别同学反复被点。",
                [
                    (nameof(FRandomAlgorithm.FairWeighted), "公平加权（保底轮换，推荐）"),
                    (nameof(FRandomAlgorithm.PureCsprng), "纯真随机"),
                    (nameof(FRandomAlgorithm.VerifiableChaCha20), "可验证公开透明随机")
                ],
                s.FRandomAlgorithm.ToString(),
                val => SaveSetting("frandom.randomAlgorithm", m => m.FRandomAlgorithm = Enum.Parse<FRandomAlgorithm>(val))));

            host.Children.Add(CreateToggleCard("首轮全班保底覆盖",
                "优先确保全班每位同学都被抽到一次后再进入下一轮。",
                s.FRandomFirstRoundFullCover, v => SaveSetting("frandom.fairness.firstRoundFullCover", m => m.FRandomFirstRoundFullCover = v)));

            host.Children.Add(CreateSliderCard("抽中次数最大领先差额",
                "某位同学被抽次数超出全班最低次数该数值后，将自动降低再次抽中概率。",
                1, 5, 1, s.FRandomMaxLeadTiers, "0 次",
                v => SaveSetting("frandom.fairness.maxLeadTiers", m => m.FRandomMaxLeadTiers = (int)Math.Round(v))));

            host.Children.Add(CreateSliderCard("防连续重复冷却轮数",
                "刚被抽中的同学在接下来的冷却轮次内大幅降低再中概率。",
                0, 5, 1, s.FRandomCooldownRounds, "0 轮",
                v => SaveSetting("frandom.fairness.cooldownRounds", m => m.FRandomCooldownRounds = (int)Math.Round(v))));

            host.Children.Add(CreateSelectCard("不重复抽选周期",
                "决定已抽中同学何时重新放回待抽名单。",
                [
                    (nameof(FRandomRepeatPolicy.NoRepeatUntilExhausted), "全员抽完一轮后自动重置（默认）"),
                    (nameof(FRandomRepeatPolicy.NoRepeatSession), "本次打开期间不重复"),
                    (nameof(FRandomRepeatPolicy.NoRepeatPersistent), "跨课持续不重复直至手动重置"),
                    (nameof(FRandomRepeatPolicy.AllowRepeat), "每次完全放回，允许重复")
                ],
                s.FRandomRepeatPolicy.ToString(),
                val => SaveSetting("frandom.repeatPolicy", m => m.FRandomRepeatPolicy = Enum.Parse<FRandomRepeatPolicy>(val))));

            host.Children.Add(CreateSelectCard("课间休息时的点名限制",
                "防止下课期间学生随意点击大屏刷抽人记录。",
                [
                    (nameof(BreakDrawPolicy.Allow), "允许课间正常使用"),
                    (nameof(BreakDrawPolicy.BlockWithToast), "课间禁用并温和提示"),
                    (nameof(BreakDrawPolicy.RequireAuth), "课间需要教师验证")
                ],
                s.FRandomDrawPolicyInBreak.ToString(),
                val => SaveSetting("frandom.linkage.drawPolicyInBreak", m => m.FRandomDrawPolicyInBreak = Enum.Parse<BreakDrawPolicy>(val))));
        }
        else if (subTab == 1)
        {
            host.Children.Add(CreateSectionHeader("抽选结果展示", isFirst: true));

            host.Children.Add(CreateSelectCard("结果呈现方式",
                "可在轻量悬浮卡片与全屏大字滚动揭晓之间自由选择。",
                [
                    (nameof(FRandomResultDisplayMode.FloatingCard), "轻量悬浮结果卡片（默认）"),
                    (nameof(FRandomResultDisplayMode.FullscreenText), "全屏大字滚动揭晓"),
                    (nameof(FRandomResultDisplayMode.FullscreenGrid), "全屏多人卡片高亮"),
                    (nameof(FRandomResultDisplayMode.InlineOnly), "仅在点名窗口内显示")
                ],
                s.FRandomResultDisplayMode.ToString(),
                val => SaveSetting("frandom.result.displayMode", m => m.FRandomResultDisplayMode = Enum.Parse<FRandomResultDisplayMode>(val))));

            host.Children.Add(CreateSelectCard("悬浮结果卡片停靠位置",
                "自动避让顶部课表岛条，不遮挡关键课程信息。",
                [
                    (nameof(ScreenNineGridPosition.TopCenter), "顶部居中（默认）"),
                    (nameof(ScreenNineGridPosition.TopLeft), "屏幕左上角"),
                    (nameof(ScreenNineGridPosition.TopRight), "屏幕右上角"),
                    (nameof(ScreenNineGridPosition.MiddleCenter), "屏幕正中"),
                    (nameof(ScreenNineGridPosition.BottomCenter), "底部居中")
                ],
                s.FRandomResultCardPosition.ToString(),
                val => SaveSetting("frandom.result.cardPosition", m => m.FRandomResultCardPosition = Enum.Parse<ScreenNineGridPosition>(val))));

            host.Children.Add(CreateSliderCard("悬浮卡片自动关闭时间",
                "设为 0 秒时保持显示直至手动点击关闭。",
                0, 30, 1, s.FRandomResultAutoCloseSec, "0 秒",
                v => SaveSetting("frandom.result.autoCloseSec", m => m.FRandomResultAutoCloseSec = (int)Math.Round(v))));

            host.Children.Add(CreateSliderCard("全屏滚动揭晓时长",
                "控制全屏点名/抽奖滚动减速直至定格的悬念时长。",
                500, 5000, 100, s.FRandomResultFullscreenRollMs, "0 毫秒",
                v => SaveSetting("frandom.result.fullscreenRollMs", m => m.FRandomResultFullscreenRollMs = (int)Math.Round(v))));

            host.Children.Add(CreateToggleCard("同步在 ClassFabric 顶部岛条提醒",
                "抽中结果同时推送至课表顶部岛条展示。",
                s.FRandomResultPushToHostIsland, v => SaveSetting("frandom.result.pushToHostIsland", m => m.FRandomResultPushToHostIsland = v)));

            host.Children.Add(CreateSectionHeader("语音播报与音效"));

            host.Children.Add(CreateToggleCard("开启抽中结果语音播报",
                "朗读抽中同学姓名，可搭配趣味播报文案。",
                s.FRandomVoiceEnabled, v => SaveSetting("frandom.voice.enabled", m => m.FRandomVoiceEnabled = v)));

            host.Children.Add(CreateToggleCard("联机时优先复用 ClassFabric 语音引擎",
                "与课表提醒保持一致的音色与音量，离线自动回退系统语音。",
                s.FRandomVoicePreferHostSpeech, v => SaveSetting("frandom.voice.preferHostSpeech", m => m.FRandomVoicePreferHostSpeech = v)));

            host.Children.Add(CreateSliderCard("本地语音朗读语速",
                "使用系统离线语音时的播报速度。",
                0.5, 2.0, 0.1, s.FRandomVoiceLocalVoiceRate, "0.0×",
                v => SaveSetting("frandom.voice.localVoiceRate", m => m.FRandomVoiceLocalVoiceRate = v)));

            host.Children.Add(CreateToggleCard("启用自定义趣味播报文案库",
                "在点名窗口的「文案与编排」页自由编辑播报模板。",
                s.FRandomVoiceTextLibraryEnabled, v => SaveSetting("frandom.voice.textLibraryEnabled", m => m.FRandomVoiceTextLibraryEnabled = v)));

            host.Children.Add(CreateToggleCard("播放揭晓提示音效",
                "烘托课堂抢答与抽奖氛围（默认关闭）。",
                s.FRandomAudioBgmEnabled, v => SaveSetting("frandom.audio.bgmEnabled", m => m.FRandomAudioBgmEnabled = v)));
        }
        else if (subTab == 2)
        {
            host.Children.Add(CreateSectionHeader("课堂计时器与校时时钟", isFirst: true));

            host.Children.Add(CreateToggleCard("同步 ClassFabric 精准校时",
                "联机时自动对齐课表时钟，避免大屏本地时间偏差。",
                s.FRandomTimerSyncHostTime, v => SaveSetting("frandom.timer.syncHostTime", m => m.FRandomTimerSyncHostTime = v)));

            host.Children.Add(CreateToggleCard("倒计时结束时响铃并提醒",
                "限时小测结束时通过提示音、语音与顶部岛条多通道提醒。",
                s.FRandomTimerEndSoundEnabled, v => SaveSetting("frandom.timer.endSoundEnabled", m =>
                {
                    m.FRandomTimerEndSoundEnabled = v;
                    m.FRandomTimerEndSpeakEnabled = v;
                    m.FRandomTimerPushEndToHostIsland = v;
                })));

            host.Children.Add(CreateToggleCard("秒表显示毫秒读数",
                "适合课堂实验或竞速活动精确计时。",
                s.FRandomTimerStopwatchShowMs, v => SaveSetting("frandom.timer.stopwatchShowMs", m => m.FRandomTimerStopwatchShowMs = v)));

            host.Children.Add(CreateSectionHeader("快捷闪抽与界面模式"));

            host.Children.Add(CreateToggleCard("批注栏长按点名图标弹出滑轨闪抽",
                "长按主栏「点名」按钮，滑动选择 1–6 人松手即刻抽选。",
                s.FRandomLongPressSlideQuickPick, v => SaveSetting("frandom.longPressSlideQuickPick", m => m.FRandomLongPressSlideQuickPick = v)));

            host.Children.Add(CreateSliderCard("闪抽防误触连点间隔",
                "避免大屏手抖双击连续触发两次闪抽。",
                0, 3000, 100, s.FRandomQuickPickDebounceMs, "0 毫秒",
                v => SaveSetting("frandom.quickPickDebounceMs", m => m.FRandomQuickPickDebounceMs = (int)Math.Round(v))));

            host.Children.Add(CreateToggleCard("精简界面模式",
                "在点名窗口中隐藏进阶选项，仅保留点名、闪抽、抽奖与计时器大按钮。",
                s.FRandomSimpleModeEnabled, v => SaveSetting("frandom.simpleModeEnabled", m => m.FRandomSimpleModeEnabled = v)));

            host.Children.Add(CreateToggleCard("显示独立迷你点名悬浮窗",
                "默认关闭以保持桌面清爽；纯点名场景可按需开启。",
                s.FRandomStandaloneFloatWindow, v => SaveSetting("frandom.standaloneFloatWindow", m => m.FRandomStandaloneFloatWindow = v)));
        }
        else
        {
            host.Children.Add(CreateSectionHeader("历史留存与透明校验", isFirst: true));

            host.Children.Add(CreateSliderCard("历史记录保留天数",
                "超过保留天数的抽选记录将自动滚动清理。",
                30, 3650, 30, s.FRandomHistoryRetentionDays, "0 天",
                v => SaveSetting("frandom.history.retentionDays", m => m.FRandomHistoryRetentionDays = (int)Math.Round(v))));

            host.Children.Add(CreateToggleCard("留存可复核的公平校验凭证",
                "使用可验证随机算法时记录确定性校验包，随时支持独立重演核对。",
                s.FRandomProofPlaybackEnabled, v => SaveSetting("frandom.verification.proofPlayback", m => m.FRandomProofPlaybackEnabled = v)));

            host.Children.Add(CreateSectionHeader("公开课演示编排", "默认彻底关闭，仅在公开课演练等特殊场合按需使用"));

            host.Children.Add(CreateToggleCard("启用本地演示编排规则",
                "启用期间将明确标注为演示批次，绝不会生成虚假的公平校验凭证。",
                s.FRandomOrchestrationEnabled, v => SaveSetting("frandom.orchestration.enabled", m => m.FRandomOrchestrationEnabled = v, rebuildPage: true)));

            if (s.FRandomOrchestrationEnabled)
            {
                host.Children.Add(CreateToggleCard("按课表学科自动切换编排方案",
                    "依据当前上课学科自动匹配对应演示方案。",
                    s.FRandomOrchestrationFollowHostCourse, v => SaveSetting("frandom.orchestration.followHostCourse", m => m.FRandomOrchestrationFollowHostCourse = v)));
            }
        }
    }

    // 窗口与协同

    private void BuildWindowPage(int subTab, StackPanel host)
    {
        var s = CurrentSettings;
        var bus = App.CurrentApp.FabricBus;

        if (subTab == 0)
        {
            var isConnected = bus.IsConnected;
            var testBtn = new Button { Content = "发送联机测试提醒", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
            var probeStatus = new TextBlock
            {
                Text = isConnected
                    ? $"已连接到 ClassFabric {bus.LatestHostSnapshot?.HostVersion}，外观主题与课表状态正在实时同步。"
                    : "当前未检测到运行中的 ClassFabric，InkGlide 正以独立自治模式完整运行。",
                FontSize = 12.5,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                TextWrapping = TextWrapping.Wrap
            };
            testBtn.IsEnabled = isConnected;
            testBtn.Click += async (_, _) =>
            {
                var res = await bus.NotifyHostAsync("InkGlide 联机测试", "双向联机通信与拓展应用提醒工作正常。");
                probeStatus.Text = res?.Accepted == true
                    ? "ClassFabric 已收到并在顶部岛条展示了测试提醒！"
                    : $"测试提醒未展示：{res?.Reason ?? "暂未收到响应"}";
            };

            host.Children.Add(new Border
            {
                Classes = { "settings-card" },
                Background = new SolidColorBrush(isConnected ? Color.Parse("#1F10B981") : Color.Parse("#14888888")),
                Padding = new Thickness(18, 14),
                Child = new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    Children =
                    {
                        new StackPanel
                        {
                            Spacing = 4,
                            Margin = new Thickness(0, 0, 12, 0),
                            Children =
                            {
                                new TextBlock
                                {
                                    Text = isConnected ? "已联机 · ClassFabric 协同正常" : "单机独立运行模式",
                                    FontSize = 15,
                                    FontWeight = FontWeight.SemiBold
                                },
                                probeStatus
                            }
                        },
                        SetCol(testBtn, 1)
                    }
                }
            });

            host.Children.Add(CreateSectionHeader("协同权限"));

            host.Children.Add(CreateToggleCard("开启与 ClassFabric 的课表协同",
                "以只读方式同步课表、主题与校时，绝不擅自修改您的课表档案。",
                s.FabricBusEnabled, v => SaveSetting("linkage.fabricBusEnabled", m => m.FabricBusEnabled = v)));

            host.Children.Add(CreateToggleCard("允许在 ClassFabric 中调整常用设置",
                "便于在课表设置中心集中管理 InkGlide 的高频开关。",
                s.AllowHostConfigControl, v => SaveSetting("linkage.allowHostConfigControl", m => m.AllowHostConfigControl = v)));

            host.Children.Add(CreateToggleCard("响应 ClassFabric 课表自动化指令",
                "允许通过上下课自动化规则自动打开白板、展台或切换点名方案。",
                s.AllowHostAutomation, v => SaveSetting("linkage.allowHostAutomation", m => m.AllowHostAutomation = v)));

            host.Children.Add(CreateSectionHeader("通知与提醒通道"));

            host.Children.Add(CreateSelectCard("提醒通知投放方式",
                "当 ClassFabric 在线且您允许协同投放时，优先显示在课表顶部提醒中；离线或宿主拒绝时自动回退至 InkGlide 内置轻浮窗。",
                [
                    (nameof(NotificationRouteMode.AutoPreferHost), "优先通过 ClassFabric 顶部提醒（离线自动回退内置）"),
                    (nameof(NotificationRouteMode.BuiltInOnly), "始终仅使用 InkGlide 内置轻浮窗提醒"),
                    (nameof(NotificationRouteMode.Silent), "静默模式（仅保留重要恢复确认卡片）")
                ],
                s.NotificationRouteMode.ToString(),
                v => SaveSetting("linkage.notificationRouteMode", m => m.NotificationRouteMode = Enum.Parse<NotificationRouteMode>(v))));

            host.Children.Add(CreateSelectCard("内置提醒胶囊显示位置",
                "智能位置默认将带操作按钮的卡片（如退出冻结、恢复板书）放于底栏正上方便于大屏触控，纯视觉轻提醒放于屏幕顶部方便浏览。",
                [
                    (nameof(NotificationToastPlacement.Smart), "智能位置（推荐：交互放底部、轻提醒放顶部）"),
                    (nameof(NotificationToastPlacement.BottomCenter), "全部显示在屏幕底部居中"),
                    (nameof(NotificationToastPlacement.TopCenter), "全部显示在屏幕顶部居中")
                ],
                s.NotificationToastPlacement.ToString(),
                v => SaveSetting("linkage.notificationToastPlacement", m => m.NotificationToastPlacement = Enum.Parse<NotificationToastPlacement>(v))));

            var previewToastBtn = new Button { Content = "发送测试提醒", Padding = new Thickness(12, 6) };
            previewToastBtn.Click += (_, _) => _ = App.CurrentApp.Notifications.NotifyAsync(
                "InkGlide 提醒通路正常",
                "当前提醒将按您选择的通知渠道柔和呈现，不会打断教学焦点。",
                Services.InkGlideNotificationSeverity.Success,
                3800);
            host.Children.Add(CreateActionCard(
                "预览当前提醒效果",
                "按上方所选通道立即发送一条示例提醒，确认显示样式与位置。",
                previewToastBtn));
        }
        else
        {
            host.Children.Add(CreateSectionHeader("窗口防遮挡与自动避让", isFirst: true));

            host.Children.Add(CreateSelectCard("与课表岛条的窗口层叠关系",
                "联机时以 ClassFabric 统一协调为准，切换窗口无闪烁。",
                [
                    (nameof(SuiteIslandOverlayPolicy.AlwaysOnTop), "课表岛条始终在最上方（默认）"),
                    (nameof(SuiteIslandOverlayPolicy.AboveAnnotationOnly), "仅桌面批注时课表居顶，全屏白板与展台退让"),
                    (nameof(SuiteIslandOverlayPolicy.BelowCanvas), "白板与批注优先居顶")
                ],
                s.ZOrderPolicy.ToString(),
                val => SaveSetting("window.zOrderPolicy", m => m.ZOrderPolicy = Enum.Parse<SuiteIslandOverlayPolicy>(val))));

            host.Children.Add(CreateSelectCard("落笔书写时自动收起悬浮栏",
                "防止在屏幕底部写字时手掌误碰批注栏按钮。",
                [
                    (nameof(ToolbarAutoCollapseMode.Off), "关闭（默认）"),
                    (nameof(ToolbarAutoCollapseMode.NonBottom), "仅非底部停靠时自动收起"),
                    (nameof(ToolbarAutoCollapseMode.Always), "书写时总是收起")
                ],
                s.AutoCollapseOnDraw.ToString(),
                val => SaveSetting("window.autoCollapse.onDraw", m => m.AutoCollapseOnDraw = Enum.Parse<ToolbarAutoCollapseMode>(val))));

            host.Children.Add(CreateSectionHeader("大屏兼容与目标显示器"));

            host.Children.Add(CreateToggleCard("隐藏大屏自带的冲突批注浮窗（可选）",
                "温和隐藏一体机预装批注浮窗避免重叠打架，不结束其进程；关闭即恢复。",
                s.DrawpadBlockerEnabled, v => SaveSetting("window.drawpadBlocker.enabled", m => m.DrawpadBlockerEnabled = v)));

            host.Children.Add(CreateToggleCard("实验性增强置顶模式",
                "允许批注栏覆盖在系统开始菜单与任务栏上方；需重启生效，部分安全软件可能会弹窗提示。",
                s.SuperTopUiAccess, v => SaveSetting("window.superTopUiAccess", m => m.SuperTopUiAccess = v)));

            host.Children.Add(CreateTextCard("绑定的目标显示器",
                "多屏教室可指定投影大屏标识，默认填 Primary 表示主屏幕。",
                s.TargetMonitorId,
                val => SaveSetting("window.targetMonitorId", m => m.TargetMonitorId = string.IsNullOrWhiteSpace(val) ? "Primary" : val.Trim())));
        }
    }

    // 快捷键

    private void BuildHotkeysPage(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader("全局热键总开关", isFirst: true));

        host.Children.Add(CreateToggleCard("启用全局快捷键",
            "关闭后以下所有快捷键将立即停用。",
            s.HotkeysGlobalEnabled, v => SaveSetting("hotkeys.globalEnabled", m => m.HotkeysGlobalEnabled = v)));

        host.Children.Add(CreateSectionHeader("常用教学快捷键", "在输入框修改组合键后，点击空白处即自动保存"));

        host.Children.Add(CreateTextCard("切换桌面批注 / 鼠标模式", "默认 Ctrl+Alt+X", s.HotkeyToggleAnnotation,
            v => SaveSetting("hotkeys.toggleAnnotation", m => m.HotkeyToggleAnnotation = v)));
        host.Children.Add(CreateTextCard("打开 / 退出自由白板", "默认 Ctrl+Alt+W", s.HotkeyOpenWhiteboard,
            v => SaveSetting("hotkeys.openWhiteboard", m => m.HotkeyOpenWhiteboard = v)));
        host.Children.Add(CreateTextCard("一步直达 / 退出视频展台", "默认 Ctrl+Alt+B", s.HotkeyOpenBooth,
            v => SaveSetting("hotkeys.openBooth", m => m.HotkeyOpenBooth = v)));
        host.Children.Add(CreateTextCard("课堂一键闪抽", "默认 Ctrl+Alt+R", s.HotkeyFRandomQuickPick,
            v => SaveSetting("hotkeys.frandomQuickPick", m => m.HotkeyFRandomQuickPick = v)));
        host.Children.Add(CreateTextCard("冻结 / 恢复当前屏幕", "默认 Ctrl+Alt+F", s.HotkeyFreezeScreen,
            v => SaveSetting("hotkeys.freezeScreen", m => m.HotkeyFreezeScreen = v)));
        host.Children.Add(CreateTextCard("区域截屏", "默认 Ctrl+Alt+S", s.HotkeyCaptureScreenshot,
            v => SaveSetting("hotkeys.captureScreenshot", m => m.HotkeyCaptureScreenshot = v)));
    }

    // 性能

    private void BuildPerformancePage(StackPanel host)
    {
        var s = CurrentSettings;
        var snap = App.CurrentApp.PerformanceTelemetry.GetSnapshot(s.PerformanceCanvasFps);

        _perfLoadText = new TextBlock { Text = $"{snap.LoadPercent}%", FontSize = 38, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
        _perfBadgeText = new TextBlock { Text = snap.HealthBadgeText, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#FF0F7A3E")) };
        _perfFpsText = new TextBlock
        {
            Text = $"实时渲染约 {snap.AverageRenderFps:0} FPS · 计算约 {snap.ComputeFps:0} FPS · 屏幕刷新率 {snap.MonitorRefreshRateHz} Hz",
            FontSize = 12.5,
            Opacity = 0.8,
            TextWrapping = TextWrapping.Wrap
        };
        _perfSummaryText = new TextBlock { Text = snap.SummaryText, FontSize = 13, FontWeight = FontWeight.Medium };

        var healthCard = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(20, 16),
            Margin = new Thickness(0, 0, 0, 4),
            Background = new SolidColorBrush(Color.Parse("#1F10B981")),
            BorderBrush = new SolidColorBrush(Color.Parse("#4410B981")),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 10,
                        Children =
                        {
                            new TextBlock { Text = "实时渲染健康度", FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                            new Border
                            {
                                CornerRadius = new CornerRadius(10),
                                Padding = new Thickness(10, 2),
                                Background = new SolidColorBrush(Color.Parse("#3310B981")),
                                Child = _perfBadgeText
                            }
                        }
                    },
                    new Grid
                    {
                        ColumnDefinitions = ColumnDefinitions.Parse("92,*"),
                        Children =
                        {
                            _perfLoadText,
                            SetCol(new StackPanel
                            {
                                VerticalAlignment = VerticalAlignment.Center,
                                Spacing = 3,
                                Children =
                                {
                                    new TextBlock { Text = "渲染负载", FontSize = 13.5, FontWeight = FontWeight.SemiBold },
                                    _perfFpsText
                                }
                            }, 1)
                        }
                    },
                    _perfSummaryText,
                    new TextBlock
                    {
                        Text = $"当前渲染管线：{snap.ActiveBackendDescription}",
                        FontSize = 12,
                        Opacity = 0.72
                    }
                }
            }
        };
        host.Children.Add(healthCard);

        host.Children.Add(CreateSectionHeader("帧率上限"));

        host.Children.Add(CreateSelectCard("界面动画帧率",
            "控制悬浮栏、设置窗口与翻页按钮的刷新流畅度，修改后立即生效。",
            [("30", "30 FPS（省电）"), ("60", "60 FPS（推荐）"), ("0", "跟随屏幕刷新率")],
            s.PerformanceUiFps.ToString(CultureInfo.InvariantCulture),
            val => SaveSetting("performance.uiFps", m => m.PerformanceUiFps = int.Parse(val, CultureInfo.InvariantCulture))));

        host.Children.Add(CreateSelectCard("书写画布帧率",
            "控制书写笔迹的独立刷新上限，重启软件后生效。",
            [("60", "60 FPS（省电）"), ("120", "120 FPS（流畅推荐）"), ("0", "跟随屏幕最高刷新率")],
            s.PerformanceCanvasFps.ToString(CultureInfo.InvariantCulture),
            val => SaveSetting("performance.canvasFps", m => m.PerformanceCanvasFps = int.Parse(val, CultureInfo.InvariantCulture))));

        host.Children.Add(CreateSectionHeader("图形加速与显存回收"));

        host.Children.Add(CreateSelectCard("画布渲染加速方式",
            "若在老旧核显一体机上出现花屏或闪烁，可切换软件兼容模式（重启生效）。",
            [
                (nameof(RenderBackendPreference.Auto), "自动选择（推荐）"),
                (nameof(RenderBackendPreference.ForceGpu), "强制硬件 GPU 加速"),
                (nameof(RenderBackendPreference.SoftwareCompat), "软件兼容回退模式")
            ],
            s.PerformanceRenderBackend.ToString(),
            val => SaveSetting("performance.renderBackend", m => m.PerformanceRenderBackend = Enum.Parse<RenderBackendPreference>(val))));

        host.Children.Add(CreateSliderCard("闲置自动释放显存时长",
            "长时间未书写时自动释放离屏显存，设为 0 秒则始终常驻。",
            0, 300, 15, s.PerformanceIdleTextureReleaseSec, "0 秒",
            v => SaveSetting("performance.idleTextureReleaseSec", m => m.PerformanceIdleTextureReleaseSec = (int)Math.Round(v))));
    }

    private void RefreshPerformanceCardIfActive()
    {
        if (_currentPageId != "performance" || _perfLoadText is null || _perfBadgeText is null || _perfFpsText is null || _perfSummaryText is null)
        {
            return;
        }

        var snap = App.CurrentApp.PerformanceTelemetry.GetSnapshot(CurrentSettings.PerformanceCanvasFps);
        _perfLoadText.Text = $"{snap.LoadPercent}%";
        _perfBadgeText.Text = snap.HealthBadgeText;
        _perfFpsText.Text = $"实时渲染约 {snap.AverageRenderFps:0} FPS · 计算约 {snap.ComputeFps:0} FPS · 屏幕刷新率 {snap.MonitorRefreshRateHz} Hz";
        _perfSummaryText.Text = snap.SummaryText;
    }

    // 日志与配置

    private void BuildLogsPage(int subTab, StackPanel host)
    {
        var s = CurrentSettings;
        if (subTab == 0)
        {
            host.Children.Add(CreateSectionHeader("运行日志记录", isFirst: true));

            host.Children.Add(CreateSelectCard("日志详细程度",
                "排查问题时可临时切至详细调试日志，日常使用保持标准即可。",
                [
                    (nameof(DiagnosticLogLevel.Warning), "仅记录警告与错误"),
                    (nameof(DiagnosticLogLevel.Information), "标准运行日志（推荐）"),
                    (nameof(DiagnosticLogLevel.Debug), "详细调试日志")
                ],
                s.LogsMinLevel.ToString(),
                val => SaveSetting("logs.minLevel", m => m.LogsMinLevel = Enum.Parse<DiagnosticLogLevel>(val))));

            host.Children.Add(CreateSliderCard("日志文件保留天数",
                "超期的历史日志文件会自动清理，节省磁盘空间。",
                3, 60, 1, s.LogsRetentionDays, "0 天",
                v => SaveSetting("logs.retentionDays", m => m.LogsRetentionDays = (int)Math.Round(v))));

            var openLogBtn = new Button { Content = "打开日志文件夹", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
            openLogBtn.Click += (_, _) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = App.CurrentApp.Paths.LogsDirectory, UseShellExecute = true });
                }
                catch
                {
                    // 忽略资源管理器打开失败。
                }
            };
            host.Children.Add(CreateActionCard("本地日志与数据位置",
                $"当前模式：{App.CurrentApp.Paths.GetStorageModeDisplayName()} · 目录：{App.CurrentApp.Paths.DataDirectory}",
                openLogBtn));
        }
        else
        {
            host.Children.Add(CreateSectionHeader("隐私与云端备份", isFirst: true));

            host.Children.Add(CreateToggleCard("发送匿名崩溃诊断报告",
                "仅在程序异常退出时上报脱敏错误堆栈，绝不收集班级名册、点名记录与板书画面（重启生效）。",
                s.TelemetrySentryEnabled, v => SaveSetting("telemetry.sentryEnabled", m => m.TelemetrySentryEnabled = v)));

            host.Children.Add(CreateToggleCard("随 ClassFabric 进行云端联合备份",
                "在课表端执行 WebDAV 备份时一并备份您的设置与点名名册（不含体积较大的板书与展台照片）。",
                s.BackupIncludeInHostWebDav, v => SaveSetting("backup.includeInHostWebDav", m => m.BackupIncludeInHostWebDav = v)));

            host.Children.Add(CreateSectionHeader("引导与重置"));

            var rerunBtn = new Button { Content = "重新打开欢迎向导", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
            rerunBtn.Click += (_, _) => App.CurrentApp.ShowOobeWindow();
            host.Children.Add(CreateActionCard("重新体验首次引导",
                "再次配置主栏形态、手掌擦灵敏度或导入旧班级名单。",
                rerunBtn));

            var resetConfirmStage = false;
            var resetBtn = new Button { Content = "恢复默认设置", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
            resetBtn.Click += async (_, _) =>
            {
                if (!resetConfirmStage)
                {
                    resetConfirmStage = true;
                    resetBtn.Content = "再次点击确认重置";
                    return;
                }

                var auth = await App.CurrentApp.FRandomSecurity.TryAuthorizeViaHostAsync(SecurityProtectScope.ResetConfig);
                if (!auth.Authorized)
                {
                    resetBtn.Content = auth.Message;
                    resetConfirmStage = false;
                    return;
                }

                var defaults = new InkGlideSettings { OobeCompleted = true };
                await App.CurrentApp.SettingsService.SaveAsync(defaults);
                resetConfirmStage = false;
                RenderCurrentPage();
            };
            host.Children.Add(CreateActionCard("恢复出厂推荐设置",
                "仅将全部偏好还原为默认值，不会删除已保存的板书和班级名册。",
                resetBtn));
        }
    }

    // 关于与更新

    private void BuildAboutPage(StackPanel host)
    {
        var heroGrid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("Auto,16,*") };
        heroGrid.Children.Add(new BrandLogoIcon
        {
            Width = 56,
            Height = 56,
            VerticalAlignment = VerticalAlignment.Center
        });

        var heroInfo = new StackPanel
        {
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = "InkGlide", FontSize = 22, FontWeight = FontWeight.Bold },
                        new Border
                        {
                            CornerRadius = new CornerRadius(10),
                            Padding = new Thickness(9, 2),
                            Background = ResolveBrush("AccentFillColorDefaultBrush", "#FF0078D4"),
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock
                            {
                                Text = $"v{InkGlideCapabilitiesCatalog.AppVersion}",
                                FontSize = 11.5,
                                FontWeight = FontWeight.SemiBold,
                                Foreground = Brushes.White
                            }
                        }
                    }
                },
                new TextBlock
                {
                    Text = $"轻量级教室屏幕批注、自由白板、视频展台与课堂点名套件 · {App.CurrentApp.Paths.GetStorageModeDisplayName()} · GNU GPLv3",
                    FontSize = 12.5,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                    TextWrapping = TextWrapping.Wrap
                },
                new TextBlock
                {
                    Text = "致谢开源社区与基础设施：ClassIsland、InkCanvasForClass CE、SecRandom、Inkeys、FluentAvalonia 与 SkiaSharp。",
                    FontSize = 12,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };
        Grid.SetColumn(heroInfo, 2);
        heroGrid.Children.Add(heroInfo);

        host.Children.Add(new Border
        {
            Classes = { "settings-card" },
            Padding = new Thickness(20, 18),
            Child = heroGrid
        });

        host.Children.Add(CreateSectionHeader("版本与在线更新日志"));

        var changelogText = new TextBlock
        {
            Text = _onlineChangelogStatus,
            FontSize = 12.5,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
            TextWrapping = TextWrapping.Wrap
        };
        var fetchBtn = new Button { Content = "检查在线更新日志", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
        fetchBtn.Click += async (_, _) =>
        {
            fetchBtn.IsEnabled = false;
            changelogText.Text = "正在获取最新在线更新日志…";
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/Ansoukin/InkGlide/releases/latest");
                req.Headers.UserAgent.ParseAdd($"InkGlide/{InkGlideCapabilitiesCatalog.AppVersion}");
                using var resp = await OnlineChangelogHttp.SendAsync(req);
                if (resp.IsSuccessStatusCode)
                {
                    _onlineChangelogStatus = $"已连接到发布通道，当前运行版本为 InkGlide v{InkGlideCapabilitiesCatalog.AppVersion}。";
                }
                else
                {
                    _onlineChangelogStatus = $"当前版本 v{InkGlideCapabilitiesCatalog.AppVersion} 尚未发布线上版本说明（HTTP {(int)resp.StatusCode}）。";
                }
            }
            catch
            {
                _onlineChangelogStatus = $"当前无法连接网络，暂无法获取在线更新日志（您正在使用 InkGlide v{InkGlideCapabilitiesCatalog.AppVersion}，所有核心教学功能均可离线正常使用）。";
            }

            changelogText.Text = _onlineChangelogStatus;
            fetchBtn.IsEnabled = true;
        };

        host.Children.Add(new Border
        {
            Classes = { "settings-card" },
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new Grid
                    {
                        ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                        Children =
                        {
                            new TextBlock { Text = "在线更新日志", FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                            SetCol(fetchBtn, 1)
                        }
                    },
                    changelogText
                }
            }
        });
    }

    // 通用设置卡片构建辅助

    private StackPanel CreateSectionHeader(string title, string? subtitle = null, bool isFirst = false)
    {
        var stack = new StackPanel
        {
            Spacing = 2,
            Margin = new Thickness(2, isFirst ? 2 : 16, 2, 4)
        };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold
        });
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            stack.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 12,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                TextWrapping = TextWrapping.Wrap
            });
        }
        return stack;
    }

    private Control CreateToggleCard(string title, string description, bool initialValue, Action<bool> onChanged)
    {
        var toggle = new ToggleSwitch
        {
            IsChecked = initialValue,
            OnContent = "开",
            OffContent = "关",
            VerticalAlignment = VerticalAlignment.Center
        };
        toggle.IsCheckedChanged += (_, _) => onChanged(toggle.IsChecked == true);
        return CreateRowCard(title, description, toggle);
    }

    private Control CreateSelectCard(
        string title,
        string description,
        (string Value, string Label)[] options,
        string currentValue,
        Action<string> onChanged)
    {
        var combo = new ComboBox { MinWidth = 224, VerticalAlignment = VerticalAlignment.Center };
        var selectedIdx = 0;
        for (var i = 0; i < options.Length; i++)
        {
            combo.Items.Add(new ComboBoxItem { Content = options[i].Label, Tag = options[i].Value });
            if (string.Equals(options[i].Value, currentValue, StringComparison.OrdinalIgnoreCase))
            {
                selectedIdx = i;
            }
        }

        combo.SelectedIndex = selectedIdx;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: string value })
            {
                onChanged(value);
            }
        };
        return CreateRowCard(title, description, combo);
    }

    private Control CreateSliderCard(
        string title,
        string description,
        double min,
        double max,
        double step,
        double current,
        string format,
        Action<double> onChanged)
    {
        var readout = new TextBlock
        {
            Text = current.ToString(format, CultureInfo.InvariantCulture),
            MinWidth = 58,
            FontSize = 12.5,
            FontWeight = FontWeight.Medium,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            TickFrequency = step,
            IsSnapToTickEnabled = true,
            Value = Math.Clamp(current, min, max),
            Width = 168,
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property != Slider.ValueProperty) return;
            readout.Text = slider.Value.ToString(format, CultureInfo.InvariantCulture);
            onChanged(slider.Value);
        };

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(slider);
        right.Children.Add(readout);
        return CreateRowCard(title, description, right);
    }

    private Control CreateTextCard(string title, string description, string current, Action<string> onCommit)
    {
        var box = new TextBox { Text = current, Width = 186, VerticalAlignment = VerticalAlignment.Center };
        box.LostFocus += (_, _) => onCommit(box.Text ?? string.Empty);
        return CreateRowCard(title, description, box);
    }

    private Control CreateActionCard(string title, string description, Control rightControl) =>
        CreateRowCard(title, description, rightControl);

    private Control CreateShortcutActionCard(string shortcutName, string args, string description)
    {
        var exists = Win32WindowHelper.DesktopShortcutExists(shortcutName);
        var btn = new Button
        {
            Content = exists ? "移除快捷方式" : "创建快捷方式",
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6)
        };
        btn.Click += (_, _) =>
        {
            try
            {
                var next = !Win32WindowHelper.DesktopShortcutExists(shortcutName);
                Win32WindowHelper.SetDesktopShortcut(shortcutName, next, App.CurrentApp.Paths.ExecutablePath, args, description);
                btn.Content = next ? "移除快捷方式" : "创建快捷方式";
            }
            catch
            {
                // 桌面写入受限时忽略。
            }
        };
        return CreateRowCard(shortcutName, description, btn);
    }

    private static FASettingsExpander CreateRowCard(string title, string description, Control rightControl)
    {
        return new FASettingsExpander
        {
            Header = title,
            Description = description,
            IconSource = new FAFontIconSource
            {
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                Glyph = InferSemanticSettingIcon(title)
            },
            Footer = rightControl
        };
    }

    private static string InferSemanticSettingIcon(string title)
    {
        if (title.Contains("语言", StringComparison.Ordinal)) return FluentIcons.LocalLanguageRegular;
        if (title.Contains("更新", StringComparison.Ordinal)) return FluentIcons.ArrowSyncRegular;
        if (title.Contains("口令", StringComparison.Ordinal) || title.Contains("密码", StringComparison.Ordinal) || title.Contains("验证", StringComparison.Ordinal) || title.Contains("保护", StringComparison.Ordinal) || title.Contains("安全", StringComparison.Ordinal)) return FluentIcons.ShieldLockRegular;
        if (title.Contains("快捷方式", StringComparison.Ordinal) || title.Contains("InkGlide", StringComparison.Ordinal)) return FluentIcons.AppFolderRegular;
        if (title.Contains("快捷键", StringComparison.Ordinal) || title.Contains("热键", StringComparison.Ordinal) || title.Contains("截屏", StringComparison.Ordinal)) return FluentIcons.KeyboardRegular;
        if (title.Contains("悬浮球", StringComparison.Ordinal) || title.Contains("外圈", StringComparison.Ordinal) || title.Contains("主栏", StringComparison.Ordinal)) return FluentIcons.TargetRegular;
        if (title.Contains("主题", StringComparison.Ordinal) || title.Contains("浅色", StringComparison.Ordinal) || title.Contains("材质", StringComparison.Ordinal) || title.Contains("底板", StringComparison.Ordinal) || title.Contains("动画", StringComparison.Ordinal)) return FluentIcons.ColorRegular;
        if (title.Contains("画笔", StringComparison.Ordinal) || title.Contains("笔迹", StringComparison.Ordinal) || title.Contains("书写", StringComparison.Ordinal) || title.Contains("断触", StringComparison.Ordinal) || title.Contains("荧光笔", StringComparison.Ordinal)) return FluentIcons.PenRegular;
        if (title.Contains("橡皮", StringComparison.Ordinal) || title.Contains("手掌", StringComparison.Ordinal) || title.Contains("擦", StringComparison.Ordinal)) return FluentIcons.EraserRegular;
        if (title.Contains("图形", StringComparison.Ordinal) || title.Contains("矫正", StringComparison.Ordinal) || title.Contains("撤销", StringComparison.Ordinal)) return FluentIcons.ShapesRegular;
        if (title.Contains("白板", StringComparison.Ordinal) || title.Contains("底纹", StringComparison.Ordinal) || title.Contains("清屏", StringComparison.Ordinal)) return FluentIcons.WhiteboardRegular;
        if (title.Contains("采集", StringComparison.Ordinal) || title.Contains("分辨率", StringComparison.Ordinal) || title.Contains("展台", StringComparison.Ordinal) || title.Contains("拍照", StringComparison.Ordinal) || title.Contains("扫描", StringComparison.Ordinal)) return FluentIcons.CameraRegular;
        if (title.Contains("PPT", StringComparison.OrdinalIgnoreCase) || title.Contains("放映", StringComparison.Ordinal) || title.Contains("翻页", StringComparison.Ordinal) || title.Contains("课件", StringComparison.Ordinal)) return FluentIcons.SlideTextRegular;
        if (title.Contains("点名", StringComparison.Ordinal) || title.Contains("名册", StringComparison.Ordinal) || title.Contains("抽选", StringComparison.Ordinal) || title.Contains("闪抽", StringComparison.Ordinal) || title.Contains("头像", StringComparison.Ordinal)) return FluentIcons.PeopleRegular;
        if (title.Contains("语音", StringComparison.Ordinal) || title.Contains("播报", StringComparison.Ordinal) || title.Contains("音效", StringComparison.Ordinal) || title.Contains("响铃", StringComparison.Ordinal)) return FluentIcons.Speaker2Regular;
        if (title.Contains("计时", StringComparison.Ordinal) || title.Contains("校时", StringComparison.Ordinal) || title.Contains("秒表", StringComparison.Ordinal) || title.Contains("时间", StringComparison.Ordinal)) return FluentIcons.TimerRegular;
        if (title.Contains("帧率", StringComparison.Ordinal) || title.Contains("渲染", StringComparison.Ordinal) || title.Contains("显存", StringComparison.Ordinal)) return FluentIcons.GaugeRegular;
        if (title.Contains("日志", StringComparison.Ordinal) || title.Contains("备份", StringComparison.Ordinal) || title.Contains("保存", StringComparison.Ordinal) || title.Contains("导出", StringComparison.Ordinal) || title.Contains("历史", StringComparison.Ordinal)) return FluentIcons.DocumentRegular;
        if (title.Contains("ClassFabric", StringComparison.OrdinalIgnoreCase) || title.Contains("协同", StringComparison.Ordinal) || title.Contains("课表", StringComparison.Ordinal) || title.Contains("层叠", StringComparison.Ordinal)) return FluentIcons.PlugConnectedRegular;
        if (title.Contains("冲突", StringComparison.Ordinal) || title.Contains("置顶", StringComparison.Ordinal) || title.Contains("校验", StringComparison.Ordinal) || title.Contains("编排", StringComparison.Ordinal)) return FluentIcons.ShieldCheckmarkRegular;
        return FluentIcons.OptionsRegular;
    }

    private static T SetCol<T>(T control, int col) where T : Control
    {
        Grid.SetColumn(control, col);
        return control;
    }
}
