using Arctolite.Services;
using AvaloniaEdit;
using AvaloniaEdit.Editing;

namespace Arctolite.UI.Apps.Notes;

/// <summary>The keyboard and the menu bar: Sublime Text's shortcuts on a Mac, and every key a Mac text field knows.</summary>
public sealed partial class NotesWindow
{
    string _once = ""; long _onceAt; bool _onceBar;
    /// <summary>A shortcut can arrive as a key and through the menu bar: it happens once.</summary>
    void Once(string what, Action act, bool bar = false) { long t = Environment.TickCount64; if (_once == what && bar != _onceBar && t - _onceAt < 200) return; _once = what; _onceAt = t; _onceBar = bar; act(); }
    /// <summary>An action on the text: not while a sheet or panel is up.</summary>
    bool Busy => Sheets.IsOpen || Menu.IsOpen || _quick.IsOpen;

    void OnKey(object? sender, KeyEventArgs e)
    {
        var k = e.Key; var m = e.KeyModifiers; bool cmd = m.HasFlag(KeyModifiers.Meta), shift = m.HasFlag(KeyModifiers.Shift), alt = m.HasFlag(KeyModifiers.Alt), ctrl = m.HasFlag(KeyModifiers.Control); if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.CapsLock) return;
        if (e.Handled || Busy) return; if (FocusManager?.GetFocusedElement() is null or NotesWindow) _area.Focus(); bool ed = _area.IsKeyboardFocusWithin; if (ed && _caret.Composing) return; // the input method's keys
        if (ed && OfferKey(k, m)) { e.Handled = true; return; } if (ed && k == Key.Escape && m == KeyModifiers.Alt) { e.Handled = true; Suggest(asked: true); return; }
        void Run(Action a) { e.Handled = true; a(); } void Do(string what, Action a) { e.Handled = true; Once(what, a); } void Ed(Action a) { if (ed) Run(a); }
        if (_distraction && k == Key.Escape && !_multi.Active) { Run(() => SetDistractionFree(false)); return; }

        // ⌘K, then another.
        if ((DateTime.UtcNow - _chordK).TotalSeconds < 2 && (cmd || m == KeyModifiers.None)) { _chordK = default; switch (k) { case Key.B: Run(ToggleSideBar); return; case Key.U: Run(() => ChangeCase(true)); return; case Key.L: Run(() => ChangeCase(false)); return; case Key.W: Run(() => Go(CloseMany(_tabs.ToList()))); return; case Key.K: Run(() => DeleteTo(To.ParagraphEnd)); return; case Key.J: Run(() => _folds.All(false)); return; case Key.D1: Run(() => _folds.All(true)); return; } if (!cmd) return; }
        if (m == KeyModifiers.Meta && k == Key.K) { _chordK = DateTime.UtcNow; e.Handled = true; return; }

