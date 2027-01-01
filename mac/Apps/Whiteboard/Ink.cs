using SkiaSharp;

namespace Arctolite.UI.Whiteboard;

public enum StylusTip { Rectangle, Ellipse }

/// <summary>One point of ink: where (world coordinates) and how hard (0–1; 0.5 is the chosen width).</summary>
public readonly record struct InkPoint(double X, double Y, float Pressure);

/// <summary>A value Windows stored with a stroke or pen that the Mac doesn't use itself: kept, byte for byte, for the way back.</summary>
public sealed record InkExtra(int Tag, Guid Id, byte[] Data);

/// <summary>How a stroke looks (the same values, names and defaults as Windows' ink, which the board files use).</summary>
public sealed record DrawingAttributes
{
    public const double DefaultSize = 53 * Isf.FromHimetric, MinSize = 0.00001, MaxSize = 162329.4614173230;
    public Color Color { get; init; } = Colors.Black;
    public double Width { get; init; } = DefaultSize;
    public double Height { get; init; } = DefaultSize;
    public bool FitToCurve { get; init; }
    public bool IgnorePressure { get; init; }
    public bool IsHighlighter { get; init; }
    public StylusTip StylusTip { get; init; } = StylusTip.Ellipse;
    public IReadOnlyList<InkExtra> Extras { get; init; } = [];
}

/// <summary>
/// A stroke's points and look at one moment. It never changes, so the threads that draw tiles, save the board and make
/// pictures can all use it while the board goes on being edited.
/// </summary>
public sealed class InkShape(InkPoint[] points, DrawingAttributes look)
{
    public readonly InkPoint[] Points = points;
    public readonly DrawingAttributes Look = look;
    readonly bool _varies = !look.IgnorePressure && points.Any(p => Math.Abs(p.Pressure - 0.5f) > 0.004f);
    Rect? _bounds;
    Outline? _outline;
    /// <summary>The stroke as the board file has it (see <see cref="Isf"/>), kept so that saving only writes what's new.</summary>
    internal byte[]? Encoded;

    sealed record Outline(SKPath Path, bool Line, float Squash, double Scale);

    /// <summary>A point's width against the chosen one: from a quarter to one and three quarters, as on Windows.</summary>
    static double Factor(float pressure) => 0.25 + 1.5 * Math.Clamp(pressure, 0f, 1f);
    double Factor(in InkPoint p) => _varies ? Factor(p.Pressure) : 1;

    /// <summary>The rectangle the ink covers (its width included).</summary>
    public Rect Bounds
    {
        get
        {
            if (_bounds is { } b) return b;
            double l = double.MaxValue, t = double.MaxValue, r = double.MinValue, d = double.MinValue;
            foreach (var p in Points)
            {
                double k = Factor(p) / 2, w = Look.Width * k, h = Look.Height * k;
                l = Math.Min(l, p.X - w); r = Math.Max(r, p.X + w); t = Math.Min(t, p.Y - h); d = Math.Max(d, p.Y + h);
            }
            b = Points.Length == 0 ? Rect.Empty : new Rect(l, t, r - l, d - t);
            _bounds = b;
            return b;
        }
    }

    // ───────── drawing ─────────

    /// <summary>
    /// Draws the ink with the board at <paramref name="scale"/> and its origin at (<paramref name="ox"/>, <paramref name="oy"/>).
    /// The path is kept relative to the stroke's first point, so ink far from the board's middle stays exact.
    /// </summary>
    public void Draw(SKCanvas canvas, SKPaint paint, double scale, double ox, double oy, Color? colour = null)
    {
        if (Points.Length == 0) return;
        var o = OutlineAt(scale);
        var c = colour ?? Look.Color;
        paint.Color = new SKColor(c.R, c.G, c.B, Look.IsHighlighter ? (byte)255 : c.A);
        paint.IsAntialias = true;
        canvas.Save();
        canvas.Translate((float)(Points[0].X * scale + ox), (float)(Points[0].Y * scale + oy));
        canvas.Scale((float)scale, (float)(scale * o.Squash));
        if (o.Line)
        {
            paint.Style = SKPaintStyle.Stroke; paint.StrokeCap = SKStrokeCap.Round; paint.StrokeJoin = SKStrokeJoin.Round; paint.StrokeWidth = (float)Look.Width;
        }
        else paint.Style = SKPaintStyle.Fill;
        canvas.DrawPath(o.Path, paint);
        canvas.Restore();
    }

