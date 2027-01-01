using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Notes;
using Arctolite.Services;
using Avalonia.Controls.Templates;
using AvaloniaEdit;

namespace Arctolite.UI.Apps.Notes;

/// <summary>Small building blocks shared by Notes' panels.</summary>
static class NotesUi
{
    /// <summary>A text field in the window's colours, with a placeholder.</summary>
    public static (Border frame, TextBox box) Field(AppPalette p, string placeholder, bool mono = false)
    {
        var box = new TextBox { Classes = { "plain" }, Foreground = p.Text, CaretBrush = p.Text, FontFamily = mono ? Skin.MonoFont : Skin.UiFont, FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(10, 0), MinHeight = 34, PlaceholderText = placeholder };
        AutomationProperties.SetName(box, placeholder);
        var frame = new Border { Child = box, Background = p.Card, BorderBrush = p.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), MinHeight = 36 };
        box.GotFocus += (_, _) => frame.BorderBrush = Skin.AccentOutline.Color.A > 0 ? Skin.SubText : Skin.AccentBrush; box.LostFocus += (_, _) => frame.BorderBrush = p.Line; return (frame, box);
    }
    /// <summary>A compact text button (for find options like ".*").</summary>
    public static GlassButton TextButton(AppPalette p, string text, string name, Action act)
    {
        var b = new GlassButton(null, text) { MinWidth = 40, MinHeight = 36, Height = 36, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(10, 0) }; b.SetRest(Brushes.Transparent); b.SetForeground(p.Text); b.ToolTip = name; AutomationProperties.SetName(b, name); b.Click += act; return b;
    }
    /// <summary>A TextBlock with the matched characters in bold (fuzzy-search results).</summary>
    public static TextBlock Highlighted(string text, int[] positions, double size, Brush fg, Brush strong)
    {
        var tb = new TextBlock { FontSize = size, Foreground = fg, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, FontFamily = Skin.UiFont }; var set = positions.ToHashSet();
        for (int i = 0, j; i < text.Length; i = j) { bool on = set.Contains(i); for (j = i; j < text.Length && set.Contains(j) == on;) j++; var run = new Run(text[i..j]); if (on) { run.FontWeight = FontWeight.Bold; run.Foreground = strong; } tb.Inlines!.Add(run); }
        return tb;
    }
}

