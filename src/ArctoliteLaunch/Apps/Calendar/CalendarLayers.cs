using System.Globalization;
using System.IO;
using System.Text.Json;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;
using Arctolite.UI.Apps.Almanac;

namespace Arctolite.UI.Apps.Calendar;

/// <summary>A layer's switch and colour (null colour: the layer's own).</summary>
public sealed class LayerPref
{
    public bool On { get; set; }
    public string? Color { get; set; }
}

/// <summary>
/// Arctolite Calendar's Sky &amp; Earth layers: read-only "calendars" computed on the PC (holidays, the Moon, the Sun,
/// planets, eclipses, meteor showers, seasons) or downloaded and cached (tides from NOAA, climate normals from
/// Open-Meteo, holidays for countries without built-in rules from Nager.Date). The place is Arctolite Almanac's
/// (which follows Arctolite Weather's unless one is chosen in Almanac).
/// </summary>
public static class CalendarLayers
{
    public const string Prefix = "layer:";
    public static readonly CalendarLayer[] All = Enum.GetValues<CalendarLayer>();
    static CalendarSettings S => CalendarApp.Settings;
    static string Dir => Path.Combine(AppHost.DataDir(CalendarApp.Info), "layers");

    // ───────── switches and colours ─────────

    public static LayerPref Pref(CalendarLayer l)
    {
        var key = l.ToString();
        if (!S.Layers.TryGetValue(key, out var p)) S.Layers[key] = p = new LayerPref { On = SkyEarthLayers.DefaultOn(l) };
        return p;
    }

    public static bool IsOn(CalendarLayer l) => Pref(l).On;
    public static string Color(CalendarLayer l) => Pref(l).Color ?? SkyEarthLayers.DefaultColor(l);

    public static void Set(CalendarLayer l, bool? on = null, string? color = null)
    {
        var p = Pref(l);
        if (on is { } o) p.On = o;
        if (color is not null) p.Color = color;
        Invalidate();
        CalendarApp.SaveSettings();
        CalendarApp.NotifyChanged();
    }

    public static bool IsLayer(string calendarId) => calendarId.StartsWith(Prefix, StringComparison.Ordinal);

    public static CalendarLayer? LayerOf(string calendarId) =>
        IsLayer(calendarId) && Enum.TryParse<CalendarLayer>(calendarId[Prefix.Length..], out var l) ? l : null;

    static readonly Dictionary<CalendarLayer, CalendarInfo> Infos = new();

    /// <summary>A layer as a (never saved) calendar, so events, colours and details work as for any calendar.</summary>
    public static CalendarInfo? Info(string calendarId)
    {
        if (LayerOf(calendarId) is not { } l) return null;
        if (!Infos.TryGetValue(l, out var c)) Infos[l] = c = new CalendarInfo { Id = Prefix + l, Kind = CalendarKind.Layer };
        c.Name = SkyEarthLayers.Name(l);
        c.Color = Color(l);
        c.Visible = IsOn(l);
        return c;
    }

    // ───────── where and which holidays ─────────

    public static AlmanacPlace? Place
    {
        get { try { return AlmanacApp.Place(); } catch (Exception ex) { Log.Info("Calendar layers: place: " + ex.Message); return null; } }
    }

    public static string Country => string.IsNullOrWhiteSpace(S.HolidayCountry) ? Holidays.DefaultCountry() : S.HolidayCountry!.ToUpperInvariant();

    public static bool Fahrenheit => !RegionInfo.CurrentRegion.IsMetric;

    public static LayerContext Context()
    {
        var place = Place;
        var country = Country;
        var tides = _tides;
        return new LayerContext
        {
            Place = place?.Point, PlaceName = place?.Name ?? "", Tz = TimeZoneInfo.Local, Country = country, Region = S.HolidayRegion,
            Observances = S.HolidayObservances, OnlineHolidays = y => OnlineHolidays(country, y),
            Tides = tides?.Events, TideStationName = tides?.Station.Name,
        };
    }

    // ───────── the items, cached by month ─────────

    static readonly Dictionary<(CalendarLayer, int, int, LayerDetail), List<Occurrence>> Cache = new();
    static string _cacheKey = "";

    public static void Invalidate() => Cache.Clear();

