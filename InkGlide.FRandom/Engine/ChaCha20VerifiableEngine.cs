using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InkGlide.FRandom.Models;

namespace InkGlide.FRandom.Engine;

/// <summary>
/// 纯托管 RFC 7539 ChaCha20 确定性流密码随机引擎与可验证公平证明回放器：
/// 采用无偏拒绝采样（Rejection Sampling）消除取模偏差，同时支持本地离线证明（v1）
/// 与绑定外部随机信标 / 公证服务熵源的见证证明（v2）独立重演验算。
/// </summary>
public sealed class ChaCha20VerifiableEngine
{
    public const string ProtocolId = "InkGlide-ChaCha20-RFC7539-v1";
    public const string WitnessProtocolId = "InkGlide-ChaCha20-Witness-v2";
    public const string ProofPackageFormat = "InkGlide-VerifiableProofPackage-v1";

    private static readonly JsonSerializerOptions ProofJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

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
    /// 执行一次本地离线可验证随机抽样（v1 协议）。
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
        var resultDigest = ComputeResultDigest(ProtocolId, seed, nonce, candidateFingerprint, selected, witness: null);

        var proof = new VerifiableProofRecord(
            Protocol: ProtocolId,
            SeedHex: Convert.ToHexString(seed).ToLowerInvariant(),
            NonceHex: Convert.ToHexString(nonce).ToLowerInvariant(),
            CandidateFingerprintSha256: candidateFingerprint,
            OrderedCandidateLabels: orderedCandidateLabels.ToArray(),
            RequestedCount: take,
            SelectedIndices: selected,
            ResultDigestSha256: resultDigest,
            GeneratedAtUtc: DateTimeOffset.UtcNow,
            Witness: null);

