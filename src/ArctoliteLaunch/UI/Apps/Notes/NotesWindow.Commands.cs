using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using ICSharpCode.AvalonEdit.Document;

namespace Arctolite.UI.Apps.Notes;

/// <summary>Arctolite Notes' commands: the keyboard shortcuts, the Command Palette, the More menu and the line editing commands.</summary>
public sealed partial class NotesWindow
{
    List<NotesCommand> Commands()
    {
        if (_commands is not null) return _commands;
        var c = new List<NotesCommand>
        {
            new("File: New Tab", "Ctrl+N", Glyph.Add, () => NewTab()),
            new("File: New Note", "Ctrl+Alt+N", "", NewNote),
            new("File: New Window", "Ctrl+Shift+N", Glyph.NewWindow, () => NotesApp.NewWindow(empty: true)),
            new("File: Open File…", "Ctrl+O", Glyph.Open, OpenFileDialog),
            new("File: Open Folder…", "Ctrl+Shift+O", Glyph.FolderOpen, OpenFolderDialog),
            new("File: Close Folder", null, Glyph.Close, () => SetFolder(null)),
            new("File: Save", "Ctrl+S", "", () => { if (_active is not null) _ = Save(_active); }),
            new("File: Save As…", "Ctrl+Shift+S", "", () => { if (_active is not null) _ = Save(_active, saveAs: true); }),
            new("File: Save All", "Ctrl+Alt+S", "", () => _ = SaveAll()),
            new("File: Close Tab", "Ctrl+W", Glyph.Close, () => { if (_active is not null) _ = CloseTab(_active); }),
            new("File: Close All Tabs", "Ctrl+K, Ctrl+W", Glyph.Close, () => _ = CloseMany(_tabs.ToList())),
            new("File: Reopen Closed Tab", "Ctrl+Shift+T", Glyph.History, ReopenClosed),
            new("File: Revert to Saved", null, Glyph.Undo, () => { if (_active?.Path is not null) Reload(_active); }),
            new("File: Show in File Explorer", null, Glyph.FolderOpen, () => { if (_active?.Path is { } p) Reveal(p); }),
            new("File: Copy File Path", null, Glyph.Copy, () => { if (_active?.Path is { } p) try { Clipboard.SetText(p); } catch { } }),
            new("Goto: Anything", "Ctrl+P", Glyph.Search, GotoAnything),
            new("Goto: Line", "Ctrl+G", "", GotoLine),
            new("Goto: Matching Bracket", "Ctrl+M", "", JumpToBracket),
            new("Goto: Next Tab", "Ctrl+Tab", Glyph.ChevronRight, () => NextTab(1)),
            new("Goto: Previous Tab", "Ctrl+Shift+Tab", Glyph.ChevronLeft, () => NextTab(-1)),
            new("Find: Find…", "Ctrl+F", Glyph.Search, () => _find.Open(false)),
            new("Find: Replace…", "Ctrl+H", Glyph.Search, () => _find.Open(true)),
            new("Find: Next", "F3", "", () => _find.Find(true)),
            new("Find: Previous", "Shift+F3", "", () => _find.Find(false)),
            new("Selection: Add Next Occurrence", "Ctrl+D", "", () => _multi.SelectNext()),
            new("Selection: Select All Occurrences", "Alt+F3", "", () => _multi.SelectAll()),
            new("Selection: Split into Lines", "Ctrl+Shift+L", "", _multi.SplitIntoLines),
            new("Selection: Add Caret Above", "Ctrl+Alt+Up", "", () => _multi.AddCaretVertical(-1)),
            new("Selection: Add Caret Below", "Ctrl+Alt+Down", "", () => _multi.AddCaretVertical(1)),
            new("Selection: Single Selection", "Esc", Glyph.Check, _multi.Clear),
            new("Selection: Expand to Line", "Ctrl+L", "", SelectLine),
            new("Selection: Select All", "Ctrl+A", "", () => _ed.SelectAll()),
            new("Edit: Undo", "Ctrl+Z", Glyph.Undo, () => _ed.Undo()),
            new("Edit: Redo", "Ctrl+Y", Glyph.Redo, () => _ed.Redo()),
            new("Edit: Toggle Comment", "Ctrl+/", "", ToggleComment),
            new("Edit: Toggle Block Comment", "Ctrl+Shift+/", "", ToggleBlockComment),
            new("Edit: Duplicate Line", "Ctrl+Shift+D", Glyph.Copy, DuplicateLines),
            new("Edit: Delete Line", "Ctrl+Shift+K", Glyph.Delete, DeleteLines),
            new("Edit: Move Line Up", "Alt+Up", "", () => MoveLines(-1)),
            new("Edit: Move Line Down", "Alt+Down", "", () => MoveLines(1)),
            new("Edit: Join Lines", "Ctrl+J", "", JoinLines),
            new("Edit: Insert Line After", "Ctrl+Enter", Glyph.Add, () => InsertLine(after: true)),
            new("Edit: Insert Line Before", "Ctrl+Shift+Enter", Glyph.Add, () => InsertLine(after: false)),
            new("Edit: Indent", "Ctrl+]", Glyph.ChevronRight, () => Indent(1)),
            new("Edit: Unindent", "Ctrl+[", Glyph.ChevronLeft, () => Indent(-1)),
            new("Edit: Sort Lines", "F9", Glyph.Sort, SortLines),
            new("Edit: Upper Case", "Ctrl+K, Ctrl+U", "", () => ChangeCase(upper: true)),
            new("Edit: Lower Case", "Ctrl+K, Ctrl+L", "", () => ChangeCase(upper: false)),
            new("Edit: Trim Trailing White Space", null, "", TrimTrailing),
            new("Edit: Convert Indentation to Spaces", null, Glyph.Refresh, () => ConvertIndentation(true)),
            new("Edit: Convert Indentation to Tabs", null, Glyph.Refresh, () => ConvertIndentation(false)),
            new("View: Toggle Side Bar", "Ctrl+K, Ctrl+B", "", ToggleSideBar),
            new("View: Toggle Minimap", null, "", () => { S.Minimap = !S.Minimap; SettingsChanged(); }),
            new("View: Toggle Word Wrap", "Alt+Z", "", () => { S.WordWrap = !S.WordWrap; SettingsChanged(); }),
            new("View: Toggle Spell Check", null, Glyph.Edit, () => { S.SpellCheck = !S.SpellCheck; SettingsChanged(); Toast(S.SpellCheck ? "Spell check on" : "Spell check off"); }),
            new("View: Toggle Line Numbers", null, "", () => { S.LineNumbers = !S.LineNumbers; SettingsChanged(); }),
            new("View: Toggle Indent Guides", null, "", () => { S.IndentGuides = !S.IndentGuides; SettingsChanged(); }),
            new("View: Toggle White Space", null, "", () => { S.ShowWhitespace = !S.ShowWhitespace; SettingsChanged(); }),
            new("View: Toggle Current Line Highlight", null, "", () => { S.HighlightLine = !S.HighlightLine; SettingsChanged(); }),
            new("View: Distraction Free Mode", "Shift+F11", "", () => SetDistractionFree(!_distraction)),
            new("View: Full Screen", "F11", "", ToggleFullScreen),
            new("View: Zoom In", "Ctrl+=", "", () => Zoom(1)),
            new("View: Zoom Out", "Ctrl+-", "", () => Zoom(-1)),
            new("View: Reset Zoom", "Ctrl+0", "", () => Zoom(0)),
            new("Look: Match Windows", null, Glyph.Brightness, () => { S.Look = AppLook.Auto; SettingsChanged(); }),
            new("Look: Light", null, Glyph.Brightness, () => { S.Look = AppLook.Light; SettingsChanged(); }),
            new("Look: Dark", null, Glyph.Brightness, () => { S.Look = AppLook.Dark; SettingsChanged(); }),
            new("Look: OLED black", null, Glyph.Brightness, () => { S.Look = AppLook.Oled; SettingsChanged(); }),
            new("Preferences: Settings…", "Ctrl+,", Glyph.Settings, () => _ = ShowSettings()),
            new("Preferences: Toggle Save Automatically", null, "", () => { S.AutoSave = !S.AutoSave; SettingsChanged(); Toast(S.AutoSave ? "Files save automatically" : "Automatic saving is off"); }),
            new("Preferences: Toggle Auto-Close Brackets", null, "", () => { S.AutoClose = !S.AutoClose; SettingsChanged(); }),
            new("Set Syntax…", null, Glyph.Code, PickLanguage),
            new("Note: New from Template…", "Ctrl+Alt+T", Glyph.Document, () => _ = NewFromTemplate()),
            new("Note: Save as Template…", null, Glyph.Add, () => _ = SaveAsTemplate()),
            new("Note: Version History…", "Ctrl+Alt+H", Glyph.History, () => _ = ShowHistory()),
            new("Note: Export as PDF…", null, Glyph.Document, () => _ = Export("pdf")),
            new("Note: Export as Word Document…", null, Glyph.Document, () => _ = Export("docx")),
            new("Note: Export as Markdown…", null, Glyph.Document, () => _ = Export("md")),
            new("Note: Lock", "Ctrl+Alt+L", Glyph.Lock, () => _ = LockActive()),
            new("Note: Remove Lock", null, Glyph.Lock, () => _ = RemoveLock()),
            new("Note: Lock All Locked Notes Now", null, Glyph.Lock, () => _ = LockNow()),
            new("Note: Change Locked-Notes PIN…", null, Glyph.Lock, () => _ = ChangePin()),
            new("Arctolite AI: Ask about Selection", null, Glyph.Smart, () => AskAI(AINoteAction.Ask)),
            new("Arctolite AI: Improve Writing", null, Glyph.Smart, () => AskAI(AINoteAction.Improve)),
            new("Arctolite AI: Translate", null, Glyph.Smart, () => AskAI(AINoteAction.Translate)),
        };
        foreach (var l in NotesSyntax.Languages) { var lang = l; c.Add(new("Set Syntax: " + l.Name, null, Glyph.Code, () => SetLanguage(lang))); }
        foreach (var e in new[] { LineEnding.CrLf, LineEnding.Lf })
        {
            var eol = e;
            c.Add(new("Line Endings: " + (e == LineEnding.Lf ? "Unix (LF)" : "Windows (CRLF)"), null, "", () => { if (_active is null) return; _active.Eol = eol; _active.MarkDirty(); UpdateStatus(); }));
        }
        return _commands = c;
    }

