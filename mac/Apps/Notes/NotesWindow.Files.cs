using Arctolite.Core.Apps.Notes;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Notes;

/// <summary>Opening, saving and noticing changes. Reading and writing never happen on the window's thread, except when Notes is closing.</summary>
public sealed partial class NotesWindow
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(1.5);
    NotesTab? FindTab(string path) => _tabs.FirstOrDefault(t => t.Path == path);

    /// <summary>Opens a file in a tab (or shows it if it's open already, in any window); a folder becomes the side bar's folder. Finished when the text is there.</summary>
    public async Task OpenPath(string path)
    {
        var (real, dir, file) = await Task.Run(() => { var r = NoteFiles.Real(path); return (r, Directory.Exists(r), File.Exists(r)); }); if (dir) { await SetFolder(real); return; }
        foreach (var w in NotesApp.Windows) if (w.FindTab(real) is { } open) { w.Activate(open); if (w != this) { NotesApp.LastActive = w; w.Activate(); } if (open.Reading is { } r) await r; return; }
        if (!file) { Toast($"{Path.GetFileName(path)} isn't there any more."); return; } if (NotesLock.IsLockedFile(real)) { await OpenLocked(real); return; }
        var tab = NotesTab.ForFile(real); var empty = _active is { Path: null } a && a.Document.TextLength == 0 ? a : null; AddTab(tab); if (empty is not null) Detach(empty); // an empty untitled tab is replaced, like in Sublime
        if (tab.Reading is { } reading) await reading; if (_tabs.Contains(tab) && !tab.IsQuickNote) { S.AddRecent(real); AppHost.Save(NotesApp.Info, S); } _area.Focus();
    }

    /// <summary>Reads a tab's file. What can't be read goes away again, with the reason.</summary>
    Task Read(NotesTab t)
    {
        async Task Run()
        {
            var path = t.Path!;
            try { var (d, f) = await Task.Run(() => { var f = NoteFiles.Read(path); return (NotesTab.Make(f.Text), f); }); if (_tabs.Contains(t) && t.Waiting is not null) t.Fill(d, f with { Text = "" }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or OutOfMemoryException) { t.Reading = null; if (!_tabs.Contains(t)) return; Toast($"{Path.GetFileName(path)} couldn't be opened: {NoteFiles.Say(e)}"); Detach(t); }
        }
        return t.Reading = Run();
    }

    internal async Task OpenFileDialog() { foreach (var f in await Pick.Files(this, "Open")) await OpenPath(f); }
    internal async Task OpenFolderDialog() { if (await Pick.Folder(this, "Open folder") is { } f) await SetFolder(await Task.Run(() => NoteFiles.Real(f))); }
    public string? Folder => _side.Folder;

    /// <summary>Shows a folder in the side bar (and notes its files for Goto Anything).</summary>
    public async Task SetFolder(string? path)
    {
        _folderFiles = new(); Changed(); if (path is not null && !S.SideBar) { S.SideBar = true; AppHost.Save(NotesApp.Info, S); ApplySideBar(); } var show = _side.SetFolder(path); if (path is null) { await show; return; } await show; var all = await Task.Run(() => IndexFolder(path)); if (Folder == path) _folderFiles = all;
    }
    static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase) { ".git", ".hg", ".svn", "node_modules", "bin", "obj", ".vs", ".idea", "__pycache__", "dist", "build", "packages", "DerivedData" };
    static List<string> IndexFolder(string root)
    {
        var list = new List<string>(); var todo = new Queue<string>(); todo.Enqueue(root);
        while (todo.Count > 0 && list.Count < 20_000)
            try
            {
                foreach (var f in new DirectoryInfo(todo.Dequeue()).EnumerateFileSystemInfos())
                {
                    if ((f.Attributes & FileAttributes.Hidden) != 0) continue; if ((f.Attributes & FileAttributes.Directory) == 0) { list.Add(f.FullName); if (list.Count >= 20_000) break; } else if (f.LinkTarget is null && !SkipDirs.Contains(f.Name)) todo.Enqueue(f.FullName);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list;
    }

    internal void OnRenamed(string from, string to)
    {
        _ = Task.Run(() => { lock (HistoryGate) History.Move(from, to); }); foreach (var w in NotesApp.Windows) { foreach (var t in w._tabs) if (t.Path == from) t.SetPath(to); else if (t.Path?.StartsWith(from + "/", StringComparison.Ordinal) == true) t.SetPath(to + t.Path[from.Length..]); w.RebuildTabs(); w.UpdateTitle(); w.Changed(); if (w._active is { } a) { w._side.ActivePath = a.Path; w.Colour(); w.DressNote(); w.Fold(); w.UpdateStatus(); } } if (Folder is { } f) Go(Task.Run(() => IndexFolder(f)).ContinueWith(x => { if (Folder == f) _folderFiles = x.Result; }, TaskScheduler.FromCurrentSynchronizationContext()));
    }

    // ───────── saving ─────────

    /// <summary>Writes a tab's text. <paramref name="now"/>: finished when this returns (closing); otherwise in the background, while typing goes on.</summary>
    async Task<SaveResult> Write(NotesTab tab, NotesTab.Shot shot, bool manual, bool now)
    {
        void Before(string path) { if (!tab.IsLocked && !NotesLock.IsLockedFile(path) && Seeded.TryAdd(path, true)) lock (HistoryGate) History.Seed(path); } // the old text is kept as the first version
        tab.SavesRunning++; SaveResult r; try { r = now ? shot.Write(Before) : await Task.Run(() => shot.Write(Before)); } finally { tab.SavesRunning--; } if (r.End != SaveEnd.Ok) return r;
        bool other = shot.Encoding != shot.Used; var path = tab.Path; tab.Saved(shot, r.Stamp); if (other) Toast($"Some characters don't exist in {shot.Encoding}, so it was saved as {shot.Used}."); if (!tab.IsDirty) NotesApp.DeleteBuffer(tab); if (!tab.IsLocked && shot.Written is { } text) Keep(shot.Path, text, manual, now);
        if (tab == _active) { if (path != tab.Path) { Colour(); DressNote(); Fold(); ApplyPreview(); _side.ActivePath = tab.Path; } UpdateStatus(); } RebuildTabs(); UpdateTitle(); if (tab.IsQuickNote) _side.NotesChanged(); if (_otherTab is not null) Heads(_panes.Bounds.Width is 0 or >= 520); Changed(); return r;
    }

    /// <summary>Saves a tab because the user said so: asks for a name when it has none, and when the file isn't as expected.</summary>
    async Task<bool> Save(NotesTab tab, bool saveAs = false)
    {
        if (tab.Waiting is not null) return false; if (tab.IsLocked && saveAs) { Toast("A locked note stays in the Notes list. To make a copy anyone can read, use Export."); return false; } var path = tab.Path; bool ask = false, force = false;
        while (true)
        {
            if (path is null || saveAs)
            {
                saveAs = false; string? to; _inSaveDialog = true; // the panel takes the focus: autosave mustn't make a note of this tab meanwhile
                try { to = await Pick.Save(this, "Save", tab.Path is null ? SuggestName(tab) : Path.GetFileName(tab.Path)); } finally { _inSaveDialog = false; } if (to is null) return false; to = await Task.Run(() => NoteFiles.Real(to));
                foreach (var w in NotesApp.Windows) if (w.FindTab(to) is { } o && o != tab) { Toast("That file is open in another tab: close it first, or choose another name."); return false; } path = to; ask = true; // (macOS asked about replacing already)
            }
            var r = await Write(tab, tab.Take(path, ask, force), manual: true, now: false);
            switch (r.End)
            {
                case SaveEnd.Ok: if (!tab.IsQuickNote) { S.AddRecent(path); AppHost.Save(NotesApp.Info, S); } if (Folder is { } f && path.StartsWith(f, StringComparison.Ordinal)) Go(_side.Refresh()); return true;
                case SaveEnd.Changed:
                    tab.ChangedOnDisk = true; int c = await Sheets.Pick($"{Path.GetFileName(path)} was changed by something else", [("sf:square.and.arrow.down", "Replace it with my text"), ("sf:doc.badge.plus", "Save mine as a copy…"), (Glyph.Refresh, "Reload it (my changes go)")], "It isn't as it was when you opened or last saved it."); if (c < 0) return false; if (c == 2) { await Reload(tab); return false; } if (c == 0) ask = true; else saveAs = true; break;
                case SaveEnd.ReadOnly:
                    tab.ReadOnly = true; UpdateStatus(); int k = await Sheets.Pick($"{Path.GetFileName(path)} is read-only", [("sf:doc.badge.plus", "Save as a copy…"), ("sf:square.and.arrow.down", "Replace it anyway")], "It's locked in Finder, or its permissions don't let you change it."); if (k < 0) return false; if (k == 0) saveAs = true; else force = true; break;
                default: Toast("It couldn't be saved: " + r.Why); return false;
            }
        }
    }
    static string SuggestName(NotesTab tab)
    {
        var t = new string(tab.Title.Select(c => c is '/' or ':' || char.IsControl(c) ? ' ' : c).ToArray()).Trim().TrimEnd('…').TrimStart('.').Trim(); if (t.Length == 0 || t.StartsWith("untitled", StringComparison.Ordinal)) t = "untitled"; if (t.Length > 60) t = t[..60].Trim(); return Path.GetExtension(t).Length is > 1 and < 6 ? t : t + (tab.Language.Name == "Markdown" ? ".md" : tab.Language.Extensions.FirstOrDefault() ?? ".txt");
    }

    /// <summary>Whether a tab saves itself: quick notes always; other files and untitled notes with "Save automatically" (on by default).</summary>
    static bool AutoSaves(NotesTab t) => t.IsQuickNote || (S.AutoSave && !t.ReadOnly);

    /// <summary>Saves one tab by itself, if it's one that does. True when it's saved (or there was nothing to save).</summary>
    async Task<bool> AutoSaveTab(NotesTab tab, bool nameUntitled, bool now = false)
    {
        if (!tab.IsDirty) return true; if (_inSaveDialog || !AutoSaves(tab) || tab.ChangedOnDisk || tab.Missing) return false; if (tab.Path is null) return nameUntitled && await SaveAsNote(tab, now); if (tab.SavesRunning > 0 && !now) return false;
        var r = await Write(tab, tab.Take(tab.Path, create: false), manual: false, now); if (r.End == SaveEnd.Ok) return true;
        if (r.End == SaveEnd.Changed) { tab.ChangedOnDisk = true; Toast($"{tab.Title} was changed by something else, so it isn't saved by itself.", "Reload", () => Go(Reload(tab))); } else if (r.End == SaveEnd.Missing) { tab.Missing = true; } else if (r.End == SaveEnd.ReadOnly) tab.ReadOnly = true; else { Log.Warn("Notes autosave: " + r.Why); Toast($"{tab.Title} couldn't be saved: {r.Why} Your text is kept here."); } UpdateStatus(); return false;
    }

    /// <summary>An untitled tab becomes a note: a file in the Notes folder named after its first line ("Shopping list.md"), so closing never asks.</summary>
    async Task<bool> SaveAsNote(NotesTab tab, bool now)
    {
        if (tab.SavesRunning > 0 || tab.Document.TextLength > 5_000_000) return false; var start = tab.Document.GetText(0, Math.Min(20_000, tab.Document.TextLength)); if (!NoteAutoSave.ShouldAutoName(false, tab.IsLocked, start)) return false; var lang = tab.Language; string path;
        try
        {
            // Never another file: the name is claimed (CreateNew fails rather than overwrites).
            var open = NotesApp.Windows.SelectMany(w => w._tabs).Select(t => t.Path).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase); path = NoteAutoSave.UniquePath(NotesStore.Folder, NoteAutoSave.BaseName(start, DateTime.Now), ".md", p => open.Contains(p) || File.Exists(p)); using (new FileStream(path, FileMode.CreateNew, FileAccess.Write)) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Notes autosave name: " + e.Message); return false; }
        var r = await Write(tab, tab.Take(path, ask: true), manual: false, now); if (r.End != SaveEnd.Ok) { try { if (tab.Path is null && new FileInfo(path).Length == 0) File.Delete(path); } catch (IOException) { } return false; }
        if (lang.Name != NotesSyntax.PlainText && tab.Language != lang) { tab.Language = lang; if (tab == _active) { Colour(); Fold(); UpdateStatus(); } } return true; // a language chosen for the untitled tab stays
    }

    /// <summary>Saves every tab that saves itself. <paramref name="nameUntitled"/>: untitled ones with text become notes too (not in mid-typing, so the name is the whole first line).</summary>
    async Task AutoSave(bool nameUntitled, bool now = false) { if (_inSaveDialog) return; _quickSave.Saved(); _slowSave.Saved(); foreach (var t in _tabs.ToList()) if (t.IsDirty) await AutoSaveTab(t, nameUntitled, now); }
    /// <summary>Notes is closing: everything that saves itself is written before this returns.</summary>
    internal void SaveForExit() { Remember(); try { AutoSave(nameUntitled: true, now: true).GetAwaiter().GetResult(); } catch (Exception e) { Log.Error("Notes save on exit", e); } }
    async Task SaveAll() { foreach (var t in _tabs.ToList()) if (t.IsDirty && !await Save(t)) return; }

    // ───────── changes made elsewhere ─────────

    /// <summary>Looks whether open files were changed by something else (when the window or a tab comes to the front).</summary>
    async Task CheckDisk(NotesTab? only = null)
    {
        var ask = _tabs.Where(t => (only is null || t == only) && t is { Path: not null, Waiting: null, SavesRunning: 0 }).Select(t => (Tab: t, Path: t.Path!, t.Stamp)).ToList(); if (ask.Count == 0) return;
        var got = await Task.Run(() => ask.Select(a => { try { return (Now: FileStamp.Of(a.Path), Lock: NoteFiles.IsReadOnly(a.Path), Sure: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (Now: default(FileStamp), Lock: false, Sure: false); } }).ToList());
        for (int i = 0; i < ask.Count; i++)
        {
            var (t, path, stamp) = ask[i]; var (now, ro, sure) = got[i]; if (!sure || !_tabs.Contains(t) || t.Path != path || t.Stamp != stamp || t.SavesRunning > 0) continue; t.ReadOnly = ro;
            if (now.None) { if (!t.Missing) { t.Missing = true; if (!t.IsDirty) t.MarkDirty(); } } else if (now != stamp) { t.Missing = false; if (!t.IsDirty) await Reload(t); else if (!t.ChangedOnDisk) { t.ChangedOnDisk = true; Toast($"{t.Title} was changed by something else.", "Reload", () => Go(Reload(t))); } } else if (t.Missing) t.Missing = false;
        }
        UpdateStatus();
    }

    /// <summary>Reads the file again. Only what's different is put into the text, so the cursor stays and ⌘Z brings the old text back.</summary>
    async Task Reload(NotesTab t)
    {
        if (t.Path is not { } path || t.Waiting is not null) return; NoteFiles.Loaded f; bool locked = t.IsLocked;
        try { f = await Task.Run(() => locked ? new NoteFiles.Loaded(NotesLock.Open(File.ReadAllText(path)) ?? throw new InvalidDataException("it's damaged, or locked with another key."), "UTF-8", LineEnding.Lf, false, FileStamp.Of(path), false) : NoteFiles.Read(path)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Toast("It couldn't be reloaded: " + NoteFiles.Say(e)); return; }
        if (!_tabs.Contains(t) || t.Path != path) return; await PutText(t, f.Text); t.EncodingName = f.Encoding; t.Eol = f.Eol; t.Mixed = f.Mixed; t.Stamp = f.Stamp; t.ReadOnly = f.ReadOnly; t.Missing = false; t.MarkClean(); if (t == _active) UpdateStatus();
    }
    static async Task PutText(NotesTab t, string text)
    {
        var d = t.Document; var s = d.CreateSnapshot(); var v = d.Version; var (at, cut, with) = await Task.Run(() => { var old = s.Text; int a = old.AsSpan().CommonPrefixLength(text), most = Math.Min(old.Length, text.Length) - a, b = 0; while (b < most && old[^(b + 1)] == text[^(b + 1)]) b++; return (a, old.Length - a - b, text[a..^b]); });
        if (t.Document == d && d.Version.CompareAge(v) == 0) { if (cut > 0 || with.Length > 0) d.Replace(at, cut, with); } else d.Text = text;
    }
    async Task ReopenWith(string name)
    {
        if (_active is not { Path: { } path, Waiting: null, IsLocked: false } t) return; if (t.IsDirty && !await Sheets.Confirm("Reopen the file?", "Changes that aren't saved go away.", "Reopen", danger: true)) return;
        try { var (text, stamp) = await Task.Run(() => { var st = FileStamp.Of(path); var b = File.ReadAllBytes(path); var e = TextCodec.Get(name, out _); int skip = b is [0xEF, 0xBB, 0xBF, ..] && e.WebName == "utf-8" ? 3 : b is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..] && e.WebName.StartsWith("utf-16", StringComparison.Ordinal) ? 2 : 0; return (e.GetString(b, skip, b.Length - skip), st); }); var (eol, mixed) = TextCodec.DetectEol(text); bool any = text.AsSpan().IndexOfAny('\r', '\n') >= 0; await PutText(t, mixed || !any ? text : TextCodec.NormalizeEol(text, LineEnding.Lf)); t.Eol = any ? eol : LineEnding.Lf; t.Mixed = mixed; t.EncodingName = name; t.Stamp = stamp; t.MarkClean(); UpdateStatus(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("It couldn't be reopened: " + NoteFiles.Say(e)); }
    }

    // ───────── quick notes ─────────

    public void NewNote() => Go(NewNote(""));
    async Task NewNote(string text, int caret = 0) { var path = NotesStore.NewNotePath(); try { await File.WriteAllTextAsync(path, text); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("The note couldn't be made: " + NoteFiles.Say(e)); return; } await OpenPath(path); if (_active?.Path == path) _ed.CaretOffset = Math.Clamp(caret, 0, Doc.TextLength); _side.NotesChanged(); _area.Focus(); }
    internal async Task DeleteNote(string path)
    {
        if (!await Sheets.Confirm("Move this note to the Trash?", "You can get it back from there. Its version history is kept until then.", "Move to Trash", danger: true)) return;
        // What's typed but not saved goes into the file first, so the one in the Trash is whole.
        foreach (var w in NotesApp.Windows.ToList()) if (w.FindTab(path) is { } t) { if (t.IsDirty && !t.ChangedOnDisk) await w.AutoSaveTab(t, false); }
        if (!await Task.Run(() => Mac.Trash(path, out _))) { Toast("It couldn't be moved to the Trash."); return; } foreach (var w in NotesApp.Windows.ToList()) if (w.FindTab(path) is { } t) { NotesApp.DeleteBuffer(t); w.Detach(t); } ForgetKeyIfNoneOpen(); if (S.Pinned.Remove(NotesStore.Rel(path))) AppHost.Save(NotesApp.Info, S); _side.NotesChanged();
    }
}
