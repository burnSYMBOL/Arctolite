using Arctolite.Core.Settings;

namespace Arctolite.Core.Tints;

/// <summary>
/// 3.17: the glows' shared time line. Every glow's angle and breathing is a function of one "phase" (speed-scaled
/// seconds since start-up), so glows started at different moments, paused and resumed, or restarted at a new speed stay
/// phase-locked: the same glow is at the same angle at the same time as every other glow (each keeps its own fixed
/// start-angle offset, as before). A speed change re-anchors the line at the current phase, so nothing jumps.
/// </summary>
/// <param name="Anchor">Real seconds (since start-up) at which <paramref name="Phase"/> was reached.</param>
/// <param name="Phase">The phase (speed-scaled seconds) at <paramref name="Anchor"/>.</param>
/// <param name="Speed">Glow speed (already clamped).</param>
public readonly record struct GlowTimeline(double Anchor, double Phase, double Speed)
{
    /// <summary>A time line starting at 0 at real time 0.</summary>
    public static GlowTimeline Start(double speed) => new(0, 0, AccentGlowLogic.ClampSpeed(speed));

    /// <summary>The phase at real time <paramref name="seconds"/>.</summary>
    public double PhaseAt(double seconds)
    {
        if (!double.IsFinite(seconds)) return double.IsFinite(Phase) ? Phase : 0;
        double p = Phase + (seconds - Anchor) * Speed;
        return double.IsFinite(p) ? p : 0;
    }

    /// <summary>The same line from <paramref name="seconds"/> on, at a new speed (the phase carries on from where it is).</summary>
    public GlowTimeline WithSpeed(double seconds, double speed) =>
        new(double.IsFinite(seconds) ? seconds : Anchor, PhaseAt(seconds), AccentGlowLogic.ClampSpeed(speed));
}

/// <summary>
/// Where a glow (its window, the PC) is right now: plain values, so the pause decision is testable. Everything false
/// (the default) means it can be seen.
/// </summary>
public readonly record struct GlowSurroundings(
    bool ElementHidden = false, bool WindowHidden = false, bool WindowMinimized = false, bool WindowCloaked = false,
    bool DisplayOff = false, bool SessionLocked = false, bool WindowCovered = false);

/// <summary>
/// 3.17: when a glow's motion runs and where it stands (no WPF, unit-tested). The glows turn by WPF animations on their
/// own private transforms; these numbers start each animation at the shared phase and decide when nobody can see it.
/// </summary>
public static class GlowPlayback
{
    /// <summary>The frame rate the glows' animations ask for (the 3.16 clock's rate: same look, half the frames of 60).</summary>
    public const int FrameRate = 30;

    /// <summary>The breathing cycle at speed 1 (seconds; <see cref="AccentGlowLogic.Breathe"/>).</summary>
    public const double BreathePeriod = 2.4;

    /// <summary>How deep the breathing goes (1 ± this).</summary>
    public const double BreatheDepth = 0.03;

    static double Wrap(double a, double m)
    {
        if (!double.IsFinite(a)) return 0;
        a %= m;
        return a < 0 ? a + m : a;
    }

    /// <summary>A glow's angle at <paramref name="phase"/> (0–360): its own start angle plus the shared turn.</summary>
    public static double AngleAt(double phase, double startAngle) =>
        Wrap((double.IsFinite(startAngle) ? startAngle : 0) + AccentGlowLogic.DegreesPerSecond * (double.IsFinite(phase) ? phase : 0), 360);

    /// <summary>
    /// The offset (added to <paramref name="startAngle"/>) that puts a glow at <paramref name="angle"/> at
    /// <paramref name="phase"/>: a glow that stood still carries on from where it stands, without a jump. In (-180, 180].
    /// </summary>
    public static double OffsetFor(double angle, double phase, double startAngle)
    {
        if (!double.IsFinite(angle)) return 0;
        double d = Wrap(angle - AngleAt(phase, startAngle), 360);
        return d > 180 ? d - 360 : d;
    }

