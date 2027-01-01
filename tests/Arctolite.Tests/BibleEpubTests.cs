using System.IO.Compression;
using System.Text;
using Arctolite.Core.Apps.Bible;

namespace Arctolite.Tests;

/// <summary>Builds small EPUBs in memory, shaped like the publishers' files the importer has to read.</summary>
static class EpubFixture
{
    public sealed record Doc(string Name, string Body, string? Title = null);

    /// <param name="nav">EPUB 3 nav items (label, href); null for none.</param>
    /// <param name="ncx">EPUB 2 NCX items (label, src, children); null for none.</param>
    public static MemoryStream Build(IReadOnlyList<Doc> docs, IReadOnlyList<(string Label, string Href)>? nav = null,
        IReadOnlyList<(string Label, string Src, (string Label, string Src)[] Children)>? ncx = null,
        string title = "Test Bible", string language = "en", Action<ZipArchive>? extra = null, string opfDir = "OEBPS/")
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Put(string path, string content)
            {
                var e = zip.CreateEntry(path, path == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
                using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                w.Write(content);
            }
            Put("mimetype", "application/epub+zip");
            Put("META-INF/container.xml", $"""
                <?xml version="1.0"?>
                <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
                  <rootfiles><rootfile full-path="{opfDir}content.opf" media-type="application/oebps-package+xml"/></rootfiles>
                </container>
                """);
            var manifest = new StringBuilder();
            var spine = new StringBuilder();
            for (int i = 0; i < docs.Count; i++)
            {
                manifest.Append($"<item id=\"d{i}\" href=\"Text/{docs[i].Name}\" media-type=\"application/xhtml+xml\"/>\n");
                spine.Append($"<itemref idref=\"d{i}\"/>\n");
                Put(opfDir + "Text/" + docs[i].Name, $"""
                    <?xml version="1.0" encoding="utf-8"?>
                    <!DOCTYPE html>
                    <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
                    <head><title>{docs[i].Title ?? "x"}</title><style>p {"{"} margin: 0 {"}"}</style></head>
                    <body>{docs[i].Body}</body></html>
                    """);
            }
            if (nav is not null)
            {
                manifest.Append("<item id=\"nav\" href=\"nav.xhtml\" properties=\"nav\" media-type=\"application/xhtml+xml\"/>\n");
                var items = string.Concat(nav.Select(n => $"<li><a href=\"Text/{n.Href}\">{n.Label}</a></li>"));
                Put(opfDir + "nav.xhtml", $"""
                    <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops"><body>
                    <nav epub:type="toc"><h1>Contents</h1><ol>{items}</ol></nav>
                    <nav epub:type="landmarks"><ol><li><a href="Text/{docs[0].Name}">Start</a></li></ol></nav>
                    </body></html>
                    """);
            }
            string tocAttr = "";
            if (ncx is not null)
            {
                manifest.Append("<item id=\"ncx\" href=\"toc.ncx\" media-type=\"application/x-dtbncx+xml\"/>\n");
                tocAttr = " toc=\"ncx\"";
                int order = 1;
                string Point((string Label, string Src) p, string inner = "") =>
                    $"<navPoint id=\"n{order}\" playOrder=\"{order++}\"><navLabel><text>{p.Label}</text></navLabel><content src=\"Text/{p.Src}\"/>{inner}</navPoint>";
                var points = string.Concat(ncx.Select(n => Point((n.Label, n.Src), string.Concat(n.Children.Select(c => Point(c))))));
                Put(opfDir + "toc.ncx", $"""
                    <?xml version="1.0" encoding="UTF-8"?>
                    <ncx xmlns="http://www.daisy.org/z3986/2005/ncx/" version="2005-1"><head/><docTitle><text>{title}</text></docTitle>
                    <navMap>{points}</navMap></ncx>
                    """);
            }
            Put(opfDir + "content.opf", $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="id">
                  <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                    <dc:identifier id="id">urn:uuid:1</dc:identifier><dc:title>{title}</dc:title><dc:language>{language}</dc:language><dc:publisher>Test</dc:publisher>
                  </metadata>
                  <manifest>{manifest}</manifest>
                  <spine{tocAttr}>{spine}</spine>
                </package>
                """);
            extra?.Invoke(zip);
        }
        ms.Position = 0;
        return ms;
    }

    public static void Put(ZipArchive zip, string path, string content)
    {
        var e = zip.CreateEntry(path);
        using var w = new StreamWriter(e.Open());
        w.Write(content);
    }
}

[Collection("Bible user translations")]
public class BibleEpubTests
{
    static ImportedVerse V(EpubBible b, int book, int chapter, int verse) =>
        b.Verses.Single(v => v.Book == book && v.Chapter == chapter && v.Verse == verse);

    static bool Has(EpubBible b, int book, int chapter, int verse) => b.Verses.Any(v => v.Book == book && v.Chapter == chapter && v.Verse == verse);

    [Fact]
    public void ThomasNelsonStyle_DropCapChapters_SupVerses_FootnotesAndRedLetters()
    {
        // NKJV-like: a file per book with an h1 title, drop-cap chapter numbers, verse 1 unnumbered, superscript
        // verse numbers, footnote and cross-reference markers, section headings, words of Jesus in red, &nbsp;.
        var gen = """
            <h1 class="book-title">GENESIS</h1>
            <h3 class="heading">The History of Creation</h3>
            <p><span class="chapter-num">1</span>In the beginning God created the heavens and the earth.<sup class="footnote"><a href="#fn1" epub:type="noteref">a</a></sup>
            <sup class="versenum">2</sup>The earth was without form, and void;<span class="crossref"><a href="#cr1">b</a></span> and darkness <i>was</i> on the face of the deep.</p>
            <p><span class="chapter-num">2</span>Thus the heavens and the earth&nbsp;were finished. <sup class="versenum">2</sup>And on the seventh day God ended His work.</p>
            <div class="footnotes"><p id="fn1"><sup>a</sup> Or <i>a</i> note that must not be read.</p></div>
            """;
        var john = """
            <h1>JOHN</h1>
            <p><span class="chapter-num">3</span><sup class="versenum">16</sup><span class="woj">For God so loved the world</span> that He gave.
            <sup class="versenum">17</sup><span class="woj">For God did not send His Son</span>&#160;into the world.</p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("gen.xhtml", gen), new EpubFixture.Doc("john.xhtml", john) },
            nav: new[] { ("Genesis", "gen.xhtml"), ("John", "john.xhtml") }, title: "The Holy Bible, New King James Version");
        var b = BibleEpub.Read(epub);
        Assert.Null(b.Problem);
        Assert.Equal("NKJV", b.Abbreviation);
        Assert.Equal("In the beginning God created the heavens and the earth.", V(b, 1, 1, 1).Text);
        Assert.Equal("The earth was without form, and void; and darkness was on the face of the deep.", V(b, 1, 1, 2).Text);
        Assert.Equal("Thus the heavens and the earth were finished.", V(b, 1, 2, 1).Text);
        Assert.Equal("And on the seventh day God ended His work.", V(b, 1, 2, 2).Text);
        Assert.DoesNotContain(b.Verses, v => v.Text.Contains("note that must not"));
        Assert.DoesNotContain(b.Verses, v => v.Text.Contains("History of Creation"));
        var j = V(b, 43, 3, 16);
        Assert.Equal("For God so loved the world that He gave.", j.Text);
        Assert.Equal("0:26", j.Red);
        Assert.True(b.RedLetters);
        Assert.Equal(2, b.Books.Count);
        Assert.Contains(b.Issues, i => i.StartsWith("Books not found"));
    }

