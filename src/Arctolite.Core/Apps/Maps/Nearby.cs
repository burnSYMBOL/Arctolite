using System.Globalization;
using System.Net;
using System.Text.Json;
using Arctolite.Core.Apps.Maps.Offline;

namespace Arctolite.Core.Apps.Maps;

/// <summary>A kind of place to look for nearby, as OpenStreetMap tags.</summary>
/// <param name="Filters">Overpass tag filters; a place matching any of them counts.</param>
public sealed record NearbyCategory(string Key, string Name, string Glyph, string[] Filters);

/// <summary>A place found nearby (from OpenStreetMap).</summary>
public sealed record NearbyPlace(string Id, string Name, double Latitude, double Longitude, double DistanceM, IReadOnlyDictionary<string, string> Tags)
{
    public string? Tag(string key) => Tags.TryGetValue(key, out var v) && v.Length > 0 ? v : null;
    public string? HoursText => Tag("opening_hours");
    public OpeningHours? Hours => OpeningHours.Parse(HoursText);

    /// <summary>"Rue de Rivoli 99, 75001 Paris" from addr:* tags, or null.</summary>
    public string? Address
    {
        get
        {
            var street = string.Join(" ", new[] { Tag("addr:street") ?? Tag("addr:place"), Tag("addr:housenumber") }.Where(s => s is not null));
            var city = string.Join(" ", new[] { Tag("addr:postcode"), Tag("addr:city") }.Where(s => s is not null));
            var all = string.Join(", ", new[] { street, city }.Where(s => s.Length > 0));
            return all.Length > 0 ? all : null;
        }
    }

    /// <summary>"Italian · pizza" (cuisine), the brand, or the kind of place.</summary>
    public string Kind
    {
        get
        {
            if (Tag("cuisine") is { } c) return string.Join(" · ", c.Split(';').Select(x => Pretty(x.Trim())).Take(3));
            var type = Tag("amenity") ?? Tag("shop") ?? Tag("tourism") ?? Tag("leisure") ?? "";
            return Pretty(type);
        }
    }

    public string? Phone => Tag("phone") ?? Tag("contact:phone");
    /// <summary>The website, only when it's an http(s) address.</summary>
    public string? Website => (Tag("website") ?? Tag("contact:website")) is { } w && Uri.TryCreate(w.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? w : "https://" + w, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u.ToString() : null;

    static string Pretty(string s) => s.Length == 0 ? "" : char.ToUpperInvariant(s[0]) + s[1..].Replace('_', ' ');
}

/// <summary>
/// Nearby search with OpenStreetMap data through the public Overpass API (overpass-api.de; no key). Usage policy:
/// well under its ~10,000 requests a day per user, so Arctolite sends one request at a time, at most one every five
/// seconds, names itself in the User-Agent, and keeps answers for an hour per spot and category. No WPF.
/// </summary>
public sealed class NearbySearch
{
    public const string Endpoint = "https://overpass-api.de/api/interpreter";
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan CacheFor = TimeSpan.FromHours(1);
    public const int MaxResults = 60;

    public static readonly IReadOnlyList<NearbyCategory> Categories = new NearbyCategory[]
    {
        new("food", "Food", "", new[] { "[\"amenity\"~\"^(restaurant|fast_food|food_court)$\"]" }),
        new("coffee", "Coffee", "", new[] { "[\"amenity\"=\"cafe\"]" }),
        new("groceries", "Groceries", "", new[] { "[\"shop\"~\"^(supermarket|convenience|greengrocer|grocery|bakery)$\"]" }),
        new("fuel", "Fuel", "", new[] { "[\"amenity\"=\"fuel\"]" }),
        new("charging", "EV charging", "", new[] { "[\"amenity\"=\"charging_station\"]" }),
        new("pharmacy", "Pharmacy", "", new[] { "[\"amenity\"=\"pharmacy\"]", "[\"healthcare\"=\"pharmacy\"]" }),
        new("atm", "ATM", "", new[] { "[\"amenity\"=\"atm\"]", "[\"amenity\"=\"bank\"][\"atm\"=\"yes\"]" }),
        new("bars", "Bars", "", new[] { "[\"amenity\"~\"^(bar|pub|biergarten)$\"]" }),
        new("hotels", "Hotels", "", new[] { "[\"tourism\"~\"^(hotel|guest_house|hostel|motel)$\"]" }),
        new("parking", "Parking", "", new[] { "[\"amenity\"=\"parking\"][\"access\"!~\"^(private|no)$\"]" }),
        new("toilets", "Toilets", "", new[] { "[\"amenity\"=\"toilets\"]" }),
        new("hospital", "Hospital", "", new[] { "[\"amenity\"~\"^(hospital|clinic|doctors)$\"]" }),
    };

    public static NearbyCategory? Category(string key) => Categories.FirstOrDefault(c => c.Key == key);

