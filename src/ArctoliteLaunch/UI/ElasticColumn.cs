using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Arctolite.Core.Layout;

namespace Arctolite.UI;

/// <summary>
/// A Home widget column (3.19.1; replaces the plain ScrollViewer): clips its widgets to the space above the dock and,
/// when they don't fit, scrolls them by touch, pen, mouse drag or wheel with an iOS-style rubber band past the ends and a
/// spring back on release (Reduce motion or animations off: a plain stop at the ends). A press only becomes a scroll
/// after a small vertical movement (<see cref="ElasticScroll.Threshold"/>), so taps, touch-and-hold / right-click
/// customise and the widgets' own buttons keep working; a horizontal movement is let through. Edit mode turns panning off
/// (<see cref="PanEnabled"/>) so the cards' drag-to-reorder shield gets the input, and nudges the column when a drag
/// nears its ends (<see cref="Nudge"/>). The edges fade (a small OpacityMask on this element only) while content is cut
/// off. The transparent glow band round the cards (<c>room</c>) takes no input. Scrolling is a TranslateTransform on the
/// content driven through <see cref="Anim"/>; the logic is in Core (<see cref="ElasticScroll"/>).
/// </summary>
sealed class ElasticColumn : Decorator
{
    const double Fade = 26;

    readonly TranslateTransform _shift = new();
    readonly double _room;
    readonly DispatcherTimer _wheelRest = new() { Interval = TimeSpan.FromMilliseconds(140) };
    double _offset, _viewport, _extent, _panStart, _baseY;
    bool _panEnabled = true, _panning, _suppressTouch, _touchPanned;
    PanAxis _axis;
    (bool Top, bool Bottom, double H)? _mask;

    /// <summary>
    /// Marks an element that handles its own presses or drags (a calculator key, a puzzle tile): a mouse or pen drag that
    /// starts on it never turns into a column scroll, so its own click still happens. Buttons, text boxes, sliders,
    /// thumbs and scroll bars are recognised without it.
    /// </summary>
    public static readonly DependencyProperty InteractiveProperty = DependencyProperty.RegisterAttached(
        "Interactive", typeof(bool), typeof(ElasticColumn), new PropertyMetadata(false));
    public static void SetInteractive(DependencyObject d, bool value) => d.SetValue(InteractiveProperty, value);
    public static bool GetInteractive(DependencyObject d) => (bool)d.GetValue(InteractiveProperty);

    /// <summary>A press turned into a scroll (widgets cancel their touch-and-hold).</summary>
    public event Action? PanStarted;

    public ElasticColumn(UIElement content, double room)
    {
        _room = Math.Max(0, room);
        Child = content;
        content.RenderTransform = _shift;
        ClipToBounds = true;
        Focusable = false;
        IsManipulationEnabled = true;
        _wheelRest.Tick += (_, _) => { _wheelRest.Stop(); Release(0); };
        Unloaded += (_, _) => _wheelRest.Stop();
    }

    double Max => ElasticScroll.MaxOffset(_extent, _viewport);
    static bool Elastic => Anim.Enabled && !Anim.Reduced;
    double Current => -_shift.Y;

    /// <summary>Off in edit mode: the cards' shields take drags (to reorder) instead.</summary>
    public bool PanEnabled
    {
        get => _panEnabled;
        set
        {
            if (_panEnabled == value) return;
            _panEnabled = value;
            IsManipulationEnabled = value;
            CancelPress();
        }
    }

    /// <summary>The press became something else (the widget's customise sheet opened): don't turn it into a scroll.</summary>
    public void CancelPress()
    {
        _mTrack = false;
        if (_mPan) { _mPan = false; if (IsMouseCaptured) ReleaseMouseCapture(); EndPan(0); }
        if (_panning) EndPan(0);
        _suppressTouch = true; // until this touch ends
    }

