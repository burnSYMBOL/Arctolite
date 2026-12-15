using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Edges;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// One edge handle on one monitor: a thin translucent bar a few pixels in from the screen edge, inside a slightly
/// wider invisible touch strip. It never takes focus. While a finger, pen or the mouse swipes from it, a trail and a
/// live label ("→ Keyboard") show what letting go will do; letting go back at the edge cancels.
/// <para>
/// At 0 % opacity the bar isn't drawn at all, but the touch strip still takes touches: its background has alpha 1/255
/// (a layered window's fully transparent pixels get no input).
/// </para>
/// <para>
/// Sliding along a handle whose slides are set to volume or brightness sets the level continuously while the finger
/// moves (<see cref="LevelSlide"/>), with a live meter.
/// </para>
/// <para>
/// Touch-only handles (the top and bottom bands, <see cref="HandleConfig.TouchOnly"/>) let the mouse through: the first
/// real mouse move over the band makes the window click-through (WS_EX_TRANSPARENT), so the clicks, hovers and wheel
/// that follow reach the app underneath; once the pointer leaves the band (or rests for a while) the band takes
/// touches again. A mouse click that still lands on the band (the pointer was already resting there) is handed on by
/// pressing the button again through the now click-through window. Only touch and pen swipes from the band are
/// gestures. On every handle, a tap when nothing is set for taps is handed on to the app underneath as a click.
/// Only a real mouse counts (<see cref="TouchOnlyMouse"/>): the made-up moves Windows and WPF send at a still cursor
/// (over the home screen they come all the time) leave the band taking touches.
/// </para>
/// <para>
/// While it's touched the bar shows at its interaction opacity, then fades back to its resting opacity
/// (<see cref="HandleOpacity"/>). Look changes from the settings apply at once (<see cref="Apply"/> sets the value
/// outright, so an earlier fade's held value can't keep the old opacity on screen).
/// </para>
/// </summary>
internal sealed class HandleWindow : EdgesOverlay
{
    readonly EdgesService _svc;
    readonly Grid _root = new() { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
    readonly Border _bar = new() { IsHitTestVisible = false };
    readonly ScaleTransform _barScale = new(1, 1);
    readonly PointerTracker _ptr;
    readonly TapTracker _taps = new();
    readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(SwipeThresholds.Default.HoldMs) };
    readonly DispatcherTimer _still = new() { Interval = TimeSpan.FromMilliseconds(SwipeThresholds.Default.SwipeHoldMs + 20) };
    readonly DispatcherTimer _singleTap = new() { Interval = TimeSpan.FromMilliseconds(330) };
    readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(HandleOpacity.ReleaseHoldMs) };
    readonly HandleOpacityState _look = new();
    readonly TouchOnlyMouse _realMouse = new();
    readonly List<SwipeSample> _samples = new();
    int _maxContacts;
    bool _consumed, _hidden, _closed;
    double _lastPreview;
    OrbitWindow? _orbit;
    GestureOverlay? _trail;
    (double X, double Y) _lastScreen;
    // A continuous volume or brightness slide in progress.
    LevelKind _levelKind;
    bool _levelInverted, _levelActive, _levelAnchorNow;
    LevelSlide? _level;
    int _lastLevel = -1, _levelTouch;
    // Touch-only handles: the mouse is being let through.
    readonly DispatcherTimer _mouseWatch = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly DispatcherTimer _tapThrough = new() { Interval = TimeSpan.FromMilliseconds(260) };
    bool _mouseThrough;
    (int X, int Y) _mouseAt;
    // Where the pointer was when the band last took touches again: Windows sends made-up mouse moves when windows
    // change under a resting pointer (re-raising, showing), and those mustn't make the band click-through again.
    (int X, int Y)? _restAt;
    double _mouseStillSince;
    // 3.19.1: what the window procedure saw, before WPF (and the efficiency wake) handle it: the last touch or pen
    // contact, and whether the last mouse message was made up by Windows from touch or pen.
    double _lastContactAt = double.NegativeInfinity, _mouseMsgAt = double.NegativeInfinity;
    bool _mouseMsgFromTouch, _ecoAtDown;

    public HandleConfig Config { get; private set; } = new();

    public HandleWindow(EdgesService svc) : base(false, "Arctolite Edges handle", needsClickThrough: true)
    {
        _svc = svc;
        _bar.RenderTransform = _barScale;
        _bar.RenderTransformOrigin = new Point(0.5, 0.5);
        _root.Children.Add(_bar);
        Content = _root;
        _ptr = new PointerTracker(_root);
        _ptr.Down += OnDown;
        _ptr.Move += OnMove;
        _ptr.Up += OnUp;
        _ptr.Cancel += () => Finish(null);
        _ptr.ContactsChanged += n => _maxContacts = Math.Max(_maxContacts, n);
        _hold.Tick += (_, _) => { _hold.Stop(); OnHold(); };
        _still.Tick += (_, _) => { _still.Stop(); Preview(force: true); };
        _singleTap.Tick += (_, _) => { _singleTap.Stop(); _taps.Reset(); RunGesture(EdgeGesture.Tap); };
        _settle.Tick += (_, _) => { _settle.Stop(); Settle(); };
        Closed += (_, _) => { _closed = true; _hold.Stop(); _still.Stop(); _singleTap.Stop(); _mouseWatch.Stop(); _tapThrough.Stop(); _settle.Stop(); };
        InputMode.Install();
        SourceInitialized += (_, _) => HwndSource.FromHwnd(Hwnd)?.AddHook(InputHook);
        _root.MouseMove += (_, e) =>
        {
            if (!Config.TouchOnly || _ptr.IsDown) return;
            var c = EdgesWin32.Cursor();
            if (e.StylusDevice is not null || MouseFromTouch) { _realMouse.Touched(c, PointerTracker.Now); return; }
            if (_restAt is { } r && r == c) return; // not a real move
            // Made-up moves at a still cursor (z-order changes, WPF re-checking what's under it) aren't the mouse.
            if (!_realMouse.IsRealMove(c, PointerTracker.Now, MsSinceContact)) return;
            LetMouseThrough("the mouse moved over it");
        };
        _root.MouseRightButtonDown += (_, e) =>
        {
            if (!Config.TouchOnly || e.StylusDevice is not null) return;
            e.Handled = true;
            // 3.19.1: a press is handed on only for a real mouse (a pressed button that a finger then moves is a drag).
            var d = BandHandOn.ForMouseDown(MouseFromTouch, MsSinceContact);
            if (d.Kind != HandOnKind.MousePress) { LogBand("right button: " + d.Reason + "; not handed on"); return; }
            LetMouseThrough("right click");
            EdgesWin32.PressMouse(right: true);
        };
        _mouseWatch.Tick += (_, _) => WatchMouse();
        _tapThrough.Tick += (_, _) => { _tapThrough.Stop(); if (!_mouseThrough) { _restAt = EdgesWin32.Cursor(); SetThrough(false, "the handed-on click is done"); } };
        DpiChangedOnMonitor += () => _svc.ScheduleRebuild();
        // 3.21: the moment any finger or pen touches the screen (seen by the raw touch reports, on their own thread,
        // whatever window is under it), a band letting the mouse through takes touches again: a swipe that follows
        // starts on the band, not on the app underneath.
        try
        {
            var pm = Input.PointerMonitor.Instance;
            pm.Use(this);
            pm.RawContactStarted += OnRawContact;
            Closed += (_, _) => { try { pm.RawContactStarted -= OnRawContact; pm.Release(this); } catch { } };
        }
        catch (Exception ex) { Log.Info("Edges handle: touch reports unavailable: " + ex.Message); }
    }

    void OnRawContact()
    {
        if (!_mouseThrough || _closed) return;
        Dispatcher.BeginInvoke(() => { if (_mouseThrough) StopMouseThrough("a finger touched the screen"); }, DispatcherPriority.Send);
    }

    /// <summary>Applies the handle's settings and places it on a monitor.</summary>
    public void Apply(HandleConfig cfg, MonitorInfo mon)
    {
        Config = cfg;
        Monitor = mon;
        var p = HandleGeometry.Place(cfg, mon);
        LogPlacement(p.Window, mon);
        bool vertical = cfg.Side is EdgeSide.Left or EdgeSide.Right;
        double bar = Math.Max(2, cfg.Thickness);
        _bar.CornerRadius = new CornerRadius(bar / 2);
        _bar.Background = new SolidColorBrush(EdgesUi.ParseColor(cfg.Color, Colors.White));
        bool needBar = HandleOpacity.BarNeeded(cfg.Opacity, cfg.InteractionOpacity);
        _bar.Visibility = needBar ? Visibility.Visible : Visibility.Collapsed;
        // Set outright (not animated): a fade's held end value would otherwise keep the old opacity on screen until
        // the handle was next touched.
        Anim.Set(_bar, OpacityProperty, _look.Target(cfg.Opacity, cfg.InteractionOpacity));
        _bar.Width = vertical ? bar : double.NaN;
        _bar.Height = vertical ? double.NaN : bar;
        _bar.HorizontalAlignment = cfg.Side switch { EdgeSide.Left => HorizontalAlignment.Left, EdgeSide.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Stretch };
        _bar.VerticalAlignment = cfg.Side switch { EdgeSide.Top => VerticalAlignment.Top, EdgeSide.Bottom => VerticalAlignment.Bottom, _ => VerticalAlignment.Stretch };
        // A soft glow so a white bar is still visible on a white page (and a dark one on black).
        _bar.Effect = needBar ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.5, Color = Colors.Black, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance } : null;
        if (!cfg.TouchOnly && _mouseThrough) StopMouseThrough("the handle takes the mouse now");
        // Never left click-through by accident (nothing is being let through right now): a swipe would reach the
        // window underneath instead.
        if (!_mouseThrough && !_tapThrough.IsEnabled && EdgesWin32.IsClickThrough(Hwnd)) SetThrough(false, "re-applied while nothing was being let through", always: true);
        Title = "Arctolite Edges: " + cfg.Name;
        AutomationProperties.SetName(this, cfg.Name);
        if (!_hidden) ShowAt(p.Window);
    }

    string? _placedLog;

    /// <summary>The top and bottom bands log where they went (once per change): "it doesn't work" starts with "where is it?".</summary>
    void LogPlacement(PxRect r, MonitorInfo mon)
    {
        if (!Horizontal) return;
        var line = $"Arctolite Edges: {Config.Name} ({mon.Device}) at {r.X},{r.Y} {r.Width}×{r.Height} px; screen {mon.Bounds.X},{mon.Bounds.Y} {mon.Bounds.Width}×{mon.Bounds.Height}, work area {mon.Work.X},{mon.Work.Y} {mon.Work.Width}×{mon.Work.Height}, scale {mon.Scale:0.##}"
            + (HandleGeometry.OutsideWork(mon, r) ? " (over the taskbar)" : "");
        if (line == _placedLog) return;
        _placedLog = line;
        Log.Info(line);
    }

    bool Horizontal => Config.Side is EdgeSide.Top or EdgeSide.Bottom;

    /// <summary>A finished touch on the top or bottom band: what it was and why it did (or didn't) do something.</summary>
    void LogBand(string what)
    {
        if (Horizontal) Log.Info($"Arctolite Edges: {Config.Name}: {what}");
    }

    /// <summary>The interaction opacity is being changed in the settings: show it on the bar for a moment.</summary>
    public void PreviewInteraction()
    {
        if (_closed || _hidden || _ptr.IsDown) return;
        _look.Preview(PointerTracker.Now);
        ShowLook();
        _settle.Stop();
        _settle.Interval = TimeSpan.FromMilliseconds(HandleOpacity.ReleaseHoldMs);
        _settle.Start();
    }

    /// <summary>Fades the bar to what its phase wants (instantly with Reduce motion).</summary>
    void ShowLook()
    {
        double to = _look.Target(Config.Opacity, Config.InteractionOpacity);
        double ms = HandleOpacity.FadeMs(_look.Phase, Anim.Reduced, Anim.Enabled);
        if (ms <= 0) Anim.Set(_bar, OpacityProperty, to);
        else Anim.To(_bar, OpacityProperty, to, ms);
    }

    void Settle()
    {
        if (_look.Tick(PointerTracker.Now)) ShowLook();
        else if (_look.SettleAt is { } at) { _settle.Interval = TimeSpan.FromMilliseconds(Math.Max(15, at - PointerTracker.Now)); _settle.Start(); }
    }

    public void SetHidden(bool hidden, string? why = null)
    {
        if (_closed) return;
        if (hidden == _hidden && (hidden || IsVisible)) return;
        if (hidden != _hidden) Log.Note($"Arctolite Edges: {Config.Name} ({Monitor?.Device}) " + (hidden ? "hidden: " + (why ?? "asked to") : "shown again"));
        _hidden = hidden;
        if (hidden)
        {
            if (_ptr.IsDown) Finish(null);
            _settle.Stop();
            _look.Reset();
            Anim.Set(_bar, OpacityProperty, Config.Opacity);
            if (_mouseThrough) StopMouseThrough("hidden");
            Hide();
        }
        else if (Monitor is { } mon)
        {
            ShowAt(HandleGeometry.Place(Config, mon).Window);
            if (!_mouseThrough && !_tapThrough.IsEnabled && EdgesWin32.IsClickThrough(Hwnd)) SetThrough(false, "shown again", always: true);
        }
    }

    // ───────── a touch on the handle ─────────

    (double X, double Y) Dip(PointerEvent e)
    {
        var m = Monitor!;
        return HandleGeometry.ToDip(m, e.ScreenX, e.ScreenY);
    }

    SwipeThresholds Thresholds
    {
        get
        {
            var m = Monitor!;
            double span = (Config.Side is EdgeSide.Left or EdgeSide.Right ? m.Bounds.Width : m.Bounds.Height) / m.Scale;
            return SwipeThresholds.Default.ForScreen(span);
        }
    }

    void OnDown(PointerEvent e)
    {
        Platform.Efficiency.Wake("Edges handle"); // 3.19: first thing (already done by the tracker's preview events; cheap)
        if (Monitor is null) return;
        if (e.Kind == PointerKind.Mouse && Config.TouchOnly)
        {
            var d = BandHandOn.ForMouseDown(MouseFromTouch, MsSinceContact);
            if (d.Kind == HandOnKind.MousePress)
            {
                // The pointer was resting on the band: hand the click to the app underneath.
                _ptr.Reset();
                LogBand(d.Reason);
                LetMouseThrough("mouse click");
                EdgesWin32.PressMouse(right: false);
                return;
            }
            // 3.19.1: anything that may be a finger is a gesture, never a press handed on (the finger would then drag
            // whatever is underneath: a window's bottom border, i.e. a resize).
            LogBand(d.Reason);
            e = e with { Kind = PointerKind.Touch };
        }
        if (e.Kind != PointerKind.Mouse)
        {
            _realMouse.Touched(EdgesWin32.Cursor(), PointerTracker.Now);
            _lastContactAt = PointerTracker.Now;
            // A touch reached the band, so it takes input; a stale "letting the mouse through" mustn't outlive it.
            if (_mouseThrough) StopMouseThrough("a touch arrived");
        }
        _svc.CloseTransient();
        _samples.Clear();
        _consumed = false;
        _orbit = null;
        _levelActive = false;
        _level = null;
        _lastLevel = -1;
        _levelTouch++;
        _maxContacts = Math.Max(1, e.Contacts);
        var (x, y) = Dip(e);
        _samples.Add(new SwipeSample(x, y, e.TimeMs));
        _lastScreen = (e.ScreenX, e.ScreenY);
        _hold.Stop(); _hold.Start();
        // The bar fades in to its interaction opacity under the finger, and swells a little ("haptic").
        _settle.Stop();
        _look.Down();
        ShowLook();
        if (HandleOpacity.Interacting(Config.Opacity, Config.InteractionOpacity) <= 0) return;
        bool vertical = Config.Side is EdgeSide.Left or EdgeSide.Right;
        if (vertical) Anim.To(_barScale, ScaleTransform.ScaleXProperty, 1.8, 140, Anim.Spring);
        else Anim.To(_barScale, ScaleTransform.ScaleYProperty, 1.8, 140, Anim.Spring);
    }

    void OnMove(PointerEvent e)
    {
        _lastScreen = (e.ScreenX, e.ScreenY);
        if (_orbit is not null) { _orbit.DragTo(_lastScreen); return; }
        if (_consumed || Monitor is null) return;
        _maxContacts = Math.Max(_maxContacts, e.Contacts);
        var (x, y) = Dip(e);
        var first = _samples[0];
        _samples.Add(new SwipeSample(x, y, e.TimeMs));
        if (Math.Abs(x - first.X) > SwipeThresholds.Default.TapSlop || Math.Abs(y - first.Y) > SwipeThresholds.Default.TapSlop) _hold.Stop();
        if (_levelActive || TryBeginLevel()) { UpdateLevel(); return; }
        _still.Stop(); _still.Start();
        Preview(force: false);
    }

    // ───────── continuous volume and brightness ─────────

    bool Vertical => Config.Side is EdgeSide.Left or EdgeSide.Right;

    /// <summary>The finger started sliding along a handle whose slides are volume or brightness: from now on it sets the level.</summary>
    bool TryBeginLevel()
    {
        if (_maxContacts > 1 || Monitor is null) return false;
        var r = SwipeClassifier.Classify(_samples, Config.Side, _maxContacts, PointerTracker.Now, Thresholds, drawing: false);
        // 3.21: a Volume or Brightness slider on any swipe or slide starts here too (not only steps on the slides).
        var (kind, inverted) = LevelSlide.LiveFor(r.Gesture, ActionFor(r.Gesture), ActionFor(EdgeGesture.SlideUp), ActionFor(EdgeGesture.SlideDown), Config.ContinuousSlides);
        if (kind == LevelKind.None) return false;
        // A slider started by a swipe in is anchored where the finger is now (it then slides along the edge).
        _levelAnchorNow = r.Gesture is not (EdgeGesture.SlideUp or EdgeGesture.SlideDown);
        _levelActive = true;
        _levelKind = kind;
        _levelInverted = inverted;
        _hold.Stop();
        _still.Stop();
        _trail?.FadeTrail();
        if (kind == LevelKind.Volume)
        {
            var v = Platform.SystemVolume.Get();
            if (v is null) { NoLevel("Volume can't be changed"); return true; }
            StartLevel(v.Value.level * 100);
        }
        else
        {
            // WMI is slow: read the brightness off the UI thread; the slide catches up once it's known.
            int touch = _levelTouch;
            Task.Run(EdgesBrightness.Read).ContinueWith(t =>
            {
                if (touch != _levelTouch || !_levelActive) return;
                if ((t.IsFaulted ? null : t.Result) is not { } b) { NoLevel("No screen here lets its brightness be changed"); return; }
                StartLevel(b);
                UpdateLevel();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        return true;
    }

    void StartLevel(double startLevel)
    {
        var m = Monitor!;
        double span = (Vertical ? m.Bounds.Height : m.Bounds.Width) / m.Scale;
        var first = _levelAnchorNow ? _samples[^1] : _samples[0];
        _level = new LevelSlide(0, span, Vertical ? first.Y : first.X, startLevel, increaseTowardsStart: !_levelInverted);
    }

    void NoLevel(string why)
    {
        _consumed = true;
        _level = null;
        _svc.Flash(why, _lastScreen);
    }

    void UpdateLevel()
    {
        if (_level is null || Monitor is null || _samples.Count == 0) return;
        var last = _samples[^1];
        int pct = _level.LevelAt(Vertical ? last.Y : last.X);
        bool volume = _levelKind == LevelKind.Volume;
        if (pct != _lastLevel)
        {
            if (volume)
            {
                Platform.SystemVolume.Set(pct / 100f); // (also unmutes)
            }
            else EdgesSystemActions.SetBrightnessLive(pct);
            _lastLevel = pct;
        }
        _trail ??= _svc.TrailFor(Monitor);
        _trail.ShowLevel(volume ? "Volume" : "Brightness", pct, _lastScreen, Config.Side);
    }

    // ───────── touch-only handles: the mouse goes through ─────────

    void LetMouseThrough(string why)
    {
        if (Hwnd == IntPtr.Zero) return;
        SetThrough(true, "letting the mouse through: " + why + "; touches go to the window underneath until the pointer leaves or rests");
        _mouseThrough = true;
        _mouseAt = EdgesWin32.Cursor();
        _mouseStillSince = PointerTracker.Now;
        if (!_mouseWatch.IsEnabled) _mouseWatch.Start();
    }

    /// <summary>Takes touches again once the pointer has left the band, or has rested for a while (it may be a touch that's coming next).</summary>
    void WatchMouse()
    {
        if (!_mouseThrough) { _mouseWatch.Stop(); return; }
        var c = EdgesWin32.Cursor();
        if (c != _mouseAt) { _mouseAt = c; _mouseStillSince = PointerTracker.Now; }
        var t = Target;
        bool inside = c.X >= t.X - 2 && c.X < t.Right + 2 && c.Y >= t.Y - 2 && c.Y < t.Bottom + 2;
        if (!inside) StopMouseThrough("the pointer left");
        else if (PointerTracker.Now - _mouseStillSince > 1200) StopMouseThrough("the pointer rested");
    }

    void StopMouseThrough(string why)
    {
        _mouseThrough = false;
        _mouseWatch.Stop();
        _restAt = EdgesWin32.Cursor();
        if (!_tapThrough.IsEnabled) SetThrough(false, why);
    }

    /// <summary>
    /// Every switch of the window between taking touches and letting everything through (WS_EX_TRANSPARENT), logged for
    /// the top and bottom bands: while it's on, a swipe there goes to the window underneath.
    /// </summary>
    void SetThrough(bool on, string why, bool always = false)
    {
        if (Hwnd == IntPtr.Zero) return;
        bool was = EdgesWin32.IsClickThrough(Hwnd);
        EdgesWin32.SetClickThrough(Hwnd, on);
        if (was == on || !Horizontal) return;
        // Rate-limited: a mouse hovering over the band switches it on and off all the time.
        double now = PointerTracker.Now;
        if (!always && now - _throughLogAt < 5000) { _throughLogSkipped++; return; }
        LogBand("click-through " + (on ? "on" : "off") + " (" + why + ")" + (_throughLogSkipped > 0 ? $" [{_throughLogSkipped} switches not logged]" : ""));
        _throughLogAt = now;
        _throughLogSkipped = 0;
    }
    double _throughLogAt = double.NegativeInfinity;
    int _throughLogSkipped;

    /// <summary>
    /// Sees input in the window procedure, before WPF raises any event for it (and before the efficiency wake runs, which
    /// may look at other windows): a touch or pen contact going down (wakes from efficiency mode at the earliest point),
    /// and whether a mouse message was made up from touch or pen (its extra info is only reliable here).
    /// </summary>
    IntPtr InputHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case EdgesWin32.WM_POINTERDOWN when EdgesWin32.PointerIsTouchOrPen(wParam):
                _ecoAtDown = Platform.Efficiency.IsOn;
                _lastContactAt = PointerTracker.Now;
                Platform.Efficiency.Wake("Edges touch");
                break;
            case EdgesWin32.WM_LBUTTONDOWN or EdgesWin32.WM_RBUTTONDOWN or EdgesWin32.WM_MOUSEMOVE:
                _mouseMsgFromTouch = EdgesWin32.CurrentMouseIsFromTouch();
                _mouseMsgAt = PointerTracker.Now;
                if (_mouseMsgFromTouch && msg != EdgesWin32.WM_MOUSEMOVE) _lastContactAt = PointerTracker.Now;
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>The mouse message being handled was made up from touch or pen (checked in the window procedure, and now).</summary>
    bool MouseFromTouch => EdgesWin32.CurrentMouseIsFromTouch() || _mouseMsgFromTouch && PointerTracker.Now - _mouseMsgAt < 250;

    /// <summary>How long ago (ms) the last touch or pen contact on this handle or any Arctolite window was.</summary>
    double MsSinceContact => Math.Min(InputMode.MsSinceStylus, PointerTracker.Now - _lastContactAt);

    /// <summary>A touch tap on a touch-only band that has nothing set for taps: the app underneath gets it as a click.</summary>
    void PassTapThrough(bool right = false)
    {
        // Only ever after the finger has lifted: a complete click, never a press that a moving finger could drag.
        if (Hwnd == IntPtr.Zero || _ptr.IsDown) return;
        SetThrough(true, right ? "handing a hold on as a right click" : "handing a tap on as a click");
        EdgesWin32.ClickAt((int)Math.Round(_lastScreen.X), (int)Math.Round(_lastScreen.Y), right);
        _tapThrough.Stop();
        _tapThrough.Start();
    }

    void OnUp(PointerEvent e)
    {
        _lastScreen = (e.ScreenX, e.ScreenY);
        if (e.Kind != PointerKind.Mouse) _realMouse.Touched(EdgesWin32.Cursor(), PointerTracker.Now); // the cursor rests where the finger lifted
        if (_orbit is not null) { var o = _orbit; _orbit = null; o.DragEnd(_lastScreen); Finish(null); return; }
        if (_consumed || Monitor is null) { Finish(null); return; }
        _maxContacts = Math.Max(_maxContacts, e.Contacts);
        var (x, y) = Dip(e);
        _samples.Add(new SwipeSample(x, y, e.TimeMs));
        if (_levelActive)
        {
            UpdateLevel();
            _levelActive = false;
            _levelTouch++;
            Finish(null, keepTrail: true);
            _trail = null;
            if (_level is not null && _lastLevel >= 0 && _svc.TrailFor(Monitor) is { } tr) tr.Flash(_levelKind == LevelKind.Volume ? $"Volume  {Math.Max(0, _lastLevel)} %" : $"Brightness  {Math.Max(0, _lastLevel)} %", _lastScreen);
            return;
        }
        var r = SwipeClassifier.Classify(_samples, Config.Side, _maxContacts, e.TimeMs, Thresholds, EdgesApp.Config.DrawingOn(Config));
        // 3.19.1: what (if anything) the window underneath gets. Only a tap or hold that stayed put; a swipe never.
        var hand = BandHandOn.ForTouch(r, SwipeClassifier.MaxDrift(_samples), Config.Side, Config.TouchOnly,
            ActionFor(EdgeGesture.Tap) is not null, ActionFor(EdgeGesture.DoubleTap) is not null, ActionFor(EdgeGesture.Hold) is not null, Thresholds);
        if (Horizontal)
        {
            var first = _samples[0];
            LogBand(e.Kind.ToString().ToLowerInvariant() + " " + SwipeClassifier.Explain(r, Config.Side, ActionFor(r.Gesture) is { } act ? EdgesUi.Name(act) : null, Thresholds)
                + $"; {hand.Reason}; {_samples.Count} samples over {e.TimeMs - first.TimeMs:0} ms" + (_ecoAtDown ? "; woke from efficiency mode" : ""));
        }
        _ecoAtDown = false;
        switch (r.Gesture)
        {
            case EdgeGesture.Draw:
                var pts = _samples.Select(s => new StrokePoint(s.X, s.Y)).ToList();
                Finish(null, keepTrail: true);
                _svc.RunDrawing(pts, _lastScreen);
                return;
            case EdgeGesture.Tap:
                Finish(null);
                OnTap(x, y, e.TimeMs, hand);
                return;
            case EdgeGesture.None:
                Finish(null);
                return;
            case EdgeGesture.Hold when hand.Kind == HandOnKind.RightClick:
                // Nothing set for touch and hold: the app underneath (the taskbar, under the bottom band) gets it as
                // a right click, as a press and hold there would.
                Finish(null);
                PassTapThrough(right: true);
                return;
            default:
                Finish(null, keepTrail: true);
                RunGesture(r.Gesture);
                return;
        }
    }

    void OnTap(double x, double y, double t, HandOnDecision hand)
    {
        bool hasDouble = ActionFor(EdgeGesture.DoubleTap) is not null;
        // Nothing set for taps: the tap (or click) reaches the app underneath, so a 27 px band over a scrollbar or title bar doesn't eat it.
        if (hand.Kind == HandOnKind.Click) { PassTapThrough(); return; }
        if (!hasDouble) { RunGesture(EdgeGesture.Tap); return; }
        _singleTap.Stop();
        if (_taps.Tap(t, x, y)) { RunGesture(EdgeGesture.DoubleTap); return; }
        // Wait to see whether a second tap follows (only when a tap does something on its own).
        if (ActionFor(EdgeGesture.Tap) is not null) _singleTap.Start();
    }

    /// <summary>Touch and keep still: Orbit (it follows the same finger) or the handle's hold action.</summary>
    void OnHold()
    {
        if (!_ptr.IsDown || _consumed || _maxContacts > 1) return;
        var action = ActionFor(EdgeGesture.Hold);
        if (action is null) return;
        _consumed = true;
        _trail?.HideNow();
        if (action == EdgeActions.Orbit && _svc.OpenOrbit(_lastScreen, dragging: true) is { } orbit) { _orbit = orbit; return; }
        _svc.Run(action, _lastScreen, EdgesUi.Name(action));
    }

    /// <summary>What a gesture does now: the app in front's own action (Edges › In apps), else this handle's.</summary>
    string? ActionFor(EdgeGesture g) => EdgesAppActions.ActionFor(EdgesApp.Config, Config, g);

    void RunGesture(EdgeGesture g)
    {
        var action = ActionFor(g);
        if (action is null) return;
        _svc.Run(action, _lastScreen, "→ " + EdgesUi.Name(action));
    }

    /// <summary>The live trail and label while swiping (a drawing shows what it looks like so far).</summary>
    void Preview(bool force)
    {
        if (!_ptr.IsDown || _consumed || Monitor is null || _samples.Count < 2) return;
        double now = PointerTracker.Now;
        if (!force && now - _lastPreview < 33) return; // ~30 updates a second is plenty
        _lastPreview = now;
        var r = SwipeClassifier.Classify(_samples, Config.Side, _maxContacts, now, Thresholds, EdgesApp.Config.DrawingOn(Config));
        string label;
        bool ok = true;
        switch (r.Gesture)
        {
            case EdgeGesture.Draw:
                var m = _svc.Recognizer.Recognize(_samples.Select(s => new StrokePoint(s.X, s.Y)).ToList());
                label = m is null ? "Drawing…" : $"{m.Name}  →  {EdgesUi.Name(_svc.ActionForDrawing(m.Name))}";
                ok = m is not null;
                break;
            case EdgeGesture.None or EdgeGesture.Tap or EdgeGesture.Hold:
                label = r.Inward > 6 ? "Release to cancel" : "";
                ok = false;
                break;
            default:
                var a = ActionFor(r.Gesture);
                label = a is null ? SwipeClassifier.Describe(r.Gesture, Config.Side) + ": nothing set" : "→ " + EdgesUi.Name(a);
                ok = a is not null;
                break;
        }
        _trail ??= _svc.TrailFor(Monitor);
        var screenPts = _samples.Select(s => (s.X * Monitor.Scale + Monitor.Bounds.X, s.Y * Monitor.Scale + Monitor.Bounds.Y));
        _trail.Update(screenPts, label, ok, _lastScreen, Config.Side);
    }

    void Finish(string? _, bool keepTrail = false)
    {
        _hold.Stop();
        _still.Stop();
        if (!keepTrail) _trail?.HideNow();
        else _trail?.FadeTrail();
        _trail = null;
        _orbit = null;
        // Stays at the interaction opacity a moment after letting go, then fades back to resting.
        if (_look.Phase == HandlePhase.Touching)
        {
            _look.Up(PointerTracker.Now);
            _settle.Interval = TimeSpan.FromMilliseconds(HandleOpacity.ReleaseHoldMs);
            _settle.Stop();
            _settle.Start();
        }
        Anim.To(_barScale, ScaleTransform.ScaleXProperty, 1, 220, Anim.EaseOut);
        Anim.To(_barScale, ScaleTransform.ScaleYProperty, 1, 220, Anim.EaseOut);
    }
}
