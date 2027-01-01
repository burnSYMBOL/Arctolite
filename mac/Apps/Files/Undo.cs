using Arctolite.Services;

namespace Arctolite.Files;

/// <summary>Made: something new made from files (a turned picture, a PDF). Back: put back from the Trash.</summary>
public enum Did { Move, Copy, Rename, NewFolder, Trash, Made, Back }
/// <summary>One thing the user did, as it can be taken back: the steps are what is true now.</summary>
public sealed record Change(Did What, string Label, List<Step> Steps);

/// <summary>
/// Undo and redo for moves, copies, names, new folders and the Trash, for as long as the app is open. Undoing never deletes: a
/// copy or a new folder that is taken back goes to the Trash. Something that isn't as it was left is let be and told.
/// </summary>
public sealed class History
{
    const int Max = 50; readonly List<Change> _undo = [], _redo = []; readonly Lock _gate = new(); bool _busy;
    public event Action? Changed;
    public Change? Next { get { lock (_gate) return _undo.LastOrDefault(); } } public Change? NextRedo { get { lock (_gate) return _redo.LastOrDefault(); } }
    public void Add(Did what, string label, IReadOnlyList<Step> steps) { if (steps.Count == 0) return; lock (_gate) { _undo.Add(new(what, label, steps.ToList())); if (_undo.Count > Max) _undo.RemoveAt(0); _redo.Clear(); } Changed?.Invoke(); }

    /// <summary>Takes back (or does again) the last thing. Null when there is nothing. Not on the UI thread.</summary>
    public (Change What, Outcome Came)? Back(IProgress<Going>? tell = null, CancellationToken stop = default) => Turn(_undo, _redo, true, tell, stop);
    public (Change What, Outcome Came)? Again(IProgress<Going>? tell = null, CancellationToken stop = default) => Turn(_redo, _undo, false, tell, stop);
    (Change, Outcome)? Turn(List<Change> from, List<Change> to, bool undo, IProgress<Going>? tell, CancellationToken stop)
    {
        Change c; lock (_gate) { if (_busy || from.Count == 0) return null; _busy = true; c = from[^1]; from.RemoveAt(from.Count - 1); }
        try
        {
            var o = new Outcome(); var now = undo ? UndoAll(c, o, tell, stop) : RedoAll(c, o, tell, stop); lock (_gate) { if (now.Count > 0 && !(undo && c.What == Did.Made)) to.Add(c with { Steps = now }); if (o.Cancelled) { var left = c.Steps.Where(s => !now.Any(n => n.From == s.From && (n.To == s.To || c.What == Did.Trash))).ToList(); if (left.Count > 0) from.Add(c with { Steps = left }); } }
            return (c, o);
        }
        finally { lock (_gate) _busy = false; Changed?.Invoke(); }
    }

