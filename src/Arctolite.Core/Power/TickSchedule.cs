namespace Arctolite.Core.Power;

/// <summary>What a periodic timer is for: decides alignment, coalescing tolerance and battery stretching.</summary>
public enum TickKind
{
    /// <summary>A clock on screen (seconds, minutes): fires right after each boundary, never late, never stretched.</summary>
    Clock,
    /// <summary>Something critical (alarms, timers, notifications, mail checks): aligned, tiny tolerance, never stretched.</summary>
    Critical,
    /// <summary>Visible status (battery icon, relative times, "connected" badges): aligned and coalesced; stretched only while not visible.</summary>
    Status,
    /// <summary>Background refresh / housekeeping nobody watches: aligned, loosely coalesced, ×2 on battery, ×4 on saver.</summary>
    Refresh,
}

/// <summary>Pure timing maths for the shared ticker (local wall-clock time; no WPF, no timers).</summary>
public static class TickerMath
{
    /// <summary>The periods timers are snapped to, so ones with similar intervals fire on the same boundaries.</summary>
    public static readonly TimeSpan[] Buckets =
    {
        TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(3), TimeSpan.FromHours(6),
    };

    /// <summary>
    /// The smallest bucket that is at least <paramref name="period"/> (a timer never runs more often than asked), or
    /// the period itself when it is past the largest bucket or under a second.
    /// </summary>
    public static TimeSpan Bucket(TimeSpan period)
    {
        if (period < TimeSpan.FromSeconds(1)) return period;
        foreach (var b in Buckets) if (b >= period) return b;
        return period;
    }

    /// <summary>
    /// The first multiple of <paramref name="period"/> strictly after <paramref name="now"/>, counted from local midnight
    /// when the period divides a day (so minutes land on :00 seconds and quarter hours on :00/:15/:30/:45), else from
    /// <see cref="DateTime.MinValue"/>.
    /// </summary>
    public static DateTime NextBoundary(DateTime now, TimeSpan period)
    {
        if (period <= TimeSpan.Zero) return now;
        long p = period.Ticks;
        long origin = TimeSpan.TicksPerDay % p == 0 ? now.Date.Ticks : 0;
        long since = now.Ticks - origin;
        long next = origin + (since / p + 1) * p;
        return new DateTime(next, now.Kind);
    }

    /// <summary>
    /// When a newly started timer first fires. Clocks: the next boundary (so the display flips on time). Everything
    /// else (3.18 review): never later than the interval that was asked for (<paramref name="requested"/>, before
    /// bucketing and battery stretching; tolerance included), as a plain DispatcherTimer fired — a mail check or
    /// notification check started now must not wait up to 1.5 periods. Within that limit it prefers the latest shared
    /// boundary at least half the interval away (so it joins the others' wake-ups and a refresh that just ran isn't
    /// repeated a moment later); when there is none it fires at the limit itself, and later ticks align to the
    /// boundaries (<see cref="TickSchedule.TakeDue"/>).
    /// </summary>
    public static DateTime FirstDue(DateTime now, TimeSpan period, TickKind kind, TimeSpan? requested = null)
    {
        if (kind == TickKind.Clock || period <= TimeSpan.Zero) return NextBoundary(now, period);
        var asked = requested is { } r && r > TimeSpan.Zero && r < period ? r : period;
        var limit = asked - Tolerance(kind, period);
        if (limit <= TimeSpan.Zero) limit = asked;
        var latest = now + limit;
        // The last boundary at or before "latest": the one after (latest - 1 tick) minus a period, unless that is it.
        var b = NextBoundary(latest - TimeSpan.FromTicks(1), period);
        if (b > latest) b -= period;
        if (b > now && b - now >= TimeSpan.FromTicks(limit.Ticks / 2)) return b;
        return latest;
    }

    /// <summary>How late a timer may fire so it can share a wake-up with others (SetCoalescableTimer's tolerance).</summary>
    public static TimeSpan Tolerance(TickKind kind, TimeSpan period) => kind switch
    {
        TickKind.Clock => TimeSpan.Zero,
        TickKind.Critical => Min(TimeSpan.FromTicks(period.Ticks / 50), TimeSpan.FromMilliseconds(100)),
        TickKind.Status => Min(TimeSpan.FromTicks(period.Ticks / 10), TimeSpan.FromSeconds(1)),
        _ => Min(TimeSpan.FromTicks(period.Ticks / 10), TimeSpan.FromSeconds(30)),
    };

    static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}

