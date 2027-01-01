using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Weather;

/// <summary>Arctolite Weather's settings.</summary>
public sealed class WeatherSettings
{
    public string Look { get; set; } = "Auto";
    /// <summary>Saved cities (the current location isn't stored here).</summary>
    public List<WeatherLocation> Locations { get; set; } = new();
    /// <summary>Show a "My Location" page first. Off until somebody asks for it: nothing about the place leaves the Mac before that.</summary>
    public bool UseCurrentLocation { get; set; }
    /// <summary>The Mac's own location (macOS asks) instead of the internet connection's rough city.</summary>
    public bool PreciseLocation { get; set; }
    /// <summary>Last known current location (shown at once next time).</summary>
    public WeatherLocation? LastCurrent { get; set; }
    /// <summary>"Auto" follows the region; "C" / "F".</summary>
    public string Temperature { get; set; } = "Auto";
    /// <summary>"Auto", "kmh", "mph", "ms", "kn".</summary>
    public string Wind { get; set; } = "Auto";
    /// <summary>"Auto", "mm", "in".</summary>
    public string Precipitation { get; set; } = "Auto";
    /// <summary>"Auto", "hpa", "mbar", "mmhg", "inhg", "kpa".</summary>
    public string Pressure { get; set; } = "Auto";
    /// <summary>Moving rain, snow, clouds and stars behind the forecast.</summary>
    public bool Effects { get; set; } = true;
    /// <summary>A notification for new Severe and Extreme official alerts at the places in <see cref="NotifyPlaces"/>.</summary>
    public bool AlertNotifications { get; set; }
    public int LastPage { get; set; }
    /// <summary>A notification when rain or snow starts within the hour.</summary>
    public bool RainNotifications { get; set; }
    /// <summary>The places notifications are for (their ids); null: the first in the list, as it was before 1.2.</summary>
    public List<string>? NotifyPlaces { get; set; }
    /// <summary>The temperature of a place in the menu bar ("" is the first in the list).</summary>
    public bool MenuBar { get; set; }
    public string MenuPlace { get; set; } = "";
    /// <summary>For Europe's warnings: the names of the areas each place lies in, by id; and which of them somebody picked.</summary>
    public Dictionary<string, List<string>> Areas { get; set; } = new();
    public List<string> PickedAreas { get; set; } = new();
}

/// <summary>Arctolite Weather: forecasts for your places, with radar and air quality (Open-Meteo, RainViewer).</summary>
public static class WeatherApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("weather");
}

/// <summary>A place's forecast as downloaded (raw answers are kept so times are worked out fresh each time).</summary>
sealed class WeatherCache
{
    public string? ForecastJson { get; set; }
    public string? AirJson { get; set; }
    public DateTimeOffset Fetched { get; set; }
}

sealed class WeatherEntry
{
    public WeatherLocation Loc = new();
    public WeatherCache Cache = new();
    public string? Error;
    /// <summary>The last try to find where the Mac is was refused or failed: the page offers other ways.</summary>
    public bool Lost;
    public bool Loading;
    public Forecast? Forecast;
    public AirQuality? Air;
    public Extra More = new();
    public Normals? Usual; public bool UsualLoading;
    public AlertCache Alerts = new();
    public bool AlertsLoading;
    /// <summary>When a refresh was last tried (a failed one waits a while).</summary>
    public DateTimeOffset Tried;

    /// <summary>Official alerts still in force.</summary>
    public List<WeatherAlert> ActiveAlerts => AlertFeeds.Current(Alerts.Alerts, DateTimeOffset.UtcNow);
    public TimeSpan Age => DateTimeOffset.UtcNow - Cache.Fetched;

    public void Parse()
    {
        try { Forecast = Cache.ForecastJson is null ? null : ForecastParser.Parse(Cache.ForecastJson); } catch (Exception ex) { Log.Info("Forecast: " + ex.Message); Forecast = null; }
        try { Air = Cache.AirJson is null ? null : ForecastParser.ParseAirQuality(Cache.AirJson); } catch { Air = null; }
        More = Extra.Read(Cache.ForecastJson, Cache.AirJson); if (Forecast is not { } f) return; More.Yesterday = f.Days.FirstOrDefault(d => d.Date == f.LocalNow.Date.AddDays(-1));
        // A forecast kept from earlier (no connection): days that are over go, and "now" is what it said for this hour.
        f.Fetched = Cache.Fetched; f.Days.RemoveAll(d => d.Date < f.LocalNow.Date);
        if (f.Hours.Count == 0 || f.Days.Count == 0) { Forecast = null; return; }
        if (Age.TotalMinutes < 75) return;
        var h = f.Hours[0]; f.Temp = h.Temp; f.Code = h.Code; f.IsDay = h.IsDay; f.FeelsLike = h.FeelsLike; f.WindSpeed = h.Wind; f.WindGusts = h.Gusts; f.WindDirection = h.WindDir; f.CloudCover = double.NaN; f.Humidity = f.DewPoint = f.Pressure = double.NaN;
        if (Age.TotalHours > 6) Air = null;
    }
}

