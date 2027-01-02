using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using InkGlide.FRandom.Models;

namespace InkGlide.FRandom.Engine;

/// <summary>
/// 外部公开随机信标（League of Entropy drand Quicknet）与自定义公证服务客户端：
/// 采用未来轮次 Commit-Reveal 机制，在目标轮次公布前先锁定候选名单指纹与客户端 Nonce 承诺，
/// 等待目标轮次公布后拉取并校验签名与随机数绑定，防止本机事前挑结果。
/// </summary>
public static class VerifiableWitnessService
{
    public const string DrandQuicknetChainHash = "52db9ba70e0cc0f6eaf7803dd07447a1f5477735fd3f661792ba94600c84e971";
    public const long DrandQuicknetGenesisUnixSeconds = 1692803367L;
    public const long DrandQuicknetPeriodSeconds = 3L;

    private const int MinCommitLeadMilliseconds = 250;
    private const int BeaconPropagationBufferMilliseconds = 180;
    private const int MaxFutureWaitMilliseconds = 6500;
    private const int MaxRoundPollAttempts = 4;

    private static readonly string[] DrandBaseEndpoints =
    [
        $"https://api.drand.sh/{DrandQuicknetChainHash}",
        $"https://drand.cloudflare.com/{DrandQuicknetChainHash}"
    ];

