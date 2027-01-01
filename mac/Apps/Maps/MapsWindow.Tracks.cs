using System.Globalization;
using SkiaSharp;

namespace Arctolite.UI.Apps.Maps;

/// <summary>GPX and KML files, kept tracks with their heights, and printing.</summary>
public sealed partial class MapsWindow
{
    async Task SaveGpx(string name, IEnumerable<SavedPlace> places, IEnumerable<Track> tracks)
    {
        if (await Pick.Save(this, "Export GPX", FileName(name) + ".gpx", "gpx") is not { } path) return; var p = places.ToList(); var t = tracks.ToList(); if (!path.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase)) path += ".gpx"; try { await Task.Run(() => Storage.Put(path, TrackFiles.Gpx(name, p, t))); Toast("Exported", "Show in Finder", () => Mac.Reveal(path)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Couldn't save: " + e.Message); }
    }
    static string FileName(string name) { var f = string.Concat(name.Select(c => c is '/' or ':' or '\\' || char.IsControl(c) ? '_' : c)).Trim('.', ' '); return f.Length == 0 ? "Places" : f.Length > 100 ? f[..100] : f; }
    static bool IsLines(string path) => Path.GetExtension(path).ToLowerInvariant() is ".gpx" or ".kml" or ".kmz";
    /// <summary>A GPX or KML file: its places go into a new list, its lines are kept as tracks. The first line is shown.</summary>
    async Task ImportLines(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 100_000_000) { Toast("That file is too big to import"); return; } var (name, places, tracks) = await Task.Run(() => TrackFiles.Read(path)); if (_closed) return; if (places.Count == 0 && tracks.Count == 0) { Toast("There are no places or tracks in that file"); return; } PlaceList? list = null; var file = Plain(Path.GetFileNameWithoutExtension(path), 100); int added = 0;
            if (places.Count > 0) (list, added) = PlacesGeoJson.ImportInto(Lib, name is null ? null : Plain(name, 100), places.Select(p => p with { Name = Plain(p.Name), Address = Plain(p.Address, 500) }), file); KeptTrack? first = null; Track? line = null; foreach (var t in tracks.Take(200)) { var one = t with { Name = t.Name == "Track" ? file : Plain(t.Name) }; var k = await TrackFiles.Keep(one); first ??= k; line ??= one; } Saved();
            var said = (places.Count > 0 ? Places(places.Count) : "") + (places.Count > 0 && tracks.Count > 0 ? " and " : "") + (tracks.Count == 0 ? "" : tracks.Count == 1 ? "1 track" : tracks.Count + " tracks"); if (first is not null) ShowTrack(first, line!); Toast("Imported " + said + (list is null ? "" : $" into “{list.Name}”"), list is null ? "Saved" : "Open", () => _ = list is null ? ShowSaved() : ShowList(list));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidDataException or InvalidOperationException or FormatException) { Toast("That file couldn't be read as places or tracks"); Log.Info("Import: " + e.Message); }
    }
    async Task OpenTrack(KeptTrack k) { if (await TrackFiles.Open(k) is { } t) ShowTrack(k, t); else Toast("That track's file is gone", "Remove it", () => { D.Tracks.Remove(k); MapsApp.Save(); }); }
    void ShowTrack(KeptTrack k, Track t, bool fit = true)
    {
        if (!_osm) { if (!Online && !MapsApp.Offline.HasAreas) { Toast("Tracks need a map: connect to the internet or download an area first"); return; } OpenOsm(at: (t.Points[0].Lat, t.Points[0].Lon, 12)); } var s = new StackPanel(); var big = Ui.Text(Dist(t.Metres), 30, Skin.Text, FontWeight.Bold); big.Margin = new Thickness(2, 0, 0, 4); s.Children.Add(big); var facts = new List<string>(); string High(double m) => Miles ? $"{m * 3.28084:#,0} ft" : $"{m:#,0} m"; var climb = t.Climb; if (climb is { } c) facts.Add($"↑ {High(c.Up)}  ↓ {High(c.Down)}"); if (t.Time is { } time) facts.Add(Lasts(time.TotalSeconds) + (time.TotalHours > 0 ? $" · {(Miles ? t.Metres / 1609.344 : t.Metres / 1000) / time.TotalHours:0.0} {(Miles ? "mph" : "km/h")} on average" : "")); if (t.Points[0].At is { } day) facts.Add(day.ToLocalTime().ToString("D", CultureInfo.CurrentCulture)); if (facts.Count > 0) s.Children.Add(Note(string.Join("\n", facts)));
        if (climb is not null) { s.Children.Add(Caption("Height")); var high = t.Points.Where(p => p.Ele is not null).Select(p => p.Ele!.Value).ToList(); var chart = new HeightChart(t) { Height = 110 }; AutomationProperties.SetName(chart, $"Heights from {High(high.Min())} to {High(high.Max())}"); s.Children.Add(chart); var e = Ui.Text($"{High(high.Min())} to {High(high.Max())}", 12.5, Skin.SubText); e.Margin = new Thickness(2, 4, 0, 0); s.Children.Add(e); }
        void Again() => ShowTrack(k, t, false); var more = Button(Glyph.More, "More", () => { }); more.Click += () => ShowMenu([new(Glyph.Rename, "Rename…", async () => { if (await Sheets.Prompt("Rename", "Name", k.Name) is { } n && !string.IsNullOrWhiteSpace(n)) { k.Name = Plain(n, 200); MapsApp.Save(); Again(); } }), new("sf:printer", "Print…", () => _ = Print(), Hint: "⌘P"), new(Glyph.Delete, "Remove", () => _ = RemoveTrack(k), Danger: true)], more);
        ShowSide("track", k.Name, "Track", s, Again, Button(Glyph.Upload, "Export GPX", () => _ = SaveGpx(k.Name, [], [t with { Name = k.Name }])), more); Lay("way", []); Lay("alts", []); Lay("track", [LineOf(t.Points.Select(p => new[] { p.Lon, p.Lat }), new { })]); var ends = new[] { (P: t.Points[0], N: "Start"), (P: t.Points[^1], N: "End") }; _found = [.. ends.Select(e => new FoundPlace(e.N + " of " + k.Name, "", e.P.Lat, e.P.Lon))]; Lay("found", [.. ends.Select((e, i) => Dot(e.P.Lat, e.P.Lon, new { id = i.ToString(), name = e.N }))]); if (fit) Round(t.Points.Select(p => (p.Lat, p.Lon)));
    }
    async Task RemoveTrack(KeptTrack k) { if (!await Sheets.Confirm($"Remove “{k.Name}”?", "Its file goes to the Trash.", "Remove", danger: true)) return; D.Tracks.Remove(k); MapsApp.Save(); if (_sideKind == "track") CloseSide(); var f = TrackFiles.FileOf(k); await Task.Run(() => File.Exists(f) && Mac.Trash(f)); }

    /// <summary>A track's heights along its way.</summary>
    sealed class HeightChart(Track t) : Control
    {
        public override void Render(DrawingContext c)
        {
            double w = Bounds.Width, h = Bounds.Height, along = 0, all = t.Metres; if (w < 10 || all <= 0) return; var pts = new List<(double X, double E)>(); int every = Math.Max(1, t.Points.Count / 600); for (int i = 0; i < t.Points.Count; i++) { if (i > 0) along += TileMath.DistanceM(t.Points[i - 1].Lat, t.Points[i - 1].Lon, t.Points[i].Lat, t.Points[i].Lon); if (t.Points[i].Ele is { } e && (i % every == 0 || i == t.Points.Count - 1)) pts.Add((along / all, e)); } if (pts.Count < 2) return; double lo = pts.Min(p => p.E), hi = Math.Max(lo + 20, pts.Max(p => p.E)); Point At((double X, double E) p) => new(p.X * w, h - 6 - (p.E - lo) / (hi - lo) * (h - 14));
            var line = new StreamGeometry(); var fill = new StreamGeometry(); using (var g = line.Open()) { g.BeginFigure(At(pts[0]), false); foreach (var p in pts.Skip(1)) g.LineTo(At(p)); g.EndFigure(false); } using (var g = fill.Open()) { g.BeginFigure(new Point(pts[0].X * w, h), true); foreach (var p in pts) g.LineTo(At(p)); g.LineTo(new Point(pts[^1].X * w, h)); g.EndFigure(true); } var ink = Skin.AccentInk is SolidColorBrush b ? b.Color : Skin.Accent; c.DrawGeometry(new SolidColorBrush(ink, 0.18), null, fill); c.DrawGeometry(null, new Pen(new SolidColorBrush(ink), 2.5, lineJoin: PenLineJoin.Round), line);
        }
    }

    // ───────── printing ─────────
    TaskCompletionSource<bool>? _paper; bool _printing; /// <summary>For the checks: the last sheet that would have been printed.</summary>
    internal static byte[]? Printed { get; private set; }
    /// <summary>Google's page prints itself. The OpenStreetMap map prints in its light colours, with the turns or the places of the card.</summary>
    internal async Task Print()
    {
        if (!_osm) { if (_google is { } g && _said is null) g.Print(); else Toast("Open a map first"); return; } if (_printing || _map is not { } m || !_osmReady) return; _printing = true;
        try
        {
            bool dark = MapDark; if (dark) { _paper = new(); Post(new { cmd = "paper" }); await Task.WhenAny(_paper.Task, Task.Delay(8000)); } var picture = await m.Picture(); if (dark && _map == m) Post(new { cmd = "screen" }); if (picture is null) { Toast("The map couldn't be printed"); return; }
            string title = "Map", sub = ""; var lines = new List<(string, string)>(); if (_sideKind == "route" && _drawn is { } d) { var w = d.Ways[d.Chosen]; title = string.Join(" → ", d.Stops.Select(p => Plain(p.Name, 80))); sub = $"{Lasts(w.Seconds)} · {Dist(w.Metres)}" + (w.Via.Length > 0 ? " via " + w.Via : ""); int n = 1; lines.AddRange(w.Steps.Select(x => ($"{n++}.  {x.Text}", x.Metres > 0 ? Dist(x.Metres) : ""))); } else if (_sideKind is "results" or "place") { title = _found is [{ } one] ? one.Name : "Places found"; lines.AddRange(_found.Select(p => (p.Name, p.Address ?? p.Detail))); } else if (_sideKind == "track" && _side.Child is not null) title = "Track";
            else if (_osmView is { } v) sub = MapsUrls.Coord(Math.Round(v.Lat, 4)) + ", " + MapsUrls.Coord(Math.Round(v.Lon, 4)); bool letter = !RegionInfo.CurrentRegion.IsMetric || RegionInfo.CurrentRegion.TwoLetterISORegionName is "CA" or "MX"; var pdf = await Task.Run(() => Sheet(title, sub, picture, lines, letter)); Printed = pdf; if (!Pdf.Print(pdf, title, this) && !MacApp.Headless) Toast("Printing isn't possible right now");
        }
        finally { _printing = false; _paper = null; }
    }
    internal static byte[] Sheet(string title, string sub, byte[] picture, List<(string Left, string Right)> lines, bool letter)
    {
        float W = letter ? 612 : 595, H = letter ? 792 : 842, M = 42, y = M; using var o = new MemoryStream(); using var doc = SKDocument.CreatePdf(o, new SKDocumentPdfMetadata { Title = title, RasterDpi = 200, EncodingQuality = 92 }); using var bold = new SKFont(SKTypeface.FromFamilyName("Helvetica Neue", SKFontStyle.Bold), 17); using var plain = new SKFont(SKTypeface.FromFamilyName("Helvetica Neue"), 10.5f); using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true }; using var grey = new SKPaint { Color = new SKColor(90, 90, 96), IsAntialias = true }; using var rule = new SKPaint { Color = new SKColor(215, 215, 220), StrokeWidth = 0.6f }; var c = doc.BeginPage(W, H);
        static List<string> Wrap(string s, SKFont f, float w) { var l = new List<string>(); var now = ""; foreach (var word in s.Split(' ')) { var next = now.Length == 0 ? word : now + " " + word; if (f.MeasureText(next) <= w || now.Length == 0) now = next; else { l.Add(now); now = word; } } l.Add(now); return l; }
        void Text(string s, float x, float at, SKFont f, SKPaint p) { foreach (var (run, face) in Runs(s, f.Typeface)) { using var g = new SKFont(face, f.Size); c.DrawText(run, x, at, SKTextAlign.Left, g, p); x += g.MeasureText(run); } } foreach (var l in Wrap(title, bold, W - 2 * M).Take(3)) { y += 18; Text(l, M, y, bold, ink); y += 3; } if (sub.Length > 0) { y += 14; Text(sub, M, y, plain, grey); } y += 10;
        using (var codec = picture.Length == 0 ? null : SKCodec.Create(new MemoryStream(picture))) using (var plainest = codec is null ? null : SKBitmap.Decode(codec, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()))) using (var img = plainest is null ? null : SKImage.FromBitmap(plainest)) if (img is not null) { /* (plain sRGB: a PDF loses the colours of the screen's own colour space) */ float w = W - 2 * M, h = w * img.Height / img.Width, most = lines.Count > 0 ? H * 0.45f : H - y - M - 20; if (h > most) { w *= most / h; h = most; } c.DrawImage(img, SKRect.Create(M + (W - 2 * M - w) / 2, y, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell)); y += h + 14; } Text("© OpenStreetMap contributors · OpenFreeMap · OpenMapTiles · Printed from Arctolite Maps", M, y, plain, grey); y += 14;
        foreach (var (left, right) in lines) { float rw = right.Length > 0 ? Math.Min(200, plain.MeasureText(right)) : 0; var l = Wrap(left, plain, W - 2 * M - rw - 16); var r = Wrap(right, plain, 200); float h = Math.Max(l.Count, r.Count) * 13 + 7; if (y + h > H - M) { doc.EndPage(); c = doc.BeginPage(W, H); y = M; } c.DrawLine(M, y, W - M, y, rule); for (int i = 0; i < l.Count; i++) Text(l[i], M, y + 14 + i * 13, plain, ink); for (int i = 0; i < r.Count; i++) if (r[i].Length > 0) Text(r[i], W - M - plain.MeasureText(r[i]), y + 14 + i * 13, plain, grey); y += h; }
        doc.EndPage(); doc.Close(); return o.ToArray();
    }
    /// <summary>Letters Helvetica hasn't (Japanese, Arabic…) come from a font that has them.</summary>
    static IEnumerable<(string, SKTypeface)> Runs(string s, SKTypeface usual) { var b = new System.Text.StringBuilder(); SKTypeface now = usual; foreach (var r in s.EnumerateRunes()) { var f = usual.ContainsGlyph(r.Value) || r.Value < 256 ? usual : now != usual && now.ContainsGlyph(r.Value) ? now : SKFontManager.Default.MatchCharacter(r.Value) ?? usual; if (f != now && b.Length > 0) { yield return (b.ToString(), now); b.Clear(); } now = f; b.Append(r.ToString()); } if (b.Length > 0) yield return (b.ToString(), now); }
}
