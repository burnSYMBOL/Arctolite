using System.IO.Compression;
using System.Text;
using Arctolite.UI.Apps.Music;
using Arctolite.UI.Apps.Reader;

namespace Arctolite.Tests;

public class LyricsTests
{
    [Fact]
    public void Parses_lrc_with_repeats_offset_and_tags()
    {
        var lrc = "[ar:Someone]\n[offset:+500]\n[00:01.00]Hello\n[00:05.50][00:20.25]Chorus <00:05.90>line\n[00:10]Plain\nno stamp";
        var lines = Lyrics.ParseLrc(lrc);
        Assert.Equal(4, lines.Count);
        Assert.Equal(TimeSpan.FromSeconds(0.5), lines[0].Time);
        Assert.Equal("Hello", lines[0].Text);
        Assert.Equal("Chorus line", lines[1].Text);
        Assert.Equal(TimeSpan.FromSeconds(9.5), lines[2].Time);
        Assert.Equal(TimeSpan.FromSeconds(19.75), lines[3].Time);
        Assert.True(Lyrics.LooksSynced(lrc));
        Assert.False(Lyrics.LooksSynced("Just words\nmore words"));
    }

    [Fact]
    public void Finds_the_current_line()
    {
        var lines = Lyrics.ParseLrc("[00:01.00]a\n[00:03.00]b\n[00:07.00]c");
        Assert.Equal(-1, Lyrics.IndexAt(lines, TimeSpan.FromSeconds(0.5)));
        Assert.Equal(0, Lyrics.IndexAt(lines, TimeSpan.FromSeconds(2)));
        Assert.Equal(1, Lyrics.IndexAt(lines, TimeSpan.FromSeconds(3)));
        Assert.Equal(2, Lyrics.IndexAt(lines, TimeSpan.FromSeconds(99)));
    }
}

public class PlaylistFileTests
{
    [Fact]
    public void Reads_extended_m3u_with_relative_paths()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "lists");
        var text = "#EXTM3U\n#EXTINF:185,Artist - Song\nsongs/a.mp3\n#EXTINF:-1,Stream\nhttp://radio/x\nfile:///" + Path.Combine(Path.GetTempPath(), "b.flac").TrimStart('/').Replace('\\', '/') + "\n";
        var list = M3u.Parse(text, baseDir);
        Assert.Equal(2, list.Count);
        Assert.Equal(Path.GetFullPath(Path.Combine(baseDir, "songs", "a.mp3")), list[0].Path);
        Assert.Equal("Artist - Song", list[0].Title);
        Assert.Equal(185, list[0].Seconds);
        Assert.EndsWith("b.flac", list[1].Path);
    }

    [Fact]
    public void Round_trips()
    {
        var p = Path.Combine(Path.GetTempPath(), "x.mp3");
        var text = M3u.Write(new[] { new M3uEntry(p, "X", 61.4) });
        Assert.StartsWith("#EXTM3U", text);
        var back = M3u.Parse(text, "/");
        Assert.Single(back);
        Assert.Equal(p, back[0].Path);
        Assert.Equal(61, back[0].Seconds);
    }
}

public class QueueMathTests
{
    [Fact]
    public void Next_respects_repeat()
    {
        Assert.Equal(1, QueueMath.Next(0, 3, RepeatMode.Off, false));
        Assert.Null(QueueMath.Next(2, 3, RepeatMode.Off, false));
        Assert.Equal(0, QueueMath.Next(2, 3, RepeatMode.All, false));
        Assert.Equal(2, QueueMath.Next(2, 3, RepeatMode.One, false));
        Assert.Equal(0, QueueMath.Next(2, 3, RepeatMode.One, true));
        Assert.Null(QueueMath.Next(0, 0, RepeatMode.All, false));
        Assert.Equal(2, QueueMath.Previous(0, 3, RepeatMode.All));
        Assert.Equal(0, QueueMath.Previous(0, 3, RepeatMode.Off));
    }

    [Fact]
    public void Shuffle_keeps_every_song_and_starts_with_the_chosen_one()
    {
        var order = QueueMath.ShuffleOrder(50, 17, new Random(4));
        Assert.Equal(17, order[0]);
        Assert.Equal(Enumerable.Range(0, 50), order.OrderBy(i => i));
    }

    [Fact]
    public void Sort_key_and_time()
    {
        Assert.Equal("BEATLES", QueueMath.SortKey("The Beatles"));
        Assert.Equal("THE", QueueMath.SortKey("The"));
        Assert.Equal("3:07", QueueMath.Time(TimeSpan.FromSeconds(187)));
        Assert.Equal("1:02:03", QueueMath.Time(new TimeSpan(1, 2, 3)));
    }
}

