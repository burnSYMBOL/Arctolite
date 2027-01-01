using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Xunit;

namespace Arctolite.Tests;

/// <summary>3.17: the glows' shared time line, pause decision, battery-saver policy and still-palette detection.</summary>
public class GlowPlaybackTests
{
    // ───────── phase / epoch ─────────

    [Theory]
    [InlineData(10, 0, 37)]
    [InlineData(350, 12.5, 200)]
    [InlineData(0, 99.9, 359)]
    public void A_glow_that_stood_still_resumes_where_it_stands(double angle, double phase, double start)
    {
        // 3.17 review: no jump when a still glow starts turning again (3.16.3 never jumped).
        double offset = GlowPlayback.OffsetFor(angle, phase, start);
        Assert.InRange(offset, -180, 180);
        double resumed = GlowPlayback.AngleAt(phase, start + offset);
        double diff = Math.Abs(((resumed - angle) % 360 + 540) % 360 - 180);
        Assert.True(diff < 1e-9, $"resumed at {resumed}, stood at {angle}");
        Assert.Equal(0, GlowPlayback.OffsetFor(double.NaN, phase, start));
    }

    [Fact]
    public void Phase_runs_at_the_speed_from_the_epoch()
    {
        var t = GlowTimeline.Start(1);
        Assert.Equal(0, t.PhaseAt(0), 9);
        Assert.Equal(10, t.PhaseAt(10), 9);
        var fast = GlowTimeline.Start(2);
        Assert.Equal(20, fast.PhaseAt(10), 9);
    }

    [Fact]
    public void A_speed_change_carries_on_from_the_current_phase_without_a_jump()
    {
        var t = GlowTimeline.Start(1);
        var t2 = t.WithSpeed(10, 2);
        Assert.Equal(t.PhaseAt(10), t2.PhaseAt(10), 9);  // continuous at the change
        Assert.Equal(10 + 2 * 5, t2.PhaseAt(15), 9);       // twice as fast afterwards
        Assert.Equal(AccentGlowLogic.MaxSpeed, t.WithSpeed(1, 99).Speed); // clamped
        Assert.Equal(1, t.WithSpeed(1, double.NaN).Speed);
    }

    [Fact]
    public void Glows_started_at_different_moments_are_phase_locked()
    {
        // Two glows (different start angles) started at 3 s and 7 s: at any later time their angles differ only by
        // their fixed offsets, exactly as an animation from AngleAt(phase at start) at TurnSeconds per turn would put them.
        var line = GlowTimeline.Start(1.5);
        double a0 = AccentGlowLogic.StartAngle(0), a1 = AccentGlowLogic.StartAngle(1);
        double At(double startedAt, double startAngle, double now)
        {
            double from = GlowPlayback.AngleAt(line.PhaseAt(startedAt), startAngle);
            double per = GlowPlayback.TurnSeconds(line.Speed);
            return (from + 360 * (now - startedAt) / per) % 360;
        }
        foreach (var now in new[] { 7.0, 9.5, 31.25, 100 })
        {
            Assert.Equal(GlowPlayback.AngleAt(line.PhaseAt(now), a0), At(3, a0, now), 6);
            Assert.Equal(GlowPlayback.AngleAt(line.PhaseAt(now), a1), At(7, a1, now), 6);
            double diff = (At(7, a1, now) - At(3, a0, now) + 720) % 360;
            Assert.Equal((a1 - a0 + 720) % 360, diff, 6);
        }
    }

    [Fact]
    public void Angles_match_the_old_clock_turn()
    {
        // The 3.16 clock added DegreesPerSecond × speed × dt each tick; the time line gives the same angle.
        double angle = AccentGlowLogic.StartAngle(3), speed = 1.7;
        var line = GlowTimeline.Start(speed);
        for (int i = 0; i < 300; i++) angle = AccentGlowLogic.Turn(angle, speed, 1 / 30.0);
        Assert.Equal(angle, GlowPlayback.AngleAt(line.PhaseAt(10), AccentGlowLogic.StartAngle(3)), 6);
        Assert.InRange(GlowPlayback.AngleAt(-1e6, 10), 0, 360);
        Assert.Equal(0, GlowPlayback.AngleAt(double.NaN, double.NaN));
        Assert.Equal(360 / AccentGlowLogic.DegreesPerSecond / 2, GlowPlayback.TurnSeconds(2), 9);
    }

