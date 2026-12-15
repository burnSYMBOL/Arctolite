namespace Arctolite.Core.Apps.Whiteboard;

/// <summary>What a rough drawing was recognised as.</summary>
public enum ShapeKind { None, Line, Arrow, Rectangle, Ellipse, Triangle, Circle, Diamond, Quadrilateral }

/// <summary>
/// A recognised shape: its kind and the clean outline to draw instead of the rough stroke (one continuous
/// polyline, in the same coordinates as the input). An arrow's outline is shaft, then tip → barb → tip → barb.
/// </summary>
public sealed record ShapeResult(ShapeKind Kind, IReadOnlyList<(double X, double Y)> Outline)
{
    public static readonly ShapeResult None = new(ShapeKind.None, Array.Empty<(double, double)>());
}

/// <summary>
/// Turns a hand-drawn stroke into a clean shape, like Freeform's "draw and hold": straight lines (snapping to
/// horizontal / vertical / 45° when close), arrows, rectangles (also drawn at an angle), circles, ellipses,
/// triangles, diamonds and other four-sided shapes. Pure geometry, no UI.
/// </summary>
public static class ShapeRecognizer
{
    /// <summary>Recognises <paramref name="pts"/>; <see cref="ShapeResult.None"/> when it doesn't look like a shape.</summary>
    public static ShapeResult Recognize(IReadOnlyList<(double X, double Y)> pts)
    {
        if (pts.Count < 3) return ShapeResult.None;
        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X), minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        double w = maxX - minX, h = maxY - minY, diag = Math.Sqrt(w * w + h * h);
        if (diag < 12) return ShapeResult.None;
        double length = PathLength(pts);
        var start = pts[0];
        var end = pts[^1];
        double gap = Dist(start, end);

        // Open strokes: a line, or an arrow (a straight shaft and a short head after the tip).
        if (gap > Math.Max(0.22 * length, 0.18 * diag))
        {
            if (IsStraight(pts, 0, pts.Count - 1, 0.07)) return Line(start, end);
            int tip = 0;
            double far = 0;
            for (int i = 0; i < pts.Count; i++) { var d = Dist(start, pts[i]); if (d > far) { far = d; tip = i; } }
            if (tip > 2 && tip < pts.Count - 2 && IsStraight(pts, 0, tip, 0.08))
            {
                double shaft = PathLength(pts, 0, tip), head = PathLength(pts, tip, pts.Count - 1);
                if (head > 0.08 * shaft && head < 1.2 * shaft) return Arrow(start, pts[tip]);
            }
            return ShapeResult.None;
        }

        // Closed strokes: rectangle (most points hug the bounding box), ellipse, triangle.
        if (w < 8 || h < 8) return ShapeResult.None;
        double tol = 0.12 * Math.Min(w, h) + 2;
        int nearEdge = 0;
        foreach (var p in pts)
        {
            double d = Math.Min(Math.Min(Math.Abs(p.X - minX), Math.Abs(p.X - maxX)), Math.Min(Math.Abs(p.Y - minY), Math.Abs(p.Y - maxY)));
            if (d <= tol) nearEdge++;
        }
        var corners = Corners(pts, 0.07 * diag);
        double cx = (minX + maxX) / 2, cy = (minY + maxY) / 2, rx = w / 2, ry = h / 2;
        double err = 0;
        foreach (var p in pts) err += Math.Abs(Math.Sqrt(Sq((p.X - cx) / rx) + Sq((p.Y - cy) / ry)) - 1);
        err /= pts.Count;

