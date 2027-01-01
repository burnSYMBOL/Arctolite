using System.Globalization;
using System.Text.Json;
using Arctolite.Core.Apps.Weather;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.Weather;

/// <summary>
/// What the forecast's answer holds beyond Core's <see cref="Forecast"/>: rain by the quarter hour, yesterday, and the
/// hourly humidity, pressure and pollen the charts show. Read from the same kept answers; anything missing is just not there.
/// </summary>
sealed class Extra
{
    /// <summary>The forecast request with the additions (one request, as before).</summary>
    public static string ForecastUrl(double lat, double lon) => ForecastParser.ForecastUrl(lat, lon).Replace("&hourly=", "&hourly=relative_humidity_2m,dew_point_2m,pressure_msl,") + "&past_days=1&minutely_15=precipitation,snowfall&past_minutely_15=1&forecast_minutely_15=16";
    public static readonly (string Key, string Name)[] Pollen = [("grass_pollen", "Grass"), ("birch_pollen", "Birch"), ("alder_pollen", "Alder"), ("mugwort_pollen", "Mugwort"), ("olive_pollen", "Olive"), ("ragweed_pollen", "Ragweed")];
    /// <summary>Pollen only where it's worked out (Europe).</summary>
    public static bool InEurope(double lat, double lon) => lat is > 30 and < 72 && lon is > -25 and < 45;
    public static string AirUrl(double lat, double lon) => ForecastParser.AirQualityUrl(lat, lon) + "&forecast_days=4&hourly=us_aqi,pm2_5" + (InEurope(lat, lon) ? "," + string.Join(",", Pollen.Select(p => p.Key)) : "");

    /// <summary>What falls in the quarter hour from <paramref name="From"/> on (mm of water).</summary>
    public sealed record Quarter(DateTime From, double Mm, bool Snow) { public double PerHour => Mm * 4; }
    public List<Quarter> Quarters { get; } = [];
    public DayPoint? Yesterday { get; set; }
    readonly Dictionary<string, List<(DateTime At, double Value)>> _hourly = new();

    /// <summary>One hourly row ("pressure_msl"); empty when the service didn't send it.</summary>
    public IReadOnlyList<(DateTime At, double Value)> Hourly(string name) => _hourly.TryGetValue(name, out var l) ? l : [];
    public double At(string name, DateTime hour) => Hourly(name).FirstOrDefault(x => x.At == new DateTime(hour.Year, hour.Month, hour.Day, hour.Hour, 0, 0), (default, double.NaN)).Value;