    enum AINoteAction { Ask, Improve, Translate }

    /// <summary>The selection (or, with nothing selected, the whole note) to Arctolite AI with what to do with it.</summary>
    void AskAI(AINoteAction what)
    {
        if (!Arctolite.UI.Apps.AI.Suite.SuiteLink.Available) return;
        var text = _ed.TextArea.Selection.IsEmpty ? _ed.Text : _ed.SelectedText;
        if (text.Trim().Length == 0) { Toast("There's no text to send."); return; }
        if (text.Length > 30_000) text = text[..30_000];
        var lang = System.Globalization.CultureInfo.CurrentUICulture.Parent.EnglishName is { Length: > 0 } l && l != "Invariant Language" ? l : "English";
        var instruction = what switch
        {
            AINoteAction.Improve => "Improve the writing of this text: clearer and more natural, same meaning and language. Reply with only the improved text.",
            AINoteAction.Translate => lang == "English" ? "Translate this text into English (if it's already English, say which language you'd suggest)." : $"Translate this text into {lang}; if it's already in {lang}, into English. Reply with only the translation.",
            _ => "What should I know about this? Explain it briefly.",
        };
        Arctolite.UI.Apps.AI.Suite.SuiteLink.AskAboutText(text, instruction);
    }

    /// <summary>Right-click on selected text: Arctolite AI's actions (with no selection nothing changes).</summary>
    IReadOnlyList<MenuItemSpec> SelectionMenu() => new MenuItemSpec[]
    {
        new(Glyph.Copy, "Copy", () => _ed.Copy(), Hint: "Ctrl+C"),
        new("-", "-", null),
        new(Glyph.Smart, "Ask Arctolite AI", () => AskAI(AINoteAction.Ask)),
        new(Glyph.Smart, "Improve writing", () => AskAI(AINoteAction.Improve)),
        new(Glyph.Smart, "Translate", () => AskAI(AINoteAction.Translate)),
    };

