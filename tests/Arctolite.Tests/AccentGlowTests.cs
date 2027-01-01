using System.Text.Json;
using Arctolite.Core.Persistence;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;
using Xunit;

namespace Arctolite.Tests;

[Collection("DeviceProfile")] // reads the glow cap, which the device class changes (StartupTests)
public class AccentGlowTests
{
    static readonly Rgb Blue = new(0x15, 0xCE, 0xEB);

    [Fact]
    public void On_by_default_for_new_and_existing_settings()
    {
        var fresh = SettingsSanitizer.Sanitize(new AppSettings());
        Assert.True(fresh.General.AccentGlow);
        Assert.Equal(AccentGlowColors.Island, fresh.General.AccentGlowColors);
        Assert.Equal(AccentGlowStrength.Normal, fresh.General.AccentGlowStrength);
        Assert.Equal(1, fresh.General.AccentGlowSpeed);

        // A 3.9 settings file has no glow properties: it gets the glow on.
        var old = Json.Deserialize<AppSettings>("{\"General\":{\"AccentAnimation\":2}}")!;
        Assert.True(SettingsSanitizer.Sanitize(old).General.AccentGlow);

        // Turned off on purpose: it stays off.
        var off = Json.Deserialize<AppSettings>("{\"General\":{\"AccentGlow\":false}}")!;
        Assert.False(SettingsSanitizer.Sanitize(off).General.AccentGlow);
    }

    [Fact]
    public void Sanitizer_repairs_bad_values()
    {
        var s = new AppSettings();
        s.General.AccentGlowColors = (AccentGlowColors)99;
        s.General.AccentGlowStrength = (AccentGlowStrength)(-1);
        s.General.AccentGlowSpeed = double.NaN;
        s = SettingsSanitizer.Sanitize(s);
        Assert.Equal(AccentGlowColors.Island, s.General.AccentGlowColors);
        Assert.Equal(AccentGlowStrength.Normal, s.General.AccentGlowStrength);
        Assert.Equal(1, s.General.AccentGlowSpeed);
        s.General.AccentGlowSpeed = 40;
        Assert.Equal(3, SettingsSanitizer.Sanitize(s).General.AccentGlowSpeed);
    }

    [Fact]
    public void Saved_enum_numbers_are_stable()
    {
        Assert.Equal(0, (int)AccentGlowColors.Island);
        Assert.Equal(6, (int)AccentGlowColors.Accent);
        Assert.Equal(7, (int)AccentGlowColors.Custom);
        Assert.Equal(1, (int)AccentGlowStrength.Normal);
    }

    [Fact]
    public void Mode_follows_arctolite_settings_only()
    {
        Assert.Equal(GlowMode.Animated, AccentGlowLogic.Mode(new GlowConditions(true)));
        Assert.Equal(GlowMode.None, AccentGlowLogic.Mode(new GlowConditions(false)));
        Assert.Equal(GlowMode.None, AccentGlowLogic.Mode(new GlowConditions(true, AnimationsEnabled: false)));
        Assert.Equal(GlowMode.None, AccentGlowLogic.Mode(new GlowConditions(true, HighContrast: true)));
        Assert.Equal(GlowMode.Static, AccentGlowLogic.Mode(new GlowConditions(true, ReduceMotion: true)));
        Assert.Equal(GlowMode.Static, AccentGlowLogic.Mode(new GlowConditions(true, SaverApplies: true)));
        // Animations off wins over reduce motion: no glow at all.
        Assert.Equal(GlowMode.None, AccentGlowLogic.Mode(new GlowConditions(true, AnimationsEnabled: false, ReduceMotion: true)));
    }

    [Fact]
    public void Describe_says_why()
    {
        Assert.Contains("moving", AccentGlowLogic.Describe(new GlowConditions(true)));
        Assert.Equal("The glow is off.", AccentGlowLogic.Describe(new GlowConditions(false)));
        Assert.Contains("Reduce motion", AccentGlowLogic.Describe(new GlowConditions(true, ReduceMotion: true)));
        Assert.Contains("battery saver", AccentGlowLogic.Describe(new GlowConditions(true, SaverApplies: true)));
        Assert.Contains("animations are off", AccentGlowLogic.Describe(new GlowConditions(true, AnimationsEnabled: false)));
        Assert.Contains("high contrast", AccentGlowLogic.Describe(new GlowConditions(true, HighContrast: true)));
    }

