using System.Diagnostics;
using System.IO.Compression;

namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// "ArctoliteReader --check" tries what the packaged app needs that a trimmed program could miss (the shelf as JSON, PDFs,
/// ebooks, comics from zip, tar and 7-Zip, voices, dictionaries), without a window and in a folder of its own.
/// </summary>
static class SelfCheck
{
    public static int Run(string[] _)
    {
        int bad = 0; void Say(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); } var dir = Directory.CreateTempSubdirectory("arctolite-reader-").FullName;
        try
        {
            Storage.AppsRoot = Path.Combine(dir, "home"); MacApp.Headless = true; Mac.Quiet = true; AppBuilder.Configure<Application>().UseSkia().UseHarfBuzz().UseStandardRuntimePlatformSubsystem().UseWindowingSubsystem(() => { }, "none").WithInterFont().SetupWithoutStarting(); T Wait<T>(Task<T> t) { while (!t.IsCompleted) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(2); } return t.GetAwaiter().GetResult(); }
            var s = System.Text.Json.JsonSerializer.Deserialize<ReaderSettings>(System.Text.Json.JsonSerializer.Serialize(new ReaderSettings { Look = AppLook.Oled, Theme = ReadTheme.Sepia, Folders = ["/x"], ComicGuided = false }, AppHost.Json), AppHost.Json)!; Say(s is { Look: AppLook.Oled, Theme: ReadTheme.Sepia, Folders: ["/x"], ComicGuided: false }, "settings are read back");
            string P(string n) => Path.Combine(dir, n); byte[] page = Picture(400, 600); var pdf = P("a.pdf"); using (var f = File.Create(pdf)) using (var d = SkiaSharp.SKDocument.CreatePdf(f, new SkiaSharp.SKDocumentPdfMetadata { Title = "Check Book" })) { using var font = new SkiaSharp.SKFont(SkiaSharp.SKTypeface.FromFamilyName("Helvetica"), 20); using var ink = new SkiaSharp.SKPaint(); for (int i = 1; i <= 3; i++) { var c = d.BeginPage(400, 600); c.DrawText("Words of page " + i, 40, 80, font, ink); d.EndPage(); } d.Close(); }
            using (var z = ZipFile.Open(P("b.epub"), ZipArchiveMode.Create)) { Put(z, "META-INF/container.xml", "<container><rootfiles><rootfile full-path=\"o.opf\"/></rootfiles></container>"); Put(z, "o.opf", "<package xmlns=\"http://www.idpf.org/2007/opf\"><metadata xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>Pub</dc:title><dc:creator>Someone</dc:creator></metadata><manifest><item id=\"a\" href=\"a.xhtml\" media-type=\"application/xhtml+xml\"/></manifest><spine><itemref idref=\"a\"/></spine></package>"); Put(z, "a.xhtml", "<html xmlns=\"http://www.w3.org/1999/xhtml\"><body><p>Hello</p></body></html>"); }
            using (var z = ZipFile.Open(P("c.cbz"), ZipArchiveMode.Create)) foreach (var n in new[] { "2.png", "10.png", "1.png" }) { using var o = z.CreateEntry(n).Open(); o.Write(page); }
            var pages = Directory.CreateDirectory(P("pages")).FullName; foreach (var n in new[] { "1.png", "2.png" }) File.WriteAllBytes(Path.Combine(pages, n), page); void Tar(params string[] a) { var i = new ProcessStartInfo("/usr/bin/bsdtar", a) { WorkingDirectory = pages }; using var p = Process.Start(i)!; p.WaitForExit(); } Tar("-cf", P("d.cbt"), "1.png", "2.png"); Tar("--format", "7zip", "-cf", P("e.cb7"), "1.png", "2.png"); File.WriteAllText(P("f.md"), "# A Note\n\nText."); File.WriteAllText(P("g.fb2"), "<FictionBook xmlns=\"http://www.gribuser.ru/xml/fictionbook/2.0\"><description><title-info><book-title>Fiction</book-title></title-info></description><body><section><p>Hi</p></section></body></FictionBook>");
            var lib = ReaderLibrary.Shared; var t = Stopwatch.StartNew(); foreach (var (n, title, cover) in new[] { ("a.pdf", "Check Book", true), ("b.epub", "Pub", false), ("c.cbz", "c", true), ("d.cbt", "d", false), ("e.cb7", "e", false), ("f.md", "A Note", false), ("g.fb2", "Fiction", false) }) { var b = Wait(lib.AddAsync(P(n))); Say(b is not null && b.Title == title && (b.Cover is not null) == cover, $"{n} is on the shelf as “{b?.Title}”"); }
            lib.Save(); ReaderLibrary.Forget(); Say(ReaderLibrary.Shared.Books.Count == 7 && ReaderLibrary.Shared.Books[1].Author == "Someone", "the shelf is read back");
            using (var d = Pdf.Open(pdf)) { t.Restart(); var w = d?.TextOf(1); Say(w is not null && w.Text.Contains("page 2") && w.Boxes.Length == w.Text.Length, "a PDF's words are found"); using var pic = d?.Tile(0, 2, new PixelRect(0, 0, 800, 1200)); Say(pic is { PixelSize.Width: 800 }, "a PDF page is drawn"); }
            foreach (var n in new[] { "c.cbz", "d.cbt", "e.cb7" }) { var files = ComicArchive.ExtractAll(P(n), P("x-" + n), null, default); Say(files.Count == (n == "c.cbz" ? 3 : 2) && File.ReadAllBytes(files[0]).Length == page.Length, n + " is unpacked"); }
            Say(ReaderWindow.PictureAsPdf(Path.Combine(pages, "1.png")) is { Length: > 500 }, "a comic page is made ready to print"); var voices = MacVoice.All(); Say(voices.Count > 0 && voices.All(v => v.Id.Length > 0 && v.Language.Length > 0), $"{voices.Count} voices"); Say(MacVoice.LanguageOf("The quick brown fox jumps over the lazy dog.") == "en" && MacVoice.LanguageOf("Der schnelle braune Fuchs springt über den faulen Hund.") == "de", "languages are told apart"); var word = Dictionary.Look("book"); Console.WriteLine(word is { } m ? $"ok   the dictionary knows “{m.Term}” ({m.Meaning.Length} characters)" : "note no dictionary is switched on");
        }
        catch (Exception e) { Say(false, e.ToString()); }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        Console.WriteLine(bad == 0 ? "All good." : $"{bad} wrong."); return bad == 0 ? 0 : 1;
    }
    static void Put(ZipArchive z, string name, string text) { using var w = new StreamWriter(z.CreateEntry(name).Open()); w.Write(text); }
    static byte[] Picture(int w, int h) { using var b = new SkiaSharp.SKBitmap(w, h); b.Erase(SkiaSharp.SKColors.SteelBlue); using var i = SkiaSharp.SKImage.FromBitmap(b); return i.Encode().ToArray(); }
}
