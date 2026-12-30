using System.Text.Json;

namespace InkGlide.Ppt;

/// <summary>
/// 演示文稿上次放映页码记录存储，用于在再次进入同一课件放映时提示快速续播。
/// </summary>
public sealed class PptPlaybackHistoryStore
{
    private sealed record HistoryEntry(int LastPage, DateTimeOffset UpdatedAt);

    private const int MaxEntries = 120;
    private readonly string _filePath;
    private readonly object _sync = new();
    private Dictionary<string, HistoryEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public PptPlaybackHistoryStore(string dataDirectory)
    {
        _filePath = Path.Combine(dataDirectory, "ppt-playback-history.json");
        Load();
    }

    public int? TryGetLastPage(string presentationName, int totalSlides)
    {
        var key = BuildKey(presentationName, totalSlides);
        if (key is null) return null;

        lock (_sync)
        {
            if (_entries.TryGetValue(key, out var entry) && entry.LastPage > 0 && entry.LastPage <= totalSlides)
            {
                return entry.LastPage;
            }
        }

        return null;
    }

    public void RecordPage(string presentationName, int totalSlides, int currentPosition, bool flushNow = false)
    {
        var key = BuildKey(presentationName, totalSlides);
        if (key is null || currentPosition <= 0 || currentPosition > totalSlides) return;

        lock (_sync)
        {
            _entries[key] = new HistoryEntry(currentPosition, DateTimeOffset.Now);
            if (_entries.Count > MaxEntries)
            {
                var pruned = _entries
                    .OrderByDescending(kv => kv.Value.UpdatedAt)
                    .Take(MaxEntries)
                    .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
                _entries = pruned;
            }

            if (flushNow)
            {
                SaveLocked();
            }
        }
    }

    public void Save()
    {
        lock (_sync)
        {
            SaveLocked();
        }
    }

    private static string? BuildKey(string presentationName, int totalSlides)
    {
        var trimmed = presentationName?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || totalSlides <= 1) return null;
        return $"{trimmed}|{totalSlides}";
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return;
            var json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, HistoryEntry>>(json);
            if (loaded is not null)
            {
                _entries = new Dictionary<string, HistoryEntry>(loaded, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            // 历史文件损坏时自动从空表重建，不阻断启动。
        }
    }

    private void SaveLocked()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(_entries);
            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _filePath, overwrite: true);
        }
        catch
        {
            // 忽略磁盘受限时的历史写入失败。
        }
    }
}
