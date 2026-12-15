namespace Arctolite.Core.Apps.Edges;

/// <summary>A rectangle in physical screen pixels (what Win32 uses with per-monitor DPI awareness).</summary>
public readonly record struct PxRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;
    public bool Intersects(PxRect o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
    public static PxRect FromLTRB(int l, int t, int r, int b) => new(l, t, r - l, b - t);
}

/// <summary>A display as Windows reports it: device name, whole screen and work area (physical pixels) and scale (1.5 = 150 %).</summary>
public sealed record MonitorInfo(string Device, PxRect Bounds, PxRect Work, double Scale, bool Primary);

/// <summary>Where a handle goes: its window (the touch area) and the visible bar inside it, both in physical pixels.</summary>
public readonly record struct HandlePlacement(PxRect Window, PxRect Bar);

/// <summary>
/// Placement of edge handles (pure, physical pixels, per monitor). A handle hugs the work-area edge on its side (so a
/// bottom handle that takes the mouse sits above the taskbar), or, for touch-only handles, the screen's own edge (over
/// the taskbar: <see cref="AtScreenEdge"/>), a few pixels in from it: Windows' own touch edge swipes start on the
/// outermost pixels, so those still reach Windows (or nothing, when turned off) instead of the handle.
/// </summary>
public static class HandleGeometry
{
    /// <summary>The shortest a handle can be, in DIPs.</summary>
    public const double MinLengthDip = 40;

    /// <param name="side">Which edge.</param>
    /// <param name="mon">The monitor.</param>
    /// <param name="positionPct">Where the handle's middle sits along the edge (0 = top/left … 100 = bottom/right).</param>
    /// <param name="lengthPct">How long it is, as a share of the edge.</param>
    /// <param name="touchDip">Width of the touch area (DIPs).</param>
    /// <param name="barDip">Thickness of the visible bar (DIPs).</param>
    /// <param name="insetDip">Gap between the screen edge and the handle (DIPs).</param>
    /// <param name="atScreenEdge">
    /// Hug the screen's own edge on <paramref name="side"/> (the monitor bounds) instead of the work area's, so the handle
    /// lies over a taskbar on that edge (see <see cref="AtScreenEdge"/>). Its length still follows the work area.
    /// </param>
    public static HandlePlacement Place(EdgeSide side, MonitorInfo mon, double positionPct, double lengthPct, double touchDip, double barDip, double insetDip, bool atScreenEdge = false)
    {
        double s = mon.Scale > 0.25 ? mon.Scale : 1;
        var w = mon.Work.IsEmpty ? mon.Bounds : mon.Work;
        if (atScreenEdge && !mon.Work.IsEmpty)
        {
            var b = mon.Bounds;
            w = side switch
            {
                EdgeSide.Left => PxRect.FromLTRB(b.X, w.Y, w.Right, w.Bottom),
                EdgeSide.Right => PxRect.FromLTRB(w.X, w.Y, b.Right, w.Bottom),
                EdgeSide.Top => PxRect.FromLTRB(w.X, b.Y, w.Right, w.Bottom),
                _ => PxRect.FromLTRB(w.X, w.Y, w.Right, b.Bottom),
            };
        }
        bool vertical = side is EdgeSide.Left or EdgeSide.Right;
        int spanStart = vertical ? w.Y : w.X;
        int span = vertical ? w.Height : w.Width;
        int len = (int)Math.Round(Math.Clamp(lengthPct, 1, 100) / 100 * span);
        len = Math.Min(span, Math.Max(len, (int)Math.Round(MinLengthDip * s)));
        int centre = spanStart + (int)Math.Round(Math.Clamp(positionPct, 0, 100) / 100 * span);
        int start = Math.Clamp(centre - len / 2, spanStart, spanStart + span - len);
        int thick = Math.Max(1, (int)Math.Round(Math.Max(touchDip, barDip) * s));
        int inset = Math.Max(0, (int)Math.Round(insetDip * s));
        int bar = Math.Clamp((int)Math.Round(barDip * s), 1, thick);
        // The bar is on the edge side of the touch area, so it lines up with the edge.
        return side switch
        {
            EdgeSide.Left => new(new PxRect(w.X + inset, start, thick, len), new PxRect(w.X + inset, start, bar, len)),
            EdgeSide.Right => new(new PxRect(w.Right - inset - thick, start, thick, len), new PxRect(w.Right - inset - bar, start, bar, len)),
            EdgeSide.Top => new(new PxRect(start, w.Y + inset, len, thick), new PxRect(start, w.Y + inset, len, bar)),
            _ => new(new PxRect(start, w.Bottom - inset - thick, len, thick), new PxRect(start, w.Bottom - inset - bar, len, bar)),
        };
    }

    /// <summary>
    /// Whether a handle hugs the screen's own edge (over a taskbar on that side) rather than the work area's. Touch-only
    /// handles do: a swipe up "from the bottom" starts on the taskbar, and Windows gives a touch to the window under its
    /// first point for its whole life, so a band sitting above the taskbar never saw it (3.16.0–3.16.1's bottom band).
    /// Over the taskbar a touch-only band costs nothing: the mouse goes through, and touch taps and presses are handed
    /// on to the taskbar. Handles that take the mouse keep to the work area (they'd cover the taskbar's buttons).
    /// </summary>
    public static bool AtScreenEdge(HandleConfig h) => h.TouchOnly;

