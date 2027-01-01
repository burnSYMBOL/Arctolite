using Arctolite.Core.Apps.Edges;

namespace Arctolite.Tests;

/// <summary>3.16 Edges: defaults, the one-time migration, continuous slides, classification and visibility.</summary>
public class EdgesV3Tests
{
    // ───────── defaults ─────────

    [Fact]
    public void New_users_get_invisible_full_length_handles_and_gestures_off()
    {
        var c = EdgesConfig.CreateDefault();
        Assert.False(c.Gestures.Enabled);
        Assert.False(c.HideWhileLauncherOpen);
        Assert.Equal(new[] { "right", "left", "top", "bottom" }, c.Handles.Select(h => h.Id));
        foreach (var h in c.Handles)
        {
            Assert.Equal(100, h.Length);
            Assert.Equal(8.5, h.Thickness);
            Assert.Equal(27, h.TouchWidth);
            Assert.Equal(0, h.Opacity);
            Assert.False(h.AutoHideFullScreen);
            Assert.False(c.DrawingOn(h)); // gestures off → no drawing from any handle
        }
        Assert.True(c.Handles.Single(h => h.Id == "top").TouchOnly);
        Assert.True(c.Handles.Single(h => h.Id == "bottom").TouchOnly);
        // Invisible, full-height side strips let the mouse through too (scroll bars and window edges stay usable).
        Assert.True(c.Handles.Single(h => h.Id == "right").TouchOnly);
        Assert.True(c.Handles.Single(h => h.Id == "left").TouchOnly);
    }

    [Fact]
    public void Right_and_left_handles_do_what_was_asked()
    {
        var r = EdgesConfig.DefaultRight();
        Assert.Equal(EdgeActions.Launcher, r.ActionFor(EdgeGesture.SwipeIn));
        Assert.Equal(EdgeActions.Start, r.ActionFor(EdgeGesture.SwipeInHold));
        Assert.Equal(EdgeActions.ArctoliteTaskView, r.ActionFor(EdgeGesture.LongSwipe));
        Assert.Equal(EdgeActions.VolumeUp, r.ActionFor(EdgeGesture.SlideUp));
        Assert.Equal(EdgeActions.VolumeDown, r.ActionFor(EdgeGesture.SlideDown));
        Assert.Equal(EdgeActions.Orbit, r.ActionFor(EdgeGesture.Hold));
        Assert.Null(r.ActionFor(EdgeGesture.TwoFingerSwipe));

        var l = EdgesConfig.DefaultLeft();
        Assert.Equal(EdgeActions.AIIsland, l.ActionFor(EdgeGesture.Tap));
        Assert.Null(l.ActionFor(EdgeGesture.DoubleTap));
        Assert.Equal(EdgeActions.Brighter, l.ActionFor(EdgeGesture.SlideUp));
        Assert.Equal(EdgeActions.Dimmer, l.ActionFor(EdgeGesture.SlideDown));
        Assert.Null(l.ActionFor(EdgeGesture.TwoFingerSwipe));
        Assert.Equal(EdgeActions.Orbit, l.ActionFor(EdgeGesture.Hold));

        Assert.Equal(EdgeActions.Center, EdgesConfig.DefaultTop().ActionFor(EdgeGesture.SwipeIn));
        Assert.Equal(EdgeActions.Center, EdgesConfig.DefaultTop().ActionFor(EdgeGesture.LongSwipe));
        Assert.Equal(EdgeActions.ArctoliteTaskView, EdgesConfig.DefaultBottom().ActionFor(EdgeGesture.SwipeIn));
        Assert.Null(EdgesConfig.DefaultBottom().ActionFor(EdgeGesture.Tap)); // taps pass through to the app
    }

    [Fact]
    public void Orbit_ring_has_task_manager_task_view_and_ctrl_alt_del()
    {
        var o = EdgesConfig.DefaultOrbit().Select(s => s.Action).ToList();
        Assert.Contains(EdgeActions.TaskManager, o);
        Assert.Contains(EdgeActions.ArctoliteTaskView, o);
        Assert.Contains(EdgeActions.CtrlAltDel, o);
        Assert.DoesNotContain(EdgeActions.PlayPause, o);
        Assert.DoesNotContain(EdgeActions.Snip, o);
        Assert.DoesNotContain(EdgeActions.Center, o);
    }

    // ───────── migration ─────────

