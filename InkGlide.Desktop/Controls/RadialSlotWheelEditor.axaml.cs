using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.Suite.Ui;
using InkGlide.Core.Models;
using InkGlide.Desktop.Settings;

namespace InkGlide.Desktop.Controls;

/// <summary>
/// 左右分栏所见即所得环形悬浮球槽位编辑器：
/// 左侧实时渲染 6–8 等分扇区环形轮盘并高亮当前选中扇区，
/// 右侧呈现 3 列大触控功能砖块库，点击即完成替换或与已存在槽位智能互换并即时派发变更。
/// </summary>
public sealed partial class RadialSlotWheelEditor : UserControl
{
    private List<string> _slots = [.. InkGlideSettings.DefaultRadialSlots];
    private int _selectedSlotIndex;
    private bool _suppressCountEvent = true;

    public event Action<IReadOnlyList<string>>? SlotsChanged;

    public RadialSlotWheelEditor()
    {
        InitializeComponent();
        _suppressCountEvent = false;
        RebuildEditorVisuals();
    }

    public void LoadSlots(IReadOnlyList<string>? slots)
    {
        if (slots is { Count: >= 6 and <= 8 })
        {
            _slots = [.. slots];
        }
        else
        {
            _slots = [.. InkGlideSettings.DefaultRadialSlots];
        }

        _selectedSlotIndex = Math.Clamp(_selectedSlotIndex, 0, _slots.Count - 1);
        _suppressCountEvent = true;
        SlotCountCombo.SelectedIndex = _slots.Count - 6;
        _suppressCountEvent = false;
        RebuildEditorVisuals();
    }

