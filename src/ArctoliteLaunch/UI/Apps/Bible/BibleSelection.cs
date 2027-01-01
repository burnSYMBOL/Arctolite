using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Arctolite.Core.Apps.Bible;

namespace Arctolite.UI.Apps.Bible;

/// <summary>
/// Selecting in the reader. The chapter is one read-only, selectable document (a RichTextBox), so:
///  • mouse and pen: drag to select words and lines, double-click a word; a click without dragging selects the verse;
///  • touch: tap a verse to select it (tap more to add), drag to scroll as before; press and hold on a word to select
///    it, then keep the finger down and drag to extend the selection (the page scrolls at the edges);
///  • the round handles at both ends of a selection drag with any pointer to adjust it.
/// A text selection gets the same bar as selected verses: highlight and note (on the verses it covers), bookmark, copy
/// and share (the selected words with the reference, "John 3:16 (KJV)"), picture, compare, listen. Ctrl+C copies with
/// the reference too.
/// </summary>
public sealed partial class BibleWindow
{
    /// <summary>Runs that aren't scripture (verse numbers, note and bookmark marks, column titles): left out of copies.</summary>
    const string SkipTag = "skip";

    FlowDocument _doc = new();
    /// <summary>The document being selected in (with columns, each column is its own document; this is the one last touched).</summary>
    RichTextBox _docBox = null!;
    /// <summary>Every document of the chapter (one, or one per column).</summary>
    readonly List<RichTextBox> _docBoxes = new();
    /// <summary>The selected words (clean text), when the selection is a text selection rather than tapped verses.</summary>
    string? _textSelection;
    bool _touchSelecting;
    DateTime _suppressTapUntil;
    readonly Canvas _handleLayer = new() { ClipToBounds = true };
    FrameworkElement _startHandle = null!, _endHandle = null!;

    // ───────── the document ─────────

