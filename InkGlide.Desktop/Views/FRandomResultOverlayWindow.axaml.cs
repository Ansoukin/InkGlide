using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;
using InkGlide.FRandom.Models;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

public sealed partial class FRandomResultOverlayWindow : Window
{
    public const string WindowId = "inkglide.frandom-result-overlay";
    private const int MaxGridCards = 96;
    private const int TripleClickWindowMs = 520;
    private const int GridHighlightIntervalMs = 70;
    private const int GridWinnerRevealGapMs = 220;

    private static readonly Color[] AvatarPalette =
    [
        Color.Parse("#FF2563EB"),
        Color.Parse("#FF0D9488"),
        Color.Parse("#FF7C3AED"),
        Color.Parse("#FFD97706"),
        Color.Parse("#FFDB2777"),
        Color.Parse("#FF0284C7")
    ];

    private sealed class FullscreenGridCard
    {
        public required Border Card { get; init; }
        public required TextBlock Text { get; init; }
        public required ScaleTransform Scale { get; init; }
        public required string Key { get; init; }
    }

    private readonly DispatcherTimer _autoCloseTimer = new() { Interval = TimeSpan.FromMilliseconds(24) };
    private readonly ScaleTransform _cardScale = new(1, 1);
    private readonly ScaleTransform _edgeTopScale = new(1, 1);
    private readonly ScaleTransform _edgeBottomScale = new(1, 1);
    private readonly ScaleTransform _edgeLeftScale = new(1, 1);
    private readonly ScaleTransform _edgeRightScale = new(1, 1);

    private CancellationTokenSource? _fullscreenCts;
    private DateTimeOffset _autoCloseStartUtc;
    private int _autoCloseDurationMs;
    private bool _autoCloseIsFullscreen;
    private bool _registeredZeroFlash;
    private bool _lastRegisteredFullscreen;
    private int _clickCount;
    private long _firstClickTimestamp;

    public FRandomResultOverlayWindow()
    {
        InitializeComponent();

        CardHeaderIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        CardHeaderIcon.Text = FluentIcons.SparkleFilled;

        CloseCardButton.Content = new TextBlock
        {
            Text = FluentIcons.DismissRegular,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        FullscreenCloseButton.Content = new TextBlock
        {
            Text = FluentIcons.DismissRegular,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 16,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        FloatingCardBorder.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        FloatingCardBorder.RenderTransform = _cardScale;
        _cardScale.Transitions =
        [
            new DoubleTransition { Property = ScaleTransform.ScaleXProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() },
            new DoubleTransition { Property = ScaleTransform.ScaleYProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() }
        ];

        EdgeTop.RenderTransform = _edgeTopScale;
        EdgeTop.RenderTransformOrigin = new RelativePoint(0, 0.5, RelativeUnit.Relative);
        EdgeBottom.RenderTransform = _edgeBottomScale;
        EdgeBottom.RenderTransformOrigin = new RelativePoint(1, 0.5, RelativeUnit.Relative);
        EdgeLeft.RenderTransform = _edgeLeftScale;
        EdgeLeft.RenderTransformOrigin = new RelativePoint(0.5, 0, RelativeUnit.Relative);
        EdgeRight.RenderTransform = _edgeRightScale;
        EdgeRight.RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative);

        _autoCloseTimer.Tick += OnAutoCloseTick;
        App.CurrentApp.ActualThemeVariantChanged += OnThemeChanged;
        Closed += async (_, _) =>
        {
            CancelAllPlayback();
            App.CurrentApp.ActualThemeVariantChanged -= OnThemeChanged;
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };

        ApplyCardThemeChrome();
        ApplyFullscreenThemeChrome();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        ApplyCardThemeChrome();
        ApplyFullscreenThemeChrome();
    });

