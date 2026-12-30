using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Protocol.Models;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

public sealed partial class FRandomMiniFloatWindow : Window
{
    public const string WindowId = "inkglide.frandom-mini-float";

    private bool _registeredZeroFlash;

    public FRandomMiniFloatWindow()
    {
        InitializeComponent();
        App.CurrentApp.ActualThemeVariantChanged += OnThemeChanged;
        Closed += async (_, _) =>
        {
            App.CurrentApp.ActualThemeVariantChanged -= OnThemeChanged;
            await App.CurrentApp.ZOrderManager.UnregisterAsync(WindowId);
        };
        PositionToRightEdge();
        ApplySettings(App.CurrentApp.SettingsService.Current);
    }

    private void OnThemeChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => ApplySettings(App.CurrentApp.SettingsService.Current));

    public void ApplySettings(InkGlideSettings settings)
    {
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        CapsuleBorder.Background = new SolidColorBrush(Color.Parse(isDark ? "#F2242424" : "#F6F9F9F9"));
        CapsuleBorder.BorderBrush = new SolidColorBrush(Color.Parse(isDark ? "#2EFFFFFF" : "#22000000"));

        ButtonsHost.Children.Clear();
        var configured = settings.FRandomStandaloneFloatButtons ?? [];
        if (!settings.FRandomStandaloneFloatWindow || configured.Count == 0)
        {
            Hide();
            return;
        }

        var btnBg = new SolidColorBrush(Color.Parse(isDark ? "#18FFFFFF" : "#0B000000"));
        var btnFg = new SolidColorBrush(Color.Parse(isDark ? "#FFF2F2F2" : "#FF1F1F1F"));

        foreach (var id in configured)
        {
            var item = ResolveButtonSpec(id);
            if (item is null) continue;

            var btn = new Button
            {
                Width = 36,
                Height = 36,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                Background = btnBg,
                BorderThickness = new Thickness(0),
                Foreground = btnFg,
                Content = new TextBlock
                {
                    Text = item.Value.Glyph,
                    FontFamily = SuiteUiResources.FluentIconsFontFamily,
                    FontSize = 16,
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
            if (handle != nint.Zero)
            {
                Win32InteropExtensions.SetNoActivateToolWindow(handle);
                if (!_registeredZeroFlash)
                {
                    _registeredZeroFlash = true;
                    await App.CurrentApp.ZOrderManager.RegisterAndShowZeroFlashAsync(
                        WindowId,
                        handle,
                        SuiteWindowRole.SuiteUtilityOverlay,
                        isOpaqueFullscreen: false,
                        activate: false);
                }
            }

            Opacity = Math.Clamp(App.CurrentApp.SettingsService.Current.FRandomStandaloneFloatOpacity, 0.4, 1.0);
            App.CurrentApp.WindowCoordinator.RestackAll();
        }, DispatcherPriority.Loaded);
    }

    private static (string Label, string Glyph, Action Action)? ResolveButtonSpec(string id) => id switch
    {
        "quickPick" => ("一键闪抽 1 人", FluentIcons.FlashRegular, () => _ = App.CurrentApp.TriggerQuickPickAsync(1)),
        "rollCall" => ("打开课堂点名", FluentIcons.PeopleRegular, () => App.CurrentApp.ShowFRandomWindow("rollcall")),
        "lottery" => ("打开课堂抽奖", FluentIcons.GiftRegular, () => App.CurrentApp.ShowFRandomWindow("lottery")),
        "randomNum" => ("抽取数字", FluentIcons.NumberSymbolRegular, () => App.CurrentApp.ShowFRandomWindow("randomnum")),
        "timer" => ("打开课堂计时器", FluentIcons.TimerRegular, () => App.CurrentApp.ShowFRandomWindow("timer")),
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
