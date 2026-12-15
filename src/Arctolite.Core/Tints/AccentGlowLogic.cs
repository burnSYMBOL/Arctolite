using Arctolite.Core.Apps.Center;
using Arctolite.Core.Settings;

namespace Arctolite.Core.Tints;

/// <summary>How the accent glow is drawn right now.</summary>
public enum GlowMode
{
    /// <summary>No glow (the setting is off, Arctolite's animations are off, or high contrast is on).</summary>
    None,
    /// <summary>A still glow (Reduce motion, battery saver, or past the per-window cap of turning glows).</summary>
    Static,
    /// <summary>A slowly turning, breathing glow.</summary>
    Animated,
}

/// <summary>What decides the accent glow's mode (plain values, so the decision is testable).</summary>
public readonly record struct GlowConditions(
    bool Enabled, bool AnimationsEnabled = true, bool ReduceMotion = false, bool HighContrast = false, bool SaverApplies = false);

/// <summary>
/// The accent glow's arithmetic (no WPF, unit-tested): its colourways, when it shows and moves, how soft and strong
/// it is, and how it turns and breathes. The glow itself (UI/AccentGlow.cs) is drawn outside accent buttons, selected
/// chips and switches that are on, like the AI island's Siri glow.
/// </summary>
public static class AccentGlowLogic
{
    public const double MinSpeed = 0.25, MaxSpeed = 3;
    /// <summary>
    /// At most this many glows turn in one window; the rest stay still (cheap on pages full of buttons): 12, or 6 on a
    /// Light PC (3.18, <see cref="DeviceProfile"/>).
    /// </summary>
    public static int MaxAnimatedPerWindow => DeviceProfile.MaxAnimatedGlowsPerWindow;
    /// <summary>
    /// How fast the glow turns at speed 1: the AI island's own speed while it thinks (the state whose opacity Normal
    /// uses), so the default glow is the island's, turn for turn.
    /// </summary>
    public static readonly double DegreesPerSecond = IslandLogic.Glow(IslandState.Thinking, animate: true).DegreesPerSecond;

    /// <summary>The colourways in the order the pickers show them, with their names.</summary>
    public static readonly IReadOnlyList<(AccentGlowColors Colors, string Name)> Choices = new[]
    {
        (AccentGlowColors.Island, "Island"), (AccentGlowColors.Gemini, "Gemini"), (AccentGlowColors.Aurora, "Aurora"),
        (AccentGlowColors.Sunset, "Sunset"), (AccentGlowColors.Ocean, "Ocean"), (AccentGlowColors.Neon, "Neon"),
        (AccentGlowColors.Accent, "Accent only"), (AccentGlowColors.Custom, "Custom"),
    };

