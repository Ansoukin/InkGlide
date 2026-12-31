using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Services;
using InkGlide.Desktop.Controls;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 课堂统计页：汇总板书笔画、使用时间、课后延展、授课节律、画布性能与分课程报告。
/// </summary>
public sealed partial class SettingsWindow
{
    private enum StatsRangePeriod
    {
        Day = 0,
        Week = 1,
        Month = 2,
        Year = 3
    }

    private enum StatsChartMetric
    {
        Strokes = 0,
        Performance = 1,
        ActiveMinutes = 2,
        Interactions = 3
    }

    private StatsRangePeriod _statsPeriod = StatsRangePeriod.Week;
    private StatsChartMetric _statsMetric = StatsChartMetric.Strokes;
    private int _statsPeriodOffset;
    private int _annualReviewYear = DateTime.Now.Year;
    private bool _statsClearConfirmArmed;

    // 统一四色语义色板（图表、圆环、图例与底栏保持一致）
    private Color StatsWhiteboardColor => IsDarkTheme ? Color.Parse("#FF38BDF8") : Color.Parse("#FF0078D4");
    private Color StatsAnnotationColor => IsDarkTheme ? Color.Parse("#FF34D399") : Color.Parse("#FF059669");
    private Color StatsPptBoothColor => IsDarkTheme ? Color.Parse("#FFFBBF24") : Color.Parse("#FFD97706");
    private Color StatsRollTimerColor => IsDarkTheme ? Color.Parse("#FFA78BFA") : Color.Parse("#FF7C3AED");

    private void BuildStatisticsRoute(string? subPageId, StackPanel host, StackPanel headerActions)
    {
        if (string.Equals(subPageId, "annual-review", StringComparison.OrdinalIgnoreCase))
        {
            BuildAnnualReviewSubPage(host, headerActions);
            return;
        }

        if (string.Equals(subPageId, "achievements", StringComparison.OrdinalIgnoreCase))
        {
            BuildAchievementsSubPage(host, headerActions);
            return;
        }

        BuildStatisticsPage(host, headerActions);
    }

    private sealed record AnnualReviewAvailability(
        bool ShowTopSpotlight,
        int TopSpotlightYear,
        bool ShowFooterArchiveBar,
        int FooterArchiveYear,
        bool IsDebugPreview);

    private static AnnualReviewAvailability ResolveAnnualReviewAvailability(DateOnly today, UsageOverviewMetadata meta)
    {
        var isDecEndWindow = today.Month == 12 && today.Day >= 20;
        var isJanGraceWindow = today.Month == 1 && today.Day <= 15;
        var isNaturalSpotlight = isDecEndWindow || isJanGraceWindow;
        var spotlightYear = isJanGraceWindow ? today.Year - 1 : today.Year;
        var lastYear = today.Year - 1;

#if DEBUG
        return new AnnualReviewAvailability(
            ShowTopSpotlight: true,
            TopSpotlightYear: spotlightYear,
            ShowFooterArchiveBar: true,
            FooterArchiveYear: lastYear,
            IsDebugPreview: !isNaturalSpotlight);
#else
        return new AnnualReviewAvailability(
            ShowTopSpotlight: isNaturalSpotlight,
            TopSpotlightYear: spotlightYear,
            ShowFooterArchiveBar: !isNaturalSpotlight,
            FooterArchiveYear: lastYear,
            IsDebugPreview: false);
#endif
    }

    private void OpenAnnualReviewForYear(int year)
    {
        _annualReviewYear = year;
        NavigateToRoute("statistics", "annual-review");
    }

    private void BuildStatisticsPage(StackPanel host, StackPanel headerActions)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var (startDate, endDate, periodTitle, periodSubtitle) = ResolveStatsPeriodRange(today, _statsPeriod, _statsPeriodOffset);
        var days = App.CurrentApp.UsageStats.GetRangeSnapshot(startDate, endDate);
        var overviewMeta = App.CurrentApp.UsageStats.GetOverviewMetadata();
        var reviewPolicy = ResolveAnnualReviewAvailability(today, overviewMeta);

        headerActions.Children.Add(BuildStatsPeriodToolbar(periodTitle));

        var totalAnnotation = days.Sum(d => d.AnnotationStrokes);
        var totalWhiteboard = days.Sum(d => d.WhiteboardStrokes);
        var totalStrokes = totalAnnotation + totalWhiteboard;
        var totalWhiteboardPages = days.Sum(d => d.WhiteboardPages);
        var totalActiveSec = days.Sum(d => d.ActiveSeconds);
        var totalOvertimeSec = days.Sum(d => d.OvertimeSeconds);
        var totalOvertimeEvents = days.Sum(d => d.OvertimeEvents);
        var totalShapesSnapped = days.Sum(d => d.ShapesSnapped);
        var totalEraserUses = days.Sum(d => d.EraserUses);
        var totalClearCount = days.Sum(d => d.ClearScreenCount);
        var totalFreezeCount = days.Sum(d => d.FreezeCount);
        var totalScreenshotCount = days.Sum(d => d.ScreenshotCount);
        var activeDays = days.Count(IsDayActive);
        var totalPptFlips = days.Sum(d => d.PptFlips);
        var totalBoothPhotos = days.Sum(d => d.BoothPhotos);
        var totalRollCalls = days.Sum(d => d.RollCalls);
        var totalTimerUses = days.Sum(d => d.TimerUses);
        var totalInteractions = totalPptFlips + totalBoothPhotos + totalRollCalls;
        var totalPerfSamples = days.Sum(d => d.PerformanceSamples);
        var avgFps = totalPerfSamples > 0 ? days.Sum(d => d.TotalFpsSampled) / totalPerfSamples : 0;
        var avgLoad = totalPerfSamples > 0 ? days.Sum(d => d.TotalLoadPercentSampled) / totalPerfSamples : 0;
        var peakLoad = days.Count > 0 ? days.Max(d => d.PeakLoadPercent) : 0;

        // 1. 年末限定（12/20–1/15，Debug 常显）顶部年度回顾入口横幅
        if (reviewPolicy.ShowTopSpotlight)
        {
            host.Children.Add(BuildTopAnnualReviewSpotlightCard(reviewPolicy.TopSpotlightYear, reviewPolicy.IsDebugPreview));
        }

        // 2. 全宽核心趋势卡
        host.Children.Add(BuildPrimaryTrendCard(
            days,
            periodSubtitle,
            totalStrokes,
            totalWhiteboard,
            totalAnnotation,
            totalActiveSec,
            totalOvertimeSec,
            activeDays,
            totalPptFlips,
            totalBoothPhotos,
            totalRollCalls,
            totalTimerUses,
            totalInteractions,
            totalPerfSamples,
            avgFps,
            avgLoad,
            peakLoad));

        // 3. 独立全宽「画布渲染性能」卡片（220° 弧形仪表 + 负载/帧率/硬件管线）
        host.Children.Add(BuildCanvasPerformanceHeroCard(totalPerfSamples, avgFps, avgLoad, peakLoad));

        // 4. 2×2 轻量洞察卡片区（使用时间 / 课后延展 / 授课节律 / 辅助工具）
        host.Children.Add(BuildInsightCardsGrid(
            days,
            overviewMeta,
            totalActiveSec,
            activeDays,
            totalOvertimeSec,
            totalOvertimeEvents,
            totalWhiteboardPages,
            totalShapesSnapped,
            totalEraserUses,
            totalClearCount,
            totalFreezeCount,
            totalScreenshotCount));

