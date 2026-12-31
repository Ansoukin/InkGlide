namespace InkGlide.Desktop.Controls;

public enum FluentTrayMenuItemKind
{
    Action,
    Toggle,
    Radio,
    SubMenu,
    Separator,
    BrandHeader
}

/// <summary>
/// 自绘亚克力级联托盘菜单的数据模型。
/// </summary>
public sealed class FluentTrayMenuItem
{
    public required FluentTrayMenuItemKind Kind { get; init; }
    public string Text { get; init; } = string.Empty;
    public string? SecondaryText { get; init; }
    public string? IconGlyph { get; init; }
    public bool IsChecked { get; init; }
    public bool IsEnabled { get; init; } = true;
    public bool IsDanger { get; init; }
    public Action? OnClick { get; init; }
    public IReadOnlyList<FluentTrayMenuItem>? Children { get; init; }

    public static FluentTrayMenuItem BrandHeader(string text, string? secondaryText, Action? onClick) => new()
    {
        Kind = FluentTrayMenuItemKind.BrandHeader,
        Text = text,
        SecondaryText = secondaryText,
        OnClick = onClick
    };

    public static FluentTrayMenuItem Action(string text, string? iconGlyph, Action onClick, bool isEnabled = true, bool isDanger = false) => new()
    {
        Kind = FluentTrayMenuItemKind.Action,
        Text = text,
        IconGlyph = iconGlyph,
        IsEnabled = isEnabled,
        IsDanger = isDanger,
        OnClick = onClick
    };

    public static FluentTrayMenuItem Toggle(string text, bool isChecked, Action onClick, bool isEnabled = true) => new()
    {
        Kind = FluentTrayMenuItemKind.Toggle,
        Text = text,
        IsChecked = isChecked,
        IsEnabled = isEnabled,
        OnClick = onClick
    };

    public static FluentTrayMenuItem Radio(string text, bool isChecked, Action onClick, bool isEnabled = true) => new()
    {
        Kind = FluentTrayMenuItemKind.Radio,
        Text = text,
        IsChecked = isChecked,
        IsEnabled = isEnabled,
        OnClick = onClick
    };

    public static FluentTrayMenuItem SubMenu(string text, string? iconGlyph, IReadOnlyList<FluentTrayMenuItem> children, bool isEnabled = true) => new()
    {
        Kind = FluentTrayMenuItemKind.SubMenu,
        Text = text,
        IconGlyph = iconGlyph,
        IsEnabled = isEnabled,
        Children = children
    };

    public static FluentTrayMenuItem Separator() => new()
    {
        Kind = FluentTrayMenuItemKind.Separator
    };
}
