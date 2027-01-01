using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite;

static class Program
{
    internal static Window Window() => CalendarApp.Open();
    /// <summary>.ics files opened from Finder, one after the other.</summary>
    internal static async void Opened(IReadOnlyList<string> files) { foreach (var f in files) if (CalendarApp.Window is { } w) await w.ImportFile(f); }
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--self-test"]) return SelfTest.Run();
        MacApp.Settings = () => CalendarApp.Window?.ShowSettings(); MacApp.Menus = m => CalendarApp.Window?.Bar.Fill(m); MacApp.Reopened = () => { if (!Arctolite.UI.Linger.Hidden) CalendarApp.Window?.BringForward(); };
        Notices.Start(CalendarApp.AlertKind, CalendarApp.CallKind); int code = MacApp.Run("calendar", args, Window, Opened); Notices.Finish(); return code;
    }
}

/// <summary>The packaged (trimmed) program without a window: events survive saving and .ics, layers are computed, macOS' notification and calendar classes are there (nothing of the person's is opened). Needs ARCTOLITE_HOME.</summary>
static class SelfTest
{
    public static int Run()
    {
        if (Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is not { Length: > 0 }) { Console.WriteLine("Set ARCTOLITE_HOME to an empty folder first."); return 2; }
        Mac.Quiet = true; var home = CalendarApp.DefaultCalendar; CalendarApp.SaveEvent(new CalEvent { Title = "Test", CalendarId = home.Id, Start = DateTime.Today.AddDays(1).AddHours(9), End = DateTime.Today.AddDays(1).AddHours(10), RRule = "FREQ=WEEKLY", Alerts = [15], TimeZone = TimeZoneMap.Key(TimeZoneInfo.Local) }, null, EditScope.AllEvents); CalendarApp.Settings.Snoozes["x"] = new SnoozedAlert { At = DateTime.Now.AddHours(1), Title = "T" }; CalendarApp.SaveSettings();
        var ics = CalendarApp.Export([home]); CalendarApp.Forget(); bool files = CalendarApp.Data.Events is [{ Title: "Test", RRule: "FREQ=WEEKLY", Alerts: [15] }] && CalendarApp.Settings.Snoozes["x"].Title == "T", back = IcsParser.Parse(ics).Events is [{ Title: "Test" }];
        CalendarApp.Settings.HolidayCountry = "US"; var titles = CalendarApp.Occurrences(new DateTime(2027, 1, 1), new DateTime(2028, 1, 1), LayerDetail.Month).Select(o => o.Event.Title).ToList(); bool year = titles.Count(t => t == "Test") >= 51 && titles.Contains("New Year's Day") && titles.Contains("Winter solstice") && titles.Any(t => t.Contains("eclipse")); var list = new ReminderList { Name = "L" }; Storage.Put(ReminderTicks.DataFile, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new RemindersData { Lists = { list }, Items = { new Reminder { Id = "r1", Title = "Milk", ListId = list.Id, Due = new DateTime(2027, 3, 3, 9, 0, 0) } } }, AppHost.Json)); CalendarApp.ReadTasks(true).Wait(); var task = CalendarApp.Occurrences(new DateTime(2027, 3, 3), new DateTime(2027, 3, 4), LayerDetail.Month).FirstOrDefault(o => o.Event.Title == "○ Milk"); bool tasks = task is not null; if (tasks) CalendarApp.Tick(CalendarApp.TaskOf(task!)!); tasks &= ReminderTicks.Waiting() is [{ Id: "r1", Done: true }]; var ask = CalendarApp.Data.Events[0]; ask.Invitees = [new Invitee { Name = "Kim", Email = "kim@example.com" }]; bool invite = File.ReadAllText(CalendarApp.WriteInvitation(ask)).Contains("METHOD:REQUEST"); CalendarApp.Settings.SideBar = false; CalendarApp.SaveSettings(); CalendarApp.Forget(); invite &= !CalendarApp.Settings.SideBar;
        Mac.Quiet = false; bool notices = Notices.Check(), kit = MacCalendars.Check(); Console.WriteLine($"files {files}, ics {back}, a year with its layers {year}, notifications {notices}, EventKit {kit}, reminders {tasks}, invitation {invite}"); return tasks && invite && files && back && year && notices && kit ? 0 : 1;
    }
}