    /// <summary>Suggestions for the misspelt word at <paramref name="start"/>, Add to dictionary and Ignore.</summary>
    void ShowSpellingMenu(int start, int length)
    {
        if (start < 0 || start + length > Doc.TextLength) return;
        var word = Doc.GetText(start, length);
        var items = new List<MenuItemSpec>();
        var suggestions = WindowsSpelling.Suggest(word);
        foreach (var sug in suggestions)
        {
            var with = sug;
            items.Add(new MenuItemSpec("", with, () =>
            {
                // Only if the word is still there (the text may have changed while the menu was open).
                if (start + length > Doc.TextLength || Doc.GetText(start, length) != word) return;
                Doc.Replace(start, length, with);
                _ed.CaretOffset = start + with.Length;
            }));
        }
        if (suggestions.Count == 0) items.Add(new MenuItemSpec("", "No suggestions", null, Enabled: false));
        items.Add(new MenuItemSpec("-", "-", null));
        items.Add(new MenuItemSpec(Glyph.Add, "Add to dictionary", () => { WindowsSpelling.Learn(word); RedrawSpellingEverywhere(); }));
        items.Add(new MenuItemSpec("", "Ignore", () => { WindowsSpelling.Ignore(word); RedrawSpellingEverywhere(); }));
        ShowMenu(items, null, "“" + word + "”");
    }

    void RedrawSpelling()
    {
        _spell.Clear();
        _ed.TextArea.TextView.InvalidateLayer(_spell.Layer);
    }

    static void RedrawSpellingEverywhere() { foreach (var w in NotesApp.Windows.ToList()) w.RedrawSpelling(); }

