using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Bible;
using Arctolite.Services;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;

namespace Arctolite.UI.Apps.Bible;

/// <summary>The colours and measures of the scripture on screen.</summary>
sealed record ScriptureStyle(Typeface Face, double Size, double Line, bool Numbers, bool RedLetters, IBrush Ink, IBrush Sub, IBrush Red, IBrush Mark, IBrush Selection, IBrush Dots, IBrush Note);

/// <summary>Where a verse is in its paragraph's text: its number, its words, then marks and the space after it.</summary>
readonly record struct VersePiece(Verse Verse, int Start, int Words, int WordsEnd, int End) { public int Number => Verse.Number; }

/// <summary>
/// One paragraph of scripture (one or more verses), drawn with one text layout: highlights behind the words, the
/// selection, verse numbers, words of Jesus in red, a dotted line under selected verses, marks for notes and bookmarks.
/// Every paragraph is a control of its own, so a long chapter scrolls by moving what's drawn, not by drawing it again.
/// </summary>
sealed class ScriptureBlock : Control
{
    readonly ScriptureSheet _sheet; readonly ScriptureStyle _st; readonly double _gap; readonly List<VersePiece> _verses = new(); readonly List<(int At, string Glyph)> _marks = new(); readonly string _text;
    readonly List<(int Start, int Length, int Kind)> _runs = new(); /* 0 red, 1 a number, 2 a footnote's letter */ readonly List<(int At, Verse Verse, int Index)> _notes = new(); TextLayout? _layout; double _width = -1;
    public int Stream { get; } public int Index { get; internal set; } public IReadOnlyList<VersePiece> Verses => _verses; public string FullText => _text;

    public ScriptureBlock(ScriptureSheet sheet, int stream, IEnumerable<Verse> verses, double gap)
    {
        _sheet = sheet; _st = sheet.Style; Stream = stream; _gap = gap; Cursor = Cursors.IBeam; var sb = new StringBuilder();
        foreach (var v in verses)
        {
            int start = sb.Length;
            if (_st.Numbers) { var n = v.Number.ToString(System.Globalization.CultureInfo.CurrentCulture); _runs.Add((start, n.Length + 1, 1)); sb.Append(n).Append('\u00a0'); }
            int words = sb.Length, from = 0; var cuts = new List<int>();
            // Each footnote's letter stands in the text, behind the word it's about.
            foreach (var n in sheet.Notes(v)) { int cut = Math.Clamp(n.At, from, v.Text.Length); sb.Append(v.Text, from, cut - from); from = cut; cuts.Add(cut); _notes.Add((sb.Length, v, n.Index)); _runs.Add((sb.Length, 1, 2)); sb.Append(n.Letter); }
            sb.Append(v.Text, from, v.Text.Length - from); int end = sb.Length; int Shift(int at, bool after) => words + at + cuts.Count(c => after ? c < at : c <= at);
            if (_st.RedLetters) { int at = 0; foreach (var (s0, l) in v.Red.OrderBy(r => r.Start)) { int s = Math.Clamp(s0, at, v.Text.Length), e = Math.Clamp(s0 + l, s, v.Text.Length); if (e > s) { int a = s; foreach (var c in cuts.Where(c => c > s && c < e).Distinct().Append(e)) { _runs.Add((Shift(a, false), Shift(c, true) - Shift(a, false), 0)); a = c; } } at = e; } }
            foreach (var g in sheet.Marks(v)) { _marks.Add((sb.Length + 1, g)); sb.Append('\u00a0').Append('\u2003'); }
            sb.Append(' '); _verses.Add(new(v, start, words, end, sb.Length));
        }
        _text = sb.ToString(); _runs.Sort((x, y) => x.Start.CompareTo(y.Start)); AutomationProperties.SetName(this, string.Concat(_text.Where((_, i) => !IsNote(i))).Trim());
    }

