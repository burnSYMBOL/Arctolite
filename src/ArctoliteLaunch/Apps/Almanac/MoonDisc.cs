using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Almanac;

/// <summary>
/// The Moon drawn for its phase. Normally a photographic render (<see cref="MoonRender"/>): NASA's LRO colour map and
/// elevation (the SVS CGI Moon Kit, public domain, embedded) on a sphere, lit for the phase and the bright limb's
/// direction, turned with the Moon's north, with relief along the terminator, earthshine and (for the bigger,
/// detailed moons) a soft glow. Rendered off the UI thread at the device's pixel size and cached per phase step
/// (0.5 % lit, 2°), shared between windows. Until that's ready (or if the texture can't be read) the vector drawing:
/// a dark disc, the lit part from <see cref="MoonShape.LitOutline"/> and the maria as ellipses.
/// </summary>
public sealed class MoonDisc : FrameworkElement
{
    double _illumination = 0.5, _limbAngle = 270, _northAngle;
    bool _detail = true;

    public MoonDisc(double size)
    {
        Width = size;
        Height = size;
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    /// <summary>The lit fraction (0–1), the bright limb's direction and the Moon's north (both degrees counter-clockwise from up).</summary>
    public void Set(double illumination, double limbAngle, double northAngle = 0, bool detail = true)
    {
        _illumination = illumination;
        _limbAngle = limbAngle;
        _northAngle = northAngle;
        _detail = detail;
        InvalidateVisual();
    }

    static readonly Brush Dark = Frozen(new SolidColorBrush(Color.FromRgb(0x2A, 0x2D, 0x34)));
    static readonly Pen Rim = FrozenPen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1);
    static readonly Brush Maria = Frozen(new SolidColorBrush(Color.FromArgb(0x38, 0x5A, 0x5C, 0x66)));
    static readonly Brush Lit = Frozen(new RadialGradientBrush(Color.FromRgb(0xFB, 0xF8, 0xEE), Color.FromRgb(0xD8, 0xD3, 0xC4))
    {
        GradientOrigin = new Point(0.4, 0.35), Center = new Point(0.45, 0.42), RadiusX = 0.7, RadiusY = 0.7,
    });

    // The main maria in the Moon's own frame (north up, as seen from the northern hemisphere), unit-disc coordinates
    // (x right, y down) and radii: Imbrium, Serenitatis, Tranquillitatis, Crisium, Fecunditatis, Nectaris, Nubium,
    // Oceanus Procellarum, Humorum, Frigoris.
    static readonly (double X, double Y, double Rx, double Ry)[] Seas =
    {
        (-0.25, -0.45, 0.28, 0.22), (0.15, -0.38, 0.16, 0.15), (0.32, -0.1, 0.2, 0.17), (0.68, -0.25, 0.12, 0.1),
        (0.55, 0.12, 0.13, 0.17), (0.38, 0.28, 0.1, 0.09), (-0.15, 0.32, 0.16, 0.12), (-0.62, -0.05, 0.22, 0.42),
        (-0.42, 0.42, 0.1, 0.09), (-0.05, -0.72, 0.34, 0.07),
    };

    // ───────── the photographic moon ─────────

    readonly record struct Key(int Pixels, MoonRender.Request Request);

    static Task<MoonTexture?>? _texture;
    static readonly object TextureGate = new();
    // Frozen bitmaps (free-threaded): every window's moons share them.
    static readonly ConcurrentDictionary<Key, Task<BitmapSource?>> Renders = new();
    BitmapSource? _image;
    Key? _imageKey, _wanted;

    static Task<MoonTexture?> Texture()
    {
        lock (TextureGate) return _texture ??= Task.Run(LoadTexture);
    }

    static MoonTexture? LoadTexture()
    {
        try
        {
            var (px, w, h, stride) = Decode("Moon.moon-lroc-2k.jpg");
            var tex = new MoonTexture(px, w, h, stride, 4, bgr: true);
            try
            {
                var (hp, hw, hh, hs) = Decode("Moon.moon-ldem-1k.jpg");
                tex.SetRelief(hp, hw, hh, hs, 4);
            }
            catch (Exception ex) { Log.Error("Moon relief map", ex); }
            return tex;
        }
        catch (Exception ex)
        {
            Log.Error("Moon texture", ex);
            return null;
        }
    }

