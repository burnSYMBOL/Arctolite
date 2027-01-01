using System.Security.Cryptography;
using Arctolite.Core.Apps.Photos;
using Arctolite.Services;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Photos;

/// <summary>What a photo's file looked like when it was last seen, so that it is known again under another name or in another folder.</summary>
public sealed class PhotoMark
{
    public long Bytes { get; set; } public long Changed { get; set; } public long Born { get; set; }
    /// <summary>macOS' own number of the file: it stays when the file is renamed or moved on the same disk.</summary>
    public ulong File { get; set; }
    /// <summary>A checksum of what's in it (of three parts of it when it's big); null until it was read.</summary>
    public string? Hash { get; set; }
    /// <summary>The kept edit's stamp (0: none).</summary>
    public long Edit { get; set; }
    /// <summary>An original is kept for "Revert to original".</summary>
    public bool Kept { get; set; }
}

/// <summary>
/// Hearts, tags, albums, edits… are kept by a photo's path. This finds the photo again after it was renamed or moved in
/// Finder (marks.json): first by macOS' file number and the file's birthday, which is certain, else (another disk) by size
/// and contents among the files that are new here. Between two equal ones it never picks.
/// </summary>
public static class PhotoMarks
{
    public sealed class Saved { public Dictionary<string, PhotoMark> All { get; set; } = []; }
    static readonly SharedFile<Saved> File_ = new(PhotosApp.Info, "marks.json", s => { s.All ??= []; foreach (var p in s.All.Where(m => m.Value is null).Select(m => m.Key).ToList()) s.All.Remove(p); });
    public static Dictionary<string, PhotoMark> Now => File_.Value.All;
    /// <summary>Takes these marks on (UI thread) and writes them down when something is new.</summary>
    public static void Take(Dictionary<string, PhotoMark> marks, bool all)
    {
        static bool Same(PhotoMark a, PhotoMark b) => a.File == b.File && a.Bytes == b.Bytes && a.Changed == b.Changed && a.Born == b.Born && a.Hash == b.Hash && a.Edit == b.Edit && a.Kept == b.Kept;
        bool any = false; if (all) foreach (var p in Now.Keys.Where(p => !marks.ContainsKey(p)).ToList()) any |= Now.Remove(p); foreach (var (p, m) in marks) if (!Now.TryGetValue(p, out var had) || !Same(had, m)) { Now[p] = m; any = true; } if (any) File_.Save();
    }

    /// <summary>A photo's edit was kept, taken back or saved into the file (any thread).</summary>
    public static event Action? Edited; static readonly HashSet<string> Edits = new(StringComparer.Ordinal); internal static void Touched(string photo) { lock (Edits) Edits.Add(photo); Edited?.Invoke(); }

    /// <summary>Every photo something is kept about (UI thread).</summary>
    public static HashSet<string> Carriers(PhotosPrefs s)
    {
        var k = PhotoShelf.Now; var all = new HashSet<string>(s.Favorites, StringComparer.Ordinal); foreach (var a in k.Albums) all.UnionWith(a.Photos); all.UnionWith(k.Tags.Keys); all.UnionWith(k.Captions.Keys); all.UnionWith(k.Hidden); all.UnionWith(k.Dates.Keys); all.UnionWith(k.Ratings.Keys);
        foreach (var (p, m) in Now) if (m.Edit != 0 || m.Kept) all.Add(p); all.RemoveWhere(PhotoLibrary.IsInPackage); return all;
    }

    /// <param name="Moves">Photos that have another path now.</param>
    /// <param name="AlsoHide">A hidden photo that is now one of several equal files: all of them stay hidden.</param>
    /// <param name="Marks">The marks as they should be.</param>
    public sealed record Result(List<(string From, string To)> Moves, List<(string From, List<string> All)> AlsoHide, Dictionary<string, PhotoMark> Marks);

    static PhotoMark? Look(string path) => Cloud.Look(path) is { Folder: false } f ? new() { Bytes = f.Size, Changed = f.Modified.ToUniversalTime().Ticks, Born = f.Created.ToUniversalTime().Ticks, File = f.File, Edit = PhotoEditIo.RecipeStamp(path), Kept = PhotoEditIo.HasOriginal(path) } : null;
    static bool SameFile(PhotoMark a, PhotoMark b) => a.File != 0 && a.File == b.File && a.Born == b.Born;
    /// <summary>A disk that isn't plugged in, or a folder macOS doesn't show: its photos aren't gone.</summary>
    static bool Anchored(string path, IReadOnlyCollection<string> refused) => !(path.StartsWith("/Volumes/", StringComparison.Ordinal) && path.IndexOf('/', 9) is var i and > 0 && !Directory.Exists(path[..i])) && !refused.Any(r => path.StartsWith(r + "/", StringComparison.Ordinal));
    static bool OnlyCapitals(string a, string b) => a != b && string.Equals(a.Normalize(), b.Normalize(), StringComparison.OrdinalIgnoreCase);
    static PhotoMark Keep(PhotoMark? had, PhotoMark now, bool moved = false) { if (had is not null && had.Bytes == now.Bytes && (moved || had.Changed == now.Changed)) now.Hash = had.Hash; return now; }

