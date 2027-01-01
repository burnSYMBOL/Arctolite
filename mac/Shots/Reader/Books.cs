using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Arctolite.Services;
using Arctolite.UI;
using SkiaSharp;

namespace Arctolite.Checks;

/// <summary>Books made here for the checks: PDFs written by hand (outline, links, turned and cropped pages), ePubs, comics.</summary>
static class Books
{
    static readonly string[] Words = "the river turned slowly under a pale morning sky and nobody on the old stone bridge said anything for quite a while because the lamps were still burning along the far bank where the boats lay waiting for the tide".Split(' ');
    public static string Line(int seed, int words = 13) { var r = new Random(seed); return string.Join(' ', Enumerable.Range(0, words).Select(_ => Words[r.Next(Words.Length)])); }

    /// <summary>A PDF with real text: "Chapter" headings in an outline, a web link and a link to page 5 on page 2, page 3 turned, page 4 cropped.</summary>
    public static byte[] Pdf(int pages, string title = "A Guide to Rivers", bool extras = true, Func<int, string>? special = null)
    {
        var o = new List<string>(); int Add(string s) { o.Add(s); return o.Count; } int cat = Add(""), tree = Add(""), font = Add("<</Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding/WinAnsiEncoding>>"), info = Add($"<</Title({title})/Author(Ann Author)>>"); int first = o.Count + 1; int PageNo(int i) => first + i * 2;
        for (int i = 0; i < pages; i++)
        {
            var c = new StringBuilder($"BT /F1 22 Tf 60 720 Td (Page {i + 1} heading) Tj ET\nBT /F1 12 Tf 60 690 Td 16 TL\n"); for (int l = 0; l < 34; l++) c.Append($"({(l == 5 && special?.Invoke(i) is { } sp ? sp : Line(i * 100 + l))}) Tj T*\n"); c.Append("ET\n0.2 0.5 0.8 rg 60 60 180 40 re f\n");
            var more = extras ? i switch { 1 => $"/Annots[<</Type/Annot/Subtype/Link/Rect[60 56 240 104]/Border[0 0 0]/A<</S/URI/URI(https://example.com/from-pdf)>>>><</Type/Annot/Subtype/Link/Rect[60 700 300 745]/Border[0 0 0]/Dest[{PageNo(4)} 0 R/XYZ 0 700 0]>>]", 2 => "/Rotate 90", 3 => "/CropBox[40 40 500 760]", _ => "" } : "";
            Add($"<</Type/Page/Parent {tree} 0 R/MediaBox[0 0 612 792]/Resources<</Font<</F1 {font} 0 R>>>>/Contents {PageNo(i) + 1} 0 R{more}>>"); Add($"<</Length {Encoding.Latin1.GetByteCount(c.ToString())}>>stream\n{c}\nendstream");
        }
        string outline = ""; if (extras && pages >= 5) { int root = o.Count + 1; Add($"<</Type/Outlines/First {root + 1} 0 R/Last {root + 2} 0 R/Count 3>>"); Add($"<</Title(The Source)/Parent {root} 0 R/Next {root + 2} 0 R/Dest[{PageNo(0)} 0 R/XYZ 0 792 0]/First {root + 3} 0 R/Last {root + 3} 0 R/Count 1>>"); Add($"<</Title(The Mouth)/Parent {root} 0 R/Prev {root + 1} 0 R/Dest[{PageNo(pages - 2)} 0 R/XYZ 0 400 0]>>"); Add($"<</Title(A Small Spring)/Parent {root + 1} 0 R/Dest[{PageNo(2)} 0 R/XYZ 0 792 0]>>"); outline = $"/Outlines {root} 0 R"; }
        o[cat - 1] = $"<</Type/Catalog/Pages {tree} 0 R{outline}>>"; o[tree - 1] = $"<</Type/Pages/Count {pages}/Kids[{string.Join(' ', Enumerable.Range(0, pages).Select(i => PageNo(i) + " 0 R"))}]>>";
        var b = new StringBuilder("%PDF-1.5\n"); var at = new List<int>(); for (int i = 0; i < o.Count; i++) { at.Add(b.Length); b.Append($"{i + 1} 0 obj\n{o[i]}\nendobj\n"); } int x = b.Length; b.Append($"xref\n0 {o.Count + 1}\n0000000000 65535 f \n"); foreach (int p in at) b.Append($"{p:0000000000} 00000 n \n"); b.Append($"trailer\n<</Size {o.Count + 1}/Root {cat} 0 R/Info {info} 0 R>>\nstartxref\n{x}\n%%EOF"); return Encoding.Latin1.GetBytes(b.ToString());
    }
    /// <summary>The same PDF locked with a password, by macOS itself.</summary>
    public static bool Lock(string from, string to, string user, string owner) => Mac.Pool(() =>
    {
        Mac.Load("PDFKit"); var url = Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:"), Mac.Str(from)); var d = Mac.Send(Mac.Send(Mac.C("PDFDocument"), Mac.S("alloc")), Mac.S("initWithURL:"), url); var opt = Mac.Send(Mac.C("NSMutableDictionary"), Mac.S("dictionary"));
        Mac.Send(opt, Mac.S("setObject:forKey:"), Mac.Str(user), Mac.Str("kCGPDFContextUserPassword")); Mac.Send(opt, Mac.S("setObject:forKey:"), Mac.Str(owner), Mac.Str("kCGPDFContextOwnerPassword")); return (byte)Mac.Send(d, Mac.S("writeToFile:withOptions:"), Mac.Str(to), opt) != 0;
    });

