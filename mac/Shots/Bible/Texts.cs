using System.Text;
using Arctolite.Core.Apps.Bible;

namespace Arctolite.Checks;

/// <summary>
/// Whole Bibles for the checks, made here so nothing is downloaded: all 66 books with the right number of chapters and
/// verses. Well-known passages have the King James words (public domain); the rest is made of its commonest words.
/// </summary>
static class Texts
{
    public static readonly Dictionary<string, string[]> Known = new()
    {
        ["1 1"] = ["In the beginning God created the heaven and the earth.", "And the earth was without form, and void; and darkness was upon the face of the deep. And the Spirit of God moved upon the face of the waters.", "And God said, Let there be light: and there was light.", "And God saw the light, that it was good: and God divided the light from the darkness.", "And God called the light Day, and the darkness he called Night. And the evening and the morning were the first day."],
        ["19 23"] = ["The LORD is my shepherd; I shall not want.", "He maketh me to lie down in green pastures: he leadeth me beside the still waters.", "He restoreth my soul: he leadeth me in the paths of righteousness for his name’s sake.", "Yea, though I walk through the valley of the shadow of death, I will fear no evil: for thou art with me; thy rod and thy staff they comfort me.", "Thou preparest a table before me in the presence of mine enemies: thou anointest my head with oil; my cup runneth over.", "Surely goodness and mercy shall follow me all the days of my life: and I will dwell in the house of the LORD for ever."],
        ["43 3"] = ["There was a man of the Pharisees, named Nicodemus, a ruler of the Jews:", "The same came to Jesus by night, and said unto him, Rabbi, we know that thou art a teacher come from God: for no man can do these miracles that thou doest, except God be with him.", "Jesus answered and said unto him, *Verily, verily, I say unto thee, Except a man be born again, he cannot see the kingdom of God.*", "Nicodemus saith unto him, How can a man be born when he is old? can he enter the second time into his mother’s womb, and be born?", "Jesus answered, *Verily, verily, I say unto thee, Except a man be born of water and of the Spirit, he cannot enter into the kingdom of God.*", "*That which is born of the flesh is flesh; and that which is born of the Spirit is spirit.*", "*Marvel not that I said unto thee, Ye must be born again.*", "*The wind bloweth where it listeth, and thou hearest the sound thereof, but canst not tell whence it cometh, and whither it goeth: so is every one that is born of the Spirit.*", "Nicodemus answered and said unto him, How can these things be?", "Jesus answered and said unto him, *Art thou a master of Israel, and knowest not these things?*", "*Verily, verily, I say unto thee, We speak that we do know, and testify that we have seen; and ye receive not our witness.*", "*If I have told you earthly things, and ye believe not, how shall ye believe, if I tell you of heavenly things?*", "*And no man hath ascended up to heaven, but he that came down from heaven, even the Son of man which is in heaven.*", "*And as Moses lifted up the serpent in the wilderness, even so must the Son of man be lifted up:*", "*That whosoever believeth in him should not perish, but have eternal life.*", "*For God so loved the world, that he gave his only begotten Son, that whosoever believeth in him should not perish, but have everlasting life.*", "*For God sent not his Son into the world to condemn the world; but that the world through him might be saved.*", "*He that believeth on him is not condemned: but he that believeth not is condemned already, because he hath not believed in the name of the only begotten Son of God.*"],
        ["43 11"] = [.. Enumerable.Repeat("", 34), "Jesus wept."],
        ["46 13"] = ["Though I speak with the tongues of men and of angels, and have not charity, I am become as sounding brass, or a tinkling cymbal.", "And though I have the gift of prophecy, and understand all mysteries, and all knowledge; and though I have all faith, so that I could remove mountains, and have not charity, I am nothing.", "And though I bestow all my goods to feed the poor, and though I give my body to be burned, and have not charity, it profiteth me nothing.", "Charity suffereth long, and is kind; charity envieth not; charity vaunteth not itself, is not puffed up,", "Doth not behave itself unseemly, seeketh not her own, is not easily provoked, thinketh no evil;", "Rejoiceth not in iniquity, but rejoiceth in the truth;", "Beareth all things, believeth all things, hopeth all things, endureth all things."],
        ["19 119"] = ["Blessed are the undefiled in the way, who walk in the law of the LORD.", "Blessed are they that keep his testimonies, and that seek him with the whole heart.", "They also do no iniquity: they walk in his ways."],
    };
    static readonly string[] W = "the and of that to in he shall unto for his lord they be is him not them with it all thou thy was god which my me said but ye their have thee from as are when this out were by you up there hath then people came had house on into children her come one we before your also day land men israel king man went make eat over go these saying if she against our made know upon among after now did hand son things earth words fathers heart water light bread name way".Split(' ');
    static readonly string[] Names = ["Moses", "David", "Judah", "Aaron", "Jacob", "Joseph", "Abraham", "Solomon", "Samuel", "Pharaoh", "Jerusalem", "Zion", "Peter", "Paul"];

