namespace Arctolite.Core.Tints;

/// <summary>
/// A drop shadow drawn as stacked, inflated rounded rectangles instead of a WPF <c>DropShadowEffect</c> (no WPF here,
/// unit-tested). Why: an effect on a panel re-renders the panel's whole subtree into an off-screen surface every time
/// anything inside it changes. The intro and the setup sheet are large panels full of moving accent glows and looping
/// illustrations, so a shadow effect on them redrew (nearly) the whole screen through a blur on every frame, which
/// starved the accent clock and made every glow crawl. The stacked fills are plain vector drawing, drawn once and only
/// re-rasterised where something changes.
/// </summary>
public static class SoftShadowLogic
{
    /// <summary>WPF's Gaussian blurs use a standard deviation of a third of their radius.</summary>
    public static double Sigma(double blurRadius) => Math.Max(0.5, (double.IsFinite(blurRadius) ? blurRadius : 0) / 3);

    /// <summary>
    /// The shadow's opacity <paramref name="x"/> DIPs outside the (offset) shape's edge (negative: inside it): a straight
    /// edge of full opacity blurred by a Gaussian of radius <paramref name="blurRadius"/>, times <paramref name="opacity"/>.
    /// </summary>
    public static double At(double x, double blurRadius, double opacity)
    {
        double s = Sigma(blurRadius);
        return Math.Clamp(opacity, 0, 1) * 0.5 * (1 - AccentGlowLogic.Erf(x / (s * Math.Sqrt(2))));
    }

    /// <summary>
    /// The fills to draw, outermost first: fill k is the shape inflated by <c>Inflate</c> (negative: shrunk) at
    /// <c>Alpha</c>. Stacked, they rebuild <see cref="At"/> from 3σ outside the edge to 2.5σ inside it (flat beyond),
    /// in about two dozen fills whatever the blur (steps of σ/4, within 0.05 × opacity of the true profile).
    /// </summary>
    public static (double Inflate, double Alpha)[] Layers(double blurRadius, double opacity)
    {
        opacity = double.IsFinite(opacity) ? Math.Clamp(opacity, 0, 1) : 0;
        double s = Sigma(blurRadius);
        double step = Math.Max(0.5, s / 4);
        double outer = 3 * s, inner = -2.5 * s;
        int n = Math.Max(1, (int)Math.Ceiling((outer - inner) / step));
        var layers = new (double, double)[n];
        double before = 0; // the stacked opacity of the fills further out
        for (int k = 0; k < n; k++)
        {
            double d = outer - k * step;
            // The last fill brings the inside up to the full shadow; the others match the profile at their band's middle.
            double target = k == n - 1 ? opacity : At(d - step / 2, blurRadius, opacity);
            target = Math.Max(target, before);
            double a = before >= 1 ? 0 : 1 - (1 - target) / (1 - before);
            layers[k] = (d, Math.Clamp(a, 0, 1));
            before = target;
        }
        return layers;
    }

    /// <summary>What the stacked <see cref="Layers"/> add up to at <paramref name="x"/> DIPs outside the shape's edge.</summary>
    public static double Stacked(IReadOnlyList<(double Inflate, double Alpha)> layers, double x)
    {
        double clear = 1;
        foreach (var (d, a) in layers) if (x < d) clear *= 1 - a;
        return 1 - clear;
    }
}
