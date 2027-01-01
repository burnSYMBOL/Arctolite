using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Arctolite.Core.Apps.Translate;
using Arctolite.UI;
using Arctolite.Services;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Camera;
using Arctolite.UI.Apps.Translate;
using SkiaSharp;

namespace Arctolite;

/// <summary>
/// The packaged (trimmed) program without a window: settings, history and the language list survive, the engine is asked in
/// its own words, a PDF and a Word document are read and written, macOS reads a drawn picture, and the web, speech and
/// camera libraries are in place (none is started). Needs ARCTOLITE_HOME.
/// </summary>
static class SelfTest
{
    public static int Run()
    {
        if (Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is not { Length: > 0 }) { Console.WriteLine("Set ARCTOLITE_HOME to an empty folder first."); return 2; }
        bool all = true; void Is(string what, Func<bool> test) { bool ok; string why = ""; try { ok = test(); } catch (Exception e) { ok = false; why = " " + e; } all &= ok; Console.WriteLine($"{what} {ok}{why}"); }
        Is("settings", () => { AppHost.Save(TranslateApp.Info, new TranslateSettings { From = "es", To = "de", SpeechRate = 1.3, Latin = false, Voices = { ["de"] = "v" }, AutoTurns = true }); return AppHost.Load<TranslateSettings>(TranslateApp.Info) is { From: "es", To: "de", SpeechRate: 1.3, Latin: false, AutoTurns: true } s && s.Voices["de"] == "v"; });
        Is("history", () => { TranslateApp.History.Add("es", "en", "hola", "hello", DateTime.Now); TranslateApp.SaveHistory(); return File.ReadAllText(Path.Combine(AppHost.DataDir(TranslateApp.Info), "history.json")).Contains("hola"); });
        Is("language list", () =>
        {
            static string R(string from, string to, string type, string name) => $$"""{"id":"{{name}}","name":"{{name}}","version":"2.0","fileType":"{{type}}","fromLang":"{{from}}","toLang":"{{to}}","filter_expression":"","attachment":{"hash":"{{new string('a', 64)}}","size":1000,"filename":"{{name}}","location":"x/{{name}}","mimetype":"a/b"} }""";
            Directory.CreateDirectory(TranslateApp.Store.CatalogDir); File.WriteAllText(TranslateApp.Store.CatalogFile, "{\"data\":[" + string.Join(",", R("es", "en", "model", "model.esen.intgemm.alphas.bin"), R("es", "en", "vocab", "vocab.esen.spm")) + "]}"); return TranslateApp.Store.LoadCatalog().Pair("es", "en") is not null;
        });
        Is("engine requests", () =>
        {
            var pair = new InstalledPair("es", "en", "2.0", [new RemoteFile("model.esen.intgemm.alphas.bin", "model", "m", 1, "h"), new RemoteFile("vocab.esen.spm", "vocab", "v", 1, "h")], DateTimeOffset.Now);
            var r = EngineProtocol.TranslateRequest(7, [pair], "hola") + EngineProtocol.InitRequest(1) + EngineProtocol.ForgetRequest(2); return r.Contains("hola") && r.Contains("model.esen") && r.Contains("forget") && EngineProtocol.ParseReply("{\"id\":7,\"ok\":true,\"text\":\"hello\"}") is { Id: 7, Ok: true, Text: "hello" };
        });
        Is("PDF", () =>
        {
            using var m = new MemoryStream(); using (var doc = SKDocument.CreatePdf(m)) { var c = doc.BeginPage(595, 842); using var f = new SKFont(SKTypeface.FromFamilyName("Arial"), 16); using var p = new SKPaint(); c.DrawText("The train leaves at nine", 72, 120, f, p); doc.EndPage(); doc.Close(); }
            var pdf = m.ToArray(); var blocks = PdfTranslate.ReadBlocks(pdf); var o = PdfTranslate.Write(pdf, blocks, blocks.Select(_ => "Der Zug fährt").ToList(), TranslateWindow.PdfFonts("de")); return blocks.Count > 0 && string.Join(' ', PdfTranslate.ReadBlocks(o).Select(b => b.Text)).Contains("fährt");
        });
        Is("Word", () =>
        {
            using var m = new MemoryStream();
            using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
            {
                void E(string n, string t) { using var w = new StreamWriter(z.CreateEntry(n).Open(), new UTF8Encoding(false)); w.Write(t); }
                E("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
                E("_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
                E("word/document.xml", "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>hello</w:t></w:r></w:p></w:body></w:document>");
            }
            // (Save closes the document's stream, so nothing is disposed after it.)
            var (doc, ms, paras) = DocxTranslate.Open(m.ToArray()); DocxTranslate.Apply(paras[0], "hola"); return DocxTranslate.Open(DocxTranslate.Save(doc, ms)).Paragraphs[0].Text == "hola";
        });
        Is("text in pictures", () =>
        {
            using var b = new SKBitmap(700, 160); using var c = new SKCanvas(b); c.Clear(SKColors.White); using var f = new SKFont(SKTypeface.FromFamilyName("Arial"), 48); using var p = new SKPaint { Color = SKColors.Black, IsAntialias = true }; c.DrawText("Salida de emergencia", 40, 95, f, p); using var i = SKImage.FromBitmap(b); using var e = i.Encode(SKEncodedImageFormat.Png, 100);
            return string.Join(' ', TranslateOcr.Read(e.ToArray(), 700, 160, "es").Lines.Select(l => l.Text)).Contains("Salida de emergencia");
        });
        Is("glossary", () => { Glossary.Terms.Add(new() { From = "en", To = "es", Word = "house", Means = "Casa" }); Glossary.Save(); var put = new List<string>(); return File.ReadAllText(Path.Combine(AppHost.DataDir(TranslateApp.Info), "glossary.json")).Contains("Casa") && Glossary.Plain(Glossary.Fill(Glossary.Mark("a house & more", Glossary.For("en", "es"), put), put)) == "a Casa & more"; });
        Is("other documents", () =>
        {
            using var m = new MemoryStream(); using (var z = new ZipArchive(m, ZipArchiveMode.Create, true)) foreach (var (n, t) in new[] { ("META-INF/container.xml", "<c/>"), ("a.xhtml", "<html xmlns=\"http://www.w3.org/1999/xhtml\"><body><p>the <b>old</b> house</p></body></html>"), ("xl/sharedStrings.xml", "<sst><si><t>old</t></si></sst>"), ("ppt/slides/slide1.xml", "<s xmlns:a=\"a\"><a:p><a:r><a:t>old</a:t></a:r></a:p></s>") }) { using var w = new StreamWriter(z.CreateEntry(n).Open()); w.Write(t); }
            return new[] { "epub", "xlsx", "pptx" }.All(k => { var d = FilesWork.Open(k, m.ToArray()); var o = d.Save(d.Paras.Select(p => p.Select((string t, int i) => (i, t.Replace("old", "alt"))).ToList()).ToList(), "de"); return FilesWork.Open(k, o).Paras[0].Any(r => r == "alt"); }) && FilesWork.Open("srt", "1\n00:00:01,000 --> 00:00:02,000\nHi there\n"u8.ToArray()).Paras.Count == 1;
        });
        Is("scanned PDF", () =>
        {
            using var b = new SKBitmap(1000, 400); using (var c = new SKCanvas(b)) { c.Clear(SKColors.White); using var f = new SKFont(SKTypeface.FromFamilyName("Arial"), 44); using var p = new SKPaint { Color = SKColors.Black, IsAntialias = true }; c.DrawText("Salida de emergencia", 60, 180, f, p); } var file = Path.Combine(AppHost.DataDir(TranslateApp.Info), "scan.pdf"); using (var s = File.Create(file)) using (var doc = SKDocument.CreatePdf(s)) { doc.BeginPage(500, 200).DrawBitmap(b, new SKRect(0, 0, 500, 200)); doc.EndPage(); doc.Close(); }
            using var pdf = Pdf.Open(file); return pdf is { Count: 1 } && pdf.SizeOf(0).Width == 500; // (drawing it needs the window system)
        });
        Is("dictionary", () => { var d = Lookup.Real("house"); Console.Write(d is null ? "(none switched on) " : $"({d.Length} characters) "); return true; });
        Is("pronunciation", Latin.Check);
        Is("service and other apps", Selection.CheckService);
        Is("web library", () => WebPane.Available);
        Is("speech library", () => File.Exists(Path.Combine(AppContext.BaseDirectory, "..", "Frameworks", "libarctolitespeech.dylib")));
        Is("camera library", () => { var h = NativeLibrary.Load("arctolitecamera", typeof(Cam).Assembly, null); return NativeLibrary.TryGetExport(h, "cam_look", out _); });
        return all ? 0 : 1;
    }
}
