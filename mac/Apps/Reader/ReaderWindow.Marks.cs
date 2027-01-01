namespace Arctolite.UI.Apps.Reader;

/// <summary>Highlights and notes: the selection bar, a highlight's menu, the note editor, the list and exporting; and looking words up.</summary>
public sealed partial class ReaderWindow
{
    const string HighlighterGlyph = "sf:highlighter", NoteGlyph = "sf:note.text"; Border? _selBar; IAnnotatable? Notable => _view as IAnnotatable;
    void WireAnnotations(IBookView view)
    {
        if (view is not IAnnotatable a) return; a.SelectionChanged += t => { if (_view == view) ShowSelectionBar(t is { Length: > 0 }); }; a.HighlightTapped += id => { if (_view == view) HighlightMenu(id); };
    }

    /// <summary>The bar of colours that appears over the page while text is selected.</summary>
    Border BuildSelectionBar()
    {
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center }; foreach (var (name, label, hex) in HighlightColors.All)
        {
            var dot = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(Color.Parse(hex)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0)), BorderThickness = new Thickness(1) }; var hit = new Border { Width = 38, Height = 40, Background = Brushes.Transparent, Child = dot }; AutomationProperties.SetName(hit, "Highlight " + label); ToolTip.SetTip(hit, "Highlight " + label); Kit.Pressable(hit, () => AddHighlight(name, false)); row.Children.Add(hit);
        }
        void B(string glyph, string name, Action act) { var b = new GlassButton(glyph, null) { Width = 40, MinWidth = 40, Height = 40, Margin = new Thickness(4, 0, 0, 0) }; AutomationProperties.SetName(b, name); ToolTip.SetTip(b, name); b.Click += act; row.Children.Add(b); }
        B(NoteGlyph, "Highlight and add a note", NoteNow); B(G.Copy, "Copy", CopySelection); B("sf:character.book.closed", "Look up in the dictionary", LookUp); B("sf:speaker.wave.2", "Read aloud from here", ReadAloudNow); if (AskAI.Available) B(Glyph.Smart, "Ask Arctolite AI about the selection", () => _ = AskAbout(Part.Selection, "What does this mean?")); B(G.Close, "Cancel", () => Notable?.ClearSelection());
        return Floating(row, 114);
    }
    void ShowSelectionBar(bool on) { if (_selBar is null) return; ColorFloating(_selBar); _selBar.IsVisible = on; }
    public void HighlightNow() => AddHighlight(_s.LastHighlightColor, false); public void NoteNow() => AddHighlight(_s.LastHighlightColor, true);
    void AddHighlight(string color, bool withNote)
    {
        if (Notable is not { } v || _book is null) return; var a = v.HighlightSelection(color); ShowSelectionBar(false); if (a is null) { Toast("Select some words first: drag over them, or double-click one."); return; } _s.LastHighlightColor = color; AnnotationsChanged(); if (withNote) EditNote(a);
    }
    public async void CopySelection()
    {
        if (Notable is not { HasSelection: true } v) return; if (_view is PdfBookView { Document: { AllowsCopying: false } }) { Toast("The PDF's owner doesn't allow copying from it."); return; } if (v.SelectedText is { Length: > 0 } t) { await Ui.Copy(this, t); Toast("Copied"); }
    }
    public void SelectAll() { if (_view is PdfBookView p) p.SelectPage(); else if (_view is WebBookView w) w.SelectChapter(); }
    void AnnotationsChanged() { Notable?.RefreshMarks(); _lib.Save(); SaveSoon(); SyncSoon(); }
    static string Short(string s, int n) { s = s.Replace('\n', ' '); return s.Length > n ? "“" + s[..n].Trim() + "…”" : "“" + s + "”"; }

    void HighlightMenu(string id)
    {
        if (_book?.Annotations.FirstOrDefault(a => a.Id == id && !a.Deleted) is not { } a) return; var items = new List<MenuItemSpec>(); if (a.Note.Trim().Length > 0) items.Add(new(NoteGlyph, a.Note.Trim().Length > 160 ? a.Note.Trim()[..160] + "…" : a.Note.Trim(), () => EditNote(a)));
        if (items.Count > 0) items.Add(new("-", "-", null)); foreach (var (name, label, _) in HighlightColors.All) items.Add(new(a.Color == name ? G.Check : "sf:circle", label, () => { a.Color = name; a.Modified = DateTime.UtcNow; _s.LastHighlightColor = name; AnnotationsChanged(); }));
        items.Add(new("-", "-", null)); items.Add(new(NoteGlyph, a.Note.Trim().Length > 0 ? "Edit Note…" : "Add Note…", () => EditNote(a))); if (_view is not PdfBookView { Document: { AllowsCopying: false } }) items.Add(new(G.Copy, "Copy Text", async () => { await Ui.Copy(this, a.Quote); Toast("Copied"); })); items.Add(new(G.Delete, "Delete Highlight", () => DeleteHighlight(a), Danger: true)); ShowMenu(items, null, Short(a.Quote, 60));
    }
    void DeleteHighlight(BookAnnotation a, Action? undone = null) { a.Deleted = true; a.Modified = DateTime.UtcNow; AnnotationsChanged(); Toast("Highlight deleted", "Undo", () => { a.Deleted = false; a.Modified = DateTime.UtcNow; AnnotationsChanged(); undone?.Invoke(); }); }

    Action? _keepNote;
    /// <summary>The note editor. Clicking beside the sheet or Esc keeps what was typed too: a note is never lost by a slip.</summary>
    async void EditNote(BookAnnotation a)
    {
        GlassTextBox? typed = null; bool cancel = false; void Keep(string? t) { if (t is null || t.Trim() == a.Note) return; a.Note = t.Trim(); a.Modified = DateTime.UtcNow; AnnotationsChanged(); }
        _keepNote = () => Keep(typed?.Text); // (the window closed, or the app quit, in the middle of a note)
        var text = await Sheets.Show<string?>(done =>
        {
            var box = typed = new GlassTextBox("Your note", a.Note, 15); box.Box.AcceptsReturn = true; box.Box.TextWrapping = TextWrapping.Wrap; box.Box.VerticalContentAlignment = VerticalAlignment.Top; box.Box.Height = Math.Clamp(Bounds.Height - 330, 90, 240); box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Meta) { e.Handled = true; done(box.Text); } };
            var no = new GlassButton(null, "Cancel"); no.Click += () => { cancel = true; done(null); }; var ok = new GlassButton(null, "Save", accent: true); ok.Click += () => done(box.Text); box.Loaded += (_, _) => { box.Box.Focus(); box.Box.CaretIndex = box.Text.Length; }; return new StackPanel { Children = { SheetHost.Header(a.Note.Trim().Length > 0 ? "Edit Note" : "Add a Note", Short(a.Quote, 140)), box, SheetHost.Buttons(no, ok) } };
        }, 540); _keepNote = null; if (!cancel) Keep(text ?? typed?.Text);
    }

    Control HighlightList(BookEntry book, IBookView view, Action<bool?> done)
    {
        var all = book.Highlights.ToList(); if (all.Count == 0) return Ui.Text("No highlights yet. Select some text (drag over it, or press and hold on a touchscreen), then pick a colour.", 15, Skin.SubText, wrap: true); var outer = new DockPanel(); var file = new GlassButton(G.Save, "Save as Markdown…"); file.Click += () => ExportToFile(book); var copy = new GlassButton(G.Copy, "Copy All") { Margin = new Thickness(8, 0, 0, 0) }; copy.Click += async () => { await Ui.Copy(this, ExportMarkdown(book)); Toast("Copied"); }; var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10), Children = { file, copy } }; DockPanel.SetDock(top, Dock.Top); outer.Children.Add(top); var list = new StackPanel(); string? section = null;
        foreach (var a in all)
        {
            if (a.Label != section && a.Label.Length > 0) { section = a.Label; var h = Ui.Text(a.Label, 13, Skin.SubText, FontWeight.SemiBold); h.Margin = new Thickness(10, list.Children.Count == 0 ? 0 : 12, 0, 4); list.Children.Add(h); }
            var row = new DockPanel { Margin = new Thickness(0, 0, 6, 4) }; void B(string glyph, string name, Action act, bool danger = false) { var b = new GlassButton(glyph, null, danger: danger) { Width = 36, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(b, name); b.Click += act; DockPanel.SetDock(b, Dock.Right); row.Children.Add(b); }
            B(G.Delete, "Delete highlight", () => { row.IsVisible = false; DeleteHighlight(a, () => row.IsVisible = true); }, true); B(NoteGlyph, a.Note.Length > 0 ? "Edit note" : "Add note", () => { done(true); EditNote(a); });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Ui.Text(a.Quote.Length > 300 ? a.Quote[..300].Trim() + "…" : a.Quote, 14, Skin.Text, wrap: true) } }; if (a.Note.Trim().Length > 0) { var n = Ui.Text(a.Note.Trim(), 13, Skin.SubText, wrap: true); n.FontStyle = FontStyle.Italic; n.Margin = new Thickness(0, 4, 0, 0); text.Children.Add(n); }
            var bar = new Border { Width = 5, CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.Parse(HighlightColors.Hex(a.Color))), Margin = new Thickness(0, 4, 10, 4) }; DockPanel.SetDock(bar, Dock.Left); var tap = new Border { Child = new DockPanel { Children = { bar, text } }, Background = Brushes.Transparent, Padding = new Thickness(6), CornerRadius = new CornerRadius(10), MinHeight = 40 }; AutomationProperties.SetName(tap, "Go to highlight: " + (a.Quote.Length > 80 ? a.Quote[..80] : a.Quote)); Kit.Pressable(tap, () => { done(true); Remember(view.Place); (view as IAnnotatable)?.GoToAnnotation(a); }, pressed: Skin.Hover); row.Children.Add(tap); list.Children.Add(row);
        }
        outer.Children.Add(Kit.Scroller(list)); return outer;
    }
    static string ExportMarkdown(BookEntry book) => AnnotationExport.ToMarkdown(book.Title, book.Author, book.Annotations);
    async void ExportToFile(BookEntry book)
    {
        if (await Pick.Save(this, "Save highlights", AnnotationExport.FileName(book.Title), "md") is not { } file) return; var md = ExportMarkdown(book); try { await Task.Run(() => Storage.Put(file, System.Text.Encoding.UTF8.GetBytes(md))); Toast("Saved " + Path.GetFileName(file), "Show in Finder", () => Mac.Reveal(file)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("Couldn't save: " + ex.Message); }
    }

    /// <summary>What the Mac's own dictionaries say about the selected word.</summary>
    public async void LookUp()
    {
        if (Notable is not { HasSelection: true } v || Sheets.IsOpen) { if (IsReading) Toast("Select a word first: double-click it."); return; } var word = v.SelectedText.Trim(); var (view, found) = (_view, await Task.Run(() => Dictionary.Look(word))); if (_view != view || Sheets.IsOpen) return; if (found is not { } f) { Toast($"{Short(word, 40)} isn't in the dictionaries on this Mac."); return; }
        await Sheets.Show<bool?>(done => { var t = new SelectableTextBlock { Text = f.Meaning, FontSize = Skin.Fs(15), LineHeight = Skin.Fs(22), TextWrapping = TextWrapping.Wrap, FontFamily = Skin.SerifFont, Foreground = Skin.Text }; var sv = Kit.Scroller(t); sv.MaxHeight = Math.Max(140, Bounds.Height - 260); var ok = new GlassButton(null, "Done", accent: true); ok.Click += () => done(true); return new StackPanel { Children = { SheetHost.Header(f.Term, "From the dictionaries on this Mac"), sv, SheetHost.Buttons(ok) } }; }, 520);
    }
}
