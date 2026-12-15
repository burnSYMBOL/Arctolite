using System.Globalization;

namespace Arctolite.Core.Apps.Maps;

public enum MapsTargetKind
{
    /// <summary>A Google Maps address: open it as it is.</summary>
    Url,
    /// <summary>A point (from geo: or "lat,lng").</summary>
    Point,
    /// <summary>Text to search for (an address, a place, "coffee").</summary>
    Search,
    /// <summary>A web address that isn't Google Maps.</summary>
    Unsupported,
}

/// <summary>Where an argument or the search box sends the map.</summary>
public sealed record MapsTarget(MapsTargetKind Kind, string? Url = null, string? Query = null, double Latitude = double.NaN, double Longitude = double.NaN, double Zoom = 17, string? Label = null)
{
    /// <summary>The Google Maps address to open (null for <see cref="MapsTargetKind.Unsupported"/>).</summary>
    public string? ToUrl() => Kind switch
    {
        MapsTargetKind.Url => Url,
        MapsTargetKind.Point => MapsUrls.Pin(Latitude, Longitude, Zoom),
        MapsTargetKind.Search => MapsUrls.Search(Query ?? ""),
        _ => null,
    };

    /// <summary>What to remember in the recent searches (null: nothing).</summary>
    public string? RecentText => Kind switch
    {
        MapsTargetKind.Search => Query,
        MapsTargetKind.Point => Label is { Length: > 0 } ? Label : MapsUrls.LatLng(Latitude, Longitude),
        _ => null,
    };
}

/// <summary>
/// Reads what Maps was opened with (a <c>geo:</c> link, a Google Maps address, coordinates or an address) and what
/// was typed in the search box. No WPF.
/// </summary>
public static class MapsArgument
{
    /// <summary>What the directions sheet shows for "start where I am".</summary>
    public const string MyLocation = "My location";

    /// <summary>Blank, "My location", "Your location" or "Current location": start from the device's position.</summary>
    public static bool IsMyLocation(string? text)
    {
        var t = text?.Trim() ?? "";
        return t.Length == 0 || t.Equals(MyLocation, StringComparison.OrdinalIgnoreCase) || t.Equals("Your location", StringComparison.OrdinalIgnoreCase)
            || t.Equals("Current location", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Null for nothing (just open the map).</summary>
    public static MapsTarget? Parse(string? arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) return null;
        var s = arg.Trim().Trim('"').Trim();
        if (s.Length == 0) return null;
        if (s.StartsWith("geo:", StringComparison.OrdinalIgnoreCase)) return ParseGeo(s);
        if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return MapsUrls.IsMapsUrl(s) ? new MapsTarget(MapsTargetKind.Url, Url: s) : new MapsTarget(MapsTargetKind.Unsupported, Url: s);
        // "maps.google.com/…" or "www.google.com/maps/…" typed without the scheme.
        if (!s.Contains(' ') && (s.StartsWith("maps.google.", StringComparison.OrdinalIgnoreCase) || s.StartsWith("www.google.", StringComparison.OrdinalIgnoreCase) || s.StartsWith("maps.app.goo.gl/", StringComparison.OrdinalIgnoreCase))
            && MapsUrls.IsMapsUrl("https://" + s))
            return new MapsTarget(MapsTargetKind.Url, Url: "https://" + s);
        if (MapsUrls.TryParseLatLng(s, out var lat, out var lng)) return new MapsTarget(MapsTargetKind.Point, Latitude: lat, Longitude: lng);
        return new MapsTarget(MapsTargetKind.Search, Query: s);
    }

    /// <summary>
    /// RFC 5870 <c>geo:lat,lng[,alt][;u=…]</c> plus the widely used <c>?q=</c> (a search, or "lat,lng(Label)") and
    /// <c>z=</c> (zoom). <c>geo:0,0?q=…</c> is a search.
    /// </summary>
    static MapsTarget? ParseGeo(string s)
    {
        var body = s[4..].TrimStart('/');
        string path = body, query = "";
        int qi = body.IndexOf('?');
        if (qi >= 0) { path = body[..qi]; query = body[(qi + 1)..]; }
        var q = MapsUrls.Query("?" + query);
        double zoom = 17;
        if (q.TryGetValue("z", out var zs) && double.TryParse(zs, NumberStyles.Float, CultureInfo.InvariantCulture, out var z)) zoom = Math.Clamp(z, MapsUrls.MinZoom, MapsUrls.MaxZoom);

        // Parameters after ';' (crs, u) don't matter for the map.
        var coords = MapsUrls.Decode(path.Split(';')[0]).Split(',');
        double lat = double.NaN, lng = double.NaN;
        bool hasPoint = coords.Length >= 2
            && double.TryParse(coords[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out lat)
            && double.TryParse(coords[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out lng)
            && MapsUrls.ValidLatLng(lat, lng);

        if (q.TryGetValue("q", out var text) && text.Trim().Length > 0)
        {
            text = text.Trim();
            // "48.85,2.29(Eiffel Tower)": a labelled point.
            string? label = null;
            int open = text.IndexOf('(');
            if (open > 0 && text.EndsWith(')'))
            {
                label = text[(open + 1)..^1].Trim();
                var point = text[..open];
                if (MapsUrls.TryParseLatLng(point, out var plat, out var plng))
                    return new MapsTarget(MapsTargetKind.Point, Latitude: plat, Longitude: plng, Zoom: zoom, Label: label.Length > 0 ? label : null);
            }
            if (MapsUrls.TryParseLatLng(text, out var tlat, out var tlng))
                return new MapsTarget(MapsTargetKind.Point, Latitude: tlat, Longitude: tlng, Zoom: zoom);
            return new MapsTarget(MapsTargetKind.Search, Query: text);
        }
        // geo:0,0 with nothing else means "no place".
        if (!hasPoint || lat == 0 && lng == 0) return null;
        return new MapsTarget(MapsTargetKind.Point, Latitude: lat, Longitude: lng, Zoom: zoom);
    }
}
