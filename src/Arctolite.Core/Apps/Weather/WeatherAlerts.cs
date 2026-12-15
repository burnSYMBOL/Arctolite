using System.Globalization;
using System.Text.Json;

namespace Arctolite.Core.Apps.Weather;

/// <summary>CAP severity, as the weather services grade their warnings.</summary>
public enum AlertSeverity { Unknown, Minor, Moderate, Severe, Extreme }

/// <summary>Who issues official warnings for a place (the ones Arctolite Weather can read).</summary>
public enum AlertSource { None, NationalWeatherService, EnvironmentCanada }

/// <summary>One official warning, watch, advisory or statement in force for a place.</summary>
public sealed record WeatherAlert(
    string Id,
    string Event,
    AlertSeverity Severity,
    DateTimeOffset? Onset,
    DateTimeOffset? Ends,
    string Headline,
    string Description,
    string Instruction,
    string Area,
    string Sender)
{
    /// <summary>Severe or Extreme: worth a Windows notification.</summary>
    public bool IsSevere => Severity >= AlertSeverity.Severe;

    /// <summary>In force at some point between the two instants (open ends count as "still going").</summary>
    public bool Overlaps(DateTimeOffset from, DateTimeOffset to) =>
        (Onset is not { } s || s < to) && (Ends is not { } e || e > from);
}

/// <summary>
/// Official severe-weather alerts: the US National Weather Service (api.weather.gov, by point) and Environment and
/// Climate Change Canada (api.weather.gc.ca's weather-alerts collection, by a small box around the point, then an exact
/// point-in-area test). Both are free with no key; the NWS asks for a User-Agent naming the app. Other countries:
/// none (MeteoAlarm's feeds are per country, several MB each, and name regions without their shapes, so they can't be
/// matched to a point reliably).
/// </summary>
public static class AlertFeeds
{
    /// <summary>Generic app identification the NWS asks for (no personal details).</summary>
    public const string UserAgent = "Arctolite Weather (github.com/arctolite)";

    public const string NwsCredit = "Alerts: U.S. National Weather Service";
    public const string EcccCredit = "Alerts: Environment and Climate Change Canada";

    /// <summary>
    /// Which service to ask for a place. The country in the place's details decides when it's there ("Texas, United
    /// States"); otherwise a rough box: North America is tried with the NWS first (it answers 400 "out of bounds"
    /// outside the US, then Canada is asked), plus Hawaii, Puerto Rico and the Pacific territories.
    /// </summary>
    public static AlertSource SourceFor(double lat, double lon, string? detail = null)
    {
        if (!double.IsFinite(lat) || !double.IsFinite(lon)) return AlertSource.None;
        var country = (detail ?? "").Split(',').Select(x => x.Trim()).LastOrDefault(x => x.Length > 0);
        if (country is not null && detail!.Contains(','))
        {
            if (country.Equals("United States", StringComparison.OrdinalIgnoreCase) || country.Equals("Puerto Rico", StringComparison.OrdinalIgnoreCase)
                || country.Equals("Guam", StringComparison.OrdinalIgnoreCase) || country.Equals("U.S. Virgin Islands", StringComparison.OrdinalIgnoreCase)
                || country.Equals("American Samoa", StringComparison.OrdinalIgnoreCase) || country.Equals("Northern Mariana Islands", StringComparison.OrdinalIgnoreCase))
                return AlertSource.NationalWeatherService;
            if (country.Equals("Canada", StringComparison.OrdinalIgnoreCase)) return AlertSource.EnvironmentCanada;
            return AlertSource.None; // another country
        }
        if (InNorthAmerica(lat, lon) || InUsPacific(lat, lon)) return AlertSource.NationalWeatherService;
        return AlertSource.None;
    }

    static bool InNorthAmerica(double lat, double lon) => lat is >= 17 and <= 84 && lon is >= -170 and <= -52;
    static bool InUsPacific(double lat, double lon) =>
        lat is >= 18 and <= 23 && lon is >= -161 and <= -154 // Hawaii
        || lat is >= 13 and <= 21 && lon is >= 144 and <= 147 // Guam, Northern Marianas
        || lat is >= -15 and <= -10 && lon is >= -172 and <= -168; // American Samoa