    const string V2File = """
    {
      "version": 2,
      "hideWhileLauncherOpen": true,
      "handles": [
        { "id": "right", "side": "Right", "length": 26, "thickness": 4, "touchWidth": 14, "opacity": 0.35, "autoHideFullScreen": true,
          "actions": { "SwipeIn": "keyboard.show", "SwipeInHold": "dictation.toggle", "LongSwipe": "edges.gesturepad", "SlideUp": "media.volup",
                       "SlideDown": "media.voldown", "DoubleTap": "capture.snip", "Hold": "edges.orbit", "TwoFingerSwipe": "app:music" } },
        { "id": "left", "side": "Left", "opacity": 0.35,
          "actions": { "SwipeIn": "sys.back", "SwipeInHold": "sys.prevapp", "LongSwipe": "sys.taskview", "SlideUp": "display.brighter",
                       "SlideDown": "display.dimmer", "DoubleTap": "sys.desktop", "Hold": "edges.orbit", "TwoFingerSwipe": "arctolite.launcher" } },
        { "id": "mine", "side": "Right", "opacity": 0.6, "length": 30 }
      ],
      "gestures": { "enabled": true },
      "orbit": { "slices": [ { "action": "sys.start" }, { "action": "sys.taskview" }, { "action": "keyboard.show", "children": ["dictation.toggle"] },
                             { "action": "capture.snip" }, { "action": "media.playpause", "children": ["media.next"] }, { "action": "arctolite.center" },
                             { "action": "sys.desktop" }, { "action": "arctolite.launcher" } ] }
    }
    """;

    [Fact]
    public void Older_settings_move_to_the_new_defaults_once_keeping_custom_choices()
    {
        var notes = new List<string>();
        var c = EdgesConfigStore.Parse(V2File, notes);
        Assert.Equal(EdgesConfig.CurrentVersion, c.Version);
        Assert.False(c.Gestures.Enabled);
        Assert.False(c.HideWhileLauncherOpen);

        var r = c.Handles.Single(h => h.Id == "right");
        Assert.Equal((100, 8.5, 27, 0.0, false), (r.Length, r.Thickness, r.TouchWidth, r.Opacity, r.AutoHideFullScreen));
        Assert.Equal(EdgeActions.Launcher, r.ActionFor(EdgeGesture.SwipeIn));     // was the old default
        Assert.Equal(EdgeActions.Start, r.ActionFor(EdgeGesture.SwipeInHold));
        Assert.Equal(EdgeActions.ArctoliteTaskView, r.ActionFor(EdgeGesture.LongSwipe));
        Assert.Null(r.ActionFor(EdgeGesture.DoubleTap));                           // old default → nothing
        Assert.Equal("app:music", r.ActionFor(EdgeGesture.TwoFingerSwipe));        // the user's own choice stays

        var l = c.Handles.Single(h => h.Id == "left");
        Assert.Equal(EdgeActions.AIIsland, l.ActionFor(EdgeGesture.Tap));
        Assert.Null(l.ActionFor(EdgeGesture.DoubleTap));
        Assert.Null(l.ActionFor(EdgeGesture.TwoFingerSwipe));
        Assert.Equal(EdgeActions.Back, l.ActionFor(EdgeGesture.SwipeIn));

        var mine = c.Handles.Single(h => h.Id == "mine");
        Assert.Equal(0.6, mine.Opacity); // a handle the user added keeps its look
        Assert.Equal(30, mine.Length);

        Assert.Contains(c.Handles, h => h.Id == "top" && h.Side == EdgeSide.Top);
        Assert.Contains(c.Handles, h => h.Id == "bottom" && h.Side == EdgeSide.Bottom);

        var ring = c.Orbit.Slices.Select(s => s.Action).ToList();
        Assert.Equal(EdgesConfig.DefaultOrbit().Select(s => s.Action), ring);
        Assert.Equal(new[] { EdgeActions.Dictation }, c.Orbit.Slices[2].Children); // untouched slices keep their children
    }