    public static List<ImportedVerse> Make(int seed, bool red, Func<int, bool>? books = null)
    {
        var all = new List<ImportedVerse>(32000);
        foreach (var b in BibleBooks.All.Where(b => books?.Invoke(b.Number) ?? true)) for (int c = 1; c <= b.Chapters; c++) { Known.TryGetValue($"{b.Number} {c}", out var known); for (int v = 1; v <= b.Verses(c); v++)
        {
            var r = new Random(BibleText.Id(b.Number, c, v) * 7 + seed); string t = seed == 0 && known is not null && v <= known.Length ? known[v - 1] : "", marks = "";
            if (t == "") { var sb = new StringBuilder(); int n = 8 + r.Next(28); for (int i = 0; i < n; i++) { var w = r.Next(14) == 0 ? Names[r.Next(Names.Length)] : W[r.Next(W.Length)]; if (i == 0) w = char.ToUpperInvariant(w[0]) + w[1..]; sb.Append(w).Append(i == n - 1 ? "." : r.Next(9) == 0 ? ", " : " "); } t = sb.ToString(); }
            int s = t.IndexOf('*'); if (s >= 0) { int e = t.LastIndexOf('*'); t = t.Replace("*", ""); if (red) marks = $"{s}:{e - 1 - s}"; }
            all.Add(new ImportedVerse(b.Number, c, v, t, marks, v == 1 || (v * 7 + c) % 5 == 0));
        } }
        return all;
    }

    public static void Install(string home, string id, int seed, bool red, Func<int, bool>? books = null)
    {
        var t = BibleCatalog.Get(id)!; var dir = Path.Combine(home, "Bible", "texts"); Directory.CreateDirectory(dir);
        BibleText.Create(Path.Combine(dir, BibleCatalog.FileName(t)), Make(seed, red, books), new Dictionary<string, string> { ["id"] = id, ["name"] = t.Name });
    }

    /// <summary>The first book as an OSIS file, like the ones that are downloaded.</summary>
    public static byte[] Osis(IEnumerable<ImportedVerse> verses)
    {
        var sb = new StringBuilder("<osis><osisText>"); foreach (var b in verses.GroupBy(v => v.Book)) { sb.Append($"<div type='book' osisID='{BibleBooks.Get(b.Key).Osis}'>"); foreach (var c in b.GroupBy(v => v.Chapter)) { sb.Append($"<chapter osisID='{BibleBooks.Get(b.Key).Osis}.{c.Key}'>"); foreach (var v in c) sb.Append($"<verse osisID='{BibleBooks.Get(b.Key).Osis}.{c.Key}.{v.Verse}'>{v.Text}</verse>"); sb.Append("</chapter>"); } sb.Append("</div>"); }
        return Encoding.UTF8.GetBytes(sb.Append("</osisText></osis>").ToString());
    }

    /// <summary>A small EPUB Bible: Genesis 1–2 and John 1–3.</summary>
    public static void Epub(string path, List<ImportedVerse> verses)
    {
        using var z = new System.IO.Compression.ZipArchive(File.Create(path), System.IO.Compression.ZipArchiveMode.Create); void Put(string n, string s) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write(s); }
        var chapters = verses.Where(v => v.Book == 1 && v.Chapter <= 2 || v.Book == 43 && v.Chapter <= 3).GroupBy(v => (v.Book, v.Chapter)).ToList(); string F((int B, int C) k) => $"b{k.B}c{k.C}.xhtml";
        Put("mimetype", "application/epub+zip"); Put("META-INF/container.xml", "<container xmlns='urn:oasis:names:tc:opendocument:xmlns:container'><rootfiles><rootfile full-path='c.opf' media-type='application/oebps-package+xml'/></rootfiles></container>");
        Put("c.opf", "<package xmlns='http://www.idpf.org/2007/opf' xmlns:dc='http://purl.org/dc/elements/1.1/'><metadata><dc:title>My Own Bible</dc:title><dc:language>en</dc:language></metadata><manifest><item id='nav' href='nav.xhtml' media-type='application/xhtml+xml' properties='nav'/>" + string.Concat(chapters.Select(c => $"<item id='{F(c.Key)}' href='{F(c.Key)}' media-type='application/xhtml+xml'/>")) + "</manifest><spine>" + string.Concat(chapters.Select(c => $"<itemref idref='{F(c.Key)}'/>")) + "</spine></package>");
        Put("nav.xhtml", "<html xmlns='http://www.w3.org/1999/xhtml' xmlns:epub='http://www.idpf.org/2007/ops'><body><nav epub:type='toc'><ol>" + string.Concat(chapters.GroupBy(c => c.Key.Book).Select(b => $"<li><a href='{F(b.First().Key)}'>{BibleBooks.Get(b.Key).Name}</a><ol>" + string.Concat(b.Select(c => $"<li><a href='{F(c.Key)}'>{BibleBooks.Get(b.Key).Name} {c.Key.Chapter}</a></li>")) + "</ol></li>")) + "</ol></nav></body></html>");
        foreach (var c in chapters) Put(F(c.Key), $"<html xmlns='http://www.w3.org/1999/xhtml'><body><h1>{BibleBooks.Get(c.Key.Book).Name} {c.Key.Chapter}</h1><p>" + string.Concat(c.Select(v => $"<sup>{v.Verse}</sup>{v.Text} ")) + "</p></body></html>");
    }
}
