using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using InkGlide.FRandom.Models;

namespace InkGlide.FRandom.Import;

/// <summary>
/// 表格导入工作表快照（行与列均为 0 基索引，统一承接 .xlsx / .csv / .txt）。
/// </summary>
public sealed record TabularSheet(
    string Name,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    int MaxColumns);

/// <summary>
/// 解析后的工作簿对象。
/// </summary>
public sealed record TabularWorkbook(
    string FilePath,
    string FileDisplayName,
    IReadOnlyList<TabularSheet> Sheets,
    string DetectedEncodingLabel);

/// <summary>
/// 区域框选与列映射配置（行号采用面向用户的 1 基计数，HeaderRowIndex 为 0 表示无表头）。
/// </summary>
public sealed class TabularImportOptions
{
    public int HeaderRowNumber { get; set; } = 1;
    public int DataFirstRowNumber { get; set; } = 2;
    public int DataLastRowNumber { get; set; } = 1;
    public int NameColumnIndex { get; set; }
    public int IdColumnIndex { get; set; } = -1;
    public int GenderColumnIndex { get; set; } = -1;
    public int GroupColumnIndex { get; set; } = -1;
    public int WeightColumnIndex { get; set; } = -1;
}

/// <summary>
/// 零第三方依赖的表格名册解析器：
/// 原生支持 .xlsx（OOXML 多工作表 + 共享字符串 + 富文本）与 .csv/.txt（UTF-8 / GBK 自动侦测），
/// 并提供表头行、有效数据起止行与列角色智能推断。
/// </summary>
public static class TabularRosterImporter
{
    private const int MaxRowsPerSheet = 5000;
    private const int MaxColumnsPerSheet = 64;
    private const long MaxSourceFileBytes = 20L * 1024 * 1024;
    private const long MaxXmlEntryDecompressedBytes = 16L * 1024 * 1024;
    private const long MaxTotalXlsxDecompressedBytes = 32L * 1024 * 1024;
    private const int MaxSheetsPerWorkbook = 32;
    private const int MaxSharedStrings = 100_000;

    private static readonly string[] NameKeywords = ["姓名", "名字", "名称", "学生", "成员", "name", "student"];
    private static readonly string[] IdKeywords = ["学号", "编号", "序号", "座号", "id", "no", "number"];
    private static readonly string[] GenderKeywords = ["性别", "gender", "sex"];
    private static readonly string[] GroupKeywords = ["小组", "分组", "组别", "班级", "group", "team", "class"];
    private static readonly string[] WeightKeywords = ["权重", "倍率", "weight"];