    IReadOnlyList<MenuItemSpec> MoreMenu() => new MenuItemSpec[]
    {
        new(Glyph.Document, "New note from template…", () => _ = NewFromTemplate(), Hint: "Ctrl+Alt+T"),
        new(Glyph.Add, "New tab", () => NewTab(), Hint: "Ctrl+N"),
        new("", "New note", NewNote, Hint: "Ctrl+Alt+N"),
        new(Glyph.Open, "Open file…", OpenFileDialog, Hint: "Ctrl+O"),
        new(Glyph.FolderOpen, "Open folder…", OpenFolderDialog),
        new("", "Save", () => { if (_active is not null) _ = Save(_active); }, Hint: "Ctrl+S"),
        new("", "Save as…", () => { if (_active is not null) _ = Save(_active, saveAs: true); }, Hint: "Ctrl+Shift+S"),
        new(Glyph.Search, "Find and replace", () => _find.Open(true), Hint: "Ctrl+H"),
        new(Glyph.History, "Version history…", () => _ = ShowHistory(), _active?.Path is not null && _active.IsLocked != true, Hint: "Ctrl+Alt+H"),
        new(Glyph.Upload, "Export (PDF, Word, Markdown)…", () => _ = ExportMenu(), _active is { Document.TextLength: > 0 }),
        _active?.IsLocked == true
            ? new(Glyph.Lock, "Remove lock", () => _ = RemoveLock())
            : new(Glyph.Lock, "Lock note", () => _ = LockActive(), _active?.IsQuickNote == true, Hint: "Ctrl+Alt+L"),
        new(Glyph.Lock, "Lock now (close locked notes)", () => _ = LockNow(), NotesLock.HasKey),
        new("", "Distraction free", () => SetDistractionFree(true), Hint: "Shift+F11"),
        new(Glyph.NewWindow, "New window", () => NotesApp.NewWindow(empty: true), Hint: "Ctrl+Shift+N"),
        new("", "All commands…", CommandPalette, Hint: "Ctrl+Shift+P"),
        new(Glyph.Smart, "Ask Arctolite AI about this note", () => AskAI(AINoteAction.Ask), Arctolite.UI.Apps.AI.Suite.SuiteLink.Available),
        new(Glyph.Settings, "Settings", () => _ = ShowSettings(), Hint: "Ctrl+,"),
    };

    // ───────── keyboard ─────────

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var m = Keyboard.Modifiers;
        bool ctrl = m.HasFlag(ModifierKeys.Control), shift = m.HasFlag(ModifierKeys.Shift), alt = m.HasFlag(ModifierKeys.Alt);
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;

        // The window frame toggles full screen for F11; Shift+F11 is distraction free, and Esc or leaving full screen
        // leaves distraction free.
        if (key == Key.F11 && shift && !Sheets.IsOpen) { e.Handled = true; SetDistractionFree(!_distraction); return; }
        if (_distraction && (!IsFullScreen || (key == Key.Escape && !Sheets.IsOpen && !Menu.IsOpen))) { SetDistractionFree(false); e.Handled = true; return; }
        if (e.Handled || Sheets.IsOpen || Menu.IsOpen || _quick.IsOpen) return;
        bool inEditor = _ed.TextArea.IsKeyboardFocusWithin;

        void Run(Action a) { e.Handled = true; a(); }

        // Ctrl+K chords.
        if ((DateTime.UtcNow - _chordK).TotalSeconds < 1.5 && ctrl)
        {
            _chordK = default;
            switch (key)
            {
                case Key.B: Run(ToggleSideBar); return;
                case Key.U: Run(() => ChangeCase(true)); return;
                case Key.L: Run(() => ChangeCase(false)); return;
                case Key.W: Run(() => _ = CloseMany(_tabs.ToList())); return;
            }
        }
        if (ctrl && !shift && !alt && key == Key.K) { _chordK = DateTime.UtcNow; e.Handled = true; return; }

