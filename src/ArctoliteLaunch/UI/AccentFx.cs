using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>How an <see cref="AccentFx"/> gradient is coloured.</summary>
internal enum FxMode
{
    /// <summary>The accent animation spread across the surface (a wave flowing across it); the solid accent when it's off.</summary>
    Follow,
    /// <summary>One colour: the accent as it is right now (moving with the accent animation, if one is on).</summary>
    Solid,
    /// <summary>Its own animation and palette (a preview in Settings, or an animated glow).</summary>
    Fixed,
}

/// <summary>
/// The animated accent. One clock (a ~30 fps <see cref="DispatcherTimer"/>) drives everything: it sets the shared
/// <see cref="Theme.AccentBrush"/> / <see cref="Theme.AccentSoft"/> colours in place (plain property sets, never a WPF
/// animation, so <see cref="Theme.Apply"/> can always set them again), and recolours the gradient brushes made here
/// (each one its own, never shared or frozen) while their element is on screen.
/// <para>
/// It runs only while something needs it, and pauses while no Arctolite window is showing (hidden or minimized), on
/// battery saver (see <see cref="AccentRunPolicy"/>: the decision lives in Core), or with Arctolite's animations or
/// reduced motion set. Settings previews keep moving with battery saver, so you can see what you're picking.
/// </para>
/// <para>
/// 3.17: it ticks only for colours that actually change over time (<see cref="AccentMotion.MovesOverTime"/>: a still
/// palette is painted once, no ticks at all). The accent glows no longer need it: they turn by their own WPF
/// animations (<see cref="AccentGlow"/>), except with Compatibility rendering. Changes are noticed by events
/// (<see cref="GlowWatch"/>: display, lock, battery/energy saver, windows); only if those can't be wired does 3.16.3's
/// 1 s watchdog run.
/// </para>
/// </summary>
internal static class AccentFx
{
    sealed class Entry
    {
        public required WeakReference<FrameworkElement> Owner;
        public required GradientBrush Brush;
        public required double[] X;
        public required byte[] A;
        public FxMode Mode;
        public Func<(AccentAnimation anim, IReadOnlyList<Rgb> palette)>? Spec;
        public bool Preview;
        public double Offset;
    }

    static readonly List<Entry> Entries = new();
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static DispatcherTimer? _fast, _watch;
    static double _t, _last;
    static AppSettings? _s;
    static AccentAnimation _anim;
    static IReadOnlyList<Rgb> _pal = Array.Empty<Rgb>();
    static Rgb _base = new(0, 0, 0); // black, the default accent, until Configure
    static bool _white = true;
    static double _speed = 1;
    static bool _mainRun, _previewRun, _glowRun;
    static bool _refreshQueued;
    static bool _watching;
    static bool _mainMoves; // the accent animation's colours change over time (else it's painted once, no ticks)
    static int _errors;
    static bool _broken; // the clock failed repeatedly: it stays stopped (the plain accent) until the next Configure

    /// <summary>The accent animation chosen (Off: none), whatever is pausing it right now.</summary>
    public static AccentAnimation Animation => _anim;
    /// <summary>True while an accent animation is chosen and allowed (not in high contrast).</summary>
    public static bool AccentAnimating => _anim != AccentAnimation.Off && !Theme.HighContrast;
    /// <summary>Why the accent animation is paused right now (null when it runs, or is off).</summary>
    public static string? PausedReason { get; private set; }
    /// <summary>Raised when the accent animation starts, pauses or resumes (Settings shows why it's paused).</summary>
    public static event Action? StateChanged;
    /// <summary>The time the animations are at (seconds, already scaled by speed).</summary>
    public static double Time => _t;
    /// <summary>The current animation's palette.</summary>
    public static IReadOnlyList<Rgb> Palette => _pal;
    public static Rgb Base => _base;
    /// <summary>Arctolite's settings as last applied (null before the first Configure): Weather's sky reads the motion and battery-saver choices.</summary>
    internal static AppSettings? Settings => _s;

