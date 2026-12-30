using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Controls;
using InkGlide.Core.Models;
using InkGlide.Desktop.Services;
using InkGlide.FRandom.Engine;
using InkGlide.FRandom.Migration;
using InkGlide.FRandom.Models;
using InkGlide.FRandom.Services;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop.Views;

public sealed partial class FRandomSettingsWindow
{
    private void BuildFullHeightPage(string pageId, Grid host)
    {
        switch (pageId)
        {
            case "rosters":
                BuildFullHeightRostersPage(host);
                break;
            case "pools":
                BuildFullHeightPoolsPage(host);
                break;
        }
    }

    private void BuildPageBody(string pageId, StackPanel host)
    {
        switch (pageId)
        {
            case "overview":
                BuildOverviewPage(host);
                break;
            case "basic":
                BuildBasicPage(host);
                break;
            case "security":
                BuildSecurityPage(host);
                break;
            case "verification":
                BuildVerificationPage(host);
                break;
            case "orchestration":
                BuildOrchestrationPage(host);
                break;
            case "draw-strategy":
                BuildDrawStrategyPage(host);
                break;
            case "presentation":
                BuildPresentationPage(host);
                break;
            case "voice-text":
                BuildVoiceAndTextPage(host);
                break;
            case "quick-float":
                BuildQuickAndFloatPage(host);
                break;
            case "linkage":
                BuildLinkagePage(host);
                break;
            case "history-manage":
                BuildHistoryManagePage(host);
                break;
        }
    }

    // 满高页面 1：成员名单（单行极简命令栏 + 干净满高表格 + 右侧滑出管理/导入/编辑抽屉）

    private void BuildFullHeightRostersPage(Grid host)
    {
        var roster = Store.GetActiveRoster(_selectedRosterId);
        _selectedRosterId = roster.RosterId;

        var layout = new Grid
        {
            RowDefinitions = RowDefinitions.Parse("Auto,Auto,Auto,*"),
            RowSpacing = 10
        };

        layout.Children.Add(SetRow(new TextBlock
        {
            Text = "成员名单",
            FontSize = 26,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 2)
        }, 0));

        var feedbackText = new TextBlock
        {
            FontSize = 12,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
            IsVisible = false
        };
        void ShowFeedback(string msg)
        {
            feedbackText.Text = msg;
            feedbackText.IsVisible = true;
        }

        var tableHost = new Border
        {
            CornerRadius = new CornerRadius(6, 6, 0, 0),
            BorderThickness = new Thickness(1),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#28888888"),
            Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF")
        };

