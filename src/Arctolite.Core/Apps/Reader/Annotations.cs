using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Reader;

// NO UI here: compiled into the tests.

/// <summary>A rectangle on a PDF page as fractions of the page (0,0 top left; 1,1 bottom right).</summary>
public sealed class AnnotationRect
{
    public double L { get; set; }
    public double T { get; set; }
    public double R { get; set; }
    public double B { get; set; }
}

/// <summary>
/// A highlight (with an optional note) in a book. It's anchored like an EPUB CFI but simpler and sturdier against
/// re-pagination and a new text size: the chapter (its file as well as its number), the highlighted words themselves,
/// a few words before and after, and the character offset in the chapter's text as a tie-breaker. PDFs add the page
/// and the boxes on it (a PDF never reflows).
/// <para>Deleted highlights stay as tombstones (<see cref="Deleted"/>) so a deletion syncs to other devices.</para>
/// </summary>
public sealed class BookAnnotation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    /// <summary>The chapter's position in the reading order (ePub/text), or -1.</summary>
    public int Chapter { get; set; }
    /// <summary>The chapter's file in the book (e.g. "OEBPS/ch3.xhtml"); preferred over <see cref="Chapter"/>.</summary>
    public string ChapterHref { get; set; } = "";
    /// <summary>The PDF page (0-based), or -1 for a reflowing book.</summary>
    public int Page { get; set; } = -1;
    public string Quote { get; set; } = "";
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    /// <summary>Where the quote started in the chapter's (or PDF page's) text when it was made.</summary>
    public int Offset { get; set; }
    public List<AnnotationRect> Rects { get; set; } = new();
    public string Color { get; set; } = HighlightColors.Default;
    public string Note { get; set; } = "";
    /// <summary>Where it is, as shown in the list ("Chapter 3", "Page 12").</summary>
    public string Label { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
    /// <summary>The last change (UTC): the newest copy wins when syncing.</summary>
    public DateTime Modified { get; set; } = DateTime.UtcNow;
    public bool Deleted { get; set; }

    public BookAnnotation Clone()
    {
        var c = (BookAnnotation)MemberwiseClone();
        c.Rects = Rects.Select(r => new AnnotationRect { L = r.L, T = r.T, R = r.R, B = r.B }).ToList();
        return c;
    }
}

/// <summary>The highlight colours (names are saved; the colours are for the page and lists).</summary>
public static class HighlightColors
{
    public const string Default = "yellow";
    public static readonly IReadOnlyList<(string Name, string Label, string Hex)> All = new[]
    {
        ("yellow", "Yellow", "#FFD60A"),
        ("green", "Green", "#30D158"),
        ("blue", "Blue", "#409CFF"),
        ("pink", "Pink", "#FF4F79"),
        ("purple", "Purple", "#BF5AF2"),
    };

    public static string Hex(string name) => All.FirstOrDefault(c => c.Name == name).Hex ?? All[0].Hex;
    public static string Label(string name) => All.FirstOrDefault(c => c.Name == name).Label ?? All[0].Label;

    /// <summary>The colour as a translucent CSS colour for the page (behind the text).</summary>
    public static string Css(string name, double alpha = 0.42)
    {
        var h = Hex(name);
        int r = Convert.ToInt32(h.Substring(1, 2), 16), g = Convert.ToInt32(h.Substring(3, 2), 16), b = Convert.ToInt32(h.Substring(5, 2), 16);
        return $"rgba({r},{g},{b},{alpha.ToString("0.##", CultureInfo.InvariantCulture)})";
    }

    /// <summary>The page's highlight rules: one per colour, and a dotted underline for highlights with a note.</summary>
    public static string PageCss()
    {
        var sb = new StringBuilder("mark.arc-hl{color:inherit !important;border-radius:2px;cursor:pointer;padding:0;}");
        foreach (var c in All) sb.Append("mark.arc-hl[data-c=\"").Append(c.Name).Append("\"]{background:").Append(Css(c.Name)).Append(" !important;}");
        sb.Append("mark.arc-hl[data-n=\"1\"]{border-bottom:2px dotted currentColor;}");
        return sb.ToString();
    }
}

