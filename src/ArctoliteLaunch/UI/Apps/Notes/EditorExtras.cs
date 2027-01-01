using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Arctolite.Core.Apps.Notes;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Indentation;
using ICSharpCode.AvalonEdit.Rendering;

namespace Arctolite.UI.Apps.Notes;

/// <summary>Faint vertical lines at each indent level (blank lines continue the guides around them).</summary>
sealed class IndentGuides : IBackgroundRenderer
{
    public Pen Pen { get; set; } = new(Brushes.Gray, 1);
    public int TabSize { get; set; } = 4;
    public bool Enabled { get; set; } = true;
    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (!Enabled || textView.Document is null || !textView.VisualLinesValid) return;
        var doc = textView.Document;
        double unit = TabSize * textView.WideSpaceWidth;
        if (unit < 2) return;
        foreach (var vl in textView.VisualLines)
        {
            var line = vl.FirstDocumentLine;
            int cols = Indent(doc, line);
            if (cols < 0) cols = BlankIndent(doc, line);
            double top = vl.VisualTop - textView.ScrollOffset.Y, bottom = top + vl.Height;
            for (int level = 1; level * TabSize < cols + (cols % TabSize == 0 ? 0 : 1) && level < 40; level++)
            {
                double x = Math.Round(level * unit - textView.ScrollOffset.X) + 0.5;
                if (x < 1) continue;
                dc.DrawLine(Pen, new Point(x, top), new Point(x, bottom));
            }
        }
    }

    /// <summary>The indent in columns, or -1 for a blank line.</summary>
    int Indent(TextDocument doc, DocumentLine line)
    {
        int col = 0;
        for (int i = line.Offset; i < line.EndOffset; i++)
        {
            char c = doc.GetCharAt(i);
            if (c == ' ') col++;
            else if (c == '\t') col += TabSize - col % TabSize;
            else return col;
        }
        return -1;
    }

    int BlankIndent(TextDocument doc, DocumentLine line)
    {
        int before = 0, after = 0;
        var p = line.PreviousLine;
        for (int n = 0; p is not null && n < 100; n++, p = p.PreviousLine) { int i = Indent(doc, p); if (i >= 0) { before = i; break; } }
        var q = line.NextLine;
        for (int n = 0; q is not null && n < 100; n++, q = q.NextLine) { int i = Indent(doc, q); if (i >= 0) { after = i; break; } }
        return Math.Min(before, after);
    }
}

/// <summary>Outlines the bracket next to the caret and its partner.</summary>
sealed class BracketHighlighter : IBackgroundRenderer
{
    readonly TextArea _area;
    (int a, int b)? _match;
    public Pen Pen { get; set; } = new(Brushes.Gray, 1);
    public Brush Fill { get; set; } = Brushes.Transparent;
    public KnownLayer Layer => KnownLayer.Selection;

    public BracketHighlighter(TextArea area)
    {
        _area = area;
        area.Caret.PositionChanged += (_, _) => Update();
    }

    public void Update()
    {
        var old = _match;
        _match = Find(_area.Document, _area.Caret.Offset);
        if (old != _match) _area.TextView.InvalidateLayer(Layer);
    }

    static (int, int)? Find(TextDocument? doc, int caret)
    {
        if (doc is null) return null;
        const string open = "([{", close = ")]}";
        foreach (var at in new[] { caret - 1, caret })
        {
            if (at < 0 || at >= doc.TextLength) continue;
            char c = doc.GetCharAt(at);
            int k = open.IndexOf(c);
            if (k >= 0) { var m = Scan(doc, at, +1, c, close[k]); if (m >= 0) return (at, m); continue; }
            k = close.IndexOf(c);
            if (k >= 0) { var m = Scan(doc, at, -1, c, open[k]); if (m >= 0) return (m, at); }
        }
        return null;
    }