    [Fact]
    public void Changes_made_after_the_migration_are_kept()
    {
        var c = EdgesConfigStore.Parse(V2File);
        c.Gestures.Enabled = true;
        c.HideWhileLauncherOpen = true;
        c.Handles[0].Opacity = 0.4;
        c.Handles[0].SetAction(EdgeGesture.SwipeIn, EdgeActions.Keyboard);
        c.Handles.RemoveAll(h => h.Id == "top");
        c.Orbit.Slices[3].Action = EdgeActions.Snip;
        var again = EdgesConfigStore.Parse(EdgesConfigStore.Serialize(c));
        Assert.True(again.Gestures.Enabled);
        Assert.True(again.HideWhileLauncherOpen);
        Assert.Equal(0.4, again.Handles[0].Opacity);
        Assert.Equal(EdgeActions.Keyboard, again.Handles[0].ActionFor(EdgeGesture.SwipeIn));
        Assert.DoesNotContain(again.Handles, h => h.Id == "top"); // removed on purpose: not added back
        Assert.Equal(EdgeActions.Snip, again.Orbit.Slices[3].Action);
    }

    [Fact]
    public void Migration_keeps_a_handle_look_the_user_changed()
    {
        const string json = """
        { "version": 2, "handles": [
          { "id": "right", "side": "Right", "length": 40, "thickness": 6, "touchWidth": 20, "opacity": 0.8 },
          { "id": "left", "side": "Left", "length": 26, "thickness": 4, "touchWidth": 14, "opacity": 0.35 } ] }
        """;
        var c = EdgesConfigStore.Parse(json);
        var r = c.Handles.Single(h => h.Id == "right");
        Assert.Equal((40, 6, 20, 0.8), (r.Length, r.Thickness, r.TouchWidth, r.Opacity));
        Assert.False(r.TouchOnly); // still visible: the mouse keeps working on it
        var l = c.Handles.Single(h => h.Id == "left");
        Assert.Equal((100, 8.5, 27, 0.0), (l.Length, l.Thickness, l.TouchWidth, l.Opacity));
        Assert.True(l.TouchOnly);
    }

    [Fact]
    public void File_version_tells_when_a_migrated_file_must_be_written_back()
    {
        Assert.Equal(2, EdgesConfigStore.FileVersion("""{ "Version": 2 }"""));
        Assert.Equal(3, EdgesConfigStore.FileVersion("""{ "version": 3, "handles": [] }"""));
        Assert.Equal(0, EdgesConfigStore.FileVersion("""{ "handles": [] }"""));
        Assert.Equal(-1, EdgesConfigStore.FileVersion("not json"));
        Assert.Equal(-1, EdgesConfigStore.FileVersion(null));
        // Once written back, a second start doesn't migrate again (a choice made since stays).
        var c = EdgesConfigStore.Parse(V2File);
        c.Gestures.Enabled = true;
        var text = EdgesConfigStore.Serialize(c);
        Assert.Equal(EdgesConfig.CurrentVersion, EdgesConfigStore.FileVersion(text));
        Assert.True(EdgesConfigStore.Parse(text).Gestures.Enabled);
    }

    [Fact]
    public void A_customised_orbit_ring_is_left_alone()
    {
        const string json = """{ "version": 2, "orbit": { "slices": [ { "action": "media.playpause" }, { "action": "capture.snip" }, { "action": "app:music" } ] } }""";
        var c = EdgesConfigStore.Parse(json);
        Assert.Equal(new[] { EdgeActions.PlayPause, EdgeActions.Snip, "app:music" }, c.Orbit.Slices.Select(s => s.Action));
    }

    [Fact]
    public void Opacity_can_be_zero()
    {
        var c = EdgesConfigStore.Parse("""{ "version": 3, "handles": [ { "id": "a", "opacity": 0 }, { "id": "b", "opacity": -1 } ] }""");
        Assert.Equal(0, c.Handles[0].Opacity);
        Assert.Equal(0, c.Handles[1].Opacity);
    }

    [Fact]
    public void Gestures_off_turns_off_drawing_from_every_handle()
    {
        var c = EdgesConfig.CreateDefault();
        var h = c.Handles[0];
        h.DrawGestures = true;
        c.Gestures.Enabled = false;
        Assert.False(c.DrawingOn(h));
        c.Gestures.Enabled = true;
        Assert.True(c.DrawingOn(h));
        h.DrawGestures = false;
        Assert.False(c.DrawingOn(h));
    }

    // ───────── classification: slide along vs swipe in vs hold ─────────

    static List<SwipeSample> Line(double x0, double y0, double x1, double y1, int n = 12, double ms = 240)
    {
        var list = new List<SwipeSample>();
        for (int i = 0; i <= n; i++) list.Add(new SwipeSample(x0 + (x1 - x0) * i / n, y0 + (y1 - y0) * i / n, ms * i / n));
        return list;
    }

