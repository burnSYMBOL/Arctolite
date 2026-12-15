namespace Arctolite.Core.Apps.Edges;

/// <summary>Which screen edge a handle sits on.</summary>
public enum EdgeSide { Left = 0, Right = 1, Top = 2, Bottom = 3 }

/// <summary>
/// What a finger (or pen or mouse) did on an edge handle. The names are saved in settings, so they never change.
/// "Slide up/down" means along the handle: up/down on a side handle, left/right on a top or bottom one.
/// </summary>
public enum EdgeGesture
{
    None = 0,
    /// <summary>A quick touch without moving.</summary>
    Tap,
    DoubleTap,
    /// <summary>Touch and keep still (no swipe): Orbit by default.</summary>
    Hold,
    /// <summary>A short swipe away from the edge.</summary>
    SwipeIn,
    /// <summary>Swipe in, then keep the finger still before letting go.</summary>
    SwipeInHold,
    /// <summary>A long swipe in (a third of the way across, or more).</summary>
    LongSwipe,
    /// <summary>Along the handle: up (side handles) or left (top and bottom handles).</summary>
    SlideUp,
    /// <summary>Along the handle: down (side handles) or right (top and bottom handles).</summary>
    SlideDown,
    /// <summary>Two (or more) fingers swiping in.</summary>
    TwoFingerSwipe,
    /// <summary>A shape drawn starting on the handle (recognised by <see cref="GestureRecognizer"/>).</summary>
    Draw,
}

/// <summary>One sample of a swipe: where (DIPs, screen-aligned axes) and when (milliseconds, any clock).</summary>
public readonly record struct SwipeSample(double X, double Y, double TimeMs);

/// <summary>The distances (DIPs) and times (ms) that tell the gestures apart.</summary>
public sealed record SwipeThresholds
{
    /// <summary>Moving less than this from where the finger came down is still a tap or a hold.</summary>
    public double TapSlop { get; init; } = 10;
    /// <summary>Taps longer than this (and shorter than <see cref="HoldMs"/>) do nothing.</summary>
    public double TapMaxMs { get; init; } = 350;
    /// <summary>Touch and keep still this long: <see cref="EdgeGesture.Hold"/>.</summary>
    public double HoldMs { get; init; } = 520;
    /// <summary>How far in a swipe must go to count.</summary>
    public double SwipeMin { get; init; } = 32;
    /// <summary>How far in a <see cref="EdgeGesture.LongSwipe"/> goes.</summary>
    public double LongSwipe { get; init; } = 240;
    /// <summary>How far along the handle a slide must go.</summary>
    public double AlongMin { get; init; } = 40;
    /// <summary>Keep still at the end of a swipe this long for <see cref="EdgeGesture.SwipeInHold"/>.</summary>
    public double SwipeHoldMs { get; init; } = 450;
    /// <summary>Wobble allowed while "keeping still".</summary>
    public double StillSlop { get; init; } = 9;
    /// <summary>
    /// Straight-line distance ÷ path length below which a long enough path is a drawing rather than a swipe (a
    /// straight swipe is ~1, a circle ~0).
    /// </summary>
    public double StraightRatio { get; init; } = 0.72;
    /// <summary>Paths shorter than this are never drawings.</summary>
    public double DrawMinPath { get; init; } = 90;

    public static SwipeThresholds Default { get; } = new();

    /// <summary>The long-swipe distance for a screen <paramref name="span"/> DIPs across (a third of it, 160–420).</summary>
    public SwipeThresholds ForScreen(double span) => this with { LongSwipe = Math.Clamp(span / 3, 160, 420) };
}

/// <summary>A classified swipe: the gesture plus the numbers it was based on (for tests and the live preview).</summary>
public readonly record struct SwipeResult(EdgeGesture Gesture, double Inward, double Along, double Straightness, double StillMs);