    TextLayout Lay(double width)
    {
        if (_layout is not null && Math.Abs(width - _width) < 0.5) return _layout;
        _layout?.Dispose(); _width = width; var face = _st.Face; var spans = new List<ValueSpan<TextRunProperties>>();
        var number = new GenericTextRunProperties(new Typeface(Skin.UiFont, FontStyle.Normal, FontWeight.SemiBold), _st.Size * 0.56, null, _st.Sub, null, BaselineAlignment.Superscript, null, null);
        var red = new GenericTextRunProperties(face, _st.Size, null, _st.Red, null, BaselineAlignment.Baseline, null, null);
        var note = new GenericTextRunProperties(new Typeface(Skin.UiFont, FontStyle.Normal, FontWeight.SemiBold), _st.Size * 0.6, null, _st.Note, null, BaselineAlignment.Superscript, null, null); foreach (var (s, l, k) in _runs) spans.Add(new(s, l, k == 1 ? number : k == 2 ? note : red));
        return _layout = new TextLayout(_text, face, _st.Size, _st.Ink, TextAlignment.Left, TextWrapping.Wrap, null, null, FlowDirection.LeftToRight, Math.Max(40, width), double.PositiveInfinity, _st.Line, 0, 0, null, spans);
    }
    protected override Size MeasureOverride(Size a) { double w = double.IsInfinity(a.Width) ? 700 : a.Width; return new Size(w, Math.Ceiling(Lay(w).Height) + _gap); }
    protected override Size ArrangeOverride(Size f) { Lay(f.Width); return f; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); _layout?.Dispose(); _layout = null; }

    /// <summary>The bands (one per line) that characters take up; close around the letters, not the whole line height.</summary>
    IEnumerable<(Rect Band, double Baseline)> Bands(int start, int end)
    {
        double y = 0;
        foreach (var line in Lay(_width > 0 ? _width : Bounds.Width).TextLines)
        {
            int a = Math.Max(start, line.FirstTextSourceIndex), b = Math.Min(end, line.FirstTextSourceIndex + line.Length);
            if (b > a)
            {
                double l = double.MaxValue, r = 0; foreach (var t in line.GetTextBounds(a, b - a)) { l = Math.Min(l, t.Rectangle.X); r = Math.Max(r, t.Rectangle.Right); } r = Math.Min(r, _width);
                double bl = y + line.Baseline; if (r > l) yield return (new Rect(l, bl - _st.Size * 0.98, r - l, _st.Size * 1.3), bl);
            }
            y += line.Height;
        }
    }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size)); var layout = Lay(Bounds.Width);
        for (int i = 0; i < _verses.Count; i++)
        {
            var v = _verses[i]; if (_sheet.Fill(v.Number) is not { } fill) continue; bool on = i + 1 < _verses.Count && ReferenceEquals(_sheet.Fill(_verses[i + 1].Number), fill);
            foreach (var (b, _) in Bands(v.Start, on ? v.End : v.End - 1)) dc.DrawRectangle(fill, null, on ? b : b.Inflate(new Thickness(0, 0, 2, 0)), 4, 4);
        }
        if (_sheet.SelectedIn(this) is { } sel) foreach (var (b, _) in Bands(sel.Start, sel.End)) dc.FillRectangle(_st.Selection, b);
        layout.Draw(dc, default);
        foreach (var v in _verses) if (_sheet.IsSelected(v.Number)) foreach (var (b, bl) in Bands(v.Words, v.WordsEnd)) { var pen = new Pen(_st.Dots, 2, new DashStyle([0, 2.2], 0), PenLineCap.Round); double y = Math.Round(bl + _st.Size * 0.24); dc.DrawLine(pen, new Point(b.X + 1, y), new Point(b.Right - 1, y)); }
        foreach (var (at, glyph) in _marks)
            if (Symbols.NameOf(glyph) is { } name && Bands(at, at + 1).FirstOrDefault() is { Baseline: > 0 } m) { double s = _st.Size * 0.72; var r = new Rect(m.Band.X + (m.Band.Width - s) / 2, m.Baseline - s * 0.98, s, s); if (Symbols.Picture(name, (int)Math.Ceiling(s * 2)) is { } pic) using (dc.PushOpacityMask(new ImageBrush(pic) { Stretch = Stretch.Fill }, r)) dc.FillRectangle(_st.Mark, r); }
    }

    /// <summary>The place in the text nearest to a point.</summary>
    public int At(Point p)
    {
        var l = Lay(_width); p = new Point(Math.Clamp(p.X, 0, Math.Max(0, _width)), Math.Clamp(p.Y, 0, Math.Max(0, l.Height - 1))); var h = l.HitTestPoint(p); return Math.Clamp(h.TextPosition + (h.IsTrailing && !char.IsHighSurrogate(_text[Math.Clamp(h.TextPosition, 0, _text.Length - 1)]) ? 1 : 0), 0, _text.Length);
    }
    bool IsNote(int i) { foreach (var n in _notes) if (n.At == i) return true; return false; }
    /// <summary>The footnote whose letter is under (or right beside) a point.</summary>
    public (Verse Verse, int Index)? NoteUnder(Point p) { foreach (var n in _notes) if (Bands(n.At, n.At + 1).FirstOrDefault() is { Baseline: > 0 } b && b.Band.Inflate(new Thickness(5, 8, 5, 4)).Contains(p)) return (n.Verse, n.Index); return null; }
    internal Point? PlaceOfNote(int i) => i < _notes.Count ? Bands(_notes[i].At, _notes[i].At + 1).First().Band.Center : null;
    public int VerseAt(int i) { foreach (var v in _verses) if (i < v.End) return v.Number; return _verses[^1].Number; }
    /// <summary>The verse under a point.</summary>
    public int VerseUnder(Point p) { var h = Lay(_width).HitTestPoint(p); return VerseAt(Math.Clamp(h.TextPosition, 0, _text.Length)); }
    /// <summary>A verse's lines, from the top of the first to the bottom of the last.</summary>
    public Rect? Place(int verse) { foreach (var v in _verses) if (v.Number == verse) { Rect? r = null; foreach (var (b, _) in Bands(v.Start, v.WordsEnd)) r = r is { } x ? x.Union(b) : b; return r; } return null; }
    /// <summary>The middle of a word of this text (for the checks).</summary>
    internal Point? PlaceOf(string word) { int i = _text.IndexOf(word, StringComparison.Ordinal); return i < 0 ? null : Bands(i, i + word.Length).First().Band.Center; }
    internal Rect? BandOf(int start, int end) => Bands(start, end).Select(b => (Rect?)b.Band).FirstOrDefault();
    public (int Start, int End) WordAt(int i)
    {
        static bool W(char c) => char.IsLetterOrDigit(c) || c is '\'' or '’' or '-'; i = Math.Clamp(i, 0, _text.Length - 1); { int l = i, r = i; while (l > 0 && !W(_text[l])) l--; while (r < _text.Length - 1 && !W(_text[r])) r++; i = W(_text[l]) && (!W(_text[r]) || i - l <= r - i) ? l : r; } int a = i, b = i; while (a > 0 && W(_text[a - 1])) a--; while (b < _text.Length && W(_text[b])) b++; return a == b ? (i, i + 1) : (a, b);
    }
    /// <summary>The scripture between two places: no verse numbers, no marks.</summary>
    public string Words(int start, int end) { var sb = new StringBuilder(); foreach (var v in _verses) { int a = Math.Max(start, v.Words), b = Math.Min(end, v.WordsEnd); if (b > a) { for (int i = a; i < b; i++) if (!IsNote(i)) sb.Append(_text[i]); if (b == v.WordsEnd) sb.Append(' '); } } return sb.ToString(); }
    public IEnumerable<int> VersesIn(int start, int end) => _verses.Where(v => Math.Min(end, v.WordsEnd) > Math.Max(start, v.Words)).Select(v => v.Number);
}

