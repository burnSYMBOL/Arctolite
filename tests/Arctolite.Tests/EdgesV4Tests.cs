using Arctolite.Core.Apps.Edges;

namespace Arctolite.Tests;

/// <summary>3.16.1 Edges: interaction opacity (state, timing, migration), the touch-only real-mouse filter and hide reasons.</summary>
public class EdgesV4Tests
{
    // ───────── interaction opacity: defaults and migration ─────────

    [Fact]
    public void New_handles_show_at_15_percent_while_touched()
    {
        var c = EdgesConfig.CreateDefault();
        Assert.True(EdgesConfig.CurrentVersion >= 4);
        Assert.All(c.Handles, h => Assert.Equal(0.15, h.InteractionOpacity));
        Assert.Equal(0.15, new HandleConfig().InteractionOpacity);
    }

    [Fact]
    public void Version_3_settings_get_15_percent_interaction_opacity_once_and_keep_their_resting_opacity()
    {
        var json = """
        { "version": 3, "handles": [
            { "id": "right", "side": "Right", "opacity": 0.4, "length": 50 },
            { "id": "top", "side": "Top", "opacity": 0, "touchOnly": true, "interactionOpacity": 0.9 } ] }
        """;
        var notes = new List<string>();
        var c = EdgesConfigStore.Parse(json, notes);
        Assert.Equal(EdgesConfig.CurrentVersion, c.Version);
        Assert.All(c.Handles, h => Assert.Equal(0.15, h.InteractionOpacity));
        Assert.Equal(0.4, c.Handles[0].Opacity);
        Assert.Equal(50, c.Handles[0].Length);
        Assert.Contains(notes, n => n.Contains("interaction opacity"));

        // Changed afterwards: kept (the migration doesn't run again).
        c.Handles[0].InteractionOpacity = 0.6;
        var again = EdgesConfigStore.Parse(EdgesConfigStore.Serialize(c));
        Assert.Equal(0.6, again.Handles[0].InteractionOpacity);
        Assert.Equal(EdgesConfig.CurrentVersion, EdgesConfigStore.FileVersion(EdgesConfigStore.Serialize(c)));
    }

    [Fact]
    public void Version_2_settings_migrate_through_3_to_4()
    {
        var json = """{ "version": 2, "handles": [ { "id": "right", "side": "Right", "length": 26, "thickness": 4, "touchWidth": 14, "opacity": 0.35 } ] }""";
        var c = EdgesConfigStore.Parse(json);
        var right = c.Handles.Single(h => h.Id == "right");
        Assert.Equal(0, right.Opacity);          // version 3
        Assert.Equal(0.15, right.InteractionOpacity); // version 4
        Assert.All(c.Handles, h => Assert.Equal(0.15, h.InteractionOpacity)); // the added top and bottom bands too
    }

    [Fact]
    public void Unversioned_settings_keep_an_interaction_opacity_they_carry()
    {
        var json = """{ "handles": [ { "id": "a", "side": "Right", "interactionOpacity": 0.7 }, { "id": "b", "side": "Left" } ] }""";
        var c = EdgesConfigStore.Parse(json);
        Assert.Equal(EdgesConfig.CurrentVersion, c.Version);
        Assert.Equal(0.7, c.Handles.Single(h => h.Id == "a").InteractionOpacity);
        Assert.Equal(0.15, c.Handles.Single(h => h.Id == "b").InteractionOpacity);
        // Saved and read again: no second migration.
        var again = EdgesConfigStore.Parse(EdgesConfigStore.Serialize(c));
        Assert.Equal(0.7, again.Handles.Single(h => h.Id == "a").InteractionOpacity);
    }

    [Fact]
    public void Interaction_opacity_out_of_range_is_repaired()
    {
        var json = """{ "version": 4, "handles": [ { "id": "a", "interactionOpacity": 3 }, { "id": "b", "interactionOpacity": -1 } ] }""";
        var c = EdgesConfigStore.Parse(json);
        Assert.Equal(1, c.Handles[0].InteractionOpacity);
        Assert.Equal(0, c.Handles[1].InteractionOpacity);
    }

    // ───────── interaction opacity: what the bar shows ─────────

    [Fact]
    public void Touched_bar_shows_the_interaction_opacity_but_never_dimmer_than_at_rest()
    {
        Assert.Equal(0.15, HandleOpacity.Target(HandlePhase.Touching, 0, 0.15));
        Assert.Equal(0.5, HandleOpacity.Target(HandlePhase.Touching, 0.5, 0.15)); // a visible handle doesn't dim when touched
        Assert.Equal(0, HandleOpacity.Target(HandlePhase.Resting, 0, 0.15));
        Assert.Equal(0.3, HandleOpacity.Target(HandlePhase.Resting, 0.3, 0.9));
        Assert.Equal(0.9, HandleOpacity.Target(HandlePhase.Previewing, 0.3, 0.9));
        Assert.Equal(0.9, HandleOpacity.Target(HandlePhase.Releasing, 0.3, 0.9));
        Assert.False(HandleOpacity.BarNeeded(0, 0));
        Assert.True(HandleOpacity.BarNeeded(0, 0.15));
        Assert.Equal(1, HandleOpacity.Interacting(double.NaN, 7)); // nonsense clamps
    }