    private void OnSlotCountChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressCountEvent || SlotCountCombo.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !int.TryParse(tag, out var targetCount))
        {
            return;
        }

        targetCount = Math.Clamp(targetCount, 6, 8);
        if (_slots.Count == targetCount)
        {
            return;
        }

        if (_slots.Count > targetCount)
        {
            _slots = _slots.Take(targetCount).ToList();
        }
        else
        {
            foreach (var tool in SettingsNavigationCatalog.RadialTools)
            {
                if (_slots.Count >= targetCount)
                {
                    break;
                }

                if (!_slots.Contains(tool.ToolId, StringComparer.OrdinalIgnoreCase))
                {
                    _slots.Add(tool.ToolId);
                }
            }
        }

        _selectedSlotIndex = Math.Clamp(_selectedSlotIndex, 0, _slots.Count - 1);
        RebuildEditorVisuals();
        SlotsChanged?.Invoke(_slots.ToArray());
    }

    private void OnResetDefaultsClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _slots = [.. InkGlideSettings.DefaultRadialSlots];
        _selectedSlotIndex = 0;
        _suppressCountEvent = true;
        SlotCountCombo.SelectedIndex = _slots.Count - 6;
        _suppressCountEvent = false;
        RebuildEditorVisuals();
        SlotsChanged?.Invoke(_slots.ToArray());
    }

    private void AssignToolToSelectedSlot(string toolId)
    {
        if (_selectedSlotIndex < 0 || _selectedSlotIndex >= _slots.Count)
        {
            return;
        }

        var existingIdx = _slots.FindIndex(s => string.Equals(s, toolId, StringComparison.OrdinalIgnoreCase));
        if (existingIdx == _selectedSlotIndex)
        {
            return;
        }

        if (existingIdx >= 0)
        {
            // 若该功能已在轮盘中，自动与当前选中扇区互换位置，避免重复占槽。
            (_slots[_selectedSlotIndex], _slots[existingIdx]) = (_slots[existingIdx], _slots[_selectedSlotIndex]);
        }
        else
        {
            _slots[_selectedSlotIndex] = toolId;
        }

        RebuildEditorVisuals();
        SlotsChanged?.Invoke(_slots.ToArray());
    }

    private void RebuildEditorVisuals()
    {
        RenderWheel();
        RenderToolPalette();

        var selectedTool = SettingsNavigationCatalog.GetRadialTool(_slots[_selectedSlotIndex]);
        SelectedSlotBadge.Text = $"当前选中：第 {_selectedSlotIndex + 1} 槽 · {selectedTool.Label}";
    }

    private void RenderWheel()
    {
        WheelCanvas.Children.Clear();
        const double cx = 116;
        const double cy = 116;
        const double outerR = 106;
        const double innerR = 46;
        const double labelR = 76;

        var count = _slots.Count;
        var stepDeg = 360.0 / count;
        var accentBrush = App.CurrentApp.TryFindResource("SystemAccentColor", ActualThemeVariant, out var accentObj) && accentObj is Color accentColor
            ? new SolidColorBrush(accentColor)
            : new SolidColorBrush(Color.Parse("#FF1E6F7E"));
        var baseSectorBrush = new SolidColorBrush(Color.Parse("#FF2B5B67"));
        var hoverBorderBrush = new SolidColorBrush(Color.Parse("#FFFFFFFF"));

        for (var i = 0; i < count; i++)
        {
            var slotIndex = i;
            var startDeg = -90.0 - stepDeg / 2.0 + i * stepDeg;
            var endDeg = startDeg + stepDeg;
            var isSelected = i == _selectedSlotIndex;
            var tool = SettingsNavigationCatalog.GetRadialTool(_slots[i]);

            var geometry = BuildAnnularSectorGeometry(cx, cy, innerR, outerR, startDeg + 1.2, endDeg - 1.2);
            var sectorPath = new Avalonia.Controls.Shapes.Path
            {
                Data = geometry,
                Fill = isSelected ? accentBrush : baseSectorBrush,
                Stroke = hoverBorderBrush,
                StrokeThickness = isSelected ? 2.4 : 1.0,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            ToolTip.SetTip(sectorPath, $"第 {i + 1} 槽：{tool.Label}（点击选中）");
            sectorPath.PointerPressed += (_, _) =>
            {
                _selectedSlotIndex = slotIndex;
                RebuildEditorVisuals();
            };
            WheelCanvas.Children.Add(sectorPath);

            var midRad = (startDeg + endDeg) * 0.5 * Math.PI / 180.0;
            var lx = cx + labelR * Math.Cos(midRad);
            var ly = cy + labelR * Math.Sin(midRad);

            var labelStack = new StackPanel
            {
                Spacing = 1,
                Width = 44,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            labelStack.Children.Add(new TextBlock
            {
                Text = tool.IconGlyph,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 16,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            labelStack.Children.Add(new TextBlock
            {
                Text = tool.ShortLabel,
                FontSize = 10,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            });

            Canvas.SetLeft(labelStack, lx - 22);
            Canvas.SetTop(labelStack, ly - 16);
            WheelCanvas.Children.Add(labelStack);
        }

        // 中心球心装饰圆
        var centerBadge = new Border
        {
            Width = innerR * 2 - 8,
            Height = innerR * 2 - 8,
            CornerRadius = new CornerRadius(innerR),
            Background = new SolidColorBrush(Color.Parse("#FF1F2429")),
            BorderBrush = new SolidColorBrush(Color.Parse("#55FFFFFF")),
            BorderThickness = new Thickness(1.5),
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Spacing = 2,
                Children =
                {
                    new TextBlock
                    {
                        Text = $"{count} 槽",
                        FontSize = 13,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    new TextBlock
                    {
                        Text = "悬浮球",
                        FontSize = 10,
                        Opacity = 0.72,
                        Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                }
            }
        };
        Canvas.SetLeft(centerBadge, cx - (innerR - 4));
        Canvas.SetTop(centerBadge, cy - (innerR - 4));
        WheelCanvas.Children.Add(centerBadge);
    }

    private void RenderToolPalette()
    {
        ToolPaletteGrid.Children.Clear();
        var accentBrush = App.CurrentApp.TryFindResource("SystemAccentColor", ActualThemeVariant, out var accentObj) && accentObj is Color accentColor
            ? new SolidColorBrush(accentColor)
            : new SolidColorBrush(Color.Parse("#FF1E6F7E"));

        foreach (var tool in SettingsNavigationCatalog.RadialTools)
        {
            var slotPos = _slots.FindIndex(s => string.Equals(s, tool.ToolId, StringComparison.OrdinalIgnoreCase));
            var isSelectedSlotTool = slotPos == _selectedSlotIndex;
            var isAssigned = slotPos >= 0;

            var tileButton = new Button
            {
                Margin = new Thickness(4),
                Padding = new Thickness(8, 10),
                MinHeight = 68,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(isSelectedSlotTool ? 2 : 1),
                BorderBrush = isSelectedSlotTool
                    ? accentBrush
                    : (isAssigned ? new SolidColorBrush(Color.Parse("#881E6F7E")) : null)
            };

            var content = new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            content.Children.Add(new TextBlock
            {
                Text = tool.IconGlyph,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 19,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            content.Children.Add(new TextBlock
            {
                Text = isAssigned ? $"{tool.Label} · #{slotPos + 1}" : tool.Label,
                FontSize = 11.5,
                FontWeight = isAssigned ? FontWeight.SemiBold : FontWeight.Normal,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center
            });

            tileButton.Content = content;
            ToolTip.SetTip(tileButton, isAssigned
                ? $"{tool.Description}（当前在第 {slotPos + 1} 槽，点击与第 {_selectedSlotIndex + 1} 槽互换）"
                : $"{tool.Description}（点击放入第 {_selectedSlotIndex + 1} 槽）");

            var capturedId = tool.ToolId;
            tileButton.Click += (_, _) => AssignToolToSelectedSlot(capturedId);
            ToolPaletteGrid.Children.Add(tileButton);
        }
    }

    private static StreamGeometry BuildAnnularSectorGeometry(
        double cx,
        double cy,
        double innerR,
        double outerR,
        double startDeg,
        double endDeg)
    {
        var startRad = startDeg * Math.PI / 180.0;
        var endRad = endDeg * Math.PI / 180.0;
        var isLargeArc = (endDeg - startDeg) > 180.0;

        var p1 = new Point(cx + outerR * Math.Cos(startRad), cy + outerR * Math.Sin(startRad));
        var p2 = new Point(cx + outerR * Math.Cos(endRad), cy + outerR * Math.Sin(endRad));
        var p3 = new Point(cx + innerR * Math.Cos(endRad), cy + innerR * Math.Sin(endRad));
        var p4 = new Point(cx + innerR * Math.Cos(startRad), cy + innerR * Math.Sin(startRad));

        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();
        ctx.BeginFigure(p1, isFilled: true);
        ctx.ArcTo(p2, new Size(outerR, outerR), 0, isLargeArc, SweepDirection.Clockwise);
        ctx.LineTo(p3);
        ctx.ArcTo(p4, new Size(innerR, innerR), 0, isLargeArc, SweepDirection.CounterClockwise);
        ctx.EndFigure(isClosed: true);
        return geometry;
    }
}
