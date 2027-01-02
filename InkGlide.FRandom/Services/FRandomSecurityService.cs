using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClassIsland.Suite.Protocol.Storage;
using InkGlide.Core.Models;
using InkGlide.Core.Paths;
using InkGlide.Core.Services;

namespace InkGlide.FRandom.Services;

/// <summary>
/// 统一安全保护服务：支持本地 PBKDF2-SHA256 教师口令与联机委托 ClassFabric <c>host.auth.verify</c> 认证。
/// </summary>
public sealed class FRandomSecurityService
{
    public const string Pbkdf2AlgorithmId = "PBKDF2-SHA256";
    public const int DefaultPbkdf2Iterations = 120_000;
    private const int MinAcceptedPbkdf2Iterations = 10_000;
    private const int SaltLengthBytes = 32;
    private const int HashLengthBytes = 32;
    private const int LockoutThresholdAttempts = 5;
    private const int MaxLockoutSeconds = 300;

    private sealed record LocalPasswordRecord(
        string SaltBase64,
        string HashHex,
        string? Algorithm = null,
        int Iterations = 0);

    private readonly InkGlidePathResolver _paths;
    private readonly InkGlideSettingsService _settingsService;
    private readonly InkGlideFabricBusService _fabricBus;
    private readonly object _lockoutSync = new();

    private int _failedAttempts;
    private DateTimeOffset _lockoutUntilUtc = DateTimeOffset.MinValue;

    private string SecurityFilePath => Path.Combine(_paths.FRandomDirectory, "security.json");

    public int FailedAttemptCount
    {
        get
        {
            lock (_lockoutSync)
            {
                return _failedAttempts;
            }
        }
    }

    public TimeSpan RemainingLockout
    {
        get
        {
            lock (_lockoutSync)
            {
                var remaining = _lockoutUntilUtc - DateTimeOffset.UtcNow;
                return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
            }
        }
    }

    public bool IsLockedOut => RemainingLockout > TimeSpan.Zero;

    public FRandomSecurityService(
        InkGlidePathResolver paths,
        InkGlideSettingsService settingsService,
        InkGlideFabricBusService fabricBus)
    {
        _paths = paths;
        _settingsService = settingsService;
        _fabricBus = fabricBus;
    }

    public bool HasLocalPasswordConfigured() => File.Exists(SecurityFilePath);

    public async Task SetLocalPasswordAsync(string plainPassword, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(plainPassword))
        {
            if (File.Exists(SecurityFilePath))
            {
                File.Delete(SecurityFilePath);
            }

            ResetLockoutState();
            return;
        }