        void RebuildTable()
        {
            var filtered = string.IsNullOrWhiteSpace(_rosterSearchKeyword)
                ? roster.Students
                : roster.Students.Where(st =>
                    st.Name.Contains(_rosterSearchKeyword, StringComparison.OrdinalIgnoreCase) ||
                    st.Id.Contains(_rosterSearchKeyword, StringComparison.OrdinalIgnoreCase) ||
                    st.Group.Contains(_rosterSearchKeyword, StringComparison.OrdinalIgnoreCase) ||
                    st.Gender.Contains(_rosterSearchKeyword, StringComparison.OrdinalIgnoreCase)).ToList();

            const string colSpec = "58,92,1.5*,86,1.1*,76,84,64";
            var outer = new Grid { RowDefinitions = RowDefinitions.Parse("Auto,*") };
            outer.Children.Add(SetRow(BuildCleanTableHeader(
                colSpec,
                "存在", "序号/编号", "名称", "性别", "分组", "权重", "附加设置", "操作"), 0));

            var rowsPanel = new StackPanel { Spacing = 0 };
            if (filtered.Count == 0)
            {
                rowsPanel.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(_rosterSearchKeyword)
                        ? "当前名单暂无成员，点击上方「添加成员」或「导入名单」开始配置。"
                        : "未找到匹配的成员。",
                    FontSize = 13,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 48)
                });
            }
            else
            {
                var dividerBrush = ResolveBrush("DividerStrokeColorDefaultBrush", "#1C888888");
                foreach (var student in filtered.Take(300))
                {
                    var captured = student;
                    var rowGrid = new Grid
                    {
                        ColumnDefinitions = ColumnDefinitions.Parse(colSpec),
                        MinHeight = 40
                    };

                    var existsCb = new CheckBox
                    {
                        IsChecked = captured.IsActive,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    existsCb.IsCheckedChanged += (_, _) =>
                    {
                        var nextVal = existsCb.IsChecked == true;
                        if (captured.IsActive == nextVal) return;
                        captured.IsActive = nextVal;
                        DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", $"成员在册状态变更：{captured.Name} -> {(nextVal ? "在册" : "请假")}");
                        _ = Store.SaveRostersAsync(syncDefaultPlainText: false);
                    };

                    var editBtn = new Button
                    {
                        Width = 32,
                        Height = 30,
                        Padding = new Thickness(0),
                        CornerRadius = new CornerRadius(5),
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Content = CreateIconText(FluentIcons.EditFilled, 14)
                    };
                    ToolTip.SetTip(editBtn, "编辑成员信息与附加设置");
                    editBtn.Click += (_, _) => OpenStudentEditDrawer(roster, captured, RebuildTable);

                    var delBtn = new Button
                    {
                        Width = 32,
                        Height = 30,
                        Padding = new Thickness(0),
                        CornerRadius = new CornerRadius(5),
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = new SolidColorBrush(Color.Parse("#FFE53935")),
                        Content = CreateIconText(FluentIcons.DeleteRegular, 15)
                    };
                    ToolTip.SetTip(delBtn, "删除此成员");
                    delBtn.Click += async (_, _) =>
                    {
                        roster.Students.Remove(captured);
                        DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", $"从名册「{roster.Name}」删除成员：{captured.Name}");
                        await Store.SaveRostersAsync(syncDefaultPlainText: roster.RosterId == "default");
                        RebuildTable();
                    };

                    rowGrid.Children.Add(WrapTableCell(existsCb, 0, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableTextCell(captured.Id, 1, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableTextCell(captured.Name, 2, dividerBrush, showRightBorder: true, FontWeight.Medium));
                    rowGrid.Children.Add(WrapTableTextCell(captured.Gender, 3, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableTextCell(captured.Group, 4, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableTextCell(captured.Weight.ToString("0.##"), 5, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableCell(editBtn, 6, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableCell(delBtn, 7, dividerBrush, showRightBorder: false));

                    rowsPanel.Children.Add(new Border
                    {
                        BorderThickness = new Thickness(0, 0, 0, 1),
                        BorderBrush = dividerBrush,
                        Child = rowGrid
                    });
                }
            }

            outer.Children.Add(SetRow(new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = rowsPanel
            }, 1));

            tableHost.Child = outer;
        }

        // 顶部单行极简命令栏（完全对齐参考图布局）
        var btnCurrentRoster = CreateBarItemButton(FluentIcons.PeopleRegular, roster.Name, () =>
            OpenRosterManagerDrawer(roster, () => RenderCurrentPage()));
        ToolTip.SetTip(btnCurrentRoster, "切换、新建、重命名或绑定当前名单");

        var btnRefresh = CreateBarItemButton(FluentIcons.ArrowSyncRegular, "刷新", () =>
        {
            RebuildTable();
            ShowFeedback($"已刷新「{roster.Name}」，共 {roster.Students.Count} 位成员。");
        });

        var btnAdd = CreateBarItemButton(FluentIcons.AddRegular, "添加成员", () =>
        {
            var nextNum = roster.Students.Count + 1;
            var added = new StudentRecord
            {
                Id = nextNum.ToString("D2"),
                Name = string.Empty,
                Gender = string.Empty,
                Group = string.Empty,
                Weight = 1.0,
                IsActive = true
            };
            OpenStudentEditDrawer(roster, added, RebuildTable, isNewRecord: true);
        });

        var btnImport = CreateBarItemButton(FluentIcons.DocumentRegular, "导入名单", () =>
            OpenRosterImportDrawer(roster, ShowFeedback, () => RenderCurrentPage()));

        var btnExport = CreateBarItemButton(FluentIcons.ArrowDownloadRegular, "导出名单", async () =>
        {
            var save = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = $"导出名单 - {roster.Name}",
                SuggestedFileName = $"{roster.Name}.csv",
                DefaultExtension = "csv"
            });
            var dest = save?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(dest)) return;

            var sb = new StringBuilder();
            sb.AppendLine("编号,姓名,性别,分组,权重,在册");
            foreach (var st in roster.Students)
            {
                sb.AppendLine($"{st.Id},{st.Name},{st.Gender},{st.Group},{st.Weight:0.##},{(st.IsActive ? "是" : "否")}");
            }
            await File.WriteAllTextAsync(dest, sb.ToString(), new UTF8Encoding(true));
            DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", $"已导出名单「{roster.Name}」共 {roster.Students.Count} 人。");
            ShowFeedback($"已导出至 {dest}");
        });

        var filterBox = new TextBox
        {
            Width = 196,
            Height = 30,
            FontSize = 12.5,
            Text = _rosterSearchKeyword,
            PlaceholderText = "筛选成员...",
            VerticalAlignment = VerticalAlignment.Center
        };
        filterBox.TextChanged += (_, _) =>
        {
            var next = filterBox.Text?.Trim() ?? string.Empty;
            if (string.Equals(next, _rosterSearchKeyword, StringComparison.Ordinal)) return;
            _rosterSearchKeyword = next;
            RebuildTable();
        };

        var sep = new Border
        {
            Width = 1,
            Height = 18,
            Margin = new Thickness(4, 0),
            Background = ResolveBrush("DividerStrokeColorDefaultBrush", "#28888888"),
            VerticalAlignment = VerticalAlignment.Center
        };

        var barGrid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
        barGrid.Children.Add(SetCol(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { btnCurrentRoster, btnRefresh, sep, btnAdd, btnImport, btnExport }
        }, 0));
        barGrid.Children.Add(SetCol(filterBox, 1));

        layout.Children.Add(SetRow(new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 5),
            BorderThickness = new Thickness(1),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#28888888"),
            Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF"),
            Child = barGrid
        }, 1));

        layout.Children.Add(SetRow(feedbackText, 2));

        RebuildTable();
        layout.Children.Add(SetRow(tableHost, 3));
        host.Children.Add(layout);
    }

    private void OpenRosterManagerDrawer(ClassRoster currentRoster, Action onChanged)
    {
        var controls = new List<Control>();

        var nameBox = new TextBox { PlaceholderText = "输入新名单名称..." };
        var createBtn = new Button
        {
            Content = "新建名单",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        createBtn.Click += async (_, _) =>
        {
            var title = (nameBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(title)) return;
            var created = new ClassRoster
            {
                RosterId = $"roster-{Guid.NewGuid().ToString("N")[..6]}",
                Name = title
            };
            Store.Rosters.Add(created);
            _selectedRosterId = created.RosterId;
            await Store.SaveRostersAsync(syncDefaultPlainText: false);
            DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", $"新建班级名单：{title}");
            CloseDrawer();
            onChanged();
        };

        var listStack = new StackPanel { Spacing = 6 };
        foreach (var r in Store.Rosters)
        {
            var captured = r;
            var isCurrent = string.Equals(captured.RosterId, currentRoster.RosterId, StringComparison.OrdinalIgnoreCase);
            var isDefault = string.Equals(captured.RosterId, CurrentSettings.FRandomDefaultRosterId, StringComparison.OrdinalIgnoreCase);

            var selectBtn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 8),
                CornerRadius = new CornerRadius(6),
                Classes = { isCurrent ? "accent" : string.Empty },
                Content = $"{captured.Name}（{captured.Students.Count} 人）{(isDefault ? " · 默认" : string.Empty)}"
            };
            if (!isCurrent) selectBtn.Classes.Clear();
            selectBtn.Click += (_, _) =>
            {
                _selectedRosterId = captured.RosterId;
                _rosterSearchKeyword = string.Empty;
                DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", $"切换编辑名单：{captured.Name}");
                CloseDrawer();
                onChanged();
            };
            listStack.Children.Add(selectBtn);
        }

        // 当前名单重命名、设默认、绑定学科与删除
        var renameBox = new TextBox { Text = currentRoster.Name, PlaceholderText = "当前名单名称" };
        var subjectBox = new TextBox
        {
            Text = string.Join("、", currentRoster.BoundSubjects),
            PlaceholderText = "绑定学科，如：数学、物理"
        };
        var saveMetaBtn = new Button
        {
            Content = "保存名称与学科绑定",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        saveMetaBtn.Click += async (_, _) =>
        {
            var nextName = (renameBox.Text ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(nextName)) currentRoster.Name = nextName;
            currentRoster.BoundSubjects = (subjectBox.Text ?? string.Empty)
                .Split([',', '，', '、', ';', '；', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            await Store.SaveRostersAsync(syncDefaultPlainText: false);
            CloseDrawer();
            onChanged();
        };

        var setDefBtn = new Button
        {
            Content = "设为默认名单",
            IsEnabled = !string.Equals(CurrentSettings.FRandomDefaultRosterId, currentRoster.RosterId, StringComparison.OrdinalIgnoreCase),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        setDefBtn.Click += (_, _) =>
        {
            SaveSetting("frandom.defaultRosterId", m => m.FRandomDefaultRosterId = currentRoster.RosterId);
            CloseDrawer();
            onChanged();
        };

        var delRosterBtn = new Button
        {
            Content = "删除当前名单",
            IsEnabled = !string.Equals(currentRoster.RosterId, "default", StringComparison.OrdinalIgnoreCase),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        delRosterBtn.Click += async (_, _) =>
        {
            if (string.Equals(currentRoster.RosterId, "default", StringComparison.OrdinalIgnoreCase)) return;
            Store.Rosters.Remove(currentRoster);
            _selectedRosterId = "default";
            await Store.SaveRostersAsync(syncDefaultPlainText: false);
            CloseDrawer();
            onChanged();
        };

        controls.Add(new TextBlock { Text = "切换当前名单", FontSize = 13, FontWeight = FontWeight.SemiBold });
        controls.Add(listStack);
        controls.Add(new Separator());
        controls.Add(new TextBlock { Text = "当前名单属性", FontSize = 13, FontWeight = FontWeight.SemiBold });
        controls.Add(renameBox);
        controls.Add(subjectBox);
        controls.Add(saveMetaBtn);
        controls.Add(setDefBtn);
        controls.Add(delRosterBtn);
        controls.Add(new Separator());
        controls.Add(new TextBlock { Text = "新建名单", FontSize = 13, FontWeight = FontWeight.SemiBold });
        controls.Add(nameBox);
        controls.Add(createBtn);

        OpenDrawer("名单管理", $"当前：{currentRoster.Name}（共 {Store.Rosters.Count} 份名单）", controls);
    }

    private void OpenRosterImportDrawer(ClassRoster roster, Action<string> showFeedback, Action onImported)
    {
        var pasteBox = new TextBox
        {
            AcceptsReturn = true,
            Height = 148,
            PlaceholderText = "每行输入「姓名」或「编号,姓名,性别,分组」"
        };

        var importPasteBtn = new Button
        {
            Content = "从文本覆盖导入",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        importPasteBtn.Click += async (_, _) =>
        {
            var parsed = FRandomStoreService.ParseTabularOrPlainTextStudents(pasteBox.Text ?? string.Empty);
            if (parsed.Count == 0)
            {
                showFeedback("未解析出有效成员姓名。");
                return;
            }
            roster.Students = parsed;
            roster.DrawnStudentKeys.Clear();
            await Store.SaveRostersAsync(syncDefaultPlainText: roster.RosterId == "default");
            DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", $"粘贴导入「{roster.Name}」共 {parsed.Count} 人。");
            CloseDrawer();
            onImported();
        };

        var importFileBtn = new Button
        {
            Content = "从 CSV / TXT 文件导入...",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        importFileBtn.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择班级名单文件（CSV / TXT）",
                AllowMultiple = false
            });
            if (files.Count == 0) return;
            var path = files[0].TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            var text = await File.ReadAllTextAsync(path);
            var parsed = FRandomStoreService.ParseTabularOrPlainTextStudents(text);
            if (parsed.Count == 0)
            {
                showFeedback("文件中未解析出有效成员姓名。");
                return;
            }
            roster.Students = parsed;
            roster.DrawnStudentKeys.Clear();
            await Store.SaveRostersAsync(syncDefaultPlainText: roster.RosterId == "default");
            CloseDrawer();
            onImported();
        };

        var avatarFolderBtn = new Button
        {
            Content = "批量匹配头像文件夹...",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        avatarFolderBtn.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "选择学生头像文件夹（按学号或姓名自动匹配）",
                AllowMultiple = false
            });
            if (folders.Count == 0) return;
            var folderPath = folders[0].TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(folderPath)) return;
            var matched = await Store.ImportBatchAvatarsAsync(roster, folderPath);
            CloseDrawer();
            showFeedback($"批量头像匹配完成：成功匹配 {matched} 位成员。");
        };

        var legacyBtn = new Button
        {
            Content = "扫描迁入本机旧版名单",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        legacyBtn.Click += async (_, _) =>
        {
            var found = LegacyRosterMigrationScanner.ScanLocalSources();
            if (found.Count == 0)
            {
                showFeedback("未在本机默认目录检测到可迁入的旧版班级名单。");
                return;
            }
            var names = LegacyRosterMigrationScanner.ReadAllNamesReadOnly(found[0]);
            var parsed = FRandomStoreService.ParseTabularOrPlainTextStudents(string.Join(Environment.NewLine, names));
            if (parsed.Count == 0) return;
            roster.Students = parsed;
            roster.DrawnStudentKeys.Clear();
            await Store.SaveRostersAsync(syncDefaultPlainText: roster.RosterId == "default");
            CloseDrawer();
            onImported();
        };

        OpenDrawer("导入名单与头像", $"目标名单：{roster.Name}",
        [
            new TextBlock { Text = "粘贴文本批量导入", FontSize = 13, FontWeight = FontWeight.SemiBold },
            pasteBox,
            importPasteBtn,
            new Separator(),
            new TextBlock { Text = "文件与快捷迁入", FontSize = 13, FontWeight = FontWeight.SemiBold },
            importFileBtn,
            avatarFolderBtn,
            legacyBtn
        ]);
    }

    private void OpenStudentEditDrawer(ClassRoster roster, StudentRecord student, Action onSaved, bool isNewRecord = false)
    {
        var idBox = new TextBox { Text = student.Id, PlaceholderText = "如 01" };
        var nameBox = new TextBox { Text = student.Name, PlaceholderText = "必填，成员姓名" };
        var genderBox = new TextBox { Text = student.Gender, PlaceholderText = "可选，如 男 / 女" };
        var groupBox = new TextBox { Text = student.Group, PlaceholderText = "可选，如 第一组" };
        var weightBox = new TextBox { Text = student.Weight.ToString("0.##"), PlaceholderText = "默认 1" };
        var customSpeakBox = new TextBox { Text = student.CustomAnnouncement ?? string.Empty, PlaceholderText = "留空则使用默认播报文案" };
        var activeCb = new CheckBox { Content = "参与正常抽选（取消勾选即标记为请假/排除）", IsChecked = student.IsActive };

        var saveBtn = new Button
        {
            Content = isNewRecord ? "确认添加" : "保存修改",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        saveBtn.Click += async (_, _) =>
        {
            var trimmedName = (nameBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmedName)) return;

            student.Id = (idBox.Text ?? string.Empty).Trim();
            student.Name = trimmedName;
            student.Gender = (genderBox.Text ?? string.Empty).Trim();
            student.Group = (groupBox.Text ?? string.Empty).Trim();
            student.IsActive = activeCb.IsChecked == true;
            student.CustomAnnouncement = string.IsNullOrWhiteSpace(customSpeakBox.Text) ? null : customSpeakBox.Text.Trim();
            if (double.TryParse(weightBox.Text, out var w) && w > 0)
            {
                student.Weight = Math.Clamp(w, 0.1, 100.0);
            }

            if (isNewRecord)
            {
                roster.Students.Insert(0, student);
                DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", $"向「{roster.Name}」添加成员：{student.Name}");
            }
            else
            {
                DebugConsoleService.WriteLog(LogLevel.Information, "FRandom", $"更新成员信息：{student.Name}");
            }

            await Store.SaveRostersAsync(syncDefaultPlainText: roster.RosterId == "default");
            CloseDrawer();
            onSaved();
        };

        OpenDrawer(isNewRecord ? "添加成员" : $"编辑成员 · {student.Name}", $"所属名单：{roster.Name}",
        [
            CreateLabeledField("序号 / 编号", idBox),
            CreateLabeledField("名称", nameBox),
            CreateLabeledField("性别", genderBox),
            CreateLabeledField("分组", groupBox),
            CreateLabeledField("权重（数值越大抽中概率越高）", weightBox),
            CreateLabeledField("专属语音播报文案", customSpeakBox),
            activeCb,
            saveBtn
        ]);
    }

    // 满高页面 2：抽奖名单

    private void BuildFullHeightPoolsPage(Grid host)
    {
        var pool = Store.GetActivePool(_selectedPoolId);
        _selectedPoolId = pool.PoolId;

        var layout = new Grid
        {
            RowDefinitions = RowDefinitions.Parse("Auto,Auto,*"),
            RowSpacing = 10
        };

        layout.Children.Add(SetRow(new TextBlock
        {
            Text = "抽奖名单",
            FontSize = 26,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 2)
        }, 0));

        var tableHost = new Border
        {
            CornerRadius = new CornerRadius(6, 6, 0, 0),
            BorderThickness = new Thickness(1),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#28888888"),
            Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF")
        };

        void RebuildPoolTable()
        {
            const string colSpec = "1.8*,1.1*,80,96,84,64";
            var outer = new Grid { RowDefinitions = RowDefinitions.Parse("Auto,*") };
            outer.Children.Add(SetRow(BuildCleanTableHeader(
                colSpec,
                "奖品名称", "奖项等级", "权重", "剩余 / 总库存", "编辑", "操作"), 0));

            var rowsPanel = new StackPanel { Spacing = 0 };
            if (pool.Prizes.Count == 0)
            {
                rowsPanel.Children.Add(new TextBlock
                {
                    Text = "当前奖池暂无奖品，点击上方「添加奖品」开始配置。",
                    FontSize = 13,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 48)
                });
            }
            else
            {
                var dividerBrush = ResolveBrush("DividerStrokeColorDefaultBrush", "#1C888888");
                foreach (var prize in pool.Prizes)
                {
                    var captured = prize;
                    var rowGrid = new Grid
                    {
                        ColumnDefinitions = ColumnDefinitions.Parse(colSpec),
                        MinHeight = 40
                    };

                    var editBtn = new Button
                    {
                        Width = 32,
                        Height = 30,
                        Padding = new Thickness(0),
                        CornerRadius = new CornerRadius(5),
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Content = CreateIconText(FluentIcons.EditFilled, 14)
                    };
                    editBtn.Click += (_, _) => OpenPrizeEditDrawer(pool, captured, RebuildPoolTable);

                    var delBtn = new Button
                    {
                        Width = 32,
                        Height = 30,
                        Padding = new Thickness(0),
                        CornerRadius = new CornerRadius(5),
                        Background = Brushes.Transparent,
                        BorderThickness = new Thickness(0),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = new SolidColorBrush(Color.Parse("#FFE53935")),
                        Content = CreateIconText(FluentIcons.DeleteRegular, 15)
                    };
                    delBtn.Click += async (_, _) =>
                    {
                        pool.Prizes.Remove(captured);
                        await Store.SavePoolsAsync();
                        RebuildPoolTable();
                    };

                    rowGrid.Children.Add(WrapTableTextCell(captured.Name, 0, dividerBrush, showRightBorder: true, FontWeight.Medium));
                    rowGrid.Children.Add(WrapTableTextCell(captured.TierLabel, 1, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableTextCell(captured.Weight.ToString("0.##"), 2, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableTextCell($"{captured.RemainingStock} / {captured.TotalStock}", 3, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableCell(editBtn, 4, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableCell(delBtn, 5, dividerBrush, showRightBorder: false));

                    rowsPanel.Children.Add(new Border
                    {
                        BorderThickness = new Thickness(0, 0, 0, 1),
                        BorderBrush = dividerBrush,
                        Child = rowGrid
                    });
                }
            }

            outer.Children.Add(SetRow(new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = rowsPanel
            }, 1));
            tableHost.Child = outer;
        }

        var btnSwitchPool = CreateBarItemButton(FluentIcons.GiftRegular, pool.Name, () =>
            OpenPoolManagerDrawer(pool, () => RenderCurrentPage()));

        var btnAddPrize = CreateBarItemButton(FluentIcons.AddRegular, "添加奖品", () =>
        {
            var created = new LotteryPrize
            {
                Name = $"课堂奖励 {pool.Prizes.Count + 1}",
                TierLabel = "鼓励奖",
                Weight = 1.0,
                TotalStock = 5,
                RemainingStock = 5
            };
            OpenPrizeEditDrawer(pool, created, RebuildPoolTable, isNew: true);
        });

        var btnRestock = CreateBarItemButton(FluentIcons.ArrowResetRegular, "补货重置库存", async () =>
        {
            foreach (var p in pool.Prizes) p.RemainingStock = p.TotalStock;
            await Store.SavePoolsAsync();
            RebuildPoolTable();
        });

        var sep = new Border
        {
            Width = 1,
            Height = 18,
            Margin = new Thickness(4, 0),
            Background = ResolveBrush("DividerStrokeColorDefaultBrush", "#28888888"),
            VerticalAlignment = VerticalAlignment.Center
        };

        layout.Children.Add(SetRow(new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 5),
            BorderThickness = new Thickness(1),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#28888888"),
            Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF"),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Children = { btnSwitchPool, sep, btnAddPrize, btnRestock }
            }
        }, 1));

        RebuildPoolTable();
        layout.Children.Add(SetRow(tableHost, 2));
        host.Children.Add(layout);
    }

    private void OpenPoolManagerDrawer(LotteryPool currentPool, Action onChanged)
    {
        var listStack = new StackPanel { Spacing = 6 };
        foreach (var p in Store.Pools)
        {
            var captured = p;
            var isCurrent = string.Equals(captured.PoolId, currentPool.PoolId, StringComparison.OrdinalIgnoreCase);
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 8),
                CornerRadius = new CornerRadius(6),
                Content = $"{captured.Name}（{captured.Prizes.Count} 项奖品）"
            };
            if (isCurrent) btn.Classes.Add("accent");
            btn.Click += (_, _) =>
            {
                _selectedPoolId = captured.PoolId;
                CloseDrawer();
                onChanged();
            };
            listStack.Children.Add(btn);
        }

        var newNameBox = new TextBox { PlaceholderText = "新奖池名称..." };
        var createBtn = new Button
        {
            Content = "新建奖池",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        createBtn.Click += async (_, _) =>
        {
            var name = (newNameBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name)) return;
            var created = new LotteryPool { PoolId = $"pool-{Guid.NewGuid().ToString("N")[..6]}", Name = name };
            Store.Pools.Add(created);
            _selectedPoolId = created.PoolId;
            await Store.SavePoolsAsync();
            CloseDrawer();
            onChanged();
        };

        OpenDrawer("奖池管理", $"共 {Store.Pools.Count} 个奖池",
        [
            new TextBlock { Text = "切换奖池", FontSize = 13, FontWeight = FontWeight.SemiBold },
            listStack,
            new Separator(),
            new TextBlock { Text = "新建奖池", FontSize = 13, FontWeight = FontWeight.SemiBold },
            newNameBox,
            createBtn
        ]);
    }

    private void OpenPrizeEditDrawer(LotteryPool pool, LotteryPrize prize, Action onSaved, bool isNew = false)
    {
        var nameBox = new TextBox { Text = prize.Name, PlaceholderText = "奖品名称" };
        var tierBox = new TextBox { Text = prize.TierLabel, PlaceholderText = "如 一等奖 / 鼓励奖" };
        var weightBox = new TextBox { Text = prize.Weight.ToString("0.##"), PlaceholderText = "默认 1" };
        var remainBox = new TextBox { Text = prize.RemainingStock.ToString(), PlaceholderText = "剩余库存" };
        var totalBox = new TextBox { Text = prize.TotalStock.ToString(), PlaceholderText = "总库存" };

        var saveBtn = new Button
        {
            Content = isNew ? "确认添加" : "保存修改",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        saveBtn.Click += async (_, _) =>
        {
            var name = (nameBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(name)) return;
            prize.Name = name;
            prize.TierLabel = (tierBox.Text ?? string.Empty).Trim();
            if (double.TryParse(weightBox.Text, out var w) && w > 0) prize.Weight = Math.Clamp(w, 0.1, 100.0);
            if (int.TryParse(totalBox.Text, out var t) && t >= 1) prize.TotalStock = t;
            if (int.TryParse(remainBox.Text, out var r) && r >= 0) prize.RemainingStock = Math.Min(r, prize.TotalStock);

            if (isNew) pool.Prizes.Insert(0, prize);
            await Store.SavePoolsAsync();
            CloseDrawer();
            onSaved();
        };

        OpenDrawer(isNew ? "添加奖品" : $"编辑奖品 · {prize.Name}", $"所属奖池：{pool.Name}",
        [
            CreateLabeledField("奖品名称", nameBox),
            CreateLabeledField("奖项等级", tierBox),
            CreateLabeledField("权重", weightBox),
            CreateLabeledField("剩余库存", remainBox),
            CreateLabeledField("总库存", totalBox),
            saveBtn
        ]);
    }

    // 常规设置页

    private void BuildOverviewPage(StackPanel host)
    {
        var activeRoster = Store.GetActiveRoster();
        var activeCount = activeRoster.Students.Count(s => s.IsActive);
        var drawnSet = activeRoster.DrawnStudentKeys.ToHashSet(StringComparer.Ordinal);
        var remainCount = activeRoster.Students.Count(s => s.IsActive && !drawnSet.Contains(ClassRoster.GetStudentKey(s)));
        var todayLocal = DateTime.Now.Date;
        var todayDraws = Store.History.Count(h => h.TimestampUtc.ToLocalTime().Date == todayLocal);

        var openMainBtn = new Button
        {
            Content = "打开课堂点名",
            Classes = { "accent" },
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6)
        };
        openMainBtn.Click += (_, _) => App.CurrentApp.ShowFRandomWindow("rollcall");

        host.Children.Add(CreateSectionHeader(FluentIcons.PeopleRegular, "当前名册与抽选状态", isFirst: true));
        host.Children.Add(CreateActionExpander(
            FluentIcons.PeopleRegular,
            $"当前名册：{activeRoster.Name}",
            $"共 {Store.Rosters.Count} 份名单 · 在册 {activeCount} 人 · 本轮剩余 {remainCount} 人 · 今日已抽 {todayDraws} 次",
            openMainBtn));

        var editRosterBtn = new Button { Content = "管理名单", Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(6) };
        editRosterBtn.Click += (_, _) => NavigateToPage("rosters");
        host.Children.Add(CreateActionExpander(
            FluentIcons.DocumentRegular,
            "成员名单与抽奖奖池",
            $"当前共 {Store.Pools.Count} 个奖池、累计留存 {Store.History.Count} 条抽选历史记录。",
            editRosterBtn));

        var linkageSummary = App.CurrentApp.FabricBus.IsConnected
            ? (string.IsNullOrWhiteSpace(Coordinator.ActiveSubjectName)
                ? "已连接 ClassFabric，等待课表推送当前学科。"
                : $"已连接 ClassFabric · 当前学科：{Coordinator.ActiveSubjectName}")
            : "当前独立运行（未检测到 ClassFabric），点名与名单功能均正常可用。";

        var openLinkageBtn = new Button { Content = "联动设置", Padding = new Thickness(12, 5), CornerRadius = new CornerRadius(6) };
        openLinkageBtn.Click += (_, _) => NavigateToPage("linkage");
        host.Children.Add(CreateActionExpander(
            FluentIcons.PlugConnectedRegular,
            "ClassFabric 课表联动",
            linkageSummary,
            openLinkageBtn));
    }

    private void BuildBasicPage(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader(FluentIcons.FlashRegular, "常规", isFirst: true));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.FlashRegular,
            "简洁模式",
            "回归点名本质，主窗体侧栏仅保留点名、历史记录与设置入口，隐藏抽奖页面。",
            s.FRandomSimpleModeEnabled,
            v => SaveSetting("frandom.simpleModeEnabled", m => m.FRandomSimpleModeEnabled = v)));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.ArrowMaximizeRegular,
            "点名主窗口置顶",
            "保持 FRandom 点名窗口始终位于普通桌面应用上方。",
            s.FRandomMainWindowTopmost,
            v => SaveSetting("frandom.ui.mainWindowTopmost", m => m.FRandomMainWindowTopmost = v)));

        host.Children.Add(CreateSectionHeader(FluentIcons.PanelLeftFilled, "主界面布局"));

        host.Children.Add(CreateSelectExpander(
            FluentIcons.PanelLeftFilled,
            "控制面板停靠方向",
            "设置点名与抽奖页面中操作按钮栏位于窗口右下角或左下角，方便不同讲台站位。",
            [
                ("right", "右下角（默认）"),
                ("left", "左下角")
            ],
            s.FRandomControlPanelOnLeft ? "left" : "right",
            val => SaveSetting("frandom.ui.controlPanelOnLeft", m => m.FRandomControlPanelOnLeft = val == "left")));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.ArrowResetRegular,
            "显示「重置」按钮",
            "在控制面板顶部提供一键重置本轮进度与清空当前结果按钮。",
            s.FRandomShowResetButton,
            v => SaveSetting("frandom.ui.showResetButton", m => m.FRandomShowResetButton = v)));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.DocumentRegular,
            "显示「查看剩余名单」按钮",
            "随时展开右侧抽屉查看本轮尚未抽到的学生或剩余奖品。",
            s.FRandomShowRemainingButton,
            v => SaveSetting("frandom.ui.showRemainingButton", m => m.FRandomShowRemainingButton = v)));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.InfoRegular,
            "显示底部人数统计",
            "在控制面板底部展示当前名册成员总数与本轮剩余人数。",
            s.FRandomShowCountSummary,
            v => SaveSetting("frandom.ui.showCountSummary", m => m.FRandomShowCountSummary = v)));
    }

    private void BuildSecurityPage(StackPanel host)
    {
        host.Children.Add(CreateSectionHeader(FluentIcons.ShieldLockRegular, "教师身份保护", isFirst: true));

        var hasPwd = Security.HasLocalPasswordConfigured();
        var pwdBox = new TextBox
        {
            Width = 220,
            PasswordChar = '•',
            PlaceholderText = hasPwd ? "输入新口令（留空则清除）" : "设置本地教师口令"
        };
        var statusText = new TextBlock
        {
            FontSize = 12,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
            Text = hasPwd ? "当前已配置本地教师口令。" : "当前未设置本地教师口令。"
        };
        var savePwdBtn = new Button
        {
            Content = "保存口令",
            Classes = { "accent" },
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6)
        };
        savePwdBtn.Click += async (_, _) =>
        {
            await Security.SetLocalPasswordAsync(pwdBox.Text ?? string.Empty);
            var configured = Security.HasLocalPasswordConfigured();
            statusText.Text = configured ? "本地教师口令已更新。" : "已清除本地教师口令。";
            pwdBox.Text = string.Empty;
        };

        host.Children.Add(CreateExpanderWithBody(
            FluentIcons.LockClosedRegular,
            "本地教师口令",
            "用于保护清空历史记录、解锁演示编排等敏感操作；未配置时联机将优先复用 ClassFabric 权限验证。",
            new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { pwdBox, savePwdBtn } },
                    statusText
                }
            },
            isExpanded: true));
    }

    private void BuildVerificationPage(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader(FluentIcons.ShieldCheckmarkRegular, "公平校验配置", isFirst: true));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.ShieldCheckmarkRegular,
            "留存可复核的公平校验凭证",
            "采用「可验证公开透明随机」策略时自动生成确定性校验包，随时支持独立重演核对。",
            s.FRandomProofPlaybackEnabled,
            v => SaveSetting("frandom.verification.proofPlayback", m => m.FRandomProofPlaybackEnabled = v)));

        host.Children.Add(CreateSectionHeader(FluentIcons.HistoryRegular, "近期校验记录"));

        var proofEntries = Store.History.Where(h => h.VerifiableProof is not null || h.IsOrchestrated).Take(20).ToList();
        if (proofEntries.Count == 0)
        {
            host.Children.Add(CreateInfoCard(
                "暂无校验凭证记录。在「抽取设置 → 抽取与公平」中将算法切为「可验证公开透明随机」后进行点名，即可在此独立重演验算。"));
            return;
        }

        foreach (var entry in proofEntries)
        {
            var names = string.Join("、", entry.Items.Select(i => i.DisplayName));
            var timeStr = entry.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

            if (entry.IsOrchestrated || entry.VerifiableProof is null)
            {
                host.Children.Add(CreateActionExpander(
                    FluentIcons.WarningFilled,
                    $"{timeStr} · {names}",
                    "演示编排批次：按透明原则未生成公平校验凭证。",
                    new TextBlock
                    {
                        Text = "演示批次",
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Color.Parse("#FFD97706")),
                        VerticalAlignment = VerticalAlignment.Center
                    }));
                continue;
            }

            var proof = entry.VerifiableProof;
            var detailText = new TextBlock
            {
                Text = $"种子：{proof.SeedHex}\n摘要：{proof.ResultDigestSha256}",
                FontSize = 11.5,
                FontFamily = new FontFamily("Consolas"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280")
            };
            var verifyStatus = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
            var replayBtn = new Button
            {
                Content = "独立重演验算",
                Classes = { "accent" },
                Padding = new Thickness(12, 5),
                CornerRadius = new CornerRadius(6)
            };
            replayBtn.Click += (_, _) =>
            {
                var (ok, detail) = ChaCha20VerifiableEngine.VerifyAndReplay(proof);
                verifyStatus.Text = ok ? $"验算一致：{detail}" : $"验算不一致：{detail}";
                verifyStatus.Foreground = new SolidColorBrush(ok ? Color.Parse("#FF10B981") : Color.Parse("#FFE53935"));
            };

            host.Children.Add(CreateExpanderWithBody(
                FluentIcons.ShieldCheckmarkRegular,
                $"{timeStr} · 抽中：{names}",
                $"摘要 {proof.ResultDigestSha256[..16]}… · 候选 {proof.OrderedCandidateLabels.Count} 人",
                new StackPanel { Spacing = 6, Children = { detailText, verifyStatus } },
                isExpanded: false,
                footer: replayBtn));
        }
    }

    private void BuildOrchestrationPage(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader(FluentIcons.LockClosedRegular, "受控公开课演示编排", isFirst: true));

        if (!_orchestrationSessionUnlocked)
        {
            string[] prompts =
            [
                "确认 1/3：演示编排仅适用于公开课演练等特殊场景，启用期间会按预设顺序出人。",
                "确认 2/3：编排生效期间系统绝不生成虚假的公平校验凭证，且相关配置仅保存于本机。",
                "确认 3/3：请通过教师身份验证以解锁本次会话的演示编排设置。"
            ];
            var step = Math.Clamp(_orchestrationGateStep, 0, 2);
            var pwdBox = new TextBox
            {
                Width = 220,
                PasswordChar = '•',
                PlaceholderText = "输入本地教师口令",
                IsVisible = step == 2 && Security.HasLocalPasswordConfigured()
            };
            var gateFeedback = new TextBlock
            {
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.Parse("#FFE53935"))
            };
            var gateBtn = new Button
            {
                Content = step < 2 ? $"已知晓，继续 ({step + 1}/3)" : "验证身份并解锁",
                Classes = { "accent" },
                Padding = new Thickness(14, 6),
                CornerRadius = new CornerRadius(6)
            };
            gateBtn.Click += async (_, _) =>
            {
                if (_orchestrationGateStep < 2)
                {
                    _orchestrationGateStep++;
                    RenderCurrentPage();
                    return;
                }

                var auth = await Security.TryAuthorizeViaHostAsync(SecurityProtectScope.Orchestration);
                if (!auth.Authorized && auth.NeedLocalPasswordPrompt)
                {
                    if (!Security.VerifyLocalPassword(pwdBox.Text ?? string.Empty))
                    {
                        gateFeedback.Text = "本地教师口令不正确，未解锁。";
                        return;
                    }
                }
                else if (!auth.Authorized)
                {
                    gateFeedback.Text = auth.Message;
                    return;
                }

                _orchestrationSessionUnlocked = true;
                RenderCurrentPage();
            };

            host.Children.Add(CreateExpanderWithBody(
                FluentIcons.LockClosedRegular,
                "演示编排区已锁定",
                "完成三步知情确认与身份验证后即可编辑本地演示方案。",
                new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = prompts[step], FontSize = 13, TextWrapping = TextWrapping.Wrap },
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { pwdBox, gateBtn } },
                        gateFeedback
                    }
                },
                isExpanded: true));
            return;
        }

        host.Children.Add(CreateToggleExpander(
            FluentIcons.LockClosedRegular,
            "启用本地演示编排规则",
            "开启后按下方预设名单顺序出人，并明确标注为演示批次，不生成公平凭证。",
            s.FRandomOrchestrationEnabled,
            v => SaveSetting("frandom.orchestration.enabled", m => m.FRandomOrchestrationEnabled = v, rebuildPage: true)));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.PlugConnectedRegular,
            "按课表学科自动切换演示方案",
            "联机时根据 ClassFabric 当前学科自动匹配对应绑定方案。",
            s.FRandomOrchestrationFollowHostCourse,
            v => SaveSetting("frandom.orchestration.followHostCourse", m => m.FRandomOrchestrationFollowHostCourse = v)));

        var profile = Store.OrchestrationProfiles.FirstOrDefault() ?? new OrchestrationProfile();
        if (Store.OrchestrationProfiles.Count == 0) Store.OrchestrationProfiles.Add(profile);

        var subjectBox = new TextBox { Width = 220, Text = profile.BoundSubjectName ?? string.Empty, PlaceholderText = "绑定学科（留空为通用）" };
        var loopCheck = new CheckBox { Content = "到达末尾后循环演示", IsChecked = profile.LoopSequence };
        var seqBox = new TextBox
        {
            AcceptsReturn = true,
            Height = 116,
            Text = string.Join(Environment.NewLine, profile.OrderedTargetNames),
            PlaceholderText = "每行输入一位按顺序演示的同学姓名"
        };
        var savedMsg = new TextBlock
        {
            FontSize = 12,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var saveBtn = new Button { Content = "保存演示方案", Classes = { "accent" }, Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        saveBtn.Click += async (_, _) =>
        {
            profile.BoundSubjectName = string.IsNullOrWhiteSpace(subjectBox.Text) ? null : subjectBox.Text.Trim();
            profile.LoopSequence = loopCheck.IsChecked == true;
            profile.OrderedTargetNames = (seqBox.Text ?? string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            profile.CursorIndex = 0;
            await Store.SaveOrchestrationProfilesAsync();
            savedMsg.Text = $"已保存 {profile.OrderedTargetNames.Count} 步演示顺序。";
        };

        host.Children.Add(CreateExpanderWithBody(
            FluentIcons.EditFilled,
            "演示顺序编辑",
            $"当前已配置 {profile.OrderedTargetNames.Count} 位目标同学。",
            new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { subjectBox, loopCheck } },
                    seqBox,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { saveBtn, savedMsg } }
                }
            },
            isExpanded: true));
    }

    private void BuildDrawStrategyPage(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader(FluentIcons.SparkleRegular, "抽取节奏与公平策略", isFirst: true));

        host.Children.Add(CreateSelectExpander(
            FluentIcons.PlayFilled,
            "点名滚动动画模式",
            "自动滚动会平滑减速并逐个揭晓；手动启停则持续平稳轮换直至再次点击「停止」。",
            [
                ("0", "自动滚动并定格（默认）"),
                ("1", "手动点击「停止」定格"),
                ("2", "无滚动动画，直接揭晓")
            ],
            s.FRandomAnimationMode.ToString(),
            val => SaveSetting("frandom.ui.animationMode", m => m.FRandomAnimationMode = int.TryParse(val, out var mode) ? mode : 0)));

        host.Children.Add(CreateSelectExpander(
            FluentIcons.SparkleRegular,
            "多人揭晓悬念动效风格",
            "控制点名与抽奖从滚动切换到最终定格时的舞台动效，所有模式均采用等宽槽位避免版面抖动。",
            [
                ("0", "逐个定格上浮（推荐）"),
                ("1", "整体上浮淡入"),
                ("2", "横向微晃定格"),
                ("3", "纯净直接轮换")
            ],
            s.FRandomAnimationStyle.ToString(),
            val => SaveSetting("frandom.ui.animationStyle", m => m.FRandomAnimationStyle = int.TryParse(val, out var style) ? style : 0)));

        host.Children.Add(CreateSelectExpander(
            FluentIcons.PeopleRegular,
            "抽选算法模式",
            "默认采用保底全覆盖加权，既保留课堂悬念又避免个别同学反复被点。",
            [
                (nameof(FRandomAlgorithm.FairWeighted), "公平加权（保底轮换，推荐）"),
                (nameof(FRandomAlgorithm.PureCsprng), "纯真随机"),
                (nameof(FRandomAlgorithm.VerifiableChaCha20), "可验证公开透明随机")
            ],
            s.FRandomAlgorithm.ToString(),
            val => SaveSetting("frandom.randomAlgorithm", m => m.FRandomAlgorithm = Enum.Parse<FRandomAlgorithm>(val))));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.CheckmarkCircleRegular,
            "首轮全班保底覆盖",
            "优先确保全班在册同学都被抽到一次后再开启下一轮。",
            s.FRandomFirstRoundFullCover,
            v => SaveSetting("frandom.fairness.firstRoundFullCover", m => m.FRandomFirstRoundFullCover = v)));

        host.Children.Add(CreateSliderExpander(
            FluentIcons.GaugeRegular,
            "抽中次数最大领先差额",
            "当某位同学被抽次数超出全班最低次数该差额后，自动压低再次抽中权重。",
            1, 5, 1, s.FRandomMaxLeadTiers, "0 次",
            v => SaveSetting("frandom.fairness.maxLeadTiers", m => m.FRandomMaxLeadTiers = (int)Math.Round(v))));

        host.Children.Add(CreateSliderExpander(
            FluentIcons.ArrowSyncRegular,
            "防连续重复冷却轮数",
            "刚被抽中的同学在接下来若干轮内大幅降低再次抽中概率。",
            0, 5, 1, s.FRandomCooldownRounds, "0 轮",
            v => SaveSetting("frandom.fairness.cooldownRounds", m => m.FRandomCooldownRounds = (int)Math.Round(v))));

        host.Children.Add(CreateSelectExpander(
            FluentIcons.ArrowResetRegular,
            "不重复抽选周期",
            "决定已抽中同学何时重新放回待抽候选池。",
            [
                (nameof(FRandomRepeatPolicy.NoRepeatUntilExhausted), "全员抽完一轮后自动重置（默认）"),
                (nameof(FRandomRepeatPolicy.NoRepeatSession), "本次打开期间不重复"),
                (nameof(FRandomRepeatPolicy.NoRepeatPersistent), "跨课持续不重复直至手动重置"),
                (nameof(FRandomRepeatPolicy.AllowRepeat), "每次放回，允许重复")
            ],
            s.FRandomRepeatPolicy.ToString(),
            val => SaveSetting("frandom.repeatPolicy", m => m.FRandomRepeatPolicy = Enum.Parse<FRandomRepeatPolicy>(val))));

        host.Children.Add(CreateSectionHeader(FluentIcons.NumberSymbolRegular, "抽取数字模式默认区间"));

        var minNum = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 99999,
            Increment = 1,
            FormatString = "0",
            Value = s.FRandomNumberRangeMin,
            Width = 110
        };
        var maxNum = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 100000,
            Increment = 1,
            FormatString = "0",
            Value = s.FRandomNumberRangeMax,
            Width = 110
        };
        minNum.ValueChanged += (_, _) =>
        {
            var lo = (int)Math.Round((double)(minNum.Value ?? 1));
            if (lo == CurrentSettings.FRandomNumberRangeMin) return;
            SaveSetting("frandom.number.rangeMin", m =>
            {
                m.FRandomNumberRangeMin = lo;
                if (m.FRandomNumberRangeMax <= lo) m.FRandomNumberRangeMax = lo + 1;
            });
        };
        maxNum.ValueChanged += (_, _) =>
        {
            var hi = (int)Math.Round((double)(maxNum.Value ?? 50));
            if (hi == CurrentSettings.FRandomNumberRangeMax) return;
            SaveSetting("frandom.number.rangeMax", m =>
            {
                m.FRandomNumberRangeMax = Math.Max(m.FRandomNumberRangeMin + 1, hi);
            });
        };

        host.Children.Add(CreateActionExpander(
            FluentIcons.NumberSymbolRegular,
            "默认起止数字范围",
            "在点名页名单下拉中选择「抽取数字」时默认套用的起止区间。",
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    minNum,
                    new TextBlock { Text = "至", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 },
                    maxNum
                }
            }));
    }

    private void BuildPresentationPage(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader(FluentIcons.ColorRegular, "主窗体结果舞台", isFirst: true));

        host.Children.Add(CreateSliderExpander(
            FluentIcons.ZoomInRegular,
            "结果姓名显示字号",
            "控制点名主窗体中央舞台展示抽中姓名时的基准字体大小。",
            24, 96, 2, s.FRandomResultFontSize, "0 pt",
            v => SaveSetting("frandom.ui.resultFontSize", m => m.FRandomResultFontSize = (int)Math.Round(v))));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.NumberSymbolRegular,
            "姓名旁显示序号 / 编号",
            "开启后在结果大字前显示对应编号（如 01 张明）；关闭则仅显示姓名。",
            s.FRandomShowIdInStage,
            v => SaveSetting("frandom.ui.showIdInStage", m => m.FRandomShowIdInStage = v)));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.GridRegular,
            "使用卡片样式包裹结果",
            "开启后为每位抽中同学加上圆角边框底板；关闭则保持极简大字排布。",
            s.FRandomResultCardStyle,
            v => SaveSetting("frandom.ui.resultCardStyle", m => m.FRandomResultCardStyle = v)));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.ImageAddRegular,
            "在结果中展示学生头像",
            "配合「成员名单 → 导入名单」中的批量头像匹配，抽中时同时呈现头像。",
            s.FRandomBatchAvatarEnabled,
            v => SaveSetting("frandom.batchAvatarEnabled", m => m.FRandomBatchAvatarEnabled = v)));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.InfoRegular,
            "在结果下方展示分组与性别标签",
            "在主舞台姓名下方附带展示同学的小组与性别信息。",
            s.FRandomShowStudentTags,
            v => SaveSetting("frandom.ui.showStudentTags", m => m.FRandomShowStudentTags = v)));

        host.Children.Add(CreateSectionHeader(FluentIcons.SparkleRegular, "闪抽浮窗与全屏大幕"));

        host.Children.Add(CreateSelectExpander(
            FluentIcons.TargetRegular,
            "闪抽与外部结果呈现方式",
            "控制批注栏闪抽、托盘闪抽与外部触发时的屏幕呈现方式，主窗体内点名默认直接在舞台揭晓。",
            [
                (nameof(FRandomResultDisplayMode.FloatingCard), "轻量悬浮结果卡片（默认）"),
                (nameof(FRandomResultDisplayMode.FullscreenGrid), "全屏网格逐个点亮"),
                (nameof(FRandomResultDisplayMode.FullscreenText), "全屏流式大字打字机"),
                (nameof(FRandomResultDisplayMode.InlineOnly), "仅在点名窗口内显示")
            ],
            s.FRandomResultDisplayMode.ToString(),
            val => SaveSetting("frandom.result.displayMode", m => m.FRandomResultDisplayMode = Enum.Parse<FRandomResultDisplayMode>(val))));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.FullScreenMaximizeRegular,
            "主窗体内点名时启用全屏大幕",
            "默认关闭以保持讲台画面专注；开启后在主窗体点击开始将由全屏大幕直接接管滚动与揭晓，不再重复播放两遍。",
            s.FRandomFullscreenOnMainWindow,
            v => SaveSetting("frandom.ui.fullscreenOnMainWindow", m => m.FRandomFullscreenOnMainWindow = v)));

        var previewBtn = new Button
        {
            Content = "预览当前效果",
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6)
        };
        previewBtn.Click += (_, _) =>
        {
            var roster = Store.GetActiveRoster();
            var poolNames = roster.Students.Where(st => st.IsActive).Select(st => st.Name).ToList();
            if (poolNames.Count == 0)
            {
                poolNames = ["林清秋", "周明远", "陈知行", "许嘉禾", "沈星遥", "陆子墨", "苏晚晴", "顾言澈"];
            }

            var pickCount = Math.Min(3, poolNames.Count);
            var previewItems = poolNames.Take(pickCount).Select((name, idx) => new DrawPickedItem(
                DisplayName: name,
                StudentId: (idx + 1).ToString("D2"),
                Group: $"第 {(idx % 3) + 1} 组",
                Gender: idx % 2 == 0 ? "男" : "女")).ToList();

            var sampleEntry = new DrawHistoryEntry
            {
                Mode = FRandomDrawMode.RollCall,
                SourceName = roster.Name,
                AlgorithmLabel = "预览模式",
                Items = previewItems
            };

            var sampleAnnouncement = $"有请 {string.Join("、", previewItems.Select(i => i.DisplayName))} 同学回答问题！";
            App.CurrentApp.PresentFRandomResult(
                sampleEntry,
                sampleAnnouncement,
                poolNames,
                remainingCount: Math.Max(0, poolNames.Count - pickCount),
                totalCount: poolNames.Count,
                forcePreview: true);
        };
        host.Children.Add(CreateActionExpander(
            FluentIcons.EyeRegular,
            "预览结果通知窗口",
            "立即按上方所选的呈现方式（悬浮卡片 / 全屏网格 / 全屏大字）演示一次效果。",
            previewBtn));

        host.Children.Add(CreateSelectExpander(
            FluentIcons.AppsRegular,
            "悬浮结果卡片停靠位置",
            "自动避让顶部课表岛条，防止遮挡课堂关键信息。",
            [
                (nameof(ScreenNineGridPosition.TopCenter), "顶部居中（默认）"),
                (nameof(ScreenNineGridPosition.TopLeft), "屏幕左上角"),
                (nameof(ScreenNineGridPosition.TopRight), "屏幕右上角"),
                (nameof(ScreenNineGridPosition.MiddleCenter), "屏幕正中"),
                (nameof(ScreenNineGridPosition.BottomCenter), "底部居中")
            ],
            s.FRandomResultCardPosition.ToString(),
            val => SaveSetting("frandom.result.cardPosition", m => m.FRandomResultCardPosition = Enum.Parse<ScreenNineGridPosition>(val))));

        host.Children.Add(CreateSliderExpander(
            FluentIcons.ClockRegular,
            "悬浮卡片自动关闭时间",
            "设为 0 秒时保持显示，直至手动关闭或按 Esc。",
            0, 30, 1, s.FRandomResultAutoCloseSec, "0 秒",
            v => SaveSetting("frandom.result.autoCloseSec", m => m.FRandomResultAutoCloseSec = (int)Math.Round(v))));

        host.Children.Add(CreateSliderExpander(
            FluentIcons.TimerRegular,
            "全屏滚动揭晓时长",
            "控制全屏点名滚动减速直至定格的悬念时长。",
            500, 5000, 100, s.FRandomResultFullscreenRollMs, "0 ms",
            v => SaveSetting("frandom.result.fullscreenRollMs", m => m.FRandomResultFullscreenRollMs = (int)Math.Round(v))));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.PlugConnectedRegular,
            "同步推送至 ClassFabric 顶部岛条",
            "抽中结果同时通过课表顶部岛条柔和提示。",
            s.FRandomResultPushToHostIsland,
            v => SaveSetting("frandom.result.pushToHostIsland", m => m.FRandomResultPushToHostIsland = v)));
    }

    private void BuildVoiceAndTextPage(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader(FluentIcons.Speaker2Regular, "语音播报与音效", isFirst: true));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.Speaker2Regular,
            "开启抽中结果语音播报",
            "点名或抽奖揭晓后自动朗读抽中姓名与播报文案。",
            s.FRandomVoiceEnabled,
            v => SaveSetting("frandom.voice.enabled", m => m.FRandomVoiceEnabled = v)));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.PlugConnectedRegular,
            "联机时优先复用 ClassFabric 语音引擎",
            "与课表提醒音色保持一致，离线时自动回退至本机系统语音。",
            s.FRandomVoicePreferHostSpeech,
            v => SaveSetting("frandom.voice.preferHostSpeech", m => m.FRandomVoicePreferHostSpeech = v)));

        host.Children.Add(CreateSliderExpander(
            FluentIcons.GaugeRegular,
            "本地语音朗读语速",
            "使用系统离线语音时的播报速率倍率。",
            0.5, 2.0, 0.1, s.FRandomVoiceLocalVoiceRate, "0.0×",
            v => SaveSetting("frandom.voice.localVoiceRate", m => m.FRandomVoiceLocalVoiceRate = v)));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.SparkleRegular,
            "播放揭晓提示音效",
            "在点名或抽奖定格时播放轻柔提示音。",
            s.FRandomAudioBgmEnabled,
            v => SaveSetting("frandom.audio.bgmEnabled", m => m.FRandomAudioBgmEnabled = v)));

        host.Children.Add(CreateSectionHeader(FluentIcons.DocumentRegular, "趣味播报文案库"));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.EditFilled,
            "启用自定义趣味播报文案",
            "开启后按下方模板组合朗读文案，支持占位符 {name}、{id}、{group}、{prize}。",
            s.FRandomVoiceTextLibraryEnabled,
            v => SaveSetting("frandom.voice.textLibraryEnabled", m => m.FRandomVoiceTextLibraryEnabled = v)));

        var rollCallBox = new TextBox
        {
            AcceptsReturn = true,
            Height = 96,
            Text = string.Join(Environment.NewLine, Store.TextLibrary.RollCallTemplates),
            PlaceholderText = "点名播报文案（每行一条），如：有请 {name} 同学回答问题！"
        };
        var lotteryBox = new TextBox
        {
            AcceptsReturn = true,
            Height = 76,
            Text = string.Join(Environment.NewLine, Store.TextLibrary.LotteryTemplates),
            PlaceholderText = "抽奖播报文案（每行一条），如：恭喜抽中 {prize}！"
        };
        var seqCheck = new CheckBox
        {
            Content = "按顺序轮播文案（取消勾选则随机选取）",
            IsChecked = Store.TextLibrary.UseSequentialOrder
        };
        var libStatus = new TextBlock
        {
            FontSize = 12,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var saveLibBtn = new Button
        {
            Content = "保存文案库",
            Classes = { "accent" },
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6)
        };
        saveLibBtn.Click += async (_, _) =>
        {
            Store.TextLibrary.UseSequentialOrder = seqCheck.IsChecked == true;
            Store.TextLibrary.RollCallTemplates = (rollCallBox.Text ?? string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            Store.TextLibrary.LotteryTemplates = (lotteryBox.Text ?? string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            await Store.SaveTextLibraryAsync();
            libStatus.Text = $"已保存 {Store.TextLibrary.RollCallTemplates.Count} 条点名文案与 {Store.TextLibrary.LotteryTemplates.Count} 条抽奖文案。";
        };

        host.Children.Add(CreateExpanderWithBody(
            FluentIcons.DocumentRegular,
            "编辑播报模板",
            $"当前包含 {Store.TextLibrary.RollCallTemplates.Count} 条点名模板与 {Store.TextLibrary.LotteryTemplates.Count} 条抽奖模板。",
            new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "点名文案模板", FontSize = 12.5, FontWeight = FontWeight.Medium },
                    rollCallBox,
                    new TextBlock { Text = "抽奖文案模板", FontSize = 12.5, FontWeight = FontWeight.Medium, Margin = new Thickness(0, 4, 0, 0) },
                    lotteryBox,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { seqCheck, saveLibBtn, libStatus } }
                }
            },
            isExpanded: true));
    }

    private void BuildQuickAndFloatPage(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader(FluentIcons.FlashRegular, "批注栏极速闪抽", isFirst: true));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.FlashRegular,
            "批注栏长按「点名」弹出滑轨闪抽",
            "长按桌面批注栏的点名按钮，左右滑动选择 1–6 人松手即刻揭晓。",
            s.FRandomLongPressSlideQuickPick,
            v => SaveSetting("frandom.longPressSlideQuickPick", m => m.FRandomLongPressSlideQuickPick = v)));

        host.Children.Add(CreateSliderExpander(
            FluentIcons.TimerRegular,
            "闪抽防误触连点间隔",
            "避免触控大屏手抖双击连续触发两次闪抽。",
            0, 3000, 100, s.FRandomQuickPickDebounceMs, "0 ms",
            v => SaveSetting("frandom.quickPickDebounceMs", m => m.FRandomQuickPickDebounceMs = (int)Math.Round(v))));

        host.Children.Add(CreateSectionHeader(FluentIcons.TargetRegular, "独立迷你点名悬浮窗"));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.AppsRegular,
            "显示独立迷你点名悬浮窗",
            "默认关闭以保持桌面清爽；纯点名场景可单独开启贴边悬浮入口。",
            s.FRandomStandaloneFloatWindow,
            v => SaveSetting("frandom.standaloneFloatWindow", m => m.FRandomStandaloneFloatWindow = v)));

        host.Children.Add(CreateSliderExpander(
            FluentIcons.ColorRegular,
            "迷你悬浮窗不透明度",
            "调节独立迷你悬浮窗在桌面上的透明程度。",
            0.4, 1.0, 0.05, s.FRandomStandaloneFloatOpacity, "0%",
            v => SaveSetting("frandom.standaloneFloatOpacity", m => m.FRandomStandaloneFloatOpacity = v)));
    }

    private void BuildLinkagePage(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader(FluentIcons.PlugConnectedRegular, "ClassFabric 课表联动", isFirst: true));

        var statusDesc = App.CurrentApp.FabricBus.IsConnected
            ? $"已连接 ClassFabric · 当前学科：{(string.IsNullOrWhiteSpace(Coordinator.ActiveSubjectName) ? "课间或未排课" : Coordinator.ActiveSubjectName)}"
            : "当前未检测到运行中的 ClassFabric，本地所有点名功能均正常可用。";
        host.Children.Add(CreateInfoCard(statusDesc));

        host.Children.Add(CreateToggleExpander(
            FluentIcons.ArrowSyncRegular,
            "按当前上课学科自动切换名册",
            "联机时根据课表当前学科，自动切换已绑定该学科的班级或分层名单。",
            s.FRandomFollowHostSubject,
            v => SaveSetting("frandom.linkage.followHostSubject", m => m.FRandomFollowHostSubject = v)));

        host.Children.Add(CreateSelectExpander(
            FluentIcons.ShieldLockRegular,
            "课间休息时的点名限制",
            "防止下课期间学生随意点击大屏刷抽人记录。",
            [
                (nameof(BreakDrawPolicy.Allow), "允许课间正常点名"),
                (nameof(BreakDrawPolicy.BlockWithToast), "课间禁用并柔和提示"),
                (nameof(BreakDrawPolicy.RequireAuth), "课间需要教师验证")
            ],
            s.FRandomDrawPolicyInBreak.ToString(),
            val => SaveSetting("frandom.linkage.drawPolicyInBreak", m => m.FRandomDrawPolicyInBreak = Enum.Parse<BreakDrawPolicy>(val))));
    }

    private void BuildHistoryManagePage(StackPanel host)
    {
        var s = CurrentSettings;
        host.Children.Add(CreateSectionHeader(FluentIcons.HistoryRegular, "历史留存与维护", isFirst: true));

        host.Children.Add(CreateSliderExpander(
            FluentIcons.ClockRegular,
            "历史记录保留天数",
            "超过设定天数的抽选记录将自动滚动清理。",
            30, 3650, 30, s.FRandomHistoryRetentionDays, "0 天",
            v => SaveSetting("frandom.history.retentionDays", m => m.FRandomHistoryRetentionDays = (int)Math.Round(v))));

        var exportStatus = new TextBlock
        {
            FontSize = 12,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
            IsVisible = false
        };

        var exportBtn = new Button
        {
            Content = "导出 CSV 报表",
            Classes = { "accent" },
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6)
        };
        exportBtn.Click += async (_, _) =>
        {
            var save = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出 FRandom 抽选历史",
                SuggestedFileName = $"FRandom-History-{DateTime.Now:yyyyMMdd}.csv",
                DefaultExtension = "csv"
            });
            var dest = save?.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(dest))
            {
                await Store.ExportHistoryCsvAsync(dest);
                exportStatus.Text = $"已导出至 {dest}";
                exportStatus.IsVisible = true;
            }
        };

        host.Children.Add(CreateActionExpander(
            FluentIcons.ArrowDownloadRegular,
            "导出抽选历史报表",
            $"当前共留存 {Store.History.Count} 条点名、闪抽与抽奖记录。",
            exportBtn));

        var clearBtn = new Button
        {
            Content = "清空全部历史",
            Padding = new Thickness(14, 6),
            CornerRadius = new CornerRadius(6)
        };
        clearBtn.Click += async (_, _) =>
        {
            var auth = await Security.TryAuthorizeViaHostAsync(SecurityProtectScope.ClearHistory);
            if (!auth.Authorized)
            {
                exportStatus.Text = auth.Message;
                exportStatus.IsVisible = true;
                return;
            }
            await Store.ClearHistoryAsync();
            exportStatus.Text = "已清空全部抽选历史记录。";
            exportStatus.IsVisible = true;
            RenderCurrentPage();
        };

        host.Children.Add(CreateActionExpander(
            FluentIcons.DeleteRegular,
            "清空历史记录",
            "清空后无法恢复；若已配置安全保护，将先要求教师授权。",
            clearBtn));

        host.Children.Add(exportStatus);
    }

    // 表格与 Fluent 2 组件构建助手

    private Border BuildCleanTableHeader(string colSpec, params string[] headers)
    {
        var divider = ResolveBrush("DividerStrokeColorDefaultBrush", "#22888888");
        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse(colSpec), MinHeight = 36 };
        for (var i = 0; i < headers.Length; i++)
        {
            grid.Children.Add(new Border
            {
                BorderThickness = new Thickness(0, 0, i < headers.Length - 1 ? 1 : 0, 0),
                BorderBrush = divider,
                Padding = new Thickness(12, 8),
                Child = new TextBlock
                {
                    Text = headers[i],
                    FontSize = 12,
                    FontWeight = FontWeight.Medium,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF5C5C5C"),
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
            Grid.SetColumn(grid.Children[^1], i);
        }

        return new Border
        {
            CornerRadius = new CornerRadius(5, 5, 0, 0),
            Background = ResolveBrush("SolidBackgroundFillColorSecondaryBrush", "#FFF5F5F5"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = divider,
            Child = grid
        };
    }

    private static Border WrapTableCell(Control content, int col, IBrush dividerBrush, bool showRightBorder)
    {
        var cell = new Border
        {
            BorderThickness = new Thickness(0, 0, showRightBorder ? 1 : 0, 0),
            BorderBrush = dividerBrush,
            Padding = new Thickness(6, 4),
            Child = content
        };
        Grid.SetColumn(cell, col);
        return cell;
    }

    private static Border WrapTableTextCell(string? text, int col, IBrush dividerBrush, bool showRightBorder, FontWeight? weight = null)
    {
        var tb = new TextBlock
        {
            Text = text ?? string.Empty,
            FontSize = 13,
            FontWeight = weight ?? FontWeight.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var cell = new Border
        {
            BorderThickness = new Thickness(0, 0, showRightBorder ? 1 : 0, 0),
            BorderBrush = dividerBrush,
            Padding = new Thickness(12, 8),
            Child = tb
        };
        Grid.SetColumn(cell, col);
        return cell;
    }

    private static Button CreateBarItemButton(string iconGlyph, string label, Action onClick)
    {
        var btn = new Button
        {
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    CreateIconText(iconGlyph, 14),
                    new TextBlock { Text = label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static Button CreateBarItemButton(string iconGlyph, string label, Func<Task> onClickAsync)
    {
        var btn = new Button
        {
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    CreateIconText(iconGlyph, 14),
                    new TextBlock { Text = label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        btn.Click += async (_, _) => await onClickAsync();
        return btn;
    }

    private StackPanel CreateLabeledField(string label, Control input) => new()
    {
        Spacing = 4,
        Children =
        {
            new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280")
            },
            input
        }
    };

    private StackPanel CreateSectionHeader(string iconGlyph, string title, bool isFirst = false) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 7,
        Margin = new Thickness(2, isFirst ? 2 : 16, 0, 4),
        Children =
        {
            CreateIconText(iconGlyph, 14),
            new TextBlock
            {
                Text = title,
                FontSize = 13.5,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            }
        }
    };

    private FASettingsExpander CreateToggleExpander(
        string iconGlyph,
        string header,
        string description,
        bool currentValue,
        Action<bool> onChanged)
    {
        var toggle = new ToggleSwitch
        {
            IsChecked = currentValue,
            OnContent = string.Empty,
            OffContent = string.Empty
        };
        toggle.IsCheckedChanged += (_, _) =>
        {
            var next = toggle.IsChecked == true;
            if (next != currentValue)
            {
                currentValue = next;
                onChanged(next);
            }
        };
        return new FASettingsExpander
        {
            Header = header,
            Description = description,
            IconSource = CreateNavIconSource(iconGlyph),
            Footer = toggle
        };
    }

    private FASettingsExpander CreateSelectExpander(
        string iconGlyph,
        string header,
        string description,
        IReadOnlyList<(string Key, string Label)> options,
        string currentKey,
        Action<string> onChanged)
    {
        var combo = new ComboBox { MinWidth = 176 };
        var selectedIdx = 0;
        for (var i = 0; i < options.Count; i++)
        {
            combo.Items.Add(new ComboBoxItem { Content = options[i].Label, Tag = options[i].Key });
            if (string.Equals(options[i].Key, currentKey, StringComparison.OrdinalIgnoreCase))
            {
                selectedIdx = i;
            }
        }
        combo.SelectedIndex = selectedIdx;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: string key } && !string.Equals(key, currentKey, StringComparison.OrdinalIgnoreCase))
            {
                currentKey = key;
                onChanged(key);
            }
        };

        return new FASettingsExpander
        {
            Header = header,
            Description = description,
            IconSource = CreateNavIconSource(iconGlyph),
            Footer = combo
        };
    }

    private FASettingsExpander CreateSliderExpander(
        string iconGlyph,
        string header,
        string description,
        double min,
        double max,
        double step,
        double current,
        string format,
        Action<double> onChanged)
    {
        var clamped = Math.Clamp(current, min, max);
        var valueText = new TextBlock
        {
            Text = clamped.ToString(format),
            FontSize = 12.5,
            MinWidth = 54,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280")
        };
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            TickFrequency = step,
            IsSnapToTickEnabled = true,
            Value = clamped,
            Width = 148,
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property == Slider.ValueProperty && Math.Abs(slider.Value - clamped) > 0.0001)
            {
                clamped = slider.Value;
                valueText.Text = slider.Value.ToString(format);
                onChanged(slider.Value);
            }
        };

        return new FASettingsExpander
        {
            Header = header,
            Description = description,
            IconSource = CreateNavIconSource(iconGlyph),
            Footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { valueText, slider }
            }
        };
    }

    private FASettingsExpander CreateActionExpander(
        string iconGlyph,
        string header,
        string description,
        Control footer) => new()
    {
        Header = header,
        Description = description,
        IconSource = CreateNavIconSource(iconGlyph),
        Footer = footer
    };

    private FASettingsExpander CreateExpanderWithBody(
        string iconGlyph,
        string header,
        string description,
        Control bodyContent,
        bool isExpanded,
        Control? footer = null)
    {
        var exp = new FASettingsExpander
        {
            Header = header,
            Description = description,
            IconSource = CreateNavIconSource(iconGlyph),
            Footer = footer,
            IsExpanded = isExpanded
        };
        exp.Items.Add(new FASettingsExpanderItem { Content = bodyContent });
        return exp;
    }

    private Border CreateInfoCard(string message) => new()
    {
        Classes = { "settings-card" },
        Child = new TextBlock
        {
            Text = message,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280")
        }
    };

    private static T SetCol<T>(T control, int col) where T : Control
    {
        Grid.SetColumn(control, col);
        return control;
    }

    private static T SetRow<T>(T control, int row) where T : Control
    {
        Grid.SetRow(control, row);
        return control;
    }
}