public class EpubTests
{
    static ZipArchive Make(Dictionary<string, string> files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (name, body) in files)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), Encoding.UTF8);
                w.Write(body);
            }
        ms.Position = 0;
        return new ZipArchive(ms, ZipArchiveMode.Read);
    }

    const string Container = "<?xml version=\"1.0\"?><container version=\"1.0\" xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\"><rootfiles><rootfile full-path=\"OEBPS/content.opf\" media-type=\"application/oebps-package+xml\"/></rootfiles></container>";

    [Fact]
    public void Reads_epub3_nav_spine_and_cover()
    {
        var opf = """
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0"><metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
            <dc:title>My Book</dc:title><dc:creator>Ann Author</dc:creator><dc:language>en</dc:language></metadata>
            <manifest><item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
            <item id="c1" href="Text/ch%201.xhtml" media-type="application/xhtml+xml"/><item id="c2" href="Text/ch2.xhtml" media-type="application/xhtml+xml"/>
            <item id="img" href="Images/front.jpg" media-type="image/jpeg" properties="cover-image"/></manifest>
            <spine><itemref idref="c1"/><itemref idref="c2"/><itemref idref="nav" linear="no"/></spine></package>
            """;
        var nav = """
            <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops"><body>
            <nav epub:type="toc"><ol><li><a href="Text/ch%201.xhtml">One</a><ol><li><a href="Text/ch%201.xhtml#s2">One, part two</a></li></ol></li>
            <li><a href="Text/ch2.xhtml">Two</a></li></ol></nav></body></html>
            """;
        using var zip = Make(new() { ["META-INF/container.xml"] = Container, ["OEBPS/content.opf"] = opf, ["OEBPS/nav.xhtml"] = nav });
        var b = EpubBook.Read(zip);
        Assert.Equal("My Book", b.Title);
        Assert.Equal("Ann Author", b.Author);
        Assert.Equal(new[] { "OEBPS/Text/ch 1.xhtml", "OEBPS/Text/ch2.xhtml" }, b.Spine);
        Assert.Equal("OEBPS/Images/front.jpg", b.Cover);
        Assert.Equal(3, b.Toc.Count);
        Assert.Equal(1, b.Toc[1].Depth);
        Assert.Equal("OEBPS/Text/ch 1.xhtml#s2", b.Toc[1].Href);
        Assert.Equal(0, b.SpineIndexOf(b.Toc[1].Href));
        Assert.Equal(1, b.SpineIndexOf(b.Toc[2].Href));
    }

    [Fact]
    public void Reads_epub2_ncx_and_meta_cover()
    {
        var opf = """
            <package xmlns="http://www.idpf.org/2007/opf" version="2.0"><metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
            <dc:title>Old</dc:title><meta name="cover" content="cov"/></metadata>
            <manifest><item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/><item id="cov" href="../cover.png" media-type="image/png"/>
            <item id="a" href="a.html" media-type="application/xhtml+xml"/></manifest><spine toc="ncx"><itemref idref="a"/></spine></package>
            """;
        var ncx = """
            <ncx xmlns="http://www.daisy.org/z3986/2005/ncx/"><navMap><navPoint id="p1"><navLabel><text>Start</text></navLabel><content src="a.html"/>
            <navPoint id="p2"><navLabel><text>Inner</text></navLabel><content src="a.html#x"/></navPoint></navPoint></navMap></ncx>
            """;
        using var zip = Make(new() { ["META-INF/container.xml"] = Container, ["OEBPS/content.opf"] = opf, ["OEBPS/toc.ncx"] = ncx });
        var b = EpubBook.Read(zip);
        Assert.Equal("cover.png", b.Cover);
        Assert.Equal(new[] { "Start", "Inner" }, b.Toc.Select(t => t.Title));
        Assert.Equal(1, b.Toc[1].Depth);
    }

    [Fact]
    public void Combine_resolves_parent_folders()
    {
        Assert.Equal("OEBPS/Images/a.png", EpubBook.Combine("OEBPS/Text/", "../Images/a.png"));
        Assert.Equal("x.html#y", EpubBook.Combine("", "./x.html#y"));
    }
}

public class BookTextTests
{
    [Fact]
    public void Html_to_text_and_search()
    {
        var t = BookText.FromHtml("<html><head><title>x</title><style>p{}</style></head><body><p>Hello&nbsp;<b>brave</b> new\n world</p><script>var a;</script></body></html>");
        Assert.Equal("Hello brave new world", t.Replace(' ', ' '));
        var hits = BookText.Find("one two ONE three one", "one");
        Assert.Equal(3, hits.Count);
        Assert.Equal(8, hits[1].Index);
    }

