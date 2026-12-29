using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using MyMdb.app.ViewModels;

namespace MyMdb.app.Views;

public partial class DetailView : ContentPage
{
    private const double AxisLockThresholdPx = 6.0;

    private Point? _castPointerStart;
    private bool _castGestureLockedHorizontal;
    private bool _castGestureLockedVertical;

    public DetailView()
    {
        InitializeComponent();

        CastScroll.AddHandler(PointerPressedEvent, CastScroll_PointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        CastScroll.AddHandler(PointerMovedEvent, CastScroll_PointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        CastScroll.AddHandler(InputElement.ScrollGestureEvent, CastScroll_ScrollGesture, RoutingStrategies.Bubble);
        CastScroll.AddHandler(InputElement.ScrollGestureInertiaStartingEvent, CastScroll_ScrollGestureInertiaStarting, RoutingStrategies.Bubble);
    }

    private void CastScroll_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _castPointerStart = e.GetPosition(this);
        _castGestureLockedHorizontal = false;
        _castGestureLockedVertical = false;
    }

    private void CastScroll_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_castPointerStart is not { } start
            || _castGestureLockedHorizontal
            || _castGestureLockedVertical)
        {
            return;
        }

        var current = e.GetPosition(this);
        var dx = Math.Abs(current.X - start.X);
        var dy = Math.Abs(current.Y - start.Y);
        if (dx < AxisLockThresholdPx && dy < AxisLockThresholdPx)
        {
            return;
        }

        if (dx > dy)
        {
            _castGestureLockedHorizontal = true;
        }
        else
        {
            _castGestureLockedVertical = true;
        }
    }

    private void CastScroll_ScrollGesture(object? sender, ScrollGestureEventArgs e)
    {
        if (!_castGestureLockedHorizontal && !_castGestureLockedVertical)
        {
            if (Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y))
            {
                _castGestureLockedHorizontal = true;
            }
            else if (Math.Abs(e.Delta.Y) > Math.Abs(e.Delta.X))
            {
                _castGestureLockedVertical = true;
            }
        }

        if (_castGestureLockedHorizontal)
        {
            e.Handled = true;
        }
    }

    private void CastScroll_ScrollGestureInertiaStarting(object? sender, ScrollGestureInertiaStartingEventArgs e)
    {
        if (_castGestureLockedHorizontal)
        {
            e.Handled = true;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (DataContext is DetailViewModel vm)
        {
            vm.CommitPendingChangesOnExit();
        }

        base.OnDetachedFromVisualTree(e);
    }
}
