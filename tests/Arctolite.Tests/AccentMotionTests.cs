using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Xunit;

namespace Arctolite.Tests;

public class AccentMotionTests
{
    static readonly Rgb Blue = new(0x15, 0xCE, 0xEB);

    [Fact]
    public void Off_is_the_accent_itself_everywhere()
    {
        var pal = AccentMotion.Palette(AccentPalette.Gemini, Blue);
        foreach (var t in new[] { 0.0, 1.3, 77.7 })
        {
            Assert.Equal(Blue, AccentMotion.Solid(AccentAnimation.Off, pal, Blue, t));
            Assert.Equal(Blue, AccentMotion.At(AccentAnimation.Off, pal, Blue, t, 0.4));
        }
    }

    [Theory]
    [InlineData(AccentAnimation.Rainbow)]
    [InlineData(AccentAnimation.Wave)]
    [InlineData(AccentAnimation.Pulse)]
    [InlineData(AccentAnimation.Breathe)]
    [InlineData(AccentAnimation.Aurora)]
    [InlineData(AccentAnimation.Shimmer)]
    [InlineData(AccentAnimation.Heartbeat)]
    [InlineData(AccentAnimation.Flicker)]
    [InlineData(AccentAnimation.Gemini)]
    [InlineData(AccentAnimation.Sunset)]
    [InlineData(AccentAnimation.Ocean)]
    public void Every_animation_actually_changes_colour_over_a_cycle(AccentAnimation a)
    {
        var pal = AccentMotion.PaletteFor(a, AccentPalette.Gemini, Blue);
        double cycle = AccentMotion.Cycle(a);
        var seen = new HashSet<Rgb>();
        for (int i = 0; i < 40; i++) seen.Add(AccentMotion.Solid(a, pal, Blue, i * cycle / 40));
        Assert.True(seen.Count > 5, $"{a} showed only {seen.Count} colours");
    }

    [Theory]
    [InlineData(AccentAnimation.Wave)]
    [InlineData(AccentAnimation.Rainbow)]
    [InlineData(AccentAnimation.Aurora)]
    [InlineData(AccentAnimation.Gemini)]
    public void Smooth_animations_have_no_jumps_and_loop_seamlessly(AccentAnimation a)
    {
        var pal = AccentMotion.PaletteFor(a, AccentPalette.Sunset, Blue);
        double cycle = AccentMotion.Cycle(a);
        Rgb prev = AccentMotion.Solid(a, pal, Blue, 0);
        for (int i = 1; i <= 300; i++)
        {
            var c = AccentMotion.Solid(a, pal, Blue, i * cycle / 300);
            Assert.True(Math.Abs(c.R - prev.R) + Math.Abs(c.G - prev.G) + Math.Abs(c.B - prev.B) < 40, $"jump at step {i}");
            prev = c;
        }
        var start = AccentMotion.Solid(a, pal, Blue, 0);
        var end = AccentMotion.Solid(a, pal, Blue, cycle);
        Assert.True(Math.Abs(start.R - end.R) + Math.Abs(start.G - end.G) + Math.Abs(start.B - end.B) <= 3);
    }

    [Fact]
    public void Wave_spreads_across_a_gradient_and_shimmer_sweeps_a_band()
    {
        var pal = AccentMotion.Palette(AccentPalette.Gemini, Blue);
        Assert.NotEqual(AccentMotion.At(AccentAnimation.Wave, pal, Blue, 1, 0), AccentMotion.At(AccentAnimation.Wave, pal, Blue, 1, 1));
        // Somewhere in the cycle, the middle of a shimmering surface is much brighter than its edge.
        double best = 0;
        for (int i = 0; i < 60; i++)
        {
            double t = i * AccentMotion.Cycle(AccentAnimation.Shimmer) / 60;
            best = Math.Max(best, AccentMotion.Luma(AccentMotion.At(AccentAnimation.Shimmer, pal, Blue, t, 0.5)) - AccentMotion.Luma(AccentMotion.At(AccentAnimation.Shimmer, pal, Blue, t, 0)));
        }
        Assert.True(best > 0.15);
    }

    [Fact]
    public void Sample_hits_each_palette_colour_and_wraps()
    {
        var pal = new[] { new Rgb(255, 0, 0), new Rgb(0, 255, 0), new Rgb(0, 0, 255) };
        Assert.Equal(pal[0], AccentMotion.Sample(pal, 0));
        Assert.Equal(pal[1], AccentMotion.Sample(pal, 1.0 / 3));
        Assert.Equal(pal[2], AccentMotion.Sample(pal, 2.0 / 3));
        Assert.Equal(pal[0], AccentMotion.Sample(pal, 1));
        Assert.Equal(pal[0], AccentMotion.Sample(pal, -1));
        Assert.Equal(pal[0], AccentMotion.Sample(new[] { pal[0] }, 0.7));
    }

