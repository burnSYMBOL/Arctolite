using System.Text;
using System.Xml;

namespace Arctolite.Core.Apps.Bible;

/// <summary>The formats the downloadable texts come in (XML, or scrollmapper's JSON: books → chapters → verses).</summary>
public enum BibleFormat { Osis, Usfx, Zefania, Json }

/// <summary>
/// One verse as imported: plain text (footnotes, cross references and headings removed), the words of Jesus as
/// character ranges ("start:length,…"; empty when the text doesn't mark them), and whether a paragraph starts here.
/// </summary>
public sealed record ImportedVerse(int Book, int Chapter, int Verse, string Text, string Red, bool Paragraph)
{
    /// <summary>The translators' footnotes, each with its place in the text; null unless they were asked for.</summary>
    public IReadOnlyList<VerseFootnote>? Notes { get; init; }
}

/// <summary>A translators' footnote: how many characters of the verse come before it, and its words.</summary>
public sealed record VerseFootnote(int At, string Text);

/// <summary>
/// Reads OSIS (container or milestone verses), USFX and Zefania XML Bibles into verses, streaming (a 17 MB file
/// never sits in memory as a tree). Only the 66 books of the Protestant canon are kept.
/// </summary>
public static class BibleImport
{
    /// <summary>Elements whose text is never part of the verse: notes, cross references, headings, titles, book metadata.</summary>
    static readonly HashSet<string> Skip = new(StringComparer.Ordinal)
    {
        // USFX
        "f", "fe", "x", "s", "h", "toc", "id", "ide", "rem", "d", "fig", "periph", "cl", "cp", "vp", "ms", "mt", "mr", "r", "sp", "ca", "va",
        // OSIS
        "note", "title", "header", "reference", "milestone",
        // Zefania
        "NOTE", "INFORMATION", "CAPTION", "REMARK", "XREF",
    };

