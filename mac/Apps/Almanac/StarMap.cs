using System.Globalization;
using Arctolite.Core.Apps.Almanac;
using Avalonia.Media.Immutable;

namespace Arctolite.UI.Apps.Almanac;

/// <summary>
/// The sky as a picture to turn: drag to look around, pinch or scroll to zoom, click something to hear about it.
/// Stars are drawn by brightness and colour, with the constellations, the planets, the Sun, the Moon in its phase, the
/// Milky Way and the ground below the horizon (a stereographic view, so figures keep their shape). It draws only when
/// something changed: a still sky costs nothing.
/// </summary>
public sealed class StarMap : Control
{
    public const double Closest = 8, Widest = 205;
    DateTime _utc = DateTime.UtcNow; GeoPoint _at; double _az = 180, _alt = 35, _fov = 100; SkyThing? _sel; readonly Dictionary<(string, int, uint), FormattedText> _words = [];
    bool _down, _moved; Point _from, _last; readonly List<(Point At, double R, SkyThing What, double Weight)> _hits = [];
    public event Action<SkyThing?>? Picked; public event Action? Looked;
    static AlmanacSettings S => AlmanacApp.Settings;

    public StarMap() { ClipToBounds = true; Focusable = true; Cursor = new Cursor(StandardCursorType.Hand); AddHandler(PointerTouchPadGestureMagnifyEvent, (_, e) => { e.Handled = true; Zoom(1 + (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y), e.GetPosition(this)); }); }

    public DateTime Utc { get => _utc; set { _utc = value; InvalidateVisual(); } }
    public GeoPoint At { get => _at; set { _at = value; InvalidateVisual(); } }
    public double Az => _az; public double Alt => _alt; public double Fov => _fov;
    public SkyThing? Selected { get => _sel; set { _sel = value; InvalidateVisual(); } }
    public void Redraw() => InvalidateVisual();

    public void Look(double az, double alt, double? fov = null) { _az = AstroMath.Norm(az); _alt = Math.Clamp(alt, -25, 90); if (fov is { } f) _fov = Math.Clamp(f, Closest, Widest); InvalidateVisual(); Looked?.Invoke(); }
    public void WholeSky() => Look(_at.Latitude < 0 ? 0 : 180, 90, 200);

    /// <summary>Turns to a thing (a short glide, unless motion is reduced).</summary>
    public void Turn(SkyThing t, double? fov = null)
    {
        var (r, d) = t.Where(_utc, _at); var (alt, az) = AstroMath.Horizontal(r, d, _utc, _at.Latitude, _at.Longitude); double a0 = _az, h0 = _alt, f0 = _fov, f1 = fov ?? Math.Min(_fov, 70), da = AstroMath.Signed(az - a0);
        int turn = ++_glide; if (Anim.Reduced || TopLevel.GetTopLevel(this) is not { } top) { Look(az, alt, f1); return; } TimeSpan? begin = null;
        void Step(TimeSpan now) { if (turn != _glide || _down) return; begin ??= now; double k = Math.Clamp((now - begin.Value).TotalMilliseconds / 420, 0, 1), e = 1 - Math.Pow(1 - k, 3); Look(a0 + da * e, h0 + (alt - h0) * e, f0 + (f1 - f0) * e); if (k < 1) top.RequestAnimationFrame(Step); }
        top.RequestAnimationFrame(Step);
    }
    int _glide;

