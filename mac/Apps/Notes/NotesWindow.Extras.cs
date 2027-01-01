using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Notes;

/// <summary>Version history, export, templates and locked notes.</summary>
public sealed partial class NotesWindow
{
    static NoteHistory History => new(Path.Combine(NotesStore.Dir, "History"));
    static readonly Lock HistoryGate = new(); static readonly ConcurrentDictionary<string, bool> Seeded = new(); static Task _keeping = Task.CompletedTask;
    static string TemplatesDir => Path.Combine(NotesStore.Dir, "Templates");

    // ───────── version history ─────────

    /// <summary>Keeps a version of what was just saved (at most every few minutes; in the background, one after the other).</summary>
    static void Keep(string path, string text, bool manual, bool now)
    {
        if (NotesLock.IsLockedFile(path) || text.Length > 2_000_000) return; var at = DateTime.Now; void Do() { lock (HistoryGate) try { History.Record(path, text, manual, at); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("Notes history: " + e.Message); } } if (now) Do(); else _keeping = _keeping.ContinueWith(_ => Do(), TaskScheduler.Default);
    }

    async Task ShowHistory()
    {
        if (_active is not { } tab) return; if (tab.IsLocked) { Toast("Locked notes don't keep a version history (it would be readable)."); return; } if (tab.Path is not { } path || tab.Waiting is not null) { Toast("Save the file first: versions are kept each time it's saved."); return; }
        await _keeping; var list = await Task.Run(() => { lock (HistoryGate) return History.List(path); }); if (list.Count == 0) { Toast(tab.IsBig ? "Files this big don't keep earlier versions." : "No earlier versions yet: one is kept when you save (at most every few minutes)."); return; }
        var current = tab.Document.Text; SolidColorBrush add = new(Color.FromArgb(0x50, 0x34, 0xC7, 0x59)), gone = new(Color.FromArgb(0x50, 0xFF, 0x45, 0x3A)); string? text = null; bool narrow = Bounds.Width is > 0 and < 820;
        var restore = await Sheets.Show<string?>(done =>
        {
            var root = new DockPanel(); var head = SheetHost.Header("Version history", tab.Title + ": a version is kept when you save, at most every few minutes"); DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
            GlassButton close = new(null, "Close"), whole = new(null, "Show text"), copy = new(Glyph.Copy, "Copy"), back = new("sf:clock.arrow.circlepath", narrow ? "Restore" : "Restore this version", accent: true); var buttons = SheetHost.Buttons(close, whole, copy, back); DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
            var grid = new Grid { Height = Math.Clamp(Bounds.Height - 260, 220, 470), ColumnDefinitions = { new ColumnDefinition(new GridLength(narrow ? 175 : 250)), new ColumnDefinition() } }; var rows = new StackPanel(); grid.Children.Add(new ScrollViewer { Content = rows, Margin = new Thickness(0, 0, 12, 0) });
            const string say = "Red: only in that version  ·  Green: added since"; var legend = Ui.Text(say, 12, Skin.SubText); legend.Margin = new Thickness(0, 0, 0, 6); var lines = new StackPanel(); var right = new DockPanel(); DockPanel.SetDock(legend, Dock.Top); right.Children.Add(legend); right.Children.Add(new ScrollViewer { Content = lines }); Grid.SetColumn(right, 1); grid.Children.Add(right); root.Children.Add(grid);
            bool asText = false; NoteSnapshot? chosen = null; var all = new List<GlassButton>(); void Line(string t, IBrush? bg, IBrush fg) => lines.Children.Add(new Border { Background = bg, Child = new TextBlock { Text = t, FontFamily = Skin.MonoFont, FontSize = 12.5, Foreground = fg, TextWrapping = TextWrapping.Wrap } });
            async Task Preview()
            {
                lines.Children.Clear(); if (text is not { } was || chosen is not { } now) return; legend.Text = asText ? "The whole text of that version" : say; if (asText) { foreach (var part in was.Split('\n').Take(2000).Chunk(50)) Line(string.Join('\n', part), null, Skin.Text); return; }
                var diff = await Task.Run(() => LineDiff.Compute(was, current)); if (chosen != now || asText) return; lines.Children.Clear(); int shown = 0; foreach (var g in Runs(diff)) { if (++shown > 600) { Line("…", null, Skin.SubText); break; } var k = g[0].Kind; Line(string.Join('\n', g.Take(200).Select(l => (k switch { LineDiff.Kind.Added => "+ ", LineDiff.Kind.Removed => "− ", _ => "  " }) + l.Text)), k == LineDiff.Kind.Added ? add : k == LineDiff.Kind.Removed ? gone : null, k is LineDiff.Kind.Added or LineDiff.Kind.Removed ? Skin.Text : Skin.SubText); }
            }
            foreach (var snap in list)
            {
                var day = snap.When.Date == DateTime.Today ? "Today " : snap.When.Date == DateTime.Today.AddDays(-1) ? "Yesterday " : snap.When.ToString("d MMM yyyy  ", CultureInfo.CurrentCulture); var b = new GlassButton(null, day + snap.When.ToString("t", CultureInfo.CurrentCulture)) { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignmentLeft = true, Margin = new Thickness(0, 0, 0, 6), MinHeight = 38 }; AutomationProperties.SetName(b, "Version from " + snap.When.ToString("F", CultureInfo.CurrentCulture));
                b.Click += () => { chosen = snap; foreach (var x in all) x.SetAccent(x == b); async Task Read() { var t = await Task.Run(() => NoteHistory.Read(snap)); if (chosen != snap) return; text = t; if (t is null) { legend.Text = "This version can't be read."; lines.Children.Clear(); } else await Preview(); } Go(Read()); }; all.Add(b); rows.Children.Add(b);
            }
            close.Click += () => done(null); whole.Click += () => { asText = !asText; whole.Text = asText ? "Show changes" : "Show text"; Go(Preview()); }; copy.Click += () => { if (text is not null) { Copy(text); Toast("Version copied"); } }; back.Click += () => { if (text is not null) done(text); }; Dispatcher.UIThread.Post(() => all[0].Raise()); return root;
        }, narrow ? 660 : 960);
        if (restore is null || !_tabs.Contains(tab) || tab.Path != path) return; var nowText = tab.Document.Text; // what's there now becomes a version first, so restoring can be undone from the history too (or with ⌘Z)
        await Task.Run(() => { lock (HistoryGate) History.Record(path, nowText, manual: true, DateTime.Now, force: true); }); await PutText(tab, TextCodec.NormalizeEol(restore, LineEnding.Lf)); await AutoSaveTab(tab, false); Toast("Version restored (⌘Z undoes it)");
    }
    static IEnumerable<List<LineDiff.Line>> Runs(IEnumerable<LineDiff.Line> all) { List<LineDiff.Line>? now = null; foreach (var l in all) { if (now is not null && (now[0].Kind != l.Kind || now.Count >= 200)) { yield return now; now = null; } (now ??= []).Add(l); } if (now is not null) yield return now; }

