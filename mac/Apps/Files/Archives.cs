using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Arctolite.Core.Files;
using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>
/// Zips made and opened with macOS' own tools, so that apps stay runnable and tags, icons and links survive; other archives
/// with Arctolite's own reader. Everything is made under an unfinished name and only then put in its place, under a name
/// nobody has. What would land outside the folder ("../", absolute paths, links leading out) is never written.
/// </summary>
/// <summary>An archive that needs a password, or got the wrong one.</summary>
public sealed class LockedArchive(bool wrong) : IOException(wrong ? "That's not the archive's password." : "This archive has a password.") { public bool Wrong => wrong; }

public static class Archives
{
    public static bool Is(string path) => ArchiveFiles.IsArchive(path);
    public sealed record Unpacked(List<string> Made, int LeftOut);

    static async Task<string> Tool(string exe, string[] args, CancellationToken stop)
    {
        var i = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, RedirectStandardInput = true }; foreach (var a in args) i.ArgumentList.Add(a); i.Environment["LC_ALL"] = "en_US.UTF-8";
        using var p = Process.Start(i) ?? throw new IOException("macOS couldn't start its archive tool."); p.StandardInput.Close(); var err = p.StandardError.ReadToEndAsync(CancellationToken.None); var o = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
        try { await p.WaitForExitAsync(stop); } catch (OperationCanceledException) { try { p.Kill(true); } catch (InvalidOperationException) { } await p.WaitForExitAsync(CancellationToken.None); throw; }
        await o; var e = (await err).Trim(); return p.ExitCode == 0 ? "" : e.Length > 0 ? e : "error " + p.ExitCode;
    }
    static string Why(string tool, string what) => tool.Contains("No space left", StringComparison.OrdinalIgnoreCase) ? "There isn't enough space on the drive." : tool.Contains("Permission denied", StringComparison.OrdinalIgnoreCase) || tool.Contains("not permitted", StringComparison.OrdinalIgnoreCase) ? "Something in it can't be read (no permission)." : what;

    /// <summary>Makes a zip beside the things in it, like Finder's Compress. Returns its path.</summary>
    public static async Task<Step> Zip(IReadOnlyList<string> items, string folder, Action<long>? grown = null, CancellationToken stop = default)
    {
        var list = Transfer.Outermost(items); if (list.Count == 0) throw new IOException("There's nothing to compress."); if (Guard.WhyClosed(folder) is { } no) throw new IOException(no);
        foreach (var i in list) if (!Disk.There(i)) throw DiskError.For(DiskError.NoEntry, Disk.Name(i));
        var id = Guid.NewGuid().ToString("N")[..12]; var part = Path.Combine(folder, $"{Transfer.PartName}{id}-1.zip"); var stage = Path.Combine(folder, $"{Transfer.PartName}{id}-2");
        using (Unfinished.Note(folder, id))
        try
        {
            var from = list[0]; bool many = list.Count > 1;
            if (many) { Disk.MakeFolder(stage, true); foreach (var i in list) { stop.ThrowIfCancellationRequested(); var o = await Task.Run(() => Transfer.Stage(i, stage, stop), CancellationToken.None); if (o.Cancelled) throw new OperationCanceledException(stop); if (!o.Good) throw new IOException(o.Problems[0]); } from = stage; }
            var run = Tool("/usr/bin/ditto", ["-c", "-k", "--sequesterRsrc", .. many ? Array.Empty<string>() : ["--keepParent"], from, part], stop);
            while (!run.IsCompleted) { await Task.WhenAny(run, Task.Delay(400, CancellationToken.None)); if (grown is not null) grown(Disk.Peek(part).Size); }
            var err = await run; if (err.Length > 0) { Log.Info("ditto: " + err.Length + " characters of errors"); throw new IOException("The zip couldn't be made. " + Why(err, "")); }
            using (var z = await Task.Run(() => ZipFile.OpenRead(part), CancellationToken.None)) if (z.Entries.Count == 0) throw new IOException("The zip couldn't be made.");
            var name = many ? "Archive.zip" : (Disk.Look(list[0]).Kind == Kind.Folder && !Packages.Is(list[0]) || !Disk.Name(list[0]).Contains('.') ? Disk.Name(list[0]) : Disk.Name(list[0])) + ".zip";
            return Put(part, folder, name);
        }
        finally { Disk.Wipe(part); Disk.Wipe(stage); }
    }
    static Step Put(string part, string folder, string name)
    {
        while (true) { var to = Path.Combine(folder, Transfer.Free(folder, name, Disk.Look(part).Kind == Kind.Folder, copy: false)); try { Disk.Place(part, to); return new("", to, Disk.Look(to).Ino); } catch (DiskError e) when (e.Errno == DiskError.Exists) { } }
    }

    static readonly EnumerationOptions Deep = new() { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true };

    /// <summary>
    /// Unpacks an archive (or the chosen things in it) into a folder. One thing at its top lands there as it is, several get a
    /// folder with the archive's name, like in Finder.
    /// </summary>
    public static async Task<(List<Step> Steps, int LeftOut)> Unpack(string archive, string folder, IReadOnlyCollection<string>? chosen = null, string inside = "", IProgress<ArchiveProgress>? tell = null, CancellationToken stop = default, string? password = null)
    {
        if (Guard.WhyClosed(folder) is { } no) throw new IOException(no); if (!Disk.IsFolder(folder)) throw DiskError.For(DiskError.NoEntry, Disk.Name(folder));
        var id = Guid.NewGuid().ToString("N")[..12]; var part = Path.Combine(folder, $"{Transfer.PartName}{id}-1"); int left = 0;
        using (Unfinished.Note(folder, id))
        try
        {
            ArchiveListing list; try { list = await List(archive, stop, password); } catch (LockedArchive) when (password is not null) { throw new LockedArchive(true); } if (list.Encrypted && password is null) throw new LockedArchive(false);
            if (Disk.Room(folder) is var room && list.TotalSize > room) throw new IOException($"There isn't enough space: {Words.Size(list.TotalSize)} are needed and {Words.Size(room)} are free.");
            Disk.MakeFolder(part, true); bool zip = Path.GetExtension(archive).ToLowerInvariant() is ".zip" or ".cbz", tar = !zip && IsTar(archive);
            if (tar || zip && chosen is null && !list.Encrypted && await Task.Run(() => SafeZip(archive), CancellationToken.None))
            {
                tell?.Report(new(0, list.TotalSize, "", 0)); var err = await (zip ? Tool("/usr/bin/ditto", ["-x", "-k", archive, part], stop) : Tool("/usr/bin/tar", ["-x", "-f", archive, "-C", part, "--no-same-owner"], stop));
                if (tar) left = list.Entries.Count(e => !Fine(e.Path)); // (macOS' tar leaves those out by itself, and never writes through a link)
                if (err.Length > 0 && left == 0) throw new IOException("This archive couldn't be unpacked. " + Why(err, "It may be damaged.")); if (tar && chosen is not null) part = await Task.Run(() => Picked(part, folder, id, chosen), CancellationToken.None);
            }
            else await Task.Run(() => { try { ArchiveFiles.Extract(archive, part, chosen, inside, tell, stop, out left, null, list.Encrypted || password is not null ? password : null); } catch (Exception e) when (password is not null && e is not (OperationCanceledException or DiskError or ArchiveLimitException) && (e is System.Security.Cryptography.CryptographicException or SharpCompress.Common.SharpCompressException or InvalidDataException or ArgumentException or IndexOutOfRangeException or InvalidOperationException)) { throw new LockedArchive(true); } }, CancellationToken.None);
            stop.ThrowIfCancellationRequested(); left += await Task.Run(() => { int n = Tame(part); Mark(archive, part); return n; }, CancellationToken.None);
            var top = Disk.In(part).Where(p => Disk.Name(p) != "__MACOSX").ToList(); if (top.Count == 0) throw new IOException(left > 0 ? "Everything in this archive would have landed outside the folder, so nothing was unpacked." : "This archive is empty.");
            var steps = new List<Step>(); var name = Path.GetFileNameWithoutExtension(archive); if (name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            if (top.Count == 1 || chosen is not null) foreach (var t in top) steps.Add(Put(t, folder, Disk.Name(t))); else { var mac = part + "/__MACOSX"; if (Disk.There(mac)) Disk.Wipe(mac); Open(part); steps.Add(Put(part, folder, name)); }
            return (steps, left);
        }
        catch (Exception e) when (e is InvalidDataException or SharpCompress.Common.SharpCompressException or NotSupportedException or InvalidOperationException) { throw new IOException("This archive couldn't be read. It may be damaged, or of a kind Files doesn't know.", e); }
        catch (IOException e) when (e is not DiskError && e.Message.Contains(Transfer.PartName, StringComparison.Ordinal)) { throw new IOException("Two things in this archive want the same place, so it wasn't unpacked.", e); }
        finally { Disk.Wipe(part); }
    }

    /// <summary>Only the chosen things of what was unpacked, in an unfinished folder of their own.</summary>
    static string Picked(string part, string folder, string id, IReadOnlyCollection<string> chosen)
    {
        var to = Path.Combine(folder, $"{Transfer.PartName}{id}-3"); Disk.MakeFolder(to, true); foreach (var c in chosen) { var n = ArchiveFiles.NormalizeEntryPath(c); if (!Fine(n) || !Disk.Peek(part + "/" + n).Exists) continue; Disk.Place(part + "/" + n, Path.Combine(to, Transfer.Free(to, Disk.Name(n), false, false))); }
        Disk.Wipe(part); return to;
    }
    static bool IsTar(string path) => Path.GetExtension(path).ToLowerInvariant() is ".tar" or ".tgz" or ".tbz" or ".tbz2" or ".txz" or ".cbt" || path.Contains(".tar.", StringComparison.OrdinalIgnoreCase);
    /// <summary>What's in an archive. Tars are read through macOS' own tar, which knows what Macs put into them.</summary>
    public static Task<ArchiveListing> List(string archive, CancellationToken stop = default, string? password = null) => Task.Run(() =>
    {
        try
        {
            if (!IsTar(archive)) return ArchiveFiles.List(archive, stop, password); var i = new ProcessStartInfo("/usr/bin/tar") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true }; foreach (var a in new[] { "-c", "-f", "-", "--format", "gnutar", "@" + archive }) i.ArgumentList.Add(a); i.Environment["LC_ALL"] = "en_US.UTF-8";
            using var p = Process.Start(i) ?? throw new IOException("macOS couldn't start its archive tool."); p.ErrorDataReceived += (_, _) => { }; p.BeginErrorReadLine(); var l = new List<ArchiveEntry>();
            try { using var r = new TarReader(p.StandardOutput.BaseStream); while (r.GetNextEntry() is { } e) { stop.ThrowIfCancellationRequested(); if (l.Count >= ArchiveLimits.Default.MaxEntries) throw new IOException("There are too many things in this archive."); var n = e.Name; while (n.StartsWith("./")) n = n[2..]; if (n.Trim('/').Length == 0) continue; l.Add(new(n, e.EntryType == TarEntryType.Directory, e.Length, 0, e.ModificationTime.LocalDateTime)); } }
            finally { try { p.Kill(); } catch (InvalidOperationException) { } } if (l.Count == 0) throw new InvalidDataException(); return new ArchiveListing(l);
        }
        catch (Exception e) when (e is SharpCompress.Common.CryptographicException or System.Security.Cryptography.CryptographicException || e.InnerException is SharpCompress.Common.CryptographicException) { throw new LockedArchive(password is not null); }
        catch (Exception e) when (password is not null && e is not (OperationCanceledException or ArchiveLimitException or UnauthorizedAccessException or FileNotFoundException)) { throw new LockedArchive(true); } // (a wrong password looks like a damaged list)
        catch (Exception e) when (e is InvalidDataException or SharpCompress.Common.SharpCompressException or NotSupportedException or InvalidOperationException or FormatException or EndOfStreamException) { throw new IOException("This archive couldn't be read. It may be damaged, or of a kind Files doesn't know.", e); }
    }, CancellationToken.None);
    static void Open(string folder) => File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

    static bool Fine(string entry) => !entry.StartsWith('/') && !entry.Split('/', '\\').Contains("..");
    /// <summary>Every name and every link in the zip stays inside: only then macOS' tool may unpack it.</summary>
    static bool SafeZip(string archive)
    {
        using var z = ZipFile.OpenRead(archive); var links = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in z.Entries)
        {
            if (!Fine(e.FullName)) return false; if ((e.ExternalAttributes >> 16 & 0xF000) != 0xA000) continue; if (e.Length > 4096) return false;
            using var r = new StreamReader(e.Open(), Encoding.UTF8); if (!Stays(e.FullName, r.ReadToEnd())) return false; links.Add(e.FullName.TrimEnd('/'));
        }
        return links.Count == 0 || !z.Entries.Any(e => { for (var p = Path.GetDirectoryName(e.FullName.TrimEnd('/')); !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p)) if (links.Contains(p)) return true; return false; });
    }
    /// <summary>A link at this place in the archive leads to something in the archive.</summary>
    static bool Stays(string at, string target)
    {
        if (target.StartsWith('/')) return false; int depth = at.Trim('/').Count(c => c == '/'); foreach (var s in target.Split('/')) { if (s == "..") { if (--depth < 0) return false; } else if (s is not ("" or ".")) depth++; } return true;
    }
    /// <summary>What comes out of a downloaded archive counts as downloaded too, so that macOS checks programs in it as usual.</summary>
    static void Mark(string archive, string part)
    {
        const string Name = "com.apple.quarantine"; if (Disk.Attribute(archive, Name) is not { } mark) return;
        foreach (var p in Directory.EnumerateFileSystemEntries(part, "*", Deep).ToList())
        {
            var s = Disk.Peek(p); if (s.Kind == Kind.Link || Disk.Attribute(p, Name) is not null) continue;
            try { Disk.SetAttribute(p, Name, mark); } catch (DiskError) { try { var m = File.GetUnixFileMode(p); File.SetUnixFileMode(p, m | UnixFileMode.UserWrite); try { Disk.SetAttribute(p, Name, mark); } finally { File.SetUnixFileMode(p, m); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new IOException("What's in this archive couldn't be marked as downloaded, so it wasn't unpacked."); } }
        }
    }
    /// <summary>Looks through what was unpacked: a link that leads out is removed. Returns how many.</summary>
    static int Tame(string part)
    {
        int n = 0; var root = Disk.Real(part)!;
        foreach (var p in Directory.EnumerateFileSystemEntries(part, "*", Deep).ToList())
        {
            if (Disk.Peek(p).Kind != Kind.Link) continue; var t = new FileInfo(p).LinkTarget ?? "/"; var real = Disk.Real(p);
            if (Stays(p[(part.Length + 1)..], t) && (real is null || real.StartsWith(root + "/", StringComparison.Ordinal))) continue; Disk.RemoveFile(p); n++;
        }
        return n;
    }
}