    [Fact]
    public void CrosswayStyle_ChapterVerseLabel_NumericFootnotesSkipped()
    {
        // ESV-like: "1:1" in a chapter-num label, verse numbers in <b class="verse-num">, numbered footnotes that
        // must not be taken for verse numbers, words of Christ in <span class="woc">.
        var matt = """
            <h2>The Gospel According to Matthew</h2>
            <h3>The Beatitudes</h3>
            <p><b class="chapter-num">5:1&#160;</b>Seeing the crowds, he went up on the mountain,<span class="footnote"><a href="#f1">1</a></span> and when he sat down,
            his disciples came to him. <b class="verse-num">2&#160;</b>And he opened his mouth and taught them, saying:</p>
            <p><b class="verse-num">3&#160;</b><span class="woc">“Blessed are the poor in spirit,</span> <sup class="footnote"><a href="#f2">12</a></sup><span class="woc">for theirs is the kingdom of heaven.”</span></p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("matt.xhtml", matt) }, title: "ESV Bible");
        var b = BibleEpub.Read(epub);
        Assert.Equal("ESV", b.Abbreviation);
        Assert.Equal("Seeing the crowds, he went up on the mountain, and when he sat down, his disciples came to him.", V(b, 40, 5, 1).Text);
        Assert.Equal("And he opened his mouth and taught them, saying:", V(b, 40, 5, 2).Text);
        var v3 = V(b, 40, 5, 3);
        Assert.Equal("“Blessed are the poor in spirit, for theirs is the kingdom of heaven.”", v3.Text);
        Assert.NotEmpty(v3.Red);
        Assert.False(Has(b, 40, 5, 12));
        Assert.True(V(b, 40, 5, 3).Paragraph);
    }

    [Fact]
    public void ZondervanStyle_NcxContents_ChapternumSpans_CrossReferences()
    {
        // NIV-like, EPUB 2: the contents (NCX) name the books and point at chapters, chapter numbers in spans,
        // versenum superscripts, footnote and cross-reference superscripts with brackets and letters.
        var ps = """
            <p class="heading">Psalm 23</p>
            <p class="psalm-title">A psalm of David.</p>
            <p><sup class="versenum">1 </sup>The <span class="small-caps">Lord</span> is my shepherd, I lack nothing.<sup class="crossreference">(<a href="#cA">A</a>)</sup></p>
            <p><sup class="versenum">2 </sup>He makes me lie down in green pastures,<sup class="footnote">[<a href="#fa">a</a>]</sup></p>
            """;
        var jude = """
            <h2 class="chapter">Jude</h2>
            <p><span class="chapternum">1 </span>Jude, a servant of Jesus Christ. <sup class="versenum">2 </sup>Mercy, peace and love be yours.</p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("ps23.xhtml", ps), new EpubFixture.Doc("jude.xhtml", jude) },
            ncx: new[] { ("Psalms", "ps23.xhtml", new[] { ("23", "ps23.xhtml") }), ("Jude", "jude.xhtml", Array.Empty<(string, string)>()) },
            title: "Holy Bible, New International Version");
        var b = BibleEpub.Read(epub);
        Assert.Equal("NIV", b.Abbreviation);
        Assert.Equal("The Lord is my shepherd, I lack nothing.", V(b, 19, 23, 1).Text);
        Assert.Equal("He makes me lie down in green pastures,", V(b, 19, 23, 2).Text);
        Assert.Equal("Jude, a servant of Jesus Christ.", V(b, 65, 1, 1).Text);
        Assert.Equal("Mercy, peace and love be yours.", V(b, 65, 1, 2).Text);
        Assert.DoesNotContain(b.Verses, v => v.Text.Contains("psalm of David"));
    }

    [Fact]
    public void TyndaleStyle_IdsAndVnClasses_LongBookTitles()
    {
        // NLT-like: verse anchors by id ("v01001001"), "vn" spans, a full traditional title for the book, red spans by style.
        var body = """
            <h1>The First Book of Moses, Called Genesis</h1>
            <p><a id="v01001001"></a><span class="vn">1</span>In the beginning God created the heavens and the earth.
            <a id="v01001002"></a><span class="vn">2</span>The earth was formless and empty.</p>
            <h1>The Second Epistle of Paul the Apostle to the Corinthians</h1>
            <h2>Chapter 5</h2>
            <p><span class="vn">17</span>This means that anyone who belongs to Christ has become a new person.</p>
            <h1>The Revelation of Jesus Christ</h1>
            <h2>CHAPTER XXII</h2>
            <p><span class="vn">20</span>He who is the faithful witness says, <span style="color: #C00000">“Yes, I am coming soon!”</span></p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("all.xhtml", body) }, title: "Holy Bible, New Living Translation");
        var b = BibleEpub.Read(epub);
        Assert.Equal("NLT", b.Abbreviation);
        Assert.Equal("The earth was formless and empty.", V(b, 1, 1, 2).Text);
        Assert.Equal("This means that anyone who belongs to Christ has become a new person.", V(b, 47, 5, 17).Text);
        var rev = V(b, 66, 22, 20);
        Assert.StartsWith("He who is the faithful witness says,", rev.Text);
        Assert.NotEmpty(rev.Red);
    }

    [Fact]
    public void PlainText_InlineNumbers_AndMissingChapterHeadings()
    {
        var body = """
            <h1>Ruth</h1>
            <h2>Chapter 1</h2>
            <p>1 Now it came to pass in the days when the judges ruled, that there was a famine in the land. 2 And the name of the man was Elimelech, and his wife Naomi.</p>
            <p>3 And Elimelech died; and she was left with her 2 sons.</p>
            <h2>Chapter 2</h2>
            <p>1 And Naomi had a kinsman of her husband's.</p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("ruth.xhtml", body) });
        var b = BibleEpub.Read(epub);
        Assert.Equal("Now it came to pass in the days when the judges ruled, that there was a famine in the land.", V(b, 8, 1, 1).Text);
        Assert.Equal("And the name of the man was Elimelech, and his wife Naomi.", V(b, 8, 1, 2).Text);
        Assert.Equal("And Elimelech died; and she was left with her 2 sons.", V(b, 8, 1, 3).Text);
        Assert.Equal("And Naomi had a kinsman of her husband's.", V(b, 8, 2, 1).Text);
    }

    [Fact]
    public void VerseOneAgain_StartsTheNextChapter_WhenChaptersAreUnmarked()
    {
        var body = """
            <h1>Philemon</h1>
            <p><sup class="v">1</sup>Paul, a prisoner. <sup class="v">2</sup>And to Apphia.</p>
            <h1>3 John</h1>
            <p><span class="v">1</span>The elder unto the wellbeloved Gaius.</p>
            <h1>Jonah</h1>
            <p><span class="v">1</span>Now the word of the LORD came. <span class="v">2</span>Arise.</p>
            <p><span class="v">1</span>Then Jonah prayed.</p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("x.xhtml", body) });
        var b = BibleEpub.Read(epub);
        Assert.Equal("And to Apphia.", V(b, 57, 1, 2).Text);
        Assert.Equal("The elder unto the wellbeloved Gaius.", V(b, 64, 1, 1).Text);
        Assert.Equal("Then Jonah prayed.", V(b, 32, 2, 1).Text);
        Assert.Contains(b.Issues, i => i.Contains("counted from verse 1"));
    }

    [Fact]
    public void SectionHeadingsNamingABook_DoNotSwitchBooks()
    {
        var body = """
            <h1>Matthew</h1>
            <h2>Chapter 12</h2>
            <h3>The Sign of Jonah</h3>
            <p><sup class="versenum">38</sup>Then some of the scribes answered.</p>
            <h3>Jonah</h3>
            <p><sup class="versenum">39</sup>But He answered and said.</p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("m.xhtml", body) });
        var b = BibleEpub.Read(epub);
        Assert.Equal("Then some of the scribes answered.", V(b, 40, 12, 38).Text);
        // A section heading (h3) that is just a book's name doesn't start that book.
        Assert.Equal("But He answered and said.", V(b, 40, 12, 39).Text);
        Assert.DoesNotContain(b.Verses, v => v.Book == 32);
    }

    [Fact]
    public void SpanishBible_BookAndChapterNames()
    {
        var body = """
            <h1>San Juan</h1>
            <h2>Capítulo 3</h2>
            <p><sup>16</sup>Porque de tal manera amó Dios al mundo.</p>
            <h1>1 Corintios</h1>
            <h2>Capítulo 13</h2>
            <p><sup>4</sup>El amor es sufrido.</p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("es.xhtml", body) }, title: "Reina-Valera 1960", language: "es-ES");
        var b = BibleEpub.Read(epub);
        Assert.Equal("es", b.Language);
        Assert.Equal("RVR", b.Abbreviation);
        Assert.Equal("Porque de tal manera amó Dios al mundo.", V(b, 43, 3, 16).Text);
        Assert.Equal("El amor es sufrido.", V(b, 46, 13, 4).Text);
    }

    [Fact]
    public void VerseWrapperSpans_AreReadInside()
    {
        var body = """
            <h1>Genesis</h1><h2>1</h2>
            <p><span class="verse" id="Gen.1.1"><sup class="versenum">1</sup>In the beginning.</span> <span class="verse" id="Gen.1.2"><sup class="versenum">2</sup>And the earth.</span></p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("g.xhtml", body) });
        var b = BibleEpub.Read(epub);
        Assert.Equal("In the beginning.", V(b, 1, 1, 1).Text);
        Assert.Equal("And the earth.", V(b, 1, 1, 2).Text);
    }

    [Fact]
    public void EBibleStyle_ChapterLabels_ApocryphaAndGlossaryLeftOut()
    {
        // eBible.org's layout: a chapter navigation list, "psalmlabel" chapter numbers, "verse" spans with ids like
        // "MAL4_6", note markers; the contents also list the Apocrypha and a glossary, which must not join Malachi.
        var mal = """
            <ul class='tnav'><li><a href='MAL.xhtml#MAL4_0'>4</a></li></ul>
            <div class='mt'>Malachi</div>
            <div class='psalmlabel' id='MAL4_0'> 4</div>
            <div class='p'><span class="verse" id="MAL4_5">5&#160;</span>Behold, I will send you Elijah.<a href='#FN1' epub:type='noteref' class='noteref'>*</a>
            <span class="verse" id="MAL4_6">6&#160;</span>And he shall turn the heart of the fathers.</div>
            <div class='footnote'><p class="f" id="FN1">* a note</p></div>
            """;
        var tob = """
            <div class='mt'>Tobit</div><div class='chapterlabel'> 1</div>
            <div class='p'><span class="verse">1&#160;</span>The book of the words of Tobit.</div>
            """;
        var glossary = "<div class='mt'>Glossary</div><p>Abba is a word for father.</p>";
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("MAL.xhtml", mal), new EpubFixture.Doc("TOB.xhtml", tob), new EpubFixture.Doc("GLO.xhtml", glossary) },
            nav: new[] { ("Malachi", "MAL.xhtml"), ("Tobit", "TOB.xhtml"), ("Glossary", "GLO.xhtml") });
        var b = BibleEpub.Read(epub);
        Assert.Equal("Behold, I will send you Elijah.", V(b, 39, 4, 5).Text);
        Assert.Equal("And he shall turn the heart of the fathers.", V(b, 39, 4, 6).Text);
        Assert.Equal(2, b.Verses.Count);
        Assert.Contains(b.Issues, i => i.Contains("outside the 66 books"));
    }

    [Fact]
    public void Drm_IsDetectedAndExplained()
    {
        using var adobe = EpubFixture.Build(new[] { new EpubFixture.Doc("a.xhtml", "<p>x</p>") }, extra: z =>
        {
            EpubFixture.Put(z, "META-INF/rights.xml", "<rights/>");
            EpubFixture.Put(z, "META-INF/encryption.xml", """
                <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container" xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
                <enc:EncryptedData><enc:EncryptionMethod Algorithm="http://www.w3.org/2001/04/xmlenc#aes128-cbc"/>
                <enc:CipherData><enc:CipherReference URI="OEBPS/Text/a.xhtml"/></enc:CipherData></enc:EncryptedData></encryption>
                """);
        });
        var a = BibleEpub.Read(adobe);
        Assert.True(a.Drm);
        Assert.Contains("Adobe", a.Problem);
        Assert.False(a.Usable);

        using var lcp = EpubFixture.Build(new[] { new EpubFixture.Doc("a.xhtml", "<p>x</p>") }, extra: z =>
            EpubFixture.Put(z, "META-INF/encryption.xml", """
                <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container" xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
                <enc:EncryptedData><enc:EncryptionMethod Algorithm="http://www.w3.org/2001/04/xmlenc#aes256-cbc"/>
                <KeyInfo xmlns="http://www.w3.org/2000/09/xmldsig#"><RetrievalMethod URI="license.lcpl#/encryption/content_key"/></KeyInfo>
                <enc:CipherData><enc:CipherReference URI="OEBPS/Text/a.xhtml"/></enc:CipherData></enc:EncryptedData></encryption>
                """));
        Assert.True(BibleEpub.Read(lcp).Drm);

        // Obfuscated fonts only: not DRM.
        using var fonts = EpubFixture.Build(new[] { new EpubFixture.Doc("a.xhtml", "<h1>Jude</h1><p><sup>1</sup>Jude, a servant.</p>") }, extra: z =>
            EpubFixture.Put(z, "META-INF/encryption.xml", """
                <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container" xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
                <enc:EncryptedData><enc:EncryptionMethod Algorithm="http://www.idpf.org/2008/embedding"/>
                <enc:CipherData><enc:CipherReference URI="OEBPS/Fonts/a.otf"/></enc:CipherData></enc:EncryptedData></encryption>
                """));
        var f = BibleEpub.Read(fonts);
        Assert.False(f.Drm);
        Assert.Equal("Jude, a servant.", V(f, 65, 1, 1).Text);
    }

    [Fact]
    public void NotAnEpub()
    {
        var r = BibleEpub.Read(new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.7 not a zip")));
        Assert.NotNull(r.Problem);
        Assert.False(r.Drm);
    }

    [Fact]
    public void Report_CountsChaptersAndFlagsGaps()
    {
        var body = new StringBuilder("<h1>Jude</h1><p>");
        for (int v = 1; v <= 25; v++) body.Append($"<sup class=\"versenum\">{v}</sup>Verse {v} text. ");
        body.Append("</p><h1>Obadiah</h1><p><sup class=\"versenum\">1</sup>The vision.</p>");
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("j.xhtml", body.ToString()) });
        var b = BibleEpub.Read(epub);
        var jude = b.Books.Single(x => x.Book == 65);
        Assert.Equal(1, jude.Chapters);
        Assert.Equal(25, jude.Verses);
        Assert.Empty(jude.MissingChapters);
        Assert.Contains(b.Issues, i => i.StartsWith("Obadiah 1: 1 of 21"));
    }

    [Fact]
    public void SavedImport_WorksLikeAnyTranslation()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arctolite-epub-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("j.xhtml", "<h1>John</h1><h2>3</h2><p><sup class=\"versenum\">16</sup><span class=\"woj\">For God so loved the world.</span></p>") },
                title: "The Holy Bible, New King James Version");
            var b = BibleEpub.Read(epub);
            var t = BibleUserTranslations.Save(b, dir, "NKJV", "New King James Version", "en", @"C:\Users\me\Downloads\nkjv.epub", "abc");
            Assert.Equal("user-nkjv", t.Id);
            Assert.True(t.Imported);
            Assert.Same(t, BibleCatalog.Get("user-nkjv"));
            using (var text = BibleText.Open(Path.Combine(dir, BibleCatalog.FileName(t))))
            {
                Assert.Equal("For God so loved the world.", text.Chapter(43, 3).Single().Text);
                Assert.Equal(1, text.Search("loved").Total);
                Assert.NotEmpty(text.Chapter(43, 3)[0].Red);
            }
            BibleUserTranslations.Unregister(t.Id);
            Assert.Null(BibleCatalog.Get("user-nkjv"));
            BibleUserTranslations.LoadFrom(dir);
            var back = BibleCatalog.Get("user-nkjv");
            Assert.NotNull(back);
            Assert.Equal("NKJV", back!.Abbreviation);
            Assert.True(back.RedLetters);
            Assert.Equal("nkjv.epub", Path.GetFileName(back.About.Split('(', ')')[1]));
            Assert.Equal("user-nkjv-2", BibleUserTranslations.NewId("NKJV", new[] { "user-nkjv" }));
            BibleUserTranslations.Unregister(t.Id);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}

