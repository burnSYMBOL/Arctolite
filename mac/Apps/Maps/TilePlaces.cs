using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Arctolite.UI.Apps.Maps;

/// <summary>A named thing read out of the map's own data: a town, a shop, a street, a house.</summary>
public sealed class TilePlace
{
    public string Name = "", Kind = ""; public double Lat, Lon; public float Weight;
    /// <summary>More points along a street (it's found once, not once per tile).</summary>
    public List<(float Lat, float Lon)>? Along;
    string? _folded; internal string Folded => _folded ??= TilePlaces.Fold(Name); internal bool Street => Kind == TilePlaces.Street; internal bool Town => Weight >= 7 && Kind is "City" or "Town" or "Village";
}

/// <summary>One answer: what it's called, what it is and where.</summary>
public sealed record FoundPlace(string Name, string Detail, double Lat, double Lon, string? Address = null);

/// <summary>
/// Searches the map data that's already on this Mac: downloaded areas (an index is made of each at the first search and kept
/// beside it) and the tiles the map has just drawn. Nothing is sent anywhere. The tiles are OpenMapTiles vector tiles
/// (Mapbox' format, a protobuf); only the layers with names are read.
/// </summary>
public static class TilePlaces
{
    internal const string Street = "Street"; public const int Depth = OpenFreeMap.MaxZoom;

    // ───────── reading a tile ─────────
    ref struct Bytes(ReadOnlySpan<byte> d)
    {
        ReadOnlySpan<byte> _d = d; public readonly bool More => _d.Length > 0;
        public ulong V() { ulong v = 0; for (int s = 0; s < 64 && _d.Length > 0; s += 7) { byte b = _d[0]; _d = _d[1..]; v |= (ulong)(b & 127) << s; if (b < 128) return v; } return v; }
        public ReadOnlySpan<byte> Part() { int n = (int)Math.Min(V(), (ulong)_d.Length); var p = _d[..n]; _d = _d[n..]; return p; }
        public void Skip(int wire) { switch (wire) { case 0: V(); break; case 1: _d = _d[Math.Min(8, _d.Length)..]; break; case 2: Part(); break; case 5: _d = _d[Math.Min(4, _d.Length)..]; break; default: _d = default; break; } }
    }
    static readonly HashSet<string> Layers = new(StringComparer.Ordinal) { "place", "poi", "transportation_name", "water_name", "mountain_peak", "aerodrome_label", "park" };
    internal readonly record struct Raw(string Layer, Dictionary<string, string> Tags, List<(double Lat, double Lon)> Points, bool Inside);

