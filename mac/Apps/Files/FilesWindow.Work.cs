using Arctolite.Files;
using Arctolite.Services;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;

namespace Arctolite.UI;

/// <summary>Arctolite Files: everything that does something with files. One thing at a time, never on the UI thread, with undo.</summary>
public sealed partial class FilesWindow
{
    static nint _board; static List<string> _copied = []; static bool _cut; static readonly SemaphoreSlim Turn = new(1);
    bool _closing; public bool Busy_ => _doing.Count > 0; readonly List<Doing> _doing = [];
    /// <summary>One thing being done, or waiting for its turn.</summary>
    sealed class Doing(string title, bool holds) { public readonly string Title = title; public readonly bool Holds = holds; public readonly CancellationTokenSource Stop = new(); public readonly ManualResetEventSlim Go = new(true); public bool Started, Shown; public Border? Bar; public GlassButton? Pause; public TextBlock? Detail; }

    // ───────── one job after the other ─────────

    /// <summary>
    /// Does something in the background: a bar with Pause and Cancel when it takes longer, then what came of it. While
    /// something is being done the next one waits in line, below it.
    /// </summary>
    async Task<Outcome?> Job(string title, Func<Func<Clash, (Answer, bool)>, IProgress<Going>, CancellationToken, Outcome> work, bool pause = false)
    {
        var j = new Doing(title, pause); _doing.Add(j); var stop = j.Stop; var name = Ui.Text(title, 13, P.Text, FontWeight.SemiBold); var detail = j.Detail = Ui.Text("Waiting for its turn", 12, P.SubText); name.TextTrimming = detail.TextTrimming = TextTrimming.CharacterEllipsis; var fill = new Border { Background = P.AccentInk, CornerRadius = new(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; var track = new Grid { Height = 6, Margin = new(0, 6, 0, 2), IsVisible = false }; track.Children.Add(new Border { Background = Skin.Track, CornerRadius = new(3) }); track.Children.Add(fill);
        var d = new DockPanel(); var no = new GlassButton(null, "Cancel") { Margin = new(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; no.Click += () => { stop.Cancel(); j.Go.Set(); detail.Text = "Stopping…"; no.IsEnabled = false; j.Pause?.IsEnabled = false; }; DockPanel.SetDock(no, Dock.Right); d.Children.Add(no); if (pause) { var hold = j.Pause = new GlassButton("sf:pause.fill", "Pause", glyphSize: 12) { Margin = new(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; hold.Click += () => { if (j.Go.IsSet) { j.Go.Reset(); hold.Text = "Go on"; hold.GlyphText = "sf:play.fill"; detail.Text = "Paused"; } else { hold.Text = "Pause"; hold.GlyphText = "sf:pause.fill"; detail.Text = "Going on…"; j.Go.Set(); } }; DockPanel.SetDock(hold, Dock.Right); d.Children.Add(hold); } var s = new StackPanel { Margin = new(8, 2, 0, 2) }; s.Children.Add(name); s.Children.Add(track); s.Children.Add(detail); d.Children.Add(s); j.Bar = Bar(d);
        var tell = new Progress<Going>(g => { if (stop.IsCancellationRequested || !j.Go.IsSet) return; double k = g.OfBytes > 0 ? (double)g.Bytes / g.OfBytes : g.OfItems > 0 ? (double)g.Items / g.OfItems : 0; fill.Width = track.Bounds.Width * Math.Clamp(k, 0, 1); detail.Text = (g.OfItems > 1 ? $"{Math.Min(g.Items + 1, g.OfItems):N0} of {g.OfItems:N0} · " : "") + (g.OfBytes > 0 ? $"{Words.Size(g.Bytes)} of {Words.Size(g.OfBytes)} · " : "") + Names.Shown(g.Name); });
        async void Later() { await Task.Delay(400); if (_doing.Contains(j)) { j.Shown = true; Bars(); } } Later();
        try
        {
            try { await Turn.WaitAsync(stop.Token); } catch (OperationCanceledException) { return new Outcome { Cancelled = true }; }
            try { j.Started = true; track.IsVisible = true; if (j.Go.IsSet) detail.Text = "Getting ready…"; return await Task.Run(() => { Transfer.Go = j.Go; try { return work(AskClash, tell, stop.Token); } finally { Transfer.Go = null; } }, CancellationToken.None); } catch (OperationCanceledException) { return new Outcome { Cancelled = true }; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { var o = new Outcome(); o.Problems.Add(e.Message); return o; } finally { Turn.Release(); }
        }
        finally { _doing.Remove(j); foreach (var w in Open_) foreach (var p in w.Panes) if (p.Folder is not null || p.InTrash) _ = p.Refresh(); Bars(); }
    }
    /// <summary>What is being done and what waits, below each other.</summary>
    Control? Jobs()
    {
        var l = _doing.Where(j => j.Shown).ToList(); if (l.Count == 0) return null; var s = new StackPanel(); foreach (var j in l.Take(4)) { (j.Bar!.Parent as Panel)?.Children.Remove(j.Bar); s.Children.Add(j.Bar); } if (l.Count > 4) { var t = Ui.Text($"and {l.Count - 4:N0} more waiting", 12, P.SubText); t.Margin = new(24, 0, 0, 10); s.Children.Add(t); } return s;
    }
    async void OnClosing(object? _, WindowClosingEventArgs e)
    {
        if (!Busy_) { if (Open_.Count == 1) SaveTabs(); return; } e.Cancel = true; if (_closing) return; _closing = true; try { if (!await Sheets.Confirm("Stop what's being done?", "Files are still being copied or moved. If you stop, the originals stay where they are and no half copies are left.", "Stop and close", danger: true, cancel: "Keep going")) return; foreach (var j in _doing.ToList()) { j.Stop.Cancel(); j.Go.Set(); } while (Sheets.CancelTop()) { } while (Busy_) await Task.Delay(50); Close(); } finally { _closing = false; }
    }

    /// <summary>Called by the copying thread, which waits for the answer.</summary>
    (Answer, bool) AskClash(Clash c) => Dispatcher.UIThread.InvokeAsync(() => ClashSheet(c)).GetAwaiter().GetResult();
    async Task<(Answer, bool)> ClashSheet(Clash c)
    {
        var name = Names.Shown(Disk.Name(c.Target)); bool all = false; var a = await Sheets.Show<Answer?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header($"“{name}” is already there", (c.Within is { } w ? $"In “{Names.Shown(Disk.Name(w))}”. " : "") + (c.MayMerge ? "Merging puts what's in the new folder into the one that's there, and asks about files of the same name. Replacing moves the whole old folder to the Trash." : c.MayReplace ? "Replacing moves the one that's there to the Trash." : c.Old.Locked ? "The one that's there is locked, so it can't be replaced." : "The one that's there can't be replaced.")));
            void Row(string what, Seen x, bool newer) { var d = new DockPanel { Margin = new(0, 0, 0, 8) }; var l = Ui.Text(what, 13, Skin.SubText); l.Width = 110; DockPanel.SetDock(l, Dock.Left); d.Children.Add(l); d.Children.Add(Ui.Text((x.Kind == Kind.Folder ? "Folder" : Words.Size(x.Size)) + " · " + Words.Date(x.Modified) + (newer ? "  (newer)" : ""), 13, null, newer ? FontWeight.SemiBold : null, wrap: true)); s.Children.Add(d); } Row("Already there", c.Old, c.Old.ModifiedNs > c.New.ModifiedNs); Row(_verb, c.New, c.New.ModifiedNs > c.Old.ModifiedNs); if (c.New.Kind == Kind.Folder && c.Old.Kind == Kind.Folder && c.MayReplace && !c.MayMerge) s.Children.Add(Ui.Text("The whole folder is replaced: what's only in the old one goes to the Trash with it.", 12, Skin.SubText, wrap: true));
            if (c.Left > 0) { var box = new GlassCheckBox(c.MayMerge ? "Do the same for other folders that are there too" : c.Left == 1 ? "Do the same for the other one, if it's there too" : $"Do the same for the other {c.Left:N0}, where they're there too", null, false); box.Changed += v => all = v; s.Children.Add(box); }
            GlassButton B(string t, Answer x, bool accent = false, bool danger = false) { var b = new GlassButton(null, t, accent, danger); b.Click += () => done(x); return b; } var row = c.MayMerge ? new[] { B("Stop", Answer.Stop), B("Skip", Answer.Skip), B("Replace", Answer.Replace, danger: true), B("Keep both", Answer.KeepBoth), B("Merge", Answer.Merge, true) } : c.MayReplace ? new[] { B("Stop", Answer.Stop), B("Skip", Answer.Skip), B("Replace", Answer.Replace, danger: true), B("Keep both", Answer.KeepBoth, true) } : [B("Stop", Answer.Stop), B("Skip", Answer.Skip), B("Keep both", Answer.KeepBoth, true)]; s.Children.Add(SheetHost.Buttons(row)); return s;
        }, 520); return (a ?? Answer.Stop, all);
    }
    string _verb = "To be copied";

    /// <summary>Says what came of something: how much was done (with Undo), what didn't work and why.</summary>
    async Task Tell(Outcome? o, string done, bool undo = true)
    {
        if (o is null) return; var bits = done; if (o.Skipped > 0) bits = o.Done.Count == 0 ? (o.Skipped == 1 ? "It was skipped" : $"{o.Skipped:N0} were skipped") : bits + $", {o.Skipped:N0} skipped"; if (o.Cancelled) bits = o.Done.Count == 0 ? "Stopped. Nothing was changed." : bits + ", then stopped"; if (o.Problems.Count == 0) { if (o.Done.Count > 0 && undo) Toast(bits, "Undo", () => _ = Undo()); else Toast(bits); return; }
        if (o.Problems.Count == 1 && o.Done.Count == 0) { await Sheets.Confirm("That didn't work", o.Problems[0], "OK", cancel: "Close"); return; }
        await Sheets.Show<bool?>(ok => { var s = new StackPanel(); s.Children.Add(SheetHost.Header(o.Problems.Count == 1 ? "One thing didn't work" : $"{o.Problems.Count:N0} things didn't work", o.Done.Count > 0 ? bits + "." : null)); var l = new StackPanel(); foreach (var p in o.Problems.Take(200)) { var t = Ui.Text(p, 13, wrap: true); t.Margin = new(0, 0, 0, 8); l.Children.Add(t); } s.Children.Add(new ScrollViewer { Content = l, MaxHeight = 300 }); var b = new GlassButton(null, "OK", accent: true); b.Click += () => ok(true); s.Children.Add(SheetHost.Buttons(b)); return s; }, 520);
    }
    static string Many(IReadOnlyList<Step> l, string verb) => l.Count == 1 ? $"“{Names.Shown(Disk.Name(l[0].To.Length > 0 ? l[0].To : l[0].From))}” {verb}" : $"{Words.Count(l.Count)} {verb}";

    // ───────── copy, move, the Trash ─────────

    public async Task Send(IReadOnlyList<string> files, string folder, bool move, FilePane? show = null)
    {
        if (files.Count == 0) return; _verb = move ? "To be moved" : "To be copied"; if (move && files.All(f => Disk.Parent(f) == folder)) { Toast("It's already there."); return; } var o = await Job((move ? "Moving to " : "Copying to ") + $"“{Place.Title(folder)}”", (ask, tell, stop) => Transfer.Run(files, folder, move, ask, tell, stop), pause: true); if (o is null) return; if (o.Done.Count > 0) FilesApp.History.Add(move ? Did.Move : Did.Copy, Many(Tops(o, folder), Merged(o, folder) ?? (move ? "moved" : "copied")), o.Done);
        if (move && _cut && o.Done.Count > 0) Forget(); show ??= Panes.FirstOrDefault(p => p.Folder == folder); if (show?.Folder == folder && o.Done.Count > 0) { await show.Refresh(); show.Grid_.Select(Tops(o, folder).Select(d => d.To), true); } await Tell(o, Many(Tops(o, folder), Merged(o, folder) is { } m ? $"{m} with the one in “{Place.Title(folder)}”" : move ? $"moved to “{Place.Title(folder)}”" : $"copied to “{Place.Title(folder)}”"));
    }
    /// <summary>What was done as the person sees it: a merged folder is one thing, whatever went into it.</summary>
    static List<Step> Tops(Outcome o, string folder) { if (o.Merged.Count == 0) return o.Done; bool In(string p) => o.Merged.Any(m => p == m || p.StartsWith(m + "/", StringComparison.Ordinal)); return [.. o.Done.Where(d => !In(d.To)), .. o.Merged.Select(m => new Step("", m, 0))]; }
    static string? Merged(Outcome o, string folder) => o.Merged.Count > 0 && Tops(o, folder).Count == o.Merged.Count ? "merged" : null;
    public Task DropInto(IReadOnlyList<string> files, string folder, bool move) => Send(files, folder, move);
    async Task SendTo(bool move) { var files = _active.Chosen.Select(c => c.Path).ToList(); if (files.Count == 0) return; var to = await Pick.Folder(this, $"{(move ? "Move" : "Copy")} {(files.Count == 1 ? $"“{Names.Shown(Disk.Name(files[0]))}”" : Words.Count(files.Count))} to…"); if (to is not null) await Send(files, to.Length > 1 ? to.TrimEnd('/') : to, move); }
    async Task Duplicate() { var files = _active.Chosen.Select(c => c.Path).ToList(); if (files.Count > 0 && _active.Folder is { } f) await Send(files, f, false, _active); }

    public async Task Trash(IReadOnlyList<string> files)
    {
        if (files.Count == 0) return; if (files.Count > 200 && !await Sheets.Confirm($"Move {files.Count:N0} items to the Trash?", "You can get them back from there.", "Move to Trash", danger: true)) return; var pane = _active; int at = pane.Grid_.Items.ToList().FindIndex(i => files.Contains(i.Path)); var o = await Job("Moving to the Trash", (_, _, stop) => Bin.PutAll(files, stop)); if (o is null) return; if (o.Done.Count > 0) FilesApp.History.Add(Did.Trash, Many(o.Done.Select(d => d with { To = "" }).ToList(), "moved to the Trash"), o.Done);
        await pane.Refresh(); if (o.Problems.Count > 0 && files.Where(f => Disk.There(f) && Guard.WhyFixed(f) is null).ToList() is { Count: > 0 } left && left.All(NoTrash)) { if (await Sheets.Confirm("This drive has no Trash", $"{(left.Count == 1 ? $"“{Names.Shown(Disk.Name(left[0]))}”" : Words.Count(left.Count))} can only be deleted for good there.", "Delete…", danger: true)) await DeleteNow(left); return; }
        await Tell(o, Many(o.Done.Select(d => d with { To = "" }).ToList(), "moved to the Trash"));
    }

    /// <summary>For the checks: says of a file that its drive has no Trash.</summary>
    internal static Func<string, bool>? NoTrashStandIn; static bool NoTrash(string f) => NoTrashStandIn?.Invoke(f) ?? Disk.DriveOf(f) is { Local: false } || f.StartsWith("/Volumes/");

    async Task Undo() { if (FilesApp.History.Next is null) { Toast("There's nothing to undo."); return; } string label = ""; var o = await Job("Undoing", (_, tell, stop) => { var r = FilesApp.History.Back(tell, stop); label = r?.What.Label ?? ""; if (r?.What is { What: Did.Move or Did.Rename } c) _copied = Follow(c.Steps, true); return r?.Came ?? new Outcome(); }); if (o is null) return; foreach (var p in Panes) if (p.Folder is null) await p.Reload(); await Tell(o, "Undone: " + label, false); }
    async Task Redo() { if (FilesApp.History.NextRedo is null) { Toast("There's nothing to do again."); return; } string label = ""; var o = await Job("Doing it again", (_, tell, stop) => { var r = FilesApp.History.Again(tell, stop); label = r?.What.Label ?? ""; if (r?.What is { What: Did.Move or Did.Rename } c) _copied = Follow(c.Steps, false); return r?.Came ?? new Outcome(); }); await Tell(o, "Done again: " + label, false); }

    // ───────── names, new folders ─────────

    public Task<string?> Ask(string title, string label, string text, string ok, int? select = null) => Sheets.Prompt(title, label, text, ok, select);
    async Task NewFolder()
    {
        if (_active.Folder is not { } f) { Toast("Open a folder first."); return; } if (Guard.WhyClosed(f) is { } no) { Toast(no); return; } var name = await Ask("New folder", "Name", "New folder", "Make it"); if (name is null) return; Step? s = null; var pane = _active;
        var o = await Job("Making a folder", (_, _, _) => { var n = Names.Typed(name); if (Disk.There(Path.Combine(f, n)) && n != "New folder") throw new IOException($"Something called “{name}” is already there."); s = Names.NewFolder(f, n); return new Outcome(); }); if (s is not null) { FilesApp.History.Add(Did.NewFolder, $"“{Names.Shown(Disk.Name(s.To))}” made", [s]); await pane.Refresh(); pane.Grid_.Select([s.To], true); pane.Grid_.Focus(); } else await Tell(o, "");
    }
    async Task Rename()
    {
        if (_active.InArchive) return; var l = _active.Chosen; var pane = _active; if (l.Count == 0) return; List<Step>? done = null;
        if (l.Count > 1) done = await BatchRenameSheet.Show(Sheets, l);
        else
        {
            var e = l[0]; if (Guard.WhyFixed(e.Path) is { } no) { Toast(no); return; } int stem = e.IsFolder ? e.Shown.Length : e.Shown.LastIndexOf('.') is > 0 and var d ? d : e.Shown.Length; var name = await Ask("Rename", "Name", e.Shown, "Rename", stem); if (name is null || name == e.Shown) return; string oldExt = e.Ext, newExt = Path.GetExtension(name).ToLowerInvariant();
            if (!e.IsFolder && oldExt.Length > 1 && oldExt != newExt && !await Sheets.Confirm(newExt.Length > 1 ? $"Change “{oldExt}” to “{newExt}”?" : $"Take “{oldExt}” away?", "The file may open in another app afterwards, or in none.", "Change it")) return; var o = await Job("Renaming", (_, _, _) => { done = [Names.Rename(e.Path, name)]; return new Outcome(); }); if (o is { Problems.Count: > 0 }) { await Tell(o, ""); return; }
        }
        if (done is not { Count: > 0 }) return; FilesApp.History.Add(Did.Rename, done.Count == 1 ? $"“{Names.Shown(Disk.Name(done[0].From))}” renamed" : $"{done.Count:N0} renamed", done); _copied = Follow(done, false); if (pane.Folder is not null) await pane.Refresh(); else await pane.Reload(); pane.Grid_.Select(done.Select(s => s.To), true); if (done.Count > 1) Toast($"{done.Count:N0} renamed", "Undo", () => _ = Undo());
    }

    // ───────── the clipboard ─────────

    /// <summary>What was copied keeps being copied when it gets another name.</summary>
    static List<string> Follow(IReadOnlyList<Step> l, bool back) => _copied.Select(c => l.Where(s => (back ? s.To : s.From) == c).Select(s => back ? s.From : s.To).FirstOrDefault() ?? c).ToList();
    /// <summary>macOS counts every change of the clipboard: the same number means it still holds what was put there here.</summary>
    static nint Count() => MacApp.Headless ? 0 : Mac.Pool(() => Mac.Send(Mac.Send(Mac.C("NSPasteboard"), Mac.S("generalPasteboard")), Mac.S("changeCount")));
    static void Forget() { _copied = []; _cut = false; EachWindow(w => { foreach (var p in w.Panes) p.Grid_.Faint([]); }); }
    async Task<IStorageItem?> Item(string path) { var u = new Uri("file://" + Uri.EscapeDataString(path).Replace("%2F", "/")); return Disk.Peek(path).Kind == Kind.Folder ? await StorageProvider.TryGetFolderFromPathAsync(u) : await StorageProvider.TryGetFileFromPathAsync(u); }
    async Task<DataTransfer> Transferable(IEnumerable<string> files) { var data = new DataTransfer(); foreach (var f in files) if (await Item(f) is { } i) { var d = new DataTransferItem(); d.SetFile(i); data.Add(d); } return data; }
    async Task Copy(bool cut)
    {
        if (_active.InArchive) return; var l = _active.Chosen.Select(c => c.Path).ToList(); if (l.Count == 0) return; if (cut && l.Select(Guard.WhyFixed).FirstOrDefault(x => x is not null) is { } no) { Toast(no); return; } _copied = l; _cut = cut; EachWindow(w => { foreach (var p in w.Panes) p.Grid_.Faint(cut ? l : []); });
        try { if (Clipboard is { } board) await board.SetDataAsync(await Transferable(l)); _board = Count(); } catch (Exception e) when (e is InvalidOperationException or IOException or NotSupportedException or System.Runtime.InteropServices.COMException) { Log.Note("Copy: " + e.GetType().Name); } if (Picking) SetPicking(false); else _active.Grid_.SelectNone(); Toast(cut ? $"Cut. Open a folder and choose Move here (⌘V)." : "Copied. Open a folder and choose Paste here (⌘V).");
    }
    /// <summary>Files from the clipboard, copied here or in Finder. Looked at only when pasting.</summary>
    async Task Paste(bool move)
    {
        if (_active.Folder is not { } f) { Toast("Open a folder first."); return; } List<string> files = []; bool ours = _copied.Count > 0 && Count() == _board; if (!ours) try { if (Clipboard is { } b && await b.TryGetFilesAsync() is { } got) files = got.Select(i => i.TryGetLocalPath()).OfType<string>().Select(p => p.Length > 1 ? p.TrimEnd('/') : p).ToList(); } catch (Exception e) when (e is InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException) { Log.Note("Paste: " + e.GetType().Name); }
        if (ours) files = _copied; else if (_copied.Count > 0) Forget(); if (files.Count == 0) { Toast("There are no files on the clipboard."); return; } if (ours && _cut) move = true; await Send(files, f, move, _active);
    }
    public async Task CopyPaths(IReadOnlyList<string> l) { if (l.Count == 0) return; await Ui.Copy(this, string.Join('\n', l)); Toast(l.Count == 1 ? "Path copied" : $"{l.Count:N0} paths copied"); }

    // ───────── dragging ─────────

    public async Task DragOut(FilePane from, PointerPressedEventArgs press, List<Entry> files)
    {
        if (from.InArchive || files.Count == 0 || MacApp.Headless) return; try { var how = await DragDrop.DoDragDropAsync(press, await Transferable(files.Select(f => f.Path)), DragDropEffects.Copy | DragDropEffects.Move); if (how != DragDropEffects.None) foreach (var p in Panes) _ = p.Refresh(); } catch (Exception e) when (e is InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException) { Log.Note("Drag: " + e.GetType().Name); }
    }
    public static List<string> FilesOf(DragEventArgs e) => e.DataTransfer.TryGetFiles()?.Select(i => i.TryGetLocalPath()).OfType<string>().Select(p => p.Length > 1 ? p.TrimEnd('/') : p).ToList() ?? [];
    /// <summary>As in Finder: on one drive dragging moves, to another it copies; ⌥ copies, ⌘ moves.</summary>
    public DragDropEffects EffectOf(DragEventArgs e, string into) => Effect(FilesOf(e), into, e.KeyModifiers);
    internal static DragDropEffects Effect(List<string> files, string into, KeyModifiers keys) { if (files.Count == 0 || Guard.WhyClosed(into) is not null) return DragDropEffects.None; bool copy = keys.HasFlag(KeyModifiers.Alt) || !keys.HasFlag(KeyModifiers.Meta) && (Disk.Peek(files[0]).Dev != Disk.Through(into).Dev || files.Any(f => Guard.WhyFixed(f) is not null)); if (!copy && files.All(f => Disk.Parent(f) == into || f == into)) return DragDropEffects.None; return copy ? DragDropEffects.Copy : DragDropEffects.Move; }

    /// <summary>Something that stands for a folder (in the side bar, in the path bar) takes what is dropped on it, by the same rules as the folder itself.</summary>
    internal void TakesDrops(Border b, string at)
    {
        var room = b.Padding; void Ring(bool on) { b.BorderBrush = P.AccentInk; b.BorderThickness = new(on ? 1.5 : 0); b.Padding = on ? new(Math.Max(0, room.Left - 1.5), 0, Math.Max(0, room.Right - 1.5), 0) : room; }
        DragDrop.SetAllowDrop(b, true); DragDrop.AddDragOverHandler(b, (_, e) => { e.Handled = true; e.DragEffects = EffectOf(e, at); Ring(e.DragEffects != DragDropEffects.None); }); DragDrop.AddDragLeaveHandler(b, (_, _) => Ring(false));
        DragDrop.AddDropHandler(b, (_, e) => { e.Handled = true; Ring(false); var f = FilesOf(e); var how = EffectOf(e, at); if (f.Count > 0 && how != DragDropEffects.None) Dispatcher.UIThread.Post(() => _ = DropInto(f, at, how == DragDropEffects.Move)); });
    }

    // ───────── archives ─────────

    async Task Compress()
    {
        var l = _active.Chosen.Select(c => c.Path).ToList(); if (l.Count == 0) return; var pane = _active; var folder = _active.Folder ?? Disk.Parent(l[0]); Step? s = null; var o = await Job(l.Count == 1 ? $"Compressing “{Names.Shown(Disk.Name(l[0]))}”" : $"Compressing {Words.Count(l.Count)}", (_, tell, stop) => { s = Archives.Zip(l, folder, n => tell.Report(new(Words.Size(n) + " written", 0, 0, 0, 0)), stop).GetAwaiter().GetResult(); return new Outcome(); });
        if (s is null) { await Tell(o, ""); return; } FilesApp.History.Add(Did.Copy, $"“{Names.Shown(Disk.Name(s.To))}” made", [s]); if (pane.Folder == folder) { await pane.Refresh(); pane.Grid_.Select([s.To], true); } Toast($"“{Names.Shown(Disk.Name(s.To))}” is ready", "Undo", () => _ = Undo());
    }
    /// <summary>Unpacks an archive (what is selected in it, when it is open here) beside it or into a chosen folder.</summary>
    async Task Unpack(FilePane pane, bool choose, string? file = null)
    {
        IReadOnlyCollection<string>? chosen = null; string archive, inside = ""; if (file is not null) archive = file; else { (archive, inside) = Place.InZip(pane.At); if (pane.Chosen is { Count: > 0 } c) chosen = c.Select(x => x.Path[(archive.Length + 1)..]).ToList(); else if (inside.Length > 0) chosen = [inside]; } var to = Disk.Parent(archive); if (choose) { if (await Pick.Folder(this, "Unpack to…") is not { } p) return; to = p.Length > 1 ? p.TrimEnd('/') : p; }
        List<Step> made = []; int left = 0; string? pw = pane.PasswordOf(archive); Outcome? o;
        while (true)
        {
            LockedArchive? locked = null; o = await Job($"Unpacking “{Names.Shown(Disk.Name(archive))}”", (_, tell, stop) => { try { (made, left) = Archives.Unpack(archive, to, chosen, inside, new Relay(a => tell.Report(new(a.Current, a.Done, a.Total, 0, 0))), stop, pw).GetAwaiter().GetResult(); } catch (LockedArchive e) { locked = e; } return new Outcome(); });
            if (locked is null) break; if (await AskPassword(archive, locked.Wrong) is not { } typed) return; pw = typed;
        }
        if (made.Count == 0) { await Tell(o, ""); return; }
        FilesApp.History.Add(Did.Copy, Many(made, "unpacked"), made); if (pane.InArchive || pane.Folder != to) await pane.Go(to); else await pane.Refresh(); pane.Grid_.Select(made.Select(m => m.To), true); Toast(Many(made, "unpacked") + (left > 0 ? $". {left:N0} unsafe {(left == 1 ? "entry was" : "entries were")} left out." : ""), "Undo", () => _ = Undo());
    }
    sealed class Relay(Action<Arctolite.Core.Files.ArchiveProgress> f) : IProgress<Arctolite.Core.Files.ArchiveProgress> { public void Report(Arctolite.Core.Files.ArchiveProgress v) => f(v); }
    public Task UnpackMenu(FilePane pane, Control at) { ShowMenu([new("sf:archivebox", pane.Chosen.Count > 0 ? "Unpack selected here" : "Unpack here", () => _ = Unpack(pane, false)), new("sf:folder", "Unpack to…", () => _ = Unpack(pane, true))], at); return Task.CompletedTask; }
    /// <summary>A file in an archive: unpacked to a temporary place and opened from there, for reading.</summary>
    public async Task OpenFromArchive(string archive, string entry)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "arctolite-files", Guid.NewGuid().ToString("N")[..8]); List<Step> made = []; string? pw = _active.PasswordOf(archive); Outcome? o;
        while (true)
        {
            LockedArchive? locked = null; o = await Job($"Opening “{Names.Shown(Disk.Name(entry))}”", (_, _, stop) => { Directory.CreateDirectory(tmp); try { (made, _) = Archives.Unpack(archive, tmp, [entry], entry.Contains('/') ? entry[..entry.LastIndexOf('/')] : "", null, stop, pw).GetAwaiter().GetResult(); } catch (LockedArchive e) { locked = e; } foreach (var m in made) if (Disk.Look(m.To).Kind == Kind.File) File.SetUnixFileMode(m.To, UnixFileMode.UserRead); return new Outcome(); });
            if (locked is null) break; if (await AskPassword(archive, locked.Wrong, true) is not { } typed) return; pw = typed;
        }
        if (made.Count == 0) { await Tell(o, ""); return; } if (Runs(made[0].To)) { Toast("Unpack programs and scripts first: they aren't started out of an archive."); return; } OpenFiles_([made[0].To]); Toast("This is a copy for reading. To change it, unpack it first.");
    }
    static bool Runs(string p) => Path.GetExtension(p).ToLowerInvariant() is ".app" or ".command" or ".sh" or ".tool" or ".pkg" or ".mpkg" or ".dmg" or ".terminal" or ".scpt" or ".applescript" or ".workflow" or ".jar" or ".py" or ".rb" or ".pl" or ".webloc" or ".inetloc" or ".fileloc" or "" ;

    // ───────── opening ─────────

    public void OpenFiles_(IReadOnlyList<string> files)
    {
        var songs = files.Where(SongApp.Takes).ToList(); if (songs.Count > 0) Native.OpenWith(SongApp.At!, songs); if (songs.Count < files.Count) Native.Open(files.Except(songs));
    }
    void Share(IReadOnlyList<string> files, Control at) { if (files.Count == 0) return; var r = at.IsEffectivelyVisible && at.TranslatePoint(default, this) is { } p ? new Rect(p, at.Bounds.Size) : new Rect(MacApp.Pointer(this), new Size(1, 1)); if (!Native.Share(this, files, r)) Toast("Sharing isn't possible right now."); }
}
