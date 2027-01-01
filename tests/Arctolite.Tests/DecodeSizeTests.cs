using Arctolite.Core.Imaging;

namespace Arctolite.Tests;

/// <summary>3.18: pictures decoded at the size they're shown (never smaller than the screen needs, never above the source).</summary>
public class DecodeSizeTests
{
    [Fact]
    public void Pixels_scale_by_dpi_with_headroom()
    {
        Assert.Equal(100, DecodeSize.Pixels(100, 1.0, 1.0));
        Assert.Equal(150, DecodeSize.Pixels(100, 1.5, 1.0));
        Assert.Equal(115, DecodeSize.Pixels(100, 1.0));
        Assert.Equal(0, DecodeSize.Pixels(0, 1.5));
        Assert.Equal(0, DecodeSize.Pixels(double.NaN, 1.5));
        Assert.Equal(10, DecodeSize.Pixels(10, double.NaN, 1.0)); // bad scale = 100 %
    }

    [Fact]
    public void Big_photo_in_small_box_decodes_by_width()
    {
        // 6000×4000 shown Uniform in 300×300 at 150 %: 450 px wide on screen (+15 %).
        var (w, h) = DecodeSize.For(6000, 4000, 300, 300, 1.5);
        Assert.Equal(518, w);
        Assert.Equal(0, h);
    }

    [Fact]
    public void Portrait_decodes_by_height_so_the_short_side_never_rounds_down()
    {
        // 3000×6000 in 200×200 Uniform at 100 %: 100×200 shown.
        var (w, h) = DecodeSize.For(3000, 6000, 200, 200, 1.0, headroom: 1.0);
        Assert.Equal(0, w);
        Assert.Equal(200, h);
    }

    [Fact]
    public void Fill_covers_the_whole_box()
    {
        // 4000×2000 UniformToFill in 300×300: the height fills (300), so the width is 600.
        var (w, h) = DecodeSize.For(4000, 2000, 300, 300, 1.0, FitMode.Fill, headroom: 1.0);
        Assert.Equal(600, w);
        Assert.Equal(0, h);
    }

    [Fact]
    public void Never_upscales_or_decodes_small_sources_twice()
    {
        Assert.Equal((0, 0), DecodeSize.For(200, 200, 300, 300, 1.0));
        Assert.Equal((0, 0), DecodeSize.For(400, 400, 300, 300, 2.0)); // needs 690 > 400: full size
        Assert.Equal((0, 0), DecodeSize.For(0, 0, 300, 300, 1.0));     // unknown source
        Assert.Equal((0, 0), DecodeSize.For(4000, 3000, 0, 0, 1.0));   // unknown box
    }

    [Fact]
    public void Only_one_side_given_uses_that_side()
    {
        Assert.Equal((230, 0), DecodeSize.For(4000, 3000, 200, double.PositiveInfinity, 1.0));
        // Height only, landscape: width = 150 × 4/3 = 200 (+15 %) = 230.
        Assert.Equal((230, 0), DecodeSize.For(4000, 3000, 0, 150, 1.0));
    }

    [Fact]
    public void Stretch_uses_the_axis_that_needs_more()
    {
        var (w, h) = DecodeSize.For(1000, 1000, 100, 400, 1.0, FitMode.Stretch, headroom: 1.0);
        Assert.Equal((0, 400), (w, h));
    }

    [Fact]
    public void Wallpaper_decodes_at_monitor_size()
    {
        // 8K picture on a 1920×1080 screen: Fill → width 1920 (16:9 both).
        Assert.Equal((1920, 0), DecodeSize.Wallpaper(7680, 4320, 1920, 1080));
        // 4:3 picture on 16:9: width fills → 1920, height 1440 (cropped): decode width 1920.
        Assert.Equal((1920, 0), DecodeSize.Wallpaper(4000, 3000, 1920, 1080));
        // A 1080p picture on a 4K screen: full size.
        Assert.Equal((0, 0), DecodeSize.Wallpaper(1920, 1080, 3840, 2160));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    [InlineData(8, true)]
    public void Exif_quarter_turns_swap_axes(int o, bool swaps) => Assert.Equal(swaps, DecodeSize.SwapsAxes(o));

    [Theory]
    [InlineData(10, 16)]
    [InlineData(64, 64)]
    [InlineData(65, 80)]
    [InlineData(100, 128)]
    [InlineData(200, 256)]
    [InlineData(900, 256)]
    [InlineData(0, 256)]
    public void Buckets_round_up(int px, int bucket) => Assert.Equal(bucket, DecodeSize.Bucket(px));

    [Fact]
    public void Square_is_capped_by_the_source()
    {
        Assert.Equal(83, DecodeSize.Square(48, 1.5));
        Assert.Equal(64, DecodeSize.Square(96, 2, max: 64));
    }

    [Fact]
    public void Memory_math() => Assert.Equal(6000L * 4000 * 4, DecodeSize.Bytes(6000, 4000));
}
