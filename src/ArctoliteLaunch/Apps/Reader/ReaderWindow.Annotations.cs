using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Arctolite.Core.Apps.Reader;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;

namespace Arctolite.UI.Apps.Reader;

/// <summary>What a book view that can be highlighted offers (ePub/text pages and PDFs).</summary>
public interface IAnnotatable
{
    event Action<string?>? SelectionChanged;
    event Action<string>? HighlightTapped;
    bool HasSelection { get; }
    BookAnnotation? HighlightSelection(string color);
    void ClearSelection();
    void RefreshMarks();
    void GoToAnnotation(BookAnnotation a);
}

/// <summary>Highlights and notes: the selection bar, a highlight's menu, the note editor, the list and exporting.</summary>
public sealed partial class ReaderWindow
{
    const string HighlighterGlyph = "", NoteGlyph = "", ExportGlyph = "";
    Border? _selBar;
    GlassButton? _highlighterBtn;

    IAnnotatable? Notable => _view as IAnnotatable;

    /// <summary>Hooks a newly opened view's highlight events up to the window.</summary>
    void WireAnnotations(IBookView view)
    {
        if (view is not IAnnotatable a) return;
        a.SelectionChanged += text => { if (_view == view) ShowSelectionBar(text is { Length: > 0 }); };
        a.HighlightTapped += id => { if (_view == view) HighlightMenu(id); };
    }