    [Fact]
    public void Only_the_first_glows_in_a_window_turn()
    {
        Assert.Equal(GlowMode.Animated, AccentGlowLogic.ModeFor(GlowMode.Animated, 0));
        Assert.Equal(GlowMode.Animated, AccentGlowLogic.ModeFor(GlowMode.Animated, AccentGlowLogic.MaxAnimatedPerWindow - 1));
        Assert.Equal(GlowMode.Static, AccentGlowLogic.ModeFor(GlowMode.Animated, AccentGlowLogic.MaxAnimatedPerWindow));
        Assert.Equal(GlowMode.None, AccentGlowLogic.ModeFor(GlowMode.None, 0));
        Assert.Equal(GlowMode.Static, AccentGlowLogic.ModeFor(GlowMode.Static, 0));
    }

    [Fact]
    public void Every_colourway_has_colours()
    {
        foreach (var (c, name) in AccentGlowLogic.Choices)
        {
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.True(AccentGlowLogic.Palette(c, Blue).Count >= 2, c.ToString());
        }
        Assert.Equal(Enum.GetValues<AccentGlowColors>().Length, AccentGlowLogic.Choices.Count);
        Assert.Equal(5, AccentGlowLogic.IslandColors.Count);
        Assert.Equal(new Rgb(0xFF, 0x2D, 0x95), AccentGlowLogic.IslandColors[0]);
    }

    [Fact]
    public void Custom_uses_the_palette_editor_colours()
    {
        var custom = new[] { "#FFFF0000", "#FF00FF00", "#FF0000FF" };
        var p = AccentGlowLogic.Palette(AccentGlowColors.Custom, Blue, custom);
        Assert.Equal(new[] { new Rgb(255, 0, 0), new Rgb(0, 255, 0), new Rgb(0, 0, 255) }, p);
        // Too few colours: shades of the accent instead.
        Assert.Equal(AccentGlowLogic.Palette(AccentGlowColors.Accent, Blue), AccentGlowLogic.Palette(AccentGlowColors.Custom, Blue, new string[0]));
    }

    [Fact]
    public void Stops_close_the_loop()
    {
        var pal = AccentGlowLogic.IslandColors;
        var stops = AccentGlowLogic.Stops(pal);
        Assert.Equal(pal.Count + 1, stops.Count);
        Assert.Equal(0, stops[0].Offset);
        Assert.Equal(1, stops[^1].Offset);
        Assert.Equal(stops[0].Color, stops[^1].Color);
        for (int i = 1; i < stops.Count; i++) Assert.True(stops[i].Offset > stops[i - 1].Offset);
        Assert.Equal(2, AccentGlowLogic.Stops(new[] { Blue }).Count);
        Assert.Empty(AccentGlowLogic.Stops(Array.Empty<Rgb>()));
    }

    [Fact]
    public void Strength_matches_the_islands_states()
    {
        Assert.Equal(0.45, AccentGlowLogic.Opacity(AccentGlowStrength.Subtle)); // the island at rest
        Assert.Equal(0.9, AccentGlowLogic.Opacity(AccentGlowStrength.Normal));  // the island thinking
        Assert.Equal(1, AccentGlowLogic.Opacity(AccentGlowStrength.Strong));
        Assert.Equal(0.6, AccentGlowLogic.EdgeOpacity(0.45), 9); // the island's own rule: soft + 0.15
        Assert.Equal(1, AccentGlowLogic.EdgeOpacity(0.9));
        Assert.Equal(0, AccentGlowLogic.EdgeOpacity(double.NaN));
        // The island's geometry: a 2 px crisp band, then a 5 px band blurred with radius 16.
        Assert.Equal(2, AccentGlowLogic.EdgeWidth);
        Assert.Equal(5, AccentGlowLogic.SoftTo - AccentGlowLogic.SoftFrom);
        Assert.Equal(16, AccentGlowLogic.BlurRadius);
    }

