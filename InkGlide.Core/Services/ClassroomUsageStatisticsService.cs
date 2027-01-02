using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using InkGlide.Core.Paths;

namespace InkGlide.Core.Services;

public sealed class HourlyUsageBucket
{
    public int Hour { get; set; }
    public int AnnotationStrokes { get; set; }
    public int WhiteboardStrokes { get; set; }
    public int PptFlips { get; set; }
    public int BoothPhotos { get; set; }
    public int RollCalls { get; set; }
    public int ActiveSeconds { get; set; }
    public int OvertimeSeconds { get; set; }
    public double TotalFpsSampled { get; set; }
    public double TotalLoadPercentSampled { get; set; }
    public int PeakLoadPercent { get; set; }
    public int PerformanceSamples { get; set; }

    [JsonIgnore]
    public double AverageFps => PerformanceSamples > 0 ? TotalFpsSampled / PerformanceSamples : 0;

    [JsonIgnore]
    public double AverageLoadPercent => PerformanceSamples > 0 ? TotalLoadPercentSampled / PerformanceSamples : 0;
}

public sealed class LessonUsageRecord
{
    public string LessonKey { get; set; } = string.Empty;
    public string SubjectName { get; set; } = "日常自由授课";
    public bool FromHostSchedule { get; set; }
    public int AnnotationStrokes { get; set; }
    public int WhiteboardStrokes { get; set; }
    public int WhiteboardPages { get; set; }
    public int PptFlips { get; set; }
    public int BoothPhotos { get; set; }
    public int RollCalls { get; set; }
    public int ActiveSeconds { get; set; }
    public int OvertimeSeconds { get; set; }
    public int OvertimeEvents { get; set; }
    public double TotalFpsSampled { get; set; }
    public double TotalLoadPercentSampled { get; set; }
    public int PeakLoadPercent { get; set; }
    public int PerformanceSamples { get; set; }

    [JsonIgnore]
    public int TotalStrokes => AnnotationStrokes + WhiteboardStrokes;

    [JsonIgnore]
    public double AverageFps => PerformanceSamples > 0 ? TotalFpsSampled / PerformanceSamples : 0;

    [JsonIgnore]
    public double AverageLoadPercent => PerformanceSamples > 0 ? TotalLoadPercentSampled / PerformanceSamples : 0;
}

public sealed class DailyUsageRecord
{
    public string DateIso { get; set; } = string.Empty;
    public int AnnotationStrokes { get; set; }
    public int WhiteboardStrokes { get; set; }
    public int WhiteboardPages { get; set; }
    public int PptSessions { get; set; }
    public int PptFlips { get; set; }
    public int BoothSessions { get; set; }
    public int BoothPhotos { get; set; }
    public int RollCalls { get; set; }
    public int TimerUses { get; set; }
    public int ActiveSeconds { get; set; }
    public int OvertimeSeconds { get; set; }
    public int OvertimeEvents { get; set; }
    public int ShapesSnapped { get; set; }
    public int EraserUses { get; set; }
    public int ClearScreenCount { get; set; }
    public int FreezeCount { get; set; }
    public int ScreenshotCount { get; set; }
    public double TotalFpsSampled { get; set; }
    public double TotalLoadPercentSampled { get; set; }
    public int PeakLoadPercent { get; set; }
    public int PerformanceSamples { get; set; }
    public List<HourlyUsageBucket> Hours { get; set; } = [];
    public List<LessonUsageRecord> Lessons { get; set; } = [];

    [JsonIgnore]
    public int TotalStrokes => AnnotationStrokes + WhiteboardStrokes;

    [JsonIgnore]
    public double AverageFps => PerformanceSamples > 0 ? TotalFpsSampled / PerformanceSamples : 0;

    [JsonIgnore]
    public double AverageLoadPercent => PerformanceSamples > 0 ? TotalLoadPercentSampled / PerformanceSamples : 0;
}

public sealed class UsageStatisticsDocument
{
    public int SchemaVersion { get; set; } = 2;
    public DateTimeOffset? FirstInstalledUtc { get; set; }
    public long TotalAppRunSeconds { get; set; }
    public int SessionLaunchCount { get; set; }
    public List<DailyUsageRecord> Days { get; set; } = [];
}

