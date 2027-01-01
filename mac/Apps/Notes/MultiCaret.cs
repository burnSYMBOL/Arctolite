using System.Globalization;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace Arctolite.UI.Apps.Notes;

/// <summary>Where a key moves a cursor.</summary>
enum To { Left, Right, WordLeft, WordRight, LineStart, LineEnd, Up, Down, Top, Bottom, ParagraphStart, ParagraphEnd }

/// <summary>
/// Sublime-style multiple selections on top of the editor (which has one cursor, plus rectangular ⌥-drag selection).
/// Further cursors and selections are kept as text anchors; typing, deleting, Return, Tab, paste, cut, copy and every
/// movement (with ⇧, ⌥ and ⌘ as in any Mac text field) act on all of them in one undo step. A click or Esc goes back to one.
/// </summary>
sealed class MultiCaret : IBackgroundRenderer
{
    readonly TextArea _area;
    /// <summary>Where a selection began, and where its cursor is.</summary>
    readonly List<(TextAnchor from, TextAnchor at)> _extra = new();
    bool _wholeWord, _busy;
    public Brush SelectionFill { get; set; } = Brushes.SteelBlue;
    public Func<string> IndentUnit { get; set; } = () => "    ";
    public Action<string>? CopyText;
    public KnownLayer Layer => KnownLayer.Selection;
    public bool Active => _extra.Count > 0;
    public int Count => _extra.Count + 1;
    public event Action? Changed;
    public const int Most = 5000;

    public MultiCaret(TextArea area)
    {
        _area = area;
        area.TextEntering += OnTextEntering;
        area.DocumentChanged += (_, _) => Clear();
        // Anything else that puts the cursor somewhere (To to line, a click on the minimap's text…) leaves the others alone.
    }

    public void Clear() { if (_extra.Count == 0) return; _extra.Clear(); _wholeWord = false; Refresh(); }
    void Refresh() { _area.TextView.InvalidateLayer(KnownLayer.Selection); Changed?.Invoke(); }
    TextDocument Doc => _area.Document;
    internal bool Busy => _busy;

    /// <summary>The offsets of the further cursors.</summary>
    public IEnumerable<int> Carets => _extra.Where(x => !x.at.IsDeleted).Select(x => x.at.Offset);

    readonly record struct Range(int From, int At) { public int S => Math.Min(From, At); public int E => Math.Max(From, At); public bool Empty => From == At; }

    Range Primary()
    {
        int at = _area.Caret.Offset; if (_area.Selection.IsEmpty || _area.Selection.SurroundingSegment is not { } g) return new(at, at);
        return at == g.Offset ? new(g.EndOffset, at) : new(g.Offset, g.EndOffset);
    }
    void Add(Range r) { TextAnchor A(int o) { var a = Doc.CreateAnchor(o); a.SurviveDeletion = true; return a; } _extra.Add((A(r.From), A(r.At))); }
    void SetPrimary(Range r, bool show = true)
    {
        _busy = true; _area.Caret.Offset = r.At; _area.Selection = Selection.Create(_area, r.From, r.At); _area.Caret.DesiredXPos = double.NaN; _busy = false; if (show) _area.Caret.BringCaretToView();
    }

    /// <summary>All ranges in order, overlapping ones joined; and which is the main one.</summary>
    List<Range> Ranges(out int primary)
    {
        var p = Primary(); var all = _extra.Where(x => !x.from.IsDeleted && !x.at.IsDeleted).Select(x => new Range(x.from.Offset, x.at.Offset)).Append(p).Distinct().OrderBy(r => r.S).ThenBy(r => r.E); var list = new List<Range>();
        foreach (var r in all)
        {
            if (list.Count > 0 && (r.S < list[^1].E || (r.Empty && r.S == list[^1].E) || (list[^1].Empty && r.S == list[^1].S))) { var o = list[^1]; int s = o.S, e = Math.Max(o.E, r.E); list[^1] = (o.Empty ? r : o) is { } d && d.At < d.From ? new(e, s) : new(s, e); }
            else list.Add(r);
        }
        primary = Math.Max(0, list.FindIndex(r => r.S <= p.S && r.E >= p.E)); return list;
    }