    /// <summary>Called by <see cref="Theme.Apply"/> (after the plain accent is set): picks up the accent animation settings.</summary>
    public static void Configure(AppSettings s)
    {
        _s = s;
        var g = s.General;
        var a = Theme.Accent;
        _base = new Rgb(a.R, a.G, a.B);
        _anim = Enum.IsDefined(g.AccentAnimation) ? g.AccentAnimation : AccentAnimation.Off;
        _speed = AccentMotion.ClampSpeed(g.AccentAnimationSpeed);
        _pal = AccentMotion.PaletteFor(_anim, g.AccentPalette, _base, g.AccentCustomPalette);
        _white = AccentMotion.WhiteTextFor(_anim, _pal, _base);
        AccentGlow.Configure(s, _base);
        if (!_watching)
        {
            _watching = true;
            try { GlowWatch.EnsureInstalled(); GlowWatch.Changed += Refresh; }
            catch (Exception ex) { Log.Note("Accent animation: " + ex.Message); }
        }
        _mainRun = false; // Theme.Apply just put the plain accent back; Evaluate restarts the motion
        _broken = false; _errors = 0;
        Evaluate();
        try { RefreshAll(); } catch (Exception ex) { Log.Note("Accent animation: " + ex.Message); }
    }

    /// <summary>
    /// An animated glow's motion and colours: its own animation (in the chosen palette), or the accent animation, or a
    /// gentle Breathe in shades of the accent when the accent is solid.
    /// </summary>
    public static (AccentAnimation, IReadOnlyList<Rgb>) GlowSpec(AccentAnimation glow)
    {
        if (glow != AccentAnimation.Off) return (glow, PaletteFor(glow, _s?.General.AccentPalette ?? AccentPalette.Accent));
        if (AccentAnimating) return (_anim, _pal);
        return (AccentAnimation.Breathe, PaletteFor(AccentAnimation.Breathe, AccentPalette.Accent));
    }

    /// <summary>
    /// Asks the clock to look again soon (a glow appeared or disappeared). Many requests in a row (a page of buttons
    /// loading) make one evaluation.
    /// </summary>
    public static void Refresh()
    {
        if (_refreshQueued) return;
        var d = Application.Current?.Dispatcher;
        if (d is null) { Evaluate(); return; }
        _refreshQueued = true;
        d.BeginInvoke(DispatcherPriority.Background, new Action(() => { _refreshQueued = false; Evaluate(); }));
    }

    /// <summary>Changes the speed at once (the speed slider while it moves; the setting is saved on release).</summary>
    public static void SetSpeed(double speed) => _speed = AccentMotion.ClampSpeed(speed);

    /// <summary>The palette a setting combination uses (for previews).</summary>
    public static IReadOnlyList<Rgb> PaletteFor(AccentAnimation a, AccentPalette p)
    {
        var g = _s?.General;
        return AccentMotion.PaletteFor(a, p, _base, g?.AccentCustomPalette);
    }

    // ───────── gradient brushes ─────────

