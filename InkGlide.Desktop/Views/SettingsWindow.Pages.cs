using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Controls;
using InkGlide.Core.Models;
using InkGlide.Core.Suite;
using InkGlide.Desktop.Controls;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 设置中心各一级页与面包屑二级子页的内容路由与构建逻辑。
/// </summary>
public sealed partial class SettingsWindow
{
    private static readonly HttpClient OnlineChangelogHttp = new() { Timeout = TimeSpan.FromSeconds(6) };

    private void BuildPageBody(string pageId, string? subPageId, StackPanel host, StackPanel headerActions)
    {
        switch (pageId)
        {
            case "account":
                BuildAccountPage(host, headerActions);
                break;
            case "statistics":
                BuildStatisticsRoute(subPageId, host, headerActions);
                break;
            case "appearance":
                BuildAppearanceRoute(subPageId, host);
                break;
            case "ink":
                BuildInkRoute(subPageId, host);
                break;
            case "ppt":
                BuildPptRoute(subPageId, host);
                break;
            case "booth":
                BuildBoothRoute(subPageId, host);
                break;
            case "tools":
                BuildToolsRoute(subPageId, host);
                break;
            case "window":
                BuildWindowRoute(subPageId, host);
                break;
            case "system":
                BuildSystemRoute(subPageId, host);
                break;
            case "about":
                BuildAboutPage(host, headerActions);
                break;
        }
    }

    // 外观与悬浮栏

    private void BuildAppearanceRoute(string? subPageId, StackPanel host)
    {
        var s = CurrentSettings;

        if (subPageId == "toolbar-layout")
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
            return;
        }

        if (subPageId == "radial-ball")
        {
            host.Children.Add(CreateSectionHeader("环形悬浮球参数", isFirst: true));

            host.Children.Add(CreateSliderCard("悬浮球直径",
                "教室触控大屏推荐 56–68 像素。",
                44, 80, 2, s.RadialBallSizeDip, "0 px",
                v => SaveSetting("appearance.radial.ballSizeDip", m => m.RadialBallSizeDip = (int)Math.Round(v)),
                FluentIcons.TargetRegular));

            host.Children.Add(CreateSliderCard("外圈工具盘展开半径",
                "调节外圈功能按钮距离中心圆球的展开宽度。",
                84, 148, 2, s.RadialRingRadiusDip, "0 px",
                v => SaveSetting("appearance.radial.ringRadiusDip", m => m.RadialRingRadiusDip = (int)Math.Round(v)),
                FluentIcons.TargetRegular));

            host.Children.Add(CreateSliderCard("闲置时的淡化不透明度",
                "未操作时自动半透明减少遮挡，触碰即刻清晰。",
                0.35, 1.00, 0.05, s.RadialIdleOpacity, "P0",
                v => SaveSetting("appearance.radial.idleOpacity", m => m.RadialIdleOpacity = v),
                FluentIcons.ColorRegular));

            var behaviorExp = CreateSelectCard("拖动松手后的停靠方式",
                "默认自由停靠，拖动到哪就停在哪。",
                [
                    (nameof(RadialEdgeSnapMode.Free), "自由停靠（推荐）"),
                    (nameof(RadialEdgeSnapMode.SnapFull), "拖近屏边时贴边吸附"),
                    (nameof(RadialEdgeSnapMode.SnapHalfPeek), "拖近屏边时半藏露半圆")
                ],
                s.RadialEdgeSnapMode.ToString(),
                val => SaveSetting("appearance.radial.edgeSnapMode", m => m.RadialEdgeSnapMode = Enum.Parse<RadialEdgeSnapMode>(val)),
                FluentIcons.PanelLeftRegular);
            behaviorExp.IsExpanded = true;
            behaviorExp.Items.Add(CreateToggleSubItem(
                FluentIcons.TargetRegular,
                "点击外圈工具后自动收拢",
                "选完画笔或橡皮后立即收起外圈，不遮挡课件。",
                s.RadialAutoCollapseOnAction,
                v => SaveSetting("appearance.radial.autoCollapseOnAction", m => m.RadialAutoCollapseOnAction = v)));
            behaviorExp.Items.Add(CreateToggleSubItem(
                FluentIcons.SlideTextRegular,
                "幻灯片放映时保持环形悬浮球",
                "关闭后将在放映幻灯片时自动切回底部条状批注栏。",
                s.RadialKeepInPptSlideshow,
                v => SaveSetting("appearance.radial.keepInPptSlideshow", m => m.RadialKeepInPptSlideshow = v)));
            host.Children.Add(behaviorExp);

            host.Children.Add(CreateSelectCard("贴近屏幕边缘时的展开方式",
                "保证靠边展开时每个外圈按钮都完整留在屏幕内。",
                [
                    (nameof(RadialEdgeExpandPolicy.ShiftInsideFullRing), "向屏内微移并保持完整圆盘（推荐）"),
                    (nameof(RadialEdgeExpandPolicy.HalfFanArc), "沿屏边呈半圆扇形展开")
                ],
                s.RadialEdgeExpandPolicy.ToString(),
                val => SaveSetting("appearance.radial.edgeExpandPolicy", m => m.RadialEdgeExpandPolicy = Enum.Parse<RadialEdgeExpandPolicy>(val)),
                FluentIcons.PanelLeftRegular));

            host.Children.Add(CreateSectionHeader("外圈 6–8 槽位可视化编辑"));
            var wheelEditor = new RadialSlotWheelEditor();
            wheelEditor.LoadSlots(s.RadialSlots);
            wheelEditor.SlotsChanged += updatedSlots =>
                SaveSetting("appearance.radial.slots", m => m.RadialSlots = [.. updatedSlots]);
            host.Children.Add(wheelEditor);
            return;
        }

