using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.Checks;

/// <summary>A stand-in for the Mac's calendars that works the way EventKit does: ids of its own, repeats worked out, changes from one time on.</summary>
sealed class FakeMac : IMacEvents
{
    public bool? Leave; public int Asked, Writes, Deletes, Reads; public string? Refuse; int _n; public DateTime From, To;
    public readonly CalendarData Data = new() { Calendars = [new() { Id = "home", Name = "Family", Color = "#FF9500", Writable = true }, new() { Id = "office", Name = "Office", Color = "#5856D6", Writable = true }, new() { Id = "days", Name = "Birthdays", Color = "#8E8E93" }] };
    public CalEvent Of(string t) => Data.Events.First(e => e.Title == t);
    public CalEvent Put(string cal, string title, DateTime a, DateTime b, Action<CalEvent>? how = null) { var e = new CalEvent { Uid = "C:" + ++_n, CalendarId = cal, Title = title, Start = a, End = b }; how?.Invoke(e); Data.Events.Add(e); return e; }
    public Task<List<MacCalendar>?> Read(DateTime from, DateTime to, bool mayAsk)
    {
        if (Leave is null && mayAsk) { Asked++; Leave = true; } if (Leave != true) return Task.FromResult<List<MacCalendar>?>(null); Reads++; From = from; To = to; var all = EventExpander.Expand(Data.Events, from, to);
        return Task.FromResult<List<MacCalendar>?>(Data.Calendars.Select(c => new MacCalendar(c.Id, c.Name, c.Color, all.Where(o => o.Event.CalendarId == c.Id).Select(o => { var e = o.Event.Clone(); e.SeriesRule = Master(o.Event)?.RRule; e.RRule = null; e.RecurrenceId = null; e.ExDates.Clear(); e.Start = o.Start; e.End = o.End; e.TimeZone = null; e.Uid = MacCalendars.Uid(o.Event.Uid, o.Start); return e; }).ToList(), c.Writable, "iCloud")).ToList());
    }
    CalEvent? Master(CalEvent e) => Data.Events.FirstOrDefault(x => x.Uid == e.Uid && x.RecurrenceId is null);
    void Check() { if (Refuse is not null) throw new IOException(Refuse); Thread.Sleep(5); }
    public string Add(CalEvent e, string cal) { Check(); Writes++; var c = e.Clone(); c.Uid = "C:" + ++_n; c.CalendarId = cal; c.Start = MacCalendars.Here(e, e.Start); c.End = MacCalendars.Here(e, e.End); c.TimeZone = null; Data.Events.Add(c); Changed?.Invoke(); return c.Uid; }
    public void Change(string id, DateTime time, CalEvent before, CalEvent after, EditScope scope)
    {
        Check(); Writes++; var m = Data.Events.FirstOrDefault(e => e.Uid == id && e.RecurrenceId is null) ?? throw new IOException("This event isn't in the Mac's calendars any more."); var done = Data.Events.FirstOrDefault(e => e.Uid == id && e.RecurrenceId is not null && e.Start == time);
        var to = m; if (m.RRule is not null && scope == EditScope.ThisEvent) { if (done is null) { done = m.Clone(); done.RRule = null; done.RecurrenceId = time; done.Start = time; done.End = time + m.Duration; Data.Events.Add(done); } to = done; }
        else if (m.RRule is not null && scope == EditScope.FutureEvents && time > m.Start) { to = m.Clone(); to.Uid = "C:" + ++_n; to.Start = time; to.End = time + m.Duration; var r = RecurrenceRule.Parse(m.RRule)!; r.Until = time.AddSeconds(-1); m.RRule = r.ToString(); Data.Events.Add(to); }
        if (before.Title != after.Title) to.Title = after.Title; if (before.Location != after.Location) to.Location = after.Location; if (before.Notes != after.Notes) to.Notes = after.Notes; if (before.CalendarId != after.CalendarId) to.CalendarId = after.CalendarId[4..]; if (!before.Alerts.SequenceEqual(after.Alerts)) to.Alerts = [.. after.Alerts];
        var by = MacCalendars.Here(after, after.Start) - MacCalendars.Here(before, before.Start); to.Start += by; to.End = to.Start + after.Duration; to.AllDay = after.AllDay; if (scope != EditScope.ThisEvent && (before.RRule ?? "") != (after.RRule ?? "")) to.RRule = after.RRule; Changed?.Invoke();
    }
    public void Delete(string id, DateTime time, EditScope scope)
    {
        Check(); Deletes++; var m = Data.Events.FirstOrDefault(e => e.Uid == id && e.RecurrenceId is null) ?? throw new IOException("This event isn't in the Mac's calendars any more."); if (m.RRule is null || scope == EditScope.AllEvents) Data.Events.RemoveAll(e => e.Uid == id); else if (scope == EditScope.ThisEvent) m.ExDates.Add(time); else { var r = RecurrenceRule.Parse(m.RRule)!; r.Until = time.AddSeconds(-1); m.RRule = r.ToString(); } Changed?.Invoke();
    }
    public event Action? Changed;
    public void Tell() => Changed?.Invoke();
}

