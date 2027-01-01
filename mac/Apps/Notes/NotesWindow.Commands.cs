using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using AvaloniaEdit.Document;

namespace Arctolite.UI.Apps.Notes;

/// <summary>Arctolite Notes' commands: the Command Palette, the More menu, the line editing commands and the settings.</summary>
public sealed partial class NotesWindow
{
    List<NotesCommand> Commands()
    {
        if (_commands is not null) return _commands; void Set(Action a) { a(); SettingsChanged(); } NotesTab? T() => _active;
        var c = new List<NotesCommand>
        {
            new("File: New Tab", "⌘N", Glyph.Add, () => NewTab()), new("File: New Note", "⌥⌘N", "sf:note.text", NewNote), new("File: New Window", "⇧⌘N", "sf:macwindow.badge.plus", () => NotesApp.NewWindow()), new("File: Open File…", "⌘O", Glyph.Open, () => Go(OpenFileDialog())), new("File: Open Folder…", "⇧⌘O", "sf:folder", () => Go(OpenFolderDialog())), new("File: Close Folder", null, Glyph.Close, () => Go(SetFolder(null))),
            new("File: Save", "⌘S", "sf:square.and.arrow.down", () => { if (T() is { } t) Go(Save(t)); }), new("File: Save As…", "⇧⌘S", "sf:doc.badge.plus", () => { if (T() is { } t) Go(Save(t, saveAs: true)); }), new("File: Save All", "⌥⌘S", "sf:square.and.arrow.down.on.square", () => Go(SaveAll())), new("File: Close Tab", "⌘W", Glyph.Close, () => { if (T() is { } t) Go(CloseTab(t)); }), new("File: Close All Tabs", "⌘K ⌘W", Glyph.Close, () => Go(CloseMany(_tabs.ToList()))), new("File: Reopen Closed Tab", "⇧⌘T", "sf:clock.arrow.circlepath", ReopenClosed),
            new("File: Revert to Saved", null, Glyph.Undo, () => { if (T() is { } t) Go(Reload(t)); }), new("File: Show in Finder", null, "sf:folder", () => { if (T()?.Path is { } p) Mac.Reveal(p); }), new("File: Copy File Path", null, Glyph.Copy, () => { if (T()?.Path is { } p) Copy(p); }),
            new("Goto: Anything", "⌘P", Glyph.Search, GotoAnything), new("Goto: Line", "⌃G", "sf:number", GotoLine), new("Goto: Outline (headings, functions)", "⌘R", "sf:list.bullet.indent", Outline), new("Goto: Matching Bracket", "⌃M", Glyph.Code, JumpToBracket), new("Goto: Next Tab", "⌃Tab", Glyph.ChevronRight, () => NextTab(1)), new("Goto: Previous Tab", "⌃⇧Tab", Glyph.ChevronLeft, () => NextTab(-1)),
            new("Find: Find…", "⌘F", Glyph.Search, () => _find.Open(false)), new("Find: Replace…", "⌥⌘F", Glyph.Search, () => _find.Open(true)), new("Find: Next", "⌘G", "sf:chevron.down", () => _find.Find(true)), new("Find: Previous", "⇧⌘G", "sf:chevron.up", () => _find.Find(false)), new("Find: Search in All Notes or the Folder…", "⇧⌘F", Glyph.Search, SearchEverywhere), new("Find: Replace in All Notes or the Folder…", null, Glyph.Search, () => { SearchEverywhere(); if (_side.IsVisible) _side.ReplaceSoon(); }), new("Find: Take Back the Last Replacement in Files", null, Glyph.Refresh, () => Go(UndoReplace())), new("Find: Use Selection", "⌘E", Glyph.Search, _find.UseSelection),
            new("Selection: Add Next Occurrence", "⌘D", "sf:text.cursor", () => _multi.SelectNext()), new("Selection: Select All Occurrences", "⌃⌘G", "sf:text.cursor", () => _multi.SelectAll()), new("Selection: Split into Lines", "⇧⌘L", "sf:text.cursor", _multi.SplitIntoLines), new("Selection: Add Cursor Above", "⌃⇧↑", "sf:text.cursor", () => _multi.AddVertical(-1)), new("Selection: Add Cursor Below", "⌃⇧↓", "sf:text.cursor", () => _multi.AddVertical(1)), new("Selection: One Cursor", "Esc", Glyph.Check, _multi.Clear), new("Selection: Expand to Line", "⌘L", "sf:text.cursor", SelectLine), new("Selection: Select All", "⌘A", "sf:selection.pin.in.out", SelectAll),
            new("Edit: Undo", "⌘Z", Glyph.Undo, () => Undo(false)), new("Edit: Redo", "⇧⌘Z", Glyph.Redo, () => Undo(true)), new("Edit: Paste", "⌘V", "sf:doc.on.clipboard", () => Go(Paste())), new("Edit: Toggle Comment", "⌘/", "sf:text.bubble", ToggleComment), new("Edit: Toggle Block Comment", "⌥⌘/", "sf:text.bubble", ToggleBlockComment), new("Edit: Duplicate Line", "⇧⌘D", Glyph.Copy, DuplicateLines), new("Edit: Delete Line", "⌃⇧K", Glyph.Delete, DeleteLines), new("Edit: Move Line Up", "⌃⌘↑", "sf:arrow.up", () => MoveLines(-1)), new("Edit: Move Line Down", "⌃⌘↓", "sf:arrow.down", () => MoveLines(1)), new("Edit: Join Lines", "⇧⌘J", "sf:arrow.right.to.line", JoinLines),
            new("Edit: Insert Line After", "⌘Return", Glyph.Add, () => InsertLine(after: true)), new("Edit: Insert Line Before", "⇧⌘Return", Glyph.Add, () => InsertLine(after: false)), new("Edit: Indent", "⌘]", Glyph.ChevronRight, () => Indent(1)), new("Edit: Unindent", "⌘[", Glyph.ChevronLeft, () => Indent(-1)), new("Edit: Complete Word", "⌥Esc", "sf:textformat.abc", () => Dispatcher.UIThread.Post(() => { _area.Focus(); Suggest(asked: true); }, DispatcherPriority.Background)), new("Edit: Sort Lines", "F9", Glyph.Sort, SortLines), new("Edit: Upper Case", "⌘K ⌘U", "sf:textformat", () => ChangeCase(upper: true)), new("Edit: Lower Case", "⌘K ⌘L", "sf:textformat", () => ChangeCase(upper: false)), new("Edit: Trim Trailing White Space", null, "sf:scissors", TrimTrailing), new("Edit: Convert Indentation to Spaces", null, Glyph.Refresh, () => ConvertIndentation(true)), new("Edit: Convert Indentation to Tabs", null, Glyph.Refresh, () => ConvertIndentation(false)),
            new("View: Toggle Side Bar", "⌃⌘S", "sf:sidebar.left", ToggleSideBar), new("View: Toggle Markdown Preview", "⇧⌘M", "sf:doc.richtext", TogglePreview), new("View: Two Side by Side", "⌥⌘2", "sf:rectangle.split.2x1", SplitTab), new("View: Toggle Buttons Above Notes", null, "sf:textformat", () => Set(() => S.FormatBar = !S.FormatBar)), new("View: Toggle Minimap", null, "sf:map", () => Set(() => S.Minimap = !S.Minimap)), new("View: Toggle Word Wrap", "⌥⌘Z", "sf:text.word.spacing", ToggleWrap), new("View: Toggle Spell Check", null, Glyph.Edit, () => { Set(() => S.SpellCheck = !S.SpellCheck); Toast(S.SpellCheck ? "Spell check on" : "Spell check off"); }), new("View: Toggle Line Numbers", null, "sf:number", () => Set(() => S.LineNumbers = !S.LineNumbers)), new("View: Toggle Indent Guides", null, "sf:text.alignleft", () => Set(() => S.IndentGuides = !S.IndentGuides)), new("View: Toggle White Space", null, "sf:space", () => Set(() => S.ShowWhitespace = !S.ShowWhitespace)), new("View: Toggle Current Line Highlight", null, "sf:highlighter", () => Set(() => S.HighlightLine = !S.HighlightLine)),
            new("View: Fold", "⌥⌘[", "sf:chevron.right", () => _folds.Fold(true, _ed.CaretOffset)), new("View: Unfold", "⌥⌘]", "sf:chevron.down", () => _folds.Fold(false, _ed.CaretOffset)), new("View: Fold All", "⌘K 1", "sf:chevron.right", () => _folds.All(true)), new("View: Unfold All", "⌘K J", "sf:chevron.down", () => _folds.All(false)),
            new("View: Distraction Free Mode", "⌃⇧⌘F", "sf:rectangle.center.inset.filled", () => SetDistractionFree(!_distraction)), new("View: Full Screen", "⌃⌘F", "sf:arrow.up.left.and.arrow.down.right", ToggleFullScreen), new("View: Zoom In", "⌘+", "sf:plus.magnifyingglass", () => Zoom(1)), new("View: Zoom Out", "⌘−", "sf:minus.magnifyingglass", () => Zoom(-1)), new("View: Reset Zoom", "⌘0", "sf:magnifyingglass", () => Zoom(0)),
            new("Look: Match macOS", null, Glyph.Brightness, () => Set(() => S.Look = AppLook.Auto)), new("Look: Light", null, Glyph.Brightness, () => Set(() => S.Look = AppLook.Light)), new("Look: Dark", null, Glyph.Brightness, () => Set(() => S.Look = AppLook.Dark)), new("Look: OLED black", null, Glyph.Brightness, () => Set(() => S.Look = AppLook.Oled)),
            new("Preferences: Letters for Code…", null, "sf:textformat", () => Go(ChooseCodeFont())), new("Preferences: Settings…", "⌘,", Glyph.Settings, () => Go(ShowSettings())), new("Preferences: Toggle Save Automatically", null, "sf:square.and.arrow.down", () => { Set(() => S.AutoSave = !S.AutoSave); Toast(S.AutoSave ? "Files save automatically" : "Automatic saving is off"); }), new("Preferences: Toggle Auto-Close Brackets", null, Glyph.Code, () => Set(() => S.AutoClose = !S.AutoClose)), new("Preferences: Toggle Folding", null, "sf:chevron.down", () => Set(() => S.Folding = !S.Folding)), new("Set Syntax…", null, Glyph.Code, PickLanguage),
            new("Note: New from Template…", "⌥⌘T", Glyph.Document, () => Go(NewFromTemplate())), new("Note: Save as Template…", null, Glyph.Add, () => Go(SaveAsTemplate())), new("Note: Version History…", "⌃⌘H", "sf:clock.arrow.circlepath", () => Go(ShowHistory())), new("Note: Export as PDF…", null, Glyph.Document, () => Go(Export("pdf"))), new("Note: Export as Word Document…", null, Glyph.Document, () => Go(Export("docx"))), new("Note: Export as Markdown…", null, Glyph.Document, () => Go(Export("md"))),
            new("Note: Print…", "⌥⌘P", "sf:printer", () => Go(Print())), new("Note: Share…", null, "sf:square.and.arrow.up", () => Go(Share(null))), new("Note: Pin or Unpin", null, "sf:pin", () => { if (T() is { IsQuickNote: true, Path: { } p }) _side.Pin(p); else Toast("Only notes in the Notes list can be pinned."); }), new("Note: Notes That Link Here", null, "sf:link", () => Go(ShowLinks())), new("Note: Move to a Folder…", null, Glyph.Folder, () => { if (T() is { IsQuickNote: true, Path: { } p }) Go(_side.PickFolder(p)); else Toast("Only notes in the Notes list can be moved."); }), new("Note: Words and Characters…", null, "sf:textformat.123", () => Go(ShowCounts())), new("Note: Bring In Notes…", null, "sf:square.and.arrow.down.on.square", () => Go(ImportNotes())), new("Note: Where Notes Are Kept…", null, "sf:folder.badge.gearshape", () => Go(ChooseNotesFolder())), new("Note: Pictures No Note Uses…", null, "sf:photo.badge.checkmark", () => Go(Unused())),
            new("Format: Bold", "⌘B", "sf:bold", () => Around("**")), new("Format: Italic", "⌘I", "sf:italic", () => Around("*")), new("Format: Struck Through", null, "sf:strikethrough", () => Around("~~")), new("Format: Title", null, "sf:textformat.size.larger", () => Mark(NoteLists.Mark.H1)), new("Format: Heading", null, "sf:textformat.size", () => Mark(NoteLists.Mark.H2)), new("Format: Subheading", null, "sf:textformat.size.smaller", () => Mark(NoteLists.Mark.H3)), new("Format: Checklist", "⇧⌘C", "sf:checklist", () => Mark(NoteLists.Mark.Check)), new("Format: List", null, "sf:list.bullet", () => Mark(NoteLists.Mark.Bullet)), new("Format: Numbered List", null, "sf:list.number", () => Mark(NoteLists.Mark.Number)), new("Format: Quote", null, "sf:text.quote", () => Mark(NoteLists.Mark.Quote)), new("Format: Link…", null, "sf:link", () => Go(AddLink())), new("Format: Picture or File…", null, "sf:paperclip", () => Go(AddFile())), new("Format: Table", null, "sf:tablecells", AddTable),
            new("Note: Lock", "⌥⌘L", Glyph.Lock, () => Go(LockActive())), new("Note: Remove Lock", null, "sf:lock.open", () => Go(RemoveLock())), new("Note: Lock All Locked Notes Now", null, Glyph.Lock, () => Go(LockNow())), new("Note: Change Locked-Notes PIN…", null, Glyph.Lock, () => Go(ChangePin())),
        };
        if (AskAI.Available) c.AddRange([new("Arctolite AI: Ask about Selection", null, Glyph.Smart, () => AskArctolite("What should I know about this? Explain it briefly.")), new("Arctolite AI: Improve Writing", null, Glyph.Smart, Improve), new("Arctolite AI: Translate", null, Glyph.Smart, Translate)]);
        c.AddRange(NotesSyntax.Languages.Select(l => new NotesCommand("Set Syntax: " + l.Name, null, Glyph.Code, () => SetLanguage(l)))); foreach (var e in new[] { LineEnding.Lf, LineEnding.CrLf }) c.Add(new("Line Endings: " + EolSay(e), null, "sf:return", () => SetEol(e))); return _commands = c;
    }
    void ToggleWrap() { bool on = Prose ? S.WrapNotes = !S.WrapNotes : S.WordWrap = !S.WordWrap; SettingsChanged(); Toast((on ? "Long lines wrap" : "Long lines don't wrap") + (Prose ? " in notes" : " in other files")); }