    /// <param name="notes">Keeps the footnotes too (<see cref="ImportedVerse.Notes"/>); left out unless asked for.</param>
    public static IEnumerable<ImportedVerse> Read(Stream xml, BibleFormat format, bool notes = false)
    {
        var merged = new Dictionary<int, ImportedVerse>();
        var order = new List<int>();
        void Add(ImportedVerse v)
        {
            if (v.Text.Length == 0) return;
            int id = BibleText.Id(v.Book, v.Chapter, v.Verse);
            if (merged.TryGetValue(id, out var old))
            {
                // The same verse twice (split by a heading in some sources): join them.
                var shifted = string.Join(",", v.Red.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => { var p = x.Split(':'); return (int.Parse(p[0]) + old.Text.Length + 1) + ":" + p[1]; }));
                merged[id] = old with { Text = old.Text + " " + v.Text, Red = string.Join(",", new[] { old.Red, shifted }.Where(s => s.Length > 0)),
                    Notes = v.Notes is null ? old.Notes : [.. old.Notes ?? [], .. v.Notes.Select(n => n with { At = n.At + old.Text.Length + 1 })] };
            }
            else { merged[id] = v; order.Add(id); }
        }
        var reader = new VerseBuilder(Add) { KeepNotes = notes };
        if (format == BibleFormat.Json) ReadJson(xml, reader);
        else
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true };
            using var r = XmlReader.Create(xml, settings);
            switch (format)
            {
                case BibleFormat.Usfx: ReadUsfx(r, reader); break;
                case BibleFormat.Osis: ReadOsis(r, reader); break;
                default: ReadZefania(r, reader); break;
            }
        }
        reader.End();
        return order.Select(id => merged[id]).ToList();
    }

    /// <summary>Collects one verse's text with whitespace collapsed, tracking red-letter ranges.</summary>
    internal sealed class VerseBuilder(Action<ImportedVerse> emit)
    {
        readonly StringBuilder _text = new();
        /// <summary>Footnotes are kept, not only left out of the text.</summary>
        public bool KeepNotes { get; init; }
        List<VerseFootnote>? _notes;
        public void Note(string text) { text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)); if (_open && text.Length > 0) (_notes ??= new()).Add(new(_text.Length, text)); }
        readonly List<(int Start, int Length)> _red = new();
        /// <summary>Characters in supplied (italic) words: a red range broken only by them is joined at the end.</summary>
        readonly List<bool> _italic = new();
        int _book, _chapter, _verse;
        bool _open, _space, _para, _pendingPara;

        public bool Open => _open;
        public int Book => _book;
        public int Chapter => _chapter;
        public int Verse => _verse;
        public int Length => _text.Length;

        /// <summary>Drops the verse being collected (it isn't emitted).</summary>
        public void Discard()
        {
            _open = false;
            _notes = null;
            _text.Clear();
            _red.Clear();
            _italic.Clear();
        }

        public void Start(int book, int chapter, int verse)
        {
            End();
            (_book, _chapter, _verse) = (book, chapter, verse);
            _open = true;
            _space = false;
            _para = _pendingPara;
            _pendingPara = false;
        }

        /// <summary>A paragraph begins: the next verse to start is marked.</summary>
        public void Paragraph() => _pendingPara = true;

        public void Text(string s, bool red, bool italic = false)
        {
            if (!_open) return;
            foreach (char ch in s)
            {
                if (char.IsWhiteSpace(ch)) { if (_text.Length > 0) _space = true; continue; }
                if (_space) { _text.Append(' '); _italic.Add(false); _space = false; }
                if (red)
                {
                    int at = _text.Length, end = _red.Count > 0 ? _red[^1].Start + _red[^1].Length : -2;
                    // Continue the last range over the space just written between two red words.
                    if (end == at || end == at - 1 && _text[at - 1] == ' ')
                        _red[^1] = (_red[^1].Start, at + 1 - _red[^1].Start);
                    else _red.Add((_text.Length, 1));
                }
                _text.Append(ch);
                _italic.Add(italic);
            }
        }

        /// <summary>Spacing between elements (a line break in poetry, for example).</summary>
        public void Space() { if (_open && _text.Length > 0) _space = true; }

        public void End()
        {
            if (!_open) return;
            _open = false;
            var text = _text.ToString();
            var red = string.Join(",", _red.Select(x => x.Start + ":" + x.Length));
            var italic = _italic.ToArray();
            red = BibleVerseText.MergeRed(text, red, i => i < italic.Length && italic[i]);
            emit(new ImportedVerse(_book, _chapter, _verse, text, red, _para) { Notes = _notes });
            _notes = null;
            _text.Clear();
            _red.Clear();
            _italic.Clear();
        }
    }

    static int FirstNumber(string? s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int n = 0, i = 0;
        while (i < s.Length && !char.IsDigit(s[i])) i++;
        for (; i < s.Length && char.IsDigit(s[i]); i++) n = n * 10 + (s[i] - '0');
        return n;
    }

    /// <summary>Skips the element the reader is on (with its content).</summary>
    static void SkipElement(XmlReader r)
    {
        if (r.IsEmptyElement) return;
        int depth = r.Depth;
        while (r.Read() && !(r.NodeType == XmlNodeType.EndElement && r.Depth == depth)) { }
    }

    /// <summary>A footnote's words, without its own "1:1" or letter; everything else that isn't scripture is passed over.</summary>
    static void SkipOrNote(XmlReader r, VerseBuilder v)
    {
        bool note = v.KeepNotes && v.Open && (r.LocalName is "f" or "NOTE" || r.LocalName == "note" && r.GetAttribute("type") is not ("crossReference" or "cross-reference" or "strongsMarkup"));
        if (!note || r.IsEmptyElement) { SkipElement(r); return; }
        int depth = r.Depth, label = -1; var sb = new StringBuilder();
        while (r.Read() && !(r.NodeType == XmlNodeType.EndElement && r.Depth == depth))
        {
            if (r.NodeType == XmlNodeType.Element && r.LocalName is "fr" && !r.IsEmptyElement && label < 0) label = r.Depth;
            else if (r.NodeType == XmlNodeType.EndElement && r.Depth == label) label = -1;
            else if (label < 0 && r.NodeType is (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)) sb.Append(r.Value);
        }
        v.Note(sb.ToString());
    }

    // ───────── USFX ─────────

    static void ReadUsfx(XmlReader r, VerseBuilder v)
    {
        int book = 0, chapter = 0, wj = 0;
        while (r.Read())
        {
            switch (r.NodeType)
            {
                case XmlNodeType.Element:
                    switch (r.LocalName)
                    {
                        case "book":
                            v.End();
                            book = BibleBooks.ByCode(r.GetAttribute("id") ?? "")?.Number ?? 0;
                            chapter = 0;
                            if (book == 0) SkipElement(r); // front matter, glossary, deuterocanon
                            break;
                        case "c":
                            v.End();
                            chapter = FirstNumber(r.GetAttribute("id"));
                            break;
                        case "v":
                            if (book > 0 && chapter > 0) v.Start(book, chapter, FirstNumber(r.GetAttribute("id")));
                            break;
                        case "ve":
                            v.End();
                            break;
                        case "p" or "q" or "b" or "li" or "pi" or "m" or "mi" or "nb" or "qc" or "qr" or "pc":
                            if (r.LocalName is "p" or "q" or "b") v.Paragraph();
                            v.Space();
                            break;
                        case "wj":
                            if (!r.IsEmptyElement) wj++;
                            break;
                        default:
                            if (Skip.Contains(r.LocalName)) SkipOrNote(r, v);
                            break;
                    }
                    break;
                case XmlNodeType.EndElement:
                    if (r.LocalName == "wj" && wj > 0) wj--;
                    else if (r.LocalName == "book") v.End();
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace:
                    v.Text(r.Value, wj > 0);
                    break;
            }
        }
    }

    // ───────── OSIS ─────────

    static void ReadOsis(XmlReader r, VerseBuilder v)
    {
        int book = 0, chapter = 0;
        var jesus = new HashSet<string>();
        int jesusDepth = 0;
        var containerVerseDepth = -1;
        var containerQ = new Stack<bool>();
        while (r.Read())
        {
            switch (r.NodeType)
            {
                case XmlNodeType.Element:
                    switch (r.LocalName)
                    {
                        case "div" when r.GetAttribute("type") == "book":
                            v.End();
                            book = BibleBooks.ByOsis(r.GetAttribute("osisID") ?? "")?.Number ?? 0;
                            chapter = 0;
                            if (book == 0) SkipElement(r);
                            break;
                        case "chapter":
                            if (r.GetAttribute("eID") is not null) { v.End(); break; }
                            v.End();
                            chapter = OsisPart(r.GetAttribute("osisID"), 1);
                            break;
                        case "verse":
                            if (r.GetAttribute("eID") is not null) { v.End(); break; }
                            if (r.GetAttribute("osisID") is not { } id) break;
                            if (book == 0) break;
                            int ch = OsisPart(id, 1), vs = OsisPart(id, 2);
                            if (ch > 0) chapter = ch;
                            v.Start(book, chapter, vs);
                            if (!r.IsEmptyElement && r.GetAttribute("sID") is null) containerVerseDepth = r.Depth;
                            break;
                        case "q":
                            bool isJesus = string.Equals(r.GetAttribute("who"), "Jesus", StringComparison.OrdinalIgnoreCase);
                            if (r.GetAttribute("eID") is { } eid) { if (jesus.Remove(eid)) jesusDepth = Math.Max(0, jesusDepth - 1); }
                            else if (r.GetAttribute("sID") is { } sid) { if (isJesus) { jesus.Add(sid); jesusDepth++; } }
                            else if (!r.IsEmptyElement) { containerQ.Push(isJesus); if (isJesus) jesusDepth++; }
                            break;
                        case "p" or "lg":
                            v.Paragraph();
                            v.Space();
                            break;
                        case "l" or "lb":
                            v.Space();
                            break;
                        default:
                            if (Skip.Contains(r.LocalName)) SkipOrNote(r, v);
                            break;
                    }
                    break;
                case XmlNodeType.EndElement:
                    if (r.LocalName == "verse" && r.Depth == containerVerseDepth) { v.End(); containerVerseDepth = -1; }
                    else if (r.LocalName == "q" && containerQ.Count > 0) { if (containerQ.Pop()) jesusDepth = Math.Max(0, jesusDepth - 1); }
                    else if (r.LocalName == "div") v.End();
                    else if (r.LocalName is "l") v.Space();
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace:
                    v.Text(r.Value, jesusDepth > 0);
                    break;
            }
        }
    }

    /// <summary>"John.3.16" → part 1 = 3, part 2 = 16 (0 when missing).</summary>
    static int OsisPart(string? osisId, int part)
    {
        if (osisId is null) return 0;
        var first = osisId.Split(' ')[0].Split('.');
        return first.Length > part && int.TryParse(first[part], out var n) ? n : 0;
    }

    // ───────── Zefania ─────────

    static void ReadZefania(XmlReader r, VerseBuilder v)
    {
        int book = 0, chapter = 0;
        while (r.Read())
        {
            switch (r.NodeType)
            {
                case XmlNodeType.Element:
                    switch (r.LocalName)
                    {
                        case "BIBLEBOOK":
                            v.End();
                            int n = FirstNumber(r.GetAttribute("bnumber"));
                            book = n is >= 1 and <= 66 ? n : 0;
                            if (book == 0) SkipElement(r);
                            break;
                        case "CHAPTER":
                            v.End();
                            chapter = FirstNumber(r.GetAttribute("cnumber"));
                            break;
                        case "VERS":
                            if (book > 0 && chapter > 0) v.Start(book, chapter, FirstNumber(r.GetAttribute("vnumber")));
                            if (r.IsEmptyElement) v.End();
                            break;
                        case "BR":
                            v.Space();
                            break;
                        default:
                            if (Skip.Contains(r.LocalName)) SkipOrNote(r, v);
                            break;
                    }
                    break;
                case XmlNodeType.EndElement:
                    if (r.LocalName == "VERS") v.End();
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace:
                    v.Text(r.Value, false);
                    break;
            }
        }
    }

    // ───────── JSON (scrollmapper/bible_databases) ─────────

    /// <summary>
    /// The book for one of scrollmapper's names ("I Samuel", "Song of Solomon", "Revelation of John"); null for books
    /// outside the 66 (the deuterocanon), which are left out like in the other formats.
    /// </summary>
    public static BibleBook? BookFromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = name.Trim();
        foreach (var (roman, digit) in new[] { ("III ", "3 "), ("II ", "2 "), ("I ", "1 ") })
            if (n.StartsWith(roman, StringComparison.Ordinal)) { n = digit + n[roman.Length..]; break; }
        if (n.Equals("Revelation of John", StringComparison.OrdinalIgnoreCase)) n = "Revelation";
        if (n.Equals("Psalm", StringComparison.OrdinalIgnoreCase)) n = "Psalms";
        if (n.Equals("Song of Songs", StringComparison.OrdinalIgnoreCase)) n = "Song of Solomon";
        return BibleBooks.All.FirstOrDefault(b => b.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>{"translation": "...", "books": [{"name": "Genesis", "chapters": [{"chapter": 1, "verses": [{"verse": 1, "text": "..."}]}]}]}</summary>
    static void ReadJson(Stream json, VerseBuilder v)
    {
        using var d = System.Text.Json.JsonDocument.Parse(json, new System.Text.Json.JsonDocumentOptions { AllowTrailingCommas = true });
        if (!d.RootElement.TryGetProperty("books", out var books) || books.ValueKind != System.Text.Json.JsonValueKind.Array) return;
        static int Num(System.Text.Json.JsonElement e, string name) =>
            e.TryGetProperty(name, out var x) && x.ValueKind == System.Text.Json.JsonValueKind.Number && x.TryGetInt32(out var n) ? n : 0;
        foreach (var b in books.EnumerateArray())
        {
            if (BookFromName(b.TryGetProperty("name", out var nm) ? nm.GetString() : null) is not { } book) continue;
            if (!b.TryGetProperty("chapters", out var chapters) || chapters.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
            foreach (var c in chapters.EnumerateArray())
            {
                int chapter = Num(c, "chapter");
                if (chapter <= 0 || !c.TryGetProperty("verses", out var verses) || verses.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                foreach (var verse in verses.EnumerateArray())
                {
                    int n = Num(verse, "verse");
                    if (n <= 0 || !verse.TryGetProperty("text", out var t) || t.ValueKind != System.Text.Json.JsonValueKind.String) continue;
                    v.Start(book.Number, chapter, n);
                    v.Text(t.GetString() ?? "", false);
                    v.End();
                }
            }
        }
    }
}
