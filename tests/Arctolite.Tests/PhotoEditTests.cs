using Arctolite.Core.Apps.Photos;

namespace Arctolite.Tests;

public class PhotoEditTests
{
    // A w × h picture whose pixel (x, y) has blue = x, green = y, red = 7, alpha = 255.
    static byte[] Coords(int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                px[i] = (byte)x; px[i + 1] = (byte)y; px[i + 2] = 7; px[i + 3] = 255;
            }
        return px;
    }

    static (int x, int y) At(byte[] px, int w, int x, int y) => (px[(y * w + x) * 4], px[(y * w + x) * 4 + 1]);

    static byte[] Solid(byte r, byte g, byte b, int n = 4)
    {
        var px = new byte[n * 4];
        for (int i = 0; i < n; i++) { px[i * 4] = b; px[i * 4 + 1] = g; px[i * 4 + 2] = r; px[i * 4 + 3] = 255; }
        return px;
    }

    [Fact]
    public void Identity_LeavesPixelsAlone()
    {
        var src = Coords(5, 3);
        var (px, w, h) = PhotoEdit.Render(src, 5, 3, EditRecipe.None);
        Assert.Equal((5, 3), (w, h));
        Assert.Equal(src, px);
        Assert.True(EditRecipe.None.IsIdentity);
    }

    [Fact]
    public void RotateRight_PutsTheTopLeftAtTheTopRight()
    {
        var r = EditRecipe.None.RotateOnScreen(1);
        var (px, w, h) = PhotoEdit.Render(Coords(4, 2), 4, 2, r);
        Assert.Equal((2, 4), (w, h));
        Assert.Equal((0, 0), At(px, w, 1, 0)); // original top-left → top-right
        Assert.Equal((0, 1), At(px, w, 0, 0)); // original bottom-left → top-left
        Assert.Equal((3, 1), At(px, w, 0, 3)); // original bottom-right → bottom-left
    }

    [Fact]
    public void FourRightTurns_AreNoTurn()
    {
        var r = EditRecipe.None.RotateOnScreen(1).RotateOnScreen(1).RotateOnScreen(1).RotateOnScreen(1);
        Assert.Equal(0, r.Turns);
        Assert.True(r.IsIdentity);
        Assert.Equal(EditRecipe.None.RotateOnScreen(-1).Turns, EditRecipe.None.RotateOnScreen(3).Turns);
    }

    [Fact]
    public void FlipHorizontal_MirrorsLeftToRight_EvenAfterATurn()
    {
        var (px, w, _) = PhotoEdit.Render(Coords(4, 2), 4, 2, EditRecipe.None.FlipHorizontalOnScreen());
        Assert.Equal((3, 0), At(px, w, 0, 0));

        // Turned then flipped on screen = the turned picture mirrored left-to-right.
        var turned = EditRecipe.None.RotateOnScreen(1);
        var (a, aw, ah) = PhotoEdit.Render(Coords(4, 2), 4, 2, turned);
        var (b, bw, bh) = PhotoEdit.Render(Coords(4, 2), 4, 2, turned.FlipHorizontalOnScreen());
        Assert.Equal((aw, ah), (bw, bh));
        for (int y = 0; y < ah; y++)
            for (int x = 0; x < aw; x++)
                Assert.Equal(At(a, aw, x, y), At(b, bw, aw - 1 - x, y));
    }

    [Fact]
    public void FlipVertical_MirrorsTopToBottom()
    {
        var turned = EditRecipe.None.RotateOnScreen(1);
        var (a, aw, ah) = PhotoEdit.Render(Coords(4, 2), 4, 2, turned);
        var (b, bw, _) = PhotoEdit.Render(Coords(4, 2), 4, 2, turned.FlipVerticalOnScreen());
        for (int y = 0; y < ah; y++)
            for (int x = 0; x < aw; x++)
                Assert.Equal(At(a, aw, x, y), At(b, bw, x, ah - 1 - y));
        Assert.True(turned.FlipVerticalOnScreen().FlipVerticalOnScreen() == turned);
    }

    [Fact]
    public void Crop_TakesThatPart()
    {
        var r = EditRecipe.None with { Crop = new CropRect(0.5, 0.25, 0.5, 0.5) };
        var (px, w, h) = PhotoEdit.Render(Coords(8, 8), 8, 8, r);
        Assert.Equal((4, 4), (w, h));
        Assert.Equal((4, 2), At(px, w, 0, 0));
        Assert.Equal((7, 5), At(px, w, 3, 3));
    }

    [Fact]
    public void CropTurnsWithThePicture()
    {
        // The right half, turned right, becomes the bottom half.
        var r = (EditRecipe.None with { Crop = new CropRect(0.5, 0, 0.5, 1) }).RotateOnScreen(1);
        Assert.Equal(new CropRect(0, 0.5, 1, 0.5), r.Crop);
        var (px, w, h) = PhotoEdit.Render(Coords(8, 4), 8, 4, r);
        Assert.Equal((4, 4), (w, h));
        // Its top-left was the original (4, 3).
        Assert.Equal((4, 3), At(px, w, 0, 0));
    }

    [Fact]
    public void Straighten_KeepsTheCropOnThePicture()
    {
        var full = CropRect.Full;
        Assert.False(CropMath.Fits(full, 400, 300, 10));
        var fitted = CropMath.FitInside(full, 400, 300, 10);
        Assert.True(CropMath.Fits(fitted, 400, 300, 10));
        Assert.True(fitted.W < 1 && fitted.W > 0.6);
        Assert.Equal(fitted.W, fitted.H, 6); // same shape (shrunk about the middle)
        Assert.Equal(0.5, fitted.X + fitted.W / 2, 6);
    }

    [Fact]
    public void Straighten_RendersNoEmptyCorners()
    {
        var src = Solid(200, 100, 50, 64 * 64);
        var r = EditRecipe.None with { Straighten = 12, Crop = CropMath.FitInside(CropRect.Full, 64, 64, 12) };
        var (px, w, h) = PhotoEdit.Render(src, 64, 64, r);
        Assert.Equal(px.Length, w * h * 4);
        for (int i = 0; i < px.Length; i += 4) Assert.Equal(200, px[i + 2]);
    }

    [Fact]
    public void AspectDrag_KeepsTheShape()
    {
        double tw = 400, th = 300;
        var start = CropMath.Largest(1, tw, th, 0);
        Assert.Equal(start.W * tw, start.H * th, 3);
        var dragged = CropMath.Drag(start, CropHandle.BottomRight, -0.2, -0.05, 1, tw, th, 0);
        Assert.Equal(dragged.W * tw, dragged.H * th, 3);
        Assert.Equal(start.X, dragged.X, 6);
        Assert.Equal(start.Y, dragged.Y, 6);
        Assert.True(dragged.W < start.W);
    }

    [Fact]
    public void FreeDrag_ClampsToThePictureAndMinimum()
    {
        var c = CropMath.Drag(CropRect.Full, CropHandle.Left, 2, 0, null, 400, 300, 0);
        Assert.True(c.W >= CropMath.MinSize * 300 / 400 - 1e-9);
        var moved = CropMath.Drag(new CropRect(0.2, 0.2, 0.5, 0.5), CropHandle.Move, 1, -1, null, 400, 300, 0);
        Assert.Equal(new CropRect(0.5, 0, 0.5, 0.5), moved);
    }

    [Fact]
    public void HitTest_FindsCornersEdgesAndInside()
    {
        var c = new CropRect(0.2, 0.2, 0.6, 0.6);
        Assert.Equal(CropHandle.TopLeft, CropMath.HitTest(c, 0.21, 0.19, 0.03, 0.03));
        Assert.Equal(CropHandle.Right, CropMath.HitTest(c, 0.8, 0.5, 0.03, 0.03));
        Assert.Equal(CropHandle.Move, CropMath.HitTest(c, 0.5, 0.5, 0.03, 0.03));
        Assert.Equal(CropHandle.None, CropMath.HitTest(c, 0.05, 0.5, 0.03, 0.03));
    }

    [Fact]
    public void Exposure_Brightens_AndSaturationMinus100_IsGrey()
    {
        var px = Solid(100, 100, 100);
        PhotoEdit.Adjust(px, EditRecipe.None with { Exposure = 1 });
        Assert.True(px[2] > 120);

        var colour = Solid(200, 80, 40);
        PhotoEdit.Adjust(colour, EditRecipe.None with { Saturation = -100 });
        Assert.InRange(Math.Abs(colour[0] - colour[2]), 0, 1);
        Assert.InRange(Math.Abs(colour[1] - colour[2]), 0, 1);
    }

    [Fact]
    public void Warmth_AddsRedAndTakesBlue()
    {
        var px = Solid(128, 128, 128);
        PhotoEdit.Adjust(px, EditRecipe.None with { Warmth = 60 });
        Assert.True(px[2] > px[0]);
    }

    [Fact]
    public void Contrast_SpreadsTones_AndKeepsTheEnds()
    {
        var curve = PhotoEdit.ToneCurve(0, 1)!;
        Assert.Equal(0, curve[0], 4);
        Assert.Equal(1, curve[^1], 4);
        Assert.True(curve[256] < 0.25f && curve[768] > 0.75f);
        for (int i = 1; i < curve.Length; i++) Assert.True(curve[i] >= curve[i - 1]); // never turns back
        Assert.Null(PhotoEdit.ToneCurve(0, 0));
    }

    [Fact]
    public void ShadowsLiftDarks_HighlightsPullBrights()
    {
        var dark = Solid(30, 30, 30);
        PhotoEdit.Adjust(dark, EditRecipe.None with { Shadows = 80 });
        Assert.True(dark[0] > 40);
        var bright = Solid(230, 230, 230);
        PhotoEdit.Adjust(bright, EditRecipe.None with { Highlights = -80 });
        Assert.True(bright[0] < 220);
    }

    [Fact]
    public void Recipe_RoundTripsAsJson_AndIsSanitized()
    {
        var r = EditRecipe.None.RotateOnScreen(1) with { Exposure = 0.5, Crop = new CropRect(0.1, 0.1, 0.5, 0.4), Aspect = CropAspect.R4x3, Warmth = 20 };
        Assert.Equal(r, EditRecipe.FromJson(r.ToJson()));
        var wild = EditRecipe.FromJson("{\"exposure\": 9, \"straighten\": -400, \"crop\": {\"x\": 0.9, \"y\": 0, \"w\": 5, \"h\": 1}}")!;
        Assert.Equal(2, wild.Exposure);
        Assert.Equal(-45, wild.Straighten);
        Assert.True(wild.Crop.Right <= 1 + 1e-9);
        Assert.Null(EditRecipe.FromJson("not json"));
    }

    [Fact]
    public void Sidecar_SavesLoadsAndDeletes()
    {
        var dir = Directory.CreateTempSubdirectory("arctolite-edit-");
        try
        {
            var photo = Path.Combine(dir.FullName, "a.jpg");
            File.WriteAllBytes(photo, new byte[] { 1 });
            var fallback = Path.Combine(dir.FullName, "fallback");
            var r = EditRecipe.None with { Contrast = 30 };
            Assert.NotNull(EditSidecar.Save(photo, r, fallback));
            Assert.Equal(r, EditSidecar.Load(photo, fallback));
            EditSidecar.Save(photo, EditRecipe.None, fallback); // identity removes it
            Assert.False(EditSidecar.Exists(photo, fallback));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void AspectPresets_SwapWhenTurned()
    {
        Assert.Equal(CropAspect.R3x4, CropAspects.Swapped(CropAspect.R4x3));
        Assert.Equal(4.0 / 3, CropAspects.Ratio(CropAspect.Original, 400, 300));
        Assert.Null(CropAspects.Ratio(CropAspect.Free, 1, 1));
        var r = (EditRecipe.None with { Aspect = CropAspect.R16x9 }).RotateOnScreen(1);
        Assert.Equal(CropAspect.R9x16, r.Aspect);
    }
}
