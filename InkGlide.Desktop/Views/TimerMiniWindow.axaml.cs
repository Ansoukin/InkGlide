using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 264×138 暗色半透明迷你悬浮计时窗：支持任意拖拽、开始/暂停、重置、还原主窗与底部实时倒计时进度条。
/// </summary>
public sealed partial class TimerMiniWindow : Window
{
    public const string WindowId = "inkglide.timer-mini";

    private bool _registeredZeroFlash;

    public event Action? RestoreRequested;
    public event Action? ToggleRunRequested;
    public event Action? ResetRequested;

    public TimerMiniWindow()
    {
        InitializeComponent();
        RestoreButton.Content = CreateGlyph(FluentIcons.ArrowMaximizeRegular, 14);
        ToggleButton.Content = CreateGlyph(FluentIcons.PlayFilled, 14);
        ResetButton.Content = CreateGlyph(FluentIcons.ArrowResetRegular, 14);
        CloseButton.Content = CreateGlyph(FluentIcons.DismissRegular, 13);

        Closed += async (_, _) => await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        PositionNearTopRight();
    }

    public void UpdateDisplay(
        string modeLabel,
        string timeText,
        bool isRunning,
        bool isHostSynced,
        double? progressPercent = null)
    {
        ModeBadgeText.Text = modeLabel;
        TimeReadoutText.Text = timeText;
        SyncBadge.IsVisible = isHostSynced;
        ToggleButton.Content = CreateGlyph(isRunning ? FluentIcons.PauseFilled : FluentIcons.PlayFilled, 14);

        if (progressPercent is { } pct)
        {
            MiniProgressBar.IsVisible = true;
            MiniProgressBar.Value = Math.Clamp(pct, 0, 100);
            var barColor = pct < 15
                ? Color.Parse("#FFEF4444")
                : (pct < 35 ? Color.Parse("#FFF59E0B") : Color.Parse("#FF10B981"));
            MiniProgressBar.Foreground = new SolidColorBrush(barColor);
            StatusDot.Background = new SolidColorBrush(isRunning ? barColor : Color.Parse("#FF71717A"));
            TimeReadoutText.Foreground = pct < 15 && isRunning
                ? new SolidColorBrush(Color.Parse("#FFFCA5A5"))
                : Brushes.White;
        }
        else
        {
            MiniProgressBar.IsVisible = false;
            StatusDot.Background = new SolidColorBrush(isRunning ? Color.Parse("#FF10B981") : Color.Parse("#FF71717A"));
            TimeReadoutText.Foreground = Brushes.White;
        }

        Opacity = Math.Clamp(App.CurrentApp.SettingsService.Current.FRandomTimerMiniWindowOpacity, 0.4, 1.0);
    }

    public void ShowZeroFlash()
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
                    isOpaqueFullscreen: false,
                    activate: false);
            }

            Opacity = Math.Clamp(App.CurrentApp.SettingsService.Current.FRandomTimerMiniWindowOpacity, 0.4, 1.0);
        }, DispatcherPriority.Loaded);
    }

    private void PositionNearTopRight()
    {
        var screen = Screens.Primary;
        if (screen is null) return;

        var area = screen.WorkingArea;
        Position = new PixelPoint(area.Right - 292, area.Y + 86);
    }

    private static TextBlock CreateGlyph(string glyph, double fontSize) => new()
    {
        Text = glyph,
        FontFamily = SuiteUiResources.FluentIconsFontFamily,
        FontSize = fontSize,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private void OnDragPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is Border or Grid or TextBlock or StackPanel)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnRestoreClick(object? sender, RoutedEventArgs e) => RestoreRequested?.Invoke();
    private void OnToggleClick(object? sender, RoutedEventArgs e) => ToggleRunRequested?.Invoke();
    private void OnResetClick(object? sender, RoutedEventArgs e) => ResetRequested?.Invoke();
    private void OnCloseClick(object? sender, RoutedEventArgs e) => Hide();
}
