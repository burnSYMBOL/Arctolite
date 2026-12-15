namespace Arctolite.Core.Apps.Maps;

/// <summary>Links that open a point in Google Maps or on openstreetmap.org (for sharing). No WPF.</summary>
public static class PlaceLinks
{
    /// <summary>Google's documented cross-platform link (opens the app on phones, the website elsewhere).</summary>
    public static string GoogleMaps(double lat, double lon) => "https://www.google.com/maps/search/?api=1&query=" + MapsUrls.LatLng(lat, lon);

    public static string OpenStreetMap(double lat, double lon, int zoom = 17)
    {
        zoom = Math.Clamp(zoom, 1, 19);
        return $"https://www.openstreetmap.org/?mlat={MapsUrls.Coord(lat)}&mlon={MapsUrls.Coord(lon)}#map={zoom}/{MapsUrls.Coord(lat)}/{MapsUrls.Coord(lon)}";
    }

    /// <summary>"geo:" URI (RFC 5870), which phones and Windows map apps open.</summary>
    public static string Geo(double lat, double lon, string? label = null) =>
        "geo:" + MapsUrls.LatLng(lat, lon) + (string.IsNullOrWhiteSpace(label) ? "" : "?q=" + MapsUrls.LatLng(lat, lon) + "(" + Uri.EscapeDataString(label.Trim()) + ")");
}
