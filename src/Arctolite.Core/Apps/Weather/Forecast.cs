using System.Globalization;
using System.Text.Json;

namespace Arctolite.Core.Apps.Weather;

/// <summary>A place in the locations list.</summary>
public sealed class WeatherLocation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "";
    /// <summary>"Texas, United States".</summary>
    public string Detail { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    /// <summary>The "My Location" entry (filled from Windows location when allowed).</summary>
    public bool IsCurrent { get; set; }
}

/// <summary>One hour (metric: °C, mm, cm of snow, km/h). Wind, gusts, snow and feels-like are NaN when unknown.</summary>
public sealed record HourPoint(DateTime Time, double Temp, int Code, bool IsDay, double PrecipChance, double Precip, double Uv,
    double Snow = double.NaN, double Wind = double.NaN, double Gusts = double.NaN, double WindDir = double.NaN, double FeelsLike = double.NaN);
/// <summary>One day (metric). Snow (cm), gusts, wind direction and feels-like range are NaN when unknown.</summary>
public sealed record DayPoint(DateTime Date, int Code, double High, double Low, double PrecipChance, double PrecipSum, double UvMax, DateTime? Sunrise, DateTime? Sunset, double WindMax,
    double SnowSum = double.NaN, double GustMax = double.NaN, double WindDir = double.NaN, double FeelsMax = double.NaN, double FeelsMin = double.NaN);

/// <summary>
/// Everything a location's page shows, always in metric (°C, km/h, mm, hPa, metres); <see cref="Units"/> converts for
/// display. Times are the location's own local time.
/// </summary>
public sealed class Forecast
{
    public DateTime LocalNow { get; set; }
    public int UtcOffsetSeconds { get; set; }
    public string TimeZone { get; set; } = "";
    public double Temp { get; set; } = double.NaN;
    public double FeelsLike { get; set; } = double.NaN;
    public int Code { get; set; }
    public bool IsDay { get; set; } = true;
    public double Humidity { get; set; } = double.NaN;
    public double DewPoint { get; set; } = double.NaN;
    public double Pressure { get; set; } = double.NaN;
    public double WindSpeed { get; set; } = double.NaN;
    public double WindGusts { get; set; } = double.NaN;
    public double WindDirection { get; set; } = double.NaN;
    public double Visibility { get; set; } = double.NaN;
    public double Uv { get; set; } = double.NaN;
    public double PrecipNow { get; set; }
    public double CloudCover { get; set; } = double.NaN;
    /// <summary>The next 48 hours from the current hour (49 points, "Now" first).</summary>
    public List<HourPoint> Hours { get; } = new();
    /// <summary>Every hour of the forecast, midnight of the first day on (for a day's own chart and summary).</summary>
    public List<HourPoint> AllHours { get; } = new();
    /// <summary>Today and the following days (10 in all).</summary>
    public List<DayPoint> Days { get; } = new();
    public DateTimeOffset Fetched { get; set; } = DateTimeOffset.UtcNow;

    public DayPoint? Today => Days.Count > 0 ? Days[0] : null;
    /// <summary>Rain expected in the next 24 hours (mm).</summary>
    public double Next24hPrecip => Hours.Take(24).Sum(h => double.IsFinite(h.Precip) ? h.Precip : 0);

    /// <summary>The hours of one day (local midnight to midnight).</summary>
    public List<HourPoint> HoursOf(DateTime date) => AllHours.Where(h => h.Time.Date == date.Date).ToList();
}

/// <summary>Air quality right now (Open-Meteo air-quality API).</summary>
public sealed record AirQuality(double UsAqi, double EuropeanAqi, double Pm25, double Pm10, double Ozone, double No2);

/// <summary>Reads Open-Meteo's answers.</summary>
public static class ForecastParser
{
    /// <summary>The credit Open-Meteo's licence (CC BY 4.0) asks for, as Markdown with a link.</summary>
    public const string AttributionMarkdown = "[Weather data by Open-Meteo.com](https://open-meteo.com/) (CC BY 4.0)";