    /// <summary>The selection (or, with nothing selected, the whole note) goes to Arctolite AI, with a question in its box. Nothing is asked before the user sends it.</summary>
    void AskArctolite(string question)
    {
        if (_active is not { } t) return; if (t.IsLocked) { Toast("A locked note isn't handed to another app."); return; } var sel = _area.Selection; var text = sel.IsEmpty ? Doc.GetText(0, Math.Min(Doc.TextLength, AskAI.MaxText)) : sel.GetText(); if (text.Trim().Length == 0) { Toast("There's no text to send."); return; } if (!AskAI.Ask(t.Title, text, question)) Toast("Arctolite AI couldn't be opened.");
    }
    void Improve() => AskArctolite("Improve the writing of this text: clearer and more natural, same meaning and language. Reply with only the improved text.");
    void Translate() { var c = System.Globalization.CultureInfo.CurrentUICulture; while (!c.IsNeutralCulture && c.Parent.Name.Length > 0) c = c.Parent; var lang = c.Name.Length > 0 ? c.EnglishName : "English"; AskArctolite(lang == "English" ? "Translate this text into English (if it's already English, say which language you'd suggest)." : $"Translate this text into {lang}; if it's already in {lang}, into English. Reply with only the translation."); }

    /// <summary>Suggestions for the misspelt word at <paramref name="start"/>, Learn and Ignore.</summary>
    List<MenuItemSpec> SpellingItems(int start, int length)
    {
        var word = Doc.GetText(start, length); var d = Doc; var items = MacSpelling.Suggest(word).Take(6).Select(with => new MenuItemSpec("sf:text.badge.checkmark", with, () => { if (Doc != d || start + length > d.TextLength || d.GetText(start, length) != word) return; d.Replace(start, length, with); _ed.CaretOffset = start + with.Length; })).ToList();
        if (items.Count == 0) items.Add(new("", "No suggestions for “" + word + "”", null, Enabled: false)); void Again() { foreach (var w in NotesApp.Windows) w._spell.Clear(); } items.Add(new(Glyph.Add, "Learn spelling", () => { MacSpelling.Learn(word); Again(); })); items.Add(new("", "Ignore", () => { MacSpelling.Ignore(word); Again(); })); return items;
    }

