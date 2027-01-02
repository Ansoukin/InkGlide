using System.Security.Cryptography;
using ClassIsland.Suite.Protocol;
using ClassIsland.Suite.Protocol.Client;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Protocol.Storage;
using InkGlide.Core.Paths;
using InkGlide.Core.Suite;
using Microsoft.Extensions.Logging;

namespace InkGlide.Core.Services;

/// <summary>
/// InkGlide 侧 Fabric Bus 协同服务：
/// 负责登记 suites/registry.json、以只读协同角色连接宿主、
/// 处理反向指令与宿主推送事件，并在未联机时保持独立运行。
/// </summary>
public sealed class InkGlideFabricBusService : IAsyncDisposable
{
    private static readonly HashSet<string> RegisteredCapabilityIds =
        InkGlideCapabilitiesCatalog.BuildCapabilities()
            .Select(c => c.Id)
            .ToHashSet(StringComparer.Ordinal);

    private readonly InkGlidePathResolver _paths;
    private readonly InkGlideSettingsService _settingsService;
    private readonly ILogger<InkGlideFabricBusService> _logger;
    private readonly SuiteRegistryStore _registryStore = new();
    private readonly List<Func<IReadOnlyList<SuiteWindowState>>> _windowProviders = [];
    private readonly object _lifecycleSync = new();

    private SuiteBusClient? _client;
    private bool _started;
    private SuiteClientConnectionState? _lastLoggedState;
    private string _currentMode = "Mouse";
    private bool _pptSlideshowActive;
    private bool _frandomOpen;

    public SuiteClientConnectionState ConnectionState => _client?.State ?? SuiteClientConnectionState.StandaloneIdle;
    public bool IsConnected => ConnectionState == SuiteClientConnectionState.Synchronized;
    public SuiteHelloResponse? LatestHostSnapshot => _client?.LatestHostSnapshot;
    public SuiteIslandBoundsSnapshot? LatestIslandBounds { get; private set; }
    public SuiteAppearanceSnapshot? LatestHostAppearance { get; private set; }
    public SuiteLessonsSnapshot? LatestLessons { get; private set; }
    public string EndpointDisplayName => SuiteProtocolConstants.GetWindowsPipeName();
    public bool HasUIAccess { get; }

    public event Action<SuiteClientConnectionState>? ConnectionStateChanged;
    public event Action<SuiteHelloResponse>? HostSynchronized;
    public event Action<SuiteAppearanceSnapshot>? HostAppearanceChanged;
    public event Action<SuiteIslandBoundsSnapshot>? IslandBoundsChanged;
    public event Action<SuiteZOrderBatchDirective>? ZOrderBatchReceived;
    public event Action<SuiteLessonsSnapshot>? LessonsStateChanged;
    public event Func<SuiteActionInvokeRequest, CancellationToken, ValueTask<SuiteActionInvokeResponse>>? ActionRequested;
    public event Func<SuiteLifecyclePrepareRequest, CancellationToken, ValueTask<SuiteLifecyclePrepareResponse>>? PrepareLifecycleRequested;

    public InkGlideFabricBusService(
        InkGlidePathResolver paths,
        InkGlideSettingsService settingsService,
        ILogger<InkGlideFabricBusService> logger,
        bool hasUIAccess = false)
    {
        _paths = paths;
        _settingsService = settingsService;
        _logger = logger;
        HasUIAccess = hasUIAccess;
    }

    public void RegisterActiveWindowsProvider(Func<IReadOnlyList<SuiteWindowState>> provider)
    {
        _windowProviders.Add(provider);
    }

    /// <summary>
    /// 在联动开启时登记套件注册表并启动 Fabric Bus 后台长连循环。
    /// </summary>
    public async Task InitializeAndStartAsync(CancellationToken cancellationToken = default)
    {
        if (!_settingsService.Current.FabricBusEnabled)
        {
            _logger.LogInformation("ClassFabric 联动已关闭，当前独立运行。");
            return;
        }

        await RegisterSuiteEntryAsync(cancellationToken).ConfigureAwait(false);
        EnsureStarted();
    }

