using System.IO.Compression;
using System.Text;
using Arctolite.Core.Apps.Bible;

namespace Arctolite.UI.Apps.Bible;

/// <summary>
/// The Bible that comes with the app: the World English Bible (public domain, eBible.org; from seven1m/open-bibles, the
/// file the catalog names, checked against its SHA-256), squeezed into the program with its footnotes. It's written out
/// as an ordinary translation the first time, so it can be read, searched and removed like any other.
/// </summary>
static class BuiltIn
{
    public const string Id = "web"; public static BibleTranslation Translation => BibleCatalog.Get(Id)!;
    static Stream? Data(string name) => typeof(BuiltIn).Assembly.GetManifestResourceStream(name);
    static int _count;

    /// <summary>A verse a line: book, chapter, verse, paragraph, words of Jesus, text, then "place:footnote" for each footnote.</summary>
    internal static byte[] Pack(IEnumerable<ImportedVerse> verses)
    {
        var sb = new StringBuilder(); foreach (var v in verses) { sb.Append($"{v.Book}\t{v.Chapter}\t{v.Verse}\t{(v.Paragraph ? 1 : 0)}\t{v.Red}\t{v.Text.Replace('\t', ' ')}"); foreach (var n in v.Notes ?? []) sb.Append('\t').Append(n.At).Append(':').Append(n.Text.Replace('\t', ' ')); sb.Append('\n'); }
        return Squeeze(Encoding.UTF8.GetBytes(sb.ToString()));
    }
    internal static byte[] Squeeze(byte[] data) { var o = new MemoryStream(); using (var b = new BrotliStream(o, CompressionLevel.SmallestSize, true)) b.Write(data); return o.ToArray(); }
    internal static IEnumerable<ImportedVerse> Unpack(Stream packed)
    {
        using var r = new StreamReader(new BrotliStream(packed, CompressionMode.Decompress), Encoding.UTF8);
        while (r.ReadLine() is { } line)
        {
            var p = line.Split('\t'); if (p.Length < 6) continue; List<VerseFootnote>? notes = null; foreach (var n in p.Skip(6)) { int c = n.IndexOf(':'); (notes ??= new()).Add(new(int.Parse(n.AsSpan(0, c)), n[(c + 1)..])); }
            yield return new ImportedVerse(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), p[5], p[4], p[3] == "1") { Notes = notes };
        }
    }
    /// <summary>Writes it into the folder of the texts (off the UI thread; about a second).</summary>
    public static void Write(string folder)
    {
        Directory.CreateDirectory(folder); var to = Path.Combine(folder, BibleCatalog.FileName(Translation)); var tmp = to + ".new" + Interlocked.Increment(ref _count); var t = Translation;
        try
        {
            using var s = Data("web.br") ?? throw new FileNotFoundException("The Bible inside the app is missing. Get a fresh copy of the app."); BibleText.Create(tmp, Unpack(s), new Dictionary<string, string> { ["id"] = t.Id, ["name"] = t.Name, ["abbreviation"] = t.Abbreviation, ["language"] = t.Language, ["license"] = t.License, ["source"] = t.Url, ["sha256"] = t.Sha256, ["schema"] = "1" }); File.Move(tmp, to, true);
        }
        finally { try { File.Delete(tmp); } catch (IOException) { } }
    }
    internal static Stream? Related() => Data("related.br");
}

/// <summary>
/// Which passages belong together: the cross-references of OpenBible.info (CC BY 4.0), the ones their readers voted
/// most helpful first. Read into memory the first time someone asks (about two megabytes), then kept.
/// </summary>
static class CrossReferences
{
    public const string Credit = "Related passages: OpenBible.info, CC BY 4.0";
    static readonly Lazy<Dictionary<int, BibleReference[]>> All = new(Load); static readonly int[] Starts = [.. Offsets()];
    /// <summary>The passages for a verse, best first; empty when there are none. (Slow the first time: ask off the UI thread.)</summary>
    public static IReadOnlyList<BibleReference> For(int book, int chapter, int verse) => All.Value.GetValueOrDefault(BibleText.Id(book, chapter, verse)) ?? [];
    public static int Count => All.Value.Values.Sum(v => v.Length);

