using System.Text.Json;
using Arctolite.Core.Apps.News;
using Arctolite.Services;

namespace Arctolite.UI.Apps.News;

/// <summary>What one Mac knows: each story's marks and each feed, with when they last changed there.</summary>
public sealed class SyncFile
{
    public Dictionary<string, SyncMark> Marks { get; set; } = new();
    public Dictionary<string, SyncFeed> Feeds { get; set; } = new();
}
/// <summary>B: 1 read, 2 starred, 4 read later. T: when (Unix milliseconds).</summary>
public sealed class SyncMark { public int B { get; set; } public long T { get; set; } }
public sealed class SyncFeed { public string Title { get; set; } = ""; public string? Folder { get; set; } public string? Site { get; set; } public bool Reader { get; set; } public bool Gone { get; set; } public long T { get; set; } }
/// <summary>What's kept on this Mac between two syncs (sync.json).</summary>
public sealed class SyncMemory
{
    /// <summary>This Mac's file in the folder: a random name, so two Macs never write the same one.</summary>
    public string Me { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public SyncFile All { get; set; } = new();
    /// <summary>How the stories and feeds here were at the last sync: what differs was changed by you since.</summary>
    public Dictionary<string, int> Stories { get; set; } = new();
    public Dictionary<string, string> Feeds { get; set; } = new();
}

/// <summary>
/// Keeps feeds and read, star and later marks the same on several Macs through a folder they share (iCloud Drive, a
/// disk, a NAS). Every Mac writes one small file of its own and reads the others', so there's nothing to fight over;
/// for each mark the newest change counts. No server and no account. Runs only after something changed, when a
/// refresh ends, and when you come back to the window and another Mac's file is newer.
/// </summary>
public sealed class NewsSync(NewsStore store)
{
    const string FileStart = "Arctolite News sync ";
    static readonly JsonSerializerOptions Small = new(AppHost.Json) { WriteIndented = false };
    SyncMemory? _m; bool _running, _again; string? _seen;
    SyncMemory M => _m ??= AppHost.Load<SyncMemory>(NewsApp.Info, "sync.json");
    public string? Folder => store.Settings.SyncFolder;
    public string? Problem { get; private set; }
    public DateTime? Last { get; private set; }
    public event Action? Done;

    static int Bits(Article a) => (a.Read ? 1 : 0) | (a.Starred ? 2 : 0) | (a.ReadLater ? 4 : 0);
    static string Face(Subscription f) => f.Title + "\n" + f.Folder + "\n" + f.ReaderByDefault;
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    string MyFile => FileStart + M.Me + ".json";

    /// <summary>Another Mac wrote since the last look.</summary>
    static string Stamp(string folder, string mine) { try { return string.Join("|", Directory.EnumerateFiles(folder, FileStart + "*.json").Where(f => Path.GetFileName(f) != mine).Order().Select(f => Path.GetFileName(f) + File.GetLastWriteTimeUtc(f).Ticks)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "?"; } }
    public async Task LookIfNewer() { if (Folder is not { } f || _running) return; var mine = MyFile; if (await Task.Run(() => Stamp(f, mine)) != _seen) await Run(); }

    /// <summary>Writes down what changed here since last time, and which feeds are new here.</summary>
    void Note(HashSet<string> fresh)
    {
        var now = Now; var all = M.All;
        foreach (var a in store.AllArticles)
        {
            int b = Bits(a); if (M.Stories.TryGetValue(a.Id, out var was) ? was == b : b == 0 || all.Marks.ContainsKey(a.Id)) continue;
            all.Marks[a.Id] = new SyncMark { B = b, T = now };
        }
        var here = store.Feeds.Where(f => !f.IsLocal).ToList();
        foreach (var f in here)
        {
            if (M.Feeds.TryGetValue(f.Url, out var was) && was == Face(f)) continue; if (was is null) fresh.Add(f.Url);
            all.Feeds[f.Url] = new SyncFeed { Title = f.Title, Folder = f.Folder, Site = f.SiteUrl, Reader = f.ReaderByDefault, T = now };
        }
        var urls = here.Select(f => f.Url).ToHashSet();
        foreach (var gone in M.Feeds.Keys.Where(u => !urls.Contains(u))) if (all.Feeds.TryGetValue(gone, out var g) && !g.Gone) all.Feeds[gone] = new SyncFeed { Title = g.Title, Gone = true, T = now };
        Remember();
    }
    void Remember() { M.Stories = store.AllArticles.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => Bits(g.First())); M.Feeds = store.Feeds.Where(f => !f.IsLocal).GroupBy(f => f.Url).ToDictionary(g => g.Key, g => Face(g.First())); }

    static bool Newer(SyncMark mine, SyncMark theirs) => theirs.T > mine.T || theirs.T == mine.T && theirs.B > mine.B;
    static bool Same(SyncFeed a, SyncFeed b) => a.T == b.T && a.Gone == b.Gone && a.Folder == b.Folder && a.Title == b.Title && a.Reader == b.Reader;