/// <summary>
/// Selecting in a chapter with the mouse: a click picks a verse (shift-click: all from the last one), dragging selects
/// words across paragraphs and columns, a double click a word, a triple click the verse, a right click opens the menu.
/// </summary>
sealed class ScriptureSheet(ScriptureStyle style)
{
    readonly List<ScriptureBlock> _blocks = new();
    public ScriptureStyle Style { get; } = style; public IReadOnlyList<ScriptureBlock> Blocks => _blocks;
    /// <summary>A verse's background (its highlight, or the tint while it's read aloud).</summary>
    public Func<int, IBrush?> Fill { get; init; } = _ => null; public Func<Verse, IEnumerable<string>> Marks { get; init; } = _ => []; public SortedSet<int> Selected { get; init; } = new();
    /// <summary>A verse's footnotes: where each stands, its letter, and which one it is.</summary>
    public Func<Verse, IEnumerable<(int At, char Letter, int Index)>> Notes { get; init; } = _ => []; public Action<Verse, int>? NoteClicked;
    public Action<int, bool>? Clicked; public Action<int>? Menu; public Action? TextChanged; public ScrollViewer? Scroll;
    ScriptureBlock? _a, _f; int _ai, _fi; bool _down, _drag; Point _at; ScriptureBlock? _on; DispatcherTimer? _edge; Point _last;

