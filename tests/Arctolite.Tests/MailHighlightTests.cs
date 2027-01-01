using System.Text.Json;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;

namespace Arctolite.Tests;

public class MailHighlightTests
{
    [Fact]
    public void Defaults_are_glow_in_the_accent()
    {
        var s = new MailSettings();
        Assert.Equal(SelectionHighlight.Glow, s.SelectedHighlight);
        Assert.Equal(MailHighlightColor.Accent, s.HighlightColor);
        Assert.Null(MailHighlightLogic.CustomColor(s));
    }

    [Fact]
    public void Older_settings_without_the_keys_get_the_defaults()
    {
        var s = JsonSerializer.Deserialize<MailSettings>("""{"Look":"Oled","Threaded":false}""")!;
        MailHighlightLogic.Sanitize(s);
        Assert.Equal(SelectionHighlight.Glow, s.SelectedHighlight);
        Assert.Equal(MailHighlightColor.Accent, s.HighlightColor);
        Assert.Equal(MailHighlightLogic.DefaultCustomColor, s.HighlightCustomColor);
        Assert.NotNull(s.RecentColors);
    }

    [Fact]
    public void Choices_round_trip_through_json()
    {
        var s = new MailSettings { SelectedHighlight = SelectionHighlight.Accent, HighlightColor = MailHighlightColor.Custom, HighlightCustomColor = "#FF30D158" };
        var back = JsonSerializer.Deserialize<MailSettings>(JsonSerializer.Serialize(s))!;
        MailHighlightLogic.Sanitize(back);
        Assert.Equal(SelectionHighlight.Accent, back.SelectedHighlight);
        Assert.Equal(MailHighlightColor.Custom, back.HighlightColor);
        Assert.Equal(new Rgb(0x30, 0xD1, 0x58), MailHighlightLogic.CustomColor(back));
    }

    [Fact]
    public void Sanitize_repairs_unknown_values_and_bad_colours()
    {
        var s = JsonSerializer.Deserialize<MailSettings>("""{"SelectedHighlight":42,"HighlightColor":7,"HighlightCustomColor":"banana","RecentColors":null}""")!;
        MailHighlightLogic.Sanitize(s);
        Assert.Equal(SelectionHighlight.Glow, s.SelectedHighlight);
        Assert.Equal(MailHighlightColor.Accent, s.HighlightColor);
        Assert.Equal(MailHighlightLogic.DefaultCustomColor, s.HighlightCustomColor);
        Assert.NotNull(s.RecentColors);
    }

    [Fact]
    public void Chips_map_to_choices_both_ways()
    {
        Assert.Equal(new[] { "Glow", "Accent", "White", "None" }, MailHighlightLogic.Choices.Select(c => c.Name));
        foreach (var (value, _) in MailHighlightLogic.Choices)
            Assert.Equal(value, MailHighlightLogic.At(MailHighlightLogic.IndexOf(value)));
        Assert.Equal(SelectionHighlight.Glow, MailHighlightLogic.At(-1));
        Assert.Equal(SelectionHighlight.Glow, MailHighlightLogic.At(9));
    }

    [Theory]
    [InlineData(SelectionHighlight.Glow, true, false, SelectionLook.Glow)]
    [InlineData(SelectionHighlight.Glow, false, false, SelectionLook.None)] // glow off: just the soft fill, no stand-in outline
    [InlineData(SelectionHighlight.Accent, false, false, SelectionLook.AccentOutline)]
    [InlineData(SelectionHighlight.White, true, false, SelectionLook.WhiteOutline)]
    [InlineData(SelectionHighlight.None, true, false, SelectionLook.None)]
    [InlineData(SelectionHighlight.None, true, true, SelectionLook.WhiteOutline)] // high contrast: always the focus outline
    [InlineData(SelectionHighlight.Glow, true, true, SelectionLook.WhiteOutline)]
    public void Resolve_follows_the_choice_and_the_glow_switch(SelectionHighlight choice, bool glowShows, bool hc, SelectionLook expected) =>
        Assert.Equal(expected, MailHighlightLogic.Resolve(choice, glowShows, hc));

    [Fact]
    public void Custom_colour_only_while_custom_is_chosen()
    {
        var s = new MailSettings { HighlightCustomColor = "#FFFF2D55" };
        Assert.Null(MailHighlightLogic.CustomColor(s));
        s.HighlightColor = MailHighlightColor.Custom;
        Assert.Equal(new Rgb(0xFF, 0x2D, 0x55), MailHighlightLogic.CustomColor(s));
        Assert.True(MailHighlightLogic.GlowPalette(new Rgb(0xFF, 0x2D, 0x55)).Count >= 2);
    }
}

public class MailSetupTests
{
    [Fact]
    public void Setup_needs_no_name()
    {
        Assert.Null(MailSetup.Validate("me@example.com", "imap.example.com", "smtp.example.com"));
        Assert.Equal(MailSetup.Problem.Address, MailSetup.Validate("", "imap.example.com", "smtp.example.com"));
        Assert.Equal(MailSetup.Problem.Address, MailSetup.Validate("not an address", "imap.example.com", "smtp.example.com"));
        Assert.Equal(MailSetup.Problem.Servers, MailSetup.Validate("me@example.com", "", "smtp.example.com"));
        Assert.Equal(MailSetup.Problem.Servers, MailSetup.Validate("me@example.com", "imap.example.com", " "));
    }

    [Fact]
    public void Display_name_is_kept_when_the_field_is_not_shown()
    {
        Assert.Equal("", MailSetup.DisplayName("", null));            // new account: no name
        Assert.Equal("Sam Doe", MailSetup.DisplayName("Sam Doe", null)); // existing name kept
        Assert.Equal("Sam", MailSetup.DisplayName("Sam Doe", "  Sam ")); // account settings field
        Assert.Equal("", MailSetup.DisplayName("Sam Doe", ""));         // cleared on purpose
    }

    [Fact]
    public void From_without_a_name_is_the_address_alone()
    {
        Assert.Equal((null, "me@example.com"), MailSetup.From(new MailAccount { Email = "me@example.com" }));
        Assert.Equal((null, "me@example.com"), MailSetup.From(new MailAccount { Email = "me@example.com", DisplayName = "   " }));
        Assert.Equal(("Sam", "me@example.com"), MailSetup.From(new MailAccount { Email = "me@example.com", DisplayName = "Sam" }));
    }
}

public class ScrollbarColorsTests
{
    [Fact]
    public void Oled_thumb_is_subtler_than_dark_and_light_is_dark()
    {
        var oled = ScrollbarColors.Thumb(ScrollbarSurface.Oled);
        var dark = ScrollbarColors.Thumb(ScrollbarSurface.Dark);
        var light = ScrollbarColors.Thumb(ScrollbarSurface.Light);
        Assert.True(oled.R < dark.R && oled.R > 0x60);
        Assert.True(light.R < 0x40);
    }

    [Fact]
    public void Css_has_thin_clear_bars_and_the_gutter()
    {
        var css = ScrollbarColors.Css(ScrollbarSurface.Oled, "#000000");
        Assert.Contains("::-webkit-scrollbar{width:12px", css);
        Assert.Contains("::-webkit-scrollbar-track,::-webkit-scrollbar-corner{background:transparent}", css);
        Assert.Contains("rgba(154,154,160,0.38)", css);
        Assert.Contains("html{background:#000000}", css);
        Assert.DoesNotContain("html{", ScrollbarColors.Css(ScrollbarSurface.Dark));
        Assert.DoesNotContain("html{", ScrollbarColors.Css(ScrollbarSurface.Dark, "nope"));
    }
}
