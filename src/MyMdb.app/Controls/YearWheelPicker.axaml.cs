using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace MyMdb.app.Controls;

public partial class YearWheelPicker : UserControl
{
    private const double ItemWidth = 64;
    private const double MouseDragThresholdPx = 5;
    private const double VelocityWindowSeconds = 0.09;
    private const double MinFlingVelocityPxPerSec = 120;
    private const double MaxFlingVelocityPxPerSec = 4200;
    private const double FlingProjectionSeconds = 0.22;

    public static readonly StyledProperty<int?> SelectedYearProperty =
        AvaloniaProperty.Register<YearWheelPicker, int?>(
            nameof(SelectedYear),
            defaultValue: null,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<int> MinYearProperty =
        AvaloniaProperty.Register<YearWheelPicker, int>(nameof(MinYear), defaultValue: 1900);

    public static readonly StyledProperty<int> MaxYearProperty =
        AvaloniaProperty.Register<YearWheelPicker, int>(nameof(MaxYear), defaultValue: DateTime.Now.Year);

    private readonly Border _leftSpacer = new() { IsHitTestVisible = false };
    private readonly Border _rightSpacer = new() { IsHitTestVisible = false };
    private readonly List<int?> _slots = new();
    private readonly List<(TextBlock Text, ScaleTransform Scale)> _itemVisuals = new();
    private readonly List<(double OffsetX, long Timestamp)> _velocitySamples = new();
    private readonly DispatcherTimer _snapAnimTimer;

    private bool _isSyncingFromProperty;
    private bool _isSyncingFromScroll;
    private bool _isEditing;
    private TopLevel? _editTopLevel;
    private TopLevel? _dragTopLevel;

    // Active pointer tracking (no snapping ever happens while finger/mouse is down).
    private bool _isPointerDown;
    private bool _didScrollDuringPress;

    // Custom ease-out fling / snap animation state.
    private bool _isAnimatingSnap;
    private double _snapFromX;
    private double _snapTargetX;
    private double _snapDurationSeconds;
    private int _snapTargetIndex;
    private long _snapStartTimestamp;

    // Desktop mouse drag support (touch 1:1 tracking is handled natively by ScrollViewer).
    private bool _isMouseDragging;
    private bool _mouseMoved;
    private double _mouseStartX;
    private double _mouseStartOffsetX;

    public int? SelectedYear
    {
        get => GetValue(SelectedYearProperty);
        set => SetValue(SelectedYearProperty, value);
    }

    public int MinYear
    {
        get => GetValue(MinYearProperty);
        set => SetValue(MinYearProperty, value);
    }

    public int MaxYear
    {
        get => GetValue(MaxYearProperty);
        set => SetValue(MaxYearProperty, value);
    }

    static YearWheelPicker()
    {
        SelectedYearProperty.Changed.AddClassHandler<YearWheelPicker>((picker, _) => picker.OnSelectedYearChanged());
        MinYearProperty.Changed.AddClassHandler<YearWheelPicker>((picker, _) => picker.RebuildItems());
        MaxYearProperty.Changed.AddClassHandler<YearWheelPicker>((picker, _) => picker.RebuildItems());
    }

    public YearWheelPicker()
    {
        InitializeComponent();

        _snapAnimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _snapAnimTimer.Tick += SnapAnimTimer_Tick;

        WheelScroll.AddHandler(PointerPressedEvent, WheelScroll_PointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        WheelScroll.AddHandler(PointerMovedEvent, WheelScroll_PointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        WheelScroll.AddHandler(InputElement.ScrollGestureEndedEvent, WheelScroll_ScrollGestureEnded, RoutingStrategies.Bubble | RoutingStrategies.Tunnel, handledEventsToo: true);
        ItemsStrip.SizeChanged += ItemsStrip_SizeChanged;

        RebuildItems();
    }

    private void RebuildItems()
    {
        StopSnapAnimation();
        _slots.Clear();
        _itemVisuals.Clear();
        ItemsStrip.Children.Clear();

        var min = Math.Min(MinYear, MaxYear);
        var max = Math.Max(MinYear, MaxYear);

        ItemsStrip.Children.Add(_leftSpacer);

        for (var y = min; y <= max; y++)
        {
            AddSlot(y, y.ToString());
        }

        // Last slot represents null ("Todos"), right next to MaxYear.
        AddSlot(null, "Todos");

        ItemsStrip.Children.Add(_rightSpacer);

        UpdateSpacers();
        ScrollToSelectedYear();
    }

    private void AddSlot(int? value, string label)
    {
        var index = _slots.Count;
        _slots.Add(value);

        var scale = new ScaleTransform(1, 1);
        var text = new TextBlock
        {
            Text = label,
            FontSize = 20,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = scale,
            RenderTransformOrigin = RelativePoint.Center,
            IsHitTestVisible = false,
        };

        var cell = new Border
        {
            Width = ItemWidth,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = text,
        };

        cell.Tapped += (_, e) =>
        {
            if (_mouseMoved || _didScrollDuringPress || _isEditing)
            {
                return;
            }

            var currentIndex = GetNearestIndex();
            if (index == currentIndex)
            {
                EnterEditMode();
            }
            else
            {
                StartSnapAnimation(index, durationSeconds: 0.14);
            }

            e.Handled = true;
        };

        _itemVisuals.Add((text, scale));
        ItemsStrip.Children.Add(cell);
    }

    private void UpdateSpacers()
    {
        var viewportWidth = WheelScroll.Bounds.Width;
        var spacerWidth = viewportWidth > ItemWidth ? (viewportWidth - ItemWidth) / 2.0 : 0;
        _leftSpacer.Width = spacerWidth;
        _rightSpacer.Width = spacerWidth;
    }

    private void OnSelectedYearChanged()
    {
        if (_isSyncingFromScroll)
        {
            return;
        }

        ScrollToSelectedYear();
    }

    private void ScrollToSelectedYear()
    {
        if (_slots.Count == 0)
        {
            return;
        }

        var targetIndex = SelectedYear is { } year
            ? _slots.IndexOf(Math.Clamp(year, MinYear, MaxYear))
            : _slots.Count - 1;

        if (targetIndex < 0)
        {
            targetIndex = _slots.Count - 1;
        }

        ScrollToIndex(targetIndex);
    }

    private void ScrollToIndex(int index)
    {
        if (_slots.Count == 0)
        {
            return;
        }

        StopSnapAnimation();
        var clamped = Math.Clamp(index, 0, _slots.Count - 1);
        ApplyOffsetAndValue(clamped * ItemWidth, clamped);
    }

    private void ApplyOffsetAndValue(double offsetX, int valueIndex)
    {
        _isSyncingFromProperty = true;
        try
        {
            WheelScroll.Offset = new Vector(offsetX, 0);
            UpdateVisuals(offsetX / ItemWidth);

            var targetValue = _slots[valueIndex];
            if (SelectedYear != targetValue)
            {
                _isSyncingFromScroll = true;
                try
                {
                    SelectedYear = targetValue;
                }
                finally
                {
                    _isSyncingFromScroll = false;
                }
            }
        }
        finally
        {
            _isSyncingFromProperty = false;
        }
    }

    private void StartSnapAnimation(int targetIndex, double durationSeconds)
    {
        if (_slots.Count == 0)
        {
            return;
        }

        var clamped = Math.Clamp(targetIndex, 0, _slots.Count - 1);
        var targetX = clamped * ItemWidth;
        var currentX = WheelScroll.Offset.X;

        if (Math.Abs(targetX - currentX) < 0.75)
        {
            StopSnapAnimation();
            ApplyOffsetAndValue(targetX, clamped);
            return;
        }

        _snapFromX = currentX;
        _snapTargetX = targetX;
        _snapTargetIndex = clamped;
        _snapDurationSeconds = Math.Max(0.06, durationSeconds);
        _snapStartTimestamp = Stopwatch.GetTimestamp();
        _isAnimatingSnap = true;
        _snapAnimTimer.Start();
    }

    private void StopSnapAnimation()
    {
        if (!_isAnimatingSnap)
        {
            return;
        }

        _isAnimatingSnap = false;
        _snapAnimTimer.Stop();
    }

    private void SnapAnimTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isAnimatingSnap)
        {
            _snapAnimTimer.Stop();
            return;
        }

        var elapsed = Stopwatch.GetElapsedTime(_snapStartTimestamp).TotalSeconds;
        var progress = Math.Clamp(elapsed / _snapDurationSeconds, 0, 1);
        // Cubic ease-out: fast initial glide, crisp firm settle with no sluggish tail.
        var eased = 1.0 - Math.Pow(1.0 - progress, 3);
        var nextX = _snapFromX + ((_snapTargetX - _snapFromX) * eased);

        if (progress >= 1.0)
        {
            StopSnapAnimation();
            ApplyOffsetAndValue(_snapTargetX, _snapTargetIndex);
        }
        else
        {
            var liveIndex = Math.Clamp((int)Math.Round(nextX / ItemWidth), 0, _slots.Count - 1);
            ApplyOffsetAndValue(nextX, liveIndex);
        }
    }

    private int GetNearestIndex()
    {
        if (_slots.Count == 0)
        {
            return 0;
        }

        return Math.Clamp((int)Math.Round(WheelScroll.Offset.X / ItemWidth), 0, _slots.Count - 1);
    }

    private void RecordVelocitySample(double offsetX)
    {
        var now = Stopwatch.GetTimestamp();
        _velocitySamples.Add((offsetX, now));

        // Trim samples older than the velocity window.
        while (_velocitySamples.Count > 2
            && Stopwatch.GetElapsedTime(_velocitySamples[0].Timestamp, now).TotalSeconds > VelocityWindowSeconds)
        {
            _velocitySamples.RemoveAt(0);
        }
    }

    private double ComputeReleaseVelocity()
    {
        if (_velocitySamples.Count < 2)
        {
            return 0;
        }

        var now = Stopwatch.GetTimestamp();
        var newest = _velocitySamples[^1];
        // If finger paused before lifting, treat as zero velocity (plain snap).
        if (Stopwatch.GetElapsedTime(newest.Timestamp, now).TotalSeconds > 0.08)
        {
            return 0;
        }

        var oldest = _velocitySamples[0];
        var dt = Stopwatch.GetElapsedTime(oldest.Timestamp, newest.Timestamp).TotalSeconds;
        if (dt < 0.005)
        {
            return 0;
        }

        return Math.Clamp((newest.OffsetX - oldest.OffsetX) / dt, -MaxFlingVelocityPxPerSec, MaxFlingVelocityPxPerSec);
    }

    private void StartFlingOrSnap()
    {
        if (_slots.Count == 0)
        {
            return;
        }

        var currentX = WheelScroll.Offset.X;
        var velocity = ComputeReleaseVelocity();
        _velocitySamples.Clear();

        if (Math.Abs(velocity) < MinFlingVelocityPxPerSec)
        {
            StartSnapAnimation(GetNearestIndex(), durationSeconds: 0.11);
            return;
        }

        var maxOffset = (_slots.Count - 1) * ItemWidth;
        var projectedX = Math.Clamp(currentX + (velocity * FlingProjectionSeconds), 0, maxOffset);
        var targetIndex = Math.Clamp((int)Math.Round(projectedX / ItemWidth), 0, _slots.Count - 1);
        var distance = Math.Abs((targetIndex * ItemWidth) - currentX);
        var duration = Math.Clamp(0.14 + (distance / 2200.0), 0.14, 0.34);

        StartSnapAnimation(targetIndex, duration);
    }

    private void UpdateVisuals(double exactIndex)
    {
        for (var i = 0; i < _itemVisuals.Count; i++)
        {
            var dist = Math.Abs(i - exactIndex);
            var (text, scale) = _itemVisuals[i];

            if (dist >= 2.5)
            {
                text.Opacity = 0.2;
                text.FontWeight = FontWeight.Normal;
                scale.ScaleX = 0.62;
                scale.ScaleY = 0.62;
                continue;
            }

            var t = Math.Clamp(dist / 2.0, 0, 1);
            var factor = 1.0 - (0.38 * t);
            scale.ScaleX = factor;
            scale.ScaleY = factor;
            text.Opacity = 1.0 - (0.76 * t);
            text.FontWeight = dist < 0.45 ? FontWeight.Bold : FontWeight.Normal;
        }
    }

    private void WheelScroll_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        UpdateSpacers();
        ItemsStrip.InvalidateMeasure();
        Dispatcher.UIThread.Post(ScrollToSelectedYear, DispatcherPriority.Render);
    }