    static string Key(LayerContext c) =>
        $"{c.Place?.Latitude:0.###},{c.Place?.Longitude:0.###}|{c.Country}|{c.Region}|{c.Observances}|{c.Tides?.Count}|{OnlineCount}|{TimeZoneInfo.Local.Id}|{CultureInfo.CurrentCulture.Name}";

    /// <summary>The layers' occurrences in a range (local time). The year view only shows holidays and eclipses.</summary>
    public static List<Occurrence> Occurrences(DateTime from, DateTime to, LayerDetail detail)
    {
        var result = new List<Occurrence>();
        if (!All.Any(IsOn)) return result;
        var ctx = Context();
        var key = Key(ctx);
        if (key != _cacheKey) { Cache.Clear(); _cacheKey = key; }
        foreach (var l in All)
        {
            if (!IsOn(l) || l == CalendarLayer.WeatherHistory) continue;
            if (detail == LayerDetail.Year && l is not (CalendarLayer.Holidays or CalendarLayer.Eclipses)) continue;
            for (var m = new DateTime(from.Year, from.Month, 1); m < to; m = m.AddMonths(1))
            {
                var ck = (l, m.Year, m.Month, detail);
                if (!Cache.TryGetValue(ck, out var items))
                {
                    try
                    {
                        items = SkyEarthLayers.Build(l, DateOnly.FromDateTime(m), DateOnly.FromDateTime(m.AddMonths(1)), ctx, detail).Select(ToOccurrence).ToList();
                    }
                    catch (Exception ex) { Log.Warn($"Calendar layer {l}: " + ex.Message); items = new(); }
                    Cache[ck] = items;
                }
                result.AddRange(items.Where(o => o.Start < to && (o.End > from || o.End == o.Start && o.Start >= from)));
            }
        }
        _ = EnsureOnline(from, to);
        return result;
    }

    static Occurrence ToOccurrence(LayerItem i)
    {
        var e = new CalEvent
        {
            Uid = Prefix + i.Key, CalendarId = Prefix + i.Layer, Title = i.Title, Notes = i.Notes, AllDay = i.AllDay, Start = i.Start, End = i.End,
            ModifiedUtc = DateTime.UtcNow,
        };
        return new Occurrence(e, i.Start, i.End, i.Start);
    }

    /// <summary>The principal moon phases on the days of a range (for the small moons in day cells; empty when the Moon layer is off).</summary>
    public static Dictionary<DateOnly, (MoonPhase Phase, DateTime LocalTime)> MoonDays(DateTime from, DateTime to)
    {
        if (!IsOn(CalendarLayer.Moon)) return new();
        try { return SkyEarthLayers.PhaseDays(DateOnly.FromDateTime(from), DateOnly.FromDateTime(to), TimeZoneInfo.Local); }
        catch (Exception ex) { Log.Warn("Calendar moon days: " + ex.Message); return new(); }
    }

    // ───────── downloads (cached on disk) ─────────

    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    static readonly HashSet<string> Tried = new();
    static bool _busy;
    static (DateTime, DateTime)? _pending;

    /// <summary>"Downloading…", an error, or "" (the info panel and the layer sheet show it).</summary>
    public static string HolidayStatus { get; private set; } = "";
    public static string TideStatus { get; private set; } = "";
    public static string ClimateStatus { get; private set; } = "";

