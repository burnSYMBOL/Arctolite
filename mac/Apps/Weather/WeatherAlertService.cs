using System.Net;
using System.Net.Http;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Weather;

/// <summary>A place's official alerts as last downloaded (kept with the forecast cache).</summary>
sealed class AlertCache
{
    public List<WeatherAlert> Alerts { get; set; } = new();
    public AlertSource Source { get; set; }
    public DateTimeOffset Fetched { get; set; }
    /// <summary>Why there are none to show ("not available for this country"), or null.</summary>
    public string? Note { get; set; }
    /// <summary>Whom to credit when <see cref="Source"/> doesn't say (Europe).</summary>
    public string? Credit { get; set; }
    /// <summary>MeteoAlarm: the country, and its warnings for areas that aren't (or may not be) this place's.</summary>
    public string? Country { get; set; }
    public List<AreaWarning> Elsewhere { get; set; } = new();
}

/// <summary>Alert ids already announced with a notification.</summary>
sealed class NotifiedAlerts
{
    public List<string> Ids { get; set; } = new();
    /// <summary>Per place: until when rain has been announced.</summary>
    public Dictionary<string, DateTimeOffset> Rain { get; set; } = new();
}

/// <summary>
/// Downloads official severe-weather alerts (US National Weather Service, Environment Canada: <see cref="AlertFeeds"/>; Europe:
/// <see cref="EuropeAlerts"/>) and announces new Severe/Extreme ones for the chosen places as notifications of macOS. Only
/// the coordinates are sent, with a generic app User-Agent (the NWS requires one).
/// </summary>
static class WeatherAlertService
{
    public const string Unsupported = "Official weather alerts aren't available for this country.";

    static readonly HttpClient Http = CreateHttp();

