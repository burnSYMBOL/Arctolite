using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Edges;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// A borderless, see-through, always-on-top window that never takes focus (edge handles, the Assist button, Orbit,
/// the gesture trail). It's placed in physical pixels on one monitor and keeps that placement when Windows changes
/// its scaling (moving between monitors with different DPI).
/// </summary>
internal class EdgesOverlay : Window
{
    readonly bool _clickThrough;
    PxRect _target;
    bool _placed;

    public IntPtr Hwnd { get; private set; }
    public MonitorInfo? Monitor { get; protected set; }

    /// <param name="needsClickThrough">
    /// It is (or later toggles to) click-through with WS_EX_TRANSPARENT: it keeps the layered 3.16.3 path
    /// (<see cref="CompositedWindow"/>). Otherwise it's composited by DWM unless that isn't safe here.
    /// </param>
    public EdgesOverlay(bool clickThrough, string title, bool needsClickThrough = false)
    {
        _clickThrough = clickThrough;
        Title = title;
        WindowStyle = WindowStyle.None;
        CompositedWindow.Setup(this, title, needsClickThrough || clickThrough);
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        FontFamily = Theme.UiFont;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);
        SourceInitialized += (_, _) =>
        {
            Hwnd = new WindowInteropHelper(this).Handle;
            EdgesWin32.MakeOverlay(Hwnd, _clickThrough);
            HwndSource.FromHwnd(Hwnd)?.AddHook(EdgesWin32.NoActivateHook);
        };
    }

    /// <summary>Places the window (physical pixels) and shows it without activating it.</summary>
    public void ShowAt(PxRect r)
    {
        _target = r;
        _placed = true;
        if (Hwnd == IntPtr.Zero) new WindowInteropHelper(this).EnsureHandle();
        EdgesWin32.Place(Hwnd, r);
        if (!IsVisible) Show();
        EdgesWin32.Place(Hwnd, r); // again: showing can nudge a window that changed DPI on the way
    }

    public PxRect Target => _target;

    /// <summary>Moves it without changing anything else (dragging the Assist button).</summary>
    public void MoveTo(PxRect r)
    {
        _target = r;
        EdgesWin32.Place(Hwnd, r);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        // Windows resized the window for the new scaling: put it back exactly where it belongs.
        // 3.20.2: after input (not at Send priority, which runs ahead of it: scaling flickers during a wake and a
        // re-place loop there could starve touches).
        if (_placed) Dispatcher.BeginInvoke(() => EdgesWin32.Place(Hwnd, _target), DispatcherPriority.Loaded);
        DpiChangedOnMonitor?.Invoke();
    }

    /// <summary>The window's scaling changed (a display's scale setting, or it moved to another display).</summary>
    public event Action? DpiChangedOnMonitor;

    /// <summary>A point in physical screen pixels, in this element's DIPs.</summary>
    public static Point Local(Visual v, (double X, double Y) screen)
    {
        try { return v.PointFromScreen(new Point(screen.X, screen.Y)); }
        catch (InvalidOperationException) { return new Point(screen.X, screen.Y); }
    }
}

/// <summary>Which kind of pointer a touch came from.</summary>
internal enum PointerKind { Touch, Pen, Mouse }

/// <summary>One pointer event: id, where (physical screen pixels), what, and how many touch contacts are down.</summary>
internal readonly record struct PointerEvent(int Id, double ScreenX, double ScreenY, PointerKind Kind, int Contacts, double TimeMs);

/// <summary>
/// Touch, pen and mouse on one element, as one stream of down/move/up events in screen pixels. Touch uses WPF's touch
/// events (each finger captured, so a swipe keeps reporting after it leaves a thin handle), the pen its stylus
/// events, and the mouse only real mouse input (WPF's mouse events promoted from touch or pen are ignored).
/// </summary>
internal sealed class PointerTracker
{
    readonly FrameworkElement _el;
    readonly HashSet<int> _touches = new();
    int _primary = int.MinValue;
    PointerKind _mouseKind = PointerKind.Mouse;
    static double _touchAsMouseLogged = double.NegativeInfinity;
    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    public static double Now => Clock.Elapsed.TotalMilliseconds;

    public event Action<PointerEvent>? Down, Move, Up;
    /// <summary>The primary pointer was lost without a proper up (capture taken away, window hidden).</summary>
    public event Action? Cancel;
    /// <summary>Another finger joined while the primary is down (for two-finger swipes).</summary>
    public event Action<int>? ContactsChanged;

