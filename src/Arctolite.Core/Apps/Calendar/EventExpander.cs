namespace Arctolite.Core.Apps.Calendar;

/// <summary>
/// Turns events (with their repeats, left-out dates and changed copies) into the occurrences that fall in a range,
/// in the viewer's time zone.
/// </summary>
public static class EventExpander
{
    /// <summary>Every occurrence overlapping [<paramref name="from"/>, <paramref name="to"/>) in <paramref name="viewer"/>'s time.</summary>
    public static List<Occurrence> Expand(IEnumerable<CalEvent> events, DateTime from, DateTime to, TimeZoneInfo? viewer = null)
    {
        viewer ??= TimeZoneInfo.Local;
        var result = new List<Occurrence>();
        var list = events as IList<CalEvent> ?? events.ToList();
        // Changed copies of single repeats, keyed by event.
        var overrides = new Dictionary<(string, string), List<CalEvent>>();
        foreach (var e in list)
            if (e.RecurrenceId is not null)
            {
                var key = (e.CalendarId, e.Uid);
                if (!overrides.TryGetValue(key, out var l)) overrides[key] = l = new List<CalEvent>();
                l.Add(e);
            }

        foreach (var e in list)
        {
            if (e.RecurrenceId is not null) continue;
            overrides.TryGetValue((e.CalendarId, e.Uid), out var changed);
            ExpandOne(e, changed, from, to, viewer, result);
        }
        // Changed copies whose master isn't here, or that moved into the range from outside it.
        foreach (var (key, l) in overrides)
            foreach (var o in l)
            {
                var occ = Single(o, o.Start, viewer, o.RecurrenceId!.Value);
                if (Overlaps(occ, from, to) && !result.Any(r => ReferenceEquals(r.Event, o))) result.Add(occ);
            }
        result.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.End.CompareTo(a.End));
        return result;
    }

    static bool Overlaps(Occurrence o, DateTime from, DateTime to) => o.Start < to && (o.End > from || o.End == o.Start && o.Start >= from);

    static Occurrence Single(CalEvent e, DateTime wallStart, TimeZoneInfo viewer, DateTime original)
    {
        if (e.AllDay) return new Occurrence(e, wallStart.Date, wallStart.Date + e.Duration, original);
        var tz = TimeZoneMap.Find(e.TimeZone);
        var s = TimeZoneMap.Convert(wallStart, tz, viewer);
        var end = TimeZoneMap.Convert(wallStart + e.Duration, tz, viewer);
        if (end < s) end = s;
        return new Occurrence(e, s, end, original);
    }

    static void ExpandOne(CalEvent e, List<CalEvent>? changed, DateTime from, DateTime to, TimeZoneInfo viewer, List<Occurrence> into)
    {
        if (!e.Repeats)
        {
            var one = Single(e, e.Start, viewer, e.Start);
            if (Overlaps(one, from, to)) into.Add(one);
            return;
        }
        var tz = e.AllDay ? null : TimeZoneMap.Find(e.TimeZone);
        // The range on the event's own clock, widened by its length and a day for time-zone differences.
        var wFrom = (e.AllDay ? from : TimeZoneMap.Convert(from, viewer, tz ?? viewer)) - e.Duration - TimeSpan.FromDays(1);
        var wTo = (e.AllDay ? to : TimeZoneMap.Convert(to, viewer, tz ?? viewer)) + TimeSpan.FromDays(1);
        var starts = new List<DateTime>();
        var rule = RecurrenceRule.Parse(e.RRule);
        if (rule is not null)
        {
            DateTime? untilWall = null;
            if (rule.Until is { } u)
                untilWall = rule.UntilIsDate ? u.Date.AddDays(1).AddTicks(-1)
                    : rule.UntilIsUtc && !e.AllDay ? TimeZoneMap.Convert(u, TimeZoneInfo.Utc, tz ?? viewer)
                    : u;
            foreach (var s in rule.Expand(e.Start, wTo, untilWall, wFrom))
                if (s + e.Duration >= wFrom) starts.Add(s);
        }
        else starts.Add(e.Start);
        foreach (var r in e.RDates) if (r >= wFrom && r <= wTo && !starts.Contains(r)) starts.Add(r);

        foreach (var s in starts)
        {
            if (e.ExDates.Any(x => e.AllDay ? x.Date == s.Date : Math.Abs((x - s).TotalSeconds) < 1)) continue;
            var replaced = changed?.FirstOrDefault(c => e.AllDay ? c.RecurrenceId!.Value.Date == s.Date : Math.Abs((c.RecurrenceId!.Value - s).TotalSeconds) < 1);
            var occ = replaced is not null ? Single(replaced, replaced.Start, viewer, s) : Single(e, s, viewer, s);
            if (Overlaps(occ, from, to)) into.Add(occ);
        }
    }

    /// <summary>The next occurrence of each event starting after <paramref name="after"/> (search, alerts), up to a year ahead.</summary>
    public static Occurrence? NextAfter(CalEvent e, IEnumerable<CalEvent> all, DateTime after, TimeZoneInfo? viewer = null)
    {
        var related = all.Where(x => x.Uid == e.Uid && x.CalendarId == e.CalendarId).ToList();
        return Expand(related, after, after.AddYears(1), viewer).FirstOrDefault(o => o.Start >= after);
    }
}
