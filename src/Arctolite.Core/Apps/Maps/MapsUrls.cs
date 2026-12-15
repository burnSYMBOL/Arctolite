using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Maps;

/// <summary>How a route is travelled (Google's <c>travelmode</c>).</summary>
public enum TravelMode { Drive = 0, Walk = 1, Transit = 2, Bike = 3 }

/// <summary>The map underneath (Google's <c>basemap</c>).</summary>
public enum BaseMap { Map = 0, Satellite = 1, Terrain = 2 }

/// <summary>What's drawn on top of the map (Google's <c>layer</c>).</summary>
public enum MapOverlay { None = 0, Traffic = 1, Transit = 2, Bicycling = 3 }

/// <summary>Where the page may go: stay in Maps, or open outside (Arctolite Browser).</summary>
public enum MapsNav { Stay, Outside }

/// <summary>A point on the map with the zoom level, read from a Google Maps address.</summary>
public readonly record struct MapView(double Latitude, double Longitude, double Zoom);

/// <summary>What a Google Maps address shows: a place's name or a search, and the map's centre when it's in the address.</summary>
/// <param name="Title">A readable name ("Eiffel Tower", "coffee near me", "Directions"), or null.</param>
/// <param name="Query">What to search for to find it again (the name or the search), or null.</param>
public sealed record MapsPlace(string? Title, string? Query, MapView? View, bool IsDirections);

/// <summary>
/// Google Maps addresses. Searching, directions, map layers and Street View use Google's documented "Maps URLs"
/// (https://developers.google.com/maps/documentation/urls/get-started: <c>api=1</c>, no API key). Centring on a
/// point uses the site's own <c>/maps/@lat,lng,zoomz</c> form. No WPF in this file (it's tested directly).
/// </summary>
public static class MapsUrls
{
    public const string Home = "https://www.google.com/maps";
    const string Base = "https://www.google.com/maps";
    public const int MinZoom = 1, MaxZoom = 21;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>A coordinate with at most 7 decimals (about a centimetre), invariant culture.</summary>
    public static string Coord(double v) => Math.Round(v, 7).ToString("0.#######", Inv);

    static string Zoom(double z) => Math.Round(Math.Clamp(z, MinZoom, MaxZoom), 2).ToString("0.##", Inv);

    static string Esc(string s) => Uri.EscapeDataString(s.Trim());

    public static bool ValidLatLng(double lat, double lng) =>
        double.IsFinite(lat) && double.IsFinite(lng) && lat is >= -90 and <= 90 && lng is >= -180 and <= 180;

    /// <summary>A search ("pizza in Rome", an address, a place name): Google's documented search URL.</summary>
    public static string Search(string query) => $"{Base}/search/?api=1&query={Esc(query)}";

    /// <summary>The map centred on a point (no pin).</summary>
    public static string At(double lat, double lng, double zoom) => $"{Base}/@{Coord(lat)},{Coord(lng)},{Zoom(zoom)}z";

    /// <summary>A dropped pin on a point, centred there.</summary>
    public static string Pin(double lat, double lng, double zoom = 17) =>
        $"{Base}/place/{Coord(lat)},{Coord(lng)}/@{Coord(lat)},{Coord(lng)},{Zoom(zoom)}z";

    public static string ModeName(TravelMode m) => m switch
    {
        TravelMode.Walk => "walking",
        TravelMode.Transit => "transit",
        TravelMode.Bike => "bicycling",
        _ => "driving",
    };

    /// <summary>
    /// Directions (Google's documented <c>/maps/dir/?api=1</c>). No <paramref name="origin"/>: Google asks for the start
    /// (or uses its own idea of where you are).
    /// </summary>
    public static string Directions(string? origin, string destination, TravelMode mode)
    {
        var sb = new StringBuilder(Base).Append("/dir/?api=1");
        if (!string.IsNullOrWhiteSpace(origin)) sb.Append("&origin=").Append(Esc(origin));
        if (!string.IsNullOrWhiteSpace(destination)) sb.Append("&destination=").Append(Esc(destination));
        sb.Append("&travelmode=").Append(ModeName(mode));
        return sb.ToString();
    }

    /// <summary>"lat,lng" for a directions origin or destination.</summary>
    public static string LatLng(double lat, double lng) => Coord(lat) + "," + Coord(lng);

    public static string BaseName(BaseMap b) => b switch { BaseMap.Satellite => "satellite", BaseMap.Terrain => "terrain", _ => "roadmap" };

    public static string OverlayName(MapOverlay o) => o switch
    {
        MapOverlay.Traffic => "traffic",
        MapOverlay.Transit => "transit",
        MapOverlay.Bicycling => "bicycling",
        _ => "none",
    };