    public bool IsDown => _primary != int.MinValue;
    public int Contacts => Math.Max(_touches.Count, IsDown ? 1 : 0);

    public PointerTracker(FrameworkElement el)
    {
        _el = el;
        // 3.19: leave whole-app efficiency mode first thing, at the earliest WPF event (stylus events come before the
        // touch ones they're promoted to): Edges input must stay instant. Cheap when it isn't on.
        el.PreviewStylusDown += (_, _) => Platform.Efficiency.Wake("Edges touch");
        el.PreviewTouchDown += (_, _) => Platform.Efficiency.Wake("Edges touch");
        el.PreviewMouseDown += (_, _) => Platform.Efficiency.Wake("Edges click");
        el.TouchDown += (_, e) =>
        {
            e.Handled = true;
            _touches.Add(e.TouchDevice.Id);
            el.CaptureTouch(e.TouchDevice);
            var p = Screen(e.GetTouchPoint(el).Position);
            if (!IsDown) { _primary = e.TouchDevice.Id; Down?.Invoke(new PointerEvent(_primary, p.X, p.Y, PointerKind.Touch, _touches.Count, Now)); }
            else ContactsChanged?.Invoke(_touches.Count);
        };
        el.TouchMove += (_, e) =>
        {
            e.Handled = true;
            if (e.TouchDevice.Id != _primary) return;
            var p = Screen(e.GetTouchPoint(el).Position);
            Move?.Invoke(new PointerEvent(_primary, p.X, p.Y, PointerKind.Touch, _touches.Count, Now));
        };
        el.TouchUp += (_, e) =>
        {
            e.Handled = true;
            int contacts = _touches.Count;
            _touches.Remove(e.TouchDevice.Id);
            el.ReleaseTouchCapture(e.TouchDevice);
            if (e.TouchDevice.Id != _primary) return;
            var p = Screen(e.GetTouchPoint(el).Position);
            _primary = int.MinValue;
            Up?.Invoke(new PointerEvent(e.TouchDevice.Id, p.X, p.Y, PointerKind.Touch, contacts, Now));
        };
        el.LostTouchCapture += (_, e) =>
        {
            // Released on purpose in TouchUp (already removed), or taken away: then the touch is over.
            if (!_touches.Remove(e.TouchDevice.Id)) return;
            if (e.TouchDevice.Id == _primary) { _primary = int.MinValue; Cancel?.Invoke(); }
        };

        el.StylusDown += (_, e) =>
        {
            if (!IsPen(e.StylusDevice) || IsDown) return;
            e.Handled = true;
            Stylus.Capture(el);
            var p = Screen(e.GetPosition(el));
            _primary = -2;
            Down?.Invoke(new PointerEvent(-2, p.X, p.Y, PointerKind.Pen, 1, Now));
        };
        el.StylusMove += (_, e) =>
        {
            if (!IsPen(e.StylusDevice) || _primary != -2) return;
            e.Handled = true;
            var p = Screen(e.GetPosition(el));
            Move?.Invoke(new PointerEvent(-2, p.X, p.Y, PointerKind.Pen, 1, Now));
        };
        el.StylusUp += (_, e) =>
        {
            if (!IsPen(e.StylusDevice) || _primary != -2) return;
            e.Handled = true;
            var p = Screen(e.GetPosition(el));
            _primary = int.MinValue;
            Stylus.Capture(null);
            Up?.Invoke(new PointerEvent(-2, p.X, p.Y, PointerKind.Pen, 1, Now));
        };
        el.LostStylusCapture += (_, _) => { if (_primary == -2) { _primary = int.MinValue; Cancel?.Invoke(); } };

        el.MouseLeftButtonDown += (_, e) =>
        {
            if (e.StylusDevice is not null || IsDown) return;
            e.Handled = true;
            el.CaptureMouse();
            var p = Screen(e.GetPosition(el));
            _primary = -1;
            // A touch or pen that reached WPF only as Windows' own mouse messages (marked with the touch signature)
            // is still a touch: touch-only handles must not hand it on as a mouse click.
            _mouseKind = EdgesWin32.CurrentMouseIsFromTouch() ? PointerKind.Touch : PointerKind.Mouse;
            if (_mouseKind != PointerKind.Mouse && Now - _touchAsMouseLogged > 60_000)
            {
                _touchAsMouseLogged = Now;
                Arctolite.Services.Log.Info("Arctolite Edges: a touch arrived as a mouse message (no WPF touch events); treated as touch");
            }
            Down?.Invoke(new PointerEvent(-1, p.X, p.Y, _mouseKind, 1, Now));
        };
        el.MouseMove += (_, e) =>
        {
            if (e.StylusDevice is not null || _primary != -1) return;
            var p = Screen(e.GetPosition(el));
            Move?.Invoke(new PointerEvent(-1, p.X, p.Y, _mouseKind, 1, Now));
        };
        el.MouseLeftButtonUp += (_, e) =>
        {
            if (e.StylusDevice is not null || _primary != -1) return;
            e.Handled = true;
            var p = Screen(e.GetPosition(el));
            _primary = int.MinValue;
            el.ReleaseMouseCapture();
            Up?.Invoke(new PointerEvent(-1, p.X, p.Y, _mouseKind, 1, Now));
        };
        el.LostMouseCapture += (_, _) => { if (_primary == -1) { _primary = int.MinValue; Cancel?.Invoke(); } };
    }