/// <summary>How much longer timers wait on battery (pure policy).</summary>
public static class TickerPolicy
{
    /// <summary>
    /// The multiplier for a timer's period. Clocks and critical timers: always 1. Status: 1 while visible, ×2 on battery
    /// / ×4 on saver while not. Refresh: ×2 on battery, ×4 on saver. Compatibility rendering: always 1.
    /// </summary>
    public static int Stretch(TickKind kind, PowerFacts facts, bool visible = true)
    {
        if (facts.Compatibility || kind is TickKind.Clock or TickKind.Critical) return 1;
        if (kind == TickKind.Status && visible) return 1;
        if (facts.EnergySaver) return 4;
        if (facts.OnBattery) return 2;
        return 1;
    }
}

/// <summary>
/// The shared schedule behind the UI ticker: many periodic timers, one wake-up. Each entry is aligned to its period's
/// boundary; when the wake-up comes every entry already due (or due within its tolerance) fires together. Pure and
/// clock-free (the caller passes "now"), so it's unit-tested; the WPF side drives it with a single DispatcherTimer.
/// </summary>
public sealed class TickSchedule
{
    public sealed class Entry
    {
        internal Entry(TimeSpan requested, TickKind kind, bool snap, object? tag) { Requested = requested; Kind = kind; Snap = snap; Tag = tag; }
        public TimeSpan Requested { get; internal set; }
        public TickKind Kind { get; }
        public bool Snap { get; }
        public object? Tag { get; }
        /// <summary>The period in use (bucketed and stretched).</summary>
        public TimeSpan Period { get; internal set; }
        public TimeSpan Tolerance { get; internal set; }
        public DateTime Due { get; internal set; }
        /// <summary>No alignment, no coalescing, no stretching: "now + interval", like a plain DispatcherTimer.</summary>
        public bool Plain { get; internal set; }
        internal int Stretch { get; set; } = 1;
    }

    readonly List<Entry> _entries = new();

    public IReadOnlyList<Entry> Entries => _entries;

    /// <summary>Adds a timer starting now. <paramref name="snap"/>: round the period up to a shared bucket.</summary>
    public Entry Add(TimeSpan period, TickKind kind, DateTime now, int stretch = 1, bool snap = true, bool plain = false, object? tag = null)
    {
        if (period <= TimeSpan.Zero) period = TimeSpan.FromMilliseconds(1);
        var e = new Entry(period, kind, snap, tag) { Plain = plain, Stretch = Math.Max(1, stretch) };
        Compute(e);
        e.Due = plain ? now + e.Period : TickerMath.FirstDue(now, e.Period, kind, period);
        _entries.Add(e);
        return e;
    }

    public bool Remove(Entry e) => _entries.Remove(e);

    /// <summary>Changes one entry's stretch (power changed); keeps its phase when nothing changed.</summary>
    public void SetStretch(Entry e, int stretch, DateTime now, bool plain)
    {
        stretch = Math.Max(1, stretch);
        if (e.Stretch == stretch && e.Plain == plain) return;
        e.Stretch = stretch;
        e.Plain = plain;
        Compute(e);
        // A shorter period takes effect at once; a longer one from the next boundary after the current due time.
        var due = plain ? now + e.Period : TickerMath.NextBoundary(now, e.Period);
        if (due < e.Due || plain) e.Due = due;
        else e.Due = TickerMath.NextBoundary(e.Due - TimeSpan.FromTicks(1), e.Period);
    }

    static void Compute(Entry e)
    {
        var basePeriod = e.Plain || !e.Snap ? e.Requested : TickerMath.Bucket(e.Requested);
        e.Period = TimeSpan.FromTicks(basePeriod.Ticks * e.Stretch);
        e.Tolerance = e.Plain ? TimeSpan.Zero : TickerMath.Tolerance(e.Kind, e.Period);
    }

    /// <summary>
    /// When the single timer should wake next: the earliest "due + tolerance" (the latest moment that still satisfies
    /// every entry), or null when there is nothing scheduled.
    /// </summary>
    public DateTime? NextWake()
    {
        DateTime? best = null;
        foreach (var e in _entries)
        {
            var latest = e.Due + e.Tolerance;
            if (best is null || latest < best) best = latest;
        }
        return best;
    }

    /// <summary>
    /// The entries to fire at <paramref name="now"/> (everything due by now), each rescheduled to its next boundary.
    /// A wall-clock jump backwards (or a far-future due time) re-aligns the entry instead of waiting it out.
    /// </summary>
    public List<Entry> TakeDue(DateTime now)
    {
        var fire = new List<Entry>();
        foreach (var e in _entries)
        {
            if (e.Due - now > e.Period + e.Period) { e.Due = e.Plain ? now + e.Period : TickerMath.NextBoundary(now, e.Period); continue; }
            if (e.Due > now) continue;
            fire.Add(e);
            var basis = e.Due > now ? e.Due : now;
            e.Due = e.Plain ? now + e.Period : TickerMath.NextBoundary(basis, e.Period);
        }
        return fire;
    }
}
