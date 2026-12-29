using System.Text;
using System.Text.Json;

namespace InkGlide.FRandom.Migration;

/// <summary>
/// 自动探测到的旧版点名软件名册来源（严格只读，绝不改动原软件文件）。
/// </summary>
public sealed record LegacyRosterSource(
    string SourceId,
    string SourceAppName,
    string FilePath,
    int DetectedStudentCount,
    IReadOnlyList<string> PreviewNames);

/// <summary>
/// 面向 OOBE 第 5 步与 FRandom 名单管理页的旧软件只读扫描与一键迁移工具：
/// 支持探测本机旧版 SecRandom 3.x 名册与 InkCanvasForClass CE Names.txt。
/// </summary>
public static class LegacyRosterMigrationScanner
{
    public static IReadOnlyList<LegacyRosterSource> ScanLocalSources()
    {
        var results = new List<LegacyRosterSource>();
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        // 1. 探测 ICC CE 常见 Names.txt 路径
        string[] iccCandidates =
        [
            Path.Combine(appData, "InkCanvasForClass", "Names.txt"),
            Path.Combine(localAppData, "InkCanvasForClass", "Names.txt"),
            Path.Combine(documents, "InkCanvasForClass", "Names.txt")
        ];

        foreach (var path in iccCandidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path))
            {
                continue;
            }

            var names = ParsePlainTextRoster(path);
            if (names.Count > 0)
            {
                results.Add(new LegacyRosterSource(
                    SourceId: $"icc:{path}",
                    SourceAppName: "InkCanvasForClass CE (Names.txt)",
                    FilePath: path,
                    DetectedStudentCount: names.Count,
                    PreviewNames: names.Take(5).ToArray()));
            }
        }

        // 2. 探测 SecRandom 3.x 常见数据目录（rosters / Lists / data/list）
        string[] secRandomDirs =
        [
            Path.Combine(appData, "SecRandom", "data", "list", "roll_call_list"),
            Path.Combine(appData, "SecRandom", "Rosters"),
            Path.Combine(localAppData, "SecRandom", "data", "list", "roll_call_list"),
            Path.Combine(localAppData, "SecRandom", "Rosters")
        ];

        foreach (var dir in secRandomDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir, "*.json").Concat(Directory.EnumerateFiles(dir, "*.txt")).Take(8))
            {
                var names = file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    ? ParseSecRandomJsonRoster(file)
                    : ParsePlainTextRoster(file);

                if (names.Count > 0)
                {
                    results.Add(new LegacyRosterSource(
                        SourceId: $"secrandom:{file}",
                        SourceAppName: $"SecRandom 3.x ({Path.GetFileNameWithoutExtension(file)})",
                        FilePath: file,
                        DetectedStudentCount: names.Count,
                        PreviewNames: names.Take(5).ToArray()));
                }
            }
        }

        return results;
    }

    public static IReadOnlyList<string> ReadAllNamesReadOnly(LegacyRosterSource source)
    {
        if (!File.Exists(source.FilePath))
        {
            return [];
        }

        return source.FilePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? ParseSecRandomJsonRoster(source.FilePath)
            : ParsePlainTextRoster(source.FilePath);
    }

    public static string NormalizeRosterLines(string rawInput)
    {
        var lines = rawInput
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split(['\n', ',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return string.Join(Environment.NewLine, lines);
    }

    private static List<string> ParsePlainTextRoster(string filePath)
    {
        try
        {
            return File.ReadAllLines(filePath, Encoding.UTF8)
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith('#'))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private static List<string> ParseSecRandomJsonRoster(string filePath)
    {
        var names = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(filePath, Encoding.UTF8));
            CollectNamesRecursive(doc.RootElement, names);
        }
        catch
        {
            // 无法解析时静默忽略，绝不阻断 OOBE。
        }

        return names.Distinct(StringComparer.Ordinal).ToList();
    }

    private static void CollectNamesRecursive(JsonElement element, List<string> output)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    if ((prop.Name.Equals("name", StringComparison.OrdinalIgnoreCase) ||
                         prop.Name.Equals("studentName", StringComparison.OrdinalIgnoreCase)) &&
                        prop.Value.ValueKind == JsonValueKind.String)
                    {
                        var val = prop.Value.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            output.Add(val);
                        }
                    }
                    else if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    {
                        CollectNamesRecursive(prop.Value, output);
                    }
                }
                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var val = item.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            output.Add(val);
                        }
                    }
                    else
                    {
                        CollectNamesRecursive(item, output);
                    }
                }
                break;
        }
    }
}
