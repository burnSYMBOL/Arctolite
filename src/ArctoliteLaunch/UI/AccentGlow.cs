using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// One control's accent glow: the AI island's glow (<see cref="GlowRenderer"/>) drawn just outside it, behind its own
/// background, in its own <c>OnRender</c>. It has its own gradient brushes (never a shared Theme brush, never frozen)
/// turned by its own private <see cref="RotateTransform"/>. 3.17: the turn and the breathing are WPF animations on
/// that private transform and the soft brush's opacity (allowed: nothing here is shared or frozen), started at the
/// shared phase (<see cref="GlowTimeline"/>), so WPF's frame clock moves them (no per-frame code of ours, no 30 fps
/// DispatcherTimer that stutters behind a busy UI thread) and every glow stays phase-locked. With Compatibility
/// rendering (or if an animation fails) <see cref="AccentFx"/>'s clock turns them as in 3.16.3.
/// Elements that can't draw it themselves (the clock's text) use <see cref="Soft"/>/<see cref="Edge"/> as brushes and
/// <see cref="ShownChanged"/> to show or hide their copies.
/// </summary>
internal sealed class GlowHalo
{
    internal readonly WeakReference<FrameworkElement> Owner;
    internal readonly Func<bool> Active;
    /// <summary>The soft band's brush (it breathes) and the crisp band's.</summary>
    internal readonly LinearGradientBrush Soft, Edge;
    internal readonly RotateTransform Turn = new(0, 0.5, 0.5);
    internal double Angle;
    /// <summary>This glow's fixed offset on the shared turn (golden-angle spacing, so neighbours don't turn in step).</summary>
    internal readonly double StartAngle;
    /// <summary>
    /// How far this glow is from its place on the shared turn, because it stood still for a while (reduce motion,
    /// battery saver, another glow taking its turning slot). Kept so it carries on from the angle it stands at instead
    /// of jumping to the shared phase (3.16.3 never jumped). 0 for a glow that has always turned.
    /// </summary>
    internal double Offset;
    internal readonly double Phase;
    /// <summary>3.17: its WPF animations are running (at <see cref="PlayVersion"/> of the shared time line).</summary>
    internal bool Playing;
    internal int PlayVersion;
    /// <summary>3.17: the bitmap cache this glow put on its (small) owner while it stands still; null: none.</summary>
    internal System.Windows.Media.BitmapCache? Cache;
    internal bool WatchingTransform;
    internal GlowMode Mode = GlowMode.None;
    internal bool Registered;
    internal bool Shown;
    /// <summary>Raised when the glow appears or goes (setting, mode or <see cref="Active"/> changed).</summary>
    internal Action<bool>? ShownChanged;
    /// <summary>
    /// 3.16.2: this glow's own colours instead of the shared colourway (Mail's custom highlight colour); null: shared.
    /// Set it with <see cref="AccentGlow.SetPalette"/> so the brushes are refilled.
    /// </summary>
    internal IReadOnlyList<Rgb>? CustomPalette;

    internal GlowHalo(FrameworkElement owner, Func<bool> active, int n)
    {
        Owner = new WeakReference<FrameworkElement>(owner);
        Active = active;
        Angle = StartAngle = AccentGlowLogic.StartAngle(n);
        Phase = n * 0.37;
        Turn.Angle = Angle;
        Soft = GlowRenderer.NewBrush(Turn);
        Edge = GlowRenderer.NewBrush(Turn);
        AccentGlow.Fill(this);
    }

    bool Visible()
    {
        if (Mode == GlowMode.None) return false;
        if (!Owner.TryGetTarget(out var o) || !o.IsEnabled) return false;
        try { return Active(); } catch { return false; }
    }

    /// <summary>
    /// Draws the glow around a <paramref name="size"/> control with corner <paramref name="radius"/>. Call first in
    /// <c>OnRender</c>, before the control's own background, so the glow sits behind it.
    /// </summary>
    public void Render(DrawingContext dc, Size size, double radius) => Render(dc, new Rect(size), radius);

