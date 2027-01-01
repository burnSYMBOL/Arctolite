namespace Arctolite.Core.Files;

/// <summary>When a smart folder's files were last changed.</summary>
public enum SmartDate { Any, Today, ThisWeek, ThisMonth, ThisYear, Last30Days }

/// <summary>
/// A saved search shown in Arctolite Files' side bar, like "PDFs from this week", "Large videos" or "Tagged Work".
/// Every rule that's set must match (empty / zero / Any = no rule).
/// </summary>
public sealed class SmartFolder
{
    public string Name { get; set; } = "Smart folder";
    /// <summary>Kinds of file (pictures, video…); empty = any kind.</summary>
    public List<FileKind> Kinds { get; set; } = new();
    /// <summary>Extensions without the dot ("pdf", "docx"); empty = any.</summary>
    public List<string> Extensions { get; set; } = new();
    public string NameContains { get; set; } = "";
    /// <summary>Words that are in the file (the Mac app only, which asks Spotlight for them).</summary>
    public string TextContains { get; set; } = "";
    /// <summary>The name has every word of <see cref="NameContains"/>, wherever each stands, instead of the whole of it.</summary>
    public bool AnyOrder { get; set; }
    public SmartDate Modified { get; set; } = SmartDate.Any;
    /// <summary>At least this many bytes (0 = no minimum).</summary>
    public long MinSize { get; set; }
    /// <summary>At most this many bytes (0 = no maximum).</summary>
    public long MaxSize { get; set; }
    /// <summary>Colour tags (bits, any of them); 0 = no tag rule.</summary>
    public int Tags { get; set; }
    /// <summary>A tag by its name ("Work"), matched against the tag names when it's used; empty = no rule.</summary>
    public string TagName { get; set; } = "";
    /// <summary>Folders to look in (and everything inside); empty = your own folders (Desktop, Documents, Downloads…).</summary>
    public List<string> Folders { get; set; } = new();
    public bool IncludeFolders { get; set; }

    public bool UsesTags => Tags != 0 || TagName.Length > 0;

    /// <summary>The tag bits this smart folder looks for, with <see cref="TagName"/> turned into its colour.</summary>
    public int TagMask(IReadOnlyList<string> tagNames)
    {
        int mask = Tags;
        if (TagName.Length > 0)
            for (int i = 0; i < tagNames.Count; i++)
                if (string.Equals(tagNames[i].Trim(), TagName.Trim(), StringComparison.CurrentCultureIgnoreCase)) mask |= 1 << i;
        return mask;
    }
}

/// <summary>One file or folder as the smart folder rules see it.</summary>
public readonly record struct SmartCandidate(string Path, bool IsFolder, long Size, DateTime Modified, int Tags);

/// <summary>Smart folders' rules and search (the side bar runs <see cref="Search"/> in the background).</summary>
public static class SmartFolders
{
    /// <summary>The three smart folders new users start with.</summary>
    public static List<SmartFolder> Defaults() => new()
    {
        new SmartFolder { Name = "PDFs from this week", Extensions = new() { "pdf" }, Modified = SmartDate.ThisWeek },
        new SmartFolder { Name = "Large videos", Kinds = new() { FileKind.Video }, MinSize = 500L * 1024 * 1024 },
        new SmartFolder { Name = "Tagged Work", TagName = "Work" },
    };

    /// <summary>The start of the date window (local time), or null for Any. Weeks start on the culture's first day.</summary>
    public static DateTime? Since(SmartDate d, DateTime now, DayOfWeek firstDay = DayOfWeek.Monday)
    {
        var today = now.Date;
        return d switch
        {
            SmartDate.Today => today,
            SmartDate.ThisWeek => today.AddDays(-(((int)today.DayOfWeek - (int)firstDay + 7) % 7)),
            SmartDate.ThisMonth => new DateTime(today.Year, today.Month, 1),
            SmartDate.ThisYear => new DateTime(today.Year, 1, 1),
            SmartDate.Last30Days => today.AddDays(-30),
            _ => null,
        };
    }

