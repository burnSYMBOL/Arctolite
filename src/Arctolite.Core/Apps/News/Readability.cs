using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.News;

/// <summary>What <see cref="Readability.Extract"/> found on a page.</summary>
public sealed record ReadablePage(string Title, string Html, string? Byline, string? Image, int Words);

/// <summary>A feed a web page points to with &lt;link rel="alternate"&gt;.</summary>
public sealed record DiscoveredFeed(string Url, string? Title, string Type);

/// <summary>
/// Reader view: finds the main article on a web page (Readability-style scoring of paragraphs and their containers),
/// drops menus, sidebars, comments and ads, and returns clean HTML. Also reads a page's title, picture and feed links.
/// </summary>
public static partial class Readability
{
    [GeneratedRegex(@"article|body|content|entry|hentry|h-entry|main|page|pagination|post|text|blog|story|prose|markdown", RegexOptions.IgnoreCase)] private static partial Regex Positive();
    [GeneratedRegex(@"hidden|banner|combx|comment|com-|contact|foot|footer|footnote|masthead|media|meta|outbrain|promo|related|scroll|share|shoutbox|sidebar|skyscraper|sponsor|shopping|tags|tool|widget|nav|menu|social|newsletter|subscribe|cookie|popup|modal|advert|\bad\b|ads\b", RegexOptions.IgnoreCase)] private static partial Regex Negative();

    [GeneratedRegex(@"visually-?hidden|sr-only|screen-reader", RegexOptions.IgnoreCase)] private static partial Regex ScreenReaders();

    static readonly HashSet<string> Junk = new(StringComparer.Ordinal)
    {
        "script", "style", "noscript", "nav", "footer", "aside", "form", "iframe", "button", "input", "select", "textarea", "svg", "template", "dialog",
    };

    /// <summary>The readable part of a page, or null when nothing article-like was found.</summary>
    /// <param name="careful">
    /// The Mac's reader: finds the article by where most of the page's sentences are, so that stories split over several
    /// boxes stay whole, keeps boxes that hold only a picture, and leaves out text meant for screen readers only. False: as on Windows.
    /// </param>
    public static ReadablePage? Extract(string html, Uri? pageUri, bool careful = false)
    {
        var root = HtmlDom.Parse(html);
        var meta = ReadMeta(root, pageUri);
        var body = root.Elements("body").FirstOrDefault() ?? root;
        Prune(body, careful);
        var options = new SanitizeOptions { BaseUri = pageUri };
        if (careful && Densest(body) is { } dense)
        {
            CleanConditionally(dense, true);
            int count = dense.InnerText().Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            var html1 = new StringBuilder();
            HtmlSanitizer.Write(dense, html1, options);
            if (count >= 60) return new ReadablePage(meta.Title, html1.ToString(), meta.Byline, meta.Image, count);
        }

        var scores = new Dictionary<HtmlNode, double>();
        foreach (var p in body.Descendants().Where(n => n.Tag is "p" or "pre" or "td" or "blockquote" or "li").ToList())
        {
            var text = p.InnerText();
            if (text.Length < 25) continue;
            double score = 1 + text.Count(c => c == ',') + Math.Min(3, text.Length / 100.0);
            var parent = p.Parent;
            var grand = parent?.Parent;
            if (parent is not null && parent.Tag != "#root") scores[parent] = (scores.TryGetValue(parent, out var s1) ? s1 : Initial(parent)) + score;
            if (grand is not null && grand.Tag != "#root") scores[grand] = (scores.TryGetValue(grand, out var s2) ? s2 : Initial(grand)) + score / 2;
        }

        HtmlNode? best = null;
        double bestScore = 0;
        foreach (var (node, raw) in scores)
        {
            double s = raw * (1 - LinkDensity(node));
            if (s > bestScore) { bestScore = s; best = node; }
        }
        // Prefer an <article> that holds most of the text.
        var article = body.Elements("article").OrderByDescending(a => a.InnerText().Length).FirstOrDefault();
        if (article is not null && article.InnerText().Length > 500 && (best is null || !IsInside(best, article) && article.InnerText().Length > best.InnerText().Length * 0.6))
            best = article;
        if (best is null) return null;

        // Siblings that are clearly part of the article (more paragraphs split across containers).
        var parts = new List<HtmlNode> { best };
        if (best.Parent is { } bp)
        {
            foreach (var sib in bp.Children)
            {
                if (sib == best || sib.IsText) continue;
                bool add = scores.TryGetValue(sib, out var ss) && ss * (1 - LinkDensity(sib)) >= Math.Max(10, bestScore * 0.2);
                if (!add && sib.Tag == "p") { var t = sib.InnerText(); add = t.Length > 80 && LinkDensity(sib) < 0.25; }
                if (add) parts.Add(sib);
            }
            parts = bp.Children.Where(parts.Contains).ToList(); // keep document order
        }

        var sb = new StringBuilder();
        int words = 0;
        foreach (var part in parts)
        {
            CleanConditionally(part, careful);
            words += part.InnerText().Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            if (part.Tag is "p" or "pre" or "blockquote" or "ul" or "ol" or "figure" or "table") HtmlSanitizer.Write(Wrap(part), sb, options);
            else HtmlSanitizer.Write(part, sb, options);
        }
        if (words < 60) return null;
        return new ReadablePage(meta.Title, sb.ToString(), meta.Byline, meta.Image, words);
    }

