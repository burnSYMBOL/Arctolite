using Arctolite.Core.Apps.Edges;

namespace Arctolite.Tests;

/// <summary>
/// 3.16.2 Edges: the bottom band (swipe up → Task view). It used to sit above the taskbar, where a swipe up from the
/// bottom never starts (the finger lands on the taskbar, which then owns the touch); touch-only bands now hug the
/// screen's own edge, over the taskbar. Plus the horizontal-band gesture classification and its log explanations.
/// </summary>
public class EdgesBottomBandTests
{
    // 1920×1080 at 150 %, 48 DIP (72 px) taskbar at the bottom.
    static readonly MonitorInfo Tablet = new("t", new PxRect(0, 0, 1920, 1080), new PxRect(0, 0, 1920, 1008), 1.5, true);
    // Auto-hidden taskbar: the work area is the whole screen.
    static readonly MonitorInfo AutoHide = new("a", new PxRect(0, 0, 1920, 1080), new PxRect(0, 0, 1920, 1080), 1.0, true);
    // Second monitor to the right with its taskbar on the left.
    static readonly MonitorInfo LeftBar = new("l", new PxRect(1920, 0, 1920, 1080), new PxRect(1968, 0, 1872, 1080), 1.0, false);

    static List<SwipeSample> Swipe(double x0, double y0, double x1, double y1, int steps = 8, double ms = 160)
    {
        var list = new List<SwipeSample>();
        for (int i = 0; i <= steps; i++)
        {
            double t = (double)i / steps;
            list.Add(new SwipeSample(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, t * ms));
        }
        return list;
    }

    // ───────── placement ─────────

    [Fact]
    public void Default_bottom_band_lies_over_the_taskbar_at_the_screens_edge()
    {
        var b = EdgesConfig.DefaultBottom();
        Assert.True(b.TouchOnly);
        Assert.True(HandleGeometry.AtScreenEdge(b));
        var p = HandleGeometry.Place(b, Tablet);
        // 3.21: right at the physical bottom (no gap a swipe could start in), 27 DIP tall, full width.
        Assert.Equal(1080, p.Window.Bottom);
        Assert.Equal((int)Math.Round(27 * 1.5), p.Window.Height);
        Assert.Equal(0, p.Window.X);
        Assert.Equal(1920, p.Window.Width);
        Assert.True(p.Window.Y >= Tablet.Work.Bottom); // entirely over the taskbar: covers no app content
        Assert.True(HandleGeometry.OutsideWork(Tablet, p.Window));
        // Where a swipe up from the bottom starts (a few px above the bezel) is inside the band now.
        Assert.True(p.Window.Contains(960, 1080 - 12));
        // The visible bar sits on the edge side of the touch area.
        Assert.Equal(p.Window.Bottom, p.Bar.Bottom);
    }

    [Fact]
    public void Before_the_fix_the_band_missed_a_swipe_that_starts_on_the_taskbar()
    {
        var b = EdgesConfig.DefaultBottom();
        var old = HandleGeometry.Place(b.Side, Tablet, b.Position, b.Length, b.TouchWidth, b.Thickness, b.Inset);
        Assert.True(old.Window.Bottom <= Tablet.Work.Bottom);
        Assert.False(old.Window.Contains(960, 1080 - 12));
    }

    [Fact]
    public void Handles_that_take_the_mouse_still_keep_to_the_work_area()
    {
        var h = EdgesConfig.DefaultBottom();
        h.TouchOnly = false;
        Assert.False(HandleGeometry.AtScreenEdge(h));
        var p = HandleGeometry.Place(h, Tablet);
        Assert.True(p.Window.Bottom <= Tablet.Work.Bottom);
        Assert.False(HandleGeometry.OutsideWork(Tablet, p.Window));
    }

    [Fact]
    public void Auto_hidden_taskbar_places_the_band_as_before()
    {
        var b = EdgesConfig.DefaultBottom();
        var now = HandleGeometry.Place(b, AutoHide);
        var before = HandleGeometry.Place(b.Side, AutoHide, b.Position, b.Length, b.TouchWidth, b.Thickness, b.Inset);
        Assert.Equal(before, now);
        Assert.False(HandleGeometry.OutsideWork(AutoHide, now.Window));
    }

    [Fact]
    public void Touch_only_side_handles_reach_over_a_taskbar_on_their_side_and_follow_the_work_area_along_it()
    {
        var left = EdgesConfig.DefaultLeft();
        var p = HandleGeometry.Place(left, LeftBar);
        Assert.Equal(1920, p.Window.X); // the screen's edge, not the taskbar's (3.21: no gap)
        Assert.Equal(0, p.Window.Y);
        Assert.Equal(1080, p.Window.Height);
        // The right handle on the same monitor is unaffected (no taskbar there).
        var right = HandleGeometry.Place(EdgesConfig.DefaultRight(), LeftBar);
        Assert.Equal(1920 + 1920, right.Window.Right);
        // The top band on a bottom-taskbar screen is unaffected.
        var top = EdgesConfig.DefaultTop();
        Assert.Equal(HandleGeometry.Place(top.Side, Tablet, top.Position, top.Length, top.TouchWidth, top.Thickness, top.Inset), HandleGeometry.Place(top, Tablet));
    }

