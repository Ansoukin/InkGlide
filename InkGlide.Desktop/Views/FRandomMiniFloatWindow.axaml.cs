using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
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
    private bool _dragPointerDown;
    private bool _dragMoved;
    private bool _suppressNextClick;
    private (int X, int Y) _downCursorPx;
    private PixelPoint _downWindowPos;

    public FRandomMiniFloatWindow()
    {
        InitializeComponent();

        // WS_EX_NOACTIVATE 工具窗不可依赖系统 BeginMoveDrag；采用隧道监听 + 像素位移阈值，
        // 既允许按住左侧握把拖动，也允许按住任意按钮滑动拖动而不误触点击。
        CapsuleBorder.AddHandler(PointerPressedEvent, OnCapsulePointerPressed, RoutingStrategies.Tunnel);
        CapsuleBorder.AddHandler(PointerMovedEvent, OnCapsulePointerMoved, RoutingStrategies.Tunnel);
        CapsuleBorder.AddHandler(PointerReleasedEvent, OnCapsulePointerReleased, RoutingStrategies.Tunnel);
        CapsuleBorder.PointerCaptureLost += (_, _) =>
        {
            _dragPointerDown = false;
            _dragMoved = false;
        };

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
        CapsuleBorder.Background = new SolidColorBrush(Color.Parse(isDark ? "#F2282828" : "#F6F9F9F9"));
        CapsuleBorder.BorderBrush = new SolidColorBrush(Color.Parse(isDark ? "#2EFFFFFF" : "#22000000"));

        DragGripDots.Children.Clear();
        var dotBrush = new SolidColorBrush(Color.Parse(isDark ? "#55FFFFFF" : "#44000000"));
        for (var i = 0; i < 6; i++)
        {
            DragGripDots.Children.Add(new Ellipse
            {
                Width = 2.5,
                Height = 2.5,
                Fill = dotBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
        }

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
            btn.Click += (_, _) =>
            {
                if (_suppressNextClick)
                {
                    _suppressNextClick = false;
                    return;
                }
                action();
            };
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
        "quickPick" => ("一键闪抽 1 人", FluentIcons.FlashFilled, () => _ = App.CurrentApp.TriggerQuickPickAsync(1)),
        "rollCall" => ("打开课堂点名", FluentIcons.PeopleFilled, () => App.CurrentApp.ShowFRandomWindow("rollcall")),
        "lottery" => ("打开课堂抽奖", FluentIcons.GiftFilled, () => App.CurrentApp.ShowFRandomWindow("lottery")),
        "randomNum" => ("抽取数字", FluentIcons.NumberSymbolRegular, () => App.CurrentApp.ShowFRandomWindow("randomnum")),
        "timer" => ("打开课堂计时器", FluentIcons.TimerFilled, () => App.CurrentApp.ShowTimer()),
        _ => null
    };

    private void PositionToRightEdge()
    {
        var screen = Screens.Primary;
        if (screen is null) return;
        var area = screen.WorkingArea;
        Position = new PixelPoint(area.Right - 210, area.Y + area.Height / 2);
    }

    private void OnCapsulePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragPointerDown = true;
        _dragMoved = false;
        _suppressNextClick = false;
        _downCursorPx = Win32WindowHelper.GetCursorScreenPosPx();
        _downWindowPos = Position;

        // 从握把或空白区域按下时立即捕获指针，免去按钮抢占焦点
        if (e.Source is Border or Ellipse or UniformGrid or StackPanel)
        {
            e.Pointer.Capture(CapsuleBorder);
        }
    }

    private void OnCapsulePointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragPointerDown) return;

        var cur = Win32WindowHelper.GetCursorScreenPosPx();
        var dx = cur.X - _downCursorPx.X;
        var dy = cur.Y - _downCursorPx.Y;

        if (!_dragMoved)
        {
            if (Math.Abs(dx) < 6 && Math.Abs(dy) < 6)
            {
                return;
            }

            _dragMoved = true;
            _suppressNextClick = true;
            e.Pointer.Capture(CapsuleBorder);
        }

        Position = ClampToVirtualScreens(new PixelPoint(_downWindowPos.X + dx, _downWindowPos.Y + dy));
        e.Handled = true;
    }

    private void OnCapsulePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragPointerDown) return;

        var wasDragged = _dragMoved;
        _dragPointerDown = false;
        _dragMoved = false;
        if (e.Pointer.Captured == CapsuleBorder)
        {
            e.Pointer.Capture(null);
        }

        if (wasDragged)
        {
            e.Handled = true;
        }
    }

    private PixelPoint ClampToVirtualScreens(PixelPoint candidate)
    {
        var screen = Screens.ScreenFromPoint(candidate) ?? Screens.Primary;
        if (screen is null) return candidate;

        var area = screen.WorkingArea;
        var scale = Math.Max(0.5, screen.Scaling);
        var winW = (int)Math.Ceiling(Math.Max(Bounds.Width, 120) * scale);
        var winH = (int)Math.Ceiling(Math.Max(Bounds.Height, 48) * scale);

        var maxX = Math.Max(area.X, area.Right - winW);
        var maxY = Math.Max(area.Y, area.Bottom - winH);
        return new PixelPoint(
            Math.Clamp(candidate.X, area.X, maxX),
            Math.Clamp(candidate.Y, area.Y, maxY));
    }
}
