using System.Net;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using UglyToad.PdfPig.Writer;

namespace Arctolite.Core.Apps.Translate;

/// <summary>A block of text on a PDF page (PDF points, origin bottom-left) and the size of its letters.</summary>
public sealed record PdfTextBlock(int Page, string Text, double Left, double Bottom, double Width, double Height, double FontSize, int Lines);

/// <summary>The translated text can't be drawn with the fonts available (another script, right-to-left…).</summary>
public sealed class PdfLayoutException(string message) : Exception(message);

/// <summary>
/// PDF translation: PdfPig (Apache-2.0) reads the text blocks with their positions (Windows' PDF engine only draws
/// pictures), and a new PDF is written with each original page and the translation placed in the same boxes, shrunk
/// to fit, over a white patch. When the fonts can't draw the translation (scripts the given fonts don't have,
/// right-to-left or joined scripts that need shaping), <see cref="SideBySideHtml"/> makes a two-column page instead.
/// No WPF.
/// </summary>
public static class PdfTranslate
{
    /// <summary>Every page's text blocks, in reading order.</summary>
    public static List<PdfTextBlock> ReadBlocks(byte[] pdf, CancellationToken ct = default)
    {
        using var doc = PdfDocument.Open(pdf);
        var list = new List<PdfTextBlock>();
        foreach (var page in doc.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            var words = page.GetWords(NearestNeighbourWordExtractor.Instance).Where(w => !string.IsNullOrWhiteSpace(w.Text)).ToList();
            if (words.Count == 0) continue;
            var blocks = DocstrumBoundingBoxes.Instance.GetBlocks(words);
            foreach (var b in blocks.OrderByDescending(b => Math.Round(b.BoundingBox.Top / 4)).ThenBy(b => b.BoundingBox.Left))
            {
                var lines = b.TextLines.Select(l => l.Text).ToList();
                var text = OcrLayout.Join(lines);
                if (text.Trim().Length == 0) continue;
                var sizes = b.TextLines.SelectMany(l => l.Words).SelectMany(w => w.Letters).Select(l => l.PointSize).Where(s => s > 0).OrderBy(s => s).ToList();
                double size = sizes.Count > 0 ? sizes[sizes.Count / 2] : Math.Max(6, b.BoundingBox.Height / Math.Max(1, lines.Count) * 0.8);
                var bb = b.BoundingBox;
                list.Add(new PdfTextBlock(page.Number, text, bb.Left, bb.Bottom, bb.Width, bb.Height, size, lines.Count));
            }
        }
        return list;
    }

    /// <summary>Scripts this writer can't lay out (they need right-to-left order or letter shaping): side-by-side HTML instead.</summary>
    public static bool NeedsHtml(string targetCode) => targetCode is "ar" or "fa" or "he" or "ur" or "ps" or "yi"
        or "hi" or "bn" or "ta" or "te" or "ml" or "kn" or "gu" or "mr" or "pa" or "ne" or "si" or "th" or "km" or "lo" or "my";

