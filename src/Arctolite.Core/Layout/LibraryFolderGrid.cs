namespace Arctolite.Core.Layout;

/// <summary>
/// The App Library's folder cards fill exactly one page (3.9): no scrolling past the folders. The cards are sized to
/// the page, choosing the columns that make them biggest (as square as the page allows), and each card shows as many
/// app icons as fit in it.
/// </summary>
public static class LibraryFolderGrid
{
    /// <summary>Card layout for <paramref name="count"/> folders in a <paramref name="width"/> × <paramref name="height"/> area.</summary>
    /// <param name="gap">Space between cards.</param>
    /// <param name="labelH">Room under each card for its name.</param>
    /// <param name="maxAspect">The widest a card may be relative to its height (and the tallest relative to its width).</param>
    public static (int Cols, int Rows, double CardW, double CardH) Fit(int count, double width, double height, double gap, double labelH, double maxAspect = 1.8)
    {
        count = Math.Max(1, count);
        width = double.IsFinite(width) ? Math.Max(1, width) : 1;
        height = double.IsFinite(height) ? Math.Max(1, height) : 1;
        gap = double.IsFinite(gap) ? Math.Max(0, gap) : 0;
        labelH = double.IsFinite(labelH) ? Math.Max(0, labelH) : 0;
        (int, int, double, double) best = (1, count, 1, 1);
        double bestScore = double.MinValue;
        int bestEmpty = int.MaxValue;
        for (int cols = 1; cols <= count; cols++)
        {
            int rows = (count + cols - 1) / cols;
            if ((rows - 1) * cols >= count) continue; // a whole empty row: fewer rows do the same
            double w = (width - (cols - 1) * gap) / cols;
            double h = (height - (rows - 1) * gap) / rows - labelH;
            if (w <= 0 || h <= 0) continue;
            // Too long a card in either direction is trimmed (centred) rather than stretched.
            double cw = Math.Min(w, h * maxAspect), ch = Math.Min(h, w * maxAspect);
            double score = Math.Min(cw, ch);
            int empty = rows * cols - count;
            if (score > bestScore + 0.5 || Math.Abs(score - bestScore) <= 0.5 && empty < bestEmpty)
            {
                bestScore = score; bestEmpty = empty;
                best = (cols, rows, Math.Floor(cw), Math.Floor(ch));
            }
        }
        return best;
    }

    /// <summary>The icons inside a card: two rows (or columns) of square cells, more along the card's longer side.</summary>
    public static (int Cols, int Rows) Inner(double cardW, double cardH)
    {
        if (!(cardW > 0) || !(cardH > 0)) return (2, 2);
        if (cardW >= cardH) return (Math.Clamp((int)Math.Floor(cardW / (cardH / 2) + 0.15), 2, 5), 2);
        return (2, Math.Clamp((int)Math.Floor(cardH / (cardW / 2) + 0.15), 2, 5));
    }
}
