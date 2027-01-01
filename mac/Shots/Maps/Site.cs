using System.Net;
using System.Text;

namespace Arctolite.Checks;

/// <summary>Stands in for the internet: Google's pages, OpenFreeMap's tiles and Overpass' answers, all made up here.</summary>
sealed class Site : HttpMessageHandler
{
    public static readonly List<string> Asked = new(); public static bool Slow, Broken; public static string? Overpass; public static int Pad; /// <summary>Tiles with names (and a style and letters to show them), not just roads.</summary>
    public static bool Rich; public static string? Found, Here, Ways; public static readonly List<string> Agents = new(); public static string Version = "20260101_001001_pt";

    /// <summary>A page with what the app looks for on Google's: the map, zoom buttons, links, a consent form.</summary>
    public static string Google(string url)
    {
        if (url.Contains("consent.google")) return "<!doctype html><title>Before you continue</title><body style='font:16px sans-serif;padding:40px'><h1>Before you continue to Google Maps</h1><button onclick=\"document.title='accepted'\">Accept all</button> <button onclick=\"document.title='rejected'\">Reject all</button>";
        return """
            <!doctype html><meta charset=utf-8><title>Google Maps</title>
            <style>body{margin:0;font:14px sans-serif}#scene{position:absolute;inset:0;background:repeating-linear-gradient(45deg,#e8f0e0 0 60px,#f8f4ea 60px 120px)}#panel{position:absolute;left:16px;top:16px;width:300px;background:#fff;padding:16px;border-radius:8px}</style>
            <div id=scene></div><div role=application><canvas width=1 height=1></canvas></div><div id=panel><h2>Google Maps (stand-in)</h2><p><a id=site href="https://cafe.example/menu" target=_blank>Website</a> · <a id=tel href="tel:+4970711234">Call</a> · <a id=same href="https://hotel.example/">Hotel</a></p><p id=out></p></div>
            <div id=zoom style="position:absolute;right:10px;bottom:10px"><button id=widget-zoom-in onclick="z(1)">+</button><button id=widget-zoom-out onclick="z(-1)">-</button></div>
            <script>let n=0;function z(d){n+=d;document.getElementById('out').textContent='zoom '+n}
            window.where=()=>navigator.geolocation.getCurrentPosition(p=>document.title='at '+p.coords.latitude,e=>document.title='no '+e.code)</script>
            """;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        var u = r.RequestUri!.AbsoluteUri; lock (Asked) Asked.Add(u); if (Slow) await Task.Delay(40, ct); if (Broken) throw new HttpRequestException("The network connection was lost.");
        HttpResponseMessage Ok(byte[] b) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(b) }; HttpResponseMessage Say(string s) => Ok(Encoding.UTF8.GetBytes(s)); var p = r.RequestUri.AbsolutePath;
        lock (Agents) Agents.Add(r.Headers.UserAgent.ToString()); if (u.Contains("/search?format=jsonv2")) return Say(Found ?? "[]"); if (u.Contains("/reverse?format=jsonv2")) return Say(Here ?? "{\"error\":\"Unable to geocode\"}"); if (u.Contains("/route/v1/")) return Say(Ways is { } w && !(w.StartsWith("!") && u.Contains("exclude=")) ? w.TrimStart('!') : Ways is null ? "{\"code\":\"NoRoute\"}" : "{\"code\":\"InvalidValue\"}");
        if (Rich && p.StartsWith("/fonts/")) return Ok(Letters(int.Parse(System.Text.RegularExpressions.Regex.Match(p, @"(\d+)-\d+\.pbf").Groups[1].Value))); if (u.StartsWith("https://overpass-api.de/")) return Say(Overpass ?? "{\"elements\":[]}"); if (p == "/planet") return Say("{\"tiles\":[\"https://tiles.openfreemap.org/planet/" + Version + "/{z}/{x}/{y}.pbf\"]}");
        if (p.StartsWith("/styles/")) { bool dark = p.EndsWith("dark"); string names = !Rich ? "" : ",{\"id\":\"names\",\"type\":\"symbol\",\"source\":\"openmaptiles\",\"source-layer\":\"poi\",\"layout\":{\"text-field\":[\"get\",\"name\"],\"text-font\":[\"Noto Sans Regular\"],\"text-size\":12}}"; return Say("{\"version\":8,\"name\":\"t\",\"sources\":{\"openmaptiles\":{\"type\":\"vector\",\"url\":\"https://tiles.openfreemap.org/planet\"}},\"sprite\":\"x\",\"glyphs\":\"x\",\"layers\":[{\"id\":\"bg\",\"type\":\"background\",\"paint\":{\"background-color\":\"" + (dark ? "#14161c" : "#efe9dd") + "\"}},{\"id\":\"roads\",\"type\":\"line\",\"source\":\"openmaptiles\",\"source-layer\":\"roads\",\"paint\":{\"line-color\":\"" + (dark ? "#46506a" : "#ffffff") + "\",\"line-width\":7}}" + names + "]}"); }
        if (p.EndsWith(".pbf") && p.StartsWith("/planet/")) return Ok(Rich ? Named(p) : Pad == 0 ? Tile() : [.. Tile(), .. Padding()]); if (p.EndsWith(".json")) return Say("{}"); return new(HttpStatusCode.NotFound);
    }

    /// <summary>A tile around Tübingen with a town, a café, two streets and their houses; elsewhere only roads.</summary>
    static byte[] Named(string path)
    {
        var c = path.Split('/')[^3..]; int z = int.Parse(c[0]), x = int.Parse(c[1]), y = int.Parse(c[2].Split('.')[0]); var (tx, ty) = Arctolite.Core.Apps.Maps.Offline.TileMath.Tile(48.52, 9.05, 14); if (z != 14 || x != tx || y != ty) return Tile(); var (px, py) = ((int)((Arctolite.Core.Apps.Maps.Offline.TileMath.MercX(9.05) * 16384 - x) * 4096), (int)((Arctolite.Core.Apps.Maps.Offline.TileMath.MercY(48.52) * 16384 - y) * 4096));
        return [.. Tile(), .. Layer("place", (1, [(px + 300, py - 400)], [("name", "Tübingen"), ("class", "city")])), .. Layer("poi", (1, [(px + 120, py)], [("name", "Café Lieb"), ("class", "cafe"), ("subclass", "cafe")]), (1, [(px - 420, py + 420)], [("name", "Bäckerei Gehr"), ("class", "bakery"), ("subclass", "bakery")]), (1, [(px + 500, py + 300)], [("name", "Café Ludwig"), ("class", "cafe"), ("subclass", "cafe")])),
            .. Layer("transportation_name", (2, [(px - 300, py + 100), (px + 300, py + 100)], [("name", "Marktplatz"), ("class", "minor")]), (2, [(px - 300, py + 300), (px + 300, py + 300)], [("name", "Neckargasse"), ("class", "minor")])), .. Layer("housenumber", (1, [(px - 100, py + 280)], [("housenumber", "3")]), (1, [(px + 200, py + 110)], [("housenumber", "3")]), (1, [(px - 200, py + 90)], [("housenumber", "5a")]))];
    }
    static void V(List<byte> l, uint v) { while (v > 127) { l.Add((byte)(v | 128)); v >>= 7; } l.Add((byte)v); } static void B(List<byte> l, uint field, IReadOnlyCollection<byte> d) { V(l, field << 3 | 2); V(l, (uint)d.Count); l.AddRange(d); } static uint Zig(int n) => (uint)(n << 1 ^ n >> 31);
    static byte[] Layer(string name, params (uint Type, (int X, int Y)[] P, (string K, string V)[] Tags)[] features)
    {
        var l = new List<byte>(); V(l, 15 << 3); V(l, 2); B(l, 1, Encoding.UTF8.GetBytes(name)); var keys = new List<string>(); var values = new List<string>(); int At(List<string> a, string s) { if (!a.Contains(s)) a.Add(s); return a.IndexOf(s); }
        foreach (var (type, p, tags) in features) { var g = new List<byte>(); V(g, 9); V(g, Zig(p[0].X)); V(g, Zig(p[0].Y)); if (p.Length > 1) { V(g, (uint)(p.Length - 1) << 3 | 2); for (int i = 1; i < p.Length; i++) { V(g, Zig(p[i].X - p[i - 1].X)); V(g, Zig(p[i].Y - p[i - 1].Y)); } } var t = new List<byte>(); foreach (var (k, v) in tags) { V(t, (uint)At(keys, k)); V(t, (uint)At(values, v)); } var f = new List<byte>(); B(f, 2, t); V(f, 3 << 3); V(f, type); B(f, 4, g); B(l, 2, f); }
        foreach (var k in keys) B(l, 3, Encoding.UTF8.GetBytes(k)); foreach (var v in values) { var b = new List<byte>(); B(b, 1, Encoding.UTF8.GetBytes(v)); B(l, 4, b); } V(l, 5 << 3); V(l, 4096); var o = new List<byte>(); B(o, 3, l); return o.ToArray();
    }
    /// <summary>Letters for the map (MapLibre's glyph format): each a plain little block.</summary>
    static byte[] Letters(int start)
    {
        var stack = new List<byte>(); B(stack, 1, "Noto"u8.ToArray()); B(stack, 2, Encoding.UTF8.GetBytes($"{start}-{start + 255}")); if (start == 0) for (uint id = 33; id < 256; id++) { var g = new List<byte>(); V(g, 1 << 3); V(g, id); var b = new byte[16 * 20]; for (int y = 4; y < 16; y++) for (int x = 4; x < 12; x++) b[y * 16 + x] = 255; B(g, 2, b); V(g, 3 << 3); V(g, 10); V(g, 4 << 3); V(g, 14); V(g, 5 << 3); V(g, 0); V(g, 6 << 3); V(g, Zig(-9)); V(g, 7 << 3); V(g, 12); B(stack, 3, g); } var o = new List<byte>(); B(o, 1, stack); return o.ToArray();
    }
    /// <summary>OSRM's answer for a way between two points, and a second one.</summary>
    public static string TwoWays(double lat, double lon, double lat2, double lon2)
    {
        string Step(string type, string mod, string name, double m, double a, double b, string more = "") => FormattableString.Invariant($"{{\"distance\":{m},\"duration\":60,\"name\":\"{name}\",\"mode\":\"driving\",\"maneuver\":{{\"type\":\"{type}\",\"modifier\":\"{mod}\",\"location\":[{b},{a}]{more}}}}}"); string Way(double bend, double m, double s, string via) => FormattableString.Invariant($"{{\"distance\":{m},\"duration\":{s},\"geometry\":{{\"type\":\"LineString\",\"coordinates\":[[{lon},{lat}],[{(lon + lon2) / 2},{(lat + lat2) / 2 + bend}],[{lon2},{lat2}]]}},\"legs\":[{{\"summary\":\"{via}\",\"steps\":[") + string.Join(',', Step("depart", "", "Marktplatz", 120, lat, lon), Step("turn", "left", "Neckargasse", 800, lat + 0.001, lon), Step("roundabout", "right", "B 27", 12000, lat, lon + 0.002, ",\"exit\":2"), Step("arrive", "right", "Königstraße", 0, lat2, lon2)) + "]}]}";
        return "{\"code\":\"Ok\",\"routes\":[" + Way(0.004, 42300, 2520, "B 27, B 14") + "," + Way(-0.006, 51000, 3100, "A 8") + "]}";
    }

    /// <summary>A field no reader knows, to make a tile heavy.</summary>
    static byte[] Padding() { var l = new List<byte> { 0x82, 0x01 }; uint v = (uint)Pad; while (v > 127) { l.Add((byte)(v | 128)); v >>= 7; } l.Add((byte)v); l.AddRange(new byte[Pad]); return l.ToArray(); }

    /// <summary>One vector tile (Mapbox' format, by hand): a layer "roads" with four crossing lines.</summary>
    static byte[] Tile()
    {
        var o = new List<byte>(); static void V(List<byte> l, uint v) { while (v > 127) { l.Add((byte)(v | 128)); v >>= 7; } l.Add((byte)v); } static void B(List<byte> l, uint field, IReadOnlyCollection<byte> d) { V(l, field << 3 | 2); V(l, (uint)d.Count); l.AddRange(d); } static uint Z(int n) => (uint)(n << 1 ^ n >> 31);
        var layer = new List<byte>(); V(layer, 15 << 3); V(layer, 2); B(layer, 1, Encoding.UTF8.GetBytes("roads"));
        foreach (var (x, y, dx, dy) in new[] { (0, 1000, 4096, 300), (0, 3000, 4096, -500), (1200, 0, 200, 4096), (3100, 0, -400, 4096) }) { var g = new List<byte>(); V(g, 1 << 3 | 1); V(g, Z(x)); V(g, Z(y)); V(g, 1 << 3 | 2); V(g, Z(dx)); V(g, Z(dy)); var f = new List<byte>(); V(f, 3 << 3); V(f, 2); B(f, 4, g); B(layer, 2, f); }
        V(layer, 5 << 3); V(layer, 4096); B(o, 3, layer); return o.ToArray();
    }

    public static string Places(double lat, double lon)
    {
        string N(long id, string name, double a, double b, string tags) => FormattableString.Invariant($"{{\"type\":\"node\",\"id\":{id},\"lat\":{lat + a},\"lon\":{lon + b},\"tags\":{{\"name\":\"{name}\",{tags}}}}}");
        return "{\"elements\":[" + string.Join(',', N(1, "Zum Löwen", 0.001, 0.001, "\"amenity\":\"restaurant\",\"cuisine\":\"regional\",\"opening_hours\":\"24/7\",\"phone\":\"+49 7071 1234\",\"website\":\"https://loewen.example\",\"addr:street\":\"Marktplatz\",\"addr:housenumber\":\"3\",\"addr:city\":\"Tübingen\""), N(2, "Pizzeria da Mario with a rather long name that has to be cut somewhere", -0.002, 0.003, "\"amenity\":\"restaurant\",\"opening_hours\":\"off\""), N(3, "<b>Hostile</b> & Söhne", 0.004, -0.002, "\"amenity\":\"fast_food\"")) + "]}";
    }
}
