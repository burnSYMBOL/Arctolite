using System.Net;
using System.Text;

namespace Arctolite.Core.Apps.Bible;

// NO UI here: compiled into the tests.

/// <summary>One piece of an (X)HTML document: a start tag (with its attributes), an end tag, or text.</summary>
internal sealed record HtmlToken(HtmlTokenKind Kind, string Name, IReadOnlyDictionary<string, string> Attributes, string Text, bool SelfClosing)
{
    public string Attr(string name) => Attributes.TryGetValue(name, out var v) ? v : "";
}

internal enum HtmlTokenKind { Start, End, Text }

/// <summary>
/// A forgiving tokenizer for the XHTML inside EPUBs. Publisher files are meant to be well-formed XML but often use
/// HTML entities (&amp;nbsp;, &amp;mdash;) an XML parser rejects without the DTD, so this reads tags and text the way
/// a browser would: comments, CDATA, doctype and processing instructions are skipped, entities decoded, element
/// names lower-cased (a namespace prefix is kept on attributes: "epub:type").
/// </summary>
internal static class HtmlLite
{
    static readonly HashSet<string> Void = new(StringComparer.Ordinal) { "br", "hr", "img", "meta", "link", "input", "col", "area", "base", "wbr", "source", "param", "embed" };

    public static IEnumerable<HtmlToken> Tokenize(string html)
    {
        int i = 0, n = html.Length;
        var text = new StringBuilder();
        var empty = new Dictionary<string, string>();
        while (i < n)
        {
            int lt = html.IndexOf('<', i);
            if (lt < 0) lt = n;
            if (lt > i) text.Append(html, i, lt - i);
            if (lt >= n) break;
            // Comments, CDATA, doctype, processing instructions.
            if (string.CompareOrdinal(html, lt, "<!--", 0, 4) == 0)
            {
                int end = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                i = end < 0 ? n : end + 3;
                continue;
            }
            if (string.CompareOrdinal(html, lt, "<![CDATA[", 0, 9) == 0)
            {
                int end = html.IndexOf("]]>", lt + 9, StringComparison.Ordinal);
                text.Append(html, lt + 9, (end < 0 ? n : end) - lt - 9);
                i = end < 0 ? n : end + 3;
                continue;
            }
            if (lt + 1 < n && (html[lt + 1] == '!' || html[lt + 1] == '?'))
            {
                int end = html.IndexOf('>', lt + 1);
                i = end < 0 ? n : end + 1;
                continue;
            }
            bool closing = lt + 1 < n && html[lt + 1] == '/';
            int p = lt + (closing ? 2 : 1);
            int nameStart = p;
            while (p < n && (char.IsLetterOrDigit(html[p]) || html[p] is ':' or '-' or '_' or '.')) p++;
            if (p == nameStart) { text.Append('<'); i = lt + 1; continue; } // a bare "<" in text
            if (text.Length > 0) { yield return new HtmlToken(HtmlTokenKind.Text, "", empty, WebUtility.HtmlDecode(text.ToString()), false); text.Clear(); }
            var name = html[nameStart..p].ToLowerInvariant();
            int colon = name.IndexOf(':');
            if (colon >= 0) name = name[(colon + 1)..]; // "xhtml:p" → "p"
            var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
            bool self = false;
            while (p < n && html[p] != '>')
            {
                char c = html[p];
                if (c == '/' ) { self = true; p++; continue; }
                if (char.IsWhiteSpace(c)) { p++; continue; }
                int an = p;
                while (p < n && !char.IsWhiteSpace(html[p]) && html[p] is not '=' and not '>' and not '/') p++;
                var aname = html[an..p].ToLowerInvariant();
                if (aname.Length == 0) { p++; continue; }
                while (p < n && char.IsWhiteSpace(html[p])) p++;
                string value = "";
                if (p < n && html[p] == '=')
                {
                    p++;
                    while (p < n && char.IsWhiteSpace(html[p])) p++;
                    if (p < n && html[p] is '"' or '\'')
                    {
                        char q = html[p++];
                        int ve = html.IndexOf(q, p);
                        if (ve < 0) ve = n;
                        value = html[p..ve];
                        p = Math.Min(n, ve + 1);
                    }
                    else
                    {
                        int vs = p;
                        while (p < n && !char.IsWhiteSpace(html[p]) && html[p] != '>') p++;
                        value = html[vs..p];
                    }
                }
                self = false;
                attrs[aname] = WebUtility.HtmlDecode(value);
            }
            i = Math.Min(n, p + 1);
            if (closing) yield return new HtmlToken(HtmlTokenKind.End, name, empty, "", false);
            else
            {
                bool isVoid = self || Void.Contains(name);
                yield return new HtmlToken(HtmlTokenKind.Start, name, attrs, "", isVoid);
                // Script and style bodies aren't markup.
                if (!isVoid && name is "script" or "style")
                {
                    int end = html.IndexOf("</" + name, i, StringComparison.OrdinalIgnoreCase);
                    i = end < 0 ? n : end;
                }
            }
        }
        if (text.Length > 0) yield return new HtmlToken(HtmlTokenKind.Text, "", empty, WebUtility.HtmlDecode(text.ToString()), false);
    }

    /// <summary>The text of a fragment of markup (tags removed, entities decoded, spaces collapsed).</summary>
    public static string PlainText(string html)
    {
        var sb = new StringBuilder();
        foreach (var t in Tokenize(html)) if (t.Kind == HtmlTokenKind.Text) sb.Append(t.Text);
        return Collapse(sb.ToString());
    }

    public static string Collapse(string s)
    {
        var sb = new StringBuilder(s.Length);
        bool space = false;
        foreach (var c in s)
        {
            if (char.IsWhiteSpace(c)) { space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(c);
        }
        return sb.ToString();
    }
}
