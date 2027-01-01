using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Calendar;

/// <summary>A to-do (VTODO) read from an .ics file, with its due date already in local time.</summary>
public sealed class IcsTodo
{
    public string Uid { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Notes { get; set; }
    public string? Url { get; set; }
    public DateTime? Due { get; set; }
    public bool DueHasTime { get; set; }
    public bool Completed { get; set; }
    public DateTime? CompletedUtc { get; set; }
    /// <summary>iCalendar priority: 0 none, 1–4 high, 5 medium, 6–9 low.</summary>
    public int Priority { get; set; }
    public string? RRule { get; set; }
    public string? ParentUid { get; set; }
    public string? Category { get; set; }
    public bool Flagged { get; set; }
}

/// <summary>What an .ics file holds.</summary>
public sealed class IcsCalendar
{
    public string? Name { get; set; }
    public string? Color { get; set; }
    public List<CalEvent> Events { get; } = new();
    public List<IcsTodo> Todos { get; } = new();
    /// <summary>Lines that couldn't be understood (the rest of the file is still read).</summary>
    public int Skipped { get; set; }
    /// <summary>What the file is for: REQUEST (an invitation), CANCEL, REPLY… ("" when it doesn't say).</summary>
    public string Method { get; set; } = "";
}

/// <summary>
/// A forgiving iCalendar (RFC 5545) reader: unfolds lines, reads parameters and escapes, VEVENT / VTODO / VALARM /
/// VTIMEZONE, all-day and timed events, TZID (IANA, Windows, Outlook and custom VTIMEZONE definitions), DURATION,
/// RRULE, RDATE, EXDATE, RECURRENCE-ID (changed or cancelled repeats) and the calendar's name and colour.
/// </summary>
public static class IcsParser
{
    sealed class Prop
    {
        public string Name = "";
        public Dictionary<string, string> Params = new(StringComparer.OrdinalIgnoreCase);
        public string Value = "";
        public string? Param(string key) => Params.TryGetValue(key, out var v) ? v : null;
    }

    sealed class Comp
    {
        public string Name = "";
        public List<Prop> Props = new();
        public List<Comp> Children = new();
        public Prop? Get(string name) => Props.FirstOrDefault(p => p.Name == name);
        public IEnumerable<Prop> All(string name) => Props.Where(p => p.Name == name);
    }

    public static IcsCalendar Parse(string text, TimeZoneInfo? local = null)
    {
        local ??= TimeZoneInfo.Local;
        var cal = new IcsCalendar();
        var root = new Comp { Name = "ROOT" };
        var stack = new Stack<Comp>();
        stack.Push(root);
        foreach (var line in Unfold(text))
        {
            var p = ParseLine(line);
            if (p is null) { cal.Skipped++; continue; }
            if (p.Name == "BEGIN")
            {
                var c = new Comp { Name = p.Value.Trim().ToUpperInvariant() };
                stack.Peek().Children.Add(c);
                stack.Push(c);
            }
            else if (p.Name == "END")
            {
                var name = p.Value.Trim().ToUpperInvariant();
                // Tolerate missing ENDs: pop back to the matching component.
                if (stack.Any(c => c.Name == name)) while (stack.Count > 1 && stack.Pop().Name != name) { }
            }
            else stack.Peek().Props.Add(p);
        }

        foreach (var vcal in root.Children.Where(c => c.Name == "VCALENDAR").DefaultIfEmpty(root))
        {
            if (cal.Method.Length == 0) cal.Method = vcal.Get("METHOD")?.Value.Trim().ToUpperInvariant() ?? "";
            cal.Name ??= Text(vcal.Get("X-WR-CALNAME")?.Value ?? vcal.Get("NAME")?.Value);
            cal.Color ??= NormalizeColor(vcal.Get("X-APPLE-CALENDAR-COLOR")?.Value ?? vcal.Get("COLOR")?.Value);
            var zones = new Dictionary<string, TimeZoneInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var vtz in vcal.Children.Where(c => c.Name == "VTIMEZONE"))
            {
                var id = vtz.Get("TZID")?.Value?.Trim();
                if (string.IsNullOrEmpty(id)) continue;
                var tz = TimeZoneMap.Find(id) ?? TimeZoneMap.Find(vtz.Get("X-LIC-LOCATION")?.Value) ?? BuildZone(id, vtz);
                if (tz is not null) zones[id] = tz;
            }
            var defaultZone = TimeZoneMap.Find(vcal.Get("X-WR-TIMEZONE")?.Value);
            TimeZoneInfo? Zone(string? tzid) => tzid is null ? null : zones.TryGetValue(tzid.Trim(), out var z) ? z : TimeZoneMap.Find(tzid) ?? local;

            var events = new List<CalEvent>();
            var cancelled = new List<(string uid, DateTime when, TimeZoneInfo? tz)>();
            var ridZones = new Dictionary<CalEvent, TimeZoneInfo?>();
            foreach (var ve in vcal.Children.Where(c => c.Name == "VEVENT"))
            {
                try
                {
                    var ev = ReadEvent(ve, Zone, defaultZone, out var ridZone, out bool isCancelled);
                    if (ev is null) { cal.Skipped++; continue; }
                    if (isCancelled)
                    {
                        if (ev.RecurrenceId is { } rid) cancelled.Add((ev.Uid, rid, ridZone));
                        continue;
                    }
                    events.Add(ev);
                    // Remember the RECURRENCE-ID's zone (fixed up below once the master is known).
                    if (ev.RecurrenceId is not null) ridZones[ev] = ridZone;
                }
                catch { cal.Skipped++; }
            }
            // RECURRENCE-IDs are matched against the master's starts: put them on the master's clock.
            var masters = events.Where(e => e.RecurrenceId is null).GroupBy(e => e.Uid).ToDictionary(g => g.Key, g => g.First());
            foreach (var ev in events.Where(e => e.RecurrenceId is not null))
            {
                if (masters.TryGetValue(ev.Uid, out var m) && ridZones.TryGetValue(ev, out var rz))
                    ev.RecurrenceId = m.AllDay ? ev.RecurrenceId!.Value.Date : TimeZoneMap.Convert(ev.RecurrenceId!.Value, rz, TimeZoneMap.Find(m.TimeZone) ?? local);
            }
            foreach (var (uid, when, tz) in cancelled)
                if (masters.TryGetValue(uid, out var m))
                    m.ExDates.Add(m.AllDay ? when.Date : TimeZoneMap.Convert(when, tz, TimeZoneMap.Find(m.TimeZone) ?? local));
            cal.Events.AddRange(events);

            foreach (var vt in vcal.Children.Where(c => c.Name == "VTODO"))
            {
                try { if (ReadTodo(vt, Zone, defaultZone, local) is { } t) cal.Todos.Add(t); }
                catch { cal.Skipped++; }
            }
        }
        return cal;
    }