    static T? ReadCache<T>(string file, TimeSpan? maxAge = null) where T : class
    {
        try
        {
            var path = Path.Combine(Dir, file);
            if (!File.Exists(path)) return null;
            if (maxAge is { } age && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > age) return null;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json);
        }
        catch (Exception ex) { Log.Info("Calendar cache " + file + ": " + ex.Message); return null; }
    }

    static void WriteCache<T>(string file, T value)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var path = Path.Combine(Dir, file);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(value, Json));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception ex) { Log.Info("Calendar cache " + file + ": " + ex.Message); }
    }

    /// <summary>Starts the downloads the visible range needs (once each per session); redraws when something arrives.</summary>
    public static async Task EnsureOnline(DateTime from, DateTime to)
    {
        if (_busy) { _pending = (from, to); return; }
        _busy = true;
        bool changed = false;
        try
        {
          while (true)
          {
            if (IsOn(CalendarLayer.Holidays) && !Holidays.HasRules(Country))
                for (int y = from.Year; y <= to.AddDays(-1).Year && y <= from.Year + 3; y++) changed |= await LoadHolidays(Country, y);
            // Tides only for what's on screen (a day, week or month), not for a year view or a search.
            if (IsOn(CalendarLayer.Tides) && (to - from).TotalDays <= 45 && Place is { } p) changed |= await LoadTides(p, DateOnly.FromDateTime(from), DateOnly.FromDateTime(to));
            if (IsOn(CalendarLayer.WeatherHistory) && Place is { } q) changed |= await LoadClimate(q) is not null && _climateFresh;
            // A range asked for while this was downloading (the user moved on to another month).
            if (_pending is not { } next) break;
            (from, to) = next;
            _pending = null;
          }
        }
        catch (Exception ex) { Log.Info("Calendar layers: " + ex.Message); }
        finally { _busy = false; }
        if (changed) { Invalidate(); CalendarApp.NotifyChanged(); }
    }

    // Holidays (Nager.Date) for countries without rules.

    sealed class HolidayRow { public DateOnly Date { get; set; } public string Name { get; set; } = ""; public HolidayKind Kind { get; set; } public string? Note { get; set; } }
    static readonly Dictionary<(string, int), IReadOnlyList<Holiday>> Online = new();
    static int OnlineCount => Online.Count;

    public static IReadOnlyList<Holiday>? OnlineHolidays(string country, int year)
    {
        if (Online.TryGetValue((country, year), out var l)) return l;
        var rows = ReadCache<List<HolidayRow>>($"holidays-{country}-{year}.json");
        if (rows is null) return null;
        return Online[(country, year)] = rows.Select(r => new Holiday(r.Date, r.Name, r.Kind, null, r.Note)).ToList();
    }

    static async Task<bool> LoadHolidays(string country, int year)
    {
        var file = $"holidays-{country}-{year}.json";
        if (!Tried.Add("hol:" + country + year)) return false; // once per session (a saved copy is used meanwhile)
        bool have = OnlineHolidays(country, year) is not null;
        bool stale = have && ReadCache<List<HolidayRow>>(file, TimeSpan.FromDays(60)) is null;
        if (have && !stale) return false;
        try
        {
            HolidayStatus = "Downloading holidays…";
            var json = await WeatherService.GetTextAsync(NagerDate.Url(country, year));
            var list = NagerDate.Parse(json);
            WriteCache(file, list.Select(h => new HolidayRow { Date = h.Date, Name = h.Name, Kind = h.Kind, Note = h.Note }).ToList());
            Online[(country, year)] = list;
            HolidayStatus = $"{Holidays.CountryName(country)}: from Nager.Date";
            return true;
        }
        catch (Exception ex)
        {
            HolidayStatus = have ? "Couldn't refresh (showing the saved copy)" : $"No holidays for {Holidays.CountryName(country)}: " +
                (ex is System.Net.Http.HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.NoContent } ? "Nager.Date doesn't cover this country." : "couldn't download them (offline?).");
            return false;
        }
    }

    /// <summary>Downloads a country's holidays again (the layer sheet's Refresh); built-in countries need nothing.</summary>
    public static async Task RefreshHolidays(int year)
    {
        if (Holidays.HasRules(Country)) { HolidayStatus = "Computed on this PC (no download needed)"; return; }
        Tried.RemoveWhere(t => t.StartsWith("hol:", StringComparison.Ordinal));
        try { File.Delete(Path.Combine(Dir, $"holidays-{Country}-{year}.json")); } catch { }
        Online.Remove((Country, year));
        await LoadHolidays(Country, year);
        Invalidate();
        CalendarApp.NotifyChanged();
    }

    // Tides (NOAA CO-OPS).

    sealed record TideSet(TideStation Station, double Km, List<TideEvent> Events);
    static TideSet? _tides;
    static (double, double)? _tidePlace;
    static List<TideStation>? _stations;
    static readonly HashSet<string> LoadedTides = new();
    sealed class TideBlock { public List<TideEvent> Events { get; set; } = new(); }

    public static (TideStation Station, double Km)? TideStationNear(GeoPoint p) => _stations is null ? null : NoaaTides.Nearest(_stations, p.Latitude, p.Longitude);

    static async Task<bool> LoadTides(AlmanacPlace place, DateOnly from, DateOnly to)
    {
        if (_stations is null)
        {
            _stations = ReadCache<List<TideStation>>("tide-stations.json", TimeSpan.FromDays(90));
            if (_stations is null)
            {
                if (!Tried.Add("stations")) return false;
                try
                {
                    TideStatus = "Finding the nearest tide station…";
                    _stations = NoaaTides.ParseStations(await WeatherService.GetTextAsync(NoaaTides.StationsUrl));
                    WriteCache("tide-stations.json", _stations);
                }
                catch (Exception ex)
                {
                    _stations = ReadCache<List<TideStation>>("tide-stations.json"); // an old copy is better than none
                    TideStatus = "Couldn't reach NOAA (offline?) " + ex.Message;
                    if (_stations is null) return false;
                }
            }
        }
        var near = NoaaTides.Nearest(_stations, place.Point.Latitude, place.Point.Longitude);
        if (near is not { } n)
        {
            TideStatus = "Tides aren't available here: they come from NOAA, which covers US coasts (within 50 km of one of its stations).";
            bool had = _tides is not null;
            _tides = null;
            return had;
        }
        if (_tidePlace != (place.Point.Latitude, place.Point.Longitude) || _tides?.Station.Id != n.Station.Id)
        {
            _tides = new TideSet(n.Station, n.Km, new List<TideEvent>());
            LoadedTides.Clear();
            _tidePlace = (place.Point.Latitude, place.Point.Longitude);
        }
        bool changed = false;
        // One block per month (a day either side), cached for a month; past months keep their copy.
        for (var m = new DateOnly(from.Year, from.Month, 1); m < to; m = m.AddMonths(1))
        {
            var file = $"tides-{n.Station.Id}-{m:yyyyMM}.json";
            if (LoadedTides.Contains(file)) continue;
            var block = ReadCache<TideBlock>(file, TimeSpan.FromDays(31)) ?? ReadCache<TideBlock>(file);
            bool fresh = block is not null && ReadCache<TideBlock>(file, TimeSpan.FromDays(31)) is not null;
            if (!fresh && Tried.Add("tide:" + file))
            {
                try
                {
                    var json = await WeatherService.GetTextAsync(NoaaTides.PredictionsUrl(n.Station.Id, m.AddDays(-1), DateTime.DaysInMonth(m.Year, m.Month) + 2));
                    block = new TideBlock { Events = NoaaTides.ParsePredictions(json) };
                    WriteCache(file, block);
                }
                catch (Exception ex) { TideStatus = "Couldn't download tides: " + ex.Message; }
            }
            if (block is null) continue;
            LoadedTides.Add(file);
            var before = _tides!.Events.Count;
            foreach (var e in block.Events)
                if (!_tides.Events.Any(x => x.Utc == e.Utc)) _tides.Events.Add(e);
            if (_tides.Events.Count != before) { changed = true; _tides.Events.Sort((a, b) => a.Utc.CompareTo(b.Utc)); }
        }
        TideStatus = $"{n.Station.Name}{(n.Station.State.Length > 0 ? ", " + n.Station.State : "")} ({n.Km:0} km away) · NOAA predictions";
        return changed;
    }

    public static IReadOnlyList<TideEvent> TidesOn(DateTime day)
    {
        if (_tides is null) return Array.Empty<TideEvent>();
        var from = day.Date.ToUniversalTime();
        var to = day.Date.AddDays(1).ToUniversalTime();
        return _tides.Events.Where(t => t.Utc >= from && t.Utc < to).ToList();
    }

    // Climate normals (Open-Meteo historical weather).

    static ClimateNormals? _climate;
    static bool _climateFresh;
    static string ClimateFile(GeoPoint p) => FormattableString.Invariant($"climate-{p.Latitude:0.00}_{p.Longitude:0.00}.json");

    public static ClimateNormals? Climate(GeoPoint p)
    {
        if (_climate is { } c && Math.Abs(c.Latitude - p.Latitude) < 0.3 && Math.Abs(c.Longitude - p.Longitude) < 0.3) return c;
        var cached = ReadCache<ClimateNormals>(ClimateFile(p));
        if (cached is not null) _climate = cached;
        return cached;
    }

    public static async Task<ClimateNormals?> LoadClimate(AlmanacPlace place)
    {
        _climateFresh = false;
        if (Climate(place.Point) is { } have) return have;
        if (!Tried.Add("climate:" + ClimateFile(place.Point))) return null;
        try
        {
            ClimateStatus = "Downloading 30 years of weather…";
            var json = await WeatherService.GetTextAsync(ClimateHistory.Url(place.Point.Latitude, place.Point.Longitude));
            var n = await Task.Run(() => ClimateHistory.Parse(json));
            WriteCache(ClimateFile(place.Point), n);
            _climate = n;
            _climateFresh = true;
            ClimateStatus = "";
            if (double.IsFinite(n.ElevationM)) { S.ElevationM = n.ElevationM; S.ElevationPlace = PlaceKey(place.Point); CalendarApp.SaveSettings(); }
            return n;
        }
        catch (Exception ex) { ClimateStatus = "Couldn't download the climate averages (offline?)"; Log.Info("Climate: " + ex.Message); return null; }
    }

    public static string PlaceKey(GeoPoint p) => FormattableString.Invariant($"{p.Latitude:0.00},{p.Longitude:0.00}");

    /// <summary>A month's normals as text ("Normal high 8° / low 1°"), or null when not downloaded.</summary>
    public static string? NormalsText(int month)
    {
        if (!IsOn(CalendarLayer.WeatherHistory) || Place is not { } p || Climate(p.Point)?.For(month) is not { } m || !double.IsFinite(m.HighC)) return null;
        return $"Normal high {Temp(m.HighC)} / low {Temp(m.LowC)}";
    }

    public static string Temp(double c) => !double.IsFinite(c) ? "—" : Fahrenheit ? $"{c * 9 / 5 + 32:0}°F" : $"{c:0}°C";
    public static string Rain(double mm) => !double.IsFinite(mm) ? "—" : Fahrenheit ? $"{mm / 25.4:0.0} in" : $"{mm:0} mm";
}

