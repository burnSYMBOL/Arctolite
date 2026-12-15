using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.News;

namespace Arctolite.Core.Apps.Podcasts;

public enum NoteBlockKind { Paragraph, Heading, ListItem, Quote }

/// <summary>A run of text in show notes: plain, bold, italic, a link, or a timestamp you can tap to jump to.</summary>
public sealed record NoteSpan(string Text, bool Bold = false, bool Italic = false, string? Link = null, double? Seek = null);

/// <summary>A paragraph, heading, list item or quote.</summary>
public sealed record NoteBlock(NoteBlockKind Kind, IReadOnlyList<NoteSpan> Spans);

/// <summary>
/// Show notes for native text (no web view): the feed's HTML is cleaned with Arctolite News'
/// <see cref="HtmlSanitizer"/>, then turned into paragraphs of plain, bold, italic and link runs. Timestamps
/// ("12:34", "1:02:03") become runs that seek the episode, like Podbean and Apple Podcasts.
/// </summary>
public static partial class ShowNotes
{
    [GeneratedRegex(@"(?<![\d:])(?:(\d{1,2}):)?([0-5]?\d):([0-5]\d)(?![\d:])")] private static partial Regex Stamp();

    public static List<NoteBlock> Parse(string? html, double duration = 0)
    {
        var blocks = new List<NoteBlock>();
        if (string.IsNullOrWhiteSpace(html)) return blocks;
        if (html.IndexOf('<') < 0) html = HtmlText.PlainToHtml(System.Net.WebUtility.HtmlDecode(html));
        var clean = HtmlSanitizer.Clean(html, SanitizeOptions.Feed);
        var root = HtmlDom.Parse(clean);
        var spans = new List<NoteSpan>();
        var kind = NoteBlockKind.Paragraph;

        void Flush()
        {
            // Trim the block's edges and drop empty ones.
            while (spans.Count > 0 && string.IsNullOrWhiteSpace(spans[0].Text)) spans.RemoveAt(0);
            while (spans.Count > 0 && string.IsNullOrWhiteSpace(spans[^1].Text)) spans.RemoveAt(spans.Count - 1);
            if (spans.Count > 0)
            {
                spans[0] = spans[0] with { Text = spans[0].Text.TrimStart() };
                spans[^1] = spans[^1] with { Text = spans[^1].Text.TrimEnd() };
                blocks.Add(new NoteBlock(kind, Stamps(Merge(spans), duration)));
            }
            spans = new List<NoteSpan>();
            kind = NoteBlockKind.Paragraph;
        }

        void Walk(HtmlNode n, bool bold, bool italic, string? link)
        {
            foreach (var c in n.Children)
            {
                if (c.IsText)
                {
                    var t = Regex.Replace(c.Text, @"[ \t\r\n\f ]+", " ");
                    if (t.Length == 0) continue;
                    // No double spaces across runs.
                    if (t.StartsWith(' ') && (spans.Count == 0 || spans[^1].Text.EndsWith(' ') || spans[^1].Text.EndsWith('\n'))) t = t.TrimStart();
                    if (t.Length > 0) spans.Add(new NoteSpan(t, bold, italic, link));
                    continue;
                }
                switch (c.Tag)
                {
                    case "br":
                        spans.Add(new NoteSpan("\n", bold, italic, link));
                        break;
                    case "b" or "strong":
                        Walk(c, true, italic, link);
                        break;
                    case "i" or "em" or "cite":
                        Walk(c, bold, true, link);
                        break;
                    case "a":
                        var href = c.Attr("href");
                        Walk(c, bold, italic, href is { Length: > 0 } && (href.StartsWith("http://") || href.StartsWith("https://") || href.StartsWith("mailto:")) ? href : link);
                        break;
                    case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                        Flush();
                        kind = NoteBlockKind.Heading;
                        Walk(c, true, italic, link);
                        Flush();
                        break;
                    case "li":
                        Flush();
                        kind = NoteBlockKind.ListItem;
                        Walk(c, bold, italic, link);
                        Flush();
                        break;
                    case "blockquote":
                        Flush();
                        kind = NoteBlockKind.Quote;
                        Walk(c, bold, italic, link);
                        Flush();
                        break;
                    case "img" or "script" or "style" or "hr":
                        if (c.Tag == "hr") Flush();
                        break;
                    default:
                        if (HtmlDom.IsBlock(c.Tag))
                        {
                            Flush();
                            Walk(c, bold, italic, link);
                            Flush();
                        }
                        else Walk(c, bold, italic, link);
                        break;
                }
            }
        }

        Walk(root, false, false, null);
        Flush();
        // Collapse "\n" runs at block edges and repeated breaks.
        return blocks;
    }

    /// <summary>Plain text of the notes (one block per line), for copying.</summary>
    public static string ToText(IEnumerable<NoteBlock> blocks)
    {
        var sb = new StringBuilder();
        foreach (var b in blocks)
        {
            if (b.Kind == NoteBlockKind.ListItem) sb.Append("• ");
            foreach (var s in b.Spans) sb.Append(s.Text);
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd();
    }

    static List<NoteSpan> Merge(List<NoteSpan> spans)
    {
        var r = new List<NoteSpan>();
        foreach (var s in spans)
        {
            if (r.Count > 0 && r[^1].Bold == s.Bold && r[^1].Italic == s.Italic && r[^1].Link == s.Link && r[^1].Seek is null && s.Seek is null)
                r[^1] = r[^1] with { Text = r[^1].Text + s.Text };
            else r.Add(s);
        }
        // Three or more line breaks in a row become two.
        for (int i = 0; i < r.Count; i++) r[i] = r[i] with { Text = Regex.Replace(r[i].Text, @"\n\s*\n\s*\n+", "\n\n") };
        return r;
    }

    /// <summary>Splits plain (non-link) runs around timestamps; a stamp past the episode's end stays text.</summary>
    static List<NoteSpan> Stamps(List<NoteSpan> spans, double duration)
    {
        var r = new List<NoteSpan>();
        foreach (var s in spans)
        {
            if (s.Link is not null) { r.Add(s); continue; }
            int last = 0;
            foreach (Match m in Stamp().Matches(s.Text))
            {
                var secs = TimestampSeconds(m);
                if (secs is null || (duration > 0 && secs > duration + 1)) continue;
                if (m.Index > last) r.Add(s with { Text = s.Text[last..m.Index] });
                r.Add(s with { Text = m.Value, Seek = secs });
                last = m.Index + m.Length;
            }
            if (last == 0) r.Add(s);
            else if (last < s.Text.Length) r.Add(s with { Text = s.Text[last..] });
        }
        return r;
    }

    static double? TimestampSeconds(Match m)
    {
        int h = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 0;
        int min = int.Parse(m.Groups[2].Value), sec = int.Parse(m.Groups[3].Value);
        // "10:30" without hours could be a time of day; it's still most often a timestamp in show notes.
        return h * 3600 + min * 60 + sec;
    }

    /// <summary>Parses one timestamp ("1:02:03", "12:34"), or null.</summary>
    public static double? ParseStamp(string s)
    {
        var m = Stamp().Match(s.Trim());
        return m.Success && m.Length == s.Trim().Length ? TimestampSeconds(m) : null;
    }
}