    static CalEvent? ReadEvent(Comp ve, Func<string?, TimeZoneInfo?> zone, TimeZoneInfo? defaultZone, out TimeZoneInfo? ridZone, out bool cancelled)
    {
        ridZone = null;
        cancelled = string.Equals(ve.Get("STATUS")?.Value?.Trim(), "CANCELLED", StringComparison.OrdinalIgnoreCase);
        var dtStart = ve.Get("DTSTART");
        if (dtStart is null || !ReadTime(dtStart, zone, defaultZone, out var start, out bool allDay, out var tz)) return null;
        var ev = new CalEvent
        {
            Uid = ve.Get("UID")?.Value?.Trim() is { Length: > 0 } uid ? uid : Guid.NewGuid().ToString("N"),
            Title = Text(ve.Get("SUMMARY")?.Value) ?? "",
            Location = Text(ve.Get("LOCATION")?.Value),
            Notes = Text(ve.Get("DESCRIPTION")?.Value),
            Url = ve.Get("URL")?.Value?.Trim(),
            AllDay = allDay,
            Start = start,
            TimeZone = tz is null ? null : TimeZoneMap.Key(tz),
            Color = NormalizeColor(ve.Get("COLOR")?.Value),
            Tentative = string.Equals(ve.Get("STATUS")?.Value?.Trim(), "TENTATIVE", StringComparison.OrdinalIgnoreCase),
        };
        if (string.IsNullOrWhiteSpace(ev.Url)) ev.Url = null;
        if (ve.Get("X-APPLE-TRAVEL-DURATION") is { } way && IcsDate.TryParseDuration(way.Value, out var trip) && trip.TotalMinutes is >= 1 and <= 2880) ev.Travel = (int)Math.Round(trip.TotalMinutes);
        if (int.TryParse(ve.Get("SEQUENCE")?.Value?.Trim(), out int seq) && seq > 0) ev.Sequence = seq;
        if (ve.Get("ORGANIZER") is { } org) { ev.OrganizerEmail = Address(org.Value); ev.Organizer = PersonName(org) ?? ev.OrganizerEmail; }
        foreach (var a in ve.All("ATTENDEE").Take(500))
        {
            var mail = Address(a.Value); var name = PersonName(a) ?? mail; if (name is null || a.Param("CUTYPE")?.ToUpperInvariant() is "ROOM" or "RESOURCE") continue;
            (ev.Invitees ??= new()).Add(new Invitee { Name = name, Email = mail, Optional = a.Param("ROLE")?.ToUpperInvariant() == "OPT-PARTICIPANT", Status = a.Param("PARTSTAT")?.ToUpperInvariant() switch { "ACCEPTED" => "accepted", "DECLINED" => "declined", "TENTATIVE" => "tentative", _ => "" } });
        }
        if (ve.Get("DTEND") is { } dtEnd && ReadTime(dtEnd, zone, defaultZone, out var end, out _, out var endTz))
            ev.End = allDay ? end.Date : TimeZoneMap.Convert(end, endTz, tz ?? endTz ?? TimeZoneInfo.Local);
        else if (ve.Get("DURATION") is { } dur && IcsDate.TryParseDuration(dur.Value, out var span))
            ev.End = start + span;
        else ev.End = allDay ? start.AddDays(1) : start;
        if (ev.End < ev.Start) ev.End = allDay ? ev.Start.AddDays(1) : ev.Start;
        if (allDay && ev.End == ev.Start) ev.End = ev.Start.AddDays(1);

        if (ve.Get("RRULE") is { } rr && RecurrenceRule.Parse(rr.Value) is not null) ev.RRule = rr.Value.Trim();
        foreach (var ex in ve.All("EXDATE")) ev.ExDates.AddRange(ReadTimes(ex, zone, defaultZone, tz, allDay));
        foreach (var rd in ve.All("RDATE")) if (rd.Param("VALUE")?.ToUpperInvariant() != "PERIOD") ev.RDates.AddRange(ReadTimes(rd, zone, defaultZone, tz, allDay));
        if (ve.Get("RECURRENCE-ID") is { } rid && ReadTime(rid, zone, defaultZone, out var ridTime, out _, out ridZone))
            ev.RecurrenceId = ridTime;

        foreach (var alarm in ve.Children.Where(c => c.Name == "VALARM"))
        {
            var trig = alarm.Get("TRIGGER");
            if (trig is null) continue;
            int? minutes = null;
            if (string.Equals(trig.Param("VALUE"), "DATE-TIME", StringComparison.OrdinalIgnoreCase) || trig.Value.Trim().Length >= 15 && !trig.Value.Contains('P'))
            {
                if (ReadTime(trig, zone, defaultZone, out var at, out _, out var atTz))
                    minutes = (int)Math.Round((TimeZoneMap.ToUtc(ev.Start, tz) - TimeZoneMap.ToUtc(at, atTz)).TotalMinutes);
            }
            else if (IcsDate.TryParseDuration(trig.Value, out var off))
            {
                if (string.Equals(trig.Param("RELATED"), "END", StringComparison.OrdinalIgnoreCase)) off += ev.Duration;
                minutes = (int)Math.Round(-off.TotalMinutes);
            }
            if (minutes is { } m && !ev.Alerts.Contains(m)) ev.Alerts.Add(m);
        }
        return ev;
    }

