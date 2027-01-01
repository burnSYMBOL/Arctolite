using Arctolite.Core.Apps.Translate;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Arctolite.Tests;

public class PdfTranslateTests
{
    static byte[] SamplePdf()
    {
        using var b = new PdfDocumentBuilder();
        var font = b.AddStandard14Font(Standard14Font.Helvetica);
        var page = b.AddPage(595, 842);
        page.AddText("Welcome to the museum", 14, new PdfPoint(72, 760), font);
        page.AddText("of modern art in town.", 14, new PdfPoint(72, 743), font);
        page.AddText("Opening hours every day", 10, new PdfPoint(72, 500), font);
        b.AddPage(595, 842).AddText("Second page text here", 12, new PdfPoint(100, 700), font);
        return b.Build();
    }

    [Fact]
    public void Reads_blocks_with_positions()
    {
        var blocks = PdfTranslate.ReadBlocks(SamplePdf());
        Assert.Contains(blocks, x => x.Page == 1 && x.Text.Contains("Welcome to the museum") && x.Text.Contains("modern art"));
        var first = blocks.First(x => x.Text.Contains("Welcome"));
        Assert.InRange(first.Left, 70, 74);
        Assert.InRange(first.FontSize, 13, 15);
        Assert.Contains(blocks, x => x.Page == 2 && x.Text == "Second page text here");
    }

    [Fact]
    public void Writes_the_translation_in_place()
    {
        var pdf = SamplePdf();
        var blocks = PdfTranslate.ReadBlocks(pdf);
        var tr = blocks.Select(b => b.Text.ToUpperInvariant() + " EXTRA WORDS THAT MAKE IT LONGER").ToList();
        var fonts = new List<byte[]>();
        foreach (var f in new[] { "/System/Library/Fonts/Supplemental/Arial.ttf", @"C:\Windows\Fonts\arial.ttf" })
            if (File.Exists(f)) fonts.Add(File.ReadAllBytes(f));
        var output = PdfTranslate.Write(pdf, blocks, tr, fonts);
        using var doc = PdfDocument.Open(output);
        Assert.Equal(2, doc.NumberOfPages);
        var text = string.Join(" ", doc.GetPage(1).GetWords().Select(w => w.Text));
        Assert.Contains("WELCOME", text);
        Assert.Contains("EXTRA", text);
        // The new text stays inside the page, near the old block.
        var w0 = doc.GetPage(1).GetWords().First(w => w.Text == "WELCOME");
        Assert.InRange(w0.BoundingBox.Left, 70, 76);
        Assert.InRange(w0.BoundingBox.Top, 700, 780);
    }

    [Fact]
    public void Letters_no_font_has_fail_cleanly()
    {
        var pdf = SamplePdf();
        var blocks = PdfTranslate.ReadBlocks(pdf);
        Assert.Throws<PdfLayoutException>(() => PdfTranslate.Write(pdf, blocks, blocks.Select(_ => "東京駅").ToList(), Array.Empty<byte[]>()));
        var html = PdfTranslate.SideBySideHtml("Doc <1>", blocks, blocks.Select(_ => "東京駅").ToList(), "en", "ja");
        Assert.Contains("東京駅", html);
        Assert.Contains("Doc &lt;1&gt;", html);
        Assert.Contains("Page 2", html);
        Assert.Contains("dir=\"rtl\"", PdfTranslate.SideBySideHtml("x", blocks, blocks.Select(_ => "שלום").ToList(), "en", "he"));
        Assert.True(PdfTranslate.NeedsHtml("ar"));
        Assert.False(PdfTranslate.NeedsHtml("de"));
    }

    [Fact]
    public void Wrap_and_fit()
    {
        double M(string s, double size) => s.Length * size * 0.5;
        var lines = PdfTranslate.Wrap("one two three four", 40, s => M(s, 10));
        Assert.Equal(new[] { "one two", "three", "four" }, lines);
        var (size, fit) = PdfTranslate.Fit("one two three four five six", 100, 20, 12, M);
        Assert.True(size < 12);
        Assert.True(fit.Count * size * 1.15 <= 20 + size * 0.35);
        Assert.Equal(12, PdfTranslate.Fit("hi", 100, 100, 12, M).Size);
    }
}

public class DocxTranslateTests
{
    static byte[] SampleDocx()
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(
                new Paragraph(
                    new Run(new RunProperties(new Bold()), new Text("Hello ") { Space = SpaceProcessingModeValues.Preserve }),
                    new Run(new Text("big world"))),
                new Paragraph(new Run(new Text(""))),
                new Table(new TableRow(new TableCell(new Paragraph(new Run(new Text("In a table")))))),
                new Paragraph(new Hyperlink(new Run(new Text("a link"))) { Id = "x" })));
            var header = main.AddNewPart<HeaderPart>();
            header.Header = new Header(new Paragraph(new Run(new Text("Header text"))));
        }
        return ms.ToArray();
    }

    [Fact]
    public void Translates_runs_in_place_keeping_formatting()
    {
        var (doc, ms, paras) = DocxTranslate.Open(SampleDocx());
        Assert.Equal(new[] { "Hello big world", "In a table", "a link", "Header text" }, paras.Select(p => p.Text));
        foreach (var p in paras) DocxTranslate.Apply(p, p.Text.ToUpperInvariant());
        var bytes = DocxTranslate.Save(doc, ms);
        using var check = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        var body = check.MainDocumentPart!.Document!.Body!;
        var runs = body.Elements<Paragraph>().First().Elements<Run>().ToList();
        Assert.Equal("HELLO ", runs[0].InnerText);
        Assert.NotNull(runs[0].RunProperties?.Bold); // still bold
        Assert.Equal("BIG WORLD", runs[1].InnerText);
        Assert.Contains("IN A TABLE", body.InnerText);
        Assert.Contains("A LINK", body.InnerText);
        Assert.Equal("HEADER TEXT", check.MainDocumentPart.HeaderParts.First().Header!.InnerText);
    }

    [Theory]
    [InlineData("Hola gran mundo", new[] { 6, 9 }, new[] { "Hola ", "gran mundo" })]
    [InlineData("Bonjour", new[] { 6, 9 }, new[] { "", "Bonjour" })]
    [InlineData("A B C D", new[] { 0, 4, 0, 4 }, new[] { "", "A B ", "", "C D" })]
    [InlineData("one", new[] { 3 }, new[] { "one" })]
    public void Distribute(string text, int[] lengths, string[] expected) => Assert.Equal(expected, DocxTranslate.Distribute(text, lengths));

    [Fact]
    public void Distribute_keeps_all_text()
    {
        var r = new Random(1);
        for (int i = 0; i < 200; i++)
        {
            var words = Enumerable.Range(0, r.Next(1, 30)).Select(_ => new string('x', r.Next(1, 9)));
            var text = string.Join(" ", words);
            var lengths = Enumerable.Range(0, r.Next(1, 8)).Select(_ => r.Next(0, 20)).ToArray();
            if (lengths.Sum() == 0) lengths[0] = 1;
            Assert.Equal(text, string.Concat(DocxTranslate.Distribute(text, lengths)));
        }
    }
}
