using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.News;

/// <summary>How much of the original HTML survives <see cref="HtmlSanitizer.Clean"/>.</summary>
public sealed class SanitizeOptions
{
    /// <summary>Keep style attributes and style blocks (mail newsletters need them to look right).</summary>
    public bool KeepStyles { get; init; }
    /// <summary>Keep old layout attributes (bgcolor, align, width, cellpadding…) that mail uses for tables.</summary>
    public bool KeepLayout { get; init; }
    /// <summary>Relative links and pictures are resolved against this address.</summary>
    public Uri? BaseUri { get; init; }
    /// <summary>3.19.1: rewrites the colours that survive (Mail's dark email backgrounds); null: colours kept as sent.</summary>
    public IHtmlRecolor? Recolor { get; init; }

    public static readonly SanitizeOptions Feed = new();
    public static readonly SanitizeOptions Mail = new() { KeepStyles = true, KeepLayout = true };
}

/// <summary>
/// 3.19.1: recolours the colours kept by <see cref="HtmlSanitizer.Clean"/> (style blocks and attributes, the bgcolor
/// and color layout attributes) while the HTML is written, so a message can be shown in a dark look without scripts.
/// </summary>
public interface IHtmlRecolor
{
    /// <summary>A style sheet or style attribute with its colours rewritten.</summary>
    string Css(string css);
    /// <summary>A layout attribute's value (bgcolor, color…) rewritten, or unchanged.</summary>
    string Attribute(string tag, string name, string value);
}

/// <summary>
/// Makes untrusted HTML (feed items, web pages, e-mail) safe to show: only a known set of tags and attributes is kept,
/// scripts, frames, forms, plugins and event handlers are dropped, and links can only be web, mail or embedded
/// (cid:) addresses. The viewer also runs with scripts switched off, so this is a second line of defence.
/// </summary>
public static partial class HtmlSanitizer
{
    static readonly HashSet<string> Allowed = new(StringComparer.Ordinal)
    {
        "a", "abbr", "address", "article", "aside", "b", "bdi", "bdo", "big", "blockquote", "br", "caption", "center", "cite", "code",
        "col", "colgroup", "dd", "del", "details", "dfn", "div", "dl", "dt", "em", "figcaption", "figure", "font", "footer", "h1", "h2",
        "h3", "h4", "h5", "h6", "header", "hr", "i", "img", "ins", "kbd", "li", "main", "mark", "ol", "p", "picture", "pre", "q", "s",
        "samp", "section", "small", "source", "span", "strike", "strong", "sub", "summary", "sup", "table", "tbody", "td", "tfoot",
        "th", "thead", "time", "tr", "tt", "u", "ul", "var", "wbr", "audio", "video",
    };

    /// <summary>Removed together with everything inside them.</summary>
    static readonly HashSet<string> Dropped = new(StringComparer.Ordinal)
    {
        "script", "style", "iframe", "frame", "frameset", "object", "embed", "applet", "noscript", "template", "form", "input",
        "button", "select", "textarea", "option", "head", "title", "meta", "link", "base", "svg", "math", "canvas", "dialog", "portal",
    };

    static readonly HashSet<string> CommonAttrs = new(StringComparer.Ordinal) { "title", "lang", "dir", "class", "id" };
    static readonly HashSet<string> LayoutAttrs = new(StringComparer.Ordinal)
    {
        "align", "valign", "bgcolor", "width", "height", "border", "cellpadding", "cellspacing", "color", "face", "size", "background", "dir",
    };

    static readonly Dictionary<string, string[]> TagAttrs = new(StringComparer.Ordinal)
    {
        ["a"] = new[] { "href", "name" },
        ["img"] = new[] { "src", "alt", "width", "height", "srcset" },
        ["source"] = new[] { "src", "srcset", "type", "media" },
        ["video"] = new[] { "src", "poster", "controls", "width", "height" },
        ["audio"] = new[] { "src", "controls" },
        ["td"] = new[] { "colspan", "rowspan" },
        ["th"] = new[] { "colspan", "rowspan", "scope" },
        ["col"] = new[] { "span" },
        ["colgroup"] = new[] { "span" },
        ["ol"] = new[] { "start", "type", "reversed" },
        ["li"] = new[] { "value" },
        ["blockquote"] = new[] { "cite" },
        ["q"] = new[] { "cite" },
        ["time"] = new[] { "datetime" },
        ["details"] = new[] { "open" },
    };

    static readonly HashSet<string> Empty = new(StringComparer.Ordinal) { "br", "hr", "img", "col", "source", "wbr" };

    /// <summary>Returns safe HTML for the given (possibly broken or hostile) HTML.</summary>
    public static string Clean(string? html, SanitizeOptions? options = null)
    {
        options ??= SanitizeOptions.Feed;
        var root = HtmlDom.Parse(html);
        var sb = new StringBuilder(html?.Length ?? 0);
        if (options.KeepStyles)
            foreach (var style in root.Elements("style"))
                sb.Append("<style>").Append(Recolored(CleanCss(string.Concat(style.Children.Where(c => c.IsText).Select(c => c.Text))), options)).Append("</style>");
        Write(root, sb, options);
        return sb.ToString();
    }

