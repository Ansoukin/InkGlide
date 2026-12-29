using System.Text;
using System.Text.Json;
using ClassIsland.Suite.Protocol.Storage;
using InkGlide.Core.Paths;
using InkGlide.Core.Services;
using InkGlide.FRandom.Models;

namespace InkGlide.FRandom.Services;

/// <summary>
/// FRandom 统一数据持久化服务：管理多班级名册（与 rosters/default.txt 双向同步）、
/// 奖池、历史统计、播报文案库、批量头像绑定与受控编排方案。
/// </summary>
public sealed class FRandomStoreService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] SupportedImageExts = [".png", ".jpg", ".jpeg", ".webp", ".bmp"];

    private readonly InkGlidePathResolver _paths;
    private readonly InkGlideSettingsService _settingsService;

    public string RostersJsonPath => Path.Combine(_paths.RostersDirectory, "rosters.json");
    public string PoolsJsonPath => Path.Combine(_paths.LotteriesDirectory, "pools.json");
    public string HistoryJsonPath => Path.Combine(_paths.FRandomDirectory, "history", "history.json");
    public string TextLibraryJsonPath => Path.Combine(_paths.FRandomDirectory, "text-libraries", "default.json");
    public string OrchestrationJsonPath => Path.Combine(_paths.FRandomDirectory, "orchestration", "profiles.json");

    public List<ClassRoster> Rosters { get; private set; } = [];
    public List<LotteryPool> Pools { get; private set; } = [];
    public List<DrawHistoryEntry> History { get; private set; } = [];
    public AnnouncementTextLibrary TextLibrary { get; private set; } = new();
    public List<OrchestrationProfile> OrchestrationProfiles { get; private set; } = [];

    public event Action? DataChanged;

    public FRandomStoreService(InkGlidePathResolver paths, InkGlideSettingsService settingsService)
    {
        _paths = paths;
        _settingsService = settingsService;
    }

    public async Task LoadAllAsync(CancellationToken cancellationToken = default)
    {
        _paths.EnsureDirectories();
        Directory.CreateDirectory(Path.GetDirectoryName(HistoryJsonPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(TextLibraryJsonPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(OrchestrationJsonPath)!);

        Rosters = await ReadJsonOrDefaultAsync<List<ClassRoster>>(RostersJsonPath, cancellationToken)
            .ConfigureAwait(false) ?? [];
        await SyncDefaultRosterFromPlainTextAsync(cancellationToken).ConfigureAwait(false);

        Pools = await ReadJsonOrDefaultAsync<List<LotteryPool>>(PoolsJsonPath, cancellationToken)
            .ConfigureAwait(false) ?? [];
        if (Pools.Count == 0)
        {
            Pools.Add(CreateDefaultPool());
            await SavePoolsAsync(cancellationToken).ConfigureAwait(false);
        }

        History = await ReadJsonOrDefaultAsync<List<DrawHistoryEntry>>(HistoryJsonPath, cancellationToken)
            .ConfigureAwait(false) ?? [];
        PruneExpiredHistory(_settingsService.Current.FRandomHistoryRetentionDays);

        TextLibrary = await ReadJsonOrDefaultAsync<AnnouncementTextLibrary>(TextLibraryJsonPath, cancellationToken)
            .ConfigureAwait(false) ?? new AnnouncementTextLibrary();

        OrchestrationProfiles = await ReadJsonOrDefaultAsync<List<OrchestrationProfile>>(OrchestrationJsonPath, cancellationToken)
            .ConfigureAwait(false) ?? [new OrchestrationProfile()];
    }

    /// <summary>
    /// 与 <c>&lt;DataDir&gt;\rosters\default.txt</c> 保持双向兼容同步（确保宿主中央控制页改名立即生效）。
    /// </summary>
    public async Task SyncDefaultRosterFromPlainTextAsync(CancellationToken cancellationToken = default)
    {
        var defaultRoster = Rosters.FirstOrDefault(r => string.Equals(r.RosterId, "default", StringComparison.OrdinalIgnoreCase));
        if (defaultRoster is null)
        {
            defaultRoster = new ClassRoster { RosterId = "default", Name = "默认班级" };
            Rosters.Insert(0, defaultRoster);
        }

        var rawText = await _settingsService.ReadDefaultRosterTextAsync(cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(rawText))
        {
            var parsed = ParseTabularOrPlainTextStudents(rawText);
            if (parsed.Count > 0)
            {
                var existingByName = defaultRoster.Students
                    .GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                var merged = new List<StudentRecord>(parsed.Count);
                foreach (var incoming in parsed)
                {
                    if (existingByName.TryGetValue(incoming.Name, out var old))
                    {
                        merged.Add(new StudentRecord
                        {
                            Id = string.IsNullOrWhiteSpace(incoming.Id) ? old.Id : incoming.Id,
                            Name = incoming.Name,
                            Gender = string.IsNullOrWhiteSpace(incoming.Gender) ? old.Gender : incoming.Gender,
                            Group = string.IsNullOrWhiteSpace(incoming.Group) ? old.Group : incoming.Group,
                            Weight = old.Weight,
                            IsActive = old.IsActive,
                            AvatarPath = old.AvatarPath,
                            CustomAnnouncement = old.CustomAnnouncement,
                            CustomAudioPath = old.CustomAudioPath
                        });
                    }
                    else
                    {
                        merged.Add(incoming);
                    }
                }

                defaultRoster.Students = merged;
                defaultRoster.UpdatedAtUtc = DateTimeOffset.UtcNow;
            }
        }
        else if (defaultRoster.Students.Count == 0)
        {
            // 初次空名册时提供清晰示例，避免教师打开即面对空白困惑；随时可一键覆盖导入
            defaultRoster.Students =
            [
                new StudentRecord { Id = "01", Name = "林悦", Gender = "女", Group = "第一组" },
                new StudentRecord { Id = "02", Name = "陈晨", Gender = "男", Group = "第一组" },
                new StudentRecord { Id = "03", Name = "周明远", Gender = "男", Group = "第二组" },
                new StudentRecord { Id = "04", Name = "苏婉清", Gender = "女", Group = "第二组" },
                new StudentRecord { Id = "05", Name = "许嘉豪", Gender = "男", Group = "第三组" },
                new StudentRecord { Id = "06", Name = "叶知秋", Gender = "女", Group = "第三组" }
            ];
            await SaveRostersAsync(syncDefaultPlainText: true, cancellationToken).ConfigureAwait(false);
        }
    }

    public ClassRoster GetActiveRoster(string? rosterId = null)
    {
        var targetId = rosterId ?? _settingsService.Current.FRandomDefaultRosterId ?? "default";
        return Rosters.FirstOrDefault(r => string.Equals(r.RosterId, targetId, StringComparison.OrdinalIgnoreCase))
            ?? Rosters.FirstOrDefault()
            ?? new ClassRoster();
    }

    public LotteryPool GetActivePool(string? poolId = null)
    {
        var targetId = poolId ?? _settingsService.Current.FRandomDefaultLotteryId ?? "default";
        return Pools.FirstOrDefault(p => string.Equals(p.PoolId, targetId, StringComparison.OrdinalIgnoreCase))
            ?? Pools.FirstOrDefault()
            ?? CreateDefaultPool();
    }

    public async Task SaveRostersAsync(bool syncDefaultPlainText = true, CancellationToken cancellationToken = default)
    {
        await WriteJsonAtomicAsync(RostersJsonPath, Rosters, cancellationToken).ConfigureAwait(false);
        if (syncDefaultPlainText &&
            Rosters.FirstOrDefault(r => string.Equals(r.RosterId, "default", StringComparison.OrdinalIgnoreCase)) is { } def)
        {
            var plain = string.Join(Environment.NewLine, def.Students.Select(s => s.Name));
            await _settingsService.SaveDefaultRosterTextAsync(plain, cancellationToken).ConfigureAwait(false);
        }

        DataChanged?.Invoke();
    }

    public async Task SavePoolsAsync(CancellationToken cancellationToken = default)
    {
        await WriteJsonAtomicAsync(PoolsJsonPath, Pools, cancellationToken).ConfigureAwait(false);
        DataChanged?.Invoke();
    }

    public async Task AppendHistoryAsync(DrawHistoryEntry entry, CancellationToken cancellationToken = default)
    {
        History.Insert(0, entry);
        PruneExpiredHistory(_settingsService.Current.FRandomHistoryRetentionDays);
        await WriteJsonAtomicAsync(HistoryJsonPath, History, cancellationToken).ConfigureAwait(false);
        DataChanged?.Invoke();
    }

    public async Task ClearHistoryAsync(CancellationToken cancellationToken = default)
    {
        History.Clear();
        await WriteJsonAtomicAsync(HistoryJsonPath, History, cancellationToken).ConfigureAwait(false);
        DataChanged?.Invoke();
    }

    public async Task SaveTextLibraryAsync(CancellationToken cancellationToken = default)
    {
        await WriteJsonAtomicAsync(TextLibraryJsonPath, TextLibrary, cancellationToken).ConfigureAwait(false);
        DataChanged?.Invoke();
    }

    public async Task SaveOrchestrationProfilesAsync(CancellationToken cancellationToken = default)
    {
        await WriteJsonAtomicAsync(OrchestrationJsonPath, OrchestrationProfiles, cancellationToken).ConfigureAwait(false);
        DataChanged?.Invoke();
    }

    /// <summary>
    /// 批量头像导入器：扫描指定文件夹，按「学号」或「姓名」零阻断自动匹配并写入学生头像路径。
    /// </summary>
    public async Task<int> ImportBatchAvatarsAsync(ClassRoster roster, string folderPath, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(folderPath))
        {
            return 0;
        }

        var files = Directory.EnumerateFiles(folderPath)
            .Where(f => SupportedImageExts.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .ToList();

        var avatarStoreDir = Path.Combine(_paths.FRandomDirectory, "avatars", roster.RosterId);
        Directory.CreateDirectory(avatarStoreDir);

        var matched = 0;
        foreach (var student in roster.Students)
        {
            var hit = files.FirstOrDefault(f =>
            {
                var stem = Path.GetFileNameWithoutExtension(f).Trim();
                return (!string.IsNullOrWhiteSpace(student.Id) && stem.Equals(student.Id.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                       stem.Equals(student.Name.Trim(), StringComparison.OrdinalIgnoreCase);
            });

            if (hit is null)
            {
                continue;
            }

            var destFile = Path.Combine(avatarStoreDir, Path.GetFileName(hit));
            File.Copy(hit, destFile, overwrite: true);
            student.AvatarPath = destFile;
            matched++;
        }

        if (matched > 0)
        {
            await SaveRostersAsync(syncDefaultPlainText: false, cancellationToken).ConfigureAwait(false);
        }

        return matched;
    }

    /// <summary>
    /// 解析多行文本、CSV 或 Tab 分隔学生名册（温和自动补齐学号，绝不弹窗阻断）。
    /// 支持列格式：「姓名」或「学号,姓名[,性别][,小组]」。
    /// </summary>
    public static List<StudentRecord> ParseTabularOrPlainTextStudents(string rawText)
    {
        var result = new List<StudentRecord>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var autoSeq = 1;

        var lines = rawText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
            {
                continue;
            }

            var cols = line.Split([',', '，', '\t', ';', '；'], StringSplitOptions.TrimEntries);
            if (cols.Length == 1)
            {
                // 也允许用空格拆分「学号 姓名」
                var spaceCols = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                cols = spaceCols.Length is >= 2 and <= 4 && spaceCols[0].All(char.IsDigit)
                    ? spaceCols
                    : [line];
            }

            // 自动跳过常见表头行
            if (cols.Any(c => c is "姓名" or "Name" or "学号" or "StudentId"))
            {
                continue;
            }

            string id;
            string name;
            var gender = string.Empty;
            var group = string.Empty;

            if (cols.Length == 1)
            {
                id = autoSeq.ToString("D2");
                name = cols[0];
            }
            else if (cols[0].All(char.IsDigit))
            {
                id = cols[0];
                name = cols[1];
                if (cols.Length >= 3) gender = cols[2];
                if (cols.Length >= 4) group = cols[3];
            }
            else
            {
                id = autoSeq.ToString("D2");
                name = cols[0];
                if (cols.Length >= 2) gender = cols[1];
                if (cols.Length >= 3) group = cols[2];
            }

            name = name.Trim();
            if (string.IsNullOrWhiteSpace(name) || !seenNames.Add(name))
            {
                continue;
            }

            autoSeq++;
            result.Add(new StudentRecord
            {
                Id = id,
                Name = name,
                Gender = gender,
                Group = group
            });
        }

        return result;
    }

    /// <summary>
    /// 导出当前历史记录为 UTF-8 BOM CSV 报表（Excel 直接双击打开无乱码）。
    /// </summary>
    public async Task ExportHistoryCsvAsync(string destinationPath, CancellationToken cancellationToken = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("时间,模式,来源,学科,算法,是否编排,抽中结果,可验证证明摘要");
        foreach (var h in History)
        {
            var names = string.Join(" / ", h.Items.Select(i => i.DisplayName));
            var digest = h.VerifiableProof?.ResultDigestSha256 ?? (h.IsOrchestrated ? "编排批次(无公平证明)" : "-");
            sb.AppendLine(string.Join(",",
                EscapeCsv(h.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")),
                EscapeCsv(h.Mode.ToString()),
                EscapeCsv(h.SourceName),
                EscapeCsv(h.SubjectName ?? "-"),
                EscapeCsv(h.AlgorithmLabel),
                h.IsOrchestrated ? "是" : "否",
                EscapeCsv(names),
                EscapeCsv(digest)));
        }

        await File.WriteAllTextAsync(destinationPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task ExportRosterCsvAsync(ClassRoster roster, string destinationPath, CancellationToken cancellationToken = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("学号,姓名,性别,小组,权重,启用");
        foreach (var s in roster.Students)
        {
            sb.AppendLine(string.Join(",",
                EscapeCsv(s.Id),
                EscapeCsv(s.Name),
                EscapeCsv(s.Gender),
                EscapeCsv(s.Group),
                s.Weight.ToString("0.##"),
                s.IsActive ? "是" : "否"));
        }

        await File.WriteAllTextAsync(destinationPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), cancellationToken)
            .ConfigureAwait(false);
    }

    private void PruneExpiredHistory(int retentionDays)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-Math.Clamp(retentionDays, 30, 3650));
        History.RemoveAll(h => h.TimestampUtc < cutoff);
    }

    private static LotteryPool CreateDefaultPool() => new()
    {
        PoolId = "default",
        Name = "课堂激励奖池",
        Prizes =
        [
            new LotteryPrize { Name = "免一次小测作业卡", TierLabel = "特等奖", Weight = 1.0, TotalStock = 2, RemainingStock = 2 },
            new LotteryPrize { Name = "课堂加分 +3 分", TierLabel = "一等奖", Weight = 3.0, TotalStock = 5, RemainingStock = 5 },
            new LotteryPrize { Name = "优先挑选座位体验券", TierLabel = "二等奖", Weight = 4.0, TotalStock = 6, RemainingStock = 6 },
            new LotteryPrize { Name = "表扬信与掌声鼓励", TierLabel = "鼓励奖", Weight = 8.0, TotalStock = 20, RemainingStock = 20 }
        ]
    };

    private static string EscapeCsv(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }

    private static async Task<T?> ReadJsonOrDefaultAsync<T>(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return default;
        }

        try
        {
            var raw = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<T>(raw, JsonOpts);
        }
        catch
        {
            return default;
        }
    }

    private static async Task WriteJsonAtomicAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(value, JsonOpts);
        await SuiteAtomicFileStore.WriteAllTextAtomicAsync(path, json, cancellationToken).ConfigureAwait(false);
    }
}
