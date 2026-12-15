using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace Arctolite.Core.Apps.Whiteboard;

/// <summary>Which pages of a PDF to put on a board: "all", "3", "1-4, 7, 10-12" (1-based, as people count them).</summary>
public static class PageRange
{
    /// <summary>The chosen pages (0-based, in order, no repeats); null when the text doesn't make sense.</summary>
    public static List<int>? Parse(string? text, int count)
    {
        if (count <= 0) return null;
        var t = (text ?? "").Trim();
        if (t.Length == 0 || t.Equals("all", StringComparison.OrdinalIgnoreCase)) return Enumerable.Range(0, count).ToList();
        var result = new List<int>();
        var seen = new HashSet<int>();
        foreach (var part in t.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = part.Split(new[] { '-', '–' }, StringSplitOptions.TrimEntries);
            if (bits.Length == 1 && int.TryParse(bits[0], out var one))
            {
                if (one < 1 || one > count) return null;
                if (seen.Add(one - 1)) result.Add(one - 1);
            }
            else if (bits.Length == 2 && int.TryParse(bits[0], out var a) && (int.TryParse(bits[1], out var b) || (bits[1].Length == 0 && (b = count) > 0)))
            {
                if (a < 1 || b < a || a > count) return null;
                b = Math.Min(b, count);
                for (int i = a; i <= b; i++) if (seen.Add(i - 1)) result.Add(i - 1);
            }
            else return null;
        }
        return result.Count == 0 ? null : result;
    }

    /// <summary>What the page box suggests: every page of a short document, else the first ten.</summary>
    public static string Suggest(int count) => count <= 12 ? "all" : "1-10";
}

/// <summary>
/// How an export is laid out on paper: one page holding the whole area, or the area split into a grid of pages
/// (so a big board prints large enough to read). Pages are A4, turned to suit the area.
/// </summary>
public static class ExportPaging
{
    /// <summary>A4 in PDF points (1/72 in).</summary>
    public const double A4Short = 595.276, A4Long = 841.89;
    public const double MarginPt = 28;

    public sealed record Plan(bool Landscape, double PageW, double PageH, IReadOnlyList<BoardRect> Tiles, int Columns, int Rows);

    /// <summary>
    /// Splits <paramref name="area"/> into <paramref name="columns"/> pages across (1 = one page for everything) and as
    /// many rows as it takes, each tile the shape of the page's printable area.
    /// </summary>
    public static Plan Make(BoardRect area, int columns)
    {
        columns = Math.Clamp(columns, 1, 12);
        if (area.IsEmpty || area.W <= 0 || area.H <= 0) return new Plan(true, A4Long, A4Short, Array.Empty<BoardRect>(), 0, 0);
        if (columns == 1)
        {
            bool land = area.W >= area.H;
            return new Plan(land, land ? A4Long : A4Short, land ? A4Short : A4Long, new[] { area }, 1, 1);
        }
        // Pick the orientation whose tiles fit the area with the fewest wasted rows.
        Plan Try(bool land)
        {
            double pw = land ? A4Long : A4Short, ph = land ? A4Short : A4Long;
            double tileW = area.W / columns, tileH = tileW * (ph - 2 * MarginPt) / (pw - 2 * MarginPt);
            int rows = Math.Max(1, (int)Math.Ceiling(area.H / tileH - 1e-9));
            var tiles = new List<BoardRect>();
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                    tiles.Add(new BoardRect(area.X + c * tileW, area.Y + r * tileH, tileW, tileH));
            return new Plan(land, pw, ph, tiles, columns, rows);
        }
        var l = Try(true);
        var p = Try(false);
        double waste(Plan x) => x.Rows * x.Tiles[0].H - area.H;
        return waste(l) <= waste(p) ? l : p;
    }
}

/// <summary>A page for <see cref="BoardPdf"/>: a picture (PNG) and the page size in points.</summary>
public sealed record PdfPageImage(byte[] Png, int PixelWidth, int PixelHeight, double PageWidth, double PageHeight);

/// <summary>Writes pictures as a PDF, one per page, each fitted inside the margins and centred (PdfPig's writer).</summary>
public static class BoardPdf
{
    public static byte[] Build(IReadOnlyList<PdfPageImage> pages, double margin = ExportPaging.MarginPt)
    {
        if (pages.Count == 0) throw new ArgumentException("No pages", nameof(pages));
        var builder = new PdfDocumentBuilder();
        foreach (var p in pages)
        {
            var page = builder.AddPage(p.PageWidth, p.PageHeight);
            double aw = Math.Max(1, p.PageWidth - 2 * margin), ah = Math.Max(1, p.PageHeight - 2 * margin);
            double s = Math.Min(aw / Math.Max(1, p.PixelWidth), ah / Math.Max(1, p.PixelHeight));
            double w = p.PixelWidth * s, h = p.PixelHeight * s;
            double x = (p.PageWidth - w) / 2, y = (p.PageHeight - h) / 2;
            page.AddPng(p.Png, new PdfRectangle(x, y, x + w, y + h));
        }
        return builder.Build();
    }
}
