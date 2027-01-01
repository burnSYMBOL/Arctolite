using Arctolite.Core.Settings;

namespace Arctolite.Tests;

/// <summary>3.22: Smooth video is on by default; the frame rate counter is off until asked for; both survive a save.</summary>
public class SmoothVideoTests
{
    [Fact]
    public void Defaults()
    {
        var p = new PlayerSettings();
        Assert.True(p.SmoothVideo);
        Assert.False(p.ShowFrameRate);
    }

    [Fact]
    public void Older_settings_get_smooth_video_on()
    {
        var p = System.Text.Json.JsonSerializer.Deserialize<PlayerSettings>("""{ "HideAfterSeconds": 5 }""")!;
        Assert.True(p.SmoothVideo);
        Assert.False(p.ShowFrameRate);
        var back = System.Text.Json.JsonSerializer.Deserialize<PlayerSettings>(System.Text.Json.JsonSerializer.Serialize(new PlayerSettings { SmoothVideo = false, ShowFrameRate = true }))!;
        Assert.False(back.SmoothVideo);
        Assert.True(back.ShowFrameRate);
    }
}

/// <summary>3.22.2: nothing constantly running by default.</summary>
public class QuietDefaultsTests
{
    [Fact]
    public void Text_field_helper_is_off_unless_chosen()
    {
        Assert.False(Arctolite.Core.Apps.Input.InputDefaults.HelperOn(null, touchPc: true));
        Assert.False(Arctolite.Core.Apps.Input.InputDefaults.HelperOn(null, touchPc: false));
        Assert.True(Arctolite.Core.Apps.Input.InputDefaults.HelperOn(true, touchPc: false));
    }

    [Fact]
    public void A_covered_window_pauses_its_glows()
    {
        var s = new Arctolite.Core.Tints.GlowSurroundings(WindowCovered: true);
        Assert.NotNull(Arctolite.Core.Tints.GlowPlayback.PauseReason(s));
        Assert.False(Arctolite.Core.Tints.GlowPlayback.Runs(Arctolite.Core.Tints.GlowMode.Animated, s));
        Assert.True(Arctolite.Core.Tints.GlowPlayback.Runs(Arctolite.Core.Tints.GlowMode.Animated, new Arctolite.Core.Tints.GlowSurroundings()));
    }
}
