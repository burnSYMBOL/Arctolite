namespace Arctolite.Core.Apps.Photos;

/// <summary>
/// How Arctolite Photos' viewer sizes a picture before any pinch zoom. Saved in the settings as a number, so the
/// numbers never change (new modes go at the end).
/// </summary>
public enum PhotoViewMode
{
    /// <summary>The whole picture, as big as fits (the default).</summary>
    Fit = 0,
    /// <summary>Covers the whole screen; the edges that don't fit are cropped (drag to see them).</summary>
    Fill = 1,
    /// <summary>As wide as the screen (a tall picture scrolls up and down).</summary>
    FitWidth = 2,
    /// <summary>As tall as the screen (a wide picture scrolls sideways).</summary>
    FitHeight = 3,
    /// <summary>Actual size: one picture pixel on one screen pixel (100%).</summary>
    Actual = 4,
}

/// <summary>The viewer's sizing rules (no WPF here: unit-tested).</summary>
public static class PhotoFit
{
    /// <summary>The order the view-size button cycles through.</summary>
    public static readonly IReadOnlyList<PhotoViewMode> Order = new[] { PhotoViewMode.Fit, PhotoViewMode.Fill, PhotoViewMode.FitWidth, PhotoViewMode.FitHeight, PhotoViewMode.Actual };

    public static PhotoViewMode Normalize(PhotoViewMode m) => Enum.IsDefined(m) ? m : PhotoViewMode.Fit;

    /// <summary>The name in menus.</summary>
    public static string Name(PhotoViewMode m) => Normalize(m) switch
    {
        PhotoViewMode.Fill => "Fill screen",
        PhotoViewMode.FitWidth => "Fit width",
        PhotoViewMode.FitHeight => "Fit height",
        PhotoViewMode.Actual => "Actual size (100%)",
        _ => "Fit (whole photo)",
    };

    /// <summary>The short label on the viewer's button.</summary>
    public static string ShortName(PhotoViewMode m) => Normalize(m) switch
    {
        PhotoViewMode.Fill => "Fill",
        PhotoViewMode.FitWidth => "Width",
        PhotoViewMode.FitHeight => "Height",
        PhotoViewMode.Actual => "100%",
        _ => "Fit",
    };

    /// <summary>The next mode in <see cref="Order"/> (<paramref name="step"/> −1: the previous one), wrapping round.</summary>
    public static PhotoViewMode Next(PhotoViewMode m, int step = 1)
    {
        int i = Order.ToList().IndexOf(Normalize(m));
        int n = Order.Count;
        return Order[(((i + step) % n) + n) % n];
    }

    /// <summary>
    /// The picture's size on screen (in device-independent units per picture pixel) for a mode, before zooming.
    /// <paramref name="dpiScale"/> is screen pixels per unit (1.5 at 150%), so Actual size is one pixel per pixel.
    /// Fit doesn't blow a tiny picture (under half the screen both ways) up more than 2×.
    /// </summary>
    public static double BaseScale(PhotoViewMode mode, double imageW, double imageH, double viewW, double viewH, double dpiScale = 1)
    {
        if (imageW <= 0 || imageH <= 0 || viewW <= 0 || viewH <= 0) return 1;
        double sx = viewW / imageW, sy = viewH / imageH;
        switch (Normalize(mode))
        {
            case PhotoViewMode.Fill: return Math.Max(sx, sy);
            case PhotoViewMode.FitWidth: return sx;
            case PhotoViewMode.FitHeight: return sy;
            case PhotoViewMode.Actual: return 1 / (dpiScale > 0 ? dpiScale : 1);
            default:
                double k = Math.Min(sx, sy);
                if (imageW < viewW * 0.5 && imageH < viewH * 0.5) k = Math.Min(k, 2);
                return k;
        }
    }

    /// <summary>
    /// How far a pinch may zoom out, relative to the mode's size: down to the whole picture (Fit), never below the
    /// mode's own size when that already shows all of it.
    /// </summary>
    public static double MinZoom(PhotoViewMode mode, double imageW, double imageH, double viewW, double viewH, double dpiScale = 1)
    {
        double b = BaseScale(mode, imageW, imageH, viewW, viewH, dpiScale);
        double fit = BaseScale(PhotoViewMode.Fit, imageW, imageH, viewW, viewH, dpiScale);
        return b <= 0 ? 1 : Math.Min(1, fit / b);
    }

    // ───────── zoom and pan ─────────

    /// <summary>The furthest the viewer zooms in, relative to the mode's size.</summary>
    public const double MaxZoom = 10;

    /// <summary>
    /// The zoom for one mouse-wheel event: a whole notch (120) is 1.2×, a touchpad pinch's small steps zoom smoothly
    /// in proportion. Huge deltas (a fast spin) are capped at four notches.
    /// </summary>
    public static double WheelZoomFactor(int delta) => Math.Pow(1.2, Math.Clamp(delta, -480, 480) / 120.0);

    /// <summary>A wheel event that isn't whole notches: a precision touchpad's two-finger scroll.</summary>
    public static bool IsSmoothWheel(int delta) => delta != 0 && delta % 120 != 0;

    /// <summary>
    /// How far a double tap zooms in (relative to the mode's size): 2.5×, or enough to fill the screen when that is
    /// further (a panorama fills the height), up to 6×.
    /// </summary>
    public static double DoubleTapZoom(PhotoViewMode mode, double imageW, double imageH, double viewW, double viewH, double dpiScale = 1)
    {
        double b = BaseScale(mode, imageW, imageH, viewW, viewH, dpiScale);
        double fill = BaseScale(PhotoViewMode.Fill, imageW, imageH, viewW, viewH, dpiScale);
        double r = b > 0 ? fill / b : 1;
        return Math.Clamp(r > 2.5 && r <= 6 ? r : 2.5, 1, MaxZoom);
    }

    /// <summary>The zoom indicator's text: "2.5×" (invariant, one decimal; whole numbers without it).</summary>
    public static string ZoomLabel(double zoom)
    {
        if (!double.IsFinite(zoom) || zoom <= 0) zoom = 1;
        return zoom.ToString(zoom >= 9.95 ? "0" : "0.#", System.Globalization.CultureInfo.InvariantCulture) + "×";
    }

    /// <summary>
    /// Inertia after a drag: the speed left after <paramref name="dtMs"/> milliseconds, halving every
    /// <paramref name="halfLifeMs"/>; zero once it's slower than <paramref name="stopBelow"/> (units per millisecond).
    /// </summary>
    public static double Glide(double speed, double dtMs, double halfLifeMs = 120, double stopBelow = 0.02)
    {
        if (!double.IsFinite(speed) || dtMs <= 0) return double.IsFinite(speed) ? speed : 0;
        double v = speed * Math.Pow(0.5, dtMs / Math.Max(1, halfLifeMs));
        return Math.Abs(v) < stopBelow ? 0 : v;
    }
}