    /// <summary>
    /// 供 OOBE 协同页执行一次快速非阻塞在线探测（最长等待 900ms）。
    /// </summary>
    public async Task<SuiteHelloResponse?> ProbeHostOnceAsync(CancellationToken cancellationToken = default)
    {
        if (LatestHostSnapshot is { } existing && IsConnected)
        {
            return existing;
        }

        await using var probe = CreateClient();
        try
        {
            var response = await probe.ConnectOnceAsync(TimeSpan.FromMilliseconds(900), cancellationToken)
                .ConfigureAwait(false);
            LatestHostAppearance = response.Appearance;
            LatestIslandBounds = response.Island;
            LatestLessons = response.Lessons;
            return response;
        }
        catch
        {
            return null;
        }
    }

    public void EnsureStarted()
    {
        SuiteBusClient clientToStart;
        lock (_lifecycleSync)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            clientToStart = CreateClient();
            _client = clientToStart;
        }

        clientToStart.StateChanged += state =>
        {
            if (_lastLoggedState != state)
            {
                var prev = _lastLoggedState;
                _lastLoggedState = state;
                if (state == SuiteClientConnectionState.StandaloneIdle)
                {
                    _logger.LogInformation(prev == SuiteClientConnectionState.Synchronized
                        ? "与 ClassFabric 断开连接，已切回独立运行，后台将继续等待重连。"
                        : "未检测到运行中的 ClassFabric，当前独立运行，后台每 30 秒自动探测一次。");
                }
                else if (state == SuiteClientConnectionState.Synchronized)
                {
                    _logger.LogInformation("已连接并同步 ClassFabric。");
                }
                else if (state == SuiteClientConnectionState.Connecting && prev is null)
                {
                    _logger.LogInformation("正在检测本机 ClassFabric 运行状态...");
                }
                else
                {
                    _logger.LogDebug("ClassFabric 联机状态更新：{State}", state);
                }
            }

            ConnectionStateChanged?.Invoke(state);
        };
        clientToStart.Synchronized += snapshot =>
        {
            LatestHostAppearance = snapshot.Appearance;
            LatestIslandBounds = snapshot.Island;
            LatestLessons = snapshot.Lessons;
            HostSynchronized?.Invoke(snapshot);
        };
        clientToStart.AppearanceChanged += appearance =>
        {
            LatestHostAppearance = appearance;
            HostAppearanceChanged?.Invoke(appearance);
        };
        clientToStart.IslandBoundsChanged += bounds =>
        {
            LatestIslandBounds = bounds;
            IslandBoundsChanged?.Invoke(bounds);
        };
        clientToStart.ZOrderBatchReceived += directive => ZOrderBatchReceived?.Invoke(directive);
        clientToStart.LessonsStateChanged += lessons =>
        {
            LatestLessons = lessons;
            LessonsStateChanged?.Invoke(lessons);
        };

        clientToStart.ConfigSnapshotHandler = HandleConfigSnapshotAsync;
        clientToStart.ConfigPatchHandler = HandleConfigPatchAsync;
        clientToStart.ActionInvokeHandler = HandleActionInvokeAsync;
        clientToStart.BackupPrepareHandler = HandleBackupPrepareAsync;
        clientToStart.PrepareUpdateHandler = HandleLifecyclePrepareAsync;
        clientToStart.PrepareRestoreHandler = HandleLifecyclePrepareAsync;

