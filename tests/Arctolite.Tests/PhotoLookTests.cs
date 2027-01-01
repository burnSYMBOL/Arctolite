using Arctolite.Core.Apps.Photos;
using Xunit;

namespace Arctolite.Tests;

/// <summary>The newer half of the photo editor: filters, curves, detail, repairs, and edits kept by older versions.</summary>
public class PhotoLookTests
{
    static byte[] Picture(int w, int h, Func<int, int, (int R, int G, int B)> at) { var b = new byte[w * h * 4]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { var (r, g, q) = at(x, y); int p = (y * w + x) * 4; b[p] = (byte)Math.Clamp(q, 0, 255); b[p + 1] = (byte)Math.Clamp(g, 0, 255); b[p + 2] = (byte)Math.Clamp(r, 0, 255); b[p + 3] = 255; } return b; }
    static byte[] Render(byte[] px, int w, int h, EditRecipe r) => PhotoEdit.Render(px, w, h, r).pixels;
    static (int R, int G, int B) At(byte[] px, int w, int x, int y) { int p = (y * w + x) * 4; return (px[p + 2], px[p + 1], px[p]); }

    [Fact]
    public void AnOldEditOpensAndNothingNewIsWrittenIntoIt()
    {
        var old = EditRecipe.FromJson("""{"Version":1,"QuarterTurns":1,"FlipH":false,"Straighten":2,"Crop":{"X":0.1,"Y":0,"W":0.5,"H":0.5},"Aspect":0,"Exposure":0.5,"Brightness":0,"Contrast":10,"Highlights":0,"Shadows":0,"Saturation":0,"Vibrance":0,"Warmth":0,"Tint":0}""")!;
        Assert.Equal(0.5, old.Exposure); Assert.False(old.HasLook); Assert.False(old.HasRepairs); foreach (var k in new[] { "Filter", "Curve", "Sharpen", "Spots", "Perspective", "Noise" }) Assert.DoesNotContain(k, old.ToJson());
        var full = old with { Filter = "noir", FilterLess = 20, Curve = "0,0;100,140;255,255", Sharpen = 40, Spots = "0.5,0.5,0.02,0.1,0", PerspectiveY = 20 }; Assert.Equal(full, EditRecipe.FromJson(full.ToJson()));
        var bad = EditRecipe.FromJson("""{"Filter":"nonsense","Curve":"abc","Spots":"9,9,9,9,9;x","Noise":900}""")!; Assert.Null(bad.Filter); Assert.Null(bad.Curve); Assert.Null(bad.Spots); Assert.Equal(100, bad.Noise);
    }

    [Fact]
    public void FiltersChangeThePictureAndTheirStrengthCounts()
    {
        var px = Picture(64, 64, (x, y) => (x * 4, y * 4, 128)); foreach (var f in PhotoLook.Filters) { var o = Render(px, 64, 64, EditRecipe.None with { Filter = f.Key }); Assert.False(o.AsSpan().SequenceEqual(px), f.Name); Assert.True(Render(px, 64, 64, EditRecipe.None with { Filter = f.Key, FilterLess = 100 }).AsSpan().SequenceEqual(px)); if (f.Key is "mono" or "noir") { var c = At(o, 64, 40, 10); Assert.Equal(c.R, c.G); Assert.Equal(c.G, c.B); } }
        var half = At(Render(px, 64, 64, EditRecipe.None with { Filter = "mono", FilterLess = 50 }), 64, 60, 5); Assert.True(half.R > half.G);
    }

    [Fact]
    public void CurvesNeverTurnBackAndLevelsReachTheEnds()
    {
        var lut = ToneCurves.Lut("0,0;60,20;128,128;200,240;255,255"); for (int i = 1; i < 256; i++) Assert.True(lut[i] >= lut[i - 1]); Assert.Equal(128 / 255f, lut[128], 2); Assert.Null(ToneCurves.Text(ToneCurves.Points(null)));
        var px = Picture(256, 4, (x, _) => (x, x, x)); var o = Render(px, 256, 4, EditRecipe.None with { BlackPoint = 50, WhitePoint = 50 }); Assert.Equal(0, At(o, 256, 30, 1).R); Assert.Equal(255, At(o, 256, 225, 1).R); var red = Render(px, 256, 4, EditRecipe.None with { CurveRed = "0,0;128,200;255,255" }); Assert.True(At(red, 256, 128, 1).R > 190 && At(red, 256, 128, 1).G == 128);
    }