    void Put(IReadOnlyList<Range> list, int primary) { _extra.Clear(); for (int i = 0; i < list.Count; i++) if (i != primary) Add(list[i]); SetPrimary(list[primary]); Refresh(); }

    /// <summary>Replaces each range (as <paramref name="edit"/> says) in one undo step; the cursors end after the new text.</summary>
    void Edit(Func<int, Range, (int s, int e, string text)> edit)
    {
        if (_area.IsReadOnlyNow()) return; var ranges = Ranges(out int primary); var plan = new List<(int s, int e, string t)>(); int last = 0;
        for (int i = 0; i < ranges.Count; i++) { var (s, e, t) = edit(i, ranges[i]); s = Math.Clamp(s, last, Doc.TextLength); e = Math.Clamp(e, s, Doc.TextLength); plan.Add((s, e, t)); last = e; }
        Doc.BeginUpdate(); try { for (int i = plan.Count - 1; i >= 0; i--) if (plan[i].e > plan[i].s || plan[i].t.Length > 0) Doc.Replace(plan[i].s, plan[i].e - plan[i].s, plan[i].t); } finally { Doc.EndUpdate(); }
        var carets = new List<Range>(); int delta = 0; foreach (var (s, e, t) in plan) { int c = s + delta + t.Length; carets.Add(new(c, c)); delta += t.Length - (e - s); }
        // The main one stays the main one, even when two cursors met.
        var main = carets[primary]; var one = carets.Distinct().ToList(); Put(one, one.IndexOf(main));
    }

    void OnTextEntering(object? sender, TextInputEventArgs e) { if (!Active || string.IsNullOrEmpty(e.Text)) return; e.Handled = true; Insert(e.Text is "\r" or "\r\n" ? "\n" : e.Text); }
    public void Insert(string text) => Edit((_, r) => (r.S, r.E, text));
    /// <summary>Return: a new line that keeps the indentation.</summary>
    public void NewLine() => Edit((_, r) => { var l = Doc.GetLineByOffset(r.S); int n = 0; while (n < 400 && l.Offset + n < r.S && Doc.GetCharAt(l.Offset + n) is ' ' or '\t') n++; return (r.S, r.E, "\n" + Doc.GetText(l.Offset, n)); });
    public void Tab() => Insert(IndentUnit());

    /// <summary>Moves every cursor (with ⇧: grows every selection).</summary>
    public void Move(To to, bool select)
    {
        var ranges = Ranges(out int primary);
        Put(ranges.Select(r =>
        {
            if (select) return new Range(r.From, Target(r.At, to)); if (!r.Empty && to == To.Left) return At(r.S); if (!r.Empty && to == To.Right) return At(r.E); return At(Target(r.At, to));
        }).ToList(), primary);
        static Range At(int o) => new(o, o);
    }
    /// <summary>Deletes the selections, or from each cursor to there.</summary>
    public void Delete(To to) => Edit((_, r) => { if (!r.Empty) return (r.S, r.E, ""); int t = Target(r.At, to); if (to is To.LineEnd && t == r.At) t = Target(r.At, To.Right); if (to is To.ParagraphStart && t == r.At) t = Target(r.At, To.Left); return (Math.Min(t, r.At), Math.Max(t, r.At), ""); });

