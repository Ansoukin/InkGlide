using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.Suite.Ui.Icons;
using InkGlide.Core.Models;
using InkGlide.Desktop.Controls;

namespace InkGlide.Desktop.Views;

/// <summary>
/// 首页仪表盘：支持卡片编辑、拖拽换位与布局持久化。
/// </summary>
public sealed partial class SettingsWindow
{
    private sealed record DashboardCardMeta(
        string Id,
        string Title,
        string Description,
        string IconGlyph);

    private sealed class EditableCardSlot
    {
        public required string CardId { get; init; }
        public required Border CardBorder { get; init; }
        public required Grid SlotGrid { get; init; }
        public required Grid RowGrid { get; init; }
        public required TranslateTransform DragTranslate { get; init; }
        public required RotateTransform WiggleRotate { get; init; }
        public required ScaleTransform LiftScale { get; init; }
        public required double PhaseRad { get; init; }
        public required double SpeedRadPerSec { get; init; }
        public double SqueezeFromX { get; set; }
        public double SqueezeFromY { get; set; }
        public double SqueezeTargetX { get; set; }
        public double SqueezeTargetY { get; set; }
        public TimeSpan? SqueezeStartTime { get; set; }
        public bool IsSqueezing { get; set; }
    }

    private static readonly IReadOnlyList<DashboardCardMeta> DashboardCardCatalog =
    [
        new("quick_toolbar", "桌面批注栏", "快捷展开或收拢桌面批注栏", FluentIcons.TargetRegular),
        new("quick_ppt", "PPT 放映联动", "开关全屏幻灯片自动联动", FluentIcons.SlideTextRegular),
        new("teaching_hub", "教学工具", "白板、展台、点名与计时一键直达", FluentIcons.AppsRegular),
        new("render_health", "画布渲染健康", "实时负载刻度圆环与帧率监测", FluentIcons.GaugeRegular),
        new("linkage_status", "ClassFabric 协同", "联机状态、课表同步与快速提醒测试", FluentIcons.PlugConnectedRegular),
        new("frandom_summary", "课堂点名", "名册数、在册人数与累计点名统计", FluentIcons.PeopleRegular),
        new("toolbar_preset", "外观方案", "当前批注栏布局方案与默认白板预览", FluentIcons.ColorRegular),
        new("classroom_activity", "课堂统计", "今日板书笔画、活跃时长与点名概览", FluentIcons.DataPieRegular)
    ];

    private sealed class CardReorderAnimItem
    {
        public required EditableCardSlot Slot { get; init; }
        public required double FromX { get; init; }
        public required double FromY { get; init; }
        public required double FromScale { get; init; }
        public required bool IsDroppedCard { get; init; }
    }

    private readonly List<EditableCardSlot> _editableCardSlots = [];
    private Dictionary<string, (Point TopLeft, double Scale)>? _pendingFlipOrigins;
    private string? _pendingDroppedCardId;
    private readonly List<CardReorderAnimItem> _activeReorderAnims = [];
    private TimeSpan? _reorderAnimStartTime;
    private bool _reorderAnimRunning;
    private string? _draggingCardId;
    private Point _dragStartPoint;
    private bool _dragMovedBeyondThreshold;
    private List<Rect> _dragSlotRects = [];
    private List<string> _dragVirtualOrder = [];
    private Dictionary<string, int> _dragOriginalIndexMap = new(StringComparer.Ordinal);
    private bool _liveSqueezeLoopRunning;

    private bool _wiggleLoopRunning;
    private TimeSpan? _wiggleStartTime;

    private void BuildDashboardPage(StackPanel host, StackPanel headerActions)
    {
        _editableCardSlots.Clear();
        _draggingCardId = null;
        _dragMovedBeyondThreshold = false;
        _dragSlotRects.Clear();
        _dragVirtualOrder.Clear();
        _dragOriginalIndexMap.Clear();
        _liveSqueezeLoopRunning = false;

        BuildDashboardHeaderActions(headerActions);

        var cardIds = GetActiveDashboardCardIds();

        if (cardIds.Count == 0)
        {
            host.Children.Add(CreateBentoCardShell(new StackPanel
            {
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 12),
                Children =
                {
                    CreateIconText(FluentIcons.AppsAddInRegular, 26, ResolveSecondaryTextBrush()),
                    new TextBlock
                    {
                        Text = "首页当前没有固定卡片",
                        FontSize = 15,
                        FontWeight = FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    new TextBlock
                    {
                        Text = _isDashboardEditMode ? "点击下方「可添加」卡片即可放回首页。" : "点击右上角编辑按钮可自由添加与排序卡片。",
                        FontSize = 12.5,
                        Foreground = ResolveSecondaryTextBrush(),
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                }
            }));
        }
        else
        {
            // 预留上/右内边距供右上角移除角标完整显示，避免被 ScrollViewer 裁切
            for (var i = 0; i < cardIds.Count; i += 2)
            {
                var rowGrid = new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,*"),
                    ColumnSpacing = 14,
                    Margin = new Thickness(0, _isDashboardEditMode ? 8 : 1, _isDashboardEditMode ? 10 : 0, 2),
                    ClipToBounds = false,
                    ZIndex = 1
                };

                rowGrid.Children.Add(SetCol(BuildEditableDashboardSlot(cardIds[i], i, rowGrid), 0));

                if (i + 1 < cardIds.Count)
                {
                    rowGrid.Children.Add(SetCol(BuildEditableDashboardSlot(cardIds[i + 1], i + 1, rowGrid), 1));
                }

                host.Children.Add(rowGrid);
            }
        }

        if (_isDashboardEditMode)
        {
            BuildInlineAddableSection(host, cardIds);
            StartDashboardWiggleLoop();
        }
        else
        {
            StopDashboardWiggleLoop();
        }

        if (_pendingFlipOrigins is not null)
        {
            ScheduleFlipReorderPlayback();
        }
    }

