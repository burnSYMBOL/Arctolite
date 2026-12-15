using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Core.Imaging;
using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>
/// 3.18: decode pictures at the size they're shown (× DPI), not at their original size, so a 4K wallpaper or a 24 MP
/// photo thumbnail doesn't keep 30–100 MB of pixels in memory. Same look: the math (<see cref="DecodeSize"/>, Core,
/// tested) never decodes below what the screen shows and never above the source. Every bitmap comes back frozen with
/// <see cref="BitmapCacheOption.OnLoad"/> (the file is closed, safe on any thread). Frozen bitmaps are fine — the
/// "never freeze" rule is about the shared Theme brushes.
/// </summary>
internal static class ImageDecode
{
    /// <summary>The DPI scale of a visual (1.0 = 96 DPI), else of the main window, else of the system. UI thread.</summary>
    public static double DpiScale(Visual? v = null)
    {
        try
        {
            if (v is not null) return Math.Max(0.5, VisualTreeHelper.GetDpi(v).DpiScaleX);
            if (Application.Current?.MainWindow is { } w) return Math.Max(0.5, VisualTreeHelper.GetDpi(w).DpiScaleX);
        }
        catch (Exception) { }
        return SystemScale;
    }

    /// <summary>The system DPI scale (safe on any thread).</summary>
    public static double SystemScale
    {
        get
        {
            try { return Math.Max(0.5, Platform.Native.GetDpiForSystem() / 96.0); }
            catch (Exception) { return 1.0; }
        }
    }

    /// <summary>The primary screen in device pixels (for wallpapers). Any thread.</summary>
    public static (int Width, int Height) ScreenPixels
    {
        get
        {
            double s = SystemScale;
            int w = (int)Math.Ceiling(SystemParameters.PrimaryScreenWidth * s), h = (int)Math.Ceiling(SystemParameters.PrimaryScreenHeight * s);
            // Virtual screen too: a wallpaper may span monitors or the picture may be shown on the larger one.
            int vw = (int)Math.Ceiling(SystemParameters.VirtualScreenWidth * s), vh = (int)Math.Ceiling(SystemParameters.VirtualScreenHeight * s);
            return (Math.Max(w, Math.Min(vw, 7680)), Math.Max(h, Math.Min(vh, 4320)));
        }
    }

    /// <summary>The source's pixel size from its header only (nothing decoded), or (0, 0).</summary>
    public static (int Width, int Height) Probe(Stream s)
    {
        long at = s.CanSeek ? s.Position : 0;
        try
        {
            var d = BitmapDecoder.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            if (d.Frames.Count == 0) return (0, 0);
            var f = d.Frames[0];
            return (f.PixelWidth, f.PixelHeight);
        }
        catch (Exception) { return (0, 0); }
        finally { if (s.CanSeek) s.Position = at; }
    }

    public static (int Width, int Height) Probe(string path)
    {
        try { using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096); return Probe(fs); }
        catch (Exception) { return (0, 0); }
    }

    /// <summary>
    /// A file decoded for a <paramref name="boxW"/>×<paramref name="boxH"/> box (WPF units; 0 = that side is free) at
    /// <paramref name="dpiScale"/>. Null when it can't be read. Any thread.
    /// </summary>
    public static BitmapSource? File(string path, double boxW, double boxH, double dpiScale, FitMode fit = FitMode.Uniform,
        BitmapCreateOptions options = BitmapCreateOptions.None)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
            return Stream(fs, boxW, boxH, dpiScale, fit, options);
        }
        catch (Exception ex) { Log.Info("Image decode: " + ex.Message); return null; }
    }

    /// <summary>Bytes (a download, an album-art tag, a thumbnail) decoded for a box. Any thread.</summary>
    public static BitmapSource? Bytes(byte[] data, double boxW, double boxH, double dpiScale, FitMode fit = FitMode.Uniform,
        BitmapCreateOptions options = BitmapCreateOptions.None)
    {
        try { using var ms = new MemoryStream(data, writable: false); return Stream(ms, boxW, boxH, dpiScale, fit, options); }
        catch (Exception ex) { Log.Info("Image decode: " + ex.Message); return null; }
    }

    /// <summary>A seekable stream decoded for a box (the stream can be closed afterwards). Any thread.</summary>
    public static BitmapSource Stream(Stream s, double boxW, double boxH, double dpiScale, FitMode fit = FitMode.Uniform,
        BitmapCreateOptions options = BitmapCreateOptions.None)
    {
        if (!s.CanSeek)
        {
            var copy = new MemoryStream();
            s.CopyTo(copy);
            copy.Position = 0;
            s = copy;
        }
        var (sw, sh) = Probe(s);
        var (dw, dh) = DecodeSize.For(sw, sh, boxW, boxH, dpiScale, fit);
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.CreateOptions = options;
        if (dw > 0) bi.DecodePixelWidth = dw;
        else if (dh > 0) bi.DecodePixelHeight = dh;
        bi.StreamSource = s;
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    /// <summary>A square thing (icon, avatar, album art) shown <paramref name="dips"/> wide. Any thread.</summary>
    public static BitmapSource? Square(string path, double dips, double dpiScale, BitmapCreateOptions options = BitmapCreateOptions.None) =>
        File(path, dips, dips, dpiScale, FitMode.Fill, options);
}