    [Fact]
    public void The_breathing_animation_draws_the_same_curve_as_the_old_clock()
    {
        foreach (var (speed, stagger) in new[] { (1.0, 0.0), (2.0, 0.37), (0.5, 1.11) })
        {
            var line = GlowTimeline.Start(speed);
            double startAt = 4.2, start = GlowPlayback.BreatheFraction(line.PhaseAt(startAt), stagger);
            double period = GlowPlayback.BreatheSeconds(speed);
            foreach (var dt in new[] { 0.0, 0.3, 1.0, 2.9, 7.7 })
            {
                double t = (dt % period) / period; // the animation's progress in its current cycle
                double animated = 1 + GlowPlayback.BreatheDepth * GlowPlayback.BreatheEase(t, start);
                Assert.Equal(AccentGlowLogic.Breathe(startAt + dt, speed, stagger), animated, 9);
            }
        }
    }

    [Fact]
    public void Breathe_fraction_is_within_one_cycle()
    {
        Assert.InRange(GlowPlayback.BreatheFraction(-5, 0.37), 0, 1);
        Assert.Equal(0, GlowPlayback.BreatheFraction(GlowPlayback.BreathePeriod * 3, 0), 9);
        Assert.Equal(1, GlowPlayback.BreatheAt(0), 9);
        Assert.Equal(1 + GlowPlayback.BreatheDepth, GlowPlayback.BreatheAt(0.25), 9);
    }

    // ───────── pause decision ─────────

    [Fact]
    public void A_glow_runs_only_while_someone_can_see_it()
    {
        Assert.True(GlowPlayback.Runs(GlowMode.Animated, new GlowSurroundings()));
        Assert.False(GlowPlayback.Runs(GlowMode.Static, new GlowSurroundings()));
        Assert.False(GlowPlayback.Runs(GlowMode.None, new GlowSurroundings()));
        Assert.False(GlowPlayback.Runs(GlowMode.Animated, new GlowSurroundings(ElementHidden: true)));
        Assert.False(GlowPlayback.Runs(GlowMode.Animated, new GlowSurroundings(WindowHidden: true)));
        Assert.False(GlowPlayback.Runs(GlowMode.Animated, new GlowSurroundings(WindowMinimized: true)));
        Assert.False(GlowPlayback.Runs(GlowMode.Animated, new GlowSurroundings(WindowCloaked: true)));
        Assert.False(GlowPlayback.Runs(GlowMode.Animated, new GlowSurroundings(DisplayOff: true)));
        Assert.False(GlowPlayback.Runs(GlowMode.Animated, new GlowSurroundings(SessionLocked: true)));
    }

    [Fact]
    public void Pause_reasons_name_the_biggest_cause()
    {
        Assert.Null(GlowPlayback.PauseReason(new GlowSurroundings()));
        Assert.Equal("the display is off", GlowPlayback.PauseReason(new GlowSurroundings(ElementHidden: true, DisplayOff: true)));
        Assert.Equal("the PC is locked", GlowPlayback.PauseReason(new GlowSurroundings(WindowMinimized: true, SessionLocked: true)));
        Assert.Equal("its window is on another desktop", GlowPlayback.PauseReason(new GlowSurroundings(WindowCloaked: true)));
        Assert.True(GlowPlayback.NobodyLooking(displayOn: false, sessionLocked: false));
        Assert.True(GlowPlayback.NobodyLooking(displayOn: true, sessionLocked: true));
        Assert.False(GlowPlayback.NobodyLooking(displayOn: true, sessionLocked: false));
    }

    // ───────── battery saver ─────────

