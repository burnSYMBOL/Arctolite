using Arctolite.Core.Apps.Edges;

namespace Arctolite.Tests;

public class EdgesGestureRecognizerTests
{
    /// <summary>A built-in shape drawn the way a hand would: stretched, slightly turned, shaky, at a random size and place, maybe backwards.</summary>
    static List<StrokePoint> Hand(StrokePoint[] shape, Random r, bool reverse)
    {
        double sx = 0.85 + r.NextDouble() * 0.3, sy = 0.85 + r.NextDouble() * 0.3;
        double rot = (r.NextDouble() - 0.5) * 2 * 10 * Math.PI / 180;
        double size = 80 + r.NextDouble() * 220, ox = r.NextDouble() * 900, oy = r.NextDouble() * 500;
        var pts = shape.Select(p =>
        {
            double x = (p.X - 50) * sx, y = (p.Y - 50) * sy;
            double rx = x * Math.Cos(rot) - y * Math.Sin(rot), ry = x * Math.Sin(rot) + y * Math.Cos(rot);
            return new StrokePoint(ox + rx * size / 100 + (r.NextDouble() - 0.5) * 4, oy + ry * size / 100 + (r.NextDouble() - 0.5) * 4, p.Stroke);
        }).Where((_, i) => r.NextDouble() > 0.25 || i == 0).ToList(); // uneven sampling
        if (reverse)
        {
            // Backwards within each stroke (strokes keep their order).
            pts = pts.GroupBy(p => p.Stroke).SelectMany(g => g.Reverse()).ToList();
        }
        return pts;
    }

    [Fact]
    public void Recognises_hand_drawn_built_in_shapes()
    {
        var rec = new GestureRecognizer();
        var r = new Random(1234);
        int total = 0, right = 0;
        var misses = new List<string>();
        foreach (var (name, shape) in BuiltInGestures.All)
        {
            for (int k = 0; k < 20; k++)
            {
                var drawn = Hand(shape, r, reverse: k % 2 == 1);
                var m = rec.Recognize(drawn);
                total++;
                if (m?.Name == name) right++;
                else misses.Add($"{name}→{m?.Name ?? "none"}");
            }
        }
        double accuracy = right / (double)total;
        Assert.True(accuracy >= 0.95, $"accuracy {accuracy:P1}; misses: {string.Join(", ", misses)}");
    }

    [Fact]
    public void Never_confuses_the_spec_examples()
    {
        var rec = new GestureRecognizer();
        var r = new Random(7);
        foreach (var name in new[] { BuiltInGestures.C, BuiltInGestures.M, BuiltInGestures.Circle, BuiltInGestures.Zigzag })
        {
            var shape = BuiltInGestures.All.First(g => g.Name == name).Points;
            for (int k = 0; k < 30; k++)
            {
                var m = rec.Recognize(Hand(shape, r, k % 2 == 0));
                Assert.True(m is null || m.Name == name, $"{name} recognised as {m?.Name}");
            }
        }
    }

    [Fact]
    public void Rejects_scribbles_dots_and_tiny_drawings()
    {
        var rec = new GestureRecognizer();
        Assert.Null(rec.Recognize(new[] { new StrokePoint(10, 10) }));
        Assert.Null(rec.Recognize(new[] { new StrokePoint(10, 10), new StrokePoint(14, 12), new StrokePoint(12, 15) }));
        // Random noise across a big area: shouldn't be confidently anything most of the time.
        var r = new Random(99);
        int accepted = 0;
        for (int k = 0; k < 40; k++)
        {
            var noise = Enumerable.Range(0, 40).Select(_ => new StrokePoint(r.NextDouble() * 300, r.NextDouble() * 300)).ToList();
            if (rec.Recognize(noise) is not null) accepted++;
        }
        Assert.True(accepted <= 6, $"{accepted} of 40 scribbles were accepted");
    }

    [Fact]
    public void Custom_gestures_are_learned_from_samples()
    {
        var rec = new GestureRecognizer();
        // A spiral-ish "6" shape, nothing like the built-ins.
        var six = BuiltInGestures.Arc(50, 30, 30, 30, -60, -120).Concat(BuiltInGestures.Arc(50, 70, 30, 30, 180, 360)).ToArray();
        var r = new Random(3);
        for (int i = 0; i < 3; i++) Assert.True(rec.Add("Six", Hand(six, r, false), custom: true));
        int right = 0;
        for (int k = 0; k < 20; k++) if (rec.Recognize(Hand(six, r, false))?.Name == "Six") right++;
        Assert.True(right >= 18, $"{right}/20");
        rec.RemoveAll("Six");
        Assert.DoesNotContain(rec.Templates, t => t.Name == "Six");
    }

