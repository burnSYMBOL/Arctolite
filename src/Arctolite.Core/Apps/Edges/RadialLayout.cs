namespace Arctolite.Core.Apps.Edges;

/// <summary>A plain rectangle in DIPs.</summary>
public readonly record struct DRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width / 2;
    public double CenterY => Y + Height / 2;
    public bool Contains(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;
    public bool Intersects(DRect o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
    public DRect Inflate(double d) => new(X - d, Y - d, Width + 2 * d, Height + 2 * d);
}

/// <summary>One slice of a radial menu: its centre angle and width (degrees; 0 = right, 90 = down) and its icon's centre.</summary>
public readonly record struct RadialSlot(int Index, double AngleDeg, double SpanDeg, double X, double Y);

/// <summary>A laid-out ring: where the menu's centre ended up, its radius, and the slots (absolute positions).</summary>
public sealed record RadialPlan(double CenterX, double CenterY, double Radius, bool FullCircle, IReadOnlyList<RadialSlot> Slots);

/// <summary>
/// Lays out Arctolite Orbit's radial menu around the fingertip and finds the slice under the finger (pure). Near a
/// screen edge or corner the slices turn to the free side (a half ring at an edge, a quarter ring in a corner) so the
/// finger never has to reach off-screen; if even that doesn't fit, the ring is moved in from the edge.
/// </summary>
public static class RadialLayout
{
    /// <summary>
    /// Plans a ring of <paramref name="count"/> slots of radius <paramref name="slotRadius"/> on a circle of
    /// <paramref name="radius"/> around (cx, cy), keeping every slot inside <paramref name="bounds"/> less <paramref name="margin"/>.
    /// </summary>
    public static RadialPlan Plan(int count, double cx, double cy, double radius, double slotRadius, DRect bounds, double margin = 8)
    {
        if (count <= 0) return new RadialPlan(cx, cy, radius, true, Array.Empty<RadialSlot>());
        var inner = new DRect(bounds.X + margin + slotRadius, bounds.Y + margin + slotRadius,
            Math.Max(0, bounds.Width - 2 * (margin + slotRadius)), Math.Max(0, bounds.Height - 2 * (margin + slotRadius)));
        if (FitsFully(cx, cy, radius, inner)) return Ring(count, cx, cy, radius, -90, 360, true);

        // At an edge or in a corner: an arc on the free side, centred on the finger. A slightly bigger ring gives the
        // slices more room on a short arc.
        foreach (double grow in new[] { 1.0, 1.2, 1.4, 1.6 })
        {
            double rr = radius * grow;
            var (start, sweep) = LargestFreeArc(cx, cy, rr, inner);
            if (sweep >= Need(count, rr, slotRadius) * count) return Ring(count, cx, cy, rr, start, sweep, false);
        }

        // Not enough room around the finger: move the centre in from the edges until the full ring fits (or as far as
        // the screen allows), then try again.
        double ncx = inner.Width >= 2 * radius ? Math.Clamp(cx, inner.X + radius, inner.Right - radius) : inner.CenterX;
        double ncy = inner.Height >= 2 * radius ? Math.Clamp(cy, inner.Y + radius, inner.Bottom - radius) : inner.CenterY;
        if (FitsFully(ncx, ncy, radius, inner)) return Ring(count, ncx, ncy, radius, -90, 360, true);
        var (s2, sw2) = LargestFreeArc(ncx, ncy, radius, inner);
        return sw2 > 0 ? Ring(count, ncx, ncy, radius, s2, sw2, false) : Ring(count, ncx, ncy, radius, -90, 360, true);
    }

    /// <summary>
    /// A second ring for a slice's sub-items: an arc at <paramref name="radius"/>, centred on the parent's angle, each item
    /// <paramref name="spanDeg"/> wide, turned toward the screen's free side when it would run off an edge.
    /// </summary>
    public static RadialPlan PlanSubRing(int count, double cx, double cy, double parentAngle, double radius, double spanDeg, double slotRadius, DRect bounds, double margin = 8)
    {
        var inner = new DRect(bounds.X + margin + slotRadius, bounds.Y + margin + slotRadius,
            Math.Max(0, bounds.Width - 2 * (margin + slotRadius)), Math.Max(0, bounds.Height - 2 * (margin + slotRadius)));
        double sweep = Math.Min(360, spanDeg * count);
        // Try the centred arc, then nudge it either way (up to 180°) until every item is on screen.
        for (int k = 0; k <= 36; k++)
        {
            foreach (int sign in k == 0 ? new[] { 1 } : new[] { 1, -1 })
            {
                double start = parentAngle - sweep / 2 + sign * k * 5;
                var plan = Ring(count, cx, cy, radius, start, sweep, sweep >= 360);
                if (plan.Slots.All(s => inner.Contains(s.X, s.Y))) return plan;
            }
        }
        return Ring(count, cx, cy, radius, parentAngle - sweep / 2, sweep, sweep >= 360);
    }

    /// <summary>
    /// The slot under (x, y): -1 inside the dead zone (the middle, where letting go cancels) or beyond
    /// <paramref name="maxDistance"/>, or when the finger points outside a partial ring.
    /// </summary>
    public static int HitTest(RadialPlan plan, double x, double y, double deadZone, double maxDistance = double.PositiveInfinity)
    {
        double dx = x - plan.CenterX, dy = y - plan.CenterY;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist < deadZone || dist > maxDistance || plan.Slots.Count == 0) return -1;
        double angle = Math.Atan2(dy, dx) * 180 / Math.PI;
        int best = -1;
        double bestDiff = double.MaxValue;
        foreach (var s in plan.Slots)
        {
            double diff = AngleDiff(angle, s.AngleDeg);
            if (diff < bestDiff) { bestDiff = diff; best = s.Index; }
        }
        if (plan.FullCircle) return best;
        // Partial ring: allow half a slice beyond the ends, nothing past that.
        var slot = plan.Slots.First(s => s.Index == best);
        return bestDiff <= slot.SpanDeg / 2 + Math.Min(25, slot.SpanDeg / 2) ? best : -1;
    }

    /// <summary>Smallest difference between two angles (0–180).</summary>
    public static double AngleDiff(double a, double b)
    {
        double d = Math.Abs(((a - b) % 360 + 540) % 360 - 180);
        return d;
    }

    static RadialPlan Ring(int count, double cx, double cy, double radius, double startDeg, double sweepDeg, bool full)
    {
        double step = sweepDeg / count;
        var slots = new RadialSlot[count];
        for (int i = 0; i < count; i++)
        {
            // A full ring starts with a slice straight up; an arc spreads its slices evenly inside the arc.
            double a = full ? startDeg + step * i : startDeg + step * (i + 0.5);
            double r = a * Math.PI / 180;
            slots[i] = new RadialSlot(i, Normalize(a), step, cx + radius * Math.Cos(r), cy + radius * Math.Sin(r));
        }
        return new RadialPlan(cx, cy, radius, full, slots);
    }

    /// <summary>Room each slot needs on the circle (degrees), with a little air between neighbours.</summary>
    static double Need(int count, double radius, double slotRadius) =>
        Math.Min(360.0 / count, 2 * Math.Asin(Math.Min(1, slotRadius / radius)) * 180 / Math.PI * 1.15);

    static double Normalize(double a) => ((a % 360) + 540) % 360 - 180;

    static bool FitsFully(double cx, double cy, double r, DRect inner) =>
        cx - r >= inner.X && cx + r <= inner.Right && cy - r >= inner.Y && cy + r <= inner.Bottom;

    /// <summary>The longest run of angles (2° steps) whose point on the circle is inside <paramref name="inner"/>.</summary>
    static (double Start, double Sweep) LargestFreeArc(double cx, double cy, double r, DRect inner)
    {
        const int steps = 180;
        var ok = new bool[steps];
        for (int i = 0; i < steps; i++)
        {
            double a = i * 2 * Math.PI / 180;
            ok[i] = inner.Contains(cx + r * Math.Cos(a), cy + r * Math.Sin(a));
        }
        if (ok.All(v => v)) return (-90, 360);
        if (!ok.Any(v => v)) return (0, 0);
        // Start counting just after a blocked angle so a run that wraps past 0° is measured in one piece.
        int from = Array.IndexOf(ok, false);
        int bestStart = 0, bestLen = 0, curStart = 0, curLen = 0;
        for (int k = 1; k <= steps; k++)
        {
            int i = (from + k) % steps;
            if (ok[i]) { if (curLen == 0) curStart = i; curLen++; if (curLen > bestLen) { bestLen = curLen; bestStart = curStart; } }
            else curLen = 0;
        }
        // The run covers [start, start + len - 1] in 2° steps; keep a degree of air at both ends.
        return (bestStart * 2 + 1, Math.Max(0, (bestLen - 1) * 2 - 2));
    }
}
