using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Files;
using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>Sizes and counts in words, the way Finder says them.</summary>
public static class Words
{
    public static string Size(long b) => b < 0 ? "–" : b < 1000 ? b == 1 ? "1 byte" : $"{b} bytes" : b < 1_000_000 ? $"{b / 1e3:0} KB" : b < 1_000_000_000 ? $"{b / 1e6:0.#} MB" : b < 1_000_000_000_000 ? $"{b / 1e9:0.##} GB" : $"{b / 1e12:0.##} TB";
    public static string Count(int n) => n == 1 ? "1 item" : $"{n:N0} items";
    public static string Date(DateTime d) => d == default ? "–" : d.Date == DateTime.Today ? $"Today at {d:t}" : d.Date == DateTime.Today.AddDays(-1) ? $"Yesterday at {d:t}" : $"{d:d MMM yyyy} at {d:t}";
}

/// <summary>Names as people see and type them. On disk a "/" in a name is a ":" (Finder does the same), so a ":" can't be typed.</summary>
public static class Names
{
    public static string Shown(string onDisk) => onDisk.Replace(':', '/');
    /// <summary>What was typed as a name for the disk; an error in words when it can't be one.</summary>
    public static string Typed(string name)
    {
        name = name.Trim('\r', '\n', '\t'); if (name.Trim().Length == 0) throw new IOException("Give it a name."); if (name.Contains(':')) throw new IOException("A name can't have a colon (:) in it."); if (name.Contains('\0') || name.Any(char.IsControl)) throw new IOException("That name has a character in it that can't be used.");
        if (name is "." or "..") throw new IOException($"“{name}” can't be used as a name."); var d = name.Replace('/', ':'); if (Encoding.UTF8.GetByteCount(d) > 255) throw new IOException("That name is too long."); if (d.StartsWith(Transfer.PartName)) throw new IOException("Files uses names like that itself."); return d;
    }
    /// <summary>The same letters, written differently (capitals, or é as one character or two).</summary>
    public static bool SpellingOnly(string a, string b) => string.Equals(a.Normalize(), b.Normalize(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Gives something a new name in its folder. Never overwrites.</summary>
    public static Step Rename(string path, string typed)
    {
        var to = Typed(typed); if (Guard.WhyFixed(path) is { } no) throw new IOException(no); var s = Disk.Look(path); if (!s.Exists) throw DiskError.For(DiskError.NoEntry, Disk.Name(path)); var target = Path.Combine(Disk.Parent(path), to); if (target == path) return new(path, path, s.Ino);
        if (Guard.WhyClosed(Disk.Parent(path)) is { } closed) throw new IOException(closed); Disk.Place(path, target); return new(path, target, s.Ino);
    }
    /// <summary>Makes a folder ("New folder", "New folder 2"…).</summary>
    public static Step NewFolder(string folder, string name = "New folder")
    {
        if (Guard.WhyClosed(folder) is { } no) throw new IOException(no);
        while (true) { var at = Path.Combine(folder, Transfer.Free(folder, name, true, copy: false)); try { Disk.MakeFolder(at); return new("", at, Disk.Look(at).Ino); } catch (DiskError e) when (e.Errno == DiskError.Exists) { } }
    }

    /// <summary>
    /// Renames a whole batch, or nothing: when one name doesn't work, the ones done are put back. Straight from the old name to
    /// the new one; only names that change places with each other go over a name in between, which is noted down so that it
    /// can be put right even after a power cut.
    /// </summary>
    public static List<Step> RenameAll(IReadOnlyList<(string From, string To)> all)
    {
        var done = new List<Step>(); var todo = all.Where(p => p.From != p.To).ToList(); var way = new List<(string A, string B)>(); IDisposable? note = null;
        foreach (var (f, _) in todo) if (Guard.WhyFixed(f) is { } no) throw new IOException(no);
        void Go(string a, string b) { Disk.Place(a, b); way.Add((a, b)); }
        try
        {
            var at = todo.ToDictionary(p => p.From, p => p.From); var left = new List<(string From, string To)>(todo);
            while (left.Count > 0)
            {
                int before = left.Count;
                foreach (var p in left.ToList()) { var there = Disk.Look(p.To); var me = Disk.Look(at[p.From]); if (!me.Exists) throw DiskError.For(DiskError.NoEntry, Disk.Name(p.From)); if (there.Exists && !(there.Is(me) && SpellingOnly(Disk.Name(at[p.From]), Disk.Name(p.To)))) { if (!left.Any(o => o.From != p.From && Disk.Look(at[o.From]).Is(there))) throw DiskError.For(DiskError.Exists, Shown(Disk.Name(p.To))); continue; } Go(at[p.From], p.To); left.Remove(p); }
                if (left.Count == before) { var p = left[0]; var id = Guid.NewGuid().ToString("N")[..12]; var mid = Path.Combine(Disk.Parent(p.From), ".arctolite-name-" + id); note = Both(note, Unfinished.Name(mid, p.From)); Go(at[p.From], mid); at[p.From] = mid; } // a circle: one steps aside
            }
            foreach (var (f, t) in todo) done.Add(new(f, t, Disk.Peek(t).Ino)); return done;
        }
        catch { for (int i = way.Count - 1; i >= 0; i--) try { Disk.Place(way[i].B, way[i].A); } catch (IOException e) { Log.Warn("Putting a name back: " + e.GetType().Name); } throw; }
        finally { note?.Dispose(); }
    }
    sealed class Two(IDisposable? a, IDisposable b) : IDisposable { public void Dispose() { a?.Dispose(); b.Dispose(); } } static IDisposable Both(IDisposable? a, IDisposable b) => a is null ? b : new Two(a, b);
}

/// <summary>
/// What is being done right now, in a small file: when the Mac loses power or the app is stopped in the middle of a copy, the
/// next start takes the half copy away (its original was never touched).
/// </summary>
public static class Unfinished
{
    sealed record Entry(string Id, string Folder, string? Mid, string? Back, int Pid, long Started);
    static readonly Lock Gate = new(); static string At => Path.Combine(Storage.AppsRoot, "Files", "unfinished.json");
    sealed class Hold(string id) : IDisposable { public void Dispose() => Change(l => l.RemoveAll(e => e.Id == id)); }
    static List<Entry> Read() { try { return File.Exists(At) ? JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(At)) ?? [] : []; } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; } }
    static void Change(Action<List<Entry>> f) { lock (Gate) try { var l = Read(); f(l); Storage.Put(At, JsonSerializer.SerializeToUtf8Bytes(l)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Unfinished: " + e.GetType().Name); } }
    static long Birth(int pid) { try { using var p = Process.GetProcessById(pid); return p.StartTime.ToUniversalTime().Ticks / 10_000_000; } catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return 0; } }
    static readonly long Me = Birth(Environment.ProcessId);
    internal static IDisposable Note(string folder, string id) { Change(l => l.Add(new(id, folder, null, null, Environment.ProcessId, Me))); return new Hold(id); }
    internal static IDisposable Name(string mid, string back) { var id = Guid.NewGuid().ToString("N"); Change(l => l.Add(new(id, Disk.Parent(mid), mid, back, Environment.ProcessId, Me))); return new Hold(id); }

    /// <summary>At the start: tidies up after a run that didn't end by itself. A drive that isn't there now is tried again next time.</summary>
    public static int TidyUp()
    {
        int n = 0; if (!File.Exists(At)) return 0;
        foreach (var e in Read())
        {
            if (e.Started != 0 && Birth(e.Pid) == e.Started || !Disk.IsFolder(e.Folder)) continue; // still at work, or not connected
            try
            {
                if (e.Mid is { } mid) { if (e.Back is { } back && Disk.There(mid)) { try { Disk.Place(mid, back); } catch (DiskError x) when (x.Errno == DiskError.Exists) { Disk.Place(mid, Path.Combine(e.Folder, Transfer.Free(e.Folder, Disk.Name(back), Disk.Look(mid).Kind == Kind.Folder, false))); } n++; } }
                else if (e.Id.Length == 12) foreach (var p in Disk.In(e.Folder).Where(p => Disk.Name(p).StartsWith($"{Transfer.PartName}{e.Id}-", StringComparison.Ordinal)).ToList()) { Disk.Wipe(p); n++; }
                Change(l => l.RemoveAll(x => x.Id == e.Id));
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Log.Note("Tidying up: " + x.GetType().Name); }
        }
        return n;
    }
}