/// <summary>
/// The find and replace bar (⌘F, ⌥⌘F) above the editor: regular expressions, match case and whole word, "3 of 12", every
/// match marked, Return / ⇧Return for next / previous, ⌥Return selects them all. Searching happens in the background.
/// </summary>
sealed class FindBar : Border
{
    readonly TextEditor _ed; readonly SearchHighlighter _marks; readonly MultiCaret _multi; readonly TextBox _find, _replace; readonly Border _findFrame; readonly Control _replaceRow; readonly GlassButton _regexB, _caseB, _wordB; readonly TextBlock _count;
    AppPalette _p; bool _regex, _case, _word; readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(150) }; bool _jump; CancellationTokenSource? _stop; Hits? _hits; string _why = "";
    public event Action<string>? Message; public event Action? Closed; public bool IsOpen => IsVisible;
    /// <summary>The Mac's shared "find" text (⌘E puts the selection there).</summary>
    static string _last = "";

    public FindBar(AppWindow w, TextEditor ed, SearchHighlighter marks, MultiCaret multi)
    {
        _ed = ed; _marks = marks; _multi = multi; _p = w.P; IsVisible = false; BorderThickness = new Thickness(0, 0, 0, 1); Padding = new Thickness(10, 6);
        (_findFrame, _find) = NotesUi.Field(_p, "Find", mono: true); (var replaceFrame, _replace) = NotesUi.Field(_p, "Replace with", mono: true);
        _regexB = NotesUi.TextButton(_p, ".*", "Regular expression (⌥⌘R)", () => Option(ref _regex)); _caseB = NotesUi.TextButton(_p, "Aa", "Match case (⌥⌘C)", () => Option(ref _case)); _wordB = NotesUi.TextButton(_p, "W", "Whole word (⌥⌘W)", () => Option(ref _word));
        _count = Ui.Text("", 12.5, _p.SubText); _count.Margin = new Thickness(10, 0, 6, 0); _count.MinWidth = 72; _count.VerticalAlignment = VerticalAlignment.Center;
        StackPanel Row(params Control[] c) { var r = new StackPanel { Orientation = Orientation.Horizontal }; r.Children.AddRange(c); DockPanel.SetDock(r, Dock.Right); return r; } DockPanel Line(Control right, Control box) { var d = new DockPanel(); d.Children.Add(right); d.Children.Add(box); return d; }
        var first = Line(Row(_regexB, _caseB, _wordB, _count, w.IconButton("sf:chevron.up", "Previous match (⇧⌘G)", () => Find(false), 36), w.IconButton("sf:chevron.down", "Next match (⌘G)", () => Find(true), 36), NotesUi.TextButton(_p, "All", "Select all matches (⌥Return)", () => Go(SelectAll())), w.IconButton(Glyph.Close, "Close find (Esc)", Close, 36)), _findFrame);
        _replaceRow = Line(Row(NotesUi.TextButton(_p, "Replace", "Replace (Return)", () => Go(ReplaceOne())), NotesUi.TextButton(_p, "Replace All", "Replace all (⌥⌘Return)", () => Go(ReplaceAll()))), replaceFrame); _replaceRow.Margin = new Thickness(0, 6, 0, 0);
        var all = new StackPanel(); all.Children.Add(first); all.Children.Add(_replaceRow); Child = all; Recolor(_p);
        _soon.Tick += (_, _) => { _soon.Stop(); Go(Refresh(_jump)); }; _find.TextChanged += (_, _) => Soon(true); _ed.TextChanged += (_, _) => { if (IsOpen) Soon(false); }; _find.OnPreviewKeyDown(Keys); _replace.OnPreviewKeyDown(Keys); _ed.DocumentChanged += (_, _) => { _hits = null; if (IsOpen) Soon(false); };
    }
    static async void Go(Task t) { try { await t; } catch (OperationCanceledException) { } }
    void Soon(bool jump) { _jump = jump; _soon.Stop(); _soon.Start(); }
    void Option(ref bool which) { which = !which; Go(Refresh(false)); }

    void Keys(object? sender, KeyEventArgs e)
    {
        var m = e.KeyModifiers; bool enter = e.Key is Key.Enter; var meta = KeyModifiers.Meta | KeyModifiers.Alt; void Run(Action a) { e.Handled = true; a(); }
        if (enter && m == KeyModifiers.Alt) Run(() => Go(SelectAll())); else if (enter && m == meta) Run(() => Go(ReplaceAll())); else if (enter && sender == _replace && m == KeyModifiers.None) Run(() => Go(ReplaceOne())); else if (enter) Run(() => Find(!m.HasFlag(KeyModifiers.Shift)));
        else if (e.Key == Key.Escape) Run(Close); else if (m == meta && e.Key == Key.R) Run(() => Option(ref _regex)); else if (m == meta && e.Key == Key.C) Run(() => Option(ref _case)); else if (m == meta && e.Key == Key.W) Run(() => Option(ref _word));
    }

    /// <summary>Opens the bar (with the replace row for ⌥⌘F), starting from the selected text.</summary>
    public void Open(bool replace)
    {
        bool was = IsOpen; IsVisible = true; _replaceRow.IsVisible = replace; if (Selected() is { } s) _find.Text = _regex ? Regex.Escape(s) : s; else if (!was && string.IsNullOrEmpty(_find.Text)) _find.Text = _last; Go(Refresh(false));
        Dispatcher.UIThread.Post(() => { var box = replace && _find.Text?.Length > 0 ? _replace : _find; box.Focus(); box.SelectAll(); }, DispatcherPriority.Input);
    }
    string? Selected() { var s = _ed.TextArea.Selection; return s.IsEmpty || s.IsMultiline || s.Length > 1000 ? null : s.GetText(); }
    /// <summary>⌘E: the selected text is what ⌘G looks for.</summary>
    public void UseSelection() { if (Selected() is not { } s) { Message?.Invoke("Select some text first."); return; } _last = s; _find.Text = _regex ? Regex.Escape(s) : s; _hits = null; }
    public void Close() { IsVisible = false; _soon.Stop(); _stop?.Cancel(); _marks.Hits = null; _ed.TextArea.TextView.InvalidateLayer(_marks.Layer); _ed.TextArea.Focus(); Closed?.Invoke(); }
    public void Recolor(AppPalette p) { _p = p; Background = p.Bar; BorderBrush = p.Line; foreach (var b in this.GetVisualDescendants().OfType<GlassButton>()) b.SetForeground(p.Text); foreach (var t in new[] { _find, _replace }) { t.Foreground = t.CaretBrush = p.Text; if (t.Parent is Border f) { f.Background = p.Card; f.BorderBrush = p.Line; } } _count.Foreground = p.SubText; }

    /// <summary>Finds everything again (in the background) and shows how many there are; <paramref name="jump"/>: goes to the first from here.</summary>
    async Task Refresh(bool jump)
    {
        foreach (var (b, on) in new[] { (_regexB, _regex), (_caseB, _case), (_wordB, _word) }) { b.SetAccent(on); if (!on) { b.SetRest(Brushes.Transparent); b.SetForeground(_p.Text); } } _hits = null; var h = await Ensure(); if (!IsOpen) return;
        _findFrame.BorderBrush = _why.Length > 0 ? Skin.Danger : _find.IsFocused ? Skin.SubText : _p.Line; _findFrame.ToolTip = _why.Length > 0 ? _why : null; _marks.Hits = h; _ed.TextArea.TextView.InvalidateLayer(_marks.Layer);
        // Typing in the box jumps to the first match from where you are (Sublime's incremental find).
        if (jump && h is { Count: > 0 }) { var s = _ed.TextArea.Selection; int i = h.From(s.IsEmpty ? _ed.CaretOffset : s.SurroundingSegment.Offset); Show(h, i < h.Count ? i : 0); } Say(h);
    }
    /// <summary>The matches in the text as it is now.</summary>
    async Task<Hits?> Ensure()
    {
        if (_hits is { } old && old.Now(_ed.Document)) return old; _last = _find.Text ?? ""; var re = Finder.Pattern(_last, _regex, _case, _word, out var why); _why = why ?? ""; if (re is null) { _hits = null; return null; }
        _stop?.Cancel(); var c = _stop = new(); var d = _ed.Document; var s = d.CreateSnapshot(); if (s.TextLength > NotesTab.Big) _count.Text = "Searching…"; var h = await Task.Run(() => Finder.Find(s, re, c.Token)); c.Token.ThrowIfCancellationRequested(); if (_ed.Document != d) return null; return _hits = h;
    }
    void Say(Hits? h)
    {
        if (h is null) { _count.Text = _why.Length > 0 ? "Not valid" : ""; return; } var s = _ed.TextArea.Selection; int now = -1; if (!s.IsEmpty && h.Now(_ed.Document)) { int i = h.From(s.SurroundingSegment.Offset); if (i < h.Count && h[i].At == s.SurroundingSegment.Offset) now = i; }
        var n = h.Count.ToString("N0") + (h.Capped || h.Slow && h.Count > 0 ? "+" : ""); _count.Text = h.Slow && h.Count == 0 ? "Too slow" : h.Count == 0 ? "No results" : now >= 0 ? $"{now + 1:N0} of {n}" : h.Count == 1 ? "1 match" : n + " matches";
    }
    void Show(Hits h, int i) { var (at, n) = h[i]; _multi.Clear(); _ed.Select(at, n); var p = _ed.Document.GetLocation(at); _ed.ScrollTo(p.Line, p.Column); _ed.TextArea.Caret.BringCaretToView(); }

    /// <summary>Next (or previous) match after the selection, wrapping round.</summary>
    public void Find(bool forward) => Go(FindNow(forward));
    async Task FindNow(bool forward)
    {
        if (string.IsNullOrEmpty(_find.Text)) { if (_last.Length > 0) _find.Text = _last; else { Open(false); return; } } if (await Ensure() is not { } h) { Say(null); return; } if (h.Count == 0) { Say(h); if (!IsOpen) Message?.Invoke(h.Slow ? "The search took too long." : "No results"); return; }
        var s = _ed.TextArea.Selection; int from = s.IsEmpty ? _ed.CaretOffset : forward ? s.SurroundingSegment.EndOffset : s.SurroundingSegment.Offset; int i = h.From(from); i = forward ? i < h.Count ? i : 0 : i > 0 ? i - 1 : h.Count - 1; Show(h, i); Say(h);
    }
    async Task ReplaceOne()
    {
        if (await Ensure() is not { Count: > 0 } h || _ed.IsReadOnly) return; var s = _ed.TextArea.Selection;
        if (!s.IsEmpty) { var g = s.SurroundingSegment; int i = h.From(g.Offset); if (i < h.Count && h[i] == (g.Offset, g.Length)) { string with; try { with = _regex ? h.Pattern.Match(h.Text, g.Offset).Result(_replace.Text ?? "") : _replace.Text ?? ""; } catch (RegexMatchTimeoutException) { Message?.Invoke("The search took too long."); return; } _ed.Document.Replace(g.Offset, g.Length, with); _ed.CaretOffset = g.Offset + with.Length; _ed.TextArea.ClearSelection(); } }
        await FindNow(true);
    }
    async Task ReplaceAll()
    {
        if (await Ensure() is not { } h || _ed.IsReadOnly) return; if (h.Slow) { Message?.Invoke("The search took too long: nothing was replaced."); return; } if (h.Count == 0) { Message?.Invoke("Nothing to replace."); return; } if (h.Capped) { Message?.Invoke($"More than {Hits.Most:N0} matches: replace them in parts."); return; }
        var d = _ed.Document; var with = _replace.Text ?? ""; bool regex = _regex; _stop?.Cancel(); var c = _stop = new(); (int At, int Length, string With) r; try { r = await Task.Run(() => Finder.Replace(h, with, regex, c.Token)); } catch (RegexMatchTimeoutException) { Message?.Invoke("The search took too long: nothing was replaced."); return; }
        if (_ed.Document != d || !h.Now(d)) { Message?.Invoke("The text changed meanwhile: nothing was replaced."); return; } int caret = _ed.CaretOffset; _multi.Clear(); _ed.TextArea.ClearSelection(); d.Replace(r.At, r.Length, r.With); _ed.CaretOffset = Math.Min(caret, d.TextLength); Message?.Invoke(h.Count == 1 ? "Replaced 1 match" : $"Replaced {h.Count:N0} matches"); await Refresh(false);
    }
    async Task SelectAll() { if (await Ensure() is not { Count: > 0 } h) return; int n = Math.Min(h.Count, MultiCaret.Most); _multi.SetSelections(Enumerable.Range(0, n).Select(i => (h[i].At, h[i].At + h[i].Length)).ToList()); Close(); Message?.Invoke(n == 1 ? "1 selection" : n < h.Count ? $"The first {n:N0} of {h.Count:N0} matches are selected" : $"{n:N0} selections"); }
}

/// <summary>One row in Goto Anything or the Command Palette.</summary>
sealed record QuickItem(string Glyph, string Title, string? Detail, string? Hint, Action<string> Run, string? MatchText = null);

/// <summary>
/// The quick panel at the top of the window, for Goto Anything (⌘P: files) and the Command Palette (⇧⌘P): type to filter,
/// ↑/↓ and Return (or a click) to pick, Esc to close.
/// </summary>
sealed class QuickPanel : Grid
{
    readonly Border _card; readonly TextBox _box; readonly StackPanel _list = new(); readonly ScrollViewer _scroll; readonly TextBlock _empty; AppPalette _p; Func<string, IReadOnlyList<QuickItem>>? _source; List<(QuickItem item, int[] pos)> _shown = new(); int _sel; bool _lineSuffix; IInputElement? _back;
    public bool IsOpen => IsVisible;