    [Fact]
    public void Normalize_gives_32_centred_points_and_keeps_proportions()
    {
        var wide = PointCloud.Normalize(BuiltInGestures.Poly((0, 0), (300, 0), (300, 30)))!;
        Assert.Equal(PointCloud.N, wide.Length);
        Assert.InRange(wide.Average(p => p.X), -1e-9, 1e-9);
        Assert.InRange(wide.Average(p => p.Y), -1e-9, 1e-9);
        double w = wide.Max(p => p.X) - wide.Min(p => p.X), h = wide.Max(p => p.Y) - wide.Min(p => p.Y);
        Assert.InRange(w, 0.99, 1.01);
        Assert.InRange(h, 0.05, 0.15);
        Assert.Null(PointCloud.Normalize(new[] { new StrokePoint(5, 5), new StrokePoint(5, 5) }));
    }

    [Fact]
    public void Strictness_moves_the_rejection_distance()
    {
        var rec = new GestureRecognizer();
        rec.SetStrictness(0);
        double loose = rec.RejectDistance;
        rec.SetStrictness(1);
        Assert.True(rec.RejectDistance < loose);
    }
}

public class EdgesSwipeTests
{
    static List<SwipeSample> Line(double x0, double y0, double x1, double y1, double ms, int steps = 12, double t0 = 0) =>
        Enumerable.Range(0, steps + 1).Select(i => new SwipeSample(x0 + (x1 - x0) * i / steps, y0 + (y1 - y0) * i / steps, t0 + ms * i / steps)).ToList();

    [Theory]
    [InlineData(EdgeSide.Right, 1000, 400, 920, 405, EdgeGesture.SwipeIn)]
    [InlineData(EdgeSide.Left, 2, 400, 90, 395, EdgeGesture.SwipeIn)]
    [InlineData(EdgeSide.Top, 500, 2, 505, 80, EdgeGesture.SwipeIn)]
    [InlineData(EdgeSide.Bottom, 500, 700, 490, 630, EdgeGesture.SwipeIn)]
    [InlineData(EdgeSide.Right, 1000, 400, 600, 410, EdgeGesture.LongSwipe)]
    [InlineData(EdgeSide.Right, 1000, 400, 1002, 320, EdgeGesture.SlideUp)]
    [InlineData(EdgeSide.Left, 0, 300, 4, 400, EdgeGesture.SlideDown)]
    [InlineData(EdgeSide.Top, 500, 0, 400, 4, EdgeGesture.SlideUp)]   // left along a top handle
    [InlineData(EdgeSide.Bottom, 500, 700, 600, 696, EdgeGesture.SlideDown)] // right along a bottom handle
    [InlineData(EdgeSide.Right, 1000, 400, 1040, 400, EdgeGesture.None)] // outward: nothing
    public void Straight_swipes(EdgeSide side, double x0, double y0, double x1, double y1, EdgeGesture expected)
    {
        var s = Line(x0, y0, x1, y1, 180);
        Assert.Equal(expected, SwipeClassifier.Classify(s, side, 1, 180).Gesture);
    }

    [Fact]
    public void Tap_hold_and_the_dead_zone_between()
    {
        var tap = new List<SwipeSample> { new(10, 10, 0), new(12, 11, 60) };
        Assert.Equal(EdgeGesture.Tap, SwipeClassifier.Classify(tap, EdgeSide.Left, 1, 120).Gesture);
        Assert.Equal(EdgeGesture.None, SwipeClassifier.Classify(tap, EdgeSide.Left, 1, 450).Gesture);
        Assert.Equal(EdgeGesture.Hold, SwipeClassifier.Classify(tap, EdgeSide.Left, 1, 600).Gesture);
    }

    [Fact]
    public void Swipe_in_then_keep_still_is_swipe_and_hold()
    {
        var s = Line(1000, 400, 920, 400, 150);
        Assert.Equal(EdgeGesture.SwipeIn, SwipeClassifier.Classify(s, EdgeSide.Right, 1, 200).Gesture);
        // Live preview: no new samples while the finger rests, the clock keeps going.
        Assert.Equal(EdgeGesture.SwipeInHold, SwipeClassifier.Classify(s, EdgeSide.Right, 1, 150 + 500).Gesture);
        // A little jitter while resting still counts as still.
        s.Add(new SwipeSample(923, 402, 400));
        Assert.Equal(EdgeGesture.SwipeInHold, SwipeClassifier.Classify(s, EdgeSide.Right, 1, 700).Gesture);
    }

    [Fact]
    public void Swiping_back_to_the_edge_cancels()
    {
        var s = Line(1000, 400, 900, 400, 150);
        s.AddRange(Line(900, 400, 995, 400, 150, t0: 150).Skip(1));
        Assert.Equal(EdgeGesture.None, SwipeClassifier.Classify(s, EdgeSide.Right, 1, 310, drawing: false).Gesture);
    }

