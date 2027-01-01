using System.Runtime.InteropServices;
using System.Text.Json;
using Arctolite.Core.Files;
using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>Something in the Trash: where it is now, and where it was before (null when nobody wrote that down).</summary>
public sealed record Thrown(string Path, string? From, DateTime When);

/// <summary>
/// The Trash itself: the user's own and those of other drives. Where things came from is read from macOS' own notes there
/// (Finder's Put Back uses the same), and from what Files wrote down when it threw something away, because macOS doesn't
/// note it for every app. Deleting for good happens only here, only when asked for, and only for what is directly in a Trash
/// or was chosen by name.
/// </summary>
public static unsafe partial class TrashCan
{
    /// <summary>For the checks: these folders instead of the real Trash.</summary>
    internal static Func<List<string>>? StandIn;
    [LibraryImport("libSystem.dylib")] private static partial uint getuid();
    [LibraryImport("libSystem.dylib", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int chmod(string p, ushort mode);
    [LibraryImport("libSystem.dylib", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)] private static partial int getattrlist(string path, uint* list, byte* into, nint size, uint how);

    /// <summary>The folders macOS keeps thrown away things in: one at home, one on every other drive that has one.</summary>
    public static List<string> Folders()
    {
        if (StandIn is not null) return StandIn(); var own = Spots.Of(".Trash"); if (Spots.IsTest || Mac.Quiet) return Directory.Exists(own) ? [own] : []; var l = new List<string> { own };
        try { foreach (var v in Disk.In("/Volumes")) if (Disk.Peek(v).Kind == Kind.Folder && Disk.DriveOf(v) is { ReadOnly: false }) { var t = $"{v}/.Trashes/{getuid()}"; if (Disk.IsFolder(t)) l.Add(t); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } return l;
    }
    public static bool IsTrash(string folder) => Maybe(folder) && Folders().Any(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
    /// <summary>Is somewhere in a Trash.</summary>
    static bool Maybe(string p) => StandIn is not null || p.EndsWith("/.Trash", StringComparison.OrdinalIgnoreCase) || p.Contains("/.Trash/", StringComparison.OrdinalIgnoreCase) || p.Contains("/.Trashes/", StringComparison.OrdinalIgnoreCase);
    public static bool Holds(string path) => Maybe(path) && Folders().Any(f => path.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase));

    /// <summary>The top of the drive a Trash belongs to: what the places in its notes start from.</summary>
    static string Top(string trash) => trash.StartsWith("/Volumes/") && trash.IndexOf("/.Trashes/", StringComparison.Ordinal) is > 0 and var i ? trash[..i] : "";

    /// <summary>Everything in the Trash. Throws a <see cref="DiskError"/> when macOS doesn't let Files look into the user's own.</summary>
    public static List<Thrown> All(CancellationToken stop = default)
    {
        var l = new List<Thrown>(); var mine = Noted(); bool first = true;
        foreach (var t in Folders())
        {
            List<string> inside; try { inside = Disk.In(t).ToList(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (first && Disk.There(t)) throw; first = false; continue; } first = false; var notes = Notes(t); var top = Top(t);
            foreach (var p in inside)
            {
                stop.ThrowIfCancellationRequested(); var n = Disk.Name(p); if (n is ".DS_Store" or ".localized" || n.StartsWith(Transfer.PartName, StringComparison.Ordinal)) continue; var s = Disk.Peek(p); if (!s.Exists) continue; string? from = null;
                if (mine.TryGetValue(p, out var m) && m.Ino == s.Ino) from = m.From; else if (notes.TryGetValue(n.Normalize(), out var o) && Place_(top, o, n) is { } w) from = w; l.Add(new(p, from, Added(p) ?? s.Modified));
            }
        }
        return l;
    }
    static Dictionary<string, (string Folder, string Name)> Notes(string trash) { try { var f = trash + "/.DS_Store"; return Disk.Peek(f) is { Kind: Kind.File, Size: < 60_000_000 } ? DsStore.Origins(File.ReadAllBytes(f)) : []; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; } }
    static string? Place_(string top, (string Folder, string Name) o, string now) { if (o.Folder.Split('/').Contains("..")) return null; var f = o.Folder.Trim('/'); if (f.StartsWith("System/Volumes/Data/", StringComparison.Ordinal)) f = f["System/Volumes/Data/".Length..]; var n = o.Name.Length > 0 && !o.Name.Contains('/') ? o.Name : now; return top + (f.Length > 0 ? "/" + f : "") + "/" + n; }

    /// <summary>When it was put there: macOS keeps that for everything in a folder.</summary>
    static DateTime? Added(string path)
    {
        var want = stackalloc uint[6]; want[0] = 5; want[1] = 0x10000000; want[2] = want[3] = want[4] = want[5] = 0; var b = stackalloc byte[32]; if (getattrlist(path, want, b, 32, 1) != 0) return null; long s = *(long*)(b + 4); return s <= 0 ? null : DateTime.UnixEpoch.AddSeconds(s).ToLocalTime();
    }

    // ───────── what Files wrote down itself ─────────

    public sealed class Slip { public string Now { get; set; } = ""; public string From { get; set; } = ""; public ulong Ino { get; set; } }
    static string Book => Path.Combine(AppHost.DataDir(FilesApp.Info), "trashed.json"); static readonly Lock Gate = new();
    static List<Slip> Slips() { try { return File.Exists(Book) ? JsonSerializer.Deserialize<List<Slip>>(File.ReadAllText(Book)) ?? [] : []; } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; } }
    static Dictionary<string, Slip> Noted() { lock (Gate) return Slips().GroupBy(s => s.Now).ToDictionary(g => g.Key, g => g.Last()); }
    /// <summary>Writes down where something was. What isn't in the Trash any more is forgotten.</summary>
    public static void Note(IEnumerable<Step> thrown)
    {
        lock (Gate) try { var l = Slips().Where(s => Disk.Peek(s.Now) is { Exists: true } x && x.Ino == s.Ino).ToList(); foreach (var t in thrown) if (t.To.Length > 0) { l.RemoveAll(s => s.Now == t.To); l.Add(new() { Now = t.To, From = t.From, Ino = t.Ino }); } if (l.Count > 5000) l.RemoveRange(0, l.Count - 5000); if (l.Count == 0) File.Delete(Book); else { Directory.CreateDirectory(Path.GetDirectoryName(Book)!); File.WriteAllText(Book, JsonSerializer.Serialize(l)); } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Trash notes: " + e.GetType().Name); }
    }

    // ───────── back, or gone ─────────

    /// <summary>Puts things back where they were (or into <paramref name="folder"/>). A taken name gets a number; nothing is replaced.</summary>
    public static Outcome Back(IReadOnlyList<Thrown> what, string? folder = null, CancellationToken stop = default)
    {
        var o = new Outcome();
        foreach (var t in what)
        {
            if (stop.IsCancellationRequested) { o.Cancelled = true; break; } var n = Names.Shown(Disk.Name(t.Path));
            try
            {
                var s = Disk.Look(t.Path); if (!s.Exists) { o.Problems.Add($"“{n}” isn't in the Trash any more."); continue; } var name = t.From is null ? Disk.Name(t.Path) : Disk.Name(t.From); var to = folder ?? (t.From is null ? null : Disk.Parent(t.From));
                if (to is null) { o.Problems.Add($"Nobody wrote down where “{n}” was. Choose “Put back to…” and a folder."); continue; } if (!Disk.IsFolder(to)) { o.Problems.Add($"The folder “{n}” was in ({Names.Shown(Spots.Short(to))}) isn't there any more. Choose “Put back to…” and another folder."); continue; } if (Guard.WhyClosed(to) is { } no) { o.Problems.Add(no); continue; }
                if (folder is not null && Disk.Through(folder).Dev != s.Dev) { var r = Transfer.Run([t.Path], folder, false, _ => (Answer.KeepBoth, true), null, stop); o.Problems.AddRange(r.Problems); if (r.Done.Count > 0) { Disk.Settle(r.Done[0].To); Erase(t.Path); o.Done.Add(r.Done[0]); } continue; }
                for (int i = 0; ; i++) { var at = to.TrimEnd('/') + "/" + Transfer.Free(to, name, s.Kind == Kind.Folder, false); try { Disk.Place(t.Path, at); o.Done.Add(new(t.Path, at, s.Ino)); break; } catch (DiskError e) when (e.Errno == DiskError.Exists && i < 20) { } }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { o.Problems.Add(e.Message); }
        }
        Note([]); return o;
    }

    /// <summary>Deletes things for good. The person was asked before; what can't go (locked, no permission) stays and is told.</summary>
    public static Outcome Delete(IReadOnlyList<string> what, IProgress<Going>? tell = null, CancellationToken stop = default)
    {
        var o = new Outcome(); int i = 0;
        foreach (var p in Transfer.Outermost(what))
        {
            if (stop.IsCancellationRequested) { o.Cancelled = true; break; } tell?.Report(new(Disk.Name(p), 0, 0, i++, what.Count)); var s = Disk.Peek(p); if (!s.Exists) continue; var n = Names.Shown(Disk.Name(p));
            if (!Holds(p) && Guard.WhyFixed(p) is { } no) { o.Problems.Add(no); continue; } int bad = o.Problems.Count; try { Erase(p, o, stop); } catch (OperationCanceledException) { o.Cancelled = true; break; } if (!Disk.Peek(p).Exists) o.Done.Add(new(p, "", s.Ino)); else if (o.Problems.Count == bad) o.Problems.Add($"“{n}” couldn't be deleted.");
        }
        Note([]); return o;
    }
    static void Erase(string p) => Erase(p, new Outcome(), default);
    static void Erase(string p, Outcome o, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested(); var s = Disk.Peek(p); if (!s.Exists) return; var n = Names.Shown(Disk.Name(p)); if (s.Locked) { o.Problems.Add($"“{n}” is locked, so it stays. Unlock it in Get Info first."); return; }
        try
        {
            if (s.Kind != Kind.Folder) { Disk.RemoveFile(p); return; } // (a link goes, never what it leads to)
            if ((s.Mode & 0x1C0) != 0x1C0) chmod(p, (ushort)(s.Mode & 0xFFF | 0x1C0)); foreach (var c in Disk.In(p).ToList()) if (Disk.Peek(c) is { Kind: Kind.Folder } k && k.Dev != s.Dev) o.Problems.Add($"“{Names.Shown(Disk.Name(c))}” is a drive, so it stays."); else Erase(c, o, stop); if (!Disk.RemoveEmpty(p) && !o.Problems.Any(x => x.Contains("locked"))) o.Problems.Add($"“{n}” couldn't be deleted.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { o.Problems.Add(e is DiskError ? e.Message : $"“{n}” couldn't be deleted: you don't have permission."); }
    }
    /// <summary>How much there is in all, and how many things (what's in folders counted too).</summary>
    public static (int Things, long Bytes) Measure(IReadOnlyList<string> what, CancellationToken stop = default) { int n = 0; long b = 0; var go = new Stack<string>(what); while (go.Count > 0 && !stop.IsCancellationRequested) { var p = go.Pop(); var s = Disk.Peek(p); if (!s.Exists) continue; n++; if (s.Kind == Kind.File) b += s.Size; else if (s.Kind == Kind.Folder) try { foreach (var c in Disk.In(p)) go.Push(c); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } } return (n, b); }
}