/// <summary>
/// Tells edge-handle gestures apart from the samples of one touch (pure: no clocks, no UI). The same call gives the
/// live preview while the finger is still down (pass the current time as <c>nowMs</c>) and the final answer when it
/// lifts. Taps aren't paired into double taps here; <see cref="TapTracker"/> does that.
/// </summary>
public static class SwipeClassifier
{
    /// <summary>A movement split into "away from the edge" (inward) and "along the edge" (down/right positive).</summary>
    public static (double Inward, double Along) Project(EdgeSide side, double dx, double dy) => side switch
    {
        EdgeSide.Left => (dx, dy),
        EdgeSide.Right => (-dx, dy),
        EdgeSide.Top => (dy, dx),
        _ => (-dy, dx),
    };

    /// <param name="samples">The touch from finger-down to now (at least one).</param>
    /// <param name="side">The handle's edge.</param>
    /// <param name="maxContacts">Most fingers down at once during the touch.</param>
    /// <param name="nowMs">Release time (or now, for a live preview), on the samples' clock.</param>
    /// <param name="drawing">Whether this handle accepts drawn gestures.</param>
    public static SwipeResult Classify(IReadOnlyList<SwipeSample> samples, EdgeSide side, int maxContacts, double nowMs, SwipeThresholds? t = null, bool drawing = true)
    {
        t ??= SwipeThresholds.Default;
        if (samples.Count == 0) return new SwipeResult(EdgeGesture.None, 0, 0, 1, 0);
        var first = samples[0];
        var last = samples[^1];
        var (inward, along) = Project(side, last.X - first.X, last.Y - first.Y);
        double path = 0, maxFromStart = 0;
        for (int i = 1; i < samples.Count; i++)
        {
            path += Dist(samples[i - 1], samples[i]);
            maxFromStart = Math.Max(maxFromStart, Dist(first, samples[i]));
        }
        double disp = Dist(first, last);
        double straight = path < 1e-6 ? 1 : disp / path;
        double still = StillFor(samples, nowMs, t.StillSlop);
        double duration = nowMs - first.TimeMs;
        SwipeResult R(EdgeGesture g) => new(g, inward, along, straight, still);

        if (maxContacts >= 2)
            return R(Math.Max(Math.Max(inward, Math.Abs(along)), maxFromStart) >= t.SwipeMin ? EdgeGesture.TwoFingerSwipe : EdgeGesture.None);

        if (maxFromStart < t.TapSlop)
        {
            if (duration >= t.HoldMs) return R(EdgeGesture.Hold);
            return R(duration <= t.TapMaxMs ? EdgeGesture.Tap : EdgeGesture.None);
        }

        if (drawing && path >= t.DrawMinPath && straight < t.StraightRatio) return R(EdgeGesture.Draw);

        if (inward >= t.SwipeMin && inward >= Math.Abs(along) * 0.8)
        {
            if (inward >= t.LongSwipe) return R(EdgeGesture.LongSwipe);
            if (still >= t.SwipeHoldMs) return R(EdgeGesture.SwipeInHold);
            return R(EdgeGesture.SwipeIn);
        }
        if (Math.Abs(along) >= t.AlongMin && Math.Abs(along) > inward)
            return R(along < 0 ? EdgeGesture.SlideUp : EdgeGesture.SlideDown);
        // Went in and came back to the edge (or wandered): nothing, so a swipe can be cancelled.
        return R(EdgeGesture.None);
    }

    /// <summary>The furthest (DIPs) any sample got from where the touch came down (0 for fewer than two samples).</summary>
    public static double MaxDrift(IReadOnlyList<SwipeSample> samples)
    {
        double max = 0;
        for (int i = 1; i < samples.Count; i++) max = Math.Max(max, Dist(samples[0], samples[i]));
        return max;
    }

    /// <summary>How long (ms, up to <paramref name="nowMs"/>) the pointer has stayed within <paramref name="slop"/> of where it is now.</summary>
    public static double StillFor(IReadOnlyList<SwipeSample> samples, double nowMs, double slop)
    {
        if (samples.Count == 0) return 0;
        var last = samples[^1];
        double since = last.TimeMs;
        for (int i = samples.Count - 1; i >= 0; i--)
        {
            if (Dist(samples[i], last) > slop) break;
            since = samples[i].TimeMs;
        }
        // Moved just before the oldest still sample: the stillness started at that sample.
        return Math.Max(0, nowMs - since);
    }