    public static void Zip(string path, params (string Name, object Data)[] files) { File.Delete(path); using var z = ZipFile.Open(path, ZipArchiveMode.Create); foreach (var (n, d) in files) { using var s = z.CreateEntry(n).Open(); s.Write(d as byte[] ?? Encoding.UTF8.GetBytes((string)d)); } }
    const string Head = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>x</title><link rel=\"stylesheet\" href=\"../style.css\"/></head><body>";
    public static string Chapter(int n, int paragraphs, string extra = "") => $"{Head}<h1 id=\"top\">Chapter {n}</h1>{extra}{string.Join("", Enumerable.Range(0, paragraphs).Select(i => $"<p id=\"p{i}\">{Cap(Line(n * 1000 + i, 45))}. {Cap(Line(n * 2000 + i, 22))}.</p>"))}<h2 id=\"end\">The end of {n}</h2></body></html>"; static string Cap(string s) => char.ToUpper(s[0]) + s[1..];
    public static void Epub(string path, string title, params string[] chapters)
    {
        var items = string.Join("", chapters.Select((_, i) => $"<item id=\"c{i}\" href=\"text/c{i}.xhtml\" media-type=\"application/xhtml+xml\"/>")); var spine = string.Join("", chapters.Select((_, i) => $"<itemref idref=\"c{i}\"/>")); var nav = string.Join("", chapters.Select((_, i) => $"<navPoint id=\"n{i}\"><navLabel><text>Chapter {i + 1}</text></navLabel><content src=\"text/c{i}.xhtml\"/>{(i == 0 ? "<navPoint id=\"nx\"><navLabel><text>Its end</text></navLabel><content src=\"text/c0.xhtml#end\"/></navPoint>" : "")}</navPoint>"));
        var files = new List<(string, object)> { ("mimetype", "application/epub+zip"), ("META-INF/container.xml", "<?xml version=\"1.0\"?><container xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\" version=\"1.0\"><rootfiles><rootfile full-path=\"OEBPS/book.opf\" media-type=\"application/oebps-package+xml\"/></rootfiles></container>"), ("OEBPS/style.css", "h1{color:#a33} img{max-width:200px}"), ("OEBPS/cover.png", Cover(title, SKColors.DarkSlateBlue)), ("OEBPS/toc.ncx", $"<ncx xmlns=\"http://www.daisy.org/z3986/2005/ncx/\"><navMap>{nav}</navMap></ncx>"),
            ("OEBPS/book.opf", $"<package xmlns=\"http://www.idpf.org/2007/opf\" version=\"2.0\"><metadata xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>{title}</dc:title><dc:creator>Ella Writer</dc:creator><dc:language>en</dc:language><meta name=\"cover\" content=\"cov\"/></metadata><manifest><item id=\"cov\" href=\"cover.png\" media-type=\"image/png\"/><item id=\"ncx\" href=\"toc.ncx\" media-type=\"application/x-dtbncx+xml\"/><item id=\"css\" href=\"style.css\" media-type=\"text/css\"/>{items}</manifest><spine toc=\"ncx\">{spine}</spine></package>") }; for (int i = 0; i < chapters.Length; i++) files.Add(($"OEBPS/text/c{i}.xhtml", chapters[i])); Zip(path, files.ToArray());
    }
    public static byte[] Png(int w, int h, Action<SKCanvas> draw) { using var b = new SKBitmap(w, h); using (var c = new SKCanvas(b)) { c.Clear(SKColors.White); draw(c); } using var i = SKImage.FromBitmap(b); return i.Encode(SKEncodedImageFormat.Png, 90).ToArray(); }
    static byte[] Cover(string title, SKColor back) => Png(400, 600, c => { c.Clear(back); using var f = new SKFont(SKTypeface.FromFamilyName("Georgia", SKFontStyle.Bold), 44); using var p = new SKPaint { Color = SKColors.White, IsAntialias = true }; float y = 120; foreach (var w in title.Split(' ')) { c.DrawText(w, 40, y, f, p); y += 54; } });
    /// <summary>A comic page: a wide panel on top, two below, a wide one at the bottom, with white gutters.</summary>
    public static byte[] ComicPage(int n, int w = 1200, int h = 1800) => Png(w, h, c =>
    {
        var r = new Random(n); using var line = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 6, Color = SKColors.Black }; using var f = new SKFont(SKTypeface.FromFamilyName("Helvetica", SKFontStyle.Bold), 64); using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true }; int k = 0; float m = 40, third = (h - 4 * m) / 3;
        foreach (var q in new[] { new SKRect(m, m, w - m, m + third), new SKRect(m, 2 * m + third, w / 2f - m / 2, 2 * m + 2 * third), new SKRect(w / 2f + m / 2, 2 * m + third, w - m, 2 * m + 2 * third), new SKRect(m, 3 * m + 2 * third, w - m, h - m) }) { using var fill = new SKPaint { Color = SKColor.FromHsl(r.Next(360), 45, 62) }; c.DrawRect(q, fill); c.DrawRect(q, line); using var dark = new SKPaint { Color = SKColor.FromHsl(r.Next(360), 50, 35), IsAntialias = true }; c.DrawCircle(q.MidX, q.MidY + 40, Math.Min(q.Width, q.Height) / 4, dark); c.DrawText($"{n}-{++k}", q.Left + 30, q.Top + 80, f, ink); }
    });
    public static void Tar(string folder, params string[] a) { var i = new ProcessStartInfo("/usr/bin/bsdtar", a) { WorkingDirectory = folder }; using var p = Process.Start(i)!; p.WaitForExit(); }
}
