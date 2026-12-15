namespace Arctolite.Core.Apps.Photos;

/// <summary>Crop shapes. Saved by name in the sidecar.</summary>
public enum CropAspect { Free, Original, Square, R4x3, R3x4, R3x2, R2x3, R16x9, R9x16, R5x4, R4x5 }

public static class CropAspects
{
    public static readonly CropAspect[] Order =
        { CropAspect.Free, CropAspect.Original, CropAspect.Square, CropAspect.R4x3, CropAspect.R3x4, CropAspect.R3x2, CropAspect.R2x3, CropAspect.R16x9, CropAspect.R9x16, CropAspect.R5x4, CropAspect.R4x5 };

    public static string Name(CropAspect a) => a switch
    {
        CropAspect.Free => "Free", CropAspect.Original => "Original", CropAspect.Square => "Square",
        CropAspect.R4x3 => "4:3", CropAspect.R3x4 => "3:4", CropAspect.R3x2 => "3:2", CropAspect.R2x3 => "2:3",
        CropAspect.R16x9 => "16:9", CropAspect.R9x16 => "9:16", CropAspect.R5x4 => "5:4", CropAspect.R4x5 => "4:5", _ => a.ToString(),
    };

    /// <summary>Width ÷ height in pixels, or null for a free crop. "Original" is the turned picture's own shape.</summary>
    public static double? Ratio(CropAspect a, double turnedW, double turnedH) => a switch
    {
        CropAspect.Free => null,
        CropAspect.Original => turnedW / Math.Max(1e-9, turnedH),
        CropAspect.Square => 1,
        CropAspect.R4x3 => 4.0 / 3, CropAspect.R3x4 => 3.0 / 4, CropAspect.R3x2 => 3.0 / 2, CropAspect.R2x3 => 2.0 / 3,
        CropAspect.R16x9 => 16.0 / 9, CropAspect.R9x16 => 9.0 / 16, CropAspect.R5x4 => 5.0 / 4, CropAspect.R4x5 => 4.0 / 5,
        _ => null,
    };

    /// <summary>The same shape turned a quarter (4:3 ↔ 3:4).</summary>
    public static CropAspect Swapped(CropAspect a) => a switch
    {
        CropAspect.R4x3 => CropAspect.R3x4, CropAspect.R3x4 => CropAspect.R4x3, CropAspect.R3x2 => CropAspect.R2x3, CropAspect.R2x3 => CropAspect.R3x2,
        CropAspect.R16x9 => CropAspect.R9x16, CropAspect.R9x16 => CropAspect.R16x9, CropAspect.R5x4 => CropAspect.R4x5, CropAspect.R4x5 => CropAspect.R5x4,
        _ => a,
    };
}

/// <summary>Which part of the crop frame a finger holds.</summary>
[Flags]
public enum CropHandle { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8, TopLeft = Top | Left, TopRight = Top | Right, BottomLeft = Bottom | Left, BottomRight = Bottom | Right, Move = 16 }

/// <summary>
/// The crop frame's maths, in 0–1 units of the turned picture (tw × th pixels). A straightened picture is turned by a
/// small angle about its centre; the frame always stays inside the turned picture so no empty corners show.
/// </summary>
public static class CropMath
{
    /// <summary>The smallest crop, as a share of the picture's shorter side.</summary>
    public const double MinSize = 0.05;

    /// <summary>
    /// True when every corner of the crop lies on the straightened picture (the picture turned <paramref name="angle"/>°
    /// about its centre), with a hair of tolerance.
    /// </summary>
    public static bool Fits(CropRect c, double tw, double th, double angle)
    {
        if (c.X < -1e-6 || c.Y < -1e-6 || c.Right > 1 + 1e-6 || c.Bottom > 1 + 1e-6) return false;
        if (Math.Abs(angle) < 1e-6) return true;
        double a = -angle * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        double cx = tw / 2, cy = th / 2;
        foreach (var (u, v) in new[] { (c.X, c.Y), (c.Right, c.Y), (c.X, c.Bottom), (c.Right, c.Bottom) })
        {
            double x = u * tw - cx, y = v * th - cy;
            double ox = x * cos - y * sin + cx, oy = x * sin + y * cos + cy;
            if (ox < -1e-3 || oy < -1e-3 || ox > tw + 1e-3 || oy > th + 1e-3) return false;
        }
        return true;
    }

