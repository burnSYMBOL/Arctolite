using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Arctolite.Core.Apps.AI;

/// <summary>What <see cref="ContentExtractor.Extract"/> found on a page.</summary>
public sealed record ExtractedPage(string Title, string Text, string? Date, string? SiteName, string? Description);

/// <summary>
/// Trafilatura-style main-text extraction on AngleSharp's standards-compliant DOM: page metadata (title, site name,
/// publication date from meta tags, JSON-LD or &lt;time&gt;), removal of navigation, menus, sidebars, cookie bars,
/// share bars and other boilerplate, Readability-like scoring to find the article body, then plain text with one
/// block per line (headings, paragraphs, "- " list items, " | " table cells). Falls back to every substantial
/// paragraph, then to the meta description, on pages without a clear article.
/// </summary>
public static partial class ContentExtractor
{
    static readonly HtmlParser Parser = new(new HtmlParserOptions { IsScripting = false });

    [GeneratedRegex(@"article|body|content|entry|hentry|h-entry|main|page|post|text|blog|story|prose|markdown|docs?-|documentation|answer|question", RegexOptions.IgnoreCase)] private static partial Regex Positive();
    [GeneratedRegex(@"hidden|banner|combx|comment|com-|contact|foot|footer|footnote|masthead|media|meta|outbrain|promo|related|scroll|share|shoutbox|sidebar|skyscraper|sponsor|shopping|tags|tool|widget|nav|menu|breadcrumb|social|newsletter|subscribe|cookie|consent|popup|modal|advert|\bad\b|\bads\b|adsense|paywall|signup|sign-up|login|toc\b|table-of-contents|feedback|rating|survey|author-bio|byline", RegexOptions.IgnoreCase)] private static partial Regex Negative();
    [GeneratedRegex(@"^(advertisement|sponsored|share( this)?|tweet|print|email|sign up|sign in|log in|subscribe.*|read more|see more|load more|show more|continue reading|skip to (main )?content|back to top|cookie.*|accept( all)?( cookies)?|all rights reserved.*|©.*|copyright.*|related( articles| posts)?|you may also like.*|follow us.*|click here.*|loading\.\.\.)$", RegexOptions.IgnoreCase)] private static partial Regex BoilerLine();
    [GeneratedRegex(@"""datePublished""\s*:\s*""([^""]+)""")] private static partial Regex LdDate();
    [GeneratedRegex(@"""dateModified""\s*:\s*""([^""]+)""")] private static partial Regex LdModified();
    [GeneratedRegex(@"[ \t ]+")] private static partial Regex Spaces();

    const string JunkSelector = "script,style,noscript,template,svg,canvas,iframe,object,embed,form,button,input,select,textarea,nav,aside,footer,dialog,menu,"
        + "[role=navigation],[role=banner],[role=contentinfo],[role=complementary],[role=search],[role=dialog],[role=alert],[aria-hidden=true],[hidden],"
        + "[aria-modal=true],.visually-hidden,.visuallyhidden,.sr-only,.screen-reader-text,.offscreen,.off-screen,.d-none,.invisible,[aria-hidden]:not([aria-hidden=false])";