        return (selected, proof);
    }

    /// <summary>
    /// 执行一次绑定外部随机信标或公证熵源的 ChaCha20 见证抽样（v2 协议）：
    /// 种子与 Nonce 完全由「候选池承诺 + 客户端 Nonce + 外部见证随机数」确定性派生，
    /// 任何独立第三方均可复算派生过程，防止本机挑种子作弊。
    /// </summary>
    public static (IReadOnlyList<int> SelectedIndices, VerifiableProofRecord Proof) DrawWithWitnessProof(
        IReadOnlyList<string> orderedCandidateLabels,
        int requestedCount,
        VerifiableWitnessRecord witness)
    {
        var n = orderedCandidateLabels.Count;
        var take = Math.Clamp(requestedCount, 0, n);
        var candidateFingerprint = ComputeCandidateFingerprint(orderedCandidateLabels);
        var (seed, nonce) = DeriveWitnessSeedAndNonce(candidateFingerprint, witness);

        var selected = RunDeterministicSelection(seed, nonce, n, take);
        var resultDigest = ComputeResultDigest(WitnessProtocolId, seed, nonce, candidateFingerprint, selected, witness);

        var proof = new VerifiableProofRecord(
            Protocol: WitnessProtocolId,
            SeedHex: Convert.ToHexString(seed).ToLowerInvariant(),
            NonceHex: Convert.ToHexString(nonce).ToLowerInvariant(),
            CandidateFingerprintSha256: candidateFingerprint,
            OrderedCandidateLabels: orderedCandidateLabels.ToArray(),
            RequestedCount: take,
            SelectedIndices: selected,
            ResultDigestSha256: resultDigest,
            GeneratedAtUtc: DateTimeOffset.UtcNow,
            Witness: witness);

        return (selected, proof);
    }

    public static string ComputeCandidateFingerprint(IReadOnlyList<string> labels)
    {
        var canonical = string.Join("\u001F", labels);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    /// <summary>
    /// 简版兼容入口：返回布尔结果与汇总说明。
    /// </summary>
    public static (bool IsValid, string Detail) VerifyAndReplay(VerifiableProofRecord proof)
    {
        var report = VerifyAndReplayDetailed(proof);
        return (report.IsValid, report.Summary);
    }

    /// <summary>
    /// 独立分步重演验算一条证明记录，逐项输出候选池指纹、抽前未来轮次承诺、见证派生、ChaCha20 重演与摘要校验结果。
    /// </summary>
    public static ProofVerificationReport VerifyAndReplayDetailed(VerifiableProofRecord proof)
    {
        ArgumentNullException.ThrowIfNull(proof);

        var steps = new List<ProofVerificationStep>();
        var isV1 = string.Equals(proof.Protocol, ProtocolId, StringComparison.Ordinal);
        var isV2 = string.Equals(proof.Protocol, WitnessProtocolId, StringComparison.Ordinal);
        if (!isV1 && !isV2)
        {
            steps.Add(new ProofVerificationStep("协议版本检查", false, $"未知协议标识：{proof.Protocol}"));
            return new ProofVerificationReport(false, $"未知协议标识：{proof.Protocol}", [], steps);
        }

        steps.Add(new ProofVerificationStep(
            "协议版本检查",
            true,
            isV2 ? "RFC 7539 ChaCha20 + 外部见证派生协议 (v2)" : "RFC 7539 ChaCha20 本地可复算协议 (v1)"));

        if (proof.OrderedCandidateLabels is null || proof.OrderedCandidateLabels.Count == 0 ||
            proof.OrderedCandidateLabels.Any(l => l is null))
        {
            steps.Add(new ProofVerificationStep("候选名单结构核对", false, "候选名单为空或包含空项。"));
            return new ProofVerificationReport(false, "候选名单数据无效。", [], steps);
        }

        if (proof.RequestedCount < 0 || proof.RequestedCount > proof.OrderedCandidateLabels.Count ||
            proof.SelectedIndices is null)
        {
            steps.Add(new ProofVerificationStep("抽选数量范围核对", false, "RequestedCount 超出候选人数范围。"));
            return new ProofVerificationReport(false, "证明中的抽选数量字段越界。", [], steps);
        }

        byte[] seed;
        byte[] nonce;
        try
        {
            seed = Convert.FromHexString(proof.SeedHex ?? string.Empty);
            nonce = Convert.FromHexString(proof.NonceHex ?? string.Empty);
        }
        catch (FormatException)
        {
            steps.Add(new ProofVerificationStep("种子与 Nonce 解析", false, "十六进制格式非法。"));
            return new ProofVerificationReport(false, "种子或 Nonce 十六进制格式非法。", [], steps);
        }

        if (seed.Length != 32 || nonce.Length != 12)
        {
            steps.Add(new ProofVerificationStep("种子与 Nonce 解析", false, "字节长度不符合 RFC 7539（32B / 12B）规范。"));
            return new ProofVerificationReport(false, "种子或 Nonce 字节长度不符合 RFC 7539 规范。", [], steps);
        }

        var recomputedFingerprint = ComputeCandidateFingerprint(proof.OrderedCandidateLabels);
        if (!string.Equals(recomputedFingerprint, proof.CandidateFingerprintSha256, StringComparison.OrdinalIgnoreCase))
        {
            steps.Add(new ProofVerificationStep("候选名单指纹核对", false, "SHA-256 指纹与候选人列表不匹配，名单可能被篡改。"));
            return new ProofVerificationReport(false, "候选人快照指纹不匹配，名单可能已被篡改。", [], steps);
        }

        steps.Add(new ProofVerificationStep(
            "候选名单指纹核对",
            true,
            $"共 {proof.OrderedCandidateLabels.Count} 位候选人，SHA-256 指纹一致（{recomputedFingerprint[..12]}…）。"));

        if (isV2)
        {
            var witness = proof.Witness;
            if (witness is null || !VerifiableWitnessService.IsValidHex(witness.BeaconRandomnessHex, 16, 64))
            {
                steps.Add(new ProofVerificationStep("外部见证载荷校验", false, "v2 见证证明缺少合法的十六进制外部随机数载荷。"));
                return new ProofVerificationReport(false, "v2 见证证明缺少合法的外部随机数载荷。", [], steps);
            }

            if (!string.IsNullOrEmpty(witness.ClientNonceHex) &&
                !VerifiableWitnessService.IsValidHex(witness.ClientNonceHex, 4, 64))
            {
                steps.Add(new ProofVerificationStep("外部见证载荷校验", false, "客户端 Nonce 十六进制格式非法。"));
                return new ProofVerificationReport(false, "客户端 Nonce 十六进制格式非法。", [], steps);
            }

            var isDrand = string.Equals(witness.WitnessKind, "drand", StringComparison.OrdinalIgnoreCase);
            if (isDrand)
            {
                if (!witness.BeaconRound.HasValue || witness.BeaconRound.Value <= 0)
                {
                    steps.Add(new ProofVerificationStep("drand 信标一致性核对", false, "缺少合法的 drand 轮次编号。"));
                    return new ProofVerificationReport(false, "drand 轮次编号非法。", [], steps);
                }

                if (!VerifiableWitnessService.VerifyDrandSignatureRandomnessBinding(
                        witness.BeaconSignatureHex,
                        witness.BeaconRandomnessHex))
                {
                    steps.Add(new ProofVerificationStep("drand 信标一致性核对", false, "drand 签名缺失或与随机数不满足 SHA-256 绑定关系。"));
                    return new ProofVerificationReport(false, "drand 签名与随机数绑定校验未通过。", [], steps);
                }

                steps.Add(new ProofVerificationStep(
                    "drand 信标一致性核对",
                    true,
                    $"轮次 #{witness.BeaconRound.Value} 的随机数与签名 SHA-256 绑定一致。"));
            }

            if (!string.IsNullOrWhiteSpace(witness.PreDrawCommitmentSha256))
            {
                var targetRound = isDrand ? witness.BeaconRound!.Value : 0L;
                var expectedCommit = VerifiableWitnessService.ComputePreDrawCommitment(
                    recomputedFingerprint,
                    witness.ClientNonceHex ?? string.Empty,
                    targetRound,
                    witness.CommittedAtUtc);
                if (!string.Equals(expectedCommit, witness.PreDrawCommitmentSha256, StringComparison.OrdinalIgnoreCase))
                {
                    steps.Add(new ProofVerificationStep("抽前未来轮次承诺核对", false, "抽前承诺摘要与候选名单指纹、客户端 Nonce 或承诺时刻不符。"));
                    return new ProofVerificationReport(false, "抽前承诺摘要核对未通过。", [], steps);
                }

                if (isDrand)
                {
                    var expectedPublishAt = VerifiableWitnessService.ComputeQuicknetRoundPublishTimeUtc(witness.BeaconRound!.Value);
                    if (!witness.BeaconPublishAtUtc.HasValue ||
                        Math.Abs((witness.BeaconPublishAtUtc.Value - expectedPublishAt).TotalSeconds) > 1.0 ||
                        witness.CommittedAtUtc >= witness.BeaconPublishAtUtc.Value)
                    {
                        steps.Add(new ProofVerificationStep("抽前未来轮次承诺核对", false, "承诺时刻不早于目标 drand 轮次的官方公布时刻。"));
                        return new ProofVerificationReport(false, "未来轮次时间先后校验未通过。", [], steps);
                    }
                }

                steps.Add(new ProofVerificationStep(
                    "抽前未来轮次承诺核对",
                    true,
                    $"抽前承诺一致（{expectedCommit[..12]}…），且承诺时刻早于目标信标公布时刻。"));
            }

            var (expectedSeed, expectedNonce) = DeriveWitnessSeedAndNonce(recomputedFingerprint, witness);
            var seedMatches = seed.AsSpan().SequenceEqual(expectedSeed) && nonce.AsSpan().SequenceEqual(expectedNonce);
            if (!seedMatches)
            {
                steps.Add(new ProofVerificationStep("外部见证种子派生", false, "Seed / Nonce 与外部见证熵源的确定性派生结果不符。"));
                return new ProofVerificationReport(false, "外部见证种子派生不一致，种子可能被替换。", [], steps);
            }

            var roundPart = witness.BeaconRound.HasValue ? $"轮次 #{witness.BeaconRound.Value}" : witness.ProviderLabel;
            steps.Add(new ProofVerificationStep(
                "外部见证种子派生",
                true,
                $"已复算 {witness.ProviderLabel}（{roundPart}）与候选承诺的确定性派生，完全吻合。"));
        }

        var (replayed, drawTrace) = RunDeterministicSelectionWithTrace(
            seed,
            nonce,
            proof.OrderedCandidateLabels,
            proof.RequestedCount);
        if (!replayed.SequenceEqual(proof.SelectedIndices))
        {
            steps.Add(new ProofVerificationStep("随机算法重演核对", false, "按相同种子重新推演出的结果与记录不一致。"));
            return new ProofVerificationReport(false, "重演结果与记录不一致，证明可能已被修改。", [], steps, drawTrace);
        }

        var names = replayed.Select(i => proof.OrderedCandidateLabels[i]).ToArray();
        steps.Add(new ProofVerificationStep(
            "随机算法重演核对",
            true,
            $"按相同名单与种子完整重算 {replayed.Count} 轮，落点完全一致：{string.Join("、", names)}。"));

        var recomputedDigest = ComputeResultDigest(proof.Protocol, seed, nonce, recomputedFingerprint, replayed, proof.Witness);
        if (!string.Equals(recomputedDigest, proof.ResultDigestSha256, StringComparison.OrdinalIgnoreCase))
        {
            steps.Add(new ProofVerificationStep("防伪摘要核对", false, "防伪摘要不匹配，证明内容可能被改动。"));
            return new ProofVerificationReport(false, "防伪摘要校验未通过，证明内容可能已被改动。", names, steps, drawTrace);
        }

        steps.Add(new ProofVerificationStep("防伪摘要核对", true, "完整防伪指纹一致，未发现篡改痕迹。"));

        var modeDesc = isV2 && proof.Witness is not null
            ? (!string.IsNullOrWhiteSpace(proof.Witness.PreDrawCommitmentSha256)
                ? "已完成未来轮次承诺与公开随机源重算核对，结果一致"
                : "已结合公开随机源完成重算核对，结果一致")
            : "已完成本地重算核对，结果一致";
        return new ProofVerificationReport(true, $"{modeDesc} · 中签：{string.Join("、", names)}", names, steps, drawTrace);
    }

    public static string SerializeProofPackage(DrawHistoryEntry entry)
    {
        if (entry.VerifiableProof is null)
        {
            throw new InvalidOperationException("该历史记录不含可验证公平证明。");
        }

        var pkg = new VerifiableProofPackage(
            Format: ProofPackageFormat,
            SourceName: entry.SourceName,
            SubjectName: entry.SubjectName,
            AlgorithmLabel: entry.AlgorithmLabel,
            ExportedAtUtc: DateTimeOffset.UtcNow,
            PickedNames: entry.Items.Select(i => i.DisplayName).ToArray(),
            Proof: entry.VerifiableProof);

        return JsonSerializer.Serialize(pkg, ProofJsonOptions);
    }

    public static bool TryParseProofPackage(string rawJson, out VerifiableProofPackage? package, out string error)
    {
        package = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            error = "证明文件内容为空。";
            return false;
        }

        try
        {
            // 同时兼容完整证明信封（VerifiableProofPackage）与裸 VerifiableProofRecord JSON
            using var doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "证明文件不是合法的 JSON 对象。";
                return false;
            }

            if (doc.RootElement.TryGetProperty("proof", out _) || doc.RootElement.TryGetProperty("Proof", out _))
            {
                var parsed = JsonSerializer.Deserialize<VerifiableProofPackage>(rawJson, ProofJsonOptions);
                if (parsed?.Proof is not null)
                {
                    package = parsed with { Proof = SanitizeImportedProof(parsed.Proof) };
                    return true;
                }
            }

            var bareProof = JsonSerializer.Deserialize<VerifiableProofRecord>(rawJson, ProofJsonOptions);
            if (bareProof is not null && !string.IsNullOrWhiteSpace(bareProof.Protocol))
            {
                var sanitizedProof = SanitizeImportedProof(bareProof);
                var safeLabels = sanitizedProof.OrderedCandidateLabels ?? [];
                var safeIndices = sanitizedProof.SelectedIndices ?? [];
                var winners = safeIndices
                    .Where(i => i >= 0 && i < safeLabels.Count)
                    .Select(i => safeLabels[i])
                    .ToArray();
                package = new VerifiableProofPackage(
                    Format: ProofPackageFormat,
                    SourceName: "导入的独立证明",
                    SubjectName: null,
                    AlgorithmLabel: sanitizedProof.Protocol,
                    ExportedAtUtc: sanitizedProof.GeneratedAtUtc,
                    PickedNames: winners,
                    Proof: sanitizedProof);
                return true;
            }

            error = "文件中缺少有效的证明数据结构。";
            return false;
        }
        catch (Exception ex)
        {
            error = $"无法解析证明文件：{ex.Message}";
            return false;
        }
    }

    private static VerifiableProofRecord SanitizeImportedProof(VerifiableProofRecord proof)
    {
        if (proof.Witness is not null &&
            !string.IsNullOrWhiteSpace(proof.Witness.EndpointUrl) &&
            !VerifiableWitnessService.IsSafeHttpsViewerUrl(proof.Witness.EndpointUrl))
        {
            return proof with { Witness = proof.Witness with { EndpointUrl = null } };
        }

        return proof;
    }

    private static (byte[] Seed32, byte[] Nonce12) DeriveWitnessSeedAndNonce(
        string candidateFingerprint,
        VerifiableWitnessRecord witness)
    {
        var roundToken = witness.BeaconRound?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        var clientNonce = witness.ClientNonceHex ?? string.Empty;
        var randomness = witness.BeaconRandomnessHex ?? string.Empty;

        var seedInput = $"{WitnessProtocolId}|seed|{candidateFingerprint}|{clientNonce}|{roundToken}|{randomness}";
        var seed = SHA256.HashData(Encoding.UTF8.GetBytes(seedInput));

        var nonceInput = $"{WitnessProtocolId}|nonce|{randomness}|{clientNonce}|{roundToken}";
        var nonceHash = SHA256.HashData(Encoding.UTF8.GetBytes(nonceInput));
        var nonce = nonceHash[..12];

        return (seed, nonce);
    }

    /// <summary>
    /// 生成零第三方依赖的独立 Python 3 验算脚本，所有字段经严格校验与 JSON 字面量转义，防止脚本注入。
    /// </summary>
    public static string GenerateStandalonePythonVerifier(VerifiableProofRecord proof)
    {
        ArgumentNullException.ThrowIfNull(proof);

        if (!VerifiableWitnessService.IsValidHex(proof.SeedHex, 32, 32) ||
            !VerifiableWitnessService.IsValidHex(proof.NonceHex, 12, 12) ||
            !VerifiableWitnessService.IsValidHex(proof.CandidateFingerprintSha256, 32, 32))
        {
            throw new InvalidDataException("证明中包含非法十六进制字段，拒绝生成验算脚本。");
        }

        if (proof.Witness is not null)
        {
            if (!VerifiableWitnessService.IsValidHex(proof.Witness.BeaconRandomnessHex, 16, 64))
            {
                throw new InvalidDataException("证明中的外部见证随机数格式非法，拒绝生成验算脚本。");
            }

            if (!string.IsNullOrEmpty(proof.Witness.ClientNonceHex) &&
                !VerifiableWitnessService.IsValidHex(proof.Witness.ClientNonceHex, 4, 64))
            {
                throw new InvalidDataException("证明中的客户端 Nonce 格式非法，拒绝生成验算脚本。");
            }

            if (!string.IsNullOrEmpty(proof.Witness.BeaconSignatureHex) &&
                !VerifiableWitnessService.IsValidHex(proof.Witness.BeaconSignatureHex, 16, 256))
            {
                throw new InvalidDataException("证明中的外部见证签名格式非法，拒绝生成验算脚本。");
            }

            if (!string.IsNullOrEmpty(proof.Witness.PreDrawCommitmentSha256) &&
                !VerifiableWitnessService.IsValidHex(proof.Witness.PreDrawCommitmentSha256, 32, 32))
            {
                throw new InvalidDataException("证明中的抽前承诺摘要格式非法，拒绝生成验算脚本。");
            }
        }

        var safeCandidates = (proof.OrderedCandidateLabels ?? []).Select(c => c ?? string.Empty).ToArray();
        var safeIndices = (proof.SelectedIndices ?? []).ToArray();
        var candidatesJson = JsonSerializer.Serialize(safeCandidates);
        var indicesJson = JsonSerializer.Serialize(safeIndices);

        var sb = new StringBuilder();
        sb.AppendLine("# InkGlide 独立随机抽选验算脚本（仅使用 Python 标准库，无需安装任何包）");
        sb.AppendLine("import hashlib, struct");
        sb.AppendLine();
        sb.AppendLine($"CANDIDATES = {candidatesJson}");
        sb.AppendLine($"SEED_HEX = {JsonSerializer.Serialize(proof.SeedHex.Trim().ToLowerInvariant())}");
        sb.AppendLine($"NONCE_HEX = {JsonSerializer.Serialize(proof.NonceHex.Trim().ToLowerInvariant())}");
        sb.AppendLine($"REQUESTED_COUNT = {Math.Clamp(proof.RequestedCount, 0, safeCandidates.Length)}");
        sb.AppendLine($"EXPECTED_INDICES = {indicesJson}");
        sb.AppendLine($"EXPECTED_FINGERPRINT = {JsonSerializer.Serialize(proof.CandidateFingerprintSha256.Trim().ToLowerInvariant())}");
        if (proof.Witness is not null)
        {
            var roundToken = proof.Witness.BeaconRound?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
            sb.AppendLine($"WITNESS_KIND = {JsonSerializer.Serialize(proof.Witness.WitnessKind ?? string.Empty)}");
            sb.AppendLine($"WITNESS_ROUND = {JsonSerializer.Serialize(roundToken)}");
            sb.AppendLine($"WITNESS_RANDOMNESS = {JsonSerializer.Serialize(proof.Witness.BeaconRandomnessHex!.Trim().ToLowerInvariant())}");
            sb.AppendLine($"WITNESS_SIGNATURE = {JsonSerializer.Serialize(proof.Witness.BeaconSignatureHex?.Trim().ToLowerInvariant() ?? string.Empty)}");
            sb.AppendLine($"CLIENT_NONCE = {JsonSerializer.Serialize(proof.Witness.ClientNonceHex?.Trim().ToLowerInvariant() ?? string.Empty)}");
            if (!string.IsNullOrWhiteSpace(proof.Witness.PreDrawCommitmentSha256))
            {
                sb.AppendLine($"COMMITTED_AT_UNIX_MS = {proof.Witness.CommittedAtUtc.ToUnixTimeMilliseconds()}");
                sb.AppendLine($"EXPECTED_PRE_DRAW_COMMITMENT = {JsonSerializer.Serialize(proof.Witness.PreDrawCommitmentSha256.Trim().ToLowerInvariant())}");
            }
        }
        sb.AppendLine();
        sb.AppendLine("def rotl32(v, c): return ((v << c) & 0xffffffff) | (v >> (32 - c))");
        sb.AppendLine("def chacha20_block(key, nonce, counter):");
        sb.AppendLine("    st = [0x61707865, 0x3320646e, 0x79622d32, 0x6b206574,");
        sb.AppendLine("          *struct.unpack('<8I', key), counter, *struct.unpack('<3I', nonce)]");
        sb.AppendLine("    x = list(st)");
        sb.AppendLine("    for _ in range(10):");
        sb.AppendLine("        for a, b, c, d in [(0,4,8,12),(1,5,9,13),(2,6,10,14),(3,7,11,15),(0,5,10,15),(1,6,11,12),(2,7,8,13),(3,4,9,14)]:");
        sb.AppendLine("            x[a]=(x[a]+x[b])&0xffffffff; x[d]=rotl32(x[d]^x[a],16)");
        sb.AppendLine("            x[c]=(x[c]+x[d])&0xffffffff; x[b]=rotl32(x[b]^x[c],12)");
        sb.AppendLine("            x[a]=(x[a]+x[b])&0xffffffff; x[d]=rotl32(x[d]^x[a],8)");
        sb.AppendLine("            x[c]=(x[c]+x[d])&0xffffffff; x[b]=rotl32(x[b]^x[c],7)");
        sb.AppendLine("    return struct.pack('<16I', *[(x[i]+st[i])&0xffffffff for i in range(16)])");
        sb.AppendLine();
        sb.AppendLine("fp = hashlib.sha256('\\x1f'.join(CANDIDATES).encode('utf-8')).hexdigest()");
        sb.AppendLine("assert fp == EXPECTED_FINGERPRINT, f'候选名单指纹不一致: {fp}'");
        if (proof.Witness is not null)
        {
            if (string.Equals(proof.Witness.WitnessKind, "drand", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(proof.Witness.BeaconSignatureHex))
            {
                sb.AppendLine("assert hashlib.sha256(bytes.fromhex(WITNESS_SIGNATURE)).hexdigest() == WITNESS_RANDOMNESS, 'drand 签名与随机数绑定不一致!'");
            }

            if (!string.IsNullOrWhiteSpace(proof.Witness.PreDrawCommitmentSha256))
            {
                var commitRoundExpr = string.Equals(proof.Witness.WitnessKind, "drand", StringComparison.OrdinalIgnoreCase)
                    ? "WITNESS_ROUND"
                    : "'0'";
                sb.AppendLine($"pre_commit = hashlib.sha256(f'{WitnessProtocolId}|commit|{{fp}}|{{CLIENT_NONCE}}|{{{commitRoundExpr}}}|{{COMMITTED_AT_UNIX_MS}}'.encode()).hexdigest()");
                sb.AppendLine("assert pre_commit == EXPECTED_PRE_DRAW_COMMITMENT, '抽前承诺摘要不一致!'");
            }

            sb.AppendLine($"derived_seed = hashlib.sha256(f'{WitnessProtocolId}|seed|{{fp}}|{{CLIENT_NONCE}}|{{WITNESS_ROUND}}|{{WITNESS_RANDOMNESS}}'.encode()).hexdigest()");
            sb.AppendLine($"derived_nonce = hashlib.sha256(f'{WitnessProtocolId}|nonce|{{WITNESS_RANDOMNESS}}|{{CLIENT_NONCE}}|{{WITNESS_ROUND}}'.encode()).hexdigest()[:24]");
            sb.AppendLine("assert derived_seed == SEED_HEX and derived_nonce == NONCE_HEX, '外部随机源派生种子不匹配!'");
        }
        sb.AppendLine("key, nonce, ctr, buf, off = bytes.fromhex(SEED_HEX), bytes.fromhex(NONCE_HEX), 1, b'', 64");
        sb.AppendLine("def next_u32():");
        sb.AppendLine("    global ctr, buf, off");
        sb.AppendLine("    if off + 4 > 64: buf, ctr, off = chacha20_block(key, nonce, ctr), ctr + 1, 0");
        sb.AppendLine("    val = struct.unpack_from('<I', buf, off)[0]; off += 4; return val");
        sb.AppendLine("def next_unbiased(bound):");
        sb.AppendLine("    if bound <= 1: return 0");
        sb.AppendLine("    th = (1 << 32) % bound");
        sb.AppendLine("    while True:");
        sb.AppendLine("        r = next_u32()");
        sb.AppendLine("        if r >= th: return r % bound");
        sb.AppendLine();
        sb.AppendLine("pool, picked = list(range(len(CANDIDATES))), []");
        sb.AppendLine("for i in range(REQUESTED_COUNT):");
        sb.AppendLine("    j = i + next_unbiased(len(CANDIDATES) - i)");
        sb.AppendLine("    pool[i], pool[j] = pool[j], pool[i]");
        sb.AppendLine("    picked.append(pool[i])");
        sb.AppendLine("assert picked == EXPECTED_INDICES, f'重演结果不一致: {picked} vs {EXPECTED_INDICES}'");
        sb.AppendLine("print('独立验算通过，中签结果：', [CANDIDATES[i] for i in picked])");
        return sb.ToString();
    }

    private static (List<int> Selected, List<ProofDrawTraceStep> Trace) RunDeterministicSelectionWithTrace(
        byte[] seed,
        byte[] nonce,
        IReadOnlyList<string> labels,
        int take)
    {
        var candidateCount = labels.Count;
        var engine = new ChaCha20VerifiableEngine(seed, nonce);
        var pool = Enumerable.Range(0, candidateCount).ToArray();
        var selected = new List<int>(take);
        var trace = new List<ProofDrawTraceStep>(take);

        for (var i = 0; i < take; i++)
        {
            var remaining = candidateCount - i;
            var rawRand = NextUnbiasedWithRaw(engine, remaining, out var offset);
            var pickIndex = i + offset;
            (pool[i], pool[pickIndex]) = (pool[pickIndex], pool[i]);
            var chosen = pool[i];
            selected.Add(chosen);
            trace.Add(new ProofDrawTraceStep(i + 1, remaining, rawRand, chosen, labels[chosen]));
        }

        return (selected, trace);
    }

    private static uint NextUnbiasedWithRaw(ChaCha20VerifiableEngine engine, int maxExclusive, out int offset)
    {
        if (maxExclusive <= 1)
        {
            offset = 0;
            return 0;
        }

        var bound = (uint)maxExclusive;
        var threshold = (uint)(0x1_0000_0000UL % bound);
        while (true)
        {
            var r = engine.NextUInt32();
            if (r >= threshold)
            {
                offset = (int)(r % bound);
                return r;
            }
        }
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

    private static string ComputeResultDigest(
        string protocolId,
        byte[] seed,
        byte[] nonce,
        string candidateFingerprint,
        IReadOnlyList<int> indices,
        VerifiableWitnessRecord? witness)
    {
        var basePayload = $"{protocolId}|{Convert.ToHexString(seed).ToLowerInvariant()}|{Convert.ToHexString(nonce).ToLowerInvariant()}|{candidateFingerprint}|{string.Join(",", indices)}";
        if (witness is not null)
        {
            basePayload += $"|{witness.WitnessKind}|{witness.BeaconRound}|{witness.BeaconRandomnessHex}|{witness.ClientNonceHex}";
            if (!string.IsNullOrWhiteSpace(witness.PreDrawCommitmentSha256))
            {
                basePayload += $"|{witness.PreDrawCommitmentSha256}|{witness.BeaconSignatureHex}|{witness.CommittedAtUtc.ToUnixTimeMilliseconds()}";
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(basePayload))).ToLowerInvariant();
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
