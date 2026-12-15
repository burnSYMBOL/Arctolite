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