    /// <summary>
    /// A new linear gradient (left to right, or at <paramref name="angle"/>°) coloured by the accent clock while
    /// <paramref name="owner"/> is loaded. Use it as the owner's (or its child's) Background/Fill/Stroke.
    /// </summary>
    public static LinearGradientBrush Linear(FrameworkElement owner, FxMode mode, Func<(AccentAnimation, IReadOnlyList<Rgb>)>? spec = null,
        int stops = 6, double angle = 0, bool preview = false, double offset = 0)
    {
        double rad = angle * Math.PI / 180;
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.5 - Math.Cos(rad) / 2, 0.5 - Math.Sin(rad) / 2),
            EndPoint = new Point(0.5 + Math.Cos(rad) / 2, 0.5 + Math.Sin(rad) / 2),
        };
        stops = Math.Max(2, stops);
        for (int i = 0; i < stops; i++) brush.GradientStops.Add(new GradientStop(Theme.AccentBrush.Color, (double)i / (stops - 1)));
        Attach(owner, brush, mode, spec, preview, offset);
        return brush;
    }

    /// <summary>A new radial gradient (a soft glow: centre to edge, with the given alphas) coloured by the accent clock.</summary>
    public static RadialGradientBrush Radial(FrameworkElement owner, FxMode mode, (double offset, byte alpha)[] stops,
        Func<(AccentAnimation, IReadOnlyList<Rgb>)>? spec = null, bool preview = false)
    {
        var brush = new RadialGradientBrush();
        foreach (var (o, a) in stops)
        {
            var c = Theme.AccentBrush.Color;
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(a, c.R, c.G, c.B), o));
        }
        Attach(owner, brush, mode, spec, preview, 0);
        return brush;
    }

    static void Attach(FrameworkElement owner, GradientBrush brush, FxMode mode, Func<(AccentAnimation, IReadOnlyList<Rgb>)>? spec, bool preview, double offset)
    {
        var e = new Entry
        {
            Owner = new WeakReference<FrameworkElement>(owner),
            Brush = brush,
            X = brush.GradientStops.Select(s => s.Offset).ToArray(),
            A = brush.GradientStops.Select(s => s.Color.A).ToArray(),
            Mode = mode, Spec = spec, Preview = preview, Offset = offset,
        };
        void Add()
        {
            if (!Entries.Contains(e)) Entries.Add(e);
            Paint(e);
            Evaluate();
        }
        owner.Loaded += (_, _) => Add();
        owner.Unloaded += (_, _) => { Entries.Remove(e); Evaluate(); };
        owner.IsVisibleChanged += (_, _) => { if (owner.IsVisible) { Paint(e); Evaluate(); } };
        if (owner.IsLoaded) Add();
        else Paint(e);
    }

    /// <summary>Recolours one brush made here now (e.g. a glow that just appeared).</summary>
    public static void Repaint(GradientBrush brush)
    {
        foreach (var e in Entries) if (ReferenceEquals(e.Brush, brush)) { Paint(e); return; }
    }

    static void RefreshAll()
    {
        for (int i = Entries.Count - 1; i >= 0; i--)
        {
            if (!Entries[i].Owner.TryGetTarget(out _)) { Entries.RemoveAt(i); continue; }
            Paint(Entries[i]);
        }
    }

    static void Paint(Entry e)
    {
        var b = e.Brush;
        if (b.IsFrozen) return;
        var stops = b.GradientStops;
        if (stops.IsFrozen || stops.Count != e.X.Length) return;
        var now = Theme.AccentBrush.Color;
        var nowRgb = new Rgb(now.R, now.G, now.B);
        for (int i = 0; i < e.X.Length; i++)
        {
            Rgb c;
            if (e.Mode == FxMode.Solid || Theme.HighContrast) c = nowRgb;
            else if (e.Mode == FxMode.Follow) c = _mainRun ? AccentMotion.At(_anim, _pal, _base, _t, e.X[i]) : nowRgb;
            else
            {
                var (anim, pal) = e.Spec?.Invoke() ?? (_anim, _pal);
                c = AccentMotion.At(anim, pal, _base, _t + e.Offset, e.X[i]);
            }
            var col = Color.FromArgb(e.A[i], c.R, c.G, c.B);
            if (stops[i].Color != col) stops[i].Color = col;
        }
    }

    // ───────── the clock ─────────

    static bool OwnerVisible(Entry e) => e.Owner.TryGetTarget(out var o) && o.IsVisible;

    /// <summary>What the accent glow was last decided from (Settings shows <see cref="AccentGlowLogic.Describe"/> of it).</summary>
    public static GlowConditions GlowState { get; private set; } = new(true);

    /// <summary>The run/pause decision last made (Settings shows it as one line).</summary>
    public static AccentRunState State { get; private set; } = new(false, false, null, true);
    static string? _logged;

    /// <summary>What the clock sees right now (plain values for <see cref="AccentRunPolicy"/>).</summary>
    static AccentConditions Conditions()
    {
        var bat = Battery();
        return new AccentConditions
        {
            Chosen = _anim,
            HighContrast = Theme.HighContrast,
            // The settings themselves, not Anim.*: Theme.Apply (and so Configure) runs before Anim.Configure.
            AnimationsEnabled = _s?.Animations.Enabled ?? Anim.Enabled,
            ReduceMotion = _s?.Animations.ReducedMotion ?? false,
            // 3.17: the display off or the PC locked counts as nothing showing.
            WindowShowing = AnyWindowShowing() && !GlowPlayback.NobodyLooking(GlowWatch.DisplayOn, GlowWatch.SessionLocked),
            SaverMode = _s?.Performance.BatterySaver ?? BatterySaver.Auto,
            WindowsSaverOn = bat.saver || GlowWatch.SaverOn,
            OnAc = bat.onAc,
            WindowsAnimations = WindowsAnimationsOn(),
            Broken = _broken,
        };
    }

    /// <summary>Starts, pauses or stops the clock for the current settings and conditions.</summary>
    static void Evaluate()
    {
        try
        {
            var c = Conditions();
            var st = AccentRunPolicy.Decide(c);
            bool saver = AccentRunPolicy.SaverApplies(c);
            bool wasMain = _mainRun, wasMoving = _mainMoves;
            _mainRun = st.Running;
            // 3.17: a still palette (one colour, or Off) is painted once: nothing to tick.
            // 3.22: while a video plays (Smooth video), the gradient is painted once and stays: same colours, no flow.
            _mainMoves = _mainRun && !VideoQuiet.On && AccentMotion.MovesOverTime(_anim, _pal);
            bool anyFixed = false;
            Dictionary<Window, int>? moving = null; // 3.22.2: moving accent previews showing, per window
            foreach (var e in Entries)
            {
                if (!OwnerVisible(e)) continue;
                if (e.Owner.TryGetTarget(out var eo) && Window.GetWindow(eo) is { } ew && e.Mode == FxMode.Fixed && SpecMoves(e)) // previews only: Home's own accent fills never make it "busy"
                { moving ??= new(); moving.TryGetValue(ew, out var k); moving[ew] = k + 1; }
                // Settings previews move whenever motion is allowed; animated glows also pause on battery saver.
                if (e.Mode == FxMode.Fixed && st.PreviewsRun && (e.Preview || !saver) && SpecMoves(e)) anyFixed = true;
            }
            _previewRun = anyFixed && !VideoQuiet.On;
            // The accent glow: none with animations off or high contrast, still with reduce motion or (3.17: "Pause glow
            // animation in battery saver", on by default) Windows' battery/energy saver.
            bool glowSaver = GlowPlayback.SaverKeepsStill(_s?.General.AccentGlowPauseOnSaver ?? true, c.SaverMode, c.WindowsSaverOn);
            var gc = new GlowConditions(_s?.General.AccentGlow ?? true, c.AnimationsEnabled, c.ReduceMotion, c.HighContrast, glowSaver);
            bool glowChanged = gc != GlowState;
            GlowState = gc;
            AccentGlow.MovingFillsPerWindow = moving; // 3.22.2: they count towards a busy screen too
            bool glowTurns = AccentGlow.Evaluate(gc);
            _glowRun = glowTurns && c.WindowShowing && !_broken;
            bool tick = _mainMoves || _previewRun || _glowRun;
            if (tick && _fast is null)
            {
                _fast = new DispatcherTimer(DispatcherPriority.Normal, Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher) { Interval = TimeSpan.FromMilliseconds(33) };
                _fast.Tick += (_, _) => Tick();
            }
            if (tick && _fast is { IsEnabled: false }) { _last = Clock.Elapsed.TotalSeconds; _fast.Start(); }
            else if (!tick && _fast is { IsEnabled: true }) _fast.Stop();
            if (wasMain && !_mainRun) { Theme.RestoreAccent(); RefreshAll(); }
            else if (_mainRun && !_mainMoves && (!wasMain || wasMoving)) PaintStill();
            // 3.16.3's watchdog: only when Windows' notifications couldn't be wired (GlowWatch), else events say when to look.
            if (_watch is null && !GlowWatch.Installed && (AccentAnimating || Entries.Count > 0 || AccentGlow.Count > 0))
            {
                _watch = new DispatcherTimer(DispatcherPriority.Background, Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher) { Interval = TimeSpan.FromSeconds(1) };
                _watch.Tick += (_, _) => Evaluate();
                _watch.Start();
            }
            var line = st.Describe();
            if (line != _logged)
            {
                _logged = line;
                Log.Note(line + (c.WindowsAnimations == false && st.Running ? " (Windows' Animation effects is off; the accent animation you picked runs anyway.)" : ""));
            }
            if (st != State || wasMain != _mainRun || glowChanged)
            {
                State = st;
                PausedReason = st.PausedReason;
                StateChanged?.Invoke();
            }
        }
        catch (Exception ex) { Log.Note("Accent animation: " + ex.Message); }
    }

    /// <summary>Whether an entry's own animation changes colour over time (a still palette needs no ticks).</summary>
    static bool SpecMoves(Entry e)
    {
        try
        {
            var (anim, pal) = e.Spec?.Invoke() ?? (_anim, _pal);
            return AccentMotion.MovesOverTime(anim, pal);
        }
        catch { return true; }
    }

    /// <summary>The accent animation with a still palette: its one colour, set once (no ticks).</summary>
    static void PaintStill()
    {
        try
        {
            var c = AccentMotion.Readable(AccentMotion.Solid(_anim, _pal, _base, _t), _white);
            Theme.SetLiveAccent(Color.FromRgb(c.R, c.G, c.B), _white);
            RefreshAll();
        }
        catch (Exception ex) { Log.Note("Accent animation: " + ex.Message); }
    }

    static void Tick()
    {
        // Never let an error escape: a DispatcherTimer tick that throws reaches App.OnDispatcherException every 33 ms.
        try { TickCore(); _errors = 0; }
        catch (Exception ex)
        {
            Log.Note("Accent animation tick: " + ex.Message);
            if (++_errors < 3) return;
            _broken = true;
            try { _fast?.Stop(); } catch { }
            bool wasMain = _mainRun;
            _mainRun = _mainMoves = _previewRun = _glowRun = false;
            try { if (wasMain) Theme.RestoreAccent(); } catch { }
            Evaluate(); // records why it stopped (Settings shows it)
        }
    }

    static void TickCore()
    {
        double now = Clock.Elapsed.TotalSeconds;
        double dt = AccentRunPolicy.TickStep(now - _last); // real time: fewer ticks never mean slower motion
        _last = now;
        if (_glowRun) AccentGlow.Tick(dt, now);
        _t += dt * _speed;
        if (_mainMoves)
        {
            var c = AccentMotion.Readable(AccentMotion.Solid(_anim, _pal, _base, _t), _white);
            Theme.SetLiveAccent(Color.FromRgb(c.R, c.G, c.B), _white);
        }
        for (int i = Entries.Count - 1; i >= 0; i--)
        {
            var e = Entries[i];
            if (!e.Owner.TryGetTarget(out var o)) { Entries.RemoveAt(i); continue; }
            if (!o.IsVisible) continue;
            if (e.Mode == FxMode.Fixed ? _previewRun || _mainMoves : _mainMoves) Paint(e);
        }
    }

    // ───────── conditions ─────────

    static bool AnyWindowShowing()
    {
        var app = Application.Current;
        if (app is null) return true;
        foreach (Window w in app.Windows)
        {
            // Small always-on windows (edge handles, the pin coach) don't count: only real launcher/app windows.
            if (w.IsVisible && w.WindowState != WindowState.Minimized && w.Opacity > 0.01 && w.ActualWidth >= 200 && w.ActualHeight >= 150) return true;
        }
        return false;
    }

    static (bool saver, bool onAc) Battery()
    {
        try { var b = DeviceStatus.GetBattery(); return (b.Saver, b.OnAc || !b.Present); }
        catch { return (false, true); }
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint winIni);
    const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

    /// <summary>Windows' "Animation effects" (true/false), or null when Windows can't say (treated as on).</summary>
    public static bool? WindowsAnimationsOn()
    {
        try
        {
            int v = 1;
            return SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref v, 0) ? v != 0 : null;
        }
        catch { return null; }
    }
}
