using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;
using InkGlide.FRandom.Models;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 课堂抽选结果呈现窗体：
/// 支持 9 宫格暗色悬浮结果卡片（含头像/首字徽章、元数据标签与自动关闭进度条）
/// 以及全屏聚光灯缓停滚动揭晓动画。
/// </summary>
public sealed partial class FRandomResultOverlayWindow : Window
{
    public const string WindowId = "inkglide.frandom-result-overlay";

    private static readonly Color[] AvatarPalette =
    [
        Color.Parse("#FF2563EB"),
        Color.Parse("#FF0D9488"),
        Color.Parse("#FF7C3AED"),
        Color.Parse("#FFD97706"),
        Color.Parse("#FFDB2777"),
        Color.Parse("#FF0284C7")
    ];

    private readonly DispatcherTimer _autoCloseTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly DispatcherTimer _rollAnimTimer = new() { Interval = TimeSpan.FromMilliseconds(45) };
    private readonly ScaleTransform _cardScale = new(1, 1);

    private DateTimeOffset _autoCloseStartUtc;
    private int _autoCloseDurationMs;
    private bool _registeredZeroFlash;

    private IReadOnlyList<string> _rollPool = [];
    private DrawHistoryEntry? _pendingEntry;
    private string _pendingAnnouncement = string.Empty;
    private int _rollTotalTicks;
    private int _rollTicksRemaining;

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

        FloatingCardBorder.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        FloatingCardBorder.RenderTransform = _cardScale;
        _cardScale.Transitions =
        [
            new DoubleTransition { Property = ScaleTransform.ScaleXProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() },
            new DoubleTransition { Property = ScaleTransform.ScaleYProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new CubicEaseOut() }
        ];