    /// <summary>"mailto:sam@example.com" as an address; null when it isn't one.</summary>
    static string? Address(string? v) { v = v?.Trim() ?? ""; if (v.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) v = v[7..]; return v.Contains('@') && !v.Contains(' ') ? v : null; }
    static string? PersonName(Prop p) => p.Param("CN")?.Trim().Trim('"') is { Length: > 0 } n ? n : null;

    static IcsTodo? ReadTodo(Comp vt, Func<string?, TimeZoneInfo?> zone, TimeZoneInfo? defaultZone, TimeZoneInfo local)
    {
        var t = new IcsTodo
        {
            Uid = vt.Get("UID")?.Value?.Trim() is { Length: > 0 } uid ? uid : Guid.NewGuid().ToString("N"),
            Title = Text(vt.Get("SUMMARY")?.Value) ?? "",
            Notes = Text(vt.Get("DESCRIPTION")?.Value),
            Url = vt.Get("URL")?.Value?.Trim(),
            ParentUid = vt.All("RELATED-TO").FirstOrDefault(p => p.Param("RELTYPE") is null || p.Param("RELTYPE")!.Equals("PARENT", StringComparison.OrdinalIgnoreCase))?.Value?.Trim(),
            Category = Text(vt.Get("CATEGORIES")?.Value)?.Split(',')[0].Trim(),
        };
        var status = vt.Get("STATUS")?.Value?.Trim().ToUpperInvariant();
        t.Completed = status == "COMPLETED" || vt.Get("COMPLETED") is not null;
        if (vt.Get("COMPLETED") is { } done && ReadTime(done, zone, defaultZone, out var doneAt, out _, out var doneTz)) t.CompletedUtc = TimeZoneMap.ToUtc(doneAt, doneTz);
        if (int.TryParse(vt.Get("PRIORITY")?.Value?.Trim(), out int pr)) t.Priority = Math.Clamp(pr, 0, 9);
        if (vt.Get("RRULE") is { } rr && RecurrenceRule.Parse(rr.Value) is not null) t.RRule = rr.Value.Trim();
        var dueProp = vt.Get("DUE") ?? vt.Get("DTSTART");
        if (dueProp is not null && ReadTime(dueProp, zone, defaultZone, out var due, out bool isDate, out var dueTz))
        {
            t.Due = isDate ? due.Date : TimeZoneMap.Convert(due, dueTz, local);
            t.DueHasTime = !isDate;
        }
        t.Flagged = vt.Props.Any(p => p.Name is "X-APPLE-FLAGGED" or "X-ARCTOLITE-FLAGGED" && p.Value.Trim() is "1" or "TRUE");
        if (string.IsNullOrWhiteSpace(t.Url)) t.Url = null;
        return string.IsNullOrWhiteSpace(t.Title) && t.Due is null ? null : t;
    }

