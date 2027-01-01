using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using Avalonia.Input.Platform;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Highlighting;

namespace Arctolite.UI.Apps.Notes;

/// <summary>What makes it a notes app: buttons for lists and bold, pictures, folders, sharing, printing, two notes side by side, the outline.</summary>
public sealed partial class NotesWindow
{
    internal SideBar Side => _side; internal bool HasSheet => Sheets.IsOpen; NoteLook _look = null!; readonly StackPanel _format = new() { Orientation = Orientation.Horizontal }; Border _formatBar = null!; readonly Grid _panes = new();
    /// <summary>Written as a note: a note, a Markdown file, or an untitled tab (which becomes a note).</summary>
    static bool IsProse(NotesTab? t) => t is not null && (Preview.Suits(t) || t.Path is null && t.Language.Name == NotesSyntax.PlainText); bool Prose => IsProse(_active);
    static bool WrapsFor(NotesTab? t) => IsProse(t) ? S.WrapNotes : S.WordWrap;
    static FontFamily FontFor(NotesTab? t) => !IsProse(t) || t!.Path is not null && !t.IsQuickNote ? new FontFamily(S.FontFamily) : S.NoteFont switch { "mono" => new FontFamily(S.FontFamily), "serif" => new FontFamily("New York, Georgia, Times New Roman"), _ => Skin.UiFont };
    internal void FocusText() => _area.Focus();
    internal Task<int> Choose(string title, List<(string, string)> options) => Sheets.Pick(title, options);
    /// <summary>The text of every open, readable tab: what a search should see, saved or not.</summary>
    internal IReadOnlyDictionary<string, string> OpenText() { var all = new Dictionary<string, string>(); foreach (var t in NotesApp.Windows.SelectMany(w => w._tabs)) if (t is { Path: { } p, Waiting: null, IsLocked: false, IsDirty: true } && t.Document.TextLength < 5_000_000) all[p] = t.Document.Text; return all; }
    internal async Task<IReadOnlyList<string>> FolderFiles(string root) { if (_folderFiles.Count == 0) { var all = await Task.Run(() => IndexFolder(root)); if (Folder == root) _folderFiles = all; } return _folderFiles; }