    /// <summary>Real seconds one full turn takes at <paramref name="speed"/>.</summary>
    public static double TurnSeconds(double speed) => 360 / (AccentGlowLogic.DegreesPerSecond * AccentGlowLogic.ClampSpeed(speed));

    /// <summary>Real seconds one breath takes at <paramref name="speed"/>.</summary>
    public static double BreatheSeconds(double speed) => BreathePeriod / AccentGlowLogic.ClampSpeed(speed);

    /// <summary>Where in its breath (0–1) a glow with stagger <paramref name="stagger"/> is at <paramref name="phase"/>.</summary>
    public static double BreatheFraction(double phase, double stagger) =>
        Wrap(((double.IsFinite(phase) ? phase : 0) + (double.IsFinite(stagger) ? stagger : 0)) / BreathePeriod, 1);

    /// <summary>The soft band's opacity at a point of the breath (same curve as <see cref="AccentGlowLogic.Breathe"/>).</summary>
    public static double BreatheAt(double fraction) => 1 + BreatheDepth * Math.Sin(2 * Math.PI * (double.IsFinite(fraction) ? fraction : 0));

    /// <summary>
    /// The easing an animation from 1 to 1 + <see cref="BreatheDepth"/> uses so it draws the breath: progress
    /// <paramref name="t"/> (0–1 of one breath) started at <paramref name="startFraction"/> → sin(2π(start + t)).
    /// </summary>
    public static double BreatheEase(double t, double startFraction) => Math.Sin(2 * Math.PI * ((double.IsFinite(t) ? t : 0) + startFraction));

    /// <summary>Why a turning glow pauses right now (null: nothing stops it, it runs).</summary>
    public static string? PauseReason(GlowSurroundings s) =>
        s.DisplayOff ? "the display is off"
        : s.SessionLocked ? "the PC is locked"
        : s.WindowHidden ? "its window is hidden"
        : s.WindowMinimized ? "its window is minimized"
        : s.WindowCloaked ? "its window is on another desktop"
        : s.ElementHidden ? "it isn't on screen"
        : s.WindowCovered ? "its window is covered by other windows" // 3.22.2: Home waiting behind an app, say
        : null;

    /// <summary>Whether a glow of <paramref name="mode"/> actually runs its animation in these surroundings.</summary>
    public static bool Runs(GlowMode mode, GlowSurroundings s) => mode == GlowMode.Animated && PauseReason(s) is null;

    /// <summary>Whether nothing Arctolite draws can be seen at all (display off or locked): every clock can sleep.</summary>
    public static bool NobodyLooking(bool displayOn, bool sessionLocked) => !displayOn || sessionLocked;

    /// <summary>
    /// 3.17: whether battery saver keeps the glow still ("Pause glow animation in battery saver", on by default).
    /// Off: the glow keeps turning whatever the power. On: still with Arctolite's Battery saver set to Always, or set to
    /// Auto while Windows' battery saver / energy saver is on (plugged in or not: Windows 11's energy saver can be on
    /// either way). Battery saver Off: never. Glows stay visible; only their motion stops.
    /// </summary>
    public static bool SaverKeepsStill(bool pauseOnSaver, BatterySaver mode, bool windowsSaverOn) =>
        pauseOnSaver && mode switch
        {
            BatterySaver.Off => false,
            BatterySaver.Always => true,
            _ => windowsSaverOn,
        };

    /// <summary>
    /// Whether a small glow element may be kept as a cached bitmap: only while it's still (nothing to redraw), never
    /// with compatibility rendering, and only for small elements (never large containers: a big cache costs more
    /// video memory than it saves).
    /// </summary>
    public static bool MayCache(GlowMode mode, bool shown, double width, double height, bool compatibility) =>
        !compatibility && shown && mode == GlowMode.Static
        && double.IsFinite(width) && double.IsFinite(height) && width > 0 && height > 0
        && width <= MaxCacheWidth && height <= MaxCacheHeight;

    /// <summary>The largest element (DIPs) whose still glow is cached: buttons, chips, switches, not cards or windows.</summary>
    public const double MaxCacheWidth = 320, MaxCacheHeight = 96;
}