    /// <summary>Writes a node's children as safe HTML.</summary>
    public static void Write(HtmlNode node, StringBuilder sb, SanitizeOptions options)
    {
        foreach (var c in node.Children) WriteNode(c, sb, options);
    }

    static void WriteNode(HtmlNode n, StringBuilder sb, SanitizeOptions o)
    {
        if (n.IsText) { sb.Append(WebUtility.HtmlEncode(n.Text)); return; }
        if (Dropped.Contains(n.Tag)) return;
        if (!Allowed.Contains(n.Tag))
        {
            // Unknown wrappers (html, body, custom elements): keep what's inside.
            foreach (var c in n.Children) WriteNode(c, sb, o);
            return;
        }
        sb.Append('<').Append(n.Tag);
        foreach (var (name, value) in n.Attrs)
        {
            if (!AttrAllowed(n.Tag, name, o)) continue;
            string? v = value;
            if (name is "href" or "src" or "poster" or "cite" or "background") v = SafeUrl(value, o.BaseUri, image: name is "src" or "poster" or "background");
            else if (name == "srcset") v = SafeSrcSet(value, o.BaseUri);
            else if (name == "style") v = Recolored(CleanCss(value), o);
            else if (o.Recolor is { } rc && name is "bgcolor" or "color" or "bordercolor") v = RecoloredAttribute(rc, n.Tag, name, value);
            if (v is null) continue;
            sb.Append(' ').Append(name).Append("=\"").Append(WebUtility.HtmlEncode(v)).Append('"');
        }
        if (n.Tag == "a") sb.Append(" rel=\"noopener noreferrer\"");
        sb.Append('>');
        if (Empty.Contains(n.Tag)) return;
        foreach (var c in n.Children) WriteNode(c, sb, o);
        sb.Append("</").Append(n.Tag).Append('>');
    }

    static bool AttrAllowed(string tag, string name, SanitizeOptions o)
    {
        if (name.StartsWith("on", StringComparison.Ordinal)) return false;
        if (CommonAttrs.Contains(name)) return true;
        if (TagAttrs.TryGetValue(tag, out var list) && list.Contains(name)) return true;
        if (o.KeepStyles && name == "style") return true;
        if (o.KeepLayout && LayoutAttrs.Contains(name)) return true;
        return false;
    }

    /// <summary>A safe absolute address, or null for javascript:, vbscript:, data: (except pictures) and the like.</summary>
    public static string? SafeUrl(string? url, Uri? baseUri, bool image = false)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var u = url.Trim();
        // Browsers ignore control characters and spaces inside the scheme ("java\tscript:").
        var squashed = new string(u.Where(ch => !char.IsControl(ch) && !char.IsWhiteSpace(ch)).ToArray());
        int colon = squashed.IndexOf(':');
        int slash = squashed.IndexOfAny(new[] { '/', '?', '#' });
        if (colon > 0 && (slash < 0 || colon < slash))
        {
            var scheme = squashed[..colon].ToLowerInvariant();
            return scheme switch
            {
                "http" or "https" or "mailto" or "cid" or "tel" => u,
                "data" when image && squashed.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) && !squashed.StartsWith("data:image/svg", StringComparison.OrdinalIgnoreCase) => u,
                _ => null,
            };
        }
        if (u.StartsWith('#')) return u;
        if (baseUri is null) return u.StartsWith("//", StringComparison.Ordinal) ? "https:" + u : null;
        return Uri.TryCreate(baseUri, u, out var abs) && (abs.Scheme == Uri.UriSchemeHttp || abs.Scheme == Uri.UriSchemeHttps) ? abs.AbsoluteUri : null;
    }

    static string? SafeSrcSet(string value, Uri? baseUri)
    {
        var parts = new List<string>();
        foreach (var candidate in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = candidate.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            var url = SafeUrl(bits[0], baseUri, image: true);
            if (url is null || url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
            parts.Add(bits.Length > 1 ? url + " " + bits[1] : url);
        }
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    static string RecoloredAttribute(IHtmlRecolor rc, string tag, string name, string value)
    {
        try { return rc.Attribute(tag, name, value); }
        catch { return value; } // never lose a message over its colours
    }

    static string Recolored(string css, SanitizeOptions o)
    {
        if (o.Recolor is not { } rc) return css;
        try { return rc.Css(css); }
        catch { return css; } // never lose a message over its colours
    }

    [GeneratedRegex(@"expression\s*\(|javascript\s*:|vbscript\s*:|-moz-binding|behavior\s*:|@import", RegexOptions.IgnoreCase)] private static partial Regex BadCss();

    /// <summary>CSS without script hooks (expression(), javascript: URLs, bindings, @import).</summary>
    public static string CleanCss(string css) => BadCss().Replace(css.Replace("</", "<\\/"), "/*x*/");
}
