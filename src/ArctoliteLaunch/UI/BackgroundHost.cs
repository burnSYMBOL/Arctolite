using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Arctolite.Core.Settings;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// Launcher background: Windows wallpaper (sharp or blurred), image, solid, gradient, animated gradient, video,
/// slideshow, or see-through (system acrylic / mica, handled by the window). Image processing runs once per change
/// on a background thread and cross-fades in. Video, slideshow and animated gradients pause while hidden.
/// </summary>
public sealed class BackgroundHost : Grid
{
    readonly Rectangle _base = new() { Fill = Theme.BaseTint };
    readonly Image _a = new() { Opacity = 0 }, _b = new() { Opacity = 0 };
    readonly Rectangle _fill = new() { Visibility = Visibility.Collapsed };
    readonly Rectangle _appearance = new() { IsHitTestVisible = false };
    readonly DispatcherTimer _slideTimer = new();
    MediaElement? _video;
    bool _lastSeen = true, _quietHooked;

    /// <summary>3.22: follows Smooth video (hooked once the wallpaper is first shown).</summary>
    void HookQuiet()
    {
        if (_quietHooked) return;
        _quietHooked = true;
        VideoQuiet.Changed += () => { if (_visible) SetSeen(_lastSeen); };
    }
    bool _front; // false: _a is front
    int _version;
    WallpaperSettings _w = new();
    string? _lastKey;
    bool _visible;
    bool _lowPower;
    List<string> _slides = new();
    int _slideIndex;
    RotateTransform? _gradRotate;
    double _targetWidthPx = 1920;

    public event Action<string>? Problem;
    public bool IsTransparentMode => _w.Mode is WallpaperMode.SystemAcrylic or WallpaperMode.SystemMica;

    public BackgroundHost()
    {
        IsHitTestVisible = false;
        Children.Add(_base);
        Children.Add(_fill);
        Children.Add(_a);
        Children.Add(_b);
        Children.Add(_appearance);
        RenderOptions.SetBitmapScalingMode(_a, BitmapScalingMode.Linear);
        RenderOptions.SetBitmapScalingMode(_b, BitmapScalingMode.Linear);
        _slideTimer.Tick += (_, _) => NextSlide();
        _capture.Tick += (_, _) => { _capture.Stop(); CaptureBackdrop(); };
        SizeChanged += (_, _) => ScheduleBackdrop();
    }

    // ───────── liquid glass backdrop ─────────

