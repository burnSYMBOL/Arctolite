using Arctolite.Core.Apps.Photos;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class PhotoFitTests
{
    // A 4000×3000 photo on a 1920×1080 screen.
    const double W = 4000, H = 3000, SW = 1920, SH = 1080;

    [Fact]
    public void Fit_ShowsTheWholePhoto()
    {
        double k = PhotoFit.BaseScale(PhotoViewMode.Fit, W, H, SW, SH);
        Assert.Equal(SH / H, k, 6);
        Assert.True(W * k <= SW + 1e-9 && H * k <= SH + 1e-9);
    }

    [Fact]
    public void Fill_CoversTheScreen()
    {
        double k = PhotoFit.BaseScale(PhotoViewMode.Fill, W, H, SW, SH);
        Assert.Equal(SW / W, k, 6);
        Assert.True(W * k >= SW - 1e-9 && H * k >= SH - 1e-9);
    }

    [Fact]
    public void FitWidthAndHeight_MatchTheScreenSide()
    {
        Assert.Equal(SW, W * PhotoFit.BaseScale(PhotoViewMode.FitWidth, W, H, SW, SH), 6);
        Assert.Equal(SH, H * PhotoFit.BaseScale(PhotoViewMode.FitHeight, W, H, SW, SH), 6);
    }

    [Fact]
    public void ActualSize_IsOnePixelPerScreenPixel()
    {
        Assert.Equal(1, PhotoFit.BaseScale(PhotoViewMode.Actual, W, H, SW, SH, 1), 6);
        Assert.Equal(1 / 1.5, PhotoFit.BaseScale(PhotoViewMode.Actual, W, H, SW, SH, 1.5), 6);
    }

    [Fact]
    public void Fit_DoesNotBlowUpTinyPicturesPastTwice()
    {
        Assert.Equal(2, PhotoFit.BaseScale(PhotoViewMode.Fit, 100, 80, SW, SH), 6);
        // Fill still covers the screen.
        Assert.Equal(SW / 100, PhotoFit.BaseScale(PhotoViewMode.Fill, 100, 80, SW, SH), 6);
    }

    [Fact]
    public void MinZoom_PinchesOutToTheWholePhotoOnly()
    {
        Assert.Equal(1, PhotoFit.MinZoom(PhotoViewMode.Fit, W, H, SW, SH));
        double min = PhotoFit.MinZoom(PhotoViewMode.Fill, W, H, SW, SH);
        Assert.Equal((SH / H) / (SW / W), min, 6);
        // A tiny picture at 100% already shows whole: no zooming out below it.
        Assert.Equal(1, PhotoFit.MinZoom(PhotoViewMode.Actual, 100, 80, SW, SH));
    }

    [Fact]
    public void Next_CyclesAndWraps()
    {
        var m = PhotoViewMode.Fit;
        var seen = new List<PhotoViewMode>();
        for (int i = 0; i < 5; i++) { seen.Add(m); m = PhotoFit.Next(m); }
        Assert.Equal(PhotoViewMode.Fit, m);
        Assert.Equal(5, seen.Distinct().Count());
        Assert.Equal(PhotoViewMode.Actual, PhotoFit.Next(PhotoViewMode.Fit, -1));
    }

    [Fact]
    public void BadInput_IsSafe()
    {
        Assert.Equal(1, PhotoFit.BaseScale(PhotoViewMode.Fill, 0, 0, SW, SH));
        Assert.Equal(PhotoViewMode.Fit, PhotoFit.Normalize((PhotoViewMode)42));
        Assert.Equal("Fit", PhotoFit.ShortName((PhotoViewMode)42));
    }

    [Fact]
    public void Settings_DefaultToFit_AndSanitizeUnknownModes()
    {
        Assert.Equal(PhotoViewMode.Fit, new PhotosSettings().ViewMode);
        var s = new AppSettings();
        s.Photos.ViewMode = (PhotoViewMode)99;
        s = SettingsSanitizer.Sanitize(s);
        Assert.Equal(PhotoViewMode.Fit, s.Photos.ViewMode);
        s.Photos.ViewMode = PhotoViewMode.Fill;
        s = SettingsSanitizer.Sanitize(s);
        Assert.Equal(PhotoViewMode.Fill, s.Photos.ViewMode);
    }

    [Fact]
    public void WheelZoom_NotchIsOnePointTwo_AndSymmetric()
    {
        Assert.Equal(1.2, PhotoFit.WheelZoomFactor(120), 6);
        Assert.Equal(1.0, PhotoFit.WheelZoomFactor(120) * PhotoFit.WheelZoomFactor(-120), 6);
        Assert.True(PhotoFit.WheelZoomFactor(10) is > 1 and < 1.02); // a touchpad pinch step
        Assert.Equal(PhotoFit.WheelZoomFactor(480), PhotoFit.WheelZoomFactor(5000), 6); // capped
    }

    [Fact]
    public void SmoothWheel_IsTouchpad()
    {
        Assert.False(PhotoFit.IsSmoothWheel(120));
        Assert.False(PhotoFit.IsSmoothWheel(-240));
        Assert.False(PhotoFit.IsSmoothWheel(0));
        Assert.True(PhotoFit.IsSmoothWheel(17));
    }

    [Fact]
    public void DoubleTap_ZoomsTwoAndAHalf_OrFillsAPanorama()
    {
        Assert.Equal(2.5, PhotoFit.DoubleTapZoom(PhotoViewMode.Fit, W, H, SW, SH), 6);
        // A 12000×1000 panorama on 1920×1080: fit is width-bound, filling the height is 6.75× → capped back to 2.5.
        Assert.Equal(2.5, PhotoFit.DoubleTapZoom(PhotoViewMode.Fit, 12000, 1000, SW, SH), 6);
        // 8000×1000: filling the height is 1080/1000 ÷ 1920/8000 = 4.5×.
        Assert.Equal(4.5, PhotoFit.DoubleTapZoom(PhotoViewMode.Fit, 8000, 1000, SW, SH), 6);
        Assert.Equal(2.5, PhotoFit.DoubleTapZoom(PhotoViewMode.Fill, 8000, 1000, SW, SH), 6);
    }

    [Fact]
    public void ZoomLabel_Formats()
    {
        Assert.Equal("2.5×", PhotoFit.ZoomLabel(2.5));
        Assert.Equal("2×", PhotoFit.ZoomLabel(2.0));
        Assert.Equal("0.6×", PhotoFit.ZoomLabel(0.6));
        Assert.Equal("10×", PhotoFit.ZoomLabel(10));
        Assert.Equal("1×", PhotoFit.ZoomLabel(double.NaN));
    }

    [Fact]
    public void Glide_HalvesAndStops()
    {
        Assert.Equal(1.0, PhotoFit.Glide(2.0, 120), 6);
        Assert.Equal(-0.5, PhotoFit.Glide(-1.0, 120), 6);
        Assert.Equal(0, PhotoFit.Glide(0.03, 120));
        Assert.Equal(0, PhotoFit.Glide(double.NaN, 16));
    }
}