/// <summary>Making anchors from a selection and finding them again in a chapter's text.</summary>
public static class AnnotationAnchor
{
    public const int ContextLength = 32;

    /// <summary>A new highlight for <paramref name="start"/>..<paramref name="end"/> of <paramref name="text"/>.</summary>
    public static BookAnnotation Create(string text, int start, int end, int chapter, string chapterHref, string color, string label)
    {
        start = Math.Clamp(start, 0, text.Length);
        end = Math.Clamp(end, start, text.Length);
        // Leave out spaces at the ends of the selection.
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        var now = DateTime.UtcNow;
        return new BookAnnotation
        {
            Chapter = chapter, ChapterHref = chapterHref, Page = -1,
            Quote = text[start..end],
            Prefix = text[Math.Max(0, start - ContextLength)..start],
            Suffix = text[end..Math.Min(text.Length, end + ContextLength)],
            Offset = start, Color = color, Label = label, Created = now, Modified = now,
        };
    }

    /// <summary>
    /// Where the highlight is in <paramref name="text"/> now (start, end), or null when its words are gone. The exact
    /// words are looked for first (the best of several by the words around them and closeness to the old offset), then
    /// with spaces and line breaks evened out, then ignoring case.
    /// </summary>
    public static (int Start, int End)? Resolve(string text, BookAnnotation a)
    {
        if (string.IsNullOrEmpty(a.Quote) || string.IsNullOrEmpty(text)) return null;
        var exact = Candidates(text, a.Quote, StringComparison.Ordinal);
        if (exact.Count > 0) return Best(text, exact, a.Quote.Length, a);

        // Spaces evened out: "a  b\n c" matches "a b c".
        var (norm, map) = Normalize(text);
        var (qn, _) = Normalize(a.Quote);
        qn = qn.Trim();
        if (qn.Length == 0) return null;
        foreach (var cmp in new[] { StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase })
        {
            var found = Candidates(norm, qn, cmp);
            if (found.Count == 0) continue;
            var mapped = found.Select(i => map[i]).ToList();
            var best = Best(text, mapped, a.Quote.Length, a);
            int i0 = found[mapped.IndexOf(best.Start)];
            int endNorm = i0 + qn.Length - 1;
            return (map[i0], map[endNorm] + 1);
        }
        return null;
    }

    static List<int> Candidates(string text, string q, StringComparison cmp)
    {
        var list = new List<int>();
        for (int i = text.IndexOf(q, cmp); i >= 0 && list.Count < 500; i = text.IndexOf(q, i + 1, cmp)) list.Add(i);
        return list;
    }

    static (int Start, int End) Best(string text, List<int> starts, int length, BookAnnotation a)
    {
        int best = starts[0];
        double bestScore = double.MinValue;
        foreach (var s in starts)
        {
            int e = Math.Min(text.Length, s + length);
            double score = Before(text, s, a.Prefix) * 2 + After(text, e, a.Suffix) * 2 - Math.Abs(s - a.Offset) / 1000.0;
            if (score > bestScore) { bestScore = score; best = s; }
        }
        return (best, Math.Min(text.Length, best + length));
    }

    /// <summary>How many characters just before <paramref name="at"/> match the end of <paramref name="prefix"/> (spaces evened out).</summary>
    static int Before(string text, int at, string prefix)
    {
        int n = 0, i = at - 1, j = prefix.Length - 1;
        while (i >= 0 && j >= 0)
        {
            if (char.IsWhiteSpace(text[i]) && char.IsWhiteSpace(prefix[j])) { while (i > 0 && char.IsWhiteSpace(text[i - 1])) i--; while (j > 0 && char.IsWhiteSpace(prefix[j - 1])) j--; }
            else if (text[i] != prefix[j]) break;
            n++; i--; j--;
        }
        return n;
    }

