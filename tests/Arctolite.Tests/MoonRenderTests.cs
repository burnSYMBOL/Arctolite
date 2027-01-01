using Arctolite.Core.Apps.Almanac;

namespace Arctolite.Tests;

public class MoonRenderTests
{
    /// <summary>A flat mid-grey "moon" (64 × 32) so only the lighting decides what's bright.</summary>
    static MoonTexture Grey()
    {
        var px = Enumerable.Repeat((byte)170, 64 * 32 * 3).ToArray();
        return new MoonTexture(px, 64, 32, 64 * 3, 3, bgr: false);
    }

    static double Brightness(byte[] img, int size, double fx, double fy)
    {
        int x = (int)(fx * size), y = (int)(fy * size);
        return img[(y * size + x) * 4 + 2];
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(0.75)]
    [InlineData(1.0)]
    public void LitShareFollowsTheIllumination(double k)
    {
        var img = MoonRender.Render(Grey(), 200, new MoonRender.Request(k, 270, 0, false), out int size);
        Assert.Equal(200, size);
        // The disc's lit share (by area) is the illuminated fraction; the inner 95 % of the disc is measured.
        Assert.InRange(MoonRender.LitShare(img, size, 200), k - 0.07, k + 0.07);
    }

    [Fact]
    public void BrightLimbFacesTheGivenAngle()
    {
        // 270° counter-clockwise from up = the right: a waxing moon from the north.
        var right = MoonRender.Render(Grey(), 100, new MoonRender.Request(0.3, 270, 0, false), out int s);
        Assert.True(Brightness(right, s, 0.85, 0.5) > 80);
        Assert.True(Brightness(right, s, 0.15, 0.5) < 40);
        var left = MoonRender.Render(Grey(), 100, new MoonRender.Request(0.3, 90, 0, false), out _);
        Assert.True(Brightness(left, s, 0.15, 0.5) > 80);
        Assert.True(Brightness(left, s, 0.85, 0.5) < 40);
        var up = MoonRender.Render(Grey(), 100, new MoonRender.Request(0.3, 0, 0, false), out _);
        Assert.True(Brightness(up, s, 0.5, 0.15) > 80);
        Assert.True(Brightness(up, s, 0.5, 0.85) < 40);
    }

    [Fact]
    public void NewMoonShowsOnlyFaintEarthshineAndFullMoonIsEvenlyBright()
    {
        var n = MoonRender.Render(Grey(), 120, new MoonRender.Request(0, 270, 0, false), out int s);
        double centre = Brightness(n, s, 0.5, 0.5);
        Assert.InRange(centre, 3, 45); // visible but dim
        var f = MoonRender.Render(Grey(), 120, new MoonRender.Request(1, 270, 0, false), out _);
        double mid = Brightness(f, s, 0.5, 0.5), edge = Brightness(f, s, 0.9, 0.5);
        Assert.True(mid > 150);
        // Lommel–Seeliger: the full Moon is nearly flat, with only gentle limb darkening.
        Assert.InRange(edge / mid, 0.8, 1.0);
    }

    [Fact]
    public void GlowWidensTheImageAndIsTransparentAtTheCorners()
    {
        var img = MoonRender.Render(Grey(), 100, new MoonRender.Request(1, 270, 0, true), out int s);
        Assert.Equal(MoonRender.ImageSize(100, true), s);
        Assert.True(s > 100);
        Assert.Equal(0, img[3]); // top-left corner alpha
        Assert.True(img[(s / 2 * s + (s / 2 + 52)) * 4 + 3] > 0); // just outside the disc: some glow
    }

    [Fact]
    public void RequestsQuantizeToCacheSteps()
    {
        var a = new MoonRender.Request(0.5012, 270.9, -0.6, true).Quantized();
        var b = new MoonRender.Request(0.4991, 269.4, 359.9, true).Quantized();
        Assert.Equal(a, b);
        Assert.Equal(0.5, a.Illumination);
        Assert.Equal(270, a.LimbAngle);
        Assert.Equal(0, a.NorthAngle);
    }

    [Fact]
    public void MipLevelMatchesTheDiscSize()
    {
        var px = new byte[2048 * 1024 * 3];
        var tex = new MoonTexture(px, 2048, 1024, 2048 * 3, 3, bgr: false);
        Assert.Equal(0, tex.LevelFor(1000));
        Assert.True(tex.LevelFor(40) >= 4);
    }
}
