namespace Arctolite.Core.Apps.Whiteboard;

/// <summary>
/// Where a connector runs: between the edges of its two items (not their middles), straight, as an elbow (right
/// angles, like a flowchart) or as a smooth curve (like a mind map). Recomputed whenever either item moves.
/// </summary>
public static class ConnectorGeometry
{
    /// <summary>The connector's points (a polyline; a curve comes back as many short segments).</summary>
    public static List<(double X, double Y)> Route(BoardRect a, BoardShape shapeA, BoardRect b, BoardShape shapeB, ConnectorRoute route)
    {
        if (a.IsEmpty || b.IsEmpty) return new();
        if (route == ConnectorRoute.Straight || a.Intersects(b)) return Straight(a, shapeA, b, shapeB);
        // Which way the items sit: side by side (leave right/left) or above each other (leave bottom/top).
        double gapX = Math.Max(b.X - a.Right, a.X - b.Right), gapY = Math.Max(b.Y - a.Bottom, a.Y - b.Bottom);
        bool across = gapX >= gapY;
        (double X, double Y) start, end;
        (double X, double Y) dirA, dirB;
        if (across)
        {
            bool right = b.CenterX >= a.CenterX;
            start = right ? (a.Right, a.CenterY) : (a.X, a.CenterY);
            end = right ? (b.X, b.CenterY) : (b.Right, b.CenterY);
            dirA = right ? (1, 0) : (-1, 0);
            dirB = right ? (-1, 0) : (1, 0);
        }
        else
        {
            bool down = b.CenterY >= a.CenterY;
            start = down ? (a.CenterX, a.Bottom) : (a.CenterX, a.Y);
            end = down ? (b.CenterX, b.Y) : (b.CenterX, b.Bottom);
            dirA = down ? (0, 1) : (0, -1);
            dirB = down ? (0, -1) : (0, 1);
        }
        if (route == ConnectorRoute.Elbow)
        {
            if (across)
            {
                double mx = (start.X + end.X) / 2;
                return Clean(new() { start, (mx, start.Y), (mx, end.Y), end });
            }
            double my = (start.Y + end.Y) / 2;
            return Clean(new() { start, (start.X, my), (end.X, my), end });
        }
        // Curved: a cubic Bézier leaving and arriving square to the sides.
        double reach = Math.Max(20, Dist(start, end) * 0.45);
        var c1 = (start.X + dirA.X * reach, start.Y + dirA.Y * reach);
        var c2 = (end.X + dirB.X * reach, end.Y + dirB.Y * reach);
        const int n = 28;
        var pts = new List<(double X, double Y)>(n + 1);
        for (int i = 0; i <= n; i++)
        {
            double t = i / (double)n, u = 1 - t;
            pts.Add((u * u * u * start.X + 3 * u * u * t * c1.Item1 + 3 * u * t * t * c2.Item1 + t * t * t * end.X,
                     u * u * u * start.Y + 3 * u * u * t * c1.Item2 + 3 * u * t * t * c2.Item2 + t * t * t * end.Y));
        }
        return pts;
    }

    static List<(double X, double Y)> Straight(BoardRect a, BoardShape shapeA, BoardRect b, BoardShape shapeB)
    {
        var ca = (a.CenterX, a.CenterY);
        var cb = (b.CenterX, b.CenterY);
        if (Dist(ca, cb) < 1e-6) return new() { ca, cb };
        return new() { Edge(a, shapeA, cb), Edge(b, shapeB, ca) };
    }

    /// <summary>Where the line from the item's middle towards <paramref name="toward"/> leaves its outline.</summary>
    public static (double X, double Y) Edge(BoardRect r, BoardShape shape, (double X, double Y) toward)
    {
        double cx = r.CenterX, cy = r.CenterY, dx = toward.X - cx, dy = toward.Y - cy;
        double rx = Math.Max(1e-6, r.W / 2), ry = Math.Max(1e-6, r.H / 2);
        if (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9) return (cx, cy);
        double t = shape switch
        {
            BoardShape.Ellipse => 1 / Math.Sqrt(dx * dx / (rx * rx) + dy * dy / (ry * ry)),
            BoardShape.Diamond => 1 / (Math.Abs(dx) / rx + Math.Abs(dy) / ry),
            _ => Math.Min(Math.Abs(dx) > 1e-9 ? rx / Math.Abs(dx) : double.MaxValue, Math.Abs(dy) > 1e-9 ? ry / Math.Abs(dy) : double.MaxValue),
        };
        t = Math.Min(t, 1);
        return (cx + dx * t, cy + dy * t);
    }

