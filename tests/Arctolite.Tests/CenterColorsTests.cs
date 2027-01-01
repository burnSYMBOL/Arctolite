using System.Text.Json;
using Arctolite.Core.Apps.Center;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;

namespace Arctolite.Tests;

/// <summary>Arctolite Center's own colours (Settings › Control Center › Colours): model, sanitizer, presets.</summary>
public class CenterColorsTests
{
    [Fact]
    public void Default_follows_the_look_so_nothing_changes()
    {
        var c = CenterColorsRules.Sanitize(new CenterColors());
        Assert.True(c.FollowsLook);
        Assert.Equal(CenterColorPresets.Default, c.Preset);
    }

    [Fact]
    public void Sanitizer_repairs_bad_values()
    {
        var c = new CenterColors
        {
            Panel = (CenterPanelFill)99, Tiles = (CenterColorSource)7, Slider = (CenterSliderFill)42, SliderAnimation = AccentAnimation.Off,
            SliderPalette = (AccentPalette)200, PanelColor = "not a colour", TileOn = "#12", TrackColor = "", PanelOpacity = double.NaN,
            Frost = 5, CornerRadius = -3, SliderCustomPalette = null!, Preset = null!,
        };
        CenterColorsRules.Sanitize(c);
        Assert.Equal(CenterPanelFill.FollowLook, c.Panel);
        Assert.Equal(CenterColorSource.FollowLook, c.Tiles);
        Assert.Equal(CenterSliderFill.Accent, c.Slider);
        Assert.Equal(AccentAnimation.Wave, c.SliderAnimation);
        Assert.Equal(AccentPalette.Gemini, c.SliderPalette);
        Assert.Equal("#FF1C1C1E", c.PanelColor);
        Assert.Equal("#FF0A84FF", c.TileOn);
        Assert.Equal("#40FFFFFF", c.TrackColor);
        Assert.Equal(0.92, c.PanelOpacity);
        Assert.Equal(1, c.Frost);
        Assert.Equal(CenterColorsRules.MinRadius, c.CornerRadius);
        Assert.NotNull(c.SliderCustomPalette);
        Assert.Equal(CenterColorPresets.Custom, c.Preset);
    }

    [Fact]
    public void Short_hex_gets_full_alpha_and_case_is_normalised()
    {
        var c = CenterColorsRules.Sanitize(new CenterColors { TileOff = "abcdef", IconOn = "#80ff0000" });
        Assert.Equal("#FFABCDEF", c.TileOff);
        Assert.Equal("#80FF0000", c.IconOn);
    }

    [Fact]
    public void Opacity_never_lets_the_panel_vanish()
    {
        var c = CenterColorsRules.Sanitize(new CenterColors { Panel = CenterPanelFill.Custom, PanelOpacity = 0.01, PanelColor = "#10000000" });
        Assert.True(CenterColorsRules.PanelFill(c).A >= (byte)(CenterColorsRules.MinOpacity * 255) - 1);
    }

    [Fact]
    public void Frost_makes_the_panel_milkier_and_asks_for_blur_only_when_see_through()
    {
        var clear = new CenterColors { Panel = CenterPanelFill.Custom, PanelColor = "#FF101010", PanelOpacity = 0.8, Frost = 0 };
        var frosted = clear.Clone(); frosted.Frost = 1;
        Assert.True(CenterColorsRules.PanelFill(frosted).R > CenterColorsRules.PanelFill(clear).R);
        Assert.False(CenterColorsRules.WantsBlur(clear));
        Assert.True(CenterColorsRules.WantsBlur(frosted));
        var solid = frosted.Clone(); solid.PanelOpacity = 1;
        Assert.False(CenterColorsRules.WantsBlur(solid));
    }

    [Fact]
    public void Panel_text_is_readable_on_light_and_dark()
    {
        Assert.Equal(255, CenterColorsRules.PanelText(new Argb(255, 10, 10, 10)).R);
        Assert.True(CenterColorsRules.PanelText(new Argb(255, 250, 245, 250)).R < 40);
    }

    [Fact]
    public void Tile_radius_follows_the_panel_radius()
    {
        Assert.Equal(16, CenterColorsRules.TileRadius(26));
        Assert.True(CenterColorsRules.TileRadius(40) > 16);
        Assert.Equal(4, CenterColorsRules.TileRadius(2));
    }

    [Fact]
    public void Slider_colours_for_each_fill()
    {
        var accent = new Rgb(1, 2, 3);
        Assert.Equal(new[] { accent }, CenterColorsRules.SliderColors(new CenterColors(), accent));
        Assert.Single(CenterColorsRules.SliderColors(new CenterColors { Slider = CenterSliderFill.Custom }, accent));
        Assert.Equal(2, CenterColorsRules.SliderColors(new CenterColors { Slider = CenterSliderFill.Gradient }, accent).Count);
        var neon = CenterColorsRules.SliderColors(new CenterColors { Slider = CenterSliderFill.Animated, SliderPalette = AccentPalette.Neon }, accent);
        Assert.Equal(AccentMotion.Curated[AccentPalette.Neon], neon);
        // A ready-made look (Sunset) brings its own palette, like the accent animation does.
        var sunset = CenterColorsRules.SliderColors(new CenterColors { Slider = CenterSliderFill.Animated, SliderAnimation = AccentAnimation.Sunset, SliderPalette = AccentPalette.Neon }, accent);
        Assert.Equal(AccentMotion.Curated[AccentPalette.Sunset], sunset);
    }

    [Fact]
    public void Every_preset_is_valid_and_named()
    {
        foreach (var name in CenterColorPresets.Names)
        {
            var p = CenterColorPresets.Get(name);
            Assert.Equal(name, p.Preset);
            var again = CenterColorsRules.Sanitize(p.Clone());
            Assert.Equal(JsonSerializer.Serialize(p), JsonSerializer.Serialize(again));
            Assert.Equal(name == CenterColorPresets.Default, p.FollowsLook);
        }
        Assert.Equal(CenterColorPresets.Default, CenterColorPresets.Get("nope").Preset);
        Assert.Equal(CenterSliderFill.Animated, CenterColorPresets.Get(CenterColorPresets.Neon).Slider);
    }

    [Fact]
    public void Saved_json_round_trips()
    {
        var p = CenterColorPresets.Get(CenterColorPresets.Pastel);
        var back = CenterColorsRules.Sanitize(JsonSerializer.Deserialize<CenterColors>(JsonSerializer.Serialize(p)));
        Assert.Equal(JsonSerializer.Serialize(p), JsonSerializer.Serialize(back));
        Assert.True(CenterColorsRules.Sanitize(JsonSerializer.Deserialize<CenterColors>("{}")).FollowsLook);
    }

    [Fact]
    public void Clone_is_deep_for_the_palette()
    {
        var a = new CenterColors { SliderCustomPalette = new() { "#FFFF0000" } };
        var b = a.Clone();
        b.SliderCustomPalette.Add("#FF00FF00");
        Assert.Single(a.SliderCustomPalette);
    }
}
