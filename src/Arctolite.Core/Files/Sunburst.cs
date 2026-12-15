namespace Arctolite.Core.Files;

/// <summary>One slice of a sunburst ring: a folder or file, its ring (1 = next to the centre) and its angles in degrees (0 = top, clockwise).</summary>
public readonly record struct SunSegment(StorageNode Node, int Ring, double Start, double Sweep)
{
    public double End => Start + Sweep;
}

/// <summary>
/// The sunburst layout of the storage map: the folder you're in is the centre, what's inside it the first ring (each
/// slice's angle is its share of the size), what's inside those the next ring, and so on. Slices too thin to see or
/// tap are left out (their space stays empty), so a drive with a million files still draws quickly.
/// </summary>
public static class Sunburst
{
    public static List<SunSegment> Layout(StorageNode centre, int rings = 4, double minSweep = 0.75, int maxSegments = 4000)
    {
        var list = new List<SunSegment>();
        void Walk(StorageNode node, int ring, double start, double sweep)
        {
            if (ring > rings || node.Size <= 0 || list.Count >= maxSegments) return;
            double at = start;
            foreach (var child in node.Children.Where(c => c.Size > 0).OrderByDescending(c => c.Size))
            {
                double s = sweep * Math.Min(1, child.Size / (double)node.Size);
                if (s < minSweep) break; // sorted by size: the rest are even thinner
                list.Add(new SunSegment(child, ring, at, s));
                if (list.Count >= maxSegments) return;
                if (child.Children.Count > 0) Walk(child, ring + 1, at, s);
                at += s;
            }
        }
        Walk(centre, 1, 0, 360);
        return list;
    }

    /// <summary>The angle (degrees, 0 = straight up, clockwise) of a point relative to the centre.</summary>
    public static double AngleOf(double dx, double dy)
    {
        var a = Math.Atan2(dx, -dy) * 180 / Math.PI;
        return a < 0 ? a + 360 : a;
    }

    /// <summary>A point on a circle at an angle (0 = top, clockwise).</summary>
    public static (double x, double y) Point(double cx, double cy, double r, double angle)
    {
        var rad = angle * Math.PI / 180;
        return (cx + r * Math.Sin(rad), cy - r * Math.Cos(rad));
    }

    /// <summary>Which ring a distance from the centre is in (0 = the centre circle, -1 = outside every ring).</summary>
    public static int RingAt(double distance, double centreRadius, double ringWidth, int rings) =>
        distance <= centreRadius ? 0 : distance > centreRadius + ringWidth * rings ? -1 : 1 + (int)((distance - centreRadius) / ringWidth);

    /// <summary>The slice under a point, if any.</summary>
    public static SunSegment? HitTest(IReadOnlyList<SunSegment> segments, double dx, double dy, double centreRadius, double ringWidth, int rings)
    {
        int ring = RingAt(Math.Sqrt(dx * dx + dy * dy), centreRadius, ringWidth, rings);
        if (ring <= 0) return null;
        double a = AngleOf(dx, dy);
        foreach (var s in segments) if (s.Ring == ring && a >= s.Start && a < s.End) return s;
        return null;
    }
}