sealed partial class WeatherWindow : AppWindow
{
    readonly WeatherSettings _s;
    readonly List<WeatherEntry> _pages = new();
    int _index;
    readonly Grid _stage = new() { ClipToBounds = true };
    // The live sky (gradient, clouds, rain, snow, stars…) behind the whole window, title bar included; see WeatherSky.cs.
    readonly WeatherSkyStack _sky = new();
    readonly Grid _pageHost = new();
    readonly TranslateTransform _pageMove = new();
    readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Grid _bottom = new() { Height = 56, VerticalAlignment = VerticalAlignment.Bottom };
    readonly Grid _listView = new() { IsVisible = false };
    readonly Dictionary<string, Control> _built = new();
    readonly Sight _sight;
    // One timer that goes off when the forecast on screen is due, and only while the window can be seen. The other
    // one runs only when somebody asked for notifications or the menu bar (also with the window closed; see WeatherWatch.cs).
    readonly DispatcherTimer _due = new(), _alertTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    readonly List<RadarWindow> _maps = new();
    nint _lowPower;
    Units _units = Units.Metric;
    readonly GlassButton _refresh;

    /// <summary>The menu bar and the ⌘ keys.</summary>
    public MenuBar Bar { get; }

    static readonly string[] Temps = ["Auto", "C", "F"], Winds = ["Auto", "kmh", "mph", "ms", "kn"], Precips = ["Auto", "mm", "in"], Pressures = ["Auto", "hpa", "mbar", "mmhg", "inhg", "kpa"];
    /// <summary>Air pressure (always hPa in the forecast) in the chosen unit.</summary>
    string PressureText(double hpa) => !double.IsFinite(hpa) ? "--" : _s.Pressure switch { "hpa" => N(hpa, "0", "hPa"), "mbar" => N(hpa, "0", "mbar"), "mmhg" => N(hpa * 0.750061683, "0", "mmHg"), "inhg" => N(hpa * 0.0295299830714, "0.00", "inHg"), "kpa" => N(hpa / 10, "0.0", "kPa"), _ => _units.PressureText(hpa) };
    static string N(double v, string form, string unit) => v.ToString(form, CultureInfo.CurrentCulture) + " " + unit;