    /// <summary>
    /// Makes the crop fit the straightened picture: shrinks it about the picture's centre, keeping its shape, as little
    /// as needed (what happens to the frame while you drag the straighten slider).
    /// </summary>
    public static CropRect FitInside(CropRect c, double tw, double th, double angle)
    {
        c = ClampToUnit(c);
        if (Fits(c, tw, th, angle)) return c;
        static CropRect Scaled(CropRect r, double s) => new(0.5 + (r.X - 0.5) * s, 0.5 + (r.Y - 0.5) * s, r.W * s, r.H * s);
        double lo = 0, hi = 1;
        for (int i = 0; i < 40; i++)
        {
            double mid = (lo + hi) / 2;
            if (Fits(Scaled(c, mid), tw, th, angle)) lo = mid; else hi = mid;
        }
        return Scaled(c, lo);
    }

    /// <summary>The biggest crop of a shape (width ÷ height in pixels; null = the picture's own) centred on the picture that fits.</summary>
    public static CropRect Largest(double? ratio, double tw, double th, double angle)
    {
        double r = ratio ?? tw / th;
        // In unit terms: w·tw / (h·th) = r.
        double w = 1, h = tw / (r * th);
        if (h > 1) { w = 1 / h; h = 1; }
        return FitInside(new CropRect((1 - w) / 2, (1 - h) / 2, w, h), tw, th, angle);
    }

    /// <summary>Changes the crop to a new shape, about its centre, as big as it can be within the old one's longer side.</summary>
    public static CropRect WithAspect(CropRect c, double? ratio, double tw, double th, double angle)
    {
        if (ratio is not { } r) return c;
        double cx = c.X + c.W / 2, cy = c.Y + c.H / 2;
        // Keep the area roughly the same: take the old frame's size and reshape it.
        double pw = c.W * tw, ph = c.H * th;
        double area = pw * ph;
        double nw = Math.Sqrt(area * r), nh = nw / r;
        var n = new CropRect(cx - nw / tw / 2, cy - nh / th / 2, nw / tw, nh / th);
        // Too big for the picture: as big as fits.
        double s = Math.Min(1, Math.Min(1 / n.W, 1 / n.H));
        n = new CropRect(cx - n.W * s / 2, cy - n.H * s / 2, n.W * s, n.H * s);
        n = Shift(n);
        return FitInside(n, tw, th, angle);
    }

