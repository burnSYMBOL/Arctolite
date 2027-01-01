using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Highlighting;

namespace Arctolite.UI.Apps.Notes;

/// <summary>
/// Sublime's minimap: the document drawn tiny (each word a coloured bar, in the syntax colours) down the right edge,
/// with the part on screen shaded. Tap or drag on it to scroll there (mouse, pen or finger). Long documents scroll
/// within the minimap as you move through them.
/// </summary>
sealed class Minimap : FrameworkElement
{
    const double LineH = 3, CharW = 1.4, Pad = 8;
    readonly TextEditor _ed;
    readonly VisualCollection _visuals;
    readonly DrawingVisual _content = new(), _viewport = new();
    readonly DispatcherTimer _redraw = new() { Interval = TimeSpan.FromMilliseconds(120) };
    int _firstLine = 1;
    bool _dragging;
    EditorTheme _theme = EditorTheme.Dark;

    public Minimap(TextEditor ed)
    {
        _ed = ed;
        _visuals = new VisualCollection(this) { _content, _viewport };
        Width = 110;
        ClipToBounds = true;
        Cursor = Cursors.Arrow;
        _redraw.Tick += (_, _) => { _redraw.Stop(); Render(); };
        ed.TextArea.TextView.ScrollOffsetChanged += (_, _) => Soon();
        ed.TextArea.TextView.VisualLinesChanged += (_, _) => Soon();
        ed.TextChanged += (_, _) => Schedule();
        ed.DocumentChanged += (_, _) => Schedule();
        SizeChanged += (_, _) => Render();
        IsVisibleChanged += (_, _) => { if (IsVisible) Render(); };
        Stylus.SetIsPressAndHoldEnabled(this, false);
    }

    public void SetTheme(EditorTheme t) { _theme = t; Render(); }

    bool _pending;

