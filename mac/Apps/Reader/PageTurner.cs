namespace Arctolite.UI.Apps.Reader;

/// <summary>
/// The page being turned: a picture of the page as it was, laid over the new one. <b>Curl</b>: a fold line moves across
/// it; past the fold the page's back (a faint mirror of it under paper colour) lies over it, with soft shadows at the
/// fold. <b>Slide</b>: it slides away beside the new one. It turns by itself (a key, a click) or follows a finger, the
/// pointer or two fingers on the trackpad (<see cref="Drag"/>), and is let go of either way (<see cref="Release"/>).
/// A backward turn is the same thing in a mirror.
/// </summary>
public sealed class PageTurner : Control
{
    const double DurationMs = 560;
    readonly Grid _host; readonly Bitmap _old; readonly int _dir; readonly Color _paper; readonly bool _curl; readonly Action<double>? _under; readonly Mover _move = new(); bool _gone;
    /// <summary>Where the page's free edge is: at the window's far edge (flat) to as far again on the other side (turned over).</summary>
    double _edge; double _shadow = 1;
    PageTurner(Grid host, Bitmap old, int dir, Color paper, bool curl, Action<double>? under)
    {
        _host = host; _old = old; _dir = dir; _paper = paper; _curl = curl; _under = under; IsHitTestVisible = false; ClipToBounds = true; ZIndex = 50; _edge = Wide;
    }
    double Wide => Math.Max(1, _host.Bounds.Width);
    /// <summary>1 the next page, -1 the one before (as it's seen, left to right).</summary>
    public int Dir => _dir; internal bool Moving => _move.Running; /// <summary>0 flat, 1 turned.</summary>
    internal double Turned => Math.Clamp((Wide - _edge) / (_curl ? 2 * Wide : Wide), 0, 1);

    public static bool CanAnimate => Anim.Enabled && !Anim.Reduced;

    /// <summary>A picture of a control as it looks now (null when it isn't laid out).</summary>
    public static Bitmap? Capture(Control e)
    {
        if (e.Bounds.Width < 2 || e.Bounds.Height < 2) return null; double k = TopLevel.GetTopLevel(e)?.RenderScaling ?? 1;
        var r = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(e.Bounds.Width * k), (int)Math.Ceiling(e.Bounds.Height * k)), new Vector(96 * k, 96 * k)); r.Render(e); return r;
    }

    /// <summary>Lays the old page over the host, flat, before the page underneath changes. <paramref name="under"/> (slide only) is told where the new page is.</summary>
    public static PageTurner Lay(Grid host, Bitmap old, int dir, Color paper, bool curl = true, Action<double>? under = null)
    {
        foreach (var p in host.Children.OfType<PageTurner>().ToList()) p._move.Finish(); // (one still turning lands first)
        var t = new PageTurner(host, old, dir, paper, curl, under); host.Children.Add(t); t.Set(t.Wide); return t;
    }

    /// <summary>Turns by itself, from flat.</summary>
    public void Go(Action? done = null)
    {
        if (!_curl) { Release(true, done); return; }
        double w = Wide; _move.Run(DurationMs, t => { var (fold, _, dark) = PageCurlMath.At(t, w); _shadow = 1; Set(2 * fold - w, dark); }, () => Off(done));
    }

    /// <summary>
    /// Follows a finger that went down at <paramref name="from"/> (points from the left; NaN: two fingers on a trackpad)
    /// and has moved by <paramref name="by"/>. The page's edge comes to the finger over the first bit of the way and
    /// then stays under it.
    /// </summary>
    public void Drag(double by, double from = double.NaN)
    {
        _move.Stop(); double w = Wide, went = Math.Max(0, -_dir * by); double start = double.IsNaN(from) ? w : Math.Clamp(_dir > 0 ? from : w - from, 0, w);
        if (!_curl) { Set(Math.Clamp(w - went, 0, w)); return; }
        double reach = Math.Min(1, went / 140); reach = reach * reach * (3 - 2 * reach); Set(Math.Clamp(w - went - (w - start) * reach, double.IsNaN(from) ? -w : -w * 0.6, w));
    }

    /// <summary>Let go: the rest of the way over, or back flat. <paramref name="stay"/>: once there it stays until <see cref="Off"/>.</summary>
    public void Release(bool over, Action? done = null, bool stay = false)
    {
        void End() { if (stay) { Set(over ? _curl ? -Wide : 0 : Wide); done?.Invoke(); } else Off(done); }
        double w = Wide, from = _edge, to = over ? _curl ? -w : 0 : w, far = Math.Abs(to - from) / w; if (far < 0.002) { End(); return; }
        _move.Run(_curl ? Math.Clamp(300 * far, 140, 520) : Math.Clamp(320 * far, 120, 320), t => Set(from + (to - from) * Anim.EaseOut.Ease(t)), End);
    }
    /// <summary>Taken away at once.</summary>
    public void Off(Action? done = null) { if (_gone) return; _gone = true; _move.Stop(); _host.Children.Remove(this); _old.Dispose(); _under?.Invoke(0); done?.Invoke(); }

    void Set(double edge, double? dark = null) { _edge = edge; _shadow = dark ?? Math.Sin(Math.PI * Turned) * 0.45; if (!_curl) _under?.Invoke(_dir * edge); InvalidateVisual(); }

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height; if (w < 1 || h < 1 || _gone) return; var all = new Rect(0, 0, w, h); var pic = new Rect(_old.Size);
        if (!_curl)
        {
            double x = _dir * (_edge - w); dc.DrawImage(_old, pic, all.Translate(new Vector(x, 0)));
            // A soft edge, so it's clear which page lies on top while the new one can't move with it (ebooks between chapters).
            if (_under is null) { double at = _dir > 0 ? _edge : w - _edge; if (_dir > 0) dc.FillRectangle(Shade(at, 26, (0x38, 0), (0, 1)), new Rect(at, 0, 26, h)); else dc.FillRectangle(Shade(at - 26, 26, (0, 0), (0x38, 1)), new Rect(at - 26, 0, 26, h)); }
            return;
        }
        double fold = (_edge + w) / 2, flat = Math.Max(0, _edge);
        using var mirrored = _dir < 0 ? dc.PushTransform(new Matrix(-1, 0, 0, 1, w, 0)) : default;
        // The shadow the turning page casts on the next one.
        double sw = Math.Clamp(w - fold, 1, 80); dc.FillRectangle(Shade(fold, sw, ((byte)(_shadow * 255), 0), (0, 1)), new Rect(fold, 0, sw, h));
        // What still lies flat. (Backward the picture is mirrored back, so it's the right way round.)
        if (flat > 0) using (dc.PushClip(new Rect(0, 0, flat, h))) using (_dir < 0 ? dc.PushTransform(new Matrix(-1, 0, 0, 1, w, 0)) : default) dc.DrawImage(_old, pic, all);
        double back = Math.Max(0, fold - flat); if (back <= 0.5) return;
        using (dc.PushClip(new Rect(flat, 0, back, h)))
        {
            dc.FillRectangle(new SolidColorBrush(_paper), new Rect(flat, 0, back, h));
            using (dc.PushTransform(new Matrix(-1, 0, 0, 1, 2 * fold, 0))) using (dc.PushOpacity(0.14)) dc.DrawImage(_old, pic, all);
            dc.FillRectangle(Shade(flat, back, (0x30, 0), (0, 0.4), (0x10, 0.75), (0x55, 1)), new Rect(flat, 0, back, h));
        }
    }
    static LinearGradientBrush Shade(double x, double w, params (byte A, double At)[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = new RelativePoint(x, 0, RelativeUnit.Absolute), EndPoint = new RelativePoint(x + w, 0, RelativeUnit.Absolute) }; foreach (var (a, at) in stops) b.GradientStops.Add(new GradientStop(Color.FromArgb(a, 0, 0, 0), at)); return b;
    }
}

