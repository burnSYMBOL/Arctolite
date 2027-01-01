using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Arctolite.UI.Apps.Maps;

public readonly record struct TrackPoint(double Lat, double Lon, double? Ele, DateTime? At);
/// <summary>A walked or planned line from a GPX or KML file.</summary>
public sealed record Track(string Name, List<TrackPoint> Points)
{
    public double Metres { get { double m = 0; for (int i = 1; i < Points.Count; i++) m += TileMath.DistanceM(Points[i - 1].Lat, Points[i - 1].Lon, Points[i].Lat, Points[i].Lon); return m; } }
    public TimeSpan? Time => Points.Count > 1 && Points[0].At is { } a && Points[^1].At is { } b && b > a ? b - a : null;
    /// <summary>Metres up and down; small wobbles of the height don't count.</summary>
    public (double Up, double Down)? Climb { get { double up = 0, down = 0; double? last = null; foreach (var p in Points) { if (p.Ele is not { } e) continue; if (last is not { } l) { last = e; continue; } if (Math.Abs(e - l) < 3) continue; if (e > l) up += e - l; else down += l - e; last = e; } return last is null ? null : (up, down); } }
}
/// <summary>What Maps remembers of a kept track (the line itself is a GPX file of its own).</summary>
public sealed class KeptTrack { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Name { get; set; } = ""; public double Metres { get; set; } public DateTime Added { get; set; } = DateTime.UtcNow; }

