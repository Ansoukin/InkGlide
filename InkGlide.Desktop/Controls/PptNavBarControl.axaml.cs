using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ClassIsland.Suite.Ui;
using ClassIsland.Suite.Ui.Icons;

namespace InkGlide.Desktop.Controls;

public enum PptNavDirection
{
    LeftBottom = 0,
    RightBottom = 1,
    LeftSide = 2,
    RightSide = 3
}

/// <summary>
/// 放映翻页与页码选页一体化导航条，支持四方位布局、按压反馈、长按连翻与原地展开缩略图选页。
/// </summary>
public sealed partial class PptNavBarControl : UserControl
{
    private static readonly Geometry HArrowLeft = Geometry.Parse(
        "F0 M24,24z M0,0z M3.3994,12.9642C2.86687,12.4317,2.86687,11.5683,3.3994,11.0358L9.94485,4.49031C10.4774,3.95777 11.3408,3.95777 11.8733,4.49031 12.4059,5.02284 12.4059,5.88625 11.8733,6.41878L7.65575,10.6364 19.6364,10.6364C20.3895,10.6364 21,11.2469 21,12 21,12.7531 20.3895,13.3636 19.6364,13.3636L7.65575,13.3636 11.8733,17.5812C12.4059,18.1137 12.4059,18.9772 11.8733,19.5097 11.3408,20.0422 10.4774,20.0422 9.94485,19.5097L3.3994,12.9642z");

    private static readonly Geometry HArrowRight = Geometry.Parse(
        "F0 M24,24z M0,0z M20.6006,12.9642C21.1331,12.4317,21.1331,11.5683,20.6006,11.0358L14.0551,4.49031C13.5226,3.95777 12.6592,3.95777 12.1267,4.49031 11.5941,5.02284 11.5941,5.88625 12.1267,6.41878L16.3443,10.6364 4.36364,10.6364C3.61052,10.6364 3,11.2469 3,12 3,12.7531 3.61052,13.3636 4.36364,13.3636L16.3443,13.3636 12.1267,17.5812C11.5941,18.1137 11.5941,18.9772 12.1267,19.5097 12.6592,20.0422 13.5226,20.0422 14.0551,19.5097L20.6006,12.9642z");

    private static readonly Geometry VArrowUp = Geometry.Parse(
        "F0 M24,24z M0,0z M11.0357,3.3994C11.5682,2.86687,12.4316,2.86687,12.9641,3.3994L19.5096,9.94485C20.0421,10.4774 20.0421,11.3408 19.5096,11.8733 18.9771,12.4059 18.1137,12.4059 17.5811,11.8733L13.3635,7.65575 13.3635,19.6364C13.3635,20.3895 12.753,21 11.9999,21 11.2468,21 10.6363,20.3895 10.6363,19.6364L10.6363,7.65575 6.41869,11.8733C5.88616,12.4059 5.02275,12.4059 4.49022,11.8733 3.95769,11.3408 3.95769,10.4774 4.49022,9.94485L11.0357,3.3994z");

    private static readonly Geometry VArrowDown = Geometry.Parse(
        "F0 M24,24z M0,0z M11.0357,20.6006C11.5682,21.1331,12.4316,21.1331,12.9641,20.6006L19.5096,14.0551C20.0421,13.5226 20.0421,12.6592 19.5096,12.1267 18.9771,11.5941 18.1137,11.5941 17.5811,12.1267L13.3635,16.3443 13.3635,4.36364C13.3635,3.61052 12.753,3 11.9999,3 11.2468,3 10.6363,3.61052 10.6363,4.36364L10.6363,16.3443 6.41869,12.1267C5.88616,11.5941 5.02275,11.5941 4.49022,12.1267 3.95769,12.6592 3.95769,13.5226 4.49022,14.0551L11.0357,20.6006z");

    private readonly ScaleTransform _scaleTransform = new(1.0, 1.0);
    private readonly DispatcherTimer _holdStartTimer = new() { Interval = TimeSpan.FromMilliseconds(460) };
    private readonly DispatcherTimer _holdRepeatTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly Dictionary<int, (Border Card, Image ThumbImage, TextBlock PlaceholderText)> _previewRows = new();

    private PptNavDirection _direction = PptNavDirection.LeftBottom;
    private int _currentSlide = 1;
    private int _totalSlides = 1;
    private double _barScale = 1.0;
    private double _collapsedOpacity = 0.85;
    private bool _isDarkSurface;
    private bool _isPreviewExpanded;
    private bool _enablePageClick = true;
    private bool _enableLongPressContinuous = true;
    private int _holdDirection;
    private bool _holdFired;
    private bool _draggingSide;
    private double _dragStartScreenY;

    public PptNavDirection Direction
    {
        get => _direction;
        set
        {
            _direction = value;
            ApplyLayout();
        }
    }

