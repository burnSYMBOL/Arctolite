using System.Text.Json;
using Arctolite.UI.Browser;

namespace Arctolite.Services.Browser;

/// <summary>What lies in the shared file.</summary>
public sealed class SyncBook
{
    public int Version { get; set; } = 1; public List<BrowserData.Entry> Bookmarks { get; set; } = new(); public List<string> Folders { get; set; } = new(); public List<LaterPage> Later { get; set; } = new(); public Dictionary<string, SyncMac> Macs { get; set; } = new();
}
public sealed class SyncMac { public string Name { get; set; } = ""; public DateTime When { get; set; } public List<SyncTab> Tabs { get; set; } = new(); }
public sealed class SyncTab { public string Title { get; set; } = ""; public string Url { get; set; } = ""; }

/// <summary>
/// Bookmarks, the reading list and the open tabs on several Macs, through one file in a folder the user chose (iCloud Drive,
/// a shared folder…). No server, no account. Compared are three states: here, in the file, and how both were after the last
/// time, so what was deleted on one Mac goes on the other too. History and passwords stay out of it.
/// </summary>
static class SyncFile
{
    const string Name = "Arctolite Browser Sync.json"; static string Base => Path.Combine(BrowserEngine.DataDir, "sync-last.json"); static DateTime _seen; static bool _busy, _again; static int _data = -1; static readonly Debouncer Later = new(TimeSpan.FromSeconds(4));
    public static bool On => BrowserEngine.Prefs.SyncFolder.Length > 0; public static string Trouble { get; private set; } = ""; public static DateTime Last { get; private set; } public static SyncBook Now { get; private set; } = new();
    /// <summary>The lists changed because of the other Mac.</summary>
    public static event Action? Came;
    public static void Soon() { if (On) Later.Run(() => _ = Run()); } internal static void Forget() { Later.Cancel(); _seen = default; _data = -1; Now = new(); Trouble = ""; }
    /// <summary>A window came to the front: looks whether the file is newer (one question to the disk, no reading otherwise).</summary>
    public static async Task Look() { if (!On || _busy) return; var f = Path.Combine(BrowserEngine.Prefs.SyncFolder, Name); var at = await Task.Run(() => { try { return File.Exists(f) ? File.GetLastWriteTimeUtc(f) : default; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; } }); if (at != _seen || _data != BrowserData.Shared.Version) await Run(); }

