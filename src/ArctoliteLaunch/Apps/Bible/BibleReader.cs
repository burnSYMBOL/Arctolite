using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;
using Arctolite.UI.Apps.AI;
using Arctolite.UI.Apps.Music;
using Arctolite.Core.Speech;
using Arctolite.UI.Voices;

namespace Arctolite.UI.Apps.Bible;

/// <summary>
/// The reader: a chapter as flowing paragraphs (or verse by verse, or two translations side by side), swiped left
/// and right to change chapter. Tapping verses selects them; the bar that appears colours, notes, bookmarks, copies,
/// shares as a picture, compares translations or reads aloud from there.
/// </summary>
public sealed partial class BibleWindow
{
    /// <summary>The highlight colours (YouVersion-like): yellow, green, blue, pink, orange.</summary>
    internal static readonly string[] HighlightColors = { "#FFD60A", "#30D158", "#64D2FF", "#FF6FAE", "#FF9F0A" };

    readonly Grid _readHost = new() { ClipToBounds = true };
    readonly ScrollViewer _scroll = Kit.Scroller(new StackPanel());
    readonly StackPanel _content = new() { MaxWidth = 760, Margin = new Thickness(28, 8, 28, 120) };
    readonly TranslateTransform _slide = new();
    readonly Border _actionBar = new() { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(12, 0, 12, 12), MaxWidth = 720 };
    readonly Grid _navButtons = new() { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 16, 16), IsHitTestVisible = true };
    readonly Border _speakBar = new() { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) };
    readonly SortedSet<int> _selected = new();
    readonly Dictionary<int, List<Span>> _spans = new();
    List<Verse> _verses = new();
    int? _scrollTo;
    int? _reading;
    DateTime _swipedAt;
    Point _tapDown;
    /// <summary>When the reader was opened from a reading plan: which plan, day and reading.</summary>
    (string PlanId, int Day, int Index)? _planContext;

    void SetupReader()
    {
        _scroll.Content = _content;
        _scroll.Padding = new Thickness(0);
        _content.RenderTransform = _slide;
        _readHost.Children.Add(_scroll);
        _readHost.Children.Add(_navButtons);
        _readHost.Children.Add(_speakBar);
        _readHost.Children.Add(_actionBar);
        SetupSelectionHandles();
        SetupSwipe();
        // Column view: lay the chapter out again when the window changes enough to change its columns.
        _columnsTimer.Tick += (_, _) =>
        {
            _columnsTimer.Stop();
            if (_tab == 1 && ColumnKey() != _columnKey) RenderChapter(keepScroll: true);
        };
        _readHost.SizeChanged += (_, _) => { if (_tab == 1 && ColumnKey() != _columnKey) { _columnsTimer.Stop(); _columnsTimer.Start(); } };
    }

    readonly DispatcherTimer _columnsTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    (int Columns, int W, int H) _columnKey = (1, 0, 0);
    /// <summary>The chapter shows two translations side by side (their columns need more room).</summary>
    bool _parallelShown;

    /// <summary>The columns the chapter gets now (1 in a narrow or portrait window, or with Columns set to 1).</summary>
    int ColumnCount()
    {
        double w = _readHost.ActualWidth - 56, h = _readHost.ActualHeight;
        if (w <= 0 || h <= 0) return 1;
        return BibleColumns.Count(S.Columns, w, h, S.FontSize, _parallelShown);
    }

    /// <summary>What the column layout depends on (a new one lays the chapter out again).</summary>
    (int, int, int) ColumnKey()
    {
        int n = ColumnCount();
        return n <= 1 ? (1, 0, 0) : (n, (int)(_readHost.ActualWidth / 40), (int)(_readHost.ActualHeight / 40));
    }

    // ───────── the page ─────────

    FrameworkElement ReaderPage()
    {
        var t = BibleApp.Current;
        if (t is null || BibleApp.Text(t.Id) is null) return NeedTranslation();
        AddAction(G.Book, "Books and chapters (Ctrl+G)", () => _ = PickPassage());
        Actions.Children.Add(BarButton(t.Abbreviation + (S.ParallelOn && BibleCatalog.Get(S.Parallel) is { } p2 && p2.Id != t.Id ? " | " + p2.Abbreviation : ""), "Translation", () => _ = PickTranslation()));
        AddAction(G.FontSize, "Text settings", () => _ = ShowTextSettings());
        AddAction("", S.ParallelOn ? "Single translation" : "Side by side", ToggleParallel);
        AddAction(Speech.IsSpeaking(this) ? G.Stop : "", "Read aloud", () => { if (Speech.IsSpeaking(this)) Speech.StopIf(this); else Listen(null); });
        RenderChapter();
        return _readHost;
    }

    void ToggleParallel()
    {
        if (!S.ParallelOn && (BibleCatalog.Get(S.Parallel) is not { } p || !BibleApp.IsInstalled(p) || p.Id == BibleApp.Current?.Id))
        {
            var other = BibleApp.Installed().FirstOrDefault(x => x.Id != BibleApp.Current?.Id);
            if (other is null) { Toast("Download a second translation to read side by side", "Translations", () => _ = ManageTranslations()); return; }
            S.Parallel = other.Id;
        }
        S.ParallelOn = !S.ParallelOn;
        BibleApp.Save();
        ShowTab(1);
    }

    Brush RedBrush => P.IsLight ? new SolidColorBrush(Color.FromRgb(0xC0, 0x2A, 0x22)) : new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x5E));
    FontFamily ScriptureFont => S.Serif ? new FontFamily("Georgia, Cambria, Times New Roman") : Theme.UiFont;

    /// <summary>Draws the current chapter (in the current translation, and the second one side by side when that's on).</summary>
    void RenderChapter(bool keepScroll = false)
    {
        double offset = keepScroll ? _scroll.VerticalOffset : 0;
        _content.Children.Clear();
        _content.MaxWidth = 760;
        _spans.Clear();
        _docBoxes.Clear();
        var t = BibleApp.Current;
        var text = BibleApp.Text(t?.Id);
        if (t is null || text is null) return;
        int chapters = Math.Max(1, text.Chapters(S.Book));
        if (S.Chapter > chapters) S.Chapter = chapters;
        if (S.Chapter < 1) S.Chapter = 1;
        var book = BibleBooks.Get(S.Book);
        _verses = text.Chapter(S.Book, S.Chapter);
        _selected.RemoveWhere(v => _verses.All(x => x.Number != v));
        TitleText.Text = $"{book.Name} {S.Chapter}";
        SetSubtitle(t.Name);

        if (_planContext is { } pc && ReadingPlans.Get(pc.PlanId) is { } plan) _content.Children.Add(PlanBanner(plan, pc));

        var head = new StackPanel { Margin = new Thickness(0, 10, 0, 18) };
        var bn = Text(book.Name.ToUpper(CultureInfo.CurrentCulture), 14, sub: true, weight: FontWeights.SemiBold);
        bn.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(bn);
        var cn = Text(S.Chapter.ToString(CultureInfo.CurrentCulture), 64, weight: FontWeights.Light);
        cn.FontFamily = ScriptureFont;
        cn.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(cn);
        _content.Children.Add(head);

        if (_verses.Count == 0)
        {
            var none = Text($"{t.Abbreviation} doesn't have {book.Name} {S.Chapter} (its chapters are numbered differently).", 16, sub: true, wrap: true);
            none.HorizontalAlignment = HorizontalAlignment.Center;
            _content.Children.Add(none);
        }
        var second = S.ParallelOn && S.Parallel != t.Id ? BibleApp.Text(S.Parallel) : null;
        var parallel = second is not null && BibleCatalog.Get(S.Parallel) is { } st ? (st, second.Chapter(S.Book, S.Chapter)) : ((BibleTranslation, List<Verse>)?)null;
        _parallelShown = parallel is not null;
        _columnKey = ColumnKey();
        int columns = _columnKey.Columns;
        if (columns > 1 && _verses.Count > 0) RenderColumns(columns, t, parallel);
        else
        {
            NewDocument();
            if (parallel is { } p) { _content.MaxWidth = 1200; RenderParallel(t, p.Item1, p.Item2); }
            else RenderFlow(_verses);
            _content.Children.Add(_docBox);
        }

        // The end of the chapter: on to the next.
        var next = NextChapter(1);
        if (next is { } n)
        {
            var b = Kit.Pill(P, Glyph.ChevronRight, $"{BibleBooks.Get(n.Book).Name} {n.Chapter}", AccentColor, () => MoveChapter(1));
            b.HorizontalAlignment = HorizontalAlignment.Center;
            b.Margin = new Thickness(0, 30, 0, 10);
            _content.Children.Add(b);
        }
        // The translation's licence under the chapter, for the downloaded ones only: an imported Bible is the reader's
        // own copy and needs no line about it under every chapter (the ESV's required notice is in its own sheet).
        if (!t.Imported)
        {
            var credit = Text($"{t.Name} ({t.Abbreviation}) · {t.License}", 12, sub: true, wrap: true);
            credit.HorizontalAlignment = HorizontalAlignment.Center;
            credit.TextAlignment = TextAlignment.Center;
            credit.Margin = new Thickness(0, 10, 0, 0);
            _content.Children.Add(credit);
        }

        BuildNavButtons();
        UpdateActionBar();
        int? target = _scrollTo;
        _scrollTo = null;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (target is { } v) ScrollToVerse(v);
            else _scroll.ScrollToVerticalOffset(offset);
        });
        if (S.Book != _lastSaved.Book || S.Chapter != _lastSaved.Chapter) { _lastSaved = (S.Book, S.Chapter); BibleApp.Save(); }
    }

    (int Book, int Chapter) _lastSaved;

    /// <summary>A paragraph of the chapter's document.</summary>
    Paragraph NewPara(double bottom = -1) => new()
    {
        Margin = new Thickness(0, 0, 0, bottom >= 0 ? bottom : S.FontSize * 0.7),
        LineHeight = S.FontSize * S.LineSpacing, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
    };

    bool PerLine => S.VersePerLine || _verses.All(v => !v.Paragraph);

    /// <summary>Verses as flowing paragraphs (or one per line) into the current document.</summary>
    void RenderFlow(IEnumerable<Verse> verses)
    {
        bool perLine = PerLine;
        Paragraph? para = null;
        foreach (var v in verses)
        {
            if (para is null || perLine || v.Paragraph && para.Inlines.Count > 0)
            {
                para = NewPara(perLine ? S.FontSize * 0.35 : -1);
                _doc.Blocks.Add(para);
            }
            para.Inlines.Add(VerseSpan(v));
        }
    }

    /// <summary>Two translations side by side: a table in the same selectable document, one row per verse number.</summary>
    void RenderParallel(BibleTranslation first, BibleTranslation second, List<Verse> other, IReadOnlyCollection<int>? only = null)
    {
        var table = new Table { CellSpacing = 0 };
        table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        table.Columns.Add(new TableColumn { Width = new GridLength(28) });
        table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        var rows = new TableRowGroup();
        table.RowGroups.Add(rows);
        TableRow Row() { var r = new TableRow(); rows.Rows.Add(r); return r; }
        Paragraph Head(string text) => new(new Run(text) { Tag = SkipTag }) { FontSize = 13, FontFamily = Theme.UiFont, FontWeight = FontWeights.SemiBold, Foreground = P.SubText, Margin = new Thickness(0, 0, 0, 10) };
        var head = Row();
        head.Cells.Add(new TableCell(Head(first.Abbreviation)));
        head.Cells.Add(new TableCell());
        head.Cells.Add(new TableCell(Head(second.Abbreviation)));
        var numbers = ParallelNumbers(other);
        foreach (var n in numbers.Where(n => only is null || only.Contains(n)))
        {
            var row = Row();
            var left = new TableCell();
            var right = new TableCell();
            if (_verses.FirstOrDefault(v => v.Number == n) is { } a) { var p = NewPara(S.FontSize * 0.5); p.Inlines.Add(VerseSpan(a)); left.Blocks.Add(p); }
            if (other.FirstOrDefault(v => v.Number == n) is { } b) { var p = NewPara(S.FontSize * 0.5); p.Inlines.Add(VerseSpan(b)); right.Blocks.Add(p); }
            row.Cells.Add(left);
            row.Cells.Add(new TableCell());
            row.Cells.Add(right);
        }
        _doc.Blocks.Add(table);
    }

    List<int> ParallelNumbers(List<Verse> other) => _verses.Select(v => v.Number).Union(other.Select(v => v.Number)).OrderBy(n => n).ToList();

    /// <summary>
    /// Column view: the chapter in screen-high blocks of side-by-side columns (read down one, then the next, then the
    /// block below). Each column is its own selectable document; verses are placed by their measured height.
    /// </summary>
    void RenderColumns(int columns, BibleTranslation t, (BibleTranslation Tr, List<Verse> Verses)? parallel)
    {
        double avail = Math.Max(300, _readHost.ActualWidth - 56);
        double gap = BibleColumns.Gap;
        double width = Math.Min(avail, columns * (parallel is null ? 640 : 1100) + (columns - 1) * gap);
        _content.MaxWidth = width;
        double colW = (width - (columns - 1) * gap) / columns;
        double page = Math.Max(240, _readHost.ActualHeight - 150);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface(ScriptureFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        double Measure(string text, double w)
        {
            if (text.Length == 0) return 0;
            var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, S.FontSize, Brushes.Black, dpi)
            {
                MaxTextWidth = Math.Max(40, w - 6), LineHeight = S.FontSize * S.LineSpacing,
            };
            return ft.Height;
        }
        string Words(Verse v) => (S.VerseNumbers ? v.Number.ToString(CultureInfo.CurrentCulture) + " " : "") + v.Text + "  ";

        var heights = new List<double>();
        List<int> numbers;
        if (parallel is { } p)
        {
            numbers = ParallelNumbers(p.Verses);
            double half = (colW - 28) / 2;
            page -= S.FontSize + 24; // each column's translation names
            foreach (var n in numbers)
            {
                var a = _verses.FirstOrDefault(v => v.Number == n);
                var b = p.Verses.FirstOrDefault(v => v.Number == n);
                heights.Add(Math.Max(a is null ? 0 : Measure(Words(a), half), b is null ? 0 : Measure(Words(b), half)) + S.FontSize * 0.5);
            }
        }
        else
        {
            numbers = _verses.Select(v => v.Number).ToList();
            bool perLine = PerLine;
            var para = new List<Verse>();
            void Flush()
            {
                if (para.Count == 0) return;
                double h = Measure(string.Concat(para.Select(Words)), colW) + S.FontSize * (perLine ? 0.35 : 0.7);
                heights.AddRange(BibleColumns.ShareHeight(h, para.Select(v => Words(v).Length).ToList()));
                para.Clear();
            }
            foreach (var v in _verses)
            {
                if (perLine || v.Paragraph && para.Count > 0) Flush();
                para.Add(v);
            }
            Flush();
        }

        var blocks = BibleColumns.Split(heights, columns, page);
        for (int bi = 0; bi < blocks.Count; bi++)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, bi < blocks.Count - 1 ? 18 : 0) };
            for (int c = 0; c < columns; c++)
            {
                if (c > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            var block = blocks[bi];
            for (int c = 0; c < block.Count; c++)
            {
                var units = block[c].Select(i => numbers[i]).ToHashSet();
                NewDocument();
                if (parallel is { } pp) RenderParallel(t, pp.Tr, pp.Verses, units);
                else RenderFlow(_verses.Where(v => units.Contains(v.Number)));
                Grid.SetColumn(_docBox, c * 2);
                grid.Children.Add(_docBox);
                if (c > 0)
                {
                    // A hairline between columns.
                    var line = new Border { Width = 1, Background = P.Line, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 6), Opacity = 0.7 };
                    Grid.SetColumn(line, c * 2 - 1);
                    grid.Children.Add(line);
                }
            }
            _content.Children.Add(grid);
            if (bi < blocks.Count - 1) _content.Children.Add(new Border { Height = 1, Background = P.Line, Opacity = 0.5, Margin = new Thickness(0, 0, 0, 22) });
        }
    }

    /// <summary>One verse: its number, its words (the words of Jesus in red when that's on) and marks for a note or bookmark.</summary>
    Span VerseSpan(Verse v)
    {
        var span = new Span { Tag = v.Number };
        if (S.VerseNumbers)
            span.Inlines.Add(new Run(v.Number.ToString(CultureInfo.CurrentCulture) + " ")
            {
                Tag = SkipTag,
                FontSize = S.FontSize * 0.58, Foreground = P.SubText, BaselineAlignment = BaselineAlignment.Superscript, FontFamily = Theme.UiFont, FontWeight = FontWeights.SemiBold,
            });
        var text = v.Text;
        int pos = 0;
        if (S.RedLetters && v.Red.Count > 0)
        {
            var red = RedBrush;
            foreach (var (start0, length) in v.Red.OrderBy(r => r.Start))
            {
                int start = Math.Clamp(start0, pos, text.Length), end = Math.Clamp(start0 + length, start, text.Length);
                if (start > pos) span.Inlines.Add(new Run(text[pos..start]));
                if (end > start) span.Inlines.Add(new Run(text[start..end]) { Foreground = red });
                pos = end;
            }
        }
        if (pos < text.Length) span.Inlines.Add(new Run(text[pos..]));
        if (L.Notes.Any(n => n.Book == v.Book && n.Chapter == v.Chapter && n.Verse == v.Number))
            span.Inlines.Add(new Run(" ") { Tag = SkipTag, FontFamily = Theme.IconFont, FontSize = S.FontSize * 0.6, Foreground = P.AccentInk });
        if (L.IsBookmarked(v.Book, v.Chapter, v.Number))
            span.Inlines.Add(new Run(" ") { Tag = SkipTag, FontFamily = Theme.IconFont, FontSize = S.FontSize * 0.6, Foreground = P.AccentInk });
        span.Inlines.Add(new Run(" "));
        if (!_spans.TryGetValue(v.Number, out var list)) _spans[v.Number] = list = new List<Span>();
        list.Add(span);
        PaintVerse(v.Number, span);
        return span;
    }

    // Its own brush (a copy of the accent now): freezing a Pen freezes its brush, and Accent is the shared
    // Theme.AccentBrush, which Theme.Apply and the accent animation set in place.
    static Pen MakeSelectPen() { var p = new Pen(new SolidColorBrush(AccentColor), 2) { DashStyle = DashStyles.Dot }; p.Freeze(); return p; }

    /// <summary>A verse's background (its highlight, or the reading-aloud tint) and the dotted line under a selected verse.</summary>
    void PaintVerse(int number, Span span)
    {
        var h = L.HighlightOf(S.Book, S.Chapter, number);
        Brush? bg = null;
        if (h is not null) bg = Calendar.TimeKit.Brush(h.Color, (byte)(P.IsLight ? 0x66 : 0x55));
        if (_reading == number) bg = Theme.AccentSoft; // live: moves with the accent animation
        span.Background = bg;
        // Tapped verses get a dotted line; selected words show the selection itself instead.
        span.TextDecorations = _selected.Contains(number) && _textSelection is null
            ? new TextDecorationCollection { new TextDecoration(TextDecorationLocation.Underline, MakeSelectPen(), 3, TextDecorationUnit.FontRecommended, TextDecorationUnit.Pixel) }
            : null;
    }

    void RepaintVerses()
    {
        foreach (var (n, spans) in _spans) foreach (var s in spans) PaintVerse(n, s);
    }

    /// <summary>Highlights, notes or bookmarks changed: redraw the chapter where it was.</summary>
    void RefreshMarks() => RenderChapter(keepScroll: true);

    void ScrollToVerse(int verse)
    {
        if (!_spans.TryGetValue(verse, out var spans) || spans.Count == 0) return;
        var span = spans[0];
        try
        {
            var rect = span.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            if (rect.IsEmpty) return;
            var box = BoxOf(span) ?? _docBox;
            var y = box.TranslatePoint(rect.TopLeft, _content).Y;
            _scroll.ScrollToVerticalOffset(Math.Max(0, y - 90));
        }
        catch (InvalidOperationException) { }
    }

    // ───────── tapping verses (and selecting words: BibleSelection.cs) ─────────

    void ToggleVerse(int n)
    {
        if (!_selected.Remove(n)) _selected.Add(n);
        if (_spans.TryGetValue(n, out var spans)) foreach (var s in spans) PaintVerse(n, s);
        UpdateActionBar();
    }

    void ClearSelection()
    {
        ClearTextSelection();
        _selected.Clear();
        RepaintVerses();
        UpdateActionBar();
    }

    List<Verse> SelectedVerses() => _verses.Where(v => _selected.Contains(v.Number)).ToList();

    BibleReference? SelectedReference()
    {
        if (_selected.Count == 0) return null;
        int a = _selected.Min, b = _selected.Max;
        return new BibleReference(S.Book, S.Chapter, a, null, b != a ? b : null);
    }

    // ───────── the verse bar ─────────

    void UpdateActionBar()
    {
        bool show = _selected.Count > 0 && _tab == 1;
        _navButtons.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        if (!show) { _actionBar.Visibility = Visibility.Collapsed; return; }
        var r = SelectedReference()!;
        var s = new StackPanel();
        var top = new Grid { Margin = new Thickness(4, 0, 0, 10) };
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = Text(r + (_textSelection is { } sel ? " · “" + (sel.Length > 40 ? sel[..40].TrimEnd() + "…" : sel) + "”"
            : _selected.Count > 1 && _selected.Count != r.LastVerse - r.FirstVerse + 1 ? $" ({_selected.Count} verses)" : ""), 16, weight: FontWeights.SemiBold);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        top.Children.Add(label);
        var close = IconButton(Glyph.Close, "Clear selection", ClearSelection, 40);
        Grid.SetColumn(close, 1);
        top.Children.Add(close);
        s.Children.Add(top);

        var colors = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        var current = _selected.Select(v => L.HighlightOf(S.Book, S.Chapter, v)?.Color).Distinct().ToList();
        foreach (var hex in HighlightColors)
        {
            var dot = new Border
            {
                Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Margin = new Thickness(0, 0, 12, 0), Background = Calendar.TimeKit.Brush(hex),
                BorderBrush = P.Text, BorderThickness = new Thickness(current.Count == 1 && current[0] == hex ? 3 : 0),
            };
            AutomationProperties.SetName(dot, "Highlight " + hex);
            var color = hex;
            Kit.Pressable(dot, () => Highlight(color));
            colors.Children.Add(dot);
        }
        var none = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), BorderBrush = P.SubText, BorderThickness = new Thickness(1.5), Child = Ui.Icon("", 16, P.SubText) };
        AutomationProperties.SetName(none, "Remove highlight");
        Kit.Pressable(none, () => Highlight(null));
        colors.Children.Add(none);
        s.Children.Add(new ScrollViewer { Content = colors, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.HorizontalOnly });

        var actions = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        void Act(string glyph, string text, Action act)
        {
            var st = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            st.Children.Add(Ui.Icon(glyph, 20, P.Text));
            var t = Ui.Text(text, 12, P.SubText);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 4, 0, 0);
            st.Children.Add(t);
            var b = Calendar.TimeKit.Pressable(st, act, text);
            b.Height = 62;
            actions.Children.Add(b);
        }
        bool marked = _selected.All(v => L.IsBookmarked(S.Book, S.Chapter, v));
        Act("", "Note", () => _ = EditNote());
        Act("", marked ? "Unmark" : "Bookmark", ToggleBookmark);
        Act(G.Copy, "Copy", CopySelection);
        Act(G.Share, "Share", () => { if (SelectionForSharing() is { } text) ShareText(SelectedReference()!.ToString(), text); });
        Act(G.Picture, "Image", () => _ = ShareImage(SelectedVerses(), SelectedReference()!));
        Act("", "Compare", () => _ = Compare());
        Act("", "Listen", () => Listen(_selected.Min));
        s.Children.Add(actions);

        _actionBar.Child = s;
        _actionBar.Background = P.Solid;
        _actionBar.CornerRadius = new CornerRadius(22);
        _actionBar.Padding = new Thickness(16, 12, 12, 8);
        _actionBar.BorderBrush = P.Line;
        _actionBar.BorderThickness = new Thickness(1);
        _actionBar.Effect = Anim.LowPower ? null : new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Direction = 270, Opacity = 0.35, RenderingBias = RenderingBias.Performance };
        if (_actionBar.Visibility != Visibility.Visible) { _actionBar.Visibility = Visibility.Visible; Anim.FadeIn(_actionBar, 160); }
    }

    void Highlight(string? color)
    {
        L.SetHighlight(_selected.Select(v => (S.Book, S.Chapter, v)), color);
        _selected.Clear();
        BibleApp.SaveLibrary(); // redraws (LibraryChanged)
    }

    void ToggleBookmark()
    {
        bool allMarked = _selected.All(v => L.IsBookmarked(S.Book, S.Chapter, v));
        foreach (var v in _selected.ToList())
            if (allMarked == L.IsBookmarked(S.Book, S.Chapter, v)) L.ToggleBookmark(S.Book, S.Chapter, v);
        Toast(allMarked ? "Bookmark removed" : "Bookmarked");
        _selected.Clear();
        BibleApp.SaveLibrary();
    }

    void CopySelection()
    {
        var text = SelectionForSharing();
        if (text is null) return;
        try { Clipboard.SetText(text); Toast("Copied"); }
        catch (Exception ex) { Toast("Couldn't copy: " + ex.Message); }
        ClearSelection();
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
            var q = Ui.Text(quote.Length > 400 ? quote[..400] + "…" : quote, 14, Theme.SubText, wrap: true);
            q.FontStyle = FontStyles.Italic;
            q.Margin = new Thickness(0, 0, 0, 12);
            s.Children.Add(q);
            var box = new GlassTextBox("Write your note", existing?.Text ?? "", 16);
            box.Box.AcceptsReturn = true;
            box.Box.TextWrapping = TextWrapping.Wrap;
            box.Box.MinHeight = 160;
            box.Box.MaxHeight = 320;
            box.Box.VerticalContentAlignment = VerticalAlignment.Top;
            box.Box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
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
            box.Loaded += (_, _) => { box.Box.Focus(); box.Box.CaretIndex = box.Box.Text.Length; };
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
        _selected.Clear();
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
                var head = Ui.Text($"{t.Abbreviation} · {t.Name}", 13, Theme.SubText, FontWeights.SemiBold);
                head.Margin = new Thickness(0, 6, 0, 4);
                list.Children.Add(head);
                var body = Ui.Text(verses.Count == 0 ? "(not in this translation)" : string.Join(" ", verses.Select(v => (verses.Count > 1 ? v.Number + " " : "") + v.Text)), 16, Theme.Text, wrap: true);
                body.FontFamily = ScriptureFont;
                body.Margin = new Thickness(0, 0, 0, 10);
                list.Children.Add(body);
            }
            s.Children.Add(Calendar.TimeKit.Scroll(list, 520));
            var more = new GlassButton(G.Import, "More translations");
            more.Click += () => { done(true); _ = ManageTranslations(); };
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

    void MoveChapter(int dir, bool animate = true)
    {
        if (NextChapter(dir) is not { } next) { Bounce(dir); return; }
        if (animate && !Anim.Reduced && IsLoaded)
        {
            double w = Math.Max(300, _readHost.ActualWidth);
            Anim.To(_slide, TranslateTransform.XProperty, -dir * w * 0.35, 120, Anim.EaseIn, () =>
            {
                Go(next);
                _slide.X = dir * w * 0.35;
                Anim.To(_slide, TranslateTransform.XProperty, 0, 220, Anim.EaseOut);
            });
            _content.Opacity = 1;
            Anim.Fade(_content, 0.2, 110, () => Anim.Fade(_content, 1, 200));
        }
        else Go(next);

        void Go((int Book, int Chapter) to)
        {
            bool speaking = Speech.IsSpeaking(this);
            S.Book = to.Book;
            S.Chapter = to.Chapter;
            _selected.Clear();
            if (_planContext is { } pc && ReadingPlans.Get(pc.PlanId) is { } plan)
            {
                // Still in the day's reading: follow along (which of its passages this is); wandered off: no banner.
                var readings = plan.Days[pc.Day - 1].Readings;
                int idx = readings.ToList().FindIndex(r => r.Book == to.Book && to.Chapter >= r.Chapter && to.Chapter <= r.LastChapter);
                _planContext = idx >= 0 ? (pc.PlanId, pc.Day, idx) : null;
            }
            RenderChapter();
            if (speaking) Speech.StopIf(this);
        }
    }

    void Bounce(int dir) => Anim.To(_slide, TranslateTransform.XProperty, 0, 260, Anim.Spring, from: -dir * 40);

    /// <summary>Swipe sideways to change chapter; the page follows the finger.</summary>
    void SetupSwipe()
    {
        int id = -1, mode = 0;
        Point start = default;
        _readHost.PreviewTouchDown += (_, e) =>
        {
            // Dragging a selection handle or extending a selection is never a swipe.
            if (id >= 0 || _touchSelecting || IsSelectionHandle(e.OriginalSource as DependencyObject)) return;
            id = e.TouchDevice.Id;
            start = e.GetTouchPoint(_readHost).Position;
            mode = 0;
        };
        _readHost.PreviewTouchMove += (_, e) =>
        {
            if (e.TouchDevice.Id != id) return;
            if (_touchSelecting) { if (mode == 1) Anim.To(_slide, TranslateTransform.XProperty, 0, 160, Anim.EaseOut); mode = 3; return; }
            var p = e.GetTouchPoint(_readHost).Position;
            double dx = p.X - start.X, dy = p.Y - start.Y;
            if (mode == 0 && (Math.Abs(dx) > 16 || Math.Abs(dy) > 16)) mode = Math.Abs(dx) > 1.4 * Math.Abs(dy) ? 1 : 2;
            if (mode == 1) { Anim.Set(_slide, TranslateTransform.XProperty, dx * 0.85); _swipedAt = DateTime.Now; }
        };
        _readHost.PreviewTouchUp += (_, e) =>
        {
            if (e.TouchDevice.Id != id) return;
            id = -1;
            if (mode != 1) return;
            _swipedAt = DateTime.Now;
            var p = e.GetTouchPoint(_readHost).Position;
            double dx = p.X - start.X;
            if (Math.Abs(dx) > Math.Max(80, _readHost.ActualWidth * 0.16)) MoveChapterFromSwipe(dx < 0 ? 1 : -1);
            else Anim.To(_slide, TranslateTransform.XProperty, 0, 220, Anim.EaseOut);
            e.Handled = true;
        };
        _readHost.LostTouchCapture += (_, e) =>
        {
            if (e.TouchDevice.Id != id || e.TouchDevice.Captured is not null) return;
            id = -1;
            if (mode == 1) Anim.To(_slide, TranslateTransform.XProperty, 0, 220, Anim.EaseOut);
        };
    }

    void MoveChapterFromSwipe(int dir)
    {
        if (NextChapter(dir) is null) { Anim.To(_slide, TranslateTransform.XProperty, 0, 260, Anim.Spring); return; }
        double w = Math.Max(300, _readHost.ActualWidth);
        Anim.To(_slide, TranslateTransform.XProperty, -dir * w, 150, Anim.EaseIn, () =>
        {
            MoveChapter(dir, animate: false);
            _slide.X = dir * w;
            Anim.To(_slide, TranslateTransform.XProperty, 0, 240, Anim.EaseOut);
        });
    }

    /// <summary>Round ‹ › buttons at the bottom corners (hidden while verses are selected).</summary>
    void BuildNavButtons()
    {
        _navButtons.Children.Clear();
        GlassButton Round(string glyph, string name, int dir, HorizontalAlignment side)
        {
            var b = new GlassButton(glyph, null, circle: true, glyphSize: 20) { Width = 54, Height = 54, HorizontalAlignment = side };
            b.SetRest(P.Solid);
            b.SetForeground(P.Text);
            b.BorderBrush = P.Line;
            b.BorderThickness = new Thickness(1);
            AutomationProperties.SetName(b, name);
            b.Click += () => MoveChapter(dir);
            b.Effect = Anim.LowPower ? null : new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Direction = 270, Opacity = 0.25, RenderingBias = RenderingBias.Performance };
            return b;
        }
        if (NextChapter(-1) is not null) _navButtons.Children.Add(Round(Glyph.ChevronLeft, "Previous chapter", -1, HorizontalAlignment.Left));
        if (NextChapter(1) is not null) _navButtons.Children.Add(Round(Glyph.ChevronRight, "Next chapter", 1, HorizontalAlignment.Right));
    }

    // ───────── pickers ─────────

    /// <summary>The book and chapter grid (big tiles for fingers), with a box to type a reference.</summary>
    async Task PickPassage()
    {
        var text = BibleApp.Text(BibleApp.Current?.Id);
        var picked = await Sheets.Show<BibleReference?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header("Go to"));
            var box = new GlassTextBox("Type a passage: John 3:16, Ps 23, 1 Cor 13", "", 17);
            var hint = Ui.Text("", 13, Theme.SubText);
            hint.Margin = new Thickness(4, 6, 0, 10);
            box.Box.TextChanged += (_, _) => hint.Text = box.Text.Trim().Length == 0 ? "" : BibleReference.Parse(box.Text) is { } r ? "Enter: go to " + r : "Not a passage yet";
            box.Box.KeyDown += (_, e) => { if (e.Key == Key.Enter && BibleReference.Parse(box.Text) is { } r) done(r); };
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
                    var tile = new GlassButton(null, b.Name) { Width = 150, Height = 54, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8, 0, 8, 0) };
                    if (b.Number == S.Book) tile.SetAccent(true);
                    var book = b;
                    tile.Click += () => { if ((text?.Chapters(book.Number) ?? book.Chapters) <= 1) done(new BibleReference(book.Number, 1)); else Chapters(book); };
                    tiles.Children.Add(tile);
                }
                wrap.Children.Add(tiles);
                area.Content = Calendar.TimeKit.Scroll(wrap, 470);
            }
            void Chapters(BibleBook b)
            {
                var wrap = new StackPanel();
                var back = new GlassButton(Glyph.Back, "Books") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
                back.Click += Books;
                wrap.Children.Add(back);
                wrap.Children.Add(Ui.Text(b.Name, 20, Theme.Text, FontWeights.SemiBold));
                var tiles = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
                int count = text?.Chapters(b.Number) ?? b.Chapters;
                for (int c = 1; c <= Math.Max(1, count); c++)
                {
                    var tile = new GlassButton(null, c.ToString(CultureInfo.CurrentCulture)) { Width = 64, Height = 64, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(0) };
                    if (b.Number == S.Book && c == S.Chapter) tile.SetAccent(true);
                    int chapter = c;
                    tile.Click += () => done(new BibleReference(b.Number, chapter));
                    tiles.Children.Add(tile);
                }
                wrap.Children.Add(tiles);
                area.Content = Calendar.TimeKit.Scroll(wrap, 470);
            }
            Books();
            s.Children.Add(area);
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
        options.Add(("", "ESV (online)…"));
        options.Add(("", "NKJV, NIV and other copyrighted versions…"));
        int i = await Sheets.Pick("Translation", options);
        if (i < 0) return;
        if (i == installed.Count + 2) { _ = ShowEsv(CurrentPassage()); return; }
        if (i == installed.Count + 3) { _translationGroup = 2; _ = ManageTranslations(); return; }
        if (i < installed.Count) { S.Translation = installed[i].Id; BibleApp.Save(); ShowTab(1); }
        else if (i == installed.Count)
        {
            if (S.ParallelOn) { S.ParallelOn = false; BibleApp.Save(); ShowTab(1); return; }
            var others = installed.Where(t => t.Id != BibleApp.Current?.Id).ToList();
            if (others.Count == 0) { _ = ManageTranslations(); return; }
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
        GoTo(new BibleReference(r.Book, r.Chapter), keepPlan: true);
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
                BibleApp.RescheduleReminders();
                Toast($"Day {pc.Day} done" + (p.Finished(plan.Length) ? " · plan complete!" : ""), "Plans", () => ShowTab(2));
            };
        }
        button.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(button, 1);
        g.Children.Add(button);
        var card = Card(g, 18, new Thickness(16, 12, 12, 12));
        card.Margin = new Thickness(0, 6, 0, 6);
        return card;
    }

    // ───────── reading aloud ─────────

    /// <summary>Reads the chapter aloud from a verse (or the start), following along on screen.</summary>
    void Listen(int? from) => Listen(from, ask: true);

    void Listen(int? from, bool ask)
    {
        var t = BibleApp.Current;
        if (t is null || _verses.Count == 0) return;
        // The first reading with no natural voice for the language: offer one first (3.7).
        if (ask && VoiceLibrary.ShouldAskFirstUse(t.Language))
        {
            _ = AskVoiceThenListen(t.Language, from);
            return;
        }
        var verses = _verses.Where(v => from is null || v.Number >= from).ToList();
        _selected.Clear();
        UpdateActionBar();
        var book = BibleBooks.Get(S.Book);
        var parts = new List<(int, string)>();
        if (from is null or 1) parts.Add((0, $"{book.Name} {(book.Chapters == 1 ? "" : (t.Language == "en" ? "chapter " : "") + S.Chapter)}."));
        // Never the verse numbers or note markers an imported Bible may carry in its text.
        parts.AddRange(verses.Select(v => (v.Number, BibleVerseText.ForSpeech(v.Text, v.Chapter, v.Number))).Where(p => p.Item2.Length > 0));
        bool started = Speech.Start(this, t.Language, parts,
            progress: n =>
            {
                int? old = _reading;
                _reading = n is > 0 ? n : null;
                if (old is { } o && _spans.TryGetValue(o, out var a)) foreach (var s in a) PaintVerse(o, s);
                if (_reading is { } r && _spans.TryGetValue(r, out var b)) { foreach (var s in b) PaintVerse(r, s); ScrollToVerse(r); }
            },
            finished: natural =>
            {
                _reading = null;
                RepaintVerses();
                ShowSpeakBar(false);
                if (_tab == 1) RefreshReadButton();
                if (natural && S.KeepReading && _tab == 1 && NextChapter(1) is not null && IsActiveWindowOrVisible())
                {
                    MoveChapter(1, animate: false);
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Listen(null));
                }
            },
            failed: msg => Toast("Couldn't read aloud: " + msg));
        if (!started)
        {
            var name = VoiceLibrary.LanguageName(t.Language);
            Toast($"There's no {name} voice on this PC yet.", VoiceCatalog.Suggest(t.Language) is { } v ? $"Get a voice ({VoiceLibrary.Size(VoiceLibrary.DownloadSize(v.Key))})" : "Voices", () => _ = PickVoice());
            return;
        }
        ShowSpeakBar(true);
        RefreshReadButton();
        OfferNaturalVoice(t.Language);
    }

    async Task AskVoiceThenListen(string language, int? from)
    {
        await VoiceFirstUse.AskAsync(Sheets, language);
        Listen(from, ask: false);
    }

    /// <summary>Once per language: reading with a Windows voice when a natural one could be downloaded, say so.</summary>
    void OfferNaturalVoice(string language)
    {
        var key = VoiceLibrary.LanguageKey(language);
        if (Speech.VoiceFor(language) is not { Kind: VoiceKind.Windows, Natural: false } || S.NaturalVoiceOffered.Contains(key)) return;
        if (VoiceLibrary.Upgrade(language) is not { } v) return;
        S.NaturalVoiceOffered.Add(key);
        BibleApp.Save();
        Toast($"Want a more natural voice? {v.Name} reads like a person ({VoiceLibrary.Size(VoiceLibrary.DownloadSize(v.Key))}).", "Voices", () => _ = PickVoice());
    }

    bool IsActiveWindowOrVisible() => IsVisible && WindowState != WindowState.Minimized || IsActive;

    void RefreshReadButton()
    {
        if (_tab != 1) return;
        foreach (var b in Actions.Children.OfType<GlassButton>())
            if (AutomationProperties.GetName(b) == "Read aloud") b.GlyphText = Speech.IsSpeaking(this) ? G.Stop : "\uE767";
    }

    void ShowSpeakBar(bool on)
    {
        if (!on) { _speakBar.Visibility = Visibility.Collapsed; return; }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Ui.Icon("", 16, Accent));
        var t = Text($"Reading {BibleBooks.Get(S.Book).Name} {S.Chapter}", 15, weight: FontWeights.SemiBold);
        t.Margin = new Thickness(10, 0, 14, 0);
        row.Children.Add(t);
        var stop = new GlassButton(G.Stop, "Stop") { Height = 40, MinHeight = 40 };
        stop.Click += () => Speech.StopIf(this);
        row.Children.Add(stop);
        _speakBar.Child = row;
        _speakBar.Background = P.Solid;
        _speakBar.CornerRadius = new CornerRadius(26);
        _speakBar.Padding = new Thickness(18, 6, 6, 6);
        _speakBar.BorderBrush = P.Line;
        _speakBar.BorderThickness = new Thickness(1);
        _speakBar.Visibility = Visibility.Visible;
    }
}