    IReadOnlyList<MenuItemSpec> MoreMenu()
    {
        var t = _active; List<MenuItemSpec> m =
        [
            new("sf:note.text", "New note", NewNote, Hint: "⌥⌘N"), new(Glyph.Document, "New note from template…", () => Go(NewFromTemplate()), Hint: "⌥⌘T"), new(Glyph.Open, "Open file…", () => Go(OpenFileDialog()), Hint: "⌘O"), new("sf:folder", "Open folder…", () => Go(OpenFolderDialog()), Hint: "⇧⌘O"),
            new("sf:square.and.arrow.down", "Save", () => Go(Save(t!)), t is not null, Hint: "⌘S"), new("sf:doc.badge.plus", "Save as…", () => Go(Save(t!, saveAs: true)), t is not null, Hint: "⇧⌘S"), new("-", "-", null), new(Glyph.Search, "Find and replace", () => _find.Open(true), Hint: "⌥⌘F"), new("sf:text.badge.checkmark", "Spelling, cut, copy, paste…", EditorMenu),
            new("sf:clock.arrow.circlepath", "Version history…", () => Go(ShowHistory()), t is { Path: not null, IsLocked: false }, Hint: "⌃⌘H"), new(Glyph.Upload, "Export (PDF, Word, Markdown)…", () => Go(ExportMenu()), t is { Document.TextLength: > 0 }), new("sf:square.and.arrow.up", "Share…", () => Go(Share(null)), t is { Document.TextLength: > 0, IsLocked: false }), new("sf:printer", "Print…", () => Go(Print()), t is { Document.TextLength: > 0 }, Hint: "⌥⌘P"), new("-", "-", null),
            t?.IsLocked == true ? new("sf:lock.open", "Remove lock", () => Go(RemoveLock())) : new(Glyph.Lock, "Lock note", () => Go(LockActive()), t?.IsQuickNote == true, Hint: "⌥⌘L"), new(Glyph.Lock, "Lock now (close locked notes)", () => Go(LockNow()), NotesLock.HasKey), new("-", "-", null),
            new("sf:rectangle.split.2x1", _otherTab is null ? "Two side by side" : "One at a time", SplitTab, Hint: _otherTab is null ? "⌥⌘2" : "⌥⌘1"), new("sf:list.bullet.indent", "Outline", Outline, Hint: "⌘R"), new("sf:rectangle.center.inset.filled", "Distraction free", () => SetDistractionFree(true), Hint: "⌃⇧⌘F"), new("sf:macwindow.badge.plus", "New window", () => NotesApp.NewWindow(), Hint: "⇧⌘N"), new("sf:command", "All commands…", CommandPalette, Hint: "⇧⌘P"),
        ];
        if (AskAI.Available) m.Add(new(Glyph.Smart, "Ask Arctolite AI about this note", () => AskArctolite("What should I know about this? Explain it briefly."), t is { IsLocked: false })); m.Add(new(Glyph.Settings, "Settings…", () => Go(ShowSettings()), Hint: "⌘,")); return m;
    }

