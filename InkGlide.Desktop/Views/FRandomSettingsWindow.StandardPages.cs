using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Controls;
using InkGlide.Core.Models;
using InkGlide.FRandom.Engine;
using InkGlide.FRandom.Models;
using InkGlide.FRandom.Services;

namespace InkGlide.Desktop.Views;

/// <summary>
/// FRandom 常规设置页集合（7 页精简导航中的 5 个常规页面）：
/// 采用 Hero 状态卡、胶囊分段视图、可折叠分组子项与实时舞台/文案预览，避免平铺堆叠。
/// </summary>
public sealed partial class FRandomSettingsWindow
{
    private int _previewTemplateIndex;

    // 1. 概览与常规

    private void BuildOverviewPage(StackPanel host)
    {
        var s = CurrentSettings;
        var activeRoster = Store.GetActiveRoster();
        var activeCount = activeRoster.Students.Count(st => st.IsActive);
        var drawnSet = activeRoster.DrawnStudentKeys.ToHashSet(StringComparer.Ordinal);
        var remainCount = activeRoster.Students.Count(st => st.IsActive && !drawnSet.Contains(ClassRoster.GetStudentKey(st)));
        var todayLocal = DateTime.Now.Date;
        var todayDraws = Store.History.Count(h => h.TimestampUtc.ToLocalTime().Date == todayLocal);
        var proofCount = Store.History.Count(h => h.VerifiableProof is not null);
        var isConnected = App.CurrentApp.FabricBus.IsConnected;
        var hideVerification = s.FRandomOrchestrationEnabled;
        var effectiveAlgo = hideVerification && s.FRandomAlgorithm == FRandomAlgorithm.VerifiableChaCha20
            ? FRandomAlgorithm.FairWeighted
            : s.FRandomAlgorithm;
        var algoLabel = effectiveAlgo switch
        {
            FRandomAlgorithm.FairWeighted => "公平保底加权",
            FRandomAlgorithm.PureCsprng => "纯真随机",
            FRandomAlgorithm.VerifiableChaCha20 => "ChaCha20 可验证",
            _ => "公平保底加权"
        };

        // 顶部 3 列状态概览 Hero 卡
        var heroGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*,*"),
            ColumnSpacing = 12,
            Margin = new Thickness(0, 0, 0, 6)
        };

        heroGrid.Children.Add(SetCol(CreateHeroMetricCard(
            FluentIcons.PeopleRegular,
            "当前名册",
            $"{remainCount} / {activeCount}",
            $"剩余待抽 · {activeRoster.Name}",
            $"共 {Store.Rosters.Count} 份名册",
            "管理名单",
            isAccentAction: false,
            () => NavigateToPage("rosters")), 0));

        heroGrid.Children.Add(SetCol(CreateHeroMetricCard(
            hideVerification ? FluentIcons.HistoryRegular : FluentIcons.ShieldCheckmarkRegular,
            hideVerification ? "抽选记录" : "抽选与验证",
            $"今日 {todayDraws} 次",
            $"算法：{algoLabel}",
            !hideVerification && proofCount > 0 ? $"{proofCount} 条可验凭证" : $"累计 {Store.History.Count} 次",
            hideVerification ? "查看历史" : "公平验证",
            isAccentAction: false,
            () => NavigateToPage(hideVerification ? "history-manage" : "verification")), 1));

        var linkageValue = isConnected
            ? (string.IsNullOrWhiteSpace(Coordinator.ActiveSubjectName) ? "已联机" : Coordinator.ActiveSubjectName)
            : "独立运行";
        var linkageSub = isConnected
            ? (s.FRandomFollowHostSubject ? "已开启按学科自动切名单" : "未开启学科自动切名单")
            : "点名、计时与名册本地可用";
        heroGrid.Children.Add(SetCol(CreateHeroMetricCard(
            FluentIcons.PlugConnectedRegular,
            "ClassFabric 协同",
            linkageValue,
            linkageSub,
            isConnected ? "在线" : "离线",
            "打开课堂点名",
            isAccentAction: true,
            () => App.CurrentApp.ShowFRandomWindow("rollcall"),
            badgeDotHex: isConnected ? "#FF10B981" : null), 2));

        host.Children.Add(heroGrid);