    private static readonly HttpClient SharedHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(4.0)
    };

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private sealed class DrandBeaconPayload
    {
        [JsonPropertyName("round")]
        public long Round { get; set; }

        [JsonPropertyName("randomness")]
        public string? Randomness { get; set; }

        [JsonPropertyName("signature")]
        public string? Signature { get; set; }
    }

    private sealed class CustomNotaryResponse
    {
        [JsonPropertyName("round")]
        public long? Round { get; set; }

        [JsonPropertyName("randomnessHex")]
        public string? RandomnessHex { get; set; }

        [JsonPropertyName("signatureHex")]
        public string? SignatureHex { get; set; }

        [JsonPropertyName("providerName")]
        public string? ProviderName { get; set; }
    }

    public sealed record WitnessFetchOutcome(
        bool Succeeded,
        VerifiableWitnessRecord? Witness,
        string Message);

    public static DateTimeOffset ComputeQuicknetRoundPublishTimeUtc(long round)
    {
        if (round < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(round), "drand 轮次必须为正整数。");
        }

        var unixSec = checked(DrandQuicknetGenesisUnixSeconds + (round - 1) * DrandQuicknetPeriodSeconds);
        return DateTimeOffset.FromUnixTimeSeconds(unixSec);
    }

    /// <summary>
    /// 计算严格晚于承诺时刻的下一个 drand Quicknet 未来轮次及其理论公布时刻。
    /// </summary>
    public static (long TargetRound, DateTimeOffset PublishAtUtc) ComputeNextFutureQuicknetRound(DateTimeOffset committedAtUtc)
    {
        var committedSec = committedAtUtc.ToUnixTimeSeconds();
        var currentRound = committedSec >= DrandQuicknetGenesisUnixSeconds
            ? ((committedSec - DrandQuicknetGenesisUnixSeconds) / DrandQuicknetPeriodSeconds) + 1
            : 0L;
        var targetRound = Math.Max(1L, currentRound + 1);
        var publishAtUtc = ComputeQuicknetRoundPublishTimeUtc(targetRound);
        if (publishAtUtc - committedAtUtc < TimeSpan.FromMilliseconds(MinCommitLeadMilliseconds))
        {
            targetRound++;
            publishAtUtc = ComputeQuicknetRoundPublishTimeUtc(targetRound);
        }

        return (targetRound, publishAtUtc);
    }

    public static string ComputePreDrawCommitment(
        string candidateFingerprintSha256,
        string clientNonceHex,
        long targetRound,
        DateTimeOffset committedAtUtc)
    {
        var canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"{ChaCha20VerifiableEngine.WitnessProtocolId}|commit|{candidateFingerprintSha256}|{clientNonceHex}|{targetRound}|{committedAtUtc.ToUnixTimeMilliseconds()}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    public static bool IsValidHex(string? value, int minBytes, int maxBytes)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if ((trimmed.Length & 1) != 0)
        {
            return false;
        }

        var byteLen = trimmed.Length / 2;
        if (byteLen < minBytes || byteLen > maxBytes)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 校验 drand 信标签名与随机数的规范绑定关系（randomness == SHA-256(signature)）。
    /// </summary>
    public static bool VerifyDrandSignatureRandomnessBinding(string? signatureHex, string? randomnessHex)
    {
        if (!IsValidHex(randomnessHex, 32, 32) || !IsValidHex(signatureHex, 48, 96))
        {
            return false;
        }

        try
        {
            var sigBytes = Convert.FromHexString(signatureHex!.Trim());
            var randBytes = Convert.FromHexString(randomnessHex!.Trim());
            var expectedRand = SHA256.HashData(sigBytes);
            return CryptographicOperations.FixedTimeEquals(expectedRand, randBytes);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static bool IsSafeHttpsViewerUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
               !string.IsNullOrWhiteSpace(uri.Host) &&
               !IsBlockedMetadataHost(uri);
    }

    public static Task<WitnessFetchOutcome> FetchDrandWitnessAsync(CancellationToken cancellationToken = default) =>
        FetchDrandWitnessAsync(candidateFingerprintSha256: null, cancellationToken);

    /// <summary>
    /// 执行未来轮次 Commit-Reveal 抽前锁定并等待下一个 drand Quicknet 轮次公布后拉取见证。
    /// </summary>
    public static async Task<WitnessFetchOutcome> FetchDrandWitnessAsync(
        string? candidateFingerprintSha256,
        CancellationToken cancellationToken = default)
    {
        var clientNonceHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var committedAtUtc = DateTimeOffset.UtcNow;
        var (targetRound, publishAtUtc) = ComputeNextFutureQuicknetRound(committedAtUtc);
        var preDrawCommitment = !string.IsNullOrWhiteSpace(candidateFingerprintSha256)
            ? ComputePreDrawCommitment(candidateFingerprintSha256.Trim().ToLowerInvariant(), clientNonceHex, targetRound, committedAtUtc)
            : null;

        var waitDuration = (publishAtUtc - DateTimeOffset.UtcNow) + TimeSpan.FromMilliseconds(BeaconPropagationBufferMilliseconds);
        if (waitDuration > TimeSpan.FromMilliseconds(MaxFutureWaitMilliseconds))
        {
            return new WitnessFetchOutcome(false, null, "本机系统时钟偏差过大，无法安全锁定未来 drand 轮次。");
        }

        if (waitDuration > TimeSpan.Zero)
        {
            await Task.Delay(waitDuration, cancellationToken).ConfigureAwait(false);
        }

        string? lastError = null;
        for (var attempt = 0; attempt < MaxRoundPollAttempts; attempt++)
        {
            foreach (var endpoint in DrandBaseEndpoints)
            {
                try
                {
                    var payload = await SharedHttp
                        .GetFromJsonAsync<DrandBeaconPayload>($"{endpoint}/public/{targetRound}", JsonOpts, cancellationToken)
                        .ConfigureAwait(false);
                    if (payload is null || payload.Round != targetRound)
                    {
                        lastError = $"信标节点未返回目标未来轮次 #{targetRound}。";
                        continue;
                    }

                    if (!VerifyDrandSignatureRandomnessBinding(payload.Signature, payload.Randomness))
                    {
                        lastError = "信标节点返回的签名与随机数未通过 SHA-256 绑定校验。";
                        continue;
                    }

                    var witness = new VerifiableWitnessRecord(
                        WitnessKind: "drand",
                        ProviderLabel: "League of Entropy (drand Quicknet)",
                        EndpointUrl: endpoint,
                        BeaconRound: payload.Round,
                        BeaconRandomnessHex: payload.Randomness!.Trim().ToLowerInvariant(),
                        BeaconSignatureHex: payload.Signature!.Trim().ToLowerInvariant(),
                        ClientNonceHex: clientNonceHex,
                        CommittedAtUtc: committedAtUtc,
                        PreDrawCommitmentSha256: preDrawCommitment,
                        BeaconPublishAtUtc: publishAtUtc);
                    return new WitnessFetchOutcome(true, witness, $"已完成未来轮次 #{payload.Round} 抽前承诺与公开信标绑定。");
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }
            }

            if (attempt + 1 < MaxRoundPollAttempts)
            {
                await Task.Delay(350, cancellationToken).ConfigureAwait(false);
            }
        }

        return new WitnessFetchOutcome(false, null, $"无法连接 drand 公开信标（轮次 #{targetRound}）：{lastError ?? "请求超时"}");
    }

    public static async Task<(bool Passed, string Detail)> VerifyDrandRoundOnlineAsync(
        VerifiableWitnessRecord witness,
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(witness.WitnessKind, "drand", StringComparison.OrdinalIgnoreCase) ||
            !witness.BeaconRound.HasValue ||
            witness.BeaconRound.Value <= 0 ||
            string.IsNullOrWhiteSpace(witness.BeaconRandomnessHex))
        {
            return (false, "该证明不包含合法的 drand 公开随机信标记录。");
        }

        if (string.IsNullOrWhiteSpace(witness.BeaconSignatureHex))
        {
            return (false, "证明缺少 drand 信标签名字段，拒绝通过核验。");
        }

        if (!VerifyDrandSignatureRandomnessBinding(witness.BeaconSignatureHex, witness.BeaconRandomnessHex))
        {
            return (false, "证明内部的 drand 签名与随机数不满足 SHA-256 绑定关系，证明可能已被篡改。");
        }

        var round = witness.BeaconRound.Value;
        var expectedPublishAtUtc = ComputeQuicknetRoundPublishTimeUtc(round);
        if (witness.BeaconPublishAtUtc.HasValue)
        {
            if (Math.Abs((witness.BeaconPublishAtUtc.Value - expectedPublishAtUtc).TotalSeconds) > 1.0)
            {
                return (false, $"证明中记录的轮次 #{round} 公布时间与 Quicknet 官方时间表不符。");
            }

            if (witness.CommittedAtUtc >= witness.BeaconPublishAtUtc.Value)
            {
                return (false, $"证明承诺时刻不早于轮次 #{round} 公布时刻，无法满足抽前未来轮次绑定。");
            }
        }

        var expectedRandBytes = Convert.FromHexString(witness.BeaconRandomnessHex.Trim());
        var expectedSigBytes = Convert.FromHexString(witness.BeaconSignatureHex.Trim());

        string? lastError = null;
        // 联机核验仅访问内置官方可信端点，忽略证明文件自带 EndpointUrl 以防伪造验证或 SSRF。
        foreach (var endpoint in DrandBaseEndpoints)
        {
            try
            {
                var payload = await SharedHttp
                    .GetFromJsonAsync<DrandBeaconPayload>($"{endpoint}/public/{round}", JsonOpts, cancellationToken)
                    .ConfigureAwait(false);
                if (payload is null || payload.Round != round ||
                    !VerifyDrandSignatureRandomnessBinding(payload.Signature, payload.Randomness))
                {
                    lastError = "官方节点返回了空载荷或异常格式。";
                    continue;
                }

                var actualRandBytes = Convert.FromHexString(payload.Randomness!.Trim());
                var actualSigBytes = Convert.FromHexString(payload.Signature!.Trim());
                var randMatch = CryptographicOperations.FixedTimeEquals(actualRandBytes, expectedRandBytes);
                var sigMatch = actualSigBytes.Length == expectedSigBytes.Length &&
                               CryptographicOperations.FixedTimeEquals(actualSigBytes, expectedSigBytes);

                if (!randMatch || !sigMatch)
                {
                    return (false, $"公网 drand 轮次 #{round} 的随机数或签名与证明记录不符，证明可能已被篡改。");
                }

                var commitmentNote = !string.IsNullOrWhiteSpace(witness.PreDrawCommitmentSha256)
                    ? "（含未来轮次抽前承诺）"
                    : string.Empty;
                return (true, $"公网核验通过：drand 轮次 #{round} 随机数与签名和官方公开信标完全一致{commitmentNote}。");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
            }
        }

        return (false, $"联机核验失败（网络不可达）：{lastError ?? "连接超时"}");
    }

    public static async Task<WitnessFetchOutcome> FetchCustomNotaryWitnessAsync(
        string? customEndpointUrl,
        string candidateFingerprintSha256,
        CancellationToken cancellationToken = default)
    {
        var trimmed = customEndpointUrl?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) ||
            !Uri.TryCreate(trimmed, UriKind.Absolute, out var baseUri) ||
            !IsAllowedCustomNotaryUri(baseUri))
        {
            return new WitnessFetchOutcome(false, null, "自定义公证服务地址仅支持 HTTPS 端点（本机调试除外）。");
        }

        var clientNonceHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var committedAtUtc = DateTimeOffset.UtcNow;
        var preDrawCommitment = ComputePreDrawCommitment(
            candidateFingerprintSha256.Trim().ToLowerInvariant(),
            clientNonceHex,
            targetRound: 0,
            committedAtUtc);

        try
        {
            var targetUri = trimmed.EndsWith("/v1/notarize", StringComparison.OrdinalIgnoreCase)
                ? baseUri
                : new Uri(baseUri.ToString().TrimEnd('/') + "/v1/notarize");

            using var resp = await SharedHttp.PostAsJsonAsync(targetUri, new
            {
                protocol = ChaCha20VerifiableEngine.WitnessProtocolId,
                candidateFingerprintSha256,
                clientNonceHex,
                committedAtUnixMs = committedAtUtc.ToUnixTimeMilliseconds(),
                preDrawCommitmentSha256 = preDrawCommitment
            }, JsonOpts, cancellationToken).ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
            {
                return new WitnessFetchOutcome(false, null, $"公证服务返回 HTTP {(int)resp.StatusCode}。");
            }

            var data = await resp.Content.ReadFromJsonAsync<CustomNotaryResponse>(JsonOpts, cancellationToken)
                .ConfigureAwait(false);
            if (data is null || !IsValidHex(data.RandomnessHex, 16, 64))
            {
                return new WitnessFetchOutcome(false, null, "公证服务响应缺少合法的十六进制 randomnessHex 字段。");
            }

            if (!string.IsNullOrWhiteSpace(data.SignatureHex) && !IsValidHex(data.SignatureHex, 16, 256))
            {
                return new WitnessFetchOutcome(false, null, "公证服务响应的 signatureHex 格式非法。");
            }

            var witness = new VerifiableWitnessRecord(
                WitnessKind: "custom-notary",
                ProviderLabel: string.IsNullOrWhiteSpace(data.ProviderName) ? "自定义公证服务" : data.ProviderName.Trim(),
                EndpointUrl: targetUri.ToString(),
                BeaconRound: data.Round,
                BeaconRandomnessHex: data.RandomnessHex!.Trim().ToLowerInvariant(),
                BeaconSignatureHex: data.SignatureHex?.Trim().ToLowerInvariant(),
                ClientNonceHex: clientNonceHex,
                CommittedAtUtc: committedAtUtc,
                PreDrawCommitmentSha256: preDrawCommitment);
            return new WitnessFetchOutcome(true, witness, $"已获取 {witness.ProviderLabel} 公证熵源。");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WitnessFetchOutcome(false, null, $"连接自定义公证服务失败：{ex.Message}");
        }
    }

    internal static bool IsAllowedCustomNotaryUri(Uri uri)
    {
        if (IsBlockedMetadataHost(uri))
        {
            return false;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return !string.IsNullOrWhiteSpace(uri.Host);
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return uri.IsLoopback;
        }

        return false;
    }

    private static bool IsBlockedMetadataHost(Uri uri)
    {
        if (IPAddress.TryParse(uri.Host, out var ip))
        {
            var bytes = ip.GetAddressBytes();
            if (bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254)
            {
                return true;
            }
        }

        return string.Equals(uri.Host, "metadata.google.internal", StringComparison.OrdinalIgnoreCase);
    }
}