    /// <summary>
    /// The smallest box with (nearly) all of the page's sentences: starting from the page, or its main article, it goes
    /// into a child for as long as one child holds most of them.
    /// </summary>
    static HtmlNode? Densest(HtmlNode body)
    {
        var words = new Dictionary<HtmlNode, int>();
        foreach (var p in body.Descendants().Where(n => n.Tag is "p" or "pre" or "blockquote" or "li"))
        {
            int length = p.InnerText().Length;
            if (length < 60 || LinkDensity(p) > 0.5) continue;
            for (var a = p; a is not null; a = a.Parent) words[a] = words.GetValueOrDefault(a) + length;
        }
        if (!words.TryGetValue(body, out int all)) return null;
        var at = body.Descendants().Where(n => n.Tag == "article" && words.GetValueOrDefault(n) > all * 0.4).MaxBy(n => words[n])
            ?? body.Descendants().Where(n => n.Tag == "main" && words.GetValueOrDefault(n) > all * 0.4).MaxBy(n => words[n]) ?? body;
        while (at.Children.Where(words.ContainsKey).MaxBy(c => words[c]) is { } child && child.Tag is not ("p" or "pre" or "blockquote" or "li") && words[child] > words[at] * 0.8) at = child;
        return at;
    }

    static HtmlNode Wrap(HtmlNode n) { var w = new HtmlNode("#root"); w.Children.Add(n); return w; }

    static bool IsInside(HtmlNode n, HtmlNode container)
    {
        for (var p = n; p is not null; p = p.Parent) if (p == container) return true;
        return false;
    }

    static double Initial(HtmlNode n)
    {
        double s = n.Tag switch
        {
            "article" => 10, "main" => 8, "div" => 5, "section" => 3, "pre" or "td" or "blockquote" => 3,
            "ol" or "ul" or "dl" or "dd" or "dt" or "li" or "form" => -3,
            "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "th" => -5,
            _ => 0,
        };
        var cls = (n.Attr("class") ?? "") + " " + (n.Attr("id") ?? "");
        if (cls.Trim().Length > 0)
        {
            if (Negative().IsMatch(cls)) s -= 25;
            if (Positive().IsMatch(cls)) s += 25;
        }
        return s;
    }

    static double LinkDensity(HtmlNode n)
    {
        int total = n.InnerText().Length;
        if (total == 0) return 1;
        int links = n.Elements("a").Sum(a => a.InnerText().Length);
        return Math.Min(1, links / (double)total);
    }

    /// <summary>Drops scripts, navigation, hidden bits and obvious sidebars/comment blocks.</summary>
    static void Prune(HtmlNode n, bool careful = false)
    {
        for (int i = n.Children.Count - 1; i >= 0; i--)
        {
            var c = n.Children[i];
            if (c.IsText) continue;
            var cls = (c.Attr("class") ?? "") + " " + (c.Attr("id") ?? "") + " " + (c.Attr("role") ?? "");
            bool hidden = c.Attrs.ContainsKey("hidden") || (c.Attr("style") ?? "").Replace(" ", "").Contains("display:none", StringComparison.OrdinalIgnoreCase) || c.Attr("aria-hidden") == "true";
            bool sidebar = c.Tag is "div" or "section" or "ul" or "header" && cls.Trim().Length > 0 && Negative().IsMatch(cls) && !Positive().IsMatch(cls);
            if (careful)
            {
                // A page's outer box may be named after its sidebar, and picture boxes are often called "media".
                if (sidebar) sidebar = Negative().Matches(cls).Any(m => !m.Value.Equals("media", StringComparison.OrdinalIgnoreCase)) && !c.Elements("article").Concat(c.Elements("main")).Any();
                hidden |= c.Tag is "span" or "div" or "p" && ScreenReaders().IsMatch(cls);
            }
            if (Junk.Contains(c.Tag) || hidden || sidebar || c.Attr("role") is "navigation" or "complementary" or "banner" or "contentinfo")
            {
                n.Children.RemoveAt(i);
                continue;
            }
            Prune(c, careful);
        }
    }

