namespace Arctolite.Core.Apps.Edges;

/// <summary>
/// Decides whether a mouse move over a touch-only handle is a real mouse that should be let through to the app
/// underneath (pure, so it can be tested).
/// <para>
/// Not every "mouse move" is the mouse. With the cursor resting over a handle (on a touchscreen the hidden cursor sits
/// where the last touch lifted, often on the handle after a tap, hold or slide), Windows sends made-up moves when
/// windows change z-order under it (the topmost guard re-raising the handles every second over the home screen), and
/// WPF raises MouseMove whenever content in this process changes layout (the home screen's clock, widgets and
/// animations). Both arrive without a stylus device and without the touch signature, at the same cursor position.
/// Treating them as the mouse made the handle click-through, so the next touches fell through to the home screen
/// (and every retry kept it click-through). Only a move that really changes the cursor position, shortly after
/// another one, and not right after a touch or pen contact counts.
/// </para>
/// </summary>
public sealed class TouchOnlyMouse
{
    /// <summary>Two moves further apart than this don't make a movement (the first may be stale).</summary>
    public const double PairMs = 500;
    /// <summary>Mouse moves this soon after a touch or pen contact are Windows' own leftovers from it.</summary>
    public const double AfterTouchMs = 800;

    (int X, int Y)? _last;
    double _lastAt;

    /// <summary>
    /// A mouse move (not from touch or pen) with the cursor at <paramref name="cursor"/> at time <paramref name="now"/>;
    /// <paramref name="msSinceTouch"/> is how long ago the last touch or pen contact in this process was (or
    /// <see cref="double.PositiveInfinity"/>). True when it's a real mouse moving.
    /// </summary>
    public bool IsRealMove((int X, int Y) cursor, double now, double msSinceTouch)
    {
        bool real = _last is { } l && l != cursor && now - _lastAt <= PairMs && msSinceTouch > AfterTouchMs;
        _last = cursor;
        _lastAt = now;
        return real;
    }

    /// <summary>A touch or pen contact put the cursor here: moves at this spot afterwards aren't the mouse.</summary>
    public void Touched((int X, int Y) cursor, double now)
    {
        _last = cursor;
        _lastAt = double.NegativeInfinity; // the next move alone never counts
    }
}