    /// <summary>The path as SVG draws it, relative to the first point; Line says whether it is stroked (Look.Width wide, round) or filled.</summary>
    public (string Data, bool Line, double Squash) Svg() { var o = OutlineAt(2); return (o.Path.ToSvgPathData(), o.Line, o.Squash); }

    Outline OutlineAt(double scale)
    {
        var o = _outline;
        // An outline made for a further-off view is too coarse close up; a finer one serves everywhere.
        if (o is not null && (o.Line || o.Scale >= scale)) return o;
        double fine = 2;
        while (fine < scale) fine *= 3;
        _outline = o = Build(fine);
        return o;
    }

    Outline Build(double scale)
    {
        double x0 = Points[0].X, y0 = Points[0].Y;
        if (Look.StylusTip == StylusTip.Ellipse && !_varies)
        {
            double sq = Look.Height / Look.Width;
            var path = new SKPath();
            path.MoveTo(0, 0);
            if (Points.Length == 1) path.LineTo(0, 0);
            Walk((i, a, c1, c2, b) =>
            {
                if (Look.FitToCurve && Points.Length > 2) path.CubicTo((float)(c1.X - x0), (float)((c1.Y - y0) / sq), (float)(c2.X - x0), (float)((c2.Y - y0) / sq), (float)(b.X - x0), (float)((b.Y - y0) / sq));
                else path.LineTo((float)(b.X - x0), (float)((b.Y - y0) / sq));
            });
            return Ready(path, true, (float)sq, scale);
        }
        var pts = Flatten(0.12 / scale);
        for (int i = 0; i < pts.Count; i++) pts[i] = pts[i] with { X = pts[i].X - x0, Y = pts[i].Y - y0 };
        return Ready(Look.StylusTip == StylusTip.Rectangle ? Swept(pts) : Brush(pts), false, 1, scale);

        static Outline Ready(SKPath p, bool line, float squash, double s) { _ = p.TightBounds; _ = p.IsConvex; return new Outline(p, line, squash, s); }
    }

    /// <summary>The curve through the points, one cubic a gap (handles from the neighbours, kept short so it never overshoots).</summary>
    void Walk(Action<int, InkPoint, Point, Point, InkPoint> each)
    {
        for (int i = 0; i + 1 < Points.Length; i++)
        {
            InkPoint a = Points[i], b = Points[i + 1];
            if (!Look.FitToCurve) { each(i, a, default, default, b); continue; }
            var before = i > 0 ? Points[i - 1] : a; var after = i + 2 < Points.Length ? Points[i + 2] : b;
            double d = Math.Sqrt(Sq(a, b)), d0 = Math.Sqrt(Sq(before, a)), d2 = Math.Sqrt(Sq(b, after));
            Point c1 = new(a.X, a.Y), c2 = new(b.X, b.Y);
            if (d0 + d > 0) { double k = d / (d0 + d) / 3; c1 = new(a.X + (b.X - before.X) * k, a.Y + (b.Y - before.Y) * k); }
            if (d2 + d > 0) { double k = d / (d2 + d) / 3; c2 = new(b.X - (after.X - a.X) * k, b.Y - (after.Y - a.Y) * k); }
            each(i, a, c1, c2, b);
        }
    }

    static double Sq(in InkPoint a, in InkPoint b) { double x = a.X - b.X, y = a.Y - b.Y; return x * x + y * y; }

