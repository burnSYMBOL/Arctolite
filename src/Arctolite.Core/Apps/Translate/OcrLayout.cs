namespace Arctolite.Core.Apps.Translate;

/// <summary>One line of recognised text and where it is in the picture (pixels).</summary>
public sealed record OcrLine(string Text, double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
}

/// <summary>A paragraph-like block of lines: translated as one piece and drawn over the box it came from.</summary>
public sealed record OcrBlock(string Text, double X, double Y, double W, double H, int Lines);

/// <summary>Groups OCR lines into blocks and sizes translated text to fit them (camera and screen translation). No WPF.</summary>
public static class OcrLayout
{
    /// <summary>
    /// Lines that sit under each other (a gap under about one line height), are about the same size and overlap
    /// sideways become one block, read top to bottom. <paramref name="noSpaces"/> joins lines without a space
    /// (Chinese, Japanese).
    /// </summary>
    public static List<OcrBlock> Group(IEnumerable<OcrLine> lines, bool noSpaces = false)
    {
        var sorted = lines.Where(l => l.Text.Trim().Length > 0 && l.W > 0 && l.H > 0).OrderBy(l => l.Y).ThenBy(l => l.X).ToList();
        var groups = new List<List<OcrLine>>();
        foreach (var line in sorted)
        {
            List<OcrLine>? home = null;
            foreach (var g in groups)
            {
                var last = g[^1];
                double h = Math.Max(last.H, line.H), gap = line.Y - last.Bottom;
                bool below = gap > -0.5 * h && gap < 0.9 * Math.Min(last.H, line.H) + 2;
                bool similar = Math.Max(last.H, line.H) / Math.Min(last.H, line.H) < 1.6;
                double left = g.Min(l => l.X), right = g.Max(l => l.Right);
                bool overlaps = line.X < right && line.Right > left;
                bool aligned = Math.Abs(line.X - left) < 2.5 * h || Math.Abs((line.X + line.Right) / 2 - (left + right) / 2) < 2 * h;
                if (below && similar && overlaps && aligned) { home = g; break; }
            }
            if (home is null) groups.Add(new List<OcrLine> { line });
            else home.Add(line);
        }
        return groups.Select(g =>
        {
            double x = g.Min(l => l.X), y = g.Min(l => l.Y), r = g.Max(l => l.Right), b = g.Max(l => l.Bottom);
            return new OcrBlock(Join(g.Select(l => l.Text), noSpaces), x, y, r - x, b - y, g.Count);
        }).OrderBy(b => b.Y).ThenBy(b => b.X).ToList();
    }

    /// <summary>Lines joined into running text; a word hyphenated across lines ("transla-" + "tion") is joined back.</summary>
    public static string Join(IEnumerable<string> lines, bool noSpaces = false)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var raw in lines)
        {
            var t = raw.Trim();
            if (t.Length == 0) continue;
            if (sb.Length > 0)
            {
                bool hyphen = sb[^1] == '-' && sb.Length > 1 && char.IsLetter(sb[^2]);
                if (hyphen && char.IsLower(t[0])) sb.Length--; // "transla-" + "tion"
                else if (!hyphen && !noSpaces) sb.Append(' '); // "Jean-" + "Paul" keeps its hyphen
            }
            sb.Append(t);
        }
        return sb.ToString();
    }

    /// <summary>
    /// The largest font size (pixels) at which <paramref name="text"/> fits a box when wrapped, estimated from an
    /// average glyph width; at least <paramref name="min"/> (the text may then overflow and is clipped).
    /// </summary>
    public static double FitFontSize(string text, double width, double height, double min = 8, double max = 72, double charWidth = 0.55, double lineHeight = 1.25)
    {
        if (width <= 0 || height <= 0 || string.IsNullOrEmpty(text)) return min;
        double lo = min, hi = Math.Max(min, max);
        if (Fits(hi)) return hi;
        for (int i = 0; i < 24; i++)
        {
            double mid = (lo + hi) / 2;
            if (Fits(mid)) lo = mid; else hi = mid;
        }
        return Math.Round(lo, 1);

        bool Fits(double size)
        {
            // Words wrap whole: count lines word by word.
            double space = charWidth * size, x = 0;
            int lines = 1;
            foreach (var w in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                double ww = w.Length * charWidth * size;
                if (ww > width) return false;
                if (x > 0 && x + space + ww > width) { lines++; x = ww; }
                else x += (x > 0 ? space : 0) + ww;
            }
            return lines * lineHeight * size <= height + 0.01;
        }
    }
}

/// <summary>
/// Many short texts translated through the engine a few thousand characters at a time: each is one line of a chunk
/// (the engine keeps line breaks), so a long document needs few calls and each piece maps back. No WPF.
/// </summary>
public static class TextBatch
{
    /// <summary>One line per item: line breaks and tabs inside an item become spaces.</summary>
    public static string Clean(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"[\r\n\t  \v\f]+", " ").Trim();

    /// <summary>Groups item indexes (blank items left out) into chunks of at most <paramref name="maxChars"/> (a longer item is a chunk of its own).</summary>
    public static List<List<int>> Chunk(IReadOnlyList<string> items, int maxChars = 2500)
    {
        var chunks = new List<List<int>>();
        var cur = new List<int>();
        int size = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var len = Clean(items[i]).Length;
            if (len == 0) continue;
            if (cur.Count > 0 && size + len + 1 > maxChars) { chunks.Add(cur); cur = new(); size = 0; }
            cur.Add(i);
            size += len + 1;
        }
        if (cur.Count > 0) chunks.Add(cur);
        return chunks;
    }

    public static string Join(IReadOnlyList<string> items, IEnumerable<int> indexes) => string.Join("\n", indexes.Select(i => Clean(items[i])));

    /// <summary>The translated chunk split back into its items, or null when the line count doesn't match.</summary>
    public static string[]? Split(string translated, int expected)
    {
        var lines = translated.Replace("\r\n", "\n").Split('\n').ToList();
        while (lines.Count > expected && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        while (lines.Count > expected && lines[0].Trim().Length == 0) lines.RemoveAt(0);
        return lines.Count == expected ? lines.Select(l => l.Trim()).ToArray() : null;
    }

    /// <summary>
    /// Translates every item with <paramref name="translate"/> (one call per chunk; a chunk whose lines don't come
    /// back one-for-one is translated item by item). Blank items stay as they are. Reports progress 0..1.
    /// </summary>
    public static async Task<string[]> TranslateAsync(IReadOnlyList<string> items, Func<string, Task<string>> translate, IProgress<double>? progress, CancellationToken ct, int maxChars = 2500)
    {
        var result = items.ToArray();
        var chunks = Chunk(items, maxChars);
        int total = chunks.Sum(c => c.Count), done = 0;
        foreach (var chunk in chunks)
        {
            ct.ThrowIfCancellationRequested();
            var back = Split(await translate(Join(items, chunk)), chunk.Count);
            if (back is null)
            {
                back = new string[chunk.Count];
                for (int k = 0; k < chunk.Count; k++)
                {
                    ct.ThrowIfCancellationRequested();
                    back[k] = Clean(await translate(Clean(items[chunk[k]])));
                }
            }
            for (int k = 0; k < chunk.Count; k++) result[chunk[k]] = back[k];
            done += chunk.Count;
            progress?.Report(total == 0 ? 1 : (double)done / total);
        }
        progress?.Report(1);
        return result;
    }
}