    // ───────── export ─────────

    async Task ExportMenu() { int pick = await Sheets.Pick("Export", [(Glyph.Document, "PDF"), (Glyph.Document, "Word document (.docx)"), (Glyph.Code, "Markdown (.md)")]); if (pick >= 0) await Export(pick switch { 0 => "pdf", 1 => "docx", _ => "md" }); }

    async Task Export(string kind)
    {
        if (_active is not { Waiting: null } tab) return; if (tab.Document.TextLength == 0) { Toast("There's nothing to export yet."); return; } if (tab.Document.TextLength > 5_000_000) { Toast("This file is too long to export."); return; }
        if (tab.IsLocked && !await Sheets.Confirm("Export a locked note?", "The exported file isn't locked: anyone who can open it can read it.", "Export")) return; var text = tab.Document.Text; var title = tab.Title; bool markdown = Preview.Suits(tab), plain = tab.Language.Name == NotesSyntax.PlainText; var language = tab.Language.Name;
        if (await Pick.Save(this, "Export", Path.GetFileNameWithoutExtension(SuggestName(tab)) + "." + kind, kind) is not { } to) return; if (NotesApp.Windows.Any(w => w.FindTab(NoteFiles.Real(to)) is not null)) { Toast("That file is open in a tab: choose another name."); return; }
        try
        {
            // Written beside and put in place when it's whole.
            var from = tab.Path is { } own ? Path.GetDirectoryName(own) : null; var part = to + ".new"; if (kind == "md") await Task.Run(() => { var md = NoteExport.ToMarkdown(text, title, markdown, language); if (markdown && from is not null && from != Path.GetDirectoryName(to)) foreach (var l in NotePictures.Links(md).DistinctBy(l => l.Target).ToList()) if (NotePictures.Resolve(from, l.Target) is { } pic && NotePictures.Attaches(pic) && NotePictures.At(NotePictures.Attach(Path.GetDirectoryName(to)!, pic), 1) is { } put) md = md.Replace("](" + l.Target, "](" + put.Target); File.WriteAllText(part, md, new System.Text.UTF8Encoding(false)); });
            else if (kind == "docx") await Task.Run(() => { using var f = File.Create(part); NoteExport.ToDocx(markdown ? NotePage.Blocks(NoteLinks.Page(text, false)) : NoteExport.ParsePlain(text, asCode: !plain), f, title, l => NotePictures.Resolve(from, l) is { } p && NotePictures.IsPicture(p) ? NotePictures.ForWord(p) : null); }); else { if (text.Length > 100_000) Toast("Making the PDF…"); await MakePdf(part, text, title, tab.Path, language, markdown); }
            await Task.Run(() => File.Move(part, to, true)); Toast("Exported " + Path.GetFileName(to), "Show", () => Mac.Reveal(to));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { Log.Warn("Notes export: " + e.Message); try { File.Delete(to + ".new"); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { } Toast("It couldn't be exported: " + NoteFiles.Say(e)); }
    }

    // ───────── templates ─────────

    async Task NewFromTemplate()
    {
        var user = await Task.Run(() => NoteTemplates.LoadUser(TemplatesDir)); var all = NoteTemplates.BuiltIns.Concat(user).ToList(); var options = all.Select(t => (t.BuiltIn ? Glyph.Document : Glyph.Edit, t.Name + (t.BuiltIn ? "" : "  (yours)"))).ToList(); options.Add((Glyph.Add, "Save this note as a template…")); if (user.Count > 0) options.Add((Glyph.Delete, "Delete one of your templates…"));
        int pick = await Sheets.Pick("New note from a template", options, "Dates fill themselves in; add your own from any note."); if (pick < 0) return; if (pick < all.Count) { var (text, caret) = NoteTemplates.Expand(all[pick].Text, DateTime.Now); await NewNote(text, caret); return; } if (pick == all.Count) { await SaveAsTemplate(); return; }
        int del = await Sheets.Pick("Delete a template", user.Select(t => (Glyph.Delete, t.Name)).ToList()); if (del < 0 || !await Sheets.Confirm($"Delete the template “{user[del].Name}”?", "Notes made from it stay as they are.", "Delete", danger: true)) return; Toast(NoteTemplates.DeleteUser(user[del]) ? "Template deleted" : "It couldn't be deleted.");
    }
    async Task SaveAsTemplate()
    {
        if (_active is not { } tab || tab.Document.TextLength == 0) { Toast("Write the template in a note first, then save it as a template."); return; } if (tab.IsLocked) { Toast("A locked note can't become a template (templates aren't locked)."); return; }
        var name = await Sheets.Prompt("Save as a template", "Name (in the text, {date}, {time}, {weekday} and {cursor} fill themselves in)", tab.Title); if (string.IsNullOrWhiteSpace(name)) return; var text = tab.Document.Text; if ((await Task.Run(() => NoteTemplates.LoadUser(TemplatesDir))).Any(t => string.Equals(t.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) && !await Sheets.Confirm($"Replace the template “{name.Trim()}”?", "There's one with that name already.", "Replace", danger: true)) return;
        try { await Task.Run(() => NoteTemplates.SaveUser(TemplatesDir, name, text)); Toast("Template saved"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("It couldn't be saved: " + NoteFiles.Say(e)); }
    }

    // ───────── locked notes ─────────

    /// <summary>Opens the note key: with Touch ID or the Mac's password when that's chosen, otherwise (or if you'd rather) with the PIN.</summary>
    async Task<bool> UnlockKey(string why)
    {
        if (NotesLock.HasKey) return true; if (NotesLock.Vault() is not { } vault) { Toast(NotesLock.Exists ? "The file with the keys for locked notes can't be read. Nothing was changed." : "Locked notes aren't set up yet."); return false; } if (!await Task.Run(() => NotesLock.SecretThere)) { Toast("The Keychain didn't give Notes the key for locked notes. If macOS asks, allow it and try again."); return false; }
        if (vault.UsesHello && OwnerCheck.Available() && await OwnerCheck.Ask(why)) { if (await Task.Run(() => vault.UnlockWithHello(NotesLock.Protector)) is { } k) { NotesLock.Remember(k); return true; } Toast("That didn't open the key: use your PIN."); }
        while (true)
        {
            var wait = NotesLock.Throttle.Wait(DateTime.UtcNow); if (wait > TimeSpan.Zero) { Toast($"Too many wrong PINs: try again in {Math.Ceiling(wait.TotalSeconds)} seconds."); return false; } if (await AskPin("Unlock", why, confirm: false) is not { } pin) return false;
            if (await Task.Run(() => vault.UnlockWithPin(pin, NotesLock.Protector)) is { } key) { NotesLock.Throttle.Hit(); NotesLock.Remember(key); return true; } NotesLock.Throttle.Miss(DateTime.UtcNow); Toast("That PIN isn't right.");
        }
    }

    /// <summary>A sheet for the PIN, which never shows. With <paramref name="confirm"/> it's typed twice.</summary>
    Task<string?> AskPin(string title, string subtitle, bool confirm, Action<StackPanel>? extra = null) => Sheets.Show<string?>(done =>
    {
        var s = new StackPanel(); s.Children.Add(SheetHost.Header(title, subtitle));
        TextBox Box(string name) { var b = new TextBox { Classes = { "plain" }, PasswordChar = '•', FontSize = 18, MaxLength = 64, Foreground = Skin.Text, CaretBrush = Skin.Text, Padding = new Thickness(12, 0), MinHeight = 38, VerticalContentAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(b, name); s.Children.Add(new Border { Child = b, BorderBrush = Skin.GlassStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 4, 0, 10) }); return b; }
        s.Children.Add(Ui.Text($"PIN (at least {NoteVault.MinPinLength} characters)", 13, Skin.SubText)); var first = Box("PIN"); TextBox? second = null; if (confirm) { s.Children.Add(Ui.Text("The same PIN again", 13, Skin.SubText)); second = Box("Confirm PIN"); } extra?.Invoke(s); var error = Ui.Text("", 13, Skin.Danger, wrap: true); s.Children.Add(error); GlassButton cancel = new(null, "Cancel"), ok = new(null, confirm ? "Set PIN" : "Unlock", accent: true);
        void Accept() { var pin = first.Text ?? ""; if (!NoteVault.IsAcceptablePin(pin)) { error.Text = $"Use at least {NoteVault.MinPinLength} characters, with no spaces at the ends."; return; } if (second is not null && second.Text != pin) { error.Text = "The two PINs aren't the same."; return; } done(pin); }
        cancel.Click += () => done(null); ok.Click += Accept; first.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (second is not null) second.Focus(); else Accept(); } }; if (second is not null) second.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Accept(); } }; first.Loaded += (_, _) => first.Focus(); s.Children.Add(SheetHost.Buttons(cancel, ok)); return s;
    }, 480);

