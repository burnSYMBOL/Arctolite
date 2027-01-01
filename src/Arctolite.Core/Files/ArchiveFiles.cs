using System.IO.Compression;
using SharpCompress.Archives;
using SharpCompress.Readers;

namespace Arctolite.Core.Files;

/// <summary>One thing inside an archive. <see cref="Path"/> uses '/' with no leading or trailing slash.</summary>
public sealed record ArchiveEntry(string Path, bool IsFolder, long Size, long CompressedSize, DateTime? Modified, bool Encrypted = false)
{
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
    public string Parent => Path.LastIndexOf('/') is var i && i > 0 ? Path[..i] : "";
}

/// <summary>Everything in an archive, with the folders the paths imply filled in (many zips don't list them).</summary>
public sealed class ArchiveListing
{
    public List<ArchiveEntry> Entries { get; }
    public int Files { get; }
    public long TotalSize { get; }
    public bool Encrypted { get; }

    public ArchiveListing(IEnumerable<ArchiveEntry> raw)
    {
        var byPath = new Dictionary<string, ArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in raw)
        {
            var p = ArchiveFiles.NormalizeEntryPath(e.Path);
            if (p.Length == 0) continue;
            byPath[p] = e with { Path = p };
            for (int i = p.LastIndexOf('/'); i > 0; i = p.LastIndexOf('/', i - 1))
            {
                var folder = p[..i];
                if (!byPath.ContainsKey(folder)) byPath[folder] = new ArchiveEntry(folder, true, 0, 0, null);
            }
        }
        Entries = byPath.Values.ToList();
        Files = Entries.Count(e => !e.IsFolder);
        TotalSize = Entries.Where(e => !e.IsFolder).Sum(e => e.Size);
        Encrypted = Entries.Any(e => e.Encrypted);
    }

    /// <summary>What's directly inside a folder of the archive ("" = the top).</summary>
    public IEnumerable<ArchiveEntry> Children(string folder)
    {
        folder = ArchiveFiles.NormalizeEntryPath(folder);
        return Entries.Where(e => string.Equals(e.Parent, folder, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsFolder(string inner) => Entries.Any(e => e.IsFolder && string.Equals(e.Path, ArchiveFiles.NormalizeEntryPath(inner), StringComparison.OrdinalIgnoreCase)) || ArchiveFiles.NormalizeEntryPath(inner).Length == 0;
}

/// <summary>Where an extract or compress is: bytes done of the total (0 when not known yet) and the current item.</summary>
public readonly record struct ArchiveProgress(long Done, long Total, string Current, int Items);

/// <summary>Safety limits for extracting (zip bombs, huge archives).</summary>
public sealed class ArchiveLimits
{
    /// <summary>Stop once this many bytes have been written in all.</summary>
    public long MaxTotalBytes { get; init; } = 256L * 1024 * 1024 * 1024;
    public int MaxEntries { get; init; } = 1_000_000;
    /// <summary>An entry that unpacks to more than this many times its packed size (and over 64 MB) is refused.</summary>
    public double MaxRatio { get; init; } = 2000;
    /// <summary>The ratio check only applies to entries bigger than this.</summary>
    public long RatioCheckAbove { get; init; } = 64L * 1024 * 1024;
    public static readonly ArchiveLimits Default = new();
}

public sealed class ArchiveLimitException(string message) : IOException(message);

/// <summary>
/// Arctolite Files' archive support: list and extract zip (System.IO.Compression) and 7z, RAR, tar, tar.gz/bz2/xz and
/// gz (SharpCompress), and make zips. Every extracted path is checked to stay inside the destination ("zip slip"),
/// links inside archives aren't followed, and <see cref="ArchiveLimits"/> stop zip bombs. Long work reports progress
/// and stops on cancellation (half-written files are removed).
/// </summary>
public static class ArchiveFiles
{
    static readonly string[] Multi = { ".tar.gz", ".tar.bz2", ".tar.xz", ".tar.zst" };
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".tar", ".tgz", ".tbz", ".tbz2", ".txz", ".gz", ".bz2", ".xz", ".cbz", ".cbr", ".cb7", ".cbt",
    };

    public static bool IsArchive(string path) =>
        Extensions.Contains(Path.GetExtension(path)) || Multi.Any(m => path.EndsWith(m, StringComparison.OrdinalIgnoreCase));

    static bool IsZip(string path) => Path.GetExtension(path).ToLowerInvariant() is ".zip" or ".cbz";
    /// <summary>Formats that need random access (SharpCompress archives); the rest are read as a stream.</summary>
    static bool IsRandomAccess(string path) => Path.GetExtension(path).ToLowerInvariant() is ".7z" or ".cb7" or ".rar" or ".cbr";

    /// <summary>"a\b/./c/" → "a/b/c". Leading slashes and drive letters are dropped; ".." stays (and is refused when extracting).</summary>
    public static string NormalizeEntryPath(string p)
    {
        p = p.Replace('\\', '/');
        if (p.Length >= 2 && p[1] == ':') p = p[2..];
        var parts = p.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(s => s != ".");
        return string.Join('/', parts);
    }

    /// <summary>
    /// The full path an entry would be written to under <paramref name="destRoot"/>, or null when it would land
    /// outside it ("../../Windows/x.dll", an absolute path, an alternate data stream, a reserved name…).
    /// </summary>
    public static string? SafeTarget(string destRoot, string entryPath)
    {
        var rel = NormalizeEntryPath(entryPath);
        if (rel.Length == 0) return null;
        foreach (var part in rel.Split('/'))
        {
            if (part == ".." || part.Contains(':') || part.IndexOfAny(Path.GetInvalidFileNameChars().Where(c => c != '/' && c != '\\').ToArray()) >= 0) return null;
            if (part.TrimEnd(' ', '.').Length == 0) return null;
            var stem = part.Split('.')[0].ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])) return null;
        }
        var root = Path.GetFullPath(destRoot);
        var full = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ? full : null;
    }

    /// <param name="password">Opens archives that hide even the names (7z, rar).</param>
    public static ArchiveListing List(string archive, CancellationToken ct = default, string? password = null)
    {
        var raw = new List<ArchiveEntry>();
        if (IsZip(archive))
        {
            using var zip = ZipFile.OpenRead(archive);
            foreach (var e in zip.Entries)
            {
                ct.ThrowIfCancellationRequested();
                bool dir = e.FullName.EndsWith('/') || e.FullName.EndsWith('\\');
                raw.Add(new ArchiveEntry(e.FullName, dir, e.Length, e.CompressedLength, e.LastWriteTime.DateTime, e.IsEncrypted));
            }
        }
        else if (IsRandomAccess(archive))
        {
            using var a = ArchiveFactory.OpenArchive(archive, new ReaderOptions { Password = password });
            foreach (var e in a.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (e.Key is null) continue;
                raw.Add(new ArchiveEntry(e.Key, e.IsDirectory, e.Size, e.CompressedSize, e.LastModifiedTime, e.IsEncrypted));
            }
        }
        else
        {
            using var fs = File.OpenRead(archive);
            using var r = ReaderFactory.OpenReader(fs, new ReaderOptions());
            while (r.MoveToNextEntry())
            {
                ct.ThrowIfCancellationRequested();
                var e = r.Entry;
                if (e.Key is null) continue;
                raw.Add(new ArchiveEntry(SingleName(archive, e.Key), e.IsDirectory, e.Size, e.CompressedSize, e.LastModifiedTime, e.IsEncrypted));
            }
        }
        return new ArchiveListing(raw);
    }

    /// <summary>A lone .gz / .bz2 / .xz holds one file without a name of its own: use the archive's name minus the extension.</summary>
    static string SingleName(string archive, string key)
    {
        var ext = Path.GetExtension(archive).ToLowerInvariant();
        if (ext is ".gz" or ".bz2" or ".xz" && !archive.EndsWith(".tar" + ext, StringComparison.OrdinalIgnoreCase) && (key.Length == 0 || key == "data"))
            return Path.GetFileNameWithoutExtension(archive);
        return key;
    }

    /// <summary>Does <paramref name="entry"/> fall under one of the chosen paths (a file itself, or inside a chosen folder)?</summary>
    public static bool IsChosen(string entry, IReadOnlyCollection<string>? chosen)
    {
        if (chosen is null) return true;
        entry = NormalizeEntryPath(entry);
        foreach (var c in chosen)
        {
            var n = NormalizeEntryPath(c);
            if (n.Length == 0 || string.Equals(entry, n, StringComparison.OrdinalIgnoreCase) || entry.StartsWith(n + "/", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>
    /// Extracts the chosen entries (files or folders inside the archive; null = everything) into <paramref name="dest"/>,
    /// keeping their folders below <paramref name="stripPrefix"/> (so extracting "photos/2024" from inside "photos"
    /// gives "2024/…"). Existing files are kept: the new one gets " (2)". Returns the paths written at the top level.
    /// Entries that would escape <paramref name="dest"/> are skipped and counted in <paramref name="skipped"/>.
    /// </summary>
    public static List<string> Extract(string archive, string dest, IReadOnlyCollection<string>? chosen, string stripPrefix,
        IProgress<ArchiveProgress>? progress, CancellationToken ct, out int skipped, ArchiveLimits? limits = null, string? password = null)
    {
        limits ??= ArchiveLimits.Default;
        stripPrefix = NormalizeEntryPath(stripPrefix);
        Directory.CreateDirectory(dest);
        long total = 0;
        try { total = List(archive, ct, password).Entries.Where(e => !e.IsFolder && IsChosen(e.Path, chosen)).Sum(e => e.Size); } catch (OperationCanceledException) { throw; } catch { }
        var state = new ExtractState(dest, stripPrefix, chosen, limits, progress, total, ct);

        if (IsZip(archive) && password is null)
        {
            using var zip = ZipFile.OpenRead(archive);
            foreach (var e in zip.Entries)
            {
                bool dir = e.FullName.EndsWith('/') || e.FullName.EndsWith('\\');
                state.Entry(e.FullName, dir, e.Length, e.CompressedLength, e.LastWriteTime.DateTime, () => e.Open());
            }
        }
        else if (IsRandomAccess(archive) || password is not null)
        {
            using var a = ArchiveFactory.OpenArchive(archive, new ReaderOptions { Password = password });
            if (IsZip(archive)) // (each file has its own lock; the order they stand in doesn't matter)
            {
                foreach (var e in a.Entries) { if (e.Key is null) continue; state.Entry(e.Key, e.IsDirectory, e.Size, e.CompressedSize, e.LastModifiedTime, () => e.OpenEntryStream(), e.LinkTarget); }
                skipped = state.Skipped; progress?.Report(new ArchiveProgress(state.Done, Math.Max(state.Done, total), "", state.Items)); return state.TopLevel.ToList();
            }
            using var r = a.ExtractAllEntries();
            while (r.MoveToNextEntry())
            {
                var e = r.Entry;
                if (e.Key is null) continue;
                state.Entry(e.Key, e.IsDirectory, e.Size, e.CompressedSize, e.LastModifiedTime, () => r.OpenEntryStream(), e.LinkTarget);
            }
        }
        else
        {
            using var fs = File.OpenRead(archive);
            using var r = ReaderFactory.OpenReader(fs, new ReaderOptions());
            while (r.MoveToNextEntry())
            {
                var e = r.Entry;
                if (e.Key is null) continue;
                state.Entry(SingleName(archive, e.Key), e.IsDirectory, e.Size, e.CompressedSize, e.LastModifiedTime, () => r.OpenEntryStream(), e.LinkTarget);
            }
        }
        skipped = state.Skipped;
        progress?.Report(new ArchiveProgress(state.Done, Math.Max(state.Done, total), "", state.Items));
        return state.TopLevel.ToList();
    }

    sealed class ExtractState(string dest, string strip, IReadOnlyCollection<string>? chosen, ArchiveLimits limits, IProgress<ArchiveProgress>? progress, long total, CancellationToken ct)
    {
        public int Skipped, Items;
        public long Done;
        public readonly HashSet<string> TopLevel = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _renamedFolders = new(StringComparer.OrdinalIgnoreCase);
        long _tick = Environment.TickCount64;
        int _seen;

        public void Entry(string key, bool dir, long size, long packed, DateTime? modified, Func<Stream> open, string? linkTarget = null)
        {
            ct.ThrowIfCancellationRequested();
            if (++_seen > limits.MaxEntries) throw new ArchiveLimitException($"This archive has more than {limits.MaxEntries:N0} items.");
            var path = NormalizeEntryPath(key);
            if (path.Length == 0 || !IsChosen(path, chosen)) return;
            if (!string.IsNullOrEmpty(linkTarget)) { Skipped++; return; } // links aren't followed or made
            var rel = strip.Length > 0 && path.StartsWith(strip + "/", StringComparison.OrdinalIgnoreCase) ? path[(strip.Length + 1)..] : path;
            if (rel.Length == 0) return;
            var target = SafeTarget(dest, rel);
            if (target is null) { Skipped++; return; }
            // A top-level folder that's already there gets a new name once, and everything inside follows it.
            var top = rel.Split('/')[0];
            if (!TopLevel.Contains(top) && !_renamedFolders.ContainsKey(top))
            {
                bool topIsDir = dir || rel.Contains('/');
                var topPath = Path.Combine(dest, top);
                if (topIsDir && (Directory.Exists(topPath) || File.Exists(topPath)))
                {
                    var fresh = Unique(dest, top, isFolder: true);
                    _renamedFolders[top] = fresh;
                    TopLevel.Add(fresh);
                }
                else if (topIsDir) TopLevel.Add(top);
            }
            if (_renamedFolders.TryGetValue(top, out var renamed))
            {
                rel = renamed + rel[top.Length..];
                target = SafeTarget(dest, rel);
                if (target is null) { Skipped++; return; }
            }
            if (dir) { Directory.CreateDirectory(target); return; }
            if (size > limits.RatioCheckAbove && packed > 0 && size / (double)packed > limits.MaxRatio)
                throw new ArchiveLimitException($"“{Path.GetFileName(target)}” unpacks to {size / packed:N0} times its size — this looks like a zip bomb, so nothing more was extracted.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (File.Exists(target) || Directory.Exists(target)) target = Path.Combine(Path.GetDirectoryName(target)!, Unique(Path.GetDirectoryName(target)!, Path.GetFileName(target), isFolder: false));
            if (!rel.Contains('/')) TopLevel.Add(Path.GetFileName(target));
            try
            {
                using (var src = open())
                using (var outFile = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    var buf = new byte[1 << 16];
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        Done += n;
                        if (Done > limits.MaxTotalBytes) throw new ArchiveLimitException("This archive unpacks to more than the size limit, so extracting stopped.");
                        outFile.Write(buf, 0, n);
                        if (Environment.TickCount64 - _tick > 120) { _tick = Environment.TickCount64; progress?.Report(new ArchiveProgress(Done, Math.Max(Done, total), rel, Items)); }
                    }
                }
                if (modified is { } m && m.Year > 1980) try { File.SetLastWriteTime(target, m); } catch { }
                Items++;
            }
            catch
            {
                try { File.Delete(target); } catch { }
                throw;
            }
        }
    }

    /// <summary>"name", else "name (2)", "name (3)"… (before the extension for files).</summary>
    public static string Unique(string dir, string name, bool isFolder)
    {
        if (!File.Exists(Path.Combine(dir, name)) && !Directory.Exists(Path.Combine(dir, name))) return name;
        string stem = name, ext = "";
        if (!isFolder) { int dot = name.LastIndexOf('.'); if (dot > 0) { stem = name[..dot]; ext = name[dot..]; } }
        for (int i = 2; ; i++)
        {
            var n = $"{stem} ({i}){ext}";
            if (!File.Exists(Path.Combine(dir, n)) && !Directory.Exists(Path.Combine(dir, n))) return n;
        }
    }

    /// <summary>
    /// Makes a zip of files and folders (folders with everything inside, links not followed), reporting progress.
    /// On cancel or failure the half-made zip is deleted.
    /// </summary>
    public static void CreateZip(IReadOnlyList<string> sources, string zipPath, IProgress<ArchiveProgress>? progress, CancellationToken ct, CompressionLevel level = CompressionLevel.Optimal)
    {
        var files = new List<(string full, string entry)>();
        var emptyDirs = new List<string>();
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var s in sources)
        {
            var src = s.TrimEnd('\\', '/');
            if (File.Exists(src)) files.Add((src, Path.GetFileName(src)));
            else if (Directory.Exists(src))
            {
                var baseName = Path.GetFileName(src);
                var root = Path.GetDirectoryName(src) ?? src;
                bool any = false;
                foreach (var f in Directory.EnumerateFiles(src, "*", opts)) { ct.ThrowIfCancellationRequested(); files.Add((f, Path.GetRelativePath(root, f).Replace('\\', '/'))); any = true; }
                foreach (var d in Directory.EnumerateDirectories(src, "*", opts)) if (!Directory.EnumerateFileSystemEntries(d).Any()) emptyDirs.Add(Path.GetRelativePath(root, d).Replace('\\', '/') + "/");
                if (!any) emptyDirs.Add(baseName + "/");
            }
        }
        long total = 0;
        foreach (var (f, _) in files) try { total += new FileInfo(f).Length; } catch { }
        long done = 0;
        var tick = Environment.TickCount64;
        int items = 0;
        try
        {
            using var zipStream = new FileStream(zipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            using var zip = new ZipArchive(zipStream, ZipArchiveMode.Create);
            foreach (var d in emptyDirs) zip.CreateEntry(d);
            var buf = new byte[1 << 16];
            foreach (var (full, entry) in files)
            {
                ct.ThrowIfCancellationRequested();
                FileStream src;
                try { src = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                using (src)
                {
                    var ze = zip.CreateEntry(entry, level);
                    try { ze.LastWriteTime = File.GetLastWriteTime(full); } catch { }
                    using var dst = ze.Open();
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        dst.Write(buf, 0, n);
                        done += n;
                        if (Environment.TickCount64 - tick > 120) { tick = Environment.TickCount64; progress?.Report(new ArchiveProgress(done, total, entry, items)); }
                    }
                }
                items++;
            }
        }
        catch
        {
            try { File.Delete(zipPath); } catch { }
            throw;
        }
        progress?.Report(new ArchiveProgress(total, total, "", items));
    }
}