    static int Scan(TextDocument doc, int from, int dir, char self, char partner)
    {
        int depth = 0;
        for (int i = from, n = 0; i >= 0 && i < doc.TextLength && n < 200_000; i += dir, n++)
        {
            char c = doc.GetCharAt(i);
            if (c == self) depth++;
            else if (c == partner && --depth == 0) return i;
        }
        return -1;
    }

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (_match is not { } m || textView.Document is null) return;
        foreach (var off in new[] { m.a, m.b })
        {
            if (off >= textView.Document.TextLength) continue;
            foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = off, Length = 1 }))
                dc.DrawRoundedRectangle(Fill, Pen, new Rect(r.X - 0.5, r.Y + 0.5, r.Width + 1, r.Height - 1), 2, 2);
        }
    }
}

/// <summary>Highlights every match of the find bar's search in the visible part of the document.</summary>
sealed class SearchHighlighter : IBackgroundRenderer
{
    public Regex? Pattern { get; set; }
    public Brush Fill { get; set; } = Brushes.Yellow;
    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (Pattern is null || textView.Document is null || !textView.VisualLinesValid || textView.VisualLines.Count == 0) return;
        int start = textView.VisualLines[0].FirstDocumentLine.Offset;
        int end = textView.VisualLines[^1].LastDocumentLine.EndOffset;
        var text = textView.Document.GetText(start, end - start);
        try
        {
            int n = 0;
            foreach (Match m in Pattern.Matches(text))
            {
                if (m.Length == 0 || ++n > 2000) continue;
                var seg = new TextSegment { StartOffset = start + m.Index, Length = m.Length };
                foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(textView, seg))
                    dc.DrawRoundedRectangle(Fill, null, r, 2, 2);
            }
        }
        catch (RegexMatchTimeoutException) { }
    }
}

/// <summary>
/// Indents a new line like the one above it, one level deeper after an opening bracket or a colon (Python, YAML).
/// </summary>
sealed class SmartIndent : DefaultIndentationStrategy
{
    readonly Func<string> _unit;
    public SmartIndent(Func<string> unit) => _unit = unit;

    public override void IndentLine(TextDocument document, DocumentLine line)
    {
        base.IndentLine(document, line);
        var prev = line.PreviousLine;
        if (prev is null) return;
        var t = document.GetText(prev).TrimEnd();
        if (t.EndsWith('{') || t.EndsWith('[') || t.EndsWith('(') || (t.EndsWith(':') && !t.TrimStart().StartsWith("//") && !t.TrimStart().StartsWith('#')))
        {
            var ws = TextUtilities.GetWhitespaceAfter(document, line.Offset);
            document.Insert(ws.EndOffset, _unit());
        }
    }
}

/// <summary>
/// Sublime-style multiple selections on top of AvalonEdit (which has one caret, plus rectangular Alt+drag
/// selection). Extra carets/selections are kept as text anchors and drawn here; typing, Backspace, Delete, Enter,
/// Tab, paste, cut and plain caret movement (arrows, Home, End) act on all of them in one undo step. Anything else
/// (a click, Shift+arrows, Esc) goes back to a single caret.
/// </summary>
sealed class MultiCaret : IBackgroundRenderer
{
    readonly TextArea _area;
    readonly List<(TextAnchor start, TextAnchor end)> _extra = new();
    bool _wholeWord;
    public Brush SelectionFill { get; set; } = Brushes.SteelBlue;
    public Brush CaretBrush { get; set; } = Brushes.White;
    public Func<string> IndentUnit { get; set; } = () => "    ";
    public KnownLayer Layer => KnownLayer.Selection;
    public bool Active => _extra.Count > 0;
    public int Count => _extra.Count + 1;
    public event Action? Changed;

    public MultiCaret(TextArea area)
    {
        _area = area;
        area.TextEntering += OnTextEntering;
        area.PreviewKeyDown += OnPreviewKeyDown;
        area.PreviewMouseLeftButtonDown += OnMouseDown;
        area.DocumentChanged += (_, _) => Clear();
    }

    public void Clear()
    {
        if (_extra.Count == 0) return;
        _extra.Clear();
        _wholeWord = false;
        Refresh();
    }

    void Refresh()
    {
        _area.TextView.InvalidateLayer(KnownLayer.Selection);
        Changed?.Invoke();
    }

    TextDocument Doc => _area.Document;

