using System.Net;
using System.Net.Http;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Weather;

/// <summary>A place's official alerts as last downloaded (kept with the forecast cache).</summary>
sealed class AlertCache
{
    public List<WeatherAlert> Alerts { get; set; } = new();
    public AlertSource Source { get; set; }
    public DateTimeOffset Fetched { get; set; }
    /// <summary>Why there are none to show ("not available for this country"), or null.</summary>
    public string? Note { get; set; }
}

/// <summary>Alert ids already announced with a Windows notification (shared by the app and the launcher's background check).</summary>
sealed class NotifiedAlerts
{
    public List<string> Ids { get; set; } = new();
}

/// <summary>
/// Downloads official severe-weather alerts (US National Weather Service, Environment Canada; see
/// <see cref="AlertFeeds"/>) and announces new Severe/Extreme ones for the home place as Windows notifications. Only
/// the coordinates are sent, with a generic app User-Agent (the NWS requires one).
/// </summary>
static class WeatherAlertService
{
    public const string Unsupported = "Official weather alerts are available for the United States and Canada only.";

    static readonly HttpClient Http = CreateHttp();

    static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(AlertFeeds.UserAgent);
        h.DefaultRequestHeaders.Accept.ParseAdd("application/geo+json");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return h;
    }

    /// <summary>The alerts in force for a place. Throws on connection problems (the caller keeps the old list).</summary>
    public static async Task<AlertCache> FetchAsync(double lat, double lon, string? detail, CancellationToken ct = default)
    {
        var source = AlertFeeds.SourceFor(lat, lon, detail);
        if (source == AlertSource.NationalWeatherService)
        {
            using var r = await Http.GetAsync(AlertFeeds.NwsUrl(lat, lon), ct);
            if (r.IsSuccessStatusCode)
                return new AlertCache { Alerts = AlertFeeds.ParseNws(await r.Content.ReadAsStringAsync(ct)), Source = source, Fetched = DateTimeOffset.UtcNow };
            // 400 "out of bounds": not in the US after all (a place found by coordinates only).
            if (r.StatusCode != HttpStatusCode.BadRequest) throw new HttpRequestException("Weather alerts: the service answered " + (int)r.StatusCode, null, r.StatusCode);
            source = AlertFeeds.MaybeCanada(lat, lon) ? AlertSource.EnvironmentCanada : AlertSource.None;
        }
        if (source == AlertSource.EnvironmentCanada)
        {
            var json = await Http.GetStringAsync(AlertFeeds.EcccUrl(lat, lon), ct);
            return new AlertCache { Alerts = AlertFeeds.ParseEccc(json, lat, lon), Source = source, Fetched = DateTimeOffset.UtcNow };
        }
        return new AlertCache { Source = AlertSource.None, Fetched = DateTimeOffset.UtcNow, Note = Unsupported };
    }

    public static string Credit(AlertSource s) => s switch
    {
        AlertSource.NationalWeatherService => AlertFeeds.NwsCredit,
        AlertSource.EnvironmentCanada => AlertFeeds.EcccCredit,
        _ => "",
    };

    /// <summary>Severity colour (Extreme purple-red, Severe red, Moderate orange, Minor yellow).</summary>
    public static System.Windows.Media.Color Colour(AlertSeverity s) => s switch
    {
        AlertSeverity.Extreme => System.Windows.Media.Color.FromRgb(0xC2, 0x18, 0x5B),
        AlertSeverity.Severe => System.Windows.Media.Color.FromRgb(0xE5, 0x39, 0x35),
        AlertSeverity.Moderate => System.Windows.Media.Color.FromRgb(0xF5, 0x7C, 0x00),
        AlertSeverity.Minor => System.Windows.Media.Color.FromRgb(0xF9, 0xA8, 0x25),
        _ => System.Windows.Media.Color.FromRgb(0x75, 0x75, 0x75),
    };

    /// <summary>
    /// Windows notifications for Severe and Extreme alerts at the home place not announced before (UI thread). The
    /// announced ids are kept in their own file, so the app and the launcher's background check never repeat one.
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
                var launch = AppNotifier.Scheme(WeatherApp.Info) + ":alerts";
                var body = a.Headline.Length > 0 ? a.Headline : a.Description;
                if (body.Length > 220) body = body[..220] + "…";
                var xml = "<toast activationType=\"protocol\" launch=\"" + AppNotifier.X(launch) + "\" scenario=\"" + (a.Severity == AlertSeverity.Extreme ? "urgent" : "default") + "\"><visual><binding template=\"ToastGeneric\">"
                    + "<text>" + AppNotifier.X(a.Event + " · " + place) + "</text><text>" + AppNotifier.X(body) + "</text>"
                    + "</binding></visual></toast>";
                AppNotifier.Show(WeatherApp.Info, "alerts", AppNotifier.TagFor(a.Id, DateTime.MinValue, ""), xml);
            }
        }
        catch (Exception ex) { Log.Info("Weather alert notification: " + ex.Message); }
    }

    static DateTime _lastBackground;
    static bool _backgroundBusy;

    /// <summary>
    /// The launcher's weather refresh calls this (at most every 10 minutes): checks the home place (Arctolite Weather's
    /// first page — My Location or the first city) for new severe alerts, even while the Weather app is closed.
    /// </summary>
    public static async Task CheckHomeInBackground()
    {
        if (_backgroundBusy || (DateTime.UtcNow - _lastBackground).TotalMinutes < 10) return;
        _backgroundBusy = true;
        _lastBackground = DateTime.UtcNow;
        try
        {
            if (!Brand.HasCompanions || WeatherWindow.AnyOpen) return; // the open app checks on its own
            var s = AppHost.Load<WeatherSettings>(WeatherApp.Info);
            if (!s.AlertNotifications) return;
            var home = s.UseCurrentLocation ? s.LastCurrent : s.Locations.FirstOrDefault();
            if (home is null || !double.IsFinite(home.Latitude) || !double.IsFinite(home.Longitude)) return;
            if (AlertFeeds.SourceFor(home.Latitude, home.Longitude, home.Detail) == AlertSource.None) return;
            var c = await FetchAsync(home.Latitude, home.Longitude, home.Detail);
            Announce(home.Name, c.Alerts);
        }
        catch (Exception ex) { Log.Info("Weather alerts (background): " + ex.Message); }
        finally { _backgroundBusy = false; }
    }
}