    /// <summary>The forecast request for a place (metric; the app converts).</summary>
    public static string ForecastUrl(double lat, double lon) =>
        "https://api.open-meteo.com/v1/forecast?latitude=" + Inv(lat) + "&longitude=" + Inv(lon) +
        "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,precipitation,weather_code,cloud_cover,pressure_msl,wind_speed_10m,wind_direction_10m,wind_gusts_10m,dew_point_2m" +
        "&hourly=temperature_2m,weather_code,is_day,precipitation_probability,precipitation,uv_index,visibility,snowfall,apparent_temperature,wind_speed_10m,wind_direction_10m,wind_gusts_10m" +
        "&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset,uv_index_max,precipitation_sum,precipitation_probability_max,wind_speed_10m_max,snowfall_sum,wind_gusts_10m_max,wind_direction_10m_dominant,apparent_temperature_max,apparent_temperature_min" +
        "&timezone=auto&forecast_days=10";

    public static string AirQualityUrl(double lat, double lon) =>
        "https://air-quality-api.open-meteo.com/v1/air-quality?latitude=" + Inv(lat) + "&longitude=" + Inv(lon) +
        "&current=us_aqi,european_aqi,pm2_5,pm10,ozone,nitrogen_dioxide&timezone=auto";

    public static string Inv(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>Reads a forecast answer. Missing values are NaN, never an exception (except for an unreadable answer).</summary>
    public static Forecast Parse(string json, DateTime? utcNow = null)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var f = new Forecast
        {
            UtcOffsetSeconds = r.TryGetProperty("utc_offset_seconds", out var off) && off.ValueKind == JsonValueKind.Number ? off.GetInt32() : 0,
            TimeZone = r.TryGetProperty("timezone", out var tz) ? tz.GetString() ?? "" : "",
        };
        f.LocalNow = DateTime.SpecifyKind((utcNow ?? DateTime.UtcNow).AddSeconds(f.UtcOffsetSeconds), DateTimeKind.Unspecified);
        if (r.TryGetProperty("current", out var c))
        {
            f.Temp = Num(c, "temperature_2m");
            f.FeelsLike = Num(c, "apparent_temperature");
            f.Humidity = Num(c, "relative_humidity_2m");
            f.DewPoint = Num(c, "dew_point_2m");
            f.Pressure = Num(c, "pressure_msl");
            f.WindSpeed = Num(c, "wind_speed_10m");
            f.WindGusts = Num(c, "wind_gusts_10m");
            f.WindDirection = Num(c, "wind_direction_10m");
            f.PrecipNow = Num(c, "precipitation") is var p && double.IsFinite(p) ? p : 0;
            f.CloudCover = Num(c, "cloud_cover");
            f.Code = Num(c, "weather_code") is var code && double.IsFinite(code) ? (int)code : 3;
            f.IsDay = Num(c, "is_day") is var d && !(double.IsFinite(d) && d == 0);
        }
        if (r.TryGetProperty("hourly", out var h) && h.TryGetProperty("time", out var ht))
        {
            var times = ht.EnumerateArray().Select(Time).ToList();
            var temp = Arr(h, "temperature_2m");
            var code = Arr(h, "weather_code");
            var day = Arr(h, "is_day");
            var pp = Arr(h, "precipitation_probability");
            var pr = Arr(h, "precipitation");
            var uv = Arr(h, "uv_index");
            var vis = Arr(h, "visibility");
            var snow = Arr(h, "snowfall");
            var feels = Arr(h, "apparent_temperature");
            var wind = Arr(h, "wind_speed_10m");
            var dir = Arr(h, "wind_direction_10m");
            var gust = Arr(h, "wind_gusts_10m");
            for (int i = 0; i < times.Count; i++)
            {
                if (times[i] is not { } when) continue;
                f.AllHours.Add(new HourPoint(when, At(temp, i), At(code, i) is var cc && double.IsFinite(cc) ? (int)cc : 3,
                    !(At(day, i) is var dd && double.IsFinite(dd) && dd == 0), At(pp, i), At(pr, i), At(uv, i),
                    At(snow, i), At(wind, i), At(gust, i), At(dir, i), At(feels, i)));
            }
            var hourStart = new DateTime(f.LocalNow.Year, f.LocalNow.Month, f.LocalNow.Day, f.LocalNow.Hour, 0, 0);
            int first = times.FindIndex(x => x is { } tt && tt >= hourStart);
            if (first >= 0)
            {
                f.Visibility = At(vis, first);
                f.Uv = At(uv, first);
                foreach (var hp in f.AllHours)
                    if (hp.Time >= hourStart && f.Hours.Count < 49) f.Hours.Add(hp);
            }
        }
        if (r.TryGetProperty("daily", out var dy) && dy.TryGetProperty("time", out var dt))
        {
            var dates = dt.EnumerateArray().Select(Time).ToList();
            var code = Arr(dy, "weather_code");
            var hi = Arr(dy, "temperature_2m_max");
            var lo = Arr(dy, "temperature_2m_min");
            var pp = Arr(dy, "precipitation_probability_max");
            var ps = Arr(dy, "precipitation_sum");
            var uv = Arr(dy, "uv_index_max");
            var wind = Arr(dy, "wind_speed_10m_max");
            var snowSum = Arr(dy, "snowfall_sum");
            var gustMax = Arr(dy, "wind_gusts_10m_max");
            var windDir = Arr(dy, "wind_direction_10m_dominant");
            var feelsMax = Arr(dy, "apparent_temperature_max");
            var feelsMin = Arr(dy, "apparent_temperature_min");
            var rise = dy.TryGetProperty("sunrise", out var sr) ? sr.EnumerateArray().Select(Time).ToList() : new List<DateTime?>();
            var set = dy.TryGetProperty("sunset", out var ss) ? ss.EnumerateArray().Select(Time).ToList() : new List<DateTime?>();
            for (int i = 0; i < dates.Count; i++)
            {
                if (dates[i] is not { } date) continue;
                f.Days.Add(new DayPoint(date.Date, At(code, i) is var cc && double.IsFinite(cc) ? (int)cc : 3, At(hi, i), At(lo, i), At(pp, i), At(ps, i), At(uv, i),
                    i < rise.Count ? rise[i] : null, i < set.Count ? set[i] : null, At(wind, i),
                    At(snowSum, i), At(gustMax, i), At(windDir, i), At(feelsMax, i), At(feelsMin, i)));
            }
        }
        return f;
    }

