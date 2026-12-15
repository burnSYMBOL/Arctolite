using Arctolite.Core.Power;

namespace Arctolite.Core.Apps.AI;

/// <summary>
/// 3.19: when the automatic graphics-chip check (Processor = Automatic) may do its costly parts. The speed test loads
/// the model twice and runs it flat out, so never on battery or battery saver; the Vulkan build (~tens of MB) is never
/// fetched on a metered connection either. Unknown facts read as "allowed" except the engine's own battery reading.
/// Deferred checks are tried again after <see cref="PowerRetry"/>.
/// </summary>
public static class AccelCheckPolicy
{
    /// <summary>How long a check put off for power or network reasons waits before looking again.</summary>
    public static readonly TimeSpan PowerRetry = TimeSpan.FromMinutes(10);

    /// <summary>The speed test may run: plugged in, no battery saver (Windows' or the AI's own).</summary>
    public static bool MayBenchmark(bool onBattery, bool savingBattery, PowerFacts? facts) =>
        !onBattery && !savingBattery && facts is not { OnBattery: true } && facts is not { EnergySaver: true };

    /// <summary>The Vulkan build may be downloaded: as for the speed test, and not on a metered connection.</summary>
    public static bool MayDownload(bool onBattery, bool savingBattery, PowerFacts? facts) =>
        MayBenchmark(onBattery, savingBattery, facts) && facts is not { Metered: true };
}