    List<InkPoint> Flatten(double tolerance)
    {
        var list = new List<InkPoint>(Points.Length * 2) { Points[0] };
        bool curve = Look.FitToCurve && Points.Length > 2;
        Walk((i, a, c1, c2, b) =>
        {
            int n = 1;
            if (curve)
            {
                // How far the handles bend away from the straight line decides how many pieces it needs.
                double dx = Math.Max(Math.Abs(a.X - 2 * c1.X + c2.X), Math.Abs(c1.X - 2 * c2.X + b.X)), dy = Math.Max(Math.Abs(a.Y - 2 * c1.Y + c2.Y), Math.Abs(c1.Y - 2 * c2.Y + b.Y));
                n = Math.Clamp((int)Math.Ceiling(Math.Sqrt(0.75 * Math.Sqrt(dx * dx + dy * dy) / tolerance)), 1, 24);
            }
            for (int k = 1; k < n; k++)
            {
                double t = k / (double)n, u = 1 - t, A = u * u * u, B = 3 * u * u * t, C = 3 * u * t * t, D = t * t * t;
                list.Add(new InkPoint(A * a.X + B * c1.X + C * c2.X + D * b.X, A * a.Y + B * c1.Y + C * c2.Y + D * b.Y, (float)(a.Pressure + (b.Pressure - a.Pressure) * t)));
            }
            list.Add(b);
        });
        return list;
    }

    /// <summary>A round pen whose width follows the pressure: one outline along both sides, with a full circle wherever the line turns sharply.</summary>
    SKPath Brush(List<InkPoint> pts)
    {
        var path = new SKPath { FillType = SKPathFillType.Winding };
        double sq = Look.Height / Look.Width;
        for (int i = pts.Count - 1; i > 0; i--) if (Sq(pts[i], pts[i - 1]) < 1e-12) pts.RemoveAt(i);
        int n = pts.Count;
        double[] r = new double[n], x = new double[n], y = new double[n];
        for (int i = 0; i < n; i++) { r[i] = Look.Width / 2 * Factor(pts[i]); x[i] = pts[i].X; y[i] = pts[i].Y / sq; }
        void Dot(int i) => path.AddCircle((float)x[i], (float)y[i], (float)r[i]);
        if (n == 1) Dot(0);
        var left = new List<SKPoint>(n); var right = new List<SKPoint>(n);
        void Finish()
        {
            if (left.Count > 1)
            {
                // Same way round as the circles, so that overlaps add up and never cut holes.
                path.MoveTo(left[0]);
                for (int k = 1; k < left.Count; k++) path.LineTo(left[k]);
                for (int k = right.Count - 1; k >= 0; k--) path.LineTo(right[k]);
                path.Close();
            }
            left.Clear(); right.Clear();
        }
        for (int i = 0; i < n && n > 1; i++)
        {
            double nx = 0, ny = 0, ax = 0, ay = 0, bx = 0, by = 0;
            if (i > 0) { double dx = x[i] - x[i - 1], dy = y[i] - y[i - 1], d = Math.Sqrt(dx * dx + dy * dy); ax = dy / d; ay = -dx / d; }
            if (i < n - 1) { double dx = x[i + 1] - x[i], dy = y[i + 1] - y[i], d = Math.Sqrt(dx * dx + dy * dy); bx = dy / d; by = -dx / d; }
            void Side(double u, double v) { left.Add(new((float)(x[i] + u * r[i]), (float)(y[i] + v * r[i]))); right.Add(new((float)(x[i] - u * r[i]), (float)(y[i] - v * r[i]))); }
            if (i == 0) { Dot(i); Side(bx, by); }
            else if (i == n - 1) { Side(ax, ay); Finish(); Dot(i); }
            else if (ax * bx + ay * by < 0.9) { Side(ax, ay); Finish(); Dot(i); Side(bx, by); }
            else { nx = ax + bx; ny = ay + by; double d = Math.Sqrt(nx * nx + ny * ny); Side(nx / d, ny / d); }
        }
        if (Math.Abs(sq - 1) > 1e-6) path.Transform(SKMatrix.CreateScale(1, (float)sq));
        return path;
    }