/// <summary>
/// Reading aloud through the shared voices (<see cref="VoiceLibrary"/>): a natural voice (Piper) or a Windows voice,
/// chosen per language in the Bible's settings, else the best one this PC has for the translation's language. One
/// sentence is synthesised ahead while the last plays. Each verse is one "sentence", so the window can follow the
/// verse being read.
/// </summary>
internal static class Speech
{
    static VoicePlayer? _speaker;
    static BibleWindow? _owner;
    static bool _stopping;
    static Action<int?>? _progress;
    static Action<bool>? _finished;
    static Action<string>? _failed;

    public static bool IsSpeaking(BibleWindow w) => _owner == w && _speaker?.IsSpeaking == true;

    /// <summary>The voice that would read <paramref name="language"/> now (null when this PC has none).</summary>
    public static VoiceOption? VoiceFor(string language)
    {
        var s = BibleApp.Settings;
        var chosen = new Dictionary<string, string>(s.Voices);
        var voice = VoiceLibrary.Resolve(language, chosen);
        // Before 3.1 the Bible kept one Windows voice for every language: it still beats other Windows voices, but
        // not a natural voice downloaded in any app (the voice shared by every app).
        if (voice is not { Downloadable: true } && s.Voice.Length > 0 && !chosen.ContainsKey(VoiceLibrary.LanguageKey(language)))
        {
            var legacy = WindowsVoices.All.FirstOrDefault(v => v.Id == s.Voice);
            if (legacy is not null && Arctolite.Core.Speech.VoiceCatalog.Languages.Same(legacy.Language, language))
            {
                chosen[VoiceLibrary.LanguageKey(language)] = VoiceOption.WindowsId(s.Voice);
                voice = VoiceLibrary.Resolve(language, chosen);
            }
        }
        return voice;
    }

