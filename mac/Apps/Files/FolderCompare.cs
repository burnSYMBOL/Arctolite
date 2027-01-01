using Arctolite.Services;

namespace Arctolite.Files;

public enum Differs { OnlyLeft, OnlyRight, LeftNewer, RightNewer, Unlike }
/// <summary>Something that isn't the same in two folders. A folder that is on one side only counts as one thing.</summary>
public sealed record Difference(string Inside, Differs How, Seen Left, Seen Right) { public bool IsFolder => (Left.Exists ? Left : Right).Kind == Kind.Folder; }
/// <summary>What a sync does with one difference.</summary>
public enum Way { Leave, ToRight, ToLeft, TrashRight, TrashLeft }

/// <summary>
/// Compares two folders with everything in them, and makes them alike: only copies and the Trash are used, so whatever is
/// replaced or goes away can be got back. By size and date (two seconds apart is the same: other drives count coarser), or by what's in the files.
/// </summary>
public static class FolderCompare
{
    public static (List<Difference> Found, int Same, List<string> Problems) Compare(string left, string right, bool contents, bool hidden, IProgress<Going>? tell = null, CancellationToken stop = default)
    {
        var l = new List<Difference>(); int same = 0; var bad = new List<string>(); int n = 0; long told = 0;
        void Walk(string inside)
        {
            stop.ThrowIfCancellationRequested(); var a = In(left + inside); var b = In(right + inside); if (a is null || b is null) { bad.Add($"“{(inside.Length > 0 ? inside[1..] : Disk.Name(a is null ? left : right))}” can't be read, so it was left out."); return; }
            foreach (var key in a.Keys.Union(b.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase))
            {
                stop.ThrowIfCancellationRequested(); n++; if (tell is not null && Environment.TickCount64 - told > 100) { told = Environment.TickCount64; tell.Report(new(key, 0, 0, n, 0)); } a.TryGetValue(key, out var pa); b.TryGetValue(key, out var pb); var sa = pa is null ? default : Disk.Peek(pa); var sb = pb is null ? default : Disk.Peek(pb); var at = inside + "/" + Disk.Name(pa ?? pb!);
                if (!sa.Exists && !sb.Exists) continue; if (!sb.Exists) { l.Add(new(at[1..], Differs.OnlyLeft, sa, default)); continue; } if (!sa.Exists) { l.Add(new(at[1..], Differs.OnlyRight, default, sb)); continue; }
                if (sa.Kind == Kind.Folder && sb.Kind == Kind.Folder) { if (sa.Is(sb)) { same++; continue; } Walk(at); continue; } if (sa.Kind != sb.Kind) { l.Add(new(at[1..], Differs.Unlike, sa, sb)); continue; }
                if (sa.Kind == Kind.Link) { if (new FileInfo(pa!).LinkTarget == new FileInfo(pb!).LinkTarget) same++; else l.Add(new(at[1..], Differs.Unlike, sa, sb)); continue; }
                double apart = (sa.Modified - sb.Modified).TotalSeconds; bool alike = sa.Size == sb.Size && (contents ? Alike(pa!, pb!, stop) : Math.Abs(apart) <= 2 || Math.Abs(Math.Abs(apart) - 3600) <= 2); if (alike) { same++; continue; } l.Add(new(at[1..], apart > 2 ? Differs.LeftNewer : apart < -2 ? Differs.RightNewer : Differs.Unlike, sa, sb));
            }
        }
        Dictionary<string, string>? In(string f) { try { var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var p in Disk.In(f)) { var name = Disk.Name(p); if (name is ".DS_Store" or ".localized" or ".Trashes" or ".fseventsd" or ".Spotlight-V100" || name.StartsWith(Transfer.PartName, StringComparison.Ordinal) || !hidden && name.StartsWith('.')) continue; d.TryAdd(name.Normalize(), p); } return d; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
        Walk(""); return (l, same, bad);
    }
    static bool Alike(string a, string b, CancellationToken stop) { try { using var x = File.OpenRead(a); using var y = File.OpenRead(b); var p = new byte[1 << 18]; var q = new byte[1 << 18]; while (true) { stop.ThrowIfCancellationRequested(); int n = x.ReadAtLeast(p, p.Length, false), m = y.ReadAtLeast(q, q.Length, false); if (n != m || !p.AsSpan(0, n).SequenceEqual(q.AsSpan(0, m))) return false; if (n == 0) return true; } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }

    /// <summary>What to do with a difference when syncing: 0 both ways (the newer wins, nothing goes away), 1 the right one becomes like the left, 2 the other way round.</summary>
    public static Way Plan(Difference d, int how, bool tidy) => how switch
    {
        1 => d.How == Differs.OnlyRight ? tidy ? Way.TrashRight : Way.Leave : Way.ToRight, 2 => d.How == Differs.OnlyLeft ? tidy ? Way.TrashLeft : Way.Leave : Way.ToLeft,
        _ => d.How switch { Differs.OnlyLeft or Differs.LeftNewer => Way.ToRight, Differs.OnlyRight or Differs.RightNewer => Way.ToLeft, _ => Way.Leave },
    };

    /// <summary>Does it. What was there before goes to the Trash. Gives the copies made and the things thrown away, for undo.</summary>
    public static (Outcome Came, List<Step> Copied, List<Step> Thrown) Sync(string left, string right, IReadOnlyList<(Difference D, Way Way)> plan, IProgress<Going>? tell = null, CancellationToken stop = default)
    {
        var o = new Outcome(); var copied = new List<Step>(); var gone = new List<Step>(); int i = 0;
        foreach (var (d, way) in plan)
        {
            if (way == Way.Leave) continue; if (stop.IsCancellationRequested) { o.Cancelled = true; break; } string a = left + "/" + d.Inside, b = right + "/" + d.Inside; tell?.Report(new(Disk.Name(a), 0, 0, i++, plan.Count));
            try
            {
                if (way is Way.TrashLeft or Way.TrashRight) { var t = Bin.PutAll([way == Way.TrashLeft ? a : b], stop); o.Problems.AddRange(t.Problems); gone.AddRange(t.Done); o.Done.AddRange(t.Done); continue; }
                var (from, to, was) = way == Way.ToRight ? (a, b, d.Right) : (b, a, d.Left); var now = Disk.Peek(to); if (now.Exists && !now.Unchanged(was)) { o.Problems.Add($"“{d.Inside}” changed meanwhile, so it stays."); continue; } var r = Transfer.Run([from], Disk.Parent(to), false, _ => (Answer.Replace, false), null, stop); o.Problems.AddRange(r.Problems); copied.AddRange(r.Done); o.Done.AddRange(r.Done); if (r.Cancelled) { o.Cancelled = true; break; }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { o.Problems.Add(e.Message); }
        }
        return (o, copied, gone);
    }
}