    static byte[] Unpack(byte[] d) { if (d.Length < 3 || d[0] != 0x1f || d[1] != 0x8b) return d; using var z = new GZipStream(new MemoryStream(d), CompressionMode.Decompress); using var m = new MemoryStream(); var b = new byte[65536]; int n; while ((n = z.Read(b)) > 0) { m.Write(b, 0, n); if (m.Length > 40_000_000) break; } return m.ToArray(); }
    internal static List<Raw> Read(byte[] data, int z, int x, int y, Func<string, bool> want)
    {
        var all = new List<Raw>(); if (data.Length == 0) return all; var t = new Bytes(Unpack(data)); double n = 1 << z;
        while (t.More)
        {
            ulong k = t.V(); if (k != (3 << 3 | 2)) { t.Skip((int)(k & 7)); continue; } var layer = t.Part(); string name = ""; double extent = 4096; var keys = new List<string>(); var values = new List<string>(); int features = 0;
            for (var l = new Bytes(layer); l.More;) { ulong f = l.V(); switch (f) { case 10: name = Encoding.UTF8.GetString(l.Part()); break; case 18: l.Part(); features++; break; case 26: keys.Add(Encoding.UTF8.GetString(l.Part())); break; case 34: values.Add(Value(l.Part())); break; case 40: extent = Math.Max(1, l.V()); break; default: l.Skip((int)(f & 7)); break; } }
            if (features == 0 || !want(name)) continue;
            for (var l = new Bytes(layer); l.More;)
            {
                ulong f = l.V(); if (f != 18) { l.Skip((int)(f & 7)); continue; } var tags = new Dictionary<string, string>(); var pts = new List<(double, double)>(); bool inside = false;
                for (var g = new Bytes(l.Part()); g.More;)
                {
                    ulong h = g.V(); if (h == 18) { for (var a = new Bytes(g.Part()); a.More;) { int i = (int)a.V(), j = (int)a.V(); if (i >= 0 && i < keys.Count && j >= 0 && j < values.Count) tags[keys[i]] = values[j]; } }
                    else if (h == 34)
                    {
                        long px = 0, py = 0; for (var c = new Bytes(g.Part()); c.More && pts.Count < 4000;)
                        {
                            uint cmd = (uint)c.V(); int count = (int)(cmd >> 3); if ((cmd & 7) == 7) continue; if ((cmd & 7) is not (1 or 2)) break;
                            for (int i = 0; i < count && c.More; i++) { ulong dx = c.V(), dy = c.V(); px += (long)(dx >> 1) ^ -(long)(dx & 1); py += (long)(dy >> 1) ^ -(long)(dy & 1); if (px >= 0 && py >= 0 && px < extent && py < extent) inside = true; pts.Add((TileMath.Lat((y + py / extent) / n), TileMath.Lon((x + px / extent) / n))); }
                        }
                    }
                    else g.Skip((int)(h & 7));
                }
                if (pts.Count > 0) all.Add(new(name, tags, pts, inside));
            }
        }
        return all;
    }
    static string Value(ReadOnlySpan<byte> d)
    {
        var b = new Bytes(d); while (b.More) { ulong k = b.V(); switch (k) { case 10: return Encoding.UTF8.GetString(b.Part()); case 32: case 40: return ((long)b.V()).ToString(CultureInfo.InvariantCulture); case 48: { ulong v = b.V(); return ((long)(v >> 1) ^ -(long)(v & 1)).ToString(CultureInfo.InvariantCulture); } case 56: return b.V() != 0 ? "true" : "false"; default: b.Skip((int)(k & 7)); break; } } return "";
    }

    /// <summary>The places named in a tile.</summary>
    internal static List<TilePlace> Named(byte[] data, int z, int x, int y)
    {
        var all = new List<TilePlace>(); foreach (var r in Read(data, z, x, y, Layers.Contains))
        {
            if (!r.Inside) continue; string? T(string k) => r.Tags.TryGetValue(k, out var v) && v.Length > 0 ? v : null; var name = T("name") ?? T("name:latin") ?? T("name_en"); if (name is null || name.Length > 200) { if (r.Layer != "transportation_name" || T("ref") is not { } road) continue; name = road; }
            var cls = T("class") ?? ""; var sub = T("subclass") ?? ""; var (kind, weight) = r.Layer switch
            {
                "place" => cls switch { "continent" or "country" => ("Country", 16f), "state" or "province" => ("Region", 13f), "city" => ("City", 14f), "town" => ("Town", 11f), "village" => ("Village", 8f), "island" => ("Island", 8f), "hamlet" => ("Hamlet", 6f), _ => ("Neighbourhood", 6f) },
                "transportation_name" => cls is "ferry" ? ("Ferry", 2f) : cls is "rail" or "transit" ? ("Railway", 1f) : (Street, 4f), "water_name" => ("Water", 5f), "mountain_peak" => (T("ele") is { } e ? $"Mountain, {e} m" : "Mountain", 5f), "aerodrome_label" => ("Airport" + (T("iata") is { } c ? " " + c : ""), 7f), "park" => ("Park", 5f), _ => (KindOf(sub.Length > 0 ? sub : cls), cls is "railway" or "hospital" or "attraction" or "college" or "town_hall" ? 4.5f : 3f)
            };
            var p = r.Points[r.Points.Count / 2]; all.Add(new() { Name = name, Kind = kind, Lat = p.Lat, Lon = p.Lon, Weight = weight });
        }
        return all;
    }
    /// <summary>"fast_food" as a person would write it.</summary>
    internal static string KindOf(string cls) { if (cls.Length == 0) return "Place"; cls = cls switch { "bicycle" => "Bicycle shop", "clothes" => "Clothes shop", "atm" => "Cash machine", "station" or "halt" => "Railway station", "tram_stop" => "Tram stop", "bus_stop" => "Bus stop", "subway" => "Underground station", "fuel" => "Petrol station", "place_of_worship" => "Place of worship", "beer" => "Bar", "cafe" => "Café", "lodging" => "Hotel", _ => cls.Replace('_', ' ') }; return char.ToUpper(cls[0], CultureInfo.InvariantCulture) + cls[1..]; }

