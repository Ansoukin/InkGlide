using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Windowing;
using InkGlide.Core.Models;
using InkGlide.FRandom.Migration;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

/// <summary>
/// InkGlide 7 页专属首次配置向导（欢迎页 + 5 个配置步骤 + 就绪完成页），
/// 采用 FluentAvalonia FAAppWindow、Mica 透底与整窗强调色光晕设计语言。
/// </summary>
public sealed partial class FirstRunOobeWindow : FAAppWindow
{
    private readonly InkGlideSettings _draft;
    private int _stepIndex;
    private bool _licenseAccepted;
    private bool _presetFastTrack;
    private bool _suppressUiEvents = true;
    private string _rosterDraftText = string.Empty;

    public event Action? Completed;

    public FirstRunOobeWindow()
    {
        _draft = App.CurrentApp.SettingsService.Current.Clone();
        _rosterDraftText = App.CurrentApp.SettingsService.ReadDefaultRosterTextAsync().GetAwaiter().GetResult();

        InitializeComponent();
        TitleBar.ExtendsContentIntoTitleBar = true;

        TrySetWindowIcon();
        BuildPresetCards();
        SyncDraftToControls();
        UpdateChromeForStep();
        _ = ProbeHostAndLegacyRostersAsync();
    }

    private void TrySetWindowIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://InkGlide/Assets/AppLogo.ico"));
            Icon = new Bitmap(stream);
        }
        catch
        {
            // 图标资源缺失时回退系统默认图标。
        }
    }

    private void BuildPresetCards()
    {
        PresetCardsContainer.Children.Clear();
        foreach (var preset in InkGlidePresetCatalog.Presets)
        {
            var captured = preset.Kind;
            var cardBtn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(16, 12),
                CornerRadius = new CornerRadius(10),
                Content = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock { Text = preset.Title, FontSize = 14.5, FontWeight = FontWeight.SemiBold },
                        new TextBlock { Text = preset.Subtitle, FontSize = 12, Opacity = 0.76 },
                        new TextBlock { Text = preset.Highlights, FontSize = 11.5, Opacity = 0.64, TextWrapping = TextWrapping.Wrap }
                    }
                }
            };
            cardBtn.Click += (_, _) =>
            {
                InkGlidePresetCatalog.ApplyPreset(_draft, captured);
                _presetFastTrack = true;
                PresetOverlay.IsVisible = false;
                SyncDraftToControls();
                NavigateToStep(1);
            };
            PresetCardsContainer.Children.Add(cardBtn);
        }
    }

    private async Task ProbeHostAndLegacyRostersAsync()
    {
        var host = await App.CurrentApp.FabricBus.ProbeHostOnceAsync().ConfigureAwait(false);
        var legacySources = LegacyRosterMigrationScanner.ScanLocalSources();

        Dispatcher.UIThread.Post(() =>
        {
            if (host is not null)
            {
                HostLanguageStatusText.Text = "已自动同步 ClassFabric 语言";
                HostProbeIcon.Text = FluentIcons.CheckmarkCircleRegular;
                HostProbeTitle.Text = $"已发现 ClassFabric {host.HostVersion}";
                HostProbeDetail.Text = "已自动预填宿主主题、强调色与语言设置，完成后即可无缝协同。";
                HostProbeBanner.Background = new SolidColorBrush(Color.Parse("#1F10B981"));
                HostProbeBanner.BorderBrush = new SolidColorBrush(Color.Parse("#6610B981"));
                if (!string.IsNullOrWhiteSpace(host.Appearance.LanguageCode))
                {
                    _draft.LanguageCode = host.Appearance.LanguageCode;
                }
            }
            else
            {
                HostLanguageStatusText.Text = "当前独立运行";
                HostProbeIcon.Text = FluentIcons.PlugConnectedRegular;
                HostProbeTitle.Text = "当前以独立自治模式运行";
                HostProbeDetail.Text = "未检测到运行中的 ClassFabric；所有教学功能均可独立完整使用，未来安装后将自动联机。";
            }

            PopulateLegacyMigrationCard(legacySources);
        });
    }

    private void PopulateLegacyMigrationCard(IReadOnlyList<LegacyRosterSource> sources)
    {
        LegacyMigrationList.Children.Clear();
        LegacyMigrationCard.IsVisible = sources.Count > 0;
        if (sources.Count == 0)
        {
            return;
        }

        LegacyMigrationList.Children.Add(new TextBlock
        {
            Text = $"检测到本机已有 {sources.Count} 份旧软件名单（只读迁移，绝不修改原文件）",
            FontWeight = FontWeight.SemiBold
        });

        foreach (var src in sources)
        {
            var captured = src;
            var btn = new Button { Content = $"一键迁入 ({src.DetectedStudentCount} 人)", Classes = { "accent" } };
            btn.Click += (_, _) =>
            {
                var names = LegacyRosterMigrationScanner.ReadAllNamesReadOnly(captured);
                _rosterDraftText = string.Join(Environment.NewLine, names);
                RosterInputBox.Text = _rosterDraftText;
                StatusMessageText.Text = $"已从 {captured.SourceAppName} 只读迁入 {names.Count} 位同学。";
            };

            var row = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
            row.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = src.SourceAppName, FontWeight = FontWeight.Medium },
                    new TextBlock { Text = $"预览：{string.Join("、", src.PreviewNames)} …", FontSize = 12, Opacity = 0.72 }
                }
            });
            Grid.SetColumn(btn, 1);
            row.Children.Add(btn);
            LegacyMigrationList.Children.Add(row);
        }
    }

    private void SyncDraftToControls()
    {
        _suppressUiEvents = true;

        SentryToggle.IsChecked = _draft.TelemetrySentryEnabled;
        FollowHostLanguageToggle.IsChecked = _draft.FollowHostLanguage;
        DevicePresetCombo.SelectedIndex = (int)_draft.DevicePreset;
        TouchReconnectToggle.IsChecked = _draft.TouchReconnectEnabled;
        PalmEraserToggle.IsChecked = _draft.PalmEraserEnabled;
        PalmThresholdSlider.Value = Math.Clamp(_draft.PalmAreaThresholdMm2, 150, 1200);
        PalmThresholdReadout.Text = $"{_draft.PalmAreaThresholdMm2:0} mm²";
        ToolbarModeCombo.SelectedIndex = (int)_draft.ToolbarMode;
        FoldStyleCombo.SelectedIndex = (int)_draft.FoldStyle;
        FoldStyleExpander.IsVisible = _draft.ToolbarMode == ToolbarMode.ClassicBar;
        AutoEnterPenToggle.IsChecked = _draft.PptAutoEnterPenOnExpand;
        DualExitToggle.IsChecked = _draft.ExitButtonLayout == ExitButtonLayout.BothBottomLeftAndCenter;
        HoldToSnapToggle.IsChecked = _draft.ShapeSnapMode == ShapeSnapMode.HoldToSnap;
        EnableFabricBusToggle.IsChecked = _draft.FabricBusEnabled;
        FollowHostThemeToggle.IsChecked = _draft.FollowHostTheme;
        FollowHostSubjectToggle.IsChecked = _draft.FRandomFollowHostSubject;
        RosterInputBox.Text = _rosterDraftText;

        _suppressUiEvents = false;
    }

    private void NavigateToStep(int nextIndex)
    {
        _stepIndex = Math.Clamp(nextIndex, 0, 6);
        StepCarousel.SelectedIndex = _stepIndex;
        UpdateChromeForStep();
    }

    private void UpdateChromeForStep()
    {
        var isWelcome = _stepIndex == 0;
        var isConfigStep = _stepIndex is >= 1 and <= 5;

        WelcomeBaseBackdrop.IsVisible = isWelcome;
        WelcomeTintBackdrop.IsVisible = isWelcome;
        FooterSeparator.IsVisible = !isWelcome;
        WelcomeLanguageBar.IsVisible = isWelcome;
        WelcomeActionsBar.IsVisible = isWelcome;
        StatusMessageText.IsVisible = !isWelcome;
        StepActionsBar.IsVisible = !isWelcome;
        StepStatusRow.IsVisible = isConfigStep;
        SkipButton.IsVisible = _stepIndex == 5;

        StatusMessageText.Text = string.Empty;

        if (isConfigStep)
        {
            StepProgressLabel.Text = $"步骤 {_stepIndex}/5";
            RebuildStepCapsules();
        }

        if (_stepIndex == 6)
        {
            UpdateFinishSummary();
        }

        NextButton.IsEnabled = _stepIndex != 1 || _licenseAccepted;
        NextButton.Content = _stepIndex == 6 ? "开始使用 InkGlide" : "下一步";
    }

    private void RebuildStepCapsules()
    {
        StepCapsuleContainer.Children.Clear();
        var accent = App.CurrentApp.TryFindResource("AccentFillColorDefaultBrush", ActualThemeVariant, out var brushObj) && brushObj is IBrush b
            ? b
            : new SolidColorBrush(Color.Parse("#FF0078D4"));

        for (var i = 1; i <= 5; i++)
        {
            var isCurrent = i == _stepIndex;
            var isDone = i < _stepIndex;
            StepCapsuleContainer.Children.Add(new Border
            {
                Width = isCurrent ? 24 : 16,
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = accent,
                Opacity = isCurrent ? 1.0 : (isDone ? 0.45 : 0.16)
            });
        }
    }

    private void UpdateFinishSummary()
    {
        var modeText = _draft.ToolbarMode == ToolbarMode.RadialBall ? "环形悬浮球" : "经典条状批注栏";
        var foldText = _draft.FoldStyle switch
        {
            ToolbarFoldStyle.DualSideEdge => "左右双侧贴边手柄",
            ToolbarFoldStyle.EdgeMinimal => "极简隐身贴边",
            _ => "清晰胶囊柄"
        };
        var snapText = _draft.ShapeSnapMode == ShapeSnapMode.HoldToSnap ? "笔尾停顿 350ms + 两段撤回" : "抬笔自动矫正";

        FinishSummaryText.Text =
            $"• 桌面主栏形态：{modeText}{(_draft.ToolbarMode == ToolbarMode.ClassicBar ? $"（{foldText}）" : string.Empty)}\n" +
            $"• 画布 / 界面帧率：{_draft.PerformanceCanvasFps} FPS / {_draft.PerformanceUiFps} FPS\n" +
            $"• 手绘图形矫正：{snapText}\n" +
            $"• 运行数据模式：{App.CurrentApp.Paths.GetStorageModeDisplayName()}（{App.CurrentApp.Paths.DataDirectory}）";
    }

    private async Task CompleteOobeAsync()
    {
        NextButton.IsEnabled = false;
        _draft.OobeCompleted = true;
        var enableAutoStart = AutoStartToggle.IsChecked == true;
        _draft.AutoStartMode = enableAutoStart ? AutoStartMode.FollowHostOrSelf : AutoStartMode.Disabled;

        await App.CurrentApp.SettingsService.SaveAsync(_draft);
        if (!string.IsNullOrWhiteSpace(_rosterDraftText))
        {
            var normalized = LegacyRosterMigrationScanner.NormalizeRosterLines(_rosterDraftText);
            await App.CurrentApp.SettingsService.SaveDefaultRosterTextAsync(normalized);
        }

        try
        {
            var exe = App.CurrentApp.Paths.ExecutablePath;
            Win32WindowHelper.SetSelfAutoStart(enableAutoStart, exe);
            if (ShortcutMainCheck.IsChecked == true)
            {
                Win32WindowHelper.SetDesktopShortcut("InkGlide", true, exe, description: "InkGlide 批注白板与随机点名");
            }
            if (ShortcutWhiteboardCheck.IsChecked == true)
            {
                Win32WindowHelper.SetDesktopShortcut("InkGlide 自由白板", true, exe, "--whiteboard", "直接进入 InkGlide 自由白板");
            }
            if (ShortcutBoothCheck.IsChecked == true)
            {
                Win32WindowHelper.SetDesktopShortcut("InkGlide 视频展台", true, exe, "--booth", "一步直达 InkGlide 视频展台");
            }
            if (ShortcutRollCallCheck.IsChecked == true)
            {
                Win32WindowHelper.SetDesktopShortcut("InkGlide 随机点名", true, exe, "--rollcall-only", "仅启动 InkGlide FRandom 课堂点名");
            }
        }
        catch
        {
            // 快捷方式或自启写入受限时绝不阻塞进入主程序。
        }

        Completed?.Invoke();
        Close();
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnOpenPresetOverlayClick(object? sender, RoutedEventArgs e) => PresetOverlay.IsVisible = true;
    private void OnClosePresetOverlayClick(object? sender, RoutedEventArgs e) => PresetOverlay.IsVisible = false;

    private void OnStartCustomClick(object? sender, RoutedEventArgs e)
    {
        _presetFastTrack = false;
        NavigateToStep(1);
    }

    private void OnBackClick(object? sender, RoutedEventArgs e)
    {
        if (_stepIndex == 6 && _presetFastTrack)
        {
            NavigateToStep(1);
            return;
        }

        if (_stepIndex > 0)
        {
            if (_stepIndex == 1) _presetFastTrack = false;
            NavigateToStep(_stepIndex - 1);
        }
    }

    private void OnSkipClick(object? sender, RoutedEventArgs e)
    {
        if (_stepIndex == 5)
        {
            NavigateToStep(6);
        }
    }

    private async void OnNextClick(object? sender, RoutedEventArgs e)
    {
        if (_stepIndex == 1 && !_licenseAccepted)
        {
            StatusMessageText.Text = "请先勾选同意 GNU GPLv3 开源许可协议后再继续。";
            return;
        }

        if (_stepIndex == 1 && _presetFastTrack)
        {
            NavigateToStep(6);
            return;
        }

        if (_stepIndex < 6)
        {
            NavigateToStep(_stepIndex + 1);
            return;
        }

        await CompleteOobeAsync();
    }

    private void OnSentryToggleChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _draft.TelemetrySentryEnabled = SentryToggle.IsChecked == true;
    }

    private void OnFollowHostLanguageChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _draft.FollowHostLanguage = FollowHostLanguageToggle.IsChecked == true;
    }

    private void OnLicenseAgreeChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _licenseAccepted = LicenseAgreeCheck.IsChecked == true;
        NextButton.IsEnabled = _stepIndex != 1 || _licenseAccepted;
        if (_licenseAccepted) StatusMessageText.Text = string.Empty;
    }

    private void OnDevicePresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || DevicePresetCombo.SelectedIndex < 0) return;
        InkGlidePresetCatalog.ApplyPreset(_draft, (DevicePresetKind)DevicePresetCombo.SelectedIndex);
        SyncDraftToControls();
    }

    private void OnTouchReconnectChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _draft.TouchReconnectEnabled = TouchReconnectToggle.IsChecked == true;
    }

    private void OnPalmEraserChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _draft.PalmEraserEnabled = PalmEraserToggle.IsChecked == true;
    }

    private void OnPalmTestPadPressed(object? sender, PointerPressedEventArgs e)
    {
        _draft.PalmAreaThresholdMm2 = 420.0;
        PalmThresholdSlider.Value = 420.0;
        PalmCalibrationHint.Text = "已完成一次快速采样校准：推荐手掌阈值 420 mm²（进入系统后可在设置页精细校准）";
    }

    private void OnPalmThresholdChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _draft.PalmAreaThresholdMm2 = Math.Round(e.NewValue);
        PalmThresholdReadout.Text = $"{_draft.PalmAreaThresholdMm2:0} mm²";
        PalmCalibrationHint.Text = $"手掌擦快速体验块：请将手掌轻贴此处（当前阈值 {_draft.PalmAreaThresholdMm2:0} mm²）";
    }

    private void OnToolbarModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || ToolbarModeCombo.SelectedIndex < 0) return;
        _draft.ToolbarMode = (ToolbarMode)ToolbarModeCombo.SelectedIndex;
        FoldStyleExpander.IsVisible = _draft.ToolbarMode == ToolbarMode.ClassicBar;
    }

    private void OnFoldStyleChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || FoldStyleCombo.SelectedIndex < 0) return;
        _draft.FoldStyle = (ToolbarFoldStyle)FoldStyleCombo.SelectedIndex;
    }

    private void OnAutoEnterPenChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _draft.PptAutoEnterPenOnExpand = AutoEnterPenToggle.IsChecked == true;
    }

    private void OnDualExitChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _draft.ExitButtonLayout = DualExitToggle.IsChecked == true
            ? ExitButtonLayout.BothBottomLeftAndCenter
            : ExitButtonLayout.CenterOnly;
    }

    private void OnHoldToSnapChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _draft.ShapeSnapMode = HoldToSnapToggle.IsChecked == true ? ShapeSnapMode.HoldToSnap : ShapeSnapMode.AutoOnLift;
        _draft.TwoStageUndoForSnapped = true;
    }

    private void OnEnableFabricBusChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _draft.FabricBusEnabled = EnableFabricBusToggle.IsChecked == true;
    }

    private void OnFollowHostThemeChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _draft.FollowHostTheme = FollowHostThemeToggle.IsChecked == true;
    }

    private void OnFollowHostSubjectChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _draft.FRandomFollowHostSubject = FollowHostSubjectToggle.IsChecked == true;
        _draft.FRandomVoicePreferHostSpeech = FollowHostSubjectToggle.IsChecked == true;
    }

    private void OnRosterTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _rosterDraftText = RosterInputBox.Text ?? string.Empty;
    }
}
