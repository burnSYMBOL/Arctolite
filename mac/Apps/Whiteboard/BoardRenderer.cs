using System.Globalization;
using System.Text;
using System.Xml;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Services;
using Avalonia.Media.TextFormatting;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Skia.Helpers;
using SkiaSharp;

namespace Arctolite.UI.Whiteboard;

/// <summary>
/// What <see cref="BoardRenderer"/> needs of an item: its data, its picture (pictures and link cards) and, for a
/// connector, its route in world coordinates. A <see cref="BoardItem"/> without its controls.
/// </summary>
sealed record BoardDrawItem(BoardItemData Data, BitmapSource? Bitmap, IReadOnlyList<Point> Route, byte[]? File = null);

/// <summary>
/// Draws a board (pictures, notes, text, then ink on top, the same order as on screen) into a DrawingContext.
/// Used for gallery thumbnails, exports, the clipboard and printing, so they never depend on what's on screen.
/// </summary>
static class BoardRenderer
{
    static readonly Typeface Face = new(Skin.UiFont), Bold = new(Skin.UiFont, FontStyle.Normal, FontWeight.SemiBold);
    public static readonly Brush StickyText = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
    static readonly Color Ink1C = Color.FromRgb(0x1C, 0x1C, 0x1E);

    /// <summary>The distance between lines, that of Windows' interface font, so that text fills its box alike on both.</summary>
    public static double LineHeight(double fontSize) => Math.Max(1, fontSize) * 1.33;