    /// <summary>The user-facing name of a gesture on a handle of this side ("Slide left" on a top handle).</summary>
    public static string Describe(EdgeGesture g, EdgeSide side)
    {
        bool vertical = side is EdgeSide.Left or EdgeSide.Right;
        return g switch
        {
            EdgeGesture.Tap => "Tap",
            EdgeGesture.DoubleTap => "Double-tap",
            EdgeGesture.Hold => "Touch and hold",
            EdgeGesture.SwipeIn => "Swipe in",
            EdgeGesture.SwipeInHold => "Swipe in and hold",
            EdgeGesture.LongSwipe => "Long swipe in",
            EdgeGesture.SlideUp => vertical ? "Slide up along it" : "Slide left along it",
            EdgeGesture.SlideDown => vertical ? "Slide down along it" : "Slide right along it",
            EdgeGesture.TwoFingerSwipe => "Two-finger swipe",
            EdgeGesture.Draw => "Draw a gesture",
            _ => "Nothing",
        };
    }

    /// <summary>
    /// Why a finished touch on a handle did what it did, for the log ("swipe in → Task view", "too short: 12 of 32
    /// DIPs in", "went toward the edge"). <paramref name="action"/> is the action's name, or null when nothing is set.
    /// Directions are the handle's: "in" is up for a bottom band, down for a top one.
    /// </summary>
    public static string Explain(SwipeResult r, EdgeSide side, string? action, SwipeThresholds? t = null)
    {
        t ??= SwipeThresholds.Default;
        string nums = $"(in {r.Inward:0}, along {r.Along:0} DIPs)";
        if (r.Gesture != EdgeGesture.None)
            return action is null ? $"{Describe(r.Gesture, side)}: nothing set {nums}" : $"{Describe(r.Gesture, side)} → {action} {nums}";
        if (r.Inward <= -t.TapSlop) return $"rejected: went toward the edge, not away from it {nums}";
        if (r.Inward >= t.SwipeMin) return $"rejected: too far sideways for a swipe in {nums}";
        if (Math.Abs(r.Inward) < t.TapSlop && Math.Abs(r.Along) < t.TapSlop) return $"rejected: a touch without a swipe (too long for a tap, too short for a hold, or went in and came back) {nums}";
        return $"rejected: too short, {Math.Max(0, r.Inward):0} of {t.SwipeMin:0} DIPs in {nums}";
    }

    /// <summary>The gestures a handle can map, in the order the editor lists them.</summary>
    public static readonly IReadOnlyList<EdgeGesture> Mappable = new[]
    {
        EdgeGesture.SwipeIn, EdgeGesture.SwipeInHold, EdgeGesture.LongSwipe, EdgeGesture.SlideUp, EdgeGesture.SlideDown,
        EdgeGesture.Tap, EdgeGesture.DoubleTap, EdgeGesture.Hold, EdgeGesture.TwoFingerSwipe,
    };

    static double Dist(SwipeSample a, SwipeSample b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

/// <summary>
/// Pairs taps into double taps: a second tap within <see cref="WindowMs"/> and <see cref="Slop"/> DIPs of the first.
/// </summary>
public sealed class TapTracker
{
    public double WindowMs { get; init; } = 320;
    public double Slop { get; init; } = 28;
    double _lastT = double.NegativeInfinity, _lastX, _lastY;

    /// <summary>Records a tap; true when it completes a double tap (the pair is then forgotten).</summary>
    public bool Tap(double timeMs, double x, double y)
    {
        bool dbl = timeMs - _lastT <= WindowMs && Math.Abs(x - _lastX) <= Slop && Math.Abs(y - _lastY) <= Slop;
        if (dbl) { _lastT = double.NegativeInfinity; return true; }
        _lastT = timeMs; _lastX = x; _lastY = y;
        return false;
    }

    public void Reset() => _lastT = double.NegativeInfinity;
}
