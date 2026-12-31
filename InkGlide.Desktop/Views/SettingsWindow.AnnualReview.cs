using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Services;
using InkGlide.Desktop.Controls;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 独立「年度教学回顾」子页：全景呈现 365 天日历热力图、24 小时授课作息、工具构成、主力学科、画布成绩单与里程碑徽章墙。
/// </summary>
public sealed partial class SettingsWindow
{
    private void BuildAnnualReviewSubPage(StackPanel host, StackPanel headerActions)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var year = Math.Clamp(_annualReviewYear, 2024, today.Year);
        _annualReviewYear = year;

        var startDate = new DateOnly(year, 1, 1);
        var endDate = new DateOnly(year, 12, 31);
        var days = App.CurrentApp.UsageStats.GetRangeSnapshot(startDate, endDate);
        var meta = App.CurrentApp.UsageStats.GetOverviewMetadata();
        var liveSnap = App.CurrentApp.PerformanceTelemetry.GetSnapshot(CurrentSettings.PerformanceCanvasFps);

        var totalWhiteboard = days.Sum(d => d.WhiteboardStrokes);
        var totalAnnotation = days.Sum(d => d.AnnotationStrokes);
        var totalStrokes = totalWhiteboard + totalAnnotation;
        var totalWhiteboardPages = days.Sum(d => d.WhiteboardPages);
        var totalActiveSec = days.Sum(d => d.ActiveSeconds);
        var totalOvertimeSec = days.Sum(d => d.OvertimeSeconds);
        var totalOvertimeEvents = days.Sum(d => d.OvertimeEvents);
        var totalPptSessions = days.Sum(d => d.PptSessions);
        var totalPptFlips = days.Sum(d => d.PptFlips);
        var totalBoothSessions = days.Sum(d => d.BoothSessions);
        var totalBoothPhotos = days.Sum(d => d.BoothPhotos);
        var totalRollCalls = days.Sum(d => d.RollCalls);
        var totalTimerUses = days.Sum(d => d.TimerUses);
        var totalShapesSnapped = days.Sum(d => d.ShapesSnapped);
        var totalEraserUses = days.Sum(d => d.EraserUses);
        var totalClearCount = days.Sum(d => d.ClearScreenCount);
        var totalFreezeCount = days.Sum(d => d.FreezeCount);
        var totalScreenshotCount = days.Sum(d => d.ScreenshotCount);
        var totalInteractions = totalRollCalls + totalPptFlips + totalBoothPhotos + totalTimerUses;

        var activeDays = days.Count(IsDayActive);
        var longestStreak = ComputeLongestActiveStreak(days);
        var totalPerfSamples = days.Sum(d => d.PerformanceSamples);
        var avgFps = totalPerfSamples > 0 ? days.Sum(d => d.TotalFpsSampled) / totalPerfSamples : 0;
        var avgLoad = totalPerfSamples > 0 ? days.Sum(d => d.TotalLoadPercentSampled) / totalPerfSamples : 0;
        var peakLoad = days.Count > 0 ? days.Max(d => d.PeakLoadPercent) : 0;

        var monitorHz = Math.Max(60, liveSnap.MonitorRefreshRateHz);
        var fpsTarget = CurrentSettings.PerformanceCanvasFps > 0
            ? Math.Min(CurrentSettings.PerformanceCanvasFps, monitorHz)
            : monitorHz;
        var fpsReachPct = totalPerfSamples > 0
            ? Math.Clamp((int)Math.Round(avgFps / Math.Max(1, fpsTarget) * 100.0), 0, 100)
            : 0;

        var installedLocal = meta.FirstInstalledUtc.ToLocalTime();
        var installedDays = Math.Max(1, (today.DayNumber - DateOnly.FromDateTime(installedLocal.DateTime).DayNumber) + 1);
        var uptimeSec = (int)Math.Min(int.MaxValue, Math.Max(meta.TotalAppRunSeconds, totalActiveSec));

        // 顶部年份切换器与复制摘要操作（仅展示存在真实数据的年份，绝不伪造未安装前的空年份）
        BuildAnnualReviewHeaderActions(
            headerActions,
            today,
            year,
            meta,
            installedDays,
            installedLocal,
            activeDays,
            longestStreak,
            totalStrokes,
            totalActiveSec,
            totalOvertimeSec,
            totalInteractions,
            avgFps);

        // 1. 年度封面与关键词画像卡
        var (keywordTitle, keywordDesc, keywordColor) = ResolveAnnualKeyword(
            totalStrokes, totalWhiteboard, totalAnnotation, totalInteractions, totalShapesSnapped, totalOvertimeEvents, activeDays);

        host.Children.Add(BuildAnnualCoverCard(
            year,
            keywordTitle,
            keywordDesc,
            keywordColor,
            installedDays,
            installedLocal,
            activeDays,
            totalActiveSec,
            totalStrokes,
            uptimeSec));

