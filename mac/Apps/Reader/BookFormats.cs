using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Arctolite.UI.Apps.Reader;

/// <summary>One entry in a book's table of contents. <see cref="Href"/> is the chapter file inside the book (with an optional "#anchor").</summary>
public sealed record TocEntry(string Title, string Href, int Depth);

/// <summary>
/// An ePub book: its title, author, chapters in reading order (the spine), table of contents and cover. Reads EPUB 2
/// (toc.ncx) and EPUB 3 (nav document). Paths are relative to the root of the book's zip, with "/" separators.
/// </summary>
public sealed class EpubBook
{
    public string Title { get; private set; } = "";
    public string Author { get; private set; } = "";
    public string Language { get; private set; } = "";
    /// <summary>The chapter files in reading order.</summary>
    public List<string> Spine { get; } = new();
    /// <summary>Files that are only reached by a link or from the contents (often the notes): marked linear="no", or left out of the order.</summary>
    public List<string> Beside { get; } = new();
    public List<TocEntry> Toc { get; } = new();
    /// <summary>The cover picture's path in the zip (null when the book has none).</summary>
    public string? Cover { get; private set; }
    /// <summary>Right-to-left page order (Arabic, Hebrew, Japanese manga).</summary>
    public bool RightToLeft { get; private set; }

    public static EpubBook Open(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return Read(zip);
    }

    public static EpubBook Read(ZipArchive zip)
    {
        var book = new EpubBook();
        var container = Load(zip, "META-INF/container.xml") ?? throw new InvalidDataException("This ePub has no META-INF/container.xml.");
        var opfPath = container.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value
                      ?? throw new InvalidDataException("This ePub doesn't say where its contents are.");
        opfPath = opfPath.TrimStart('/');
        var opf = Load(zip, opfPath) ?? throw new InvalidDataException("This ePub's contents file is missing: " + opfPath);
        var opfDir = Dir(opfPath);

        var meta = opf.Descendants().FirstOrDefault(e => e.Name.LocalName == "metadata");
        string Meta(string name) => meta?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? "";
        book.Title = Meta("title");
        book.Author = string.Join(", ", meta?.Elements().Where(e => e.Name.LocalName == "creator").Select(e => e.Value.Trim()).Where(v => v.Length > 0) ?? Array.Empty<string>());
        book.Language = Meta("language");

        var manifest = new Dictionary<string, (string href, string type, string props)>(StringComparer.Ordinal);
        foreach (var item in opf.Descendants().Where(e => e.Name.LocalName == "item"))
        {
            var id = item.Attribute("id")?.Value;
            var href = item.Attribute("href")?.Value;
            if (id is null || href is null) continue;
            manifest[id] = (Combine(opfDir, href), item.Attribute("media-type")?.Value ?? "", item.Attribute("properties")?.Value ?? "");
        }

        var spineEl = opf.Descendants().FirstOrDefault(e => e.Name.LocalName == "spine");
        book.RightToLeft = string.Equals(spineEl?.Attribute("page-progression-direction")?.Value, "rtl", StringComparison.OrdinalIgnoreCase);
        var nonLinear = new List<string>();
        foreach (var itemref in spineEl?.Elements().Where(e => e.Name.LocalName == "itemref") ?? Enumerable.Empty<XElement>())
        {
            var idref = itemref.Attribute("idref")?.Value;
            if (idref is null || !manifest.TryGetValue(idref, out var m)) continue;
            if (string.Equals(itemref.Attribute("linear")?.Value, "no", StringComparison.OrdinalIgnoreCase)) nonLinear.Add(m.href);
            else book.Spine.Add(m.href);
        }
        if (book.Spine.Count == 0) book.Spine.AddRange(nonLinear);
        foreach (var h in nonLinear.Concat(manifest.Values.Where(m => m.type == "application/xhtml+xml" && !m.props.Split(' ').Contains("nav")).Select(m => m.href)))
            if (!book.Spine.Contains(h, StringComparer.OrdinalIgnoreCase) && !book.Beside.Contains(h, StringComparer.OrdinalIgnoreCase)) book.Beside.Add(h);

        // Cover: EPUB 3 "cover-image", EPUB 2 <meta name="cover">, then any manifest item named like a cover.
        var coverItem = manifest.Values.FirstOrDefault(m => m.props.Split(' ').Contains("cover-image"));
        if (coverItem.href is null)
        {
            var coverId = meta?.Elements().FirstOrDefault(e => e.Name.LocalName == "meta" && e.Attribute("name")?.Value == "cover")?.Attribute("content")?.Value;
            if (coverId is not null && manifest.TryGetValue(coverId, out var c)) coverItem = c;
        }
        if (coverItem.href is null)
            coverItem = manifest.Values.FirstOrDefault(m => m.type.StartsWith("image/", StringComparison.Ordinal) && m.href.Contains("cover", StringComparison.OrdinalIgnoreCase));
        if (coverItem.href is not null && coverItem.type.StartsWith("image/", StringComparison.Ordinal)) book.Cover = coverItem.href;

        // Table of contents: the EPUB 3 nav document, else the NCX.
        var nav = manifest.Values.FirstOrDefault(m => m.props.Split(' ').Contains("nav"));
        if (nav.href is not null && LoadHtml(zip, nav.href) is { } navDoc) ReadNav(navDoc, Dir(nav.href), book.Toc);
        if (book.Toc.Count == 0)
        {
            var tocId = spineEl?.Attribute("toc")?.Value;
            var ncx = tocId is not null && manifest.TryGetValue(tocId, out var n) ? n.href : manifest.Values.FirstOrDefault(m => m.type == "application/x-dtbncx+xml").href;
            if (ncx is not null && Load(zip, ncx) is { } ncxDoc) ReadNcx(ncxDoc, Dir(ncx), book.Toc);
        }
        if (string.IsNullOrWhiteSpace(book.Title)) book.Title = "Untitled";
        return book;
    }

