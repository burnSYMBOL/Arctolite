namespace Arctolite.Core.Apps.Input;

public readonly record struct InkPt(double X, double Y);

public enum InkGesture { None, ScratchOut, Space, Backspace, Enter }

/// <summary>
/// Editing gestures on the handwriting pad, told apart from writing by shape and by where they are:
///  • scratch-out — a zig-zag back and forth (at least 3 reversals) over written ink erases that ink; on an empty pad
///    it deletes the last inserted word;
///  • a straight line to the right (space) or to the left (backspace), drawn on an empty pad or to the right of the
///    ink — a line through letters is a "t" bar or a dash, so it stays ink;
///  • "↵": down then left, on an empty pad or right of the ink → Enter.
/// </summary>
public static class HandwritingGestures
{
    public static double PathLength(IReadOnlyList<InkPt> pts)
    {
        double d = 0;
        for (int i = 1; i < pts.Count; i++) d += Dist(pts[i - 1], pts[i]);
        return d;
    }

    static double Dist(InkPt a, InkPt b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public static Box Bounds(IReadOnlyList<InkPt> pts)
    {
        if (pts.Count == 0) return default;
        double x0 = pts.Min(p => p.X), y0 = pts.Min(p => p.Y), x1 = pts.Max(p => p.X), y1 = pts.Max(p => p.Y);
        return new Box(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>Changes of horizontal direction, ignoring wobbles smaller than <paramref name="minRun"/>.</summary>
    public static int HorizontalReversals(IReadOnlyList<InkPt> pts, double minRun)
    {
        int reversals = 0, dir = 0;
        double anchor = pts.Count > 0 ? pts[0].X : 0;
        foreach (var p in pts)
        {
            double dx = p.X - anchor;
            if (Math.Abs(dx) < minRun) continue;
            int d = Math.Sign(dx);
            if (dir != 0 && d != dir) reversals++;
            dir = d;
            anchor = p.X;
        }
        return reversals;
    }

    /// <param name="stroke">The stroke just drawn.</param>
    /// <param name="ink">The bounds of the ink already on the pad (null: the pad is empty).</param>
    /// <param name="padHeight">The writing area's height (sizes are relative to it).</param>
    public static InkGesture Classify(IReadOnlyList<InkPt> stroke, Box? ink, double padHeight)
    {
        if (stroke.Count < 3 || padHeight <= 0) return InkGesture.None;
        var b = Bounds(stroke);
        double len = PathLength(stroke);
        var first = stroke[0];
        var last = stroke[^1];
        double chord = Dist(first, last);
        double unit = padHeight;

        // Scratch-out: wide zig-zag (long path over a short width), over ink or on an empty pad.
        int rev = HorizontalReversals(stroke, Math.Max(6, b.W * 0.25));
        if (rev >= 3 && b.W > unit * 0.12 && len > b.W * 3)
        {
            if (ink is null) return InkGesture.ScratchOut;
            if (b.Intersects(Inflate(ink.Value, 4))) return InkGesture.ScratchOut;
        }

        bool clearOfInk = ink is null || b.X > ink.Value.Right + unit * 0.05;

        // Straight horizontal line.
        if (clearOfInk && b.W > unit * 0.35 && b.H < b.W * 0.18 && len < chord * 1.25)
            return last.X > first.X ? InkGesture.Space : InkGesture.Backspace;

        // "↵": the stroke first goes down, then left. The corner is its bottom-right-most point.
        if (clearOfInk && b.H > unit * 0.2 && b.W > unit * 0.2)
        {
            int k = 0;
            for (int i = 1; i < stroke.Count; i++) if (stroke[i].Y + stroke[i].X > stroke[k].Y + stroke[k].X) k = i;
            var corner = stroke[k];
            double down = corner.Y - first.Y, downDrift = Math.Abs(corner.X - first.X);
            double left = corner.X - last.X, leftDrift = Math.Abs(last.Y - corner.Y);
            if (down > unit * 0.2 && downDrift < down * 0.45 && left > unit * 0.2 && leftDrift < left * 0.45)
                return InkGesture.Enter;
        }
        return InkGesture.None;
    }

    static Box Inflate(Box b, double d) => new(b.X - d, b.Y - d, b.W + 2 * d, b.H + 2 * d);
}

/// <summary>Builds the candidate phrases shown above the handwriting pad from the recogniser's per-word candidates.</summary>
public static class HandwritingCandidates
{
    /// <summary>
    /// The best guess first (each word's top candidate), then alternatives: for one word, its other candidates; for
    /// several, the best phrase with one word swapped for its runner-up. No duplicates, at most <paramref name="max"/>.
    /// </summary>
    public static List<string> Phrases(IReadOnlyList<IReadOnlyList<string>> words, int max = 5)
    {
        var result = new List<string>();
        var clean = words.Select(w => w.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToList()).Where(w => w.Count > 0).ToList();
        if (clean.Count == 0) return result;
        void Add(string s) { if (s.Length > 0 && !result.Contains(s) && result.Count < max) result.Add(s); }
        var best = clean.Select(w => w[0]).ToList();
        Add(string.Join(" ", best));
        if (clean.Count == 1)
        {
            foreach (var c in clean[0].Skip(1)) Add(c);
            return result;
        }
        for (int alt = 1; alt < 4 && result.Count < max; alt++)
            for (int i = 0; i < clean.Count && result.Count < max; i++)
            {
                if (clean[i].Count <= alt) continue;
                var copy = best.ToList();
                copy[i] = clean[i][alt];
                Add(string.Join(" ", copy));
            }
        return result;
    }
}
