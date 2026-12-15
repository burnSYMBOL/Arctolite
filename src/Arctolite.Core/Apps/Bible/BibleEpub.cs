using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Arctolite.Core.Apps.Bible;

// NO UI here: compiled into the tests.

/// <summary>What the import found in one book.</summary>
public sealed record EpubBookReport(int Book, int Chapters, int Verses, IReadOnlyList<int> MissingChapters);

/// <summary>
/// The result of reading a Bible EPUB: the verses (in the app's book/chapter/verse model) and a report to show
/// before importing. <see cref="Problem"/> is set (and nothing else is) when the file can't be read at all — a
/// DRM-protected book (<see cref="Drm"/>), or a file that isn't an EPUB.
/// </summary>
public sealed class EpubBible
{
    public string? Problem { get; init; }
    public bool Drm { get; init; }
    public string Title { get; init; } = "";
    public string Language { get; init; } = "en";
    public string Publisher { get; init; } = "";
    /// <summary>A short name for the translation, guessed from the title ("NKJV" for "New King James Version").</summary>
    public string Abbreviation { get; init; } = "";
    public IReadOnlyList<ImportedVerse> Verses { get; init; } = Array.Empty<ImportedVerse>();
    public IReadOnlyList<EpubBookReport> Books { get; init; } = Array.Empty<EpubBookReport>();
    /// <summary>Things worth knowing (books not found, chapters missing, verses that couldn't be placed). Short lines.</summary>
    public IReadOnlyList<string> Issues { get; init; } = Array.Empty<string>();
    /// <summary>The words of Jesus are marked (red letters).</summary>
    public bool RedLetters { get; init; }
    public int ChapterCount => Books.Sum(b => b.Chapters);
    public bool Usable => Problem is null && Verses.Count > 0;
}

/// <summary>
/// Reads a Bible sold or shared as an EPUB (the reader's own copy: the NKJV, ESV, NIV… as bought from a store) into
/// verses: the container and OPF give the reading order (spine), the navigation document (EPUB 3 nav or EPUB 2 NCX)
/// and the headings give the books (matched to the 66 books by <see cref="BibleBookNames"/>), headings, drop caps and
/// chapter-number classes give the chapters, and superscript/span verse numbers, "v"/"verse" classes, ids such as
/// "Gen.1.1" and, failing those, numbers inline in the text give the verses. Footnotes, cross references, headings and
/// notes are left out; red-letter spans mark the words of Jesus. DRM-protected books (Adobe ADEPT, Readium LCP, Apple
/// FairPlay) can't be read and are reported as such: Arctolite doesn't remove DRM.
/// </summary>
public static class BibleEpub
{
    /// <summary>Reads at most this much text from the book (a Bible is 5–30 MB of XHTML).</summary>
    const long MaxBytes = 300L << 20;

    public static EpubBible Read(string path)
    {
        using var f = File.OpenRead(path);
        return Read(f);
    }

