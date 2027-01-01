using Arctolite.Core.Apps.Calculator;
using Arctolite.Core.Apps.Notes;

namespace Arctolite.Tests;

public class CalcKeypadLayoutTests
{
    [Fact]
    public void MaximizedLandscapeIsScientificAndWide()
    {
        var d = CalcKeypadLayout.Decide(1900, 980, converter: false, forcedScientific: null, showHistory: false);
        Assert.True(d.Scientific);
        Assert.True(double.IsPositiveInfinity(d.MaxWidth));
    }

    [Fact]
    public void ConverterUsesTheBasicKeypadAndTheWholeWidth()
    {
        var d = CalcKeypadLayout.Decide(1900, 980, converter: true, forcedScientific: null, showHistory: false);
        Assert.False(d.Scientific);
        Assert.True(double.IsPositiveInfinity(d.MaxWidth));
    }

    [Fact]
    public void BackFromConverterTheSameSizeIsScientificAgain()
    {
        // The layout depends only on the size and mode — nothing left over from the converter.
        var before = CalcKeypadLayout.Decide(1900, 980, false, null, false);
        _ = CalcKeypadLayout.Decide(1900, 980, true, null, false);
        var after = CalcKeypadLayout.Decide(1900, 980, false, null, false);
        Assert.Equal(before, after);
    }

    [Fact]
    public void PortraitWindowIsBasic()
    {
        var d = CalcKeypadLayout.Decide(460, 720, false, null, false);
        Assert.False(d.Scientific);
        Assert.Equal(720 * 0.72, d.MaxWidth, 3);
    }

    [Fact]
    public void DockedHistoryTakesItsWidthFirst()
    {
        // 1000 wide, 800 tall: scientific without history (1000 > 920), basic once the docked tape takes 320.
        Assert.True(CalcKeypadLayout.Decide(1000, 800, false, null, showHistory: false).Scientific);
        var d = CalcKeypadLayout.Decide(1000, 800, false, null, showHistory: true);
        Assert.True(d.HistoryDocked);
        Assert.False(d.Scientific);
        Assert.False(CalcKeypadLayout.Decide(700, 500, false, null, showHistory: true).HistoryDocked);
    }

    [Fact]
    public void ChosenKeypadWinsExceptInTheConverter()
    {
        Assert.True(CalcKeypadLayout.Decide(400, 800, false, true, false).Scientific);
        Assert.False(CalcKeypadLayout.Decide(1900, 980, false, false, false).Scientific);
        Assert.False(CalcKeypadLayout.Decide(1900, 980, true, true, false).Scientific);
    }
}

public class SpellingRulesTests
{
    static bool Flag(string line, string word) => SpellingRules.ShouldFlag(line, line.IndexOf(word, StringComparison.Ordinal), word.Length);

    [Theory]
    [InlineData("This is teh word", "teh")]
    [InlineData("Recieve the parcel.", "Recieve")]
    [InlineData("a mispelled, word", "mispelled")]
    [InlineData("end of sentance.", "sentance")]
    public void ProseTyposAreFlagged(string line, string word) => Assert.True(Flag(line, word));

    [Theory]
    [InlineData("var myVariable = 1;", "myVariable")]
    [InlineData("call snake_case now", "snake_case")]
    [InlineData("const MAX_LEN = 4", "MAX")]
    [InlineData("an HTTPS link", "HTTPS")]
    [InlineData("value abc123 here", "abc123")]
    [InlineData("open config.json", "json")]
    [InlineData("obj.memberz()", "memberz")]
    [InlineData("see C:\\Users\\foo", "Users")]
    [InlineData("mail bob@example", "bob")]
    [InlineData("x y", "x")]
    public void CodeAndShortWordsAreLeftAlone(string line, string word) => Assert.False(Flag(line, word));

    [Fact]
    public void OutOfRangeIsSafe()
    {
        Assert.False(SpellingRules.ShouldFlag("abc", 2, 5));
        Assert.False(SpellingRules.ShouldFlag("abc", -1, 2));
    }
}

