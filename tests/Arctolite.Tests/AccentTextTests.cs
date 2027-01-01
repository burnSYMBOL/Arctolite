using Arctolite.Core.Tints;

namespace Arctolite.Tests;

/// <summary>3.20.1: the readable accent for text (Arctolite AI showed black text on black with a black accent).</summary>
public class AccentTextTests
{
    static readonly Rgb Black = new(0, 0, 0), White = new(255, 255, 255), Oled = new(0, 0, 0),
        Dark = new(0x1C, 0x1C, 0x1E), Light = new(0xF2, 0xF2, 0xF7);

    static double Hue(Rgb c) => ColorMath.ToHsv(c).H;

    [Fact]
    public void BlackAccentOnOledAndDarkBecomesTheLightTextColour()
    {
        Assert.Equal(AccentContrast.InkOnDark, AccentContrast.Readable(Black, Oled));
        Assert.Equal(AccentContrast.InkOnDark, AccentContrast.Readable(Black, Dark));
        Assert.Equal(AccentContrast.InkOnDark, AccentContrast.ReadableText(Black, darkBackground: true));
        Assert.True(AccentContrast.ContrastRatio(AccentContrast.ReadableText(Black, true), Oled) >= 3);
    }

    [Fact]
    public void BlackAccentOnLightStaysBlack()
    {
        Assert.Equal(Black, AccentContrast.Readable(Black, Light));
        Assert.Equal(Black, AccentContrast.ReadableText(Black, darkBackground: false));
    }

    [Fact]
    public void WhiteAccentOnLightBecomesDarkAndStaysWhiteOnDark()
    {
        Assert.Equal(AccentContrast.InkOnLight, AccentContrast.ReadableText(White, darkBackground: false));
        Assert.Equal(White, AccentContrast.ReadableText(White, darkBackground: true));
    }

    [Theory]
    [InlineData(0x0A, 0x84, 0xFF)] // Arctolite/iOS blue
    [InlineData(0xFF, 0x3B, 0x30)] // red
    [InlineData(0xAF, 0x52, 0xDE)] // purple
    public void MidColoursAreUnchangedOnDark(byte r, byte g, byte b)
    {
        var c = new Rgb(r, g, b);
        Assert.Equal(c, AccentContrast.ReadableText(c, darkBackground: true));
        Assert.Equal(c, AccentContrast.Readable(c, Oled));
    }

    [Fact]
    public void MidBlueIsUnchangedOnLight()
    {
        var c = new Rgb(0x00, 0x5F, 0xCC);
        Assert.Equal(c, AccentContrast.ReadableText(c, darkBackground: false));
    }

    [Fact]
    public void DeepNavyIsLightenedOnDarkKeepingItsHue()
    {
        var navy = new Rgb(0x0A, 0x10, 0x60);
        var r = AccentContrast.ReadableText(navy, darkBackground: true);
        Assert.NotEqual(navy, r);
        Assert.True(AccentContrast.ContrastRatio(r, Dark) >= 3);
        Assert.InRange(Hue(r), Hue(navy) - 3, Hue(navy) + 3);
        Assert.True(AccentContrast.RelativeLuminance(r) > AccentContrast.RelativeLuminance(navy));
    }

    [Fact]
    public void YellowIsDarkenedOnLightKeepingItsHue()
    {
        var yellow = new Rgb(0xFF, 0xCC, 0x00);
        var r = AccentContrast.ReadableText(yellow, darkBackground: false);
        Assert.True(AccentContrast.ContrastRatio(r, White) >= 3);
        Assert.InRange(Hue(r), Hue(yellow) - 3, Hue(yellow) + 3);
        Assert.True(AccentContrast.RelativeLuminance(r) < AccentContrast.RelativeLuminance(yellow));
    }

    [Fact]
    public void DarkGreyAccentOnDarkBecomesTheTextColourNotMuddyGrey()
    {
        Assert.Equal(AccentContrast.InkOnDark, AccentContrast.ReadableText(new Rgb(0x30, 0x30, 0x30), darkBackground: true));
    }
}
