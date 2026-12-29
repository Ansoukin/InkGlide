using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using InkGlide.FRandom.Models;

namespace InkGlide.FRandom.Engine;

/// <summary>
/// 纯托管 RFC 7539 ChaCha20 确定性流密码随机引擎与可验证公平证明回放器：
/// 采用无偏拒绝采样（Rejection Sampling）消除取模偏差，支持独立重演验算。
/// </summary>
public sealed class ChaCha20VerifiableEngine
{
    public const string ProtocolId = "InkGlide-ChaCha20-RFC7539-v1";

    private readonly byte[] _key;
    private readonly byte[] _nonce;
    private uint _counter;
    private readonly byte[] _buffer = new byte[64];
    private int _bufferOffset = 64;

    public ChaCha20VerifiableEngine(byte[] key32, byte[] nonce12, uint initialCounter = 1)
    {
        if (key32.Length != 32) throw new ArgumentException("ChaCha20 密钥必须为 32 字节。", nameof(key32));
        if (nonce12.Length != 12) throw new ArgumentException("ChaCha20 Nonce 必须为 12 字节。", nameof(nonce12));

        _key = (byte[])key32.Clone();
        _nonce = (byte[])nonce12.Clone();
        _counter = initialCounter;
    }

    public uint NextUInt32()
    {
        if (_bufferOffset + 4 > _buffer.Length)
        {
            GenerateBlock(_key, _nonce, _counter++, _buffer);
            _bufferOffset = 0;
        }

        var value = BinaryPrimitives.ReadUInt32LittleEndian(_buffer.AsSpan(_bufferOffset, 4));
        _bufferOffset += 4;
        return value;
    }

    /// <summary>
    /// 拒绝采样生成 [0, maxExclusive) 无偏随机整数。
    /// </summary>
    public int NextIntUnbiased(int maxExclusive)
    {
        if (maxExclusive <= 1) return 0;

        var bound = (uint)maxExclusive;
        var threshold = (uint)(0x1_0000_0000UL % bound);
        while (true)
        {
            var r = NextUInt32();
            if (r >= threshold)
            {
                return (int)(r % bound);
            }
        }
    }

    /// <summary>
    /// 执行一次带完整密码学证明包的无重复随机抽样（Fisher-Yates 部分洗牌）。
    /// </summary>
    public static (IReadOnlyList<int> SelectedIndices, VerifiableProofRecord Proof) DrawWithProof(
        IReadOnlyList<string> orderedCandidateLabels,
        int requestedCount)
    {
        var n = orderedCandidateLabels.Count;
        var take = Math.Clamp(requestedCount, 0, n);
        var seed = RandomNumberGenerator.GetBytes(32);
        var nonce = RandomNumberGenerator.GetBytes(12);

        var selected = RunDeterministicSelection(seed, nonce, n, take);
        var candidateFingerprint = ComputeCandidateFingerprint(orderedCandidateLabels);
        var resultDigest = ComputeResultDigest(seed, nonce, candidateFingerprint, selected);

        var proof = new VerifiableProofRecord(
            Protocol: ProtocolId,
            SeedHex: Convert.ToHexString(seed).ToLowerInvariant(),
            NonceHex: Convert.ToHexString(nonce).ToLowerInvariant(),
            CandidateFingerprintSha256: candidateFingerprint,
            OrderedCandidateLabels: orderedCandidateLabels.ToArray(),
            RequestedCount: take,
            SelectedIndices: selected,
            ResultDigestSha256: resultDigest,
            GeneratedAtUtc: DateTimeOffset.UtcNow);

        return (selected, proof);
    }

