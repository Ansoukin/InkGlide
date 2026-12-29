using System.Security.Cryptography;
using System.Text.Json;
using ClassIsland.Suite.Protocol.Models;
using InkGlide.Core.Models;
using InkGlide.Core.Services;
using InkGlide.Core.Suite;
using InkGlide.FRandom.Engine;
using InkGlide.FRandom.Models;

namespace InkGlide.FRandom.Services;

public sealed record DrawExecutionOutcome(
    bool Succeeded,
    string StatusMessage,
    DrawHistoryEntry? Entry = null,
    string? AnnouncementText = null);

/// <summary>
/// FRandom 总调度中枢：串联点名/闪抽/抽奖/随机数、课表联动学科切名单与动态编排、
/// 课间防乱抽策略、防连点冷却、双轨语音与岛条提醒，以及 ClassFabric 精准校时偏移。
/// </summary>
public sealed class FRandomCoordinatorService : IDisposable
{
    private readonly InkGlideSettingsService _settingsService;
    private readonly InkGlideFabricBusService _fabricBus;
    private readonly FRandomStoreService _store;
    private readonly FRandomSpeechService _speech;

    private DateTimeOffset _lastQuickPickUtc = DateTimeOffset.MinValue;
    private TimeSpan _hostClockOffset = TimeSpan.Zero;
    private string? _activeSubjectName;
    private int _currentLessonState;

    public string? ActiveSubjectName => _activeSubjectName;
    public bool IsInBreakState => _currentLessonState is 2 or 3;
    public bool IsHostClockSynced { get; private set; }
    public string ClockSyncSummary { get; private set; } = "使用本机系统时间";

    public event Action<DrawHistoryEntry, string>? DrawCompleted;
    public event Action<string>? CourseLinkageNotified;

    public FRandomCoordinatorService(
        InkGlideSettingsService settingsService,
        InkGlideFabricBusService fabricBus,
        FRandomStoreService store,
        FRandomSpeechService speech)
    {
        _settingsService = settingsService;
        _fabricBus = fabricBus;
        _store = store;
        _speech = speech;

        _fabricBus.HostSynchronized += OnHostSynchronized;
        _fabricBus.LessonsStateChanged += OnLessonsStateChanged;
    }

    public DateTimeOffset GetSynchronizedLocalNow() =>
        _settingsService.Current.FRandomTimerSyncHostTime && IsHostClockSynced
            ? DateTimeOffset.Now + _hostClockOffset
            : DateTimeOffset.Now;

    public async Task RefreshHostClockOffsetAsync(CancellationToken cancellationToken = default)
    {
        if (!_fabricBus.IsConnected || !_settingsService.Current.FRandomTimerSyncHostTime)
        {
            IsHostClockSynced = false;
            ClockSyncSummary = "独立运行 · 使用本机系统时间";
            return;
        }

        var exact = await _fabricBus.GetExactTimeAsync(cancellationToken).ConfigureAwait(false);
        if (exact is not null)
        {
            _hostClockOffset = exact.LocalTime - DateTimeOffset.Now;
            IsHostClockSynced = true;
            ClockSyncSummary = $"已同步 ClassFabric 校时（偏移 {exact.TimeOffsetSeconds:+0.0;-0.0;0.0}s）";
        }
    }

