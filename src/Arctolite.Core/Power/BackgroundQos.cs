using System.Diagnostics;

namespace Arctolite.Core.Power;

/// <summary>Kinds of background work that may run under EcoQoS (lower CPU frequency, below-normal priority).</summary>
public enum EcoWork
{
    /// <summary>Finding installed apps and extracting their icons.</summary>
    Scan,
    /// <summary>Building search indexes (file-name scan, AI library).</summary>
    Index,
    /// <summary>Parsing refreshed feeds, forecasts, podcast episodes.</summary>
    Refresh,
    /// <summary>Writing downloaded bytes to disk (the network part is never throttled).</summary>
    DiskWrite,
    /// <summary>Making thumbnails.</summary>
    Thumbnail,
    /// <summary>Compacting/rotating logs and histories.</summary>
    Compaction,
    /// <summary>Anything else long-running that nobody waits for.</summary>
    Background,
}

/// <summary>Whether a kind of background work runs under EcoQoS right now (pure policy).</summary>
public static class EcoPolicy
{
    /// <summary>How long after start-up app scans and thumbnails run at full speed (the user is waiting for Home).</summary>
    public static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(20);

    /// <summary>
    /// False under Compatibility rendering. App scans run at full speed during the start-up grace period. Thumbnails are
    /// on screen while you scroll, so they're throttled only on battery. Everything else: always.
    /// </summary>
    public static bool Throttle(EcoWork work, PowerFacts facts, TimeSpan sinceStart)
    {
        if (facts.Compatibility) return false;
        return work switch
        {
            EcoWork.Scan => sinceStart >= StartupGrace,
            EcoWork.Thumbnail => facts.OnBattery || facts.EnergySaver,
            _ => true,
        };
    }
}

/// <summary>
/// Core's door to the app's EcoQoS helper (Platform/Eco.cs sets the hooks at start-up; in tests and tools they stay
/// null and everything runs normally). Lets Core code (AI library index, file-name scan, llama-server) ask for
/// background QoS without Core touching Windows APIs.
/// </summary>
public static class BackgroundQos
{
    /// <summary>Enters a background-QoS scope on the current thread (null hook: nothing happens).</summary>
    public static Func<EcoWork, IDisposable?>? EnterHook { get; set; }

    /// <summary>Puts a child process in (true) or out of (false) its idle, power-saving state.</summary>
    public static Action<Process, bool>? ProcessIdleHook { get; set; }

    /// <summary>
    /// <c>using (BackgroundQos.Enter(EcoWork.Index)) { … }</c> — synchronous work only: the scope belongs to this
    /// thread and is undone when disposed (don't await inside it).
    /// </summary>
    public static IDisposable Enter(EcoWork work)
    {
        try { return EnterHook?.Invoke(work) ?? Nothing.Instance; }
        catch { return Nothing.Instance; }
    }

    public static void SetProcessIdle(Process p, bool idle)
    {
        try { ProcessIdleHook?.Invoke(p, idle); } catch { }
    }

    sealed class Nothing : IDisposable
    {
        public static readonly Nothing Instance = new();
        public void Dispose() { }
    }
}
