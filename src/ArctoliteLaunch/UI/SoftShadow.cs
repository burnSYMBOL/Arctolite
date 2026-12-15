using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Arctolite.Core.Tints;

namespace Arctolite.UI;

/// <summary>
/// A drop shadow drawn behind a panel as its own sibling element, with plain vector fills
/// (<see cref="SoftShadowLogic.Layers"/>) instead of a <see cref="DropShadowEffect"/> on the panel.
/// <para>
/// Why: an effect on a panel makes WPF re-render the panel's whole subtree through the effect whenever anything inside
/// changes. Sheets are big (the intro fills the window) and full of moving accent glows and looping drawings, so the
/// shadow effect redrew most of the screen through a blur on every frame, starving the UI thread: every accent glow
/// crawled during the intro and setup, and was fine afterwards on Home. This element never changes while the panel's
/// content moves, so nothing is redrawn for it.
/// </para>
/// It follows the panel's size, opacity and render transform; it is never hit-testable. Its brush is its own.
/// </summary>
internal sealed class SoftShadow : FrameworkElement
{
    readonly FrameworkElement _target;
    readonly (double Inflate, double Alpha)[] _layers;
    readonly Vector _offset;
    readonly double _radius;
    readonly SolidColorBrush _brush;

    SoftShadow(FrameworkElement target, DropShadowEffect fx, double radius)
    {
        _target = target;
        _radius = radius;
        _layers = SoftShadowLogic.Layers(fx.BlurRadius, fx.Opacity);
        double rad = fx.Direction * Math.PI / 180;
        _offset = new Vector(Math.Cos(rad) * fx.ShadowDepth, -Math.Sin(rad) * fx.ShadowDepth); // WPF: 270° is straight down
        _brush = new SolidColorBrush(fx.Color);
        IsHitTestVisible = false;
        Focusable = false;
        HorizontalAlignment = target.HorizontalAlignment;
        VerticalAlignment = target.VerticalAlignment;
        Margin = target.Margin;
        RenderTransformOrigin = target.RenderTransformOrigin;
        RenderTransform = target.RenderTransform;
        SetBinding(WidthProperty, new Binding(nameof(ActualWidth)) { Source = target });
        SetBinding(HeightProperty, new Binding(nameof(ActualHeight)) { Source = target });
        SetBinding(OpacityProperty, new Binding(nameof(Opacity)) { Source = target });
        SetBinding(VisibilityProperty, new Binding(nameof(Visibility)) { Source = target });
    }

    /// <summary>
    /// Takes <paramref name="panel"/>'s <see cref="DropShadowEffect"/> off it and returns a shadow to put right behind
    /// it in the same Grid cell (null when it had none: nothing to do). Set the panel's alignment, margin and render
    /// transform first.
    /// </summary>
    public static SoftShadow? TakeFrom(FrameworkElement panel, double radius)
    {
        if (panel.Effect is not DropShadowEffect fx) return null;
        panel.Effect = null;
        return new SoftShadow(panel, fx, radius);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = RenderSize;
        if (size.Width < 1 || size.Height < 1) return;
        var shape = new Rect(size);
        shape.Offset(_offset);
        double r = Math.Clamp(_radius, 0, Math.Min(size.Width, size.Height) / 2);
        foreach (var (d, a) in _layers)
        {
            if (a < 0.002) continue;
            var rect = shape;
            if (d < 0 && (rect.Width + 2 * d <= 0 || rect.Height + 2 * d <= 0)) continue;
            rect.Inflate(d, d);
            double rr = Math.Max(0, r + d);
            dc.PushOpacity(a);
            dc.DrawRoundedRectangle(_brush, null, rect, rr, rr);
            dc.Pop();
        }
    }
}