    static int After(string text, int at, string suffix)
    {
        int n = 0, i = at, j = 0;
        while (i < text.Length && j < suffix.Length)
        {
            if (char.IsWhiteSpace(text[i]) && char.IsWhiteSpace(suffix[j])) { while (i + 1 < text.Length && char.IsWhiteSpace(text[i + 1])) i++; while (j + 1 < suffix.Length && char.IsWhiteSpace(suffix[j + 1])) j++; }
            else if (text[i] != suffix[j]) break;
            n++; i++; j++;
        }
        return n;
    }

    /// <summary>Runs of white space as one space; <c>map[i]</c> is where character i came from.</summary>
    public static (string Text, int[] Map) Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        var map = new List<int>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsWhiteSpace(s[i]))
            {
                if (sb.Length > 0 && sb[^1] == ' ') continue;
                sb.Append(' ');
            }
            else sb.Append(s[i]);
            map.Add(i);
        }
        return (sb.ToString(), map.ToArray());
    }

    /// <summary>The highlights in reading order (chapter or page, then where they start).</summary>
    public static IEnumerable<BookAnnotation> InOrder(IEnumerable<BookAnnotation> list) =>
        list.Where(a => !a.Deleted).OrderBy(a => a.Page).ThenBy(a => a.Chapter).ThenBy(a => a.Offset).ThenBy(a => a.Created);
}

/// <summary>Highlights and notes as a Markdown document (for Arctolite Notes, or a .md file).</summary>
public static class AnnotationExport
{
    public static string ToMarkdown(string title, string author, IEnumerable<BookAnnotation> annotations, DateTime? when = null, Func<BookAnnotation, string>? section = null)
    {
        section ??= a => a.Label;
        var sb = new StringBuilder();
        sb.Append("# Highlights: ").Append(OneLine(title)).Append("\n\n");
        var by = author.Trim().Length > 0 ? "*" + OneLine(author) + "*  \n" : "";
        sb.Append(by).Append("Exported from Arctolite Reader on ")
          .Append((when ?? DateTime.Now).ToString("d MMMM yyyy", CultureInfo.InvariantCulture)).Append("\n");
        string? current = null;
        int n = 0;
        foreach (var a in AnnotationAnchor.InOrder(annotations))
        {
            n++;
            var s = section(a);
            if (s.Length > 0 && s != current)
            {
                sb.Append("\n## ").Append(OneLine(s)).Append('\n');
                current = s;
            }
            sb.Append('\n');
            foreach (var line in a.Quote.Replace("\r", "").Split('\n')) sb.Append("> ").Append(line.Trim()).Append('\n');
            if (a.Note.Trim().Length > 0)
            {
                sb.Append('\n');
                var lines = a.Note.Trim().Replace("\r", "").Split('\n');
                sb.Append("**Note:** ").Append(lines[0]).Append('\n');
                foreach (var l in lines.Skip(1)) sb.Append(l).Append('\n');
            }
            sb.Append("\n<sub>").Append(HighlightColors.Label(a.Color)).Append(" · ")
              .Append(a.Created.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)).Append("</sub>\n");
        }
        if (n == 0) sb.Append("\nNo highlights yet.\n");
        return sb.ToString();
    }

    static string OneLine(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();

    /// <summary>A safe file name for the export ("Highlights - Title.md").</summary>
    public static string FileName(string title)
    {
        var bad = new HashSet<char>(Path.GetInvalidFileNameChars().Concat("<>:\"/\\|?*"));
        var t = new string(title.Select(c => c < 32 || bad.Contains(c) ? '-' : c).ToArray()).Trim().TrimEnd('.');
        if (t.Length > 80) t = t[..80].TrimEnd();
        return "Highlights - " + (t.Length == 0 ? "Book" : t) + ".md";
    }
}
