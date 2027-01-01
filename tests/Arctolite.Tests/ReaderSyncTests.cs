using System.Text;
using Arctolite.Core.Apps.Reader;

namespace Arctolite.Tests;

public class ReaderSyncTests
{
    static readonly DateTime T0 = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    static BookAnnotation Hl(string id, int minutes, string color = "yellow", bool deleted = false, string note = "") =>
        new() { Id = id, Quote = "q" + id, Color = color, Note = note, Created = T0, Modified = T0.AddMinutes(minutes), Deleted = deleted };

    static SyncedBook Book(int placeMinutes, int chapter, params BookAnnotation[] a) => new()
    {
        Fingerprint = "abc",
        Title = "Emma",
        Place = new SyncPlace { Chapter = chapter, Fraction = 0.5, Modified = T0.AddMinutes(placeMinutes), Device = "PC" + chapter },
        Annotations = a.ToList(),
    };

    [Fact]
    public void Newest_place_wins()
    {
        var m = ReaderSync.Merge(Book(5, 1), Book(9, 7), T0);
        Assert.Equal(7, m.Place!.Chapter);
        m = ReaderSync.Merge(Book(9, 1), Book(5, 7), T0);
        Assert.Equal(1, m.Place!.Chapter);
        Assert.Equal(3, ReaderSync.Merge(new SyncedBook(), Book(1, 3), T0).Place!.Chapter);
    }

    [Fact]
    public void Highlights_merge_per_item_newest_wins_and_deletions_win()
    {
        var a = Book(0, 0, Hl("1", 5, "green"), Hl("2", 1), Hl("3", 1));
        var b = Book(0, 0, Hl("1", 3, "blue"), Hl("2", 4, deleted: true), Hl("4", 2, note: "new on B"));
        var m = ReaderSync.Merge(a, b, T0);
        Assert.Equal(new[] { "1", "2", "3", "4" }, m.Annotations.Select(x => x.Id).OrderBy(x => x));
        Assert.Equal("green", m.Annotations.Single(x => x.Id == "1").Color);
        Assert.True(m.Annotations.Single(x => x.Id == "2").Deleted);
        Assert.Equal("new on B", m.Annotations.Single(x => x.Id == "4").Note);
        // Same time: the deletion wins whichever side it's on.
        var tie = ReaderSync.Merge(Book(0, 0, Hl("x", 1)), Book(0, 0, Hl("x", 1, deleted: true)), T0);
        Assert.True(tie.Annotations[0].Deleted);
        tie = ReaderSync.Merge(Book(0, 0, Hl("x", 1, deleted: true)), Book(0, 0, Hl("x", 1)), T0);
        Assert.True(tie.Annotations[0].Deleted);
        // The merge doesn't share objects with its inputs.
        Assert.DoesNotContain(m.Annotations, x => a.Annotations.Contains(x) || b.Annotations.Contains(x));
    }

    [Fact]
    public void Old_tombstones_are_dropped()
    {
        var old = Hl("old", 0, deleted: true);
        var m = ReaderSync.Merge(Book(0, 0, old), new SyncedBook(), T0.AddDays(400));
        Assert.Empty(m.Annotations);
        var local = new List<BookAnnotation> { old, Hl("keep", 0) };
        Assert.True(ReaderSync.ApplyTo(local, ReaderSync.Merge(new SyncedBook { Annotations = local.ToList() }, new SyncedBook(), T0.AddDays(400)).Annotations));
        Assert.Equal(new[] { "keep" }, local.Select(x => x.Id));
    }

    [Fact]
    public void Apply_updates_in_place()
    {
        var mine = Hl("1", 1, "yellow");
        var local = new List<BookAnnotation> { mine };
        var merged = new[] { Hl("1", 5, "pink", note: "changed elsewhere"), Hl("2", 2) };
        Assert.True(ReaderSync.ApplyTo(local, merged));
        Assert.Same(mine, local[0]);
        Assert.Equal("pink", mine.Color);
        Assert.Equal("changed elsewhere", mine.Note);
        Assert.Equal(2, local.Count);
        Assert.False(ReaderSync.ApplyTo(local, merged));
    }

    [Fact]
    public void Fingerprint_is_the_contents_not_the_name()
    {
        var a = new MemoryStream(Encoding.UTF8.GetBytes("The same book"));
        var b = new MemoryStream(Encoding.UTF8.GetBytes("The same book"));
        var c = new MemoryStream(Encoding.UTF8.GetBytes("Another book!"));
        Assert.Equal(ReaderSync.Fingerprint(a), ReaderSync.Fingerprint(b));
        Assert.NotEqual(ReaderSync.Fingerprint(a), ReaderSync.Fingerprint(c));
        Assert.Equal(24, ReaderSync.Fingerprint(a).Length);
        // Big files: first and last megabyte and the length.
        var big1 = new byte[3 << 20];
        var big2 = new byte[3 << 20];
        big2[^1] = 1;
        Assert.NotEqual(ReaderSync.Fingerprint(new MemoryStream(big1)), ReaderSync.Fingerprint(new MemoryStream(big2)));
    }

    [Fact]
    public void Default_folder_is_in_onedrive_when_there_is_one()
    {
        Assert.Equal(Path.Combine("D:\\OneDrive", ReaderSync.FolderName), ReaderSync.DefaultFolder(v => v == "OneDrive" ? "D:\\OneDrive" : null, _ => true));
        Assert.Equal(Path.Combine("E:\\Work", ReaderSync.FolderName), ReaderSync.DefaultFolder(v => v == "OneDriveCommercial" ? "E:\\Work" : null, _ => true));
        Assert.Null(ReaderSync.DefaultFolder(_ => null));
        Assert.Null(ReaderSync.DefaultFolder(v => "X:\\nowhere", _ => false));
    }

    [Fact]
    public void Two_pcs_sync_through_a_folder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arc-sync-" + Guid.NewGuid().ToString("N"));
        try
        {
            // PC A reads to chapter 2 and highlights; PC B, later, reads to chapter 5 and deletes A's highlight.
            var a = Book(1, 2, Hl("h1", 1));
            var (m1, from1) = ReaderSync.Sync(dir, a, T0);
            Assert.False(from1);
            Assert.True(File.Exists(ReaderSync.FileFor(dir, "abc")));
            var b = Book(0, 0);
            b.Place = null;
            var (m2, from2) = ReaderSync.Sync(dir, b, T0);
            Assert.True(from2); // B had no place: it gets A's
            Assert.Equal(2, m2.Place!.Chapter);
            var bLater = Book(10, 5, Hl("h1", 8, deleted: true));
            ReaderSync.Sync(dir, bLater, T0);
            // A syncs again with its old state: it gets B's place and the deletion.
            var (m3, from3) = ReaderSync.Sync(dir, a, T0);
            Assert.True(from3);
            Assert.Equal(5, m3.Place!.Chapter);
            Assert.True(m3.Annotations.Single().Deleted);
            // Nothing new: the file isn't rewritten.
            var stamp = File.GetLastWriteTimeUtc(ReaderSync.FileFor(dir, "abc"));
            Thread.Sleep(20);
            ReaderSync.Sync(dir, m3, T0);
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(ReaderSync.FileFor(dir, "abc")));
            // A damaged file is treated as missing and rewritten.
            File.WriteAllText(ReaderSync.FileFor(dir, "abc"), "{ not json");
            var (m4, _) = ReaderSync.Sync(dir, a, T0);
            Assert.Equal(2, m4.Place!.Chapter);
            Assert.NotNull(ReaderSync.Load(ReaderSync.FileFor(dir, "abc")));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
