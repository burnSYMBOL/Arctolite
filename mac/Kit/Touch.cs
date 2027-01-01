using System.Runtime.InteropServices;
using Arctolite.Services;
using Avalonia.Interactivity;
using Avalonia.Platform;

namespace Arctolite.UI;

/// <summary>
/// Fingers on a touchscreen Mac (macOS 27). A tap is a click already; here one finger scrolls what's under it and lets it roll on,
/// two fingers pinch (the trackpad's magnify event), holding is a right click, and on things that are dragged (<see cref="SetDrags"/>,
/// sliders by themselves) the finger is a mouse with its button down. Native/ArctoliteTouch.m listens; without a touchscreen nothing runs.
/// </summary>
public sealed unsafe class Touch
{
    /// <summary>A finger on this drags or draws; it doesn't scroll.</summary>
    public static readonly AttachedProperty<bool> DragsProperty = AvaloniaProperty.RegisterAttached<Touch, Control, bool>("Drags");
    public static void SetDrags(Control c, bool on) => c.SetValue(DragsProperty, on); public static bool GetDrags(Control c) => c.GetValue(DragsProperty);

    /// <summary>For something that knows fingers itself (a drawing board): one finger comes as real touch events, two as wheel and pinch. <c>cancel</c> takes back what the first finger began when a second one lands.</summary>
    public static readonly AttachedProperty<Action?> FingersProperty = AvaloniaProperty.RegisterAttached<Touch, Control, Action?>("Fingers");
    public static void SetFingers(Control c, Action cancel) => c.SetValue(FingersProperty, cancel); public static Action? GetFingers(Control c) => c.GetValue(FingersProperty);

    static string Where => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Frameworks", "libarctolitetouch.dylib")); static nint _lib; delegate* unmanaged<nint, nint, delegate* unmanaged<nint, int, int, double, double, double, double, void>, int> _attach; delegate* unmanaged<nint, int, double, double, void> _mouse;
    readonly TopLevel _top; nint _view; GCHandle _me; readonly Pointer _finger = new(0x70C4, PointerType.Touch, true); Control? _on, _board; bool _drags, _pinching; DispatcherTimer? _roll; Vector _speed; Point _at;
    Touch(TopLevel t) => _top = t;

    /// <summary>Listens for fingers on a window (does nothing before macOS 27 or without the library).</summary>
    public static void Watch(Window w) => w.Opened += (_, _) =>
    {
        try
        {
            if (MacApp.Headless || !OperatingSystem.IsMacOSVersionAtLeast(27) || !File.Exists(Where) || w.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle { NSView: not 0 } h) return;
            var t = new Touch(w) { _view = h.NSView }; if (_lib == 0) _lib = NativeLibrary.Load(Where); t._attach = (delegate* unmanaged<nint, nint, delegate* unmanaged<nint, int, int, double, double, double, double, void>, int>)NativeLibrary.GetExport(_lib, "touch_attach"); t._mouse = (delegate* unmanaged<nint, int, double, double, void>)NativeLibrary.GetExport(_lib, "touch_mouse");
            t._me = GCHandle.Alloc(t); _ = t._attach(t._view, GCHandle.ToIntPtr(t._me), &Told); w.Closing += (_, _) => t.StopRolling(); // (the view ends with its window, and with it the listener)
        }
        catch (Exception e) { Log.Error("Touchscreen", e); }
    };
    [UnmanagedCallersOnly] static void Told(nint me, int what, int phase, double x, double y, double a, double b) { try { (GCHandle.FromIntPtr(me).Target as Touch)?.On(what, phase, new Point(x, y), a, b); } catch (Exception e) { Log.Error("Touchscreen", e); } }
    /// <summary>For the checks: the same as fingers would do. Mouse events that would go to macOS go to <paramref name="mouse"/>.</summary>
    internal static Action<int, int, Point, double, double> Pretend(TopLevel t, Action<int, Point> mouse) { var f = new Touch(t) { _pretend = mouse }; return f.On; }
    Action<int, Point>? _pretend; void Mouse(int what, Point p) { if (_pretend is not null) _pretend(what, p); else if (_view != 0) _mouse(_view, what, p.X, p.Y); }