        host.Children.Add(CreateSectionHeader(FluentIcons.OptionsRegular, "日常偏好与主界面"));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.FlashRegular,
            "简洁模式",
            "主窗体仅保留点名、历史记录与设置入口，隐藏抽奖等扩展功能。",
            s.FRandomSimpleModeEnabled,
            v => SaveSetting("frandom.simpleModeEnabled", m => m.FRandomSimpleModeEnabled = v)));

        // 主界面布局与控制栏：相关子选项收拢为折叠子项
        var layoutExp = CreateSelectExpander(
            FluentIcons.PanelLeftFilled,
            "主界面布局与控制面板",
            "调整点名按钮栏停靠方向、窗口置顶及辅助按钮显示。",
            [
                ("right", "控制栏居右下角"),
                ("left", "控制栏居左下角")
            ],
            s.FRandomControlPanelOnLeft ? "left" : "right",
            val => SaveSetting("frandom.ui.controlPanelOnLeft", m => m.FRandomControlPanelOnLeft = val == "left"));
        layoutExp.Items.Add(CreateToggleSubItem(
            FluentIcons.ArrowMaximizeRegular,
            "点名主窗口置顶",
            "保持 FRandom 点名窗口位于普通桌面应用上方。",
            s.FRandomMainWindowTopmost,
            v => SaveSetting("frandom.ui.mainWindowTopmost", m => m.FRandomMainWindowTopmost = v)));
        layoutExp.Items.Add(CreateToggleSubItem(
            FluentIcons.ArrowResetRegular,
            "显示「重置」按钮",
            "在控制面板顶部提供一键重置本轮进度与清空当前结果按钮。",
            s.FRandomShowResetButton,
            v => SaveSetting("frandom.ui.showResetButton", m => m.FRandomShowResetButton = v)));
        layoutExp.Items.Add(CreateToggleSubItem(
            FluentIcons.DocumentRegular,
            "显示「查看剩余名单」按钮",
            "随时展开抽屉查看本轮尚未抽到的学生或剩余奖品。",
            s.FRandomShowRemainingButton,
            v => SaveSetting("frandom.ui.showRemainingButton", m => m.FRandomShowRemainingButton = v)));
        layoutExp.Items.Add(CreateToggleSubItem(
            FluentIcons.InfoRegular,
            "显示底部人数统计",
            "在控制面板底部展示在册总人数与本轮剩余人数。",
            s.FRandomShowCountSummary,
            v => SaveSetting("frandom.ui.showCountSummary", m => m.FRandomShowCountSummary = v)));
        host.Children.Add(layoutExp);

        // 极速闪抽与独立迷你悬浮窗：收拢为单一可展开卡片
        var quickExp = CreateToggleExpander(
            FluentIcons.TargetRegular,
            "批注栏长按滑轨闪抽",
            "长按桌面批注栏「点名」按钮，滑动选择 1–6 人松手即刻揭晓。",
            s.FRandomLongPressSlideQuickPick,
            v => SaveSetting("frandom.longPressSlideQuickPick", m => m.FRandomLongPressSlideQuickPick = v));
        quickExp.Items.Add(CreateSliderSubItem(
            FluentIcons.TimerRegular,
            "闪抽防误触连点间隔",
            "避免大屏触控误触双击连续触发两次闪抽。",
            0, 3000, 100, s.FRandomQuickPickDebounceMs, "0 ms",
            v => SaveSetting("frandom.quickPickDebounceMs", m => m.FRandomQuickPickDebounceMs = (int)Math.Round(v))));
        quickExp.Items.Add(CreateToggleSubItem(
            FluentIcons.AppsRegular,
            "显示独立迷你点名悬浮窗",
            "默认关闭以保持桌面清爽；纯点名场景可开启贴边迷你入口。",
            s.FRandomStandaloneFloatWindow,
            v => SaveSetting("frandom.standaloneFloatWindow", m => m.FRandomStandaloneFloatWindow = v)));
        quickExp.Items.Add(CreateSliderSubItem(
            FluentIcons.ColorRegular,
            "迷你悬浮窗不透明度",
            "调节独立迷你悬浮窗在桌面上的透明程度。",
            0.4, 1.0, 0.05, s.FRandomStandaloneFloatOpacity, "0%",
            v => SaveSetting("frandom.standaloneFloatOpacity", m => m.FRandomStandaloneFloatOpacity = v)));
        host.Children.Add(quickExp);
    }

    // 2. 抽取与展示（分段 Tab：抽取策略 / 舞台与结果 / 课表联动）

    private void BuildDrawExperiencePage(StackPanel host)
    {
        host.Children.Add(CreateSegmentedTabBar(
            [
                (FluentIcons.GaugeRegular, "抽取策略"),
                (FluentIcons.ColorRegular, "舞台与结果"),
                (FluentIcons.PlugConnectedRegular, "课表联动")
            ],
            _drawExperienceTab,
            idx =>
            {
                _drawExperienceTab = idx;
                RenderCurrentPage();
            }));

        switch (_drawExperienceTab)
        {
            case 1:
                BuildStageAndResultTab(host);
                break;
            case 2:
                BuildLinkageTab(host);
                break;
            default:
                BuildDrawStrategyTab(host);
                break;
        }
    }

    private void BuildDrawStrategyTab(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader(FluentIcons.PlayFilled, "抽取节奏与动效", isFirst: true));

        var animExp = CreateSelectExpander(
            FluentIcons.PlayFilled,
            "点名滚动动画模式",
            "决定点击「开始」后的滚动与定格方式，可随时切为手动停止或无动画直出。",
            [
                ("0", "自动滚动并定格（推荐）"),
                ("1", "手动点击「停止」定格"),
                ("2", "无滚动动画，直接揭晓")
            ],
            s.FRandomAnimationMode.ToString(),
            val => SaveSetting("frandom.ui.animationMode", m => m.FRandomAnimationMode = int.TryParse(val, out var mode) ? mode : 0));
        animExp.IsExpanded = s.FRandomAnimationMode != 2;
        animExp.Items.Add(CreateSelectSubItem(
            FluentIcons.SparkleRegular,
            "多人揭晓悬念动效风格",
            "控制点名与抽奖从滚动切到定格的过渡动效，均采用等宽槽位防抖动。",
            [
                ("0", "逐个定格上浮（推荐）"),
                ("1", "整体上浮淡入"),
                ("2", "横向微晃定格"),
                ("3", "纯净直接轮换")
            ],
            s.FRandomAnimationStyle.ToString(),
            val => SaveSetting("frandom.ui.animationStyle", m => m.FRandomAnimationStyle = int.TryParse(val, out var style) ? style : 0)));
        host.Children.Add(animExp);

        host.Children.Add(CreateSectionHeader(FluentIcons.ShieldCheckmarkRegular, "随机算法与公平保底"));

        var hideVerification = s.FRandomOrchestrationEnabled;
        var algoOptions = hideVerification
            ? new (string, string)[]
            {
                (nameof(FRandomAlgorithm.FairWeighted), "公平加权（保底轮换，推荐）"),
                (nameof(FRandomAlgorithm.PureCsprng), "纯真随机（操作系统 CSPRNG）")
            }
            : new (string, string)[]
            {
                (nameof(FRandomAlgorithm.FairWeighted), "公平加权（保底轮换，推荐）"),
                (nameof(FRandomAlgorithm.PureCsprng), "纯真随机（操作系统 CSPRNG）"),
                (nameof(FRandomAlgorithm.VerifiableChaCha20), "ChaCha20 可验证公开透明随机")
            };
        var selectedAlgo = hideVerification && s.FRandomAlgorithm == FRandomAlgorithm.VerifiableChaCha20
            ? FRandomAlgorithm.FairWeighted
            : s.FRandomAlgorithm;

        var algoExp = CreateSelectExpander(
            FluentIcons.PeopleRegular,
            "抽选算法模式",
            hideVerification
                ? "默认采用保底全覆盖加权，既保留随机悬念又避免个别同学短期内反复被点。"
                : "默认采用保底全覆盖加权，既保留悬念又避免个别同学反复被点；需要公开复核时可切换可验证模式。",
            algoOptions,
            selectedAlgo.ToString(),
            val => SaveSetting("frandom.randomAlgorithm", m => m.FRandomAlgorithm = Enum.Parse<FRandomAlgorithm>(val), rebuildPage: true));
        algoExp.IsExpanded = selectedAlgo == FRandomAlgorithm.FairWeighted;
        algoExp.Items.Add(CreateToggleSubItem(
            FluentIcons.CheckmarkCircleRegular,
            "首轮全班保底覆盖",
            "优先确保全班在册同学都被抽到一次后再开启下一轮。",
            s.FRandomFirstRoundFullCover,
            v => SaveSetting("frandom.fairness.firstRoundFullCover", m => m.FRandomFirstRoundFullCover = v)));
        algoExp.Items.Add(CreateSliderSubItem(
            FluentIcons.GaugeRegular,
            "抽中次数最大领先差额",
            "当某位同学被抽次数超出全班最低次数该差额后，自动压低再次抽中权重。",
            1, 5, 1, s.FRandomMaxLeadTiers, "0 次",
            v => SaveSetting("frandom.fairness.maxLeadTiers", m => m.FRandomMaxLeadTiers = (int)Math.Round(v))));
        algoExp.Items.Add(CreateSliderSubItem(
            FluentIcons.ArrowSyncRegular,
            "防连续重复冷却轮数",
            "刚被抽中的同学在接下来若干轮内大幅降低再次抽中概率。",
            0, 5, 1, s.FRandomCooldownRounds, "0 轮",
            v => SaveSetting("frandom.fairness.cooldownRounds", m => m.FRandomCooldownRounds = (int)Math.Round(v))));
        host.Children.Add(algoExp);

        host.Children.Add(CreateSelectExpander(
            FluentIcons.ArrowResetRegular,
            "不重复抽选周期",
            "决定已抽中同学何时重新放回待抽候选池。",
            [
                (nameof(FRandomRepeatPolicy.NoRepeatUntilExhausted), "全员抽完一轮后自动重置（默认）"),
                (nameof(FRandomRepeatPolicy.NoRepeatSession), "本次打开期间不重复"),
                (nameof(FRandomRepeatPolicy.NoRepeatPersistent), "跨课持续不重复直至手动重置"),
                (nameof(FRandomRepeatPolicy.AllowRepeat), "每次放回，允许重复")
            ],
            s.FRandomRepeatPolicy.ToString(),
            val => SaveSetting("frandom.repeatPolicy", m => m.FRandomRepeatPolicy = Enum.Parse<FRandomRepeatPolicy>(val))));

        host.Children.Add(CreateSectionHeader(FluentIcons.NumberSymbolRegular, "抽取数字模式区间"));

        var minNum = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 99999,
            Increment = 1,
            FormatString = "0",
            Value = s.FRandomNumberRangeMin,
            Width = 108
        };
        var maxNum = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 100000,
            Increment = 1,
            FormatString = "0",
            Value = s.FRandomNumberRangeMax,
            Width = 108
        };
        minNum.ValueChanged += (_, _) =>
        {
            var lo = (int)Math.Round((double)(minNum.Value ?? 1));
            if (lo == CurrentSettings.FRandomNumberRangeMin) return;
            SaveSetting("frandom.number.rangeMin", m =>
            {
                m.FRandomNumberRangeMin = lo;
                if (m.FRandomNumberRangeMax <= lo) m.FRandomNumberRangeMax = lo + 1;
            });
        };
        maxNum.ValueChanged += (_, _) =>
        {
            var hi = (int)Math.Round((double)(maxNum.Value ?? 50));
            if (hi == CurrentSettings.FRandomNumberRangeMax) return;
            SaveSetting("frandom.number.rangeMax", m =>
            {
                m.FRandomNumberRangeMax = Math.Max(m.FRandomNumberRangeMin + 1, hi);
            });
        };

        host.Children.Add(CreateActionExpander(
            FluentIcons.NumberSymbolRegular,
            "默认起止数字范围",
            "在点名页名单下拉中选择「抽取数字」时默认套用的起止区间。",
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    minNum,
                    new TextBlock { Text = "至", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 },
                    maxNum
                }
            }));
    }

    private void BuildStageAndResultTab(StackPanel host)
    {
        var s = CurrentSettings;

        // 实时迷你舞台预览卡：调节字号、序号、卡片框、头像、标签时即时响应
        var previewStageHost = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(20, 16),
            BorderThickness = new Thickness(1),
            Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF", "#FF26262A"),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#18000000", "#1FFFFFFF"),
            Margin = new Thickness(0, 2, 0, 4)
        };
        var previewCenterSlot = new ContentControl
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var previewFontSize = s.FRandomResultFontSize;
        var previewShowId = s.FRandomShowIdInStage;
        var previewCardStyle = s.FRandomResultCardStyle;
        var previewAvatar = s.FRandomBatchAvatarEnabled;
        var previewTags = s.FRandomShowStudentTags;

        void RefreshStagePreview()
        {
            var scaledFont = Math.Clamp(previewFontSize * 0.62, 18, 44);
            var idText = previewShowId ? "01  " : string.Empty;

            var nameRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (previewAvatar)
            {
                nameRow.Children.Add(new Border
                {
                    Width = Math.Clamp(scaledFont * 1.15, 32, 52),
                    Height = Math.Clamp(scaledFont * 1.15, 32, 52),
                    CornerRadius = new CornerRadius(999),
                    Background = ResolveBrush("AccentFillColorDefaultBrush", "#FF2563EB", "#FF3B82F6"),
                    Child = new TextBlock
                    {
                        Text = "林",
                        FontSize = Math.Clamp(scaledFont * 0.5, 14, 22),
                        FontWeight = FontWeight.SemiBold,
                        Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
            }

            var textCol = new StackPanel
            {
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center
            };
            textCol.Children.Add(new TextBlock
            {
                Text = $"{idText}林清秋",
                FontSize = scaledFont,
                FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            if (previewTags)
            {
                textCol.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        CreateMiniPill("第一组"),
                        CreateMiniPill("女")
                    }
                });
            }
            nameRow.Children.Add(textCol);

            previewCenterSlot.Content = previewCardStyle
                ? new Border
                {
                    Padding = new Thickness(24, 14),
                    CornerRadius = new CornerRadius(12),
                    BorderThickness = new Thickness(1),
                    Background = ResolveBrush("ControlFillColorDefaultBrush", "#FFF9FAFB", "#FF313136"),
                    BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#20000000", "#26FFFFFF"),
                    Child = nameRow
                }
                : nameRow;
        }

        RefreshStagePreview();

        var previewOverlayBtn = new Button
        {
            Content = "演示屏幕结果浮窗",
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6)
        };
        previewOverlayBtn.Click += (_, _) => TriggerSampleOverlayPreview();

        var previewGrid = new Grid
        {
            RowDefinitions = RowDefinitions.Parse("Auto,Auto"),
            RowSpacing = 12
        };
        var previewHeader = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
        previewHeader.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                CreateIconText(FluentIcons.EyeRegular, 14),
                new TextBlock
                {
                    Text = "主舞台实时预览",
                    FontSize = 12.5,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF52525B", "#FFA1A1AA")
                }
            }
        });
        previewHeader.Children.Add(SetCol(previewOverlayBtn, 1));
        previewGrid.Children.Add(SetRow(previewHeader, 0));
        previewGrid.Children.Add(SetRow(new Border
        {
            MinHeight = 96,
            Padding = new Thickness(12, 8),
            CornerRadius = new CornerRadius(8),
            Background = ResolveBrush("LayerFillColorAltBrush", "#FFF4F5F7", "#FF1E1E22"),
            Child = previewCenterSlot
        }, 1));
        previewStageHost.Child = previewGrid;
        host.Children.Add(previewStageHost);

        host.Children.Add(CreateSectionHeader(FluentIcons.ColorRegular, "主窗体结果舞台"));

        var stageExp = CreateSliderExpander(
            FluentIcons.ZoomInRegular,
            "结果姓名显示字号",
            "控制点名主窗体中央舞台展示抽中姓名时的基准字体大小，上方预览实时联动。",
            24, 96, 2, s.FRandomResultFontSize, "0 pt",
            v =>
            {
                previewFontSize = (int)Math.Round(v);
                RefreshStagePreview();
                SaveSetting("frandom.ui.resultFontSize", m => m.FRandomResultFontSize = previewFontSize);
            });
        stageExp.IsExpanded = true;
        stageExp.Items.Add(CreateToggleSubItem(
            FluentIcons.NumberSymbolRegular,
            "姓名旁显示序号 / 编号",
            "开启后在结果大字前显示学号（如 01 林清秋）。",
            s.FRandomShowIdInStage,
            v =>
            {
                previewShowId = v;
                RefreshStagePreview();
                SaveSetting("frandom.ui.showIdInStage", m => m.FRandomShowIdInStage = v);
            }));
        stageExp.Items.Add(CreateToggleSubItem(
            FluentIcons.GridRegular,
            "使用卡片样式包裹结果",
            "为每位抽中同学加上圆角边框底板；关闭则保持极简大字排布。",
            s.FRandomResultCardStyle,
            v =>
            {
                previewCardStyle = v;
                RefreshStagePreview();
                SaveSetting("frandom.ui.resultCardStyle", m => m.FRandomResultCardStyle = v);
            }));
        stageExp.Items.Add(CreateToggleSubItem(
            FluentIcons.ImageAddRegular,
            "在结果中展示学生头像",
            "配合「成员名单」中的批量头像匹配，抽中时同步展示圆形头像。",
            s.FRandomBatchAvatarEnabled,
            v =>
            {
                previewAvatar = v;
                RefreshStagePreview();
                SaveSetting("frandom.batchAvatarEnabled", m => m.FRandomBatchAvatarEnabled = v);
            }));
        stageExp.Items.Add(CreateToggleSubItem(
            FluentIcons.InfoRegular,
            "在结果下方展示分组与性别标签",
            "在主舞台姓名下方附带展示同学的小组与性别信息。",
            s.FRandomShowStudentTags,
            v =>
            {
                previewTags = v;
                RefreshStagePreview();
                SaveSetting("frandom.ui.showStudentTags", m => m.FRandomShowStudentTags = v);
            }));
        host.Children.Add(stageExp);

        host.Children.Add(CreateSectionHeader(FluentIcons.SparkleRegular, "闪抽浮窗与全屏大幕"));

        var overlayExp = CreateSelectExpander(
            FluentIcons.TargetRegular,
            "闪抽与外部结果呈现方式",
            "控制批注栏闪抽、托盘闪抽与 ClassFabric 自动化触发时的屏幕呈现方式。",
            [
                (nameof(FRandomResultDisplayMode.FloatingCard), "轻量悬浮结果卡片（默认）"),
                (nameof(FRandomResultDisplayMode.FullscreenGrid), "全屏网格逐个点亮"),
                (nameof(FRandomResultDisplayMode.FullscreenText), "全屏流式大字打字机"),
                (nameof(FRandomResultDisplayMode.InlineOnly), "仅在点名窗口内显示")
            ],
            s.FRandomResultDisplayMode.ToString(),
            val => SaveSetting("frandom.result.displayMode", m => m.FRandomResultDisplayMode = Enum.Parse<FRandomResultDisplayMode>(val)));
        overlayExp.Items.Add(CreateToggleSubItem(
            FluentIcons.FullScreenMaximizeRegular,
            "主窗体内点名时启用全屏大幕",
            "开启后在主窗体点击开始将由全屏大幕直接接管滚动与揭晓。",
            s.FRandomFullscreenOnMainWindow,
            v => SaveSetting("frandom.ui.fullscreenOnMainWindow", m => m.FRandomFullscreenOnMainWindow = v)));
        overlayExp.Items.Add(CreateCustomFooterSubItem(
            FluentIcons.AppsRegular,
            "悬浮结果卡片停靠位置",
            "自动避让顶部课表岛条，点击直观切换停靠方位。",
            BuildPositionPillPicker(s.FRandomResultCardPosition)));
        overlayExp.Items.Add(CreateSliderSubItem(
            FluentIcons.ClockRegular,
            "悬浮卡片自动关闭时间",
            "设为 0 秒时保持显示，直至手动关闭或按 Esc。",
            0, 30, 1, s.FRandomResultAutoCloseSec, "0 秒",
            v => SaveSetting("frandom.result.autoCloseSec", m => m.FRandomResultAutoCloseSec = (int)Math.Round(v))));
        overlayExp.Items.Add(CreateSliderSubItem(
            FluentIcons.TimerRegular,
            "全屏滚动揭晓时长",
            "控制全屏点名滚动减速直至定格的悬念时长。",
            500, 5000, 100, s.FRandomResultFullscreenRollMs, "0 ms",
            v => SaveSetting("frandom.result.fullscreenRollMs", m => m.FRandomResultFullscreenRollMs = (int)Math.Round(v))));
        overlayExp.Items.Add(CreateToggleSubItem(
            FluentIcons.PlugConnectedRegular,
            "同步推送至 ClassFabric 顶部岛条",
            "抽中结果同时通过课表顶部岛条柔和提示。",
            s.FRandomResultPushToHostIsland,
            v => SaveSetting("frandom.result.pushToHostIsland", m => m.FRandomResultPushToHostIsland = v)));
        host.Children.Add(overlayExp);
    }

    private void BuildLinkageTab(StackPanel host)
    {
        var s = CurrentSettings;
        var isConnected = App.CurrentApp.FabricBus.IsConnected;
        var subjectDesc = isConnected
            ? $"已联机 ClassFabric · 当前学科：{(string.IsNullOrWhiteSpace(Coordinator.ActiveSubjectName) ? "课间或未排课" : Coordinator.ActiveSubjectName)}"
            : "当前未检测到运行中的 ClassFabric，本地所有点名与名册功能均正常可用。";

        host.Children.Add(CreateStatusBannerCard(
            isConnected ? FluentIcons.PlugConnectedFilled : FluentIcons.PlugConnectedRegular,
            isConnected ? "ClassFabric 协同总线已连接" : "当前以独立模式运行",
            subjectDesc,
            isConnected ? "#FF10B981" : null));

        host.Children.Add(CreateSectionHeader(FluentIcons.ArrowSyncRegular, "学科名册与课间防护"));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.ArrowSyncRegular,
            "按当前上课学科自动切换名册",
            "联机时根据课表当前学科，自动切换在「成员名单」中已绑定该学科的班级或分层名单。",
            s.FRandomFollowHostSubject,
            v => SaveSetting("frandom.linkage.followHostSubject", m => m.FRandomFollowHostSubject = v)));

        host.Children.Add(CreateSelectExpander(
            FluentIcons.ShieldLockRegular,
            "课间休息时的点名限制",
            "防止下课期间学生随意点击大屏刷抽人记录。",
            [
                (nameof(BreakDrawPolicy.Allow), "允许课间正常点名"),
                (nameof(BreakDrawPolicy.BlockWithToast), "课间禁用并柔和提示"),
                (nameof(BreakDrawPolicy.RequireAuth), "课间需要教师验证")
            ],
            s.FRandomDrawPolicyInBreak.ToString(),
            val => SaveSetting("frandom.linkage.drawPolicyInBreak", m => m.FRandomDrawPolicyInBreak = Enum.Parse<BreakDrawPolicy>(val))));
    }

    // 3. 语音、音效与文案库（分段 Tab：语音与音效 / 趣味文案库）

    private void BuildAudioTextPage(StackPanel host)
    {
        host.Children.Add(CreateSegmentedTabBar(
            [
                (FluentIcons.Speaker2Regular, "语音与音效"),
                (FluentIcons.DocumentRegular, "趣味文案库")
            ],
            _audioTextTab,
            idx =>
            {
                _audioTextTab = idx;
                RenderCurrentPage();
            }));

        if (_audioTextTab == 1)
        {
            BuildTextLibraryTab(host);
        }
        else
        {
            BuildVoiceAndAudioTab(host);
        }
    }

    private void BuildVoiceAndAudioTab(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader(FluentIcons.Speaker2Regular, "语音播报", isFirst: true));

        var auditionBtn = new Button
        {
            Content = "试听播报",
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6)
        };
        auditionBtn.Click += async (_, _) =>
        {
            var sample = RenderSampleAnnouncement(0);
            await App.CurrentApp.FRandomSpeech.SpeakAsync(sample, clearPrevious: true);
        };

        var voiceToggle = new ToggleSwitch
        {
            IsChecked = s.FRandomVoiceEnabled,
            OnContent = string.Empty,
            OffContent = string.Empty
        };
        voiceToggle.IsCheckedChanged += (_, _) =>
            SaveSetting("frandom.voice.enabled", m => m.FRandomVoiceEnabled = voiceToggle.IsChecked == true);

        var voiceExp = new FASettingsExpander
        {
            Header = "开启抽中结果语音播报",
            Description = "点名或抽奖揭晓后自动朗读抽中姓名与趣味文案。",
            IconSource = CreateNavIconSource(FluentIcons.Speaker2Regular),
            IsExpanded = s.FRandomVoiceEnabled,
            Footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { auditionBtn, voiceToggle }
            }
        };
        voiceExp.Items.Add(CreateToggleSubItem(
            FluentIcons.PlugConnectedRegular,
            "联机时优先复用 ClassFabric 语音引擎",
            "与课表提醒音色保持一致，离线时自动回退至本机系统语音。",
            s.FRandomVoicePreferHostSpeech,
            v => SaveSetting("frandom.voice.preferHostSpeech", m => m.FRandomVoicePreferHostSpeech = v)));
        voiceExp.Items.Add(CreateSliderSubItem(
            FluentIcons.GaugeRegular,
            "本地语音朗读语速",
            "使用系统离线语音时的播报速率倍率。",
            0.5, 2.0, 0.1, s.FRandomVoiceLocalVoiceRate, "0.0×",
            v => SaveSetting("frandom.voice.localVoiceRate", m => m.FRandomVoiceLocalVoiceRate = v)));
        host.Children.Add(voiceExp);

        host.Children.Add(CreateSectionHeader(FluentIcons.SparkleRegular, "过程音乐与揭晓音效"));

        // 过程背景音乐（BGM）
        var bgmToggle = new ToggleSwitch
        {
            IsChecked = s.FRandomAudioBgmEnabled,
            OnContent = string.Empty,
            OffContent = string.Empty
        };
        bgmToggle.IsCheckedChanged += (_, _) =>
            SaveSetting("frandom.audio.bgmEnabled", m => m.FRandomAudioBgmEnabled = bgmToggle.IsChecked == true);

        var bgmPreviewBtn = new Button
        {
            Content = App.CurrentApp.FRandomAudio.IsPreviewPlaying ? "停止试听" : "试听音乐",
            IsEnabled = !string.IsNullOrWhiteSpace(s.FRandomAudioBgmPath) && File.Exists(s.FRandomAudioBgmPath),
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6)
        };
        bgmPreviewBtn.Click += (_, _) =>
        {
            if (App.CurrentApp.FRandomAudio.IsPreviewPlaying)
            {
                App.CurrentApp.FRandomAudio.StopPreview();
                bgmPreviewBtn.Content = "试听音乐";
            }
            else if (!string.IsNullOrWhiteSpace(CurrentSettings.FRandomAudioBgmPath))
            {
                App.CurrentApp.FRandomAudio.PlayPreview(
                    CurrentSettings.FRandomAudioBgmPath,
                    CurrentSettings.FRandomAudioBgmVolume,
                    loop: true);
                bgmPreviewBtn.Content = "停止试听";
            }
        };

        var bgmFileName = !string.IsNullOrWhiteSpace(s.FRandomAudioBgmPath) && File.Exists(s.FRandomAudioBgmPath)
            ? Path.GetFileName(s.FRandomAudioBgmPath)
            : "尚未选择音乐文件";
        var pickBgmBtn = new Button { Content = "选择音频...", Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(6) };
        pickBgmBtn.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择抽取过程背景音乐（.mp3 / .wav）",
                AllowMultiple = false,
                FileTypeFilter = AudioImportFileTypes
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            SaveSetting("frandom.audio.bgmPath", m =>
            {
                m.FRandomAudioBgmPath = path;
                m.FRandomAudioBgmEnabled = true;
            }, rebuildPage: true);
        };
        var clearBgmBtn = new Button
        {
            Content = "清除",
            IsEnabled = !string.IsNullOrWhiteSpace(s.FRandomAudioBgmPath),
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6)
        };
        clearBgmBtn.Click += (_, _) =>
        {
            App.CurrentApp.FRandomAudio.StopPreview();
            SaveSetting("frandom.audio.bgmPath", m => m.FRandomAudioBgmPath = null, rebuildPage: true);
        };

        var bgmExp = new FASettingsExpander
        {
            Header = "抽取过程背景音乐（BGM）",
            Description = "滚动点名期间自动循环播放指定音乐，定格揭晓瞬间自动淡停。",
            IconSource = CreateNavIconSource(FluentIcons.MusicNote2Regular),
            IsExpanded = s.FRandomAudioBgmEnabled || !string.IsNullOrWhiteSpace(s.FRandomAudioBgmPath),
            Footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { bgmPreviewBtn, bgmToggle }
            }
        };
        bgmExp.Items.Add(CreateCustomFooterSubItem(
            FluentIcons.FolderOpenRegular,
            "背景音乐文件",
            bgmFileName,
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { pickBgmBtn, clearBgmBtn }
            }));
        bgmExp.Items.Add(CreateSliderSubItem(
            FluentIcons.Speaker2Regular,
            "背景音乐音量",
            "独立控制滚动音乐的响度，不影响系统或其他软件音量。",
            0, 100, 5, s.FRandomAudioBgmVolume, "0'%'",
            v => SaveSetting("frandom.audio.bgmVolume", m => m.FRandomAudioBgmVolume = (int)Math.Round(v))));
        host.Children.Add(bgmExp);

        // 揭晓提示音效（SFX）
        var sfxToggle = new ToggleSwitch
        {
            IsChecked = s.FRandomAudioRevealSfxEnabled,
            OnContent = string.Empty,
            OffContent = string.Empty
        };
        sfxToggle.IsCheckedChanged += (_, _) =>
            SaveSetting("frandom.audio.revealSfxEnabled", m => m.FRandomAudioRevealSfxEnabled = sfxToggle.IsChecked == true);

        var sfxPreviewBtn = new Button
        {
            Content = "试听音效",
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6)
        };
        sfxPreviewBtn.Click += (_, _) =>
            App.CurrentApp.FRandomAudio.PlayPreview(
                CurrentSettings.FRandomAudioRevealSfxPath,
                CurrentSettings.FRandomAudioRevealSfxVolume,
                loop: false);

        var sfxFileName = !string.IsNullOrWhiteSpace(s.FRandomAudioRevealSfxPath) && File.Exists(s.FRandomAudioRevealSfxPath)
            ? $"自定义：{Path.GetFileName(s.FRandomAudioRevealSfxPath)}"
            : "内置柔和双音铃声（默认）";
        var pickSfxBtn = new Button { Content = "自定义音效...", Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(6) };
        pickSfxBtn.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择揭晓提示音效（.mp3 / .wav）",
                AllowMultiple = false,
                FileTypeFilter = AudioImportFileTypes
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            SaveSetting("frandom.audio.revealSfxPath", m =>
            {
                m.FRandomAudioRevealSfxPath = path;
                m.FRandomAudioRevealSfxEnabled = true;
            }, rebuildPage: true);
        };
        var resetSfxBtn = new Button
        {
            Content = "恢复默认",
            IsEnabled = !string.IsNullOrWhiteSpace(s.FRandomAudioRevealSfxPath),
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6)
        };
        resetSfxBtn.Click += (_, _) =>
            SaveSetting("frandom.audio.revealSfxPath", m => m.FRandomAudioRevealSfxPath = null, rebuildPage: true);

        var sfxExp = new FASettingsExpander
        {
            Header = "揭晓提示音效（SFX）",
            Description = "点名或抽奖定格时播放柔和提示音；若抽中成员配有专属音效则自动优先播放。",
            IconSource = CreateNavIconSource(FluentIcons.SparkleRegular),
            IsExpanded = false,
            Footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { sfxPreviewBtn, sfxToggle }
            }
        };
        sfxExp.Items.Add(CreateCustomFooterSubItem(
            FluentIcons.FolderOpenRegular,
            "揭晓音效来源",
            sfxFileName,
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { pickSfxBtn, resetSfxBtn }
            }));
        sfxExp.Items.Add(CreateSliderSubItem(
            FluentIcons.Speaker2Regular,
            "揭晓音效音量",
            "控制定格提示音及成员专属音效的播放响度。",
            0, 100, 5, s.FRandomAudioRevealSfxVolume, "0'%'",
            v => SaveSetting("frandom.audio.revealSfxVolume", m => m.FRandomAudioRevealSfxVolume = (int)Math.Round(v))));
        host.Children.Add(sfxExp);
    }

    private void BuildTextLibraryTab(StackPanel host)
    {
        var s = CurrentSettings;
        var previewText = new TextBlock
        {
            Text = RenderSampleAnnouncement(_previewTemplateIndex),
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        var nextPreviewBtn = new Button
        {
            Content = "换一条预览",
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6)
        };
        nextPreviewBtn.Click += (_, _) =>
        {
            _previewTemplateIndex++;
            previewText.Text = RenderSampleAnnouncement(_previewTemplateIndex);
        };

        var previewCard = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 14),
            BorderThickness = new Thickness(1),
            Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF", "#FF26262A"),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#18000000", "#1FFFFFFF"),
            Child = new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                ColumnSpacing = 12,
                Children =
                {
                    new StackPanel
                    {
                        Spacing = 4,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = "播报文案实时预览",
                                FontSize = 12,
                                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA")
                            },
                            previewText
                        }
                    },
                    SetCol(new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children = { nextPreviewBtn }
                    }, 1)
                }
            }
        };
        host.Children.Add(previewCard);

        host.Children.Add(CreateToggleExpander(
            FluentIcons.EditFilled,
            "启用自定义趣味播报文案",
            "开启后按下方模板组合朗读文案，点击下方占位符胶囊可快速插入字段。",
            s.FRandomVoiceTextLibraryEnabled,
            v => SaveSetting("frandom.voice.textLibraryEnabled", m => m.FRandomVoiceTextLibraryEnabled = v)));

        var rollCallBox = new TextBox
        {
            AcceptsReturn = true,
            Height = 112,
            Text = string.Join(Environment.NewLine, Store.TextLibrary.RollCallTemplates),
            PlaceholderText = "点名播报文案（每行一条），如：有请 {name} 同学回答问题！"
        };
        var lotteryBox = new TextBox
        {
            AcceptsReturn = true,
            Height = 84,
            Text = string.Join(Environment.NewLine, Store.TextLibrary.LotteryTemplates),
            PlaceholderText = "抽奖播报文案（每行一条），如：恭喜抽中 {prize}！"
        };
        TextBox activeTargetBox = rollCallBox;
        rollCallBox.GotFocus += (_, _) => activeTargetBox = rollCallBox;
        lotteryBox.GotFocus += (_, _) => activeTargetBox = lotteryBox;

        var chipWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (token, label) in new[]
        {
            ("{name}", "姓名 {name}"),
            ("{id}", "学号 {id}"),
            ("{group}", "小组 {group}"),
            ("{prize}", "奖品 {prize}")
        })
        {
            var capturedToken = token;
            var chip = new Button
            {
                Content = label,
                FontSize = 12,
                Padding = new Thickness(10, 4),
                Margin = new Thickness(0, 0, 6, 4),
                CornerRadius = new CornerRadius(999)
            };
            chip.Click += (_, _) =>
            {
                var cur = activeTargetBox.Text ?? string.Empty;
                var caret = Math.Clamp(activeTargetBox.CaretIndex, 0, cur.Length);
                activeTargetBox.Text = cur.Insert(caret, capturedToken);
                activeTargetBox.CaretIndex = caret + capturedToken.Length;
                activeTargetBox.Focus();
            };
            chipWrap.Children.Add(chip);
        }

        var seqCheck = new CheckBox
        {
            Content = "按顺序轮播文案（取消勾选则随机选取）",
            IsChecked = Store.TextLibrary.UseSequentialOrder
        };
        var libStatus = new TextBlock
        {
            FontSize = 12,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var saveLibBtn = new Button
        {
            Content = "保存文案库",
            Classes = { "accent" },
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6)
        };
        saveLibBtn.Click += async (_, _) =>
        {
            Store.TextLibrary.UseSequentialOrder = seqCheck.IsChecked == true;
            Store.TextLibrary.RollCallTemplates = (rollCallBox.Text ?? string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            Store.TextLibrary.LotteryTemplates = (lotteryBox.Text ?? string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            await Store.SaveTextLibraryAsync();
            previewText.Text = RenderSampleAnnouncement(_previewTemplateIndex);
            libStatus.Text = $"已保存 {Store.TextLibrary.RollCallTemplates.Count} 条点名模板与 {Store.TextLibrary.LotteryTemplates.Count} 条抽奖模板。";
        };

        var importLibBtn = new Button
        {
            Content = "导入文案...",
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6)
        };
        importLibBtn.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "导入播报文案库（JSON / TXT）",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new("文案库文件 (.json / .txt)") { Patterns = ["*.json", "*.txt"] }
                ]
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            var (rc, lt) = await Store.ImportTextLibraryAsync(path, replaceExisting: false);
            rollCallBox.Text = string.Join(Environment.NewLine, Store.TextLibrary.RollCallTemplates);
            lotteryBox.Text = string.Join(Environment.NewLine, Store.TextLibrary.LotteryTemplates);
            previewText.Text = RenderSampleAnnouncement(_previewTemplateIndex);
            libStatus.Text = $"已合并导入 {rc} 条点名文案与 {lt} 条抽奖文案。";
        };

        var exportLibBtn = new Button
        {
            Content = "导出文案...",
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6)
        };
        exportLibBtn.Click += async (_, _) =>
        {
            var save = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出播报文案库",
                SuggestedFileName = $"FRandom-TextLibrary-{DateTime.Now:yyyyMMdd}.json",
                DefaultExtension = "json",
                FileTypeChoices =
                [
                    new("JSON 文案包 (.json)") { Patterns = ["*.json"] },
                    new("纯文本模板 (.txt)") { Patterns = ["*.txt"] }
                ]
            });
            var dest = save?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(dest)) return;
            await Store.ExportTextLibraryAsync(dest);
            libStatus.Text = $"已导出文案库至 {Path.GetFileName(dest)}。";
        };

        var resetLibBtn = new Button
        {
            Content = "恢复默认",
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6)
        };
        resetLibBtn.Click += async (_, _) =>
        {
            await Store.ResetTextLibraryToDefaultAsync();
            rollCallBox.Text = string.Join(Environment.NewLine, Store.TextLibrary.RollCallTemplates);
            lotteryBox.Text = string.Join(Environment.NewLine, Store.TextLibrary.LotteryTemplates);
            seqCheck.IsChecked = Store.TextLibrary.UseSequentialOrder;
            previewText.Text = RenderSampleAnnouncement(_previewTemplateIndex);
            libStatus.Text = "已恢复内置默认播报文案。";
        };

        host.Children.Add(CreateSurfaceCard(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = "点击快捷插入占位符",
                    FontSize = 12,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA")
                },
                chipWrap,
                new TextBlock { Text = "点名文案模板（每行一条）", FontSize = 12.5, FontWeight = FontWeight.SemiBold },
                rollCallBox,
                new TextBlock { Text = "抽奖文案模板（每行一条）", FontSize = 12.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 4, 0, 0) },
                lotteryBox,
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    Children =
                    {
                        seqCheck,
                        SetCol(new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 8,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children = { importLibBtn, exportLibBtn, resetLibBtn, saveLibBtn }
                        }, 1)
                    }
                },
                libStatus
            }
        }));
    }

    // 4. 公平验证与历史（分段 Tab：可验证证明 / 历史与报表）

    private void BuildVerificationHistoryPage(StackPanel host)
    {
        if (CurrentSettings.FRandomOrchestrationEnabled)
        {
            BuildHistoryTab(host);
            return;
        }

        host.Children.Add(CreateSegmentedTabBar(
            [
                (FluentIcons.ShieldCheckmarkRegular, "可验证证明"),
                (FluentIcons.HistoryRegular, "历史与报表")
            ],
            _verificationHistoryTab,
            idx =>
            {
                _verificationHistoryTab = idx;
                RenderCurrentPage();
            }));

        if (_verificationHistoryTab == 1)
        {
            BuildHistoryTab(host);
        }
        else
        {
            BuildVerificationTab(host);
        }
    }

    private void BuildVerificationTab(StackPanel host)
    {
        var s = CurrentSettings;
        var isVerifiableAlgo = s.FRandomAlgorithm == FRandomAlgorithm.VerifiableChaCha20;

        var switchAlgoBtn = new Button
        {
            Content = isVerifiableAlgo ? "已开启透明抽选" : "立即开启透明抽选",
            IsEnabled = !isVerifiableAlgo,
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6)
        };
        if (!isVerifiableAlgo)
        {
            switchAlgoBtn.Classes.Add("accent");
            switchAlgoBtn.Click += (_, _) => SaveSetting(
                "frandom.randomAlgorithm",
                m =>
                {
                    m.FRandomAlgorithm = FRandomAlgorithm.VerifiableChaCha20;
                    m.FRandomProofPlaybackEnabled = true;
                },
                rebuildPage: true);
        }

        var witnessModeSummary = s.FRandomVerificationWitnessMode switch
        {
            1 => "抽选前会先向全球公开随机网络获取不可预测的随机码，学生可在浏览器对照公开轮次，并可用独立 Python 代码复算。",
            2 => "抽选前将向校内或自建公证服务请求随机见证，抽选后支持导出凭证并独立复算核对。",
            _ => "每次抽选都会封存当时的候选名单与随机种子，支持导出凭证、模拟篡改测试，或复制 35 行独立 Python 脚本在任意电脑复算。"
        };

        host.Children.Add(CreateStatusBannerCard(
            FluentIcons.ShieldCheckmarkRegular,
            isVerifiableAlgo ? "公开透明抽选校验已开启" : "尚未开启公开透明抽选校验",
            isVerifiableAlgo
                ? witnessModeSummary
                : "开启后，每次课堂点名都会生成一份可公开复核、可脱离本软件独立重算的公平凭证。",
            isVerifiableAlgo ? "#FF10B981" : null,
            trailingAction: switchAlgoBtn));

        host.Children.Add(CreateSectionHeader(FluentIcons.PlugConnectedRegular, "随机源与防篡改模式"));

        var witnessExp = CreateSelectExpander(
            FluentIcons.ShieldCheckmarkRegular,
            "随机码来源与公开程度",
            "普通课堂用「本地离线」即可随时复算；公开课或大型抽奖可开启「全球公开随机源」，从根源杜绝反复重抽挑结果。",
            [
                ("0", "本地离线透明校验（无需联网，推荐）"),
                ("1", "全球公开随机源见证（防重抽挑结果）"),
                ("2", "自定义校内 / 自建公证服务")
            ],
            s.FRandomVerificationWitnessMode.ToString(),
            val => SaveSetting(
                "frandom.verification.witnessMode",
                m => m.FRandomVerificationWitnessMode = int.TryParse(val, out var mode) ? mode : 0,
                rebuildPage: true));
        witnessExp.IsExpanded = s.FRandomVerificationWitnessMode != 0;

        witnessExp.Items.Add(CreateToggleSubItem(
            FluentIcons.DocumentRegular,
            "自动保存每次抽选的校验凭证",
            "开启后会在下方保留近期抽选记录的完整凭证，方便随时核验或导出。",
            s.FRandomProofPlaybackEnabled,
            v => SaveSetting("frandom.verification.proofPlayback", m => m.FRandomProofPlaybackEnabled = v)));

        witnessExp.Items.Add(CreateToggleSubItem(
            FluentIcons.ArrowSyncRegular,
            "教室断网时自动切回本地透明校验",
            "网络异常时不耽误上课点名，并会在历史记录中如实标注为本地模式。",
            s.FRandomVerificationFallbackToLocal,
            v => SaveSetting("frandom.verification.fallbackToLocal", m => m.FRandomVerificationFallbackToLocal = v)));

        if (s.FRandomVerificationWitnessMode == 1)
        {
            var probeStatus = new TextBlock
            {
                Text = "由全球公开随机联盟（drand）每 3 秒广播一次，全网公开可查",
                FontSize = 12,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                VerticalAlignment = VerticalAlignment.Center
            };
            var testDrandBtn = new Button
            {
                Content = "检测网络连通",
                Padding = new Thickness(12, 5),
                CornerRadius = new CornerRadius(6)
            };
            testDrandBtn.Click += async (_, _) =>
            {
                testDrandBtn.IsEnabled = false;
                probeStatus.Text = "正在获取最新公开轮次…";
                var sw = Stopwatch.StartNew();
                var res = await VerifiableWitnessService.FetchDrandWitnessAsync();
                sw.Stop();
                probeStatus.Text = res.Succeeded
                    ? $"连接正常 · 当前公开轮次 #{res.Witness!.BeaconRound}（耗时 {sw.ElapsedMilliseconds} ms）"
                    : "当前无法访问公开随机源，建议保持开启「断网自动回退」。";
                probeStatus.Foreground = new SolidColorBrush(Color.Parse(res.Succeeded ? "#FF10B981" : "#FFD97706"));
                testDrandBtn.IsEnabled = true;
            };

            witnessExp.Items.Add(CreateCustomFooterSubItem(
                FluentIcons.SparkleRegular,
                "公开随机源连通检测",
                "测试当前教室网络能否及时拉取公开随机码。",
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { probeStatus, testDrandBtn }
                }));
        }
        else if (s.FRandomVerificationWitnessMode == 2)
        {
            var urlBox = new TextBox
            {
                Width = 250,
                Text = s.FRandomVerificationCustomNotaryUrl ?? string.Empty,
                PlaceholderText = "https://notary.school.edu/v1/notarize"
            };
            var saveUrlBtn = new Button
            {
                Content = "保存地址",
                Classes = { "accent" },
                Padding = new Thickness(12, 5),
                CornerRadius = new CornerRadius(6)
            };
            saveUrlBtn.Click += (_, _) => SaveSetting(
                "frandom.verification.customNotaryUrl",
                m => m.FRandomVerificationCustomNotaryUrl = string.IsNullOrWhiteSpace(urlBox.Text) ? null : urlBox.Text.Trim());

            witnessExp.Items.Add(CreateCustomFooterSubItem(
                FluentIcons.PlugConnectedRegular,
                "公证服务接口地址",
                "供学校信息中心或自建见证服务接入。",
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { urlBox, saveUrlBtn }
                }));
        }

        host.Children.Add(witnessExp);

        // 第三方文件导入核验
        host.Children.Add(CreateSectionHeader(FluentIcons.EyeRegular, "第三方独立核验"));

        var importReportHost = new StackPanel { Spacing = 8, IsVisible = false };
        var importProofBtn = new Button
        {
            Content = "导入凭证文件核验...",
            Classes = { "accent" },
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6)
        };
        importProofBtn.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择公平校验凭证文件",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new("InkGlide 公平校验凭证 (.igproof.json / .json)") { Patterns = ["*.igproof.json", "*.json"] }
                ]
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

            var raw = await File.ReadAllTextAsync(path);
            importReportHost.Children.Clear();
            importReportHost.IsVisible = true;

            if (!ChaCha20VerifiableEngine.TryParseProofPackage(raw, out var pkg, out var parseErr) || pkg is null)
            {
                importReportHost.Children.Add(CreateStatusBannerCard(
                    FluentIcons.WarningFilled,
                    "无法识别该凭证文件",
                    parseErr,
                    "#FFE53935"));
                return;
            }

            importReportHost.Children.Add(BuildAnimatedVerificationReportCard(
                $"文件核验 · {Path.GetFileName(path)}（{pkg.SourceName}）",
                pkg.Proof,
                onReplayAgain: null));
        };

        host.Children.Add(CreateStatusBannerCard(
            FluentIcons.DocumentRegular,
            "把凭证交给其他人，在任意电脑独立复算",
            "导入导出的凭证文件可逐项核对名单、随机轨迹与防伪指纹；也可直接复制独立 Python 脚本脱离本软件自证。",
            trailingAction: importProofBtn));
        host.Children.Add(importReportHost);

        host.Children.Add(CreateSectionHeader(FluentIcons.HistoryRegular, "近期抽选凭证"));

        var proofEntries = Store.History.Where(h => h.VerifiableProof is not null || h.IsOrchestrated).Take(20).ToList();
        if (proofEntries.Count == 0)
        {
            host.Children.Add(CreateInfoCard(
                "还没有透明校验记录。开启上方「公开透明抽选校验」并完成一次点名后，这里就会列出对应的可核验凭证。"));
            return;
        }

        foreach (var entry in proofEntries)
        {
            var capturedEntry = entry;
            var names = string.Join("、", capturedEntry.Items.Select(i => i.DisplayName));
            var timeStr = capturedEntry.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

            if (capturedEntry.IsOrchestrated || capturedEntry.VerifiableProof is null)
            {
                host.Children.Add(CreateActionExpander(
                    FluentIcons.WarningFilled,
                    $"{timeStr} · {names}",
                    "本次为公开课演示编排批次，按透明原则未生成公平校验凭证。",
                    CreateMiniPill("演示批次", "#FFD97706")));
                continue;
            }

            var proof = capturedEntry.VerifiableProof;
            var witnessBadgeText = proof.Witness switch
            {
                { WitnessKind: "drand", BeaconRound: { } r } => $"公开随机 #{r}",
                { WitnessKind: "custom-notary" } => "公证服务",
                _ => "本地离线"
            };
            var witnessBadgeColor = proof.Witness is not null ? "#FF10B981" : null;

            var reportSlot = new StackPanel { Spacing = 6 };
            var techDetailLines = new List<string>
            {
                $"算法协议：{proof.Protocol}",
                $"名单指纹：{proof.CandidateFingerprintSha256}",
                $"随机种子：{proof.SeedHex}",
                $"Nonce：{proof.NonceHex}",
                $"防伪摘要：{proof.ResultDigestSha256}"
            };
            if (proof.Witness is not null)
            {
                techDetailLines.Add($"随机源：{proof.Witness.ProviderLabel}（轮次 #{proof.Witness.BeaconRound?.ToString() ?? "-"}）");
                techDetailLines.Add($"公开随机码：{proof.Witness.BeaconRandomnessHex}");
            }

            var techBox = new Border
            {
                IsVisible = false,
                Padding = new Thickness(10, 8),
                CornerRadius = new CornerRadius(6),
                Background = ResolveBrush("LayerFillColorAltBrush", "#FFF4F5F7", "#FF1E1E22"),
                Child = new TextBlock
                {
                    Text = string.Join(Environment.NewLine, techDetailLines),
                    FontSize = 11.5,
                    FontFamily = new FontFamily("Consolas"),
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA")
                }
            };
            var toggleTechBtn = new Button
            {
                Content = "查看原始密码学参数",
                FontSize = 12,
                Padding = new Thickness(10, 4),
                CornerRadius = new CornerRadius(5),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            toggleTechBtn.Click += (_, _) =>
            {
                techBox.IsVisible = !techBox.IsVisible;
                toggleTechBtn.Content = techBox.IsVisible ? "收起原始密码学参数" : "查看原始密码学参数";
            };

            var exportProofBtn = new Button
            {
                Content = "导出凭证",
                Padding = new Thickness(10, 5),
                CornerRadius = new CornerRadius(6)
            };
            exportProofBtn.Click += async (_, _) =>
            {
                var save = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "导出公平校验凭证",
                    SuggestedFileName = $"InkGlide-Proof-{capturedEntry.TimestampUtc.ToLocalTime():yyyyMMdd-HHmmss}.igproof.json",
                    DefaultExtension = "json",
                    FileTypeChoices = [new("InkGlide 公平校验凭证 (.igproof.json)") { Patterns = ["*.igproof.json", "*.json"] }]
                });
                var dest = save?.TryGetLocalPath();
                if (string.IsNullOrWhiteSpace(dest)) return;
                var json = ChaCha20VerifiableEngine.SerializeProofPackage(capturedEntry);
                await File.WriteAllTextAsync(dest, json, new System.Text.UTF8Encoding(false));
                reportSlot.Children.Clear();
                reportSlot.Children.Add(new TextBlock
                {
                    Text = $"已导出凭证至 {Path.GetFileName(dest)}，可发送给他人导入复算。",
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.Parse("#FF10B981")),
                    TextWrapping = TextWrapping.Wrap
                });
            };

            var replayBtn = new Button
            {
                Content = "核验与独立复算",
                Classes = { "accent" },
                Padding = new Thickness(12, 5),
                CornerRadius = new CornerRadius(6)
            };
            void RunInlineVerification()
            {
                reportSlot.Children.Clear();
                reportSlot.Children.Add(BuildAnimatedVerificationReportCard(
                    "抽选过程复核报告",
                    proof,
                    onReplayAgain: RunInlineVerification));
            }

            replayBtn.Click += (_, _) => RunInlineVerification();

            var footerPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { CreateMiniPill(witnessBadgeText, witnessBadgeColor), exportProofBtn, replayBtn }
            };

            var proofExpander = CreateExpanderWithBody(
                FluentIcons.ShieldCheckmarkRegular,
                $"{timeStr} · 抽中：{names}",
                $"当次候选 {proof.OrderedCandidateLabels.Count} 人 · 防伪尾码 {proof.ResultDigestSha256[^8..]}",
                new StackPanel { Spacing = 8, Children = { reportSlot, toggleTechBtn, techBox } },
                isExpanded: false,
                footer: footerPanel);

            exportProofBtn.Click += (_, _) => proofExpander.IsExpanded = true;
            replayBtn.Click += (_, _) => proofExpander.IsExpanded = true;

            host.Children.Add(proofExpander);
        }
    }

    private Border BuildAnimatedVerificationReportCard(
        string heading,
        VerifiableProofRecord proof,
        Action? onReplayAgain)
    {
        var ct = ResetVerificationAnimationToken();

        var statusDot = new Avalonia.Controls.Shapes.Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = new SolidColorBrush(Color.Parse("#FF3B82F6")),
            VerticalAlignment = VerticalAlignment.Center
        };
        var statusPillText = new TextBlock
        {
            Text = "正在复算",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#FF3B82F6"))
        };
        var statusPill = new Border
        {
            Padding = new Thickness(9, 3),
            CornerRadius = new CornerRadius(999),
            Background = new SolidColorBrush(Color.Parse("#1F3B82F6")),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { statusDot, statusPillText }
            }
        };

        var progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 6,
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Margin = new Thickness(0, 2, 0, 2)
        };

        var summaryText = new TextBlock
        {
            Text = "正在读取抽选快照与密码学参数，即将逐步独立重算…",
            FontSize = 12.5,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
            TextWrapping = TextWrapping.Wrap
        };

        var stepsPanel = new StackPanel { Spacing = 6 };
        var traceRowsPanel = new StackPanel { Spacing = 4 };
        var traceContainer = new Border
        {
            IsVisible = false,
            Opacity = 0,
            Padding = new Thickness(10, 8),
            CornerRadius = new CornerRadius(6),
            Background = ResolveBrush("LayerFillColorAltBrush", "#FFF4F5F7", "#FF1E1E22"),
            Transitions =
            [
                new Avalonia.Animation.DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(220)
                }
            ],
            Child = new StackPanel
            {
                Spacing = 5,
                Children =
                {
                    new TextBlock
                    {
                        Text = "逐轮算子推演轨迹（实时重演）",
                        FontSize = 11.5,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA")
                    },
                    traceRowsPanel
                }
            }
        };

        // 独立可信工具栏（复算完成后淡入，避免提前暴露结论）
        var actionFeedback = new Border
        {
            IsVisible = false,
            Padding = new Thickness(10, 8),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Background = ResolveBrush("LayerFillColorAltBrush", "#FFF4F5F7", "#FF1E1E22"),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#18000000", "#1FFFFFFF")
        };
        var actionFeedbackText = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas, Microsoft YaHei UI")
        };
        actionFeedback.Child = actionFeedbackText;

        var actionRow = new WrapPanel { Orientation = Orientation.Horizontal };

        var copyPythonBtn = new Button
        {
            Content = "复制独立 Python 验算代码",
            FontSize = 12,
            Padding = new Thickness(10, 5),
            Margin = new Thickness(0, 0, 8, 4),
            CornerRadius = new CornerRadius(6)
        };
        copyPythonBtn.Click += async (_, _) =>
        {
            try
            {
                var script = ChaCha20VerifiableEngine.GenerateStandalonePythonVerifier(proof);
                if (Clipboard is { } cb)
                {
                    await cb.SetTextAsync(script);
                    actionFeedbackText.Text = "已复制 35 行零依赖 Python 验算代码！粘贴进任意 Python 环境即可脱离本软件独立算出同一结果。";
                    actionFeedbackText.Foreground = new SolidColorBrush(Color.Parse("#FF10B981"));
                    actionFeedback.BorderBrush = new SolidColorBrush(Color.Parse("#4510B981"));
                    actionFeedback.IsVisible = true;
                }
            }
            catch (Exception ex)
            {
                actionFeedbackText.Text = $"无法生成验算代码：{ex.Message}";
                actionFeedbackText.Foreground = new SolidColorBrush(Color.Parse("#FFE53935"));
                actionFeedback.BorderBrush = new SolidColorBrush(Color.Parse("#55E53935"));
                actionFeedback.IsVisible = true;
            }
        };
        actionRow.Children.Add(copyPythonBtn);

        if (proof.OrderedCandidateLabels.Count > 0)
        {
            var tamperTestBtn = new Button
            {
                Content = "防伪实测：试改一位候选人",
                FontSize = 12,
                Padding = new Thickness(10, 5),
                Margin = new Thickness(0, 0, 8, 4),
                CornerRadius = new CornerRadius(6)
            };
            tamperTestBtn.Click += async (_, _) =>
            {
                tamperTestBtn.IsEnabled = false;
                var origLabel = proof.OrderedCandidateLabels[0];
                var modifiedLabel = origLabel + "（已改动）";
                actionFeedbackText.Text = $"正在模拟篡改第 1 位候选人：「{origLabel}」→「{modifiedLabel}」，重新计算 SHA-256 指纹…";
                actionFeedbackText.Foreground = new SolidColorBrush(Color.Parse("#FFD97706"));
                actionFeedback.BorderBrush = new SolidColorBrush(Color.Parse("#55D97706"));
                actionFeedback.IsVisible = true;

                try
                {
                    await Task.Delay(260, ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                var tamperedLabels = proof.OrderedCandidateLabels.ToArray();
                tamperedLabels[0] = modifiedLabel;
                var tamperedFp = ChaCha20VerifiableEngine.ComputeCandidateFingerprint(tamperedLabels);
                var fakeProof = proof with { OrderedCandidateLabels = tamperedLabels };
                var fakeReport = ChaCha20VerifiableEngine.VerifyAndReplayDetailed(fakeProof);
                var origPrefix = proof.CandidateFingerprintSha256[..Math.Min(16, proof.CandidateFingerprintSha256.Length)];
                var fakePrefix = tamperedFp[..Math.Min(16, tamperedFp.Length)];

                actionFeedbackText.Text = fakeReport.IsValid
                    ? "异常：篡改未被拦截。"
                    : $"篡改演练已当场拦截（仅改动 1 个字符，指纹即彻底变化）：\n" +
                      $"· 原始封存指纹：{origPrefix}…\n" +
                      $"· 改动后新指纹：{fakePrefix}…（不匹配）";
                actionFeedbackText.Foreground = new SolidColorBrush(Color.Parse("#FFE53935"));
                actionFeedback.BorderBrush = new SolidColorBrush(Color.Parse("#55E53935"));
                tamperTestBtn.IsEnabled = true;
            };
            actionRow.Children.Add(tamperTestBtn);
        }

        if (proof.Witness is { WitnessKind: "drand", BeaconRound: not null } witness)
        {
            var verifyOnlineBtn = new Button
            {
                Content = $"联网核对公开轮次 #{witness.BeaconRound.Value}",
                FontSize = 12,
                Padding = new Thickness(10, 5),
                Margin = new Thickness(0, 0, 8, 4),
                CornerRadius = new CornerRadius(6)
            };
            verifyOnlineBtn.Click += async (_, _) =>
            {
                verifyOnlineBtn.IsEnabled = false;
                actionFeedbackText.Text = "正在向全球公开随机网络查询该历史轮次…";
                actionFeedbackText.Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA");
                actionFeedback.BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#18000000", "#1FFFFFFF");
                actionFeedback.IsVisible = true;
                var (ok, detail) = await VerifiableWitnessService.VerifyDrandRoundOnlineAsync(witness);
                actionFeedbackText.Text = detail;
                actionFeedbackText.Foreground = new SolidColorBrush(Color.Parse(ok ? "#FF10B981" : "#FFE53935"));
                actionFeedback.BorderBrush = new SolidColorBrush(Color.Parse(ok ? "#4510B981" : "#55E53935"));
                verifyOnlineBtn.IsEnabled = true;
            };
            actionRow.Children.Add(verifyOnlineBtn);

            if (VerifiableWitnessService.IsSafeHttpsViewerUrl(witness.EndpointUrl))
            {
                var openWebBtn = new Button
                {
                    Content = "在浏览器查看公开原件",
                    FontSize = 12,
                    Padding = new Thickness(10, 5),
                    Margin = new Thickness(0, 0, 8, 4),
                    CornerRadius = new CornerRadius(6)
                };
                openWebBtn.Click += (_, _) =>
                {
                    try
                    {
                        var url = $"{witness.EndpointUrl!.TrimEnd('/')}/public/{witness.BeaconRound.Value}";
                        if (!VerifiableWitnessService.IsSafeHttpsViewerUrl(url))
                        {
                            return;
                        }
                        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
                    }
                    catch
                    {
                        // 忽略打开浏览器失败。
                    }
                };
                actionRow.Children.Add(openWebBtn);
            }
        }

        if (onReplayAgain is not null)
        {
            var againBtn = new Button
            {
                Content = "重新动画复算",
                FontSize = 12,
                Padding = new Thickness(10, 5),
                Margin = new Thickness(0, 0, 8, 4),
                CornerRadius = new CornerRadius(6)
            };
            againBtn.Click += (_, _) => onReplayAgain();
            actionRow.Children.Add(againBtn);
        }

        var footerToolbar = new StackPanel
        {
            Spacing = 8,
            IsVisible = false,
            Opacity = 0,
            Transitions =
            [
                new Avalonia.Animation.DoubleTransition
                {
                    Property = OpacityProperty,
                    Duration = TimeSpan.FromMilliseconds(240)
                }
            ],
            Children = { actionRow, actionFeedback }
        };

        var cardBorder = new Border
        {
            Padding = new Thickness(14, 12),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = ResolveBrush("ControlFillColorDefaultBrush", "#FFF9FAFB", "#FF2C2C32"),
            BorderBrush = new SolidColorBrush(Color.Parse("#453B82F6")),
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
                            new TextBlock
                            {
                                Text = heading,
                                FontSize = 13,
                                FontWeight = FontWeight.SemiBold,
                                VerticalAlignment = VerticalAlignment.Center
                            },
                            SetCol(statusPill, 1)
                        }
                    },
                    progressBar,
                    summaryText,
                    stepsPanel,
                    traceContainer,
                    footerToolbar
                }
            }
        };

        _ = RunAnimatedVerificationSequenceAsync(
            proof,
            cardBorder,
            statusPill,
            statusDot,
            statusPillText,
            progressBar,
            summaryText,
            stepsPanel,
            traceContainer,
            traceRowsPanel,
            footerToolbar,
            ct);

        return cardBorder;
    }

    private async Task RunAnimatedVerificationSequenceAsync(
        VerifiableProofRecord proof,
        Border cardBorder,
        Border statusPill,
        Avalonia.Controls.Shapes.Ellipse statusDot,
        TextBlock statusPillText,
        ProgressBar progressBar,
        TextBlock summaryText,
        StackPanel stepsPanel,
        Border traceContainer,
        StackPanel traceRowsPanel,
        StackPanel footerToolbar,
        CancellationToken ct)
    {
        try
        {
            // 在后台线程执行真实独立重算并记录真实密码学耗时
            var computeSw = Stopwatch.StartNew();
            var report = await Task.Run(() => ChaCha20VerifiableEngine.VerifyAndReplayDetailed(proof), ct);
            computeSw.Stop();

            // 预渲染全部步骤行（初始为待执行静音态，逐步点亮推进）
            var stepRows = new List<(Grid Row, TextBlock Icon, TextBlock Detail)>(report.Steps.Count);
            foreach (var step in report.Steps)
            {
                var icon = CreateIconText(FluentIcons.CircleRegular, 14);
                icon.Foreground = ResolveBrush("TextFillColorTertiaryBrush", "#FF9CA3AF", "#FF71717A");

                var detailTb = new TextBlock
                {
                    Text = "等待执行…",
                    FontSize = 12,
                    Foreground = ResolveBrush("TextFillColorTertiaryBrush", "#FF9CA3AF", "#FF71717A"),
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var row = new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,Auto,*"),
                    ColumnSpacing = 8,
                    Opacity = 0.45,
                    Transitions =
                    [
                        new Avalonia.Animation.DoubleTransition
                        {
                            Property = OpacityProperty,
                            Duration = TimeSpan.FromMilliseconds(180)
                        }
                    ],
                    Children =
                    {
                        SetCol(icon, 0),
                        SetCol(new TextBlock
                        {
                            Text = step.Title,
                            FontSize = 12,
                            FontWeight = FontWeight.SemiBold,
                            VerticalAlignment = VerticalAlignment.Center
                        }, 1),
                        SetCol(detailTb, 2)
                    }
                };
                stepsPanel.Children.Add(row);
                stepRows.Add((row, icon, detailTb));
            }

            var totalSteps = Math.Max(1, report.Steps.Count);
            var secondaryBrush = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA");
            var accentBrush = new SolidColorBrush(Color.Parse("#FF3B82F6"));
            var passBrush = new SolidColorBrush(Color.Parse("#FF10B981"));
            var failBrush = new SolidColorBrush(Color.Parse("#FFE53935"));

            for (var i = 0; i < report.Steps.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var step = report.Steps[i];
                var (row, icon, detailTb) = stepRows[i];

                row.Opacity = 1.0;
                icon.Text = FluentIcons.ArrowSyncRegular;
                icon.Foreground = accentBrush;
                detailTb.Foreground = accentBrush;
                summaryText.Text = $"正在执行第 {i + 1}/{totalSteps} 步：{step.Title}…";
                progressBar.Value = Math.Min(92, (i * 100.0 / totalSteps) + 8);

                if (step.Title.Contains("指纹", StringComparison.Ordinal))
                {
                    // 短促滚动 SHA-256 十六进制切片后定格为真实指纹
                    for (var tick = 0; tick < 6; tick++)
                    {
                        detailTb.Text = $"正在计算 {proof.OrderedCandidateLabels.Count} 位候选人 SHA-256：0x{GenerateScrambleHex(12)}…";
                        await Task.Delay(38, ct);
                    }
                }
                else if (step.Title.Contains("重演", StringComparison.Ordinal))
                {
                    detailTb.Text = "正在初始化 ChaCha20 流密码状态矩阵并逐轮推演…";
                    await Task.Delay(150, ct);

                    if (report.DrawTrace is { Count: > 0 })
                    {
                        traceContainer.IsVisible = true;
                        traceContainer.Opacity = 1.0;
                        var perRoundFrames = report.DrawTrace.Count <= 4 ? 5 : 2;
                        var frameDelayMs = report.DrawTrace.Count <= 4 ? 36 : Math.Clamp(160 / report.DrawTrace.Count, 18, 34);

                        foreach (var t in report.DrawTrace)
                        {
                            ct.ThrowIfCancellationRequested();
                            var roundText = new TextBlock
                            {
                                FontSize = 11.5,
                                FontFamily = new FontFamily("Consolas"),
                                Foreground = accentBrush,
                                TextWrapping = TextWrapping.Wrap,
                                VerticalAlignment = VerticalAlignment.Center
                            };
                            var winnerChip = new Border
                            {
                                IsVisible = false,
                                Padding = new Thickness(7, 1),
                                CornerRadius = new CornerRadius(4),
                                Background = new SolidColorBrush(Color.Parse("#2210B981")),
                                Child = new TextBlock
                                {
                                    Text = t.CandidateLabel,
                                    FontSize = 11.5,
                                    FontWeight = FontWeight.SemiBold,
                                    Foreground = passBrush
                                }
                            };
                            var traceLineRow = new StackPanel
                            {
                                Orientation = Orientation.Horizontal,
                                Spacing = 6,
                                Children = { roundText, winnerChip }
                            };
                            traceRowsPanel.Children.Add(traceLineRow);

                            for (var f = 0; f < perRoundFrames; f++)
                            {
                                roundText.Text = $"第 {t.RoundIndex} 轮：剩余 {t.RemainingPoolSize} 人 → 密钥流 0x{GenerateScrambleHex(8)} → 映射落点…";
                                await Task.Delay(frameDelayMs, ct);
                            }

                            roundText.Foreground = ResolveBrush("TextFillColorPrimaryBrush", "#FF111827", "#FFF4F4F5");
                            roundText.Text = $"第 {t.RoundIndex} 轮：剩余 {t.RemainingPoolSize} 人 → 随机数 0x{t.RawRandomUInt32:X8} → 落点 #{t.SelectedCandidateIndex + 1} →";
                            winnerChip.IsVisible = true;
                            await Task.Delay(report.DrawTrace.Count <= 4 ? 90 : 30, ct);
                        }
                    }
                }
                else if (step.Title.Contains("摘要", StringComparison.Ordinal))
                {
                    for (var tick = 0; tick < 5; tick++)
                    {
                        detailTb.Text = $"正在比对全量防伪摘要尾码：…{GenerateScrambleHex(8)}";
                        await Task.Delay(36, ct);
                    }
                }
                else
                {
                    detailTb.Text = "正在校验协议结构与字节长度…";
                    await Task.Delay(170, ct);
                }

                icon.Text = step.Passed ? FluentIcons.CheckmarkCircleFilled : FluentIcons.DismissCircleFilled;
                icon.Foreground = step.Passed ? passBrush : failBrush;
                detailTb.Text = step.Detail;
                detailTb.Foreground = step.Passed ? secondaryBrush : failBrush;
                progressBar.Value = Math.Min(98, (i + 1) * 100.0 / totalSteps);

                if (!step.Passed)
                {
                    break;
                }

                await Task.Delay(75, ct);
            }

            // 最终盖章定格
            progressBar.Value = 100;
            await Task.Delay(90, ct);
            progressBar.IsVisible = false;

            var finalBrush = report.IsValid ? passBrush : failBrush;
            statusDot.Fill = finalBrush;
            statusPillText.Text = report.IsValid ? "核验一致" : "发现异常";
            statusPillText.Foreground = finalBrush;
            statusPill.Background = new SolidColorBrush(Color.Parse(report.IsValid ? "#2210B981" : "#24E53935"));
            cardBorder.BorderBrush = new SolidColorBrush(Color.Parse(report.IsValid ? "#5510B981" : "#65E53935"));

            var ms = Math.Max(0.01, computeSw.Elapsed.TotalMilliseconds);
            summaryText.Text = $"{report.Summary}（核心重算耗时 {ms:0.##} ms）";
            summaryText.Foreground = finalBrush;

            footerToolbar.IsVisible = true;
            footerToolbar.Opacity = 1.0;
        }
        catch (OperationCanceledException)
        {
            // 页面切换或重新触发核验时静默中止旧动画。
        }
    }

    private static string GenerateScrambleHex(int length)
    {
        Span<byte> bytes = stackalloc byte[(length + 1) / 2];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant()[..length];
    }

    private void BuildHistoryTab(StackPanel host)
    {
        var s = CurrentSettings;
        var exportStatus = new TextBlock
        {
            FontSize = 12,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
            IsVisible = false
        };

        var exportBtn = new Button
        {
            Content = "导出 CSV 报表",
            Classes = { "accent" },
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6)
        };
        exportBtn.Click += async (_, _) =>
        {
            var save = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出 FRandom 抽选历史",
                SuggestedFileName = $"FRandom-History-{DateTime.Now:yyyyMMdd}.csv",
                DefaultExtension = "csv"
            });
            var dest = save?.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(dest))
            {
                await Store.ExportHistoryCsvAsync(dest);
                exportStatus.Text = $"已导出至 {dest}";
                exportStatus.IsVisible = true;
            }
        };

        host.Children.Add(CreateStatusBannerCard(
            FluentIcons.HistoryRegular,
            $"累计留存 {Store.History.Count} 条抽选记录",
            "包含点名、闪抽、抽奖与数字抽取的完整时间线，支持一键导出标准表格。",
            trailingAction: exportBtn));

        host.Children.Add(CreateSectionHeader(FluentIcons.ClockRegular, "留存与清理"));

        host.Children.Add(CreateSliderExpander(
            FluentIcons.ClockRegular,
            "历史记录保留天数",
            "超过设定天数的抽选记录将自动滚动清理。",
            30, 3650, 30, s.FRandomHistoryRetentionDays, "0 天",
            v => SaveSetting("frandom.history.retentionDays", m => m.FRandomHistoryRetentionDays = (int)Math.Round(v))));

        var clearBtn = new Button
        {
            Content = "清空全部历史",
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6)
        };
        clearBtn.Click += async (_, _) =>
        {
            var (authorized, message) = await AuthorizeProtectedActionAsync(
                SecurityProtectScope.ClearHistory,
                "清空全部抽选历史记录");
            if (!authorized)
            {
                if (!string.IsNullOrWhiteSpace(message))
                {
                    exportStatus.Text = message;
                    exportStatus.IsVisible = true;
                }
                return;
            }
            await Store.ClearHistoryAsync();
            exportStatus.Text = "已清空全部抽选历史记录。";
            exportStatus.IsVisible = true;
            RenderCurrentPage();
        };

        host.Children.Add(CreateActionExpander(
            FluentIcons.DeleteRegular,
            "清空历史记录",
            "清空后无法恢复；若已配置安全保护，将先要求教师授权。",
            clearBtn));

        host.Children.Add(exportStatus);
    }

    // 5. 安全与演示编排

    private void BuildSecurityOrchestrationPage(StackPanel host)
    {
        var s = CurrentSettings;
        var hasPwd = Security.HasLocalPasswordConfigured();
        var isConnected = App.CurrentApp.FabricBus.IsConnected;
        var isProtected = s.SecurityAuthProvider != SecurityAuthProvider.Disabled && (hasPwd || isConnected);

        // 顶部安全态势 Hero 卡片
        var shieldCircle = new Border
        {
            Width = 48,
            Height = 48,
            CornerRadius = new CornerRadius(24),
            Background = new SolidColorBrush(Color.Parse(isProtected ? "#2010B981" : "#18888888")),
            VerticalAlignment = VerticalAlignment.Center,
            Child = CreateIconText(
                isProtected ? FluentIcons.ShieldCheckmarkRegular : FluentIcons.ShieldLockRegular,
                22)
        };
        shieldCircle.PointerPressed += (_, _) => RegisterStealthEntryTap();
        if (shieldCircle.Child is TextBlock shieldIconTb)
        {
            shieldIconTb.Foreground = isProtected
                ? new SolidColorBrush(Color.Parse("#FF10B981"))
                : ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA");
        }

        var scopePills = new WrapPanel { Orientation = Orientation.Horizontal };
        if (s.SecurityProtectScope.HasFlag(SecurityProtectScope.ClearHistory))
            scopePills.Children.Add(new Border { Margin = new Thickness(0, 0, 6, 0), Child = CreateMiniPill("清空历史") });
        if (s.SecurityProtectScope.HasFlag(SecurityProtectScope.ModifyRoster))
            scopePills.Children.Add(new Border { Margin = new Thickness(0, 0, 6, 0), Child = CreateMiniPill("名单修改") });
        if (scopePills.Children.Count == 0)
            scopePills.Children.Add(CreateMiniPill("未勾选保护范围"));

        var primaryPwdBtn = new Button
        {
            Content = hasPwd ? "修改保护密码" : "设置保护密码",
            Classes = { "accent" },
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6)
        };
        primaryPwdBtn.Click += async (_, _) =>
        {
            if (await ShowManageLocalPasswordDialogAsync(hasPwd))
            {
                RenderCurrentPage();
            }
        };

        var removePwdBtn = new Button
        {
            Content = "移除密码",
            IsVisible = hasPwd,
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6)
        };
        removePwdBtn.Click += async (_, _) =>
        {
            if (await ShowRemoveLocalPasswordDialogAsync())
            {
                RenderCurrentPage();
            }
        };

        var heroStatusTitle = hasPwd
            ? "已启用本地教师保护密码"
            : (isConnected ? "已联机 ClassFabric · 将优先使用宿主教师认证" : "尚未设置教师保护密码");
        var heroStatusSub = hasPwd
            ? "执行清空历史等受保护的敏感操作时，将弹出教师身份验证框核对密码。"
            : "建议设置本地教师密码，避免学生随意清空抽选历史或误改班级名册。";

        var heroGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto"),
            ColumnSpacing = 14
        };
        heroGrid.Children.Add(SetCol(shieldCircle, 0));
        heroGrid.Children.Add(SetCol(new StackPanel
        {
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = heroStatusTitle, FontSize = 15, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = heroStatusSub,
                    FontSize = 12,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                    TextWrapping = TextWrapping.Wrap
                },
                scopePills
            }
        }, 1));
        heroGrid.Children.Add(SetCol(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { removePwdBtn, primaryPwdBtn }
        }, 2));
        host.Children.Add(CreateSurfaceCard(heroGrid));

        host.Children.Add(CreateSectionHeader(FluentIcons.ShieldLockRegular, "验证方式与保护范围"));

        var authExp = CreateSelectExpander(
            FluentIcons.LockClosedRegular,
            "教师身份验证策略",
            "决定触发敏感操作时如何核验教师身份。",
            [
                (nameof(SecurityAuthProvider.AutoHostOrLocal), "优先 ClassFabric 认证，离线用本地密码（推荐）"),
                (nameof(SecurityAuthProvider.LocalPassword), "始终使用本地教师密码"),
                (nameof(SecurityAuthProvider.HostAuthVerify), "仅使用 ClassFabric 统一认证"),
                (nameof(SecurityAuthProvider.Disabled), "关闭身份验证保护")
            ],
            s.SecurityAuthProvider.ToString(),
            val => SaveSetting(
                "security.authProvider",
                m => m.SecurityAuthProvider = Enum.Parse<SecurityAuthProvider>(val),
                rebuildPage: true));
        authExp.IsExpanded = false;
        authExp.Items.Add(CreateToggleSubItem(
            FluentIcons.DeleteRegular,
            "保护「清空历史记录」",
            "清空全部抽选历史前须通过教师验证。",
            s.SecurityProtectScope.HasFlag(SecurityProtectScope.ClearHistory),
            v => ToggleProtectScope(SecurityProtectScope.ClearHistory, v)));
        authExp.Items.Add(CreateToggleSubItem(
            FluentIcons.PeopleRegular,
            "保护「名册敏感修改」",
            "标记名册修改属于教师受控范围。",
            s.SecurityProtectScope.HasFlag(SecurityProtectScope.ModifyRoster),
            v => ToggleProtectScope(SecurityProtectScope.ModifyRoster, v)));
        host.Children.Add(authExp);

        // 未通过隐藏手势与教师验证解锁前，对外不显示任何编排入口或锁定提示。
        if (!_orchestrationSessionUnlocked)
        {
            return;
        }

        host.Children.Add(CreateSectionHeader(FluentIcons.LockClosedRegular, "高级本地抽取规则（本次会话已解锁）"));
        BuildUnlockedOrchestrationSection(host);
    }

    // 美学组件构建套件：Hero 指标卡、胶囊分段栏、可视化停靠选择、嵌套子项

    private Border CreateHeroMetricCard(
        string iconGlyph,
        string categoryLabel,
        string primaryValue,
        string subtitle,
        string badgeText,
        string actionLabel,
        bool isAccentAction,
        Action onAction,
        string? badgeDotHex = null)
    {
        var actionBtn = new Button
        {
            Content = actionLabel,
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6),
            FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        if (isAccentAction)
        {
            actionBtn.Classes.Add("accent");
        }
        actionBtn.Click += (_, _) => onAction();

        var badgeContent = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 5,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (!string.IsNullOrWhiteSpace(badgeDotHex))
        {
            badgeContent.Children.Add(new Avalonia.Controls.Shapes.Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = new SolidColorBrush(Color.Parse(badgeDotHex)),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        badgeContent.Children.Add(new TextBlock
        {
            Text = badgeText,
            FontSize = 11,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF52525B", "#FFA1A1AA")
        });

        var headerRow = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
        headerRow.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                CreateIconText(iconGlyph, 14),
                new TextBlock
                {
                    Text = categoryLabel,
                    FontSize = 12.5,
                    FontWeight = FontWeight.Medium,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF52525B", "#FFA1A1AA")
                }
            }
        });
        headerRow.Children.Add(SetCol(new Border
        {
            Padding = new Thickness(8, 2),
            CornerRadius = new CornerRadius(999),
            Background = ResolveBrush("ControlFillColorSecondaryBrush", "#0E000000", "#16FFFFFF"),
            Child = badgeContent
        }, 1));

        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14),
            BorderThickness = new Thickness(1),
            Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF", "#FF26262A"),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#18000000", "#1FFFFFFF"),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    headerRow,
                    new TextBlock
                    {
                        Text = primaryValue,
                        FontSize = 22,
                        FontWeight = FontWeight.Bold,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    },
                    new TextBlock
                    {
                        Text = subtitle,
                        FontSize = 12,
                        Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    },
                    new Border { Height = 2 },
                    actionBtn
                }
            }
        };
    }

    private Border CreateSegmentedTabBar(
        IReadOnlyList<(string IconGlyph, string Title)> tabs,
        int selectedIndex,
        Action<int> onSelected)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4
        };

        var activeBg = ResolveBrush("ControlFillColorDefaultBrush", "#FFFFFFFF", "#FF35353B");
        var activeBorder = ResolveBrush("CardStrokeColorDefaultBrush", "#1E000000", "#2AFFFFFF");
        var inactiveFg = ResolveBrush("TextFillColorSecondaryBrush", "#FF52525B", "#FFA1A1AA");

        for (var i = 0; i < tabs.Count; i++)
        {
            var idx = i;
            var isSelected = i == selectedIndex;
            var btn = new Button
            {
                Padding = new Thickness(14, 7),
                CornerRadius = new CornerRadius(7),
                Background = isSelected ? activeBg : Brushes.Transparent,
                BorderThickness = new Thickness(isSelected ? 1 : 0),
                BorderBrush = isSelected ? activeBorder : Brushes.Transparent,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 7,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        CreateIconText(tabs[i].IconGlyph, 14),
                        new TextBlock
                        {
                            Text = tabs[i].Title,
                            FontSize = 13,
                            FontWeight = isSelected ? FontWeight.SemiBold : FontWeight.Normal,
                            Foreground = isSelected
                                ? ResolveBrush("TextFillColorPrimaryBrush", "#FF111827", "#FFF4F4F5")
                                : inactiveFg,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    }
                }
            };
            btn.Click += (_, _) =>
            {
                if (idx != selectedIndex) onSelected(idx);
            };
            row.Children.Add(btn);
        }

        return new Border
        {
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(9),
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = ResolveBrush("ControlFillColorSecondaryBrush", "#10000000", "#14FFFFFF"),
            BorderThickness = new Thickness(1),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#14000000", "#18FFFFFF"),
            Margin = new Thickness(0, 0, 0, 6),
            Child = row
        };
    }

    private Border CreateStatusBannerCard(
        string iconGlyph,
        string title,
        string description,
        string? accentDotHex = null,
        Control? trailingAction = null)
    {
        var grid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto"),
            ColumnSpacing = 12
        };

        var iconHost = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Background = ResolveBrush("ControlFillColorSecondaryBrush", "#10000000", "#18FFFFFF"),
            VerticalAlignment = VerticalAlignment.Center,
            Child = CreateIconText(iconGlyph, 17)
        };
        grid.Children.Add(SetCol(iconHost, 0));

        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (!string.IsNullOrWhiteSpace(accentDotHex))
        {
            titleRow.Children.Add(new Avalonia.Controls.Shapes.Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = new SolidColorBrush(Color.Parse(accentDotHex)),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        titleRow.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });

        grid.Children.Add(SetCol(new StackPanel
        {
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                titleRow,
                new TextBlock
                {
                    Text = description,
                    FontSize = 12,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        }, 1));

        if (trailingAction is not null)
        {
            trailingAction.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(SetCol(trailingAction, 2));
        }

        return CreateSurfaceCard(grid);
    }

    private Border CreateSurfaceCard(Control child) => new()
    {
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(16, 14),
        BorderThickness = new Thickness(1),
        Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF", "#FF26262A"),
        BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#18000000", "#1FFFFFFF"),
        Child = child
    };

    private Border CreateMiniPill(string text, string? accentTextHex = null) => new()
    {
        Padding = new Thickness(8, 2),
        CornerRadius = new CornerRadius(999),
        Background = ResolveBrush("ControlFillColorSecondaryBrush", "#0E000000", "#18FFFFFF"),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text,
            FontSize = 11.5,
            FontWeight = FontWeight.Medium,
            Foreground = string.IsNullOrWhiteSpace(accentTextHex)
                ? ResolveBrush("TextFillColorSecondaryBrush", "#FF52525B", "#FFA1A1AA")
                : new SolidColorBrush(Color.Parse(accentTextHex))
        }
    };

    private WrapPanel BuildPositionPillPicker(ScreenNineGridPosition current)
    {
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        (ScreenNineGridPosition Pos, string Label)[] options =
        [
            (ScreenNineGridPosition.TopLeft, "左上"),
            (ScreenNineGridPosition.TopCenter, "顶部居中"),
            (ScreenNineGridPosition.TopRight, "右上"),
            (ScreenNineGridPosition.MiddleCenter, "居中"),
            (ScreenNineGridPosition.BottomCenter, "底部")
        ];

        foreach (var (pos, label) in options)
        {
            var captured = pos;
            var isSelected = captured == current;
            var btn = new Button
            {
                Content = label,
                FontSize = 12,
                Padding = new Thickness(10, 4),
                Margin = new Thickness(0, 0, 5, 0),
                CornerRadius = new CornerRadius(6)
            };
            if (isSelected)
            {
                btn.Classes.Add("accent");
            }
            btn.Click += (_, _) => SaveSetting(
                "frandom.result.cardPosition",
                m => m.FRandomResultCardPosition = captured,
                rebuildPage: true);
            wrap.Children.Add(btn);
        }

        return wrap;
    }

    private FASettingsExpanderItem CreateToggleSubItem(
        string iconGlyph,
        string title,
        string description,
        bool currentValue,
        Action<bool> onChanged)
    {
        var toggle = new ToggleSwitch
        {
            IsChecked = currentValue,
            OnContent = string.Empty,
            OffContent = string.Empty
        };
        toggle.IsCheckedChanged += (_, _) =>
        {
            var next = toggle.IsChecked == true;
            if (next != currentValue)
            {
                currentValue = next;
                onChanged(next);
            }
        };
        return new FASettingsExpanderItem
        {
            Content = title,
            Description = description,
            IconSource = CreateNavIconSource(iconGlyph),
            Footer = toggle
        };
    }

    private FASettingsExpanderItem CreateSelectSubItem(
        string iconGlyph,
        string title,
        string description,
        IReadOnlyList<(string Key, string Label)> options,
        string currentKey,
        Action<string> onChanged)
    {
        var combo = new ComboBox { MinWidth = 172 };
        var selectedIdx = 0;
        for (var i = 0; i < options.Count; i++)
        {
            combo.Items.Add(new ComboBoxItem { Content = options[i].Label, Tag = options[i].Key });
            if (string.Equals(options[i].Key, currentKey, StringComparison.OrdinalIgnoreCase))
            {
                selectedIdx = i;
            }
        }
        combo.SelectedIndex = selectedIdx;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: string key } &&
                !string.Equals(key, currentKey, StringComparison.OrdinalIgnoreCase))
            {
                currentKey = key;
                onChanged(key);
            }
        };
        return new FASettingsExpanderItem
        {
            Content = title,
            Description = description,
            IconSource = CreateNavIconSource(iconGlyph),
            Footer = combo
        };
    }

    private FASettingsExpanderItem CreateSliderSubItem(
        string iconGlyph,
        string title,
        string description,
        double min,
        double max,
        double step,
        double current,
        string format,
        Action<double> onChanged)
    {
        var clamped = Math.Clamp(current, min, max);
        var valueText = new TextBlock
        {
            Text = clamped.ToString(format),
            FontSize = 12.5,
            MinWidth = 54,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA")
        };
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            TickFrequency = step,
            IsSnapToTickEnabled = true,
            Value = clamped,
            Width = 148,
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property == Slider.ValueProperty && Math.Abs(slider.Value - clamped) > 0.0001)
            {
                clamped = slider.Value;
                valueText.Text = slider.Value.ToString(format);
                onChanged(slider.Value);
            }
        };
        return new FASettingsExpanderItem
        {
            Content = title,
            Description = description,
            IconSource = CreateNavIconSource(iconGlyph),
            Footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { valueText, slider }
            }
        };
    }

    private FASettingsExpanderItem CreateCustomFooterSubItem(
        string iconGlyph,
        string title,
        string description,
        Control footer) => new()
    {
        Content = title,
        Description = description,
        IconSource = CreateNavIconSource(iconGlyph),
        Footer = footer
    };

    private string RenderSampleAnnouncement(int index)
    {
        var templates = Store.TextLibrary.RollCallTemplates;
        var tpl = templates.Count > 0
            ? templates[Math.Abs(index) % templates.Count]
            : "有请 {name} 同学回答问题！";
        return tpl
            .Replace("{name}", "林清秋", StringComparison.OrdinalIgnoreCase)
            .Replace("{id}", "01", StringComparison.OrdinalIgnoreCase)
            .Replace("{group}", "第一组", StringComparison.OrdinalIgnoreCase)
            .Replace("{prize}", "免作业卡", StringComparison.OrdinalIgnoreCase);
    }

    private void TriggerSampleOverlayPreview()
    {
        var roster = Store.GetActiveRoster();
        var poolNames = roster.Students.Where(st => st.IsActive).Select(st => st.Name).ToList();
        if (poolNames.Count == 0)
        {
            poolNames = ["林清秋", "周明远", "陈知行", "许嘉禾", "沈星遥", "陆子墨", "苏晚晴", "顾言澈"];
        }

        var pickCount = Math.Min(3, poolNames.Count);
        var previewItems = poolNames.Take(pickCount).Select((name, idx) => new DrawPickedItem(
            DisplayName: name,
            StudentId: (idx + 1).ToString("D2"),
            Group: $"第 {(idx % 3) + 1} 组",
            Gender: idx % 2 == 0 ? "男" : "女")).ToList();

        var sampleEntry = new DrawHistoryEntry
        {
            Mode = FRandomDrawMode.RollCall,
            SourceName = roster.Name,
            AlgorithmLabel = "预览模式",
            Items = previewItems
        };

        var sampleAnnouncement = $"有请 {string.Join("、", previewItems.Select(i => i.DisplayName))} 同学回答问题！";
        App.CurrentApp.PresentFRandomResult(
            sampleEntry,
            sampleAnnouncement,
            poolNames,
            remainingCount: Math.Max(0, poolNames.Count - pickCount),
            totalCount: poolNames.Count,
            forcePreview: true);
    }

    // 教师身份验证与本地密码弹窗套件

    private void ToggleProtectScope(SecurityProtectScope flag, bool enabled)
    {
        SaveSetting("security.protectScope", m =>
        {
            if (enabled) m.SecurityProtectScope |= flag;
            else m.SecurityProtectScope &= ~flag;
        }, rebuildPage: true);
    }

    private async Task<(bool Authorized, string Message)> AuthorizeProtectedActionAsync(
        SecurityProtectScope scope,
        string actionDescription)
    {
        var hostAuth = await Security.TryAuthorizeViaHostAsync(scope);
        if (hostAuth.Authorized)
        {
            return (true, hostAuth.Message);
        }

        if (!hostAuth.NeedLocalPasswordPrompt)
        {
            return (false, hostAuth.Message);
        }

        var (pwdRow, pwdBox) = CreatePasswordInputRow("输入本地教师保护密码");
        var errorText = new TextBlock
        {
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#FFE53935")),
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap
        };

        var dialog = new FAContentDialog
        {
            Title = "教师身份验证",
            PrimaryButtonText = "验证并继续",
            CloseButtonText = "取消",
            DefaultButton = FAContentDialogButton.Primary,
            Content = new StackPanel
            {
                Width = 360,
                Spacing = 12,
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 10,
                        Children =
                        {
                            new Border
                            {
                                Width = 36,
                                Height = 36,
                                CornerRadius = new CornerRadius(18),
                                Background = new SolidColorBrush(Color.Parse("#202563EB")),
                                Child = CreateIconText(FluentIcons.ShieldLockRegular, 17)
                            },
                            new StackPanel
                            {
                                Spacing = 2,
                                VerticalAlignment = VerticalAlignment.Center,
                                Children =
                                {
                                    new TextBlock { Text = actionDescription, FontSize = 13.5, FontWeight = FontWeight.SemiBold },
                                    new TextBlock
                                    {
                                        Text = "请输入您设置的本地教师保护密码以确认操作。",
                                        FontSize = 12,
                                        Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA")
                                    }
                                }
                            }
                        }
                    },
                    pwdRow,
                    errorText
                }
            }
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            var entered = pwdBox.Text ?? string.Empty;
            if (string.IsNullOrEmpty(entered))
            {
                errorText.Text = "请输入教师保护密码。";
                errorText.IsVisible = true;
                args.Cancel = true;
                return;
            }

            if (!Security.VerifyLocalPassword(entered))
            {
                errorText.Text = "密码不正确，请重新输入。";
                errorText.IsVisible = true;
                pwdBox.SelectAll();
                pwdBox.Focus();
                args.Cancel = true;
            }
        };

        var result = await dialog.ShowAsync(this);
        return result == FAContentDialogResult.Primary
            ? (true, "已通过本地教师密码验证。")
            : (false, string.Empty);
    }

    private async Task<bool> ShowManageLocalPasswordDialogAsync(bool hasExistingPassword)
    {
        var (oldRow, oldBox) = CreatePasswordInputRow("输入当前保护密码");
        var (newRow, newBox) = CreatePasswordInputRow("输入新保护密码（至少 4 位）");
        var (confirmRow, confirmBox) = CreatePasswordInputRow("再次输入新密码以确认");

        var errorText = new TextBlock
        {
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#FFE53935")),
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap
        };

        var body = new StackPanel { Width = 376, Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = hasExistingPassword
                ? "为防止密码被随意修改，请先核验当前密码后再设置新密码。"
                : "密码仅以加盐哈希安全保存在本机，用于保护敏感操作。",
            FontSize = 12.5,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
            TextWrapping = TextWrapping.Wrap
        });

        if (hasExistingPassword)
        {
            body.Children.Add(CreateLabeledField("当前密码", oldRow));
        }
        body.Children.Add(CreateLabeledField("新密码", newRow));
        body.Children.Add(CreateLabeledField("确认新密码", confirmRow));
        body.Children.Add(errorText);

        var dialog = new FAContentDialog
        {
            Title = hasExistingPassword ? "修改教师保护密码" : "设置教师保护密码",
            PrimaryButtonText = "保存密码",
            CloseButtonText = "取消",
            DefaultButton = FAContentDialogButton.Primary,
            Content = body
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (hasExistingPassword && !Security.VerifyLocalPassword(oldBox.Text ?? string.Empty))
            {
                errorText.Text = "当前密码不正确，请检查后重试。";
                errorText.IsVisible = true;
                args.Cancel = true;
                return;
            }

            var nextPwd = newBox.Text ?? string.Empty;
            if (nextPwd.Length < 4)
            {
                errorText.Text = "新密码至少需要 4 个字符。";
                errorText.IsVisible = true;
                args.Cancel = true;
                return;
            }

            if (!string.Equals(nextPwd, confirmBox.Text ?? string.Empty, StringComparison.Ordinal))
            {
                errorText.Text = "两次输入的新密码不一致。";
                errorText.IsVisible = true;
                args.Cancel = true;
            }
        };

        var result = await dialog.ShowAsync(this);
        if (result != FAContentDialogResult.Primary) return false;

        await Security.SetLocalPasswordAsync(newBox.Text ?? string.Empty);
        return true;
    }

    private async Task<bool> ShowRemoveLocalPasswordDialogAsync()
    {
        var (pwdRow, pwdBox) = CreatePasswordInputRow("输入当前保护密码以确认移除");
        var errorText = new TextBlock
        {
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#FFE53935")),
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap
        };

        var dialog = new FAContentDialog
        {
            Title = "移除本地教师密码",
            PrimaryButtonText = "确认移除",
            CloseButtonText = "取消",
            DefaultButton = FAContentDialogButton.Close,
            Content = new StackPanel
            {
                Width = 360,
                Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = "移除后，离线状态下清空历史或解锁演示编排将不再询问本地密码。",
                        FontSize = 12.5,
                        Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                        TextWrapping = TextWrapping.Wrap
                    },
                    pwdRow,
                    errorText
                }
            }
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (!Security.VerifyLocalPassword(pwdBox.Text ?? string.Empty))
            {
                errorText.Text = "当前密码不正确，无法移除。";
                errorText.IsVisible = true;
                args.Cancel = true;
            }
        };

        var result = await dialog.ShowAsync(this);
        if (result != FAContentDialogResult.Primary) return false;

        await Security.SetLocalPasswordAsync(string.Empty);
        return true;
    }

    private (Grid Row, TextBox Input) CreatePasswordInputRow(string placeholder)
    {
        var box = new TextBox
        {
            PasswordChar = '•',
            PlaceholderText = placeholder,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var eyeBtn = new Button
        {
            Width = 34,
            Height = 32,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = CreateIconText(FluentIcons.EyeRegular, 15)
        };
        ToolTip.SetTip(eyeBtn, "显示或隐藏密码");
        eyeBtn.Click += (_, _) =>
        {
            var hidden = box.PasswordChar != '\0';
            box.PasswordChar = hidden ? '\0' : '•';
        };

        var grid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
            ColumnSpacing = 4,
            Children =
            {
                SetCol(box, 0),
                SetCol(eyeBtn, 1)
            }
        };
        return (grid, box);
    }
}
