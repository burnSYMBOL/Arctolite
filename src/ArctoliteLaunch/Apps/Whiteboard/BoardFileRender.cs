using System.IO;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Apps.Whiteboard;
using Arctolite.Core.Install;

namespace Arctolite.UI.Apps.Whiteboard;

/// <summary>
/// Draws a board file without opening it in Whiteboard ("Export my data"): the whole board as a PNG and a PDF, on
/// white with dark ink like Whiteboard's own PDF export. Uses <see cref="BoardRenderer"/> on plain item data, so it
/// runs on any STA thread (it creates no WPF elements and touches no shared Theme brush; Theme must already be set up
/// on the UI thread).
/// </summary>
public static class BoardFileRender
{
    /// <summary>The picture's longer side at most this many pixels (a huge board stays a sensible file).</summary>
    const int MaxPngSide = 4096;
    /// <summary>A board wider or taller than this (world units) also gets pages large enough to read when printed.</summary>
    const double BigBoard = 2400;

    /// <summary>The board drawn, or null when it has nothing on it. Call on an STA thread.</summary>
    public static BoardPictures? Render(string path, CancellationToken ct)
    {
        var board = BoardStore.Load(path);
        var doc = board.Doc;
        var strokes = board.Strokes;
        var items = new List<BoardDrawItem>();
        var byId = new Dictionary<string, BoardItemData>();
        foreach (var d in doc.Items)
        {
            BitmapSource? bmp = null;
            if (d.Kind is BoardItemKind.Image or BoardItemKind.Link && d.Image is { } name && board.Images.TryGetValue(name, out var bytes))
                bmp = BoardStore.Decode(bytes, 0);
            if (d.Kind != BoardItemKind.Connector) byId[d.Id] = d;
            items.Add(new BoardDrawItem(d, bmp, Array.Empty<Point>()));
        }
        // Connectors are routed between the items they join, as the board does when it's opened.
        for (int i = 0; i < items.Count; i++)
        {
            var d = items[i].Data;
            if (d.Kind != BoardItemKind.Connector) continue;
            if (d.From is null || d.To is null || !byId.TryGetValue(d.From, out var a) || !byId.TryGetValue(d.To, out var b)) continue;
            var pts = ConnectorGeometry.Route(Bounds(a), Outline(a), Bounds(b), Outline(b), d.Route);
            items[i] = items[i] with { Route = pts.Select(p => new Point(p.X, p.Y)).ToList() };
        }
        ct.ThrowIfCancellationRequested();

        var area = strokes.Count > 0 ? strokes.GetBounds() : Rect.Empty;
        foreach (var it in items)
        {
            if (it.Data.Kind == BoardItemKind.Connector)
            {
                foreach (var p in it.Route) area.Union(p);
            }
            else area.Union(new Rect(it.Data.X, it.Data.Y, Math.Max(24, it.Data.W), Math.Max(24, it.Data.H)));
        }
        if (area.IsEmpty || area.Width < 1 || area.Height < 1) return null;
        area.Inflate(40, 40);

        double scale = Math.Min(2, MaxPngSide / Math.Max(area.Width, area.Height));
        var picture = BoardRenderer.Render(area, scale, Colors.White, items, strokes, true, doc.Layers, true);
        if (picture is null) return null;
        var png = EncodeRgbPng(picture);
        ct.ThrowIfCancellationRequested();

        // The PDF: the whole board on one page, then (a big board) the same split into pages you can read on paper.
        var pages = new List<PdfPageImage>();
        void AddPages(ExportPaging.Plan plan)
        {
            double printableW = (plan.PageW - 2 * ExportPaging.MarginPt) / 72 * 150; // about 150 dpi
            foreach (var t in plan.Tiles)
            {
                ct.ThrowIfCancellationRequested();
                var bmp = BoardRenderer.Render(new Rect(t.X, t.Y, t.W, t.H), printableW / Math.Max(1, t.W), Colors.White, items, strokes, true, doc.Layers, true);
                if (bmp is not null) pages.Add(new PdfPageImage(EncodeRgbPng(bmp), bmp.PixelWidth, bmp.PixelHeight, plan.PageW, plan.PageH));
            }
        }
        var whole = new BoardRect(area.X, area.Y, area.Width, area.Height);
        AddPages(ExportPaging.Make(whole, 1));
        double longest = Math.Max(area.Width, area.Height);
        if (longest > BigBoard) AddPages(ExportPaging.Make(whole, longest > BigBoard * 2.5 ? 3 : 2));
        if (pages.Count == 0) return null;
        return new BoardPictures(png, BoardPdf.Build(pages));
    }

    static BoardRect Bounds(BoardItemData d) => new(d.X, d.Y, Math.Max(24, d.W), Math.Max(24, d.H));

    static BoardShape Outline(BoardItemData d) => d.Kind == BoardItemKind.Shape ? d.Shape : d.Kind == BoardItemKind.Sticky ? BoardShape.Rounded : BoardShape.Rectangle;

    /// <summary>A PNG without an alpha channel (the board is on white; smaller files, and what PDF pages want).</summary>
    static byte[] EncodeRgbPng(BitmapSource bmp)
    {
        var rgb = new FormatConvertedBitmap(bmp, PixelFormats.Bgr24, null, 0);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rgb));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}
