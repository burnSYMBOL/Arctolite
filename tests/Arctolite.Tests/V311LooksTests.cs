using Arctolite.Core.Apps.AI;
using Arctolite.Core.Tints;

namespace Arctolite.Tests;

/// <summary>3.11 looks: the black accent stays black (and readable), and the collapsed model list.</summary>
public class V311LooksTests
{
    static readonly Rgb Black = new(0, 0, 0), Blue = new(0x15, 0xCE, 0xEB), Navy = new(0x0A, 0x10, 0x30), Orange = new(0xFF, 0x95, 0x00);

    [Fact]
    public void BlackAccentIsPaintedPlainWithAnOutlineOnlyOnDarkBackgrounds()
    {
        Assert.True(AccentContrast.IsDark(Black));
        Assert.True(AccentContrast.PlainFill(Black));
        Assert.True(AccentContrast.IsDark(Navy));
        Assert.False(AccentContrast.IsDark(Blue));
        Assert.False(AccentContrast.IsDark(Orange));
        // Dark and OLED backgrounds: an outline; a light background shows black well on its own.
        Assert.True(AccentContrast.NeedsOutline(Black, darkBackground: true));
        Assert.False(AccentContrast.NeedsOutline(Black, darkBackground: false));
        Assert.False(AccentContrast.NeedsOutline(Blue, darkBackground: true));
        Assert.Equal(0x40, AccentContrast.OutlineAlpha); // white at 25%
    }

    [Fact]
    public void BlackAccentKeepsItsColourAndWhiteText()
    {
        // Nothing lightens the solid accent: with the animation off it's exactly black, and its text is white.
        Assert.Equal(Black, AccentMotion.Solid(Core.Settings.AccentAnimation.Off, new[] { Black }, Black, 3.2));
        Assert.True(AccentMotion.WhiteTextFor(Core.Settings.AccentAnimation.Off, new[] { Black }, Black));
        Assert.Equal(Black, AccentMotion.Readable(Black, whiteText: true));
        Assert.True(ColorMath.TryParseHex(Core.Settings.GeneralSettings.BlackAccent, out var parsed));
        Assert.Equal(Black, parsed);
    }

    [Fact]
    public void SoftAccentIsALightWashForBlackOnDark()
    {
        Assert.Equal((new Rgb(255, 255, 255), AccentContrast.DarkSoftAlpha), AccentContrast.Soft(Black, darkBackground: true));
        Assert.Equal((Black, AccentContrast.SoftAlpha), AccentContrast.Soft(Black, darkBackground: false));
        Assert.Equal((Blue, AccentContrast.SoftAlpha), AccentContrast.Soft(Blue, darkBackground: true));
    }

    [Fact]
    public void AccentInkStaysTheAccentUnlessItWouldVanish()
    {
        // Black on dark/OLED: near-white ink; on the light look black is fine.
        Assert.Equal(AccentContrast.InkOnDark, AccentContrast.Ink(Black, darkBackground: true));
        Assert.Equal(Black, AccentContrast.Ink(Black, darkBackground: false));
        Assert.Equal(AccentContrast.InkOnDark, AccentContrast.Ink(Navy, darkBackground: true));
        // Bright accents keep their colour on both looks (the iOS-style swatches and Arctolite blue).
        foreach (var c in new[] { Blue, Orange, new Rgb(0x34, 0xC7, 0x59), new Rgb(0x00, 0x7A, 0xFF), new Rgb(0xFF, 0x2D, 0x55) })
        {
            Assert.Equal(c, AccentContrast.Ink(c, darkBackground: true));
            Assert.Equal(c, AccentContrast.Ink(c, darkBackground: false));
        }
        // White or pale yellow on the light look: near-black ink.
        Assert.Equal(AccentContrast.InkOnLight, AccentContrast.Ink(new Rgb(255, 255, 255), darkBackground: false));
        Assert.Equal(AccentContrast.InkOnLight, AccentContrast.Ink(new Rgb(0xFF, 0xF4, 0xB0), darkBackground: false));
        // Whatever comes out stands out from its background.
        foreach (var c in new[] { Black, Navy, Blue, Orange, new Rgb(255, 255, 255), new Rgb(0x48, 0x48, 0x4A) })
        {
            Assert.True(AccentContrast.ContrastRatio(AccentContrast.Ink(c, true), AccentContrast.DarkSurface) >= AccentContrast.MinInkContrast);
            Assert.True(AccentContrast.ContrastRatio(AccentContrast.Ink(c, false), AccentContrast.LightSurface) >= AccentContrast.MinInkContrast);
        }
    }

