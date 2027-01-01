using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>A calendar the Mac keeps, and its events.</summary>
public sealed record MacCalendar(string Id, string Name, string Color, List<CalEvent> Events, bool Writable = false, string Account = "");

/// <summary>
/// The calendars this Mac keeps, or a stand-in for them. May run off the UI thread; errors come as an
/// <see cref="IOException"/> with words for the person.
/// </summary>
public interface IMacEvents
{
    /// <summary>The calendars with their events in a range, repeats already worked out; null when they may not be read.</summary>
    Task<List<MacCalendar>?> Read(DateTime from, DateTime to, bool mayAsk);
    /// <summary>A new event; returns the Mac's id for it.</summary>
    string Add(CalEvent e, string calendarId);
    /// <summary>Changes only what differs between <paramref name="before"/> and <paramref name="after"/>.</summary>
    /// <param name="time">When the event that was opened starts (this Mac's clock).</param>
    void Change(string id, DateTime time, CalEvent before, CalEvent after, EditScope scope);
    void Delete(string id, DateTime time, EditScope scope);
    event Action? Changed;
}

/// <summary>
/// The real ones (iCloud, Google, Exchange… as set up in System Settings), through EventKit. Read only after the person
/// switched them on, macOS asks for permission then; changed only by what the person does to an event.
/// </summary>
public sealed partial class MacCalendars : IMacEvents
{
    /// <summary>For the checks: what "macOS" has, to look at only (null: permission refused).</summary>
    internal static Func<List<MacCalendar>?>? Pretend { get; set; }
    internal static IMacEvents? Stand { get; set; }
    static readonly MacCalendars Real = new();
    public static IMacEvents Now => Stand ?? Real;

    static nint Store => AppleTime.Store();
    static nint S(string s) => Mac.S(s);
    static readonly Lock Gate = new();
    public event Action? Changed { add => AppleTime.Changed += value; remove => AppleTime.Changed -= value; }

    /// <summary>"mac:id/ticks": the Mac's id, and when this one starts.</summary>
    public static string Uid(string id, DateTime start) => $"mac:{id}/{start.Ticks}";
    public static (string Id, DateTime Start)? Parts(string uid) => uid.StartsWith("mac:", StringComparison.Ordinal) && uid.LastIndexOf('/') is > 4 and var at && long.TryParse(uid[(at + 1)..], out var t) ? (uid[4..at], new DateTime(t)) : null;

    public async Task<List<MacCalendar>?> Read(DateTime from, DateTime to, bool mayAsk)
    {
        if (Pretend is { } p) return p();
        if (!await AppleTime.Allowed(AppleTime.Kind.Events, mayAsk)) return null;
        return await Task.Run(() => { lock (Gate) return Mac.Pool(() => Load(from, to)); });
    }

    static List<MacCalendar> Load(DateTime from, DateTime to)
    {
        var found = new Dictionary<string, MacCalendar>();
        foreach (var c in Mac.Each(Mac.Send(Store, S("calendarsForEntityType:"), 0)))
            if (AppleTime.Text(c, "calendarIdentifier") is { } id) found[id] = new MacCalendar(id, AppleTime.Text(c, "title") ?? "Calendar", AppleTime.ColorOf(c), [], AppleTime.Yes(c, "allowsContentModifications"), AppleTime.Text(Mac.Send(c, S("source")), "title") ?? "");
        var seen = new HashSet<string>();
        for (var at = from; at < to; at = at.AddYears(2)) // (macOS looks at four years at most in one go)
            foreach (var e in Mac.Each(Mac.Send(Store, S("eventsMatchingPredicate:"), Between(at, at.AddYears(2) < to ? at.AddYears(2) : to))))
                if (AppleTime.Text(Mac.Send(e, S("calendar")), "calendarIdentifier") is { } id && found.TryGetValue(id, out var cal) && From(e) is var ev && seen.Add(id + ev.Uid)) cal.Events.Add(ev);
        return found.Values.ToList();
    }
    static nint Between(DateTime from, DateTime to) => Mac.Send(Store, S("predicateForEventsWithStartDate:endDate:calendars:"), AppleTime.Date(from), AppleTime.Date(to), 0);

