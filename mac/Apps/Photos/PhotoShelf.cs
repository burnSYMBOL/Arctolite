using System.Text.Json;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Photos;

/// <summary>An album of your own: a list of photos, which stay where they are.</summary>
public sealed class PhotoAlbum { public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10]; public string Name { get; set; } = "Album"; public List<string> Photos { get; set; } = []; }

/// <summary>Your own order of things: albums, tags and captions (shelf.json). Pictures are named by where they are; moving one takes them along, inside the app and in Finder (<see cref="PhotoMarks"/>).</summary>
public sealed class PhotoShelf
{
    public List<PhotoAlbum> Albums { get; set; } = [];
    public Dictionary<string, List<string>> Tags { get; set; } = [];
    public Dictionary<string, string> Captions { get; set; } = [];

    /// <summary>Photos put away: only in the Hidden album.</summary>
    public HashSet<string> Hidden { get; set; } = [];
    /// <summary>Dates set by hand (ticks). Only here: the file isn't changed.</summary>
    public Dictionary<string, long> Dates { get; set; } = [];

    /// <summary>Stars, 1 to 5.</summary>
    public Dictionary<string, int> Ratings { get; set; } = [];

    static readonly SharedFile<PhotoShelf> File_ = new(PhotosApp.Info, "shelf.json", s => { s.Albums ??= []; s.Tags ??= []; s.Captions ??= []; s.Hidden ??= []; s.Dates ??= []; s.Ratings ??= []; foreach (var p in s.Ratings.Where(r => r.Value is < 1 or > 5).Select(r => r.Key).ToList()) s.Ratings.Remove(p); s.Albums.RemoveAll(a => a is null); foreach (var a in s.Albums) { a.Photos ??= []; a.Name ??= "Album"; } });
    public static PhotoShelf Now => File_.Value; public static void Save() { File_.Save(); Saved?.Invoke(); }
    /// <summary>Something about a photo was kept.</summary>
    public static event Action? Saved;
    public static int Stars(string path) => Now.Ratings.GetValueOrDefault(path);
    public static PhotoAlbum? Album(string key) => key.Length > 1 && key[0] == '+' ? Now.Albums.FirstOrDefault(a => a.Id == key[1..]) : null;

    /// <summary>Photos have other paths now: everything goes along, all at once (two may have swapped their names). What the new path already had stays.</summary>
    public static void Moved(IReadOnlyList<(string From, string To)> moves)
    {
        bool any = false; var to = new Dictionary<string, string>(StringComparer.Ordinal); foreach (var (a, b) in moves) to[a] = b;
        void Map<V>(Dictionary<string, V> d, Func<V, V, V>? both = null) { var had = new List<(string To, V V)>(); foreach (var (a, b) in to) if (d.Remove(a, out var v)) had.Add((b, v)); foreach (var (b, v) in had) { d[b] = d.TryGetValue(b, out var own) ? both is null ? own : both(own, v) : v; any = true; } }
        foreach (var l in Now.Albums) { bool mine = false; for (int i = 0; i < l.Photos.Count; i++) if (to.TryGetValue(l.Photos[i], out var b)) { l.Photos[i] = b; mine = any = true; } if (mine) l.Photos = l.Photos.Distinct(StringComparer.Ordinal).ToList(); }
        Map(Now.Tags, (a, b) => a.Concat(b).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList()); Map(Now.Captions); Map(Now.Dates); Map(Now.Ratings); var put = to.Where(m => Now.Hidden.Remove(m.Key)).Select(m => m.Value).ToList(); if (put.Count > 0) { Now.Hidden.UnionWith(put); any = true; } if (any) Save();
    }
    public static int Add(PhotoAlbum a, IEnumerable<PhotoItem> items) { var had = a.Photos.ToHashSet(StringComparer.Ordinal); int n = 0; foreach (var i in items) if (had.Add(i.Path)) { a.Photos.Add(i.Path); n++; } Save(); return n; }
    public static IReadOnlyList<string> TagsOf(string path) => Now.Tags.TryGetValue(path, out var t) ? t : [];
    public static void SetTags(string path, IEnumerable<string> tags) { var l = tags.Select(t => t.Trim().TrimStart('#')).Where(t => t.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList(); if (l.Count == 0) Now.Tags.Remove(path); else Now.Tags[path] = l; }
    public static List<(string Tag, int Count)> AllTags() => Now.Tags.Values.SelectMany(t => t).GroupBy(t => t, StringComparer.CurrentCultureIgnoreCase).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ToList();
}

/// <summary>What Apple's Photos app knows about its library, read through PhotoKit once the user allowed it: dates, hearts, albums, and which photos are only in iCloud. Nothing is ever changed there.</summary>
public sealed class AppleLists
{
    public sealed record One(string Id, DateTime At, bool Favorite, bool Video, double? Lat, double? Lon);
    public Dictionary<string, One> All { get; } = new(StringComparer.OrdinalIgnoreCase); public List<(string Name, HashSet<string> Ids)> Albums { get; } = [];
    /// <summary>The last read lists; null: not allowed or not wanted.</summary>
    public static AppleLists? Now { get; private set; }
    /// <summary>The checks' own library (the text macOS would give, and pictures by their name).</summary>
    internal static string? StandIn; internal static Func<string, byte[]?>? SmallStandIn; internal static Func<string, string, string?>? FetchStandIn;
    public static bool Allowed => StandIn is not null || !Mac.Quiet && Ph.ph_apple_leave() == 1; public static bool NotAsked => StandIn is null && !Mac.Quiet && Ph.ph_apple_leave() == 0;
    /// <summary>The folder for originals fetched from iCloud. Named like a library, so that everything treats them as Apple Photos' own: looked at, never changed.</summary>
    public static string Fetched => Path.Combine(AppHost.DataDir(PhotosApp.Info), "From iCloud.photoslibrary", "originals");