public sealed record UsageOverviewMetadata(
    DateTimeOffset FirstInstalledUtc,
    long TotalAppRunSeconds,
    int SessionLaunchCount,
    IReadOnlyList<int> AvailableYears);

public sealed record LessonContextInfo(string LessonKey, string SubjectName, bool FromHostSchedule);

/// <summary>
/// 本地课堂使用与渲染性能统计服务：
/// 仅在本机按日、按小时及按 ClassFabric 课表课节聚合保存，不上传任何数据。
/// </summary>
public sealed class ClassroomUsageStatisticsService : IDisposable
{
    private const int RetentionDays = 730;
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private readonly Func<LessonContextInfo> _lessonContextProvider;
    private readonly object _sync = new();
    private readonly object _ioSync = new();
    private readonly Timer _flushTimer;

    private UsageStatisticsDocument _doc = new();
    private bool _dirty;
    private bool _loadFailedIo;
    private bool _disposed;

    public string? LastCorruptBackupPath { get; private set; }
    public event Action? StatisticsChanged;

    public ClassroomUsageStatisticsService(
        InkGlidePathResolver paths,
        Func<LessonContextInfo> lessonContextProvider)
    {
        _filePath = Path.Combine(paths.DataDirectory, "usage_stats.json");
        _lessonContextProvider = lessonContextProvider;
        LoadFromDisk();
        EnsureInstallMetadataInitialized(paths.DataDirectory);
        _flushTimer = new Timer(_ => FlushIfDirty(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    private void EnsureInstallMetadataInitialized(string dataDirectory)
    {
        lock (_sync)
        {
            if (_doc.FirstInstalledUtc is null)
            {
                var earliest = DateTimeOffset.UtcNow;
                try
                {
                    if (File.Exists(_filePath))
                    {
                        var fileCreated = new DateTimeOffset(File.GetCreationTimeUtc(_filePath), TimeSpan.Zero);
                        if (fileCreated.Year >= 2024 && fileCreated < earliest) earliest = fileCreated;
                    }

                    if (Directory.Exists(dataDirectory))
                    {
                        var dirCreated = new DateTimeOffset(Directory.GetCreationTimeUtc(dataDirectory), TimeSpan.Zero);
                        if (dirCreated.Year >= 2024 && dirCreated < earliest) earliest = dirCreated;
                    }

                    foreach (var d in _doc.Days)
                    {
                        if (TryParseIsoDate(d.DateIso, out var dt))
                        {
                            var dayStart = new DateTimeOffset(dt.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local)).ToUniversalTime();
                            if (dayStart < earliest) earliest = dayStart;
                        }
                    }
                }
                catch
                {
                    // 磁盘元信息读取受限时回退至当前时刻。
                }

                _doc.FirstInstalledUtc = earliest;
            }

            _doc.SessionLaunchCount = Math.Max(1, _doc.SessionLaunchCount + 1);
            if (!_loadFailedIo)
            {
                _dirty = true;
            }
        }
    }

    public void RecordAppUptimeTick(int elapsedSeconds)
    {
        if (elapsedSeconds <= 0) return;
        lock (_sync)
        {
            _doc.TotalAppRunSeconds += elapsedSeconds;
            _dirty = true;
        }
    }

    public UsageOverviewMetadata GetOverviewMetadata()
    {
        lock (_sync)
        {
            var firstUtc = _doc.FirstInstalledUtc ?? DateTimeOffset.UtcNow;
            var years = _doc.Days
                .Select(d => TryParseIsoDate(d.DateIso, out var dt) ? dt.Year : 0)
                .Where(y => y >= 2020)
                .Distinct()
                .OrderByDescending(y => y)
                .ToList();
            return new UsageOverviewMetadata(
                firstUtc,
                Math.Max(0, _doc.TotalAppRunSeconds),
                Math.Max(1, _doc.SessionLaunchCount),
                years);
        }
    }

    public void RecordStroke(bool isWhiteboard, bool isSnappedShape = false)
    {
        MutateNow((day, hour, lesson) =>
        {
            if (isWhiteboard)
            {
                day.WhiteboardStrokes++;
                hour.WhiteboardStrokes++;
                lesson.WhiteboardStrokes++;
            }
            else
            {
                day.AnnotationStrokes++;
                hour.AnnotationStrokes++;
                lesson.AnnotationStrokes++;
            }

            if (isSnappedShape)
            {
                day.ShapesSnapped++;
            }
        });
    }

    public void RecordEraserUsed()
    {
        MutateNow((day, _, _) => day.EraserUses++);
    }

    public void RecordScreenCleared()
    {
        MutateNow((day, _, _) => day.ClearScreenCount++);
    }

    public void RecordScreenFrozen()
    {
        MutateNow((day, _, _) => day.FreezeCount++);
    }

    public void RecordScreenshotCaptured()
    {
        MutateNow((day, _, _) => day.ScreenshotCount++);
    }

    /// <summary>
    /// 采样一次课后延续讲授（拖堂）周期，归属到刚刚下课的对应学科。
    /// </summary>
    public void RecordOvertimeSample(int overtimeSeconds, string subjectName, string lessonKey, bool isNewOvertimeSession)
    {
        if (overtimeSeconds <= 0 || string.IsNullOrWhiteSpace(subjectName)) return;

        var now = DateTime.Now;
        var dateIso = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var ctx = new LessonContextInfo(
            string.IsNullOrWhiteSpace(lessonKey) ? $"host:{subjectName}:overtime" : lessonKey,
            subjectName.Trim(),
            true);

        lock (_sync)
        {
            var day = GetOrCreateDayLocked(dateIso);
            var hour = GetOrCreateHourLocked(day, now.Hour);
            var lesson = GetOrCreateLessonLocked(day, ctx);

            day.OvertimeSeconds += overtimeSeconds;
            hour.OvertimeSeconds += overtimeSeconds;
            lesson.OvertimeSeconds += overtimeSeconds;

            if (isNewOvertimeSession)
            {
                day.OvertimeEvents++;
                lesson.OvertimeEvents++;
            }

            _dirty = true;
        }

        StatisticsChanged?.Invoke();
    }

    public void RecordWhiteboardPageAdded()
    {
        MutateNow((day, _, lesson) =>
        {
            day.WhiteboardPages++;
            lesson.WhiteboardPages++;
        });
    }

    public void RecordPptSlideshowEntered()
    {
        MutateNow((day, _, _) => day.PptSessions++);
    }

    public void RecordPptSlideFlipped()
    {
        MutateNow((day, hour, lesson) =>
        {
            day.PptFlips++;
            hour.PptFlips++;
            lesson.PptFlips++;
        });
    }

    public void RecordBoothOpened()
    {
        MutateNow((day, _, _) => day.BoothSessions++);
    }

    public void RecordBoothPhotoCaptured()
    {
        MutateNow((day, hour, lesson) =>
        {
            day.BoothPhotos++;
            hour.BoothPhotos++;
            lesson.BoothPhotos++;
        });
    }

    public void RecordRollCall(int count = 1)
    {
        if (count <= 0) return;
        MutateNow((day, hour, lesson) =>
        {
            day.RollCalls += count;
            hour.RollCalls += count;
            lesson.RollCalls += count;
        });
    }

    public void RecordTimerStarted()
    {
        MutateNow((day, _, _) => day.TimerUses++);
    }

    /// <summary>
    /// 采样一次活跃授课周期时长与当前画布渲染性能，归入当天、当前小时及当前课程。
    /// </summary>
    public void RecordActiveSample(int activeSeconds, double renderFps, int loadPercent)
    {
        if (activeSeconds <= 0) return;
        var clampedFps = double.IsFinite(renderFps) ? Math.Clamp(renderFps, 0, 500) : 0;
        var clampedLoad = Math.Clamp(loadPercent, 0, 100);

        MutateNow((day, hour, lesson) =>
        {
            day.ActiveSeconds += activeSeconds;
            hour.ActiveSeconds += activeSeconds;
            lesson.ActiveSeconds += activeSeconds;

            if (clampedFps > 0.5)
            {
                day.TotalFpsSampled += clampedFps;
                day.TotalLoadPercentSampled += clampedLoad;
                day.PeakLoadPercent = Math.Max(day.PeakLoadPercent, clampedLoad);
                day.PerformanceSamples++;

                hour.TotalFpsSampled += clampedFps;
                hour.TotalLoadPercentSampled += clampedLoad;
                hour.PeakLoadPercent = Math.Max(hour.PeakLoadPercent, clampedLoad);
                hour.PerformanceSamples++;

                lesson.TotalFpsSampled += clampedFps;
                lesson.TotalLoadPercentSampled += clampedLoad;
                lesson.PeakLoadPercent = Math.Max(lesson.PeakLoadPercent, clampedLoad);
                lesson.PerformanceSamples++;
            }
        });
    }

    /// <summary>
    /// 启动时将已有的点名历史按本地日期补齐到对应统计日，避免老数据缺失。
    /// </summary>
    public void MergeHistoricalRollCalls(IEnumerable<DateTimeOffset> drawTimestampsUtc)
    {
        var grouped = drawTimestampsUtc
            .Select(ts => ts.ToLocalTime())
            .GroupBy(dt => dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        var changed = false;
        lock (_sync)
        {
            foreach (var dayGroup in grouped)
            {
                var day = GetOrCreateDayLocked(dayGroup.Key);
                foreach (var hourGroup in dayGroup.GroupBy(d => d.Hour))
                {
                    var bucket = GetOrCreateHourLocked(day, hourGroup.Key);
                    var hourCount = hourGroup.Count();
                    if (hourCount > bucket.RollCalls)
                    {
                        bucket.RollCalls = hourCount;
                        changed = true;
                    }
                }

                var hourlyTotal = day.Hours.Sum(h => h.RollCalls);
                var targetDayTotal = Math.Max(dayGroup.Count(), hourlyTotal);
                if (targetDayTotal > day.RollCalls)
                {
                    var delta = targetDayTotal - day.RollCalls;
                    day.RollCalls = targetDayTotal;
                    var fallbackLesson = GetOrCreateLessonLocked(day, new LessonContextInfo("free", "日常自由授课", false));
                    fallbackLesson.RollCalls += delta;
                    changed = true;
                }
            }

            if (changed)
            {
                _dirty = true;
            }
        }

        if (changed)
        {
            StatisticsChanged?.Invoke();
        }
    }

    public DailyUsageRecord GetDaySnapshot(DateOnly date)
    {
        var iso = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        lock (_sync)
        {
            var found = _doc.Days.FirstOrDefault(d => string.Equals(d.DateIso, iso, StringComparison.Ordinal));
            return found is null ? new DailyUsageRecord { DateIso = iso } : CloneDay(found);
        }
    }

    public IReadOnlyList<DailyUsageRecord> GetRangeSnapshot(DateOnly startDate, DateOnly endDate)
    {
        var results = new List<DailyUsageRecord>();
        lock (_sync)
        {
            var map = new Dictionary<string, DailyUsageRecord>(_doc.Days.Count, StringComparer.Ordinal);
            foreach (var day in _doc.Days)
            {
                if (!string.IsNullOrWhiteSpace(day.DateIso) && !map.ContainsKey(day.DateIso))
                {
                    map[day.DateIso] = day;
                }
            }

            for (var cursor = startDate; cursor <= endDate; cursor = cursor.AddDays(1))
            {
                var iso = cursor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                results.Add(map.TryGetValue(iso, out var existing)
                    ? CloneDay(existing)
                    : new DailyUsageRecord { DateIso = iso });
            }
        }
        return results;
    }

    public void ClearAll()
    {
        lock (_sync)
        {
            var keepInstalled = _doc.FirstInstalledUtc;
            _doc = new UsageStatisticsDocument
            {
                FirstInstalledUtc = keepInstalled ?? DateTimeOffset.UtcNow,
                SessionLaunchCount = 1
            };
            _loadFailedIo = false;
            _dirty = true;
        }
        FlushIfDirty();
        StatisticsChanged?.Invoke();
    }

    public void FlushIfDirty()
    {
        lock (_ioSync)
        {
            string? json;
            lock (_sync)
            {
                if (!_dirty) return;
                if (_loadFailedIo && File.Exists(_filePath))
                {
                    // 启动加载曾因瞬时 I/O 失败，避免将空文档覆盖回磁盘上的既有历史文件。
                    return;
                }

                PruneOldDaysLocked();
                json = JsonSerializer.Serialize(_doc, SerializerOptions);
                _dirty = false;
            }

            string? tmp = null;
            try
            {
                var dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                tmp = $"{_filePath}.{Guid.NewGuid():N}.tmp";
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    fs.Flush(flushToDisk: true);
                }

                File.Move(tmp, _filePath, overwrite: true);
                tmp = null;
            }
            catch
            {
                lock (_sync)
                {
                    _dirty = true;
                }
            }
            finally
            {
                if (tmp is not null)
                {
                    try
                    {
                        if (File.Exists(tmp)) File.Delete(tmp);
                    }
                    catch
                    {
                        // 忽略临时文件清理异常。
                    }
                }
            }
        }
    }

    private void MutateNow(Action<DailyUsageRecord, HourlyUsageBucket, LessonUsageRecord> mutator)
    {
        var now = DateTime.Now;
        var dateIso = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var lessonCtx = SafeResolveLessonContext();

        lock (_sync)
        {
            var day = GetOrCreateDayLocked(dateIso);
            var hour = GetOrCreateHourLocked(day, now.Hour);
            var lesson = GetOrCreateLessonLocked(day, lessonCtx);
            mutator(day, hour, lesson);
            _dirty = true;
        }

        StatisticsChanged?.Invoke();
    }

    private LessonContextInfo SafeResolveLessonContext()
    {
        try
        {
            var ctx = _lessonContextProvider();
            if (!string.IsNullOrWhiteSpace(ctx.SubjectName))
            {
                return ctx;
            }
        }
        catch
        {
            // 上下文解析失败时归入自由授课。
        }

        return new LessonContextInfo("free", "日常自由授课", false);
    }

    private DailyUsageRecord GetOrCreateDayLocked(string dateIso)
    {
        var existing = _doc.Days.FirstOrDefault(d => string.Equals(d.DateIso, dateIso, StringComparison.Ordinal));
        if (existing is not null)
        {
            return existing;
        }

        var created = new DailyUsageRecord { DateIso = dateIso };
        _doc.Days.Add(created);
        return created;
    }

    private static HourlyUsageBucket GetOrCreateHourLocked(DailyUsageRecord day, int hour)
    {
        var clamped = Math.Clamp(hour, 0, 23);
        var existing = day.Hours.FirstOrDefault(h => h.Hour == clamped);
        if (existing is not null)
        {
            return existing;
        }

        var created = new HourlyUsageBucket { Hour = clamped };
        day.Hours.Add(created);
        return created;
    }

    private static LessonUsageRecord GetOrCreateLessonLocked(DailyUsageRecord day, LessonContextInfo ctx)
    {
        var existing = day.Lessons.FirstOrDefault(l =>
            string.Equals(l.LessonKey, ctx.LessonKey, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing;
        }

        var created = new LessonUsageRecord
        {
            LessonKey = ctx.LessonKey,
            SubjectName = ctx.SubjectName,
            FromHostSchedule = ctx.FromHostSchedule
        };
        day.Lessons.Add(created);
        return created;
    }

    private void PruneOldDaysLocked()
    {
        var cutoffIso = DateOnly.FromDateTime(DateTime.Now).AddDays(-RetentionDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _doc.Days.RemoveAll(d => string.CompareOrdinal(d.DateIso, cutoffIso) < 0);
    }

    private void LoadFromDisk()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<UsageStatisticsDocument>(json, SerializerOptions);
            if (loaded?.Days is not null)
            {
                _doc = loaded;
            }
            else
            {
                LastCorruptBackupPath = TryBackupCorruptFile(_filePath);
                _doc = new UsageStatisticsDocument();
            }
        }
        catch (JsonException)
        {
            LastCorruptBackupPath = TryBackupCorruptFile(_filePath);
            _doc = new UsageStatisticsDocument();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _loadFailedIo = true;
            _doc = new UsageStatisticsDocument();
        }
        catch
        {
            LastCorruptBackupPath = TryBackupCorruptFile(_filePath);
            _doc = new UsageStatisticsDocument();
        }
    }

    private static bool TryParseIsoDate(string? dateIso, out DateOnly result)
    {
        if (DateOnly.TryParseExact(dateIso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
        {
            return true;
        }

        return DateOnly.TryParse(dateIso, CultureInfo.InvariantCulture, DateTimeStyles.None, out result);
    }

    private static string? TryBackupCorruptFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return null;
            }

            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            var backupPath = $"{filePath}.corrupt-{stamp}.bak";
            File.Copy(filePath, backupPath, overwrite: true);
            return backupPath;
        }
        catch
        {
            return null;
        }
    }

    private static DailyUsageRecord CloneDay(DailyUsageRecord src) => new()
    {
        DateIso = src.DateIso,
        AnnotationStrokes = src.AnnotationStrokes,
        WhiteboardStrokes = src.WhiteboardStrokes,
        WhiteboardPages = src.WhiteboardPages,
        PptSessions = src.PptSessions,
        PptFlips = src.PptFlips,
        BoothSessions = src.BoothSessions,
        BoothPhotos = src.BoothPhotos,
        RollCalls = src.RollCalls,
        TimerUses = src.TimerUses,
        ActiveSeconds = src.ActiveSeconds,
        OvertimeSeconds = src.OvertimeSeconds,
        OvertimeEvents = src.OvertimeEvents,
        ShapesSnapped = src.ShapesSnapped,
        EraserUses = src.EraserUses,
        ClearScreenCount = src.ClearScreenCount,
        FreezeCount = src.FreezeCount,
        ScreenshotCount = src.ScreenshotCount,
        TotalFpsSampled = src.TotalFpsSampled,
        TotalLoadPercentSampled = src.TotalLoadPercentSampled,
        PeakLoadPercent = src.PeakLoadPercent,
        PerformanceSamples = src.PerformanceSamples,
        Hours = src.Hours.Select(h => new HourlyUsageBucket
        {
            Hour = h.Hour,
            AnnotationStrokes = h.AnnotationStrokes,
            WhiteboardStrokes = h.WhiteboardStrokes,
            PptFlips = h.PptFlips,
            BoothPhotos = h.BoothPhotos,
            RollCalls = h.RollCalls,
            ActiveSeconds = h.ActiveSeconds,
            OvertimeSeconds = h.OvertimeSeconds,
            TotalFpsSampled = h.TotalFpsSampled,
            TotalLoadPercentSampled = h.TotalLoadPercentSampled,
            PeakLoadPercent = h.PeakLoadPercent,
            PerformanceSamples = h.PerformanceSamples
        }).ToList(),
        Lessons = src.Lessons.Select(l => new LessonUsageRecord
        {
            LessonKey = l.LessonKey,
            SubjectName = l.SubjectName,
            FromHostSchedule = l.FromHostSchedule,
            AnnotationStrokes = l.AnnotationStrokes,
            WhiteboardStrokes = l.WhiteboardStrokes,
            WhiteboardPages = l.WhiteboardPages,
            PptFlips = l.PptFlips,
            BoothPhotos = l.BoothPhotos,
            RollCalls = l.RollCalls,
            ActiveSeconds = l.ActiveSeconds,
            OvertimeSeconds = l.OvertimeSeconds,
            OvertimeEvents = l.OvertimeEvents,
            TotalFpsSampled = l.TotalFpsSampled,
            TotalLoadPercentSampled = l.TotalLoadPercentSampled,
            PeakLoadPercent = l.PeakLoadPercent,
            PerformanceSamples = l.PerformanceSamples
        }).ToList()
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _flushTimer.Dispose();
        FlushIfDirty();
    }
}
