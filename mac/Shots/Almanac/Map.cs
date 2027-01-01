using System.Diagnostics;
using Arctolite;
using Arctolite.Checks;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Almanac;
using Avalonia.Headless;
using Avalonia.Input;

/// <summary>The star map: the numbers behind it, then turning, zooming, clicking, finding and the time.</summary>
static class MapChecks
{
    static AlmanacSettings S => AlmanacApp.Settings;
    static readonly GeoPoint Home = new(39.1031, -84.512);

    public static int Run(string[] args) => Drive.Run("almanac", args, Arctolite.Program.Window, async d =>
    {
        var w = (AlmanacWindow)d.W; Numbers(d);
        AlmanacApp.SetPlace("Cincinnati", Home.Latitude, Home.Longitude, "America/New_York"); w.Reload(); await d.Pump(300); await d.Click("Star Map", settle: 800); var m = w.Map!; d.Is(Ephemeris.SunAltitude(w.MapUtc, Home.Latitude, Home.Longitude) < -6, "opens on a dark sky"); await d.Pic("1-tonight");
        // A winter evening that is always the same.
        var winter = new DateTime(2027, 1, 15, 2, 0, 0, DateTimeKind.Utc); async Task At(DateTime t) { S.MapRed = false; Set(w, t); await d.Pump(150); } await At(winter); m.Look(160, 35, 90); await d.Pump(300); await d.Pic("2-orion"); d.Is(m.Spot("Betelgeuse") is not null && m.Spot("Sirius") is not null, "Orion and Sirius are there");
        var o = m.TranslatePoint(default, d.W)!.Value; Point On(string n) => m.Spot(n)!.Value + o; await d.ClickAt(On("Betelgeuse")); d.Is(m.Selected?.Name == "Betelgeuse" && d.Sees("star in Orion, the hunter"), "a click tells what it is", m.Selected?.Name); d.Is(d.Sees("light years away") && d.Sees("° up in the"), "how far and where"); await d.Pic("3-betelgeuse");
        // Dragging turns the sky with the pointer.
        var was = m.Spot("Betelgeuse")!.Value; var c = new Point(m.Bounds.Width / 2, m.Bounds.Height / 2) + o; await d.Drag(c, c + new Vector(120, 60)); var now = m.Spot("Betelgeuse")!.Value; d.Is(now.X - was.X is > 80 and < 170 && now.Y - was.Y is > 30 and < 90, "the sky follows a drag", $"{now - was}"); d.Is(m.Selected?.Name == "Betelgeuse", "a drag isn't a click");
        double f = m.Fov; await d.Scroll(m, 3); d.Is(m.Fov < f, "scrolling zooms in", m.Fov.ToString("0")); await d.Click("Zoom out"); await d.Click("Zoom out"); d.Is(m.Fov > f * 0.9, "the buttons zoom out"); for (int i = 0; i < 20; i++) m.Zoom(0.5); d.Is(m.Fov == StarMap.Widest, "not wider than the sky"); for (int i = 0; i < 30; i++) m.Zoom(2); d.Is(m.Fov == StarMap.Closest, "nor closer than it has stars"); m.Look(400, 120, 60); d.Is(m is { Az: 40, Alt: 90 }, "never over the top");
        m.Look(160, 35, 60); m.Focus(); await d.Key(Key.Left); d.Is(Math.Abs(m.Az - 160) > 3, "arrows turn it", m.Az.ToString("0")); await d.Key(Key.OemPlus); d.Is(m.Fov < 60, "plus zooms"); await d.Key(Key.Escape); d.Is(m.Selected is null && !d.Sees("light years away"), "Escape closes the card");
        await d.Click("Whole sky"); await d.Pump(300); await d.Pic("4-whole-sky"); d.Is(m.Alt == 90 && m.Spot("Capella") is not null, "the whole sky");
        // Finding.
        foreach (var (q, n) in new[] { ("lion", "Leo"), ("orion", "Orion"), ("m31", "Andromeda Galaxy"), ("Alpha Tau", "Aldebaran"), ("bootes", "Boötes"), ("satur", "Saturn"), ("pole", ""), ("veg", "Vega"), ("great dog", "Canis Major") }) d.Is((SkyThing.Find(q).FirstOrDefault()?.Name ?? "") == n, "find “" + q + "”", SkyThing.Find(q).FirstOrDefault()?.Name);
        await d.Click("Find in the sky"); await d.Pic("5-find"); var box = d.All<GlassTextBox>(x => x.IsEffectivelyVisible).Last().Box; box.Text = "zzz"; await d.Pump(150); d.Is(d.Sees("Nothing in the star map"), "an unknown name is told"); box.Text = "pleia"; await d.Pump(150); await d.Key(Key.Enter); await d.Pump(900); d.Is(m.Selected?.Name == "Pleiades" && d.Sees("Seven Sisters"), "Return takes the first"); d.Is(m.Spot("Pleiades") is { } pl && Math.Abs(pl.X - m.Bounds.Width / 2) < 30 && Math.Abs(pl.Y - m.Bounds.Height / 2) < 30, "and turns to it", m.Spot("Pleiades")?.ToString()); await d.Pic("6-pleiades");
        await d.Click("Find in the sky"); box = d.All<GlassTextBox>(x => x.IsEffectivelyVisible).Last().Box; box.Text = "vega"; await d.Pump(150); await d.Key(Key.Enter); await d.Pump(500); d.Is(d.Sees("Below the horizon") && d.Named("Show it when it’s up") is not null, "something below the horizon says so", ""); await d.Pic("7-below"); await d.Click("Show it when it’s up", settle: 900); d.Is(new SkyThing(SkyKind.Star, "Vega", StarSky.Stars.First(s => s.Name == "Vega")).Altitude(w.MapUtc, Home) > 0 && m.Spot("Vega") is not null, "and the map goes to when it's up");
        await d.Click("Find in the sky"); box = d.All<GlassTextBox>(x => x.IsEffectivelyVisible).Last().Box; box.Text = "southern cross"; await d.Pump(150); await d.Key(Key.Enter); await d.Pump(300); d.Is(d.Sees("Never rises here"), "the Southern Cross never rises in Ohio");
        // Time.
        await At(winter); var t0 = w.MapUtc; await d.Click("The next night"); d.Is(w.MapUtc == t0.AddDays(1), "the next night"); await d.Click("The night before"); var sl = d.All<GlassSlider>(x => x.IsEffectivelyVisible).First(); var sp = sl.TranslatePoint(new Point(sl.Bounds.Width * 0.25, sl.Bounds.Height / 2), d.W)!.Value; await d.ClickAt(sp); d.Is(LocalDay.ToLocal(w.MapUtc, PlaceList.Zone("America/New_York")!).TimeOfDay.TotalHours is > 17 and < 19, "the slider runs noon to noon", LocalDay.ToLocal(w.MapUtc, PlaceList.Zone("America/New_York")!).ToString());
        await d.ClickAt(sl.TranslatePoint(new Point(14, sl.Bounds.Height / 2), d.W)!.Value); d.Is(d.Sees("The Sun is up then"), "by day it says so"); m.Look(190, 30, 110); await d.Pump(200); await d.Pic("8-day"); await d.Click("Now"); d.Is((DateTime.UtcNow - w.MapUtc).Duration() < TimeSpan.FromSeconds(20), "now"); await d.Click("Tonight"); d.Is(Ephemeris.SunAltitude(w.MapUtc, Home.Latitude, Home.Longitude) < -12, "tonight is dark"); await d.Click("Choose the day and time"); await d.Pump(300); d.Is(d.Sees("Which day?"), "a day can be picked"); await d.Key(Key.Escape);
        // What is shown, and the red light.
        await At(winter); m.Look(160, 35, 90); await d.Click("Show or hide"); await d.Pic("9-layers"); await d.Click("Names"); d.Is(!S.MapNames, "names off"); await d.Click("Show or hide"); await d.Click("Names"); await d.Click("Show or hide"); await d.Click("Ground"); m.Look(160, 0, 110); await d.Pump(200); await d.Pic("10-no-ground"); await d.Click("Show or hide"); await d.Click("Ground"); await d.Click("Show or hide"); await d.Click("Height lines"); m.Look(160, 40, 110); await d.Pump(150); await d.Pic("11-grid"); S.MapGrid = false;
        await d.Click("Red night light"); await d.Pump(300); await d.Pic("12-red"); d.Is(S.MapRed && !w.P.IsLight, "red light, in a dark window"); await d.Click("Today", settle: 400); d.Is(w.P.Chosen == S.Look, "the other pages keep their look"); await d.Click("Star Map", settle: 400); await d.Click("Red night light off"); m = w.Map!; d.Is(m.Az == 160, "the view stays");
        // From an event to the sky.
        await d.Click("Sky"); await d.Until(() => d.Sees("COMING UP"), 20000); await d.Click("Planets"); await d.Pump(300); var place = AlmanacApp.Place()!; var ev = Moments.Between(place, DateTime.UtcNow, DateTime.UtcNow.AddYears(1)).First(x => x is { Kind: MomentKind.Planet, Here: true }); var name = d.All<GlassButton>(b => (AutomationProperties.GetName(b) ?? "").StartsWith(ev.Title + ", ")).Select(b => AutomationProperties.GetName(b)!).First(); await d.Click(name); await d.Click("Show on the Star Map", settle: 1200); d.Is(w.Map!.Selected?.Name == ev.Look && w.Map.Spot(ev.Look!) is not null, "an event shows in the map", ev.Title); await d.Pic("13-event"); d.Is(Moments.Between(place, DateTime.UtcNow, DateTime.UtcNow.AddYears(1)).All(x => x.Look is null || SkyThing.Named(x.Look) is not null), "every event has its place in the map");
        // The south, a small window, other looks, and how long a picture takes.
        AlmanacApp.SetPlace("Sydney", -33.87, 151.21, "Australia/Sydney"); w.Reload(); await At(new DateTime(2027, 5, 15, 11, 0, 0, DateTimeKind.Utc)); w.Map!.Selected = null; w.Map.Look(180, 45, 100); await d.Pump(300); d.Is(w.Map.Spot("Acrux") is not null && w.Map.Spot("Polaris") is null, "the south has its own sky"); await d.Pic("14-sydney");
        AlmanacApp.SetPlace("Cincinnati", Home.Latitude, Home.Longitude, "America/New_York"); w.Reload(); await At(winter); m = w.Map!; m.Look(180, 60, 150); var sw = Stopwatch.StartNew(); for (int i = 0; i < 20; i++) { m.Look(180 + i, 60); d.W.CaptureRenderedFrame()?.Dispose(); } double ms = sw.ElapsedMilliseconds / 20.0; d.Is(ms < 60, "a turn is quick", ms.ToString("0.0") + " ms a picture"); int drawn = 0; await d.Pump(300); m.Looked += () => drawn++; await d.Pump(1500); d.Is(drawn == 0, "a still sky does nothing");
        w.SetLook(AppLook.Light); await d.Pump(300); await d.Pic("15-light"); w.SetLook(AppLook.Oled); await d.Pump(300); await d.ClickAt((w.Map!.Spot("Sirius") ?? default) + o); d.W.Width = 440; d.W.Height = 640; await d.Pump(600); await d.Pic("16-small"); d.Is(d.Small() == "", "nothing too small to hit", d.Small());
    });

