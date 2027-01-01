using Arctolite.Core.Files;

namespace Arctolite.Tests;

public class PickerFiltersTests
{
    [Fact]
    public void Parses_labels_and_patterns()
    {
        var f = PickerFilters.Parse("Books (*.epub;*.pdf)|*.epub;*.pdf|All files|*.*");
        Assert.Equal(2, f.Count);
        Assert.Equal("Books", f[0].ShortLabel);
        Assert.Equal(new[] { "*.epub", "*.pdf" }, f[0].Patterns);
        Assert.Equal(".epub", f[0].FirstExtension);
        Assert.True(f[1].IsAll);
        Assert.Null(f[1].FirstExtension);
        Assert.Empty(PickerFilters.Parse(null));
        Assert.Empty(PickerFilters.Parse("  "));
    }

    [Theory]
    [InlineData("a.EPUB", "*.epub", true)]
    [InlineData("a.epub.part", "*.epub", false)]
    [InlineData("script.user.js", "*.user.js", true)]
    [InlineData("script.js", "*.user.js", false)]
    [InlineData("anything", "*.*", true)]
    [InlineData("page01.png", "page??.png", true)]
    [InlineData("page1.png", "page??.png", false)]
    public void Matches_wildcards_ignoring_case(string name, string pattern, bool expected) =>
        Assert.Equal(expected, PickerFilters.Matches(name, pattern));

    [Fact]
    public void Ensures_the_chosen_types_extension()
    {
        var md = PickerFilters.Parse("Markdown (*.md)|*.md|Text (*.txt)|*.txt");
        Assert.Equal("Notes.md", PickerFilters.EnsureExtension("Notes", md[0], null));
        Assert.Equal("Notes.md", PickerFilters.EnsureExtension("Notes.md", md[0], null));
        Assert.Equal("Notes.txt", PickerFilters.EnsureExtension("Notes", md[1], ".md"));
        Assert.Equal("v1.2.md", PickerFilters.EnsureExtension("v1.2", md[0], null));
        var all = PickerFilters.Parse("All files|*.*")[0];
        Assert.Equal("a.csv", PickerFilters.EnsureExtension("a.csv", all, ".md"));
        Assert.Equal("a.md", PickerFilters.EnsureExtension("a", all, "md"));
        Assert.Equal("a", PickerFilters.EnsureExtension("a", null, null));
    }

    [Theory]
    [InlineData("  My: file?  ", "My- file-")]
    [InlineData("CON", "_CON")]
    [InlineData("con.txt", "_con.txt")]
    [InlineData("ok name.md", "ok name.md")]
    [InlineData("trailing...", "trailing")]
    public void Cleans_typed_names(string typed, string expected) => Assert.Equal(expected, PickerFilters.CleanFileName(typed));
}
