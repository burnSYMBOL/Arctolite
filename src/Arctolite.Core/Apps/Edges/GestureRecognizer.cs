namespace Arctolite.Core.Apps.Edges;

/// <summary>One sampled point of a drawn gesture. <see cref="Stroke"/> numbers the finger-down … finger-up runs.</summary>
public readonly record struct StrokePoint(double X, double Y, int Stroke = 0);

/// <summary>What a drawing was recognised as.</summary>
/// <param name="Name">The template's name ("C", "Circle", or a custom gesture's name).</param>
/// <param name="Distance">The $P cloud distance to the best template (smaller is closer).</param>
/// <param name="Score">0–1: 1 is a perfect match, 0 is at the rejection distance.</param>
/// <param name="RunnerUp">The best other gesture's name (null when there's only one).</param>
/// <param name="RunnerUpDistance">Its distance (∞ when there's none).</param>
public sealed record GestureMatch(string Name, double Distance, double Score, string? RunnerUp, double RunnerUpDistance);

/// <summary>A normalised template: <see cref="PointCloud.N"/> points, scaled to a unit box and centred on its centroid.</summary>
public sealed record GestureTemplate(string Name, StrokePoint[] Points, bool Custom = false);

/// <summary>
/// The $P point-cloud recogniser (Vatavu, Anthony &amp; Wobbrock, 2012): a drawing is resampled to 32 points, scaled to
/// a unit box (keeping its proportions) and centred, then matched greedily against each template's cloud. It doesn't
/// care which way or in which order the strokes were drawn, handles several strokes, and keeps orientation ("&lt;" and
/// "&gt;" stay different). No rotation step, so it's fast: a few microseconds per template.
/// </summary>
public static class PointCloud
{
    public const int N = 32;

    /// <summary>Resample, scale and centre a drawing. Null when it's too small or has too few points to mean anything.</summary>
    public static StrokePoint[]? Normalize(IReadOnlyList<StrokePoint> raw, int n = N)
    {
        if (raw.Count < 2) return null;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in raw)
        {
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y)) return null;
            minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
        }
        double size = Math.Max(maxX - minX, maxY - minY);
        if (size < 1e-6 || PathLength(raw) < 1e-6) return null;
        var pts = Resample(raw, n);
        // Scale to a unit box, keeping the aspect ratio (a wide zigzag stays wide, a tall "M" stays tall).
        minX = pts.Min(p => p.X); minY = pts.Min(p => p.Y);
        size = Math.Max(pts.Max(p => p.X) - minX, pts.Max(p => p.Y) - minY);
        if (size < 1e-9) return null;
        for (int i = 0; i < pts.Length; i++) pts[i] = pts[i] with { X = (pts[i].X - minX) / size, Y = (pts[i].Y - minY) / size };
        double cx = pts.Average(p => p.X), cy = pts.Average(p => p.Y);
        for (int i = 0; i < pts.Length; i++) pts[i] = pts[i] with { X = pts[i].X - cx, Y = pts[i].Y - cy };
        return pts;
    }

    /// <summary>Length of the drawing, counting only movement within a stroke (not the jumps between strokes).</summary>
    public static double PathLength(IReadOnlyList<StrokePoint> pts)
    {
        double d = 0;
        for (int i = 1; i < pts.Count; i++)
            if (pts[i].Stroke == pts[i - 1].Stroke) d += Dist(pts[i - 1], pts[i]);
        return d;
    }

    /// <summary>Exactly <paramref name="n"/> points spaced evenly along the strokes.</summary>
    public static StrokePoint[] Resample(IReadOnlyList<StrokePoint> raw, int n)
    {
        double interval = PathLength(raw) / (n - 1);
        var src = raw.ToList();
        var result = new List<StrokePoint>(n) { src[0] };
        double acc = 0;
        for (int i = 1; i < src.Count; i++)
        {
            if (src[i].Stroke != src[i - 1].Stroke) continue;
            double d = Dist(src[i - 1], src[i]);
            if (d > 0 && acc + d >= interval)
            {
                double t = (interval - acc) / d;
                var q = new StrokePoint(src[i - 1].X + t * (src[i].X - src[i - 1].X), src[i - 1].Y + t * (src[i].Y - src[i - 1].Y), src[i].Stroke);
                result.Add(q);
                src.Insert(i, q); // q becomes the next segment's start
                acc = 0;
                if (result.Count == n) break;
            }
            else acc += d;
        }
        // Rounding can leave the last point out.
        while (result.Count < n) result.Add(src[^1]);
        return result.ToArray();
    }

    /// <summary>The $P distance between two normalised clouds of the same size (smaller is closer).</summary>
    public static double GreedyCloudMatch(StrokePoint[] points, StrokePoint[] template)
    {
        int n = Math.Min(points.Length, template.Length);
        int step = Math.Max(1, (int)Math.Floor(Math.Pow(n, 1 - 0.5)));
        double min = double.PositiveInfinity;
        for (int i = 0; i < n; i += step)
        {
            min = Math.Min(min, CloudDistance(points, template, i, n));
            min = Math.Min(min, CloudDistance(template, points, i, n));
        }
        return min;
    }

    static double CloudDistance(StrokePoint[] a, StrokePoint[] b, int start, int n)
    {
        Span<bool> matched = stackalloc bool[n];
        double sum = 0;
        int i = start;
        do
        {
            int index = -1;
            double best = double.PositiveInfinity;
            for (int j = 0; j < n; j++)
            {
                if (matched[j]) continue;
                double d = Dist(a[i], b[j]);
                if (d < best) { best = d; index = j; }
            }
            matched[index] = true;
            double weight = 1 - ((i - start + n) % n) / (double)n;
            sum += weight * best;
            i = (i + 1) % n;
        } while (i != start);
        return sum;
    }

    static double Dist(StrokePoint a, StrokePoint b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}

