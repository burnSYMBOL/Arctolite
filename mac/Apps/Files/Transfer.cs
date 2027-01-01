using System.Text;
using Arctolite.Services;

namespace Arctolite.Files;

public enum Answer { Replace, KeepBoth, Skip, Stop, Merge }
/// <summary>Something with that name is already there. <paramref name="MayReplace"/> is false when replacing would take away what is being copied.
/// <paramref name="MayMerge"/>: both are folders, and what is in the new one can go into the old one. <paramref name="Within"/>: the folder being merged that it's in.</summary>
public sealed record Clash(string From, string Target, Seen New, Seen Old, bool MayReplace, int Left, bool MayMerge = false, string? Within = null);
/// <summary>One thing that was done. <paramref name="Old"/>: what was there before and where it is in the Trash now.
/// <paramref name="Emptied"/>: a folder whose contents were all moved into another one (each has a step of its own); its empty shell is in the Trash.</summary>
public sealed record Step(string From, string To, ulong Ino, string? Old = null, bool Emptied = false);
public readonly record struct Going(string Name, long Bytes, long OfBytes, int Items, int OfItems);
/// <summary>What came of an operation: what was done, what didn't work and why.</summary>
public sealed class Outcome { public List<Step> Done { get; } = []; public List<string> Problems { get; } = []; /// <summary>Folders that took in what was in another one of their name.</summary>
    public List<string> Merged { get; } = []; public int Skipped; public bool Cancelled; public bool Good => Problems.Count == 0 && !Cancelled; }

/// <summary>
/// Copies and moves. The rules it keeps, whatever happens:
/// nothing is ever overwritten (what is replaced goes to the Trash first, once the new one is complete);
/// a copy is made under a name of its own beside its target and only gets its real name when it is whole;
/// a move to another drive takes the original away only after the copy is complete, checked and really on the drive, and then
/// only exactly what was copied; when something goes wrong, the originals are untouched and no half copy stays.
/// Works on whatever thread it's called on: never the UI's.
/// </summary>
public sealed class Transfer
{
    /// <summary>How unfinished copies are called. Only things of this name are ever wiped.</summary>
    public const string PartName = ".arctolite-part-";
    readonly Func<Clash, (Answer Answer, bool ForAll)> _ask; readonly IProgress<Going>? _tell; readonly CancellationToken _stop; readonly Outcome _out = new();
    readonly string _id = Guid.NewGuid().ToString("N")[..12]; int _parts; IDisposable? _note;
    long _bytes, _ofBytes, _told; int _items, _ofItems; string _now = ""; Answer? _all, _allFolders; // folders that can be merged are asked about on their own: what fits a file may not fit them
    /// <summary>For the checks: called before a file is copied, and before the finished copy gets its name.</summary>
    internal static Action<string>? BeforeFile, BeforePlace; internal static bool SkipRoomCheck;

    Transfer(Func<Clash, (Answer, bool)>? ask, IProgress<Going>? tell, CancellationToken stop) { _ask = ask ?? (_ => (Answer.Skip, true)); _tell = tell; _stop = stop; }

    public static Outcome Run(IReadOnlyList<string> items, string folder, bool move, Func<Clash, (Answer, bool)>? ask = null, IProgress<Going>? tell = null, CancellationToken stop = default) => new Transfer(ask, tell, stop).All(items, folder, move);
    /// <summary>Moves or copies one thing to exactly this path (undo and redo). Never asks: something there is an error.</summary>
    public static Outcome Exactly(string from, string to, bool move, IProgress<Going>? tell = null, CancellationToken stop = default) { var t = new Transfer(null, tell, stop); return t.Guarded(Disk.Parent(to), () => t.Item(from, Disk.Parent(to), Disk.Name(to), move, exact: true)); }

    /// <summary>Copies something into an unfinished folder of our own (for a zip of several things).</summary>
    internal static Outcome Stage(string from, string stage, CancellationToken stop) { var t = new Transfer((_ => (Answer.KeepBoth, true)), null, stop); return t.Guarded(stage, () => t.Item(from, stage, null, false, false)); }