public class BibleBookNameTests
{
    [Theory]
    [InlineData("GENESIS", 1, 0)]
    [InlineData("The First Book of Moses, Called Genesis", 1, 0)]
    [InlineData("The Gospel According to St. Matthew", 40, 0)]
    [InlineData("The Acts of the Apostles", 44, 0)]
    [InlineData("The Second Epistle of Paul the Apostle to the Corinthians", 47, 0)]
    [InlineData("The First Epistle General of Peter", 60, 0)]
    [InlineData("The Third Epistle of John", 64, 0)]
    [InlineData("The Revelation of Jesus Christ", 66, 0)]
    [InlineData("Song of Songs", 22, 0)]
    [InlineData("I Kings", 11, 0)]
    [InlineData("1 Cor.", 46, 0)]
    [InlineData("1Thess", 52, 0)]
    [InlineData("Psalm 23", 19, 23)]
    [InlineData("PSALMS", 19, 0)]
    [InlineData("Genesis 50", 1, 50)]
    [InlineData("San Mateo", 40, 0)]
    [InlineData("Apocalipsis", 66, 0)]
    [InlineData("1 Reis", 11, 0)]
    [InlineData("Apocalypse", 66, 0)]
    [InlineData("Ésaïe", 23, 0)]
    [InlineData("1. Mose", 1, 0)]
    [InlineData("Offenbarung", 66, 0)]
    [InlineData("Hechos de los Apóstoles", 44, 0)]
    [InlineData("The First Book of Samuel Otherwise Called The First Book of the Kings", 9, 0)]
    [InlineData("The First Book of the Kings, Commonly Called the Third Book of the Kings", 11, 0)]
    [InlineData("Ecclesiastes or, the Preacher", 21, 0)]
    [InlineData("The Lamentations of Jeremiah", 25, 0)]
    [InlineData("The Revelation of Saint John the Divine", 66, 0)]
    [InlineData("The Book of the Prophet Isaiah", 23, 0)]
    public void Matches(string heading, int book, int chapter)
    {
        var m = BibleBookNames.Match(heading);
        Assert.NotNull(m);
        Assert.Equal(book, m!.Value.Book.Number);
        Assert.Equal(chapter, m.Value.Chapter);
    }