    // ───────── line editing ─────────

    TextDocument Doc => _ed.Document;

    /// <summary>The lines the selection covers (a selection ending at the start of a line doesn't include that line).</summary>
    (DocumentLine first, DocumentLine last) SelectedLines()
    {
        var sel = _area.Selection;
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
        var sel = _area.Selection;
        // Again: extend by one more line.
        if (!sel.IsEmpty && sel.SurroundingSegment.Offset == first.Offset && last.NextLine is { } next && sel.SurroundingSegment.EndOffset == next.Offset)
            last = next;
        SelectLines(first, last);
    }

    void DuplicateLines()
    {
        if (_ed.IsReadOnly) return; 
        var sel = _area.Selection;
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
        var moved = Doc.GetLineByNumber(last.LineNumber + 1 + (_area.Caret.Line - first.LineNumber));
        _ed.CaretOffset = moved.Offset + Math.Min(caretCol, moved.Length);
    }

    void DeleteLines()
    {
        if (_ed.IsReadOnly) return; 
        var (first, last) = SelectedLines();
        int start = first.Offset, end = last.EndOffset + last.DelimiterLength;
        if (last.NextLine is null && first.PreviousLine is { } prev) start = prev.EndOffset;
        Doc.Remove(start, end - start);
    }

    void MoveLines(int dir)
    {
        if (_ed.IsReadOnly) return; 
        var (first, last) = SelectedLines();
        var sel = _area.Selection;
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
        if (_ed.IsReadOnly) return; 
        if (_active is null) return;
        var lang = _active.Language;
        if (lang.LineComment is null) { ToggleBlockComment(); return; }
        var (first, last) = SelectedLines();
        var lines = new List<string>();
        for (var l = first; l is not null; l = l.NextLine) { lines.Add(Doc.GetText(l)); if (l == last) break; }
        var result = LineTools.ToggleLineComment(lines, lang.LineComment);
        var nl = TextUtilities.GetNewLineFromDocument(Doc, first.LineNumber);
        bool hadSel = !_area.Selection.IsEmpty;
        int caretLine = _area.Caret.Line, caretCol = _area.Caret.Column;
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
        if (_ed.IsReadOnly) return; 
        if (_active is null) return;
        var lang = _active.Language;
        string open = lang.BlockOpen ?? lang.LineComment ?? "#", close = lang.BlockClose ?? "";
        if (lang.BlockOpen is null) { if (lang.LineComment is not null) ToggleComment(); return; }
        var sel = _area.Selection;
        int start, len;
        if (sel.IsEmpty) { var l = Doc.GetLineByOffset(_ed.CaretOffset); start = l.Offset; len = l.Length; }
        else { var seg = sel.SurroundingSegment; start = seg.Offset; len = seg.Length; }
        var result = LineTools.ToggleBlockComment(Doc.GetText(start, len), open, close);
        Doc.Replace(start, len, result);
        _ed.Select(start, result.Length);
    }

