using Arctolite.UI;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arctolite.Services;
using Arctolite.UI.Apps.Weather;
using SkiaSharp;

namespace Arctolite.Checks;

/// <summary>Invented answers for every service Weather asks, and a small map server on this Mac. Nothing reaches the internet.</summary>
static class Fake
{
    public static bool Offline, NoAlerts = false; public static readonly ConcurrentQueue<string> Asked = new(); public static int Port; public static readonly ConcurrentBag<string> Map = new();
    static string I(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    public static void Start()
    {
        WeatherService.Pretend = u => Answer(u); WeatherAlertService.Pretend = u => Answer(u); MapGrid.Forget(); RadarPreview.Pretend = Tile; Serve();
        RadarWindow.Home = $"http://127.0.0.1:{Port}/arctolite.invalid/"; RadarWindow.LightTiles = $"http://127.0.0.1:{Port}/light/{{z}}/{{x}}/{{y}}.png"; RadarWindow.DarkTiles = $"http://127.0.0.1:{Port}/dark/{{z}}/{{x}}/{{y}}.png"; WebPane.Library = Path.Combine(AppContext.BaseDirectory, "web", "libarctoliteweb.dylib");
    }

    static async Task<string> Answer(string url)
    {
        Asked.Enqueue(url); await Task.Delay(20); if (Offline) throw new HttpRequestException("offline");
        if (url.Contains("ipwho.is")) return """{"success":true,"city":"Dayton","region":"Ohio","latitude":39.76,"longitude":-84.19}""";
        if (url.Contains("bigdatacloud")) return """{"city":"Lakeview","locality":"x","principalSubdivision":"Ohio","countryName":"United States of America (the)"}""";
        if (url.Contains("geocoding-api")) return url.Contains("zzz") ? "{}" : """{"results":[{"name":"Reykjavik","latitude":64.1,"longitude":-21.9,"admin1":"Capital Region","admin2":"Reykjavíkurborg","country":"Iceland","country_code":"IS"},{"name":"Reykjavik Harbour","latitude":64.2,"longitude":-21.8,"country":"Iceland","country_code":"IS"}]}""";
        if (url.Contains("nominatim")) return "[]";
        if (url.Contains("air-quality")) return AirNow(url);
        if (url.Contains("rainviewer")) { long t = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); return JsonSerializer.Serialize(new { host = $"http://127.0.0.1:{Port}", radar = new { past = Enumerable.Range(0, 6).Select(i => new { time = t - (5 - i) * 600, path = "/v2/radar/" + i }), nowcast = Array.Empty<object>() } }); }
        if (url.Contains("api.weather.gov")) return NoAlerts ? """{"features":[]}""" : Alerts();
        if (url.Contains("feeds.meteoalarm.org")) return Meteo(url);
        if (url.Contains("brightsky")) return $$"""{"alerts":[{"id":1,"alert_id":"a1","status":"actual","effective":"{{Z(-2)}}","onset":"{{Z(-1)}}","expires":"{{Z(9)}}","severity":"severe","event_en":"hurricane-force gusts","event_de":"ORKANBÖEN","headline_en":"Official SEVERE WEATHER WARNING of HURRICANE-FORCE GUSTS","headline_de":"x","description_en":"There is a risk of hurricane-force gusts.","instruction_en":"Avoid staying outdoors.","instruction_de":null}],"location":{"name":"Munich","state":"Bavaria"} }""";
        if (url.Contains("api.met.no")) return $$"""{"features":[{"type":"Feature","properties":{"area":"Vestland","awareness_level":"3; orange; Severe","consequences":"Trees may fall.","description":"Strong gale.","event":"wind","eventAwarenessName":"Strong wind gusts","id":"no1","instruction":"Secure loose things.","severity":"Severe","status":"Actual","title":"Strong wind gusts, orange level, Vestland","type":"Alert"},"when":{"interval":["{{Z(-1)}}","{{Z(8)}}"]} }]}""";
        if (url.Contains("archive-api")) return Archive();
        if (url.Contains("weather.gc.ca")) return """{"features":[]}""";
        if (url.Contains("api.open-meteo")) try { return Forecast(url); } catch (Exception e) { Console.WriteLine(e); throw; }
        throw new HttpRequestException("not known: " + url);
    }