    [Fact]
    public void Two_fingers_and_drawings()
    {
        var s = Line(1000, 400, 930, 400, 150);
        Assert.Equal(EdgeGesture.TwoFingerSwipe, SwipeClassifier.Classify(s, EdgeSide.Right, 2, 160).Gesture);
        var circle = BuiltInGestures.Arc(900, 400, 80, 80, 0, 340).Select((p, i) => new SwipeSample(p.X, p.Y, i * 10)).ToList();
        Assert.Equal(EdgeGesture.Draw, SwipeClassifier.Classify(circle, EdgeSide.Right, 1, 500).Gesture);
        Assert.NotEqual(EdgeGesture.Draw, SwipeClassifier.Classify(circle, EdgeSide.Right, 1, 500, drawing: false).Gesture);
    }

    [Fact]
    public void Long_swipe_scales_with_the_screen()
    {
        Assert.Equal(160, SwipeThresholds.Default.ForScreen(300).LongSwipe);
        Assert.Equal(360, SwipeThresholds.Default.ForScreen(1080).LongSwipe);
        Assert.Equal(420, SwipeThresholds.Default.ForScreen(4000).LongSwipe);
    }

    [Fact]
    public void Double_taps_pair_up_once()
    {
        var t = new TapTracker();
        Assert.False(t.Tap(0, 10, 10));
        Assert.True(t.Tap(200, 14, 12));
        Assert.False(t.Tap(300, 14, 12)); // a third tap starts a new pair
        Assert.False(t.Tap(1000, 14, 12));
        Assert.False(t.Tap(1100, 90, 12)); // too far away
    }

    [Fact]
    public void Gesture_names_follow_the_handle_orientation()
    {
        Assert.Equal("Slide up along it", SwipeClassifier.Describe(EdgeGesture.SlideUp, EdgeSide.Left));
        Assert.Equal("Slide left along it", SwipeClassifier.Describe(EdgeGesture.SlideUp, EdgeSide.Top));
    }
}

public class EdgesGeometryTests
{
    static readonly MonitorInfo Laptop = new(@"\\.\DISPLAY1", new PxRect(0, 0, 2880, 1800), new PxRect(0, 0, 2880, 1728), 2.0, true);
    static readonly MonitorInfo External = new(@"\\.\DISPLAY2", new PxRect(2880, -200, 1920, 1080), new PxRect(2880, -200, 1920, 1040), 1.0, false);

    [Fact]
    public void Right_handle_sits_inset_from_the_edge_at_monitor_scale()
    {
        var p = HandleGeometry.Place(EdgeSide.Right, Laptop, 50, 25, touchDip: 14, barDip: 4, insetDip: 3);
        Assert.Equal(28, p.Window.Width);            // 14 DIP at 200 %
        Assert.Equal(2880 - 6 - 28, p.Window.X);     // 3 DIP in from the edge
        Assert.Equal(432, p.Window.Height);          // a quarter of the 1728 px work area
        Assert.Equal(864 - 216, p.Window.Y);         // centred
        Assert.Equal(8, p.Bar.Width);
        Assert.Equal(p.Window.Right, p.Bar.Right);   // the bar is on the edge side
    }

    [Fact]
    public void Bottom_handle_stays_above_the_taskbar_and_on_its_monitor()
    {
        var p = HandleGeometry.Place(EdgeSide.Bottom, External, 50, 30, 14, 4, 3);
        Assert.Equal(-200 + 1040 - 3 - 14, p.Window.Y);
        Assert.True(p.Window.X >= External.Bounds.X && p.Window.Right <= External.Bounds.Right);
        Assert.Equal(576, p.Window.Width);
    }

    [Fact]
    public void Ends_are_clamped_and_short_handles_keep_a_minimum()
    {
        var top = HandleGeometry.Place(EdgeSide.Left, Laptop, 0, 30, 14, 4, 0);
        Assert.Equal(0, top.Window.Y);
        var bottom = HandleGeometry.Place(EdgeSide.Left, Laptop, 100, 30, 14, 4, 0);
        Assert.Equal(1728, bottom.Window.Bottom);
        var tiny = HandleGeometry.Place(EdgeSide.Top, External, 50, 1, 14, 4, 0);
        Assert.Equal(40, tiny.Window.Width);
    }

    [Fact]
    public void Targets_and_inner_edges()
    {
        var mons = new[] { Laptop, External };
        Assert.Single(HandleGeometry.Targets(mons, "primary"));
        Assert.Equal(2, HandleGeometry.Targets(mons, "all").Count);
        Assert.Same(External, HandleGeometry.Targets(mons, @"\\.\display2")[0]);
        Assert.Same(Laptop, HandleGeometry.Targets(mons, @"\\.\DISPLAY9")[0]); // unplugged: primary
        Assert.True(HandleGeometry.IsInnerEdge(mons, Laptop, EdgeSide.Right));
        Assert.False(HandleGeometry.IsInnerEdge(mons, Laptop, EdgeSide.Left));
        Assert.True(HandleGeometry.IsInnerEdge(mons, External, EdgeSide.Left));
        Assert.Same(External, HandleGeometry.MonitorAt(mons, 3000, 0));
        Assert.Same(External, HandleGeometry.MonitorAt(mons, 5000, 0)); // nearest
        var (x, y) = HandleGeometry.ToDip(Laptop, 1440, 900);
        Assert.Equal((720.0, 450.0), (x, y));
    }