    /// <summary>
    /// 执行课堂点名或一秒闪抽。
    /// </summary>
    public async Task<DrawExecutionOutcome> ExecuteStudentDrawAsync(
        FRandomDrawMode mode,
        int count,
        string? rosterId = null,
        string? groupFilter = null,
        string? genderFilter = null,
        CancellationToken cancellationToken = default)
    {
        var settings = _settingsService.Current;

        // 1. 闪抽防误触连点冷却
        if (mode == FRandomDrawMode.QuickDraw && settings.FRandomQuickPickDebounceMs > 0)
        {
            var elapsed = (DateTimeOffset.UtcNow - _lastQuickPickUtc).TotalMilliseconds;
            if (elapsed < settings.FRandomQuickPickDebounceMs)
            {
                return new DrawExecutionOutcome(false, "操作过快，已触发防误触冷却。");
            }

            _lastQuickPickUtc = DateTimeOffset.UtcNow;
        }

        // 2. 课间防乱抽策略拦截
        if (IsInBreakState && settings.FRandomDrawPolicyInBreak != BreakDrawPolicy.Allow)
        {
            return new DrawExecutionOutcome(
                false,
                settings.FRandomDrawPolicyInBreak == BreakDrawPolicy.RequireAuth
                    ? "当前为课间休息，已开启课间教师验证限制。"
                    : "当前为课间休息，已开启课间防乱抽保护。");
        }

        var roster = ResolveEffectiveRoster(rosterId);
        var candidates = roster.Students.Where(s => s.IsActive).ToList();
        if (!string.IsNullOrWhiteSpace(groupFilter) && groupFilter != "全部")
        {
            candidates = candidates.Where(s => string.Equals(s.Group, groupFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        if (!string.IsNullOrWhiteSpace(genderFilter) && genderFilter != "全部")
        {
            candidates = candidates.Where(s => string.Equals(s.Gender, genderFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (candidates.Count == 0)
        {
            return new DrawExecutionOutcome(false, "当前筛选条件下没有可抽取的学生，请检查名单或筛选条件。");
        }

        // 3. 受四重门控保护的本地编排判断（严格红线：编排生效时绝不伪造 ChaCha20 公平证明！）
        var orchestratedStudents = TryPickOrchestratedStudents(roster, candidates, count);
        IReadOnlyList<StudentRecord> pickedStudents;
        string algorithmLabel;
        VerifiableProofRecord? proof;
        bool isOrchestrated;
        var autoResetHint = string.Empty;

        if (orchestratedStudents is { Count: > 0 })
        {
            pickedStudents = orchestratedStudents;
            algorithmLabel = "本地编排方案（未生成公平证明）";
            proof = null;
            isOrchestrated = true;
            await _store.SaveOrchestrationProfilesAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var drawRes = FairWeightedDrawEngine.DrawStudents(roster, candidates, count, settings);
            pickedStudents = drawRes.Picked;
            algorithmLabel = drawRes.AlgorithmLabel;
            proof = settings.FRandomProofPlaybackEnabled ? drawRes.Proof : null;
            isOrchestrated = false;
            if (drawRes.AutoResetRound)
            {
                autoResetHint = "（已完成一轮全覆盖，已自动开启新一轮）";
            }
        }

        // 4. 更新名册不重复记录、频次与冷却队列
        foreach (var student in pickedStudents)
        {
            var key = ClassRoster.GetStudentKey(student);
            if (!roster.DrawnStudentKeys.Contains(key, StringComparer.Ordinal))
            {
                roster.DrawnStudentKeys.Add(key);
            }

            roster.PickCountMap[key] = roster.PickCountMap.GetValueOrDefault(key, 0) + 1;
            roster.RecentPickedQueue.Add(key);
        }

        while (roster.RecentPickedQueue.Count > 200)
        {
            roster.RecentPickedQueue.RemoveAt(0);
        }

        await _store.SaveRostersAsync(syncDefaultPlainText: false, cancellationToken).ConfigureAwait(false);

        var items = pickedStudents.Select(s => new DrawPickedItem(
            DisplayName: s.Name,
            StudentId: s.Id,
            Group: s.Group,
            Gender: s.Gender,
            AvatarPath: s.AvatarPath,
            CustomAnnouncement: s.CustomAnnouncement,
            CustomAudioPath: s.CustomAudioPath)).ToList();

        var entry = new DrawHistoryEntry
        {
            TimestampUtc = GetSynchronizedLocalNow().ToUniversalTime(),
            Mode = mode,
            SourceName = roster.Name,
            AlgorithmLabel = algorithmLabel,
            SubjectName = _activeSubjectName,
            IsOrchestrated = isOrchestrated,
            Items = items,
            VerifiableProof = proof
        };

        await _store.AppendHistoryAsync(entry, cancellationToken).ConfigureAwait(false);

        var announcement = FormatAnnouncement(items, isLottery: false);
        await EmitPostDrawSideEffectsAsync(entry, announcement, cancellationToken).ConfigureAwait(false);

        return new DrawExecutionOutcome(true, $"抽取完成{autoResetHint}", entry, announcement);
    }

    /// <summary>
    /// 执行课堂奖池抽奖并扣减库存。
    /// </summary>
    public async Task<DrawExecutionOutcome> ExecuteLotteryDrawAsync(
        int count,
        string? poolId = null,
        CancellationToken cancellationToken = default)
    {
        var pool = _store.GetActivePool(poolId);
        var prizes = FairWeightedDrawEngine.DrawPrizes(pool, Math.Clamp(count, 1, 20));
        if (prizes.Count == 0)
        {
            return new DrawExecutionOutcome(false, $"奖池「{pool.Name}」库存已耗尽，请点击「补货重置」恢复库存。");
        }

        await _store.SavePoolsAsync(cancellationToken).ConfigureAwait(false);

        var items = prizes.Select(p => new DrawPickedItem(
            DisplayName: p.Name,
            Subtitle: $"{p.TierLabel} · 剩余 {p.RemainingStock}/{p.TotalStock}",
            AvatarPath: p.ImagePath,
            CustomAnnouncement: p.CustomAnnouncement)).ToList();

        var entry = new DrawHistoryEntry
        {
            TimestampUtc = GetSynchronizedLocalNow().ToUniversalTime(),
            Mode = FRandomDrawMode.Lottery,
            SourceName = pool.Name,
            AlgorithmLabel = "CSPRNG 权重库存抽奖",
            SubjectName = _activeSubjectName,
            IsOrchestrated = false,
            Items = items
        };

        await _store.AppendHistoryAsync(entry, cancellationToken).ConfigureAwait(false);
        var announcement = FormatAnnouncement(items, isLottery: true);
        await EmitPostDrawSideEffectsAsync(entry, announcement, cancellationToken).ConfigureAwait(false);

        return new DrawExecutionOutcome(true, "抽奖完成", entry, announcement);
    }

    /// <summary>
    /// 执行随机数抽取并记录历史。
    /// </summary>
    public async Task<DrawExecutionOutcome> ExecuteRandomNumberDrawAsync(
        int min,
        int max,
        int step,
        int count,
        bool allowRepeat,
        IReadOnlySet<int>? excluded = null,
        CancellationToken cancellationToken = default)
    {
        var numbers = FairWeightedDrawEngine.DrawRandomNumbers(min, max, step, count, allowRepeat, excluded);
        if (numbers.Count == 0)
        {
            return new DrawExecutionOutcome(false, "指定区间内没有符合条件的数字。");
        }

        var items = numbers.Select(n => new DrawPickedItem(DisplayName: n.ToString(), Subtitle: $"区间 {min}–{max}")).ToList();
        var entry = new DrawHistoryEntry
        {
            TimestampUtc = GetSynchronizedLocalNow().ToUniversalTime(),
            Mode = FRandomDrawMode.RandomNumber,
            SourceName = $"区间 {min}–{max}",
            AlgorithmLabel = "CSPRNG 无偏随机整数",
            SubjectName = _activeSubjectName,
            IsOrchestrated = false,
            Items = items
        };

        await _store.AppendHistoryAsync(entry, cancellationToken).ConfigureAwait(false);
        var announcement = $"随机数字：{string.Join("、", numbers)}";
        await EmitPostDrawSideEffectsAsync(entry, announcement, cancellationToken).ConfigureAwait(false);

        return new DrawExecutionOutcome(true, "随机数已生成", entry, announcement);
    }

    /// <summary>
    /// 倒计时结束提醒统一收口（铃声 + 双轨语音 + 可选岛条提醒 + Fabric Bus 事件）。
    /// </summary>
    public async Task NotifyTimerFinishedAsync(string label, CancellationToken cancellationToken = default)
    {
        var settings = _settingsService.Current;
        if (settings.FRandomTimerEndSoundEnabled)
        {
            _speech.PlayGentleCueSound();
        }

        if (settings.FRandomTimerEndSpeakEnabled)
        {
            await _speech.SpeakAsync($"{label}时间到！", clearPrevious: true, cancellationToken).ConfigureAwait(false);
        }

        if (settings.FRandomTimerPushEndToHostIsland)
        {
            await _fabricBus.NotifyHostAsync("计时结束", $"{label}已结束，请留意课堂节奏。", 5000, cancellationToken)
                .ConfigureAwait(false);
        }

        var payload = JsonSerializer.Serialize(new { label, finishedAtUtc = DateTimeOffset.UtcNow });
        await _fabricBus.EmitEventAsync(InkGlideCapabilitiesCatalog.EventTimerFinished, payload, cancellationToken)
            .ConfigureAwait(false);
    }

    private ClassRoster ResolveEffectiveRoster(string? explicitRosterId)
    {
        if (!string.IsNullOrWhiteSpace(explicitRosterId))
        {
            return _store.GetActiveRoster(explicitRosterId);
        }

        if (_settingsService.Current.FRandomFollowHostSubject && !string.IsNullOrWhiteSpace(_activeSubjectName))
        {
            var matched = _store.Rosters.FirstOrDefault(r =>
                r.BoundSubjects.Any(sub => string.Equals(sub, _activeSubjectName, StringComparison.OrdinalIgnoreCase)));
            if (matched is not null)
            {
                return matched;
            }
        }

        return _store.GetActiveRoster();
    }

    private List<StudentRecord>? TryPickOrchestratedStudents(
        ClassRoster roster,
        List<StudentRecord> candidates,
        int count)
    {
        var settings = _settingsService.Current;
        if (!settings.FRandomOrchestrationEnabled)
        {
            return null;
        }

        OrchestrationProfile? profile = null;
        if (settings.FRandomOrchestrationFollowHostCourse && !string.IsNullOrWhiteSpace(_activeSubjectName))
        {
            profile = _store.OrchestrationProfiles.FirstOrDefault(p =>
                string.Equals(p.BoundSubjectName, _activeSubjectName, StringComparison.OrdinalIgnoreCase) &&
                p.OrderedTargetNames.Count > 0);
        }

        profile ??= _store.OrchestrationProfiles.FirstOrDefault(p =>
            (string.IsNullOrWhiteSpace(p.BoundRosterId) ||
             string.Equals(p.BoundRosterId, roster.RosterId, StringComparison.OrdinalIgnoreCase)) &&
            p.OrderedTargetNames.Count > 0);

        if (profile is null || profile.OrderedTargetNames.Count == 0)
        {
            return null;
        }

        var picked = new List<StudentRecord>();
        var attempts = 0;
        while (picked.Count < count && attempts < profile.OrderedTargetNames.Count)
        {
            if (profile.CursorIndex >= profile.OrderedTargetNames.Count)
            {
                if (!profile.LoopSequence)
                {
                    break;
                }

                profile.CursorIndex = 0;
            }

            var targetName = profile.OrderedTargetNames[profile.CursorIndex++];
            attempts++;

            var match = candidates.FirstOrDefault(c =>
                string.Equals(c.Name, targetName, StringComparison.OrdinalIgnoreCase) &&
                !picked.Contains(c));
            if (match is not null)
            {
                picked.Add(match);
            }
        }

        return picked.Count > 0 ? picked : null;
    }

    private string FormatAnnouncement(IReadOnlyList<DrawPickedItem> items, bool isLottery)
    {
        if (items.Count == 0)
        {
            return string.Empty;
        }

        if (items.Count == 1 && !string.IsNullOrWhiteSpace(items[0].CustomAnnouncement))
        {
            return items[0].CustomAnnouncement!;
        }

        var namesJoined = string.Join("、", items.Select(i => i.DisplayName));
        if (!_settingsService.Current.FRandomVoiceTextLibraryEnabled)
        {
            return isLottery ? $"抽中 {namesJoined}" : $"请 {namesJoined} 同学回答";
        }

        var templates = isLottery ? _store.TextLibrary.LotteryTemplates : _store.TextLibrary.RollCallTemplates;
        if (templates.Count == 0)
        {
            return namesJoined;
        }

        var idx = _store.TextLibrary.UseSequentialOrder
            ? (_store.TextLibrary.NextSequentialIndex++ % templates.Count)
            : RandomNumberGenerator.GetInt32(templates.Count);
        var template = templates[idx];
        var first = items[0];

        return template
            .Replace("{name}", namesJoined, StringComparison.OrdinalIgnoreCase)
            .Replace("{prize}", namesJoined, StringComparison.OrdinalIgnoreCase)
            .Replace("{id}", first.StudentId ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{group}", first.Group ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    private async Task EmitPostDrawSideEffectsAsync(
        DrawHistoryEntry entry,
        string announcement,
        CancellationToken cancellationToken)
    {
        var settings = _settingsService.Current;
        DrawCompleted?.Invoke(entry, announcement);

        if (settings.FRandomAudioBgmEnabled)
        {
            _speech.PlayGentleCueSound();
        }

        if (settings.FRandomVoiceEnabled && !string.IsNullOrWhiteSpace(announcement))
        {
            await _speech.SpeakAsync(announcement, clearPrevious: true, cancellationToken).ConfigureAwait(false);
        }

        if (settings.FRandomResultPushToHostIsland)
        {
            var title = entry.Mode == FRandomDrawMode.Lottery ? "课堂抽奖结果" : "课堂随机点名";
            var summary = string.Join("、", entry.Items.Select(i => i.DisplayName));
            await _fabricBus.NotifyHostAsync(title, summary, 4500, cancellationToken).ConfigureAwait(false);
        }

        var payload = JsonSerializer.Serialize(new
        {
            batchId = entry.BatchId,
            mode = entry.Mode.ToString(),
            source = entry.SourceName,
            picked = entry.Items.Select(i => i.DisplayName).ToArray(),
            hasVerifiableProof = entry.VerifiableProof is not null
        });
        await _fabricBus.EmitEventAsync(InkGlideCapabilitiesCatalog.EventFRandomPicked, payload, cancellationToken)
            .ConfigureAwait(false);
    }

    private void OnHostSynchronized(SuiteHelloResponse snapshot)
    {
        OnLessonsStateChanged(snapshot.Lessons);
        _ = RefreshHostClockOffsetAsync();
    }

    private void OnLessonsStateChanged(SuiteLessonsSnapshot lessons)
    {
        _currentLessonState = lessons.CurrentState;
        var nextSubject = lessons.CurrentSubjectName;
        if (!string.Equals(_activeSubjectName, nextSubject, StringComparison.Ordinal))
        {
            _activeSubjectName = nextSubject;
            if (!string.IsNullOrWhiteSpace(nextSubject) && _settingsService.Current.FRandomFollowHostSubject)
            {
                var bound = _store.Rosters.FirstOrDefault(r =>
                    r.BoundSubjects.Any(s => string.Equals(s, nextSubject, StringComparison.OrdinalIgnoreCase)));
                if (bound is not null)
                {
                    CourseLinkageNotified?.Invoke($"已随 ClassFabric 当前学科「{nextSubject}」自动切换至名册「{bound.Name}」");
                }
            }
        }
    }

    public void Dispose()
    {
        _fabricBus.HostSynchronized -= OnHostSynchronized;
        _fabricBus.LessonsStateChanged -= OnLessonsStateChanged;
    }
}