/// <summary>
/// Recognises drawn gestures against built-in shapes (<see cref="BuiltInGestures"/>) and the user's own recordings.
/// A drawing is rejected when it isn't close enough to anything (<see cref="RejectDistance"/>) or when two different
/// gestures are about equally close (<see cref="MinMargin"/>), so a scribble never runs a random action.
/// </summary>
public sealed class GestureRecognizer
{
    readonly List<GestureTemplate> _templates = new();

    /// <summary>Distance at or beyond which a drawing matches nothing. Lower = stricter.</summary>
    public double RejectDistance { get; set; } = 2.2;
    /// <summary>The runner-up (a different gesture) must be at least this much further away.</summary>
    public double MinMargin { get; set; } = 0.08;
    /// <summary>Drawings smaller than this (in the caller's units, e.g. DIPs) aren't gestures.</summary>
    public double MinSize { get; set; } = 24;

    public IReadOnlyList<GestureTemplate> Templates => _templates;

    public GestureRecognizer(bool builtIns = true)
    {
        if (builtIns) foreach (var (name, pts) in BuiltInGestures.All) Add(name, pts);
    }

    /// <summary>Adds a sample of a gesture (several samples of the same name make it more forgiving).</summary>
    public bool Add(string name, IReadOnlyList<StrokePoint> raw, bool custom = false)
    {
        var norm = PointCloud.Normalize(raw);
        if (norm is null) return false;
        _templates.Add(new GestureTemplate(name, norm, custom));
        return true;
    }

    public void RemoveAll(string name) => _templates.RemoveAll(t => t.Name == name);

    /// <summary>
    /// Ink length ÷ size above which a drawing is a scribble, not a shape (a circle is ~3, the zigzag ~4, random
    /// scratching 10 or more).
    /// </summary>
    public double MaxInkRatio { get; set; } = 9;

    /// <summary>Strictness 0 (forgiving) … 1 (strict): sets <see cref="RejectDistance"/> between 2.8 and 1.6.</summary>
    public void SetStrictness(double strictness) => RejectDistance = 2.8 - 1.2 * Math.Clamp(strictness, 0, 1);

    /// <summary>The closest gesture, or null when nothing is close enough (or the drawing is too small).</summary>
    public GestureMatch? Recognize(IReadOnlyList<StrokePoint> raw)
    {
        var all = Rank(raw);
        if (all.Count == 0) return null;
        double w = raw.Max(p => p.X) - raw.Min(p => p.X), h = raw.Max(p => p.Y) - raw.Min(p => p.Y);
        if (PointCloud.PathLength(raw) / Math.Max(w, h) > MaxInkRatio) return null;
        var best = all[0];
        if (best.Distance >= RejectDistance) return null;
        if (best.RunnerUp is not null && best.RunnerUpDistance - best.Distance < MinMargin) return null;
        return best;
    }

    /// <summary>
    /// Every gesture name with its closest distance, best first (the first carries the runner-up). Empty when the
    /// drawing is too small.
    /// </summary>
    public List<GestureMatch> Rank(IReadOnlyList<StrokePoint> raw)
    {
        var list = new List<GestureMatch>();
        if (raw.Count < 2 || _templates.Count == 0) return list;
        double w = raw.Max(p => p.X) - raw.Min(p => p.X), h = raw.Max(p => p.Y) - raw.Min(p => p.Y);
        if (Math.Max(w, h) < MinSize) return list;
        var norm = PointCloud.Normalize(raw);
        if (norm is null) return list;
        var byName = new Dictionary<string, double>();
        foreach (var t in _templates)
        {
            double d = PointCloud.GreedyCloudMatch(norm, t.Points);
            if (!byName.TryGetValue(t.Name, out var cur) || d < cur) byName[t.Name] = d;
        }
        var ordered = byName.OrderBy(kv => kv.Value).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            var (name, d) = (ordered[i].Key, ordered[i].Value);
            string? second = i == 0 && ordered.Count > 1 ? ordered[1].Key : null;
            double secondD = i == 0 && ordered.Count > 1 ? ordered[1].Value : double.PositiveInfinity;
            list.Add(new GestureMatch(name, d, Math.Clamp(1 - d / RejectDistance, 0, 1), second, secondD));
        }
        return list;
    }
}