        switch (m)
        {
            case KeyModifiers.Meta:
                switch (k)
                {
                    case Key.N: Do("new", () => NewTab()); return; case Key.T: Do("new", () => NewTab()); return; case Key.O: Do("open", () => Go(OpenFileDialog())); return; case Key.S: Do("save", () => { if (_active is not null) Go(Save(_active)); }); return; case Key.P: Do("goto", GotoAnything); return; case Key.F: Do("find", () => _find.Open(false)); return; case Key.G: Do("next", () => _find.Find(true)); return; case Key.R: Do("outline", Outline); return; case Key.B: if (ed && Prose) Do("bold", () => Around("**")); return; case Key.I: if (ed && Prose) Do("italic", () => Around("*")); return; case Key.E: Do("use", _find.UseSelection); return;
                    case Key.OemPlus or Key.Add: Do("bigger", () => Zoom(1)); return; case Key.OemMinus or Key.Subtract: Do("smaller", () => Zoom(-1)); return; case Key.D0 or Key.NumPad0: Do("size", () => Zoom(0)); return; case Key.OemComma: Do("settings", () => Go(ShowSettings())); return;
                    case >= Key.D1 and <= Key.D9: Run(() => { int i = k == Key.D9 ? _tabs.Count - 1 : k - Key.D1; if (i < _tabs.Count) Activate(_tabs[i]); }); return;
                    case Key.Z: if (ed) Do("undo", () => Undo(false)); return; case Key.A: if (ed) Do("all", SelectAll); return; case Key.C: if (ed) Do("copy", () => CopyOrCut(false)); return; case Key.X: if (ed) Do("cut", () => CopyOrCut(true)); return; case Key.V: if (ed) Do("paste", () => Go(Paste())); return;
                    case Key.D: Ed(() => _multi.SelectNext()); return; case Key.L: Ed(SelectLine); return; case Key.OemQuestion or Key.Divide: Ed(ToggleComment); return; case Key.OemCloseBrackets: Ed(() => Indent(1)); return; case Key.OemOpenBrackets: Ed(() => Indent(-1)); return; case Key.Enter: Ed(() => InsertLine(true)); return;
                    case Key.Left: Ed(() => Move(To.LineStart, false)); return; case Key.Right: Ed(() => Move(To.LineEnd, false)); return; case Key.Up: Ed(() => Move(To.Top, false)); return; case Key.Down: Ed(() => Move(To.Bottom, false)); return; case Key.Back: Ed(() => DeleteTo(To.ParagraphStart)); return; case Key.Delete: Ed(() => DeleteTo(To.ParagraphEnd)); return;
                }
                return;
            case KeyModifiers.Meta | KeyModifiers.Shift:
                switch (k)
                {
                    case Key.N: Do("window", () => NotesApp.NewWindow()); return; case Key.O: Do("folder", () => Go(OpenFolderDialog())); return; case Key.S: Do("saveas", () => { if (_active is not null) Go(Save(_active, saveAs: true)); }); return; case Key.P: Do("palette", CommandPalette); return; case Key.T: Do("reopen", ReopenClosed); return; case Key.W: Do("closewindow", Close); return; case Key.G: Do("previous", () => _find.Find(false)); return; case Key.F: Do("search", SearchEverywhere); return; case Key.C: if (ed && Prose) Do("check", () => Mark(NoteLists.Mark.Check)); return; case Key.M: Do("preview", TogglePreview); return; case Key.OemPlus or Key.Add: Do("bigger", () => Zoom(1)); return;
                    case Key.OemOpenBrackets: Run(() => NextTab(-1)); return; case Key.OemCloseBrackets: Run(() => NextTab(1)); return; case Key.Z: if (ed) Do("redo", () => Undo(true)); return; case Key.V: if (ed) Do("paste", () => Go(Paste())); return; case Key.D: Ed(DuplicateLines); return; case Key.L: Ed(_multi.SplitIntoLines); return; case Key.J: Ed(JoinLines); return; case Key.K: Ed(DeleteLines); return; case Key.Enter: Ed(() => InsertLine(false)); return; case Key.OemQuestion: Ed(ToggleBlockComment); return;
                    case Key.Left: Ed(() => Move(To.LineStart, true)); return; case Key.Right: Ed(() => Move(To.LineEnd, true)); return; case Key.Up: Ed(() => Move(To.Top, true)); return; case Key.Down: Ed(() => Move(To.Bottom, true)); return;
                }
                return;
            case KeyModifiers.Meta | KeyModifiers.Alt:
                switch (k)
                {
                    case Key.N: Do("note", NewNote); return; case Key.P: Do("print", () => Go(Print())); return; case Key.D2: Run(() => { if (_otherTab is null) SplitTab(); }); return; case Key.D1: Run(CloseBeside); return; case Key.S: Do("saveall", () => Go(SaveAll())); return; case Key.F: Do("replace", () => _find.Open(true)); return; case Key.T: Do("template", () => Go(NewFromTemplate())); return; case Key.L: Do("lock", () => Go(LockActive())); return; case Key.Z: Do("wrap", ToggleWrap); return; case Key.OemQuestion: Ed(ToggleBlockComment); return; case Key.OemOpenBrackets: Ed(() => _folds.Fold(true, _ed.CaretOffset)); return; case Key.OemCloseBrackets: Ed(() => _folds.Fold(false, _ed.CaretOffset)); return; case Key.Left: Run(() => NextTab(-1)); return; case Key.Right: Run(() => NextTab(1)); return; case Key.Up: Ed(() => _multi.AddVertical(-1)); return; case Key.Down: Ed(() => _multi.AddVertical(1)); return;
                }
                return;
            case KeyModifiers.Meta | KeyModifiers.Control:
                switch (k) { case Key.S: Do("side", ToggleSideBar); return; case Key.G: Ed(() => _multi.SelectAll()); return; case Key.H: Do("history", () => Go(ShowHistory())); return; case Key.F: Do("full", ToggleFullScreen); return; case Key.Up: Ed(() => MoveLines(-1)); return; case Key.Down: Ed(() => MoveLines(1)); return; } return;
            case KeyModifiers.Meta | KeyModifiers.Control | KeyModifiers.Shift: if (k == Key.F) Do("quiet", () => SetDistractionFree(!_distraction)); return;
            case KeyModifiers.Control | KeyModifiers.Shift: switch (k) { case Key.Tab: Run(() => NextTab(-1)); return; case Key.Up: Ed(() => _multi.AddVertical(-1)); return; case Key.Down: Ed(() => _multi.AddVertical(1)); return; case Key.K: Ed(DeleteLines); return; case Key.A: Ed(() => Move(To.ParagraphStart, true)); return; case Key.E: Ed(() => Move(To.ParagraphEnd, true)); return; } return;
            case KeyModifiers.Control: // the keys macOS has had since NeXT
                switch (k) { case Key.Tab: Run(() => NextTab(1)); return; case Key.G: Do("line", GotoLine); return; case Key.M: Ed(JumpToBracket); return; case Key.A: Ed(() => Move(To.ParagraphStart, false)); return; case Key.E: Ed(() => Move(To.ParagraphEnd, false)); return; case Key.B: Ed(() => Move(To.Left, false)); return; case Key.F: Ed(() => Move(To.Right, false)); return; case Key.P: Ed(() => Move(To.Up, false)); return; case Key.N: Ed(() => Move(To.Down, false)); return; case Key.H: Ed(() => DeleteTo(To.Left)); return; case Key.D: Ed(() => DeleteTo(To.Right)); return; case Key.K: Ed(() => DeleteTo(To.ParagraphEnd)); return; case Key.T: Ed(Swap); return; case Key.O: Ed(() => { int c = _ed.CaretOffset; Doc.Insert(c, "\n"); _ed.CaretOffset = c; }); return; case Key.L: Ed(() => _ed.ScrollToY(Math.Max(0, _area.TextView.GetVisualTopByDocumentLine(_area.Caret.Line) - _ed.ViewportHeight / 2))); return; } return;
        }
        if (cmd || ctrl) return;
        switch (k)
        {
            case Key.Left: Ed(() => Move(alt ? To.WordLeft : To.Left, shift)); return; case Key.Right: Ed(() => Move(alt ? To.WordRight : To.Right, shift)); return; case Key.Up: Ed(() => Move(alt ? To.ParagraphStart : To.Up, shift, alt)); return; case Key.Down: Ed(() => Move(alt ? To.ParagraphEnd : To.Down, shift, alt)); return;
            case Key.Home: Ed(() => Move(To.LineStart, shift)); return; case Key.End: Ed(() => Move(To.LineEnd, shift)); return; case Key.Back: Ed(() => { if (alt) DeleteTo(To.WordLeft); else if (_multi.Active || !DeletePair()) DeleteTo(To.Left); }); return; case Key.Delete: Ed(() => DeleteTo(alt ? To.WordRight : To.Right)); return;
            case Key.Enter when !alt: if (ed && _multi.Active) Run(_multi.NewLine); else if (ed && (SplitBrackets() || ContinueList())) e.Handled = true; return; case Key.Tab when ed && !alt: Run(() => Tab(shift)); return; case Key.F9: Ed(SortLines); return; case Key.F3: Run(() => _find.Find(!shift)); return; case Key.Escape: if (_multi.Active) Run(_multi.Clear); else if (_find.IsOpen) Run(_find.Close); else if (ed && !_area.Selection.IsEmpty) Run(_area.ClearSelection); return;
        }
    }

    /// <summary>Moves the cursor (all of them). Up and down go by the lines on screen when there's one cursor.</summary>
    void Move(To to, bool select, bool paragraph = false)
    {
        if (paragraph) { int at = _ed.CaretOffset, t = _multi.Target(at, to); if (t == at) at = to == To.ParagraphStart ? Math.Max(0, at - 1) : Math.Min(Doc.TextLength, at + 1); if (t == at || t == _ed.CaretOffset) { Put(_multi.Target(at, to), select); return; } Put(t, select); return; }
        if (_multi.Active) { _multi.Move(to, select); return; }
        var c = to switch { To.Up => select ? EditingCommands.SelectUpByLine : EditingCommands.MoveUpByLine, To.Down => select ? EditingCommands.SelectDownByLine : EditingCommands.MoveDownByLine, To.LineStart => select ? EditingCommands.SelectToLineStart : EditingCommands.MoveToLineStart, To.LineEnd => select ? EditingCommands.SelectToLineEnd : EditingCommands.MoveToLineEnd, _ => null };
        if (c is not null) { if (!select && !_area.Selection.IsEmpty && to is To.Up or To.Down) { var g = _area.Selection.SurroundingSegment; int edge = to == To.Up ? g.Offset : g.EndOffset; _area.ClearSelection(); _ed.CaretOffset = edge; } int was = _ed.CaretOffset; c.Execute(null, _area); if (_ed.CaretOffset == was && to is To.Up or To.Down) Put(to == To.Up ? 0 : Doc.TextLength, select); return; } // on the first line ↑ goes to its start, as everywhere on a Mac
        if (!select && !_area.Selection.IsEmpty && to is To.Left or To.Right) { var g = _area.Selection.SurroundingSegment; Put(to == To.Left ? g.Offset : g.EndOffset, false); return; } Put(_multi.Target(_ed.CaretOffset, to), select);
    }
    /// <summary>The cursor there; with ⇧ the selection grows from where it began.</summary>
    void Put(int at, bool select)
    {
        int now = _ed.CaretOffset, from = now; if (select && !_area.Selection.IsEmpty) { var g = _area.Selection.SurroundingSegment; from = now == g.Offset ? g.EndOffset : g.Offset; } _area.Caret.Offset = at; _area.Caret.DesiredXPos = double.NaN; _area.Selection = Selection.Create(_area, select ? from : at, at); _area.Caret.BringCaretToView();
    }
    void DeleteTo(To to)
    {
        if (_ed.IsReadOnly) return; if (_multi.Active) { _multi.Delete(to); return; } if (!_area.Selection.IsEmpty) { _area.Selection.ReplaceSelectionWithText(""); return; }
        int c = _ed.CaretOffset; if (to is To.Left or To.Right && _look.Whole(Doc, c, to == To.Left) is { } whole) { Doc.Remove(whole.From, whole.To - whole.From); _ed.CaretOffset = whole.From; return; } int t = _multi.Target(c, to); if (t == c && to is To.ParagraphEnd) t = _multi.Target(c, To.Right); if (t == c && to is To.ParagraphStart) t = _multi.Target(c, To.Left); if (t == c) return;
        // In the indentation, Backspace goes back one level.
        if (to == To.Left && S.UseSpaces && Doc.GetCharAt(c - 1) == ' ') { var l = Doc.GetLineByOffset(c); int col = c - l.Offset; if (col > 1 && col <= 400 && Doc.GetText(l.Offset, col).All(x => x == ' ')) t = c - ((col - 1) % S.TabSize + 1); } Doc.Remove(Math.Min(c, t), Math.Abs(c - t)); _area.Caret.BringCaretToView();
    }
    void Swap() { int c = _ed.CaretOffset; var l = Doc.GetLineByOffset(c); if (c == l.EndOffset) c = MultiCaret.Previous(Doc, c); if (c <= l.Offset) return; int a = MultiCaret.Previous(Doc, c), b = MultiCaret.Next(Doc, c); if (b > l.EndOffset || b == c) return; Doc.Replace(a, b - a, Doc.GetText(c, b - c) + Doc.GetText(a, c - a)); _ed.CaretOffset = b; }
    void Tab(bool back) { if (_ed.IsReadOnly) return; if (_multi.Active) { if (!back) _multi.Tab(); return; } if (IndentItem(back)) return; if (back) { Indent(-1); return; } if (_area.Selection.IsMultiline) { Indent(1); return; } int col = _ed.CaretOffset - Doc.GetLineByOffset(_ed.CaretOffset).Offset; var s = _area.Selection; if (!s.IsEmpty) col = s.SurroundingSegment.Offset - Doc.GetLineByOffset(s.SurroundingSegment.Offset).Offset; _area.PerformTextInput(S.UseSpaces ? new string(' ', S.TabSize - col % S.TabSize) : "\t"); }
    void SelectAll() { _multi.Clear(); _ed.SelectAll(); }

    // ───────── the clipboard ─────────

    /// <summary>Copies (or cuts) the selection; with none, the whole line, like Sublime.</summary>
    void CopyOrCut(bool cut)
    {
        if (cut && _ed.IsReadOnly) cut = false; if (_multi.Active) { _multi.Copy(cut); return; } if (!_area.Selection.IsEmpty) { Copy(_area.Selection.GetText()); if (cut) _area.Selection.ReplaceSelectionWithText(""); return; }
        var l = Doc.GetLineByOffset(_ed.CaretOffset); Copy(Doc.GetText(l) + "\n"); if (cut) Doc.Remove(l.Offset, l.TotalLength);
    }
    async Task Paste()
    {
        if (_ed.IsReadOnly || Clipboard is not { } c) return; string? t; try { if (!_multi.Active && await PasteFiles()) return; t = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(c); } catch (Exception e) when (e is InvalidOperationException or TimeoutException) { return; } if (string.IsNullOrEmpty(t)) { await PastePicture(); return; }
        if (_multi.Active) _multi.Paste(t); else { var d = Doc; var text = t.Replace("\r\n", "\n").Replace('\r', '\n'); if (_area.Selection is RectangleSelection) { _area.PerformTextInput(text); return; } int s = _ed.CaretOffset, n = 0; if (!_area.Selection.IsEmpty) { var g = _area.Selection.SurroundingSegment; s = g.Offset; n = g.Length; _area.ClearSelection(); } d.Replace(s, n, text); _ed.CaretOffset = s + text.Length; _area.Caret.BringCaretToView(); }
    }

    // ───────── the menu bar ─────────

    internal static void FillMenuBar(NativeMenu bar)
    {
        // Every window has the same menu; it acts on the one in front.
        NativeMenu Top(string name) { var m = new NativeMenu(); bar.Items.Add(new NativeMenuItem(name) { Menu = m }); return m; } void Line(NativeMenu m) => m.Items.Add(new NativeMenuItemSeparator());
        void Add(NativeMenu m, string text, Action<NotesWindow> act, Key key = Key.None, KeyModifiers mod = KeyModifiers.Meta, string? once = null) { var i = new NativeMenuItem(text); if (key != Key.None) i.Gesture = new KeyGesture(key, mod); i.Click += (_, _) => { if (NotesApp.LastActive is not { } w || w.Busy) return; if (once is null) act(w); else w.Once(once, () => act(w), bar: true); }; m.Items.Add(i); }
        var sh = KeyModifiers.Meta | KeyModifiers.Shift; var al = KeyModifiers.Meta | KeyModifiers.Alt; var ct = KeyModifiers.Meta | KeyModifiers.Control; var f = Top("File");
        Add(f, "New Tab", w => w.NewTab(), Key.N, once: "new"); Add(f, "New Note", w => w.NewNote(), Key.N, al, "note"); Add(f, "Bring In Notes…", w => w.Go(w.ImportNotes())); Add(f, "New Note from Template…", w => w.Go(w.NewFromTemplate()), Key.T, al, "template"); Add(f, "New Window", _ => NotesApp.NewWindow(), Key.N, sh, "window"); Line(f); Add(f, "Open…", w => w.Go(w.OpenFileDialog()), Key.O, once: "open"); Add(f, "Open Folder…", w => w.Go(w.OpenFolderDialog()), Key.O, sh, "folder"); Add(f, "Reopen Closed Tab", w => w.ReopenClosed(), Key.T, sh, "reopen"); Line(f);
        Add(f, "Save", w => { if (w._active is { } t) w.Go(w.Save(t)); }, Key.S, once: "save"); Add(f, "Save As…", w => { if (w._active is { } t) w.Go(w.Save(t, saveAs: true)); }, Key.S, sh, "saveas"); Add(f, "Save All", w => w.Go(w.SaveAll()), Key.S, al, "saveall"); Add(f, "Version History…", w => w.Go(w.ShowHistory()), Key.H, ct, "history"); Add(f, "Export…", w => w.Go(w.ExportMenu())); Add(f, "Share…", w => w.Go(w.Share(null))); Add(f, "Print…", w => w.Go(w.Print()), Key.P, al, "print"); Line(f); Add(f, "Lock Note", w => w.Go(w.LockActive()), Key.L, al, "lock"); Add(f, "Close All Locked Notes", w => w.Go(w.LockNow())); Line(f); Add(f, "Close Tab", w => { if (!w.CloseTab()) w.Close(); }); Add(f, "Close Window", w => w.Close(), Key.W, sh, "closewindow");
        // (⌘Z, ⌘X, ⌘C, ⌘V and ⌘A stay with the keyboard: as menu shortcuts they'd be taken away from the find field and from sheets.)
        var e = Top("Edit"); Add(e, "Undo", w => w.Undo(false)); Add(e, "Redo", w => w.Undo(true)); Line(e); Add(e, "Cut", w => w.CopyOrCut(true)); Add(e, "Copy", w => w.CopyOrCut(false)); Add(e, "Paste", w => w.Go(w.Paste())); Add(e, "Select All", w => w.SelectAll()); Line(e); Add(e, "Toggle Comment", w => w.ToggleComment()); Add(e, "Duplicate Line", w => w.DuplicateLines()); Add(e, "Move Line Up", w => w.MoveLines(-1)); Add(e, "Move Line Down", w => w.MoveLines(1)); Add(e, "Join Lines", w => w.JoinLines()); Add(e, "Sort Lines", w => w.SortLines());
        var s = Top("Find"); Add(s, "Find…", w => w._find.Open(false), Key.F, once: "find"); Add(s, "Replace…", w => w._find.Open(true), Key.F, al, "replace"); Add(s, "Find Next", w => w._find.Find(true), Key.G, once: "next"); Add(s, "Find Previous", w => w._find.Find(false), Key.G, sh, "previous"); Add(s, "Use Selection for Find", w => w._find.UseSelection(), Key.E, once: "use"); Line(s); Add(s, "Add Next Occurrence", w => w._multi.SelectNext()); Add(s, "Select All Occurrences", w => w._multi.SelectAll()); Add(s, "Split Selection into Lines", w => w._multi.SplitIntoLines());
        Line(s); Add(s, "Search in All Notes…", w => w.SearchEverywhere(), Key.F, sh, "search"); var m = Top("Format"); void M(string text, NoteLists.Mark mark, Key key = Key.None, KeyModifiers mod = KeyModifiers.Meta, string? once = null) => Add(m, text, w => { if (w.Prose) w.Mark(mark); }, key, mod, once); M("Title", NoteLists.Mark.H1); M("Heading", NoteLists.Mark.H2); M("Subheading", NoteLists.Mark.H3); M("Plain Text", NoteLists.Mark.None); Line(m); Add(m, "Bold", w => { if (w.Prose) w.Around("**"); }, Key.B, once: "bold"); Add(m, "Italic", w => { if (w.Prose) w.Around("*"); }, Key.I, once: "italic"); Add(m, "Struck Through", w => { if (w.Prose) w.Around("~~"); }); Line(m); M("Checklist", NoteLists.Mark.Check, Key.C, sh, "check"); M("List", NoteLists.Mark.Bullet); M("Numbered List", NoteLists.Mark.Number); M("Quote", NoteLists.Mark.Quote); Line(m); Add(m, "Link…", w => w.Go(w.AddLink())); Add(m, "Picture or File…", w => w.Go(w.AddFile())); Add(m, "Table", w => w.AddTable());
        var g = Top("Go"); Add(g, "Goto Anything…", w => w.GotoAnything(), Key.P, once: "goto"); Add(g, "Command Palette…", w => w.CommandPalette(), Key.P, sh, "palette"); Add(g, "Line…", w => w.GotoLine(), Key.G, KeyModifiers.Control, "line"); Add(g, "Outline…", w => w.Outline(), Key.R, once: "outline"); Add(g, "Matching Bracket", w => w.JumpToBracket()); Line(g); Add(g, "Next Tab", w => w.NextTab(1)); Add(g, "Previous Tab", w => w.NextTab(-1));
        var v = Top("View"); Add(v, "Side Bar", w => w.ToggleSideBar(), Key.S, ct, "side"); Add(v, "Markdown Preview", w => w.TogglePreview(), Key.M, sh, "preview"); Add(v, "Minimap", _ => { S.Minimap = !S.Minimap; SettingsChanged(); }); Add(v, "Word Wrap", w => w.ToggleWrap(), Key.Z, al, "wrap"); Add(v, "Two Side by Side", w => w.SplitTab()); Add(v, "Buttons Above Notes", _ => { S.FormatBar = !S.FormatBar; SettingsChanged(); }); Line(v); Add(v, "Fold All", w => w._folds.All(true)); Add(v, "Unfold All", w => w._folds.All(false)); Line(v); Add(v, "Bigger", w => w.Zoom(1), Key.OemPlus, once: "bigger"); Add(v, "Smaller", w => w.Zoom(-1), Key.OemMinus, once: "smaller"); Add(v, "Actual Size", w => w.Zoom(0), Key.D0, once: "size"); Line(v); Add(v, "Distraction Free", w => w.SetDistractionFree(!w._distraction), Key.F, ct | KeyModifiers.Shift, "quiet"); Add(v, "Full Screen", w => w.ToggleFullScreen(), Key.F, ct, "full");
    }
}
