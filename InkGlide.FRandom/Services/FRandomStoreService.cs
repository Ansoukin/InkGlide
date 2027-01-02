using System.Globalization;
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
    private const long MaxAvatarFileBytes = 20 * 1024 * 1024;
    private const long MaxAudioFileBytes = 50 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] SupportedImageExts = [".png", ".jpg", ".jpeg", ".webp", ".bmp"];
    private static readonly string[] SupportedAudioExts = [".mp3", ".wav", ".wma"];

    public sealed record BatchAvatarMatchPreview(
        StudentRecord Student,
        string SourceFilePath,
        string SourceFileName,
        string MatchReason,
        bool Selected = true);

    private readonly InkGlidePathResolver _paths;
    private readonly InkGlideSettingsService _settingsService;
    private readonly List<string> _corruptBackupPaths = [];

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
    public IReadOnlyList<string> LastCorruptBackupPaths => _corruptBackupPaths;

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
        _corruptBackupPaths.Clear();

        var rostersRead = await ReadJsonSafeAsync<List<ClassRoster>>(RostersJsonPath, cancellationToken)
            .ConfigureAwait(false);
        Rosters = rostersRead.Value ?? [];
        await SyncDefaultRosterFromPlainTextAsync(
            cancellationToken,
            allowPersistSampleIfEmpty: !rostersRead.HadIoFailure).ConfigureAwait(false);

        var poolsRead = await ReadJsonSafeAsync<List<LotteryPool>>(PoolsJsonPath, cancellationToken)
            .ConfigureAwait(false);
        Pools = poolsRead.Value ?? [];
        if (Pools.Count == 0)
        {
            Pools.Add(CreateDefaultPool());
            if (!poolsRead.HadIoFailure)
            {
                await SavePoolsAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        var historyRead = await ReadJsonSafeAsync<List<DrawHistoryEntry>>(HistoryJsonPath, cancellationToken)
            .ConfigureAwait(false);
        History = historyRead.Value ?? [];
        PruneExpiredHistory(_settingsService.Current.FRandomHistoryRetentionDays);

        var textLibRead = await ReadJsonSafeAsync<AnnouncementTextLibrary>(TextLibraryJsonPath, cancellationToken)
            .ConfigureAwait(false);
        TextLibrary = textLibRead.Value ?? new AnnouncementTextLibrary();

        var orchRead = await ReadJsonSafeAsync<List<OrchestrationProfile>>(OrchestrationJsonPath, cancellationToken)
            .ConfigureAwait(false);
        OrchestrationProfiles = orchRead.Value ?? [new OrchestrationProfile()];
    }

    /// <summary>
    /// 与 <c>&lt;DataDir&gt;\rosters\default.txt</c> 保持双向兼容同步（确保宿主中央控制页改名立即生效）。
    /// </summary>
    public async Task SyncDefaultRosterFromPlainTextAsync(
        CancellationToken cancellationToken = default,
        bool allowPersistSampleIfEmpty = true)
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
            // 初次空名册时提供示例数据，便于首次直接使用。
            defaultRoster.Students =
            [
                new StudentRecord { Id = "01", Name = "林悦", Gender = "女", Group = "第一组" },
                new StudentRecord { Id = "02", Name = "陈晨", Gender = "男", Group = "第一组" },
                new StudentRecord { Id = "03", Name = "周明远", Gender = "男", Group = "第二组" },
                new StudentRecord { Id = "04", Name = "苏婉清", Gender = "女", Group = "第二组" },
                new StudentRecord { Id = "05", Name = "许嘉豪", Gender = "男", Group = "第三组" },
                new StudentRecord { Id = "06", Name = "叶知秋", Gender = "女", Group = "第三组" }
            ];
            if (allowPersistSampleIfEmpty)
            {
                await SaveRostersAsync(syncDefaultPlainText: true, cancellationToken).ConfigureAwait(false);
            }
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
    /// 预览批量头像匹配结果：支持传入文件夹内全部图片或用户多选的图片列表，
    /// 按「精确学号 → 去前导零学号 → 精确姓名 → 包含学号/姓名」分级匹配。
    /// </summary>
    public static List<BatchAvatarMatchPreview> PreviewBatchAvatarMatches(
        ClassRoster roster,
        IReadOnlyList<string> imageFilePaths)
    {
        var validFiles = imageFilePaths
            .Where(f => !string.IsNullOrWhiteSpace(f) &&
                        File.Exists(f) &&
                        SupportedImageExts.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var fileStems = validFiles
            .Select(f => (Path: f, Name: Path.GetFileName(f), Stem: Path.GetFileNameWithoutExtension(f).Trim()))
            .ToList();

        var results = new List<BatchAvatarMatchPreview>();
        foreach (var student in roster.Students)
        {
            var id = student.Id?.Trim() ?? string.Empty;
            var idNoZero = id.TrimStart('0');
            var name = student.Name?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(name)) continue;

            (string Path, string Name, string Stem)? hit = null;
            var reason = string.Empty;

            if (!string.IsNullOrEmpty(id))
            {
                hit = fileStems.FirstOrDefault(x => x.Stem.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (hit.Value.Path is not null) reason = "精确学号";
            }

            if (hit?.Path is null && !string.IsNullOrEmpty(idNoZero))
            {
                hit = fileStems.FirstOrDefault(x => x.Stem.TrimStart('0').Equals(idNoZero, StringComparison.OrdinalIgnoreCase));
                if (hit.Value.Path is not null) reason = "学号匹配";
            }

            if (hit?.Path is null)
            {
                hit = fileStems.FirstOrDefault(x => x.Stem.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (hit.Value.Path is not null) reason = "精确姓名";
            }

            if (hit?.Path is null && name.Length >= 2)
            {
                hit = fileStems.FirstOrDefault(x => x.Stem.Contains(name, StringComparison.OrdinalIgnoreCase));
                if (hit.Value.Path is not null) reason = "文件名含姓名";
            }

            if (hit?.Path is not null)
            {
                results.Add(new BatchAvatarMatchPreview(student, hit.Value.Path, hit.Value.Name, reason, Selected: true));
            }
        }

        return results;
    }

    public static List<string> EnumerateImagesInFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return [];
        }

        return Directory.EnumerateFiles(folderPath)
            .Where(f => SupportedImageExts.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    public async Task<int> ApplyBatchAvatarMatchesAsync(
        ClassRoster roster,
        IReadOnlyList<BatchAvatarMatchPreview> matches,
        CancellationToken cancellationToken = default)
    {
        var avatarStoreDir = ResolveSafeStoreDirectory(Path.Combine(_paths.FRandomDirectory, "avatars"), roster.RosterId);
        Directory.CreateDirectory(avatarStoreDir);

        var applied = 0;
        foreach (var match in matches)
        {
            if (!match.Selected || !File.Exists(match.SourceFilePath)) continue;
            var ext = Path.GetExtension(match.SourceFilePath);
            if (!SupportedImageExts.Contains(ext, StringComparer.OrdinalIgnoreCase)) continue;
            if (new FileInfo(match.SourceFilePath).Length > MaxAvatarFileBytes) continue;

            var safeStem = SanitizeFileStem($"{match.Student.Id}_{match.Student.Name}");
            var destFile = Path.Combine(avatarStoreDir, $"{safeStem}{ext}");
            if (!string.Equals(Path.GetFullPath(match.SourceFilePath), Path.GetFullPath(destFile), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(match.SourceFilePath, destFile, overwrite: true);
            }

            match.Student.AvatarPath = destFile;
            applied++;
        }

        if (applied > 0)
        {
            await SaveRostersAsync(syncDefaultPlainText: false, cancellationToken).ConfigureAwait(false);
        }

        return applied;
    }

    public async Task<string?> SaveStudentAvatarAsync(
        ClassRoster roster,
        StudentRecord student,
        string? sourceImagePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
        {
            student.AvatarPath = null;
            await SaveRostersAsync(syncDefaultPlainText: false, cancellationToken).ConfigureAwait(false);
            return null;
        }

        var ext = Path.GetExtension(sourceImagePath);
        if (!SupportedImageExts.Contains(ext, StringComparer.OrdinalIgnoreCase) ||
            new FileInfo(sourceImagePath).Length > MaxAvatarFileBytes)
        {
            return student.AvatarPath;
        }

        var avatarStoreDir = ResolveSafeStoreDirectory(Path.Combine(_paths.FRandomDirectory, "avatars"), roster.RosterId);
        Directory.CreateDirectory(avatarStoreDir);
        var safeStem = SanitizeFileStem($"{student.Id}_{student.Name}");
        var destFile = Path.Combine(avatarStoreDir, $"{safeStem}{ext}");
        if (!string.Equals(Path.GetFullPath(sourceImagePath), Path.GetFullPath(destFile), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceImagePath, destFile, overwrite: true);
        }

        student.AvatarPath = destFile;
        await SaveRostersAsync(syncDefaultPlainText: false, cancellationToken).ConfigureAwait(false);
        return destFile;
    }

    public async Task<string?> SaveStudentCustomAudioAsync(
        ClassRoster roster,
        StudentRecord student,
        string? sourceAudioPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceAudioPath) || !File.Exists(sourceAudioPath))
        {
            student.CustomAudioPath = null;
            await SaveRostersAsync(syncDefaultPlainText: false, cancellationToken).ConfigureAwait(false);
            return null;
        }

        var ext = Path.GetExtension(sourceAudioPath);
        if (!SupportedAudioExts.Contains(ext, StringComparer.OrdinalIgnoreCase) ||
            new FileInfo(sourceAudioPath).Length > MaxAudioFileBytes)
        {
            return student.CustomAudioPath;
        }

        var audioStoreDir = ResolveSafeStoreDirectory(Path.Combine(_paths.FRandomDirectory, "audio", "students"), roster.RosterId);
        Directory.CreateDirectory(audioStoreDir);
        var safeStem = SanitizeFileStem($"{student.Id}_{student.Name}");
        var destFile = Path.Combine(audioStoreDir, $"{safeStem}{ext}");
        if (!string.Equals(Path.GetFullPath(sourceAudioPath), Path.GetFullPath(destFile), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceAudioPath, destFile, overwrite: true);
        }

        student.CustomAudioPath = destFile;
        await SaveRostersAsync(syncDefaultPlainText: false, cancellationToken).ConfigureAwait(false);
        return destFile;
    }

    /// <summary>
    /// 批量头像导入器：扫描指定文件夹，按「学号」或「姓名」自动匹配并写入学生头像路径。
    /// </summary>
    public async Task<int> ImportBatchAvatarsAsync(ClassRoster roster, string folderPath, CancellationToken cancellationToken = default)
    {
        var files = EnumerateImagesInFolder(folderPath);
        if (files.Count == 0) return 0;
        var matches = PreviewBatchAvatarMatches(roster, files);
        return await ApplyBatchAvatarMatchesAsync(roster, matches, cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportTextLibraryAsync(string destinationPath, CancellationToken cancellationToken = default)
    {
        if (destinationPath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 点名文案模板");
            foreach (var line in TextLibrary.RollCallTemplates) sb.AppendLine(line);
            sb.AppendLine();
            sb.AppendLine("# 抽奖文案模板");
            foreach (var line in TextLibrary.LotteryTemplates) sb.AppendLine(line);
            await File.WriteAllTextAsync(destinationPath, sb.ToString(), new UTF8Encoding(false), cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var json = JsonSerializer.Serialize(TextLibrary, JsonOpts);
        await File.WriteAllTextAsync(destinationPath, json, new UTF8Encoding(false), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<(int RollCallCount, int LotteryCount)> ImportTextLibraryAsync(
        string sourcePath,
        bool replaceExisting,
        CancellationToken cancellationToken = default)
    {
        var raw = await File.ReadAllTextAsync(sourcePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        List<string> incomingRoll = [];
        List<string> incomingLottery = [];

        if (sourcePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var parsed = JsonSerializer.Deserialize<AnnouncementTextLibrary>(raw, JsonOpts);
            if (parsed is not null)
            {
                incomingRoll = parsed.RollCallTemplates.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList();
                incomingLottery = parsed.LotteryTemplates.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList();
            }
        }
        else
        {
            var inLottery = false;
            foreach (var rawLine in raw.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                var line = rawLine.Trim();
                if (string.IsNullOrEmpty(line)) continue;
                if (line.StartsWith('#'))
                {
                    if (line.Contains("抽奖", StringComparison.OrdinalIgnoreCase)) inLottery = true;
                    else if (line.Contains("点名", StringComparison.OrdinalIgnoreCase)) inLottery = false;
                    continue;
                }

                if (inLottery) incomingLottery.Add(line);
                else incomingRoll.Add(line);
            }
        }

        if (replaceExisting)
        {
            if (incomingRoll.Count > 0) TextLibrary.RollCallTemplates = incomingRoll;
            if (incomingLottery.Count > 0) TextLibrary.LotteryTemplates = incomingLottery;
        }
        else
        {
            TextLibrary.RollCallTemplates = TextLibrary.RollCallTemplates
                .Concat(incomingRoll)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            TextLibrary.LotteryTemplates = TextLibrary.LotteryTemplates
                .Concat(incomingLottery)
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        await SaveTextLibraryAsync(cancellationToken).ConfigureAwait(false);
        return (incomingRoll.Count, incomingLottery.Count);
    }

    public async Task ResetTextLibraryToDefaultAsync(CancellationToken cancellationToken = default)
    {
        TextLibrary = new AnnouncementTextLibrary();
        await SaveTextLibraryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string SanitizeFileStem(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        }
        var cleaned = sb.ToString().Trim('_', ' ');
        return string.IsNullOrEmpty(cleaned) ? Guid.NewGuid().ToString("N")[..8] : cleaned;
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
            else if (cols[0].Length > 0 && cols[0].All(char.IsDigit))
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
        sb.AppendLine("时间,模式,来源,学科,算法,抽中结果,校验摘要");
        foreach (var h in History)
        {
            var names = string.Join(" / ", h.Items.Select(i => i.DisplayName));
            var digest = h.VerifiableProof?.ResultDigestSha256 ?? "-";
            var algo = h.IsOrchestrated ? $"{h.AlgorithmLabel}（演示批次）" : h.AlgorithmLabel;
            sb.AppendLine(string.Join(",",
                EscapeCsv(h.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                EscapeCsv(h.Mode.ToString()),
                EscapeCsv(h.SourceName),
                EscapeCsv(h.SubjectName ?? "-"),
                EscapeCsv(algo),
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
                s.Weight.ToString("0.##", CultureInfo.InvariantCulture),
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

    private static string ResolveSafeStoreDirectory(string rootDir, string? segment)
    {
        var safeSegment = SanitizePathSegment(segment);
        var fullRoot = Path.GetFullPath(rootDir);
        var combined = Path.GetFullPath(Path.Combine(fullRoot, safeSegment));
        var rootWithSep = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(fullRoot, "default");
        }

        return combined;
    }

    private static string SanitizePathSegment(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "default";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim())
        {
            if (ch is '/' or '\\' or ':' || invalid.Contains(ch))
            {
                sb.Append('_');
            }
            else
            {
                sb.Append(ch);
            }
        }

        var cleaned = sb.ToString().Replace("..", "_", StringComparison.Ordinal).Trim('.', '_', ' ');
        return string.IsNullOrEmpty(cleaned) ? "default" : cleaned;
    }

    public static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var safe = value;
        var first = safe[0];
        if (first is '=' or '+' or '@' or '\t' or '\r' ||
            (first == '-' && safe.Length > 1))
        {
            safe = "'" + safe;
        }

        if (safe.Contains(',') || safe.Contains('"') || safe.Contains('\n') || safe.Contains('\r'))
        {
            return $"\"{safe.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return safe;
    }

    private readonly record struct JsonReadOutcome<T>(T? Value, bool HadCorruptFile, bool HadIoFailure);

    private async Task<JsonReadOutcome<T>> ReadJsonSafeAsync<T>(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return new JsonReadOutcome<T>(default, false, false);
        }

        try
        {
            var raw = await File.ReadAllTextAsync(path, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            var parsed = JsonSerializer.Deserialize<T>(raw, JsonOpts);
            if (parsed is null)
            {
                BackupCorruptFile(path);
                return new JsonReadOutcome<T>(default, true, false);
            }

            return new JsonReadOutcome<T>(parsed, false, false);
        }
        catch (JsonException)
        {
            BackupCorruptFile(path);
            return new JsonReadOutcome<T>(default, true, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new JsonReadOutcome<T>(default, false, true);
        }
        catch
        {
            BackupCorruptFile(path);
            return new JsonReadOutcome<T>(default, true, false);
        }
    }

    private void BackupCorruptFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return;
            }

            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            var backupPath = $"{path}.corrupt-{stamp}.bak";
            File.Copy(path, backupPath, overwrite: true);
            _corruptBackupPaths.Add(backupPath);
        }
        catch
        {
            // 备份失败时跳过，不中断主加载流程。
        }
    }

    private static async Task WriteJsonAtomicAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(value, JsonOpts);
        await SuiteAtomicFileStore.WriteAllTextAtomicAsync(path, json, cancellationToken).ConfigureAwait(false);
    }
}