    void NewDocument()
    {
        _textSelection = null;
        _doc = new FlowDocument
        {
            PagePadding = new Thickness(0), ColumnWidth = double.PositiveInfinity, FontFamily = ScriptureFont, FontSize = S.FontSize, Foreground = P.Text,
            LineHeight = S.FontSize * S.LineSpacing, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextAlignment = TextAlignment.Left,
            IsOptimalParagraphEnabled = false, IsHyphenationEnabled = false, Background = Brushes.Transparent,
        };
        var box = new RichTextBox
        {
            Document = _doc, IsReadOnly = true, IsReadOnlyCaretVisible = false, IsDocumentEnabled = true, IsUndoEnabled = false,
            BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), FocusVisualStyle = null,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            SelectionBrush = Accent, SelectionOpacity = 0.35, Foreground = P.Text, Cursor = Cursors.IBeam, AcceptsTab = false,
        };
        AutomationProperties.SetName(box, $"{BibleBooks.Get(S.Book).Name} {S.Chapter}");
        // The page scrolls, not the document: touch pans the outer scroller, the wheel goes to it too.
        ScrollViewer.SetPanningMode(box, PanningMode.None);
        Stylus.SetIsPressAndHoldEnabled(box, false);
        box.Loaded += (_, _) =>
        {
            if (box.Template?.FindName("PART_ContentHost", box) is ScrollViewer inner) { inner.PanningMode = PanningMode.None; inner.IsManipulationEnabled = false; }
        };
        box.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            _scroll.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = box });
        };
        box.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy,
            (_, e) => { if (SelectionForSharing() is { } t) { try { Clipboard.SetText(t); Toast("Copied"); } catch (Exception ex) { Toast("Couldn't copy: " + ex.Message); } } e.Handled = true; },
            (_, e) => { e.CanExecute = _selected.Count > 0 || !box.Selection.IsEmpty; e.Handled = true; }));
        // No "cut", "paste" or context menu on scripture.
        box.ContextMenu = null;
        box.PreviewMouseRightButtonUp += (_, e) => e.Handled = true;

        box.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // A press promoted from touch while (or just after) selecting by touch mustn't collapse that selection.
            if (e.StylusDevice is not null && (_touchSelecting || DateTime.Now < _suppressTapUntil)) { e.Handled = true; return; }
            Activate(box);
            _tapDown = e.GetPosition(this);
        };
        box.PreviewMouseMove += (_, e) => { if (e.StylusDevice is not null && _touchSelecting) e.Handled = true; };
        box.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler(OnDocumentMouseUp), handledEventsToo: true);
        box.SelectionChanged += (_, _) =>
        {
            UpdateHandles();
            if (box.Selection.IsEmpty && _textSelection is not null && Mouse.LeftButton != MouseButtonState.Pressed && !_touchSelecting) DismissTextSelection();
        };
        SetupTouchSelect(box);
        _docBox = box;
        _docBoxes.Add(box);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, UpdateHandles);
    }

    /// <summary>Selecting in another column's document: the selection in the one before lets go.</summary>
    void Activate(RichTextBox box)
    {
        if (_docBox == box) return;
        var old = _docBox;
        _docBox = box;
        if (old is not null && !old.Selection.IsEmpty) old.Selection.Select(old.Selection.Start, old.Selection.Start);
    }

    /// <summary>The document (column) a verse's text is in.</summary>
    RichTextBox? BoxOf(TextElement element)
    {
        DependencyObject? d = element;
        while (d is not null and not FlowDocument) d = LogicalTreeHelper.GetParent(d);
        return d is FlowDocument doc ? _docBoxes.FirstOrDefault(b => b.Document == doc) : null;
    }

    void OnDocumentMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.StylusDevice is not null && (_touchSelecting || DateTime.Now < _suppressTapUntil)) return;
        if (sender is RichTextBox from) Activate(from);
        if (!_docBox.Selection.IsEmpty) { OnTextSelected(); return; }
        var p = e.GetPosition(this);
        if ((p - _tapDown).Length > 12 || (DateTime.Now - _swipedAt).TotalMilliseconds < 450) return;
        // A tap while words are selected just lets go of them.
        if (_textSelection is not null) { DismissTextSelection(); return; }
        if (VerseAt(_docBox.GetPositionFromPoint(e.GetPosition(_docBox), true)) is { } n) ToggleVerse(n);
    }

    static int? VerseAt(TextPointer? pos)
    {
        for (DependencyObject? d = pos?.Parent; d is TextElement te; d = te.Parent)
            if (te is Span { Tag: int n }) return n;
        return null;
    }

    // ───────── text selections ─────────

    /// <summary>The selection is final (mouse or pen released, touch lifted, handle dropped): select its verses for the bar.</summary>
    void OnTextSelected()
    {
        var sel = _docBox.Selection;
        var text = sel.IsEmpty ? "" : PlainText(sel.Start, sel.End);
        if (text.Length == 0) { DismissTextSelection(); return; }
        _textSelection = text;
        _selected.Clear();
        foreach (var v in VersesIn(sel.Start, sel.End)) _selected.Add(v);
        RepaintVerses();
        UpdateActionBar();
        UpdateHandles();
    }

    void DismissTextSelection()
    {
        ClearTextSelection();
        _selected.Clear();
        RepaintVerses();
        UpdateActionBar();
    }

    /// <summary>Lets go of selected words (the verses chosen by tapping are left to the caller).</summary>
    void ClearTextSelection()
    {
        _textSelection = null;
        if (_docBox is { } box && !box.Selection.IsEmpty) box.Selection.Select(box.Selection.Start, box.Selection.Start);
        UpdateHandles();
    }

    /// <summary>The scripture between two positions: verse numbers and marks left out, paragraphs and table cells on new lines.</summary>
    static string PlainText(TextPointer start, TextPointer end)
    {
        var sb = new StringBuilder();
        for (var nav = start; nav is not null && nav.CompareTo(end) < 0;)
        {
            var ctx = nav.GetPointerContext(LogicalDirection.Forward);
            var next = nav.GetNextContextPosition(LogicalDirection.Forward);
            if (ctx == TextPointerContext.Text)
            {
                var stop = next is null || next.CompareTo(end) > 0 ? end : next;
                if (nav.Parent is not Run { Tag: SkipTag }) sb.Append(new TextRange(nav, stop).Text);
            }
            else if (ctx == TextPointerContext.ElementEnd && nav.Parent is Paragraph) sb.Append('\n');
            nav = next;
        }
        var lines = sb.ToString().Split('\n')
            .Select(l => new string(l.Where(c => c is < '' or > '').ToArray()).Replace(' ', ' '))
            .Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"[ \t]+", " ").Trim())
            .Where(l => l.Length > 0);
        return string.Join("\n", lines);
    }

    /// <summary>The verse numbers a selection touches.</summary>
    static SortedSet<int> VersesIn(TextPointer start, TextPointer end)
    {
        var set = new SortedSet<int>();
        if (VerseAt(start) is { } first) set.Add(first);
        for (var nav = start; nav is not null && nav.CompareTo(end) < 0; nav = nav.GetNextContextPosition(LogicalDirection.Forward))
            if (nav.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text && nav.Parent is Run { Tag: not SkipTag } && VerseAt(nav) is { } n) set.Add(n);
        return set;
    }

    /// <summary>What Copy and Share give: the selected words (or verses) and the reference with the translation.</summary>
    string? SelectionForSharing()
    {
        var r = SelectedReference();
        if (r is null) return null;
        var abbr = BibleApp.Current?.Abbreviation ?? "";
        if (_textSelection is { Length: > 0 } words) return $"{words}\n— {r} ({abbr})";
        var verses = SelectedVerses();
        return verses.Count == 0 ? null : BibleLibrary.CopyText(verses, abbr, S.VerseNumbers);
    }

    // ───────── touch: press and hold, then drag ─────────

    void SetupTouchSelect(RichTextBox box)
    {
        TouchDevice? finger = null;
        Point down = default;
        TextPointer? anchor = null;
        var hold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(480) };
        hold.Tick += (_, _) =>
        {
            hold.Stop();
            if (finger is null || !box.IsLoaded) return;
            var pos = box.GetPositionFromPoint(down, true);
            if (pos is null) return;
            // Selecting now, not scrolling or swiping.
            Activate(box);
            _touchSelecting = true;
            try { Manipulation.CompleteManipulation(_scroll); } catch (InvalidOperationException) { }
            _scroll.PanningMode = PanningMode.None;
            finger.Capture(box);
            var (a, b) = WordAt(pos);
            anchor = a;
            box.Selection.Select(a, b);
            UpdateHandles();
        };
        box.AddHandler(UIElement.TouchDownEvent, new EventHandler<TouchEventArgs>((_, e) =>
        {
            if (finger is not null) return;
            finger = e.TouchDevice;
            down = e.GetTouchPoint(box).Position;
            hold.Start();
        }), true);
        box.AddHandler(UIElement.TouchMoveEvent, new EventHandler<TouchEventArgs>((_, e) =>
        {
            if (e.TouchDevice != finger) return;
            var p = e.GetTouchPoint(box).Position;
            if (!_touchSelecting)
            {
                if ((p - down).Length > 10) hold.Stop(); // a scroll or a swipe
                return;
            }
            e.Handled = true;
            if (anchor is not null && box.GetPositionFromPoint(p, true) is { } pos) box.Selection.Select(anchor, pos);
            // Near the top or bottom of the page: scroll along.
            var inView = e.GetTouchPoint(_scroll).Position.Y;
            if (inView < 56) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - 16);
            else if (inView > _scroll.ActualHeight - 56) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + 16);
        }), true);
        void End(TouchEventArgs e)
        {
            if (e.TouchDevice != finger) return;
            hold.Stop();
            finger = null;
            if (!_touchSelecting) return;
            _touchSelecting = false;
            _scroll.PanningMode = PanningMode.VerticalOnly;
            _suppressTapUntil = DateTime.Now.AddMilliseconds(700);
            box.ReleaseAllTouchCaptures();
            e.Handled = true;
            OnTextSelected();
        }
        box.AddHandler(UIElement.TouchUpEvent, new EventHandler<TouchEventArgs>((_, e) => End(e)), true);
        box.AddHandler(UIElement.LostTouchCaptureEvent, new EventHandler<TouchEventArgs>((_, e) => { if (_touchSelecting && e.TouchDevice == finger && e.TouchDevice.Captured is null) End(e); }), true);
    }

    /// <summary>The word around a position (letters, digits, apostrophes and hyphens inside one run of text).</summary>
    static (TextPointer Start, TextPointer End) WordAt(TextPointer p)
    {
        static bool Word(char c) => char.IsLetterOrDigit(c) || c is '\'' or '’' or '-';
        var start = p;
        for (int i = 0; i < 64; i++)
        {
            var t = start.GetTextInRun(LogicalDirection.Backward);
            if (t.Length == 0 || !Word(t[^1]) || start.GetPositionAtOffset(-1) is not { } back) break;
            start = back;
        }
        var end = p;
        for (int i = 0; i < 64; i++)
        {
            var t = end.GetTextInRun(LogicalDirection.Forward);
            if (t.Length == 0 || !Word(t[0]) || end.GetPositionAtOffset(1) is not { } fwd) break;
            end = fwd;
        }
        return start.CompareTo(end) == 0 && p.GetPositionAtOffset(1) is { } one ? (p, one) : (start, end);
    }

    // ───────── selection handles ─────────

    void SetupSelectionHandles()
    {
        _startHandle = MakeHandle(isStart: true);
        _endHandle = MakeHandle(isStart: false);
        _handleLayer.Children.Add(_startHandle);
        _handleLayer.Children.Add(_endHandle);
        // Above the page, below the verse bar and buttons.
        _readHost.Children.Insert(1, _handleLayer);
        _scroll.ScrollChanged += (_, _) => UpdateHandles();
        _readHost.SizeChanged += (_, _) => UpdateHandles();
        UpdateHandles();
    }

    bool IsSelectionHandle(DependencyObject? d)
    {
        for (; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d == _startHandle || d == _endHandle) return true;
        return false;
    }

    /// <summary>A round drag handle (44 px to touch, 20 px to see) under one end of the selection.</summary>
    FrameworkElement MakeHandle(bool isStart)
    {
        var dot = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Accent, BorderBrush = Brushes.White, BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
        var stem = new Border { Width = 2, Height = 8, Background = Accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        var g = new Grid { Width = 44, Height = 44, Background = Brushes.Transparent, Visibility = Visibility.Collapsed, Cursor = Cursors.SizeWE };
        g.Children.Add(stem);
        g.Children.Add(dot);
        AutomationProperties.SetName(g, isStart ? "Selection start" : "Selection end");
        Stylus.SetIsPressAndHoldEnabled(g, false);
        bool dragging = false;
        g.MouseLeftButtonDown += (_, e) => { dragging = g.CaptureMouse(); e.Handled = true; };
        g.MouseMove += (_, e) =>
        {
            if (!dragging || _docBox is null) return;
            // Aim at the line above the handle (where the finger can't hide it).
            var p = e.GetPosition(_docBox);
            p.Y -= Math.Max(10, S.FontSize * 0.7);
            if (_docBox.GetPositionFromPoint(p, true) is not { } pos) return;
            var sel = _docBox.Selection;
            if (isStart) sel.Select(sel.End, pos); else sel.Select(sel.Start, pos);
            if (sel.IsEmpty && pos.GetPositionAtOffset(isStart ? -1 : 1) is { } one) sel.Select(pos, one);
            var y = e.GetPosition(_scroll).Y;
            if (y < 40) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - 12);
            else if (y > _scroll.ActualHeight - 40) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + 12);
        };
        g.MouseLeftButtonUp += (_, e) =>
        {
            if (!dragging) return;
            dragging = false;
            g.ReleaseMouseCapture();
            e.Handled = true;
            if (!_docBox.Selection.IsEmpty) OnTextSelected();
        };
        g.LostMouseCapture += (_, _) => dragging = false;
        return g;
    }

    /// <summary>Puts the handles under the ends of the selection (hidden when there's none or an end is off screen).</summary>
    void UpdateHandles()
    {
        if (_startHandle is null) return;
        bool show = _tab == 1 && _docBox is { IsLoaded: true } box && !box.Selection.IsEmpty;
        if (show)
        {
            try
            {
                var box2 = _docBox!;
                var a = box2.Selection.Start.GetCharacterRect(LogicalDirection.Forward);
                var b = box2.Selection.End.GetCharacterRect(LogicalDirection.Backward);
                show = Place(_startHandle, a.IsEmpty ? null : box2.TranslatePoint(a.BottomLeft, _handleLayer));
                show &= Place(_endHandle, b.IsEmpty ? null : box2.TranslatePoint(b.BottomRight, _handleLayer));
                return;
            }
            catch (InvalidOperationException) { }
        }
        _startHandle.Visibility = _endHandle.Visibility = Visibility.Collapsed;

        bool Place(FrameworkElement h, Point? at)
        {
            if (at is not { } p || p.Y < 0 || p.Y > _handleLayer.ActualHeight || p.X < -20 || p.X > _handleLayer.ActualWidth + 20)
            {
                h.Visibility = Visibility.Collapsed;
                return false;
            }
            Canvas.SetLeft(h, p.X - 22);
            Canvas.SetTop(h, p.Y);
            h.Visibility = Visibility.Visible;
            return true;
        }
    }
}
