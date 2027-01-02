using System.Globalization;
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

    /// <summary>
    /// 允许宿主通过 Fabric Bus 读写的高频设置键白名单。
    /// 排除安全、联动开关、账号、路径、公证地址、编排规则及默认名册明文。
    /// </summary>
    public static IReadOnlySet<string> HostControllableSettingKeys { get; } =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "general.autoStartMode",
            "general.silentBackgroundUpdate",
            "appearance.toolbarMode",
            "appearance.toolbarScale",
            "appearance.foldStyle",
            "appearance.exitButtonLayout",
            "ink.touchReconnectEnabled",
            "ink.palmEraserEnabled",
            "ink.shapeSnapMode",
            "ppt.enabled",
            "ppt.autoEnterPenOnExpand",
            "frandom.linkage.followHostSubject",
            "frandom.randomAlgorithm",
            "frandom.linkage.drawPolicyInBreak",
            "frandom.result.pushToHostIsland",
            "frandom.voice.enabled",
            "frandom.voice.preferHostSpeech",
            "window.zOrderPolicy",
            "performance.canvasFps"
        };

    private static readonly IReadOnlyDictionary<string, string> StorageTargets =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DefaultRosterSettingKey] = "roster:default"
        };

    private readonly InkGlidePathResolver _paths;
    private readonly SuiteSettingsFileStore _fileStore;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private InkGlideSettings _current = new();
    private Dictionary<string, string> _lastPersistedRawValues = new(StringComparer.Ordinal);
    private bool _hasBaselineSnapshot;
    private long _revision;

    public InkGlideSettings Current => _current;
    public long Revision => _revision;
    public IReadOnlyList<string> LastCorruptedKeys { get; private set; } = [];
    public string? LastCorruptBackupPath { get; private set; }

    public event Action<InkGlideSettings, IReadOnlyCollection<string>>? SettingsChanged;

    public InkGlideSettingsService(InkGlidePathResolver paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _fileStore = new SuiteSettingsFileStore(paths.DataDirectory);
        _current.Normalize(paths.DefaultBoardsDirectory);
    }

    /// <summary>
    /// 从磁盘加载最新配置快照，首次运行自动补齐规范默认值；遇到坏键时逐键容错并保留损坏备份。
    /// </summary>
    public async Task<InkGlideSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _paths.EnsureDirectories();
            SuiteConfigSnapshot snapshot;
            try
            {
                snapshot = await _fileStore.ReadSnapshotAsync(StorageTargets, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                LastCorruptBackupPath = TryBackupCorruptFile(_paths.SettingsFilePath);
                LastCorruptedKeys = ["<settings.json>"];
                _revision = 0;
                _current = new InkGlideSettings();
                _current.Normalize(_paths.DefaultBoardsDirectory);
                _lastPersistedRawValues.Clear();
                _hasBaselineSnapshot = false;
                return _current;
            }

            _revision = snapshot.Revision;
            var (materialized, corruptedKeys) = MaterializeFromFlatValues(snapshot.Values);
            LastCorruptedKeys = corruptedKeys;
            if (corruptedKeys.Count > 0)
            {
                LastCorruptBackupPath = TryBackupCorruptFile(_paths.SettingsFilePath);
            }

            _current = materialized;
            _current.Normalize(_paths.DefaultBoardsDirectory);
            if (corruptedKeys.Count > 0)
            {
                _lastPersistedRawValues.Clear();
                _hasBaselineSnapshot = false;
            }
            else
            {
                _lastPersistedRawValues = CaptureRawMap(FlattenToElements(_current));
                _hasBaselineSnapshot = File.Exists(_paths.SettingsFilePath);
            }
            return _current;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 将当前配置变更原子落盘并递增修订号；已有基线时仅提交差异键，降低并发覆写面。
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
            var patchToWrite = BuildPatchPayload(flat, changedKeys);
            if (patchToWrite.Count == 0 && _hasBaselineSnapshot && File.Exists(_paths.SettingsFilePath))
            {
                return _revision;
            }

            var effectivePatch = patchToWrite.Count > 0 ? patchToWrite : flat;
            var response = await _fileStore.ApplyPatchAsync(
                new SuiteConfigPatchRequest(BaseRevision: 0, Patch: effectivePatch),
                StorageTargets,
                cancellationToken).ConfigureAwait(false);
            _revision = response.NewRevision;
            _lastPersistedRawValues = CaptureRawMap(flat);
            _hasBaselineSnapshot = true;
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
    /// 供 Fabric Bus <c>config.getSnapshot</c> 读取白名单内的安全配置快照，剔除名册明文与敏感键。
    /// </summary>
    public async Task<SuiteConfigSnapshot> GetSuiteSnapshotAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var allValues = FlattenToElements(_current);
            var filtered = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var key in HostControllableSettingKeys)
            {
                if (allValues.TryGetValue(key, out var element))
                {
                    filtered[key] = element;
                }
            }

            return new SuiteConfigSnapshot(_revision, filtered);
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
            var (materialized, corruptedKeys) = MaterializeFromFlatValues(merged.Values);
            if (corruptedKeys.Count > 0)
            {
                LastCorruptedKeys = corruptedKeys;
                LastCorruptBackupPath = TryBackupCorruptFile(_paths.SettingsFilePath);
            }

            _current = materialized;
            _current.Normalize(_paths.DefaultBoardsDirectory);
            if (corruptedKeys.Count > 0)
            {
                _lastPersistedRawValues.Clear();
                _hasBaselineSnapshot = false;
            }
            else
            {
                _lastPersistedRawValues = CaptureRawMap(FlattenToElements(_current));
                _hasBaselineSnapshot = true;
            }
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
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_paths.DefaultRosterFilePath))
            {
                return string.Empty;
            }

            return await File.ReadAllTextAsync(_paths.DefaultRosterFilePath, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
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

    private Dictionary<string, JsonElement> BuildPatchPayload(
        Dictionary<string, JsonElement> currentFlat,
        IReadOnlyCollection<string>? explicitChangedKeys)
    {
        if (!_hasBaselineSnapshot || !File.Exists(_paths.SettingsFilePath))
        {
            return currentFlat;
        }

        var diff = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (key, element) in currentFlat)
        {
            var raw = element.GetRawText();
            if (!_lastPersistedRawValues.TryGetValue(key, out var prevRaw) ||
                !string.Equals(prevRaw, raw, StringComparison.Ordinal))
            {
                diff[key] = element;
            }
        }

        if (explicitChangedKeys is not null)
        {
            foreach (var key in explicitChangedKeys)
            {
                if (currentFlat.TryGetValue(key, out var element))
                {
                    diff[key] = element;
                }
            }
        }

        return diff;
    }

    private static (InkGlideSettings Model, List<string> CorruptedKeys) MaterializeFromFlatValues(
        IReadOnlyDictionary<string, JsonElement> values)
    {
        var corrupted = new List<string>();
        if (values.Count == 0)
        {
            return (new InkGlideSettings(), corrupted);
        }

        var obj = new JsonObject();
        foreach (var (key, element) in values)
        {
            if (string.Equals(key, DefaultRosterSettingKey, StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                obj[key] = JsonNode.Parse(element.GetRawText());
            }
            catch (JsonException)
            {
                corrupted.Add(key);
            }
        }

        try
        {
            var model = JsonSerializer.Deserialize<InkGlideSettings>(
                            obj.ToJsonString(),
                            InkGlideSettings.SerializerOptions)
                        ?? new InkGlideSettings();
            return (model, corrupted);
        }
        catch (JsonException)
        {
            // 整体反序列化失败时逐键校验，仅剔除损坏键，保留其余有效用户配置。
            var validObj = new JsonObject();
            foreach (var (key, element) in values)
            {
                if (string.Equals(key, DefaultRosterSettingKey, StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    var probe = new JsonObject
                    {
                        [key] = JsonNode.Parse(element.GetRawText())
                    };
                    _ = JsonSerializer.Deserialize<InkGlideSettings>(
                        probe.ToJsonString(),
                        InkGlideSettings.SerializerOptions);
                    validObj[key] = JsonNode.Parse(element.GetRawText());
                }
                catch (JsonException)
                {
                    if (!corrupted.Contains(key, StringComparer.Ordinal))
                    {
                        corrupted.Add(key);
                    }
                }
            }

            try
            {
                var recovered = JsonSerializer.Deserialize<InkGlideSettings>(
                                    validObj.ToJsonString(),
                                    InkGlideSettings.SerializerOptions)
                                ?? new InkGlideSettings();
                return (recovered, corrupted);
            }
            catch (JsonException)
            {
                return (new InkGlideSettings(), corrupted);
            }
        }
    }

    private static Dictionary<string, string> CaptureRawMap(Dictionary<string, JsonElement> flat)
    {
        var raw = new Dictionary<string, string>(flat.Count, StringComparer.Ordinal);
        foreach (var (key, element) in flat)
        {
            raw[key] = element.GetRawText();
        }

        return raw;
    }

    private static string? TryBackupCorruptFile(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return null;
            }

            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            var backupPath = $"{filePath}.corrupt-{stamp}.bak";
            File.Copy(filePath, backupPath, overwrite: true);
            return backupPath;
        }
        catch
        {
            return null;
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
