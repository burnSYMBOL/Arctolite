namespace Arctolite.Core.Layout;

/// <summary>Which way a press has started to move (decided once it has moved past <see cref="ElasticScroll.Threshold"/>).</summary>
public enum PanAxis { Undecided, Vertical, Horizontal }

/// <summary>
/// The maths behind Home's widget columns' iOS-style scrolling (3.19.1): when a press becomes a scroll (only after a small
/// vertical movement, so taps, touch-and-hold and edit-mode drags keep working), the rubber band past the ends, and where
/// a fling stops. Pure and unit-tested; the WPF side (UI/ElasticColumn.cs) only feeds it numbers.
/// </summary>
public static class ElasticScroll
{
    /// <summary>Movement (DIPs) before a press is treated as a scroll or a horizontal swipe.</summary>
    public const double Threshold = 8;
    /// <summary>iOS' rubber-band constant: the further past the end, the harder it pulls.</summary>
    public const double RubberCoefficient = 0.55;
    /// <summary>Momentum time constant (s): a fling travels about velocity × this.</summary>
    public const double FlingTau = 0.325;
    /// <summary>Wheel: DIPs per notch (120 units), like ScrollViewer's three lines.</summary>
    public const double WheelNotch = 48;

    /// <summary>Scroll vertically, let a horizontal swipe through, or wait (both movements still under the threshold).</summary>
    public static PanAxis Decide(double dx, double dy, double threshold = Threshold)
    {
        if (!double.IsFinite(dx) || !double.IsFinite(dy)) return PanAxis.Undecided;
        double ax = Math.Abs(dx), ay = Math.Abs(dy);
        if (ax < threshold && ay < threshold) return PanAxis.Undecided;
        return ay >= ax ? PanAxis.Vertical : PanAxis.Horizontal;
    }

    /// <summary>How far the content can scroll.</summary>
    public static double MaxOffset(double content, double viewport) =>
        double.IsFinite(content) && double.IsFinite(viewport) ? Math.Max(0, content - viewport) : 0;

    /// <summary>
    /// The visible overscroll for a finger that has gone <paramref name="over"/> past the end in a viewport
    /// <paramref name="dimension"/> tall: (1 − 1 / (over·c / d + 1))·d. Grows ever more slowly and never reaches d.
    /// </summary>
    public static double Rubber(double over, double dimension)
    {
        if (!double.IsFinite(over) || over == 0) return 0;
        double d = Math.Max(1, double.IsFinite(dimension) ? dimension : 1);
        double a = Math.Abs(over);
        double r = (1 - 1 / (a * RubberCoefficient / d + 1)) * d;
        return over < 0 ? -r : r;
    }

    /// <summary>
    /// Where to draw the content for a raw (finger or wheel) offset: as is inside [0, max]; past an end rubber-banded, or
    /// simply clamped when <paramref name="elastic"/> is off (Reduce motion, animations off).
    /// </summary>
    public static double Display(double raw, double max, double viewport, bool elastic)
    {
        if (!double.IsFinite(raw)) return 0;
        max = Math.Max(0, max);
        if (raw >= 0 && raw <= max) return raw;
        if (!elastic) return Math.Clamp(raw, 0, max);
        return raw < 0 ? Rubber(raw, viewport) : max + Rubber(raw - max, viewport);
    }

    /// <summary>
    /// Where a fling that leaves at <paramref name="offset"/> with <paramref name="velocity"/> (DIPs/s, positive = towards
    /// the end) comes to rest, clamped to the content; <c>HitsEnd</c> when it would have gone past an end (the UI then
    /// lands with a spring, the bounce). An offset already past an end just springs back.
    /// </summary>
    public static (double Target, bool HitsEnd) Fling(double offset, double velocity, double max)
    {
        max = Math.Max(0, max);
        if (!double.IsFinite(offset)) return (0, false);
        if (offset < 0) return (0, true);
        if (offset > max) return (max, true);
        if (!double.IsFinite(velocity)) velocity = 0;
        double end = offset + velocity * FlingTau;
        if (end < 0) return (0, Math.Abs(velocity) > 0);
        if (end > max) return (max, Math.Abs(velocity) > 0);
        return (end, false);
    }

