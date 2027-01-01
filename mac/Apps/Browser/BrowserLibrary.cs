using System.IO;
using Arctolite.Core.Apps.Browser;

namespace Arctolite.Services.Browser;

/// <summary>
/// Bookmark folders, imports and history helpers on top of <see cref="BrowserData"/> (which stays the one file on
/// disk). Folder "" is Favorites — the bookmarks bar and the start page; others are paths joined with " / ".
/// Everything here runs on the UI thread except the file reading in <see cref="ImportAsync"/>.
/// </summary>
public static class BrowserLibrary
{
    public const string Favorites = "";
    static BrowserData D => BrowserData.Shared;

    /// <summary>Repairs folder names after loading (null from hand-edited files) and lists every used folder.</summary>
    public static void Normalize()
    {
        D.Folders ??= new();
        for (int i = 0; i < D.Bookmarks.Count; i++)
            if (D.Bookmarks[i].Folder is null) D.Bookmarks[i] = D.Bookmarks[i] with { Folder = "" };
        foreach (var f in D.Bookmarks.Select(b => b.Folder).Where(f => f.Length > 0).Distinct().ToList())
            EnsureFolder(f);
    }

    /// <summary>Every folder (parents before children), Favorites not included.</summary>
    public static List<string> Folders() { Normalize(); return D.Folders.ToList(); }

    public static string FolderName(string folder) => folder.Length == 0 ? "Favorites" : folder.Split(BookmarkImport.FolderSep)[^1];

    public static void EnsureFolder(string folder)
    {
        if (folder.Length == 0) return;
        var parts = folder.Split(BookmarkImport.FolderSep);
        for (int i = 1; i <= parts.Length; i++)
        {
            var p = string.Join(BookmarkImport.FolderSep, parts.Take(i));
            if (!D.Folders.Contains(p)) D.Folders.Add(p);
        }
    }

    public static BrowserData.Entry? Find(string url) => D.Bookmarks.FirstOrDefault(b => b.Url == url);

    public static void Add(string title, string url, string folder)
    {
        D.Bookmarks.RemoveAll(b => b.Url == url);
        EnsureFolder(folder);
        D.Bookmarks.Add(new BrowserData.Entry(string.IsNullOrWhiteSpace(title) ? url : title.Trim(), url, DateTime.Now) { Folder = folder });
        D.SaveSoon();
    }

    public static void Remove(string url) { D.Bookmarks.RemoveAll(b => b.Url == url); D.SaveSoon(); }

    public static void Update(BrowserData.Entry e, string title, string url, string folder)
    {
        int i = D.Bookmarks.IndexOf(e);
        if (i < 0) return;
        EnsureFolder(folder);
        D.Bookmarks[i] = e with { Title = string.IsNullOrWhiteSpace(title) ? url : title.Trim(), Url = url, Folder = folder };
        D.SaveSoon();
    }

    /// <summary>Moves a bookmark one place up or down among its folder's bookmarks.</summary>
    public static void Move(BrowserData.Entry e, int by)
    {
        var same = D.Bookmarks.Where(b => b.Folder == e.Folder).ToList();
        int i = same.IndexOf(e), j = i + by;
        if (i < 0 || j < 0 || j >= same.Count) return;
        int a = D.Bookmarks.IndexOf(e), b = D.Bookmarks.IndexOf(same[j]);
        (D.Bookmarks[a], D.Bookmarks[b]) = (D.Bookmarks[b], D.Bookmarks[a]);
        D.SaveSoon();
    }

    /// <summary>Puts a bookmark just before another (drag and drop), taking the other's folder.</summary>
    public static void MoveBefore(BrowserData.Entry e, BrowserData.Entry target)
    {
        if (e == target) return;
        D.Bookmarks.Remove(e);
        int t = D.Bookmarks.IndexOf(target);
        var moved = e with { Folder = target.Folder };
        if (t < 0) D.Bookmarks.Add(moved); else D.Bookmarks.Insert(t, moved);
        D.SaveSoon();
    }

    public static void RenameFolder(string folder, string newName)
    {
        newName = BookmarkImport.Clean(newName);
        var parent = folder.Contains(BookmarkImport.FolderSep) ? folder[..folder.LastIndexOf(BookmarkImport.FolderSep, StringComparison.Ordinal)] : "";
        var to = BookmarkImport.Join(parent, newName);
        string Map(string f) => f == folder ? to : f.StartsWith(folder + BookmarkImport.FolderSep, StringComparison.Ordinal) ? to + f[folder.Length..] : f;
        for (int i = 0; i < D.Bookmarks.Count; i++) D.Bookmarks[i] = D.Bookmarks[i] with { Folder = Map(D.Bookmarks[i].Folder) };
        D.Folders = D.Folders.Select(Map).Distinct().ToList();
        D.SaveSoon();
    }

    /// <summary>Deletes a folder, its subfolders and their bookmarks.</summary>
    public static int DeleteFolder(string folder)
    {
        bool In(string f) => f == folder || f.StartsWith(folder + BookmarkImport.FolderSep, StringComparison.Ordinal);
        int n = D.Bookmarks.RemoveAll(b => In(b.Folder));
        D.Folders.RemoveAll(In);
        D.SaveSoon();
        return n;
    }

    public static IEnumerable<ImportedBookmark> AsImported() => D.Bookmarks.Select(b => new ImportedBookmark(b.Title, b.Url, b.Folder ?? "", b.When));