    void BuildNotes()
    {
        _look = new NoteLook(_area) { Size = () => _ed.FontSize, Open = Mac.OpenFile }; void B(string glyph, string name, Action act) { var b = IconButton(glyph, name, act, 36); b.Margin = new Thickness(0, 0, 2, 0); _format.Children.Add(b); } GlassButton? heads = null;
        B("sf:textformat.size", "Heading or plain text", () => ShowMenu([new("sf:textformat.size.larger", "Title", () => Mark(NoteLists.Mark.H1)), new("sf:textformat.size", "Heading", () => Mark(NoteLists.Mark.H2)), new("sf:textformat.size.smaller", "Subheading", () => Mark(NoteLists.Mark.H3)), new("sf:text.alignleft", "Plain text", () => Mark(NoteLists.Mark.None))], heads)); heads = (GlassButton)_format.Children[^1];
        B("sf:bold", "Bold (⌘B)", () => Around("**")); B("sf:italic", "Italic (⌘I)", () => Around("*")); B("sf:strikethrough", "Struck through", () => Around("~~")); B("sf:checklist", "Checklist (⇧⌘C)", () => Mark(NoteLists.Mark.Check)); B("sf:list.bullet", "List", () => Mark(NoteLists.Mark.Bullet)); B("sf:list.number", "Numbered list", () => Mark(NoteLists.Mark.Number)); B("sf:text.quote", "Quote", () => Mark(NoteLists.Mark.Quote)); B("sf:link", "Link", () => Go(AddLink())); B("sf:paperclip", "Picture or file", () => Go(AddFile())); B("sf:tablecells", "Table", AddTable); B("sf:list.bullet.indent", "Outline (⌘R)", Outline);
        var scroll = new ScrollViewer { Content = _format, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }; scroll.AddHandler(PointerWheelChangedEvent, (_, e) => { e.Handled = true; scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - (Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y) * 50); }, RoutingStrategies.Tunnel); _formatBar = new Border { Child = scroll, Padding = new Thickness(8, 1), BorderThickness = new Thickness(0, 0, 0, 1) };
    }
    /// <summary>Whether line numbers and the like are for this tab: a note is only its text, unless they're wanted.</summary>
    static bool Tools(NotesTab? t) => S.NoteTools || !IsProse(t) || t!.Path is not null && !t.IsQuickNote; bool HasMap => S.Minimap && !_distraction && Tools(_active) && Bounds.Width is 0 or > 620;
    /// <summary>Letters, wrapping, buttons and pictures for the tab on show.</summary>
    void DressNote()
    {
        bool prose = Prose; _ed.ShowLineNumbers = S.LineNumbers && !_distraction && Tools(_active); _ed.Padding = new Thickness(Tools(_active) ? 4 : 18, Tools(_active) ? 0 : 8, 0, 0); _map.IsVisible = HasMap; _formatBar.IsVisible = S.FormatBar && prose && !_distraction; _ed.FontFamily = FontFor(_active); _ed.WordWrap = WrapsFor(_active) || _distraction; _look.Dir = _active?.Path is { } p ? Path.GetDirectoryName(p) : null; _look.Soft = B(_theme.LineNumbers); _look.Ink = B(_theme.Foreground); _look.Accent = Skin.AccentBrush; bool now = S.NoteLook && prose && _active is { IsBig: false }; if (_look.Enabled && now) _area.TextView.Redraw(); _look.Enabled = now; if (_formatBar.IsVisible) foreach (var b in _format.Children.OfType<GlassButton>()) b.SetForeground(P.Text); _formatBar.BorderBrush = P.Line; _formatBar.Background = B(_theme.Background);
    }

    // ───────── writing ─────────

    bool Writes() { if (_ed.IsReadOnly || _active is not { Waiting: null }) return false; _multi.Clear(); return true; }
    /// <summary>Puts marks around the selection or the word at the cursor, or takes them away.</summary>
    void Around(string mark)
    {
        if (!Writes()) return; int s, n; if (!_area.Selection.IsEmpty) { var g = _area.Selection.SurroundingSegment; s = g.Offset; n = g.Length; } else { s = _ed.CaretOffset; int e = s; while (s > 0 && char.IsLetterOrDigit(Doc.GetCharAt(s - 1))) s--; while (e < Doc.TextLength && char.IsLetterOrDigit(Doc.GetCharAt(e))) e++; n = e - s; } int k = mark.Length;
        var text = Doc.GetText(s, n); while (n > 0 && char.IsWhiteSpace(text[0])) { s++; n--; text = text[1..]; } while (n > 0 && char.IsWhiteSpace(text[^1])) { n--; text = text[..^1]; } bool Has(int at) => at >= 0 && at + k <= Doc.TextLength && Doc.GetText(at, k) == mark && (k > 1 || !(at > 0 && Doc.GetCharAt(at - 1) == '*' || at + 1 < Doc.TextLength && Doc.GetCharAt(at + 1) == '*'));
        using (Doc.RunUpdate())
        {
            if (Has(s - k) && Has(s + n)) { Doc.Remove(s + n, k); Doc.Remove(s - k, k); Select(s - k, n); return; } if (n >= 2 * k && text.StartsWith(mark, StringComparison.Ordinal) && text.EndsWith(mark, StringComparison.Ordinal) && (k > 1 || !text.StartsWith("**", StringComparison.Ordinal))) { Doc.Remove(s + n - k, k); Doc.Remove(s, k); Select(s, n - 2 * k); return; }
            // Each line on its own: marks don't reach over the end of a paragraph.
            if (text.Contains('\n')) { var all = text.Split('\n').Select(l => { if (l.Trim().Length == 0) return l; int from = NoteLists.Read(l)?.Length ?? l.Length - l.TrimStart().Length; return l[..from] + mark + l[from..].TrimEnd() + mark; }); var t = string.Join('\n', all); Doc.Replace(s, n, t); Select(s, t.Length); return; } Doc.Insert(s + n, mark); Doc.Insert(s, mark); Select(s + k, n);
        }
    }
    void Select(int at, int n) { _area.ClearSelection(); if (n > 0) _ed.Select(at, n); _ed.CaretOffset = at + n; if (n > 0) _area.Selection = Selection.Create(_area, at, at + n); _area.Focus(); }
    void Mark(NoteLists.Mark mark)
    {
        if (!Writes()) return; var (first, last) = SelectedLines(); var lines = new List<string>(); for (var l = first; l is not null; l = l.NextLine) { lines.Add(Doc.GetText(l)); if (l == last) break; } bool sel = !_area.Selection.IsEmpty; int from = first.LineNumber, line = _area.Caret.Line, right = Doc.GetLineByNumber(line).EndOffset - _ed.CaretOffset; var next = NoteLists.Set(lines, mark);
        Doc.Replace(first.Offset, last.EndOffset - first.Offset, string.Join('\n', next)); _area.ClearSelection(); var at = Doc.GetLineByNumber(line); _ed.CaretOffset = Math.Max(at.Offset, at.EndOffset - right); if (sel && next.Count > 1) { var a = Doc.GetLineByNumber(from); var b = Doc.GetLineByNumber(from + next.Count - 1); _area.Selection = Selection.Create(_area, a.Offset, b.EndOffset); } _area.Focus();
    }
    /// <summary>Return in a list goes on with the list; on an empty item it ends it.</summary>
    bool ContinueList()
    {
        if (!Prose || _ed.IsReadOnly || !_area.Selection.IsEmpty) return false; var line = Doc.GetLineByOffset(_ed.CaretOffset); if (line.Length is 0 or > 20_000 || _look.InCode(Doc, line.LineNumber)) return false; if (NoteLists.Return(Doc.GetText(line), _ed.CaretOffset - line.Offset) is not { } r) return false;
        using (Doc.RunUpdate())
        {
            if (r.Insert is null) { Doc.Replace(line.Offset, r.Remove, r.With); _ed.CaretOffset = line.Offset + r.With.Length; } else
            {
                int c = _ed.CaretOffset; while (c < Doc.TextLength && Doc.GetCharAt(c) == ' ') Doc.Remove(c, 1); Doc.Insert(c, r.Insert); _ed.CaretOffset = c + r.Insert.Length; var now = Doc.GetLineByOffset(_ed.CaretOffset);
                if (NoteLists.Read(Doc.GetText(now)) is { Numbered: true } me && int.TryParse(me.Mark[..^1], out int n)) { n++; for (var l = now.NextLine; l is not null; l = l.NextLine) { var t = Doc.GetText(l); if (t.StartsWith(me.Indent + " ", StringComparison.Ordinal) || t.StartsWith(me.Indent + "\t", StringComparison.Ordinal)) continue; if (NoteLists.Renumber(t, me.Indent, ref n) is not { } with) break; if (with != t) Doc.Replace(l.Offset, l.Length, with); } }
            }
        }
        _area.Caret.BringCaretToView(); return true;
    }
    /// <summary>Tab in a list moves the item in, ⇧Tab out.</summary>
    bool IndentItem(bool back) { if (!Prose || _ed.IsReadOnly || !_area.Selection.IsEmpty) return false; var line = Doc.GetLineByOffset(_ed.CaretOffset); if (line.Length > 20_000 || NoteLists.Read(Doc.GetText(line)) is not { } l) return false; if (back && l.Indent.Length == 0) return true; Indent(back ? -1 : 1); return true; }
    void AddTable()
    {
        if (!Writes()) return; var line = Doc.GetLineByOffset(_ed.CaretOffset); var before = line.Length == 0 ? line.PreviousLine is { Length: > 0 } ? "\n" : "" : "\n\n"; int at = line.Length == 0 ? line.Offset : line.EndOffset; Doc.Insert(at, before + "| One | Two | Three |\n| --- | --- | --- |\n|  |  |  |\n|  |  |  |\n"); Select(at + before.Length + 2, 3); if (!S.Preview) Toast("The table shows as one in the preview.", "Show", TogglePreview);
    }
    async Task AddLink()
    {
        if (!Writes()) return; var sel = _area.Selection.IsEmpty ? "" : _area.Selection.GetText(); if (sel.Contains('\n')) sel = ""; int pick = await Sheets.Pick("Add a link", [("sf:globe", "To a web page…"), ("sf:note.text", "To another note…")]); if (pick < 0) return;
        if (pick == 0) { var u = await Sheets.Prompt("Link to a web page", "Address", LooksWeb(sel) ? sel : "https://", "Add"); if (string.IsNullOrWhiteSpace(u) || u.Trim() == "https://") return; u = u.Trim().Replace(" ", "%20").Replace(")", "%29"); if (!u.Contains("://") && !u.StartsWith("mailto:", StringComparison.Ordinal)) u = "https://" + u; var words = sel.Length > 0 && !LooksWeb(sel) ? sel : Regex.Replace(u, "^https?://(www\\.)?", "").TrimEnd('/'); Insert($"[{words.Replace("[", "(").Replace("]", ")")}]({u})"); return; }
        if (await Settled() is not { } dir) return; var notes = NoteLibrary.Notes.Where(n => !n.Locked && n.Path != _active?.Path).OrderByDescending(n => n.Edited).ToList(); if (notes.Count == 0) { Toast("There's no other note yet."); return; } _quick.Show("Link to a note: type its name", _ => notes.Select(n => new QuickItem("sf:note.text", n.Title, n.Folder.Length > 0 ? n.Folder.Replace("/", " › ") : null, null, _ => Insert(NotePictures.LinkTo(dir, n.Path, sel.Length > 0 ? sel : n.Title)))).ToList());
    }
    static bool LooksWeb(string s) => s.Length > 4 && !s.Contains(' ') && (NotePage.IsWeb(s) || Regex.IsMatch(s, @"^[\w-]+(\.[\w-]+)+(/\S*)?$"));
    void Insert(string text) { if (!Writes()) return; int s = _ed.CaretOffset, n = 0; if (!_area.Selection.IsEmpty) { var g = _area.Selection.SurroundingSegment; s = g.Offset; n = g.Length; } _area.ClearSelection(); Doc.Replace(s, n, text); _ed.CaretOffset = s + text.Length; _area.Caret.BringCaretToView(); _area.Focus(); }

    // ───────── pictures and files ─────────

    /// <summary>The folder the shown note is in; an untitled tab becomes a note first, so there's a place for its pictures.</summary>
    async Task<string?> Settled()
    {
        if (_active is not { Waiting: null } t) return null; if (t.Path is null) { if (!await SaveAsNote(t, false)) { var path = NotesStore.NewNotePath(); var r = await Write(t, t.Take(path, ask: true), manual: false, now: false); if (r.End != SaveEnd.Ok) { Toast("The note couldn't be saved: " + r.Why); return null; } } DressNote(); } return t.Path is { } p ? Path.GetDirectoryName(p) : null;
    }
    async Task AddFile() { if (!Writes()) return; var files = await Pick.Files(this, "Add pictures or files"); if (files.Count > 0) await AttachFiles(files); }
    /// <summary>Copies files beside the note and links them where the cursor is.</summary>
    internal async Task AttachFiles(IReadOnlyList<string> files)
    {
        if (!Writes() || await Settled() is not { } dir) return; if (_active!.IsLocked && !await Sheets.Confirm("Add it to a locked note?", "Only the text of a locked note is encrypted. Its pictures and files stay readable in the Attachments folder.", "Add anyway")) return;
        try { var marks = await Task.Run(() => files.Where(File.Exists).Select(f => NotePictures.Attach(dir, f)).ToList()); if (marks.Count > 0) InsertBlock(string.Join("\n", marks)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("It couldn't be added: " + NoteFiles.Say(e)); }
    }
    void InsertBlock(string text) { var line = Doc.GetLineByOffset(_ed.CaretOffset); bool start = _ed.CaretOffset == line.Offset, end = _ed.CaretOffset == line.EndOffset; Insert((start ? "" : "\n") + text + (end && line.NextLine is not null ? "" : "\n")); }
    /// <summary>A picture on the clipboard goes into the note as a file. False: there was none.</summary>
    async Task<bool> PastePicture()
    {
        if (!Prose || Clipboard is not { } c) return false; if (await c.TryGetBitmapAsync() is not { } b) return false; byte[] png; using (b) png = Png(b); await PutPicture(png); return true;
    }
    static byte[] Png(Bitmap b) { using var m = new MemoryStream(); b.Save(m, new PngBitmapEncoderOptions()); return m.ToArray(); }
    /// <summary>Files copied in Finder go into the note (their names are on the clipboard as text too).</summary>
    async Task<bool> PasteFiles()
    {
        if (!Prose || Clipboard is not { } c || await c.TryGetFilesAsync() is not { Length: > 0 } items) return false; var files = items.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).OfType<string>().Where(File.Exists).ToList(); if (files.Count == 0) return false; await AttachFiles(files); return true;
    }
    internal async Task PutPicture(byte[] png)
    {
        if (!Writes() || await Settled() is not { } dir) return; if (_active!.IsLocked && !await Sheets.Confirm("Add it to a locked note?", "Only the text of a locked note is encrypted. Its pictures stay readable in the Attachments folder.", "Add anyway")) return; try { InsertBlock(await Task.Run(() => NotePictures.Attach(dir, png))); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("The picture couldn't be added: " + NoteFiles.Say(e)); }
    }
    internal async Task Unused()
    {
        var open = OpenText(); var root = NotesStore.Folder; await NoteLibrary.Refresh(); List<string>? files; try { files = await Task.Run(() => NotePictures.Unused(root, NoteLibrary.Notes, open)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("The notes can't all be read: " + NoteFiles.Say(e)); return; }
        if (files is null) { Toast("You have locked notes, which may use some of them, so nothing is suggested."); return; } if (files.Count == 0) { Toast("Every picture and file belongs to a note."); return; } long size = files.Sum(f => new FileInfo(f).Length); if (!await Sheets.Confirm($"Move {(files.Count == 1 ? "1 file" : files.Count + " files")} to the Trash?", $"No note mentions {(files.Count == 1 ? "it" : "them")} any more ({size / 1048576.0:0.#} MB): " + string.Join(", ", files.Take(4).Select(Path.GetFileName)) + (files.Count > 4 ? "…" : "."), "Move to Trash", danger: true)) return;
        int bad = await Task.Run(() => files.Count(f => !Mac.Trash(f, out _))); Toast(bad == 0 ? "Moved to the Trash" : $"{bad} couldn't be moved.");
    }
    /// <summary>The link at the cursor: a web page, another note or a file.</summary>
    string? LinkHere()
    {
        if (_active is not { Waiting: null }) return null; var l = Doc.GetLineByOffset(_ed.CaretOffset); if (l.Length > 20_000) return null; var s = Doc.GetText(l); int c = _ed.CaretOffset - l.Offset; if (Prose && NoteLinks.At(s, c) is { } n && !_look.InCode(Doc, l.LineNumber)) return s.Substring(n.Start, n.Length); if (NotePictures.At(s, c) is { } k) return k.Target; return Regex.Matches(s, @"https?://[^\s<>""\]]+").FirstOrDefault(m => c >= m.Index && c <= m.Index + m.Length)?.Value.TrimEnd('.', ',', ')', ';', ':', '!', '?');
    }
    internal void OpenLink(string target)
    {
        if (target.StartsWith("[[", StringComparison.Ordinal) || target.StartsWith(NoteLinks.Scheme, StringComparison.Ordinal)) { Go(OpenNoteLink(target)); return; } if (NotePage.IsWeb(target)) { Mac.OpenUrl(target); return; } if (NotePictures.Resolve(_active?.Path is { } p ? Path.GetDirectoryName(p) : null, target) is not { } file) { Toast("That file isn't there any more."); return; } if (NoteLibrary.IsNote(file) || !NotePictures.Attaches(file)) Go(OpenPath(file)); else Mac.OpenFile(file);
    }
    /// <summary>A click on a check box in the preview.</summary>
    internal void Tick(int box)
    {
        if (_active is not { Waiting: null } || _ed.IsReadOnly) return; int n = 0; bool code = false; foreach (var l in Doc.Lines) { if (l.Length < 3) continue; var s = Doc.GetText(l.Offset, Math.Min(l.Length, 300)); var t = s.TrimStart(); if (t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("~~~", StringComparison.Ordinal)) { code = !code; continue; } if (code) continue; var m = Regex.Match(s, @"^\s*[-*+]\s+\[([ xX])\]"); if (m.Success && n++ == box) { NoteLook.Flip(Doc, l.Offset + m.Groups[1].Index); return; } }
    }

    // ───────── the outline ─────────

    void Outline()
    {
        if (_active is not { Waiting: null } t) return; var all = NoteOutline.Of(t.Document.TextLength > 5_000_000 ? "" : t.Document.Text, Prose ? "Markdown" : t.Language.Name); int here = _area.Caret.Line; if (all.Count == 0) { Toast(Prose ? "There are no headings yet: give a line one with the first button above the text." : "Nothing to list was found in this file."); return; }
        _quick.Show(Prose ? "Outline: type part of a heading" : "Outline: type part of a name", _ => all.Select((o, i) => new QuickItem(o.Line <= here && (i + 1 == all.Count || all[i + 1].Line > here) ? "sf:arrow.right" : o.Kind, new string('\u2003', o.Level) + o.Name, null, o.Line.ToString("N0"), _ => GoToLine(o.Line), o.Name)).ToList());
    }

    // ───────── words ─────────

    (ITextSourceVersion? Version, int Words) _count;
    /// <summary>How many words the shown note has (counted again only when it changed).</summary>
    string? WordCount()
    {
        if (!Prose || _active is not { Waiting: null, Document: { TextLength: > 0 and < 1_000_000 } d }) return null; if (_count.Version is not { } v || !v.BelongsToSameDocumentAs(d.Version) || v.CompareAge(d.Version) != 0) _count = (d.Version, Words(d.Text)); return _count.Words == 1 ? "1 word" : $"{_count.Words:N0} words";
    }
    internal static int Words(string s) { int n = 0; bool In = false; foreach (var c in s) { if (c is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF') { n++; In = false; continue; } bool w = char.IsLetterOrDigit(c) || In && c is '\'' or '’' or '-'; if (w && !In) n++; In = w; } return n; }
    async Task ShowCounts()
    {
        if (_active is not { Waiting: null } t) return; var sel = _area.Selection.IsEmpty ? null : _area.Selection.GetText(); await Sheets.Show<bool>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header(sel is null ? "In this text" : "In the selection", t.Title)); var x = sel ?? t.Document.Text; int words = Words(x); foreach (var (a, b) in new[] { ("Words", words.ToString("N0")), ("Characters", new System.Globalization.StringInfo(x.Length > 1_000_000 ? "" : x).LengthInTextElements.ToString("N0")), ("Characters without spaces", x.Count(c => !char.IsWhiteSpace(c)).ToString("N0")), ("Lines", (x.Count(c => c == '\n') + 1).ToString("N0")), ("Paragraphs", Regex.Split(x, @"\n\s*\n").Count(p => p.Trim().Length > 0).ToString("N0")), ("Time to read", words < 230 ? "under a minute" : $"about {Math.Round(words / 230.0)} min") }) { var row = new DockPanel { MinHeight = 32 }; var v = Ui.Text(b, 15, Skin.Text, FontWeight.SemiBold); DockPanel.SetDock(v, Dock.Right); row.Children.Add(v); row.Children.Add(Ui.Text(a, 15, Skin.SubText)); s.Children.Add(row); }
            var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); s.Children.Add(SheetHost.Buttons(ok)); return s;
        }, 420);
    }

    // ───────── folders, sharing, printing ─────────

    internal async Task NewNoteIn(string folder)
    {
        var path = NotesStore.NewNotePath(Path.Combine(NotesStore.Folder, folder)); try { await File.WriteAllTextAsync(path, ""); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("The note couldn't be made: " + NoteFiles.Say(e)); return; } if (!S.OpenFolders.Contains(folder)) { S.OpenFolders.Add(folder); AppHost.Save(NotesApp.Info, S); } await OpenPath(path); _side.NotesChanged(); _area.Focus();
    }
    internal async Task DuplicateNote(string path)
    {
        await SaveUnder(path); string to; try { to = await Task.Run(() => { var p = NoteLibrary.Free(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + " copy" + Path.GetExtension(path)); File.Copy(path, p); File.SetLastWriteTimeUtc(p, DateTime.UtcNow); return p; }); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("It couldn't be copied: " + NoteFiles.Say(e)); return; } await OpenPath(to); _side.NotesChanged();
    }
    /// <summary>What's typed in open tabs of these files is written first, so moving or trashing takes it along.</summary>
    internal async Task SaveUnder(string path) { foreach (var t in _tabs.Where(t => t.Path is { } p && (p == path || p.StartsWith(path + "/", StringComparison.Ordinal))).ToList()) if (t.IsDirty && !t.ChangedOnDisk) await AutoSaveTab(t, false, now: true); }
    internal void DropUnder(string path) { foreach (var t in _tabs.Where(t => t.Path?.StartsWith(path + "/", StringComparison.Ordinal) == true).ToList()) { NotesApp.DeleteBuffer(t); Detach(t); } ForgetKeyIfNoneOpen(); }

    /// <summary>Opens the file where a search found something and marks it.</summary>
    internal async Task OpenAt(TextHit h, string query, bool expression)
    {
        await OpenPath(h.Path); if ((NotesApp.LastActive ?? this) is not { _active: { } t } w || t.Path != h.Path || t.Waiting is not null) return; if (h.Line > w.Doc.LineCount) return; w.GoToLine(h.Line, h.Column); var l = w.Doc.GetLineByNumber(h.Line); int at = Math.Min(l.Offset + h.Column - 1, l.EndOffset), n = Math.Min(h.Length, l.EndOffset - at); if (n > 0) w._ed.Select(at, n);
    }

    internal void ShareFile(string path) => Go(Share(path));
    async Task Share(string? path)
    {
        var tab = path is null ? _active : _tabs.FirstOrDefault(t => t.Path == path); if (path is null && tab is null or { Document.TextLength: 0 }) { Toast("There's nothing to share yet."); return; } if (tab?.IsLocked == true) { Toast("A locked note isn't shared. Remove its lock first, or use Export."); return; } path ??= tab!.Path;
        int pick = await Sheets.Pick("Share", [("sf:text.alignleft", "The text"), (Glyph.Document, "A PDF (looks the same everywhere)"), ("sf:doc.text", "The file")], tab?.Title ?? NotesStore.NoteTitle(path!)); if (pick < 0) return;
        try
        {
            string text = tab is { Waiting: null } ? tab.Document.Text : (await Task.Run(() => NoteFiles.Read(path!))).Text; bool ok; if (pick == 0) ok = ShareMenu.Text(Actions, text); else { var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "arctolite-notes-share")).FullName; var name = tab is not null ? Path.GetFileNameWithoutExtension(SuggestName(tab)) : Path.GetFileNameWithoutExtension(path!); string file; if (pick == 1) await MakePdf(file = Path.Combine(dir, name + ".pdf"), text, tab?.Title ?? name, path, tab is null ? "Markdown" : tab.Language.Name, tab is null || IsProse(tab)); else { file = Path.Combine(dir, path is null ? SuggestName(tab!) : Path.GetFileName(path)); await File.WriteAllTextAsync(file, text); } ok = ShareMenu.Files(Actions, [file]); } if (!ok) Toast("macOS' share menu can't be shown here.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Toast("It couldn't be shared: " + NoteFiles.Say(e)); }
    }
    static async Task MakePdf(string to, string text, string title, string? path, string language, bool prose) => await NotePaper.Save(to, await Task.Run(() => prose ? NotePage.Parts(NoteLinks.Page(text, false)).ToList() : [NoteExport.ParsePlain(text, asCode: language != NotesSyntax.PlainText)]), title, path is null ? null : Path.GetDirectoryName(path));

    internal static Func<byte[], bool>? PrintStandIn { get; set; }
    async Task Print()
    {
        if (_active is not { Waiting: null } t) return; if (t.Document.TextLength == 0) { Toast("There's nothing to print yet."); return; } if (t.Document.TextLength > 5_000_000) { Toast("This file is too long to print."); return; } var file = Path.Combine(Path.GetTempPath(), "arctolite-notes-" + Guid.NewGuid().ToString("N") + ".pdf"); var title = t.Title;
        try { if (t.Document.TextLength > 100_000) Toast("Getting the pages ready…"); await MakePdf(file, t.Document.Text, title, t.Path, t.Language.Name, IsProse(t)); var pdf = await File.ReadAllBytesAsync(file); if (!(PrintStandIn?.Invoke(pdf) ?? Pdf.Print(pdf, title, this))) Toast("macOS' print sheet couldn't be opened."); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Toast("It couldn't be printed: " + NoteFiles.Say(e)); } finally { try { File.Delete(file); } catch (IOException) { } }
    }

    /// <summary>Notes from elsewhere: text and Markdown files (Apple Notes exports Markdown) are copied in, with the pictures they show.</summary>
    internal async Task ImportNotes()
    {
        int how = await Sheets.Pick("Bring in notes", [("sf:doc.on.doc", "Files…"), (Glyph.Folder, "A folder with everything in it…")], "Text and Markdown files are copied; the originals stay. In Apple Notes: File › Export as › Markdown."); if (how < 0) return; var root = NotesStore.Folder; int n;
        try
        {
            if (how == 1) { if (await Pick.Folder(this, "Bring in a folder of notes") is not { } dir) return; var to = NoteLibrary.Free(root, Path.GetFileName(dir.TrimEnd('/'))); if ((to + "/").StartsWith(dir.TrimEnd('/') + "/", StringComparison.Ordinal)) { Toast("That folder already holds your notes."); return; } n = await Task.Run(() => NoteLibrary.CopyAll(dir, to).Count(f => NoteLibrary.IsNote(f.To))); S.OpenFolders.Add(Path.GetFileName(to)); AppHost.Save(NotesApp.Info, S); }
            else { var files = (await Pick.Files(this, "Bring in notes")).Where(f => NoteLibrary.IsNote(f) && !NotesLock.IsLockedFile(f)).ToList(); if (files.Count == 0) return; n = await Task.Run(() => { foreach (var f in files) { var to = NoteLibrary.Free(root, Path.GetFileName(f)); var text = NoteFiles.Read(f).Text; foreach (var l in NotePictures.Links(text).DistinctBy(l => l.Target)) if (NotePictures.Resolve(Path.GetDirectoryName(f), l.Target) is { } pic && NotePictures.Attaches(pic) && NotePictures.At(NotePictures.Attach(root, pic), 1) is { } put) text = text.Replace("](" + l.Target, "](" + put.Target); File.WriteAllText(to, text); File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(f)); } return files.Count; }); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { Toast("Not everything could be brought in: " + NoteFiles.Say(e)); _side.NotesChanged(); return; } await NoteLibrary.Refresh(); Toast(n == 0 ? "There were no text or Markdown files in it." : n == 1 ? "1 note brought in" : $"{n:N0} notes brought in");
    }

    /// <summary>Where iCloud Drive is, when it's on.</summary>
    internal static string? CloudDrive { get { var p = MacApp.Headless ? Path.Combine(Storage.UserFolder("iCloud"), "Drive") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library/Mobile Documents/com~apple~CloudDocs"); return Directory.Exists(p) ? p : null; } }
    /// <summary>Another folder for the notes: they're copied there and checked, and only then do the old ones go to the Trash.</summary>
    internal async Task ChooseNotesFolder()
    {
        var now = NotesStore.Folder; bool own = NotesStore.IsChosen; var cloud = CloudDrive; var o = new List<(string, string)>(); var what = new List<string>(); void Add(string g, string t, string w) { o.Add((g, t)); what.Add(w); } if (cloud is not null && !now.StartsWith(cloud, StringComparison.Ordinal)) Add("sf:icloud", "iCloud Drive, in a folder “Arctolite Notes”", "cloud"); Add(Glyph.Folder, "Another folder…", "pick"); if (own || NotesStore.Gone is not null) Add("sf:internaldrive", "The usual place on this Mac", "usual");
        int i = await Sheets.Pick("Where notes are kept", o, "Now: " + (own ? Shorten(now) : "the usual place on this Mac") + ". In iCloud Drive they're on your other devices too, as plain text files."); if (i < 0) return; string? to = what[i] == "cloud" ? Path.Combine(cloud!, "Arctolite Notes") : what[i] == "usual" ? NotesStore.NotesDir : await Pick.Folder(this, "Keep notes in this folder"); if (to is null) return;
        try { to = await Task.Run(() => { Directory.CreateDirectory(to); return NoteFiles.Real(to).TrimEnd('/'); }); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("That folder can't be used: " + NoteFiles.Say(e)); return; } if (to == now) { Toast("Notes are kept there already."); return; } if ((to + "/").StartsWith(now + "/", StringComparison.Ordinal) || (now + "/").StartsWith(to + "/", StringComparison.Ordinal) && what[i] != "usual") { Toast("Choose a folder outside the one with your notes."); return; }
        await NoteLibrary.Refresh(); int n = NoteLibrary.Notes.Count, move = 1; if (n > 0) { move = await Sheets.Pick(n == 1 ? "Take your note along?" : $"Take your {n:N0} notes along?", [("sf:arrow.right.doc.on.clipboard", "Move them there"), ("sf:pause.circle", "Leave them where they are")], "Moving copies everything and checks it; then the old files go to the Trash. Notes left behind aren't in the list any more, but stay in their folder."); if (move < 0) return; }
        foreach (var w in NotesApp.Windows.ToList()) await w.SaveUnder(now); if (move == 0) { List<(string From, string To)> done; try { done = await Task.Run(() => NoteLibrary.CopyAll(now, to)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("They couldn't all be copied, so nothing was changed: " + NoteFiles.Say(e)); return; } Use(); foreach (var (a, b) in done) OnRenamed(a, b); int bad = await Task.Run(() => done.Count(f => !Mac.Trash(f.From, out _))); if (bad > 0) Toast($"The notes are in the new folder. {bad} old files couldn't be moved to the Trash."); else Toast("Notes are kept in " + Path.GetFileName(to) + " now"); } else { Use(); Toast("Notes are kept in " + Path.GetFileName(to) + " now"); }
        await NoteLibrary.Refresh(); foreach (var w in NotesApp.Windows) { w.RebuildTabs(); w.DressNote(); w.UpdateStatus(); w._side.Rebuild(); } _area.Focus();
        void Use() { S.NotesFolder = what[i] == "usual" ? null : to; AppHost.Save(NotesApp.Info, S); NotesStore.Settle(); }
    }

    // ───────── two at once ─────────

    TextEditor? _other; NotesTab? _otherTab; NoteLook? _otherLook; Border? _headA, _headB, _splitEdge; bool _right, _swapping; double _splitAt = 0.5;
    internal NotesTab? Beside => _otherTab; internal TextEditor? OtherEditor => _other;
    /// <summary>Shows a tab beside the one being written in. The cursor is always in one of them; a click in the other brings it there.</summary>
    internal void ShowBeside(NotesTab t)
    {
        if (_distraction) SetDistractionFree(false); if (_other is null)
        {
            _other = new TextEditor { IsReadOnly = true, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(4, 0, 0, 0) }; _other.TextArea.Template = EditorLook.Template; var o = _other.Options; o.EnableHyperlinks = o.EnableEmailHyperlinks = false; o.AllowScrollBelowDocument = o.InheritWordWrapIndentation = true; _other.TextArea.TextView.LineTransformers.Insert(0, new LongLines(_other.TextArea)); _otherLook = new(_other.TextArea) { Size = () => _ed.FontSize, Open = Mac.OpenFile }; AutomationProperties.SetName(_other.TextArea, "Text beside");
            _other.AddHandler(PointerPressedEvent, (_, e) => { if ((e.Source as Visual)?.GetSelfAndVisualAncestors().TakeWhile(v => v != _other).Any(v => v is Avalonia.Controls.Primitives.ScrollBar) == true) return; e.Handled = true; var tv = _other.TextArea.TextView; Swap(tv.GetPositionFloor(e.GetPosition(tv) + tv.ScrollOffset) is { } p ? _other.Document.GetOffset(p.Location) : null); }, RoutingStrategies.Tunnel);
            _headA = new Border { MinHeight = 38, Padding = new Thickness(12, 0, 2, 0) }; _headB = new Border { MinHeight = 38, Padding = new Thickness(12, 0, 2, 0) }; _panes.Children.Add(_headA); _panes.Children.Add(_headB); _panes.Children.Add(_other); _splitEdge = Edge("Width of the two sides", x => { _splitAt = Math.Clamp(x / Math.Max(1, _panes.Bounds.Width), 0.2, 0.8); Arrange(); }, () => _panes); _panes.Children.Add(_splitEdge);
        }
        _otherTab = t; if (t.Waiting is not null && t.Reading is null) Go(Read(t)); Arrange(); DressOther(null); ApplySideBar(); ApplyPreview(); Changed();
    }
    /// <summary>Two columns, or one above the other in a narrow window.</summary>
    void Arrange()
    {
        bool two = _otherTab is not null; _panes.ColumnDefinitions.Clear(); _panes.RowDefinitions.Clear(); foreach (var c in new Control?[] { _headA, _headB, _other, _splitEdge }) if (c is not null) c.IsVisible = two; Grid.SetColumnSpan(_waiting, 1); void At(Control c, int col, int row) { Grid.SetColumn(c, col); Grid.SetRow(c, row); } if (!two) { At(_ed, 0, 0); At(_waiting, 0, 0); return; }
        bool wide = _panes.Bounds.Width is 0 or >= 520; int a = _right ? 1 : 0, b = 1 - a; if (wide) { _panes.ColumnDefinitions.Add(new(new GridLength(_splitAt, GridUnitType.Star))); _panes.ColumnDefinitions.Add(new(new GridLength(1 - _splitAt, GridUnitType.Star))); _panes.RowDefinitions.Add(new(GridLength.Auto)); _panes.RowDefinitions.Add(new(GridLength.Star)); At(_headA!, a, 0); At(_ed, a, 1); At(_waiting, a, 1); At(_headB!, b, 0); At(_other!, b, 1); At(_splitEdge!, 1, 0); Grid.SetRowSpan(_splitEdge!, 2); _splitEdge!.HorizontalAlignment = HorizontalAlignment.Left; }
        else { foreach (var h in new[] { GridLength.Auto, GridLength.Star, GridLength.Auto, GridLength.Star }) _panes.RowDefinitions.Add(new(h)); At(_headA!, 0, a * 2); At(_ed, 0, a * 2 + 1); At(_waiting, 0, a * 2 + 1); At(_headB!, 0, b * 2); At(_other!, 0, b * 2 + 1); _splitEdge!.IsVisible = false; } Heads(wide);
    }
    void Heads(bool wide)
    {
        void Fill(Border h, NotesTab? t, bool mine, bool second) { var d = new DockPanel(); var x = IconButton(Glyph.Close, "Close this side", () => { if (mine) Swap(null); CloseBeside(); }, 36); x.SetForeground(P.SubText); DockPanel.SetDock(x, Dock.Right); d.Children.Add(x); var n = Ui.Text(t?.Title ?? "", 13, mine ? P.Text : P.SubText, mine ? FontWeight.SemiBold : FontWeight.Normal); d.Children.Add(n); h.Child = d; h.Background = B(_theme.Background); h.BorderBrush = P.Line; h.BorderThickness = new Thickness(second && wide ? 1 : 0, second && !wide ? 1 : 0, 0, 1); }
        if (_headA is null) return; Fill(_headA, _active, true, _right); Fill(_headB!, _otherTab, false, !_right); _other!.BorderBrush = _ed.BorderBrush = P.Line; _other.BorderThickness = new Thickness(wide && !_right ? 1 : 0, 0, 0, 0); _ed.BorderThickness = new Thickness(wide && _right ? 1 : 0, 0, 0, 0);
    }
    /// <summary>The other side looks as the writing side would for that tab.</summary>
    void DressOther(double? y)
    {
        if (_other is not { } o || _otherTab is not { } t) return; if (o.Document != t.Document) o.Document = t.Document; o.FontFamily = FontFor(t); o.FontSize = _ed.FontSize; o.WordWrap = WrapsFor(t); o.ShowLineNumbers = S.LineNumbers && Tools(t); o.Padding = new Thickness(Tools(t) ? 4 : 18, Tools(t) ? 0 : 8, 0, 0); o.Background = B(_theme.Background); o.Foreground = B(_theme.Foreground); o.LineNumbersForeground = B(_theme.LineNumbers); o.Options.IndentationSize = S.TabSize; o.Options.ShowSpaces = o.Options.ShowTabs = S.ShowWhitespace; var l = _otherLook!; l.Dir = t.Path is { } p ? Path.GetDirectoryName(p) : null; l.Soft = B(_theme.LineNumbers); l.Ink = B(_theme.Foreground); l.Accent = Skin.AccentBrush; l.Enabled = S.NoteLook && IsProse(t) && !t.IsBig;
        o.SyntaxHighlighting = t.Document.TextLength <= 300_000 && !HasLongLine(t.Document, LongLines.Code) ? NotesSyntax.Definition(t.Language, _theme) : null; o.TextArea.TextView.Redraw(); double at = y ?? t.ScrollY; Dispatcher.UIThread.Post(() => { if (_otherTab == t) o.ScrollToY(at); }, DispatcherPriority.Loaded); Heads(_panes.Bounds.Width is 0 or >= 520);
    }
    /// <summary>The writing side and the other one change places on screen, so writing goes on where the click was.</summary>
    void Swap(int? at)
    {
        if (_other is null || _otherTab is not { } to || _active is not { } from) return; double y = _other.VerticalOffset, was = _ed.VerticalOffset; _swapping = true; try { _right = !_right; _otherTab = from; if (at is { } o) to.CaretOffset = o; if (to == from) { _multi.Clear(); if (at is { } c) _ed.CaretOffset = c; } else { to.ScrollY = y; Activate(to); } } finally { _swapping = false; }
        Arrange(); DressOther(was); Dispatcher.UIThread.Post(() => { if (_active == to) _ed.ScrollToY(y); }, DispatcherPriority.Loaded); _area.Focus();
    }
    internal void CloseBeside() { if (_otherTab is null) return; _otherTab = null; _otherLook!.Enabled = false; _other!.Document = new TextDocument(); _right = false; Arrange(); ApplySideBar(); ApplyPreview(); Changed(); _area.Focus(); }
    internal async Task OpenBeside(string path)
    {
        var real = await Task.Run(() => NoteFiles.Real(path)); if (!File.Exists(real)) { Toast($"{Path.GetFileName(path)} isn't there any more."); return; } if (NotesLock.IsLockedFile(real)) { Toast("A locked note opens on its own."); return; } foreach (var w in NotesApp.Windows) if (w != this && w.FindTab(real) is not null) { Toast("It's open in another window."); return; }
        var t = FindTab(real); if (t is null) { AddTab(t = NotesTab.ForFile(real), activate: false); } if (_active is { Path: null, Document.TextLength: 0 } or null) { Activate(t); return; } ShowBeside(t);
    }
    /// <summary>Waits for the new shortcut.</summary>
    async Task ChooseKeys()
    {
        QuickKeys.Release(); var got = await Sheets.Show<(KeyCombo Keys, string Name)?>(done =>
        {
            var s = new StackPanel(); s.Children.Add(SheetHost.Header("Press the new keys", "Hold ⌃, ⌥, ⇧ or ⌘ and press a key.")); var shown = Ui.Text(NotesApp.KeyLabel, 24, Skin.SubText, FontWeight.SemiBold); shown.HorizontalAlignment = HorizontalAlignment.Center; var field = new Border { Child = shown, Focusable = true, Background = Skin.GlassFill, BorderBrush = Skin.AccentInk, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(14), Padding = new Thickness(20, 18) }; AutomationProperties.SetName(field, "New shortcut"); var why = Ui.Text("", 13, Skin.Danger, wrap: true); why.Margin = new Thickness(0, 8, 0, 0); s.Children.Add(field); s.Children.Add(why);
            (KeyCombo Keys, string Name)? now = null; var use = new GlassButton(null, "Use these keys", accent: true) { IsEnabled = false }; use.Click += () => done(now); var no = new GlassButton(null, "Cancel"); no.Click += () => done(null); field.KeyDown += (_, e) => { if (e.Key == Key.Tab || QuickKeys.From(e) is not { } k) return; e.Handled = true; var trouble = QuickKeys.Problem(k.Keys, k.Name); shown.Text = QuickKeys.Label(k.Keys, k.Name); shown.Foreground = trouble is null ? Skin.Text : Skin.SubText; why.Text = trouble ?? ""; now = trouble is null ? k : null; use.IsEnabled = now is not null; };
            s.Children.Add(SheetHost.Buttons(no, use)); field.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => field.Focus(), DispatcherPriority.Input); return s;
        }, 480);
        if (got is { } g) { S.QuickKey = g.Keys.Code; S.QuickMods = g.Keys.Mods; S.QuickKeyName = g.Name; S.QuickNote = true; AppHost.Save(NotesApp.Info, S); } NotesApp.ApplyQuick(); if (NotesApp.Trouble is { } bad) Toast(bad); else if (got is not null) Toast($"{NotesApp.KeyLabel} brings a new note");
    }
    /// <summary>Put away in the menu bar: locked notes don't stay open unseen.</summary>
    internal async Task PutAway() { if (NotesLock.HasKey) await LockNow(); }
    void SearchEverywhere() { if (!S.SideBar) ToggleSideBar(); if (!_side.IsVisible) { Toast("Make the window wider to search in all notes."); return; } var sel = _area.Selection.IsEmpty || _area.Selection.IsMultiline ? null : _area.Selection.GetText(); _side.StartSearch(_active?.Path is { } p && Folder is { } f && p.StartsWith(f + "/", StringComparison.Ordinal), sel); }
    void SplitTab() { if (_otherTab is not null) CloseBeside(); else if (_active is { } t) ShowBeside(_tabs.Count > 1 ? _tabs[(_tabs.IndexOf(t) + 1) % _tabs.Count] : t); }
}

/// <summary>A heading or a named piece of code.</summary>
sealed record OutlineItem(string Name, int Line, int Level, string Kind);
/// <summary>The headings of a note, or the functions and types of a program, found by their looks.</summary>
static class NoteOutline
{
    const string Fn = "sf:function", Type = "sf:cube", Head = "sf:number", Key = "sf:tag";
    static readonly Dictionary<string, (string Pattern, string Kind)[]> Ways = new()
    {
        ["C#"] = [(@"^(\s*)(?:(?:public|private|protected|internal|static|sealed|abstract|partial|readonly|unsafe|file|ref)\s+)*(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?|namespace)\s+([\w.]+)", Type), (@"^(\s*)(?:(?:public|private|protected|internal|static|async|override|virtual|abstract|sealed|partial|unsafe|extern|new)\s+)*(?!(?:return|await|else|new|throw|using|yield|case|goto|in|is|var)\b)[\w<>\[\],.?()]+\s+([A-Za-z_]\w*)\s*(?:<[^>]+>)?\([^;]*$", Fn), (@"^(\s*)(?:(?:public|private|protected|internal|static|async|override|virtual)\s+)*(?!(?:return|await|else|new|throw|using|yield|var)\b)[\w<>\[\],.?]+\s+([A-Za-z_]\w*)\s*(?:<[^>]+>)?\([^()]*\)\s*(?:=>|\{).*$", Fn)],
        ["Python"] = [(@"^(\s*)class\s+(\w+)", Type), (@"^(\s*)(?:async\s+)?def\s+(\w+)", Fn)], ["Ruby"] = [(@"^(\s*)(?:class|module)\s+([\w:]+)", Type), (@"^(\s*)def\s+([\w.?!=]+)", Fn)],
        ["JavaScript"] = [(@"^(\s*)(?:export\s+)?(?:default\s+)?(?:abstract\s+)?(?:class|interface|enum|type|namespace)\s+(\w+)", Type), (@"^(\s*)(?:export\s+)?(?:default\s+)?(?:async\s+)?function\s*\*?\s*(\w+)", Fn), (@"^(\s*)(?:export\s+)?(?:const|let|var)\s+(\w+)\s*(?::[^=]+)?=\s*(?:async\s*)?(?:\([^)]*\)|\w+)\s*(?::[^=]+)?=>", Fn), (@"^(\s+)(?:(?:public|private|protected|static|async|get|set|readonly)\s+)*(?!(?:if|for|while|switch|catch|return|function)\b)(\w+)\s*\([^)]*\)\s*(?::[^{]+)?\{", Fn)],
        ["Go"] = [(@"^()type\s+(\w+)", Type), (@"^()func\s+(?:\([^)]*\)\s*)?(\w+)", Fn)], ["Rust"] = [(@"^(\s*)(?:pub(?:\([^)]*\))?\s+)?(?:struct|enum|trait|mod|impl(?:<[^>]+>)?)\s+([\w:<>]+)", Type), (@"^(\s*)(?:pub(?:\([^)]*\))?\s+)?(?:async\s+|const\s+|unsafe\s+)*fn\s+(\w+)", Fn)],
        ["Swift"] = [(@"^(\s*)(?:(?:public|private|internal|open|final|fileprivate|indirect|@\w+)\s+)*(?:class|struct|enum|protocol|extension|actor)\s+([\w.]+)", Type), (@"^(\s*)(?:(?:public|private|internal|open|final|static|class|override|mutating|fileprivate|@\w+)\s+)*func\s+(\w+)", Fn)],
        ["Lua"] = [(@"^(\s*)(?:local\s+)?function\s+([\w.:]+)", Fn)], ["PHP"] = [(@"^(\s*)(?:(?:abstract|final)\s+)?(?:class|interface|trait|enum)\s+(\w+)", Type), (@"^(\s*)(?:(?:public|private|protected|static)\s+)*function\s+&?(\w+)", Fn)], ["CSS"] = [(@"^(\s*)([.#@:\w\[*][^{};]*?)\s*\{", Key)], ["SQL"] = [(@"(?i)^(\s*)create\s+(?:or\s+replace\s+)?(?:temp(?:orary)?\s+)?(?:table|view|function|procedure|index|trigger)\s+(?:if\s+not\s+exists\s+)?([\w.""`\[\]]+)", Type)],
        ["TeX"] = [(@"^()\\(?:part|chapter|section|subsection|subsubsection)\*?\{([^}]+)\}", Head)], ["INI"] = [(@"^()\[([^\]]+)\]", Key)], ["HTML"] = [(@"<(h[1-6])[^>]*>([^<]+)", Head)], ["Shell"] = [(@"^(\s*)(?:function\s+)?([\w-]+)\s*\(\)\s*\{", Fn)], ["YAML"] = [(@"^()([\w.-]+):", Key)],
    };
    static string Family(string l) => l switch { "TypeScript" => "JavaScript", "Kotlin" => "Kotlin", "Java" or "C++" or "C" or "Objective-C" => "C#", "TOML" => "INI", "XML" => "HTML", _ => l };
    public static IReadOnlyList<OutlineItem> Of(string text, string language)
    {
        var all = new List<OutlineItem>(); var lines = text.Split('\n'); if (language == "Markdown") { bool code = false; for (int i = 0; i < lines.Length; i++) { var l = lines[i]; var t = l.TrimStart(); if (t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith("~~~", StringComparison.Ordinal)) code = !code; if (!code && l.Length > 1 && NoteLook.Heading().Match(l) is { Success: true } h && NotesStore.Plain(l) is { Length: > 0 } n) all.Add(new(NotesStore.Cut(n, 80), i + 1, h.Groups[1].Length - 1, Head)); } return Settle(all); }
        if (Family(language) == "Kotlin") Ways.TryAdd("Kotlin", [(@"^(\s*)(?:(?:public|private|internal|open|abstract|sealed|data|inner|enum|annotation)\s+)*(?:class|interface|object)\s+(\w+)", Type), (@"^(\s*)(?:(?:public|private|internal|protected|open|override|suspend|inline)\s+)*fun\s+(?:<[^>]+>\s*)?([\w.]+)", Fn)]);
        if (!Ways.TryGetValue(Family(language), out var ways)) return []; var how = ways.Select(w => (new Regex(w.Pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50)), w.Kind)).ToArray();
        for (int i = 0; i < lines.Length && all.Count < 5000; i++) { if (lines[i].Length is < 3 or > 400) continue; foreach (var (r, kind) in how) try { if (r.Match(lines[i].TrimEnd('\r')) is { Success: true } m) { all.Add(new(NotesStore.Cut(m.Groups[2].Value.Trim(), 80), i + 1, m.Groups[1].Value is ['h', var d] ? d - '1' : m.Groups[1].Value.Replace("\t", "    ").Length, kind)); break; } } catch (RegexMatchTimeoutException) { break; } } return Settle(all);
    }
    /// <summary>However far in they stand, the levels are 0, 1, 2…</summary>
    static IReadOnlyList<OutlineItem> Settle(List<OutlineItem> all) { var levels = all.Select(o => o.Level).Distinct().Order().ToList(); return all.Select(o => o with { Level = Math.Min(4, levels.IndexOf(o.Level)) }).ToList(); }
}