    /// <summary>Where a handle's touch area and bar go on a monitor (its settings, <see cref="AtScreenEdge"/> included).</summary>
    public static HandlePlacement Place(HandleConfig h, MonitorInfo mon) =>
        Place(h.Side, mon, h.Position, h.Length, h.TouchWidth, h.Thickness, h.Inset, AtScreenEdge(h));

    /// <summary>
    /// 3.21: where to check that a handle really is the window under a finger (its middle and near both ends, along the
    /// middle of the touch area), so one covered by another always-on-top window is noticed and raised again.
    /// </summary>
    public static IReadOnlyList<(int X, int Y)> ProbePoints(PxRect r)
    {
        if (r.IsEmpty) return Array.Empty<(int, int)>();
        bool vertical = r.Height >= r.Width;
        int mid = vertical ? r.X + r.Width / 2 : r.Y + r.Height / 2;
        int start = vertical ? r.Y : r.X, len = vertical ? r.Height : r.Width;
        var along = new[] { start + len / 10, start + len / 2, start + len - 1 - len / 10 };
        return along.Select(a => vertical ? (mid, a) : (a, mid)).ToArray();
    }

    /// <summary>True when <paramref name="r"/> reaches outside the monitor's work area (over a taskbar).</summary>
    public static bool OutsideWork(MonitorInfo mon, PxRect r)
    {
        var w = mon.Work;
        if (w.IsEmpty) return false;
        return r.X < w.X || r.Y < w.Y || r.Right > w.Right || r.Bottom > w.Bottom;
    }

    /// <summary>
    /// Which monitors a handle goes on: "all", "primary" (the default), or a device name ("\\.\DISPLAY2"; falls back to
    /// the primary display when that one isn't connected).
    /// </summary>
    public static IReadOnlyList<MonitorInfo> Targets(IReadOnlyList<MonitorInfo> monitors, string? selector)
    {
        if (monitors.Count == 0) return monitors;
        var primary = monitors.FirstOrDefault(m => m.Primary) ?? monitors[0];
        if (string.Equals(selector, "all", StringComparison.OrdinalIgnoreCase)) return monitors;
        if (string.IsNullOrWhiteSpace(selector) || string.Equals(selector, "primary", StringComparison.OrdinalIgnoreCase)) return new[] { primary };
        var m = monitors.FirstOrDefault(x => string.Equals(x.Device, selector, StringComparison.OrdinalIgnoreCase));
        return new[] { m ?? primary };
    }

    /// <summary>Converts a point in physical pixels to DIPs on a monitor (relative to its top-left corner).</summary>
    public static (double X, double Y) ToDip(MonitorInfo mon, double px, double py) =>
        ((px - mon.Bounds.X) / mon.Scale, (py - mon.Bounds.Y) / mon.Scale);

    /// <summary>The monitor containing a physical point (or the nearest one).</summary>
    public static MonitorInfo? MonitorAt(IReadOnlyList<MonitorInfo> monitors, int x, int y)
    {
        foreach (var m in monitors) if (m.Bounds.Contains(x, y)) return m;
        MonitorInfo? best = null;
        double bestD = double.MaxValue;
        foreach (var m in monitors)
        {
            double dx = Math.Max(0, Math.Max(m.Bounds.X - x, x - m.Bounds.Right)), dy = Math.Max(0, Math.Max(m.Bounds.Y - y, y - m.Bounds.Bottom));
            double d = dx * dx + dy * dy;
            if (d < bestD) { bestD = d; best = m; }
        }
        return best;
    }

    /// <summary>
    /// True when the handle's edge is shared with another monitor (e.g. the right edge of the left screen in a
    /// side-by-side setup): the pointer slides across that edge, so a handle there gets in the way of the mouse.
    /// </summary>
    public static bool IsInnerEdge(IReadOnlyList<MonitorInfo> monitors, MonitorInfo mon, EdgeSide side)
    {
        var b = mon.Bounds;
        foreach (var o in monitors)
        {
            if (o == mon) continue;
            var ob = o.Bounds;
            bool overlapV = ob.Y < b.Bottom && b.Y < ob.Bottom, overlapH = ob.X < b.Right && b.X < ob.Right;
            if (side == EdgeSide.Left && ob.Right == b.X && overlapV) return true;
            if (side == EdgeSide.Right && ob.X == b.Right && overlapV) return true;
            if (side == EdgeSide.Top && ob.Bottom == b.Y && overlapH) return true;
            if (side == EdgeSide.Bottom && ob.Y == b.Bottom && overlapH) return true;
        }
        return false;
    }

    /// <summary>Pairs of handle indexes whose placements overlap on the same monitor (the editor warns about them).</summary>
    public static List<(int A, int B)> Overlaps(IReadOnlyList<PxRect> placed)
    {
        var list = new List<(int, int)>();
        for (int i = 0; i < placed.Count; i++)
            for (int j = i + 1; j < placed.Count; j++)
                if (placed[i].Intersects(placed[j])) list.Add((i, j));
        return list;
    }
}
