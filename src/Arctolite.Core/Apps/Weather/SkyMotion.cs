using Arctolite.Core.Settings;

namespace Arctolite.Core.Apps.Weather;

/// <summary>What the Weather sky sees right now (plain values, so the run/pause decision is unit-testable).</summary>
public sealed record SkyMotionConditions
{
    /// <summary>Weather's own "Moving sky" setting.</summary>
    public bool MovingSky { get; init; } = true;
    /// <summary>Settings › Animations › Animations (Arctolite's own master switch).</summary>
    public bool AnimationsEnabled { get; init; } = true;
    /// <summary>Settings › Animations › Reduce motion (Arctolite's own, not Windows').</summary>
    public bool ReduceMotion { get; init; }
    /// <summary>The window is shown, not minimized, and the sky is on screen.</summary>
    public bool Showing { get; init; } = true;
    /// <summary>Settings › Performance › Battery saver.</summary>
    public BatterySaver SaverMode { get; init; } = BatterySaver.Auto;
    /// <summary>Windows' own battery (energy) saver is on.</summary>
    public bool WindowsSaverOn { get; init; }
    /// <summary>Plugged in (or no battery at all).</summary>
    public bool OnAc { get; init; } = true;
    /// <summary>WPF draws in software (no GPU: remote sessions, some VMs).</summary>
    public bool SoftwareRendering { get; init; }
    /// <summary>Windows' "Animation effects" (null: unknown). Informational only: it never stops the sky.</summary>
    public bool? WindowsAnimations { get; init; }
}

/// <summary>The sky's decision: moving or a still frame, the frame rate, and in words why it's still or slower.</summary>
public readonly record struct SkyMotion(bool Moving, int Fps, string? Reason)
{
    public string Describe() => Moving
        ? $"Moving sky: running at up to {Fps} frames a second" + (Reason is null ? "." : $" ({Reason}).")
        : $"Moving sky: still because {Reason}.";
}

/// <summary>
/// When the Weather sky moves. Only Arctolite's own switches stop it: Weather's "Moving sky", Arctolite's animations
/// off, or Arctolite's Reduce motion. Windows' "Animation effects" doesn't (it's off on many tablets and in remote
/// sessions, which froze the 3.3 sky), and neither does merely running on battery. Battery saver (Always, or Auto while
/// Windows' energy saver is on and the PC is on battery) and software rendering lower the frame rate instead of
/// freezing it. A window that is minimized or hidden pauses it (<see cref="SkyMotionConditions.Showing"/>).
/// </summary>
public static class SkyMotionPolicy
{
    public const int FullFps = 60, SaverFps = 30, SoftwareFps = 30;

    public const string SettingOffReason = "“Moving sky” is off in Weather settings";
    public const string AnimationsOffReason = "Arctolite's animations are off (Settings › Animations)";
    public const string ReduceMotionReason = "Reduce motion is on (Settings › Animations)";
    public const string HiddenReason = "the window is minimized or hidden";
    public const string SaverReason = "battery saver";
    public const string SoftwareReason = "software rendering";

    public static bool SaverApplies(SkyMotionConditions c) => c.SaverMode switch
    {
        BatterySaver.Always => true,
        BatterySaver.Off => false,
        _ => c.WindowsSaverOn && !c.OnAc,
    };

    /// <summary>The user's choice alone (settings): would the sky move if it were on screen?</summary>
    public static bool Wanted(SkyMotionConditions c) => c.MovingSky && c.AnimationsEnabled && !c.ReduceMotion;

    public static SkyMotion Decide(SkyMotionConditions c)
    {
        if (!c.MovingSky) return new(false, 0, SettingOffReason);
        if (!c.AnimationsEnabled) return new(false, 0, AnimationsOffReason);
        if (c.ReduceMotion) return new(false, 0, ReduceMotionReason);
        if (!c.Showing) return new(false, 0, HiddenReason);
        if (SaverApplies(c)) return new(true, SaverFps, SaverReason);
        if (c.SoftwareRendering) return new(true, SoftwareFps, SoftwareReason);
        return new(true, FullFps, null);
    }
}

/// <summary>How dark the translucent cards over the sky need to be for white text to read.</summary>
public static class SkyReadability
{
    /// <summary>The card fill's opacity for a sky of this brightness (0–1): light over a night sky, darker over fog or snow by day.</summary>
    public static double CardAlpha(double luma) => Math.Clamp(0.16 + (luma - 0.25) * 0.55, 0.16, 0.42);

    /// <summary>The card fill's opacity for these conditions (the sky's top and middle brightness).</summary>
    public static double CardAlpha(SkySpec s)
    {
        var (top, mid, _) = SkyPalette.Gradient(s);
        return CardAlpha((SkyPalette.Luma(top) + SkyPalette.Luma(mid)) / 2);
    }
}