    [Fact]
    public void Right_edge_gestures_are_told_apart()
    {
        var t = SwipeThresholds.Default.ForScreen(1920);
        // Swipe in (leftwards from the right edge).
        Assert.Equal(EdgeGesture.SwipeIn, SwipeClassifier.Classify(Line(1900, 500, 1820, 505), EdgeSide.Right, 1, 240, t, drawing: false).Gesture);
        // Long swipe in.
        Assert.Equal(EdgeGesture.LongSwipe, SwipeClassifier.Classify(Line(1900, 500, 1200, 520), EdgeSide.Right, 1, 240, t, drawing: false).Gesture);
        // Swipe in and keep still.
        var hold = Line(1900, 500, 1820, 505);
        hold.Add(new SwipeSample(1820, 505, 900));
        Assert.Equal(EdgeGesture.SwipeInHold, SwipeClassifier.Classify(hold, EdgeSide.Right, 1, 900, t, drawing: false).Gesture);
        // Slide up and down along the edge.
        Assert.Equal(EdgeGesture.SlideUp, SwipeClassifier.Classify(Line(1905, 700, 1900, 300), EdgeSide.Right, 1, 240, t, drawing: false).Gesture);
        Assert.Equal(EdgeGesture.SlideDown, SwipeClassifier.Classify(Line(1905, 300, 1902, 800), EdgeSide.Right, 1, 240, t, drawing: false).Gesture);
        // Touch and hold.
        var still = new List<SwipeSample> { new(1905, 500, 0), new(1906, 501, 300), new(1905, 500, 600) };
        Assert.Equal(EdgeGesture.Hold, SwipeClassifier.Classify(still, EdgeSide.Right, 1, 600, t).Gesture);
        // Two fingers.
        Assert.Equal(EdgeGesture.TwoFingerSwipe, SwipeClassifier.Classify(Line(1900, 500, 1800, 500), EdgeSide.Right, 2, 240, t).Gesture);
    }

    [Fact]
    public void Top_and_bottom_bands_see_swipes_down_and_up()
    {
        Assert.Equal(EdgeGesture.SwipeIn, SwipeClassifier.Classify(Line(900, 5, 905, 90), EdgeSide.Top, 1, 240, drawing: false).Gesture);
        Assert.Equal(EdgeGesture.SwipeIn, SwipeClassifier.Classify(Line(900, 1040, 900, 960), EdgeSide.Bottom, 1, 240, drawing: false).Gesture);
        // Sideways along the top band is a slide, not Arctolite Center.
        Assert.NotEqual(EdgeGesture.SwipeIn, SwipeClassifier.Classify(Line(900, 5, 1100, 10), EdgeSide.Top, 1, 240, drawing: false).Gesture);
    }

    // ───────── continuous level mapping ─────────

    [Fact]
    public void One_slide_covers_0_to_100_from_wherever_it_starts()
    {
        // A 1000-DIP side edge, finger down in the middle at 0 %: all the way up is 100 %.
        var s = new LevelSlide(0, 1000, 500, 0);
        Assert.Equal(0, s.LevelAt(500));
        Assert.Equal(50, s.LevelAt(250));
        Assert.Equal(100, s.LevelAt(0));
        Assert.Equal(0, s.LevelAt(900)); // already at 0: going down stays 0
        // Finger down near the bottom at 100 %: all the way down… it's already at the end: going up stays 100, down drops.
        var t = new LevelSlide(0, 1000, 200, 100);
        Assert.Equal(100, t.LevelAt(0));
        Assert.Equal(0, t.LevelAt(1000));
        Assert.Equal(50, t.LevelAt(600));
    }

    [Fact]
    public void Level_is_relative_to_the_start_and_returns_when_sliding_back()
    {
        var s = new LevelSlide(0, 1000, 600, 40);
        Assert.Equal(40, s.LevelAt(600));
        int up = s.LevelAt(300);
        Assert.InRange(up, 41, 99);
        Assert.Equal(40, s.LevelAt(600)); // back where it began
        Assert.True(s.LevelAt(800) < 40);
        // Monotonic along the edge.
        int prev = 101;
        for (double a = 0; a <= 1000; a += 25) { int v = s.LevelAt(a); Assert.True(v <= prev); prev = v; }
    }