/// <summary>
/// The barometer for the Zambretti forecast: Windows' barometer sensor (Windows.Devices.Sensors) when one is
/// connected, its readings logged every 10 minutes (pressure.json, two days kept); otherwise Open-Meteo's
/// sea-level pressure for the place, clearly labelled as a stand-in.
/// </summary>
public static class PressureLog
{
    sealed class Sample { public DateTime Utc { get; set; } public double Hpa { get; set; } }
    static readonly object Gate = new();
    static List<Sample>? _history;
    static global::Windows.Devices.Sensors.Barometer? _sensor;
    static bool _started;
    static string File_ => Path.Combine(AppHost.DataDir(CalendarApp.Info), "pressure.json");

    /// <summary>Looks for a barometer once and starts logging it.</summary>
    public static bool HasBarometer
    {
        get { Start(); return _sensor is not null; }
    }

    public static void Start()
    {
        if (_started) return;
        _started = true;
        try
        {
            _sensor = global::Windows.Devices.Sensors.Barometer.GetDefault();
            if (_sensor is null) return;
            _sensor.ReportInterval = Math.Max(_sensor.MinimumReportInterval, 60_000u);
            _sensor.ReadingChanged += (_, e) => Record(e.Reading.StationPressureInHectopascals);
            if (_sensor.GetCurrentReading() is { } r) Record(r.StationPressureInHectopascals);
        }
        catch (Exception ex) { _sensor = null; Log.Info("Barometer: " + ex.Message); }
    }