    /// <summary>The first lock: choose a PIN (and Touch ID or the Mac's password).</summary>
    async Task<bool> SetUpVault()
    {
        bool owner = OwnerCheck.Available(); GlassCheckBox? use = null; var pin = await AskPin("Set up locked notes", "Locked notes are encrypted on the disk and hidden from search and previews. Choose a PIN to unlock them" + (owner ? "; Touch ID or your Mac's password can do it too." : ".") + " The key belongs to this Mac's Keychain: the notes can't be opened on another Mac, or without the Keychain item. If you forget the PIN" + (owner ? " and Touch ID isn't on" : "") + ", they can't be recovered.", confirm: true, extra: s => { if (owner) s.Children.Add(use = new GlassCheckBox("Unlock with Touch ID", "Or your Mac's password; the Notes PIN still works", true) { Margin = new Thickness(0, 4, 0, 10) }); });
        if (pin is null) return false; bool with = owner && use?.IsChecked == true; try { var (vault, key) = await Task.Run(() => { var v = NoteVault.Create(pin, NotesLock.Protector, with); NotesLock.Save(v.Item1); return v; }); NotesLock.Remember(key); return true; } catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException) { Log.Warn("Notes vault: " + e.Message); Toast("Locked notes couldn't be set up: " + e.Message); return false; }
    }

    async Task LockActive()
    {
        if (_active is not { Waiting: null } tab) return; if (tab.IsLocked) { Toast("This note is locked already."); return; } if (!tab.IsQuickNote || tab.Path is not { } old) { Toast("Only notes in the Notes list can be locked (New note, ⌥⌘N)."); return; } if (tab.ChangedOnDisk) { Toast("This note was changed by something else: save or reload it first."); return; } if (NotesLock.Vault() is null && !NotesLock.Exists) { if (!await SetUpVault()) return; } else if (!await UnlockKey("lock this note")) return; if (_active != tab || tab.Path != old) return;
        if (NotePictures.Links(tab.Document.Text).Any(l => NotePictures.Resolve(Path.GetDirectoryName(old), l.Target) is not null) && !await Sheets.Confirm("Lock this note?", "It has pictures or files. Only its text is encrypted: they stay readable in the Attachments folder.", "Lock the text")) { ForgetKeyIfNoneOpen(); return; }
        // The words of the old name go too: a note named after its first line would give it away.
        var to = NoteAutoSave.UniquePath(Path.GetDirectoryName(old)!, "Locked " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss"), NotesLock.Extension, File.Exists); var version = tab.Document.Version; var text = tab.Document.Text;
        try
        {
            // Written, read back and compared before the readable one goes.
            var stamp = await Task.Run(() => { var bytes = NotesLock.Seal(text); var r = NoteFiles.Write(to, bytes, null, false, true); if (r.End != SaveEnd.Ok) throw new IOException(r.Why); if (NotesLock.Open(File.ReadAllText(to)) != text) throw new IOException("the locked note couldn't be read back."); return r.Stamp; });
            await _keeping; await NotesApp.Written; if (tab.SavesRunning > 0 || tab.Path != old) { File.Delete(to); Toast("The note was just being saved: try again."); return; } bool more = !tab.Same(version);
            tab.IsLocked = true; tab.SetPath(to); tab.Language = NotesSyntax.Get("Markdown"); tab.Stamp = stamp; tab.MarkClean(); if (more) { tab.MarkDirty(); OnTextChanged(); } NotesApp.DeleteBuffer(tab); NotesApp.SaveSession(); await Task.Run(() => { NotesLock.Shred(old); lock (HistoryGate) History.Delete(old); }); Relocked(tab); Toast("Note locked. “Lock now” closes every locked note.");
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException or InvalidOperationException) { Log.Warn("Notes lock: " + e.Message); if (!tab.IsLocked) try { File.Delete(to); } catch (IOException) { } Toast("The note couldn't be locked: " + e.Message); ForgetKeyIfNoneOpen(); }
    }
    void Relocked(NotesTab tab) { _side.ActivePath = tab.Path; _side.NotesChanged(); RebuildTabs(); UpdateTitle(); Colour(); UpdateStatus(); ApplyPreview(); Changed(); }

    async Task RemoveLock()
    {
        if (_active is not { IsLocked: true, Path: { } locked } tab) { Toast("This note isn't locked."); return; } if (!await Sheets.Confirm("Remove the lock?", "The note is saved as plain text again and shows in search and previews.", "Remove lock")) return;
        var text = tab.Document.Text; var version = tab.Document.Version; var to = NoteAutoSave.UniquePath(Path.GetDirectoryName(locked)!, NoteAutoSave.BaseName(text[..Math.Min(text.Length, 20_000)], DateTime.Now), ".md", File.Exists);
        try { var r = await Task.Run(() => NoteFiles.Write(to, new System.Text.UTF8Encoding(false).GetBytes(text), null, false, true)); if (r.End != SaveEnd.Ok) throw new IOException(r.Why); bool more = !tab.Same(version); tab.IsLocked = false; tab.SetPath(to); tab.Stamp = r.Stamp; tab.MarkClean(); if (more) { tab.MarkDirty(); OnTextChanged(); } await Task.Run(() => File.Delete(locked)); Relocked(tab); ForgetKeyIfNoneOpen(); Toast("Lock removed"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("The lock couldn't be removed: " + e.Message); }
    }

    /// <summary>Opens a locked note (asks for Touch ID or the PIN when no locked note is open yet).</summary>
    async Task OpenLocked(string path)
    {
        if (!NotesStore.IsQuickNote(path)) { Toast("Locked notes only open from the Notes list."); return; } if (!await UnlockKey("open your locked note")) return; string? text; FileStamp stamp; try { (text, stamp) = await Task.Run(() => { var s = FileStamp.Of(path); return (NotesLock.Open(File.ReadAllText(path)), s); }); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("The locked note couldn't be opened: " + NoteFiles.Say(e)); ForgetKeyIfNoneOpen(); return; }
        if (text is null) { Toast("This locked note couldn't be opened: it's damaged, or was locked with another key."); ForgetKeyIfNoneOpen(); return; } foreach (var w in NotesApp.Windows) if (w.FindTab(path) is { } open) { w.Activate(open); if (w != this) w.Activate(); return; }
        var tab = new NotesTab(text) { IsLocked = true }; tab.Document.UndoStack.ClearAll(); tab.SetPath(path); tab.Language = NotesSyntax.Get("Markdown"); tab.Stamp = stamp; tab.MarkClean(); var empty = _active is { Path: null } a && a.Document.TextLength == 0 ? a : null; AddTab(tab); if (empty is not null) Detach(empty); _area.Focus();
    }

    /// <summary>Saves and closes every locked note in every window, and wipes the key from memory.</summary>
    async Task LockNow() { foreach (var w in NotesApp.Windows.ToList()) foreach (var t in w._tabs.Where(t => t.IsLocked).ToList()) if (!await w.CloseTab(t)) return; NotesLock.Forget(); Toast("Locked notes are locked"); }
    async Task ChangePin()
    {
        if (NotesLock.Vault() is not { } vault) { Toast("Locked notes aren't set up yet: lock a note first."); return; } if (!await UnlockKey("change the PIN for locked notes") || NotesLock.Key is not { } key) return; if (await AskPin("New PIN for locked notes", "Type the new PIN twice.", confirm: true) is not { } pin) { ForgetKeyIfNoneOpen(); return; }
        try { var k = (byte[])key.Clone(); await Task.Run(() => { vault.ChangePin(pin, k, NotesLock.Protector); NotesLock.Save(vault); }); CryptographicOperations.ZeroMemory(k); Toast("PIN changed"); } catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException) { Toast("The PIN couldn't be changed: " + e.Message); } ForgetKeyIfNoneOpen();
    }
    /// <summary>No locked note is open in any window: the key leaves memory.</summary>
    static void ForgetKeyIfNoneOpen() { if (!NotesApp.Windows.Any(w => w._tabs.Any(t => t.IsLocked))) NotesLock.Forget(); }
}
