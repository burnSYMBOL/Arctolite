using System.Text.Json;
using Arctolite.Core.Apps.Mail;
using Arctolite.Core.Apps.News;
using Arctolite.Core.Tints;

namespace Arctolite.Tests;

public class MailDarkModeTests
{
    static readonly MailDarkPalette Oled = new(new Rgb(0, 0, 0), new Rgb(0x12, 0x12, 0x14), new Rgb(0xFF, 0xFF, 0xFF), new Rgb(0x0A, 0x84, 0xFF));
    static readonly MailDarkPalette Dark = new(new Rgb(0x0B, 0x0B, 0x0D), new Rgb(0x1C, 0x1C, 0x20), new Rgb(0xFF, 0xFF, 0xFF), new Rgb(0x0A, 0x84, 0xFF));

    static double Lum(Rgb c) => AccentContrast.RelativeLuminance(c);

    [Fact]
    public void Applies_only_in_dark_looks_and_follows_the_setting_and_toggle()
    {
        Assert.True(MailDarkMode.Applies(MailDarkBodies.Automatic, lookIsLight: false, flipped: false));
        Assert.False(MailDarkMode.Applies(MailDarkBodies.Automatic, lookIsLight: false, flipped: true)); // "Original colours"
        Assert.False(MailDarkMode.Applies(MailDarkBodies.Automatic, lookIsLight: true, flipped: false));
        Assert.False(MailDarkMode.Applies(MailDarkBodies.Automatic, lookIsLight: true, flipped: true));
        Assert.False(MailDarkMode.Applies(MailDarkBodies.Original, lookIsLight: false, flipped: false));
        Assert.True(MailDarkMode.Applies(MailDarkBodies.Original, lookIsLight: false, flipped: true)); // "Dark colours"
    }

    [Fact]
    public void Setting_defaults_to_automatic_and_bad_numbers_are_repaired()
    {
        var s = new MailSettings();
        Assert.Equal(MailDarkBodies.Automatic, s.DarkBodies);
        s.DarkBodies = (MailDarkBodies)42;
        MailHighlightLogic.Sanitize(s);
        Assert.Equal(MailDarkBodies.Automatic, s.DarkBodies);
        var json = JsonSerializer.Serialize(new MailSettings { DarkBodies = MailDarkBodies.Original });
        Assert.Contains("\"DarkBodies\":1", json); // saved as a number: never renumber
    }

    [Fact]
    public void White_backgrounds_become_the_theme_background()
    {
        Assert.Equal(Oled.Background, new MailDarkMode(Oled).Background(new Rgb(255, 255, 255)));
        Assert.Equal(Dark.Background, new MailDarkMode(Dark).Background(new Rgb(255, 255, 255)));
    }

    [Fact]
    public void Off_white_cards_are_lifted_and_keep_their_order()
    {
        var d = new MailDarkMode(Oled);
        var f5 = d.Background(new Rgb(0xF5, 0xF5, 0xF5));
        var ee = d.Background(new Rgb(0xEE, 0xEE, 0xEE));
        var cc = d.Background(new Rgb(0xCC, 0xCC, 0xCC));
        Assert.True(Lum(f5) > 0, "a light grey box stays distinguishable from the page");
        Assert.True(Lum(ee) > Lum(f5));
        Assert.True(Lum(cc) > Lum(ee));
        Assert.True(Lum(cc) < 0.06, "still a dark surface");
    }

    [Fact]
    public void Tinted_light_backgrounds_go_dark_but_keep_their_hue()
    {
        var d = new MailDarkMode(Dark);
        var paleYellow = d.Background(new Rgb(0xFF, 0xF8, 0xE1));
        Assert.True(Lum(paleYellow) < 0.08);
        Assert.True(paleYellow.R > paleYellow.B, "still yellowish");
    }

    [Fact]
    public void Dark_and_saturated_mid_backgrounds_are_kept()
    {
        var d = new MailDarkMode(Oled);
        var button = new Rgb(0x0A, 0x84, 0xFF); // a blue button (luminance ~0.23)
        Assert.Equal(button, d.Background(button));
        var header = new Rgb(0x22, 0x22, 0x22);
        Assert.Equal(header, d.Background(header));
        Assert.True(Lum(new Rgb(0xA0, 0xA0, 0xA0)) >= MailDarkMode.GreyBackground);
        Assert.NotEqual(new Rgb(0xA0, 0xA0, 0xA0), d.Background(new Rgb(0xA0, 0xA0, 0xA0))); // greys go dark sooner
    }

