namespace Arctolite.Core.Apps.Edges;

/// <summary>
/// Turning the Assist menu's pages with whatever is at hand: a mouse wheel or a precision touchpad's two-finger
/// scroll (vertical or sideways wheel deltas), and one- or two-finger touch swipes. The rules live here so they can be
/// tested; AssistPanel feeds it the raw input. Every method returns the step to take (-1 previous, +1 next) or 0.
/// </summary>
public sealed class AssistPaging
{
    /// <summary>Wheel units that turn a page (a mouse notch is 120; a touchpad sends many small deltas).</summary>
    public const double WheelThreshold = 100;
    /// <summary>After a turn, the rest of the same scroll (touchpad inertia) is ignored until it pauses this long…</summary>
    public const double QuietMs = 200;
    /// <summary>…or this long has passed since the turn (so a long, steady scroll keeps turning, slowly).</summary>
    public const double MaxLockMs = 1200;
    /// <summary>How far (DIPs) the fingers' centre moves before a touch swipe turns the page.</summary>
    public const double SwipeDistance = 60;

    double _acc;
    double _lastWheel = double.NegativeInfinity, _lockedAt = double.NegativeInfinity;
    bool _locked;

    readonly Dictionary<int, (double X0, double Y0, double X, double Y)> _touch = new();
    bool _swipeUsed;

    /// <summary>
    /// A wheel event. <paramref name="delta"/> as Windows reports it: vertical wheel positive = scroll up (back a
    /// page); sideways wheel positive = scroll right (on to the next page). <paramref name="nowMs"/> is any
    /// monotonic clock in milliseconds.
    /// </summary>
    public int Wheel(double delta, bool horizontal, double nowMs)
    {
        if (delta == 0 || !double.IsFinite(delta)) return 0;
        double gap = nowMs - _lastWheel;
        _lastWheel = nowMs;
        if (_locked)
        {
            if (gap < QuietMs && nowMs - _lockedAt < MaxLockMs) return 0;
            _locked = false;
            _acc = 0;
        }
        // A pause, or a change of direction, starts a new scroll.
        double signed = horizontal ? delta : -delta; // positive = forward
        if (gap > 600 || Math.Sign(signed) != Math.Sign(_acc)) _acc = 0;
        _acc += signed;
        if (Math.Abs(_acc) < WheelThreshold) return 0;
        int step = _acc > 0 ? 1 : -1;
        _acc = 0;
        _locked = true;
        _lockedAt = nowMs;
        return step;
    }

    /// <summary>A finger went down (DIPs, in the panel).</summary>
    public void TouchDown(int id, double x, double y)
    {
        if (_touch.Count == 0) _swipeUsed = false;
        _touch[id] = (x, y, x, y);
    }

    /// <summary>
    /// A finger moved. The centre of all fingers down is compared with where they started; once it has moved
    /// <see cref="SwipeDistance"/> mostly along one axis, the page turns (once per gesture). Left or up = next.
    /// </summary>
    public int TouchMove(int id, double x, double y)
    {
        if (!_touch.TryGetValue(id, out var t)) return 0;
        _touch[id] = (t.X0, t.Y0, x, y);
        if (_swipeUsed) return 0;
        double dx = _touch.Values.Average(p => p.X - p.X0), dy = _touch.Values.Average(p => p.Y - p.Y0);
        double ax = Math.Abs(dx), ay = Math.Abs(dy);
        if (Math.Max(ax, ay) < SwipeDistance) return 0;
        // Mostly along one axis (a diagonal drag is ambiguous: no turn).
        if (Math.Min(ax, ay) > Math.Max(ax, ay) * 0.75) return 0;
        _swipeUsed = true;
        double d = ax >= ay ? dx : dy;
        return d < 0 ? 1 : -1;
    }

    /// <summary>A finger lifted. True when this gesture turned a page (so the lift shouldn't also tap a button).</summary>
    public bool TouchUp(int id)
    {
        _touch.Remove(id);
        bool used = _swipeUsed;
        if (_touch.Count == 0) _swipeUsed = false;
        return used;
    }

    /// <summary>The gesture turned a page and fingers are still down.</summary>
    public bool Swiping => _swipeUsed && _touch.Count > 0;

    public int FingersDown => _touch.Count;

    /// <summary>The page after a step, kept within 0..count-1 (no wrapping: the dots show where you are).</summary>
    public static int Turn(int page, int step, int count) => count <= 0 ? 0 : Math.Clamp(page + step, 0, count - 1);
}