    static void ReadNcx(XDocument doc, string dir, List<TocEntry> toc)
    {
        var navMap = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "navMap");
        if (navMap is null) return;
        void Walk(XElement parent, int depth)
        {
            foreach (var p in parent.Elements().Where(e => e.Name.LocalName == "navPoint"))
            {
                var label = p.Descendants().FirstOrDefault(e => e.Name.LocalName == "text")?.Value.Trim() ?? "";
                var src = p.Elements().FirstOrDefault(e => e.Name.LocalName == "content")?.Attribute("src")?.Value;
                if (src is not null) toc.Add(new TocEntry(label.Length > 0 ? label : "Chapter", Combine(dir, src), depth));
                Walk(p, depth + 1);
            }
        }
        Walk(navMap, 0);
    }

    static void ReadNav(XDocument doc, string dir, List<TocEntry> toc)
    {
        var navs = doc.Descendants().Where(e => e.Name.LocalName == "nav").ToList();
        static string? Type(XElement e) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == "type")?.Value;
        var nav = navs.FirstOrDefault(n => Type(n)?.Split(' ').Contains("toc") == true) ?? navs.FirstOrDefault();
        var list = nav?.Elements().FirstOrDefault(e => e.Name.LocalName == "ol");
        if (list is null) return;
        void Walk(XElement ol, int depth)
        {
            foreach (var li in ol.Elements().Where(e => e.Name.LocalName == "li"))
            {
                var a = li.Elements().FirstOrDefault(e => e.Name.LocalName is "a" or "span");
                var href = a?.Attribute("href")?.Value;
                var label = Regex.Replace(a?.Value ?? "", @"\s+", " ").Trim();
                if (href is not null) toc.Add(new TocEntry(label.Length > 0 ? label : "Chapter", Combine(dir, href), depth));
                if (li.Elements().FirstOrDefault(e => e.Name.LocalName == "ol") is { } sub) Walk(sub, depth + 1);
            }
        }
        Walk(list, 0);
    }

    /// <summary>The spine position of a contents link (-1 when it points outside the reading order).</summary>
    public int SpineIndexOf(string href)
    {
        var file = href.Split('#')[0];
        return Spine.FindIndex(s => string.Equals(s, file, StringComparison.OrdinalIgnoreCase));
    }

    // ───────── zip helpers ─────────

    public static ZipArchiveEntry? Entry(ZipArchive zip, string path) =>
        zip.GetEntry(path) ?? zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, path, StringComparison.OrdinalIgnoreCase));

    static XDocument? Load(ZipArchive zip, string path)
    {
        var e = Entry(zip, path);
        if (e is null) return null;
        try { return Xml(new MemoryStream(SafeZip.Read(e, 32 << 20))); }
        catch (Exception x) when (x is XmlException or InvalidDataException or IOException) { return null; }
    }

    /// <summary>XML with nothing fetched from anywhere and no "billion laughs".</summary>
    static XDocument Xml(Stream s)
    {
        using var r = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null, MaxCharactersFromEntities = 1_000_000 });
        return XDocument.Load(r);
    }

    /// <summary>XHTML is XML, but some books' nav pages use HTML entities (&amp;nbsp;): retry with them replaced.</summary>
    static XDocument? LoadHtml(ZipArchive zip, string path)
    {
        var e = Entry(zip, path);
        if (e is null) return null;
        string text;
        try { using var r = new StreamReader(new MemoryStream(SafeZip.Read(e, 32 << 20)), Encoding.UTF8); text = r.ReadToEnd(); } catch (Exception x) when (x is InvalidDataException or IOException) { return null; }
        try { return Xml(new MemoryStream(Encoding.UTF8.GetBytes(text))); }
        catch
        {
            try { return XDocument.Parse(Regex.Replace(text, @"&(?!(amp|lt|gt|quot|apos|#\d+|#x[0-9a-fA-F]+);)\w+;", m => WebUtility.HtmlDecode(m.Value) == m.Value ? "" : "&#" + (int)WebUtility.HtmlDecode(m.Value)[0] + ";")); }
            catch { return null; }
        }
    }

    static string Dir(string path)
    {
        int i = path.LastIndexOf('/');
        return i < 0 ? "" : path[..(i + 1)];
    }

    /// <summary>Resolves "../Text/ch1.xhtml#p3" against a folder inside the zip; percent-escapes are decoded.</summary>
    public static string Combine(string dir, string href)
    {
        string frag = "";
        int hash = href.IndexOf('#');
        if (hash >= 0) { frag = href[hash..]; href = href[..hash]; }
        href = Uri.UnescapeDataString(href).Replace('\\', '/');
        var parts = new List<string>();
        foreach (var p in ((href.StartsWith('/') ? "" : dir) + href).Split('/'))
        {
            if (p is "" or ".") continue;
            if (p == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(p);
        }
        return string.Join('/', parts) + frag;
    }
}