    /// <summary>A measured start with throw-away settings: the sky moves though the window isn't in front.</summary>
    static readonly bool LiveTest = Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is { Length: > 0 } && Environment.GetEnvironmentVariable("ARCTOLITE_FRONT") == "1";
    public WeatherWindow() : base(WeatherApp.Info, Looks.Parse(AppHost.Load<WeatherSettings>(WeatherApp.Info).Look), 980, 900)
    {
        _s = AppHost.Load<WeatherSettings>(WeatherApp.Info);
        ComputeUnits();
        Bar = new MenuBar(() => Sheets.IsOpen || Menu.IsOpen)
            .Add("File", new BarItem("Add a City…", () => _ = AddCity(null), Key.N), new BarItem("Refresh", RefreshNow, Key.R))
            .Add("View", new BarItem("Places", () => ShowList(!_listView.IsVisible), Key.L), new BarItem("Weather Map", OpenRadar, Key.M, KeyModifiers.Meta | KeyModifiers.Shift), new BarItem("-"),
                new BarItem("Previous Place", () => Go(-1), Key.OemOpenBrackets), new BarItem("Next Place", () => Go(1), Key.OemCloseBrackets));

        // The sky fills the whole window behind everything (the top bar too); the page area holds the page and the dots.
        Grid.SetRowSpan(_sky, 2);
        Root.Children.Insert(0, _sky);
        _pageHost.RenderTransform = _pageMove;
        _stage.Children.Add(_pageHost);
        BuildBottom();
        _stage.Children.Add(_bottom);
        Body.Children.Add(_stage);
        Body.Children.Add(_listView);

        AddAction("sf:list.bullet", "Places (L)", () => ShowList(!_listView.IsVisible));
        AddAction(Glyph.Add, "Add a city (⌘N)", () => _ = AddCity(null));
        AddAction("sf:map", "Radar map (M)", OpenRadar);
        _refresh = AddAction(Glyph.Refresh, "Refresh (⌘R)", RefreshNow);
        GlassButton? more = null;
        more = AddAction(Glyph.More, "More", () => MoreMenu(more));

        this.OnPreviewKeyDown(OnKey);
        LookChanged += () => { if (_listView.IsVisible) ShowList(true); else ApplySky(); };
        _sight = new Sight(this);
        _sight.Changed += Presence;
        Activated += (_, _) => { if (!MacApp.Headless) Anim.Reduced = Mac.ReduceMotion; Presence(); };
        Deactivated += (_, _) => Presence();
        _stage.SizeChanged += (_, _) => { if (_tiles is { } t) t.Columns = TileColumns; UpdateDots(); };
        _due.Tick += (_, _) => { _due.Stop(); _ = RefreshPage(_index, force: false); };
        _alertTimer.Tick += (_, _) => _ = Watch();
        Linger.Wire(this, () => Watching, () => Status(closing: true), () => { _due.Stop(); foreach (var m in _maps.ToList()) m.Close(); });
        if (!Mac.Quiet) _lowPower = Mac.Listen("NSProcessInfoPowerStateDidChangeNotification", 0, () => Dispatcher.UIThread.Post(_sky.Evaluate)); // Low Power Mode went on or off
        Closed += (_, _) =>
        {
            _due.Stop(); _alertTimer.Stop(); StatusItem.Remove(); Mac.Unlisten(_lowPower); foreach (var m in _maps.ToList()) m.Close();
            _s.LastPage = _index; Save();
        };

        PropertyChanged += (_, a) => { if (a.Property == IsVisibleProperty && IsVisible && _pages.Count > 0) { ShowPage(_index, 0); if (_listView.IsVisible) RenderList(); Status(); } };
        LoadPages();
        _index = Math.Clamp(_s.LastPage, 0, Math.Max(0, _pages.Count - 1));
        ShowPage(_index, 0);
        Opened += (_, _) => { Presence(); Wanted(); _ = Startup(); };
    }

    WeatherEntry? Current => _index >= 0 && _index < _pages.Count ? _pages[_index] : null;
    void Save() => AppHost.Save(WeatherApp.Info, _s);

    internal Sight SightOf => _sight;
    /// <summary>The checks: as if Weather were in front, or behind another window.</summary>
    internal bool? PretendFront { set { _pretendFront = value; Presence(); } }
    bool? _pretendFront;
    internal WeatherSkyView Sky => _sky.Front;
    internal bool Waiting => _due.IsEnabled;
    internal bool AlertsTicking => _alertTimer.IsEnabled;
    internal Task WatchNow() => Watch(); internal WeatherEntry? Shown => Current; internal IReadOnlyList<WeatherEntry> Pages => _pages;
    internal string PageName => Current?.Loc.Name ?? "";

    /// <summary>The window came to the front, went behind others or out of sight: the sky and the refreshing follow.</summary>
    void Presence()
    {
        bool front = _pretendFront ?? (IsActive || LiveTest);
        _sky.Presence(_sight.Seen, front); Plan(); if (IsVisible && !_s.MenuBar && StatusItem.Shown) StatusItem.Remove();
        if (front && (_s.AlertNotifications || _s.RainNotifications)) Notices.Look();
    }

    /// <summary>Sets the timer for the next refresh of what's on screen; nothing waits while nobody can see it.</summary>
    void Plan()
    {
        _due.Stop(); if (!_sight.Seen || Current is not { } e || !double.IsFinite(e.Loc.Latitude)) return;
        var at = e.Cache.Fetched.AddMinutes(15); if (e.Error is not null) at = e.Tried.AddMinutes(5); var wait = at - DateTimeOffset.UtcNow;
        _due.Interval = wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > TimeSpan.FromMinutes(15) ? TimeSpan.FromMinutes(15) : wait; _due.Start();
    }

    // ───────── units ─────────

