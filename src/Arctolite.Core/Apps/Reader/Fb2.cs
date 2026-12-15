using System.IO.Compression;
using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Arctolite.Core.Apps.Reader;

// NO UI here: compiled into the tests.

/// <summary>A chapter of a converted book (FB2, MOBI): its title for Contents, its depth and its HTML body.</summary>
public sealed record BookPart(string Title, string Html);

/// <summary>A heading inside a part, for Contents (<paramref name="Anchor"/> is the element id).</summary>
public sealed record BookHeading(string Title, int Depth, int Part, string Anchor);

/// <summary>
/// A FictionBook 2 book (.fb2, or .fb2.zip / .fbz) turned into HTML parts for the ePub pipeline: each top-level
/// section of the main body becomes a part, the notes body one more, pictures (base64 &lt;binary&gt;) become files.
/// </summary>
public sealed class Fb2Book
{
    static readonly XNamespace L = "http://www.w3.org/1999/xlink";

    static Fb2Book() { try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { } }

    public string Title { get; private set; } = "";
    public string Author { get; private set; } = "";
    public string Language { get; private set; } = "";
    public List<BookPart> Parts { get; } = new();
    public List<BookHeading> Headings { get; } = new();
    /// <summary>Pictures by id ("cover.jpg"), with their content type.</summary>
    public Dictionary<string, (byte[] Data, string Type)> Images { get; } = new(StringComparer.Ordinal);
    public string? CoverId { get; private set; }

    /// <summary>The file name a picture is written as (ids can contain anything).</summary>
    public static string ImageFile(string id, string type)
    {
        var safe = new string(id.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray());
        var ext = type switch { "image/png" => ".png", "image/gif" => ".gif", "image/webp" => ".webp", _ => ".jpg" };
        if (!safe.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) safe += ext;
        return "img/" + safe;
    }

