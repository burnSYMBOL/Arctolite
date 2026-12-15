using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Whiteboard;

/// <summary>Everything needed to write a board file, prepared on the UI thread so it can be written on any thread.</summary>
public sealed record BoardSnapshot(string Path, string Json, byte[] Isf, IReadOnlyDictionary<string, byte[]> Images, byte[]? Thumb);

/// <summary>A board in the gallery: where it is, its name, when it changed and its (frozen) thumbnail.</summary>
public sealed record BoardListing(string Path, string Name, DateTime Modified, BitmapSource? Thumb);

/// <summary>
/// What <see cref="BoardRenderer"/> needs of an item: its data, its picture (pictures and link cards) and, for a
/// connector, its route in world coordinates. A <see cref="BoardItem"/> without its WPF elements.
/// </summary>
public sealed record BoardDrawItem(BoardItemData Data, BitmapSource? Bitmap, IReadOnlyList<Point> Route);

/// <summary>A board read from disk: its document, ink and picture files.</summary>
public sealed record LoadedBoard(BoardDoc Doc, StrokeCollection Strokes, Dictionary<string, byte[]> Images);

/// <summary>
/// Board files. An .arcboard is a zip: board.json (name, background, notes, text boxes, pictures, view),
/// strokes.isf (the ink, in Windows' Ink Serialized Format), images/* and thumb.png for the gallery.
/// Boards live in %LOCALAPPDATA%\Arctolite\Whiteboard\Boards; one opened from elsewhere is saved where it is.
/// </summary>
public static class BoardStore
{
    public const string Extension = ".arcboard";

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    static readonly object WriteLock = new();

    public static string Dir
    {
        get
        {
            var d = Path.Combine(AppHost.DataDir(WhiteboardApp.Info), "Boards");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }
    }

