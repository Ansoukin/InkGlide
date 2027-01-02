using System.Security.Cryptography;
using InkGlide.Core.Models;
using InkGlide.FRandom.Models;

namespace InkGlide.FRandom.Engine;

/// <summary>
/// 融合 CSPRNG 无偏采样、公平保底加权与 ChaCha20 可验证证明的课堂抽取核心引擎。
/// </summary>
public static class FairWeightedDrawEngine
{
    public sealed record StudentDrawResult(
        IReadOnlyList<StudentRecord> Picked,
        string AlgorithmLabel,
        VerifiableProofRecord? Proof,
        bool AutoResetRound);

    /// <summary>
    /// 从候选学生中按配置的随机与公平策略抽取指定人数。
    /// </summary>
    public static StudentDrawResult DrawStudents(
        ClassRoster roster,
        IReadOnlyList<StudentRecord> filteredCandidates,
        int requestedCount,
        InkGlideSettings settings)
    {
        var active = filteredCandidates.Where(s => s.IsActive).ToList();
        if (active.Count == 0 || requestedCount <= 0)
        {
            return new StudentDrawResult([], "无有效候选人", null, false);
        }

        var autoReset = false;
        List<StudentRecord> workingPool;
        if (settings.FRandomRepeatPolicy == FRandomRepeatPolicy.AllowRepeat)
        {
            workingPool = active;
        }
        else
        {
            var drawnSet = roster.DrawnStudentKeys.ToHashSet(StringComparer.Ordinal);
            workingPool = active.Where(s => !drawnSet.Contains(ClassRoster.GetStudentKey(s))).ToList();
            if (workingPool.Count < requestedCount &&
                settings.FRandomRepeatPolicy is FRandomRepeatPolicy.NoRepeatUntilExhausted or FRandomRepeatPolicy.NoRepeatSession)
            {
                // 当前轮次余量不足时自动开启新一轮全覆盖
                roster.DrawnStudentKeys.Clear();
                workingPool = active;
                autoReset = true;
            }
        }

        var take = Math.Clamp(requestedCount, 1, workingPool.Count);

        switch (settings.FRandomAlgorithm)
        {
            case FRandomAlgorithm.VerifiableChaCha20:
            {
                var labels = workingPool.Select(s => string.IsNullOrWhiteSpace(s.Id) ? s.Name : $"{s.Id} {s.Name}").ToArray();
                var (indices, proof) = ChaCha20VerifiableEngine.DrawWithProof(labels, take);
                var picked = indices.Select(i => workingPool[i]).ToList();
                return new StudentDrawResult(picked, "ChaCha20 可验证随机", proof, autoReset);
            }

            case FRandomAlgorithm.PureCsprng:
            {
                var picked = PickUniformCsprng(workingPool, take);
                return new StudentDrawResult(picked, "纯密码学真随机 (CSPRNG)", null, autoReset);
            }

            default:
            {
                var picked = PickFairWeighted(roster, workingPool, take, settings);
                return new StudentDrawResult(picked, "公平加权（保底 + 冷却）", null, autoReset);
            }
        }
    }

    /// <summary>
    /// 按奖品权重与剩余库存执行一次无偏抽奖。
    /// </summary>
    public static List<LotteryPrize> DrawPrizes(LotteryPool pool, int count)
    {
        var results = new List<LotteryPrize>();
        for (var i = 0; i < count; i++)
        {
            var available = pool.Prizes.Where(p => p.RemainingStock > 0 && double.IsFinite(p.Weight) && p.Weight > 0).ToList();
            if (available.Count == 0)
            {
                break;
            }

            var picked = PickSingleWeighted(available, p => p.Weight);
            picked.RemainingStock = Math.Max(0, picked.RemainingStock - 1);
            results.Add(picked);
        }

        return results;
    }

    /// <summary>
    /// 区间整数随机生成器（支持步长、排除列表与不重复）。
    /// </summary>
    public static IReadOnlyList<int> DrawRandomNumbers(
        int minInclusive,
        int maxInclusive,
        int step,
        int count,
        bool allowRepeat,
        IReadOnlySet<int>? excluded = null)
    {
        if (minInclusive > maxInclusive)
        {
            (minInclusive, maxInclusive) = (maxInclusive, minInclusive);
        }

        var safeStep = (long)Math.Max(1, step);
        var candidates = new List<int>();
        for (long v = minInclusive; v <= maxInclusive; v += safeStep)
        {
            var intVal = (int)v;
            if (excluded is not null && excluded.Contains(intVal))
            {
                continue;
            }

            candidates.Add(intVal);
            if (candidates.Count >= 200_000)
            {
                break;
            }
        }

        if (candidates.Count == 0 || count <= 0)
        {
            return [];
        }

        if (allowRepeat)
        {
            var result = new List<int>(count);
            for (var i = 0; i < count; i++)
            {
                result.Add(candidates[RandomNumberGenerator.GetInt32(candidates.Count)]);
            }
            return result;
        }

        var take = Math.Clamp(count, 1, candidates.Count);
        return PickUniformCsprng(candidates, take);
    }

    private static List<T> PickUniformCsprng<T>(IReadOnlyList<T> items, int count)
    {
        var copy = items.ToList();
        var picked = new List<T>(count);
        for (var i = 0; i < count; i++)
        {
            var swapIdx = i + RandomNumberGenerator.GetInt32(copy.Count - i);
            (copy[i], copy[swapIdx]) = (copy[swapIdx], copy[i]);
            picked.Add(copy[i]);
        }

        return picked;
    }

    private static List<StudentRecord> PickFairWeighted(
        ClassRoster roster,
        List<StudentRecord> pool,
        int count,
        InkGlideSettings settings)
    {
        var remaining = new List<StudentRecord>(pool);
        var picked = new List<StudentRecord>(count);
        var minCount = remaining.Min(s => roster.PickCountMap.GetValueOrDefault(ClassRoster.GetStudentKey(s), 0));
        var cooldownSet = roster.RecentPickedQueue
            .TakeLast(Math.Max(0, settings.FRandomCooldownRounds * Math.Max(1, count)))
            .ToHashSet(StringComparer.Ordinal);

        for (var i = 0; i < count && remaining.Count > 0; i++)
        {
            var chosen = PickSingleWeighted(remaining, student =>
            {
                var key = ClassRoster.GetStudentKey(student);
                var historyCount = roster.PickCountMap.GetValueOrDefault(key, 0);
                var rawWeight = double.IsFinite(student.Weight) ? student.Weight : 1.0;
                var baseWeight = Math.Clamp(rawWeight, 0.05, 50.0);

                // 首轮全覆盖保底：从未被抽中过的同学获得显著优先权重
                if (settings.FRandomFirstRoundFullCover && historyCount == 0 && minCount == 0)
                {
                    baseWeight *= 6.0;
                }

                // 梯队差额保护：领先最低抽中次数超过 maxLeadTiers 时平滑降权
                var lead = historyCount - minCount;
                if (lead > 0)
                {
                    var decay = lead >= settings.FRandomMaxLeadTiers ? 0.12 : Math.Pow(0.55, lead);
                    baseWeight *= decay;
                }

                // 近期冷却降权，避免连续两次抽到同一人
                if (cooldownSet.Contains(key))
                {
                    baseWeight *= 0.15;
                }

                return Math.Max(0.01, baseWeight);
            });

            picked.Add(chosen);
            remaining.Remove(chosen);
        }

        return picked;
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

        // 使用 53-bit CSPRNG 浮点精确采样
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
