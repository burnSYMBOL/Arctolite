using Arctolite.Core.Apps.Reader;
using Arctolite.UI.Apps.Reader;

namespace Arctolite.Tests;

public class ReaderAnnotationTests
{
    const string Chapter = "It was the best of times, it was the worst of times, it was the age of wisdom, it was the age of foolishness.";

    static BookAnnotation At(string text, string quote, int nth = 0)
    {
        int i = -1;
        for (int k = 0; k <= nth; k++) i = text.IndexOf(quote, i + 1, StringComparison.Ordinal);
        return AnnotationAnchor.Create(text, i, i + quote.Length, 2, "OEBPS/ch3.xhtml", "green", "Chapter 3");
    }

    [Fact]
    public void Create_keeps_the_words_around_and_trims_spaces()
    {
        int i = Chapter.IndexOf("worst", StringComparison.Ordinal);
        var a = AnnotationAnchor.Create(Chapter, i - 1, i + 5 + 1, 2, "x.xhtml", "blue", "Ch");
        Assert.Equal("worst", a.Quote);
        Assert.Equal(i, a.Offset);
        Assert.EndsWith("the ", a.Prefix);
        Assert.StartsWith(" of times", a.Suffix);
        Assert.Equal("blue", a.Color);
        Assert.Equal(-1, a.Page);
    }

    [Fact]
    public void Resolves_the_right_one_of_repeated_words()
    {
        // "it was the age of" appears twice; the second is picked by the words around it.
        var a = At(Chapter, "it was the age of", 1);
        var r = AnnotationAnchor.Resolve(Chapter, a);
        Assert.NotNull(r);
        Assert.Equal(Chapter.LastIndexOf("it was the age of", StringComparison.Ordinal), r!.Value.Start);
    }

    [Fact]
    public void Survives_text_added_before_it_and_a_different_offset()
    {
        var a = At(Chapter, "it was the age of", 1);
        var changed = "A NEW PREFACE PARAGRAPH THAT MOVES EVERYTHING ALONG. " + Chapter;
        var r = AnnotationAnchor.Resolve(changed, a)!.Value;
        Assert.Equal("it was the age of", changed[r.Start..r.End]);
        Assert.Equal(changed.LastIndexOf("it was the age of", StringComparison.Ordinal), r.Start);
    }

    [Fact]
    public void Survives_different_white_space()
    {
        var a = At(Chapter, "the worst of times");
        var reflowed = Chapter.Replace("worst of", "worst\n    of");
        var r = AnnotationAnchor.Resolve(reflowed, a)!.Value;
        Assert.Equal("the worst\n    of times", reflowed[r.Start..r.End]);
    }

    [Fact]
    public void Case_differences_are_found_last_and_missing_words_give_null()
    {
        var a = At(Chapter, "age of wisdom");
        Assert.NotNull(AnnotationAnchor.Resolve(Chapter.ToUpperInvariant(), a));
        Assert.Null(AnnotationAnchor.Resolve("Something else entirely.", a));
        Assert.Null(AnnotationAnchor.Resolve(Chapter, new BookAnnotation { Quote = "" }));
    }

    [Fact]
    public void Normalize_maps_back_to_the_original()
    {
        var (t, map) = AnnotationAnchor.Normalize("a  b\n\tc");
        Assert.Equal("a b c", t);
        Assert.Equal(new[] { 0, 1, 3, 4, 6 }, map);
    }

    [Fact]
    public void Order_is_reading_order_without_deleted()
    {
        var list = new List<BookAnnotation>
        {
            new() { Id = "c", Chapter = 2, Offset = 5 },
            new() { Id = "a", Chapter = 0, Offset = 50 },
            new() { Id = "b", Chapter = 2, Offset = 1 },
            new() { Id = "x", Chapter = 0, Offset = 0, Deleted = true },
        };
        Assert.Equal(new[] { "a", "b", "c" }, AnnotationAnchor.InOrder(list).Select(a => a.Id));
    }

    [Fact]
    public void Markdown_export_has_sections_quotes_and_notes()
    {
        var a = At(Chapter, "best of times");
        a.Note = "Famous opening.\nSecond line.";
        var b = At(Chapter, "age of foolishness");
        b.Label = "Chapter 4";
        b.Chapter = 3;
        var gone = At(Chapter, "wisdom");
        gone.Deleted = true;
        var md = AnnotationExport.ToMarkdown("A Tale of Two Cities", "Charles Dickens", new[] { b, a, gone }, new DateTime(2026, 12, 6));
        Assert.StartsWith("# Highlights: A Tale of Two Cities\n", md);
        Assert.Contains("*Charles Dickens*", md);
        Assert.Contains("6 December 2026", md);
        Assert.True(md.IndexOf("## Chapter 3", StringComparison.Ordinal) < md.IndexOf("## Chapter 4", StringComparison.Ordinal));
        Assert.Contains("> best of times", md);
        Assert.Contains("**Note:** Famous opening.\nSecond line.", md);
        Assert.DoesNotContain("wisdom", md);
        Assert.Contains("Green", md);
    }

    [Fact]
    public void Export_file_name_is_safe()
    {
        Assert.Equal("Highlights - A-B- C.md", AnnotationExport.FileName("A/B: C"));
        Assert.Equal("Highlights - Book.md", AnnotationExport.FileName("  "));
    }

    [Fact]
    public void Page_css_has_every_colour()
    {
        var css = HighlightColors.PageCss();
        foreach (var c in HighlightColors.All) Assert.Contains($"data-c=\"{c.Name}\"", css);
        Assert.Contains("mark.arc-hl", ReaderPage.Template(new ReaderPageStyle()));
        Assert.Equal("rgba(255,214,10,0.42)", HighlightColors.Css("nope"));
    }

    [Fact]
    public void Page_script_marks_and_reports_selections()
    {
        var js = ReaderPage.Script("{}");
        Assert.Contains("R.marks = function", js);
        Assert.Contains("type: 'sel'", js);
        Assert.Contains("type: 'hl'", js);
        Assert.Contains("type: 'ready', text: R.text()", js);
    }

    [Fact]
    public void Pdf_nearest_letter_prefers_the_same_line_and_char_range_spans_letters()
    {
        var boxes = new List<PageRect>
        {
            new(0.10, 0.10, 0.12, 0.12), new(0.12, 0.10, 0.14, 0.12), // line 1: "ab"
            new(0.10, 0.20, 0.12, 0.22), new(0.12, 0.20, 0.14, 0.22), // line 2: "cd"
        };
        Assert.Equal(1, PdfGeometry.Nearest(boxes, 0.30, 0.11));
        Assert.Equal(2, PdfGeometry.Nearest(boxes, 0.05, 0.215));
        Assert.Equal(-1, PdfGeometry.Nearest(Array.Empty<PageRect>(), 0, 0));
        // Text "ab cd" (an added space between lines is letter -1).
        var letterOf = new[] { 0, 1, -1, 2, 3 };
        Assert.Equal((1, 4), PdfGeometry.CharRange(letterOf, 2, 1));
        Assert.Equal((0, 5), PdfGeometry.CharRange(letterOf, 0, 3));
    }
}
