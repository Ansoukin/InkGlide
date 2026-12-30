using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Desktop.Services;
using InkGlide.FRandom.Import;
using InkGlide.FRandom.Models;
using InkGlide.FRandom.Services;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop.Views;

/// <summary>
/// FRandom 深度管理抽屉集合：
/// 1. Excel (.xlsx) / CSV (UTF-8 & GBK) 可视化区域框选与列映射导入抽屉；
/// 2. 批量头像智能匹配预览与应用抽屉（支持文件夹与多选图片，带圆形缩略图预览）。
/// </summary>
public sealed partial class FRandomSettingsWindow
{
    private static readonly FilePickerFileType[] TabularImportFileTypes =
    [
        new("表格与名册文件 (.xlsx / .csv / .txt)") { Patterns = ["*.xlsx", "*.csv", "*.txt"] },
        new("Excel 工作簿 (.xlsx)") { Patterns = ["*.xlsx"] },
        new("CSV / 文本文件 (.csv / .txt)") { Patterns = ["*.csv", "*.txt"] }
    ];

    private static readonly FilePickerFileType[] ImageImportFileTypes =
    [
        new("图片文件") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"] }
    ];

    private static readonly FilePickerFileType[] AudioImportFileTypes =
    [
        new("音频文件 (.mp3 / .wav / .wma)") { Patterns = ["*.mp3", "*.wav", "*.wma"] }
    ];