        // 5. 等宽双列深度洞察：左（工具使用分布平滑环） / 右（分课程统计）
        var bottomGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*"),
            ColumnSpacing = 12
        };
        bottomGrid.Children.Add(SetCol(BuildDistributionRingCard(
            totalWhiteboard,
            totalAnnotation,
            totalPptFlips,
            totalBoothPhotos,
            totalRollCalls,
            totalTimerUses,
            totalPerfSamples,
            avgFps,
            avgLoad,
            peakLoad), 0));
        bottomGrid.Children.Add(SetCol(BuildLessonBreakdownCard(days), 1));
        host.Children.Add(bottomGrid);

        // 6. 课堂成就预览卡片（支持钻入独立成就页）
        host.Children.Add(BuildAchievementsPreviewCard());

        // 7. 页脚常驻往年回顾横条（非年末时段常驻供回顾上一年；能看今年时自动隐藏，Debug 常显）
        if (reviewPolicy.ShowFooterArchiveBar)
        {
            host.Children.Add(BuildFooterPastYearArchiveCard(reviewPolicy.FooterArchiveYear));
        }

        // 8. 底部本机隐私与数据维护
        var clearBtn = new Button
        {
            Content = _statsClearConfirmArmed ? "再次点击确认清空" : "清空统计数据",
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6)
        };
        clearBtn.Click += (_, _) =>
        {
            if (!_statsClearConfirmArmed)
            {
                _statsClearConfirmArmed = true;
                clearBtn.Content = "再次点击确认清空";
                return;
            }

            _statsClearConfirmArmed = false;
            App.CurrentApp.UsageStats.ClearAll();
            RenderCurrentPage();
        };

        host.Children.Add(CreateActionCard(
            "本机隐私与留存",
            "所有授课笔画、课后延展、课堂工具操作与画布渲染性能采样仅保存在本机（留存 2 年以支持跨年度回顾），绝不上传云端。",
            clearBtn,
            FluentIcons.ShieldCheckmarkRegular));
    }

    private Border BuildTopAnnualReviewSpotlightCard(int year, bool isDebugPreview)
    {
        var yearDays = App.CurrentApp.UsageStats.GetRangeSnapshot(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var yearActiveDays = yearDays.Count(IsDayActive);
        var yearStrokes = yearDays.Sum(d => d.TotalStrokes);
        var yearActiveSec = yearDays.Sum(d => d.ActiveSeconds);
        var yearInteractions = yearDays.Sum(d => d.RollCalls + d.PptFlips + d.BoothPhotos);

        var openBtn = new Button
        {
            Classes = { "accent" },
            Padding = new Thickness(18, 10),
            CornerRadius = new CornerRadius(7),
            VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                Children =
                {
                    new TextBlock { Text = "开启年度回顾", FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                    CreateIconText(FluentIcons.ArrowRightRegular, 13.5)
                }
            }
        };
        openBtn.Click += (_, _) => OpenAnnualReviewForYear(year);

        var metricsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Margin = new Thickness(0, 6, 0, 0)
        };
        metricsRow.Children.Add(CreateHairlineMetric($"{yearActiveDays}", "授课日"));
        metricsRow.Children.Add(CreateMetricDivider());
        metricsRow.Children.Add(CreateHairlineMetric($"{yearStrokes:N0}", "笔板书"));
        metricsRow.Children.Add(CreateMetricDivider());
        metricsRow.Children.Add(CreateHairlineMetric(FormatDurationExact(yearActiveSec), "授课时间"));
        if (yearInteractions > 0)
        {
            metricsRow.Children.Add(CreateMetricDivider());
            metricsRow.Children.Add(CreateHairlineMetric($"{yearInteractions:N0}", "次互动"));
        }

        var leftCol = new StackPanel
        {
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 20, 0),
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 9,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = $"{year} 年度教学回顾",
                            FontSize = 20,
                            FontWeight = FontWeight.SemiBold,
                            VerticalAlignment = VerticalAlignment.Center
                        },
                        CreateStatusPill(isDebugPreview ? "开发常显" : "年末限定", StatsWhiteboardColor, showDot: false)
                    }
                },
                new TextBlock
                {
                    Text = yearActiveDays > 0
                        ? $"讲台上的每一笔与每一次互动，都已凝聚成 {year} 年的完整课堂记忆。"
                        : $"汇总 {year} 全年的板书热力、授课节律、主力学科与画布护航成绩单。",
                    FontSize = 12.5,
                    Foreground = ResolveSecondaryTextBrush(),
                    TextWrapping = TextWrapping.Wrap
                },
                metricsRow
            }
        };

        var overlay = new Grid
        {
            MinHeight = 124,
            Children =
            {
                new AnnualReviewBackdropControl
                {
                    WatermarkText = year.ToString(),
                    PrimaryAccent = StatsWhiteboardColor,
                    SecondaryAccent = StatsPptBoothColor,
                    IsCompactRibbon = false,
                    IsDarkTheme = IsDarkTheme
                },
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    Margin = new Thickness(22, 16),
                    Children =
                    {
                        leftCol,
                        SetCol(openBtn, 1)
                    }
                }
            }
        };

        return new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            BoxShadow = ResolveCardElevationShadow(),
            ClipToBounds = true,
            Child = overlay
        };
    }

    private Border BuildFooterPastYearArchiveCard(int archiveYear)
    {
        var yearDays = App.CurrentApp.UsageStats.GetRangeSnapshot(new DateOnly(archiveYear, 1, 1), new DateOnly(archiveYear, 12, 31));
        var yearActiveDays = yearDays.Count(IsDayActive);
        var yearStrokes = yearDays.Sum(d => d.TotalStrokes);
        var yearActiveSec = yearDays.Sum(d => d.ActiveSeconds);

        var openBtn = new Button
        {
            Padding = new Thickness(14, 7),
            CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Children =
                {
                    new TextBlock { Text = $"查看 {archiveYear} 年", FontSize = 12.5, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center },
                    CreateIconText(FluentIcons.ChevronRightRegular, 12)
                }
            }
        };
        openBtn.Click += (_, _) => OpenAnnualReviewForYear(archiveYear);

        var ribbon = new Grid
        {
            MinHeight = 72,
            Children =
            {
                new AnnualReviewBackdropControl
                {
                    WatermarkText = archiveYear.ToString(),
                    PrimaryAccent = StatsRollTimerColor,
                    SecondaryAccent = StatsWhiteboardColor,
                    IsCompactRibbon = true,
                    IsDarkTheme = IsDarkTheme
                },
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,14,*,Auto"),
                    Margin = new Thickness(18, 12),
                    Children =
                    {
                        new Border
                        {
                            Width = 36,
                            Height = 36,
                            CornerRadius = new CornerRadius(8),
                            Background = ResolveSubtleSurfaceBrush(),
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = CreateIconText(FluentIcons.HistoryRegular, 17, ResolvePrimaryTextBrush())
                        },
                        SetCol(new StackPanel
                        {
                            Spacing = 3,
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(0, 0, 14, 0),
                            Children =
                            {
                                new TextBlock
                                {
                                    Text = $"回顾 {archiveYear} 年度教学报告",
                                    FontSize = 14.5,
                                    FontWeight = FontWeight.SemiBold,
                                    VerticalAlignment = VerticalAlignment.Center
                                },
                                new TextBlock
                                {
                                    Text = yearActiveDays > 0
                                        ? $"{archiveYear} 全年活跃 {yearActiveDays} 天 · 板书 {yearStrokes:N0} 笔 · 授课 {FormatDurationExact(yearActiveSec)}"
                                        : $"该年度暂未留存本机授课数据，点击仍可查看完整年度版面。",
                                    FontSize = 12,
                                    Foreground = ResolveSecondaryTextBrush(),
                                    TextTrimming = TextTrimming.CharacterEllipsis
                                }
                            }
                        }, 2),
                        SetCol(openBtn, 3)
                    }
                }
            }
        };

        return new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            BoxShadow = ResolveCardElevationShadow(),
            ClipToBounds = true,
            Child = ribbon
        };
    }

    private Border BuildCanvasPerformanceHeroCard(int perfSamples, double avgFps, double avgLoad, int peakLoad)
    {
        var liveSnap = App.CurrentApp.PerformanceTelemetry.GetSnapshot(CurrentSettings.PerformanceCanvasFps);
        var monitorHz = Math.Max(60, liveSnap.MonitorRefreshRateHz);
        var fpsTarget = CurrentSettings.PerformanceCanvasFps > 0
            ? Math.Min(CurrentSettings.PerformanceCanvasFps, monitorHz)
            : monitorHz;

        var displayFps = perfSamples > 0 ? avgFps : liveSnap.AverageRenderFps;
        var displayLoad = perfSamples > 0 ? avgLoad : liveSnap.LoadPercent;
        var displayPeak = perfSamples > 0 ? peakLoad : liveSnap.LoadPercent;
        var hasData = perfSamples > 0 || liveSnap.AverageRenderFps > 0.5;
        var fpsReachPct = hasData
            ? Math.Clamp((int)Math.Round(displayFps / Math.Max(1, fpsTarget) * 100.0), 0, 100)
            : 0;
        var headroomPct = hasData ? Math.Clamp(100 - (int)Math.Round(displayLoad), 0, 100) : 100;

        var healthColor = displayLoad >= 80
            ? (IsDarkTheme ? Color.Parse("#FFF87171") : Color.Parse("#FFDC2626"))
            : (displayLoad >= 55
                ? (IsDarkTheme ? Color.Parse("#FFFBBF24") : Color.Parse("#FFD97706"))
                : (IsDarkTheme ? Color.Parse("#FF34D399") : Color.Parse("#FF0F9D58")));

        var gauge = new PerformanceArcGaugeControl
        {
            Width = 148,
            Height = 128,
            Ratio = hasData ? Math.Clamp(displayFps / Math.Max(60, fpsTarget), 0.0, 1.0) : 0.0,
            PrimaryValueText = hasData ? $"{displayFps:0}" : "--",
            UnitText = $"FPS / {fpsTarget} Hz",
            BottomCaptionText = hasData ? $"流畅余量 {headroomPct}%" : "待采样",
            AccentColor = healthColor,
            IsDarkTheme = IsDarkTheme,
            VerticalAlignment = VerticalAlignment.Center
        };

        var statsGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*,*,*"),
            ColumnSpacing = 10
        };
        (string Label, string Value, string Hint)[] perfMetrics =
        [
            ("平均渲染负载", hasData ? $"{displayLoad:0}%" : "--", displayLoad < 45 ? "充裕轻松" : (displayLoad < 75 ? "稳定运行" : "负载偏高")),
            ("峰值负载", hasData ? $"{displayPeak}%" : "--", $"目标上限 {fpsTarget} FPS"),
            ("目标帧率达成", hasData ? $"{fpsReachPct}%" : "--", $"屏幕刷新率 {monitorHz} Hz"),
            ("本周期采样", $"{perfSamples:N0} 次", perfSamples > 0 ? "每 15 秒活跃采样" : "当前显示实时快照")
        ];
        for (var i = 0; i < perfMetrics.Length; i++)
        {
            statsGrid.Children.Add(SetCol(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(11, 9),
                Background = ResolveSubtleSurfaceBrush(),
                Child = new StackPanel
                {
                    Spacing = 3,
                    Children =
                    {
                        new TextBlock { Text = perfMetrics[i].Label, FontSize = 11, Foreground = ResolveSecondaryTextBrush() },
                        new TextBlock { Text = perfMetrics[i].Value, FontSize = 17, FontWeight = FontWeight.SemiBold },
                        new TextBlock { Text = perfMetrics[i].Hint, FontSize = 10.5, Foreground = ResolveSecondaryTextBrush(), TextTrimming = TextTrimming.CharacterEllipsis }
                    }
                }
            }, i));
        }

        var perfSettingsBtn = new Button
        {
            Padding = new Thickness(10, 4),
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                Children =
                {
                    new TextBlock { Text = "帧率与加速设置", FontSize = 12, Foreground = ResolveAccentTextBrush() },
                    CreateIconText(FluentIcons.ChevronRightRegular, 11.5, ResolveAccentTextBrush())
                }
            }
        };
        perfSettingsBtn.Click += (_, _) => NavigateToRoute("system", null);

        var rightColumn = new StackPanel
        {
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    Children =
                    {
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 8,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                CreateIconText(FluentIcons.GaugeRegular, 16, new SolidColorBrush(healthColor)),
                                new TextBlock { Text = "画布渲染性能", FontSize = 14.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                                CreateStatusPill(liveSnap.ActiveBackendDescription, healthColor, showDot: true)
                            }
                        },
                        SetCol(perfSettingsBtn, 1)
                    }
                },
                statsGrid
            }
        };

        return CreateBentoCardShell(new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("Auto,20,*"),
            Children =
            {
                gauge,
                SetCol(rightColumn, 2)
            }
        });
    }

    private Border BuildAchievementsPreviewCard()
    {
        var all = EvaluateClassroomAchievements();
        var unlocked = all.Where(a => a.Unlocked).ToList();
        var unlockedCount = unlocked.Count;
        var ratio = all.Count > 0 ? (double)unlockedCount / all.Count : 0.0;

        var previewItems = unlocked.Take(4).ToList();
        if (previewItems.Count < 4)
        {
            previewItems.AddRange(all.Where(a => !a.Unlocked).OrderByDescending(a => a.ProgressRatio).Take(4 - previewItems.Count));
        }

        var medalsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var item in previewItems)
        {
            var medal = new AchievementMedalControl
            {
                Width = 40,
                Height = 40,
                IconGlyph = item.IconGlyph,
                AccentColor = ResolveTierColor(item.Tier),
                IsUnlocked = item.Unlocked,
                IsDarkTheme = IsDarkTheme
            };
            ToolTip.SetTip(medal, $"{item.Title}：{item.ProgressLabel}");
            medalsRow.Children.Add(medal);
        }

        var openBtn = new Button
        {
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Children =
                {
                    new TextBlock { Text = "全部成就", FontSize = 12.5, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center },
                    CreateIconText(FluentIcons.ChevronRightRegular, 12)
                }
            }
        };
        openBtn.Click += (_, _) => NavigateToRoute("statistics", "achievements");

        return CreateBentoCardShell(new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,Auto,16,Auto"),
            Children =
            {
                new StackPanel
                {
                    Spacing = 7,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 16, 0),
                    Children =
                    {
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 8,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                CreateIconText(FluentIcons.RibbonFilled, 16, ResolveTierColor(AchievementTier.Gold) is var gc ? new SolidColorBrush(gc) : ResolvePrimaryTextBrush()),
                                new TextBlock { Text = "课堂成就", FontSize = 14.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                                CreateStatusPill($"已解锁 {unlockedCount} / {all.Count}", ResolveTierColor(AchievementTier.Gold), showDot: false)
                            }
                        },
                        CreateResponsiveProgressBar(ratio, ResolveTierColor(AchievementTier.Gold), height: 5),
                        new TextBlock
                        {
                            Text = unlockedCount > 0
                                ? $"最新点亮：{string.Join(" · ", unlocked.Take(3).Select(a => a.Title))}"
                                : "在课堂中完成板书、互动与高帧授课即可点亮多等级荣誉徽章。",
                            FontSize = 11.5,
                            Foreground = ResolveSecondaryTextBrush(),
                            TextTrimming = TextTrimming.CharacterEllipsis
                        }
                    }
                },
                SetCol(medalsRow, 1),
                SetCol(openBtn, 3)
            }
        });
    }

    private StackPanel CreateHairlineMetric(string value, string label) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 4,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            new TextBlock { Text = value, FontSize = 13.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = label, FontSize = 11.5, Foreground = ResolveSecondaryTextBrush(), VerticalAlignment = VerticalAlignment.Center }
        }
    };

    private Border CreateMetricDivider() => new()
    {
        Width = 1,
        Height = 12,
        Background = ResolveCardStrokeBrush(),
        VerticalAlignment = VerticalAlignment.Center
    };

    private Grid BuildInsightCardsGrid(
        IReadOnlyList<DailyUsageRecord> days,
        UsageOverviewMetadata meta,
        int totalActiveSec,
        int activeDays,
        int totalOvertimeSec,
        int totalOvertimeEvents,
        int totalWhiteboardPages,
        int totalShapesSnapped,
        int totalEraserUses,
        int totalClearCount,
        int totalFreezeCount,
        int totalScreenshotCount)
    {
        var grid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*"),
            RowDefinitions = RowDefinitions.Parse("Auto,Auto"),
            ColumnSpacing = 12,
            RowSpacing = 12
        };

        // 卡片 1：使用时间（安装天数 + 活跃授课 + 累计运行守护）
        var installedLocal = meta.FirstInstalledUtc.ToLocalTime();
        var installedDays = Math.Max(1, (DateOnly.FromDateTime(DateTime.Now).DayNumber - DateOnly.FromDateTime(installedLocal.DateTime).DayNumber) + 1);
        var uptimeSeconds = (int)Math.Min(int.MaxValue, Math.Max(meta.TotalAppRunSeconds, totalActiveSec));

        var timeCard = CreateBentoCardShell(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                CreateBentoCardHeader(
                    FluentIcons.ClockRegular,
                    "使用时间",
                    CreateStatusPill($"已使用 {installedDays} 天", StatsWhiteboardColor, showDot: false)),
                new TextBlock
                {
                    Text = FormatDurationExact(totalActiveSec),
                    FontSize = 22,
                    FontWeight = FontWeight.SemiBold
                },
                new TextBlock
                {
                    Text = $"始于 {installedLocal:yyyy-MM-dd} · 累计运行 {FormatDurationExact(uptimeSeconds)} · 启动 {meta.SessionLaunchCount} 次",
                    FontSize = 11.5,
                    Foreground = ResolveSecondaryTextBrush(),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        });

        // 卡片 2：课后延展（委婉得体的课后继续授课记录）
        var topOvertimeSubject = days
            .SelectMany(d => d.Lessons)
            .Where(l => l.OvertimeSeconds > 0)
            .GroupBy(l => l.SubjectName)
            .Select(g => new { Subject = g.Key, Sec = g.Sum(x => x.OvertimeSeconds) })
            .OrderByDescending(x => x.Sec)
            .FirstOrDefault()?.Subject;

        var overtimeCard = CreateBentoCardShell(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                CreateBentoCardHeader(
                    FluentIcons.TimerRegular,
                    "课后延展",
                    totalOvertimeSec > 0
                        ? CreateStatusPill($"延展 {totalOvertimeEvents} 次", StatsPptBoothColor, showDot: false)
                        : CreateStatusPill("准点下课", StatsAnnotationColor, showDot: false)),
                new TextBlock
                {
                    Text = totalOvertimeSec > 0 ? FormatDurationExact(totalOvertimeSec) : "0 分钟",
                    FontSize = 22,
                    FontWeight = FontWeight.SemiBold
                },
                new TextBlock
                {
                    Text = totalOvertimeSec > 0
                        ? (string.IsNullOrWhiteSpace(topOvertimeSubject)
                            ? "下课铃后仍在继续板书或演示的累计时长"
                            : $"下课铃后继续授课累计，多见于 {topOvertimeSubject}")
                        : "本周期每节课均按时结束，课堂节奏把控稳定",
                    FontSize = 11.5,
                    Foreground = ResolveSecondaryTextBrush(),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        });

        // 卡片 3：授课节律（黄金时段与连续天数）
        var goldenHour = ResolveGoldenHourLabel(days);
        var streak = ComputeLongestActiveStreak(days);
        var rhythmCard = CreateBentoCardShell(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                CreateBentoCardHeader(
                    FluentIcons.CalendarRegular,
                    "授课节律",
                    CreateStatusPill($"活跃 {activeDays}/{days.Count} 天", StatsRollTimerColor, showDot: false)),
                new TextBlock
                {
                    Text = goldenHour,
                    FontSize = 20,
                    FontWeight = FontWeight.SemiBold
                },
                new TextBlock
                {
                    Text = streak > 0
                        ? $"黄金授课高峰时段 · 本周期最长连续授课 {streak} 天"
                        : "开始板书或课堂互动后自动分析高峰授课时段",
                    FontSize = 11.5,
                    Foreground = ResolveSecondaryTextBrush(),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        });

        // 卡片 4：辅助工具（白板页数 / 图形矫正 / 橡皮 / 清屏与截屏）
        var toolsStrip = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*,*,*"),
            ColumnSpacing = 8,
            Margin = new Thickness(0, 2, 0, 0)
        };
        (string Label, string Value)[] toolItems =
        [
            ("白板页", $"{totalWhiteboardPages}"),
            ("图形矫正", $"{totalShapesSnapped}"),
            ("橡皮擦", $"{totalEraserUses}"),
            ("清屏/截屏", $"{totalClearCount + totalFreezeCount + totalScreenshotCount}")
        ];
        for (var i = 0; i < toolItems.Length; i++)
        {
            toolsStrip.Children.Add(SetCol(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 7),
                Background = ResolveSubtleSurfaceBrush(),
                Child = new StackPanel
                {
                    Spacing = 2,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = toolItems[i].Value,
                            FontSize = 16,
                            FontWeight = FontWeight.SemiBold,
                            HorizontalAlignment = HorizontalAlignment.Center
                        },
                        new TextBlock
                        {
                            Text = toolItems[i].Label,
                            FontSize = 10.5,
                            Foreground = ResolveSecondaryTextBrush(),
                            HorizontalAlignment = HorizontalAlignment.Center
                        }
                    }
                }
            }, i));
        }

        var toolsCard = CreateBentoCardShell(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                CreateBentoCardHeader(FluentIcons.AppsRegular, "辅助工具"),
                toolsStrip
            }
        });

        grid.Children.Add(SetRow(SetCol(timeCard, 0), 0));
        grid.Children.Add(SetRow(SetCol(overtimeCard, 1), 0));
        grid.Children.Add(SetRow(SetCol(rhythmCard, 0), 1));
        grid.Children.Add(SetRow(SetCol(toolsCard, 1), 1));
        return grid;
    }

    private Border BuildPrimaryTrendCard(
        IReadOnlyList<DailyUsageRecord> days,
        string periodSubtitle,
        int totalStrokes,
        int totalWhiteboard,
        int totalAnnotation,
        int totalActiveSec,
        int totalOvertimeSec,
        int activeDays,
        int totalPptFlips,
        int totalBoothPhotos,
        int totalRollCalls,
        int totalTimerUses,
        int totalInteractions,
        int totalPerfSamples,
        double avgFps,
        double avgLoad,
        int peakLoad)
    {
        var liveSnap = App.CurrentApp.PerformanceTelemetry.GetSnapshot(CurrentSettings.PerformanceCanvasFps);
        var monitorHz = Math.Max(60, liveSnap.MonitorRefreshRateHz);
        var fpsTarget = CurrentSettings.PerformanceCanvasFps > 0
            ? Math.Min(CurrentSettings.PerformanceCanvasFps, monitorHz)
            : monitorHz;
        var fpsReachPct = totalPerfSamples > 0
            ? Math.Clamp((int)Math.Round(avgFps / Math.Max(1, fpsTarget) * 100.0), 0, 100)
            : 0;

        var peakSummary = ResolvePeakHighlight(days, _statsPeriod, _statsMetric);

        var (mainValue, mainUnit, subLine) = _statsMetric switch
        {
            StatsChartMetric.Performance => (
                totalPerfSamples > 0 ? $"{avgFps:0}" : "--",
                "FPS",
                totalPerfSamples > 0
                    ? $"平均负载 {avgLoad:0}% · 峰值负载 {peakLoad}% · 目标帧率达成 {fpsReachPct}%（{totalPerfSamples} 次采样）"
                    : $"当前管线：{liveSnap.ActiveBackendDescription} · 屏幕 {monitorHz} Hz（活跃授课时自动采样）"),
            StatsChartMetric.ActiveMinutes => (
                FormatDurationExact(totalActiveSec),
                string.Empty,
                (_statsPeriod == StatsRangePeriod.Day
                    ? $"{periodSubtitle} · 授课活跃时长"
                    : $"{periodSubtitle} · 活跃 {activeDays}/{days.Count} 天") +
                (totalOvertimeSec > 0 ? $" · 课后延展 {FormatDurationExact(totalOvertimeSec)}" : string.Empty)),
            StatsChartMetric.Interactions => (
                $"{totalInteractions:N0}",
                "次互动",
                $"PPT 翻页 {totalPptFlips} · 展台拍照 {totalBoothPhotos} · 课堂点名 {totalRollCalls}"),
            _ => (
                $"{totalStrokes:N0}",
                "笔",
                $"自由白板 {totalWhiteboard:N0} · 桌面批注 {totalAnnotation:N0}" +
                (totalPerfSamples > 0 ? $" · 平均 {avgFps:0} FPS" : string.Empty))
        };

        var metricTabs = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Top
        };
        (StatsChartMetric Metric, string Label)[] metrics =
        [
            (StatsChartMetric.Strokes, "板书笔画"),
            (StatsChartMetric.Performance, "画布性能"),
            (StatsChartMetric.ActiveMinutes, "活跃时长"),
            (StatsChartMetric.Interactions, "课堂互动")
        ];
        foreach (var m in metrics)
        {
            var captured = m.Metric;
            var selected = captured == _statsMetric;
            var btn = new Button
            {
                Padding = new Thickness(10, 5),
                CornerRadius = new CornerRadius(6),
                Background = selected ? ResolveSubtleSurfaceBrush() : Brushes.Transparent,
                BorderBrush = selected ? ResolveCardStrokeBrush() : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Content = new TextBlock
                {
                    Text = m.Label,
                    FontSize = 12,
                    FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
                    Foreground = selected ? ResolvePrimaryTextBrush() : ResolveSecondaryTextBrush()
                }
            };
            btn.Click += (_, _) =>
            {
                if (_statsMetric == captured) return;
                _statsMetric = captured;
                RenderCurrentPage();
            };
            metricTabs.Children.Add(btn);
        }

        var (primaryBrush, secondaryBrush, renderMode, unitSuffix, fixedMax) = _statsMetric switch
        {
            StatsChartMetric.Performance => (
                (IBrush)new SolidColorBrush(StatsWhiteboardColor),
                (IBrush)new SolidColorBrush(Color.FromArgb(0x88, StatsPptBoothColor.R, StatsPptBoothColor.G, StatsPptBoothColor.B)),
                UsageChartRenderMode.SmoothAreaLine,
                " FPS",
                (double?)Math.Max(60, Math.Ceiling(Math.Max(fpsTarget, avgFps) / 30.0) * 30.0)),
            StatsChartMetric.ActiveMinutes => (
                (IBrush)new SolidColorBrush(StatsAnnotationColor),
                (IBrush)new SolidColorBrush(StatsWhiteboardColor),
                UsageChartRenderMode.StackedBar,
                "分",
                (double?)null),
            StatsChartMetric.Interactions => (
                (IBrush)new SolidColorBrush(StatsRollTimerColor),
                (IBrush)new SolidColorBrush(StatsPptBoothColor),
                UsageChartRenderMode.StackedBar,
                "次",
                (double?)null),
            _ => (
                (IBrush)new SolidColorBrush(StatsWhiteboardColor),
                (IBrush)new SolidColorBrush(StatsAnnotationColor),
                UsageChartRenderMode.StackedBar,
                "笔",
                (double?)null)
        };

        var chart = new UsageBarChartControl
        {
            Height = 204,
            Margin = new Thickness(0, 6, 0, 4),
            RenderMode = renderMode,
            Items = BuildChartItems(days, _statsPeriod, _statsMetric),
            PrimaryBarBrush = primaryBrush,
            SecondaryBarBrush = secondaryBrush,
            EmptySlotBrush = new SolidColorBrush(IsDarkTheme ? Color.Parse("#1EFFFFFF") : Color.Parse("#14000000")),
            GridLineBrush = ResolveCardStrokeBrush(),
            AxisTextBrush = ResolveSecondaryTextBrush(),
            IsDarkTheme = IsDarkTheme,
            UnitSuffix = unitSuffix,
            FixedMaxScale = fixedMax
        };

        var legend = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            VerticalAlignment = VerticalAlignment.Center
        };
        switch (_statsMetric)
        {
            case StatsChartMetric.Performance:
                legend.Children.Add(CreateLegendDot(new SolidColorBrush(StatsWhiteboardColor), "平均渲染帧率 (FPS)"));
                legend.Children.Add(CreateLegendDot(new SolidColorBrush(StatsPptBoothColor), "相对渲染负载"));
                break;
            case StatsChartMetric.ActiveMinutes:
                legend.Children.Add(CreateLegendDot(new SolidColorBrush(StatsAnnotationColor), "授课活跃分钟"));
                break;
            case StatsChartMetric.Interactions:
                legend.Children.Add(CreateLegendDot(new SolidColorBrush(StatsRollTimerColor), "课堂点名"));
                legend.Children.Add(CreateLegendDot(new SolidColorBrush(StatsPptBoothColor), "PPT 翻页 / 展台拍照"));
                break;
            default:
                legend.Children.Add(CreateLegendDot(new SolidColorBrush(StatsWhiteboardColor), "自由白板"));
                legend.Children.Add(CreateLegendDot(new SolidColorBrush(StatsAnnotationColor), "桌面批注"));
                break;
        }

        var peakBadge = new TextBlock
        {
            Text = peakSummary,
            FontSize = 11.5,
            Foreground = ResolveSecondaryTextBrush(),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        var footerStrip = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*,*,*"),
            Margin = new Thickness(0, 10, 0, 0)
        };
        (string Label, string Value, Color Dot)[] stripItems =
        [
            ("自由白板", $"{totalWhiteboard:N0} 笔", StatsWhiteboardColor),
            ("桌面批注", $"{totalAnnotation:N0} 笔", StatsAnnotationColor),
            ("PPT / 展台", $"{totalPptFlips} 翻页 · {totalBoothPhotos} 拍", StatsPptBoothColor),
            ("点名 / 计时", $"{totalRollCalls} 点名 · {totalTimerUses} 计时", StatsRollTimerColor)
        ];
        for (var i = 0; i < stripItems.Length; i++)
        {
            var cell = new Border
            {
                BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0),
                BorderBrush = ResolveCardStrokeBrush(),
                Padding = new Thickness(i == 0 ? 0 : 14, 2, 10, 2),
                Child = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 6,
                            Children =
                            {
                                new Border
                                {
                                    Width = 7,
                                    Height = 7,
                                    CornerRadius = new CornerRadius(3.5),
                                    Background = new SolidColorBrush(stripItems[i].Dot),
                                    VerticalAlignment = VerticalAlignment.Center
                                },
                                new TextBlock
                                {
                                    Text = stripItems[i].Label,
                                    FontSize = 11.5,
                                    Foreground = ResolveSecondaryTextBrush()
                                }
                            }
                        },
                        new TextBlock
                        {
                            Text = stripItems[i].Value,
                            FontSize = 15,
                            FontWeight = FontWeight.SemiBold,
                            TextTrimming = TextTrimming.CharacterEllipsis
                        }
                    }
                }
            };
            footerStrip.Children.Add(SetCol(cell, i));
        }

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 6,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    Children =
                    {
                        new StackPanel
                        {
                            Spacing = 3,
                            Children =
                            {
                                new StackPanel
                                {
                                    Orientation = Orientation.Horizontal,
                                    Spacing = 6,
                                    Children =
                                    {
                                        new TextBlock { Text = mainValue, FontSize = 32, FontWeight = FontWeight.SemiBold },
                                        new TextBlock
                                        {
                                            Text = mainUnit,
                                            FontSize = 14,
                                            Foreground = ResolveSecondaryTextBrush(),
                                            VerticalAlignment = VerticalAlignment.Bottom,
                                            Margin = new Thickness(0, 0, 0, 6)
                                        }
                                    }
                                },
                                new TextBlock
                                {
                                    Text = subLine,
                                    FontSize = 12,
                                    Foreground = ResolveSecondaryTextBrush(),
                                    TextWrapping = TextWrapping.Wrap
                                }
                            }
                        },
                        SetCol(metricTabs, 1)
                    }
                },
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,*"),
                    Margin = new Thickness(0, 6, 0, 0),
                    Children =
                    {
                        legend,
                        SetCol(peakBadge, 1)
                    }
                },
                chart,
                new Border
                {
                    Height = 1,
                    Background = ResolveCardStrokeBrush(),
                    Margin = new Thickness(0, 4, 0, 0)
                },
                footerStrip
            }
        });
    }

    private StackPanel BuildStatsPeriodToolbar(string periodTitle)
    {
        var wrap = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center
        };

        var segPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        (StatsRangePeriod Period, string Label)[] segs =
        [
            (StatsRangePeriod.Day, "日"),
            (StatsRangePeriod.Week, "周"),
            (StatsRangePeriod.Month, "月"),
            (StatsRangePeriod.Year, "年")
        ];
        foreach (var seg in segs)
        {
            var captured = seg.Period;
            var selected = captured == _statsPeriod;
            var btn = new Button
            {
                MinWidth = 34,
                Padding = new Thickness(10, 5),
                CornerRadius = new CornerRadius(5),
                Background = selected ? ResolveSubtleSurfaceBrush() : Brushes.Transparent,
                BorderBrush = selected ? ResolveCardStrokeBrush() : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Content = new TextBlock
                {
                    Text = seg.Label,
                    FontSize = 12,
                    FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
                    Foreground = selected ? ResolvePrimaryTextBrush() : ResolveSecondaryTextBrush(),
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            };
            btn.Click += (_, _) =>
            {
                if (_statsPeriod == captured) return;
                _statsPeriod = captured;
                _statsPeriodOffset = 0;
                RenderCurrentPage();
            };
            segPanel.Children.Add(btn);
        }

        wrap.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(3),
            Background = ResolveCardBackgroundBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            Child = segPanel
        });

        var prevBtn = new Button
        {
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Background = ResolveCardBackgroundBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            Content = CreateIconText(FluentIcons.ChevronLeftRegular, 12.5)
        };
        prevBtn.Click += (_, _) =>
        {
            _statsPeriodOffset--;
            RenderCurrentPage();
        };

        var nextBtn = new Button
        {
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            IsEnabled = _statsPeriodOffset < 0,
            Opacity = _statsPeriodOffset < 0 ? 1.0 : 0.38,
            Background = ResolveCardBackgroundBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            Content = CreateIconText(FluentIcons.ChevronRightRegular, 12.5)
        };
        nextBtn.Click += (_, _) =>
        {
            if (_statsPeriodOffset < 0)
            {
                _statsPeriodOffset++;
                RenderCurrentPage();
            }
        };

        wrap.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                prevBtn,
                new TextBlock
                {
                    Text = periodTitle,
                    FontSize = 12,
                    FontWeight = FontWeight.Medium,
                    Foreground = ResolveSecondaryTextBrush(),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0)
                },
                nextBtn
            }
        });

        return wrap;
    }

    private Border BuildDistributionRingCard(
        int whiteboardStrokes,
        int annotationStrokes,
        int pptFlips,
        int boothPhotos,
        int rollCalls,
        int timerUses,
        int perfSamples,
        double avgFps,
        double avgLoad,
        int peakLoad)
    {
        var pptBooth = pptFlips + boothPhotos;
        var rollTimer = rollCalls + timerUses;
        var totalUnits = whiteboardStrokes + annotationStrokes + pptBooth + rollTimer;
        var denom = Math.Max(1, totalUnits);

        var donut = new SmoothDonutRingControl
        {
            Width = 112,
            Height = 112,
            Slices =
            [
                new DonutSliceItem("自由白板", whiteboardStrokes, StatsWhiteboardColor),
                new DonutSliceItem("桌面批注", annotationStrokes, StatsAnnotationColor),
                new DonutSliceItem("PPT 与展台", pptBooth, StatsPptBoothColor),
                new DonutSliceItem("点名与计时", rollTimer, StatsRollTimerColor)
            ],
            TrackBrush = ResolveDialTrackBrush(),
            PrimaryTextBrush = ResolvePrimaryTextBrush(),
            SecondaryTextBrush = ResolveSecondaryTextBrush(),
            CenterValueText = $"{totalUnits:N0}",
            CenterSubtitleText = "总记录",
            VerticalAlignment = VerticalAlignment.Center
        };

        string FormatShare(int value, string unit)
        {
            var pct = totalUnits > 0 ? (int)Math.Round(100.0 * value / denom) : 0;
            return $"{value:N0} {unit} · {pct}%";
        }

        // 右侧占比条与左侧环形扇区严格共用 value / total 比例，悬停环弧可同步查看百分比
        var rows = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        rows.Children.Add(BuildProportionalShareRow("自由白板", FormatShare(whiteboardStrokes, "笔"), (double)whiteboardStrokes / denom, StatsWhiteboardColor));
        rows.Children.Add(BuildProportionalShareRow("桌面批注", FormatShare(annotationStrokes, "笔"), (double)annotationStrokes / denom, StatsAnnotationColor));
        rows.Children.Add(BuildProportionalShareRow("PPT 与展台", FormatShare(pptBooth, "次"), (double)pptBooth / denom, StatsPptBoothColor));
        rows.Children.Add(BuildProportionalShareRow("点名与计时", FormatShare(rollTimer, "次"), (double)rollTimer / denom, StatsRollTimerColor));

        var perfPill = perfSamples > 0
            ? CreateStatusPill($"{avgFps:0} FPS · 负载 {avgLoad:0}%", avgLoad >= 80 ? Color.Parse("#FFDC2626") : (avgLoad >= 55 ? Color.Parse("#FFD97706") : Color.Parse("#FF10B981")), showDot: false)
            : CreateStatusPill("待性能采样", Color.Parse("#FF767676"), showDot: false);

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                CreateBentoCardHeader(FluentIcons.DataPieRegular, "工具使用分布", perfPill),
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,20,*"),
                    Margin = new Thickness(2, 4, 0, 2),
                    Children =
                    {
                        donut,
                        SetCol(rows, 2)
                    }
                },
                new TextBlock
                {
                    Text = "悬停色环可查看单项占比；右上角实时反映本周期画布平均帧率与负载。",
                    FontSize = 11,
                    Foreground = ResolveSecondaryTextBrush()
                }
            }
        });
    }

    private StackPanel BuildProportionalShareRow(string label, string valueText, double ratio, Color barColor)
    {
        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,6,*,Auto"),
                    Children =
                    {
                        new Border
                        {
                            Width = 7,
                            Height = 7,
                            CornerRadius = new CornerRadius(3.5),
                            Background = new SolidColorBrush(barColor),
                            VerticalAlignment = VerticalAlignment.Center
                        },
                        SetCol(new TextBlock { Text = label, FontSize = 12, Foreground = ResolveSecondaryTextBrush(), VerticalAlignment = VerticalAlignment.Center }, 2),
                        SetCol(new TextBlock { Text = valueText, FontSize = 12, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center }, 3)
                    }
                },
                CreateResponsiveProgressBar(ratio, barColor, height: 4.5)
            }
        };
    }

    private Border CreateResponsiveProgressBar(double ratio, Color fillColor, double height)
    {
        var clamped = Math.Clamp(ratio, 0.0, 1.0);
        var radius = height * 0.5;
        var track = new Border
        {
            Height = height,
            CornerRadius = new CornerRadius(radius),
            Background = new SolidColorBrush(IsDarkTheme ? Color.Parse("#1CFFFFFF") : Color.Parse("#14000000")),
            ClipToBounds = true
        };

        if (clamped > 0.001)
        {
            var effective = Math.Clamp(clamped, 0.04, 1.0);
            var barGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions
                {
                    new ColumnDefinition(effective, GridUnitType.Star),
                    new ColumnDefinition(Math.Max(0.0001, 1.0 - effective), GridUnitType.Star)
                }
            };
            barGrid.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(radius),
                Background = new SolidColorBrush(fillColor)
            });
            track.Child = barGrid;
        }

        return track;
    }

    private StackPanel CreateLegendDot(IBrush brush, string text) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Background = brush,
                VerticalAlignment = VerticalAlignment.Center
            },
            new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                Foreground = ResolveSecondaryTextBrush(),
                VerticalAlignment = VerticalAlignment.Center
            }
        }
    };

    private Border BuildLessonBreakdownCard(IReadOnlyList<DailyUsageRecord> days)
    {
        var aggregated = days
            .SelectMany(d => d.Lessons)
            .GroupBy(l => (l.SubjectName, l.FromHostSchedule))
            .Select(g =>
            {
                var samples = g.Sum(x => x.PerformanceSamples);
                return new
                {
                    SubjectName = g.Key.SubjectName,
                    FromHost = g.Key.FromHostSchedule,
                    Strokes = g.Sum(x => x.TotalStrokes),
                    ActiveSeconds = g.Sum(x => x.ActiveSeconds),
                    OvertimeSeconds = g.Sum(x => x.OvertimeSeconds),
                    PptFlips = g.Sum(x => x.PptFlips),
                    BoothPhotos = g.Sum(x => x.BoothPhotos),
                    RollCalls = g.Sum(x => x.RollCalls),
                    Samples = samples,
                    AvgFps = samples > 0 ? g.Sum(x => x.TotalFpsSampled) / samples : 0,
                    AvgLoad = samples > 0 ? g.Sum(x => x.TotalLoadPercentSampled) / samples : 0
                };
            })
            .OrderByDescending(x => x.Strokes)
            .ThenByDescending(x => x.RollCalls)
            .ThenByDescending(x => x.ActiveSeconds)
            .Take(5)
            .ToList();

        var busConnected = App.CurrentApp.FabricBus.IsConnected;
        var currentSubject = App.CurrentApp.FabricBus.LatestLessons?.CurrentSubjectName;
        var linkPill = busConnected
            ? CreateStatusPill(string.IsNullOrWhiteSpace(currentSubject) ? "已联动课表" : $"当前：{currentSubject}", Color.Parse("#FF10B981"))
            : CreateStatusPill("本地自由授课", Color.Parse("#FF767676"), showDot: false);

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(CreateBentoCardHeader(FluentIcons.PlugConnectedRegular, "按课程统计（ClassFabric）", linkPill));

        if (aggregated.Count == 0)
        {
            body.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 16),
                Background = ResolveSubtleSurfaceBrush(),
                Child = new TextBlock
                {
                    Text = "本周期暂无分课程记录。批注、白板书写或联机 ClassFabric 课表上课时将自动按每节课统计笔画与渲染性能。",
                    FontSize = 12,
                    Foreground = ResolveSecondaryTextBrush(),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }
        else
        {
            var maxScore = Math.Max(1, aggregated.Max(a => Math.Max(a.Strokes, a.RollCalls)));
            foreach (var lesson in aggregated)
            {
                var perfText = lesson.Samples > 0
                    ? $"{lesson.AvgFps:0} FPS · 负载 {lesson.AvgLoad:0}%"
                    : "待采样";
                var perfColor = lesson.Samples == 0
                    ? Color.Parse("#FF767676")
                    : (lesson.AvgLoad >= 80 ? Color.Parse("#FFDC2626") : (lesson.AvgLoad >= 55 ? Color.Parse("#FFD97706") : Color.Parse("#FF10B981")));

                var activeLabel = FormatDurationExact(lesson.ActiveSeconds);
                var overtimeSuffix = lesson.OvertimeSeconds > 0
                    ? $" · 延展 {FormatDurationExact(lesson.OvertimeSeconds)}"
                    : string.Empty;
                var ratio = (double)Math.Max(lesson.Strokes, lesson.RollCalls) / maxScore;

                body.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(11, 9),
                    Background = ResolveSubtleSurfaceBrush(),
                    Child = new StackPanel
                    {
                        Spacing = 6,
                        Children =
                        {
                            new Grid
                            {
                                ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                                Children =
                                {
                                    new StackPanel
                                    {
                                        Orientation = Orientation.Horizontal,
                                        Spacing = 7,
                                        VerticalAlignment = VerticalAlignment.Center,
                                        Children =
                                        {
                                            new TextBlock { Text = lesson.SubjectName, FontSize = 13, FontWeight = FontWeight.SemiBold },
                                            new TextBlock
                                            {
                                                Text = $"{lesson.Strokes:N0} 笔",
                                                FontSize = 12,
                                                Foreground = ResolveSecondaryTextBrush(),
                                                VerticalAlignment = VerticalAlignment.Center
                                            }
                                        }
                                    },
                                    SetCol(CreateStatusPill(perfText, perfColor, showDot: false), 1)
                                }
                            },
                            CreateResponsiveProgressBar(ratio, StatsWhiteboardColor, height: 4),
                            new TextBlock
                            {
                                Text = $"活跃 {activeLabel}{overtimeSuffix} · 翻页 {lesson.PptFlips} · 拍照 {lesson.BoothPhotos} · 点名 {lesson.RollCalls}" + (lesson.FromHost ? " · ClassFabric 课表" : string.Empty),
                                FontSize = 11,
                                Foreground = ResolveSecondaryTextBrush(),
                                TextTrimming = TextTrimming.CharacterEllipsis
                            }
                        }
                    }
                });
            }
        }

        return CreateBentoCardShell(body);
    }

    private static bool IsDayActive(DailyUsageRecord d) =>
        d.TotalStrokes > 0 || d.ActiveSeconds > 0 || d.RollCalls > 0 || d.PptFlips > 0 || d.BoothPhotos > 0;

    private static int ComputeLongestActiveStreak(IReadOnlyList<DailyUsageRecord> days)
    {
        var best = 0;
        var cur = 0;
        foreach (var d in days)
        {
            if (IsDayActive(d))
            {
                cur++;
                if (cur > best) best = cur;
            }
            else
            {
                cur = 0;
            }
        }
        return best;
    }

    private static string ResolveGoldenHourLabel(IReadOnlyList<DailyUsageRecord> days)
    {
        var hourScores = new int[24];
        foreach (var d in days)
        {
            foreach (var h in d.Hours)
            {
                if (h.Hour is >= 0 and < 24)
                {
                    hourScores[h.Hour] += h.WhiteboardStrokes + h.AnnotationStrokes + (h.ActiveSeconds / 30) + h.RollCalls * 2 + h.PptFlips;
                }
            }
        }

        var bestHour = -1;
        var bestScore = 0;
        for (var i = 0; i < 24; i++)
        {
            if (hourScores[i] > bestScore)
            {
                bestScore = hourScores[i];
                bestHour = i;
            }
        }

        return bestHour >= 0 ? $"{bestHour:00}:00 — {(bestHour + 1) % 24:00}:00" : "暂无记录";
    }

    private static string ResolvePeakHighlight(IReadOnlyList<DailyUsageRecord> days, StatsRangePeriod period, StatsChartMetric metric)
    {
        if (days.Count == 0) return "悬停图表查看分项明细";

        if (period == StatsRangePeriod.Day)
        {
            var hours = days[0].Hours;
            if (hours.Count == 0) return "悬停图表查看分时明细";

            if (metric == StatsChartMetric.Performance)
            {
                var sampled = hours.Where(h => h.PerformanceSamples > 0).ToList();
                if (sampled.Count == 0) return "尚无分时性能采样";
                var hottest = sampled.OrderByDescending(h => h.PeakLoadPercent).First();
                return $"负载峰值时段 {hottest.Hour:00}:00 · {hottest.PeakLoadPercent}%";
            }

            var topH = hours.OrderByDescending(h => h.AnnotationStrokes + h.WhiteboardStrokes + h.RollCalls).First();
            var strokes = topH.AnnotationStrokes + topH.WhiteboardStrokes;
            return strokes > 0 ? $"书写高峰 {topH.Hour:00}:00 · {strokes} 笔" : "悬停图表查看分时明细";
        }

        if (metric == StatsChartMetric.Performance)
        {
            var sampled = days.Where(d => d.PerformanceSamples > 0).ToList();
            if (sampled.Count == 0) return "尚无性能采样记录";
            var hottest = sampled.OrderByDescending(d => d.PeakLoadPercent).First();
            return $"周期峰值负载 {hottest.DateIso[5..]} · {hottest.PeakLoadPercent}%";
        }

        var topDay = days.OrderByDescending(d => d.TotalStrokes).First();
        return topDay.TotalStrokes > 0 ? $"最高产日 {topDay.DateIso[5..]} · {topDay.TotalStrokes:N0} 笔" : "悬停图表查看每日明细";
    }

    private static (DateOnly Start, DateOnly End, string Title, string Subtitle) ResolveStatsPeriodRange(
        DateOnly today,
        StatsRangePeriod period,
        int offset)
    {
        switch (period)
        {
            case StatsRangePeriod.Day:
                var targetDay = today.AddDays(offset);
                return (
                    targetDay,
                    targetDay,
                    offset == 0 ? "今日" : (offset == -1 ? "昨日" : targetDay.ToString("M月d日")),
                    targetDay.ToString("yyyy年M月d日 · dddd"));

            case StatsRangePeriod.Year:
                var targetYear = today.Year + offset;
                return (
                    new DateOnly(targetYear, 1, 1),
                    new DateOnly(targetYear, 12, 31),
                    $"{targetYear} 年",
                    $"{targetYear} 年 1 月 — 12 月");

            case StatsRangePeriod.Month:
                var firstOfMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(offset);
                var lastOfMonth = firstOfMonth.AddMonths(1).AddDays(-1);
                return (
                    firstOfMonth,
                    lastOfMonth,
                    offset == 0 ? "本月" : firstOfMonth.ToString("yyyy年M月"),
                    $"{firstOfMonth:yyyy年M月1日} — {lastOfMonth:M月d日}");

            default:
                var endOfWeek = today.AddDays(offset * 7);
                var startOfWeek = endOfWeek.AddDays(-6);
                return (
                    startOfWeek,
                    endOfWeek,
                    offset == 0 ? "近 7 天" : $"{startOfWeek:M月d日} 周",
                    $"{startOfWeek:yyyy年M月d日} — {endOfWeek:M月d日}");
        }
    }

    private static IReadOnlyList<UsageBarChartItem> BuildChartItems(
        IReadOnlyList<DailyUsageRecord> days,
        StatsRangePeriod period,
        StatsChartMetric metric)
    {
        if (period == StatsRangePeriod.Day && days.Count > 0)
        {
            var day = days[0];
            var byHour = day.Hours.ToDictionary(h => h.Hour);
            var list = new List<UsageBarChartItem>(24);
            for (var h = 0; h < 24; h++)
            {
                byHour.TryGetValue(h, out var bucket);
                var wb = bucket?.WhiteboardStrokes ?? 0;
                var an = bucket?.AnnotationStrokes ?? 0;
                var mins = Math.Round((bucket?.ActiveSeconds ?? 0) / 60.0, 1);
                var inter = (bucket?.PptFlips ?? 0) + (bucket?.BoothPhotos ?? 0) + (bucket?.RollCalls ?? 0);
                var fps = bucket?.AverageFps ?? 0;
                var load = bucket?.AverageLoadPercent ?? 0;
                var peak = bucket?.PeakLoadPercent ?? 0;

                var (p, s) = metric switch
                {
                    StatsChartMetric.Performance => (fps, load),
                    StatsChartMetric.ActiveMinutes => (mins, 0.0),
                    StatsChartMetric.Interactions => ((double)(bucket?.RollCalls ?? 0), (double)((bucket?.PptFlips ?? 0) + (bucket?.BoothPhotos ?? 0))),
                    _ => ((double)wb, (double)an)
                };

                var title = $"{h:00}:00 — {h:00}:59";
                var detail = metric == StatsChartMetric.Performance
                    ? (bucket is { PerformanceSamples: > 0 } ? $"平均 {fps:0} FPS · 均载 {load:0}% · 峰值 {peak}%" : "该时段无性能采样")
                    : $"白板 {wb} 笔 · 批注 {an} 笔 · 活跃 {FormatDurationExact(bucket?.ActiveSeconds ?? 0)} · 互动 {inter}";
                list.Add(new UsageBarChartItem($"{h:00}", h % 4 == 0, p, s, title, detail));
            }
            return list;
        }

        if (period == StatsRangePeriod.Year)
        {
            var yearVal = days.Count > 0 && DateOnly.TryParse(days[0].DateIso, out var firstDt)
                ? firstDt.Year
                : DateTime.Now.Year;
            var byMonth = days
                .GroupBy(d => DateOnly.TryParse(d.DateIso, out var dt) ? dt.Month : 0)
                .ToDictionary(g => g.Key, g => g.ToList());

            var monthsList = new List<UsageBarChartItem>(12);
            for (var m = 1; m <= 12; m++)
            {
                byMonth.TryGetValue(m, out var mDays);
                mDays ??= [];
                var wb = mDays.Sum(x => x.WhiteboardStrokes);
                var an = mDays.Sum(x => x.AnnotationStrokes);
                var activeSec = mDays.Sum(x => x.ActiveSeconds);
                var overtimeSec = mDays.Sum(x => x.OvertimeSeconds);
                var activeMins = Math.Round(activeSec / 60.0, 1);
                var roll = mDays.Sum(x => x.RollCalls);
                var pptBooth = mDays.Sum(x => x.PptFlips + x.BoothPhotos);
                var perfSamples = mDays.Sum(x => x.PerformanceSamples);
                var avgFps = perfSamples > 0 ? mDays.Sum(x => x.TotalFpsSampled) / perfSamples : 0;
                var avgLoad = perfSamples > 0 ? mDays.Sum(x => x.TotalLoadPercentSampled) / perfSamples : 0;
                var peakLoad = mDays.Count > 0 ? mDays.Max(x => x.PeakLoadPercent) : 0;

                var (p, s) = metric switch
                {
                    StatsChartMetric.Performance => (avgFps, avgLoad),
                    StatsChartMetric.ActiveMinutes => (activeMins, 0.0),
                    StatsChartMetric.Interactions => ((double)roll, (double)pptBooth),
                    _ => ((double)wb, (double)an)
                };

                var title = $"{yearVal}年{m}月";
                var detail = metric == StatsChartMetric.Performance
                    ? (perfSamples > 0 ? $"均帧 {avgFps:0} FPS · 均载 {avgLoad:0}% · 峰值 {peakLoad}%" : "当月无性能采样")
                    : $"白板 {wb:N0} · 批注 {an:N0} · 活跃 {FormatDurationExact(activeSec)}" +
                      (overtimeSec > 0 ? $" · 延展 {FormatDurationExact(overtimeSec)}" : string.Empty);
                monthsList.Add(new UsageBarChartItem($"{m}月", true, p, s, title, detail));
            }

            return monthsList;
        }

        var result = new List<UsageBarChartItem>(days.Count);
        for (var i = 0; i < days.Count; i++)
        {
            var d = days[i];
            var parsed = DateOnly.TryParse(d.DateIso, out var dt) ? dt : DateOnly.FromDateTime(DateTime.Now);
            var mins = Math.Round(d.ActiveSeconds / 60.0, 1);
            var inter = d.PptFlips + d.BoothPhotos + d.RollCalls;

            var (p, s) = metric switch
            {
                StatsChartMetric.Performance => (d.AverageFps, d.AverageLoadPercent),
                StatsChartMetric.ActiveMinutes => (mins, 0.0),
                StatsChartMetric.Interactions => ((double)d.RollCalls, (double)(d.PptFlips + d.BoothPhotos)),
                _ => ((double)d.WhiteboardStrokes, (double)d.AnnotationStrokes)
            };

            var showLabel = period == StatsRangePeriod.Week || i == 0 || i == days.Count - 1 || parsed.Day % 7 == 1;
            var axisText = period == StatsRangePeriod.Week ? parsed.ToString("M/d") : parsed.Day.ToString();
            var title = parsed.ToString("yyyy年M月d日");
            var detail = metric == StatsChartMetric.Performance
                ? (d.PerformanceSamples > 0 ? $"平均 {d.AverageFps:0} FPS · 均载 {d.AverageLoadPercent:0}% · 峰值 {d.PeakLoadPercent}%" : "当日无性能采样")
                : $"白板 {d.WhiteboardStrokes} · 批注 {d.AnnotationStrokes} · 活跃 {FormatDurationExact(d.ActiveSeconds)} · 互动 {inter}" +
                  (d.OvertimeSeconds > 0 ? $" · 延展 {FormatDurationExact(d.OvertimeSeconds)}" : string.Empty);
            result.Add(new UsageBarChartItem(axisText, showLabel, p, s, title, detail));
        }

        return result;
    }

    private static string FormatDurationExact(int totalSeconds)
    {
        if (totalSeconds <= 0)
        {
            return "0 分钟";
        }

        if (totalSeconds < 60)
        {
            return $"{totalSeconds} 秒";
        }

        var totalMinutes = (int)Math.Round(totalSeconds / 60.0);
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (hours > 0 && minutes > 0)
        {
            return $"{hours} 小时 {minutes} 分钟";
        }

        return hours > 0 ? $"{hours} 小时" : $"{minutes} 分钟";
    }
}