    /// <summary>
    /// Draws the glow around <paramref name="shape"/> (in the owner's coordinates): the AI island's glow, nothing else
    /// (no accent rim).
    /// </summary>
    public void Render(DrawingContext dc, Rect shape, double radius)
    {
        if (shape.Width < 2 || shape.Height < 2 || !Visible()) return;
        GlowRenderer.Draw(dc, shape, radius, Soft, Edge, AccentGlow.Rings, AccentGlow.EdgeOpacity);
    }
}

/// <summary>
/// The accent glow (Settings › Appearance › Accent glow, and the intro's Looks page): the AI island's glow, slowly
/// turning, outside accent buttons, selected chips, switches that are on and sliders' filled part; optionally around
/// Home's time, widgets and the active window's button in the window bar. Controls make a
/// <see cref="GlowHalo"/> with <see cref="Create"/> and draw it first in their <c>OnRender</c>
/// (<see cref="GlassButton"/>, <see cref="ToggleSwitch"/>); anything else can do the same.
/// <para>
/// Cheap by design: halos only register while loaded, at most <see cref="AccentGlowLogic.MaxAnimatedPerWindow"/>
/// turn per window (the rest stay still), and 3.17: each turning glow runs its own WPF animations (started at the
/// shared phase, at <see cref="GlowPlayback.FrameRate"/> fps), which stop while nobody can see it (element hidden,
/// window minimized, hidden or on another virtual desktop, display off, PC locked: <see cref="GlowPlayback"/>) and
/// resume phase-locked. Reduce motion or battery saver: still glows (small still glows may be kept as a cached
/// bitmap). Animations off, high contrast or the setting off: no glow. The decision is <see cref="AccentGlowLogic.Mode"/>.
/// </para>
/// </summary>
internal static class AccentGlow
{
    static readonly List<GlowHalo> Halos = new();
    static int _made;
    static GlowMode _mode = GlowMode.None;
    static bool _enabled = true;
    static bool _configured; // no glow until Arctolite's settings are applied (they may have it off)
    static AccentGlowColors _colors = AccentGlowColors.Island;
    static IReadOnlyList<Rgb> _palette = AccentGlowLogic.IslandColors;
    static double _speed = 1;

    // 3.17: the shared time line every glow's animations start from (phase-locked), and its version (bumped when the
    // speed changes, so running animations are restarted at the new speed from the current phase).
    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    static GlowTimeline _timeline = GlowTimeline.Start(1);
    static int _version;
    static bool _compat;  // Settings › Advanced › Compatibility rendering: 3.16.3's clock-driven glow
    static bool _failed;  // an animation failed to start: back to 3.16.3's clock-driven glow for this session

    /// <summary>The 3.16.3 path: <see cref="AccentFx"/>'s clock turns the glows (Compatibility rendering, or a failure).</summary>
    internal static bool Legacy => _compat || _failed;

    /// <summary>The soft band's stacked rings for the chosen strength (see <see cref="AccentGlowLogic.SoftRings"/>).</summary>
    internal static (double Outer, double Alpha)[] Rings { get; private set; } = AccentGlowLogic.SoftRings(AccentGlowLogic.Opacity(AccentGlowStrength.Normal));
    /// <summary>The crisp band's opacity for the chosen strength.</summary>
    internal static double EdgeOpacity { get; private set; } = AccentGlowLogic.EdgeOpacity(AccentGlowLogic.Opacity(AccentGlowStrength.Normal));
    /// <summary>The glow's opacity for the chosen strength (the clock's text copies use it).</summary>
    internal static double Opacity { get; private set; } = AccentGlowLogic.Opacity(AccentGlowStrength.Normal);
    /// <summary>Glow on Home's time (Settings › Appearance or the clock's sheet). Off by default.</summary>
    public static bool ClockGlow { get; private set; }
    /// <summary>Glow on widgets, unless a widget chooses for itself. Off by default.</summary>
    public static bool WidgetGlow { get; private set; }
    /// <summary>Glow on the active window's button in Home's window bar. On by default.</summary>
    public static bool TaskbarGlow { get; private set; } = true;
    /// <summary>3.15: glow round the dock. Off by default.</summary>
    public static bool DockGlow { get; private set; }
    /// <summary>3.15: how a selected app is highlighted (see <see cref="SelectionRing"/>). The island's glow by default.</summary>
    public static SelectionHighlight Selection { get; private set; } = SelectionHighlight.Glow;
    /// <summary>3.17: "Pause glow animation in battery saver" (on by default).</summary>
    public static bool PauseOnSaver { get; private set; } = true;