    /// <summary>A fresh file name in the boards folder (names are kept inside the file, so renaming never moves it).</summary>
    public static string NewPath() => Path.Combine(Dir, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6] + Extension);

    public static string ToJson(BoardDoc doc) => JsonSerializer.Serialize(doc, Json);

    /// <summary>Every board in the boards folder, newest first, with thumbnails. Runs off the UI thread.</summary>
    public static Task<List<BoardListing>> ListAsync() => Task.Run(() =>
    {
        var list = new List<BoardListing>();
        string[] files;
        try { files = Directory.GetFiles(Dir, "*" + Extension); } catch { return list; }
        foreach (var f in files)
        {
            try
            {
                using var zip = ZipFile.OpenRead(f);
                var doc = ReadDoc(zip) ?? new BoardDoc { Name = Path.GetFileNameWithoutExtension(f) };
                BitmapSource? thumb = null;
                if (zip.GetEntry("thumb.png") is { } t)
                {
                    using var s = t.Open();
                    thumb = Decode(ReadAll(s), 0);
                }
                list.Add(new BoardListing(f, doc.Name, doc.Modified, thumb));
            }
            catch (Exception ex) { Log.Warn("Whiteboard list " + f + ": " + ex.Message); }
        }
        return list.OrderByDescending(b => b.Modified).ToList();
    });

    static BoardDoc? ReadDoc(ZipArchive zip)
    {
        if (zip.GetEntry("board.json") is not { } e) return null;
        using var s = e.Open();
        using var r = new StreamReader(s);
        return JsonSerializer.Deserialize<BoardDoc>(r.ReadToEnd(), Json);
    }

    static byte[] ReadAll(Stream s)
    {
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>Reads a board (call on the UI thread: the ink is used there).</summary>
    public static LoadedBoard Load(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var doc = ReadDoc(zip) ?? new BoardDoc { Name = Path.GetFileNameWithoutExtension(path) };
        // Older boards (version 1, no layers) are brought up to date here; they're written in the new version on save.
        int was = BoardFormat.Upgrade(doc);
        if (BoardFormat.IsNewer(was)) Log.Warn($"Whiteboard: {Path.GetFileName(path)} is format {was}, newer than {BoardFormat.CurrentVersion}");
        var strokes = new StrokeCollection();
        if (zip.GetEntry("strokes.isf") is { } isf)
        {
            using var s = isf.Open();
            var bytes = ReadAll(s);
            if (bytes.Length > 0)
            {
                try { strokes = new StrokeCollection(new MemoryStream(bytes)); }
                catch (Exception ex) { Log.Warn("Whiteboard ink: " + ex.Message); }
            }
        }
        var images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in zip.Entries)
        {
            if (!e.FullName.StartsWith("images/", StringComparison.OrdinalIgnoreCase) || e.Length == 0) continue;
            using var s = e.Open();
            images[e.FullName] = ReadAll(s);
        }
        return new LoadedBoard(doc, strokes, images);
    }

    /// <summary>Writes a board safely (a temporary file, then a swap). Any thread; writes never overlap.</summary>
    public static void Write(BoardSnapshot snap)
    {
        lock (WriteLock)
        {
            var tmp = snap.Path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(snap.Path)!);
                using (var fs = File.Create(tmp))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    void Put(string name, byte[] data, CompressionLevel level)
                    {
                        var e = zip.CreateEntry(name, level);
                        using var s = e.Open();
                        s.Write(data, 0, data.Length);
                    }
                    Put("board.json", System.Text.Encoding.UTF8.GetBytes(snap.Json), CompressionLevel.Optimal);
                    Put("strokes.isf", snap.Isf, CompressionLevel.Fastest);
                    foreach (var (name, data) in snap.Images) Put(name, data, CompressionLevel.NoCompression);
                    if (snap.Thumb is { Length: > 0 }) Put("thumb.png", snap.Thumb, CompressionLevel.NoCompression);
                }
                File.Move(tmp, snap.Path, true);
            }
            catch (Exception ex)
            {
                Log.Warn("Whiteboard save: " + ex.Message);
                try { File.Delete(tmp); } catch { }
            }
        }
    }

    /// <summary>Changes the name stored in a closed board's file.</summary>
    public static void Rename(string path, string name)
    {
        lock (WriteLock)
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            var doc = ReadDoc(zip) ?? new BoardDoc();
            doc.Name = name;
            zip.GetEntry("board.json")?.Delete();
            var e = zip.CreateEntry("board.json");
            using var s = e.Open();
            var bytes = System.Text.Encoding.UTF8.GetBytes(ToJson(doc));
            s.Write(bytes, 0, bytes.Length);
        }
    }

    /// <summary>Copies a board under a new name; returns the copy's path.</summary>
    public static string Duplicate(string path, string name)
    {
        var copy = NewPath();
        lock (WriteLock) File.Copy(path, copy);
        Rename(copy, name);
        return copy;
    }

    /// <summary>Decodes a picture into a frozen bitmap (safe to hand between threads). 0 = full size.</summary>
    public static BitmapSource? Decode(byte[] bytes, int maxWidth)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (maxWidth > 0) bi.DecodePixelWidth = maxWidth;
            bi.StreamSource = new MemoryStream(bytes);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch (Exception ex) { Log.Warn("Whiteboard picture: " + ex.Message); return null; }
    }

    public static byte[] EncodePng(BitmapSource bmp)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}

/// <summary>
/// Which layer a stroke is on: a custom property saved inside the ink file (strokes.isf), so ink from before layers
/// simply has none (and goes on the bottom layer when the board is opened).
/// </summary>
public static class InkLayer
{
    public static readonly Guid Property = new("6f1b2c7e-3a54-4d0f-9b8e-2c5a7d41e9a3");

    public static string? Get(Stroke s)
    {
        try { return s.ContainsPropertyData(Property) ? s.GetPropertyData(Property) as string : null; }
        catch { return null; }
    }