    private void BuildDashboardHeaderActions(StackPanel headerActions)
    {
        if (!_isDashboardEditMode)
        {
            var editBtn = new Button
            {
                Padding = new Thickness(12, 6),
                CornerRadius = new CornerRadius(6),
                Content = CreateIconLabel(FluentIcons.EditRegular, "编辑卡片", 13.5)
            };
            editBtn.Click += (_, _) =>
            {
                _isDashboardEditMode = true;
                RenderCurrentPage();
            };
            headerActions.Children.Add(editBtn);
            return;
        }

        var activeIds = GetActiveDashboardCardIds();
        var isDefault = activeIds.SequenceEqual(InkGlideSettings.DefaultDashboardCardIds, StringComparer.Ordinal);
        if (!isDefault)
        {
            var resetBtn = new Button
            {
                Padding = new Thickness(10, 6),
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = new TextBlock
                {
                    Text = "恢复默认",
                    FontSize = 12.5,
                    Foreground = ResolveSecondaryTextBrush()
                }
            };
            resetBtn.Click += (_, _) => SaveDashboardCardIds([.. InkGlideSettings.DefaultDashboardCardIds]);
            headerActions.Children.Add(resetBtn);
        }

        var doneBtn = new Button
        {
            Width = 36,
            Height = 36,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(18),
            Classes = { "accent" },
            Content = CreateIconText(FluentIcons.CheckmarkRegular, 15, Brushes.White)
        };
        ToolTip.SetTip(doneBtn, "完成编辑");
        doneBtn.Click += (_, _) =>
        {
            _isDashboardEditMode = false;
            StopDashboardWiggleLoop();
            RenderCurrentPage();
        };
        headerActions.Children.Add(doneBtn);
    }

    private void BuildInlineAddableSection(StackPanel host, List<string> activeCardIds)
    {
        var activeSet = activeCardIds.ToHashSet(StringComparer.Ordinal);
        var missing = DashboardCardCatalog.Where(c => !activeSet.Contains(c.Id)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        host.Children.Add(new TextBlock
        {
            Text = "可添加",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Foreground = ResolveSecondaryTextBrush(),
            Margin = new Thickness(2, 12, 0, 2)
        });

        for (var i = 0; i < missing.Count; i += 2)
        {
            var rowGrid = new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("*,*"),
                ColumnSpacing = 14,
                Margin = new Thickness(0, 0, 10, 2)
            };

            rowGrid.Children.Add(SetCol(BuildAddableCardItem(missing[i]), 0));
            if (i + 1 < missing.Count)
            {
                rowGrid.Children.Add(SetCol(BuildAddableCardItem(missing[i + 1]), 1));
            }
            host.Children.Add(rowGrid);
        }
    }

    private Border BuildAddableCardItem(DashboardCardMeta meta)
    {
        var capturedId = meta.Id;
        var addBtn = new Button
        {
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15),
            Background = ResolveSubtleSurfaceBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Content = CreateIconText(FluentIcons.AddRegular, 14, ResolveAccentTextBrush())
        };
        ToolTip.SetTip(addBtn, $"添加「{meta.Title}」");
        addBtn.Click += (_, _) =>
        {
            var next = GetActiveDashboardCardIds();
            if (!next.Contains(capturedId, StringComparer.Ordinal))
            {
                next.Add(capturedId);
                SaveDashboardCardIds(next);
            }
        };

