namespace Arctolite.Core.Startup;

/// <summary>
/// 3.18 "return memory when idle": decides when Arctolite gives memory back to Windows with one compacting garbage
/// collection. Pure logic (no WPF, unit-tested); the launcher feeds it events (Services/IdleMemory.cs).
/// <para>
/// A trim is due once Arctolite has been in the background (no Arctolite window active: all minimised, hidden or
/// behind other apps) for <see cref="Delay"/>, start-up is over, nothing is busy (a recording, a download, a timer
/// on screen…), and it hasn't trimmed since it was last in the foreground: at most once per idle period. Coming back
/// to the foreground starts a new period. No working-set trimming (SetProcessWorkingSetSize): that pages everything
/// out and makes the next restore stutter with page faults; a compacting GC returns freed pages without that.
/// </para>
/// </summary>
public sealed class IdleTrimTracker
{
    /// <summary>How long in the background before the trim.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMinutes(2);

    DateTime? _backgroundSinceUtc;
    bool _trimmed;

    /// <summary>Start-up is over (the launcher drew, or start-up ended without showing it).</summary>
    public bool StartupDone { get; set; }

    /// <summary>Whether Arctolite is in the background right now, and since when (UTC).</summary>
    public DateTime? BackgroundSinceUtc => _backgroundSinceUtc;

    /// <summary>Already trimmed in this background period.</summary>
    public bool TrimmedThisPeriod => _trimmed;

    /// <summary>An Arctolite window became active: a new period starts next time it goes to the background.</summary>
    public void Foreground()
    {
        _backgroundSinceUtc = null;
        _trimmed = false;
    }

    /// <summary>No Arctolite window is active any more (repeated calls keep the first time).</summary>
    public void Background(DateTime nowUtc) => _backgroundSinceUtc ??= nowUtc;

    /// <summary>How long until a trim may be due (zero: now), or null when none will be in this period.</summary>
    public TimeSpan? DueIn(DateTime nowUtc)
    {
        if (_trimmed || _backgroundSinceUtc is not { } since) return null;
        var left = since + Delay - nowUtc;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>
    /// 3.18 review: how long the user must have left mouse, touch and keyboard alone (anywhere on the PC) before the
    /// trim. The blocking collection pauses every managed thread for a moment — Arctolite's low-level mouse hook
    /// (top-edge scroll) and Edges' handles included — so it must never land while someone is moving the pointer.
    /// </summary>
    public static readonly TimeSpan MinInputQuiet = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Whether to trim now. <paramref name="busy"/>: something is running that a short pause could disturb (audio,
    /// recording, a Live Activity, an Arctolite window in use). <paramref name="sinceInput"/>: time since the last
    /// user input on the PC (null: unknown, counts as quiet).
    /// </summary>
    public bool ShouldTrim(DateTime nowUtc, bool busy, TimeSpan? sinceInput = null) =>
        StartupDone && !busy && (sinceInput is not { } q || q >= MinInputQuiet) && DueIn(nowUtc) == TimeSpan.Zero;

    /// <summary>The trim ran: not again until Arctolite has been in the foreground.</summary>
    public void MarkTrimmed() => _trimmed = true;
}