    public bool IsPreviewExpanded
    {
        get => _isPreviewExpanded;
        set
        {
            if (_isPreviewExpanded == value) return;
            _isPreviewExpanded = value;
            PreviewPanel.IsVisible = value;
            ApplyRootOpacity();
            ApplyLayout();
            if (value)
            {
                RebuildPreviewItemsIfNeeded();
                HighlightCurrentPreviewRow();
            }
            PreviewExpandedChanged?.Invoke(this, value);
        }
    }

    public event Action? PreviousRequested;
    public event Action? NextRequested;
    public event Action<int>? SlideSelected;
    public event EventHandler<bool>? PreviewExpandedChanged;
    public event Action<double>? SideDragDeltaY;
    public event Action? SideDragCompleted;
    public event Action? UserInteracted;

    public PptNavBarControl()
    {
        InitializeComponent();
        ScaleHost.LayoutTransform = _scaleTransform;

        PreviewCloseGlyph.FontFamily = SuiteUiResources.FluentIconsFontFamily;
        PreviewCloseGlyph.Text = FluentIcons.DismissRegular;

        _holdStartTimer.Tick += (_, _) =>
        {
            _holdStartTimer.Stop();
            if (_holdDirection == 0 || !_enableLongPressContinuous) return;
            _holdFired = true;
            FireHoldStep();
            _holdRepeatTimer.Start();
        };

        _holdRepeatTimer.Tick += (_, _) =>
        {
            if (_holdDirection == 0)
            {
                _holdRepeatTimer.Stop();
                return;
            }
            FireHoldStep();
        };

        ApplySurfaceTheme(isDark: false);
        ApplyLayout();
    }

    public Control HitTestTarget => RootBorder;

    public void UpdatePage(int currentSlide, int totalSlides, string? presentationName = null)
    {
        var prevTotal = _totalSlides;
        _currentSlide = Math.Max(0, currentSlide);
        _totalSlides = Math.Max(0, totalSlides);

        if (_currentSlide > 0 && _totalSlides > 0)
        {
            PageNowText.Text = _currentSlide.ToString();
            PageTotalText.Text = $"/ {_totalSlides}";
        }
        else
        {
            PageNowText.Text = "?";
            PageTotalText.Text = "/ ?";
        }

        if (!string.IsNullOrWhiteSpace(presentationName))
        {
            PreviewHeaderText.Text = presentationName;
        }

        if (_isPreviewExpanded)
        {
            if (prevTotal != _totalSlides || _previewRows.Count == 0)
            {
                RebuildPreviewItemsIfNeeded();
            }
            HighlightCurrentPreviewRow();
        }
    }

    public void ResetPreviewCache()
    {
        _previewRows.Clear();
        PreviewItemsStack.Children.Clear();
    }

    public void SetSlideThumbnail(int slideNumber, Bitmap bitmap)
    {
        if (_previewRows.TryGetValue(slideNumber, out var row))
        {
            row.ThumbImage.Source = bitmap;
            row.ThumbImage.IsVisible = true;
            row.PlaceholderText.IsVisible = false;
        }
    }

    public void ApplyOptions(
        bool showPageNumber,
        bool isDarkSurface,
        double scale,
        double collapsedOpacity,
        bool enablePageClick,
        bool enableLongPressContinuous)
    {
        PageButtonBorder.IsVisible = showPageNumber;
        _enablePageClick = enablePageClick;
        _enableLongPressContinuous = enableLongPressContinuous;
        _barScale = Math.Clamp(scale, 0.60, 2.00);
        _scaleTransform.ScaleX = _barScale;
        _scaleTransform.ScaleY = _barScale;
        _collapsedOpacity = Math.Clamp(collapsedOpacity, 0.25, 1.0);

        ApplySurfaceTheme(isDarkSurface);
        ApplyRootOpacity();
        ApplyLayout();
    }

    public void SetIdleDimmed(bool dimmed)
    {
        if (_isPreviewExpanded)
        {
            OuterOpacityHost.Opacity = 1.0;
            return;
        }

        OuterOpacityHost.Opacity = dimmed
            ? Math.Max(0.42, _collapsedOpacity * 0.62)
            : _collapsedOpacity;
    }

    public void ApplySurfaceTheme(bool isDark)
    {
        _isDarkSurface = isDark;
        IBrush fg = isDark ? Brushes.White : new SolidColorBrush(Color.Parse("#FF27272A"));
        IBrush feedback = isDark ? Brushes.White : new SolidColorBrush(Color.Parse("#FF18181B"));
        var bg = new SolidColorBrush(isDark ? Color.Parse("#FF27272A") : Color.Parse("#FFF4F4F5"));
        var border = new SolidColorBrush(isDark ? Color.Parse("#FF52525B") : Color.Parse("#FFA1A1AA"));

        RootBorder.Background = bg;
        RootBorder.BorderBrush = border;
        PreviousArrowPath.Fill = fg;
        NextArrowPath.Fill = fg;
        PageNowText.Foreground = fg;
        PageTotalText.Foreground = fg;
        PreviewHeaderText.Foreground = fg;
        PreviewCloseGlyph.Foreground = fg;
        SideDragPill.Background = fg;

        PreviousFeedbackBorder.Background = feedback;
        NextFeedbackBorder.Background = feedback;
        PageFeedbackBorder.Background = feedback;

        HighlightCurrentPreviewRow();
    }