    /// <summary>The Overpass QL for places of a category within a radius (named ones only; ways and areas by their centre).</summary>
    public static string Query(NearbyCategory c, double lat, double lon, int radiusM)
    {
        radiusM = Math.Clamp(radiusM, 100, 10_000);
        var at = $"(around:{radiusM.ToString(CultureInfo.InvariantCulture)},{MapsUrls.Coord(lat)},{MapsUrls.Coord(lon)})";
        var parts = string.Concat(c.Filters.Select(f => $"nwr{f}[\"name\"]{at};"));
        return $"[out:json][timeout:25];({parts});out center tags {MaxResults * 2};";
    }

    /// <summary>Overpass' JSON to places, nearest first (duplicates and nameless ones dropped).</summary>
    public static List<NearbyPlace> Parse(string json, double lat, double lon)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<NearbyPlace>();
        if (!doc.RootElement.TryGetProperty("elements", out var els) || els.ValueKind != JsonValueKind.Array) return list;
        var seen = new HashSet<string>();
        foreach (var e in els.EnumerateArray())
        {
            var type = e.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (type is not ("node" or "way" or "relation") || !e.TryGetProperty("id", out var idEl)) continue;
            double? la = null, lo = null;
            if (e.TryGetProperty("lat", out var a) && e.TryGetProperty("lon", out var b)) { la = a.GetDouble(); lo = b.GetDouble(); }
            else if (e.TryGetProperty("center", out var c) && c.TryGetProperty("lat", out var ca) && c.TryGetProperty("lon", out var cb)) { la = ca.GetDouble(); lo = cb.GetDouble(); }
            if (la is null || lo is null || !MapsUrls.ValidLatLng(la.Value, lo.Value)) continue;
            var tags = new Dictionary<string, string>(StringComparer.Ordinal);
            if (e.TryGetProperty("tags", out var tg) && tg.ValueKind == JsonValueKind.Object)
                foreach (var p in tg.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String) tags[p.Name] = p.Value.GetString()!;
            if (!tags.TryGetValue("name", out var name) || name.Trim().Length == 0) continue;
            var id = type[0] + idEl.GetRawText();
            if (!seen.Add(id)) continue;
            list.Add(new NearbyPlace(id, name.Trim(), la.Value, lo.Value, TileMath.DistanceM(lat, lon, la.Value, lo.Value), tags));
        }
        return list.OrderBy(p => p.DistanceM).Take(MaxResults).ToList();
    }

    /// <summary>"350 m", "1.2 km".</summary>
    public static string Distance(double m) => m < 950 ? $"{Math.Round(m / 10) * 10:0} m" : (m / 1000).ToString(m < 9500 ? "0.0" : "0", CultureInfo.CurrentCulture) + " km";

    /// <summary>Only places open now (unknown hours are left out too).</summary>
    public static IEnumerable<NearbyPlace> OpenNow(IEnumerable<NearbyPlace> places, DateTime local) =>
        places.Where(p => p.Hours?.State(local) == OpenState.Open);

    // ───────── the client ─────────

    readonly HttpClient _http;
    readonly Func<DateTime> _now;
    readonly SemaphoreSlim _one = new(1, 1);
    readonly Dictionary<string, (DateTime At, List<NearbyPlace> Places)> _cache = new();
    DateTime _last = DateTime.MinValue;

    public NearbySearch(HttpClient http, Func<DateTime>? utcNow = null) { _http = http; _now = utcNow ?? (() => DateTime.UtcNow); }

    /// <summary>The cache key: the spot rounded to about 100 m, the category and the radius.</summary>
    public static string Key(string category, double lat, double lon, int radius) =>
        string.Create(CultureInfo.InvariantCulture, $"{category}|{Math.Round(lat, 3):0.000}|{Math.Round(lon, 3):0.000}|{radius}");

    public async Task<List<NearbyPlace>> SearchAsync(NearbyCategory c, double lat, double lon, int radiusM, CancellationToken ct, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        delay ??= Task.Delay;
        var key = Key(c.Key, lat, lon, radiusM);
        lock (_cache)
            if (_cache.TryGetValue(key, out var hit) && _now() - hit.At < CacheFor) return hit.Places;
        await _one.WaitAsync(ct);
        try
        {
            lock (_cache)
                if (_cache.TryGetValue(key, out var hit) && _now() - hit.At < CacheFor) return hit.Places;
            var wait = _last + MinInterval - _now();
            if (wait > TimeSpan.Zero) await delay(wait, ct);
            _last = _now();
            using var content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("data", Query(c, lat, lon, radiusM)) });
            using var resp = await _http.PostAsync(Endpoint, content, ct);
            if (resp.StatusCode == (HttpStatusCode)429) throw new HttpRequestException("OpenStreetMap's search server is busy. Try again in a minute.");
            if (resp.StatusCode is HttpStatusCode.GatewayTimeout or HttpStatusCode.ServiceUnavailable) throw new HttpRequestException("OpenStreetMap's search server is overloaded. Try again in a minute.");
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct);
            var places = Parse(json, lat, lon);
            lock (_cache)
            {
                _cache[key] = (_now(), places);
                if (_cache.Count > 60)
                    foreach (var old in _cache.OrderBy(kv => kv.Value.At).Take(_cache.Count - 60).Select(kv => kv.Key).ToList()) _cache.Remove(old);
            }
            return places;
        }
        finally { _one.Release(); }
    }
}
