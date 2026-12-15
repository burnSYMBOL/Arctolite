namespace Arctolite.Core.Power;

/// <summary>How important a periodic network fetch is.</summary>
public enum RefreshKind
{
    /// <summary>Safety and messages (official weather alerts, mail): never stretched or skipped.</summary>
    Essential,
    /// <summary>Feeds and forecasts (News, Weather, Podcasts' feed checks, calendar subscriptions).</summary>
    Normal,
    /// <summary>Big optional downloads (podcast auto-downloads): only on AC and unmetered unless the user allows more.</summary>
    Bulk,
}

/// <summary>
/// Smarter background refresh (3.18): on AC and an unmetered connection everything behaves exactly like 3.17. On battery
/// intervals double, on battery saver or a metered connection they quadruple, and a window nobody can see stops
/// fetching on its timer and catches up when it's opened instead. Pure and unit-tested.
/// </summary>
public static class RefreshPolicy
{
    /// <summary>The multiplier for a fetch interval.</summary>
    public static int Factor(RefreshKind kind, PowerFacts f)
    {
        if (kind == RefreshKind.Essential || f.Compatibility) return 1;
        if (f.EnergySaver || f.Metered) return 4;
        if (f.OnBattery) return 2;
        return 1;
    }

    /// <summary>The interval to use for a timer-driven fetch.</summary>
    public static TimeSpan Interval(RefreshKind kind, TimeSpan baseInterval, PowerFacts f) =>
        TimeSpan.FromTicks(baseInterval.Ticks * Factor(kind, f));

    /// <summary>
    /// Whether a timer tick may fetch now. Unconstrained (AC, unmetered) and essential fetches: always (as in 3.17).
    /// Otherwise only while the window can be seen; a hidden one catches up when it's opened (<see cref="StaleOnOpen"/>).
    /// </summary>
    public static bool TimerMayFetch(RefreshKind kind, PowerFacts f, bool visible)
    {
        if (kind == RefreshKind.Essential || f.Compatibility || f.Unconstrained) return true;
        return visible;
    }

    /// <summary>
    /// When a window is opened or activated: is the data old enough to fetch now? Somebody is looking, so plain battery
    /// doesn't stretch this; saver and metered connections still do (×4).
    /// </summary>
    public static bool StaleOnOpen(DateTimeOffset lastFetched, TimeSpan baseInterval, PowerFacts f, DateTimeOffset now, RefreshKind kind = RefreshKind.Normal)
    {
        var looking = f with { OnBattery = false };
        return now - lastFetched >= Interval(kind, baseInterval, looking);
    }

    /// <summary>
    /// Whether a timer-driven fetch is due given when it last ran: 90 % of the stretched interval has passed (aligned
    /// ticks land a little before "exactly one interval since the last fetch"; this keeps them from skipping a round).
    /// </summary>
    public static bool Due(DateTimeOffset lastFetched, TimeSpan baseInterval, PowerFacts f, DateTimeOffset now, RefreshKind kind = RefreshKind.Normal) =>
        now - lastFetched >= TimeSpan.FromTicks(Interval(kind, baseInterval, f).Ticks * 9 / 10);

    /// <summary>
    /// Whether optional bulk downloads (podcast auto-downloads) may start: unmetered unless <paramref name="allowMetered"/>,
    /// on AC unless <paramref name="allowBattery"/>, and never on battery saver unless both are allowed.
    /// </summary>
    public static bool MayDownloadBulk(PowerFacts f, bool allowMetered, bool allowBattery)
    {
        if (f.Metered && !allowMetered) return false;
        if (f.OnBattery && !allowBattery) return false;
        if (f.EnergySaver && !(allowBattery && allowMetered)) return false;
        return true;
    }
}
