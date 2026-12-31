using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Controls;
using InkGlide.Platforms.Windows;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 设置中心通用 Fluent 控件构建库与明暗双主题画刷解析。
/// </summary>
public sealed partial class SettingsWindow
{
    private ThemeVariant ResolveEffectiveThemeVariant()
    {
        if (ActualThemeVariant != ThemeVariant.Default)
        {
            return ActualThemeVariant;
        }

        if (App.CurrentApp.ActualThemeVariant != ThemeVariant.Default)
        {
            return App.CurrentApp.ActualThemeVariant;
        }

        return ThemeVariant.Light;
    }

    private IBrush ResolveBrush(string resourceKey, string lightFallbackHex, string? darkFallbackHex = null)
    {
        var theme = ResolveEffectiveThemeVariant();
        if (Resources.TryGetResource(resourceKey, theme, out var ownObj) && ownObj is IBrush ownBrush)
        {
            return ownBrush;
        }

        if (App.CurrentApp.TryFindResource(resourceKey, theme, out var obj) && obj is IBrush brush)
        {
            return brush;
        }

        var fallback = theme == ThemeVariant.Dark ? (darkFallbackHex ?? lightFallbackHex) : lightFallbackHex;
        return new SolidColorBrush(Color.Parse(fallback));
    }

    private IBrush ResolvePrimaryTextBrush() =>
        ResolveBrush("TextFillColorPrimaryBrush", "#FF18181B", "#FFFFFFFF");

    private IBrush ResolveSecondaryTextBrush() =>
        ResolveBrush("TextFillColorSecondaryBrush", "#FF5F6368", "#C5FFFFFF");

    private IBrush ResolveAccentBrush() =>
        ResolveBrush("AccentFillColorDefaultBrush", "#FF0078D4", "#FF60CDFF");

    private IBrush ResolveAccentTextBrush() =>
        ResolveBrush("AccentTextFillColorPrimaryBrush", "#FF0067C0", "#FF60CDFF");

    private IBrush ResolveContentCanvasBrush() =>
        new SolidColorBrush(IsDarkTheme ? Color.Parse("#FF202020") : Color.Parse("#FFF3F3F3"));

    private IBrush ResolveCardBackgroundBrush() =>
        new SolidColorBrush(IsDarkTheme ? Color.Parse("#FF2B2B2B") : Color.Parse("#FFFFFFFF"));

    private IBrush ResolveCardStrokeBrush() =>
        new SolidColorBrush(IsDarkTheme ? Color.Parse("#14FFFFFF") : Color.Parse("#12000000"));

    private IBrush ResolveSubtleSurfaceBrush() =>
        new SolidColorBrush(IsDarkTheme ? Color.Parse("#FF333333") : Color.Parse("#FFF6F6F6"));

    private BoxShadows ResolveCardElevationShadow() =>
        IsDarkTheme
            ? BoxShadows.Parse("0 2 8 0 #20000000")
            : BoxShadows.Parse("0 1 4 0 #0B000000");

    private IBrush ResolveDialTrackBrush() =>
        new SolidColorBrush(IsDarkTheme ? Color.Parse("#26FFFFFF") : Color.Parse("#1F000000"));

    private IBrush ResolveHealthAccentBrush(int loadPercent)
    {
        if (loadPercent >= 80)
        {
            return new SolidColorBrush(IsDarkTheme ? Color.Parse("#FFF87171") : Color.Parse("#FFDC2626"));
        }

        if (loadPercent >= 55)
        {
            return new SolidColorBrush(IsDarkTheme ? Color.Parse("#FFFBBF24") : Color.Parse("#FFD97706"));
        }

        return new SolidColorBrush(IsDarkTheme ? Color.Parse("#FF34D399") : Color.Parse("#FF0F9D58"));
    }

    private static TextBlock CreateIconText(string glyph, double size = 16, IBrush? foreground = null)
    {
        var tb = new TextBlock
        {
            Text = glyph,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (foreground is not null)
        {
            tb.Foreground = foreground;
        }
        return tb;
    }

    private static StackPanel CreateIconLabel(string glyph, string text, double iconSize = 14) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 7,
        VerticalAlignment = VerticalAlignment.Center,
        Children =
        {
            CreateIconText(glyph, iconSize),
            new TextBlock
            {
                Text = text,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center
            }
        }
    };

