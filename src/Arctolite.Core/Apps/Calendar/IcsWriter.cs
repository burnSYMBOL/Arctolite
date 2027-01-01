using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Calendar;

/// <summary>Writes events and to-dos as an iCalendar (.ics) file that Outlook, Google and Apple Calendar can import.</summary>
public static class IcsWriter
{
    public sealed class Writer
    {
        readonly StringBuilder _sb = new();
        public void Line(string name, string value)
        {
            var line = name + ":" + value;
            // Fold at 75 octets (counting UTF-8 bytes), continuing with a space.
            int bytes = 0;
            var cur = new StringBuilder();
            foreach (var ch in line)
            {
                int n = Encoding.UTF8.GetByteCount(ch.ToString());
                if (bytes + n > 74) { _sb.Append(cur).Append("\r\n "); cur.Clear(); bytes = 1; }
                cur.Append(ch);
                bytes += n;
            }
            _sb.Append(cur).Append("\r\n");
        }
        public void Text(string name, string? value) { if (!string.IsNullOrEmpty(value)) Line(name, Escape(value)); }
        public override string ToString() => _sb.ToString();
    }

    public static string Escape(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n");

    static string Stamp(DateTime utc) => utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
    static string Local(DateTime t) => t.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
    static string Date(DateTime t) => t.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    public static Writer Begin(string? name, string? color)
    {
        var w = new Writer();
        w.Line("BEGIN", "VCALENDAR");
        w.Line("VERSION", "2.0");
        w.Line("PRODID", "-//Arctolite//Arctolite Calendar//EN");
        w.Line("CALSCALE", "GREGORIAN");
        w.Text("X-WR-CALNAME", name);
        if (color is not null) w.Line("X-APPLE-CALENDAR-COLOR", color);
        return w;
    }

    public static string End(Writer w)
    {
        w.Line("END", "VCALENDAR");
        return w.ToString();
    }

    /// <summary>A whole calendar file.</summary>
    public static string Write(IEnumerable<CalEvent> events, string? name = null, string? color = null)
    {
        var w = Begin(name, color);
        foreach (var e in events) Event(w, e);
        return End(w);
    }

    /// <summary>
    /// One VEVENT. Times in a named zone are written with its IANA TZID (which every major calendar understands);
    /// other zones are written in UTC, floating times as they are.
    /// </summary>
    public static void Event(Writer w, CalEvent e)
    {
        w.Line("BEGIN", "VEVENT");
        w.Line("UID", e.Uid);
        w.Line("DTSTAMP", Stamp(e.ModifiedUtc == default ? DateTime.UtcNow : e.ModifiedUtc.ToUniversalTime()));
        var tz = TimeZoneMap.Find(e.TimeZone);
        string? iana = tz is null ? null : TimeZoneMap.IanaName(tz);
        string Time(DateTime wall) =>
            tz is null ? Local(wall) : iana == "UTC" ? Stamp(wall) : iana is null ? Stamp(TimeZoneMap.ToUtc(wall, tz)) : Local(wall);
        string Param() => tz is null || iana is null || iana == "UTC" ? "" : ";TZID=" + iana;
        if (e.AllDay)
        {
            w.Line("DTSTART;VALUE=DATE", Date(e.Start));
            w.Line("DTEND;VALUE=DATE", Date(e.End > e.Start ? e.End : e.Start.AddDays(1)));
        }
        else
        {
            w.Line("DTSTART" + Param(), Time(e.Start));
            w.Line("DTEND" + Param(), Time(e.End));
        }
        if (e.RecurrenceId is { } rid) w.Line(e.AllDay ? "RECURRENCE-ID;VALUE=DATE" : "RECURRENCE-ID" + Param(), e.AllDay ? Date(rid) : Time(rid));
        w.Text("SUMMARY", e.Title);
        w.Text("LOCATION", e.Location);
        w.Text("DESCRIPTION", e.Notes);
        if (!string.IsNullOrEmpty(e.Url)) w.Line("URL", e.Url);
        if (e.Tentative) w.Line("STATUS", "TENTATIVE");
        if (e.Travel is > 0 and var way) w.Line("X-APPLE-TRAVEL-DURATION;VALUE=DURATION", IcsDate.FormatDuration(TimeSpan.FromMinutes(way)));
        if (e.Sequence > 0) w.Line("SEQUENCE", e.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (e.OrganizerEmail is { Length: > 0 } boss) w.Line("ORGANIZER" + Name(e.Organizer), "mailto:" + boss);
        foreach (var i in e.Invitees ?? []) if (i.Email is { Length: > 0 } to)
            w.Line("ATTENDEE" + Name(i.Name) + (i.Optional ? ";ROLE=OPT-PARTICIPANT" : "") + ";PARTSTAT=" + (i.Status switch { "accepted" => "ACCEPTED", "declined" => "DECLINED", "tentative" => "TENTATIVE", _ => "NEEDS-ACTION" }), "mailto:" + to);
        if (!string.IsNullOrEmpty(e.RRule) && RecurrenceRule.Parse(e.RRule) is { } rule) w.Line("RRULE", rule.ToString());
        foreach (var x in e.ExDates) w.Line(e.AllDay ? "EXDATE;VALUE=DATE" : "EXDATE" + Param(), e.AllDay ? Date(x) : Time(x));
        foreach (var r in e.RDates) w.Line(e.AllDay ? "RDATE;VALUE=DATE" : "RDATE" + Param(), e.AllDay ? Date(r) : Time(r));
        foreach (int m in e.Alerts)
        {
            w.Line("BEGIN", "VALARM");
            w.Line("ACTION", "DISPLAY");
            w.Text("DESCRIPTION", e.Title.Length > 0 ? e.Title : "Event");
            w.Line("TRIGGER", IcsDate.FormatDuration(TimeSpan.FromMinutes(-m)));
            w.Line("END", "VALARM");
        }
        w.Line("END", "VEVENT");
    }

    static string Name(string? n) => string.IsNullOrWhiteSpace(n) ? "" : ";CN=\"" + string.Concat(n.Where(c => c != '"' && !char.IsControl(c))) + "\"";

    /// <summary>The answer to an invitation, as calendars expect it by mail (iTIP REPLY): who answers, and yes, no or maybe.</summary>
    public static string Reply(CalEvent e, string email, string? name, string status)
    {
        var w = Begin(null, null); w.Line("METHOD", "REPLY");
        var r = e.Clone(); r.Alerts.Clear(); r.Notes = null; r.ExDates.Clear(); r.RDates.Clear(); r.ModifiedUtc = DateTime.UtcNow; r.Invitees = [new Invitee { Email = email, Name = name ?? "", Status = status }];
        Event(w, r); return End(w);
    }

    /// <summary>
    /// An invitation, as calendars expect it by mail (iTIP REQUEST): who invites (null: filled in later, by the app that sends it)
    /// and who is asked. Nothing private goes along: no alerts, no travel time. One time is written in UTC; a series keeps its zone, with that zone's rules.
    /// </summary>
    public static string Request(CalEvent e, string? email, string? name, IEnumerable<Invitee> people)
    {
        var r = e.Clone(); r.Alerts.Clear(); r.Travel = null; r.Files = null; r.Color = null; r.ModifiedUtc = DateTime.UtcNow; r.OrganizerEmail = email; r.Organizer = name; r.Invitees = null;
        var tz = TimeZoneMap.Find(r.TimeZone) ?? TimeZoneInfo.Local; if (r.AllDay) r.TimeZone = null; else if (string.IsNullOrEmpty(r.RRule) && r.RecurrenceId is null) { r.Start = TimeZoneMap.ToUtc(r.Start, tz); r.End = TimeZoneMap.ToUtc(r.End, tz); r.TimeZone = "UTC"; } else r.TimeZone = TimeZoneMap.Key(tz);
        var one = new Writer(); Event(one, r); var body = one.ToString(); var asked = new Writer(); foreach (var i in people) if (i.Email is { Length: > 0 } to) asked.Line("ATTENDEE" + Name(i.Name) + ";ROLE=" + (i.Optional ? "OPT" : "REQ") + "-PARTICIPANT;PARTSTAT=NEEDS-ACTION;RSVP=TRUE", "mailto:" + to);
        var w = Begin(null, null); w.Line("METHOD", "REQUEST"); if (!r.AllDay && r.TimeZone != "UTC" && TimeZoneMap.IanaName(tz) is { } id && id != "UTC") Zone(w, tz, id, r.Start);
        int end = body.LastIndexOf("END:VEVENT", StringComparison.Ordinal); return w + body[..end] + asked + body[end..] + End(new Writer());
    }
    /// <summary>A zone's rules in the year of a date (RFC 5545 asks for them beside every TZID).</summary>
    static void Zone(Writer w, TimeZoneInfo tz, string id, DateTime about)
    {
        static string Off(TimeSpan o) => (o < TimeSpan.Zero ? "-" : "+") + o.ToString("hhmm", CultureInfo.InvariantCulture); w.Line("BEGIN", "VTIMEZONE"); w.Line("TZID", id);
        int year = Math.Clamp(about.Year, 1970, 2100); var t = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc); var had = tz.GetUtcOffset(t); var changes = new List<(DateTime At, TimeSpan From, TimeSpan To, bool Summer)>();
        for (; t.Year == year; t = t.AddMinutes(30)) if (tz.GetUtcOffset(t) is var now && now != had) { changes.Add((DateTime.SpecifyKind(t + had, DateTimeKind.Unspecified), had, now, tz.IsDaylightSavingTime(t))); had = now; }
        void Part(bool summer, DateTime at, TimeSpan from, TimeSpan to, string? rule) { var what = summer ? "DAYLIGHT" : "STANDARD"; w.Line("BEGIN", what); w.Line("DTSTART", Local(at)); if (rule is not null) w.Line("RRULE", rule); w.Line("TZOFFSETFROM", Off(from)); w.Line("TZOFFSETTO", Off(to)); w.Line("END", what); }
        if (changes.Count != 2) Part(false, new DateTime(1970, 1, 1), tz.GetUtcOffset(about), tz.GetUtcOffset(about), null);
        else foreach (var c in changes) { int nth = c.At.Day + 7 > DateTime.DaysInMonth(c.At.Year, c.At.Month) ? -1 : (c.At.Day - 1) / 7 + 1; var day = c.At.DayOfWeek.ToString()[..2].ToUpperInvariant(); var first = new DateTime(1970, c.At.Month, 1); while (first.DayOfWeek != c.At.DayOfWeek) first = first.AddDays(1); if (nth > 0) first = first.AddDays(7 * (nth - 1)); else while (first.AddDays(7).Month == c.At.Month) first = first.AddDays(7); Part(c.Summer, first + c.At.TimeOfDay, c.From, c.To, $"FREQ=YEARLY;BYMONTH={c.At.Month};BYDAY={nth}{day}"); }
        w.Line("END", "VTIMEZONE");
    }

    /// <summary>One VTODO (Arctolite Reminders' export).</summary>
    public static void Todo(Writer w, IcsTodo t)
    {
        w.Line("BEGIN", "VTODO");
        w.Line("UID", t.Uid);
        w.Line("DTSTAMP", Stamp(DateTime.UtcNow));
        w.Text("SUMMARY", t.Title);
        w.Text("DESCRIPTION", t.Notes);
        if (!string.IsNullOrEmpty(t.Url)) w.Line("URL", t.Url);
        if (t.Due is { } due) w.Line(t.DueHasTime ? "DUE" : "DUE;VALUE=DATE", t.DueHasTime ? Stamp(TimeZoneMap.ToUtc(due, TimeZoneInfo.Local)) : Date(due));
        if (t.Priority > 0) w.Line("PRIORITY", t.Priority.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(t.RRule)) w.Line("RRULE", t.RRule);
        if (t.ParentUid is not null) w.Line("RELATED-TO;RELTYPE=PARENT", t.ParentUid);
        w.Text("CATEGORIES", t.Category);
        if (t.Flagged) w.Line("X-ARCTOLITE-FLAGGED", "TRUE");
        w.Line("STATUS", t.Completed ? "COMPLETED" : "NEEDS-ACTION");
        if (t.Completed) w.Line("COMPLETED", Stamp(t.CompletedUtc ?? DateTime.UtcNow));
        w.Line("END", "VTODO");
    }
}