    (int s, int e) Primary()
    {
        var sel = _area.Selection;
        if (!sel.IsEmpty && sel.SurroundingSegment is { } seg) return (seg.Offset, seg.EndOffset);
        return (_area.Caret.Offset, _area.Caret.Offset);
    }

    void AddExtra(int s, int e)
    {
        var a = Doc.CreateAnchor(s); a.SurviveDeletion = true;
        var b = Doc.CreateAnchor(e); b.SurviveDeletion = true;
        _extra.Add((a, b));
    }

    void SetPrimary(int s, int e)
    {
        _area.Caret.Offset = e;
        _area.Selection = s == e ? Selection.Create(_area, e, e) : Selection.Create(_area, s, e);
        _area.Caret.BringCaretToView();
    }

    /// <summary>All ranges, sorted and with overlaps merged; the index of the primary one comes back too.</summary>
    List<(int s, int e)> Ranges(out int primary)
    {
        var p = Primary();
        var list = _extra.Where(x => !x.start.IsDeleted && !x.end.IsDeleted).Select(x => (Math.Min(x.start.Offset, x.end.Offset), Math.Max(x.start.Offset, x.end.Offset))).ToList();
        list.Add(p);
        list = list.Distinct().OrderBy(r => r.Item1).ThenBy(r => r.Item2).ToList();
        var merged = new List<(int s, int e)>();
        foreach (var r in list)
        {
            if (merged.Count > 0 && r.Item1 < merged[^1].e)
                merged[^1] = (merged[^1].s, Math.Max(merged[^1].e, r.Item2));
            else merged.Add(r);
        }
        primary = merged.FindIndex(r => r.s <= p.s && r.e >= p.e);
        if (primary < 0) primary = merged.Count - 1;
        return merged;
    }

    /// <summary>Replaces each range (as chosen by <paramref name="edit"/>) in one undo step; carets end after the new text.</summary>
    void Edit(Func<int, (int s, int e), (int s, int e, string text)> edit)
    {
        var ranges = Ranges(out int primary);
        var plan = ranges.Select((r, i) => edit(i, r)).ToList();
        Doc.BeginUpdate();
        try
        {
            for (int i = plan.Count - 1; i >= 0; i--)
            {
                var (s, e, t) = plan[i];
                s = Math.Clamp(s, 0, Doc.TextLength); e = Math.Clamp(e, s, Doc.TextLength);
                Doc.Replace(s, e - s, t);
            }
        }
        finally { Doc.EndUpdate(); }
        var carets = new List<int>();
        int delta = 0;
        foreach (var (s, e, t) in plan)
        {
            carets.Add(s + delta + t.Length);
            delta += t.Length - (e - s);
        }
        _extra.Clear();
        for (int i = 0; i < carets.Count; i++) if (i != primary) AddExtra(carets[i], carets[i]);
        SetPrimary(carets[primary], carets[primary]);
        Refresh();
    }

    void Move(Func<(int s, int e), int> to)
    {
        var ranges = Ranges(out int primary);
        var carets = ranges.Select(to).ToList();
        _extra.Clear();
        for (int i = 0; i < carets.Count; i++) if (i != primary) AddExtra(carets[i], carets[i]);
        SetPrimary(carets[primary], carets[primary]);
        Refresh();
    }

    void OnTextEntering(object? sender, TextCompositionEventArgs e)
    {
        if (!Active || string.IsNullOrEmpty(e.Text)) return;
        e.Handled = true;
        var text = e.Text is "\r" or "\n" or "\r\n" ? NewLine() : e.Text;
        Edit((_, r) => (r.s, r.e, text));
    }

    string NewLine() => TextUtilities.GetNewLineFromDocument(Doc, 1);

