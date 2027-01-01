using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.News;

/// <summary>
/// One element or piece of text in a forgiving HTML tree. Used to clean up mail and feed HTML, find the readable part
/// of a web page and read a page's meta tags. It isn't a full browser parser, but it copes with the usual broken
/// markup (unclosed paragraphs and list items, stray closing tags, unquoted attributes).
/// </summary>
public sealed class HtmlNode
{
    /// <summary>Lower-case tag name, "#text" for text, "#root" for the document itself.</summary>
    public string Tag { get; }
    /// <summary>Decoded text (only for "#text" nodes; raw for script and style contents).</summary>
    public string Text { get; set; } = "";
    public Dictionary<string, string> Attrs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<HtmlNode> Children { get; } = new();
    public HtmlNode? Parent { get; set; }

    public HtmlNode(string tag) => Tag = tag;

    public bool IsText => Tag == "#text";
    public string? Attr(string name) => Attrs.TryGetValue(name, out var v) ? v : null;

    public void Add(HtmlNode child) { child.Parent = this; Children.Add(child); }

    /// <summary>Every element below this one, depth first.</summary>
    public IEnumerable<HtmlNode> Descendants()
    {
        var stack = new Stack<HtmlNode>();
        for (int i = Children.Count - 1; i >= 0; i--) stack.Push(Children[i]);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;
            for (int i = n.Children.Count - 1; i >= 0; i--) stack.Push(n.Children[i]);
        }
    }

    public IEnumerable<HtmlNode> Elements(string tag) => Descendants().Where(n => n.Tag == tag);

    /// <summary>The visible text below this node with whitespace collapsed (scripts and styles left out).</summary>
    public string InnerText()
    {
        var sb = new StringBuilder();
        AppendText(this, sb);
        return HtmlText.Collapse(sb.ToString());
    }

    static void AppendText(HtmlNode n, StringBuilder sb)
    {
        if (n.IsText) { sb.Append(n.Text); return; }
        if (n.Tag is "script" or "style" or "template" or "noscript" or "head" or "title") return;
        if (HtmlDom.IsBlock(n.Tag) || n.Tag == "br") sb.Append(' ');
        foreach (var c in n.Children) AppendText(c, sb);
        if (HtmlDom.IsBlock(n.Tag)) sb.Append(' ');
    }
}