    /// <summary>The chosen strength.</summary>
    public static AccentGlowStrength Strength { get; private set; } = AccentGlowStrength.Normal;
    /// <summary>The glow as decided last (None until the first settings are applied).</summary>
    public static GlowMode Mode => _mode;
    /// <summary>The glow's colours right now: the colourway (the island's by default), plus your accent as it is when "Include accent colour" is on (previews use them).</summary>
    public static IReadOnlyList<Rgb> Palette => _palette;

    /// <summary>A glow for <paramref name="owner"/>, shown while <paramref name="active"/> says so (e.g. "is an accent button").</summary>
    public static GlowHalo Create(FrameworkElement owner, Func<bool> active)
    {
        var h = new GlowHalo(owner, active, _made++) { Mode = _mode };
        void Add()
        {
            if (h.Registered) return;
            h.Registered = true;
            Halos.Add(h);
            AccentFx.Refresh();
        }
        owner.Loaded += (_, _) => Add();
        owner.Unloaded += (_, _) =>
        {
            if (!h.Registered) return;
            h.Registered = false;
            Halos.Remove(h);
            Halt(h);         // nothing keeps turning off screen
            Uncache(h, owner);
            AccentFx.Refresh();
        };
        // Shown or hidden: look again (a hidden glow stops its animation; shown again, it resumes phase-locked).
        owner.IsVisibleChanged += (_, _) => { if (h.Registered) AccentFx.Refresh(); };
        owner.IsEnabledChanged += (_, _) => owner.InvalidateVisual(); // disabled controls don't glow
        if (owner.IsLoaded) Add();
        return h;
    }

    /// <summary>Called by <see cref="AccentFx.Configure"/>: picks up the glow settings and recolours every glow.</summary>
    internal static void Configure(AppSettings s, Rgb accent)
    {
        try
        {
            var g = s.General;
            _enabled = g.AccentGlow;
            _configured = true;
            _colors = Enum.IsDefined(g.AccentGlowColors) ? g.AccentGlowColors : AccentGlowColors.Island;
            var strength = Enum.IsDefined(g.AccentGlowStrength) ? g.AccentGlowStrength : AccentGlowStrength.Normal;
            SetSpeed(g.AccentGlowSpeed);
            _palette = AccentGlowLogic.Compose(AccentGlowLogic.Palette(_colors, accent, g.AccentCustomPalette), accent, g.AccentGlowIncludeAccent);
            Strength = strength;
            Opacity = AccentGlowLogic.Opacity(strength);
            Rings = AccentGlowLogic.SoftRings(Opacity);
            EdgeOpacity = AccentGlowLogic.EdgeOpacity(Opacity);
            ClockGlow = g.AccentGlowClock;
            WidgetGlow = g.AccentGlowWidgets;
            TaskbarGlow = g.AccentGlowTaskbar;
            DockGlow = g.AccentGlowDock;
            PauseOnSaver = g.AccentGlowPauseOnSaver;
            VideoQuiet.Always = g.AccentStillMotion; // 3.22.1
            _calmBusy = g.CalmBusyScreens;
            Selection = Enum.IsDefined(g.SelectionHighlight) ? g.SelectionHighlight : SelectionHighlight.Glow;
            bool compat = s.Advanced?.CompatibilityRendering ?? false;
            if (compat != _compat)
            {
                _compat = compat;
                // Switching paths: stop every animation; the next Evaluate starts the chosen path.
                foreach (var h in Halos.ToArray()) { Halt(h); if (h.Owner.TryGetTarget(out var o)) Uncache(h, o); }
            }
            foreach (var h in Halos.ToArray())
            {
                Fill(h);
                if (h.Owner.TryGetTarget(out var o)) o.InvalidateVisual();
            }
        }
        catch (Exception ex) { Log.Note("Accent glow: " + ex.Message); }
    }