    public bool IsSelected(int verse) => !HasText && Selected.Contains(verse);
    public bool HasText => _a is not null && _f is not null && (_a != _f || _ai != _fi);
    /// <summary>Which translation the selected words are in: 0 the first, 1 the second one beside it.</summary>
    public int Stream => _a?.Stream ?? 0;
    public ScriptureBlock Add(int stream, IEnumerable<Verse> verses, double gap)
    {
        var b = new ScriptureBlock(this, stream, verses, gap) { Index = _blocks.Count }; _blocks.Add(b);
        b.PointerPressed += Pressed; b.PointerMoved += Moved; b.PointerReleased += Released; b.PointerCaptureLost += (_, _) => { _down = _drag = false; StopEdge(); }; return b;
    }
    (ScriptureBlock A, int Ai, ScriptureBlock B, int Bi)? Range() { if (!HasText) return null; bool fwd = _a!.Index < _f!.Index || _a == _f && _ai <= _fi; return fwd ? (_a, _ai, _f, _fi) : (_f, _fi, _a, _ai); }
    public (int Start, int End)? SelectedIn(ScriptureBlock b) { if (Range() is not { } r || b.Stream != Stream || b.Index < r.A.Index || b.Index > r.B.Index) return null; return (b == r.A ? r.Ai : 0, b == r.B ? r.Bi : b.FullText.TrimEnd().Length); }
    /// <summary>The selected words, a line for each paragraph.</summary>
    public string Text => string.Join("\n", _blocks.Select(b => SelectedIn(b) is { } s ? Regex.Replace(b.Words(s.Start, s.End), @"\s+", " ").Trim() : "").Where(t => t.Length > 0));
    public IEnumerable<int> TextVerses => _blocks.SelectMany(b => SelectedIn(b) is { } s ? b.VersesIn(s.Start, s.End) : []).Distinct();
    public void Repaint() { foreach (var b in _blocks) b.InvalidateVisual(); }
    public void ClearText() { if (_a is null && _f is null) return; _a = _f = null; Repaint(); }
    /// <summary>Where a verse is, in the coordinates of <paramref name="to"/>.</summary>
    public Rect? Place(int verse, Visual to, int stream = 0) { foreach (var b in _blocks) if (b.Stream == stream && b.Place(verse) is { } r && b.TranslatePoint(r.Position, to) is { } p) return new Rect(p, r.Size); return null; }