    [Fact]
    public void Bar_fades_in_on_touch_holds_and_fades_back_400ms_after_release()
    {
        var s = new HandleOpacityState();
        Assert.Equal(0, s.Target(0, 0.15));
        s.Down();
        Assert.Equal(HandlePhase.Touching, s.Phase);
        Assert.Equal(0.15, s.Target(0, 0.15));
        Assert.False(s.Tick(10_000)); // held for the whole gesture, however long
        s.Up(1000);
        Assert.Equal(HandlePhase.Releasing, s.Phase);
        Assert.Equal(1400, s.SettleAt);
        Assert.False(s.Tick(1399));
        Assert.Equal(0.15, s.Target(0, 0.15));
        Assert.True(s.Tick(1400));
        Assert.Equal(HandlePhase.Resting, s.Phase);
        Assert.Equal(0, s.Target(0, 0.15));
        Assert.Null(s.SettleAt);
    }

    [Fact]
    public void Touching_again_during_the_fade_back_keeps_it_shown()
    {
        var s = new HandleOpacityState();
        s.Down();
        s.Up(0);
        s.Down();
        Assert.False(s.Tick(5000));
        Assert.Equal(HandlePhase.Touching, s.Phase);
    }

    [Fact]
    public void Slider_preview_shows_for_a_moment_and_never_interrupts_a_touch()
    {
        var s = new HandleOpacityState();
        s.Preview(0);
        Assert.Equal(HandlePhase.Previewing, s.Phase);
        Assert.Equal(0.4, s.Target(0, 0.4));
        s.Preview(300); // the slider keeps moving: the preview lasts
        Assert.False(s.Tick(500));
        Assert.True(s.Tick(700));
        Assert.Equal(HandlePhase.Resting, s.Phase);

        s.Down();
        s.Preview(0);
        Assert.Equal(HandlePhase.Touching, s.Phase);
        s.Reset();
        Assert.Equal(HandlePhase.Resting, s.Phase);
    }

    [Fact]
    public void Reduce_motion_makes_the_fades_instant()
    {
        Assert.Equal(HandleOpacity.FadeInMs, HandleOpacity.FadeMs(HandlePhase.Touching, reduceMotion: false, animationsOn: true));
        Assert.Equal(HandleOpacity.FadeOutMs, HandleOpacity.FadeMs(HandlePhase.Resting, false, true));
        Assert.Equal(0, HandleOpacity.FadeMs(HandlePhase.Touching, reduceMotion: true, animationsOn: true));
        Assert.Equal(0, HandleOpacity.FadeMs(HandlePhase.Resting, true, true));
        Assert.Equal(0, HandleOpacity.FadeMs(HandlePhase.Resting, false, animationsOn: false));
        Assert.Equal(400, HandleOpacity.ReleaseHoldMs);
    }

    // ───────── touch-only handles: only a real mouse is let through ─────────

    [Fact]
    public void Made_up_moves_at_a_still_cursor_never_count_as_the_mouse()
    {
        // The home screen's layout changes and the topmost guard make WPF and Windows send moves at the resting cursor.
        var m = new TouchOnlyMouse();
        for (int i = 0; i < 50; i++) Assert.False(m.IsRealMove((1900, 500), i * 16, double.PositiveInfinity));
    }

    [Fact]
    public void A_real_mouse_moving_over_the_band_counts()
    {
        var m = new TouchOnlyMouse();
        Assert.False(m.IsRealMove((1900, 500), 0, double.PositiveInfinity)); // one move alone isn't enough
        Assert.True(m.IsRealMove((1902, 503), 16, double.PositiveInfinity));
    }

    [Fact]
    public void Moves_far_apart_in_time_dont_make_a_movement()
    {
        var m = new TouchOnlyMouse();
        Assert.False(m.IsRealMove((1900, 500), 0, double.PositiveInfinity));
        Assert.False(m.IsRealMove((1905, 520), 5000, double.PositiveInfinity)); // stale first move
    }

    [Fact]
    public void Moves_right_after_a_touch_are_windows_leftovers()
    {
        var m = new TouchOnlyMouse();
        m.Touched((1910, 400), 0);
        Assert.False(m.IsRealMove((1910, 400), 10, msSinceTouch: 10)); // where the finger lifted
        Assert.False(m.IsRealMove((1911, 420), 30, msSinceTouch: 30)); // too soon after the touch
        // A real mouse later on still works.
        Assert.False(m.IsRealMove((1800, 300), 2000, 2000));
        Assert.True(m.IsRealMove((1805, 310), 2016, 2016));
    }

    [Fact]
    public void A_touch_resets_the_pairing_so_the_first_move_after_it_never_counts()
    {
        var m = new TouchOnlyMouse();
        Assert.False(m.IsRealMove((10, 10), 0, double.PositiveInfinity));
        m.Touched((1900, 600), 100);
        Assert.False(m.IsRealMove((1900, 600), 120, double.PositiveInfinity));
    }

    // ───────── why a handle is hidden (for the log) ─────────

    [Fact]
    public void Hidden_reasons_name_the_cause_and_the_home_screen_alone_never_hides()
    {
        Assert.Null(EdgeVisibility.HiddenReason(false, true, false, launcherVisible: true, false, false, false));
        Assert.Contains("locked", EdgeVisibility.HiddenReason(true, true, false, false, false, false, false));
        Assert.Contains("switched off", EdgeVisibility.HiddenReason(false, false, false, false, false, false, false));
        Assert.Contains("launcher is open", EdgeVisibility.HiddenReason(false, true, true, true, false, false, false));
        Assert.Contains("full screen", EdgeVisibility.HiddenReason(false, true, false, false, true, true, false));
        Assert.Contains("Center", EdgeVisibility.HiddenReason(false, true, false, false, false, false, centerOpenOverBand: true));
        Assert.Null(EdgeVisibility.HiddenReason(false, true, true, false, false, false, false)); // the switch alone, launcher away
    }
}