    public static bool Matches(SmartFolder f, SmartCandidate c, DateTime now, int tagMask, DayOfWeek firstDay = DayOfWeek.Monday)
    {
        if (c.IsFolder && !f.IncludeFolders) return false;
        var name = System.IO.Path.GetFileName(c.Path.TrimEnd('\\', '/'));
        if (f.AnyOrder && f.NameContains.Length > 0) { if (!f.NameContains.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, w, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0)) return false; }
        else if (f.NameContains.Length > 0 && !name.Contains(f.NameContains.Trim(), StringComparison.CurrentCultureIgnoreCase)) return false;
        if (!c.IsFolder)
        {
            if (f.Kinds.Count > 0 && !f.Kinds.Contains(StorageScanner.KindOf(name))) return false;
            if (f.Extensions.Count > 0)
            {
                var ext = System.IO.Path.GetExtension(name).TrimStart('.');
                if (!f.Extensions.Any(e => string.Equals(e.Trim().TrimStart('.'), ext, StringComparison.OrdinalIgnoreCase))) return false;
            }
            if (f.MinSize > 0 && c.Size < f.MinSize) return false;
            if (f.MaxSize > 0 && c.Size > f.MaxSize) return false;
        }
        else if (f.Kinds.Count > 0 || f.Extensions.Count > 0 || f.MinSize > 0) return false;
        if (Since(f.Modified, now, firstDay) is { } since && (c.Modified < since || c.Modified > now.AddDays(1))) return false;
        if (f.UsesTags && (c.Tags & tagMask) == 0) return false;
        return true;
    }

    /// <summary>
    /// Finds what matches. Tag rules only look at tagged paths (<paramref name="tagged"/>: fast, wherever they are);
    /// otherwise the folders are walked (links not followed, hidden and system files skipped). Stops at
    /// <paramref name="max"/> results. Newest first.
    /// </summary>
    public static List<SmartCandidate> Search(SmartFolder f, IReadOnlyList<string> defaultFolders, IReadOnlyDictionary<string, int> tagged, IReadOnlyList<string> tagNames,
        DateTime now, CancellationToken ct, int max = 2000, DayOfWeek firstDay = DayOfWeek.Monday)
    {
        int mask = f.TagMask(tagNames);
        var found = new List<SmartCandidate>();
        var roots = (f.Folders.Count > 0 ? f.Folders : defaultFolders).Where(Directory.Exists).ToList();
        if (f.UsesTags)
        {
            if (mask == 0) return found; // no tag has that name (yet)
            foreach (var (path, bits) in tagged)
            {
                ct.ThrowIfCancellationRequested();
                if ((bits & mask) == 0) continue;
                if (f.Folders.Count > 0 && !roots.Any(r => IsUnder(path, r))) continue;
                if (Describe(path, bits) is { } c && Matches(f, c, now, mask, firstDay)) found.Add(c);
                if (found.Count >= max) break;
            }
        }
        else
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                // Nested roots (Documents inside OneDrive…) are walked once.
                if (roots.Any(r => r != root && IsUnder(root, r))) continue;
                foreach (var fsi in new DirectoryInfo(root).EnumerateFileSystemInfos("*", opts))
                {
                    ct.ThrowIfCancellationRequested();
                    bool dir = (fsi.Attributes & FileAttributes.Directory) != 0;
                    if (dir && !f.IncludeFolders) continue;
                    long size = 0;
                    try { size = dir ? 0 : ((FileInfo)fsi).Length; } catch { continue; }
                    var c = new SmartCandidate(fsi.FullName, dir, size, fsi.LastWriteTime, tagged.TryGetValue(fsi.FullName, out var t) ? t : 0);
                    if (!Matches(f, c, now, mask, firstDay) || !seen.Add(c.Path)) continue;
                    found.Add(c);
                    if (found.Count >= max) break;
                }
                if (found.Count >= max) break;
            }
        }
        found.Sort((a, b) => b.Modified.CompareTo(a.Modified));
        return found;
    }

    static SmartCandidate? Describe(string path, int tags)
    {
        try
        {
            if (Directory.Exists(path)) return new SmartCandidate(path, true, 0, Directory.GetLastWriteTime(path), tags);
            var fi = new FileInfo(path);
            return fi.Exists ? new SmartCandidate(path, false, fi.Length, fi.LastWriteTime, tags) : null;
        }
        catch { return null; }
    }

    static bool IsUnder(string path, string folder)
    {
        folder = folder.TrimEnd('\\', '/');
        return path.Length > folder.Length && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && path[folder.Length] is '\\' or '/'
            || string.Equals(path.TrimEnd('\\', '/'), folder, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A short description of the rules ("PDF · this week · over 500 MB · tagged Work").</summary>
    public static string Describe(SmartFolder f)
    {
        var parts = new List<string>();
        if (f.Kinds.Count > 0) parts.Add(string.Join(", ", f.Kinds.Select(k => k.ToString().ToLowerInvariant())));
        if (f.Extensions.Count > 0) parts.Add(string.Join(", ", f.Extensions.Select(e => e.Trim().TrimStart('.').ToUpperInvariant())));
        if (f.NameContains.Length > 0) parts.Add($"name has “{f.NameContains}”");
        if (f.TextContains.Length > 0) parts.Add($"“{f.TextContains}” in the text");
        if (f.Modified != SmartDate.Any) parts.Add(f.Modified switch { SmartDate.Today => "today", SmartDate.ThisWeek => "this week", SmartDate.ThisMonth => "this month", SmartDate.ThisYear => "this year", _ => "last 30 days" });
        if (f.MinSize > 0) parts.Add("over " + Size(f.MinSize));
        if (f.MaxSize > 0) parts.Add("under " + Size(f.MaxSize));
        if (f.TagName.Length > 0) parts.Add("tagged " + f.TagName);
        else if (f.Tags != 0) parts.Add("tagged");
        return parts.Count == 0 ? "Everything" : string.Join(" · ", parts);
    }

    static string Size(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.#} GB" : b >= 1 << 20 ? $"{b / (double)(1 << 20):0.#} MB" : $"{b / 1024.0:0.#} KB";
}