    void On(int what, int phase, Point p, double a, double b)
    {
        StopRolling();
        switch (what)
        {
            case 1:
                if (phase == 1) { _on = _top.InputHitTest(p) as Control; _drags = _on is not null && _on.GetSelfAndVisualAncestors().OfType<Control>().Any(c => GetDrags(c) || c.Classes.Contains("drags") || c is GlassSlider or Slider or Avalonia.Controls.Primitives.Thumb); if (_drags) Mouse(1, p); }
                if (phase == 1 && _on?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => GetFingers(c) is not null) is { } board && !_drags) { _board = board; _on.RaiseEvent(new PointerPressedEventArgs(_on, _finger, _top, p, Now, Down, KeyModifiers.None)); p += new Vector(a, b); phase = 2; }
                if (_board is { } bd) { if (phase == 4) GetFingers(bd)?.Invoke(); if (phase <= 2) bd.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, bd, _finger, _top, p, Now, Down, KeyModifiers.None)); else { bd.RaiseEvent(new PointerReleasedEventArgs(bd, _finger, _top, p, Now, new PointerPointProperties(), KeyModifiers.None, MouseButton.Left)); _finger.Capture(null); _board = null; _on = null; } return; }
                if (_on is null) return;
                if (_drags) { if (phase == 1) p += new Vector(a, b); Mouse(phase >= 3 ? 3 : 2, p); if (phase >= 3) { _on = null; _drags = false; } return; }
                if (phase <= 2) { Wheel(p, new Vector(a, b)); return; }
                _at = p; _speed = new Vector(a, b); if (phase == 3 && _speed.Length > 80 && !_pinching) Roll(); else _on = null;
                break;
            case 4: // two fingers always scroll
                if (phase == 1) { if (_board is not null) On(1, 4, p, 0, 0); if (_drags && _on is not null) Mouse(3, p); _drags = false; _on = _top.InputHitTest(p) as Control; }
                if (phase <= 2) Wheel(p, new Vector(a, b)); else { _at = p; _speed = new Vector(a, b); if (phase == 3 && _speed.Length > 80 && !_pinching && GetFingersAbove(_on) is null) Roll(); else _on = null; }
                break;
            case 2:
                if (phase == 1) { _pinching = true; if (_drags) { Mouse(3, p); _drags = false; } }
                if (phase >= 3) { _pinching = false; return; }
                if ((_top.InputHitTest(p) as Control) is { } c && a > 0) c.RaiseEvent(new PointerDeltaEventArgs(InputElement.PointerTouchPadGestureMagnifyEvent, c, _finger, _top, p, Now, new PointerPointProperties(), KeyModifiers.None, new Vector(a - 1, a - 1)));
                break;
            case 3: if (phase == 1 && !_drags) Mouse(4, p); break;
        }
    }
    static Control? GetFingersAbove(Control? c) => c?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(x => GetFingers(x) is not null);
    static PointerPointProperties Down => new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
    static ulong Now => (ulong)Environment.TickCount64;
    /// <summary>Points moved, in the wheel's own measure (one notch is 50).</summary>
    void Wheel(Point p, Vector by) { if (_on is { } c && by != default) c.RaiseEvent(new PointerWheelEventArgs(c, _finger, _top, p, Now, new PointerPointProperties(), KeyModifiers.None, by / 50)); }
    /// <summary>After the finger lets go it rolls on and slows down, as on an iPhone. The timer only lives that long.</summary>
    void Roll() { long last = Environment.TickCount64; _roll = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(8) }; _roll.Tick += (_, _) => { long now = Environment.TickCount64; double s = Math.Min(0.05, (now - last) / 1000.0); if (s <= 0) return; last = now; Wheel(_at, _speed * s); _speed *= Math.Pow(0.135, s * 3); if (_speed.Length < 12 || _on?.IsAttachedToVisualTree() != true) StopRolling(); }; _roll.Start(); }
    void StopRolling() { if (_roll is null) return; _roll.Stop(); _roll = null; _on = null; }
}
