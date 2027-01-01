using Arctolite.Core.Apps.Reminders;
using Arctolite.Services;
using Arctolite.UI.Apps.Reminders;

namespace Arctolite;

static class Program
{
    internal static Window Window() => RemindersApp.Open();
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--self-test"]) return SelfTest.Run();
        MacApp.Settings = () => RemindersApp.Window?.ShowSettings(); MacApp.Menus = m => RemindersApp.Window?.Bar.Fill(m); MacApp.Reopened = () => RemindersApp.Window?.BringForward();
        Notices.Start(RemindersApp.Kind); int code = MacApp.Run("reminders", args, Window, files => { if (files.Count > 0) _ = RemindersApp.Window?.Import(files[0]); }); Notices.Finish(); return code;
    }
}

/// <summary>The packaged (trimmed) program without a window: reminders survive saving, backup and .ics; macOS' notification classes are there. Needs ARCTOLITE_HOME.</summary>
static class SelfTest
{
    public static int Run()
    {
        if (Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is not { Length: > 0 } home) { Console.WriteLine("Set ARCTOLITE_HOME to an empty folder first."); return 2; }
        var d = RemindersApp.Data; d.Items.Add(new Reminder { Title = "Test", ListId = d.Lists[0].Id, Due = DateTime.Today.AddDays(1), RRule = "FREQ=WEEKLY", FromDone = true, Priority = ReminderPriority.High, Flagged = true }); RemindersApp.Settings.Snoozes[d.Items[0].Id] = DateTime.Now.AddHours(1); Mac.Quiet = true; RemindersApp.Save();
        string ics = Path.Combine(home, "test.ics"), json = Path.Combine(home, "test.json"); RemindersApp.ExportIcs(ics); RemindersApp.ExportJson(json); RemindersApp.Forget(); bool files = RemindersApp.Data.Items is [{ Title: "Test", RRule: "FREQ=WEEKLY", FromDone: true, Priority: ReminderPriority.High }] && RemindersApp.Settings.Snoozes.Count == 1;
        ReminderTicks.Leave(RemindersApp.Data.Items[0].Id, true, RemindersApp.Data.Items[0].Due); RemindersApp.TakeTicks(); files &= RemindersApp.Data.Items.Any(r => r.Due == DateTime.Today.AddDays(7)) && ReminderTicks.Waiting().Count == 0; RemindersApp.Data.Items.Clear(); int a = RemindersApp.Import(ics, null); RemindersApp.Data.Items.Clear(); int b = RemindersApp.Import(json, null); Mac.Quiet = false; bool notices = Notices.Check(), apple = AppleReminders.Check(); Console.WriteLine($"files {files}, ics {a == 1}, backup {b == 1}, notifications {notices}, Apple Reminders {apple}"); return files && a == 1 && b == 1 && notices && apple ? 0 : 1;
    }
}