    /// <summary>A flat-edged pen (the highlighter): everything its rectangle passes over.</summary>
    SKPath Swept(List<InkPoint> pts)
    {
        var path = new SKPath { FillType = SKPathFillType.Winding };
        Span<SKPoint> c = stackalloc SKPoint[8];
        for (int i = 0; i < Math.Max(1, pts.Count - 1); i++)
        {
            var a = pts[i]; var b = pts[Math.Min(i + 1, pts.Count - 1)];
            double ka = Factor(a) / 2, kb = Factor(b) / 2;
            Corners(c, a, Look.Width * ka, Look.Height * ka); Corners(c[4..], b, Look.Width * kb, Look.Height * kb);
            Hull(path, c);
        }
        return path;

        static void Corners(Span<SKPoint> c, in InkPoint p, double w, double h)
        {
            c[0] = new((float)(p.X - w), (float)(p.Y - h)); c[1] = new((float)(p.X + w), (float)(p.Y - h)); c[2] = new((float)(p.X + w), (float)(p.Y + h)); c[3] = new((float)(p.X - w), (float)(p.Y + h));
        }
        static void Hull(SKPath path, Span<SKPoint> pts)
        {
            // Andrew's monotone chain; always the same way round.
            pts.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
            Span<SKPoint> h = stackalloc SKPoint[18];
            int k = 0;
            static float Cross(SKPoint o, SKPoint a, SKPoint b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
            for (int i = 0; i < pts.Length; i++) { while (k >= 2 && Cross(h[k - 2], h[k - 1], pts[i]) <= 0) k--; h[k++] = pts[i]; }
            for (int i = pts.Length - 2, t = k + 1; i >= 0; i--) { while (k >= t && Cross(h[k - 2], h[k - 1], pts[i]) <= 0) k--; h[k++] = pts[i]; }
            path.MoveTo(h[0]);
            for (int i = 1; i < k - 1; i++) path.LineTo(h[i]);
            path.Close();
        }
    }

    // ───────── geometry ─────────

    /// <summary>Half the pen's width between two points (flat and oval pens count as their middle size).</summary>
    double Half(in InkPoint a, in InkPoint b) => (Look.Width + Look.Height) / 4 * (Factor(a) + Factor(b)) / 2;

    /// <summary>Whether a round tip of this diameter, moved from a to b, touches the ink.</summary>
    public bool Touches(Point a, Point b, double diameter)
    {
        double r = diameter / 2;
        var box = Bounds;
        if (Math.Max(a.X, b.X) + r < box.X || Math.Min(a.X, b.X) - r > box.Right || Math.Max(a.Y, b.Y) + r < box.Y || Math.Min(a.Y, b.Y) - r > box.Bottom) return false;
        for (int i = 0; i < Math.Max(1, Points.Length - 1); i++)
        {
            var p = Points[i]; var q = Points[Math.Min(i + 1, Points.Length - 1)];
            if (Near(p, q, a, b, r + Half(p, q)) is not null) return true;
        }
        return false;
    }

    /// <summary>
    /// The part (0–1 along p → q) of a piece of the stroke that lies within <paramref name="r"/> of the line a → b, or null.
    /// That neighbourhood is convex, so it is one stretch: what the two round ends and the straight middle cover together.
    /// </summary>
    static (double From, double To)? Near(in InkPoint p, in InkPoint q, Point a, Point b, double r)
    {
        double from = double.MaxValue, to = double.MinValue, dx = q.X - p.X, dy = q.Y - p.Y;
        void Take(double t0, double t1) { t0 = Math.Max(0, t0); t1 = Math.Min(1, t1); if (t0 <= t1) { from = Math.Min(from, t0); to = Math.Max(to, t1); } }
        double px = p.X, py = p.Y;
        void Disc(Point c)
        {
            double ex = px - c.X, ey = py - c.Y, A = dx * dx + dy * dy, B = ex * dx + ey * dy, C = ex * ex + ey * ey - r * r;
            if (A < 1e-18) { if (C <= 0) Take(0, 1); return; }
            double D = B * B - A * C;
            if (D < 0) return;
            D = Math.Sqrt(D);
            Take((-B - D) / A, (-B + D) / A);
        }
        Disc(a);
        double lx = b.X - a.X, ly = b.Y - a.Y, len = Math.Sqrt(lx * lx + ly * ly);
        if (len > 1e-9)
        {
            Disc(b);
            lx /= len; ly /= len;
            double t0 = 0, t1 = 1;
            // Clip against the straight middle: 0 ≤ along ≤ len, −r ≤ across ≤ r.
            bool Clip(double at, double step, double lo, double hi)
            {
                if (Math.Abs(step) < 1e-12) return at >= lo && at <= hi;
                double u = (lo - at) / step, v = (hi - at) / step;
                if (u > v) (u, v) = (v, u);
                t0 = Math.Max(t0, u); t1 = Math.Min(t1, v);
                return t0 <= t1;
            }
            double ex = px - a.X, ey = py - a.Y;
            if (Clip(ex * lx + ey * ly, dx * lx + dy * ly, 0, len) && Clip(ey * lx - ex * ly, dy * lx - dx * ly, -r, r)) Take(t0, t1);
        }
        return from <= to ? (from, to) : null;
    }

    /// <summary>What's left of the stroke after a round eraser moved from a to b: null when it wasn't touched, else the pieces.</summary>
    public List<InkPoint[]>? Erase(Point a, Point b, double diameter)
    {
        double r = diameter / 2;
        if (Points.Length == 1) return Touches(a, b, diameter) ? [] : null;
        var pieces = new List<InkPoint[]>(); var now = new List<InkPoint>();
        bool cut = false;
        static InkPoint At(in InkPoint p, in InkPoint q, double t) => t <= 0 ? p : t >= 1 ? q : new InkPoint(p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t, (float)(p.Pressure + (q.Pressure - p.Pressure) * t));
        void End() { if (now.Count > 1) pieces.Add(now.ToArray()); now.Clear(); }
        now.Add(Points[0]);
        for (int i = 0; i + 1 < Points.Length; i++)
        {
            var p = Points[i]; var q = Points[i + 1];
            if (Near(p, q, a, b, r + Half(p, q)) is not { } hit) { if (now.Count == 0) now.Add(p); now.Add(q); continue; }
            cut = true;
            if (hit.From > 0) { if (now.Count == 0) now.Add(p); now.Add(At(p, q, hit.From)); }
            End();
            if (hit.To < 1) { now.Add(At(p, q, hit.To)); now.Add(q); }
        }
        End();
        return cut ? pieces : null;
    }

    /// <summary>How much of the stroke's length lies inside a closed outline (0–1).</summary>
    public double ShareInside(IReadOnlyList<Point> outline)
    {
        if (Points.Length == 1) return Inside(outline, Points[0].X, Points[0].Y) ? 1 : 0;
        double all = 0, inside = 0;
        for (int i = 0; i + 1 < Points.Length; i++)
        {
            var p = Points[i]; var q = Points[i + 1];
            double d = Math.Sqrt(Sq(p, q));
            all += d;
            // Long straight pieces are looked at in several places.
            int n = Math.Clamp((int)Math.Ceiling(d / Math.Max(1e-9, Math.Max(Bounds.Width, Bounds.Height)) * 24), 1, 24), hits = 0;
            for (int k = 0; k < n; k++) { double t = (k + 0.5) / n; if (Inside(outline, p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t)) hits++; }
            inside += d * hits / n;
        }
        return all > 0 ? inside / all : Inside(outline, Points[0].X, Points[0].Y) ? 1 : 0;
    }

    /// <summary>Whether a point is inside a closed outline (even–odd).</summary>
    public static bool Inside(IReadOnlyList<Point> o, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = o.Count - 1; i < o.Count; j = i++)
            if (o[i].Y > y != o[j].Y > y && x < (o[j].X - o[i].X) * (y - o[i].Y) / (o[j].Y - o[i].Y) + o[i].X) inside = !inside;
        return inside;
    }
}

