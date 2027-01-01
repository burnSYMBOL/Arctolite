using Arctolite.Core.Apps.Photos;

namespace Arctolite.UI.Photos;

/// <summary>
/// The curve of the light (or of one colour) over the picture's own tones: click the line to add a point, drag it, drag it
/// out of the box or double-click it to take it away. The arrow keys move the chosen point.
/// </summary>
public sealed class CurveBox : Control
{
    static readonly IBrush Back = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x28)).ToImmutable(); static readonly IPen Grid = new Pen(new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)).ToImmutable(), 1).ToImmutable();
    List<(int X, int Y)> _p = [.. ToneCurves.Straight]; int _at = -1; bool _drag, _out; Color _ink = Colors.White; int[]? _tones;
    public event Action<string?>? Changed;
    public CurveBox() { Width = 230; Height = 190; Focusable = true; FocusAdorner = null; Cursor = Cursors.Hand; UI.Touch.SetDrags(this, true); AutomationProperties.SetName(this, "Curve"); ToolTip.SetTip(this, "Click the line to add a point and drag it. Double-click a point to take it away."); }
    public void Set(string? curve, Color ink, int[]? tones) { _p = ToneCurves.Points(curve); _ink = ink; _tones = tones; if (_at >= _p.Count) _at = -1; InvalidateVisual(); }
    const double M = 9; Rect Box => new Rect(Bounds.Size).Deflate(M); Point On((int X, int Y) p) => new(Box.X + p.X / 255.0 * Box.Width, Box.Bottom - p.Y / 255.0 * Box.Height); (int X, int Y) Of(Point p) => ((int)Math.Round((p.X - Box.X) / Box.Width * 255), (int)Math.Round((Box.Bottom - p.Y) / Box.Height * 255));
    void Tell() { InvalidateVisual(); Changed?.Invoke(ToneCurves.Text(_p)); }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e); if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; e.Handled = true; Focus(); var p = e.GetPosition(this); int near = -1; double least = 17; for (int i = 0; i < _p.Count; i++) { var q = On(_p[i]); double d = Math.Max(Math.Abs(q.X - p.X), Math.Abs(q.Y - p.Y)); if (d < least) { least = d; near = i; } }
        if (e.ClickCount == 2) { if (near > 0 && near < _p.Count - 1) { _p.RemoveAt(near); _at = -1; Tell(); } return; }
        if (near < 0) { var n = Of(p); if (_p.Count >= 14 || n.X <= _p[0].X || n.X >= _p[^1].X) return; near = _p.FindIndex(q => q.X > n.X); if (_p.Any(q => q.X == n.X)) return; _p.Insert(near, (n.X, Math.Clamp(n.Y, 0, 255))); } _at = near; _drag = true; _out = false; e.Pointer.Capture(this); Tell();
    }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e); if (!_drag || _at < 0) return; var p = e.GetPosition(this); bool inner = _at > 0 && _at < _p.Count - 1; if (inner && (p.X < -26 || p.Y < -26 || p.X > Bounds.Width + 26 || p.Y > Bounds.Height + 26)) { if (!_out) { _out = true; var keep = _p[_at]; _p.RemoveAt(_at); Tell(); _p.Insert(_at, keep); } return; } _out = false; var n = Of(p); Put(n.X, n.Y); Tell();
    }
    void Put(int x, int y) { int lo = _at == 0 ? 0 : _p[_at - 1].X + 4, hi = _at == _p.Count - 1 ? 255 : _p[_at + 1].X - 4; _p[_at] = (Math.Clamp(x, Math.Min(lo, hi), Math.Max(lo, hi)), Math.Clamp(y, 0, 255)); }
    void End() { if (!_drag) return; _drag = false; if (_out) { _p.RemoveAt(_at); _at = -1; _out = false; Tell(); } }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); e.Pointer.Capture(null); End(); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); End(); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_at >= 0 && e.KeyModifiers == KeyModifiers.None) { var (x, y) = _p[_at]; switch (e.Key) { case Key.Left: Put(x - 3, y); break; case Key.Right: Put(x + 3, y); break; case Key.Up: Put(x, y + 3); break; case Key.Down: Put(x, y - 3); break; case Key.Delete or Key.Back when _at > 0 && _at < _p.Count - 1: _p.RemoveAt(_at); _at = -1; break; default: base.OnKeyDown(e); return; } e.Handled = true; Tell(); return; } base.OnKeyDown(e);
    }
    public override void Render(DrawingContext dc)
    {
        var b = Box; dc.DrawRectangle(Back, null, new Rect(Bounds.Size), 10, 10); for (int i = 1; i < 4; i++) { dc.DrawLine(Grid, new Point(b.X + b.Width * i / 4, b.Y), new Point(b.X + b.Width * i / 4, b.Bottom)); dc.DrawLine(Grid, new Point(b.X, b.Y + b.Height * i / 4), new Point(b.Right, b.Y + b.Height * i / 4)); }
        if (_tones is { } t) { double most = Math.Max(1, t.OrderDescending().Skip(3).First()); var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(b.BottomLeft, true); for (int i = 0; i < 256; i++) c.LineTo(new Point(b.X + i / 255.0 * b.Width, b.Bottom - Math.Min(1, t[i] / most) * b.Height * 0.9)); c.LineTo(b.BottomRight); c.EndFigure(true); } dc.DrawGeometry(new SolidColorBrush(_ink, 0.2), null, g); }
        var shown = _out ? _p.Where((_, i) => i != _at) : _p; var lut = ToneCurves.Lut(string.Join(';', shown.Select(q => $"{q.X},{q.Y}"))); var line = new StreamGeometry(); using (var c = line.Open()) { for (int i = 0; i < 256; i += 3) { var q = new Point(b.X + i / 255.0 * b.Width, b.Bottom - lut[i] * b.Height); if (i == 0) c.BeginFigure(q, false); else c.LineTo(q); } c.EndFigure(false); } dc.DrawGeometry(null, new Pen(new SolidColorBrush(_ink), 2), line);
        for (int i = 0; i < _p.Count; i++) if (!(_out && i == _at)) dc.DrawEllipse(i == _at ? Brushes.White : new SolidColorBrush(_ink), new Pen(Brushes.Black, 1.5), On(_p[i]), i == _at ? 6.5 : 5, i == _at ? 6.5 : 5);
    }
}
