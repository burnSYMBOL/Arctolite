namespace Arctolite.Core.Power;

/// <summary>
/// What is known about the PC's power and network right now (plain values, so every "do less on battery" decision is
/// unit-testable). Every fact defaults to the unconstrained case (on AC, no saver, unmetered): when Windows can't tell
/// us something we behave exactly like 3.17.
/// </summary>
public sealed record PowerFacts
{
    /// <summary>Running on battery (not plugged in).</summary>
    public bool OnBattery { get; init; }
    /// <summary>Windows' battery saver / energy saver is on.</summary>
    public bool EnergySaver { get; init; }
    /// <summary>The internet connection is metered (mobile data, a metered Wi-Fi, roaming or over its data limit).</summary>
    public bool Metered { get; init; }
    /// <summary>Settings › Advanced › Compatibility rendering: no stretching, no alignment (the 3.17 timing).</summary>
    public bool Compatibility { get; init; }

    /// <summary>On AC, no saver, unmetered: everything runs like 3.17.</summary>
    public bool Unconstrained => !OnBattery && !EnergySaver && !Metered;

    public static readonly PowerFacts Default = new();
}