        if (subPageId == "whiteboard-look")
        {
            var preview = new WhiteboardAppearancePreviewControl
            {
                Height = 236,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                BackgroundPreset = s.WhiteboardDefaultBg,
                GridPreset = s.WhiteboardDefaultGrid,
                ShowClock = s.WhiteboardShowClock,
                ShowQuote = s.WhiteboardShowQuote
            };

            host.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                BoxShadow = ResolveCardElevationShadow(),
                Margin = new Thickness(0, 0, 0, 6),
                Child = preview
            });

            host.Children.Add(CreateSectionHeader("底板与学科底纹"));

            host.Children.Add(CreateSelectCard("默认底板颜色",
                "经典护眼墨绿黑板适合长时间板书讲解。",
                [
                    (nameof(WhiteboardBackgroundPreset.ClassicChalkGreen), "经典护眼墨绿黑板（推荐）"),
                    (nameof(WhiteboardBackgroundPreset.PureWhite), "纯净白板"),
                    (nameof(WhiteboardBackgroundPreset.WarmEyeCare), "暖色护眼纸张"),
                    (nameof(WhiteboardBackgroundPreset.DeepDark), "深邃暗夜板")
                ],
                s.WhiteboardDefaultBg.ToString(),
                val =>
                {
                    var preset = Enum.Parse<WhiteboardBackgroundPreset>(val);
                    preview.BackgroundPreset = preset;
                    SaveSetting("appearance.whiteboardDefaultBg", m => m.WhiteboardDefaultBg = preset);
                },
                FluentIcons.WhiteboardRegular));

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
                val =>
                {
                    var grid = Enum.Parse<WhiteboardGridPreset>(val);
                    preview.GridPreset = grid;
                    SaveSetting("appearance.whiteboardDefaultGrid", m => m.WhiteboardDefaultGrid = grid);
                },
                FluentIcons.ShapesRegular));

            host.Children.Add(CreateToggleCard("白板左上角显示时间与日期",
                "默认隐藏保持简洁黑板；开启后以半透明文字显示当前时间。",
                s.WhiteboardShowClock,
                v =>
                {
                    preview.ShowClock = v;
                    SaveSetting("appearance.whiteboardShowClock", m => m.WhiteboardShowClock = v);
                },
                FluentIcons.ClockRegular));

            host.Children.Add(CreateToggleCard("白板右上角显示励志名言",
                "默认隐藏；开启后在右上角展示课堂励志名句水印。",
                s.WhiteboardShowQuote,
                v =>
                {
                    preview.ShowQuote = v;
                    SaveSetting("appearance.whiteboardShowQuote", m => m.WhiteboardShowQuote = v);
                },
                FluentIcons.SparkleRegular));
            return;
        }

        // 外观与悬浮栏一级页：主栏形态 + 主题材质 + 二级钻入卡片
        host.Children.Add(CreateSectionHeader("桌面主栏形态与尺寸", isFirst: true));

        var modeCard = CreateSelectCard("主栏交互形态",
            "在经典条状批注栏与环形悬浮球之间随时切换，立即生效。",
            [
                (nameof(ToolbarMode.ClassicBar), "经典条状批注栏（默认）"),
                (nameof(ToolbarMode.RadialBall), "环形悬浮球")
            ],
            s.ToolbarMode.ToString(),
            val => SaveSetting("appearance.toolbarMode", m => m.ToolbarMode = Enum.Parse<ToolbarMode>(val), rebuildPage: true),
            FluentIcons.TargetRegular);
        modeCard.Items.Add(CreateSliderSubItem(
            FluentIcons.ArrowUpRightRegular,
            "主栏缩放比例",
            "根据教室大屏尺寸调节按钮与图标大小。",
            0.75, 1.80, 0.05, s.ToolbarScale, "0.00×",
            v => SaveSetting("appearance.toolbarScale", m => m.ToolbarScale = v)));
        modeCard.Items.Add(CreateSliderSubItem(
            FluentIcons.ColorRegular,
            "主栏不透明度",
            "调节批注栏与展开菜单的透底清晰度。",
            0.50, 1.00, 0.02, s.ToolbarOpacity, "P0",
            v => SaveSetting("appearance.toolbarOpacity", m => m.ToolbarOpacity = v)));
        modeCard.Items.Add(CreateToggleSubItem(
            FluentIcons.PanelLeftRegular,
            "从屏幕边缘向内轻滑唤出",
            "收拢批注栏后，在屏幕边缘向内轻滑即可立刻唤出。",
            s.EdgeSwipeWakeEnabled,
            v => SaveSetting("appearance.edgeSwipeWakeEnabled", m => m.EdgeSwipeWakeEnabled = v)));
        host.Children.Add(modeCard);

        host.Children.Add(CreateSelectCard("条状栏收拢后的外观",
            "推荐使用高对比清晰胶囊柄，讲课时一眼即可找到并重新展开。",
            [
                (nameof(ToolbarFoldStyle.ClearCapsule), "清晰胶囊柄（默认 · 易寻找）"),
                (nameof(ToolbarFoldStyle.DualSideEdge), "左右双侧贴边手柄"),
                (nameof(ToolbarFoldStyle.EdgeMinimal), "极简隐藏边条")
            ],
            s.FoldStyle.ToString(),
            val => SaveSetting("appearance.foldStyle", m => m.FoldStyle = Enum.Parse<ToolbarFoldStyle>(val)),
            FluentIcons.PanelLeftRegular));

        host.Children.Add(CreateSelectCard("条状栏默认停靠位置",
            "下次启动时停靠在屏幕的默认区域。",
            [
                (nameof(ToolbarPlacement.BottomCenter), "屏幕底部居中（默认）"),
                (nameof(ToolbarPlacement.BottomLeft), "屏幕左下角"),
                (nameof(ToolbarPlacement.BottomRight), "屏幕右下角"),
                (nameof(ToolbarPlacement.FloatingFree), "记住上次拖动位置")
            ],
            s.StartupPlacement.ToString(),
            val => SaveSetting("appearance.startupPlacement", m => m.StartupPlacement = Enum.Parse<ToolbarPlacement>(val)),
            FluentIcons.DesktopRegular));

        host.Children.Add(CreateSelectCard("白板与展台的退出按钮位置",
            "兼顾习惯从左下角退出和从底部中间退出的不同老师。",
            [
                (nameof(ExitButtonLayout.BothBottomLeftAndCenter), "左下角与底部居中同时显示（默认）"),
                (nameof(ExitButtonLayout.CenterOnly), "仅底部居中"),
                (nameof(ExitButtonLayout.BottomLeftOnly), "仅左下角")
            ],
            s.ExitButtonLayout.ToString(),
            val => SaveSetting("appearance.exitButtonLayout", m => m.ExitButtonLayout = Enum.Parse<ExitButtonLayout>(val)),
            FluentIcons.DismissSquareRegular));

        host.Children.Add(CreateSectionHeader("组件编排与专属外观"));

        var visibleCount = s.ToolbarVisibleTools.Count(id => !string.Equals(id, "separator", StringComparison.OrdinalIgnoreCase));
        host.Children.Add(CreateDrillCard(
            FluentIcons.AppsListRegular,
            "批注栏组件编排",
            "自由拖拽排序、增删桌面批注栏按钮，并管理多套课堂布局方案。",
            () => NavigateToRoute("appearance", "toolbar-layout"),
            $"方案「{s.ToolbarActiveProfile}」· {visibleCount} 项"));

        host.Children.Add(CreateDrillCard(
            FluentIcons.TargetRegular,
            "环形悬浮球与槽位",
            "调节悬浮球直径、展开半径、靠边策略并定制外圈 6–8 个快捷工具。",
            () => NavigateToRoute("appearance", "radial-ball"),
            $"{s.RadialSlots.Count} 个槽位"));

        host.Children.Add(CreateDrillCard(
            FluentIcons.WhiteboardRegular,
            "自由白板默认外观",
            "配置默认黑板/白板底色、学科底纹以及左上角时钟与名言显示。",
            () => NavigateToRoute("appearance", "whiteboard-look")));

        host.Children.Add(CreateSectionHeader("主题、材质与动效"));

        var themeCard = CreateSelectCard("浅色与深色模式",
            "未跟随课表端时使用的独立主题模式。",
            [
                (nameof(AppThemeMode.FollowSystem), "跟随系统主题"),
                (nameof(AppThemeMode.Light), "浅色模式"),
                (nameof(AppThemeMode.Dark), "深色模式")
            ],
            s.ThemeMode.ToString(),
            val => SaveSetting("appearance.themeMode", m => m.ThemeMode = Enum.Parse<AppThemeMode>(val)),
            FluentIcons.ColorRegular);
        themeCard.Items.Add(CreateToggleSubItem(
            FluentIcons.PlugConnectedRegular,
            "跟随 ClassFabric 主题与强调色",
            "联机时自动同步浅色/深色外观与强调色。",
            s.FollowHostTheme,
            v => SaveSetting("appearance.followHostTheme", m => m.FollowHostTheme = v)));
        themeCard.Items.Add(CreateToggleSubItem(
            FluentIcons.SparkleRegular,
            "启用过渡与回弹动画",
            "在老旧教学一体机上关闭可进一步减轻图形负载。",
            s.AnimationsEnabled,
            v => SaveSetting("appearance.animationsEnabled", m => m.AnimationsEnabled = v)));
        host.Children.Add(themeCard);

        host.Children.Add(CreateSelectCard("窗口背景材质",
            "控制设置中心与工具窗的背景透光风格。",
            [
                (nameof(WindowBackdropStyle.Mica), "柔和云母 Mica（推荐）"),
                (nameof(WindowBackdropStyle.Acrylic), "毛玻璃亚克力"),
                (nameof(WindowBackdropStyle.Solid), "纯色实底")
            ],
            s.BackdropStyle.ToString(),
            val => SaveSetting("appearance.backdropStyle", m => m.BackdropStyle = Enum.Parse<WindowBackdropStyle>(val)),
            FluentIcons.ColorBackgroundRegular));
    }

    // 绘制与白板

    private void BuildInkRoute(string? subPageId, StackPanel host)
    {
        var s = CurrentSettings;

        if (subPageId == "touch-eraser")
        {
            host.Children.Add(CreateSectionHeader("红外触控大屏优化", isFirst: true));

            host.Children.Add(CreateToggleCard("大屏书写断触自动接续",
                "遇到触控框短时丢帧或轻微抬笔时自动缝合断点，减少断线。",
                s.TouchReconnectEnabled, v => SaveSetting("ink.touchReconnectEnabled", m => m.TouchReconnectEnabled = v),
                FluentIcons.PenRegular));

            host.Children.Add(CreateSectionHeader("黑板擦与手掌擦除"));

            var palmPreview = new PalmAreaPreviewControl
            {
                Height = 116,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ThresholdMm2 = s.PalmAreaThresholdMm2,
                IsDarkTheme = IsDarkTheme
            };

            var palmCard = CreateToggleCard("手掌黑板擦（按真实手掌面积识别）",
                "直接用手背或掌心贴屏擦除板书，不受屏幕分辨率变化影响。",
                s.PalmEraserEnabled, v => SaveSetting("ink.palmEraserEnabled", m => m.PalmEraserEnabled = v, rebuildPage: true),
                FluentIcons.EraserRegular);
            if (s.PalmEraserEnabled)
            {
                host.Children.Add(palmPreview);
                palmCard.IsExpanded = true;
                palmCard.Items.Add(CreateSliderSubItem(
                    FluentIcons.GaugeRegular,
                    "手掌识别面积阈值",
                    "调大可避免粗手指误触发，调小可让小手掌更灵敏触发。",
                    150, 1500, 10, s.PalmAreaThresholdMm2, "0 mm²",
                    v =>
                    {
                        palmPreview.ThresholdMm2 = v;
                        SaveSetting("ink.palmAreaThresholdMm2", m => m.PalmAreaThresholdMm2 = v);
                    }));
            }
            host.Children.Add(palmCard);

            host.Children.Add(CreateToggleCard("快速来回涂抹擦除（笔速橡皮）",
                "书写状态下用笔尖高速左右来回涂抹即可抹掉局部笔迹（默认关闭）。",
                s.SpeedEraserEnabled, v => SaveSetting("ink.speedEraserEnabled", m => m.SpeedEraserEnabled = v),
                FluentIcons.EraserRegular));

            host.Children.Add(CreateToggleCard("擦完后自动切回画笔",
                "使用橡皮擦除后静置片刻自动恢复书写状态。",
                s.EraserAutoSwitchBack, v => SaveSetting("ink.eraserAutoSwitchBack", m => m.EraserAutoSwitchBack = v),
                FluentIcons.PenRegular));
            return;
        }

        if (subPageId == "shapes-save")
        {
            host.Children.Add(CreateSectionHeader("手绘智能图形矫正", "兼顾数学作图效率，避免随手圈画误变几何图形", isFirst: true));

            var shapeCard = CreateSelectCard("图形矫正触发方式",
                "推荐「笔尾停顿触发」：随手圈画不受影响，需要画标准直线或圆时停顿片刻即刻拉正。",
                [
                    (nameof(ShapeSnapMode.HoldToSnap), "笔尾停顿触发（推荐）"),
                    (nameof(ShapeSnapMode.AutoOnLift), "抬笔自动矫正"),
                    (nameof(ShapeSnapMode.Off), "关闭自动矫正")
                ],
                s.ShapeSnapMode.ToString(),
                val => SaveSetting("ink.shapeSnapMode", m => m.ShapeSnapMode = Enum.Parse<ShapeSnapMode>(val), rebuildPage: true),
                FluentIcons.ShapesRegular);
            if (s.ShapeSnapMode == ShapeSnapMode.HoldToSnap)
            {
                shapeCard.IsExpanded = true;
                shapeCard.Items.Add(CreateSliderSubItem(
                    FluentIcons.TimerRegular,
                    "笔尾停顿触发时长",
                    "画完线条后笔尖在终点停留达到该时长即自动拉正。",
                    200, 800, 25, s.ShapeHoldDelayMs, "0 毫秒",
                    v => SaveSetting("ink.shapeHoldDelayMs", m => m.ShapeHoldDelayMs = (int)Math.Round(v))));
            }
            shapeCard.Items.Add(CreateToggleSubItem(
                FluentIcons.ArrowResetRegular,
                "首次撤销先还原原始手绘",
                "图形被误矫正时点一次撤销即可还原成原始手写笔迹，再点一次才删除。",
                s.TwoStageUndoForSnapped,
                v => SaveSetting("ink.twoStageUndoForSnapped", m => m.TwoStageUndoForSnapped = v)));
            host.Children.Add(shapeCard);

            host.Children.Add(CreateSectionHeader("画布交互与板书保存"));

            host.Children.Add(CreateToggleCard("一键清屏时保留已插入的图片",
                "擦空整页手写板书时，保护已贴入的试卷照片与题目截图不被删掉。",
                s.ClearKeepsInsertedImages, v => SaveSetting("ink.clearKeepsInsertedImages", m => m.ClearKeepsInsertedImages = v),
                FluentIcons.WhiteboardRegular));

            host.Children.Add(CreateToggleCard("画布漫游拖拽惯性",
                "触控屏拖动画布松手后平滑减速（鼠标拖拽保持即停）。",
                s.PanInertiaEnabled, v => SaveSetting("ink.panInertia.enabled", m => m.PanInertiaEnabled = v),
                FluentIcons.ShapesRegular));

            host.Children.Add(CreateToggleCard("自动增量保存板书与批注",
                "定时保存为通用板书文件，防止教室突然断电丢失授课内容。",
                s.AutoSaveEnabled, v => SaveSetting("ink.autoSaveEnabled", m => m.AutoSaveEnabled = v),
                FluentIcons.DocumentRegular));

            host.Children.Add(CreateToggleCard("意外中断后自动恢复未存板书",
                "若软件异常关闭，下次启动时主动提示一键恢复上次板书。",
                s.CrashRecoveryEnabled, v => SaveSetting("ink.crashRecoveryEnabled", m => m.CrashRecoveryEnabled = v),
                FluentIcons.HistoryRegular));

            host.Children.Add(CreateSelectCard("快速导出默认格式",
                "在白板或工具菜单中点击快速导出时的默认文件类型。",
                [
                    (nameof(QuickExportFormat.Png), "PNG 高清图片"),
                    (nameof(QuickExportFormat.Pdf), "PDF 多页文档"),
                    (nameof(QuickExportFormat.UInk), "可再编辑板书文件 (.uink)")
                ],
                s.DefaultExportFormat.ToString(),
                val => SaveSetting("ink.defaultExportFormat", m => m.DefaultExportFormat = Enum.Parse<QuickExportFormat>(val)),
                FluentIcons.DocumentRegular));
            return;
        }

        // 绘制与白板一级页
        host.Children.Add(CreateSectionHeader("场景预设与笔迹手感", isFirst: true));

        host.Children.Add(CreateSelectCard("书写设备预设",
            "切换预设将同步调整平滑度、预测强度与手掌擦阈值。",
            [
                (nameof(DevicePresetKind.ClassroomTouchBoard), "教室触控大屏标准预设（推荐）"),
                (nameof(DevicePresetKind.MinimalClean), "极简纯净批注预设"),
                (nameof(DevicePresetKind.DesktopTablet), "桌面数位板预设")
            ],
            s.DevicePreset.ToString(),
            val => SaveSetting("ink.devicePreset", m => InkGlidePresetCatalog.ApplyPreset(m, Enum.Parse<DevicePresetKind>(val)), rebuildPage: true),
            FluentIcons.PenRegular));

        host.Children.Add(CreateSliderCard("笔迹平滑强度",
            "滤除红外触控框轻微抖动，设为 0 则保留完全原始轨迹。",
            0.0, 1.0, 0.05, s.SmoothingStrength, "P0",
            v => SaveSetting("ink.smoothingStrength", m => m.SmoothingStrength = v),
            FluentIcons.PenRegular));

        host.Children.Add(CreateSelectCard("书写跟手预测",
            "提前预测笔尖落点，让大屏快速板书更加跟手。",
            [
                (nameof(InkPredictionLevel.Off), "关闭"),
                (nameof(InkPredictionLevel.Conservative), "保守"),
                (nameof(InkPredictionLevel.Balanced), "均衡（推荐）"),
                (nameof(InkPredictionLevel.Aggressive), "超低延迟")
            ],
            s.PredictionLevel.ToString(),
            val => SaveSetting("ink.predictionLevel", m => m.PredictionLevel = Enum.Parse<InkPredictionLevel>(val)),
            FluentIcons.FlashRegular));

        host.Children.Add(CreateToggleCard("荧光笔重复涂抹不发黑",
            "在同一行重点文字上反复标记时保持通透均匀，不糊底。",
            s.HighlighterNoOverlap, v => SaveSetting("ink.highlighterNoOverlap", m => m.HighlighterNoOverlap = v),
            FluentIcons.ColorRegular));

        host.Children.Add(CreateSectionHeader("触控、图形与板书存档"));

        host.Children.Add(CreateDrillCard(
            FluentIcons.EraserRegular,
            "触控防断触与手掌擦",
            "大屏断触自动接续、物理手掌面积识别阈值、笔速橡皮与自动切回画笔。",
            () => NavigateToRoute("ink", "touch-eraser"),
            s.PalmEraserEnabled ? $"手掌擦 {s.PalmAreaThresholdMm2:0} mm²" : "手掌擦已关闭"));

        host.Children.Add(CreateDrillCard(
            FluentIcons.ShapesRegular,
            "图形矫正与板书保存",
            "手绘图形拉直触发方式、清屏留图、增量自动保存与默认导出格式。",
            () => NavigateToRoute("ink", "shapes-save"),
            s.AutoSaveEnabled ? "自动保存已开启" : "手动保存"));
    }

    // PPT 与放映

    private void BuildPptRoute(string? subPageId, StackPanel host)
    {
        var s = CurrentSettings;

        if (subPageId == "flip-bars")
        {
            var flipPreview = new PptFlipBarsPreviewControl
            {
                Height = 196,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ShowLeftBottom = s.PptShowBottomFlipButtons && s.PptShowLeftBottomBar,
                ShowRightBottom = s.PptShowBottomFlipButtons && s.PptShowRightBottomBar,
                ShowLeftSide = s.PptShowMiddleFlipButtons && s.PptShowLeftSideBar,
                ShowRightSide = s.PptShowMiddleFlipButtons && s.PptShowRightSideBar,
                ShowPageNumber = s.PptNavBarShowPageNumber,
                DarkCardBackground = s.PptNavBarDarkBackground,
                BarOpacity = s.PptFlipButtonsOpacity,
                IsAppDarkTheme = IsDarkTheme
            };

            void SyncFlipPreview()
            {
                var cur = CurrentSettings;
                flipPreview.ShowLeftBottom = cur.PptShowBottomFlipButtons && cur.PptShowLeftBottomBar;
                flipPreview.ShowRightBottom = cur.PptShowBottomFlipButtons && cur.PptShowRightBottomBar;
                flipPreview.ShowLeftSide = cur.PptShowMiddleFlipButtons && cur.PptShowLeftSideBar;
                flipPreview.ShowRightSide = cur.PptShowMiddleFlipButtons && cur.PptShowRightSideBar;
                flipPreview.ShowPageNumber = cur.PptNavBarShowPageNumber;
                flipPreview.DarkCardBackground = cur.PptNavBarDarkBackground;
                flipPreview.BarOpacity = cur.PptFlipButtonsOpacity;
            }

            host.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                BoxShadow = ResolveCardElevationShadow(),
                Margin = new Thickness(0, 0, 0, 6),
                Child = flipPreview
            });

            host.Children.Add(CreateSectionHeader("方位与开关"));

            var bottomExp = CreateToggleCard("启用底部翻页条",
                "放映时在屏幕左下角与右下角显示横向翻页条与页码。",
                s.PptShowBottomFlipButtons, v =>
                {
                    SaveSetting("ppt.showBottomFlipButtons", m => m.PptShowBottomFlipButtons = v);
                    SyncFlipPreview();
                },
                FluentIcons.SlideTextRegular);
            bottomExp.IsExpanded = s.PptShowBottomFlipButtons;
            bottomExp.Items.Add(CreateToggleSubItem(FluentIcons.ChevronLeftRegular, "显示左下角翻页条", "底部左侧水平翻页与选页入口。",
                s.PptShowLeftBottomBar, v =>
                {
                    SaveSetting("ppt.showLeftBottomBar", m => m.PptShowLeftBottomBar = v);
                    SyncFlipPreview();
                }));
            bottomExp.Items.Add(CreateToggleSubItem(FluentIcons.ChevronRightRegular, "显示右下角翻页条", "底部右侧水平翻页与选页入口。",
                s.PptShowRightBottomBar, v =>
                {
                    SaveSetting("ppt.showRightBottomBar", m => m.PptShowRightBottomBar = v);
                    SyncFlipPreview();
                }));
            host.Children.Add(bottomExp);

            var sideExp = CreateToggleCard("启用两侧中部翻页条",
                "方便站在大屏左右两侧讲解时顺手上下翻页，顶部手柄支持上下拖动调高。",
                s.PptShowMiddleFlipButtons, v =>
                {
                    SaveSetting("ppt.showMiddleFlipButtons", m => m.PptShowMiddleFlipButtons = v);
                    SyncFlipPreview();
                },
                FluentIcons.PanelLeftRegular);
            sideExp.IsExpanded = s.PptShowMiddleFlipButtons;
            sideExp.Items.Add(CreateToggleSubItem(FluentIcons.ChevronLeftRegular, "显示左侧中部翻页条", "屏幕左缘竖向翻页条。",
                s.PptShowLeftSideBar, v =>
                {
                    SaveSetting("ppt.showLeftSideBar", m => m.PptShowLeftSideBar = v);
                    SyncFlipPreview();
                }));
            sideExp.Items.Add(CreateToggleSubItem(FluentIcons.ChevronRightRegular, "显示右侧中部翻页条", "屏幕右缘竖向翻页条。",
                s.PptShowRightSideBar, v =>
                {
                    SaveSetting("ppt.showRightSideBar", m => m.PptShowRightSideBar = v);
                    SyncFlipPreview();
                }));
            sideExp.Items.Add(CreateToggleSubItem(FluentIcons.HistoryRegular, "记忆两侧翻页条拖动高度", "保存手动拖动调整后的左右翻页条垂直位置。",
                s.PptFlipButtonsRememberPos, v => SaveSetting("ppt.flipButtonsRememberPos", m => m.PptFlipButtonsRememberPos = v)));
            host.Children.Add(sideExp);

            host.Children.Add(CreateSectionHeader("外观与翻页交互"));

            var visualExp = CreateSliderCard("翻页条缩放比例",
                "按教室屏幕尺寸缩放四方位翻页条。",
                0.60, 2.00, 0.05, s.PptFlipButtonsScale, "0.00×",
                v => SaveSetting("ppt.flipButtonsScale", m => m.PptFlipButtonsScale = v),
                FluentIcons.ColorRegular);
            visualExp.IsExpanded = true;
            visualExp.Items.Add(CreateSliderSubItem(FluentIcons.EyeRegular, "翻页条不透明度", "降低数值可减少对课件边缘文字的遮挡，展开选页时自动恢复清晰。",
                0.30, 1.00, 0.05, s.PptFlipButtonsOpacity, "P0",
                v =>
                {
                    SaveSetting("ppt.flipButtonsOpacity", m => m.PptFlipButtonsOpacity = v);
                    SyncFlipPreview();
                }));
            visualExp.Items.Add(CreateToggleSubItem(FluentIcons.DocumentRegular, "在翻页条中显示页码", "显示「当前页 / 总页数」，点击可原地展开缩略图选页。",
                s.PptNavBarShowPageNumber, v =>
                {
                    SaveSetting("ppt.navBarShowPageNumber", m => m.PptNavBarShowPageNumber = v);
                    SyncFlipPreview();
                }));
            visualExp.Items.Add(CreateToggleSubItem(FluentIcons.WeatherMoonRegular, "翻页条使用深色卡片外观", "强制以深灰实底呈现；关闭时跟随应用浅色/深色主题。",
                s.PptNavBarDarkBackground, v =>
                {
                    SaveSetting("ppt.navBarDarkBackground", m => m.PptNavBarDarkBackground = v);
                    SyncFlipPreview();
                }));
            visualExp.Items.Add(CreateToggleSubItem(FluentIcons.SparkleRegular, "无操作时自动淡化翻页条", "几秒未点击后淡化，触碰即刻恢复清晰。",
                s.PptFlipButtonsIdleFade, v => SaveSetting("ppt.flipButtonsIdleFade", m => m.PptFlipButtonsIdleFade = v)));
            host.Children.Add(visualExp);

            host.Children.Add(CreateToggleCard("点击页码原地展开选页与缩略图预览",
                "从当前翻页条卡片内直接展开幻灯片列表，一键跳转至任意页。",
                s.PptLongPressFlipJumpPage, v => SaveSetting("ppt.longPressFlipJumpPage", m => m.PptLongPressFlipJumpPage = v),
                FluentIcons.AppsRegular));

            host.Children.Add(CreateToggleCard("长按翻页按钮连续翻页",
                "按住上一页或下一页不放时自动连续翻阅长课件。",
                s.PptNavBarLongPressContinuousFlip, v => SaveSetting("ppt.navBarLongPressContinuousFlip", m => m.PptNavBarLongPressContinuousFlip = v),
                FluentIcons.PlayRegular));

            host.Children.Add(CreateToggleCard("支持屏幕左右滑动翻页",
                "鼠标模式下在画面左右轻滑即可切换幻灯片（默认关闭防误触）。",
                s.PptTouchSwipeFlipEnabled, v => SaveSetting("ppt.touchSwipeFlipEnabled", m => m.PptTouchSwipeFlipEnabled = v),
                FluentIcons.ArrowLeftRegular));

            var resetSidePosBtn = new Button { Content = "恢复居中", Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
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
                resetSidePosBtn,
                FluentIcons.ArrowResetRegular));
            return;
        }

        // PPT 与放映一级页
        host.Children.Add(CreateSectionHeader("放映识别与联动", isFirst: true));

        host.Children.Add(CreateToggleCard("启用 PowerPoint / WPS 放映联动",
            "自动感知幻灯片全屏放映状态，无需向办公软件安装额外插件。",
            s.PptEnabled, v => SaveSetting("ppt.enabled", m => m.PptEnabled = v),
            FluentIcons.SlideTextRegular));

        host.Children.Add(CreateSelectCard("放映识别方式",
            "默认自动择优；若个别精简版 WPS 无法识别页码可切换兼容模式。",
            [
                (nameof(PptLinkMode.Auto), "自动择优（推荐）"),
                (nameof(PptLinkMode.RotComOnly), "深度联动（优先获取精确页码）"),
                (nameof(PptLinkMode.WindowFallback), "基础窗口兼容模式")
            ],
            s.PptLinkMode.ToString(),
            val => SaveSetting("ppt.linkMode", m => m.PptLinkMode = Enum.Parse<PptLinkMode>(val)),
            FluentIcons.PlugConnectedRegular));

        host.Children.Add(CreateSectionHeader("批注衔接与翻页条"));

        var inkLinkExp = CreateToggleCard("翻页时按页独立记忆批注",
            "翻回上一页幻灯片时自动还原该页之前的圈画笔记。",
            s.PptSaveInkPerSlide, v => SaveSetting("ppt.saveInkPerSlide", m => m.PptSaveInkPerSlide = v),
            FluentIcons.PenRegular);
        inkLinkExp.Items.Add(CreateToggleSubItem(FluentIcons.PenRegular, "展开批注栏时自动切入画笔", "放映期间点开批注栏即可直接落笔圈画，避免误触画面翻页。",
            s.PptAutoEnterPenOnExpand, v => SaveSetting("ppt.autoEnterPenOnExpand", m => m.PptAutoEnterPenOnExpand = v)));
        inkLinkExp.Items.Add(CreateToggleSubItem(FluentIcons.PanelLeftRegular, "放映时批注栏自动停靠至屏幕底部", "保持课件视野整洁；若启用了环形悬浮球则遵循其独立开关。",
            s.PptAutoDockToolbarOnSlideshow, v => SaveSetting("ppt.autoDockToolbarOnSlideshow", m => m.PptAutoDockToolbarOnSlideshow = v)));
        inkLinkExp.Items.Add(CreateToggleSubItem(FluentIcons.ShieldCheckmarkRegular, "避免与课件自带画笔冲突", "检测到放映界面误启自带墨迹时自动切回指针，防止双层笔迹重叠。",
            s.PptAutoTakeoverNativeAnnotation, v => SaveSetting("ppt.autoTakeoverNativeAnnotation", m => m.PptAutoTakeoverNativeAnnotation = v)));
        inkLinkExp.Items.Add(CreateToggleSubItem(FluentIcons.HistoryRegular, "记住上次放映页码并提示跳转", "再次放映同一份课件时自动询问是否跳回上次讲解到的页码。",
            s.PptRememberLastPage, v => SaveSetting("ppt.rememberLastPage", m => m.PptRememberLastPage = v)));
        inkLinkExp.Items.Add(CreateToggleSubItem(FluentIcons.InfoRegular, "进入放映时弹出顶部轻提示", "首次识别到幻灯片进入全屏放映时显示简短胶囊提醒。",
            s.PptShowSlideshowEntryToast, v => SaveSetting("ppt.showSlideshowEntryToast", m => m.PptShowSlideshowEntryToast = v)));
        host.Children.Add(inkLinkExp);

        host.Children.Add(CreateSelectCard("结束放映后的批注处理",
            "退出全屏放映时如何处置本节课在课件上的批注。",
            [
                (nameof(PptEndInkAction.ClearSilently), "自动清空"),
                (nameof(PptEndInkAction.AutoSaveUInk), "自动归档保存为板书文件"),
                (nameof(PptEndInkAction.PromptUser), "退出时询问是否保存")
            ],
            s.PptOnSlideshowEndInkAction.ToString(),
            val => SaveSetting("ppt.onSlideshowEndInkAction", m => m.PptOnSlideshowEndInkAction = Enum.Parse<PptEndInkAction>(val)),
            FluentIcons.DocumentRegular));

        var enabledBarsCount =
            (s.PptShowBottomFlipButtons ? (s.PptShowLeftBottomBar ? 1 : 0) + (s.PptShowRightBottomBar ? 1 : 0) : 0) +
            (s.PptShowMiddleFlipButtons ? (s.PptShowLeftSideBar ? 1 : 0) + (s.PptShowRightSideBar ? 1 : 0) : 0);
        host.Children.Add(CreateDrillCard(
            FluentIcons.AppsListRegular,
            "四方位翻页条与外观",
            "配置左下、右下、左中、右中翻页条、页码缩略图选页、缩放比例与透明度。",
            () => NavigateToRoute("ppt", "flip-bars"),
            $"已启用 {enabledBarsCount}/4 方位"));
    }

    // 视频展台

    private void BuildBoothRoute(string? subPageId, StackPanel host)
    {
        var s = CurrentSettings;
        if (subPageId == "booth-layout")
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
            val => SaveSetting("booth.captureBackend", m => m.BoothCaptureBackend = Enum.Parse<BoothCaptureBackend>(val)),
            FluentIcons.CameraRegular));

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
            SaveSetting("booth.lastResolutionKey", m => m.BoothLastResolutionKey = null, rebuildPage: true);
        };
        host.Children.Add(CreateActionCard("已记忆的原生分辨率与帧率", resText, resetResBtn, FluentIcons.DesktopRegular));

        host.Children.Add(CreateSelectCard("默认试卷扫描增强",
            "实时提亮纸面、去除阴影并强化字迹对比度。",
            [
                (nameof(BoothScanFilter.Original), "原图自然色彩"),
                (nameof(BoothScanFilter.BrightenDeShadow), "增亮去阴影"),
                (nameof(BoothScanFilter.HighContrastPaper), "黑白试卷增强")
            ],
            s.BoothDefaultScanFilter.ToString(),
            val => SaveSetting("booth.defaultScanFilter", m => m.BoothDefaultScanFilter = Enum.Parse<BoothScanFilter>(val)),
            FluentIcons.ColorRegular));

        host.Children.Add(CreateSectionHeader("拍照讲评与底栏布局"));

        host.Children.Add(CreateToggleCard("拍照页启用四角透视矫正",
            "作业或试卷放歪时可拖动四角锚点一键拉正展平。",
            s.BoothEnablePerspectiveCrop, v => SaveSetting("booth.enablePerspectiveCrop", m => m.BoothEnablePerspectiveCrop = v),
            FluentIcons.ShapesRegular));

        host.Children.Add(CreateToggleCard("拍照后自动跳转到新照片页",
            "拍下学生作业后直接进入批改页，缩放平移画面时墨迹同步跟随。",
            s.BoothJumpToPhotoAfterCapture, v => SaveSetting("booth.jumpToPhotoAfterCapture", m => m.BoothJumpToPhotoAfterCapture = v),
            FluentIcons.CameraRegular));

        host.Children.Add(CreateDrillCard(
            FluentIcons.AppsListRegular,
            "展台底栏组件编排",
            "分别编排视频展台底部左、中、右三区按钮排列与胶囊分组。",
            () => NavigateToRoute("booth", "booth-layout")));
    }

    // 课堂工具与快捷键

    private void BuildToolsRoute(string? subPageId, StackPanel host)
    {
        var s = CurrentSettings;
        if (subPageId == "hotkeys")
        {
            host.Children.Add(CreateSectionHeader("全局热键总开关", isFirst: true));

            host.Children.Add(CreateToggleCard("启用全局快捷键",
                "关闭后以下所有快捷键将立即停用。",
                s.HotkeysGlobalEnabled, v => SaveSetting("hotkeys.globalEnabled", m => m.HotkeysGlobalEnabled = v),
                FluentIcons.KeyboardRegular));

            host.Children.Add(CreateSectionHeader("常用教学快捷键", "点击右侧键帽区后直接按下组合键即可录制，按 Esc 取消"));

            host.Children.Add(CreateHotkeyRecorderCard("切换桌面批注 / 鼠标模式", "Ctrl+Alt+X", s.HotkeyToggleAnnotation,
                v => SaveSetting("hotkeys.toggleAnnotation", m => m.HotkeyToggleAnnotation = v), FluentIcons.PenRegular));
            host.Children.Add(CreateHotkeyRecorderCard("打开 / 退出自由白板", "Ctrl+Alt+W", s.HotkeyOpenWhiteboard,
                v => SaveSetting("hotkeys.openWhiteboard", m => m.HotkeyOpenWhiteboard = v), FluentIcons.WhiteboardRegular));
            host.Children.Add(CreateHotkeyRecorderCard("一步直达 / 退出视频展台", "Ctrl+Alt+B", s.HotkeyOpenBooth,
                v => SaveSetting("hotkeys.openBooth", m => m.HotkeyOpenBooth = v), FluentIcons.CameraRegular));
            host.Children.Add(CreateHotkeyRecorderCard("课堂一键闪抽", "Ctrl+Alt+R", s.HotkeyFRandomQuickPick,
                v => SaveSetting("hotkeys.frandomQuickPick", m => m.HotkeyFRandomQuickPick = v), FluentIcons.PeopleRegular));
            host.Children.Add(CreateHotkeyRecorderCard("冻结 / 恢复当前屏幕", "Ctrl+Alt+F", s.HotkeyFreezeScreen,
                v => SaveSetting("hotkeys.freezeScreen", m => m.HotkeyFreezeScreen = v), FluentIcons.WeatherSnowflakeRegular));
            host.Children.Add(CreateHotkeyRecorderCard("区域截屏", "Ctrl+Alt+S", s.HotkeyCaptureScreenshot,
                v => SaveSetting("hotkeys.captureScreenshot", m => m.HotkeyCaptureScreenshot = v), FluentIcons.DesktopRegular));
            return;
        }

        var store = App.CurrentApp.FRandomStore;
        var activeRoster = store.GetActiveRoster();
        var activeCount = activeRoster.Students.Count(st => st.IsActive);
        var drawnSet = activeRoster.DrawnStudentKeys.ToHashSet(StringComparer.Ordinal);
        var remainCount = activeRoster.Students.Count(st => st.IsActive && !drawnSet.Contains(InkGlide.FRandom.Models.ClassRoster.GetStudentKey(st)));

        host.Children.Add(CreateSectionHeader("FRandom 课堂点名", isFirst: true));

        var openFRandomSettingsBtn = new Button
        {
            Content = "打开 FRandom 设置中心",
            Classes = { "accent" },
            Padding = new Thickness(14, 7),
            CornerRadius = new CornerRadius(6)
        };
        openFRandomSettingsBtn.Click += (_, _) => App.CurrentApp.ShowFRandomSettingsWindow("overview");

        var openFRandomMainBtn = new Button
        {
            Content = "打开课堂点名",
            Padding = new Thickness(12, 7),
            CornerRadius = new CornerRadius(6)
        };
        openFRandomMainBtn.Click += (_, _) => App.CurrentApp.ShowFRandomWindow("rollcall");

        host.Children.Add(CreateBentoCardShell(new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
            Children =
            {
                new StackPanel
                {
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = $"当前名册：{activeRoster.Name}", FontSize = 15, FontWeight = FontWeight.SemiBold },
                        new TextBlock
                        {
                            Text = $"共 {store.Rosters.Count} 份名册 · 在册 {activeCount} 人 · 本轮剩余 {remainCount} 人 · 累计历史 {store.History.Count} 条",
                            FontSize = 12,
                            Foreground = ResolveSecondaryTextBrush(),
                            TextWrapping = TextWrapping.Wrap
                        }
                    }
                },
                SetCol(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(12, 0, 0, 0),
                    Children = { openFRandomMainBtn, openFRandomSettingsBtn }
                }, 1)
            }
        }));

        var quickPickExp = CreateToggleCard("批注栏长按点名图标弹出滑轨闪抽",
            "长按主栏「点名」按钮，滑动选择 1–6 人松手即刻抽选。",
            s.FRandomLongPressSlideQuickPick, v => SaveSetting("frandom.longPressSlideQuickPick", m => m.FRandomLongPressSlideQuickPick = v),
            FluentIcons.TargetRegular);
        quickPickExp.Items.Add(CreateToggleSubItem(FluentIcons.AppsRegular, "显示独立迷你点名悬浮窗", "默认关闭以保持桌面清爽；纯点名场景可按需开启。",
            s.FRandomStandaloneFloatWindow, v => SaveSetting("frandom.standaloneFloatWindow", m => m.FRandomStandaloneFloatWindow = v)));
        quickPickExp.Items.Add(CreateToggleSubItem(FluentIcons.FlashRegular, "简洁模式", "在 FRandom 点名窗口侧栏中仅保留点名、历史记录与设置入口。",
            s.FRandomSimpleModeEnabled, v => SaveSetting("frandom.simpleModeEnabled", m => m.FRandomSimpleModeEnabled = v)));
        host.Children.Add(quickPickExp);

        host.Children.Add(CreateSectionHeader("课堂计时器与全局快捷键"));

        var openTimerBtn = new Button { Content = "打开计时器", Classes = { "accent" }, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
        openTimerBtn.Click += (_, _) => App.CurrentApp.ShowTimerMainWindow();
        var openMiniTimerBtn = new Button { Content = "悬浮小窗", Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(6) };
        openMiniTimerBtn.Click += (_, _) => App.CurrentApp.ShowTimerMiniWindow();
        var timerExp = CreateActionCard(
            "独立三合一课堂计时器",
            "支持倒计时、双盘秒表与精准校时时钟；全屏白板内自动切为原生内嵌浮卡。",
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { openMiniTimerBtn, openTimerBtn } },
            FluentIcons.TimerRegular);
        timerExp.Items.Add(CreateToggleSubItem(FluentIcons.ClockRegular, "同步 ClassFabric 精准校时", "联机时自动对齐课表时钟，避免大屏本地时间偏差。",
            s.FRandomTimerSyncHostTime, v => SaveSetting("frandom.timer.syncHostTime", m => m.FRandomTimerSyncHostTime = v)));
        timerExp.Items.Add(CreateToggleSubItem(FluentIcons.Speaker2Regular, "倒计时结束时响铃并提醒", "限时小测结束时通过提示音、语音与顶部岛条多通道提醒。",
            s.FRandomTimerEndSoundEnabled, v => SaveSetting("frandom.timer.endSoundEnabled", m =>
            {
                m.FRandomTimerEndSoundEnabled = v;
                m.FRandomTimerEndSpeakEnabled = v;
                m.FRandomTimerPushEndToHostIsland = v;
            })));
        timerExp.Items.Add(CreateToggleSubItem(FluentIcons.TimerRegular, "秒表显示毫秒读数", "适合课堂实验或竞速活动精确计时。",
            s.FRandomTimerStopwatchShowMs, v => SaveSetting("frandom.timer.stopwatchShowMs", m => m.FRandomTimerStopwatchShowMs = v)));
        host.Children.Add(timerExp);

        host.Children.Add(CreateDrillCard(
            FluentIcons.KeyboardRegular,
            "全局教学快捷键",
            "查看与自定义批注切换、自由白板、视频展台、课堂闪抽、冻结与区域截屏热键。",
            () => NavigateToRoute("tools", "hotkeys"),
            s.HotkeysGlobalEnabled ? "已启用" : "已停用"));
    }

    // 协同与窗口

    private void BuildWindowRoute(string? subPageId, StackPanel host)
    {
        var s = CurrentSettings;
        if (subPageId == "zorder-display")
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
                val => SaveSetting("window.zOrderPolicy", m => m.ZOrderPolicy = Enum.Parse<SuiteIslandOverlayPolicy>(val)),
                FluentIcons.PlugConnectedRegular));

            host.Children.Add(CreateSelectCard("落笔书写时自动收起悬浮栏",
                "防止在屏幕底部写字时手掌误碰批注栏按钮。",
                [
                    (nameof(ToolbarAutoCollapseMode.Off), "关闭（默认）"),
                    (nameof(ToolbarAutoCollapseMode.NonBottom), "仅非底部停靠时自动收起"),
                    (nameof(ToolbarAutoCollapseMode.Always), "书写时总是收起")
                ],
                s.AutoCollapseOnDraw.ToString(),
                val => SaveSetting("window.autoCollapse.onDraw", m => m.AutoCollapseOnDraw = Enum.Parse<ToolbarAutoCollapseMode>(val)),
                FluentIcons.PanelLeftRegular));

            host.Children.Add(CreateSectionHeader("大屏兼容与目标显示器"));

            host.Children.Add(CreateToggleCard("隐藏大屏自带的冲突批注浮窗（可选）",
                "温和隐藏一体机预装批注浮窗避免重叠，不结束其进程；关闭即恢复。",
                s.DrawpadBlockerEnabled, v => SaveSetting("window.drawpadBlocker.enabled", m => m.DrawpadBlockerEnabled = v),
                FluentIcons.ShieldCheckmarkRegular));

            host.Children.Add(CreateToggleCard("实验性增强置顶模式",
                "允许批注栏覆盖在系统开始菜单与任务栏上方；需重启生效。",
                s.SuperTopUiAccess, v => SaveSetting("window.superTopUiAccess", m => m.SuperTopUiAccess = v),
                FluentIcons.PinRegular));

            var monitorOptions = BuildLocalMonitorOptions(s.TargetMonitorId);
            host.Children.Add(CreateSelectCard("绑定的目标显示器",
                "多屏教室可直接选择本机已接入的投影大屏或交互屏。",
                monitorOptions,
                string.IsNullOrWhiteSpace(s.TargetMonitorId) ? "Primary" : s.TargetMonitorId,
                val => SaveSetting("window.targetMonitorId", m => m.TargetMonitorId = string.IsNullOrWhiteSpace(val) ? "Primary" : val),
                FluentIcons.DesktopRegular));
            return;
        }

        var bus = App.CurrentApp.FabricBus;
        var isConnected = bus.IsConnected;
        var isClassFabricPresentLocally = isConnected || DetectLocalClassFabricInstallation();

        // Release 模式下检测到本机已安装或已连接 ClassFabric 时隐藏推广横幅，仅保留紧凑协同状态卡；Debug 模式常显以便调试预览