    public static void Set(Stroke s, string id)
    {
        if (Get(s) == id) return;
        if (s.ContainsPropertyData(Property)) s.RemovePropertyData(Property);
        s.AddPropertyData(Property, id);
    }
}

/// <summary>
/// Draws a board (pictures, notes, text, then ink on top — the same order as on screen) into a DrawingContext.
/// Used for gallery thumbnails, PNG export, the clipboard and printing, so they never depend on what's on screen.
/// </summary>
public static class BoardRenderer
{
    static readonly Typeface Face = new(Theme.UiFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public static readonly Brush StickyText = Frozen(new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)));

    static Brush Frozen(Brush b) { b.Freeze(); return b; }

    /// <summary>A light background (by luminance; see-through counts as light).</summary>
    public static bool IsLight(Color c) => c.A < 0x80 || (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255 > 0.5;

    /// <summary>
    /// Draws the items and ink in world coordinates, layer by layer (bottom first; hidden layers are left out);
    /// <paramref name="whiteInkToBlack"/> is for paper and light exports.
    /// </summary>
    public static void Draw(DrawingContext dc, IEnumerable<BoardItem> items, StrokeCollection strokes, bool whiteInkToBlack, IReadOnlyList<BoardLayerData> layers, bool lightBoard = true) =>
        Draw(dc, items.Select(i => new BoardDrawItem(i.Data, i.Bitmap, i.Route)), strokes, whiteInkToBlack, layers, lightBoard);

    /// <summary>The same, from plain item data (no WPF elements): what "Export my data" draws a board file with, on its own STA thread.</summary>
    public static void Draw(DrawingContext dc, IEnumerable<BoardDrawItem> items, StrokeCollection strokes, bool whiteInkToBlack, IReadOnlyList<BoardLayerData> layers, bool lightBoard = true)
    {
        if (whiteInkToBlack) lightBoard = true;
        if (layers.Count == 0) { DrawLayer(dc, items, strokes, whiteInkToBlack, lightBoard); return; }
        var itemList = items.ToList();
        foreach (var layer in layers)
        {
            if (layer.Hidden) continue;
            var id = layer.Id;
            var its = itemList.Where(i => BoardLayers.Resolve(layers, i.Data.Layer) == id);
            var sc = new StrokeCollection(strokes.Where(s => BoardLayers.Resolve(layers, InkLayer.Get(s)) == id));
            DrawLayer(dc, its, sc, whiteInkToBlack, lightBoard);
        }
    }

    static void DrawLayer(DrawingContext dc, IEnumerable<BoardDrawItem> items, StrokeCollection strokes, bool whiteInkToBlack, bool lightBoard)
    {
        foreach (var it in items)
        {
            var d = it.Data;
            var r = new Rect(d.X, d.Y, Math.Max(1, d.W), Math.Max(1, d.H));
            switch (d.Kind)
            {
                case BoardItemKind.Image:
                    if (it.Bitmap is { } bmp) dc.DrawImage(bmp, r);
                    break;
                case BoardItemKind.Sticky:
                    dc.DrawRoundedRectangle(new SolidColorBrush(Theme.Parse(d.Color, Colors.Gold)), null, r, 6, 6);
                    DrawText(dc, d.Text, r, d.FontSize, StickyText, 14);
                    break;
                case BoardItemKind.Text:
                    var c = d.Color == "auto" ? (lightBoard ? Colors.Black : Colors.White) : Theme.Parse(d.Color, Colors.Black);
                    if (whiteInkToBlack && c == Colors.White) c = Colors.Black;
                    DrawText(dc, d.Text, r, d.FontSize, new SolidColorBrush(c), 6);
                    break;
                case BoardItemKind.Shape:
                {
                    var fill = Theme.Parse(d.Color, Colors.Transparent);
                    double lw = Math.Max(0.5, d.LineWidth);
                    var inner = r;
                    inner.Inflate(-lw / 2, -lw / 2);
                    if (inner.Width <= 0 || inner.Height <= 0) inner = r;
                    var pen = d.Stroke is { } s ? new Pen(new SolidColorBrush(Theme.Parse(s, Colors.Gray)), lw) : null;
                    dc.DrawGeometry(new SolidColorBrush(fill), pen, BoardItem.ShapeGeometry(d.Shape, inner));
                    double inset = d.Shape is BoardShape.Diamond or BoardShape.Ellipse ? 0.15 : 0;
                    var tr = new Rect(r.X + r.Width * inset, r.Y + r.Height * inset * 0.5, Math.Max(1, r.Width * (1 - 2 * inset)), Math.Max(1, r.Height * (1 - inset)));
                    DrawText(dc, d.Text, tr, d.FontSize, new SolidColorBrush(BoardItem.TextOn(fill, lightBoard)), 12, center: true, top: d.TextTop, bold: d.TextTop);
                    break;
                }
                case BoardItemKind.Connector:
                {
                    if (it.Route.Count < 2) break;
                    var brush = new SolidColorBrush(Theme.Parse(d.Color, Colors.Gray));
                    var (line, heads) = BoardItem.ConnectorGeometryFor(it.Route, d);
                    double lw = Math.Max(0.5, d.LineWidth);
                    dc.DrawGeometry(null, new Pen(brush, lw) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);
                    dc.DrawGeometry(brush, new Pen(brush, lw / 2) { LineJoin = PenLineJoin.Round }, heads);
                    if (!string.IsNullOrEmpty(d.Text))
                    {
                        var (mx, my) = ConnectorGeometry.Middle(it.Route.Select(p => (p.X, p.Y)).ToList());
                        var ft = Formatted(d.Text, Math.Max(4, d.FontSize), brush, true);
                        var box = new Rect(mx - ft.Width / 2 - 6, my - ft.Height / 2 - 1, ft.Width + 12, ft.Height + 2);
                        dc.DrawRoundedRectangle(new SolidColorBrush(lightBoard ? Colors.White : Color.FromRgb(0x1C, 0x1C, 0x1E)), null, box, 6, 6);
                        dc.DrawText(ft, new Point(mx - ft.Width / 2, my - ft.Height / 2));
                    }
                    break;
                }
                case BoardItemKind.Link:
                {
                    var bg = lightBoard ? Color.FromRgb(0xF7, 0xF7, 0xF9) : Color.FromRgb(0x2C, 0x2C, 0x2E);
                    var fg = new SolidColorBrush(lightBoard ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Colors.White);
                    dc.DrawRoundedRectangle(new SolidColorBrush(bg), new Pen(new SolidColorBrush(Color.FromArgb(0x55, 0x8E, 0x8E, 0x93)), 1.5), r, 14, 14);
                    double scale = Math.Max(0.2, d.W / 360);
                    double footer = 70 * scale;
                    if (it.Bitmap is { } pic && r.Height > footer)
                    {
                        var picArea = new Rect(r.X, r.Y, r.Width, r.Height - footer);
                        dc.PushClip(new RectangleGeometry(picArea, 14, 14));
                        // Fill the area (like UniformToFill), anchored at the top.
                        double s2 = Math.Max(picArea.Width / Math.Max(1, pic.Width), picArea.Height / Math.Max(1, pic.Height));
                        dc.DrawImage(pic, new Rect(picArea.X + (picArea.Width - pic.Width * s2) / 2, picArea.Y, pic.Width * s2, pic.Height * s2));
                        dc.Pop();
                    }
                    var title = string.IsNullOrWhiteSpace(d.Text) ? d.Url ?? "" : d.Text;
                    DrawText(dc, title, new Rect(r.X, r.Bottom - footer, r.Width, footer * 0.62), 17 * scale, fg, 14 * scale, bold: true);
                    DrawText(dc, WebSnippet.Host(d.Url ?? ""), new Rect(r.X, r.Bottom - footer * 0.45, r.Width, footer * 0.45), 13 * scale, fg, 14 * scale);
                    break;
                }
            }
        }
        if (!whiteInkToBlack) { strokes.Draw(dc); return; }
        foreach (var s in strokes)
        {
            if (s.DrawingAttributes.Color == Colors.White)
            {
                var copy = s.Clone();
                copy.DrawingAttributes.Color = Colors.Black;
                copy.Draw(dc);
            }
            else s.Draw(dc);
        }
    }

    static readonly Typeface Bold = new(Theme.UiFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    static FormattedText Formatted(string text, double size, Brush fg, bool bold) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? Bold : Face, Math.Max(4, size), fg, 1.0);

    static void DrawText(DrawingContext dc, string text, Rect r, double size, Brush fg, double pad, bool center = false, bool top = true, bool bold = false)
    {
        if (string.IsNullOrEmpty(text) || r.Width <= pad * 2) return;
        var ft = Formatted(text, size, fg, bold);
        ft.MaxTextWidth = r.Width - pad * 2;
        ft.MaxTextHeight = Math.Max(size, r.Height - pad * 2);
        ft.Trimming = TextTrimming.CharacterEllipsis;
        if (center) ft.TextAlignment = TextAlignment.Center;
        double y = r.Y + pad;
        if (!top) y = r.Y + Math.Max(pad, (r.Height - ft.Height) / 2);
        dc.DrawText(ft, new Point(r.X + pad, y));
    }

    /// <summary>
    /// Renders the world rectangle <paramref name="area"/> at <paramref name="scale"/> (capped so the picture stays
    /// under 8000 px a side) onto <paramref name="background"/>. Null when the area is empty.
    /// </summary>
    public static BitmapSource? Render(Rect area, double scale, Color background, IEnumerable<BoardItem> items, StrokeCollection strokes, bool whiteInkToBlack, IReadOnlyList<BoardLayerData> layers, bool? lightBoard = null) =>
        Render(area, scale, background, items.Select(i => new BoardDrawItem(i.Data, i.Bitmap, i.Route)).ToList(), strokes, whiteInkToBlack, layers, lightBoard);

    public static BitmapSource? Render(Rect area, double scale, Color background, IReadOnlyList<BoardDrawItem> items, StrokeCollection strokes, bool whiteInkToBlack, IReadOnlyList<BoardLayerData> layers, bool? lightBoard = null)
    {
        if (area.IsEmpty || area.Width < 1 || area.Height < 1 || double.IsInfinity(area.Width)) return null;
        scale = Math.Min(scale, Math.Min(8000 / area.Width, 8000 / area.Height));
        int pw = Math.Max(1, (int)Math.Ceiling(area.Width * scale)), ph = Math.Max(1, (int)Math.Ceiling(area.Height * scale));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, pw, ph));
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, -area.X * scale, -area.Y * scale));
            Draw(dc, items, strokes, whiteInkToBlack, layers, lightBoard ?? IsLight(background));
            dc.Pop();
        }
        var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>A gallery thumbnail (480 × 300) of the whole board, or of an empty board.</summary>
    public static BitmapSource Thumbnail(Rect content, Color background, IEnumerable<BoardItem> items, StrokeCollection strokes, IReadOnlyList<BoardLayerData> layers)
    {
        const int W = 480, H = 300;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, W, H));
            if (!content.IsEmpty && content.Width > 0 && content.Height > 0)
            {
                var vp = BoardViewport.Fit(content.X, content.Y, content.Width, content.Height, W, H, 18, 2);
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, W, H)));
                dc.PushTransform(new MatrixTransform(vp.Scale, 0, 0, vp.Scale, vp.OffsetX, vp.OffsetY));
                Draw(dc, items, strokes, false, layers, IsLight(background));
                dc.Pop();
                dc.Pop();
            }
        }
        var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }
}