    /// <summary>Reads a DATE or DATE-TIME property; <paramref name="tz"/> is the zone the time is in (null = floating).</summary>
    static bool ReadTime(Prop p, Func<string?, TimeZoneInfo?> zone, TimeZoneInfo? defaultZone, out DateTime value, out bool isDate, out TimeZoneInfo? tz)
    {
        tz = null;
        var raw = p.Value.Split(',')[0];
        if (!IcsDate.TryParse(raw, out value, out isDate, out bool utc)) return false;
        if (string.Equals(p.Param("VALUE"), "DATE", StringComparison.OrdinalIgnoreCase)) { isDate = true; value = value.Date; }
        if (isDate) return true;
        if (utc) tz = TimeZoneInfo.Utc;
        else if (p.Param("TZID") is { } tzid) tz = zone(tzid);
        else tz = defaultZone;
        value = DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
        return true;
    }

    /// <summary>A list property (EXDATE, RDATE) converted to the event's own clock.</summary>
    static IEnumerable<DateTime> ReadTimes(Prop p, Func<string?, TimeZoneInfo?> zone, TimeZoneInfo? defaultZone, TimeZoneInfo? eventTz, bool allDay)
    {
        foreach (var part in p.Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var one = new Prop { Name = p.Name, Params = p.Params, Value = part };
            if (!ReadTime(one, zone, defaultZone, out var t, out bool isDate, out var tz)) continue;
            if (allDay || isDate) yield return t.Date;
            else yield return TimeZoneMap.Convert(t, tz, eventTz ?? tz ?? TimeZoneInfo.Local);
        }
    }

