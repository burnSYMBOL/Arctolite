using Arctolite.Core.Settings;

namespace Arctolite.Core.Tints;

/// <summary>What the accent clock sees right now (all plain values, so the decision is unit-testable).</summary>
public sealed record AccentConditions
{
    /// <summary>The accent animation chosen in Settings › Appearance (Off: Solid).</summary>
    public AccentAnimation Chosen { get; init; }
    public bool HighContrast { get; init; }
    /// <summary>Settings › Animations › Animations (Arctolite's own switch).</summary>
    public bool AnimationsEnabled { get; init; } = true;
    /// <summary>Settings › Animations › Reduce motion.</summary>
    public bool ReduceMotion { get; init; }
    /// <summary>An Arctolite window (the launcher, Settings or an app) is on screen.</summary>
    public bool WindowShowing { get; init; } = true;
    /// <summary>Settings › Performance › Battery saver.</summary>
    public BatterySaver SaverMode { get; init; } = BatterySaver.Auto;
    /// <summary>Windows' own battery (energy) saver is on.</summary>
    public bool WindowsSaverOn { get; init; }
    /// <summary>Plugged in (or no battery at all).</summary>
    public bool OnAc { get; init; } = true;
    /// <summary>Windows' "Animation effects" (null: Windows can't say).</summary>
    public bool? WindowsAnimations { get; init; }
    /// <summary>The clock failed repeatedly and stopped itself until the settings are applied again.</summary>
    public bool Broken { get; init; }
}

/// <summary>Whether the accent animation runs, and if not, why (in words for Settings and the log).</summary>
public sealed record AccentRunState(bool Chosen, bool Running, string? PausedReason, bool PreviewsRun)
{
    /// <summary>The one diagnostic line Settings shows under the accent animation picker.</summary>
    public string Describe() =>
        !Chosen ? "Accent animation: off (Solid)."
        : Running ? "Accent animation: running — every accent-coloured button, switch, slider and highlight is moving."
        : $"Accent animation: paused because {PausedReason}.";
}

/// <summary>
/// The accent animation's run/pause decision (no WPF). An accent animation you chose runs everywhere unless:
/// high contrast is on, Arctolite's own animations are off or Reduce motion is on, no Arctolite window is showing,
/// battery saver applies (Settings › Performance › Battery saver: Always; or Auto while Windows' energy saver is on
/// <em>and</em> running on battery), or the clock broke. Windows' "Animation effects" doesn't pause it: picking an
/// accent animation in Arctolite is an explicit choice (Arctolite's Reduce motion is the switch for that).
/// </summary>
public static class AccentRunPolicy
{
    public const string HighContrastReason = "high contrast is on";
    public const string AnimationsOffReason = "Arctolite's animations are off (Settings › Animations)";
    public const string ReduceMotionReason = "Reduce motion is on (Settings › Animations)";
    public const string HiddenReason = "no Arctolite window is showing";
    public const string SaverAlwaysReason = "Battery saver is set to Always (Settings › Performance)";
    public const string SaverReason = "Windows' battery saver is on and the PC is on battery";
    public const string BrokenReason = "it hit an error (it restarts the next time a setting changes; see the log)";

    /// <summary>True when battery saver should pause motion now.</summary>
    public static bool SaverApplies(AccentConditions c) => c.SaverMode switch
    {
        BatterySaver.Always => true,
        BatterySaver.Off => false,
        _ => c.WindowsSaverOn && !c.OnAc,
    };

    public static AccentRunState Decide(AccentConditions c)
    {
        bool chosen = c.Chosen != AccentAnimation.Off;
        bool userOff = !c.AnimationsEnabled || c.ReduceMotion;
        // Settings previews keep moving under battery saver so you can see what you're picking.
        bool previews = !userOff && c.WindowShowing && !c.Broken;
        if (!chosen) return new(false, false, null, previews);
        string? reason =
            c.HighContrast ? HighContrastReason
            : !c.AnimationsEnabled ? AnimationsOffReason
            : c.ReduceMotion ? ReduceMotionReason
            : c.Broken ? BrokenReason
            : !c.WindowShowing ? HiddenReason
            : SaverApplies(c) ? (c.SaverMode == BatterySaver.Always ? SaverAlwaysReason : SaverReason)
            : null;
        return new(true, reason is null, reason, previews);
    }

    /// <summary>The longest step one clock tick may take (seconds).</summary>
    public const double MaxTickStep = 0.25;

    /// <summary>
    /// How far the animations move on a clock tick that came <paramref name="elapsed"/> seconds after the last. Real time,
    /// so a busy UI thread that delivers fewer ticks makes the motion choppier but never slower (before 3.16.1 it was capped at 0.1 s, so
    /// a starved clock during setup made every glow crawl); capped so one very late tick doesn't jump.
    /// </summary>
    public static double TickStep(double elapsed) => double.IsFinite(elapsed) ? Math.Clamp(elapsed, 0, MaxTickStep) : 0;
}
