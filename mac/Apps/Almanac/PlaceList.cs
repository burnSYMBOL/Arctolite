using System.Globalization;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.AI.Tools;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Calendar;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Almanac;

/// <summary>
/// Places without the internet: the built-in list (big cities, capitals, states and provinces) and the towns macOS
/// keeps for its time zones (public domain), coordinates typed by hand, and a likely time zone for a point.
/// </summary>
public static class PlaceList
{
    public sealed record Town(string Name, string Detail, double Lat, double Lon, string? Zone, bool Region);

    static readonly Lazy<List<Town>> Loaded = new(Load);
    public static IReadOnlyList<Town> All => Loaded.Value;

    static List<Town> Load()
    {
        var list = Gazetteer.BuiltInPlaces().Select(p => new Town(p.Name, p.Detail, p.Latitude, p.Longitude, p.TimeZone, Gazetteer.IsCity(p.Name) is false)).ToList();
        var had = list.Select(t => t.Name + "|" + t.Detail).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var line in File.ReadLines("/usr/share/zoneinfo/zone.tab"))
            {
                if (line.StartsWith('#') || line.Split('\t') is not [var cc, var at, var zone, ..] || Iso(at) is not { } p) continue;
                var name = zone[(zone.LastIndexOf('/') + 1)..].Replace('_', ' '); var country = Places.CountryName(cc);
                if (had.Add(name + "|" + country)) list.Add(new Town(name, country, p.Latitude, p.Longitude, zone, false));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Note("zone.tab: " + e.Message); }
        return list;
    }

    /// <summary>"+404251-0740023" or "+5130-00007" (ISO 6709).</summary>
    static GeoPoint? Iso(string s)
    {
        int cut = s.LastIndexOfAny(['+', '-']); if (cut < 1) return null;
        static double? Part(string t, int deg)
        {
            var d = t[1..]; if (d.Length < deg + 2 || !d.All(char.IsAsciiDigit)) return null;
            double v = int.Parse(d[..deg]) + int.Parse(d.Substring(deg, 2)) / 60.0 + (d.Length >= deg + 4 ? int.Parse(d.Substring(deg + 2, 2)) / 3600.0 : 0); return t[0] == '-' ? -v : v;
        }
        return Part(s[..cut], 2) is { } la && Part(s[cut..], 3) is { } lo ? new GeoPoint(la, lo) : null;
    }

    static string Plain(string s) => string.Concat(s.Normalize(System.Text.NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant().Trim();

    /// <summary>Places whose name starts with the text (then whose name or country has it), best first. "Paris, France" works too.</summary>
    public static List<Town> Search(string text, int max = 8)
    {
        var parts = text.Split(',', 2); string t = Plain(parts[0]), more = parts.Length > 1 ? Plain(parts[1]) : ""; if (t.Length < 2) return [];
        return All.Select(p => (p, n: Plain(p.Name), d: Plain(p.Detail))).Where(x => more.Length == 0 || x.d.Contains(more))
            .Select(x => (x.p, score: x.n == t ? 0 : x.n.StartsWith(t) ? 1 : x.n.Contains(" " + t) ? 2 : x.d.StartsWith(t) ? 3 : 9)).Where(x => x.score < 9)
            .OrderBy(x => x.score).ThenBy(x => x.p.Region).ThenBy(x => x.p.Name, StringComparer.CurrentCulture).Take(max).Select(x => x.p).ToList();
    }

    public static double Km(double la1, double lo1, double la2, double lo2) => AstroMath.Separation(lo1, la1, lo2, la2) * 111.195;

    /// <summary>Time zones in use near a point, the nearest town's first.</summary>
    public static List<(string Zone, string Town, double Km)> ZonesNear(double lat, double lon, int max = 4) =>
        All.Where(p => p.Zone is not null && !p.Region).Select(p => (Zone: p.Zone!, Town: p.Name, Km: Km(lat, lon, p.Lat, p.Lon))).OrderBy(x => x.Km).DistinctBy(x => x.Zone).Where(x => x.Km < 2500 && Zone(x.Zone) is not null).Take(max).ToList();

    public static TimeZoneInfo? Zone(string? id) => id is null ? null : TimeZoneMap.Find(id);

    static readonly Regex Number = new(@"([NSEW])?\s*([-+−]?\d{1,3}(?:[.,]\d+)?)\s*(?:°|º|d(?=\s|\d))?\s*(?:(\d{1,2}(?:\.\d+)?)\s*['′’])?\s*(?:(\d{1,2}(?:\.\d+)?)\s*(?:""|″|”|''))?\s*([NSEW])?", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>"39.10, -84.51", "39°6′N 84°31′W", "S 33.9 E 151.2": the point, or null when it isn't one.</summary>
    public static GeoPoint? Parse(string text)
    {
        // A comma between digits is a decimal comma only when something else parts the two numbers.
        text = text.Trim(); if (Regex.Matches(text, @"\d,\d").Count == 1 && !text.Contains(';')) text = text.Replace(",", " ; ");
        if (Regex.IsMatch(text, @"[^\d\s.,;:+\-−°º'′’""″”NSEWnsewd/]")) return null;
        // "S 33.9 E 151.2": the letters stand before their numbers.
        if (text.Length > 0 && char.IsLetter(text[0])) text = Regex.Replace(text, @"([NSEWnsew])\s*([-+]?\d[^NSEWnsew]*)", x => x.Groups[2].Value.Trim().TrimEnd(',', ';') + x.Groups[1].Value + " ");
        var m = Number.Matches(text).Where(x => x.Groups[2].Success).ToList(); if (m.Count != 2) return null;
        double? la = null, lo = null;
        for (int i = 0; i < 2; i++)
        {
            double G(int g) => m[i].Groups[g].Success ? double.Parse(m[i].Groups[g].Value.Replace(',', '.').Replace('−', '-'), CultureInfo.InvariantCulture) : 0;
            double d = G(2), v = Math.Abs(d) + G(3) / 60 + G(4) / 3600; if (G(3) >= 60 || G(4) >= 60) return null; if (d < 0 || m[i].Groups[2].Value[0] is '-' or '−') v = -v;
            var side = (m[i].Groups[5].Success ? m[i].Groups[5].Value : m[i].Groups[1].Value).ToUpperInvariant(); if (side is "S" or "W") v = -Math.Abs(v);
            if (side is "N" or "S") la = v; else if (side is "E" or "W") lo = v; else if (i == 0 && la is null) la = v; else if (lo is null) lo = v; else la = v;
        }
        return la is { } a && lo is { } o && Math.Abs(a) <= 90 && Math.Abs(o) <= 180 ? new GeoPoint(a, o) : null;
    }

    /// <summary>"39.10° N, 84.51° W".</summary>
    public static string Label(double lat, double lon) => string.Create(CultureInfo.CurrentCulture, $"{Math.Abs(lat):0.00}° {(lat < 0 ? "S" : "N")}, {Math.Abs(lon):0.00}° {(lon < 0 ? "W" : "E")}");
}
