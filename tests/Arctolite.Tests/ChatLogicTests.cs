using Arctolite.UI.Apps.AI;

namespace Arctolite.Tests;

/// <summary>Arctolite AI's chat screen logic: picture sizing, "/" commands, answer versions, maths, citations, page links.</summary>
public class ChatLogicTests
{
    [Theory]
    [InlineData(4000, 3000, 1280, 960, true)]
    [InlineData(3000, 4000, 960, 1280, true)]
    [InlineData(1280, 720, 1280, 720, false)]
    [InlineData(800, 600, 800, 600, false)]
    [InlineData(5000, 10, 1280, 3, true)]
    [InlineData(10, 20000, 1, 1280, true)]
    [InlineData(2560, 2560, 1280, 1280, true)]
    public void ImageFit_LongestSideAtMost1280(int w, int h, int ew, int eh, bool scaled)
    {
        var r = ImageFit.Size(w, h);
        Assert.Equal((ew, eh, scaled), r);
        Assert.True(Math.Max(r.Width, r.Height) <= ImageFit.MaxSide);
    }

    [Fact]
    public void ImageFit_BadSizesStayPut()
    {
        Assert.Equal((0, 0, false), ImageFit.Size(0, 0));
        Assert.Equal((0, 5, false), ImageFit.Size(-3, 5));
    }

    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(3, 180, false)]
    [InlineData(6, 90, false)]
    [InlineData(8, 270, false)]
    [InlineData(2, 0, true)]
    [InlineData(99, 0, false)]
    public void ImageFit_ExifOrientation(int exif, int deg, bool mirror) => Assert.Equal((deg, mirror), ImageFit.Orientation(exif));

    [Theory]
    [InlineData("/", "")]
    [InlineData("/wea", "wea")]
    [InlineData("/weather Paris", null)]
    [InlineData("hello /x", null)]
    [InlineData("/etc/hosts", null)]
    [InlineData("", null)]
    public void Slash_Query(string text, string? expected) => Assert.Equal(expected, SlashCommands.Query(text));

    sealed record T(string Key, string Name);

    [Fact]
    public void Slash_FilterRanksKeyPrefixFirst()
    {
        var tools = new[] { new T("convert", "Unit converter"), new T("weather", "Weather"), new T("calc", "Calculator"), new T("wiki", "Wikipedia"), new T("currency", "Currency converter") };
        var r = SlashCommands.Filter(tools, t => t.Key, t => t.Name, "w");
        Assert.Equal(new[] { "weather", "wiki" }, r.Select(t => t.Key));
        var conv = SlashCommands.Filter(tools, t => t.Key, t => t.Name, "conv");
        Assert.Equal("convert", conv[0].Key);
        Assert.Contains(conv, t => t.Key == "currency"); // a word of its name
        Assert.Equal(5, SlashCommands.Filter(tools, t => t.Key, t => t.Name, "").Count);
        Assert.Equal(2, SlashCommands.Filter(tools, t => t.Key, t => t.Name, "", max: 2).Count);
        Assert.Empty(SlashCommands.Filter(tools, t => t.Key, t => t.Name, "zzz"));
    }

    [Fact]
    public void Slash_ParseOnlyKnownKeys()
    {
        bool Known(string k) => k is "weather" or "uuid";
        Assert.Equal(("weather", "Paris tomorrow"), SlashCommands.Parse("/weather  Paris tomorrow ", Known));
        Assert.Equal(("uuid", ""), SlashCommands.Parse("/uuid", Known));
        Assert.Equal((null, "/etc/hosts is what?"), SlashCommands.Parse("/etc/hosts is what?", Known));
        Assert.Equal((null, "/nope x"), SlashCommands.Parse("/nope x", Known));
        Assert.Equal((null, "plain"), SlashCommands.Parse("plain", Known));
    }

    [Fact]
    public void Versions_AddMoveAndReplace()
    {
        var v = new AnswerVersions<string>("first");
        Assert.Equal("1/1", v.Label);
        Assert.False(v.CanPrev);
        Assert.False(v.CanNext);
        Assert.Equal(1, v.Add("second"));
        Assert.Equal("2/2", v.Label);
        Assert.Equal("second", v.Current);
        Assert.True(v.Move(-1));
        Assert.Equal("first", v.Current);
        Assert.False(v.Move(-1));
        Assert.True(v.CanNext);
        v.ReplaceCurrent("first, edited");
        Assert.True(v.Move(1));
        Assert.Equal("second", v.Current);
        Assert.False(v.Move(1));
        Assert.Equal("first, edited", v[0]);
        Assert.True(v.Select(0));
        Assert.False(v.Select(0));
        Assert.False(v.Select(5));
        Assert.Equal(2, v.Count);
    }

    [Theory]
    [InlineData(@"x^2 + y^2 = z^2", "x² + y² = z²")]
    [InlineData(@"\frac{a}{b}", "a/b")]
    [InlineData(@"\frac{a+1}{2}", "(a+1)/2")]
    [InlineData(@"\sqrt{x+1}", "√(x+1)")]
    [InlineData(@"\alpha \le \beta", "α ≤ β")]
    [InlineData(@"H_2O", "H₂O")]
    [InlineData(@"e^{i\pi} + 1 = 0", "e^(iπ) + 1 = 0")]
    [InlineData(@"\sum_{i=1}^{n} i", "∑ᵢ₌₁ⁿ i")]
    [InlineData(@"\text{area} = \pi r^2", "area = π r²")]
    [InlineData(@"\mathbb{R}", "ℝ")]
    [InlineData(@"10 \times 3", "10 × 3")]
    public void Math_ToUnicode(string latex, string expected) => Assert.Equal(expected, MathText.ToUnicode(latex));

    [Theory]
    [InlineData("the $x^2$ term", 4, true, "x^2")]
    [InlineData(@"so \(a+b\) holds", 3, true, "a+b")]
    [InlineData("it costs $5 and $10", 9, false, "")]
    [InlineData("between $5-$10 each", 8, false, "")]
    [InlineData("a $ b $ c", 2, false, "")]
    [InlineData("inline $$E=mc^2$$ here", 7, true, "E=mc^2")]
    public void Math_InlineLeavesMoneyAlone(string s, int at, bool ok, string latex)
    {
        Assert.Equal(ok, MathText.TryInline(s, at, out var len, out var got));
        if (ok) { Assert.Equal(latex, got); Assert.True(len > latex.Length); }
    }

    [Fact]
    public void Math_BlockStart()
    {
        Assert.True(MathText.IsBlockStart("$$", out var same, out var close));
        Assert.Null(same);
        Assert.Equal("$$", close);
        Assert.True(MathText.IsBlockStart(@"  \[ x = 1 \]", out same, out close));
        Assert.Equal(" x = 1 ", same);
        Assert.Equal(@"\]", close);
        Assert.False(MathText.IsBlockStart("$$x$$ is a formula", out _, out _));
        Assert.False(MathText.IsBlockStart("cost $5", out _, out _));
    }

    [Theory]
    [InlineData("Blue [1]. Red [7].", 3, "Blue [1]. Red.")]
    [InlineData("Both [2, 9].", 3, "Both [2].")]
    [InlineData("None [1].", 0, "None [1].")]
    [InlineData("See [link](https://x.y) and [4](https://z).", 2, "See [link](https://x.y) and [4](https://z).")]
    [InlineData("Code `a[5]` stays [1]", 2, "Code `a[5]` stays [1]")]
    [InlineData("```\nx = a[9]\n```\nText [9]", 2, "```\nx = a[9]\n```\nText")]
    public void Citations_DropUnknownNumbers(string md, int sources, string expected) => Assert.Equal(expected, CitationTidy.DropUnknown(md, sources));

    [Fact]
    public void PageLink_ParsesFileUrlsWithPages()
    {
        var p = PageLink.Parse("file:///C:/Docs/My%20Book.pdf#page=12");
        Assert.NotNull(p);
        Assert.Equal(12, p!.Value.Page);
        Assert.EndsWith("My Book.pdf", p.Value.Path);
        Assert.Null(PageLink.Parse("https://example.com/a.pdf#page=2"));
        Assert.Equal((@"C:\a.pdf", 3), PageLink.Parse(@"C:\a.pdf#page=3"));
        Assert.Equal((@"C:\a.pdf", (int?)null), PageLink.Parse(@"C:\a.pdf"));
        Assert.Null(PageLink.Parse(""));
    }

    [Fact]
    public void PageLink_ReaderArgumentRoundTrips()
    {
        var arg = PageLink.ReaderArgument(@"C:\Docs\a.pdf", 4);
        Assert.Equal(@"C:\Docs\a.pdf#page=4", arg);
        Assert.Equal((@"C:\Docs\a.pdf", 4), PageLink.SplitReaderArgument(arg, _ => false));
        // A file whose name really ends like that stays whole.
        Assert.Equal((arg, (int?)null), PageLink.SplitReaderArgument(arg, p => p == arg));
        Assert.Equal((@"C:\b.epub", (int?)null), PageLink.SplitReaderArgument(@"C:\b.epub", _ => false));
    }

    [Theory]
    [InlineData("https://example.com/page", "https://example.com/page")]
    [InlineData("  https://example.com/a?b=1  ", "https://example.com/a?b=1")]
    [InlineData("see https://example.com", null)]
    [InlineData("https://localhost", null)]
    [InlineData("ftp://example.com", null)]
    [InlineData("", null)]
    public void LoneUrl(string text, string? expected) => Assert.Equal(expected, ChatRules.LoneUrl(text));

    [Fact]
    public void Rules_ContinueBranchPresetDuration()
    {
        Assert.True(ChatRules.CanContinue(true, 10, 768, true));
        Assert.True(ChatRules.CanContinue(false, 767, 768, true));
        Assert.False(ChatRules.CanContinue(false, 300, 768, true));
        Assert.False(ChatRules.CanContinue(true, 10, 768, false));
        Assert.Equal("Trip (branch)", ChatRules.BranchTitle("Trip", "q"));
        Assert.Equal("Trip (branch)", ChatRules.BranchTitle("Trip (branch)", "q"));
        Assert.Equal("Why is the sky blue? (branch)", ChatRules.BranchTitle("", "Why is the sky blue?"));
        Assert.Equal("typed", ChatRules.PresetSubject(" typed ", "answer"));
        Assert.Equal("answer", ChatRules.PresetSubject("  ", "answer"));
        Assert.Null(ChatRules.PresetSubject("", null));
        Assert.Equal("12 s", ChatRules.Duration(12.2));
        Assert.Equal("1 min 5 s", ChatRules.Duration(65));
        Assert.Equal("2 min", ChatRules.Duration(120));
    }

    [Fact]
    public void Rules_KeyboardInset()
    {
        // 150 % scaling: a docked keyboard whose top is 300 px above the window's bottom covers 200 DIPs.
        Assert.Equal(200, ChatRules.KeyboardInset(1080, 780, 1080, 1.5));
        Assert.Equal(0, ChatRules.KeyboardInset(700, 780, 1080, 1.5)); // the window ends above it
        // The pane's rectangle in DIPs (bottom 720 × 1.5 = 1080) is recognised and scaled to pixels.
        Assert.Equal((780.0, 1080.0), ChatRules.KeyboardRectPx(520, 720, 1080, 1.5));
        Assert.Equal((780.0, 1080.0), ChatRules.KeyboardRectPx(780, 1080, 1080, 1.5));
    }
}