    // ───────── layout ─────────

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is null) return new Size();
        Child.Measure(new Size(constraint.Width, double.PositiveInfinity));
        var d = Child.DesiredSize;
        return new Size(double.IsInfinity(constraint.Width) ? d.Width : Math.Min(d.Width, constraint.Width),
            double.IsInfinity(constraint.Height) ? d.Height : constraint.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        _viewport = size.Height;
        _extent = Child?.DesiredSize.Height ?? 0;
        Child?.Arrange(new Rect(0, 0, size.Width, Math.Max(size.Height, _extent)));
        // Widgets removed or the window grew: stay inside the content.
        if (!_panning && !_wheelRest.IsEnabled)
        {
            double c = Math.Clamp(_offset, 0, Max);
            if (Math.Abs(c - _offset) > 0.1) Show(_offset = c);
        }
        UpdateMask(_offset, size.Height);
        return size;
    }

    /// <summary>The glow band round the cards takes no clicks or touches (they reach the top bar, dock and apps).</summary>
    protected override HitTestResult? HitTestCore(PointHitTestParameters p)
    {
        var inner = new Rect(RenderSize);
        if (inner.Width > 2 * _room && inner.Height > 2 * _room) inner.Inflate(-_room, -_room);
        return inner.Contains(p.HitPoint) ? new PointHitTestResult(this, p.HitPoint) : null;
    }

    // ───────── position ─────────

    void Show(double display)
    {
        Anim.Set(_shift, TranslateTransform.YProperty, -display);
        UpdateMask(display, RenderSize.Height);
    }

    void AnimateTo(double target, double ms, IEasingFunction ease)
    {
        _offset = target;
        UpdateMask(target, RenderSize.Height);
        if (Math.Abs(Current - target) < 0.5) { Anim.Set(_shift, TranslateTransform.YProperty, -target); return; }
        Anim.To(_shift, TranslateTransform.YProperty, -target, ms, ease);
    }

    /// <summary>Let go (finger, pen, mouse or the wheel at rest): coast, bounce off an end, or spring back from past one.</summary>
    void Release(double velocity)
    {
        double cur = Current, max = Max;
        bool past = cur < -0.5 || cur > max + 0.5;
        var (target, hitsEnd) = ElasticScroll.Fling(cur, velocity, max);
        if (past) AnimateTo(target, 420, Anim.EaseOut);                         // rubber band → spring back
        else if (hitsEnd && Elastic && Math.Abs(velocity) > 600) AnimateTo(target, 650, Anim.Spring); // bounce off the end
        else AnimateTo(target, Math.Abs(target - cur) < 1 ? 0 : 650, Anim.Decelerate);
    }

    void UpdateMask(double display, double h)
    {
        var (top, bottom) = ElasticScroll.Clipped(display, Max);
        if (_mask is { } m && m.Top == top && m.Bottom == bottom && Math.Abs(m.H - h) < 0.5) return;
        _mask = (top, bottom, h);
        if ((!top && !bottom) || h <= 2 * (_room + Fade))
        {
            OpacityMask = null;
            return;
        }
        // Own frozen brush (never a shared Theme brush). The fade sits just inside the glow band, which is clear
        // while content is cut off there (so nothing scrolls visibly into the dock's or top bar's space).
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        double r = _room / h, f = Fade / h;
        if (top)
        {
            b.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            b.GradientStops.Add(new GradientStop(Colors.Transparent, r));
            b.GradientStops.Add(new GradientStop(Colors.Black, r + f));
        }
        else b.GradientStops.Add(new GradientStop(Colors.Black, 0));
        if (bottom)
        {
            b.GradientStops.Add(new GradientStop(Colors.Black, 1 - r - f));
            b.GradientStops.Add(new GradientStop(Colors.Transparent, 1 - r));
            b.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        }
        else b.GradientStops.Add(new GradientStop(Colors.Black, 1));
        b.Freeze();
        OpacityMask = b;
    }

    // ───────── shared pan ─────────

    void BeginPan(double y)
    {
        _wheelRest.Stop();
        double cur = Current;
        Show(cur); // catch it mid-coast
        _panStart = cur;
        _baseY = y;
        _panning = true;
        PanStarted?.Invoke();
    }

    void Drag(double y)
    {
        _offset = _panStart - (y - _baseY);
        Show(ElasticScroll.Display(_offset, Max, _viewport, Elastic));
    }

    void EndPan(double velocity)
    {
        _panning = false;
        Release(velocity);
    }

    // ───────── touch (manipulation, like ScrollViewer's panning) ─────────

    protected override void OnManipulationStarting(ManipulationStartingEventArgs e)
    {
        e.ManipulationContainer = this;
        e.Mode = ManipulationModes.Translate;
        e.IsSingleTouchEnabled = true;
        e.Handled = true;
        _axis = PanAxis.Undecided;
        _suppressTouch = false;
        _touchPanned = false;
    }

    protected override void OnManipulationDelta(ManipulationDeltaEventArgs e)
    {
        e.Handled = true;
        if (e.IsInertial) { e.Complete(); return; } // our own coast (Release)
        if (_suppressTouch) return;
        var t = e.CumulativeManipulation.Translation;
        if (_axis == PanAxis.Undecided)
        {
            _axis = ElasticScroll.Decide(t.X, t.Y);
            // Sideways: hand the touch back (promoted to the mouse), as ScrollViewer does, for the widget's own swipes.
            if (_axis == PanAxis.Horizontal) { e.Cancel(); return; }
            if (_axis == PanAxis.Undecided) return;
            // 3.20.1: everything fits (no scroll): no rubber band either; hand the touch back like a sideways swipe.
            if (Max <= 0) { e.Cancel(); return; }
            _touchPanned = true;
            BeginPan(t.Y);
        }
        if (_panning) Drag(t.Y);
    }

    protected override void OnManipulationInertiaStarting(ManipulationInertiaStartingEventArgs e)
    {
        e.Handled = true;
        if (_panning) EndPan(-e.InitialVelocities.LinearVelocity.Y * 1000); // DIPs/ms → DIPs/s, towards the end
        // Not scrolling (a tap that moved a little): cancel, as ScrollViewer does, so the touch is promoted to the mouse
        // and the widget's button still gets its click. After a hold opened the customise sheet: no click.
        else if (!_touchPanned && !_suppressTouch) e.Cancel();
    }

    protected override void OnManipulationCompleted(ManipulationCompletedEventArgs e)
    {
        e.Handled = true;
        if (_panning) EndPan(0);
        // A tap (no scroll): cancel so WPF promotes the stored touch to mouse input, like ScrollViewer. Without this a
        // completed manipulation swallows the touch and the widgets' buttons never get clicked. Not after the hold
        // opened the customise sheet (that press is used up).
        bool tap = !_touchPanned && !_suppressTouch && !e.IsInertial;
        _axis = PanAxis.Undecided;
        _suppressTouch = false;
        _touchPanned = false;
        if (tap) e.Cancel();
    }

    // ───────── mouse and pen (pen arrives as the mouse) ─────────

    bool _mTrack, _mPan;
    Point _mDown;
    (long T, double Y) _mPrev, _mLast;

    static bool IsTouch(MouseEventArgs e) => e.StylusDevice?.TabletDevice?.Type == TabletDeviceType.Touch;

    /// <summary>
    /// Buttons click, text boxes select text, sliders and thumbs drag themselves, and elements marked
    /// <see cref="InteractiveProperty"/> handle their own presses: a mouse drag there never scrolls (only the cards'
    /// plain areas do), so interactive widgets keep working.
    /// </summary>
    bool OwnDrag(object? source)
    {
        for (var d = source as DependencyObject; d is not null && d != this; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase or TextBoxBase or Slider or Thumb or ScrollBar || GetInteractive(d)) return true;
        return false;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        _mTrack = false;
        if (!_panEnabled || IsTouch(e) || OwnDrag(e.OriginalSource)) return;
        _mTrack = true;
        _mPan = false;
        _mDown = e.GetPosition(this);
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (!_mTrack) return;
        if (e.LeftButton != MouseButtonState.Pressed || IsTouch(e)) { CancelMouse(); return; }
        var p = e.GetPosition(this);
        if (!_mPan)
        {
            var axis = ElasticScroll.Decide(p.X - _mDown.X, p.Y - _mDown.Y);
            if (axis == PanAxis.Undecided) return;
            if (axis == PanAxis.Horizontal || Max <= 0) { _mTrack = false; return; }
            _mPan = true;
            BeginPan(p.Y);
            CaptureMouse(); // a pressed button under the pointer lets go: no click after a scroll
            _mPrev = _mLast = (Environment.TickCount64, p.Y);
        }
        Drag(p.Y);
        _mPrev = _mLast;
        _mLast = (Environment.TickCount64, p.Y);
        e.Handled = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        _mTrack = false;
        if (!_mPan) return;
        _mPan = false;
        e.Handled = true;
        double v = 0;
        long dt = _mLast.T - _mPrev.T;
        if (dt > 0 && Environment.TickCount64 - _mLast.T < 80) v = -(_mLast.Y - _mPrev.Y) / dt * 1000; // still moving at release
        if (IsMouseCaptured) ReleaseMouseCapture();
        EndPan(Math.Clamp(v, -6000, 6000));
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_mPan) CancelMouse();
    }

    void CancelMouse()
    {
        _mTrack = false;
        if (!_mPan) return;
        _mPan = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        EndPan(0);
    }

    // ───────── wheel and touchpad ─────────

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Handled || _panning || Max <= 0) return; // a widget that uses the wheel itself keeps it
        e.Handled = true;
        double max = Max;
        // Keep adding to where it's going (not where an animation is now), so quick notches add up.
        double from = _wheelRest.IsEnabled ? _offset : Math.Clamp(_offset, 0, max);
        double raw = from + ElasticScroll.WheelDelta(e.Delta);
        if (raw >= 0 && raw <= max)
        {
            _wheelRest.Stop();
            AnimateTo(raw, 140, Anim.EaseOut);
            return;
        }
        if (!Elastic)
        {
            _wheelRest.Stop();
            AnimateTo(Math.Clamp(raw, 0, max), 140, Anim.EaseOut);
            return;
        }
        // Past an end: rubber band now, spring back once the wheel rests.
        raw = Math.Clamp(raw, -_viewport, max + _viewport);
        _offset = raw;
        Show(ElasticScroll.Display(raw, max, _viewport, true));
        _wheelRest.Stop();
        _wheelRest.Start();
    }

    // ───────── edit mode ─────────

    /// <summary>A widget being dragged in edit mode near the column's top or bottom: scroll a little that way.</summary>
    public void Nudge(double y)
    {
        double max = Max, h = RenderSize.Height;
        if (max <= 0 || h <= 0) return;
        const double Zone = 56, Step = 14;
        double d = y < _room + Zone ? -Step : y > h - _room - Zone ? Step : 0;
        if (d == 0) return;
        double to = Math.Clamp(_offset + d, 0, max);
        if (Math.Abs(to - _offset) < 0.1) return;
        _offset = to;
        Show(to);
    }
}