    /// <summary>New in the library since the app started (path → when): a file being copied in is new for a while, not only the first time it's seen.</summary>
    static readonly Dictionary<string, long> New = new(StringComparer.Ordinal); const long NewFor = 10 * 60_000;

    /// <summary>Compares what is kept with what is there. Reads files only for photos that are missing; not on the UI thread.</summary>
    public static Result Match(IReadOnlyList<PhotoItem> found, IReadOnlyCollection<string> refused, IReadOnlyCollection<string> edited, HashSet<string> carriers, HashSet<string> hidden, IReadOnlyDictionary<string, PhotoMark> marks, CancellationToken ct)
    {
        var all = new HashSet<string>(carriers, StringComparer.Ordinal); all.UnionWith(edited.Where(p => !PhotoLibrary.IsInPackage(p))); var next = new Dictionary<string, PhotoMark>(StringComparer.Ordinal); var moves = new List<(string From, string To)>(); var also = new List<(string, List<string>)>(); var lost = new List<(string Path, PhotoMark Mark, PhotoMark? There)>(); long now = Environment.TickCount64;
        HashSet<string> fresh; lock (New) { foreach (var i in found) if (!i.ReadOnly && !PhotoIndex.Knows(i.Path)) New.TryAdd(i.Path, now); foreach (var p in New.Where(f => now - f.Value > NewFor && PhotoIndex.Knows(f.Key)).Select(f => f.Key).ToList()) New.Remove(p); fresh = New.Keys.ToHashSet(StringComparer.Ordinal); }
        HashSet<string>? names = null;
        foreach (var p in all)
        {
            var there = Look(p); var had = marks.GetValueOrDefault(p); if (had is null) { if (there is not null) next[p] = there; continue; }
            if (there is null) { next[p] = had; lost.Add((p, had, null)); continue; }
            next[p] = Keep(had, there); if (!SameFile(had, there)) { lost.Add((p, had, there)); continue; }   // another file has this name now: written anew by another app, or really another photo
            names ??= found.Select(f => f.Path).ToHashSet(StringComparer.Ordinal); if (!names.Contains(p)) lost.Add((p, had, there));   // only its capitals changed?
        }
        if (lost.Count == 0 || ct.IsCancellationRequested) return new(moves, also, next);
        var byFile = new Dictionary<ulong, PhotoItem>(); foreach (var i in found) if (!i.ReadOnly && i.File != 0) byFile.TryAdd(i.File, i); ILookup<long, PhotoItem>? bySize = null; var unsure = new List<(string Path, List<PhotoItem> Equal)>();
        foreach (var (p, m, there) in lost)
        {
            if (m.File != 0 && byFile.TryGetValue(m.File, out var same) && same.Born == m.Born && same.Path != p) { if (there is null || !SameFile(m, there) || OnlyCapitals(same.Path, p)) moves.Add((p, same.Path)); continue; }
            if (there is not null || !Anchored(p, refused)) continue; bySize ??= found.Where(i => !i.ReadOnly && !i.InCloud && !all.Contains(i.Path) && fresh.Contains(i.Path)).ToLookup(i => i.Bytes);
            // (A hidden photo whose contents were never read: its dates have to do, and only to keep it hidden.)
            var equal = bySize[m.Bytes].Where(i => m.Hash is { } h ? h == Sum(i.Path) : hidden.Contains(p) && i.Born == m.Born && new DateTime(i.Stamp, DateTimeKind.Local).ToUniversalTime().Ticks == m.Changed).ToList(); if (ct.IsCancellationRequested) return new([], [], next); if (equal.Count > 0) unsure.Add((p, equal));
        }
        foreach (var (p, equal) in unsure)
        {
            // One file for one photo. Of several equal ones only the one that kept its name, if nothing else could be meant.
            bool Only(PhotoItem i, Func<string, bool> fits) => unsure.Count(u => fits(u.Path) && u.Equal.Any(e => e.Path == i.Path)) == 1; var name = Path.GetFileName(p); var named = equal.Where(i => i.Name == name).ToList();
            if (equal is [var one] && Only(one, _ => true)) moves.Add((p, one.Path)); else if (named is [var it] && Only(it, u => Path.GetFileName(u) == name)) moves.Add((p, it.Path)); else if (hidden.Contains(p)) also.Add((p, equal.Select(i => i.Path).ToList()));
        }
        foreach (var g in moves.GroupBy(m => m.To).Where(g => g.Count() > 1).ToList()) moves.RemoveAll(m => m.To == g.Key);
        MoveEdits(moves, marks); foreach (var (from, _) in moves) next.Remove(from); foreach (var (from, to) in moves) if (Look(to) is { } m) next[to] = Keep(marks[from], m, true); foreach (var (from, _) in moves) if (!next.ContainsKey(from) && edited.Contains(from) && Look(from) is { } m) next[from] = m; return new(moves, also, next);
    }