/// <summary>
/// A page held by a finger, the pointer or two fingers on the trackpad, for pages drawn by the app itself (PDFs and
/// comics): the next page lies underneath at once, and the old one follows until it's let go of. Let go too early, and
/// everything is as it was.
/// </summary>
sealed class PageGrab(Grid host, Control page)
{
    PageTurner? _t; bool _pulling; readonly Mover _back = new(); double _off;
    /// <summary>How pages turn now; the paper's colour; is there a page that way (1 to the right, -1 to the left)?</summary>
    public required Func<PageTurn> How { get; init; } public required Func<Color> Paper { get; init; } public required Func<int, bool> Can { get; init; }
    /// <summary>Shows the page that way; and back again to the one it was, exactly as it looked.</summary>
    public required Action<int> Change { get; init; } public required Action Undo { get; init; }
    /// <summary>Moves the page drawn by the view sideways (0: in its place).</summary>
    public required Action<double> Under { get; init; }
    /// <summary>The page has been let go of and has landed: turned, or not.</summary>
    public Action<bool>? Landed { get; init; }
    public bool Holding => _t is not null && !_letGo; bool _letGo, _over; internal PageTurner? Turner => _t;

    /// <summary>Moved by this much since it began (<paramref name="from"/>: where in the page, NaN for a trackpad).</summary>
    public void Move(double by, double from = double.NaN)
    {
        if (_letGo) Stop();
        if (_t is { } t && by * t.Dir > 0) { t.Off(); _t = null; Undo(); Landed?.Invoke(false); } // (back past where it began: the other way now)
        if (_t is null)
        {
            if (Math.Abs(by) < 6) { if (_pulling) Pull(by * 0.3); return; } int dir = by < 0 ? 1 : -1; if (How() == PageTurn.None) return;
            if (!Can(dir) || !PageTurner.CanAnimate) { Pull(by * (Can(dir) ? 0.7 : 0.25)); return; }
            Pull(0); _pulling = false; if (PageTurner.Capture(page) is not { } pic) return; bool curl = How() == PageTurn.Curl; _t = PageTurner.Lay(host, pic, dir, Paper(), curl, curl ? null : Under); Change(dir);
        }
        _t.Drag(by, from);
    }
    void Pull(double to) { _back.Stop(); _pulling = to != 0; _off = to; Under(to); }
    /// <summary>Lets go: <paramref name="over"/> turns the page. False: nothing was held (a page that can't follow is for the caller to turn).</summary>
    public bool End(bool over)
    {
        if (_t is not { } t) { if (_pulling) { double from = _off; _pulling = false; _back.Run(180, x => { _off = from * (1 - Anim.EaseOut.Ease(x)); Under(_off); }); } return false; }
        _letGo = true; _over = over; if (over) t.Release(true, () => { if (_t == t) Finish(); }); else t.Release(false, () => { if (_t != t) return; Undo(); _t = null; _letGo = false; Landed?.Invoke(false); }); return true;
    }
    void Finish() { _t = null; _letGo = false; Landed?.Invoke(true); }
    /// <summary>Everything lands at once (another page is asked for, or the window changes).</summary>
    public void Stop() { _back.Finish(); if (_t is not { } t) return; bool turned = _letGo && _over; t.Off(); if (turned) { Finish(); return; } _t = null; _letGo = false; Undo(); Landed?.Invoke(false); }
}