    [Fact]
    public void DetailSharpensEdgesAndCalmsNoise()
    {
        var edge = Picture(400, 300, (x, _) => x < 200 ? (90, 90, 90) : (160, 160, 160)); var s = Render(edge, 400, 300, EditRecipe.None with { Sharpen = 80 }); Assert.True(At(s, 400, 200, 150).R > 165 && At(s, 400, 199, 150).R < 85); Assert.InRange(At(s, 400, 100, 150).R, 89, 91);
        var rnd = new Random(4); var noisy = Picture(400, 300, (x, _) => { int v = (x < 200 ? 90 : 170) + rnd.Next(-14, 15); return (v, v + rnd.Next(-8, 9), v); }); var c = Render(noisy, 400, 300, EditRecipe.None with { Noise = 80 }); double Spread(byte[] b) { double sum = 0, sq = 0; int n = 0; for (int y = 50; y < 250; y++) for (int x = 40; x < 160; x++) { double v = At(b, 400, x, y).R; sum += v; sq += v * v; n++; } return Math.Sqrt(sq / n - sum / n * (sum / n)); }
        Assert.True(Spread(c) < Spread(noisy) * 0.5, $"{Spread(c)} {Spread(noisy)}"); Assert.True(At(c, 400, 230, 150).R - At(c, 400, 170, 150).R > 60);
        var v = Render(edge, 400, 300, EditRecipe.None with { Vignette = 100 }); Assert.True(At(v, 400, 0, 0).R < 40 && At(v, 400, 199, 150).R == 90);
    }

    [Fact]
    public void ASpotDisappearsWithoutAnEdge()
    {
        (int, int, int) Sky(int x, int y) => (60 + x / 8, 110 + y / 8, 200); var px = Picture(600, 400, (x, y) => (x - 300) * (x - 300) + (y - 200) * (y - 200) < 12 * 12 ? (20, 20, 20) : Sky(x, y)); var (dx, dy) = PhotoRepair.FindSource(px, 600, 400, 300, 200, 20);
        var o = Render(px, 600, 400, EditRecipe.None with { Spots = PhotoRepair.Text([[0.5, 0.5, 20 / 600.0, dx / 600, dy / 600]]) }); for (int y = 178; y <= 222; y += 2) for (int x = 278; x <= 322; x += 2) { var (r, g, b) = Sky(x, y); var a = At(o, 600, x, y); Assert.True(Math.Abs(a.R - r) <= 4 && Math.Abs(a.G - g) <= 4 && Math.Abs(a.B - b) <= 4, $"{x},{y}: {a} for {(r, g, b)}"); }
        var eye = Picture(200, 200, (x, y) => (x - 100) * (x - 100) + (y - 100) * (y - 100) < 100 ? (220, 40, 40) : (200, 160, 140)); var e = Render(eye, 200, 200, EditRecipe.None with { RedEyes = "0.5,0.5,0.1" }); Assert.True(At(e, 200, 100, 100).R < 60); Assert.Equal((200, 160, 140), At(e, 200, 100, 118));
    }

    [Fact]
    public void PerspectiveGoesThereAndBackAndLeavesNoEmptyCorner()
    {
        var r = EditRecipe.None with { PerspectiveX = 60, PerspectiveY = -40 }; foreach (var (x, y) in new[] { (0.0, 0.0), (1.0, 1.0), (0.2, 0.7), (1.0, 0.0) }) { var (a, b) = PhotoRepair.ToOriginal(r, x, y); Assert.InRange(a, -1e-9, 1 + 1e-9); Assert.InRange(b, -1e-9, 1 + 1e-9); var (c, d) = PhotoRepair.FromOriginal(r, a, b); Assert.Equal(x, c, 6); Assert.Equal(y, d, 6); }
        foreach (var t in new[] { 0, 1, 2, 3 }) foreach (var f in new[] { false, true }) { var o = PhotoRepair.OnScreen(PhotoRepair.WithScreen(EditRecipe.None with { QuarterTurns = t, FlipH = f }, 30, -20)); Assert.Equal((30.0, -20.0), (Math.Round(o.H, 6), Math.Round(o.V, 6))); }
    }