    public static AirQuality ParseAirQuality(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("current", out var c)) return new AirQuality(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);
        return new AirQuality(Num(c, "us_aqi"), Num(c, "european_aqi"), Num(c, "pm2_5"), Num(c, "pm10"), Num(c, "ozone"), Num(c, "nitrogen_dioxide"));
    }

    static double Num(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;

    static List<double> Arr(JsonElement e, string k) =>
        e.TryGetProperty(k, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : double.NaN).ToList() : new List<double>();

    static double At(List<double> list, int i) => i >= 0 && i < list.Count ? list[i] : double.NaN;

    static DateTime? Time(JsonElement e) =>
        e.ValueKind == JsonValueKind.String && DateTime.TryParse(e.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>Reads Open-Meteo's place search ("Austin" → places).</summary>
    public static List<WeatherLocation> ParseGeocoding(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<WeatherLocation>();
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in results.EnumerateArray())
        {
            string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            double la = Num(r, "latitude"), lo = Num(r, "longitude");
            if (!double.IsFinite(la) || !double.IsFinite(lo)) continue;
            list.Add(new WeatherLocation
            {
                Name = S("name"),
                Detail = string.Join(", ", new[] { S("admin1"), S("country") }.Where(x => x.Length > 0)),
                Latitude = la, Longitude = lo,
            });
        }
        return list;
    }
}