public class CalcConverterLayoutTests
{
    // "Temperature" in Inter/SF semibold is about 5.9 em wide; 6.2 leaves headroom for other fonts.
    const double TemperatureEm = 6.2;
    const int Categories = 11;

    [Theory]
    [InlineData(1280, 800)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1600)]
    public void LandscapeUsesTheWholeWindow(double w, double h)
    {
        var d = CalcConverterLayout.Decide(w, h, Categories, TemperatureEm, 15);
        Assert.True(d.Landscape);
        Assert.True(d.PanelsSideBySide);
        // Converter area + keypad + margins = the full width: no narrow fixed column.
        double used = d.ConverterWidth + d.KeypadWidth + CalcConverterLayout.SideMargin + CalcConverterLayout.KeypadGap + 14;
        Assert.Equal(w, used, 3);
        Assert.True(d.ConverterWidth > w * 0.5);
        Assert.True(d.KeypadWidth <= w * CalcConverterLayout.KeypadMaxShare + 0.01);
        Assert.False(d.ChipWraps);
        Assert.True(CalcConverterLayout.LabelFits(d, TemperatureEm));
        Assert.Equal(d.ConverterWidth, d.ChipWidth * d.CategoryColumns + CalcConverterLayout.ChipGap * (d.CategoryColumns - 1), 3);
        Assert.True(d.CategoryColumns * d.CategoryRows >= Categories);
        Assert.True(d.CategoryRows <= 3);
        Assert.False(d.CategoriesAsMenu);
    }

    [Theory]
    [InlineData(460, 780)]
    [InlineData(800, 1280)]
    [InlineData(1080, 1920)]
    public void PortraitStacksAndStillFitsTheLabels(double w, double h)
    {
        var d = CalcConverterLayout.Decide(w, h, Categories, TemperatureEm, 15);
        Assert.False(d.Landscape);
        Assert.True(CalcConverterLayout.LabelFits(d, TemperatureEm));
        Assert.Equal(w - 2 * CalcConverterLayout.SideMargin, d.ConverterWidth, 3);
        Assert.True(d.CategoryColumns * d.CategoryRows >= Categories);
        // Balanced rows: the last row is never nearly empty.
        Assert.True(d.CategoryColumns * d.CategoryRows - Categories < d.CategoryColumns);
    }

    [Fact]
    public void SmallPortraitUsesACategoryButtonBigPortraitTheGrid()
    {
        Assert.True(CalcConverterLayout.Decide(460, 720, Categories, TemperatureEm, 15).CategoriesAsMenu);
        var tall = CalcConverterLayout.Decide(1080, 1860, Categories, TemperatureEm, 15);
        Assert.False(tall.CategoriesAsMenu);
        Assert.True(CalcConverterLayout.LabelFits(tall, TemperatureEm));
    }

    [Fact]
    public void BigTextShrinksBeforeItWraps()
    {
        // 340 px window with 3× text: the label can't fit at full size even alone, so it shrinks (still one line).
        var d = CalcConverterLayout.Decide(340, 700, Categories, TemperatureEm, 45);
        Assert.Equal(1, d.CategoryColumns);
        Assert.True(d.ChipFontSize < 45);
        Assert.False(d.ChipWraps);
        Assert.True(CalcConverterLayout.LabelFits(d, TemperatureEm));
        var huge = CalcConverterLayout.Decide(340, 700, Categories, TemperatureEm, 60);
        Assert.True(huge.ChipWraps);
        Assert.True(huge.ChipHeight >= huge.ChipFontSize * 2.6);
    }

    [Fact]
    public void DockedHistoryNarrowsButStaysLandscape()
    {
        var d = CalcConverterLayout.Decide(1920 - CalcKeypadLayout.HistoryWidth, 1080, Categories, TemperatureEm, 15);
        Assert.True(d.Landscape);
        Assert.True(CalcConverterLayout.LabelFits(d, TemperatureEm));
    }
}