    /// <summary>The map with a base map and overlay (Google's documented <c>map_action=map</c>), centred on <paramref name="view"/> when known.</summary>
    public static string Layers(BaseMap basemap, MapOverlay overlay, MapView? view)
    {
        var sb = new StringBuilder(Base).Append("/@?api=1&map_action=map");
        if (view is { } v && ValidLatLng(v.Latitude, v.Longitude))
            sb.Append("&center=").Append(Esc(LatLng(v.Latitude, v.Longitude)))
              .Append("&zoom=").Append(((int)Math.Round(Math.Clamp(v.Zoom, MinZoom, MaxZoom))).ToString(Inv));
        sb.Append("&basemap=").Append(BaseName(basemap)).Append("&layer=").Append(OverlayName(overlay));
        return sb.ToString();
    }

    /// <summary>Street View at a point (Google's documented <c>map_action=pano</c>).</summary>
    public static string StreetView(double lat, double lng) => $"{Base}/@?api=1&map_action=pano&viewpoint={Esc(LatLng(lat, lng))}";

    /// <summary>The same view zoomed in or out by <paramref name="delta"/> levels; null when the address has no view.</summary>
    public static string? ZoomBy(string? url, double delta)
    {
        if (ParseView(url) is not { } v) return null;
        return At(v.Latitude, v.Longitude, Math.Clamp(Math.Round(v.Zoom) + delta, MinZoom, MaxZoom));
    }

    // ───────── reading addresses ─────────

