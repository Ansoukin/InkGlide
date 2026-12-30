using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Controls;
using InkGlide.Core.Models;
using InkGlide.Desktop.Services;
using InkGlide.FRandom.Models;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop.Views;

public sealed partial class FRandomMainWindow
{
    private static readonly Color[] StageAvatarPalette =
    [
        Color.Parse("#FF2563EB"),
        Color.Parse("#FF0D9488"),
        Color.Parse("#FF7C3AED"),
        Color.Parse("#FFD97706"),
        Color.Parse("#FFDB2777"),
        Color.Parse("#FF0284C7")
    ];

    // 点名页（含「抽取数字」模式）

    private Control BuildRollCallPage()
    {
        var isNumberMode = string.Equals(_selectedRosterId, NumberModeRosterTag, StringComparison.Ordinal);
        var roster = isNumberMode ? Store.GetActiveRoster() : Store.GetActiveRoster(_selectedRosterId);
        if (!isNumberMode)
        {
            _selectedRosterId = roster.RosterId;
        }

        var filteredStudents = GetFilteredStudents(roster);
        var drawnSet = roster.DrawnStudentKeys.ToHashSet(StringComparer.Ordinal);
        var remainingStudents = filteredStudents
            .Where(s => !drawnSet.Contains(ClassRoster.GetStudentKey(s)))
            .ToList();

        var maxCount = isNumberMode
            ? Math.Max(1, Math.Min(50, _numberMax - _numberMin + 1))
            : Math.Max(1, filteredStudents.Count);
        _rollCallCount = Math.Clamp(_rollCallCount, 1, maxCount);

        var stageContent = BuildResultStage(
            items: _lastRollCallItems,
            emptyHint: isNumberMode
                ? $"准备就绪（数字区间 {_numberMin} – {_numberMax}）"
                : (filteredStudents.Count > 0 ? "准备就绪" : "当前筛选下暂无在册成员"));
        _stageHostContainer = new Border
        {
            Background = Brushes.Transparent,
            Child = stageContent
        };
        var stage = _stageHostContainer;

        var controlColumn = BuildRollCallControlColumn(
            isNumberMode,
            roster,
            filteredStudents,
            remainingStudents,
            maxCount);

        var onLeft = CurrentSettings.FRandomControlPanelOnLeft;
        var root = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto") };
        var scaledControlHost = new Viewbox
        {
            Width = 236,
            StretchDirection = StretchDirection.Both,
            Child = controlColumn
        };

        if (onLeft)
        {
            scaledControlHost.Margin = new Thickness(26, 0, 12, 24);
            scaledControlHost.HorizontalAlignment = HorizontalAlignment.Left;
            scaledControlHost.VerticalAlignment = VerticalAlignment.Bottom;
            root.Children.Add(SetCol(scaledControlHost, 0));
            root.Children.Add(SetCol(stage, 1));
        }
        else
        {
            scaledControlHost.Margin = new Thickness(12, 0, 26, 24);
            scaledControlHost.HorizontalAlignment = HorizontalAlignment.Right;
            scaledControlHost.VerticalAlignment = VerticalAlignment.Bottom;
            root.Children.Add(SetCol(stage, 1));
            root.Children.Add(SetCol(scaledControlHost, 2));
        }

        return root;
    }

