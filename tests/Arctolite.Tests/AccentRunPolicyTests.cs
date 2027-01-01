using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Xunit;

namespace Arctolite.Tests;

public class AccentRunPolicyTests
{
    static readonly AccentConditions Wave = new() { Chosen = AccentAnimation.Wave };

    [Fact]
    public void A_chosen_animation_runs_in_normal_conditions()
    {
        var s = AccentRunPolicy.Decide(Wave);
        Assert.True(s.Running);
        Assert.Null(s.PausedReason);
        Assert.Contains("running", s.Describe());
    }

    [Fact]
    public void Windows_animation_effects_off_does_not_pause_an_explicit_choice()
    {
        // The 3.3 bug: previews moved but the real accent stayed solid because Windows' setting paused it.
        Assert.True(AccentRunPolicy.Decide(Wave with { WindowsAnimations = false }).Running);
    }

    [Fact]
    public void Windows_energy_saver_while_plugged_in_does_not_pause()
    {
        Assert.True(AccentRunPolicy.Decide(Wave with { WindowsSaverOn = true, OnAc = true }).Running);
    }

    [Fact]
    public void Windows_battery_saver_on_battery_pauses_but_previews_move()
    {
        var s = AccentRunPolicy.Decide(Wave with { WindowsSaverOn = true, OnAc = false });
        Assert.False(s.Running);
        Assert.Equal(AccentRunPolicy.SaverReason, s.PausedReason);
        Assert.True(s.PreviewsRun);
        Assert.Contains("paused because", s.Describe());
    }

    [Fact]
    public void Battery_saver_setting_overrides_Windows()
    {
        Assert.False(AccentRunPolicy.Decide(Wave with { SaverMode = BatterySaver.Always }).Running);
        Assert.Equal(AccentRunPolicy.SaverAlwaysReason, AccentRunPolicy.Decide(Wave with { SaverMode = BatterySaver.Always }).PausedReason);
        Assert.True(AccentRunPolicy.Decide(Wave with { SaverMode = BatterySaver.Off, WindowsSaverOn = true, OnAc = false }).Running);
    }

    [Theory]
    [InlineData(false, false, AccentRunPolicy.AnimationsOffReason)]
    [InlineData(true, true, AccentRunPolicy.ReduceMotionReason)]
    public void Arctolite_motion_settings_pause_everything(bool enabled, bool reduce, string reason)
    {
        var s = AccentRunPolicy.Decide(Wave with { AnimationsEnabled = enabled, ReduceMotion = reduce });
        Assert.False(s.Running);
        Assert.False(s.PreviewsRun);
        Assert.Equal(reason, s.PausedReason);
    }

    [Fact]
    public void Hidden_high_contrast_and_broken_pause()
    {
        Assert.Equal(AccentRunPolicy.HiddenReason, AccentRunPolicy.Decide(Wave with { WindowShowing = false }).PausedReason);
        Assert.Equal(AccentRunPolicy.HighContrastReason, AccentRunPolicy.Decide(Wave with { HighContrast = true }).PausedReason);
        var broken = AccentRunPolicy.Decide(Wave with { Broken = true });
        Assert.Equal(AccentRunPolicy.BrokenReason, broken.PausedReason);
        Assert.False(broken.PreviewsRun);
    }

    [Fact]
    public void Off_is_not_paused_and_says_so()
    {
        var s = AccentRunPolicy.Decide(new AccentConditions { Chosen = AccentAnimation.Off, WindowsSaverOn = true, OnAc = false });
        Assert.False(s.Chosen);
        Assert.False(s.Running);
        Assert.Null(s.PausedReason);
        Assert.True(s.PreviewsRun);
        Assert.Contains("off", s.Describe());
    }
}