    /// <summary>Redraws right after the editor finishes its own layout (never in the middle of it).</summary>
    void Soon()
    {
        if (_pending) return;
        _pending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () => { _pending = false; Render(); });
    }

    /// <summary>Redraws soon (typing doesn't redraw on every key).</summary>
    public void Schedule() { if (!_redraw.IsEnabled) _redraw.Start(); }

    protected override int VisualChildrenCount => _visuals.Count;
    protected override Visual GetVisualChild(int index) => _visuals[index];

    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

    int MapLines => Math.Max(1, (int)(ActualHeight / LineH));

    /// <summary>Which document line sits at the top of the minimap: it follows the editor's scroll position.</summary>
    int FirstLine()
    {
        var doc = _ed.Document;
        if (doc is null) return 1;
        int total = doc.LineCount, fit = MapLines;
        if (total <= fit) return 1;
        double extent = Math.Max(1, _ed.ExtentHeight - _ed.ViewportHeight);
        double frac = Math.Clamp(_ed.VerticalOffset / extent, 0, 1);
        return 1 + (int)Math.Round(frac * (total - fit));
    }

    void Render()
    {
        if (!IsVisible || ActualHeight < 1 || _ed.Document is null) return;
        _firstLine = FirstLine();
        using (var dc = _content.RenderOpen())
        {
            var doc = _ed.Document;
            var highlighter = _ed.TextArea.TextView.GetService(typeof(IHighlighter)) as IHighlighter;
            int last = Math.Min(doc.LineCount, _firstLine + MapLines);
            var groups = new Dictionary<Color, StreamGeometry>();
            var ctxs = new Dictionary<Color, StreamGeometryContext>();
            var baseColor = _theme.Foreground;
            int maxCols = (int)((ActualWidth - Pad) / CharW);
            for (int n = _firstLine; n <= last; n++)
            {
                var line = doc.GetLineByNumber(n);
                if (line.Length == 0) continue;
                int len = Math.Min(line.Length, maxCols + 40);
                var text = doc.GetText(line.Offset, len);
                HighlightedLine? hl = null;
                if (highlighter is not null && line.Length < 4000)
                {
                    try { hl = highlighter.HighlightLine(n); } catch { hl = null; }
                }
                double y = (n - _firstLine) * LineH;
                int col = 0;
                int runStart = -1, runCol = 0;
                for (int i = 0; i <= text.Length; i++)
                {
                    char c = i < text.Length ? text[i] : ' ';
                    bool ink = !char.IsWhiteSpace(c);
                    if (ink && runStart < 0) { runStart = i; runCol = col; }
                    if (!ink && runStart >= 0)
                    {
                        if (runCol < maxCols)
                        {
                            var color = ColorAt(hl, line.Offset + runStart) ?? baseColor;
                            if (!ctxs.TryGetValue(color, out var g))
                            {
                                var geo = new StreamGeometry();
                                groups[color] = geo;
                                ctxs[color] = g = geo.Open();
                            }
                            double x = Pad / 2 + runCol * CharW, w = Math.Min(col, maxCols) * CharW + Pad / 2 - x;
                            if (w > 0) Rect(g, new Rect(x, y, w, LineH - 1));
                        }
                        runStart = -1;
                    }
                    col += c == '\t' ? _ed.Options.IndentationSize - col % _ed.Options.IndentationSize : 1;
                    if (col > maxCols + 4 && runStart < 0) break;
                }
            }
            foreach (var (color, ctx) in ctxs) ctx.Close();
            foreach (var (color, geo) in groups)
            {
                geo.Freeze();
                var b = new SolidColorBrush(Color.FromArgb((byte)(color.A * 0.75), color.R, color.G, color.B));
                b.Freeze();
                dc.DrawGeometry(b, null, geo);
            }
        }
        DrawViewport();
    }

    static Color? ColorAt(HighlightedLine? hl, int offset)
    {
        if (hl is null) return null;
        Color? found = null;
        foreach (var s in hl.Sections)
            if (s.Offset <= offset && offset < s.Offset + s.Length && s.Color?.Foreground is { } fg)
            {
                try { found = fg.GetColor(null); } catch { }
            }
        return found;
    }

    static void Rect(StreamGeometryContext g, Rect r)
    {
        g.BeginFigure(r.TopLeft, true, true);
        g.LineTo(r.TopRight, false, false);
        g.LineTo(r.BottomRight, false, false);
        g.LineTo(r.BottomLeft, false, false);
    }

    void DrawViewport()
    {
        using var dc = _viewport.RenderOpen();
        var tv = _ed.TextArea.TextView;
        if (_ed.Document is null || !tv.VisualLinesValid || tv.VisualLines.Count == 0) return;
        int top = tv.VisualLines[0].FirstDocumentLine.LineNumber;
        int bottom = tv.VisualLines[^1].LastDocumentLine.LineNumber;
        double y = (top - _firstLine) * LineH, h = Math.Max(LineH * 2, (bottom - top + 1) * LineH);
        var fill = new SolidColorBrush(_theme.IsLight ? Color.FromArgb(0x22, 0, 0, 0) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
        var edge = new Pen(new SolidColorBrush(_theme.IsLight ? Color.FromArgb(0x30, 0, 0, 0) : Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 1);
        dc.DrawRectangle(fill, edge, new Rect(0.5, Math.Round(y) + 0.5, Math.Max(0, ActualWidth - 1), h));
    }

    // ───────── scrolling by touch, pen and mouse ─────────

    void ScrollTo(double y)
    {
        var doc = _ed.Document;
        if (doc is null) return;
        int line = Math.Clamp(_firstLine + (int)(y / LineH), 1, doc.LineCount);
        var tv = _ed.TextArea.TextView;
        double lineTop = tv.GetVisualTopByDocumentLine(line);
        _ed.ScrollToVerticalOffset(Math.Max(0, lineTop - _ed.ViewportHeight / 2));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Ui.FromTouch(e)) return;
        e.Handled = true;
        _dragging = CaptureMouse();
        ScrollTo(e.GetPosition(this).Y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging && IsMouseCaptured && !Ui.FromTouch(e)) ScrollTo(e.GetPosition(this).Y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        _ed.ScrollToVerticalOffset(Math.Max(0, _ed.VerticalOffset - e.Delta));
    }

    protected override void OnTouchDown(TouchEventArgs e)
    {
        e.Handled = true;
        CaptureTouch(e.TouchDevice);
        ScrollTo(e.GetTouchPoint(this).Position.Y);
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        if (e.TouchDevice.Captured != this) return;
        e.Handled = true;
        ScrollTo(e.GetTouchPoint(this).Position.Y);
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        if (e.TouchDevice.Captured != this) return;
        e.Handled = true;
        ReleaseTouchCapture(e.TouchDevice);
    }
}