/// <summary>GPX and KML (KMZ) in and out. Files from anywhere: no DTDs, nothing fetched, sizes limited.</summary>
public static class TrackFiles
{
    const int MostPoints = 400_000, MostPlaces = 20_000; static readonly CultureInfo I = CultureInfo.InvariantCulture;
    public static (string? Name, List<ImportedPlace> Places, List<Track> Tracks) Read(string path)
    {
        if (!path.EndsWith(".kmz", StringComparison.OrdinalIgnoreCase)) { using var f = File.OpenRead(path); return Parse(f); }
        using var z = ZipFile.OpenRead(path); var e = z.Entries.Where(x => x.FullName.EndsWith(".kml", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.FullName.Count(c => c == '/')).FirstOrDefault() ?? throw new InvalidDataException("no KML inside"); if (e.Length > 150_000_000) throw new InvalidDataException("too big"); using var s = e.Open(); return Parse(new Most(s, 150_000_000));
    }
    /// <summary>Reads up to a limit, whatever a zip says about itself.</summary>
    sealed class Most(Stream s, long left) : Stream { public override int Read(byte[] b, int o, int n) { int g = s.Read(b, o, (int)Math.Min(n, Math.Max(1, left))); left -= g; return left < 0 ? throw new InvalidDataException("too big") : g; } public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); } public override void Flush() { } public override long Seek(long a, SeekOrigin b) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int n) => throw new NotSupportedException(); }

    internal static (string? Name, List<ImportedPlace> Places, List<Track> Tracks) Parse(Stream from)
    {
        using var r = XmlReader.Create(from, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreWhitespace = true }); string? title = null; var places = new List<ImportedPlace>(); var tracks = new List<Track>(); int points = 0; var open = new Stack<string>();
        // what's being read: a point (gpx wpt, trkpt, rtept) or a Placemark (kml)
        string name = "", desc = "", mark = "", markText = "", address = ""; double la = double.NaN, lo = double.NaN; double? ele = null; DateTime? at = null; List<TrackPoint>? line = null; string lineName = ""; var lines = new List<List<TrackPoint>>(); (double, double)? spot = null; bool gx = false; var times = new List<DateTime?>();
        static string Cut(string s, int n) { s = s.Trim(); return s.Length > n ? s[..n] : s; } static double Num(string? s) => double.TryParse(s, NumberStyles.Float, I, out var v) ? v : double.NaN; static DateTime? When(string s) => DateTime.TryParse(s, I, DateTimeStyles.RoundtripKind, out var d) ? d.ToUniversalTime() : null;
        void End(string e)
        {
            switch (e)
            {
                case "wpt": if (MapsUrls.ValidLatLng(la, lo) && places.Count < MostPlaces) places.Add(new(name.Length > 0 ? Cut(name, 200) : "Waypoint", "", Cut(desc, 4000), la, lo)); name = desc = ""; break;
                case "trkpt" or "rtept": if (MapsUrls.ValidLatLng(la, lo) && points++ < MostPoints) line?.Add(new(la, lo, ele, at)); break;
                case "trkseg": break; // (a gap in the recording: the line goes on)
                case "trk" or "rte": if (line is { Count: > 1 }) tracks.Add(new(lineName.Length > 0 ? Cut(lineName, 200) : "Track", line)); line = null; lineName = ""; break;
                case "Placemark": if (spot is { } s && places.Count < MostPlaces) places.Add(new(mark.Length > 0 ? Cut(mark, 200) : "Place", "", Cut(System.Text.RegularExpressions.Regex.Replace(WebUtility(markText), "<[^>]{0,2000}>", " "), 4000), s.Item1, s.Item2)); else if (lines.Count == 0 && address.Length > 0 && places.Count < MostPlaces) places.Add(new(mark.Length > 0 ? Cut(mark, 200) : Cut(address, 200), Cut(address, 500), "", null, null)); foreach (var l in lines) if (l.Count > 1) tracks.Add(new(mark.Length > 0 ? Cut(mark, 200) : "Track", l)); lines = new(); spot = null; mark = markText = address = ""; break;
                case "Track" when gx: if (line is { Count: > 1 }) lines.Add([.. line.Select((p, i) => p with { At = i < times.Count ? times[i] : null })]); line = null; times.Clear(); gx = false; break;
            }
        }
        while (r.Read())
        {
            if (r.NodeType == XmlNodeType.Element)
            {
                var e = r.LocalName; bool empty = r.IsEmptyElement; if (open.Count > 200) throw new InvalidDataException("too deep"); if (e is "wpt" or "trkpt" or "rtept") { la = Num(r.GetAttribute("lat")); lo = Num(r.GetAttribute("lon")); ele = null; at = null; } else if (e is "trk" or "rte") line = new(); else if (e == "Track" && open.Contains("Placemark")) { gx = true; line = new(); times.Clear(); } if (empty) End(e); else open.Push(e);
            }
            else if (r.NodeType == XmlNodeType.EndElement) { if (open.Count > 0) open.Pop(); End(r.LocalName); }
            else if (r.NodeType is XmlNodeType.Text or XmlNodeType.CDATA && open.TryPeek(out var on))
            {
                var t = r.Value; var up = open.Skip(1).FirstOrDefault(); switch (on)
                {
                    case "name": if (up == "wpt") name = t; else if (up is "trk" or "rte") lineName = t; else if (up == "Placemark") mark = t; else if (up is "metadata" or "gpx" or "Document" || up == "Folder" && title is null) title = Cut(t, 100); break;
                    case "desc" or "cmt" when up == "wpt": if (desc.Length == 0) desc = t; break; case "description" when up == "Placemark": markText = t; break; case "address" when up == "Placemark": address = t.Trim(); break; case "ele": ele = Num(t) is var v && double.IsFinite(v) ? v : null; break; case "time" when up is "trkpt" or "rtept": at = When(t); break; case "when" when gx: times.Add(When(t)); break;
                    case "coord" when gx: { var c = t.Split(' ', StringSplitOptions.RemoveEmptyEntries); if (c.Length >= 2 && MapsUrls.ValidLatLng(Num(c[1]), Num(c[0])) && points++ < MostPoints) line!.Add(new(Num(c[1]), Num(c[0]), c.Length > 2 && Num(c[2]) is var h && double.IsFinite(h) ? h : null, null)); break; }
                    case "coordinates": { var l = new List<TrackPoint>(); foreach (var c in t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) { var q = c.Split(','); if (q.Length < 2 || !MapsUrls.ValidLatLng(Num(q[1]), Num(q[0])) || points++ >= MostPoints) continue; double h = q.Length > 2 ? Num(q[2]) : double.NaN; l.Add(new(Num(q[1]), Num(q[0]), double.IsFinite(h) && h != 0 ? h : null, null)); } if (l.Count == 0) break; if (up == "Point") spot = (l[0].Lat, l[0].Lon); else if (open.Contains("Placemark")) lines.Add(l); break; }
                }
            }
        }
        return (title, places, tracks);
    }
    static string WebUtility(string s) => System.Net.WebUtility.HtmlDecode(s);

    /// <summary>A GPX 1.1 file with places and lines, for hiking apps, watches and bicycle computers.</summary>
    public static byte[] Gpx(string? title, IEnumerable<SavedPlace> places, IEnumerable<Track> tracks)
    {
        const string ns = "http://www.topografix.com/GPX/1/1"; using var m = new MemoryStream(); static string Clean(string s) => new([.. s.Where(XmlConvert.IsXmlChar)]);
        using (var w = XmlWriter.Create(m, new() { Indent = true, Encoding = new UTF8Encoding(false) }))
        {
            w.WriteStartElement("gpx", ns); w.WriteAttributeString("version", "1.1"); w.WriteAttributeString("creator", "Arctolite Maps"); if (!string.IsNullOrWhiteSpace(title)) { w.WriteStartElement("metadata", ns); w.WriteElementString("name", ns, Clean(title)); w.WriteEndElement(); }
            void At(string e, double la, double lo) { w.WriteStartElement(e, ns); w.WriteAttributeString("lat", MapsUrls.Coord(la)); w.WriteAttributeString("lon", MapsUrls.Coord(lo)); } foreach (var p in places.Where(p => p.HasPoint)) { At("wpt", p.Latitude!.Value, p.Longitude!.Value); w.WriteElementString("name", ns, Clean(p.Name)); if (p.Notes.Trim().Length > 0) w.WriteElementString("desc", ns, Clean(p.Notes.Trim())); w.WriteEndElement(); }
            foreach (var t in tracks) { w.WriteStartElement("trk", ns); w.WriteElementString("name", ns, Clean(t.Name)); w.WriteStartElement("trkseg", ns); foreach (var p in t.Points) { At("trkpt", p.Lat, p.Lon); if (p.Ele is { } e) w.WriteElementString("ele", ns, e.ToString("0.#", I)); if (p.At is { } d) w.WriteElementString("time", ns, d.ToString("yyyy-MM-ddTHH:mm:ssZ", I)); w.WriteEndElement(); } w.WriteEndElement(); w.WriteEndElement(); }
            w.WriteEndElement();
        }
        return m.ToArray();
    }

    // ───────── kept tracks ─────────
    static string Dir => Path.Combine(AppHost.DataDir(MapsApp.Info), "Tracks"); internal static string FileOf(KeptTrack t) => Path.Combine(Dir, Path.GetFileName(t.Id) + ".gpx");
    public static async Task<KeptTrack> Keep(Track t) { var k = new KeptTrack { Name = t.Name, Metres = t.Metres }; await Task.Run(() => { Directory.CreateDirectory(Dir); Storage.Put(FileOf(k), Gpx(t.Name, [], [t])); }); MapsApp.Data.Tracks.Insert(0, k); MapsApp.Save(); return k; }
    public static async Task<Track?> Open(KeptTrack k) { try { return await Task.Run(() => Read(FileOf(k)).Tracks.FirstOrDefault()) is { } t ? t with { Name = k.Name } : null; } catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException or InvalidDataException) { Log.Info("Track: " + e.Message); return null; } }
}
