using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Arctolite.Core.Tints;

namespace Arctolite.UI;

/// <summary>
/// The AI island's glow, shared by the island (<see cref="AIIsland"/>) and every accent glow (<see cref="AccentGlow"/>),
/// so the two can't drift apart. One recipe (numbers in <see cref="AccentGlowLogic"/>): a full-colour gradient
/// (<see cref="NewBrush"/>/<see cref="Fill(LinearGradientBrush, IReadOnlyList{Rgb})"/>) drawn as a crisp
/// <see cref="AccentGlowLogic.EdgeWidth"/> band right outside the shape, plus a soft band outside that, blurred by a
/// Gaussian of radius <see cref="AccentGlowLogic.BlurRadius"/>.
/// <para>
/// The island hosts the recipe as two elements with a real <see cref="BlurEffect"/> (<see cref="Layers"/>). Controls
/// draw it in their own <c>OnRender</c> behind their background (<see cref="Draw"/>), where an effect can't go: the
/// blurred band is rebuilt there as stacked rings whose opacities are the blur's exact profile
/// (<see cref="AccentGlowLogic.SoftRings"/>), so the control itself stays sharp and nothing is added to the tree.
/// </para>
/// Brushes are always the caller's own (never a shared Theme brush) and never frozen; 3.17: only their own private
/// transform and opacity may be WPF-animated (<see cref="AccentGlow"/>), never a shared brush.
/// </summary>
internal static class GlowRenderer
{
    /// <summary>A new glow gradient (left to right, turned by <paramref name="turn"/> around its centre).</summary>
    public static LinearGradientBrush NewBrush(RotateTransform turn) =>
        new() { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5), RelativeTransform = turn };

    /// <summary>Puts colours into a glow brush, with the first again at the end so the turning gradient has no seam.</summary>
    public static void Fill(LinearGradientBrush brush, IReadOnlyList<Rgb> palette)
    {
        if (brush.IsFrozen) return;
        var stops = AccentGlowLogic.Stops(palette);
        var gs = brush.GradientStops;
        if (gs.IsFrozen) return;
        if (gs.Count != stops.Count)
        {
            gs.Clear();
            foreach (var (c, x) in stops) gs.Add(new GradientStop(Color.FromRgb(c.R, c.G, c.B), x));
            return;
        }
        for (int i = 0; i < stops.Count; i++)
        {
            var (c, x) = stops[i];
            var col = Color.FromRgb(c.R, c.G, c.B);
            if (gs[i].Color != col) gs[i].Color = col;
            if (gs[i].Offset != x) gs[i].Offset = x;
        }
    }

    /// <summary>The island's two layers for a shape of corner <paramref name="radius"/>. Put them, then the shape
    /// (inset by <see cref="AccentGlowLogic.EdgeWidth"/>), in one Grid; the soft layer reaches outside it.</summary>
    public static (Border Soft, Border Edge) Layers(LinearGradientBrush brush, double radius)
    {
        double band = AccentGlowLogic.SoftTo - AccentGlowLogic.SoftFrom;
        var soft = new Border
        {
            CornerRadius = new CornerRadius(radius + 4), BorderBrush = brush, BorderThickness = new Thickness(band), Margin = new Thickness(-band),
            Effect = new BlurEffect { Radius = AccentGlowLogic.BlurRadius, KernelType = KernelType.Gaussian }, IsHitTestVisible = false,
        };
        var edge = new Border
        {
            CornerRadius = new CornerRadius(radius + 1), BorderBrush = brush, BorderThickness = new Thickness(AccentGlowLogic.EdgeWidth), IsHitTestVisible = false,
        };
        return (soft, edge);
    }

    /// <summary>
    /// Draws the glow around <paramref name="shape"/> (corner <paramref name="radius"/>): the soft band from
    /// <paramref name="rings"/> in <paramref name="soft"/>, then the crisp band in <paramref name="edge"/> at
    /// <paramref name="edgeOpacity"/>: exactly the island's two bands, nothing else. Call before the control draws its
    /// own background.
    /// </summary>
    public static void Draw(DrawingContext dc, Rect shape, double radius, Brush soft, Brush edge,
        IReadOnlyList<(double Outer, double Alpha)> rings, double edgeOpacity)
    {
        if (shape.Width <= 0 || shape.Height <= 0) return;
        radius = Math.Clamp(double.IsFinite(radius) ? radius : 0, 0, Math.Min(shape.Width, shape.Height) / 2);
        foreach (var (outer, alpha) in rings)
        {
            if (alpha < 0.002) continue;
            // One stroke covering 0 – outer outside the shape: no seams between rings, only its outer edge is soft.
            Ring(dc, soft, shape, radius, 0, outer, alpha);
        }
        if (edgeOpacity > 0) Ring(dc, edge, shape, radius, 0, AccentGlowLogic.EdgeWidth, edgeOpacity);
    }

    static void Ring(DrawingContext dc, Brush brush, Rect shape, double radius, double from, double to, double opacity)
    {
        double w = to - from, d = from + w / 2;
        var r = shape;
        r.Inflate(d, d);
        dc.PushOpacity(opacity);
        dc.DrawRoundedRectangle(null, new Pen(brush, w), r, radius + d, radius + d);
        dc.Pop();
    }

    /// <summary>
    /// The recipe for text (the Home clock): a copy blurred like the soft band and a lightly blurred copy for the
    /// crisp band. Text has no outline to put bands round, so the glyphs themselves glow.
    /// </summary>
    public static (Effect Soft, Effect Edge) TextEffects() =>
        (new BlurEffect { Radius = AccentGlowLogic.BlurRadius, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance },
         new BlurEffect { Radius = AccentGlowLogic.EdgeWidth * 2, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance });
}
