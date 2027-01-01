using Arctolite.Core.Files;

namespace Arctolite.Tests;

public class SmartFolderTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("arct-smart").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }
    static readonly DateTime Now = new(2026, 12, 3, 15, 0, 0); // a Thursday
    static readonly string[] Names = { "Red", "Orange", "Yellow", "Green", "Work", "Purple", "Gray" };

    [Fact]
    public void Defaults_are_the_three_examples()
    {
        var d = SmartFolders.Defaults();
        Assert.Equal(new[] { "PDFs from this week", "Large videos", "Tagged Work" }, d.Select(f => f.Name));
        Assert.Equal(1 << 4, d[2].TagMask(Names));
        Assert.Equal(0, d[2].TagMask(new[] { "Red", "Blue" }));
    }

    [Fact]
    public void Date_windows()
    {
        Assert.Equal(new DateTime(2026, 11, 30), SmartFolders.Since(SmartDate.ThisWeek, Now));            // Monday
        Assert.Equal(new DateTime(2026, 11, 29), SmartFolders.Since(SmartDate.ThisWeek, Now, DayOfWeek.Sunday));
        Assert.Equal(new DateTime(2026, 12, 1), SmartFolders.Since(SmartDate.ThisMonth, Now));
        Assert.Equal(new DateTime(2026, 12, 3), SmartFolders.Since(SmartDate.Today, Now));
        Assert.Null(SmartFolders.Since(SmartDate.Any, Now));
    }

    [Fact]
    public void Rules_combine()
    {
        var pdfWeek = SmartFolders.Defaults()[0];
        Assert.True(SmartFolders.Matches(pdfWeek, new SmartCandidate(@"C:\a\Report.PDF", false, 10, Now.AddDays(-2), 0), Now, 0));
        Assert.False(SmartFolders.Matches(pdfWeek, new SmartCandidate(@"C:\a\Report.pdf", false, 10, Now.AddDays(-5), 0), Now, 0)); // last week
        Assert.False(SmartFolders.Matches(pdfWeek, new SmartCandidate(@"C:\a\Report.docx", false, 10, Now, 0), Now, 0));
        var videos = SmartFolders.Defaults()[1];
        Assert.True(SmartFolders.Matches(videos, new SmartCandidate("big.mkv", false, 600L << 20, Now, 0), Now, 0));
        Assert.False(SmartFolders.Matches(videos, new SmartCandidate("small.mkv", false, 10L << 20, Now, 0), Now, 0));
        Assert.False(SmartFolders.Matches(videos, new SmartCandidate("big.iso", false, 600L << 20, Now, 0), Now, 0));
        Assert.False(SmartFolders.Matches(videos, new SmartCandidate("Movies", true, 0, Now, 0), Now, 0));
        var work = SmartFolders.Defaults()[2];
        Assert.True(SmartFolders.Matches(work, new SmartCandidate("x.txt", false, 1, Now, 1 << 4), Now, 1 << 4));
        Assert.False(SmartFolders.Matches(work, new SmartCandidate("x.txt", false, 1, Now, 1), Now, 1 << 4));
        var named = new SmartFolder { NameContains = "invoice" };
        Assert.True(SmartFolders.Matches(named, new SmartCandidate(@"D:\Invoice-12.pdf", false, 1, Now, 0), Now, 0));
    }

    [Fact]
    public void Search_walks_folders_and_uses_tags()
    {
        var sub = Directory.CreateDirectory(Path.Combine(_dir, "sub")).FullName;
        var a = Path.Combine(_dir, "a.pdf"); File.WriteAllText(a, "x");
        var b = Path.Combine(sub, "b.pdf"); File.WriteAllText(b, "x");
        var old = Path.Combine(sub, "old.pdf"); File.WriteAllText(old, "x"); File.SetLastWriteTime(old, DateTime.Now.AddYears(-2));
        var c = Path.Combine(sub, "c.txt"); File.WriteAllText(c, "x");
        var pdfWeek = SmartFolders.Defaults()[0];
        var hits = SmartFolders.Search(pdfWeek, new[] { _dir, sub }, new Dictionary<string, int>(), Names, DateTime.Now, default);
        Assert.Equal(new[] { a, b }.OrderBy(x => x), hits.Select(h => h.Path).OrderBy(x => x)); // sub isn't walked twice
        var tagged = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [c] = 1 << 4, [old] = 1, [Path.Combine(_dir, "gone.txt")] = 1 << 4 };
        var work = SmartFolders.Search(SmartFolders.Defaults()[2], new[] { _dir }, tagged, Names, DateTime.Now, default);
        Assert.Equal(new[] { c }, work.Select(h => h.Path));
        // Limited to some folders: a tagged file elsewhere isn't included.
        var onlyA = new SmartFolder { TagName = "Work", Folders = new() { Path.Combine(_dir, "nope") } };
        Assert.Empty(SmartFolders.Search(onlyA, Array.Empty<string>(), tagged, Names, DateTime.Now, default));
        Assert.Equal(2, SmartFolders.Search(new SmartFolder { Extensions = new() { ".pdf" } }, new[] { _dir }, tagged, Names, DateTime.Now, default, max: 2).Count);
    }

    [Fact]
    public void Description_reads_well()
    {
        Assert.Equal("PDF · this week", SmartFolders.Describe(SmartFolders.Defaults()[0]));
        Assert.Equal("video · over 500 MB", SmartFolders.Describe(SmartFolders.Defaults()[1]));
        Assert.Equal("tagged Work", SmartFolders.Describe(SmartFolders.Defaults()[2]));
    }

    [Fact]
    public void Settings_round_trip()
    {
        var s = new Arctolite.Core.Settings.FilesSettings { SmartFolders = SmartFolders.Defaults() };
        var json = System.Text.Json.JsonSerializer.Serialize(s);
        var back = System.Text.Json.JsonSerializer.Deserialize<Arctolite.Core.Settings.FilesSettings>(json)!;
        Assert.Equal(3, back.SmartFolders!.Count);
        Assert.Equal(FileKind.Video, back.SmartFolders[1].Kinds[0]);
        Assert.False(new Arctolite.Core.Settings.FilesSettings().TagsInStreams);
    }
}
