namespace Arctolite.Core.Apps.Bible;

// NO UI here: compiled into the tests.

/// <summary>
/// The Bible reader's column view (like Reader's ePub columns): how many columns fit, and how a chapter's verses
/// flow into them. The chapter is laid out in screen-high blocks of side-by-side columns, read down the first column,
/// then the next, then on to the block below; the last block is balanced so its columns end level.
/// </summary>
public static class BibleColumns
{
    /// <summary>The space between columns.</summary>
    public const double Gap = 44;

    /// <summary>The narrowest a column may be for comfortable reading at a text size (twice that for side by side translations).</summary>
    public static double MinColumnWidth(double fontSize, bool parallel) => Math.Max(260, fontSize * 14) * (parallel ? 2 : 1);

    /// <summary>
    /// The columns to use: <paramref name="setting"/> 0 is Auto (two in a landscape window wide enough, three in a very
    /// wide one), 1 – 3 asks for that many (fewer when they wouldn't fit).
    /// </summary>
    public static int Count(int setting, double width, double height, double fontSize, bool parallel)
    {
        if (setting == 1 || width <= 0) return 1;
        double min = MinColumnWidth(fontSize, parallel);
        int fit = Math.Max(1, (int)Math.Floor((width + Gap) / (min + Gap)));
        if (setting is 2 or 3) return Math.Min(setting, fit);
        bool landscape = width > height * 1.15;
        if (!landscape) return 1;
        int auto = width >= 3 * (min + Gap) * 2.2 ? 3 : 2;
        return Math.Clamp(Math.Min(auto, fit), 1, 3);
    }

    /// <summary>
    /// Splits units (verses, or rows of verses side by side) of the given heights into blocks of
    /// <paramref name="columns"/> columns at most <paramref name="pageHeight"/> high (a unit taller than that gets a
    /// column of its own). Returns blocks → columns → unit indexes, in reading order; the last block is balanced.
    /// </summary>
    public static List<List<List<int>>> Split(IReadOnlyList<double> heights, int columns, double pageHeight)
    {
        var blocks = new List<List<List<int>>>();
        int n = heights.Count;
        columns = Math.Max(1, columns);
        pageHeight = Math.Max(1, pageHeight);
        int i = 0;
        while (i < n)
        {
            if (Balanced(heights, i, columns, pageHeight) is { } last) { blocks.Add(last); break; }
            var block = new List<List<int>>();
            for (int c = 0; c < columns && i < n; c++)
            {
                var col = new List<int>();
                double acc = 0;
                while (i < n && (col.Count == 0 || acc + heights[i] <= pageHeight)) { col.Add(i); acc += heights[i]; i++; }
                block.Add(col);
            }
            blocks.Add(block);
        }
        return blocks;
    }

    /// <summary>The units from <paramref name="start"/> on as one block with columns of nearly equal height, or null when they don't fit in one.</summary>
    static List<List<int>>? Balanced(IReadOnlyList<double> h, int start, int columns, double pageHeight)
    {
        double total = 0, tallest = 0;
        for (int k = start; k < h.Count; k++) { total += h[k]; tallest = Math.Max(tallest, h[k]); }
        double limit = Math.Max(pageHeight, tallest);
        if (Needed(h, start, limit) > columns) return null;
        double lo = Math.Max(tallest, total / columns), hi = limit;
        for (int k = 0; k < 40 && hi - lo > 0.5; k++)
        {
            double mid = (lo + hi) / 2;
            if (Needed(h, start, mid) <= columns) hi = mid; else lo = mid;
        }
        var block = new List<List<int>>();
        var col = new List<int>();
        double acc = 0;
        for (int k = start; k < h.Count; k++)
        {
            if (col.Count > 0 && acc + h[k] > hi + 1e-9) { block.Add(col); col = new List<int>(); acc = 0; }
            col.Add(k);
            acc += h[k];
        }
        if (col.Count > 0) block.Add(col);
        return block;
    }

    /// <summary>How many columns the units need at a column height (filling each in turn).</summary>
    static int Needed(IReadOnlyList<double> h, int start, double height)
    {
        int cols = 0;
        double acc = 0;
        bool open = false;
        for (int k = start; k < h.Count; k++)
        {
            if (!open || acc + h[k] > height + 1e-9) { cols++; acc = 0; open = true; }
            acc += h[k];
        }
        return cols;
    }

    /// <summary>
    /// Shares a paragraph's measured height among its verses by their length (they flow together, so a verse's own
    /// height isn't known): used to place verses into columns.
    /// </summary>
    public static double[] ShareHeight(double paragraphHeight, IReadOnlyList<int> lengths)
    {
        var r = new double[lengths.Count];
        double sum = lengths.Sum(l => Math.Max(1, l));
        for (int k = 0; k < r.Length; k++) r[k] = paragraphHeight * Math.Max(1, lengths[k]) / sum;
        return r;
    }
}