    static void Set(AlmanacWindow w, DateTime t) => w.MapGo(t);

    static void Numbers(Drive d)
    {
        d.Is(StarSky.Stars.Count is > 3000 and < 3300 && StarSky.Figures.Count == 88, "3,100 stars and 88 constellations", StarSky.Stars.Count.ToString()); d.Is(StarSky.Figures.Count(f => f.Lines.Count > 0) >= 86, "with figures");
        // No figure jumps across the sky (a wrong star would).
        var wide = StarSky.Figures.SelectMany(f => f.Lines.SelectMany(l => l.Skip(1).Select((b, i) => (f.Name, a: StarSky.Stars[l[i]], b: StarSky.Stars[b], k: AstroMath.Separation(StarSky.Stars[l[i]].Ra, StarSky.Stars[l[i]].Dec, StarSky.Stars[b].Ra, StarSky.Stars[b].Dec))))).Where(x => x.k > 27).ToList(); d.Is(wide.Count == 0, "no line longer than 27°", string.Join("; ", wide.Select(x => $"{x.Name} {x.a.Label}–{x.b.Label} {x.k:0}")));
        // Against the book: the same star through Core's formula, and the pole where it must be.
        var t = new DateTime(2027, 1, 15, 2, 0, 0, DateTimeKind.Utc); double worst = 0; foreach (var s in StarSky.Stars.Take(300)) { var (r, q) = StarSky.ToDate(s.Ra, s.Dec, t); var (alt, az) = AstroMath.Horizontal(r, q, t, Home.Latitude, Home.Longitude); var (a2, z2) = StarSky.AltAz(StarSky.Turn(t, Home).Of2000(s.At)); worst = Math.Max(worst, AstroMath.Separation(az, alt, z2, a2)); } d.Is(worst < 0.01, "the map turns as the almanac computes", worst.ToString("0.0000") + "°");
        var pole = SkyThing.Named("Polaris")!.Altitude(t, Home); d.Is(Math.Abs(pole - Home.Latitude) < 0.9, "the Pole Star stands at the latitude", pole.ToString("0.00")); var (pr, pd) = StarSky.ToDate(41.054063, 49.227750, AstroMath.FromJd(2462088.69)); d.Is(Math.Abs(pr - 41.5472) < 0.01 && Math.Abs(pd - 49.3485) < 0.01, "precession as in Meeus (21.b, without the star's own motion)", $"{pr:0.0000} {pd:0.0000}");
        // Rise and set: twelve hours or so for a star on the equator, and the Sun as the almanac says.
        var mintaka = SkyThing.Named("Mintaka")!.RiseSet(t, Home); d.Is(mintaka is { Rise: { } ri, Set: { } se } && Math.Abs(((se - ri).TotalHours + 24) % 23.934 - 12.05) < 0.3, "a star on the equator is up for half a day", mintaka.ToString()); var sun = SkyThing.Named("Sun")!.RiseSet(t, Home).Rise; var day = SunTimes.Day(new DateOnly(2027, 1, 15), Home, PlaceList.Zone("America/New_York")!).Sunrise; d.Is(sun is { } x && day is { } y && (x - y).Duration() < TimeSpan.FromMinutes(1.5), "sunrise as on Today", $"{sun} {day}");
    }
}
