using System.Globalization;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;
using Arctolite.UI.Apps.Music;
using Avalonia.Media.TextFormatting;

namespace Arctolite.UI.Apps.Bible;

/// <summary>
/// The reader: a chapter as flowing paragraphs (or verse by verse, or two translations side by side), in one or more
/// columns. Clicking verses selects them; the bar that appears colours, notes, bookmarks, copies, shares as a picture,
/// compares translations or reads aloud from there.
/// </summary>
public sealed partial class BibleWindow
{
    /// <summary>The highlight colours (YouVersion-like): yellow, green, blue, pink, orange.</summary>
    internal static readonly string[] HighlightColors = { "#FFD60A", "#30D158", "#64D2FF", "#FF6FAE", "#FF9F0A" };
    static readonly string[] ColorNames = { "yellow", "green", "blue", "pink", "orange" };

    readonly Grid _readHost = new() { ClipToBounds = true };
    readonly ScrollViewer _scroll = Kit.Scroller(new StackPanel());
    readonly StackPanel _content = new();
    readonly TranslateTransform _slide = new();
    readonly Border _actionBar = new() { IsVisible = false, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 0, 12, 12), MaxWidth = 760 };
    readonly Grid _navButtons = new() { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, 14) };
    readonly Border _speakBar = new() { IsVisible = false, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
    readonly SortedSet<int> _selected = new();
    ScriptureSheet _sheet = null!;
    List<Verse> _verses = new(), _other = new();
    int? _scrollTo, _reading, _lastClicked;
    /// <summary>The selected words, when the selection is words rather than clicked verses.</summary>
    string? _textSelection;
    /// <summary>When the reader was opened from a reading plan: which plan, day and reading.</summary>
    (string PlanId, int Day, int Index)? _planContext;

    internal ScriptureSheet Sheet => _sheet; internal IReadOnlyCollection<int> SelectedNumbers => _selected; internal ScrollViewer PageScroll => _scroll; internal double RenderMs { get; private set; }

    void SetupReader()
    {
        _sheet = new ScriptureSheet(Style());
        _scroll.Content = _content;
        _content.RenderTransform = _slide;
        _readHost.Children.Add(_scroll);
        _readHost.Children.Add(_navButtons);
        _readHost.Children.Add(_speakBar);
        _readHost.Children.Add(_actionBar);
        // Column view: lay the chapter out again when the window changes enough to change its columns.
        _columnsTimer.Tick += (_, _) =>
        {
            _columnsTimer.Stop();
            if (_tab == 1 && ColumnKey() != _columnKey) RenderChapter(keepScroll: true);
        };
        _readHost.SizeChanged += (_, _) =>
        {
            _content.Margin = new Thickness(Side, 8, Side, _content.Margin.Bottom);
            if (_tab != 1 || ColumnKey() == _columnKey) return;
            if (_columnKey == (0, 0, 0)) RenderChapter(keepScroll: true); // the first time: the page now knows its size
            else { _columnsTimer.Stop(); _columnsTimer.Start(); }
        };
    }

    readonly DispatcherTimer _columnsTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    (int Columns, int W, int H) _columnKey = (0, 0, 0);
    /// <summary>The chapter shows two translations side by side (their columns need more room).</summary>
    bool _parallelShown;
    /// <summary>The margin beside the text: room for the round buttons, except in a narrow window.</summary>
    double Side => _readHost.Bounds.Width > 600 ? 64 : 24;

    /// <summary>What the column layout depends on (a new one lays the chapter out again).</summary>
    (int, int, int) ColumnKey()
    {
        double w = _readHost.Bounds.Width - 2 * Side, h = _readHost.Bounds.Height;
        if (w <= 0 || h <= 0) return (0, 0, 0);
        int n = BibleColumns.Count(S.Columns, w, h, S.FontSize, _parallelShown);
        return n <= 1 ? (1, 0, 0) : (n, (int)(w / 40), (int)(h / 40));
    }

    // ───────── the page ─────────

    FrameworkElement ReaderPage()
    {
        var t = BibleApp.Current;
        if (t is null) return NeedTranslation();
        if (BibleApp.Text(t.Id) is null) return Empty("\uE783", "This Bible can't be opened", $"The file of the {t.Name} is damaged. Remove it under Translations and download it again; your highlights and notes stay.", "Translations", () => Do(ManageTranslations()));
        AddAction(G.Book, "Books and chapters (⌘G)", () => Do(PickPassage()));
        Actions.Children.Add(BarButton(t.Abbreviation + (S.ParallelOn && BibleCatalog.Get(S.Parallel) is { } p2 && p2.Id != t.Id && BibleApp.IsInstalled(p2) ? " | " + p2.Abbreviation : ""), "Translation", () => Do(PickTranslation())));
        AddAction(G.FontSize, "Text settings", () => Do(ShowTextSettings()));
        AddAction("\uE89A", S.ParallelOn ? "Single translation" : "Side by side", ToggleParallel);
        AddAction(Speech.IsSpeaking(this) ? G.Stop : "\uE767", "Read aloud", () => { if (Speech.IsSpeaking(this)) Speech.StopIf(this); else Listen(null); });
        RenderChapter(); if (!X.Days.Contains(Today)) { X.Days.Add(Today); BibleApp.SaveExtras(quietly: true); }
        return _readHost;
    }

    void ToggleParallel()
    {
        if (!S.ParallelOn && (BibleCatalog.Get(S.Parallel) is not { } p || !BibleApp.IsInstalled(p) || p.Id == BibleApp.Current?.Id))
        {
            var other = BibleApp.Installed().FirstOrDefault(x => x.Id != BibleApp.Current?.Id);
            if (other is null) { Toast("Download a second translation to read side by side", "Translations", () => Do(ManageTranslations())); return; }
            S.Parallel = other.Id;
        }
        S.ParallelOn = !S.ParallelOn;
        BibleApp.Save();
        ShowTab(1);
    }

    IBrush RedBrush => new SolidColorBrush(P.IsLight ? Color.FromRgb(0xB8, 0x26, 0x1F) : Color.FromRgb(0xFF, 0x7A, 0x6E));
    /// <summary>The Mac's own selection blue, light or dark.</summary>
    IBrush SelectionColor => new SolidColorBrush(P.IsLight ? Color.FromRgb(0xB3, 0xD7, 0xFF) : Color.FromRgb(0x35, 0x57, 0x82));
    FontFamily ScriptureFont => Faces.FirstOrDefault(f => f.Key == S.Face) is { Family.Length: > 0 } f ? new FontFamily(f.Family) : S.Face == "sans" ? Skin.UiFont : new FontFamily(Faces[0].Family);
    ScriptureStyle Style() => new(FaceAt(S.FontSize), S.FontSize, Math.Round(S.FontSize * S.LineSpacing), S.VerseNumbers, S.RedLetters, P.Look == AppLook.Light ? P.Text : new SolidColorBrush(Color.FromRgb(0xE9, 0xE8, 0xE6)), P.SubText, RedBrush, P.AccentInk, SelectionColor, P.AccentInk, P.AccentInk);

    /// <summary>Draws the current chapter (in the current translation, and the second one side by side when that's on).</summary>
    void RenderChapter(bool keepScroll = false)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        double offset = keepScroll ? _scroll.Offset.Y : 0;
        _content.Children.Clear();
        var t = BibleApp.Current;
        var text = BibleApp.Text(t?.Id);
        if (t is null || text is null) return;
        int chapters = Math.Max(1, text.Chapters(S.Book));
        S.Chapter = Math.Clamp(S.Chapter, 1, chapters);
        var book = BibleBooks.Get(S.Book);
        _verses = text.Chapter(S.Book, S.Chapter);
        if (_verses.Count > 0) _selected.RemoveWhere(v => _verses.All(x => x.Number != v)); else _selected.Clear();
        if (!keepScroll) _lastClicked = null;
        TitleText.Text = book.Chapters == 1 ? book.Name : new BibleReference(S.Book, S.Chapter).ToString();
        SetSubtitle(t.Name);
        PrepareFills(); ReadFootnotes(text);
        _textSelection = null;
        _sheet = new ScriptureSheet(Style())
        {
            Selected = _selected, Scroll = _scroll, Fill = n => _reading == n ? _readingFill : _fills.GetValueOrDefault(n), Marks = MarksOf, Notes = NotesOf, NoteClicked = ShowFootnote,
            Clicked = ClickVerse, Menu = VerseMenu, TextChanged = OnTextSelected,
        };

        if (_planContext is { } pc && BiblePlans.Get(pc.PlanId) is { } plan) _content.Children.Add(PlanBanner(plan, pc));

        var head = new StackPanel { Margin = new Thickness(0, 10, 0, 18) };
        var bn = Text(book.Name.ToUpper(CultureInfo.CurrentCulture), 13, sub: true, weight: FontWeights.SemiBold);
        bn.HorizontalAlignment = HorizontalAlignment.Center;
        bn.LetterSpacing = 1.6;
        head.Children.Add(bn);
        if (chapters > 1)
        {
            var cn = Text(S.Chapter.ToString(CultureInfo.CurrentCulture), 60, weight: FontWeights.Light);
            Scripture(cn);
            cn.HorizontalAlignment = HorizontalAlignment.Center;
            head.Children.Add(cn);
        }
        _content.Children.Add(head);

        if (_verses.Count == 0)
        {
            var none = Text($"{t.Abbreviation} doesn't have {book.Name} {S.Chapter} (its books or chapters are different).", 16, sub: true, wrap: true);
            none.HorizontalAlignment = HorizontalAlignment.Center;
            none.TextAlignment = TextAlignment.Center;
            _content.Children.Add(none);
        }
        var second = S.ParallelOn && S.Parallel != t.Id ? BibleApp.Text(S.Parallel) : null;
        var st = second is null ? null : BibleCatalog.Get(S.Parallel);
        _other = second?.Chapter(S.Book, S.Chapter) ?? new();
        _parallelShown = st is not null;
        _columnKey = ColumnKey();
        // A comfortable line at any text size: about 65 to 75 letters.
        _content.MaxWidth = st is not null ? Math.Clamp(S.FontSize * 62, 760, 1400) : Math.Clamp(S.FontSize * 33, 560, 1100);
        if (_columnKey.Columns > 1 && _verses.Count > 0) RenderColumns(_columnKey.Columns, t, st);
        else if (st is not null) _content.Children.Add(Parallel(t, st, null));
        else _content.Children.Add(Flow(_verses));

        // The end of the chapter: on to the next.
        if (NextChapter(1) is { } n)
        {
            var b = Kit.Pill(P, Glyph.ChevronRight, new BibleReference(n.Book, n.Chapter).ToString(), AccentColor, () => MoveChapter(1));
            b.HorizontalAlignment = HorizontalAlignment.Center;
            b.Margin = new Thickness(0, 30, 0, 10);
            _content.Children.Add(b);
        }
        // The translation's licence under the chapter, for the downloaded ones only: an imported Bible is the reader's
        // own copy and needs no line about it under every chapter (the ESV's required notice is in its own sheet).
        if (!t.Imported)
        {
            var credit = Text($"{t.Name} ({t.Abbreviation}) · {t.License}" + (st is { Imported: false } ? $"\n{st.Name} ({st.Abbreviation}) · {st.License}" : ""), 12, sub: true, wrap: true);
            credit.HorizontalAlignment = HorizontalAlignment.Center;
            credit.TextAlignment = TextAlignment.Center;
            credit.Margin = new Thickness(0, 10, 0, 0);
            _content.Children.Add(credit);
        }

        BuildNavButtons();
        int? target = _scrollTo;
        _scrollTo = null;
        void Place()
        {
            _readHost.UpdateLayout();
            if (target is { } v && _sheet.Place(v, _content) is { } r) _scroll.ScrollToVerticalOffset(Math.Max(0, r.Y - 90));
            else _scroll.ScrollToVerticalOffset(offset);
            UpdateActionBar();
            RenderMs = watch.Elapsed.TotalMilliseconds;
        }
        if (_readHost.IsAttachedToVisualTree() && _readHost.Bounds.Width > 0) Place(); else { _scrollTo = target; Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { _scrollTo = null; Place(); }); }
        if (S.Book != _lastSaved.Book || S.Chapter != _lastSaved.Chapter) { _lastSaved = (S.Book, S.Chapter); BibleApp.Save(); }
    }

    (int Book, int Chapter) _lastSaved;

    // ───────── highlights and marks ─────────

    readonly Dictionary<int, IBrush> _fills = new(); IBrush _readingFill = Brushes.Transparent; HashSet<int> _noted = new(), _marked = new();

    void PrepareFills()
    {
        _fills.Clear(); var brushes = new Dictionary<string, IBrush>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in L.Highlights) if (h.Book == S.Book && h.Chapter == S.Chapter) { if (!brushes.TryGetValue(h.Color, out var b)) brushes[h.Color] = b = Calendar.TimeKit.Brush(h.Color, (byte)(P.IsLight ? 0x70 : 0x58)); _fills[h.Verse] = b; }
        _readingFill = new SolidColorBrush(P.IsLight ? Color.FromArgb(0x20, 0, 0, 0) : Color.FromArgb(0x30, 255, 255, 255));
        _noted = L.NotesFor(S.Book, S.Chapter).Select(n => n.Verse).ToHashSet(); _marked = L.Bookmarks.Where(b => b.Book == S.Book && b.Chapter == S.Chapter).Select(b => b.Verse).ToHashSet();
    }

    IEnumerable<string> MarksOf(Verse v) { if (_noted.Contains(v.Number)) yield return "\uE70B"; if (_marked.Contains(v.Number)) yield return "sf:bookmark.fill"; }

    /// <summary>Highlights, notes or bookmarks changed: colours are painted over; a new mark in the text lays it out again.</summary>
    void RefreshMarks()
    {
        var (n, m) = (_noted, _marked); PrepareFills();
        if (n.SetEquals(_noted) && m.SetEquals(_marked)) { _sheet.Repaint(); UpdateActionBar(); } else RenderChapter(keepScroll: true);
    }

    // ───────── laying out ─────────

    bool PerLine => S.VersePerLine || _verses.All(v => !v.Paragraph);

    /// <summary>Verses as flowing paragraphs (or one per line).</summary>
    StackPanel Flow(IEnumerable<Verse> verses)
    {
        bool perLine = PerLine; var s = new StackPanel(); var para = new List<Verse>();
        void Flush() { if (para.Count > 0) s.Children.Add(_sheet.Add(0, para, S.FontSize * (perLine ? 0.35 : 0.7))); para.Clear(); }
        foreach (var v in verses) { if (perLine || v.Paragraph) Flush(); para.Add(v); }
        Flush(); return s;
    }

    /// <summary>Two translations side by side, one row per verse number.</summary>
    StackPanel Parallel(BibleTranslation first, BibleTranslation second, IReadOnlyCollection<int>? only)
    {
        var s = new StackPanel(); Grid Row(Control? a, Control? b) { var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,28,*") }; if (a is not null) g.Children.Add(a); if (b is not null) { Grid.SetColumn(b, 2); g.Children.Add(b); } return g; }
        TextBlock Head(string text) { var h = Text(text, 13, sub: true, weight: FontWeights.SemiBold); h.Margin = new Thickness(0, 0, 0, 10); return h; }
        s.Children.Add(Row(Head(first.Abbreviation), Head(second.Abbreviation)));
        foreach (var n in ParallelNumbers().Where(n => only is null || only.Contains(n)))
        {
            Control? Side_(List<Verse> l, int stream) => l.FirstOrDefault(v => v.Number == n) is { } v ? _sheet.Add(stream, [v], S.FontSize * 0.5) : null;
            s.Children.Add(Row(Side_(_verses, 0), Side_(_other, 1)));
        }
        return s;
    }

    List<int> ParallelNumbers() => _verses.Select(v => v.Number).Union(_other.Select(v => v.Number)).OrderBy(n => n).ToList();

    /// <summary>
    /// Column view: the chapter in screen-high blocks of side-by-side columns (read down one, then the next, then the
    /// block below). Verses are placed by their measured height; a selection runs on from one column into the next.
    /// </summary>
    void RenderColumns(int columns, BibleTranslation t, BibleTranslation? second)
    {
        double avail = Math.Max(300, _readHost.Bounds.Width - 2 * Side), gap = BibleColumns.Gap, most = Math.Clamp(S.FontSize * 31, 520, 1000) * (second is null ? 1 : 1.75);
        double width = Math.Min(avail, columns * most + (columns - 1) * gap), colW = (width - (columns - 1) * gap) / columns, page = Math.Max(240, _readHost.Bounds.Height - 150);
        _content.MaxWidth = width; var face = _sheet.Style.Face; double lh = _sheet.Style.Line;
        double Measure(string text, double w) { if (text.Length == 0) return 0; using var l = new TextLayout(text, face, S.FontSize, Brushes.Black, TextAlignment.Left, TextWrapping.Wrap, null, null, FlowDirection.LeftToRight, Math.Max(40, w), double.PositiveInfinity, lh, 0, 0, null, null); return l.Height; }
        string Words(Verse v) => (S.VerseNumbers ? v.Number.ToString(CultureInfo.CurrentCulture) + " " : "") + v.Text + " ";

        var heights = new List<double>(); List<int> numbers;
        if (second is not null)
        {
            numbers = ParallelNumbers(); double half = (colW - 28) / 2; page -= S.FontSize + 24; // each column's translation names
            foreach (var n in numbers) heights.Add(new[] { _verses, _other }.Max(l => l.FirstOrDefault(v => v.Number == n) is { } v ? Measure(Words(v), half) : 0) + S.FontSize * 0.5);
        }
        else
        {
            numbers = _verses.Select(v => v.Number).ToList(); bool perLine = PerLine; var para = new List<Verse>();
            void Flush() { if (para.Count == 0) return; double h = Measure(string.Concat(para.Select(Words)), colW) + S.FontSize * (perLine ? 0.35 : 0.7); heights.AddRange(BibleColumns.ShareHeight(h, para.Select(v => Words(v).Length).ToList())); para.Clear(); }
            foreach (var v in _verses) { if (perLine || v.Paragraph && para.Count > 0) Flush(); para.Add(v); }
            Flush();
        }

        var blocks = BibleColumns.Split(heights, columns, page);
        for (int bi = 0; bi < blocks.Count; bi++)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, bi < blocks.Count - 1 ? 18 : 0) };
            for (int c = 0; c < columns; c++) { if (c > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); }
            for (int c = 0; c < blocks[bi].Count; c++)
            {
                var units = blocks[bi][c].Select(i => numbers[i]).ToHashSet(); var col = second is not null ? Parallel(t, second, units) : Flow(_verses.Where(v => units.Contains(v.Number))); Grid.SetColumn(col, c * 2); grid.Children.Add(col);
                if (c > 0) { var line = new Border { Width = 1, Background = P.Line, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 6), Opacity = 0.7 }; Grid.SetColumn(line, c * 2 - 1); grid.Children.Add(line); }
            }
            _content.Children.Add(grid);
            if (bi < blocks.Count - 1) _content.Children.Add(new Border { Height = 1, Background = P.Line, Opacity = 0.5, Margin = new Thickness(0, 0, 0, 22) });
        }
    }

    // ───────── selecting ─────────

    void ClickVerse(int n, bool shift)
    {
        _textSelection = null;
        if (shift && _lastClicked is { } from && _selected.Count > 0) { foreach (var v in _verses) if (v.Number >= Math.Min(from, n) && v.Number <= Math.Max(from, n)) _selected.Add(v.Number); }
        else if (!_selected.Remove(n)) { _selected.Add(n); _lastClicked = n; }
        _sheet.Repaint(); UpdateActionBar(); Reveal(n);
    }

    /// <summary>The bar must not lie over the verse just clicked.</summary>
    void Reveal(int n)
    {
        if (!_actionBar.IsVisible) return; _readHost.UpdateLayout();
        if (_sheet.Place(n, _scroll) is { } r && r.Bottom > _scroll.Bounds.Height - _actionBar.Bounds.Height - 24 && r.Height < _scroll.Bounds.Height / 2) _scroll.ScrollToVerticalOffset(_scroll.Offset.Y + r.Bottom - (_scroll.Bounds.Height - _actionBar.Bounds.Height - 24));
    }

    /// <summary>Words were selected (or let go): the bar works on the verses they're in.</summary>
    void OnTextSelected()
    {
        _selected.Clear(); _textSelection = _sheet.HasText && _sheet.Text is { Length: > 0 } t ? t : null;
        if (_textSelection is not null) foreach (var v in _sheet.TextVerses) _selected.Add(v);
        _sheet.Repaint(); UpdateActionBar();
    }

    void ClearSelection() { _textSelection = null; _sheet.ClearText(); _selected.Clear(); _sheet.Repaint(); UpdateActionBar(); }

    List<Verse> SelectedVerses() => _verses.Where(v => _selected.Contains(v.Number)).ToList();

    BibleReference? SelectedReference()
    {
        if (_selected.Count == 0) return null;
        int a = _selected.Min, b = _selected.Max;
        return new BibleReference(S.Book, S.Chapter, a, null, b != a ? b : null);
    }

    /// <summary>"John 3:16–18", and with gaps "John 3:16, 18–20": exactly what's selected.</summary>
    string SelectedLabel()
    {
        var runs = Runs(_selected.ToList()); if (runs.Count == 0) return ""; string R(List<int> r) => r.Count > 1 ? $"{r[0]}–{r[^1]}" : r[0].ToString(CultureInfo.InvariantCulture);
        return new BibleReference(S.Book, S.Chapter, runs[0][0], null, runs[0].Count > 1 ? runs[0][^1] : null) + string.Concat(runs.Skip(1).Select(r => ", " + R(r)));
    }

    /// <summary>What Copy and Share give: the selected words (or verses) and the reference with the translation.</summary>
    internal string? SelectionForSharing()
    {
        if (_selected.Count == 0) return null; var abbr = BibleApp.Current?.Abbreviation ?? "";
        if (_textSelection is { Length: > 0 } words) return $"{words}\n— {SelectedLabel()} ({(_sheet.Stream == 1 && BibleCatalog.Get(S.Parallel) is { } two ? two.Abbreviation : abbr)})";
        var verses = SelectedVerses(); if (verses.Count == 0) return null; var text = BibleLibrary.CopyText(verses, abbr, S.VerseNumbers);
        return text[..text.LastIndexOf("\n— ", StringComparison.Ordinal)] + $"\n— {SelectedLabel()} ({abbr})";
    }

    /// <summary>The menu on a verse (right click): on the selection when the verse is in it, else on that verse.</summary>
    void VerseMenu(int n)
    {
        if (!_selected.Contains(n)) { ClearSelection(); _selected.Add(n); _lastClicked = n; _sheet.Repaint(); UpdateActionBar(); }
        var items = new List<MenuItemSpec> { new(G.Copy, "Copy", () => Do(CopySelection()), Hint: "⌘C"), new(G.Share, "Share…", () => ShareText(_actionBar, SelectionForSharing() ?? "")), new("sf:printer", "Print…", () => Do(PrintPassage()), Hint: "⌘P"), new("", "-", null) };
        var now = _selected.Select(v => L.HighlightOf(S.Book, S.Chapter, v)?.Color).Distinct().ToList();
        for (int i = 0; i < HighlightColors.Length; i++) { var c = HighlightColors[i]; items.Add(new(now.Count == 1 && now[0] == c ? Glyph.Check : "sf:highlighter", "Highlight in " + ColorNames[i], () => Highlight(c))); }
        if (now.Any(c => c is not null)) items.Add(new("\uE894", "Remove highlight", () => Highlight(null)));
        items.Add(new("", "-", null)); items.Add(new("\uE70B", _noted.Contains(_selected.Min) ? "Edit note…" : "Add a note…", () => Do(EditNote()))); items.Add(new("\uE8A4", _selected.All(_marked.Contains) ? "Remove bookmark" : "Bookmark", ToggleBookmark));
        items.Add(new("", "-", null)); items.Add(new(G.Picture, "Make a picture…", () => Do(ShareImage(SelectedVerses(), SelectedReference()!)))); items.Add(new(G.Link, "Related passages…", () => Do(ShowRelated(_selected.ToList())))); items.Add(new("sf:brain", "Learn by heart", LearnSelection)); items.Add(new("\uE8F1", "Compare translations…", () => Do(Compare()))); items.Add(new("\uE767", "Read aloud from here", () => Listen(_selected.Min)));
        if (AskAI.Available) { items.Add(new("", "-", null)); items.Add(new(Glyph.Smart, "Ask Arctolite AI about this passage…", AskArctolite)); }
        ShowMenu(items, null, SelectedLabel());
    }

    /// <summary>Arctolite AI opens with the selected verses attached and a question in its box.</summary>
    void AskArctolite()
    {
        if (SelectionForSharing() is not { } text) return; var label = SelectedLabel();
        if (!AskAI.Ask(label, text, $"What does {label} mean?")) Toast("The passage couldn't be handed over.");
    }

    // ───────── the verse bar ─────────

    void UpdateActionBar()
    {
        bool show = _selected.Count > 0 && _tab == 1; _navButtons.IsVisible = !show; Toasts.Margin = new Thickness(0, 0, 0, show ? 190 : _tab == 1 ? 124 : 70); /* never over the bars */ _content.Margin = new Thickness(Side, 8, Side, show ? 210 : 100);
        if (_speakBar.Child is not null) _speakBar.IsVisible = !show && Speech.IsSpeaking(this);
        if (!show) { _actionBar.IsVisible = false; return; }
        var s = new StackPanel(); var top = new DockPanel { Margin = new Thickness(6, 0, 0, 8) };
        var close = IconButton(Glyph.Close, "Clear selection", ClearSelection, 36); DockPanel.SetDock(close, Dock.Right); top.Children.Add(close);
        var colors = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 4, 0) }; DockPanel.SetDock(colors, Dock.Right); top.Children.Add(colors);
        top.Children.Add(Text(SelectedLabel() + (_textSelection is { } sel ? " · “" + (sel.Length > 40 ? sel[..40].TrimEnd() + "…" : sel.Replace('\n', ' ')) + "”" : ""), 15, weight: FontWeights.SemiBold)); s.Children.Add(top);
        var current = _selected.Select(v => L.HighlightOf(S.Book, S.Chapter, v)?.Color).Distinct().ToList();
        for (int i = 0; i < HighlightColors.Length; i++)
        {
            var hex = HighlightColors[i]; bool on = current.Count == 1 && current[0] == hex;
            var dot = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 8, 0), Background = Calendar.TimeKit.Brush(hex), BorderBrush = P.Text, BorderThickness = new Thickness(on ? 2.5 : 0) };
            AutomationProperties.SetName(dot, "Highlight " + ColorNames[i]); dot.ToolTip = "Highlight in " + ColorNames[i]; Kit.Pressable(dot, () => Highlight(hex)); colors.Children.Add(dot);
        }
        if (current.Any(c => c is not null))
        {
            var none = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderBrush = P.SubText, BorderThickness = new Thickness(1.5), Background = Brushes.Transparent, Margin = new Thickness(0, 0, 8, 0), Child = Ui.Icon("sf:slash.circle", 12, P.SubText) };
            AutomationProperties.SetName(none, "Remove highlight"); none.ToolTip = "Remove highlight"; Kit.Pressable(none, () => Highlight(null)); colors.Children.Add(none);
        }

        var actions = new UniformGrid { Rows = 1 };
        void Act(string glyph, string text, Action<Control> act)
        {
            var st = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; st.Children.Add(Ui.Icon(glyph, 16, P.Text)); var t = Ui.Text(text, 11.5, P.SubText); t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 3, 0, 0); st.Children.Add(t);
            GlassButton b = null!; b = Calendar.TimeKit.Pressable(st, () => act(b), text); b.Height = 48; actions.Children.Add(b);
        }
        Act("\uE70B", "Note", x => Do(EditNote()));
        Act("\uE8A4", _selected.All(_marked.Contains) ? "Unmark" : "Bookmark", _ => ToggleBookmark());
        Act(G.Copy, "Copy", x => Do(CopySelection()));
        Act(G.Share, "Share", b => ShareText(b, SelectionForSharing() ?? ""));
        Act(G.Picture, "Picture", x => Do(ShareImage(SelectedVerses(), SelectedReference()!)));
        Act(G.Link, "Related", _ => Do(ShowRelated(_selected.ToList())));
        Act("sf:brain", "By heart", _ => LearnSelection());
        Act("\uE8F1", "Compare", x => Do(Compare()));
        Act("\uE767", "Listen", _ => Listen(_selected.Min));
        s.Children.Add(actions);

        _actionBar.Child = s;
        _actionBar.Background = P.Bar;
        _actionBar.CornerRadius = new CornerRadius(18);
        _actionBar.Padding = new Thickness(12, 10, 10, 6);
        _actionBar.BorderBrush = P.Line;
        _actionBar.BorderThickness = new Thickness(1);
        _actionBar.BoxShadow = Ui.Shadow(26, 6);
        if (!_actionBar.IsVisible) { _actionBar.Opacity = 0; Anim.FadeIn(_actionBar, 120); }
    }

    void Highlight(string? color)
    {
        L.SetHighlight(_selected.Select(v => (S.Book, S.Chapter, v)).ToList(), color);
        ClearSelection();
        BibleApp.SaveLibrary(); // redraws (LibraryChanged)
    }

    void ToggleBookmark()
    {
        bool allMarked = _selected.All(v => L.IsBookmarked(S.Book, S.Chapter, v));
        foreach (var v in _selected.ToList())
            if (allMarked == L.IsBookmarked(S.Book, S.Chapter, v)) L.ToggleBookmark(S.Book, S.Chapter, v);
        Toast(allMarked ? "Bookmark removed" : "Bookmarked");
        ClearSelection();
        BibleApp.SaveLibrary();
    }

    async Task CopySelection(bool keep = false)
    {
        if (SelectionForSharing() is not { } text) return;
        await CopyText(text);
        if (!keep) ClearSelection();
    }

    async Task EditNote()
    {
        var r = SelectedReference();
        if (r is null) return;
        var verses = SelectedVerses();
        var existing = L.Notes.FirstOrDefault(n => n.Book == r.Book && n.Chapter == r.Chapter && n.Verse == r.FirstVerse);
        var quote = _textSelection ?? string.Join(" ", verses.Select(v => v.Text));
        var result = await Sheets.Show<string?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(existing is null ? "Note on " + r : "Note on " + existing.Reference));
            var q = Ui.Text(quote.Length > 400 ? quote[..400] + "…" : quote, 14, Skin.SubText, wrap: true);
            q.FontStyle = FontStyles.Italic;
            q.Margin = new Thickness(0, 0, 0, 12);
            s.Children.Add(q);
            var box = new GlassTextBox("Write your note", existing?.Text ?? "", 16);
            box.Box.AcceptsReturn = true;
            box.Box.TextWrapping = TextWrapping.Wrap;
            box.Box.MinHeight = Room(160, 260);
            box.Box.MaxHeight = Room(320, 260);
            box.Box.VerticalContentAlignment = VerticalAlignment.Top;
            ScrollViewer.SetVerticalScrollBarVisibility(box.Box, ScrollBarVisibility.Auto);
            s.Children.Add(box);
            var buttons = new List<GlassButton>();
            if (existing is not null)
            {
                var del = new GlassButton(Glyph.Delete, "Delete", danger: true);
                del.Click += () => done("\u0000delete");
                buttons.Add(del);
            }
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            var save = new GlassButton(null, "Save", accent: true);
            save.Click += () => done(box.Text);
            buttons.Add(cancel);
            buttons.Add(save);
            s.Children.Add(SheetHost.Buttons(buttons.ToArray()));
            box.Loaded += (_, _) => { box.Box.Focus(); box.Box.CaretIndex = box.Text.Length; };
            return s;
        }, 600);
        if (result is null) return;
        if (result == "\u0000delete") { if (existing is not null) L.Notes.Remove(existing); Toast("Note deleted"); }
        else if (result.Trim().Length == 0) { if (existing is not null) L.Notes.Remove(existing); }
        else if (existing is not null) { existing.Text = result.Trim(); existing.Updated = DateTime.Now; }
        else L.Notes.Add(new VerseNote
        {
            Book = r.Book, Chapter = r.Chapter, Verse = r.FirstVerse, EndVerse = r.EndVerse, Text = result.Trim(),
            Quote = quote, Translation = BibleApp.Current?.Id ?? "",
        });
        ClearSelection();
        BibleApp.SaveLibrary();
    }

    /// <summary>The selected verses in every downloaded translation.</summary>
    async Task Compare()
    {
        var r = SelectedReference();
        if (r is null) return;
        await Sheets.Show<bool>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Compare " + r));
            var list = new StackPanel();
            foreach (var t in BibleApp.Installed())
            {
                var text = BibleApp.Text(t.Id);
                var verses = text?.Passage(r) ?? new List<Verse>();
                var head = Ui.Text($"{t.Abbreviation} · {t.Name}", 13, Skin.SubText, FontWeights.SemiBold);
                head.Margin = new Thickness(0, 6, 0, 4);
                list.Children.Add(head);
                var body = Ui.Text(verses.Count == 0 ? "(not in this translation)" : string.Join(" ", verses.Select(v => (verses.Count > 1 ? v.Number + " " : "") + v.Text)), 16, Skin.Text, wrap: true);
                Scripture(body); body.LineHeight = 24;
                body.Margin = new Thickness(0, 0, 0, 10);
                list.Children.Add(body);
            }
            s.Children.Add(Calendar.TimeKit.Scroll(list, Room(520, 150)));
            var more = new GlassButton(G.Import, "More translations");
            more.Click += () => { done(true); Do(ManageTranslations()); };
            var ok = new GlassButton(null, "Done", accent: true);
            ok.Click += () => done(true);
            s.Children.Add(SheetHost.Buttons(more, ok));
            return s;
        }, 640);
    }

    // ───────── changing chapter ─────────

    /// <summary>The chapter <paramref name="dir"/> away (across books), or null past Genesis 1 or Revelation 22.</summary>
    (int Book, int Chapter)? NextChapter(int dir)
    {
        var text = BibleApp.Text(BibleApp.Current?.Id);
        int Chapters(int b) => text is null ? BibleBooks.Get(b).Chapters : Math.Max(1, text.Chapters(b));
        int book = S.Book, chapter = S.Chapter + dir;
        if (chapter < 1)
        {
            if (book == 1) return null;
            book--;
            chapter = Chapters(book);
        }
        else if (chapter > Chapters(book))
        {
            if (book == 66) return null;
            book++;
            chapter = 1;
        }
        return (book, chapter);
    }

    void MoveChapter(int dir)
    {
        if (NextChapter(dir) is not { } to) { Anim.To(_slide, TranslateTransform.XProperty, 0, 260, Anim.Spring, from: -dir * 24); return; }
        Speech.StopIf(this);
        (S.Book, S.Chapter) = to;
        _selected.Clear();
        if (_planContext is { } pc && BiblePlans.Get(pc.PlanId) is { } plan)
        {
            // Still in the day's reading: follow along (which of its passages this is); wandered off: no banner.
            int idx = plan.Days[pc.Day - 1].Readings.ToList().FindIndex(r => r.Book == to.Book && to.Chapter >= r.Chapter && to.Chapter <= r.LastChapter);
            _planContext = idx >= 0 ? (pc.PlanId, pc.Day, idx) : null;
        }
        RenderChapter();
        if (Anim.Reduced || !Anim.Enabled) return;
        Anim.To(_slide, TranslateTransform.XProperty, 0, 220, Anim.EaseOut, from: dir * 40);
        _content.Opacity = 0.2;
        Anim.Fade(_content, 1, 180);
    }

    /// <summary>Round ‹ › buttons at the bottom corners (hidden while verses are selected).</summary>
    void BuildNavButtons()
    {
        _navButtons.Children.Clear();
        GlassButton Round(string glyph, string name, int dir, HorizontalAlignment side)
        {
            var b = new GlassButton(glyph, null, circle: true, glyphSize: 16) { Width = 42, Height = 42, HorizontalAlignment = side };
            b.SetRest(P.Bar);
            b.SetForeground(P.Text);
            b.BorderBrush = P.Line;
            b.BorderThickness = new Thickness(1);
            AutomationProperties.SetName(b, name);
            b.ToolTip = name + (dir < 0 ? " (←)" : " (→)");
            b.Click += () => MoveChapter(dir);
            return b;
        }
        if (NextChapter(-1) is not null) _navButtons.Children.Add(Round(Glyph.ChevronLeft, "Previous chapter", -1, HorizontalAlignment.Left));
        if (NextChapter(1) is not null) _navButtons.Children.Add(Round(Glyph.ChevronRight, "Next chapter", 1, HorizontalAlignment.Right));
    }

    // ───────── pickers ─────────

    /// <summary>A typed passage; a book name with a slip in it ("Jhon 3:16", "Galatains 5") finds the book it's nearest to.</summary>
    internal static BibleReference? Passage(string text)
    {
        if (BibleReference.Parse(text) is { } r) return r;
        var m = System.Text.RegularExpressions.Regex.Match(text.Trim().ToLowerInvariant(), @"^((?:[123]\s*)?[a-z][a-z\s]{3,}?)\s*(\d.*)?$"); if (!m.Success) return null; var name = m.Groups[1].Value.Replace(" ", ""); if (BibleReference.FindBook(m.Groups[1].Value) is not null) return null;
        var near = BibleBooks.All.Select(b => (Book: b, D: Distance(name, b.Name.ToLowerInvariant().Replace(" ", "")))).OrderBy(x => x.D).Take(2).ToList();
        return near[0].D <= (name.Length > 6 ? 2 : 1) && near[1].D > near[0].D ? BibleReference.Parse(near[0].Book.Name + " " + m.Groups[2].Value) : null;
        // Letters added, left out, changed or swapped.
        static int Distance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1]; for (int i = 0; i <= a.Length; i++) d[i, 0] = i; for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++) for (int j = 1; j <= b.Length; j++) { int c = a[i - 1] == b[j - 1] ? 0 : 1; d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + c); if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1); }
            return d[a.Length, b.Length];
        }
    }

    /// <summary>Why a typed passage can't be opened: a chapter or verse that doesn't exist, or not a passage at all.</summary>
    internal static string Why(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text.Trim(), @"^(.*?[a-zA-Z.])\s*(\d+)(?:\s*[:.]\s*(\d+))?"); if (!m.Success || (BibleReference.FindBook(m.Groups[1].Value) ?? Passage(m.Groups[1].Value)?.BookInfo) is not { } b || !int.TryParse(m.Groups[2].Value, out int c)) return "Not a passage yet";
        if (b.Chapters == 1 && !m.Groups[3].Success) return $"{b.Name} has {b.Verses(1)} verses"; if (c < 1 || c > b.Chapters) return $"{b.Name} has {b.Chapters} chapter{(b.Chapters == 1 ? "" : "s")}";
        return m.Groups[3].Success && (!int.TryParse(m.Groups[3].Value, out int v) || v < 1 || v > b.Verses(c)) ? $"{new BibleReference(b.Number, c)} has {b.Verses(c)} verses" : "Not a passage yet";
    }

    /// <summary>The book and chapter grid with a box to type a reference.</summary>
    async Task PickPassage()
    {
        var text = BibleApp.Text(BibleApp.Current?.Id);
        var picked = await Sheets.Show<BibleReference?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Go to"));
            var box = new GlassTextBox("Type a passage: John 3:16, Ps 23, 1 Cor 13", "", 17);
            var hint = Ui.Text("", 13, Skin.SubText);
            hint.Margin = new Thickness(4, 6, 0, 10);
            box.Box.TextChanged += (_, _) => hint.Text = box.Text.Trim().Length == 0 ? "" : Passage(box.Text) is { } r ? "Return: go to " + r : Why(box.Text);
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && Passage(box.Text) is { } r) { e.Handled = true; done(r); } };
            s.Children.Add(box);
            s.Children.Add(hint);
            var area = new ContentControl();
            int testament = S.Book >= 40 ? 1 : 0;
            void Books()
            {
                var wrap = new StackPanel();
                var seg = Kit.Segmented(P, new[] { "Old Testament", "New Testament" }, testament, i => { testament = i; Books(); });
                seg.Margin = new Thickness(0, 0, 0, 12);
                wrap.Children.Add(seg);
                var tiles = new WrapPanel();
                foreach (var b in testament == 0 ? BibleBooks.OldTestament : BibleBooks.NewTestament)
                {
                    var tile = new GlassButton(null, b.Name) { Width = 132, Height = 38, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(6, 0) };
                    if (b.Number == S.Book) tile.SetAccent(true);
                    var book = b;
                    tile.Click += () => { if ((text?.Chapters(book.Number) ?? book.Chapters) <= 1) done(new BibleReference(book.Number, 1)); else Chapters(book); };
                    tiles.Children.Add(tile);
                }
                wrap.Children.Add(tiles);
                area.Content = Calendar.TimeKit.Scroll(wrap, Room(470, 220));
            }
            void Chapters(BibleBook b)
            {
                var wrap = new StackPanel();
                var back = new GlassButton(Glyph.Back, "Books") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
                back.Click += Books;
                wrap.Children.Add(back);
                wrap.Children.Add(Ui.Text(b.Name, 20, Skin.Text, FontWeights.SemiBold));
                var tiles = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                int count = text?.Chapters(b.Number) ?? b.Chapters;
                for (int c = 1; c <= Math.Max(1, count); c++)
                {
                    var tile = new GlassButton(null, c.ToString(CultureInfo.CurrentCulture)) { Width = 48, Height = 42, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(0) };
                    if (b.Number == S.Book && c == S.Chapter) tile.SetAccent(true);
                    int chapter = c;
                    tile.Click += () => done(new BibleReference(b.Number, chapter));
                    tiles.Children.Add(tile);
                }
                wrap.Children.Add(tiles);
                area.Content = Calendar.TimeKit.Scroll(wrap, Room(470, 220));
            }
            Books();
            s.Children.Add(area);
            box.Loaded += (_, _) => box.Box.Focus();
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            s.Children.Add(SheetHost.Buttons(cancel));
            return s;
        }, 760);
        if (picked is not null) GoTo(picked);
    }

    /// <summary>The downloaded translations to switch to, side by side on or off, and the full list.</summary>
    async Task PickTranslation()
    {
        var installed = BibleApp.Installed();
        var options = installed.Select(t => (t.Id == BibleApp.Current?.Id ? Glyph.Check : "", $"{t.Abbreviation} · {t.Name}")).ToList();
        options.Add(("", S.ParallelOn ? "Turn off side by side" : "Read side by side…"));
        options.Add((G.Import, "Download more translations…"));
        options.Add((G.Globe, EsvKey.Has ? "ESV (online)…" : "ESV (online, needs your own free key)…"));
        options.Add((G.Link, "NKJV, NIV and other copyrighted versions…"));
        int i = await Sheets.Pick("Translation", options);
        if (i < 0) return;
        if (i == installed.Count + 2) { Do(ShowEsv(CurrentPassage())); return; }
        if (i == installed.Count + 3) { _translationGroup = 2; Do(ManageTranslations()); return; }
        if (i < installed.Count) { S.Translation = installed[i].Id; BibleApp.Save(); ShowTab(1); }
        else if (i == installed.Count)
        {
            if (S.ParallelOn) { S.ParallelOn = false; BibleApp.Save(); ShowTab(1); return; }
            var others = installed.Where(t => t.Id != BibleApp.Current?.Id).ToList();
            if (others.Count == 0) { Do(ManageTranslations()); return; }
            int j = await Sheets.Pick("Side by side with", others.Select(t => ("", $"{t.Abbreviation} · {t.Name}")).ToList());
            if (j < 0) return;
            S.Parallel = others[j].Id;
            S.ParallelOn = true;
            BibleApp.Save();
            ShowTab(1);
        }
        else await ManageTranslations();
    }

    // ───────── reading plans in the reader ─────────

    /// <summary>Opens a plan day's reading in the reader with a banner to go on to the day's next reading or tick the day off.</summary>
    void ReadPlanDay(ReadingPlan plan, int day, int index = 0)
    {
        var r = plan.Days[day - 1].Readings[index];
        _planContext = (plan.Id, day, index);
        GoTo(new BibleReference(r.Book, r.Chapter), keepPlan: true, at: r.Verse);
    }

    FrameworkElement PlanBanner(ReadingPlan plan, (string PlanId, int Day, int Index) pc)
    {
        var day = plan.Days[pc.Day - 1];
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(Text($"{plan.Name} · Day {pc.Day}", 13, sub: true, weight: FontWeights.SemiBold));
        info.Children.Add(Text(day.Title, 15, wrap: true));
        g.Children.Add(info);
        GlassButton button;
        var cur = day.Readings[pc.Index];
        bool lastChapterOfReading = S.Book == cur.Book && S.Chapter >= cur.LastChapter;
        if (pc.Index + 1 < day.Readings.Count && lastChapterOfReading)
        {
            var next = day.Readings[pc.Index + 1];
            button = new GlassButton(Glyph.ChevronRight, "Next: " + next.ShortText, accent: true);
            button.Click += () => ReadPlanDay(plan, pc.Day, pc.Index + 1);
        }
        else
        {
            var progress = L.Plan(plan.Id);
            bool done = progress?.Done.Contains(pc.Day) == true;
            button = new GlassButton(done ? Glyph.Check : null, done ? "Day done" : "Mark day as read", accent: !done);
            button.Click += () =>
            {
                var p = L.Plan(plan.Id);
                if (p is null) return;
                if (!p.Done.Contains(pc.Day)) p.Toggle(pc.Day);
                BibleApp.SaveLibrary();
                Reminders.Sync();
                Toast($"Day {pc.Day} done" + (p.Finished(plan.Length) ? " · plan complete!" : ""), "Plans", () => ShowTab(2));
            };
        }
        button.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(button, 1);
        g.Children.Add(button);
        button.VerticalAlignment = VerticalAlignment.Center;
        var card = Card(g, 18, new Thickness(16, 12, 12, 12));
        card.Margin = new Thickness(0, 6, 0, 6);
        return card;
    }

    // ───────── reading aloud ─────────

    /// <summary>Reads the chapter aloud from a verse (or the start), following along on screen.</summary>
    void Listen(int? from)
    {
        var t = BibleApp.Current;
        if (t is null || _verses.Count == 0) return;
        ClearSelection();
        var book = BibleBooks.Get(S.Book);
        var parts = new List<(int, string)>();
        if (from is null or 1) parts.Add((0, $"{(t.Language == "en" ? Spoken(book.Name) : book.Name)}{(book.Chapters == 1 ? "" : (t.Language == "en" ? S.Book == 19 ? " " : " chapter " : " ") + S.Chapter)}."));
        // Never the verse numbers or note markers an imported Bible may carry in its text.
        parts.AddRange(_verses.Where(v => from is null || v.Number >= from).Select(v => (v.Number, BibleVerseText.ForSpeech(v.Text, v.Chapter, v.Number))).Where(p => p.Item2.Length > 0));
        bool started = Speech.Start(this, t.Language, parts,
            progress: n => { _reading = n is > 0 ? n : null; _sheet.Repaint(); if (_reading is { } r) Follow(r); },
            finished: natural =>
            {
                _reading = null; _sheet.Repaint(); ShowSpeakBar(false); RefreshReadButton();
                if (natural && S.KeepReading && _tab == 1 && !Sheets.IsOpen && NextChapter(1) is not null) { MoveChapter(1); Listen(null); }
            });
        if (!started) { Toast($"There's no {Speech.Key(t.Language) switch { "la" => "Latin", var k => CultureInfo.GetCultureInfo(k).EnglishName }} voice on this Mac yet.", "Voices", () => Do(PickVoice())); return; }
        ShowSpeakBar(true);
        RefreshReadButton();
    }

    /// <summary>"1 Corinthians" is said "First Corinthians"; one psalm is a "Psalm".</summary>
    static string Spoken(string name) => name == "Psalms" ? "Psalm" : name.StartsWith("1 ") ? "First " + name[2..] : name.StartsWith("2 ") ? "Second " + name[2..] : name.StartsWith("3 ") ? "Third " + name[2..] : name;

    /// <summary>Keeps the verse being read on screen, moving the page only when it leaves the middle of it.</summary>
    void Follow(int verse)
    {
        if (_sheet.Place(verse, _scroll) is not { } r) return; double h = _scroll.Bounds.Height;
        if (r.Y < 20 || r.Bottom > h - 90) _scroll.ScrollToVerticalOffset(_scroll.Offset.Y + r.Y - Math.Min(110, h * 0.2));
    }

    void TogglePause() { Speech.TogglePause(); ShowSpeakBar(true); }

    void RefreshReadButton()
    {
        if (_tab != 1) return;
        foreach (var b in Actions.Children.OfType<GlassButton>())
            if (AutomationProperties.GetName(b) == "Read aloud") b.GlyphText = Speech.IsSpeaking(this) ? G.Stop : "\uE767";
    }

    void ShowSpeakBar(bool on)
    {
        if (!on) { _speakBar.IsVisible = false; _speakBar.Child = null; return; }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var t = Text($"{(Speech.Paused ? "Paused at" : "Reading")} {new BibleReference(S.Book, S.Chapter)}", 14, weight: FontWeights.SemiBold);
        t.Margin = new Thickness(4, 0, 6, 0);
        row.Children.Add(t);
        row.Children.Add(IconButton("sf:backward.fill", "Previous verse", () => { Speech.Skip(-1); ShowSpeakBar(true); }));
        row.Children.Add(IconButton(Speech.Paused ? G.Play : G.Pause, Speech.Paused ? "Go on reading" : "Pause", TogglePause));
        row.Children.Add(IconButton("sf:forward.fill", "Next verse", () => { Speech.Skip(1); ShowSpeakBar(true); }));
        row.Children.Add(IconButton(G.Stop, "Stop", () => Speech.StopIf(this)));
        _speakBar.Child = row;
        _speakBar.Background = P.Bar;
        _speakBar.CornerRadius = new CornerRadius(23);
        _speakBar.Padding = new Thickness(16, 5, 8, 5);
        _speakBar.BorderBrush = P.Line;
        _speakBar.BorderThickness = new Thickness(1);
        _speakBar.BoxShadow = Ui.Shadow(20, 4);
        _speakBar.IsVisible = true;
    }
}
