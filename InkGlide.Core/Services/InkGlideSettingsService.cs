using System.Text.Json;
using System.Text.Json.Nodes;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Protocol.Storage;
using InkGlide.Core.Models;
using InkGlide.Core.Paths;

namespace InkGlide.Core.Services;

/// <summary>
/// InkGlide 单向真相源配置服务，基于 ClassIsland.Suite.Protocol.Storage.SuiteSettingsFileStore
/// 持有跨进程排他锁（.suite-config.lock）与乐观版本号（_revision）原子落盘。
/// </summary>
public sealed class InkGlideSettingsService
{
    public const string DefaultRosterSettingKey = "frandom.defaultRosterNames";

    private static readonly IReadOnlyDictionary<string, string> StorageTargets =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DefaultRosterSettingKey] = "roster:default"
        };

    private readonly InkGlidePathResolver _paths;
    private readonly SuiteSettingsFileStore _fileStore;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private InkGlideSettings _current = new();
    private long _revision;

    public InkGlideSettings Current => _current;
    public long Revision => _revision;

    public event Action<InkGlideSettings, IReadOnlyCollection<string>>? SettingsChanged;

    public InkGlideSettingsService(InkGlidePathResolver paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _fileStore = new SuiteSettingsFileStore(paths.DataDirectory);
        _current.Normalize(paths.DefaultBoardsDirectory);
    }

    /// <summary>
    /// 从磁盘加载最新配置快照，首次运行自动补齐规范默认值。
    /// </summary>
    public async Task<InkGlideSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _paths.EnsureDirectories();
            var snapshot = await _fileStore.ReadSnapshotAsync(StorageTargets, cancellationToken).ConfigureAwait(false);
            _revision = snapshot.Revision;
            _current = MaterializeFromFlatValues(snapshot.Values);
            _current.Normalize(_paths.DefaultBoardsDirectory);
            return _current;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 将当前完整配置原子落盘并递增修订号。
    /// </summary>
    public async Task<long> SaveAsync(
        InkGlideSettings? updated = null,
        IReadOnlyCollection<string>? changedKeys = null,
        CancellationToken cancellationToken = default)
    {
        InkGlideSettings snapshotModel;
        IReadOnlyCollection<string> keysToNotify;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (updated is not null)
            {
                _current = updated;
            }

            _current.Normalize(_paths.DefaultBoardsDirectory);
            var flat = FlattenToElements(_current);
            var response = await _fileStore.ApplyPatchAsync(
                new SuiteConfigPatchRequest(BaseRevision: 0, Patch: flat),
                StorageTargets,
                cancellationToken).ConfigureAwait(false);
            _revision = response.NewRevision;
            snapshotModel = _current;
            keysToNotify = changedKeys ?? response.UpdatedKeys;
        }
        finally
        {
            _gate.Release();
        }

        SettingsChanged?.Invoke(snapshotModel, keysToNotify);
        return _revision;
    }

    /// <summary>
    /// 供 Fabric Bus <c>config.getSnapshot</c> 反向 RPC 读取当前扁平配置与默认名册。
    /// </summary>
    public async Task<SuiteConfigSnapshot> GetSuiteSnapshotAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var values = FlattenToElements(_current);
            var rosterText = File.Exists(_paths.DefaultRosterFilePath)
                ? await File.ReadAllTextAsync(_paths.DefaultRosterFilePath, cancellationToken).ConfigureAwait(false)
                : string.Empty;
            values[DefaultRosterSettingKey] = JsonSerializer.SerializeToElement(rosterText);
            return new SuiteConfigSnapshot(_revision, values);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 供 Fabric Bus <c>config.patch</c> 反向 RPC 执行内存热生效与原子落盘。
    /// </summary>
    public async Task<SuiteConfigPatchResponse> ApplySuitePatchAsync(
        SuiteConfigPatchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        SuiteConfigPatchResponse response;
        InkGlideSettings snapshotModel;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            response = await _fileStore.ApplyPatchAsync(request, StorageTargets, cancellationToken).ConfigureAwait(false);
            _revision = response.NewRevision;

            var merged = await _fileStore.ReadSnapshotAsync(StorageTargets, cancellationToken).ConfigureAwait(false);
            _current = MaterializeFromFlatValues(merged.Values);
            _current.Normalize(_paths.DefaultBoardsDirectory);
            snapshotModel = _current;
        }
        finally
        {
            _gate.Release();
        }

        SettingsChanged?.Invoke(snapshotModel, response.UpdatedKeys);
        return response;
    }

    /// <summary>
    /// 读取默认班级名册纯文本（<c>&lt;DataDir&gt;\rosters\default.txt</c>）。
    /// </summary>
    public async Task<string> ReadDefaultRosterTextAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_paths.DefaultRosterFilePath))
        {
            return string.Empty;
        }

        return await File.ReadAllTextAsync(_paths.DefaultRosterFilePath, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 通过统一文件锁原子写入默认班级名册纯文本。
    /// </summary>
    public async Task SaveDefaultRosterTextAsync(string text, CancellationToken cancellationToken = default)
    {
        var patch = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            [DefaultRosterSettingKey] = JsonSerializer.SerializeToElement(text ?? string.Empty)
        };
        await ApplySuitePatchAsync(new SuiteConfigPatchRequest(BaseRevision: 0, Patch: patch), cancellationToken)
            .ConfigureAwait(false);
    }

    private static InkGlideSettings MaterializeFromFlatValues(IReadOnlyDictionary<string, JsonElement> values)
    {
        if (values.Count == 0)
        {
            return new InkGlideSettings();
        }

        var obj = new JsonObject();
        foreach (var (key, element) in values)
        {
            if (string.Equals(key, DefaultRosterSettingKey, StringComparison.Ordinal))
            {
                continue;
            }

            obj[key] = JsonNode.Parse(element.GetRawText());
        }

        try
        {
            return JsonSerializer.Deserialize<InkGlideSettings>(
                       obj.ToJsonString(),
                       InkGlideSettings.SerializerOptions)
                   ?? new InkGlideSettings();
        }
        catch (JsonException)
        {
            return new InkGlideSettings();
        }
    }

    private static Dictionary<string, JsonElement> FlattenToElements(InkGlideSettings model)
    {
        var raw = JsonSerializer.Serialize(model, InkGlideSettings.SerializerOptions);
        using var doc = JsonDocument.Parse(raw);
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in doc.RootElement.EnumerateObject())
        {
            result[property.Name] = property.Value.Clone();
        }

        return result;
    }
}