/// <summary>A stroke on the board: its shape now, its layer, and word when either changes.</summary>
public sealed class Stroke(InkShape shape, string? layer = null)
{
    InkShape _shape = shape;
    string? _layer = layer;
    /// <summary>What Windows stored with the stroke besides its layer (kept for the way back).</summary>
    public IReadOnlyList<InkExtra> Extras { get; set; } = [];

    static readonly Guid GroupId = new("b1d4a6f2-5c0e-4f7b-8a93-0f6e2d7c91b8");
    /// <summary>The group the stroke belongs to (see <see cref="Arctolite.Core.Apps.Whiteboard.BoardItemData.Group"/>), kept with the ink as one more value of our own, written as the layer is.</summary>
    public string? Group
    {
        get => Extras.FirstOrDefault(e => e.Id == GroupId)?.Data is { Length: >= 2 } d ? System.Text.Encoding.Unicode.GetString(d, 2, d.Length - 2) : null;
        set
        {
            if (Group == value) return;
            var rest = Extras.Where(e => e.Id != GroupId).ToList();
            if (value is not null) rest.Add(new InkExtra(0, GroupId, [8, 0, .. System.Text.Encoding.Unicode.GetBytes(value)]));
            Extras = rest; Shape = new InkShape(Points, Look);
        }
    }

