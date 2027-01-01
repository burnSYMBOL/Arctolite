using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Indentation;
using AvaloniaEdit.Rendering;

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
        for (int i = line.Offset, end = Math.Min(line.EndOffset, line.Offset + 400); i < end; i++)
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
        for (int i = from, n = 0; i >= 0 && i < doc.TextLength && n < 50_000; i += dir, n++)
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

/// <summary>Marks every match the find bar found, in the visible part of the document (the finding itself happens away from the window's thread).</summary>
sealed class SearchHighlighter : IBackgroundRenderer
{
    public Hits? Hits { get; set; }
    public Brush Fill { get; set; } = Brushes.Yellow;
    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (Hits is not { } h || textView.Document is not { } doc || !textView.VisualLinesValid || textView.VisualLines.Count == 0 || !h.For(doc)) return;
        int n = 0;
        foreach (var vl in textView.VisualLines)
            foreach (var (at, length) in h.Between(doc, vl.FirstDocumentLine.Offset, vl.LastDocumentLine.EndOffset))
            {
                if (++n > 1500) return;
                foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = at, Length = length })) dc.DrawRoundedRectangle(Fill, null, r, 2, 2);
            }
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
        if (prev.Length > 20_000) return;
        var t = document.GetText(prev).TrimEnd();
        if (t.EndsWith('{') || t.EndsWith('[') || t.EndsWith('(') || (t.EndsWith(':') && !t.TrimStart().StartsWith("//") && !t.TrimStart().StartsWith('#')))
        {
            var ws = TextUtilities.GetWhitespaceAfter(document, line.Offset);
            document.Insert(ws.EndOffset, _unit());
        }
    }
}

