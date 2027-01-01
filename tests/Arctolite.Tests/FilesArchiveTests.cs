using System.Formats.Tar;
using System.IO.Compression;
using Arctolite.Core.Files;

namespace Arctolite.Tests;

public class ArchiveFilesTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("arct-arch").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    string Zip(params (string name, string text)[] entries)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N")[..6] + ".zip");
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            var e = z.CreateEntry(name);
            if (text.Length > 0) { using var w = new StreamWriter(e.Open()); w.Write(text); }
        }
        return path;
    }

    [Fact]
    public void Knows_archive_names()
    {
        Assert.True(ArchiveFiles.IsArchive(@"C:\a\b.ZIP"));
        Assert.True(ArchiveFiles.IsArchive("x.tar.gz"));
        Assert.True(ArchiveFiles.IsArchive("x.7z"));
        Assert.True(ArchiveFiles.IsArchive("x.rar"));
        Assert.False(ArchiveFiles.IsArchive("report.docx"));
    }

    [Fact]
    public void Zip_slip_paths_are_refused()
    {
        var root = Path.Combine(_dir, "out");
        Assert.Null(ArchiveFiles.SafeTarget(root, "../evil.txt"));
        Assert.Null(ArchiveFiles.SafeTarget(root, "a/../../evil.txt"));
        Assert.Null(ArchiveFiles.SafeTarget(root, "a/b:stream"));
        Assert.Null(ArchiveFiles.SafeTarget(root, "con.txt"));
        Assert.Null(ArchiveFiles.SafeTarget(root, "a/ . /x"));
        Assert.Equal(Path.Combine(root, "evil.txt"), ArchiveFiles.SafeTarget(root, "/evil.txt")); // leading slash: stays inside
        Assert.Equal(Path.Combine(root, "a", "b.txt"), ArchiveFiles.SafeTarget(root, @"a\./b.txt"));
    }

    [Fact]
    public void Listing_fills_in_folders_and_children()
    {
        var zip = Zip(("docs/a.txt", "hello"), ("docs/sub/b.txt", "hi"), ("top.txt", "x"));
        var l = ArchiveFiles.List(zip);
        Assert.Equal(3, l.Files);
        Assert.Equal(8, l.TotalSize);
        Assert.Equal(new[] { "docs", "top.txt" }, l.Children("").Select(e => e.Name).OrderBy(n => n));
        Assert.Equal(new[] { "a.txt", "sub" }, l.Children("docs").Select(e => e.Name).OrderBy(n => n));
        Assert.True(l.IsFolder("docs/sub"));
        Assert.False(l.IsFolder("top.txt"));
    }

    [Fact]
    public void Extract_all_skips_escaping_entries_and_keeps_existing_files()
    {
        var zip = Zip(("ok.txt", "fine"), ("../evil.txt", "bad"), ("dir/in.txt", "in"));
        var dest = Path.Combine(_dir, "x");
        Directory.CreateDirectory(dest);
        File.WriteAllText(Path.Combine(dest, "ok.txt"), "mine");
        var top = ArchiveFiles.Extract(zip, dest, null, "", null, default, out int skipped);
        Assert.Equal(1, skipped);
        Assert.False(File.Exists(Path.Combine(_dir, "evil.txt")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(dest, "ok.txt")));
        Assert.Equal("fine", File.ReadAllText(Path.Combine(dest, "ok (2).txt")));
        Assert.Equal("in", File.ReadAllText(Path.Combine(dest, "dir", "in.txt")));
        Assert.Contains("ok (2).txt", top);
        Assert.Contains("dir", top);
    }

    [Fact]
    public void Extract_selected_strips_the_folder_you_are_in()
    {
        var zip = Zip(("photos/2024/a.jpg", "a"), ("photos/2024/b.jpg", "b"), ("photos/2023/c.jpg", "c"), ("readme.txt", "r"));
        var dest = Path.Combine(_dir, "sel");
        var top = ArchiveFiles.Extract(zip, dest, new[] { "photos/2024" }, "photos", null, default, out _);
        Assert.Equal(new[] { "2024" }, top);
        Assert.True(File.Exists(Path.Combine(dest, "2024", "a.jpg")));
        Assert.False(Directory.Exists(Path.Combine(dest, "2023")));
        Assert.False(File.Exists(Path.Combine(dest, "readme.txt")));
        // Again: the folder is already there, so it becomes "2024 (2)".
        top = ArchiveFiles.Extract(zip, dest, new[] { "photos/2024" }, "photos", null, default, out _);
        Assert.Equal(new[] { "2024 (2)" }, top);
        Assert.True(File.Exists(Path.Combine(dest, "2024 (2)", "b.jpg")));
    }

    [Fact]
    public void Zip_bombs_and_size_limits_stop_extracting()
    {
        var path = Path.Combine(_dir, "bomb.zip");
        using (var z = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var s = z.CreateEntry("zeros.bin", CompressionLevel.SmallestSize).Open()) s.Write(new byte[2_000_000]);
        var dest = Path.Combine(_dir, "bomb");
        Assert.Throws<ArchiveLimitException>(() => ArchiveFiles.Extract(path, dest, null, "", null, default, out _, new ArchiveLimits { RatioCheckAbove = 1000, MaxRatio = 50 }));
        Assert.False(File.Exists(Path.Combine(dest, "zeros.bin")));
        Assert.Throws<ArchiveLimitException>(() => ArchiveFiles.Extract(path, dest, null, "", null, default, out _, new ArchiveLimits { MaxTotalBytes = 100_000 }));
        Assert.False(File.Exists(Path.Combine(dest, "zeros.bin")));
    }

    [Fact]
    public void Tar_gz_is_read_through_sharpcompress()
    {
        var path = Path.Combine(_dir, "t.tar.gz");
        using (var fs = File.Create(path))
        using (var gz = new GZipStream(fs, CompressionLevel.Fastest))
        using (var tar = new TarWriter(gz))
        {
            var e = new PaxTarEntry(TarEntryType.RegularFile, "src/main.c") { DataStream = new MemoryStream("int main(){}"u8.ToArray()) };
            tar.WriteEntry(e);
            var slip = new PaxTarEntry(TarEntryType.RegularFile, "../../slip.txt") { DataStream = new MemoryStream("x"u8.ToArray()) };
            tar.WriteEntry(slip);
        }
        var l = ArchiveFiles.List(path);
        Assert.Contains(l.Entries, e => e.Path == "src/main.c" && e.Size == 12);
        var dest = Path.Combine(_dir, "tgz");
        ArchiveFiles.Extract(path, dest, null, "", null, default, out int skipped);
        Assert.Equal("int main(){}", File.ReadAllText(Path.Combine(dest, "src", "main.c")));
        Assert.Equal(1, skipped);
    }

    [Fact]
    public void Create_zip_round_trips_with_progress_and_cancel_cleans_up()
    {
        var src = Path.Combine(_dir, "src");
        Directory.CreateDirectory(Path.Combine(src, "inner"));
        Directory.CreateDirectory(Path.Combine(src, "empty"));
        File.WriteAllText(Path.Combine(src, "inner", "a.txt"), "aaa");
        var lone = Path.Combine(_dir, "lone.txt");
        File.WriteAllText(lone, "b");
        var zip = Path.Combine(_dir, "made.zip");
        ArchiveProgress last = default;
        ArchiveFiles.CreateZip(new[] { src, lone }, zip, new SyncProgress<ArchiveProgress>(p => last = p), default);
        var l = ArchiveFiles.List(zip);
        Assert.Contains(l.Entries, e => e.Path == "src/inner/a.txt");
        Assert.Contains(l.Entries, e => e.Path == "src/empty" && e.IsFolder);
        Assert.Contains(l.Entries, e => e.Path == "lone.txt");
        Assert.Equal(2, last.Items);

        var cts = new CancellationTokenSource();
        cts.Cancel();
        var zip2 = Path.Combine(_dir, "cancelled.zip");
        Assert.ThrowsAny<OperationCanceledException>(() => ArchiveFiles.CreateZip(new[] { src }, zip2, null, cts.Token));
        Assert.False(File.Exists(zip2));
    }

    [Fact]
    public void Chosen_paths_cover_folders()
    {
        Assert.True(ArchiveFiles.IsChosen("a/b/c.txt", new[] { "a/b" }));
        Assert.False(ArchiveFiles.IsChosen("a/bc/c.txt", new[] { "a/b" }));
        Assert.True(ArchiveFiles.IsChosen("x", null));
    }

    sealed class SyncProgress<T>(Action<T> a) : IProgress<T> { public void Report(T v) => a(v); }
}