    static CalEvent From(nint e)
    {
        bool allDay = AppleTime.Yes(e, "isAllDay");
        DateTime start = AppleTime.Local(Mac.Send(e, S("startDate"))), end = AppleTime.Local(Mac.Send(e, S("endDate")));
        var c = new CalEvent
        {
            Uid = Uid(AppleTime.Text(e, "eventIdentifier") ?? "", start), Title = AppleTime.Text(e, "title") ?? "", Location = AppleTime.Text(e, "location"), Notes = AppleTime.Text(e, "notes"), Url = AppleTime.Url(e),
            AllDay = allDay, Start = allDay ? start.Date : start, End = allDay ? End(start, end) : end, Tentative = Mac.Send(e, S("status")) == 2, SeriesRule = AppleTime.RuleOf(e),
        };
        // An event in another time zone keeps its own clock.
        if (!allDay && AppleTime.Text(Mac.Send(e, S("timeZone")), "name") is { } zone && TimeZoneMap.Find(zone) is { } tz && tz.Id != TimeZoneInfo.Local.Id && tz.GetUtcOffset(start) != TimeZoneInfo.Local.GetUtcOffset(start))
        { c.TimeZone = TimeZoneMap.Key(tz); c.Start = TimeZoneMap.Convert(start, TimeZoneInfo.Local, tz); c.End = TimeZoneMap.Convert(end, TimeZoneInfo.Local, tz); }
        if (AppleTime.Yes(e, "hasAlarms")) foreach (var a in Mac.Each(Mac.Send(e, S("alarms")))) if (Relative(a)) { int m = (int)Math.Round(-Mac.SendGetD(a, S("relativeOffset")) / 60); if (!c.Alerts.Contains(m)) c.Alerts.Add(m); }
        if (AppleTime.Yes(e, "hasAttendees"))
        {
            c.Invitees = Mac.Each(Mac.Send(e, S("attendees"))).Select(Person).Where(p => p.Name.Length > 0).ToList();
            if (Mac.Send(e, S("organizer")) is var o and not 0) { var p = Person(o); c.Organizer = p.Name; c.OrganizerEmail = p.Email; }
        }
        return c;
    }
    static bool Relative(nint alarm) => Mac.Send(alarm, S("absoluteDate")) == 0 && Mac.Send(alarm, S("structuredLocation")) == 0;
    static Invitee Person(nint p)
    {
        var mail = AppleTime.Url(p) is { } u && u.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? Uri.UnescapeDataString(u[7..]) : null;
        return new Invitee { Name = AppleTime.Text(p, "name") ?? mail ?? "", Email = mail, Optional = Mac.Send(p, S("participantRole")) == 2, Status = (long)Mac.Send(p, S("participantStatus")) switch { 2 => "accepted", 3 => "declined", 4 => "tentative", _ => "" } };
    }

    /// <summary>EventKit's all-day events end in the last second of their last day; ours at the midnight after it.</summary>
    internal static DateTime End(DateTime start, DateTime end) => end <= start ? start.Date.AddDays(1) : end.TimeOfDay == TimeSpan.Zero ? end : end.Date.AddDays(1);

    // ───────── changing ─────────

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")] private static partial byte Send4(nint o, nint s, nint a, nint b, nint c, nint d);

    /// <summary>The one of a series that starts at a time; for a single event itself.</summary>
    static nint Find(string id, DateTime time, EditScope scope)
    {
        var first = Mac.Send(Store, S("eventWithIdentifier:"), Mac.Str(id));
        if (first == 0) throw new IOException("This event isn't in the Mac's calendars any more. It may have been changed or deleted elsewhere.");
        if (scope == EditScope.AllEvents) return first;
        foreach (var e in Mac.Each(Mac.Send(Store, S("eventsMatchingPredicate:"), Between(time.AddMinutes(-1), time.AddMinutes(1)))))
            if (AppleTime.Text(e, "eventIdentifier") == id && Math.Abs((AppleTime.Local(Mac.Send(e, S("startDate"))) - time).TotalSeconds) < 2) return e;
        throw new IOException("This event isn't at that time any more. It may have been changed elsewhere.");
    }
    /// <summary>A time of an event on this Mac's clock.</summary>
    internal static DateTime Here(CalEvent e, DateTime wall) => e.AllDay ? wall : TimeZoneMap.Convert(wall, TimeZoneMap.Find(e.TimeZone), TimeZoneInfo.Local);

