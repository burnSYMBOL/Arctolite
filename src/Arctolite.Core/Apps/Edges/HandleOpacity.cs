namespace Arctolite.Core.Apps.Edges;

/// <summary>What an edge handle's bar is doing: resting, touched, just let go, or previewed from the settings.</summary>
public enum HandlePhase
{
    /// <summary>Nothing going on: the bar shows at its resting <see cref="HandleConfig.Opacity"/>.</summary>
    Resting,
    /// <summary>A finger, pen or the mouse is down on the handle: the bar shows at its interaction opacity.</summary>
    Touching,
    /// <summary>Just let go: the bar stays at its interaction opacity a moment, then fades back.</summary>
    Releasing,
    /// <summary>The interaction-opacity slider is being dragged: the bar shows it, then fades back.</summary>
    Previewing,
}

/// <summary>
/// How visible an edge handle's bar is (pure, so it can be tested): at rest it shows at <see cref="HandleConfig.Opacity"/>
/// (0 = invisible, the touch area still works); while it's touched it fades in to its
/// <see cref="HandleConfig.InteractionOpacity"/> (never dimmer than at rest), holds during the gesture, and fades back
/// <see cref="ReleaseHoldMs"/> after letting go. With Reduce motion (or animations off) the changes are instant.
/// </summary>
public static class HandleOpacity
{
    /// <summary>The interaction opacity a handle starts with (and older settings get once).</summary>
    public const double DefaultInteraction = 0.15;

    /// <summary>Fade in on touch-down, and back to resting once the hold after release is over (ms).</summary>
    public const double FadeInMs = 90, FadeOutMs = 260;

    /// <summary>How long the bar stays at its interaction opacity after letting go (or after the last slider move).</summary>
    public const double ReleaseHoldMs = 400;

    static double Unit(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0;

    /// <summary>The bar's opacity while it's touched: the interaction opacity, but never dimmer than at rest.</summary>
    public static double Interacting(double resting, double interaction) => Math.Max(Unit(resting), Unit(interaction));

    /// <summary>The opacity the bar should show in a phase.</summary>
    public static double Target(HandlePhase phase, double resting, double interaction) =>
        phase == HandlePhase.Resting ? Unit(resting) : Interacting(resting, interaction);

    /// <summary>Whether the bar needs drawing at all (it's never seen when both opacities are 0).</summary>
    public static bool BarNeeded(double resting, double interaction) => Unit(resting) > 0 || Unit(interaction) > 0;

    /// <summary>How long a fade into <paramref name="to"/> takes: 0 with Reduce motion or animations off (instant).</summary>
    public static double FadeMs(HandlePhase to, bool reduceMotion, bool animationsOn) =>
        reduceMotion || !animationsOn ? 0 : to == HandlePhase.Resting ? FadeOutMs : FadeInMs;
}

/// <summary>
/// The bar's phase over time (pure: the caller passes the time and runs a timer for <see cref="SettleAt"/>).
/// Touch-down → Touching; release → Releasing for <see cref="HandleOpacity.ReleaseHoldMs"/>; a slider preview →
/// Previewing for as long (never interrupts a touch); then Resting.
/// </summary>
public sealed class HandleOpacityState
{
    public HandlePhase Phase { get; private set; } = HandlePhase.Resting;

    /// <summary>When Releasing or Previewing ends (ms, the caller's clock), or null.</summary>
    public double? SettleAt { get; private set; }

    public void Down()
    {
        Phase = HandlePhase.Touching;
        SettleAt = null;
    }

    public void Up(double now)
    {
        if (Phase != HandlePhase.Touching) return;
        Phase = HandlePhase.Releasing;
        SettleAt = now + HandleOpacity.ReleaseHoldMs;
    }

    /// <summary>The interaction opacity is being changed in the settings: show it for a moment (not while touched).</summary>
    public void Preview(double now)
    {
        if (Phase == HandlePhase.Touching) return;
        Phase = HandlePhase.Previewing;
        SettleAt = now + HandleOpacity.ReleaseHoldMs;
    }

    /// <summary>Moves on to Resting once the hold is over; true when the phase changed.</summary>
    public bool Tick(double now)
    {
        if (Phase is not (HandlePhase.Releasing or HandlePhase.Previewing) || SettleAt is not { } at || now < at) return false;
        Phase = HandlePhase.Resting;
        SettleAt = null;
        return true;
    }

    /// <summary>Back to resting at once (the handle was hidden).</summary>
    public void Reset()
    {
        Phase = HandlePhase.Resting;
        SettleAt = null;
    }

    public double Target(double resting, double interaction) => HandleOpacity.Target(Phase, resting, interaction);
}