    /// <summary>Kept edits (and originals) lie beside the old name, unless they were moved along with their folder. Written first, then taken away at the old place.</summary>
    static void MoveEdits(List<(string From, string To)> moves, IReadOnlyDictionary<string, PhotoMark> marks)
    {
        var edits = new List<(string From, string To, EditRecipe Edit)>();
        foreach (var (from, to) in moves) if (marks[from].Edit != 0 && PhotoEditIo.RecipeStamp(to) != marks[from].Edit && PhotoEditIo.RecipeStamp(from) == marks[from].Edit && PhotoEditIo.LoadRecipe(from) is { } r) edits.Add((from, to, r));
        foreach (var (from, to, r) in edits) try { PhotoEditIo.SaveRecipe(to, r); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Moving an edit: " + e.GetType().Name); }
        foreach (var (from, to, r) in edits) if (edits.All(e => e.To != from) && PhotoEditIo.LoadRecipe(to) == r) PhotoEditIo.DeleteRecipe(from);
        foreach (var (from, to) in moves) { if (marks[from].Kept) try { PhotoEditIo.MoveOriginal(from, to); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Moving an original: " + e.GetType().Name); } PhotoIndex.Moved(from, to); }
    }

    /// <summary>Looks at photos that have no mark yet (something was just kept about them) or whose edit changed, and reads contents never read. Not on the UI thread.</summary>
    public static Dictionary<string, PhotoMark> Missing(HashSet<string> carriers, IReadOnlyDictionary<string, PhotoMark> marks, Action<Dictionary<string, PhotoMark>> quick, CancellationToken ct)
    {
        List<string> touched; lock (Edits) { touched = Edits.ToList(); Edits.Clear(); } var d = new Dictionary<string, PhotoMark>(StringComparer.Ordinal);
        foreach (var p in carriers.Concat(touched).Distinct(StringComparer.Ordinal)) { var had = marks.GetValueOrDefault(p); if (had is not null && !touched.Contains(p)) continue; if (Look(p) is { } m && (had is null || SameFile(had, m) || touched.Contains(p)) && (carriers.Contains(p) || m.Edit != 0 || m.Kept || had is not null)) d[p] = Keep(had, m); }
        if (d.Count > 0) quick(new(d)); var done = new Dictionary<string, PhotoMark>(StringComparer.Ordinal);
        foreach (var (p, m) in marks.Where(m => !d.ContainsKey(m.Key)).Concat(d)) { if (ct.IsCancellationRequested) break; if (m.Hash is null && Sum(p) is { } h && Look(p) is { } now && SameFile(m, now) && m.Bytes == now.Bytes && m.Changed == now.Changed) { now.Hash = h; done[p] = now; } } return done;
    }

    /// <summary>A checksum of the file: all of it up to 1 MB, else its beginning, middle and end (its size is compared as well).</summary>
    public static string? Sum(string path)
    {
        if (Cloud.Look(path) is not { Placeholder: false, Folder: false }) return null;
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); const int Part = 256 * 1024; h.AppendData(BitConverter.GetBytes(f.Length)); var b = new byte[Part];
            void Take(long at, long n) { f.Position = at; while (n > 0 && f.Read(b, 0, (int)Math.Min(n, Part)) is var k and > 0) { h.AppendData(b, 0, k); n -= k; } } if (f.Length <= 1 << 20) Take(0, f.Length); else { Take(0, Part); Take((f.Length - Part) / 2, Part); Take(f.Length - Part, Part); } return Convert.ToHexString(h.GetHashAndReset())[..32];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