    private void ApplyRootOpacity()
    {
        OuterOpacityHost.Opacity = _isPreviewExpanded ? 1.0 : _collapsedOpacity;
    }

    private void ApplyLayout()
    {
        var isSide = _direction is PptNavDirection.LeftSide or PptNavDirection.RightSide;
        SideDragHandle.IsVisible = isSide;

        ButtonRow.Width = double.NaN;
        ButtonRow.Height = double.NaN;
        PreviewPanel.Width = double.NaN;
        PreviewPanel.MaxHeight = double.PositiveInfinity;

        switch (_direction)
        {
            case PptNavDirection.LeftBottom:
            case PptNavDirection.RightBottom:
                DockPanel.SetDock(PreviewPanel, Dock.Top);
                DockPanel.SetDock(ButtonRow, Dock.Bottom);
                ButtonRow.Orientation = Orientation.Horizontal;
                ButtonRow.Height = 50;
                ButtonRow.HorizontalAlignment = _direction == PptNavDirection.LeftBottom
                    ? HorizontalAlignment.Left
                    : HorizontalAlignment.Right;

                if (_isPreviewExpanded)
                {
                    PreviewPanel.Width = 276;
                    PreviewPanel.MaxHeight = Math.Max(220, 440 / _barScale);
                }

                PreviousArrowPath.Data = HArrowLeft;
                NextArrowPath.Data = HArrowRight;
                break;

            case PptNavDirection.LeftSide:
                DockPanel.SetDock(PreviewPanel, Dock.Right);
                DockPanel.SetDock(ButtonRow, Dock.Left);
                ButtonRow.Orientation = Orientation.Vertical;
                ButtonRow.Width = 50;
                ButtonRow.HorizontalAlignment = HorizontalAlignment.Left;
                PreviewPanel.Width = 248;
                PreviewPanel.MaxHeight = Math.Max(240, 460 / _barScale);
                PreviousArrowPath.Data = VArrowUp;
                NextArrowPath.Data = VArrowDown;
                break;

            case PptNavDirection.RightSide:
                DockPanel.SetDock(PreviewPanel, Dock.Left);
                DockPanel.SetDock(ButtonRow, Dock.Right);
                ButtonRow.Orientation = Orientation.Vertical;
                ButtonRow.Width = 50;
                ButtonRow.HorizontalAlignment = HorizontalAlignment.Right;
                PreviewPanel.Width = 248;
                PreviewPanel.MaxHeight = Math.Max(240, 460 / _barScale);
                PreviousArrowPath.Data = VArrowUp;
                NextArrowPath.Data = VArrowDown;
                break;
        }
    }