        _autoCloseTimer.Tick += OnAutoCloseTick;
        _rollAnimTimer.Tick += OnRollAnimTick;
        Closed += async (_, _) =>
        {
            _autoCloseTimer.Stop();
            _rollAnimTimer.Stop();
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };
    }

    public void PresentResult(DrawHistoryEntry entry, string announcement, IReadOnlyList<string>? candidateRollNames = null)
    {
        var settings = App.CurrentApp.SettingsService.Current;
        if (settings.FRandomResultDisplayMode == FRandomResultDisplayMode.InlineOnly)
        {
            return;
        }

        _autoCloseTimer.Stop();
        _rollAnimTimer.Stop();
        _pendingEntry = entry;
        _pendingAnnouncement = announcement;

        var isFullscreen = settings.FRandomResultDisplayMode is
            FRandomResultDisplayMode.FullscreenGrid or FRandomResultDisplayMode.FullscreenText;

        FloatingCardBorder.IsVisible = !isFullscreen;
        FullscreenOverlayBorder.IsVisible = isFullscreen;

        if (isFullscreen)
        {
            ConfigureFullscreenStage(entry, settings, candidateRollNames ?? []);
        }
        else
        {
            ConfigureFloatingCard(entry, announcement, settings);
        }

        ShowZeroFlash();
    }

    private void ConfigureFloatingCard(DrawHistoryEntry entry, string announcement, InkGlideSettings settings)
    {
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowState = WindowState.Normal;

        CardHeaderText.Text = $"{entry.SourceName} · {entry.AlgorithmLabel}";
        CardAnnouncementText.Text = announcement;
        CardAnnouncementText.IsVisible = !string.IsNullOrWhiteSpace(announcement);
        CardMetaFooterText.Text = entry.VerifiableProof is not null
            ? $"公平校验凭证已记录 · 摘要 {entry.VerifiableProof.ResultDigestSha256[..12]}…"
            : (entry.IsOrchestrated ? "演示编排批次（未生成公平校验凭证）" : "点击关闭或按 Esc 键可随时收起");

        var scale = Math.Clamp(settings.FRandomResultCardScale, 0.75, 1.6);
        CardItemsPanel.Children.Clear();
        foreach (var item in entry.Items)
        {
            CardItemsPanel.Children.Add(BuildResultItemChip(item, settings, scale, isFullscreen: false));
        }

        // 入场轻弹缩放
        var savedTransitions = _cardScale.Transitions;
        _cardScale.Transitions = null;
        _cardScale.ScaleX = 0.92;
        _cardScale.ScaleY = 0.92;
        _cardScale.Transitions = savedTransitions;
        Dispatcher.UIThread.Post(() =>
        {
            _cardScale.ScaleX = 1.0;
            _cardScale.ScaleY = 1.0;
        }, DispatcherPriority.Render);

        PositionFloatingCardByNineGrid(settings.FRandomResultCardPosition);

        if (settings.FRandomResultAutoCloseSec > 0)
        {
            _autoCloseDurationMs = settings.FRandomResultAutoCloseSec * 1000;
            _autoCloseStartUtc = DateTimeOffset.UtcNow;
            AutoCloseProgressBar.IsVisible = true;
            AutoCloseProgressBar.Value = 100;
            _autoCloseTimer.Start();
        }
        else
        {
            AutoCloseProgressBar.IsVisible = false;
        }
    }

    private void ConfigureFullscreenStage(
        DrawHistoryEntry entry,
        InkGlideSettings settings,
        IReadOnlyList<string> candidateRollNames)
    {
        SizeToContent = SizeToContent.Manual;
        var primary = Screens.Primary;
        if (primary is not null)
        {
            Position = new PixelPoint(primary.Bounds.X, primary.Bounds.Y);
            Width = primary.Bounds.Width / primary.Scaling;
            Height = primary.Bounds.Height / primary.Scaling;
        }

        FullscreenTitleText.Text = $"{entry.SourceName} · {entry.AlgorithmLabel}";
        FullscreenFooterText.Text = "正在抽取…";
        FullscreenAnnouncementText.Text = string.Empty;
        FullscreenGridPanel.Children.Clear();

        _rollPool = candidateRollNames.Count > 0
            ? candidateRollNames
            : entry.Items.Select(i => i.DisplayName).ToArray();

        var durationMs = Math.Clamp(settings.FRandomResultFullscreenRollMs, 500, 5000);
        // 采用前快后慢的缓停节拍，总步数按目标时长估算
        _rollTotalTicks = Math.Max(10, durationMs / 80);
        _rollTicksRemaining = _rollTotalTicks;
        _rollAnimTimer.Interval = TimeSpan.FromMilliseconds(45);

        FullscreenBigRollText.IsVisible = true;
        FullscreenBigRollText.Text = _rollPool[0];
        _rollAnimTimer.Start();
    }

    private void OnRollAnimTick(object? sender, EventArgs e)
    {
        if (_pendingEntry is null)
        {
            _rollAnimTimer.Stop();
            return;
        }

        if (_rollTicksRemaining > 0)
        {
            _rollTicksRemaining--;
            var progress = 1.0 - (double)_rollTicksRemaining / Math.Max(1, _rollTotalTicks);
            // 二次缓动拉长末段间隔（45ms → 175ms），增强课堂揭晓悬念
            var nextMs = 45.0 + 130.0 * progress * progress;
            _rollAnimTimer.Interval = TimeSpan.FromMilliseconds(nextMs);

            var idx = Random.Shared.Next(_rollPool.Count);
            FullscreenBigRollText.Text = _rollPool[idx];
            return;
        }

        _rollAnimTimer.Stop();
        var settings = App.CurrentApp.SettingsService.Current;
        if (settings.FRandomResultDisplayMode == FRandomResultDisplayMode.FullscreenGrid || _pendingEntry.Items.Count > 1)
        {
            FullscreenBigRollText.IsVisible = false;
            FullscreenGridPanel.Children.Clear();
            foreach (var item in _pendingEntry.Items)
            {
                FullscreenGridPanel.Children.Add(BuildResultItemChip(item, settings, 1.35, isFullscreen: true));
            }
        }
        else
        {
            FullscreenBigRollText.IsVisible = true;
            FullscreenBigRollText.Text = _pendingEntry.Items[0].DisplayName;
        }

        FullscreenAnnouncementText.Text = _pendingAnnouncement;
        FullscreenFooterText.Text = "点击任意空白区域或按 Esc 键返回课堂";
    }

    private static Control BuildResultItemChip(DrawPickedItem item, InkGlideSettings settings, double scale, bool isFullscreen)
    {
        var stack = new StackPanel
        {
            Spacing = 7,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var avatarSize = Math.Round((isFullscreen ? 72 : 46) * scale);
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
                    BorderBrush = new SolidColorBrush(Color.Parse("#66FFFFFF")),
                    BorderThickness = new Thickness(1.5),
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

        stack.Children.Add(new TextBlock
        {
            Text = item.DisplayName,
            FontSize = Math.Round((isFullscreen ? 38 : 30) * scale),
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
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
            var tagWrap = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var part in metaParts)
            {
                tagWrap.Children.Add(new Border
                {
                    Margin = new Thickness(3, 0),
                    Padding = new Thickness(8, 2),
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(Color.Parse("#22FFFFFF")),
                    Child = new TextBlock
                    {
                        Text = part,
                        FontSize = Math.Round((isFullscreen ? 13 : 11.5) * scale),
                        Foreground = new SolidColorBrush(Color.Parse("#DDFFFFFF"))
                    }
                });
            }
            stack.Children.Add(tagWrap);
        }

        return new Border
        {
            Margin = new Thickness(7),
            Padding = new Thickness(22, 14),
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(Color.Parse(isFullscreen ? "#1EFFFFFF" : "#18FFFFFF")),
            BorderBrush = new SolidColorBrush(Color.Parse("#38FFFFFF")),
            BorderThickness = new Thickness(1),
            Child = stack
        };
    }

    private void PositionFloatingCardByNineGrid(ScreenNineGridPosition pos)
    {
        var screen = Screens.Primary;
        if (screen is null) return;

        var area = screen.WorkingArea;
        const int cardW = 420;
        const int cardH = 230;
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

    private void ShowZeroFlash()
    {
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        Dispatcher.UIThread.Post(async () =>
        {
            var handle = TryGetPlatformHandle()?.Handle ?? nint.Zero;
            if (handle != nint.Zero && !_registeredZeroFlash)
            {
                _registeredZeroFlash = true;
                await App.CurrentApp.ZOrderManager.RegisterAndShowZeroFlashAsync(
                    WindowId,
                    handle,
                    SuiteWindowRole.SuiteUtilityOverlay,
                    isOpaqueFullscreen: FullscreenOverlayBorder.IsVisible,
                    activate: false);
            }

            Opacity = 1;
        }, DispatcherPriority.Loaded);
    }

    private void OnAutoCloseTick(object? sender, EventArgs e)
    {
        var elapsed = (DateTimeOffset.UtcNow - _autoCloseStartUtc).TotalMilliseconds;
        var remain = Math.Max(0, _autoCloseDurationMs - elapsed);
        AutoCloseProgressBar.Value = remain / _autoCloseDurationMs * 100.0;
        if (remain <= 0)
        {
            _autoCloseTimer.Stop();
            Hide();
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        _autoCloseTimer.Stop();
        _rollAnimTimer.Stop();
        Hide();
    }

    private void OnRootPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (FullscreenOverlayBorder.IsVisible && _rollTicksRemaining <= 0)
        {
            Hide();
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _autoCloseTimer.Stop();
            _rollAnimTimer.Stop();
            Hide();
        }
    }
}