    private Control BuildRollCallControlColumn(
        bool isNumberMode,
        ClassRoster roster,
        List<StudentRecord> filteredStudents,
        List<StudentRecord> remainingStudents,
        int maxCount)
    {
        var s = CurrentSettings;
        var panel = new StackPanel { Width = 204, Spacing = 8 };

        if (s.FRandomShowResetButton)
        {
            var resetBtn = new Button
            {
                Content = "重置",
                Height = 36,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            resetBtn.Click += async (_, _) =>
            {
                CancelRollingIfActive();
                _lastRollCallItems = [];
                if (!isNumberMode)
                {
                    roster.DrawnStudentKeys.Clear();
                    await Store.SaveRostersAsync(syncDefaultPlainText: false);
                }
                RenderActivePage();
            };
            panel.Children.Add(resetBtn);
        }

        // 人数步进器：−  N  +
        panel.Children.Add(BuildCountStepper(
            current: _rollCallCount,
            min: 1,
            max: maxCount,
            onDelta: delta =>
            {
                _rollCallCount = Math.Clamp(_rollCallCount + delta, 1, maxCount);
                RenderActivePage();
            }));

        // 主强调开始按钮
        var startBtn = new Button
        {
            Content = _isRolling && _rollingTargetPage == "rollcall"
                ? (_isManualStopRoll ? "停止" : "抽取中…")
                : "开始",
            Classes = { "accent" },
            Height = 38,
            FontSize = 14.5,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            IsEnabled = (_isRolling && _isManualStopRoll) || (!_isRolling && (isNumberMode || filteredStudents.Count > 0))
        };
        _activeStartButton = startBtn;
        startBtn.Click += async (_, _) =>
        {
            if (_isRolling && _rollingTargetPage == "rollcall")
            {
                RequestStopManualRoll();
                return;
            }

            if (isNumberMode)
            {
                var lo = Math.Min(_numberMin, _numberMax);
                var hi = Math.Max(_numberMin, _numberMax);
                var outcome = await Coordinator.ExecuteRandomNumberDrawAsync(
                    lo, hi, 1, _rollCallCount, allowRepeat: false, deferAudioAndSpeech: ShouldDeferInlineRollReveal());
                if (!outcome.Succeeded)
                {
                    ShowTransientNotice(outcome.StatusMessage, FAInfoBarSeverity.Warning);
                    return;
                }

                var totalNums = Math.Max(1, hi - lo + 1);
                var previewNums = Enumerable.Range(lo, Math.Min(96, totalNums)).Select(n => n.ToString()).ToArray();
                BeginStageRoll("rollcall", previewNums, _rollCallCount, outcome, previewNums, Math.Max(0, totalNums - _rollCallCount), totalNums);
                return;
            }

            var deferReveal = ShouldDeferInlineRollReveal();
            var drawOutcome = await Coordinator.ExecuteStudentDrawAsync(
                FRandomDrawMode.RollCall,
                _rollCallCount,
                roster.RosterId,
                _selectedGroup,
                _selectedGender,
                deferAudioAndSpeech: deferReveal);

            if (!drawOutcome.Succeeded)
            {
                ShowTransientNotice(drawOutcome.StatusMessage, FAInfoBarSeverity.Warning);
                return;
            }

            var showId = CurrentSettings.FRandomShowIdInStage;
            var poolLabels = filteredStudents
                .Select(st => showId && !string.IsNullOrWhiteSpace(st.Id) ? $"{st.Id}  {st.Name}" : st.Name)
                .ToArray();
            var poolNames = filteredStudents.Select(st => st.Name).ToArray();
            var updatedDrawn = roster.DrawnStudentKeys.ToHashSet(StringComparer.Ordinal);
            var remainNow = filteredStudents.Count(st => !updatedDrawn.Contains(ClassRoster.GetStudentKey(st)));
            BeginStageRoll("rollcall", poolLabels, _rollCallCount, drawOutcome, poolNames, remainNow, filteredStudents.Count);
        };
        panel.Children.Add(startBtn);

        // 名单选择下拉（末尾附带「抽取数字」）
        var rosterCombo = CreateCenteredComboBox();
        var selectedIdx = 0;
        for (var i = 0; i < Store.Rosters.Count; i++)
        {
            rosterCombo.Items.Add(new ComboBoxItem
            {
                Content = Store.Rosters[i].Name,
                Tag = Store.Rosters[i].RosterId,
                HorizontalContentAlignment = HorizontalAlignment.Center
            });
            if (!isNumberMode && string.Equals(Store.Rosters[i].RosterId, roster.RosterId, StringComparison.OrdinalIgnoreCase))
            {
                selectedIdx = i;
            }
        }
        rosterCombo.Items.Add(new ComboBoxItem
        {
            Content = "抽取数字",
            Tag = NumberModeRosterTag,
            HorizontalContentAlignment = HorizontalAlignment.Center
        });
        if (isNumberMode)
        {
            selectedIdx = Store.Rosters.Count;
        }
        rosterCombo.SelectedIndex = selectedIdx;
        rosterCombo.SelectionChanged += (_, _) =>
        {
            if (rosterCombo.SelectedItem is ComboBoxItem { Tag: string tag } && tag != _selectedRosterId)
            {
                _selectedRosterId = tag;
                _selectedGroup = "全部";
                _selectedGender = "全部";
                _lastRollCallItems = [];
                RenderActivePage();
            }
        };
        panel.Children.Add(rosterCombo);

        if (isNumberMode)
        {
            panel.Children.Add(BuildRangeRow("起", _numberMin, v =>
            {
                _numberMin = v;
                if (_numberMax < _numberMin) _numberMax = _numberMin;
                RenderActivePage();
            }));
            panel.Children.Add(BuildRangeRow("止", _numberMax, v =>
            {
                _numberMax = Math.Max(_numberMin, v);
                RenderActivePage();
            }));
        }
        else
        {
            // 分组下拉
            var groupOptions = new List<(string Key, string Label)> { ("全部", "抽取全部成员") };
            foreach (var g in roster.Students
                .Select(st => st.Group)
                .Where(g => !string.IsNullOrWhiteSpace(g))
                .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                groupOptions.Add((g, g));
            }
            panel.Children.Add(CreateKeyedCenteredComboBox(groupOptions, _selectedGroup, key =>
            {
                _selectedGroup = key;
                RenderActivePage();
            }));

            // 性别下拉
            panel.Children.Add(CreateKeyedCenteredComboBox(
            [
                ("全部", "抽取全部性别"),
                ("男", "仅抽男生"),
                ("女", "仅抽女生")
            ],
            _selectedGender,
            key =>
            {
                _selectedGender = key;
                RenderActivePage();
            }));

            if (s.FRandomShowRemainingButton)
            {
                var remainBtn = new Button
                {
                    Content = "查看剩余名单",
                    Height = 36,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Center
                };
                remainBtn.Click += (_, _) =>
                {
                    var cards = remainingStudents.Select(BuildRemainingStudentCard).ToList();
                    OpenRemainingDrawer(
                        $"剩余名单 · {roster.Name}",
                        $"本轮尚未抽到 {remainingStudents.Count} 人（筛选池共 {filteredStudents.Count} 人）",
                        cards);
                };
                panel.Children.Add(remainBtn);
            }
        }

        if (s.FRandomShowCountSummary)
        {
            var summaryText = isNumberMode
                ? $"数字范围: {_numberMin} – {_numberMax} | 共 {Math.Max(0, _numberMax - _numberMin + 1)} 个"
                : $"成员数量: {filteredStudents.Count} | 剩余数量: {remainingStudents.Count}";
            var summaryBlock = new TextBlock
            {
                Text = summaryText,
                FontSize = 13,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF5C5C5C"),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0)
            };
            _activeCountSummaryText = summaryBlock;
            panel.Children.Add(summaryBlock);
        }

        return panel;
    }

    // 抽奖页

    private Control BuildLotteryPage()
    {
        var pool = Store.GetActivePool(_selectedPoolId);
        _selectedPoolId = pool.PoolId;

        var totalStock = pool.Prizes.Sum(p => Math.Max(0, p.TotalStock));
        var remainingStock = pool.Prizes.Sum(p => Math.Max(0, p.RemainingStock));
        var availablePrizes = pool.Prizes.Where(p => p.RemainingStock > 0).ToList();
        var maxCount = Math.Max(1, Math.Min(20, remainingStock));
        _lotteryCount = Math.Clamp(_lotteryCount, 1, maxCount);

        var stageContent = BuildResultStage(
            items: _lastLotteryItems,
            emptyHint: remainingStock > 0 ? $"奖池「{pool.Name}」准备就绪" : "当前奖池库存已空，请点击重置补货");
        _stageHostContainer = new Border
        {
            Background = Brushes.Transparent,
            Child = stageContent
        };
        var stage = _stageHostContainer;

        var s = CurrentSettings;
        var panel = new StackPanel { Width = 204, Spacing = 8 };

        if (s.FRandomShowResetButton)
        {
            var resetBtn = new Button
            {
                Content = "补货重置",
                Height = 36,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            resetBtn.Click += async (_, _) =>
            {
                CancelRollingIfActive();
                _lastLotteryItems = [];
                foreach (var p in pool.Prizes)
                {
                    p.RemainingStock = p.TotalStock;
                }
                await Store.SavePoolsAsync();
                RenderActivePage();
            };
            panel.Children.Add(resetBtn);
        }

        panel.Children.Add(BuildCountStepper(
            current: _lotteryCount,
            min: 1,
            max: maxCount,
            onDelta: delta =>
            {
                _lotteryCount = Math.Clamp(_lotteryCount + delta, 1, maxCount);
                RenderActivePage();
            }));

        var startBtn = new Button
        {
            Content = _isRolling && _rollingTargetPage == "lottery"
                ? (_isManualStopRoll ? "停止" : "抽取中…")
                : "开始",
            Classes = { "accent" },
            Height = 38,
            FontSize = 14.5,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            IsEnabled = (_isRolling && _isManualStopRoll) || (!_isRolling && remainingStock > 0)
        };
        _activeStartButton = startBtn;
        startBtn.Click += async (_, _) =>
        {
            if (_isRolling && _rollingTargetPage == "lottery")
            {
                RequestStopManualRoll();
                return;
            }

            var outcome = await Coordinator.ExecuteLotteryDrawAsync(
                _lotteryCount,
                pool.PoolId,
                deferAudioAndSpeech: ShouldDeferInlineRollReveal());
            if (!outcome.Succeeded)
            {
                ShowTransientNotice(outcome.StatusMessage, FAInfoBarSeverity.Warning);
                return;
            }

            var preview = availablePrizes.Select(p => p.Name).ToArray();
            var remainNow = pool.Prizes.Sum(p => Math.Max(0, p.RemainingStock));
            BeginStageRoll("lottery", preview, _lotteryCount, outcome, preview, remainNow, totalStock);
        };
        panel.Children.Add(startBtn);

        var poolCombo = CreateCenteredComboBox();
        var selIdx = 0;
        for (var i = 0; i < Store.Pools.Count; i++)
        {
            poolCombo.Items.Add(new ComboBoxItem
            {
                Content = Store.Pools[i].Name,
                Tag = Store.Pools[i].PoolId,
                HorizontalContentAlignment = HorizontalAlignment.Center
            });
            if (string.Equals(Store.Pools[i].PoolId, pool.PoolId, StringComparison.OrdinalIgnoreCase))
            {
                selIdx = i;
            }
        }
        poolCombo.SelectedIndex = selIdx;
        poolCombo.SelectionChanged += (_, _) =>
        {
            if (poolCombo.SelectedItem is ComboBoxItem { Tag: string pid } && pid != _selectedPoolId)
            {
                _selectedPoolId = pid;
                _lastLotteryItems = [];
                RenderActivePage();
            }
        };
        panel.Children.Add(poolCombo);

        if (s.FRandomShowRemainingButton)
        {
            var remainBtn = new Button
            {
                Content = "查看剩余奖品",
                Height = 36,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            remainBtn.Click += (_, _) =>
            {
                var cards = availablePrizes.Select(BuildRemainingPrizeCard).ToList();
                OpenRemainingDrawer(
                    $"剩余奖品 · {pool.Name}",
                    $"剩余 {availablePrizes.Count} 种奖品 · 共 {remainingStock} / {totalStock} 份",
                    cards);
            };
            panel.Children.Add(remainBtn);
        }

        if (s.FRandomShowCountSummary)
        {
            var summaryBlock = new TextBlock
            {
                Text = $"奖品总数: {totalStock} | 剩余库存: {remainingStock}",
                FontSize = 13,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF5C5C5C"),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0)
            };
            _activeCountSummaryText = summaryBlock;
            panel.Children.Add(summaryBlock);
        }

        var onLeft = CurrentSettings.FRandomControlPanelOnLeft;
        var root = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto") };
        var scaledPanel = new Viewbox
        {
            Width = 236,
            StretchDirection = StretchDirection.Both,
            Child = panel
        };
        if (onLeft)
        {
            scaledPanel.Margin = new Thickness(26, 0, 12, 24);
            scaledPanel.HorizontalAlignment = HorizontalAlignment.Left;
            scaledPanel.VerticalAlignment = VerticalAlignment.Bottom;
            root.Children.Add(SetCol(scaledPanel, 0));
            root.Children.Add(SetCol(stage, 1));
        }
        else
        {
            scaledPanel.Margin = new Thickness(12, 0, 26, 24);
            scaledPanel.HorizontalAlignment = HorizontalAlignment.Right;
            scaledPanel.VerticalAlignment = VerticalAlignment.Bottom;
            root.Children.Add(SetCol(stage, 1));
            root.Children.Add(SetCol(scaledPanel, 2));
        }

        return root;
    }

    // 历史记录页（顶部「点名历史 | 抽奖历史」分段 + 筛选栏 + 表格 + 底部分页）

    private Control BuildHistoryPage()
    {
        var root = new Grid
        {
            RowDefinitions = RowDefinitions.Parse("Auto,Auto,*,Auto"),
            RowSpacing = 12,
            Margin = new Thickness(28, 18, 28, 18)
        };

        // 顶部居中分段切换：点名历史 | 抽奖历史
        var pivot = BuildSegmentedPivot(
            ["点名历史", "抽奖历史"],
            _historySubTab,
            idx =>
            {
                _historySubTab = idx;
                _historyPageIndex = 1;
                RenderActivePage();
            });
        root.Children.Add(SetRow(pivot, 0));

        // 筛选条 + 刷新
        var filterGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*,*,Auto"),
            ColumnSpacing = 8
        };

        var subjects = new List<(string Key, string Label)> { ("全部", "全部学科") };
        foreach (var subj in Store.History
            .Select(h => h.SubjectName)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            subjects.Add((subj!, subj!));
        }

        if (_historySubTab == 0)
        {
            var rosterOptions = Store.Rosters.Select(r => (r.RosterId, r.Name)).ToList();
            if (rosterOptions.Count == 0) rosterOptions.Add(("default", "默认名单"));
            if (!rosterOptions.Any(o => string.Equals(o.Item1, _historyRosterFilter, StringComparison.OrdinalIgnoreCase)))
            {
                _historyRosterFilter = rosterOptions[0].Item1;
            }

            var rosterCombo = CreateKeyedComboBox(rosterOptions, _historyRosterFilter, key =>
            {
                _historyRosterFilter = key;
                _historyPageIndex = 1;
                RenderActivePage();
            });

            var modeCombo = CreateKeyedComboBox(
            [
                ("0", "全部记录（成员统计）"),
                ("1", "逐次抽选明细")
            ],
            _historyViewMode.ToString(),
            key =>
            {
                _historyViewMode = key == "1" ? 1 : 0;
                _historyPageIndex = 1;
                RenderActivePage();
            });

            var subjCombo = CreateKeyedComboBox(subjects, _historySubjectFilter, key =>
            {
                _historySubjectFilter = key;
                _historyPageIndex = 1;
                RenderActivePage();
            });

            filterGrid.Children.Add(SetCol(rosterCombo, 0));
            filterGrid.Children.Add(SetCol(modeCombo, 1));
            filterGrid.Children.Add(SetCol(subjCombo, 2));
        }
        else
        {
            var poolOptions = new List<(string Key, string Label)> { ("all", "全部奖池") };
            poolOptions.AddRange(Store.Pools.Select(p => (p.Name, p.Name)));
            var poolCombo = CreateKeyedComboBox(poolOptions, _historyPoolFilter, key =>
            {
                _historyPoolFilter = key;
                _historyPageIndex = 1;
                RenderActivePage();
            });

            var typeLabel = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                IsEnabled = false,
                Items = { new ComboBoxItem { Content = "全部抽奖记录" } },
                SelectedIndex = 0
            };

            var subjCombo = CreateKeyedComboBox(subjects, _historySubjectFilter, key =>
            {
                _historySubjectFilter = key;
                _historyPageIndex = 1;
                RenderActivePage();
            });

            filterGrid.Children.Add(SetCol(poolCombo, 0));
            filterGrid.Children.Add(SetCol(typeLabel, 1));
            filterGrid.Children.Add(SetCol(subjCombo, 2));
        }

        var refreshBtn = new Button
        {
            Content = "刷新",
            Padding = new Thickness(14, 0),
            Height = 32,
            VerticalAlignment = VerticalAlignment.Center
        };
        refreshBtn.Click += (_, _) => RenderActivePage();
        filterGrid.Children.Add(SetCol(refreshBtn, 3));

        root.Children.Add(SetRow(filterGrid, 1));

        // 表格区域
        var (tableControl, totalCount, totalPages) = BuildHistoryTable();
        root.Children.Add(SetRow(tableControl, 2));

        // 底部分页条
        var pager = BuildPaginationBar(_historyPageIndex, totalPages, totalCount, nextPage =>
        {
            _historyPageIndex = Math.Clamp(nextPage, 1, Math.Max(1, totalPages));
            RenderActivePage();
        });
        root.Children.Add(SetRow(pager, 3));

        return root;
    }

    private (Control Table, int TotalCount, int TotalPages) BuildHistoryTable()
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#26888888"),
            Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF")
        };