    /// <summary>
    /// Drags a handle by (dx, dy) in unit terms. Edges and corners resize (keeping the shape when there's a ratio, from the
    /// opposite corner or edge), the inside moves the frame. The frame stays at least <see cref="MinSize"/> and on the picture.
    /// </summary>
    public static CropRect Drag(CropRect start, CropHandle handle, double dx, double dy, double? ratio, double tw, double th, double angle)
    {
        double minW = MinSize * Math.Min(tw, th) / tw, minH = MinSize * Math.Min(tw, th) / th;
        if (handle == CropHandle.Move)
        {
            var moved = Shift(start with { X = start.X + dx, Y = start.Y + dy });
            if (Fits(moved, tw, th, angle)) return moved;
            // Slide along whichever direction still fits, as far as it does.
            double lo = 0, hi = 1;
            for (int i = 0; i < 30; i++)
            {
                double mid = (lo + hi) / 2;
                var m = Shift(start with { X = start.X + dx * mid, Y = start.Y + dy * mid });
                if (Fits(m, tw, th, angle)) lo = mid; else hi = mid;
            }
            return Shift(start with { X = start.X + dx * lo, Y = start.Y + dy * lo });
        }

        double l = start.X, t = start.Y, r = start.Right, b = start.Bottom;
        if (handle.HasFlag(CropHandle.Left)) l = Math.Min(l + dx, r - minW);
        if (handle.HasFlag(CropHandle.Right)) r = Math.Max(r + dx, l + minW);
        if (handle.HasFlag(CropHandle.Top)) t = Math.Min(t + dy, b - minH);
        if (handle.HasFlag(CropHandle.Bottom)) b = Math.Max(b + dy, t + minH);
        l = Math.Max(0, l); t = Math.Max(0, t); r = Math.Min(1, r); b = Math.Min(1, b);
        var c = new CropRect(l, t, r - l, b - t);

        if (ratio is { } q)
        {
            // The ratio in unit terms.
            double ru = q * th / tw;
            bool horiz = handle.HasFlag(CropHandle.Left) || handle.HasFlag(CropHandle.Right);
            bool vert = handle.HasFlag(CropHandle.Top) || handle.HasFlag(CropHandle.Bottom);
            double w = c.W, h = c.H;
            if (horiz && vert) { if (w / ru > h) h = w / ru; else w = h * ru; }
            else if (horiz) h = w / ru;
            else w = h * ru;
            // Anchor: the opposite corner / edge (an edge drag grows about the middle of the other axis).
            double ax = handle.HasFlag(CropHandle.Left) ? start.Right : handle.HasFlag(CropHandle.Right) ? start.X : start.X + start.W / 2;
            double ay = handle.HasFlag(CropHandle.Top) ? start.Bottom : handle.HasFlag(CropHandle.Bottom) ? start.Y : start.Y + start.H / 2;
            // Largest that fits on the picture from that anchor.
            double maxW = handle.HasFlag(CropHandle.Left) ? ax : handle.HasFlag(CropHandle.Right) ? 1 - ax : 2 * Math.Min(ax, 1 - ax);
            double maxH = handle.HasFlag(CropHandle.Top) ? ay : handle.HasFlag(CropHandle.Bottom) ? 1 - ay : 2 * Math.Min(ay, 1 - ay);
            double k = Math.Min(1, Math.Min(maxW / Math.Max(1e-9, w), maxH / Math.Max(1e-9, h)));
            w *= k; h *= k;
            if (w < minW) { w = minW; h = w / ru; }
            if (h < minH) { h = minH; w = h * ru; }
            double x = handle.HasFlag(CropHandle.Left) ? ax - w : handle.HasFlag(CropHandle.Right) ? ax : ax - w / 2;
            double y = handle.HasFlag(CropHandle.Top) ? ay - h : handle.HasFlag(CropHandle.Bottom) ? ay : ay - h / 2;
            c = Shift(new CropRect(x, y, w, h));
        }

        if (Fits(c, tw, th, angle)) return c;
        // Straightened: go back towards where the drag started until it fits.
        double lo2 = 0, hi2 = 1;
        for (int i = 0; i < 30; i++)
        {
            double mid = (lo2 + hi2) / 2;
            if (Fits(Lerp(start, c, mid), tw, th, angle)) lo2 = mid; else hi2 = mid;
        }
        return Fits(start, tw, th, angle) ? Lerp(start, c, lo2) : FitInside(c, tw, th, angle);
    }

    static CropRect Lerp(CropRect a, CropRect b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.W + (b.W - a.W) * t, a.H + (b.H - a.H) * t);

    /// <summary>Moves a frame back onto the picture (without resizing, unless it's bigger than the picture).</summary>
    public static CropRect Shift(CropRect c)
    {
        double w = Math.Min(1, c.W), h = Math.Min(1, c.H);
        return new CropRect(Math.Clamp(c.X, 0, 1 - w), Math.Clamp(c.Y, 0, 1 - h), w, h);
    }

    static CropRect ClampToUnit(CropRect c)
    {
        double x = Math.Clamp(c.X, 0, 1), y = Math.Clamp(c.Y, 0, 1);
        return new CropRect(x, y, Math.Clamp(c.W, 0.001, 1 - x), Math.Clamp(c.H, 0.001, 1 - y));
    }

    /// <summary>Which handle is under a point (unit terms), with a touch-sized reach in unit terms on each axis.</summary>
    public static CropHandle HitTest(CropRect c, double x, double y, double reachX, double reachY)
    {
        bool nearL = Math.Abs(x - c.X) <= reachX, nearR = Math.Abs(x - c.Right) <= reachX;
        bool nearT = Math.Abs(y - c.Y) <= reachY, nearB = Math.Abs(y - c.Bottom) <= reachY;
        bool inX = x >= c.X - reachX && x <= c.Right + reachX, inY = y >= c.Y - reachY && y <= c.Bottom + reachY;
        if (!inX || !inY) return CropHandle.None;
        var h = CropHandle.None;
        if (nearL && (!nearR || Math.Abs(x - c.X) <= Math.Abs(x - c.Right))) h |= CropHandle.Left;
        else if (nearR) h |= CropHandle.Right;
        if (nearT && (!nearB || Math.Abs(y - c.Y) <= Math.Abs(y - c.Bottom))) h |= CropHandle.Top;
        else if (nearB) h |= CropHandle.Bottom;
        if (h != CropHandle.None) return h;
        return x > c.X && x < c.Right && y > c.Y && y < c.Bottom ? CropHandle.Move : CropHandle.None;
    }
}
