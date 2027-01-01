using Arctolite.Services;
using Arctolite.Files;
using Arctolite.UI.Apps;

namespace Arctolite.UI;

/// <summary>Arctolite Files: the Trash. Putting back, and the only two things that delete for good, which always ask first.</summary>
public sealed partial class FilesWindow
{
    static Thrown Thrown_(Entry e) => new(e.Path, e.From, e.When ?? e.Modified);
    async Task PutBack(bool choose = false)
    {
        var l = _active.Chosen; if (l.Count == 0) return; string? to = null; if (choose) { if (await Pick.Folder(this, "Put back to…") is not { } p) return; to = p.Length > 1 ? p.TrimEnd('/') : p; }
        else if (l.Count == 1 && l[0].From is null) { if (!await Sheets.Confirm("Where should it go?", $"macOS didn't note where “{l[0].Shown}” was. Choose a folder for it.", "Choose…")) return; await PutBack(true); return; }
        var o = await Job("Putting back", (_, _, stop) => TrashCan.Back(l.Select(Thrown_).ToList(), to, stop)); if (o is null) return; if (o.Done.Count > 0) FilesApp.History.Add(Did.Back, Many(o.Done, "put back"), o.Done); await Tell(o, Many(o.Done, o.Done.Count == 1 ? $"is back in “{Place.Title(Disk.Parent(o.Done[0].To))}”" : "put back")); if (_active.Folder is not null) await _active.Refresh();
    }
    static string Things(int n) => n == 1 ? "1 thing" : $"{n:N0} things";
    /// <summary>Deletes what is chosen for good, after asking.</summary>
    async Task DeleteNow(IReadOnlyList<string>? these = null)
    {
        var l = these ?? _active.Chosen.Select(c => c.Path).ToList(); if (l.Count == 0 || _active.InArchive) return; if (l.Where(p => !TrashCan.Holds(p)).Select(Guard.WhyFixed).FirstOrDefault(x => x is not null) is { } no) { Toast(no); return; } var (n, size) = await Task.Run(() => TrashCan.Measure(l)); var pane = _active;
        if (!await Sheets.Confirm(l.Count == 1 ? $"Delete “{Names.Shown(Disk.Name(l[0]))}” for good?" : $"Delete {l.Count:N0} items for good?", $"{Things(n)}{(size > 0 ? $", {Words.Size(size)}" : "")}. This can't be undone{(TrashCan.Holds(l[0]) ? "" : ": it doesn't go to the Trash")}.", l.Count == 1 ? "Delete" : $"Delete {l.Count:N0}", danger: true)) return;
        var o = await Job("Deleting", (_, tell, stop) => TrashCan.Delete(l, tell, stop)); await pane.Refresh(); await Tell(o, Gone(o), false);
    }
    static string Gone(Outcome? o) => o?.Done.Count == 1 ? $"“{Names.Shown(Disk.Name(o.Done[0].From))}” is gone" : $"{Things(o?.Done.Count ?? 0)} deleted";
    public async Task EmptyTrash()
    {
        List<string> l; try { l = await Task.Run(() => TrashCan.All().Select(t => t.Path).ToList()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (await Sheets.Confirm("macOS keeps the Trash private", "Files may only empty it once it has Full Disk Access. Finder can do it without.", "Open the Trash in Finder")) Native.TrashInFinder(); return; }
        if (l.Count == 0) { Toast("The Trash is empty."); return; } var (n, size) = await Task.Run(() => TrashCan.Measure(l));
        if (!await Sheets.Confirm("Empty the Trash?", $"{(l.Count == 1 ? "1 item" : $"{l.Count:N0} items")}{(n > l.Count ? $" with {Things(n)} in all" : "")}, {Words.Size(size)}, will be deleted for good. This can't be undone.", $"Delete {(l.Count == 1 ? "1 item" : $"{l.Count:N0} items")}", danger: true)) return;
        var o = await Job("Emptying the Trash", (_, tell, stop) => TrashCan.Delete(l, tell, stop)); foreach (var p in Panes) if (p.InTrash) await p.Refresh(); await Tell(o, o?.Problems.Count > 0 ? Gone(o) : "The Trash is empty", false);
    }
    List<MenuItemSpec> TrashItems(FilePane p, List<Entry> l)
    {
        var paths = l.Select(x => x.Path).ToList(); var m = new List<MenuItemSpec> { new("sf:arrow.uturn.backward", "Put back", () => _ = PutBack(), Hint: "⌘⌫"), new("sf:folder", "Put back to…", () => _ = PutBack(true)), new("sf:eye", "Quick Look", QuickLook, Hint: "Space"), new("sf:info.circle", "Get info", () => _ = GetInfo(), l.Count == 1, Hint: "⌘I"), new("sf:macwindow", "Show in Finder", () => Native.Reveal(paths[0])) }; if (l is [{ IsFolder: true } f]) m.Insert(0, new("sf:arrow.up.forward.square", "Look inside", () => _ = p.Go(f.Path))); m.Add(Line); m.Add(new("sf:trash.slash", "Delete immediately…", () => _ = DeleteNow(paths), Danger: true, Hint: "⌥⌘⌫")); return m;
    }
    void TrashMenu() => ShowMenu([new("sf:plus.square.on.square", "Open in a new tab", () => _active.AddTab(Place.Trash, true)), new("sf:macwindow", "Show in Finder", Native.TrashInFinder), Line, new("sf:trash.slash", "Empty Trash…", () => _ = EmptyTrash(), Danger: true, Hint: "⇧⌘⌫")], null);

    /// <summary>All tags of something, in words.</summary>
    internal static string TagsOf(Entry e) => string.Join(", ", Enumerable.Range(0, 7).Where(i => (e.Tags & 1 << i) != 0).Select(TagCalled).Concat(e.Labels));
    internal void Sidebars() => EachWindow(w => w.BuildSidebar());
}