    /// <summary>Words wrapped to lines no wider than <paramref name="width"/> (a word wider than a line gets a line of its own).</summary>
    public static List<string> Wrap(string text, double width, Func<string, double> measure)
    {
        var lines = new List<string>();
        var cur = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (cur.Length == 0) { cur.Append(word); continue; }
            var tryLine = cur + " " + word;
            if (measure(tryLine) <= width) cur.Append(' ').Append(word);
            else { lines.Add(cur.ToString()); cur.Clear().Append(word); }
        }
        if (cur.Length > 0) lines.Add(cur.ToString());
        return lines;
    }

    /// <summary>
    /// The largest size (from <paramref name="start"/> down to <paramref name="min"/>) at which the text, wrapped,
    /// fits the box; at the minimum it may overflow. <paramref name="measure"/> gives a line's width at a size.
    /// </summary>
    public static (double Size, List<string> Lines) Fit(string text, double width, double height, double start, Func<string, double, double> measure, double min = 4, double leading = 1.15)
    {
        double size = Math.Max(min, start);
        while (true)
        {
            var s = size;
            var lines = Wrap(text, width, t => measure(t, s));
            bool fits = lines.Count * s * leading <= height + s * 0.35 && lines.All(l => measure(l, s) <= width + 0.5);
            if (fits || size <= min) return (size, lines);
            size = Math.Max(min, size * 0.92);
        }
    }

    /// <summary>
    /// The PDF with each block's translation over it. <paramref name="fonts"/> are TrueType files tried in order for
    /// each block (the first that has every character); <paramref name="noFrame"/>: no hairline round the white patches; throws <see cref="PdfLayoutException"/> when none can.
    /// </summary>
    public static byte[] Write(byte[] pdf, IReadOnlyList<PdfTextBlock> blocks, IReadOnlyList<string> translations, IReadOnlyList<byte[]> fonts, CancellationToken ct = default, bool noFrame = false)
    {
        using var doc = PdfDocument.Open(pdf);
        using var builder = new PdfDocumentBuilder();
        var added = new List<PdfDocumentBuilder.AddedFont>();
        foreach (var f in fonts)
            if (builder.CanUseTrueTypeFont(f, out _)) added.Add(builder.AddTrueTypeFont(f));
        if (added.Count == 0) added.Add(builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica));
        var byPage = blocks.Select((b, i) => (b, i)).GroupBy(x => x.b.Page).ToDictionary(g => g.Key, g => g.ToList());
        for (int p = 1; p <= doc.NumberOfPages; p++)
        {
            ct.ThrowIfCancellationRequested();
            var page = builder.AddPage(doc, p);
            if (!byPage.TryGetValue(p, out var items)) continue;
            page.NewContentStreamAfter();
            foreach (var (b, i) in items)
            {
                var text = i < translations.Count ? TextBatch.Clean(translations[i]) : "";
                if (text.Length == 0) continue;
                var font = added.FirstOrDefault(f => CanDraw(page, f, text))
                    ?? throw new PdfLayoutException("The translation uses letters the PDF fonts on this PC can't draw.");
                double pad = 1;
                var (size, lines) = Fit(text, b.Width + 2 * pad, b.Height + 2 * pad, b.FontSize, (t, s) => Width(page, font, t, s));
                page.SetTextAndFillColor(255, 255, 255);
                if (noFrame) page.SetStrokeColor(255, 255, 255);
                page.DrawRectangle(new PdfPoint(b.Left - pad, b.Bottom - pad), b.Width + 2 * pad, b.Height + 2 * pad, 0, true);
                page.SetTextAndFillColor(0, 0, 0);
                double top = b.Bottom + b.Height;
                for (int k = 0; k < lines.Count; k++)
                    page.AddText(lines[k], size, new PdfPoint(b.Left, top - size * (0.85 + k * 1.15)), font);
                page.ResetColor();
            }
        }
        return builder.Build();
    }

    static bool CanDraw(PdfPageBuilder page, PdfDocumentBuilder.AddedFont font, string text)
    {
        try { page.MeasureText(text, 10, new PdfPoint(0, 0), font); return true; }
        catch (Exception) { return false; }
    }

    static double Width(PdfPageBuilder page, PdfDocumentBuilder.AddedFont font, string text, double size)
    {
        var letters = page.MeasureText(text, size, new PdfPoint(0, 0), font);
        return letters.Count == 0 ? 0 : letters.Max(l => l.BoundingBox.Right) - letters.Min(l => l.BoundingBox.Left);
    }

    /// <summary>A page with each block's original and translation side by side, page by page.</summary>
    public static string SideBySideHtml(string title, IReadOnlyList<PdfTextBlock> blocks, IReadOnlyList<string> translations, string fromCode, string toCode)
    {
        string E(string s) => WebUtility.HtmlEncode(s);
        bool rtl = toCode is "ar" or "fa" or "he" or "ur" or "ps" or "yi";
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>").Append(E(title)).Append("</title><style>")
          .Append("body{font-family:'Segoe UI',system-ui,sans-serif;margin:24px auto;max-width:1200px;color:#1d1d1f;background:#fff;line-height:1.45}")
          .Append("h1{font-size:22px}h2{font-size:15px;color:#666;margin:28px 0 8px;border-bottom:1px solid #ddd;padding-bottom:4px}")
          .Append(".row{display:grid;grid-template-columns:1fr 1fr;gap:24px;padding:6px 0;border-bottom:1px solid #f0f0f0}")
          .Append(".tr{font-weight:500}@media(prefers-color-scheme:dark){body{background:#151517;color:#eee}.row{border-color:#2a2a2e}}")
          .Append("</style></head><body><h1>").Append(E(title)).Append("</h1>");
        int page = 0;
        for (int i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Page != page) { page = blocks[i].Page; sb.Append("<h2>Page ").Append(page).Append("</h2>"); }
            sb.Append("<div class=\"row\"><div lang=\"").Append(E(fromCode)).Append("\">").Append(E(blocks[i].Text)).Append("</div><div class=\"tr\" lang=\"")
              .Append(E(toCode)).Append('"').Append(rtl ? " dir=\"rtl\"" : "").Append('>').Append(E(i < translations.Count ? translations[i] : "")).Append("</div></div>");
        }
        sb.Append("</body></html>");
        return sb.ToString();
    }
}

