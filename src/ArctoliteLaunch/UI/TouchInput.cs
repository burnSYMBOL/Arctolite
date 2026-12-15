using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Arctolite.UI;

/// <summary>
/// Whether the last input was a finger or pen (rather than a mouse or touchpad). Buttons that a mouse sees on hover
/// stay visible while this is on, because a finger can't hover.
/// </summary>
public static class InputMode
{
    static bool _installed;
    static bool _touch;
    static readonly Stopwatch SinceStylus = new();

    public static bool Touch { get { Install(); return _touch; } }
    /// <summary>Raised when <see cref="Touch"/> flips.</summary>
    public static event Action? Changed;

    /// <summary>Starts watching every window's input (once).</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        // A touchscreen PC starts in touch mode; the first mouse or touchpad movement switches to hover.
        try { _touch = Tablet.TabletDevices.Cast<TabletDevice>().Any(t => t.Type == TabletDeviceType.Touch); } catch { }
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewStylusDownEvent, new StylusDownEventHandler((_, _) => { SinceStylus.Restart(); Set(true); }), true);
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewStylusMoveEvent, new StylusEventHandler((_, _) => SinceStylus.Restart()), true);
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) => { if (e.StylusDevice is null && !RecentStylus) Set(false); }), true);
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseMoveEvent, new MouseEventHandler(OnMouseMove), true);
    }

    static Point _lastMouse = new(double.NaN, double.NaN);

    /// <summary>
    /// Only a pointer that really moved counts: WPF also raises MouseMove when content moves under a still cursor
    /// (an answer streaming in), and that mustn't hide the buttons from a finger.
    /// </summary>
    static void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (e.StylusDevice is not null || sender is not Window w) return;
        Point at;
        try { at = w.PointToScreen(e.GetPosition(w)); } catch (InvalidOperationException) { return; }
        bool moved = !double.IsNaN(_lastMouse.X) && (at - _lastMouse).Length > 3;
        _lastMouse = at;
        if (_touch && moved && !RecentStylus) Set(false);
    }

    /// <summary>How long ago the last touch or pen contact in any of Arctolite's windows was (ms; infinity: none yet).</summary>
    public static double MsSinceStylus { get { Install(); return SinceStylus.IsRunning ? SinceStylus.Elapsed.TotalMilliseconds : double.PositiveInfinity; } }

    /// <summary>Windows sends a few mouse messages of its own right after a touch: they don't count as a mouse.</summary>
    static bool RecentStylus => SinceStylus.IsRunning && SinceStylus.ElapsedMilliseconds < 1500;

    static void Set(bool touch)
    {
        if (_touch == touch) return;
        _touch = touch;
        Changed?.Invoke();
    }

    /// <summary>
    /// <paramref name="button"/> shows while the pointer is over <paramref name="host"/>, while it has keyboard focus,
    /// and always while the last input was touch or pen. Hidden, it still takes clicks (a mouse hovers first anyway).
    /// </summary>
    public static void RevealOnHover(FrameworkElement host, FrameworkElement button)
    {
        Install();
        void Update() => button.Opacity = _touch || host.IsMouseOver || button.IsKeyboardFocusWithin ? 1 : 0;
        host.MouseEnter += (_, _) => Update();
        host.MouseLeave += (_, _) => Update();
        button.IsKeyboardFocusWithinChanged += (_, _) => Update();
        void OnChanged() => host.Dispatcher.BeginInvoke(Update);
        host.Loaded += (_, _) => { Changed -= OnChanged; Changed += OnChanged; Update(); };
        host.Unloaded += (_, _) => Changed -= OnChanged;
        Update();
    }
}

/// <summary>
/// Press-and-hold (finger or pen, ~0.5 s, cancelled by moving) and right-click both open an element's menu; so do the
/// Menu key and Shift+F10 when it has focus. A hold never also counts as a tap.
/// </summary>
public static class TouchHold
{
    static IInputElement Root(FrameworkElement el) => Window.GetWindow(el) is { } w ? w : el;

    public static void Attach(FrameworkElement el, Action open, bool rightClick = true)
    {
        var tracker = new PressHoldTracker();
        var clock = Stopwatch.StartNew();
        DispatcherTimer? timer = null;
        bool swallowUp = false;
        void Stop() { timer?.Stop(); }

        el.PreviewStylusDown += (_, e) =>
        {
            var p = e.GetPosition(Root(el)); // window coordinates: a strip panning under the finger moves the element too
            swallowUp = false;
            tracker.Up(); // a fresh press
            tracker.Down(p.X, p.Y, clock.Elapsed.TotalMilliseconds);
            if (timer is null)
            {
                timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(tracker.HoldMs) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    if (!tracker.Tick(clock.Elapsed.TotalMilliseconds + 1)) return;
                    swallowUp = true;
                    // Whatever took the press (a button) lets go, so lifting the finger doesn't also press it.
                    if (Mouse.Captured is DependencyObject c && (c == el || el.IsAncestorOf(c))) Mouse.Capture(null);
                    open();
                };
            }
            timer.Stop();
            timer.Start();
        };
        el.PreviewStylusMove += (_, e) =>
        {
            var p = e.GetPosition(Root(el));
            if (tracker.Move(p.X, p.Y)) Stop();
        };
        el.PreviewStylusUp += (_, _) => { Stop(); tracker.Up(); };
        el.LostStylusCapture += (_, _) => { if (tracker.State == PressHoldState.Pressed) { tracker.Cancel(); Stop(); } };
        el.ManipulationStarted += (_, _) => { tracker.Cancel(); Stop(); };
        el.Unloaded += (_, _) => { Stop(); tracker.Up(); };
        el.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (!swallowUp || e.StylusDevice is null) return;
            swallowUp = false;
            e.Handled = true;
        }), true);
        if (rightClick)
            el.MouseRightButtonUp += (_, e) =>
            {
                if (e.StylusDevice is not null) return; // the hold above handles fingers and pens
                e.Handled = true;
                open();
            };
        el.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift || e.Key == Key.System && e.SystemKey == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)
            {
                e.Handled = true;
                open();
            }
        };
    }
}