    private void RebuildPreviewItemsIfNeeded()
    {
        var total = Math.Clamp(_totalSlides, 1, 200);
        if (_previewRows.Count == total)
        {
            return;
        }

        _previewRows.Clear();
        PreviewItemsStack.Children.Clear();

        var numFg = _isDarkSurface ? new SolidColorBrush(Color.Parse("#FFD4D4D8")) : new SolidColorBrush(Color.Parse("#FF52525B"));
        var thumbBg = new SolidColorBrush(_isDarkSurface ? Color.Parse("#FF18181B") : Color.Parse("#FFE4E4E7"));

        for (var i = 1; i <= total; i++)
        {
            var slideNum = i;
            var numText = new TextBlock
            {
                Text = slideNum.ToString(),
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
                Foreground = numFg,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var thumbImg = new Image
            {
                Stretch = Stretch.Uniform,
                IsVisible = false
            };

            var placeholder = new TextBlock
            {
                Text = $"第 {slideNum} 页",
                FontSize = 12,
                Foreground = numFg,
                Opacity = 0.78,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            var thumbBox = new Border
            {
                Height = 96,
                CornerRadius = new CornerRadius(6),
                Background = thumbBg,
                ClipToBounds = true,
                Child = new Grid
                {
                    Children = { placeholder, thumbImg }
                }
            };

            var rowGrid = new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("28,*")
            };
            rowGrid.Children.Add(numText);
            Grid.SetColumn(thumbBox, 1);
            rowGrid.Children.Add(thumbBox);

            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(5),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = rowGrid
            };

            card.PointerEntered += (_, _) =>
            {
                if (slideNum != _currentSlide)
                {
                    card.Background = new SolidColorBrush(_isDarkSurface ? Color.Parse("#1AFFFFFF") : Color.Parse("#14000000"));
                }
            };
            card.PointerExited += (_, _) =>
            {
                if (slideNum != _currentSlide)
                {
                    card.Background = Brushes.Transparent;
                }
            };
            card.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                UserInteracted?.Invoke();
                IsPreviewExpanded = false;
                SlideSelected?.Invoke(slideNum);
            };

            _previewRows[slideNum] = (card, thumbImg, placeholder);
            PreviewItemsStack.Children.Add(card);
        }
    }

    private void HighlightCurrentPreviewRow()
    {
        var activeBorder = new SolidColorBrush(Color.Parse(_isDarkSurface ? "#FF60A5FA" : "#FF2563EB"));
        var activeBg = new SolidColorBrush(_isDarkSurface ? Color.Parse("#2460A5FA") : Color.Parse("#182563EB"));

        foreach (var (slideNum, row) in _previewRows)
        {
            if (slideNum == _currentSlide)
            {
                row.Card.BorderBrush = activeBorder;
                row.Card.Background = activeBg;
            }
            else
            {
                row.Card.BorderBrush = Brushes.Transparent;
                row.Card.Background = Brushes.Transparent;
            }
        }
    }

    private void FireHoldStep()
    {
        UserInteracted?.Invoke();
        if (_holdDirection < 0)
        {
            PreviousRequested?.Invoke();
        }
        else if (_holdDirection > 0)
        {
            NextRequested?.Invoke();
        }
    }

    private void StopHoldTimers()
    {
        _holdStartTimer.Stop();
        _holdRepeatTimer.Stop();
        _holdDirection = 0;
    }

    private void OnPrevPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(PreviousButtonBorder).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        UserInteracted?.Invoke();
        PreviousFeedbackBorder.Opacity = 0.15;
        _holdDirection = -1;
        _holdFired = false;
        if (_enableLongPressContinuous)
        {
            _holdStartTimer.Start();
        }
    }

    private void OnPrevPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        e.Handled = true;
        PreviousFeedbackBorder.Opacity = 0;
        var shouldClick = _holdDirection == -1 && !_holdFired;
        StopHoldTimers();
        if (shouldClick)
        {
            PreviousRequested?.Invoke();
        }
    }

    private void OnPrevPointerExited(object? sender, PointerEventArgs e)
    {
        PreviousFeedbackBorder.Opacity = 0;
        if (_holdDirection == -1) StopHoldTimers();
    }

    private void OnNextPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(NextButtonBorder).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        UserInteracted?.Invoke();
        NextFeedbackBorder.Opacity = 0.15;
        _holdDirection = 1;
        _holdFired = false;
        if (_enableLongPressContinuous)
        {
            _holdStartTimer.Start();
        }
    }

    private void OnNextPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        e.Handled = true;
        NextFeedbackBorder.Opacity = 0;
        var shouldClick = _holdDirection == 1 && !_holdFired;
        StopHoldTimers();
        if (shouldClick)
        {
            NextRequested?.Invoke();
        }
    }

    private void OnNextPointerExited(object? sender, PointerEventArgs e)
    {
        NextFeedbackBorder.Opacity = 0;
        if (_holdDirection == 1) StopHoldTimers();
    }

    private void OnPagePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(PageButtonBorder).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        UserInteracted?.Invoke();
        if (_enablePageClick)
        {
            PageFeedbackBorder.Opacity = 0.15;
        }
    }

    private void OnPagePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        e.Handled = true;
        PageFeedbackBorder.Opacity = 0;
        if (_enablePageClick)
        {
            IsPreviewExpanded = !IsPreviewExpanded;
        }
    }

    private void OnPagePointerExited(object? sender, PointerEventArgs e)
    {
        PageFeedbackBorder.Opacity = 0;
    }

    private void OnPreviewClosePressed(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
        IsPreviewExpanded = false;
    }

    private void OnDragHandlePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(SideDragHandle).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        UserInteracted?.Invoke();
        _draggingSide = true;
        _dragStartScreenY = e.GetPosition(TopLevel.GetTopLevel(this)).Y;
        e.Pointer.Capture(SideDragHandle);
    }

    private void OnDragHandlePointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_draggingSide) return;
        e.Handled = true;
        var curY = e.GetPosition(TopLevel.GetTopLevel(this)).Y;
        var delta = curY - _dragStartScreenY;
        if (Math.Abs(delta) >= 0.5)
        {
            _dragStartScreenY = curY;
            SideDragDeltaY?.Invoke(delta);
        }
    }

    private void OnDragHandlePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_draggingSide) return;
        e.Handled = true;
        _draggingSide = false;
        e.Pointer.Capture(null);
        SideDragCompleted?.Invoke();
    }
}