    [Fact]
    public void Dark_text_becomes_readable_and_light_text_is_kept()
    {
        foreach (var p in new[] { Oled, Dark })
        {
            var d = new MailDarkMode(p);
            Assert.Equal(p.Text, d.Text(new Rgb(0, 0, 0)));
            Assert.Equal(p.Text, d.Text(new Rgb(0x33, 0x33, 0x33)));
            foreach (var c in new[] { new Rgb(0x66, 0x66, 0x66), new Rgb(0xCC, 0, 0), new Rgb(0x1A, 0x0D, 0xAB), new Rgb(0x00, 0x66, 0x00) })
                Assert.True(AccentContrast.ContrastRatio(d.Text(c), p.Background) >= MailDarkMode.MinTextContrast, $"{c} → {d.Text(c)}");
            Assert.Equal(new Rgb(255, 255, 255), d.Text(new Rgb(255, 255, 255)));
            Assert.Equal(new Rgb(0xCC, 0xCC, 0xCC), d.Text(new Rgb(0xCC, 0xCC, 0xCC)));
        }
    }

    [Fact]
    public void Coloured_text_keeps_its_hue()
    {
        var red = new MailDarkMode(Oled).Text(new Rgb(0x99, 0, 0));
        Assert.True(red.R > red.G && red.R > red.B);
        var link = new MailDarkMode(Oled).Text(new Rgb(0x1A, 0x0D, 0xAB));
        Assert.True(link.B > link.R && link.B > link.G);
    }

    [Fact]
    public void Links_use_the_accent_when_readable_else_a_lighter_accent()
    {
        var d = new MailDarkMode(Oled);
        var accent = new Rgb(0x0A, 0x84, 0xFF);
        Assert.Equal(accent, d.Link(accent));
        var navy = new Rgb(0x00, 0x00, 0x80);
        Assert.True(AccentContrast.ContrastRatio(d.Link(navy), Oled.Background) >= MailDarkMode.MinTextContrast);
    }

    [Theory]
    [InlineData("#fff", 255, 255, 255, 1)]
    [InlineData("#FFFFFF", 255, 255, 255, 1)]
    [InlineData("#00000080", 0, 0, 0, 0.502)]
    [InlineData("rgb(255, 0, 0)", 255, 0, 0, 1)]
    [InlineData("rgba(0,0,255,.5)", 0, 0, 255, 0.5)]
    [InlineData("rgb(100% 0% 0% / 50%)", 255, 0, 0, 0.5)]
    [InlineData("hsl(120, 100%, 25%)", 0, 128, 0, 1)]
    [InlineData("WhiteSmoke", 245, 245, 245, 1)]
    public void Parses_css_colours(string text, int r, int g, int b, double a)
    {
        Assert.True(MailDarkMode.TryParse(text, out var c, out var alpha));
        Assert.Equal(new Rgb((byte)r, (byte)g, (byte)b), c);
        Assert.Equal(a, alpha, 2);
    }

    [Theory]
    [InlineData("solid")]
    [InlineData("none")]
    [InlineData("transparent")]
    [InlineData("#ggg")]
    [InlineData("rgb(1,2)")]
    public void Ignores_non_colours(string text) => Assert.False(MailDarkMode.TryParse(text, out _, out _));

    [Fact]
    public void Css_rewrites_backgrounds_text_and_borders_but_not_pictures_or_other_properties()
    {
        var d = new MailDarkMode(Oled);
        var css = d.Css("body{background:#ffffff url(https://x/white.png) no-repeat;color:#000;border:1px solid #dddddd;border-radius:4px;width:600px}.btn{background-color:#0a84ff;color:white}");
        Assert.Contains("background:#000000 url(https://x/white.png) no-repeat", css);
        Assert.Contains("color:#FFFFFF", css);
        Assert.DoesNotContain("#dddddd", css);
        Assert.Contains("border-radius:4px", css);
        Assert.Contains("background-color:#0a84ff", css); // kept: a saturated button
        Assert.Contains("color:white", css);              // kept: already readable
    }