    public static async Task Run()
    {
        if (!On) return; if (_busy) { _again = true; return; } _busy = true; try
        {
            do
            {
                _again = false; var folder = BrowserEngine.Prefs.SyncFolder; var f = Path.Combine(folder, Name); if (BrowserEngine.Prefs.SyncId.Length == 0) { BrowserEngine.Prefs.SyncId = Guid.NewGuid().ToString("N"); BrowserEngine.Save(); } var me = BrowserEngine.Prefs.SyncId; var d = BrowserData.Shared; int v = d.Version; var here = new SyncBook { Bookmarks = [.. d.Bookmarks], Folders = [.. d.Folders], Later = [.. LaterList.Now.Pages.Select(Bare)] }; var tabs = (Session.Gather?.Invoke() ?? Session.Now.Tabs).Where(t => t.Profile.Length == 0 && t.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)).Take(200).Select(t => new SyncTab { Title = t.Title, Url = t.Url }).ToList();
                var (book, why) = await Task.Run((SyncBook?, string) () =>
                {
                    try
                    {
                        if (!Directory.Exists(folder)) return (null, "The folder for syncing isn't there."); SyncBook? there = null, last = null; if (File.Exists(f)) { try { there = JsonSerializer.Deserialize<SyncBook>(File.ReadAllBytes(f)); } catch (JsonException) { return (null, "The file for syncing is damaged. Delete it, and it's made again."); } } else if (File.Exists(Path.Combine(folder, "." + Name + ".icloud"))) return (null, "The file for syncing is still in iCloud. Open its folder in Finder to load it."); try { if (File.Exists(Base)) last = JsonSerializer.Deserialize<SyncBook>(File.ReadAllBytes(Base)); } catch (JsonException) { }
                        if (there is { Version: > 1 }) return (null, "The file for syncing is from a newer version of this browser."); bool fresh = there is null; var m = Merge(here, fresh ? new SyncBook() : Fix(there!), fresh || last is null ? new SyncBook() : Fix(last)); m.Macs = there?.Macs ?? new(); foreach (var old in m.Macs.Where(x => x.Value is null || DateTime.UtcNow - x.Value.When > TimeSpan.FromDays(60)).Select(x => x.Key).ToList()) m.Macs.Remove(old); m.Macs.TryGetValue(me, out var mine); bool same = mine is not null && mine.Tabs.Select(t => t.Url).SequenceEqual(tabs.Select(t => t.Url)); if (!same) m.Macs[me] = new() { Name = Environment.MachineName.Replace(".local", ""), When = DateTime.UtcNow, Tabs = tabs };
                        var bytes = JsonSerializer.SerializeToUtf8Bytes(m); if (fresh || !same || !Same(m, there!)) Storage.Put(f, bytes); Storage.Put(Base, bytes); return ((SyncBook?)m, File.GetLastWriteTimeUtc(f).Ticks.ToString());
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, e.Message); }
                });
                Trouble = book is null ? why : ""; if (book is null) return; _seen = new DateTime(long.Parse(why), DateTimeKind.Utc); Now = book; Last = DateTime.Now; if (d.Version != v) { _again = true; continue; } // (changed meanwhile: once more, with that)
                bool marks = !book.Bookmarks.SequenceEqual(d.Bookmarks) || !book.Folders.SequenceEqual(d.Folders), later = !book.Later.Select(Key).SequenceEqual(LaterList.Now.Pages.Select(Key)); if (marks) { d.Bookmarks = [.. book.Bookmarks]; d.Folders = [.. book.Folders]; d.SaveSoon(); }
                if (later) { var have = LaterList.Once(LaterList.Now.Pages).ToDictionary(p => p.Url); foreach (var gone in have.Values.Where(p => book.Later.All(x => x.Url != p.Url)).ToList()) LaterList.Remove(gone); LaterList.Now.Pages = book.Later.Select(p => { if (have.TryGetValue(p.Url, out var h)) { h.Read = p.Read; h.Title = p.Title; return h; } return Bare(p); }).ToList(); LaterList.Save(); } _data = d.Version; if (marks || later) Came?.Invoke();
            } while (_again);
        }
        finally { _busy = false; }
    }
    static string Key(LaterPage p) => p.Url + "\n" + p.Read; static LaterPage Bare(LaterPage p) => new() { Url = p.Url, Title = p.Title, Added = p.Added, Read = p.Read, Minutes = p.Minutes };
    static bool Same(SyncBook a, SyncBook b) => a.Bookmarks.SequenceEqual(b.Bookmarks) && a.Folders.SequenceEqual(b.Folders) && a.Later.Select(Key).SequenceEqual(b.Later.Select(Key));
    /// <summary>Another program may have written it: only web addresses, nothing missing.</summary>
    static SyncBook Fix(SyncBook b) { static bool Web(string? u) => Uri.TryCreate(u, UriKind.Absolute, out var x) && x.Scheme is "http" or "https"; b.Bookmarks = (b.Bookmarks ?? []).Where(e => Web(e?.Url)).Select(e => e with { Title = e.Title ?? "", Folder = e.Folder ?? "" }).ToList(); b.Folders = (b.Folders ?? []).Where(x => x is { Length: > 0 }).ToList(); b.Later = (b.Later ?? []).Where(p => Web(p?.Url)).Select(p => { p.Title ??= ""; p.Copy = ""; return p; }).DistinctBy(p => p.Url).ToList(); b.Macs ??= new(); return b; }

    /// <summary>What was added, changed or deleted here since the last time, applied to what is in the file.</summary>
    internal static SyncBook Merge(SyncBook here, SyncBook there, SyncBook last)
    {
        static List<T> Join<T>(List<T> here, List<T> there, List<T> last, Func<T, string> id, Func<T, T, bool> same) { var h = First(here); var b = First(last); Dictionary<string, T> First(List<T> l) { var m = new Dictionary<string, T>(StringComparer.Ordinal); foreach (var x in l) m.TryAdd(id(x), x); return m; } var r = new List<T>(); var had = new HashSet<string>(StringComparer.Ordinal); foreach (var x in there) { var k = id(x); if (!had.Add(k) || b.ContainsKey(k) && !h.ContainsKey(k)) continue; r.Add(h.TryGetValue(k, out var mine) && b.TryGetValue(k, out var was) && !same(mine, was) ? mine : x); } int at = 0; foreach (var x in here) { var k = id(x); if (had.Contains(k)) { int i = r.FindIndex(y => id(y) == k); if (i >= 0) at = i + 1; continue; } if (b.TryGetValue(k, out var was) && same(x, was)) continue; /* (deleted there) */ had.Add(k); r.Insert(Math.Min(at++, r.Count), x); } return r; }
        return new() { Bookmarks = Join(here.Bookmarks, there.Bookmarks, last.Bookmarks, e => e.Url, (a, b) => a.Title == b.Title && a.Folder == b.Folder), Folders = Join(here.Folders, there.Folders, last.Folders, f => f, (_, _) => true), Later = Join(here.Later, there.Later, last.Later, p => p.Url, (a, b) => a.Read == b.Read && a.Title == b.Title) };
    }
}
