using System.Text;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Rendering;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// A line of a million characters would take the editor minutes to lay out. Of a very long line only the part around the
/// cursor is shown, with a note of how much there is before and after it; everything (find, copy, saving) still works on all of it.
/// </summary>
sealed class LongLines : IVisualLineTransformer
{
    public const int Shown = 2_000; public const int Prose = 20_000, Code = 4_000;
    /// <summary>From how many characters: a paragraph may be long; code has so many coloured pieces that laying them out takes its time earlier.</summary>
    public int Limit { get; set; } = Prose;
    readonly TextArea _area; int _from; TextAnchor? _line;

    public LongLines(TextArea area) { _area = area; area.Caret.PositionChanged += (_, _) => Follow(); area.DocumentChanged += (_, _) => _line = null; }

    void Follow()
    {
        if (_area.Document is not { } d) return; int at = _area.Caret.Offset; var l = d.GetLineByOffset(at); if (l.Length <= Limit) return; int from = Part(l).From, inside = at - l.Offset;
        if (_line is { IsDeleted: false } && _line.Offset == l.Offset && inside >= from + (from > 0 ? 200 : 0) && inside <= from + Shown - (from + Shown < l.Length ? 200 : 0)) return;
        int now = Math.Clamp(inside - Shown / 2, 0, l.Length - Shown); if (now < 500) now = 0; bool same = _line is { IsDeleted: false } && _line.Offset == l.Offset && now == from; int old = _line is { IsDeleted: false } o ? o.Offset : -1;
        _line = d.CreateAnchor(l.Offset); _line.MovementType = AnchorMovementType.BeforeInsertion; _from = now; if (same) return; _area.TextView.Redraw(l); if (old >= 0 && old != l.Offset) _area.TextView.Redraw(d.GetLineByOffset(old));
    }
    /// <summary>Which characters of a long line are on screen.</summary>
    public (int From, int To) Part(DocumentLine l) { int f = _line is { IsDeleted: false } a && a.Offset == l.Offset ? Math.Clamp(_from, 0, Math.Max(0, l.Length - Shown)) : 0; return (f, f + Shown); }
    public static string Say(int n) => $"‹ {n:N0} more characters ›";

    // (The editor asks no element generators about lines over 3,000 characters, so the parts are swapped in just before the line is laid out.)
    public void Transform(ITextRunConstructionContext context, IList<VisualLineElement> elements)
    {
        var line = context.VisualLine; var l = line.FirstDocumentLine; if (l.Length <= Limit || elements.Count == 0 || line.LastDocumentLine != l) return; var (f, t) = Part(l); t = Math.Min(t, l.Length); var like = elements[0].TextRunProperties; var now = new List<VisualLineElement>(3);
        if (f > 0) now.Add(new FormattedTextElement(Say(f), f)); now.Add(new VisualLineText(line, t - f)); if (t < l.Length) now.Add(new FormattedTextElement(Say(l.Length - t), l.Length - t)); foreach (var e in now) Look(e, like.Clone()); line.ReplaceElement(0, elements.Count, now.ToArray());
    }
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = "SetTextRunProperties")] static extern void Look(VisualLineElement e, VisualLineElementTextRunProperties how);
}

/// <summary>
/// Syntax colours for big files: only the lines near the ones asked for are looked at (the usual way reads everything from
/// the top). A comment or string that began more than sixty lines above isn't noticed; the price for opening at once.
/// </summary>
sealed class NearbyHighlighter(TextDocument doc, IHighlightingDefinition how, LongLines cut) : IHighlighter
{
    const int Before = 60, After = 160, Clip = 20_000;
    ITextSourceVersion? _of; int _first, _last; DocumentHighlighter? _part; readonly List<int> _skip = new();
    public IDocument Document => doc;
    public event HighlightingStateChangedEventHandler? HighlightingStateChanged { add { } remove { } }
    public IEnumerable<HighlightingColor> GetColorStack(int line) => [];
    public void UpdateHighlightingState(int line) { }
    public void BeginHighlighting() { }
    public void EndHighlighting() { }
    public HighlightingColor GetNamedColor(string name) => how.GetNamedColor(name);
    public HighlightingColor DefaultTextColor => null!;
    public void Dispose() { _part?.Dispose(); _part = null; }

    public HighlightedLine HighlightLine(int n)
    {
        if (_part is null || _of is null || !ReferenceEquals(_of, doc.Version) || n < _first + (_first > 1 ? 10 : 0) || n > _last) Read(n);
        var line = doc.GetLineByNumber(n); var got = new HighlightedLine(doc, line); if (n > _last) return got; var from = _part!.HighlightLine(n - _first + 1); int move = line.Offset + _skip[n - _first] - from.DocumentLine.Offset;
        foreach (var s in from.Sections) got.Sections.Add(new HighlightedSection { Offset = s.Offset + move, Length = s.Length, Color = s.Color }); return got;
    }
    public void Forget() => _of = null;
    void Read(int n)
    {
        _part?.Dispose(); _first = Math.Max(1, n - Before); _last = Math.Min(doc.LineCount, n + After); _of = doc.Version; _skip.Clear(); var b = new StringBuilder(); var l = doc.GetLineByNumber(_first);
        for (int i = _first; i <= _last && l is not null; i++, l = l.NextLine) { int skip = 0, len = l.Length; if (len > cut.Limit) { var (f, t) = cut.Part(l); skip = f; len = t - f; } else len = Math.Min(len, Clip); _skip.Add(skip); b.Append(doc.GetText(l.Offset + skip, len)).Append('\n'); }
        _part = new DocumentHighlighter(new TextDocument(b.ToString()), how);
    }
}