    void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (!Active) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
        if (mods == ModifierKeys.None)
        {
            switch (key)
            {
                case Key.Back: e.Handled = true; Edit((_, r) => r.s != r.e ? (r.s, r.e, "") : (PrevCaret(r.s), r.s, "")); return;
                case Key.Delete: e.Handled = true; Edit((_, r) => r.s != r.e ? (r.s, r.e, "") : (r.s, NextCaret(r.s), "")); return;
                case Key.Tab: e.Handled = true; Edit((_, r) => (r.s, r.e, IndentUnit())); return;
                case Key.Left: e.Handled = true; Move(r => r.s != r.e ? r.s : PrevCaret(r.s)); return;
                case Key.Right: e.Handled = true; Move(r => r.s != r.e ? r.e : NextCaret(r.e)); return;
                case Key.Home: e.Handled = true; Move(r => LineHome(r.s)); return;
                case Key.End: e.Handled = true; Move(r => Doc.GetLineByOffset(r.e).EndOffset); return;
                case Key.Up: e.Handled = true; Move(r => Vertical(r.e, -1)); return;
                case Key.Down: e.Handled = true; Move(r => Vertical(r.e, +1)); return;
                case Key.Escape: e.Handled = true; Clear(); return;
            }
        }
        if (mods == ModifierKeys.Control && key == Key.V) { e.Handled = true; Paste(); return; }
        if (mods == ModifierKeys.Control && key == Key.C) { e.Handled = true; CopySelections(cut: false); return; }
        if (mods == ModifierKeys.Control && key == Key.X) { e.Handled = true; CopySelections(cut: true); return; }
        if (mods == ModifierKeys.Control && key is Key.D or Key.Z or Key.Y or Key.A) { if (key != Key.D) Clear(); return; }
        if (mods.HasFlag(ModifierKeys.Shift) || mods == ModifierKeys.Control || mods == ModifierKeys.Alt) Clear();
    }

    void OnMouseDown(object? sender, MouseButtonEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Control && e.ClickCount == 1)
        {
            // Ctrl+click adds a caret (Ctrl+click again on a caret's spot keeps just one there).
            var pos = _area.TextView.GetPositionFloor(e.GetPosition(_area.TextView) + _area.TextView.ScrollOffset);
            if (pos is null) return;
            e.Handled = true;
            _area.Focus();
            int off = Doc.GetOffset(pos.Value.Location);
            var (s, en) = Primary();
            AddExtra(s, en);
            SetPrimary(off, off);
            Refresh();
            return;
        }
        if (!mods.HasFlag(ModifierKeys.Alt)) Clear();
    }

    int PrevCaret(int off)
    {
        if (off <= 0) return 0;
        if (off >= 2 && Doc.GetCharAt(off - 1) == '\n' && Doc.GetCharAt(off - 2) == '\r') return off - 2;
        return off - 1;
    }

    int NextCaret(int off)
    {
        if (off >= Doc.TextLength) return Doc.TextLength;
        if (Doc.GetCharAt(off) == '\r' && off + 1 < Doc.TextLength && Doc.GetCharAt(off + 1) == '\n') return off + 2;
        return off + 1;
    }

    int LineHome(int off)
    {
        var line = Doc.GetLineByOffset(off);
        var ws = TextUtilities.GetWhitespaceAfter(Doc, line.Offset);
        return off == ws.EndOffset ? line.Offset : ws.EndOffset;
    }

    int Vertical(int off, int dir)
    {
        var line = Doc.GetLineByOffset(off);
        int col = off - line.Offset;
        var target = dir < 0 ? line.PreviousLine : line.NextLine;
        if (target is null) return dir < 0 ? line.Offset : line.EndOffset;
        return target.Offset + Math.Min(col, target.Length);
    }

    void Paste()
    {
        string text;
        try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch { return; }
        if (text.Length == 0) return;
        var ranges = Ranges(out _);
        var lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        // As many lines as carets: one line each (like Sublime); otherwise everything at every caret.
        if (lines.Length == ranges.Count && lines.Length > 1) Edit((i, r) => (r.s, r.e, lines[i]));
        else Edit((_, r) => (r.s, r.e, text));
    }

    void CopySelections(bool cut)
    {
        var ranges = Ranges(out _);
        var parts = ranges.Select(r => r.s == r.e ? Doc.GetText(Doc.GetLineByOffset(r.s)) : Doc.GetText(r.s, r.e - r.s));
        try { Clipboard.SetText(string.Join(Environment.NewLine, parts)); } catch { }
        if (cut) Edit((_, r) => (r.s, r.e, ""));
    }

    // ───────── adding selections ─────────

    static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

    (int s, int e) WordAt(int off)
    {
        int s = off, e = off;
        while (s > 0 && IsWord(Doc.GetCharAt(s - 1))) s--;
        while (e < Doc.TextLength && IsWord(Doc.GetCharAt(e))) e++;
        return (s, e);
    }

    /// <summary>
    /// Ctrl+D: selects the word at the caret; again, adds the next place the selected text appears (wrapping round).
    /// Returns false when there's nothing more to add.
    /// </summary>
    public bool SelectNext()
    {
        var (s, e) = Primary();
        if (s == e)
        {
            var w = WordAt(s);
            if (w.s == w.e) return false;
            _wholeWord = true;
            SetPrimary(w.s, w.e);
            Refresh();
            return true;
        }
        if (!Active) _wholeWord = _wholeWord && Doc.GetText(s, e - s).All(IsWord);
        var needle = Doc.GetText(s, e - s);
        var taken = Ranges(out _);
        int from = taken.Max(r => r.e);
        var hit = FindFrom(needle, from, taken) ?? FindFrom(needle, 0, taken);
        if (hit is not { } h) return false;
        AddExtra(s, e);
        SetPrimary(h, h + needle.Length);
        Refresh();
        return true;
    }

    int? FindFrom(string needle, int from, List<(int s, int e)> taken)
    {
        var text = Doc.Text;
        for (int i = text.IndexOf(needle, Math.Min(from, text.Length), StringComparison.Ordinal); i >= 0; i = i + 1 < text.Length ? text.IndexOf(needle, i + 1, StringComparison.Ordinal) : -1)
        {
            if (taken.Any(r => r.s == i)) continue;
            if (_wholeWord && ((i > 0 && IsWord(text[i - 1])) || (i + needle.Length < text.Length && IsWord(text[i + needle.Length])))) continue;
            return i;
        }
        return null;
    }

    /// <summary>Selects exactly these ranges (the first becomes the main selection).</summary>
    public void SetSelections(IReadOnlyList<(int s, int e)> ranges)
    {
        if (ranges.Count == 0) return;
        _extra.Clear();
        for (int i = 1; i < ranges.Count; i++) AddExtra(ranges[i].s, ranges[i].e);
        SetPrimary(ranges[0].s, ranges[0].e);
        Refresh();
    }

    /// <summary>Alt+F3: selects every place the selected text (or the word at the caret) appears.</summary>
    public int SelectAll()
    {
        var (s, e) = Primary();
        if (s == e) { var w = WordAt(s); if (w.s == w.e) return 0; _wholeWord = true; s = w.s; e = w.e; SetPrimary(s, e); }
        var needle = Doc.GetText(s, e - s);
        _extra.Clear();
        var text = Doc.Text;
        for (int i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = i + 1 < text.Length ? text.IndexOf(needle, i + 1, StringComparison.Ordinal) : -1)
        {
            if (i == s) continue;
            if (_wholeWord && ((i > 0 && IsWord(text[i - 1])) || (i + needle.Length < text.Length && IsWord(text[i + needle.Length])))) continue;
            AddExtra(i, i + needle.Length);
            if (_extra.Count > 5000) break;
        }
        Refresh();
        return Count;
    }

    /// <summary>Ctrl+Shift+L: one selection per line of the current selection, each with a caret at its end.</summary>
    public void SplitIntoLines()
    {
        var (s, e) = Primary();
        if (s == e) return;
        var first = Doc.GetLineByOffset(s);
        var last = Doc.GetLineByOffset(e);
        if (first == last) return;
        _extra.Clear();
        (int s, int e) lastRange = default;
        for (var line = first; line is not null; line = line.NextLine)
        {
            int a = Math.Max(s, line.Offset), b = Math.Min(e, line.EndOffset);
            if (line == last) { lastRange = (a, b); break; }
            AddExtra(a, b);
        }
        SetPrimary(lastRange.s, lastRange.e);
        Refresh();
    }

    /// <summary>Ctrl+Alt+↑/↓: adds a caret on the line above the top caret (or below the bottom one).</summary>
    public void AddCaretVertical(int dir)
    {
        var ranges = Ranges(out _);
        var edge = dir < 0 ? ranges[0] : ranges[^1];
        var line = Doc.GetLineByOffset(edge.e);
        var target = dir < 0 ? line.PreviousLine : line.NextLine;
        if (target is null) return;
        int col = _area.Caret.Offset - Doc.GetLineByOffset(_area.Caret.Offset).Offset;
        int off = target.Offset + Math.Min(col, target.Length);
        var (ps, pe) = Primary();
        AddExtra(ps, pe);
        SetPrimary(off, off);
        Refresh();
    }

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (_extra.Count == 0 || textView.Document is null || !textView.VisualLinesValid || textView.VisualLines.Count == 0) return;
        int first = textView.VisualLines[0].FirstDocumentLine.Offset, last = textView.VisualLines[^1].LastDocumentLine.EndOffset;
        foreach (var (a, b) in _extra)
        {
            if (a.IsDeleted || b.IsDeleted) continue;
            int s = Math.Min(a.Offset, b.Offset), e = Math.Max(a.Offset, b.Offset);
            if (e < first || s > last) continue; // off screen
            if (e > s)
                foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = s, EndOffset = e }))
                    dc.DrawRectangle(SelectionFill, null, r);
            var loc = textView.Document.GetLocation(e);
            var p = textView.GetVisualPosition(new TextViewPosition(loc), VisualYPosition.LineTop) - textView.ScrollOffset;
            var pb = textView.GetVisualPosition(new TextViewPosition(loc), VisualYPosition.LineBottom) - textView.ScrollOffset;
            dc.DrawRectangle(CaretBrush, null, new Rect(Math.Round(p.X), p.Y, 2, Math.Max(1, pb.Y - p.Y)));
        }
    }
}