    /// <summary>Turns the time's glow on or off at once (the clock's sheet; the setting is saved by the caller).</summary>
    public static void SetClockGlow(bool on)
    {
        ClockGlow = on;
        AccentFx.Refresh();
    }

    /// <summary>
    /// Changes the speed at once (the speed slider while it moves; the setting is saved on release). 3.17: the shared
    /// time line carries on from the current phase at the new speed, and turning glows restart from there (no jump).
    /// </summary>
    public static void SetSpeed(double speed)
    {
        speed = AccentGlowLogic.ClampSpeed(speed);
        if (speed == _speed && _timeline.Speed == speed) return;
        _speed = speed;
        _timeline = _timeline.WithSpeed(Now, speed);
        _version++;
        if (Legacy) return;
        foreach (var h in Halos.ToArray())
            if (h.Playing) Play(h);
    }

    static double Now => Clock.Elapsed.TotalSeconds;

    /// <summary>Puts the current colours into a glow's brushes (its own brushes: plain property sets).</summary>
    internal static void Fill(GlowHalo h)
    {
        var palette = h.CustomPalette ?? _palette;
        GlowRenderer.Fill(h.Soft, palette);
        GlowRenderer.Fill(h.Edge, palette);
    }

    /// <summary>3.16.2: gives one glow its own colours (null: back to the shared colourway) and refills its brushes.</summary>
    internal static void SetPalette(GlowHalo h, IReadOnlyList<Rgb>? palette)
    {
        h.CustomPalette = palette;
        Fill(h);
    }

    /// <summary>
    /// Applies the overall decision (from <see cref="AccentFx"/>'s conditions) to every glow: the first
    /// <see cref="AccentGlowLogic.MaxAnimatedPerWindow"/> visible glows of each window turn, the rest stay still; a
    /// turning glow nobody can see stops its animation. Returns true when <see cref="AccentFx"/>'s clock must tick for
    /// the glows (only on the 3.16.3 path: otherwise their own animations move them).
    /// </summary>
    internal static bool Evaluate(GlowConditions c)
    {
        var overall = AccentGlowLogic.Mode(c with { Enabled = c.Enabled && _enabled && _configured });
        bool any = false;
        Dictionary<Window, int>? ranks = null;
        for (int i = Halos.Count - 1; i >= 0; i--)
            if (!Halos[i].Owner.TryGetTarget(out _)) Halos.RemoveAt(i);
        List<GlowHalo>? play = null;
        Dictionary<Window, int>? perWindow = null; // 3.22.1: glows showing per window (a busy screen holds still)
        foreach (var h in Halos)
        {
            h.Owner.TryGetTarget(out var o);
            var mode = overall;
            var w = o is null ? null : Window.GetWindow(o);
            if (w is not null) GlowWatch.Watch(w);
            if (mode == GlowMode.Animated && w is not null && StillWindows.Contains(w)) mode = GlowMode.Static; // 3.20.2: e.g. the Player while a video plays
            if (mode == GlowMode.Animated && VideoQuiet.On) mode = GlowMode.Static; // 3.22: every window, while a video plays (Smooth video)
            var around = Surroundings(o, w);
            bool seen = GlowPlayback.PauseReason(around) is null;
            bool visible = seen && SafeActive(h);
            if (visible && w is not null) { perWindow ??= new(); perWindow.TryGetValue(w, out var n); perWindow[w] = n + 1; }
            if (mode == GlowMode.Animated)
            {
                if (!visible) mode = GlowMode.Static; // nobody can see it: nothing to turn
                else
                {
                    ranks ??= new();
                    int rank = 0;
                    if (w is not null) { ranks.TryGetValue(w, out rank); ranks[w] = rank + 1; }
                    mode = AccentGlowLogic.ModeFor(GlowMode.Animated, rank);
                }
            }
            if (mode == GlowMode.Animated) any = true;
            if (mode != h.Mode)
            {
                bool shownChanged = (mode == GlowMode.None) != (h.Mode == GlowMode.None);
                h.Mode = mode;
                if (mode != GlowMode.Animated) { Halt(h); h.Soft.Opacity = 1; }
                if (shownChanged) o?.InvalidateVisual();
            }
            if (mode == GlowMode.Animated && !Legacy && (!h.Playing || h.PlayVersion != _version)) (play ??= new()).Add(h);
            if (mode == GlowMode.Animated && Legacy && h.Playing) Halt(h);
            bool shown = mode != GlowMode.None && SafeActive(h);
            if (shown != h.Shown)
            {
                h.Shown = shown;
                try { h.ShownChanged?.Invoke(shown); } catch (Exception ex) { Log.Note("Accent glow: " + ex.Message); }
            }
            // 3.17: a small glow that stands still (and is on screen) is kept as a bitmap: nothing to redraw.
            if (o is not null)
            {
                bool cache = CacheStillGlows && seen && !Legacy && GlowPlayback.MayCache(mode, shown, o.ActualWidth, o.ActualHeight, Legacy);
                if (cache) CacheOn(h, o); else Uncache(h, o);
            }
        }
        _mode = overall;
        if (play is not null)
            foreach (var h in play)
            {
                if (Legacy) break;
                Play(h);
            }
        try { UpdateBusy(perWindow); } catch (Exception ex) { Log.Note("Calm busy screens: " + ex.Message); } // 3.22.1
        return any && Legacy;
    }

