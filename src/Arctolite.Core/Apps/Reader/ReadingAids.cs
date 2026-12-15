namespace Arctolite.Core.Apps.Reader;

// NO UI here: compiled into the tests.

/// <summary>How a page turn looks. The numbers are saved.</summary>
public enum PageTurn { Slide = 0, Curl = 1, None = 2 }

/// <summary>
/// The geometry of the page curl (a flat approximation, no shaders): the page folds along a vertical line that moves
/// across it; the part past the fold lies mirrored over the page as its back, and the next page shows behind.
/// </summary>
public static class PageCurlMath
{
    /// <summary>Ease in and out (the page starts and ends gently).</summary>
    public static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
    }

    /// <summary>
    /// For a forward turn (folding from the right edge) at time <paramref name="t"/> (0–1) on a page
    /// <paramref name="width"/> wide: the fold line, how much of the front of the page is still flat (0..Front), the
    /// back of the turned part (Front..Fold), and how dark the shadow on the next page is.
    /// </summary>
    public static (double Fold, double Front, double Shadow) At(double t, double width)
    {
        double e = Ease(t);
        double fold = width * (1 - e);
        double front = Math.Max(0, 2 * fold - width);
        double shadow = Math.Sin(Math.PI * Math.Clamp(t, 0, 1)) * 0.45;
        return (fold, front, shadow);
    }
}

/// <summary>Auto-scroll: a steady scroll whose speed a swipe up or down changes.</summary>
public static class AutoScrollMath
{
    public const double Min = 8, Max = 400, Default = 40;

    public static double Clamp(double pxPerSecond) => double.IsFinite(pxPerSecond) ? Math.Clamp(pxPerSecond, Min, Max) : Default;

    /// <summary>
    /// The new speed after a vertical swipe of <paramref name="dy"/> pixels (up is negative: faster). Every 100 px
    /// changes the speed by about a third, so small swipes fine-tune and long ones change it a lot.
    /// </summary>
    public static double AfterSwipe(double speed, double dy) => Clamp(speed * Math.Pow(1.35, -dy / 100.0));

    /// <summary>The slider (0–1) for a speed, on a log scale so slow speeds get room.</summary>
    public static double ToSlider(double speed) => Math.Log(Clamp(speed) / Min) / Math.Log(Max / Min);

    public static double FromSlider(double v) => Clamp(Min * Math.Pow(Max / Min, Math.Clamp(v, 0, 1)));

    /// <summary>Roughly how many words a minute a speed is, for the label (about 12 words a line, lines of 30 px).</summary>
    public static int WordsPerMinute(double speed, double lineHeightPx = 30) => (int)Math.Round(Clamp(speed) * 60 / Math.Max(10, lineHeightPx) * 12 / 10.0) * 10;
}

/// <summary>The reading screen's own brightness (a dark layer over the page) and warmth (an amber layer).</summary>
public static class ScreenTint
{
    /// <summary>The black layer's opacity for a brightness of 0.2–1 (1 = untouched).</summary>
    public static double DimOpacity(double brightness) => Math.Round(1 - Math.Clamp(double.IsFinite(brightness) ? brightness : 1, 0.2, 1), 3);

    /// <summary>The amber layer (colour and opacity) for a warmth of 0–1; deeper orange as it gets warmer.</summary>
    public static (byte R, byte G, byte B, double Opacity) Warm(double warmth)
    {
        double w = Math.Clamp(double.IsFinite(warmth) ? warmth : 0, 0, 1);
        byte g = (byte)Math.Round(160 - 60 * w); // 160 → 100: amber to deep orange
        return (255, g, 0, Math.Round(w * 0.32, 3));
    }
}