    public Stroke(IEnumerable<InkPoint> points, DrawingAttributes look, string? layer = null) : this(new InkShape(points.ToArray(), look), layer) { }

    public InkShape Shape { get => _shape; set { if (_shape == value) return; _shape = value; Invalidated?.Invoke(this); } }
    public InkPoint[] Points { get => _shape.Points; set => Shape = new InkShape(value, Look); }
    public DrawingAttributes Look { get => _shape.Look; set => Shape = new InkShape(Points, value); }
    /// <summary>The id of the layer the stroke is on, saved with the ink; none for ink from before layers.</summary>
    public string? Layer { get => _layer; set { if (_layer == value) return; _layer = value; Shape = new InkShape(Points, Look); } }
    public event Action<Stroke>? Invalidated;

    public Rect GetBounds() => _shape.Bounds;
    public Stroke Clone() => new(_shape, _layer) { Extras = Extras };
    /// <summary>The same pen, layer and extras with other points.</summary>
    public Stroke Piece(InkPoint[] points) => new(new InkShape(points, Look), _layer) { Extras = Extras };

    /// <summary>Moves or scales the points (the pen keeps its width, as on Windows).</summary>
    public void Transform(Matrix m)
    {
        var p = Points;
        var to = new InkPoint[p.Length];
        for (int i = 0; i < p.Length; i++) to[i] = new InkPoint(p[i].X * m.M11 + p[i].Y * m.M21 + m.M31, p[i].X * m.M12 + p[i].Y * m.M22 + m.M32, p[i].Pressure);
        Points = to;
    }
}

/// <summary>The board's ink in drawing order.</summary>
public sealed class StrokeCollection : IReadOnlyList<Stroke>
{
    readonly List<Stroke> _list = new();
    readonly HashSet<Stroke> _set = new();
    /// <summary>What came off and what went on.</summary>
    public event Action<IReadOnlyList<Stroke>, IReadOnlyList<Stroke>>? StrokesChanged;

    public StrokeCollection() { }
    public StrokeCollection(IEnumerable<Stroke> strokes) { foreach (var s in strokes) if (_set.Add(s)) _list.Add(s); }

