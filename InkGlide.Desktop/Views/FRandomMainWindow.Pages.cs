using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;
using InkGlide.FRandom.Engine;
using InkGlide.FRandom.Migration;
using InkGlide.FRandom.Models;
using InkGlide.FRandom.Services;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 课堂点名与计时主窗体 8 个功能模块的具体页面构建与交互逻辑。
/// </summary>
public sealed partial class FRandomMainWindow
{
    private void BuildFRandomTabBody(string tabId, StackPanel host)
    {
        switch (tabId)
        {
            case "rollcall":
                BuildRollCallTab(host);
                break;
            case "quickdraw":
                BuildQuickDrawTab(host);
                break;
            case "lottery":
                BuildLotteryTab(host);
                break;
            case "randomnum":
                BuildRandomNumberTab(host);
                break;
            case "timer":
                BuildTimerTab(host);
                break;
            case "history":
                BuildHistoryTab(host);
                break;
            case "proof":
                BuildProofPlaybackTab(host);
                break;
            case "orchestration":
                BuildOrchestrationAndTextLibTab(host);
                break;
        }
    }

    // 课堂点名

    private void BuildRollCallTab(StackPanel host)
    {
        var roster = Store.GetActiveRoster(_selectedRosterId);
        _selectedRosterId = roster.RosterId;
        var isSimple = App.CurrentApp.SettingsService.Current.FRandomSimpleModeEnabled;
        var activeStudents = roster.Students.Where(s => s.IsActive).ToList();
        var drawnSet = roster.DrawnStudentKeys.ToHashSet(StringComparer.Ordinal);
        var remainingCount = activeStudents.Count(s => !drawnSet.Contains(ClassRoster.GetStudentKey(s)));
        var drawnCount = Math.Max(0, activeStudents.Count - remainingCount);
        var algoLabel = App.CurrentApp.SettingsService.Current.FRandomAlgorithm switch
        {
            FRandomAlgorithm.FairWeighted => "公平加权轮换",
            FRandomAlgorithm.PureCsprng => "纯真随机",
            FRandomAlgorithm.VerifiableChaCha20 => "公开透明可验证随机",
            _ => "公平轮换"
        };

        host.Children.Add(CreatePageHeader("课堂随机点名",
            $"当前名册：{roster.Name} · 在册 {activeStudents.Count} 人 · 本轮剩余 {remainingCount} 人 · {algoLabel}"));

        // 主舞台卡片
        var stageStack = new StackPanel { Spacing = 16 };

        // 顶部筛选条与本轮进度条
        if (!isSimple)
        {
            var topGrid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
            var filterRow = new WrapPanel { Orientation = Orientation.Horizontal };

            var rosterCombo = new ComboBox { MinWidth = 152, Margin = new Thickness(0, 0, 8, 4) };
            for (var i = 0; i < Store.Rosters.Count; i++)
            {
                rosterCombo.Items.Add(new ComboBoxItem { Content = Store.Rosters[i].Name, Tag = Store.Rosters[i].RosterId });
                if (string.Equals(Store.Rosters[i].RosterId, roster.RosterId, StringComparison.OrdinalIgnoreCase))
                {
                    rosterCombo.SelectedIndex = i;
                }
            }
            rosterCombo.SelectionChanged += (_, _) =>
            {
                if (rosterCombo.SelectedItem is ComboBoxItem { Tag: string rid } && rid != _selectedRosterId)
                {
                    _selectedRosterId = rid;
                    _selectedGroup = "全部";
                    _selectedGender = "全部";
                    RenderActivePage();
                }
            };

            var groups = new List<string> { "全部" };
            groups.AddRange(roster.Students.Select(s => s.Group).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.OrdinalIgnoreCase));
            var groupCombo = CreateSimpleStringCombo(groups, _selectedGroup, val =>
            {
                _selectedGroup = val;
                RenderActivePage();
            });
            groupCombo.Margin = new Thickness(0, 0, 8, 4);

            var genders = new List<string> { "全部", "男", "女" };
            var genderCombo = CreateSimpleStringCombo(genders, _selectedGender, val =>
            {
                _selectedGender = val;
                RenderActivePage();
            });
            genderCombo.Margin = new Thickness(0, 0, 8, 4);

            filterRow.Children.Add(rosterCombo);
            filterRow.Children.Add(groupCombo);
            filterRow.Children.Add(genderCombo);
            topGrid.Children.Add(filterRow);

            var progressBadge = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 4),
                Background = new SolidColorBrush(Color.Parse("#1A2563EB")),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = activeStudents.Count > 0 ? $"本轮进度 {drawnCount} / {activeStudents.Count}" : "暂无在册学生",
                    FontSize = 12,
                    FontWeight = FontWeight.Medium,
                    Foreground = new SolidColorBrush(Color.Parse("#FF2563EB"))
                }
            };
            topGrid.Children.Add(SetCol(progressBadge, 1));
            stageStack.Children.Add(topGrid);
        }

        // 本轮覆盖细进度条
        stageStack.Children.Add(new ProgressBar
        {
            Height = 4,
            Minimum = 0,
            Maximum = Math.Max(1, activeStudents.Count),
            Value = drawnCount,
            CornerRadius = new CornerRadius(2)
        });

        // 中央揭晓展示区
        var resultStage = new Border
        {
            MinHeight = 124,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(20, 18),
            Background = new SolidColorBrush(Color.Parse("#0E888888")),
            BorderBrush = new SolidColorBrush(Color.Parse("#1F888888")),
            BorderThickness = new Thickness(1)
        };

        if (_lastRollCallItems.Count == 0)
        {
            resultStage.Child = new StackPanel
            {
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    CreateIconText(FluentIcons.PeopleRegular, 28, opacity: 0.45),
                    new TextBlock
                    {
                        Text = activeStudents.Count > 0 ? "准备就绪 · 点击下方按钮开始点名" : "请先在下方展开「名册导入与管理」添加班级名单",
                        FontSize = 14,
                        Opacity = 0.68,
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                }
            };
        }
        else
        {
            var pills = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            foreach (var item in _lastRollCallItems)
            {
                pills.Children.Add(CreateHighlightResultPill(item.DisplayName, item.Group));
            }
            resultStage.Child = pills;
        }
        stageStack.Children.Add(resultStage);

        // 底部人数步进器 + 主抽取按钮 + 重置本轮
        var maxPick = Math.Max(1, activeStudents.Count);
        _rollCallCount = Math.Clamp(_rollCallCount, 1, maxPick);

        var minusBtn = CreateStepperButton(FluentIcons.SubtractRegular, () =>
        {
            if (_rollCallCount > 1) { _rollCallCount--; RenderActivePage(); }
        });
        var countLabel = new TextBlock
        {
            Text = $"{_rollCallCount} 人",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            MinWidth = 48,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var plusBtn = CreateStepperButton(FluentIcons.AddRegular, () =>
        {
            if (_rollCallCount < maxPick) { _rollCallCount++; RenderActivePage(); }
        });

        var stepperBorder = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4, 2),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.Parse("#2A888888")),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Children = { minusBtn, countLabel, plusBtn }
            }
        };

        var quickCountsPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var q in new[] { 1, 2, 3, 5 })
        {
            if (q > maxPick) continue;
            var capturedQ = q;
            var qBtn = new Button
            {
                Content = $"{capturedQ}人",
                Padding = new Thickness(10, 5),
                CornerRadius = new CornerRadius(6),
                FontSize = 12
            };
            if (_rollCallCount == capturedQ) qBtn.Classes.Add("accent");
            qBtn.Click += (_, _) => { _rollCallCount = capturedQ; RenderActivePage(); };
            quickCountsPanel.Children.Add(qBtn);
        }

        var drawBtn = new Button
        {
            Classes = { "accent" },
            Padding = new Thickness(24, 11),
            CornerRadius = new CornerRadius(9),
            Content = CreateIconLabelRow(FluentIcons.PlayFilled, "开始随机点名", 15, FontWeight.SemiBold)
        };
        drawBtn.Click += async (_, _) =>
        {
            var outcome = await Coordinator.ExecuteStudentDrawAsync(
                FRandomDrawMode.RollCall,
                _rollCallCount,
                roster.RosterId,
                _selectedGroup,
                _selectedGender);
            StatusFooterText.Text = outcome.StatusMessage;
            if (outcome.Succeeded && outcome.Entry is not null)
            {
                _lastRollCallItems = outcome.Entry.Items;
                App.CurrentApp.PresentFRandomResult(
                    outcome.Entry,
                    outcome.AnnouncementText ?? string.Empty,
                    activeStudents.Select(s => s.Name).ToArray());
                RenderActivePage();
            }
        };

        var resetRoundBtn = new Button
        {
            Padding = new Thickness(12, 10),
            CornerRadius = new CornerRadius(9),
            Content = CreateIconLabelRow(FluentIcons.ArrowResetRegular, "重置本轮", 13.5)
        };
        resetRoundBtn.Click += async (_, _) =>
        {
            roster.DrawnStudentKeys.Clear();
            _lastRollCallItems = [];
            await Store.SaveRostersAsync(syncDefaultPlainText: false);
            StatusFooterText.Text = $"已重置「{roster.Name}」本轮抽选进度。";
            RenderActivePage();
        };

        var dockGrid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
        var leftControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { stepperBorder, quickCountsPanel }
        };
        var rightControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { resetRoundBtn, drawBtn }
        };
        dockGrid.Children.Add(leftControls);
        dockGrid.Children.Add(SetCol(rightControls, 1));
        stageStack.Children.Add(dockGrid);

        host.Children.Add(WrapCard(stageStack, padding: new Thickness(20, 18)));

        if (isSimple)
        {
            return;
        }

        // 折叠区 1：名册导入、批量头像与学科联动
        var importBox = new TextBox
        {
            AcceptsReturn = true,
            Height = 96,
            PlaceholderText = "粘贴学生名单（每行「姓名」或「学号,姓名,性别,小组」），支持一键导入"
        };
        var importPasteBtn = new Button { Content = "从上方文本框覆盖导入", Classes = { "accent" }, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
        importPasteBtn.Click += async (_, _) =>
        {
            var parsed = FRandomStoreService.ParseTabularOrPlainTextStudents(importBox.Text ?? string.Empty);
            if (parsed.Count == 0)
            {
                StatusFooterText.Text = "未解析出有效姓名，请检查每行格式。";
                return;
            }

            roster.Students = parsed;
            roster.DrawnStudentKeys.Clear();
            await Store.SaveRostersAsync(syncDefaultPlainText: roster.RosterId == "default");
            StatusFooterText.Text = $"已导入 {parsed.Count} 位同学至「{roster.Name}」。";
            RenderActivePage();
        };

        var importFileBtn = new Button { Content = "导入 CSV / TXT 文件", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
        importFileBtn.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择班级名册文件（CSV / TXT）",
                AllowMultiple = false
            });
            if (files.Count == 0) return;
            var path = files[0].TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;

            var text = await File.ReadAllTextAsync(path);
            var parsed = FRandomStoreService.ParseTabularOrPlainTextStudents(text);
            if (parsed.Count > 0)
            {
                roster.Students = parsed;
                roster.DrawnStudentKeys.Clear();
                await Store.SaveRostersAsync(syncDefaultPlainText: roster.RosterId == "default");
                StatusFooterText.Text = $"已从文件导入 {parsed.Count} 位同学。";
                RenderActivePage();
            }
        };

        var batchAvatarBtn = new Button { Content = "批量匹配学生头像文件夹", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
        batchAvatarBtn.Click += async (_, _) =>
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
            StatusFooterText.Text = $"头像匹配完成：共成功匹配 {matched} 位同学。";
        };

        var legacyMigrateBtn = new Button { Content = "扫描迁入本机旧名册", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
        legacyMigrateBtn.Click += async (_, _) =>
        {
            var found = LegacyRosterMigrationScanner.ScanLocalSources();
            if (found.Count == 0)
            {
                StatusFooterText.Text = "未在本机默认目录检测到可迁入的旧版班级名单。";
                return;
            }

            var names = LegacyRosterMigrationScanner.ReadAllNamesReadOnly(found[0]);
            var parsed = FRandomStoreService.ParseTabularOrPlainTextStudents(string.Join(Environment.NewLine, names));
            roster.Students = parsed;
            roster.DrawnStudentKeys.Clear();
            await Store.SaveRostersAsync(syncDefaultPlainText: roster.RosterId == "default");
            StatusFooterText.Text = $"已从 {found[0].SourceAppName} 迁入 {parsed.Count} 位同学（原文件保持只读未改动）。";
            RenderActivePage();
        };

        var exportCsvBtn = new Button { Content = "导出 CSV", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
        exportCsvBtn.Click += async (_, _) =>
        {
            var saveFile = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出班级名册",
                SuggestedFileName = $"{roster.Name}.csv",
                DefaultExtension = "csv"
            });
            var dest = saveFile?.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(dest))
            {
                await Store.ExportRosterCsvAsync(roster, dest);
                StatusFooterText.Text = $"已导出名册至 {dest}";
            }
        };

        var subjectBindBox = new TextBox
        {
            Width = 230,
            Text = string.Join(", ", roster.BoundSubjects),
            PlaceholderText = "绑定自动切换的学科（如 语文, 英语）"
        };
        var saveBindBtn = new Button { Content = "保存学科绑定", Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
        saveBindBtn.Click += async (_, _) =>
        {
            roster.BoundSubjects = (subjectBindBox.Text ?? string.Empty)
                .Split([',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            await Store.SaveRostersAsync(syncDefaultPlainText: false);
            StatusFooterText.Text = $"已更新「{roster.Name}」的学科联动绑定。";
        };

        var toolsWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new Control[] { importPasteBtn, importFileBtn, batchAvatarBtn, legacyMigrateBtn, exportCsvBtn })
        {
            b.Margin = new Thickness(0, 0, 8, 6);
            toolsWrap.Children.Add(b);
        }

        host.Children.Add(new Expander
        {
            Header = "名册导入、批量头像与学科联动",
            IsExpanded = activeStudents.Count == 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(10),
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { subjectBindBox, saveBindBtn } },
                    importBox,
                    toolsWrap
                }
            }
        });

        // 折叠区 2：本班成员与请假跳过
        var studentWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var student in roster.Students.Take(120))
        {
            var captured = student;
            var drawn = drawnSet.Contains(ClassRoster.GetStudentKey(student));
            var chip = new CheckBox
            {
                Content = drawn ? $"{student.Name}（已抽）" : student.Name,
                IsChecked = student.IsActive,
                Opacity = drawn ? 0.55 : 1.0,
                Margin = new Thickness(0, 0, 14, 6)
            };
            chip.IsCheckedChanged += async (_, _) =>
            {
                captured.IsActive = chip.IsChecked == true;
                await Store.SaveRostersAsync(syncDefaultPlainText: false);
            };
            studentWrap.Children.Add(chip);
        }

        host.Children.Add(new Expander
        {
            Header = $"本班学生名单（共 {roster.Students.Count} 人 · 取消勾选即可临时请假跳过）",
            IsExpanded = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(10),
            Content = studentWrap
        });
    }

    // 极速闪抽

    private void BuildQuickDrawTab(StackPanel host)
    {
        host.Children.Add(CreatePageHeader("极速闪抽", "点击下方人数卡片即可直接抽取；在桌面批注栏长按「点名」按钮也能直接滑选 1–6 人。"));

        if (_lastQuickDrawItems.Count > 0)
        {
            var latestWrap = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var item in _lastQuickDrawItems)
            {
                latestWrap.Children.Add(CreateHighlightResultPill(item.DisplayName, item.Group));
            }
            host.Children.Add(WrapCard(new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "刚刚闪抽结果", FontSize = 12, Opacity = 0.68, HorizontalAlignment = HorizontalAlignment.Center },
                    latestWrap
                }
            }));
        }

        var presets = App.CurrentApp.SettingsService.Current.FRandomQuickPickCountPresets;
        if (presets is null || presets.Count == 0) presets = [1, 2, 3, 4, 5, 6];

        var grid = new UniformGrid { Columns = 3 };
        foreach (var count in presets)
        {
            var captured = count;
            var isPrimary = captured == 1;
            var btn = new Button
            {
                Margin = new Thickness(6),
                Height = 104,
                CornerRadius = new CornerRadius(14),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = new StackPanel
                {
                    Spacing = 4,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 4,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            Children =
                            {
                                new TextBlock { Text = captured.ToString(CultureInfo.InvariantCulture), FontSize = 30, FontWeight = FontWeight.Bold },
                                new TextBlock { Text = "人", FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 5) }
                            }
                        },
                        new TextBlock
                        {
                            Text = isPrimary ? "单人快速提问" : "点击立即揭晓",
                            FontSize = 12,
                            Opacity = 0.78,
                            HorizontalAlignment = HorizontalAlignment.Center
                        }
                    }
                }
            };
            if (isPrimary) btn.Classes.Add("accent");
            btn.Click += async (_, _) =>
            {
                var outcome = await Coordinator.ExecuteStudentDrawAsync(FRandomDrawMode.QuickDraw, captured);
                StatusFooterText.Text = outcome.StatusMessage;
                if (outcome.Succeeded && outcome.Entry is not null)
                {
                    _lastQuickDrawItems = outcome.Entry.Items;
                    App.CurrentApp.PresentFRandomResult(outcome.Entry, outcome.AnnouncementText ?? string.Empty);
                    RenderActivePage();
                }
            };
            grid.Children.Add(btn);
        }

        host.Children.Add(WrapCard(grid, padding: new Thickness(12, 12)));
    }

    // 课堂抽奖

    private void BuildLotteryTab(StackPanel host)
    {
        var pool = Store.GetActivePool(_selectedPoolId);
        _selectedPoolId = pool.PoolId;
        var totalRemaining = pool.Prizes.Sum(p => p.RemainingStock);

        host.Children.Add(CreatePageHeader("课堂抽奖", $"当前奖池：{pool.Name} · 剩余总库存 {totalRemaining} 件（抽中后自动扣减库存）"));

        var stageStack = new StackPanel { Spacing = 14 };
        if (_lastLotteryItems.Count > 0)
        {
            var pills = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var item in _lastLotteryItems)
            {
                pills.Children.Add(CreateHighlightResultPill(item.DisplayName, item.Subtitle));
            }
            stageStack.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 14),
                Background = new SolidColorBrush(Color.Parse("#0E888888")),
                Child = pills
            });
        }

        var minusBtn = CreateStepperButton(FluentIcons.SubtractRegular, () =>
        {
            if (_lotteryCount > 1) { _lotteryCount--; RenderActivePage(); }
        });
        var countLabel = new TextBlock
        {
            Text = $"{_lotteryCount} 份",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            MinWidth = 48,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var plusBtn = CreateStepperButton(FluentIcons.AddRegular, () =>
        {
            if (_lotteryCount < 10) { _lotteryCount++; RenderActivePage(); }
        });
        var stepper = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4, 2),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.Parse("#2A888888")),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { minusBtn, countLabel, plusBtn } }
        };

        var drawBtn = new Button
        {
            Classes = { "accent" },
            Padding = new Thickness(24, 10),
            CornerRadius = new CornerRadius(9),
            Content = CreateIconLabelRow(FluentIcons.GiftFilled, "立即抽奖", 15, FontWeight.SemiBold)
        };
        drawBtn.Click += async (_, _) =>
        {
            var outcome = await Coordinator.ExecuteLotteryDrawAsync(_lotteryCount, pool.PoolId);
            StatusFooterText.Text = outcome.StatusMessage;
            if (outcome.Succeeded && outcome.Entry is not null)
            {
                _lastLotteryItems = outcome.Entry.Items;
                App.CurrentApp.PresentFRandomResult(outcome.Entry, outcome.AnnouncementText ?? string.Empty);
                RenderActivePage();
            }
        };

        var restockBtn = new Button
        {
            Padding = new Thickness(12, 10),
            CornerRadius = new CornerRadius(9),
            Content = CreateIconLabelRow(FluentIcons.ArrowResetRegular, "补货重置", 13)
        };
        restockBtn.Click += async (_, _) =>
        {
            foreach (var p in pool.Prizes) p.RemainingStock = p.TotalStock;
            await Store.SavePoolsAsync();
            StatusFooterText.Text = $"已恢复「{pool.Name}」全部奖品库存。";
            RenderActivePage();
        };

        var actionGrid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
        actionGrid.Children.Add(stepper);
        actionGrid.Children.Add(SetCol(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { restockBtn, drawBtn } }, 1));
        stageStack.Children.Add(actionGrid);
        host.Children.Add(WrapCard(stageStack, padding: new Thickness(20, 16)));

        // 奖品库存清单
        var prizeListStack = new StackPanel { Spacing = 10 };
        prizeListStack.Children.Add(new TextBlock { Text = "奖品清单与库存", FontSize = 14, FontWeight = FontWeight.SemiBold });

        foreach (var prize in pool.Prizes)
        {
            var captured = prize;
            var removeBtn = new Button { Content = "移除", Padding = new Thickness(10, 4), CornerRadius = new CornerRadius(6) };
            removeBtn.Click += async (_, _) =>
            {
                pool.Prizes.Remove(captured);
                await Store.SavePoolsAsync();
                RenderActivePage();
            };

            var rowCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10),
                Background = new SolidColorBrush(Color.Parse("#0E888888")),
                Child = new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    Children =
                    {
                        new StackPanel
                        {
                            Spacing = 4,
                            Margin = new Thickness(0, 0, 12, 0),
                            Children =
                            {
                                new StackPanel
                                {
                                    Orientation = Orientation.Horizontal,
                                    Spacing = 8,
                                    Children =
                                    {
                                        new Border
                                        {
                                            CornerRadius = new CornerRadius(5),
                                            Padding = new Thickness(7, 1),
                                            Background = new SolidColorBrush(Color.Parse("#222563EB")),
                                            Child = new TextBlock { Text = prize.TierLabel, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(Color.Parse("#FF2563EB")) }
                                        },
                                        new TextBlock { Text = prize.Name, FontSize = 13.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }
                                    }
                                },
                                new TextBlock { Text = $"权重 {prize.Weight:0.##} · 剩余 {prize.RemainingStock} / {prize.TotalStock}", FontSize = 11.5, Opacity = 0.72 },
                                new ProgressBar { Height = 4, Minimum = 0, Maximum = Math.Max(1, prize.TotalStock), Value = prize.RemainingStock, CornerRadius = new CornerRadius(2) }
                            }
                        },
                        SetCol(removeBtn, 1)
                    }
                }
            };
            prizeListStack.Children.Add(rowCard);
        }

        var newNameBox = new TextBox { Width = 190, PlaceholderText = "新奖品名称" };
        var newTierBox = new TextBox { Width = 96, Text = "一等奖", PlaceholderText = "等级" };
        var newStockBox = new NumericUpDown { Width = 104, Minimum = 1, Maximum = 999, Value = 3 };
        var addPrizeBtn = new Button { Content = "添加奖品", Classes = { "accent" }, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
        addPrizeBtn.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(newNameBox.Text)) return;
            var stock = (int)(newStockBox.Value ?? 1);
            pool.Prizes.Add(new LotteryPrize
            {
                Name = newNameBox.Text.Trim(),
                TierLabel = string.IsNullOrWhiteSpace(newTierBox.Text) ? "奖品" : newTierBox.Text.Trim(),
                TotalStock = stock,
                RemainingStock = stock,
                Weight = 2.0
            });
            await Store.SavePoolsAsync();
            RenderActivePage();
        };

        var addRow = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var ctrl in new Control[] { newNameBox, newTierBox, newStockBox, addPrizeBtn })
        {
            ctrl.Margin = new Thickness(0, 0, 8, 6);
            addRow.Children.Add(ctrl);
        }

        prizeListStack.Children.Add(new Separator { Margin = new Thickness(0, 4) });
        prizeListStack.Children.Add(addRow);
        host.Children.Add(WrapCard(prizeListStack));
    }

    // 随机数

    private void BuildRandomNumberTab(StackPanel host)
    {
        host.Children.Add(CreatePageHeader("随机数字生成", "采用无偏真随机算法，支持步长、排除指定数字与本节分布统计。"));

        // 顶部数字结果舞台
        var numStage = new Border
        {
            MinHeight = 104,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(20, 16),
            Background = new SolidColorBrush(Color.Parse("#0E888888")),
            BorderBrush = new SolidColorBrush(Color.Parse("#1F888888")),
            BorderThickness = new Thickness(1)
        };

        if (_lastRandomNumbers.Count == 0)
        {
            numStage.Child = new TextBlock
            {
                Text = "设定范围后点击「生成随机数」",
                FontSize = 14,
                Opacity = 0.66,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        else
        {
            var pills = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var n in _lastRandomNumbers)
            {
                pills.Children.Add(CreateHighlightResultPill(n.ToString(CultureInfo.InvariantCulture), null, isMonospace: true));
            }
            numStage.Child = pills;
        }

        var minBox = new NumericUpDown { Width = 112, Minimum = -999999, Maximum = 999999, Value = _numMin };
        minBox.ValueChanged += (_, _) => _numMin = (int)(minBox.Value ?? 1);
        var maxBox = new NumericUpDown { Width = 112, Minimum = -999999, Maximum = 999999, Value = _numMax };
        maxBox.ValueChanged += (_, _) => _numMax = (int)(maxBox.Value ?? 50);
        var stepBox = new NumericUpDown { Width = 96, Minimum = 1, Maximum = 1000, Value = _numStep };
        stepBox.ValueChanged += (_, _) => _numStep = (int)(stepBox.Value ?? 1);
        var countBox = new NumericUpDown { Width = 96, Minimum = 1, Maximum = 100, Value = _numCount };
        countBox.ValueChanged += (_, _) => _numCount = (int)(countBox.Value ?? 1);
        var repeatCheck = new CheckBox { Content = "允许重复", IsChecked = _numAllowRepeat };
        repeatCheck.IsCheckedChanged += (_, _) => _numAllowRepeat = repeatCheck.IsChecked == true;
        var excludeBox = new TextBox { Width = 240, Text = _numExcludedText, PlaceholderText = "排除数字（逗号分隔，如 4, 13）" };
        excludeBox.TextChanged += (_, _) => _numExcludedText = excludeBox.Text ?? string.Empty;

        var genBtn = new Button
        {
            Classes = { "accent" },
            Padding = new Thickness(22, 10),
            CornerRadius = new CornerRadius(9),
            Content = CreateIconLabelRow(FluentIcons.PlayFilled, "生成随机数", 14.5, FontWeight.SemiBold)
        };
        genBtn.Click += async (_, _) =>
        {
            var excluded = _numExcludedText
                .Split([',', '，', ' '], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s, out var v) ? (int?)v : null)
                .Where(v => v.HasValue)
                .Select(v => v!.Value)
                .ToHashSet();

            var outcome = await Coordinator.ExecuteRandomNumberDrawAsync(_numMin, _numMax, _numStep, _numCount, _numAllowRepeat, excluded);
            StatusFooterText.Text = outcome.StatusMessage;
            if (outcome.Succeeded && outcome.Entry is not null)
            {
                _lastRandomNumbers = outcome.Entry.Items.Select(i => int.Parse(i.DisplayName, CultureInfo.InvariantCulture)).ToArray();
                foreach (var n in _lastRandomNumbers)
                {
                    _randomNumberDistribution[n] = _randomNumberDistribution.GetValueOrDefault(n, 0) + 1;
                }

                App.CurrentApp.PresentFRandomResult(outcome.Entry, outcome.AnnouncementText ?? string.Empty);
                RenderActivePage();
            }
        };

        var paramRow = new WrapPanel { Orientation = Orientation.Horizontal };
        void AddField(string lbl, Control ctrl)
        {
            paramRow.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Margin = new Thickness(0, 0, 14, 8),
                Children =
                {
                    new TextBlock { Text = lbl, FontSize = 12.5, Opacity = 0.78, VerticalAlignment = VerticalAlignment.Center },
                    ctrl
                }
            });
        }
        AddField("最小值", minBox);
        AddField("最大值", maxBox);
        AddField("步长", stepBox);
        AddField("数量", countBox);

        host.Children.Add(WrapCard(new StackPanel
        {
            Spacing = 14,
            Children =
            {
                numStage,
                paramRow,
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    Children =
                    {
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Center, Children = { excludeBox, repeatCheck } },
                        SetCol(genBtn, 1)
                    }
                }
            }
        }, padding: new Thickness(20, 18)));

        if (_randomNumberDistribution.Count > 0)
        {
            var distWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var kv in _randomNumberDistribution.OrderByDescending(x => x.Value).Take(12))
            {
                distWrap.Children.Add(new Border
                {
                    Margin = new Thickness(0, 0, 8, 6),
                    Padding = new Thickness(10, 4),
                    CornerRadius = new CornerRadius(12),
                    Background = new SolidColorBrush(Color.Parse("#14888888")),
                    Child = new TextBlock { Text = $"{kv.Key} · {kv.Value}次", FontSize = 12 }
                });
            }
            host.Children.Add(WrapCard(new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "本节出现频次（前 12 位）", FontSize = 13.5, FontWeight = FontWeight.SemiBold },
                    distWrap
                }
            }));
        }
    }

    // 课堂计时器

    private void BuildTimerTab(StackPanel host)
    {
        host.Children.Add(CreatePageHeader("课堂计时器", "集倒计时、分圈秒表与精准校时时钟于一体，可一键切为迷你悬浮窗或全屏限时测验。"));

        var topBar = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
        var modeBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        (string Title, string Icon)[] modes =
        [
            ("倒计时", FluentIcons.TimerRegular),
            ("秒表", FluentIcons.ClockRegular),
            ("校时时钟", FluentIcons.ClockRegular)
        ];
        for (var i = 0; i < modes.Length; i++)
        {
            var idx = i;
            var tabBtn = new Button
            {
                Content = CreateIconLabelRow(modes[i].Icon, modes[i].Title, 13),
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(15, 7)
            };
            if (idx == _timerSubMode) tabBtn.Classes.Add("accent");
            tabBtn.Click += (_, _) =>
            {
                _timerSubMode = idx;
                RenderActivePage();
            };
            modeBar.Children.Add(tabBtn);
        }

        var miniBtn = new Button
        {
            Content = CreateIconLabelRow(FluentIcons.AppFolderRegular, "迷你悬浮窗", 12.5),
            Padding = new Thickness(12, 7),
            CornerRadius = new CornerRadius(8)
        };
        miniBtn.Click += (_, _) => OpenTimerMiniWindow();

        var isFs = WindowState == WindowState.FullScreen;
        var fullscreenBtn = new Button
        {
            Content = CreateIconLabelRow(FluentIcons.ArrowMaximizeRegular, isFs ? "退出全屏" : "全屏测验", 12.5),
            Padding = new Thickness(12, 7),
            CornerRadius = new CornerRadius(8)
        };
        fullscreenBtn.Click += (_, _) =>
        {
            var nextFs = WindowState != WindowState.FullScreen;
            WindowState = nextFs ? WindowState.FullScreen : WindowState.Normal;
            NavView.IsPaneOpen = !nextFs;
            RenderActivePage();
        };

        topBar.Children.Add(modeBar);
        topBar.Children.Add(SetCol(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { miniBtn, fullscreenBtn } }, 1));
        host.Children.Add(topBar);

        _timerBigReadout = new TextBlock
        {
            FontSize = isFs ? 96 : 68,
            FontWeight = FontWeight.Bold,
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var stageStack = new StackPanel { Spacing = 16, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (_timerSubMode == 0)
        {
            _timerBigReadout.Text = FormatTimeSpan(_countdownRemaining, false);
            _timerProgressBar = new ProgressBar
            {
                Height = 10,
                Minimum = 0,
                Maximum = 100,
                Value = _countdownTotal.TotalSeconds > 0 ? Math.Clamp(_countdownRemaining.TotalSeconds / _countdownTotal.TotalSeconds * 100.0, 0, 100) : 100,
                CornerRadius = new CornerRadius(5)
            };

            var presetsWrap = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var sec in App.CurrentApp.SettingsService.Current.FRandomTimerQuickPresetsSec)
            {
                var capturedSec = sec;
                var label = sec >= 60 ? $"{sec / 60} 分钟" : $"{sec} 秒";
                var pBtn = new Button { Content = label, Margin = new Thickness(4), Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(14) };
                pBtn.Click += (_, _) =>
                {
                    _countdownRunning = false;
                    _countdownTotal = TimeSpan.FromSeconds(capturedSec);
                    _countdownRemaining = _countdownTotal;
                    RenderActivePage();
                };
                presetsWrap.Children.Add(pBtn);
            }

            var subMinBtn = new Button { Content = "−1 分钟", Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(14), Margin = new Thickness(4) };
            subMinBtn.Click += (_, _) => AdjustCountdownSeconds(-60);
            var addMinBtn = new Button { Content = "+1 分钟", Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(14), Margin = new Thickness(4) };
            addMinBtn.Click += (_, _) => AdjustCountdownSeconds(60);
            presetsWrap.Children.Add(subMinBtn);
            presetsWrap.Children.Add(addMinBtn);

            var startBtn = new Button
            {
                Classes = { "accent" },
                Padding = new Thickness(26, 11),
                CornerRadius = new CornerRadius(10),
                Content = CreateIconLabelRow(_countdownRunning ? FluentIcons.PauseFilled : FluentIcons.PlayFilled, _countdownRunning ? "暂停倒计时" : "开始倒计时", 15, FontWeight.SemiBold)
            };
            startBtn.Click += (_, _) => ToggleCurrentTimerRun();

            var resetBtn = new Button
            {
                Padding = new Thickness(16, 11),
                CornerRadius = new CornerRadius(10),
                Content = CreateIconLabelRow(FluentIcons.ArrowResetRegular, "重置", 14)
            };
            resetBtn.Click += (_, _) => ResetCurrentTimer();

            stageStack.Children.Add(_timerBigReadout);
            stageStack.Children.Add(_timerProgressBar);
            stageStack.Children.Add(presetsWrap);
            stageStack.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Children = { startBtn, resetBtn } });
        }
        else if (_timerSubMode == 1)
        {
            _analogClockCanvas = CreateAnalogClockCanvas();
            _timerBigReadout.Text = FormatTimeSpan(_stopwatchAccumulated, true);

            var toggleBtn = new Button
            {
                Classes = { "accent" },
                Padding = new Thickness(24, 11),
                CornerRadius = new CornerRadius(10),
                Content = CreateIconLabelRow(_stopwatchRunning ? FluentIcons.PauseFilled : FluentIcons.PlayFilled, _stopwatchRunning ? "暂停秒表" : "开始计时", 15, FontWeight.SemiBold)
            };
            toggleBtn.Click += (_, _) => ToggleCurrentTimerRun();

            var lapBtn = new Button { Content = "计次分圈", Padding = new Thickness(16, 11), CornerRadius = new CornerRadius(10) };
            lapBtn.Click += (_, _) =>
            {
                var cur = _stopwatchRunning ? _stopwatchAccumulated + (DateTimeOffset.UtcNow - _stopwatchStartUtc) : _stopwatchAccumulated;
                _stopwatchLaps.Insert(0, $"第 {_stopwatchLaps.Count + 1} 圈 · {FormatTimeSpan(cur, true)}");
                RenderActivePage();
            };

            var resetBtn = new Button
            {
                Padding = new Thickness(16, 11),
                CornerRadius = new CornerRadius(10),
                Content = CreateIconLabelRow(FluentIcons.ArrowResetRegular, "清零", 14)
            };
            resetBtn.Click += (_, _) => ResetCurrentTimer();

            stageStack.Children.Add(_analogClockCanvas);
            stageStack.Children.Add(_timerBigReadout);
            stageStack.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, Children = { toggleBtn, lapBtn, resetBtn } });

            if (_stopwatchLaps.Count > 0)
            {
                var lapWrap = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                foreach (var lap in _stopwatchLaps.Take(8))
                {
                    lapWrap.Children.Add(new Border
                    {
                        Margin = new Thickness(4),
                        Padding = new Thickness(10, 4),
                        CornerRadius = new CornerRadius(10),
                        Background = new SolidColorBrush(Color.Parse("#14888888")),
                        Child = new TextBlock { Text = lap, FontSize = 12 }
                    });
                }
                stageStack.Children.Add(lapWrap);
            }
        }
        else
        {
            _analogClockCanvas = CreateAnalogClockCanvas();
            var now = Coordinator.GetSynchronizedLocalNow();
            _timerBigReadout.Text = now.ToString("HH:mm:ss");
            _timerDateSubtitle = new TextBlock
            {
                Text = $"{now:yyyy年MM月dd日 dddd} · {Coordinator.ClockSyncSummary}",
                FontSize = 14,
                Opacity = 0.78,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var resyncBtn = new Button
            {
                Content = CreateIconLabelRow(FluentIcons.ArrowSyncRegular, "重新同步课表时间", 13),
                HorizontalAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(14, 7),
                CornerRadius = new CornerRadius(8)
            };
            resyncBtn.Click += async (_, _) =>
            {
                await Coordinator.RefreshHostClockOffsetAsync();
                StatusFooterText.Text = Coordinator.ClockSyncSummary;
            };

            stageStack.Children.Add(_analogClockCanvas);
            stageStack.Children.Add(_timerBigReadout);
            stageStack.Children.Add(_timerDateSubtitle);
            stageStack.Children.Add(resyncBtn);
        }

        host.Children.Add(WrapCard(stageStack, padding: new Thickness(24, 24)));
    }

    private void AdjustCountdownSeconds(int deltaSeconds)
    {
        var baseSec = _countdownRunning
            ? Math.Max(0, (_countdownEndUtc - DateTimeOffset.UtcNow).TotalSeconds)
            : _countdownRemaining.TotalSeconds;
        var nextSec = Math.Clamp(baseSec + deltaSeconds, 10, 36000);
        _countdownRemaining = TimeSpan.FromSeconds(nextSec);
        if (_countdownRemaining > _countdownTotal || !_countdownRunning)
        {
            _countdownTotal = _countdownRemaining;
        }
        if (_countdownRunning)
        {
            _countdownEndUtc = DateTimeOffset.UtcNow + _countdownRemaining;
        }
        RenderActivePage();
    }

    // 历史统计

    private void BuildHistoryTab(StackPanel host)
    {
        host.Children.Add(CreatePageHeader("抽选历史与统计", $"已留存 {Store.History.Count} 条课堂抽选记录，可随时导出报表留档。"));

        var exportBtn = new Button
        {
            Classes = { "accent" },
            Padding = new Thickness(14, 7),
            CornerRadius = new CornerRadius(7),
            Content = CreateIconLabelRow(FluentIcons.ArrowDownloadRegular, "导出历史报表 (.csv)", 13)
        };
        exportBtn.Click += async (_, _) =>
        {
            var save = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出课堂抽选历史",
                SuggestedFileName = $"InkGlide-RollCall-History-{DateTime.Now:yyyyMMdd}.csv",
                DefaultExtension = "csv"
            });
            var dest = save?.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(dest))
            {
                await Store.ExportHistoryCsvAsync(dest);
                StatusFooterText.Text = $"历史报表已导出至 {dest}";
            }
        };

        var clearBtn = new Button { Content = "清空历史记录", Padding = new Thickness(14, 7), CornerRadius = new CornerRadius(7) };
        clearBtn.Click += async (_, _) =>
        {
            var auth = await Security.TryAuthorizeViaHostAsync(SecurityProtectScope.ClearHistory);
            if (!auth.Authorized)
            {
                StatusFooterText.Text = auth.Message;
                return;
            }

            await Store.ClearHistoryAsync();
            StatusFooterText.Text = "已清空抽选历史记录。";
            RenderActivePage();
        };

        host.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { exportBtn, clearBtn } });

        var freq = Store.History
            .Where(h => h.Mode is FRandomDrawMode.RollCall or FRandomDrawMode.QuickDraw)
            .SelectMany(h => h.Items)
            .GroupBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Take(10)
            .ToArray();

        if (freq.Length > 0)
        {
            var freqWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var g in freq)
            {
                freqWrap.Children.Add(new Border
                {
                    Margin = new Thickness(0, 0, 8, 6),
                    Padding = new Thickness(10, 4),
                    CornerRadius = new CornerRadius(12),
                    Background = new SolidColorBrush(Color.Parse("#182563EB")),
                    Child = new TextBlock { Text = $"{g.Key} · {g.Count()}次", FontSize = 12, FontWeight = FontWeight.Medium }
                });
            }
            host.Children.Add(WrapCard(new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "点名频次排行（前 10 位）", FontSize = 13.5, FontWeight = FontWeight.SemiBold },
                    freqWrap
                }
            }));
        }

        var listStack = new StackPanel { Spacing = 8 };
        if (Store.History.Count == 0)
        {
            listStack.Children.Add(new TextBlock { Text = "暂无抽选历史记录。", Opacity = 0.68 });
        }
        else
        {
            foreach (var h in Store.History.Take(30))
            {
                var names = string.Join("、", h.Items.Select(i => i.DisplayName));
                var modeLabel = h.Mode switch
                {
                    FRandomDrawMode.RollCall => "课堂点名",
                    FRandomDrawMode.QuickDraw => "极速闪抽",
                    FRandomDrawMode.Lottery => "课堂抽奖",
                    FRandomDrawMode.RandomNumber => "随机数",
                    _ => "抽选"
                };
                listStack.Children.Add(new Border
                {
                    Padding = new Thickness(12, 9),
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(Color.Parse("#10888888")),
                    Child = new Grid
                    {
                        ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                        Children =
                        {
                            new StackPanel
                            {
                                Spacing = 2,
                                Children =
                                {
                                    new TextBlock { Text = names, FontSize = 13.5, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                                    new TextBlock { Text = $"{h.SourceName} · {modeLabel} · {h.AlgorithmLabel}", FontSize = 11.5, Opacity = 0.7 }
                                }
                            },
                            SetCol(new TextBlock
                            {
                                Text = h.TimestampUtc.ToLocalTime().ToString("MM-dd HH:mm:ss"),
                                FontSize = 11.5,
                                Opacity = 0.65,
                                VerticalAlignment = VerticalAlignment.Center
                            }, 1)
                        }
                    }
                });
            }
        }

        host.Children.Add(WrapCard(listStack));
    }

    // 公平校验

    private void BuildProofPlaybackTab(StackPanel host)
    {
        host.Children.Add(CreatePageHeader("透明公平校验与回放",
            "选用「可验证公开透明随机」时，每次抽选都会生成可独立复算的校验凭证；演示编排批次绝不伪造凭证。"));

        var proofEntries = Store.History.Where(h => h.VerifiableProof is not null || h.IsOrchestrated).Take(20).ToList();
        if (proofEntries.Count == 0)
        {
            host.Children.Add(WrapCard(new TextBlock
            {
                Text = "当前暂无校验记录。可在「设置 → 课堂点名与计时 → 名册与抽选」将抽选策略切为「可验证公开透明随机」后体验一次点名。",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.78
            }));
            return;
        }

        foreach (var entry in proofEntries)
        {
            if (entry.IsOrchestrated || entry.VerifiableProof is null)
            {
                host.Children.Add(WrapCard(new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock { Text = $"{entry.TimestampUtc.ToLocalTime():HH:mm:ss} · {string.Join("、", entry.Items.Select(i => i.DisplayName))}", FontWeight = FontWeight.SemiBold },
                        new TextBlock { Text = "公开课演示编排批次：按透明原则未生成公平校验凭证。", FontSize = 12, Foreground = new SolidColorBrush(Color.Parse("#FFFB8C00")) }
                    }
                }));
                continue;
            }

            var proof = entry.VerifiableProof;
            var verifyResultText = new TextBlock { FontSize = 12, Opacity = 0.82, TextWrapping = TextWrapping.Wrap };
            var replayBtn = new Button { Content = "独立重演验算", Classes = { "accent" }, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(6) };
            replayBtn.Click += (_, _) =>
            {
                var (ok, detail) = ChaCha20VerifiableEngine.VerifyAndReplay(proof);
                verifyResultText.Text = ok ? $"验算一致：{detail}" : $"验算不一致：{detail}";
                verifyResultText.Foreground = new SolidColorBrush(ok ? Color.Parse("#FF10B981") : Color.Parse("#FFE53935"));
            };

            host.Children.Add(WrapCard(new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new Grid
                    {
                        ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                        Children =
                        {
                            new StackPanel
                            {
                                Children =
                                {
                                    new TextBlock { Text = $"{entry.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} · 抽中：{string.Join("、", entry.Items.Select(i => i.DisplayName))}", FontWeight = FontWeight.SemiBold },
                                    new TextBlock { Text = $"种子 {proof.SeedHex[..16]}… · 摘要 {proof.ResultDigestSha256[..16]}…", FontSize = 11.5, FontFamily = new FontFamily("Consolas"), Opacity = 0.68 }
                                }
                            },
                            SetCol(replayBtn, 1)
                        }
                    },
                    verifyResultText
                }
            }));
        }
    }

    // 文案与编排

    private void BuildOrchestrationAndTextLibTab(StackPanel host)
    {
        host.Children.Add(CreatePageHeader("播报文案库与演示编排", "编辑趣味语音播报模板；公开课演示编排默认锁定关闭，需经确认与教师验证方可解锁。"));

        var templatesBox = new TextBox
        {
            AcceptsReturn = true,
            Height = 104,
            Text = string.Join(Environment.NewLine, Store.TextLibrary.RollCallTemplates),
            PlaceholderText = "每行一条播报文案，支持占位符 {name}（姓名）、{id}（学号）、{group}（小组）"
        };
        var seqCheck = new CheckBox { Content = "按顺序轮播文案（取消勾选则随机挑选）", IsChecked = Store.TextLibrary.UseSequentialOrder };
        var saveLibBtn = new Button { Content = "保存文案库", Classes = { "accent" }, Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(6) };
        saveLibBtn.Click += async (_, _) =>
        {
            Store.TextLibrary.UseSequentialOrder = seqCheck.IsChecked == true;
            Store.TextLibrary.RollCallTemplates = (templatesBox.Text ?? string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            await Store.SaveTextLibraryAsync();
            StatusFooterText.Text = $"已保存 {Store.TextLibrary.RollCallTemplates.Count} 条自定义播报文案。";
        };

        host.Children.Add(WrapCard(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "自定义趣味播报文案库", FontSize = 14, FontWeight = FontWeight.SemiBold },
                templatesBox,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { seqCheck, saveLibBtn } }
            }
        }));

        var settings = App.CurrentApp.SettingsService.Current;
        if (!_orchestrationSessionUnlocked)
        {
            string[] gatePrompts =
            [
                "确认 1/3：我已知晓演示编排仅用于公开课演练等特殊场合，会影响常规随机抽选。",
                "确认 2/3：我已知晓启用编排期间系统绝不生成虚假公平校验凭证，且相关数据仅保存在本地。",
                "确认 3/3：请通过教师身份验证以解锁本次会话的演示编排编辑区。"
            ];

            var stepIdx = Math.Clamp(_orchestrationGateStep, 0, 2);
            var localPwdBox = new TextBox
            {
                Width = 210,
                PasswordChar = '•',
                PlaceholderText = "输入本地教师口令",
                IsVisible = stepIdx == 2 && Security.HasLocalPasswordConfigured()
            };

            var gateBtn = new Button
            {
                Content = stepIdx < 2 ? $"我已知晓，继续 ({stepIdx + 1}/3)" : "验证身份并解锁",
                Padding = new Thickness(14, 7),
                CornerRadius = new CornerRadius(7)
            };
            gateBtn.Click += async (_, _) =>
            {
                if (_orchestrationGateStep < 2)
                {
                    _orchestrationGateStep++;
                    RenderActivePage();
                    return;
                }

                var auth = await Security.TryAuthorizeViaHostAsync(SecurityProtectScope.Orchestration);
                if (!auth.Authorized && auth.NeedLocalPasswordPrompt)
                {
                    if (!Security.VerifyLocalPassword(localPwdBox.Text ?? string.Empty))
                    {
                        StatusFooterText.Text = "本地教师口令不正确，未解锁演示编排区。";
                        return;
                    }
                }
                else if (!auth.Authorized)
                {
                    StatusFooterText.Text = auth.Message;
                    return;
                }

                _orchestrationSessionUnlocked = true;
                StatusFooterText.Text = "身份验证通过，已解锁本次会话的演示编排区。";
                RenderActivePage();
            };

            host.Children.Add(WrapCard(new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    CreateIconLabelRow(FluentIcons.LockClosedRegular, "公开课演示编排区（已锁定）", 14, FontWeight.SemiBold),
                    new TextBlock { Text = gatePrompts[stepIdx], FontSize = 12.5, Opacity = 0.8, TextWrapping = TextWrapping.Wrap },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { localPwdBox, gateBtn } }
                }
            }));
            return;
        }

        var profile = Store.OrchestrationProfiles.FirstOrDefault() ?? new OrchestrationProfile();
        if (Store.OrchestrationProfiles.Count == 0) Store.OrchestrationProfiles.Add(profile);

        var enableToggle = new ToggleSwitch { IsChecked = settings.FRandomOrchestrationEnabled, OnContent = "已开启", OffContent = "已关闭" };
        enableToggle.IsCheckedChanged += (_, _) =>
        {
            settings.FRandomOrchestrationEnabled = enableToggle.IsChecked == true;
            _ = App.CurrentApp.SettingsService.SaveAsync(settings, ["frandom.orchestration.enabled"]);
        };

        var followCourseCheck = new CheckBox
        {
            Content = "按 ClassFabric 课表当前学科自动切换演示方案",
            IsChecked = settings.FRandomOrchestrationFollowHostCourse
        };
        followCourseCheck.IsCheckedChanged += (_, _) =>
        {
            settings.FRandomOrchestrationFollowHostCourse = followCourseCheck.IsChecked == true;
            _ = App.CurrentApp.SettingsService.SaveAsync(settings, ["frandom.orchestration.followHostCourse"]);
        };

        var subjectBox = new TextBox { Width = 200, Text = profile.BoundSubjectName ?? string.Empty, PlaceholderText = "绑定学科（留空为通用）" };
        var seqBox = new TextBox
        {
            AcceptsReturn = true,
            Height = 96,
            Text = string.Join(Environment.NewLine, profile.OrderedTargetNames),
            PlaceholderText = "每行输入一位按顺序演示的同学姓名"
        };
        var saveOrchBtn = new Button { Content = "保存演示方案", Classes = { "accent" }, Padding = new Thickness(14, 7), CornerRadius = new CornerRadius(7) };
        saveOrchBtn.Click += async (_, _) =>
        {
            profile.BoundSubjectName = string.IsNullOrWhiteSpace(subjectBox.Text) ? null : subjectBox.Text.Trim();
            profile.OrderedTargetNames = (seqBox.Text ?? string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            profile.CursorIndex = 0;
            await Store.SaveOrchestrationProfilesAsync();
            StatusFooterText.Text = $"已保存演示方案（共 {profile.OrderedTargetNames.Count} 步）。";
        };

        host.Children.Add(WrapCard(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = "公开课演示编排（本次会话已解锁）", FontSize = 14, FontWeight = FontWeight.SemiBold },
                enableToggle,
                followCourseCheck,
                subjectBox,
                seqBox,
                saveOrchBtn
            }
        }));
    }

    // 通用 UI 辅助组件

    private static Border CreateHighlightResultPill(string primaryText, string? subText, bool isMonospace = false)
    {
        var stack = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(new TextBlock
        {
            Text = primaryText,
            FontSize = 26,
            FontWeight = FontWeight.Bold,
            FontFamily = isMonospace ? new FontFamily("Consolas, Segoe UI") : FontFamily.Default,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        if (!string.IsNullOrWhiteSpace(subText))
        {
            stack.Children.Add(new TextBlock
            {
                Text = subText,
                FontSize = 11.5,
                Opacity = 0.72,
                HorizontalAlignment = HorizontalAlignment.Center
            });
        }

        return new Border
        {
            Margin = new Thickness(6),
            Padding = new Thickness(20, 10),
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.Parse("#1C2563EB")),
            BorderBrush = new SolidColorBrush(Color.Parse("#482563EB")),
            BorderThickness = new Thickness(1),
            Child = stack
        };
    }

    private static Button CreateStepperButton(string glyph, Action onClick)
    {
        var btn = new Button
        {
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Content = CreateIconText(glyph, 13)
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static TextBlock CreateIconText(string glyph, double fontSize, double opacity = 1.0) => new()
    {
        Text = glyph,
        FontFamily = SuiteUiResources.FluentIconsFontFamily,
        FontSize = fontSize,
        Opacity = opacity,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static StackPanel CreateIconLabelRow(string glyph, string text, double fontSize, FontWeight? weight = null) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 7,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            CreateIconText(glyph, fontSize),
            new TextBlock
            {
                Text = text,
                FontSize = fontSize,
                FontWeight = weight ?? FontWeight.Normal,
                VerticalAlignment = VerticalAlignment.Center
            }
        }
    };

    private static Canvas CreateAnalogClockCanvas() => new()
    {
        Width = 172,
        Height = 172,
        HorizontalAlignment = HorizontalAlignment.Center
    };

    private static void DrawAnalogHands(Canvas canvas, double primaryUnit, double seconds, bool isStopwatch, double? minuteHand = null)
    {
        canvas.Children.Clear();
        const double cx = 86;
        const double cy = 86;
        const double radius = 78;

        canvas.Children.Add(new Ellipse
        {
            Width = radius * 2,
            Height = radius * 2,
            Stroke = new SolidColorBrush(Color.Parse("#55888888")),
            StrokeThickness = 2
        });
        Canvas.SetLeft(canvas.Children[^1], cx - radius);
        Canvas.SetTop(canvas.Children[^1], cy - radius);

        for (var i = 0; i < 12; i++)
        {
            var rad = (i * 30.0 - 90.0) * Math.PI / 180.0;
            canvas.Children.Add(new Line
            {
                StartPoint = new Point(cx + (radius - 10) * Math.Cos(rad), cy + (radius - 10) * Math.Sin(rad)),
                EndPoint = new Point(cx + (radius - 2) * Math.Cos(rad), cy + (radius - 2) * Math.Sin(rad)),
                Stroke = new SolidColorBrush(Color.Parse("#88888888")),
                StrokeThickness = i % 3 == 0 ? 2.2 : 1.2
            });
        }

        var primaryDeg = primaryUnit * 6.0 - 90.0;
        canvas.Children.Add(CreateHandLine(cx, cy, primaryDeg, isStopwatch ? 48 : 42, 3.2, Color.Parse("#FF3B82F6")));

        if (minuteHand is { } minVal)
        {
            var minDeg = minVal * 6.0 - 90.0;
            canvas.Children.Add(CreateHandLine(cx, cy, minDeg, 58, 2.4, Color.Parse("#FF10B981")));
        }

        var secDeg = seconds * 6.0 - 90.0;
        canvas.Children.Add(CreateHandLine(cx, cy, secDeg, 66, 1.5, Color.Parse("#FFE53935")));
    }

    private static Line CreateHandLine(double cx, double cy, double angleDeg, double length, double thickness, Color color)
    {
        var rad = angleDeg * Math.PI / 180.0;
        return new Line
        {
            StartPoint = new Point(cx, cy),
            EndPoint = new Point(cx + length * Math.Cos(rad), cy + length * Math.Sin(rad)),
            Stroke = new SolidColorBrush(color),
            StrokeThickness = thickness,
            StrokeLineCap = PenLineCap.Round
        };
    }

    private static StackPanel CreatePageHeader(string title, string subtitle) => new()
    {
        Spacing = 4,
        Children =
        {
            new TextBlock { Text = title, FontSize = 24, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = subtitle, FontSize = 12.5, Opacity = 0.72, TextWrapping = TextWrapping.Wrap }
        }
    };

    private static Border WrapCard(Control child, Thickness? padding = null) => new()
    {
        Classes = { "settings-card" },
        Padding = padding ?? new Thickness(16, 14),
        Child = child
    };

    private static ComboBox CreateSimpleStringCombo(IReadOnlyList<string> items, string current, Action<string> onChanged)
    {
        var combo = new ComboBox { MinWidth = 104 };
        var idx = 0;
        for (var i = 0; i < items.Count; i++)
        {
            combo.Items.Add(items[i]);
            if (string.Equals(items[i], current, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
            }
        }

        combo.SelectedIndex = idx;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is string s)
            {
                onChanged(s);
            }
        };
        return combo;
    }

    private static T SetCol<T>(T control, int col) where T : Control
    {
        Grid.SetColumn(control, col);
        return control;
    }
}
