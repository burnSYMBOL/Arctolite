using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Arctolite.Core.Apps.Reader;

namespace Arctolite.Tests;

public class ReaderFormatsTests
{
    // ───────── comics ─────────

    [Fact]
    public void Natural_order_puts_page2_before_page10()
    {
        var names = new[] { "Page10.jpg", "page2.jpg", "page1.jpg", "Page 01a.png", "cover.jpg", "page002.jpg" };
        var sorted = names.OrderBy(n => n, NaturalComparer.Instance).ToList();
        Assert.Equal(new[] { "cover.jpg", "Page 01a.png", "page1.jpg", "page2.jpg", "page002.jpg", "Page10.jpg" }, sorted);
    }

    [Fact]
    public void Comic_pages_skip_junk_and_keep_folders_in_order()
    {
        var order = ComicArchive.Order(new[] { "ch2/10.jpg", "ch2/9.jpg", "ch1/1.png", "__MACOSX/ch1/._1.png", "ch1/._2.png", "ComicInfo.xml", "ch1/Thumbs.db", ".DS_Store", "ch1/2.webp" });
        Assert.Equal(new[] { "ch1/1.png", "ch1/2.webp", "ch2/9.jpg", "ch2/10.jpg" }, order);
    }

    [Fact]
    public void Spreads_keep_the_cover_and_wide_pages_alone()
    {
        Assert.Equal(new[] { (0, -1), (1, -1), (2, -1) }, ComicLayout.Screens(3, false));
        Assert.Equal(new[] { (0, -1), (1, 2), (3, 4), (5, -1) }, ComicLayout.Screens(6, true));
        // Page 3 is already a double spread.
        var s = ComicLayout.Screens(6, true, p => p == 3);
        Assert.Equal(new[] { (0, -1), (1, 2), (3, -1), (4, 5) }, s);
        Assert.Equal(2, ComicLayout.ScreenOf(s, 3));
        Assert.Equal(3, ComicLayout.ScreenOf(s, 5));
        Assert.Empty(ComicLayout.Screens(0, true));
        Assert.True(ComicLayout.UseSpreads(1600, 900, 0));
        Assert.False(ComicLayout.UseSpreads(900, 1600, 0));
        Assert.True(ComicLayout.UseSpreads(900, 1600, 2));
        Assert.False(ComicLayout.UseSpreads(1600, 900, 1));
    }

    [Fact]
    public void Fit_modes()
    {
        Assert.Equal((500.0, 750.0), ComicLayout.Fit(1000, 1500, 1000, 750, ComicFit.Page));
        Assert.Equal((1000.0, 1500.0), ComicLayout.Fit(1000, 1500, 1000, 750, ComicFit.Width));
        Assert.Equal((500.0, 750.0), ComicLayout.Fit(1000, 1500, 1000, 750, ComicFit.Height));
        Assert.Equal((0.0, 0.0), ComicLayout.Fit(0, 1, 1, 1, ComicFit.Page));
    }