        var outerGrid = new Grid { RowDefinitions = RowDefinitions.Parse("Auto,*") };
        var rowsPanel = new StackPanel { Spacing = 0 };

        int totalCount;
        int totalPages;

        if (_historySubTab == 0 && _historyViewMode == 0)
        {
            // 成员统计视图（与截图 2 保持一致的 6 列：序号/编号、名称、性别、分组、点名次数、权重）
            const string colSpec = "0.8*,1.4*,0.8*,1*,0.9*,0.8*";
            outerGrid.Children.Add(SetRow(BuildHistoryHeader(colSpec, "序号/编号", "名称", "性别", "分组", "点名次数", "权重"), 0));

            var roster = Store.GetActiveRoster(_historyRosterFilter);
            var historyCounts = Store.History
                .Where(h => h.Mode is FRandomDrawMode.RollCall or FRandomDrawMode.QuickDraw)
                .Where(h => string.Equals(h.SourceName, roster.Name, StringComparison.OrdinalIgnoreCase))
                .Where(h => _historySubjectFilter == "全部" || string.Equals(h.SubjectName, _historySubjectFilter, StringComparison.OrdinalIgnoreCase))
                .SelectMany(h => h.Items)
                .GroupBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

            var allRows = roster.Students.Select((st, idx) =>
            {
                var key = ClassRoster.GetStudentKey(st);
                var count = _historySubjectFilter == "全部"
                    ? Math.Max(roster.PickCountMap.GetValueOrDefault(key, 0), historyCounts.GetValueOrDefault(st.Name, 0))
                    : historyCounts.GetValueOrDefault(st.Name, 0);
                return (
                    Id: string.IsNullOrWhiteSpace(st.Id) ? (idx + 1).ToString() : st.Id,
                    Name: st.Name,
                    Gender: string.IsNullOrWhiteSpace(st.Gender) ? "-" : st.Gender,
                    Group: string.IsNullOrWhiteSpace(st.Group) ? "-" : st.Group,
                    Count: count,
                    Weight: st.Weight.ToString("0.##")
                );
            }).ToList();

            totalCount = allRows.Count;
            totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)HistoryPageSize));
            _historyPageIndex = Math.Clamp(_historyPageIndex, 1, totalPages);

            var pageSlice = allRows.Skip((_historyPageIndex - 1) * HistoryPageSize).Take(HistoryPageSize).ToList();
            if (pageSlice.Count == 0)
            {
                rowsPanel.Children.Add(CreateEmptyTablePlaceholder("当前名册暂无成员记录"));
            }
            else
            {
                foreach (var r in pageSlice)
                {
                    rowsPanel.Children.Add(BuildHistoryDataRow(colSpec, r.Id, r.Name, r.Gender, r.Group, r.Count.ToString(), r.Weight));
                }
            }
        }
        else if (_historySubTab == 0)
        {
            // 点名逐次明细
            const string colSpec = "1.4*,1.6*,1*,1*,0.8*";
            outerGrid.Children.Add(SetRow(BuildHistoryHeader(colSpec, "抽选时间", "抽中成员", "所属名册", "方式", "学科"), 0));

            var roster = Store.GetActiveRoster(_historyRosterFilter);
            var filtered = Store.History
                .Where(h => h.Mode is FRandomDrawMode.RollCall or FRandomDrawMode.QuickDraw or FRandomDrawMode.RandomNumber)
                .Where(h => h.Mode == FRandomDrawMode.RandomNumber || string.Equals(h.SourceName, roster.Name, StringComparison.OrdinalIgnoreCase))
                .Where(h => _historySubjectFilter == "全部" || string.Equals(h.SubjectName, _historySubjectFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();

            totalCount = filtered.Count;
            totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)HistoryPageSize));
            _historyPageIndex = Math.Clamp(_historyPageIndex, 1, totalPages);

            var slice = filtered.Skip((_historyPageIndex - 1) * HistoryPageSize).Take(HistoryPageSize).ToList();
            if (slice.Count == 0)
            {
                rowsPanel.Children.Add(CreateEmptyTablePlaceholder("暂无点名历史明细"));
            }
            else
            {
                foreach (var h in slice)
                {
                    var modeLabel = h.Mode switch
                    {
                        FRandomDrawMode.QuickDraw => "闪抽",
                        FRandomDrawMode.RandomNumber => "数字",
                        _ => "点名"
                    };
                    rowsPanel.Children.Add(BuildHistoryDataRow(
                        colSpec,
                        h.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                        string.Join("、", h.Items.Select(i => i.DisplayName)),
                        h.SourceName,
                        modeLabel,
                        string.IsNullOrWhiteSpace(h.SubjectName) ? "-" : h.SubjectName));
                }
            }
        }
        else
        {
            // 抽奖历史
            const string colSpec = "1.4*,1.6*,1.1*,1*,0.8*";
            outerGrid.Children.Add(SetRow(BuildHistoryHeader(colSpec, "抽奖时间", "抽中奖品", "所属奖池", "备注", "学科"), 0));

            var filtered = Store.History
                .Where(h => h.Mode == FRandomDrawMode.Lottery)
                .Where(h => _historyPoolFilter == "all" || string.Equals(h.SourceName, _historyPoolFilter, StringComparison.OrdinalIgnoreCase))
                .Where(h => _historySubjectFilter == "全部" || string.Equals(h.SubjectName, _historySubjectFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();

            totalCount = filtered.Count;
            totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)HistoryPageSize));
            _historyPageIndex = Math.Clamp(_historyPageIndex, 1, totalPages);

            var slice = filtered.Skip((_historyPageIndex - 1) * HistoryPageSize).Take(HistoryPageSize).ToList();
            if (slice.Count == 0)
            {
                rowsPanel.Children.Add(CreateEmptyTablePlaceholder("暂无抽奖历史记录"));
            }
            else
            {
                foreach (var h in slice)
                {
                    var firstSub = h.Items.FirstOrDefault()?.Subtitle ?? "-";
                    rowsPanel.Children.Add(BuildHistoryDataRow(
                        colSpec,
                        h.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                        string.Join("、", h.Items.Select(i => i.DisplayName)),
                        h.SourceName,
                        firstSub,
                        string.IsNullOrWhiteSpace(h.SubjectName) ? "-" : h.SubjectName));
                }
            }
        }

        outerGrid.Children.Add(SetRow(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = rowsPanel
        }, 1));

        border.Child = outerGrid;
        return (border, totalCount, totalPages);
    }

    // 中央结果舞台与等宽稳定槽位构件

    private void RefreshInlineCountSummary(string pageId)
    {
        if (_activeCountSummaryText is null) return;

        if (pageId == "lottery")
        {
            var pool = Store.GetActivePool(_selectedPoolId);
            var totalStock = pool.Prizes.Sum(p => Math.Max(0, p.TotalStock));
            var remainingStock = pool.Prizes.Sum(p => Math.Max(0, p.RemainingStock));
            _activeCountSummaryText.Text = $"奖品总数: {totalStock} | 剩余库存: {remainingStock}";
            return;
        }

        var isNumberMode = string.Equals(_selectedRosterId, NumberModeRosterTag, StringComparison.Ordinal);
        if (isNumberMode)
        {
            _activeCountSummaryText.Text = $"数字范围: {_numberMin} – {_numberMax} | 共 {Math.Max(0, _numberMax - _numberMin + 1)} 个";
            return;
        }

        var roster = Store.GetActiveRoster(_selectedRosterId);
        var filtered = GetFilteredStudents(roster);
        var drawnSet = roster.DrawnStudentKeys.ToHashSet(StringComparer.Ordinal);
        var remainCount = filtered.Count(st => !drawnSet.Contains(ClassRoster.GetStudentKey(st)));
        _activeCountSummaryText.Text = $"成员数量: {filtered.Count} | 剩余数量: {remainCount}";
    }

    private Control BuildStableRollingStage(
        IReadOnlyList<string> pool,
        int slotCount,
        double slotWidth,
        InkGlideSettings s)
    {
        _stageSlots.Clear();
        var baseFontSize = Math.Clamp(s.FRandomResultFontSize, 24, 96);
        var effectiveFontSize = ComputeEffectiveStageFontSize(baseFontSize, slotCount);
        var cardBg = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF");
        var cardBorder = ResolveBrush("CardStrokeColorDefaultBrush", "#28888888");

        var wrap = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        for (var i = 0; i < slotCount; i++)
        {
            var label = new TextBlock
            {
                Text = pool.Count > 0 ? pool[i % pool.Count] : "...",
                FontSize = effectiveFontSize,
                FontWeight = FontWeight.Bold,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
                Opacity = 0.78
            };

            var translate = new TranslateTransform(0, 0);
            var scale = new ScaleTransform(1, 1);
            var rotate = new RotateTransform(0);
            var group = new TransformGroup { Children = [translate, scale, rotate] };

            var frame = new Border
            {
                MinWidth = slotWidth,
                Margin = s.FRandomResultCardStyle ? new Thickness(10) : new Thickness(14, 10),
                Padding = s.FRandomResultCardStyle ? new Thickness(22, 16) : new Thickness(10, 6),
                CornerRadius = new CornerRadius(10),
                Background = s.FRandomResultCardStyle ? cardBg : Brushes.Transparent,
                BorderBrush = s.FRandomResultCardStyle ? cardBorder : Brushes.Transparent,
                BorderThickness = new Thickness(s.FRandomResultCardStyle ? 1 : 0),
                RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                RenderTransform = group,
                Child = label
            };

            _stageSlots.Add(new StageSlotVisual
            {
                Frame = frame,
                RollingText = label,
                Translate = translate,
                Scale = scale,
                Rotate = rotate,
                IsLocked = false
            });
            wrap.Children.Add(frame);
        }

        return new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(28, 24),
            Content = wrap
        };
    }

    private Control BuildResultStage(IReadOnlyList<DrawPickedItem> items, string emptyHint)
    {
        var s = CurrentSettings;
        var baseFontSize = Math.Clamp(s.FRandomResultFontSize, 24, 96);

        if (items.Count == 0)
        {
            return new TextBlock
            {
                Text = emptyHint,
                FontSize = 20,
                FontWeight = FontWeight.Medium,
                Foreground = ResolveBrush("TextFillColorTertiaryBrush", "#FF8C8C8C"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(32, 24)
            };
        }

        var effectiveFontSize = ComputeEffectiveStageFontSize(baseFontSize, items.Count);
        var slotWidth = ComputeStableSlotWidth([], items, items.Count, s);
        var wrap = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        for (var i = 0; i < items.Count; i++)
        {
            wrap.Children.Add(BuildStageItemVisual(items[i], effectiveFontSize, slotWidth, s));
        }

        return new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(28, 24),
            Content = wrap
        };
    }

    private string FormatStageItemTitle(DrawPickedItem item)
    {
        var showIdPrefix = CurrentSettings.FRandomShowIdInStage && !string.IsNullOrWhiteSpace(item.StudentId);
        return showIdPrefix ? $"{item.StudentId}  {item.DisplayName}" : item.DisplayName;
    }

    private double ComputeStableSlotWidth(
        IReadOnlyList<string> poolLabels,
        IReadOnlyList<DrawPickedItem> finalItems,
        int slotCount,
        InkGlideSettings s)
    {
        var baseFontSize = Math.Clamp(s.FRandomResultFontSize, 24, 96);
        var fontSize = ComputeEffectiveStageFontSize(baseFontSize, slotCount);

        double maxVisualUnits = 3.2;
        foreach (var label in poolLabels.Take(80))
        {
            maxVisualUnits = Math.Max(maxVisualUnits, EstimateVisualTextUnits(label));
        }

        foreach (var item in finalItems)
        {
            maxVisualUnits = Math.Max(maxVisualUnits, EstimateVisualTextUnits(FormatStageItemTitle(item)));
        }

        var extra = s.FRandomResultCardStyle ? 56.0 : 28.0;
        if (s.FRandomBatchAvatarEnabled)
        {
            extra += 48.0;
        }

        var rawWidth = Math.Ceiling(maxVisualUnits * fontSize * 1.04 + extra);
        var cap = slotCount <= 1 ? 560.0 : (slotCount <= 4 ? 360.0 : 280.0);
        return Math.Clamp(rawWidth, s.FRandomResultCardStyle ? 176.0 : 128.0, cap);
    }

    private static double EstimateVisualTextUnits(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        double units = 0;
        foreach (var ch in text)
        {
            units += ch > 0x2E7F ? 1.0 : 0.58;
        }
        return units;
    }

    private static double ComputeEffectiveStageFontSize(double baseFontSize, int itemCount) => itemCount switch
    {
        <= 2 => baseFontSize,
        <= 5 => Math.Max(28, Math.Round(baseFontSize * 0.84)),
        <= 10 => Math.Max(24, Math.Round(baseFontSize * 0.70)),
        _ => Math.Max(20, Math.Round(baseFontSize * 0.58))
    };

    private Control BuildStageItemVisual(DrawPickedItem item, double fontSize, double slotWidth, InkGlideSettings s)
    {
        var content = BuildStageItemContent(item, fontSize, s);
        if (s.FRandomResultCardStyle)
        {
            return new Border
            {
                MinWidth = slotWidth,
                Margin = new Thickness(10),
                Padding = new Thickness(22, 16),
                CornerRadius = new CornerRadius(10),
                Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF"),
                BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#28888888"),
                BorderThickness = new Thickness(1),
                Child = content
            };
        }

        return new Border
        {
            MinWidth = slotWidth,
            Margin = new Thickness(14, 10),
            Padding = new Thickness(10, 6),
            Child = content
        };
    }

    private Control BuildStageItemContent(DrawPickedItem item, double fontSize, InkGlideSettings s)
    {
        var showIdPrefix = s.FRandomShowIdInStage && !string.IsNullOrWhiteSpace(item.StudentId);

        var nameText = showIdPrefix
            ? $"{item.StudentId}  {item.DisplayName}"
            : item.DisplayName;

        var textCol = new StackPanel
        {
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        textCol.Children.Add(new TextBlock
        {
            Text = nameText,
            FontSize = fontSize,
            FontWeight = FontWeight.Bold,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 760
        });

        var tagParts = new List<string>();
        if (s.FRandomShowStudentTags)
        {
            if (!string.IsNullOrWhiteSpace(item.Group)) tagParts.Add(item.Group);
            if (!string.IsNullOrWhiteSpace(item.Gender)) tagParts.Add(item.Gender);
        }
        if (!string.IsNullOrWhiteSpace(item.Subtitle))
        {
            tagParts.Add(item.Subtitle);
        }

        if (tagParts.Count > 0)
        {
            textCol.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", tagParts),
                FontSize = 13,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                HorizontalAlignment = HorizontalAlignment.Center
            });
        }

        Control content = textCol;
        if (s.FRandomBatchAvatarEnabled && !string.IsNullOrWhiteSpace(item.AvatarPath) && File.Exists(item.AvatarPath))
        {
            var avatarSize = Math.Clamp(Math.Round(fontSize * 1.15), 36, 72);
            try
            {
                var avatar = new Border
                {
                    Width = avatarSize,
                    Height = avatarSize,
                    CornerRadius = new CornerRadius(8),
                    ClipToBounds = true,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new Image
                    {
                        Source = new Bitmap(item.AvatarPath),
                        Stretch = Stretch.UniformToFill
                    }
                };
                content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { avatar, textCol }
                };
            }
            catch
            {
                // 头像损坏时静默回退纯文字展示。
            }
        }

        return content;
    }

    private Control BuildRemainingStudentCard(StudentRecord student)
    {
        var initial = string.IsNullOrWhiteSpace(student.Name) ? "?" : student.Name.Trim()[0].ToString();
        var colorIdx = Math.Abs(student.Name.GetHashCode(StringComparison.Ordinal)) % StageAvatarPalette.Length;

        var badge = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Background = new SolidColorBrush(StageAvatarPalette[colorIdx]),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = initial,
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var subParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(student.Id)) subParts.Add($"#{student.Id}");
        if (!string.IsNullOrWhiteSpace(student.Group)) subParts.Add(student.Group);
        if (!string.IsNullOrWhiteSpace(student.Gender)) subParts.Add(student.Gender);

        var info = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = student.Name,
                    FontSize = 13.5,
                    FontWeight = FontWeight.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis
                },
                new TextBlock
                {
                    Text = subParts.Count > 0 ? string.Join(" · ", subParts) : "未分组",
                    FontSize = 11.5,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            }
        };

        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("Auto,*"), ColumnSpacing = 10 };
        grid.Children.Add(SetCol(badge, 0));
        grid.Children.Add(SetCol(info, 1));

        return new Border
        {
            Width = 182,
            Margin = new Thickness(0, 0, 8, 8),
            Padding = new Thickness(10, 9),
            CornerRadius = new CornerRadius(8),
            Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF"),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#24888888"),
            BorderThickness = new Thickness(1),
            Child = grid
        };
    }

    private Control BuildRemainingPrizeCard(LotteryPrize prize)
    {
        return new Border
        {
            Width = 182,
            Margin = new Thickness(0, 0, 8, 8),
            Padding = new Thickness(12, 10),
            CornerRadius = new CornerRadius(8),
            Background = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF"),
            BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#24888888"),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Spacing = 3,
                Children =
                {
                    new TextBlock { Text = prize.Name, FontSize = 13.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = prize.TierLabel, FontSize = 11.5, Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280") },
                    new TextBlock { Text = $"剩余 {prize.RemainingStock} / {prize.TotalStock}", FontSize = 12, FontWeight = FontWeight.Medium }
                }
            }
        };
    }

    // 控件构建助手

    private List<StudentRecord> GetFilteredStudents(ClassRoster roster)
    {
        IEnumerable<StudentRecord> query = roster.Students.Where(s => s.IsActive);
        if (!string.IsNullOrWhiteSpace(_selectedGroup) && _selectedGroup != "全部")
        {
            query = query.Where(s => string.Equals(s.Group, _selectedGroup, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrWhiteSpace(_selectedGender) && _selectedGender != "全部")
        {
            query = query.Where(s => string.Equals(s.Gender, _selectedGender, StringComparison.OrdinalIgnoreCase));
        }
        return query.ToList();
    }

    private Grid BuildCountStepper(int current, int min, int max, Action<int> onDelta)
    {
        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("36,*,36"), ColumnSpacing = 8 };

        var minusBtn = new Button
        {
            Width = 36,
            Height = 36,
            Padding = new Thickness(0),
            FontSize = 20,
            Content = "−",
            IsEnabled = current > min,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        minusBtn.Click += (_, _) => onDelta(-1);

        var countText = new TextBlock
        {
            Text = current.ToString(),
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        var plusBtn = new Button
        {
            Width = 36,
            Height = 36,
            Padding = new Thickness(0),
            FontSize = 20,
            Content = "+",
            IsEnabled = current < max,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        plusBtn.Click += (_, _) => onDelta(1);

        grid.Children.Add(SetCol(minusBtn, 0));
        grid.Children.Add(SetCol(countText, 1));
        grid.Children.Add(SetCol(plusBtn, 2));
        return grid;
    }

    private Grid BuildRangeRow(string label, int value, Action<int> onChanged)
    {
        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("30,*"), ColumnSpacing = 6 };
        grid.Children.Add(SetCol(new TextBlock
        {
            Text = label,
            FontSize = 13,
            Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        }, 0));

        var num = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 100000,
            Increment = 1,
            FormatString = "0",
            Height = 36,
            Value = value,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        num.ValueChanged += (_, _) =>
        {
            var next = (int)Math.Round((double)(num.Value ?? 0));
            if (next != value)
            {
                onChanged(next);
            }
        };
        grid.Children.Add(SetCol(num, 1));
        return grid;
    }

    private Control BuildSegmentedPivot(string[] titles, int activeIndex, Action<int> onSelected)
    {
        var accent = ResolveBrush("AccentFillColorDefaultBrush", "#FF0067C0");
        var activeBg = ResolveBrush("CardBackgroundFillColorDefaultBrush", "#FFFFFFFF");
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };

        for (var i = 0; i < titles.Length; i++)
        {
            var idx = i;
            var isActive = i == activeIndex;
            var itemGrid = new Grid { RowDefinitions = RowDefinitions.Parse("*,2.5") };
            itemGrid.Children.Add(new TextBlock
            {
                Text = titles[i],
                FontSize = 13,
                FontWeight = isActive ? FontWeight.SemiBold : FontWeight.Normal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16, 6, 16, 5)
            });
            itemGrid.Children.Add(SetRow(new Border
            {
                Height = 2.5,
                Width = 24,
                CornerRadius = new CornerRadius(1.5),
                Background = accent,
                HorizontalAlignment = HorizontalAlignment.Center,
                Opacity = isActive ? 1 : 0
            }, 1));

            var btn = new Button
            {
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                Background = isActive ? activeBg : Brushes.Transparent,
                BorderThickness = new Thickness(isActive ? 1 : 0),
                BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#24888888"),
                Content = itemGrid
            };
            btn.Click += (_, _) => onSelected(idx);
            panel.Children.Add(btn);
        }

        return new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(3),
            Background = ResolveBrush("SolidBackgroundFillColorSecondaryBrush", "#FFF3F3F3"),
            BorderThickness = new Thickness(1),
            BorderBrush = ResolveBrush("DividerStrokeColorDefaultBrush", "#20888888"),
            Child = panel
        };
    }

    private Border BuildHistoryHeader(string colSpec, params string[] headers)
    {
        var grid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse(colSpec),
            Margin = new Thickness(14, 9)
        };
        for (var i = 0; i < headers.Length; i++)
        {
            grid.Children.Add(SetCol(new TextBlock
            {
                Text = headers[i],
                FontSize = 12,
                FontWeight = FontWeight.Medium,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF5C5C5C"),
                VerticalAlignment = VerticalAlignment.Center
            }, i));
        }

        return new Border
        {
            CornerRadius = new CornerRadius(5, 5, 0, 0),
            Background = ResolveBrush("SolidBackgroundFillColorSecondaryBrush", "#FFF5F5F5"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = ResolveBrush("DividerStrokeColorDefaultBrush", "#22888888"),
            Child = grid
        };
    }

    private Border BuildHistoryDataRow(string colSpec, params string[] cells)
    {
        var grid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse(colSpec),
            Margin = new Thickness(14, 10)
        };
        for (var i = 0; i < cells.Length; i++)
        {
            grid.Children.Add(SetCol(new TextBlock
            {
                Text = cells[i],
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            }, i));
        }

        return new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = ResolveBrush("DividerStrokeColorDefaultBrush", "#1C888888"),
            Child = grid
        };
    }

    private Control CreateEmptyTablePlaceholder(string text) => new TextBlock
    {
        Text = text,
        FontSize = 13,
        Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280"),
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 48)
    };

    private Control BuildPaginationBar(int currentPage, int totalPages, int totalItems, Action<int> onNavigate)
    {
        var prevBtn = new Button
        {
            Content = "上一页",
            Height = 32,
            Padding = new Thickness(14, 0),
            IsEnabled = currentPage > 1
        };
        prevBtn.Click += (_, _) => onNavigate(currentPage - 1);

        var pageBox = new TextBox
        {
            Width = 108,
            Height = 32,
            Text = currentPage.ToString(),
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        pageBox.LostFocus += (_, _) =>
        {
            if (int.TryParse(pageBox.Text?.Trim(), out var parsed) && parsed != currentPage)
            {
                onNavigate(parsed);
            }
            else
            {
                pageBox.Text = currentPage.ToString();
            }
        };

        var nextBtn = new Button
        {
            Content = "下一页",
            Height = 32,
            Padding = new Thickness(14, 0),
            IsEnabled = currentPage < totalPages
        };
        nextBtn.Click += (_, _) => onNavigate(currentPage + 1);

        return new StackPanel
        {
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = $"第 {currentPage} / {totalPages} 页 · 共 {totalItems} 条",
                    FontSize = 12.5,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF5C5C5C"),
                    HorizontalAlignment = HorizontalAlignment.Center
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { prevBtn, pageBox, nextBtn }
                }
            }
        };
    }

    private static ComboBox CreateCenteredComboBox() => new()
    {
        Height = 36,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Center
    };

    private static ComboBox CreateKeyedCenteredComboBox(
        IReadOnlyList<(string Key, string Label)> items,
        string currentKey,
        Action<string> onChanged)
    {
        var combo = CreateCenteredComboBox();
        var selectedIdx = 0;
        for (var i = 0; i < items.Count; i++)
        {
            combo.Items.Add(new ComboBoxItem
            {
                Content = items[i].Label,
                Tag = items[i].Key,
                HorizontalContentAlignment = HorizontalAlignment.Center
            });
            if (string.Equals(items[i].Key, currentKey, StringComparison.OrdinalIgnoreCase))
            {
                selectedIdx = i;
            }
        }
        combo.SelectedIndex = selectedIdx;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: string key })
            {
                onChanged(key);
            }
        };
        return combo;
    }

    private static ComboBox CreateKeyedComboBox(
        IReadOnlyList<(string Key, string Label)> items,
        string currentKey,
        Action<string> onChanged)
    {
        var combo = new ComboBox
        {
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var selectedIdx = 0;
        for (var i = 0; i < items.Count; i++)
        {
            combo.Items.Add(new ComboBoxItem { Content = items[i].Label, Tag = items[i].Key });
            if (string.Equals(items[i].Key, currentKey, StringComparison.OrdinalIgnoreCase))
            {
                selectedIdx = i;
            }
        }
        combo.SelectedIndex = selectedIdx;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: string key })
            {
                onChanged(key);
            }
        };
        return combo;
    }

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