    static List<Sample> History()
    {
        if (_history is not null) return _history;
        try { _history = File.Exists(File_) ? JsonSerializer.Deserialize<List<Sample>>(File.ReadAllText(File_)) : null; } catch { }
        return _history ??= new List<Sample>();
    }

    static void Record(double hpa)
    {
        if (!double.IsFinite(hpa) || hpa < 300 || hpa > 1100) return;
        lock (Gate)
        {
            var h = History();
            var now = DateTime.UtcNow;
            if (h.Count > 0 && now - h[^1].Utc < TimeSpan.FromMinutes(10)) return;
            h.Add(new Sample { Utc = now, Hpa = hpa });
            h.RemoveAll(s => now - s.Utc > TimeSpan.FromHours(48));
            try { File.WriteAllText(File_, JsonSerializer.Serialize(h)); } catch (Exception ex) { Log.Info("Barometer log: " + ex.Message); }
        }
    }

    /// <summary>The latest station pressure and the logged history (UTC, hPa).</summary>
    public static List<(DateTime Utc, double Hpa)> Readings()
    {
        Start();
        lock (Gate) return History().Select(s => (s.Utc, s.Hpa)).ToList();
    }

    public sealed record Result(ZambrettiForecast Forecast, string Source, double Change, bool HaveTrend);