    void JoinLines()
    {
        if (_ed.IsReadOnly) return; 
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
        if (_ed.IsReadOnly) return; 
        var line = Doc.GetLineByOffset(_ed.CaretOffset);
        var indent = Doc.GetText(TextUtilities.GetWhitespaceAfter(Doc, line.Offset));
        var nl = TextUtilities.GetNewLineFromDocument(Doc, line.LineNumber);
        _area.ClearSelection();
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
        if (_ed.IsReadOnly) return; 
        var (first, last) = SelectedLines();
        bool hadSel = !_area.Selection.IsEmpty;
        int caretLine = _area.Caret.Line, caretCol = _area.Caret.Column;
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
        if (_ed.IsReadOnly) return; 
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
        if (_ed.IsReadOnly) return; 
        var sel = _area.Selection;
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
        if (_ed.IsReadOnly) return; 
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
        if (_ed.IsReadOnly) return; 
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
                else if (x == partner && --depth == 0) { _ed.CaretOffset = dir > 0 ? i : i; _area.Caret.BringCaretToView(); return; }
            }
        }
    }

    /// <summary>Enter between a pair of brackets puts the closing one on its own line, with the caret indented between.</summary>
    bool SplitBrackets()
    {
        int c = _ed.CaretOffset;
        if (c == 0 || c >= Doc.TextLength || !_area.Selection.IsEmpty) return false;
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
        if (c == 0 || c >= Doc.TextLength || !_area.Selection.IsEmpty) return false;
        char a = Doc.GetCharAt(c - 1), b = Doc.GetCharAt(c);
        if (!Pairs.TryGetValue(a, out var close) || close != b) return false;
        Doc.Remove(c - 1, 2);
        return true;
    }

    // ───────── settings ─────────

    internal Task ShowSettings() => SettingsSheet(S.Look, l => { S.Look = l; SettingsChanged(); }, s =>
    {
        void Row(string title, string detail, bool on, Action<bool> set) => s.Children.Add(SwitchRow(title, detail, on, v => { set(v); SettingsChanged(); }));
        s.Children.Add(SettingsCaption("Text size")); var size = new GlassSlider(8, 36, S.FontSize, 1); size.Committed += v => SetFontSize(v); s.Children.Add(size); s.Children.Add(SettingsCaption("Tab width")); var tabs = new ChoiceChips(["2", "4", "8"], S.TabSize switch { 2 => 0, 8 => 2, _ => 1 }); tabs.SelectionChanged += i => { S.TabSize = i switch { 0 => 2, 2 => 8, _ => 4 }; SettingsChanged(); }; s.Children.Add(tabs);
        s.Children.Add(SettingsCaption("Notes")); var font = new ChoiceChips(["System letters", "Serif", "As in code"], S.NoteFont switch { "serif" => 1, "mono" => 2, _ => 0 }); font.SelectionChanged += i => { S.NoteFont = i switch { 1 => "serif", 2 => "mono", _ => "" }; SettingsChanged(); }; s.Children.Add(font); Row("Show notes as they'll look", "Large headings, boxes to tick and pictures while you write. The files stay plain Markdown.", S.NoteLook, v => S.NoteLook = v); Row("Line numbers beside notes", "The minimap and folding too, as with code", S.NoteTools, v => S.NoteTools = v); Row("Buttons above notes", "Bold, lists, links, pictures", S.FormatBar, v => S.FormatBar = v);
        var place = new GlassButton("sf:folder.badge.gearshape", "Where notes are kept…") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 4) }; place.Click += () => Go(ChooseNotesFolder()); s.Children.Add(place);
        s.Children.Add(SettingsCaption("From any app")); var say = Ui.Text(NotesApp.Trouble ?? "", 13, Skin.Danger, wrap: true); void Say() { say.Text = NotesApp.Trouble ?? ""; say.IsVisible = say.Text.Length > 0; } Say(); Row("A shortcut for a new note", "Works in every app while Notes runs", S.QuickNote, v => { S.QuickNote = v; NotesApp.ApplyQuick(); Say(); }); var keys = new GlassButton("sf:keyboard", "Shortcut: " + NotesApp.KeyLabel) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4) }; keys.Click += () => { async Task New() { await ChooseKeys(); keys.Text = "Shortcut: " + NotesApp.KeyLabel; Say(); } Go(New()); }; s.Children.Add(say); s.Children.Add(keys);
        Row("Stay in the menu bar", "Closing the window leaves an icon in the menu bar, so the shortcut goes on working. It does nothing while it waits.", S.StayInMenuBar, v => { S.StayInMenuBar = v; NotesApp.ApplyQuick(); }); s.Children.Add(SettingsCaption("Writing and code")); var code = new GlassButton("sf:textformat", "Letters for code: " + FontName) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4) }; code.Click += () => { async Task New() { await ChooseCodeFont(); code.Text = "Letters for code: " + FontName; } Go(New()); }; s.Children.Add(code);
        Row("Save automatically", "A moment after you stop typing, when you switch tabs or apps, and when Notes closes. New notes get their name from the first line.", S.AutoSave, v => S.AutoSave = v); Row("Check spelling", MacSpelling.Available ? "Underlines words macOS doesn't know, except in code. Right-click or tap one for suggestions." : "macOS' spell checker isn't there.", S.SpellCheck, v => S.SpellCheck = v); Row("Wrap long lines in notes", "Notes, Markdown and new tabs", S.WrapNotes, v => S.WrapNotes = v); Row("Wrap long lines in other files", "Code, logs and so on. ⌥⌘Z switches it for what you see.", S.WordWrap, v => S.WordWrap = v); Row("Indent with spaces", "Off: tabs", S.UseSpaces, v => S.UseSpaces = v); Row("Close brackets and quotes", "Typing ( adds the )", S.AutoClose, v => S.AutoClose = v); Row("Suggest words in code", "Words already in the file, from the third letter: Tab takes one, Return stays a new line. In notes only with ⌥Esc.", S.Complete, v => S.Complete = v);
        Row("Minimap", "A tiny map of the file down the right side", S.Minimap, v => S.Minimap = v); Row("Line numbers", "Beside the text", S.LineNumbers, v => S.LineNumbers = v); Row("Folding", "Arrows beside the text hide and show its parts", S.Folding, v => S.Folding = v); Row("Indent guides", "Thin lines for each level", S.IndentGuides, v => S.IndentGuides = v); Row("Highlight the current line", "The one with the cursor", S.HighlightLine, v => S.HighlightLine = v); Row("Show white space", "Spaces and tabs as faint marks", S.ShowWhitespace, v => S.ShowWhitespace = v);
    });
}
