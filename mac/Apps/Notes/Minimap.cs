using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// Sublime's minimap: the document drawn tiny (each word a coloured bar, in the syntax colours) down the right edge, with
/// the part on screen shaded. Click or drag on it to scroll there. Long documents scroll within it as you move through them.
/// </summary>
sealed class Minimap : Control
{
    const double LineH = 3, CharW = 1.4, Pad = 8;
    readonly TextEditor _ed; readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(120) }; readonly List<(IBrush B, Geometry G)> _ink = new();
    int _first = 1; bool _drag, _pending; EditorTheme _theme = EditorTheme.Dark; (ITextSourceVersion? V, int First, double W, double H, EditorTheme T, object? By) _drawn;

    public Minimap(TextEditor ed)
    {
        _ed = ed; Width = 110; ClipToBounds = true; Cursor = Cursors.Arrow; AutomationProperties.SetName(this, "Minimap"); _soon.Tick += (_, _) => { _soon.Stop(); Update(); };
        ed.TextArea.TextView.ScrollOffsetChanged += (_, _) => Soon(); ed.TextArea.TextView.VisualLinesChanged += (_, _) => Soon(); ed.TextChanged += (_, _) => Schedule(); ed.DocumentChanged += (_, _) => Schedule(); SizeChanged += (_, _) => Soon();
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && IsVisible) Schedule(); };
    }
    public void SetTheme(EditorTheme t) { _theme = t; Soon(); }
    /// <summary>Right after the editor's own layout (never in the middle of it).</summary>
    void Soon() { if (_pending || !IsVisible) return; _pending = true; Dispatcher.UIThread.Post(() => { _pending = false; Update(); }, DispatcherPriority.Background); }
    /// <summary>In a moment (typing doesn't redraw it with every key).</summary>
    public void Schedule() { if (!_soon.IsEnabled && IsVisible) _soon.Start(); }
    int Fit => Math.Max(1, (int)(Bounds.Height / LineH));
    /// <summary>Which line is at the top: it follows how far the editor is scrolled.</summary>
    int First() { int all = _ed.Document.LineCount; if (all <= Fit) return 1; double most = Math.Max(1, _ed.ExtentHeight - _ed.ViewportHeight); return 1 + (int)Math.Round(Math.Clamp(_ed.VerticalOffset / most, 0, 1) * (all - Fit)); }

    void Update()
    {
        if (!IsEffectivelyVisible || Bounds.Height < 1 || _ed.Document is not { } doc) return; _first = First(); var by = _ed.TextArea.TextView.GetService(typeof(IHighlighter)) as IHighlighter; var now = ((AvaloniaEdit.Document.ITextSourceVersion?)doc.Version, _first, Bounds.Width, Bounds.Height, _theme, (object?)by);
        if (_soon.IsEnabled && _drawn.First == _first && _drawn.V?.BelongsToSameDocumentAs(doc.Version) == true) { InvalidateVisual(); return; } // typing: the picture follows in a moment
        if (!now.Equals(_drawn)) { _drawn = now; Paint(doc, by); } InvalidateVisual();
    }

    void Paint(TextDocument doc, IHighlighter? by)
    {
        var shapes = new Dictionary<Color, (StreamGeometry G, StreamGeometryContext C)>(); int most = (int)((Bounds.Width - Pad) / CharW), last = Math.Min(doc.LineCount, _first + Fit), tab = _ed.Options.IndentationSize; var line = doc.GetLineByNumber(_first);
        for (int n = _first; n <= last && line is not null; n++, line = line.NextLine)
        {
            if (line.Length == 0) continue; var text = doc.GetText(line.Offset, Math.Min(line.Length, most + 40)); HighlightedLine? hl = null; if (by is not null && line.Length < 4000) try { hl = by.HighlightLine(n); } catch (Exception e) when (e is InvalidOperationException or ArgumentException) { }
            double y = (n - _first) * LineH; int col = 0, start = -1, at = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                char c = i < text.Length ? text[i] : ' '; bool ink = !char.IsWhiteSpace(c); if (ink && start < 0) { start = i; at = col; }
                if (!ink && start >= 0)
                {
                    if (at < most)
                    {
                        var color = ColorAt(hl, line.Offset + start) ?? _theme.Foreground; if (!shapes.TryGetValue(color, out var g)) { var s = new StreamGeometry(); shapes[color] = g = (s, s.Open()); }
                        double x = Pad / 2 + at * CharW, r = Math.Min(col, most) * CharW + Pad / 2; if (r > x) { g.C.BeginFigure(new Point(x, y), true); g.C.LineTo(new Point(r, y)); g.C.LineTo(new Point(r, y + LineH - 1)); g.C.LineTo(new Point(x, y + LineH - 1)); g.C.EndFigure(true); }
                    }
                    start = -1;
                }
                col += c == '\t' ? tab - col % tab : 1; if (col > most + 4 && start < 0) break;
            }
        }
        _ink.Clear(); foreach (var (c, (g, x)) in shapes) { x.Dispose(); _ink.Add((new SolidColorBrush(Color.FromArgb((byte)(c.A * 0.75), c.R, c.G, c.B)).ToImmutable(), g)); }
    }
    static Color? ColorAt(HighlightedLine? hl, int at) { Color? found = null; if (hl is not null) foreach (var s in hl.Sections) if (s.Offset <= at && at < s.Offset + s.Length && s.Color?.Foreground?.GetColor(null) is { } c) found = c; return found; }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size)); foreach (var (b, g) in _ink) dc.DrawGeometry(b, null, g); var v = _ed.TextArea.TextView; if (_ed.Document is null || !v.VisualLinesValid || v.VisualLines.Count == 0) return;
        int top = v.VisualLines[0].FirstDocumentLine.LineNumber, bottom = v.VisualLines[^1].LastDocumentLine.LineNumber; Color C(byte a) => _theme.IsLight ? Color.FromArgb(a, 0, 0, 0) : Color.FromArgb(a, 255, 255, 255);
        dc.DrawRectangle(new SolidColorBrush(C(0x26)), new Pen(new SolidColorBrush(C(0x30)), 1), new Rect(0.5, Math.Round((top - _first) * LineH) + 0.5, Math.Max(0, Bounds.Width - 1), Math.Max(LineH * 2, (bottom - top + 1) * LineH)));
    }

    void To(double y) { if (_ed.Document is not { } d) return; int line = Math.Clamp(_first + (int)(y / LineH), 1, d.LineCount); _ed.ScrollToY(Math.Max(0, _ed.TextArea.TextView.GetVisualTopByDocumentLine(line) - _ed.ViewportHeight / 2)); }
    protected override void OnPointerPressed(PointerPressedEventArgs e) { if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; e.Handled = true; _drag = true; e.Pointer.Capture(this); To(e.GetPosition(this).Y); }
    protected override void OnPointerMoved(PointerEventArgs e) { if (_drag) To(e.GetPosition(this).Y); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { if (!_drag) return; _drag = false; e.Pointer.Capture(null); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _drag = false;
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) { e.Handled = true; _ed.ScrollToY(Math.Max(0, _ed.VerticalOffset - e.Delta.Y * 50)); }
}