    internal int Target(int at, To to) => Target(Doc, at, to);
    /// <summary>Where a movement from an offset ends.</summary>
    internal static int Target(TextDocument d, int at, To to)
    {
        var l = d.GetLineByOffset(at);
        switch (to)
        {
            case To.Left: return Previous(d, at);
            case To.Right: return Next(d, at);
            // As in every Mac text field: ⌥→ to the end of the word, ⌥← to its start.
            case To.WordRight: while (at < d.TextLength && !IsWord(d.GetCharAt(at))) at++; while (at < d.TextLength && IsWord(d.GetCharAt(at))) at++; return at;
            case To.WordLeft: while (at > 0 && !IsWord(d.GetCharAt(at - 1))) at--; while (at > 0 && IsWord(d.GetCharAt(at - 1))) at--; return at;
            case To.LineStart: { int text = l.Offset; while (text < l.EndOffset && d.GetCharAt(text) is ' ' or '\t') text++; return at == text ? l.Offset : text; }
            case To.ParagraphStart: return l.Offset;
            case To.LineEnd or To.ParagraphEnd: return l.EndOffset;
            case To.Top: return 0;
            case To.Bottom: return d.TextLength;
            case To.Up: return l.PreviousLine is { } p ? Whole(d, p.Offset + Math.Min(at - l.Offset, p.Length)) : 0;
            default: return l.NextLine is { } n ? Whole(d, n.Offset + Math.Min(at - l.Offset, n.Length)) : d.TextLength;
        }
    }
    static bool IsWord(char c) => char.IsLetterOrDigit(c) || c is '_' or '\u2019' || char.IsSurrogate(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
    static int Whole(TextDocument d, int o) => o > 0 && o < d.TextLength && char.IsLowSurrogate(d.GetCharAt(o)) ? o - 1 : o;

    /// <summary>One character further, as a person sees characters (a flag or a family emoji is one).</summary>
    internal static int Next(TextDocument d, int at)
    {
        if (at >= d.TextLength) return d.TextLength; char c = d.GetCharAt(at), n = at + 1 < d.TextLength ? d.GetCharAt(at + 1) : '\0'; if (c == '\r' && n == '\n') return at + 2; if (c < 0x80 && n < 0x300) return at + 1;
        return at + Math.Max(1, StringInfo.GetNextTextElementLength(d.GetText(at, Math.Min(64, d.TextLength - at))));
    }
    internal static int Previous(TextDocument d, int at)
    {
        if (at <= 0) return 0; char c = d.GetCharAt(at - 1); if (c == '\n' && at > 1 && d.GetCharAt(at - 2) == '\r') return at - 2; if (c < 0x80) return at - 1;
        var l = d.GetLineByOffset(at); int from = Math.Max(l.Offset, at - 64); if (from == at) return at - 1; var t = d.GetText(from, at - from); int last = 0; for (int i = 0; i < t.Length; i += Math.Max(1, StringInfo.GetNextTextElementLength(t.AsSpan(i)))) last = i; return from + last;
    }

    public void Paste(string text)
    {
        if (text.Length == 0) return; text = text.Replace("\r\n", "\n").Replace('\r', '\n'); var lines = text.TrimEnd('\n').Split('\n'); int n = Ranges(out _).Count;
        // As many lines as cursors: one line each (like Sublime); otherwise everything at every cursor.
        if (lines.Length == n && n > 1) Edit((i, r) => (r.S, r.E, lines[i])); else Insert(text);
    }
    public void Copy(bool cut)
    {
        var ranges = Ranges(out _); CopyText?.Invoke(string.Join("\n", ranges.Select(r => r.Empty ? Doc.GetText(Doc.GetLineByOffset(r.S)) : Doc.GetText(r.S, r.E - r.S))));
        if (cut) Edit((_, r) => { if (!r.Empty) return (r.S, r.E, ""); var l = Doc.GetLineByOffset(r.S); return (l.Offset, l.Offset + l.TotalLength, ""); });
    }

    /// <summary>⌘-click: another cursor there; on one that's there already, it goes away.</summary>
    public void Toggle(int off)
    {
        int i = _extra.FindIndex(x => x.at.Offset == off); if (i >= 0) { _extra.RemoveAt(i); Refresh(); return; }
        if (_extra.Count >= Most) return; Add(Primary()); SetPrimary(new(off, off), show: false); Refresh();
    }

    // ───────── adding selections ─────────

    (int s, int e) WordAt(int off) { int s = off, e = off; while (s > 0 && IsWord(Doc.GetCharAt(s - 1))) s--; while (e < Doc.TextLength && IsWord(Doc.GetCharAt(e))) e++; return (s, e); }
    bool Fits(int i, int n) => !_wholeWord || ((i == 0 || !IsWord(Doc.GetCharAt(i - 1))) && (i + n >= Doc.TextLength || !IsWord(Doc.GetCharAt(i + n))));

    /// <summary>⌘D: selects the word at the cursor; again, adds the next place the selected text appears (wrapping round). False: there's nothing more.</summary>
    public bool SelectNext()
    {
        var p = Primary();
        if (p.Empty) { var w = WordAt(p.At); if (w.s == w.e) return false; _wholeWord = true; SetPrimary(new(w.s, w.e)); Refresh(); return true; }
        if (_extra.Count >= Most) return false; var needle = Doc.GetText(p.S, p.E - p.S); if (!Active) _wholeWord = _wholeWord && needle.All(IsWord);
        var taken = Ranges(out _).Select(r => r.S).ToHashSet(); if ((Find(needle, p.E, Doc.TextLength, taken) ?? Find(needle, 0, p.E, taken)) is not { } h) return false;
        Add(p); SetPrimary(new(h, h + needle.Length)); Refresh(); return true;
    }
    // Asked of the document itself, piece by piece: no copy of a big text.
    int? Find(string needle, int from, int to, HashSet<int> taken) { for (int i = from; i < to;) { i = Doc.IndexOf(needle, i, to - i, StringComparison.Ordinal); if (i < 0) return null; if (!taken.Contains(i) && Fits(i, needle.Length)) return i; i++; } return null; }

    /// <summary>Selects exactly these ranges (the first becomes the main selection).</summary>
    public void SetSelections(IReadOnlyList<(int s, int e)> ranges) { if (ranges.Count > 0) Put(ranges.Select(r => new Range(r.s, r.e)).ToList(), 0); }

    /// <summary>⌃⌘G: selects every place the selected text (or the word at the cursor) appears.</summary>
    public int SelectAll()
    {
        var p = Primary(); if (p.Empty) { var w = WordAt(p.At); if (w.s == w.e) return 0; _wholeWord = true; p = new(w.s, w.e); }
        var needle = Doc.GetText(p.S, p.E - p.S); var all = new List<Range> { p }; var none = new HashSet<int> { p.S };
        for (int i = 0; all.Count < Most && Find(needle, i, Doc.TextLength, none) is { } h; i = h + needle.Length) all.Add(new(h, h + needle.Length)); Put(all, 0); return Count;
    }

    /// <summary>⇧⌘L: one selection per line of the current selection, each with its cursor at the end.</summary>
    public void SplitIntoLines()
    {
        var p = Primary(); var last = Doc.GetLineByOffset(p.E); var all = new List<Range>(); if (p.Empty) return;
        for (var l = Doc.GetLineByOffset(p.S); l is not null && all.Count < Most; l = l.NextLine) { if (l == last && p.E == l.Offset && all.Count > 0) break; all.Add(new(Math.Max(p.S, l.Offset), Math.Min(p.E, l.EndOffset))); if (l == last) break; } if (all.Count > 1) Put(all, all.Count - 1);
    }

    /// <summary>⌃⇧↑/↓: another cursor on the line above the top one (or below the bottom one).</summary>
    public void AddVertical(int dir)
    {
        var ranges = Ranges(out _); var line = Doc.GetLineByOffset(dir < 0 ? ranges[0].At : ranges[^1].At); if ((dir < 0 ? line.PreviousLine : line.NextLine) is not { } to || _extra.Count >= Most) return;
        int at = _area.Caret.Offset, col = at - Doc.GetLineByOffset(at).Offset, off = Whole(Doc, to.Offset + Math.Min(col, to.Length)); Add(Primary()); SetPrimary(new(off, off)); Refresh();
    }

    public void Draw(TextView view, DrawingContext dc)
    {
        if (_extra.Count == 0 || view.Document is null || !view.VisualLinesValid || view.VisualLines.Count == 0) return; int first = view.VisualLines[0].FirstDocumentLine.Offset, last = view.VisualLines[^1].LastDocumentLine.EndOffset;
        foreach (var (a, b) in _extra)
        {
            if (a.IsDeleted || b.IsDeleted) continue; int s = Math.Min(a.Offset, b.Offset), e = Math.Max(a.Offset, b.Offset); if (e < first || s > last || e == s) continue;
            foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(view, new TextSegment { StartOffset = s, EndOffset = e })) dc.DrawRectangle(SelectionFill, null, r);
        }
    }
}

static class AreaExtras
{
    /// <summary>Nothing may be typed (a file that's still being read).</summary>
    public static bool IsReadOnlyNow(this TextArea a) => !a.ReadOnlySectionProvider.CanInsert(a.Caret.Offset);
}