    public static Extra Read(string? forecast, string? air)
    {
        var x = new Extra();
        try
        {
            if (forecast is not null)
            {
                using var doc = JsonDocument.Parse(forecast); x.Rows(doc.RootElement, "relative_humidity_2m", "dew_point_2m", "pressure_msl", "visibility");
                // (Each value is what fell in the fifteen minutes before its time.)
                if (doc.RootElement.TryGetProperty("minutely_15", out var m)) { var snow = Row(m, "snowfall").ToDictionary(r => r.At, r => r.Value); foreach (var (at, mm) in Row(m, "precipitation")) if (double.IsFinite(mm)) x.Quarters.Add(new(at.AddMinutes(-15), mm, snow.TryGetValue(at, out var s) && s > 0.01)); }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException) { Log.Info("Forecast, more: " + e.Message); }
        try { if (air is not null) { using var doc = JsonDocument.Parse(air); x.Rows(doc.RootElement, [.. Pollen.Select(p => p.Key), "us_aqi", "pm2_5"]); } }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { Log.Info("Air, more: " + e.Message); }
        return x;
    }
    void Rows(JsonElement root, params string[] names) { if (!root.TryGetProperty("hourly", out var h)) return; foreach (var n in names) if (Row(h, n) is { Count: > 0 } l && l.Any(v => double.IsFinite(v.Value))) _hourly[n] = l; }
    static List<(DateTime At, double Value)> Row(JsonElement group, string name)
    {
        var l = new List<(DateTime, double)>(); if (!group.TryGetProperty("time", out var t) || t.ValueKind != JsonValueKind.Array || !group.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return l;
        foreach (var (a, b) in t.EnumerateArray().Zip(v.EnumerateArray())) if (DateTime.TryParse(a.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) l.Add((at, b.ValueKind == JsonValueKind.Number ? b.GetDouble() : double.NaN)); return l;
    }
}

/// <summary>Rain or snow in the next two hours: when it starts, when it stops, how hard.</summary>
static class Soon
{
    /// <summary>Less than this in a quarter hour is no rain anybody notices.</summary>
    const double Wet = 0.1;
    public static List<Extra.Quarter> Steps(Extra x, DateTime now) => [.. x.Quarters.Where(q => q.From.AddMinutes(15) > now).Take(8)];
    static bool IsWet(Extra.Quarter q) => q.Mm >= Wet;
    static string Kind(Extra.Quarter q) => q.Snow ? "snow" : "rain";
    static string How(Extra.Quarter q) => q.PerHour >= 7.6 ? "heavy " : q.PerHour < 2.5 ? "light " : "";
    static string Big(string s) => char.ToUpperInvariant(s[0]) + s[1..];
    static string In(DateTime at, DateTime now) { double m = (at - now).TotalMinutes; return m < 6 ? "in a few minutes" : m > 57 ? m < 68 ? "in about an hour" : $"in about {Math.Round(m / 60 * 4) / 4:0.##} hours" : $"in about {Math.Round(m / 5) * 5:0} minutes"; }

    /// <summary>One sentence, or null when there's no fresh quarter-hour forecast.</summary>
    public static string? Say(Extra x, DateTime now)
    {
        var s = Steps(x, now); if (s.Count < 4) return null; int first = s.FindIndex(IsWet); if (first < 0) return "No rain or snow in the next two hours.";
        if (first > 0) { int peak = Enumerable.Range(first, Math.Min(3, s.Count - first)).MaxBy(i => s[i].Mm); return $"{Big(How(s[peak]) + Kind(s[first]))} starting {In(s[first].From, now)}."; }
        int stop = s.FindIndex(q => !IsWet(q)); if (stop < 0) return $"{Big(How(s.MaxBy(q => q.Mm)!) + Kind(s[0]))} for the next two hours.";
        int again = s.FindIndex(stop, IsWet); return $"{Big(How(s[0]) + Kind(s[0]))} stopping {In(s[stop].From, now)}" + (again > 0 ? $", starting again {In(s[again].From, now)}." : ".");
    }
    public static bool Any(Extra x, DateTime now) => Steps(x, now) is { Count: >= 4 } s && s.Any(IsWet);
    /// <summary>It's dry and will rain or snow within the hour: when that is.</summary>
    public static Extra.Quarter? Starting(Extra x, DateTime now) { var s = Steps(x, now); if (s.Count < 4 || IsWet(s[0])) return null; return s.FirstOrDefault(q => IsWet(q) && (q.From - now).TotalMinutes <= 62); }

    /// <summary>Bars for the eight quarter hours; the three lines are light, moderate and heavy.</summary>
    public static Control Chart(Extra x, DateTime now)
    {
        var s = Steps(x, now); const double H = 78; var g = new Grid { RowDefinitions = new RowDefinitions($"{H},Auto"), Margin = new Thickness(0, 10, 0, 0) }; var bars = new Grid();
        static double Tall(double perHour) => perHour < 0.05 ? 0 : Math.Clamp(Math.Sqrt(perHour / 12), 0.07, 1) * H;
        foreach (var (level, name) in new[] { (2.5, "Light"), (7.6, "Heavy") }) { double y = Tall(level); bars.Children.Add(new Border { Height = 1, Background = WeatherCards.Track, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 44, y) }); var t = WeatherCards.T(name == "Light" ? "Moderate" : name, 10, sub: true); t.HorizontalAlignment = HorizontalAlignment.Right; t.VerticalAlignment = VerticalAlignment.Bottom; t.Margin = new Thickness(0, 0, 0, y - 6); bars.Children.Add(t); }
        var row = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 50, 0) }; var under = new UniformGrid { Rows = 1, Margin = new Thickness(0, 4, 50, 0) }; Grid.SetRow(under, 1);
        foreach (var (q, i) in s.Select((q, i) => (q, i)))
        {
            row.Children.Add(new Border { Height = Math.Max(3, Tall(q.PerHour)), VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(5, 5, 2, 2), Margin = new Thickness(3, 0), Background = Tall(q.PerHour) < 3 ? WeatherCards.Track : q.Snow ? WeatherCards.Fg : WeatherCards.Wet });
            under.Children.Add(WeatherCards.T(i == 0 ? "Now" : i % 2 == 0 ? DayStory.Clock(q.From, TimeKit.Use24h) : "", 11, sub: true));
        }
        bars.Children.Add(row); g.Children.Add(bars); g.Children.Add(under);
        AutomationProperties.SetName(g, "By the quarter hour: " + string.Join(", ", s.Select(q => $"{DayStory.Clock(q.From, TimeKit.Use24h)} {(IsWet(q) ? $"{q.PerHour:0.#} millimetres an hour" : "dry")}"))); return g;
    }
    /// <summary>Where the quarter hours are a model's own; elsewhere they're worked out from the hours.</summary>
    public static bool Fine(double lat, double lon) => lat is > 20 and < 60 && lon is > -140 and < -60 || lat is > 38 and < 58 && lon is > -8 and < 20;
}