    private Border CreateStatusPill(string text, Color accentColor, bool showDot = true)
    {
        var bgAlpha = IsDarkTheme ? (byte)0x30 : (byte)0x1E;
        var fgColor = IsDarkTheme
            ? Color.FromArgb(0xFF,
                (byte)Math.Min(255, accentColor.R + 55),
                (byte)Math.Min(255, accentColor.G + 55),
                (byte)Math.Min(255, accentColor.B + 55))
            : Color.FromArgb(0xFF,
                (byte)Math.Max(0, accentColor.R - 20),
                (byte)Math.Max(0, accentColor.G - 20),
                (byte)Math.Max(0, accentColor.B - 20));

        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (showDot)
        {
            content.Children.Add(new Border
            {
                Width = 6.5,
                Height = 6.5,
                CornerRadius = new CornerRadius(3.25),
                Background = new SolidColorBrush(accentColor),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        content.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(fgColor),
            VerticalAlignment = VerticalAlignment.Center
        });

        return new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(9, 3),
            Background = new SolidColorBrush(Color.FromArgb(bgAlpha, accentColor.R, accentColor.G, accentColor.B)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = content
        };
    }

    private StackPanel CreateSectionHeader(string title, string? subtitle = null, bool isFirst = false)
    {
        var stack = new StackPanel
        {
            Spacing = 2,
            Margin = new Thickness(2, isFirst ? 2 : 14, 2, 4)
        };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold
        });
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            stack.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 12,
                Foreground = ResolveSecondaryTextBrush(),
                TextWrapping = TextWrapping.Wrap
            });
        }
        return stack;
    }

    /// <summary>
    /// 整行可点击钻入二级子页的导航卡片。
    /// </summary>
    private FASettingsExpander CreateDrillCard(
        string iconGlyph,
        string title,
        string description,
        Action onClick,
        string? trailingSummary = null)
    {
        var exp = new FASettingsExpander
        {
            Header = title,
            Description = description,
            IconSource = new FAFontIconSource
            {
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                Glyph = iconGlyph
            },
            IsClickEnabled = true
        };

        if (!string.IsNullOrWhiteSpace(trailingSummary))
        {
            exp.Footer = new TextBlock
            {
                Text = trailingSummary,
                FontSize = 12.5,
                Foreground = ResolveSecondaryTextBrush(),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
        }

        exp.Click += (_, _) => onClick();
        return exp;
    }

    private FASettingsExpander CreateRowCard(string iconGlyph, string title, string description, Control rightControl) =>
        new()
        {
            Header = title,
            Description = description,
            IconSource = new FAFontIconSource
            {
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                Glyph = iconGlyph
            },
            Footer = rightControl
        };

    private FASettingsExpander CreateToggleCard(string title, string description, bool initialValue, Action<bool> onChanged, string? iconGlyph = null)
    {
        var toggle = new ToggleSwitch
        {
            IsChecked = initialValue,
            OnContent = "开",
            OffContent = "关",
            VerticalAlignment = VerticalAlignment.Center
        };
        toggle.IsCheckedChanged += (_, _) => onChanged(toggle.IsChecked == true);
        return CreateRowCard(iconGlyph ?? InferSemanticSettingIcon(title), title, description, toggle);
    }

    private FASettingsExpander CreateSelectCard(
        string title,
        string description,
        (string Value, string Label)[] options,
        string currentValue,
        Action<string> onChanged,
        string? iconGlyph = null)
    {
        var combo = new ComboBox { MinWidth = 224, VerticalAlignment = VerticalAlignment.Center };
        var selectedIdx = 0;
        for (var i = 0; i < options.Length; i++)
        {
            combo.Items.Add(new ComboBoxItem { Content = options[i].Label, Tag = options[i].Value });
            if (string.Equals(options[i].Value, currentValue, StringComparison.OrdinalIgnoreCase))
            {
                selectedIdx = i;
            }
        }

        combo.SelectedIndex = selectedIdx;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: string value })
            {
                onChanged(value);
            }
        };
        return CreateRowCard(iconGlyph ?? InferSemanticSettingIcon(title), title, description, combo);
    }

    private FASettingsExpander CreateSliderCard(
        string title,
        string description,
        double min,
        double max,
        double step,
        double current,
        string format,
        Action<double> onChanged,
        string? iconGlyph = null)
    {
        var readout = new TextBlock
        {
            Text = current.ToString(format, CultureInfo.InvariantCulture),
            MinWidth = 58,
            FontSize = 12.5,
            FontWeight = FontWeight.Medium,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            TickFrequency = step,
            IsSnapToTickEnabled = true,
            Value = Math.Clamp(current, min, max),
            Width = 168,
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property != Slider.ValueProperty) return;
            readout.Text = slider.Value.ToString(format, CultureInfo.InvariantCulture);
            onChanged(slider.Value);
        };

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(slider);
        right.Children.Add(readout);
        return CreateRowCard(iconGlyph ?? InferSemanticSettingIcon(title), title, description, right);
    }

    private FASettingsExpander CreateTextCard(string title, string description, string current, Action<string> onCommit, string? iconGlyph = null)
    {
        var box = new TextBox { Text = current, Width = 186, VerticalAlignment = VerticalAlignment.Center };
        box.LostFocus += (_, _) => onCommit(box.Text ?? string.Empty);
        return CreateRowCard(iconGlyph ?? InferSemanticSettingIcon(title), title, description, box);
    }

    private FASettingsExpander CreateActionCard(string title, string description, Control rightControl, string? iconGlyph = null) =>
        CreateRowCard(iconGlyph ?? InferSemanticSettingIcon(title), title, description, rightControl);

    private FASettingsExpanderItem CreateToggleSubItem(string iconGlyph, string title, string description, bool initialValue, Action<bool> onChanged)
    {
        var toggle = new ToggleSwitch
        {
            IsChecked = initialValue,
            OnContent = "开",
            OffContent = "关",
            VerticalAlignment = VerticalAlignment.Center
        };
        toggle.IsCheckedChanged += (_, _) => onChanged(toggle.IsChecked == true);
        return new FASettingsExpanderItem
        {
            Content = title,
            Description = description,
            IconSource = new FAFontIconSource
            {
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                Glyph = iconGlyph
            },
            Footer = toggle
        };
    }

    private FASettingsExpanderItem CreateSliderSubItem(
        string iconGlyph,
        string title,
        string description,
        double min,
        double max,
        double step,
        double current,
        string format,
        Action<double> onChanged)
    {
        var readout = new TextBlock
        {
            Text = current.ToString(format, CultureInfo.InvariantCulture),
            MinWidth = 58,
            FontSize = 12.5,
            FontWeight = FontWeight.Medium,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            TickFrequency = step,
            IsSnapToTickEnabled = true,
            Value = Math.Clamp(current, min, max),
            Width = 156,
            VerticalAlignment = VerticalAlignment.Center
        };
        slider.PropertyChanged += (_, args) =>
        {
            if (args.Property != Slider.ValueProperty) return;
            readout.Text = slider.Value.ToString(format, CultureInfo.InvariantCulture);
            onChanged(slider.Value);
        };

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(slider);
        right.Children.Add(readout);

        return new FASettingsExpanderItem
        {
            Content = title,
            Description = description,
            IconSource = new FAFontIconSource
            {
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                Glyph = iconGlyph
            },
            Footer = right
        };
    }

    private FASettingsExpander CreateShortcutActionCard(string shortcutName, string args, string description)
    {
        var exists = Win32WindowHelper.DesktopShortcutExists(shortcutName);
        var btn = new Button
        {
            Content = exists ? "移除快捷方式" : "创建快捷方式",
            Padding = new Thickness(12, 6),
            CornerRadius = new CornerRadius(6)
        };
        btn.Click += (_, _) =>
        {
            try
            {
                var next = !Win32WindowHelper.DesktopShortcutExists(shortcutName);
                Win32WindowHelper.SetDesktopShortcut(shortcutName, next, App.CurrentApp.Paths.ExecutablePath, args, description);
                btn.Content = next ? "移除快捷方式" : "创建快捷方式";
            }
            catch
            {
                // 桌面写入受限时忽略。
            }
        };
        return CreateRowCard(FluentIcons.AppFolderRegular, shortcutName, description, btn);
    }

    private static string InferSemanticSettingIcon(string title)
    {
        if (title.Contains("语言", StringComparison.Ordinal)) return FluentIcons.LocalLanguageRegular;
        if (title.Contains("更新", StringComparison.Ordinal)) return FluentIcons.ArrowSyncRegular;
        if (title.Contains("口令", StringComparison.Ordinal) || title.Contains("密码", StringComparison.Ordinal) || title.Contains("验证", StringComparison.Ordinal) || title.Contains("保护", StringComparison.Ordinal) || title.Contains("安全", StringComparison.Ordinal)) return FluentIcons.ShieldLockRegular;
        if (title.Contains("快捷方式", StringComparison.Ordinal) || title.Contains("InkGlide", StringComparison.Ordinal)) return FluentIcons.AppFolderRegular;
        if (title.Contains("快捷键", StringComparison.Ordinal) || title.Contains("热键", StringComparison.Ordinal) || title.Contains("截屏", StringComparison.Ordinal)) return FluentIcons.KeyboardRegular;
        if (title.Contains("悬浮球", StringComparison.Ordinal) || title.Contains("外圈", StringComparison.Ordinal) || title.Contains("主栏", StringComparison.Ordinal)) return FluentIcons.TargetRegular;
        if (title.Contains("主题", StringComparison.Ordinal) || title.Contains("浅色", StringComparison.Ordinal) || title.Contains("材质", StringComparison.Ordinal) || title.Contains("底板", StringComparison.Ordinal) || title.Contains("动画", StringComparison.Ordinal)) return FluentIcons.ColorRegular;
        if (title.Contains("画笔", StringComparison.Ordinal) || title.Contains("笔迹", StringComparison.Ordinal) || title.Contains("书写", StringComparison.Ordinal) || title.Contains("断触", StringComparison.Ordinal) || title.Contains("荧光笔", StringComparison.Ordinal)) return FluentIcons.PenRegular;
        if (title.Contains("橡皮", StringComparison.Ordinal) || title.Contains("手掌", StringComparison.Ordinal) || title.Contains("擦", StringComparison.Ordinal)) return FluentIcons.EraserRegular;
        if (title.Contains("图形", StringComparison.Ordinal) || title.Contains("矫正", StringComparison.Ordinal) || title.Contains("撤销", StringComparison.Ordinal)) return FluentIcons.ShapesRegular;
        if (title.Contains("白板", StringComparison.Ordinal) || title.Contains("底纹", StringComparison.Ordinal) || title.Contains("清屏", StringComparison.Ordinal)) return FluentIcons.WhiteboardRegular;
        if (title.Contains("采集", StringComparison.Ordinal) || title.Contains("分辨率", StringComparison.Ordinal) || title.Contains("展台", StringComparison.Ordinal) || title.Contains("拍照", StringComparison.Ordinal) || title.Contains("扫描", StringComparison.Ordinal)) return FluentIcons.CameraRegular;
        if (title.Contains("PPT", StringComparison.OrdinalIgnoreCase) || title.Contains("放映", StringComparison.Ordinal) || title.Contains("翻页", StringComparison.Ordinal) || title.Contains("课件", StringComparison.Ordinal)) return FluentIcons.SlideTextRegular;
        if (title.Contains("点名", StringComparison.Ordinal) || title.Contains("名册", StringComparison.Ordinal) || title.Contains("抽选", StringComparison.Ordinal) || title.Contains("闪抽", StringComparison.Ordinal) || title.Contains("头像", StringComparison.Ordinal)) return FluentIcons.PeopleRegular;
        if (title.Contains("语音", StringComparison.Ordinal) || title.Contains("播报", StringComparison.Ordinal) || title.Contains("音效", StringComparison.Ordinal) || title.Contains("响铃", StringComparison.Ordinal)) return FluentIcons.Speaker2Regular;
        if (title.Contains("计时", StringComparison.Ordinal) || title.Contains("校时", StringComparison.Ordinal) || title.Contains("秒表", StringComparison.Ordinal) || title.Contains("时间", StringComparison.Ordinal)) return FluentIcons.TimerRegular;
        if (title.Contains("帧率", StringComparison.Ordinal) || title.Contains("渲染", StringComparison.Ordinal) || title.Contains("显存", StringComparison.Ordinal)) return FluentIcons.GaugeRegular;
        if (title.Contains("日志", StringComparison.Ordinal) || title.Contains("备份", StringComparison.Ordinal) || title.Contains("保存", StringComparison.Ordinal) || title.Contains("导出", StringComparison.Ordinal) || title.Contains("历史", StringComparison.Ordinal)) return FluentIcons.DocumentRegular;
        if (title.Contains("ClassFabric", StringComparison.OrdinalIgnoreCase) || title.Contains("协同", StringComparison.Ordinal) || title.Contains("课表", StringComparison.Ordinal) || title.Contains("层叠", StringComparison.Ordinal)) return FluentIcons.PlugConnectedRegular;
        if (title.Contains("冲突", StringComparison.Ordinal) || title.Contains("置顶", StringComparison.Ordinal) || title.Contains("校验", StringComparison.Ordinal) || title.Contains("编排", StringComparison.Ordinal)) return FluentIcons.ShieldCheckmarkRegular;
        return FluentIcons.OptionsRegular;
    }

    private static T SetCol<T>(T control, int col) where T : Control
    {
        Grid.SetColumn(control, col);
        return control;
    }

    private static T SetRow<T>(T control, int row) where T : Control
    {
        Grid.SetRow(control, row);
        return control;
    }
}
