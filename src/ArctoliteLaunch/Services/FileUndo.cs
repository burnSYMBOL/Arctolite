using Arctolite.Core.Files;

namespace Arctolite.Services;

/// <summary>
/// Undo (Ctrl+Z) for what you did in Arctolite Files: moves, renames (one or a batch) and deletes to the Recycle Bin.
/// The last 20 actions are remembered for as long as the app runs, newest first. Undoing puts things back where they
/// were — a move is moved back, a rename renamed back, a delete restored from the Recycle Bin. UI thread only.
/// </summary>
public static class FileUndo
{
    public enum Kind { Move, Rename, Recycle }

    /// <summary>One undoable action. For Move and Rename, pairs are (before, after); for Recycle, the paths deleted.</summary>
    public sealed record Entry(string Label, Kind What, IReadOnlyList<(string from, string to)> Pairs);

    static readonly LinkedList<Entry> Stack = new();
    public static event Action? Changed;

    public static void Push(Entry e)
    {
        if (e.Pairs.Count == 0) return;
        Stack.AddFirst(e);
        while (Stack.Count > 20) Stack.RemoveLast();
        Changed?.Invoke();
    }

    public static void Recycled(IReadOnlyList<string> paths) =>
        Push(new Entry($"Delete {(paths.Count == 1 ? "1 item" : $"{paths.Count} items")}", Kind.Recycle, paths.Select(p => (p.TrimEnd('\\'), "")).ToList()));

    public static void Renamed(IReadOnlyList<(string from, string to)> pairs) =>
        Push(new Entry(pairs.Count == 1 ? "Rename" : $"Rename {pairs.Count} items", Kind.Rename, pairs));

    public static Entry? Next => Stack.First?.Value;

    /// <summary>Undoes the newest action. Returns a sentence for a toast.</summary>
    public static async Task<string> UndoAsync()
    {
        var e = Next;
        if (e is null) return "There's nothing to undo.";
        Stack.RemoveFirst();
        Changed?.Invoke();
        try
        {
            switch (e.What)
            {
                case Kind.Rename:
                {
                    var still = e.Pairs.Where(p => Exists(p.to) && (!Exists(p.from) || string.Equals(p.from, p.to, StringComparison.OrdinalIgnoreCase))).ToList();
                    if (still.Count == 0) return "Couldn't undo: those items have changed since.";
                    BatchRename.Undo(still);
                    FileTags.Moved(still.Select(p => (p.to, p.from)));
                    return $"Undid: {e.Label}";
                }
                case Kind.Move:
                {
                    int back = 0;
                    foreach (var group in e.Pairs.Where(p => Exists(p.to) && !Exists(p.from)).GroupBy(p => Path.GetDirectoryName(p.from) ?? "", StringComparer.OrdinalIgnoreCase))
                    {
                        var list = group.ToList();
                        if (!Directory.Exists(group.Key)) continue;
                        await FileOps.MoveAsync(list.Select(p => p.to).ToList(), group.Key, IntPtr.Zero);
                        var moved = list.Where(p => Exists(p.from) && !Exists(p.to)).ToList();
                        FileTags.Moved(moved.Select(p => (p.to, p.from)));
                        foreach (var p in moved) { FolderSizes.Forget(Path.GetDirectoryName(p.to) ?? ""); FolderSizes.Forget(group.Key); }
                        back += moved.Count;
                    }
                    return back == 0 ? "Couldn't undo the move: those items have changed since." : $"Moved {(back == 1 ? "1 item" : $"{back} items")} back";
                }
                case Kind.Recycle:
                {
                    int n = await FileOps.RestoreFromRecycleBinAsync(e.Pairs.Select(p => p.from).ToList());
                    foreach (var p in e.Pairs) FolderSizes.Forget(Path.GetDirectoryName(p.from) ?? "");
                    return n == 0 ? "Couldn't find those items in the Recycle Bin." : $"Restored {(n == 1 ? "1 item" : $"{n} items")} from the Recycle Bin";
                }
            }
        }
        catch (Exception ex) { return "Couldn't undo: " + ex.Message; }
        return "";
    }

    static bool Exists(string p) { try { return File.Exists(p) || Directory.Exists(p); } catch { return false; } }
}