    /// <summary>Takes over what's newer in the others' files.</summary>
    internal static void Merge(SyncFile mine, SyncFile theirs, HashSet<string> fresh)
    {
        foreach (var (id, m) in theirs.Marks) if (m is not null && (!mine.Marks.TryGetValue(id, out var h) || Newer(h, m))) mine.Marks[id] = m;
        // A feed that's just new on this Mac (the first time two Macs meet): the one that was there already counts.
        foreach (var (url, f) in theirs.Feeds) if (f is not null && (!mine.Feeds.TryGetValue(url, out var h) || f.T > h.T || fresh.Contains(url) && !f.Gone && !Same(f, h))) { mine.Feeds[url] = f; fresh.Remove(url); }
    }

    /// <summary>One round: note, read the others, take over, write. Returns false when the folder can't be used.</summary>
    public async Task<bool> Run()
    {
        if (Folder is not { } folder) return false; if (_running) { _again = true; return true; }
        _running = true; _again = false;
        try
        {
            await store.Loaded; var fresh = new HashSet<string>(); Note(fresh); var mine = MyFile; var all = Copy(M.All); string seen = "";
            var news = await Task.Run(() =>
            {
                if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("The folder “" + Path.GetFileName(folder) + "” isn't there.");
                seen = Stamp(folder, mine);
                foreach (var f in Directory.EnumerateFiles(folder, FileStart + "*.json"))
                {
                    if (Path.GetFileName(f) == mine) continue;
                    try { if (new FileInfo(f).Length < 60_000_000 && JsonSerializer.Deserialize<SyncFile>(File.ReadAllBytes(f), AppHost.Json) is { } other) Merge(all, other, fresh); }
                    catch (JsonException e) { Log.Info("News sync: a file is unfinished: " + e.Message); } // still arriving: next time
                }
                long old = DateTimeOffset.UtcNow.AddDays(-200).ToUnixTimeMilliseconds(); foreach (var k in all.Marks.Where(m => m.Value.T < old && m.Value.B is 0 or 1).Select(m => m.Key).ToList()) all.Marks.Remove(k); foreach (var k in all.Feeds.Where(m => m.Value.Gone && m.Value.T < old - 165L * 86_400_000).Select(m => m.Key).ToList()) all.Feeds.Remove(k);
                return all;
            });
            // Back on the UI thread. What you changed meanwhile counts as the newest.
            M.All = news; Note(fresh); bool changed = false;
            foreach (var a in store.AllArticles)
            {
                if (!news.Marks.TryGetValue(a.Id, out var m) || Bits(a) == m.B) continue;
                (a.Read, a.Starred, a.ReadLater) = ((m.B & 1) != 0, (m.B & 2) != 0, (m.B & 4) != 0); store.MarkDirty(a.FeedId); changed = true;
            }
            var added = new List<Subscription>();
            foreach (var (url, f) in news.Feeds.OrderBy(x => x.Value.T))
            {
                var here = store.FindByUrl(url);
                if (f.Gone) { if (here is not null && !fresh.Contains(url)) { store.Remove(here); changed = true; } continue; }
                if (here is null) { if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) continue; here = store.Add(url, f.Title, f.Folder, null); here.SiteUrl = f.Site; added.Add(here); }
                else if (Face(here) == f.Title + "\n" + f.Folder + "\n" + f.Reader) continue;
                (here.Title, here.Folder, here.ReaderByDefault) = (f.Title, f.Folder, f.Reader); store.MarkDirty(feeds: true); changed = true;
            }
            Remember(); await Write(folder);
            _seen = seen; Problem = null; Last = DateTime.Now; if (changed) store.Tell(); if (added.Count > 0) _ = store.Refresh(added); Done?.Invoke(); return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = e is UnauthorizedAccessException ? "News may not write in that folder." : e.Message; Log.Info("News sync: " + e.GetType().Name); Done?.Invoke(); return false; }
        finally { _running = false; if (_again) { _again = false; store.SyncSoon(); } }
    }

    static SyncFile Copy(SyncFile f) => new() { Marks = new(f.Marks), Feeds = new(f.Feeds) };
    string? _wrote;
    async Task Write(string folder)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(M.All, Small); var sum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)); AppHost.Save(NewsApp.Info, M, "sync.json"); var to = Path.Combine(folder, MyFile);
        await Task.Run(() => { if (sum != _wrote || !File.Exists(to)) Storage.Put(to, bytes); }); _wrote = sum;
    }

    /// <summary>The window closes: what changed here goes out, without waiting for anything else.</summary>
    public void Leave()
    {
        if (Folder is not { } folder || !store.Loaded.IsCompleted || _running) return;
        try { Note([]); AppHost.Save(NewsApp.Info, M, "sync.json"); if (Directory.Exists(folder)) Storage.Put(Path.Combine(folder, MyFile), JsonSerializer.SerializeToUtf8Bytes(M.All, Small)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("News sync: " + e.GetType().Name); }
    }
    /// <summary>Another folder, or none: starts anew there (your feeds and marks stay as they are).</summary>
    public void Use(string? folder) { store.Settings.SyncFolder = folder; _seen = null; _wrote = null; Problem = null; Last = null; store.MarkDirty(settings: true); }
}