    void ComputeUnits()
    {
        bool imperial = _s.Temperature switch { "F" => true, "C" => false, _ => !RegionInfo.CurrentRegion.IsMetric };
        var temp = imperial ? TempUnit.Fahrenheit : TempUnit.Celsius;
        var wind = _s.Wind switch { "kmh" => WindUnit.Kmh, "mph" => WindUnit.Mph, "ms" => WindUnit.Ms, "kn" => WindUnit.Knots, _ => imperial ? WindUnit.Mph : WindUnit.Kmh };
        var precip = _s.Precipitation switch { "mm" => PrecipUnit.Mm, "in" => PrecipUnit.Inch, _ => imperial ? PrecipUnit.Inch : PrecipUnit.Mm };
        _units = new Units(temp, wind, precip);
    }

    // ───────── places ─────────

    WeatherLocation CurrentLocation() => _s.LastCurrent is { } lc
        ? new WeatherLocation { Id = "current", Name = lc.Name, Detail = lc.Detail, Latitude = lc.Latitude, Longitude = lc.Longitude, IsCurrent = true }
        : new WeatherLocation { Id = "current", Name = "My Location", IsCurrent = true, Latitude = double.NaN, Longitude = double.NaN };

    static string CacheFile(string id) => Path.Combine("cache", id + ".json");
    static string AlertFile(string id) => Path.Combine("cache", id + ".alerts.json");
    static void SaveCache<T>(T what, string file) { try { Directory.CreateDirectory(Path.Combine(AppHost.DataDir(WeatherApp.Info), "cache")); } catch { } AppHost.Save(WeatherApp.Info, what, file); }

    static WeatherEntry Entry(WeatherLocation l)
    {
        var e = new WeatherEntry { Loc = l, Cache = AppHost.Load<WeatherCache>(WeatherApp.Info, CacheFile(l.Id)), Alerts = AppHost.Load<AlertCache>(WeatherApp.Info, AlertFile(l.Id)), Usual = Normals.Load(l) };
        e.Parse();
        return e;
    }

    /// <summary>The pages again from the settings; what is already loaded stays.</summary>
    void LoadPages()
    {
        var old = _pages.ToDictionary(p => p.Loc.Id);
        _pages.Clear();
        if (_s.UseCurrentLocation) _pages.Add(old.TryGetValue("current", out var c) ? c : Entry(CurrentLocation()));
        foreach (var l in _s.Locations) _pages.Add(old.TryGetValue(l.Id, out var e) ? e : Entry(l));
    }

    async Task Startup()
    {
        if (_pages.Count == 0) return;
        // The current place first (it may have moved), then whatever is showing, then the rest quietly.
        if (_s.UseCurrentLocation) await LocateCurrent(asked: false);
        await RefreshPage(_index, force: false);
        for (int i = 0; i < _pages.Count; i++) if (i != _index) _ = RefreshPage(i, force: false);
    }

    /// <summary>"Use My Location" or "my town from the connection": only ever from a click.</summary>
    internal async Task UseMyLocation(bool precise)
    {
        _s.UseCurrentLocation = true; _s.PreciseLocation = precise; Save(); LoadPages();
        var e = _pages[0]; e.Error = null; e.Lost = false; _built.Remove("current"); ShowList(false); ShowPage(0, 0);
        await LocateCurrent(asked: true); await RefreshPage(0, force: false);
    }

    /// <param name="asked">Somebody clicked for it: macOS may ask them. By itself the app never makes macOS ask.</param>
    async Task LocateCurrent(bool asked)
    {
        var entry = _pages.FirstOrDefault(p => p.Loc.IsCurrent);
        if (entry is null) return;
        try
        {
            string name, area; double lat, lon;
            if (_s.PreciseLocation)
            {
                if (!asked && Whereabouts.Leave != WhereLeave.Allowed) { if (!double.IsFinite(entry.Loc.Latitude)) throw new WeatherException(Whereabouts.Refused); return; }
                (lat, lon) = await Whereabouts.Find(); lat = Math.Round(lat, 2); lon = Math.Round(lon, 2); // about a kilometre is plenty for the weather
                (name, area) = await PlaceName(lat, lon);
            }
            else { (name, lat, lon) = await WeatherService.CurrentLocationAsync(); var (region, country) = WeatherService.ConnectionArea; area = string.Join(", ", new[] { region, country }.Where(x => x.Length > 0)); }
            bool moved = !double.IsFinite(entry.Loc.Latitude) || Math.Abs(entry.Loc.Latitude - lat) > 0.02 || Math.Abs(entry.Loc.Longitude - lon) > 0.02;
            entry.Loc.Latitude = lat; entry.Loc.Longitude = lon; entry.Lost = false; entry.Error = null;
            if (name.Length > 0) entry.Loc.Name = name; else if (moved) entry.Loc.Name = "My Location"; if (area.Length > 0 || moved) entry.Loc.Detail = area; if (moved) { _s.Areas.Remove("current"); _s.PickedAreas.Remove("current"); }
            _s.LastCurrent = new WeatherLocation { Name = entry.Loc.Name, Detail = entry.Loc.Detail, Latitude = lat, Longitude = lon };
            Save();
            if (moved) { entry.Cache = new WeatherCache(); entry.Alerts = new AlertCache(); entry.Usual = null; Forget("current"); }
        }
        catch (Exception ex)
        {
            Log.Info("Weather current location: " + ex.Message); var why = ex is WeatherException ? ex.Message : "Couldn't find where you are. Add your town by name instead.";
            if (!double.IsFinite(entry.Loc.Latitude)) { entry.Error = why; entry.Lost = true; Rebuild(entry); }
            else if (asked) Toast(why);
        }
    }