    [Fact]
    public void Palettes_curated_accent_and_custom()
    {
        foreach (AccentPalette p in Enum.GetValues<AccentPalette>())
            Assert.True(AccentMotion.Palette(p, Blue).Count >= 2, p.ToString());
        Assert.Equal(Blue, AccentMotion.Palette(AccentPalette.Accent, Blue)[0]);
        var custom = AccentMotion.Palette(AccentPalette.Custom, Blue, new[] { "#FF0000", "nonsense", "#00FF00" });
        Assert.Equal(new[] { new Rgb(255, 0, 0), new Rgb(0, 255, 0) }, custom);
        // Fewer than two picked: shades of the one picked (or the accent).
        Assert.Equal(new Rgb(255, 0, 0), AccentMotion.Palette(AccentPalette.Custom, Blue, new[] { "#FF0000" })[0]);
        Assert.Equal(Blue, AccentMotion.Palette(AccentPalette.Custom, Blue, null)[0]);
        // Ready-made looks bring their own palette.
        Assert.Equal(AccentMotion.Curated[AccentPalette.Sunset], AccentMotion.PaletteFor(AccentAnimation.Sunset, AccentPalette.Forest, Blue));
        Assert.True(AccentMotion.HasOwnPalette(AccentAnimation.Ocean));
        Assert.False(AccentMotion.HasOwnPalette(AccentAnimation.Pulse));
    }

    [Fact]
    public void Clean_palette_keeps_two_to_five_valid_colours()
    {
        var c = AccentMotion.CleanPalette(new[] { "#f00", "x", "#00FF00", "#0000FF", "#111111", "#222222", "#333333" });
        Assert.Equal(5, c.Count);
        Assert.Equal("#FFFF0000", c[0]);
        Assert.Empty(AccentMotion.CleanPalette(null));
    }

    [Fact]
    public void Readable_keeps_text_contrast()
    {
        var yellow = new Rgb(255, 230, 0);
        Assert.True(AccentMotion.Luma(AccentMotion.Readable(yellow, whiteText: true)) <= 0.6);
        var navy = new Rgb(10, 20, 80);
        Assert.True(AccentMotion.Luma(AccentMotion.Readable(navy, whiteText: false)) >= 0.5);
        Assert.Equal(navy, AccentMotion.Readable(navy, whiteText: true));
        // Rainbow always uses white text, and every rainbow frame made readable stays dark enough for it.
        var pal = AccentMotion.Palette(AccentPalette.Accent, Blue);
        Assert.True(AccentMotion.WhiteTextFor(AccentAnimation.Rainbow, pal, Blue));
        for (int i = 0; i < 50; i++)
            Assert.True(AccentMotion.Luma(AccentMotion.Readable(AccentMotion.Solid(AccentAnimation.Rainbow, pal, Blue, i * 0.24), true)) <= 0.6 + 1e-9);
        Assert.False(AccentMotion.WhiteTextFor(AccentAnimation.Wave, AccentMotion.Curated[AccentPalette.Pastel], Blue));
    }

    [Fact]
    public void Speed_is_clamped()
    {
        Assert.Equal(0.25, AccentMotion.ClampSpeed(0));
        Assert.Equal(3, AccentMotion.ClampSpeed(10));
        Assert.Equal(1, AccentMotion.ClampSpeed(double.NaN));
    }

    [Fact]
    public void New_defaults_and_one_time_migrations()
    {
        var fresh = SettingsSanitizer.Sanitize(new AppSettings());
        Assert.Equal(0.15, fresh.Layout.GlassOpacity, 3);
        Assert.Equal(TileHover.Glow, fresh.Layout.TileHoverEffect);
        Assert.Equal(GlowMotion.Solid, fresh.Layout.HoverGlow);
        Assert.Equal(AccentAnimation.Off, fresh.General.AccentAnimation);

        // Someone still on the old defaults moves to the new ones, once.
        var old = new AppSettings();
        old.Layout.GlassOpacity = 0.45;
        old.Layout.TileHoverEffect = TileHover.Grow;
        old = SettingsSanitizer.Sanitize(old);
        Assert.Equal(0.15, old.Layout.GlassOpacity, 3);
        Assert.Equal(TileHover.Glow, old.Layout.TileHoverEffect);
        // Picking the old values again afterwards sticks.
        old.Layout.GlassOpacity = 0.45;
        old.Layout.TileHoverEffect = TileHover.Grow;
        old = SettingsSanitizer.Sanitize(old);
        Assert.Equal(0.45, old.Layout.GlassOpacity, 3);
        Assert.Equal(TileHover.Grow, old.Layout.TileHoverEffect);

        // A deliberate choice stays.
        var chose = new AppSettings();
        chose.Layout.GlassOpacity = 0.6;
        chose.Layout.TileHoverEffect = TileHover.Lift;
        chose = SettingsSanitizer.Sanitize(chose);
        Assert.Equal(0.6, chose.Layout.GlassOpacity, 3);
        Assert.Equal(TileHover.Lift, chose.Layout.TileHoverEffect);

        var bad = new AppSettings();
        bad.General.AccentAnimation = (AccentAnimation)999;
        bad.General.AccentAnimationSpeed = 50;
        bad = SettingsSanitizer.Sanitize(bad);
        Assert.Equal(AccentAnimation.Off, bad.General.AccentAnimation);
        Assert.Equal(3, bad.General.AccentAnimationSpeed);
    }
}
