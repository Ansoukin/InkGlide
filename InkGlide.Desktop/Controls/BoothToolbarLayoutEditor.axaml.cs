using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;

namespace InkGlide.Desktop.Controls;

/// <summary>
/// 视频展台底栏三区组件编排器：
/// 支持左/中/右三个胶囊区域独立编排，提供横向滚轮翻阅、点击积木原地滑出移位与删除操作、
/// 以及托管拖拽排序与 65% 半透明实景预览。
/// </summary>
public sealed partial class BoothToolbarLayoutEditor : UserControl
{
    private enum BoothZoneKind
    {
        Left = 0,
        Center = 1,
        Right = 2
    }

    private sealed class AddedChipRecord
    {
        public required int Index { get; init; }
        public required string ComponentId { get; init; }
        public required Border RootBorder { get; init; }
        public required Border ActionsClipHost { get; init; }
        public required StackPanel ActionsPanel { get; init; }
        public required TranslateTransform ActionsSlide { get; init; }
    }

    private readonly Action<List<string>, List<string>, List<string>> _onCommitZones;
    private List<string> _leftItems = [];
    private List<string> _centerItems = [];
    private List<string> _rightItems = [];
    private BoothZoneKind _activeZone = BoothZoneKind.Center;
    private int _selectedAddedIndex = -1;
    private readonly List<AddedChipRecord> _addedChipRecords = [];

    // 托管拖拽状态
    private bool _pointerDownCandidate;
    private bool _isDragging;
    private bool _dragFromAdded;
    private int _dragSourceIndex = -1;
    private string _dragComponentId = "";
    private Point _pointerDownPosInRoot;
    private Point _dragGrabOffset;
    private Control? _dragSourceVisual;
    private int _currentInsertIndex = -1;

    private static readonly TimeSpan ActionSlideDuration = TimeSpan.FromMilliseconds(220);
    private static readonly CubicEaseOut ActionSlideEasing = new();
    private const double DragStartThresholdPx = 5.0;

    public BoothToolbarLayoutEditor()
        : this(
            [.. BoothToolbarCatalog.DefaultLeftItems],
            [.. BoothToolbarCatalog.DefaultCenterItems],
            [.. BoothToolbarCatalog.DefaultRightItems],
            (_, _, _) => { })
    {
    }

    public BoothToolbarLayoutEditor(
        IEnumerable<string> leftItems,
        IEnumerable<string> centerItems,
        IEnumerable<string> rightItems,
        Action<List<string>, List<string>, List<string>> onCommitZones)
    {
        InitializeComponent();
        _onCommitZones = onCommitZones;
        _leftItems = BoothToolbarCatalog.NormalizeZone(leftItems, BoothToolbarCatalog.DefaultLeftItems, allowEmpty: true);
        _centerItems = BoothToolbarCatalog.NormalizeZone(centerItems, BoothToolbarCatalog.DefaultCenterItems, allowEmpty: false);
        _rightItems = BoothToolbarCatalog.NormalizeZone(rightItems, BoothToolbarCatalog.DefaultRightItems, allowEmpty: true);

        LineGripIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        LineGripIcon.Text = FluentIcons.ReOrderDotsVerticalRegular;
        ResetIconText.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        ResetIconText.Text = FluentIcons.ArrowResetRegular;
        ScrollLeftBtn.Content = CreateIconText(FluentIcons.ChevronLeftRegular, 15);
        ScrollRightBtn.Content = CreateIconText(FluentIcons.ChevronRightRegular, 15);

        AddedStripScroll.ScrollChanged += (_, _) => UpdateScrollArrowsVisibility();
        AddedStripScroll.SizeChanged += (_, _) => UpdateScrollArrowsVisibility();
        AddedStripScroll.AddHandler(PointerWheelChangedEvent, OnAddedStripWheelChanged, RoutingStrategies.Tunnel);

        EditorRootGrid.PointerMoved += OnEditorPointerMoved;
        EditorRootGrid.PointerReleased += OnEditorPointerReleased;
        EditorRootGrid.PointerCaptureLost += OnEditorPointerCaptureLost;
        EditorRootGrid.PointerPressed += (_, e) =>
        {
            if (e.Handled || _selectedAddedIndex < 0) return;
            _selectedAddedIndex = -1;
            ApplyAddedSelectionStates(animate: true);
        };

        AttachedToVisualTree += (_, _) => RebuildAll();
        ActualThemeVariantChanged += (_, _) => RebuildAll();
        RebuildAll();
    }

