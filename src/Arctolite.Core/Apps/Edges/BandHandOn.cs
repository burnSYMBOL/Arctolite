namespace Arctolite.Core.Apps.Edges;

/// <summary>What a handle passes on to the window underneath (made-up mouse input), if anything.</summary>
public enum HandOnKind
{
    /// <summary>Nothing reaches the window underneath.</summary>
    None = 0,
    /// <summary>A left click (button down and up at once) where the finger lifted.</summary>
    Click,
    /// <summary>A right click (down and up at once), as a press and hold on the taskbar would give.</summary>
    RightClick,
    /// <summary>
    /// Only for a real mouse resting on a touch-only band: the button is pressed through the (now click-through) band
    /// and the user's own release finishes it. The one hand-on that can become a drag, so never for touch or pen.
    /// </summary>
    MousePress,
}

/// <summary>A hand-on decision and why (for the log).</summary>
public readonly record struct HandOnDecision(HandOnKind Kind, string Reason);

/// <summary>
/// 3.19.1: when an edge handle hands a touch on to the window underneath (pure, so it can be tested).
/// <para>
/// Only a finished touch that stayed put is ever handed on: a tap (as a click) or, on a touch-only band with nothing set
/// for holds, a touch and hold (as a right click), each as a complete down+up after the finger has lifted. A swipe,
/// slide, drawing or anything that drifted <see cref="SwipeThresholds.TapSlop"/> DIPs or more never sends the window
/// underneath anything: a button press followed by movement there is a drag, which on a window's bottom border is a
/// resize (3.19.0's "swiping up the bottom edge resizes windows").
/// </para>
/// <para>
/// A mouse button pressed on a touch-only band is handed on as a press (<see cref="HandOnKind.MousePress"/>) only when
/// it really is a mouse: not marked as made up from touch or pen by Windows, and not just after a touch or pen contact.
/// Anything else is treated as touch (a gesture), never as a press that the finger would then drag.
/// </para>
/// </summary>
public static class BandHandOn
{
    /// <summary>
    /// A finished touch (or pen) on a handle. <paramref name="maxDrift"/> is the furthest the pointer got from where it
    /// came down (<see cref="SwipeClassifier.MaxDrift"/>), checked here too so a mis-classified swipe can't slip through.
    /// </summary>
    public static HandOnDecision ForTouch(SwipeResult r, double maxDrift, EdgeSide side, bool touchOnly, bool tapSet, bool doubleTapSet, bool holdSet, SwipeThresholds? t = null)
    {
        t ??= SwipeThresholds.Default;
        if (r.Gesture is not (EdgeGesture.Tap or EdgeGesture.Hold))
            return new(HandOnKind.None, r.Gesture == EdgeGesture.None ? "nothing handed on (not a tap or hold)" : $"nothing handed on ({SwipeClassifier.Describe(r.Gesture, side).ToLowerInvariant()} is a gesture, never a click)");
        if (!(maxDrift < t.TapSlop))
            return new(HandOnKind.None, $"nothing handed on (moved {maxDrift:0} DIPs, a tap or hold stays within {t.TapSlop:0})");
        if (r.Gesture == EdgeGesture.Tap)
        {
            if (tapSet || doubleTapSet) return new(HandOnKind.None, "tap is set on this handle");
            return new(HandOnKind.Click, "tap with nothing set: handed on as a click");
        }
        if (!touchOnly) return new(HandOnKind.None, "hold on a handle that takes the mouse: not handed on");
        if (holdSet) return new(HandOnKind.None, "touch and hold is set on this handle");
        return new(HandOnKind.RightClick, "touch and hold with nothing set: handed on as a right click");
    }

    /// <summary>
    /// A left button press reached a touch-only band as a mouse message. <paramref name="fromTouch"/>: Windows marked it
    /// as made up from touch or pen (MI_WP_SIGNATURE). <paramref name="msSinceContact"/>: how long ago the last touch or
    /// pen contact was seen (infinity: none).
    /// </summary>
    public static HandOnDecision ForMouseDown(bool fromTouch, double msSinceContact)
    {
        if (fromTouch) return new(HandOnKind.None, "a touch that arrived as a mouse message: treated as touch");
        if (msSinceContact <= TouchOnlyMouse.AfterTouchMs)
            return new(HandOnKind.None, $"a mouse press {msSinceContact:0} ms after a touch or pen contact: treated as touch");
        return new(HandOnKind.MousePress, "a mouse click, handed on to the window underneath (touch and pen only)");
    }
}