    // "@48.8583701,2.2944813,17z" (map), "...,1234m" (satellite: metres across), "...,3a,75y,..." (Street View).
    static readonly Regex AtRx = new(@"@(-?\d{1,3}(?:\.\d+)?),(-?\d{1,3}(?:\.\d+)?)(?:,(\d+(?:\.\d+)?)([zma]))?", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    static readonly Regex PairRx = new(@"^\s*(-?\d{1,3}(?:\.\d+)?)\s*,\s*(-?\d{1,3}(?:\.\d+)?)\s*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// The centre and zoom in a Google Maps address (<c>@lat,lng,15z</c>, a satellite view's metres, Street View's
    /// <c>3a</c>, or the documented <c>center=</c>/<c>viewpoint=</c> and <c>zoom=</c>). Null when there isn't one.
    /// </summary>
    public static MapView? ParseView(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var m = AtRx.Match(url);
        if (m.Success && TryPair(m.Groups[1].Value, m.Groups[2].Value, out var lat, out var lng))
        {
            double zoom = 15;
            if (m.Groups[3].Success && double.TryParse(m.Groups[3].Value, NumberStyles.Float, Inv, out var n))
                zoom = m.Groups[4].Value switch
                {
                    "z" => n,
                    // Metres shown across the map: about 40,000 km at zoom 0, halving each level.
                    "m" => n > 0 ? Math.Log2(40_000_000 / n) : 15,
                    _ => 18, // Street View
                };
            return new MapView(lat, lng, Math.Clamp(zoom, MinZoom, MaxZoom));
        }
        var q = Query(url);
        foreach (var key in new[] { "center", "viewpoint", "ll" })
            if (q.TryGetValue(key, out var c) && PairRx.Match(c) is { Success: true } pm && TryPair(pm.Groups[1].Value, pm.Groups[2].Value, out lat, out lng))
            {
                double zoom = q.TryGetValue("zoom", out var zs) && double.TryParse(zs, NumberStyles.Float, Inv, out var z) ? z
                    : q.TryGetValue("z", out zs) && double.TryParse(zs, NumberStyles.Float, Inv, out z) ? z : 15;
                return new MapView(lat, lng, Math.Clamp(zoom, MinZoom, MaxZoom));
            }
        return null;
    }

    /// <summary>"48.85, 2.29" as coordinates (checked to be on Earth).</summary>
    public static bool TryParseLatLng(string? text, out double lat, out double lng)
    {
        lat = lng = double.NaN;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = PairRx.Match(text);
        return m.Success && TryPair(m.Groups[1].Value, m.Groups[2].Value, out lat, out lng);
    }

    static bool TryPair(string a, string b, out double lat, out double lng)
    {
        lng = double.NaN;
        if (!double.TryParse(a, NumberStyles.Float, Inv, out lat) || !double.TryParse(b, NumberStyles.Float, Inv, out lng)) return false;
        return ValidLatLng(lat, lng);
    }

    /// <summary>The query string as a dictionary (first value wins; '+' is a space).</summary>
    public static Dictionary<string, string> Query(string url)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int q = url.IndexOf('?');
        if (q < 0) return d;
        var s = url[(q + 1)..];
        int hash = s.IndexOf('#');
        if (hash >= 0) s = s[..hash];
        foreach (var part in s.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            string k = Decode(eq < 0 ? part : part[..eq]), v = eq < 0 ? "" : Decode(part[(eq + 1)..]);
            d.TryAdd(k, v);
        }
        return d;
    }

    /// <summary>Percent-decoding with '+' as a space (how Google writes place names in paths and queries).</summary>
    public static string Decode(string s)
    {
        try { return Uri.UnescapeDataString(s.Replace('+', ' ')); } catch { return s.Replace('+', ' '); }
    }

    /// <summary>
    /// What a Google Maps address is showing: <c>/maps/place/NAME/…</c>, <c>/maps/search/QUERY/…</c>, the documented
    /// <c>query=</c>, or directions; with the map's centre when it's in the address.
    /// </summary>
    public static MapsPlace Describe(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return new(null, null, null, false);
        var view = ParseView(url);
        var segs = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        int maps = Array.FindIndex(segs, s => s.Equals("maps", StringComparison.OrdinalIgnoreCase));
        string? Seg(int i) => i >= 0 && i < segs.Length && !segs[i].StartsWith('@') && !segs[i].StartsWith("data=", StringComparison.Ordinal) ? Decode(segs[i]).Trim() : null;
        var q = Query(url);
        if (maps >= 0 && maps + 1 < segs.Length)
        {
            var kind = segs[maps + 1].ToLowerInvariant();
            if (kind == "dir") return new("Directions", null, view, true);
            if (kind is "place" or "search")
            {
                var name = Seg(maps + 2);
                if (string.IsNullOrEmpty(name) && q.TryGetValue("query", out var qq)) name = qq.Trim();
                if (!string.IsNullOrEmpty(name))
                {
                    // A dropped pin "48.85,2.29": its coordinates are the place (and the view, if the address had none).
                    if (TryParseLatLng(name, out var lat, out var lng)) return new(Coord(lat) + ", " + Coord(lng), LatLng(lat, lng), view ?? new MapView(lat, lng, 17), false);
                    return new(name, name, view, false);
                }
            }
        }
        if (q.TryGetValue("q", out var text) && text.Trim().Length > 0) return new(text.Trim(), text.Trim(), view, false);
        return new(null, null, view, false);
    }

    // ───────── which addresses belong to Maps ─────────

    // google.com, google.de, google.co.uk, google.com.au, google.cat, with any subdomain (www., maps., consent.).
    // Not any three-letter ending: google.xyz or google.top aren't Google's.
    static readonly Regex GoogleHostRx = new(@"^(?:[a-z0-9-]+\.)*google\.(?:com|co|cat|[a-z]{2})(?:\.[a-z]{2})?$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static bool IsGoogleHost(string host) => GoogleHostRx.IsMatch(host.TrimEnd('.'));

    /// <summary>Google's cookie consent page (consent.google.com and its country versions).</summary>
    public static bool IsConsent(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.StartsWith("consent.", StringComparison.OrdinalIgnoreCase) && IsGoogleHost(u.Host);

    /// <summary>An address that opens Google Maps (google.*/maps, maps.google.*, maps.app.goo.gl, goo.gl/maps).</summary>
    public static bool IsMapsUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return false;
        var host = u.Host.ToLowerInvariant();
        if (host == "maps.app.goo.gl") return true;
        if (host == "goo.gl") return u.AbsolutePath.StartsWith("/maps", StringComparison.OrdinalIgnoreCase);
        if (!IsGoogleHost(host)) return false;
        return host.StartsWith("maps.", StringComparison.Ordinal) || u.AbsolutePath.Equals("/maps", StringComparison.OrdinalIgnoreCase)
            || u.AbsolutePath.StartsWith("/maps/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether the map's page may go to <paramref name="url"/> itself: Google Maps, Google's consent, sign-in and
    /// "unusual traffic" pages stay; everything else (a business's website, Google Search) opens outside.
    /// </summary>
    public static MapsNav Classify(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return MapsNav.Stay;
        if (url.StartsWith("about:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return MapsNav.Stay;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return MapsNav.Outside;
        if (IsMapsUrl(url)) return MapsNav.Stay;
        var host = u.Host.ToLowerInvariant();
        if (host == "accounts.google.com" || host.StartsWith("consent.", StringComparison.Ordinal) && IsGoogleHost(host)) return MapsNav.Stay;
        if (IsGoogleHost(host))
        {
            var path = u.AbsolutePath;
            if (path is "" or "/" || path.StartsWith("/sorry", StringComparison.OrdinalIgnoreCase)) return MapsNav.Stay;
        }
        return MapsNav.Outside;
    }

    static readonly HashSet<string> TrackingParams = new(StringComparer.OrdinalIgnoreCase) { "entry", "g_ep", "ved", "sa", "source", "ucbcb", "shorturl", "coh", "skid", "authuser" };

    /// <summary>The address to share: Google's tracking and session bits (<c>entry=</c>, <c>g_ep=</c>…) removed.</summary>
    public static string ShareLink(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return url;
        int q = url.IndexOf('?');
        if (q < 0) return url;
        string head = url[..q], rest = url[(q + 1)..], hash = "";
        int h = rest.IndexOf('#');
        if (h >= 0) { hash = rest[h..]; rest = rest[..h]; }
        var keep = rest.Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !TrackingParams.Contains(Decode(p.Split('=')[0]))).ToList();
        return head + (keep.Count > 0 ? "?" + string.Join('&', keep) : "") + hash;
    }
}
