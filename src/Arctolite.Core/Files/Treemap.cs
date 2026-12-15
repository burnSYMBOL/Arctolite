namespace Arctolite.Core.Files;

public readonly record struct TreeRect(double X, double Y, double W, double H)
{
    public double Area => W * H;
}

/// <summary>
/// Squarified treemap (Bruls, Huizing and van Wijk): lays sizes out as rectangles whose areas match the sizes and
/// whose shapes stay as close to squares as possible, so even small items are easy to see and tap.
/// </summary>
public static class Treemap
{
    /// <summary>
    /// Rectangles for <paramref name="sizes"/> (largest first works best) filling <paramref name="bounds"/>, in the same
    /// order. Zero or negative sizes get an empty rectangle.
    /// </summary>
    public static TreeRect[] Squarify(IReadOnlyList<double> sizes, TreeRect bounds)
    {
        var result = new TreeRect[sizes.Count];
        var order = Enumerable.Range(0, sizes.Count).Where(i => sizes[i] > 0 && double.IsFinite(sizes[i])).ToList();
        double total = order.Sum(i => sizes[i]);
        if (order.Count == 0 || total <= 0 || bounds.W <= 0 || bounds.H <= 0) return result;
        double scale = bounds.Area / total;
        var area = order.Select(i => sizes[i] * scale).ToArray();
        var rect = bounds;
        int start = 0;
        while (start < order.Count)
        {
            double side = Math.Min(rect.W, rect.H);
            if (side <= 0) break;
            int end = start;
            double sum = 0, worst = double.PositiveInfinity;
            while (end < order.Count)
            {
                double s2 = sum + area[end];
                double w = Worst(area, start, end + 1, s2, side);
                if (end > start && w > worst) break;
                worst = w;
                sum = s2;
                end++;
            }
            bool last = end >= order.Count;
            if (rect.W >= rect.H)
            {
                // A column down the left side.
                double colW = last ? rect.W : Math.Min(rect.W, sum / rect.H);
                double y = rect.Y;
                for (int k = start; k < end; k++)
                {
                    double h = k == end - 1 ? rect.Y + rect.H - y : area[k] / sum * rect.H;
                    result[order[k]] = new TreeRect(rect.X, y, colW, Math.Max(0, h));
                    y += h;
                }
                rect = new TreeRect(rect.X + colW, rect.Y, Math.Max(0, rect.W - colW), rect.H);
            }
            else
            {
                // A row along the top.
                double rowH = last ? rect.H : Math.Min(rect.H, sum / rect.W);
                double x = rect.X;
                for (int k = start; k < end; k++)
                {
                    double w = k == end - 1 ? rect.X + rect.W - x : area[k] / sum * rect.W;
                    result[order[k]] = new TreeRect(x, rect.Y, Math.Max(0, w), rowH);
                    x += w;
                }
                rect = new TreeRect(rect.X, rect.Y + rowH, rect.W, Math.Max(0, rect.H - rowH));
            }
            start = end;
        }
        return result;
    }

    /// <summary>The worst (largest) aspect ratio in a row of areas laid along a side.</summary>
    static double Worst(double[] area, int from, int to, double sum, double side)
    {
        double max = 0, min = double.PositiveInfinity;
        for (int i = from; i < to; i++) { max = Math.Max(max, area[i]); min = Math.Min(min, area[i]); }
        double s2 = sum * sum, w2 = side * side;
        return Math.Max(w2 * max / s2, s2 / (w2 * min));
    }
}