    static (byte[] px, int w, int h, int stride) Decode(string resource)
    {
        using var s = typeof(MoonDisc).Assembly.GetManifestResourceStream(resource) ?? throw new FileNotFoundException(resource);
        var frame = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        bgra.CopyPixels(px, stride, 0);
        return (px, w, h, stride);
    }

    static Task<BitmapSource?> RenderAsync(Key key)
    {
        if (Renders.Count > 96) Renders.Clear(); // a month of calendar days uses a handful; this only bounds memory
        return Renders.GetOrAdd(key, k => Task.Run(async () =>
        {
            var tex = await Texture().ConfigureAwait(false);
            if (tex is null) return null;
            try
            {
                var px = MoonRender.Render(tex, k.Pixels, k.Request, out int size);
                var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, px, size * 4);
                bmp.Freeze();
                return (BitmapSource?)bmp;
            }
            catch (Exception ex)
            {
                Log.Error("Moon render", ex);
                return null;
            }
        }));
    }

    /// <summary>
    /// The photographic moon for other drawings (the Weather night sky): the frozen bitmap if it's ready, else null,
    /// and <paramref name="ready"/> runs on a pool thread once it is.
    /// </summary>
    internal static BitmapSource? Photo(int pixels, MoonRender.Request request, Action? ready = null)
    {
        var task = RenderAsync(new Key(Math.Max(8, pixels), request.Quantized()));
        if (task.IsCompletedSuccessfully) return task.Result;
        if (ready is not null) task.ContinueWith(_ => ready(), TaskScheduler.Default);
        return null;
    }

    /// <summary>Asks for the photographic moon at this size; it arrives (and the disc redraws) when it's ready.</summary>
    void Want(Key key)
    {
        if (_wanted == key) return;
        _wanted = key;
        var task = RenderAsync(key);
        if (task.IsCompletedSuccessfully) { Use(key, task.Result); return; }
        task.ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && t.Result is { } bmp)
                Dispatcher.BeginInvoke(() => Use(key, bmp));
        }, TaskScheduler.Default);
    }

    void Use(Key key, BitmapSource? bmp)
    {
        if (_wanted != key || bmp is null) return;
        _image = bmp;
        _imageKey = key;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2;
        if (r <= 1) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);

        double scale = 1;
        try { scale = VisualTreeHelper.GetDpi(this).DpiScaleX; } catch { }
        int pixels = (int)Math.Round(2 * r * scale);
        if (pixels >= 16)
        {
            bool glow = _detail && r >= 30;
            var key = new Key(pixels, new MoonRender.Request(_illumination, _limbAngle, _northAngle, glow).Quantized());
            Want(key);
            if (_image is not null && _imageKey == key)
            {
                double side = _image.PixelWidth / scale;
                dc.DrawImage(_image, new Rect(c.X - side / 2, c.Y - side / 2, side, side));
                // Small moons keep a faint outline so a new moon still reads as a disc on the page.
                if (!glow) dc.DrawEllipse(null, Rim, c, r - 0.5, r - 0.5);
                return;
            }
        }
        DrawVector(dc, r, c);
    }

    void DrawVector(DrawingContext dc, double r, Point c)
    {
        dc.DrawEllipse(Dark, null, c, r, r);
        var pts = MoonShape.LitOutline(_illumination, _limbAngle, r > 40 ? 96 : 32);
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(c.X + pts[0].X * r, c.Y + pts[0].Y * r), true, true);
            g.PolyLineTo(pts.Skip(1).Select(p => new Point(c.X + p.X * r, c.Y + p.Y * r)).ToList(), true, true);
        }
        geo.Freeze();
        if (_illumination > 0.002)
        {
            dc.DrawGeometry(Lit, null, geo);
            if (_detail && r > 14)
            {
                dc.PushClip(geo);
                dc.PushTransform(new RotateTransform(-_northAngle, c.X, c.Y));
                foreach (var (x, y, rx, ry) in Seas) dc.DrawEllipse(Maria, null, new Point(c.X + x * r, c.Y + y * r), rx * r, ry * r);
                dc.Pop();
                dc.Pop();
            }
        }
        dc.DrawEllipse(null, Rim, c, r - 0.5, r - 0.5);
    }

    static T Frozen<T>(T b) where T : Freezable { b.Freeze(); return b; }
    static Pen FrozenPen(Brush b, double w) { var p = new Pen(b, w); p.Freeze(); return p; }
}
