using System.Globalization;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.Weather;

namespace Arctolite.UI.Apps.Weather;

/// <summary>A warning elsewhere in the country, for the list to pick one's own area from.</summary>
sealed class AreaWarning { public string Area { get; set; } = ""; public string Event { get; set; } = ""; public AlertSeverity Severity { get; set; } }

/// <summary>
/// Official warnings in Europe, free and without a key: Germany's weather service by coordinates (through Bright Sky),
/// Norway's by coordinates (MET Norway), and MeteoAlarm's feed of a whole country (CC BY 4.0) for the others. MeteoAlarm
/// mostly names areas without their shapes: a place is matched by a shape where there is one, else by the names of the
/// district and region it lies in, else the person picks the area once. The place itself is never sent to MeteoAlarm.
/// </summary>
static class EuropeAlerts
{
    public const string MeteoCredit = "Alerts: national weather services through MeteoAlarm (CC BY 4.0). There may be a delay; the latest are at meteoalarm.org", GermanCredit = "Alerts: Deutscher Wetterdienst (CC BY 4.0) through Bright Sky", NorwayCredit = "Alerts: MET Norway (CC BY 4.0)";
    static readonly Dictionary<string, string> Feeds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Andorra"] = "andorra", ["Austria"] = "austria", ["Belgium"] = "belgium", ["Bosnia and Herzegovina"] = "bosnia-herzegovina", ["Bosnia & Herzegovina"] = "bosnia-herzegovina", ["Bulgaria"] = "bulgaria", ["Croatia"] = "croatia", ["Cyprus"] = "cyprus", ["Czechia"] = "czechia", ["Czech Republic"] = "czechia", ["Denmark"] = "denmark", ["Estonia"] = "estonia", ["Finland"] = "finland", ["France"] = "france", ["Greece"] = "greece", ["Hungary"] = "hungary", ["Iceland"] = "iceland", ["Ireland"] = "ireland", ["Israel"] = "israel", ["Italy"] = "italy", ["Latvia"] = "latvia", ["Lithuania"] = "lithuania", ["Luxembourg"] = "luxembourg", ["Malta"] = "malta", ["Moldova"] = "moldova", ["Montenegro"] = "montenegro", ["Netherlands"] = "netherlands", ["The Netherlands"] = "netherlands", ["Poland"] = "poland", ["Portugal"] = "portugal", ["North Macedonia"] = "republic-of-north-macedonia", ["Romania"] = "romania", ["Serbia"] = "serbia", ["Slovakia"] = "slovakia", ["Slovenia"] = "slovenia", ["Spain"] = "spain", ["Sweden"] = "sweden", ["Switzerland"] = "switzerland", ["Ukraine"] = "ukraine", ["United Kingdom"] = "united-kingdom",
    };
    public static string CountryOf(string? detail) => (detail ?? "").Split(',')[^1].Trim();
    public static bool Germany(string country) => country.Equals("Germany", StringComparison.OrdinalIgnoreCase); public static bool Norway(string country) => country.Equals("Norway", StringComparison.OrdinalIgnoreCase);
    public static string? Feed(string country) => Feeds.TryGetValue(country, out var f) ? "https://feeds.meteoalarm.org/api/v1/warnings/feeds-" + f : null;
    public static string GermanUrl(double lat, double lon) => $"https://api.brightsky.dev/alerts?lat={ForecastParser.Inv(lat)}&lon={ForecastParser.Inv(lon)}";
    public static string NorwayUrl(double lat, double lon) => $"https://api.met.no/weatherapi/metalerts/2.0/current.json?lang=en&lat={ForecastParser.Inv(lat)}&lon={ForecastParser.Inv(lon)}";

    static string S(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
    static DateTimeOffset? D(string s) => DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    static string Big(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.InvariantCulture) + s[1..];
    static IEnumerable<JsonElement> Items(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    public static List<WeatherAlert> ParseGerman(string json)
    {
        using var doc = JsonDocument.Parse(json); var l = new List<WeatherAlert>(); string area = doc.RootElement.TryGetProperty("location", out var at) ? S(at, "name") is { Length: > 0 } n ? n + (S(at, "state") is { Length: > 0 } st ? ", " + st : "") : "" : "";
        foreach (var a in Items(doc.RootElement, "alerts"))
        {
            if (S(a, "status") is { Length: > 0 } status && status != "actual") continue; string ev = S(a, "event_en") is { Length: > 0 } en ? en : S(a, "event_de").ToLowerInvariant(), id = a.TryGetProperty("alert_id", out var i) ? i.ToString() : ev; string Lang(string k) => S(a, k + "_en") is { Length: > 0 } x ? x : S(a, k + "_de");
            // (Their "minor" is the first of four levels, a plain weather warning.)
            l.Add(new("de|" + ev + "|" + S(a, "onset") + "|" + id, Big(ev), AlertFeeds.Severity(S(a, "severity")), D(S(a, "onset")), D(S(a, "expires")), Lang("headline"), AlertFeeds.Tidy(Lang("description")), AlertFeeds.Tidy(Lang("instruction")), area, "Deutscher Wetterdienst"));
        }
        return l;
    }

    public static List<WeatherAlert> ParseNorway(string json)
    {
        using var doc = JsonDocument.Parse(json); var l = new List<WeatherAlert>();
        foreach (var f in Items(doc.RootElement, "features"))
        {
            if (f.ValueKind != JsonValueKind.Object || !f.TryGetProperty("properties", out var p) || S(p, "status") is not ("Actual" or "") || S(p, "type") == "Cancel") continue; var when = f.TryGetProperty("when", out var w) ? Items(w, "interval").Select(x => D(x.GetString() ?? "")).ToList() : [];
            var name = S(p, "eventAwarenessName") is { Length: > 0 } n ? n : Big(S(p, "event")); var start = when.Count > 0 ? when[0] : null; var more = S(p, "consequences"); var d = S(p, "description") + (more.Length > 0 ? "\n\n" + more : "");
            l.Add(new($"no|{S(p, "event")}|{S(p, "area")}|{start:yyyyMMddHH}|{S(p, "awareness_level")}", name, Level(S(p, "awareness_level"), S(p, "severity")), start, when.Count > 1 ? when[1] : null, S(p, "title"), AlertFeeds.Tidy(d), AlertFeeds.Tidy(S(p, "instruction")), S(p, "area"), "MET Norway"));
        }
        return l;
    }

    /// <summary>"3; orange; Severe": the colour counts; green is no warning.</summary>
    static AlertSeverity Level(string level, string severity) => level.Split(';')[0].Trim() switch { "1" => AlertSeverity.Unknown, "2" => AlertSeverity.Moderate, "3" => AlertSeverity.Severe, "4" => AlertSeverity.Extreme, _ => AlertFeeds.Severity(severity) };

    public sealed record Warning(WeatherAlert Alert, List<string> Areas, List<(double Lat, double Lon)[]> Shapes);
    /// <summary>A country's warnings still in force, in English where the service writes it.</summary>
    public static List<Warning> ParseMeteo(string json, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(json); var l = new List<(string Id, Warning W)>(); var old = new HashSet<string>();
        foreach (var w in Items(doc.RootElement, "warnings"))
        {
            if (w.ValueKind != JsonValueKind.Object || !w.TryGetProperty("alert", out var a) || a.ValueKind != JsonValueKind.Object) continue; foreach (var r in S(a, "references").Split(' ', StringSplitOptions.RemoveEmptyEntries)) if (r.Split(',') is { Length: >= 2 } parts) old.Add(parts[1]);
            if (S(a, "status") is not ("Actual" or "") || S(a, "msgType") == "Cancel") continue; var infos = Items(a, "info").ToList(); if (infos.Count == 0) continue;
            var lang = infos.Select(i => S(i, "language")).FirstOrDefault(x => x.StartsWith("en", StringComparison.OrdinalIgnoreCase)) ?? S(infos[0], "language");
            foreach (var i in infos.Where(i => S(i, "language") == lang))
            {
                string level = Items(i, "parameter").Where(p => S(p, "valueName") == "awareness_level").Select(p => S(p, "value")).FirstOrDefault() ?? ""; if (level.StartsWith('1')) continue;
                var start = D(S(i, "onset")) ?? D(S(i, "effective")); var end = D(S(i, "expires")); if (end is { } e && e <= now) continue; var areas = new List<string>(); var shapes = new List<(double, double)[]>();
                foreach (var at in Items(i, "area")) { areas.AddRange(S(at, "areaDesc").Split(['|', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); foreach (var p in Items(at, "polygon")) if (Shape(p.ValueKind == JsonValueKind.String ? p.GetString()! : "") is { Length: > 2 } s) shapes.Add(s); }
                if (areas.Count == 0 && shapes.Count == 0) continue; var kind = S(i, "event"); var id = $"ma|{kind}|{string.Join(",", areas.Take(3))}|{start:yyyyMMddHH}|{level.Split(';')[0]}";
                l.Add((S(a, "identifier"), new(new(id, Big(kind), Level(level, S(i, "severity")), start, end, S(i, "headline"), AlertFeeds.Tidy(S(i, "description")), AlertFeeds.Tidy(S(i, "instruction")), string.Join(", ", areas), S(i, "senderName")), areas, shapes)));
            }
        }
        return [.. l.Where(x => !old.Contains(x.Id)).Select(x => x.W).DistinctBy(w => w.Alert.Id)];
    }
    static (double, double)[] Shape(string s)
    {
        var l = new List<(double, double)>(); foreach (var p in s.Split(' ', StringSplitOptions.RemoveEmptyEntries)) if (p.Split(',') is [var a, var b] && double.TryParse(a, CultureInfo.InvariantCulture, out var la) && double.TryParse(b, CultureInfo.InvariantCulture, out var lo)) l.Add((la, lo)); return [.. l];
    }
    internal static bool Inside((double Lat, double Lon)[] s, double lat, double lon)
    {
        bool inside = false; for (int i = 0, j = s.Length - 1; i < s.Length; j = i++) if (s[i].Lat > lat != s[j].Lat > lat && lon < (s[j].Lon - s[i].Lon) * (lat - s[i].Lat) / (s[j].Lat - s[i].Lat) + s[i].Lon) inside = !inside; return inside;
    }

    // Names: "Hautes Alpes" is "Hautes-Alpes", "Province of Milan" is "Milan"; a few regions go by another name in English.
    static readonly Dictionary<string, string> Own = new()
    {
        ["lombardy"] = "lombardia", ["tuscany"] = "toscana", ["sicily"] = "sicilia", ["sardinia"] = "sardegna", ["piedmont"] = "piemonte", ["apulia"] = "puglia", ["aostavalley"] = "valledaosta", ["trentinoaltoadigesouthtyrol"] = "trentinoaltoadige", ["friuliveneziagiulia"] = "friuliveneziagiulia", ["latium"] = "lazio", ["thewest"] = "west",
        ["lisbon"] = "lisboa", ["azores"] = "acores", ["vienna"] = "wien", ["tyrol"] = "tirol", ["loweraustria"] = "niederosterreich", ["upperaustria"] = "oberosterreich", ["styria"] = "steiermark", ["carinthia"] = "karnten", ["prague"] = "praha", ["crete"] = "kriti", ["attica"] = "attiki", ["corsica"] = "corse", ["seville"] = "sevilla", ["copenhagen"] = "kobenhavn", ["warsaw"] = "warszawa", ["masovia"] = "mazowieckie", ["silesia"] = "slaskie", ["lesserpoland"] = "malopolskie", ["bucharest"] = "bucuresti", ["northholland"] = "noordholland", ["southholland"] = "zuidholland", ["catalonia"] = "cataluna", ["stockholms"] = "stockholm",
    };
    static readonly HashSet<string> Plain = ["province", "provincia", "district", "distrito", "region", "county", "of", "the", "departement", "department", "municipality", "voivodeship", "canton", "state", "metropolitan", "city", "lan", "powiat", "judetul"];
    internal static string Same(string name)
    {
        var words = new StringBuilder(); foreach (var c in name.Normalize(NormalizationForm.FormD)) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) words.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) switch { 'ø' => 'o', 'ł' => 'l', 'đ' => 'd', var x => x } : c is '\'' or '’' ? "" : " ");
        var all = words.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries); var kept = string.Concat(all.Where(w => !Plain.Contains(w))); if (kept.Length == 0) kept = string.Concat(all); return Own.GetValueOrDefault(kept, kept);
    }
    /// <summary>The warnings for a place, and whether its area is known at all (else the person can pick it).</summary>
    public static (List<WeatherAlert> Here, bool Known) For(List<Warning> all, double lat, double lon, IReadOnlyList<string> names, bool picked)
    {
        var mine = names.Select(Same).Where(n => n.Length > 1).ToHashSet(); var here = all.Where(w => w.Shapes.Count > 0 ? w.Shapes.Any(s => Inside(s, lat, lon)) : w.Areas.Any(a => mine.Contains(Same(a)))).Select(w => w.Alert).ToList();
        return (here, picked || here.Count > 0 || all.Count == 0 || all.All(w => w.Shapes.Count > 0));
    }
}
