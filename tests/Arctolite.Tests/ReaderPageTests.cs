using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Reader;

namespace Arctolite.Tests;

public class ReaderPageTests
{
    static string Filled(ReaderPageStyle s, int margin = 52, int cols = 2) => ReaderPage.Fill(ReaderPage.Template(s), margin, cols, s.MaxWidth);

    [Theory]
    [InlineData(12)]
    [InlineData(20)]
    [InlineData(31)]
    [InlineData(44)]
    public void Size_reaches_the_root_and_body_with_important(int size)
    {
        var css = Filled(new ReaderPageStyle { FontSize = size });
        Assert.Contains($"html,html:root{{font-size:{size}px !important;", css);
        Assert.Contains("body{font-size:1rem !important;}", css);
    }

    [Fact]
    public void Different_sizes_give_different_sheets()
    {
        Assert.NotEqual(Filled(new ReaderPageStyle { FontSize = 20 }), Filled(new ReaderPageStyle { FontSize = 21 }));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 3)]
    [InlineData(false, 1)]
    public void Layout_rules_never_set_a_font_size_and_come_before_the_size(bool paged, int cols)
    {
        var s = new ReaderPageStyle { FontSize = 27, Paged = paged };
        Assert.DoesNotContain("font-size", ReaderPage.LayoutRules(s));
        var css = Filled(s, 40, cols);
        // The only font-size rules are the size rules, and they're last: nothing after them can win.
        var sizes = Regex.Matches(css, @"font-size:([^;}]+)").Select(m => m.Groups[1].Value.Trim()).ToList();
        Assert.Equal(new[] { "27px !important", "1rem !important" }, sizes);
        Assert.EndsWith(ReaderPage.SizeRules(27), css);
        if (paged)
        {
            Assert.Contains($"column-count:{cols} !important", css);
            Assert.Contains("column-gap:80px !important", css);
            Assert.Contains("padding:46px 40px 54px 40px !important", css);
        }
        else Assert.Contains("max-width:840px !important", css);
        Assert.DoesNotContain("{{", css);
    }

    [Fact]
    public void Colours_font_and_line_height_are_in_the_sheet()
    {
        var css = Filled(new ReaderPageStyle { Background = "#F8F1E3", Foreground = "#4F3D2C", Font = "Georgia, serif", LineHeight = 1.8 });
        Assert.Contains("background:#F8F1E3 !important", css);
        Assert.Contains("color:#4F3D2C !important", css);
        Assert.Contains("font-family:Georgia, serif !important", css);
        Assert.Contains("line-height:1.8 !important", css);
        Assert.DoesNotContain("font-family", Filled(new ReaderPageStyle { Font = "" }));
    }

    [Theory]
    [InlineData("12px", 16, true, "0.75rem")]
    [InlineData("12pt", 16, true, "1rem")]
    [InlineData("small", 16, true, "0.8125rem")]
    [InlineData("medium", 16, true, "1rem")]
    [InlineData("1.6rem", 10, true, "1rem")]   // html{font-size:62.5%} books
    [InlineData("calc(10px + 1vw)", 16, true, "calc(0.625rem + 1vw)")]
    [InlineData("18px", 16, false, "1.125rem")]
    public void Fixed_book_sizes_become_rem(string value, double root, bool keywords, string want)
    {
        Assert.Equal(want, ReaderPage.Relative(value, root, keywords));
    }

    [Theory]
    [InlineData("1em")]
    [InlineData("120%")]
    [InlineData("smaller")]
    [InlineData("1.5")]
    [InlineData("normal")]
    [InlineData("")]
    public void Relative_book_sizes_are_left_alone(string value)
    {
        Assert.Null(ReaderPage.Relative(value, 16, value != "normal"));
    }

    [Fact]
    public void Script_has_the_settings_and_reapplies_on_load_and_configure()
    {
        var js = ReaderPage.Script("{\"css\":\"x\"}");
        Assert.Contains("var C = {\"css\":\"x\"};", js);
        Assert.DoesNotContain("__CFG__", js);
        // The tokens the script fills are the ones the template uses.
        foreach (var token in new[] { ReaderPage.MarginToken, ReaderPage.GapToken, ReaderPage.ColumnsToken, ReaderPage.BodyMaxToken })
            Assert.Contains("'" + token + "'", js);
        Assert.Contains("R.configure = function (c)", js);
        Assert.Matches(@"R\.configure = function \(c\) \{\s*var keep[^\n]*\n\s*C = c;\s*apply\(\);", js);
        Assert.Contains("window.addEventListener('load', function () { apply(); reflow(); });", js);
        Assert.Contains("scaleBook(", js);
    }
}
