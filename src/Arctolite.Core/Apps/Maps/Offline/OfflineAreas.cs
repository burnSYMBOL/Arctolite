using System.Globalization;

namespace Arctolite.Core.Apps.Maps.Offline;

/// <summary>
/// OpenFreeMap (openfreemap.org): free OpenStreetMap vector tiles with no key, no account and no cookies. Its terms
/// allow apps to let users download areas for offline use when each download is at most 3,000 tiles and 50 MB, uses
/// at most 4 parallel requests and sends a User-Agent naming the app; larger areas are several separate downloads,
/// each started by the user. Attribution (OpenFreeMap, OpenMapTiles, OpenStreetMap contributors) is shown on the map.
/// </summary>
public static class OpenFreeMap
{
    public const string TileJson = "https://tiles.openfreemap.org/planet";
    public const string LightStyle = "https://tiles.openfreemap.org/styles/liberty";
    public const string DarkStyle = "https://tiles.openfreemap.org/styles/dark";
    public const string Attribution = "© OpenFreeMap © OpenMapTiles © OpenStreetMap contributors";
    public const int MaxTiles = 3000;
    public const long MaxBytes = 50_000_000;
    public const int MaxParallel = 4;
    /// <summary>The tiles' deepest zoom; MapLibre draws closer zooms from these.</summary>
    public const int MaxZoom = 14;
    /// <summary>The glyph ranges kept offline: Latin, Latin extended, Greek, Cyrillic, Armenian, Hebrew, Arabic, punctuation.
    /// Chinese, Japanese and Korean labels are drawn with Windows' own fonts (MapLibre's local ideograph font).</summary>
    public static readonly int[] GlyphRangeStarts = { 0, 256, 512, 768, 1024, 1280, 1536, 1792, 7680, 7936, 8192, 8448, 8704, 64256, 64512, 65024, 65280 };
    public static readonly string[] Fonts = { "Noto Sans Regular", "Noto Sans Bold", "Noto Sans Italic" };
}

/// <summary>A downloaded area: its box and how much of it is on disk.</summary>
public sealed class OfflineArea
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public double West { get; set; }
    public double South { get; set; }
    public double East { get; set; }
    public double North { get; set; }
    public int MaxZoom { get; set; } = OpenFreeMap.MaxZoom;
    public long Tiles { get; set; }
    public long Bytes { get; set; }
    /// <summary>The tile set's version (OpenFreeMap's build name), to tell when an update is out.</summary>
    public string Version { get; set; } = "";
    public DateTime Downloaded { get; set; }
    /// <summary>False while downloading, or when a download stopped part-way (the lower zooms are there).</summary>
    public bool Complete { get; set; }
    /// <summary>The 50 MB cap was reached before the last zoom: closer zooms are drawn from the ones below.</summary>
    public bool Trimmed { get; set; }

    public GeoBounds Bounds => new(West, South, East, North);
    public string FileName => Id + ".mbtiles";
}

/// <summary>Maps' downloaded areas (offline.json). No WPF.</summary>
public sealed class OfflineCatalog
{
    public List<OfflineArea> Areas { get; set; } = new();
    /// <summary>The tile set's newest version seen online (for "Update available").</summary>
    public string LatestVersion { get; set; } = "";
    public DateTime LatestChecked { get; set; }

    public long TotalBytes => Areas.Sum(a => a.Bytes);
    public bool HasAny => Areas.Any(a => a.Tiles > 0);

    public OfflineArea? Get(string id) => Areas.FirstOrDefault(a => a.Id == id);

    /// <summary>Areas holding a point, smallest first.</summary>
    public IEnumerable<OfflineArea> Covering(double lat, double lon) =>
        Areas.Where(a => a.Tiles > 0 && a.Bounds.Contains(lat, lon)).OrderBy(a => (a.East - a.West) * (a.North - a.South));