    /// <summary>The AI island's Siri-like colours (pink, violet, blue, cyan, orange).</summary>
    public static IReadOnlyList<Rgb> IslandColors { get; } =
        IslandLogic.GlowColors.Select(c => new Rgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)).ToArray();

    /// <summary>
    /// The colours of a colourway. Accent: shades of your accent. Custom: your 2–5 palette colours (shades of the
    /// accent until two are picked).
    /// </summary>
    public static IReadOnlyList<Rgb> Palette(AccentGlowColors colors, Rgb accent, IReadOnlyList<string>? custom = null) => colors switch
    {
        AccentGlowColors.Island => IslandColors,
        AccentGlowColors.Gemini => AccentMotion.Palette(AccentPalette.Gemini, accent),
        AccentGlowColors.Aurora => AccentMotion.Palette(AccentPalette.Aurora, accent),
        AccentGlowColors.Sunset => AccentMotion.Palette(AccentPalette.Sunset, accent),
        AccentGlowColors.Ocean => AccentMotion.Palette(AccentPalette.Ocean, accent),
        AccentGlowColors.Neon => AccentMotion.Palette(AccentPalette.Neon, accent),
        AccentGlowColors.Custom => AccentMotion.Palette(AccentPalette.Custom, accent, custom),
        _ => AccentMotion.Palette(AccentPalette.Accent, accent),
    };

    /// <summary>
    /// The gradient around the glow: the palette spread evenly with the first colour again at the end, so the
    /// turning gradient has no seam.
    /// </summary>
    public static IReadOnlyList<(Rgb Color, double Offset)> Stops(IReadOnlyList<Rgb> palette)
    {
        if (palette.Count == 0) return Array.Empty<(Rgb, double)>();
        if (palette.Count == 1) return new[] { (palette[0], 0.0), (palette[0], 1.0) };
        var list = new List<(Rgb, double)>(palette.Count + 1);
        for (int i = 0; i < palette.Count; i++) list.Add((palette[i], (double)i / palette.Count));
        list.Add((palette[0], 1.0));
        return list;
    }

    /// <summary>
    /// Whether the glow shows and moves. Off, Arctolite's animations off or high contrast: none. Reduce motion or
    /// battery saver: still. Otherwise it turns. (Windows' own "Animation effects" doesn't count: see AGENTS.md.)
    /// </summary>
    public static GlowMode Mode(GlowConditions c) =>
        !c.Enabled || c.HighContrast || !c.AnimationsEnabled ? GlowMode.None
        : c.ReduceMotion || c.SaverApplies ? GlowMode.Static
        : GlowMode.Animated;

    /// <summary>One line for Settings: whether the glow shows and moves right now, and why not.</summary>
    public static string Describe(GlowConditions c) => Mode(c) switch
    {
        GlowMode.Animated => $"The glow is on and moving (at most {MaxAnimatedPerWindow} glows move in a window at once; the rest stay still).",
        GlowMode.Static => "The glow stays still because " + (c.ReduceMotion ? AccentRunPolicy.ReduceMotionReason : "battery saver is on (Pause glow animation in battery saver)") + ".",
        _ => !c.Enabled ? "The glow is off."
            : "The glow is hidden because " + (c.HighContrast ? AccentRunPolicy.HighContrastReason : AccentRunPolicy.AnimationsOffReason) + ".",
    };

    /// <summary>The mode of the <paramref name="rank"/>-th visible glow in its window (0-based): past the cap they stay still.</summary>
    public static GlowMode ModeFor(GlowMode overall, int rank) =>
        overall == GlowMode.Animated && rank >= MaxAnimatedPerWindow ? GlowMode.Static : overall;

    // ───────── the AI island's glow, in numbers ─────────
    // The island (UI/AIIsland.cs) draws its glow as two layers of one full-colour gradient: a crisp band EdgeWidth wide
    // right outside the pill, and a SoftFrom–SoftTo band outside that, softened by a Gaussian BlurEffect of radius
    // BlurRadius. Every accent glow is drawn from these same numbers (UI/GlowRenderer.cs), so they can't drift apart.

    /// <summary>The crisp band right outside the shape (DIPs).</summary>
    public const double EdgeWidth = 2;
    /// <summary>The soft band, from this far outside the shape to <see cref="SoftTo"/>, before it's blurred.</summary>
    public const double SoftFrom = 2, SoftTo = 7;
    /// <summary>The island's BlurEffect radius (Gaussian).</summary>
    public const double BlurRadius = 16;
    /// <summary>WPF's Gaussian BlurEffect uses a standard deviation of a third of its radius.</summary>
    public const double BlurSigma = BlurRadius / 3;
    /// <summary>Past this distance the blurred band is below 1/255: nothing left to draw.</summary>
    public const double SoftReach = 22;
    /// <summary>The soft band is drawn as nested rings this far apart (DIPs).</summary>
    public const double RingStep = 1.5;

    /// <summary>
    /// The glow's opacity for a strength, matching the island's own states: Subtle is the island at rest (0.45),
    /// Normal the island while it thinks (0.9), Strong the island listening to a loud voice (1).
    /// </summary>
    public static double Opacity(AccentGlowStrength s) => s switch
    {
        AccentGlowStrength.Subtle => 0.45,
        AccentGlowStrength.Strong => 1,
        _ => 0.9,
    };

    /// <summary>The crisp band's opacity for a glow opacity (the island's rule: a little brighter than the soft band).</summary>
    public static double EdgeOpacity(double opacity) =>
        double.IsFinite(opacity) ? Math.Clamp(opacity + 0.15, 0, 1) : 0;

    /// <summary>
    /// How opaque the island's blurred soft band is at <paramref name="x"/> DIPs outside the shape (0–1): the
    /// SoftFrom–SoftTo band at full opacity convolved with the Gaussian (exact for a straight edge).
    /// </summary>
    public static double SoftAt(double x)
    {
        if (!double.IsFinite(x)) return 0;
        double k = BlurSigma * Math.Sqrt(2);
        return Math.Max(0, 0.5 * (Erf((SoftTo - x) / k) - Erf((SoftFrom - x) / k)));
    }

    /// <summary>
    /// The soft band as nested rings for a drawing context (no BlurEffect needed, so the control stays sharp): ring
    /// k covers 0 – <c>Outer</c> outside the shape and is drawn at <c>Alpha</c>; stacked, they rebuild
    /// <see cref="SoftAt"/> × <paramref name="opacity"/> (flat inside the band's middle, which the crisp band covers
    /// anyway). Outermost first; drawing order doesn't change the result.
    /// </summary>
    public static (double Outer, double Alpha)[] SoftRings(double opacity, double step = RingStep)
    {
        opacity = double.IsFinite(opacity) ? Math.Clamp(opacity, 0, 1) : 0;
        if (!double.IsFinite(step) || step < 0.5) step = RingStep;
        int n = (int)Math.Ceiling(SoftReach / step);
        var rings = new (double, double)[n];
        double peak = SoftAt((SoftFrom + SoftTo) / 2);
        double before = 0; // the stacked opacity of the rings further out
        for (int k = 0; k < n; k++)
        {
            double outer = SoftReach - k * step, inner = Math.Max(0, outer - step);
            double mid = (outer + inner) / 2;
            double target = opacity * (mid < (SoftFrom + SoftTo) / 2 ? peak : SoftAt(mid));
            target = Math.Max(target, before);
            double a = before >= 1 ? 0 : 1 - (1 - target) / (1 - before);
            rings[k] = (outer, Math.Clamp(a, 0, 1));
            before = target;
        }
        return rings;
    }

    /// <summary>What the stacked <see cref="SoftRings"/> add up to at <paramref name="x"/> DIPs outside the shape.</summary>
    public static double Stacked(IReadOnlyList<(double Outer, double Alpha)> rings, double x)
    {
        double clear = 1;
        foreach (var (outer, a) in rings) if (x < outer) clear *= 1 - a;
        return 1 - clear;
    }

    /// <summary>The error function (Abramowitz and Stegun 7.1.26, within 1.5e-7).</summary>
    public static double Erf(double x)
    {
        double s = Math.Sign(x);
        x = Math.Abs(x);
        double t = 1 / (1 + 0.3275911 * x);
        double y = 1 - ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
        return s * y;
    }

    // ───────── the glow's colours ─────────

    /// <summary>
    /// The colours a glow actually uses. By default (<paramref name="includeAccent"/> off, 3.14) exactly the colourway,
    /// so the default glow is the AI island's own. Opted in (Settings › Appearance › Accent glow › Include accent
    /// colour), your accent joins twice, on opposite sides, exactly as it is: never lightened or darkened, and no rim.
    /// </summary>
    public static IReadOnlyList<Rgb> Compose(IReadOnlyList<Rgb> palette, Rgb accent, bool includeAccent)
    {
        palette ??= Array.Empty<Rgb>();
        if (palette.Count == 0) palette = includeAccent ? Array.Empty<Rgb>() : IslandColors;
        if (!includeAccent) return palette;
        var list = new List<Rgb>(palette.Count + 2) { accent };
        int half = (palette.Count + 1) / 2;
        for (int i = 0; i < palette.Count; i++)
        {
            if (i == half && palette.Count >= 2) list.Add(accent);
            list.Add(palette[i]);
        }
        return list;
    }

    /// <summary>
    /// How far round a shape the glow visibly reaches (DIPs): past this the soft band is under 2 % even at full
    /// strength. Containers keep this much room (or don't clip) so a glow isn't cut off or covered by a neighbour.
    /// </summary>
    public const double Room = 18;

    /// <summary>Whether a widget glows: its own choice, or (null) the global "Glow on widgets".</summary>
    public static bool WidgetGlows(bool global, bool? own) => own ?? global;

    public static double ClampSpeed(double s) => double.IsFinite(s) ? Math.Clamp(s, MinSpeed, MaxSpeed) : 1;

    /// <summary>The glow's angle after <paramref name="dt"/> seconds at <paramref name="speed"/> (kept within 0–360).</summary>
    public static double Turn(double angle, double speed, double dt)
    {
        if (!double.IsFinite(angle)) angle = 0;
        if (!double.IsFinite(dt) || dt <= 0) return angle;
        var a = (angle + DegreesPerSecond * ClampSpeed(speed) * Math.Min(dt, 0.25)) % 360;
        return a < 0 ? a + 360 : a;
    }

    /// <summary>
    /// The island's gentle breathing (the soft band's opacity, 1 ± 3 % every 2.4 s at speed 1); <paramref name="phase"/>
    /// staggers glows.
    /// </summary>
    public static double Breathe(double seconds, double speed, double phase = 0)
    {
        if (!double.IsFinite(seconds)) return 1;
        return 1 + 0.03 * Math.Sin((seconds * ClampSpeed(speed) + phase) * 2 * Math.PI / 2.4);
    }

    /// <summary>A start angle for the n-th glow made, so neighbouring glows don't turn in step (golden-angle spacing).</summary>
    public static double StartAngle(int n) => (n * 137.508) % 360;
}
