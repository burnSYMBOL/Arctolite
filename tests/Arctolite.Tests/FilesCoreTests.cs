using Arctolite.Core.Files;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class BatchRenameTests
{
    static RenameOptions O(Action<RenameOptions> set) { var o = new RenameOptions(); set(o); return o; }

    [Fact]
    public void Find_and_replace_keeps_the_extension()
    {
        var o = O(x => { x.Mode = RenameMode.Replace; x.Find = "jpg"; x.ReplaceWith = "photo"; });
        Assert.Equal("photo 1.jpg", BatchRename.NewName("jpg 1.jpg", false, 0, o));
        o.KeepExtension = false;
        Assert.Equal("photo 1.photo", BatchRename.NewName("jpg 1.jpg", false, 0, o));
    }

    [Fact]
    public void Regex_replace_uses_groups()
    {
        var o = O(x => { x.Mode = RenameMode.Replace; x.UseRegex = true; x.Find = @"IMG_(\d+)"; x.ReplaceWith = "Trip $1"; });
        Assert.Equal("Trip 0042.png", BatchRename.NewName("IMG_0042.png", false, 0, o));
    }

    [Fact]
    public void Numbering_pads_and_steps()
    {
        var o = O(x => { x.Mode = RenameMode.Number; x.NumberBase = "Holiday"; x.NumberStart = 5; x.NumberStep = 5; x.NumberPadding = 3; });
        Assert.Equal("Holiday 005.jpg", BatchRename.NewName("a.jpg", false, 0, o));
        Assert.Equal("Holiday 015.jpg", BatchRename.NewName("b.jpg", false, 2, o));
        Assert.Equal("Holiday 010", BatchRename.NewName("folder.v2", true, 1, o)); // folders have no extension
    }

    [Fact]
    public void Case_and_prefix()
    {
        Assert.Equal("Hello World.TXT", BatchRename.NewName("hELLO wORLD.TXT", false, 0, O(x => { x.Mode = RenameMode.Case; x.Case = RenameCase.Title; })));
        Assert.Equal("new-a-old.txt", BatchRename.NewName("a.txt", false, 0, O(x => { x.Mode = RenameMode.AddText; x.Prefix = "new-"; x.Suffix = "-old"; })));
    }

    [Fact]
    public void Plan_flags_clashes_and_bad_names()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arct-plan-" + Guid.NewGuid().ToString("N"));
        var items = new List<(string, bool)> { (Path.Combine(dir, "a.txt"), false), (Path.Combine(dir, "b.txt"), false) };
        var same = BatchRename.Plan(items, O(x => { x.Mode = RenameMode.Number; x.NumberBase = "x"; x.NumberStep = 0; }), _ => false);
        Assert.All(same, p => Assert.NotNull(p.Error));
        var bad = BatchRename.Plan(items, O(x => { x.Mode = RenameMode.AddText; x.Prefix = "a:"; }), _ => false);
        Assert.All(bad, p => Assert.NotNull(p.Error));
        var taken = BatchRename.Plan(items, O(x => { x.Mode = RenameMode.AddText; x.Suffix = "2"; }), p => p.EndsWith("a2.txt"));
        Assert.NotNull(taken[0].Error);
        Assert.Null(taken[1].Error);
    }

    [Fact]
    public void Apply_swaps_names_and_undo_puts_them_back()
    {
        var dir = Directory.CreateTempSubdirectory("arct-rename").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.txt"), "A");
            File.WriteAllText(Path.Combine(dir, "b.txt"), "B");
            // a → b and b → a at once (replace each name with the other).
            var items = new List<(string, bool)> { (Path.Combine(dir, "a.txt"), false), (Path.Combine(dir, "b.txt"), false) };
            var plans = new List<RenamePlan> { new(items[0].Item1, "b.txt", null), new(items[1].Item1, "a.txt", null) };
            var done = BatchRename.Apply(plans);
            Assert.Equal(2, done.Count);
            Assert.Equal("B", File.ReadAllText(Path.Combine(dir, "a.txt")));
            Assert.Equal("A", File.ReadAllText(Path.Combine(dir, "b.txt")));
            BatchRename.Undo(done);
            Assert.Equal("A", File.ReadAllText(Path.Combine(dir, "a.txt")));
            Assert.Equal(2, Directory.GetFiles(dir).Length);
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class TreemapTests
{
    [Fact]
    public void Rectangles_fill_the_area_without_overlap()
    {
        var sizes = new double[] { 600, 300, 200, 100, 50, 30, 12, 6, 1, 0 };
        var b = new TreeRect(10, 20, 400, 250);
        var r = Treemap.Squarify(sizes, b);
        Assert.Equal(sizes.Length, r.Length);
        Assert.Equal(0, r[^1].Area);
        Assert.Equal(b.Area, r.Sum(x => x.Area), 3);
        double total = sizes.Sum();
        for (int i = 0; i < r.Length - 1; i++)
        {
            Assert.Equal(sizes[i] / total * b.Area, r[i].Area, 1);
            Assert.True(r[i].X >= b.X - 1e-6 && r[i].Y >= b.Y - 1e-6 && r[i].X + r[i].W <= b.X + b.W + 1e-6 && r[i].Y + r[i].H <= b.Y + b.H + 1e-6);
            for (int j = i + 1; j < r.Length - 1; j++)
            {
                double ox = Math.Min(r[i].X + r[i].W, r[j].X + r[j].W) - Math.Max(r[i].X, r[j].X);
                double oy = Math.Min(r[i].Y + r[i].H, r[j].Y + r[j].H) - Math.Max(r[i].Y, r[j].Y);
                Assert.False(ox > 1e-6 && oy > 1e-6, $"{i} overlaps {j}");
            }
        }
    }

    [Fact]
    public void Empty_input_gives_empty_rects() => Assert.Empty(Treemap.Squarify(Array.Empty<double>(), new TreeRect(0, 0, 10, 10)));
}

public class TagMapTests
{
    [Fact]
    public void Rename_carries_tags_of_contents()
    {
        var m = new TagMap();
        m.Set(@"C:\A\Photos", 1);
        m.Set(@"C:\A\Photos\x.jpg", 1 << 4);
        m.Set(@"C:\A\PhotosOld\y.jpg", 2);
        Assert.True(m.Remap(@"C:\A\Photos", @"C:\B\Pics"));
        Assert.Equal(1, m.Get(@"c:\b\pics"));
        Assert.Equal(16, m.Get(@"C:\B\Pics\x.jpg"));
        Assert.Equal(2, m.Get(@"C:\A\PhotosOld\y.jpg")); // a different folder that only starts the same
        Assert.Equal(0, m.Get(@"C:\A\Photos\x.jpg"));
    }

    [Fact]
    public void Json_and_text_round_trip()
    {
        var m = new TagMap();
        m.Set(@"D:\x.txt", 0b1000101);
        var back = TagMap.FromJson(m.ToJson());
        Assert.Equal(0b1000101, back.Get(@"D:\x.txt"));
        Assert.Equal("0,2,6", TagMap.ToText(0b1000101));
        Assert.Equal(0b1000101, TagMap.FromText("0, 2,6,9,x"));
        Assert.Single(back.PathsWith(6));
        Assert.Empty(TagMap.FromJson("not json").All);
    }
}

public class FilesSettingsTests
{
    [Fact]
    public void Sanitizer_repairs_tag_names_and_tabs()
    {
        var s = new AppSettings();
        s.Files.TagNames = new() { "Urgent", "", null! };
        s.Files.SavedTabs = new() { new FilesSavedTab { Pane = 7, Path = @"C:\x", View = (FilesView)99 }, null! };
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(7, s.Files.TagNames.Count);
        Assert.Equal("Urgent", s.Files.TagNames[0]);
        Assert.Equal("Orange", s.Files.TagNames[1]);
        Assert.Single(s.Files.SavedTabs);
        Assert.Equal(1, s.Files.SavedTabs[0].Pane);
        Assert.Equal(FilesView.Tiles, s.Files.SavedTabs[0].View);
    }
}

public class StorageAndDuplicatesTests
{
    [Fact]
    public void Scan_adds_up_and_finds_duplicates()
    {
        var dir = Directory.CreateTempSubdirectory("arct-scan").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            var big = new byte[200_000];
            new Random(1).NextBytes(big);
            File.WriteAllBytes(Path.Combine(dir, "a.jpg"), big);
            File.WriteAllBytes(Path.Combine(dir, "sub", "copy.jpg"), big);
            var other = (byte[])big.Clone();
            other[100_000] ^= 0xFF; // same size, same start and end, different middle
            File.WriteAllBytes(Path.Combine(dir, "sub", "near.jpg"), other);
            File.WriteAllText(Path.Combine(dir, "n.txt"), "hello");
            File.WriteAllText(Path.Combine(dir, "sub", "m.txt"), "hello");

            var root = StorageScanner.Scan(dir, null, CancellationToken.None, keepFiles: 1);
            Assert.Equal(3 * 200_000 + 10, root.Size);
            Assert.Equal(5, root.Files);
            Assert.Equal(FileKind.Pictures, root.MainKind);
            Assert.Contains(root.Children, c => c.IsGroup);

            var groups = DuplicateFinder.Find(dir, true, null, CancellationToken.None);
            Assert.Equal(2, groups.Count);
            Assert.Equal(200_000, groups[0].Size);
            Assert.Equal(2, groups[0].Files.Count);
            Assert.DoesNotContain(groups[0].Files, f => f.Path.EndsWith("near.jpg"));
        }
        finally { Directory.Delete(dir, true); }
    }
}