    private async Task PickAndOpenTabularImportDrawerAsync(
        ClassRoster roster,
        Action<string> showFeedback,
        Action onImported)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择班级名册文件（Excel / CSV / TXT）",
            AllowMultiple = false,
            FileTypeFilter = TabularImportFileTypes
        });
        if (files.Count == 0) return;

        var path = files[0].TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

        TabularWorkbook workbook;
        try
        {
            workbook = TabularRosterImporter.LoadFile(path);
        }
        catch (Exception ex)
        {
            showFeedback($"读取文件失败：{ex.Message}");
            return;
        }

        OpenTabularRegionSelectorDrawer(roster, workbook, showFeedback, onImported);
    }

    private void OpenTabularRegionSelectorDrawer(
        ClassRoster roster,
        TabularWorkbook workbook,
        Action<string> showFeedback,
        Action onImported)
    {
        var sheetIndex = 0;
        var currentSheet = workbook.Sheets[sheetIndex];
        var options = TabularRosterImporter.SuggestOptions(currentSheet);
        var replaceExisting = true;
        var updatingUi = false;

        var sheetCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        for (var i = 0; i < workbook.Sheets.Count; i++)
        {
            sheetCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{workbook.Sheets[i].Name}（{workbook.Sheets[i].Rows.Count} 行）",
                Tag = i
            });
        }
        sheetCombo.SelectedIndex = 0;
        var sheetField = CreateLabeledField("选择工作表", sheetCombo);
        sheetField.IsVisible = workbook.Sheets.Count > 1;

        var headerCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var firstRowNum = new NumericUpDown { Minimum = 1, Increment = 1, FormatString = "0", Width = 128 };
        var lastRowNum = new NumericUpDown { Minimum = 1, Increment = 1, FormatString = "0", Width = 128 };

        var nameColCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var idColCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var genderColCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var groupColCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };

        var previewRowsHost = new StackPanel { Spacing = 4 };
        var summaryText = new TextBlock
        {
            FontSize = 12.5,
            FontWeight = FontWeight.Medium,
            Foreground = ResolveBrush("AccentTextFillColorPrimaryBrush", "#FF2563EB", "#FF60A5FA")
        };

        void PopulateHeaderAndColumnSelectors()
        {
            updatingUi = true;
            try
            {
                var maxRows = Math.Max(1, currentSheet.Rows.Count);
                headerCombo.Items.Clear();
                headerCombo.Items.Add(new ComboBoxItem { Content = "无表头（全部按数据读取）", Tag = 0 });
                var headerLimit = Math.Min(10, currentSheet.Rows.Count);
                for (var r = 1; r <= headerLimit; r++)
                {
                    var sampleLine = string.Join(" · ", currentSheet.Rows[r - 1].Where(c => !string.IsNullOrWhiteSpace(c)).Take(4));
                    if (sampleLine.Length > 26) sampleLine = sampleLine[..26] + "…";
                    headerCombo.Items.Add(new ComboBoxItem
                    {
                        Content = string.IsNullOrEmpty(sampleLine) ? $"第 {r} 行" : $"第 {r} 行（{sampleLine}）",
                        Tag = r
                    });
                }
                headerCombo.SelectedIndex = Math.Clamp(options.HeaderRowNumber, 0, headerCombo.Items.Count - 1);

                firstRowNum.Maximum = maxRows;
                lastRowNum.Maximum = maxRows;
                firstRowNum.Value = Math.Clamp(options.DataFirstRowNumber, 1, maxRows);
                lastRowNum.Value = Math.Clamp(options.DataLastRowNumber, (int)firstRowNum.Value, maxRows);

                RebuildColumnDropdowns();
            }
            finally
            {
                updatingUi = false;
            }
        }

        void RebuildColumnDropdowns()
        {
            FillColumnCombo(nameColCombo, includeNone: false, options.NameColumnIndex);
            FillColumnCombo(idColCombo, includeNone: true, options.IdColumnIndex);
            FillColumnCombo(genderColCombo, includeNone: true, options.GenderColumnIndex);
            FillColumnCombo(groupColCombo, includeNone: true, options.GroupColumnIndex);
        }

        void FillColumnCombo(ComboBox combo, bool includeNone, int selectedCol)
        {
            combo.Items.Clear();
            var selectIdx = 0;
            if (includeNone)
            {
                combo.Items.Add(new ComboBoxItem { Content = "不导入", Tag = -1 });
            }

            var colCount = Math.Max(1, currentSheet.MaxColumns);
            for (var c = 0; c < colCount; c++)
            {
                var label = TabularRosterImporter.GetColumnLabel(currentSheet, c, options.HeaderRowNumber);
                combo.Items.Add(new ComboBoxItem { Content = label, Tag = c });
                if (c == selectedCol)
                {
                    selectIdx = combo.Items.Count - 1;
                }
            }

            combo.SelectedIndex = Math.Clamp(selectIdx, 0, Math.Max(0, combo.Items.Count - 1));
        }

        void RefreshPreview()
        {
            previewRowsHost.Children.Clear();
            var rowCount = currentSheet.Rows.Count;
            if (rowCount == 0)
            {
                previewRowsHost.Children.Add(new TextBlock
                {
                    Text = "当前工作表没有可读取的单元格。",
                    FontSize = 12,
                    Opacity = 0.65
                });
                summaryText.Text = "预计导入 0 位成员";
                return;
            }

            // 围绕表头行或数据起始行滑动展示 5 行原始内容，帮助老师一眼确认框选区域
            var windowStart = options.HeaderRowNumber >= 1
                ? Math.Max(0, options.HeaderRowNumber - 1)
                : Math.Max(0, options.DataFirstRowNumber - 1);
            var windowEnd = Math.Min(rowCount - 1, windowStart + 4);

            for (var r = windowStart; r <= windowEnd; r++)
            {
                var rowNum = r + 1;
                var isHeader = rowNum == options.HeaderRowNumber;
                var isInDataRange = !isHeader && rowNum >= options.DataFirstRowNumber && rowNum <= options.DataLastRowNumber;
                var tagLabel = isHeader ? "表头" : (isInDataRange ? $"R{rowNum}" : $"跳过 R{rowNum}");

                var cellsPreview = string.Join("  |  ", currentSheet.Rows[r].Take(5).Select(c => string.IsNullOrWhiteSpace(c) ? "—" : c));
                previewRowsHost.Children.Add(new Border
                {
                    Padding = new Thickness(8, 5),
                    CornerRadius = new CornerRadius(5),
                    Background = isHeader
                        ? ResolveBrush("ControlFillColorSecondaryBrush", "#162563EB", "#263B82F6")
                        : (isInDataRange
                            ? ResolveBrush("ControlFillColorDefaultBrush", "#FFFFFFFF", "#FF2E2E34")
                            : ResolveBrush("ControlFillColorTertiaryBrush", "#0A000000", "#10FFFFFF")),
                    BorderThickness = new Thickness(1),
                    BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#16000000", "#18FFFFFF"),
                    Child = new Grid
                    {
                        ColumnDefinitions = ColumnDefinitions.Parse("54,*"),
                        ColumnSpacing = 8,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = tagLabel,
                                FontSize = 11.5,
                                FontWeight = isHeader ? FontWeight.SemiBold : FontWeight.Normal,
                                Foreground = isHeader
                                    ? ResolveBrush("AccentTextFillColorPrimaryBrush", "#FF2563EB", "#FF60A5FA")
                                    : ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                                VerticalAlignment = VerticalAlignment.Center
                            },
                            SetCol(new TextBlock
                            {
                                Text = cellsPreview,
                                FontSize = 12,
                                TextTrimming = TextTrimming.CharacterEllipsis,
                                Opacity = isInDataRange || isHeader ? 0.95 : 0.48,
                                VerticalAlignment = VerticalAlignment.Center
                            }, 1)
                        }
                    }
                });
            }

            var extracted = TabularRosterImporter.ExtractStudents(currentSheet, options);
            var sampleNames = string.Join("、", extracted.Take(3).Select(x => x.Name));
            summaryText.Text = extracted.Count > 0
                ? $"预计导入 {extracted.Count} 位成员（如：{sampleNames}{(extracted.Count > 3 ? "…" : string.Empty)}）"
                : "当前框选区域未解析出有效姓名，请调整表头行或姓名列。";
        }

        sheetCombo.SelectionChanged += (_, _) =>
        {
            if (updatingUi || sheetCombo.SelectedItem is not ComboBoxItem { Tag: int idx }) return;
            sheetIndex = idx;
            currentSheet = workbook.Sheets[sheetIndex];
            options = TabularRosterImporter.SuggestOptions(currentSheet);
            PopulateHeaderAndColumnSelectors();
            RefreshPreview();
        };

        headerCombo.SelectionChanged += (_, _) =>
        {
            if (updatingUi || headerCombo.SelectedItem is not ComboBoxItem { Tag: int hRow }) return;
            options.HeaderRowNumber = hRow;
            if (hRow >= 1 && options.DataFirstRowNumber <= hRow)
            {
                options.DataFirstRowNumber = Math.Min(hRow + 1, Math.Max(1, currentSheet.Rows.Count));
            }
            TabularRosterImporter.InferColumns(currentSheet, options);
            updatingUi = true;
            firstRowNum.Value = options.DataFirstRowNumber;
            lastRowNum.Value = Math.Max(options.DataFirstRowNumber, options.DataLastRowNumber);
            RebuildColumnDropdowns();
            updatingUi = false;
            RefreshPreview();
        };

        firstRowNum.ValueChanged += (_, _) =>
        {
            if (updatingUi) return;
            options.DataFirstRowNumber = (int)Math.Round((double)(firstRowNum.Value ?? 1));
            if (options.DataLastRowNumber < options.DataFirstRowNumber)
            {
                options.DataLastRowNumber = options.DataFirstRowNumber;
                updatingUi = true;
                lastRowNum.Value = options.DataLastRowNumber;
                updatingUi = false;
            }
            RefreshPreview();
        };

        lastRowNum.ValueChanged += (_, _) =>
        {
            if (updatingUi) return;
            options.DataLastRowNumber = Math.Max(
                options.DataFirstRowNumber,
                (int)Math.Round((double)(lastRowNum.Value ?? options.DataFirstRowNumber)));
            RefreshPreview();
        };

        nameColCombo.SelectionChanged += (_, _) =>
        {
            if (updatingUi || nameColCombo.SelectedItem is not ComboBoxItem { Tag: int col }) return;
            options.NameColumnIndex = col;
            RefreshPreview();
        };
        idColCombo.SelectionChanged += (_, _) =>
        {
            if (updatingUi || idColCombo.SelectedItem is not ComboBoxItem { Tag: int col }) return;
            options.IdColumnIndex = col;
            RefreshPreview();
        };
        genderColCombo.SelectionChanged += (_, _) =>
        {
            if (updatingUi || genderColCombo.SelectedItem is not ComboBoxItem { Tag: int col }) return;
            options.GenderColumnIndex = col;
            RefreshPreview();
        };
        groupColCombo.SelectionChanged += (_, _) =>
        {
            if (updatingUi || groupColCombo.SelectedItem is not ComboBoxItem { Tag: int col }) return;
            options.GroupColumnIndex = col;
            RefreshPreview();
        };

        var modeCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        modeCombo.Items.Add(new ComboBoxItem { Content = "覆盖当前名单（保留已有头像与专属设置）", Tag = true });
        modeCombo.Items.Add(new ComboBoxItem { Content = "追加到当前名单末尾（自动跳过重名）", Tag = false });
        modeCombo.SelectedIndex = 0;
        modeCombo.SelectionChanged += (_, _) =>
        {
            if (modeCombo.SelectedItem is ComboBoxItem { Tag: bool rep }) replaceExisting = rep;
        };

        var confirmBtn = new Button
        {
            Content = "确认导入名册",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0, 8),
            CornerRadius = new CornerRadius(6)
        };
        confirmBtn.Click += async (_, _) =>
        {
            var extracted = TabularRosterImporter.ExtractStudents(currentSheet, options);
            if (extracted.Count == 0)
            {
                showFeedback("未解析出有效成员姓名，请检查姓名列与数据行范围。");
                return;
            }

            if (replaceExisting)
            {
                var existingByName = roster.Students
                    .GroupBy(st => st.Name, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                foreach (var incoming in extracted)
                {
                    if (existingByName.TryGetValue(incoming.Name, out var old))
                    {
                        incoming.AvatarPath = old.AvatarPath;
                        incoming.CustomAnnouncement = old.CustomAnnouncement;
                        incoming.CustomAudioPath = old.CustomAudioPath;
                    }
                }

                roster.Students = extracted;
                roster.DrawnStudentKeys.Clear();
            }
            else
            {
                var seen = roster.Students.Select(st => st.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var incoming in extracted)
                {
                    if (seen.Add(incoming.Name))
                    {
                        roster.Students.Add(incoming);
                    }
                }
            }

            await Store.SaveRostersAsync(syncDefaultPlainText: roster.RosterId == "default");
            DebugConsoleService.WriteLog(
                LogLevel.Information,
                "FRandom",
                $"区域框选导入「{roster.Name}」：文件={workbook.FileDisplayName}，工作表={currentSheet.Name}，导入 {extracted.Count} 人（{(replaceExisting ? "覆盖" : "追加")}）。");
            CloseDrawer();
            onImported();
            showFeedback($"已从「{workbook.FileDisplayName}」导入 {extracted.Count} 位成员。");
        };

        var colMapGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*"),
            RowDefinitions = RowDefinitions.Parse("Auto,Auto"),
            ColumnSpacing = 10,
            RowSpacing = 8
        };
        colMapGrid.Children.Add(SetRow(SetCol(CreateLabeledField("姓名列（必选）", nameColCombo), 0), 0));
        colMapGrid.Children.Add(SetRow(SetCol(CreateLabeledField("学号 / 编号列", idColCombo), 1), 0));
        colMapGrid.Children.Add(SetRow(SetCol(CreateLabeledField("性别列", genderColCombo), 0), 1));
        colMapGrid.Children.Add(SetRow(SetCol(CreateLabeledField("小组 / 分组列", groupColCombo), 1), 1));

        var rangeRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                firstRowNum,
                new TextBlock { Text = "至", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 },
                lastRowNum,
                new TextBlock { Text = "行", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 }
            }
        };

        PopulateHeaderAndColumnSelectors();
        RefreshPreview();

        OpenDrawer(
            "区域框选导入名册",
            $"{workbook.FileDisplayName} · {workbook.DetectedEncodingLabel}",
            [
                sheetField,
                CreateLabeledField("表头行", headerCombo),
                CreateLabeledField("数据行起止范围", rangeRow),
                new Separator(),
                new TextBlock { Text = "字段列映射", FontSize = 13, FontWeight = FontWeight.SemiBold },
                colMapGrid,
                new Separator(),
                new TextBlock { Text = "区域内容预览（前 5 行）", FontSize = 13, FontWeight = FontWeight.SemiBold },
                previewRowsHost,
                summaryText,
                CreateLabeledField("导入方式", modeCombo),
                confirmBtn
            ]);
    }

    private void OpenBatchAvatarDrawer(ClassRoster roster, Action<string> showFeedback, Action onApplied)
    {
        var currentMatches = new List<FRandomStoreService.BatchAvatarMatchPreview>();
        var previewListPanel = new StackPanel { Spacing = 6 };
        var summaryText = new TextBlock
        {
            FontSize = 12.5,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
            Text = "选择学生头像文件夹或多选图片，系统将按学号或姓名自动匹配并展示缩略图预览。",
            TextWrapping = TextWrapping.Wrap
        };

        var applyBtn = new Button
        {
            Content = "确认应用已选头像",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsEnabled = false,
            Padding = new Thickness(0, 8),
            CornerRadius = new CornerRadius(6)
        };

        void RenderMatchList()
        {
            previewListPanel.Children.Clear();
            var selectedCount = currentMatches.Count(m => m.Selected);
            applyBtn.IsEnabled = selectedCount > 0;

            if (currentMatches.Count == 0)
            {
                summaryText.Text = "未找到可匹配的头像文件。请确保图片文件名包含学生学号或姓名（如 01.png、林清秋.jpg、01_林清秋.png）。";
                return;
            }

            summaryText.Text = $"共匹配到 {currentMatches.Count} / {roster.Students.Count} 位成员（已勾选 {selectedCount} 位），确认后将安全复制到本地头像库。";

            for (var i = 0; i < currentMatches.Count; i++)
            {
                var idx = i;
                var match = currentMatches[idx];
                var cb = new CheckBox
                {
                    IsChecked = match.Selected,
                    VerticalAlignment = VerticalAlignment.Center
                };
                cb.IsCheckedChanged += (_, _) =>
                {
                    currentMatches[idx] = currentMatches[idx] with { Selected = cb.IsChecked == true };
                    var sel = currentMatches.Count(m => m.Selected);
                    applyBtn.IsEnabled = sel > 0;
                    summaryText.Text = $"共匹配到 {currentMatches.Count} / {roster.Students.Count} 位成员（已勾选 {sel} 位），确认后将安全复制到本地头像库。";
                };

                var cropRowBtn = new Button
                {
                    Width = 28,
                    Height = 28,
                    Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(5),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Content = CreateIconText(FluentIcons.EditRegular, 13)
                };
                ToolTip.SetTip(cropRowBtn, "单独裁切这位成员的头像构图");
                cropRowBtn.Click += async (_, _) =>
                {
                    var target = currentMatches[idx];
                    var cropped = await OpenAvatarCropDialogAsync(target.SourceFilePath, target.Student.Name);
                    if (string.IsNullOrWhiteSpace(cropped) || !File.Exists(cropped)) return;
                    currentMatches[idx] = target with
                    {
                        SourceFilePath = cropped,
                        MatchReason = "已裁切"
                    };
                    RenderMatchList();
                };

                var rowGrid = new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,Auto,*,Auto,Auto"),
                    ColumnSpacing = 8
                };
                rowGrid.Children.Add(SetCol(cb, 0));
                rowGrid.Children.Add(SetCol(CreateAvatarCircle(match.Student.Name, match.SourceFilePath, 30), 1));
                rowGrid.Children.Add(SetCol(new StackPanel
                {
                    Spacing = 1,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = $"{match.Student.Id} {match.Student.Name}".Trim(),
                            FontSize = 13,
                            FontWeight = FontWeight.Medium,
                            TextTrimming = TextTrimming.CharacterEllipsis
                        },
                        new TextBlock
                        {
                            Text = match.SourceFileName,
                            FontSize = 11.5,
                            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                            TextTrimming = TextTrimming.CharacterEllipsis
                        }
                    }
                }, 2));
                rowGrid.Children.Add(SetCol(CreateMiniPill(match.MatchReason), 3));
                rowGrid.Children.Add(SetCol(cropRowBtn, 4));

                previewListPanel.Children.Add(new Border
                {
                    Padding = new Thickness(8, 6),
                    CornerRadius = new CornerRadius(7),
                    BorderThickness = new Thickness(1),
                    Background = ResolveBrush("ControlFillColorDefaultBrush", "#FFFFFFFF", "#FF2E2E34"),
                    BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#16000000", "#18FFFFFF"),
                    Child = rowGrid
                });
            }
        }

        var pickFolderBtn = new Button
        {
            Content = "选择头像文件夹...",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        pickFolderBtn.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "选择学生头像文件夹",
                AllowMultiple = false
            });
            if (folders.Count == 0) return;
            var folderPath = folders[0].TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(folderPath)) return;
            var files = FRandomStoreService.EnumerateImagesInFolder(folderPath);
            currentMatches = FRandomStoreService.PreviewBatchAvatarMatches(roster, files);
            RenderMatchList();
        };

        var pickFilesBtn = new Button
        {
            Content = "多选图片文件...",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        pickFilesBtn.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "多选学生头像图片",
                AllowMultiple = true,
                FileTypeFilter = ImageImportFileTypes
            });
            if (files.Count == 0) return;
            var paths = files.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrWhiteSpace(p)).Cast<string>().ToList();
            currentMatches = FRandomStoreService.PreviewBatchAvatarMatches(roster, paths);
            RenderMatchList();
        };

        applyBtn.Click += async (_, _) =>
        {
            var applied = await Store.ApplyBatchAvatarMatchesAsync(roster, currentMatches);
            DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", $"批量应用头像至「{roster.Name}」：成功写入 {applied} 位成员。");
            CloseDrawer();
            onApplied();
            showFeedback($"批量头像匹配完成：已为 {applied} 位成员更新头像。");
        };

        var clearAllBtn = new Button
        {
            Content = "清除当前名单全部头像",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        clearAllBtn.Click += async (_, _) =>
        {
            foreach (var st in roster.Students) st.AvatarPath = null;
            await Store.SaveRostersAsync(syncDefaultPlainText: false);
            CloseDrawer();
            onApplied();
            showFeedback($"已清除「{roster.Name}」的全部成员头像。");
        };

        var pickRow = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*"),
            ColumnSpacing = 8,
            Children =
            {
                SetCol(pickFolderBtn, 0),
                SetCol(pickFilesBtn, 1)
            }
        };

        OpenDrawer(
            "批量头像智能匹配",
            $"目标名单：{roster.Name}（共 {roster.Students.Count} 人）",
            [
                pickRow,
                summaryText,
                previewListPanel,
                applyBtn,
                new Separator(),
                clearAllBtn
            ]);
    }

    private async Task<string?> OpenAvatarCropDialogAsync(string sourcePath, string? memberName)
    {
        var dialog = new AvatarCropDialog(sourcePath, App.CurrentApp.Paths.CacheDirectory, memberName);
        return await dialog.ShowDialog<string?>(this);
    }

    /// <summary>
    /// 创建圆形头像缩略图（无文件锁内存解码；无头像时回退温和的首字圆标）。
    /// </summary>
    private Control CreateAvatarCircle(string? displayName, string? avatarPath, double size)
    {
        if (!string.IsNullOrWhiteSpace(avatarPath) && File.Exists(avatarPath))
        {
            try
            {
                var bytes = File.ReadAllBytes(avatarPath);
                using var ms = new MemoryStream(bytes, writable: false);
                var bmp = new Bitmap(ms);
                return new Border
                {
                    Width = size,
                    Height = size,
                    CornerRadius = new CornerRadius(size / 2.0),
                    ClipToBounds = true,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new Image { Source = bmp, Stretch = Stretch.UniformToFill }
                };
            }
            catch
            {
                // 坏图回退首字圆标。
            }
        }

        var trimmed = (displayName ?? string.Empty).Trim();
        var initial = trimmed.Length > 0 ? trimmed[..1] : "?";
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2.0),
            Background = ResolveBrush("ControlFillColorSecondaryBrush", "#142563EB", "#263B82F6"),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = initial,
                FontSize = Math.Max(11, size * 0.44),
                FontWeight = FontWeight.SemiBold,
                Foreground = ResolveBrush("AccentTextFillColorPrimaryBrush", "#FF2563EB", "#FF93C5FD"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
    }
}
