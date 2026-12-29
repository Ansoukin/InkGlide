using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 可选独立 FRandom 迷你悬浮窗（默认关闭以避免与桌面主悬浮栏重叠，按需开启）；
/// 无可显示按钮时自动隐藏，避免在桌面残留空壳浮窗。
/// </summary>
public sealed partial class FRandomMiniFloatWindow : Window
{
    public const string WindowId = "inkglide.frandom-mini-float";

    private bool _registeredZeroFlash;

    public FRandomMiniFloatWindow()
    {
        InitializeComponent();
        Closed += async (_, _) => await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        PositionToRightEdge();
        ApplySettings(App.CurrentApp.SettingsService.Current);
    }

    public void ApplySettings(InkGlideSettings settings)
    {
        ButtonsHost.Children.Clear();
        var configured = settings.FRandomStandaloneFloatButtons ?? [];
        if (!settings.FRandomStandaloneFloatWindow || configured.Count == 0)
        {
            // 无可显示按钮时自动隐藏，避免桌面残留空壳浮窗。
            Hide();
            return;
        }

        foreach (var id in configured)
        {
            var item = ResolveButtonSpec(id);
            if (item is null) continue;

            var btn = new Button
            {
                Width = 38,
                Height = 38,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(Color.Parse("#24FFFFFF")),
                BorderThickness = new Thickness(0),
                Foreground = Brushes.White,
                Content = new TextBlock
                {
                    Text = item.Value.Glyph,
                    FontFamily = SuiteUiResources.FluentIconsFontFamily,
                    FontSize = 17,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            ToolTip.SetTip(btn, item.Value.Label);
            var action = item.Value.Action;
            btn.Click += (_, _) => action();
            ButtonsHost.Children.Add(btn);
        }

        if (ButtonsHost.Children.Count == 0)
        {
            Hide();
            return;
        }

        Opacity = Math.Clamp(settings.FRandomStandaloneFloatOpacity, 0.4, 1.0);
        ShowZeroFlash();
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
                    isOpaqueFullscreen: false,
                    activate: false);
            }

            Opacity = Math.Clamp(App.CurrentApp.SettingsService.Current.FRandomStandaloneFloatOpacity, 0.4, 1.0);
        }, DispatcherPriority.Loaded);
    }

    private static (string Label, string Glyph, Action Action)? ResolveButtonSpec(string id) => id switch
    {
        "quickPick" => ("一键闪抽 1 人", FluentIcons.FlashRegular, () => _ = App.CurrentApp.TriggerQuickPickAsync(1)),
        "rollCall" => ("打开课堂点名", FluentIcons.PeopleRegular, () => App.CurrentApp.ShowFRandomWindow("rollcall")),
        "lottery" => ("打开课堂抽奖", FluentIcons.SparkleRegular, () => App.CurrentApp.ShowFRandomWindow("lottery")),
        "randomNum" => ("打开随机数", FluentIcons.AppsRegular, () => App.CurrentApp.ShowFRandomWindow("randomnum")),
        "timer" => ("打开三合一计时器", FluentIcons.TimerRegular, () => App.CurrentApp.ShowFRandomWindow("timer")),
        _ => null
    };

    private void PositionToRightEdge()
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        var area = screen.WorkingArea;
        Position = new PixelPoint(area.Right - 196, area.Y + area.Height / 2);
    }

    private void OnDragPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is Border or StackPanel)
        {
            BeginMoveDrag(e);
        }
    }
}