        // 2. 四宫格年度核心成就（含黑板换算与精确时分）
        host.Children.Add(BuildAnnualHighlightsGrid(
            totalActiveSec,
            uptimeSec,
            activeDays,
            longestStreak,
            totalStrokes,
            totalWhiteboardPages,
            totalInteractions,
            totalRollCalls,
            totalPptFlips,
            totalBoothPhotos,
            totalTimerUses,
            totalOvertimeSec,
            totalOvertimeEvents));

        // 3. 全年 365 天课堂活跃热力图
        host.Children.Add(BuildAnnualCalendarHeatmapCard(year, days, activeDays, longestStreak, totalStrokes));

        // 4. 全年 24 小时授课作息图与早/午/晚分布
        host.Children.Add(BuildAnnualHourlyRhythmCard(days));

        // 5. 双列全景洞察：左（工具构成平滑环 + 辅助操作） / 右（年度主力学科榜 TOP 5）
        var dualGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*"),
            ColumnSpacing = 12
        };
        dualGrid.Children.Add(SetCol(BuildAnnualToolCompositionCard(
            totalWhiteboard,
            totalAnnotation,
            totalPptFlips,
            totalBoothPhotos,
            totalRollCalls,
            totalTimerUses,
            totalWhiteboardPages,
            totalShapesSnapped,
            totalEraserUses,
            totalClearCount,
            totalFreezeCount,
            totalScreenshotCount,
            totalPptSessions,
            totalBoothSessions), 0));
        dualGrid.Children.Add(SetCol(BuildAnnualTopSubjectsCard(days), 1));
        host.Children.Add(dualGrid);

        // 6. 年度画布护航成绩单
        host.Children.Add(BuildAnnualPerformanceReportCard(
            totalPerfSamples, avgFps, avgLoad, peakLoad, fpsReachPct, monitorHz, liveSnap.ActiveBackendDescription));

        // 7. 本年度已点亮的课堂成就（联动完整成就系统）
        host.Children.Add(BuildAnnualBadgesCard(days));

        PlayAnnualReviewEntranceAnimation(host);
    }

    private sealed class EntranceAnimEntry
    {
        public required Control Element { get; init; }
        public required TranslateTransform Translate { get; init; }
        public required double DelayMs { get; init; }
    }

    private readonly List<EntranceAnimEntry> _annualEntranceEntries = [];
    private TimeSpan? _annualEntranceStart;
    private bool _annualEntranceRunning;

    private void PlayAnnualReviewEntranceAnimation(StackPanel host)
    {
        _annualEntranceEntries.Clear();
        _annualEntranceStart = null;
        _annualEntranceRunning = false;

        if (!CurrentSettings.AnimationsEnabled || host.Children.Count == 0)
        {
            return;
        }

        for (var i = 0; i < host.Children.Count; i++)
        {
            if (host.Children[i] is not Control ctrl) continue;
            var translate = new TranslateTransform(0, 14);
            ctrl.RenderTransform = translate;
            ctrl.Opacity = 0;
            _annualEntranceEntries.Add(new EntranceAnimEntry
            {
                Element = ctrl,
                Translate = translate,
                DelayMs = i * 48.0
            });
        }

        if (_annualEntranceEntries.Count > 0)
        {
            _annualEntranceRunning = true;
            TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnAnnualEntranceFrame);
        }
    }

    private void OnAnnualEntranceFrame(TimeSpan frameTime)
    {
        if (!_annualEntranceRunning || _annualEntranceEntries.Count == 0)
        {
            _annualEntranceRunning = false;
            return;
        }

        _annualEntranceStart ??= frameTime;
        var elapsedMs = (frameTime - _annualEntranceStart.Value).TotalMilliseconds;
        const double itemDurationMs = 320.0;
        var allDone = true;

        foreach (var entry in _annualEntranceEntries)
        {
            var localMs = elapsedMs - entry.DelayMs;
            if (localMs <= 0)
            {
                allDone = false;
                continue;
            }

            var t = Math.Clamp(localMs / itemDurationMs, 0.0, 1.0);
            var eased = EvaluateEaseOutQuinticBezier(t);
            entry.Element.Opacity = eased;
            entry.Translate.Y = 14.0 * (1.0 - eased);
            if (t < 1.0)
            {
                allDone = false;
            }
        }

        if (allDone)
        {
            foreach (var entry in _annualEntranceEntries)
            {
                entry.Element.Opacity = 1.0;
                entry.Translate.Y = 0;
            }
            _annualEntranceEntries.Clear();
            _annualEntranceRunning = false;
            return;
        }

        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnAnnualEntranceFrame);
    }

    private void BuildAnnualReviewHeaderActions(
        StackPanel headerActions,
        DateOnly today,
        int selectedYear,
        UsageOverviewMetadata meta,
        int installedDays,
        DateTimeOffset installedLocal,
        int activeDays,
        int longestStreak,
        int totalStrokes,
        int totalActiveSec,
        int totalOvertimeSec,
        int totalInteractions,
        double avgFps)
    {
        var policy = ResolveAnnualReviewAvailability(today, meta);
        var yearCandidates = new List<int>();
        foreach (var y in meta.AvailableYears)
        {
            if (y < today.Year || (y == today.Year && policy.ShowTopSpotlight && policy.TopSpotlightYear == today.Year))
            {
                if (!yearCandidates.Contains(y)) yearCandidates.Add(y);
            }
        }
        if (!yearCandidates.Contains(selectedYear))
        {
            yearCandidates.Add(selectedYear);
        }
        yearCandidates.Sort((a, b) => b.CompareTo(a));

        if (yearCandidates.Count > 1)
        {
            var segPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            foreach (var yr in yearCandidates)
            {
                var captured = yr;
                var isCur = captured == selectedYear;
                var btn = new Button
                {
                    Padding = new Thickness(10, 5),
                    CornerRadius = new CornerRadius(5),
                    Background = isCur ? ResolveSubtleSurfaceBrush() : Brushes.Transparent,
                    BorderBrush = isCur ? ResolveCardStrokeBrush() : Brushes.Transparent,
                    BorderThickness = new Thickness(1),
                    Content = new TextBlock
                    {
                        Text = $"{yr} 年",
                        FontSize = 12,
                        FontWeight = isCur ? FontWeight.SemiBold : FontWeight.Normal,
                        Foreground = isCur ? ResolvePrimaryTextBrush() : ResolveSecondaryTextBrush()
                    }
                };
                btn.Click += (_, _) =>
                {
                    if (_annualReviewYear == captured) return;
                    _annualReviewYear = captured;
                    RenderCurrentPage();
                };
                segPanel.Children.Add(btn);
            }

            headerActions.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(3),
                Background = ResolveCardBackgroundBrush(),
                BorderBrush = ResolveCardStrokeBrush(),
                BorderThickness = new Thickness(1),
                Child = segPanel
            });
        }

        var copyBtn = new Button
        {
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6),
            Content = CreateIconLabel(FluentIcons.CopyRegular, "复制年度摘要", 13)
        };
        copyBtn.Click += async (_, _) =>
        {
            var sb = new StringBuilder();
            sb.AppendLine($"【InkGlide {selectedYear} 年度教学回顾】");
            sb.AppendLine($"设备使用天数：{installedDays} 天（始于 {installedLocal:yyyy-MM-dd}）");
            sb.AppendLine($"年度活跃授课：{activeDays} 天（最长连续 {longestStreak} 天）");
            sb.AppendLine($"年度授课时长：{FormatDurationExact(totalActiveSec)}");
            sb.AppendLine($"年度板书总量：{totalStrokes:N0} 笔（约 {Math.Max(0, totalStrokes / 120.0):0.0} 块黑板）");
            sb.AppendLine($"课堂互动演示：{totalInteractions:N0} 次");
            if (totalOvertimeSec > 0)
            {
                sb.AppendLine($"课后延展累计：{FormatDurationExact(totalOvertimeSec)}");
            }
            if (avgFps > 0.5)
            {
                sb.AppendLine($"全年画布均帧：{avgFps:0} FPS");
            }

            try
            {
                var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
                if (clipboard is not null)
                {
                    await clipboard.SetTextAsync(sb.ToString());
                    _ = App.CurrentApp.Notifications.NotifyAsync(
                        $"已复制 {selectedYear} 年度教学回顾摘要",
                        severity: Services.InkGlideNotificationSeverity.Success,
                        durationMs: 2200);
                }
            }
            catch
            {
                // 剪贴板占用时静默忽略。
            }
        };
        headerActions.Children.Add(copyBtn);
    }

    private Border BuildAnnualCoverCard(
        int year,
        string keywordTitle,
        string keywordDesc,
        Color keywordColor,
        int installedDays,
        DateTimeOffset installedLocal,
        int activeDays,
        int totalActiveSec,
        int totalStrokes,
        int uptimeSec)
    {
        var narrative = activeDays > 0
            ? $"在 {year} 年里，这台教室大屏共点亮了 {activeDays} 个授课日，写下 {totalStrokes:N0} 笔课堂板书，累计投入教学 {FormatDurationExact(totalActiveSec)}。"
            : (year < DateTime.Now.Year
                ? $"本设备自 {installedLocal:yyyy年M月d日} 起启用，{year} 年暂未留存授课数据。"
                : $"InkGlide 自 {installedLocal:yyyy年M月d日} 起已在此设备就绪 {installedDays} 天，静候 {year} 年的第一笔板书。");

        var coverGrid = new Grid
        {
            MinHeight = 132,
            Children =
            {
                new AnnualReviewBackdropControl
                {
                    WatermarkText = year.ToString(),
                    PrimaryAccent = keywordColor,
                    SecondaryAccent = StatsPptBoothColor,
                    IsCompactRibbon = false,
                    IsDarkTheme = IsDarkTheme
                },
                new StackPanel
                {
                    Spacing = 10,
                    Margin = new Thickness(24, 20),
                    Children =
                    {
                        new Grid
                        {
                            ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                            Children =
                            {
                                new StackPanel
                                {
                                    Spacing = 5,
                                    Children =
                                    {
                                        new StackPanel
                                        {
                                            Orientation = Orientation.Horizontal,
                                            Spacing = 8,
                                            VerticalAlignment = VerticalAlignment.Center,
                                            Children =
                                            {
                                                new TextBlock
                                                {
                                                    Text = keywordTitle,
                                                    FontSize = 23,
                                                    FontWeight = FontWeight.Bold,
                                                    VerticalAlignment = VerticalAlignment.Center
                                                },
                                                CreateStatusPill($"{year} 年度关键词", keywordColor, showDot: false)
                                            }
                                        },
                                        new TextBlock
                                        {
                                            Text = keywordDesc,
                                            FontSize = 12.5,
                                            Foreground = ResolveSecondaryTextBrush(),
                                            TextWrapping = TextWrapping.Wrap
                                        }
                                    }
                                },
                                SetCol(CreateStatusPill($"已使用 {installedDays} 天 · 运行 {FormatDurationExact(uptimeSec)}", keywordColor, showDot: false), 1)
                            }
                        },
                        new TextBlock
                        {
                            Text = narrative,
                            FontSize = 12.5,
                            Foreground = ResolvePrimaryTextBrush(),
                            TextWrapping = TextWrapping.Wrap
                        }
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
            Child = coverGrid
        };
    }

    private Grid BuildAnnualHighlightsGrid(
        int totalActiveSec,
        int uptimeSec,
        int activeDays,
        int longestStreak,
        int totalStrokes,
        int totalWhiteboardPages,
        int totalInteractions,
        int totalRollCalls,
        int totalPptFlips,
        int totalBoothPhotos,
        int totalTimerUses,
        int totalOvertimeSec,
        int totalOvertimeEvents)
    {
        var grid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*,*,*"),
            ColumnSpacing = 10
        };

        var boardEquiv = totalStrokes > 0 ? Math.Max(0.1, totalStrokes / 120.0) : 0.0;
        (string Title, string Value, string Detail, Color Dot)[] cards =
        [
            (
                "年度授课时间",
                FormatDurationExact(totalActiveSec),
                $"活跃 {activeDays} 天 · 最长连授 {longestStreak} 天 · 守护 {FormatDurationExact(uptimeSec)}",
                StatsAnnotationColor
            ),
            (
                "年度板书总量",
                $"{totalStrokes:N0} 笔",
                totalStrokes > 0
                    ? $"约写满 {boardEquiv:0.0} 块标准黑板 · 白板新建 {totalWhiteboardPages} 页"
                    : "等待写下本年度第一笔板书",
                StatsWhiteboardColor
            ),
            (
                "课堂互动与演示",
                $"{totalInteractions:N0} 次",
                $"点名 {totalRollCalls} · 翻页 {totalPptFlips} · 展台 {totalBoothPhotos} · 计时 {totalTimerUses}",
                StatsRollTimerColor
            ),
            (
                "课后延展",
                totalOvertimeSec > 0 ? FormatDurationExact(totalOvertimeSec) : "0 分钟",
                totalOvertimeEvents > 0
                    ? $"下课铃后继续授课 {totalOvertimeEvents} 次"
                    : "全年准点收官，课堂节奏稳定",
                StatsPptBoothColor
            )
        ];

        for (var i = 0; i < cards.Length; i++)
        {
            var c = cards[i];
            grid.Children.Add(SetCol(CreateBentoCardShell(new StackPanel
            {
                Spacing = 6,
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
                                Background = new SolidColorBrush(c.Dot),
                                VerticalAlignment = VerticalAlignment.Center
                            },
                            new TextBlock
                            {
                                Text = c.Title,
                                FontSize = 12,
                                Foreground = ResolveSecondaryTextBrush()
                            }
                        }
                    },
                    new TextBlock
                    {
                        Text = c.Value,
                        FontSize = 20,
                        FontWeight = FontWeight.SemiBold,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    },
                    new TextBlock
                    {
                        Text = c.Detail,
                        FontSize = 11,
                        Foreground = ResolveSecondaryTextBrush(),
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            }), i));
        }

        return grid;
    }

    private Border BuildAnnualCalendarHeatmapCard(
        int year,
        IReadOnlyList<DailyUsageRecord> days,
        int activeDays,
        int longestStreak,
        int totalStrokes)
    {
        var heatmapDays = new List<CalendarHeatmapDay>(days.Count);
        DailyUsageRecord? peakDay = null;
        var peakDayScore = 0;

        foreach (var d in days)
        {
            if (!DateOnly.TryParse(d.DateIso, out var dt)) continue;
            var score = d.TotalStrokes + (d.ActiveSeconds / 30) + d.RollCalls * 2 + d.PptFlips + d.BoothPhotos * 2;
            if (score > peakDayScore)
            {
                peakDayScore = score;
                peakDay = d;
            }

            var detail = score > 0
                ? $"板书 {d.TotalStrokes:N0} 笔 · 授课 {FormatDurationExact(d.ActiveSeconds)} · 互动 {d.RollCalls + d.PptFlips + d.BoothPhotos}"
                : "当日无授课记录";
            heatmapDays.Add(new CalendarHeatmapDay(dt, score, dt.ToString("yyyy年M月d日"), detail));
        }

        var topMonth = days
            .GroupBy(d => d.DateIso.Length >= 7 ? d.DateIso[..7] : string.Empty)
            .Select(g => new { Key = g.Key, Score = g.Sum(x => x.TotalStrokes + x.ActiveSeconds / 30 + x.RollCalls) })
            .OrderByDescending(x => x.Score)
            .FirstOrDefault();
        var busiestMonthText = topMonth is { Key.Length: >= 7, Score: > 0 }
            ? $"{int.Parse(topMonth.Key[5..7])} 月"
            : "暂无";
        var peakDayText = peakDay is not null && peakDayScore > 0
            ? $"{peakDay.DateIso[5..]}（{peakDay.TotalStrokes:N0} 笔）"
            : "暂无";
        var avgDailyStrokes = activeDays > 0 ? $"{Math.Round((double)totalStrokes / activeDays):N0} 笔" : "0 笔";

        var heatmap = new AnnualCalendarHeatmapControl
        {
            Year = year,
            Days = heatmapDays,
            IsDarkTheme = IsDarkTheme,
            Height = 140,
            Margin = new Thickness(0, 4, 0, 2)
        };

        var summaryGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*,*,*"),
            Margin = new Thickness(0, 6, 0, 0)
        };
        (string Label, string Value)[] milestones =
        [
            ("最勤奋的一天", peakDayText),
            ("最忙碌月份", busiestMonthText),
            ("最长连续授课", $"{longestStreak} 天"),
            ("活跃日均板书", avgDailyStrokes)
        ];
        for (var i = 0; i < milestones.Length; i++)
        {
            summaryGrid.Children.Add(SetCol(new Border
            {
                BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0),
                BorderBrush = ResolveCardStrokeBrush(),
                Padding = new Thickness(i == 0 ? 0 : 12, 2, 8, 2),
                Child = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock { Text = milestones[i].Label, FontSize = 11, Foreground = ResolveSecondaryTextBrush() },
                        new TextBlock { Text = milestones[i].Value, FontSize = 13.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }
                    }
                }
            }, i));
        }

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                CreateBentoCardHeader(
                    FluentIcons.CalendarRegular,
                    $"{year} 全年授课热力日历",
                    CreateStatusPill($"全年活跃 {activeDays} 天", StatsAnnotationColor, showDot: false)),
                heatmap,
                new Border { Height = 1, Background = ResolveCardStrokeBrush() },
                summaryGrid
            }
        });
    }

    private Border BuildAnnualHourlyRhythmCard(IReadOnlyList<DailyUsageRecord> days)
    {
        var scores = new int[24];
        var strokesByHour = new int[24];
        var activeSecByHour = new int[24];

        foreach (var d in days)
        {
            foreach (var h in d.Hours)
            {
                if (h.Hour is < 0 or >= 24) continue;
                var st = h.WhiteboardStrokes + h.AnnotationStrokes;
                strokesByHour[h.Hour] += st;
                activeSecByHour[h.Hour] += h.ActiveSeconds;
                scores[h.Hour] += st + (h.ActiveSeconds / 30) + h.RollCalls * 2 + h.PptFlips;
            }
        }

        var details = new string[24];
        for (var hr = 0; hr < 24; hr++)
        {
            details[hr] = scores[hr] > 0
                ? $"板书 {strokesByHour[hr]:N0} 笔 · 活跃 {FormatDurationExact(activeSecByHour[hr])}"
                : "该时段暂无授课记录";
        }

        var morningScore = scores.Skip(6).Take(6).Sum();
        var afternoonScore = scores.Skip(12).Take(6).Sum();
        var eveningScore = scores.Skip(18).Take(6).Sum() + scores.Take(6).Sum();
        var totalScore = Math.Max(1, morningScore + afternoonScore + eveningScore);

        var morningPct = (int)Math.Round(100.0 * morningScore / totalScore);
        var afternoonPct = (int)Math.Round(100.0 * afternoonScore / totalScore);
        var eveningPct = Math.Max(0, 100 - morningPct - afternoonPct);

        var goldenHour = ResolveGoldenHourLabel(days);

        var rhythmBar = new HourlyRhythmBarControl
        {
            HourlyScores = scores,
            HourlyDetails = details,
            BarColor = StatsWhiteboardColor,
            IsDarkTheme = IsDarkTheme,
            Height = 112,
            Margin = new Thickness(0, 4, 0, 2)
        };

        var zoneStrip = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(0, 4, 0, 0)
        };
        (string Title, int Pct, string Range, Color Color)[] zones =
        [
            ("上午授课", morningScore > 0 ? morningPct : 0, "06:00 — 11:59", StatsWhiteboardColor),
            ("午后授课", afternoonScore > 0 ? afternoonPct : 0, "12:00 — 17:59", StatsAnnotationColor),
            ("晚间自习", eveningScore > 0 ? eveningPct : 0, "18:00 — 05:59", StatsRollTimerColor)
        ];
        for (var i = 0; i < zones.Length; i++)
        {
            var z = zones[i];
            zoneStrip.Children.Add(SetCol(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8),
                Background = ResolveSubtleSurfaceBrush(),
                Child = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new Grid
                        {
                            ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                            Children =
                            {
                                new TextBlock { Text = $"{z.Title}（{z.Range}）", FontSize = 11, Foreground = ResolveSecondaryTextBrush() },
                                SetCol(new TextBlock { Text = $"{z.Pct}%", FontSize = 12, FontWeight = FontWeight.SemiBold }, 1)
                            }
                        },
                        CreateResponsiveProgressBar(z.Pct / 100.0, z.Color, height: 4)
                    }
                }
            }, i));
        }

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                CreateBentoCardHeader(
                    FluentIcons.ClockRegular,
                    "24 小时授课作息分布",
                    CreateStatusPill(goldenHour == "暂无记录" ? "待积累数据" : $"黄金时段 {goldenHour}", StatsWhiteboardColor, showDot: false)),
                rhythmBar,
                zoneStrip
            }
        });
    }

    private Border BuildAnnualToolCompositionCard(
        int whiteboardStrokes,
        int annotationStrokes,
        int pptFlips,
        int boothPhotos,
        int rollCalls,
        int timerUses,
        int whiteboardPages,
        int shapesSnapped,
        int eraserUses,
        int clearCount,
        int freezeCount,
        int screenshotCount,
        int pptSessions,
        int boothSessions)
    {
        var pptBooth = pptFlips + boothPhotos;
        var rollTimer = rollCalls + timerUses;
        var total = whiteboardStrokes + annotationStrokes + pptBooth + rollTimer;
        var denom = Math.Max(1, total);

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
            CenterValueText = $"{total:N0}",
            CenterSubtitleText = "总记录",
            VerticalAlignment = VerticalAlignment.Center
        };

        string SharePct(int v) => total > 0 ? $"{Math.Round(100.0 * v / denom):0}%" : "0%";
        var rows = new StackPanel { Spacing = 9, VerticalAlignment = VerticalAlignment.Center };
        rows.Children.Add(BuildProportionalShareRow("自由白板", $"{whiteboardStrokes:N0} 笔 · {SharePct(whiteboardStrokes)}", (double)whiteboardStrokes / denom, StatsWhiteboardColor));
        rows.Children.Add(BuildProportionalShareRow("桌面批注", $"{annotationStrokes:N0} 笔 · {SharePct(annotationStrokes)}", (double)annotationStrokes / denom, StatsAnnotationColor));
        rows.Children.Add(BuildProportionalShareRow("PPT 与展台", $"{pptBooth} 次 · {SharePct(pptBooth)}", (double)pptBooth / denom, StatsPptBoothColor));
        rows.Children.Add(BuildProportionalShareRow("点名与计时", $"{rollTimer} 次 · {SharePct(rollTimer)}", (double)rollTimer / denom, StatsRollTimerColor));

        var extraStrip = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8),
            Background = ResolveSubtleSurfaceBrush(),
            Child = new TextBlock
            {
                Text = $"图形矫正 {shapesSnapped} · 橡皮擦除 {eraserUses} · 清屏 {clearCount} · 冻结 {freezeCount} · 截屏 {screenshotCount}",
                FontSize = 11.5,
                Foreground = ResolveSecondaryTextBrush(),
                TextWrapping = TextWrapping.Wrap
            }
        };

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                CreateBentoCardHeader(FluentIcons.DataPieRegular, "年度工具偏好构成"),
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,18,*"),
                    Margin = new Thickness(2, 2, 0, 2),
                    Children =
                    {
                        donut,
                        SetCol(rows, 2)
                    }
                },
                extraStrip
            }
        });
    }

    private Border BuildAnnualTopSubjectsCard(IReadOnlyList<DailyUsageRecord> days)
    {
        var ranked = days
            .SelectMany(d => d.Lessons)
            .GroupBy(l => l.SubjectName)
            .Select(g =>
            {
                var samples = g.Sum(x => x.PerformanceSamples);
                return new
                {
                    Subject = g.Key,
                    Strokes = g.Sum(x => x.TotalStrokes),
                    ActiveSec = g.Sum(x => x.ActiveSeconds),
                    OvertimeSec = g.Sum(x => x.OvertimeSeconds),
                    Interactions = g.Sum(x => x.RollCalls + x.PptFlips + x.BoothPhotos),
                    AvgFps = samples > 0 ? g.Sum(x => x.TotalFpsSampled) / samples : 0,
                    Samples = samples
                };
            })
            .OrderByDescending(x => x.Strokes * 2 + x.Interactions * 3 + x.ActiveSec / 30)
            .Take(5)
            .ToList();

        var body = new StackPanel { Spacing = 9 };
        body.Children.Add(CreateBentoCardHeader(
            FluentIcons.PlugConnectedRegular,
            "年度主力学科榜",
            CreateStatusPill($"覆盖 {ranked.Count} 个学科", StatsWhiteboardColor, showDot: false)));

        if (ranked.Count == 0)
        {
            body.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 18),
                Background = ResolveSubtleSurfaceBrush(),
                Child = new TextBlock
                {
                    Text = "本年度暂无学科记录。联机 ClassFabric 课表或开始授课后将自动生成年度学科排行。",
                    FontSize = 12,
                    Foreground = ResolveSecondaryTextBrush(),
                    TextWrapping = TextWrapping.Wrap
                }
            });
        }
        else
        {
            Color[] rankColors =
            [
                Color.Parse("#FFF59E0B"),
                Color.Parse("#FF94A3B8"),
                Color.Parse("#FFD97706"),
                StatsWhiteboardColor,
                StatsAnnotationColor
            ];
            var maxVal = Math.Max(1, ranked.Max(r => Math.Max(r.Strokes, r.Interactions)));

            for (var i = 0; i < ranked.Count; i++)
            {
                var item = ranked[i];
                var badgeColor = rankColors[Math.Min(i, rankColors.Length - 1)];
                var ratio = (double)Math.Max(item.Strokes, item.Interactions) / maxVal;
                var subLine = $"授课 {FormatDurationExact(item.ActiveSec)} · 互动 {item.Interactions} 次" +
                              (item.OvertimeSec > 0 ? $" · 延展 {FormatDurationExact(item.OvertimeSec)}" : string.Empty) +
                              (item.Samples > 0 ? $" · {item.AvgFps:0} FPS" : string.Empty);

                body.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 8),
                    Background = ResolveSubtleSurfaceBrush(),
                    Child = new Grid
                    {
                        ColumnDefinitions = ColumnDefinitions.Parse("Auto,10,*"),
                        Children =
                        {
                            new Border
                            {
                                Width = 24,
                                Height = 24,
                                CornerRadius = new CornerRadius(12),
                                Background = new SolidColorBrush(Color.FromArgb(0x2E, badgeColor.R, badgeColor.G, badgeColor.B)),
                                VerticalAlignment = VerticalAlignment.Center,
                                Child = new TextBlock
                                {
                                    Text = $"{i + 1}",
                                    FontSize = 12,
                                    FontWeight = FontWeight.Bold,
                                    Foreground = new SolidColorBrush(badgeColor),
                                    HorizontalAlignment = HorizontalAlignment.Center,
                                    VerticalAlignment = VerticalAlignment.Center
                                }
                            },
                            SetCol(new StackPanel
                            {
                                Spacing = 4,
                                Children =
                                {
                                    new Grid
                                    {
                                        ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                                        Children =
                                        {
                                            new TextBlock { Text = item.Subject, FontSize = 13, FontWeight = FontWeight.SemiBold },
                                            SetCol(new TextBlock { Text = $"{item.Strokes:N0} 笔", FontSize = 12, Foreground = ResolveSecondaryTextBrush() }, 1)
                                        }
                                    },
                                    CreateResponsiveProgressBar(ratio, badgeColor, height: 3.5),
                                    new TextBlock { Text = subLine, FontSize = 11, Foreground = ResolveSecondaryTextBrush(), TextTrimming = TextTrimming.CharacterEllipsis }
                                }
                            }, 2)
                        }
                    }
                });
            }
        }

        return CreateBentoCardShell(body);
    }

    private Border BuildAnnualPerformanceReportCard(
        int perfSamples,
        double avgFps,
        double avgLoad,
        int peakLoad,
        int fpsReachPct,
        int monitorHz,
        string backendDesc)
    {
        var metricsGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*,*,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(0, 4, 0, 0)
        };
        (string Label, string Value)[] items =
        [
            ("全年平均帧率", perfSamples > 0 ? $"{avgFps:0} FPS" : "--"),
            ("平均渲染负载", perfSamples > 0 ? $"{avgLoad:0}%（峰值 {peakLoad}%）" : "--"),
            ("目标帧率达成", perfSamples > 0 ? $"{fpsReachPct}%" : "--"),
            ("性能采样次数", $"{perfSamples:N0} 次")
        ];
        for (var i = 0; i < items.Length; i++)
        {
            metricsGrid.Children.Add(SetCol(new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(11, 9),
                Background = ResolveSubtleSurfaceBrush(),
                Child = new StackPanel
                {
                    Spacing = 3,
                    Children =
                    {
                        new TextBlock { Text = items[i].Label, FontSize = 11.5, Foreground = ResolveSecondaryTextBrush() },
                        new TextBlock { Text = items[i].Value, FontSize = 15.5, FontWeight = FontWeight.SemiBold }
                    }
                }
            }, i));
        }

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                CreateBentoCardHeader(
                    FluentIcons.GaugeRegular,
                    "年度画布性能护航报告",
                    CreateStatusPill($"{monitorHz} Hz · {backendDesc}", StatsAnnotationColor, showDot: false)),
                metricsGrid
            }
        });
    }

    private Border BuildAnnualBadgesCard(IReadOnlyList<DailyUsageRecord> yearDays)
    {
        var yearAchievements = EvaluateClassroomAchievements(yearDays);
        var unlockedCount = yearAchievements.Count(a => a.Unlocked);
        var featured = yearAchievements
            .OrderByDescending(a => a.Unlocked)
            .ThenByDescending(a => a.ProgressRatio)
            .Take(6)
            .ToList();

        var grid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*,*"),
            RowDefinitions = RowDefinitions.Parse("Auto,Auto"),
            ColumnSpacing = 10,
            RowSpacing = 10,
            Margin = new Thickness(0, 4, 0, 0)
        };

        for (var i = 0; i < featured.Count; i++)
        {
            var b = featured[i];
            var tierColor = ResolveTierColor(b.Tier);

            var tile = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(11, 10),
                Background = ResolveSubtleSurfaceBrush(),
                Opacity = b.Unlocked ? 1.0 : 0.65,
                Child = new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,10,*"),
                    Children =
                    {
                        new AchievementMedalControl
                        {
                            Width = 38,
                            Height = 38,
                            IconGlyph = b.IconGlyph,
                            AccentColor = tierColor,
                            IsUnlocked = b.Unlocked,
                            IsDarkTheme = IsDarkTheme,
                            VerticalAlignment = VerticalAlignment.Center
                        },
                        SetCol(new StackPanel
                        {
                            Spacing = 2,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                new TextBlock
                                {
                                    Text = b.Title,
                                    FontSize = 13,
                                    FontWeight = FontWeight.SemiBold
                                },
                                new TextBlock
                                {
                                    Text = b.ProgressLabel,
                                    FontSize = 11,
                                    Foreground = b.Unlocked ? new SolidColorBrush(tierColor) : ResolveSecondaryTextBrush(),
                                    TextTrimming = TextTrimming.CharacterEllipsis
                                }
                            }
                        }, 2)
                    }
                }
            };

            grid.Children.Add(SetRow(SetCol(tile, i % 3), i / 3));
        }

        var allBtn = new Button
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
                    new TextBlock { Text = "全部成就", FontSize = 12, Foreground = ResolveAccentTextBrush() },
                    CreateIconText(FluentIcons.ChevronRightRegular, 11.5, ResolveAccentTextBrush())
                }
            }
        };
        allBtn.Click += (_, _) => NavigateToRoute("statistics", "achievements");

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                CreateBentoCardHeader(
                    FluentIcons.RibbonFilled,
                    $"年度点亮成就（{unlockedCount}/{yearAchievements.Count}）",
                    allBtn),
                grid
            }
        });
    }

    private (string Title, string Description, Color Color) ResolveAnnualKeyword(
        int totalStrokes,
        int totalWhiteboard,
        int totalAnnotation,
        int totalInteractions,
        int totalShapesSnapped,
        int totalOvertimeEvents,
        int activeDays)
    {
        if (activeDays == 0 && totalStrokes == 0 && totalInteractions == 0)
        {
            return ("蓄势待发", "画布已准备就绪，每一次书写与课堂互动都会在这里沉淀为年度记忆。", StatsWhiteboardColor);
        }

        if (totalShapesSnapped >= 20)
        {
            return ("图形匠人", "善用智能图形矫正，把几何与板书线条描绘得干净利落。", StatsWhiteboardColor);
        }

        if (totalInteractions >= totalStrokes && totalInteractions >= 15)
        {
            return ("互动达人", "高频使用点名、展台与课件翻页，让每一堂课都充满参与感。", StatsRollTimerColor);
        }

        if (totalWhiteboard > totalAnnotation && totalWhiteboard >= 50)
        {
            return ("白板领航", "偏爱在全屏自由白板中系统推演知识脉络，板书结构清晰扎实。", StatsWhiteboardColor);
        }

        if (totalOvertimeEvents == 0 && activeDays >= 5)
        {
            return ("节奏掌舵", "高效授课且准点收官，张弛有度地把握每一堂课的黄金时间。", StatsAnnotationColor);
        }

        return ("笔耕不辍", "每一笔批注与板书都在点亮课堂重点，记录扎实稳健的教学足迹。", StatsAnnotationColor);
    }
}
