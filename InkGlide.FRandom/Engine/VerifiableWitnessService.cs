using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using InkGlide.FRandom.Models;

namespace InkGlide.FRandom.Engine;

/// <summary>
/// 外部公开随机信标（League of Entropy drand Quicknet）与自定义公证服务客户端：
/// 为 ChaCha20 可验证抽选提供不可提前预测且全球公开可查的外部熵源，超时严格收敛以防阻塞课堂。
/// </summary>
public static class VerifiableWitnessService
{
    public const string DrandQuicknetChainHash = "52db9ba70e0cc0f6eaf7803dd07447a1f5477735fd3f661792ba94600c84e971";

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

    public static async Task<WitnessFetchOutcome> FetchDrandWitnessAsync(
        CancellationToken cancellationToken = default)
    {
        var clientNonceHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        string? lastError = null;

        foreach (var endpoint in DrandBaseEndpoints)
        {
            try
            {
                var payload = await SharedHttp
                    .GetFromJsonAsync<DrandBeaconPayload>($"{endpoint}/public/latest", JsonOpts, cancellationToken)
                    .ConfigureAwait(false);
                if (payload is null || payload.Round <= 0 || string.IsNullOrWhiteSpace(payload.Randomness))
                {
                    lastError = "信标节点返回了空载荷。";
                    continue;
                }

                var witness = new VerifiableWitnessRecord(
                    WitnessKind: "drand",
                    ProviderLabel: "League of Entropy (drand Quicknet)",
                    EndpointUrl: endpoint,
                    BeaconRound: payload.Round,
                    BeaconRandomnessHex: payload.Randomness.Trim().ToLowerInvariant(),
                    BeaconSignatureHex: payload.Signature?.Trim().ToLowerInvariant(),
                    ClientNonceHex: clientNonceHex,
                    CommittedAtUtc: DateTimeOffset.UtcNow);
                return new WitnessFetchOutcome(true, witness, $"已获取公开随机信标轮次 #{payload.Round}。");
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
            }
        }

        return new WitnessFetchOutcome(false, null, $"无法连接 drand 公开信标：{lastError ?? "请求超时"}");
    }

    public static async Task<(bool Passed, string Detail)> VerifyDrandRoundOnlineAsync(
        VerifiableWitnessRecord witness,
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(witness.WitnessKind, "drand", StringComparison.OrdinalIgnoreCase) ||
            !witness.BeaconRound.HasValue ||
            string.IsNullOrWhiteSpace(witness.BeaconRandomnessHex))
        {
            return (false, "该证明不包含 drand 公开随机信标记录。");
        }

        var round = witness.BeaconRound.Value;
        var endpoints = !string.IsNullOrWhiteSpace(witness.EndpointUrl)
            ? new[] { witness.EndpointUrl.TrimEnd('/') }.Concat(DrandBaseEndpoints).Distinct(StringComparer.OrdinalIgnoreCase)
            : DrandBaseEndpoints;

        string? lastError = null;
        foreach (var endpoint in endpoints)
        {
            try
            {
                var payload = await SharedHttp
                    .GetFromJsonAsync<DrandBeaconPayload>($"{endpoint}/public/{round}", JsonOpts, cancellationToken)
                    .ConfigureAwait(false);
                if (payload is null || string.IsNullOrWhiteSpace(payload.Randomness))
                {
                    lastError = "公开节点返回空数据。";
                    continue;
                }

                var randMatch = string.Equals(
                    payload.Randomness.Trim(),
                    witness.BeaconRandomnessHex.Trim(),
                    StringComparison.OrdinalIgnoreCase);
                var sigMatch = string.IsNullOrWhiteSpace(witness.BeaconSignatureHex) ||
                               string.Equals(payload.Signature?.Trim(), witness.BeaconSignatureHex.Trim(), StringComparison.OrdinalIgnoreCase);

                if (!randMatch || !sigMatch)
                {
                    return (false, $"公网 drand 轮次 #{round} 的随机数或 BLS 签名与证明记录不符，证明可能已被篡改！");
                }

                return (true, $"公网核验通过：drand 轮次 #{round} 随机数与签名和全球公开信标完全一致。");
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
        if (string.IsNullOrWhiteSpace(trimmed) || !Uri.TryCreate(trimmed, UriKind.Absolute, out var baseUri))
        {
            return new WitnessFetchOutcome(false, null, "尚未填写合法的自定义公证服务地址（需以 https:// 或 http:// 开头）。");
        }

        var clientNonceHex = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        try
        {
            var targetUri = trimmed.EndsWith("/v1/notarize", StringComparison.OrdinalIgnoreCase)
                ? baseUri
                : new Uri(baseUri.ToString().TrimEnd('/') + "/v1/notarize");

            using var resp = await SharedHttp.PostAsJsonAsync(targetUri, new
            {
                protocol = ChaCha20VerifiableEngine.WitnessProtocolId,
                candidateFingerprintSha256,
                clientNonceHex
            }, JsonOpts, cancellationToken).ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
            {
                return new WitnessFetchOutcome(false, null, $"公证服务返回 HTTP {(int)resp.StatusCode}。");
            }

            var data = await resp.Content.ReadFromJsonAsync<CustomNotaryResponse>(JsonOpts, cancellationToken)
                .ConfigureAwait(false);
            if (data is null || string.IsNullOrWhiteSpace(data.RandomnessHex))
            {
                return new WitnessFetchOutcome(false, null, "公证服务响应缺少 randomnessHex 字段。");
            }

            var witness = new VerifiableWitnessRecord(
                WitnessKind: "custom-notary",
                ProviderLabel: string.IsNullOrWhiteSpace(data.ProviderName) ? "自定义公证服务" : data.ProviderName.Trim(),
                EndpointUrl: targetUri.ToString(),
                BeaconRound: data.Round,
                BeaconRandomnessHex: data.RandomnessHex.Trim().ToLowerInvariant(),
                BeaconSignatureHex: data.SignatureHex?.Trim().ToLowerInvariant(),
                ClientNonceHex: clientNonceHex,
                CommittedAtUtc: DateTimeOffset.UtcNow);
            return new WitnessFetchOutcome(true, witness, $"已获取 {witness.ProviderLabel} 公证熵源。");
        }
        catch (Exception ex)
        {
            return new WitnessFetchOutcome(false, null, $"连接自定义公证服务失败：{ex.Message}");
        }
    }
}
