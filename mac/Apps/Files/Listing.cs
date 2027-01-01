using System.Collections.Concurrent;
using System.Globalization;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>One thing in a folder, as shown.</summary>
public sealed class Entry
{
    public required string Path { get; init; } public required Seen Seen { get; init; }
    /// <summary>What a link leads to (the thing itself for anything else).</summary>
    public required Seen To { get; init; }
    public string Name => Disk.Name(Path); public string Shown => field ??= Names.Shown(Name);
    public bool IsLink => Seen.Kind == Kind.Link; public bool IsPackage => To.Kind == Kind.Folder && Packages.Is(Name);
    /// <summary>Can be opened here as a folder.</summary>
    public bool IsFolder => To.Kind == Kind.Folder && !IsPackage;
    public bool Hidden => Name.StartsWith('.') || Seen.Hidden; public bool Broken => IsLink && !To.Exists; public DateTime Modified => Seen.Modified;
    /// <summary>For things in the Trash: where they were, and when they were thrown away. For the recent ones: when they were opened.</summary>
    public string? From { get; init; } public DateTime? When { get; init; } public DateTime Shown_ => When ?? Modified;
    /// <summary>The tags without a colour.</summary>
    public IReadOnlyList<string> Labels { get; set; } = [];
    /// <summary>In bytes; −1 while a folder's isn't known.</summary>
    public long Size { get => To.Kind == Kind.Folder ? field : To.Size; set; } = -1;
    public int Tags { get; set; }
    /// <summary>When it came into its folder (macOS notes that on its own drives; elsewhere it isn't known).</summary>
    public DateTime Added { get { if (field == default && !_asked) { _asked = true; field = Disk.Added(Path); } return field; } } bool _asked;
    public string Ext => IsFolder ? "" : System.IO.Path.GetExtension(Name).ToLowerInvariant();
    public string Type => field ??= Broken ? "Broken link" : IsFolder ? IsLink ? "Link to a folder" : "Folder" : Kinds.Describe(Ext) + (IsLink ? " (link)" : "");
    public static Entry? At(string path, bool tags = true) { var s = Disk.Peek(path); return s.Exists ? new Entry { Path = path, Seen = s, To = s.Kind == Kind.Link ? Disk.Through(path) : s, Tags = 0 }.Tagged(path, tags) : null; }
    Entry Tagged(string path, bool tags) { if (tags) (Tags, Labels) = Files.Tags.All(path); return this; }
}

public static class Kinds
{
    static readonly ConcurrentDictionary<string, string> Known = new();
    /// <summary>What macOS calls files of this kind ("PDF document").</summary>
    public static string Describe(string ext) => ext.Length < 2 ? "File" : Known.GetOrAdd(ext, e => Mac.Pool(() =>
    {
        Mac.Load("UniformTypeIdentifiers"); var t = Mac.Send(Mac.C("UTType"), Mac.S("typeWithFilenameExtension:"), Mac.Str(e[1..])); var d = t == 0 || (byte)Mac.Send(t, Mac.S("isDeclared")) == 0 ? "" : Mac.Text(Mac.Send(t, Mac.S("localizedDescription"))); return d.Length > 0 ? char.ToUpper(d[0]) + d[1..] : e[1..].ToUpperInvariant() + " file";
    }));
    static readonly HashSet<string> Pics = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".heic", ".heif", ".tif", ".tiff", ".bmp", ".webp", ".avif", ".ico", ".icns", ".jxl", ".psd", ".dng", ".cr2", ".cr3", ".nef", ".arw", ".raf", ".orf", ".rw2" };
    static readonly HashSet<string> Films = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov", ".m4v", ".mkv", ".avi", ".webm", ".mpg", ".mpeg", ".wmv", ".flv", ".3gp", ".ts" };
    static readonly HashSet<string> Sounds = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".m4a", ".flac", ".wav", ".aiff", ".aif", ".ogg", ".opus", ".wma", ".aac" };
    static readonly HashSet<string> Texts = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".markdown", ".log", ".csv", ".tsv", ".json", ".xml", ".yaml", ".yml", ".toml", ".ini", ".conf", ".cfg", ".sh", ".zsh", ".bash", ".py", ".rb", ".js", ".ts", ".tsx", ".jsx", ".css", ".html", ".htm", ".c", ".h", ".cpp", ".hpp", ".m", ".mm", ".swift", ".cs", ".java", ".kt", ".go", ".rs", ".php", ".sql", ".plist", ".strings", ".srt", ".vtt", ".tex", ".gitignore", ".env", ".csproj", ".props", ".bat", ".ps1", ".lua", ".pl", ".r", ".diff", ".patch" };
    public static bool Picture(string ext) => Pics.Contains(ext); public static bool Film(string ext) => Films.Contains(ext); public static bool Sound(string ext) => Sounds.Contains(ext); public static bool Text(string ext) => Texts.Contains(ext);
}

/// <summary>Reads folders (never on the UI thread) and puts what's in them in order.</summary>
public static class Listing
{
    static readonly CompareInfo Natural = CultureInfo.CurrentCulture.CompareInfo; const CompareOptions How = CompareOptions.IgnoreCase | CompareOptions.NumericOrdering;
    static int ByName(Entry a, Entry b) { int c = Natural.Compare(a.Shown, b.Shown, How); return c != 0 ? c : string.CompareOrdinal(a.Path, b.Path); }

