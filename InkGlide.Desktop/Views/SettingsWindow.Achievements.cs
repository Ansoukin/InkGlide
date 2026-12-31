using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Services;
using InkGlide.Desktop.Controls;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 课堂成就系统：内置 108 项覆盖板书、互动、节律、作息奇观、课后延展、学科联动与性能彩蛋的多等级教学成就。
/// </summary>
public sealed partial class SettingsWindow
{
    private enum AchievementTier
    {
        Bronze,
        Silver,
        Gold,
        Prism
    }

    private enum AchievementFilter
    {
        All = 0,
        Unlocked = 1,
        InProgress = 2
    }

    private sealed record ClassroomAchievementItem(
        string Id,
        string Category,
        string Title,
        string Description,
        string IconGlyph,
        AchievementTier Tier,
        bool Unlocked,
        double ProgressRatio,
        string ProgressLabel);

    private AchievementFilter _achievementFilter = AchievementFilter.All;
    private string _achievementCategoryFilter = "全部";

    private IReadOnlyList<ClassroomAchievementItem> EvaluateClassroomAchievements(IReadOnlyList<DailyUsageRecord>? scopeDays = null)
    {
        var days = scopeDays ?? GetAllRecordedDaysForAchievements();
        var meta = App.CurrentApp.UsageStats.GetOverviewMetadata();
        var today = DateOnly.FromDateTime(DateTime.Now);
        var installedDays = Math.Max(1, (today.DayNumber - DateOnly.FromDateTime(meta.FirstInstalledUtc.ToLocalTime().DateTime).DayNumber) + 1);
        var totalLaunchCount = meta.SessionLaunchCount;
        var totalUptimeHours = meta.TotalAppRunSeconds / 3600.0;

        var totalWhiteboard = days.Sum(d => d.WhiteboardStrokes);
        var totalAnnotation = days.Sum(d => d.AnnotationStrokes);
        var totalStrokes = totalWhiteboard + totalAnnotation;
        var totalWhiteboardPages = days.Sum(d => d.WhiteboardPages);
        var totalPptSessions = days.Sum(d => d.PptSessions);
        var totalPptFlips = days.Sum(d => d.PptFlips);
        var totalBoothSessions = days.Sum(d => d.BoothSessions);
        var totalBoothPhotos = days.Sum(d => d.BoothPhotos);
        var totalRollCalls = days.Sum(d => d.RollCalls);
        var totalTimerUses = days.Sum(d => d.TimerUses);
        var totalInteractions = totalRollCalls + totalPptFlips + totalBoothPhotos + totalTimerUses;
        var totalShapesSnapped = days.Sum(d => d.ShapesSnapped);
        var totalEraserUses = days.Sum(d => d.EraserUses);
        var totalClearCount = days.Sum(d => d.ClearScreenCount);
        var totalFreezeCount = days.Sum(d => d.FreezeCount);
        var totalScreenshotCount = days.Sum(d => d.ScreenshotCount);
        var totalActiveSec = days.Sum(d => d.ActiveSeconds);
        var totalOvertimeSec = days.Sum(d => d.OvertimeSeconds);
        var totalOvertimeEvents = days.Sum(d => d.OvertimeEvents);
        var activeDays = days.Count(IsDayActive);
        var longestStreak = ComputeLongestActiveStreak(days);

        var maxSingleDayStrokes = days.Count > 0 ? days.Max(d => d.TotalStrokes) : 0;
        var maxSingleDayActiveSec = days.Count > 0 ? days.Max(d => d.ActiveSeconds) : 0;
        var maxSingleDayRollCalls = days.Count > 0 ? days.Max(d => d.RollCalls) : 0;
        var maxSingleDayPages = days.Count > 0 ? days.Max(d => d.WhiteboardPages) : 0;
        var maxSingleDayOvertimeSec = days.Count > 0 ? days.Max(d => d.OvertimeSeconds) : 0;
        var maxSingleDayOvertimeEvents = days.Count > 0 ? days.Max(d => d.OvertimeEvents) : 0;
        var maxSingleDayPptFlips = days.Count > 0 ? days.Max(d => d.PptFlips) : 0;
        var maxSingleDayPhotos = days.Count > 0 ? days.Max(d => d.BoothPhotos) : 0;
        var maxSingleDayClears = days.Count > 0 ? days.Max(d => d.ClearScreenCount) : 0;

        var perfSamples = days.Sum(d => d.PerformanceSamples);
        var avgFps = perfSamples > 0 ? days.Sum(d => d.TotalFpsSampled) / perfSamples : 0;
        var avgLoad = perfSamples > 0 ? days.Sum(d => d.TotalLoadPercentSampled) / perfSamples : 100;
        var peakLoad = days.Count > 0 ? days.Max(d => d.PeakLoadPercent) : 0;

        var hostLessons = days.SelectMany(d => d.Lessons).Where(l => l.FromHostSchedule).ToList();
        var distinctHostSubjects = hostLessons.Select(l => l.SubjectName).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var allSubjectGroups = days.SelectMany(d => d.Lessons).GroupBy(l => l.SubjectName).ToList();
        var maxSubjectStrokes = allSubjectGroups.Count > 0 ? allSubjectGroups.Max(g => g.Sum(x => x.TotalStrokes)) : 0;
        var maxSubjectActiveSec = allSubjectGroups.Count > 0 ? allSubjectGroups.Max(g => g.Sum(x => x.ActiveSeconds)) : 0;
        var maxSubjectRollCalls = allSubjectGroups.Count > 0 ? allSubjectGroups.Max(g => g.Sum(x => x.RollCalls)) : 0;

        var hourActiveFlags = new bool[24];
        var hourStrokes = new int[24];
        var weekendActiveDays = 0;
        var mondayActiveDays = 0;
        var fridayActiveDays = 0;
        var distinctMonths = new HashSet<string>(StringComparer.Ordinal);
        var distinctYears = new HashSet<int>();

        foreach (var d in days)
        {
            var isAct = IsDayActive(d);
            if (isAct && DateOnly.TryParse(d.DateIso, out var dt))
            {
                if (dt.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) weekendActiveDays++;
                if (dt.DayOfWeek == DayOfWeek.Monday) mondayActiveDays++;
                if (dt.DayOfWeek == DayOfWeek.Friday) fridayActiveDays++;
                distinctMonths.Add(d.DateIso[..7]);
                distinctYears.Add(dt.Year);
            }

            foreach (var h in d.Hours)
            {
                if (h.Hour is < 0 or >= 24) continue;
                var st = h.WhiteboardStrokes + h.AnnotationStrokes;
                hourStrokes[h.Hour] += st;
                if (st > 0 || h.ActiveSeconds > 0 || h.RollCalls > 0 || h.PptFlips > 0 || h.BoothPhotos > 0)
                {
                    hourActiveFlags[h.Hour] = true;
                }
            }
        }

        var distinctActiveHours = hourActiveFlags.Count(x => x);
        var earlyBirdHit = hourActiveFlags[5] || hourActiveFlags[6];
        var morningReadingHit = hourActiveFlags[7];
        var noonNoRestHit = hourActiveFlags[12] || hourActiveFlags[13];
        var sunsetHit = hourActiveFlags[17] || hourActiveFlags[18];
        var eveningStudyHit = hourActiveFlags[19] || hourActiveFlags[20] || hourActiveFlags[21];
        var lateNightPrepHit = hourActiveFlags[22] || hourActiveFlags[23];
        var midnightCultivatorHit = hourActiveFlags[0] || hourActiveFlags[1] || hourActiveFlags[2] || hourActiveFlags[3] || hourActiveFlags[4];

        var allToolsUsedCount =
            (totalWhiteboard > 0 ? 1 : 0) +
            (totalAnnotation > 0 ? 1 : 0) +
            (totalPptFlips > 0 || totalPptSessions > 0 ? 1 : 0) +
            (totalBoothPhotos > 0 || totalBoothSessions > 0 ? 1 : 0) +
            (totalRollCalls > 0 ? 1 : 0) +
            (totalTimerUses > 0 ? 1 : 0) +
            (totalShapesSnapped > 0 ? 1 : 0) +
            (totalFreezeCount > 0 || totalScreenshotCount > 0 ? 1 : 0);

        var list = new List<ClassroomAchievementItem>(110);

        void AddCount(string id, string cat, string title, string desc, string icon, AchievementTier tier, int current, int target, string unit)
        {
            var ok = current >= target;
            list.Add(new ClassroomAchievementItem(
                id, cat, title, desc, icon, tier, ok,
                target > 0 ? Math.Clamp(current / (double)target, 0, 1) : (ok ? 1 : 0),
                ok ? $"已达成 · {current:N0} {unit}" : $"{current:N0} / {target:N0} {unit}"));
        }

        void AddBool(string id, string cat, string title, string desc, string icon, AchievementTier tier, bool unlocked, string doneText, string pendingText)
        {
            list.Add(new ClassroomAchievementItem(id, cat, title, desc, icon, tier, unlocked, unlocked ? 1.0 : 0.0, unlocked ? doneText : pendingText));
        }

        // 一、板书修行（18 项）
        AddCount("st_1", "板书修行", "初执教鞭", "在桌面批注或自由白板中落下第 1 笔", FluentIcons.PenFilled, AchievementTier.Bronze, totalStrokes, 1, "笔");
        AddCount("st_50", "板书修行", "小试牛刀", "累计书写 50 笔课堂板书", FluentIcons.PenFilled, AchievementTier.Bronze, totalStrokes, 50, "笔");
        AddCount("st_100", "板书修行", "百笔生花", "累计完成 100 笔板书与批注", FluentIcons.EditFilled, AchievementTier.Bronze, totalStrokes, 100, "笔");
        AddCount("st_500", "板书修行", "挥毫半千", "累计板书达到 500 笔", FluentIcons.EditFilled, AchievementTier.Silver, totalStrokes, 500, "笔");
        AddCount("st_1000", "板书修行", "千笔成章", "累计书写突破 1,000 笔，墨迹成章", FluentIcons.WhiteboardFilled, AchievementTier.Silver, totalStrokes, 1000, "笔");
        AddCount("st_3000", "板书修行", "三千墨韵", "累计完成 3,000 笔板书", FluentIcons.WhiteboardFilled, AchievementTier.Gold, totalStrokes, 3000, "笔");
        AddCount("st_5000", "板书修行", "五千笔耕", "累计书写突破 5,000 笔", FluentIcons.WhiteboardFilled, AchievementTier.Gold, totalStrokes, 5000, "笔");
        AddCount("st_10000", "板书修行", "万笔宗师", "累计完成 10,000 笔板书，讲台传奇", FluentIcons.RibbonFilled, AchievementTier.Gold, totalStrokes, 10000, "笔");
        AddCount("st_50000", "板书修行", "五万墨海", "累计完成 50,000 笔，相当于写满四百余块黑板", FluentIcons.RibbonFilled, AchievementTier.Prism, totalStrokes, 50000, "笔");
        AddCount("st_100000", "板书修行", "十万史诗", "累计突破 100,000 笔板书，传世讲坛", FluentIcons.RibbonFilled, AchievementTier.Prism, totalStrokes, 100000, "笔");
        AddCount("st_day_100", "板书修行", "日写百笔", "单日板书突破 100 笔", FluentIcons.FlashFilled, AchievementTier.Bronze, maxSingleDayStrokes, 100, "笔/日");
        AddCount("st_day_500", "板书修行", "单日爆肝", "单日板书突破 500 笔，板书密集输出", FluentIcons.FlashFilled, AchievementTier.Silver, maxSingleDayStrokes, 500, "笔/日");
        AddCount("st_day_1500", "板书修行", "铁手无敌", "单日狂写 1,500 笔，手腕还好吗？", FluentIcons.FlashFilled, AchievementTier.Gold, maxSingleDayStrokes, 1500, "笔/日");
        AddCount("st_wb_500", "板书修行", "黑板原教旨", "在自由白板中累计书写 500 笔", FluentIcons.WhiteboardFilled, AchievementTier.Silver, totalWhiteboard, 500, "笔");
        AddCount("st_an_500", "板书修行", "批注狂魔", "在桌面批注层累计圈画 500 笔", FluentIcons.PenFilled, AchievementTier.Silver, totalAnnotation, 500, "笔");
        AddBool("st_dual", "板书修行", "双修教头", "自由白板与桌面批注均已累计超过 100 笔", FluentIcons.AppsFilled, AchievementTier.Silver,
            totalWhiteboard >= 100 && totalAnnotation >= 100,
            $"白板 {totalWhiteboard:N0} · 批注 {totalAnnotation:N0}",
            $"白板 {Math.Min(100, totalWhiteboard)}/100 · 批注 {Math.Min(100, totalAnnotation)}/100");
        AddCount("st_pages_20", "板书修行", "白板建筑师", "累计新建 20 页自由白板", FluentIcons.DocumentFilled, AchievementTier.Silver, totalWhiteboardPages, 20, "页");
        AddCount("st_pages_100", "板书修行", "纸张大户", "累计新建 100 页白板，一滴墨水不费", FluentIcons.DocumentFilled, AchievementTier.Gold, totalWhiteboardPages, 100, "页");

        // 二、几何与工具（16 项）
        AddCount("tl_snap_1", "几何与工具", "初试拉直", "首次触发智能图形矫正", FluentIcons.ShapesFilled, AchievementTier.Bronze, totalShapesSnapped, 1, "次");
        AddCount("tl_snap_20", "几何与工具", "规矩方圆", "累计完成 20 次智能图形矫正", FluentIcons.ShapesFilled, AchievementTier.Silver, totalShapesSnapped, 20, "次");
        AddCount("tl_snap_100", "几何与工具", "欧几里得再世", "累计拉直 100 个几何图形", FluentIcons.ShapesFilled, AchievementTier.Gold, totalShapesSnapped, 100, "次");
        AddCount("tl_snap_500", "几何与工具", "人形圆规", "累计拉直 500 个几何图形，精准无瑕", FluentIcons.ShapesFilled, AchievementTier.Prism, totalShapesSnapped, 500, "次");
        AddCount("tl_erase_1", "几何与工具", "知错能改", "首次使用橡皮或手掌黑板擦", FluentIcons.EraserFilled, AchievementTier.Bronze, totalEraserUses, 1, "次");
        AddCount("tl_erase_50", "几何与工具", "反复推敲", "累计使用橡皮擦除 50 次", FluentIcons.EraserFilled, AchievementTier.Silver, totalEraserUses, 50, "次");
        AddCount("tl_erase_300", "几何与工具", "掌风如刃", "累计擦除 300 次，手掌自带黑板擦被动", FluentIcons.EraserFilled, AchievementTier.Gold, totalEraserUses, 300, "次");
        AddCount("tl_clear_1", "几何与工具", "推倒重来", "首次一键清空当前画面板书", FluentIcons.DeleteFilled, AchievementTier.Bronze, totalClearCount, 1, "次");
        AddCount("tl_clear_30", "几何与工具", "整洁强迫症", "累计一键清屏 30 次，板面永远清爽", FluentIcons.DeleteFilled, AchievementTier.Silver, totalClearCount, 30, "次");
        AddCount("tl_clear_150", "几何与工具", "一尘不染", "累计清屏 150 次，讲台洁癖认证", FluentIcons.DeleteFilled, AchievementTier.Gold, totalClearCount, 150, "次");
        AddCount("tl_clear_day5", "几何与工具", "擦得比写得快", "单日连续一键清屏达到 5 次", FluentIcons.DeleteFilled, AchievementTier.Bronze, maxSingleDayClears, 5, "次/日");
        AddCount("tl_freeze_1", "几何与工具", "时间静止", "首次使用冻结屏幕功能定格画面", FluentIcons.WeatherSnowflakeFilled, AchievementTier.Bronze, totalFreezeCount, 1, "次");
        AddCount("tl_freeze_30", "几何与工具", "定格大师", "累计冻结屏幕 30 次，随时暂停世界", FluentIcons.WeatherSnowflakeFilled, AchievementTier.Silver, totalFreezeCount, 30, "次");
        AddCount("tl_shot_1", "几何与工具", "快门先锋", "首次使用区域截屏捕捉题干", FluentIcons.ScreenshotFilled, AchievementTier.Bronze, totalScreenshotCount, 1, "次");
        AddCount("tl_shot_50", "几何与工具", "截图收藏家", "累计完成 50 次区域截屏", FluentIcons.ScreenshotFilled, AchievementTier.Silver, totalScreenshotCount, 50, "次");
        AddCount("tl_all_8", "几何与工具", "武器库全开", "白板、批注、PPT、展台、点名、计时、图形矫正、冻屏截屏全部体验", FluentIcons.AppsFilled, AchievementTier.Gold, allToolsUsedCount, 8, "项工具");

        // 三、课堂互动（16 项）
        AddCount("in_rc_1", "课堂互动", "命运的齿轮", "首次开启课堂随机点名", FluentIcons.PeopleFilled, AchievementTier.Bronze, totalRollCalls, 1, "次");
        AddCount("in_rc_10", "课堂互动", "互动破冰", "累计使用课堂点名满 10 次", FluentIcons.PeopleFilled, AchievementTier.Bronze, totalRollCalls, 10, "次");
        AddCount("in_rc_50", "课堂互动", "点名常客", "累计课堂点名 50 次，前排同学坐直了", FluentIcons.PeopleFilled, AchievementTier.Silver, totalRollCalls, 50, "次");
        AddCount("in_rc_200", "课堂互动", "公平法官", "累计课堂点名 200 次，众生平等", FluentIcons.PeopleFilled, AchievementTier.Gold, totalRollCalls, 200, "次");
        AddCount("in_rc_1000", "课堂互动", "全班都逃不掉", "累计点名突破 1,000 次，名字倒背如流", FluentIcons.PeopleFilled, AchievementTier.Prism, totalRollCalls, 1000, "次");
        AddCount("in_rc_day20", "课堂互动", "十连抽都不够", "单日课堂点名达到 20 次", FluentIcons.SparkleFilled, AchievementTier.Silver, maxSingleDayRollCalls, 20, "次/日");
        AddCount("in_ppt_s1", "课堂互动", "幻灯初现", "首次触发 PowerPoint / WPS 全屏放映联动", FluentIcons.SlideTextFilled, AchievementTier.Bronze, totalPptSessions, 1, "场");
        AddCount("in_ppt_50", "课堂互动", "翻页节奏", "累计在放映联动中翻页 50 次", FluentIcons.SlideTextFilled, AchievementTier.Bronze, totalPptFlips, 50, "页");
        AddCount("in_ppt_500", "课堂互动", "课件领航", "累计翻阅幻灯片 500 页", FluentIcons.SlideTextFilled, AchievementTier.Silver, totalPptFlips, 500, "页");
        AddCount("in_ppt_2000", "课堂互动", "翻页幻影", "累计翻阅幻灯片 2,000 页，指尖生风", FluentIcons.SlideTextFilled, AchievementTier.Gold, totalPptFlips, 2000, "页");
        AddCount("in_ppt_day80", "课堂互动", "信息量爆炸", "单日翻阅幻灯片超过 80 页，笔记记不过来了", FluentIcons.SlideTextFilled, AchievementTier.Silver, maxSingleDayPptFlips, 80, "页/日");
        AddCount("in_bt_1", "课堂互动", "展台亮相", "首次打开实物视频展台讲评", FluentIcons.CameraFilled, AchievementTier.Bronze, totalBoothSessions, 1, "次");
        AddCount("in_bt_p10", "课堂互动", "作业鉴赏家", "累计在展台定格拍照 10 份学生作业", FluentIcons.CameraFilled, AchievementTier.Bronze, totalBoothPhotos, 10, "张");
        AddCount("in_bt_p100", "课堂互动", "卷面捕手", "累计定格拍摄 100 份作业或试卷", FluentIcons.CameraFilled, AchievementTier.Gold, totalBoothPhotos, 100, "张");
        AddCount("in_tm_1", "课堂互动", "争分夺秒", "首次启动课堂计时器", FluentIcons.TimerFilled, AchievementTier.Bronze, totalTimerUses, 1, "次");
        AddCount("in_tm_50", "课堂互动", "时间管理者", "累计使用课堂计时器 50 次", FluentIcons.TimerFilled, AchievementTier.Gold, totalTimerUses, 50, "次");

        // 四、时间与节律（16 项）
        var activeMins = totalActiveSec / 60;
        var activeHours = totalActiveSec / 3600;
        AddCount("tm_m10", "时间与节律", "初登讲台", "累计活跃授课满 10 分钟", FluentIcons.ClockFilled, AchievementTier.Bronze, activeMins, 10, "分钟");
        AddCount("tm_h1", "时间与节律", "耕耘一小时", "累计活跃授课满 1 小时", FluentIcons.ClockFilled, AchievementTier.Bronze, activeHours, 1, "小时");
        AddCount("tm_h5", "时间与节律", "半日讲坛", "累计活跃授课满 5 小时", FluentIcons.ClockFilled, AchievementTier.Silver, activeHours, 5, "小时");
        AddCount("tm_h20", "时间与节律", "二十时淬炼", "累计活跃授课满 20 小时", FluentIcons.ClockFilled, AchievementTier.Silver, activeHours, 20, "小时");
        AddCount("tm_h50", "时间与节律", "五十耕耘", "累计活跃授课满 50 小时", FluentIcons.ClockFilled, AchievementTier.Gold, activeHours, 50, "小时");
        AddCount("tm_h100", "时间与节律", "百时名师", "累计活跃授课突破 100 小时", FluentIcons.ClockFilled, AchievementTier.Gold, activeHours, 100, "小时");
        AddCount("tm_h300", "时间与节律", "三百时殿堂", "累计活跃授课突破 300 小时", FluentIcons.RibbonFilled, AchievementTier.Prism, activeHours, 300, "小时");
        AddCount("tm_h1000", "时间与节律", "千时传奇", "累计活跃授课突破 1,000 小时，桃李满天下", FluentIcons.RibbonFilled, AchievementTier.Prism, activeHours, 1000, "小时");
        AddCount("tm_d3", "时间与节律", "三日渐熟", "累计点亮 3 个活跃授课日", FluentIcons.CalendarFilled, AchievementTier.Bronze, activeDays, 3, "天");
        AddCount("tm_d7", "时间与节律", "每周相守", "累计点亮 7 个活跃授课日", FluentIcons.CalendarFilled, AchievementTier.Bronze, activeDays, 7, "天");
        AddCount("tm_d30", "时间与节律", "月度常客", "累计点亮 30 个活跃授课日", FluentIcons.CalendarFilled, AchievementTier.Silver, activeDays, 30, "天");
        AddCount("tm_d100", "时间与节律", "百日讲台", "累计点亮 100 个活跃授课日", FluentIcons.CalendarFilled, AchievementTier.Gold, activeDays, 100, "天");
        AddCount("tm_d200", "时间与节律", "学年全勤", "累计点亮 200 个活跃授课日", FluentIcons.CalendarFilled, AchievementTier.Prism, activeDays, 200, "天");
        AddCount("tm_str_3", "时间与节律", "三日连授", "达成连续 3 天活跃授课", FluentIcons.FlashFilled, AchievementTier.Bronze, longestStreak, 3, "天");
        AddCount("tm_str_7", "时间与节律", "七日不断", "达成连续 7 天活跃授课", FluentIcons.FlashFilled, AchievementTier.Silver, longestStreak, 7, "天");
        AddCount("tm_str_30", "时间与节律", "满月不歇", "达成连续 30 天活跃授课，铁人意志", FluentIcons.FlashFilled, AchievementTier.Prism, longestStreak, 30, "天");

        // 五、奇观与作息（14 项）
        AddBool("qr_early", "奇观与作息", "闻鸡起舞", "在清晨 05:00 — 06:59 使用过 InkGlide", FluentIcons.WeatherSunnyFilled, AchievementTier.Silver, earlyBirdHit, "已解锁清晨足迹", "05:00–06:59 授课解锁");
        AddBool("qr_morn7", "奇观与作息", "早读守护者", "在 07:00 — 07:59 早读时段活跃", FluentIcons.WeatherSunnyFilled, AchievementTier.Bronze, morningReadingHit, "已点亮早读时段", "07:00–07:59 活跃解锁");
        AddCount("qr_gold8", "奇观与作息", "黄金第一节", "在 08:00 — 08:59 累计板书满 100 笔", FluentIcons.ClockFilled, AchievementTier.Silver, hourStrokes[8], 100, "笔");
        AddBool("qr_noon", "奇观与作息", "午休不打烊", "在 12:00 — 13:59 午间时段留下授课记录", FluentIcons.ClockFilled, AchievementTier.Bronze, noonNoRestHit, "午间也在辛勤讲解", "12:00–13:59 活跃解锁");
        AddBool("qr_sunset", "奇观与作息", "落日板书", "在 17:00 — 18:59 傍晚时段授课", FluentIcons.WeatherSunnyFilled, AchievementTier.Bronze, sunsetHit, "余晖映照讲台", "17:00–18:59 活跃解锁");
        AddBool("qr_evening", "奇观与作息", "晚自习之光", "在 19:00 — 21:59 晚自习时段活跃", FluentIcons.WeatherMoonFilled, AchievementTier.Silver, eveningStudyHit, "点亮晚自习课堂", "19:00–21:59 活跃解锁");
        AddBool("qr_late", "奇观与作息", "深夜备课人", "在 22:00 — 23:59 仍在屏幕前书写调试", FluentIcons.WeatherMoonFilled, AchievementTier.Silver, lateNightPrepHit, "夜深了记得早些休息", "22:00–23:59 活跃解锁");
        AddBool("qr_midnight", "奇观与作息", "凌晨修仙党", "在 00:00 — 04:59 竟然还留有操作记录？！", FluentIcons.SparkleFilled, AchievementTier.Gold, midnightCultivatorHit, "传说中的凌晨讲坛", "00:00–04:59 活跃解锁");
        AddCount("qr_weekend", "奇观与作息", "周末坚守", "在周六或周日累计活跃 3 天", FluentIcons.CalendarFilled, AchievementTier.Silver, weekendActiveDays, 3, "天");
        AddCount("qr_monday", "奇观与作息", "周一不emo", "在星期一累计活跃授课 5 次", FluentIcons.CalendarFilled, AchievementTier.Bronze, mondayActiveDays, 5, "个周一");
        AddCount("qr_friday", "奇观与作息", "周五收官王", "在星期五累计活跃授课 5 次", FluentIcons.CalendarFilled, AchievementTier.Bronze, fridayActiveDays, 5, "个周五");
        AddCount("qr_12hrs", "奇观与作息", "全天候讲师", "在 12 个以上不同小时段均留下过记录", FluentIcons.ClockFilled, AchievementTier.Gold, distinctActiveHours, 12, "个时段");
        AddCount("qr_4months", "奇观与作息", "四季相伴", "在 4 个以上不同月份均有活跃授课记录", FluentIcons.CalendarFilled, AchievementTier.Gold, distinctMonths.Count, 4, "个月");
        AddCount("qr_2years", "奇观与作息", "跨年守望", "本机授课记录跨越 2 个及以上自然年", FluentIcons.SparkleFilled, AchievementTier.Prism, distinctYears.Count, 2, "个年份");

        // 六、课后延展（10 项：正经与幽默兼具）
        AddBool("ot_clean3", "课后延展", "准点掌舵", "活跃满 3 天且全部课程准时收官", FluentIcons.ClockFilled, AchievementTier.Bronze,
            activeDays >= 3 && totalOvertimeEvents == 0, "每节课都准时下课", totalOvertimeEvents > 0 ? "已有课后延展记录" : $"活跃 {activeDays}/3 天");
        AddBool("ot_clean15", "课后延展", "铃声守信人", "活跃满 15 天且零课后延展，深受学生爱戴", FluentIcons.ClockFilled, AchievementTier.Gold,
            activeDays >= 15 && totalOvertimeEvents == 0, "15 天零延展典范", totalOvertimeEvents > 0 ? "已有课后延展记录" : $"活跃 {activeDays}/15 天");
        AddCount("ot_ev1", "课后延展", "再耽误两分钟", "首次在下课铃后触发课后延展记录", FluentIcons.TimerFilled, AchievementTier.Bronze, totalOvertimeEvents, 1, "次");
        AddCount("ot_ev3", "课后延展", "讲完这道题就下课", "累计触发课后延展 3 次（全班叹气声）", FluentIcons.TimerFilled, AchievementTier.Bronze, totalOvertimeEvents, 3, "次");
        AddCount("ot_ev15", "课后延展", "下课铃只是参考", "累计触发课后延展 15 次", FluentIcons.TimerFilled, AchievementTier.Silver, totalOvertimeEvents, 15, "次");
        AddCount("ot_ev50", "课后延展", "体育老师已下线", "累计触发课后延展 50 次", FluentIcons.TimerFilled, AchievementTier.Gold, totalOvertimeEvents, 50, "次");
        AddCount("ot_m30", "课后延展", "意犹未尽", "课后延展累计满 30 分钟", FluentIcons.ClockFilled, AchievementTier.Silver, totalOvertimeSec / 60, 30, "分钟");
        AddCount("ot_h2", "课后延展", "讲台磁铁", "课后延展累计满 2 小时，知识实在讲不完", FluentIcons.ClockFilled, AchievementTier.Gold, totalOvertimeSec / 60, 120, "分钟");
        AddCount("ot_day10m", "课后延展", "课间消失术", "单日课后延展累计超过 10 分钟", FluentIcons.FlashFilled, AchievementTier.Silver, maxSingleDayOvertimeSec / 60, 10, "分钟/日");
        AddCount("ot_day3", "课后延展", "三连加时赛", "同一天内触发 3 次课后延展", FluentIcons.FlashFilled, AchievementTier.Gold, maxSingleDayOvertimeEvents, 3, "次/日");

        // 七、学科与联动（10 项）
        AddCount("cf_sub1", "学科与联动", "课表初连", "首次联机 ClassFabric 记录分学科统计", FluentIcons.PlugConnectedFilled, AchievementTier.Bronze, distinctHostSubjects, 1, "个学科");
        AddCount("cf_sub3", "学科与联动", "全科同行", "联机 ClassFabric 覆盖 3 个不同学科", FluentIcons.PlugConnectedFilled, AchievementTier.Silver, distinctHostSubjects, 3, "个学科");
        AddCount("cf_sub6", "学科与联动", "教研通才", "联机 ClassFabric 覆盖 6 个不同学科", FluentIcons.PlugConnectedFilled, AchievementTier.Gold, distinctHostSubjects, 6, "个学科");
        AddCount("cf_sub9", "学科与联动", "九科全满贯", "覆盖 9 个及以上不同课表学科", FluentIcons.PlugConnectedFilled, AchievementTier.Prism, distinctHostSubjects, 9, "个学科");
        AddCount("cf_st200", "学科与联动", "学科专精", "单个学科累计板书满 200 笔", FluentIcons.EditFilled, AchievementTier.Silver, maxSubjectStrokes, 200, "笔");
        AddCount("cf_st1000", "学科与联动", "王牌主科", "单个学科累计板书突破 1,000 笔", FluentIcons.RibbonFilled, AchievementTier.Gold, maxSubjectStrokes, 1000, "笔");
        AddCount("cf_hr5", "学科与联动", "学科马拉松", "单个学科累计授课时长突破 5 小时", FluentIcons.ClockFilled, AchievementTier.Gold, maxSubjectActiveSec / 60, 300, "分钟");
        AddCount("cf_rc50", "学科与联动", "提问大户", "单个学科内累计课堂点名满 50 次", FluentIcons.PeopleFilled, AchievementTier.Silver, maxSubjectRollCalls, 50, "次");
        AddCount("cf_inst30", "学科与联动", "满月老友", "InkGlide 已在本机安装使用满 30 天", FluentIcons.DesktopFilled, AchievementTier.Silver, installedDays, 30, "天");
        AddCount("cf_inst100", "学科与联动", "百日守护", "InkGlide 已在本机安装使用满 100 天", FluentIcons.DesktopFilled, AchievementTier.Gold, installedDays, 100, "天");

        // 八、性能与彩蛋（8 项）
        AddBool("pf_90fps", "性能与彩蛋", "百帧护航", "画布平均帧率达到 90 FPS 且平均负载低于 55%", FluentIcons.FlashFilled, AchievementTier.Gold,
            perfSamples > 0 && avgFps >= 90 && avgLoad < 55,
            $"均帧 {avgFps:0} FPS · 均载 {avgLoad:0}%", "活跃采样达标后解锁");
        AddBool("pf_115fps", "性能与彩蛋", "极速狂飙", "画布平均帧率达到 115 FPS 以上，高刷拉满", FluentIcons.GaugeFilled, AchievementTier.Prism,
            perfSamples >= 5 && avgFps >= 115,
            $"平均 {avgFps:0} FPS", perfSamples < 5 ? $"需 5 次采样（当前 {perfSamples}）" : $"当前 {avgFps:0} / 115 FPS");
        AddBool("pf_light", "性能与彩蛋", "轻盈如羽", "采样满 10 次且平均渲染负载始终 ≤ 10%", FluentIcons.SparkleFilled, AchievementTier.Silver,
            perfSamples >= 10 && avgLoad <= 10,
            $"平均负载仅 {avgLoad:0}%", $"当前采样 {perfSamples} 次 · 负载 {avgLoad:0}%");
        AddCount("pf_peak75", "性能与彩蛋", "显卡热身", "画布峰值渲染负载曾触达 75%（高强度板书！）", FluentIcons.GaugeFilled, AchievementTier.Silver, peakLoad, 75, "%");
        AddCount("pf_s1000", "性能与彩蛋", "千次体检", "累计完成 1,000 次后台画布性能采样", FluentIcons.GaugeFilled, AchievementTier.Gold, perfSamples, 1000, "次");
        AddCount("pf_launch50", "性能与彩蛋", "数字教室常驻", "累计启动 InkGlide 达到 50 次", FluentIcons.PlayFilled, AchievementTier.Silver, totalLaunchCount, 50, "次");
        AddCount("pf_day2h", "性能与彩蛋", "一往无前", "单日累计活跃授课超过 2 小时", FluentIcons.ClockFilled, AchievementTier.Gold, maxSingleDayActiveSec / 60, 120, "分钟/日");
        AddCount("pf_day10p", "性能与彩蛋", "高产板书王", "单日新建 10 页白板或单日展台连拍 10 张", FluentIcons.WhiteboardFilled, AchievementTier.Silver, Math.Max(maxSingleDayPages, maxSingleDayPhotos), 10, "页/张");

        // 额外 2 项终极元成就 → 总计 108 项！
        AddCount("eg_888", "性能与彩蛋", "八八大发", "累计板书突破 888 笔，顺顺利利", FluentIcons.SparkleFilled, AchievementTier.Silver, totalStrokes, 888, "笔");
        AddCount("eg_uptime100", "性能与彩蛋", "百时守候", "累计后台守护运行突破 100 小时", FluentIcons.ShieldCheckmarkFilled, AchievementTier.Gold, (int)Math.Floor(totalUptimeHours), 100, "小时");
        var unlockedBeforeMeta = list.Count(a => a.Unlocked);
        AddCount("eg_meta30", "性能与彩蛋", "成就收藏家", "累计点亮 30 项课堂成就", FluentIcons.RibbonFilled, AchievementTier.Gold, unlockedBeforeMeta, 30, "项");
        AddCount("eg_meta75", "性能与彩蛋", "大满贯导师", "累计点亮 75 项课堂成就，登峰造极", FluentIcons.RibbonFilled, AchievementTier.Prism, unlockedBeforeMeta, 75, "项");

        return list;
    }