    [Theory]
    [InlineData("The Sign of Jonah")]
    [InlineData("Paul's Prayer for the Ephesians")]
    [InlineData("Jesus Feeds the Five Thousand")]
    [InlineData("Chapter 5")]
    [InlineData("Introduction to Genesis")]
    [InlineData("Genesis 1:1")]
    [InlineData("")]
    public void DoesNotMatch(string heading) => Assert.Null(BibleBookNames.Match(heading));

    [Theory]
    [InlineData("5", 5)]
    [InlineData("Chapter 5", 5)]
    [InlineData("CHAPTER XXII", 22)]
    [InlineData("Psalm 119", 119)]
    [InlineData("Capítulo 3", 3)]
    [InlineData("Kapitel 7", 7)]
    [InlineData("The Beatitudes", null)]
    public void ChapterNumbers(string text, int? n) => Assert.Equal(n, BibleEpub.ChapterNumber(text));

    [Theory]
    [InlineData("The Holy Bible, English Standard Version", "ESV")]
    [InlineData("Holy Bible: New King James Version", "NKJV")]
    [InlineData("King James Bible", "KJV")]
    [InlineData("My Study Bible", "MSB")]
    public void Abbreviations(string title, string abbr) => Assert.Equal(abbr, BibleEpub.SuggestAbbreviation(title));