    /// <summary>A custom time zone from a VTIMEZONE's STANDARD and DAYLIGHT rules (the newest of each).</summary>
    static TimeZoneInfo? BuildZone(string id, Comp vtz)
    {
        try
        {
            static (Comp c, DateTime start)? Latest(IEnumerable<Comp> list)
            {
                (Comp, DateTime)? best = null;
                foreach (var c in list)
                {
                    IcsDate.TryParse(c.Get("DTSTART")?.Value, out var s, out _, out _);
                    if (best is null || s >= best.Value.Item2) best = (c, s);
                }
                return best;
            }
            var std = Latest(vtz.Children.Where(c => c.Name == "STANDARD"));
            var dst = Latest(vtz.Children.Where(c => c.Name == "DAYLIGHT"));
            if (std is null && dst is null) return null;
            var stdOffset = Offset((std ?? dst)!.Value.c.Get("TZOFFSETTO")?.Value);
            if (stdOffset is null) return null;
            if (dst is null || std is null)
                return TimeZoneInfo.CreateCustomTimeZone(id, stdOffset.Value, id, id);
            var dstOffset = Offset(dst.Value.c.Get("TZOFFSETTO")?.Value) ?? stdOffset.Value;
            var toDst = Transition(dst.Value.c, dst.Value.start);
            var toStd = Transition(std.Value.c, std.Value.start);
            if (toDst is null || toStd is null || dstOffset == stdOffset) return TimeZoneInfo.CreateCustomTimeZone(id, stdOffset.Value, id, id);
            var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, dstOffset - stdOffset.Value, toDst.Value, toStd.Value);
            return TimeZoneInfo.CreateCustomTimeZone(id, stdOffset.Value, id, id, id + " (summer)", new[] { rule });
        }
        catch { return null; }
    }

    static TimeZoneInfo.TransitionTime? Transition(Comp c, DateTime start)
    {
        var time = new DateTime(1, 1, 1, start.Hour, start.Minute, 0);
        var rule = RecurrenceRule.Parse(c.Get("RRULE")?.Value);
        if (rule is null || rule.Freq != Frequency.Yearly)
            return start.Year > 1 ? TimeZoneInfo.TransitionTime.CreateFixedDateRule(time, start.Month, start.Day) : null;
        int month = rule.ByMonth.Count > 0 ? rule.ByMonth[0] : start.Month;
        if (rule.ByDay.Count > 0)
        {
            var (ord, day) = rule.ByDay[0];
            int week = ord switch { < 0 => 5, 0 => 1, > 5 => 5, _ => ord };
            // "Sunday on or after the 8th" (BYMONTHDAY=8..14 with BYDAY=SU) is the second Sunday.
            if (ord == 0 && rule.ByMonthDay.Count > 0) week = Math.Clamp((rule.ByMonthDay.Min() + 6) / 7, 1, 5);
            return TimeZoneInfo.TransitionTime.CreateFloatingDateRule(time, month, week, day);
        }
        int dayOfMonth = rule.ByMonthDay.Count > 0 ? rule.ByMonthDay[0] : start.Day;
        return TimeZoneInfo.TransitionTime.CreateFixedDateRule(time, month, Math.Clamp(dayOfMonth, 1, 28));
    }

    static TimeSpan? Offset(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        int sign = s[0] == '-' ? -1 : 1;
        var digits = s.TrimStart('+', '-');
        if (digits.Length < 4 || !int.TryParse(digits[..2], out int h) || !int.TryParse(digits[2..4], out int m)) return null;
        int sec = digits.Length >= 6 && int.TryParse(digits[4..6], out int ss) ? ss : 0;
        return TimeSpan.FromSeconds(sign * (h * 3600 + m * 60 + sec));
    }

    // ───────── lines ─────────

    static IEnumerable<string> Unfold(string text)
    {
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        var sb = new StringBuilder();
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t')) { sb.Append(raw, 1, raw.Length - 1); continue; }
            if (sb.Length > 0) yield return sb.ToString();
            sb.Clear();
            sb.Append(raw);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    static Prop? ParseLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var p = new Prop();
        int i = 0;
        while (i < line.Length && line[i] != ';' && line[i] != ':') i++;
        if (i >= line.Length) return null;
        p.Name = line[..i].Trim().ToUpperInvariant();
        // Apple's "item1.URL" grouping: keep the property name.
        if (p.Name.Contains('.')) p.Name = p.Name[(p.Name.LastIndexOf('.') + 1)..];
        while (i < line.Length && line[i] == ';')
        {
            i++;
            int eq = line.IndexOf('=', i);
            if (eq < 0) return null;
            var key = line[i..eq].Trim();
            i = eq + 1;
            var val = new StringBuilder();
            while (i < line.Length)
            {
                if (line[i] == '"')
                {
                    int close = line.IndexOf('"', i + 1);
                    if (close < 0) close = line.Length;
                    val.Append(line, i + 1, Math.Max(0, close - i - 1));
                    i = Math.Min(line.Length, close + 1);
                    continue;
                }
                if (line[i] is ';' or ':') break;
                val.Append(line[i]);
                i++;
            }
            p.Params[key] = val.ToString();
        }
        if (i >= line.Length || line[i] != ':') return null;
        p.Value = line[(i + 1)..];
        return p;
    }

    /// <summary>Undoes iCalendar text escapes (\n, \, \; \\).</summary>
    public static string? Text(string? s)
    {
        if (s is null) return null;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char n = s[++i];
                sb.Append(n is 'n' or 'N' ? '\n' : n);
            }
            else sb.Append(s[i]);
        }
        var r = sb.ToString().Trim();
        return r.Length == 0 ? null : r;
    }

    static string? NormalizeColor(string? c)
    {
        if (string.IsNullOrWhiteSpace(c)) return null;
        c = c.Trim();
        if (c.StartsWith('#') && (c.Length == 7 || c.Length == 9)) return c[..7].ToUpperInvariant();
        return CssColors.TryGetValue(c, out var hex) ? hex : null;
    }

    static readonly Dictionary<string, string> CssColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["red"] = "#FF3B30", ["orange"] = "#FF9500", ["yellow"] = "#FFCC00", ["green"] = "#34C759", ["blue"] = "#007AFF",
        ["purple"] = "#AF52DE", ["brown"] = "#A2845E", ["pink"] = "#FF2D55", ["teal"] = "#30B0C7", ["gray"] = "#8E8E93",
    };
}