    private List<string> ActiveZoneList => _activeZone switch
    {
        BoothZoneKind.Left => _leftItems,
        BoothZoneKind.Right => _rightItems,
        _ => _centerItems
    };

    private string ActiveZoneDisplayName => _activeZone switch
    {
        BoothZoneKind.Left => "左侧区",
        BoothZoneKind.Right => "右侧区",
        _ => "中间区"
    };

    private bool IsDarkTheme()
    {
        var variant = Application.Current?.ActualThemeVariant ?? ActualThemeVariant;
        return variant == ThemeVariant.Dark;
    }

    private SolidColorBrush PrimaryBrush() => new(IsDarkTheme() ? Color.Parse("#FFF4F4F5") : Color.Parse("#FF18181B"));
    private SolidColorBrush MutedBrush() => new(IsDarkTheme() ? Color.Parse("#FFA1A1AA") : Color.Parse("#FF52525B"));
    private SolidColorBrush SelectedChipFill() => new(IsDarkTheme() ? Color.Parse("#FF2B2F36") : Color.Parse("#FFEFF6FF"));
    private SolidColorBrush HoverChipFill() => new(IsDarkTheme() ? Color.Parse("#1FFFFFFF") : Color.Parse("#10000000"));
    private SolidColorBrush SelectedChipStroke() => new(IsDarkTheme() ? Color.Parse("#FF3F4652") : Color.Parse("#FF93C5FD"));

    private void RebuildAll()
    {
        RebuildZoneTabs();
        RebuildAddedChips();
        RebuildLibrarySections();
    }

