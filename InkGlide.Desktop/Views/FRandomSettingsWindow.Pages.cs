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
            case "draw-experience":
                BuildDrawExperiencePage(host);
                break;
            case "audio-text":
                BuildAudioTextPage(host);
                break;
            case "verification-history":
                BuildVerificationHistoryPage(host);
                break;
            case "security-orchestration":
                BuildSecurityOrchestrationPage(host);
                break;
            default:
                BuildOverviewPage(host);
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

                    var nameCellContent = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            CreateAvatarCircle(captured.Name, captured.AvatarPath, 24),
                            new TextBlock
                            {
                                Text = captured.Name,
                                FontSize = 13,
                                FontWeight = FontWeight.Medium,
                                TextTrimming = TextTrimming.CharacterEllipsis,
                                VerticalAlignment = VerticalAlignment.Center
                            }
                        }
                    };
                    if (!string.IsNullOrWhiteSpace(captured.CustomAudioPath) && File.Exists(captured.CustomAudioPath))
                    {
                        var audioBadge = CreateIconText(FluentIcons.Speaker2Regular, 12);
                        audioBadge.Opacity = 0.65;
                        ToolTip.SetTip(audioBadge, $"已配置专属音效：{Path.GetFileName(captured.CustomAudioPath)}");
                        nameCellContent.Children.Add(audioBadge);
                    }

                    rowGrid.Children.Add(WrapTableCell(existsCb, 0, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableTextCell(captured.Id, 1, dividerBrush, showRightBorder: true));
                    rowGrid.Children.Add(WrapTableCell(nameCellContent, 2, dividerBrush, showRightBorder: true));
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

        var btnBatchAvatar = CreateBarItemButton(FluentIcons.ImageAddRegular, "批量头像", () =>
            OpenBatchAvatarDrawer(roster, ShowFeedback, () => RenderCurrentPage()));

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
            Children = { btnCurrentRoster, btnRefresh, sep, btnAdd, btnImport, btnBatchAvatar, btnExport }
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
            Content = "从 Excel / CSV / TXT 导入（可视化区域框选）...",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        importFileBtn.Click += async (_, _) =>
            await PickAndOpenTabularImportDrawerAsync(roster, showFeedback, onImported);

        var avatarFolderBtn = new Button
        {
            Content = "批量头像智能匹配（文件夹 / 多图预览）...",
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        avatarFolderBtn.Click += (_, _) =>
            OpenBatchAvatarDrawer(roster, showFeedback, onImported);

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

        var pendingAvatarPath = student.AvatarPath;
        var avatarPreviewHost = new ContentControl
        {
            Content = CreateAvatarCircle(student.Name, pendingAvatarPath, 38)
        };
        var avatarPathLabel = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(pendingAvatarPath) ? "未设置头像" : Path.GetFileName(pendingAvatarPath),
            FontSize = 12,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var pickAvatarBtn = new Button { Content = "选择并裁切", Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(5) };
        var cropAvatarBtn = new Button
        {
            Content = "裁切",
            IsEnabled = !string.IsNullOrWhiteSpace(pendingAvatarPath) && File.Exists(pendingAvatarPath),
            Padding = new Thickness(10, 4),
            CornerRadius = new CornerRadius(5)
        };
        var clearAvatarBtn = new Button { Content = "清除", Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(5) };

        pickAvatarBtn.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择成员专属头像",
                AllowMultiple = false,
                FileTypeFilter = ImageImportFileTypes
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

            var cropped = await OpenAvatarCropDialogAsync(path, nameBox.Text);
            var effective = !string.IsNullOrWhiteSpace(cropped) && File.Exists(cropped) ? cropped : path;
            pendingAvatarPath = effective;
            avatarPreviewHost.Content = CreateAvatarCircle(nameBox.Text, pendingAvatarPath, 38);
            avatarPathLabel.Text = !string.IsNullOrWhiteSpace(cropped) ? $"{Path.GetFileName(path)}（已裁切）" : Path.GetFileName(path);
            cropAvatarBtn.IsEnabled = true;
        };
        cropAvatarBtn.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(pendingAvatarPath) || !File.Exists(pendingAvatarPath)) return;
            var cropped = await OpenAvatarCropDialogAsync(pendingAvatarPath, nameBox.Text);
            if (string.IsNullOrWhiteSpace(cropped) || !File.Exists(cropped)) return;
            pendingAvatarPath = cropped;
            avatarPreviewHost.Content = CreateAvatarCircle(nameBox.Text, pendingAvatarPath, 38);
            avatarPathLabel.Text = "已更新裁切构图";
        };
        clearAvatarBtn.Click += (_, _) =>
        {
            pendingAvatarPath = null;
            avatarPreviewHost.Content = CreateAvatarCircle(nameBox.Text, null, 38);
            avatarPathLabel.Text = "未设置头像";
            cropAvatarBtn.IsEnabled = false;
        };

        var pendingAudioPath = student.CustomAudioPath;
        var audioPathLabel = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(pendingAudioPath) ? "使用全局揭晓音效" : Path.GetFileName(pendingAudioPath),
            FontSize = 12,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var pickAudioBtn = new Button { Content = "选择音频", Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(5) };
        pickAudioBtn.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择成员专属揭晓音效",
                AllowMultiple = false,
                FileTypeFilter = AudioImportFileTypes
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            pendingAudioPath = path;
            audioPathLabel.Text = Path.GetFileName(pendingAudioPath);
        };
        var previewAudioBtn = new Button { Content = "试听", Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(5) };
        previewAudioBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(pendingAudioPath) && File.Exists(pendingAudioPath))
            {
                App.CurrentApp.FRandomAudio.PlayPreview(pendingAudioPath, CurrentSettings.FRandomAudioRevealSfxVolume);
            }
        };
        var clearAudioBtn = new Button { Content = "清除", Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(5) };
        clearAudioBtn.Click += (_, _) =>
        {
            pendingAudioPath = null;
            audioPathLabel.Text = "使用全局揭晓音效";
        };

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

            if (!string.Equals(pendingAvatarPath, student.AvatarPath, StringComparison.OrdinalIgnoreCase))
            {
                await Store.SaveStudentAvatarAsync(roster, student, pendingAvatarPath);
            }

            if (!string.Equals(pendingAudioPath, student.CustomAudioPath, StringComparison.OrdinalIgnoreCase))
            {
                await Store.SaveStudentCustomAudioAsync(roster, student, pendingAudioPath);
            }

            await Store.SaveRostersAsync(syncDefaultPlainText: roster.RosterId == "default");
            CloseDrawer();
            onSaved();
        };

        var avatarRow = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto,Auto,Auto"),
            ColumnSpacing = 6,
            Children =
            {
                SetCol(avatarPreviewHost, 0),
                SetCol(avatarPathLabel, 1),
                SetCol(pickAvatarBtn, 2),
                SetCol(cropAvatarBtn, 3),
                SetCol(clearAvatarBtn, 4)
            }
        };

        var audioRow = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,Auto,Auto,Auto"),
            ColumnSpacing = 6,
            Children =
            {
                SetCol(audioPathLabel, 0),
                SetCol(pickAudioBtn, 1),
                SetCol(previewAudioBtn, 2),
                SetCol(clearAudioBtn, 3)
            }
        };

        OpenDrawer(isNewRecord ? "添加成员" : $"编辑成员 · {student.Name}", $"所属名单：{roster.Name}",
        [
            CreateLabeledField("序号 / 编号", idBox),
            CreateLabeledField("名称", nameBox),
            CreateLabeledField("性别", genderBox),
            CreateLabeledField("分组", groupBox),
            CreateLabeledField("权重（数值越大抽中概率越高）", weightBox),
            CreateLabeledField("专属头像", avatarRow),
            CreateLabeledField("专属揭晓音效（.mp3 / .wav）", audioRow),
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

    // 表格与通用组件构建助手

    private Border BuildCleanTableHeader(string colSpec, params string[] headers)
    {
        var divider = ResolveBrush("DividerStrokeColorDefaultBrush", "#22888888", "#26FFFFFF");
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
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF5C5C5C", "#FFA1A1AA"),
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
            Grid.SetColumn(grid.Children[^1], i);
        }

        return new Border
        {
            CornerRadius = new CornerRadius(5, 5, 0, 0),
            Background = ResolveBrush("SolidBackgroundFillColorSecondaryBrush", "#FFF5F5F5", "#FF2A2A2D"),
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
