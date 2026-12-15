using System.Globalization;
using System.Text.Json;

namespace Arctolite.Core.Apps.Weather;

/// <summary>A NOAA tide-prediction station.</summary>
public sealed record TideStation(string Id, string Name, string State, double Latitude, double Longitude);

/// <summary>A predicted high or low tide (UTC; height in metres above mean lower low water).</summary>
public sealed record TideEvent(DateTime Utc, double HeightM, bool High);

/// <summary>
/// Tide predictions from NOAA CO-OPS (tidesandcurrents.noaa.gov; free, no key): about 3,500 US stations (coasts,
/// Hawaii, Alaska, territories). Outside the US (or more than <see cref="MaxDistanceKm"/> from a station) there are none.
/// </summary>
public static class NoaaTides
{
    public const double MaxDistanceKm = 50;
    public const string StationsUrl = "https://api.tidesandcurrents.noaa.gov/mdapi/prod/webapi/stations.json?type=tidepredictions";

    /// <summary>High and low tides (metric, UTC, MLLW datum) from a date for some days.</summary>
    public static string PredictionsUrl(string station, DateOnly from, int days) =>
        "https://api.tidesandcurrents.noaa.gov/api/prod/datagetter?product=predictions&application=Arctolite&datum=MLLW&interval=hilo" +
        $"&units=metric&time_zone=gmt&format=json&station={Uri.EscapeDataString(station)}&begin_date={from:yyyyMMdd}&range={days * 24}";

    public static List<TideStation> ParseStations(string json)
    {
        var list = new List<TideStation>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("stations", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var s in arr.EnumerateArray())
        {
            if (!s.TryGetProperty("id", out var id) || !s.TryGetProperty("lat", out var lat) || !s.TryGetProperty("lng", out var lng)) continue;
            if (lat.ValueKind != JsonValueKind.Number || lng.ValueKind != JsonValueKind.Number) continue;
            list.Add(new TideStation(id.GetString() ?? "", s.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                s.TryGetProperty("state", out var st) ? st.GetString() ?? "" : "", lat.GetDouble(), lng.GetDouble()));
        }
        return list;
    }

    /// <summary>The great-circle distance in km.</summary>
    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        double r = Math.PI / 180, dLat = (lat2 - lat1) * r, dLon = (lon2 - lon1) * r;
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(lat1 * r) * Math.Cos(lat2 * r) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 6371.0 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    /// <summary>The nearest station within <see cref="MaxDistanceKm"/>, with its distance; null when there's none.</summary>
    public static (TideStation Station, double Km)? Nearest(IEnumerable<TideStation> stations, double lat, double lon, double maxKm = MaxDistanceKm)
    {
        (TideStation, double)? best = null;
        foreach (var s in stations)
        {
            double km = DistanceKm(lat, lon, s.Latitude, s.Longitude);
            if (km <= maxKm && (best is null || km < best.Value.Item2)) best = (s, km);
        }
        return best;
    }