        clientToStart.Start();
    }

    public async Task SetEnabledAsync(bool enabled)
    {
        if (enabled)
        {
            await RegisterSuiteEntryAsync(CancellationToken.None).ConfigureAwait(false);
            EnsureStarted();
            return;
        }

        SuiteBusClient? existing;
        lock (_lifecycleSync)
        {
            existing = _client;
            _client = null;
            _started = false;
            _lastLoggedState = null;
            LatestHostAppearance = null;
            LatestIslandBounds = null;
            LatestLessons = null;
        }

        if (existing is not null)
        {
            await existing.DisposeAsync().ConfigureAwait(false);
            ConnectionStateChanged?.Invoke(SuiteClientConnectionState.StandaloneIdle);
        }
    }

    public Task<SuiteZOrderPlacementResult?> RegisterWindowAsync(
        SuiteZOrderRegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected)
        {
            return Task.FromResult<SuiteZOrderPlacementResult?>(null);
        }

        return _client.RegisterWindowAsync(request, cancellationToken);
    }

    public Task<SuiteZOrderPlacementResult?> UpdateWindowAsync(
        SuiteZOrderUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected)
        {
            return Task.FromResult<SuiteZOrderPlacementResult?>(null);
        }

        return _client.UpdateWindowAsync(request, cancellationToken);
    }

    public async Task UnregisterWindowAsync(string windowId, CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected)
        {
            return;
        }

        try
        {
            await _client.UnregisterWindowAsync(windowId, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // 离线或关闭期忽略注销失败。
        }
    }

    public async Task ReportRuntimeStatesAsync(
        string? mode = null,
        bool? pptSlideshowActive = null,
        bool? frandomOpen = null,
        CancellationToken cancellationToken = default)
    {
        if (mode is not null) _currentMode = mode;
        if (pptSlideshowActive is { } ppt) _pptSlideshowActive = ppt;
        if (frandomOpen is { } fr) _frandomOpen = fr;

        if (_client is null || !IsConnected)
        {
            return;
        }

        try
        {
            await _client.ReportAutomationStateAsync(BuildCurrentStatesNullable(), cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            // 状态上报失败不影响主流程。
        }
    }

    public async Task EmitEventAsync(
        string eventId,
        string? payloadJson = null,
        CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected)
        {
            return;
        }

        try
        {
            await _client.EmitAutomationEventAsync(eventId, payloadJson, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // 离线时静默忽略。
        }
    }

    public async Task<SuiteHostAppInfoSnapshot?> GetHostAppInfoAsync(CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected)
        {
            return null;
        }

        try
        {
            return await _client.GetHostAppInfoAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public async Task<SuiteNotifyResponse?> NotifyHostAsync(
        string title,
        string? message = null,
        int durationMs = 4000,
        CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected)
        {
            return null;
        }

        try
        {
            return await _client.NotifyHostAsync(
                new SuiteNotifyRequest(title, message, durationMs),
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public async Task<SuiteSpeechSpeakResponse?> SpeakAsync(
        string text,
        bool clearQueueFirst = false,
        CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected || string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return await _client.SpeakAsync(
                new SuiteSpeechSpeakRequest(text, clearQueueFirst),
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public async Task ClearSpeechQueueAsync(CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected)
        {
            return;
        }

        try
        {
            await _client.ClearSpeechQueueAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // 忽略离线清理失败。
        }
    }

    public async Task<IReadOnlyList<SuiteSubjectInfo>?> GetSubjectsAsync(CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected)
        {
            return null;
        }

        try
        {
            return await _client.GetSubjectsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public async Task<SuiteExactTimeSnapshot?> GetExactTimeAsync(CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected)
        {
            return null;
        }

        try
        {
            return await _client.GetExactTimeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public async Task<SuiteAuthVerifyResponse?> VerifyAuthAsync(
        string level = "user",
        CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected)
        {
            return null;
        }

        try
        {
            return await _client.VerifyAuthAsync(level, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public async Task<SuiteForegroundWindowSnapshot?> GetForegroundWindowAsync(
        CancellationToken cancellationToken = default)
    {
        if (_client is null || !IsConnected)
        {
            return null;
        }

        try
        {
            return await _client.GetForegroundWindowAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private async Task RegisterSuiteEntryAsync(CancellationToken cancellationToken)
    {
        try
        {
            var caps = InkGlideCapabilitiesCatalog.BuildCapabilities().Select(c => c.Id).ToArray();
            var entry = new SuiteRegistryEntry(
                AppId: InkGlideCapabilitiesCatalog.AppId,
                DisplayName: InkGlideCapabilitiesCatalog.DisplayName,
                Version: InkGlideCapabilitiesCatalog.AppVersion,
                InstallDir: _paths.AppBaseDirectory,
                ExecutablePath: _paths.ExecutablePath,
                UiAccessExecutablePath: null,
                DataDir: _paths.DataDirectory,
                SettingsSchemaPath: File.Exists(_paths.SettingsSchemaPath) ? _paths.SettingsSchemaPath : null,
                InstalledViaAllInOne: false,
                ProvidedCapabilities: caps,
                QuickLaunchArgs: InkGlideCapabilitiesCatalog.QuickLaunchArgs,
                BackupInclude: InkGlideCapabilitiesCatalog.BackupIncludePatterns,
                UpdatedAtUtc: DateTimeOffset.UtcNow,
                IconPath: File.Exists(_paths.AppIconPath) ? _paths.AppIconPath : null);
            await _registryStore.UpsertAsync(entry, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "更新套件注册表失败，将在下次启动重试。");
        }
    }

    private SuiteBusClient CreateClient()
    {
        var schemaHash = ComputeSchemaHash();
        var options = new SuiteClientOptions
        {
            AppId = InkGlideCapabilitiesCatalog.AppId,
            DisplayName = InkGlideCapabilitiesCatalog.DisplayName,
            AppVersion = InkGlideCapabilitiesCatalog.AppVersion,
            DataDirectory = _paths.DataDirectory,
            SettingsSchemaHash = schemaHash,
            HasUIAccess = HasUIAccess,
            Capabilities = InkGlideCapabilitiesCatalog.BuildCapabilities(),
            ActiveWindowsProvider = CollectActiveWindows,
            CurrentStatesProvider = BuildCurrentStates
        };
        return new SuiteBusClient(options);
    }

    private IReadOnlyList<SuiteWindowState> CollectActiveWindows()
    {
        var result = new List<SuiteWindowState>();
        foreach (var provider in _windowProviders)
        {
            try
            {
                result.AddRange(provider());
            }
            catch
            {
                // 跳过已关闭窗口提供者。
            }
        }

        return result;
    }

    private IReadOnlyDictionary<string, string> BuildCurrentStates() =>
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [InkGlideCapabilitiesCatalog.StateMode] = _currentMode,
            [InkGlideCapabilitiesCatalog.StatePptSlideshowActive] = _pptSlideshowActive ? "true" : "false",
            [InkGlideCapabilitiesCatalog.StateFRandomOpen] = _frandomOpen ? "true" : "false"
        };

    private IReadOnlyDictionary<string, string?> BuildCurrentStatesNullable() =>
        new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [InkGlideCapabilitiesCatalog.StateMode] = _currentMode,
            [InkGlideCapabilitiesCatalog.StatePptSlideshowActive] = _pptSlideshowActive ? "true" : "false",
            [InkGlideCapabilitiesCatalog.StateFRandomOpen] = _frandomOpen ? "true" : "false"
        };

    internal async ValueTask<SuiteConfigSnapshot> HandleConfigSnapshotAsync(CancellationToken cancellationToken)
    {
        var settings = _settingsService.Current;
        if (!settings.FabricBusEnabled || !settings.AllowHostConfigControl)
        {
            throw new ClassIsland.Suite.Protocol.Rpc.SuiteRpcException(
                SuiteErrorCodes.UnauthorizedPeer,
                "用户已关闭允许 ClassFabric 读取或集中调整 InkGlide 高频设置。");
        }

        return await _settingsService.GetSuiteSnapshotAsync(cancellationToken).ConfigureAwait(false);
    }

    internal async ValueTask<SuiteConfigPatchResponse> HandleConfigPatchAsync(
        SuiteConfigPatchRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = _settingsService.Current;
        if (!settings.FabricBusEnabled || !settings.AllowHostConfigControl)
        {
            throw new ClassIsland.Suite.Protocol.Rpc.SuiteRpcException(
                SuiteErrorCodes.UnauthorizedPeer,
                "用户已关闭允许 ClassFabric 集中调整 InkGlide 高频设置。");
        }

        if (request.Patch is not null)
        {
            foreach (var key in request.Patch.Keys)
            {
                if (!InkGlideSettingsService.HostControllableSettingKeys.Contains(key))
                {
                    _logger.LogWarning("已拒绝宿主写入非白名单配置键：{Key}", key);
                    throw new ClassIsland.Suite.Protocol.Rpc.SuiteRpcException(
                        SuiteErrorCodes.UnauthorizedPeer,
                        $"配置键 \"{key}\" 不允许通过宿主远程修改。");
                }
            }
        }

        return await _settingsService.ApplySuitePatchAsync(request, cancellationToken).ConfigureAwait(false);
    }

    internal async ValueTask<SuiteActionInvokeResponse> HandleActionInvokeAsync(
        SuiteActionInvokeRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var settings = _settingsService.Current;
        if (!settings.FabricBusEnabled || !settings.AllowHostAutomation)
        {
            return new SuiteActionInvokeResponse(false, Error: "用户已关闭 ClassFabric 自动化调度。");
        }

        if (string.IsNullOrWhiteSpace(request.ActionId) || !RegisteredCapabilityIds.Contains(request.ActionId))
        {
            _logger.LogWarning("已拒绝未知的宿主动作调用：{ActionId}", request.ActionId);
            return new SuiteActionInvokeResponse(false, Error: $"未注册的宿主动作：{request.ActionId}");
        }

        if (ActionRequested is not null)
        {
            return await ActionRequested(request, cancellationToken).ConfigureAwait(false);
        }

        return new SuiteActionInvokeResponse(false, Error: "应用尚未就绪，暂无法执行宿主动作。");
    }

    internal async ValueTask<SuiteBackupPrepareResponse> HandleBackupPrepareAsync(CancellationToken cancellationToken)
    {
        var settings = _settingsService.Current;
        if (!settings.FabricBusEnabled || !settings.BackupIncludeInHostWebDav)
        {
            return new SuiteBackupPrepareResponse(false, []);
        }

        await _settingsService.SaveAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return new SuiteBackupPrepareResponse(true, InkGlideCapabilitiesCatalog.BackupIncludePatterns);
    }

    internal async ValueTask<SuiteLifecyclePrepareResponse> HandleLifecyclePrepareAsync(
        SuiteLifecyclePrepareRequest request,
        CancellationToken cancellationToken)
    {
        if (!_settingsService.Current.FabricBusEnabled)
        {
            return new SuiteLifecyclePrepareResponse(false);
        }

        await _settingsService.SaveAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (PrepareLifecycleRequested is not null)
        {
            return await PrepareLifecycleRequested(request, cancellationToken).ConfigureAwait(false);
        }

        return new SuiteLifecyclePrepareResponse(false);
    }

    private string ComputeSchemaHash()
    {
        try
        {
            if (!File.Exists(_paths.SettingsSchemaPath))
            {
                return string.Empty;
            }

            var bytes = File.ReadAllBytes(_paths.SettingsSchemaPath);
            return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        }
        catch
        {
            return string.Empty;
        }
    }

    public async ValueTask DisposeAsync()
    {
        SuiteBusClient? existing;
        lock (_lifecycleSync)
        {
            existing = _client;
            _client = null;
            _started = false;
            _lastLoggedState = null;
            LatestHostAppearance = null;
            LatestIslandBounds = null;
            LatestLessons = null;
        }

        if (existing is not null)
        {
            await existing.DisposeAsync().ConfigureAwait(false);
        }
    }
}
