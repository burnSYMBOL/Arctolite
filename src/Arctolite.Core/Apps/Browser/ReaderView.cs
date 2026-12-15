using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Arctolite.Core.Apps.Browser;

/// <summary>An article pulled out of a page for Reader view; <see cref="Html"/> is already cleaned (safe tags only).</summary>
public sealed record ReaderArticle(string Title, string Byline, string Site, string Html, int Words)
{
    /// <summary>Reading time at about 230 words a minute.</summary>
    public int Minutes => Math.Max(1, (int)Math.Round(Words / 230.0));
}

/// <summary>
/// Reader view: finds a page's article (its &lt;article&gt;, or the block with the most paragraph text, Readability's
/// way: paragraphs score their parent, and names like "comment", "sidebar" or "ad" count against), then keeps only
/// safe reading markup — headings, paragraphs, lists, quotes, code, tables, pictures and links with absolute http(s)
/// addresses; no scripts, styles, frames, forms or event attributes. Done on the page's HTML as the user sees it.
/// </summary>
public static partial class ReaderView
{
    static readonly HashSet<string> Keep = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "blockquote", "pre", "code", "em", "strong", "b", "i", "u", "s",
        "a", "img", "figure", "figcaption", "br", "hr", "table", "thead", "tbody", "tfoot", "tr", "td", "th", "caption", "sup", "sub",
        "dl", "dt", "dd", "mark", "small", "q", "cite", "abbr", "time", "picture",
    };
    /// <summary>Removed with everything inside.</summary>
    static readonly HashSet<string> Drop = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "noscript", "iframe", "frame", "object", "embed", "form", "input", "button", "select", "textarea", "nav",
        "footer", "aside", "svg", "canvas", "video", "audio", "template", "link", "meta", "dialog", "menu", "source",
    };

    [GeneratedRegex("comment|sidebar|footer|foot|nav|menu|share|social|promo|advert|\\bad\\b|ads|banner|sponsor|related|recommend|popup|modal|cookie|subscribe|newsletter|breadcrumb|masthead|widget", RegexOptions.IgnoreCase)]
    private static partial Regex Negative();
    [GeneratedRegex("article|body|content|entry|main|page|post|text|story|prose|blog", RegexOptions.IgnoreCase)]
    private static partial Regex Positive();
    [GeneratedRegex("\\s+")]
    private static partial Regex Spaces();

    /// <summary>The article, or null when the page doesn't have enough reading text (under ~120 words).</summary>
    public static ReaderArticle? Extract(string html, string pageUrl)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        Uri.TryCreate(pageUrl, UriKind.Absolute, out var baseUri);
        var doc = new HtmlParser().ParseDocument(html);
        string Meta(params string[] names)
        {
            foreach (var n in names)
            {
                var m = doc.QuerySelector($"meta[property='{n}'], meta[name='{n}']");
                var c = m?.GetAttribute("content")?.Trim();
                if (!string.IsNullOrEmpty(c)) return c;
            }
            return "";
        }
        var title = Meta("og:title", "twitter:title");
        if (title.Length == 0) title = doc.QuerySelector("h1")?.TextContent.Trim() ?? "";
        if (title.Length == 0) title = doc.Title?.Trim() ?? "";
        var byline = Meta("author", "article:author", "byl");
        var site = Meta("og:site_name", "application-name");
        if (site.Length == 0 && baseUri is not null) site = baseUri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? baseUri.Host[4..] : baseUri.Host;

        foreach (var el in doc.All.Where(e => Drop.Contains(e.LocalName) || e.GetAttribute("hidden") is not null || e.GetAttribute("aria-hidden") == "true").ToList()) el.Remove();
        if (doc.Body is null) return null;

        var best = PickArticle(doc);
        if (best is null) return null;
        var sb = new StringBuilder();
        int words = 0;
        foreach (var child in best.ChildNodes) Write(child, sb, baseUri, ref words, 0);
        if (words < 120) return null;
        // A title repeated as the article's first heading shows once.
        var htmlOut = sb.ToString();
        return new ReaderArticle(Clean(title), Clean(byline), Clean(site), htmlOut, words);
    }

    static string Clean(string s) => Spaces().Replace(s, " ").Trim();

    static IElement? PickArticle(IDocument doc)
    {
        // A single <article> (or role=main / <main>) with real text wins outright.
        var articles = doc.QuerySelectorAll("article").Where(a => TextLen(a) > 600).ToList();
        if (articles.Count == 1) return articles[0];
        var scores = new Dictionary<IElement, double>();
        foreach (var p in doc.QuerySelectorAll("p, pre, td, blockquote"))
        {
            var text = p.TextContent.Trim();
            if (text.Length < 25) continue;
            double s = 1 + text.Count(c => c == ',') + Math.Min(text.Length / 100.0, 3);
            if (p.ParentElement is { } parent) { scores[parent] = scores.GetValueOrDefault(parent, Weight(parent)) + s; }
            if (p.ParentElement?.ParentElement is { } gp) { scores[gp] = scores.GetValueOrDefault(gp, Weight(gp)) + s / 2; }
        }
        if (scores.Count == 0) return articles.FirstOrDefault() ?? doc.QuerySelector("main") ?? doc.Body;
        // Fewer links is better: scale by how much of the text isn't link text.
        var top = scores.Select(kv => (el: kv.Key, score: kv.Value * (1 - LinkDensity(kv.Key)))).OrderByDescending(x => x.score).First().el;
        return top;
    }

    static double Weight(IElement e)
    {
        double w = 0;
        var names = (e.ClassName ?? "") + " " + (e.Id ?? "");
        if (Negative().IsMatch(names)) w -= 25;
        if (Positive().IsMatch(names)) w += 25;
        if (e.LocalName is "article" or "main") w += 30;
        return w;
    }

    static int TextLen(IElement e) => e.TextContent.Trim().Length;

    static double LinkDensity(IElement e)
    {
        int total = Math.Max(1, e.TextContent.Length);
        int links = e.QuerySelectorAll("a").Sum(a => a.TextContent.Length);
        return Math.Min(1, (double)links / total);
    }

    static void Write(INode node, StringBuilder sb, Uri? baseUri, ref int words, int depth)
    {
        if (depth > 60) return;
        if (node is IText t)
        {
            var text = t.Data;
            words += text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            sb.Append(WebUtility.HtmlEncode(text));
            return;
        }
        if (node is not IElement e) return;
        var name = e.LocalName.ToLowerInvariant();
        if (Drop.Contains(name)) return;
        // Blocks that are mostly navigation inside the article (share bars, "related" lists) are skipped.
        if (name is "div" or "section" or "ul" or "ol" && Negative().IsMatch((e.ClassName ?? "") + " " + (e.Id ?? "")) && LinkDensity(e) > 0.3) return;
        if (!Keep.Contains(name))
        {
            // Unknown containers (div, span, section…) are unwrapped: their content stays.
            bool block = name is "div" or "section" or "header" or "main" or "article";
            if (block) sb.Append('\n');
            foreach (var c in e.ChildNodes) Write(c, sb, baseUri, ref words, depth + 1);
            if (block) sb.Append('\n');
            return;
        }
        if (name == "img")
        {
            var src = Absolute(e.GetAttribute("src") ?? e.GetAttribute("data-src") ?? FirstSrcSet(e.GetAttribute("srcset")), baseUri, allowData: false);
            if (src is null) return;
            sb.Append("<img src=\"").Append(WebUtility.HtmlEncode(src)).Append("\" alt=\"").Append(WebUtility.HtmlEncode(e.GetAttribute("alt") ?? "")).Append("\" loading=\"lazy\">");
            return;
        }
        if (name is "br" or "hr") { sb.Append('<').Append(name).Append('>'); return; }
        if (name == "picture")
        {
            var img = e.QuerySelector("img");
            if (img is not null) Write(img, sb, baseUri, ref words, depth + 1);
            return;
        }
        sb.Append('<').Append(name);
        if (name == "a" && Absolute(e.GetAttribute("href"), baseUri, allowData: false) is { } href)
            sb.Append(" href=\"").Append(WebUtility.HtmlEncode(href)).Append("\" target=\"_top\" rel=\"noopener noreferrer\"");
        if (name is "td" or "th")
        {
            if (int.TryParse(e.GetAttribute("colspan"), out var cs) && cs is > 1 and < 50) sb.Append(" colspan=\"").Append(cs).Append('"');
            if (int.TryParse(e.GetAttribute("rowspan"), out var rs) && rs is > 1 and < 50) sb.Append(" rowspan=\"").Append(rs).Append('"');
        }
        sb.Append('>');
        foreach (var c in e.ChildNodes) Write(c, sb, baseUri, ref words, depth + 1);
        sb.Append("</").Append(name).Append('>');
    }

    static string? FirstSrcSet(string? srcset) => string.IsNullOrWhiteSpace(srcset) ? null : srcset.Split(',')[0].Trim().Split(' ')[0];

    /// <summary>An absolute http(s) address, or null (javascript:, data: and the like are dropped).</summary>
    public static string? Absolute(string? href, Uri? baseUri, bool allowData)
    {
        if (string.IsNullOrWhiteSpace(href)) return null;
        href = href.Trim();
        Uri? u;
        if (!Uri.TryCreate(href, UriKind.Absolute, out u) || u.Scheme is "file")
        {
            if (baseUri is null || !Uri.TryCreate(baseUri, href, out u)) return null;
        }
        if (u.Scheme is "http" or "https") return u.AbsoluteUri;
        return allowData && u.Scheme == "data" ? href : null;
    }

    /// <summary>
    /// The reader page's style, for the overlay Arctolite puts over the page (in its own shadow root): a readable
    /// column, the browser's look (light, dark or black) and the chosen text size.
    /// </summary>
    public static string Css(bool dark, bool black, double fontPx, string accentHex) =>
        $$"""
        :host { all: initial; }
        .rv { position: fixed; inset: 0; z-index: 2147483647; overflow: auto; background: {{(black ? "#000" : dark ? "#1c1c1e" : "#f7f5ef")}}; color: {{(dark ? "#e8e8ea" : "#1c1c1e")}};
              font: {{fontPx:0}}px/1.65 Georgia, "Segoe UI", serif; -webkit-font-smoothing: antialiased; }
        .col { max-width: 720px; margin: 0 auto; padding: 72px 24px 120px; }
        .bar { position: sticky; top: 0; display: flex; gap: 8px; justify-content: flex-end; padding: 10px 14px; background: inherit; z-index: 1; }
        .bar button { font: 600 15px "Segoe UI", sans-serif; min-width: 48px; min-height: 44px; border-radius: 22px; border: 1px solid {{(dark ? "#3a3a3c" : "#d1d1d6")}};
              background: {{(dark ? "#2c2c2e" : "#fff")}}; color: inherit; cursor: pointer; padding: 0 16px; }
        .bar button:hover { border-color: {{accentHex}}; }
        .site { font: 600 14px "Segoe UI", sans-serif; color: {{accentHex}}; text-transform: uppercase; letter-spacing: .06em; }
        h1.title { font: 700 2em/1.2 "Segoe UI", sans-serif; margin: .3em 0 .2em; }
        .meta { font: 14px "Segoe UI", sans-serif; opacity: .7; margin-bottom: 2em; }
        a { color: {{accentHex}}; }
        img { max-width: 100%; height: auto; border-radius: 8px; }
        figure { margin: 1.4em 0; } figcaption { font-size: .8em; opacity: .7; }
        pre { white-space: pre-wrap; background: {{(dark ? "#2c2c2e" : "#ecebe6")}}; padding: 12px; border-radius: 8px; font-size: .85em; }
        blockquote { border-left: 3px solid {{accentHex}}; margin: 1em 0; padding-left: 1em; opacity: .9; }
        table { border-collapse: collapse; } td, th { border: 1px solid {{(dark ? "#3a3a3c" : "#d1d1d6")}}; padding: 4px 8px; }
        """;
}