    static unsafe void Commit(nint e, EditScope scope, string title)
    {
        nint err = 0; if (Send4(Store, S("saveEvent:span:commit:error:"), e, scope == EditScope.ThisEvent ? 0 : 1, 1, (nint)(&err)) != 0) return;
        var why = AppleTime.Error(err); Mac.Send(e, S("reset")); throw new IOException($"The calendar didn't take “{title}”: {why}");
    }
    static void SetTimes(nint e, DateTime start, DateTime end, bool allDay, string? zone)
    {
        Mac.Send(e, S("setAllDay:"), allDay ? 1 : 0);
        if (!allDay && zone is not null && TimeZoneMap.Find(zone) is { } tz && TimeZoneMap.IanaName(tz) is { } iana && Mac.Send(Mac.C("NSTimeZone"), S("timeZoneWithName:"), Mac.Str(iana)) is var z and not 0) Mac.Send(e, S("setTimeZone:"), z);
        Mac.Send(e, S("setStartDate:"), AppleTime.Date(start)); Mac.Send(e, S("setEndDate:"), AppleTime.Date(allDay ? end.AddSeconds(-1) : end));
    }
    static void SetAlerts(nint e, List<int> alerts)
    {
        foreach (var a in Mac.Each(Mac.Send(e, S("alarms"))).ToList()) if (Relative(a)) Mac.Send(e, S("removeAlarm:"), a);
        foreach (var m in alerts) Mac.Send(e, S("addAlarm:"), Mac.SendD(Mac.C("EKAlarm"), S("alarmWithRelativeOffset:"), -m * 60.0));
    }
    static nint CalendarOf(string id) { var c = Mac.Send(Store, S("calendarWithIdentifier:"), Mac.Str(id)); return c != 0 && AppleTime.Yes(c, "allowsContentModifications") ? c : throw new IOException("Events can't be added to that calendar."); }

    public string Add(CalEvent e, string calendarId) { lock (Gate) return Mac.Pool(() =>
    {
        if (Mac.Quiet) throw new IOException("Not in the checks."); var n = Mac.Send(Mac.C("EKEvent"), S("eventWithEventStore:"), Store); Mac.Send(n, S("setCalendar:"), CalendarOf(calendarId));
        AppleTime.SetText(n, "setTitle:", e.Title.Length > 0 ? e.Title : "New Event"); AppleTime.SetText(n, "setLocation:", e.Location); AppleTime.SetText(n, "setNotes:", e.Notes); AppleTime.SetUrl(n, e.Url);
        SetTimes(n, Here(e, e.Start), Here(e, e.End), e.AllDay, e.TimeZone); SetAlerts(n, e.Alerts); if (e.RRule is not null) AppleTime.SetRule(n, e.RRule); Commit(n, EditScope.FutureEvents, e.Title); return AppleTime.Text(n, "eventIdentifier") ?? "";
    }); }