    /// <summary>A Gaussian blur done the slow way: the band convolved with WPF's kernel (sigma = radius / 3).</summary>
    static double Blurred(double x)
    {
        double sigma = AccentGlowLogic.BlurRadius / 3, sum = 0, weight = 0;
        for (double y = -60; y <= 60; y += 0.01)
        {
            double w = Math.Exp(-y * y / (2 * sigma * sigma));
            weight += w;
            double at = x - y;
            if (at >= AccentGlowLogic.SoftFrom && at <= AccentGlowLogic.SoftTo) sum += w;
        }
        return sum / weight;
    }

    [Fact]
    public void Soft_band_is_the_islands_blur()
    {
        foreach (var x in new[] { 0.0, 2, 4.5, 7, 10, 14, 18, 22 })
            Assert.Equal(Blurred(x), AccentGlowLogic.SoftAt(x), 3);
        // Brightest in the band's middle (about 36 % before the glow's opacity), nearly gone at the reach.
        Assert.InRange(AccentGlowLogic.SoftAt(4.5), 0.34, 0.38);
        Assert.True(AccentGlowLogic.SoftAt(AccentGlowLogic.SoftReach) < 1 / 255.0);
        Assert.Equal(0, AccentGlowLogic.SoftAt(double.NaN));
        Assert.Equal(0, AccentGlowLogic.Erf(0), 9);
        Assert.Equal(0.8427, AccentGlowLogic.Erf(1), 4);
        Assert.Equal(-0.8427, AccentGlowLogic.Erf(-1), 4);
    }

    [Fact]
    public void Stacked_rings_rebuild_the_blur()
    {
        foreach (var opacity in new[] { 0.45, 0.9, 1.0 })
        {
            var rings = AccentGlowLogic.SoftRings(opacity);
            Assert.All(rings, r => Assert.InRange(r.Alpha, 0, 1));
            for (int i = 1; i < rings.Length; i++) Assert.True(rings[i].Outer < rings[i - 1].Outer);
            // Outside the band's middle the stacked rings follow the blurred band within a couple of percent.
            for (double x = 5; x < AccentGlowLogic.SoftReach; x += 0.75)
                Assert.InRange(AccentGlowLogic.Stacked(rings, x) - opacity * AccentGlowLogic.SoftAt(x), -0.025, 0.025);
            // Fading outwards, nothing past the reach.
            for (double x = 5; x < AccentGlowLogic.SoftReach; x += 1)
                Assert.True(AccentGlowLogic.Stacked(rings, x + 1) <= AccentGlowLogic.Stacked(rings, x) + 1e-9);
            Assert.Equal(0, AccentGlowLogic.Stacked(rings, AccentGlowLogic.SoftReach + 0.1));
        }
        Assert.All(AccentGlowLogic.SoftRings(double.NaN), r => Assert.Equal(0, r.Alpha));
        Assert.NotEmpty(AccentGlowLogic.SoftRings(1, double.NaN));
    }

    [Fact]
    public void Brighter_than_the_old_fading_rings()
    {
        // 3.12's Normal glow: 6 rings over 9 px, 0.6 at most, fading quadratically, no crisp band. Why it looked dim.
        double oldNearEdge = 0.6 * Math.Pow(1 - 0.5 / 6, 2);
        double now = Math.Max(AccentGlowLogic.EdgeOpacity(AccentGlowLogic.Opacity(AccentGlowStrength.Normal)),
            AccentGlowLogic.Stacked(AccentGlowLogic.SoftRings(0.9), 1));
        Assert.True(now > oldNearEdge + 0.4);
    }

    [Fact]
    public void Turn_and_breathe_stay_in_range()
    {
        Assert.Equal(35, AccentGlowLogic.Turn(0, 1, 0.25), 6);
        Assert.Equal(70, AccentGlowLogic.Turn(0, 2, 0.25), 6);
        Assert.Equal(35, AccentGlowLogic.Turn(0, 1, 5), 6); // a long stall doesn't jump
        Assert.Equal(25, AccentGlowLogic.Turn(350, 1, 0.25), 6);
        Assert.Equal(90, AccentGlowLogic.Turn(90, 1, 0));
        Assert.Equal(90, AccentGlowLogic.Turn(90, 1, double.NaN));
        Assert.Equal(0, AccentGlowLogic.Turn(double.NaN, 1, 0));
        Assert.Equal(AccentGlowLogic.Turn(0, 3, 0.1), AccentGlowLogic.Turn(0, 100, 0.1)); // speed clamped
        for (double t = 0; t < 10; t += 0.37)
        {
            var b = AccentGlowLogic.Breathe(t, 1, 0.3);
            Assert.InRange(b, 0.97, 1.03); // the island's breathing
        }
        Assert.Equal(1, AccentGlowLogic.Breathe(double.PositiveInfinity, 1));
        Assert.NotEqual(AccentGlowLogic.StartAngle(0), AccentGlowLogic.StartAngle(1));
        Assert.InRange(AccentGlowLogic.StartAngle(1000), 0, 360);
    }

