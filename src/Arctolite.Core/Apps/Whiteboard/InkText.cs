namespace Arctolite.Core.Apps.Whiteboard;

/// <summary>A recognised word and where it was written (board coordinates).</summary>
public readonly record struct InkWord(string Text, BoardRect Box);

/// <summary>
/// Turns handwriting recognition results (words with their boxes, in no particular order) into text: words that sit
/// on the same line (overlapping vertically) are joined left to right with spaces, lines top to bottom.
/// </summary>
public static class InkText
{
    public static string Compose(IEnumerable<InkWord> words)
    {
        var list = words.Where(w => !string.IsNullOrWhiteSpace(w.Text) && !w.Box.IsEmpty).OrderBy(w => w.Box.CenterY).ToList();
        var lines = new List<(double Top, double Bottom, List<InkWord> Words)>();
        foreach (var w in list)
        {
            int best = -1;
            double bestOverlap = 0;
            for (int i = 0; i < lines.Count; i++)
            {
                var (top, bottom, _) = lines[i];
                double overlap = Math.Min(bottom, w.Box.Bottom) - Math.Max(top, w.Box.Y);
                double smaller = Math.Max(1, Math.Min(bottom - top, w.Box.H));
                // On the same line when they share at least half of the smaller height.
                if (overlap >= 0.5 * smaller && overlap > bestOverlap) { best = i; bestOverlap = overlap; }
            }
            if (best < 0) lines.Add((w.Box.Y, w.Box.Bottom, new List<InkWord> { w }));
            else
            {
                var l = lines[best];
                l.Words.Add(w);
                // The band keeps its top (where the line started) and grows down to its lowest word.
                lines[best] = (l.Top, Math.Max(l.Bottom, w.Box.Bottom), l.Words);
            }
        }
        return string.Join("\n", lines.OrderBy(l => l.Top).Select(l => string.Join(" ", l.Words.OrderBy(w => w.Box.X).Select(w => w.Text.Trim()))));
    }

    /// <summary>A font size (board units) for text replacing handwriting <paramref name="height"/> tall with <paramref name="lines"/> lines.</summary>
    public static double FontSizeFor(double height, int lines) => Math.Clamp(height / Math.Max(1, lines) * 0.62, 4, 2000);
}