    public static EpubBible Read(Stream stream)
    {
        ZipArchive zip;
        try { zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true); }
        catch (InvalidDataException) { return new EpubBible { Problem = "This file isn't an EPUB (it isn't a zip package). Kindle books (AZW, KFX, MOBI) and PDFs can't be imported." }; }
        using (zip)
        {
            if (DrmProblem(zip) is { } drm) return new EpubBible { Problem = drm, Drm = true };
            var opfPath = RootFile(zip);
            if (opfPath is null || Entry(zip, opfPath) is not { } opfEntry)
                return new EpubBible { Problem = "This EPUB has no package document (META-INF/container.xml or its .opf is missing)." };
            XDocument opf;
            try { opf = LoadXml(opfEntry); }
            catch (Exception ex) { return new EpubBible { Problem = "This EPUB's package document couldn't be read: " + ex.Message }; }
            var pkg = Package.Parse(opf, Dir(opfPath));
            var toc = ReadToc(zip, pkg);
            var parser = new Parser(toc);
            long total = 0;
            foreach (var item in pkg.Spine)
            {
                if (item == pkg.NavPath || Entry(zip, item) is not { } e) continue;
                total += e.Length;
                if (total > MaxBytes) { parser.Issue("The book is very large: only the first 300 MB were read."); break; }
                parser.Document(item, ReadText(e, MaxBytes - (total - e.Length)));
            }
            return parser.Finish(pkg);
        }
    }

    // ───────── package ─────────

    sealed class Package
    {
        public string Title = "", Language = "", Publisher = "";
        public List<string> Spine = new();
        public string? NavPath, NcxPath;

        public static Package Parse(XDocument opf, string dir)
        {
            var p = new Package();
            var meta = opf.Descendants().FirstOrDefault(e => e.Name.LocalName == "metadata");
            string Dc(string name) => meta?.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? "";
            p.Title = Dc("title");
            p.Language = Dc("language");
            p.Publisher = Dc("publisher");
            var manifest = new Dictionary<string, (string Href, string Type, string Props)>();
            foreach (var item in opf.Descendants().Where(e => e.Name.LocalName == "item"))
            {
                var id = (string?)item.Attribute("id") ?? "";
                var href = Combine(dir, Uri.UnescapeDataString((string?)item.Attribute("href") ?? ""));
                var type = (string?)item.Attribute("media-type") ?? "";
                var props = (string?)item.Attribute("properties") ?? "";
                manifest[id] = (href, type, props);
                if (props.Split(' ').Contains("nav")) p.NavPath = href;
                if (type == "application/x-dtbncx+xml") p.NcxPath = href;
            }
            var spine = opf.Descendants().FirstOrDefault(e => e.Name.LocalName == "spine");
            if (spine is not null)
            {
                if ((string?)spine.Attribute("toc") is { } ncxId && manifest.TryGetValue(ncxId, out var ncx)) p.NcxPath = ncx.Href;
                foreach (var r in spine.Elements().Where(e => e.Name.LocalName == "itemref"))
                    if (manifest.TryGetValue((string?)r.Attribute("idref") ?? "", out var m) && m.Type.Contains("html", StringComparison.OrdinalIgnoreCase))
                        p.Spine.Add(m.Href);
            }
            return p;
        }
    }

    /// <summary>
    /// Why a protected book can't be read (null when it isn't protected). Fonts obfuscated with the IDPF or Adobe
    /// font algorithms are fine: only the fonts are scrambled, never the text.
    /// </summary>
    static string? DrmProblem(ZipArchive zip)
    {
        const string Explain = " Its text is encrypted for one reading app, so Arctolite can't read it (and doesn't remove DRM). If the store offers a DRM-free EPUB download of the same book, import that; otherwise read it in the store's app.";
        if (Entry(zip, "META-INF/license.lcpl") is not null) return "This EPUB is protected with Readium LCP DRM." + Explain;
        if (Entry(zip, "META-INF/rights.xml") is not null) return "This EPUB is protected with Adobe DRM (Adobe Digital Editions)." + Explain;
        if (Entry(zip, "META-INF/sinf.xml") is not null) return "This EPUB is protected with Apple Books (FairPlay) DRM." + Explain;
        if (Entry(zip, "META-INF/encryption.xml") is { } enc)
        {
            try
            {
                var doc = LoadXml(enc);
                foreach (var data in doc.Descendants().Where(e => e.Name.LocalName == "EncryptedData"))
                {
                    var alg = data.Descendants().FirstOrDefault(e => e.Name.LocalName == "EncryptionMethod")?.Attribute("Algorithm")?.Value ?? "";
                    var uri = data.Descendants().FirstOrDefault(e => e.Name.LocalName == "CipherReference")?.Attribute("URI")?.Value ?? "";
                    bool fontObfuscation = alg is "http://www.idpf.org/2008/embedding" or "http://ns.adobe.com/pdf/enc#RC";
                    if (fontObfuscation) continue;
                    var what = alg.Contains("lcp", StringComparison.OrdinalIgnoreCase) || alg.Contains("readium", StringComparison.OrdinalIgnoreCase) ? "Readium LCP"
                        : alg.Contains("adobe", StringComparison.OrdinalIgnoreCase) ? "Adobe" : "DRM";
                    _ = uri;
                    return $"This EPUB is protected with {what}{(what == "DRM" ? "" : " DRM")} (its content is encrypted)." + Explain;
                }
            }
            catch { return "This EPUB has an encryption record that couldn't be read, so it's probably DRM-protected." + Explain; }
        }
        return null;
    }

    static string? RootFile(ZipArchive zip)
    {
        if (Entry(zip, "META-INF/container.xml") is { } c)
        {
            try
            {
                var doc = LoadXml(c);
                var root = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value;
                if (!string.IsNullOrEmpty(root)) return root;
            }
            catch { }
        }
        return zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".opf", StringComparison.OrdinalIgnoreCase))?.FullName;
    }

    static ZipArchiveEntry? Entry(ZipArchive zip, string path) =>
        zip.GetEntry(path) ?? zip.Entries.FirstOrDefault(e => e.FullName.Equals(path, StringComparison.OrdinalIgnoreCase));

    /// <summary>The most one package/contents file may unpack to (they're a few hundred KB).</summary>
    const long MaxEntryBytes = 32L << 20;

    /// <summary>
    /// An entry's text, unpacking at most <paramref name="limit"/> bytes: a zip entry's stated size can lie (a zip
    /// bomb), so the bytes actually read are counted.
    /// </summary>
    static string ReadText(ZipArchiveEntry e, long limit)
    {
        limit = Math.Max(0, Math.Min(limit, Math.Max(e.Length, 0)));
        using var s = e.Open();
        using var ms = new MemoryStream((int)Math.Min(limit, 1L << 24));
        var buf = new byte[81920];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            if (ms.Length + n > limit) throw new InvalidDataException("A file in this EPUB unpacks to more than its stated size.");
            ms.Write(buf, 0, n);
        }
        ms.Position = 0;
        using var r = new StreamReader(ms, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return r.ReadToEnd();
    }

    static XDocument LoadXml(ZipArchiveEntry e)
    {
        if (e.Length > MaxEntryBytes) throw new InvalidDataException("A package file in this EPUB is unexpectedly large.");
        using var s = e.Open();
        var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = MaxEntryBytes * 2 };
        using var r = System.Xml.XmlReader.Create(s, settings);
        return XDocument.Load(r);
    }

    static string Dir(string path) { int i = path.LastIndexOf('/'); return i < 0 ? "" : path[..(i + 1)]; }

    /// <summary>A path relative to a folder inside the zip ("OEBPS/" + "../Text/a.xhtml" → "Text/a.xhtml").</summary>
    static string Combine(string dir, string href)
    {
        var parts = new List<string>((dir + href).Split('/'));
        var outp = new List<string>();
        foreach (var p in parts)
        {
            if (p == "..") { if (outp.Count > 0) outp.RemoveAt(outp.Count - 1); }
            else if (p != "." && p.Length > 0) outp.Add(p);
        }
        return string.Join('/', outp);
    }

    // ───────── table of contents ─────────

    /// <summary>Where the contents point: "file.xhtml#frag" (or "file.xhtml") → the book and (0 = none) chapter there.</summary>
    sealed class Toc
    {
        public readonly Dictionary<string, (int Book, int Chapter)> Targets = new(StringComparer.Ordinal);
        public int BooksFound => Targets.Values.Select(t => t.Book).Distinct().Count();
    }

    static Toc ReadToc(ZipArchive zip, Package pkg)
    {
        var toc = new Toc();
        var entries = new List<(string Label, string Href, int Depth, string? ParentLabel)>();
        try
        {
            if (pkg.NavPath is not null && Entry(zip, pkg.NavPath) is { } nav)
            {
                string html;
                html = ReadText(nav, MaxEntryBytes);
                CollectNav(html, Dir(pkg.NavPath), entries);
            }
            if (entries.Count == 0 && pkg.NcxPath is not null && Entry(zip, pkg.NcxPath) is { } ncx)
            {
                var doc = LoadXml(ncx);
                void Walk(XElement parent, int depth, string? parentLabel)
                {
                    foreach (var np in parent.Elements().Where(e => e.Name.LocalName == "navPoint"))
                    {
                        var label = np.Descendants().FirstOrDefault(e => e.Name.LocalName == "text")?.Value.Trim() ?? "";
                        var src = np.Elements().FirstOrDefault(e => e.Name.LocalName == "content")?.Attribute("src")?.Value ?? "";
                        entries.Add((label, Combine(Dir(pkg.NcxPath), Uri.UnescapeDataString(src)), depth, parentLabel));
                        Walk(np, depth + 1, label);
                    }
                }
                if (doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "navMap") is { } map) Walk(map, 0, null);
            }
        }
        catch { }
        // Book entries first, then chapters under them ("1", "Chapter 1", "Genesis 1").
        int lastBook = 0;
        foreach (var (label, href, _, parentLabel) in entries)
        {
            var m = BibleBookNames.Match(label);
            int book = m?.Book.Number ?? 0, chapter = m?.Chapter ?? 0;
            if (book == 0 && ChapterNumber(label) is int c && parentLabel is not null && BibleBookNames.Match(parentLabel) is { } pm && pm.Chapter == 0)
                (book, chapter) = (pm.Book.Number, c);
            if (book == 0)
            {
                // A top-level entry that isn't a book (a preface, the Apocrypha, a glossary): the book before it ends there.
                if (parentLabel is null && ChapterNumber(label) is null) toc.Targets.TryAdd(href, (-1, 0));
                continue;
            }
            lastBook = book;
            // A book's entry wins over a group entry ("Old Testament") pointing at the same place.
            if (!toc.Targets.TryGetValue(href, out var had) || had.Book <= 0) toc.Targets[href] = (book, chapter);
        }
        _ = lastBook;
        return toc;
    }

    static void CollectNav(string html, string dir, List<(string, string, int, string?)> into)
    {
        // <nav epub:type="toc"><ol><li><a href="…">Genesis</a><ol><li><a>1</a>…
        bool inToc = false, inA = false;
        int navDepth = 0, olDepth = 0;
        string href = "";
        var label = new StringBuilder();
        var parents = new Stack<string>();
        string lastLabel = "";
        foreach (var t in HtmlLite.Tokenize(html))
        {
            if (t.Kind == HtmlTokenKind.Start && t.Name == "nav")
            {
                navDepth++;
                var type = t.Attr("epub:type") + " " + t.Attr("role");
                if (type.Contains("toc", StringComparison.OrdinalIgnoreCase) || !inToc && navDepth == 1) inToc = true;
                continue;
            }
            if (t.Kind == HtmlTokenKind.End && t.Name == "nav") { navDepth--; if (navDepth == 0) inToc = false; continue; }
            if (!inToc) continue;
            if (t.Kind == HtmlTokenKind.Start && t.Name == "ol") { if (olDepth > 0) parents.Push(lastLabel); olDepth++; }
            else if (t.Kind == HtmlTokenKind.End && t.Name == "ol") { olDepth--; if (parents.Count > 0 && olDepth > 0) parents.Pop(); }
            else if (t.Kind == HtmlTokenKind.Start && t.Name == "a") { inA = true; href = t.Attr("href"); label.Clear(); }
            else if (t.Kind == HtmlTokenKind.End && t.Name == "a" && inA)
            {
                inA = false;
                lastLabel = HtmlLite.Collapse(label.ToString());
                if (href.Length > 0) into.Add((lastLabel, Combine(dir, Uri.UnescapeDataString(href)), olDepth, parents.Count > 0 ? parents.Peek() : null));
            }
            else if (t.Kind == HtmlTokenKind.Text && inA) label.Append(t.Text);
        }
    }

    // ───────── numbers ─────────

    static readonly Regex VerseNum = new(@"^\(?(\d{1,3})[a-z]?(?:\s*[-–—]\s*\d{1,3}[a-z]?)?\)?$", RegexOptions.CultureInvariant);
    static readonly Regex ChapterWords = new(@"^(?:chapter|chap\.?|ch\.?|cap[ií]tulo|cap\.?|chapitre|kapitel|psalm|psalms|salmo|psaume|psalmen|ps\.?)\s+(\d{1,3}|[ivxlc]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex IdChapterVerse = new(@"^(?:[a-z0-9]*?[a-z][a-z0-9]*)[._:-](\d{1,3})[._:-](\d{1,3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex IdBcv = new(@"^v?(\d{2})(\d{3})(\d{3})$", RegexOptions.CultureInvariant);
    static readonly Regex IdVerse = new(@"^(?:v|vs|ver|verse)[-_.]?(\d{1,3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex IdChapter = new(@"^(?:c|ch|chap|chapter)[-_.]?(\d{1,3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"5", "Chapter 5", "CHAPTER V", "Psalm 23", "Capítulo 3" → the number; null otherwise.</summary>
    public static int? ChapterNumber(string text)
    {
        var t = HtmlLite.Collapse(text).Trim().TrimEnd('.', ':');
        if (t.Length == 0 || t.Length > 24) return null;
        if (int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return n is > 0 and < 200 ? n : null;
        var m = ChapterWords.Match(t);
        if (!m.Success) return null;
        var g = m.Groups[1].Value;
        if (int.TryParse(g, out n)) return n is > 0 and < 200 ? n : null;
        return Roman(g);
    }

    static int? Roman(string s)
    {
        int total = 0, prev = 0;
        foreach (var c in s.ToUpperInvariant().Reverse())
        {
            int v = c switch { 'I' => 1, 'V' => 5, 'X' => 10, 'L' => 50, 'C' => 100, _ => -1 };
            if (v < 0) return null;
            total += v < prev ? -v : v;
            prev = Math.Max(prev, v);
        }
        return total is > 0 and < 200 ? total : null;
    }

    // ───────── the walk over the text ─────────

    enum Role { Plain, Skip, Heading, VerseNumber, ChapterNumber, Link, Sup }

    sealed class Frame
    {
        public required string Name;
        public Role Role;
        public bool Red;
        /// <summary>Supplied words (italic in the NKJV, KJV…): inside or between the words of Jesus.</summary>
        public bool Italic;
        public string Href = "";
        /// <summary>For a capture (heading, verse or chapter number, superscript, link): what's inside it, decided at its end.</summary>
        public List<HtmlToken>? Tokens;
        public HtmlToken? Start;
    }

    sealed class Parser
    {
        readonly Toc _toc;
        readonly Dictionary<int, ImportedVerse> _verses = new();
        readonly List<int> _order = new();
        readonly BibleImport.VerseBuilder _v;
        readonly List<string> _issues = new();
        readonly HashSet<int> _booksWithVerses = new();
        int _book, _chapter, _verse;
        bool _implicitVerse1, _explicitInChapter, _anyExplicit, _red, _italic, _anyRed, _inferred;
        int _droppedMarkers, _unplaced;
        string _file = "";

        public Parser(Toc toc)
        {
            _toc = toc;
            _v = new BibleImport.VerseBuilder(Add);
        }

        public void Issue(string s) { if (_issues.Count < 200 && !_issues.Contains(s)) _issues.Add(s); }

        void Add(ImportedVerse v)
        {
            if (v.Text.Length == 0) return;
            if (v.Red.Length > 0) _anyRed = true;
            int id = BibleText.Id(v.Book, v.Chapter, v.Verse);
            if (_verses.TryGetValue(id, out var old))
            {
                // Split by a heading or a page: join the parts.
                var shifted = string.Join(",", v.Red.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => { var p = x.Split(':'); return (int.Parse(p[0]) + old.Text.Length + 1) + ":" + p[1]; }));
                _verses[id] = old with { Text = old.Text + " " + v.Text, Red = string.Join(",", new[] { old.Red, shifted }.Where(s => s.Length > 0)) };
            }
            else
            {
                // A verse number the markup didn't mark as one ("35Again", "1In the beginning", "1:35 Again").
                var text = BibleVerseText.StripLeadingNumber(v.Text, v.Chapter, v.Verse, out int removed);
                if (removed > 0) v = v with { Text = text, Red = BibleVerseText.ShiftRed(v.Red, removed) };
                _verses[id] = v;
                _order.Add(id);
            }
            _booksWithVerses.Add(v.Book);
        }

        // ── state changes ──

        void StartBook(int book, bool fromToc)
        {
            if (book == _book) return;
            // A heading naming a book that's already been read doesn't start it again (the contents are trusted).
            if (!fromToc && _booksWithVerses.Contains(book)) return;
            _v.End();
            _book = book;
            _chapter = 0;
            _verse = 0;
            _implicitVerse1 = false;
            _explicitInChapter = false;
        }

        /// <summary>Leaves the Bible's books (front or back matter, the Apocrypha): nothing is read until the next book.</summary>
        void EndBook()
        {
            _v.End();
            _book = 0;
            _chapter = 0;
            _verse = 0;
            _implicitVerse1 = false;
        }

        void StartChapter(int chapter)
        {
            if (_book == 0 || chapter <= 0 || chapter == _chapter) return;
            _v.End();
            _chapter = chapter;
            _verse = 0;
            _implicitVerse1 = true;
            _explicitInChapter = false;
        }

        /// <param name="explicitMarker">Marked as a verse by its class or id (a bare superscript isn't).</param>
        void StartVerse(int verse, bool explicitMarker)
        {
            if (_book == 0) { _unplaced++; return; }
            if (verse <= 0 || verse > 200) { _droppedMarkers++; return; }
            if (_chapter == 0) { _chapter = 1; _verse = 0; _explicitInChapter = false; }
            if (verse == _verse && _v.Open && _v.Chapter == _chapter) { _explicitInChapter = true; return; } // the same marker twice (an id and its number)
            if (verse == 1 && _verse == 1 && _v.Open && !_explicitInChapter)
            {
                // Text taken as verse 1 after the chapter heading (a psalm's title, a note): the real verse 1 starts here.
                _v.Discard();
            }
            else if (verse == 1 && _verse > 1 && explicitMarker)
            {
                // Verse 1 again with no chapter heading seen: the next chapter.
                _v.End();
                _chapter++;
                _inferred = true;
            }
            else if (verse <= _verse) { _droppedMarkers++; return; } // a footnote number or a repeated marker
            else if (!explicitMarker && _verse > 0 && verse > _verse + 3) { _droppedMarkers++; return; } // a bare superscript far ahead: a note
            _verse = verse;
            _explicitInChapter = true;
            _anyExplicit = true;
            _implicitVerse1 = false;
            _v.Start(_book, _chapter, verse);
        }

        void Text(string s)
        {
            if (_book == 0 || _chapter == 0 && !_v.Open) return;
            if (!_anyExplicit && InlineNumbers(s)) return;
            Emit(s);
        }

        void Emit(string s)
        {
            if (!_v.Open)
            {
                if (string.IsNullOrWhiteSpace(s) || _chapter == 0) return;
                if (!_implicitVerse1 || _verse != 0) return; // between verses: headings, notes, page furniture
                // A chapter starting with a drop cap and no "1": the text is verse 1.
                _verse = 1;
                _v.Start(_book, _chapter, 1);
            }
            _v.Text(s, _red, _italic);
        }

        static readonly Regex Inline = new(@"(?<=^|[\s.;:!?""”’)\]])(\d{1,3})(?=\s+[\p{L}""“‘(])", RegexOptions.CultureInvariant);

        /// <summary>
        /// Plain-text Bibles: "1 In the beginning … 2 And the earth …" with no markup for verses. A number starts a
        /// verse when it is the next verse number and stands where a verse begins. True when it handled the text.
        /// </summary>
        bool InlineNumbers(string s)
        {
            if (_chapter == 0) return false;
            var parts = Inline.Split(s);
            if (parts.Length == 1) return false;
            for (int i = 0; i < parts.Length; i++)
            {
                if (i % 2 == 1 && int.TryParse(parts[i], out var n) && (n == _verse + 1 || n == 1 && _verse <= 1))
                {
                    if (n == 1 && _verse == 1 && _v.Open) _v.Discard();
                    else _v.End();
                    _verse = n;
                    _implicitVerse1 = false;
                    _explicitInChapter = true;
                    _v.Start(_book, _chapter, n);
                    continue;
                }
                Emit(parts[i]);
            }
            return true;
        }

        // ── one document ──

        public void Document(string path, string html)
        {
            _file = path;
            if (_toc.Targets.TryGetValue(path, out var t)) Apply(t);
            var stack = new List<Frame>();
            var body = new List<HtmlToken>();
            bool inBody = !html.Contains("<body", StringComparison.OrdinalIgnoreCase);
            foreach (var tok in HtmlLite.Tokenize(html))
            {
                if (tok.Kind == HtmlTokenKind.Start && tok.Name == "body") { inBody = true; continue; }
                if (tok.Kind == HtmlTokenKind.End && tok.Name == "body") { inBody = false; continue; }
                if (inBody) body.Add(tok);
            }
            Process(body, stack);
            while (stack.Count > 0) Close(stack[^1].Name, stack);
            // A verse doesn't run on into the next file (a glossary, the next book's introduction).
            _v.End();
        }

        /// <summary>Walks tokens; a capture element's contents are gathered and decided at its end tag.</summary>
        void Process(IEnumerable<HtmlToken> tokens, List<Frame> stack)
        {
            Frame? cap = null;
            int depth = 0;
            foreach (var tok in tokens)
            {
                if (cap is not null)
                {
                    if (tok.Kind == HtmlTokenKind.Start && tok.Name == cap.Name && !tok.SelfClosing) depth++;
                    else if (tok.Kind == HtmlTokenKind.End && tok.Name == cap.Name)
                    {
                        if (depth == 0) { var c = cap; cap = null; Decide(c, stack); continue; }
                        depth--;
                    }
                    cap.Tokens!.Add(tok);
                    continue;
                }
                switch (tok.Kind)
                {
                    case HtmlTokenKind.Start:
                        var f = Open(tok, stack);
                        if (f?.Tokens is not null) { cap = f; depth = 0; }
                        break;
                    case HtmlTokenKind.End:
                        Close(tok.Name, stack);
                        break;
                    default:
                        if (stack.Any(x => x.Role == Role.Skip)) continue;
                        Text(tok.Text);
                        break;
                }
            }
            if (cap is not null) Decide(cap, stack); // unclosed at the end of the file
        }

        void Apply((int Book, int Chapter) t)
        {
            if (t.Book < 0) { EndBook(); return; }
            if (t.Book > 0) StartBook(t.Book, fromToc: true);
            if (t.Chapter > 0) StartChapter(t.Chapter);
        }

        /// <summary>Opens an element: pushed on the stack, or returned as a capture (not pushed) to be decided at its end.</summary>
        Frame? Open(HtmlToken tok, List<Frame> stack)
        {
            var name = tok.Name;
            var classes = tok.Attr("class").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var type = tok.Attr("epub:type").ToLowerInvariant();
            var id = tok.Attr("id");
            bool skipping = stack.Any(f => f.Role == Role.Skip);

            if (!skipping && id.Length > 0)
            {
                if (_toc.Targets.TryGetValue(_file + "#" + id, out var target)) Apply(target);
                IdMarker(id, name);
            }
            if (name is "br" && !skipping) _v.Space();
            if (tok.SelfClosing) return null;

            // Red and italic carry down to everything nested inside (an italic supplied word inside the words of
            // Jesus stays red).
            var f = new Frame { Name = name, Red = stack.Count > 0 && stack[^1].Red, Italic = stack.Count > 0 && stack[^1].Italic, Start = tok };
            if (IsRed(name, classes, tok)) f.Red = true;
            if (IsItalic(name, classes, tok)) f.Italic = true;
            bool block = name is "div" or "p" or "section" or "li" or "blockquote" or "article" or "td" or "table" or "ol" or "ul";

            if (skipping || IsNote(name, classes, type)) f.Role = Role.Skip;
            else if (name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6" || IsHeadingClass(classes)) f.Role = Role.Heading;
            else if (IsVerseClass(classes) && !block) f.Role = Role.VerseNumber;
            else if (IsChapterClass(classes) && (!block || IsChapterNumberBlock(classes))) f.Role = Role.ChapterNumber;
            else if (name == "sup") f.Role = Role.Sup;
            else if (name == "a" && tok.Attr("href").Length > 0) { f.Role = Role.Link; f.Href = tok.Attr("href"); }
            else if (name is "p" or "div" or "li" or "blockquote" or "tr" or "dd" or "dt")
            {
                if (name is "p" or "blockquote") _v.Paragraph();
                _v.Space();
            }
            if (f.Role is Role.Heading or Role.VerseNumber or Role.ChapterNumber or Role.Sup or Role.Link)
            {
                f.Tokens = new List<HtmlToken>();
                return f;
            }
            stack.Add(f);
            Refresh(stack);
            return f;
        }

        void Close(string name, List<Frame> stack)
        {
            int at = stack.FindLastIndex(f => f.Name == name);
            if (at < 0) return;
            while (stack.Count > at)
            {
                var f = stack[^1];
                stack.RemoveAt(stack.Count - 1);
                Refresh(stack);
                if (f.Role != Role.Skip && f.Name is "p" or "div" or "li" or "blockquote") _v.Space();
            }
        }

        /// <summary>The text inside a capture, without notes (and, for headings, without superscripts: note letters).</summary>
        static string CapturedText(List<HtmlToken> tokens, bool heading)
        {
            var sb = new StringBuilder();
            int skip = 0;
            var open = new Stack<bool>();
            foreach (var t in tokens)
            {
                if (t.Kind == HtmlTokenKind.Start && !t.SelfClosing)
                {
                    var classes = t.Attr("class").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    bool s = IsNote(t.Name, classes, t.Attr("epub:type").ToLowerInvariant()) || heading && t.Name == "sup";
                    open.Push(s);
                    if (s) skip++;
                }
                else if (t.Kind == HtmlTokenKind.End && open.Count > 0) { if (open.Pop()) skip--; }
                else if (t.Kind == HtmlTokenKind.Text && skip == 0) sb.Append(t.Text);
                else if (t.Kind == HtmlTokenKind.Start && t.SelfClosing && t.Name == "br") sb.Append(' ');
            }
            return HtmlLite.Collapse(sb.ToString()).Trim();
        }

        static readonly Regex ChapterVerse = new(@"^(\d{1,3})[:.](\d{1,3})$", RegexOptions.CultureInvariant);

        /// <summary>Decides what a captured element was: a heading, a verse or chapter number, a note marker, or text after all (replayed).</summary>
        void Decide(Frame f, List<Frame> stack)
        {
            var tokens = f.Tokens!;
            var text = CapturedText(tokens, f.Role == Role.Heading);
            switch (f.Role)
            {
                case Role.Heading:
                    // Only main headings (and book-title classes) start a book: a section heading that happens to be a
                    // book's name ("Jonah" in Matthew 12) mustn't.
                    var cls = f.Start?.Attr("class").ToLowerInvariant() ?? "";
                    Heading(text, f.Name is "h1" or "h2" || cls.Contains("book") || cls.Contains("title") && !cls.Contains("psalm") || cls.Split(' ').Any(c => c is "mt" or "mt1" or "toc1"));
                    return; // headings are never verse text
                case Role.Link:
                    // A verse number as a link ("<a href="…#v35">35</a>"): the next verse starts (the same one again is
                    // a repeat of its id or number). Only inside the text of a chapter, so a chapter index ("1 2 3 …")
                    // isn't read as verses.
                    if (VerseNum.Match(text) is { Success: true } lv && !tokens.Any(t => t.Kind == HtmlTokenKind.Start && IsVerseClass(t.Attr("class").ToLowerInvariant().Split(' '))))
                    {
                        int n = int.Parse(lv.Groups[1].Value, CultureInfo.InvariantCulture);
                        if (_v.Open && _chapter > 0 && n == _verse + 1) { StartVerse(n, false); return; }
                        if (_v.Open && n == _verse) return;
                    }
                    // A short link ("a", "*", "†", "12") jumping within the book is a note or cross reference.
                    if (text.Length <= 3 && f.Href.Contains('#') && !tokens.Any(t => t.Kind == HtmlTokenKind.Start && IsVerseClass(t.Attr("class").ToLowerInvariant().Split(' ')))) return;
                    break;
                default:
                    var cv = ChapterVerse.Match(text);
                    if (cv.Success && f.Role != Role.Sup)
                    {
                        StartChapter(int.Parse(cv.Groups[1].Value, CultureInfo.InvariantCulture));
                        StartVerse(int.Parse(cv.Groups[2].Value, CultureInfo.InvariantCulture), true);
                        return;
                    }
                    if (f.Role == Role.ChapterNumber && ChapterNumber(text) is int c) { StartChapter(c); return; }
                    var m = VerseNum.Match(text);
                    if (m.Success && f.Role != Role.ChapterNumber)
                    {
                        StartVerse(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), f.Role == Role.VerseNumber);
                        return;
                    }
                    // Letters or symbols in a bare superscript are note markers.
                    if (f.Role == Role.Sup && !tokens.Any(t => t.Kind == HtmlTokenKind.Start && (IsVerseClass(t.Attr("class").ToLowerInvariant().Split(' ')) || t.Attributes.ContainsKey("id")))) return;
                    break;
            }
            // Not a marker after all (a verse wrapper, a drop-cap letter, a link around words): read what's inside.
            var plain = new Frame { Name = f.Name, Role = Role.Plain, Red = f.Red, Italic = f.Italic };
            stack.Add(plain);
            Refresh(stack);
            Process(tokens, stack);
            int at = stack.IndexOf(plain);
            if (at >= 0) { while (stack.Count > at) stack.RemoveAt(stack.Count - 1); }
            Refresh(stack);
        }

        void Heading(string text, bool bookLevel)
        {
            if (text.Length == 0) return;
            if (BibleBookNames.Match(text) is { } m)
            {
                if (bookLevel || _book == 0) StartBook(m.Book.Number, fromToc: false);
                if (m.Book.Number == _book && m.Chapter > 0) StartChapter(m.Chapter);
                return;
            }
            if (_book > 0 && ChapterNumber(text) is int c) { StartChapter(c); return; }
            if (bookLevel) _v.End(); // "Glossary", "Book Two" (of the Psalms): the verse before it has ended
        }

        void IdMarker(string id, string element)
        {
            Match m;
            if ((m = IdBcv.Match(id)).Success)
            {
                int b = int.Parse(m.Groups[1].Value), c = int.Parse(m.Groups[2].Value), v = int.Parse(m.Groups[3].Value);
                if (b is >= 1 and <= 66 && c > 0)
                {
                    StartBook(b, fromToc: true);
                    StartChapter(c);
                    if (v > 0) StartVerse(v, true);
                }
                return;
            }
            if ((m = IdChapterVerse.Match(id)).Success)
            {
                var prefix = id[..id.IndexOfAny(new[] { '.', '_', ':', '-' })];
                if (BibleBooks.ByOsis(prefix) is { } ob) StartBook(ob.Number, fromToc: true);
                else if (prefix.Length >= 3 && BibleBookNames.Match(prefix) is { } bm) StartBook(bm.Book.Number, fromToc: true);
                else if (!(prefix.Equals("v", StringComparison.OrdinalIgnoreCase) || prefix.Equals("verse", StringComparison.OrdinalIgnoreCase) || prefix.Equals("cv", StringComparison.OrdinalIgnoreCase))) return;
                StartChapter(int.Parse(m.Groups[1].Value));
                StartVerse(int.Parse(m.Groups[2].Value), true);
                return;
            }
            if ((m = IdVerse.Match(id)).Success && element is "span" or "a" or "sup" or "b" or "strong" or "small")
            {
                StartVerse(int.Parse(m.Groups[1].Value), true);
                return;
            }
            if ((m = IdChapter.Match(id)).Success) StartChapter(int.Parse(m.Groups[1].Value));
        }

        static bool IsChapterNumberBlock(string[] classes) => classes.Any(c => c is "c" or "cn" or "cnum" || c.Contains("num") || c.Contains("drop") || c.Contains("label"));


        // ── classes ──

        static bool IsNote(string name, string[] classes, string type)
        {
            if (name is "head" or "script" or "style" or "aside" or "nav" or "rt" or "rp") return true;
            if (type.Length > 0 && (type.Contains("noteref") || type.Contains("footnote") || type.Contains("endnote") || type.Contains("rearnote")
                || type.Split(' ').Contains("note") || type.Contains("pagebreak") || type.Contains("annoref") || type.Contains("annotation") || type.Contains("biblioref"))) return true;
            foreach (var c in classes)
            {
                if (c is "fn" or "fnref" or "fnmark" or "f" or "x" or "xref" or "xr" or "crossref" or "cross-ref" or "cross-reference" or "crossreference"
                    or "note" or "notes" or "footnote" or "footnotes" or "footnote-ref" or "fnote" or "cf" or "noteref" or "notemark" or "pagenum"
                    or "page-number" or "pagebreak" or "hidden" or "hide" or "studynote" or "study-note" or "tn" or "sn") return true;
                if (c.StartsWith("footnote") || c.StartsWith("crossref") || c.StartsWith("cross-ref") || c.StartsWith("xref") || c.EndsWith("-note")
                    || c.EndsWith("_note") || c.StartsWith("note-") || c.StartsWith("fn-") || c.StartsWith("fnref")) return true;
            }
            return false;
        }

        static bool IsHeadingClass(string[] classes) => classes.Any(c =>
            c is "heading" or "head" or "subhead" or "subheading" or "sectionhead" or "section-head" or "section-heading" or "hdg" or "sh" or "s" or "s1" or "s2" or "s3"
                or "ms" or "mt" or "mt1" or "mt2" or "title" or "booktitle" or "book-title" or "bookname" or "book-name" or "chapter-title" or "chaptertitle"
                or "psalm-title" or "psalmtitle" or "d" or "r" or "mr" or "acrostic" or "intro" or "introduction" or "ip" or "is"
            || c.StartsWith("heading") || c.StartsWith("subhead") || c.StartsWith("sectionhead") || c.StartsWith("section-head") || c.EndsWith("-heading"));

        static bool IsVerseClass(string[] classes) => classes.Any(c =>
            c is "v" or "vn" or "vs" or "vnum" or "v-num" or "vno" or "verse-num" or "versenum" or "verse-number" or "versenumber" or "verseno" or "verse_num" or "verse"
                or "vers" or "vers-num" or "versnum" or "vv" or "vsnum" or "reftext" or "ref-text" or "vnumber" or "v-number" or "verse_number" or "verse-no" or "verse_no"
            || c.StartsWith("versenum") || c.StartsWith("verse-num") || c.StartsWith("verse_num") || c.StartsWith("vnum"));

        static bool IsChapterClass(string[] classes) => classes.Any(c =>
            c is "c" or "cn" or "chapnum" or "chap-num" or "chapter-num" or "chapternum" or "chapter-number" or "chapternumber" or "chapno" or "chapter"
                or "chap" or "dropcap" or "drop-cap" or "drop" or "dc" or "initial" or "chapter-label" or "cnum"
            || c.StartsWith("chapternum") || c.StartsWith("chapter-num") || c.StartsWith("chapnum") || c.StartsWith("dropcap") || c.StartsWith("drop-cap")
            || c is "chapterlabel" or "chaplabel" or "psalmlabel" or "chapter_label" or "chapter-label" or "psalm-label" or "chapnumber");

        static readonly string[] RedNames = { "woj", "wj", "red", "redletter", "red-letter", "red_letter", "words-of-jesus", "wordsofjesus", "jesuswords", "jesus", "christ", "words-of-christ", "wordsofchrist", "rl", "redtext", "red-text", "woc", "jesus-words", "red-letters" };

        static bool IsRed(string name, string[] classes, HtmlToken tok)
        {
            if (classes.Any(c => RedNames.Contains(c) || c.StartsWith("woj") || c.StartsWith("red-letter") || c.StartsWith("redletter"))) return true;
            var style = tok.Attr("style").Replace(" ", "").ToLowerInvariant();
            if (style.Contains("color:") && IsRedColour(style[(style.IndexOf("color:") + 6)..])) return true;
            if (name == "font" && IsRedColour(tok.Attr("color").ToLowerInvariant())) return true;
            return false;
        }

        void Refresh(List<Frame> stack)
        {
            _red = stack.Any(x => x.Red);
            _italic = stack.Any(x => x.Italic);
        }

        static bool IsItalic(string name, string[] classes, HtmlToken tok)
        {
            if (name is "i" or "em") return true;
            if (classes.Any(c => c is "add" or "added" or "supplied" or "it" or "i" or "ital" or "italic" or "italics" or "em" || c.StartsWith("italic") || c.StartsWith("supplied"))) return true;
            return tok.Attr("style").Replace(" ", "").ToLowerInvariant().Contains("font-style:italic");
        }

        static bool IsRedColour(string v)
        {
            v = v.Split(';')[0].Trim();
            if (v is "red" or "darkred" or "crimson" or "firebrick" or "maroon") return true;
            if (v.StartsWith("#"))
            {
                var h = v[1..];
                if (h.Length == 3) h = string.Concat(h.Select(c => $"{c}{c}"));
                if (h.Length == 6 && int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                {
                    int r = rgb >> 16 & 255, g = rgb >> 8 & 255, b = rgb & 255;
                    return r >= 0x80 && g < 0x50 && b < 0x50;
                }
            }
            if (v.StartsWith("rgb("))
            {
                var parts = v[4..].TrimEnd(')').Split(',');
                if (parts.Length >= 3 && int.TryParse(parts[0], out var r) && int.TryParse(parts[1], out var g) && int.TryParse(parts[2], out var b))
                    return r >= 0x80 && g < 0x50 && b < 0x50;
            }
            return false;
        }

        // ── the result ──

        public EpubBible Finish(Package pkg)
        {
            _v.End();
            var verses = _order.Select(id => _verses[id]).OrderBy(v => BibleText.Id(v.Book, v.Chapter, v.Verse)).ToList();
            var books = new List<EpubBookReport>();
            foreach (var g in verses.GroupBy(v => v.Book).OrderBy(g => g.Key))
            {
                var b = BibleBooks.Get(g.Key);
                var have = g.Select(v => v.Chapter).Distinct().ToHashSet();
                var missing = Enumerable.Range(1, b.Chapters).Where(c => !have.Contains(c)).ToList();
                books.Add(new EpubBookReport(g.Key, have.Count, g.Count(), missing));
                if (missing.Count > 0)
                    Issue($"{b.Name}: chapter{(missing.Count == 1 ? "" : "s")} {Ranges(missing)} not found.");
                var extra = have.Where(c => c > b.Chapters).OrderBy(c => c).ToList();
                if (extra.Count > 0) Issue($"{b.Name}: chapter{(extra.Count == 1 ? "" : "s")} {Ranges(extra)} found beyond the usual {b.Chapters} (they can't be opened from the chapter list).");
                foreach (var c in have.Where(c => c <= b.Chapters).OrderBy(c => c))
                {
                    var nums = g.Where(v => v.Chapter == c).Select(v => v.Verse).ToHashSet();
                    int expected = b.Verses(c), found = nums.Count;
                    // Modern translations leave out a few verses (Matthew 17:21 and others) and number some differently: only big gaps are worth a line.
                    if (found < expected - 3 || found < expected * 0.8)
                        Issue($"{b.Name} {c}: {found} of {expected} verses found.");
                }
            }
            var absent = BibleBooks.All.Where(b => !books.Any(x => x.Book == b.Number)).ToList();
            if (absent.Count == 66) Issue("No books of the Bible were recognised: the book's headings and contents didn't name them.");
            else if (absent.Count == 27 && absent.All(b => b.NewTestament)) Issue("Old Testament only: no New Testament books were found.");
            else if (absent.Count == 39 && absent.All(b => !b.NewTestament)) Issue("New Testament only: no Old Testament books were found.");
            else if (absent.Count > 0) Issue("Books not found: " + string.Join(", ", absent.Take(12).Select(b => b.Name)) + (absent.Count > 12 ? $" and {absent.Count - 12} more" : "") + ".");
            if (_droppedMarkers > 25) Issue($"{_droppedMarkers} superscript numbers weren't used as verse numbers (notes, references or repeats).");
            if (_inferred) Issue("Some chapters had no chapter numbers that could be read: they were counted from verse 1 starting again.");
            if (_unplaced > 0) Issue($"{_unplaced:N0} verse number{(_unplaced == 1 ? "" : "s")} outside the 66 books were left out (front matter, introductions, the Apocrypha or a glossary).");
            var lang = pkg.Language.Length > 0 ? pkg.Language.Split('-')[0].ToLowerInvariant() : "en";
            return new EpubBible
            {
                Title = pkg.Title, Language = lang, Publisher = pkg.Publisher, Abbreviation = SuggestAbbreviation(pkg.Title),
                Verses = verses, Books = books, Issues = _issues.ToList(), RedLetters = _anyRed,
            };
        }
    }

    static string Ranges(List<int> n)
    {
        var parts = new List<string>();
        for (int i = 0; i < n.Count; i++)
        {
            int start = n[i];
            while (i + 1 < n.Count && n[i + 1] == n[i] + 1) i++;
            parts.Add(start == n[i] ? start.ToString(CultureInfo.InvariantCulture) : $"{start}–{n[i]}");
        }
        return parts.Count > 6 ? string.Join(", ", parts.Take(6)) + "…" : string.Join(", ", parts);
    }

    static readonly (string Phrase, string Abbr)[] Known =
    {
        ("new king james", "NKJV"), ("king james", "KJV"), ("english standard", "ESV"), ("new international reader", "NIrV"), ("new international", "NIV"),
        ("new living", "NLT"), ("christian standard", "CSB"), ("holman christian", "HCSB"), ("new american standard", "NASB"), ("legacy standard", "LSB"),
        ("new revised standard", "NRSV"), ("revised standard", "RSV"), ("amplified", "AMP"), ("the message", "MSG"), ("new english translation", "NET"),
        ("net bible", "NET"), ("good news", "GNT"), ("contemporary english", "CEV"), ("new century", "NCV"), ("modern english version", "MEV"),
        ("world english", "WEB"), ("berean", "BSB"), ("new american bible", "NABRE"), ("jerusalem bible", "NJB"), ("tree of life", "TLV"),
        ("reina-valera", "RVR"), ("reina valera", "RVR"), ("nueva versión internacional", "NVI"), ("nueva version internacional", "NVI"),
        ("nueva traducción viviente", "NTV"), ("la biblia de las américas", "LBLA"), ("louis segond", "LSG"), ("lutherbibel", "LUT"), ("elberfelder", "ELB"),
    };

    /// <summary>"The Holy Bible, New King James Version" → "NKJV"; otherwise the title's initials ("My Study Bible" → "MSB").</summary>
    public static string SuggestAbbreviation(string title)
    {
        var t = (title ?? "").ToLowerInvariant();
        foreach (var (phrase, abbr) in Known) if (t.Contains(phrase)) return abbr;
        // "ESV Bible", "The NIV Study Bible": the abbreviation is in the title.
        var known = Known.Select(k => k.Abbr).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (Match w in Regex.Matches(title ?? "", @"\b[A-Za-z]{2,6}\b"))
            if (w.Value.All(char.IsUpper) && known.Contains(w.Value)) return known.First(k => k.Equals(w.Value, StringComparison.OrdinalIgnoreCase));
        var words = Regex.Matches(title ?? "", @"\p{L}[\p{L}'’]*").Select(m => m.Value)
            .Where(w => !new[] { "the", "holy", "of", "and", "a", "edition", "la", "de", "el", "le", "die", "der" }.Contains(w.ToLowerInvariant())).ToList();
        var initials = string.Concat(words.Select(w => char.ToUpperInvariant(w[0])));
        return initials.Length is >= 2 and <= 6 ? initials : "MINE";
    }
}

/// <summary>
/// Translations the user imported from their own EPUBs. They live only in the Bible's local data folder (one SQLite
/// file each, "user-nkjv.bible.db", with their name and language in its metadata) and are registered here when the
/// app starts so every feature finds them like the downloaded ones (<see cref="BibleCatalog.Get"/>).
/// </summary>
public static class BibleUserTranslations
{
    public const string Prefix = "user-";
    static readonly List<BibleTranslation> List = new();
    static readonly object Gate = new();

    public static IReadOnlyList<BibleTranslation> All { get { lock (Gate) return List.ToList(); } }

    public static BibleTranslation? Get(string id) { lock (Gate) return List.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase)); }

    public static void Register(BibleTranslation t)
    {
        lock (Gate)
        {
            List.RemoveAll(x => x.Id.Equals(t.Id, StringComparison.OrdinalIgnoreCase));
            List.Add(t);
        }
    }

    public static void Unregister(string id) { lock (Gate) List.RemoveAll(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)); }

    /// <summary>A new id from the abbreviation ("NKJV" → "user-nkjv", then "user-nkjv-2").</summary>
    public static string NewId(string abbreviation, IEnumerable<string> taken)
    {
        var slug = new string((abbreviation ?? "").ToLowerInvariant().Select(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : '-').ToArray()).Trim('-');
        if (slug.Length == 0) slug = "bible";
        if (slug.Length > 24) slug = slug[..24];
        var set = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var id = Prefix + slug;
        for (int i = 2; set.Contains(id); i++) id = Prefix + slug + "-" + i;
        return id;
    }

    static string LanguageName(string lang)
    {
        try { return CultureInfo.GetCultureInfo(lang).NativeName; } catch { return lang; }
    }

    /// <summary>The catalog entry for an imported translation (from its file's metadata).</summary>
    public static BibleTranslation Make(string id, string abbreviation, string name, string language, string source, bool red, long bytes, string sha) =>
        new(id, abbreviation, name, language, LanguageName(language), BibleFormat.Osis, "", sha, bytes,
            "Your own copy, imported from " + source + ". Kept on this PC only, for you.", red,
            "Imported from your EPUB (" + source + ").", Imported: true);

    /// <summary>Reads an imported translation's entry back from its file (null when it isn't one).</summary>
    public static BibleTranslation? FromFile(string path)
    {
        try
        {
            using var t = BibleText.Open(path);
            if (t.Meta("imported-epub") != "1" || t.Meta("id") is not { } id) return null;
            return Make(id, t.Meta("abbreviation") ?? "MINE", t.Meta("name") ?? "My Bible", t.Meta("language") ?? "en", t.Meta("source") ?? "an EPUB",
                t.Meta("red") == "1", new FileInfo(path).Length, t.Meta("sha256") ?? "");
        }
        catch { return null; }
    }

    /// <summary>Writes an imported Bible into <paramref name="folder"/> and registers it. Returns its entry.</summary>
    public static BibleTranslation Save(EpubBible book, string folder, string abbreviation, string name, string language, string sourceFile, string sha256)
    {
        if (!book.Usable) throw new InvalidOperationException(book.Problem ?? "No verses were found in this EPUB.");
        Directory.CreateDirectory(folder);
        var taken = BibleCatalog.All.Select(t => t.Id).Concat(All.Select(t => t.Id));
        var id = NewId(abbreviation, taken);
        var source = sourceFile.Split('/', '\\').Last(); // a Windows path, also when tested elsewhere
        var t = Make(id, abbreviation.Trim(), name.Trim(), language, source, book.RedLetters, 0, sha256);
        var path = Path.Combine(folder, BibleCatalog.FileName(t));
        var tmp = path + ".tmp";
        BibleText.Create(tmp, book.Verses, new Dictionary<string, string>
        {
            ["id"] = id, ["name"] = t.Name, ["abbreviation"] = t.Abbreviation, ["language"] = language, ["license"] = t.License,
            ["source"] = source, ["sha256"] = sha256, ["imported"] = DateTime.UtcNow.ToString("O"), ["imported-epub"] = "1",
            ["red"] = book.RedLetters ? "1" : "0", ["title"] = book.Title, ["schema"] = "1", [BibleVerseText.CleanKey] = BibleVerseText.CleanVersion, [BibleVerseText.RedKey] = BibleVerseText.RedVersion,
        });
        File.Move(tmp, path, true);
        t = t with { Bytes = new FileInfo(path).Length };
        Register(t);
        return t;
    }

    /// <summary>Registers every imported translation found in <paramref name="folder"/> (call once at start-up).</summary>
    public static void LoadFrom(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var f in Directory.EnumerateFiles(folder, Prefix + "*.bible.db"))
        {
            // Imported before 3.2: verse numbers the importer missed are taken off the stored text (once).
            try { BibleVerseText.RepairImportedFile(f); } catch { /* read-only or busy: read it as it is */ }
            if (FromFile(f) is { } t) Register(t);
        }
    }
}