    /// <summary>A place in Canada once the NWS has said it's outside the US.</summary>
    public static bool MaybeCanada(double lat, double lon) => lat is >= 41.6 and <= 84 && lon is >= -141.1 and <= -52;

    public static string NwsUrl(double lat, double lon) =>
        "https://api.weather.gov/alerts/active?point=" + ForecastParser.Inv(Math.Round(lat, 4)) + "," + ForecastParser.Inv(Math.Round(lon, 4));

    public static string EcccUrl(double lat, double lon)
    {
        const double d = 0.01;
        string B(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        return $"https://api.weather.gc.ca/collections/weather-alerts/items?f=json&lang=en&limit=100&bbox={B(lon - d)},{B(lat - d)},{B(lon + d)},{B(lat + d)}";
    }

    /// <summary>Reads api.weather.gov's GeoJSON alert list (cancelled and test messages left out).</summary>
    public static List<WeatherAlert> ParseNws(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<WeatherAlert>();
        if (!doc.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array) return list;
        foreach (var f in features.EnumerateArray())
        {
            if (!f.TryGetProperty("properties", out var p)) continue;
            if (Str(p, "status") is var st && st.Length > 0 && !st.Equals("Actual", StringComparison.OrdinalIgnoreCase)) continue;
            if (Str(p, "messageType").Equals("Cancel", StringComparison.OrdinalIgnoreCase)) continue;
            var ev = Str(p, "event");
            if (ev.Length == 0) continue;
            var ends = When(p, "ends") ?? When(p, "expires");
            list.Add(new WeatherAlert(
                Str(p, "id") is { Length: > 0 } id ? id : Str(f, "id"),
                ev,
                Severity(Str(p, "severity")),
                When(p, "onset") ?? When(p, "effective"),
                ends,
                Str(p, "headline"),
                Tidy(Str(p, "description")),
                Tidy(Str(p, "instruction")),
                Str(p, "areaDesc"),
                Str(p, "senderName")));
        }
        return Sorted(list);
    }

    /// <summary>
    /// Reads ECCC's weather-alerts features: only areas that contain the point (the box query also returns
    /// neighbours), one entry per alert, cancelled/ended ones left out. Severity from the risk colour when given
    /// (red, orange, yellow), else from the type (warning → severe, watch/advisory → moderate, statement → minor).
    /// </summary>
    public static List<WeatherAlert> ParseEccc(string json, double lat, double lon)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<WeatherAlert>();
        if (!doc.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array) return list;
        var seen = new HashSet<string>();
        foreach (var f in features.EnumerateArray())
        {
            if (!f.TryGetProperty("properties", out var p)) continue;
            if (f.TryGetProperty("geometry", out var g) && g.ValueKind == JsonValueKind.Object && !Contains(g, lon, lat)) continue;
            var status = Str(p, "status_en");
            if (status.Equals("cancelled", StringComparison.OrdinalIgnoreCase) || status.Equals("ended", StringComparison.OrdinalIgnoreCase)) continue;
            var name = Str(p, "alert_name_en");
            if (name.Length == 0) continue;
            var ends = When(p, "event_end_datetime") ?? When(p, "expiration_datetime");
            var key = name + "|" + ends?.ToUnixTimeSeconds();
            if (!seen.Add(key)) continue;
            var type = Str(p, "alert_type");
            var colour = Str(p, "risk_colour_en");
            list.Add(new WeatherAlert(
                Str(p, "alert_code") + "|" + Str(p, "feature_id") + "|" + Str(p, "publication_datetime"),
                Title(name),
                EcccSeverity(type, colour),
                When(p, "validity_datetime"),
                ends,
                Title(name) + (Str(p, "feature_name_en") is { Length: > 0 } area ? " for " + area : ""),
                Tidy(Str(p, "alert_text_en")),
                "",
                Str(p, "feature_name_en"),
                "Environment and Climate Change Canada"));
        }
        return Sorted(list);
    }

    static AlertSeverity EcccSeverity(string type, string colour) => colour.ToLowerInvariant() switch
    {
        "red" => AlertSeverity.Extreme,
        "orange" => AlertSeverity.Severe,
        "yellow" => AlertSeverity.Moderate,
        _ => type.ToLowerInvariant() switch
        {
            "warning" => AlertSeverity.Severe,
            "watch" or "advisory" => AlertSeverity.Moderate,
            "statement" => AlertSeverity.Minor,
            _ => AlertSeverity.Unknown,
        },
    };