    /// <summary>The DIPs a wheel delta scrolls (positive = towards the end, so wheel down scrolls down).</summary>
    public static double WheelDelta(int delta) => -delta / 120.0 * WheelNotch;

    /// <summary>Whether the content is cut off at the top or bottom (the edges fade only then).</summary>
    public static (bool Top, bool Bottom) Clipped(double offset, double max) => (offset > 0.5, offset < max - 0.5);
}

/// <summary>A rectangle in the widget layer's coordinates (DIPs, y down): something the widget columns must not cover.</summary>
public readonly record struct LayoutBox(double Left, double Top, double Right, double Bottom)
{
    /// <summary>Finite and not empty.</summary>
    public bool IsUsable => double.IsFinite(Left) && double.IsFinite(Top) && double.IsFinite(Right) && double.IsFinite(Bottom)
        && Right - Left > 0.5 && Bottom - Top > 0.5;
}

/// <summary>
/// Where the Home widget columns stop at the bottom. 3.19.1 stopped every column above the dock's full-width row, so a
/// column beside a small, centred dock lost all that height (and scrolled) for nothing. 3.20.1: the widget layer only
/// keeps clear of the window bar (it takes a whole edge); each column then stops above the dock's or bottom search
/// bar's real rectangle only when the two overlap sideways, and otherwise runs down to the screen's bottom margin.
/// </summary>
public static class WidgetColumnSpace
{
    /// <summary>Space left at the bottom when nothing is docked there (as before).</summary>
    public const double MinBottom = 8;
    /// <summary>Clear space kept between a column and an obstacle (above it, and sideways for the overlap test).</summary>
    public const double Gap = 12;
    /// <summary>Changes smaller than this aren't applied (no 1 px jitter while things settle).</summary>
    public const double Tolerance = 0.5;

    /// <summary>The widget layer's bottom margin: the window bar when it's along the bottom, else <see cref="MinBottom"/>.</summary>
    public static double Base(double windowBarAtBottom) =>
        double.IsFinite(windowBarAtBottom) && windowBarAtBottom > 0 ? windowBarAtBottom : MinBottom;

    /// <summary>
    /// How far up from the bottom of an area <paramref name="areaHeight"/> tall a column spanning
    /// [<paramref name="columnLeft"/>, <paramref name="columnRight"/>] must stop: <paramref name="gap"/> above the highest
    /// obstacle that overlaps it sideways (within <paramref name="gap"/>), or 0 when none does. Obstacles that are empty,
    /// not finite or wholly below the area are ignored; the result never exceeds the area's height.
    /// </summary>
    public static double BottomInset(double columnLeft, double columnRight, double areaHeight, IEnumerable<LayoutBox>? obstacles, double gap = Gap)
    {
        if (obstacles is null || !double.IsFinite(columnLeft) || !double.IsFinite(columnRight) || columnRight - columnLeft <= 0) return 0;
        if (!double.IsFinite(areaHeight) || areaHeight <= 0) return 0;
        double g = double.IsFinite(gap) && gap > 0 ? gap : 0;
        double inset = 0;
        foreach (var o in obstacles)
        {
            if (!o.IsUsable || o.Top >= areaHeight) continue;
            if (o.Left - g >= columnRight || o.Right + g <= columnLeft) continue; // beside the column: no effect
            inset = Math.Max(inset, areaHeight - o.Top + g);
        }
        return Math.Clamp(inset, 0, areaHeight);
    }

    /// <summary>Whether a new inset differs enough from the current one to move the column.</summary>
    public static bool Changed(double current, double next) =>
        !double.IsFinite(current) || !double.IsFinite(next) ? double.IsFinite(current) != double.IsFinite(next) : Math.Abs(current - next) > Tolerance;
}