    // ───────── 3.13: the accent in the glow, and the glow's new places ─────────

    static readonly Rgb Black = new(0, 0, 0), White = new(255, 255, 255);

    [Fact]
    public void New_options_have_their_defaults()
    {
        var fresh = new AppSettings();
        Assert.False(fresh.General.AccentGlowIncludeAccent); // 3.14: off by default
        Assert.False(fresh.General.AccentGlowClock);
        Assert.False(fresh.General.AccentGlowWidgets);
        Assert.True(fresh.General.AccentGlowTaskbar);
        // A file from before 3.13 gets the same.
        var old = SettingsSanitizer.Sanitize(Json.Deserialize<AppSettings>("{\"General\":{\"AccentGlow\":true}}")!);
        Assert.False(old.General.AccentGlowIncludeAccent);
        Assert.False(old.General.AccentGlowClock);
        Assert.False(old.General.AccentGlowWidgets);
        Assert.True(old.General.AccentGlowTaskbar);
        // Choices made are kept.
        var picked = SettingsSanitizer.Sanitize(Json.Deserialize<AppSettings>(
            "{\"General\":{\"AccentGlowIncludeAccentOffMigrated\":true,\"AccentGlowIncludeAccent\":false,\"AccentGlowClock\":true,\"AccentGlowWidgets\":true,\"AccentGlowTaskbar\":false}}")!);
        Assert.False(picked.General.AccentGlowIncludeAccent);
        Assert.True(picked.General.AccentGlowClock);
        Assert.True(picked.General.AccentGlowWidgets);
        Assert.False(picked.General.AccentGlowTaskbar);
    }

    [Fact]
    public void Widgets_follow_the_global_choice_unless_they_pick()
    {
        Assert.Null(new WidgetItem().AccentGlow);
        Assert.False(AccentGlowLogic.WidgetGlows(false, null));
        Assert.True(AccentGlowLogic.WidgetGlows(true, null));
        Assert.True(AccentGlowLogic.WidgetGlows(false, true));
        Assert.False(AccentGlowLogic.WidgetGlows(true, false));
        var s = Json.Deserialize<AppSettings>("{\"Widgets\":{\"Items\":[{\"Kind\":1,\"AccentGlow\":true},{\"Kind\":0}]}}")!;
        s = SettingsSanitizer.Sanitize(s);
        Assert.True(s.Widgets.Items[0].AccentGlow);
        Assert.Null(s.Widgets.Items[1].AccentGlow);
    }

    [Fact]
    public void Accent_joins_the_colours_on_opposite_sides_only_when_asked()
    {
        var island = AccentGlowLogic.IslandColors;
        var colors = AccentGlowLogic.Compose(island, Blue, includeAccent: true);
        Assert.Equal(island.Count + 2, colors.Count);
        Assert.Equal(Blue, colors[0]);
        int second = colors.ToList().LastIndexOf(Blue);
        Assert.InRange(second, colors.Count / 2 - 1, colors.Count / 2 + 1);
        Assert.Equal(island, colors.Where(c => c != Blue).ToArray()); // the colourway itself is untouched, in order

        Assert.Equal(island, AccentGlowLogic.Compose(island, Blue, includeAccent: false));
        Assert.Equal(new[] { Blue, island[0] }, AccentGlowLogic.Compose(new[] { island[0] }, Blue, true));
        Assert.Equal(new[] { Blue }, AccentGlowLogic.Compose(Array.Empty<Rgb>(), Blue, true));
        Assert.Equal(island, AccentGlowLogic.Compose(Array.Empty<Rgb>(), Blue, false));
    }