    static string Tidy(string p) => p.Length > 1 ? p.TrimEnd('/') : p; // a trailing slash would make a link into the folder it leads to

    /// <summary>Things inside another chosen folder go along with it: they aren't taken twice.</summary>
    public static List<string> Outermost(IEnumerable<string> items)
    {
        var l = items.Select(Tidy).Distinct(StringComparer.Ordinal).ToList(); var set = new HashSet<string>(l, StringComparer.Ordinal);
        return l.Where(p => { for (var up = Path.GetDirectoryName(p); up is { Length: > 1 }; up = Path.GetDirectoryName(up)) if (set.Contains(up) && Disk.Peek(up).Kind == Kind.Folder) return false; return true; }).ToList();
    }

    Outcome All(IReadOnlyList<string> items, string folder, bool move) => Guarded(folder, () =>
    {
        var list = Outermost(items); _ofItems = list.Count; Count(list, folder, move);
        for (int i = 0; i < list.Count; i++) { _stop.ThrowIfCancellationRequested(); _left = list.Count - i - 1; try { Item(list[i], folder, null, move, false); } catch (IOException e) { _out.Problems.Add(e.Message); } _items++; Tell(true); }
    });
    int _left;

    Outcome Guarded(string folder, Action act)
    {
        try
        {
            if (Guard.WhyClosed(folder) is { } no) { _out.Problems.Add(no); return _out; } if (!Disk.IsFolder(folder)) { _out.Problems.Add($"The folder “{Disk.Name(folder)}” isn't there any more."); return _out; }
            act();
        }
        catch (OperationCanceledException) { _out.Cancelled = true; }
        catch (IOException e) { _out.Problems.Add(e.Message); }
        catch (UnauthorizedAccessException) { _out.Problems.Add($"You don't have permission for “{Disk.Name(folder)}”."); }
        finally { _note?.Dispose(); }
        return _out;
    }

    /// <summary>Set for the thread that works: while it's shut, copying waits.</summary>
    [ThreadStatic] internal static ManualResetEventSlim? Go;
    void Tell(bool now = false) { while (Go is { IsSet: false } g && !_stop.IsCancellationRequested) g.Wait(200); if (_tell is null || !now && Environment.TickCount64 - _told < 80) return; _told = Environment.TickCount64; _tell.Report(new(_now, _bytes, _ofBytes, _items, _ofItems)); }

