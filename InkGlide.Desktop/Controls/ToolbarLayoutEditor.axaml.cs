using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;
using FluentAvalonia.UI.Controls;
using InkGlide.Core.Models;

namespace InkGlide.Desktop.Controls;

/// <summary>
/// 批注栏组件编排控件：
/// 1. 顶部方案管理栏支持切换、恢复默认、新建（弹窗命名）、复制与删除；
/// 2. 中部为单行居中可横滚的扁平组件条，选中项呈现左侧主题竖条与行内移除/调序操作；
/// 3. 下部为「组件库 / 组件信息」双页签，组件库按功能分组并以舒展的自适应列宽无边框网格展示，
///    全程由顶层持久容器持有指针捕获，拖拽浮影与蓝色插入线实时跟手。
/// </summary>
public sealed partial class ToolbarLayoutEditor : UserControl
{
    private sealed class ChipVisualHandle
    {
        public required int Index { get; init; }
        public required Border Root { get; init; }
        public required Border AccentPill { get; init; }
        public required Border ActionsClipHost { get; init; }
        public required TextBlock Label { get; init; }
        public double ActionProgress { get; set; }
        public double ActionTarget { get; set; }
    }

    private readonly List<string> _currentItems = [];
    private readonly Dictionary<string, List<string>> _profiles = new(StringComparer.Ordinal);
    private readonly List<ChipVisualHandle> _chipHandles = [];
    private readonly List<WrapPanel> _libraryWrapPanels = [];
    private readonly DispatcherTimer _chipAnimTimer = new() { Interval = TimeSpan.FromMilliseconds(8) };

    private string _activeProfile = ToolbarComponentCatalog.DefaultProfileName;
    private int _activeMainTab; // 0 = 组件库, 1 = 组件设置
    private int _selectedIndex = -1;
    private bool _suppressProfileEvent = true;

    // 托管拖拽状态（捕获固定在永不重建的 EditorRootGrid 上）
    private bool _pointerTracking;
    private bool _isDragging;
    private bool _dragFromLibrary;
    private string _dragComponentId = string.Empty;
    private int _dragSourceIndex = -1;
    private Border? _dragSourceVisual;
    private Point _dragStartInRoot;
    private Point _dragPreviewOffset;
    private int _pendingInsertIndex = -1;

    public event Action<string, Dictionary<string, List<string>>, List<string>>? LayoutCommitted;

    public ToolbarLayoutEditor()
    {
        InitializeComponent();

        LineGripIcon.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        LineGripIcon.Text = FluentIcons.ReOrderDotsVerticalRegular;

        ResetLayoutBtn.Content = CreateIconText(FluentIcons.ArrowResetRegular, 15);
        NewProfileBtn.Content = CreateIconText(FluentIcons.AddRegular, 15);
        DuplicateProfileBtn.Content = CreateIconText(FluentIcons.CopyRegular, 15);
        DeleteProfileBtn.Content = CreateIconText(FluentIcons.DeleteRegular, 15);
        ScrollLeftBtn.Content = CreateIconText(FluentIcons.ChevronLeftRegular, 15);
        ScrollRightBtn.Content = CreateIconText(FluentIcons.ChevronRightRegular, 15);

        EditorRootGrid.PointerMoved += OnEditorRootPointerMoved;
        EditorRootGrid.PointerReleased += OnEditorRootPointerReleased;
        EditorRootGrid.PointerCaptureLost += (_, _) => CancelManagedDrag();

        // 横向组件条响应鼠标滚轮左右滚动。
        AddedStripScroll.PointerWheelChanged += OnAddedStripWheelChanged;
        AddedStripScroll.ScrollChanged += (_, _) => UpdateStripScrollButtons();
        _chipAnimTimer.Tick += OnChipAnimTick;

        SizeChanged += (_, _) =>
        {
            UpdateResponsiveLibraryTileWidth();
            UpdateStripScrollButtons();
        };
        AttachedToVisualTree += (_, _) => RefreshAllVisuals();
        DetachedFromVisualTree += (_, _) => _chipAnimTimer.Stop();
        ActualThemeVariantChanged += (_, _) => RefreshAllVisuals();
    }

    public void LoadState(
        string activeProfile,
        IReadOnlyDictionary<string, List<string>> profiles,
        IReadOnlyList<string> activeItems)
    {
        CancelManagedDrag();
        _profiles.Clear();
        foreach (var (name, list) in profiles)
        {
            _profiles[name] = ToolbarComponentCatalog.NormalizeLayout(list);
        }

        _activeProfile = string.IsNullOrWhiteSpace(activeProfile)
            ? ToolbarComponentCatalog.DefaultProfileName
            : activeProfile;

        if (!_profiles.ContainsKey(_activeProfile))
        {
            _profiles[_activeProfile] = ToolbarComponentCatalog.NormalizeLayout(activeItems);
        }

        _currentItems.Clear();
        _currentItems.AddRange(_profiles[_activeProfile]);
        _selectedIndex = -1;
        _activeMainTab = 0;

        RefreshProfileSelector();
        RefreshAllVisuals();
    }