    /// <summary>
    /// 独立重演验算一条可验证证明记录，确认其候选取样、无偏重排与哈希摘要全部吻合。
    /// </summary>
    public static (bool IsValid, string Detail) VerifyAndReplay(VerifiableProofRecord proof)
    {
        if (!string.Equals(proof.Protocol, ProtocolId, StringComparison.Ordinal))
        {
            return (false, $"未知协议标识：{proof.Protocol}");
        }

        byte[] seed;
        byte[] nonce;
        try
        {
            seed = Convert.FromHexString(proof.SeedHex);
            nonce = Convert.FromHexString(proof.NonceHex);
        }
        catch (FormatException)
        {
            return (false, "种子或 Nonce 十六进制格式非法。");
        }

        if (seed.Length != 32 || nonce.Length != 12)
        {
            return (false, "种子或 Nonce 字节长度不符合 RFC 7539 规范。");
        }

        var recomputedFingerprint = ComputeCandidateFingerprint(proof.OrderedCandidateLabels);
        if (!string.Equals(recomputedFingerprint, proof.CandidateFingerprintSha256, StringComparison.OrdinalIgnoreCase))
        {
            return (false, "候选人快照指纹不匹配，名单可能已被篡改。");
        }

        var replayed = RunDeterministicSelection(seed, nonce, proof.OrderedCandidateLabels.Count, proof.RequestedCount);
        if (!replayed.SequenceEqual(proof.SelectedIndices))
        {
            return (false, "ChaCha20 确定性重演结果与记录索引不一致。");
        }

        var recomputedDigest = ComputeResultDigest(seed, nonce, recomputedFingerprint, replayed);
        if (!string.Equals(recomputedDigest, proof.ResultDigestSha256, StringComparison.OrdinalIgnoreCase))
        {
            return (false, "结果摘要校验失败。");
        }

        var names = replayed.Select(i => proof.OrderedCandidateLabels[i]).ToArray();
        return (true, $"RFC 7539 ChaCha20 独立重演 100% 一致 · 抽中：{string.Join("、", names)}");
    }

    private static List<int> RunDeterministicSelection(byte[] seed, byte[] nonce, int candidateCount, int take)
    {
        var engine = new ChaCha20VerifiableEngine(seed, nonce);
        var pool = Enumerable.Range(0, candidateCount).ToArray();
        var selected = new List<int>(take);

        for (var i = 0; i < take; i++)
        {
            var offset = engine.NextIntUnbiased(candidateCount - i);
            var pickIndex = i + offset;
            (pool[i], pool[pickIndex]) = (pool[pickIndex], pool[i]);
            selected.Add(pool[i]);
        }

        return selected;
    }

    private static string ComputeCandidateFingerprint(IReadOnlyList<string> labels)
    {
        var canonical = string.Join("\u001F", labels);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    private static string ComputeResultDigest(byte[] seed, byte[] nonce, string candidateFingerprint, IReadOnlyList<int> indices)
    {
        var payload = $"{ProtocolId}|{Convert.ToHexString(seed).ToLowerInvariant()}|{Convert.ToHexString(nonce).ToLowerInvariant()}|{candidateFingerprint}|{string.Join(",", indices)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    private static void GenerateBlock(byte[] key, byte[] nonce, uint counter, byte[] output)
    {
        Span<uint> state = stackalloc uint[16];
        state[0] = 0x61707865; // "expa"
        state[1] = 0x3320646e; // "nd 3"
        state[2] = 0x79622d32; // "2-by"
        state[3] = 0x6b206574; // "te k"

        for (var i = 0; i < 8; i++)
        {
            state[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key.AsSpan(i * 4, 4));
        }

        state[12] = counter;
        state[13] = BinaryPrimitives.ReadUInt32LittleEndian(nonce.AsSpan(0, 4));
        state[14] = BinaryPrimitives.ReadUInt32LittleEndian(nonce.AsSpan(4, 4));
        state[15] = BinaryPrimitives.ReadUInt32LittleEndian(nonce.AsSpan(8, 4));

        Span<uint> working = stackalloc uint[16];
        state.CopyTo(working);

        for (var round = 0; round < 10; round++)
        {
            // 列轮
            QuarterRound(working, 0, 4, 8, 12);
            QuarterRound(working, 1, 5, 9, 13);
            QuarterRound(working, 2, 6, 10, 14);
            QuarterRound(working, 3, 7, 11, 15);
            // 对角轮
            QuarterRound(working, 0, 5, 10, 15);
            QuarterRound(working, 1, 6, 11, 12);
            QuarterRound(working, 2, 7, 8, 13);
            QuarterRound(working, 3, 4, 9, 14);
        }

        for (var i = 0; i < 16; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(i * 4, 4), working[i] + state[i]);
        }
    }

    private static void QuarterRound(Span<uint> x, int a, int b, int c, int d)
    {
        x[a] += x[b]; x[d] = RotateLeft(x[d] ^ x[a], 16);
        x[c] += x[d]; x[b] = RotateLeft(x[b] ^ x[c], 12);
        x[a] += x[b]; x[d] = RotateLeft(x[d] ^ x[a], 8);
        x[c] += x[d]; x[b] = RotateLeft(x[b] ^ x[c], 7);
    }

    private static uint RotateLeft(uint value, int bits) => (value << bits) | (value >> (32 - bits));
}
