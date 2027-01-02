using System.Security.Cryptography;
using InkGlide.Core.Models;
using InkGlide.FRandom.Models;

namespace InkGlide.FRandom.Engine;

/// <summary>
/// 本地受控编排核心引擎：将排斥豁免、本轮延后、必中名单、固定出场队列与隐藏概率倍率
/// 融合为确定性清晰的抽取流程，同时提供实时首抽概率预估供设置界面直观预览。
/// </summary>
public static class OrchestrationDrawEngine
{
    public sealed record OrchestrationDrawResult(
        bool Intervened,
        IReadOnlyList<StudentRecord> Picked,
        bool AutoResetRound,
        string SummaryLabel);

    public sealed record MemberProbabilityPreview(
        string StatusTag,
        double? FirstPickProbability,
        string? AccentColorHex);

    /// <summary>
    /// 使用指定编排方案对候选学生执行一次抽取；若方案对当前候选池没有任何有效规则介入，返回 Intervened = false。
    /// </summary>
    public static OrchestrationDrawResult Draw(
        ClassRoster roster,
        IReadOnlyList<StudentRecord> filteredCandidates,
        int requestedCount,
        InkGlideSettings settings,
        OrchestrationProfile profile)
    {
        var active = filteredCandidates.Where(s => s.IsActive).ToList();
        if (active.Count == 0 || requestedCount <= 0 || !profile.HasAnyActiveRule())
        {
            return new OrchestrationDrawResult(false, [], false, string.Empty);
        }

        var autoReset = false;
        var workingPool = PrepareWorkingPool(roster, active, requestedCount, settings, out autoReset);
        if (autoReset && profile.AutoClearDeferOnRoundReset && profile.DeferredTargetNames.Count > 0)
        {
            profile.DeferredTargetNames.Clear();
        }

        // 基于实际参与本轮抽取的工作池评估规则是否真实介入，避免已抽成员空耗预算
        var workingNames = workingPool.Select(s => s.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hasExcludedHit = profile.EnableExcluded && profile.ExcludedTargetNames.Any(workingNames.Contains);
        var hasDeferredHit = profile.EnableDeferred && profile.DeferredTargetNames.Any(workingNames.Contains);
        var hasGuaranteedHit = profile.EnableGuaranteed && profile.GuaranteedTargetNames.Any(workingNames.Contains);
        var hasQueueHit = !profile.EnableGuaranteed &&
                          profile.EnableOrderedQueue &&
                          profile.OrderedTargetNames.Count > 0 &&
                          (profile.LoopSequence || profile.CursorIndex < profile.OrderedTargetNames.Count) &&
                          profile.OrderedTargetNames.Any(workingNames.Contains);
        var hasWeightHit = profile.EnableHiddenWeights &&
                           profile.HiddenMultipliers.Any(kv =>
                               workingNames.Contains(kv.Key) && double.IsFinite(kv.Value) && Math.Abs(kv.Value - 1.0) > 0.0001);

        if (!hasExcludedHit && !hasDeferredHit && !hasGuaranteedHit && !hasQueueHit && !hasWeightHit)
        {
            return new OrchestrationDrawResult(false, [], autoReset, string.Empty);
        }

        var take = Math.Clamp(requestedCount, 1, workingPool.Count);

        // 1. 排斥豁免：移除全局豁免成员（保留兜底避免把池清空）
        var excludedSet = profile.EnableExcluded
            ? profile.ExcludedTargetNames.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nonExcluded = workingPool.Where(s => !excludedSet.Contains(s.Name.Trim())).ToList();
        if (nonExcluded.Count == 0)
        {
            nonExcluded = workingPool;
        }

        // 2. 本轮延后：优先从非延后池抽取，仅当非延后人数不足时才从延后池补足
        var deferredSet = profile.EnableDeferred
            ? profile.DeferredTargetNames.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var primaryPool = nonExcluded.Where(s => !deferredSet.Contains(s.Name.Trim())).ToList();
        var deferredFallbackPool = nonExcluded.Where(s => deferredSet.Contains(s.Name.Trim())).ToList();

        var picked = new List<StudentRecord>(take);
        var pickedRefs = new HashSet<StudentRecord>();
        var activeTags = new List<string>();

        // 3. 前排优先组（必中名单优先于固定出场队列，与预览保持一致）
        if (profile.EnableGuaranteed && profile.GuaranteedTargetNames.Count > 0)
        {
            var guaranteedSet = profile.GuaranteedTargetNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var guaranteedPool = primaryPool.Where(s => guaranteedSet.Contains(s.Name.Trim())).ToList();
            if (guaranteedPool.Count > 0)
            {
                var frontTake = Math.Min(take, guaranteedPool.Count);
                var chosenFront = PickByEffectiveWeights(roster, guaranteedPool, frontTake, settings, profile);
                foreach (var st in chosenFront)
                {
                    if (pickedRefs.Add(st)) picked.Add(st);
                }

                activeTags.Add("必中");
            }
        }
        else if (profile.EnableOrderedQueue && profile.OrderedTargetNames.Count > 0)
        {
            var attempts = 0;
            var queueMatched = false;
            while (picked.Count < take && attempts < profile.OrderedTargetNames.Count)
            {
                if (profile.CursorIndex >= profile.OrderedTargetNames.Count)
                {
                    if (!profile.LoopSequence) break;
                    profile.CursorIndex = 0;
                }

                var targetName = profile.OrderedTargetNames[profile.CursorIndex++];
                attempts++;

                var match = primaryPool.FirstOrDefault(c =>
                    string.Equals(c.Name.Trim(), targetName.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    !pickedRefs.Contains(c));
                if (match is not null)
                {
                    pickedRefs.Add(match);
                    picked.Add(match);
                    queueMatched = true;
                }
            }

            if (queueMatched) activeTags.Add("固定队列");
        }

        // 4. 自由池按隐藏倍率 + 公平权重补足余下名额（0× 成员自动沉底至末尾）
        if (picked.Count < take)
        {
            var freePool = primaryPool.Where(s => !pickedRefs.Contains(s)).ToList();
            if (freePool.Count > 0)
            {
                var need = Math.Min(take - picked.Count, freePool.Count);
                var chosenFree = PickByEffectiveWeights(roster, freePool, need, settings, profile);
                foreach (var st in chosenFree)
                {
                    if (pickedRefs.Add(st)) picked.Add(st);
                }
            }
        }

        // 5. 若非延后池人数仍不足 take，从延后池按权重兜底补足
        if (picked.Count < take && deferredFallbackPool.Count > 0)
        {
            var stillNeed = Math.Min(take - picked.Count, deferredFallbackPool.Count);
            var fallbackPicked = PickByEffectiveWeights(roster, deferredFallbackPool, stillNeed, settings, profile);
            foreach (var st in fallbackPicked)
            {
                if (pickedRefs.Add(st)) picked.Add(st);
            }
        }

        if (hasWeightHit) activeTags.Add("隐藏倍率");
        if (hasExcludedHit) activeTags.Add("排斥豁免");
        if (hasDeferredHit) activeTags.Add("本轮延后");

        var summary = activeTags.Count > 0
            ? $"本地编排（{string.Join(" · ", activeTags)}，未生成公平证明）"
            : "本地编排方案（未生成公平证明）";

        return new OrchestrationDrawResult(true, picked, autoReset, summary);
    }

    /// <summary>
    /// 实时计算当前方案下每位成员的“下一次单抽首中预估状态与概率”，供设置页面直观显示。
    /// </summary>
    public static Dictionary<string, MemberProbabilityPreview> ComputeFirstPickPreviews(
        ClassRoster roster,
        OrchestrationProfile profile,
        InkGlideSettings settings)
    {
        var result = new Dictionary<string, MemberProbabilityPreview>(StringComparer.OrdinalIgnoreCase);
        var active = roster.Students.Where(s => s.IsActive).ToList();
        if (active.Count == 0) return result;

        var excludedSet = profile.EnableExcluded
            ? profile.ExcludedTargetNames.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deferredSet = profile.EnableDeferred
            ? profile.DeferredTargetNames.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var guaranteedSet = profile.EnableGuaranteed
            ? profile.GuaranteedTargetNames.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var eligible = new List<StudentRecord>();
        foreach (var st in active)
        {
            var name = st.Name.Trim();
            if (excludedSet.Contains(name))
            {
                result[name] = new MemberProbabilityPreview("已豁免", 0, "#FFEF4444");
                continue;
            }

            if (deferredSet.Contains(name))
            {
                result[name] = new MemberProbabilityPreview("本轮延后", 0, "#FFD97706");
                continue;
            }

            eligible.Add(st);
        }

        // 与 Draw 保持一致优先级：必中名单优先于固定队列
        var guaranteedInPool = profile.EnableGuaranteed
            ? eligible.Where(s => guaranteedSet.Contains(s.Name.Trim())).ToList()
            : [];

        var hasActiveQueueFront = false;
        if (guaranteedInPool.Count == 0 && profile.EnableOrderedQueue && profile.OrderedTargetNames.Count > 0)
        {
            var eligibleNames = eligible.Select(s => s.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var queueOrder = new List<string>();
            var start = Math.Clamp(profile.CursorIndex, 0, profile.OrderedTargetNames.Count);
            for (var i = start; i < profile.OrderedTargetNames.Count; i++)
            {
                var qn = profile.OrderedTargetNames[i].Trim();
                if (eligibleNames.Contains(qn) && !queueOrder.Contains(qn, StringComparer.OrdinalIgnoreCase))
                {
                    queueOrder.Add(qn);
                }
            }

            if (profile.LoopSequence)
            {
                for (var i = 0; i < start && i < profile.OrderedTargetNames.Count; i++)
                {
                    var qn = profile.OrderedTargetNames[i].Trim();
                    if (eligibleNames.Contains(qn) && !queueOrder.Contains(qn, StringComparer.OrdinalIgnoreCase))
                    {
                        queueOrder.Add(qn);
                    }
                }
            }

            if (queueOrder.Count > 0)
            {
                hasActiveQueueFront = true;
                for (var i = 0; i < queueOrder.Count; i++)
                {
                    result[queueOrder[i]] = new MemberProbabilityPreview(
                        i == 0 ? "队首必出" : $"队列 #{i + 1}",
                        i == 0 ? 1.0 : null,
                        "#FF2563EB");
                }
            }
        }

        var probabilityPool = guaranteedInPool.Count > 0
            ? guaranteedInPool
            : eligible.Where(s => !result.ContainsKey(s.Name.Trim())).ToList();

        var weights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var positiveSum = 0.0;
        foreach (var st in probabilityPool)
        {
            var w = ComputeEffectiveWeight(roster, st, settings, profile, eligible);
            var nameKey = st.Name.Trim();
            weights[nameKey] = weights.GetValueOrDefault(nameKey, 0.0) + w;
            if (w > 0) positiveSum += w;
        }

        foreach (var st in eligible)
        {
            var name = st.Name.Trim();
            if (result.ContainsKey(name)) continue;

            var multVal = GetHiddenMultiplier(profile, name);
            if (multVal <= 0)
            {
                result[name] = new MemberProbabilityPreview("0× 置底", 0, "#FF6B7280");
                continue;
            }

            if (hasActiveQueueFront)
            {
                var suffix = Math.Abs(multVal - 1.0) > 0.0001 ? $" · {multVal:0.#}×" : string.Empty;
                result[name] = new MemberProbabilityPreview($"队列后补位{suffix}", 0, null);
                continue;
            }

            if (guaranteedInPool.Count > 0 && !guaranteedSet.Contains(name))
            {
                result[name] = new MemberProbabilityPreview("必中后顺延", 0, null);
                continue;
            }

            if (positiveSum > 0 && weights.TryGetValue(name, out var w))
            {
                var prob = w / positiveSum;
                var pctText = prob >= 0.999 ? "100%" : $"{prob * 100:0.#}%";
                var prefix = guaranteedInPool.Count > 0 ? "必中 · " : string.Empty;
                var accent = guaranteedInPool.Count > 0
                    ? "#FF2563EB"
                    : (multVal > 1.0001 ? "#FF10B981" : (multVal < 0.9999 ? "#FFD97706" : null));
                result[name] = new MemberProbabilityPreview($"{prefix}{pctText}", prob, accent);
            }
            else
            {
                result[name] = new MemberProbabilityPreview("默认", null, null);
            }
        }

        return result;
    }

    public static double GetHiddenMultiplier(OrchestrationProfile profile, string studentName)
    {
        if (!profile.EnableHiddenWeights) return 1.0;
        if (profile.HiddenMultipliers.TryGetValue(studentName.Trim(), out var configured) &&
            double.IsFinite(configured))
        {
            return Math.Clamp(configured, 0.0, 100.0);
        }

        return 1.0;
    }

    private static List<StudentRecord> PickByEffectiveWeights(
        ClassRoster roster,
        List<StudentRecord> pool,
        int count,
        InkGlideSettings settings,
        OrchestrationProfile profile)
    {
        var positive = new List<StudentRecord>();
        var zeroBottom = new List<StudentRecord>();
        foreach (var st in pool)
        {
            var mult = GetHiddenMultiplier(profile, st.Name);
            if (mult <= 0.00001) zeroBottom.Add(st);
            else positive.Add(st);
        }

        var picked = new List<StudentRecord>(count);
        var remaining = new List<StudentRecord>(positive);
        while (picked.Count < count && remaining.Count > 0)
        {
            var chosen = PickSingleWeighted(remaining, st => ComputeEffectiveWeight(roster, st, settings, profile, pool));
            picked.Add(chosen);
            remaining.Remove(chosen);
        }

        // 若正权重候选不足，再从 0× 置底池按历史抽中最多优先补足
        if (picked.Count < count && zeroBottom.Count > 0)
        {
            var orderedZero = zeroBottom
                .OrderByDescending(st => roster.PickCountMap.GetValueOrDefault(ClassRoster.GetStudentKey(st), 0))
                .ToList();
            foreach (var st in orderedZero)
            {
                if (picked.Count >= count) break;
                picked.Add(st);
            }
        }

        return picked;
    }

    private static double ComputeEffectiveWeight(
        ClassRoster roster,
        StudentRecord student,
        InkGlideSettings settings,
        OrchestrationProfile profile,
        IReadOnlyList<StudentRecord> referencePool)
    {
        var hiddenMult = GetHiddenMultiplier(profile, student.Name);
        if (hiddenMult <= 0.00001) return 0.0;

        var rawWeight = double.IsFinite(student.Weight) ? student.Weight : 1.0;
        var baseWeight = Math.Clamp(rawWeight, 0.05, 50.0);
        if (settings.FRandomAlgorithm == FRandomAlgorithm.FairWeighted && referencePool.Count > 0)
        {
            var key = ClassRoster.GetStudentKey(student);
            var historyCount = roster.PickCountMap.GetValueOrDefault(key, 0);
            var minCount = referencePool.Min(s => roster.PickCountMap.GetValueOrDefault(ClassRoster.GetStudentKey(s), 0));

            if (settings.FRandomFirstRoundFullCover && historyCount == 0 && minCount == 0)
            {
                baseWeight *= 6.0;
            }

            var lead = historyCount - minCount;
            if (lead > 0)
            {
                var decay = lead >= settings.FRandomMaxLeadTiers ? 0.12 : Math.Pow(0.55, lead);
                baseWeight *= decay;
            }

            var recent = roster.RecentPickedQueue
                .TakeLast(Math.Max(0, settings.FRandomCooldownRounds))
                .ToHashSet(StringComparer.Ordinal);
            if (recent.Contains(key))
            {
                baseWeight *= 0.15;
            }
        }

        var result = baseWeight * hiddenMult;
        return double.IsFinite(result) ? Math.Clamp(result, 0.0001, 1_000_000.0) : 0.0001;
    }

    private static List<StudentRecord> PrepareWorkingPool(
        ClassRoster roster,
        List<StudentRecord> active,
        int requestedCount,
        InkGlideSettings settings,
        out bool autoReset)
    {
        autoReset = false;
        if (settings.FRandomRepeatPolicy == FRandomRepeatPolicy.AllowRepeat)
        {
            return active;
        }

        var drawnSet = roster.DrawnStudentKeys.ToHashSet(StringComparer.Ordinal);
        var workingPool = active.Where(s => !drawnSet.Contains(ClassRoster.GetStudentKey(s))).ToList();
        if (workingPool.Count < requestedCount &&
            settings.FRandomRepeatPolicy is FRandomRepeatPolicy.NoRepeatUntilExhausted or FRandomRepeatPolicy.NoRepeatSession)
        {
            roster.DrawnStudentKeys.Clear();
            autoReset = true;
            return active;
        }

        return workingPool;
    }

    private static T PickSingleWeighted<T>(IReadOnlyList<T> items, Func<T, double> weightSelector)
    {
        var weights = new double[items.Count];
        var total = 0.0;
        for (var i = 0; i < items.Count; i++)
        {
            var raw = weightSelector(items[i]);
            var w = double.IsFinite(raw) ? Math.Clamp(raw, 0.0001, 1_000_000.0) : 0.0001;
            weights[i] = w;
            total += w;
        }

        if (!double.IsFinite(total) || total <= 0.0)
        {
            return items[RandomNumberGenerator.GetInt32(items.Count)];
        }

        Span<byte> buf = stackalloc byte[8];
        RandomNumberGenerator.Fill(buf);
        var randUnit = (BitConverter.ToUInt64(buf) >> 11) / (double)(1UL << 53);
        var threshold = randUnit * total;

        var cumulative = 0.0;
        for (var i = 0; i < items.Count; i++)
        {
            cumulative += weights[i];
            if (threshold <= cumulative)
            {
                return items[i];
            }
        }

        return items[^1];
    }
}