    public static List<Entry> Read(string folder, bool hidden, CancellationToken stop = default)
    {
        var l = new List<Entry>(); foreach (var p in Disk.In(folder)) { stop.ThrowIfCancellationRequested(); var n = Disk.Name(p); if (!hidden && n.StartsWith('.') || n.StartsWith(Transfer.PartName, StringComparison.Ordinal)) continue; if (Entry.At(p) is { } e && (hidden || !e.Hidden)) l.Add(e); } return l;
    }
    /// <summary>These paths as a list (tags, smart folders, search); what isn't there any more is left out.</summary>
    public static List<Entry> Of(IEnumerable<string> paths, CancellationToken stop = default) { var l = new List<Entry>(); foreach (var p in paths) { stop.ThrowIfCancellationRequested(); if (Entry.At(p) is { } e) l.Add(e); } return l; }

    /// <summary>Folders first, then by what was chosen; names with numbers in their natural order ("2" before "10").</summary>
    public static List<Entry> Sort(IEnumerable<Entry> all, SortBy by, bool down)
    {
        int By(Entry a, Entry b) { if (a.IsFolder != b.IsFolder) return a.IsFolder ? -1 : 1; int c = by switch { SortBy.Date => a.Shown_.CompareTo(b.Shown_), SortBy.Created => a.Seen.CreatedNs.CompareTo(b.Seen.CreatedNs), SortBy.Added => a.Added.CompareTo(b.Added), SortBy.Size => a.Size.CompareTo(b.Size), SortBy.Type => Natural.Compare(a.Type, b.Type, How), _ => ByName(a, b) }; if (down) c = -c; return c != 0 ? c : ByName(a, b); }
        var l = all.ToList(); l.Sort(By); return l;
    }
}

/// <summary>
/// What macOS keeps private until the user says yes: nothing here goes in there by itself (for folder sizes, say), so that
/// no question ever comes out of the blue. Folders the user opened are fine.
/// </summary>
public static class Privacy
{
    static readonly ConcurrentDictionary<string, bool> Opened = new(StringComparer.OrdinalIgnoreCase);
    static readonly string[] Asks = ["Desktop", "Documents", "Downloads", "Pictures", "Music", "Movies", "Library", ".Trash"];
    public static void WasOpened(string folder) { for (var p = folder; p is { Length: > 1 }; p = Path.GetDirectoryName(p)) Opened[p] = true; }
    /// <summary>May be looked into in the background.</summary>
    public static bool Quiet(string folder)
    {
        if (folder.EndsWith("library", StringComparison.OrdinalIgnoreCase) && Packages.Is(folder)) return false; if (folder.StartsWith(Spots.Of("Library"), StringComparison.OrdinalIgnoreCase)) return false;
        if (folder.StartsWith("/Volumes/")) return Opened.ContainsKey(folder) || Opened.ContainsKey(Disk.Parent(folder)); foreach (var a in Asks) if (string.Equals(folder, Spots.Of(a), StringComparison.OrdinalIgnoreCase)) return Opened.ContainsKey(folder); return folder is not ("/" or "/System" or "/Users" or "/private" or "/Volumes") && folder != Spots.Home;
    }
}

/// <summary>Works out folders' sizes, one after the other, for as long as somebody is looking.</summary>
public static class FolderSizes
{
    static readonly ConcurrentDictionary<string, (long At, long Size)> Known = new(StringComparer.Ordinal); static readonly SemaphoreSlim One = new(1);
    public static async Task Fill(IReadOnlyList<Entry> folders, Action<Entry> known, CancellationToken stop)
    {
        var todo = new List<Entry>(); foreach (var f in folders) if (Known.TryGetValue(f.Path, out var k) && k.At == f.To.ModifiedNs) { f.Size = k.Size; known(f); } else if (!f.IsLink && Privacy.Quiet(f.Path)) todo.Add(f); if (todo.Count == 0) return;
        try { await One.WaitAsync(stop); } catch (OperationCanceledException) { return; }
        try { await Task.Run(() => { foreach (var f in todo) { long n = Of(f.Path, stop); if (stop.IsCancellationRequested) return; Known[f.Path] = (f.To.ModifiedNs, n); f.Size = n; known(f); } }, CancellationToken.None); } finally { One.Release(); }
    }
    public static void Forget() => Known.Clear();
    /// <summary>Everything in it, on the same drive; links aren't followed.</summary>
    public static long Of(string folder, CancellationToken stop)
    {
        int dev = Disk.Peek(folder).Dev; long n = 0; var go = new Stack<string>(); go.Push(folder);
        while (go.Count > 0 && !stop.IsCancellationRequested) { var d = go.Pop(); try { foreach (var p in Disk.In(d)) { if (stop.IsCancellationRequested) return n; var s = Disk.Peek(p); if (s.Kind == Kind.File) n += s.Size; else if (s.Kind == Kind.Folder && s.Dev == dev && (d != Spots.Home || Privacy.Quiet(p))) go.Push(p); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } return n;
    }
}