    [Fact]
    public void Overlapping_handles_are_reported()
    {
        var a = HandleGeometry.Place(EdgeSide.Right, Laptop, 50, 30, 14, 4, 3).Window;
        var b = HandleGeometry.Place(EdgeSide.Right, Laptop, 60, 30, 14, 4, 3).Window;
        var c = HandleGeometry.Place(EdgeSide.Right, Laptop, 10, 10, 14, 4, 3).Window;
        Assert.Equal(new[] { (0, 1) }, HandleGeometry.Overlaps(new[] { a, b, c }));
    }
}

public class EdgesRadialTests
{
    static readonly DRect Screen = new(0, 0, 1440, 900);

    [Fact]
    public void Full_ring_in_the_middle_starts_at_the_top()
    {
        var plan = RadialLayout.Plan(8, 720, 450, 120, 30, Screen);
        Assert.True(plan.FullCircle);
        Assert.Equal(8, plan.Slots.Count);
        Assert.Equal(-90, plan.Slots[0].AngleDeg, 6);
        Assert.Equal(720, plan.Slots[0].X, 6);
        Assert.Equal(330, plan.Slots[0].Y, 6);
    }

    [Theory]
    [InlineData(5, 450)]     // left edge
    [InlineData(1435, 450)]  // right edge
    [InlineData(720, 3)]     // top edge
    [InlineData(4, 4)]       // top-left corner
    [InlineData(1436, 896)]  // bottom-right corner
    public void Near_edges_every_slice_stays_on_screen(double x, double y)
    {
        foreach (int n in new[] { 6, 7, 8 })
        {
            var plan = RadialLayout.Plan(n, x, y, 120, 30, Screen);
            Assert.Equal(n, plan.Slots.Count);
            foreach (var s in plan.Slots)
            {
                Assert.InRange(s.X, 30, 1410);
                Assert.InRange(s.Y, 30, 870);
            }
            // Slices don't pile up on each other.
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    Assert.True(Math.Sqrt(Math.Pow(plan.Slots[i].X - plan.Slots[j].X, 2) + Math.Pow(plan.Slots[i].Y - plan.Slots[j].Y, 2)) > 30);
        }
    }

    [Fact]
    public void At_an_edge_the_ring_stays_around_the_finger_as_an_arc()
    {
        var plan = RadialLayout.Plan(6, 5, 450, 120, 30, Screen);
        // Turned to the free side, centred on the finger (only a corner or a tiny screen moves it).
        Assert.False(plan.FullCircle);
        Assert.Equal(5, plan.CenterX);
        Assert.All(plan.Slots, s => Assert.True(s.X > 5));
    }

    [Fact]
    public void Hit_testing_picks_the_nearest_slice_and_respects_the_dead_zone()
    {
        var plan = RadialLayout.Plan(8, 720, 450, 120, 30, Screen);
        Assert.Equal(-1, RadialLayout.HitTest(plan, 725, 455, deadZone: 40));
        Assert.Equal(0, RadialLayout.HitTest(plan, 720, 300, 40));    // straight up
        Assert.Equal(2, RadialLayout.HitTest(plan, 900, 452, 40));    // right
        Assert.Equal(4, RadialLayout.HitTest(plan, 718, 600, 40));    // down
        Assert.Equal(6, RadialLayout.HitTest(plan, 500, 450, 40));    // left
        Assert.Equal(1, RadialLayout.HitTest(plan, 800, 370, 40));    // up-right
        Assert.Equal(-1, RadialLayout.HitTest(plan, 720, 100, 40, maxDistance: 200));
        // Every slot centre hits its own slot.
        foreach (var s in plan.Slots) Assert.Equal(s.Index, RadialLayout.HitTest(plan, s.X, s.Y, 40));
    }

    [Fact]
    public void Partial_rings_reject_angles_outside_the_arc()
    {
        var plan = RadialLayout.Plan(6, 5, 450, 120, 30, Screen);
        foreach (var s in plan.Slots) Assert.Equal(s.Index, RadialLayout.HitTest(plan, s.X, s.Y, 30));
        Assert.Equal(-1, RadialLayout.HitTest(plan, -200, 450, 30)); // pointing off-screen, behind the arc
    }