    // ───────── gesture classification on a horizontal band ─────────

    static SwipeThresholds T(MonitorInfo m) => SwipeThresholds.Default.ForScreen(m.Bounds.Height / m.Scale);

    [Fact]
    public void Swipe_up_from_the_bottom_band_is_a_swipe_in()
    {
        // DIPs: the screen is 720 DIP tall; start in the band (8 DIP above the bottom), go up 90.
        var r = SwipeClassifier.Classify(Swipe(640, 712, 645, 622), EdgeSide.Bottom, 1, 160, T(Tablet), drawing: false);
        Assert.Equal(EdgeGesture.SwipeIn, r.Gesture);
        Assert.True(r.Inward > 80);
        Assert.Equal(EdgeActions.ArctoliteTaskView, EdgesConfig.DefaultBottom().ActionFor(r.Gesture));
    }

    [Fact]
    public void Long_swipe_up_uses_the_screen_height_and_still_opens_task_view()
    {
        var t = T(Tablet);
        Assert.Equal(240, t.LongSwipe); // a third of 720 DIP
        var r = SwipeClassifier.Classify(Swipe(640, 712, 650, 400), EdgeSide.Bottom, 1, 160, t, drawing: false);
        Assert.Equal(EdgeGesture.LongSwipe, r.Gesture);
        Assert.Equal(EdgeActions.ArctoliteTaskView, EdgesConfig.DefaultBottom().ActionFor(r.Gesture));
    }

    [Fact]
    public void Swipe_down_into_the_edge_is_rejected_and_explained()
    {
        var r = SwipeClassifier.Classify(Swipe(640, 690, 640, 718), EdgeSide.Bottom, 1, 160, T(Tablet), drawing: false);
        Assert.Equal(EdgeGesture.None, r.Gesture);
        Assert.True(r.Inward < 0);
        Assert.Contains("toward the edge", SwipeClassifier.Explain(r, EdgeSide.Bottom, null, T(Tablet)));
    }

    [Fact]
    public void Sideways_on_the_bottom_band_is_a_slide_left_or_right_not_a_swipe_in()
    {
        var left = SwipeClassifier.Classify(Swipe(640, 712, 540, 705), EdgeSide.Bottom, 1, 160, T(Tablet), drawing: false);
        Assert.Equal(EdgeGesture.SlideUp, left.Gesture); // "up" = left along a horizontal band
        Assert.Equal("Slide left along it", SwipeClassifier.Describe(left.Gesture, EdgeSide.Bottom));
        var right = SwipeClassifier.Classify(Swipe(640, 712, 740, 705), EdgeSide.Bottom, 1, 160, T(Tablet), drawing: false);
        Assert.Equal(EdgeGesture.SlideDown, right.Gesture);
        Assert.Null(EdgesConfig.DefaultBottom().ActionFor(right.Gesture));
        Assert.Contains("nothing set", SwipeClassifier.Explain(right, EdgeSide.Bottom, null));
    }

    [Fact]
    public void A_diagonal_swipe_up_still_counts_but_a_flat_one_does_not()
    {
        var diag = SwipeClassifier.Classify(Swipe(640, 712, 690, 652), EdgeSide.Bottom, 1, 160, T(Tablet), drawing: false);
        Assert.Equal(EdgeGesture.SwipeIn, diag.Gesture); // 60 up, 50 across
        var flat = SwipeClassifier.Classify(Swipe(640, 712, 700, 678), EdgeSide.Bottom, 1, 160, T(Tablet), drawing: false);
        Assert.NotEqual(EdgeGesture.SwipeIn, flat.Gesture); // 34 up, 60 across: a slide
    }

    [Fact]
    public void Too_short_swipe_up_is_rejected_with_the_distance()
    {
        var r = SwipeClassifier.Classify(Swipe(640, 712, 640, 692), EdgeSide.Bottom, 1, 160, T(Tablet), drawing: false);
        Assert.Equal(EdgeGesture.None, r.Gesture);
        var why = SwipeClassifier.Explain(r, EdgeSide.Bottom, null, T(Tablet));
        Assert.Contains("too short", why);
        Assert.Contains("20 of 32", why);
    }

    [Fact]
    public void A_firing_swipe_is_explained_with_its_action()
    {
        var r = SwipeClassifier.Classify(Swipe(640, 712, 640, 640), EdgeSide.Bottom, 1, 160, T(Tablet), drawing: false);
        var why = SwipeClassifier.Explain(r, EdgeSide.Bottom, "Arctolite Task view");
        Assert.StartsWith("Swipe in → Arctolite Task view", why);
    }

    [Fact]
    public void Top_band_swipe_down_mirrors_the_bottom_band()
    {
        var r = SwipeClassifier.Classify(Swipe(640, 8, 640, 98), EdgeSide.Top, 1, 160, T(Tablet), drawing: false);
        Assert.Equal(EdgeGesture.SwipeIn, r.Gesture);
        var up = SwipeClassifier.Classify(Swipe(640, 98, 640, 8), EdgeSide.Top, 1, 160, T(Tablet), drawing: false);
        Assert.Equal(EdgeGesture.None, up.Gesture);
    }
}