    public QuickPanel(AppPalette p)
    {
        _p = p; IsVisible = false; var dim = new Border { Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) }; dim.PointerPressed += (_, e) => { e.Handled = true; Close(); }; Children.Add(dim); var (frame, box) = NotesUi.Field(p, ""); _box = box; _box.FontSize = 16; frame.Margin = new Thickness(0, 0, 0, 8);
        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 440 }; _empty = Ui.Text("No matches", 14, p.SubText); _empty.Margin = new Thickness(12, 10); var stack = new StackPanel(); stack.Children.Add(frame); stack.Children.Add(_empty); stack.Children.Add(_scroll);
        _card = new Border { Child = stack, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(10), Width = 620, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 8, 16, 0), BoxShadow = BoxShadows.Parse("0 8 30 0 #59000000") }; Children.Add(_card);
        SizeChanged += (_, _) => { _card.Width = Math.Min(620, Math.Max(280, Bounds.Width - 32)); _scroll.MaxHeight = Math.Clamp(Bounds.Height - 100, 120, 440); }; _box.TextChanged += (_, _) => Fill(); _box.OnPreviewKeyDown(Keys); Recolor(p);
    }
    public void Recolor(AppPalette p) { _p = p; _card.Background = p.Card; _card.BorderBrush = p.Line; _box.Foreground = _box.CaretBrush = p.Text; _empty.Foreground = p.SubText; if (_box.Parent is Border f) { f.Background = p.Background; f.BorderBrush = p.Line; } }
    /// <summary>Shows the panel; <paramref name="source"/> gives the rows for what's typed.</summary>
    public void Show(string placeholder, Func<string, IReadOnlyList<QuickItem>> source, string initial = "", bool lineSuffix = false)
    {
        _source = null; _lineSuffix = lineSuffix; if (!IsOpen) _back = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement(); AutomationProperties.SetName(_box, placeholder); _box.PlaceholderText = placeholder; IsVisible = true; _box.Text = initial; _box.CaretIndex = initial.Length; _source = source; Fill(); Dispatcher.UIThread.Post(() => _box.Focus(), DispatcherPriority.Input);
    }
    public void Close() { if (!IsOpen) return; IsVisible = false; _list.Children.Clear(); _source = null; (_back as Control)?.Focus(); }

    void Fill()
    {
        if (_source is null) return; var q = _box.Text ?? ""; var items = _source(q); int colon = _lineSuffix ? q.LastIndexOf(':') : -1; if (colon >= 0) q = q[..colon]; // "name:42" looks for the name and goes to line 42
        _shown = FuzzyMatcher.Filter(items, q.Trim(), i => i.MatchText ?? i.Title, 60).Select(r => (r.item, TitlePositions(r.item, r.positions))).ToList(); _sel = 0; _list.Children.Clear(); for (int i = 0; i < _shown.Count; i++) _list.Children.Add(Row(i)); _empty.IsVisible = _shown.Count == 0; _scroll.ScrollToTop(); Highlight();
    }
    /// <summary>Match positions within the title (for files the match runs over the whole relative path).</summary>
    static int[] TitlePositions(QuickItem item, int[] pos) { if (item.MatchText is null) return pos; if (!item.MatchText.EndsWith(item.Title, StringComparison.Ordinal)) return []; int off = item.MatchText.Length - item.Title.Length; return pos.Where(p => p >= off).Select(p => p - off).ToArray(); }

    Control Row(int index)
    {
        var (item, pos) = _shown[index]; var dock = new DockPanel(); var icon = Ui.Icon(item.Glyph, 15, _p.SubText); icon.Width = 28; icon.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(icon, Dock.Left); dock.Children.Add(icon);
        if (item.Hint is not null) { var hint = Ui.Text(item.Hint, 12, _p.SubText); hint.Margin = new Thickness(12, 0, 4, 0); hint.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(hint, Dock.Right); dock.Children.Add(hint); }
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; texts.Children.Add(NotesUi.Highlighted(item.Title, pos, 14, _p.Text, _p.AccentInk)); if (item.Detail is not null) { var d = Ui.Text(item.Detail, 11.5, _p.SubText); d.TextTrimming = TextTrimming.CharacterEllipsis; texts.Children.Add(d); } dock.Children.Add(texts);
        var row = new Border { Child = dock, MinHeight = item.Detail is null ? 38 : 44, Padding = new Thickness(8, 3, 10, 3), CornerRadius = new CornerRadius(9), Background = Brushes.Transparent, Cursor = Cursors.Hand }; AutomationProperties.SetName(row, item.Title); row.PointerMoved += (_, _) => { if (_sel != index) { _sel = index; Highlight(false); } }; row.OnClick(() => { _sel = index; Accept(); }); return row;
    }
    void Highlight(bool show = true) { for (int i = 0; i < _list.Children.Count; i++) ((Border)_list.Children[i]).Background = i == _sel ? _p.CardHover : Brushes.Transparent; if (show && _sel >= 0 && _sel < _list.Children.Count) _list.Children[_sel].BringIntoView(); }
    void Keys(object? sender, KeyEventArgs e)
    {
        void To(int i) { e.Handled = true; if (_shown.Count > 0) { _sel = i; Highlight(); } } int n = _shown.Count; bool ctrl = e.KeyModifiers == KeyModifiers.Control;
        switch (e.Key) { case Key.Down: To(n == 0 ? 0 : (_sel + 1) % n); break; case Key.N when ctrl: goto case Key.Down; case Key.Up: To(n == 0 ? 0 : (_sel - 1 + n) % n); break; case Key.P when ctrl: goto case Key.Up; case Key.PageDown: To(Math.Min(n - 1, _sel + 8)); break; case Key.PageUp: To(Math.Max(0, _sel - 8)); break; case Key.Enter: e.Handled = true; Accept(); break; case Key.Escape: e.Handled = true; Close(); break; }
    }
    void Accept()
    {
        var q = _box.Text ?? ""; var item = _sel >= 0 && _sel < _shown.Count ? _shown[_sel].item : _source?.Invoke(q).FirstOrDefault(i => i.Title.StartsWith("Go to line", StringComparison.Ordinal)); if (item is null) return; Close(); item.Run(q);
    }
}