    public static AlertSeverity Severity(string s) => s.ToLowerInvariant() switch
    {
        "extreme" => AlertSeverity.Extreme,
        "severe" => AlertSeverity.Severe,
        "moderate" => AlertSeverity.Moderate,
        "minor" => AlertSeverity.Minor,
        _ => AlertSeverity.Unknown,
    };

    /// <summary>Most serious first, then soonest.</summary>
    static List<WeatherAlert> Sorted(List<WeatherAlert> list) =>
        list.OrderByDescending(a => a.Severity).ThenBy(a => a.Onset ?? DateTimeOffset.MinValue).ToList();

    /// <summary>Still in force at <paramref name="now"/> (from a cached list).</summary>
    public static List<WeatherAlert> Current(IEnumerable<WeatherAlert> alerts, DateTimeOffset now) =>
        alerts.Where(a => a.Ends is not { } e || e > now).ToList();

    /// <summary>Severe or Extreme alerts not notified before (by id); <paramref name="notified"/> gets their ids.</summary>
    public static List<WeatherAlert> NewSevere(IEnumerable<WeatherAlert> alerts, ISet<string> notified)
    {
        var fresh = new List<WeatherAlert>();
        foreach (var a in alerts)
            if (a.IsSevere && notified.Add(a.Id)) fresh.Add(a);
        return fresh;
    }

    /// <summary>"Until Sat 15:00" / "From Fri 19:00 until Sat 06:00" in the place's own time.</summary>
    public static string TimeText(WeatherAlert a, int utcOffsetSeconds, DateTime localNow, bool clock24)
    {
        string T(DateTimeOffset t)
        {
            var local = t.UtcDateTime.AddSeconds(utcOffsetSeconds);
            string day = local.Date == localNow.Date ? "today" : local.Date == localNow.Date.AddDays(1) ? "tomorrow" : local.ToString("ddd", CultureInfo.CurrentCulture);
            return day + " " + DayStory.Clock(local, clock24);
        }
        bool started = a.Onset is not { } on || on.UtcDateTime.AddSeconds(utcOffsetSeconds) <= localNow;
        if (started) return a.Ends is { } e ? "Until " + T(e) : "In effect";
        return "From " + T(a.Onset!.Value) + (a.Ends is { } e2 ? " until " + T(e2) : "");
    }

    /// <summary>Is the point inside a GeoJSON Polygon or MultiPolygon (x = longitude, y = latitude)?</summary>
    public static bool Contains(JsonElement geometry, double x, double y)
    {
        var type = Str(geometry, "type");
        if (!geometry.TryGetProperty("coordinates", out var c) || c.ValueKind != JsonValueKind.Array) return true; // no shape: trust the box query
        if (type == "Polygon") return InPolygon(c, x, y);
        if (type == "MultiPolygon") return c.EnumerateArray().Any(poly => InPolygon(poly, x, y));
        return true;
    }

    static bool InPolygon(JsonElement rings, double x, double y)
    {
        bool inside = false;
        int n = 0;
        foreach (var ring in rings.EnumerateArray())
        {
            // The first ring is the outline; the rest are holes.
            bool inRing = InRing(ring, x, y);
            if (n++ == 0) { if (!inRing) return false; inside = true; }
            else if (inRing) return false;
        }
        return inside;
    }

    static bool InRing(JsonElement ring, double x, double y)
    {
        var pts = ring.EnumerateArray().Select(p => (X: p[0].GetDouble(), Y: p[1].GetDouble())).ToList();
        bool inside = false;
        for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++)
        {
            var (xi, yi) = pts[i];
            var (xj, yj) = pts[j];
            if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }

    static string Str(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static DateTimeOffset? When(JsonElement e, string k) =>
        Str(e, k) is { Length: > 0 } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    /// <summary>Joins the hard-wrapped lines of a bulletin back into paragraphs.</summary>
    public static string Tidy(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var paras = text.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(p => string.Join(" ", p.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)))
            .Where(p => p.Length > 0);
        return string.Join("\n\n", paras);
    }

    static string Title(string s) => s.Length == 0 ? s : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s);
}