    [Fact]
    public void Css_keeps_alpha_and_important()
    {
        var d = new MailDarkMode(Oled);
        var css = d.Css("background-color: rgba(255,255,255,0.5) !important");
        Assert.Contains("rgba(0,0,0,0.5) !important", css);
    }

    [Fact]
    public void Css_does_not_touch_custom_properties_or_lookalike_names()
    {
        var d = new MailDarkMode(Oled);
        Assert.Equal("--brand-color:#fff;", d.Css("--brand-color:#fff;"));
        Assert.Equal("background-position:center", d.Css("background-position:center"));
    }

    [Fact]
    public void Layout_attributes_are_recoloured()
    {
        var d = new MailDarkMode(Oled);
        Assert.Equal("#000000", d.Attribute("td", "bgcolor", "#FFFFFF"));
        Assert.Equal("#000000", d.Attribute("table", "bgcolor", "ffffff")); // legacy, no #
        Assert.Equal("#FFFFFF", d.Attribute("font", "color", "black"));
        Assert.Equal("left", d.Attribute("td", "align", "left"));
        Assert.Equal("#336699", d.Attribute("td", "bgcolor", "#336699"));
    }

    [Fact]
    public void Sanitizer_recolours_style_blocks_attributes_and_inline_styles_and_keeps_images()
    {
        var html = "<html><head><style>.card{background:#f4f4f4;color:#333}</style></head><body bgcolor=\"#ffffff\">" +
                   "<table bgcolor=\"#ffffff\"><tr><td style=\"background-color:#FFF;color:#000\"><font color=\"#000000\">Hi</font>" +
                   "<img src=\"https://x/logo.png\" style=\"background:#fff\"></td></tr></table></body></html>";
        var dark = HtmlSanitizer.Clean(html, new SanitizeOptions { KeepStyles = true, KeepLayout = true, Recolor = new MailDarkMode(Oled) });
        var original = HtmlSanitizer.Clean(html, SanitizeOptions.Mail);
        Assert.Contains("bgcolor=\"#ffffff\"", original);
        Assert.Contains("bgcolor=\"#000000\"", dark);
        Assert.Contains("background-color:#000000", dark);
        Assert.Contains("font color=\"#FFFFFF\"", dark);
        Assert.DoesNotContain("#f4f4f4", dark);
        Assert.Contains("src=\"https://x/logo.png\"", dark);
    }

    [Fact]
    public void Base_css_sets_a_dark_scheme_on_the_theme_background()
    {
        var css = new MailDarkMode(Oled).BaseCss(new Rgb(0x0A, 0x84, 0xFF));
        Assert.Contains("color-scheme:dark", css);
        Assert.Contains("background:#000000 !important", css);
        Assert.Contains("a{color:#0A84FF}", css);
    }

    [Fact]
    public void Pictures_and_quoted_strings_are_never_recoloured()
    {
        var d = new MailDarkMode(Oled);
        Assert.Equal("background:url(\"a)white.png\") #000000", d.Css("background:url(\"a)white.png\") white"));
        Assert.Equal("background-image:image-set(\"white.png\" 1x)", d.Css("background-image:image-set(\"white.png\" 1x)"));
        Assert.Equal("background:url(white.png", d.Css("background:url(white.png")); // unclosed: kept to the end
        Assert.Equal("background:url('#fff.png')", d.Css("background:url('#fff.png')"));
    }

    [Fact]
    public void Malformed_and_huge_css_is_handled_quickly()
    {
        var d = new MailDarkMode(Oled);
        foreach (var bad in new[] { "color:", "color:rgb(", "background:#", "color:\"", "border:1px solid hsl(", "{{{;;;}}}color", "color:#ffffffffffff" })
            d.Css(bad); // no exception
        var big = string.Concat(Enumerable.Repeat("td{color:#333;background:rgb(255,255,255 border:1px solid url(x", 20000))
                  + new string('a', 200_000) + "-" + new string('(', 100_000);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        d.Css(big);
        HtmlSanitizer.Clean("<table bgcolor=\"#fff\" style=\"" + big.Replace("\"", "") + "\"><tr><td>x</td></tr></table>",
            new SanitizeOptions { KeepStyles = true, KeepLayout = true, Recolor = d });
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), sw.Elapsed.ToString());
    }
}