    /// <summary>For the quarter hours: millimetres from now on; by place or everywhere.</summary>
    public static double[] Rain = []; public static bool SnowNow;
    static string Z(double hours) => DateTimeOffset.UtcNow.AddHours(hours).ToString("yyyy-MM-dd'T'HH:mm:ss+00:00");
    static string AirNow(string url)
    {
        var day0 = DateTime.UtcNow.Date.AddDays(-1); var hs = Enumerable.Range(0, 120).Select(h => day0.AddHours(h)).ToList(); string R(Func<DateTime, double> f) => "[" + string.Join(",", hs.Select(h => I(f(h)))) + "]";
        return $$"""{"current":{"us_aqi":42,"european_aqi":20,"pm2_5":8.4,"pm10":12,"ozone":60,"nitrogen_dioxide":9},"hourly":{"time":[{{string.Join(",", hs.Select(h => "\"" + h.ToString("yyyy-MM-dd'T'HH:mm") + "\""))}}],"us_aqi":{{R(h => 40 + 30 * Math.Sin(h.Hour / 4.0))}}{{(url.Contains("grass_pollen") ? ",\"grass_pollen\":" + R(h => h.Hour is > 8 and < 20 ? 44 : 6) + ",\"birch_pollen\":" + R(_ => 2) : "")}} } }""";
    }
    static string Archive()
    {
        var ds = Enumerable.Range(0, 730).Select(i => new DateTime(1991, 1, 1).AddDays(i)).ToList(); return $$"""{"latitude":1,"longitude":1,"daily":{"time":[{{string.Join(",", ds.Select(d => "\"" + d.ToString("yyyy-MM-dd") + "\""))}}],"temperature_2m_max":[{{string.Join(",", ds.Select(d => I(d.Month)))}}],"temperature_2m_min":[{{string.Join(",", ds.Select(d => I(d.Month - 8)))}}],"precipitation_sum":[{{string.Join(",", ds.Select(_ => "2"))}}] } }""";
    }
    static string Meteo(string url)
    {
        object Info(string lang, string ev, string level, string sev, object[] area, double from = -1, double to = 12) => new { language = lang, @event = ev, headline = ev, description = "What to expect. In " + lang, instruction = "Stay in.", severity = sev, onset = Z(from), effective = Z(from), expires = Z(to), senderName = "National service", area, parameter = new[] { new { valueName = "awareness_level", value = level } } };
        object A(string id, object[] infos, string references = "", string type = "Alert") => new { alert = new { identifier = id, status = "Actual", msgType = type, references, info = infos } }; object[] Named(params string[] n) => [.. n.Select(x => new { areaDesc = x, geocode = new[] { new { valueName = "EMMA_ID", value = "X1" } } })];
        if (url.EndsWith("united-kingdom")) return JsonSerializer.Serialize(new { warnings = new[] { A("u", [Info("en-GB", "Yellow wind warning", "2; yellow; Moderate", "Moderate", [new { areaDesc = "Highlands | Grampian", polygon = new[] { "56.0,-6.0 58.5,-6.0 58.5,-2.0 56.0,-2.0 56.0,-6.0" } }])]) } });
        return JsonSerializer.Serialize(new { warnings = new[] {
            A("p1", [Info("pt-PT", "Aviso Laranja Vento", "3; orange; Severe", "Severe", Named("Lisboa")), Info("en-GB", "Orange Wind Warning", "3; orange; Severe", "Severe", Named("Lisboa"))]), A("p2", [Info("en-GB", "Yellow Rain Warning", "2; yellow; Moderate", "Moderate", Named("Viana do Castelo", "Braga"))]),
            A("p3", [Info("en-GB", "Green Rain Warning", "1; green; Minor", "Minor", Named("Faro"))]), A("p4", [Info("en-GB", "Red Snow Warning", "4; red; Extreme", "Extreme", Named("Guarda"), -20, -2)]), A("p5", [Info("en-GB", "Yellow Fog Warning", "2; yellow; Moderate", "Moderate", Named("Évora"))]), A("p6", [Info("en-GB", "Orange Coastal Event Warning", "3; orange; Severe", "Severe", Named("Braga"))], "x@y,p5,2026-01-01T00:00:00+00:00") } });
    }