    static (DateTime At, List<(DateTime Utc, double Hpa, double WindFrom)> Data, double Elevation)? _openMeteo;
    static DateTime _lastTry;

    /// <summary>
    /// The Zambretti forecast now: from the barometer (with its 3-hour trend once there's enough history; steady
    /// until then) or, without one, Open-Meteo's pressure. Null with a reason when neither is available.
    /// </summary>
    public static async Task<(Result? Result, string Note)> ForecastAsync(AlmanacPlace? place)
    {
        var s = CalendarApp.Settings;
        int month = DateTime.Now.Month;
        bool north = place is null || place.Point.Latitude >= 0;
        double? wind = null;
        if (place is not null)
        {
            // Open-Meteo's recent hours (cached 30 minutes): the stand-in pressure, the wind, and the ground's height.
            if ((_openMeteo is null || DateTime.UtcNow - _openMeteo.Value.At > TimeSpan.FromMinutes(30)) && DateTime.UtcNow - _lastTry > TimeSpan.FromMinutes(5))
            {
                _lastTry = DateTime.UtcNow;
                try
                {
                    var json = await WeatherService.GetTextAsync(ClimateHistory.PressureUrl(place.Point.Latitude, place.Point.Longitude));
                    double elev = double.NaN;
                    using (var doc = JsonDocument.Parse(json))
                        if (doc.RootElement.TryGetProperty("elevation", out var el) && el.ValueKind == JsonValueKind.Number) elev = el.GetDouble();
                    _openMeteo = (DateTime.UtcNow, ClimateHistory.ParsePressure(json, DateTime.UtcNow), elev);
                    if (double.IsFinite(elev)) { s.ElevationM = elev; s.ElevationPlace = CalendarLayers.PlaceKey(place.Point); }
                }
                catch (Exception ex) { Log.Info("Open-Meteo pressure: " + ex.Message); }
            }
            if (_openMeteo?.Data.LastOrDefault() is { } last && double.IsFinite(last.WindFrom)) wind = last.WindFrom;
        }
        if (HasBarometer)
        {
            var r = Readings();
            if (r.Count == 0) return (null, "Waiting for the barometer's first reading…");
            double elev = place is not null && s.ElevationPlace == CalendarLayers.PlaceKey(place.Point) && s.ElevationM is { } e ? e : double.NaN;
            var sea = r.Select(x => (x.Utc, Zambretti.SeaLevel(x.Hpa, elev))).ToList();
            var trend = Zambretti.TrendFrom(sea);
            var f = Zambretti.Forecast(sea[^1].Item2, trend?.Trend ?? PressureTrend.Steady, month, wind, north);
            string src = "Your barometer" + (double.IsFinite(elev) ? $" ({r[^1].Hpa:0.0} hPa at {elev:0} m)" : " (not corrected for altitude: no place height yet)")
                + (trend is null ? " · trend after 3 hours of readings" : "");
            return (new Result(f, src, trend?.Change ?? 0, trend is not null), "");
        }
        if (_openMeteo is { Data.Count: > 0 } om)
        {
            var hist = om.Data.Select(x => (x.Utc, x.Hpa)).ToList();
            var trend = Zambretti.TrendFrom(hist);
            var f = Zambretti.Forecast(hist[^1].Hpa, trend?.Trend ?? PressureTrend.Steady, month, wind, north);
            return (new Result(f, "Stand-in: Open-Meteo's sea-level pressure (no barometer connected)", trend?.Change ?? 0, trend is not null), "");
        }
        return (null, place is null ? "Connect a barometer, or choose a place for Open-Meteo's pressure." : "Connect a barometer (Open-Meteo's pressure couldn't be downloaded).");
    }
}