    /// <summary>The bar of colours that appears over the page while text is selected.</summary>
    Border BuildSelectionBar()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (name, label, hex) in HighlightColors.All)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var dot = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = new SolidColorBrush(c), BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0)), BorderThickness = new Thickness(1) };
            var hit = new Border { Width = 48, Height = 48, Background = Brushes.Transparent, Child = dot };
            AutomationProperties.SetName(hit, "Highlight " + label);
            hit.ToolTip = "Highlight " + label;
            var colour = name;
            Kit.Pressable(hit, () => AddHighlight(colour, withNote: false));
            row.Children.Add(hit);
        }
        var note = new GlassButton(NoteGlyph, "Note") { Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetName(note, "Highlight and add a note");
        note.Click += () => AddHighlight(_s.LastHighlightColor, withNote: true);
        row.Children.Add(note);
        var copy = new GlassButton(G.Copy, null) { Width = 48, MinWidth = 48, Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(copy, "Copy");
        copy.Click += async () =>
        {
            if (_view is WebBookView w) { var t = await w.SelectedTextAsync(); if (t.Length > 0) { try { Clipboard.SetText(t); Toast("Copied"); } catch { } } }
            Notable?.ClearSelection();
        };
        row.Children.Add(copy);
        var close = new GlassButton(G.Close, null) { Width = 48, MinWidth = 48, Margin = new Thickness(6, 0, 0, 0) };
        AutomationProperties.SetName(close, "Cancel");
        close.Click += () => Notable?.ClearSelection();
        row.Children.Add(close);
        var bar = new Border
        {
            Child = row, CornerRadius = new CornerRadius(30), Padding = new Thickness(10, 6, 10, 6),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, 96),
            Visibility = Visibility.Collapsed,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Direction = 270, Opacity = 0.35 },
        };
        Panel.SetZIndex(bar, 4);
        return bar;
    }

    void ColorSelectionBar()
    {
        if (_selBar is null || _book is null) return;
        var bg = WebBookView.PageBackground(_s.PageTheme);
        bool light = bg.R + bg.G + bg.B > 380;
        _selBar.Background = new SolidColorBrush(light ? Color.FromRgb(0xF2, 0xF2, 0xF5) : Color.FromRgb(0x2C, 0x2C, 0x2E));
        _selBar.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));
        _selBar.BorderThickness = new Thickness(1);
        var fg = new SolidColorBrush(light ? Color.FromRgb(0x1C, 0x1C, 0x1E) : Color.FromRgb(0xF2, 0xF2, 0xF5));
        if (_selBar.Child is Panel p) foreach (var b in p.Children.OfType<GlassButton>()) b.SetForeground(fg);
    }

    void ShowSelectionBar(bool on)
    {
        if (_selBar is null) return;
        ColorSelectionBar();
        _selBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    void AddHighlight(string color, bool withNote)
    {
        if (Notable is not { } v || _book is null) return;
        var a = v.HighlightSelection(color);
        ShowSelectionBar(false);
        if (a is null) { Toast("Select some text to highlight first."); return; }
        _s.LastHighlightColor = color;
        AnnotationsChanged();
        if (withNote) EditNote(a);
    }

    /// <summary>Something about the highlights changed: saved, drawn again and synced soon.</summary>
    void AnnotationsChanged()
    {
        Notable?.RefreshMarks();
        _lib.Save();
        SaveSoon();
        SyncSoon();
    }

    BookAnnotation? FindHighlight(string id) => _book?.Annotations.FirstOrDefault(a => a.Id == id && !a.Deleted);

    void HighlightMenu(string id)
    {
        if (FindHighlight(id) is not { } a) return;
        var items = new List<MenuItemSpec>();
        foreach (var (name, label, _) in HighlightColors.All)
        {
            var colour = name;
            items.Add(new(a.Color == name ? G.Check : "", label, () => { a.Color = colour; a.Modified = DateTime.UtcNow; _s.LastHighlightColor = colour; AnnotationsChanged(); }));
        }
        items.Add(new("-", "-", null));
        items.Add(new(NoteGlyph, a.Note.Trim().Length > 0 ? "Edit Note…" : "Add Note…", () => EditNote(a)));
        items.Add(new(G.Copy, "Copy Text", () => { try { Clipboard.SetText(a.Quote); Toast("Copied"); } catch { } }));
        items.Add(new(G.Delete, "Delete Highlight", () => DeleteHighlight(a), Danger: true));
        ShowMenu(items, null, a.Quote.Length > 60 ? "“" + a.Quote[..60].Trim() + "…”" : "“" + a.Quote + "”");
    }

    void DeleteHighlight(BookAnnotation a)
    {
        a.Deleted = true;
        a.Modified = DateTime.UtcNow;
        AnnotationsChanged();
        Toast("Highlight deleted", "Undo", () => { a.Deleted = false; a.Modified = DateTime.UtcNow; AnnotationsChanged(); });
    }

    async void EditNote(BookAnnotation a)
    {
        var text = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(a.Note.Trim().Length > 0 ? "Edit Note" : "Add a Note", a.Quote.Length > 140 ? "“" + a.Quote[..140].Trim() + "…”" : "“" + a.Quote + "”"));
            var box = new GlassTextBox("Your note", a.Note, 17) { MinHeight = 150 };
            box.Box.AcceptsReturn = true;
            box.Box.TextWrapping = TextWrapping.Wrap;
            box.Box.VerticalContentAlignment = VerticalAlignment.Top;
            box.Box.MinHeight = 150;
            box.Box.MaxHeight = 320;
            box.Box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            s.Children.Add(box);
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var ok = new GlassButton(null, "Save", accent: true);
            ok.Click += () => done(box.Text);
            s.Children.Add(SheetHost.Buttons(cancel, ok));
            box.Loaded += (_, _) => { box.Box.Focus(); box.Box.CaretIndex = box.Box.Text.Length; };
            return s;
        }, 560);
        if (text is null || text == a.Note) return;
        a.Note = text.Trim();
        a.Modified = DateTime.UtcNow;
        AnnotationsChanged();
    }

    /// <summary>The Contents sheet's "Highlights" tab: every highlight (tap to go there), and the export buttons.</summary>
    FrameworkElement HighlightList(BookEntry book, IBookView view, Action<bool?> done)
    {
        var outer = new DockPanel();
        var buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(buttons, Dock.Top);
        var toNotes = new GlassButton(ExportGlyph, "Export to Notes") { Margin = new Thickness(0, 0, 8, 0) };
        toNotes.Click += () => { done(true); ExportToNotes(book); };
        var toFile = new GlassButton(G.Save, "Save as Markdown…");
        toFile.Click += () => { done(true); ExportToFile(book); };
        buttons.Children.Add(toNotes);
        buttons.Children.Add(toFile);
        var list = new StackPanel();
        var all = book.Highlights.ToList();
        if (all.Count == 0)
        {
            list.Children.Add(Ui.Text(book.Kind == BookKind.Pdf
                ? "No highlights yet. Tap the highlighter at the top, then drag over the words you want to mark."
                : "No highlights yet. Select some text (press and hold, or drag with the mouse), then pick a colour.", 15, Theme.SubText, wrap: true));
            return list;
        }
        outer.Children.Add(buttons);
        string? section = null;
        foreach (var a in all)
        {
            if (a.Label != section && a.Label.Length > 0)
            {
                section = a.Label;
                var h = Ui.Text(a.Label, 13, Theme.SubText, FontWeights.SemiBold);
                h.Margin = new Thickness(10, list.Children.Count == 0 ? 0 : 12, 0, 4);
                list.Children.Add(h);
            }
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var mark = a;
            var del = new GlassButton(G.Delete, null, danger: true) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44 };
            AutomationProperties.SetName(del, "Delete highlight");
            del.Click += () => { DeleteHighlight(mark); row.Visibility = Visibility.Collapsed; };
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);
            var noteBtn = new GlassButton(NoteGlyph, null) { Width = 44, Height = 44, MinWidth = 44, MinHeight = 44, Margin = new Thickness(0, 0, 4, 0) };
            AutomationProperties.SetName(noteBtn, mark.Note.Length > 0 ? "Edit note" : "Add note");
            noteBtn.Click += () => { done(true); EditNote(mark); };
            DockPanel.SetDock(noteBtn, Dock.Right);
            row.Children.Add(noteBtn);
            var c = (Color)ColorConverter.ConvertFromString(HighlightColors.Hex(a.Color));
            var bar = new Border { Width = 5, CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(c), Margin = new Thickness(0, 4, 10, 4) };
            DockPanel.SetDock(bar, Dock.Left);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.Text(a.Quote.Length > 300 ? a.Quote[..300].Trim() + "…" : a.Quote, 15, Theme.Text, wrap: true));
            if (a.Note.Trim().Length > 0)
            {
                var n = Ui.Text(a.Note.Trim(), 14, Theme.SubText, wrap: true);
                n.FontStyle = FontStyles.Italic;
                n.Margin = new Thickness(0, 4, 0, 0);
                text.Children.Add(n);
            }
            var inner = new DockPanel();
            inner.Children.Add(bar);
            inner.Children.Add(text);
            var tap = new Border { Child = inner, Background = Brushes.Transparent, Padding = new Thickness(6, 6, 6, 6), CornerRadius = new CornerRadius(10), MinHeight = 48 };
            AutomationProperties.SetName(tap, "Go to highlight: " + (a.Quote.Length > 80 ? a.Quote[..80] : a.Quote));
            Kit.Pressable(tap, () => { done(true); (view as IAnnotatable)?.GoToAnnotation(mark); }, pressed: Theme.Hover);
            row.Children.Add(tap);
            list.Children.Add(row);
        }
        outer.Children.Add(Kit.Scroller(list));
        return outer;
    }

    string ExportMarkdown(BookEntry book) => AnnotationExport.ToMarkdown(book.Title, book.Author, book.Annotations);

    /// <summary>Saves the highlights as a new note in Arctolite Notes (its Notes folder) and offers to open it.</summary>
    async void ExportToNotes(BookEntry book)
    {
        if (!book.Highlights.Any()) { Toast("This book has no highlights yet."); return; }
        var md = ExportMarkdown(book);
        try
        {
            var path = await Task.Run(() =>
            {
                var p = Arctolite.UI.Apps.Notes.NotesStore.NewNotePath();
                File.WriteAllText(p, md);
                return p;
            });
            Toast("Saved to Arctolite Notes", "Open", () => Arctolite.UI.Apps.Notes.NotesApp.Open(path));
        }
        catch (Exception ex) { Log.Warn("Reader export to Notes: " + ex.Message); Toast("Couldn't save the note: " + ex.Message); }
    }

    async void ExportToFile(BookEntry book)
    {
        if (!book.Highlights.Any()) { Toast("This book has no highlights yet."); return; }
        var dlg = new Arctolite.UI.ArctolitePicker.SaveFileDialog { Filter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt", FileName = AnnotationExport.FileName(book.Title), Title = "Save highlights" };
        if (dlg.ShowDialog(this) != true) return;
        var md = ExportMarkdown(book);
        var file = dlg.FileName;
        try
        {
            await Task.Run(() => File.WriteAllText(file, md));
            Toast("Saved " + System.IO.Path.GetFileName(file));
        }
        catch (Exception ex) { Toast("Couldn't save: " + ex.Message); }
    }

    /// <summary>The PDF highlighter: on, dragging over the page picks words; off, the page turns and pans again.</summary>
    void ToggleHighlighter()
    {
        if (_view is not PdfBookView pdf) return;
        if (_s.PdfScroll) { Toast("Switch to the Pages layout (in “Aa”) to highlight."); return; }
        pdf.Highlighting = !pdf.Highlighting;
        UpdateHighlighterButton();
        if (pdf.Highlighting) Toast("Drag over words to highlight them. Tap the highlighter again to stop.");
    }

    void UpdateHighlighterButton()
    {
        if (_highlighterBtn is null) return;
        bool on = _view is PdfBookView { Highlighting: true };
        _highlighterBtn.SetRest(on ? new SolidColorBrush(Color.FromArgb(0x60, Accent.R, Accent.G, Accent.B)) : Brushes.Transparent);
        AutomationProperties.SetItemStatus(_highlighterBtn, on ? "On" : "");
    }
}
