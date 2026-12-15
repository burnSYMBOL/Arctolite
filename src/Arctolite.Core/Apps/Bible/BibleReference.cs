using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Bible;

/// <summary>
/// A passage: a whole chapter ("Psalm 23"), a verse ("John 3:16"), a range in a chapter ("1 Corinthians 13:4–7") or
/// across chapters ("John 3:16–4:2").
/// </summary>
public sealed record BibleReference(int Book, int Chapter, int? Verse = null, int? EndChapter = null, int? EndVerse = null)
{
    public BibleBook BookInfo => BibleBooks.Get(Book);

    /// <summary>The first verse (1 for a whole chapter).</summary>
    public int FirstVerse => Verse ?? 1;
    public int LastChapter => EndChapter ?? Chapter;
    /// <summary>The last verse (the chapter's last for a whole chapter, by KJV versification).</summary>
    public int LastVerse => EndVerse ?? (Verse is null ? BookInfo.Verses(LastChapter) : EndChapter is null ? Verse.Value : BookInfo.Verses(LastChapter));
    public bool WholeChapter => Verse is null;

    /// <summary>Verse ids (book·1 000 000 + chapter·1000 + verse) of the first and last verse, for range queries.</summary>
    public int StartId => BibleText.Id(Book, Chapter, FirstVerse);
    public int EndId => BibleText.Id(Book, LastChapter, LastVerse);

    public bool Contains(int book, int chapter, int verse)
    {
        int id = BibleText.Id(book, chapter, verse);
        return id >= StartId && id <= EndId;
    }

    /// <summary>"John 3:16", "1 Corinthians 13:4–7", "Psalms 23", "John 3:16–4:2".</summary>
    public override string ToString() => Format(BookInfo.Name);

    /// <summary>The same with the book's short name ("1Cor 13:4–7").</summary>
    public string ShortText => Format(BookInfo.Short);

    string Format(string bookName)
    {
        var sb = new StringBuilder(bookName == "Psalms" && WholeChapter && EndChapter is null ? "Psalm" : bookName);
        bool single = BookInfo.Chapters == 1;
        if (single && Verse is not null) sb.Append(' ').Append(Verse);
        else
        {
            sb.Append(' ').Append(Chapter);
            if (Verse is not null) sb.Append(':').Append(Verse);
        }
        if (EndChapter is not null && EndChapter != Chapter)
        {
            sb.Append('–').Append(EndChapter);
            if (EndVerse is not null) sb.Append(':').Append(EndVerse);
        }
        else if (EndVerse is not null && EndVerse != Verse) sb.Append('–').Append(EndVerse);
        return sb.ToString();
    }

    // ───────── parsing ─────────

    static readonly Dictionary<string, int> Names = BuildNames();

    static Dictionary<string, int> BuildNames()
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var b in BibleBooks.All)
        {
            d.TryAdd(Key(b.Name), b.Number);
            d.TryAdd(Key(b.Osis), b.Number);
            d.TryAdd(Key(b.Code), b.Number);
            foreach (var a in b.Abbreviations) d.TryAdd(Key(a), b.Number);
        }
        // Common alternatives.
        foreach (var (alias, book) in new[] { ("songofsongs", 22), ("canticleofcanticles", 22), ("psalm", 19), ("revelations", 66), ("revelationofjohn", 66), ("qoheleth", 21), ("philemon", 57), ("phil", 50) })
            d[alias] = book;
        return d;
    }

    /// <summary>A book name as a lookup key: lower case, no spaces or dots, "I/II/III/First…" as digits.</summary>
    static string Key(string s)
    {
        s = s.Trim().ToLowerInvariant().Replace(".", "");
        s = Regex.Replace(s, @"^(iii|3rd|third)\s+", "3");
        s = Regex.Replace(s, @"^(ii|2nd|second)\s+", "2");
        s = Regex.Replace(s, @"^(i|1st|first)\s+", "1");
        return s.Replace(" ", "");
    }

    /// <summary>The book a name means ("1 Cor", "Jn", "Song of Songs", "Psalm"), or null.</summary>
    public static BibleBook? FindBook(string name)
    {
        var k = Key(name);
        if (k.Length == 0) return null;
        if (Names.TryGetValue(k, out var n)) return BibleBooks.Get(n);
        if (k.Length < 3 && !char.IsDigit(k[0])) return null;
        // A unique-enough start of a full name ("Deuter", "Lament", "1 Thessal").
        var match = BibleBooks.All.FirstOrDefault(b => Key(b.Name).StartsWith(k, StringComparison.Ordinal));
        return match;
    }

    static readonly Regex Pattern = new(
        @"^\s*(?<book>(?:(?:[123]|i{1,3}|1st|2nd|3rd|first|second|third)\s*)?[a-z][a-z.\s]*?)\s*(?:(?<c>\d{1,3})(?:\s*[:.]\s*(?<v>\d{1,3}))?(?:\s*[-–—]\s*(?<e1>\d{1,3})(?:\s*[:.]\s*(?<e2>\d{1,3}))?)?)?\s*(?:[,;].*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Reads "John 3:16", "1 Cor 13:4-7", "Ps 23", "Gen 1", "Jude 3", "John 3:16-4:2", "II Kings 2:11", "song of songs 2".
    /// Null when it isn't a reference or the chapter/verse don't exist.
    /// </summary>
    public static BibleReference? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Pattern.Match(text.Trim());
        if (!m.Success) return null;
        var book = FindBook(m.Groups["book"].Value);
        if (book is null) return null;
        int? N(string g) => m.Groups[g].Success ? int.Parse(m.Groups[g].Value) : null;
        int? c = N("c"), v = N("v"), e1 = N("e1"), e2 = N("e2");
        BibleReference r;
        if (c is null) r = new BibleReference(book.Number, 1);
        else if (book.Chapters == 1 && v is null)
            // "Jude 3" is verse 3 (a one-chapter book), and "Jude 1:3" works too.
            r = new BibleReference(book.Number, 1, c, null, e1 is { } end && end != c ? end : null);
        else if (v is null)
            r = e1 is { } ec && ec != c ? new BibleReference(book.Number, c.Value, null, ec) : new BibleReference(book.Number, c.Value);
        else if (e2 is not null)
            r = new BibleReference(book.Number, c.Value, v, e1, e2);
        else
            r = new BibleReference(book.Number, c.Value, v, null, e1 is { } ev && ev != v ? ev : null);
        return r.IsValid ? r : null;
    }

    /// <summary>The chapters and verses exist (KJV versification) and the range runs forwards.</summary>
    public bool IsValid
    {
        get
        {
            var b = BookInfo;
            if (Chapter < 1 || Chapter > b.Chapters || LastChapter < Chapter || LastChapter > b.Chapters) return false;
            if (Verse is { } v && (v < 1 || v > b.Verses(Chapter))) return false;
            if (EndVerse is { } e && (e < 1 || e > b.Verses(LastChapter))) return false;
            return EndId >= StartId;
        }
    }
}