    /// <summary>A town's name for coordinates, and its region and country (free reverse lookup; blank if it fails).</summary>
    static async Task<(string Name, string Area)> PlaceName(double lat, double lon)
    {
        try
        {
            using var doc = JsonDocument.Parse(await WeatherService.GetTextAsync($"https://api.bigdatacloud.net/data/reverse-geocode-client?latitude={ForecastParser.Inv(lat)}&longitude={ForecastParser.Inv(lon)}&localityLanguage=en"));
            string Of(string key) => doc.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var area = string.Join(", ", new[] { Of("principalSubdivision"), Of("countryName") is { Length: > 0 } c ? Regex.Replace(c, @" \(.*\)$", "") : "" }.Where(x => x.Length > 0));
            return (new[] { Of("city"), Of("locality"), Of("principalSubdivision") }.FirstOrDefault(x => x.Length > 0) ?? "", area);
        }
        catch (Exception ex) { Log.Info("Place name: " + ex.Message); }
        return ("", "");
    }

    void RefreshNow() => _ = RefreshPage(_index, force: true);

    async Task RefreshPage(int index, bool force)
    {
        if (index < 0 || index >= _pages.Count) return;
        var e = _pages[index];
        if (e.Loading) return;
        if (!force && e.Forecast is not null && e.Age.TotalMinutes < 15) { Plan(); await RefreshAlerts(e, force: false); return; }
        if (e.Loc.IsCurrent && force) await LocateCurrent(asked: true);
        if (!double.IsFinite(e.Loc.Latitude)) return;
        e.Loading = true; e.Tried = DateTimeOffset.UtcNow;
        if (e == Current) { _refresh.Opacity = 0.45; SetSubtitle("Updating…"); }
        try
        {
            var forecast = WeatherService.GetTextAsync(Extra.ForecastUrl(e.Loc.Latitude, e.Loc.Longitude));
            var air = WeatherService.GetTextAsync(Extra.AirUrl(e.Loc.Latitude, e.Loc.Longitude));
            _ = air.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // (seen, whatever happens to the forecast)
            var alerts = FetchAlerts(e, force);
            var text = await forecast; var test = ForecastParser.Parse(text); if (test.Hours.Count == 0 || test.Days.Count == 0) throw new WeatherException("The weather service sent an empty forecast. Try again in a moment.");
            string? airText = null; try { airText = await air; } catch (Exception ex) { Log.Info("Air quality: " + ex.Message); }
            await alerts; // (never throws)
            e.Cache = new WeatherCache { ForecastJson = text, AirJson = airText, Fetched = DateTimeOffset.UtcNow };
            e.Error = null;
            e.Parse();
            SaveCache(e.Cache, CacheFile(e.Loc.Id));
        }
        catch (Exception ex)
        {
            e.Error = ex is WeatherException ? ex.Message : "Couldn't get the forecast. Check your connection and refresh.";
            e.Parse(); // (time went on: what's kept is worked out for now)
            Log.Info("Weather: " + ex.Message);
            if (force && e == Current) Toast(e.Error);
        }
        finally { e.Loading = false; _refresh.Opacity = 1; }
        Rebuild(e); Plan(); if (Notify(e)) AnnounceRain(e); Status(e);
    }

