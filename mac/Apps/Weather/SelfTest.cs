using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Weather;

namespace Arctolite;

/// <summary>The packaged (trimmed) program without a window: settings and caches survive, a sky and the Moon are drawn, macOS' location and notification classes are there (neither is used), the web library is in place. Needs ARCTOLITE_HOME.</summary>
static class SelfTest
{
    public static int Run()
    {
        if (Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is not { Length: > 0 }) { Console.WriteLine("Set ARCTOLITE_HOME to an empty folder first."); return 2; }
        var s = new WeatherSettings { Look = "Light", Wind = "kn", Pressure = "mmhg", LastPage = 1, LastCurrent = new WeatherLocation { Name = "A", Latitude = 1.5 } }; s.Locations.Add(new WeatherLocation { Name = "B", Longitude = 2.5 }); AppHost.Save(WeatherApp.Info, s);
        var b = AppHost.Load<WeatherSettings>(WeatherApp.Info); bool files = b is { Look: "Light", Wind: "kn", Pressure: "mmhg", LastPage: 1, LastCurrent.Latitude: 1.5 } && b.Locations is [{ Name: "B", Longitude: 2.5 }];
        var a = new AlertCache { Note = "n", Fetched = DateTimeOffset.UtcNow }; a.Alerts.Add(new WeatherAlert("x", "E", AlertSeverity.Severe, null, DateTimeOffset.UtcNow.AddHours(1), "H", "D", "I", "A", "S")); AppHost.Save(WeatherApp.Info, a, "a.json"); var c = AppHost.Load<AlertCache>(WeatherApp.Info, "a.json"); files &= c.Alerts is [{ Id: "x", Severity: AlertSeverity.Severe }] && c.Note == "n";
        AppHost.Save(WeatherApp.Info, new WeatherCache { ForecastJson = "{}", Fetched = DateTimeOffset.UtcNow }, "c.json"); files &= AppHost.Load<WeatherCache>(WeatherApp.Info, "c.json").ForecastJson == "{}"; AppHost.Save(WeatherApp.Info, new NotifiedAlerts { Ids = { "q" } }, "n.json"); files &= AppHost.Load<NotifiedAlerts>(WeatherApp.Info, "n.json").Ids is ["q"];
        using var e = new SkyEngine(() => { }); var spec = new SkySpec(WeatherCodes.Visual(63), DayPart.Night, -0.6); e.Run(new SkyRequest(spec, true, 1, 600, 400, 600, 400, 1, 0, 0, null)); using var shot = e.Take(); using var x = new SkiaSharp.SKBitmap(600, 400); using (var onto = new SkiaSharp.SKCanvas(x)) if (shot is not null) onto.DrawPicture(shot); bool sky = shot is not null && x.GetPixel(10, 10).Alpha == 255 && x.GetPixel(10, 10) != x.GetPixel(300, 390);
        var s2 = AppHost.Load<WeatherSettings>(WeatherApp.Info); s2.RainNotifications = s2.MenuBar = true; s2.MenuPlace = "b"; s2.NotifyPlaces = ["b"]; s2.Areas["b"] = ["Braga"]; s2.PickedAreas.Add("b"); AppHost.Save(WeatherApp.Info, s2); files &= AppHost.Load<WeatherSettings>(WeatherApp.Info) is { RainNotifications: true, MenuBar: true, MenuPlace: "b", NotifyPlaces: ["b"], PickedAreas: ["b"] } s3 && s3.Areas["b"] is ["Braga"];
        a.Elsewhere.Add(new() { Area = "X", Event = "Y", Severity = AlertSeverity.Severe }); a.Credit = "c"; AppHost.Save(WeatherApp.Info, a, "a.json"); files &= AppHost.Load<AlertCache>(WeatherApp.Info, "a.json") is { Credit: "c", Elsewhere: [{ Area: "X", Severity: AlertSeverity.Severe }] }; var until = DateTimeOffset.UtcNow; AppHost.Save(WeatherApp.Info, new NotifiedAlerts { Rain = { ["b"] = until } }, "n.json"); files &= AppHost.Load<NotifiedAlerts>(WeatherApp.Info, "n.json").Rain["b"] == until;
        AppHost.Save(WeatherApp.Info, new Normals { FromYear = 1991, High = [1, 2], Rain = [3] }, "u.json"); files &= AppHost.Load<Normals>(WeatherApp.Info, "u.json") is { FromYear: 1991, High: [1, 2], Rain: [3] };
        bool more = Extra.Read("{\"minutely_15\":{\"time\":[\"2026-01-01T10:15\"],\"precipitation\":[0.4]},\"hourly\":{\"time\":[\"2026-01-01T10:00\"],\"pressure_msl\":[1000]}}", null) is { Quarters: [{ Mm: 0.4 }] } x2 && x2.At("pressure_msl", new DateTime(2026, 1, 1, 10, 30, 0)) == 1000
            && EuropeAlerts.ParseMeteo("{\"warnings\":[{\"alert\":{\"identifier\":\"i\",\"info\":[{\"language\":\"en\",\"event\":\"wind\",\"severity\":\"Severe\",\"area\":[{\"areaDesc\":\"Braga\"}]}]}}]}", DateTimeOffset.UtcNow) is [{ Areas: ["Braga"], Alert.Event: "Wind" }] && new[] { "leaflet.js", "leaflet.css", "leaflet.txt" }.All(n => typeof(SelfTest).Assembly.GetManifestResourceInfo(n) is not null);
        bool where = Whereabouts.Check(), told = Notices.Check(), web = UI.WebPane.Available; Console.WriteLine($"files {files}, answers and map page {more}, sky {sky} ({e.LastMs:0} ms), location classes {where}, notifications {told}, web library {web}"); return files && more && sky && where && told && web ? 0 : 1;
    }
}