        var record = CreatePbkdf2Record(plainPassword);
        await SuiteAtomicFileStore.WriteAllTextAtomicAsync(
            SecurityFilePath,
            JsonSerializer.Serialize(record),
            cancellationToken).ConfigureAwait(false);
        ResetLockoutState();
    }

    /// <summary>
    /// 在校验既有口令通过后修改或清除本地教师口令。
    /// </summary>
    public async Task<(bool Succeeded, string Message)> VerifyAndChangeLocalPasswordAsync(
        string? currentPassword,
        string? newPassword,
        CancellationToken cancellationToken = default)
    {
        if (HasLocalPasswordConfigured() && !VerifyLocalPassword(currentPassword ?? string.Empty))
        {
            var remaining = RemainingLockout;
            return remaining > TimeSpan.Zero
                ? (false, $"尝试次数过多，请等待 {(int)Math.Ceiling(remaining.TotalSeconds)} 秒后重试。")
                : (false, "当前教师口令校验失败。");
        }

        await SetLocalPasswordAsync(newPassword ?? string.Empty, cancellationToken).ConfigureAwait(false);
        return (true, string.IsNullOrWhiteSpace(newPassword) ? "已移除本地教师口令。" : "已更新本地教师口令。");
    }

    public bool VerifyLocalPassword(string candidatePassword)
    {
        if (!File.Exists(SecurityFilePath))
        {
            return true;
        }

        if (IsLockedOut)
        {
            return false;
        }

        if (candidatePassword is null)
        {
            RecordFailedAttempt();
            return false;
        }

        try
        {
            var record = JsonSerializer.Deserialize<LocalPasswordRecord>(File.ReadAllText(SecurityFilePath));
            if (record is null ||
                string.IsNullOrWhiteSpace(record.SaltBase64) ||
                string.IsNullOrWhiteSpace(record.HashHex))
            {
                RecordFailedAttempt();
                return false;
            }

            var salt = Convert.FromBase64String(record.SaltBase64);
            var expectedHash = Convert.FromHexString(record.HashHex);
            if (salt.Length == 0 || expectedHash.Length == 0)
            {
                RecordFailedAttempt();
                return false;
            }

            bool matched;
            var shouldUpgradeToPbkdf2 = false;

            if (string.IsNullOrWhiteSpace(record.Algorithm) ||
                string.Equals(record.Algorithm, "SHA256", StringComparison.OrdinalIgnoreCase))
            {
                var legacyActual = ComputeLegacySaltedSha256Bytes(salt, candidatePassword);
                matched = legacyActual.Length == expectedHash.Length &&
                          CryptographicOperations.FixedTimeEquals(legacyActual, expectedHash);
                shouldUpgradeToPbkdf2 = matched;
            }
            else if (string.Equals(record.Algorithm, Pbkdf2AlgorithmId, StringComparison.OrdinalIgnoreCase))
            {
                if (record.Iterations < MinAcceptedPbkdf2Iterations || expectedHash.Length != HashLengthBytes)
                {
                    RecordFailedAttempt();
                    return false;
                }

                var actual = ComputePbkdf2Bytes(salt, candidatePassword, record.Iterations);
                matched = CryptographicOperations.FixedTimeEquals(actual, expectedHash);
            }
            else
            {
                RecordFailedAttempt();
                return false;
            }

            if (!matched)
            {
                RecordFailedAttempt();
                return false;
            }

            ResetLockoutState();
            if (shouldUpgradeToPbkdf2)
            {
                TryUpgradeLegacyRecordQuietly(candidatePassword);
            }

            return true;
        }
        catch
        {
            RecordFailedAttempt();
            return false;
        }
    }

    public bool IsScopeProtected(SecurityProtectScope scope)
    {
        var settings = _settingsService.Current;
        return settings.SecurityAuthProvider != SecurityAuthProvider.Disabled &&
               settings.SecurityProtectScope.HasFlag(scope);
    }

    /// <summary>
    /// 尝试使用 ClassFabric 宿主认证；若未联机或模式为本地密码则返回需要本地验证的标志。
    /// </summary>
    public async Task<(bool Authorized, bool NeedLocalPasswordPrompt, string Message)> TryAuthorizeViaHostAsync(
        SecurityProtectScope scope,
        CancellationToken cancellationToken = default)
    {
        var provider = _settingsService.Current.SecurityAuthProvider;
        if (provider == SecurityAuthProvider.Disabled || !IsScopeProtected(scope))
        {
            return (true, false, "未启用此项认证保护。");
        }

        if (provider is SecurityAuthProvider.HostAuthVerify or SecurityAuthProvider.AutoHostOrLocal &&
            _fabricBus.IsConnected)
        {
            var hostAuth = await _fabricBus.VerifyAuthAsync("user", cancellationToken).ConfigureAwait(false);
            if (hostAuth is not null)
            {
                if (hostAuth.Authorized)
                {
                    return (true, false, "已通过 ClassFabric 教师统一安全认证。");
                }

                if (hostAuth.CredentialsConfigured)
                {
                    return (false, false, "ClassFabric 教师认证未通过或已取消。");
                }
            }

            if (provider == SecurityAuthProvider.HostAuthVerify)
            {
                return (false, false, "ClassFabric 宿主尚未配置教师安全认证凭据或未返回授权。");
            }
        }

        if (provider == SecurityAuthProvider.HostAuthVerify)
        {
            return (false, false, "当前未连接到 ClassFabric，无法执行宿主认证。");
        }

        if (!HasLocalPasswordConfigured())
        {
            return (true, false, "尚未配置本地密码，直接放行。");
        }

        var remaining = RemainingLockout;
        if (remaining > TimeSpan.Zero)
        {
            return (false, false, $"口令尝试次数过多，请等待 {(int)Math.Ceiling(remaining.TotalSeconds)} 秒后重试。");
        }

        return (false, true, "请输入本地教师保护密码以继续。");
    }

    private void RecordFailedAttempt()
    {
        lock (_lockoutSync)
        {
            _failedAttempts++;
            if (_failedAttempts >= LockoutThresholdAttempts)
            {
                var exponent = Math.Min(_failedAttempts - LockoutThresholdAttempts, 5);
                var lockoutSeconds = Math.Min(MaxLockoutSeconds, 15 * (1 << exponent));
                _lockoutUntilUtc = DateTimeOffset.UtcNow.AddSeconds(lockoutSeconds);
            }
        }
    }

    private void ResetLockoutState()
    {
        lock (_lockoutSync)
        {
            _failedAttempts = 0;
            _lockoutUntilUtc = DateTimeOffset.MinValue;
        }
    }

    private void TryUpgradeLegacyRecordQuietly(string plainPassword)
    {
        try
        {
            var upgraded = CreatePbkdf2Record(plainPassword);
            SuiteAtomicFileStore
                .WriteAllTextAtomicAsync(SecurityFilePath, JsonSerializer.Serialize(upgraded))
                .GetAwaiter()
                .GetResult();
        }
        catch
        {
            // 静默升级失败不影响本次已验证通过的会话。
        }
    }

    private static LocalPasswordRecord CreatePbkdf2Record(string plainPassword)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltLengthBytes);
        var hash = ComputePbkdf2Bytes(salt, plainPassword, DefaultPbkdf2Iterations);
        return new LocalPasswordRecord(
            Convert.ToBase64String(salt),
            Convert.ToHexString(hash).ToLowerInvariant(),
            Pbkdf2AlgorithmId,
            DefaultPbkdf2Iterations);
    }

    private static byte[] ComputePbkdf2Bytes(byte[] salt, string password, int iterations)
    {
        var passBytes = Encoding.UTF8.GetBytes(password);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(
                passBytes,
                salt,
                iterations,
                HashAlgorithmName.SHA256,
                HashLengthBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passBytes);
        }
    }

    private static byte[] ComputeLegacySaltedSha256Bytes(byte[] salt, string password)
    {
        var passBytes = Encoding.UTF8.GetBytes(password);
        var combined = new byte[salt.Length + passBytes.Length];
        try
        {
            salt.CopyTo(combined, 0);
            passBytes.CopyTo(combined, salt.Length);
            return SHA256.HashData(combined);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passBytes);
            CryptographicOperations.ZeroMemory(combined);
        }
    }
}