    // 3.20.2: windows whose glows stand still for now (see HoldStill).
    static readonly HashSet<Window> StillWindows = new();

    /// <summary>3.22.1: more glows than this showing in one window make it a busy screen (Calm busy screens).</summary>
    public const int BusyGlows = 6;
    static bool _calmBusy = true;
    /// <summary>3.22.2: accent fills and previews that move, per window (set by AccentFx just before Evaluate).</summary>
    internal static Dictionary<Window, int>? MovingFillsPerWindow;
    static readonly HashSet<Window> BusyWindows = new();

    /// <summary>
    /// 3.22.1: windows showing more than <see cref="BusyGlows"/> glows at once (a settings menu full of switches, chips
    /// and sliders) hold Arctolite's motion still while they show them (<see cref="VideoQuiet"/>, "busy"): every glow and
    /// the accent gradient there repainted 30 times a second and made the menu lag. Colours are kept.
    /// </summary>
    static void UpdateBusy(Dictionary<Window, int>? shown)
    {
        var now = new HashSet<Window>();
        if (_calmBusy)
        {
            // Glows and moving accent fills/previews together (3.22.2: Settings' accent page shows a moving preview for
            // every animation and colourway, which alone made it lag).
            var total = new Dictionary<Window, int>();
            if (shown is not null) foreach (var (w, n) in shown) total[w] = n;
            if (MovingFillsPerWindow is { } mf) foreach (var (w, n) in mf) { total.TryGetValue(w, out var t); total[w] = t + n; }
            foreach (var (w, n) in total) if (n > BusyGlows) now.Add(w);
        }
        foreach (var w in BusyWindows.ToArray())
            if (!now.Contains(w)) { BusyWindows.Remove(w); w.Closed -= ReleaseBusy; VideoQuiet.Set(w, false, "busy"); }
        foreach (var w in now)
            if (BusyWindows.Add(w)) { w.Closed += ReleaseBusy; VideoQuiet.Set(w, true, "busy"); }
    }

    static void ReleaseBusy(object? sender, EventArgs e)
    {
        if (sender is not Window w) return;
        BusyWindows.Remove(w);
        VideoQuiet.Set(w, false, "busy");
    }

    /// <summary>
    /// 3.20.2: the glows in <paramref name="w"/> stand still (still glowing, same look, no turning or breathing) while
    /// <paramref name="on"/>. The Player holds them still while a video plays under its controls: the picture changes
    /// every frame, so a turning glow made WPF redraw the controls' layers 30 times a second on top of every video frame
    /// (choppy video on integrated graphics). Released when the window closes.
    /// </summary>
    public static void HoldStill(Window w, bool on)
    {
        bool changed = on ? StillWindows.Add(w) : StillWindows.Remove(w);
        if (!changed) return;
        if (on) w.Closed += ReleaseOnClose;
        else w.Closed -= ReleaseOnClose;
        AccentFx.Refresh();
    }