    static IEnumerable<int> Offsets() { int n = 0; foreach (var b in BibleBooks.All) for (int c = 1; c <= b.Chapters; c++) { yield return n; n += b.Verses(c); } yield return n; }
    static readonly (int Book, int Chapter)[] Chapters = [.. BibleBooks.All.SelectMany(b => Enumerable.Range(1, b.Chapters).Select(c => (b.Number, c)))];
    /// <summary>A verse's place among all verses, counted from Genesis 1:1; −1 when there's no such verse.</summary>
    static int Place(int book, int chapter, int verse) { int i = Array.IndexOf(Chapters, (book, chapter)); return i < 0 || verse < 1 || verse > Starts[i + 1] - Starts[i] ? -1 : Starts[i] + verse - 1; }
    static (int Book, int Chapter, int Verse) At(int place) { int i = Array.BinarySearch(Starts, place); if (i < 0) i = ~i - 1; return (Chapters[i].Book, Chapters[i].Chapter, place - Starts[i] + 1); }
    static BibleReference Make(int from, int length) { var (b, c, v) = At(from); var (_, c2, v2) = At(from + length); return new(b, c, v, c2 != c ? c2 : null, length > 0 ? v2 : null); }

    static Dictionary<int, BibleReference[]> Load()
    {
        var all = new Dictionary<int, BibleReference[]>(31000); using var s = BuiltIn.Related(); if (s is null) return all; var m = new MemoryStream(); using (var b = new BrotliStream(s, CompressionMode.Decompress)) b.CopyTo(m); var d = m.GetBuffer(); int at = 0, end = (int)m.Length, verse = 0;
        int Next() { int n = 0, shift = 0; while (true) { int x = d[at++]; n |= (x & 127) << shift; if (x < 128) return n; shift += 7; } }
        while (at < end) { verse += Next(); var list = new BibleReference[Next()]; for (int i = 0; i < list.Length; i++) { int from = Next(); list[i] = Make(from, Next()); } var (b, c, v) = At(verse); all[BibleText.Id(b, c, v)] = list; }
        return all;
    }

    /// <summary>OpenBible.info's file ("Gen.1.1 ⇥ Rom.1.19-Rom.1.20 ⇥ 60") made small: the best forty for each verse that more people found helpful than not.</summary>
    internal static byte[] Pack(IEnumerable<string> lines, int most = 40)
    {
        static int P(string s) { var p = s.Split('.'); return p.Length == 3 && BibleBooks.ByOsis(p[0]) is { } b && int.TryParse(p[1], out int c) && int.TryParse(p[2], out int v) ? Place(b.Number, c, v) : -1; }
        var from = new SortedDictionary<int, List<(int From, int Length, int Votes)>>();
        foreach (var l in lines) { var t = l.Split('\t'); if (t.Length < 3 || !int.TryParse(t[2], out int votes) || votes < 1) continue; var ends = t[1].Split('-'); int a = P(t[0]), x = P(ends[0]), y = P(ends[^1]); if (a < 0 || x < 0 || y < x || At(x).Book != At(y).Book) continue; if (!from.TryGetValue(a, out var list)) from[a] = list = new(); list.Add((x, y - x, votes)); }
        var o = new MemoryStream(); void Put(int n) { while (n > 127) { o.WriteByte((byte)(n & 127 | 128)); n >>= 7; } o.WriteByte((byte)n); } int last = 0;
        foreach (var (a, list) in from) { Put(a - last); last = a; var best = list.OrderByDescending(r => r.Votes).ThenBy(r => r.From).Take(most).ToList(); Put(best.Count); foreach (var r in best) { Put(r.From); Put(r.Length); } }
        return BuiltIn.Squeeze(o.ToArray());
    }
}
