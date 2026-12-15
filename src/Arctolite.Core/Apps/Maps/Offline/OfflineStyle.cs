using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Maps.Offline;

/// <summary>
/// The OpenStreetMap map's local web address and its style. Every request the map page makes goes to one made-up
/// host that Maps answers itself: the page and MapLibre from Arctolite's own files, tiles from the downloaded areas
/// (or from OpenFreeMap when online and not downloaded), fonts and icons from a local copy. No WPF.
/// </summary>
public static class OfflineStyle
{
    public const string Host = "arctolite-maps.example";
    public const string Base = "https://" + Host + "/";
    /// <summary>The style's tiles, fonts and icons use this scheme; the page's MapLibre protocol handler fetches them
    /// from <see cref="Base"/> on the page's own thread (requests from MapLibre's worker don't always reach the host app).</summary>
    public const string Scheme = "arcto://";

    /// <summary>
    /// OpenFreeMap's style made to load through <see cref="Base"/>: its vector tiles, fonts and icons. With
    /// <paramref name="offlineOnly"/>, sources that only exist online (the shaded-relief picture of the world) and their
    /// layers are dropped. <paramref name="maxZoom"/> is the deepest zoom the tiles have (closer zooms are drawn from it).
    /// </summary>
    public static string Rewrite(string styleJson, bool offlineOnly, int maxZoom = OpenFreeMap.MaxZoom)
    {
        var root = JsonNode.Parse(styleJson)?.AsObject() ?? throw new InvalidDataException("Not a map style");
        var sources = root["sources"]?.AsObject() ?? throw new InvalidDataException("The style has no sources");
        var drop = new HashSet<string>();
        foreach (var (name, node) in sources.ToList())
        {
            var type = node?["type"]?.GetValue<string>();
            if (type == "vector")
            {
                sources[name] = new JsonObject
                {
                    ["type"] = "vector",
                    ["tiles"] = new JsonArray(Scheme + "tiles/{z}/{x}/{y}.pbf"),
                    ["minzoom"] = 0,
                    ["maxzoom"] = Math.Clamp(maxZoom, 0, OpenFreeMap.MaxZoom),
                    ["attribution"] = "<a href=\"https://openfreemap.org\">OpenFreeMap</a> <a href=\"https://www.openmaptiles.org/\">© OpenMapTiles</a> Data from <a href=\"https://www.openstreetmap.org/copyright\">OpenStreetMap</a>",
                };
            }
            else if (offlineOnly) drop.Add(name);
        }
        foreach (var name in drop) sources.Remove(name);
        if (root["layers"] is JsonArray layers)
            for (int i = layers.Count - 1; i >= 0; i--)
                if (layers[i]?["source"]?.GetValue<string>() is { } src && drop.Contains(src)) layers.RemoveAt(i);
        root["glyphs"] = Scheme + "fonts/{fontstack}/{range}.pbf";
        root["sprite"] = Scheme + "sprites/ofm";
        return root.ToJsonString();
    }

    static readonly Regex TileRx = new(@"^/tiles/(\d{1,2})/(\d{1,7})/(\d{1,7})\.pbf$", RegexOptions.CultureInvariant);
    static readonly Regex FontRx = new(@"^/fonts/([^/]{1,120})/(\d{1,6})-(\d{1,6})\.pbf$", RegexOptions.CultureInvariant);
    static readonly Regex SpriteRx = new(@"^/sprites/ofm(@2x)?\.(json|png)$", RegexOptions.CultureInvariant);

    /// <summary>What the page asked for.</summary>
    public static LocalRequest Classify(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || !u.Host.Equals(Host, StringComparison.OrdinalIgnoreCase) || u.Scheme != "https")
            return new LocalRequest(LocalKind.Outside);
        var path = u.AbsolutePath;
        if (TileRx.Match(path) is { Success: true } t)
        {
            int z = int.Parse(t.Groups[1].Value), x = int.Parse(t.Groups[2].Value), y = int.Parse(t.Groups[3].Value);
            if (z > OpenFreeMap.MaxZoom || x >= 1 << z || y >= 1 << z) return new LocalRequest(LocalKind.Unknown);
            return new LocalRequest(LocalKind.Tile, Z: z, X: x, Y: y);
        }
        if (FontRx.Match(path) is { Success: true } f)
        {
            var stack = Uri.UnescapeDataString(f.Groups[1].Value);
            int start = int.Parse(f.Groups[2].Value), end = int.Parse(f.Groups[3].Value);
            // Font stacks are names like "Noto Sans Regular" or "Noto Sans Regular,Noto Sans Bold": nothing that could leave the folder.
            if (start % 256 != 0 || end != start + 255 || start > 65280 || !Regex.IsMatch(stack, @"^[A-Za-z0-9 ,\-]+$")) return new LocalRequest(LocalKind.Unknown);
            return new LocalRequest(LocalKind.Font, Name: stack, Z: start);
        }
        if (SpriteRx.Match(path) is { Success: true } s)
            return new LocalRequest(LocalKind.Sprite, Name: "ofm" + s.Groups[1].Value + "." + s.Groups[2].Value);
        var file = path.TrimStart('/');
        if (file.Length == 0) file = "map.html";
        if (PageFiles.Contains(file)) return new LocalRequest(LocalKind.Page, Name: file);
        if (file is "style/light.json" or "style/dark.json") return new LocalRequest(LocalKind.Style, Name: file[6..^5]);
        return new LocalRequest(LocalKind.Unknown);
    }

    /// <summary>The page's own files (built into Arctolite).</summary>
    public static readonly HashSet<string> PageFiles = new(StringComparer.Ordinal) { "map.html", "maplibre-gl.js", "maplibre-gl.css" };

    /// <summary>"Noto Sans Regular" → "Noto Sans Regular/0-255.pbf", the cache path for one glyph range of the first font of a stack.</summary>
    public static string FontFile(string stack, int start) => Path.Combine(stack.Split(',')[0].Trim(), $"{start}-{start + 255}.pbf");

    public static string ContentType(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".json" => "application/json",
        ".png" => "image/png",
        ".pbf" => "application/x-protobuf",
        _ => "application/octet-stream",
    };

    /// <summary>OpenFreeMap's tile address template and version from its TileJSON.</summary>
    public static (string Template, string Version) ParseTileJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var t = doc.RootElement.GetProperty("tiles")[0].GetString() ?? throw new InvalidDataException("No tile address");
        if (!t.StartsWith("https://", StringComparison.Ordinal) || !t.Contains("{z}") || !t.Contains("{x}") || !t.Contains("{y}"))
            throw new InvalidDataException("Unexpected tile address");
        var m = Regex.Match(t, @"/planet/([^/]+)/\{z\}");
        return (t, m.Success ? m.Groups[1].Value : t);
    }

    public static string TileUrl(string template, int z, int x, int y) =>
        template.Replace("{z}", z.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Replace("{x}", x.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Replace("{y}", y.ToString(System.Globalization.CultureInfo.InvariantCulture));
}

public enum LocalKind { Outside, Unknown, Page, Style, Tile, Font, Sprite }

public readonly record struct LocalRequest(LocalKind Kind, string? Name = null, int Z = 0, int X = 0, int Y = 0);