    static string Alerts()
    {
        var n = DateTimeOffset.UtcNow; object A(string id, string ev, string sev, string head) => new { properties = new { id, @event = ev, severity = sev, status = "Actual", messageType = "Alert", onset = n.AddHours(-1).ToString("o"), ends = n.AddHours(20).ToString("o"), expires = n.AddHours(20).ToString("o"), headline = head, description = "Heavy snow expected. Total snow accumulations of 6 to 10 inches.\nWinds could gust as high as 45 mph.", instruction = "If you must travel, keep an extra flashlight, food and water in your vehicle.", areaDesc = "Hamilton; Butler; Warren", senderName = "NWS Wilmington OH" } };
        return JsonSerializer.Serialize(new { features = new[] { A("u1", "Winter Storm Warning", "Severe", "Winter Storm Warning until 7 PM"), A("u2", "Wind Advisory", "Moderate", "Wind Advisory until 7 PM") } });
    }

    static string Forecast(string url)
    {
        // Cincinnati: snow. Lisbon: clear. Bergen: rain. Reykjavik: night with cloud. Elsewhere: partly cloudy.
        if (!url.Contains("hourly")) { var many = Regex.Match(url, "latitude=([^&]+)").Groups[1].Value.Split(','); return "[" + string.Join(",", many.Select(la => $$"""{"current":{"temperature_2m":{{I(30 - Math.Abs(double.Parse(la, CultureInfo.InvariantCulture)) / 2)}},"wind_speed_10m":30,"wind_direction_10m":270} }""")) + "]"; }
        var q = url.Split('?')[1].Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]); double lat = double.Parse(q["latitude"], CultureInfo.InvariantCulture);
        var (code, temp, offset) = Math.Round(lat) switch { 39 => (73, -3.0, -5), 38.7 or 39.7 => (0, 24.0, 0), 60 => (63, 9.0, 1), 64 => (1, 1.0, 0), _ => (2, 16.0, -5) }; if (url.Contains("latitude=38.7")) (code, temp, offset) = (0, 24.0, 0);
        var now = DateTime.UtcNow.AddHours(offset); if (Math.Round(lat) != 64) { offset += 13 - now.Hour; now = DateTime.UtcNow.AddHours(offset); } else { offset += 22 - now.Hour; now = DateTime.UtcNow.AddHours(offset); }
        bool past = url.Contains("past_days=1"); int back = past ? 1 : 0; var day0 = now.Date.AddDays(-back); var q0 = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute / 15 * 15, 0); string T(DateTime t) => "\"" + t.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture) + "\""; bool Day(DateTime t) => t.Hour is >= 7 and < 18; var hs = Enumerable.Range(0, 240 + 24 * back).Select(h => day0.AddHours(h)).ToList(); var ds = Enumerable.Range(0, 10 + back).Select(d => day0.AddDays(d)).ToList();
        string H(Func<DateTime, int, string> f) => "[" + string.Join(",", hs.Select(f)) + "]"; string D(Func<DateTime, int, string> f) => "[" + string.Join(",", ds.Select(f)) + "]"; int[] codes = past ? [1, code, 3, 61, 0, 2, 95, 45, 71, 1, 80] : [code, 3, 61, 0, 2, 95, 45, 71, 1, 80];
        double At(DateTime t, int i) => temp + 4 * Math.Sin((t.Hour - 9) / 24.0 * 2 * Math.PI) + Math.Sin(i / 31.0) * 3;
        return $$"""
        {"utc_offset_seconds":{{offset * 3600}},"timezone":"Fake/Town","current":{"temperature_2m":{{I(temp + 3)}},"relative_humidity_2m":64,"apparent_temperature":{{I(temp - 2)}},"is_day":{{(Day(now) ? 1 : 0)}},"precipitation":0.4,"weather_code":{{code}},"cloud_cover":40,"pressure_msl":1014,"wind_speed_10m":22,"wind_direction_10m":300,"wind_gusts_10m":41,"dew_point_2m":3},
        "hourly":{"time":{{H((t, _) => T(t))}},"temperature_2m":{{H((t, i) => I(At(t, i)))}},"weather_code":{{H((t, i) => codes[i / 24].ToString())}},"is_day":{{H((t, _) => Day(t) ? "1" : "0")}},"precipitation_probability":{{H((t, i) => (i * 7 % 90).ToString())}},"precipitation":{{H((t, i) => i % 5 == 0 ? "0.4" : "0")}},"uv_index":{{H((t, _) => Day(t) ? "3.2" : "0")}},"visibility":{{H((_, _) => "14000")}},"snowfall":{{H((_, _) => "0.1")}},"apparent_temperature":{{H((t, i) => I(At(t, i) - 2))}},"wind_speed_10m":{{H((_, i) => I(12 + i % 9))}},"wind_direction_10m":{{H((_, i) => (i * 11 % 360).ToString())}},"wind_gusts_10m":{{H((_, i) => I(20 + i % 9))}},"relative_humidity_2m":{{H((_, i) => I(55 + i % 30))}},"dew_point_2m":{{H((_, i) => I(i % 6))}},"pressure_msl":{{H((_, i) => I(1010 + i % 24 * 0.9))}}},
        "minutely_15":{"time":[{{string.Join(",", Enumerable.Range(0, 17).Select(i => T(q0.AddMinutes(i * 15))))}}],"precipitation":[{{string.Join(",", Enumerable.Range(0, 17).Select(i => I(i > 0 && i - 1 < Rain.Length ? Rain[i - 1] : 0)))}}],"snowfall":[{{string.Join(",", Enumerable.Range(0, 17).Select(i => SnowNow && i > 0 && i - 1 < Rain.Length && Rain[i - 1] > 0 ? "0.2" : "0"))}}]},
        "daily":{"time":{{D((t, _) => "\"" + t.ToString("yyyy-MM-dd") + "\"")}},"weather_code":{{D((_, i) => codes[i].ToString())}},"temperature_2m_max":{{D((_, i) => I(temp + 5 + Math.Sin(i) * 3))}},"temperature_2m_min":{{D((_, i) => I(temp - 5 + Math.Cos(i) * 3))}},"sunrise":{{D((t, _) => T(t.AddHours(7.2)))}},"sunset":{{D((t, _) => T(t.AddHours(17.8)))}},"uv_index_max":{{D((_, i) => "3.6")}},"precipitation_sum":{{D((_, i) => I(i * 1.3))}},"precipitation_probability_max":{{D((_, i) => (i * 13 % 95).ToString())}},"wind_speed_10m_max":{{D((_, _) => "30")}},"snowfall_sum":{{D((_, i) => i == back ? "6" : "0")}},"wind_gusts_10m_max":{{D((_, _) => "50")}},"wind_direction_10m_dominant":{{D((_, _) => "290")}},"apparent_temperature_max":{{D((_, _) => I(temp + 2))}},"apparent_temperature_min":{{D((_, _) => I(temp - 8))}} } }
        """;
    }

    static byte[] Tile(string url)
    {
        Map.Add(url); using var b = new SKBitmap(256, 256); using (var c = new SKCanvas(b)) { bool radar = url.Contains("/radar/"); c.Clear(radar ? SKColors.Transparent : url.Contains("dark") ? new SKColor(0x22, 0x26, 0x2C) : new SKColor(0xE4, 0xE8, 0xE0)); using var p = new SKPaint { Color = radar ? new SKColor(0x20, 0x90, 0xF0, 0x90) : new SKColor(0x90, 0xA0, 0xB0), IsAntialias = true, StrokeWidth = 2 }; if (radar) c.DrawCircle(120, 130, 70, p); else { c.DrawLine(0, 90, 256, 140, p); c.DrawLine(80, 0, 130, 256, p); } }
        using var i = SKImage.FromBitmap(b); using var d = i.Encode(SKEncodedImageFormat.Png, 90); return d.ToArray();
    }

    static void Serve()
    {
        HttpListener l; for (Port = 47931; ; Port++) try { l = new HttpListener(); l.Prefixes.Add($"http://127.0.0.1:{Port}/"); l.Start(); break; } catch (HttpListenerException) when (Port < 47990) { }
        _ = Task.Run(async () => { while (true) { var c = await l.GetContextAsync(); try { var p = c.Request.Url!.AbsolutePath; Map.Add(p); var r = c.Response; r.AddHeader("Access-Control-Allow-Origin", "*"); byte[] b; { r.ContentType = "image/png"; b = Tile(p); } r.ContentLength64 = b.Length; await r.OutputStream.WriteAsync(b); r.Close(); } catch (Exception) { } } });
    }
}