    [Fact]
    public void Sub_rings_centre_on_the_parent_and_turn_away_from_edges()
    {
        var mid = RadialLayout.PlanSubRing(3, 720, 450, 0, 200, 30, 26, Screen);
        Assert.Equal(0, mid.Slots[1].AngleDeg, 6);
        // Parent pointing up at the top edge: the children swing round to stay on screen.
        var top = RadialLayout.PlanSubRing(5, 720, 200, -90, 200, 32, 26, Screen);
        Assert.All(top.Slots, s => Assert.InRange(s.Y, 34, 866));
    }

    [Fact]
    public void Angle_difference_wraps()
    {
        Assert.Equal(20, RadialLayout.AngleDiff(170, -170), 6);
        Assert.Equal(0, RadialLayout.AngleDiff(-180, 180), 6);
    }
}

public class EdgesAssistTests
{
    static readonly DRect Work = new(0, 0, 1440, 860);

    [Fact]
    public void Snaps_to_the_nearest_side_and_round_trips()
    {
        var s = AssistPlacement.Snap(1300, 400, 58, Work);
        Assert.Equal(EdgeSide.Right, s.Side);
        var (x, y) = AssistPlacement.Position(s, 58, Work, 8);
        Assert.Equal(1440 - 8 - 58, x);
        Assert.InRange(y + 29, 395, 405);
        Assert.Equal(EdgeSide.Left, AssistPlacement.Snap(100, 400, 58, Work).Side);
        Assert.Equal(EdgeSide.Top, AssistPlacement.Snap(700, 20, 58, Work).Side);
        Assert.Equal(EdgeSide.Bottom, AssistPlacement.Snap(700, 845, 58, Work).Side);
    }

    [Fact]
    public void Steps_out_of_the_carets_way()
    {
        var spot = new AssistSpot { Side = EdgeSide.Right, Along = 0.5 };
        var (x, y) = AssistPlacement.Position(spot, 58, Work, 8);
        var caret = new DRect(x + 10, y + 20, 2, 20);
        var moved = AssistPlacement.AvoidCaret(spot, 58, Work, 8, caret);
        Assert.NotEqual(0.5, moved.Along);
        var (_, ny) = AssistPlacement.Position(moved, 58, Work, 8);
        Assert.False(new DRect(x, ny, 58, 58).Intersects(caret.Inflate(36)));
        // Far away caret, or none: stays put.
        Assert.Equal(0.5, AssistPlacement.AvoidCaret(spot, 58, Work, 8, new DRect(100, 100, 2, 20)).Along);
        Assert.Equal(0.5, AssistPlacement.AvoidCaret(spot, 58, Work, 8, null).Along);
    }