    public static TabularWorkbook LoadFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("未找到指定的名册文件。", filePath);
        }

        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length > MaxSourceFileBytes)
        {
            throw new InvalidDataException($"名册文件体积超过限制（最大 {MaxSourceFileBytes / (1024 * 1024)} MB）。");
        }

        var ext = Path.GetExtension(filePath);
        if (string.Equals(ext, ".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return LoadXlsx(filePath);
        }

        return LoadDelimitedText(filePath);
    }

    public static TabularImportOptions SuggestOptions(TabularSheet sheet)
    {
        var rowCount = sheet.Rows.Count;
        if (rowCount == 0)
        {
            return new TabularImportOptions
            {
                HeaderRowNumber = 0,
                DataFirstRowNumber = 1,
                DataLastRowNumber = 1,
                NameColumnIndex = 0
            };
        }

        // 在前 10 行中扫描最像表头的一行
        var bestHeaderRowIdx = -1;
        var bestScore = 0;
        var scanLimit = Math.Min(10, rowCount);
        for (var r = 0; r < scanLimit; r++)
        {
            var score = ScoreHeaderRow(sheet.Rows[r]);
            if (score > bestScore)
            {
                bestScore = score;
                bestHeaderRowIdx = r;
            }
        }

        var headerRowNumber = bestScore >= 2 ? bestHeaderRowIdx + 1 : 0;
        var dataFirst = headerRowNumber > 0 ? Math.Min(headerRowNumber + 1, rowCount) : 1;

        // 跳过末尾全空行
        var dataLast = rowCount;
        while (dataLast > dataFirst && IsRowBlank(sheet.Rows[dataLast - 1]))
        {
            dataLast--;
        }

        var options = new TabularImportOptions
        {
            HeaderRowNumber = headerRowNumber,
            DataFirstRowNumber = dataFirst,
            DataLastRowNumber = Math.Max(dataFirst, dataLast),
            NameColumnIndex = 0,
            IdColumnIndex = -1,
            GenderColumnIndex = -1,
            GroupColumnIndex = -1,
            WeightColumnIndex = -1
        };

        InferColumns(sheet, options);
        return options;
    }

    public static void InferColumns(TabularSheet sheet, TabularImportOptions options)
    {
        if (sheet.MaxColumns <= 0)
        {
            options.NameColumnIndex = 0;
            return;
        }

        options.IdColumnIndex = -1;
        options.GenderColumnIndex = -1;
        options.GroupColumnIndex = -1;
        options.WeightColumnIndex = -1;
        var nameCol = -1;

        if (options.HeaderRowNumber >= 1 && options.HeaderRowNumber <= sheet.Rows.Count)
        {
            var header = sheet.Rows[options.HeaderRowNumber - 1];
            for (var c = 0; c < header.Count; c++)
            {
                var cell = header[c].Trim();
                if (string.IsNullOrEmpty(cell)) continue;

                if (nameCol < 0 && MatchesAny(cell, NameKeywords)) nameCol = c;
                else if (options.IdColumnIndex < 0 && MatchesAny(cell, IdKeywords)) options.IdColumnIndex = c;
                else if (options.GenderColumnIndex < 0 && MatchesAny(cell, GenderKeywords)) options.GenderColumnIndex = c;
                else if (options.GroupColumnIndex < 0 && MatchesAny(cell, GroupKeywords)) options.GroupColumnIndex = c;
                else if (options.WeightColumnIndex < 0 && MatchesAny(cell, WeightKeywords)) options.WeightColumnIndex = c;
            }
        }

        // 无表头或表头不含关键词时，从首条数据行做温和位置推断
        if (nameCol < 0)
        {
            var sampleRowIdx = Math.Clamp(options.DataFirstRowNumber - 1, 0, Math.Max(0, sheet.Rows.Count - 1));
            var sample = sheet.Rows.Count > 0 ? sheet.Rows[sampleRowIdx] : [];
            if (sample.Count >= 2 && IsLikelyIdCell(sample[0]) && !string.IsNullOrWhiteSpace(sample[1]))
            {
                options.IdColumnIndex = 0;
                nameCol = 1;
                if (sample.Count >= 3 && IsLikelyGenderCell(sample[2]))
                {
                    options.GenderColumnIndex = 2;
                    if (sample.Count >= 4) options.GroupColumnIndex = 3;
                }
                else if (sample.Count >= 3 && !string.IsNullOrWhiteSpace(sample[2]))
                {
                    options.GroupColumnIndex = 2;
                }
            }
            else
            {
                nameCol = 0;
            }
        }

        options.NameColumnIndex = Math.Clamp(nameCol, 0, Math.Max(0, sheet.MaxColumns - 1));
    }

    public static List<StudentRecord> ExtractStudents(TabularSheet sheet, TabularImportOptions options)
    {
        var result = new List<StudentRecord>();
        if (sheet.Rows.Count == 0)
        {
            return result;
        }

        var firstIdx = Math.Clamp(options.DataFirstRowNumber - 1, 0, sheet.Rows.Count - 1);
        var lastIdx = Math.Clamp(options.DataLastRowNumber - 1, firstIdx, sheet.Rows.Count - 1);
        var headerIdx = options.HeaderRowNumber >= 1 ? options.HeaderRowNumber - 1 : -1;
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seq = 1;

        for (var r = firstIdx; r <= lastIdx; r++)
        {
            if (r == headerIdx) continue;
            var row = sheet.Rows[r];
            var name = GetCell(row, options.NameColumnIndex);
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (!seenNames.Add(name)) continue;

            var id = options.IdColumnIndex >= 0 ? GetCell(row, options.IdColumnIndex) : string.Empty;
            if (string.IsNullOrWhiteSpace(id))
            {
                id = seq.ToString("D2", CultureInfo.InvariantCulture);
            }

            var gender = options.GenderColumnIndex >= 0 ? GetCell(row, options.GenderColumnIndex) : string.Empty;
            var group = options.GroupColumnIndex >= 0 ? GetCell(row, options.GroupColumnIndex) : string.Empty;
            var weight = 1.0;
            if (options.WeightColumnIndex >= 0 &&
                double.TryParse(GetCell(row, options.WeightColumnIndex), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedWeight) &&
                double.IsFinite(parsedWeight) &&
                parsedWeight > 0)
            {
                weight = Math.Clamp(parsedWeight, 0.1, 100.0);
            }

            result.Add(new StudentRecord
            {
                Id = id,
                Name = name,
                Gender = gender,
                Group = group,
                Weight = weight,
                IsActive = true
            });
            seq++;
        }

        return result;
    }

    public static string GetColumnLabel(TabularSheet sheet, int colIndex, int headerRowNumber)
    {
        var colLetter = ToExcelColumnLetters(colIndex);
        if (headerRowNumber >= 1 && headerRowNumber <= sheet.Rows.Count)
        {
            var headerText = GetCell(sheet.Rows[headerRowNumber - 1], colIndex);
            if (!string.IsNullOrWhiteSpace(headerText))
            {
                return $"第 {colLetter} 列 · {headerText}";
            }
        }

        return $"第 {colLetter} 列";
    }

    public static string ToExcelColumnLetters(int zeroBasedIndex)
    {
        var sb = new StringBuilder();
        var n = zeroBasedIndex + 1;
        while (n > 0)
        {
            var rem = (n - 1) % 26;
            sb.Insert(0, (char)('A' + rem));
            n = (n - 1) / 26;
        }
        return sb.ToString();
    }

    private static TabularWorkbook LoadXlsx(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

        var remainingBudget = MaxTotalXlsxDecompressedBytes;
        var sharedStrings = ReadSharedStrings(zip, ref remainingBudget);
        var relTargets = ReadWorkbookRelationships(zip, ref remainingBudget);
        var sheetDescriptors = ReadSheetDescriptors(zip, relTargets, ref remainingBudget);

        var sheets = new List<TabularSheet>();
        foreach (var (name, entryPath) in sheetDescriptors)
        {
            if (sheets.Count >= MaxSheetsPerWorkbook) break;
            var entry = FindZipEntry(zip, entryPath);
            if (entry is null) continue;
            var sheet = ParseWorksheetXml(name, entry, sharedStrings, ref remainingBudget);
            sheets.Add(sheet);
        }

        if (sheets.Count == 0)
        {
            throw new InvalidDataException("Excel 文件中未找到可读取的工作表。");
        }

        return new TabularWorkbook(filePath, Path.GetFileName(filePath), sheets, "Excel (.xlsx)");
    }

    private static XDocument LoadXmlFromBoundedEntry(ZipArchiveEntry entry, ref long remainingTotalBudget)
    {
        using var stream = entry.Open();
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        long entryBytes = 0;

        while (true)
        {
            var read = stream.Read(buffer, 0, buffer.Length);
            if (read <= 0) break;

            entryBytes += read;
            remainingTotalBudget -= read;
            if (entryBytes > MaxXmlEntryDecompressedBytes || remainingTotalBudget < 0)
            {
                throw new InvalidDataException("Excel 内部 XML 解压体积超过安全上限，已中止解析。");
            }

            ms.Write(buffer, 0, read);
        }

        ms.Position = 0;
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersFromEntities = 0,
            MaxCharactersInDocument = MaxXmlEntryDecompressedBytes
        };

        using var reader = XmlReader.Create(ms, settings);
        return XDocument.Load(reader);
    }

    private static List<string> ReadSharedStrings(ZipArchive zip, ref long remainingBudget)
    {
        var list = new List<string>();
        var entry = FindZipEntry(zip, "xl/sharedStrings.xml");
        if (entry is null) return list;

        var doc = LoadXmlFromBoundedEntry(entry, ref remainingBudget);
        var ns = doc.Root?.Name.Namespace ?? XNamespace.None;
        foreach (var si in doc.Descendants(ns + "si"))
        {
            if (list.Count >= MaxSharedStrings) break;
            var sb = new StringBuilder();
            foreach (var t in si.Descendants(ns + "t"))
            {
                sb.Append(t.Value);
            }
            list.Add(sb.ToString());
        }

        return list;
    }

    private static Dictionary<string, string> ReadWorkbookRelationships(ZipArchive zip, ref long remainingBudget)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var entry = FindZipEntry(zip, "xl/_rels/workbook.xml.rels");
        if (entry is null) return map;

        var doc = LoadXmlFromBoundedEntry(entry, ref remainingBudget);
        foreach (var rel in doc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            var id = rel.Attribute("Id")?.Value;
            var target = rel.Attribute("Target")?.Value;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(target)) continue;

            var normalized = target.Replace('\\', '/').TrimStart('/');
            if (!normalized.StartsWith("xl/", StringComparison.OrdinalIgnoreCase))
            {
                normalized = "xl/" + normalized;
            }
            map[id] = normalized;
        }

        return map;
    }

    private static List<(string Name, string EntryPath)> ReadSheetDescriptors(
        ZipArchive zip,
        Dictionary<string, string> relTargets,
        ref long remainingBudget)
    {
        var list = new List<(string, string)>();
        var wbEntry = FindZipEntry(zip, "xl/workbook.xml");
        if (wbEntry is not null)
        {
            var doc = LoadXmlFromBoundedEntry(wbEntry, ref remainingBudget);
            XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            var idx = 1;
            foreach (var sheetEl in doc.Descendants().Where(e => e.Name.LocalName == "sheet"))
            {
                if (list.Count >= MaxSheetsPerWorkbook) break;
                var name = sheetEl.Attribute("name")?.Value ?? $"Sheet{idx}";
                var rId = sheetEl.Attribute(relNs + "id")?.Value;
                var target = rId is not null && relTargets.TryGetValue(rId, out var resolved)
                    ? resolved
                    : $"xl/worksheets/sheet{idx}.xml";
                list.Add((name, target));
                idx++;
            }
        }

        if (list.Count == 0)
        {
            var fallback = FindZipEntry(zip, "xl/worksheets/sheet1.xml");
            if (fallback is not null)
            {
                list.Add(("Sheet1", fallback.FullName));
            }
        }

        return list;
    }

    private static TabularSheet ParseWorksheetXml(
        string name,
        ZipArchiveEntry entry,
        List<string> sharedStrings,
        ref long remainingBudget)
    {
        var doc = LoadXmlFromBoundedEntry(entry, ref remainingBudget);
        var ns = doc.Root?.Name.Namespace ?? XNamespace.None;

        var rows = new List<IReadOnlyList<string>>();
        var maxCols = 0;

        foreach (var rowEl in doc.Descendants(ns + "row"))
        {
            if (rows.Count >= MaxRowsPerSheet) break;

            var cells = new List<string>();
            var fallbackCol = 0;

            foreach (var cellEl in rowEl.Elements(ns + "c"))
            {
                var cellRef = cellEl.Attribute("r")?.Value;
                var colIdx = ParseColumnIndexFromCellRef(cellRef, fallbackCol);
                fallbackCol = colIdx < MaxColumnsPerSheet ? Math.Max(0, colIdx) + 1 : MaxColumnsPerSheet;
                if (colIdx < 0 || colIdx >= MaxColumnsPerSheet) continue;

                while (cells.Count <= colIdx)
                {
                    cells.Add(string.Empty);
                }

                cells[colIdx] = ReadCellValue(cellEl, ns, sharedStrings).Trim();
            }

            if (cells.Count > maxCols)
            {
                maxCols = cells.Count;
            }

            rows.Add(cells);
        }

        return new TabularSheet(name, rows, maxCols);
    }

    private static string ReadCellValue(XElement cellEl, XNamespace ns, List<string> sharedStrings)
    {
        var type = cellEl.Attribute("t")?.Value;
        if (string.Equals(type, "s", StringComparison.Ordinal))
        {
            var idxStr = cellEl.Element(ns + "v")?.Value;
            if (int.TryParse(idxStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx) &&
                idx >= 0 && idx < sharedStrings.Count)
            {
                return sharedStrings[idx];
            }
            return string.Empty;
        }

        if (string.Equals(type, "inlineStr", StringComparison.Ordinal))
        {
            var sb = new StringBuilder();
            foreach (var t in cellEl.Descendants(ns + "t"))
            {
                sb.Append(t.Value);
            }
            return sb.ToString();
        }

        if (string.Equals(type, "b", StringComparison.Ordinal))
        {
            return cellEl.Element(ns + "v")?.Value == "1" ? "TRUE" : "FALSE";
        }

        return cellEl.Element(ns + "v")?.Value ?? string.Empty;
    }

    private static int ParseColumnIndexFromCellRef(string? cellRef, int fallback)
    {
        if (string.IsNullOrWhiteSpace(cellRef)) return fallback;
        long col = 0;
        var hasLetters = false;
        foreach (var ch in cellRef)
        {
            if (ch is >= 'A' and <= 'Z')
            {
                col = col * 26 + (ch - 'A' + 1);
                hasLetters = true;
            }
            else if (ch is >= 'a' and <= 'z')
            {
                col = col * 26 + (ch - 'a' + 1);
                hasLetters = true;
            }
            else
            {
                break;
            }

            if (col > MaxColumnsPerSheet)
            {
                return MaxColumnsPerSheet;
            }
        }
        return hasLetters ? (int)(col - 1) : fallback;
    }

    private static ZipArchiveEntry? FindZipEntry(ZipArchive zip, string path)
    {
        var normalized = path.Replace('\\', '/').TrimStart('/');
        return zip.Entries.FirstOrDefault(e =>
            string.Equals(e.FullName.Replace('\\', '/').TrimStart('/'), normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static TabularWorkbook LoadDelimitedText(string filePath)
    {
        var bytes = File.ReadAllBytes(filePath);
        var (text, encodingLabel) = DecodeBytesSmart(bytes);
        var rawLines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        var delimiter = DetectDelimiter(rawLines);
        var rows = new List<IReadOnlyList<string>>();
        var maxCols = 0;

        foreach (var line in rawLines)
        {
            if (rows.Count >= MaxRowsPerSheet) break;
            if (rows.Count == 0 && string.IsNullOrWhiteSpace(line)) continue;

            var cells = ParseDelimitedLine(line, delimiter);
            if (cells.Count > maxCols) maxCols = cells.Count;
            rows.Add(cells);
        }

        var sheet = new TabularSheet(Path.GetFileNameWithoutExtension(filePath), rows, maxCols);
        return new TabularWorkbook(filePath, Path.GetFileName(filePath), [sheet], encodingLabel);
    }

    private static (string Text, string EncodingLabel) DecodeBytesSmart(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), "UTF-8 (BOM)");
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 LE");
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 BE");
        }

        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return (strictUtf8.GetString(bytes), "UTF-8");
        }
        catch (DecoderFallbackException)
        {
            if (OperatingSystem.IsWindows() && TryDecodeWindowsCodePage(bytes, 936, out var gbkText))
            {
                return (gbkText, "GBK (CP936)");
            }

            return (Encoding.UTF8.GetString(bytes), "UTF-8");
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryDecodeWindowsCodePage(byte[] bytes, uint codePage, out string decoded)
    {
        decoded = string.Empty;
        if (bytes.Length == 0) return true;

        var charCount = MultiByteToWideChar(codePage, 0, bytes, bytes.Length, null, 0);
        if (charCount <= 0) return false;

        var buffer = new char[charCount];
        var written = MultiByteToWideChar(codePage, 0, bytes, bytes.Length, buffer, charCount);
        if (written <= 0) return false;

        decoded = new string(buffer, 0, written);
        return true;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MultiByteToWideChar(
        uint codePage,
        uint dwFlags,
        byte[] lpMultiByteStr,
        int cbMultiByte,
        [Out] char[]? lpWideCharStr,
        int cchWideChar);

    private static char DetectDelimiter(string[] lines)
    {
        var sample = lines.Where(l => !string.IsNullOrWhiteSpace(l)).Take(10).ToArray();
        if (sample.Length == 0) return ',';

        var candidates = new[] { '\t', ',', ';', '，' };
        var best = ',';
        var bestScore = 0;
        foreach (var cand in candidates)
        {
            var count = sample.Sum(l => l.Count(ch => ch == cand));
            if (count > bestScore)
            {
                bestScore = count;
                best = cand;
            }
        }
        return best;
    }

    private static List<string> ParseDelimitedLine(string line, char delimiter)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        sb.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            else if (ch == '"' && sb.Length == 0)
            {
                inQuotes = true;
            }
            else if (ch == delimiter || (delimiter == ',' && ch == '，'))
            {
                cells.Add(sb.ToString().Trim());
                sb.Clear();
                if (cells.Count >= MaxColumnsPerSheet)
                {
                    return cells;
                }
            }
            else
            {
                sb.Append(ch);
            }
        }

        if (cells.Count < MaxColumnsPerSheet)
        {
            cells.Add(sb.ToString().Trim());
        }
        return cells;
    }

    private static int ScoreHeaderRow(IReadOnlyList<string> row)
    {
        var score = 0;
        foreach (var cell in row)
        {
            var trimmed = cell.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            if (MatchesAny(trimmed, NameKeywords) ||
                MatchesAny(trimmed, IdKeywords) ||
                MatchesAny(trimmed, GenderKeywords) ||
                MatchesAny(trimmed, GroupKeywords) ||
                MatchesAny(trimmed, WeightKeywords))
            {
                score++;
            }
        }
        return score;
    }

    private static bool MatchesAny(string cell, string[] keywords) =>
        keywords.Any(k => cell.Contains(k, StringComparison.OrdinalIgnoreCase));

    private static bool IsRowBlank(IReadOnlyList<string> row) =>
        row.All(string.IsNullOrWhiteSpace);

    private static bool IsLikelyIdCell(string cell)
    {
        var t = cell.Trim();
        return t.Length is >= 1 and <= 16 && t.All(ch => char.IsDigit(ch) || ch is '-' or '_');
    }

    private static bool IsLikelyGenderCell(string cell)
    {
        var t = cell.Trim();
        return t is "男" or "女" or "M" or "F" or "Male" or "Female";
    }

    private static string GetCell(IReadOnlyList<string> row, int colIndex) =>
        colIndex >= 0 && colIndex < row.Count ? row[colIndex].Trim() : string.Empty;
}