    private void ItemsStrip_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (!_isPointerDown && !_isMouseDragging && !_isAnimatingSnap)
        {
            Dispatcher.UIThread.Post(ScrollToSelectedYear, DispatcherPriority.Render);
        }
    }

    private void WheelScroll_ScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_slots.Count == 0)
        {
            return;
        }

        var currentX = WheelScroll.Offset.X;
        UpdateVisuals(currentX / ItemWidth);

        if (_isSyncingFromProperty || _isAnimatingSnap)
        {
            return;
        }

        // Ignore passive layout-induced scroll clamping (e.g. before spacers finish measuring on first open).
        if (!_isPointerDown && !_isMouseDragging)
        {
            return;
        }

        if (_isEditing)
        {
            CommitEdit(apply: false);
        }

        _didScrollDuringPress = true;
        RecordVelocitySample(currentX);

        var nearest = GetNearestIndex();
        var value = _slots[nearest];
        if (SelectedYear != value)
        {
            _isSyncingFromScroll = true;
            try
            {
                SelectedYear = value;
            }
            finally
            {
                _isSyncingFromScroll = false;
            }
        }
    }

    private void WheelScroll_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _mouseMoved = false;
        _didScrollDuringPress = false;
        _isPointerDown = true;
        StopSnapAnimation();

        _velocitySamples.Clear();
        RecordVelocitySample(WheelScroll.Offset.X);
        AttachPointerRelease();

        if (_isEditing)
        {
            CommitEdit(apply: true);
        }

        if (e.Pointer.Type != PointerType.Mouse)
        {
            return;
        }

        _isMouseDragging = true;
        _mouseStartX = e.GetPosition(WheelFrame).X;
        _mouseStartOffsetX = WheelScroll.Offset.X;
    }

    private void WheelScroll_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isMouseDragging || e.Pointer.Type != PointerType.Mouse)
        {
            return;
        }

        var dx = e.GetPosition(WheelFrame).X - _mouseStartX;
        if (!_mouseMoved && Math.Abs(dx) >= MouseDragThresholdPx)
        {
            _mouseMoved = true;
        }

        if (_mouseMoved)
        {
            var maxOffset = Math.Max(0, (_slots.Count - 1) * ItemWidth);
            var nextOffset = Math.Clamp(_mouseStartOffsetX - dx, 0, maxOffset);
            WheelScroll.Offset = new Vector(nextOffset, 0);
        }
    }

    private void AttachPointerRelease()
    {
        if (_dragTopLevel is not null)
        {
            return;
        }

        _dragTopLevel = TopLevel.GetTopLevel(this);
        _dragTopLevel?.AddHandler(PointerReleasedEvent, DragTopLevel_PointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void DetachPointerRelease()
    {
        if (_dragTopLevel is null)
        {
            return;
        }

        _dragTopLevel.RemoveHandler(PointerReleasedEvent, DragTopLevel_PointerReleased);
        _dragTopLevel = null;
    }

    private void WheelScroll_ScrollGestureEnded(object? sender, ScrollGestureEndedEventArgs e)
    {
        if (!_isPointerDown && !_didScrollDuringPress)
        {
            return;
        }

        _isPointerDown = false;
        _isMouseDragging = false;
        DetachPointerRelease();

        if (_didScrollDuringPress)
        {
            _didScrollDuringPress = false;
            StartFlingOrSnap();
        }
    }

    private void DragTopLevel_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isPointerDown)
        {
            return;
        }

        _isPointerDown = false;
        var wasMouseDragging = _isMouseDragging;
        _isMouseDragging = false;
        DetachPointerRelease();

        if (_didScrollDuringPress || (wasMouseDragging && _mouseMoved))
        {
            _didScrollDuringPress = false;
            StartFlingOrSnap();
        }
    }

    private void WheelScroll_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_isEditing)
        {
            return;
        }

        var current = GetNearestIndex();
        if (e.Delta.Y > 0 || e.Delta.X > 0)
        {
            StartSnapAnimation(current - 1, durationSeconds: 0.11);
        }
        else if (e.Delta.Y < 0 || e.Delta.X < 0)
        {
            StartSnapAnimation(current + 1, durationSeconds: 0.11);
        }

        e.Handled = true;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        StopSnapAnimation();
        DetachPointerRelease();
        DetachOutsideClickDismiss();
        base.OnDetachedFromVisualTree(e);
    }

    private void EnterEditMode()
    {
        StopSnapAnimation();
        _isEditing = true;
        CenterInput.Text = SelectedYear?.ToString() ?? string.Empty;
        CenterInput.IsVisible = true;
        AttachOutsideClickDismiss();
        CenterInput.Focus();
        CenterInput.SelectAll();
    }

    private void CommitEdit(bool apply)
    {
        if (!_isEditing)
        {
            return;
        }

        _isEditing = false;
        DetachOutsideClickDismiss();

        if (apply)
        {
            var raw = CenterInput.Text?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                SelectedYear = null;
            }
            else if (int.TryParse(raw, out var parsed))
            {
                SelectedYear = Math.Clamp(parsed, MinYear, MaxYear);
            }
        }

        CenterInput.IsVisible = false;
        if (apply)
        {
            ScrollToSelectedYear();
        }
    }

    private void AttachOutsideClickDismiss()
    {
        if (_editTopLevel is not null)
        {
            return;
        }

        _editTopLevel = TopLevel.GetTopLevel(this);
        _editTopLevel?.AddHandler(PointerPressedEvent, EditTopLevel_PointerPressed, RoutingStrategies.Tunnel);
    }

    private void DetachOutsideClickDismiss()
    {
        if (_editTopLevel is null)
        {
            return;
        }

        _editTopLevel.RemoveHandler(PointerPressedEvent, EditTopLevel_PointerPressed);
        _editTopLevel = null;
    }

    private void EditTopLevel_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_isEditing)
        {
            return;
        }

        var pos = e.GetPosition(CenterInput);
        var insideInput = pos.X >= 0
            && pos.Y >= 0
            && pos.X <= CenterInput.Bounds.Width
            && pos.Y <= CenterInput.Bounds.Height;

        if (!insideInput)
        {
            CommitEdit(apply: true);
        }
    }

    private void CenterInput_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitEdit(apply: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CommitEdit(apply: false);
            e.Handled = true;
        }
    }

    private void CenterInput_LostFocus(object? sender, RoutedEventArgs e)
    {
        CommitEdit(apply: true);
    }
}