    void Set(ScriptureBlock f, int i) { if (_f == f && _fi == i) return; _f = f; _fi = i; Repaint(); }
    void Pressed(object? s, PointerPressedEventArgs e)
    {
        var b = (ScriptureBlock)s!; var pt = e.GetCurrentPoint(b); if (!pt.Properties.IsLeftButtonPressed || e.KeyModifiers.HasFlag(KeyModifiers.Control)) return; e.Handled = true; _on = b; _at = pt.Position; _down = true; _drag = false; e.Pointer.Capture(b);
        if (e.ClickCount == 2) { var (x, y) = b.WordAt(b.At(pt.Position)); Selected.Clear(); (_a, _ai, _f, _fi) = (b, x, b, y); _down = false; Repaint(); TextChanged?.Invoke(); }
        else if (e.ClickCount >= 3) { _down = false; ClearText(); Selected.Clear(); Clicked?.Invoke(b.VerseUnder(pt.Position), false); }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && HasText && b.Stream == Stream) { Set(b, b.At(pt.Position)); _drag = true; }
    }
    void Moved(object? s, PointerEventArgs e)
    {
        if (!_down || _on is null) return; var p = e.GetPosition(_on);
        if (!_drag) { if (Math.Abs(p.X - _at.X) < 4 && Math.Abs(p.Y - _at.Y) < 4) return; _drag = true; Selected.Clear(); _a = _f = _on; _ai = _fi = _on.At(_at); Repaint(); }
        _last = Scroll is null ? default : e.GetPosition(Scroll); Extend(p);
        if (Scroll is not null) { bool edge = _last.Y < 24 || _last.Y > Scroll.Bounds.Height - 24; if (edge && _edge is null) { _edge = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; _edge.Tick += (_, _) => EdgeStep(); _edge.Start(); } else if (!edge) StopEdge(); }
    }
    /// <summary>Held at the top or bottom of the page while selecting: scrolls along. Runs only then.</summary>
    void EdgeStep() { if (!_down || _on is null || Scroll is null) { StopEdge(); return; } double by = _last.Y < 24 ? -Math.Min(30, 28 - _last.Y) : Math.Min(30, _last.Y - Scroll.Bounds.Height + 28); Scroll.ScrollToVerticalOffset(Scroll.Offset.Y + by); if (Scroll.TranslatePoint(_last, _on) is { } p) Extend(p); }
    void StopEdge() { _edge?.Stop(); _edge = null; }
    void Extend(Point p)
    {
        ScriptureBlock? best = null; double d = double.MaxValue; Point q = default;
        foreach (var b in _blocks) { if (b.Stream != _on!.Stream || _on.TranslatePoint(p, b) is not { } at) continue; double dx = Math.Max(0, Math.Max(-at.X, at.X - b.Bounds.Width)), dy = Math.Max(0, Math.Max(-at.Y, at.Y - b.Bounds.Height)), n = dx * dx + dy * dy; if (n < d) { d = n; best = b; q = at; } if (n == 0) break; }
        if (best is not null) Set(best, best.At(q));
    }
    void Released(object? s, PointerReleasedEventArgs e)
    {
        var b = (ScriptureBlock)s!; StopEdge();
        if (e.InitialPressMouseButton == MouseButton.Right || e.InitialPressMouseButton == MouseButton.Left && !_down && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { e.Handled = true; Menu?.Invoke(b.VerseUnder(e.GetPosition(b))); return; }
        if (e.InitialPressMouseButton != MouseButton.Left || !_down) return; e.Handled = true; bool drag = _drag; _down = _drag = false; e.Pointer.Capture(null);
        if (drag) { if (Text.Length == 0) ClearText(); TextChanged?.Invoke(); return; }
        if (NoteClicked is not null && b.NoteUnder(e.GetPosition(b)) is { } note) { NoteClicked(note.Verse, note.Index); return; }
        // A click while words are selected just lets go of them.
        if (HasText) { ClearText(); Selected.Clear(); TextChanged?.Invoke(); return; }
        Clicked?.Invoke(b.VerseUnder(e.GetPosition(b)), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
    }
}