#if DEBUG
        var showPromoBanner = true;
#else
        var showPromoBanner = !isClassFabricPresentLocally;
#endif

        if (showPromoBanner)
        {
            var bannerStatusText = new TextBlock
            {
                Text = isConnected
                    ? $"已连接 ClassFabric {bus.LatestHostSnapshot?.HostVersion}，课表课程、外观主题、精准校时与课表岛提醒正在实时协同。"
                    : "开源跨平台教室大屏课表。与 InkGlide 深度联动，支持按学科自动切点名名单、课表岛动态提醒及分课程板书性能统计。",
                FontSize = 12.5,
                Foreground = ResolveSecondaryTextBrush(),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                MaxWidth = 420
            };

            var ctaRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(0, 6, 0, 0)
            };

            if (isConnected)
            {
                var testBtn = new Button
                {
                    Classes = { "accent" },
                    Padding = new Thickness(14, 7),
                    CornerRadius = new CornerRadius(6),
                    Content = CreateIconLabel(FluentIcons.FlashRegular, "发送课表岛测试提醒", 13.5)
                };
                testBtn.Click += async (_, _) =>
                {
                    var res = await bus.NotifyHostAsync("InkGlide 联机测试", "双向联机通信与课表岛提醒工作正常。");
                    bannerStatusText.Text = res?.Accepted == true
                        ? "ClassFabric 已收到并在顶部课表岛展示了测试提醒。"
                        : $"测试提醒未展示：{res?.Reason ?? "暂未收到响应"}";
                };
                ctaRow.Children.Add(testBtn);
            }
            else
            {
                var getBtn = new Button
                {
                    Classes = { "accent" },
                    Padding = new Thickness(15, 7),
                    CornerRadius = new CornerRadius(6),
                    Content = CreateIconLabel(FluentIcons.ArrowUpRightRegular, "获取 ClassFabric", 13.5)
                };
                getBtn.Click += (_, _) =>
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo { FileName = "https://github.com/Ansoukin/ClassFabric", UseShellExecute = true });
                    }
                    catch
                    {
                        // 忽略默认浏览器启动异常。
                    }
                };

                var probeBtn = new Button
                {
                    Padding = new Thickness(12, 7),
                    CornerRadius = new CornerRadius(6),
                    Content = CreateIconLabel(FluentIcons.PlugConnectedRegular, "探测本机连接", 13.5)
                };
                probeBtn.Click += async (_, _) =>
                {
                    probeBtn.IsEnabled = false;
                    bannerStatusText.Text = "正在探测本机运行中的 ClassFabric 实例…";
                    var snap = await bus.ProbeHostOnceAsync();
                    bannerStatusText.Text = snap is not null
                        ? $"已探测到 ClassFabric {snap.HostVersion}，正在同步协同状态。"
                        : "暂未检测到运行中的 ClassFabric；启动 ClassFabric 后将自动完成连接。";
                    probeBtn.IsEnabled = true;
                };

                ctaRow.Children.Add(getBtn);
                ctaRow.Children.Add(probeBtn);
            }

            var bannerContent = new StackPanel
            {
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(22, 18, 22, 18),
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 9,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new ClassFabricBrandMark { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock
                            {
                                Text = "ClassFabric",
                                FontSize = 15,
                                FontWeight = FontWeight.SemiBold,
                                VerticalAlignment = VerticalAlignment.Center
                            },
                            CreateStatusPill(
                                isConnected ? "已联机" : (isClassFabricPresentLocally ? "已检测到本机安装" : "开源大屏课表"),
                                isConnected ? Color.Parse("#FF10B981") : Color.Parse("#FF0EA5E9"),
                                showDot: isConnected)
                        }
                    },
                    new TextBlock
                    {
                        Text = isConnected ? "课表与批注已实时协同" : "你的课表，无限可能",
                        FontSize = 21,
                        FontWeight = FontWeight.Bold
                    },
                    bannerStatusText,
                    ctaRow
                }
            };

            host.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = ResolveCardBackgroundBrush(),
                BorderBrush = ResolveCardStrokeBrush(),
                BorderThickness = new Thickness(1),
                BoxShadow = ResolveCardElevationShadow(),
                ClipToBounds = true,
                Child = bannerContent
            });
        }
        else
        {
            // 本机已安装 ClassFabric 时的精简协同状态卡
            var compactStatus = new TextBlock
            {
                Text = isConnected
                    ? $"已连接 ClassFabric {bus.LatestHostSnapshot?.HostVersion}，课表课程、外观主题与提醒通道正在实时同步。"
                    : "已检测到本机存在 ClassFabric，启动后将自动建立协同连接。",
                FontSize = 12.5,
                Foreground = ResolveSecondaryTextBrush(),
                TextWrapping = TextWrapping.Wrap
            };

            var actionBtn = new Button
            {
                Content = isConnected ? "发送测试提醒" : "探测连接",
                Padding = new Thickness(12, 6),
                CornerRadius = new CornerRadius(6)
            };
            actionBtn.Click += async (_, _) =>
            {
                if (bus.IsConnected)
                {
                    var res = await bus.NotifyHostAsync("InkGlide 联机测试", "双向联机通信与课表岛提醒工作正常。");
                    compactStatus.Text = res?.Accepted == true
                        ? "ClassFabric 已收到并在顶部课表岛展示了测试提醒。"
                        : $"测试提醒未展示：{res?.Reason ?? "暂未收到响应"}";
                }
                else
                {
                    var snap = await bus.ProbeHostOnceAsync();
                    compactStatus.Text = snap is not null
                        ? $"已探测到 ClassFabric {snap.HostVersion}，正在同步状态。"
                        : "暂未检测到运行中的 ClassFabric 实例。";
                }
            };

            host.Children.Add(CreateBentoCardShell(new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                Children =
                {
                    new StackPanel
                    {
                        Spacing = 5,
                        Margin = new Thickness(0, 0, 12, 0),
                        Children =
                        {
                            new StackPanel
                            {
                                Orientation = Orientation.Horizontal,
                                Spacing = 8,
                                Children =
                                {
                                    new ClassFabricBrandMark { Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center },
                                    new TextBlock { Text = "ClassFabric 课表协同", FontSize = 14.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                                    CreateStatusPill(isConnected ? "已联机" : "待启动", isConnected ? Color.Parse("#FF10B981") : Color.Parse("#FF767676"))
                                }
                            },
                            compactStatus
                        }
                    },
                    SetCol(actionBtn, 1)
                }
            }));
        }

        host.Children.Add(CreateSectionHeader("协同权限"));

        var busExp = CreateToggleCard("开启与 ClassFabric 的课表协同",
            "以只读方式同步课表、主题与校时，绝不擅自修改您的课表档案。",
            s.FabricBusEnabled, v => SaveSetting("linkage.fabricBusEnabled", m => m.FabricBusEnabled = v),
            FluentIcons.PlugConnectedRegular);
        busExp.IsExpanded = s.FabricBusEnabled;
        busExp.Items.Add(CreateToggleSubItem(FluentIcons.OptionsRegular, "允许在 ClassFabric 中调整常用设置", "便于在课表设置中心集中管理 InkGlide 的高频开关。",
            s.AllowHostConfigControl, v => SaveSetting("linkage.allowHostConfigControl", m => m.AllowHostConfigControl = v)));
        busExp.Items.Add(CreateToggleSubItem(FluentIcons.FlashRegular, "响应 ClassFabric 课表自动化指令", "允许通过上下课自动化规则自动打开白板、展台或切换点名方案。",
            s.AllowHostAutomation, v => SaveSetting("linkage.allowHostAutomation", m => m.AllowHostAutomation = v)));
        host.Children.Add(busExp);

        host.Children.Add(CreateSectionHeader("通知通道与窗口层级"));

        host.Children.Add(CreateSelectCard("提醒通知投放方式",
            "在线且允许协同投放时优先显示在课表顶部提醒中；离线自动回退至 InkGlide 内置轻浮窗。",
            [
                (nameof(NotificationRouteMode.AutoPreferHost), "优先通过 ClassFabric 顶部提醒（离线自动回退内置）"),
                (nameof(NotificationRouteMode.BuiltInOnly), "始终仅使用 InkGlide 内置轻浮窗提醒"),
                (nameof(NotificationRouteMode.Silent), "静默模式（仅保留重要恢复确认卡片）")
            ],
            s.NotificationRouteMode.ToString(),
            v => SaveSetting("linkage.notificationRouteMode", m => m.NotificationRouteMode = Enum.Parse<NotificationRouteMode>(v)),
            FluentIcons.InfoRegular));

        host.Children.Add(CreateSelectCard("内置提醒胶囊显示位置",
            "智能位置默认将带操作按钮的卡片放于底栏正上方便于触控，轻提醒放于屏幕顶部。",
            [
                (nameof(NotificationToastPlacement.Smart), "智能位置（推荐）"),
                (nameof(NotificationToastPlacement.BottomCenter), "全部显示在屏幕底部居中"),
                (nameof(NotificationToastPlacement.TopCenter), "全部显示在屏幕顶部居中")
            ],
            s.NotificationToastPlacement.ToString(),
            v => SaveSetting("linkage.notificationToastPlacement", m => m.NotificationToastPlacement = Enum.Parse<NotificationToastPlacement>(v)),
            FluentIcons.DesktopRegular));

        var previewToastBtn = new Button { Content = "发送测试提醒", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
        previewToastBtn.Click += (_, _) => _ = App.CurrentApp.Notifications.NotifyAsync(
            "InkGlide 提醒通路正常",
            "当前提醒将按您选择的通知渠道呈现，不会打断教学焦点。",
            Services.InkGlideNotificationSeverity.Success,
            3800);
        host.Children.Add(CreateActionCard("预览当前提醒效果", "按上方所选通道立即发送一条示例提醒，确认显示样式与位置。", previewToastBtn, FluentIcons.PlayRegular));

        host.Children.Add(CreateDrillCard(
            FluentIcons.DesktopRegular,
            "窗口层叠与多显示器",
            "配置课表岛条防遮挡策略、书写自动收起、冲突浮窗兼容与目标屏幕。",
            () => NavigateToRoute("window", "zorder-display"),
            $"显示器：{s.TargetMonitorId}"));
    }

    // 系统与性能

    private void BuildSystemRoute(string? subPageId, StackPanel host)
    {
        var s = CurrentSettings;

        if (subPageId == "security")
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
                val => SaveSetting("security.authProvider", m => m.SecurityAuthProvider = Enum.Parse<SecurityAuthProvider>(val)),
                FluentIcons.ShieldLockRegular));

            var scopeWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            (SecurityProtectScope Flag, string Label)[] scopeItems =
            [
                (SecurityProtectScope.ExitApp, "退出软件"),
                (SecurityProtectScope.OpenSettings, "打开设置"),
                (SecurityProtectScope.ResetConfig, "恢复默认设置"),
                (SecurityProtectScope.ModifyRoster, "修改班级名册"),
                (SecurityProtectScope.ClearHistory, "清空抽选历史")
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

            var hasLocalPwd = App.CurrentApp.FRandomSecurity.HasLocalPasswordConfigured();
            var pwdActionRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center
            };

            var setOrChangeBtn = new Button
            {
                Content = hasLocalPwd ? "修改口令" : "设置口令",
                Classes = { "accent" },
                Padding = new Thickness(14, 6),
                CornerRadius = new CornerRadius(6)
            };
            setOrChangeBtn.Click += async (_, _) => await ShowLocalPasswordManageDialogAsync(isRemoveMode: false);
            pwdActionRow.Children.Add(setOrChangeBtn);

            if (hasLocalPwd)
            {
                var removePwdBtn = new Button
                {
                    Content = "清除口令",
                    Padding = new Thickness(12, 6),
                    CornerRadius = new CornerRadius(6)
                };
                removePwdBtn.Click += async (_, _) => await ShowLocalPasswordManageDialogAsync(isRemoveMode: true);
                pwdActionRow.Children.Add(removePwdBtn);
            }

            host.Children.Add(CreateBentoCardShell(new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = "需要验证的操作范围", FontWeight = FontWeight.SemiBold, FontSize = 13.5 },
                    scopeWrap,
                    new Border { Height = 1, Background = ResolveCardStrokeBrush() },
                    new Grid
                    {
                        ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                        Children =
                        {
                            new StackPanel
                            {
                                Spacing = 4,
                                VerticalAlignment = VerticalAlignment.Center,
                                Children =
                                {
                                    new StackPanel
                                    {
                                        Orientation = Orientation.Horizontal,
                                        Spacing = 8,
                                        Children =
                                        {
                                            new TextBlock { Text = "本地教师口令", FontWeight = FontWeight.SemiBold, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center },
                                            CreateStatusPill(hasLocalPwd ? "已设置" : "未设置", hasLocalPwd ? Color.Parse("#FF10B981") : Color.Parse("#FF767676"))
                                        }
                                    },
                                    new TextBlock
                                    {
                                        Text = hasLocalPwd
                                            ? "执行受保护操作且未联机 ClassFabric 时，将弹出验证口令框。"
                                            : "尚未设置本地口令，可点击右侧按钮创建（至少 4 位字符）。",
                                        FontSize = 12,
                                        Foreground = ResolveSecondaryTextBrush()
                                    }
                                }
                            },
                            SetCol(pwdActionRow, 1)
                        }
                    }
                }
            }));
            return;
        }

        if (subPageId == "shortcuts")
        {
            host.Children.Add(CreateSectionHeader("一键创建桌面快捷方式", "直接从桌面图标一步打开常用教学界面", isFirst: true));
            host.Children.Add(CreateShortcutActionCard("InkGlide", "", "打开桌面批注主程序"));
            host.Children.Add(CreateShortcutActionCard("InkGlide 自由白板", "--whiteboard", "一步进入全屏多页自由白板"));
            host.Children.Add(CreateShortcutActionCard("InkGlide 视频展台", "--booth", "直接打开实物视频展台，退出直回桌面"));
            host.Children.Add(CreateShortcutActionCard("InkGlide 课堂点名", "--rollcall-only", "直接启动课堂点名与计时窗口"));
            return;
        }

        if (subPageId == "logs-backup")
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
                val => SaveSetting("logs.minLevel", m => m.LogsMinLevel = Enum.Parse<DiagnosticLogLevel>(val)),
                FluentIcons.DocumentRegular));

            host.Children.Add(CreateSliderCard("日志文件保留天数",
                "超期的历史日志文件会自动清理，节省磁盘空间。",
                3, 60, 1, s.LogsRetentionDays, "0 天",
                v => SaveSetting("logs.retentionDays", m => m.LogsRetentionDays = (int)Math.Round(v)),
                FluentIcons.HistoryRegular));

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
                openLogBtn,
                FluentIcons.FolderOpenRegular));

            host.Children.Add(CreateSectionHeader("隐私、联合备份与重置"));

            host.Children.Add(CreateToggleCard("发送匿名崩溃诊断报告",
                "仅在程序异常退出时上报脱敏错误堆栈，绝不收集班级名册、点名记录与板书画面（重启生效）。",
                s.TelemetrySentryEnabled, v => SaveSetting("telemetry.sentryEnabled", m => m.TelemetrySentryEnabled = v),
                FluentIcons.ShieldCheckmarkRegular));

            host.Children.Add(CreateToggleCard("随 ClassFabric 进行云端联合备份",
                "在课表端执行 WebDAV 备份时一并备份您的设置与点名名册（不含体积较大的板书与展台照片）。",
                s.BackupIncludeInHostWebDav, v => SaveSetting("backup.includeInHostWebDav", m => m.BackupIncludeInHostWebDav = v),
                FluentIcons.CloudSyncRegular));

            var rerunBtn = new Button { Content = "重新打开欢迎向导", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
            rerunBtn.Click += (_, _) => App.CurrentApp.ShowOobeWindow();
            host.Children.Add(CreateActionCard("重新体验首次引导",
                "再次配置主栏形态、手掌擦灵敏度或导入旧班级名单。",
                rerunBtn,
                FluentIcons.SparkleRegular));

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
                resetBtn,
                FluentIcons.ArrowResetRegular));
            return;
        }

        // 系统与性能一级页
        var snap = App.CurrentApp.PerformanceTelemetry.GetSnapshot(s.PerformanceCanvasFps);

        _perfHealthDial = new SegmentedDialControl
        {
            Width = 96,
            Height = 96,
            SegmentCount = 36,
            Progress = Math.Clamp(snap.LoadPercent / 100.0, 0.0, 1.0),
            ActiveBrush = ResolveHealthAccentBrush(snap.LoadPercent),
            TrackBrush = ResolveDialTrackBrush(),
            PrimaryTextBrush = ResolvePrimaryTextBrush(),
            SecondaryTextBrush = ResolveSecondaryTextBrush(),
            CenterValueText = $"{snap.LoadPercent}%",
            CenterSubtitleText = snap.HealthBadgeText,
            VerticalAlignment = VerticalAlignment.Center
        };
        _perfLoadText = new TextBlock { Text = $"{snap.LoadPercent}%", FontSize = 26, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
        _perfBadgeText = new TextBlock { Text = snap.HealthBadgeText, FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _perfFpsText = new TextBlock
        {
            Text = $"实时渲染约 {snap.AverageRenderFps:0} FPS · 计算约 {snap.ComputeFps:0} FPS · 屏幕刷新率 {snap.MonitorRefreshRateHz} Hz",
            FontSize = 12.5,
            Foreground = ResolveSecondaryTextBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        _perfSummaryText = new TextBlock { Text = snap.SummaryText, FontSize = 13, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap };

        host.Children.Add(CreateBentoCardShell(new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
            Children =
            {
                new StackPanel
                {
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 16, 0),
                    Children =
                    {
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 10,
                            Children =
                            {
                                new TextBlock { Text = "实时画布渲染健康", FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                                CreateStatusPill(snap.HealthBadgeText, snap.LoadPercent >= 80 ? Color.Parse("#FFDC2626") : (snap.LoadPercent >= 55 ? Color.Parse("#FFD97706") : Color.Parse("#FF10B981")))
                            }
                        },
                        _perfSummaryText,
                        _perfFpsText,
                        new TextBlock
                        {
                            Text = $"当前渲染管线：{snap.ActiveBackendDescription}",
                            FontSize = 11.5,
                            Foreground = ResolveSecondaryTextBrush()
                        }
                    }
                },
                SetCol(_perfHealthDial, 1)
            }
        }));

        host.Children.Add(CreateSectionHeader("性能与渲染加速"));

        var perfExp = CreateSelectCard("书写画布帧率",
            "控制书写笔迹的独立刷新上限，重启软件后生效。",
            [("60", "60 FPS（省电）"), ("120", "120 FPS（流畅推荐）"), ("0", "跟随屏幕最高刷新率")],
            s.PerformanceCanvasFps.ToString(CultureInfo.InvariantCulture),
            val => SaveSetting("performance.canvasFps", m => m.PerformanceCanvasFps = int.Parse(val, CultureInfo.InvariantCulture)),
            FluentIcons.GaugeRegular);
        perfExp.Items.Add(CreateSliderSubItem(FluentIcons.TimerRegular, "闲置自动释放显存时长", "长时间未书写时自动释放离屏显存，设为 0 秒则始终常驻。",
            0, 300, 15, s.PerformanceIdleTextureReleaseSec, "0 秒",
            v => SaveSetting("performance.idleTextureReleaseSec", m => m.PerformanceIdleTextureReleaseSec = (int)Math.Round(v))));
        host.Children.Add(perfExp);

        host.Children.Add(CreateSelectCard("界面动画帧率",
            "控制悬浮栏、设置窗口与翻页按钮的刷新流畅度，修改后立即生效。",
            [("30", "30 FPS（省电）"), ("60", "60 FPS（推荐）"), ("0", "跟随屏幕刷新率")],
            s.PerformanceUiFps.ToString(CultureInfo.InvariantCulture),
            val => SaveSetting("performance.uiFps", m => m.PerformanceUiFps = int.Parse(val, CultureInfo.InvariantCulture)),
            FluentIcons.SparkleRegular));

        host.Children.Add(CreateSelectCard("画布渲染加速方式",
            "若在老旧核显一体机上出现花屏或闪烁，可切换软件兼容模式（重启生效）。",
            [
                (nameof(RenderBackendPreference.Auto), "自动选择（推荐）"),
                (nameof(RenderBackendPreference.ForceGpu), "强制硬件 GPU 加速"),
                (nameof(RenderBackendPreference.SoftwareCompat), "软件兼容回退模式")
            ],
            s.PerformanceRenderBackend.ToString(),
            val => SaveSetting("performance.renderBackend", m => m.PerformanceRenderBackend = Enum.Parse<RenderBackendPreference>(val)),
            FluentIcons.DesktopRegular));

        host.Children.Add(CreateSectionHeader("启动、托盘与状态指示"));

        host.Children.Add(CreateSelectCard("启动方式",
            "决定开机后是否自动启动，或交由 ClassFabric 统一拉起。",
            [
                (nameof(AutoStartMode.FollowHostOrSelf), "随课表联机或系统自启（推荐）"),
                (nameof(AutoStartMode.FollowHost), "仅由 ClassFabric 启动"),
                (nameof(AutoStartMode.SelfAutoStart), "仅随系统开机自启"),
                (nameof(AutoStartMode.Disabled), "手动启动")
            ],
            s.AutoStartMode.ToString(),
            val => SaveSetting("general.autoStartMode", m => m.AutoStartMode = Enum.Parse<AutoStartMode>(val)),
            FluentIcons.PlayRegular));

        host.Children.Add(CreateSelectCard("启动后的初始形态",
            "下次启动软件时按此状态呈现。",
            [
                (nameof(StartupVisualState.Folded), "收拢为桌面手柄（推荐）"),
                (nameof(StartupVisualState.Expanded), "直接展开批注栏"),
                (nameof(StartupVisualState.TrayOnly), "仅驻留系统托盘")
            ],
            s.StartupState.ToString(),
            val => SaveSetting("general.startupState", m => m.StartupState = Enum.Parse<StartupVisualState>(val)),
            FluentIcons.DesktopRegular));

        var trayExp = CreateToggleCard("主栏角落显示微型状态指示点",
            "以低调小圆点提示课表联机与放映联动状态，同时管理托盘行为。",
            s.StatusIndicatorEnabled, v => SaveSetting("general.statusIndicator.enabled", m => m.StatusIndicatorEnabled = v),
            FluentIcons.InfoRegular);
        trayExp.Items.Add(CreateToggleSubItem(FluentIcons.PlugConnectedRegular, "显示课表联机状态点", "绿点表示已连接 ClassFabric，灰点表示独立运行。",
            s.StatusIndicatorShowFabricBus, v => SaveSetting("general.statusIndicator.showFabricBus", m => m.StatusIndicatorShowFabricBus = v)));
        trayExp.Items.Add(CreateToggleSubItem(FluentIcons.SlideTextRegular, "显示幻灯片放映状态点", "检测到全屏放映时亮起提示。",
            s.StatusIndicatorShowPpt, v => SaveSetting("general.statusIndicator.showPpt", m => m.StatusIndicatorShowPpt = v)));
        trayExp.Items.Add(CreateToggleSubItem(FluentIcons.DesktopRegular, "在任务栏托盘显示图标", "便于随时右键打开白板、展台、点名或设置窗口。",
            s.ShowTrayIcon, v => SaveSetting("general.showTrayIcon", m => m.ShowTrayIcon = v)));
        trayExp.Items.Add(CreateToggleSubItem(FluentIcons.DismissSquareRegular, "关闭主窗时最小化至托盘", "避免误点关闭按钮导致桌面批注栏一并退出。",
            s.CloseToTray, v => SaveSetting("general.closeToTray", m => m.CloseToTray = v)));
        host.Children.Add(trayExp);

        host.Children.Add(CreateSectionHeader("安全、快捷方式与维护"));

        host.Children.Add(CreateDrillCard(
            FluentIcons.ShieldLockRegular,
            "教师安全锁",
            "设置验证途径、受保护操作范围与本地教师口令。",
            () => NavigateToRoute("system", "security"),
            s.SecurityAuthProvider == SecurityAuthProvider.Disabled ? "已关闭" : "已保护"));

        host.Children.Add(CreateDrillCard(
            FluentIcons.AppFolderRegular,
            "桌面快捷方式",
            "一键创建或移除主程序、自由白板、视频展台与课堂点名桌面快捷方式。",
            () => NavigateToRoute("system", "shortcuts")));

        host.Children.Add(CreateDrillCard(
            FluentIcons.DocumentRegular,
            "日志、备份与重置",
            "本地运行日志、崩溃诊断开关、联合备份、欢迎向导与恢复默认设置。",
            () => NavigateToRoute("system", "logs-backup")));
    }

    // 关于 InkGlide

    private void BuildAboutPage(StackPanel host, StackPanel headerActions)
    {
        var copyDiagBtn = new Button
        {
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6),
            Content = CreateIconLabel(FluentIcons.CopyRegular, "复制环境诊断", 13.5)
        };
        copyDiagBtn.Click += async (_, _) =>
        {
            var snap = App.CurrentApp.PerformanceTelemetry.GetSnapshot(CurrentSettings.PerformanceCanvasFps);
            var bus = App.CurrentApp.FabricBus;
            var summary =
                $"InkGlide {InkGlideBuildInfo.DisplayVersion}\n" +
                $"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})\n" +
                $".NET: {RuntimeInformation.FrameworkDescription}\n" +
                $"Storage: {App.CurrentApp.Paths.GetStorageModeDisplayName()}\n" +
                $"ClassFabric Link: {(bus.IsConnected ? $"Connected ({bus.LatestHostSnapshot?.HostVersion})" : "Standalone")}\n" +
                $"Render: {snap.ActiveBackendDescription} ({snap.AverageRenderFps:0} FPS / {snap.MonitorRefreshRateHz} Hz)";

            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(summary);
                copyDiagBtn.Content = CreateIconLabel(FluentIcons.CheckmarkRegular, "已复制摘要", 13.5);
                await Task.Delay(1800);
                copyDiagBtn.Content = CreateIconLabel(FluentIcons.CopyRegular, "复制环境诊断", 13.5);
            }
        };
        headerActions.Children.Add(copyDiagBtn);

        var heroGrid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("Auto,16,*") };
        heroGrid.Children.Add(new Border
        {
            Width = 60,
            Height = 60,
            CornerRadius = new CornerRadius(12),
            Background = ResolveSubtleSurfaceBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            Child = new BrandLogoIcon
            {
                Width = 42,
                Height = 42,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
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
                        CreateStatusPill(InkGlideBuildInfo.DisplayVersion, Color.Parse("#FF0078D4"), showDot: false)
                    }
                },
                new TextBlock
                {
                    Text = $"教室屏幕批注、自由白板、视频展台与课堂工具套件 · {App.CurrentApp.Paths.GetStorageModeDisplayName()} · GNU GPLv3",
                    FontSize = 12.5,
                    Foreground = ResolveSecondaryTextBrush(),
                    TextWrapping = TextWrapping.Wrap
                },
                new TextBlock
                {
                    Text = "由 ASKCLOUD 问云维护 · 基于 Avalonia、FluentAvalonia 与 SkiaSharp 构建。",
                    FontSize = 12,
                    Foreground = ResolveSecondaryTextBrush(),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };
        heroGrid.Children.Add(SetCol(heroInfo, 2));

        host.Children.Add(CreateBentoCardShell(heroGrid));

        host.Children.Add(CreateSectionHeader("版本与维护"));

        var changelogText = new TextBlock
        {
            Text = _onlineChangelogStatus,
            FontSize = 12.5,
            Foreground = ResolveSecondaryTextBrush(),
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
                    _onlineChangelogStatus = $"已连接到发布通道，当前运行版本为 InkGlide {InkGlideBuildInfo.DisplayVersion}。";
                }
                else
                {
                    _onlineChangelogStatus = $"当前版本 v{InkGlideCapabilitiesCatalog.AppVersion} 尚未发布线上版本说明（HTTP {(int)resp.StatusCode}）。";
                }
            }
            catch
            {
                _onlineChangelogStatus = $"当前无法连接网络，暂无法获取在线更新日志（您正在使用 InkGlide {InkGlideBuildInfo.DisplayVersion}，所有核心教学功能均可离线正常使用）。";
            }

            changelogText.Text = _onlineChangelogStatus;
            fetchBtn.IsEnabled = true;
        };

        host.Children.Add(CreateBentoCardShell(new StackPanel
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
        }));

        var openDirBtn = new Button { Content = "打开目录", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
        openDirBtn.Click += (_, _) => OnOpenDataDirClick(this, new Avalonia.Interactivity.RoutedEventArgs());
        host.Children.Add(CreateActionCard(
            "本地配置与数据目录",
            App.CurrentApp.Paths.DataDirectory,
            openDirBtn,
            FluentIcons.FolderOpenRegular));
    }

    private static bool DetectLocalClassFabricInstallation()
    {
        try
        {
            if (Process.GetProcessesByName("ClassFabric").Length > 0 ||
                Process.GetProcessesByName("ClassFabric.Desktop").Length > 0)
            {
                return true;
            }

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            string[] candidatePaths =
            [
                Path.Combine(appData, "ClassIsland", "Data"),
                Path.Combine(localAppData, "ClassIsland"),
                Path.Combine(localAppData, "Programs", "ClassFabric", "ClassFabric.exe"),
                Path.Combine(programFiles, "ClassFabric", "ClassFabric.exe"),
                Path.Combine(programFilesX86, "ClassFabric", "ClassFabric.exe")
            ];

            foreach (var p in candidatePaths)
            {
                if (File.Exists(p) || Directory.Exists(p))
                {
                    return true;
                }
            }
        }
        catch
        {
            // 权限受限时默认未检测到本机安装。
        }

        return false;
    }

    private FASettingsExpander CreateHotkeyRecorderCard(
        string title,
        string defaultCombo,
        string currentCombo,
        Action<string> onCommit,
        string iconGlyph)
    {
        var activeValue = currentCombo ?? string.Empty;
        var isRecording = false;

        var keycapsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center
        };

        var recordBtn = new Button
        {
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6),
            MinHeight = 32,
            Background = ResolveSubtleSurfaceBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            Focusable = true,
            Content = keycapsPanel
        };

        var resetBtn = new Button
        {
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Content = CreateIconText(FluentIcons.ArrowResetRegular, 13.5, ResolveSecondaryTextBrush())
        };
        ToolTip.SetTip(resetBtn, $"恢复默认（{defaultCombo}）");

        void RenderKeycaps()
        {
            keycapsPanel.Children.Clear();
            resetBtn.IsVisible = !string.Equals(activeValue, defaultCombo, StringComparison.OrdinalIgnoreCase);

            if (isRecording)
            {
                recordBtn.BorderBrush = ResolveAccentBrush();
                recordBtn.BorderThickness = new Thickness(1.5);
                keycapsPanel.Children.Add(new TextBlock
                {
                    Text = "请按下组合键…（Esc 取消）",
                    FontSize = 12,
                    FontWeight = FontWeight.Medium,
                    Foreground = ResolveAccentTextBrush(),
                    VerticalAlignment = VerticalAlignment.Center
                });
                return;
            }

            recordBtn.BorderBrush = ResolveCardStrokeBrush();
            recordBtn.BorderThickness = new Thickness(1);

            if (string.IsNullOrWhiteSpace(activeValue))
            {
                keycapsPanel.Children.Add(new TextBlock
                {
                    Text = "未设置 · 点击录制",
                    FontSize = 12,
                    Foreground = ResolveSecondaryTextBrush(),
                    VerticalAlignment = VerticalAlignment.Center
                });
                return;
            }

            var parts = activeValue.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                {
                    keycapsPanel.Children.Add(new TextBlock
                    {
                        Text = "+",
                        FontSize = 11,
                        Foreground = ResolveSecondaryTextBrush(),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }

                keycapsPanel.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(7, 2),
                    Background = ResolveCardBackgroundBrush(),
                    BorderBrush = new SolidColorBrush(IsDarkTheme ? Color.Parse("#2BFFFFFF") : Color.Parse("#24000000")),
                    BorderThickness = new Thickness(1, 1, 1, 2),
                    Child = new TextBlock
                    {
                        Text = parts[i],
                        FontSize = 11.5,
                        FontWeight = FontWeight.SemiBold,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
            }
        }

        recordBtn.Click += (_, _) =>
        {
            isRecording = !isRecording;
            RenderKeycaps();
            if (isRecording)
            {
                recordBtn.Focus();
            }
        };

        recordBtn.LostFocus += (_, _) =>
        {
            if (!isRecording) return;
            isRecording = false;
            RenderKeycaps();
        };

        recordBtn.KeyDown += (_, e) =>
        {
            if (!isRecording) return;
            e.Handled = true;

            if (e.Key == Key.Escape)
            {
                isRecording = false;
                RenderKeycaps();
                return;
            }

            if (e.Key is Key.Back or Key.Delete && e.KeyModifiers == KeyModifiers.None)
            {
                activeValue = string.Empty;
                isRecording = false;
                RenderKeycaps();
                onCommit(activeValue);
                return;
            }

            if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            {
                return;
            }

            var tokens = new List<string>();
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) tokens.Add("Ctrl");
            if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) tokens.Add("Alt");
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) tokens.Add("Shift");
            if (e.KeyModifiers.HasFlag(KeyModifiers.Meta)) tokens.Add("Win");

            var mainKey = FormatRecordedKeyName(e.Key);
            if (string.IsNullOrEmpty(mainKey)) return;
            tokens.Add(mainKey);

            activeValue = string.Join("+", tokens);
            isRecording = false;
            RenderKeycaps();
            onCommit(activeValue);
        };

        resetBtn.Click += (_, _) =>
        {
            activeValue = defaultCombo;
            isRecording = false;
            RenderKeycaps();
            onCommit(activeValue);
        };

        RenderKeycaps();

        var rightWrap = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { recordBtn, resetBtn }
        };

        return CreateRowCard(iconGlyph, title, $"默认 {defaultCombo}", rightWrap);
    }

    private static string FormatRecordedKeyName(Key key)
    {
        if (key is >= Key.D0 and <= Key.D9)
        {
            return ((char)('0' + (key - Key.D0))).ToString();
        }

        if (key is >= Key.A and <= Key.Z)
        {
            return key.ToString().ToUpperInvariant();
        }

        if (key is >= Key.F1 and <= Key.F12)
        {
            return key.ToString().ToUpperInvariant();
        }

        return key switch
        {
            Key.Space => "Space",
            Key.Return => "Enter",
            Key.Tab => "Tab",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Left => "Left",
            Key.Right => "Right",
            _ => key.ToString()
        };
    }

    private (string Value, string Label)[] BuildLocalMonitorOptions(string? currentId)
    {
        var list = new List<(string Value, string Label)>
        {
            ("Primary", "主显示器（自动跟随系统主屏）")
        };

        try
        {
            var screens = Screens?.All;
            if (screens is not null)
            {
                for (var i = 0; i < screens.Count; i++)
                {
                    var scr = screens[i];
                    var id = !string.IsNullOrWhiteSpace(scr.DisplayName)
                        ? scr.DisplayName.Trim()
                        : $"DISPLAY{i + 1}";
                    var roleTag = scr.IsPrimary ? "主屏" : "扩展屏";
                    var scalePct = (int)Math.Round(scr.Scaling * 100);
                    var label = $"显示器 {i + 1}（{roleTag} · {scr.Bounds.Width}×{scr.Bounds.Height} · {scalePct}%）";
                    if (!list.Any(x => string.Equals(x.Value, id, StringComparison.OrdinalIgnoreCase)))
                    {
                        list.Add((id, label));
                    }
                }
            }
        }
        catch
        {
            // 多屏枚举异常时保留 Primary 选项。
        }

        if (!string.IsNullOrWhiteSpace(currentId) &&
            !list.Any(x => string.Equals(x.Value, currentId, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add((currentId, $"{currentId}（已记住 · 当前未接入）"));
        }

        return [.. list];
    }

    private async Task ShowLocalPasswordManageDialogAsync(bool isRemoveMode)
    {
        var security = App.CurrentApp.FRandomSecurity;
        var hasExisting = security.HasLocalPasswordConfigured();

        var oldPwdBox = new TextBox
        {
            PasswordChar = '•',
            PlaceholderText = "请输入当前教师口令"
        };
        var newPwdBox = new TextBox
        {
            PasswordChar = '•',
            PlaceholderText = "请输入新口令（至少 4 位字符）"
        };
        var confirmPwdBox = new TextBox
        {
            PasswordChar = '•',
            PlaceholderText = "再次输入新口令确认"
        };
        var revealCheck = new CheckBox
        {
            Content = "明文显示输入的口令",
            FontSize = 12
        };
        revealCheck.IsCheckedChanged += (_, _) =>
        {
            var ch = revealCheck.IsChecked == true ? '\0' : '•';
            oldPwdBox.PasswordChar = ch;
            newPwdBox.PasswordChar = ch;
            confirmPwdBox.PasswordChar = ch;
        };

        var errorText = new TextBlock
        {
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#FFDC2626")),
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap
        };

        var body = new StackPanel { Spacing = 10, MinWidth = 340 };
        if (hasExisting)
        {
            body.Children.Add(new TextBlock { Text = "当前教师口令", FontSize = 12.5, FontWeight = FontWeight.Medium });
            body.Children.Add(oldPwdBox);
        }

        if (!isRemoveMode)
        {
            body.Children.Add(new TextBlock { Text = hasExisting ? "新口令" : "设置口令", FontSize = 12.5, FontWeight = FontWeight.Medium });
            body.Children.Add(newPwdBox);
            body.Children.Add(confirmPwdBox);
        }
        else
        {
            body.Children.Add(new TextBlock
            {
                Text = "清除本地口令后，离线状态下将不再弹出本地口令验证。",
                FontSize = 12,
                Foreground = ResolveSecondaryTextBrush(),
                TextWrapping = TextWrapping.Wrap
            });
        }

        body.Children.Add(revealCheck);
        body.Children.Add(errorText);

        var dialog = new FAContentDialog
        {
            Title = isRemoveMode ? "清除本地教师口令" : (hasExisting ? "修改本地教师口令" : "设置本地教师口令"),
            PrimaryButtonText = isRemoveMode ? "确认清除" : "保存口令",
            CloseButtonText = "取消",
            DefaultButton = FAContentDialogButton.Primary,
            Content = body
        };

        dialog.PrimaryButtonClick += async (_, args) =>
        {
            if (hasExisting && !security.VerifyLocalPassword(oldPwdBox.Text ?? string.Empty))
            {
                errorText.Text = "当前口令不正确，请重新输入。";
                errorText.IsVisible = true;
                args.Cancel = true;
                return;
            }

            if (isRemoveMode)
            {
                var deferral = args.GetDeferral();
                try
                {
                    await security.SetLocalPasswordAsync(string.Empty);
                }
                finally
                {
                    deferral.Complete();
                }
                return;
            }

            var nextPwd = (newPwdBox.Text ?? string.Empty).Trim();
            if (nextPwd.Length < 4)
            {
                errorText.Text = "口令长度至少需要 4 位字符。";
                errorText.IsVisible = true;
                args.Cancel = true;
                return;
            }

            if (!string.Equals(nextPwd, (confirmPwdBox.Text ?? string.Empty).Trim(), StringComparison.Ordinal))
            {
                errorText.Text = "两次输入的新口令不一致，请检查。";
                errorText.IsVisible = true;
                args.Cancel = true;
                return;
            }

            var saveDeferral = args.GetDeferral();
            try
            {
                await security.SetLocalPasswordAsync(nextPwd);
            }
            finally
            {
                saveDeferral.Complete();
            }
        };

        var result = await dialog.ShowAsync(this);
        if (result == FAContentDialogResult.Primary)
        {
            RenderCurrentPage();
            _ = App.CurrentApp.Notifications.NotifyAsync(
                isRemoveMode ? "已清除本地教师口令" : "本地教师口令已保存",
                severity: Services.InkGlideNotificationSeverity.Success,
                durationMs: 2200);
        }
    }
}