    /// <summary>Adds imported bookmarks (skipping ones already there) and history; returns how many of each.</summary>
    public static (int bookmarks, int visits) Apply(IReadOnlyList<ImportedBookmark> bookmarks, IReadOnlyList<ImportedVisit> visits, string intoFolder)
    {
        var fresh = BookmarkImport.NewOnes(AsImported(), bookmarks, intoFolder);
        foreach (var b in fresh)
        {
            EnsureFolder(b.Folder);
            D.Bookmarks.Add(new BrowserData.Entry(b.Title, b.Url, b.Added == default ? DateTime.Now : b.Added) { Folder = b.Folder });
        }
        int added = 0;
        if (visits.Count > 0)
        {
            var have = new HashSet<string>(D.History.Select(h => h.Url));
            // Older first, so history stays in time order; one entry per page (its last visit).
            var add = visits.Where(v => !have.Contains(v.Url) && v.LastVisit != default).OrderBy(v => v.LastVisit)
                .Select(v => new BrowserData.Entry(v.Title, v.Url, v.LastVisit)).ToList();
            added = add.Count;
            D.History.AddRange(add);
            D.History.Sort((a, b) => a.When.CompareTo(b.When));
            if (D.History.Count > 3000) D.History.RemoveRange(0, D.History.Count - 3000);
        }
        D.SaveSoon();
        return (fresh.Count, added);
    }

    /// <summary>Reads another browser's profile on a background thread.</summary>
    public static Task<(List<ImportedBookmark> bookmarks, List<ImportedVisit> visits)> ReadProfileAsync(BrowserProfileSource p, bool bookmarks, bool history) => Task.Run(() =>
    {
        var b = new List<ImportedBookmark>();
        var v = new List<ImportedVisit>();
        if (p.Firefox)
        {
            if (bookmarks && p.BookmarksFile is not null) b = BookmarkImport.ReadFirefoxBookmarks(p.BookmarksFile);
            if (history && p.HistoryFile is not null) v = BookmarkImport.ReadFirefoxHistory(p.HistoryFile);
        }
        else
        {
            if (bookmarks && p.BookmarksFile is not null) b = BookmarkImport.ReadChromeBookmarks(p.BookmarksFile);
            if (history && p.HistoryFile is not null) v = BookmarkImport.ReadChromeHistory(p.HistoryFile);
        }
        return (b, v);
    });

    /// <summary>For the checks: another folder than ~/Library/Application Support.</summary>
    internal static string? ProfilesRoot { get; set; }
    /// <summary>
    /// The other browsers' profiles on this Mac. Core knows them by their folders on Windows; on the Mac they are elsewhere
    /// but look the same inside. (Safari's are closed to other apps: export its bookmarks from its File menu.)
    /// </summary>
    public static Task<List<BrowserProfileSource>> FindProfilesAsync() => Task.Run(() =>
    {
        var root = ProfilesRoot ?? (Environment.GetEnvironmentVariable("ARCTOLITE_HOME") is { Length: > 0 } || MacApp.Headless ? null : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)); var found = new List<BrowserProfileSource>(); if (root is null) return found;
        foreach (var (name, dir) in new[] { ("Google Chrome", "Google/Chrome"), ("Microsoft Edge", "Microsoft Edge"), ("Brave", "BraveSoftware/Brave-Browser"), ("Vivaldi", "Vivaldi"), ("Opera", "com.operasoftware.Opera"), ("Arc", "Arc/User Data") })
            try
            {
                var at = Path.Combine(root, dir); if (!Directory.Exists(at)) continue; var names = BookmarkImport.ProfileNames(Path.Combine(at, "Local State"));
                foreach (var p in new[] { at }.Concat(Directory.GetDirectories(at).Where(d => Path.GetFileName(d) is "Default" || Path.GetFileName(d).StartsWith("Profile ", StringComparison.Ordinal)).Order(StringComparer.Ordinal)))
                { string bm = Path.Combine(p, "Bookmarks"), hi = Path.Combine(p, "History"), key = Path.GetFileName(p); if (!File.Exists(bm) && !File.Exists(hi)) continue; found.Add(new(name, names.TryGetValue(key, out var n) && n.Length > 0 ? n : p == at ? "Default" : key, p, File.Exists(bm) ? bm : null, File.Exists(hi) ? hi : null, false)); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Profiles: " + e.Message); }
        try { var ff = Path.Combine(root, "Firefox", "Profiles"); if (Directory.Exists(ff)) foreach (var p in Directory.GetDirectories(ff).Order(StringComparer.Ordinal)) { var places = Path.Combine(p, "places.sqlite"); if (!File.Exists(places)) continue; var key = Path.GetFileName(p); int dot = key.IndexOf('.'); found.Add(new("Firefox", dot >= 0 ? key[(dot + 1)..] : key, p, places, places, true)); } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("Profiles: " + e.Message); }
        return found;
    });

    /// <summary>Candidates for the address bar: history tallied per page, bookmarks.</summary>
    public static List<OmniCandidate> Candidates(string profile = "")
    {
        var tally = BrowsingHistory.Tally(D.HistoryOf(profile), h => h.Url, h => h.Title, h => h.When);
        var marked = new HashSet<string>(D.Bookmarks.Select(b => b.Url));
        var list = tally.Select(kv => new OmniCandidate(kv.Value.title, kv.Key, kv.Value.visits, kv.Value.last, marked.Contains(kv.Key))).ToList();
        foreach (var b in D.Bookmarks.Where(b => !tally.ContainsKey(b.Url))) list.Add(new OmniCandidate(b.Title, b.Url, 0, b.When, true));
        return list;
    }

    public static Task WriteHtmlAsync(string path) { var html = BookmarkImport.ExportNetscapeHtml(AsImported().ToList()); return File.WriteAllTextAsync(path, html); }
}