        var iconBox = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(6),
            Background = ResolveSubtleSurfaceBrush(),
            Child = CreateIconText(meta.IconGlyph, 16, ResolvePrimaryTextBrush())
        };

        return CreateBentoCardShell(new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("Auto,12,*,10,Auto"),
            Children =
            {
                iconBox,
                SetCol(new StackPanel
                {
                    Spacing = 2,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = meta.Title, FontSize = 13.5, FontWeight = FontWeight.SemiBold },
                        new TextBlock
                        {
                            Text = meta.Description,
                            FontSize = 11.5,
                            Foreground = ResolveSecondaryTextBrush(),
                            TextTrimming = TextTrimming.CharacterEllipsis
                        }
                    }
                }, 2),
                SetCol(addBtn, 4)
            }
        });
    }

    private List<string> GetActiveDashboardCardIds()
    {
        var list = CurrentSettings.DashboardCardIds;
        if (list is null)
        {
            return [.. InkGlideSettings.DefaultDashboardCardIds];
        }

        var valid = DashboardCardCatalog.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        return list.Where(valid.Contains).Distinct(StringComparer.Ordinal).ToList();
    }

    private void SaveDashboardCardIds(List<string> nextIds)
    {
        SaveSetting("general.dashboardCardIds", m => m.DashboardCardIds = nextIds, rebuildPage: true);
    }

    private void CommitReorderedDashboardCards(
        List<string> nextOrder,
        string droppedCardId,
        Dictionary<string, (Point TopLeft, double Scale)>? flipOrigins = null)
    {
        var current = GetActiveDashboardCardIds();
        if (current.SequenceEqual(nextOrder, StringComparer.Ordinal))
        {
            return;
        }

        if (flipOrigins is not null && CurrentSettings.AnimationsEnabled)
        {
            _pendingFlipOrigins = flipOrigins;
            _pendingDroppedCardId = droppedCardId;
        }

        SaveDashboardCardIds(nextOrder);
    }

    private void TriggerLiveSqueezeAnimations(string draggedCardId)
    {
        var anyChanged = false;
        foreach (var candidate in _editableCardSlots)
        {
            if (string.Equals(candidate.CardId, draggedCardId, StringComparison.Ordinal))
            {
                continue;
            }

            if (!_dragOriginalIndexMap.TryGetValue(candidate.CardId, out var origIdx))
            {
                continue;
            }

            var virtualIdx = _dragVirtualOrder.IndexOf(candidate.CardId);
            if (virtualIdx < 0 || virtualIdx >= _dragSlotRects.Count || origIdx >= _dragSlotRects.Count)
            {
                continue;
            }

            var desiredX = _dragSlotRects[virtualIdx].X - _dragSlotRects[origIdx].X;
            var desiredY = _dragSlotRects[virtualIdx].Y - _dragSlotRects[origIdx].Y;

            if (Math.Abs(candidate.SqueezeTargetX - desiredX) > 0.5 ||
                Math.Abs(candidate.SqueezeTargetY - desiredY) > 0.5)
            {
                if (!CurrentSettings.AnimationsEnabled)
                {
                    candidate.DragTranslate.X = desiredX;
                    candidate.DragTranslate.Y = desiredY;
                    candidate.SqueezeTargetX = desiredX;
                    candidate.SqueezeTargetY = desiredY;
                    candidate.IsSqueezing = false;
                    continue;
                }

                candidate.SqueezeFromX = candidate.DragTranslate.X;
                candidate.SqueezeFromY = candidate.DragTranslate.Y;
                candidate.SqueezeTargetX = desiredX;
                candidate.SqueezeTargetY = desiredY;
                candidate.SqueezeStartTime = null;
                candidate.IsSqueezing = true;
                anyChanged = true;
            }
        }

        if (anyChanged && !_liveSqueezeLoopRunning)
        {
            _liveSqueezeLoopRunning = true;
            TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnLiveSqueezeFrame);
        }
    }

    private void OnLiveSqueezeFrame(TimeSpan frameTime)
    {
        if (!_liveSqueezeLoopRunning || string.IsNullOrEmpty(_draggingCardId))
        {
            _liveSqueezeLoopRunning = false;
            return;
        }

        const double durationMs = 240.0;
        var stillAnimating = false;

        foreach (var candidate in _editableCardSlots)
        {
            if (!candidate.IsSqueezing || string.Equals(candidate.CardId, _draggingCardId, StringComparison.Ordinal))
            {
                continue;
            }

            candidate.SqueezeStartTime ??= frameTime;
            var t = Math.Clamp((frameTime - candidate.SqueezeStartTime.Value).TotalMilliseconds / durationMs, 0.0, 1.0);
            var eased = EvaluateEaseOutQuinticBezier(t);
            candidate.DragTranslate.X = candidate.SqueezeFromX + (candidate.SqueezeTargetX - candidate.SqueezeFromX) * eased;
            candidate.DragTranslate.Y = candidate.SqueezeFromY + (candidate.SqueezeTargetY - candidate.SqueezeFromY) * eased;

            if (t >= 1.0)
            {
                candidate.DragTranslate.X = candidate.SqueezeTargetX;
                candidate.DragTranslate.Y = candidate.SqueezeTargetY;
                candidate.IsSqueezing = false;
            }
            else
            {
                stillAnimating = true;
            }
        }

        if (stillAnimating)
        {
            TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnLiveSqueezeFrame);
        }
        else
        {
            _liveSqueezeLoopRunning = false;
        }
    }

    private void ScheduleFlipReorderPlayback()
    {
        var origins = _pendingFlipOrigins;
        var droppedId = _pendingDroppedCardId;
        _pendingFlipOrigins = null;
        _pendingDroppedCardId = null;
        if (origins is null || origins.Count == 0)
        {
            return;
        }

        // 等待新网格完成一帧布局后读取目标坐标，执行 FLIP（First-Last-Invert-Play）平滑落位动画
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _activeReorderAnims.Clear();
            foreach (var slot in _editableCardSlots)
            {
                if (!origins.TryGetValue(slot.CardId, out var origin))
                {
                    continue;
                }

                var newPos = slot.SlotGrid.TranslatePoint(new Point(0, 0), PageBodyPanel);
                if (newPos is not { } np)
                {
                    continue;
                }

                var dx = origin.TopLeft.X - np.X;
                var dy = origin.TopLeft.Y - np.Y;
                if (Math.Abs(dx) < 0.5 && Math.Abs(dy) < 0.5 && Math.Abs(origin.Scale - 1.0) < 0.005)
                {
                    continue;
                }

                var isDropped = string.Equals(slot.CardId, droppedId, StringComparison.Ordinal);
                slot.DragTranslate.X = dx;
                slot.DragTranslate.Y = dy;
                slot.LiftScale.ScaleX = origin.Scale;
                slot.LiftScale.ScaleY = origin.Scale;
                if (isDropped)
                {
                    slot.RowGrid.ZIndex = 90;
                    slot.SlotGrid.ZIndex = 90;
                }

                _activeReorderAnims.Add(new CardReorderAnimItem
                {
                    Slot = slot,
                    FromX = dx,
                    FromY = dy,
                    FromScale = origin.Scale,
                    IsDroppedCard = isDropped
                });
            }

            if (_activeReorderAnims.Count > 0)
            {
                _reorderAnimStartTime = null;
                if (!_reorderAnimRunning)
                {
                    _reorderAnimRunning = true;
                    TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnReorderAnimFrame);
                }
            }
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void OnReorderAnimFrame(TimeSpan frameTime)
    {
        if (!_reorderAnimRunning || _activeReorderAnims.Count == 0)
        {
            _reorderAnimRunning = false;
            return;
        }

        _reorderAnimStartTime ??= frameTime;
        const double durationMs = 285.0;
        var t = Math.Clamp((frameTime - _reorderAnimStartTime.Value).TotalMilliseconds / durationMs, 0.0, 1.0);
        // CubicBezier(0.22, 1.0, 0.36, 1.0) 平滑减速曲线
        var eased = EvaluateEaseOutQuinticBezier(t);
        var remain = 1.0 - eased;

        foreach (var item in _activeReorderAnims)
        {
            item.Slot.DragTranslate.X = item.FromX * remain;
            item.Slot.DragTranslate.Y = item.FromY * remain;
            var sc = 1.0 + (item.FromScale - 1.0) * remain;
            item.Slot.LiftScale.ScaleX = sc;
            item.Slot.LiftScale.ScaleY = sc;
        }

        if (t >= 1.0)
        {
            foreach (var item in _activeReorderAnims)
            {
                item.Slot.DragTranslate.X = 0;
                item.Slot.DragTranslate.Y = 0;
                item.Slot.LiftScale.ScaleX = 1.0;
                item.Slot.LiftScale.ScaleY = 1.0;
                item.Slot.RowGrid.ZIndex = 1;
                item.Slot.SlotGrid.ZIndex = 1;
            }

            _activeReorderAnims.Clear();
            _reorderAnimRunning = false;
            return;
        }

        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnReorderAnimFrame);
    }

    private static double EvaluateEaseOutQuinticBezier(double x)
    {
        if (x <= 0) return 0;
        if (x >= 1) return 1;
        // 求解 CubicBezier(0.22, 1.0, 0.36, 1.0) 参数 u
        var lo = 0.0;
        var hi = 1.0;
        for (var i = 0; i < 10; i++)
        {
            var mid = (lo + hi) * 0.5;
            var inv = 1.0 - mid;
            var bx = 3 * inv * inv * mid * 0.22 + 3 * inv * mid * mid * 0.36 + mid * mid * mid;
            if (bx < x) lo = mid; else hi = mid;
        }

        var u = (lo + hi) * 0.5;
        var uInv = 1.0 - u;
        return 3 * uInv * uInv * u * 1.0 + 3 * uInv * u * u * 1.0 + u * u * u;
    }

    private void RemoveDashboardCard(string cardId)
    {
        var list = GetActiveDashboardCardIds();
        if (list.Remove(cardId))
        {
            SaveDashboardCardIds(list);
        }
    }

    private Control BuildEditableDashboardSlot(string cardId, int index, Grid rowGrid)
    {
        var innerCard = BuildDashboardCardContent(cardId);

        if (!_isDashboardEditMode)
        {
            return innerCard;
        }

        var dragTranslate = new TranslateTransform(0, 0);
        var wiggleRotate = new RotateTransform(0);
        var liftScale = new ScaleTransform(1, 1);
        var transformGroup = new TransformGroup();
        transformGroup.Children.Add(liftScale);
        transformGroup.Children.Add(wiggleRotate);
        transformGroup.Children.Add(dragTranslate);

        var container = new Grid
        {
            ClipToBounds = false,
            ZIndex = 1,
            RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            RenderTransform = transformGroup,
            Cursor = new Cursor(StandardCursorType.Hand)
        };

        if (innerCard.Child is Control contentRoot)
        {
            contentRoot.IsHitTestVisible = false;
        }

        container.Children.Add(innerCard);

        // 仅保留右上角半探出式移除角标
        var removeBtn = new Button
        {
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(11),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -6, -6, 0),
            Background = new SolidColorBrush(IsDarkTheme ? Color.Parse("#FF3C3C3C") : Color.Parse("#FFE6E6E6")),
            BorderBrush = new SolidColorBrush(IsDarkTheme ? Color.Parse("#24FFFFFF") : Color.Parse("#1C000000")),
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Arrow),
            Content = CreateIconText(
                FluentIcons.SubtractRegular,
                11,
                new SolidColorBrush(IsDarkTheme ? Color.Parse("#FFF87171") : Color.Parse("#FFDC2626")))
        };
        ToolTip.SetTip(removeBtn, "移除卡片");
        removeBtn.Click += (_, _) => RemoveDashboardCard(cardId);
        container.Children.Add(removeBtn);

        var slot = new EditableCardSlot
        {
            CardId = cardId,
            CardBorder = innerCard,
            SlotGrid = container,
            RowGrid = rowGrid,
            DragTranslate = dragTranslate,
            WiggleRotate = wiggleRotate,
            LiftScale = liftScale,
            PhaseRad = (index * 1.17) % (Math.PI * 2),
            SpeedRadPerSec = 17.5 + (index % 3) * 1.6
        };
        _editableCardSlots.Add(slot);

        container.PointerPressed += (_, e) =>
        {
            if (!_isDashboardEditMode || !e.GetCurrentPoint(container).Properties.IsLeftButtonPressed)
            {
                return;
            }

            if (e.Source is Control src && IsDescendantOf(src, removeBtn))
            {
                return;
            }

            _draggingCardId = cardId;
            _dragMovedBeyondThreshold = false;
            _dragStartPoint = e.GetPosition(PageBodyPanel);
            e.Pointer.Capture(container);
            e.Handled = true;
        };

        container.PointerMoved += (_, e) =>
        {
            if (!_isDashboardEditMode || !string.Equals(_draggingCardId, cardId, StringComparison.Ordinal))
            {
                return;
            }

            var posInBody = e.GetPosition(PageBodyPanel);
            var dx = posInBody.X - _dragStartPoint.X;
            var dy = posInBody.Y - _dragStartPoint.Y;

            if (!_dragMovedBeyondThreshold)
            {
                if (dx * dx + dy * dy < 36)
                {
                    return;
                }

                _dragMovedBeyondThreshold = true;
                _dragSlotRects.Clear();
                _dragVirtualOrder.Clear();
                _dragOriginalIndexMap.Clear();

                for (var idx = 0; idx < _editableCardSlots.Count; idx++)
                {
                    var sItem = _editableCardSlots[idx];
                    sItem.SqueezeFromX = 0;
                    sItem.SqueezeFromY = 0;
                    sItem.SqueezeTargetX = 0;
                    sItem.SqueezeTargetY = 0;
                    sItem.IsSqueezing = false;
                    sItem.DragTranslate.X = 0;
                    sItem.DragTranslate.Y = 0;

                    var tl = sItem.SlotGrid.TranslatePoint(new Point(0, 0), PageBodyPanel) ?? new Point(0, 0);
                    _dragSlotRects.Add(new Rect(tl, sItem.SlotGrid.Bounds.Size));
                    _dragVirtualOrder.Add(sItem.CardId);
                    _dragOriginalIndexMap[sItem.CardId] = idx;
                }

                slot.WiggleRotate.Angle = 0;
                slot.LiftScale.ScaleX = 1.03;
                slot.LiftScale.ScaleY = 1.03;
                slot.RowGrid.ZIndex = 100;
                slot.SlotGrid.ZIndex = 100;
                innerCard.BoxShadow = BoxShadows.Parse(IsDarkTheme ? "0 18 38 0 #70000000" : "0 14 32 0 #38000000");
                innerCard.BorderBrush = ResolveAccentBrush();
                innerCard.BorderThickness = new Thickness(1.5);
            }

            slot.DragTranslate.X = dx;
            slot.DragTranslate.Y = dy;

            if (!_dragOriginalIndexMap.TryGetValue(cardId, out var origSlotIdx) || origSlotIdx >= _dragSlotRects.Count)
            {
                return;
            }

            var draggedCenter = new Point(
                _dragSlotRects[origSlotIdx].Center.X + dx,
                _dragSlotRects[origSlotIdx].Center.Y + dy);

            var hitSlotIndex = -1;
            for (var k = 0; k < _dragSlotRects.Count; k++)
            {
                if (_dragSlotRects[k].Contains(draggedCenter))
                {
                    hitSlotIndex = k;
                    break;
                }
            }

            if (hitSlotIndex < 0)
            {
                // 指针移至两列间隙时按最近槽位中心判定，防止滞留空档
                var bestDist = double.MaxValue;
                for (var k = 0; k < _dragSlotRects.Count; k++)
                {
                    var c = _dragSlotRects[k].Center;
                    var distSq = (c.X - draggedCenter.X) * (c.X - draggedCenter.X) +
                                 (c.Y - draggedCenter.Y) * (c.Y - draggedCenter.Y);
                    if (distSq < bestDist)
                    {
                        bestDist = distSq;
                        hitSlotIndex = k;
                    }
                }
            }

            var curVirtualIdx = _dragVirtualOrder.IndexOf(cardId);
            if (hitSlotIndex >= 0 && curVirtualIdx >= 0 && hitSlotIndex != curVirtualIdx)
            {
                _dragVirtualOrder.RemoveAt(curVirtualIdx);
                _dragVirtualOrder.Insert(hitSlotIndex, cardId);
                TriggerLiveSqueezeAnimations(cardId);
            }
        };

        void FinishDrag(PointerEventArgs? args, bool commitDrop)
        {
            if (!string.Equals(_draggingCardId, cardId, StringComparison.Ordinal))
            {
                return;
            }

            var wasDragged = _dragMovedBeyondThreshold;
            var nextOrder = commitDrop && wasDragged ? _dragVirtualOrder.ToList() : null;
            var currentOrder = GetActiveDashboardCardIds();
            var orderChanged = nextOrder is not null &&
                               nextOrder.Count == currentOrder.Count &&
                               !nextOrder.SequenceEqual(currentOrder, StringComparer.Ordinal);

            Dictionary<string, (Point TopLeft, double Scale)>? flipOrigins = null;
            if (orderChanged)
            {
                flipOrigins = new Dictionary<string, (Point, double)>(StringComparer.Ordinal);
                for (var idx = 0; idx < _editableCardSlots.Count; idx++)
                {
                    var sItem = _editableCardSlots[idx];
                    var origTopLeft = idx < _dragSlotRects.Count
                        ? _dragSlotRects[idx].TopLeft
                        : (sItem.SlotGrid.TranslatePoint(new Point(0, 0), PageBodyPanel) ?? new Point(0, 0));
                    var isDragged = string.Equals(sItem.CardId, cardId, StringComparison.Ordinal);
                    flipOrigins[sItem.CardId] = (
                        new Point(origTopLeft.X + sItem.DragTranslate.X, origTopLeft.Y + sItem.DragTranslate.Y),
                        isDragged ? sItem.LiftScale.ScaleX : 1.0);
                }
            }

            var cancelFromX = slot.DragTranslate.X;
            var cancelFromY = slot.DragTranslate.Y;
            var cancelFromScale = slot.LiftScale.ScaleX;

            _draggingCardId = null;
            _dragMovedBeyondThreshold = false;
            _liveSqueezeLoopRunning = false;
            _dragSlotRects.Clear();
            _dragVirtualOrder.Clear();
            _dragOriginalIndexMap.Clear();

            if (args is not null && ReferenceEquals(args.Pointer.Captured, container))
            {
                args.Pointer.Capture(null);
            }

            innerCard.BoxShadow = ResolveCardElevationShadow();
            innerCard.BorderBrush = ResolveCardStrokeBrush();
            innerCard.BorderThickness = new Thickness(1.0);

            if (orderChanged && nextOrder is not null)
            {
                slot.DragTranslate.X = 0;
                slot.DragTranslate.Y = 0;
                slot.LiftScale.ScaleX = 1.0;
                slot.LiftScale.ScaleY = 1.0;
                slot.RowGrid.ZIndex = 1;
                slot.SlotGrid.ZIndex = 1;
                CommitReorderedDashboardCards(nextOrder, cardId, flipOrigins);
                return;
            }

            // 未发生顺序变化时将浮起卡片与已挤开的兄弟卡片统一缓动回位
            _activeReorderAnims.Clear();
            foreach (var sItem in _editableCardSlots)
            {
                sItem.IsSqueezing = false;
                var fx = string.Equals(sItem.CardId, cardId, StringComparison.Ordinal) ? cancelFromX : sItem.DragTranslate.X;
                var fy = string.Equals(sItem.CardId, cardId, StringComparison.Ordinal) ? cancelFromY : sItem.DragTranslate.Y;
                var fScale = string.Equals(sItem.CardId, cardId, StringComparison.Ordinal) ? cancelFromScale : 1.0;

                if (CurrentSettings.AnimationsEnabled &&
                    (Math.Abs(fx) > 0.5 || Math.Abs(fy) > 0.5 || Math.Abs(fScale - 1.0) > 0.005))
                {
                    _activeReorderAnims.Add(new CardReorderAnimItem
                    {
                        Slot = sItem,
                        FromX = fx,
                        FromY = fy,
                        FromScale = fScale,
                        IsDroppedCard = string.Equals(sItem.CardId, cardId, StringComparison.Ordinal)
                    });
                }
                else
                {
                    sItem.DragTranslate.X = 0;
                    sItem.DragTranslate.Y = 0;
                    sItem.LiftScale.ScaleX = 1.0;
                    sItem.LiftScale.ScaleY = 1.0;
                    sItem.RowGrid.ZIndex = 1;
                    sItem.SlotGrid.ZIndex = 1;
                }
            }

            if (_activeReorderAnims.Count > 0)
            {
                _reorderAnimStartTime = null;
                if (!_reorderAnimRunning)
                {
                    _reorderAnimRunning = true;
                    TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnReorderAnimFrame);
                }
            }
        }

        container.PointerReleased += (_, e) =>
        {
            FinishDrag(e, commitDrop: true);
            e.Handled = true;
        };

        container.PointerCaptureLost += (_, _) => FinishDrag(null, commitDrop: false);

        return container;
    }

    private void StartDashboardWiggleLoop()
    {
        if (_wiggleLoopRunning || !CurrentSettings.AnimationsEnabled)
        {
            return;
        }

        _wiggleLoopRunning = true;
        _wiggleStartTime = null;
        RequestNextWiggleFrame();
    }

    private void StopDashboardWiggleLoop()
    {
        _wiggleLoopRunning = false;
        _wiggleStartTime = null;
        _liveSqueezeLoopRunning = false;
        _reorderAnimRunning = false;
        _activeReorderAnims.Clear();
        foreach (var slot in _editableCardSlots)
        {
            slot.IsSqueezing = false;
            slot.WiggleRotate.Angle = 0;
            slot.DragTranslate.X = 0;
            slot.DragTranslate.Y = 0;
            slot.LiftScale.ScaleX = 1.0;
            slot.LiftScale.ScaleY = 1.0;
        }
    }

    private void RequestNextWiggleFrame()
    {
        if (!_wiggleLoopRunning) return;
        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(OnWiggleFrame);
    }

    private void OnWiggleFrame(TimeSpan frameTime)
    {
        if (!_wiggleLoopRunning || !_isDashboardEditMode || _editableCardSlots.Count == 0)
        {
            _wiggleLoopRunning = false;
            return;
        }

        _wiggleStartTime ??= frameTime;
        var elapsedSec = (frameTime - _wiggleStartTime.Value).TotalSeconds;

        foreach (var slot in _editableCardSlots)
        {
            if (_dragMovedBeyondThreshold && string.Equals(slot.CardId, _draggingCardId, StringComparison.Ordinal))
            {
                slot.WiggleRotate.Angle = 0;
                continue;
            }

            slot.WiggleRotate.Angle = Math.Sin(elapsedSec * slot.SpeedRadPerSec + slot.PhaseRad) * 0.55;
        }

        RequestNextWiggleFrame();
    }

    private static bool IsDescendantOf(Control source, Control ancestor)
    {
        StyledElement? cur = source;
        while (cur is not null)
        {
            if (ReferenceEquals(cur, ancestor)) return true;
            cur = cur.Parent;
        }
        return false;
    }

    private Border BuildDashboardCardContent(string cardId) => cardId switch
    {
        "quick_toolbar" => BuildQuickToolbarCard(),
        "quick_ppt" => BuildQuickPptCard(),
        "teaching_hub" => BuildTeachingHubCard(),
        "render_health" => BuildRenderHealthBentoCard(),
        "linkage_status" => BuildLinkageBentoCard(),
        "frandom_summary" => BuildFRandomSummaryBentoCard(),
        "toolbar_preset" => BuildToolbarPresetBentoCard(),
        "classroom_activity" => BuildClassroomActivityBentoCard(),
        _ => BuildQuickToolbarCard()
    };

    private Border CreateBentoCardShell(Control child, double minHeight = 0) => new()
    {
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(18, 15),
        MinHeight = minHeight,
        Background = ResolveCardBackgroundBrush(),
        BorderBrush = ResolveCardStrokeBrush(),
        BorderThickness = new Thickness(1),
        BoxShadow = ResolveCardElevationShadow(),
        Child = child
    };

    private Grid CreateBentoCardHeader(string iconGlyph, string title, Control? rightAccessory = null, Action? onOpen = null)
    {
        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                CreateIconText(iconGlyph, 15, ResolveSecondaryTextBrush()),
                new TextBlock
                {
                    Text = title,
                    FontSize = 13,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = ResolveSecondaryTextBrush(),
                    VerticalAlignment = VerticalAlignment.Center
                }
            }
        };

        var rightPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };

        if (rightAccessory is not null)
        {
            rightPanel.Children.Add(rightAccessory);
        }

        if (onOpen is not null)
        {
            var chevronBtn = new Button
            {
                Width = 26,
                Height = 26,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Content = CreateIconText(FluentIcons.ChevronRightRegular, 13, ResolveSecondaryTextBrush())
            };
            chevronBtn.Click += (_, _) => onOpen();
            rightPanel.Children.Add(chevronBtn);
        }

        var header = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
        header.Children.Add(left);
        header.Children.Add(SetCol(rightPanel, 1));
        return header;
    }

    // 1. 桌面批注栏开关卡
    private Border BuildQuickToolbarCard()
    {
        var isExpanded = App.CurrentApp.IsToolbarExpandedOnDesktop;
        var modeText = CurrentSettings.ToolbarMode == ToolbarMode.RadialBall ? "环形悬浮球" : "经典条状栏";

        var toggle = new ToggleSwitch
        {
            IsChecked = isExpanded,
            OnContent = string.Empty,
            OffContent = string.Empty,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        toggle.IsCheckedChanged += (_, _) =>
        {
            App.CurrentApp.SetToolbarDesktopExpanded(toggle.IsChecked == true);
            RenderCurrentPage();
        };

        var iconBadge = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Background = ResolveSubtleSurfaceBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            Child = CreateIconText(
                FluentIcons.TargetRegular,
                17,
                isExpanded ? ResolveAccentTextBrush() : ResolveSecondaryTextBrush())
        };

        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("Auto,12,*,Auto") };
        grid.Children.Add(iconBadge);
        grid.Children.Add(SetCol(new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "桌面批注栏", FontSize = 14, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = isExpanded ? $"已展开 · {modeText}" : $"已收拢 · {modeText}",
                    FontSize = 12,
                    Foreground = ResolveSecondaryTextBrush()
                }
            }
        }, 2));
        grid.Children.Add(SetCol(toggle, 3));

        return CreateBentoCardShell(grid);
    }

    // 2. PPT 放映联动开关卡
    private Border BuildQuickPptCard()
    {
        var enabled = CurrentSettings.PptEnabled;
        var ppt = App.CurrentApp.PptCoordinator.CurrentState;
        var statusLine = !enabled
            ? "已暂停"
            : (ppt.IsActive ? $"放映中 · 第 {ppt.CurrentPosition}/{ppt.TotalSlides} 页" : "自动感知全屏放映");

        var toggle = new ToggleSwitch
        {
            IsChecked = enabled,
            OnContent = string.Empty,
            OffContent = string.Empty,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        toggle.IsCheckedChanged += (_, _) =>
        {
            SaveSetting("ppt.enabled", m => m.PptEnabled = toggle.IsChecked == true, rebuildPage: true);
        };

        var iconBadge = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(8),
            Background = ResolveSubtleSurfaceBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            Child = CreateIconText(
                FluentIcons.SlideTextRegular,
                17,
                enabled ? ResolveAccentTextBrush() : ResolveSecondaryTextBrush())
        };

        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("Auto,12,*,Auto") };
        grid.Children.Add(iconBadge);
        grid.Children.Add(SetCol(new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "PPT 放映联动", FontSize = 14, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = statusLine,
                    FontSize = 12,
                    Foreground = ResolveSecondaryTextBrush(),
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            }
        }, 2));
        grid.Children.Add(SetCol(toggle, 3));

        return CreateBentoCardShell(grid);
    }

    // 3. 教学工具 2×2 直达卡
    private Border BuildTeachingHubCard()
    {
        var wbActive = App.CurrentApp.IsWhiteboardRunning;
        var boothActive = App.CurrentApp.IsBoothRunning;
        var frandomActive = App.CurrentApp.IsFRandomRunning;
        var timerActive = App.CurrentApp.IsTimerRunning;
        var activeCount = (wbActive ? 1 : 0) + (boothActive ? 1 : 0) + (frandomActive ? 1 : 0) + (timerActive ? 1 : 0);

        var pill = activeCount > 0
            ? CreateStatusPill($"{activeCount} 项运行中", Color.Parse("#FF10B981"))
            : CreateStatusPill("全部就绪", Color.Parse("#FF10B981"));

        var grid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*"),
            RowDefinitions = RowDefinitions.Parse("Auto,Auto"),
            ColumnSpacing = 8,
            RowSpacing = 8,
            Margin = new Thickness(0, 12, 0, 0)
        };

        grid.Children.Add(SetRow(SetCol(CreateToolQuickTile(FluentIcons.WhiteboardRegular, "自由白板", wbActive, () => App.CurrentApp.OpenWhiteboard()), 0), 0));
        grid.Children.Add(SetRow(SetCol(CreateToolQuickTile(FluentIcons.CameraRegular, "视频展台", boothActive, () => App.CurrentApp.OpenVideoBooth()), 1), 0));
        grid.Children.Add(SetRow(SetCol(CreateToolQuickTile(FluentIcons.PeopleRegular, "课堂点名", frandomActive, () => App.CurrentApp.ShowFRandomWindow("rollcall")), 0), 1));
        grid.Children.Add(SetRow(SetCol(CreateToolQuickTile(FluentIcons.TimerRegular, "课堂计时", timerActive, () => App.CurrentApp.ShowTimerMainWindow()), 1), 1));

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                CreateBentoCardHeader(FluentIcons.AppsRegular, "教学工具", pill),
                grid
            }
        }, minHeight: 156);
    }

    private Button CreateToolQuickTile(string iconGlyph, string title, bool isRunning, Action onClick)
    {
        var dot = new Border
        {
            Width = 6.5,
            Height = 6.5,
            CornerRadius = new CornerRadius(3.25),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Color.Parse("#FF10B981")),
            Opacity = isRunning ? 1.0 : 0.35
        };

        var iconHost = new Grid
        {
            Width = 26,
            Height = 26,
            Children =
            {
                new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = ResolveCardBackgroundBrush(),
                    BorderBrush = ResolveCardStrokeBrush(),
                    BorderThickness = new Thickness(1),
                    Child = CreateIconText(iconGlyph, 13.5, isRunning ? ResolveAccentTextBrush() : ResolvePrimaryTextBrush())
                },
                dot
            }
        };

        var btn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(10, 8),
            CornerRadius = new CornerRadius(6),
            Background = ResolveSubtleSurfaceBrush(),
            BorderBrush = ResolveCardStrokeBrush(),
            BorderThickness = new Thickness(1),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 9,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    iconHost,
                    new TextBlock
                    {
                        Text = title,
                        FontSize = 13,
                        FontWeight = FontWeight.Medium,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                }
            }
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    // 4. 画布渲染健康卡
    private Border BuildRenderHealthBentoCard()
    {
        var snap = App.CurrentApp.PerformanceTelemetry.GetSnapshot(CurrentSettings.PerformanceCanvasFps);

        _dashboardHealthDial = new SegmentedDialControl
        {
            Width = 86,
            Height = 86,
            SegmentCount = 36,
            Progress = Math.Clamp(snap.LoadPercent / 100.0, 0.0, 1.0),
            ActiveBrush = ResolveHealthAccentBrush(snap.LoadPercent),
            TrackBrush = ResolveDialTrackBrush(),
            PrimaryTextBrush = ResolvePrimaryTextBrush(),
            SecondaryTextBrush = ResolveSecondaryTextBrush(),
            CenterValueText = $"{snap.LoadPercent}%",
            CenterSubtitleText = snap.HealthBadgeText,
            VerticalAlignment = VerticalAlignment.Center
        };

        _dashboardHealthFpsText = new TextBlock
        {
            Text = $"{snap.AverageRenderFps:0}",
            FontSize = 28,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Bottom
        };

        _dashboardHealthSummaryText = new TextBlock
        {
            Text = $"FPS · {snap.MonitorRefreshRateHz} Hz",
            FontSize = 12.5,
            Foreground = ResolveSecondaryTextBrush(),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(6, 0, 0, 4)
        };

        var bodyGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
            Margin = new Thickness(0, 10, 0, 0),
            Children =
            {
                new StackPanel
                {
                    Spacing = 7,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0),
                    Children =
                    {
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Children = { _dashboardHealthFpsText, _dashboardHealthSummaryText }
                        },
                        new Border
                        {
                            CornerRadius = new CornerRadius(6),
                            Padding = new Thickness(8, 4),
                            HorizontalAlignment = HorizontalAlignment.Left,
                            Background = ResolveSubtleSurfaceBrush(),
                            Child = new TextBlock
                            {
                                Text = snap.ActiveBackendDescription,
                                FontSize = 11.5,
                                Foreground = ResolveSecondaryTextBrush(),
                                TextTrimming = TextTrimming.CharacterEllipsis
                            }
                        }
                    }
                },
                SetCol(_dashboardHealthDial, 1)
            }
        };

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                CreateBentoCardHeader(FluentIcons.GaugeRegular, "渲染健康", onOpen: () => NavigateToRoute("system", null)),
                bodyGrid
            }
        }, minHeight: 156);
    }

    // 5. ClassFabric 协同卡
    private Border BuildLinkageBentoCard()
    {
        var bus = App.CurrentApp.FabricBus;
        var isConnected = bus.IsConnected;
        var statusPill = isConnected
            ? CreateStatusPill("已联机", Color.Parse("#FF10B981"))
            : CreateStatusPill("本地运行", Color.Parse("#FF767676"));

        var primaryLabel = isConnected
            ? $"ClassFabric {bus.LatestHostSnapshot?.HostVersion}"
            : "独立本地运行";

        var testBtn = new Button
        {
            Content = CreateIconLabel(FluentIcons.FlashRegular, "测试提醒", 12),
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(6),
            IsEnabled = isConnected
        };
        testBtn.Click += async (_, _) =>
        {
            await bus.NotifyHostAsync("InkGlide 联机测试", "双向联机通信与拓展应用提醒工作正常。");
        };

        var bottomBar = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(11, 8),
            Margin = new Thickness(0, 10, 0, 0),
            Background = ResolveSubtleSurfaceBrush(),
            Child = new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                Children =
                {
                    new StackPanel
                    {
                        Spacing = 1,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = App.CurrentApp.Paths.GetStorageModeDisplayName(),
                                FontSize = 12.5,
                                FontWeight = FontWeight.Medium
                            },
                            new TextBlock
                            {
                                Text = isConnected ? "外观与课表实时同步" : "所有核心功能离线可用",
                                FontSize = 11.5,
                                Foreground = ResolveSecondaryTextBrush()
                            }
                        }
                    },
                    SetCol(testBtn, 1)
                }
            }
        };

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                CreateBentoCardHeader(FluentIcons.PlugConnectedRegular, "ClassFabric 协同", statusPill, () => NavigateToRoute("window", null)),
                new TextBlock
                {
                    Text = primaryLabel,
                    FontSize = 19,
                    FontWeight = FontWeight.SemiBold,
                    Margin = new Thickness(0, 6, 0, 0)
                },
                bottomBar
            }
        }, minHeight: 148);
    }

    // 6. 课堂点名汇总卡
    private Border BuildFRandomSummaryBentoCard()
    {
        var store = App.CurrentApp.FRandomStore;
        var activeRoster = store.GetActiveRoster();
        var activeCount = activeRoster.Students.Count(st => st.IsActive);
        var totalPicked = store.History.Sum(h => h.Items.Count);

        var statsGrid = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*,*"),
            Margin = new Thickness(0, 18, 0, 10)
        };

        (string Value, string Label)[] cols =
        [
            ($"{store.Rosters.Count}", "班级名册"),
            ($"{activeCount}", "在册人数"),
            ($"{totalPicked}", "累计点名")
        ];

        for (var i = 0; i < cols.Length; i++)
        {
            statsGrid.Children.Add(SetCol(new StackPanel
            {
                Spacing = 3,
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = cols[i].Value,
                        FontSize = 23,
                        FontWeight = FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center
                    },
                    new TextBlock
                    {
                        Text = cols[i].Label,
                        FontSize = 11.5,
                        Foreground = ResolveSecondaryTextBrush(),
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                }
            }, i));
        }

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                CreateBentoCardHeader(
                    FluentIcons.PeopleRegular,
                    "课堂点名",
                    CreateStatusPill(activeRoster.Name, Color.Parse("#FF0078D4"), showDot: false),
                    () => App.CurrentApp.ShowFRandomSettingsWindow("overview")),
                statsGrid
            }
        }, minHeight: 148);
    }

    // 7. 外观方案速览卡
    private Border BuildToolbarPresetBentoCard()
    {
        var s = CurrentSettings;
        var visibleCount = s.ToolbarVisibleTools.Count(id => !string.Equals(id, "separator", StringComparison.OrdinalIgnoreCase));
        var (bgName, bgHex) = s.WhiteboardDefaultBg switch
        {
            WhiteboardBackgroundPreset.PureWhite => ("纯净白板", "#FFF8FAFC"),
            WhiteboardBackgroundPreset.WarmEyeCare => ("护眼暖纸", "#FFF6EFE0"),
            WhiteboardBackgroundPreset.DeepDark => ("深邃暗夜", "#FF1A1A1A"),
            _ => ("墨绿黑板", "#FF1F4236")
        };

        var bottomRow = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8),
            Margin = new Thickness(0, 10, 0, 0),
            Background = ResolveSubtleSurfaceBrush(),
            Child = new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("Auto,10,*,Auto"),
                Children =
                {
                    new Border
                    {
                        Width = 26,
                        Height = 18,
                        CornerRadius = new CornerRadius(4),
                        Background = new SolidColorBrush(Color.Parse(bgHex)),
                        BorderBrush = ResolveCardStrokeBrush(),
                        BorderThickness = new Thickness(1),
                        VerticalAlignment = VerticalAlignment.Center
                    },
                    SetCol(new TextBlock
                    {
                        Text = bgName,
                        FontSize = 12.5,
                        FontWeight = FontWeight.Medium,
                        VerticalAlignment = VerticalAlignment.Center
                    }, 2),
                    SetCol(new TextBlock
                    {
                        Text = $"{s.ToolbarScale:0.00}× · {s.ToolbarOpacity:P0}",
                        FontSize = 11.5,
                        Foreground = ResolveSecondaryTextBrush(),
                        VerticalAlignment = VerticalAlignment.Center
                    }, 3)
                }
            }
        };

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                CreateBentoCardHeader(FluentIcons.ColorRegular, "外观方案", onOpen: () => NavigateToRoute("appearance", null)),
                new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"),
                    Margin = new Thickness(0, 6, 0, 0),
                    Children =
                    {
                        new TextBlock
                        {
                            Text = s.ToolbarActiveProfile,
                            FontSize = 18,
                            FontWeight = FontWeight.SemiBold,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            VerticalAlignment = VerticalAlignment.Center
                        },
                        SetCol(new TextBlock
                        {
                            Text = $"{visibleCount} 项工具",
                            FontSize = 12,
                            Foreground = ResolveSecondaryTextBrush(),
                            VerticalAlignment = VerticalAlignment.Center
                        }, 1)
                    }
                },
                bottomRow
            }
        }, minHeight: 138);
    }

    // 8. 课堂统计速览卡（联动真实本地统计引擎）
    private Border BuildClassroomActivityBentoCard()
    {
        var today = App.CurrentApp.UsageStats.GetDaySnapshot(DateOnly.FromDateTime(DateTime.Now));
        var activeText = today.ActiveSeconds > 0
            ? FormatDurationExact(today.ActiveSeconds)
            : $"{today.RollCalls} 次点名";

        var row = new Grid
        {
            ColumnDefinitions = ColumnDefinitions.Parse("*,*"),
            ColumnSpacing = 8,
            Margin = new Thickness(0, 12, 0, 0),
            Children =
            {
                SetCol(CreateStatMiniBox("今日笔画", $"{today.TotalStrokes:N0} 笔", Color.Parse("#FF0078D4")), 0),
                SetCol(CreateStatMiniBox("活跃授课", activeText, Color.Parse("#FF10B981")), 1)
            }
        };

        return CreateBentoCardShell(new StackPanel
        {
            Spacing = 2,
            Children =
            {
                CreateBentoCardHeader(FluentIcons.DataPieRegular, "课堂统计", onOpen: () => NavigateToRoute("statistics", null)),
                row
            }
        }, minHeight: 138);
    }

    private Border CreateStatMiniBox(string label, string value, Color dotColor) => new()
    {
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(11, 9),
        Background = ResolveSubtleSurfaceBrush(),
        Child = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new Border
                        {
                            Width = 6,
                            Height = 6,
                            CornerRadius = new CornerRadius(3),
                            Background = new SolidColorBrush(dotColor),
                            VerticalAlignment = VerticalAlignment.Center
                        },
                        new TextBlock
                        {
                            Text = label,
                            FontSize = 11.5,
                            Foreground = ResolveSecondaryTextBrush()
                        }
                    }
                },
                new TextBlock
                {
                    Text = value,
                    FontSize = 17,
                    FontWeight = FontWeight.SemiBold
                }
            }
        }
    };
}