/// <summary>
/// Word (.docx) translation with DocumentFormat.OpenXml (MIT): every paragraph of the body, headers, footers,
/// footnotes and endnotes is translated as a whole and its text put back into the same runs (so bold, italics,
/// colours, links and styles stay), split between them in proportion at word boundaries. No WPF.
/// </summary>
public static class DocxTranslate
{
    /// <summary>One paragraph's runs (each run's text elements) and its text.</summary>
    public sealed class Para
    {
        public required List<List<Text>> Runs { get; init; }
        public string Text => string.Concat(Runs.Select(r => string.Concat(r.Select(t => t.Text))));
    }

    /// <summary>Opens a copy of the file for editing and lists its paragraphs with text.</summary>
    public static (WordprocessingDocument Doc, MemoryStream Stream, List<Para> Paragraphs) Open(byte[] docx)
    {
        var ms = new MemoryStream();
        ms.Write(docx);
        ms.Position = 0;
        var doc = WordprocessingDocument.Open(ms, true);
        var main = doc.MainDocumentPart ?? throw new InvalidDataException("That isn't a Word document.");
        var roots = new List<DocumentFormat.OpenXml.OpenXmlElement>();
        if (main.Document?.Body is { } body) roots.Add(body);
        roots.AddRange(main.HeaderParts.Select(h => h.Header).Where(h => h is not null)!);
        roots.AddRange(main.FooterParts.Select(f => f.Footer).Where(f => f is not null)!);
        if (main.FootnotesPart?.Footnotes is { } fn) roots.Add(fn);
        if (main.EndnotesPart?.Endnotes is { } en) roots.Add(en);
        var paras = new List<Para>();
        foreach (var root in roots)
            foreach (var p in root.Descendants<Paragraph>())
            {
                // Runs of this paragraph only (not of a text box's paragraphs nested inside it, which are listed themselves).
                var runs = p.Descendants<Run>().Where(r => r.Ancestors<Paragraph>().First() == p)
                    .Select(r => r.Elements<Text>().ToList()).Where(t => t.Count > 0).ToList();
                var para = new Para { Runs = runs };
                if (para.Text.Trim().Length > 0) paras.Add(para);
            }
        return (doc, ms, paras);
    }

    /// <summary>Puts a paragraph's translation back into its runs.</summary>
    public static void Apply(Para p, string translated)
    {
        var lengths = p.Runs.Select(r => r.Sum(t => t.Text.Length)).ToArray();
        var pieces = Distribute(translated, lengths);
        for (int i = 0; i < p.Runs.Count; i++)
        {
            var texts = p.Runs[i];
            texts[0].Text = pieces[i];
            texts[0].Space = DocumentFormat.OpenXml.SpaceProcessingModeValues.Preserve;
            for (int k = 1; k < texts.Count; k++) texts[k].Remove();
        }
    }

    /// <summary>
    /// Splits <paramref name="text"/> between runs in proportion to their original lengths, at word boundaries
    /// (the space stays at the end of the earlier run). Runs that had no text get none.
    /// </summary>
    public static string[] Distribute(string text, IReadOnlyList<int> lengths)
    {
        var result = new string[lengths.Count];
        Array.Fill(result, "");
        int total = lengths.Sum();
        var live = Enumerable.Range(0, lengths.Count).Where(i => lengths[i] > 0).ToList();
        if (live.Count == 0) return result;
        if (live.Count == 1 || total == 0) { result[live[0]] = text; return result; }
        // One word (or a language without spaces): it all goes to the run that had the most text.
        if (!text.Trim().Contains(' ')) { result[live.OrderByDescending(i => lengths[i]).First()] = text; return result; }
        int pos = 0, cum = 0;
        for (int n = 0; n < live.Count; n++)
        {
            int i = live[n];
            cum += lengths[i];
            if (n == live.Count - 1) { result[i] = text[pos..]; break; }
            int target = (int)Math.Round((double)cum / total * text.Length);
            target = Math.Clamp(target, pos, text.Length);
            // Snap to the nearest space (after it), looking both ways.
            int best = -1;
            for (int d = 0; d <= text.Length; d++)
            {
                int a = target + d, b = target - d;
                if (a <= text.Length && a > pos && (a == text.Length || text[a - 1] == ' ')) { best = a; break; }
                if (b > pos && b <= text.Length && text[b - 1] == ' ') { best = b; break; }
                if (a > text.Length && b <= pos) break;
            }
            if (best < 0) best = pos; // no space left: the rest goes to later runs
            result[i] = text[pos..best];
            pos = best;
        }
        return result;
    }

    /// <summary>The edited document's bytes (closes it).</summary>
    public static byte[] Save(WordprocessingDocument doc, MemoryStream ms)
    {
        doc.Dispose(); // saves into the stream
        return ms.ToArray();
    }
}