    /// <summary>Starts reading; false (and nothing happens) when there's no voice for the language.</summary>
    public static bool Start(BibleWindow w, string language, IReadOnlyList<(int Verse, string Text)> parts, Action<int?> progress, Action<bool> finished, Action<string> failed)
    {
        if (VoiceFor(language) is not { } voice) return false;
        if (_speaker is null)
        {
            _speaker = new VoicePlayer();
            _speaker.Progress += p => _progress?.Invoke(p?.Sentence.Start);
            _speaker.SpeakingChanged += on => { if (!on && !_stopping) { var f = _finished; _owner = null; f?.Invoke(true); } };
            _speaker.Failed += m => _failed?.Invoke(m);
        }
        StopIf(_owner);
        _owner = w;
        _progress = progress;
        _finished = finished;
        _failed = failed;
        _stopping = true;
        _speaker.Use(voice, BibleApp.Settings.VoiceRate);
        _speaker.Begin(w);
        _stopping = false;
        int i = 0;
        foreach (var (verse, text) in parts) _speaker.Enqueue(new SpokenSentence(i++, text, verse, 0));
        _speaker.EndOfText();
        return true;
    }

    /// <summary>Stops reading if <paramref name="w"/> is the window being read to.</summary>
    public static void StopIf(BibleWindow? w)
    {
        if (w is null || _owner != w || _speaker is null) return;
        var f = _finished;
        _stopping = true;
        try { _speaker.Stop(); } finally { _stopping = false; }
        _owner = null;
        f?.Invoke(false);
    }

    /// <summary>Stops any reading (before a voice is deleted).</summary>
    public static void StopAll() => StopIf(_owner);
}