    static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(45) }; // (a country's feed can be two megabytes)
        h.DefaultRequestHeaders.UserAgent.ParseAdd(AlertFeeds.UserAgent);
        h.DefaultRequestHeaders.Accept.ParseAdd("application/geo+json");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return h;
    }

    /// <summary>For the checks: answers instead of the internet.</summary>
    internal static Func<string, Task<string>>? Pretend { get; set; }
    static async Task<(HttpStatusCode, string)> Get(string url, CancellationToken ct)
    {
        if (Pretend is { } p) return (HttpStatusCode.OK, await p(url)); if (Mac.Quiet) throw new HttpRequestException("offline");
        using var r = await Http.GetAsync(url, ct); return (r.StatusCode, await r.Content.ReadAsStringAsync(ct));
    }

    /// <summary>The alerts in force for a place. Throws on connection problems (the caller keeps the old list).</summary>
    public static async Task<AlertCache> FetchAsync(double lat, double lon, string? detail, IReadOnlyList<string>? names = null, bool picked = false, bool asked = false, CancellationToken ct = default)
    {
        if (await Europe(lat, lon, EuropeAlerts.CountryOf(detail), names ?? [], picked, asked, ct) is { } eu) return eu;
        var source = AlertFeeds.SourceFor(lat, lon, detail);
        if (source == AlertSource.NationalWeatherService)
        {
            var (status, text) = await Get(AlertFeeds.NwsUrl(lat, lon), ct);
            if ((int)status is >= 200 and < 300)
                return new AlertCache { Alerts = AlertFeeds.ParseNws(text), Source = source, Fetched = DateTimeOffset.UtcNow };
            // 400 "out of bounds": not in the US after all (a place found by coordinates only).
            if (status != HttpStatusCode.BadRequest) throw new HttpRequestException("Weather alerts: the service answered " + (int)status, null, status);
            source = AlertFeeds.MaybeCanada(lat, lon) ? AlertSource.EnvironmentCanada : AlertSource.None;
        }
        if (source == AlertSource.EnvironmentCanada)
        {
            var (status, json) = await Get(AlertFeeds.EcccUrl(lat, lon), ct);
            if ((int)status is < 200 or >= 300) throw new HttpRequestException("Weather alerts: the service answered " + (int)status, null, status);
            return new AlertCache { Alerts = AlertFeeds.ParseEccc(json, lat, lon), Source = source, Fetched = DateTimeOffset.UtcNow };
        }
        return new AlertCache { Source = AlertSource.None, Fetched = DateTimeOffset.UtcNow, Note = Unsupported };
    }

    static readonly Dictionary<string, (DateTimeOffset At, Task<List<EuropeAlerts.Warning>> All)> Countries = new();
    /// <summary>The checks: as if the app had just been started.</summary>
    internal static void Forget() => Countries.Clear();
    static async Task<AlertCache?> Europe(double lat, double lon, string country, IReadOnlyList<string> names, bool picked, bool asked, CancellationToken ct)
    {
        async Task<string> Text(string url) { var (status, text) = await Get(url, ct); return (int)status is >= 200 and < 300 ? text : throw new HttpRequestException("Weather alerts: the service answered " + (int)status, null, status); }
        if (EuropeAlerts.Germany(country)) return new AlertCache { Alerts = EuropeAlerts.ParseGerman(await Text(EuropeAlerts.GermanUrl(lat, lon))), Credit = EuropeAlerts.GermanCredit, Fetched = DateTimeOffset.UtcNow };
        if (EuropeAlerts.Norway(country)) return new AlertCache { Alerts = EuropeAlerts.ParseNorway(await Text(EuropeAlerts.NorwayUrl(lat, lon))), Credit = EuropeAlerts.NorwayCredit, Fetched = DateTimeOffset.UtcNow };
        if (EuropeAlerts.Feed(country) is not { } feed) return null;
        // One download serves every place in the country, for half an hour (five minutes when somebody asks for a refresh).
        if (!Countries.TryGetValue(feed, out var c) || c.All.IsFaulted || c.All.IsCanceled || DateTimeOffset.UtcNow - c.At > TimeSpan.FromMinutes(asked ? 5 : 30))
            Countries[feed] = c = (DateTimeOffset.UtcNow, Task.Run(async () => EuropeAlerts.ParseMeteo(await Text(feed), DateTimeOffset.UtcNow)));
        var all = await c.All; var (here, known) = EuropeAlerts.For(all, lat, lon, names, picked);
        var a = new AlertCache { Alerts = here, Credit = EuropeAlerts.MeteoCredit, Country = country, Fetched = DateTimeOffset.UtcNow };
        if (!known) a.Elsewhere = [.. all.Where(w => w.Shapes.Count == 0).SelectMany(w => w.Areas.Select(x => new AreaWarning { Area = x, Event = w.Alert.Event, Severity = w.Alert.Severity })).GroupBy(x => x.Area).Select(g => g.MaxBy(x => x.Severity)!).OrderBy(x => x.Area, StringComparer.CurrentCulture).Take(400)];
        return a;
    }

    public static string Credit(AlertCache c) => c.Credit ?? Credit(c.Source);
    public static string Credit(AlertSource s) => s switch
    {
        AlertSource.NationalWeatherService => AlertFeeds.NwsCredit,
        AlertSource.EnvironmentCanada => AlertFeeds.EcccCredit,
        _ => "",
    };

    /// <summary>Severity colour (Extreme purple-red, Severe red, Moderate orange, Minor yellow).</summary>
    public static Color Colour(AlertSeverity s) => s switch
    {
        AlertSeverity.Extreme => Color.FromRgb(0xC2, 0x18, 0x5B),
        AlertSeverity.Severe => Color.FromRgb(0xE5, 0x39, 0x35),
        AlertSeverity.Moderate => Color.FromRgb(0xF5, 0x7C, 0x00),
        AlertSeverity.Minor => Color.FromRgb(0xF9, 0xA8, 0x25),
        _ => Color.FromRgb(0x75, 0x75, 0x75),
    };

    /// <summary>
    /// Notifications for Severe and Extreme alerts at the home place not announced before (UI thread). The
    /// announced ids are kept in their own file, so none comes twice.
    /// </summary>
    public static void Announce(string place, IEnumerable<WeatherAlert> alerts)
    {
        try
        {
            var store = AppHost.Load<NotifiedAlerts>(WeatherApp.Info, "alerts-notified.json");
            var seen = new HashSet<string>(store.Ids);
            var fresh = AlertFeeds.NewSevere(AlertFeeds.Current(alerts, DateTimeOffset.UtcNow), seen);
            if (fresh.Count == 0) return;
            store.Ids = store.Ids.Concat(fresh.Select(a => a.Id)).TakeLast(60).ToList();
            AppHost.Save(WeatherApp.Info, store, "alerts-notified.json");
            foreach (var a in fresh.Take(3))
            {
                var body = a.Headline.Length > 0 ? a.Headline : a.Description;
                Tell("alert-" + a.Id, a.Event + " · " + place, body.Length > 220 ? body[..220] + "…" : body);
            }
        }
        catch (Exception ex) { Log.Info("Weather alert notification: " + ex.Message); }
    }

    /// <summary>"Rain in about 30 minutes", once for each spell of rain.</summary>
    public static void AnnounceRain(string id, string place, string text)
    {
        try
        {
            var store = AppHost.Load<NotifiedAlerts>(WeatherApp.Info, "alerts-notified.json"); var now = DateTimeOffset.UtcNow; if (store.Rain.TryGetValue(id, out var until) && until > now) return;
            foreach (var over in store.Rain.Where(r => r.Value <= now).Select(r => r.Key).ToList()) store.Rain.Remove(over); store.Rain[id] = now.AddHours(3); AppHost.Save(WeatherApp.Info, store, "alerts-notified.json"); Tell("rain-" + id, place, text);
        }
        catch (Exception ex) { Log.Info("Rain notification: " + ex.Message); }
    }

    /// <summary>What was handed to macOS (for the checks, which show nothing).</summary>
    internal static List<(string Id, string Title, string Text)> Told { get; } = [];
    static void Tell(string id, string title, string text)
    {
        Told.Add((id, title, text)); if (Told.Count > 60) Told.RemoveAt(0);
        // macOS shows it in two seconds; nothing is left waiting.
        Notices.Set([.. Notices.Placed.Values, new Notice(id, DateTime.Now.AddSeconds(2), title, text) { Moment = true }]);
    }
}