    public static Fb2Book Open(string path)
    {
        var bytes = File.ReadAllBytes(path);
        // .fb2.zip / .fbz: the first .fb2 inside.
        if (bytes.Length > 4 && bytes[0] == 'P' && bytes[1] == 'K')
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            var e = zip.Entries.FirstOrDefault(x => x.FullName.EndsWith(".fb2", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException("There's no .fb2 book in this zip.");
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            bytes = ms.ToArray();
        }
        return Read(bytes);
    }

    public static Fb2Book Read(byte[] xml)
    {
        XDocument doc;
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        try
        {
            using var r = XmlReader.Create(new MemoryStream(xml), settings);
            doc = XDocument.Load(r);
        }
        catch (XmlException)
        {
            // Some FB2 files use HTML entities (&nbsp;) that XML doesn't know.
            var text = Encoding.UTF8.GetString(xml);
            text = System.Text.RegularExpressions.Regex.Replace(text, @"&(?!(amp|lt|gt|quot|apos|#\d+|#x[0-9a-fA-F]+);)(\w+);", m =>
            {
                var d = WebUtility.HtmlDecode(m.Value);
                return d == m.Value ? "" : "&#" + char.ConvertToUtf32(d, 0) + ";";
            });
            using var r = XmlReader.Create(new StringReader(text), settings);
            doc = XDocument.Load(r);
        }
        var root = doc.Root ?? throw new InvalidDataException("This FB2 book is empty.");
        if (root.Name.LocalName != "FictionBook") throw new InvalidDataException("This isn't a FictionBook (FB2) file.");
        var book = new Fb2Book();
        XElement? El(XElement? e, string name) => e?.Elements().FirstOrDefault(x => x.Name.LocalName == name);
        IEnumerable<XElement> Els(XElement? e, string name) => e?.Elements().Where(x => x.Name.LocalName == name) ?? Enumerable.Empty<XElement>();

        var title = El(El(root, "description"), "title-info");
        book.Title = Clean(El(title, "book-title")?.Value ?? "");
        book.Language = Clean(El(title, "lang")?.Value ?? "");
        book.Author = string.Join(", ", Els(title, "author").Select(a =>
            Clean(string.Join(" ", new[] { "first-name", "middle-name", "last-name" }.Select(n => El(a, n)?.Value ?? "").Where(v => v.Trim().Length > 0)))
            is { Length: > 0 } n ? n : Clean(El(a, "nickname")?.Value ?? "")).Where(n => n.Length > 0));
        var coverHref = El(El(title, "coverpage"), "image")?.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value;
        if (coverHref is not null && coverHref.StartsWith('#')) book.CoverId = coverHref[1..];

        foreach (var bin in Els(root, "binary"))
        {
            var id = bin.Attribute("id")?.Value;
            if (string.IsNullOrEmpty(id)) continue;
            try { book.Images[id] = (Convert.FromBase64String(bin.Value.Trim()), bin.Attribute("content-type")?.Value ?? "image/jpeg"); }
            catch (FormatException) { }
        }

        var conv = new Converter(book);
        var bodies = Els(root, "body").ToList();
        foreach (var body in bodies)
        {
            bool notes = string.Equals(body.Attribute("name")?.Value, "notes", StringComparison.OrdinalIgnoreCase) || string.Equals(body.Attribute("name")?.Value, "comments", StringComparison.OrdinalIgnoreCase);
            if (notes)
            {
                conv.StartPart();
                var t = El(body, "title") is { } bt ? Clean(bt.Value) : "Notes";
                conv.Heading(t.Length > 0 ? t : "Notes", 0, "h1");
                foreach (var e in body.Elements().Where(x => x.Name.LocalName != "title")) conv.Block(e, 1);
                conv.EndPart(t.Length > 0 ? t : "Notes");
                continue;
            }
            // Text before the first section (the body's title, epigraphs, a picture) goes with the first part.
            var sections = Els(body, "section").ToList();
            conv.StartPart();
            foreach (var e in body.Elements().TakeWhile(x => x.Name.LocalName != "section")) conv.Block(e, 0);
            if (sections.Count == 0) { conv.EndPart(book.Title); continue; }
            bool first = true;
            foreach (var sec in sections)
            {
                if (!first) conv.StartPart();
                first = false;
                var name = conv.Section(sec, 0);
                conv.EndPart(name);
            }
        }
        if (book.Parts.Count == 0) book.Parts.Add(new BookPart(book.Title, "<p></p>"));
        if (book.Title.Length == 0) book.Title = "Untitled";
        return book;
    }

    static string Clean(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
    static string Enc(string s) => WebUtility.HtmlEncode(s);

    sealed class Converter
    {
        readonly Fb2Book _book;
        readonly StringBuilder _sb = new();
        int _ids;
        public Converter(Fb2Book book) => _book = book;

        public void StartPart() => _sb.Clear();

        public void EndPart(string title)
        {
            if (_sb.Length == 0) return;
            _book.Parts.Add(new BookPart(title.Length > 0 ? title : $"Part {_book.Parts.Count + 1}", _sb.ToString()));
            _sb.Clear();
        }

        public void Heading(string text, int depth, string tag)
        {
            var id = "h" + ++_ids;
            _book.Headings.Add(new BookHeading(text, depth, _book.Parts.Count, id));
            _sb.Append('<').Append(tag).Append(" id=\"").Append(id).Append("\">").Append(Enc(text)).Append("</").Append(tag).Append(">\n");
        }

        /// <summary>A section: its title as a heading (h1 at the top, then h2, h3…), then its contents. Returns the title.</summary>
        public string Section(XElement sec, int depth)
        {
            string name = "";
            Id(sec);
            foreach (var e in sec.Elements())
            {
                if (e.Name.LocalName == "title")
                {
                    var ps = e.Elements().Where(x => x.Name.LocalName == "p" && Clean(x.Value).Length > 0).ToList();
                    var lines = ps.Select(x => Clean(x.Value)).ToList();
                    name = lines.Count > 0 ? string.Join(" — ", lines) : Clean(e.Value);
                    var id = "h" + ++_ids;
                    _book.Headings.Add(new BookHeading(name, depth, _book.Parts.Count, id));
                    var tag = "h" + Math.Min(6, depth + 1);
                    _sb.Append('<').Append(tag).Append(" id=\"").Append(id).Append("\" class=\"title\">");
                    for (int i = 0; i < lines.Count; i++) { if (i > 0) _sb.Append("<br/>"); _sb.Append(Inline(ps[i])); }
                    if (lines.Count == 0) _sb.Append(Enc(name));
                    _sb.Append("</").Append(tag).Append(">\n");
                }
                else if (e.Name.LocalName == "section") Section(e, depth + 1);
                else Block(e, depth);
            }
            return name;
        }

        void Id(XElement e)
        {
            if (e.Attribute("id")?.Value is { Length: > 0 } id) _sb.Append("<a id=\"").Append(Enc(id)).Append("\"></a>");
        }

        public void Block(XElement e, int depth)
        {
            switch (e.Name.LocalName)
            {
                case "p": _sb.Append("<p").Append(IdAttr(e)).Append('>').Append(Inline(e)).Append("</p>\n"); break;
                case "subtitle": _sb.Append("<p class=\"subtitle\"").Append(IdAttr(e)).Append("><b>").Append(Inline(e)).Append("</b></p>\n"); break;
                case "empty-line": _sb.Append("<p>&#160;</p>\n"); break;
                case "image": _sb.Append("<div class=\"image\">").Append(Image(e)).Append("</div>\n"); break;
                case "title": _sb.Append("<h").Append(Math.Min(6, depth + 1)).Append('>').Append(string.Join("<br/>", e.Elements().Select(Inline))).Append("</h").Append(Math.Min(6, depth + 1)).Append(">\n"); break;
                case "epigraph": Wrap(e, "blockquote class=\"epigraph\"", "blockquote", depth); break;
                case "cite": Wrap(e, "blockquote", "blockquote", depth); break;
                case "annotation": Wrap(e, "div class=\"annotation\"", "div", depth); break;
                case "poem": Wrap(e, "div class=\"poem\"", "div", depth); break;
                case "stanza": Wrap(e, "div class=\"stanza\" style=\"margin:1em 0\"", "div", depth); break;
                case "v": _sb.Append("<p class=\"v\" style=\"margin:0;text-indent:0\">").Append(Inline(e)).Append("</p>\n"); break;
                case "text-author": _sb.Append("<p class=\"text-author\" style=\"text-align:right\"><i>").Append(Inline(e)).Append("</i></p>\n"); break;
                case "date": _sb.Append("<p class=\"date\"><i>").Append(Inline(e)).Append("</i></p>\n"); break;
                case "table": Table(e); break;
                case "section": Section(e, depth + 1); break;
                default: if (e.Value.Trim().Length > 0) _sb.Append("<p>").Append(Inline(e)).Append("</p>\n"); break;
            }
        }

        void Wrap(XElement e, string open, string close, int depth)
        {
            _sb.Append('<').Append(open).Append(IdAttr(e)).Append(">\n");
            foreach (var c in e.Elements()) Block(c, depth);
            _sb.Append("</").Append(close).Append(">\n");
        }

        void Table(XElement t)
        {
            _sb.Append("<table>\n");
            foreach (var tr in t.Elements().Where(x => x.Name.LocalName == "tr"))
            {
                _sb.Append("<tr>");
                foreach (var td in tr.Elements())
                {
                    var tag = td.Name.LocalName == "th" ? "th" : "td";
                    _sb.Append('<').Append(tag).Append('>').Append(Inline(td)).Append("</").Append(tag).Append('>');
                }
                _sb.Append("</tr>\n");
            }
            _sb.Append("</table>\n");
        }

        static string IdAttr(XElement e) => e.Attribute("id")?.Value is { Length: > 0 } id ? " id=\"" + Enc(id) + "\"" : "";

        string Image(XElement e)
        {
            var href = e.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value ?? "";
            if (!href.StartsWith('#') || !_book.Images.TryGetValue(href[1..], out var img)) return "";
            var alt = e.Attribute("alt")?.Value ?? "";
            return "<img src=\"" + ImageFile(href[1..], img.Type) + "\" alt=\"" + Enc(alt) + "\"/>";
        }

        string Inline(XElement e)
        {
            var sb = new StringBuilder();
            foreach (var n in e.Nodes())
            {
                if (n is XText t) { sb.Append(Enc(t.Value)); continue; }
                if (n is not XElement c) continue;
                var inner = Inline(c);
                switch (c.Name.LocalName)
                {
                    case "emphasis": sb.Append("<em>").Append(inner).Append("</em>"); break;
                    case "strong": sb.Append("<strong>").Append(inner).Append("</strong>"); break;
                    case "strikethrough": sb.Append("<s>").Append(inner).Append("</s>"); break;
                    case "sub": sb.Append("<sub>").Append(inner).Append("</sub>"); break;
                    case "sup": sb.Append("<sup>").Append(inner).Append("</sup>"); break;
                    case "code": sb.Append("<code>").Append(inner).Append("</code>"); break;
                    case "image": sb.Append(Image(c)); break;
                    case "a":
                        {
                            var href = c.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value ?? "";
                            bool note = string.Equals(c.Attribute("type")?.Value, "note", StringComparison.OrdinalIgnoreCase);
                            // Links inside the book are fixed up to the right part once every part is known.
                            sb.Append("<a href=\"").Append(Enc(href)).Append('"').Append(note ? " class=\"note\"" : "").Append('>')
                              .Append(note ? "<sup>" + inner + "</sup>" : inner).Append("</a>");
                            break;
                        }
                    default: sb.Append(inner); break;
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Links inside the book ("#note1") point at the part the id is in ("part-0012.html#note1"); call with the file
    /// name each part is written as.
    /// </summary>
    public List<string> LinkedParts(Func<int, string> fileOf) => BookLinks.Fix(Parts.Select(p => p.Html).ToList(), fileOf);
}

/// <summary>Links between parts of a converted book.</summary>
public static class BookLinks
{
    /// <summary>"#id" links to an id in another part become "part-0012.html#id" (call with each part's file name).</summary>
    public static List<string> Fix(IReadOnlyList<string> parts, Func<int, string> fileOf)
    {
        var Parts = parts.Select(h => new BookPart("", h)).ToList();
        var where = new Dictionary<string, int>(StringComparer.Ordinal);
        var idRx = new System.Text.RegularExpressions.Regex("\\sid=\"([^\"]+)\"");
        for (int i = 0; i < Parts.Count; i++)
            foreach (System.Text.RegularExpressions.Match m in idRx.Matches(Parts[i].Html)) where.TryAdd(WebUtility.HtmlDecode(m.Groups[1].Value), i);
        var hrefRx = new System.Text.RegularExpressions.Regex("href=\"#([^\"]+)\"");
        return Parts.Select((p, i) => hrefRx.Replace(p.Html, m =>
        {
            var id = WebUtility.HtmlDecode(m.Groups[1].Value);
            return where.TryGetValue(id, out var part) && part != i ? $"href=\"{fileOf(part)}#{WebUtility.HtmlEncode(id)}\"" : m.Value;
        })).ToList();
    }
}
