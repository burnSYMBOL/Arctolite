namespace Arctolite.UI.Apps.Calendar;

/// <summary>Something that follows a sideways swipe (a list row, a page of days).</summary>
public interface ISwipeTarget
{
    /// <summary>It has been moved <paramref name="dx"/> points sideways since the swipe began.</summary>
    void Move(double dx);
    /// <summary>The swipe ended (velocity in points per millisecond).</summary>
    void End(double dx, double velocity);
}

/// <summary>
/// A scroll view that also understands sideways swipes, handed to an <see cref="ISwipeTarget"/> chosen where the swipe
/// began: two fingers on the trackpad or a finger on a touchscreen (both arrive as wheel events), or a drag with the
/// mouse. The direction is decided after the first few points, so a swipe never scrolls and a scroll never swipes.
/// Pinches (the trackpad's magnify event) are passed on. Controls inside that are dragged themselves have the class "drags".
/// </summary>
public class SwipeScroller : ScrollViewer
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);
    enum Lock { None, Vertical, Horizontal, Finished }
    Lock _lock; ISwipeTarget? _target; Vector _sum; double _speed, _peak; long _last; readonly DispatcherTimer _quiet = new() { Interval = TimeSpan.FromMilliseconds(140) };
    Point _down, _downAt; bool _pressed, _dragging;

    /// <summary>Picks what a sideways swipe starting at a point (in this scroll view) moves; null: nothing (it scrolls).</summary>
    public Func<Point, ISwipeTarget?>? SwipeTargetAt { get; set; }
    /// <summary>Pinch: scale factor change and the point between the fingers. Null: pinching does nothing.</summary>
    public Action<double, Point>? Pinch { get; set; }
    /// <summary>When the pinch ends.</summary>
    public Action? PinchEnded { get; set; }
    readonly DispatcherTimer _pinchQuiet = new() { Interval = TimeSpan.FromMilliseconds(200) };

    public SwipeScroller()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto; HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        _quiet.Tick += (_, _) => { _quiet.Stop(); if (_lock == Lock.Horizontal) Finish(); _lock = Lock.None; _sum = default; _peak = _speed = 0; }; _pinchQuiet.Tick += (_, _) => { _pinchQuiet.Stop(); PinchEnded?.Invoke(); };
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel); AddHandler(PointerPressedEvent, OnDown, RoutingStrategies.Tunnel); AddHandler(PointerMovedEvent, OnMove, RoutingStrategies.Tunnel, true); AddHandler(PointerReleasedEvent, OnUp, RoutingStrategies.Tunnel, true);
        AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => { if (Pinch is null) return; e.Handled = true; Pinch(Math.Clamp(1 + e.Delta.X, 0.5, 2), e.GetPosition(this)); _pinchQuiet.Stop(); _pinchQuiet.Start(); });
        DetachedFromVisualTree += (_, _) => { _quiet.Stop(); _pinchQuiet.Stop(); };
    }

    void OnWheel(object? s, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || SwipeTargetAt is null || _dragging) return; var by = e.Delta * 50; long now = Environment.TickCount64; bool first = !_quiet.IsEnabled; _quiet.Stop(); _quiet.Start(); // (a new timer run for every event; it's gone when they stop)
        if (first) { _lock = Lock.None; _sum = default; _peak = _speed = 0; _last = now - 16; }
        if (_lock is Lock.None) { _sum += by; if (_sum.Length <= 8) { if (Math.Abs(_sum.X) > Math.Abs(_sum.Y)) e.Handled = true; return; } if (Math.Abs(_sum.X) > Math.Abs(_sum.Y) * 1.3 && SwipeTargetAt(e.GetPosition(this)) is { } t) { _lock = Lock.Horizontal; _target = t; by = default; } else _lock = Lock.Vertical; }
        if (_lock == Lock.Vertical) return; e.Handled = true; if (_lock == Lock.Finished) return;
        _sum += by; double v = by.X / Math.Max(4, now - _last); _last = now; _speed = _speed * 0.6 + v * 0.4; if (Math.Abs(_speed) > Math.Abs(_peak)) _peak = _speed; _target?.Move(_sum.X);
        // The fingers are off and it only rolls on: the swipe is over, the rest is swallowed.
        if (Math.Abs(_peak) > 0.8 && Math.Abs(_speed) < Math.Abs(_peak) * 0.25) Finish();
    }
    void Finish() { var t = _target; _target = null; _lock = Lock.Finished; t?.End(_sum.X, _peak); }

    void OnDown(object? s, PointerPressedEventArgs e)
    {
        _pressed = _dragging = false; if (SwipeTargetAt is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is Visual v && v.GetSelfAndVisualAncestors().TakeWhile(x => x != this).OfType<Control>().Any(c => c.Classes.Contains("drags") || c is TextBox or Avalonia.Controls.Primitives.ScrollBar)) return;
        _pressed = true; _down = e.GetPosition(this); _downAt = e.GetPosition(null); // (in the window: this scroll view may itself move with the swipe)
        _speed = 0; _last = Environment.TickCount64; _sum = default;
    }
    void OnMove(object? s, PointerEventArgs e)
    {
        if (!_pressed) return; var d = e.GetPosition(null) - _downAt; long now = Environment.TickCount64;
        if (!_dragging) { if (Math.Sqrt(d.X * d.X + d.Y * d.Y) < 10) return; if (Math.Abs(d.X) <= Math.Abs(d.Y) * 1.3 || SwipeTargetAt?.Invoke(_down) is not { } t) { _pressed = false; return; } _target = t; _dragging = true; e.Pointer.Capture(this); }
        double v = (d.X - _sum.X) / Math.Max(4, now - _last); _speed = _speed * 0.5 + v * 0.5; _last = now; _sum = new Vector(d.X, d.Y); _target?.Move(d.X); e.Handled = true;
    }
    void OnUp(object? s, PointerReleasedEventArgs e) { bool was = _dragging; if (was) { e.Pointer.Capture(null); e.Handled = true; if (Environment.TickCount64 - _last > 90) _speed = 0; } Drop(); }
    void Drop() { bool was = _dragging; _pressed = _dragging = false; if (!was) return; var t = _target; _target = null; t?.End(_sum.X, _speed); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); if (e.Pointer.Captured != this) Drop(); }
}
