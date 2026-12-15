using System.Windows.Media;
using Arctolite.Core.Files;

namespace Arctolite.Services;

/// <summary>
/// Finder-style colour tags for Arctolite Files.
///
/// Where they're kept: a small JSON map (path → tags) in %LOCALAPPDATA%\Arctolite\Files\tags.json, shared by
/// Arctolite Launch's built-in Files and the Arctolite Files app. The app updates the map itself when you rename or
/// move something in Arctolite Files. Optionally (on by default) each tagged file or folder also carries its tags in an
/// NTFS alternate data stream named "Arctolite.Tags": streams travel with the file when another app moves or renames
/// it on the same drive (and when it's copied between NTFS drives), so when Arctolite Files opens a folder it picks up
/// tags from streams it doesn't have in the map yet. Writing a stream would change the file's "date modified", so the
/// old date is put back afterwards. Read-only files, FAT/exFAT drives and network shares simply don't get a stream.
/// </summary>
public static class FileTags
{
    public const string StreamName = ":Arctolite.Tags";
    public static readonly string[] ColorHex = { "#FFFF453A", "#FFFF9F0A", "#FFFFD60A", "#FF30D158", "#FF0A84FF", "#FFBF5AF2", "#FF8E8E93" };
    static readonly SolidColorBrush[] Brushes_ = ColorHex.Select(h => { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)); b.Freeze(); return b; }).ToArray();
    public static SolidColorBrush Brush(int tag) => Brushes_[Math.Clamp(tag, 0, Brushes_.Length - 1)];

    public static string DataDir { get; } = Path.Combine(Storage.AppsRoot, "Files");
    static string FilePath => Path.Combine(DataDir, "tags.json");

    static readonly object Gate = new();
    static TagMap? _map;
    static System.Threading.Timer? _saveTimer;

    /// <summary>Also write tags into NTFS streams (Arctolite Files sets this from its settings).</summary>
    public static bool UseStreams { get; set; } = true;

    /// <summary>Tags changed through <see cref="Set"/> (raised on the thread that changed them: the UI thread).</summary>
    public static event Action? Changed;

    static TagMap Map
    {
        get
        {
            if (_map is not null) return _map;
            string? json = null;
            try { if (File.Exists(FilePath)) json = File.ReadAllText(FilePath); } catch (Exception ex) { Log.Warn("Tags: " + ex.Message); }
            return _map = TagMap.FromJson(json);
        }
    }

    public static int Get(string path) { lock (Gate) return Map.Get(path); }

    public static IEnumerable<int> Tags(int bits) => Enumerable.Range(0, TagMap.Count).Where(i => (bits & (1 << i)) != 0);

    /// <summary>Turns one tag on or off for several items.</summary>
    public static void Set(IEnumerable<string> paths, int tag, bool on)
    {
        var changed = new List<(string path, int tags)>();
        lock (Gate)
        {
            foreach (var p in paths)
            {
                int now = Map.Get(p), next = on ? now | (1 << tag) : now & ~(1 << tag);
                if (Map.Set(p, next)) changed.Add((p, next));
            }
        }
        if (changed.Count == 0) return;
        SaveSoon();
        if (UseStreams) _ = Task.Run(() => { foreach (var (p, t) in changed) WriteStream(p, t); });
        Changed?.Invoke();
    }

    /// <summary>Things moved or renamed in the app: their tags (and those of anything inside) go with them.</summary>
    public static void Moved(IEnumerable<(string from, string to)> pairs)
    {
        bool any = false;
        lock (Gate) foreach (var (f, t) in pairs) any |= Map.Remap(f, t);
        if (any) SaveSoon();
    }

    /// <summary>Things copied in the app: the copies get the same tags.</summary>
    public static void Copied(IEnumerable<(string from, string to)> pairs)
    {
        bool any = false;
        lock (Gate) foreach (var (f, t) in pairs) any |= Map.CopyTo(f, t);
        if (any) SaveSoon();
    }

    /// <summary>A copy of every tagged path and its tag bits (for smart folders).</summary>
    public static Dictionary<string, int> Snapshot()
    {
        lock (Gate) return new Dictionary<string, int>(Map.All, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Every existing item with a tag (checks the disk: call it in the background).</summary>
    public static List<string> PathsWith(int tag)
    {
        List<string> list;
        lock (Gate) list = Map.PathsWith(tag).ToList();
        return list.Where(p => { try { return File.Exists(p) || Directory.Exists(p); } catch { return false; } }).ToList();
    }

    /// <summary>
    /// Picks up tags kept in NTFS streams for items the map doesn't know (moved or renamed by another app).
    /// Background only. True when something new was found.
    /// </summary>
    public static bool AdoptFromStreams(IReadOnlyList<string> paths, string folder, CancellationToken ct)
    {
        if (!UseStreams || paths.Count == 0 || paths.Count > 3000 || !IsNtfs(folder)) return false;
        bool any = false;
        foreach (var p in paths)
        {
            if (ct.IsCancellationRequested) return any;
            lock (Gate) if (Map.Get(p) != 0) continue;
            int t = ReadStream(p);
            if (t <= 0) continue;
            lock (Gate) any |= Map.Set(p, t);
        }
        if (any) SaveSoon();
        return any;
    }

    static readonly Dictionary<string, bool> NtfsRoots = new(StringComparer.OrdinalIgnoreCase);
    static bool IsNtfs(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(folder);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            lock (NtfsRoots)
            {
                if (NtfsRoots.TryGetValue(root, out var yes)) return yes;
                var d = new DriveInfo(root);
                return NtfsRoots[root] = d.DriveType == DriveType.Fixed && string.Equals(d.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch { return false; }
    }

    static int ReadStream(string path)
    {
        try
        {
            using var fs = new FileStream(path + StreamName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length > 256) return 0;
            using var r = new StreamReader(fs);
            return TagMap.FromText(r.ReadToEnd());
        }
        catch { return 0; }
    }

    static void WriteStream(string path, int tags)
    {
        try
        {
            if (!IsNtfs(Path.GetDirectoryName(path) ?? path)) return;
            bool dir = Directory.Exists(path);
            if (!dir && !File.Exists(path)) return;
            if (!dir && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0) return;
            var when = dir ? Directory.GetLastWriteTimeUtc(path) : File.GetLastWriteTimeUtc(path);
            if (tags == 0) File.Delete(path + StreamName);
            else File.WriteAllText(path + StreamName, TagMap.ToText(tags));
            if (dir) Directory.SetLastWriteTimeUtc(path, when); else File.SetLastWriteTimeUtc(path, when);
        }
        catch (Exception ex) { Log.Info("Tag stream: " + ex.Message); }
    }

    static void SaveSoon()
    {
        lock (Gate)
        {
            _saveTimer ??= new System.Threading.Timer(_ => Save(), null, Timeout.Infinite, Timeout.Infinite);
            _saveTimer.Change(600, Timeout.Infinite);
        }
    }

    /// <summary>Writes the map now (also called when the app closes).</summary>
    public static void Save()
    {
        string json;
        lock (Gate) { if (_map is null) return; json = _map.ToJson(); }
        try
        {
            Directory.CreateDirectory(DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) { Log.Warn("Tags: " + ex.Message); }
    }
}