    static List<Step> UndoAll(Change c, Outcome o, IProgress<Going>? tell, CancellationToken stop)
    {
        if (c.What == Did.Rename) return Batch(c.Steps.Select(s => (s.To, s.From)).ToList(), o) ? c.Steps : [];
        var done = new List<Step>();
        foreach (var s in Enumerable.Reverse(c.Steps))
        {
            if (stop.IsCancellationRequested) { o.Cancelled = true; break; }
            try
            {
                switch (c.What)
                {
                    case Did.Move when s.Emptied:
                        if (s.Old is { Length: > 0 } shell && Disk.There(shell)) Disk.Place(shell, s.From); else Disk.MakeFolder(s.From); done.Add(s with { Old = "" }); continue;
                    case Did.Move: if (!Disk.There(Disk.Parent(s.From)) && c.Steps.Any(e => e.Emptied && s.From.StartsWith(e.From + "/", StringComparison.Ordinal))) Directory.CreateDirectory(Disk.Parent(s.From)); // (the Trash was emptied meanwhile)
                    { var r = Transfer.Exactly(s.To, s.From, true, tell, stop); o.Problems.AddRange(r.Problems); if (r.Cancelled) { o.Cancelled = true; goto end; } if (r.Done.Count == 0) continue; break; }
                    case Did.Copy: case Did.NewFolder: case Did.Made:
                        var now = Disk.Look(s.To); if (!now.Exists) continue; var n = Names.Shown(Disk.Name(s.To)); if (now.Ino != s.Ino) { o.Problems.Add($"“{n}” isn't the one that was made here any more, so it stays."); continue; }
                        if (c.What == Did.NewFolder && Disk.In(s.To).Any(p => Disk.Name(p) != ".DS_Store")) { o.Problems.Add($"“{n}” has something in it now, so it stays."); continue; }
                        if (Bin.Put(s.To) is null) { o.Problems.Add($"“{n}” couldn't be put in the Trash, so it stays."); continue; } break;
                    case Did.Back: { if (Disk.Look(s.To) is not { Exists: true } b || b.Ino != s.Ino) { o.Problems.Add($"“{Names.Shown(Disk.Name(s.To))}” isn't there any more."); continue; } if (Bin.PutAll([s.To]) is not { Done: [var again] } gone) { o.Problems.Add($"“{Names.Shown(Disk.Name(s.To))}” couldn't be put in the Trash, so it stays."); continue; } done.Add(s with { From = again.To }); continue; }
                    case Did.Trash:
                        if (s.To.Length == 0 || !Disk.There(s.To)) { o.Problems.Add($"“{Names.Shown(Disk.Name(s.From))}” isn't in the Trash any more."); continue; } if (!Disk.IsFolder(Disk.Parent(s.From))) { o.Problems.Add($"The folder that “{Names.Shown(Disk.Name(s.From))}” was in isn't there any more. It's still in the Trash."); continue; } Disk.Place(s.To, s.From); break;
                }
                if (c.What is Did.Move or Did.Copy or Did.Made && s.Old is { Length: > 0 } was) try { Disk.Place(was, s.To); } catch (IOException) { o.Problems.Add($"The “{Names.Shown(Disk.Name(s.To))}” that was replaced is still in the Trash."); }
                done.Add(s);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { o.Problems.Add(e.Message); }
        }
        end: done.Reverse(); return done;
    }

    static List<Step> RedoAll(Change c, Outcome o, IProgress<Going>? tell, CancellationToken stop)
    {
        if (c.What == Did.Rename) return Batch(c.Steps.Select(s => (s.From, s.To)).ToList(), o) ? c.Steps : [];
        var done = new List<Step>();
        foreach (var s in c.Steps)
        {
            if (stop.IsCancellationRequested) { o.Cancelled = true; break; }
            try
            {
                switch (c.What)
                {
                    case Did.Move when s.Emptied: if (Transfer.Hollow(s.From) && Bin.Put(s.From) is { } shell) done.Add(s with { Old = shell }); break;
                    case Did.Move: case Did.Copy:
                        string? old = null; if (s.Old is not null && Disk.There(s.To)) { old = Bin.Put(s.To); if (old is null) { o.Problems.Add($"“{Names.Shown(Disk.Name(s.To))}” couldn't be replaced again."); continue; } }
                        var r = Transfer.Exactly(s.From, s.To, c.What == Did.Move, tell, stop); o.Problems.AddRange(r.Problems); if (r.Done.Count > 0) done.Add(r.Done[0] with { Old = old }); else if (old is { Length: > 0 }) Disk.Place(old, s.To); if (r.Cancelled) { o.Cancelled = true; return done; } break;
                    case Did.Back: Disk.Place(s.From, s.To); done.Add(s); break;
                    case Did.NewFolder: Disk.MakeFolder(s.To); done.Add(s with { Ino = Disk.Look(s.To).Ino }); break;
                    case Did.Trash: { var t = Bin.PutAll([s.From], stop); o.Problems.AddRange(t.Problems); done.AddRange(t.Done); break; }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { o.Problems.Add(e.Message); }
        }
        return done;
    }
    static bool Batch(List<(string, string)> l, Outcome o) { try { Names.RenameAll(l); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { o.Problems.Add(e.Message); return false; } }
}