    public void Change(string id, DateTime time, CalEvent before, CalEvent after, EditScope scope) { lock (Gate) Mac.Pool(() =>
    {
        if (Mac.Quiet) throw new IOException("Not in the checks."); var e = Find(id, time, scope);
        if (after.Title != before.Title) AppleTime.SetText(e, "setTitle:", after.Title); if (after.Location != before.Location) AppleTime.SetText(e, "setLocation:", after.Location); if (after.Notes != before.Notes) AppleTime.SetText(e, "setNotes:", after.Notes); if (after.Url != before.Url) AppleTime.SetUrl(e, after.Url);
        if (after.CalendarId != before.CalendarId) Mac.Send(e, S("setCalendar:"), CalendarOf(after.CalendarId["mac:".Length..]));
        DateTime was = Here(before, before.Start), start = Here(after, after.Start), end = Here(after, after.End);
        if (was != start || Here(before, before.End) != end || before.AllDay != after.AllDay || (before.TimeZone ?? "") != (after.TimeZone ?? ""))
        {
            // For all of a series the first one moves as far as this one did.
            var first = AppleTime.Local(Mac.Send(e, S("startDate"))); var to = scope != EditScope.AllEvents ? start : before.AllDay == after.AllDay ? first + (start - was) : first.Date + start.TimeOfDay;
            SetTimes(e, to, to + (end - start), after.AllDay, after.TimeZone);
        }
        if (!after.Alerts.Order().SequenceEqual(before.Alerts.Order())) SetAlerts(e, after.Alerts);
        if (scope != EditScope.ThisEvent && (after.RRule ?? "") != (before.RRule ?? "")) AppleTime.SetRule(e, after.RRule);
        Commit(e, scope, after.Title); return 0;
    }); }

    public unsafe void Delete(string id, DateTime time, EditScope scope) { lock (Gate) Mac.Pool(() =>
    {
        if (Mac.Quiet) throw new IOException("Not in the checks."); var e = Find(id, time, scope); nint err = 0;
        if (Send4(Store, S("removeEvent:span:commit:error:"), e, scope == EditScope.ThisEvent ? 0 : 1, 1, (nint)(&err)) == 0) throw new IOException("The calendar didn't delete it: " + AppleTime.Error(err)); return 0;
    }); }

    /// <summary>System Settings › Privacy › Calendars.</summary>
    public static void OpenSettings() => Mac.OpenUrl("x-apple.systempreferences:com.apple.preference.security?Privacy_Calendars");

    /// <summary>For the self-test: the names used above exist in this macOS. Opens no calendar and asks for nothing.</summary>
    public static bool Check() => AppleTime.Check(("EKEventStore", "predicateForEventsWithStartDate:endDate:calendars:"), ("EKEventStore", "eventsMatchingPredicate:"), ("EKEventStore", "eventWithIdentifier:"), ("EKEventStore", "calendarWithIdentifier:"), ("EKEventStore", "saveEvent:span:commit:error:"), ("EKEventStore", "removeEvent:span:commit:error:"),
        ("EKEvent", "+eventWithEventStore:"), ("EKEvent", "eventIdentifier"), ("EKEvent", "isAllDay"), ("EKEvent", "setAllDay:"), ("EKEvent", "startDate"), ("EKEvent", "setStartDate:"), ("EKEvent", "endDate"), ("EKEvent", "setEndDate:"), ("EKEvent", "status"), ("EKEvent", "organizer"), ("EKEvent", "location"), ("EKEvent", "setLocation:"), ("EKEvent", "URL"), ("EKEvent", "setURL:"), ("EKEvent", "timeZone"), ("EKEvent", "setTimeZone:"), ("EKEvent", "attendees"), ("EKEvent", "hasAttendees"), ("EKEvent", "alarms"), ("EKEvent", "hasAlarms"), ("EKEvent", "addAlarm:"), ("EKEvent", "removeAlarm:"), ("EKEvent", "setRecurrenceRules:"), ("EKEvent", "setCalendar:"), ("EKEvent", "reset"),
        ("EKParticipant", "name"), ("EKParticipant", "participantStatus"), ("EKParticipant", "participantRole"), ("EKParticipant", "URL"), ("EKAlarm", "+alarmWithRelativeOffset:"), ("EKAlarm", "relativeOffset"), ("EKAlarm", "absoluteDate"), ("EKAlarm", "structuredLocation"), ("EKCalendar", "source"), ("EKSource", "title"))
        & Parts(Uid("A/B:C", new DateTime(2027, 1, 2))) == ("A/B:C", new DateTime(2027, 1, 2));
}