/// <summary>Reading and changing the Mac's own calendars. Only ever against the stand-in.</summary>
static class MacChecks
{
    public static int Run(string[] args) => Drive.Run("calendar", args, Arctolite.Program.Window, async d =>
    {
        CalendarData D() => CalendarApp.Data; CalendarSettings S() => CalendarApp.Settings; CalendarWindow Win() => (CalendarWindow)d.W; var tomorrow = DateTime.Today.AddDays(1); var mac = new FakeMac(); MacCalendars.Stand = mac; GlassButton Named(string n) => d.All<GlassButton>(b => AutomationProperties.GetName(b)?.StartsWith(n) == true).First();
        async Task Esc() { await d.Key(Key.Escape); await d.Pump(250); } async Task Open(string t) { var b = Named(t); b.BringIntoView(); await d.Pump(100); await d.Click(Named(t)); await d.Pump(150); }
        mac.Put("home", "School play", tomorrow.AddHours(18), tomorrow.AddHours(19), e => { e.Alerts = [30]; e.Invitees = [new() { Name = "Kim", Status = "tentative" }]; e.Organizer = "Ana"; }); mac.Put("office", "Standup", tomorrow.AddDays(-14).AddHours(9), tomorrow.AddDays(-14).AddHours(9.5), e => e.RRule = "FREQ=DAILY"); mac.Put("days", "Mo's birthday", tomorrow, tomorrow.AddDays(1), e => e.AllDay = true); mac.Put("home", "Old picnic", tomorrow.AddYears(-3), tomorrow.AddYears(-3).AddHours(2));
        d.Is(mac.Asked == 0, "nothing asked before it's switched on"); await d.Key(Key.L, RawInputModifiers.Meta); var sw = d.All<Arctolite.UI.ToggleSwitch>(x => AutomationProperties.GetName(x) == "The Mac's own calendars").First(); sw.BringIntoView(); await d.Pump(100); await d.Click(sw); await d.Pump(300); d.Is(mac.Asked == 1 && d.Sees("Family") && d.Sees("iCloud") && d.Sees("Birthdays"), "switched on: asked once, all listed with their account"); await d.Pic("1-calendars"); while (Win().InSheet) await Esc();
        await d.Key(Key.D); await d.Key(Key.T); await d.Key(Key.Right); d.Is(d.Sees("School play") && d.Sees("Standup") && mac.Writes + mac.Deletes == 0, "shown; nothing written by itself"); d.Is(Notices.Placed.Values.All(n => n.Title != "School play"), "its alert is left to the Mac");
        // Changing.
        await Open("School play"); await d.Pic("2-details"); d.Is(d.Sees("Invited by Ana") && d.Sees("maybe"), "who is invited, and what they said"); await d.Click("Edit"); await d.Pump(150); await d.Pic("3-edit"); d.Is(d.Sees("Family  (iCloud)") && !d.Sees("Attach a file") && !d.Sees("Travel time"), "what the Mac's calendars can't keep isn't offered"); await d.Type("School concert"); await d.Key(Key.Enter); await d.Pump(400); d.Is(mac.Of("School concert") is { Alerts: [30], Location: null } && mac.Writes == 1 && d.Sees("School concert"), "a new title goes to the Mac's calendar"); await d.Key(Key.Z, RawInputModifiers.Meta); await d.Pump(300); d.Is(mac.Data.Events.Any(e => e.Title == "School play"), "⌘Z takes it back there", d.Toast);
        mac.Of("School play").Title = "Spring play"; mac.Tell(); await d.Until(() => d.Sees("Spring play")); d.Is(true, "a change made elsewhere shows by itself");
        // A series: this one, those after it, all.
        await Open("Standup"); await d.Click("Edit"); await d.Pump(150); d.Is(d.Sees("Every Day"), "its repeat is known"); await d.Type("Standup A"); await d.Key(Key.Enter); await d.Pump(200); await d.Click("Save for this event only"); await d.Pump(400); d.Is(mac.Data.Events.Count(e => e.Title == "Standup A") == 1 && mac.Of("Standup A").RecurrenceId is not null && mac.Of("Standup").RRule == "FREQ=DAILY", "only this one"); await d.Key(Key.Right); await d.Pump(200); d.Is(!d.Sees("Standup A") && d.Sees("Standup"), "not the next day's");
        await Open("Standup"); await d.Click("Edit"); await d.Pump(150); await d.Type("Standup B"); await d.Key(Key.Enter); await d.Pump(200); await d.Click("Save for all future events"); await d.Pump(400); d.Is(mac.Of("Standup B") is { RRule: "FREQ=DAILY" } b && b.Start == tomorrow.AddDays(1).AddHours(9) && mac.Of("Standup").RRule!.Contains("UNTIL"), "this one and those after it"); await d.Key(Key.Right); await d.Pump(200);
        await Open("Standup B"); await d.Click("Delete"); await d.Pump(200); await d.Click("Delete this event only"); await d.Pump(400); d.Is(mac.Deletes == 1 && mac.Of("Standup B").ExDates.Count == 1 && !d.Sees("Standup B"), "one deleted"); await d.Click("Undo"); await d.Pump(400); d.Is(d.Sees("Standup B"), "and back");
        // The whole series deleted and back.
        await d.Key(Key.Right); await d.Pump(200); await Open("Standup B"); await d.Click("Delete"); await d.Pump(200); await d.Pic("4-delete-scope"); await d.Click("Delete all events"); await d.Pump(400); d.Is(mac.Data.Events.All(e => e.Title != "Standup B" || e.RRule is null), "all of them deleted, only when chosen"); await d.Key(Key.Z, RawInputModifiers.Meta); await d.Pump(400); d.Is(mac.Data.Events.Any(e => e.Title == "Standup B" && e.RRule == "FREQ=DAILY" && e.Start == tomorrow.AddDays(1).AddHours(9)), "⌘Z brings the series back from its start");
        // New ones, chosen calendar, moving between homes.
        await d.Key(Key.T); await d.Key(Key.Right); await d.Key(Key.N, RawInputModifiers.Meta); await d.Type("Swim tomorrow 7-8am /Family"); await d.Pic("5-typed"); await d.Key(Key.Enter); await d.Pump(400); d.Is(mac.Of("Swim") is { CalendarId: "home" } s && s.Start == tomorrow.AddHours(7), "a new event in the calendar named"); S().DefaultCalendarId = "mac:office"; d.Is(CalendarApp.NewCalendar.Name == "Office", "one of the Mac's can be the default"); S().DefaultCalendarId = null;
        await Open("Swim"); await d.Click("Edit"); await d.Pump(150); await d.Reach("Calendar"); await d.Pic("6-choose-calendar"); await d.Click("Home"); await d.Pump(150); await d.Reach("Done"); await d.Pump(500); d.Is(mac.Data.Events.All(e => e.Title != "Swim") && D().Events.Count(e => e.Title == "Swim") == 1, "moved to an own calendar, once"); await d.Key(Key.Z, RawInputModifiers.Meta); await d.Pump(500); d.Is(mac.Data.Events.Count(e => e.Title == "Swim") == 1 && D().Events.All(e => e.Title != "Swim"), "and back, as one step");
        // Refused, gone, read-only.
        mac.Refuse = "The calendar didn't take it: it's offline."; await Open("Swim"); await d.Click("Delete"); await d.Pump(150); await d.Click(d.All<GlassButton>(x => x.Text == "Delete").Last()); await d.Pump(400); await d.Pic("7-refused"); d.Is(d.Sees("wasn't deleted") && d.Sees("offline") && mac.Data.Events.Any(e => e.Title == "Swim"), "says why when the Mac refuses"); await d.Click("OK"); mac.Refuse = null; await Open("Swim"); await d.Click("Edit"); await d.Pump(100); mac.Data.Events.RemoveAll(e => e.Title == "Swim"); await d.Type("Swim fast"); await d.Key(Key.Enter); await d.Pump(400); d.Is(d.Sees("any more") && mac.Data.Events.All(e => !e.Title.StartsWith("Swim")), "deleted elsewhere meanwhile: said so, not made again"); await d.Click("OK");
        await d.Pump(200); await Open("Mo's birthday"); d.Is(d.Sees("can only be read") && !d.All<GlassButton>().Any(x => x.Text == "Delete"), "a calendar that can't be changed"); await Esc(); int w = mac.Writes; await d.Key(Key.N, RawInputModifiers.Meta); await d.Type("Pills every 3 hours /Family"); await d.Key(Key.Enter); await d.Pump(400); d.Is(d.Sees("can't keep this kind of repeat") && mac.Writes == w, "a repeat they don't know is refused with a reason"); await d.Click("OK");
        // Alerts from here only when wanted; further back is read when shown.
        S().MacAlerts = true; CalendarApp.Save(); d.Is(Notices.Placed.Values.Any(n => n.Title == "Spring play" && n.At == tomorrow.AddHours(17.5)), "alerts from here when that's switched on"); int reads = mac.Reads; Win().OpenDay(tomorrow.AddYears(-3)); await d.Until(() => d.Sees("Old picnic")); d.Is(mac.Reads == reads + 1 && mac.From <= tomorrow.AddYears(-3), "years back are read when they're looked at", (mac.Reads - reads) + "");
        await CalendarApp.SetMacCalendars(false); await d.Pump(200); d.Is(D().Calendars.All(c => c.Kind != CalendarKind.Windows) && mac.Data.Events.Count >= 4, "switched off: gone here, all still there on the Mac"); mac.Leave = false; d.Is(!await CalendarApp.SetMacCalendars(true) && CalendarApp.MacStatus.Contains("System Settings"), "refused: says where to allow it");
    }, null, 1456, 800);
}