/// <summary>Plain text out of a chapter (for search) and simple Markdown to HTML (for .md books).</summary>
public static class BookText
{
    /// <summary>The visible text of an (X)HTML page: no tags, scripts or styles; entities decoded; spaces collapsed.</summary>
    public static string FromHtml(string html)
    {
        var s = Regex.Replace(html, @"<(script|style|head)\b[\s\S]*?</\1\s*>", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<[^>]+>", " ");
        s = WebUtility.HtmlDecode(s);
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    /// <summary>Where <paramref name="query"/> appears in <paramref name="text"/> (any case), with a short snippet around each.</summary>
    public static List<(int Index, string Snippet)> Find(string text, string query, int max = 200)
    {
        var hits = new List<(int, string)>();
        if (string.IsNullOrWhiteSpace(query)) return hits;
        int i = 0;
        while (hits.Count < max && (i = text.IndexOf(query, i, StringComparison.CurrentCultureIgnoreCase)) >= 0)
        {
            int a = Math.Max(0, i - 40), b = Math.Min(text.Length, i + query.Length + 60);
            hits.Add((i, (a > 0 ? "…" : "") + text[a..b].Trim() + (b < text.Length ? "…" : "")));
            i += Math.Max(1, query.Length);
        }
        return hits;
    }

    /// <summary>Plain text as HTML paragraphs (blank lines separate paragraphs).</summary>
    public static string TextToHtml(string text)
    {
        var sb = new StringBuilder();
        foreach (var para in Regex.Split(text.Replace("\r", ""), @"\n\s*\n"))
        {
            if (para.Trim().Length == 0) continue;
            sb.Append("<p>").Append(WebUtility.HtmlEncode(para.Trim()).Replace("\n", "<br/>")).Append("</p>\n");
        }
        return sb.ToString();
    }

    /// <summary>
    /// The everyday parts of Markdown: headings, paragraphs, bold/italic, inline code and code blocks, links and
    /// pictures, quotes, bullet and numbered lists, rules. (Not tables or footnotes.)
    /// </summary>
    public static string MarkdownToHtml(string md)
    {
        var sb = new StringBuilder();
        var lines = md.Replace("\r", "").Split('\n');
        var para = new List<string>();
        string? list = null;
        bool code = false, quote = false;
        void FlushPara()
        {
            if (para.Count == 0) return;
            sb.Append("<p>").Append(Inline(string.Join(" ", para))).Append("</p>\n");
            para.Clear();
        }
        void CloseList() { if (list is not null) { sb.Append("</").Append(list).Append(">\n"); list = null; } }
        void CloseQuote() { if (quote) { FlushPara(); sb.Append("</blockquote>\n"); quote = false; } }
        foreach (var raw in lines)
        {
            if (raw.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                FlushPara(); CloseList();
                sb.Append(code ? "</code></pre>\n" : "<pre><code>");
                code = !code;
                continue;
            }
            if (code) { sb.Append(WebUtility.HtmlEncode(raw)).Append('\n'); continue; }
            var line = raw.TrimEnd();
            if (line.Trim().Length == 0) { FlushPara(); CloseList(); CloseQuote(); continue; }
            var h = Regex.Match(line, @"^(#{1,6})\s+(.*?)\s*#*$");
            if (h.Success)
            {
                FlushPara(); CloseList(); CloseQuote();
                int n = h.Groups[1].Length;
                sb.Append($"<h{n}>").Append(Inline(h.Groups[2].Value)).Append($"</h{n}>\n");
                continue;
            }
            if (Regex.IsMatch(line, @"^\s*([-*_])(\s*\1){2,}\s*$")) { FlushPara(); CloseList(); CloseQuote(); sb.Append("<hr/>\n"); continue; }
            if (line.StartsWith('>'))
            {
                CloseList();
                if (!quote) { FlushPara(); sb.Append("<blockquote>\n"); quote = true; }
                para.Add(line.TrimStart('>').Trim());
                continue;
            }
            var ul = Regex.Match(line, @"^\s*[-*+]\s+(.*)$");
            var ol = Regex.Match(line, @"^\s*\d+[.)]\s+(.*)$");
            if (ul.Success || ol.Success)
            {
                FlushPara(); CloseQuote();
                var kind = ul.Success ? "ul" : "ol";
                if (list != kind) { CloseList(); sb.Append('<').Append(kind).Append(">\n"); list = kind; }
                sb.Append("<li>").Append(Inline((ul.Success ? ul : ol).Groups[1].Value)).Append("</li>\n");
                continue;
            }
            if (list is not null) CloseList();
            para.Add(line.Trim());
        }
        FlushPara(); CloseList(); CloseQuote();
        if (code) sb.Append("</code></pre>\n");
        return sb.ToString();
    }

    static string Inline(string s)
    {
        var codes = new List<string>();
        s = Regex.Replace(s, @"`([^`]+)`", m => { codes.Add(m.Groups[1].Value); return $"\u0001{codes.Count - 1}\u0001"; });
        s = WebUtility.HtmlEncode(s);
        s = Regex.Replace(s, @"!\[([^\]]*)\]\(([^)\s]+)[^)]*\)", "<img alt=\"$1\" src=\"$2\"/>");
        s = Regex.Replace(s, @"\[([^\]]+)\]\(([^)\s]+)[^)]*\)", "<a href=\"$2\">$1</a>");
        s = Regex.Replace(s, @"(\*\*|__)(.+?)\1", "<strong>$2</strong>");
        s = Regex.Replace(s, @"(?<![\w*])([*_])(?!\s)(.+?)(?<!\s)\1(?![\w*])", "<em>$2</em>");
        s = Regex.Replace(s, "\u0001(\\d+)\u0001", m => "<code>" + WebUtility.HtmlEncode(codes[int.Parse(m.Groups[1].Value)]) + "</code>");
        return s;
    }
}

/// <summary>A rectangle on a page, as fractions of the page as it's shown (0,0 top left; 1,1 bottom right).</summary>
public readonly record struct PageRect(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;
}

/// <summary>
/// The arithmetic behind PDF search: joining a page's letters into searchable text, and turning letter boxes (PDF
/// points, origin bottom left, before the page's rotation) into fractions of the page as it's drawn (the crop
/// box, turned by the page's rotation).
/// </summary>
public static class PdfGeometry
{
    /// <summary>One letter as the PDF library reports it.</summary>
    public readonly record struct Glyph(string Value, double Left, double Bottom, double Right, double Top);

    /// <summary>
    /// The page's text, with a space added where letters are far apart or a new line starts (PDFs often leave spaces
    /// out). <c>letterOf[i]</c> is the letter character i came from, or -1 for an added space.
    /// </summary>
    public static (string text, int[] letterOf) Join(IReadOnlyList<Glyph> letters)
    {
        var sb = new StringBuilder();
        var map = new List<int>();
        for (int i = 0; i < letters.Count; i++)
        {
            var g = letters[i];
            if (i > 0 && sb.Length > 0 && sb[^1] != ' ' && !g.Value.StartsWith(' '))
            {
                var p = letters[i - 1];
                double h = Math.Max(1, Math.Max(p.Top - p.Bottom, g.Top - g.Bottom));
                bool newLine = Math.Abs(((g.Top + g.Bottom) / 2) - ((p.Top + p.Bottom) / 2)) > h * 0.6;
                bool gap = g.Left - p.Right > h * 0.25 || g.Right < p.Left;
                if (newLine || gap) { sb.Append(' '); map.Add(-1); }
            }
            foreach (var ch in g.Value) { sb.Append(char.IsWhiteSpace(ch) ? ' ' : ch); map.Add(i); }
        }
        return (sb.ToString(), map.ToArray());
    }

    /// <summary>A box in PDF points to fractions of the shown page (crop box, rotation 0/90/180/270 clockwise).</summary>
    public static PageRect Normalize(double left, double bottom, double right, double top, double cropLeft, double cropBottom, double cropRight, double cropTop, int rotation)
    {
        double w = Math.Max(1e-6, cropRight - cropLeft), h = Math.Max(1e-6, cropTop - cropBottom);
        (double u, double v) Map(double x, double y)
        {
            double nx = (x - cropLeft) / w, ny = (cropTop - y) / h;
            return ((rotation % 360 + 360) % 360) switch
            {
                90 => (1 - ny, nx),
                180 => (1 - nx, 1 - ny),
                270 => (ny, 1 - nx),
                _ => (nx, ny),
            };
        }
        var a = Map(left, top);
        var b = Map(right, bottom);
        return new PageRect(Math.Clamp(Math.Min(a.u, b.u), 0, 1), Math.Clamp(Math.Min(a.v, b.v), 0, 1), Math.Clamp(Math.Max(a.u, b.u), 0, 1), Math.Clamp(Math.Max(a.v, b.v), 0, 1));
    }

    /// <summary>
    /// The letter nearest a point (fractions of the page), or -1 when there are none. Distance up and down counts
    /// three times as much as sideways, so a point in the gap between words picks a letter on its own line.
    /// </summary>
    public static int Nearest(IReadOnlyList<PageRect> boxes, double x, double y)
    {
        int best = -1;
        double bestD = double.MaxValue;
        for (int i = 0; i < boxes.Count; i++)
        {
            var b = boxes[i];
            if (b.Width <= 0 && b.Height <= 0) continue;
            double dx = x < b.Left ? b.Left - x : x > b.Right ? x - b.Right : 0;
            double dy = y < b.Top ? b.Top - y : y > b.Bottom ? y - b.Bottom : 0;
            double d = dx * dx + 9 * dy * dy;
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    /// <summary>The characters of the page text (from <see cref="Join"/>) from letter <paramref name="a"/> to letter <paramref name="b"/> (either order), end exclusive.</summary>
    public static (int Start, int End) CharRange(int[] letterOf, int a, int b)
    {
        if (a > b) (a, b) = (b, a);
        int s = -1, e = -1;
        for (int c = 0; c < letterOf.Length; c++)
        {
            if (letterOf[c] < 0) continue;
            if (s < 0 && letterOf[c] >= a) s = c;
            if (letterOf[c] <= b) e = c + 1;
        }
        return s < 0 || e <= s ? (0, 0) : (s, e);
    }

    /// <summary>Joins the boxes of neighbouring letters on the same line into one box per line (for highlights).</summary>
    public static List<PageRect> Lines(IEnumerable<PageRect> boxes)
    {
        var lines = new List<PageRect>();
        foreach (var r in boxes)
        {
            if (lines.Count > 0)
            {
                var last = lines[^1];
                double overlap = Math.Min(last.Bottom, r.Bottom) - Math.Max(last.Top, r.Top);
                if (overlap > Math.Min(last.Height, r.Height) * 0.5)
                {
                    lines[^1] = new PageRect(Math.Min(last.Left, r.Left), Math.Min(last.Top, r.Top), Math.Max(last.Right, r.Right), Math.Max(last.Bottom, r.Bottom));
                    continue;
                }
            }
            lines.Add(r);
        }
        return lines;
    }
}