/// <summary>
/// The shapes Arctolite Gestures knows out of the box, drawn on a 100 × 100 grid (y grows downwards). Letters are
/// drawn the usual way; direction and stroke order don't matter to the recogniser.
/// </summary>
public static class BuiltInGestures
{
    // (No "N" or square: as point clouds they're too close to "W" and the circle to be told apart reliably.)
    public const string Circle = "Circle", C = "C", M = "M", W = "W", Z = "Z", S = "S", Zigzag = "Zigzag", Check = "Check",
        Caret = "Caret", V = "V", L = "L", ArrowRight = "Arrow right", ArrowLeft = "Arrow left", Triangle = "Triangle", X = "X";

    /// <summary>Every built-in gesture's name with its drawing.</summary>
    public static IReadOnlyList<(string Name, StrokePoint[] Points)> All { get; } = Build();

    /// <summary>A friendly description for pickers ("Draw a C").</summary>
    public static string Describe(string name) => name switch
    {
        Circle => "Draw a circle",
        Zigzag => "Draw a wide zigzag",
        Check => "Draw a tick ✓",
        Caret => "Draw a peak ^",
        ArrowRight => "Draw a >",
        ArrowLeft => "Draw a <",
        Triangle => "Draw a triangle",
        X => "Draw an X (two strokes)",
        _ => "Draw " + (name.Length == 1 ? "the letter " + name : name),
    };

    static IReadOnlyList<(string, StrokePoint[])> Build() => new List<(string, StrokePoint[])>
    {
        (Circle, Arc(50, 50, 50, 50, -90, 360)),
        // C: from the upper right, round the left, to the lower right.
        (C, Arc(50, 50, 50, 50, -50, -260)),
        (M, Poly((0, 100), (0, 0), (50, 65), (100, 0), (100, 100))),
        (W, Poly((0, 0), (25, 100), (50, 35), (75, 100), (100, 0))),
        (Z, Poly((0, 0), (100, 0), (0, 100), (100, 100))),
        (S, Concat(Arc(50, 25, 50, 25, -20, -250), Arc(50, 75, 50, 25, -90, 250))),
        // A wide, low zigzag with several peaks (the screenshot gesture).
        (Zigzag, Poly((0, 30), (17, 0), (33, 30), (50, 0), (67, 30), (83, 0), (100, 30))),
        (Check, Poly((0, 55), (35, 100), (100, 0))),
        (Caret, Poly((0, 100), (50, 0), (100, 100))),
        (V, Poly((0, 0), (50, 100), (100, 0))),
        (L, Poly((0, 0), (0, 100), (70, 100))),
        (ArrowRight, Poly((0, 0), (100, 50), (0, 100))),
        (ArrowLeft, Poly((100, 0), (0, 50), (100, 100))),
        (Triangle, Poly((50, 0), (0, 100), (100, 100), (50, 0))),
        (X, Concat(Poly((0, 0), (100, 100)), Poly((100, 0), (0, 100)), stroke2: true)),
    };

    /// <summary>Points along an ellipse arc (degrees, 0 = right, positive = clockwise on screen).</summary>
    public static StrokePoint[] Arc(double cx, double cy, double rx, double ry, double startDeg, double sweepDeg, int steps = 48)
    {
        var pts = new StrokePoint[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            double a = (startDeg + sweepDeg * i / steps) * Math.PI / 180;
            pts[i] = new StrokePoint(cx + rx * Math.Cos(a), cy + ry * Math.Sin(a));
        }
        return pts;
    }

    /// <summary>Straight segments through the corners, densely sampled.</summary>
    public static StrokePoint[] Poly(params (double X, double Y)[] corners)
    {
        var pts = new List<StrokePoint>();
        for (int i = 1; i < corners.Length; i++)
        {
            var (ax, ay) = corners[i - 1];
            var (bx, by) = corners[i];
            for (int k = 0; k < 16; k++) pts.Add(new StrokePoint(ax + (bx - ax) * k / 16, ay + (by - ay) * k / 16));
        }
        pts.Add(new StrokePoint(corners[^1].X, corners[^1].Y));
        return pts.ToArray();
    }

    static StrokePoint[] Concat(StrokePoint[] a, StrokePoint[] b, bool stroke2 = false) =>
        a.Concat(stroke2 ? b.Select(p => p with { Stroke = 1 }) : b).ToArray();
}