    /// <summary>How much there is to copy, and whether it fits (moves on one drive copy nothing; copies on one APFS drive take no space).</summary>
    void Count(List<string> items, string folder, bool move)
    {
        var at = Disk.Through(folder); long need = 0; bool clones = Disk.DriveOf(folder)?.Format == "apfs";
        void Walk(string p, Seen s, bool takes) { _stop.ThrowIfCancellationRequested(); if (s.Kind == Kind.File) { _ofBytes += s.Size; if (takes) need += Math.Min(s.Size, s.InCloud ? s.Size : s.Blocks * 512); } else if (s.Kind == Kind.Folder) { List<string> inside; try { inside = Disk.In(p).ToList(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; } foreach (var c in inside) Walk(c, Disk.Peek(c), takes); } }
        foreach (var i in items) { var s = Disk.Peek(i); if (move && s.Dev == at.Dev) continue; Walk(i, s, !(clones && s.Dev == at.Dev)); }
        if (need > 0 && !SkipRoomCheck && Disk.Room(folder) is var room && need > room) throw new DiskError(DiskError.NoSpace, $"There isn't enough space: {Words.Size(need)} are needed and {Words.Size(room)} are free. Nothing was {(move ? "moved" : "copied")}.");
    }

    // ───────── one thing ─────────

    void Item(string from, string folder, string? name, bool move, bool exact)
    {
        from = Tidy(from); var s = Disk.Look(from); _now = Disk.Name(from); Tell(); if (!s.Exists) throw DiskError.For(DiskError.NoEntry, _now); if (s.Kind == Kind.Other) throw new IOException($"“{_now}” isn't a file or folder, so it can't be {(move ? "moved" : "copied")}.");
        if (move && Guard.WhyFixed(from) is { } no) throw new IOException(no);
        folder = Disk.Real(folder) ?? throw DiskError.For(DiskError.NoEntry, Disk.Name(folder)); var at = Disk.Look(folder);
        if (s.Kind == Kind.Folder && Inside(folder, s)) throw new IOException($"“{_now}” can't be {(move ? "moved" : "copied")} into itself.");
        bool home = Disk.Through(Disk.Parent(from)).Is(at); name ??= _now;
        if (home && !exact) { if (move) return; name = Free(folder, name, s.Kind == Kind.Folder, copy: true); } // already there; a copy beside the original is "… copy"
        var target = Join(folder, name); bool replace = false;
        while (true)
        {
            var old = Disk.Look(target); if (exact && move && old.Is(s) && Names.SpellingOnly(_now, name)) old = default; // "photo" → "Photo"
            if (old.Exists)
            {
                if (exact) throw DiskError.For(DiskError.Exists, name);
                bool may = !old.Is(s) && !(old.Kind == Kind.Folder && Inside(Disk.Parent(from), old)) && Guard.WhyFixed(target) is null; Answer a;
                bool pair = may && s.Kind == Kind.Folder && old.Kind == Kind.Folder && !Packages.Is(_now) && !Packages.Is(name) && !old.Locked && Guard.WhyClosed(target) is null && Disk.MayChange(target) && (!move || !s.Locked && Disk.MayChange(from));
                if (pair && _merging > 0) { Merge(from, target, move); return; } // folders in a folder that is merged are merged, too
                if ((pair ? _allFolders : _all) is { } all && (all != Answer.Replace || may)) a = all; else { (a, var forAll) = _ask(new(from, target, s, old, may, _left, pair, _merging > 0 ? _within : null)); if (a == Answer.Merge && !pair) a = Answer.KeepBoth; if (forAll) { if (pair) _allFolders = a; else _all = a; } }
                if (a == Answer.Stop) throw new OperationCanceledException(); if (a == Answer.Skip) { _out.Skipped++; return; }
                if (a == Answer.Merge) { Merge(from, target, move); return; }
                if (a == Answer.KeepBoth || !may) { target = Join(folder, Free(folder, name, s.Kind == Kind.Folder, copy: false)); replace = false; } else replace = true;
            }
            else replace = false;
            try { if (move && s.Dev == at.Dev) Rename(from, target, replace); else Copy(from, s, folder, target, replace, move); return; }
            catch (DiskError e) when (e.Errno == DiskError.Exists && !exact && Disk.There(target)) { } // somebody was quicker: ask about that one
            catch (DiskError e) when (e.Errno == DiskError.CrossDrive && move) { at = at with { Dev = -1 }; }
        }
    }
    int _merging; string _within = "";

    /// <summary>
    /// Puts what is in one folder into another: each thing by itself, by the same rules as anywhere (asking when its name is
    /// taken, the Trash for what is replaced), so each can be undone. What is only in the old folder stays as it is. A moved
    /// folder that has nothing left in it goes to the Trash; with something left (skipped, or in the way), it stays.
    /// </summary>
    void Merge(string from, string target, bool move)
    {
        int was = _out.Done.Count, left = _left; var (within, ino) = (_within, Disk.Look(from).Ino); _within = target; _merging++;
        try
        {
            var inside = Listed(from).Where(p => Disk.Name(p) != ".DS_Store").Order(StringComparer.OrdinalIgnoreCase).ToList();
            for (int i = 0; i < inside.Count; i++) { _stop.ThrowIfCancellationRequested(); _left = left + inside.Count - i - 1; try { Item(inside[i], target, null, move, false); } catch (DiskError e) when (e.Errno is DiskError.NoSpace or DiskError.Quota) { throw; } catch (IOException e) { _out.Problems.Add(e.Message); } }
            if (_merging == 1 && move && Hollow(from) && Bin.Put(from) is { } shell) _out.Done.Add(new(from, target, ino, shell, Emptied: true));
        }
        finally { _merging--; _within = within; _left = left; if (_merging == 0 && _out.Done.Count > was) _out.Merged.Add(target); }
    }
    /// <summary>Nothing but folders in it, all the way down (and what Finder puts there for itself).</summary>
    internal static bool Hollow(string folder) { try { return Disk.In(folder).All(p => Disk.Name(p) == ".DS_Store" || Disk.Peek(p).Kind == Kind.Folder && Hollow(p)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }
    static string Join(string folder, string name) => folder == "/" ? "/" + name : folder + "/" + name;

    /// <summary>A folder is the given one or somewhere in it. By what is on disk, so links and spellings don't matter.</summary>
    public static bool Inside(string folder, Seen what) { for (var p = Disk.Real(folder); p is not null; p = p == "/" ? null : Disk.Parent(p)) if (Disk.Peek(p).Is(what)) return true; return false; }

    /// <summary>A name nobody has yet: "name copy", "name copy 2" for copies beside the original, else "name 2", "name 3"…</summary>
    public static string Free(string folder, string name, bool isFolder, bool copy)
    {
        if (!copy && !Disk.There(Join(folder, name))) return name; int dot = name.LastIndexOf('.'); var ext = dot > 0 && (!isFolder || Packages.Is(name)) ? name[dot..] : ""; var stem = name[..(name.Length - ext.Length)];
        for (int i = copy ? 1 : 2; ; i++)
        {
            var end = (copy ? i == 1 ? " copy" : " copy " + i : " " + i) + ext; var s = stem; while (s.Length > 1 && Encoding.UTF8.GetByteCount(s + end) > 250) { s = s[..^1]; if (char.IsHighSurrogate(s[^1])) s = s[..^1]; }
            if (!Disk.There(Join(folder, s + end))) return s + end;
        }
    }

    /// <summary>On one drive a move is a new name: it happens whole or not at all.</summary>
    void Rename(string from, string target, bool replace)
    {
        var ino = Disk.Look(from).Ino; string? old = replace ? Away(target) : null; BeforePlace?.Invoke(target);
        try { Disk.Place(from, target); } catch { Back(old, target); throw; }
        _out.Done.Add(new(from, target, ino, old));
    }
    /// <summary>Puts what is to be replaced in the Trash.</summary>
    static string Away(string target) { if (Bin.Put(target) is { } where) return where; throw new IOException($"The “{Disk.Name(target)}” that's already there couldn't be put in the Trash, so it wasn't replaced."); }
    static void Back(string? old, string target) { if (old is { Length: > 0 }) try { Disk.Place(old, target); } catch (IOException) { throw new IOException($"“{Disk.Name(target)}” couldn't be replaced. The one that was there is in the Trash."); } }

    void Copy(string from, Seen s, string folder, string target, bool replace, bool move)
    {
        if (move && Disk.DriveOf(from) is { ReadOnly: true }) throw new IOException($"The drive with “{Disk.Name(from)}” can only be read: copy it instead of moving it.");
        if (move && !Disk.MayChange(Disk.Parent(from))) throw new IOException($"“{Disk.Name(from)}” can be copied but not moved: you don't have permission to take it out of its folder.");
        _note ??= Unfinished.Note(folder, _id); var part = Join(folder, $"{PartName}{_id}-{++_parts}"); var took = new List<(string From, string To, Seen Was)>(); long before = _bytes;
        try
        {
            Tree(from, part, s, move, took, true); _now = Disk.Name(target); _stop.ThrowIfCancellationRequested();
            if (move) foreach (var (f, t, was) in took) { var c = Disk.Look(t); if (c.Kind != was.Kind || was.Kind == Kind.File && (c.Size != was.Size || Disk.AttributeSize(t, Fork) != Disk.AttributeSize(f, Fork))) throw new IOException($"The copy of “{Disk.Name(f)}” isn't complete, so “{Disk.Name(from)}” stays where it is."); }
            string? old = replace ? Away(target) : null; BeforePlace?.Invoke(target);
            try { Disk.Place(part, target); } catch { Back(old, target); throw; }
            _out.Done.Add(new(from, target, Disk.Peek(target).Ino, old));
            foreach (var (f, t, was) in took) if (was.Kind != Kind.Link && Disk.HasAcl(f) && (f != from || Guard.WhyFixed(from) is null)) Disk.CopyAcl(f, target + t[part.Length..]);
            if ((s.Flags & 6) != 0) try { Disk.SetFlags(target, Disk.Look(target).Flags & 0xFFFF | s.Flags & 6); } catch (DiskError) { }
        }
        catch { _bytes = before; Disk.Wipe(part); throw; }
        if (move) Originals(from, target, took);
    }
    const string Fork = "com.apple.ResourceFork";

    void Tree(string from, string to, Seen s, bool move, List<(string, string, Seen)> took, bool top = false)
    {
        _stop.ThrowIfCancellationRequested(); if (move && s.Locked) throw new IOException($"“{Disk.Name(from)}” is locked. Unlock it in Get Info first.");
        switch (s.Kind)
        {
            case Kind.File: OneFile(from, to, ref s, top); break;
            case Kind.Link: Disk.CopyLink(from, to); break;
            case Kind.Folder:
                if (move && !Disk.MayChange(from)) throw new IOException($"“{Disk.Name(from)}” can be copied but not moved: you don't have permission to take things out of it.");
                Disk.MakeFolder(to, priv: true); took.Add((from, to, s)); foreach (var c in Listed(from)) { var cs = Disk.Look(c); if (!cs.Exists) continue; var ct = to + "/" + Disk.Name(c); if (Disk.Peek(ct).Exists) throw new IOException($"That drive can't tell “{Disk.Name(c)}” from another name in “{Disk.Name(from)}”, so the folder wasn't {(move ? "moved" : "copied")}."); Tree(c, ct, cs, move, took); }
                Disk.CopyFolderFacts(from, to); Fix(to, s, top); return;
            default: throw new IOException($"“{Disk.Name(from)}” isn't a file or folder, so it can't be {(move ? "moved" : "copied")}.");
        }
        took.Add((from, to, s));
    }
    static List<string> Listed(string folder) { try { return Disk.In(folder).ToList(); } catch (UnauthorizedAccessException) { throw DiskError.For(DiskError.Denied, Disk.Name(folder)); } }

    void OneFile(string from, string to, ref Seen s, bool top)
    {
        for (int attempt = 0; ; attempt++)
        {
            _now = Disk.Name(from); Tell(); BeforeFile?.Invoke(from); long at = _bytes; Disk.CopyFile(from, to, _stop, n => { _bytes += n; Tell(); });
            var now = Disk.Look(from); var c = Disk.Look(to); if (now.Unchanged(s) && c.Size == s.Size) { _bytes = at + s.Size; Tell(); Fix(to, s, top); return; }
            _bytes = at; if (attempt < 2 && now.Kind == Kind.File) { Disk.Wipe(to); s = now; continue; }
            throw new IOException(now.Exists ? $"“{Disk.Name(from)}” keeps changing while it's being copied. Close what is writing to it and try again." : $"“{Disk.Name(from)}” went away while it was being copied.");
        }
    }
    /// <summary>The creation date isn't always taken over; a lock would be in the way of the rest and is set at the end.</summary>
    static void Fix(string to, Seen s, bool top)
    {
        var c = Disk.Look(to); if (c.Locked) Disk.SetFlags(to, c.Flags & 0xFFF9);
        if (Math.Abs(c.CreatedNs - s.CreatedNs) > 1000 && s.CreatedNs != 0) try { File.SetCreationTimeUtc(to, s.Created.ToUniversalTime()); if (Disk.Look(to).ModifiedNs != s.ModifiedNs) File.SetLastWriteTimeUtc(to, s.Modified.ToUniversalTime()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (c.Locked && !top) Disk.SetFlags(to, c.Flags & 0xFFFF);
    }

    /// <summary>The copy is whole: takes away exactly what was copied, file by file. What changed or came meanwhile stays.</summary>
    void Originals(string from, string target, List<(string From, string To, Seen Was)> took)
    {
        Disk.Settle(target); var stayed = new List<string>();
        for (int i = took.Count - 1; i >= 0; i--)
        {
            var (f, _, was) = took[i]; if (was.Kind == Kind.Folder) continue; var now = Disk.Peek(f); if (!now.Exists) continue;
            if (!now.Unchanged(was) && Disk.Name(f) != ".DS_Store") { stayed.Add(Disk.Name(f)); continue; } try { Disk.RemoveFile(f); } catch (DiskError) { stayed.Add(Disk.Name(f)); }
        }
        // Folders last, inner ones first; one with something new in it isn't empty and stays.
        for (int i = took.Count - 1; i >= 0; i--) { var (f, _, was) = took[i]; if (was.Kind != Kind.Folder || !Disk.Peek(f).Is(was) || Disk.RemoveEmpty(f)) continue; if (Disk.Peek(f + "/.DS_Store").Kind == Kind.File && OnlyFinders(f)) { try { Disk.RemoveFile(f + "/.DS_Store"); } catch (DiskError) { } if (Disk.RemoveEmpty(f)) continue; } if (stayed.Count == 0) stayed.Add(Disk.Name(f)); }
        if (stayed.Count > 0) _out.Problems.Add($"“{Disk.Name(from)}” was copied completely, but {(stayed.Count == 1 ? $"“{stayed[0]}”" : $"{stayed.Count} things")} also stayed in the old place, because {(stayed.Count == 1 ? "it" : "they")} changed meanwhile or can't be removed.");
    }
    static bool OnlyFinders(string folder) { try { return Disk.In(folder).All(p => Disk.Name(p) == ".DS_Store"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }
}

/// <summary>The Trash, for files, folders and links (the link itself, never what it leads to).</summary>
public static class Bin
{
    /// <summary>Puts something in the Trash and says where it is there ("" when macOS doesn't say); null when it couldn't.</summary>
    public static string? Put(string path) { var was = Disk.Peek(path); if (!was.Exists || (was.Kind == Kind.Link && !Mac.Quiet ? Link(path) : Mac.Trash(path, out var w) ? w ?? "" : null) is not { } where) return null; return Disk.Peek(path).Is(was) ? null : where; }
    /// <summary>A link that leads to a folder must not be taken for that folder: macOS is told it's no folder.</summary>
    static unsafe string? Link(string path) => Mac.Pool(() => { nint err = 0, to = 0; return (byte)Mac.Send(Mac.Send(Mac.C("NSFileManager"), Mac.S("defaultManager")), Mac.S("trashItemAtURL:resultingItemURL:error:"), Mac.Send(Mac.C("NSURL"), Mac.S("fileURLWithPath:isDirectory:"), Mac.Str(path), 0), (nint)(&to), (nint)(&err)) != 0 ? to == 0 ? "" : Mac.Text(Mac.Send(to, Mac.S("path"))) : null; });

    /// <summary>Puts everything chosen in the Trash; what can't go stays and is told.</summary>
    public static Outcome PutAll(IReadOnlyList<string> items, CancellationToken stop = default)
    {
        var o = new Outcome();
        foreach (var p in Transfer.Outermost(items))
        {
            if (stop.IsCancellationRequested) { o.Cancelled = true; break; }
            try { var s = Disk.Look(p); if (!s.Exists) { o.Problems.Add($"“{Disk.Name(p)}” isn't there any more."); continue; } if (Guard.WhyFixed(p) is { } no) { o.Problems.Add(no); continue; } if (Put(p) is { } where) o.Done.Add(new(p, where, s.Ino)); else o.Problems.Add($"“{Disk.Name(p)}” couldn't be put in the Trash (some drives have none), so it's still where it was."); }
            catch (IOException e) { o.Problems.Add(e.Message); }
        }
        if (o.Done.Count > 0) TrashCan.Note(o.Done); return o;
    }
}