    private void RefreshAllVisuals()
    {
        BuildMainTabBar();
        RebuildAddedChips();
        RebuildLibraryGroups();
        RebuildSelectedComponentSettings();
        UpdateResponsiveLibraryTileWidth();
    }

    private void RefreshProfileSelector()
    {
        _suppressProfileEvent = true;
        ProfileCombo.ItemsSource = _profiles.Keys.ToList();
        ProfileCombo.SelectedItem = _activeProfile;
        DeleteProfileBtn.IsEnabled = !string.Equals(_activeProfile, ToolbarComponentCatalog.DefaultProfileName, StringComparison.Ordinal)
                                     && _profiles.Count > 1;
        _suppressProfileEvent = false;
    }

    private void BuildMainTabBar()
    {
        MainTabsHost.Children.Clear();
        var accentBrush = ResolveAccentBrush();
        var primaryBrush = ResolvePrimaryTextBrush();
        var hasSelection = _selectedIndex >= 0 && _selectedIndex < _currentItems.Count;
        if (!hasSelection && _activeMainTab != 0)
        {
            _activeMainTab = 0;
        }

        void AddTab(int index, string title)
        {
            var isCur = _activeMainTab == index;
            var underline = new Border
            {
                Height = 2.5,
                CornerRadius = new CornerRadius(1.25),
                Margin = new Thickness(4, 5, 4, 0),
                Background = isCur ? accentBrush : Brushes.Transparent
            };
            var btn = new Button
            {
                Padding = new Thickness(8, 4, 8, 2),
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = new StackPanel
                {
                    Spacing = 0,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = title,
                            FontSize = 13.5,
                            FontWeight = isCur ? FontWeight.SemiBold : FontWeight.Normal,
                            Foreground = primaryBrush,
                            Opacity = isCur ? 1.0 : 0.68
                        },
                        underline
                    }
                }
            };
            btn.Click += (_, _) =>
            {
                _activeMainTab = index;
                BuildMainTabBar();
                LibraryGroupsHost.IsVisible = _activeMainTab == 0;
                SelectedComponentSettingsHost.IsVisible = _activeMainTab == 1;
            };
            MainTabsHost.Children.Add(btn);
        }

        AddTab(0, "组件库");
        if (hasSelection)
        {
            AddTab(1, "组件信息");
        }

        LibraryGroupsHost.IsVisible = _activeMainTab == 0;
        SelectedComponentSettingsHost.IsVisible = _activeMainTab == 1 && hasSelection;

        var functionalCount = _currentItems.Count(id => !string.Equals(id, "separator", StringComparison.OrdinalIgnoreCase));
        RightStatusHint.Text = $"已添加 {functionalCount} 个组件 · 拖动换序，拖出条外移除";
    }

    private void RebuildAddedChips()
    {
        AddedChipsPanel.Children.Clear();
        _chipHandles.Clear();

        var isDark = IsEffectiveDarkTheme();
        var primaryBrush = ResolvePrimaryTextBrush();
        var accentBrush = ResolveAccentBrush();
        var redBrush = new SolidColorBrush(isDark ? Color.Parse("#FFFF4444") : Color.Parse("#FFB91C1C"));
        var selectedBg = new SolidColorBrush(isDark ? Color.Parse("#FF2B2E36") : Color.Parse("#14000000"));
        var hoverBg = new SolidColorBrush(isDark ? Color.Parse("#18FFFFFF") : Color.Parse("#0E000000"));

        for (var i = 0; i < _currentItems.Count; i++)
        {
            var idx = i;
            var id = _currentItems[i];
            var desc = ToolbarComponentCatalog.Find(id);
            if (desc is null) continue;

            var isSelected = idx == _selectedIndex;
            var accentPill = new Border
            {
                Width = 3,
                Height = 16,
                CornerRadius = new CornerRadius(1.5),
                Background = accentBrush,
                Margin = new Thickness(-2, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsVisible = isSelected
            };

            var labelText = new TextBlock
            {
                Text = desc.Name,
                FontSize = 13,
                FontWeight = isSelected ? FontWeight.Medium : FontWeight.Normal,
                Foreground = primaryBrush,
                VerticalAlignment = VerticalAlignment.Center
            };

            // 预置行内操作条裁切容器，点选积木时通过平滑横向动画滑出移动与红色删除按钮
            var actionsRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    CreateMiniChipAction(FluentIcons.ArrowLeftRegular, "向左移动一位", idx > 0, primaryBrush, () => MoveItem(idx, idx - 1)),
                    CreateMiniChipAction(FluentIcons.ArrowRightRegular, "向右移动一位", idx < _currentItems.Count - 1, primaryBrush, () => MoveItem(idx, idx + 1)),
                    CreateMiniChipAction(FluentIcons.DeleteRegular, "移除该组件", _currentItems.Count > 1, redBrush, () => RemoveItemAt(idx))
                }
            };
            var actionsClip = new Border
            {
                ClipToBounds = true,
                MaxWidth = isSelected ? 78 : 0,
                Opacity = isSelected ? 1.0 : 0.0,
                VerticalAlignment = VerticalAlignment.Center,
                Child = actionsRow
            };

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    accentPill,
                    new TextBlock
                    {
                        Text = ResolveComponentGlyph(id),
                        FontFamily = SuiteUiResources.FluentIconsFontFamily,
                        FontSize = 14,
                        Foreground = desc.IsRedEmphasis ? redBrush : primaryBrush,
                        VerticalAlignment = VerticalAlignment.Center
                    },
                    labelText,
                    actionsClip
                }
            };

            var chip = new Border
            {
                Height = 38,
                Padding = new Thickness(11, 0),
                CornerRadius = new CornerRadius(6),
                Background = isSelected ? selectedBg : Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = row
            };

            var handle = new ChipVisualHandle
            {
                Index = idx,
                Root = chip,
                AccentPill = accentPill,
                ActionsClipHost = actionsClip,
                Label = labelText,
                ActionProgress = isSelected ? 1.0 : 0.0,
                ActionTarget = isSelected ? 1.0 : 0.0
            };

            chip.PointerEntered += (_, _) =>
            {
                if (_selectedIndex != idx) chip.Background = hoverBg;
            };
            chip.PointerExited += (_, _) =>
            {
                if (_selectedIndex != idx) chip.Background = Brushes.Transparent;
            };
            chip.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed) return;
                BeginManagedDragTracking(e, fromLibrary: false, componentId: id, sourceIndex: idx, sourceVisual: chip);
            };

            _chipHandles.Add(handle);
            AddedChipsPanel.Children.Add(chip);
        }

        Dispatcher.UIThread.Post(UpdateStripScrollButtons, DispatcherPriority.Loaded);
    }

    private void SelectChipWithHorizontalAnimation(int nextIndex)
    {
        _selectedIndex = _selectedIndex == nextIndex ? -1 : nextIndex;
        var isDark = IsEffectiveDarkTheme();
        var selectedBg = new SolidColorBrush(isDark ? Color.Parse("#FF2B2E36") : Color.Parse("#14000000"));

        foreach (var h in _chipHandles)
        {
            var sel = h.Index == _selectedIndex;
            h.AccentPill.IsVisible = sel;
            h.Label.FontWeight = sel ? FontWeight.Medium : FontWeight.Normal;
            h.Root.Background = sel ? selectedBg : Brushes.Transparent;
            h.ActionTarget = sel ? 1.0 : 0.0;
        }

        if (!_chipAnimTimer.IsEnabled)
        {
            _chipAnimTimer.Start();
        }

        BuildMainTabBar();
        RebuildSelectedComponentSettings();
    }

    private void OnChipAnimTick(object? sender, EventArgs e)
    {
        var anyMoving = false;
        const double step = 0.095;

        foreach (var h in _chipHandles)
        {
            if (Math.Abs(h.ActionProgress - h.ActionTarget) < 0.005)
            {
                h.ActionProgress = h.ActionTarget;
            }
            else
            {
                h.ActionProgress = h.ActionTarget > h.ActionProgress
                    ? Math.Min(h.ActionTarget, h.ActionProgress + step)
                    : Math.Max(h.ActionTarget, h.ActionProgress - step);
                anyMoving = true;
            }

            var s = h.ActionProgress - 1.0;
            var ease = 1.0 + s * s * s;
            h.ActionsClipHost.MaxWidth = 78.0 * ease;
            h.ActionsClipHost.Opacity = Math.Clamp(h.ActionProgress * 1.15, 0.0, 1.0);
        }

        UpdateStripScrollButtons();
        if (!anyMoving)
        {
            _chipAnimTimer.Stop();
        }
    }

    private void OnAddedStripWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (AddedStripScroll.Extent.Width <= AddedStripScroll.Viewport.Width + 1) return;
        var nextX = Math.Clamp(
            AddedStripScroll.Offset.X - e.Delta.Y * 72.0,
            0.0,
            Math.Max(0.0, AddedStripScroll.Extent.Width - AddedStripScroll.Viewport.Width));
        AddedStripScroll.Offset = new Vector(nextX, AddedStripScroll.Offset.Y);
        UpdateStripScrollButtons();
        e.Handled = true;
    }

    private void OnScrollLeftClick(object? sender, RoutedEventArgs e)
    {
        var nextX = Math.Max(0.0, AddedStripScroll.Offset.X - 180.0);
        AddedStripScroll.Offset = new Vector(nextX, AddedStripScroll.Offset.Y);
        UpdateStripScrollButtons();
    }

    private void OnScrollRightClick(object? sender, RoutedEventArgs e)
    {
        var maxX = Math.Max(0.0, AddedStripScroll.Extent.Width - AddedStripScroll.Viewport.Width);
        var nextX = Math.Min(maxX, AddedStripScroll.Offset.X + 180.0);
        AddedStripScroll.Offset = new Vector(nextX, AddedStripScroll.Offset.Y);
        UpdateStripScrollButtons();
    }

    private void UpdateStripScrollButtons()
    {
        var maxX = AddedStripScroll.Extent.Width - AddedStripScroll.Viewport.Width;
        var overflows = maxX > 4.0;
        ScrollLeftBtn.IsVisible = overflows && AddedStripScroll.Offset.X > 2.0;
        ScrollRightBtn.IsVisible = overflows && AddedStripScroll.Offset.X < maxX - 2.0;
    }

    private void RebuildLibraryGroups()
    {
        LibraryGroupsHost.Children.Clear();
        _libraryWrapPanels.Clear();

        var isDark = IsEffectiveDarkTheme();
        var primaryBrush = ResolvePrimaryTextBrush();
        var secondaryBrush = ResolveSecondaryTextBrush();
        var accentBrush = ResolveAccentBrush();
        var redBrush = new SolidColorBrush(isDark ? Color.Parse("#FFFF4444") : Color.Parse("#FFB91C1C"));
        var hoverBg = new SolidColorBrush(isDark ? Color.Parse("#14FFFFFF") : Color.Parse("#0C000000"));
        var addedSet = new HashSet<string>(_currentItems, StringComparer.OrdinalIgnoreCase);

        string[] groupOrder = ["书写与擦除", "教学与场景", "布局与系统"];
        foreach (var groupName in groupOrder)
        {
            var groupItems = ToolbarComponentCatalog.All.Where(d => string.Equals(d.Category, groupName, StringComparison.Ordinal)).ToList();
            if (groupItems.Count == 0) continue;

            var groupPanel = new StackPanel { Spacing = 10 };
            groupPanel.Children.Add(new TextBlock
            {
                Text = groupName,
                FontSize = 13.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = primaryBrush,
                Margin = new Thickness(8, 2, 0, 2)
            });

            // 自适应列宽无边框网格。
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var desc in groupItems)
            {
                var isAdded = !desc.AllowMultiple && addedSet.Contains(desc.Id);
                var iconColor = desc.IsRedEmphasis ? redBrush : primaryBrush;

                var iconBlock = new TextBlock
                {
                    Text = ResolveComponentGlyph(desc.Id),
                    FontFamily = SuiteUiResources.FluentIconsFontFamily,
                    FontSize = 28,
                    Width = 36,
                    Height = 36,
                    TextAlignment = TextAlignment.Center,
                    Foreground = iconColor,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                };

                var titleRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 3)
                };
                titleRow.Children.Add(new TextBlock
                {
                    Text = desc.Name,
                    FontSize = 13.5,
                    FontWeight = FontWeight.Medium,
                    Foreground = primaryBrush,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                if (isAdded)
                {
                    titleRow.Children.Add(new Border
                    {
                        Width = 6,
                        Height = 6,
                        CornerRadius = new CornerRadius(3),
                        Background = accentBrush,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }

                var descBlock = new TextBlock
                {
                    Text = desc.Description,
                    FontSize = 12,
                    LineHeight = 18,
                    Foreground = secondaryBrush,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxLines = 2
                };

                var itemGrid = new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("Auto,*"),
                    RowDefinitions = RowDefinitions.Parse("Auto,*"),
                    MinHeight = 56
                };
                Grid.SetColumn(iconBlock, 0);
                Grid.SetRowSpan(iconBlock, 2);
                itemGrid.Children.Add(iconBlock);

                Grid.SetColumn(titleRow, 1);
                Grid.SetRow(titleRow, 0);
                itemGrid.Children.Add(titleRow);

                Grid.SetColumn(descBlock, 1);
                Grid.SetRow(descBlock, 1);
                itemGrid.Children.Add(descBlock);

                var tile = new Border
                {
                    Margin = new Thickness(6, 5),
                    Padding = new Thickness(10, 10),
                    CornerRadius = new CornerRadius(8),
                    Background = Brushes.Transparent,
                    Cursor = new Cursor(StandardCursorType.Hand),
                    Child = itemGrid
                };

                var captured = desc;
                tile.PointerEntered += (_, _) => tile.Background = hoverBg;
                tile.PointerExited += (_, _) => tile.Background = Brushes.Transparent;
                tile.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed) return;
                    BeginManagedDragTracking(e, fromLibrary: true, componentId: captured.Id, sourceIndex: -1, sourceVisual: tile);
                };

                wrap.Children.Add(tile);
            }

            _libraryWrapPanels.Add(wrap);
            groupPanel.Children.Add(wrap);
            LibraryGroupsHost.Children.Add(groupPanel);
        }
    }

    private void RebuildSelectedComponentSettings()
    {
        SelectedComponentSettingsHost.Children.Clear();
        if (_selectedIndex < 0 || _selectedIndex >= _currentItems.Count) return;

        var id = _currentItems[_selectedIndex];
        var desc = ToolbarComponentCatalog.Find(id);
        if (desc is null) return;

        var primaryBrush = ResolvePrimaryTextBrush();
        var secondaryBrush = ResolveSecondaryTextBrush();
        var scopeLabel = desc.DefaultScope switch
        {
            ToolbarComponentScope.AnnotationOnly => "仅在进入批注模式时自动展开显示",
            ToolbarComponentScope.PptOnly => "仅在 PPT / WPS 全屏放映期间自动浮现",
            _ => "鼠标模式与批注模式下始终常驻显示"
        };

        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 14),
            Background = ResolveResourceBrush("CardBackgroundFillColorDefaultBrush", "#14FFFFFF"),
            BorderBrush = ResolveResourceBrush("CardStrokeColorDefaultBrush", "#24FFFFFF"),
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 10,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = ResolveComponentGlyph(desc.Id),
                                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                                FontSize = 22,
                                Foreground = primaryBrush,
                                VerticalAlignment = VerticalAlignment.Center
                            },
                            new TextBlock
                            {
                                Text = desc.Name,
                                FontSize = 15,
                                FontWeight = FontWeight.SemiBold,
                                Foreground = primaryBrush,
                                VerticalAlignment = VerticalAlignment.Center
                            }
                        }
                    },
                    new TextBlock { Text = desc.Description, FontSize = 12.5, Foreground = secondaryBrush, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = $"显示时机：{scopeLabel}", FontSize = 12, Foreground = secondaryBrush },
                    new TextBlock
                    {
                        Text = desc.SeparateCapsule ? "外观形态：独立 58×58 胶囊框（贴靠主栏最右侧）" : "外观形态：内嵌于主批注胶囊条内",
                        FontSize = 12,
                        Foreground = secondaryBrush
                    }
                }
            }
        };

        SelectedComponentSettingsHost.Children.Add(card);
    }

    private void UpdateResponsiveLibraryTileWidth()
    {
        var availW = Bounds.Width;
        if (availW <= 120) return;

        // 目标单列宽约 248px。
        var cols = Math.Max(2, (int)Math.Floor(availW / 248.0));
        var itemW = Math.Floor((availW - 4) / cols);
        foreach (var wrap in _libraryWrapPanels)
        {
            wrap.ItemWidth = itemW;
        }
    }

    // 进程内托管拖拽核心

    private void BeginManagedDragTracking(
        PointerPressedEventArgs e,
        bool fromLibrary,
        string componentId,
        int sourceIndex,
        Border sourceVisual)
    {
        _pointerTracking = true;
        _isDragging = false;
        _dragFromLibrary = fromLibrary;
        _dragComponentId = componentId;
        _dragSourceIndex = sourceIndex;
        _dragSourceVisual = sourceVisual;
        _dragStartInRoot = e.GetPosition(EditorRootGrid);
        var sourceOrigin = sourceVisual.TranslatePoint(new Point(0, 0), EditorRootGrid);
        _dragPreviewOffset = sourceOrigin.HasValue
            ? new Point(sourceOrigin.Value.X - _dragStartInRoot.X, sourceOrigin.Value.Y - _dragStartInRoot.Y)
            : new Point(-24, -18);
        _pendingInsertIndex = -1;

        e.Pointer.Capture(EditorRootGrid);
        e.Handled = true;
    }

    private void OnEditorRootPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_pointerTracking) return;
        var posInRoot = e.GetPosition(EditorRootGrid);

        if (!_isDragging)
        {
            if (double.Hypot(posInRoot.X - _dragStartInRoot.X, posInRoot.Y - _dragStartInRoot.Y) < 4.0)
            {
                return;
            }

            _isDragging = true;
            if (_dragSourceVisual is not null && _dragSourceVisual.Bounds.Width > 0 && _dragSourceVisual.Bounds.Height > 0)
            {
                // 直接以被拖控件本身的 VisualBrush 生成 0.65 透明实体拖拽预览，并锚定到抓手落点
                DragGhostBorder.Width = Math.Ceiling(_dragSourceVisual.Bounds.Width);
                DragGhostBorder.Height = Math.Ceiling(_dragSourceVisual.Bounds.Height);
                DragGhostBorder.Background = new VisualBrush(_dragSourceVisual) { Stretch = Stretch.None };
            }
            DragGhostBorder.IsVisible = true;
        }

        Canvas.SetLeft(DragGhostBorder, posInRoot.X + _dragPreviewOffset.X);
        Canvas.SetTop(DragGhostBorder, posInRoot.Y + _dragPreviewOffset.Y);

        UpdateDropTargetFeedback(posInRoot);
        e.Handled = true;
    }

    private void OnEditorRootPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_pointerTracking) return;

        // 必须先快照全部拖拽状态再释放捕获，因为 Capture(null) 会同步触发 PointerCaptureLost 并重置状态字段
        var wasDragging = _isDragging;
        var fromLibrary = _dragFromLibrary;
        var compId = _dragComponentId;
        var srcIndex = _dragSourceIndex;
        var insertIdx = _pendingInsertIndex;
        var posInRoot = e.GetPosition(EditorRootGrid);

        CancelManagedDrag();
        e.Pointer.Capture(null);
        e.Handled = true;

        if (!wasDragging)
        {
            if (!fromLibrary)
            {
                SelectChipWithHorizontalAnimation(srcIndex);
            }
            else
            {
                AddComponentByClick(compId);
            }
            return;
        }

        if (insertIdx >= 0)
        {
            ApplyDropAtIndex(fromLibrary, compId, srcIndex, insertIdx);
        }
        else if (!fromLibrary && srcIndex >= 0 && _currentItems.Count > 1)
        {
            var zoneTopLeft = AddedZoneBorder.TranslatePoint(new Point(0, 0), EditorRootGrid);
            if (zoneTopLeft.HasValue)
            {
                var expandedRect = new Rect(
                    zoneTopLeft.Value.X - 24,
                    zoneTopLeft.Value.Y - 24,
                    AddedZoneBorder.Bounds.Width + 48,
                    AddedZoneBorder.Bounds.Height + 48);
                if (!expandedRect.Contains(posInRoot))
                {
                    RemoveItemAt(srcIndex);
                }
            }
        }
    }

    private void UpdateDropTargetFeedback(Point posInRoot)
    {
        var zoneOrigin = AddedZoneBorder.TranslatePoint(new Point(0, 0), EditorRootGrid);
        if (!zoneOrigin.HasValue)
        {
            HideDropIndicator();
            return;
        }

        var dropRect = new Rect(
            zoneOrigin.Value.X - 16,
            zoneOrigin.Value.Y - 16,
            AddedZoneBorder.Bounds.Width + 32,
            AddedZoneBorder.Bounds.Height + 32);

        if (!dropRect.Contains(posInRoot))
        {
            HideDropIndicator();
            return;
        }

        AddedZoneBorder.BorderBrush = ResolveAccentBrush();

        if (_chipHandles.Count == 0)
        {
            _pendingInsertIndex = 0;
            Canvas.SetLeft(InsertionCaret, zoneOrigin.Value.X + 36);
            Canvas.SetTop(InsertionCaret, zoneOrigin.Value.Y + 14);
            InsertionCaret.IsVisible = true;
            return;
        }

        var bestIdx = _chipHandles.Count;
        var bestDist = double.MaxValue;
        double caretX = 0;
        double caretY = 0;

        for (var i = 0; i < _chipHandles.Count; i++)
        {
            var chip = _chipHandles[i].Root;
            var pt = chip.TranslatePoint(new Point(0, 0), EditorRootGrid);
            if (!pt.HasValue) continue;

            var rect = new Rect(pt.Value, chip.Bounds.Size);
            var centerX = rect.Left + rect.Width * 0.5;
            var dist = Math.Abs(posInRoot.X - centerX);
            if (dist < bestDist)
            {
                bestDist = dist;
                var isLeftHalf = posInRoot.X <= centerX;
                bestIdx = isLeftHalf ? i : i + 1;
                caretX = isLeftHalf ? rect.Left - 2 : rect.Right + 1;
                caretY = rect.Top + 4;
            }
        }

        _pendingInsertIndex = bestIdx;
        Canvas.SetLeft(InsertionCaret, caretX);
        Canvas.SetTop(InsertionCaret, caretY);
        InsertionCaret.IsVisible = true;
    }

    private void HideDropIndicator()
    {
        _pendingInsertIndex = -1;
        InsertionCaret.IsVisible = false;
        AddedZoneBorder.BorderBrush = ResolveResourceBrush("CardStrokeColorDefaultBrush", "#24FFFFFF");
    }

    private void CancelManagedDrag()
    {
        if (_dragSourceVisual is not null)
        {
            _dragSourceVisual.Opacity = 1.0;
        }

        _pointerTracking = false;
        _isDragging = false;
        _dragSourceVisual = null;
        _dragSourceIndex = -1;
        _dragComponentId = string.Empty;
        DragGhostBorder.IsVisible = false;
        DragGhostBorder.Background = null;
        HideDropIndicator();
    }

    private void ApplyDropAtIndex(bool fromLibrary, string componentId, int sourceIndex, int insertIndex)
    {
        var desc = ToolbarComponentCatalog.Find(componentId);
        if (desc is null) return;

        if (!fromLibrary)
        {
            if (sourceIndex < 0 || sourceIndex >= _currentItems.Count) return;
            var target = insertIndex > sourceIndex ? insertIndex - 1 : insertIndex;
            target = Math.Clamp(target, 0, _currentItems.Count - 1);
            if (target == sourceIndex) return;

            var item = _currentItems[sourceIndex];
            _currentItems.RemoveAt(sourceIndex);
            _currentItems.Insert(target, item);
            _selectedIndex = target;
            CommitLayout();
            return;
        }

        if (!desc.AllowMultiple)
        {
            var existingIdx = _currentItems.FindIndex(x => string.Equals(x, desc.Id, StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0)
            {
                var target = insertIndex > existingIdx ? insertIndex - 1 : insertIndex;
                target = Math.Clamp(target, 0, _currentItems.Count - 1);
                var existing = _currentItems[existingIdx];
                _currentItems.RemoveAt(existingIdx);
                _currentItems.Insert(target, existing);
                _selectedIndex = target;
                CommitLayout();
                return;
            }
        }

        var safeInsert = Math.Clamp(insertIndex, 0, _currentItems.Count);
        _currentItems.Insert(safeInsert, desc.Id);
        _selectedIndex = safeInsert;
        CommitLayout();
    }

    private void AddComponentByClick(string componentId)
    {
        var desc = ToolbarComponentCatalog.Find(componentId);
        if (desc is null) return;

        if (!desc.AllowMultiple)
        {
            var existingIdx = _currentItems.FindIndex(x => string.Equals(x, desc.Id, StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0)
            {
                _selectedIndex = existingIdx;
                RefreshAllVisuals();
                return;
            }
        }

        var insertAt = _currentItems.Count;
        if (insertAt > 0 && string.Equals(_currentItems[insertAt - 1], "fold", StringComparison.OrdinalIgnoreCase))
        {
            insertAt--;
        }

        _currentItems.Insert(insertAt, desc.Id);
        _selectedIndex = insertAt;
        CommitLayout();
    }

    private void MoveItem(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= _currentItems.Count || toIndex < 0 || toIndex >= _currentItems.Count)
        {
            return;
        }

        var item = _currentItems[fromIndex];
        _currentItems.RemoveAt(fromIndex);
        _currentItems.Insert(toIndex, item);
        _selectedIndex = toIndex;
        CommitLayout();
    }

    private void RemoveItemAt(int index)
    {
        if (index < 0 || index >= _currentItems.Count || _currentItems.Count <= 1)
        {
            return;
        }

        _currentItems.RemoveAt(index);
        _selectedIndex = -1;
        CommitLayout();
    }

    private void CommitLayout()
    {
        _profiles[_activeProfile] = [.. _currentItems];
        RefreshAllVisuals();

        var profilesSnapshot = _profiles.ToDictionary(
            kv => kv.Key,
            kv => new List<string>(kv.Value),
            StringComparer.Ordinal);
        LayoutCommitted?.Invoke(_activeProfile, profilesSnapshot, [.. _currentItems]);
    }

    // 方案管理与新建方案弹窗

    private void OnProfileSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressProfileEvent || ProfileCombo.SelectedItem is not string chosen) return;
        if (!_profiles.TryGetValue(chosen, out var items)) return;

        _activeProfile = chosen;
        _currentItems.Clear();
        _currentItems.AddRange(items);
        _selectedIndex = -1;
        RefreshProfileSelector();
        CommitLayout();
    }

    private async void OnNewProfileClick(object? sender, RoutedEventArgs e)
    {
        var suggested = GenerateNextProfileName("自定义方案");
        var input = new TextBox { Text = suggested, PlaceholderText = "输入新方案名称，例如：数学课专用" };
        var dialog = new FAContentDialog
        {
            Title = "新建配置方案",
            PrimaryButtonText = "创建",
            CloseButtonText = "取消",
            DefaultButton = FAContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 8,
                MinWidth = 300,
                Children =
                {
                    new TextBlock { Text = "方案名称", FontSize = 12.5, Opacity = 0.78 },
                    input
                }
            }
        };

        var result = await dialog.ShowAsync(TopLevel.GetTopLevel(this));
        if (result != FAContentDialogResult.Primary) return;

        var chosenName = string.IsNullOrWhiteSpace(input.Text) ? suggested : input.Text.Trim();
        if (_profiles.ContainsKey(chosenName))
        {
            chosenName = GenerateNextProfileName(chosenName);
        }

        _profiles[chosenName] = [.. ToolbarComponentCatalog.DefaultClassicLayout];
        _activeProfile = chosenName;
        _currentItems.Clear();
        _currentItems.AddRange(_profiles[chosenName]);
        _selectedIndex = -1;
        RefreshProfileSelector();
        CommitLayout();
    }

    private void OnDuplicateProfileClick(object? sender, RoutedEventArgs e)
    {
        var name = GenerateNextProfileName($"{_activeProfile} 副本");
        _profiles[name] = [.. _currentItems];
        _activeProfile = name;
        _selectedIndex = -1;
        RefreshProfileSelector();
        CommitLayout();
    }

    private void OnDeleteProfileClick(object? sender, RoutedEventArgs e)
    {
        if (string.Equals(_activeProfile, ToolbarComponentCatalog.DefaultProfileName, StringComparison.Ordinal) ||
            _profiles.Count <= 1)
        {
            return;
        }

        _profiles.Remove(_activeProfile);
        _activeProfile = _profiles.ContainsKey(ToolbarComponentCatalog.DefaultProfileName)
            ? ToolbarComponentCatalog.DefaultProfileName
            : _profiles.Keys.First();
        _currentItems.Clear();
        _currentItems.AddRange(_profiles[_activeProfile]);
        _selectedIndex = -1;
        RefreshProfileSelector();
        CommitLayout();
    }

    private void OnResetLayoutClick(object? sender, RoutedEventArgs e)
    {
        _currentItems.Clear();
        _currentItems.AddRange(ToolbarComponentCatalog.DefaultClassicLayout);
        _selectedIndex = -1;
        CommitLayout();
    }

    private string GenerateNextProfileName(string prefix)
    {
        if (!_profiles.ContainsKey(prefix)) return prefix;
        for (var i = 2; i < 100; i++)
        {
            var candidate = $"{prefix} {i}";
            if (!_profiles.ContainsKey(candidate)) return candidate;
        }
        return $"{prefix} {DateTime.Now:HHmmss}";
    }

    // 主题感知笔刷与图标（避免给 Foreground 赋 null 导致图标不可见）

    private bool IsEffectiveDarkTheme()
    {
        var variant = Application.Current?.ActualThemeVariant ?? ActualThemeVariant;
        return variant == ThemeVariant.Dark;
    }

    private IBrush ResolvePrimaryTextBrush() =>
        IsEffectiveDarkTheme()
            ? new SolidColorBrush(Color.Parse("#FFF3F6FA"))
            : new SolidColorBrush(Color.Parse("#FF18181B"));

    private IBrush ResolveSecondaryTextBrush() =>
        IsEffectiveDarkTheme()
            ? new SolidColorBrush(Color.Parse("#FFB0B7C3"))
            : new SolidColorBrush(Color.Parse("#FF525866"));

    private IBrush ResolveAccentBrush()
    {
        var variant = Application.Current?.ActualThemeVariant ?? ActualThemeVariant;
        if (Application.Current?.TryFindResource("SystemAccentColor", variant, out var res) == true && res is Color c)
        {
            return new SolidColorBrush(c);
        }
        return new SolidColorBrush(Color.Parse("#FF38BDF8"));
    }

    private IBrush ResolveResourceBrush(string key, string fallbackHex)
    {
        var variant = Application.Current?.ActualThemeVariant ?? ActualThemeVariant;
        if (Application.Current?.TryFindResource(key, variant, out var res) == true && res is IBrush b)
        {
            return b;
        }
        return new SolidColorBrush(Color.Parse(fallbackHex));
    }

    private static Button CreateMiniChipAction(string glyph, string tip, bool enabled, IBrush foreground, Action onClick)
    {
        var btn = new Button
        {
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            IsEnabled = enabled,
            Opacity = enabled ? 1.0 : 0.35,
            Content = new TextBlock
            {
                Text = glyph,
                FontFamily = SuiteUiResources.FluentIconsFontFamily,
                FontSize = 12,
                Foreground = foreground,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        ToolTip.SetTip(btn, tip);
        btn.AddHandler(PointerPressedEvent, (_, e) => e.Handled = true, RoutingStrategies.Bubble);
        btn.Click += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return btn;
    }

    private static TextBlock CreateIconText(string glyph, double size) => new()
    {
        Text = glyph,
        FontFamily = SuiteUiResources.FluentIconsFontFamily,
        FontSize = size,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static string ResolveComponentGlyph(string id) => id switch
    {
        "select" => FluentIcons.CursorFilled,
        "pen" => FluentIcons.EditFilled,
        "quickColors" => FluentIcons.ColorFilled,
        "eraser" => FluentIcons.EraserFilled,
        "strokeEraser" => FluentIcons.EraserSegmentFilled,
        "clear" => FluentIcons.DeleteFilled,
        "clearAndMouse" => FluentIcons.DeleteDismissFilled,
        "lasso" => FluentIcons.SelectObjectFilled,
        "shapes" => FluentIcons.ShapesFilled,
        "undo" => FluentIcons.ArrowUndoFilled,
        "redo" => FluentIcons.ArrowRedoFilled,
        "freeze" => FluentIcons.WeatherSnowflakeFilled,
        "gesture" => FluentIcons.TapDoubleFilled,
        "exitPpt" => FluentIcons.ArrowExitFilled,
        "screenshot" => FluentIcons.ScreenshotFilled,
        "whiteboard" => FluentIcons.WhiteboardFilled,
        "booth" => FluentIcons.VideoFilled,
        "frandom" => FluentIcons.PeopleFilled,
        "quickPick" => FluentIcons.SparkleFilled,
        "timer" => FluentIcons.TimerFilled,
        "separator" => FluentIcons.LineHorizontal1Regular,
        "more" => FluentIcons.GridFilled,
        "fold" => FluentIcons.EyeOffFilled,
        _ => FluentIcons.GridFilled
    };
}
