using Arctolite;
using Arctolite.Checks;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Almanac;
using Avalonia.Input;

/// <summary>What came with 1.2 outside the map: places, coming up, reminders, calendar files.</summary>
static class Pages
{
    static AlmanacSettings S => AlmanacApp.Settings;
    static async Task Put(Drive d, string label, string text) { var b = d.All<GlassTextBox>(x => x.IsEffectivelyVisible).Last(); b.Box.Text = text; await d.Pump(250); }

    public static async Task Run(Drive d)
    {
        var w = (AlmanacWindow)d.W; await d.Key(Key.Escape);
        // Any date.
        static string Title(Drive d) => AutomationProperties.GetName(d.All<GlassButton>(b => b.IsEffectivelyVisible && (AutomationProperties.GetName(b) ?? "").EndsWith(": go to a date")).First())!; async Task Typed(string t, bool enter = true) { var b = d.All<GlassTextBox>(x => x.IsEffectivelyVisible).Last(); b.Box.Focus(); b.Box.Text = t; await d.Pump(200); if (enter) { await d.Key(Key.Enter); await d.Pump(500); } }
        // The menu bar's entries do the same as the page's own buttons.
        { var alm = (AlmanacWindow)d.W; BarItem It(string t) => alm.Bar.Items.First(i => i.Text == t); It("Eclipses").Act!(); await d.Pump(300); d.Is(d.Sees("eclipse"), "the menu bar goes to a page"); It("Go to Date…").Act!(); await d.Pump(400); d.Is(d.Sees("Go to a date"), "and to a date from any page"); await d.Click("Cancel"); var was = Title(d); It("Forward").Act!(); await d.Pump(300); d.Is(Title(d) != was, "a day on", Title(d)); It("Today’s Date").Act!(); await d.Pump(300); d.Is(Title(d) == was, "and back to today"); }
        await d.Click("Today"); await d.Click(Title(d)); d.Is(d.Sees("Go to a date"), "the date on Today opens the calendar"); await Typed("20 July 1969", false); await d.Pic("09-go-to-date"); d.Is(d.Sees("press Return to go there"), "a typed date is read back"); await d.Key(Key.Enter); await d.Pump(600); d.Is(Title(d).Contains("1969") && Title(d).Contains("20") && d.Sees("Waxing crescent"), "20 July 1969: a waxing crescent", Title(d)); await d.Pic("09-1969");
        await d.Key(Key.G); await Typed("nonsense"); d.Is(d.Sees("doesn’t read as a date"), "what isn't a date is told"); await Typed("1 May 0900"); d.Is(d.Sees("Between the years"), "and one too far away"); await d.Click("Cancel"); await d.Click("Calendar"); await d.Click(Title(d)); await Typed("2 August 2027"); d.Is(Title(d).StartsWith("August 2027"), "the month on Calendar goes anywhere too", Title(d)); await d.Pic("09-month"); await d.Click("Today"); await d.Key(Key.T); await d.Pump(300); d.Is(Title(d).Contains(DateTime.Now.Year.ToString()), "T comes back to today", Title(d));
        // Places: words and numbers.
        foreach (var (text, la, lo) in new[] { ("39.10, -84.51", 39.10, -84.51), ("39°6′N 84°31′W", 39.1, -84.5167), ("S 33.9 E 151.2", -33.9, 151.2), ("48,86; 2,35", 48.86, 2.35), ("-33.87 151.21", -33.87, 151.21), ("51 30 N, 0 7 W", 999, 0), ("40°42'46\"N, 74°0'22\"W", 40.7128, -74.0061), ("-0.5, -78", -0.5, -78) })
        { var p = PlaceList.Parse(text); d.Is(la == 999 ? true : p is { } q && Math.Abs(q.Latitude - la) < 0.001 && Math.Abs(q.Longitude - lo) < 0.001, "coordinates: " + text, p?.ToString()); }
        foreach (var bad in new[] { "Paris", "91, 10", "10, 181", "12", "", "1 2 3 4 5", "40°72'N 3°E", "10.5,", "drop 1, 2" }) d.Is(PlaceList.Parse(bad) is null, "not coordinates: “" + bad + "”", PlaceList.Parse(bad)?.ToString());
        d.Is(PlaceList.All.Count > 500, "a built-in list of places", PlaceList.All.Count.ToString()); d.Is(PlaceList.Search("sao pa").FirstOrDefault()?.Name is { } sp && sp.StartsWith("S"), "accents don't matter", PlaceList.Search("sao pa").FirstOrDefault()?.Name);
        d.Is(PlaceList.Search("Paris, France").FirstOrDefault() is { Zone: "Europe/Paris" }, "a town with its country"); d.Is(PlaceList.All.All(p => Math.Abs(p.Lat) <= 90 && Math.Abs(p.Lon) <= 180 && (p.Zone is null || PlaceList.Zone(p.Zone) is not null)), "every place has a clock", string.Join(", ", PlaceList.All.Where(p => p.Zone is not null && PlaceList.Zone(p.Zone) is null).Select(p => p.Zone).Take(5)));

        // A place from before there was a list stays, and another one comes beside it.
        S.Places.Clear(); S.Zone = null; await d.Click("Today"); await d.Click("Place"); d.Is(d.Named("Cincinnati") is not null && S.Places.Count == 1, "the place chosen before 1.2 is in the list"); await d.Pic("10-place-menu"); await d.Click("Add a place…"); await d.Pump(300);
        await Put(d, "", "tokyo"); d.Is(d.Sees("Tokyo"), "found without the internet"); d.Is(d.Named("Search the internet") is not null, "the internet only on a click"); await d.Pic("11-add-place");
        await d.Click("Tokyo, Japan", settle: 1500); d.Is(S is { PlaceName: "Tokyo", Zone: "Asia/Tokyo", Places.Count: 2 }, "chosen with its time zone", S.Zone); d.Is(d.Sees("times there"), "the bar says whose clock it is"); await d.Pic("12-tokyo", 1200);
        var noon = SunTimes.Day(DateOnly.FromDateTime(LocalDay.ToLocal(DateTime.UtcNow, PlaceList.Zone("Asia/Tokyo")!)), new GeoPoint(35.68, 139.69), PlaceList.Zone("Asia/Tokyo")!).SolarNoon!.Value; var there = LocalDay.ToLocal(noon, PlaceList.Zone("Asia/Tokyo")!); d.Is(there.Hour is 11 or 12 && d.Sees(Arctolite.UI.Apps.Calendar.TimeKit.Time(there)), "noon there is about twelve", there.ToString("HH:mm"));
        await d.Click("Place"); await d.Click("Add a place…"); await Put(d, "", "-54.8, -68.3"); await d.Pic("13-coordinates"); d.Is(d.Sees("54.80° S, 68.30° W"), "typed coordinates are read back"); d.Is(d.Sees("Ushuaia time"), "with the nearest town's clock"); await d.Click("Use this point", settle: 1200); d.Is(S is { Places.Count: 3, Zone: "America/Argentina/Ushuaia" } && S.PlaceName!.Contains("Ushuaia"), "kept", S.PlaceName + " " + S.Zone);
        await d.Click("Place"); await d.Click("Add a place…"); await Put(d, "", "95, 200"); d.Is(d.Sees("doesn’t look like coordinates"), "wrong coordinates are told kindly"); await Put(d, "", "qqzz"); d.Is(d.Sees("Not in the built-in list"), "nothing found is told");
        WeatherService.Pretend = u => Task.FromResult(u.Contains("open-meteo") ? "{\"results\":[{\"name\":\"Qqzz\",\"admin1\":\"Somewhere\",\"country\":\"Norway\",\"latitude\":69.6,\"longitude\":18.9,\"timezone\":\"Europe/Oslo\"}]}" : "[]"); await d.Click("Search the internet", settle: 600); d.Is(d.Sees("Qqzz, Somewhere, Norway"), "the internet search"); await d.Click("Qqzz, Somewhere, Norway", settle: 1200); d.Is(S.Zone == "Europe/Oslo", "brings the time zone", S.Zone); d.Is(!d.Sees("Couldn't compute"), "polar places work"); await d.Pic("14-polar", 800);
        await d.Click("Place"); await d.Click("Add a place…"); await Put(d, "", "qqzz"); WeatherService.Pretend = _ => Task.FromException<string>(new HttpRequestException("no route")); await d.Click("Search the internet", settle: 600); d.Is(d.Sees("Couldn’t search") && d.Sees("work without the internet"), "no internet is told"); await d.Key(Key.Escape); WeatherService.Pretend = null;
        await d.Click("Place"); await d.Click("Edit places…"); await d.Pump(300); await d.Pic("15-edit-places"); await d.Click("Remove Qqzz"); d.Is(S.Places.Count == 3 && S.PlaceName == "Cincinnati", "removing the chosen one goes to another", S.PlaceName); await d.Click("Done", settle: 800);
        foreach (var n in S.Places.Where(p => p.Name != "Cincinnati").ToList()) AlmanacApp.RemovePlace(n); AlmanacApp.SetPlace("Cincinnati", 39.1031, -84.512, "America/New_York"); w.Reload(); await d.Pump(600);

        // Coming up.
        await d.Click("Sky"); await d.Until(() => d.Sees("COMING UP"), 20000); await d.Pump(300); await d.Pic("20-coming-up"); d.Is(d.Sees("WHEN TO SEE THE PLANETS"), "when to see the planets"); d.Is(d.Sees("Show all"), "the year is folded");
        var place = AlmanacApp.Place()!; var now = DateTime.UtcNow; var year = Moments.Between(place, now, now.AddYears(1)); d.Is(Enum.GetValues<MomentKind>().All(k => year.Any(m => m.Kind == k)), "all five kinds in a year", string.Join(" ", year.GroupBy(m => m.Kind).Select(g => g.Key + "=" + g.Count())));
        d.Is(year.Select(m => m.Id).Distinct().Count() == year.Count, "no two with one name"); d.Is(year.Count(m => m.Kind == MomentKind.Moon) is 12 or 13, "a full moon a month"); var core = Planets.Events(now, now.AddYears(1)); d.Is(year.Count(m => m.Kind == MomentKind.Planet) == core.Count, "every planet event of the year", core.Count.ToString());
        await d.Click("Planets"); await d.Pump(300); d.Is(year.Where(m => m.Kind == MomentKind.Planet).Take(8).All(m => d.Sees(m.Title)), "the planets alone"); if (d.Named("Show all " + core.Count) is not null) { await d.Click("Show all " + core.Count); d.Is(d.Sees(year.Last(m => m.Kind == MomentKind.Planet).Title), "all of them"); } await d.Pic("21-planets");
        await d.Click("All"); var moon = year.First(m => m.Kind == MomentKind.Moon && Moments.TellUtc(m, place.Tz) > now.AddHours(1)); var row = d.All<GlassButton>(b => b.IsEffectivelyVisible && (AutomationProperties.GetName(b) ?? "").StartsWith(moon.Title + ", ")).FirstOrDefault(); if (row is null) { await d.Click("Full moons"); row = d.All<GlassButton>(b => b.IsEffectivelyVisible && (AutomationProperties.GetName(b) ?? "").StartsWith(moon.Title + ", ")).First(); } await d.Click(AutomationProperties.GetName(row)!); await d.Pic("22-moment"); d.Is(d.Sees("Exactly full at"), "what it is");
        await d.Click("Remind Me"); await d.Until(() => Notices.Placed.ContainsKey(moon.Id), 15000); d.Is(Notices.Placed.ContainsKey(moon.Id) && S.Reminders.Contains(moon.Id), "a reminder with macOS"); d.Is(d.Sees("You are told"), "and it says when"); await d.Pic("23-reminder-on"); var at = Notices.Placed[moon.Id].At; d.Is(TimeZoneInfo.ConvertTime(at, TimeZoneInfo.Local, place.Tz).TimeOfDay == TimeSpan.FromHours(18), "at six in the evening there", at.ToString());
        await d.Click("Reminder On"); await d.Until(() => !Notices.Placed.ContainsKey(moon.Id), 5000); d.Is(Notices.Placed.Count == 0, "and off again"); await d.Click("Remind Me");
        await d.Click("Add to Calendar", settle: 600); d.Is(d.Toast?.Contains("calendar app") == true, "handed to the calendar app", d.Toast); var one = IcsParser.Parse(File.ReadAllText(Moments.LastFile!)).Events; d.Is(one is [{ } ev] && ev.Title == moon.Title && !ev.AllDay, "one event in the file", one.Count.ToString());

        // Reminders by themselves, and a year of them.
        await d.Click("Almanac settings"); await d.Click("Reminders…"); await d.Click("Full moons"); await d.Click("Eclipses you can see"); await d.Click("Meteor showers"); await d.Click("Planets"); await d.Until(() => Notices.Placed.Count > 15, 15000); await d.Pic("24-reminders"); d.Is(Notices.Placed.Count is > 15 and <= Notices.Most, "the year's reminders wait with macOS", Notices.Placed.Count.ToString());
        d.Is(year.Where(m => m.Kind == MomentKind.Eclipse && !m.Here).All(m => !Notices.Placed.ContainsKey(m.Id)), "none for an eclipse that can't be seen"); var before = Notices.Placed.ToDictionary(); await d.Click("The day before"); await d.Until(() => Notices.Placed.GetValueOrDefault(moon.Id)?.At != before[moon.Id].At, 15000); d.Is((before[moon.Id].At - Notices.Placed[moon.Id].At).TotalHours is > 22 and < 26, "the day before");
        foreach (var e in Told(place, "2027-08-02", 48.86, 2.35)) d.Is(e.At.ToUniversalTime() < e.Start, "told before an eclipse begins, never after", e.ToString());
        Notices.TestLeave(NoticeLeave.Refused); await d.Click("Full moons"); d.Is(d.Sees("Notifications are off for Almanac"), "refused notifications are told"); await d.Click("Full moons"); Notices.TestLeave(NoticeLeave.Allowed); foreach (var n in new[] { "Full moons", "Eclipses you can see", "Meteor showers", "Planets" }) await d.Click(n); await d.Click("Done", settle: 600);
        await d.Click("Almanac settings"); await d.Click("Add a year to Calendar…"); await d.Pic("25-year"); await d.Click("Seasons"); await d.Click("Add to Calendar"); await d.Until(() => d.Toast?.Contains("events handed") == true, 15000); var many = IcsParser.Parse(File.ReadAllText(Moments.LastFile!)).Events; d.Is(many.Count == year.Count(m => m.Here && m.Kind != MomentKind.Season), "a year in one file", many.Count.ToString()); d.Is(many.Select(e => e.Uid).Distinct().Count() == many.Count, "each with its own name");
        var save = Path.Combine(d.Dir, "year.ics"); Pick.Answer = _ => save; await d.Click("Almanac settings"); await d.Click("Add a year to Calendar…"); await d.Click("Save a File…"); await d.Until(() => File.Exists(save), 15000); await d.Pump(200); d.Is(File.Exists(save) && d.Toast?.Contains("saved") == true, "or saved as a file", d.Toast);

        // Eclipses can be acted on.
        await d.Click("Eclipses"); await d.Until(() => d.Sees("greatest at"), 15000); var more = d.All<GlassButton>(b => (AutomationProperties.GetName(b) ?? "").StartsWith("More for ")).First(); await d.Click(AutomationProperties.GetName(more)!); await d.Until(() => d.Sees("Add to Calendar"), 8000); d.Is(d.Sees("Add to Calendar"), "an eclipse's reminder and calendar"); await d.Pic("26-eclipse"); await d.Click("Done");
        // A reminder that was clicked opens its event.
        Notices.Answered!(year.First(m => m.Kind == MomentKind.Moon).Id, ""); await d.Until(() => d.Sees("Exactly full at"), 15000); d.Is(d.Sees("Exactly full at"), "a clicked notification opens the event"); await d.Click("Done");
        await d.Click("Sky"); await d.Until(() => d.Sees("COMING UP"), 15000); d.Is(d.Small() == "", "nothing too small to hit", d.Small()); d.W.Width = 480; await d.Pump(900); await d.Pic("27-narrow"); d.W.Width = 1040; await d.Pump(300);
        // Saved and read again.
        AlmanacApp.Forget(); d.Is(AlmanacApp.Settings.RemindDayBefore && AlmanacApp.Settings.Places.Count == 1 && AlmanacApp.Settings.Reminders.Contains(moon.Id), "all kept on disk");
        File.WriteAllText(Path.Combine(AppHost.DataDir(AlmanacApp.Info), "settings.json"), "{\"PlaceName\":\"Old\",\"Latitude\":10,\"Longitude\":20,\"Tab\":1}"); AlmanacApp.Forget(); d.Is(AlmanacApp.Place() is { Name: "Old" } o && o.Tz.Equals(TimeZoneInfo.Local) && AlmanacApp.Kept().Count == 1, "settings from 1.1 are read");
    }

    static List<(DateTime At, DateTime Start, string Title)> Told(AlmanacPlace _, string day, double la, double lo)
    {
        var p = new AlmanacPlace("X", new GeoPoint(la, lo), "") { Tz = PlaceList.Zone("Europe/Paris")! }; var t = DateTime.Parse(day + "T00:00:00Z").ToUniversalTime(); return Moments.Between(p, t.AddDays(-1), t.AddDays(2)).Where(m => m.Kind == MomentKind.Eclipse).Select(m => (Moments.TellUtc(m, p.Tz), m.Utc, m.Title)).ToList();
    }
}