/// <summary>Pinch to zoom, drag to pan and double-tap to zoom in or back out, for a picture in a frame. Ctrl+wheel zooms too.</summary>
public static class PinchZoom
{
    public const double MaxScale = 6;

    public static void Attach(FrameworkElement frame, FrameworkElement content)
    {
        var m = new MatrixTransform();
        content.RenderTransform = m;
        content.RenderTransformOrigin = new Point(0, 0);
        frame.ClipToBounds = true;
        frame.IsManipulationEnabled = true;
        double Scale() => m.Matrix.M11;
        void Clamp()
        {
            var x = m.Matrix;
            double s = Math.Clamp(x.M11, 1, MaxScale);
            if (Math.Abs(s - x.M11) > 1e-6) x.ScaleAt(s / x.M11, s / x.M11, frame.ActualWidth / 2, frame.ActualHeight / 2);
            // Keep the picture covering the frame: no panning past its edges.
            double w = frame.ActualWidth, h = frame.ActualHeight;
            double minX = w - w * x.M11, minY = h - h * x.M22;
            x.OffsetX = Math.Clamp(x.OffsetX, Math.Min(0, minX), 0);
            x.OffsetY = Math.Clamp(x.OffsetY, Math.Min(0, minY), 0);
            if (x.M11 <= 1.0001) x = Matrix.Identity;
            m.Matrix = x;
        }
        void ZoomAt(double factor, Point at)
        {
            var x = m.Matrix;
            x.ScaleAt(factor, factor, at.X, at.Y);
            m.Matrix = x;
            Clamp();
        }
        frame.ManipulationStarting += (_, e) =>
        {
            e.ManipulationContainer = frame;
            e.Mode = ManipulationModes.Scale | ManipulationModes.Translate;
            e.Handled = true;
        };
        frame.ManipulationDelta += (_, e) =>
        {
            var d = e.DeltaManipulation;
            var x = m.Matrix;
            double f = Math.Max(d.Scale.X, d.Scale.Y);
            if (f > 0 && Math.Abs(f - 1) > 1e-4) x.ScaleAt(f, f, e.ManipulationOrigin.X, e.ManipulationOrigin.Y);
            if (x.M11 > 1.0001) x.Translate(d.Translation.X, d.Translation.Y);
            m.Matrix = x;
            Clamp();
            e.Handled = true;
        };
        frame.ManipulationInertiaStarting += (_, e) =>
        {
            e.TranslationBehavior.DesiredDeceleration = 0.004;
            e.ExpansionBehavior.DesiredDeceleration = 0.0002;
            e.Handled = true;
        };
        frame.ManipulationBoundaryFeedback += (_, e) => e.Handled = true;
        Point? drag = null;
        // Double-tap with a finger (timed here: a manipulated frame may not get promoted mouse clicks).
        var lastTap = Stopwatch.StartNew();
        Point lastTapAt = new(double.NaN, double.NaN);
        frame.PreviewTouchDown += (_, e) =>
        {
            var p = e.GetTouchPoint(frame).Position;
            bool second = lastTap.ElapsedMilliseconds < 350 && (p - lastTapAt).Length < 40;
            lastTap.Restart();
            lastTapAt = second ? new Point(double.NaN, double.NaN) : p;
            if (!second) return;
            if (Scale() > 1.01) m.Matrix = Matrix.Identity;
            else ZoomAt(2.5, p);
        };
        frame.MouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice is not null) return; // fingers and pens: above and in the manipulation
            if (e.ClickCount == 2)
            {
                e.Handled = true;
                drag = null;
                if (Scale() > 1.01) m.Matrix = Matrix.Identity;
                else ZoomAt(2.5, e.GetPosition(frame));
                return;
            }
            // A mouse drags a zoomed picture around (fingers use the manipulation above).
            if (Scale() <= 1.01) return;
            drag = e.GetPosition(frame);
            frame.CaptureMouse();
            e.Handled = true;
        };
        frame.MouseMove += (_, e) =>
        {
            if (drag is not { } from || !frame.IsMouseCaptured) return;
            var now = e.GetPosition(frame);
            var x = m.Matrix;
            x.Translate(now.X - from.X, now.Y - from.Y);
            m.Matrix = x;
            Clamp();
            drag = now;
        };
        frame.MouseLeftButtonUp += (_, _) => { if (drag is not null) { drag = null; frame.ReleaseMouseCapture(); } };
        frame.PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            e.Handled = true;
            ZoomAt(e.Delta > 0 ? 1.2 : 1 / 1.2, e.GetPosition(frame));
        };
        frame.SizeChanged += (_, _) => Clamp();
    }
}