    /// <summary>Inside the chosen article: drops link lists and short blocks that are mostly links (share bars, "read more").</summary>
    static void CleanConditionally(HtmlNode n, bool keepPictures)
    {
        for (int i = n.Children.Count - 1; i >= 0; i--)
        {
            var c = n.Children[i];
            if (c.IsText) continue;
            if (c.Tag is "div" or "section" or "ul" or "ol" or "table" or "header")
            {
                var text = c.InnerText();
                int imgs = c.Elements("img").Count();
                double ld = LinkDensity(c);
                if (keepPictures && imgs > 0 && text.Length < 25 && Initial(c) >= 0) continue;
                if ((text.Length < 25 && imgs == 0) || (ld > 0.5 && text.Length < 400) || (ld > 0.33 && Initial(c) < 0))
                {
                    n.Children.RemoveAt(i);
                    continue;
                }
            }
            CleanConditionally(c, keepPictures);
        }
    }

    /// <summary>A page's title, author and share picture (og:/twitter: tags) and its feed links.</summary>
    public static (string Title, string? Byline, string? Image, List<DiscoveredFeed> Feeds, string? Icon) ReadMeta(HtmlNode root, Uri? pageUri)
    {
        string? Meta(params string[] names)
        {
            foreach (var name in names)
                foreach (var m in root.Elements("meta"))
                    if (string.Equals(m.Attr("property") ?? m.Attr("name"), name, StringComparison.OrdinalIgnoreCase) && m.Attr("content") is { Length: > 0 } c)
                        return c.Trim();
            return null;
        }
        var title = Meta("og:title", "twitter:title") ?? (root.Elements("title").FirstOrDefault() is { } tt ? string.Concat(tt.Children.Where(c => c.IsText).Select(c => c.Text)) : null) ?? root.Elements("h1").FirstOrDefault()?.InnerText() ?? "";
        var image = Meta("og:image", "og:image:url", "twitter:image", "twitter:image:src");
        if (image is not null) image = HtmlSanitizer.SafeUrl(image, pageUri, image: true);
        var byline = Meta("author", "article:author", "twitter:creator");
        if (byline is not null && byline.StartsWith("http", StringComparison.OrdinalIgnoreCase)) byline = null;

        var feeds = new List<DiscoveredFeed>();
        string? icon = null;
        foreach (var link in root.Elements("link"))
        {
            var rel = (link.Attr("rel") ?? "").ToLowerInvariant();
            var href = link.Attr("href");
            if (href is null) continue;
            var type = (link.Attr("type") ?? "").ToLowerInvariant();
            if (rel.Split(' ').Contains("alternate") && type is "application/rss+xml" or "application/atom+xml" or "application/feed+json" or "application/json" or "application/rdf+xml" or "text/xml" or "application/xml")
            {
                if (type is "application/json" or "text/xml" or "application/xml" && !Regex.IsMatch(href, "feed|rss|atom|xml|json", RegexOptions.IgnoreCase)) continue;
                var url = HtmlSanitizer.SafeUrl(href, pageUri);
                if (url is not null && !feeds.Any(f => f.Url == url) && !url.Contains("/comments/feed", StringComparison.OrdinalIgnoreCase))
                    feeds.Add(new DiscoveredFeed(url, link.Attr("title"), type));
            }
            else if (icon is null && rel.Split(' ').Contains("icon") || rel == "apple-touch-icon")
                icon = HtmlSanitizer.SafeUrl(href, pageUri, image: true) ?? icon;
        }
        return (HtmlText.Collapse(title), byline, image, feeds, icon);
    }

    /// <summary>Feed links on a page, most likely first (the site's main feed before comment feeds).</summary>
    public static List<DiscoveredFeed> DiscoverFeeds(string html, Uri pageUri) => ReadMeta(HtmlDom.Parse(html), pageUri).Feeds;

    /// <summary>Usual feed addresses to try when a page doesn't list its feed.</summary>
    public static IEnumerable<string> GuessFeedUrls(Uri site)
    {
        var root = new Uri(site.GetLeftPart(UriPartial.Authority) + "/");
        foreach (var path in new[] { "feed", "rss", "feed.xml", "rss.xml", "atom.xml", "index.xml", "feeds/posts/default", "feed.json" })
            yield return new Uri(root, path).AbsoluteUri;
    }
}