    /// <summary>A light background (by luminance; see-through counts as light).</summary>
    public static bool IsLight(Color c) => c.A < 0x80 || (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255 > 0.5;

    public static List<BoardDrawItem> Plain(IEnumerable<BoardItem> items) => items.Select(i => new BoardDrawItem(i.Data, i.Bitmap, i.Route, i.ImageBytes)).ToList();

    /// <summary>What an item draws, on screen or in an export: its colours, boxes and texts worked out in one place for pictures, PDF and SVG.</summary>
    interface IPen
    {
        void Rect(Rect r, double round, Color fill, Color? line = null, double width = 0);
        void Shape(Geometry g, Color? fill, Color? line, double width, string? dash = null);
        void Image(Bitmap b, byte[]? file, Rect to, Rect? clip = null, double round = 0);
        void Text(string text, Rect r, double size, Color c, double pad, Words look, bool top = true);
        /// <summary>Draws something turned about a point (degrees, clockwise) and see-through.</summary>
        void Within(double turn, Point about, double opacity, Action draw);
        void Label(string text, double x, double y, double size, Color c, Color back);
        void Ink(IReadOnlyList<InkShape> shapes, bool whiteToBlack);
    }

    /// <summary>
    /// Draws the items and ink in world coordinates, layer by layer (bottom first; hidden layers are left out);
    /// <paramref name="whiteInkToBlack"/> is for paper and light exports. <paramref name="only"/>: just the items, or just the ink.
    /// </summary>
    static void Draw(IPen pen, IReadOnlyList<BoardDrawItem> items, IReadOnlyCollection<Stroke> strokes, bool whiteInkToBlack, IReadOnlyList<BoardLayerData> layers, bool lightBoard)
    {
        if (whiteInkToBlack) lightBoard = true;
        if (layers.Count == 0) { DrawItems(pen, items, whiteInkToBlack, lightBoard); pen.Ink(strokes.Select(s => s.Shape).ToList(), whiteInkToBlack); return; }
        var its = items.ToLookup(i => BoardLayers.Resolve(layers, i.Data.Layer)); var ink = strokes.ToLookup(s => BoardLayers.Resolve(layers, s.Layer), s => s.Shape);
        foreach (var layer in layers)
        {
            if (layer.Hidden) continue;
            DrawItems(pen, its[layer.Id], whiteInkToBlack, lightBoard);
            var shapes = ink[layer.Id].ToList();
            if (shapes.Count > 0) pen.Ink(shapes, whiteInkToBlack);
        }
    }

    static void DrawItems(IPen pen, IEnumerable<BoardDrawItem> items, bool whiteInkToBlack, bool lightBoard)
    {
        foreach (var it in items)
        {
            var d = it.Data; double opacity = 1 - Math.Clamp(d.Fade, 0, 0.9), turn = d.Kind == BoardItemKind.Connector ? 0 : d.Turn;
            if (turn == 0 && opacity == 1) DrawItem(pen, it, whiteInkToBlack, lightBoard);
            else pen.Within(turn, new Point(d.X + Math.Max(24, d.W) / 2, d.Y + Math.Max(24, d.H) / 2), opacity, () => DrawItem(pen, it, whiteInkToBlack, lightBoard));
        }
    }

    static readonly Words Plainly = new(Skin.UiFont, FontWeight.Normal, FontStyle.Normal, null, TextAlignment.Left), Boldly = Plainly with { Weight = FontWeight.SemiBold };

    static void DrawItem(IPen pen, BoardDrawItem it, bool whiteInkToBlack, bool lightBoard)
    {
        {
            var d = it.Data; var look = Words.Of(d);
            var r = new Rect(d.X, d.Y, Math.Max(1, d.W), Math.Max(1, d.H));
            switch (d.Kind)
            {
                case BoardItemKind.Image:
                    if (it.Bitmap is not { } bmp) break;
                    if (d.Crop is not { Length: 4 } k0) { pen.Image(bmp, it.File, r); break; }
                    double fw = r.Width / Math.Max(0.001, 1 - k0[0] - k0[2]), fh = r.Height / Math.Max(0.001, 1 - k0[1] - k0[3]);
                    pen.Image(bmp, it.File, new Rect(r.X - k0[0] * fw, r.Y - k0[1] * fh, fw, fh), r);
                    break;
                case BoardItemKind.Sticky:
                    pen.Rect(r, 6, Skin.Parse(d.Color, Colors.Gold));
                    pen.Text(d.Text, r, d.FontSize, d.TextColor is { } own ? Skin.Parse(own, Ink1C) : Ink1C, 14, look);
                    break;
                case BoardItemKind.Text:
                    var c = d.Color == "auto" ? (lightBoard ? Colors.Black : Colors.White) : Skin.Parse(d.Color, Colors.Black);
                    if (whiteInkToBlack && c == Colors.White) c = Colors.Black;
                    pen.Text(d.Text, r, d.FontSize, c, 6, look);
                    break;
                case BoardItemKind.Shape when d.IsTable: Table(pen, d, r, lightBoard, null); break;
                case BoardItemKind.Shape:
                {
                    var fill = Skin.Parse(d.Color, Colors.Transparent);
                    double lw = Math.Max(0.5, d.LineWidth);
                    var inner = r.Width > lw && r.Height > lw ? r.Inflate(-lw / 2) : r;
                    pen.Shape(BoardItem.ShapeGeometry(d, inner), fill, d.Stroke is { } s ? Skin.Parse(s, Colors.Gray) : null, lw, d.Dash);
                    double inset = d.Shape is BoardShape.Diamond or BoardShape.Ellipse ? 0.15 : 0;
                    var tr = new Rect(r.X + r.Width * inset, r.Y + r.Height * inset * 0.5, Math.Max(1, r.Width * (1 - 2 * inset)), Math.Max(1, r.Height * (1 - inset)));
                    if (BoardForms.Find(d.Form)?.Inside is { } n) tr = new Rect(r.X + r.Width * n.L, r.Y + r.Height * n.T, r.Width * (n.R - n.L), r.Height * (n.B - n.T));
                    pen.Text(d.Text, tr, d.FontSize, d.TextColor is { } own2 ? Skin.Parse(own2, Colors.Gray) : BoardItem.TextOn(fill, lightBoard), 12, look, d.TextTop);
                    break;
                }
                case BoardItemKind.Connector:
                {
                    if (it.Route.Count < 2) break;
                    var line = Skin.Parse(d.Color, Colors.Gray);
                    var (path, heads) = BoardItem.ConnectorGeometryFor(it.Route, d);
                    double lw = Math.Max(0.5, d.LineWidth);
                    pen.Shape(path, null, line, lw, d.Dash);
                    if (d.ArrowEnd || d.ArrowStart) pen.Shape(heads, line, line, lw / 2);
                    if (!string.IsNullOrEmpty(d.Text))
                    {
                        var (mx, my) = ConnectorGeometry.Middle(it.Route.Select(p => (p.X, p.Y)).ToList());
                        pen.Label(d.Text, mx, my, Math.Max(4, d.FontSize), line, lightBoard ? Colors.White : Ink1C);
                    }
                    break;
                }
                case BoardItemKind.Link:
                {
                    var fg = lightBoard ? Ink1C : Colors.White;
                    pen.Rect(r, 14, lightBoard ? Color.FromRgb(0xF7, 0xF7, 0xF9) : Color.FromRgb(0x2C, 0x2C, 0x2E), Color.FromArgb(0x55, 0x8E, 0x8E, 0x93), 1.5);
                    double scale = Math.Max(0.2, d.W / 360), footer = 70 * scale;
                    if (it.Bitmap is { } pic && r.Height > footer)
                    {
                        // Fills the area above the title, anchored at the top.
                        var area = new Rect(r.X, r.Y, r.Width, r.Height - footer);
                        double k = Math.Max(area.Width / Math.Max(1, pic.Size.Width), area.Height / Math.Max(1, pic.Size.Height));
                        pen.Image(pic, it.File, new Rect(area.X + (area.Width - pic.Size.Width * k) / 2, area.Y, pic.Size.Width * k, pic.Size.Height * k), area, 14);
                    }
                    pen.Text(string.IsNullOrWhiteSpace(d.Text) ? d.Url ?? "" : d.Text, new Rect(r.X, r.Bottom - footer, r.Width, footer * 0.62), 17 * scale, fg, 14 * scale, Boldly);
                    pen.Text(FileCard.Line(d.Url), new Rect(r.X, r.Bottom - footer * 0.52, r.Width, footer * 0.48), 13 * scale, fg, 14 * scale, Plainly);
                    break;
                }
            }
        }
    }

    // ───────── tables ─────────

    public static double CellPad(double font) => Math.Max(3, font * 0.4);
    public static Color CellColor(BoardItemData d, bool lightBoard) => d.TextColor is { } own ? Skin.Parse(own, Colors.Gray) : BoardItem.TextOn(Skin.Parse(d.Color, Colors.Transparent), lightBoard);
    /// <summary>How high a text is at a width.</summary>
    public static double TextHeight(string text, double width, double size, Words look) { using var t = new TextLayout(text.Length == 0 ? " " : text, new Typeface(look.Font, look.Style, look.Weight), Math.Max(1, size), null, look.Align, TextWrapping.Wrap, maxWidth: Math.Max(1, width), lineHeight: LineHeight(size)); return t.Height; }

    /// <summary>A table on screen, without the cell that is being typed in.</summary>
    public static void PaintTable(DrawingContext dc, BoardItemData d, Rect r, bool lightBoard, (int, int)? typing) => Table(new ContextPen(dc, 1), d, r, lightBoard, typing);

    static void Table(IPen pen, BoardItemData d, Rect r, bool lightBoard, (int Row, int Col)? typing)
    {
        double lw = Math.Max(0.5, d.LineWidth); var box = r.Width > lw && r.Height > lw ? r.Inflate(-lw / 2) : r; var (x, y) = BoardTable.Lines(d, r.Width, r.Height); var cells = BoardTable.Cells(d);
        var fill = Skin.Parse(d.Color, Colors.Transparent); if (fill.A > 0) pen.Rect(box, 0, fill);
        Color? line = d.Stroke is { } s ? Skin.Parse(s, Colors.Gray) : null; var tint = line ?? Colors.Gray;
        if (d.HeadRow) pen.Rect(new Rect(box.X, box.Y, box.Width, Math.Max(1, y[1] - lw / 2)), 0, Color.FromArgb(0x2E, tint.R, tint.G, tint.B));
        if (line is not null)
        {
            var g = new List<(Point[], bool)> { (new[] { box.TopLeft, box.TopRight, box.BottomRight, box.BottomLeft }, true) };
            foreach (var v in x[1..^1]) g.Add((new[] { new Point(r.X + v, box.Y), new Point(r.X + v, box.Bottom) }, false));
            foreach (var v in y[1..^1]) g.Add((new[] { new Point(box.X, r.Y + v), new Point(box.Right, r.Y + v) }, false));
            pen.Shape(BoardItem.Lines(g), null, line, lw, d.Dash);
        }
        var ink = CellColor(d, lightBoard); double pad = CellPad(d.FontSize);
        for (int i = 0; i < cells.Length; i++) for (int c = 0; c < cells[i].Length; c++)
            if (cells[i][c].Length > 0 && typing != (i, c)) pen.Text(cells[i][c], new Rect(r.X + x[c], r.Y + y[i], x[c + 1] - x[c], y[i + 1] - y[i]), d.FontSize, ink, pad, Words.Of(d, i));
    }

    static TextLayout? Lay(string text, Rect r, double size, IBrush fg, double pad, Words look)
    {
        if (string.IsNullOrEmpty(text) || r.Width <= pad * 2) return null;
        size = Math.Max(1, size);
        double line = LineHeight(size);
        return new TextLayout(text, look == Plainly ? Face : new Typeface(look.Font, look.Style, look.Weight), size, fg, look.Align, TextWrapping.Wrap, TextTrimming.CharacterEllipsis, look.Lines,
            maxWidth: r.Width - pad * 2, maxHeight: Math.Max(line + 0.5, r.Height - pad * 2 + 0.5), lineHeight: line);
    }
    static double TextTop(TextLayout t, Rect r, double pad, bool top) => top ? r.Y + pad : r.Y + Math.Max(pad, (r.Height - t.Height) / 2);

    // ───────── onto a DrawingContext ─────────

    sealed class ContextPen(DrawingContext dc, double detail) : IPen
    {
        static SolidColorBrush B(Color c) => new(c);
        public void Rect(Rect r, double round, Color fill, Color? line, double width) => dc.DrawRectangle(B(fill), line is { } l ? new Pen(B(l), width) : null, r, round, round);
        public void Within(double turn, Point about, double opacity, Action draw)
        {
            using (dc.PushTransform(turn == 0 ? Matrix.Identity : Matrix.CreateTranslation(-about.X, -about.Y) * Matrix.CreateRotation(turn * Math.PI / 180) * Matrix.CreateTranslation(about.X, about.Y))) using (dc.PushOpacity(opacity)) draw();
        }
        public void Shape(Geometry g, Color? fill, Color? line, double width, string? dash) => dc.DrawGeometry(fill is { } f ? B(f) : null, line is { } l ? new Pen(B(l), width, BoardItem.DashOf(dash) is { } k ? new DashStyle(k, 0) : null, PenLineCap.Round, PenLineJoin.Round) : null, g);
        public void Image(Bitmap b, byte[]? file, Rect to, Rect? clip, double round)
        {
            using var c = clip is { } k ? dc.PushClip(new RoundedRect(k, round, round, 0, 0)) : default(DrawingContext.PushedState?);
            using (dc.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality })) dc.DrawImage(b, to);
        }
        public void Text(string text, Rect r, double size, Color c, double pad, Words look, bool top)
        {
            using var t = Lay(text, r, size, B(c), pad, look);
            t?.Draw(dc, new Point(r.X + pad, TextTop(t, r, pad, top)));
        }
        public void Label(string text, double x, double y, double size, Color c, Color back)
        {
            using var t = new TextLayout(text, Bold, size, B(c));
            dc.DrawRectangle(B(back), null, new Rect(x - t.Width / 2 - 6, y - t.Height / 2 - 1, t.Width + 12, t.Height + 2), 6, 6);
            t.Draw(dc, new Point(x - t.Width / 2, y - t.Height / 2));
        }
        public void Ink(IReadOnlyList<InkShape> shapes, bool whiteToBlack) => dc.Custom(new InkOp(shapes, detail, whiteToBlack));
    }

    sealed class InkOp(IReadOnlyList<InkShape> shapes, double detail, bool whiteToBlack) : ICustomDrawOperation
    {
        readonly Rect _bounds = shapes.Select(s => s.Bounds).Around();
        public Rect Bounds => _bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }
        public void Render(ImmediateDrawingContext dc)
        {
            if (dc.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } f) return;
            using var lease = f.Lease();
            lease.SkCanvas.Save();
            lease.SkCanvas.Scale((float)(1 / detail));
            InkDraw.All(lease.SkCanvas, shapes, detail, 0, 0, whiteToBlack);
            lease.SkCanvas.Restore();
        }
    }

    /// <summary>Part of a board as a control, which is what Avalonia turns into pictures and PDF pages.</summary>
    sealed class Sheet : Control
    {
        readonly Action<DrawingContext> _draw;
        public Sheet(double w, double h, Action<DrawingContext> draw) { _draw = draw; Width = w; Height = h; Measure(new Size(w, h)); Arrange(new Rect(0, 0, w, h)); }
        public override void Render(DrawingContext dc) => _draw(dc);
    }

    static RenderTargetBitmap Paint(int w, int h, Action<DrawingContext> draw)
    {
        var rtb = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
        rtb.Render(new Sheet(w, h, draw));
        return rtb;
    }

    /// <summary>
    /// Renders the world rectangle <paramref name="area"/> at <paramref name="scale"/> (capped so the picture stays
    /// under 8000 px a side) onto <paramref name="background"/>. Null when the area is empty. UI thread.
    /// </summary>
    public static BitmapSource? Render(Rect area, double scale, Color background, IReadOnlyList<BoardDrawItem> items, IReadOnlyCollection<Stroke> strokes, bool whiteInkToBlack, IReadOnlyList<BoardLayerData> layers, bool? lightBoard = null)
    {
        if (area.IsEmpty || area.Width < 1 || area.Height < 1 || double.IsInfinity(area.Width)) return null;
        scale = Math.Min(scale, Math.Min(8000 / area.Width, 8000 / area.Height));
        int pw = Math.Max(1, (int)Math.Ceiling(area.Width * scale)), ph = Math.Max(1, (int)Math.Ceiling(area.Height * scale));
        return Paint(pw, ph, dc =>
        {
            if (background.A > 0) dc.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, pw, ph));
            using (dc.PushTransform(new Matrix(scale, 0, 0, scale, -area.X * scale, -area.Y * scale)))
                Draw(new ContextPen(dc, scale), Near(items, area), strokes.Where(s => Meets(s.GetBounds(), area)).ToList(), whiteInkToBlack, layers, lightBoard ?? IsLight(background));
        });
    }

    static bool Meets(Rect a, Rect b) => a.X <= b.Right && a.Right >= b.X && a.Y <= b.Bottom && a.Bottom >= b.Y;
    static Rect Around(BoardItemData d) { var r = BoardTurn.Around(new BoardRect(d.X, d.Y, Math.Max(1, d.W), Math.Max(1, d.H)), d.Turn); return new Rect(r.X, r.Y, r.W, r.H); }
    static List<BoardDrawItem> Near(IReadOnlyList<BoardDrawItem> items, Rect area) => items.Where(i => Meets(Around(i.Data).Inflate(i.Data.Kind == BoardItemKind.Connector ? 200 : 2), area)).ToList();

    /// <summary>
    /// A small picture of <paramref name="area"/> fitted into w × h, made mostly off the UI thread: the items are drawn
    /// here and now, and what's returned draws the ink between them and makes the picture, on any thread.
    /// </summary>
    public static Func<SKImage?> Small(Rect area, int w, int h, double margin, Color background, IReadOnlyList<BoardDrawItem> items, IReadOnlyCollection<Stroke> strokes, IReadOnlyList<BoardLayerData> layers, bool lightBoard)
    {
        if (area.IsEmpty) area = new Rect(0, 0, 1, 1);
        var vp = BoardViewport.Fit(area.X, area.Y, Math.Max(1, area.Width), Math.Max(1, area.Height), w, h, margin, 2);
        // (Fit never zooms out past 2 %; a huge board has to fit all the same.)
        double k = Math.Min(vp.Scale, Math.Min((w - 2 * margin) / Math.Max(1, area.Width), (h - 2 * margin) / Math.Max(1, area.Height)));
        double ox = (w - area.Width * k) / 2 - area.X * k, oy = (h - area.Height * k) / 2 - area.Y * k;
        var parts = new List<(byte[]? Items, List<InkShape> Ink)>(); var order = SKColorType.Bgra8888;
        var its = items.ToLookup(i => BoardLayers.Resolve(layers, i.Data.Layer)); var ink = strokes.ToLookup(s => BoardLayers.Resolve(layers, s.Layer), s => s.Shape);
        foreach (var l in layers)
        {
            if (l.Hidden) continue;
            byte[]? px = null;
            if (its.Contains(l.Id))
            {
                using var b = Paint(w, h, dc => { using (dc.PushTransform(new Matrix(k, 0, 0, k, ox, oy))) DrawItems(new ContextPen(dc, k), its[l.Id], false, lightBoard); });
                if (b.Format == Avalonia.Platform.PixelFormats.Rgba8888) order = SKColorType.Rgba8888;
                px = new byte[w * h * 4];
                unsafe { fixed (byte* p = px) b.CopyPixels(new PixelRect(0, 0, w, h), (nint)p, px.Length, w * 4); }
            }
            parts.Add((px, ink[l.Id].ToList()));
        }
        return () =>
        {
            using var s = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
            if (s is null) return null;
            s.Canvas.Clear(new SKColor(background.R, background.G, background.B, background.A));
            foreach (var (px, shapes) in parts)
            {
                if (px is not null) { using var img = SKImage.FromPixelCopy(new SKImageInfo(w, h, order, SKAlphaType.Premul), px); s.Canvas.DrawImage(img, 0, 0); }
                InkDraw.All(s.Canvas, shapes, k, ox, oy);
            }
            return s.Snapshot();
        };
    }

    /// <summary>A gallery thumbnail (480 × 300) of the whole board, or of an empty board (see <see cref="Small"/>).</summary>
    public static Func<byte[]?> Thumbnail(Rect content, Color background, IReadOnlyList<BoardDrawItem> items, IReadOnlyCollection<Stroke> strokes, IReadOnlyList<BoardLayerData> layers)
    {
        var make = Small(content, 480, 300, 18, background, items, strokes, layers, IsLight(background));
        return () => { using var img = make(); using var d = img?.Encode(SKEncodedImageFormat.Png, 90); return d?.ToArray(); };
    }

    // ───────── PDF ─────────

    /// <summary>
    /// The board as a PDF: lines and text stay sharp at any size and text can be selected. A page for each tile of the
    /// plan, on white with dark ink. UI thread (the pages are drawn by Avalonia).
    /// </summary>
    public static async Task<byte[]> Pdf(ExportPaging.Plan plan, string title, IReadOnlyList<BoardDrawItem> items, IReadOnlyCollection<Stroke> strokes, IReadOnlyList<BoardLayerData> layers)
    {
        using var ms = new MemoryStream();
        using (var doc = SKDocument.CreatePdf(ms, new SKDocumentPdfMetadata { Title = title, Creator = "Arctolite Whiteboard", EncodingQuality = 92, RasterDpi = 72 /* a page's own measure: Avalonia sets the scale itself and would undo another */ }))
        {
            const double m = ExportPaging.MarginPt;
            foreach (var t in plan.Tiles)
            {
                double k = Math.Min((plan.PageW - 2 * m) / t.W, (plan.PageH - 2 * m) / t.H), w = t.W * k, h = t.H * k, x = (plan.PageW - w) / 2, y = (plan.PageH - h) / 2;
                var area = new Rect(t.X, t.Y, t.W, t.H);
                var near = Near(items, area); var ink = strokes.Where(s => Meets(s.GetBounds(), area)).ToList();
                var page = new Sheet(plan.PageW, plan.PageH, dc =>
                {
                    using (dc.PushClip(new Rect(x, y, w, h))) using (dc.PushTransform(new Matrix(k, 0, 0, k, x - t.X * k, y - t.Y * k)))
                        Draw(new ContextPen(dc, Math.Max(k, 1)), near, ink, true, layers, true);
                });
                var canvas = doc.BeginPage((float)plan.PageW, (float)plan.PageH);
                await DrawingContextHelper.RenderAsync(canvas, page, new Rect(0, 0, plan.PageW, plan.PageH), new Vector(96, 96));
                doc.EndPage();
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
            doc.Close();
        }
        return ms.ToArray();
    }

    // ───────── SVG ─────────

    /// <summary>The board as an SVG drawing: ink and shapes as paths, text as text, pictures inside the file.</summary>
    public static byte[] Svg(Rect area, Color? background, string title, IReadOnlyList<BoardDrawItem> items, IReadOnlyCollection<Stroke> strokes, IReadOnlyList<BoardLayerData> layers, bool lightBoard)
    {
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Indent = true, IndentChars = " ", Encoding = new UTF8Encoding(false) }))
        {
            w.WriteStartElement("svg", "http://www.w3.org/2000/svg");
            w.WriteAttributeString("width", N(area.Width)); w.WriteAttributeString("height", N(area.Height));
            w.WriteAttributeString("viewBox", $"{N(area.X)} {N(area.Y)} {N(area.Width)} {N(area.Height)}");
            w.WriteElementString("title", title);
            var pen = new SvgPen(w);
            if (background is { } b) pen.Rect(area, 0, b, null, 0);
            Draw(pen, Near(items, area), strokes.Where(s => Meets(s.GetBounds(), area)).ToList(), false, layers, lightBoard);
            w.WriteEndElement();
        }
        return ms.ToArray();
    }

    static string N(double v) => Math.Round(v, 3).ToString("0.###", CultureInfo.InvariantCulture);

    sealed class SvgPen(XmlWriter w) : IPen
    {
        int _clips;
        void A(string name, string value) => w.WriteAttributeString(name, value);
        void Paint(string what, Color? c)
        {
            if (c is not { } k) { A(what, "none"); return; }
            A(what, $"#{k.R:X2}{k.G:X2}{k.B:X2}");
            if (k.A < 255) A(what + "-opacity", N(k.A / 255.0));
        }
        void Line(Color? c, double width) { if (c is null) return; Paint("stroke", c); A("stroke-width", N(width)); A("stroke-linejoin", "round"); A("stroke-linecap", "round"); }

        public void Rect(Rect r, double round, Color fill, Color? line, double width)
        {
            w.WriteStartElement("rect"); A("x", N(r.X)); A("y", N(r.Y)); A("width", N(r.Width)); A("height", N(r.Height));
            if (round > 0) A("rx", N(round));
            Paint("fill", fill); Line(line, width); w.WriteEndElement();
        }
        public void Within(double turn, Point about, double opacity, Action draw)
        {
            w.WriteStartElement("g"); if (turn != 0) A("transform", $"rotate({N(turn)} {N(about.X)} {N(about.Y)})"); if (opacity < 1) A("opacity", N(opacity));
            draw(); w.WriteEndElement();
        }
        public void Shape(Geometry g, Color? fill, Color? line, double width, string? dash)
        {
            var d = g switch
            {
                RectangleGeometry r => Rounded(r.Rect, r.RadiusX),
                EllipseGeometry e when e.Rect is var q => $"M{N(q.X)},{N(q.Y + q.Height / 2)} a{N(q.Width / 2)},{N(q.Height / 2)} 0 1 0 {N(q.Width)},0 a{N(q.Width / 2)},{N(q.Height / 2)} 0 1 0 {N(-q.Width)},0 Z",
                _ => BoardItem.SvgOf(g),
            };
            w.WriteStartElement("path"); A("d", d); Paint("fill", fill); Line(line, width);
            if (line is not null && BoardItem.DashOf(dash) is { } k) A("stroke-dasharray", string.Join(" ", k.Select(v => N(v * width))));
            w.WriteEndElement();
        }
        static string Rounded(Rect r, double c) => c <= 0 ? $"M{N(r.X)},{N(r.Y)} H{N(r.Right)} V{N(r.Bottom)} H{N(r.X)} Z"
            : $"M{N(r.X + c)},{N(r.Y)} H{N(r.Right - c)} A{N(c)},{N(c)} 0 0 1 {N(r.Right)},{N(r.Y + c)} V{N(r.Bottom - c)} A{N(c)},{N(c)} 0 0 1 {N(r.Right - c)},{N(r.Bottom)} H{N(r.X + c)} A{N(c)},{N(c)} 0 0 1 {N(r.X)},{N(r.Bottom - c)} V{N(r.Y + c)} A{N(c)},{N(c)} 0 0 1 {N(r.X + c)},{N(r.Y)} Z";
        public void Image(Bitmap b, byte[]? file, Rect to, Rect? clip, double round)
        {
            // The picture's own file when every reader knows its kind, else a PNG of it.
            var kind = file is [0x89, 0x50, ..] ? "png" : file is [0xFF, 0xD8, ..] ? "jpeg" : file is [0x47, 0x49, 0x46, ..] ? "gif" : null;
            if (kind is null) { file = BoardStore.EncodePng(b); kind = "png"; }
            if (clip is { } k)
            {
                w.WriteStartElement("clipPath"); A("id", "c" + ++_clips);
                w.WriteStartElement("rect"); A("x", N(k.X)); A("y", N(k.Y)); A("width", N(k.Width)); A("height", N(k.Height)); A("rx", N(round)); w.WriteEndElement(); w.WriteEndElement();
            }
            w.WriteStartElement("image"); A("x", N(to.X)); A("y", N(to.Y)); A("width", N(to.Width)); A("height", N(to.Height)); A("preserveAspectRatio", "none");
            if (clip is not null) A("clip-path", $"url(#c{_clips})");
            w.WriteAttributeString("href", $"data:image/{kind};base64," + Convert.ToBase64String(file!)); w.WriteEndElement();
        }
        void Lines(TextLayout t, string text, double x, double y, double size, Color c, Words look)
        {
            w.WriteStartElement("text"); A("font-family", look.Font.Equals(Skin.UiFont) ? "-apple-system, 'Segoe UI', system-ui, sans-serif" : $"'{look.Font.Name}', sans-serif"); A("font-size", N(size)); if (look.Weight != FontWeight.Normal) A("font-weight", ((int)look.Weight).ToString(CultureInfo.InvariantCulture)); Paint("fill", c);
            if (look.Style == FontStyle.Italic) A("font-style", "italic");
            if (look.Lines is { } under) A("text-decoration", string.Join(" ", under.Select(u => u.Location == TextDecorationLocation.Underline ? "underline" : "line-through")));
            w.WriteAttributeString("xml", "space", null, "preserve");
            foreach (var l in t.TextLines)
            {
                // Its text as laid out (an ellipsis where it was cut off).
                var sb = new StringBuilder();
                foreach (var run in l.TextRuns) if (run is not TextEndOfLine) sb.Append(run.Text.Span);
                var s = sb.ToString().TrimEnd('\r', '\n');
                if (s.Length > 0) { w.WriteStartElement("tspan"); A("x", N(x + l.Start)); A("y", N(y + l.Baseline)); w.WriteString(new string(s.Where(XmlConvert.IsXmlChar).ToArray())); w.WriteEndElement(); }
                y += l.Height;
            }
            w.WriteEndElement();
        }
        public void Text(string text, Rect r, double size, Color c, double pad, Words look, bool top)
        {
            using var t = Lay(text, r, size, Brushes.Black, pad, look);
            if (t is not null) Lines(t, text, r.X + pad, TextTop(t, r, pad, top), Math.Max(1, size), c, look);
        }
        public void Label(string text, double x, double y, double size, Color c, Color back)
        {
            using var t = new TextLayout(text, Bold, size, Brushes.Black);
            Rect(new Rect(x - t.Width / 2 - 6, y - t.Height / 2 - 1, t.Width + 12, t.Height + 2), 6, back, null, 0);
            Lines(t, text, x - t.Width / 2, y - t.Height / 2, size, c, Boldly);
        }
        public void Ink(IReadOnlyList<InkShape> shapes, bool whiteToBlack)
        {
            // Highlighters below the pens, each colour see-through as one, like on screen.
            foreach (var g in shapes.Where(s => s.Look.IsHighlighter).GroupBy(s => Color.FromRgb(s.Look.Color.R, s.Look.Color.G, s.Look.Color.B)))
            {
                w.WriteStartElement("g"); A("opacity", N(InkDraw.HighlighterAlpha / 255.0));
                foreach (var s in g) Path(s, g.Key);
                w.WriteEndElement();
            }
            foreach (var s in shapes) if (!s.Look.IsHighlighter) Path(s, s.Look.Color);
        }
        void Path(InkShape s, Color c)
        {
            if (s.Points.Length == 0) return;
            var (d, line, squash) = s.Svg();
            w.WriteStartElement("path"); A("d", d);
            A("transform", $"translate({N(s.Points[0].X)} {N(s.Points[0].Y)})" + (Math.Abs(squash - 1) > 1e-4 ? $" scale(1 {N(squash)})" : ""));
            Paint("fill", line ? null : c); if (line) Line(c, s.Look.Width);
            w.WriteEndElement();
        }
    }
}