    private IReadOnlyList<DailyUsageRecord> GetAllRecordedDaysForAchievements()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        return App.CurrentApp.UsageStats.GetRangeSnapshot(today.AddDays(-730), today);
    }

    private Color ResolveTierColor(AchievementTier tier) => tier switch
    {
        AchievementTier.Prism => IsDarkTheme ? Color.Parse("#FF38BDF8") : Color.Parse("#FF0284C7"),
        AchievementTier.Gold => IsDarkTheme ? Color.Parse("#FFFBBF24") : Color.Parse("#FFD97706"),
        AchievementTier.Silver => IsDarkTheme ? Color.Parse("#FFCBD5E1") : Color.Parse("#FF64748B"),
        _ => IsDarkTheme ? Color.Parse("#FFFB923C") : Color.Parse("#FFEA580C")
    };

    private static string ResolveTierName(AchievementTier tier) => tier switch
    {
        AchievementTier.Prism => "璀璨",
        AchievementTier.Gold => "金质",
        AchievementTier.Silver => "银质",
        _ => "铜质"
    };

    private void BuildAchievementsSubPage(StackPanel host, StackPanel headerActions)
    {
        var all = EvaluateClassroomAchievements();
        var unlockedCount = all.Count(a => a.Unlocked);
        var pct = all.Count > 0 ? (int)Math.Round(100.0 * unlockedCount / all.Count) : 0;

        // 顶部状态筛选（全部 / 已解锁 / 进行中）
        var filterPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        (AchievementFilter Filter, string Label)[] filters =
        [
            (AchievementFilter.All, $"全部 ({all.Count})"),
            (AchievementFilter.Unlocked, $"已解锁 ({unlockedCount})"),
            (AchievementFilter.InProgress, $"进行中 ({all.Count - unlockedCount})")
        ];
        foreach (var f in filters)
        {
            var captured = f.Filter;
            var selected = captured == _achievementFilter;
            var btn = new Button
            {
                Padding = new Thickness(10, 5),
                CornerRadius = new CornerRadius(5),
                Background = selected ? ResolveSubtleSurfaceBrush() : Brushes.Transparent,
                BorderBrush = selected ? ResolveCardStrokeBrush() : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Content = new TextBlock
                {
                    Text = f.Label,
                    FontSize = 12,
                    FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
                    Foreground = selected ? ResolvePrimaryTextBrush() : ResolveSecondaryTextBrush()
                }
            };
            btn.Click += (_, _) =>
            {
                if (_achievementFilter == captured) return;
                _achievementFilter = captured;
                RenderCurrentPage();
            };
            filterPanel.Children.Add(btn);
        }

        headerActions.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(3),
            Background = ResolveCardBackgroundBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            Child = filterPanel
        });

        // 1. 成就总览头卡
        var prismCount = all.Count(a => a.Unlocked && a.Tier == AchievementTier.Prism);
        var goldCount = all.Count(a => a.Unlocked && a.Tier == AchievementTier.Gold);
        var silverCount = all.Count(a => a.Unlocked && a.Tier == AchievementTier.Silver);
        var bronzeCount = all.Count(a => a.Unlocked && a.Tier == AchievementTier.Bronze);

        var heroDonut = new SmoothDonutRingControl
        {
            Width = 96,
            Height = 96,
            Slices =
            [
                new DonutSliceItem("璀璨", prismCount, ResolveTierColor(AchievementTier.Prism)),
                new DonutSliceItem("金质", goldCount, ResolveTierColor(AchievementTier.Gold)),
                new DonutSliceItem("银质", silverCount, ResolveTierColor(AchievementTier.Silver)),
                new DonutSliceItem("铜质", bronzeCount, ResolveTierColor(AchievementTier.Bronze)),
                new DonutSliceItem("未解锁", Math.Max(0, all.Count - unlockedCount), IsDarkTheme ? Color.Parse("#24FFFFFF") : Color.Parse("#18000000"))
            ],
            TrackBrush = ResolveDialTrackBrush(),
            PrimaryTextBrush = ResolvePrimaryTextBrush(),
            SecondaryTextBrush = ResolveSecondaryTextBrush(),
            CenterValueText = $"{pct}%",
            CenterSubtitleText = $"{unlockedCount}/{all.Count}",
            VerticalAlignment = VerticalAlignment.Center
        };

        var tierStrip = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Margin = new Thickness(0, 4, 0, 0),
            Children =
            {
                CreateTierSummaryDot("璀璨", prismCount, ResolveTierColor(AchievementTier.Prism)),
                CreateTierSummaryDot("金质", goldCount, ResolveTierColor(AchievementTier.Gold)),
                CreateTierSummaryDot("银质", silverCount, ResolveTierColor(AchievementTier.Silver)),
                CreateTierSummaryDot("铜质", bronzeCount, ResolveTierColor(AchievementTier.Bronze))
            }
        };

        var heroOverlay = new Grid
        {
            Children =
            {
                new AnnualReviewBackdropControl
                {
                    WatermarkText = $"{unlockedCount}/{all.Count}",
                    IsCompactRibbon = true,
                    IsDarkTheme = IsDarkTheme
                },
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,18,*"),
                    Margin = new Thickness(20, 16),
                    Children =
                    {
                        heroDonut,
                        SetCol(new StackPanel
                        {
                            Spacing = 6,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                new TextBlock
                                {
                                    Text = $"已解锁 {unlockedCount} / {all.Count} 项课堂成就",
                                    FontSize = 19,
                                    FontWeight = FontWeight.SemiBold
                                },
                                new TextBlock
                                {
                                    Text = "由本机真实授课、板书、互动、课后延展与画布性能数据实时驱动，覆盖 8 大维度。",
                                    FontSize = 12,
                                    Foreground = ResolveSecondaryTextBrush(),
                                    TextWrapping = TextWrapping.Wrap
                                },
                                tierStrip
                            }
                        }, 2)
                    }
                }
            }
        };

        host.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            BoxShadow = ResolveCardElevationShadow(),
            ClipToBounds = true,
            Child = heroOverlay
        });

        // 2. 分类筛选条（8 大主题快速定位）
        var categories = new List<string> { "全部" };
        categories.AddRange(all.Select(a => a.Category).Distinct());
        var catWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var cat in categories)
        {
            var capturedCat = cat;
            var isSel = string.Equals(_achievementCategoryFilter, capturedCat, StringComparison.Ordinal);
            var catBtn = new Button
            {
                Padding = new Thickness(10, 4),
                Margin = new Thickness(0, 0, 6, 6),
                CornerRadius = new CornerRadius(6),
                Background = isSel ? ResolveSubtleSurfaceBrush() : Brushes.Transparent,
                BorderBrush = isSel ? ResolveCardStrokeBrush() : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Content = new TextBlock
                {
                    Text = capturedCat,
                    FontSize = 12,
                    FontWeight = isSel ? FontWeight.SemiBold : FontWeight.Normal,
                    Foreground = isSel ? ResolvePrimaryTextBrush() : ResolveSecondaryTextBrush()
                }
            };
            catBtn.Click += (_, _) =>
            {
                if (string.Equals(_achievementCategoryFilter, capturedCat, StringComparison.Ordinal)) return;
                _achievementCategoryFilter = capturedCat;
                RenderCurrentPage();
            };
            catWrap.Children.Add(catBtn);
        }
        host.Children.Add(catWrap);

        // 3. 筛选后的 3 列荣誉徽章网格
        var scoped = string.Equals(_achievementCategoryFilter, "全部", StringComparison.Ordinal)
            ? all
            : all.Where(a => string.Equals(a.Category, _achievementCategoryFilter, StringComparison.Ordinal)).ToList();

        var filtered = _achievementFilter switch
        {
            AchievementFilter.Unlocked => scoped.Where(a => a.Unlocked).ToList(),
            AchievementFilter.InProgress => scoped.Where(a => !a.Unlocked).ToList(),
            _ => scoped.OrderByDescending(a => a.Unlocked).ThenByDescending(a => a.ProgressRatio).ToList()
        };

        if (filtered.Count == 0)
        {
            host.Children.Add(CreateBentoCardShell(new TextBlock
            {
                Text = _achievementFilter == AchievementFilter.Unlocked
                    ? "该分类下尚未解锁成就，继续在课堂中探索即可点亮。"
                    : "该分类下的成就已全部圆满达成！",
                FontSize = 13,
                Foreground = ResolveSecondaryTextBrush(),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 18)
            }));
            return;
        }

        for (var i = 0; i < filtered.Count; i += 3)
        {
            var row = new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("*,*,*"),
                ColumnSpacing = 12
            };
            for (var c = 0; c < 3 && i + c < filtered.Count; c++)
            {
                row.Children.Add(SetCol(BuildAchievementMedalCard(filtered[i + c]), c));
            }
            host.Children.Add(row);
        }
    }

    private Border BuildAchievementMedalCard(ClassroomAchievementItem item)
    {
        var tierColor = ResolveTierColor(item.Tier);
        var medal = new AchievementMedalControl
        {
            Width = 44,
            Height = 44,
            IconGlyph = item.IconGlyph,
            AccentColor = tierColor,
            IsUnlocked = item.Unlocked,
            IsDarkTheme = IsDarkTheme,
            VerticalAlignment = VerticalAlignment.Top
        };

        var cardContent = new StackPanel
        {
            Spacing = 9,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,11,*"),
                    Children =
                    {
                        medal,
                        SetCol(new StackPanel
                        {
                            Spacing = 3,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                new Grid
                                {
                                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                                    Children =
                                    {
                                        new TextBlock
                                        {
                                            Text = item.Title,
                                            FontSize = 13.5,
                                            FontWeight = FontWeight.SemiBold,
                                            TextTrimming = TextTrimming.CharacterEllipsis
                                        },
                                        SetCol(CreateStatusPill(
                                            ResolveTierName(item.Tier),
                                            item.Unlocked ? tierColor : Color.Parse("#FF767676"),
                                            showDot: false), 1)
                                    }
                                },
                                new TextBlock
                                {
                                    Text = item.Category,
                                    FontSize = 11,
                                    Foreground = ResolveSecondaryTextBrush()
                                }
                            }
                        }, 2)
                    }
                },
                new TextBlock
                {
                    Text = item.Description,
                    FontSize = 11.5,
                    Foreground = ResolveSecondaryTextBrush(),
                    TextWrapping = TextWrapping.Wrap,
                    MinHeight = 32
                },
                new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        CreateResponsiveProgressBar(item.Unlocked ? 1.0 : item.ProgressRatio, item.Unlocked ? tierColor : Color.Parse("#FF767676"), height: 4),
                        new TextBlock
                        {
                            Text = item.ProgressLabel,
                            FontSize = 11,
                            Foreground = item.Unlocked ? new SolidColorBrush(tierColor) : ResolveSecondaryTextBrush(),
                            FontWeight = item.Unlocked ? FontWeight.Medium : FontWeight.Normal
                        }
                    }
                }
            }
        };

        return new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(13, 12),
            Background = ResolveCardBackgroundBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            BoxShadow = ResolveCardElevationShadow(),
            Opacity = item.Unlocked ? 1.0 : 0.78,
            Child = cardContent
        };
    }

    private StackPanel CreateTierSummaryDot(string label, int count, Color color) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 5,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            new Border
            {
                Width = 7,
                Height = 7,
                CornerRadius = new CornerRadius(3.5),
                Background = new SolidColorBrush(color),
                VerticalAlignment = VerticalAlignment.Center
            },
            new TextBlock
            {
                Text = $"{label} {count}",
                FontSize = 12,
                Foreground = ResolveSecondaryTextBrush(),
                VerticalAlignment = VerticalAlignment.Center
            }
        }
    };
}
