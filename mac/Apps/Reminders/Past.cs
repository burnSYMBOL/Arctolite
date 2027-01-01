using System.Text.Json;
using Arctolite.Core.Apps.Reminders;

namespace Arctolite.UI.Apps.Reminders;

/// <summary>
/// What changed between one save and the next: gives each changed reminder its time (Apple Reminders asks for it), and
/// keeps the last hundred steps so ⌘Z takes them back. Only the changed reminders are kept, not the whole list.
/// </summary>
static class Past
{
    /// <summary>How reminders were before (null: not there), and the lists if they changed.</summary>
    public sealed record Step(Dictionary<string, string?> Items, string? Lists);
    const int Most = 100;
    static Dictionary<string, string> _was = new(); static string _lists = "";
    static readonly List<Step> Undone = [], Done = [];

    static string Text(Reminder r) { var m = r.Modified; r.Modified = null; var s = JsonSerializer.Serialize(r); r.Modified = m; return s; }
    public static void Start(RemindersData d) { _was = new(); foreach (var r in d.Items) _was[r.Id] = Text(r); _lists = JsonSerializer.Serialize(d.Lists); Done.Clear(); Undone.Clear(); }

    /// <summary>Compares with the last save. Null: nothing changed.</summary>
    static Step? Look(RemindersData d)
    {
        var before = new Dictionary<string, string?>(); var here = new HashSet<string>(); var now = DateTime.UtcNow;
        foreach (var r in d.Items) { here.Add(r.Id); var t = Text(r); if (_was.TryGetValue(r.Id, out var o) && o == t) continue; before[r.Id] = o; r.Modified = now; _was[r.Id] = t; }
        foreach (var gone in _was.Keys.Where(k => !here.Contains(k)).ToList()) { before[gone] = _was[gone]; _was.Remove(gone); }
        var lists = JsonSerializer.Serialize(d.Lists); string? had = lists == _lists ? null : _lists; _lists = lists; return before.Count == 0 && had is null ? null : new(before, had);
    }
    /// <param name="own">The person did it (so it can be taken back); false for what comes from Apple Reminders.</param>
    public static Step? Note(RemindersData d, bool own)
    {
        if (Look(d) is not { } s) return null; if (!own) return s; Done.Add(s); if (Done.Count > Most) Done.RemoveAt(0); Undone.Clear(); return s;
    }
    public static bool CanUndo => Done.Count > 0; public static bool CanRedo => Undone.Count > 0;
    static Step? Apply(RemindersData d, Step s)
    {
        foreach (var (id, before) in s.Items)
        {
            var at = d.Items.FindIndex(r => r.Id == id); var now = at >= 0 ? d.Items[at] : null; if (at >= 0) d.Items.RemoveAt(at);
            if (before is null) { if (now is not null) RemindersApp.Bin(now); continue; } // it wasn't there: nothing is ever lost, it can be put back
            var r = JsonSerializer.Deserialize<Reminder>(before)!; if (at >= 0) d.Items.Insert(at, r); else d.Items.Add(r); d.Deleted?.RemoveAll(x => x.Id == id);
        }
        if (s.Lists is { } l) d.Lists = JsonSerializer.Deserialize<List<ReminderList>>(l)!; return Look(d);
    }
    public static bool Undo(RemindersData d, Step? which = null) { var s = which ?? Done.LastOrDefault(); if (s is null) return false; Done.Remove(s); if (Apply(d, s) is { } back) Undone.Add(back); return true; }
    public static bool Redo(RemindersData d) { if (Undone.LastOrDefault() is not { } s) return false; Undone.Remove(s); if (Apply(d, s) is { } back) Done.Add(back); return true; }
}