    // ───────── fingers, mouse, keys ─────────
    protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; Focus(); _glide++; _down = true; _moved = false; _from = _last = e.GetPosition(this); e.Pointer.Capture(this); e.Handled = true; }
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e); if (!_down) return; var p = e.GetPosition(this); if (!_moved && Math.Abs(p.X - _from.X) + Math.Abs(p.Y - _from.Y) < 5) return; _moved = true; Pan(p.X - _last.X, p.Y - _last.Y); _last = p; e.Handled = true;
    }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); if (!_down) return; _down = false; e.Pointer.Capture(null); e.Handled = true; if (_moved) return; Picked?.Invoke(Hit(e.GetPosition(this))); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); _down = false; }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) { base.OnPointerWheelChanged(e); e.Handled = true; Zoom(Math.Exp(Math.Clamp(e.Delta.Y, -4, 4) * 0.12), e.GetPosition(this)); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e); if (e.Handled || e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return; double by = Math.Min(Bounds.Width, Bounds.Height) / 8; e.Handled = true;
        switch (e.Key) { case Key.Left: Pan(by, 0); break; case Key.Right: Pan(-by, 0); break; case Key.Up: Pan(0, by); break; case Key.Down: Pan(0, -by); break; case Key.OemPlus or Key.Add: Zoom(1.25); break; case Key.OemMinus or Key.Subtract: Zoom(0.8); break; case Key.Escape when _sel is not null: Picked?.Invoke(null); break; default: e.Handled = false; break; }
    }
    public void Pan(double dx, double dy) { double k = AstroMath.Deg / Scale; Look(_az - dx * k / Math.Max(0.25, AstroMath.Cos(_alt)), _alt + dy * k); }
    public void Zoom(double by, Point? about = null)
    {
        if (!(by > 0)) return; double was = _fov, f = Math.Clamp(_fov / by, Closest, Widest); if (f == was) return; var p = about ?? new Point(Bounds.Width / 2, Bounds.Height / 2); double dx = p.X - Bounds.Width / 2, dy = p.Y - Bounds.Height / 2, k = 1 - f / was; _fov = f;
        // The point under the finger stays there (near enough for a curved sky).
        if (about is not null && f < 150) { double s = AstroMath.Deg / Scale * (was / f) * k; Look(_az + dx * s / Math.Max(0.25, AstroMath.Cos(_alt)), _alt - dy * s); } else Look(_az, _alt);
    }
    double Scale => Math.Max(50, Math.Min(Bounds.Width, Bounds.Height)) / 2 / (2 * Math.Tan(_fov / 4 * AstroMath.Rad));

    /// <summary>The thing nearest to a point, the brighter of two equally near.</summary>
    SkyThing? Hit(Point p) => _hits.Select(h => (h.What, d: Math.Sqrt(Math.Pow(h.At.X - p.X, 2) + Math.Pow(h.At.Y - p.Y, 2)) - h.R, h.Weight)).Where(x => x.d < 18).OrderBy(x => x.d + x.Weight).Select(x => x.What).FirstOrDefault();
    /// <summary>Where a thing is on the picture (the checks click there); null when it's out of sight.</summary>
    internal Point? Spot(string name) => _hits.Where(h => h.What.Name == name).Select(h => (Point?)h.At).FirstOrDefault();

    // ───────── drawing ─────────
    static readonly Color[] Tints = [Color.FromRgb(0xA6, 0xC4, 0xFF), Color.FromRgb(0xD2, 0xE0, 0xFF), Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0xFF, 0xF6, 0xDC), Color.FromRgb(0xFF, 0xDD, 0xA8), Color.FromRgb(0xFF, 0xB8, 0x7A)];
    static readonly Dictionary<uint, IImmutableSolidColorBrush> Brushes_ = [];
    static IImmutableSolidColorBrush B(Color c, double a = 1)
    {
        // For eyes used to the dark: everything in red.
        if (S.MapRed) { int l = Math.Max(c.R, Math.Max(c.G, c.B)); c = Color.FromArgb(c.A, (byte)l, (byte)(l / 9), (byte)(l / 14)); }
        var k = Color.FromArgb((byte)Math.Clamp(Math.Round(c.A * a / 8) * 8, 0, 255), c.R, c.G, c.B).ToUInt32(); if (Brushes_.TryGetValue(k, out var b)) return b; if (Brushes_.Count > 3000) Brushes_.Clear(); return Brushes_[k] = new ImmutableSolidColorBrush(k);
    }
    static Color Mix(Color a, Color b, double k) { k = Math.Clamp(k, 0, 1); byte M(byte x, byte y) => (byte)(x + (y - x) * k); return Color.FromRgb(M(a.R, b.R), M(a.G, b.G), M(a.B, b.B)); }
    static readonly Color Night = Color.FromRgb(0x05, 0x08, 0x12), Dusk = Color.FromRgb(0x12, 0x20, 0x3A), Day = Color.FromRgb(0x24, 0x46, 0x6C), Gold = Color.FromRgb(0xF5, 0xC2, 0x42), Ground = Color.FromRgb(0x0C, 0x12, 0x10);
    static Color Of(Planet p) => p switch { Planet.Mercury => Color.FromRgb(0xD8, 0xCF, 0xC4), Planet.Venus => Color.FromRgb(0xFF, 0xF8, 0xE2), Planet.Mars => Color.FromRgb(0xFF, 0x8A, 0x5A), Planet.Jupiter => Color.FromRgb(0xFF, 0xE3, 0xBC), _ => Color.FromRgb(0xF4, 0xDC, 0x9A) };

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height; if (w < 10 || h < 10) return; _hits.Clear(); var box = new Rect(0, 0, w, h); double s = Scale, cx = w / 2, cy = h / 2; var turn = StarSky.Turn(_utc, _at);
        double sa = AstroMath.Sin(_az), ca = AstroMath.Cos(_az), sh = AstroMath.Sin(_alt), ch = AstroMath.Cos(_alt); V3 fwd = new(sa * ch, ca * ch, sh), right = new(ca, -sa, 0), up = new(-sa * sh, -ca * sh, ch);
        Point? P(V3 v, double edge = 0.12) { double d = 1 + fwd.Dot(v); return d < edge ? null : new Point(cx + 2 * right.Dot(v) / d * s, cy - 2 * up.Dot(v) / d * s); }
        bool In(Point p, double m = 20) => p.X > -m && p.Y > -m && p.X < w + m && p.Y < h + m;
        bool Seen(V3 v) => !S.MapGround || v.Z > -0.01;
        var (sr, sd, _, _) = Sun(); var sunAt = turn.OfDate(V3.At(sr, sd)); double sun = AstroMath.Asin(sunAt.Z);
        dc.FillRectangle(B(sun > -6 ? Mix(Dusk, Day, (sun + 6) / 8) : Mix(Night, Dusk, (sun + 18) / 12)), box);

        // The Milky Way: soft bands along the galaxy's equator, wider towards its middle.
        if (S.MapMilkyWay)
            foreach (var (wide, a) in new[] { (1.3, 0.031), (1.1, 0.031), (0.92, 0.031), (0.75, 0.031), (0.58, 0.031), (0.42, 0.031), (0.27, 0.031), (0.13, 0.031) })
            {
                var g = new StreamGeometry(); using (var c = g.Open())
                {
                    c.SetFillRule(FillRule.NonZero);
                    for (int l = 0; l < 360; l += 5)
                    {
                        double W(double x) => wide * (9 + 7 * Math.Exp(-Math.Pow(AstroMath.Signed(x) / 35, 2))); Point? G(double x, double b) => P(turn.Of2000(Galactic(x, b)), 0.25);
                        if (G(l, W(l)) is { } p1 && G(l + 5, W(l + 5)) is { } p2 && G(l + 5, -W(l + 5)) is { } p3 && G(l, -W(l)) is { } p4) { c.BeginFigure(p1, true); c.LineTo(p2); c.LineTo(p3); c.LineTo(p4); c.EndFigure(true); }
                    }
                }
                dc.DrawGeometry(B(Color.FromRgb(0xB8, 0xC8, 0xF0), a), null, g);
            }
        if (S.MapGrid)
        {
            var pen = new ImmutablePen(B(Colors.White, 0.13), 1); void Path(Func<double, V3> f, double from, double to, double step) { var g = new StreamGeometry(); using (var c = g.Open()) { bool open = false; for (double t = from; t <= to + 0.01; t += step) { if (P(f(t)) is { } p) { if (open) c.LineTo(p); else { c.BeginFigure(p, false); open = true; } } else if (open) { c.EndFigure(false); open = false; } } if (open) c.EndFigure(false); } dc.DrawGeometry(null, pen, g); }
            for (int a = S.MapGround ? 30 : -60; a < 90; a += 30) { double al = a; Path(t => StarSky.Toward(al, t), 0, 360, 4); } for (int a = 0; a < 360; a += 45) { double az = a; Path(t => StarSky.Toward(t, az), S.MapGround ? 0 : -88, 88, 4); }
        }

        // Constellations. The lines are pulled back a little from the stars.
        var stars = StarSky.Stars; var at = new Point?[stars.Count]; double limit = _fov > 130 ? 4.5 : _fov > 80 ? 5.0 : 5.7; var picked = _sel?.Kind == SkyKind.Figure ? ((Figure)_sel.Of!).Code : null;
        for (int i = 0; i < stars.Count; i++) { var v = turn.Of2000(stars[i].At); if (Seen(v) || S.MapLines) at[i] = P(v); }
        if (S.MapLines || picked is not null)
            foreach (var f in StarSky.Figures)
            {
                if (!S.MapLines && f.Code != picked) continue; var pen = new ImmutablePen(f.Code == picked ? B(Gold, 0.9) : B(Color.FromRgb(0x7C, 0xA0, 0xE0), 0.42), f.Code == picked ? 1.6 : 1.1);
                foreach (var l in f.Lines) for (int i = 1; i < l.Length; i++) if (at[l[i - 1]] is { } a && at[l[i]] is { } b && (In(a, 200) || In(b, 200)) && Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) is var len && len > 14 && len < w + h) { var k = (b - a) / Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) * 5; dc.DrawLine(pen, a + k, b - k); }
            }

        var bright = new List<Point>(); var signs = new List<(Point At, string Text, double Size, Color Ink, double A, double Gap)>(); double grow = Math.Clamp(1 + (80 - _fov) / 120, 0.8, 1.6);
        for (int i = 0; i < stars.Count; i++)
        {
            var st = stars[i]; if (st.Mag > limit || at[i] is not { } p || !In(p) || !Seen(turn.Of2000(st.At))) continue; double r = Math.Max(0.55, (0.55 + Math.Pow(Math.Max(0, 5.8 - st.Mag), 1.25) * 0.34) * grow), a = Math.Clamp(1.15 - (st.Mag - 2.5) * 0.22, 0.38, 1); var tint = Tints[StarSky.Tint(st.Bv)];
            if (st.Mag < 2.6) bright.Add(p); if (st.Mag < 1.6) dc.DrawEllipse(B(tint, 0.14), null, p, r * 2.5, r * 2.5); dc.DrawEllipse(B(tint, a), null, p, r, r); if (st.Mag < 4.6 || _fov < 60) _hits.Add((p, r, new(SkyKind.Star, st.Label, st), st.Mag * 1.4));
            if (S.MapNames && st.Name.Length > 0 && st.Mag < (_fov > 130 ? 0.9 : _fov > 70 ? 1.7 : _fov > 35 ? 2.9 : 5)) signs.Add((p, st.Name, 12, tint, 0.85, r + 4)); else if (S.MapNames && _fov < 22 && st.Designation.Length > 0 && st.Mag < 5) signs.Add((p, st.Designation, 11, tint, 0.65, r + 4));
        }
        if (S.MapClusters)
            foreach (var d in StarSky.Deep)
            {
                if (d.Mag > (_fov > 130 ? 2 : _fov > 60 ? 4.5 : 8)) continue; var v = turn.Of2000(d.At); if (!Seen(v) || P(v) is not { } p || !In(p)) continue; var ink = Color.FromRgb(0x8F, 0xE3, 0xD0); dc.DrawEllipse(B(ink, 0.16), new ImmutablePen(B(ink, 0.8), 1, new ImmutableDashStyle([2, 2], 0)), p, 7, 7);
                _hits.Add((p, 7, new(SkyKind.Deep, d.Name, d), 2)); if (S.MapNames && _fov < 110) signs.Add((p, d.Name, 11.5, ink, 0.85, 11));
            }

        // The wanderers.
        var first = new List<(Point At, string Text, double Size, Color Ink, double A, double Gap)>();
        foreach (var p in Enum.GetValues<Planet>())
        {
            var d = Planets.Detail(p, _utc); var v = turn.OfDate(V3.At(d.Ra, d.Dec)); if (!Seen(v) || P(v) is not { } q || !In(q)) continue; double r = Math.Clamp(4.6 - d.Magnitude * 0.75, 2.6, 7.5) * Math.Min(1.3, grow); var ink = Of(p); dc.DrawEllipse(B(ink, 0.16), null, q, r * 2, r * 2); dc.DrawEllipse(B(ink), null, q, r, r);
            if (p == Planet.Saturn) using (dc.PushTransform(Matrix.CreateRotation(-0.35) * Matrix.CreateTranslation(q.X, q.Y))) dc.DrawEllipse(null, new ImmutablePen(B(ink, 0.9), 1.3), new Point(), r * 2, r * 0.7); _hits.Add((q, r, new(SkyKind.Planet, p.ToString(), p), -6)); first.Add((q, p.ToString(), 13, ink, 1, r + 6));
        }
        if (Seen(sunAt) && P(sunAt) is { } sp && In(sp, 60)) { double r = Math.Max(11, 0.267 * AstroMath.Rad * s); for (int i = 3; i > 0; i--) dc.DrawEllipse(B(Color.FromRgb(0xFF, 0xD9, 0x6A), 0.13), null, sp, r + i * 7, r + i * 7); dc.DrawEllipse(B(Color.FromRgb(0xFF, 0xE8, 0x9A)), null, sp, r, r); _hits.Add((sp, r, new(SkyKind.Sun, "Sun"), -8)); first.Add((sp, "Sun", 13, Color.FromRgb(0xFF, 0xE8, 0x9A), 1, r + 6)); }
        var (mr, md) = Ephemeris.MoonTopocentric(_utc, _at.Latitude, _at.Longitude); var moonAt = turn.OfDate(V3.At(mr, md));
        if (Seen(moonAt) && P(moonAt) is { } mp && In(mp, 60))
        {
            // Its lit side faces the Sun along the sky.
            double r = Math.Max(11, 0.26 * AstroMath.Rad * s), dot = sunAt.Dot(moonAt); var to = new V3(moonAt.X + (sunAt.X - dot * moonAt.X) * 0.02, moonAt.Y + (sunAt.Y - dot * moonAt.Y) * 0.02, moonAt.Z + (sunAt.Z - dot * moonAt.Z) * 0.02); double ang = P(to) is { } q ? AstroMath.Atan2(mp.X - q.X, mp.Y - q.Y) : 0;
            dc.DrawEllipse(B(Color.FromRgb(0xF4, 0xF0, 0xE0), 0.1), null, mp, r * 1.9, r * 1.9); dc.DrawEllipse(B(Color.FromRgb(0x3A, 0x3E, 0x48)), null, mp, r, r); var lit = MoonShape.LitOutline(MoonInfo.At(_utc).Illumination, ang); var g = new StreamGeometry(); using (var c = g.Open()) for (int i = 0; i < lit.Count; i++) { var k = new Point(mp.X + lit[i].X * r, mp.Y + lit[i].Y * r); if (i == 0) c.BeginFigure(k, true); else c.LineTo(k); }
            dc.DrawGeometry(B(Color.FromRgb(0xF4, 0xF0, 0xE0)), null, g); _hits.Add((mp, r, new(SkyKind.Moon, "Moon"), -8)); first.Add((mp, "Moon", 13, Color.FromRgb(0xF4, 0xF0, 0xE0), 1, r + 6));
        }

        // The ground: everything outside the horizon, which is a circle in this view.
        double half = Math.Abs(sh) < 0.01 ? (sh < 0 ? -0.01 : 0.01) : sh;
        if (S.MapGround)
        {
            double r = 2 / Math.Abs(half) * s, y = cy - 2 * ch / half * s; var disc = new EllipseGeometry(new Rect(cx - r, y - r, 2 * r, 2 * r)); Geometry ground = disc; if (half > 0) { var gg = new GeometryGroup { FillRule = FillRule.EvenOdd }; gg.Children.Add(new RectangleGeometry(box.Inflate(4))); gg.Children.Add(disc); ground = gg; }
            dc.DrawGeometry(B(Ground), null, ground); dc.DrawEllipse(null, new ImmutablePen(B(Color.FromRgb(0x6E, 0x8C, 0x7C), 0.9), 1.4), new Point(cx, y), r, r);
        }

        // Words last, none over another.
        var taken = new List<Rect>(); string[] sides = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        for (int i = 0; i < 8; i++) if (P(StarSky.Toward(0, i * 45)) is { } p && In(p, 0)) { var t = Words(sides[i], i % 2 == 0 ? 16 : 12, i % 2 == 0 ? Gold : Colors.White, i % 2 == 0 ? 1 : 0.7); double y = _alt > 70 ? p.Y - t.Height / 2 : p.Y + 5; if (_alt > 70) { var o = new Vector(p.X - cx, p.Y - cy); o = o / Math.Max(1, o.Length) * 13; p += o; y = p.Y - t.Height / 2; } var q = new Rect(p.X - t.Width / 2, y, t.Width, t.Height); dc.DrawText(t, q.TopLeft); taken.Add(q); }
        void Say((Point At, string Text, double Size, Color Ink, double A, double Gap) x, bool middle = false)
        {
            var t = Words(x.Text, x.Size, x.Ink, x.A); var q = middle ? new Rect(x.At.X - t.Width / 2, x.At.Y - t.Height / 2, t.Width, t.Height) : new Rect(x.At.X + x.Gap, x.At.Y - t.Height / 2, t.Width, t.Height); if (!middle && q.Right > w - 4) q = q.WithX(x.At.X - x.Gap - t.Width); var full = q.Inflate(2); if (middle) foreach (var up in new[] { 0, 17, -17, 32, -32 }) { var z = full.Translate(new Vector(0, up)); if (taken.Any(z.Intersects) || bright.Any(z.Contains)) continue; full = z; q = q.Translate(new Vector(0, up)); break; }
            if (taken.Any(full.Intersects)) return; taken.Add(full); dc.DrawText(t, q.TopLeft);
        }
        foreach (var x in first) Say(x);
        if (S.MapNames) foreach (var f in StarSky.Figures) { if (f.Lines.Count == 0 && f.Code != picked) continue; var v = turn.Of2000(f.At); if (S.MapGround && v.Z < 0.02 || P(v) is not { } p || !In(p, 0)) continue; bool on = f.Code == picked; int n = taken.Count; Say((p, f.Name.ToUpperInvariant(), _fov > 130 ? 9.5 : 11, on ? Gold : Color.FromRgb(0x8E, 0xAC, 0xE6), on ? 1 : 0.72, 0), middle: true); if (taken.Count > n) _hits.Add((taken[^1].Center, 6, new(SkyKind.Figure, f.Name, f), 12)); }
        foreach (var x in signs) Say(x);

        if (_sel is not null) { var (r, d) = _sel.Where(_utc, _at); if (_sel.Kind != SkyKind.Figure && turn.OfDate(V3.At(r, d)) is var v && Seen(v) && P(v) is { } p) { var pen = new ImmutablePen(B(Gold), 1.8); double k = _sel.Kind is SkyKind.Sun or SkyKind.Moon ? 20 : 15; dc.DrawEllipse(null, pen, p, k, k); } }
    }

    DateTime _sunFor; (double, double, double, double) _sun;
    (double, double, double, double) Sun() { if (_sunFor != _utc) { var p = Ephemeris.Sun(_utc); _sun = (p.Ra, p.Dec, 0, 0); _sunFor = _utc; } return _sun; }

    /// <summary>A point of the galaxy's own map (0°, 0° is its middle) among the stars of 2000.</summary>
    static V3 Galactic(double l, double b)
    {
        // The pole and the node (IAU 1958, for 2000).
        double x = AstroMath.Cos(b) * AstroMath.Cos(l), y = AstroMath.Cos(b) * AstroMath.Sin(l), z = AstroMath.Sin(b);
        return new(-0.0548755604 * x + 0.4941094279 * y - 0.8676661490 * z, -0.8734370902 * x - 0.4448296300 * y - 0.1980763734 * z, -0.4838350155 * x + 0.7469822445 * y + 0.4559837762 * z);
    }

    FormattedText Words(string text, double size, Color ink, double a)
    {
        var b = B(ink, a); var key = (text, (int)(size * 2), b.Color.ToUInt32()); if (_words.TryGetValue(key, out var t)) return t; if (_words.Count > 800) _words.Clear();
        return _words[key] = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Skin.UiFont, FontStyle.Normal, FontWeight.SemiBold), size, b);
    }
}
