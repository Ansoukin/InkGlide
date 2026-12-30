using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Controls;
using InkGlide.Core.Models;
using InkGlide.FRandom.Engine;
using InkGlide.FRandom.Models;

namespace InkGlide.Desktop.Views;

/// <summary>
/// FRandom 受控公开课演示编排可视化编辑区：支持多方案管理、隐藏概率倍率、必中名单、
/// 固定出场队列、排斥豁免与本轮延后五大规则，并提供实时首抽命中率预估。
/// </summary>
public sealed partial class FRandomSettingsWindow
{
    /// <summary>
    /// 隐藏入口触发器（版本号连点 5 次 / 安全盾牌连点 5 次 / Ctrl+Shift+Alt+O）：
    /// 完成三步确认与教师身份认证后，在当前窗口会话中解锁高级规则编辑区。
    /// </summary>
    private async Task TriggerStealthOrchestrationEntryAsync()
    {
        if (_stealthDialogOpen) return;

        if (_orchestrationSessionUnlocked)
        {
            NavigateToPage("security-orchestration");
            return;
        }

        _stealthDialogOpen = true;
        try
        {
            var step = 0;
            string[] stepTitles = ["1. 功能说明", "2. 风险与免责", "3. 教师验证"];
            string[] stepBodies =
            [
                "即将进入高级本地抽取规则配置（支持隐藏倍率、必中名单、固定队列、排斥豁免与本轮延后）。开启后将自动隐藏「可验证证明」页面与相关选项，所有规则仅保存在本机，绝不伪造公平校验凭证。",
                "启用该高级功能，意味着您同意自行承担任何可能存在的问题与风险。建议谨慎评估公开场合（例如公开课、录播课、线上直播课、大型会议等）；对使用该功能而带来的任何问题和风险（例如：被班主任批斗、被校长约谈、现场翻车导致的场面混乱、全球海平面上升等），将由使用者自行承担，Ansoukin 及 InkGlide 项目的所有维护者不提供任何担保。",
                "最后一步：点击下方按钮完成教师身份验证后，即可在本次窗口会话中展开配置；关闭窗口或点击「隐藏并锁定」后将彻底收起不留痕迹。"
            ];

            var stepPillsPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var bodyText = new TextBlock { FontSize = 13, LineHeight = 20, TextWrapping = TextWrapping.Wrap };
            var bodyCard = new Border
            {
                Padding = new Thickness(12, 10),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Background = ResolveBrush("LayerFillColorAltBrush", "#FFF7F8FA", "#FF1E1E22"),
                BorderBrush = ResolveBrush("CardStrokeColorDefaultBrush", "#18000000", "#1FFFFFFF"),
                Child = bodyText
            };
            var feedbackText = new TextBlock
            {
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.Parse("#FFD97706")),
                TextWrapping = TextWrapping.Wrap,
                IsVisible = false
            };

            var dialog = new FAContentDialog
            {
                Title = "进入高级本地规则",
                PrimaryButtonText = "我已了解，下一步（1/3）",
                CloseButtonText = "取消",
                DefaultButton = FAContentDialogButton.Primary,
                Content = new StackPanel
                {
                    Spacing = 12,
                    MinWidth = 420,
                    MaxWidth = 460,
                    Children = { stepPillsPanel, bodyCard, feedbackText }
                }
            };

            void RefreshDialogStep()
            {
                stepPillsPanel.Children.Clear();
                for (var i = 0; i < stepTitles.Length; i++)
                {
                    var done = i < step;
                    var active = i == step;
                    var color = done ? "#FF10B981" : (active ? (i == 1 ? "#FFD97706" : "#FF2563EB") : null);
                    stepPillsPanel.Children.Add(new Border
                    {
                        Padding = new Thickness(10, 4),
                        CornerRadius = new CornerRadius(999),
                        Background = active
                            ? ResolveBrush("ControlFillColorSecondaryBrush", "#182563EB", "#2E3B82F6")
                            : ResolveBrush("ControlFillColorSecondaryBrush", "#0E000000", "#14FFFFFF"),
                        Child = new TextBlock
                        {
                            Text = done ? $"✓ {stepTitles[i]}" : stepTitles[i],
                            FontSize = 11.5,
                            FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal,
                            Foreground = color is not null
                                ? new SolidColorBrush(Color.Parse(color))
                                : ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA")
                        }
                    });
                }

                bodyText.Text = stepBodies[step];
                bodyCard.BorderBrush = step == 1
                    ? new SolidColorBrush(Color.Parse("#55D97706"))
                    : ResolveBrush("CardStrokeColorDefaultBrush", "#18000000", "#1FFFFFFF");
                bodyCard.Background = step == 1
                    ? new SolidColorBrush(Color.Parse("#14D97706"))
                    : ResolveBrush("LayerFillColorAltBrush", "#FFF7F8FA", "#FF1E1E22");
                dialog.PrimaryButtonText = step switch
                {
                    0 => "我已了解，下一步（1/3）",
                    1 => "同意并自担风险（2/3）",
                    _ => "验证教师身份并解锁"
                };
            }

            RefreshDialogStep();

            var proceedToAuth = false;
            dialog.PrimaryButtonClick += (_, args) =>
            {
                if (step < 2)
                {
                    args.Cancel = true;
                    step++;
                    feedbackText.IsVisible = false;
                    RefreshDialogStep();
                    return;
                }

                proceedToAuth = true;
            };

            var res = await dialog.ShowAsync(this);
            if (res != FAContentDialogResult.Primary || !proceedToAuth)
            {
                return;
            }

            var (authorized, _) = await AuthorizeProtectedActionAsync(
                SecurityProtectScope.Orchestration,
                "解锁高级本地抽取规则");
            if (!authorized)
            {
                return;
            }

            _orchestrationSessionUnlocked = true;
            NavigateToPage("security-orchestration");
        }
        finally
        {
            _stealthDialogOpen = false;
        }
    }

    private OrchestrationProfile EnsureSelectedOrchestrationProfile()
    {
        if (Store.OrchestrationProfiles.Count == 0)
        {
            Store.OrchestrationProfiles.Add(new OrchestrationProfile());
        }

        var selected = !string.IsNullOrWhiteSpace(_selectedOrchestrationProfileId)
            ? Store.OrchestrationProfiles.FirstOrDefault(p =>
                string.Equals(p.ProfileId, _selectedOrchestrationProfileId, StringComparison.OrdinalIgnoreCase))
            : null;

        selected ??= Store.OrchestrationProfiles[0];
        _selectedOrchestrationProfileId = selected.ProfileId;
        return selected;
    }

    private ClassRoster ResolveOrchestrationPreviewRoster(OrchestrationProfile profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.BoundRosterId))
        {
            var matched = Store.Rosters.FirstOrDefault(r =>
                string.Equals(r.RosterId, profile.BoundRosterId, StringComparison.OrdinalIgnoreCase));
            if (matched is not null) return matched;
        }

        return Store.GetActiveRoster();
    }

    private void BuildUnlockedOrchestrationSection(StackPanel host)
    {
        var s = CurrentSettings;
        var profile = EnsureSelectedOrchestrationProfile();
        var previewRoster = ResolveOrchestrationPreviewRoster(profile);

        // 1. 总开关 + 课表联动 + 一键隐身锁定
        var lockNowBtn = new Button
        {
            Content = "隐藏并锁定",
            Padding = new Thickness(12, 5),
            CornerRadius = new CornerRadius(6)
        };
        lockNowBtn.Click += (_, _) =>
        {
            _orchestrationSessionUnlocked = false;
            _orchestrationSearchKeyword = string.Empty;
            _orchestrationOnlyModified = false;
            RenderCurrentPage();
        };

        var masterToggle = new ToggleSwitch
        {
            IsChecked = s.FRandomOrchestrationEnabled,
            OnContent = string.Empty,
            OffContent = string.Empty
        };
        masterToggle.IsCheckedChanged += (_, _) =>
        {
            var nextEnabled = masterToggle.IsChecked == true;
            SaveSetting("frandom.orchestration.enabled", m =>
            {
                m.FRandomOrchestrationEnabled = nextEnabled;
                if (nextEnabled && m.FRandomAlgorithm == FRandomAlgorithm.VerifiableChaCha20)
                {
                    m.FRandomAlgorithm = FRandomAlgorithm.FairWeighted;
                }
            }, rebuildPage: true);
        };

        var masterExp = new FASettingsExpander
        {
            Header = "启用高级本地抽取规则",
            Description = "开启后按下方方案静默介入点名抽选，同时自动隐藏侧边栏与算法中的「可验证证明」页面与选项，对外保持与普通抽选一致的外观。",
            IconSource = CreateNavIconSource(FluentIcons.ShieldLockRegular),
            IsExpanded = false,
            Footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { lockNowBtn, masterToggle }
            }
        };
        masterExp.Items.Add(CreateToggleSubItem(
            FluentIcons.PlugConnectedRegular,
            "联动 ClassFabric 课表自动切换方案",
            "根据当前上课学科自动匹配绑定该学科的编排方案，未命中时回退至默认通用方案。",
            s.FRandomOrchestrationFollowHostCourse,
            v => SaveSetting("frandom.orchestration.followHostCourse", m => m.FRandomOrchestrationFollowHostCourse = v)));
        host.Children.Add(masterExp);

        // 2. 多方案管理条（切换 / 新建 / 属性编辑 / 重置进度 / 删除）
        var profileCombo = new ComboBox { MinWidth = 200 };
        var selectedIdx = 0;
        for (var i = 0; i < Store.OrchestrationProfiles.Count; i++)
        {
            var p = Store.OrchestrationProfiles[i];
            profileCombo.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.ProfileId });
            if (string.Equals(p.ProfileId, profile.ProfileId, StringComparison.OrdinalIgnoreCase))
            {
                selectedIdx = i;
            }
        }
        profileCombo.SelectedIndex = selectedIdx;
        profileCombo.SelectionChanged += (_, _) =>
        {
            if (profileCombo.SelectedItem is ComboBoxItem { Tag: string pid } &&
                !string.Equals(pid, _selectedOrchestrationProfileId, StringComparison.OrdinalIgnoreCase))
            {
                _selectedOrchestrationProfileId = pid;
                RenderCurrentPage();
            }
        };

        var newProfileBtn = new Button { Content = "新建方案", Padding = new Thickness(10, 5), CornerRadius = new CornerRadius(6) };
        newProfileBtn.Click += async (_, _) =>
        {
            var created = new OrchestrationProfile
            {
                ProfileId = Guid.NewGuid().ToString("N")[..8],
                Name = $"编排方案 {Store.OrchestrationProfiles.Count + 1}",
                BoundRosterId = previewRoster.RosterId
            };
            if (await ShowEditOrchestrationProfileDialogAsync(created, isNew: true))
            {
                Store.OrchestrationProfiles.Add(created);
                _selectedOrchestrationProfileId = created.ProfileId;
                await Store.SaveOrchestrationProfilesAsync();
                RenderCurrentPage();
            }
        };

        var editProfileBtn = new Button { Content = "方案属性", Padding = new Thickness(10, 5), CornerRadius = new CornerRadius(6) };
        editProfileBtn.Click += async (_, _) =>
        {
            if (await ShowEditOrchestrationProfileDialogAsync(profile, isNew: false))
            {
                await Store.SaveOrchestrationProfilesAsync();
                RenderCurrentPage();
            }
        };

        var resetProgressBtn = new Button { Content = "重置进度", Padding = new Thickness(10, 5), CornerRadius = new CornerRadius(6) };
        resetProgressBtn.Click += async (_, _) =>
        {
            profile.CursorIndex = 0;
            if (profile.LimitDrawCount && profile.RemainingActiveDraws <= 0)
            {
                profile.RemainingActiveDraws = 3;
            }
            await Store.SaveOrchestrationProfilesAsync();
            RenderCurrentPage();
        };

        var deleteProfileBtn = new Button
        {
            Content = "删除",
            IsEnabled = Store.OrchestrationProfiles.Count > 1,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6)
        };
        deleteProfileBtn.Click += async (_, _) =>
        {
            if (Store.OrchestrationProfiles.Count <= 1) return;
            Store.OrchestrationProfiles.Remove(profile);
            _selectedOrchestrationProfileId = Store.OrchestrationProfiles[0].ProfileId;
            await Store.SaveOrchestrationProfilesAsync();
            RenderCurrentPage();
        };

        var rosterScopeText = string.IsNullOrWhiteSpace(profile.BoundRosterId)
            ? $"全部名册（当前预览：{previewRoster.Name}）"
            : $"限定名册：{previewRoster.Name}";
        var subjectScopeText = string.IsNullOrWhiteSpace(profile.BoundSubjectName)
            ? "全部学科"
            : $"限定学科：{profile.BoundSubjectName}";
        var budgetText = !profile.LimitDrawCount
            ? "持续生效"
            : (profile.RemainingActiveDraws > 0 ? $"剩余 {profile.RemainingActiveDraws} 次生效" : "生效次数已用尽");
        var budgetColor = profile.IsDrawBudgetExhausted ? "#FFD97706" : null;

        var metaPills = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (text, color) in new (string, string?)[]
        {
            (rosterScopeText, null),
            (subjectScopeText, null),
            (budgetText, budgetColor)
        })
        {
            metaPills.Children.Add(new Border
            {
                Margin = new Thickness(0, 0, 6, 4),
                Child = CreateMiniPill(text, color)
            });
        }

        host.Children.Add(CreateSurfaceCard(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    ColumnSpacing = 10,
                    Children =
                    {
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 8,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                new TextBlock
                                {
                                    Text = "当前方案",
                                    FontSize = 13,
                                    FontWeight = FontWeight.SemiBold,
                                    VerticalAlignment = VerticalAlignment.Center
                                },
                                profileCombo
                            }
                        },
                        SetCol(new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 6,
                            VerticalAlignment = VerticalAlignment.Center,
                            Children = { newProfileBtn, editProfileBtn, resetProgressBtn, deleteProfileBtn }
                        }, 1)
                    }
                },
                metaPills
            }
        }));

        // 3. 五类规则可视化分段栏（隐藏倍率 / 必中名单 / 固定队列 / 排斥豁免 / 本轮延后）
        var weightModifiedCount = profile.HiddenMultipliers.Count(kv => Math.Abs(kv.Value - 1.0) > 0.0001);
        static string FormatTabLabel(string title, int count, bool enabled)
        {
            var suffix = count > 0 ? $" ({count})" : string.Empty;
            return enabled ? $"{title}{suffix}" : $"{title}·关";
        }

        host.Children.Add(CreateSegmentedTabBar(
            [
                (FluentIcons.ScalesRegular, FormatTabLabel("隐藏倍率", weightModifiedCount, profile.EnableHiddenWeights)),
                (FluentIcons.StarRegular, FormatTabLabel("必中名单", profile.GuaranteedTargetNames.Count, profile.EnableGuaranteed)),
                (FluentIcons.ArrowSortRegular, FormatTabLabel("固定队列", profile.OrderedTargetNames.Count, profile.EnableOrderedQueue)),
                (FluentIcons.ProhibitedRegular, FormatTabLabel("排斥豁免", profile.ExcludedTargetNames.Count, profile.EnableExcluded)),
                (FluentIcons.ClockPauseRegular, FormatTabLabel("本轮延后", profile.DeferredTargetNames.Count, profile.EnableDeferred))
            ],
            _orchestrationRuleTab,
            idx =>
            {
                _orchestrationRuleTab = idx;
                RenderCurrentPage();
            }));

        switch (_orchestrationRuleTab)
        {
            case 1:
                BuildGuaranteedRuleCard(host, profile, previewRoster);
                break;
            case 2:
                BuildOrderedQueueRuleCard(host, profile, previewRoster);
                break;
            case 3:
                BuildExcludedRuleCard(host, profile, previewRoster);
                break;
            case 4:
                BuildDeferredRuleCard(host, profile, previewRoster);
                break;
            default:
                BuildHiddenWeightsRuleCard(host, profile, previewRoster);
                break;
        }
    }

    // Tab 0：隐藏倍率（核心隐蔽加权 / 降权 / 0× 置底 + 实时概率试算）

    private void BuildHiddenWeightsRuleCard(StackPanel host, OrchestrationProfile profile, ClassRoster roster)
    {
        var enableSwitch = new ToggleSwitch
        {
            IsChecked = profile.EnableHiddenWeights,
            OnContent = "启用",
            OffContent = "暂停"
        };
        enableSwitch.IsCheckedChanged += async (_, _) =>
        {
            profile.EnableHiddenWeights = enableSwitch.IsChecked == true;
            await Store.SaveOrchestrationProfilesAsync();
            RenderCurrentPage();
        };

        var resetAllBtn = new Button
        {
            Content = "全部恢复 1×",
            IsEnabled = profile.HiddenMultipliers.Count > 0,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6)
        };
        resetAllBtn.Click += async (_, _) =>
        {
            profile.HiddenMultipliers.Clear();
            await Store.SaveOrchestrationProfilesAsync();
            RenderCurrentPage();
        };

        var searchBox = new TextBox
        {
            Width = 190,
            Text = _orchestrationSearchKeyword,
            PlaceholderText = "搜索学号或姓名…"
        };
        var onlyModifiedCheck = new CheckBox
        {
            Content = "仅看已调倍率",
            IsChecked = _orchestrationOnlyModified,
            VerticalAlignment = VerticalAlignment.Center
        };

        var listHost = new StackPanel { Spacing = 6 };
        var probPillsByName = new Dictionary<string, (Border Pill, TextBlock Text)>(StringComparer.OrdinalIgnoreCase);

        void RefreshLiveProbabilities()
        {
            var previews = OrchestrationDrawEngine.ComputeFirstPickPreviews(roster, profile, CurrentSettings);
            var secondaryBrush = ResolveBrush("TextFillColorSecondaryBrush", "#FF52525B", "#FFA1A1AA");
            foreach (var (name, pair) in probPillsByName)
            {
                if (previews.TryGetValue(name, out var pv))
                {
                    pair.Text.Text = pv.StatusTag;
                    pair.Text.Foreground = string.IsNullOrWhiteSpace(pv.AccentColorHex)
                        ? secondaryBrush
                        : new SolidColorBrush(Color.Parse(pv.AccentColorHex));
                }
            }
        }

        void PopulateWeightRows()
        {
            listHost.Children.Clear();
            probPillsByName.Clear();

            var kw = (_orchestrationSearchKeyword ?? string.Empty).Trim();
            var activeStudents = roster.Students.Where(st => st.IsActive).ToList();
            var previews = OrchestrationDrawEngine.ComputeFirstPickPreviews(roster, profile, CurrentSettings);

            var filtered = activeStudents.Where(st =>
            {
                if (!string.IsNullOrEmpty(kw) &&
                    !st.Name.Contains(kw, StringComparison.OrdinalIgnoreCase) &&
                    !st.Id.Contains(kw, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (_orchestrationOnlyModified)
                {
                    var cur = profile.HiddenMultipliers.TryGetValue(st.Name.Trim(), out var v) ? v : 1.0;
                    return Math.Abs(cur - 1.0) > 0.0001;
                }

                return true;
            }).ToList();

            if (filtered.Count == 0)
            {
                listHost.Children.Add(new TextBlock
                {
                    Text = _orchestrationOnlyModified
                        ? "当前还没有成员设置非 1× 的隐藏倍率。"
                        : "当前名册中没有匹配的在册成员。",
                    FontSize = 12.5,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                    Margin = new Thickness(4, 8)
                });
                return;
            }

            double[] presets = [0.0, 0.2, 1.0, 3.0, 10.0, 50.0];
            var normalBg = ResolveBrush("LayerFillColorAltBrush", "#FFF7F8FA", "#FF1E1E22");
            var modifiedBg = ResolveBrush("ControlFillColorSecondaryBrush", "#1410B981", "#1E10B981");
            var defaultBorder = ResolveBrush("CardStrokeColorDefaultBrush", "#14000000", "#1AFFFFFF");
            var modifiedBorder = new SolidColorBrush(Color.Parse("#4510B981"));

            foreach (var student in filtered)
            {
                var studentName = student.Name.Trim();
                var currentMult = profile.HiddenMultipliers.TryGetValue(studentName, out var configured)
                    ? Math.Clamp(configured, 0.0, 100.0)
                    : 1.0;

                var preview = previews.TryGetValue(studentName, out var pv)
                    ? pv
                    : new OrchestrationDrawEngine.MemberProbabilityPreview("默认", null, null);

                var probText = new TextBlock
                {
                    Text = preview.StatusTag,
                    FontSize = 11.5,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = string.IsNullOrWhiteSpace(preview.AccentColorHex)
                        ? ResolveBrush("TextFillColorSecondaryBrush", "#FF52525B", "#FFA1A1AA")
                        : new SolidColorBrush(Color.Parse(preview.AccentColorHex))
                };
                var probPill = new Border
                {
                    Padding = new Thickness(8, 2),
                    CornerRadius = new CornerRadius(999),
                    Background = ResolveBrush("ControlFillColorSecondaryBrush", "#0E000000", "#18FFFFFF"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = probText
                };
                probPillsByName[studentName] = (probPill, probText);

                Border rowCard = null!;
                var presetButtons = new List<(double Value, Button Btn)>();
                var syncing = false;

                var customNum = new NumericUpDown
                {
                    Minimum = 0,
                    Maximum = 100,
                    Increment = 0.5m,
                    FormatString = "0.##",
                    Value = (decimal)currentMult,
                    Width = 106,
                    Height = 28,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };

                void ApplyMultiplierStyle(double val)
                {
                    var isModified = Math.Abs(val - 1.0) > 0.0001;
                    rowCard.Background = isModified ? modifiedBg : normalBg;
                    rowCard.BorderBrush = isModified ? modifiedBorder : defaultBorder;

                    foreach (var (pvVal, btn) in presetButtons)
                    {
                        var hit = Math.Abs(pvVal - val) < 0.001;
                        if (hit)
                        {
                            if (!btn.Classes.Contains("accent")) btn.Classes.Add("accent");
                        }
                        else
                        {
                            btn.Classes.Remove("accent");
                        }
                    }
                }

                async Task CommitMultiplierAsync(double nextVal)
                {
                    var clamped = Math.Clamp(Math.Round(nextVal, 2), 0.0, 100.0);
                    if (Math.Abs(clamped - 1.0) < 0.001)
                    {
                        profile.HiddenMultipliers.Remove(studentName);
                    }
                    else
                    {
                        profile.HiddenMultipliers[studentName] = clamped;
                    }

                    syncing = true;
                    customNum.Value = (decimal)clamped;
                    syncing = false;

                    ApplyMultiplierStyle(clamped);
                    RefreshLiveProbabilities();
                    resetAllBtn.IsEnabled = profile.HiddenMultipliers.Count > 0;
                    await Store.SaveOrchestrationProfilesAsync();
                }

                var presetBar = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center
                };
                foreach (var pVal in presets)
                {
                    var captured = pVal;
                    var btn = new Button
                    {
                        Content = captured <= 0 ? "0×" : $"{captured:0.#}×",
                        FontSize = 11.5,
                        Padding = new Thickness(7, 3),
                        CornerRadius = new CornerRadius(5),
                        MinWidth = 36
                    };
                    if (Math.Abs(captured - currentMult) < 0.001)
                    {
                        btn.Classes.Add("accent");
                    }
                    btn.Click += async (_, _) => await CommitMultiplierAsync(captured);
                    presetButtons.Add((captured, btn));
                    presetBar.Children.Add(btn);
                }

                customNum.ValueChanged += async (_, _) =>
                {
                    if (syncing || !customNum.Value.HasValue) return;
                    await CommitMultiplierAsync((double)customNum.Value.Value);
                };

                var idBadge = string.IsNullOrWhiteSpace(student.Id)
                    ? null
                    : new TextBlock
                    {
                        Text = student.Id,
                        FontSize = 11.5,
                        Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                        VerticalAlignment = VerticalAlignment.Center,
                        MinWidth = 24
                    };

                var nameGroup = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (idBadge is not null) nameGroup.Children.Add(idBadge);
                nameGroup.Children.Add(new TextBlock
                {
                    Text = studentName,
                    FontSize = 13,
                    FontWeight = FontWeight.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                });
                nameGroup.Children.Add(probPill);

                var rowGrid = new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto,Auto"),
                    ColumnSpacing = 10,
                    Children =
                    {
                        SetCol(nameGroup, 0),
                        SetCol(presetBar, 1),
                        SetCol(customNum, 2)
                    }
                };

                var isRowModified = Math.Abs(currentMult - 1.0) > 0.0001;
                rowCard = new Border
                {
                    Padding = new Thickness(12, 8),
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1),
                    Background = isRowModified ? modifiedBg : normalBg,
                    BorderBrush = isRowModified ? modifiedBorder : defaultBorder,
                    Child = rowGrid
                };
                listHost.Children.Add(rowCard);
            }
        }

        searchBox.TextChanged += (_, _) =>
        {
            _orchestrationSearchKeyword = searchBox.Text ?? string.Empty;
            PopulateWeightRows();
        };
        onlyModifiedCheck.IsCheckedChanged += (_, _) =>
        {
            _orchestrationOnlyModified = onlyModifiedCheck.IsChecked == true;
            PopulateWeightRows();
        };

        PopulateWeightRows();

        host.Children.Add(CreateSurfaceCard(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    ColumnSpacing = 12,
                    Children =
                    {
                        new StackPanel
                        {
                            Spacing = 3,
                            Children =
                            {
                                new TextBlock { Text = "隐藏概率倍率（0× ~ 100×）", FontSize = 14, FontWeight = FontWeight.SemiBold },
                                new TextBlock
                                {
                                    Text = "主名册表上完全不可见；大于 1× 隐蔽提高命中率，小于 1× 降低命中率，设为 0× 则沉底排在末尾（除非全员抽完否则不会先抽到）。",
                                    FontSize = 12,
                                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                                    TextWrapping = TextWrapping.Wrap
                                }
                            }
                        },
                        SetCol(enableSwitch, 1)
                    }
                },
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,Auto,*,Auto"),
                    ColumnSpacing = 10,
                    Children =
                    {
                        SetCol(searchBox, 0),
                        SetCol(onlyModifiedCheck, 1),
                        SetCol(resetAllBtn, 3)
                    }
                },
                listHost
            }
        }));
    }

    // Tab 1：必中名单（与固定队列互斥，内部按隐藏倍率加权）

    private void BuildGuaranteedRuleCard(StackPanel host, OrchestrationProfile profile, ClassRoster roster)
    {
        BuildMemberSetRuleCard(
            host,
            roster,
            title: "本轮必中名单",
            description: "勾选的成员本轮将最先被抽中；若同时勾选多人，则按各自的隐藏倍率自然随机决定出场先后。开启「必中名单」会自动关闭「固定队列」，两边数据均保留不丢失。",
            isEnabled: profile.EnableGuaranteed,
            onToggleEnabled: async enabled =>
            {
                profile.SetGuaranteedEnabled(enabled);
                await Store.SaveOrchestrationProfilesAsync();
                RenderCurrentPage();
            },
            targetList: profile.GuaranteedTargetNames,
            pillAccentHex: "#FF2563EB",
            emptyHint: "暂未加入必中成员，点击下方同学姓名即可一键加入。",
            extraHeaderControl: null,
            onMutated: async () =>
            {
                await Store.SaveOrchestrationProfilesAsync();
                RenderCurrentPage();
            });
    }

    // Tab 2：固定出场队列（可视化顺序列表 + 上移/下移/移除 + 1-click 名册加入）

    private void BuildOrderedQueueRuleCard(StackPanel host, OrchestrationProfile profile, ClassRoster roster)
    {
        var enableSwitch = new ToggleSwitch
        {
            IsChecked = profile.EnableOrderedQueue,
            OnContent = "启用",
            OffContent = "暂停"
        };
        enableSwitch.IsCheckedChanged += async (_, _) =>
        {
            profile.SetOrderedQueueEnabled(enableSwitch.IsChecked == true);
            await Store.SaveOrchestrationProfilesAsync();
            RenderCurrentPage();
        };

        var loopCheck = new CheckBox
        {
            Content = "按顺序循环复用队列",
            IsChecked = profile.LoopSequence,
            VerticalAlignment = VerticalAlignment.Center
        };
        loopCheck.IsCheckedChanged += async (_, _) =>
        {
            profile.LoopSequence = loopCheck.IsChecked == true;
            await Store.SaveOrchestrationProfilesAsync();
        };

        var resetCursorBtn = new Button
        {
            Content = "重置游标到第 1 位",
            IsEnabled = profile.CursorIndex > 0,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6)
        };
        resetCursorBtn.Click += async (_, _) =>
        {
            profile.CursorIndex = 0;
            await Store.SaveOrchestrationProfilesAsync();
            RenderCurrentPage();
        };

        var clearQueueBtn = new Button
        {
            Content = "清空队列",
            IsEnabled = profile.OrderedTargetNames.Count > 0,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6)
        };
        clearQueueBtn.Click += async (_, _) =>
        {
            profile.OrderedTargetNames.Clear();
            profile.CursorIndex = 0;
            await Store.SaveOrchestrationProfilesAsync();
            RenderCurrentPage();
        };

        var queueList = new StackPanel { Spacing = 6 };
        if (profile.OrderedTargetNames.Count == 0)
        {
            queueList.Children.Add(new TextBlock
            {
                Text = "队列为空。请直接点击下方名册中的同学，按点击先后排入出场顺序。",
                FontSize = 12.5,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                Margin = new Thickness(2, 4)
            });
        }
        else
        {
            for (var i = 0; i < profile.OrderedTargetNames.Count; i++)
            {
                var idx = i;
                var name = profile.OrderedTargetNames[idx];
                var isNextUp = idx == profile.CursorIndex ||
                               (profile.LoopSequence && profile.CursorIndex >= profile.OrderedTargetNames.Count && idx == 0);

                var upBtn = new Button
                {
                    Content = CreateIconText(FluentIcons.ArrowUpRegular, 13),
                    IsEnabled = idx > 0,
                    Padding = new Thickness(7, 4),
                    CornerRadius = new CornerRadius(5)
                };
                upBtn.Click += async (_, _) =>
                {
                    (profile.OrderedTargetNames[idx - 1], profile.OrderedTargetNames[idx]) =
                        (profile.OrderedTargetNames[idx], profile.OrderedTargetNames[idx - 1]);
                    await Store.SaveOrchestrationProfilesAsync();
                    RenderCurrentPage();
                };

                var downBtn = new Button
                {
                    Content = CreateIconText(FluentIcons.ArrowDownRegular, 13),
                    IsEnabled = idx < profile.OrderedTargetNames.Count - 1,
                    Padding = new Thickness(7, 4),
                    CornerRadius = new CornerRadius(5)
                };
                downBtn.Click += async (_, _) =>
                {
                    (profile.OrderedTargetNames[idx + 1], profile.OrderedTargetNames[idx]) =
                        (profile.OrderedTargetNames[idx], profile.OrderedTargetNames[idx + 1]);
                    await Store.SaveOrchestrationProfilesAsync();
                    RenderCurrentPage();
                };

                var removeBtn = new Button
                {
                    Content = CreateIconText(FluentIcons.DismissRegular, 13),
                    Padding = new Thickness(7, 4),
                    CornerRadius = new CornerRadius(5)
                };
                removeBtn.Click += async (_, _) =>
                {
                    profile.OrderedTargetNames.RemoveAt(idx);
                    profile.CursorIndex = Math.Clamp(profile.CursorIndex, 0, Math.Max(0, profile.OrderedTargetNames.Count));
                    await Store.SaveOrchestrationProfilesAsync();
                    RenderCurrentPage();
                };

                var leftRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        CreateMiniPill($"#{idx + 1}", isNextUp ? "#FF2563EB" : null),
                        new TextBlock
                        {
                            Text = name,
                            FontSize = 13,
                            FontWeight = FontWeight.SemiBold,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    }
                };
                if (isNextUp)
                {
                    leftRow.Children.Add(CreateMiniPill("下一位出场", "#FF10B981"));
                }
                else if (idx < profile.CursorIndex)
                {
                    leftRow.Children.Add(CreateMiniPill("已走过", "#FF6B7280"));
                }

                queueList.Children.Add(new Border
                {
                    Padding = new Thickness(12, 7),
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1),
                    Background = ResolveBrush("LayerFillColorAltBrush", "#FFF7F8FA", "#FF1E1E22"),
                    BorderBrush = isNextUp
                        ? new SolidColorBrush(Color.Parse("#552563EB"))
                        : ResolveBrush("CardStrokeColorDefaultBrush", "#14000000", "#1AFFFFFF"),
                    Child = new Grid
                    {
                        ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                        Children =
                        {
                            SetCol(leftRow, 0),
                            SetCol(new StackPanel
                            {
                                Orientation = Orientation.Horizontal,
                                Spacing = 4,
                                Children = { upBtn, downBtn, removeBtn }
                            }, 1)
                        }
                    }
                });
            }
        }

        // 从当前名册一键点击加入队列
        var quickPickWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var student in roster.Students.Where(st => st.IsActive))
        {
            var capturedName = student.Name.Trim();
            var alreadyIn = profile.OrderedTargetNames.Contains(capturedName, StringComparer.OrdinalIgnoreCase);
            var addChip = new Button
            {
                Content = alreadyIn ? $"✓ {capturedName}" : $"+ {capturedName}",
                FontSize = 12,
                Padding = new Thickness(10, 4),
                Margin = new Thickness(0, 0, 6, 6),
                CornerRadius = new CornerRadius(999),
                IsEnabled = !alreadyIn
            };
            addChip.Click += async (_, _) =>
            {
                profile.OrderedTargetNames.Add(capturedName);
                await Store.SaveOrchestrationProfilesAsync();
                RenderCurrentPage();
            };
            quickPickWrap.Children.Add(addChip);
        }

        host.Children.Add(CreateSurfaceCard(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    ColumnSpacing = 12,
                    Children =
                    {
                        new StackPanel
                        {
                            Spacing = 3,
                            Children =
                            {
                                new TextBlock { Text = "固定出场队列", FontSize = 14, FontWeight = FontWeight.SemiBold },
                                new TextBlock
                                {
                                    Text = "按列表先后依次出场，队列外成员在队列走完后自动按权重补位。开启「固定队列」会自动关闭「必中名单」。",
                                    FontSize = 12,
                                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                                    TextWrapping = TextWrapping.Wrap
                                }
                            }
                        },
                        SetCol(enableSwitch, 1)
                    }
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    Children = { loopCheck, resetCursorBtn, clearQueueBtn }
                },
                queueList,
                new TextBlock
                {
                    Text = $"从「{roster.Name}」点击快速排入队列",
                    FontSize = 12,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                    Margin = new Thickness(0, 4, 0, 0)
                },
                quickPickWrap
            }
        }));
    }

    // Tab 3：排斥豁免（全局防抽中保护，主名册完全看不出）

    private void BuildExcludedRuleCard(StackPanel host, OrchestrationProfile profile, ClassRoster roster)
    {
        BuildMemberSetRuleCard(
            host,
            roster,
            title: "排斥豁免名单（防抽中保护）",
            description: "加入豁免的成员在任何一轮都不会被抽中，但在主名册界面仍保持正常在册状态，外部完全不可见。",
            isEnabled: profile.EnableExcluded,
            onToggleEnabled: async enabled =>
            {
                profile.EnableExcluded = enabled;
                await Store.SaveOrchestrationProfilesAsync();
                RenderCurrentPage();
            },
            targetList: profile.ExcludedTargetNames,
            pillAccentHex: "#FFEF4444",
            emptyHint: "暂未设置豁免成员，点击下方同学姓名即可一键加入或移除。",
            extraHeaderControl: null,
            onMutated: async () =>
            {
                await Store.SaveOrchestrationProfilesAsync();
                RenderCurrentPage();
            });
    }

    // Tab 4：本轮延后（这一轮先不抽，下轮自动恢复）

    private void BuildDeferredRuleCard(StackPanel host, OrchestrationProfile profile, ClassRoster roster)
    {
        var autoClearCheck = new CheckBox
        {
            Content = "全员轮次重置后自动恢复参与",
            IsChecked = profile.AutoClearDeferOnRoundReset,
            VerticalAlignment = VerticalAlignment.Center
        };
        autoClearCheck.IsCheckedChanged += async (_, _) =>
        {
            profile.AutoClearDeferOnRoundReset = autoClearCheck.IsChecked == true;
            await Store.SaveOrchestrationProfilesAsync();
        };

        BuildMemberSetRuleCard(
            host,
            roster,
            title: "本轮延后名单",
            description: "勾选的成员本轮暂不抽中；当开启新一轮全覆盖抽选时将自动恢复正常参与。",
            isEnabled: profile.EnableDeferred,
            onToggleEnabled: async enabled =>
            {
                profile.EnableDeferred = enabled;
                await Store.SaveOrchestrationProfilesAsync();
                RenderCurrentPage();
            },
            targetList: profile.DeferredTargetNames,
            pillAccentHex: "#FFD97706",
            emptyHint: "暂未设置本轮延后成员，点击下方同学姓名即可一键切换。",
            extraHeaderControl: autoClearCheck,
            onMutated: async () =>
            {
                await Store.SaveOrchestrationProfilesAsync();
                RenderCurrentPage();
            });
    }

    private void BuildMemberSetRuleCard(
        StackPanel host,
        ClassRoster roster,
        string title,
        string description,
        bool isEnabled,
        Func<bool, Task> onToggleEnabled,
        List<string> targetList,
        string pillAccentHex,
        string emptyHint,
        Control? extraHeaderControl,
        Func<Task> onMutated)
    {
        var enableSwitch = new ToggleSwitch
        {
            IsChecked = isEnabled,
            OnContent = "启用",
            OffContent = "暂停"
        };
        enableSwitch.IsCheckedChanged += async (_, _) => await onToggleEnabled(enableSwitch.IsChecked == true);

        var clearBtn = new Button
        {
            Content = "全部清空",
            IsEnabled = targetList.Count > 0,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6)
        };
        clearBtn.Click += async (_, _) =>
        {
            targetList.Clear();
            await onMutated();
        };

        var selectedWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        if (targetList.Count == 0)
        {
            selectedWrap.Children.Add(new TextBlock
            {
                Text = emptyHint,
                FontSize = 12.5,
                Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA")
            });
        }
        else
        {
            foreach (var name in targetList.ToList())
            {
                var captured = name;
                var chipBtn = new Button
                {
                    Content = $"{captured}  ✕",
                    FontSize = 12,
                    Padding = new Thickness(10, 4),
                    Margin = new Thickness(0, 0, 6, 6),
                    CornerRadius = new CornerRadius(999),
                    Foreground = new SolidColorBrush(Color.Parse(pillAccentHex))
                };
                chipBtn.Click += async (_, _) =>
                {
                    targetList.RemoveAll(n => string.Equals(n, captured, StringComparison.OrdinalIgnoreCase));
                    await onMutated();
                };
                selectedWrap.Children.Add(chipBtn);
            }
        }

        var rosterWrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var student in roster.Students.Where(st => st.IsActive))
        {
            var captured = student.Name.Trim();
            var selected = targetList.Contains(captured, StringComparer.OrdinalIgnoreCase);
            var toggleBtn = new Button
            {
                Content = selected ? $"✓ {captured}" : captured,
                FontSize = 12.5,
                Padding = new Thickness(11, 5),
                Margin = new Thickness(0, 0, 6, 6),
                CornerRadius = new CornerRadius(7)
            };
            if (selected)
            {
                toggleBtn.Classes.Add("accent");
            }
            toggleBtn.Click += async (_, _) =>
            {
                if (selected)
                {
                    targetList.RemoveAll(n => string.Equals(n, captured, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    targetList.Add(captured);
                }

                await onMutated();
            };
            rosterWrap.Children.Add(toggleBtn);
        }

        var toolsRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (extraHeaderControl is not null) toolsRow.Children.Add(extraHeaderControl);
        toolsRow.Children.Add(clearBtn);

        host.Children.Add(CreateSurfaceCard(new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    ColumnSpacing = 12,
                    Children =
                    {
                        new StackPanel
                        {
                            Spacing = 3,
                            Children =
                            {
                                new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold },
                                new TextBlock
                                {
                                    Text = description,
                                    FontSize = 12,
                                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA"),
                                    TextWrapping = TextWrapping.Wrap
                                }
                            }
                        },
                        SetCol(enableSwitch, 1)
                    }
                },
                toolsRow,
                new Border
                {
                    Padding = new Thickness(10, 8),
                    CornerRadius = new CornerRadius(8),
                    Background = ResolveBrush("LayerFillColorAltBrush", "#FFF7F8FA", "#FF1E1E22"),
                    Child = selectedWrap
                },
                new TextBlock
                {
                    Text = $"点选「{roster.Name}」成员一键切换",
                    FontSize = 12,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = ResolveBrush("TextFillColorSecondaryBrush", "#FF6B7280", "#FFA1A1AA")
                },
                rosterWrap
            }
        }));
    }

    private async Task<bool> ShowEditOrchestrationProfileDialogAsync(OrchestrationProfile profile, bool isNew)
    {
        var nameBox = new TextBox
        {
            Text = profile.Name,
            PlaceholderText = "例如：数学公开课编排"
        };

        var rosterCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        rosterCombo.Items.Add(new ComboBoxItem { Content = "全部名册（通用）", Tag = string.Empty });
        var selIdx = 0;
        for (var i = 0; i < Store.Rosters.Count; i++)
        {
            var r = Store.Rosters[i];
            rosterCombo.Items.Add(new ComboBoxItem { Content = r.Name, Tag = r.RosterId });
            if (string.Equals(r.RosterId, profile.BoundRosterId, StringComparison.OrdinalIgnoreCase))
            {
                selIdx = i + 1;
            }
        }
        rosterCombo.SelectedIndex = selIdx;

        var subjectBox = new TextBox
        {
            Text = profile.BoundSubjectName ?? string.Empty,
            PlaceholderText = "留空对全部学科生效；或填具体学科如 语文"
        };

        var limitCheck = new CheckBox
        {
            Content = "限制本方案仅生效指定次数（耗尽后自动回归普通抽选）",
            IsChecked = profile.LimitDrawCount
        };
        var budgetNum = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 99,
            Increment = 1,
            FormatString = "0",
            Value = Math.Clamp(profile.RemainingActiveDraws <= 0 ? 3 : profile.RemainingActiveDraws, 1, 99),
            IsEnabled = profile.LimitDrawCount,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        limitCheck.IsCheckedChanged += (_, _) => budgetNum.IsEnabled = limitCheck.IsChecked == true;

        var dialog = new FAContentDialog
        {
            Title = isNew ? "新建演示编排方案" : "编辑演示编排方案",
            PrimaryButtonText = isNew ? "创建方案" : "保存修改",
            CloseButtonText = "取消",
            DefaultButton = FAContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 12,
                MinWidth = 360,
                Children =
                {
                    CreateLabeledField("方案名称", nameBox),
                    CreateLabeledField("适用名册", rosterCombo),
                    CreateLabeledField("绑定学科（可选，配合课表联动）", subjectBox),
                    limitCheck,
                    CreateLabeledField("剩余生效次数", budgetNum)
                }
            }
        };

        var res = await dialog.ShowAsync(this);
        if (res != FAContentDialogResult.Primary) return false;

        profile.Name = string.IsNullOrWhiteSpace(nameBox.Text) ? "未命名编排方案" : nameBox.Text.Trim();
        profile.BoundRosterId = rosterCombo.SelectedItem is ComboBoxItem { Tag: string rid } && !string.IsNullOrWhiteSpace(rid)
            ? rid
            : null;
        profile.BoundSubjectName = string.IsNullOrWhiteSpace(subjectBox.Text) ? null : subjectBox.Text.Trim();
        profile.LimitDrawCount = limitCheck.IsChecked == true;
        if (profile.LimitDrawCount)
        {
            profile.RemainingActiveDraws = (int)Math.Clamp(budgetNum.Value ?? 3, 1, 99);
        }

        return true;
    }
}
