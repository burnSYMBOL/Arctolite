namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// The long strip, for webtoons: the pictures one under the other without a gap, scrolled like a page on a phone. Comics
/// drawn that way (very tall pictures) open in it by themselves; any other can be put in it and taken out again.
/// </summary>
public sealed partial class ComicBookView
{
    const double StripWidest = 860, StripTop = 64, StripEnd = 90; bool _strip, _tall; double[] _tops = [0]; double _sy, _sx, _sz = 1; int _stripPage, _stripVersion; bool _placed;
    /// <summary>Pictures much taller than wide: drawn to be scrolled.</summary>
    internal static bool Tall(IReadOnlyList<Size> sizes) { if (sizes.Count == 0) return false; var by = sizes.Select(s => s.Height / Math.Max(1, s.Width)).OrderBy(r => r).ToList(); return by[by.Count / 2] > 2.2; }
    public bool Strip => _strip; internal double StripAt => _sy; internal double StripZoom => _sz;
    public void SetStrip(bool on) { if (_book.Strip == on && _strip == on) return; int page = Page; _grab.Stop(); StopCamera(); _book.Strip = on; if (on && _guided) { _guided = false; _s.ComicGuided = false; _free = false; } _strip = on; _start = page; _left = _right = -1; if (on) { _placed = false; LayStrip(page, 0); } else { Rebuild(true); _screen = ComicLayout.ScreenOf(_screens, page); Show(0); } Moved?.Invoke(); }

    double StripW => Math.Min(Vw, StripWidest) * _sz; double TopOf(int p) => StripTop + _tops[p] * StripW; double HeightOf(int p) => (_tops[p + 1] - _tops[p]) * StripW; double StripMax => Math.Max(0, StripTop + _tops[^1] * StripW + StripEnd - Vh); double SideMax => Math.Max(0, StripW - Vw);
    /// <summary>Lays the strip out for the window; the page (and how far down it) at the top stays.</summary>
    void LayStrip(int page = -1, double within = 0)
    {
        if (_files.Count == 0 || _stage.Bounds.Width <= 0) return; if (page < 0) { page = PageAtY(_sy); within = _placed ? (_sy - TopOf(page)) / HeightOf(page) : 0; }
        if (_tops.Length != _files.Count + 1) { _tops = new double[_files.Count + 1]; for (int i = 0; i < _files.Count; i++) _tops[i + 1] = _tops[i] + _sizes[i].Height / Math.Max(1, _sizes[i].Width); }
        _laidW = StripW; _placed = true; if (_screens.Count == 0) _screens = ComicLayout.Screens(_files.Count, false, _ => false); PutStrip(page == 0 && within == 0 ? 0 : TopOf(page) + within * HeightOf(page));
    }
    int PageAtY(double y) { if (_tops.Length < 2) return 0; double u = (y - StripTop) / Math.Max(1, StripW); int i = Array.BinarySearch(_tops, u); if (i < 0) i = ~i - 1; return Math.Clamp(i, 0, _tops.Length - 2); }
    void PutStrip(double y)
    {
        _sy = Math.Clamp(y, 0, StripMax); _sx = Math.Clamp(_sx, 0, SideMax); int now = _sy >= StripMax - 1 && StripMax > 0 ? _files.Count - 1 : PageAtY(_sy + Vh * 0.4); bool other = now != _stripPage; _stripPage = now; Redraw(); _ = LoadStrip(++_stripVersion); if (other) { AutomationProperties.SetName(_stage, Status); Moved?.Invoke(); } _sharpen.Stop(); _sharpen.Start();
    }
    /// <summary>The scrolling has come to rest: the exact place is kept.</summary>
    void StripRested() { if (_strip && !_closed) Moved?.Invoke(); }
    async Task LoadStrip(int version)
    {
        if (_pics is null || _closed) return; int first = PageAtY(_sy), last = PageAtY(_sy + Vh); var seen = Enumerable.Range(first, last - first + 1).ToList(); _pics.Shown(seen.ToArray()); double w = StripW * Dpi;
        foreach (int p in seen.Append(last + 1).Append(first - 1)) if (p >= 0 && p < _files.Count) { if (!_pics.Has(p, w)) await _pics.Get(p, w); if (_closed) return; if (seen.Contains(p)) Redraw(); if (version != _stripVersion) return; }
    }
    void PaintStrip(DrawingContext dc)
    {
        double w = StripW, x = w <= Vw ? (Vw - w) / 2 : -_sx; for (int p = PageAtY(_sy); p < _files.Count; p++)
        {
            double y = TopOf(p) - _sy; if (y > Vh) break; var at = new Rect(x, y, w, HeightOf(p) + 0.5); if (_pics!.Best(p) is { } pic) dc.DrawImage(pic, new Rect(pic.Size), at); else dc.FillRectangle(new SolidColorBrush(Color.FromArgb(0x18, 0x80, 0x80, 0x80)), at);
        }
    }
    void GlideStrip(double by, double ms = 240) { double from = _sy, to = Math.Clamp(from + by, 0, StripMax); if (Math.Abs(to - from) < 1) { if (by > 0) _w.EndOfBook(); return; } _camera.Run(Anim.Reduced ? 0 : ms, t => PutStrip(from + (to - from) * Anim.Decelerate.Ease(t))); }
    void ZoomStrip(double k, Point? at) { var p = at ?? new Point(Vw / 2, Vh / 2); double z = Math.Clamp(_sz * k, 0.4, 3); if (z == _sz) return; StopCamera(); double u = (_sy + p.Y - StripTop) / StripW, v = StripW <= Vw ? 0.5 : (_sx + p.X) / StripW; _sz = z; _laidW = StripW; _sx = v * StripW - p.X; PutStrip(StripTop + u * StripW - p.Y); }
    void DragStrip(Vector d) { _sx = _camAt.X - d.X; PutStrip(_camAt.Y - d.Y); }
    void ThrowStrip(Vector v) { if (Math.Abs(v.Y) < 0.2 || Anim.Reduced) return; double from = _sy, far = v.Y * 420; _camera.Run(900, t => PutStrip(from - far * Anim.Decelerate.Ease(t))); }
}