    // ───────── 3.14: the default glow is the AI island's, exactly ─────────

    [Fact]
    public void Default_glow_is_exactly_the_islands()
    {
        var s = SettingsSanitizer.Sanitize(new AppSettings());
        var g = s.General;
        Assert.True(g.AccentGlow);
        Assert.Equal(AccentGlowColors.Island, g.AccentGlowColors);
        Assert.False(g.AccentGlowIncludeAccent);
        // Colours: the island's own, unmixed, for any accent (black on a dark look included).
        foreach (var accent in new[] { Black, White, Blue })
        {
            var colors = AccentGlowLogic.Compose(AccentGlowLogic.Palette(g.AccentGlowColors, accent, g.AccentCustomPalette), accent, g.AccentGlowIncludeAccent);
            Assert.Equal(Arctolite.Core.Apps.Center.IslandLogic.GlowColors.Select(c => new Rgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)), colors);
            Assert.DoesNotContain(colors, c => c.R > 0xF0 && c.G > 0xF0 && c.B > 0xF0); // nothing white-ish
        }
        // Opacity and speed: the island's while it thinks.
        var thinking = Arctolite.Core.Apps.Center.IslandLogic.Glow(Arctolite.Core.Apps.Center.IslandState.Thinking, animate: true);
        Assert.Equal(thinking.Opacity, AccentGlowLogic.Opacity(g.AccentGlowStrength));
        Assert.Equal(thinking.DegreesPerSecond, AccentGlowLogic.DegreesPerSecond);
        Assert.Equal(1, g.AccentGlowSpeed);
        Assert.Equal(thinking.DegreesPerSecond / 4, AccentGlowLogic.Turn(0, g.AccentGlowSpeed, 0.25), 6);
        Assert.Equal(Arctolite.Core.Apps.Center.IslandLogic.Breathe(1.3, thinking), AccentGlowLogic.Breathe(1.3, g.AccentGlowSpeed), 9);
    }

    [Fact]
    public void Included_accent_is_never_lightened()
    {
        var colors = AccentGlowLogic.Compose(AccentGlowLogic.IslandColors, Black, includeAccent: true);
        Assert.Equal(2, colors.Count(c => c == Black)); // black stays black, nothing white added
        Assert.Equal(AccentGlowLogic.IslandColors, colors.Where(c => c != Black).ToArray());
        var white = AccentGlowLogic.Compose(AccentGlowLogic.IslandColors, White, includeAccent: true);
        Assert.Equal(2, white.Count(c => c == White));
    }

    [Fact]
    public void Include_accent_goes_off_once_for_everyone()
    {
        // A 3.13 file: on (the old default, saved), not yet migrated: off.
        var old = SettingsSanitizer.Sanitize(Json.Deserialize<AppSettings>("{\"General\":{\"AccentGlowIncludeAccent\":true}}")!);
        Assert.False(old.General.AccentGlowIncludeAccent);
        Assert.True(old.General.AccentGlowIncludeAccentOffMigrated);
        // Turned on again afterwards: it sticks.
        old.General.AccentGlowIncludeAccent = true;
        var again = SettingsSanitizer.Sanitize(Json.Deserialize<AppSettings>(Json.Serialize(old))!);
        Assert.True(again.General.AccentGlowIncludeAccent);
        var g = new GeneralSettings { AccentGlowIncludeAccent = true };
        SettingsSanitizer.MigrateGlowIncludeAccent(g);
        Assert.False(g.AccentGlowIncludeAccent);
        g.AccentGlowIncludeAccent = true;
        SettingsSanitizer.MigrateGlowIncludeAccent(g);
        Assert.True(g.AccentGlowIncludeAccent);
    }

    [Fact]
    public void Room_holds_the_visible_glow()
    {
        Assert.True(AccentGlowLogic.SoftAt(AccentGlowLogic.Room) < 0.02);
        var strong = AccentGlowLogic.SoftRings(AccentGlowLogic.Opacity(AccentGlowStrength.Strong));
        Assert.True(AccentGlowLogic.Stacked(strong, AccentGlowLogic.Room) < 0.02);
        Assert.True(AccentGlowLogic.Room > AccentGlowLogic.SoftTo);
    }
}
