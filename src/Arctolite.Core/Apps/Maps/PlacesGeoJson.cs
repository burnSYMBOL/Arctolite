using System.Text.Json;
using System.Text.Json.Nodes;

namespace Arctolite.Core.Apps.Maps;

/// <summary>A place read from a GeoJSON file.</summary>
public sealed record ImportedPlace(string Name, string Address, string Notes, double? Latitude, double? Longitude);

/// <summary>
/// Saved places to and from GeoJSON (RFC 7946): a FeatureCollection of Points with the name, address, notes and
/// Google Maps / OpenStreetMap links as properties, which QGIS, geojson.io, uMap and phone apps open. Import also
/// reads Google Takeout's "Saved Places.json" (properties.location.name/address) and plain title/description files.
/// No WPF.
/// </summary>
public static class PlacesGeoJson
{
    public static string Export(IEnumerable<SavedPlace> places, string? listName = null)
    {
        var features = new JsonArray();
        foreach (var p in places)
        {
            var props = new JsonObject
            {
                ["name"] = p.Name,
                ["address"] = p.Query.Trim().Length > 0 ? p.Query.Trim() : null,
                ["notes"] = p.Notes.Length > 0 ? p.Notes : null,
            };
            if (p.Kind != PlaceKind.Place) props["kind"] = p.Kind.ToString().ToLowerInvariant();
            JsonNode? geometry = null;
            if (p.HasPoint)
            {
                double lat = Math.Round(p.Latitude!.Value, 7), lon = Math.Round(p.Longitude!.Value, 7);
                geometry = new JsonObject { ["type"] = "Point", ["coordinates"] = new JsonArray(lon, lat) };
                props["google_maps_url"] = PlaceLinks.GoogleMaps(lat, lon);
                props["osm_url"] = PlaceLinks.OpenStreetMap(lat, lon);
            }
            else props["google_maps_url"] = MapsUrls.Search(p.Query);
            foreach (var k in props.Where(kv => kv.Value is null).Select(kv => kv.Key).ToList()) props.Remove(k);
            features.Add(new JsonObject { ["type"] = "Feature", ["geometry"] = geometry, ["properties"] = props });
        }
        var root = new JsonObject { ["type"] = "FeatureCollection" };
        if (!string.IsNullOrWhiteSpace(listName)) root["name"] = listName.Trim();
        root["features"] = features;
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>Reads places (Points, or features with an address) and the collection's name. Throws InvalidDataException on a file that isn't GeoJSON.</summary>
    public static (string? Name, List<ImportedPlace> Places) Import(string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException ex) { throw new InvalidDataException("That file isn't GeoJSON: " + ex.Message); }
        if (root is not JsonObject obj) throw new InvalidDataException("That file isn't GeoJSON.");
        var type = Str(obj["type"]);
        IEnumerable<JsonNode?> features = type switch
        {
            "FeatureCollection" => obj["features"] as JsonArray ?? new JsonArray(),
            "Feature" => new[] { obj },
            _ => throw new InvalidDataException("That file isn't a GeoJSON feature collection."),
        };
        var list = new List<ImportedPlace>();
        foreach (var f in features)
        {
            if (f is not JsonObject fo || list.Count >= 5000) continue;
            var props = fo["properties"] as JsonObject ?? new JsonObject();
            var loc = props["location"] as JsonObject;
            string name = First(Str(props["name"]), Str(props["title"]), Str(props["Title"]), Str(loc?["name"]), Str(props["Name"]));
            string address = First(Str(props["address"]), Str(loc?["address"]), Str(props["Address"]));
            string notes = First(Str(props["notes"]), Str(props["description"]), Str(props["Comment"]), Str(props["comment"]), Str(props["desc"]));
            double? lat = null, lon = null;
            if (fo["geometry"] is JsonObject g && Str(g["type"]) == "Point" && g["coordinates"] is JsonArray c && c.Count >= 2
                && Num(c[0]) is { } x && Num(c[1]) is { } y && MapsUrls.ValidLatLng(y, x) && !(x == 0 && y == 0 && address.Length > 0))
            {
                lon = x; lat = y;
            }
            if (lat is null && address.Length == 0) continue;
            if (name.Length == 0) name = address.Length > 0 ? address : MapsUrls.Coord(lat!.Value) + ", " + MapsUrls.Coord(lon!.Value);
            list.Add(new ImportedPlace(Clip(name, 200), Clip(address, 300), Clip(notes, 4000), lat, lon));
        }
        return (Str(obj["name"]) is { Length: > 0 } n ? Clip(n, 80) : null, list);
    }

    /// <summary>
    /// Adds imported places to the library in a new list (named after the file's collection, or
    /// <paramref name="fallbackName"/>). A place already saved (same address or point) joins the list instead of being
    /// added twice. Returns the list and how many places were new.
    /// </summary>
    public static (PlaceList List, int Added) ImportInto(MapsLibrary lib, string? name, IEnumerable<ImportedPlace> places, string fallbackName)
    {
        var list = lib.CreateList(string.IsNullOrWhiteSpace(name) ? fallbackName : name);
        int added = 0;
        foreach (var ip in places)
        {
            var existing = lib.Places.FirstOrDefault(p => p.Kind == PlaceKind.Place && (
                ip.Address.Length > 0 && p.Query.Trim().Equals(ip.Address, StringComparison.OrdinalIgnoreCase)
                || ip.Address.Length == 0 && ip.Latitude is { } la && ip.Longitude is { } lo && p.HasPoint && Math.Abs(p.Latitude!.Value - la) < 1e-5 && Math.Abs(p.Longitude!.Value - lo) < 1e-5));
            if (existing is null)
            {
                existing = new SavedPlace { Name = ip.Name, Query = ip.Address, Latitude = ip.Latitude, Longitude = ip.Longitude, Notes = ip.Notes };
                lib.Places.Add(existing);
                added++;
            }
            else if (existing.Notes.Length == 0) existing.Notes = ip.Notes;
            lib.SetInList(existing, list.Id, true);
        }
        return (list, added);
    }

    /// <summary>A text to paste in a message: each place's name with a Google Maps link (and notes).</summary>
    public static string ShareText(IEnumerable<SavedPlace> places, string? title = null)
    {
        var sb = new System.Text.StringBuilder();
        if (!string.IsNullOrWhiteSpace(title)) sb.AppendLine(title.Trim()).AppendLine();
        foreach (var p in places)
        {
            sb.AppendLine(p.Name);
            sb.AppendLine(p.HasPoint ? PlaceLinks.GoogleMaps(p.Latitude!.Value, p.Longitude!.Value) : MapsUrls.Search(p.Query));
            if (p.Notes.Trim().Length > 0) sb.AppendLine(p.Notes.Trim());
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
    static double? Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;
    static string First(params string[] s) => s.FirstOrDefault(x => x.Length > 0) ?? "";
    static string Clip(string s, int max) => s.Length > max ? s[..max] : s;
}