    [Fact]
    public void AutoLiftsADarkFlatPictureAndPickingGreyMakesItGrey()
    {
        var dark = Picture(200, 200, (x, y) => (30 + x / 4, 28 + x / 4, 26 + x / 4)); var a = PhotoLook.Auto(dark, EditRecipe.None); var o = Render(dark, 200, 200, a); Assert.True(At(o, 200, 100, 100).G > At(dark, 200, 100, 100).G + 20, a.ToJson()); Assert.True(At(o, 200, 199, 0).G > 95, At(o, 200, 199, 0).ToString());
        var (w, t) = PhotoLook.Neutral(140, 128, 118); var g = At(Render(Picture(8, 8, (_, _) => (140, 128, 118)), 8, 8, EditRecipe.None with { Warmth = w, Tint = t }), 8, 4, 4); Assert.True(Math.Abs(g.R - g.G) <= 2 && Math.Abs(g.G - g.B) <= 2, g.ToString());
        var kept = (EditRecipe.None with { Spots = "0.5,0.5,0.1,0.2,0", QuarterTurns = 1 }).WithStyle(EditRecipe.None with { Filter = "noir", QuarterTurns = 2, Sharpen = 5 }); Assert.Equal(1, kept.Turns); Assert.Equal("noir", kept.Filter); Assert.NotNull(kept.Spots);
    }

    [Fact]
    public void ABigPictureIsStillQuick()
    {
        int w = 6000, h = 4000; var px = new byte[w * h * 4]; new Random(1).NextBytes(px); var t = System.Diagnostics.Stopwatch.StartNew(); Render(px, w, h, EditRecipe.None with { Filter = "film", Sharpen = 40, Noise = 40, Definition = 20, Vignette = 30, Exposure = 0.2, Curve = "0,0;100,120;255,255" }); Assert.True(t.Elapsed.TotalSeconds < 25, t.Elapsed.ToString());
    }

    /// <summary>A place clicked on the finished picture is found on the original, whatever was turned, flipped, cropped or straightened.</summary>
    [Theory, InlineData(0, false, 0, 0, 0), InlineData(1, false, 0, 0, 0), InlineData(3, true, 0, 0, 0), InlineData(2, true, 7, 0, 0), InlineData(1, true, -5, 40, -30), InlineData(0, false, 0, 0, 60)]
    public void ClicksLandOnTheOriginal(int turns, bool flip, double straighten, double px, double py)
    {
        const int w = 240, h = 160; var r = EditRecipe.None with { QuarterTurns = turns, FlipH = flip, Straighten = straighten, PerspectiveX = px, PerspectiveY = py, Crop = new CropRect(0.2, 0.25, 0.6, 0.5) };
        foreach (var (u, v) in new[] { (0.5, 0.5), (0.3, 0.6), (0.7, 0.35) })
        {
            var (x, y) = PhotoRepair.Source(r, w, h, u, v); var src = new byte[w * h * 4]; for (int i = 3; i < src.Length; i += 4) src[i] = 255; int cx = (int)Math.Round(x * w - 0.5), cy = (int)Math.Round(y * h - 0.5); for (int j = -4; j <= 4; j++) for (int i = -4; i <= 4; i++) if (cx + i is >= 0 and < w && cy + j is >= 0 and < h) for (int k = 0; k < 3; k++) src[((cy + j) * w + cx + i) * 4 + k] = 255;
            var (o, ow, oh) = PhotoEdit.Render(src, w, h, r); int at = ((int)(v * oh) * ow + (int)(u * ow)) * 4; Assert.True(o[at] > 150, $"turns {turns} flip {flip}: {u},{v} -> {x:0.00},{y:0.00} is {o[at]}");
        }
    }
}