    [Fact]
    public void ContrastRatioFollowsWcag()
    {
        Assert.Equal(21, AccentContrast.ContrastRatio(Black, new Rgb(255, 255, 255)), 1);
        Assert.Equal(1, AccentContrast.ContrastRatio(Blue, Blue), 3);
        Assert.Equal(AccentContrast.ContrastRatio(Black, Blue), AccentContrast.ContrastRatio(Blue, Black), 6);
        Assert.Equal(0, AccentContrast.RelativeLuminance(Black), 6);
        Assert.Equal(1, AccentContrast.RelativeLuminance(new Rgb(255, 255, 255)), 6);
    }

    static IReadOnlyList<AIModelInfo> Visible(bool expanded, string? query, string? selected, params string[] installed) =>
        ModelShortList.Visible(ModelCatalog.All, m => m.Key, expanded, query, selected, k => installed.Contains(k),
            (m, q) => m.Name.Contains(q, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void CollapsedModelListShowsOnlyGemma3PlusPickedAndInstalled()
    {
        Assert.Equal("gemma3-1b", ModelCatalog.DefaultKey);
        // Nothing installed, Gemma 3 1B picked: just Gemma 3 1B.
        var only = Visible(false, "", "gemma3-1b");
        Assert.Equal(new[] { "gemma3-1b" }, only.Select(m => m.Key));
        Assert.Equal("Gemma 3 1B", only[0].Name);
        // Another model picked and one downloaded: those too, in catalogue order (Gemma 3 1B first).
        var other = ModelCatalog.All[^1].Key;
        var installed = ModelCatalog.All[3].Key;
        var some = Visible(false, null, other, installed);
        Assert.Equal(new[] { "gemma3-1b", installed, other }, some.Select(m => m.Key));
        // Keys compare without case; an unknown or empty pick adds nothing.
        Assert.Single(Visible(false, "", "GEMMA3-1B"));
        Assert.Single(Visible(false, "", null));
        Assert.Single(Visible(false, "  ", "no-such-model"));
    }

    [Fact]
    public void ExpandedOrSearchedModelListShowsEverythingThatMatches()
    {
        int total = ModelCatalog.All.Count;
        Assert.True(total > 40);
        Assert.Equal(total, Visible(true, "", "gemma3-1b").Count);
        Assert.Equal(total, Visible(true, null, null).Count);
        // A search looks through every model even while collapsed.
        var qwen = Visible(false, "qwen", "gemma3-1b");
        Assert.True(qwen.Count > 1);
        Assert.All(qwen, m => Assert.Contains("qwen", m.Name, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(qwen, m => m.Key == "gemma3-1b");
        Assert.Empty(Visible(true, "zzz-nothing", null));
        // No matcher: a search keeps everything.
        Assert.Equal(total, ModelShortList.Visible(ModelCatalog.All, m => m.Key, false, "x", null).Count);
    }

    [Fact]
    public void ModelListExpanderSaysHowManyModelsThereAre()
    {
        Assert.True(ModelShortList.Collapsed(false, ""));
        Assert.True(ModelShortList.Collapsed(false, null));
        Assert.False(ModelShortList.Collapsed(true, ""));
        Assert.False(ModelShortList.Collapsed(false, "gem"));
        Assert.Equal("Show all models (54)", ModelShortList.ExpanderText(false, 54));
        Assert.Equal("Show fewer models", ModelShortList.ExpanderText(true, 54));
        Assert.True(ModelShortList.Keeps("gemma3-1b", null));
        Assert.True(ModelShortList.Keeps("qwen3-4b", "qwen3-4b"));
        Assert.True(ModelShortList.Keeps("qwen3-4b", null, k => k == "qwen3-4b"));
        Assert.False(ModelShortList.Keeps("qwen3-4b", "gemma3-1b", _ => false));
    }
}