    /// <summary>A file of the library as Photos names it: "A1B2….HEIC" → "A1B2…".</summary>
    public static string? IdOf(string path) { if (!PhotoLibrary.IsInPackage(path)) return null; var n = Path.GetFileNameWithoutExtension(path); int cut = n.IndexOf('_'); return cut > 0 ? n[..cut] : n; }

    public static void Forget() => Now = null;
    public static void Read()
    {
        if (!Allowed) { Now = null; return; } var s = StandIn ?? Ph.AppleLists(); if (s is null) { Now = null; return; }
        try
        {
            using var j = JsonDocument.Parse(s); var l = new AppleLists(); static double? N(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? v.GetDouble() : null;
            foreach (var e in j.RootElement.GetProperty("all").EnumerateArray()) { var id = e.GetProperty("id").GetString() ?? ""; l.All[id] = new(id, DateTimeOffset.FromUnixTimeMilliseconds((long)((N(e, "at") ?? 0) * 1000)).LocalDateTime, e.TryGetProperty("fav", out _), e.TryGetProperty("video", out _), N(e, "lat"), N(e, "lon")); }
            foreach (var a in j.RootElement.GetProperty("albums").EnumerateArray()) l.Albums.Add((a.GetProperty("name").GetString() ?? "Album", a.GetProperty("ids").EnumerateArray().Select(i => i.GetString() ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase))); Now = l;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { Log.Warn("Photos library: " + e.GetType().Name); Now = null; }
    }

    /// <summary>The scanned library with Photos' own dates, plus the photos that are only in iCloud, plus the edited version where Photos keeps one.</summary>
    public static List<PhotoItem> Join(List<PhotoItem> items, string library)
    {
        if (Now is not { } l) return items; var here = new HashSet<string>(StringComparer.OrdinalIgnoreCase); for (int i = 0; i < items.Count; i++) if (IdOf(items[i].Path) is { } id) { here.Add(id); if (l.All.TryGetValue(id, out var o)) items[i] = items[i].On(o.At); }
        foreach (var o in l.All.Values) if (!here.Contains(o.Id) && o.Id.Length > 0) items.Add(new PhotoItem { Path = Path.Combine(library, "originals", o.Id[..1], o.Id + (o.Video ? ".mov" : ".heic")), Date = o.At, IsVideo = o.Video, InCloud = true, Stamp = o.At.Ticks });
        return items;
    }
    public static byte[]? Small(string path, int px) => IdOf(path) is not { } id ? null : SmallStandIn is { } s ? s(id) : Allowed ? Ph.AppleSmall(id, px) : null;
    /// <summary>Gets an original from iCloud into <see cref="Fetched"/>. Waits.</summary>
    public static string? Fetch(string path) { if (IdOf(path) is not { } id) return null; var dir = Path.Combine(Fetched, id[..1]); Directory.CreateDirectory(dir); var n = FetchStandIn is { } s ? s(id, dir) : Allowed ? Ph.AppleFetch(id, dir) : null; return n is null ? null : Path.Combine(dir, n); }
}