    static byte[] Cbz(params (string name, byte[] data)[] files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (name, data) in files) using (var s = zip.CreateEntry(name).Open()) s.Write(data);
        return ms.ToArray();
    }

    [Fact]
    public void Cbz_pages_are_read_in_natural_order()
    {
        var bytes = Cbz(("10.jpg", new byte[] { 10 }), ("2.jpg", new byte[] { 2 }), ("1.jpg", new byte[] { 1 }), ("notes.txt", new byte[] { 0 }));
        using var comic = ComicArchive.Open(new MemoryStream(bytes));
        Assert.Equal(3, comic.PageCount);
        Assert.Equal(new byte[] { 1 }, comic.ReadPage(0));
        Assert.Equal(new byte[] { 2 }, comic.ReadPage(1));
        Assert.Equal(new byte[] { 10 }, comic.ReadPage(2));
    }

    [Fact]
    public void Archives_unpack_in_one_pass_in_order()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arc-comic-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "book.cbz");
            File.WriteAllBytes(file, Cbz(("b/page10.png", new byte[] { 3 }), ("b/page9.png", new byte[] { 2 }), ("a.jpg", new byte[] { 1 })));
            var pages = ComicArchive.ExtractAll(file, Path.Combine(dir, "out"));
            Assert.Equal(3, pages.Count);
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(pages[0]));
            Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(pages[1]));
            Assert.Equal(new byte[] { 3 }, File.ReadAllBytes(pages[2]));
            Assert.EndsWith("p00002.png", pages[2]);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ───────── FB2 ─────────

    const string Fb2 = """
<?xml version="1.0" encoding="utf-8"?>
<FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0" xmlns:l="http://www.w3.org/1999/xlink">
  <description><title-info>
    <author><first-name>Anton</first-name><last-name>Chekhov</last-name></author>
    <book-title>The Lady with the Dog</book-title><lang>en</lang>
    <coverpage><image l:href="#cover.png"/></coverpage>
  </title-info></description>
  <body>
    <title><p>The Lady with the Dog</p></title>
    <section id="s1"><title><p>I</p></title>
      <p>It was said that a <emphasis>new</emphasis> person had appeared<a l:href="#n1" type="note">1</a>.</p>
      <empty-line/>
      <poem><stanza><v>A line</v></stanza></poem>
      <section><title><p>Inner</p></title><p>Nested &amp; deeper.</p></section>
    </section>
    <section><title><p>II</p></title><p>A week had passed. <strong>Bold</strong></p><image l:href="#cover.png"/></section>
  </body>
  <body name="notes"><section id="n1"><title><p>1</p></title><p>A footnote.</p></section></body>
  <binary id="cover.png" content-type="image/png">iVBORw0KGgo=</binary>
</FictionBook>
""";

    [Fact]
    public void Fb2_becomes_parts_with_headings_pictures_and_notes()
    {
        var b = Fb2Book.Read(Encoding.UTF8.GetBytes(Fb2));
        Assert.Equal("The Lady with the Dog", b.Title);
        Assert.Equal("Anton Chekhov", b.Author);
        Assert.Equal("en", b.Language);
        Assert.Equal("cover.png", b.CoverId);
        Assert.Equal(3, b.Parts.Count); // I, II, notes
        Assert.Equal("I", b.Parts[0].Title);
        Assert.Contains("<em>new</em>", b.Parts[0].Html);
        Assert.Contains("class=\"poem\"", b.Parts[0].Html);
        Assert.Contains("Nested &amp; deeper.", b.Parts[0].Html);
        Assert.Contains("<img src=\"img/cover.png\"", b.Parts[1].Html);
        Assert.Contains("<strong>Bold</strong>", b.Parts[1].Html);
        Assert.Contains(b.Headings, h => h.Title == "Inner" && h.Depth == 1 && h.Part == 0);
        Assert.Contains(b.Headings, h => h.Title == "II" && h.Part == 1);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, b.Images["cover.png"].Data);
        var linked = b.LinkedParts(i => $"part-{i:0000}.html");
        Assert.Contains("href=\"part-0002.html#n1\"", linked[0]);
        Assert.Equal("img/cover.png", Fb2Book.ImageFile("cover.png", "image/png"));
        Assert.Equal("img/a_b.jpg", Fb2Book.ImageFile("a b", "image/jpeg"));
    }

    [Fact]
    public void Fb2_in_a_zip_and_with_html_entities_and_1251()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arc-fb2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "b.fb2.zip");
            File.WriteAllBytes(path, Cbz(("book.fb2", Encoding.UTF8.GetBytes(Fb2.Replace("A week had passed.", "A&nbsp;week")))));
            var b = Fb2Book.Open(path);
            Assert.Contains("A week", b.Parts[1].Html.Replace("&#160;", " "));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var cyr = Fb2.Replace("utf-8", "windows-1251").Replace("The Lady with the Dog</book-title>", "Дама с собачкой</book-title>");
        var b2 = Fb2Book.Read(Encoding.GetEncoding(1251).GetBytes(cyr));
        Assert.Equal("Дама с собачкой", b2.Title);
        Assert.Throws<InvalidDataException>(() => Fb2Book.Read(Encoding.UTF8.GetBytes("<html/>")));
    }

    // ───────── MOBI ─────────

    static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

    /// <summary>A minimal MOBI 6 book: PalmDOC header, MOBI header, EXTH (author, title, cover), text records with trailing entries, a picture.</summary>
    static byte[] Mobi(string html, int encryption = 0, int compression = 2, int version = 6)
    {
        var text = Encoding.UTF8.GetBytes(html);
        var textRecs = new List<byte[]>();
        const int extraFlags = 0b11; // multibyte + one trailing entry
        for (int i = 0; i < text.Length; i += 4096)
        {
            var chunk = text[i..Math.Min(text.Length, i + 4096)];
            var body = compression == 2 ? PalmDoc.Compress(chunk) : chunk;
            textRecs.Add(body.Concat(new byte[] { 0x00 }).Concat(new byte[] { 0xAA, 0xBB, 0x83 }).ToArray());
        }
        int firstImage = 1 + textRecs.Count;
        var exth = new MemoryStream();
        void Exth(int type, byte[] data)
        {
            var b = new byte[8 + data.Length];
            BinaryPrimitives.WriteUInt32BigEndian(b, (uint)type);
            BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(4), (uint)b.Length);
            data.CopyTo(b, 8);
            exth.Write(b);
        }
        Exth(100, Encoding.UTF8.GetBytes("Jane Austen"));
        Exth(503, Encoding.UTF8.GetBytes("Emma"));
        var cover = new byte[4];
        Exth(201, cover);
        var exthBody = exth.ToArray();
        const int headerLength = 0xE8;
        var rec0 = new byte[16 + headerLength + 12 + exthBody.Length + 16];
        var r = rec0.AsSpan();
        BinaryPrimitives.WriteUInt16BigEndian(r, (ushort)compression);
        BinaryPrimitives.WriteUInt32BigEndian(r[4..], (uint)text.Length);
        BinaryPrimitives.WriteUInt16BigEndian(r[8..], (ushort)textRecs.Count);
        BinaryPrimitives.WriteUInt16BigEndian(r[10..], 4096);
        BinaryPrimitives.WriteUInt16BigEndian(r[12..], (ushort)encryption);
        "MOBI"u8.CopyTo(r[16..]);
        BinaryPrimitives.WriteUInt32BigEndian(r[20..], headerLength);
        BinaryPrimitives.WriteUInt32BigEndian(r[24..], 2);
        BinaryPrimitives.WriteUInt32BigEndian(r[28..], 65001);
        BinaryPrimitives.WriteUInt32BigEndian(r[36..], (uint)version);
        BinaryPrimitives.WriteUInt32BigEndian(r[80..], (uint)firstImage);
        BinaryPrimitives.WriteUInt32BigEndian(r[108..], (uint)firstImage);
        BinaryPrimitives.WriteUInt32BigEndian(r[128..], 0x40);
        BinaryPrimitives.WriteUInt16BigEndian(r[0xF2..], extraFlags);
        int at = 16 + headerLength;
        "EXTH"u8.CopyTo(r[at..]);
        BinaryPrimitives.WriteUInt32BigEndian(r[(at + 4)..], (uint)(12 + exthBody.Length));
        BinaryPrimitives.WriteUInt32BigEndian(r[(at + 8)..], 3);
        exthBody.CopyTo(rec0, at + 12);
        var name = "Emma (full name)"u8.ToArray();
        int nameAt = at + 12 + exthBody.Length;
        Array.Resize(ref rec0, nameAt + name.Length + 2);
        name.CopyTo(rec0, nameAt);
        BinaryPrimitives.WriteUInt32BigEndian(rec0.AsSpan(84), (uint)nameAt);
        BinaryPrimitives.WriteUInt32BigEndian(rec0.AsSpan(88), (uint)name.Length);

        var records = new List<byte[]> { rec0 };
        records.AddRange(textRecs);
        records.Add(Png);
        int headerSize = 78 + records.Count * 8 + 2;
        var file = new MemoryStream();
        var hdr = new byte[headerSize];
        Encoding.ASCII.GetBytes("Emma").CopyTo(hdr, 0);
        "BOOK"u8.CopyTo(hdr.AsSpan(60));
        "MOBI"u8.CopyTo(hdr.AsSpan(64));
        BinaryPrimitives.WriteUInt16BigEndian(hdr.AsSpan(76), (ushort)records.Count);
        int offset = headerSize;
        for (int i = 0; i < records.Count; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(hdr.AsSpan(78 + i * 8), (uint)offset);
            offset += records[i].Length;
        }
        file.Write(hdr);
        foreach (var rec in records) file.Write(rec);
        return file.ToArray();
    }

    [Fact]
    public void PalmDoc_round_trips_and_reads_back_references()
    {
        var text = Encoding.ASCII.GetBytes("the cat sat on the mat, the cat sat on the mat. Ünïcödé bytes: " + new string('x', 40));
        var latin = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(text) + "éÿ");
        Assert.Equal(latin, PalmDoc.Decompress(PalmDoc.Compress(latin)));
        Assert.True(PalmDoc.Compress(latin).Length < latin.Length);
        // "ab" then a back reference of 3 at distance 2 → "ababa"; 0xE1 is " a".
        Assert.Equal("ababa a", Encoding.ASCII.GetString(PalmDoc.Decompress(new byte[] { (byte)'a', (byte)'b', 0x80, (2 << 3) | 0, 0xE1 })));
    }

    [Fact]
    public void Trailing_entries_are_measured()
    {
        Assert.Equal(4, MobiBook.TrailingSize(new byte[] { 1, 2, 3, 0x00, 0xAA, 0xBB, 0x83 }.AsSpan(0, 7), 0b11) - 0); // 3 + 1
        Assert.Equal(0, MobiBook.TrailingSize(new byte[] { 1, 2, 3 }, 0));
        Assert.Equal(2, MobiBook.TrailingSize(new byte[] { 1, 2, 0x01 }, 1)); // multibyte: (1 & 3) + 1
    }

    [Fact]
    public void Mobi6_book_reads_title_text_links_pictures_and_parts()
    {
        var html = "<html><head><guide><reference type=\"toc\" filepos=0000000000/></guide></head><body>"
                 + "<h1>Chapter 1</h1><p>Emma Woodhouse, handsome, clever, and rich. <a filepos=0000000300>See note</a></p>"
                 + "<p><img recindex=\"00001\" /></p><mbp:pagebreak/>"
                 + "<h2>Chapter 2</h2><p>" + string.Concat(Enumerable.Repeat("She was the youngest of the two daughters. ", 150)) + "</p></body></html>";
        int target = Encoding.UTF8.GetByteCount(html[..html.IndexOf("<h2>", StringComparison.Ordinal)]);
        html = html.Replace("filepos=0000000300", "filepos=" + target.ToString("0000000000"));
        var b = MobiBook.Read(Mobi(html));
        Assert.Equal("Emma", b.Title);
        Assert.Equal("Jane Austen", b.Author);
        Assert.False(b.IsKf8);
        Assert.Equal("img/cover.png", b.Cover);
        Assert.Equal(2, b.Parts.Count);
        Assert.Equal("Chapter 1", b.Parts[0].Title);
        Assert.True(b.Parts[0].Html.Contains("Emma Woodhouse, handsome"), b.Parts[0].Html);
        Assert.DoesNotContain("<guide", b.Parts[0].Html);
        Assert.Contains($"href=\"#filepos{target}\"", b.Parts[0].Html);
        Assert.Contains($"id=\"filepos{target}\"", b.Parts[1].Html);
        Assert.Matches("<img [^>]*src=\"img/\\d{4}\\.png\"", b.Parts[0].Html);
        Assert.Contains(b.Files.Keys, k => k.StartsWith("img/", StringComparison.Ordinal) && k.EndsWith(".png", StringComparison.Ordinal));
        Assert.Contains(b.Headings, h => h.Title == "Chapter 2" && h.Part == 1 && h.Depth == 1);
        Assert.Contains("youngest of the two daughters", b.Parts[1].Html);
        // Uncompressed text reads the same.
        Assert.Equal(b.Parts[1].Html, MobiBook.Read(Mobi(html, compression: 1)).Parts[1].Html);
        // Info only: no text work.
        var info = MobiBook.ReadInfo(Mobi(html));
        Assert.Equal("Emma", info.Title);
        Assert.Empty(info.Parts);
    }

    [Fact]
    public void Drm_and_other_kindle_formats_are_explained()
    {
        var ex = Assert.Throws<MobiUnsupportedException>(() => MobiBook.Read(Mobi("<p>x</p>", encryption: 2)));
        Assert.True(ex.Drm);
        Assert.Contains("DRM", ex.Message);
        Assert.Throws<MobiUnsupportedException>(() => MobiBook.Read(Encoding.ASCII.GetBytes("TPZ0" + new string(' ', 100))));
        var kfx = new byte[100];
        kfx[0] = 0xEA;
        "DRMION"u8.CopyTo(kfx.AsSpan(1));
        Assert.True(Assert.Throws<MobiUnsupportedException>(() => MobiBook.Read(kfx)).Drm);
        Assert.Throws<InvalidDataException>(() => MobiBook.Read(new byte[10]));
        var notMobi = Mobi("<p>x</p>");
        "DATA"u8.CopyTo(notMobi.AsSpan(60));
        Assert.Throws<InvalidDataException>(() => MobiBook.Read(notMobi));
    }

    [Fact]
    public void Kf8_text_is_split_into_files_with_flows_and_pictures()
    {
        var html = "<?xml version=\"1.0\"?><html><head><link href=\"kindle:flow:0001?mime=text/css\"/></head><body aid=\"0\"></body></html>"
                 + "<div><h1>One</h1><p>First file <img src=\"kindle:embed:0001?mime=image/png\"/></p></div>"
                 + "<html><head></head><body></body></html><p>Second file text <a href=\"kindle:pos:fid:0001:off:0000000000\">link</a></p>";
        var b = MobiBook.Read(Mobi(html, version: 8));
        Assert.True(b.IsKf8);
        Assert.Equal(2, b.Parts.Count);
        Assert.Contains("First file", b.Parts[0].Html);
        Assert.Contains("src=\"img/", b.Parts[0].Html);
        Assert.DoesNotContain("<html", b.Parts[0].Html);
        Assert.Contains("Second file text", b.Parts[1].Html);
        Assert.Contains("href=\"#\"", b.Parts[1].Html);
        Assert.Equal(1, MobiBook.Base32("0001"));
        Assert.Equal(32 + 31, MobiBook.Base32("001V"));
    }

    [Fact]
    public void Huff_cdic_decodes_with_a_phrase_dictionary()
    {
        // 256 codes of 8 bits each (byte b is phrase 255 - b); phrase for 'H' expands to "Hello ", the rest are themselves.
        var huff = new byte[24 + 1024 + 512];
        "HUFF\0\0\0\x18"u8.CopyTo(huff);
        BinaryPrimitives.WriteUInt32BigEndian(huff.AsSpan(8), 24);
        BinaryPrimitives.WriteUInt32BigEndian(huff.AsSpan(12), 24 + 1024);
        for (int i = 0; i < 256; i++) BinaryPrimitives.WriteUInt32BigEndian(huff.AsSpan(24 + i * 4), 8 | 0x80 | (255u << 8));
        var cdic = new MemoryStream();
        cdic.Write("CDIC\0\0\0\x10"u8);
        var head = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(head, 256);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(4), 8);
        cdic.Write(head);
        var table = new byte[512];
        var phrases = new MemoryStream();
        for (int r = 0; r < 256; r++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(r * 2), (ushort)(512 + phrases.Length));
            byte b = (byte)(255 - r);
            var p = b == 'H' ? "Hello "u8.ToArray() : new[] { b };
            var len = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(len, (ushort)(0x8000 | p.Length));
            phrases.Write(len);
            phrases.Write(p);
        }
        cdic.Write(table);
        cdic.Write(phrases.ToArray());
        var dec = new HuffCdic(new[] { huff, cdic.ToArray() });
        Assert.Equal("Hello world", Encoding.ASCII.GetString(dec.Unpack(Encoding.ASCII.GetBytes("Hworld"))));
    }
}