    static void ReleaseOnClose(object? sender, EventArgs e) { if (sender is Window w) HoldStill(w, false); }

    /// <summary>Where a glow is: its element, its window, the display and the session.</summary>
    static GlowSurroundings Surroundings(FrameworkElement? o, Window? w) => new(
        ElementHidden: o is not { IsVisible: true },
        WindowHidden: w is { IsVisible: false },
        WindowMinimized: w is { WindowState: WindowState.Minimized },
        WindowCloaked: w is not null && GlowWatch.Cloaked(w),
        DisplayOff: !GlowWatch.DisplayOn,
        SessionLocked: GlowWatch.SessionLocked,
        // 3.22.2: a window fully covered by others (Home waiting behind an app) is nobody's view either: its glows stand
        // still instead of turning 30 times a second unseen.
        WindowCovered: w is not null && !Seen.Presence.Compatibility && SafeCovered(w));

    static bool SafeCovered(Window w)
    {
        try { return Seen.Presence.For(w) is { IsSeen: false, Reason: Arctolite.Core.Visibility.PresencePolicy.CoveredReason }; }
        catch { return false; }
    }

    static bool SafeActive(GlowHalo h) { try { return h.Active(); } catch { return false; } }

    /// <summary>
    /// Starts (or restarts) a glow's own animations at the shared phase: the turn on its private transform and the
    /// breathing on its private soft brush, at <see cref="GlowPlayback.FrameRate"/> fps. If WPF refuses, logs it and
    /// goes back to the 3.16.3 clock for the rest of the session.
    /// </summary>
    static void Play(GlowHalo h)
    {
        try
        {
            if (h.Turn.IsFrozen || h.Soft.IsFrozen) throw new InvalidOperationException("a glow brush is frozen");
            double phase = _timeline.PhaseAt(Now);
            double angle = GlowPlayback.AngleAt(phase, h.StartAngle + h.Offset);
            var turn = new DoubleAnimation(angle, angle + 360, new Duration(TimeSpan.FromSeconds(GlowPlayback.TurnSeconds(_speed))))
            {
                RepeatBehavior = RepeatBehavior.Forever, FillBehavior = FillBehavior.HoldEnd,
            };
            Timeline.SetDesiredFrameRate(turn, GlowPlayback.FrameRate);
            turn.Freeze();
            var breathe = new DoubleAnimation(1, 1 + GlowPlayback.BreatheDepth, new Duration(TimeSpan.FromSeconds(GlowPlayback.BreatheSeconds(_speed))))
            {
                RepeatBehavior = RepeatBehavior.Forever, FillBehavior = FillBehavior.HoldEnd,
                EasingFunction = new GlowBreatheEase(GlowPlayback.BreatheFraction(phase, h.Phase)),
            };
            Timeline.SetDesiredFrameRate(breathe, GlowPlayback.FrameRate);
            breathe.Freeze();
            h.Turn.BeginAnimation(RotateTransform.AngleProperty, turn);
            h.Soft.BeginAnimation(Brush.OpacityProperty, breathe);
            h.Playing = true;
            h.PlayVersion = _version;
        }
        catch (Exception ex)
        {
            Log.Note("Accent glow: its animation couldn't start (" + ex.Message + "); using the shared clock instead.");
            _failed = true;
            foreach (var x in Halos.ToArray()) Halt(x);
            AccentFx.Refresh(); // the clock takes over
        }
    }

    /// <summary>Stops a glow's animations, keeping it where it is (a still glow stands at the angle it reached).</summary>
    static void Halt(GlowHalo h)
    {
        if (!h.Playing) return;
        h.Playing = false;
        try
        {
            double a = h.Turn.Angle; // the animated value right now
            h.Turn.BeginAnimation(RotateTransform.AngleProperty, null);
            a = double.IsFinite(a) ? ((a % 360) + 360) % 360 : h.StartAngle;
            h.Angle = a;
            // Resume from here later (no jump), whatever the shared phase has moved on to meanwhile.
            h.Offset = GlowPlayback.OffsetFor(a, _timeline.PhaseAt(Now), h.StartAngle);
            h.Turn.Angle = a;
            h.Soft.BeginAnimation(Brush.OpacityProperty, null);
            h.Soft.Opacity = 1;
        }
        catch (Exception ex) { Log.Note("Accent glow: " + ex.Message); }
    }