    [Fact]
    public void Battery_saver_keeps_the_glow_still_only_when_the_setting_says_so()
    {
        Assert.True(GlowPlayback.SaverKeepsStill(true, BatterySaver.Auto, windowsSaverOn: true));
        Assert.False(GlowPlayback.SaverKeepsStill(true, BatterySaver.Auto, windowsSaverOn: false));
        Assert.True(GlowPlayback.SaverKeepsStill(true, BatterySaver.Always, windowsSaverOn: false));
        Assert.False(GlowPlayback.SaverKeepsStill(true, BatterySaver.Off, windowsSaverOn: true));
        // The switch off: the glow keeps turning whatever the power.
        Assert.False(GlowPlayback.SaverKeepsStill(false, BatterySaver.Always, windowsSaverOn: true));
        Assert.False(GlowPlayback.SaverKeepsStill(false, BatterySaver.Auto, windowsSaverOn: true));
        // Still, not hidden.
        Assert.Equal(GlowMode.Static, AccentGlowLogic.Mode(new GlowConditions(true, SaverApplies: GlowPlayback.SaverKeepsStill(true, BatterySaver.Auto, true))));
    }

    [Fact]
    public void The_pause_on_saver_setting_is_on_by_default()
    {
        Assert.True(new GeneralSettings().AccentGlowPauseOnSaver);
        Assert.False(new AdvancedSettings().CompatibilityRendering);
    }

    // ───────── caching ─────────

    [Fact]
    public void Only_small_still_glows_are_cached()
    {
        Assert.True(GlowPlayback.MayCache(GlowMode.Static, true, 120, 40, false));
        Assert.False(GlowPlayback.MayCache(GlowMode.Animated, true, 120, 40, false));
        Assert.False(GlowPlayback.MayCache(GlowMode.None, true, 120, 40, false));
        Assert.False(GlowPlayback.MayCache(GlowMode.Static, false, 120, 40, false));
        Assert.False(GlowPlayback.MayCache(GlowMode.Static, true, 120, 40, compatibility: true));
        Assert.False(GlowPlayback.MayCache(GlowMode.Static, true, 900, 40, false)); // a dock, a card: never
        Assert.False(GlowPlayback.MayCache(GlowMode.Static, true, 120, 300, false));
        Assert.False(GlowPlayback.MayCache(GlowMode.Static, true, 0, 0, false));
        Assert.False(GlowPlayback.MayCache(GlowMode.Static, true, double.NaN, 40, false));
    }

    // ───────── still palettes: no ticks ─────────

    [Fact]
    public void Still_palettes_need_no_ticks()
    {
        var red = new Rgb(255, 0, 0); var blue = new Rgb(0, 0, 255);
        Assert.False(AccentMotion.MovesOverTime(AccentAnimation.Off, new[] { red, blue }));
        Assert.False(AccentMotion.MovesOverTime(AccentAnimation.Wave, new[] { red }));
        Assert.False(AccentMotion.MovesOverTime(AccentAnimation.Wave, new[] { red, red, red }));
        Assert.False(AccentMotion.MovesOverTime(AccentAnimation.Aurora, Array.Empty<Rgb>()));
        Assert.False(AccentMotion.MovesOverTime(AccentAnimation.Flicker, new[] { red, red, blue }));
        Assert.True(AccentMotion.MovesOverTime(AccentAnimation.Wave, new[] { red, blue }));
        Assert.True(AccentMotion.MovesOverTime(AccentAnimation.Flicker, new[] { red, blue }));
        Assert.True(AccentMotion.MovesOverTime(AccentAnimation.Gemini, AccentMotion.PaletteFor(AccentAnimation.Gemini, AccentPalette.Accent, red)));
        // Brightness or hue changes on their own: always moving, even with one colour.
        foreach (var a in new[] { AccentAnimation.Rainbow, AccentAnimation.Pulse, AccentAnimation.Breathe, AccentAnimation.Shimmer, AccentAnimation.Heartbeat })
            Assert.True(AccentMotion.MovesOverTime(a, new[] { red }));
    }

    [Fact]
    public void A_palette_reported_still_really_is_still()
    {
        var red = new Rgb(200, 30, 30);
        foreach (var a in new[] { AccentAnimation.Wave, AccentAnimation.Aurora, AccentAnimation.Flicker })
        {
            var pal = new[] { red, red };
            Assert.False(AccentMotion.MovesOverTime(a, pal));
            var first = AccentMotion.At(a, pal, red, 0, 0.3);
            for (double t = 0; t < 20; t += 0.7) Assert.Equal(first, AccentMotion.At(a, pal, red, t, 0.3));
        }
    }
}