    /// <summary>Downloads the place's official alerts if they're over 10 minutes old (or <paramref name="force"/>), then redraws.</summary>
    Task RefreshAlerts(int index, bool force) => index < 0 || index >= _pages.Count ? Task.CompletedTask : RefreshAlerts(_pages[index], force);
    async Task RefreshAlerts(WeatherEntry e, bool force)
    {
        string before = AlertSig(e);
        await FetchAlerts(e, force);
        if (AlertSig(e) != before) Rebuild(e);
    }

    static string AlertSig(WeatherEntry e) => string.Join("|", e.ActiveAlerts.Select(a => a.Id)) + "|" + e.Alerts.Note + e.Alerts.Elsewhere.Count;

    /// <summary>Fetches and caches a place's alerts; the places somebody chose announce new severe ones. Never throws.</summary>
    async Task FetchAlerts(WeatherEntry e, bool force)
    {
        if (e.AlertsLoading || !double.IsFinite(e.Loc.Latitude)) return;
        if (!force && (DateTimeOffset.UtcNow - e.Alerts.Fetched).TotalMinutes < 10) return;
        e.AlertsLoading = true;
        try
        {
            var c = await WeatherAlertService.FetchAsync(e.Loc.Latitude, e.Loc.Longitude, e.Loc.Detail, [e.Loc.Name, .. e.Loc.Detail.Split(',', StringSplitOptions.TrimEntries).SkipLast(1), .. _s.Areas.GetValueOrDefault(e.Loc.Id) ?? []], _s.PickedAreas.Contains(e.Loc.Id), force);
            e.Alerts = c;
            SaveCache(c, AlertFile(e.Loc.Id));
            if (_s.AlertNotifications && Notify(e)) WeatherAlertService.Announce(e.Loc.Name, c.Alerts);
        }
        catch (Exception ex) { Log.Info("Weather alerts: " + ex.Message); } // the last list stays (until it expires)
        finally { e.AlertsLoading = false; }
    }

    void Rebuild(WeatherEntry e)
    {
        _built.Remove(e.Loc.Id);
        if (!IsVisible) return; // (closed but watching: the page is made when the window comes back)
        if (e == Current) ShowPage(_index, 0);
        if (_listView.IsVisible) RenderList();
    }