        if (corners.Count == 3 && err > 0.1) return Polygon(corners);
        // A box hugs its bounding box and reaches into its corners (a circle hugs the sides too, but never the corners).
        int boxCorners = 0;
        foreach (var (bx, by) in new[] { (minX, minY), (maxX, minY), (maxX, maxY), (minX, maxY) })
            if (pts.Any(p => Dist(p, (bx, by)) <= 1.2 * tol)) boxCorners++;
        if (nearEdge >= 0.82 * pts.Count && corners.Count <= 6 && boxCorners >= 3) return Rect(minX, minY, maxX, maxY);
        if (corners.Count == 4 && err > 0.08 && FourSided(pts, corners, minX, minY, maxX, maxY) is { } quad) return quad;
        if (err < 0.16) return Ellipse(cx, cy, rx, ry);
        if (corners.Count == 3) return Polygon(corners);
        if (corners.Count == 4 && FourSided(pts, corners, minX, minY, maxX, maxY) is { } q) return q;
        return ShapeResult.None;
    }

    /// <summary>
    /// Four corners: a diamond (corners at the middles of the box's sides, as in flowcharts), a rectangle drawn at an
    /// angle (corners near 90°; within 8° of level it's straightened), or another four-sided shape kept as drawn.
    /// </summary>
    static ShapeResult? FourSided(IReadOnlyList<(double X, double Y)> pts, List<(double X, double Y)> c, double minX, double minY, double maxX, double maxY)
    {
        double w = maxX - minX, h = maxY - minY, cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
        // Diamond: every corner near a different side's middle.
        var mids = new (double X, double Y)[] { (cx, minY), (maxX, cy), (cx, maxY), (minX, cy) };
        double tol = 0.2 * Math.Min(w, h) + 3;
        var used = new bool[4];
        int matched = 0;
        foreach (var p in c)
            for (int k = 0; k < 4; k++)
                if (!used[k] && Dist(p, mids[k]) <= tol) { used[k] = true; matched++; break; }
        if (matched == 4) return new(ShapeKind.Diamond, new[] { mids[0], mids[1], mids[2], mids[3], mids[0] });

        // Corner angles.
        bool square = true;
        for (int i = 0; i < 4; i++)
        {
            var a = c[(i + 3) % 4];
            var b = c[i];
            var d = c[(i + 1) % 4];
            double ang = Angle(a, b, d);
            if (Math.Abs(ang - 90) > 22) { square = false; break; }
        }
        if (!square)
        {
            // A convex four-sided shape stays as drawn (corners straightened); a bow-tie isn't a shape.
            if (!Convex(c)) return null;
            return new(ShapeKind.Quadrilateral, c.Append(c[0]).ToArray());
        }
        // Rectangle at an angle: the average direction of its sides (folded into 0–90°), then the stroke's extent in
        // that frame.
        double sx = 0, sy = 0;
        for (int i = 0; i < 4; i++)
        {
            var a = c[i];
            var b = c[(i + 1) % 4];
            double t = Math.Atan2(b.Y - a.Y, b.X - a.X) * 4;
            double len = Dist(a, b);
            sx += Math.Cos(t) * len;
            sy += Math.Sin(t) * len;
        }
        double theta = Math.Atan2(sy, sx) / 4;
        double deg = theta * 180 / Math.PI;
        if (Math.Abs(deg) < 8 || Math.Abs(Math.Abs(deg) - 90) < 8) return Rect(minX, minY, maxX, maxY);
        double cos = Math.Cos(-theta), sin = Math.Sin(-theta);
        double u0 = double.MaxValue, u1 = double.MinValue, v0 = double.MaxValue, v1 = double.MinValue;
        foreach (var p in pts)
        {
            double u = (p.X - cx) * cos - (p.Y - cy) * sin, v = (p.X - cx) * sin + (p.Y - cy) * cos;
            u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, v); v1 = Math.Max(v1, v);
        }
        // Points on a stroke overshoot a little at the corners: pull the box in by a touch.
        (double, double) Back(double u, double v) => (cx + u * Math.Cos(theta) - v * Math.Sin(theta), cy + u * Math.Sin(theta) + v * Math.Cos(theta));
        var r0 = Back(u0, v0);
        return new(ShapeKind.Rectangle, new[] { r0, Back(u1, v0), Back(u1, v1), Back(u0, v1), r0 });
    }

    /// <summary>The angle at b (degrees, 0–180) between b→a and b→c.</summary>
    static double Angle((double X, double Y) a, (double X, double Y) b, (double X, double Y) c)
    {
        double ux = a.X - b.X, uy = a.Y - b.Y, vx = c.X - b.X, vy = c.Y - b.Y;
        double lu = Math.Sqrt(ux * ux + uy * uy), lv = Math.Sqrt(vx * vx + vy * vy);
        if (lu < 1e-9 || lv < 1e-9) return 0;
        return Math.Acos(Math.Clamp((ux * vx + uy * vy) / (lu * lv), -1, 1)) * 180 / Math.PI;
    }

    static bool Convex(List<(double X, double Y)> c)
    {
        int sign = 0;
        for (int i = 0; i < c.Count; i++)
        {
            var a = c[i];
            var b = c[(i + 1) % c.Count];
            var d = c[(i + 2) % c.Count];
            double cross = (b.X - a.X) * (d.Y - b.Y) - (b.Y - a.Y) * (d.X - b.X);
            int sg = Math.Sign(cross);
            if (sg == 0) continue;
            if (sign == 0) sign = sg; else if (sg != sign) return false;
        }
        return true;
    }

    static double Sq(double v) => v * v;
    static double Dist((double X, double Y) a, (double X, double Y) b) => Math.Sqrt(Sq(a.X - b.X) + Sq(a.Y - b.Y));

    static double PathLength(IReadOnlyList<(double X, double Y)> p, int from = 0, int to = -1)
    {
        if (to < 0) to = p.Count - 1;
        double l = 0;
        for (int i = from + 1; i <= to; i++) l += Dist(p[i - 1], p[i]);
        return l;
    }

    static double LineDistance((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        double len = Dist(a, b);
        if (len < 1e-9) return Dist(p, a);
        return Math.Abs((b.X - a.X) * (a.Y - p.Y) - (a.X - p.X) * (b.Y - a.Y)) / len;
    }

    /// <summary>True when every point between from and to stays within <paramref name="ratio"/> × the chord of it.</summary>
    static bool IsStraight(IReadOnlyList<(double X, double Y)> p, int from, int to, double ratio)
    {
        double chord = Dist(p[from], p[to]);
        if (chord < 10) return false;
        for (int i = from; i <= to; i++) if (LineDistance(p[i], p[from], p[to]) > ratio * chord + 1.5) return false;
        // A zig-zag back and forth along the line isn't a line either.
        return PathLength(p, from, to) < chord * 1.25;
    }

    /// <summary>Corner points of a closed stroke (Ramer–Douglas–Peucker, then merging corners that sit close together).</summary>
    public static List<(double X, double Y)> Corners(IReadOnlyList<(double X, double Y)> pts, double epsilon)
    {
        // Split the loop at the point farthest from the start so RDP works on two open halves.
        int far = 0;
        double fd = 0;
        for (int i = 0; i < pts.Count; i++) { var d = Dist(pts[0], pts[i]); if (d > fd) { fd = d; far = i; } }
        var keep = new bool[pts.Count];
        keep[0] = keep[far] = keep[^1] = true;
        Rdp(pts, 0, far, epsilon, keep);
        Rdp(pts, far, pts.Count - 1, epsilon, keep);
        var c = new List<(double X, double Y)>();
        for (int i = 0; i < pts.Count; i++) if (keep[i]) c.Add(pts[i]);
        // The end closes back on the start: drop it, then merge near-duplicates and nearly straight joints.
        if (c.Count > 1 && Dist(c[0], c[^1]) < epsilon * 2.5) c.RemoveAt(c.Count - 1);
        bool changed = true;
        while (changed && c.Count > 3)
        {
            changed = false;
            for (int i = 0; i < c.Count && c.Count > 3; i++)
            {
                var prev = c[(i - 1 + c.Count) % c.Count];
                var next = c[(i + 1) % c.Count];
                if (LineDistance(c[i], prev, next) < epsilon || Dist(c[i], prev) < epsilon) { c.RemoveAt(i); changed = true; break; }
            }
        }
        return c;
    }

    static void Rdp(IReadOnlyList<(double X, double Y)> p, int a, int b, double eps, bool[] keep)
    {
        if (b <= a + 1) return;
        double max = 0;
        int idx = -1;
        for (int i = a + 1; i < b; i++) { var d = LineDistance(p[i], p[a], p[b]); if (d > max) { max = d; idx = i; } }
        if (max <= eps || idx < 0) return;
        keep[idx] = true;
        Rdp(p, a, idx, eps, keep);
        Rdp(p, idx, b, eps, keep);
    }

    /// <summary>A straight line, snapped to horizontal, vertical or 45° when it's within 6° of one.</summary>
    static ShapeResult Line((double X, double Y) a, (double X, double Y) b)
    {
        b = SnapAngle(a, b);
        return new(ShapeKind.Line, new[] { a, b });
    }

    static (double X, double Y) SnapAngle((double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
        double ang = Math.Atan2(dy, dx) * 180 / Math.PI;
        double snapped = Math.Round(ang / 45) * 45;
        if (Math.Abs(ang - snapped) > 6) return b;
        double r = snapped * Math.PI / 180;
        return (a.X + Math.Cos(r) * len, a.Y + Math.Sin(r) * len);
    }

    static ShapeResult Arrow((double X, double Y) a, (double X, double Y) tip)
    {
        tip = SnapAngle(a, tip);
        double dx = tip.X - a.X, dy = tip.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
        double head = Math.Clamp(len * 0.22, 10, 48);
        double ang = Math.Atan2(dy, dx);
        (double, double) Barb(double side) => (tip.X - head * Math.Cos(ang + side), tip.Y - head * Math.Sin(ang + side));
        var b1 = Barb(Math.PI / 7);
        var b2 = Barb(-Math.PI / 7);
        return new(ShapeKind.Arrow, new[] { a, tip, b1, tip, b2 });
    }

    static ShapeResult Rect(double x0, double y0, double x1, double y1) =>
        new(ShapeKind.Rectangle, new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1), (x0, y0) });

    static ShapeResult Ellipse(double cx, double cy, double rx, double ry)
    {
        // Nearly round: make it a circle.
        bool circle = Math.Abs(rx - ry) < 0.12 * Math.Max(rx, ry);
        if (circle) rx = ry = (rx + ry) / 2;
        const int n = 72;
        var o = new (double, double)[n + 1];
        for (int i = 0; i <= n; i++)
        {
            double t = i * 2 * Math.PI / n - Math.PI / 2;
            o[i] = (cx + rx * Math.Cos(t), cy + ry * Math.Sin(t));
        }
        return new(circle ? ShapeKind.Circle : ShapeKind.Ellipse, o);
    }

    static ShapeResult Polygon(List<(double X, double Y)> c) => new(ShapeKind.Triangle, c.Append(c[0]).ToArray());

    /// <summary>Adds points along each segment so no gap is longer than <paramref name="step"/> (the eraser needs them).</summary>
    public static List<(double X, double Y)> Densify(IReadOnlyList<(double X, double Y)> outline, double step)
    {
        var r = new List<(double X, double Y)>();
        for (int i = 0; i < outline.Count; i++)
        {
            if (i == 0) { r.Add(outline[0]); continue; }
            var a = outline[i - 1];
            var b = outline[i];
            int n = Math.Max(1, (int)Math.Ceiling(Dist(a, b) / Math.Max(0.5, step)));
            for (int k = 1; k <= n; k++) r.Add((a.X + (b.X - a.X) * k / n, a.Y + (b.Y - a.Y) * k / n));
        }
        return r;
    }
}