    /// <summary>The deepest zoom every downloaded area has (an area cut short at the size cap has fewer).</summary>
    public int OfflineMaxZoom => Areas.Where(a => a.Tiles > 0).Select(a => a.MaxZoom).DefaultIfEmpty(OpenFreeMap.MaxZoom).Min();

    public bool UpdateAvailable(OfflineArea a) => LatestVersion.Length > 0 && a.Version.Length > 0 && a.Version != LatestVersion;

    public void Normalize()
    {
        Areas ??= new();
        Areas.RemoveAll(a => a is null || !a.Bounds.IsValid);
        var ids = new HashSet<string>();
        foreach (var a in Areas)
        {
            if (string.IsNullOrWhiteSpace(a.Id) || !ids.Add(a.Id) || a.Id.Any(c => !char.IsAsciiLetterOrDigit(c))) { a.Id = Guid.NewGuid().ToString("N"); ids.Add(a.Id); }
            if (string.IsNullOrWhiteSpace(a.Name)) a.Name = OfflinePlan.DefaultName(a.Bounds);
            a.MaxZoom = Math.Clamp(a.MaxZoom, 0, OpenFreeMap.MaxZoom);
        }
        LatestVersion ??= "";
    }
}

/// <summary>What a download of a box would be.</summary>
public sealed record OfflineEstimate(GeoBounds Bounds, long Tiles, long ApproxBytes, bool Fits)
{
    public string Describe()
    {
        var (w, h) = TileMath.SizeKm(Bounds);
        return $"About {Km(w)} × {Km(h)} km · {Tiles.ToString("N0", CultureInfo.CurrentCulture)} tiles · up to {OfflinePlan.Size(ApproxBytes)}";
    }

    static string Km(double v) => v < 10 ? v.ToString("0.#", CultureInfo.CurrentCulture) : Math.Round(v).ToString("0", CultureInfo.CurrentCulture);
}

/// <summary>Plans offline downloads within OpenFreeMap's per-download limits.</summary>
public static class OfflinePlan
{
    /// <summary>A rough average tile size (compressed): city tiles are bigger, sea and fields far smaller.</summary>
    public const long AverageTileBytes = 16_000;

    public static OfflineEstimate Estimate(GeoBounds b, int maxZoom = OpenFreeMap.MaxZoom)
    {
        long tiles = TileMath.Count(b, 0, maxZoom);
        long bytes = Math.Min(tiles * AverageTileBytes, OpenFreeMap.MaxBytes);
        return new OfflineEstimate(b, tiles, bytes, tiles <= OpenFreeMap.MaxTiles && b.IsValid);
    }

    /// <summary>The largest box around the same centre (up to <paramref name="b"/> itself) that fits one download.</summary>
    public static GeoBounds FitToLimit(GeoBounds b, int maxZoom = OpenFreeMap.MaxZoom)
    {
        if (TileMath.Count(b, 0, maxZoom) <= OpenFreeMap.MaxTiles) return b;
        double lo = 0, hi = 1;
        for (int i = 0; i < 30; i++)
        {
            double mid = (lo + hi) / 2;
            if (TileMath.Count(TileMath.Scale(b, mid), 0, maxZoom) <= OpenFreeMap.MaxTiles) lo = mid; else hi = mid;
        }
        return TileMath.Scale(b, lo);
    }

    /// <summary>"Area near 48.86, 2.29".</summary>
    public static string DefaultName(GeoBounds b) => "Area near " + b.CenterLat.ToString("0.00", CultureInfo.InvariantCulture) + ", " + b.CenterLon.ToString("0.00", CultureInfo.InvariantCulture);

    public static string Size(long bytes) => bytes >= 1_000_000_000 ? (bytes / 1e9).ToString("0.0", CultureInfo.CurrentCulture) + " GB"
        : bytes >= 1_000_000 ? (bytes / 1e6).ToString(bytes < 10_000_000 ? "0.0" : "0", CultureInfo.CurrentCulture) + " MB"
        : Math.Max(1, Math.Round(bytes / 1e3)).ToString("0", CultureInfo.CurrentCulture) + " KB";
}
