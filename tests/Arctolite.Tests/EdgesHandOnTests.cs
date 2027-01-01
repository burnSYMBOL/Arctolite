using Arctolite.Core.Apps.Edges;

namespace Arctolite.Tests;

/// <summary>
/// 3.19.1 Edges: what a handle passes on to the window underneath. 3.19.0 reported "swiping up the bottom edge resizes
/// windows": a button press handed on and then dragged by the finger is a resize on a window's bottom border. Only a
/// finished tap (click) or hold (right click) that stayed put is ever handed on, and a mouse press only for a real mouse.
/// </summary>
public class EdgesHandOnTests
{
    static readonly SwipeThresholds T = SwipeThresholds.Default;

    static List<SwipeSample> Path(params (double X, double Y, double T)[] pts) => pts.Select(p => new SwipeSample(p.X, p.Y, p.T)).ToList();

    static HandOnDecision Decide(List<SwipeSample> s, double releaseMs, bool tapSet = false, bool doubleSet = false, bool holdSet = false, bool touchOnly = true)
    {
        var r = SwipeClassifier.Classify(s, EdgeSide.Bottom, 1, releaseMs, T, drawing: false);
        return BandHandOn.ForTouch(r, SwipeClassifier.MaxDrift(s), EdgeSide.Bottom, touchOnly, tapSet, doubleSet, holdSet, T);
    }

    [Fact]
    public void Swipe_up_is_never_handed_on()
    {
        var s = Path((500, 1060, 0), (500, 1020, 60), (500, 960, 120), (500, 900, 180));
        var d = Decide(s, 180);
        Assert.Equal(HandOnKind.None, d.Kind);
        Assert.Contains("never a click", d.Reason);
    }

    [Fact]
    public void Swipe_with_lost_moves_is_still_never_handed_on()
    {
        // Down and up only (the moves never arrived, e.g. a busy UI thread): still a swipe, not a tap.
        var s = Path((500, 1060, 0), (500, 900, 400));
        Assert.Equal(HandOnKind.None, Decide(s, 400).Kind);
    }

    [Fact]
    public void Slide_along_and_cancelled_swipe_are_never_handed_on()
    {
        Assert.Equal(HandOnKind.None, Decide(Path((500, 1060, 0), (560, 1060, 80), (640, 1062, 160)), 160).Kind);
        // Went in and came back: no gesture, and certainly no click.
        Assert.Equal(HandOnKind.None, Decide(Path((500, 1060, 0), (500, 1000, 100), (500, 1059, 200)), 200).Kind);
        // Went in and came back quickly to within the tap slop: drifted, so not a tap.
        var back = Path((500, 1060, 0), (500, 1030, 60), (500, 1058, 120));
        var d = Decide(back, 120);
        Assert.Equal(HandOnKind.None, d.Kind);
    }

    [Fact]
    public void Tap_with_nothing_set_is_handed_on_as_a_click()
    {
        var s = Path((500, 1060, 0), (502, 1059, 60), (501, 1060, 120));
        var d = Decide(s, 120);
        Assert.Equal(HandOnKind.Click, d.Kind);
    }

    [Fact]
    public void Tap_that_does_something_here_is_not_handed_on()
    {
        var s = Path((500, 1060, 0), (500, 1060, 100));
        Assert.Equal(HandOnKind.None, Decide(s, 100, tapSet: true).Kind);
        Assert.Equal(HandOnKind.None, Decide(s, 100, doubleSet: true).Kind);
    }

    [Fact]
    public void Hold_with_nothing_set_is_handed_on_as_a_right_click_on_touch_only_bands()
    {
        var s = Path((500, 1060, 0), (501, 1061, 300), (500, 1060, 700));
        Assert.Equal(HandOnKind.RightClick, Decide(s, 700).Kind);
        Assert.Equal(HandOnKind.None, Decide(s, 700, holdSet: true).Kind);
        Assert.Equal(HandOnKind.None, Decide(s, 700, touchOnly: false).Kind);
    }

    [Fact]
    public void Drift_threshold_decides_between_tap_and_nothing()
    {
        double just = T.TapSlop - 0.5, over = T.TapSlop + 0.5;
        Assert.Equal(HandOnKind.Click, Decide(Path((500, 1060, 0), (500, 1060 - just, 50), (500, 1060, 100)), 100).Kind);
        Assert.Equal(HandOnKind.None, Decide(Path((500, 1060, 0), (500, 1060 - over, 50), (500, 1060, 100)), 100).Kind);
    }

    [Fact]
    public void A_misclassified_swipe_is_still_not_handed_on()
    {
        // Belt and braces: even if a classifier said "tap", a touch that drifted far is never clicked through.
        var r = new SwipeResult(EdgeGesture.Tap, 0, 0, 1, 0);
        Assert.Equal(HandOnKind.None, BandHandOn.ForTouch(r, 80, EdgeSide.Bottom, true, false, false, false, T).Kind);
        var h = new SwipeResult(EdgeGesture.Hold, 0, 0, 1, 0);
        Assert.Equal(HandOnKind.None, BandHandOn.ForTouch(h, T.TapSlop, EdgeSide.Bottom, true, false, false, false, T).Kind);
    }

    [Fact]
    public void Max_drift_is_the_furthest_point_not_the_last()
    {
        var s = Path((0, 0, 0), (0, -30, 50), (0, -2, 100));
        Assert.Equal(30, SwipeClassifier.MaxDrift(s), 3);
        Assert.Equal(0, SwipeClassifier.MaxDrift(Path((5, 5, 0))));
    }

    [Fact]
    public void Mouse_press_is_handed_on_only_for_a_real_mouse()
    {
        Assert.Equal(HandOnKind.MousePress, BandHandOn.ForMouseDown(fromTouch: false, msSinceContact: double.PositiveInfinity).Kind);
        Assert.Equal(HandOnKind.MousePress, BandHandOn.ForMouseDown(false, TouchOnlyMouse.AfterTouchMs + 1).Kind);
        // Made up from touch or pen by Windows: a gesture, never a press the finger would drag.
        Assert.Equal(HandOnKind.None, BandHandOn.ForMouseDown(true, double.PositiveInfinity).Kind);
        // No signature, but a touch or pen contact just happened: treated as touch.
        Assert.Equal(HandOnKind.None, BandHandOn.ForMouseDown(false, 40).Kind);
    }
}