    /// <summary>Forgets the current pointer (and its capture) without raising Up or Cancel.</summary>
    public void Reset()
    {
        int p = _primary;
        _primary = int.MinValue;
        _touches.Clear();
        try
        {
            if (p == -1) _el.ReleaseMouseCapture();
            else if (p == -2) Stylus.Capture(null);
            else _el.ReleaseAllTouchCaptures();
        }
        catch { }
    }

    static bool IsPen(StylusDevice? d) => d?.TabletDevice?.Type == TabletDeviceType.Stylus;

    Point Screen(Point local)
    {
        try { return _el.PointToScreen(local); }
        catch (InvalidOperationException) { return local; }
    }
}

/// <summary>Small shared pieces for the Edges overlays: action icons, names and the glass look.</summary>
internal static class EdgesUi
{
    public static SystemAction? Action(string? key) => string.IsNullOrWhiteSpace(key) ? null : SystemActions.Get(key);

    /// <summary>The action's name, or a hint when it isn't on this PC (yet).</summary>
    public static string Name(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "Nothing";
        if (key == AppActionKeys.HandleDefault) return "Same as everywhere";
        EdgesAppActions.Ensure(key);
        if (Action(key) is { } a) return a.Name;
        return key switch
        {
            EdgeActions.Keyboard => "Keyboard",
            EdgeActions.Dictation => "Dictation",
            _ => key.StartsWith("app:", StringComparison.Ordinal) ? key[4..] : key,
        };
    }

    /// <summary>An action's icon: the app's own icon for apps, otherwise its Segoe Fluent glyph.</summary>
    public static FrameworkElement Icon(string? key, double size, Brush fg)
    {
        var a = Action(key);
        if (a?.AppKey is { } appKey && ArctoliteApps.All.FirstOrDefault(x => x.Key == appKey) is { } app)
        {
            var img = new Image { Width = size * 1.25, Height = size * 1.25, Source = AppHost.Icon(app, (int)Math.Ceiling(size * 2.5)), IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }
        var glyph = a is { Glyph.Length: > 0 } ? a.Glyph : key switch
        {
            EdgeActions.Keyboard => "",
            EdgeActions.Dictation => "",
            null or "" => "",
            _ => "",
        };
        var t = Ui.Icon(glyph, size, fg);
        t.IsHitTestVisible = false;
        return t;
    }

    public static Color ParseColor(string? hex, Color fallback)
    {
        try { return hex is { Length: > 0 } ? (Color)ColorConverter.ConvertFromString(hex) : fallback; }
        catch { return fallback; }
    }

    /// <summary>The dark glass used by Orbit, Assist and the labels (readable over anything).</summary>
    public static readonly SolidColorBrush Glass = Frozen(Color.FromArgb(0xD8, 0x1A, 0x1D, 0x26));
    public static readonly SolidColorBrush GlassHot = Frozen(Color.FromArgb(0xF0, 0x2E, 0x6B, 0xFF));
    public static readonly SolidColorBrush Rim = Frozen(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF));
    public static readonly SolidColorBrush White = Frozen(Colors.White);
    public static readonly SolidColorBrush Soft = Frozen(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF));

    static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}