/// <summary>Turns HTML text into an <see cref="HtmlNode"/> tree.</summary>
public static partial class HtmlDom
{
    static readonly HashSet<string> Void = new(StringComparer.Ordinal)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr", "param", "keygen",
    };

    static readonly HashSet<string> RawText = new(StringComparer.Ordinal) { "script", "style", "textarea", "title", "xmp", "noembed" };

    static readonly HashSet<string> Blocks = new(StringComparer.Ordinal)
    {
        "address", "article", "aside", "blockquote", "body", "center", "dd", "details", "dialog", "dir", "div", "dl", "dt", "fieldset",
        "figcaption", "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hgroup", "hr", "html", "li", "main",
        "menu", "nav", "ol", "p", "pre", "section", "summary", "table", "tbody", "td", "tfoot", "th", "thead", "tr", "ul",
    };

    /// <summary>
    /// How deep elements may be nested; deeper ones become siblings (browsers do the same at 512). Without a limit,
    /// hostile HTML with thousands of nested tags could overflow the stack of whoever walks the tree. The Mac's News sets it.
    /// </summary>
    public static int MaxDepth { get; set; } = int.MaxValue;

    /// <summary>Block-level elements (a paragraph ends before them).</summary>
    public static bool IsBlock(string tag) => Blocks.Contains(tag);

    [GeneratedRegex(@"\G<!--.*?(-->|$)", RegexOptions.Singleline)] private static partial Regex CommentRx();
    [GeneratedRegex(@"\G<!\[CDATA\[(.*?)(\]\]>|$)", RegexOptions.Singleline)] private static partial Regex CDataRx();
    [GeneratedRegex(@"\G<[!?][^>]*>?", RegexOptions.Singleline)] private static partial Regex DeclRx();
    [GeneratedRegex(@"\G</\s*([a-zA-Z][a-zA-Z0-9:-]*)[^>]*>?", RegexOptions.Singleline)] private static partial Regex CloseRx();
    [GeneratedRegex(@"\G<([a-zA-Z][a-zA-Z0-9:-]*)((?:[^>""']|""[^""]*""|'[^']*')*?)(/?)>", RegexOptions.Singleline)] private static partial Regex OpenRx();
    [GeneratedRegex(@"([^\s""'=<>`/]+)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'>]+)))?", RegexOptions.Singleline)] private static partial Regex AttrRx();

    /// <summary>Parses HTML (a whole page or a fragment). Never throws.</summary>
    public static HtmlNode Parse(string? html)
    {
        var root = new HtmlNode("#root");
        if (string.IsNullOrEmpty(html)) return root;
        var open = new List<HtmlNode> { root };
        HtmlNode Current() => open[^1];
        var text = new StringBuilder();

        void FlushText()
        {
            if (text.Length == 0) return;
            Current().Add(new HtmlNode("#text") { Text = WebUtility.HtmlDecode(text.ToString()) });
            text.Clear();
        }

        void CloseTo(int index)
        {
            if (index <= 0) return;
            open.RemoveRange(index, open.Count - index);
        }

        int FindOpen(string tag, params string[] stopAt)
        {
            for (int i = open.Count - 1; i > 0; i--)
            {
                if (open[i].Tag == tag) return i;
                if (stopAt.Contains(open[i].Tag)) return -1;
            }
            return -1;
        }

        int pos = 0;
        while (pos < html.Length)
        {
            int lt = html.IndexOf('<', pos);
            if (lt < 0) { text.Append(html, pos, html.Length - pos); break; }
            if (lt > pos) text.Append(html, pos, lt - pos);
            pos = lt;
            Match m;
            if ((m = CommentRx().Match(html, pos)).Success && m.Index == pos) { pos += m.Length; continue; }
            if ((m = CDataRx().Match(html, pos)).Success && m.Index == pos)
            {
                FlushText();
                Current().Add(new HtmlNode("#text") { Text = m.Groups[1].Value });
                pos += m.Length;
                continue;
            }
            if ((m = DeclRx().Match(html, pos)).Success && m.Index == pos) { pos += m.Length; continue; }
            if ((m = CloseRx().Match(html, pos)).Success && m.Index == pos)
            {
                FlushText();
                var tag = m.Groups[1].Value.ToLowerInvariant();
                int idx = tag switch
                {
                    "li" => FindOpen("li", "ul", "ol"),
                    "td" or "th" => FindOpen(tag, "table"),
                    "tr" => FindOpen("tr", "table"),
                    _ => FindOpen(tag),
                };
                if (idx > 0) CloseTo(idx);
                else if (tag == "p") Current().Add(new HtmlNode("p")); // a stray </p> is an empty paragraph in browsers
                pos += m.Length;
                continue;
            }
            if ((m = OpenRx().Match(html, pos)).Success && m.Index == pos)
            {
                FlushText();
                var tag = m.Groups[1].Value.ToLowerInvariant();
                var node = new HtmlNode(tag);
                foreach (Match a in AttrRx().Matches(m.Groups[2].Value))
                {
                    var name = a.Groups[1].Value.ToLowerInvariant();
                    var value = a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Success ? a.Groups[3].Value : a.Groups[4].Success ? a.Groups[4].Value : "";
                    node.Attrs.TryAdd(name, WebUtility.HtmlDecode(value));
                }
                // Implied end tags.
                if (Blocks.Contains(tag) && FindOpen("p", "div", "td", "th", "li", "blockquote", "section", "article") is var pi and > 0) CloseTo(pi);
                if (tag == "li" && FindOpen("li", "ul", "ol") is var li and > 0) CloseTo(li);
                if (tag is "dt" or "dd" && (FindOpen("dt", "dl") is var dt and > 0 ? dt : FindOpen("dd", "dl")) is var dd and > 0) CloseTo(dd);
                if (tag is "td" or "th" && (FindOpen("td", "tr", "table") is var td and > 0 ? td : FindOpen("th", "tr", "table")) is var th and > 0) CloseTo(th);
                if (tag == "tr" && FindOpen("tr", "table") is var tr and > 0) CloseTo(tr);
                if (tag == "option" && FindOpen("option", "select") is var op and > 0) CloseTo(op);
                Current().Add(node);
                pos += m.Length;
                if (RawText.Contains(tag))
                {
                    int end = html.IndexOf("</" + tag, pos, StringComparison.OrdinalIgnoreCase);
                    if (end < 0) end = html.Length;
                    var raw = html[pos..end];
                    node.Add(new HtmlNode("#text") { Text = tag is "title" or "textarea" ? WebUtility.HtmlDecode(raw) : raw });
                    pos = end;
                    int close = html.IndexOf('>', pos);
                    pos = close < 0 ? html.Length : close + 1;
                    continue;
                }
                if (!Void.Contains(tag) && m.Groups[3].Value != "/" && open.Count < MaxDepth) open.Add(node);
                continue;
            }
            // A lone "<" that isn't a tag.
            text.Append('<');
            pos++;
        }
        FlushText();
        return root;
    }
}

/// <summary>Small text helpers for HTML.</summary>
public static partial class HtmlText
{
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    /// <summary>Whitespace runs become one space; trimmed.</summary>
    public static string Collapse(string s) => Spaces().Replace(s, " ").Trim();

    /// <summary>Plain text of an HTML fragment (for previews and search), cut to <paramref name="max"/> characters.</summary>
    public static string ToPlain(string? html, int max = int.MaxValue)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        string text = html.IndexOf('<') < 0 && html.IndexOf('&') < 0 ? Collapse(html) : HtmlDom.Parse(html).InnerText();
        return text.Length <= max ? text : text[..max].TrimEnd() + "…";
    }

    /// <summary>Escapes text for HTML.</summary>
    public static string Escape(string? s) => WebUtility.HtmlEncode(s ?? "");

    /// <summary>Plain text as HTML paragraphs (blank lines split paragraphs, single newlines become line breaks, links clickable).</summary>
    public static string PlainToHtml(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder();
        foreach (var para in Regex.Split(text.Replace("\r\n", "\n"), @"\n{2,}"))
        {
            if (para.Trim().Length == 0) continue;
            sb.Append("<p>");
            sb.Append(Linkify(Escape(para)).Replace("\n", "<br>"));
            sb.Append("</p>");
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"\bhttps?://[^\s<>""']+[^\s<>""'.,;:!?)\]]", RegexOptions.IgnoreCase)] private static partial Regex UrlRx();

    /// <summary>Wraps web addresses in already-escaped text in links.</summary>
    public static string Linkify(string escaped) => UrlRx().Replace(escaped, m => $"<a href=\"{m.Value}\">{m.Value}</a>");
}