    private void RebuildZoneTabs()
    {
        ZoneTabsHost.Children.Clear();
        var zones = new[]
        {
            (BoothZoneKind.Left, $"左侧区 ({CountNonSeparators(_leftItems)})"),
            (BoothZoneKind.Center, $"中间区 ({CountNonSeparators(_centerItems)})"),
            (BoothZoneKind.Right, $"右侧区 ({CountNonSeparators(_rightItems)})")
        };

        foreach (var (zone, label) in zones)
        {
            var isSelected = zone == _activeZone;
            var btn = new Button
            {
                Content = new TextBlock
                {
                    Text = label,
                    FontSize = 12.5,
                    FontWeight = isSelected ? FontWeight.SemiBold : FontWeight.Normal
                },
                Padding = new Thickness(12, 6),
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1)
            };

            if (isSelected)
            {
                btn.Classes.Add("accent");
            }
            else
            {
                btn.Background = Brushes.Transparent;
                btn.BorderBrush = new SolidColorBrush(IsDarkTheme() ? Color.Parse("#30FFFFFF") : Color.Parse("#22000000"));
            }

            btn.Click += (_, _) =>
            {
                if (_activeZone == zone) return;
                _activeZone = zone;
                _selectedAddedIndex = -1;
                RebuildAll();
            };
            ZoneTabsHost.Children.Add(btn);
        }
    }

    private void RebuildAddedChips()
    {
        AddedChipsPanel.Children.Clear();
        _addedChipRecords.Clear();

        var list = ActiveZoneList;
        var primaryBrush = PrimaryBrush();
        var mutedBrush = MutedBrush();
        var redBrush = new SolidColorBrush(Color.Parse("#FFDC2626"));

        if (list.Count == 0)
        {
            AddedChipsPanel.Children.Add(new TextBlock
            {
                Text = $"{ActiveZoneDisplayName}当前为空，可从下方展台组件库拖入或点击添加",
                FontSize = 12.5,
                Foreground = mutedBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0)
            });
        }

        for (var i = 0; i < list.Count; i++)
        {
            var idx = i;
            var id = list[i];
            var desc = BoothToolbarCatalog.Find(id);
            if (desc is null) continue;

            var isSeparator = string.Equals(id, BoothToolbarCatalog.SeparatorId, StringComparison.OrdinalIgnoreCase);
            var isRed = desc.IsRedEmphasis;
            var fg = isRed ? redBrush : isSeparator ? mutedBrush : primaryBrush;

            var accentBar = new Border
            {
                Name = "SelectedAccentBar",
                Width = 3,
                Height = 16,
                CornerRadius = new CornerRadius(1.5),
                Background = new SolidColorBrush(Color.Parse("#FF2563EB")),
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = false
            };

            var iconBlock = CreateIconText(GetBoothComponentIcon(id), 14, fg);
            var nameBlock = new TextBlock
            {
                Text = desc.Name,
                FontSize = 12.5,
                Foreground = fg,
                VerticalAlignment = VerticalAlignment.Center
            };

            var canDelete = _activeZone != BoothZoneKind.Center || CountNonSeparators(list) > 1 || isSeparator;
            var actionsSlide = new TranslateTransform { X = -10 };
            var actionsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Margin = new Thickness(6, 0, 0, 0),
                RenderTransform = actionsSlide,
                Children =
                {
                    CreateMiniChipAction(FluentIcons.ArrowLeftRegular, "向左移动一位", idx > 0, primaryBrush, () => MoveItem(idx, idx - 1)),
                    CreateMiniChipAction(FluentIcons.ArrowRightRegular, "向右移动一位", idx < list.Count - 1, primaryBrush, () => MoveItem(idx, idx + 1)),
                    CreateMiniChipAction(FluentIcons.DeleteRegular, "从当前区域移除", canDelete, redBrush, () => RemoveItemAt(idx))
                }
            };

            var actionsClipHost = new Border
            {
                ClipToBounds = true,
                MaxWidth = 0,
                Opacity = 0,
                VerticalAlignment = VerticalAlignment.Center,
                Child = actionsPanel,
                Transitions =
                [
                    new DoubleTransition { Property = Layoutable.MaxWidthProperty, Duration = ActionSlideDuration, Easing = ActionSlideEasing },
                    new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(160), Easing = ActionSlideEasing }
                ]
            };

            var chip = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 6),
                BorderThickness = new Thickness(1),
                BorderBrush = Brushes.Transparent,
                Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { accentBar, iconBlock, nameBlock, actionsClipHost }
                }
            };

            var rec = new AddedChipRecord
            {
                Index = idx,
                ComponentId = id,
                RootBorder = chip,
                ActionsClipHost = actionsClipHost,
                ActionsPanel = actionsPanel,
                ActionsSlide = actionsSlide
            };
            _addedChipRecords.Add(rec);

            chip.PointerEntered += (_, _) =>
            {
                if (_isDragging || _selectedAddedIndex == idx) return;
                chip.Background = HoverChipFill();
            };
            chip.PointerExited += (_, _) =>
            {
                if (_isDragging || _selectedAddedIndex == idx) return;
                chip.Background = Brushes.Transparent;
            };
            chip.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed) return;
                if (IsPointerInsideInteractiveButton(e.Source as Visual, chip)) return;
                e.Handled = true;
                BeginPointerDragCandidate(e, fromAdded: true, sourceIndex: idx, componentId: id, sourceVisual: chip);
            };

            AddedChipsPanel.Children.Add(chip);
        }

        RightStatusHint.Text = $"{ActiveZoneDisplayName}已摆放 {CountNonSeparators(list)} 项 · 拖拽换序，点击可微调或移除";
        ApplyAddedSelectionStates(animate: false);
        Dispatcher.UIThread.Post(UpdateScrollArrowsVisibility, DispatcherPriority.Render);
    }

    private void ApplyAddedSelectionStates(bool animate)
    {
        foreach (var rec in _addedChipRecords)
        {
            var isSelected = rec.Index == _selectedAddedIndex;
            rec.RootBorder.Background = isSelected ? SelectedChipFill() : Brushes.Transparent;
            rec.RootBorder.BorderBrush = isSelected ? SelectedChipStroke() : Brushes.Transparent;

            if (rec.RootBorder.Child is StackPanel sp && sp.Children.Count > 0 && sp.Children[0] is Border bar)
            {
                bar.IsVisible = isSelected;
            }

            if (!animate)
            {
                var saved = rec.ActionsClipHost.Transitions;
                rec.ActionsClipHost.Transitions = null;
                rec.ActionsClipHost.MaxWidth = isSelected ? 104 : 0;
                rec.ActionsClipHost.Opacity = isSelected ? 1 : 0;
                rec.ActionsSlide.X = isSelected ? 0 : -10;
                rec.ActionsClipHost.Transitions = saved;
            }
            else
            {
                rec.ActionsClipHost.MaxWidth = isSelected ? 104 : 0;
                rec.ActionsClipHost.Opacity = isSelected ? 1 : 0;
                rec.ActionsSlide.X = isSelected ? 0 : -10;
            }
        }
    }

    private void RebuildLibrarySections()
    {
        LibrarySectionsHost.Children.Clear();

        var existingInActiveZone = new HashSet<string>(ActiveZoneList, StringComparer.OrdinalIgnoreCase);
        var categories = BoothToolbarCatalog.All.Select(d => d.Category).Distinct().ToList();
        var primaryBrush = PrimaryBrush();
        var mutedBrush = MutedBrush();
        var redBrush = new SolidColorBrush(Color.Parse("#FFDC2626"));

        foreach (var cat in categories)
        {
            var section = new StackPanel { Spacing = 10 };
            section.Children.Add(new TextBlock
            {
                Text = cat,
                FontSize = 13,
                FontWeight = FontWeight.SemiBold,
                Foreground = mutedBrush
            });

            var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var desc in BoothToolbarCatalog.All.Where(d => d.Category == cat))
            {
                var alreadyInZone = !desc.AllowMultiple && existingInActiveZone.Contains(desc.Id);
                var fg = desc.IsRedEmphasis ? redBrush : primaryBrush;

                var titleRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = desc.Name,
                            FontSize = 13.5,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = fg,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    }
                };

                if (alreadyInZone)
                {
                    titleRow.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(5, 1),
                        Background = new SolidColorBrush(Color.Parse("#222563EB")),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = $"已在{ActiveZoneDisplayName}",
                            FontSize = 10.5,
                            Foreground = new SolidColorBrush(Color.Parse("#FF2563EB"))
                        }
                    });
                }

                var cardGrid = new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("28,10,*"),
                    Children =
                    {
                        CreateIconText(GetBoothComponentIcon(desc.Id), 20, fg)
                    }
                };

                var textStack = new StackPanel
                {
                    Spacing = 3,
                    Children =
                    {
                        titleRow,
                        new TextBlock
                        {
                            Text = desc.Description,
                            FontSize = 11.5,
                            Foreground = mutedBrush,
                            TextWrapping = TextWrapping.Wrap,
                            MaxLines = 2
                        }
                    }
                };
                Grid.SetColumn(textStack, 2);
                cardGrid.Children.Add(textStack);

                var card = new Border
                {
                    Width = 248,
                    Padding = new Thickness(12, 10),
                    Margin = new Thickness(0, 0, 12, 10),
                    CornerRadius = new CornerRadius(8),
                    Background = Brushes.Transparent,
                    Opacity = alreadyInZone ? 0.56 : 1.0,
                    Cursor = alreadyInZone ? Cursor.Default : new Cursor(StandardCursorType.Hand),
                    Child = cardGrid
                };

                card.PointerEntered += (_, _) =>
                {
                    if (!_isDragging && !alreadyInZone) card.Background = HoverChipFill();
                };
                card.PointerExited += (_, _) =>
                {
                    if (!_isDragging) card.Background = Brushes.Transparent;
                };
                card.PointerPressed += (_, e) =>
                {
                    if (alreadyInZone || !e.GetCurrentPoint(card).Properties.IsLeftButtonPressed) return;
                    e.Handled = true;
                    BeginPointerDragCandidate(e, fromAdded: false, sourceIndex: -1, componentId: desc.Id, sourceVisual: card);
                };

                wrap.Children.Add(card);
            }

            section.Children.Add(wrap);
            LibrarySectionsHost.Children.Add(section);
        }
    }

    // 托管拖拽与实景预览

    private void BeginPointerDragCandidate(PointerPressedEventArgs e, bool fromAdded, int sourceIndex, string componentId, Control sourceVisual)
    {
        _pointerDownCandidate = true;
        _isDragging = false;
        _dragFromAdded = fromAdded;
        _dragSourceIndex = sourceIndex;
        _dragComponentId = componentId;
        _dragSourceVisual = sourceVisual;
        _pointerDownPosInRoot = e.GetPosition(EditorRootGrid);
        _dragGrabOffset = e.GetPosition(sourceVisual);
        _currentInsertIndex = -1;
        e.Pointer.Capture(EditorRootGrid);
    }

    private void OnEditorPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_pointerDownCandidate) return;
        var posInRoot = e.GetPosition(EditorRootGrid);

        if (!_isDragging)
        {
            var dx = posInRoot.X - _pointerDownPosInRoot.X;
            var dy = posInRoot.Y - _pointerDownPosInRoot.Y;
            if (double.Hypot(dx, dy) < DragStartThresholdPx) return;
            StartActualDrag(posInRoot);
        }

        UpdateDragVisuals(posInRoot);
    }

    private void StartActualDrag(Point posInRoot)
    {
        _isDragging = true;
        _selectedAddedIndex = -1;
        ApplyAddedSelectionStates(animate: false);

        if (_dragSourceVisual is not null && _dragSourceVisual.Bounds.Width > 1 && _dragSourceVisual.Bounds.Height > 1)
        {
            DragGhostBorder.Width = _dragSourceVisual.Bounds.Width;
            DragGhostBorder.Height = _dragSourceVisual.Bounds.Height;
            DragGhostBorder.CornerRadius = _dragSourceVisual is Border b ? b.CornerRadius : new CornerRadius(7);
            DragGhostBorder.Background = new VisualBrush(_dragSourceVisual) { Stretch = Stretch.None };
            DragGhostBorder.BorderThickness = new Thickness(0);
            DragGhostBorder.Child = null;
        }

        DragOverlayCanvas.IsVisible = true;
        DragGhostBorder.IsVisible = true;
        UpdateDragVisuals(posInRoot);
    }

    private void UpdateDragVisuals(Point posInRoot)
    {
        Canvas.SetLeft(DragGhostBorder, posInRoot.X - _dragGrabOffset.X);
        Canvas.SetTop(DragGhostBorder, posInRoot.Y - _dragGrabOffset.Y);

        var zoneOrigin = AddedZoneBorder.TranslatePoint(new Point(0, 0), EditorRootGrid);
        if (zoneOrigin is null)
        {
            InsertionIndicator.IsVisible = false;
            _currentInsertIndex = -1;
            return;
        }

        var zoneRect = new Rect(zoneOrigin.Value, AddedZoneBorder.Bounds.Size).Inflate(14);
        if (!zoneRect.Contains(posInRoot))
        {
            InsertionIndicator.IsVisible = false;
            _currentInsertIndex = -1;
            return;
        }

        var insertIdx = _addedChipRecords.Count;
        double indicatorX = zoneOrigin.Value.X + 42;
        double indicatorY = zoneOrigin.Value.Y + (AddedZoneBorder.Bounds.Height - 32) / 2.0;

        for (var i = 0; i < _addedChipRecords.Count; i++)
        {
            var chip = _addedChipRecords[i].RootBorder;
            var pt = chip.TranslatePoint(new Point(0, 0), EditorRootGrid);
            if (pt is null) continue;
            var midX = pt.Value.X + chip.Bounds.Width / 2.0;
            if (posInRoot.X < midX)
            {
                insertIdx = i;
                indicatorX = pt.Value.X - 2;
                break;
            }
            indicatorX = pt.Value.X + chip.Bounds.Width + 2;
        }

        _currentInsertIndex = insertIdx;
        Canvas.SetLeft(InsertionIndicator, indicatorX);
        Canvas.SetTop(InsertionIndicator, indicatorY);
        InsertionIndicator.IsVisible = true;
    }

    private void OnEditorPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_pointerDownCandidate) return;

        var wasDragging = _isDragging;
        var fromAdded = _dragFromAdded;
        var srcIndex = _dragSourceIndex;
        var compId = _dragComponentId;
        var insertIndex = _currentInsertIndex;

        ResetDragState();
        e.Pointer.Capture(null);

        if (!wasDragging)
        {
            if (fromAdded)
            {
                _selectedAddedIndex = _selectedAddedIndex == srcIndex ? -1 : srcIndex;
                ApplyAddedSelectionStates(animate: true);
            }
            else if (!string.IsNullOrEmpty(compId))
            {
                AppendComponentToActiveZone(compId);
            }
            return;
        }

        if (insertIndex >= 0)
        {
            if (fromAdded)
            {
                MoveItemToSlot(srcIndex, insertIndex);
            }
            else
            {
                InsertComponentAt(compId, insertIndex);
            }
        }
        else if (fromAdded)
        {
            RemoveItemAt(srcIndex);
        }
    }

    private void OnEditorPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_pointerDownCandidate || _isDragging)
        {
            ResetDragState();
        }
    }

    private void ResetDragState()
    {
        _pointerDownCandidate = false;
        _isDragging = false;
        _dragSourceIndex = -1;
        _dragComponentId = "";
        _dragSourceVisual = null;
        _currentInsertIndex = -1;
        DragGhostBorder.IsVisible = false;
        DragGhostBorder.Background = null;
        InsertionIndicator.IsVisible = false;
        DragOverlayCanvas.IsVisible = false;
    }

    // 区域数据变更

    private void AppendComponentToActiveZone(string componentId)
    {
        ActiveZoneList.Add(componentId);
        CommitAndRefresh();
    }

    private void InsertComponentAt(string componentId, int insertIndex)
    {
        var list = ActiveZoneList;
        var clamped = Math.Clamp(insertIndex, 0, list.Count);
        list.Insert(clamped, componentId);
        CommitAndRefresh();
    }

    private void MoveItem(int fromIndex, int toIndex)
    {
        var list = ActiveZoneList;
        if (fromIndex < 0 || fromIndex >= list.Count || toIndex < 0 || toIndex >= list.Count || fromIndex == toIndex) return;
        var item = list[fromIndex];
        list.RemoveAt(fromIndex);
        list.Insert(toIndex, item);
        _selectedAddedIndex = toIndex;
        CommitAndRefresh();
    }

    private void MoveItemToSlot(int fromIndex, int targetSlot)
    {
        var list = ActiveZoneList;
        if (fromIndex < 0 || fromIndex >= list.Count) return;
        var item = list[fromIndex];
        list.RemoveAt(fromIndex);
        if (targetSlot > fromIndex) targetSlot--;
        targetSlot = Math.Clamp(targetSlot, 0, list.Count);
        list.Insert(targetSlot, item);
        _selectedAddedIndex = -1;
        CommitAndRefresh();
    }

    private void RemoveItemAt(int index)
    {
        var list = ActiveZoneList;
        if (index < 0 || index >= list.Count) return;
        var isSep = string.Equals(list[index], BoothToolbarCatalog.SeparatorId, StringComparison.OrdinalIgnoreCase);
        if (_activeZone == BoothZoneKind.Center && !isSep && CountNonSeparators(list) <= 1) return;

        list.RemoveAt(index);
        _selectedAddedIndex = -1;
        CommitAndRefresh();
    }

    private void OnResetLayoutClick(object? sender, RoutedEventArgs e)
    {
        _leftItems = [.. BoothToolbarCatalog.DefaultLeftItems];
        _centerItems = [.. BoothToolbarCatalog.DefaultCenterItems];
        _rightItems = [.. BoothToolbarCatalog.DefaultRightItems];
        _selectedAddedIndex = -1;
        CommitAndRefresh();
    }

    private void CommitAndRefresh()
    {
        _leftItems = BoothToolbarCatalog.NormalizeZone(_leftItems, BoothToolbarCatalog.DefaultLeftItems, allowEmpty: true);
        _centerItems = BoothToolbarCatalog.NormalizeZone(_centerItems, BoothToolbarCatalog.DefaultCenterItems, allowEmpty: false);
        _rightItems = BoothToolbarCatalog.NormalizeZone(_rightItems, BoothToolbarCatalog.DefaultRightItems, allowEmpty: true);

        _onCommitZones([.. _leftItems], [.. _centerItems], [.. _rightItems]);
        RebuildAll();
    }

    // 滚动与辅助方法

    private void OnAddedStripWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (AddedStripScroll.Extent.Width <= AddedStripScroll.Viewport.Width + 1) return;
        var delta = (e.Delta.Y != 0 ? -e.Delta.Y : -e.Delta.X) * 48.0;
        var maxOffset = Math.Max(0, AddedStripScroll.Extent.Width - AddedStripScroll.Viewport.Width);
        AddedStripScroll.Offset = new Vector(Math.Clamp(AddedStripScroll.Offset.X + delta, 0, maxOffset), 0);
        UpdateScrollArrowsVisibility();
        e.Handled = true;
    }

    private void OnScrollLeftClick(object? sender, RoutedEventArgs e)
    {
        AddedStripScroll.Offset = new Vector(Math.Max(0, AddedStripScroll.Offset.X - 180), 0);
        UpdateScrollArrowsVisibility();
    }

    private void OnScrollRightClick(object? sender, RoutedEventArgs e)
    {
        var maxOffset = Math.Max(0, AddedStripScroll.Extent.Width - AddedStripScroll.Viewport.Width);
        AddedStripScroll.Offset = new Vector(Math.Min(maxOffset, AddedStripScroll.Offset.X + 180), 0);
        UpdateScrollArrowsVisibility();
    }

    private void UpdateScrollArrowsVisibility()
    {
        var hasOverflow = AddedStripScroll.Extent.Width > AddedStripScroll.Viewport.Width + 2;
        ScrollLeftBtn.IsVisible = hasOverflow && AddedStripScroll.Offset.X > 1;
        ScrollRightBtn.IsVisible = hasOverflow && AddedStripScroll.Offset.X < AddedStripScroll.Extent.Width - AddedStripScroll.Viewport.Width - 1;
    }

    private static int CountNonSeparators(IEnumerable<string> items) =>
        items.Count(id => !string.Equals(id, BoothToolbarCatalog.SeparatorId, StringComparison.OrdinalIgnoreCase));

    private static bool IsPointerInsideInteractiveButton(Visual? source, Visual stopAt)
    {
        var cur = source;
        while (cur is not null && !ReferenceEquals(cur, stopAt))
        {
            if (cur is Button) return true;
            cur = cur.Parent as Visual;
        }
        return false;
    }

    private static Button CreateMiniChipAction(string iconGlyph, string tooltip, bool enabled, IBrush fg, Action click)
    {
        var btn = new Button
        {
            Width = 24,
            Height = 24,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            IsEnabled = enabled,
            Opacity = enabled ? 1.0 : 0.35,
            Content = CreateIconText(iconGlyph, 13, fg)
        };
        ToolTip.SetTip(btn, tooltip);
        btn.Click += (_, e) =>
        {
            e.Handled = true;
            click();
        };
        return btn;
    }

    private static TextBlock CreateIconText(string glyph, double fontSize, IBrush? foreground = null)
    {
        var tb = new TextBlock
        {
            Text = glyph,
            FontFamily = SuiteUiResources.FluentIconsFontFamily,
            FontSize = fontSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (foreground is not null) tb.Foreground = foreground;
        return tb;
    }

    private static string GetBoothComponentIcon(string id) => id switch
    {
        "capture" => FluentIcons.CameraFilled,
        "freeze" => FluentIcons.WeatherSnowflakeFilled,
        "rotate" => FluentIcons.ArrowRotateClockwiseFilled,
        "correction" => FluentIcons.CropFilled,
        "scan" => FluentIcons.SparkleFilled,
        "import" => FluentIcons.ImageAddFilled,
        "boothMenu" => FluentIcons.SettingsFilled,
        "pen" => FluentIcons.EditFilled,
        "roaming" => FluentIcons.HandRightFilled,
        "eraser" => FluentIcons.EraserFilled,
        "strokeEraser" => FluentIcons.EraserSegmentFilled,
        "undo" => FluentIcons.ArrowUndoFilled,
        "redo" => FluentIcons.ArrowRedoFilled,
        "clearInk" => FluentIcons.DeleteFilled,
        "prevPage" => FluentIcons.ArrowLeftFilled,
        "pageInfo" => FluentIcons.DocumentPageNumberFilled,
        "nextPage" => FluentIcons.ArrowRightFilled,
        "livePage" => FluentIcons.VideoFilled,
        "album" => FluentIcons.ImageMultipleFilled,
        "tools" => FluentIcons.GridFilled,
        "exit" => FluentIcons.ArrowExitFilled,
        BoothToolbarCatalog.SeparatorId => FluentIcons.LineHorizontal1Regular,
        _ => FluentIcons.GridFilled
    };
}