    // ───────── red letters around supplied (italic) words ─────────

    static string RedText(ImportedVerse v) => string.Join("|", BibleText.ParseRed(v.Red).Select(r => v.Text.Substring(r.Start, r.Length)));

    [Fact]
    public void RedLetters_cover_italic_supplied_words_nested_inside_the_red_span()
    {
        var john = """
            <h1>JOHN</h1>
            <p><span class="chapter-num">2</span><sup class="versenum">8</sup>And He said to them, <span class="woj">“Draw <i>some</i> out now, and take <em class="add">it</em> to the master of the feast.”</span> And they took <i>it.</i></p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("john.xhtml", john) }, title: "NKJV Word Study Bible");
        var v = BibleEpub.Read(epub).Verses.Single(x => x.Book == 43 && x.Chapter == 2 && x.Verse == 8);
        Assert.Equal("“Draw some out now, and take it to the master of the feast.”", RedText(v));
    }

    [Fact]
    public void RedLetters_join_across_italic_supplied_words_set_outside_the_red_span()
    {
        // Word-study EPUBs close the red span around each supplied word: "Draw" <i>some</i> "out now…".
        var john = """
            <h1>JOHN</h1>
            <p><span class="chapter-num">2</span><sup class="versenum">8</sup>And He said to them, <span class="red">“Draw</span> <i>some</i> <span class="red">out now, and take</span> <i>it</i> <span class="red">to the master of the feast.”</span> And they took <i>it.</i></p>
            """;
        using var epub = EpubFixture.Build(new[] { new EpubFixture.Doc("john.xhtml", john) }, title: "NKJV Word Study Bible");
        var v = BibleEpub.Read(epub).Verses.Single(x => x.Book == 43 && x.Chapter == 2 && x.Verse == 8);
        Assert.Equal("And He said to them, “Draw some out now, and take it to the master of the feast.” And they took it.", v.Text);
        Assert.Equal("“Draw some out now, and take it to the master of the feast.”", RedText(v));
    }

    [Theory]
    // Supplied words with nothing to mark them (an already-imported Bible): at most two short plain words are joined.
    [InlineData("And He said to them, “Draw some out now, and take it to the master of the feast.”", "21:5,32:17,53:28", "21:60")]
    // A new quotation after "He said" stays apart.
    [InlineData("“Go,” He said, “and sin no more.”", "0:5,15:18", "0:5,15:18")]
    [InlineData("Follow Me He said and come", "0:9,22:4", "0:9,22:4")]
    // A long gap is narration, not supplied words.
    [InlineData("Come unto Me and the crowd followed Him gladly listen", "0:12,47:6", "0:12,47:6")]
    // After the quotation closed.
    [InlineData("“Peace” then they wept “to you”", "0:7,23:8", "0:7,23:8")]
    public void MergeRed_joins_only_supplied_word_gaps(string text, string red, string expected) =>
        Assert.Equal(expected, BibleVerseText.MergeRed(text, red));

    [Fact]
    public void Imported_bibles_get_their_red_letters_joined_once_on_load()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arctolite-bible-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "user-nkjvws.bible.db");
            const string text = "And He said to them, “Draw some out now, and take it to the master of the feast.” And they took it.";
            BibleText.Create(path, new[] { new ImportedVerse(43, 2, 8, text, "21:5,32:17,53:28", false) },
                new Dictionary<string, string> { ["id"] = "user-nkjvws", ["imported-epub"] = "1", ["name"] = "NKJV", ["abbreviation"] = "NKJV", ["language"] = "en",
                    [BibleVerseText.CleanKey] = BibleVerseText.CleanVersion });
            Assert.Equal(1, BibleVerseText.RepairImportedFile(path));
            using (var t = BibleText.Open(path))
            {
                var v = t.Chapter(43, 2).Single();
                Assert.Equal(new[] { (21, 60) }, v.Red);
                Assert.Equal(text, v.Text);
                Assert.Equal(BibleVerseText.RedVersion, t.Meta(BibleVerseText.RedKey));
            }
            Assert.Equal(0, BibleVerseText.RepairImportedFile(path)); // once only
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