    static List<(double X, double Y)> Clean(List<(double X, double Y)> p)
    {
        // Drop zero-length steps (items exactly level: the elbow is a straight line).
        var r = new List<(double X, double Y)> { p[0] };
        for (int i = 1; i < p.Count; i++) if (Dist(r[^1], p[i]) > 1e-6) r.Add(p[i]);
        if (r.Count == 1) r.Add(p[^1]);
        // And corners that aren't corners (three points in a line).
        for (int i = r.Count - 2; i >= 1; i--)
        {
            var (a, b, c) = (r[i - 1], r[i], r[i + 1]);
            if (Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) < 1e-6) r.RemoveAt(i);
        }
        return r;
    }

    static double Dist((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>How far (x, y) is from the polyline (for tapping a connector).</summary>
    public static double Distance(IReadOnlyList<(double X, double Y)> pts, double x, double y)
    {
        if (pts.Count == 0) return double.MaxValue;
        if (pts.Count == 1) return Dist(pts[0], (x, y));
        double best = double.MaxValue;
        for (int i = 1; i < pts.Count; i++)
        {
            var a = pts[i - 1];
            var b = pts[i];
            double vx = b.X - a.X, vy = b.Y - a.Y, len2 = vx * vx + vy * vy;
            double t = len2 < 1e-12 ? 0 : Math.Clamp(((x - a.X) * vx + (y - a.Y) * vy) / len2, 0, 1);
            best = Math.Min(best, Dist((a.X + vx * t, a.Y + vy * t), (x, y)));
        }
        return best;
    }

    /// <summary>The point halfway along the polyline (where a connector's label goes).</summary>
    public static (double X, double Y) Middle(IReadOnlyList<(double X, double Y)> pts)
    {
        if (pts.Count == 0) return (0, 0);
        double total = 0;
        for (int i = 1; i < pts.Count; i++) total += Dist(pts[i - 1], pts[i]);
        double half = total / 2, run = 0;
        for (int i = 1; i < pts.Count; i++)
        {
            double d = Dist(pts[i - 1], pts[i]);
            if (run + d >= half && d > 0)
            {
                double t = (half - run) / d;
                return (pts[i - 1].X + (pts[i].X - pts[i - 1].X) * t, pts[i - 1].Y + (pts[i].Y - pts[i - 1].Y) * t);
            }
            run += d;
        }
        return pts[^1];
    }

    /// <summary>The two barbs of an arrowhead at <paramref name="tip"/>, coming from <paramref name="from"/>.</summary>
    public static ((double X, double Y) Left, (double X, double Y) Right) Head((double X, double Y) from, (double X, double Y) tip, double size)
    {
        double ang = Math.Atan2(tip.Y - from.Y, tip.X - from.X);
        const double spread = Math.PI / 7;
        return ((tip.X - size * Math.Cos(ang - spread), tip.Y - size * Math.Sin(ang - spread)),
                (tip.X - size * Math.Cos(ang + spread), tip.Y - size * Math.Sin(ang + spread)));
    }
}

/// <summary>Copying items: new ids, with connectors re-pointed at the copies (a connector whose ends aren't both copied is left out).</summary>
public static class BoardItemsCopy
{
    /// <param name="groups">Which group became which (ink in the same groups is copied elsewhere).</param>
    public static List<BoardItemData> CloneWithNewIds(IEnumerable<BoardItemData> items, double dx = 0, double dy = 0, Dictionary<string, string>? groups = null)
    {
        var src = items.ToList();
        var map = new Dictionary<string, string>();
        var result = new List<BoardItemData>();
        // (Copies of a group are a group of their own.)
        groups ??= new();
        string? Group(string? g) => g is null ? null : groups.TryGetValue(g, out var n) ? n : groups[g] = Guid.NewGuid().ToString("N");
        foreach (var d in src.Where(d => d.Kind != BoardItemKind.Connector))
        {
            var c = d.Clone(true);
            map[d.Id] = c.Id;
            c.Group = Group(d.Group);
            c.X += dx;
            c.Y += dy;
            if (c.Image is not null) c.Image = "images/" + c.Id + Path.GetExtension(c.Image);
            result.Add(c);
        }
        foreach (var d in src.Where(d => d.Kind == BoardItemKind.Connector))
        {
            string? f = null, t = null;
            // An end that lies free on the board needs no item.
            if (d.From is null ? d.FromAt is null : !map.TryGetValue(d.From, out f)) continue;
            if (d.To is null ? d.ToAt is null : !map.TryGetValue(d.To, out t)) continue;
            var c = d.Clone(true);
            c.From = f;
            c.To = t;
            c.Group = Group(d.Group);
            if (c.FromAt is { Length: 2 } a) c.FromAt = [a[0] + dx, a[1] + dy];
            if (c.ToAt is { Length: 2 } b) c.ToAt = [b[0] + dx, b[1] + dy];
            result.Add(c);
        }
        return result;
    }
}