    [Fact]
    public void Markdown_basics()
    {
        var html = BookText.MarkdownToHtml("# Title\n\nSome **bold** and *it* with `a<b`.\n\n- one\n- two\n\n1. first\n\n> quoted\n\n```\ncode <x>\n```\n[link](http://x.y)");
        Assert.Contains("<h1>Title</h1>", html);
        Assert.Contains("<strong>bold</strong>", html);
        Assert.Contains("<em>it</em>", html);
        Assert.Contains("<code>a&lt;b</code>", html);
        Assert.Contains("<ul>\n<li>one</li>\n<li>two</li>\n</ul>", html);
        Assert.Contains("<ol>", html);
        Assert.Contains("<blockquote>", html);
        Assert.Contains("code &lt;x&gt;", html);
        Assert.Contains("<a href=\"http://x.y\">link</a>", html);
    }
}

public class CodeContentTests
{
    [Fact]
    public void Recognises_common_codes()
    {
        var web = Arctolite.UI.Apps.Camera.CodeContent.From("https://example.com/a?b=1", true);
        Assert.Equal("Website", web.Kind);
        Assert.Equal("https://example.com/a?b=1", web.OpenUri);

        var wifi = Arctolite.UI.Apps.Camera.CodeContent.From(@"WIFI:T:WPA;S:Home\;Net;P:se\:cret;;", true);
        Assert.Equal("Wi-Fi network", wifi.Kind);
        Assert.Equal("Home;Net", wifi.CopyText);
        Assert.Equal("se:cret", wifi.SecondaryCopy);

        Assert.Equal("Email", Arctolite.UI.Apps.Camera.CodeContent.From("mailto:a@b.c?subject=x", true).Kind);
        Assert.Equal("a@b.c", Arctolite.UI.Apps.Camera.CodeContent.From("mailto:a@b.c?subject=x", true).Display);
        Assert.Equal("Phone number", Arctolite.UI.Apps.Camera.CodeContent.From("tel:+123", true).Kind);
        Assert.Equal("Product barcode", Arctolite.UI.Apps.Camera.CodeContent.From("4006381333931", false).Kind);
        Assert.Equal("Contact", Arctolite.UI.Apps.Camera.CodeContent.From("BEGIN:VCARD\nFN:Ann Lee\nEND:VCARD", true).Kind);
        Assert.Equal("Text", Arctolite.UI.Apps.Camera.CodeContent.From("hello there", true).Kind);
    }
}

public class PdfGeometryTests
{
    static PdfGeometry.Glyph G(string v, double l, double b, double r, double t) => new(v, l, b, r, t);

    [Fact]
    public void Joins_letters_with_spaces_and_line_breaks()
    {
        var letters = new[]
        {
            G("H", 10, 100, 16, 110), G("i", 16, 100, 19, 110),
            G("y", 30, 100, 36, 110), G("o", 36, 100, 42, 110),
            G("u", 10, 80, 16, 90),
        };
        var (text, map) = PdfGeometry.Join(letters);
        Assert.Equal("Hi yo u", text);
        Assert.Equal(new[] { 0, 1, -1, 2, 3, -1, 4 }, map);
    }

    [Fact]
    public void Normalizes_boxes_for_each_rotation()
    {
        // A 100 x 200 crop box starting at (0, 0); a box near the top left.
        var r0 = PdfGeometry.Normalize(10, 180, 20, 190, 0, 0, 100, 200, 0);
        Assert.Equal(new PageRect(0.1, 0.05, 0.2, 0.1), r0);
        var r90 = PdfGeometry.Normalize(10, 180, 20, 190, 0, 0, 100, 200, 90);
        Assert.Equal(0.9, r90.Left, 6); Assert.Equal(0.95, r90.Right, 6);
        Assert.Equal(0.1, r90.Top, 6); Assert.Equal(0.2, r90.Bottom, 6);
        var r180 = PdfGeometry.Normalize(10, 180, 20, 190, 0, 0, 100, 200, 180);
        Assert.Equal(0.8, r180.Left, 6); Assert.Equal(0.9, r180.Top, 6);
        var r270 = PdfGeometry.Normalize(10, 180, 20, 190, 0, 0, 100, 200, 270);
        Assert.Equal(0.05, r270.Left, 6); Assert.Equal(0.8, r270.Top, 6);
    }

    [Fact]
    public void Merges_letter_boxes_into_lines()
    {
        var lines = PdfGeometry.Lines(new[] { new PageRect(0.1, 0.1, 0.12, 0.12), new PageRect(0.12, 0.1, 0.14, 0.12), new PageRect(0.1, 0.2, 0.12, 0.22) });
        Assert.Equal(2, lines.Count);
        Assert.Equal(new PageRect(0.1, 0.1, 0.14, 0.12), lines[0]);
    }
}