    [Fact]
    public void Starting_at_the_very_end_still_leaves_room()
    {
        // Finger down at the very top, level 20: there's no room up, so the minimum room applies.
        var s = new LevelSlide(0, 1000, 0, 20);
        Assert.Equal(20, s.LevelAt(0));
        Assert.Equal(0, s.LevelAt(1000));
        Assert.Equal(20, s.LevelAt(-50)); // clamped (can't go above the edge anyway): nothing breaks
        var inv = new LevelSlide(0, 1000, 500, 50, increaseTowardsStart: false);
        Assert.Equal(100, inv.LevelAt(1000));
        Assert.Equal(0, inv.LevelAt(0));
        Assert.Equal(50, new LevelSlide(0, 1000, 500, double.NaN).LevelAt(500));
    }

    [Fact]
    public void Which_slides_are_continuous()
    {
        Assert.Equal((LevelKind.Volume, false), LevelSlide.KindFor(EdgeActions.VolumeUp, EdgeActions.VolumeDown));
        Assert.Equal((LevelKind.Brightness, false), LevelSlide.KindFor(EdgeActions.Brighter, EdgeActions.Dimmer));
        Assert.Equal((LevelKind.Volume, true), LevelSlide.KindFor(EdgeActions.VolumeDown, EdgeActions.VolumeUp));
        Assert.Equal((LevelKind.Volume, false), LevelSlide.KindFor(null, EdgeActions.VolumeDown));
        Assert.Equal((LevelKind.None, false), LevelSlide.KindFor(EdgeActions.VolumeUp, EdgeActions.Dimmer));
        Assert.Equal((LevelKind.None, false), LevelSlide.KindFor(EdgeActions.Next, EdgeActions.Previous));
    }

    // ───────── visibility ─────────

    [Fact]
    public void Handles_stay_over_the_launcher_and_only_step_aside_for_exclusive_games_when_asked()
    {
        // Launcher on screen, default settings: shown.
        Assert.False(EdgeVisibility.HandleHidden(false, true, hideWhileLauncherOpen: false, launcherVisible: true, autoHideFullScreen: false, exclusiveFullScreenHere: false));
        // Exclusive game, default (no auto-hide): shown.
        Assert.False(EdgeVisibility.HandleHidden(false, true, false, false, false, true));
        // Asked to step aside for games: hidden in one.
        Assert.True(EdgeVisibility.HandleHidden(false, true, false, false, true, true));
        // Asked to hide while the launcher is open.
        Assert.True(EdgeVisibility.HandleHidden(false, true, true, true, false, false));
        Assert.True(EdgeVisibility.HandleHidden(true, true, false, false, false, false));
        Assert.True(EdgeVisibility.HandleHidden(false, false, false, false, false, false));
    }

    [Fact]
    public void Edges_bands_take_over_the_launchers_top_and_bottom_panels()
    {
        var c = EdgesConfig.CreateDefault();
        Assert.True(EdgeVisibility.EdgesOwnsSide(c, true, EdgeSide.Top));
        Assert.True(EdgeVisibility.EdgesOwnsSide(c, true, EdgeSide.Bottom));
        Assert.False(EdgeVisibility.EdgesOwnsSide(c, false, EdgeSide.Top)); // Edges not running: the classic tab stays
        c.Handles.Single(h => h.Id == "top").Enabled = false;
        Assert.False(EdgeVisibility.EdgesOwnsSide(c, true, EdgeSide.Top));
        c.Enabled = false;
        Assert.False(EdgeVisibility.EdgesOwnsSide(c, true, EdgeSide.Bottom));
    }

    [Fact]
    public void Full_length_handles_cover_the_whole_work_area_edge()
    {
        var mon = new MonitorInfo("d", new PxRect(0, 0, 1920, 1080), new PxRect(0, 0, 1920, 1032), 1.0, true);
        var r = EdgesConfig.DefaultRight();
        var p = HandleGeometry.Place(r.Side, mon, r.Position, r.Length, r.TouchWidth, r.Thickness, r.Inset);
        Assert.Equal(0, p.Window.Y);
        Assert.Equal(1032, p.Window.Height);
        Assert.Equal(27, p.Window.Width);
        var b = EdgesConfig.DefaultBottom();
        var pb = HandleGeometry.Place(b.Side, mon, b.Position, b.Length, b.TouchWidth, b.Thickness, b.Inset);
        Assert.Equal(1920, pb.Window.Width);
        Assert.True(pb.Window.Bottom <= 1032); // above the taskbar
    }
}
