using Arctolite.Core.Apps.Edges;

namespace Arctolite.Tests;

/// <summary>3.21: handles reach the very edge, slider actions, and the reachability probe.</summary>
public class EdgesV5Tests
{
    static readonly MonitorInfo Screen = new(@"\\.\DISPLAY1", new PxRect(0, 0, 1920, 1080), new PxRect(0, 0, 1920, 1032), 1.5, true);

    [Fact]
    public void New_handles_touch_the_screen_edge()
    {
        var c = EdgesConfig.CreateDefault();
        Assert.True(EdgesConfig.CurrentVersion >= 5);
        Assert.All(c.Handles, h => Assert.Equal(0, h.Inset));
        var right = c.Handles.First(h => h.Id == "right");
        var p = HandleGeometry.Place(right, Screen);
        Assert.Equal(1920, p.Window.Right);
        // A finger coming in from the bezel (first point on the last pixel column) lands on the handle, not a scroll bar.
        Assert.True(p.Window.Contains(1919, 500));
    }

    [Fact]
    public void Version_4_settings_lose_the_default_gap_but_keep_a_chosen_one()
    {
        var notes = new List<string>();
        var c = EdgesConfigStore.Parse("""
        { "version": 4, "handles": [
          { "id": "right", "inset": 3 },
          { "id": "left", "inset": 8 } ] }
        """, notes);
        Assert.Equal(EdgesConfig.CurrentVersion, c.Version);
        Assert.Equal(0, c.Handles.First(h => h.Id == "right").Inset);
        Assert.Equal(8, c.Handles.First(h => h.Id == "left").Inset);
        Assert.Contains(notes, n => n.Contains("no gap"));
    }

    [Fact]
    public void Slider_actions_slide_live_on_swipes_and_open_a_card_otherwise()
    {
        Assert.Equal(LevelKind.Volume, LevelSlide.LiveFor(EdgeGesture.SwipeIn, EdgeActions.VolumeSlider, null, null, false).Kind);
        Assert.Equal(LevelKind.Brightness, LevelSlide.LiveFor(EdgeGesture.SlideDown, EdgeActions.BrightnessSlider, null, null, false).Kind);
        Assert.Equal(LevelKind.Volume, LevelSlide.LiveFor(EdgeGesture.LongSwipe, EdgeActions.VolumeSlider, null, null, true).Kind);
        // Taps and holds open the card instead (run as an ordinary action).
        Assert.Equal(LevelKind.None, LevelSlide.LiveFor(EdgeGesture.Tap, EdgeActions.VolumeSlider, null, null, true).Kind);
        Assert.Equal(LevelKind.None, LevelSlide.LiveFor(EdgeGesture.Hold, EdgeActions.BrightnessSlider, null, null, true).Kind);
        // The older steps on the slides still slide live when continuous slides are on, and only then.
        Assert.Equal(LevelKind.Volume, LevelSlide.LiveFor(EdgeGesture.SlideUp, EdgeActions.VolumeUp, EdgeActions.VolumeUp, EdgeActions.VolumeDown, true).Kind);
        Assert.Equal(LevelKind.None, LevelSlide.LiveFor(EdgeGesture.SlideUp, EdgeActions.VolumeUp, EdgeActions.VolumeUp, EdgeActions.VolumeDown, false).Kind);
        // Anything else never.
        Assert.Equal(LevelKind.None, LevelSlide.LiveFor(EdgeGesture.SwipeIn, EdgeActions.Launcher, null, null, true).Kind);
    }

    [Fact]
    public void Probe_points_lie_inside_the_handle_along_its_middle()
    {
        var side = new PxRect(1880, 0, 40, 1080);
        var pts = HandleGeometry.ProbePoints(side);
        Assert.Equal(3, pts.Count);
        Assert.All(pts, p => Assert.True(side.Contains(p.X, p.Y)));
        Assert.All(pts, p => Assert.Equal(1900, p.X));
        var bottom = new PxRect(0, 1040, 1920, 40);
        Assert.All(HandleGeometry.ProbePoints(bottom), p => { Assert.True(bottom.Contains(p.X, p.Y)); Assert.Equal(1060, p.Y); });
        Assert.Empty(HandleGeometry.ProbePoints(new PxRect(0, 0, 0, 0)));
    }
}

/// <summary>3.21.1: the right edge is off by default, once for existing settings too.</summary>
public class EdgesV6Tests
{
    [Fact]
    public void Only_left_top_and_bottom_are_on_by_default()
    {
        var c = EdgesConfig.CreateDefault();
        Assert.Equal(new[] { "left", "top", "bottom" }.OrderBy(x => x), c.Handles.Where(h => h.Enabled).Select(h => h.Id).OrderBy(x => x));
        Assert.Contains(c.Handles, h => h.Id == "right" && !h.Enabled);
    }

    [Fact]
    public void Version_5_settings_switch_the_right_edge_off_once()
    {
        var notes = new List<string>();
        var c = EdgesConfigStore.Parse("""{ "version": 5, "handles": [ { "id": "right", "enabled": true }, { "id": "left", "enabled": true } ] }""", notes);
        Assert.False(c.Handles.First(h => h.Id == "right").Enabled);
        Assert.True(c.Handles.First(h => h.Id == "left").Enabled);
        // Switched back on afterwards, it stays on.
        c.Handles.First(h => h.Id == "right").Enabled = true;
        var again = EdgesConfigStore.Parse(EdgesConfigStore.Serialize(c));
        Assert.True(again.Handles.First(h => h.Id == "right").Enabled);
    }
}
