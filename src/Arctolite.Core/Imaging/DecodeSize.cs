namespace Arctolite.Core.Imaging;

/// <summary>How a picture fills its box (WPF's Stretch: Uniform, UniformToFill, Fill).</summary>
public enum FitMode { Uniform, Fill, Stretch }

/// <summary>
/// 3.18: what size to decode a picture at so it looks exactly the same on screen but doesn't keep the original's
/// pixels in memory (a 6000×4000 photo is 96 MB decoded; shown in a 300×200 box at 150 % it needs 450×300). Decoding
/// never goes above the source (no upscaling) and keeps a small headroom so press/zoom animations and sub-pixel layout
/// stay sharp. Only ONE of width/height is returned so the aspect ratio is always kept by the decoder.
/// </summary>
public static class DecodeSize
{
    /// <summary>Extra room above the exact need (tiles grow ~8 % when pressed; layout rounding). Identical look.</summary>
    public const double Headroom = 1.15;

    /// <summary>Device pixels for a length in WPF units at a DPI scale (1.0 = 96 DPI), with headroom, at least 1.</summary>
    public static int Pixels(double dips, double dpiScale, double headroom = Headroom)
    {
        if (double.IsNaN(dips) || double.IsInfinity(dips) || dips <= 0) return 0;
        if (double.IsNaN(dpiScale) || dpiScale <= 0) dpiScale = 1;
        return Math.Max(1, (int)Math.Ceiling(dips * dpiScale * headroom - 1e-9));
    }

    /// <summary>
    /// The decode size for a source of <paramref name="srcW"/>×<paramref name="srcH"/> pixels shown in a
    /// <paramref name="boxW"/>×<paramref name="boxH"/> box (WPF units). Returns (width, 0) or (0, height) — set only
    /// that one on the decoder — or (0, 0) to decode at full size (the box needs as many pixels as the source has, or
    /// a size is unknown).
    /// </summary>
    public static (int Width, int Height) For(int srcW, int srcH, double boxW, double boxH, double dpiScale, FitMode fit = FitMode.Uniform, double headroom = Headroom)
    {
        if (srcW <= 0 || srcH <= 0) return (0, 0);
        bool hasW = boxW > 0 && !double.IsInfinity(boxW) && !double.IsNaN(boxW);
        bool hasH = boxH > 0 && !double.IsInfinity(boxH) && !double.IsNaN(boxH);
        if (!hasW && !hasH) return (0, 0);
        double aspect = (double)srcW / srcH;
        // The width the picture takes on screen (WPF units).
        double shownW = fit switch
        {
            FitMode.Fill when hasW && hasH => Math.Max(boxW, boxH * aspect),
            FitMode.Stretch when hasW && hasH => -1, // both axes independently
            _ when hasW && hasH => Math.Min(boxW, boxH * aspect),
            _ when hasW => boxW,
            _ => boxH * aspect,
        };
        if (shownW < 0)
        {
            // Stretch: each axis on its own. Decode by the axis that needs the larger share of its source.
            int w = Pixels(boxW, dpiScale, headroom), h = Pixels(boxH, dpiScale, headroom);
            if (w >= srcW || h >= srcH) return (0, 0);
            return (double)w / srcW >= (double)h / srcH ? (w, 0) : (0, h);
        }
        int px = Pixels(shownW, dpiScale, headroom);
        if (px <= 0 || px >= srcW) return (0, 0);
        // Decode by the longer side so rounding never loses a pixel on the short one.
        if (srcH > srcW)
        {
            int ph = (int)Math.Ceiling(px / aspect - 1e-9);
            return ph >= srcH ? (0, 0) : (0, Math.Max(1, ph));
        }
        return (px, 0);
    }

    /// <summary>
    /// For pictures turned a quarter by their EXIF orientation (5–8): the decoder works on the stored pixels, so the
    /// box's width applies to the stored height. Swap the box before calling <see cref="For"/>.
    /// </summary>
    public static bool SwapsAxes(int exifOrientation) => exifOrientation is >= 5 and <= 8;

    /// <summary>
    /// The decode width for a square-ish thing (icon, avatar, album art) shown <paramref name="dips"/> wide, when the
    /// source size isn't known: never larger than <paramref name="max"/> (the source size, when known).
    /// </summary>
    public static int Square(double dips, double dpiScale, int max = int.MaxValue)
    {
        int px = Pixels(dips, dpiScale);
        return px <= 0 ? 0 : Math.Min(px, max);
    }

    /// <summary>A monitor's wallpaper decode: the screen's device pixels (Fill), never more than the source.</summary>
    public static (int Width, int Height) Wallpaper(int srcW, int srcH, int screenPxW, int screenPxH) =>
        For(srcW, srcH, screenPxW, screenPxH, 1.0, FitMode.Fill, headroom: 1.0);

    /// <summary>Snaps a pixel size up to a few buckets so one cached bitmap serves nearby sizes (icons).</summary>
    public static int Bucket(int px)
    {
        ReadOnlySpan<int> buckets = [16, 24, 32, 48, 64, 80, 96, 128, 160, 192, 256];
        if (px <= 0) return 256;
        foreach (var b in buckets) if (px <= b) return b;
        return 256;
    }

    /// <summary>Bytes a decoded 32-bit picture takes in memory.</summary>
    public static long Bytes(int w, int h) => (long)Math.Max(0, w) * Math.Max(0, h) * 4;
}