    internal async Task AddCity(string? initial)
    {
        if (Sheets.IsOpen) return; ShowList(false);
        var place = await Sheets.Show<WeatherService.Place?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Add a city", "Search by name: “Paris”, “Austin, TX” or “Springfield, Illinois”."));
            var box = new GlassTextBox("City", initial ?? "", 17);
            s.Children.Add(box);
            var status = Ui.Text("", 13, Skin.SubText, wrap: true);
            status.Margin = new Thickness(4, 8, 0, 4);
            s.Children.Add(status);
            var results = new StackPanel();
            s.Children.Add(new ScrollViewer { Content = results, MaxHeight = 380 });
            var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            int gen = 0; string searched = "";
            async Task Search()
            {
                debounce.Stop();
                var q = box.Text.Trim();
                int my = ++gen; searched = q;
                results.Children.Clear();
                if (q.Length < 2) { status.Text = ""; return; }
                status.Text = "Searching…";
                try
                {
                    var found = await WeatherService.SearchCity(q);
                    if (my != gen) return;
                    status.Text = found.Count == 0 ? "No places found. Try adding the state or country after a comma." : "";
                    foreach (var p in found)
                    {
                        var b = new GlassButton("sf:mappin", p.Detail.Length > 0 ? $"{p.Name}  ·  {p.Detail}" : p.Name) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 6) };
                        b.Click += () => done(p);
                        results.Children.Add(b);
                    }
                }
                catch (Exception ex) { if (my == gen) status.Text = ex is WeatherException ? ex.Message : "Couldn't reach the city search. Check your connection."; }
            }
            debounce.Tick += (_, _) => _ = Search();
            box.Box.TextChanged += (_, _) => { if (box.Text.Trim() == searched) return; debounce.Stop(); debounce.Start(); };
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (results.Children.OfType<GlassButton>().FirstOrDefault() is { } first && box.Text.Trim() == searched) first.Raise(); else _ = Search(); } };
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(cancel));
            s.DetachedFromVisualTree += (_, _) => { debounce.Stop(); gen++; };
            box.Loaded += (_, _) => { box.Box.Focus(); box.Box.SelectAll(); if (box.Text.Length > 1) _ = Search(); };
            return s;
        }, 600);
        if (place is null) return;
        var existing = _pages.FindIndex(p => !p.Loc.IsCurrent && Math.Abs(p.Loc.Latitude - place.Lat) < 0.01 && Math.Abs(p.Loc.Longitude - place.Lon) < 0.01);
        if (existing >= 0) { ShowPage(existing, 0); return; }
        var loc = new WeatherLocation { Name = place.Name, Detail = place.Detail, Latitude = place.Lat, Longitude = place.Lon };
        _s.Locations.Add(loc); if (WeatherService.AreasOf(place) is { Count: > 0 } areas) _s.Areas[loc.Id] = [.. areas];
        Save();
        _pages.Add(new WeatherEntry { Loc = loc });
        ShowPage(_pages.Count - 1, 1);
    }

    void RemovePage(WeatherEntry e)
    {
        int at = _s.Locations.FindIndex(l => l.Id == e.Loc.Id); var shown = Current;
        if (e.Loc.IsCurrent) _s.UseCurrentLocation = false; else if (at >= 0) _s.Locations.RemoveAt(at); else return;
        Forget(e.Loc.Id);
        if (e.Loc.IsCurrent) _s.LastCurrent = null; // forget where it was
        void Again() { Save(); LoadPages(); _built.Remove(e.Loc.Id); _index = Math.Max(0, _pages.IndexOf(shown!)); ShowPage(_index, 0); if (_listView.IsVisible) { RenderList(); ShowList(true); } }
        Again();
        Toast("Removed " + e.Loc.Name, "Undo", () =>
        {
            if (e.Loc.IsCurrent) { if (_s.UseCurrentLocation) return; _s.UseCurrentLocation = true; if (double.IsFinite(e.Loc.Latitude)) _s.LastCurrent = new WeatherLocation { Name = e.Loc.Name, Detail = e.Loc.Detail, Latitude = e.Loc.Latitude, Longitude = e.Loc.Longitude }; }
            else { if (_s.Locations.Any(l => l.Id == e.Loc.Id)) return; _s.Locations.Insert(Math.Min(at, _s.Locations.Count), e.Loc); }
            SaveCache(e.Cache, CacheFile(e.Loc.Id)); shown = Current; Again();
        });
    }

    static void Forget(string id) { foreach (var f in new[] { CacheFile(id), AlertFile(id), Normals.File(id) }) try { File.Delete(Path.Combine(AppHost.DataDir(WeatherApp.Info), f)); } catch { } }

    void MovePage(WeatherEntry e, int dir)
    {
        int i = _s.Locations.FindIndex(l => l.Id == e.Loc.Id), j = i + dir;
        if (e.Loc.IsCurrent || i < 0 || j < 0 || j >= _s.Locations.Count) return;
        (_s.Locations[i], _s.Locations[j]) = (_s.Locations[j], _s.Locations[i]);
        Save();
        var cur = Current;
        LoadPages();
        _index = Math.Max(0, _pages.IndexOf(cur!)); UpdateDots();
        RenderList();
    }

    // ───────── menus and settings ─────────

    void MoreMenu(Control? anchor) => ShowMenu(
    [
        new("sf:list.bullet", "Places", () => ShowList(true), Hint: "L"),
        new(Glyph.Add, "Add a city…", () => _ = AddCity(null), Hint: "⌘N"),
        new("sf:map", "Weather map", OpenRadar, Current is { } e && double.IsFinite(e.Loc.Latitude), Hint: "M"),
        new("sf:square.and.arrow.up", "Share this forecast…", () => { if (Current is { Forecast: not null } c && !ShareMenu.Text(anchor ?? this, InWords(c))) { _ = Ui.Copy(this, InWords(c)); Toast("Copied the forecast"); } }, Current?.Forecast is not null),
        new("-", "-", null),
        new(Glyph.Settings, "Settings…", ShowSettings, Hint: "⌘,"),
    ], anchor);

    /// <summary>A clicked notification: the place it was about.</summary>
    public void ShowHome() { ShowList(false); ShowPage(0, 0); Activate(); }

    public void ShowSettings()
    {
        TextBlock? sky = null; void OnMotion() { if (sky is not null) sky.Text = SkyText; }
        void Changed() { Save(); ComputeUnits(); Status(); _built.Clear(); if (_listView.IsVisible) RenderList(); ShowPage(_index, 0); }
        _ = SettingsSheet(P.Chosen, l => { _s.Look = l.ToString(); Save(); }, s =>
        {
            void Note(string t) { var n = Ui.Text(t, 12, Skin.SubText, wrap: true); n.Margin = new Thickness(0, 4, 0, 0); s.Children.Add(n); }
            void Chips(string title, string[] labels, string[] values, string current, Action<string> set) { s.Children.Add(SettingsCaption(title)); var c = new ChoiceChips(labels, Math.Max(0, Array.IndexOf(values, current))); c.SelectionChanged += i => { set(values[i]); Changed(); }; s.Children.Add(c); }
            Note("For the list of places, menus and the radar map; forecasts always follow the sky.");
            Chips("Temperature", ["Automatic", "°C", "°F"], Temps, _s.Temperature, v => _s.Temperature = v);
            Chips("Wind", ["Automatic", "km/h", "mph", "m/s", "knots"], Winds, _s.Wind, v => _s.Wind = v);
            Chips("Air pressure", ["Automatic", "hPa", "mbar", "mmHg", "inHg", "kPa"], Pressures, _s.Pressure, v => _s.Pressure = v);
            Chips("Precipitation", ["Automatic", "mm", "inches"], Precips, _s.Precipitation, v => _s.Precipitation = v);
            s.Children.Add(SettingsCaption("Your location"));
            string[] ways = ["Off", "This Mac's location", "From my connection"]; var where = new ChoiceChips(ways, !_s.UseCurrentLocation ? 0 : _s.PreciseLocation ? 1 : 2);
            where.SelectionChanged += i => { if (i > 0) { _ = UseMyLocation(i == 1); return; } _s.UseCurrentLocation = false; _s.LastCurrent = null; Forget("current"); var c = Current; LoadPages(); _index = Math.Max(0, _pages.IndexOf(c!)); Changed(); };
            s.Children.Add(where);
            Note("A page for where this Mac is, first in the list. “This Mac's location” asks macOS and sends the place rounded to about a kilometre to the weather service; “From my connection” asks ipwho.is which town your internet connection is in. Typing a town works without either.");
            s.Children.Add(SettingsCaption("Notifications"));
            WatchSettings(s);
            s.Children.Add(SettingsCaption("Sky"));
            s.Children.Add(SwitchRow("Moving sky", "Rain, snow, clouds, fog, lightning and stars move behind the whole window while Weather is in front.", _s.Effects, v => { _s.Effects = v; Save(); ApplySky(); }));
            sky = Ui.Text(SkyText, 12, Skin.SubText, wrap: true); sky.Margin = new Thickness(0, 6, 0, 0); s.Children.Add(sky); _sky.MotionChanged += OnMotion; sky.DetachedFromVisualTree += (_, _) => { _sky.MotionChanged -= OnMotion; sky = null; };
        });
    }
    string SkyText => _sky.Front.Motion.Describe();

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen || FocusManager?.GetFocusedElement() is TextBox) return;
        if (Bar.Handle(e)) return;
        bool pages = !_listView.IsVisible; var sv = (pages ? _pageHost : _listView).Children.OfType<ScrollViewer>().FirstOrDefault();
        void By(double dy) => sv?.ScrollToVerticalOffset(sv.Offset.Y + dy);
        if (e.KeyModifiers != KeyModifiers.None) return; e.Handled = true;
        switch (e.Key)
        {
            case Key.Left or Key.PageUp when pages: Go(-1); break;
            case Key.Right or Key.PageDown when pages: Go(1); break;
            case Key.Down: By(60); break;
            case Key.Up: By(-60); break;
            case Key.Home: sv?.ScrollToTop(); break;
            case Key.End: sv?.ScrollToBottom(); break;
            case Key.F5: RefreshNow(); break;
            case Key.L: ShowList(pages); break;
            case Key.M: OpenRadar(); break;
            case Key.Escape when !pages: ShowList(false); break;
            case >= Key.D1 and <= Key.D9 when e.Key - Key.D1 < _pages.Count: ShowList(false); ShowPage(e.Key - Key.D1, 0); break;
            default: e.Handled = false; break;
        }
    }

    void OpenRadar()
    {
        var e = Current;
        if (e is null || !double.IsFinite(e.Loc.Latitude)) { Toast("Add a place first"); return; }
        if (_maps.FirstOrDefault(m => m.Place == e.Loc.Id) is { } open) { open.Activate(); return; }
        var w = new RadarWindow(e.Loc, P.Chosen, _units); _maps.Add(w); w.Closed += (_, _) => _maps.Remove(w);
        if (MacApp.Headless) w.Show(); else w.Show(this);
    }
    internal RadarWindow? Map => _maps.LastOrDefault();
}