    // ───────── words ─────────
    /// <summary>Small letters without accents or signs, words apart by one space: "Café-Straße 3" is "cafe strasse 3".</summary>
    internal static string Fold(string s)
    {
        var b = new StringBuilder(s.Length); foreach (var c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark || c is '\'' or '’' or '.') continue; if (c is 'ß') { b.Append("ss"); continue; } if (c is 'ø' or 'Ø') { b.Append('o'); continue; } if (c is 'ł' or 'Ł') { b.Append('l'); continue; } if (c is 'æ' or 'Æ') { b.Append("ae"); continue; }
            if (char.IsLetterOrDigit(c)) b.Append(char.ToLowerInvariant(c)); else if (b.Length > 0 && b[^1] != ' ') b.Append(' ');
        }
        var r = b.ToString().TrimEnd(); return r.EndsWith(" str", StringComparison.Ordinal) ? r[..^3] + "strasse" : r.EndsWith("str", StringComparison.Ordinal) && r.Length > 5 ? r + "asse" : r;
    }
    /// <summary>How well a name fits what was typed: 0 for not at all.</summary>
    static double Fits(TilePlace p, string query, string[] words, string kindWord)
    {
        var name = p.Folded; if (name == query) return 100; if (name.StartsWith(query, StringComparison.Ordinal)) return 80 - Math.Min(10, (name.Length - query.Length) * 0.3); int at = 0, inKind = 0; foreach (var w in words)
        { int i = name.StartsWith(w, StringComparison.Ordinal) ? 0 : name.IndexOf(" " + w, StringComparison.Ordinal); if (i < 0) { if (w.Length > 2 && Fold(p.Kind).Split(' ').Any(k => k.StartsWith(w, StringComparison.Ordinal))) { inKind++; continue; } if (w.Length > 3 && name.Contains(w, StringComparison.Ordinal)) { at += 8; continue; } return 0; } }
        return inKind == words.Length ? 34 : 62 - at - inKind * 6;
    }

    // ───────── everything that's here ─────────
    static readonly object _lock = new(); static readonly Dictionary<string, (string Stamp, List<TilePlace> Places)> _areas = new(); static readonly LinkedList<(long Key, int Z, int X, int Y, byte[] Data)> _seen = new(); static readonly Dictionary<long, List<TilePlace>> _read = new();
    /// <summary>A tile the map has just drawn: its names can be searched while it's among the last ones.</summary>
    internal static void Saw(int z, int x, int y, byte[] data) { if (data.Length == 0) return; long key = ((long)z << 56) | ((long)x << 28) | (uint)y; lock (_lock) { for (var n = _seen.First; n is not null; n = n.Next) if (n.Value.Key == key) { _seen.Remove(n); break; } _seen.AddFirst((key, z, x, y, data)); while (_seen.Count > 160 || _seen.Count > 20 && _seen.Sum(s => (long)s.Data.Length) > 12_000_000) { _read.Remove(_seen.Last!.Value.Key); _seen.RemoveLast(); } } }
    internal static void Forget() { lock (_lock) { _areas.Clear(); _seen.Clear(); _read.Clear(); } }

    static string FileOf(OfflineStore s, OfflineArea a) => Path.Combine(s.Root, "Search", a.Id + ".tsv.gz");
    static List<TilePlace> Of(OfflineStore store, OfflineArea a, CancellationToken ct)
    {
        var stamp = "2 " + a.Downloaded.Ticks + " " + a.Tiles; lock (_lock) if (_areas.TryGetValue(a.Id, out var have) && have.Stamp == stamp) return have.Places; var file = FileOf(store, a); var l = Load(file, stamp);
        if (l is null) { l = new(); var by = new Dictionary<string, List<TilePlace>>(); for (int z = Math.Max(0, a.MaxZoom - 2); z <= a.MaxZoom; z++) foreach (var (tz, x, y) in TileMath.Tiles(a.Bounds, z, z)) { ct.ThrowIfCancellationRequested(); if (store.ReadTile(tz, x, y) is { Length: > 0 } d) try { foreach (var p in Named(d, tz, x, y)) Merge(l, by, p); } catch (Exception e) when (e is InvalidDataException or IOException or DecoderFallbackException) { } } Keep(file, stamp, l); }
        lock (_lock) _areas[a.Id] = (stamp, l); return l;
    }
    /// <summary>The same thing in two tiles or zooms counts once; a street gathers its points.</summary>
    static void Merge(List<TilePlace> all, Dictionary<string, List<TilePlace>> by, TilePlace p)
    {
        var key = p.Name + "|" + (p.Street ? "" : p.Kind); if (!by.TryGetValue(key, out var same)) by[key] = same = new();
        foreach (var o in same) { double near = p.Street ? 1500 : p.Weight >= 6 ? 5000 : 60; if (p.Street ? (o.Along?.Any(a => TileMath.DistanceM(a.Lat, a.Lon, p.Lat, p.Lon) < near) ?? TileMath.DistanceM(o.Lat, o.Lon, p.Lat, p.Lon) < near) : TileMath.DistanceM(o.Lat, o.Lon, p.Lat, p.Lon) < near) { if (p.Street) { o.Along ??= new() { ((float)o.Lat, (float)o.Lon) }; if (o.Along.Count < 60) o.Along.Add(((float)p.Lat, (float)p.Lon)); } return; } }
        same.Add(p); all.Add(p);
    }
    static void Keep(string file, string stamp, List<TilePlace> l)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!); using var m = new MemoryStream(); using (var z = new GZipStream(m, CompressionLevel.Fastest, true)) using (var w = new StreamWriter(z)) { w.WriteLine(stamp); foreach (var p in l) { w.Write(p.Name.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ')); w.Write(FormattableString.Invariant($"\t{p.Kind}\t{p.Lat:0.#####}\t{p.Lon:0.#####}\t{p.Weight}\t")); if (p.Along is { } a) w.Write(string.Join(' ', a.Select(q => FormattableString.Invariant($"{q.Lat:0.####},{q.Lon:0.####}")))); w.WriteLine(); } }
            Storage.Put(file, m.ToArray());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Search index: " + e.Message); }
    }
    static List<TilePlace>? Load(string file, string stamp)
    {
        try
        {
            if (!File.Exists(file)) return null; using var r = new StreamReader(new GZipStream(File.OpenRead(file), CompressionMode.Decompress)); if (r.ReadLine() != stamp) return null; var l = new List<TilePlace>(); var I = CultureInfo.InvariantCulture;
            while (r.ReadLine() is { } s) { var c = s.Split('\t'); if (c.Length < 6) continue; var p = new TilePlace { Name = c[0], Kind = c[1], Lat = double.Parse(c[2], I), Lon = double.Parse(c[3], I), Weight = float.Parse(c[4], I) }; if (c[5].Length > 0) p.Along = c[5].Split(' ').Select(q => q.Split(',')).Where(q => q.Length == 2).Select(q => (float.Parse(q[0], I), float.Parse(q[1], I))).ToList(); l.Add(p); } return l;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException) { return null; }
    }
    /// <summary>Indexes of areas that are gone go too.</summary>
    static void Tidy(OfflineStore store, OfflineCatalog c) { try { var d = Path.Combine(store.Root, "Search"); if (Directory.Exists(d)) foreach (var f in Directory.GetFiles(d, "*.tsv.gz")) if (!c.Areas.Any(a => f.EndsWith(a.Id + ".tsv.gz", StringComparison.Ordinal))) File.Delete(f); lock (_lock) foreach (var k in _areas.Keys.Where(k => !c.Areas.Any(a => a.Id == k)).ToList()) _areas.Remove(k); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    static List<List<TilePlace>> All(OfflineStore store, CancellationToken ct)
    {
        var c = store.Snapshot(); Tidy(store, c); var all = new List<List<TilePlace>>(); foreach (var a in c.Areas.Where(a => a.Tiles > 0)) all.Add(Of(store, a, ct)); List<(long, int, int, int, byte[])> seen; lock (_lock) seen = [.. _seen]; var some = new List<TilePlace>(); var by = new Dictionary<string, List<TilePlace>>();
        foreach (var (key, z, x, y, d) in seen) { ct.ThrowIfCancellationRequested(); List<TilePlace>? l; lock (_lock) _read.TryGetValue(key, out l); if (l is null) { try { l = Named(d, z, x, y); } catch (Exception e) when (e is InvalidDataException or IOException) { l = new(); } lock (_lock) _read[key] = l; } foreach (var p in l) Merge(some, by, new() { Name = p.Name, Kind = p.Kind, Lat = p.Lat, Lon = p.Lon, Weight = p.Weight }); } all.Add(some); return all;
    }

    /// <summary>Searches what's on this Mac, the best first. Runs on a thread of its own; cancelled when more is typed.</summary>
    public static List<FoundPlace> Search(OfflineStore store, string text, (double Lat, double Lon)? near, int most, CancellationToken ct)
    {
        var query = Fold(text); if (query.Length < 2) return new(); var words = query.Split(' '); var all = All(store, ct); var hits = new List<(double Score, FoundPlace P)>(); double Far(double la, double lo) => near is { } n ? TileMath.DistanceM(n.Lat, n.Lon, la, lo) / 1000 : 0;
        // "Marktplatz 3" or "3 Main Street": the street, then its house
        int number = Array.FindIndex(words, w => char.IsAsciiDigit(w[0]) && w.Length <= 5); if (number >= 0 && words.Length > 1)
        {
            // (what follows a number after the street, such as a town, only helps to choose)
            var rest = number == 0 ? words[1..] : words[..number]; var town = number > 0 ? string.Join(' ', words[(number + 1)..].Where(w => !char.IsAsciiDigit(w[0]))) : ""; if (number > 0 && words.Length > number + 1 && words[number + 1].Length == 1 && char.IsLetter(words[number + 1][0])) { words[number] += words[number + 1]; town = string.Join(' ', words[(number + 2)..].Where(w => !char.IsAsciiDigit(w[0]))); } var street = Fold(string.Join(' ', rest));
            foreach (var s in all.SelectMany(l => l).Where(p => p.Street && p.Folded.StartsWith(street, StringComparison.Ordinal)).OrderBy(p => p.Folded.Length).ThenBy(p => Far(p.Lat, p.Lon)).Take(8)) { ct.ThrowIfCancellationRequested(); if (House(store, s, words[number]) is { } h) { var t = TownNear(all, h.Lat, h.Lon); hits.Add((120 + (town.Length > 0 && t is not null && Fold(t).StartsWith(town, StringComparison.Ordinal) ? 20 : 0) - Math.Log10(Far(h.Lat, h.Lon) + 1) * 6, new($"{s.Name} {h.Number}", "Address" + (t is null ? "" : " · " + t), h.Lat, h.Lon))); } }
        }
        foreach (var l in all) foreach (var p in l) { ct.ThrowIfCancellationRequested(); double f = Fits(p, query, words, ""); if (f <= 0) continue; var (la, lo) = Nearest(p, near); hits.Add((f + p.Weight * 1.5 - Math.Log10(Far(la, lo) + 1) * (p.Weight > 7 ? 3 : 9), new(p.Name, p.Kind, la, lo))); }
        var best = new List<FoundPlace>(); foreach (var (_, p) in hits.OrderByDescending(h => h.Score)) { if (best.Any(b => b.Name == p.Name && TileMath.DistanceM(b.Lat, b.Lon, p.Lat, p.Lon) < 1500 && (b.Detail.Split(" · ")[0] == p.Detail || TileMath.DistanceM(b.Lat, b.Lon, p.Lat, p.Lon) < 60))) continue; best.Add(p); if (best.Count >= most) break; }
        return [.. best.Select(p => p.Detail.Contains(" · ") || p.Detail is "City" or "Country" or "Region" || TownNear(all, p.Lat, p.Lon) is not { } t || t == p.Name ? p : p with { Detail = p.Detail + " · " + t })];
    }
    static (double, double) Nearest(TilePlace p, (double Lat, double Lon)? near) { if (p.Along is not { Count: > 0 } a) return (p.Lat, p.Lon); if (near is not { } n) return a[a.Count / 2]; return a.MinBy(q => TileMath.DistanceM(n.Lat, n.Lon, q.Lat, q.Lon)); }
    static string? TownNear(List<List<TilePlace>> all, double lat, double lon) { TilePlace? best = null; double least = 25; foreach (var l in all) foreach (var p in l) { if (!p.Town || Math.Abs(p.Lat - lat) > 0.3) continue; double km = TileMath.DistanceM(lat, lon, p.Lat, p.Lon) / 1000 / (p.Kind == "City" ? 2.5 : p.Kind == "Town" ? 1.5 : 1); if (km < least) (least, best) = (km, p); } return best?.Name; }

    static byte[]? TileAt(OfflineStore store, int x, int y) { if (store.ReadTile(Depth, x, y) is { } d) return d; long key = ((long)Depth << 56) | ((long)x << 28) | (uint)y; lock (_lock) return _seen.FirstOrDefault(s => s.Key == key).Data; }
    static double ToLine(List<(double Lat, double Lon)> line, double lat, double lon)
    {
        double k = Math.Cos(lat * Math.PI / 180), best = double.MaxValue; for (int i = 0; i < line.Count; i++) { double ax = (line[i].Lon - lon) * k, ay = line[i].Lat - lat, d; if (i + 1 < line.Count) { double bx = (line[i + 1].Lon - lon) * k - ax, by = line[i + 1].Lat - lat - ay, len = bx * bx + by * by, t = len == 0 ? 0 : Math.Clamp(-(ax * bx + ay * by) / len, 0, 1); (ax, ay) = (ax + bx * t, ay + by * t); } d = ax * ax + ay * ay; if (d < best) best = d; } return Math.Sqrt(best) * 111_320;
    }
    /// <summary>A house number on a street: the map has numbers without streets, so it's the one whose nearest named street is this.</summary>
    static (double Lat, double Lon, string Number)? House(OfflineStore store, TilePlace street, string number)
    {
        (double, double, string)? best = null; double least = 120; var tiles = (street.Along ?? [((float)street.Lat, (float)street.Lon)]).Select(p => TileMath.Tile(p.Lat, p.Lon, Depth)).Distinct().Take(16); foreach (var (x, y) in tiles)
        {
            if (TileAt(store, x, y) is not { Length: > 0 } d) continue; List<Raw> raw; try { raw = Read(d, Depth, x, y, n => n is "housenumber" or "transportation_name"); } catch (Exception e) when (e is InvalidDataException or IOException) { continue; } var ways = raw.Where(r => r.Layer == "transportation_name" && r.Tags.ContainsKey("name")).ToList();
            foreach (var h in raw.Where(r => r.Layer == "housenumber" && r.Tags.TryGetValue("housenumber", out var n) && Fold(n).Replace(" ", "") == number)) { var (la, lo) = h.Points[0]; var own = ways.Where(w => w.Tags["name"] == street.Name).Select(w => ToLine(w.Points, la, lo)).DefaultIfEmpty(1e9).Min(); if (own >= least || ways.Any(w => w.Tags["name"] != street.Name && ToLine(w.Points, la, lo) < own - 1)) continue; (least, best) = (own, (la, lo, h.Tags["housenumber"])); }
        }
        return best;
    }
    /// <summary>What's at a spot, from the map's data: a named place within a few steps, or the street and house number.</summary>
    public static FoundPlace? At(OfflineStore store, double lat, double lon)
    {
        var (x, y) = TileMath.Tile(lat, lon, Depth); if (TileAt(store, x, y) is not { Length: > 0 } d) return null; List<Raw> raw; try { raw = Read(d, Depth, x, y, n => n is "housenumber" or "transportation_name"); } catch (Exception e) when (e is InvalidDataException or IOException) { return null; }
        var way = raw.Where(r => r.Layer == "transportation_name" && r.Tags.ContainsKey("name")).Select(r => (r.Tags["name"], D: ToLine(r.Points, lat, lon))).OrderBy(r => r.D).FirstOrDefault(); if (way.Item1 is null || way.D > 150) return null; var house = raw.Where(r => r.Layer == "housenumber").Select(r => (N: r.Tags.GetValueOrDefault("housenumber"), D: TileMath.DistanceM(lat, lon, r.Points[0].Lat, r.Points[0].Lon))).OrderBy(r => r.D).FirstOrDefault(); return new(house.N is { } n && house.D < 25 ? $"{way.Item1} {n}" : way.Item1, "Near here", lat, lon);
    }
}
