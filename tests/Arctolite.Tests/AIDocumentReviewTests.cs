using System.IO.Compression;
using System.Text;
using Arctolite.Core.Apps.AI;
using Xunit;

namespace Arctolite.Tests;

public class AIDocumentReviewTests
{
    static MemoryStream Zip(params (string Name, string Content)[] parts)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in parts)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(content);
            }
        ms.Position = 0;
        return ms;
    }

    static string Slide(string text) =>
        $"""<p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"><p:cSld><p:spTree><p:sp><p:txBody><a:p><a:r><a:t>{text}</a:t></a:r></a:p></p:txBody></p:sp></p:spTree></p:cSld></p:sld>""";

    [Fact]
    public void Slides_without_a_slide_list_are_read_in_number_order_even_with_a_huge_number()
    {
        // No slide list in presentation.xml: the slides are found by name. A number too big for an int used to throw
        // OverflowException (which nothing catches: one such file stopped the whole library index).
        var pres = """<p:presentation xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"/>""";
        var (text, _) = DocumentReader.ReadPptx(Zip(("ppt/presentation.xml", pres), ("ppt/slides/slide10.xml", Slide("Tenth")),
            ("ppt/slides/slide2.xml", Slide("Second")), ("ppt/slides/slide99999999999.xml", Slide("Last"))));
        Assert.True(text.IndexOf("Second", StringComparison.Ordinal) < text.IndexOf("Tenth", StringComparison.Ordinal), text);
        Assert.True(text.IndexOf("Tenth", StringComparison.Ordinal) < text.IndexOf("Last", StringComparison.Ordinal), text);
    }

    static double Seconds(Action a) { var sw = System.Diagnostics.Stopwatch.StartNew(); a(); return sw.Elapsed.TotalSeconds; }

    [Fact]
    public void A_transcript_with_unclosed_tags_is_read_in_linear_time()
    {
        var bad = string.Concat(Enumerable.Repeat("<p>a", 60_000));
        Assert.True(Seconds(() => FocusSources.ParseTimedText(bad)) < 1.5);
        // Each cue on its own (the lazy match still stops at the first closing tag).
        Assert.Equal("Hello there. And more", FocusSources.ParseTimedText("<timedtext><body><p t=\"0\">Hello <s>there</s>.</p><p t=\"9\">And more</p></body></timedtext>").Replace('\n', ' '));
        Assert.Equal("one two", FocusSources.ParseTimedText("<transcript><text start=\"0\">one</text><text start=\"1\">two</text></transcript>"));
    }

    [Fact]
    public void Speech_text_of_a_long_line_of_stars_is_fast()
    {
        var bad = string.Concat(Enumerable.Repeat("*a ", 20_000));
        Assert.True(Seconds(() => SpeechText.Clean(bad)) < 1.5);
        Assert.Equal("This is important and so is this.", SpeechText.Clean("This is *important* and so is _this_."));
    }
}
