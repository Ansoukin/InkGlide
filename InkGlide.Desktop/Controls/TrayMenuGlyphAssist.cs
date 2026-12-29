using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using ClassIsland.Suite.Ui;

namespace InkGlide.Desktop.Controls;

/// <summary>
/// 托盘原生菜单矢量图标与紧凑尺寸辅助属性：
/// 1. 在 Avalonia 托盘菜单生成对应的 MenuItem 时注入线性 FluentIcons 矢量字形，
///    使图标继承动态前景色并随系统浅色/深色主题自动适配；
/// 2. 为托盘菜单项及其宿主容器打上紧凑样式标记，收紧行高与横向留白。
/// </summary>
public static class TrayMenuGlyphAssist
{
    public static readonly AttachedProperty<string?> GlyphProperty =
        AvaloniaProperty.RegisterAttached<NativeMenuItem, string?>("Glyph", typeof(TrayMenuGlyphAssist));

    public static readonly AttachedProperty<bool> UseBrandLogoProperty =
        AvaloniaProperty.RegisterAttached<NativeMenuItem, bool>("UseBrandLogo", typeof(TrayMenuGlyphAssist));

    public static readonly AttachedProperty<bool> BindIconProperty =
        AvaloniaProperty.RegisterAttached<MenuItem, bool>("BindIcon", typeof(TrayMenuGlyphAssist));

    public static void SetGlyph(NativeMenuItem item, string? glyph) => item.SetValue(GlyphProperty, glyph);
    public static string? GetGlyph(NativeMenuItem item) => item.GetValue(GlyphProperty);

    public static void SetUseBrandLogo(NativeMenuItem item, bool value) => item.SetValue(UseBrandLogoProperty, value);
    public static bool GetUseBrandLogo(NativeMenuItem item) => item.GetValue(UseBrandLogoProperty);

    public static void SetBindIcon(MenuItem item, bool value) => item.SetValue(BindIconProperty, value);
    public static bool GetBindIcon(MenuItem item) => item.GetValue(BindIconProperty);

    static TrayMenuGlyphAssist()
    {
        BindIconProperty.Changed.AddClassHandler<MenuItem>(OnBindIconChanged);
    }

    private static void OnBindIconChanged(MenuItem menuItem, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.NewValue is not true) return;

        ApplyTrayMenuStylingAndGlyph(menuItem);
        menuItem.DataContextChanged -= OnMenuItemDataContextChanged;
        menuItem.DataContextChanged += OnMenuItemDataContextChanged;
        menuItem.AttachedToVisualTree -= OnMenuItemAttachedToVisualTree;
        menuItem.AttachedToVisualTree += OnMenuItemAttachedToVisualTree;
    }

    private static void OnMenuItemDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is MenuItem menuItem)
        {
            ApplyTrayMenuStylingAndGlyph(menuItem);
        }
    }

    private static void OnMenuItemAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not MenuItem menuItem || menuItem.DataContext is not NativeMenuItem) return;

        // 向上查找托盘菜单面板与顶层弹出窗口，仅对托盘原生菜单应用紧凑尺寸，不影响应用内其它菜单
        var presenter = menuItem.FindAncestorOfType<MenuFlyoutPresenter>();
        if (presenter is not null && !presenter.Classes.Contains("tray-menu-presenter"))
        {
            presenter.Classes.Add("tray-menu-presenter");
        }

        var menu = menuItem.FindAncestorOfType<ContextMenu>();
        if (menu is not null && !menu.Classes.Contains("tray-menu-context"))
        {
            menu.Classes.Add("tray-menu-context");
        }

        // 收紧同级分隔线上下间距
        if (menuItem.Parent is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                if (child is Separator sep && !sep.Classes.Contains("tray-menu-sep"))
                {
                    sep.Classes.Add("tray-menu-sep");
                }
            }
        }
    }

    private static void ApplyTrayMenuStylingAndGlyph(MenuItem menuItem)
    {
        if (menuItem.DataContext is not NativeMenuItem nativeItem) return;

        if (!menuItem.Classes.Contains("tray-menu-item"))
        {
            menuItem.Classes.Add("tray-menu-item");
        }

        if (nativeItem.Icon is not null) return;

        if (GetUseBrandLogo(nativeItem))
        {
            menuItem.Icon = new BrandLogoIcon
            {
                Width = 16,
                Height = 16,
                UseBoldSmallVariant = true,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            return;
        }

        var glyph = GetGlyph(nativeItem);
        if (string.IsNullOrEmpty(glyph)) return;

        menuItem.Icon = new TextBlock
        {
            Text = glyph,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = 14,
            Width = 15,
            Height = 15,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }
}