/// <summary>
/// Touch for the editor (AvalonEdit only understands the mouse): drag to scroll with a little momentum, tap to place
/// the caret, double-tap to select a word, press and hold then drag to select, pinch to zoom the text.
/// </summary>
sealed class EditorTouch
{
    readonly TextEditor _ed;
    readonly Action<double> _zoomBy;
    readonly Dictionary<int, Point> _points = new();
    Point _start, _last;
    DateTime _downAt, _lastTap;
    Point _lastTapPos;
    bool _moved, _selecting, _pinching;
    double _pinchDist;
    double _velocity;
    DateTime _lastMove;
    readonly System.Windows.Threading.DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(480) };
    readonly System.Windows.Threading.DispatcherTimer _fling = new() { Interval = TimeSpan.FromMilliseconds(16) };
    int _anchor;

    /// <summary>A single tap placed the caret at this offset.</summary>
    public Action<int>? Tapped;

    public EditorTouch(TextEditor ed, Action<double> zoomBy)
    {
        _ed = ed;
        _zoomBy = zoomBy;
        var area = ed.TextArea;
        area.TouchDown += OnDown;
        area.TouchMove += OnMove;
        area.TouchUp += OnUp;
        area.LostTouchCapture += (_, e) => { _points.Remove(e.TouchDevice.Id); if (_points.Count == 0) _pinching = false; };
        _hold.Tick += (_, _) => OnHold();
        _fling.Tick += (_, _) => Fling();
    }

    TextArea Area => _ed.TextArea;

    int? OffsetAt(Point inArea)
    {
        var tv = Area.TextView;
        var p = Area.TranslatePoint(inArea, tv);
        var pos = tv.GetPositionFloor(p + tv.ScrollOffset);
        return pos is null ? null : Area.Document.GetOffset(pos.Value.Location);
    }

    void OnDown(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        Area.CaptureTouch(e.TouchDevice);
        var p = e.GetTouchPoint(Area).Position;
        _points[e.TouchDevice.Id] = p;
        _fling.Stop();
        if (_points.Count == 2)
        {
            _hold.Stop();
            _pinching = true;
            _selecting = false;
            var pts = _points.Values.ToList();
            _pinchDist = (pts[0] - pts[1]).Length;
            return;
        }
        if (_points.Count > 2) return;
        _start = _last = p;
        _downAt = _lastMove = DateTime.UtcNow;
        _moved = false;
        _selecting = false;
        _velocity = 0;
        _hold.Start();
    }

    void OnMove(object? sender, TouchEventArgs e)
    {
        if (!_points.ContainsKey(e.TouchDevice.Id)) return;
        e.Handled = true;
        var p = e.GetTouchPoint(Area).Position;
        _points[e.TouchDevice.Id] = p;
        if (_pinching)
        {
            if (_points.Count < 2) return;
            var pts = _points.Values.ToList();
            double d = (pts[0] - pts[1]).Length;
            if (_pinchDist > 10 && d > 10 && Math.Abs(d / _pinchDist - 1) > 0.08) { _zoomBy(d / _pinchDist); _pinchDist = d; }
            return;
        }
        if (_selecting)
        {
            if (OffsetAt(p) is { } off)
            {
                Area.Caret.Offset = off;
                Area.Selection = Selection.Create(Area, Math.Min(_anchor, off), Math.Max(_anchor, off));
                Area.Caret.BringCaretToView();
            }
            return;
        }
        if (!_moved && (p - _start).Length < 8) return;
        _moved = true;
        _hold.Stop();
        var now = DateTime.UtcNow;
        double dy = _last.Y - p.Y, dx = _last.X - p.X;
        double dt = Math.Max(1, (now - _lastMove).TotalMilliseconds);
        _velocity = 0.7 * _velocity + 0.3 * (dy / dt * 16);
        _lastMove = now;
        _ed.ScrollToVerticalOffset(_ed.VerticalOffset + dy);
        if (!_ed.WordWrap) _ed.ScrollToHorizontalOffset(Math.Max(0, _ed.HorizontalOffset + dx));
        _last = p;
    }

    void OnUp(object? sender, TouchEventArgs e)
    {
        if (!_points.Remove(e.TouchDevice.Id)) return;
        e.Handled = true;
        Area.ReleaseTouchCapture(e.TouchDevice);
        _hold.Stop();
        if (_pinching) { if (_points.Count == 0) _pinching = false; return; }
        if (_selecting) { _selecting = false; return; }
        if (_moved)
        {
            if ((DateTime.UtcNow - _lastMove).TotalMilliseconds < 80 && Math.Abs(_velocity) > 2) _fling.Start();
            return;
        }
        // A tap: place the caret (a quick second tap selects the word).
        var p = e.GetTouchPoint(Area).Position;
        Area.Focus();
        if (OffsetAt(p) is not { } off) return;
        bool dbl = (DateTime.UtcNow - _lastTap).TotalMilliseconds < 400 && (p - _lastTapPos).Length < 24;
        _lastTap = DateTime.UtcNow;
        _lastTapPos = p;
        if (dbl) SelectWord(off);
        else { Area.ClearSelection(); Area.Caret.Offset = off; Tapped?.Invoke(off); }
    }

    void OnHold()
    {
        _hold.Stop();
        if (_moved || _pinching || _points.Count != 1) return;
        if (OffsetAt(_start) is not { } off) return;
        _selecting = true;
        Area.Focus();
        SelectWord(off);
        _anchor = Area.Selection.IsEmpty ? off : Area.Selection.SurroundingSegment.Offset;
    }

    void SelectWord(int off)
    {
        var doc = Area.Document;
        int s = off, e = off;
        while (s > 0 && (char.IsLetterOrDigit(doc.GetCharAt(s - 1)) || doc.GetCharAt(s - 1) == '_')) s--;
        while (e < doc.TextLength && (char.IsLetterOrDigit(doc.GetCharAt(e)) || doc.GetCharAt(e) == '_')) e++;
        Area.Caret.Offset = e;
        Area.Selection = Selection.Create(Area, s, e);
    }

    void Fling()
    {
        _velocity *= 0.95;
        if (Math.Abs(_velocity) < 0.5) { _fling.Stop(); return; }
        _ed.ScrollToVerticalOffset(Math.Max(0, _ed.VerticalOffset + _velocity));
    }
}
