using System.Text;
using Arctolite.Core.Apps.Bible;

namespace Arctolite.Tests;

public class BibleReferenceTests
{
    [Theory]
    [InlineData("John 3:16", 43, 3, 16, null, null, "John 3:16")]
    [InlineData("1 Cor 13:4-7", 46, 13, 4, null, 7, "1 Corinthians 13:4–7")]
    [InlineData("1Cor 13:4–7", 46, 13, 4, null, 7, "1 Corinthians 13:4–7")]
    [InlineData("Ps 23", 19, 23, null, null, null, "Psalm 23")]
    [InlineData("psalm 23:1", 19, 23, 1, null, null, "Psalms 23:1")]
    [InlineData("Gen 1", 1, 1, null, null, null, "Genesis 1")]
    [InlineData("Jn 3:16-4:2", 43, 3, 16, 4, 2, "John 3:16–4:2")]
    [InlineData("II Kings 2:11", 12, 2, 11, null, null, "2 Kings 2:11")]
    [InlineData("First John 4:8", 62, 4, 8, null, null, "1 John 4:8")]
    [InlineData("Song of Songs 2:4", 22, 2, 4, null, null, "Song of Solomon 2:4")]
    [InlineData("Jude 3", 65, 1, 3, null, null, "Jude 3")]
    [InlineData("Phil 4:13", 50, 4, 13, null, null, "Philippians 4:13")]
    [InlineData("Phlm 1:6", 57, 1, 6, null, null, "Philemon 6")]
    [InlineData("rev. 21:4", 66, 21, 4, null, null, "Revelation 21:4")]
    [InlineData("Deuter 6:4", 5, 6, 4, null, null, "Deuteronomy 6:4")]
    [InlineData("John", 43, 1, null, null, null, "John 1")]
    [InlineData("Matthew 5-7", 40, 5, null, 7, null, "Matthew 5–7")]
    public void Parses(string text, int book, int chapter, int? verse, int? endChapter, int? endVerse, string display)
    {
        var r = BibleReference.Parse(text);
        Assert.NotNull(r);
        Assert.Equal(book, r!.Book);
        Assert.Equal(chapter, r.Chapter);
        Assert.Equal(verse, r.Verse);
        Assert.Equal(endChapter, r.EndChapter);
        Assert.Equal(endVerse, r.EndVerse);
        Assert.Equal(display, r.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello world 3")]
    [InlineData("John 22:1")]
    [InlineData("John 3:99")]
    [InlineData("Ps 151")]
    [InlineData("John 3:16-3:10")]
    [InlineData("Jo 3:16")]
    public void Rejects(string text) => Assert.Null(BibleReference.Parse(text));

    [Fact]
    public void Ranges_and_ids()
    {
        var r = BibleReference.Parse("1 Cor 13:4-7")!;
        Assert.Equal(46_013_004, r.StartId);
        Assert.Equal(46_013_007, r.EndId);
        Assert.True(r.Contains(46, 13, 5));
        Assert.False(r.Contains(46, 13, 8));
        var whole = BibleReference.Parse("Ps 23")!;
        Assert.Equal(6, whole.LastVerse);
        Assert.Equal(66, BibleBooks.All.Count);
        Assert.Equal(1189, BibleBooks.TotalChapters);
        Assert.Equal(31102, BibleBooks.All.Sum(b => b.VerseCounts.Sum()));
    }
}

public class BibleImportTests
{
    const string Usfx = """
        <?xml version="1.0" encoding="utf-8"?>
        <usfx>
        <book id="FRT"><p>Preface that isn't scripture.</p></book>
        <book id="JHN"><id id="JHN">John</id><h>John</h><toc level="1">The Good News According to John</toc>
        <c id="3"/>
        <s>Nicodemus</s>
        <p><v id="16"/>
        <wj>“For God so loved the world, that he gave his one and only Son,</wj><f caller="+">A footnote that must not appear.</f>
        <wj>that whoever believes in him should not perish, but have eternal life.</wj>
        <ve/><v id="17"/>
        <w s="G3756">For</w> <w s="G2316">God</w> didn’t send his Son<x>cross ref</x> into the world.
        <ve/></p>
        <p><v id="18"/>He who believes in him is not judged.<ve/></p>
        </book>
        <book id="TOB"><c id="1"/><p><v id="1"/>Deuterocanon is skipped.<ve/></p></book>
        </usfx>
        """;

    const string OsisMilestones = """
        <osis><osisText><header><work><title>KJV</title></work></header>
        <div type="book" osisID="John"><chapter osisID="John.3" sID="c3"/><title type="psalm">A title</title>
        <p><verse osisID="John.3.16" sID="v16" n="16"/><q who="Jesus" sID="q1" marker=""/>For God so loved the world.<q eID="q1"/><verse eID="v16"/>
        <verse osisID="John.3.17" sID="v17"/>For God sent <transChange type="added">not</transChange> his Son.<verse eID="v17"/></p>
        <chapter eID="c3"/></div>
        <div type="book" osisID="Tob"><chapter osisID="Tob.1"><verse osisID="Tob.1.1">Skipped.</verse></chapter></div>
        </osisText></osis>
        """;

    const string OsisContainers = """
        <osis><osisText><div type='book' osisID='Ps'><chapter osisID='Ps.23'>
        <verse osisID='Ps.23.1'>Der HERR ist mein Hirte;<note>Anmerkung</note> mir wird nichts mangeln.</verse>
        <verse osisID='Ps.23.2'>Er weidet mich auf einer grünen Aue.</verse>
        </chapter></div></osisText></osis>
        """;

    const string Zefania = """
        <XMLBIBLE><INFORMATION><title>ASV</title></INFORMATION>
        <BIBLEBOOK bnumber="1" bname="Genesis"><CHAPTER cnumber="1">
        <VERS vnumber="1">In the beginning God created the heavens and the earth.</VERS>
        <VERS vnumber="2">And the earth was waste and void.</VERS>
        </CHAPTER></BIBLEBOOK></XMLBIBLE>
        """;

    static List<ImportedVerse> Read(string xml, BibleFormat f) => BibleImport.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)), f).ToList();

    [Fact]
    public void Footnotes_are_kept_only_when_asked_for()
    {
        const string xml = "<usfx><book id=\"GEN\"><c id=\"2\"/><p><v id=\"4\"/>in the day that Yahweh<f caller=\"+\"><fr>2:4 </fr><ft>God’s  proper\nName.</ft></f> God made<x caller=\"+\">Exodus 3:14</x> the earth<ve/><v id=\"5\"/>No plant<ve/></p></book></usfx>";
        Stream S() => new MemoryStream(Encoding.UTF8.GetBytes(xml));
        Assert.All(BibleImport.Read(S(), BibleFormat.Usfx), v => Assert.Null(v.Notes));
        var all = BibleImport.Read(S(), BibleFormat.Usfx, notes: true).ToList();
        Assert.Equal("in the day that Yahweh God made the earth", all[0].Text);
        var n = Assert.Single(all[0].Notes!);
        Assert.Equal(("God’s proper Name.", "in the day that Yahweh".Length), (n.Text, n.At));
        Assert.Null(all[1].Notes);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".db");
        try
        {
            BibleText.Create(path, all, new Dictionary<string, string>());
            using (var t = BibleText.Open(path)) { Assert.True(t.HasFootnotes); Assert.Equal(n, Assert.Single(t.Footnotes(1, 2)[4])); Assert.Empty(t.Footnotes(1, 3)); }
            BibleText.Create(path, BibleImport.Read(S(), BibleFormat.Usfx), new Dictionary<string, string>());
            using (var t = BibleText.Open(path)) { Assert.False(t.HasFootnotes); Assert.Empty(t.Footnotes(1, 2)); }
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Usfx_text_red_letters_and_paragraphs()
    {
        var v = Read(Usfx, BibleFormat.Usfx);
        Assert.Equal(3, v.Count);
        Assert.All(v, x => Assert.Equal(43, x.Book));
        var j316 = v[0];
        Assert.Equal("“For God so loved the world, that he gave his one and only Son, that whoever believes in him should not perish, but have eternal life.", j316.Text);
        Assert.DoesNotContain("footnote", j316.Text);
        var red = BibleText.ParseRed(j316.Red);
        Assert.Single(red); // one range across both <wj> runs
        Assert.Equal((0, j316.Text.Length), red[0]);
        Assert.True(j316.Paragraph);
        Assert.Equal("For God didn’t send his Son into the world.", v[1].Text);
        Assert.Equal("", v[1].Red);
        Assert.False(v[1].Paragraph);
        Assert.True(v[2].Paragraph);
    }

    [Fact]
    public void Osis_milestones_and_containers()
    {
        var kjv = Read(OsisMilestones, BibleFormat.Osis);
        Assert.Equal(2, kjv.Count);
        Assert.Equal("For God so loved the world.", kjv[0].Text);
        Assert.Equal("0:27", kjv[0].Red);
        Assert.Equal("For God sent not his Son.", kjv[1].Text);
        Assert.Equal("", kjv[1].Red);
        var luther = Read(OsisContainers, BibleFormat.Osis);
        Assert.Equal(2, luther.Count);
        Assert.Equal((19, 23, 1), (luther[0].Book, luther[0].Chapter, luther[0].Verse));
        Assert.Equal("Der HERR ist mein Hirte; mir wird nichts mangeln.", luther[0].Text);
    }

    [Fact]
    public void Zefania_verses()
    {
        var v = Read(Zefania, BibleFormat.Zefania);
        Assert.Equal(2, v.Count);
        Assert.Equal("In the beginning God created the heavens and the earth.", v[0].Text);
    }

    [Fact]
    public void Catalog_is_pinned_and_public_domain()
    {
        Assert.True(BibleCatalog.All.Count >= 6);
        Assert.Contains(BibleCatalog.All, t => t.Language != "en");
        foreach (var t in BibleCatalog.All)
        {
            Assert.Matches("^[0-9a-f]{64}$", t.Sha256);
            Assert.Contains(BibleCatalog.Sources, s => t.Url.StartsWith(s, StringComparison.Ordinal));
            Assert.True(t.Bytes > 1_000_000);
        }
        Assert.Equal(BibleCatalog.All.Count, BibleCatalog.All.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public async Task Download_refuses_a_file_with_the_wrong_hash()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arctolite-bible-" + Guid.NewGuid().ToString("N"));
        try
        {
            var t = BibleCatalog.Get("asv")! with { Url = "https://example.invalid/asv.xml" };
            using var http = new HttpClient(new FixedHandler(Zefania));
            var ex = await Assert.ThrowsAsync<BibleDownloadException>(() => BibleDownloader.InstallAsync(http, t, dir));
            Assert.Contains("SHA-256", ex.Message);
            Assert.False(File.Exists(Path.Combine(dir, BibleCatalog.FileName(t))));
            Assert.Empty(Directory.GetFiles(dir));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    sealed class FixedHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}

public class BibleSearchTests : IDisposable
{
    readonly string _db = Path.Combine(Path.GetTempPath(), "arctolite-bible-" + Guid.NewGuid().ToString("N") + ".db");
    readonly BibleText _text;

    public BibleSearchTests()
    {
        var verses = new List<ImportedVerse>
        {
            new(1, 1, 1, "In the beginning God created the heavens and the earth.", "", true),
            new(19, 23, 1, "The LORD is my shepherd; I shall not want.", "", true),
            new(43, 3, 16, "For God so loved the world, that he gave his only begotten Son.", "0:20", true),
            new(43, 13, 34, "A new commandment I give unto you, That ye love one another.", "", false),
            new(46, 13, 4, "Charity suffereth long, and is kind.", "", true),
            new(62, 4, 8, "He that loveth not knoweth not God; for God is love.", "", false),
            new(66, 21, 4, "And God shall wipe away all tears from their eyes; and there shall be no more death, neither sorrow, nor crying.", "", false),
            new(41, 1, 1, "Dios creó; la canción de Moisés.", "", false),
        };
        BibleText.Create(_db, verses, new Dictionary<string, string> { ["id"] = "test" });
        _text = BibleText.Open(_db);
    }

    public void Dispose()
    {
        _text.Dispose();
        try { File.Delete(_db); } catch { }
    }

    [Fact]
    public void Finds_words_in_bible_order_with_marks()
    {
        var (hits, total) = _text.Search("god love");
        Assert.Equal(2, total); // John 3:16 ("loved" via the prefix) and 1 John 4:8
        Assert.Equal(new[] { 43_003_016, 62_004_008 }, hits.Select(h => h.Verse.Id));
        Assert.Contains("\u0002God\u0003", hits[0].Marked);
    }

    [Fact]
    public void Filters_by_testament_and_book()
    {
        Assert.Equal(1, _text.Search("god", SearchScope.OldTestament).Total);
        Assert.Equal(3, _text.Search("god", SearchScope.NewTestament).Total);
        Assert.Equal(1, _text.Search("god", SearchScope.Book(66)).Total);
    }

    [Fact]
    public void Phrases_accents_and_operators()
    {
        Assert.Equal(1, _text.Search("\"love one another\"").Total);
        Assert.Equal(0, _text.Search("\"another one love\"").Total);
        Assert.Equal(1, _text.Search("dios cancion").Total); // accents folded
        Assert.Equal(0, _text.Search("NOT AND OR (").Total); // operators are just words, no exception
        Assert.Equal("", BibleText.FtsQuery("  ,.  "));
    }

    [Fact]
    public void Reads_chapters_and_passages()
    {
        var j = _text.Chapter(43, 3);
        Assert.Single(j);
        Assert.Equal(new[] { (0, 20) }, j[0].Red);
        Assert.Equal(23, _text.Chapters(19));
        Assert.Single(_text.Passage(BibleReference.Parse("1 Cor 13:4-7")!));
        Assert.Equal("8", _text.Meta("verses"));
    }
}

public class BiblePlanTests
{
    [Fact]
    public void Whole_bible_plan_covers_every_chapter_once_in_365_days()
    {
        var plan = ReadingPlans.WholeBible;
        Assert.Equal(365, plan.Length);
        var chapters = plan.Days.SelectMany(d => d.Readings).SelectMany(r => Enumerable.Range(r.Chapter, r.LastChapter - r.Chapter + 1).Select(c => (r.Book, c))).ToList();
        Assert.Equal(1189, chapters.Count);
        Assert.Equal(1189, chapters.Distinct().Count());
        Assert.Equal((1, 1), chapters[0]);
        Assert.Equal((66, 22), chapters[^1]);
        // Balanced: no day is wildly longer than average (Psalm 119 alone is 176 verses).
        var verses = plan.Days.Select(d => d.Readings.Sum(r => Enumerable.Range(r.Chapter, r.LastChapter - r.Chapter + 1).Sum(c => r.BookInfo.Verses(c)))).ToList();
        Assert.InRange(verses.Average(), 84, 86);
        Assert.True(verses.Max() <= 180, "longest day " + verses.Max());
        Assert.Equal("Genesis 1–3", plan.Days[0].Title);
    }

    [Fact]
    public void New_testament_and_psalms_plans()
    {
        var nt = ReadingPlans.NewTestament90;
        Assert.Equal(90, nt.Length);
        Assert.Equal(260, nt.Days.SelectMany(d => d.Readings).Sum(r => r.LastChapter - r.Chapter + 1));
        Assert.All(nt.Days.SelectMany(d => d.Readings), r => Assert.True(r.Book >= 40));
        var pp = ReadingPlans.PsalmsProverbs;
        Assert.Equal(31, pp.Length);
        Assert.Equal("Psalm 1, Psalm 31, Psalm 61, Psalm 91, Psalm 121, Proverbs 1", pp.Days[0].Title);
        var psalms = pp.Days.SelectMany(d => d.Readings).Where(r => r.Book == 19).Select(r => r.Chapter).OrderBy(x => x).ToList();
        Assert.Equal(Enumerable.Range(1, 150), psalms);
        Assert.Equal(Enumerable.Range(1, 31), pp.Days.SelectMany(d => d.Readings).Where(r => r.Book == 20).Select(r => r.Chapter));
    }

    [Fact]
    public void Progress_schedule_and_reminders()
    {
        var p = new PlanProgress { PlanId = "nt-90", Start = new DateOnly(2026, 12, 1), Reminder = new TimeOnly(7, 30) };
        var today = new DateOnly(2026, 12, 5);
        Assert.Equal(5, p.ScheduledDay(today, 90));
        Assert.Equal(4, p.Behind(today, 90));
        p.Toggle(1); p.Toggle(2); p.Toggle(4);
        Assert.Equal(1, p.Behind(today, 90));
        Assert.Equal(3, p.NextDay(90));
        Assert.Equal(3 / 90.0, p.Fraction(90), 6);
        p.Toggle(4);
        Assert.Equal(new[] { 1, 2 }, p.Done);
        Assert.Equal(90, p.ScheduledDay(new DateOnly(2027, 6, 1), 90));
        var r = p.Reminders(new DateTime(2026, 12, 5, 8, 0, 0), 90, 3).ToList();
        Assert.Equal(new[] { (new DateTime(2026, 12, 6, 7, 30, 0), 6), (new DateTime(2026, 12, 7, 7, 30, 0), 7), (new DateTime(2026, 12, 8, 7, 30, 0), 8) }, r);
        Assert.Empty(p.Reminders(new DateTime(2027, 3, 1, 8, 0, 0), 90, 3)); // the plan has ended
    }

    [Fact]
    public void Verse_of_the_day_is_deterministic_and_valid()
    {
        Assert.All(VerseOfTheDay.List, s => Assert.NotNull(BibleReference.Parse(s)));
        var d = new DateOnly(2026, 12, 5);
        Assert.Equal(VerseOfTheDay.For(d), VerseOfTheDay.For(d));
        Assert.NotEqual(VerseOfTheDay.For(d), VerseOfTheDay.For(d.AddDays(1)));
        Assert.Equal(VerseOfTheDay.For(d), VerseOfTheDay.For(d.AddDays(VerseOfTheDay.List.Count)));
        // A whole cycle shows every verse once.
        Assert.Equal(VerseOfTheDay.List.Count, Enumerable.Range(0, VerseOfTheDay.List.Count).Select(i => VerseOfTheDay.For(d.AddDays(i)).ToString()).Distinct().Count());
    }

    [Fact]
    public void Library_highlights_bookmarks_and_markdown()
    {
        var lib = new BibleLibrary();
        lib.SetHighlight(new[] { (43, 3, 16), (43, 3, 17) }, "#FFD60A");
        lib.SetHighlight(new[] { (43, 3, 17) }, "#30D158");
        Assert.Equal("#30D158", lib.HighlightOf(43, 3, 17)!.Color);
        lib.SetHighlight(new[] { (43, 3, 16) }, null);
        Assert.Null(lib.HighlightOf(43, 3, 16));
        Assert.True(lib.ToggleBookmark(19, 23, 1));
        Assert.False(lib.ToggleBookmark(19, 23, 1));
        lib.Notes.Add(new VerseNote { Book = 43, Chapter = 3, Verse = 16, Text = "Love.", Quote = "For God so loved the world.", Translation = "kjv", Updated = new DateTime(2026, 12, 5, 9, 0, 0) });
        lib.Notes.Add(new VerseNote { Book = 1, Chapter = 1, Verse = 1, EndVerse = 3, Text = "Creation.", Updated = new DateTime(2026, 12, 4, 9, 0, 0) });
        var md = lib.NotesMarkdown(new DateTime(2026, 12, 5));
        Assert.StartsWith("# Bible notes\n\nExported from Arctolite Bible on 5 December 2026.\n", md);
        Assert.True(md.IndexOf("## Genesis", StringComparison.Ordinal) < md.IndexOf("## John", StringComparison.Ordinal));
        Assert.Contains("### Genesis 1:1–3\n", md);
        Assert.Contains("### John 3:16 (KJV)\n\n> For God so loved the world.\n\nLove.\n", md);
        var json = System.Text.Json.JsonSerializer.Serialize(lib);
        Assert.DoesNotContain("VerseCounts", json);
        var back = System.Text.Json.JsonSerializer.Deserialize<BibleLibrary>(json)!;
        Assert.Equal(2, back.Notes.Count);
    }

    [Fact]
    public void Copy_text()
    {
        var verses = new List<Verse> { new(43, 3, 16, "For God so loved the world.", Array.Empty<(int, int)>(), false), new(43, 3, 17, "For God sent not his Son.", Array.Empty<(int, int)>(), false) };
        Assert.Equal("16 For God so loved the world. 17 For God sent not his Son.\n— John 3:16–17 (KJV)", BibleLibrary.CopyText(verses, "KJV", true));
        Assert.Equal("For God so loved the world.\n— John 3:16 (WEB)", BibleLibrary.CopyText(verses.Take(1).ToList(), "WEB", true));
    }
}

public class BibleSourcesTests
{
    [Fact]
    public void Every_translation_is_pinned_to_a_known_source()
    {
        Assert.True(BibleCatalog.All.Count >= 40);
        foreach (var t in BibleCatalog.All)
        {
            Assert.Matches("^[0-9a-f]{64}$", t.Sha256);
            Assert.Contains(BibleCatalog.Sources, s => t.Url.StartsWith(s, StringComparison.Ordinal));
            // Archived snapshots are only ever the raw bytes of one dated capture.
            if (t.Url.StartsWith("https://web.archive.org/", StringComparison.Ordinal)) { Assert.Matches(@"/web/\d{14}id_/", t.Url); Assert.NotNull(t.ZipEntry); }
            Assert.True(t.Bytes > 1_000_000, t.Id);
            Assert.False(string.IsNullOrWhiteSpace(t.License), t.Id);
        }
        Assert.Equal(BibleCatalog.All.Count, BibleCatalog.All.Select(t => t.Id).Distinct().Count());
        foreach (var id in new[] { "kjv", "asv", "web", "webbe", "bsb", "ylt", "darby", "webster", "dra", "geneva", "bbe", "lsv", "oeb-us", "rv1909", "luther1912", "lsg" })
            Assert.NotNull(BibleCatalog.Get(id));
        // Never a copyrighted translation in the download list.
        foreach (var e in BibleElsewhere.All) Assert.DoesNotContain(BibleCatalog.All, t => t.Abbreviation.Equals(e.Abbreviation, StringComparison.OrdinalIgnoreCase));
    }

    const string Json = """
        {"translation": "YLT: Young's Literal Translation (1898)", "books": [
          {"name": "I Samuel", "chapters": [{"chapter": 1, "verses": [{"verse": 1, "text": "And there is a certain man of Ramathaim-Zophim"}]}]},
          {"name": "Tobit", "chapters": [{"chapter": 1, "verses": [{"verse": 1, "text": "Apocrypha, left out"}]}]},
          {"name": "Revelation of John", "chapters": [{"chapter": 22, "verses": [{"verse": 21, "text": "The grace of our Lord Jesus Christ [is] with you all. Amen!"}, {"verse": 22, "text": "  "}]}]}
        ]}
        """;

    [Fact]
    public void Json_books_chapters_and_verses()
    {
        var v = BibleImport.Read(new MemoryStream(Encoding.UTF8.GetBytes(Json)), BibleFormat.Json).ToList();
        Assert.Equal(2, v.Count);
        Assert.Equal((9, 1, 1), (v[0].Book, v[0].Chapter, v[0].Verse));
        Assert.Equal((66, 22, 21), (v[1].Book, v[1].Chapter, v[1].Verse));
        Assert.Equal("The grace of our Lord Jesus Christ [is] with you all. Amen!", v[1].Text);
        Assert.Equal(12, BibleImport.BookFromName("II Kings")!.Number);
        Assert.Equal(64, BibleImport.BookFromName("III John")!.Number);
        Assert.Equal(22, BibleImport.BookFromName("Song of Solomon")!.Number);
        Assert.Null(BibleImport.BookFromName("Sirach"));
    }

    [Fact]
    public async Task Zip_packages_are_checked_then_unpacked()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arctolite-bible-" + Guid.NewGuid().ToString("N"));
        try
        {
            // A small USFX Bible in a zip, like eBible.org's packages (with other files beside it).
            var sb = new StringBuilder("<usfx><book id=\"JHN\"><c id=\"3\"/>");
            for (int i = 1; i <= 120; i++) sb.Append($"<v id=\"{i}\"/>Verse {i} of the test.<ve/>");
            sb.Append("</book></usfx>");
            var ms = new MemoryStream();
            using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
            {
                using (var w = new StreamWriter(zip.CreateEntry("copr.htm").Open())) w.Write("<p>notice</p>");
                using (var w = new StreamWriter(zip.CreateEntry("test_usfx.xml").Open())) w.Write(sb.ToString());
            }
            var bytes = ms.ToArray();
            var t = new BibleTranslation("ziptest", "ZT", "Zip test", "en", "English", BibleFormat.Usfx, "https://example.invalid/t.zip",
                Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), bytes.Length, "Public domain", false, "", "test_usfx.xml");
            using var http = new HttpClient(new BytesHandler(bytes));
            var path = await BibleDownloader.InstallAsync(http, t, dir);
            using var text = BibleText.Open(path);
            Assert.Equal(120, text.VerseCount);
            Assert.Equal("Verse 16 of the test.", text.Passage(BibleReference.Parse("John 3:16")!).Single().Text);
            var missing = t with { Id = "zipmissing", ZipEntry = "nope.xml" };
            await Assert.ThrowsAsync<BibleDownloadException>(() => BibleDownloader.InstallAsync(new HttpClient(new BytesHandler(bytes)), missing, dir));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    sealed class BytesHandler(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }

    [Fact]
    public void Copyrighted_translations_link_to_the_current_passage()
    {
        var nkjv = BibleElsewhere.All.Single(e => e.Abbreviation == "NKJV");
        var r = BibleReference.Parse("John 3:16-17")!;
        Assert.Equal("https://www.biblegateway.com/passage/?search=John%203%3A16-17&version=NKJV", BibleElsewhere.GatewayUrl(nkjv, r));
        Assert.Equal("https://www.bible.com/bible/114/JHN.3.16-17.NKJV", BibleElsewhere.YouVersionUrl(nkjv, r));
        Assert.Equal("https://www.bible.com/bible/114/PSA.23.NKJV", BibleElsewhere.YouVersionUrl(nkjv, BibleReference.Parse("Ps 23")!));
        Assert.Equal("Psalms 23", BibleElsewhere.Plain(BibleReference.Parse("Ps 23")!));
        Assert.Contains(BibleElsewhere.All, e => e.Abbreviation == "NIV");
        Assert.All(BibleElsewhere.All, e => Assert.False(string.IsNullOrWhiteSpace(e.Why)));
    }

    [Fact]
    public void Esv_requests_one_passage_with_the_users_key()
    {
        using var req = EsvApi.Request(BibleReference.Parse("John 3")!, " abc123 ");
        Assert.Equal("Token", req.Headers.Authorization!.Scheme);
        Assert.Equal("abc123", req.Headers.Authorization.Parameter);
        Assert.StartsWith("https://api.esv.org/v3/passage/text/?q=John%203&", req.RequestUri!.AbsoluteUri);
        Assert.Contains("include-headings=false", req.RequestUri.ToString());
        Assert.Throws<BibleOnlineException>(() => EsvApi.Request(BibleReference.Parse("John 3")!, ""));
        Assert.Throws<BibleOnlineException>(() => EsvApi.Request(new BibleReference(43, 3, 1, 5, 2), "k"));
    }

    [Fact]
    public void Esv_answers_become_verses()
    {
        const string answer = """
            {"query": "John 3:16-17", "canonical": "John 3:16–17", "parsed": [[43003016, 43003017]],
             "passages": ["  [16] “For God so loved the world, that he gave his only Son, that whoever believes in him should not perish but have eternal life. [17] For God did not send his Son into the world to condemn the world, but in order that the world might be saved through him.\n\n (ESV)"]}
            """;
        var v = EsvApi.Parse(answer);
        Assert.Equal(2, v.Count);
        Assert.Equal((43, 3, 16), (v[0].Book, v[0].Chapter, v[0].Number));
        Assert.StartsWith("“For God so loved the world", v[0].Text);
        Assert.Equal("For God did not send his Son into the world to condemn the world, but in order that the world might be saved through him.", v[1].Text);
        Assert.Throws<BibleOnlineException>(() => EsvApi.Parse("""{"passages": []}"""));
        Assert.Contains("key", EsvApi.Problem(401));
        Assert.Contains("ESV", EsvApi.Copyright);
    }

    [Fact]
    public void Esv_cache_never_holds_more_than_500_verses()
    {
        var c = new EsvCache();
        List<Verse> Chapter(int book, int ch, int n) => Enumerable.Range(1, n).Select(i => new Verse(book, ch, i, "v", Array.Empty<(int, int)>(), false)).ToList();
        c.Put(19, 119, Chapter(19, 119, 176));
        c.Put(43, 3, Chapter(43, 3, 36));
        c.Put(1, 1, Chapter(1, 1, 200));
        Assert.Equal(412, c.Count);
        c.Put(1, 2, Chapter(1, 2, 150)); // pushes out Psalm 119 (least recently read)
        Assert.True(c.Count <= EsvCache.Limit);
        Assert.Null(c.Get(19, 119));
        Assert.NotNull(c.Get(43, 3));
        c.Put(2, 1, Chapter(2, 1, 501));
        Assert.Null(c.Get(2, 1));
    }
}