    private void ApplyCardThemeChrome()
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var accentBrush = ResolveAccentBrush();
        FloatingCardBorder.Background = new SolidColorBrush(Color.Parse(isDark ? "#F5242424" : "#FAFFFFFF"));
        FloatingCardBorder.BorderBrush = new SolidColorBrush(Color.Parse(isDark ? "#2EFFFFFF" : "#22000000"));
        CardHeaderIcon.Foreground = accentBrush;
        CardHeaderText.Foreground = new SolidColorBrush(Color.Parse(isDark ? "#FFEBEBEB" : "#FF1C1C1C"));
        CloseCardButton.Foreground = new SolidColorBrush(Color.Parse(isDark ? "#FFD4D4D4" : "#FF4A4A4A"));
        CardAnnouncementText.Foreground = new SolidColorBrush(Color.Parse(isDark ? "#FFE4E4E4" : "#FF2B2B2B"));
        CardMetaFooterText.Foreground = new SolidColorBrush(Color.Parse(isDark ? "#99FFFFFF" : "#FF6E6E6E"));
        AutoCloseProgressBar.Background = new SolidColorBrush(Color.Parse(isDark ? "#22FFFFFF" : "#14000000"));
        AutoCloseProgressBar.Foreground = accentBrush;
    }

    private void ApplyFullscreenThemeChrome()
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var accentColor = ResolveAccentColor();
        var accentBrush = new SolidColorBrush(accentColor);
        var primaryText = new SolidColorBrush(isDark ? Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xF2, 0x1A, 0x1D, 0x22));
        var secondaryText = new SolidColorBrush(isDark ? Color.FromArgb(0xA6, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x99, 0x1A, 0x1D, 0x22));
        var subtleText = new SolidColorBrush(isDark ? Color.FromArgb(0x72, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x72, 0x1A, 0x1D, 0x22));

        // 跟随系统明暗主题的干净 Fluent 基底，避免浅色主题下出现突兀黑幕
        FullscreenOverlayBorder.Background = new SolidColorBrush(isDark
            ? Color.Parse("#F517191E")
            : Color.Parse("#F7F5F7FA"));

        FullscreenScopeText.Foreground = primaryText;
        FullscreenKindText.Foreground = secondaryText;
        FullscreenRemainingText.Foreground = secondaryText;
        FullscreenCloseHintText.Foreground = subtleText;

        FullscreenCountdownBadge.Background = new SolidColorBrush(isDark ? Color.Parse("#24FFFFFF") : Color.Parse("#10000000"));
        FullscreenCountdownBadge.BorderBrush = new SolidColorBrush(isDark ? Color.Parse("#28FFFFFF") : Color.Parse("#1A000000"));
        FullscreenCountdownText.Foreground = primaryText;

        FullscreenCloseButton.Background = new SolidColorBrush(isDark ? Color.Parse("#1CFFFFFF") : Color.Parse("#0E000000"));
        FullscreenCloseButton.BorderBrush = new SolidColorBrush(isDark ? Color.Parse("#2AFFFFFF") : Color.Parse("#1A000000"));
        FullscreenCloseButton.Foreground = primaryText;

        EdgeTop.Background = accentBrush;
        EdgeBottom.Background = accentBrush;
        EdgeLeft.Background = accentBrush;
        EdgeRight.Background = accentBrush;
    }

    public void PresentResult(
        DrawHistoryEntry entry,
        string announcement,
        IReadOnlyList<string>? candidateRollNames = null,
        int? remainingCount = null,
        int? totalCount = null,
        bool forcePreview = false)
    {
        var settings = App.CurrentApp.SettingsService.Current;
        if (!forcePreview && settings.FRandomResultDisplayMode == FRandomResultDisplayMode.InlineOnly)
        {
            return;
        }

        CancelAllPlayback();
        _clickCount = 0;

        var effectiveMode = settings.FRandomResultDisplayMode == FRandomResultDisplayMode.InlineOnly
            ? FRandomResultDisplayMode.FloatingCard
            : settings.FRandomResultDisplayMode;
        var isFullscreen = effectiveMode is FRandomResultDisplayMode.FullscreenGrid or FRandomResultDisplayMode.FullscreenText;

        FloatingCardBorder.IsVisible = !isFullscreen;
        FullscreenOverlayBorder.IsVisible = isFullscreen;

        if (isFullscreen)
        {
            ConfigureFullscreenStage(
                entry,
                announcement,
                settings,
                effectiveMode,
                candidateRollNames ?? [],
                remainingCount,
                totalCount,
                forcePreview);
        }
        else
        {
            ConfigureFloatingCard(entry, announcement, settings, forcePreview);
        }

        ShowZeroFlash(isFullscreen);
    }

    private void ConfigureFloatingCard(
        DrawHistoryEntry entry,
        string announcement,
        InkGlideSettings settings,
        bool forcePreview)
    {
        ApplyCardThemeChrome();
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowState = WindowState.Normal;

        CardHeaderText.Text = $"{entry.SourceName} · {entry.AlgorithmLabel}";
        CardAnnouncementText.Text = announcement;
        CardAnnouncementText.IsVisible = !string.IsNullOrWhiteSpace(announcement);
        CardMetaFooterText.Text = entry.VerifiableProof is not null
            ? $"公平校验凭证已记录 · 摘要 {entry.VerifiableProof.ResultDigestSha256[..12]}…"
            : (entry.IsOrchestrated ? "演示编排批次（未生成公平校验凭证）" : "点按右上角关闭按钮可立即收起");

        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var scale = Math.Clamp(settings.FRandomResultCardScale, 0.75, 1.6);
        CardItemsPanel.Children.Clear();
        foreach (var item in entry.Items)
        {
            CardItemsPanel.Children.Add(BuildResultItemChip(item, settings, scale, isDarkSurface: isDark));
        }

        var savedTransitions = _cardScale.Transitions;
        _cardScale.Transitions = null;
        _cardScale.ScaleX = 0.94;
        _cardScale.ScaleY = 0.94;
        _cardScale.Transitions = savedTransitions;
        Dispatcher.UIThread.Post(() =>
        {
            _cardScale.ScaleX = 1.0;
            _cardScale.ScaleY = 1.0;
        }, DispatcherPriority.Render);

        PositionFloatingCardByNineGrid(settings.FRandomResultCardPosition);

        var autoCloseSec = forcePreview ? Math.Clamp(settings.FRandomResultAutoCloseSec, 3, 6) : settings.FRandomResultAutoCloseSec;
        if (autoCloseSec > 0)
        {
            StartAutoCloseCountdown(autoCloseSec, isFullscreen: false);
        }
        else
        {
            AutoCloseProgressBar.IsVisible = false;
        }
    }

    private void ConfigureFullscreenStage(
        DrawHistoryEntry entry,
        string announcement,
        InkGlideSettings settings,
        FRandomResultDisplayMode mode,
        IReadOnlyList<string> candidateRollNames,
        int? remainingCount,
        int? totalCount,
        bool forcePreview)
    {
        ApplyFullscreenThemeChrome();
        SizeToContent = SizeToContent.Manual;
        WindowState = WindowState.Normal;

        double screenWidthDip = 1280;
        double screenHeightDip = 720;
        var primary = Screens.Primary;
        if (primary is not null)
        {
            Position = new PixelPoint(primary.Bounds.X, primary.Bounds.Y);
            screenWidthDip = primary.Bounds.Width / primary.Scaling;
            screenHeightDip = primary.Bounds.Height / primary.Scaling;
            Width = screenWidthDip;
            Height = screenHeightDip;
        }

        var modeTitle = entry.Mode switch
        {
            FRandomDrawMode.Lottery => "课堂抽奖",
            FRandomDrawMode.QuickDraw => "极速闪抽",
            FRandomDrawMode.RandomNumber => "随机数字",
            _ => "课堂点名"
        };

        FullscreenScopeText.Text = string.IsNullOrWhiteSpace(entry.SourceName) ? modeTitle : entry.SourceName;
        FullscreenKindText.Text = string.IsNullOrWhiteSpace(entry.AlgorithmLabel)
            ? modeTitle
            : $"{modeTitle} · {entry.AlgorithmLabel}";
        FullscreenRemainingText.Text = remainingCount is not null && totalCount is not null
            ? $"本轮剩余 {remainingCount} / {totalCount}"
            : string.Empty;

        SetEdgeProgressVisibility(false);
        FullscreenCountdownBadge.IsVisible = false;
        FullscreenAnimationHost.Children.Clear();
        FullscreenResultHost.Children.Clear();
        FullscreenAnimationHost.IsVisible = false;
        FullscreenResultHost.IsVisible = false;

        var cts = new CancellationTokenSource();
        _fullscreenCts = cts;
        _ = RunFullscreenPresentationAsync(
            entry,
            announcement,
            settings,
            mode,
            candidateRollNames,
            screenWidthDip,
            screenHeightDip,
            forcePreview,
            cts.Token);
    }

    private async Task RunFullscreenPresentationAsync(
        DrawHistoryEntry entry,
        string announcement,
        InkGlideSettings settings,
        FRandomResultDisplayMode mode,
        IReadOnlyList<string> candidateRollNames,
        double screenWidthDip,
        double screenHeightDip,
        bool forcePreview,
        CancellationToken ct)
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var accentColor = ResolveAccentColor();
        var bodyColor = isDark ? Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xF2, 0x1A, 0x1D, 0x22);

        try
        {
            if (mode == FRandomResultDisplayMode.FullscreenGrid)
            {
                var pool = BuildGridPool(candidateRollNames, entry.Items);
                if (pool.Count > 1)
                {
                    FullscreenAnimationHost.IsVisible = true;
                    var stageW = Math.Max(480, (screenWidthDip - 112) * 0.92);
                    var stageH = Math.Max(320, (screenHeightDip - 190) * 0.86);
                    var durationMs = Math.Clamp(settings.FRandomResultFullscreenRollMs, 900, 2500);
                    await PlayFullscreenGridAsync(
                        FullscreenAnimationHost,
                        pool,
                        entry.Items,
                        stageW,
                        stageH,
                        accentColor,
                        bodyColor,
                        isLightTheme: !isDark,
                        durationMs,
                        ct);
                }
                else
                {
                    FullscreenResultHost.IsVisible = true;
                    await PlayFullscreenTypewriterAsync(
                        FullscreenResultHost,
                        entry,
                        announcement,
                        settings,
                        screenWidthDip,
                        bodyColor,
                        accentColor,
                        animateTypewriter: false,
                        ct);
                }
            }
            else
            {
                FullscreenResultHost.IsVisible = true;
                await PlayFullscreenTypewriterAsync(
                    FullscreenResultHost,
                    entry,
                    announcement,
                    settings,
                    screenWidthDip,
                    bodyColor,
                    accentColor,
                    animateTypewriter: true,
                    ct);
            }

            if (ct.IsCancellationRequested || !IsVisible)
            {
                return;
            }

            var autoCloseSec = forcePreview
                ? Math.Clamp(settings.FRandomResultAutoCloseSec > 0 ? settings.FRandomResultAutoCloseSec : 4, 3, 6)
                : settings.FRandomResultAutoCloseSec;
            if (autoCloseSec > 0)
            {
                StartAutoCloseCountdown(autoCloseSec, isFullscreen: true);
            }
        }
        catch (OperationCanceledException)
        {
            // 用户按 Esc 或三连击主动退出时静默收尾。
        }
    }

    private static List<string> BuildGridPool(IReadOnlyList<string> candidateRollNames, IReadOnlyList<DrawPickedItem> winners)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();

        // 先确保中奖者一定在网格内，避免超 96 人截断时漏掉赢家
        foreach (var w in winners)
        {
            if (!string.IsNullOrWhiteSpace(w.DisplayName) && seen.Add(w.DisplayName))
            {
                result.Add(w.DisplayName);
            }
        }

        foreach (var name in candidateRollNames)
        {
            if (result.Count >= MaxGridCards) break;
            if (!string.IsNullOrWhiteSpace(name) && seen.Add(name))
            {
                result.Add(name);
            }
        }

        // 还原自然呈现顺序（按候选池原序排布，便于全班按熟悉顺序扫视）
        var poolOrder = candidateRollNames
            .Select((name, idx) => (name, idx))
            .GroupBy(x => x.name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().idx, StringComparer.Ordinal);

        result.Sort((a, b) =>
        {
            var ia = poolOrder.GetValueOrDefault(a, int.MaxValue);
            var ib = poolOrder.GetValueOrDefault(b, int.MaxValue);
            return ia.CompareTo(ib);
        });

        return result;
    }

    private static async Task PlayFullscreenGridAsync(
        Panel host,
        IReadOnlyList<string> pool,
        IReadOnlyList<DrawPickedItem> winners,
        double availableWidth,
        double availableHeight,
        Color accentColor,
        Color bodyColor,
        bool isLightTheme,
        int durationMs,
        CancellationToken ct)
    {
        host.Children.Clear();
        host.ClipToBounds = false;

        var wrap = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ClipToBounds = false
        };

        var area = Math.Max(1, availableWidth * availableHeight * 0.62);
        var perCard = area / Math.Max(1, pool.Count);
        var fontSize = Math.Clamp(Math.Sqrt(perCard) * 0.30, 14, 54);
        var cardPadding = Math.Clamp(fontSize * 0.42, 6, 20);
        var textMaxWidth = Math.Clamp(availableWidth * 0.22, 96, 300);

        var defaultBg = new SolidColorBrush(isLightTheme ? Color.FromArgb(0x14, 0x00, 0x00, 0x00) : Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
        var defaultBorder = new SolidColorBrush(isLightTheme ? Color.FromArgb(0x2E, 0x00, 0x00, 0x00) : Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
        var defaultFg = new SolidColorBrush(bodyColor);

        var accentTextFg = new SolidColorBrush(GetContrastingTextColor(accentColor));
        var highlightBg = new SolidColorBrush(Color.FromArgb(0xB8, accentColor.R, accentColor.G, accentColor.B));
        var highlightBorder = new SolidColorBrush(accentColor);
        var winnerBg = new SolidColorBrush(accentColor);
        var winnerBorder = new SolidColorBrush(isLightTheme ? Color.FromArgb(0xFF, 0x1A, 0x1D, 0x22) : Colors.White);
        var glow = new BoxShadows(new BoxShadow
        {
            Blur = 32,
            Spread = 3,
            Color = Color.FromArgb(0xBB, accentColor.R, accentColor.G, accentColor.B)
        });

        var cards = new List<FullscreenGridCard>(pool.Count);
        foreach (var name in pool)
        {
            var scale = new ScaleTransform(1, 1);
            var label = new TextBlock
            {
                Text = name,
                FontSize = fontSize,
                FontWeight = FontWeight.SemiBold,
                Foreground = defaultFg,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = textMaxWidth,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var card = new Border
            {
                Background = defaultBg,
                BorderBrush = defaultBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(Math.Clamp(fontSize * 0.28, 6, 16)),
                Padding = new Thickness(cardPadding * 1.25, cardPadding * 0.58),
                Margin = new Thickness(8),
                Child = label,
                RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                RenderTransform = scale
            };

            cards.Add(new FullscreenGridCard { Card = card, Text = label, Scale = scale, Key = name });
        }

        var itemsControl = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => wrap),
            ItemsSource = cards.Select(c => c.Card).ToList(),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ClipToBounds = false,
            Margin = new Thickness(36)
        };
        host.Children.Add(itemsControl);

        // 随机掠过高亮阶段
        var sw = Stopwatch.StartNew();
        var prevIdx = -1;
        while (sw.ElapsedMilliseconds < durationMs)
        {
            ct.ThrowIfCancellationRequested();
            var nextIdx = PickRandomIndex(cards.Count, prevIdx);
            if (nextIdx >= 0)
            {
                if (prevIdx >= 0 && prevIdx < cards.Count)
                {
                    ApplyGridDefault(cards[prevIdx], defaultBg, defaultBorder, defaultFg);
                }

                ApplyGridHighlight(cards[nextIdx], highlightBg, highlightBorder, accentTextFg);
                prevIdx = nextIdx;
            }

            await Task.Delay(GridHighlightIntervalMs, ct);
        }

        if (prevIdx >= 0 && prevIdx < cards.Count)
        {
            ApplyGridDefault(cards[prevIdx], defaultBg, defaultBorder, defaultFg);
        }

        // 逐个点亮真实中奖卡片并放大发光
        var winnerIndices = new HashSet<int>();
        foreach (var w in winners)
        {
            ct.ThrowIfCancellationRequested();
            var idx = cards.FindIndex(c => string.Equals(c.Key, w.DisplayName, StringComparison.Ordinal));
            if (idx < 0 || !winnerIndices.Add(idx)) continue;

            ApplyGridWinner(cards[idx], winnerBg, winnerBorder, accentTextFg, glow);
            await Task.Delay(GridWinnerRevealGapMs, ct);
        }

        if (winnerIndices.Count > 0)
        {
            for (var i = 0; i < cards.Count; i++)
            {
                if (!winnerIndices.Contains(i))
                {
                    cards[i].Card.Opacity = 0.34;
                }
            }
        }

        await Task.Delay(260, ct);
    }

    private static async Task PlayFullscreenTypewriterAsync(
        StackPanel host,
        DrawHistoryEntry entry,
        string announcement,
        InkGlideSettings settings,
        double screenWidthDip,
        Color bodyColor,
        Color accentColor,
        bool animateTypewriter,
        CancellationToken ct)
    {
        host.Children.Clear();
        var colWidth = Math.Clamp(screenWidthDip - 112, 320, 1440);
        var count = Math.Max(1, entry.Items.Count);
        var bodyFontSize = count switch
        {
            <= 1 => 44.0,
            <= 3 => 38.0,
            <= 8 => 32.0,
            _ => 26.0
        };
        var resultFontSize = Math.Round(bodyFontSize * 1.52);

        var bodyBrush = new SolidColorBrush(bodyColor);
        var accentBrush = new SolidColorBrush(accentColor);

        var (prefix, suffix) = ExtractAnnouncementFraming(announcement, entry.Items);

        var block = new TextBlock
        {
            Width = colWidth,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = bodyBrush,
            FontSize = bodyFontSize,
            LineHeight = Math.Round(resultFontSize * 1.38)
        };

        var steps = new List<(Run TargetRun, string FullText, bool RevealWhole)>();

        if (!string.IsNullOrEmpty(prefix))
        {
            var prefixRun = new Run { FontSize = bodyFontSize, FontWeight = FontWeight.Normal, Foreground = bodyBrush, Text = prefix };
            block.Inlines?.Add(prefixRun);
            steps.Add((prefixRun, prefix, false));
        }

        for (var i = 0; i < entry.Items.Count; i++)
        {
            var item = entry.Items[i];
            if (settings.FRandomBatchAvatarEnabled && !string.IsNullOrWhiteSpace(item.AvatarPath) && File.Exists(item.AvatarPath))
            {
                try
                {
                    var avatarSize = Math.Clamp(Math.Round(resultFontSize * 0.92), 40, 68);
                    var avatar = new Border
                    {
                        Width = avatarSize,
                        Height = avatarSize,
                        CornerRadius = new CornerRadius(10),
                        ClipToBounds = true,
                        Margin = new Thickness(0, 0, 10, 0),
                        Child = new Image { Source = new Bitmap(item.AvatarPath), Stretch = Stretch.UniformToFill }
                    };
                    block.Inlines?.Add(new InlineUIContainer { Child = avatar, BaselineAlignment = BaselineAlignment.Center });
                }
                catch
                {
                    // 头像不可读时静默跳过。
                }
            }

            var display = settings.FRandomShowIdInStage && !string.IsNullOrWhiteSpace(item.StudentId)
                ? $"{item.StudentId} {item.DisplayName}"
                : item.DisplayName;
            var resultRun = new Run { FontSize = resultFontSize, FontWeight = FontWeight.Bold, Foreground = accentBrush, Text = display };
            block.Inlines?.Add(resultRun);
            steps.Add((resultRun, display, true));

            if (i < entry.Items.Count - 1)
            {
                var sepRun = new Run { FontSize = bodyFontSize, Foreground = bodyBrush, Text = "　　" };
                block.Inlines?.Add(sepRun);
                steps.Add((sepRun, "　　", true));
            }
        }

        if (!string.IsNullOrEmpty(suffix))
        {
            var suffixRun = new Run { FontSize = bodyFontSize, FontWeight = FontWeight.Normal, Foreground = bodyBrush, Text = suffix };
            block.Inlines?.Add(suffixRun);
            steps.Add((suffixRun, suffix, false));
        }

        // 先以完整内容量出最终高度锁定布局，避免打字机逐字吐出时整段上下跳动
        host.Children.Add(block);
        block.Measure(new Size(colWidth, double.PositiveInfinity));
        block.MinHeight = Math.Ceiling(block.DesiredSize.Height);

        if (!animateTypewriter)
        {
            return;
        }

        foreach (var (run, _, _) in steps)
        {
            run.Text = string.Empty;
        }

        foreach (var (run, fullText, revealWhole) in steps)
        {
            ct.ThrowIfCancellationRequested();
            if (revealWhole)
            {
                await Task.Delay(140, ct);
                run.Text = fullText;
                continue;
            }

            var elements = SplitGraphemes(fullText);
            var built = string.Empty;
            foreach (var elem in elements)
            {
                ct.ThrowIfCancellationRequested();
                built += elem;
                run.Text = built;
                await Task.Delay(48, ct);
            }
        }
    }

    private static (string Prefix, string Suffix) ExtractAnnouncementFraming(string announcement, IReadOnlyList<DrawPickedItem> items)
    {
        if (string.IsNullOrWhiteSpace(announcement) || items.Count == 0)
        {
            return (string.Empty, string.Empty);
        }

        var firstName = items[0].DisplayName;
        var lastName = items[^1].DisplayName;
        var startIdx = announcement.IndexOf(firstName, StringComparison.Ordinal);
        if (startIdx < 0)
        {
            return ($"{announcement.Trim()} ", string.Empty);
        }

        var endIdx = announcement.LastIndexOf(lastName, StringComparison.Ordinal);
        if (endIdx < startIdx)
        {
            endIdx = startIdx + firstName.Length;
        }
        else
        {
            endIdx += lastName.Length;
        }

        var prefix = announcement[..startIdx];
        var suffix = endIdx < announcement.Length ? announcement[endIdx..] : string.Empty;
        return (prefix, suffix);
    }

    private static List<string> SplitGraphemes(string text)
    {
        var list = new List<string>();
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            list.Add(enumerator.GetTextElement());
        }
        return list;
    }

    private static int PickRandomIndex(int count, int exclude)
    {
        if (count <= 0) return -1;
        if (count == 1) return exclude == 0 ? -1 : 0;
        var idx = Random.Shared.Next(count - 1);
        if (idx >= exclude) idx++;
        return idx;
    }

    private static void ApplyGridDefault(FullscreenGridCard card, IBrush bg, IBrush border, IBrush fg)
    {
        card.Card.Background = bg;
        card.Card.BorderBrush = border;
        card.Card.BorderThickness = new Thickness(1);
        card.Card.BoxShadow = default;
        card.Card.Opacity = 1;
        card.Text.Foreground = fg;
        card.Text.FontWeight = FontWeight.SemiBold;
        card.Scale.ScaleX = 1;
        card.Scale.ScaleY = 1;
    }

    private static void ApplyGridHighlight(FullscreenGridCard card, IBrush bg, IBrush border, IBrush fg)
    {
        card.Card.Background = bg;
        card.Card.BorderBrush = border;
        card.Card.BorderThickness = new Thickness(2);
        card.Text.Foreground = fg;
    }

    private static void ApplyGridWinner(FullscreenGridCard card, IBrush bg, IBrush border, IBrush fg, BoxShadows glow)
    {
        card.Card.Background = bg;
        card.Card.BorderBrush = border;
        card.Card.BorderThickness = new Thickness(3);
        card.Card.BoxShadow = glow;
        card.Card.Opacity = 1;
        card.Text.Foreground = fg;
        card.Text.FontWeight = FontWeight.Bold;
        card.Scale.ScaleX = 1.08;
        card.Scale.ScaleY = 1.08;
    }

    private static Color GetContrastingTextColor(Color bg)
    {
        var luminance = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255.0;
        return luminance > 0.62 ? Color.Parse("#FF141822") : Colors.White;
    }

    private static Control BuildResultItemChip(
        DrawPickedItem item,
        InkGlideSettings settings,
        double scale,
        bool isDarkSurface)
    {
        var stack = new StackPanel
        {
            Spacing = 7,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var avatarSize = Math.Round(44 * scale);
        var hasPhotoAvatar = settings.FRandomBatchAvatarEnabled &&
                             !string.IsNullOrWhiteSpace(item.AvatarPath) &&
                             File.Exists(item.AvatarPath);

        if (hasPhotoAvatar)
        {
            try
            {
                stack.Children.Add(new Border
                {
                    Width = avatarSize,
                    Height = avatarSize,
                    CornerRadius = new CornerRadius(avatarSize / 2.0),
                    ClipToBounds = true,
                    BorderBrush = new SolidColorBrush(Color.Parse(isDarkSurface ? "#44FFFFFF" : "#22000000")),
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new Image
                    {
                        Source = new Bitmap(item.AvatarPath!),
                        Stretch = Stretch.UniformToFill
                    }
                });
            }
            catch
            {
                hasPhotoAvatar = false;
            }
        }

        if (!hasPhotoAvatar && !string.IsNullOrWhiteSpace(item.DisplayName))
        {
            var initial = item.DisplayName.Trim()[0].ToString();
            var colorIdx = Math.Abs(item.DisplayName.GetHashCode(StringComparison.Ordinal)) % AvatarPalette.Length;
            stack.Children.Add(new Border
            {
                Width = avatarSize,
                Height = avatarSize,
                CornerRadius = new CornerRadius(avatarSize / 2.0),
                Background = new SolidColorBrush(AvatarPalette[colorIdx]),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = new TextBlock
                {
                    Text = initial,
                    FontSize = Math.Round(avatarSize * 0.44),
                    FontWeight = FontWeight.Bold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
        }

        var primaryFg = new SolidColorBrush(Color.Parse(isDarkSurface ? "#FFF5F5F5" : "#FF1C1C1C"));
        stack.Children.Add(new TextBlock
        {
            Text = item.DisplayName,
            FontSize = Math.Round(30 * scale),
            FontWeight = FontWeight.Bold,
            Foreground = primaryFg,
            HorizontalAlignment = HorizontalAlignment.Center
        });

        var metaParts = new List<string>();
        if (settings.FRandomResultShowMetaTags.HasFlag(StudentMetaTagFlags.StudentId) && !string.IsNullOrWhiteSpace(item.StudentId))
        {
            metaParts.Add($"#{item.StudentId}");
        }
        if (settings.FRandomResultShowMetaTags.HasFlag(StudentMetaTagFlags.Group) && !string.IsNullOrWhiteSpace(item.Group))
        {
            metaParts.Add(item.Group);
        }
        if (settings.FRandomResultShowMetaTags.HasFlag(StudentMetaTagFlags.Gender) && !string.IsNullOrWhiteSpace(item.Gender))
        {
            metaParts.Add(item.Gender);
        }
        if (!string.IsNullOrWhiteSpace(item.Subtitle))
        {
            metaParts.Add(item.Subtitle);
        }

        if (metaParts.Count > 0)
        {
            var tagBg = new SolidColorBrush(Color.Parse(isDarkSurface ? "#22FFFFFF" : "#10000000"));
            var tagFg = new SolidColorBrush(Color.Parse(isDarkSurface ? "#DDFFFFFF" : "#FF4A4A4A"));
            var tagWrap = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var part in metaParts)
            {
                tagWrap.Children.Add(new Border
                {
                    Margin = new Thickness(3, 0),
                    Padding = new Thickness(8, 2),
                    CornerRadius = new CornerRadius(6),
                    Background = tagBg,
                    Child = new TextBlock
                    {
                        Text = part,
                        FontSize = Math.Round(11.5 * scale),
                        Foreground = tagFg
                    }
                });
            }
            stack.Children.Add(tagWrap);
        }

        return new Border
        {
            Margin = new Thickness(6),
            Padding = new Thickness(20, 12),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.Parse(isDarkSurface ? "#14FFFFFF" : "#08000000")),
            BorderBrush = new SolidColorBrush(Color.Parse(isDarkSurface ? "#28FFFFFF" : "#18000000")),
            BorderThickness = new Thickness(1),
            Child = stack
        };
    }

    private void PositionFloatingCardByNineGrid(ScreenNineGridPosition pos)
    {
        var screen = Screens.Primary;
        if (screen is null) return;

        var area = screen.WorkingArea;
        const int cardW = 440;
        const int cardH = 240;
        const int margin = 36;

        var x = pos switch
        {
            ScreenNineGridPosition.TopLeft or ScreenNineGridPosition.MiddleLeft or ScreenNineGridPosition.BottomLeft => area.X + margin,
            ScreenNineGridPosition.TopRight or ScreenNineGridPosition.MiddleRight or ScreenNineGridPosition.BottomRight => area.Right - cardW - margin,
            _ => area.X + Math.Max(margin, (area.Width - cardW) / 2)
        };

        var y = pos switch
        {
            ScreenNineGridPosition.TopLeft or ScreenNineGridPosition.TopCenter or ScreenNineGridPosition.TopRight => area.Y + 84,
            ScreenNineGridPosition.BottomLeft or ScreenNineGridPosition.BottomCenter or ScreenNineGridPosition.BottomRight => area.Bottom - cardH - margin,
            _ => area.Y + Math.Max(84, (area.Height - cardH) / 2)
        };

        Position = new PixelPoint(x, y);
    }

    private void ShowZeroFlash(bool isFullscreen)
    {
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        Dispatcher.UIThread.Post(async () =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle != nint.Zero)
            {
                if (!isFullscreen)
                {
                    Win32InteropExtensions.SetNoActivateToolWindow(handle);
                }

                if (!_registeredZeroFlash || _lastRegisteredFullscreen != isFullscreen)
                {
                    _registeredZeroFlash = true;
                    _lastRegisteredFullscreen = isFullscreen;
                    await App.CurrentApp.ZOrderManager.RegisterAndShowZeroFlashAsync(
                        WindowId,
                        handle,
                        SuiteWindowRole.SuiteUtilityOverlay,
                        isOpaqueFullscreen: isFullscreen,
                        activate: isFullscreen);
                }
            }

            Opacity = 1;
            if (isFullscreen)
            {
                Activate();
            }
            App.CurrentApp.WindowCoordinator.RestackAll();
        }, DispatcherPriority.Loaded);
    }

    private void StartAutoCloseCountdown(int seconds, bool isFullscreen)
    {
        _autoCloseIsFullscreen = isFullscreen;
        _autoCloseDurationMs = Math.Max(1, seconds) * 1000;
        _autoCloseStartUtc = DateTimeOffset.UtcNow;

        if (isFullscreen)
        {
            SetEdgeProgressVisibility(true);
            UpdateEdgeScales(1.0);
            FullscreenCountdownBadge.IsVisible = true;
            FullscreenCountdownText.Text = $"剩余 {seconds} 秒";
        }
        else
        {
            AutoCloseProgressBar.IsVisible = true;
            AutoCloseProgressBar.Value = 100;
        }

        _autoCloseTimer.Start();
    }

    private void SetEdgeProgressVisibility(bool visible)
    {
        EdgeTop.IsVisible = visible;
        EdgeBottom.IsVisible = visible;
        EdgeLeft.IsVisible = visible;
        EdgeRight.IsVisible = visible;
    }

    private void UpdateEdgeScales(double ratio)
    {
        var clamped = Math.Clamp(ratio, 0.0, 1.0);
        _edgeTopScale.ScaleX = clamped;
        _edgeBottomScale.ScaleX = clamped;
        _edgeLeftScale.ScaleY = clamped;
        _edgeRightScale.ScaleY = clamped;
    }

    private void CancelAllPlayback()
    {
        _autoCloseTimer.Stop();
        if (_fullscreenCts is not null)
        {
            try
            {
                _fullscreenCts.Cancel();
            }
            catch
            {
                // 已完成令牌安全忽略。
            }
            _fullscreenCts.Dispose();
            _fullscreenCts = null;
        }
    }

    private IBrush ResolveAccentBrush() => new SolidColorBrush(ResolveAccentColor());

    private Color ResolveAccentColor()
    {
        if (Application.Current is { } app &&
            app.TryFindResource("AccentFillColorDefaultBrush", ActualThemeVariant, out var value) &&
            value is ISolidColorBrush solid)
        {
            return solid.Color;
        }
        return Color.Parse("#FF0067C0");
    }

    private void OnAutoCloseTick(object? sender, EventArgs e)
    {
        var elapsed = (DateTimeOffset.UtcNow - _autoCloseStartUtc).TotalMilliseconds;
        var remain = Math.Max(0, _autoCloseDurationMs - elapsed);
        var ratio = remain / _autoCloseDurationMs;

        if (_autoCloseIsFullscreen)
        {
            UpdateEdgeScales(ratio);
            var remainSec = (int)Math.Ceiling(remain / 1000.0);
            FullscreenCountdownText.Text = $"剩余 {Math.Max(0, remainSec)} 秒";
        }
        else
        {
            AutoCloseProgressBar.Value = ratio * 100.0;
        }

        if (remain <= 0)
        {
            CancelAllPlayback();
            Hide();
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CancelAllPlayback();
        Hide();
    }

    private void OnRootPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!FullscreenOverlayBorder.IsVisible)
        {
            return;
        }

        // 520ms 内三连击关闭全屏大幕，防止误触一次就关闭课堂展示
        var now = Environment.TickCount64;
        if (_clickCount == 0 || now - _firstClickTimestamp > TripleClickWindowMs)
        {
            _clickCount = 1;
            _firstClickTimestamp = now;
            return;
        }

        _clickCount++;
        if (_clickCount >= 3)
        {
            _clickCount = 0;
            CancelAllPlayback();
            Hide();
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CancelAllPlayback();
            Hide();
        }
    }
}
