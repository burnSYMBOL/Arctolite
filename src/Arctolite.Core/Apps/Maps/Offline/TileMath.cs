namespace Arctolite.Core.Apps.Maps.Offline;

/// <summary>A latitude/longitude box (degrees). West &lt; East: areas across the 180° meridian aren't supported.</summary>
public readonly record struct GeoBounds(double West, double South, double East, double North)
{
    public bool IsValid => West < East && South < North && West >= -180 && East <= 180 && South >= -90 && North <= 90;
    public double CenterLat => (South + North) / 2;
    public double CenterLon => (West + East) / 2;
    public bool Contains(double lat, double lon) => lat >= South && lat <= North && lon >= West && lon <= East;
    public bool Intersects(GeoBounds o) => o.West < East && o.East > West && o.South < North && o.North > South;

    /// <summary>"[w,s,e,n]" for scripts (invariant).</summary>
    public string ToJsonArray() => "[" + MapsUrls.Coord(West) + "," + MapsUrls.Coord(South) + "," + MapsUrls.Coord(East) + "," + MapsUrls.Coord(North) + "]";
}

/// <summary>One zoom level's block of tiles (inclusive).</summary>
public readonly record struct TileRange(int Z, int MinX, int MinY, int MaxX, int MaxY)
{
    public long Count => (long)(MaxX - MinX + 1) * (MaxY - MinY + 1);
}

/// <summary>Web Mercator tile maths (the XYZ scheme OpenStreetMap, Google and MapLibre use). No WPF.</summary>
public static class TileMath
{
    public const double MaxLat = 85.0511287798066;

    /// <summary>0..1 across the world (west to east).</summary>
    public static double MercX(double lon) => (Math.Clamp(lon, -180, 180) + 180) / 360;

    /// <summary>0..1 down the world (north to south).</summary>
    public static double MercY(double lat)
    {
        var r = Math.Clamp(lat, -MaxLat, MaxLat) * Math.PI / 180;
        return (1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2;
    }

    public static double Lon(double mercX) => Math.Clamp(mercX, 0, 1) * 360 - 180;

    public static double Lat(double mercY)
    {
        var n = Math.PI - 2 * Math.PI * Math.Clamp(mercY, 0, 1);
        return 180 / Math.PI * Math.Atan(Math.Sinh(n));
    }

    /// <summary>The tile holding a point at a zoom.</summary>
    public static (int X, int Y) Tile(double lat, double lon, int z)
    {
        int n = 1 << z;
        int x = (int)Math.Floor(MercX(lon) * n), y = (int)Math.Floor(MercY(lat) * n);
        return (Math.Clamp(x, 0, n - 1), Math.Clamp(y, 0, n - 1));
    }

    public static TileRange Range(GeoBounds b, int z)
    {
        var (x0, y0) = Tile(b.North, b.West, z);
        var (x1, y1) = Tile(b.South, b.East, z);
        return new TileRange(z, Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1), Math.Max(y0, y1));
    }

    public static IEnumerable<TileRange> Ranges(GeoBounds b, int minZoom, int maxZoom)
    {
        for (int z = minZoom; z <= maxZoom; z++) yield return Range(b, z);
    }

    public static long Count(GeoBounds b, int minZoom, int maxZoom) => Ranges(b, minZoom, maxZoom).Sum(r => r.Count);

    /// <summary>Every tile, lower zooms first (so a download stopped early still shows the whole area, less sharply).</summary>
    public static IEnumerable<(int Z, int X, int Y)> Tiles(GeoBounds b, int minZoom, int maxZoom)
    {
        foreach (var r in Ranges(b, minZoom, maxZoom))
            for (int y = r.MinY; y <= r.MaxY; y++)
                for (int x = r.MinX; x <= r.MaxX; x++)
                    yield return (r.Z, x, y);
    }

    /// <summary>
    /// What a map of <paramref name="widthPx"/> × <paramref name="heightPx"/> shows around a centre at a zoom
    /// (Google's "@lat,lng,15z" uses 256-pixel tiles, as MapLibre's zoom + 1 does with 512).
    /// </summary>
    public static GeoBounds Viewport(double lat, double lon, double zoom, double widthPx, double heightPx, double tileSize = 256)
    {
        double world = tileSize * Math.Pow(2, zoom);
        double cx = MercX(lon), cy = MercY(lat), hw = widthPx / 2 / world, hh = heightPx / 2 / world;
        return FromMerc(cx - hw, cy - hh, cx + hw, cy + hh);
    }

    /// <summary>The box grown (or shrunk) around its centre by a factor on each side, in map distance.</summary>
    public static GeoBounds Scale(GeoBounds b, double factor)
    {
        double x0 = MercX(b.West), x1 = MercX(b.East), y0 = MercY(b.North), y1 = MercY(b.South);
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, hw = (x1 - x0) / 2 * factor, hh = (y1 - y0) / 2 * factor;
        return FromMerc(cx - hw, cy - hh, cx + hw, cy + hh);
    }

    static GeoBounds FromMerc(double x0, double y0, double x1, double y1) =>
        new(Lon(x0), Lat(Math.Min(1, y1)), Lon(x1), Lat(Math.Max(0, y0)));

    /// <summary>Roughly how far across a box is (km, along its middle latitude), for "about 12 × 9 km".</summary>
    public static (double WidthKm, double HeightKm) SizeKm(GeoBounds b)
    {
        const double kmPerDeg = 111.32;
        return ((b.East - b.West) * kmPerDeg * Math.Cos(b.CenterLat * Math.PI / 180), (b.North - b.South) * kmPerDeg);
    }

    /// <summary>Great-circle distance in metres.</summary>
    public static double DistanceM(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6371008.8;
        double p1 = lat1 * Math.PI / 180, p2 = lat2 * Math.PI / 180, dp = p2 - p1, dl = (lon2 - lon1) * Math.PI / 180;
        double a = Math.Sin(dp / 2) * Math.Sin(dp / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