    /// <summary>Reads a predictions answer ({"predictions":[{"t":"2026-12-05 05:13","v":"1.287","type":"H"}…]}); throws on an error answer.</summary>
    public static List<TideEvent> ParsePredictions(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("error", out var err))
            throw new InvalidDataException(err.TryGetProperty("message", out var m) ? m.GetString() ?? "No predictions" : "No predictions");
        var list = new List<TideEvent>();
        if (!doc.RootElement.TryGetProperty("predictions", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var p in arr.EnumerateArray())
        {
            if (!DateTime.TryParseExact(p.GetProperty("t").GetString(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)) continue;
            if (!double.TryParse(p.GetProperty("v").GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) continue;
            bool high = (p.TryGetProperty("type", out var ty) ? ty.GetString() : "H") is "H" or "HH";
            list.Add(new TideEvent(DateTime.SpecifyKind(t, DateTimeKind.Utc), v, high));
        }
        return list;
    }
}

/// <summary>One month's climate normals: mean daily high and low (°C), mean monthly rain (mm) and rainy days.</summary>
public sealed record MonthNormal(int Month, double HighC, double LowC, double PrecipMm, double WetDays, double RecordHighC, double RecordLowC);

/// <summary>Climate normals for a place, the years they cover and the grid point's elevation.</summary>
public sealed record ClimateNormals(double Latitude, double Longitude, int FromYear, int ToYear, double ElevationM, IReadOnlyList<MonthNormal> Months)
{
    public MonthNormal? For(int month) => Months.FirstOrDefault(m => m.Month == month);
}

/// <summary>
/// Historical weather averages from Open-Meteo's historical weather API (ERA5 reanalysis; free, no key): 30 years
/// of daily highs, lows and rain, averaged by month here.
/// </summary>
public static class ClimateHistory
{
    /// <summary>The standard 30-year period 1991–2020 (the WMO's current normals).</summary>
    public const int FromYear = 1991, ToYear = 2020;

    public static string Url(double lat, double lon, int fromYear = FromYear, int toYear = ToYear) =>
        "https://archive-api.open-meteo.com/v1/archive?latitude=" + ForecastParser.Inv(lat) + "&longitude=" + ForecastParser.Inv(lon) +
        $"&start_date={fromYear}-01-01&end_date={toYear}-12-31&daily=temperature_2m_max,temperature_2m_min,precipitation_sum&timezone=auto";

    /// <summary>Averages a daily archive answer by calendar month. Throws when the answer has no daily data.</summary>
    public static ClimateNormals Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.True)
            throw new InvalidDataException(root.TryGetProperty("reason", out var r) ? r.GetString() : "No data");
        var daily = root.GetProperty("daily");
        var times = daily.GetProperty("time").EnumerateArray().Select(x => x.GetString() ?? "").ToList();
        double[] Arr(string name) => daily.TryGetProperty(name, out var a) ? a.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : double.NaN).ToArray() : Array.Empty<double>();
        var hi = Arr("temperature_2m_max");
        var lo = Arr("temperature_2m_min");
        var pr = Arr("precipitation_sum");
        var hiSum = new double[13]; var loSum = new double[13]; var prSum = new double[13];
        var hiN = new int[13]; var loN = new int[13]; var prN = new int[13]; var wet = new int[13];
        var recHi = Enumerable.Repeat(double.NegativeInfinity, 13).ToArray();
        var recLo = Enumerable.Repeat(double.PositiveInfinity, 13).ToArray();
        int minYear = int.MaxValue, maxYear = int.MinValue;
        for (int i = 0; i < times.Count; i++)
        {
            if (!DateOnly.TryParseExact(times[i], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) continue;
            int m = d.Month;
            minYear = Math.Min(minYear, d.Year); maxYear = Math.Max(maxYear, d.Year);
            if (i < hi.Length && double.IsFinite(hi[i])) { hiSum[m] += hi[i]; hiN[m]++; recHi[m] = Math.Max(recHi[m], hi[i]); }
            if (i < lo.Length && double.IsFinite(lo[i])) { loSum[m] += lo[i]; loN[m]++; recLo[m] = Math.Min(recLo[m], lo[i]); }
            if (i < pr.Length && double.IsFinite(pr[i])) { prSum[m] += pr[i]; prN[m]++; if (pr[i] >= 1) wet[m]++; }
        }
        if (minYear == int.MaxValue) throw new InvalidDataException("No daily data");
        var months = new List<MonthNormal>();
        for (int m = 1; m <= 12; m++)
        {
            // Rain per month: the mean daily total times the days in an average month of that kind.
            double daysInMonth = m == 2 ? 28.25 : DateTime.DaysInMonth(2001, m);
            months.Add(new MonthNormal(m,
                hiN[m] > 0 ? hiSum[m] / hiN[m] : double.NaN, loN[m] > 0 ? loSum[m] / loN[m] : double.NaN,
                prN[m] > 0 ? prSum[m] / prN[m] * daysInMonth : double.NaN, prN[m] > 0 ? (double)wet[m] / prN[m] * daysInMonth : double.NaN,
                double.IsFinite(recHi[m]) ? recHi[m] : double.NaN, double.IsFinite(recLo[m]) ? recLo[m] : double.NaN));
        }
        double lat = root.TryGetProperty("latitude", out var la) ? la.GetDouble() : double.NaN;
        double lon = root.TryGetProperty("longitude", out var lg) ? lg.GetDouble() : double.NaN;
        double elev = root.TryGetProperty("elevation", out var el) && el.ValueKind == JsonValueKind.Number ? el.GetDouble() : double.NaN;
        return new ClimateNormals(lat, lon, minYear, maxYear, elev, months);
    }

    /// <summary>The Open-Meteo request for the recent sea-level pressure and wind (the stand-in for a barometer).</summary>
    public static string PressureUrl(double lat, double lon) =>
        "https://api.open-meteo.com/v1/forecast?latitude=" + ForecastParser.Inv(lat) + "&longitude=" + ForecastParser.Inv(lon) +
        "&hourly=pressure_msl,wind_direction_10m&past_hours=6&forecast_hours=1&timezone=GMT";

    /// <summary>Reads that answer: hourly (UTC, hPa, wind from degrees), up to <paramref name="nowUtc"/>.</summary>
    public static List<(DateTime Utc, double Hpa, double WindFrom)> ParsePressure(string json, DateTime nowUtc)
    {
        using var doc = JsonDocument.Parse(json);
        var h = doc.RootElement.GetProperty("hourly");
        var t = h.GetProperty("time").EnumerateArray().Select(x => x.GetString() ?? "").ToList();
        var p = h.GetProperty("pressure_msl").EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : double.NaN).ToList();
        var w = h.TryGetProperty("wind_direction_10m", out var wd) ? wd.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : double.NaN).ToList() : new List<double>();
        var list = new List<(DateTime, double, double)>();
        for (int i = 0; i < t.Count && i < p.Count; i++)
        {
            if (!DateTime.TryParseExact(t[i], "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var u)) continue;
            u = DateTime.SpecifyKind(u, DateTimeKind.Utc);
            if (u > nowUtc || !double.IsFinite(p[i])) continue;
            list.Add((u, p[i], i < w.Count ? w[i] : double.NaN));
        }
        return list;
    }
}
