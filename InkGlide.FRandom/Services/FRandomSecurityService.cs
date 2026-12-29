using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClassIsland.Suite.Protocol.Storage;
using InkGlide.Core.Models;
using InkGlide.Core.Paths;
using InkGlide.Core.Services;

namespace InkGlide.FRandom.Services;

/// <summary>
/// 统一安全保护服务：支持本地加盐哈希教师口令与联机委托 ClassFabric <c>host.auth.verify</c> 认证。
/// </summary>
public sealed class FRandomSecurityService
{
    private sealed record LocalPasswordRecord(string SaltBase64, string HashHex);

    private readonly InkGlidePathResolver _paths;
    private readonly InkGlideSettingsService _settingsService;
    private readonly InkGlideFabricBusService _fabricBus;

    private string SecurityFilePath => Path.Combine(_paths.FRandomDirectory, "security.json");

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
            return;
        }

        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = ComputeSaltedHash(salt, plainPassword);
        var record = new LocalPasswordRecord(Convert.ToBase64String(salt), hash);
        await SuiteAtomicFileStore.WriteAllTextAtomicAsync(
            SecurityFilePath,
            JsonSerializer.Serialize(record),
            cancellationToken).ConfigureAwait(false);
    }

    public bool VerifyLocalPassword(string candidatePassword)
    {
        if (!File.Exists(SecurityFilePath))
        {
            return true;
        }

        try
        {
            var record = JsonSerializer.Deserialize<LocalPasswordRecord>(File.ReadAllText(SecurityFilePath));
            if (record is null)
            {
                return true;
            }

            var salt = Convert.FromBase64String(record.SaltBase64);
            var actual = ComputeSaltedHash(salt, candidatePassword);
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(actual),
                Encoding.UTF8.GetBytes(record.HashHex));
        }
        catch
        {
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
        }

        if (provider == SecurityAuthProvider.HostAuthVerify)
        {
            return (false, false, "当前未连接到 ClassFabric，无法执行宿主认证。");
        }

        return HasLocalPasswordConfigured()
            ? (false, true, "请输入本地教师保护密码以继续。")
            : (true, false, "尚未配置本地密码，直接放行。");
    }

    private static string ComputeSaltedHash(byte[] salt, string password)
    {
        var passBytes = Encoding.UTF8.GetBytes(password);
        var combined = new byte[salt.Length + passBytes.Length];
        salt.CopyTo(combined, 0);
        passBytes.CopyTo(combined, salt.Length);
        return Convert.ToHexString(SHA256.HashData(combined)).ToLowerInvariant();
    }
}
