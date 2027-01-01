namespace Arctolite.Core.Files;

/// <summary>The kinds of file the storage map colours differently.</summary>
public enum FileKind { Pictures, Video, Music, Documents, Archives, Apps, System, Other }

/// <summary>One folder or file in a storage scan. Small files are grouped into one "smaller files" entry per folder.</summary>
public sealed class StorageNode
{
    public required string Name { get; init; }
    public required string Path { get; init; }
    public bool IsFolder { get; init; }
    /// <summary>"N smaller files" — the files of a folder too small to show one by one.</summary>
    public bool IsGroup { get; init; }
    public long Size { get; set; }
    public long Files { get; set; }
    public FileKind Kind { get; init; }
    public StorageNode? Parent { get; set; }
    public List<StorageNode> Children { get; } = new();
    /// <summary>Bytes of each <see cref="FileKind"/> inside (folders); for a file, its own size under its kind.</summary>
    public long[] KindSizes { get; } = new long[Enum.GetValues<FileKind>().Length];

    /// <summary>The kind with the most bytes inside (what a folder is coloured by).</summary>
    public FileKind MainKind
    {
        get
        {
            if (!IsFolder && !IsGroup) return Kind;
            int best = (int)FileKind.Other;
            for (int i = 0; i < KindSizes.Length; i++) if (KindSizes[i] > KindSizes[best]) best = i;
            return (FileKind)best;
        }
    }
}

public readonly record struct ScanProgress(long Files, long Bytes, string Current);

/// <summary>
/// Walks a folder or drive (in the background) and adds up what's inside, for the storage map. Links (junctions,
/// symbolic links) aren't followed, so nothing is counted twice and loops can't happen. Folders you can't open are
/// skipped. To keep memory small on a whole drive, each folder keeps its <c>keepFiles</c> biggest files by name and
/// lumps the rest together.
/// </summary>
public static class StorageScanner
{
    static readonly Dictionary<string, FileKind> Kinds = Build();

    /// <summary>The endings of a kind (".pdf").</summary>
    public static IEnumerable<string> ExtensionsOf(FileKind kind) => Kinds.Where(k => k.Value == kind).Select(k => k.Key);

    static Dictionary<string, FileKind> Build()
    {
        var d = new Dictionary<string, FileKind>(StringComparer.OrdinalIgnoreCase);
        void Add(FileKind k, string exts) { foreach (var e in exts.Split(' ')) d["." + e] = k; }
        Add(FileKind.Pictures, "jpg jpeg png gif bmp webp heic heif tif tiff raw cr2 cr3 nef arw dng psd svg ico jfif avif");
        Add(FileKind.Video, "mp4 mov mkv avi wmv webm m4v mpg mpeg flv ts m2ts 3gp");
        Add(FileKind.Music, "mp3 wav flac aac m4a ogg opus wma aiff alac mid");
        Add(FileKind.Documents, "pdf doc docx xls xlsx ppt pptx txt rtf odt ods odp md csv epub one msg eml pages key numbers");
        Add(FileKind.Archives, "zip rar 7z tar gz bz2 xz iso img vhd vhdx cab zst");
        Add(FileKind.Apps, "exe dll msi msix appx appxbundle sys cpl ocx js ts py cs cpp h java jar class pak bin dat json xml");
        Add(FileKind.System, "tmp log bak etl evtx cache db sqlite pf mui cat manifest");
        return d;
    }

    public static FileKind KindOf(string fileName) => Kinds.TryGetValue(System.IO.Path.GetExtension(fileName), out var k) ? k : FileKind.Other;

    public static StorageNode Scan(string root, IProgress<ScanProgress>? progress, CancellationToken ct, int keepFiles = 40)
    {
        var top = new StorageNode { Name = System.IO.Path.GetFileName(root.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : root, Path = root, IsFolder = true };
        long files = 0, bytes = 0;
        var tick = Environment.TickCount64;
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint, ReturnSpecialDirectories = false };

        void Walk(StorageNode folder, int depth)
        {
            ct.ThrowIfCancellationRequested();
            var small = new List<(string name, string path, long size)>();
            var subs = new List<StorageNode>();
            try
            {
                foreach (var fsi in new DirectoryInfo(folder.Path).EnumerateFileSystemInfos("*", opts))
                {
                    if ((fsi.Attributes & FileAttributes.Directory) != 0)
                    {
                        subs.Add(new StorageNode { Name = fsi.Name, Path = fsi.FullName, IsFolder = true, Parent = folder });
                        continue;
                    }
                    long len;
                    try { len = ((FileInfo)fsi).Length; } catch { continue; }
                    small.Add((fsi.Name, fsi.FullName, len));
                    var kind = KindOf(fsi.Name);
                    folder.KindSizes[(int)kind] += len;
                    folder.Size += len;
                    folder.Files++;
                    files++; bytes += len;
                    if ((files & 1023) == 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (Environment.TickCount64 - tick > 150) { tick = Environment.TickCount64; progress?.Report(new ScanProgress(files, bytes, folder.Path)); }
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { /* a folder that can't be read counts as empty */ }

            small.Sort((a, b) => b.size.CompareTo(a.size));
            foreach (var f in small.Take(keepFiles))
            {
                var node = new StorageNode { Name = f.name, Path = f.path, Size = f.size, Files = 1, Kind = KindOf(f.name), Parent = folder };
                node.KindSizes[(int)node.Kind] = f.size;
                folder.Children.Add(node);
            }
            if (small.Count > keepFiles)
            {
                var rest = small.Skip(keepFiles).ToList();
                var group = new StorageNode { Name = $"{rest.Count:N0} smaller files", Path = folder.Path, IsGroup = true, Size = rest.Sum(r => r.size), Files = rest.Count, Parent = folder };
                foreach (var r in rest) group.KindSizes[(int)KindOf(r.name)] += r.size;
                folder.Children.Add(group);
            }
            foreach (var sub in subs)
            {
                Walk(sub, depth + 1);
                folder.Size += sub.Size;
                folder.Files += sub.Files;
                for (int i = 0; i < folder.KindSizes.Length; i++) folder.KindSizes[i] += sub.KindSizes[i];
                folder.Children.Add(sub);
            }
            folder.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
        }

        Walk(top, 0);
        progress?.Report(new ScanProgress(files, bytes, root));
        return top;
    }
}