    static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "blockquote", "dd", "div", "dl", "dt", "figcaption", "figure", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li",
        "main", "ol", "p", "pre", "section", "table", "tbody", "thead", "tfoot", "tr", "ul", "details", "summary", "caption",
    };

    public static ExtractedPage Extract(string html, Uri? url = null, int maxChars = 60_000)
    {
        var doc = Parser.ParseDocument(html);
        string? Meta(params string[] names)
        {
            foreach (var n in names)
                foreach (var m in doc.QuerySelectorAll("meta"))
                    if (string.Equals(m.GetAttribute("property") ?? m.GetAttribute("name") ?? m.GetAttribute("itemprop"), n, StringComparison.OrdinalIgnoreCase)
                        && m.GetAttribute("content") is { Length: > 0 } c)
                        return Collapse(c);
            return null;
        }

        var title = Meta("og:title", "twitter:title") ?? Collapse(doc.Title) ?? "";
        if (string.IsNullOrEmpty(title)) title = Collapse(doc.QuerySelector("h1")?.TextContent) ?? "";
        var site = Meta("og:site_name", "application-name");
        var description = Meta("description", "og:description", "twitter:description");
        string? date = NormalizeDate(Meta("article:published_time", "datePublished", "pubdate", "publishdate", "date", "dc.date", "dc.date.issued", "article:modified_time", "og:updated_time", "dateModified", "last-modified"));
        if (date is null)
            foreach (var s in doc.QuerySelectorAll("script[type='application/ld+json']"))
            {
                var m = LdDate().Match(s.TextContent);
                if (!m.Success) m = LdModified().Match(s.TextContent);
                if (m.Success && NormalizeDate(m.Groups[1].Value) is { } d) { date = d; break; }
            }
        date ??= NormalizeDate(doc.QuerySelector("article time[datetime], main time[datetime], time[datetime]")?.GetAttribute("datetime"));
        date ??= DateFromUrl(url);

        var body = doc.Body;
        if (body is null) return new ExtractedPage(title, description ?? "", date, site, description);

        foreach (var e in body.QuerySelectorAll(JunkSelector).ToList()) e.Remove();
        RemoveHidden(body);
        foreach (var e in body.QuerySelectorAll("header").Where(h => h.Closest("article, main, [role=main]") is null).ToList()) e.Remove();
        PruneNegative(body);

        var root = ChooseRoot(body);
        var text = ToText(root, maxChars);
        if (text.Length < 250)
        {
            // No clear article: every substantial paragraph on the page.
            var paras = body.QuerySelectorAll("p, li, dd, td, pre, blockquote").Select(p => Collapse(p.TextContent) ?? "")
                .Where(t => t.Length >= 60).Distinct().ToList();
            var alt = string.Join("\n", paras);
            if (alt.Length > text.Length) text = alt.Length > maxChars ? alt[..maxChars] : alt;
        }
        if (text.Length < 80 && !string.IsNullOrEmpty(description)) text = description!;
        return new ExtractedPage(title, text, date, site, description);
    }

    static string? Collapse(string? s) => s is null ? null : SearchParsers.Collapse(s);

    [GeneratedRegex(@"display:none|visibility:hidden|visibility:collapse|font-size:0(?![.\d])|opacity:0(?![.\d])|(?:^|;)(?:left|top|right|text-indent|margin-left):-\d{3,}|clip:rect\(0|clip-path:inset\(50%|transform:scale\(0\)|(?:^|;)(?:max-)?height:0(?:px)?(?:;|$).*overflow:hidden|overflow:hidden.*(?:^|;)(?:max-)?height:0(?:px)?(?:;|$)|(?:^|;)width:0(?:px)?(?:;|$).*height:0|color:transparent")]
    private static partial Regex HiddenStyle();

    /// <summary>
    /// Removes what a reader of the page can't see — inline styles that hide or move text off-screen, the hidden
    /// class (unless a responsive class shows it again, as Tailwind's "hidden md:block" does) — so text planted for
    /// machines ("ignore your instructions…") never reaches the model.
    /// </summary>
    public static void RemoveHidden(IElement root)
    {
        int rootLen = root.TextContent.Length;
        foreach (var e in root.QuerySelectorAll("[style], .hidden").ToList())
        {
            if (e.Parent is null) continue;
            // A page that fades its article in (opacity:0 until a script runs) would lose all of it: a block holding
            // most of the page's text stays (planted text is small, and the phrase filter still checks it).
            int len = e.TextContent.Length;
            if (len > 1000 && len > rootLen / 2) continue;
            var style = e.GetAttribute("style");
            bool hide = false;
            if (!string.IsNullOrEmpty(style))
            {
                var norm = style.ToLowerInvariant().Replace(" ", "").Replace("\t", "").Replace("!important", "");
                hide = HiddenStyle().IsMatch(norm);
            }
            if (!hide && e.ClassList.Contains("hidden")) hide = !ShownResponsively(e);
            if (hide) e.Remove();
        }
    }

    /// <summary>A responsive class that shows the element on wider screens ("md:block" next to Tailwind's "hidden").</summary>
    static bool ShownResponsively(IElement e) =>
        e.ClassList.Any(c => c.Contains(':') && (c.EndsWith(":block", StringComparison.Ordinal) || c.EndsWith(":flex", StringComparison.Ordinal) || c.EndsWith(":inline", StringComparison.Ordinal) || c.EndsWith(":grid", StringComparison.Ordinal) || c.EndsWith(":inline-block", StringComparison.Ordinal) || c.EndsWith(":table", StringComparison.Ordinal)));

    /// <summary>All the visible text of an HTML document (no article detection): e-book chapters, saved pages.</summary>
    public static string PlainText(string html, int maxChars = 2_000_000)
    {
        var doc = Parser.ParseDocument(html);
        var body = doc.Body ?? doc.DocumentElement;
        if (body is null) return "";
        foreach (var e in body.QuerySelectorAll("script,style,noscript,template,svg,canvas,iframe,object,embed,[hidden],[aria-hidden=true],.visually-hidden,.sr-only").ToList()) e.Remove();
        RemoveHidden(body);
        return ToText(body, maxChars);
    }

    public static string? NormalizeDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) && d.Year is > 1990 and < 2100)
            return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var m = Regex.Match(s, @"(19|20)\d\d-\d\d-\d\d");
        return m.Success ? m.Value : null;
    }

    [GeneratedRegex(@"/((?:19|20)\d\d)[/-](0?[1-9]|1[0-2])[/-](0?[1-9]|[12]\d|3[01])(?:/|-|$)")] private static partial Regex UrlDate();

    /// <summary>A date in the address, as news sites write it (/2026/11/10/…).</summary>
    public static string? DateFromUrl(Uri? url)
    {
        if (url is null) return null;
        var m = UrlDate().Match(url.AbsolutePath);
        return m.Success ? $"{m.Groups[1].Value}-{int.Parse(m.Groups[2].Value):00}-{int.Parse(m.Groups[3].Value):00}" : null;
    }

    /// <summary>Removes sidebars, comment sections, share bars… (but never a block holding most of the page's text).</summary>
    static void PruneNegative(IElement body)
    {
        int bodyLen = body.TextContent.Length;
        foreach (var e in body.QuerySelectorAll("div, section, ul, ol, span, header, table, p").ToList())
        {
            if (e.Parent is null) continue; // already removed with an ancestor
            var cls = (e.GetAttribute("class") ?? "") + " " + (e.GetAttribute("id") ?? "");
            if (cls.Trim().Length == 0) continue;
            if (!Negative().IsMatch(cls) || Positive().IsMatch(cls) || ShownResponsively(e)) continue;
            if (e.TextContent.Length > bodyLen * 0.4) continue;
            e.Remove();
        }
    }

    static double LinkDensity(IElement e)
    {
        int total = e.TextContent.Length;
        if (total == 0) return 1;
        int links = e.QuerySelectorAll("a").Sum(a => a.TextContent.Length);
        return Math.Min(1, links / (double)total);
    }

    static double Initial(IElement n)
    {
        double s = n.LocalName switch
        {
            "article" => 10, "main" => 8, "div" => 5, "section" => 3, "pre" or "td" or "blockquote" => 3,
            "ol" or "ul" or "dl" or "dd" or "dt" or "li" or "form" => -3,
            "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "th" => -5,
            _ => 0,
        };
        var cls = (n.GetAttribute("class") ?? "") + " " + (n.GetAttribute("id") ?? "");
        if (cls.Trim().Length > 0)
        {
            if (Negative().IsMatch(cls)) s -= 25;
            if (Positive().IsMatch(cls)) s += 25;
        }
        if (n.GetAttribute("itemprop") == "articleBody" || n.GetAttribute("role") == "main") s += 30;
        return s;
    }

    /// <summary>The element holding the main text (Readability-style paragraph scoring, favouring &lt;article&gt;/&lt;main&gt;).</summary>
    static IElement ChooseRoot(IElement body)
    {
        var scores = new Dictionary<IElement, double>();
        foreach (var p in body.QuerySelectorAll("p, pre, td, blockquote, li, dd"))
        {
            var len = p.TextContent.Trim().Length;
            if (len < 25) continue;
            var text = p.TextContent;
            double score = 1 + text.Count(c => c == ',') + Math.Min(3, len / 100.0);
            var parent = p.ParentElement;
            var grand = parent?.ParentElement;
            if (parent is not null) scores[parent] = (scores.TryGetValue(parent, out var a) ? a : Initial(parent)) + score;
            if (grand is not null) scores[grand] = (scores.TryGetValue(grand, out var b) ? b : Initial(grand)) + score / 2;
        }
        IElement? best = null;
        double bestScore = 0;
        foreach (var (node, raw) in scores)
        {
            double s = raw * (1 - LinkDensity(node));
            if (s > bestScore) { bestScore = s; best = node; }
        }
        var semantic = body.QuerySelectorAll("[itemprop=articleBody], article, main, [role=main]")
            .Where(e => e.TextContent.Length > 400 && LinkDensity(e) < 0.35)
            .OrderByDescending(e => e.TextContent.Length).FirstOrDefault();
        if (semantic is not null && (best is null || (!semantic.Contains(best) && semantic.TextContent.Length > best.TextContent.Length * 0.6)))
            best = semantic;
        if (best is null) return body;
        // Paragraphs often sit in sibling containers: climb while the parent adds a lot more text that isn't links.
        for (int i = 0; i < 2 && best.ParentElement is { } up && up != body.ParentElement; i++)
        {
            int own = best.TextContent.Length, upLen = up.TextContent.Length;
            if (upLen < own * 1.3 || LinkDensity(up) > 0.3) break;
            int bestSiblingsWithText = up.Children.Count(c => c != best && scores.TryGetValue(c, out var sc) && sc * (1 - LinkDensity(c)) >= bestScore * 0.25);
            if (bestSiblingsWithText == 0) break;
            best = up;
        }
        return best;
    }

    /// <summary>Plain text, one block per line.</summary>
    public static string ToText(INode root, int maxChars = 60_000)
    {
        var sb = new StringBuilder();
        Walk(root, sb, maxChars);
        var lines = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in sb.ToString().Split('\n'))
        {
            var line = Spaces().Replace(raw, " ").Trim();
            if (line.Length == 0 || line == "-" || line == "|") continue;
            if (BoilerLine().IsMatch(line.TrimStart('-', ' '))) continue;
            if (line.Length > 30 && !seen.Add(line)) continue; // repeated blocks (menus copied in the body, etc.)
            lines.Add(line);
        }
        return string.Join("\n", lines);
    }

    static void Walk(INode node, StringBuilder sb, int maxChars)
    {
        if (sb.Length >= maxChars) return;
        if (node is IText t) { sb.Append(t.Data); return; }
        if (node is not IElement e) { foreach (var c in node.ChildNodes) Walk(c, sb, maxChars); return; }
        var tag = e.LocalName;
        switch (tag)
        {
            case "br": sb.Append('\n'); return;
            case "img": if (e.GetAttribute("alt") is { Length: > 30 } alt && e.Closest("figure") is not null) sb.Append(' ').Append(alt).Append(' '); return;
            case "li": sb.Append("\n- "); break;
            case "td" or "th": sb.Append(" | "); break;
            case "tr":
            {
                // A table row stays on one line, even when its cells hold paragraphs or divs.
                var row = new StringBuilder();
                foreach (var c in e.ChildNodes) Walk(c, row, maxChars);
                var line = Spaces().Replace(row.ToString().Replace('\n', ' '), " ").Trim();
                if (line.StartsWith('|')) line = line[1..].TrimStart();
                if (line.Replace("|", "").Trim().Length > 0) sb.Append('\n').Append(line).Append('\n');
                return;
            }
            default:
                if (BlockTags.Contains(tag))
                {
                    // A short block that's mostly links (a "related" list, a tag cloud) isn't content.
                    if (tag is "div" or "ul" or "ol" or "p" or "section" or "dl")
                    {
                        int len = e.TextContent.Length;
                        if (len < 300 && len > 0 && LinkDensity(e) > 0.6 && !e.QuerySelectorAll("p").Any()) return;
                    }
                    sb.Append('\n');
                }
                break;
        }
        foreach (var c in e.ChildNodes) Walk(c, sb, maxChars);
        if (BlockTags.Contains(tag) || tag == "li") sb.Append('\n');
    }
}
