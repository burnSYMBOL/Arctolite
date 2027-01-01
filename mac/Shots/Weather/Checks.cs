using Avalonia.Headless;
using System.Diagnostics;
using Arctolite.Checks;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Calendar;
using Arctolite.UI.Apps.Weather;

if (args.Length < 2) return Drive.Parts(args, "weather", "a", "page", "watch", "map");
if (args[1] != "a") return MoreChecks.Run(args);
return Drive.Run("weather", args, Arctolite.Program.Window, async d =>
{
    WeatherWindow w = (WeatherWindow)d.W; int N(string part) => Fake.Asked.Count(u => u.Contains(part));
    ScrollViewer Page() => d.All<SwipeScroller>().First();
    async Task<string> Js(string js) { var t = w.Map!.Pane!.Run(js); await d.Until(() => t.IsCompleted, 6000); return t.IsCompleted ? await t : "(no answer)"; }

    // First start: nothing goes online by itself.
    await d.Pump(400); d.Is(d.Sees("Add a place") && Fake.Asked.IsEmpty, "a first start asks no service", string.Join(" ", Fake.Asked)); d.Is(Whereabouts.PretendLeave == WhereLeave.NotAsked, "and not for the location"); d.Is(!w.Waiting && !w.AlertsTicking, "no timer waits"); await d.Pic("0-empty");

    // The location: refused, explained, then found.
    int asks = 0; Whereabouts.Pretend = () => { asks++; Whereabouts.PretendLeave = WhereLeave.Refused; throw new WeatherException(Whereabouts.Refused); };
    await d.Click("Use My Location"); await d.Until(() => d.Sees("that's fine")); d.Is(asks == 1 && d.Sees("add your town by name") && d.Named("Open System Settings") is not null, "a refusal is explained kindly, with other ways"); await d.Pic("1-refused");
    await d.Reopen(); w = (WeatherWindow)d.W; await d.Pump(500); d.Is(asks == 1, "the next start doesn't ask macOS again", asks.ToString());
    Whereabouts.Pretend = () => { asks++; Whereabouts.PretendLeave = WhereLeave.Allowed; return Task.FromResult((41.123456, -84.98765)); };
    await d.Reach("Try again"); await d.Until(() => d.Sees("Lakeview") && d.Sees("10-day forecast")); d.Is(d.Sees("MY LOCATION") && d.Sees("Lakeview"), "a found place shows its weather and name");
    d.Is(Fake.Asked.All(u => !u.Contains("41.1234") && !u.Contains("84.9876")) && N("latitude=41.12&") > 0, "only a rounded place is sent");

    // Adding cities.
    await d.Key(Key.N, RawInputModifiers.Meta); await d.Type("Reyk"); await d.Until(() => d.Sees("Capital Region")); d.Is(d.Sees("Capital Region, Iceland"), "typing finds a city"); await d.Pic("2-add"); await d.Key(Key.Enter); await d.Until(() => w.PageName == "Reykjavik" && d.Sees("10-day")); d.Is(w.PageName == "Reykjavik", "Return adds the first one"); await d.Pic("3-night", 900);
    await d.Click("Add a city (⌘N)"); await d.Type("zzzz"); await d.Until(() => d.Sees("No places found")); d.Is(d.Sees("No places found"), "nothing found is said"); await d.Key(Key.Escape); d.Is(!w.SheetLayer.IsOpen, "Escape closes it");
    var s = AppHost.Load<WeatherSettings>(WeatherApp.Info); s.Locations.AddRange([new() { Id = "cin", Name = "Cincinnati", Detail = "Ohio, United States", Latitude = 39.1, Longitude = -84.51 }, new() { Id = "lis", Name = "Lisbon", Detail = "Portugal", Latitude = 38.72, Longitude = -9.14 }, new() { Id = "ber", Name = "Bergen", Detail = "Norway", Latitude = 60.39, Longitude = 5.32 }]); s.UseCurrentLocation = false; s.LastCurrent = null; s.LastPage = 0; s.Temperature = "F"; s.Wind = "mph"; s.Locations.RemoveAt(0);
    await d.Reopen(() => { AppHost.Save(WeatherApp.Info, s); }); w = (WeatherWindow)d.W; await d.Until(() => d.Sees("Winter Storm Warning")); await d.Pump(700);

    // The page.
    d.Is(w.PageName == "Cincinnati" && d.Sees("32°") && d.Sees("48-hour forecast") && d.Sees("10-day forecast") && d.Sees("UV INDEX") && d.Sees("AIR QUALITY"), "a whole page"); await d.Pic("4-snow", 900);
    d.Is(!w.AlertsTicking && WeatherAlertService.Told.Count == 0, "no notifications unless turned on");
    Control Starts(string t) => d.All<Control>(c => AutomationProperties.GetName(c)?.StartsWith(t) == true).Last();
    await d.Click(Starts("Winter Storm Warning")); d.Is(d.Sees("WHAT TO DO") && d.Sees("NWS Wilmington"), "a click opens the whole bulletin"); await d.Pic("5-alert"); await d.Click("Close"); await d.Pump(300);
    var strip = d.All<ScrollViewer>(v => Equals(v.Tag, "strip")).Single(); strip.BringIntoView(); await d.Pump(200); Point Mid(Control c) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), w)!.Value;
    double page = Page().Offset.Y; await d.Drag(Mid(strip), Mid(strip) - new Point(260, 4)); d.Is(strip.Offset.X > 200 && w.PageName == "Cincinnati", "the hourly strip follows the mouse, not the page", strip.Offset.X.ToString());
    w.MouseWheel(Mid(strip), new Vector(-4, 0)); await d.Pump(250); d.Is(strip.Offset.X > 400 && w.PageName == "Cincinnati", "and a sideways swipe over it", strip.Offset.X.ToString()); double sx = strip.Offset.X; w.MouseWheel(Mid(strip), new Vector(0, -3)); await d.Pump(250); d.Is(Page().Offset.Y > page && strip.Offset.X == sx, "scrolling down over it scrolls the page");
    var day = d.All<Control>(c => AutomationProperties.GetName(c)?.Contains("Click for details") == true && AutomationProperties.GetName(c)!.Contains(", low ")).Skip(3).First(); day.BringIntoView(); await d.Pump(150); await d.Click(day); d.Is(d.Sees("HOUR BY HOUR") && d.Sees("Sunrise") && d.Sees("Gusts"), "a day's details"); await d.Pic("6-day"); await d.Key(Key.Escape); await d.Pump(300);
    d.Is(Fake.Map.IsEmpty || Fake.Map.All(u => u.Length > 0), "map tiles"); Page().ScrollToBottom(); await d.Until(() => Fake.Map.Any(u => u.Contains("/v2/radar/5/"))); d.Is(Fake.Map.Any(u => u.Contains("/v2/radar/5/256/6/")), "the small map loads the newest radar"); await d.Pic("7-tiles", 700); Page().ScrollToTop(); await d.Pump(200);
    d.Is(d.Small() == "", "every button is big enough for a finger", d.Small());

    // Between places: keys, the trackpad, a finger's swipe (wheel events too), the mouse, the dots.
    await d.Key(Key.Right); await d.Pump(500); d.Is(w.PageName == "Lisbon", "→ goes to the next place"); await d.Pic("8-clear", 900); d.Is(!d.Sees("Winter Storm") && !d.Sees("Wind Advisory") && d.Sees("MeteoAlarm"), "other alerts there, and whose they are");
    for (int i = 0; i < 9; i++) { w.MouseWheel(new Point(400, 300), new Vector(-1, 0)); } await d.Pump(700); d.Is(w.PageName == "Bergen", "a sideways swipe goes on", w.PageName); await d.Pic("9-rain", 900);
    await d.Drag(new Point(300, 250), new Point(620, 255)); await d.Pump(500); d.Is(w.PageName == "Lisbon", "a drag with the mouse goes back", w.PageName); await d.Drag(new Point(300, 250), new Point(340, 255), 3); await d.Pump(500); 
    await d.Click("Show Cincinnati"); await d.Pump(500); d.Is(w.PageName == "Cincinnati", "a dot goes there"); await d.Key(Key.D3); d.Is(w.PageName == "Bergen", "3 is the third place");

    // The sky moves only in front of somebody.
    async Task<int> Frames(int ms) { int f = w.Sky.Frames; await d.Pump(ms); return w.Sky.Frames - f; }
    w.PretendFront = true; await d.Pump(300); d.Is(w.Sky.Motion.Moving && await Frames(600) > 5, "the rain moves", w.Sky.Motion.Describe());
    w.PretendFront = false; await d.Pump(300); d.Is(await Frames(600) == 0, "behind another window it stands still", w.Sky.Motion.Describe()); w.PretendFront = true; w.SightOf.Pretend(true); await d.Pump(300); d.Is(await Frames(600) == 0 && !w.Waiting, "covered: still, and no refresh is planned"); w.SightOf.Pretend(false); d.Is(w.Waiting, "seen again: a refresh is planned");
    Anim.Reduced = true; w.PretendFront = true; await d.Pump(300); d.Is(await Frames(500) == 0 && w.Sky.Motion.Reason!.Contains("reduce motion"), "still with macOS' Reduce motion"); Anim.Reduced = false; SkyRules.PretendLowPower = true; w.PretendFront = true; d.Is(w.Sky.Motion is { Moving: true, Fps: 20 }, "a third of the pictures in Low Power Mode"); SkyRules.PretendLowPower = null;

    // Settings.
    await d.Click("More"); await d.Click("Settings…"); await d.Pic("10-settings"); d.Is(d.Sees("created by burnSYMBOL.com") || d.Sees("Temperature"), "settings"); await d.Click("°C"); await d.Pump(200); d.Is(d.Texts.Contains("12°"), "Celsius at once"); await d.Reach("Moving sky"); d.Is(!w.Sky.Motion.Moving && d.Sees("is off"), "Moving sky off, and why it's still"); await d.Reach("Moving sky"); int told = N("api.weather.gov"); await d.Reach("Severe weather notifications"); await d.Until(() => WeatherAlertService.Told.Count > 0);
    d.Is(Notices.TestAsked == 1 && w.AlertsTicking, "turning alerts on asks macOS once"); d.Is(WeatherAlertService.Told is [{ Title: "Winter Storm Warning · Cincinnati" }] && N("api.weather.gov") > told, "only the severe one, for the first place", string.Join("; ", WeatherAlertService.Told)); await d.Pic("11-settings-alerts"); await d.Reach("Done"); await d.Pump(300);
    await d.Key(Key.D1); await d.Key(Key.R, RawInputModifiers.Meta); await d.Pump(600); d.Is(WeatherAlertService.Told.Count == 1, "and never twice");

    // The list.
    await d.Key(Key.L); await d.Pic("12-list"); d.Is(d.Sees("Bergen") && d.Sees("Lisbon") && d.Sees("Swipe a place left"), "the places"); d.Is(await Frames(400) == 0, "the sky sleeps under the list"); d.Is(d.Small() == "", "buttons for fingers", d.Small());
    await d.Click("More about Bergen"); await d.Click("Move up"); await d.Pump(200); d.Is(AppHost.Load<WeatherSettings>(WeatherApp.Info).Locations.Select(l => l.Id).SequenceEqual(["cin", "ber", "lis"]), "moves a place up");
    var row = Mid(Starts("Bergen")); await d.Drag(row, row - new Point(220, 3)); await d.Pump(300); d.Is(!AppHost.Load<WeatherSettings>(WeatherApp.Info).Locations.Any(l => l.Id == "ber"), "a swipe left deletes"); await d.Click("Undo"); await d.Pump(300); d.Is(AppHost.Load<WeatherSettings>(WeatherApp.Info).Locations.Select(l => l.Id).SequenceEqual(["cin", "ber", "lis"]), "Undo brings it back where it was");
    row = Mid(Starts("Bergen")); await d.Drag(row, row - new Point(50, 3)); await d.Pump(400); d.Is(AppHost.Load<WeatherSettings>(WeatherApp.Info).Locations.Count == 3 && !d.Sees("10-day"), "a short swipe does nothing"); await d.Click(Starts("Lisbon")); await d.Pump(400); d.Is(w.PageName == "Lisbon", "a click opens the place");

    // The radar map: made when asked for, asleep behind, gone when closed.
    d.Is(w.Map is null, "no web page before the map is opened"); await d.Key(Key.M); await d.Until(() => w.Map?.Pane is { Loading: false } && Fake.Map.Any(u => u.Contains("/512/6/")), 8000); d.Is(w.Map?.Pane is not null, "M opens the map", string.Join("; ", w.Map?.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text) ?? ["no window"]) + " " + string.Join(" ", Fake.Map.Where(u => u.Contains("leaflet")))); await d.Pump(900);
    d.Is(await Js("document.querySelectorAll('#map div').length") is var n && int.Parse(n) >= 2, "with its layers", n); w.Map!.Activate(); await d.Pump(300); await w.Map.Pane!.Draw().WaitAsync(TimeSpan.FromSeconds(6)).ContinueWith(_ => { }); await d.Pump(100); using (var f = w.Map.CaptureRenderedFrame()) f?.Save(Path.Combine(d.Dir, "13-radar.png"));
    await Js("awake(false)"); string before = await Js("window.shows||0"); await d.Pump(1500); d.Is(await Js("window.shows||0") == before, "asleep nothing plays"); await Js("awake(true)"); await d.Pump(1600); d.Is(await Js("window.shows||0") != before, "awake it does", await Js("window.shows||0"));
    await Js("document.querySelector('a[href*=copyright]').click()"); await d.Until(() => RadarWindow.Opened_.Count > 0); d.Is(RadarWindow.Opened_ is ["https://www.openstreetmap.org/copyright"] && w.Map!.Pane!.Url.Contains("arctolite.invalid"), "links go to the browser", string.Join(" ", RadarWindow.Opened_)); var pane = w.Map.Pane!; w.Map.Close(); await d.Pump(200); d.Is(pane.Closed && w.Map is null, "closing the window ends the page");
    Fake.Offline = true; await d.Key(Key.M); await d.Until(() => w.Map is { } m && m.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("couldn't load") == true)); d.Is(w.Map!.Pane is null, "without a connection it says so"); w.Map.Close();

    // Offline: the last forecast with its age.
    await d.Key(Key.F5); await d.Until(() => d.Toast?.Contains("connection") == true); d.Is(d.Toast?.Contains("Check your connection") == true && d.Sees("10-day"), "a failed refresh keeps the forecast", d.Toast);
    string file = Path.Combine(AppHost.DataDir(WeatherApp.Info), "cache", "lis.json"); await d.Reopen(() => { var c = AppHost.Load<WeatherCache>(WeatherApp.Info, "cache/lis.json"); c.Fetched = DateTimeOffset.UtcNow.AddHours(-26); AppHost.Save(WeatherApp.Info, c, "cache/lis.json"); var x = AppHost.Load<WeatherSettings>(WeatherApp.Info); x.LastPage = 2; AppHost.Save(WeatherApp.Info, x); }); w = (WeatherWindow)d.W; await d.Pump(800);
    d.Is(w.PageName == "Lisbon" && d.Sees("This forecast is from 26 hours ago") && d.Sees("Check your connection"), "an old one says how old it is"); await d.Pic("14-offline", 700); Fake.Offline = false; await d.Click("Refresh"); await d.Until(() => !d.Sees("26 hours ago")); d.Is(!d.Sees("26 hours ago"), "and a new one replaces it");
    await d.Reopen(() => { var c = AppHost.Load<WeatherCache>(WeatherApp.Info, "cache/lis.json"); c.ForecastJson = c.ForecastJson!.Replace("\"20", "\"19"); AppHost.Save(WeatherApp.Info, c, "cache/lis.json"); }); w = (WeatherWindow)d.W; await d.Until(() => d.Sees("10-day")); d.Is(d.Sees("10-day"), "one that is over is fetched again, without trouble");

    // Light list, small window.
    await d.Key(Key.OemComma, RawInputModifiers.Meta); w.ShowSettings(); await d.Pump(300); await d.Click("Light"); await d.Reach("Done"); await d.Pump(300); await d.Key(Key.L); await d.Pic("15-list-light"); await d.Key(Key.Escape); w.Width = 700; w.Height = 520; await d.Pump(400); await d.Pic("16-small"); await d.Key(Key.L); await d.Pic("17-small-list"); await d.Key(Key.Escape); w.ShowSettings(); await d.Pic("18-small-settings"); await d.Reach("From my connection"); await d.Until(() => N("ipwho.is") > 0); await d.Reach("Done"); await d.Until(() => w.PageName == "Dayton" && d.Sees("10-day")); d.Is(w.PageName == "Dayton", "the town from the connection, when asked for", w.PageName);
    await d.Key(Key.D2); w.PretendFront = true; await d.Pump(500); var cpu = Process.GetCurrentProcess().TotalProcessorTime; await d.Pump(2000); Console.WriteLine($"     moving: {(Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds / 20:0}% of a core at {w.Width}×{w.Height}");
    d.Is(!File.ReadAllText(Directory.GetFiles(Storage.AppsRoot, "*.log", SearchOption.AllDirectories).FirstOrDefault() ?? "/dev/null").Contains("Reykjavik"), "the log holds no places");
}, _ => Fake.Start(), 1000, 860);