    public int Count => _list.Count;
    public Stroke this[int i] => _list[i];
    public bool Contains(Stroke s) => _set.Contains(s);
    public IEnumerator<Stroke> GetEnumerator() => _list.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _list.GetEnumerator();

    public void Add(Stroke s) => Add([s]);
    public void Add(IEnumerable<Stroke> strokes)
    {
        var added = new List<Stroke>();
        foreach (var s in strokes) if (_set.Add(s)) { _list.Add(s); added.Add(s); }
        if (added.Count > 0) StrokesChanged?.Invoke([], added);
    }
    public void Remove(Stroke s) => Remove([s]);
    public void Remove(IEnumerable<Stroke> strokes)
    {
        var gone = strokes.Where(_set.Remove).ToList();
        if (gone.Count == 0) return;
        if (gone.Count == 1) _list.RemoveAt(_list.LastIndexOf(gone[0])); else _list.RemoveAll(s => !_set.Contains(s));
        StrokesChanged?.Invoke(gone, []);
    }
    /// <summary>Puts pieces in a stroke's place in the drawing order.</summary>
    public void Replace(Stroke s, IReadOnlyList<Stroke> with)
    {
        int i = _list.LastIndexOf(s);
        if (i < 0) return;
        _set.Remove(s); _list.RemoveAt(i); _list.InsertRange(i, with);
        foreach (var w in with) _set.Add(w);
        StrokesChanged?.Invoke([s], with);
    }
    public void Clear() { if (_list.Count == 0) return; var gone = _list.ToList(); _list.Clear(); _set.Clear(); StrokesChanged?.Invoke(gone, []); }

    public Rect GetBounds() => _list.Select(s => s.GetBounds()).Around();
    public StrokeCollection Clone() => new(_list.Select(s => s.Clone()));
}

/// <summary>Draws a layer's ink in its order: highlighters first (each colour once, however often it overlaps itself), then the pens.</summary>
static class InkDraw
{
    /// <summary>A highlighter lets half of what's under it through, as Windows draws it.</summary>
    public const byte HighlighterAlpha = 128;

    public static void Highlighters(SKCanvas canvas, SKPaint paint, IEnumerable<InkShape> shapes, double scale, double ox, double oy, bool whiteToBlack = false)
    {
        List<(Color C, List<InkShape> S)>? groups = null;
        foreach (var s in shapes)
        {
            if (!s.Look.IsHighlighter) continue;
            var c = Color.FromRgb(s.Look.Color.R, s.Look.Color.G, s.Look.Color.B);
            groups ??= new();
            var g = groups.FirstOrDefault(x => x.C == c);
            if (g.S is null) groups.Add(g = (c, new()));
            g.S.Add(s);
        }
        if (groups is null) return;
        using var half = new SKPaint { Color = new SKColor(255, 255, 255, HighlighterAlpha) };
        foreach (var (c, list) in groups)
        {
            canvas.SaveLayer(half);
            foreach (var s in list) s.Draw(canvas, paint, scale, ox, oy, whiteToBlack && c == Colors.White ? Colors.Black : null);
            canvas.Restore();
        }
    }

    public static void Pens(SKCanvas canvas, SKPaint paint, IEnumerable<InkShape> shapes, double scale, double ox, double oy, bool whiteToBlack = false)
    {
        foreach (var s in shapes)
            if (!s.Look.IsHighlighter) s.Draw(canvas, paint, scale, ox, oy, whiteToBlack && s.Look.Color == Colors.White ? Colors.Black : null);
    }

    public static void All(SKCanvas canvas, IReadOnlyCollection<InkShape> shapes, double scale, double ox, double oy, bool whiteToBlack = false)
    {
        using var paint = new SKPaint();
        Highlighters(canvas, paint, shapes, scale, ox, oy, whiteToBlack);
        Pens(canvas, paint, shapes, scale, ox, oy, whiteToBlack);
    }
}