    /// <summary>
    /// 3.17 review: off. The owners are buttons, chips and switches with text: a BitmapCache made at RenderAtScale 1 is
    /// stretched at 125–200 % display scaling (and drops ClearType over see-through backgrounds), so their text and glow
    /// would look softer than 3.16.3; the saving (a few static rings) isn't worth any visible change. The path stays,
    /// with its guards, for a later release that can verify it on Windows.
    /// </summary>
    const bool CacheStillGlows = false;

    static void CacheOn(GlowHalo h, FrameworkElement o)
    {
        if (o.CacheMode is not null) return; // the owner's own cache (or ours already): leave it
        // A scaled or turned element (a button being pressed) would show a stretched bitmap: only cache it at rest,
        // and drop the cache the moment its transform moves (the next look caches it again once it's back at rest).
        var rt = o.RenderTransform;
        if (rt is not null && !rt.Value.IsIdentity) return;
        // Nor under a scaled or turned parent (a Viewbox, a zoomed page, a widget preview drawn to scale): the bitmap is
        // made at 1:1 and would be stretched, so the glow and the text in it would look softer than in 3.16.3.
        if (!UnscaledInWindow(o)) return;
        try
        {
            h.Cache ??= new BitmapCache { RenderAtScale = 1, SnapsToDevicePixels = true, EnableClearType = true };
            o.CacheMode = h.Cache;
            if (rt is { IsFrozen: false } && !h.WatchingTransform)
            {
                h.WatchingTransform = true;
                rt.Changed += (_, _) => { if (!rt.Value.IsIdentity) Uncache(h, o); };
            }
        }
        catch (Exception ex) { Log.Note("Accent glow cache: " + ex.Message); }
    }

    /// <summary>True when the element reaches its window with no scale, skew or rotation (translation only).</summary>
    static bool UnscaledInWindow(FrameworkElement o)
    {
        try
        {
            if (Window.GetWindow(o) is not { } w || !o.IsDescendantOf(w)) return false;
            if (o.TransformToAncestor(w) is not Transform t) return false;
            var m = t.Value;
            return Math.Abs(m.M11 - 1) < 1e-6 && Math.Abs(m.M22 - 1) < 1e-6 && Math.Abs(m.M12) < 1e-6 && Math.Abs(m.M21) < 1e-6;
        }
        catch { return false; }
    }

    static void Uncache(GlowHalo h, FrameworkElement o)
    {
        if (h.Cache is null || !ReferenceEquals(o.CacheMode, h.Cache)) return;
        try { o.CacheMode = null; } catch { }
    }

    /// <summary>One step of the 3.16.3 clock (Compatibility rendering only): turns and breathes the glows that move.</summary>
    internal static void Tick(double dt, double seconds)
    {
        if (!Legacy) return;
        foreach (var h in Halos)
        {
            if (h.Mode != GlowMode.Animated) continue;
            if (!h.Owner.TryGetTarget(out var o) || !o.IsVisible) continue;
            h.Angle = AccentGlowLogic.Turn(h.Angle, _speed, dt);
            h.Turn.Angle = h.Angle;
            h.Soft.Opacity = AccentGlowLogic.Breathe(seconds, _speed, h.Phase);
        }
    }

    /// <summary>How many glows are registered (the clock's watchdog runs while there are any).</summary>
    internal static int Count => Halos.Count;
}

/// <summary>
/// The breathing curve for a DoubleAnimation from a to a × (1 + depth): sin(2π(start + t)), so one animation cycle is
/// one breath starting where the shared phase is. A plain (non-Freezable, immutable) object, safe in a frozen animation.
/// </summary>
internal sealed class GlowBreatheEase : IEasingFunction
{
    readonly double _start;
    public GlowBreatheEase(double start) => _start = start;
    public double Ease(double normalizedTime) => GlowPlayback.BreatheEase(normalizedTime, _start);
}
