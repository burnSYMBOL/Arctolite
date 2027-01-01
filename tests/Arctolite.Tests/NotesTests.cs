using System.Text;
using Arctolite.Core.Apps.Notes;

namespace Arctolite.Tests;

public class NotesCodecTests
{
    [Fact]
    public void Utf8WithoutBomIsDetected()
    {
        var d = TextCodec.Decode(Encoding.UTF8.GetBytes("héllo\nworld\n"));
        Assert.Equal("UTF-8", d.EncodingName);
        Assert.False(d.Bom);
        Assert.Equal(LineEnding.Lf, d.Eol);
        Assert.Equal("héllo\nworld\n", d.Text);
    }

    [Fact]
    public void BomsAreDetectedAndStripped()
    {
        var utf8 = new byte[] { 0xEF, 0xBB, 0xBF, (byte)'a', (byte)'\r', (byte)'\n' };
        var d = TextCodec.Decode(utf8);
        Assert.Equal("UTF-8 with BOM", d.EncodingName);
        Assert.Equal("a\r\n", d.Text);
        Assert.Equal(LineEnding.CrLf, d.Eol);

        var utf16 = TextCodec.Encode("hi\n", "UTF-16 LE", LineEnding.Lf);
        Assert.Equal(new byte[] { 0xFF, 0xFE, (byte)'h', 0, (byte)'i', 0, (byte)'\n', 0 }, utf16);
        Assert.Equal("hi\n", TextCodec.Decode(utf16).Text);
        Assert.Equal("UTF-16 BE", TextCodec.Decode(TextCodec.Encode("x", "UTF-16 BE", LineEnding.Lf)).EncodingName);
    }

    [Fact]
    public void InvalidUtf8FallsBackToWestern()
    {
        var d = TextCodec.Decode(new byte[] { (byte)'c', (byte)'a', (byte)'f', 0xE9 });
        Assert.Equal("Western (Windows 1252)", d.EncodingName);
        Assert.Equal("café", d.Text);
        Assert.Equal(new byte[] { (byte)'c', (byte)'a', (byte)'f', 0xE9 }, TextCodec.Encode("café", d.EncodingName, d.Eol));
    }

    [Theory]
    [InlineData("a\r\nb\r\nc", LineEnding.CrLf, false)]
    [InlineData("a\nb\nc\r\n", LineEnding.Lf, true)]
    [InlineData("a\rb", LineEnding.Cr, false)]
    [InlineData("single line", LineEnding.CrLf, false)]
    public void LineEndingsAreDetected(string text, LineEnding eol, bool mixed)
    {
        var (e, m) = TextCodec.DetectEol(text);
        Assert.Equal(eol, e);
        Assert.Equal(mixed, m);
    }

    [Fact]
    public void EncodeNormalizesLineEndings()
    {
        Assert.Equal("a\r\nb\r\nc", Encoding.UTF8.GetString(TextCodec.Encode("a\nb\rc", "UTF-8", LineEnding.CrLf)));
        Assert.Equal("a\nb\n", Encoding.UTF8.GetString(TextCodec.Encode("a\r\nb\r\n", "UTF-8", LineEnding.Lf)));
    }

    [Fact]
    public void BinaryFilesAreRecognised()
    {
        Assert.True(TextCodec.LooksBinary(new byte[] { 0x4D, 0x5A, 0, 0, 3 }));
        Assert.False(TextCodec.LooksBinary(Encoding.UTF8.GetBytes("plain text")));
        Assert.False(TextCodec.LooksBinary(TextCodec.Encode("x", "UTF-16 LE", LineEnding.Lf)));
    }
}

public class NotesFuzzyTests
{
    [Fact]
    public void SubsequenceMatchesAndOrderMatters()
    {
        Assert.NotNull(FuzzyMatcher.Score("mwin", @"src\MainWindow.cs", out _));
        Assert.Null(FuzzyMatcher.Score("niwm", @"src\MainWindow.cs", out _));
        Assert.Equal(0, FuzzyMatcher.Score("", "anything", out _));
    }

    [Fact]
    public void FileNameAndWordStartsRankFirst()
    {
        var files = new[] { @"docs\readme.md", @"src\deep\other\mainwindow_old.txt", @"src\MainWindow.cs", @"src\Models\Window.cs" };
        var r = FuzzyMatcher.Filter(files, "mainwin", f => f);
        Assert.Equal(@"src\MainWindow.cs", r[0].item);
        Assert.DoesNotContain(r, x => x.item == @"docs\readme.md");
    }

    [Fact]
    public void PositionsPointAtMatchedCharacters()
    {
        FuzzyMatcher.Score("gt", "Goto Line", out var p);
        Assert.Equal(new[] { 0, 2 }, p);
    }
}

public class NotesLineToolsTests
{
    [Fact]
    public void CommentToggleAddsAtSmallestIndentAndRemoves()
    {
        var lines = new[] { "    a();", "", "  b();" };
        var on = LineTools.ToggleLineComment(lines, "//");
        Assert.Equal(new[] { "  //   a();", "", "  // b();" }, on);
        var off = LineTools.ToggleLineComment(on, "//");
        Assert.Equal(lines, off);
    }

    [Fact]
    public void MixedLinesGetCommented()
    {
        var on = LineTools.ToggleLineComment(new[] { "# x", "y" }, "#");
        Assert.Equal(new[] { "# # x", "# y" }, on);
    }

    [Fact]
    public void BlockCommentToggles()
    {
        Assert.Equal("<!-- hi -->", LineTools.ToggleBlockComment("hi", "<!--", "-->"));
        Assert.Equal("hi", LineTools.ToggleBlockComment("<!-- hi -->", "<!--", "-->"));
    }

    [Theory]
    [InlineData("12", 12, 1)]
    [InlineData("12:5", 12, 5)]
    [InlineData(":7", 7, 1)]
    public void GotoLineParses(string text, int line, int col) => Assert.Equal((line, col), LineTools.ParseLineColumn(text));

    [Fact]
    public void GotoLineRejectsJunk() => Assert.Null(LineTools.ParseLineColumn("abc"));

    [Fact]
    public void IndentCountsTabs() => Assert.Equal(6, LineTools.IndentColumns("\t  x", 4));
}
