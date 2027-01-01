using Arctolite.UI.Apps.Almanac;

namespace Arctolite;

static class Program
{
    static AlmanacWindow? _w;
    internal static Window Window() => _w = new AlmanacWindow(AlmanacApp.Settings.Tab);
    [STAThread]
    static int Main(string[] args)
    {
        if (Arctolite.Services.CheckFlag.Run(args, _ => SelfTest.Run()) is { } coded) return coded;
        MacApp.Settings = () => _w?.ShowSettings(); MacApp.Menus = m => _w?.Bar.Fill(m); Arctolite.Services.Notices.Start(); int code = MacApp.Run("almanac", args, Window); Arctolite.Services.Notices.Finish(); return code;
    }
}

/// <summary>The packaged (trimmed) program without a window: places, the star data, calendar files, settings and macOS' notification classes are there. Needs an empty folder.</summary>
static class SelfTest
{
    public static int Run()
    {
        AlmanacApp.SetPlace("Paris", 48.86, 2.35, "Europe/Paris"); AlmanacApp.Settings.Reminders.Add("x"); AlmanacApp.Save(); AlmanacApp.Forget(); bool kept = AlmanacApp.Settings is { Places: [{ Zone: "Europe/Paris" }], Reminders: ["x"] } && AlmanacApp.Place()!.Tz.BaseUtcOffset.TotalHours == 1;
        bool towns = PlaceList.All.Count > 500 && PlaceList.Search("Tokyo").Count > 0, stars = StarSky.Stars.Count > 3000 && StarSky.Figures.Count == 88; var l = Moments.Between(AlmanacApp.Place()!, DateTime.UtcNow, DateTime.UtcNow.AddYears(1)); bool ics = Arctolite.Core.Apps.Calendar.IcsParser.Parse(Moments.Ics(l, AlmanacApp.Place()!)).Events.Count == l.Count && l.Count > 30, notices = Arctolite.Services.Notices.Check();
        Console.WriteLine($"settings {kept}, towns {towns}, stars {stars}, calendar {ics}, notifications {notices}"); return kept && towns && stars && ics && notices ? 0 : 1;
    }
}