/// <summary>
/// The side bar: quick notes at the top, then the open folder as a tree (folders first, read when opened, in the background;
/// .git, node_modules, bin and obj are skipped). Click a file to open it; right-click or hold for more.
/// </summary>
sealed class SideBar : Border
{
    sealed class Node { public string Path = ""; public bool IsDir, Expanded, Reading; public int Depth, More; public List<Node>? Children; public string? Why; }
    enum Kind { Notes, Tags, Hint, Note, Locked, Shelf, Folder, NoFolder, Item, More, Results, Found, FoundIn, FoundLine }
    sealed record Line(Kind Kind, string Text, string Path, int Depth, string? Right, string? Chevron, string Icon, bool Active, Node? Node) { public string? Under { get; init; } public TextHit? Hit { get; init; } }

    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase) { ".git", ".hg", ".svn", "node_modules", "bin", "obj", ".vs", ".idea", "__pycache__", ".DS_Store" };
    readonly DockPanel _top = new(); readonly GlassTextBox _box = new("Search", fontSize: 13); readonly WrapPanel _how = new() { Margin = new Thickness(6, 0, 6, 4) }; readonly GlassButton _wipe; readonly Debouncer _soon = new(TimeSpan.FromMilliseconds(180)); CancellationTokenSource? _stop;
    bool _inFolder, _exact, _regex, _allTags, _more, _searching; string _tag = "", _query = "", _why = ""; List<TextHit>? _hits; Line? _drag; Border? _over;
    /// <summary>Files listed per folder; the rest is said, and found with ⌘P.</summary>
    const int Most = 1000;
    readonly NotesWindow _w; readonly ItemsControl _rows; Node? _root; List<Line> _lines = new(); bool _notesOpen = true; bool _later; AppPalette P => _w.P;
    public string? Folder => _root?.Path; public string? ActivePath { get; set; }

    public SideBar(NotesWindow w)
    {
        _w = w; _rows = new ItemsControl { ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()), ItemTemplate = new FuncDataTemplate<Line>((l, _) => l is null ? null : View(l), false) };
        var dock = new DockPanel(); _wipe = _w.IconButton(Glyph.Close, "Clear the search", () => { _box.Text = ""; _box.Box.Focus(); }, 36); _wipe.IsVisible = false; _box.Margin = new Thickness(2, 2, 6, 4); AutomationProperties.SetName(_box.Box, "Search notes"); var row = new Panel(); row.Children.Add(_box); _wipe.HorizontalAlignment = HorizontalAlignment.Right; _wipe.Margin = new Thickness(0, 0, 6, 2); row.Children.Add(_wipe);
        var top = new StackPanel(); top.Children.Add(row); top.Children.Add(_how); DockPanel.SetDock(top, Dock.Top); dock.Children.Add(top); dock.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Child = dock; Padding = new Thickness(6, 4, 0, 6); BorderThickness = new Thickness(0, 0, 1, 0); _box.Box.TextChanged += (_, _) => { _query = _box.Text.Trim(); _wipe.IsVisible = _box.Text.Length > 0; ShowHow(); if (_query.Length == 0) { _soon.Cancel(); Search(); } else _soon.Run(Search); };
        _box.Box.KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; _box.Text = ""; _w.FocusText(); } else if (e.Key is Key.Enter && _lines.FirstOrDefault(l => l.Kind is Kind.Found or Kind.FoundLine) is { } first) { e.Handled = true; Open(first); } };
        void Heard() { Rebuild(); _w.Go(_w.CountLinks()); } NoteLibrary.Changed += Heard; _w.Closed += (_, _) => { NoteLibrary.Changed -= Heard; _stop?.Cancel(); _soon.Cancel(); }; ShowHow();
    }
    /// <summary>The cursor goes to the search box (⇧⌘F: in the open folder, ⌥⌘P: in the notes).</summary>
    public void StartSearch(bool folder, string? text = null) { _inFolder = folder && _root is not null; if (text is { Length: > 0 and < 200 }) _box.Text = text; ShowHow(); _box.Box.Focus(); _box.Box.SelectAll(); if (_query.Length > 0) Search(); }
    public bool Searching => _query.Length > 0; internal string Tag_ => _tag;

    /// <summary>Where and how to search: only there while it makes a difference.</summary>
    void ShowHow()
    {
        _how.Children.Clear(); bool choice = _root is not null && (_query.Length > 0 || _inFolder); _how.IsVisible = choice || _query.Length > 0; _box.Box.PlaceholderText = _inFolder ? "Search in the folder's files" : "Search notes"; 
        GlassButton Chip(string text, string name, bool on, Action act) { var b = new GlassButton(null, text) { MinHeight = 36, MinWidth = 36, Padding = new Thickness(10, 0), Margin = new Thickness(0, 0, 4, 0) }; b.SetAccent(on); b.ToolTip = name; AutomationProperties.SetName(b, name); AutomationProperties.SetItemStatus(b, on ? "Selected" : ""); b.Click += act; _how.Children.Add(b); return b; }
        if (choice) { Chip("Notes", "Search in the notes", !_inFolder, () => { _inFolder = false; ShowHow(); Search(); }); Chip("Folder", "Search in the folder's files", _inFolder, () => { _inFolder = true; ShowHow(); Search(); }); if (_inFolder) { Chip("Aa", "Capital letters count", _exact, () => { _exact = !_exact; ShowHow(); Search(); }); Chip(".*", "Regular expression", _regex, () => { _regex = !_regex; ShowHow(); Search(); }); } }
        if (_query.Length > 0) Chip("Replace…", _inFolder ? "Replace in the folder's files" : "Replace in all notes", false, () => _w.Go(Replace()));
    }
    /// <summary>⇧⌘F with something to look for goes on to replacing it; without, says what comes first.</summary>
    public void ReplaceSoon() { if (_query.Length > 0) _w.Go(Replace()); else _w.Toast("Type what to look for, then click Replace…"); }
    async Task Replace()
    {
        IReadOnlyList<string> files; if (_inFolder && _root is { } r) files = await _w.FolderFiles(r.Path); else { await NoteLibrary.Refresh(); files = NoteLibrary.Notes.Where(n => !n.Locked).Select(n => n.Path).ToList(); }
        await _w.ReplaceEverywhere(files, _query, _inFolder && _exact, _inFolder && _regex, _inFolder ? "the folder" : "your notes");
    }
    void Search() => _w.Go(SearchNow());
    async Task SearchNow()
    {
        _stop?.Cancel(); if (_query.Length == 0) { _hits = null; _searching = false; Rebuild(); return; } var stop = _stop = new CancellationTokenSource(); _searching = true; Rebuild(); var open = _w.OpenText();
        try { if (_inFolder && _root is { } r) { var files = await _w.FolderFiles(r.Path); var (hits, more, why) = await NoteLibrary.SearchFiles(files, _query, _exact, _regex, open, stop.Token); if (_stop != stop) return; (_hits, _more, _why) = (hits, more, why ?? ""); } else { if (!NoteLibrary.Read) await NoteLibrary.Refresh(); var hits = await NoteLibrary.Search(_query, open, stop.Token); if (_stop != stop) return; (_hits, _more, _why) = (hits, false, ""); } _searching = false; Rebuild(); }
        catch (OperationCanceledException) { }
    }
    /// <summary>What a search found is looked for again after a note was saved or went away.</summary>
    public void Again() { if (_query.Length > 0) _soon.Run(Search); }

    public void Recolor() { Background = P.Card; BorderBrush = P.Line; _box.Box.Foreground = P.Text; _wipe.SetForeground(P.SubText); _lines = new(); Rebuild(); }
    public async Task SetFolder(string? path) { _root = path is null ? null : new Node { Path = path, IsDir = true, Expanded = true }; if (_root is null) _inFolder = false; ShowHow(); if (_root is not null) await Load(_root); else Rebuild(); }

    /// <summary>Re-reads the open folders (a file was added, renamed or deleted).</summary>
    public async Task Refresh() { var notes = NoteLibrary.Refresh(); if (_root is not null) await Reload(_root); await notes; Rebuild(); }
    static async Task Reload(Node n)
    {
        var open = (n.Children ?? []).Where(c => c.Expanded).ToDictionary(c => c.Path); var got = await Task.Run(() => Read(n)); (n.Children, n.More, n.Why) = got;
        for (int i = 0; i < got.List.Count; i++) if (open.TryGetValue(got.List[i].Path, out var o)) { got.List[i] = o; await Reload(o); }
    }
    async Task Load(Node n) { n.Reading = true; Rebuild(); var r = await Task.Run(() => Read(n)); (n.Children, n.More, n.Why) = r; n.Reading = false; Rebuild(); }
    static (List<Node> List, int More, string? Why) Read(Node n)
    {
        try
        {
            var all = new DirectoryInfo(n.Path).EnumerateFileSystemInfos().Where(f => !Skip.Contains(f.Name) && (f.Attributes & FileAttributes.Hidden) == 0).Take(50_000).Select(f => (f.Name, f.FullName, Dir: (f.Attributes & FileAttributes.Directory) != 0)).OrderBy(f => !f.Dir).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            return (all.Take(Most).Select(f => new Node { Path = f.FullName, IsDir = f.Dir, Depth = n.Depth + 1 }).ToList(), Math.Max(0, all.Count - Most), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ([], 0, "Can't be read: " + NoteFiles.Say(e)); }
    }

    /// <summary>Draws the list again, soon and only once (many things ask for it), and looks at the notes on the disk.</summary>
    public void Rebuild() { if (_later) return; _later = true; Dispatcher.UIThread.Post(() => { _later = false; Fill(); }, DispatcherPriority.Background); }
    /// <summary>A note was written, made or moved.</summary>
    public void NotesChanged() { _w.Go(NoteLibrary.Refresh()); Again(); }

    static string Day(DateTime t) => t.Date == DateTime.Today ? t.ToString("t") : t.Year == DateTime.Today.Year ? t.ToString("d MMM") : t.ToString("MMM yyyy");
    static IEnumerable<NoteInfo> Order(IEnumerable<NoteInfo> n) => S.NoteOrder switch { "title" => n.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase), "created" => n.OrderByDescending(x => { try { return File.GetCreationTimeUtc(x.Path); } catch (IOException) { return default; } }), _ => n.OrderByDescending(x => x.Edited) }; static NotesSettings S => NotesApp.Settings;
    internal static bool Pinned(string path) => S.Pinned.Contains(NotesStore.Rel(path));
    Line Of(NoteInfo n, int deep, string? under = null) => new(n.Locked ? Kind.Locked : Kind.Note, n.Title, n.Path, deep, Day(n.When), null, n.Locked ? Glyph.Lock : Pinned(n.Path) ? "sf:pin.fill" : "sf:note.text", n.Path == ActivePath, null) { Under = under };

    void Fill()
    {
        if (!NoteLibrary.Read) _w.Go(NoteLibrary.Refresh()); if (_query.Length > 0) { Found(); return; }
        var l = new List<Line> { new(Kind.Notes, "NOTES", "", 0, null, _notesOpen ? "sf:chevron.down" : "sf:chevron.right", "", false, null) };
        if (_notesOpen)
        {
            if (NotesStore.Gone is { } g) l.Add(new(Kind.Hint, $"“{System.IO.Path.GetFileName(g)}” isn't there right now, so these are the notes kept on this Mac. Connect it, or choose a folder in ⋯.", "", 0, null, null, "", false, null)); if (NoteLibrary.Trouble is { } why) l.Add(new(Kind.Hint, "The notes can't be read: " + why, "", 0, null, null, "", false, null));
            var notes = NoteLibrary.Notes; var tags = notes.SelectMany(n => n.Tags).GroupBy(t => t, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).ThenBy(x => x.Key, StringComparer.CurrentCultureIgnoreCase).Select(x => x.Key).ToList(); if (_tag.Length > 0 && !tags.Any(t => NoteLibrary.HasTag(t, _tag))) _tag = "";
            if (tags.Count > 0) l.Add(new(Kind.Tags, string.Join('\n', _allTags ? tags : tags.Take(8)), _tag, 0, tags.Count > 8 ? _allTags ? "fewer" : $"{tags.Count - 8} more" : null, null, "", false, null));
            if (NoteLibrary.Read && notes.Count == 0 && NoteLibrary.Folders.Count == 0) l.Add(new(Kind.Hint, "Click + for a quick note. Notes save themselves.", "", 0, null, null, "", false, null));
            if (_tag.Length > 0) foreach (var n in Order(notes.Where(n => n.Tags.Any(t => NoteLibrary.HasTag(t, _tag))))) l.Add(Of(n, 0, n.Folder.Length > 0 ? n.Folder.Replace("/", " › ") : null));
            else
            {
                foreach (var n in Order(notes.Where(n => Pinned(n.Path)))) l.Add(Of(n, 0)); var by = notes.Where(n => !Pinned(n.Path)).ToLookup(n => n.Folder);
                void Shelf(string folder, int deep)
                {
                    foreach (var f in NoteLibrary.Folders.Where(f => f.Length > folder.Length && (folder.Length == 0 ? !f.Contains('/') : f.StartsWith(folder + "/", StringComparison.Ordinal) && f.IndexOf('/', folder.Length + 1) < 0))) { bool open = S.OpenFolders.Contains(f); int count = notes.Count(n => n.Folder == f || n.Folder.StartsWith(f + "/", StringComparison.Ordinal)); l.Add(new(Kind.Shelf, System.IO.Path.GetFileName(f), f, deep, count.ToString(), open ? "sf:chevron.down" : "sf:chevron.right", Glyph.Folder, false, null)); if (open) { Shelf(f, deep + 1); if (!by[f].Any() && count == 0) l.Add(new(Kind.More, "Empty: drag a note here, or click +", f, deep + 1, null, null, "", false, null)); } }
                    foreach (var n in Order(by[folder])) l.Add(Of(n, deep));
                }
                Shelf("", 0);
            }
        }
        if (_root is null) l.Add(new(Kind.NoFolder, "Open a folder to see its files here, and to find them with ⌘P.", "", 0, null, null, "", false, null));
        else
        {
            l.Add(new(Kind.Folder, System.IO.Path.GetFileName(_root.Path.TrimEnd('/')).ToUpperInvariant(), _root.Path, 0, null, null, "", false, _root)); void Inside(Node n)
            {
                if (n.Reading) l.Add(new(Kind.More, "Reading… (macOS may ask you to allow it)", n.Path, n.Depth, null, null, "", false, null)); if (n.Why is { } w) l.Add(new(Kind.More, w, n.Path, n.Depth, null, null, "", false, null));
                foreach (var c in n.Children ?? []) { l.Add(new(Kind.Item, System.IO.Path.GetFileName(c.Path), c.Path, c.Depth - 1, null, c.IsDir ? c.Expanded ? "sf:chevron.down" : "sf:chevron.right" : null, c.IsDir ? Glyph.Folder : Glyph.Document, c.Path == ActivePath, c)); if (c.IsDir && c.Expanded) Inside(c); }
                if (n.More > 0) l.Add(new(Kind.More, $"and {n.More:N0} more", n.Path, n.Depth, null, null, "", false, null)); else if (n.Children is { Count: 0 } && n.Why is null) l.Add(new(Kind.More, "Empty", n.Path, n.Depth, null, null, "", false, null));
            }
            Inside(_root);
        }
        if (l.SequenceEqual(_lines)) return; _lines = l; _rows.ItemsSource = l;
    }

    void Found()
    {
        var l = new List<Line>(); var hits = _hits; string say = _searching && hits is null ? "Searching…" : _why.Length > 0 ? _why : hits is null or { Count: 0 } ? _inFolder ? "Nothing in the folder's files." : NoteLibrary.Notes.Any(n => n.Locked) ? "Nothing in your notes. (Locked notes aren't searched.)" : "Nothing in your notes." : _inFolder ? $"{hits.Count:N0}{(_more ? "+" : "")} {(hits.Count == 1 ? "line" : "lines")} in {hits.Select(h => h.Path).Distinct().Count():N0} {(hits.Select(h => h.Path).Distinct().Count() == 1 ? "file" : "files")}" : hits.Count == 1 ? "1 note" : $"{hits.Count:N0} notes"; l.Add(new(Kind.Results, say, "", 0, null, null, "", false, null));
        if (hits is not null) if (_inFolder) { string? file = null; foreach (var h in hits) { if (h.Path != file) l.Add(new(Kind.FoundIn, System.IO.Path.GetFileName(file = h.Path), h.Path, 0, null, null, Glyph.Document, h.Path == ActivePath, null)); l.Add(new(Kind.FoundLine, h.Text, h.Path, 0, h.Line.ToString("N0"), null, "", false, null) { Hit = h }); } }
        else { var by = NoteLibrary.Notes.ToDictionary(n => n.Path); foreach (var h in hits) if (by.TryGetValue(h.Path, out var n)) l.Add(Of(n, 0) with { Kind = Kind.Found, Hit = h, Under = h.Text }); }
        if (l.SequenceEqual(_lines)) return; _lines = l; _rows.ItemsSource = l;
    }
    void Open(Line l) => _w.Go(l.Hit is { } h ? _w.OpenAt(h, _query, _inFolder && _regex) : _w.OpenPath(l.Path));
    void Toggle(string folder) { if (!S.OpenFolders.Remove(folder)) S.OpenFolders.Add(folder); AppHost.Save(NotesApp.Info, S); foreach (var w in NotesApp.Windows) w.Side.Rebuild(); }

    Control View(Line l)
    {
        switch (l.Kind)
        {
            case Kind.Notes: { Control? more = null; var h = Header(l, () => { _notesOpen = !_notesOpen; Rebuild(); }, (Glyph.More, "Notes list: folders and order", () => _w.ShowMenu(ListMenu(), more)), ("sf:folder.badge.plus", "New folder for notes", () => _w.Go(NewShelf(""))), (Glyph.Add, "New note (⌥⌘N)", _w.NewNote)); more = h; return h; }
            case Kind.Tags: return TagRow(l);
            case Kind.Results: { var t = Ui.Text(l.Text, 12.5, P.SubText, wrap: true); t.Margin = new Thickness(10, 6, 10, 8); return t; }
            case Kind.FoundLine: return FoundLine(l);
            case Kind.Folder: return Header(l, null, (Glyph.Refresh, "Refresh the folder", () => _w.Go(Refresh())), (Glyph.Close, "Close folder", () => _w.Go(_w.SetFolder(null))));
            case Kind.Hint or Kind.More: { var t = Ui.Text(l.Text, 12.5, P.SubText, wrap: true); t.Margin = new Thickness(14 + l.Depth * 14, 6, 10, 8); return t; }
            case Kind.NoFolder: { var s = new StackPanel(); s.Children.Add(Header(l with { Text = "FOLDER" }, null)); var t = Ui.Text(l.Text, 12.5, P.SubText, wrap: true); t.Margin = new Thickness(14, 2, 10, 8); s.Children.Add(t); var b = new GlassButton("sf:folder", "Open Folder…") { Margin = new Thickness(10, 4, 10, 10), HorizontalAlignment = HorizontalAlignment.Left }; b.Click += () => _w.Go(_w.OpenFolderDialog()); s.Children.Add(b); return s; }
        }
        var row = Row(l); if (l.Kind is Kind.Note or Kind.Locked) Drags(row, l); row.OnClick(() => { if (_drag is not null) return; if (l.Kind == Kind.Shelf) Toggle(l.Path); else if (l.Node is { IsDir: true } n) { n.Expanded = !n.Expanded; if (n.Expanded && n.Children is null) _w.Go(Load(n)); else Rebuild(); } else Open(l); });
        row.OnRightClick(() => _w.ShowMenu(Menu(l), row, l.Text)); return row;
    }

    /// <summary>The tags as small buttons; the chosen one shows only its notes.</summary>
    Control TagRow(Line l)
    {
        var w = new WrapPanel { Margin = new Thickness(8, 2, 6, 6) }; void Chip(string text, string name, bool on, Action act) { var b = new GlassButton(null, text) { MinHeight = 36, Padding = new Thickness(10, 0), Margin = new Thickness(0, 0, 5, 5) }; b.SetAccent(on); AutomationProperties.SetName(b, name); AutomationProperties.SetItemStatus(b, on ? "Selected" : ""); b.Click += act; w.Children.Add(b); }
        foreach (var t in l.Text.Split('\n')) { bool on = t.Equals(_tag, StringComparison.OrdinalIgnoreCase); Chip("#" + t, (on ? "All notes, not only " : "Notes with ") + "#" + t, on, () => { _tag = on ? "" : t; Rebuild(); }); } if (l.Right is { } r) Chip(r, r == "fewer" ? "Fewer tags" : "All tags", false, () => { _allTags = !_allTags; Rebuild(); }); return w;
    }
    Border FoundLine(Line l)
    {
        var h = l.Hit!; var dock = new DockPanel { Margin = new Thickness(30, 0, 10, 0) }; var n = Ui.Text(l.Right!, 11.5, P.SubText); n.MinWidth = 26; n.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(n, Dock.Left); dock.Children.Add(n); var t = Marked(h, 12.5); t.VerticalAlignment = VerticalAlignment.Center; dock.Children.Add(t);
        var row = Hovers(new Border { Child = dock, MinHeight = 36, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 6, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand }); AutomationProperties.SetName(row, $"Line {h.Line}: {l.Text}"); row.OnClick(() => Open(l)); return row;
    }
    /// <summary>A line of text with what was looked for in bold.</summary>
    TextBlock Marked(TextHit h, double size)
    {
        var t = Ui.Text("", size, P.SubText); t.TextTrimming = TextTrimming.CharacterEllipsis; int a = Math.Clamp(h.At, 0, h.Text.Length), b = Math.Clamp(a + h.Length, a, h.Text.Length); t.Text = null; t.Inlines!.Add(new Run(h.Text[..a])); t.Inlines.Add(new Run(h.Text[a..b]) { FontWeight = FontWeight.Bold, Foreground = P.Text }); t.Inlines.Add(new Run(h.Text[b..])); return t;
    }
    Border Hovers(Border row) { row.PointerEntered += (_, _) => row.Background = P.CardHover; row.PointerExited += (_, _) => row.Background = Brushes.Transparent; return row; }

    /// <summary>A note is dragged onto a folder (or onto the NOTES line, out of its folder).</summary>
    void Drags(Border row, Line l)
    {
        Point? from = null; row.PointerPressed += (_, e) => { _drag = null; if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed && e.Pointer.Type == PointerType.Mouse) from = e.GetPosition(this); };
        Border? At(Point p) => (this.InputHitTest(p) as Visual)?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => c.Tag is Line { Kind: Kind.Shelf or Kind.Notes or Kind.Note or Kind.Locked }) switch { Border b => b, _ => null }; string Where(Line x) => x.Kind == Kind.Shelf ? x.Path : x.Kind == Kind.Notes ? "" : NoteLibrary.Notes.FirstOrDefault(n => n.Path == x.Path)?.Folder ?? "";
        void Light(Border? b) { if (_over == b) return; if (_over is { Tag: Line o }) _over.Background = o.Active ? P.CardHover : Brushes.Transparent; _over = b; if (b is not null) b.Background = P.CardHover; }
        row.PointerMoved += (_, e) => { if (from is not { } f) return; var p = e.GetPosition(this); if (_drag is null) { if (Math.Abs(p.Y - f.Y) + Math.Abs(p.X - f.X) < 10) return; _drag = l; e.Pointer.Capture(row); row.Opacity = 0.5; Cursor = Cursors.Hand; } Light(At(p) is { Tag: Line x } b && Where(x) != Where(l) ? b : null); };
        void End() { from = null; row.Opacity = 1; Light(null); Dispatcher.UIThread.Post(() => _drag = null); } row.PointerCaptureLost += (_, _) => { if (from is not null) End(); };
        row.AddHandler(PointerReleasedEvent, (_, e) => { if (_drag is null) { from = null; return; } var to = At(e.GetPosition(this)) is { Tag: Line x } && Where(x) != Where(l) ? Where(x) : null; e.Handled = true; e.Pointer.Capture(null); End(); if (to is not null) _w.Go(MoveNote(l.Path, to)); }, RoutingStrategies.Tunnel);
    }

    /// <summary>The ⋯ beside NOTES.</summary>
    List<MenuItemSpec> ListMenu()
    {
        MenuItemSpec Way(string text, string key) => new(S.NoteOrder == key ? Glyph.Check : "", text, () => { S.NoteOrder = key; AppHost.Save(NotesApp.Info, S); foreach (var w in NotesApp.Windows) w.Side.Rebuild(); }); return
        [
            Way("Last changed first", "edited"), Way("Newest first", "created"), Way("By title", "title"), new("-", "-", null), new("sf:square.and.arrow.down.on.square", "Bring in notes…", () => _w.Go(_w.ImportNotes())), new("sf:folder.badge.gearshape", "Where notes are kept…", () => _w.Go(_w.ChooseNotesFolder())), new("sf:photo.badge.exclamationmark", "Pictures no note uses…", () => _w.Go(_w.Unused())), new("sf:folder", "Show in Finder", () => Mac.Reveal(NotesStore.Folder)),
        ];
    }
    List<MenuItemSpec> ShelfMenu(string folder) =>
    [
        new(Glyph.Add, "New note here", () => _w.Go(_w.NewNoteIn(folder))), new("sf:folder.badge.plus", "New folder inside…", () => _w.Go(NewShelf(folder))), new(Glyph.Rename, "Rename…", () => _w.Go(RenameShelf(folder))), new("sf:folder", "Show in Finder", () => Mac.Reveal(System.IO.Path.Combine(NotesStore.Folder, folder))), new(Glyph.Delete, "Move to Trash", () => _w.Go(DropShelf(folder)), Danger: true),
    ];
    async Task NewShelf(string inside)
    {
        if (await Ask("New folder for notes", "Folder name", "") is not { } name) return; if (name.StartsWith('.') || name.Equals(NoteLibrary.Attachments, StringComparison.OrdinalIgnoreCase)) { _w.Toast("Notes can't use that name: choose another."); return; } var rel = inside.Length == 0 ? name : inside + "/" + name; var p = System.IO.Path.Combine(NotesStore.Folder, rel); if (Directory.Exists(p) || File.Exists(p)) { _w.Toast("There's already something with that name."); return; }
        try { await Task.Run(() => Directory.CreateDirectory(p)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _w.Toast("It couldn't be made: " + NoteFiles.Say(e)); return; } if (inside.Length > 0 && !S.OpenFolders.Contains(inside)) S.OpenFolders.Add(inside); if (!S.OpenFolders.Contains(rel)) S.OpenFolders.Add(rel); AppHost.Save(NotesApp.Info, S); await NoteLibrary.Refresh();
    }
    async Task RenameShelf(string folder)
    {
        var old = System.IO.Path.GetFileName(folder); if (await Ask("Rename the folder", "Folder name", old) is not { } name) return; var from = System.IO.Path.Combine(NotesStore.Folder, folder); var to = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(from)!, name); if (!old.Equals(name, StringComparison.OrdinalIgnoreCase) && (Directory.Exists(to) || File.Exists(to))) { _w.Toast("There's already something with that name."); return; }
        var rel = NotesStore.Rel(to); foreach (var w in NotesApp.Windows.ToList()) await w.SaveUnder(from); try { await Task.Run(() => Directory.Move(from, to)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _w.Toast("It couldn't be renamed: " + NoteFiles.Say(e)); return; } string New(string p) => p == folder ? rel : p.StartsWith(folder + "/", StringComparison.Ordinal) ? rel + p[folder.Length..] : p; S.Pinned = S.Pinned.Select(New).ToList(); S.OpenFolders = S.OpenFolders.Select(New).ToList(); AppHost.Save(NotesApp.Info, S); _w.OnRenamed(from, to); await NoteLibrary.Refresh();
    }
    async Task DropShelf(string folder)
    {
        var p = System.IO.Path.Combine(NotesStore.Folder, folder); int n = NoteLibrary.Notes.Count(x => x.Path.StartsWith(p + "/", StringComparison.Ordinal)); if (!await _w.AskSure($"Move “{System.IO.Path.GetFileName(folder)}” to the Trash?", n == 0 ? "The folder has no notes. You can get it back from the Trash." : (n == 1 ? "The note" : $"The {n} notes") + " inside go too. You can get everything back from the Trash.", "Move to Trash")) return;
        foreach (var w in NotesApp.Windows.ToList()) await w.SaveUnder(p); if (!await Task.Run(() => Mac.Trash(p, out _))) { _w.Toast("It couldn't be moved to the Trash."); return; } S.OpenFolders.RemoveAll(f => f == folder || f.StartsWith(folder + "/", StringComparison.Ordinal)); S.Pinned.RemoveAll(f => f.StartsWith(folder + "/", StringComparison.Ordinal)); AppHost.Save(NotesApp.Info, S); foreach (var w in NotesApp.Windows.ToList()) w.DropUnder(p); await NoteLibrary.Refresh();
    }
    internal async Task PickFolder(string note)
    {
        var all = NoteLibrary.Folders; var now = NoteLibrary.Notes.FirstOrDefault(n => n.Path == note)?.Folder ?? ""; var o = new List<(string, string)> { (now == "" ? Glyph.Check : "sf:note.text", "Notes (in no folder)") }; o.AddRange(all.Select(f => (f == now ? Glyph.Check : Glyph.Folder, f.Replace("/", " › ")))); o.Add(("sf:folder.badge.plus", "New folder…")); int i = await _w.Choose("Move to a folder", o); if (i < 0) return; if (i == o.Count - 1) { var before = NoteLibrary.Folders.ToList(); await NewShelf(""); if (NoteLibrary.Folders.Except(before).FirstOrDefault() is { } made) await MoveNote(note, made); return; } await MoveNote(note, i == 0 ? "" : all[i - 1]);
    }
    /// <summary>The file moves into the folder, its pictures with it.</summary>
    internal async Task MoveNote(string note, string folder)
    {
        var dir = folder.Length == 0 ? NotesStore.Folder : System.IO.Path.Combine(NotesStore.Folder, folder); if (System.IO.Path.GetDirectoryName(note) == dir) return; foreach (var w in NotesApp.Windows.ToList()) await w.SaveUnder(note); bool pin = Pinned(note); string to;
        try { to = await Task.Run(() => { var p = NoteLibrary.Free(dir, System.IO.Path.GetFileName(note)); NotePictures.Follow(note, dir); File.Move(note, p); return p; }); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _w.Toast("It couldn't be moved: " + NoteFiles.Say(e)); return; }
        if (pin) { S.Pinned.Remove(NotesStore.Rel(note)); S.Pinned.Add(NotesStore.Rel(to)); } if (folder.Length > 0 && !S.OpenFolders.Contains(folder)) S.OpenFolders.Add(folder); AppHost.Save(NotesApp.Info, S); _w.OnRenamed(note, to); await NoteLibrary.Refresh(); _w.Toast(folder.Length == 0 ? "Moved out of the folder" : $"Moved to {folder.Replace("/", " › ")}", "Undo", () => _w.Go(MoveNote(to, System.IO.Path.GetDirectoryName(note) == NotesStore.Folder ? "" : NotesStore.Rel(System.IO.Path.GetDirectoryName(note)!))));
    }
    internal void Pin(string note) { var r = NotesStore.Rel(note); if (!S.Pinned.Remove(r)) S.Pinned.Add(r); AppHost.Save(NotesApp.Info, S); foreach (var w in NotesApp.Windows) w.Side.Rebuild(); }
    /// <summary>What can be done with a note: from its row and from the ⋯ menu.</summary>
    internal List<MenuItemSpec> NoteMenu(string p, bool locked)
    {
        List<MenuItemSpec> m = [new(locked ? Glyph.Lock : Glyph.Open, locked ? "Unlock and open" : "Open", () => _w.Go(_w.OpenPath(p)))]; if (!locked) m.Add(new("sf:rectangle.split.2x1", "Open beside", () => _w.Go(_w.OpenBeside(p))));
        m.AddRange([new(Pinned(p) ? "sf:pin.slash" : "sf:pin", Pinned(p) ? "Unpin" : "Pin to the top", () => Pin(p)), new(Glyph.Folder, "Move to a folder…", () => _w.Go(PickFolder(p)))]); if (!locked) m.AddRange([new("sf:plus.square.on.square", "Duplicate", () => _w.Go(_w.DuplicateNote(p))), new(Glyph.Copy, "Copy text", () => _w.Go(_w.CopyFile(p))), new("sf:square.and.arrow.up", "Share…", () => _w.ShareFile(p))]);
        m.AddRange([new("sf:folder", "Show in Finder", () => Mac.Reveal(p)), new(Glyph.Delete, "Move to Trash", () => _w.Go(_w.DeleteNote(p)), Danger: true)]); return m;
    }
    List<MenuItemSpec> Menu(Line l)
    {
        var p = l.Path; if (l.Kind == Kind.Shelf) return ShelfMenu(p); if (l.Kind is Kind.Locked or Kind.Note or Kind.Found) return NoteMenu(p, l.Kind == Kind.Locked); if (l.Kind == Kind.FoundIn) return [new(Glyph.Open, "Open", () => _w.Go(_w.OpenPath(p))), new("sf:rectangle.split.2x1", "Open beside", () => _w.Go(_w.OpenBeside(p))), new("sf:folder", "Show in Finder", () => Mac.Reveal(p))];
        var n = l.Node!; var dir = n.IsDir ? p : System.IO.Path.GetDirectoryName(p)!; var m = new List<MenuItemSpec>(); if (!n.IsDir) m.AddRange([new(Glyph.Open, "Open", () => _w.Go(_w.OpenPath(p))), new("sf:rectangle.split.2x1", "Open beside", () => _w.Go(_w.OpenBeside(p)))]);
        m.AddRange([new(Glyph.Add, "New file here…", () => _w.Go(Make(dir, false))), new("sf:folder.badge.plus", "New folder here…", () => _w.Go(Make(dir, true))), new(Glyph.Rename, "Rename…", () => _w.Go(Rename(n))), new(Glyph.Copy, "Copy path", () => _w.Copy(p)), new("sf:folder", "Show in Finder", () => Mac.Reveal(p)), new(Glyph.Delete, "Move to Trash", () => _w.Go(Delete(n)), Danger: true)]); return m;
    }

    /// <summary>A plain name for a file: no path, nothing hidden by accident.</summary>
    static bool GoodName(string? n) => !string.IsNullOrWhiteSpace(n) && n.IndexOfAny(['/', ':', '\0']) < 0 && n is not ("." or "..") && System.Text.Encoding.UTF8.GetByteCount(n) <= 250;
    async Task<string?> Ask(string title, string label, string now) { var n = (await _w.AskName(title, label, now))?.Trim(); if (n is null || n == now || n.Length == 0) return null; if (GoodName(n)) return n; _w.Toast("A name can't have / or : in it."); return null; }
    async Task Make(string dir, bool folder)
    {
        if (await Ask(folder ? "New folder" : "New file", folder ? "Folder name" : "File name", "") is not { } name) return; var p = System.IO.Path.Combine(dir, name); if (File.Exists(p) || Directory.Exists(p)) { _w.Toast("There's already something with that name."); return; }
        try { await Task.Run(() => { if (folder) Directory.CreateDirectory(p); else using (new FileStream(p, FileMode.CreateNew)) { } }); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _w.Toast("It couldn't be made: " + NoteFiles.Say(e)); return; } await Refresh(); if (!folder) await _w.OpenPath(p);
    }
    async Task Rename(Node n)
    {
        var old = System.IO.Path.GetFileName(n.Path); if (await Ask("Rename", "New name", old) is not { } name) return; var to = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(n.Path)!, name); bool sameFile = string.Equals(old, name, StringComparison.OrdinalIgnoreCase);
        if (!sameFile && (File.Exists(to) || Directory.Exists(to))) { _w.Toast("There's already something with that name."); return; }
        try { await Task.Run(() => { if (n.IsDir) Directory.Move(n.Path, to); else File.Move(n.Path, to); }); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _w.Toast("It couldn't be renamed: " + NoteFiles.Say(e)); return; } _w.OnRenamed(n.Path, to); await Refresh();
    }
    async Task Delete(Node n)
    {
        if (!await _w.AskSure($"Move “{System.IO.Path.GetFileName(n.Path)}” to the Trash?", "You can get it back from there.", "Move to Trash")) return; if (!await Task.Run(() => Mac.Trash(n.Path, out _))) _w.Toast("It couldn't be moved to the Trash."); await Refresh();
    }

    Control Header(Line l, Action? toggle, params (string glyph, string name, Action act)[] buttons)
    {
        var dock = new DockPanel { Tag = l, Margin = new Thickness(0, 6, 4, 0), Background = Brushes.Transparent, MinHeight = 36 }; foreach (var (g, name, act) in buttons.Reverse()) { var b = _w.IconButton(g, name, act, 36); b.Margin = new Thickness(2, 0, 0, 0); b.SetForeground(P.SubText); DockPanel.SetDock(b, Dock.Right); dock.Children.Add(b); }
        var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }; if (l.Chevron is { } c) { var i = Ui.Icon(c, 9, P.SubText); i.Margin = new Thickness(0, 0, 6, 0); label.Children.Add(i); } label.Children.Add(Ui.Text(l.Text, 11.5, P.SubText, FontWeight.Bold)); dock.Children.Add(label);
        if (toggle is not null) { dock.Cursor = Cursors.Hand; dock.OnClick(toggle); AutomationProperties.SetName(dock, "Notes list"); } return dock;
    }
    Border Row(Line l)
    {
        var dock = new DockPanel(); Control I(string g, double size, double width) { var i = Ui.Icon(g, size, P.SubText); i.Width = width; i.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(i, Dock.Left); return i; } dock.Children.Add(I(l.Chevron ?? "", 9, 14)); dock.Children.Add(I(l.Icon, 14, 24));
        // What a right click offers has a button on the open note, and a folder has its +.
        if (l.Kind == Kind.Shelf) { var b = _w.IconButton(Glyph.More, "Folder " + l.Text, () => { }, 36); b.Click += () => _w.ShowMenu(ShelfMenu(l.Path), b, l.Text); b.SetForeground(P.SubText); DockPanel.SetDock(b, Dock.Right); dock.Children.Add(b); var plus = _w.IconButton(Glyph.Add, "New note in " + l.Text, () => _w.Go(_w.NewNoteIn(l.Path)), 36); plus.SetForeground(P.SubText); DockPanel.SetDock(plus, Dock.Right); dock.Children.Add(plus); }
        else if (l.Active && l.Kind != Kind.FoundIn) { var b = _w.IconButton(Glyph.More, "Actions for " + l.Text, () => { }, 36); b.Click += () => _w.ShowMenu(Menu(l), b, l.Text); b.SetForeground(P.SubText); DockPanel.SetDock(b, Dock.Right); dock.Children.Add(b); }
        if (l.Right is not null) { var r = Ui.Text(l.Right, 11.5, P.SubText); r.Margin = new Thickness(6, 0, 10, 0); r.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(r, Dock.Right); dock.Children.Add(r); } var name = Ui.Text(l.Text, 13.5, P.Text, l.Active ? FontWeight.SemiBold : FontWeight.Normal); name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(4, 0, 0, 0); if (l.Under is { } u) { var two = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5) }; two.Children.Add(name); var under = l.Hit is { } h ? Marked(h, 12) : Ui.Text(u, 12, P.SubText); under.TextTrimming = TextTrimming.CharacterEllipsis; under.Margin = new Thickness(4, 1, 0, 0); two.Children.Add(under); dock.Children.Add(two); } else dock.Children.Add(name);
        var row = new Border { Tag = l, Child = dock, MinHeight = 36, Padding = new Thickness(4 + l.Depth * 14, 0, 0, 0), Margin = new Thickness(0, 0, 6, 0), CornerRadius = new CornerRadius(8), Background = l.Active ? P.CardHover : Brushes.Transparent, Cursor = Cursors.Hand }; if (l.Kind != Kind.Locked) row.ToolTip = NotesWindow.Shorten(l.Path);
        AutomationProperties.SetName(row, l.Text); row.PointerEntered += (_, _) => { if (!l.Active) row.Background = P.CardHover; }; row.PointerExited += (_, _) => { if (!l.Active) row.Background = Brushes.Transparent; }; return row;
    }
}