    readonly DispatcherTimer _capture = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(420) };

    /// <summary>Re-renders the blurred backdrop for glass panels once the background has settled.</summary>
    public void ScheduleBackdrop() { _capture.Stop(); _capture.Start(); }

    void CaptureBackdrop()
    {
        try
        {
            double W = ActualWidth, H = ActualHeight;
            if (!GlassBackdrop.Enabled || W < 16 || H < 16 || IsTransparentMode || _w.Mode is WallpaperMode.Video or WallpaperMode.DynamicGradient) { GlassBackdrop.Set(null); return; }
            int pw = Math.Max(16, (int)(W / 12)), ph = Math.Max(16, (int)(H / 12));
            var full = new Rect(0, 0, W, H);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(pw / W, ph / H));
                dc.DrawRectangle(_base.Visibility == Visibility.Visible ? _base.Fill : Brushes.Black, null, full);
                if (_fill.Visibility == Visibility.Visible && _fill.Fill is { } f) dc.DrawRectangle(f, null, full);
                var front = _front ? _b : _a;
                if (front.Source is BitmapSource src && _lastKey is not null && src.Width > 0 && src.Height > 0)
                {
                    dc.PushOpacity(_w.Opacity);
                    dc.DrawImage(src, ImageRect(src.Width, src.Height, W, H));
                    dc.Pop();
                }
                if (_appearance.Fill is { } ap) dc.DrawRectangle(ap, null, full);
                dc.Pop();
            }
            var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            GlassBackdrop.Set(GlassBackdrop.Frost(rtb));
        }
        catch (Exception ex) { Services.Log.Warn("Glass backdrop: " + ex.Message); GlassBackdrop.Set(null); }
    }

    /// <summary>Where the wallpaper image lands on screen for the current scaling and anchor (mirrors the Image element).</summary>
    Rect ImageRect(double sw, double sh, double W, double H)
    {
        double dw, dh;
        switch (_w.Scaling)
        {
            case WallpaperScaling.Fit: { double s = Math.Min(W / sw, H / sh); dw = sw * s; dh = sh * s; break; }
            case WallpaperScaling.Stretch: dw = W; dh = H; break;
            case WallpaperScaling.Center: dw = sw; dh = sh; break;
            default: { double s = Math.Max(W / sw, H / sh); dw = sw * s; dh = sh * s; break; }
        }
        double x = _w.Anchor switch { WallpaperAnchor.Left => 0, WallpaperAnchor.Right => W - dw, _ => (W - dw) / 2 };
        double y = _w.Anchor switch { WallpaperAnchor.Top => 0, WallpaperAnchor.Bottom => H - dh, _ => (H - dh) / 2 };
        return new Rect(x, y, dw, dh);
    }

    public void Apply(WallpaperSettings w, double targetWidthPx, bool lowPower)
    {
        _w = w;
        _lowPower = lowPower;
        _targetWidthPx = Math.Max(640, targetWidthPx);
        _slideTimer.Stop();
        StopGradient();
        bool transparent = IsTransparentMode;
        _base.Visibility = transparent ? Visibility.Collapsed : Visibility.Visible;
        _appearance.Fill = w.AutoAppearance && !transparent
            ? new SolidColorBrush(Theme.IsDark ? Color.FromArgb(0x2E, 0, 0, 0) : Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF))
            : Brushes.Transparent;

        if (w.Mode != WallpaperMode.Video) StopVideo();
        _fill.Visibility = Visibility.Collapsed;

        switch (w.Mode)
        {
            case WallpaperMode.OledBlack:
                HideImages();
                _appearance.Fill = Brushes.Transparent;
                _fill.Fill = Brushes.Black;
                _fill.Visibility = Visibility.Visible;
                break;
            case WallpaperMode.SolidColor:
                HideImages();
                _fill.Fill = new SolidColorBrush(Theme.Parse(w.SolidColor, Colors.Black)) { Opacity = w.Opacity };
                _fill.Visibility = Visibility.Visible;
                break;
            case WallpaperMode.Gradient:
            case WallpaperMode.DynamicGradient:
                HideImages();
                var brush = new LinearGradientBrush(Theme.Parse(w.GradientStart, Colors.Navy), Theme.Parse(w.GradientEnd, Colors.Purple), w.GradientAngle) { Opacity = w.Opacity };
                if (w.Mode == WallpaperMode.DynamicGradient)
                {
                    brush.GradientStops.Insert(1, new GradientStop(Blend(Theme.Parse(w.GradientStart, Colors.Navy), Theme.Parse(w.GradientEnd, Colors.Purple)), 0.5));
                    _gradRotate = new RotateTransform(0, 0.5, 0.5);
                    brush.RelativeTransform = _gradRotate;
                }
                _fill.Fill = brush;
                _fill.Visibility = Visibility.Visible;
                if (_visible) StartGradient();
                break;
            case WallpaperMode.Video:
                HideImages();
                StartVideo(w.VideoPath);
                break;
            case WallpaperMode.Slideshow:
                LoadSlides(w.SlideshowFolder);
                if (_slides.Count == 0) { Problem?.Invoke("The slideshow folder has no pictures."); ShowImage(SystemStatus.WindowsWallpaperPath(), w.Blur); break; }
                _slideIndex = Math.Clamp(_slideIndex, 0, _slides.Count - 1);
                ShowImage(_slides[_slideIndex], w.Blur);
                _slideTimer.Interval = TimeSpan.FromSeconds(w.SlideshowIntervalSeconds);
                if (_visible && !_lowPower) _slideTimer.Start();
                break;
            case WallpaperMode.Image:
                if (string.IsNullOrEmpty(w.ImagePath) || !File.Exists(w.ImagePath)) { Problem?.Invoke("Choose a picture for the background."); ShowImage(SystemStatus.WindowsWallpaperPath(), w.Blur); }
                else ShowImage(w.ImagePath, w.Blur);
                break;
            case WallpaperMode.WindowsWallpaper:
                ShowImage(SystemStatus.WindowsWallpaperPath(), 0);
                break;
            case WallpaperMode.BlurredWindowsWallpaper:
                ShowImage(SystemStatus.WindowsWallpaperPath(), Math.Max(0, w.Blur)); // 0: the sharp wallpaper
                break;
            case WallpaperMode.SystemAcrylic:
            case WallpaperMode.SystemMica:
                HideImages();
                break;
        }
        ApplyStretch(_a); ApplyStretch(_b);
        ScheduleBackdrop();
    }

    static Color Blend(Color a, Color b) => Color.FromRgb((byte)((a.R + b.R) / 2 + 30 > 255 ? 255 : (a.R + b.R) / 2 + 30), (byte)((a.G + b.G) / 2), (byte)Math.Min(255, (a.B + b.B) / 2 + 20));

    void ApplyStretch(Image img)
    {
        img.Stretch = _w.Scaling switch
        {
            WallpaperScaling.Fit => Stretch.Uniform,
            WallpaperScaling.Stretch => Stretch.Fill,
            WallpaperScaling.Center => Stretch.None,
            _ => Stretch.UniformToFill,
        };
        img.HorizontalAlignment = _w.Anchor switch { WallpaperAnchor.Left => HorizontalAlignment.Left, WallpaperAnchor.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
        img.VerticalAlignment = _w.Anchor switch { WallpaperAnchor.Top => VerticalAlignment.Top, WallpaperAnchor.Bottom => VerticalAlignment.Bottom, _ => VerticalAlignment.Center };
    }

    void HideImages()
    {
        _lastKey = null;
        Anim.Fade(_a, 0, 200);
        Anim.Fade(_b, 0, 200);
    }

    void ShowImage(string? path, double blur)
    {
        if (path is null || !File.Exists(path)) { HideImages(); return; }
        long stamp = 0;
        try { stamp = File.GetLastWriteTimeUtc(path).Ticks; } catch { }
        var p = new ImageProcessor.Params(blur, _w.Brightness, _w.Contrast, _w.Saturation);
        var key = $"{path}|{stamp}|{p}|{(int)_targetWidthPx}";
        if (key == _lastKey)
        {
            (_front ? _b : _a).Opacity = _w.Opacity;
            return;
        }
        _lastKey = key;
        int version = ++_version;
        int width = (int)_targetWidthPx;
        Task.Run(() => ImageProcessor.Process(path, width, p)).ContinueWith(t =>
        {
            if (version != _version || t.Result is null) return;
            CrossFade(t.Result);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    void CrossFade(BitmapSource src)
    {
        var next = _front ? _a : _b;
        var prev = _front ? _b : _a;
        _front = !_front;
        next.Source = src;
        Panel.SetZIndex(next, 2);
        Panel.SetZIndex(prev, 1);
        Anim.Set(next, OpacityProperty, 0);
        Anim.Fade(next, _w.Opacity, 350, () =>
        {
            Anim.Set(prev, OpacityProperty, 0);
            prev.Source = null;
            ScheduleBackdrop();
        });
    }

    void LoadSlides(string? folder)
    {
        _slides = new();
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        try
        {
            _slides = Directory.EnumerateFiles(folder)
                .Where(f => new[] { ".jpg", ".jpeg", ".png", ".bmp", ".webp", ".gif", ".tif", ".tiff" }.Contains(System.IO.Path.GetExtension(f).ToLowerInvariant()))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(500).ToList();
        }
        catch { }
    }

    void NextSlide()
    {
        if (_slides.Count == 0) return;
        _slideIndex = (_slideIndex + 1) % _slides.Count;
        ShowImage(_slides[_slideIndex], _w.Blur);
    }

    void StartVideo(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            Problem?.Invoke("Choose a video file for the background.");
            ShowImage(SystemStatus.WindowsWallpaperPath(), _w.Blur);
            return;
        }
        if (_video is null)
        {
            _video = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Stop, IsMuted = true, Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
            _video.MediaEnded += (_, _) => { if (_video is null) return; _video.Position = TimeSpan.Zero; _video.Play(); };
            _video.MediaFailed += (_, e) =>
            {
                Problem?.Invoke("This video can't be played: " + e.ErrorException?.Message);
                StopVideo();
                ShowImage(SystemStatus.WindowsWallpaperPath(), _w.Blur);
            };
            Children.Insert(Children.IndexOf(_appearance), _video);
        }
        _video.Opacity = _w.Opacity;
        _video.Stretch = _w.Scaling switch { WallpaperScaling.Fit => Stretch.Uniform, WallpaperScaling.Stretch => Stretch.Fill, WallpaperScaling.Center => Stretch.None, _ => Stretch.UniformToFill };
        if (_video.Source?.LocalPath != path) _video.Source = new Uri(path);
        HookQuiet();
        if (_visible && !_lowPower && !VideoQuiet.VideoPlaying) _video.Play(); else _video.Pause();
    }

    void StopVideo()
    {
        if (_video is null) return;
        _video.Stop();
        _video.Source = null;
        Children.Remove(_video);
        _video = null;
    }

    void StartGradient()
    {
        HookQuiet();
        if (VideoQuiet.VideoPlaying) return; // 3.22: held still while a video plays (Smooth video)
        if (_gradRotate is null || _lowPower || !Anim.Enabled || Anim.Reduced) return;
        var a = new DoubleAnimation(_gradRotate.Angle, _gradRotate.Angle + 360, TimeSpan.FromSeconds(40 / Math.Max(0.1, _w.AnimationSpeed))) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(a, 30); // slow ambient motion doesn't need 120 Hz
        _gradRotate.BeginAnimation(RotateTransform.AngleProperty, a);
    }

    void StopGradient()
    {
        if (_gradRotate is null) return;
        var angle = _gradRotate.Angle;
        _gradRotate.BeginAnimation(RotateTransform.AngleProperty, null);
        _gradRotate.Angle = angle;
    }

    /// <summary>Called when the launcher becomes visible.</summary>
    public void OnShown()
    {
        _visible = true;
        if (_w.Mode == WallpaperMode.Video && !_lowPower) _video?.Play();
        if (_w.Mode == WallpaperMode.Slideshow && !_lowPower && _slides.Count > 1) _slideTimer.Start();
        if (_w.Mode == WallpaperMode.DynamicGradient) StartGradient();
        if (_w.Mode is WallpaperMode.WindowsWallpaper or WallpaperMode.BlurredWindowsWallpaper)
            ShowImage(SystemStatus.WindowsWallpaperPath(), _w.Mode == WallpaperMode.WindowsWallpaper ? 0 : Math.Max(0, _w.Blur)); // picks up a changed Windows wallpaper
    }

    /// <summary>
    /// 3.17: the launcher is showing but nobody can see it (minimised, covered, other desktop, display off, locked):
    /// pause the video, slideshow and moving gradient, and carry on from the same frame when seen again.
    /// </summary>
    public void SetSeen(bool seen)
    {
        if (!_visible) return;
        _lastSeen = seen;
        if (VideoQuiet.VideoPlaying) seen = false; // 3.22: a video plays in Arctolite Player: the wallpaper holds still
        if (!seen) { _video?.Pause(); _slideTimer.Stop(); StopGradient(); return; }
        if (_w.Mode == WallpaperMode.Video && !_lowPower) _video?.Play();
        if (_w.Mode == WallpaperMode.Slideshow && !_lowPower && _slides.Count > 1 && !_slideTimer.IsEnabled) _slideTimer.Start();
        if (_w.Mode == WallpaperMode.DynamicGradient) StartGradient();
    }

    /// <summary>Called when the launcher hides: nothing keeps rendering in the background.</summary>
    public void OnHidden()
    {
        _visible = false;
        _video?.Pause();
        _slideTimer.Stop();
        StopGradient();
    }
}