    [Theory]
    [InlineData("Ctrl+Alt+Space", 3u, 0x20u, "Ctrl+Alt+Space")]
    [InlineData("win + shift + f5", 12u, 0x74u, "Shift+Win+F5")]
    [InlineData("Alt+O", 1u, (uint)'O', "Alt+O")]
    public void Hotkeys_parse_and_print(string text, uint mods, uint key, string printed)
    {
        var h = Hotkey.Parse(text);
        Assert.NotNull(h);
        Assert.Equal(mods, h!.Value.Modifiers);
        Assert.Equal(key, h.Value.Key);
        Assert.Equal(printed, h.Value.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Off")]
    [InlineData("O")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+Banana")]
    public void Bad_hotkeys_are_off(string text) => Assert.Null(Hotkey.Parse(text));

    [Fact]
    public void Action_search_ranks_name_starts_first()
    {
        Assert.True(ActionSearch.Score("vol", "Volume up", "Media", "media.volup") > ActionSearch.Score("vol", "Mute volume", "Media", "media.mute"));
        Assert.Equal(-1, ActionSearch.Score("zebra", "Volume up", "Media", "media.volup"));
        Assert.True(ActionSearch.Score("media", "Play or pause", "Media", "media.playpause") > 0);
        Assert.True(ActionSearch.Score("task view", "Task View", "Windows", "sys.taskview") > 0);
    }
}

public class EdgesConfigTests
{
    [Fact]
    public void Missing_or_broken_files_give_the_defaults()
    {
        foreach (var json in new[] { null, "", "   ", "{ not json", "null" })
        {
            var c = EdgesConfigStore.Parse(json);
            Assert.Equal(EdgesConfig.CurrentVersion, c.Version);
            Assert.Equal(4, c.Handles.Count); // right, left, top, bottom (3.16)
            Assert.Equal(EdgeActions.Launcher, c.Handles[0].ActionFor(EdgeGesture.SwipeIn));
            Assert.Contains(c.Gestures.Bindings, b => b.Gesture == BuiltInGestures.C && b.Action == "app:calendar");
            Assert.InRange(c.Orbit.Slices.Count, 6, 8);
        }
    }

    [Fact]
    public void Unversioned_partial_files_are_filled_in_and_repaired()
    {
        const string json = """
        {
          // hand-written, no version
          "handles": [
            { "id": "a", "side": "Top", "position": 250, "length": -3, "opacity": 9, "color": "#abc",
              "actions": { "swipein": "sys.start", "Bogus": "x", "Draw": "y", "Tap": "" } },
            { "id": "a", "side": "Left" }
          ],
          "orbit": { "radius": 1000, "hotkey": "ctrl+banana", "slices": [ { "action": "sys.start", "children": ["a","b","c","d","e","f","g","h"] } ] },
          "assist": { "idleOpacity": 0, "spots": { "\\\\.\\DISPLAY1": { "side": "Left", "along": 3 } } },
        }
        """;
        var notes = new List<string>();
        EdgesConfig c;
        try { c = EdgesConfigStore.Parse(json, notes); }
        catch (Exception ex) { throw new Xunit.Sdk.XunitException("threw " + ex); }
        Assert.Equal(EdgesConfig.CurrentVersion, c.Version);
        var h = c.Handles[0];
        Assert.Equal(EdgeSide.Top, h.Side);
        Assert.Equal(100, h.Position);
        Assert.Equal(5, h.Length);
        Assert.Equal(1, h.Opacity);
        Assert.Equal("#AABBCC", h.Color);
        Assert.Equal("sys.start", h.ActionFor(EdgeGesture.SwipeIn));
        Assert.Single(h.Actions); // Bogus, Draw and the empty Tap are gone; "swipein" is renamed
        Assert.NotEqual(c.Handles[0].Id, c.Handles[1].Id);
        Assert.Equal(170, c.Orbit.Radius);
        Assert.Equal("Off", c.Orbit.Hotkey);
        // One slice is too few: the default ring.
        Assert.True(c.Orbit.Slices.Count >= EdgesConfigStore.MinSlices);
        Assert.Equal(0.15, c.Assist.IdleOpacity);
        Assert.Equal(1, c.Assist.Spots[@"\\.\DISPLAY1"].Along);
        Assert.NotEmpty(c.Assist.Actions); // filled in
        Assert.NotEmpty(c.Gestures.Bindings);
    }

    [Fact]
    public void A_users_choices_survive_a_round_trip()
    {
        var c = EdgesConfig.CreateDefault();
        c.Handles.RemoveRange(1, c.Handles.Count - 1);
        c.Handles[0].SetAction(EdgeGesture.Tap, "app:music");
        c.Gestures.Custom.Add(new CustomGesture { Name = "Six", Samples = { CustomGesture.Pack(BuiltInGestures.Arc(0, 0, 50, 50, 0, 300)) } });
        c.Assist.Spots["x"] = new AssistSpot { Side = EdgeSide.Bottom, Along = 0.25 };
        c.Orbit.Hotkey = "Ctrl+Alt+O";
        var back = EdgesConfigStore.Parse(EdgesConfigStore.Serialize(c));
        Assert.Single(back.Handles); // a versioned file with one handle keeps one handle
        Assert.Equal("app:music", back.Handles[0].ActionFor(EdgeGesture.Tap));
        Assert.Single(back.Gestures.Custom);
        Assert.Equal(49, CustomGesture.Unpack(back.Gestures.Custom[0].Samples[0]).Length);
        Assert.Equal(EdgeSide.Bottom, back.Assist.Spots["x"].Side);
        Assert.Equal("Ctrl+Alt+O", back.Orbit.Hotkey);
        Assert.Contains("\"Right\"", EdgesConfigStore.Serialize(c)); // enums are saved by name
    }

    [Fact]
    public void Settings_from_a_newer_version_are_kept()
    {
        const string json = """{ "version": 7, "handles": [ { "id": "r", "actions": { "FutureGesture": "sys.start" } } ], "newThing": { "a": 1 } }""";
        var c = EdgesConfigStore.Parse(json);
        Assert.Equal(7, c.Version);
        Assert.Equal("sys.start", c.Handles[0].Actions["FutureGesture"]);
        var again = EdgesConfigStore.Serialize(c);
        Assert.Contains("newThing", again);
    }

    [Fact]
    public void Defaults_only_use_known_gestures_and_fit_the_limits()
    {
        var c = EdgesConfig.CreateDefault();
        var names = BuiltInGestures.All.Select(g => g.Name).ToHashSet();
        Assert.All(c.Gestures.Bindings, b => Assert.Contains(b.Gesture, names));
        Assert.All(c.Handles, h => Assert.All(h.Actions.Keys, k => Assert.Contains(Enum.Parse<EdgeGesture>(k), SwipeClassifier.Mappable)));
        Assert.InRange(c.Orbit.Slices.Count, EdgesConfigStore.MinSlices, EdgesConfigStore.MaxSlices);
        Assert.All(c.Orbit.Slices, s => Assert.True(s.Children.Count <= EdgesConfigStore.MaxChildren));
        Assert.NotNull(Hotkey.Parse(c.Orbit.Hotkey));
        // Migrating the defaults changes nothing.
        var notes = new List<string>();
        EdgesConfigStore.Migrate(c, notes);
        Assert.Empty(notes);
    }

    [Fact]
    public void Colours_normalise()
    {
        Assert.Equal("#FFFFFF", EdgesConfigStore.NormalizeColor("fff"));
        Assert.Equal("#112233", EdgesConfigStore.NormalizeColor("#80112233"));
        Assert.Null(EdgesConfigStore.NormalizeColor("red"));
        Assert.Null(EdgesConfigStore.NormalizeColor("#12345"));
    }
}

public class EdgesAssistV2Tests
{
    [Fact]
    public void Assist_is_off_by_default_and_switched_off_once_for_older_settings()
    {
        Assert.False(EdgesConfig.CreateDefault().Assist.Enabled);
        Assert.False(EdgesConfigStore.Parse(null).Assist.Enabled);
        // A version-1 file (Assist was on by default then; can't tell if it was chosen): off.
        var old = EdgesConfigStore.Parse("""{ "version": 1, "assist": { "enabled": true, "size": 60 } }""");
        Assert.False(old.Assist.Enabled);
        Assert.Equal(60, old.Assist.Size);
        Assert.Equal(EdgesConfig.CurrentVersion, old.Version);
        // Unversioned too.
        Assert.False(EdgesConfigStore.Parse("""{ "assist": { "enabled": true } }""").Assist.Enabled);
        // Turned on after the migration: stays on.
        old.Assist.Enabled = true;
        Assert.True(EdgesConfigStore.Parse(EdgesConfigStore.Serialize(old)).Assist.Enabled);
    }

    [Fact]
    public void Wheel_and_touchpad_scrolls_turn_one_page_per_scroll()
    {
        var p = new AssistPaging();
        // A mouse notch down = next page.
        Assert.Equal(1, p.Wheel(-120, false, 0));
        // A second notch right away is the same scroll: ignored until it pauses.
        Assert.Equal(0, p.Wheel(-120, false, 50));
        Assert.Equal(1, p.Wheel(-120, false, 400));
        // A touchpad: many small deltas, then inertia.
        var t = new AssistPaging();
        int turns = 0;
        double now = 0;
        for (int i = 0; i < 60; i++) { now += 16; turns += t.Wheel(-15, false, now); }
        Assert.Equal(1, turns);
        // Two-finger sideways: right = next, left = previous.
        var h = new AssistPaging();
        Assert.Equal(0, h.Wheel(60, true, 0));
        Assert.Equal(1, h.Wheel(60, true, 16));
        Assert.Equal(-1, h.Wheel(-120, true, 1000));
        // Up = previous.
        Assert.Equal(-1, new AssistPaging().Wheel(120, false, 0));
        Assert.Equal(0, new AssistPaging().Wheel(0, false, 0));
    }

    [Fact]
    public void Touch_swipes_with_one_or_two_fingers_turn_once()
    {
        var p = new AssistPaging();
        p.TouchDown(1, 300, 200);
        Assert.Equal(0, p.TouchMove(1, 280, 202));
        Assert.Equal(1, p.TouchMove(1, 220, 205)); // left: next
        Assert.Equal(0, p.TouchMove(1, 100, 205)); // once per gesture
        Assert.True(p.TouchUp(1));

        // Two fingers swiping right: previous.
        p.TouchDown(1, 100, 100);
        p.TouchDown(2, 100, 200);
        Assert.Equal(0, p.TouchMove(1, 180, 100)); // centre moved only 40
        Assert.Equal(-1, p.TouchMove(2, 180, 200));
        Assert.True(p.Swiping);
        p.TouchUp(1);
        Assert.True(p.TouchUp(2));

        // Up = next; a diagonal = nothing; a tap = nothing (and the tap still goes through).
        p.TouchDown(3, 0, 300);
        Assert.Equal(1, p.TouchMove(3, 5, 200));
        p.TouchUp(3);
        p.TouchDown(4, 0, 0);
        Assert.Equal(0, p.TouchMove(4, 70, 70));
        p.TouchUp(4);
        p.TouchDown(5, 0, 0);
        Assert.False(p.TouchUp(5));

        Assert.Equal(0, AssistPaging.Turn(0, -1, 3));
        Assert.Equal(2, AssistPaging.Turn(2, 1, 3));
        Assert.Equal(1, AssistPaging.Turn(0, 1, 3));
        Assert.Equal(0, AssistPaging.Turn(0, 1, 0));
    }
}

public class AssistLayoutTests
{
    static AssistSettings With(params string[][] pages) { var a = new AssistSettings { Pages = pages.Select(p => p.ToList()).ToList() }; AssistLayout.Normalize(a); return a; }
    static string[] Keys(int n, string prefix = "k") => Enumerable.Range(0, n).Select(i => prefix + i).ToArray();

    [Fact]
    public void OldFlatSettings_BecomePages_OneOfNine_ElseEights()
    {
        var a = new AssistSettings { Actions = Keys(9).ToList() };
        AssistLayout.Normalize(a);
        Assert.Single(a.Pages!);
        a = new AssistSettings { Actions = Keys(18).Concat(new[] { "", " " }).ToList() };
        AssistLayout.Normalize(a);
        Assert.Equal(new[] { 8, 8, 2 }, a.Pages!.Select(p => p.Count));
        Assert.Equal(Keys(18), a.Actions);
        // The defaults, as before.
        var d = EdgesConfig.CreateDefault().Assist;
        Assert.Equal(EdgesConfig.DefaultAssistActions, d.Actions);
        Assert.Equal(3, d.Pages!.Count);
    }

    [Fact]
    public void ParsedOldFile_GetsPages_AndPagesRoundTrip()
    {
        var c = EdgesConfigStore.Parse("""{ "version": 2, "assist": { "actions": ["sys.start", "", "sys.lock"] } }""");
        Assert.Equal(new[] { "sys.start", "sys.lock" }, c.Assist.Pages!.Single());
        AssistLayout.AddPage(c.Assist);
        AssistLayout.Add(c.Assist, 1, "media.mute");
        var back = EdgesConfigStore.Parse(EdgesConfigStore.Serialize(c));
        Assert.Equal(2, back.Assist.Pages!.Count);
        Assert.Equal(new[] { "media.mute" }, back.Assist.Pages[1]);
        Assert.Equal(new[] { "sys.start", "sys.lock", "media.mute" }, back.Assist.Actions);
    }

    [Fact]
    public void AddingAPage_MovesTheNinthOn_BecauseMoreTakesItsCell()
    {
        var a = With(Keys(9));
        Assert.False(AssistLayout.HasRoom(a, 0));
        Assert.True(AssistLayout.AddPage(a));
        Assert.Equal(8, a.Pages![0].Count);
        Assert.Equal(new[] { "k8" }, a.Pages[1]);
    }

    [Fact]
    public void FullPage_RefusesMore_AndRepeatsOnAPageAreRefused()
    {
        var a = With(Keys(8), new[] { "x" });
        Assert.False(AssistLayout.Add(a, 0, "y"));
        Assert.False(AssistLayout.Add(a, 1, "x"));
        Assert.True(AssistLayout.Add(a, 1, "k0")); // the same action may be on another page
        Assert.False(AssistLayout.MoveToPage(a, 1, 0, 0)); // page 1 is full
        Assert.True(AssistLayout.Remove(a, 0, 0));
        Assert.True(AssistLayout.MoveToPage(a, 1, 0, 0));
        Assert.Equal("x", a.Pages![0].Last());
    }

    [Fact]
    public void Reorder_Replace_AndPages()
    {
        var a = With(new[] { "a", "b", "c" }, new[] { "d" });
        Assert.True(AssistLayout.Move(a, 0, 0, 2));
        Assert.Equal(new[] { "b", "c", "a" }, a.Pages![0]);
        Assert.False(AssistLayout.Replace(a, 0, 0, "a")); // already on the page
        Assert.True(AssistLayout.Replace(a, 0, 0, "z"));
        Assert.True(AssistLayout.MovePage(a, 1, 0));
        Assert.Equal(new[] { "d" }, a.Pages[0]);
        Assert.True(AssistLayout.RemovePage(a, 0));
        Assert.Single(a.Pages);
        Assert.True(AssistLayout.RemovePage(a, 0)); // the last page is emptied, not removed
        Assert.Single(a.Pages);
        Assert.Empty(a.Pages[0]);
        Assert.Empty(a.Actions);
        AssistLayout.Reset(a);
        Assert.Equal(EdgesConfig.DefaultAssistActions, a.Actions);
    }

    [Fact]
    public void Limits_AndWhatTheMenuShows()
    {
        var a = new AssistSettings();
        for (int i = 0; i < 10; i++) AssistLayout.AddPage(a);
        Assert.Equal(AssistLayout.MaxPages, a.Pages!.Count);
        // A page over its room passes the rest on; nothing past the last page.
        var b = With(Keys(60));
        Assert.Equal(AssistLayout.MaxPages, b.Pages!.Count);
        Assert.All(b.Pages, p => Assert.Equal(8, p.Count));
        // The menu skips empty pages, and one page left shows nine.
        var c = With(Keys(8), Array.Empty<string>(), new[] { "x" });
        Assert.Equal(new[] { 8, 1 }, AssistLayout.Visible(c).Select(p => p.Count));
        var d = With(Keys(9));
        Assert.Equal(9, AssistLayout.Visible(d).Single().Count);
    }
}