        if (ctrl && shift && !alt)
        {
            switch (key)
            {
                case Key.P: Run(CommandPalette); return;
                case Key.N: Run(() => NotesApp.NewWindow(empty: true)); return;
                case Key.O: Run(OpenFolderDialog); return;
                case Key.S: Run(() => { if (_active is not null) _ = Save(_active, saveAs: true); }); return;
                case Key.T: Run(ReopenClosed); return;
                case Key.Tab: Run(() => NextTab(-1)); return;
                case Key.D: if (inEditor) Run(DuplicateLines); return;
                case Key.K: if (inEditor) Run(DeleteLines); return;
                case Key.L: if (inEditor) Run(_multi.SplitIntoLines); return;
                case Key.Up: if (inEditor) Run(() => MoveLines(-1)); return;
                case Key.Down: if (inEditor) Run(() => MoveLines(1)); return;
                case Key.Enter: if (inEditor) Run(() => InsertLine(false)); return;
                case Key.OemQuestion or Key.Divide: if (inEditor) Run(ToggleBlockComment); return;
                case Key.H: Run(() => _find.Open(true)); return;
                case Key.OemPlus or Key.Add: Run(() => Zoom(1)); return;
            }
        }
        if (ctrl && alt && !shift)
        {
            switch (key)
            {
                case Key.N: Run(NewNote); return;
                case Key.S: Run(() => _ = SaveAll()); return;
                case Key.T: Run(() => _ = NewFromTemplate()); return;
                case Key.H: Run(() => _ = ShowHistory()); return;
                case Key.L: Run(() => _ = LockActive()); return;
                case Key.Up: if (inEditor) Run(() => _multi.AddCaretVertical(-1)); return;
                case Key.Down: if (inEditor) Run(() => _multi.AddCaretVertical(1)); return;
            }
        }
        if (ctrl && !shift && !alt)
        {
            switch (key)
            {
                case Key.N: Run(() => NewTab()); return;
                case Key.O: Run(OpenFileDialog); return;
                case Key.S: Run(() => { if (_active is not null) _ = Save(_active); }); return;
                case Key.W or Key.F4: Run(() => { if (_active is not null) _ = CloseTab(_active); }); return;
                case Key.Tab or Key.PageDown: Run(() => NextTab(1)); return;
                case Key.PageUp: Run(() => NextTab(-1)); return;
                case Key.P: Run(GotoAnything); return;
                case Key.G: Run(GotoLine); return;
                case Key.F: Run(() => _find.Open(false)); return;
                case Key.H: Run(() => _find.Open(true)); return;
                case Key.OemPlus or Key.Add: Run(() => Zoom(1)); return;
                case Key.OemMinus or Key.Subtract: Run(() => Zoom(-1)); return;
                case Key.D0 or Key.NumPad0: Run(() => Zoom(0)); return;
                case Key.OemComma: Run(() => _ = ShowSettings()); return;
            }
            if (inEditor)
                switch (key)
                {
                    case Key.D: Run(() => _multi.SelectNext()); return;
                    case Key.L: Run(SelectLine); return;
                    case Key.J: Run(JoinLines); return;
                    case Key.M: Run(JumpToBracket); return;
                    case Key.Enter: Run(() => InsertLine(true)); return;
                    case Key.OemQuestion or Key.Divide: Run(ToggleComment); return;
                    case Key.OemCloseBrackets: Run(() => Indent(1)); return;
                    case Key.OemOpenBrackets: Run(() => Indent(-1)); return;
                }
        }
        if (alt && !ctrl && !shift)
        {
            if (key >= Key.D1 && key <= Key.D9)
            {
                int i = key - Key.D1;
                if (i == 8) i = _tabs.Count - 1;
                if (i < _tabs.Count) Run(() => Activate(_tabs[i]));
                return;
            }
            switch (key)
            {
                case Key.Z: Run(() => { S.WordWrap = !S.WordWrap; SettingsChanged(); }); return;
                case Key.Up: if (inEditor) Run(() => MoveLines(-1)); return;
                case Key.Down: if (inEditor) Run(() => MoveLines(1)); return;
                case Key.F3: if (inEditor) Run(() => _multi.SelectAll()); return;
            }
        }
        if (m == ModifierKeys.None)
        {
            switch (key)
            {
                case Key.F3: Run(() => _find.Find(true)); return;
                case Key.F9: if (inEditor) Run(SortLines); return;
                case Key.Escape when _find.IsOpen && !_multi.Active: Run(_find.Close); return;
                case Key.Enter when inEditor && !_multi.Active: if (SplitBrackets()) e.Handled = true; return;
                case Key.Back when inEditor && !_multi.Active: if (DeletePair()) e.Handled = true; return;
            }
        }
        if (m == ModifierKeys.Shift && key == Key.F3) { Run(() => _find.Find(false)); return; }
    }

    // ───────── line editing ─────────

    TextDocument Doc => _ed.Document;

    /// <summary>The lines the selection covers (a selection ending at the start of a line doesn't include that line).</summary>
    (DocumentLine first, DocumentLine last) SelectedLines()
    {
        var sel = _ed.TextArea.Selection;
        if (sel.IsEmpty) { var l = Doc.GetLineByOffset(_ed.CaretOffset); return (l, l); }
        var seg = sel.SurroundingSegment;
        var first = Doc.GetLineByOffset(seg.Offset);
        var last = Doc.GetLineByOffset(seg.EndOffset);
        if (last != first && seg.EndOffset == last.Offset) last = last.PreviousLine;
        return (first, last);
    }

    void SelectLines(DocumentLine first, DocumentLine last)
    {
        int end = last.NextLine is { } n ? n.Offset : last.EndOffset;
        _ed.Select(first.Offset, end - first.Offset);
    }

    void SelectLine()
    {
        var (first, last) = SelectedLines();
        var sel = _ed.TextArea.Selection;
        // Again: extend by one more line.
        if (!sel.IsEmpty && sel.SurroundingSegment.Offset == first.Offset && last.NextLine is { } next && sel.SurroundingSegment.EndOffset == next.Offset)
            last = next;
        SelectLines(first, last);
    }

    void DuplicateLines()
    {
        var sel = _ed.TextArea.Selection;
        if (!sel.IsEmpty && !sel.IsMultiline)
        {
            var seg = sel.SurroundingSegment;
            var text = Doc.GetText(seg);
            Doc.Insert(seg.EndOffset, text);
            _ed.Select(seg.EndOffset, text.Length);
            return;
        }
        var (first, last) = SelectedLines();
        var block = Doc.GetText(first.Offset, last.EndOffset - first.Offset);
        var nl = TextUtilities.GetNewLineFromDocument(Doc, first.LineNumber);
        int caretCol = _ed.CaretOffset - Doc.GetLineByOffset(_ed.CaretOffset).Offset;
        Doc.Insert(last.EndOffset, nl + block);
        var moved = Doc.GetLineByNumber(last.LineNumber + 1 + (_ed.TextArea.Caret.Line - first.LineNumber));
        _ed.CaretOffset = moved.Offset + Math.Min(caretCol, moved.Length);
    }

    void DeleteLines()
    {
        var (first, last) = SelectedLines();
        int start = first.Offset, end = last.EndOffset + last.DelimiterLength;
        if (last.NextLine is null && first.PreviousLine is { } prev) start = prev.EndOffset;
        Doc.Remove(start, end - start);
    }

    void MoveLines(int dir)
    {
        var (first, last) = SelectedLines();
        var sel = _ed.TextArea.Selection;
        int selStart = sel.IsEmpty ? _ed.CaretOffset : sel.SurroundingSegment.Offset;
        int selEnd = sel.IsEmpty ? _ed.CaretOffset : sel.SurroundingSegment.EndOffset;
        bool hadSel = !sel.IsEmpty;
        var block = Doc.GetText(first.Offset, last.EndOffset - first.Offset);
        int shift;
        Doc.BeginUpdate();
        try
        {
            if (dir < 0)
            {
                if (first.PreviousLine is not { } prev) return;
                var prevText = Doc.GetText(prev);
                var nl = Doc.GetText(prev.EndOffset, prev.DelimiterLength);
                Doc.Replace(prev.Offset, last.EndOffset - prev.Offset, block + nl + prevText);
                shift = -(prevText.Length + nl.Length);
            }
            else
            {
                if (last.NextLine is not { } next) return;
                var nextText = Doc.GetText(next);
                var nl = Doc.GetText(last.EndOffset, last.DelimiterLength);
                Doc.Replace(first.Offset, next.EndOffset - first.Offset, nextText + nl + block);
                shift = nextText.Length + nl.Length;
            }
        }
        finally { Doc.EndUpdate(); }
        if (hadSel) _ed.Select(selStart + shift, selEnd - selStart);
        else _ed.CaretOffset = Math.Clamp(selStart + shift, 0, Doc.TextLength);
    }

    void ToggleComment()
    {
        if (_active is null) return;
        var lang = _active.Language;
        if (lang.LineComment is null) { ToggleBlockComment(); return; }
        var (first, last) = SelectedLines();
        var lines = new List<string>();
        for (var l = first; l is not null; l = l.NextLine) { lines.Add(Doc.GetText(l)); if (l == last) break; }
        var result = LineTools.ToggleLineComment(lines, lang.LineComment);
        var nl = TextUtilities.GetNewLineFromDocument(Doc, first.LineNumber);
        bool hadSel = !_ed.TextArea.Selection.IsEmpty;
        int caretLine = _ed.TextArea.Caret.Line, caretCol = _ed.TextArea.Caret.Column;
        int oldLen = Doc.GetLineByNumber(caretLine).Length;
        Doc.Replace(first.Offset, last.EndOffset - first.Offset, string.Join(nl, result));
        var f = Doc.GetLineByNumber(first.LineNumber);
        var lastLine = Doc.GetLineByNumber(first.LineNumber + result.Length - 1);
        if (hadSel) SelectLines(f, lastLine);
        else
        {
            var cl = Doc.GetLineByNumber(caretLine);
            _ed.CaretOffset = cl.Offset + Math.Clamp(caretCol - 1 + (cl.Length - oldLen), 0, cl.Length);
        }
    }

    void ToggleBlockComment()
    {
        if (_active is null) return;
        var lang = _active.Language;
        string open = lang.BlockOpen ?? lang.LineComment ?? "#", close = lang.BlockClose ?? "";
        if (lang.BlockOpen is null) { if (lang.LineComment is not null) ToggleComment(); return; }
        var sel = _ed.TextArea.Selection;
        int start, len;
        if (sel.IsEmpty) { var l = Doc.GetLineByOffset(_ed.CaretOffset); start = l.Offset; len = l.Length; }
        else { var seg = sel.SurroundingSegment; start = seg.Offset; len = seg.Length; }
        var result = LineTools.ToggleBlockComment(Doc.GetText(start, len), open, close);
        Doc.Replace(start, len, result);
        _ed.Select(start, result.Length);
    }

    void JoinLines()
    {
        var (first, last) = SelectedLines();
        if (first == last) { if (last.NextLine is null) return; last = last.NextLine; }
        Doc.BeginUpdate();
        try
        {
            for (int n = last.LineNumber; n > first.LineNumber; n--)
            {
                var line = Doc.GetLineByNumber(n);
                var prev = line.PreviousLine!;
                var ws = TextUtilities.GetWhitespaceAfter(Doc, line.Offset);
                int trailStart = prev.EndOffset;
                while (trailStart > prev.Offset && char.IsWhiteSpace(Doc.GetCharAt(trailStart - 1))) trailStart--;
                bool emptyPrev = trailStart == prev.Offset;
                Doc.Replace(trailStart, ws.EndOffset - trailStart, emptyPrev || ws.EndOffset == line.EndOffset ? "" : " ");
            }
        }
        finally { Doc.EndUpdate(); }
    }

    void InsertLine(bool after)
    {
        var line = Doc.GetLineByOffset(_ed.CaretOffset);
        var indent = Doc.GetText(TextUtilities.GetWhitespaceAfter(Doc, line.Offset));
        var nl = TextUtilities.GetNewLineFromDocument(Doc, line.LineNumber);
        _ed.TextArea.ClearSelection();
        if (after)
        {
            Doc.Insert(line.EndOffset, nl + indent);
            _ed.CaretOffset = line.EndOffset + nl.Length + indent.Length;
        }
        else
        {
            Doc.Insert(line.Offset, indent + nl);
            _ed.CaretOffset = line.Offset + indent.Length;
        }
    }

    void Indent(int dir)
    {
        var (first, last) = SelectedLines();
        bool hadSel = !_ed.TextArea.Selection.IsEmpty;
        int caretLine = _ed.TextArea.Caret.Line, caretCol = _ed.TextArea.Caret.Column;
        int delta = 0;
        Doc.BeginUpdate();
        try
        {
            for (var l = first; l is not null; l = l.NextLine)
            {
                if (dir > 0) { if (l.Length > 0 || first == last) { Doc.Insert(l.Offset, IndentUnit); if (l.LineNumber == caretLine) delta = IndentUnit.Length; } }
                else
                {
                    int n = 0;
                    if (l.Length > 0 && Doc.GetCharAt(l.Offset) == '\t') n = 1;
                    else while (n < S.TabSize && n < l.Length && Doc.GetCharAt(l.Offset + n) == ' ') n++;
                    if (n > 0) { Doc.Remove(l.Offset, n); if (l.LineNumber == caretLine) delta = -n; }
                }
                if (l == last) break;
            }
        }
        finally { Doc.EndUpdate(); }
        if (hadSel) SelectLines(Doc.GetLineByNumber(first.LineNumber), Doc.GetLineByNumber(last.LineNumber));
        else { var cl = Doc.GetLineByNumber(caretLine); _ed.CaretOffset = cl.Offset + Math.Clamp(caretCol - 1 + delta, 0, cl.Length); }
    }

    void SortLines()
    {
        var (first, last) = SelectedLines();
        if (first == last) { first = Doc.GetLineByNumber(1); last = Doc.GetLineByNumber(Doc.LineCount); }
        var lines = new List<string>();
        for (var l = first; l is not null; l = l.NextLine) { lines.Add(Doc.GetText(l)); if (l == last) break; }
        lines.Sort(StringComparer.CurrentCultureIgnoreCase);
        var nl = TextUtilities.GetNewLineFromDocument(Doc, first.LineNumber);
        Doc.Replace(first.Offset, last.EndOffset - first.Offset, string.Join(nl, lines));
        SelectLines(Doc.GetLineByNumber(first.LineNumber), Doc.GetLineByNumber(first.LineNumber + lines.Count - 1));
    }

    void ChangeCase(bool upper)
    {
        var sel = _ed.TextArea.Selection;
        int s, len;
        if (sel.IsEmpty)
        {
            int off = _ed.CaretOffset; s = off; int e = off;
            while (s > 0 && char.IsLetterOrDigit(Doc.GetCharAt(s - 1))) s--;
            while (e < Doc.TextLength && char.IsLetterOrDigit(Doc.GetCharAt(e))) e++;
            len = e - s;
        }
        else { s = sel.SurroundingSegment.Offset; len = sel.SurroundingSegment.Length; }
        if (len == 0) return;
        var t = Doc.GetText(s, len);
        Doc.Replace(s, len, upper ? t.ToUpperInvariant() : t.ToLowerInvariant());
        _ed.Select(s, len);
    }

    void TrimTrailing()
    {
        int n = 0;
        Doc.BeginUpdate();
        try
        {
            foreach (var l in Doc.Lines.ToList())
            {
                int end = l.EndOffset, s = end;
                while (s > l.Offset && Doc.GetCharAt(s - 1) is ' ' or '\t') s--;
                if (s < end) { Doc.Remove(s, end - s); n++; }
            }
        }
        finally { Doc.EndUpdate(); }
        Toast(n == 0 ? "No trailing white space" : n == 1 ? "Trimmed 1 line" : $"Trimmed {n:N0} lines");
    }

    void ConvertIndentation(bool toSpaces)
    {
        int size = S.TabSize;
        Doc.BeginUpdate();
        try
        {
            foreach (var l in Doc.Lines.ToList())
            {
                var ws = TextUtilities.GetWhitespaceAfter(Doc, l.Offset);
                if (ws.Length == 0) continue;
                var text = Doc.GetText(ws);
                int cols = LineTools.IndentColumns(text, size);
                var repl = toSpaces ? new string(' ', cols) : new string('\t', cols / size) + new string(' ', cols % size);
                if (repl != text) Doc.Replace(ws.Offset, ws.Length, repl);
            }
        }
        finally { Doc.EndUpdate(); }
        S.UseSpaces = toSpaces;
        SettingsChanged();
    }

    void JumpToBracket()
    {
        const string open = "([{", close = ")]}";
        int caret = _ed.CaretOffset;
        foreach (var at in new[] { caret, caret - 1 })
        {
            if (at < 0 || at >= Doc.TextLength) continue;
            char c = Doc.GetCharAt(at);
            int k = open.IndexOf(c), dir = 1;
            char partner;
            if (k >= 0) partner = close[k];
            else if ((k = close.IndexOf(c)) >= 0) { partner = open[k]; dir = -1; }
            else continue;
            int depth = 0;
            for (int i = at; i >= 0 && i < Doc.TextLength; i += dir)
            {
                char x = Doc.GetCharAt(i);
                if (x == c) depth++;
                else if (x == partner && --depth == 0) { _ed.CaretOffset = dir > 0 ? i : i; _ed.TextArea.Caret.BringCaretToView(); return; }
            }
        }
    }

    /// <summary>Enter between a pair of brackets puts the closing one on its own line, with the caret indented between.</summary>
    bool SplitBrackets()
    {
        int c = _ed.CaretOffset;
        if (c == 0 || c >= Doc.TextLength || !_ed.TextArea.Selection.IsEmpty) return false;
        char a = Doc.GetCharAt(c - 1), b = Doc.GetCharAt(c);
        if (!((a == '{' && b == '}') || (a == '[' && b == ']') || (a == '(' && b == ')'))) return false;
        var line = Doc.GetLineByOffset(c);
        var indent = Doc.GetText(TextUtilities.GetWhitespaceAfter(Doc, line.Offset));
        var nl = TextUtilities.GetNewLineFromDocument(Doc, line.LineNumber);
        Doc.Insert(c, nl + indent + IndentUnit + nl + indent);
        _ed.CaretOffset = c + nl.Length + indent.Length + IndentUnit.Length;
        return true;
    }

    /// <summary>Backspace between an empty pair "()" deletes both.</summary>
    bool DeletePair()
    {
        if (!S.AutoClose) return false;
        int c = _ed.CaretOffset;
        if (c == 0 || c >= Doc.TextLength || !_ed.TextArea.Selection.IsEmpty) return false;
        char a = Doc.GetCharAt(c - 1), b = Doc.GetCharAt(c);
        if (!Pairs.TryGetValue(a, out var close) || close != b) return false;
        Doc.Remove(c - 1, 2);
        return true;
    }

    // ───────── settings ─────────

    async Task ShowSettings()
    {
        await Sheets.Show<bool?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Notes settings"));
            var looks = new LookChooser(S.Look);
            looks.Chosen += l => { S.Look = l; SettingsChanged(); };
            s.Children.Add(Label("Look"));
            s.Children.Add(looks);

            s.Children.Add(Label($"Text size"));
            var size = new GlassSlider(8, 36, S.FontSize, 1) { Margin = new Thickness(0, 0, 0, 8) };
            size.Committed += v => SetFontSize(v);
            s.Children.Add(size);

            s.Children.Add(Label("Tab width"));
            var tabs = new ChoiceChips(new[] { "2", "4", "8" }, S.TabSize switch { 2 => 0, 8 => 2, _ => 1 });
            tabs.SelectionChanged += i => { S.TabSize = i switch { 0 => 2, 2 => 8, _ => 4 }; SettingsChanged(); };
            s.Children.Add(tabs);

            s.Children.Add(Toggle("Indent with spaces", "Off: tabs", S.UseSpaces, v => S.UseSpaces = v));
            s.Children.Add(Toggle("Word wrap", "Alt+Z", S.WordWrap, v => S.WordWrap = v));
            s.Children.Add(Toggle("Check spelling", WindowsSpelling.Available
                ? "Underlines misspelt words in red. Right-click or tap one for suggestions."
                : "Windows' spell checker isn't available on this PC.", S.SpellCheck, v => S.SpellCheck = v));
            s.Children.Add(Toggle("Minimap", "A tiny map of the file down the right side", S.Minimap, v => S.Minimap = v));
            s.Children.Add(Toggle("Line numbers", null, S.LineNumbers, v => S.LineNumbers = v));
            s.Children.Add(Toggle("Indent guides", null, S.IndentGuides, v => S.IndentGuides = v));
            s.Children.Add(Toggle("Highlight the current line", null, S.HighlightLine, v => S.HighlightLine = v));
            s.Children.Add(Toggle("Show white space", null, S.ShowWhitespace, v => S.ShowWhitespace = v));
            s.Children.Add(Toggle("Close brackets and quotes", "Typing ( adds the )", S.AutoClose, v => S.AutoClose = v));
            s.Children.Add(Toggle("Save automatically", "Saves a moment after you stop typing, when you switch tabs or apps and when you close Notes, without asking. New notes get a name from their first line.", S.AutoSave, v => S.AutoSave = v));

            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(ok));
            return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        }, 560);
    }

    static TextBlock Label(string text)
    {
        var t = Ui.Text(text, 14, Theme.SubText, FontWeights.SemiBold);
        t.Margin = new Thickness(0, 12, 0, 4);
        return t;
    }

    static FrameworkElement Toggle(string title, string? detail, bool on, Action<bool> set)
    {
        var sw = new ToggleSwitch(on) { VerticalAlignment = VerticalAlignment.Center };
        sw.Toggled += v => { set(v); SettingsChanged(); };
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(Ui.Text(title, 15));
        if (detail is not null) texts.Children.Add(Ui.Text(detail, 12, Theme.SubText, wrap: true));
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = true };
        DockPanel.SetDock(sw, Dock.Right);
        row.Children.Add(sw);
        texts.Margin = new Thickness(0, 0, 12, 0);
        row.Children.Add(texts);
        return row;
    }
}
