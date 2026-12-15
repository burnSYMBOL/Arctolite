using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Arctolite.UI.Apps;

/// <summary>
/// The shared accent glow (<see cref="AccentGlow"/>, the AI island's glow) around any one child that can't draw it
/// itself (a text box, a drawn record button): the frame draws the halo in its own <c>OnRender</c>, which WPF paints
/// before the child, so the glow sits just outside and behind it. It follows Settings › Appearance › Accent glow (on/off,
/// colours, strength, speed) exactly like accent buttons and sliders, and never touches a shared Theme brush.
/// <para>
/// <see cref="IdleOpacity"/> below 1 makes it subtle until keyboard focus is inside the child (a text field's
/// "idle/focused" look). <see cref="Circle"/> rounds it to the child's shorter side.
/// </para>
/// </summary>
internal sealed class GlowFrame : Decorator
{
    readonly GlowHalo _halo;
    readonly double _radius;

    /// <summary>The glow's opacity while keyboard focus isn't inside (1: always full).</summary>
    public double IdleOpacity { get; init; } = 1;
    /// <summary>A round glow (the child's shorter side is the diameter).</summary>
    public bool Circle { get; init; }

    public GlowFrame(UIElement child, double radius, Func<bool>? active = null)
    {
        Child = child;
        _radius = radius;
        _halo = AccentGlow.Create(this, active ?? (() => true));
        IsKeyboardFocusWithinChanged += (_, _) => InvalidateVisual();
        if (child is FrameworkElement fe)
        {
            fe.IsVisibleChanged += (_, _) => InvalidateVisual();
            fe.SizeChanged += (_, _) => InvalidateVisual();
        }
    }

    /// <summary>Redraws (call when what <c>active</c> depends on changes).</summary>
    public void Refresh()
    {
        InvalidateVisual();
        AccentFx.Refresh();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (Child is not FrameworkElement c || c.Visibility != Visibility.Visible) return;
        var size = c.RenderSize;
        if (size.Width < 2 || size.Height < 2) return;
        Point at;
        try { at = c.TranslatePoint(new Point(0, 0), this); } catch { at = new Point(c.Margin.Left, c.Margin.Top); }
        var rect = new Rect(at, size);
        double r = Circle ? Math.Min(size.Width, size.Height) / 2 : _radius;
        if (Circle)
        {
            double d = Math.Min(size.Width, size.Height);
            rect = new Rect(at.X + (size.Width - d) / 2, at.Y + (size.Height - d) / 2, d, d);
        }
        bool dim = IdleOpacity < 1 && !IsKeyboardFocusWithin;
        if (dim) dc.PushOpacity(Math.Clamp(IdleOpacity, 0, 1));
        _halo.Render(dc, rect, r);
        if (dim) dc.Pop();
    }
}
