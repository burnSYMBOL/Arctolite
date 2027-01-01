using Arctolite.Core.Apps.Reader;

namespace Arctolite.Tests;

public class ReaderAidsTests
{
    [Fact]
    public void Curl_starts_flat_and_ends_turned()
    {
        var (fold0, front0, shadow0) = PageCurlMath.At(0, 800);
        Assert.Equal(800, fold0);
        Assert.Equal(800, front0);
        Assert.Equal(0, shadow0, 3);
        var (fold1, front1, _) = PageCurlMath.At(1, 800);
        Assert.Equal(0, fold1, 6);
        Assert.Equal(0, front1, 6);
        var (foldH, frontH, shadowH) = PageCurlMath.At(0.5, 800);
        Assert.Equal(400, foldH, 6);
        Assert.Equal(0, frontH, 6); // the turned half covers the rest
        Assert.True(shadowH > 0.4);
        // The fold only ever moves one way, and the flat front is never past the fold.
        double last = 801;
        for (double t = 0; t <= 1; t += 0.05)
        {
            var (f, fr, _) = PageCurlMath.At(t, 800);
            Assert.True(f <= last + 1e-9);
            Assert.True(fr <= f + 1e-9);
            last = f;
        }
        Assert.Equal(0.5, PageCurlMath.Ease(0.5), 6);
    }

    [Fact]
    public void Page_script_turns_through_the_app_for_the_curl()
    {
        var js = ReaderPage.Script("{}");
        Assert.Contains("C.turn === 'curl' && !force", js);
        Assert.Contains("type: 'turn', dir: 1", js);
        Assert.Contains("type: 'turn', dir: -1", js);
        Assert.Equal(PageTurn.Slide, (PageTurn)0);
    }

    [Fact]
    public void Auto_scroll_speed_follows_swipes_and_the_slider()
    {
        Assert.True(AutoScrollMath.AfterSwipe(40, -100) > 40);   // up: faster
        Assert.True(AutoScrollMath.AfterSwipe(40, 100) < 40);    // down: slower
        Assert.Equal(54, AutoScrollMath.AfterSwipe(40, -100), 0);
        Assert.Equal(AutoScrollMath.Max, AutoScrollMath.AfterSwipe(390, -5000));
        Assert.Equal(AutoScrollMath.Min, AutoScrollMath.AfterSwipe(10, 5000));
        Assert.Equal(AutoScrollMath.Default, AutoScrollMath.Clamp(double.NaN));
        foreach (var v in new[] { 8.0, 20, 40, 150, 400 })
            Assert.Equal(v, AutoScrollMath.FromSlider(AutoScrollMath.ToSlider(v)), 6);
        Assert.Equal(0, AutoScrollMath.ToSlider(1), 6);
        Assert.True(AutoScrollMath.WordsPerMinute(40) > 0);
        var js = ReaderPage.Script("{}");
        Assert.Contains("Math.pow(1.35, -dy / 100)", js); // the same rule as AfterSwipe
        Assert.Contains("type: 'auto'", js);
    }

    [Fact]
    public void Brightness_and_warmth_layers()
    {
        Assert.Equal(0, ScreenTint.DimOpacity(1));
        Assert.Equal(0.5, ScreenTint.DimOpacity(0.5), 6);
        Assert.Equal(0.8, ScreenTint.DimOpacity(0), 6); // never fully black
        Assert.Equal(0, ScreenTint.DimOpacity(double.NaN));
        var none = ScreenTint.Warm(0);
        Assert.Equal(0, none.Opacity);
        var full = ScreenTint.Warm(1);
        Assert.Equal(0.32, full.Opacity, 6);
        Assert.Equal(255, full.R);
        Assert.True(full.G < ScreenTint.Warm(0.2).G);
        Assert.Equal(0, full.B);
    }
}
