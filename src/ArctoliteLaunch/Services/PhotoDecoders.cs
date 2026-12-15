using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arctolite.Platform;
using ImageMagick;
using ImageMagick.Formats;

namespace Arctolite.Services;

/// <summary>
/// The second decoder Arctolite Photos tries when Windows can't read a picture itself. Windows decodes HEIC/HEIF, AVIF,
/// JPEG XL and camera RAW only with the matching Store extensions installed (HEIF and HEVC, AV1, JPEG XL, Raw Image);
/// without them these come from ImageMagick (libheif, libjxl, LibRaw), which ships with the app.
/// </summary>
public static class PhotoDecoders
{
    static readonly HashSet<string> Raw = new(StringComparer.OrdinalIgnoreCase)
    {
        ".arw", ".cr2", ".cr3", ".nef", ".nrw", ".orf", ".rw2", ".dng", ".raf", ".pef", ".srw", ".erf", ".3fr", ".kdc", ".mrw", ".x3f",
    };
    static readonly HashSet<string> Heif = new(StringComparer.OrdinalIgnoreCase) { ".heic", ".heif", ".hif", ".avif" };

    /// <summary>A camera RAW file.</summary>
    public static bool IsRaw(string path) => Raw.Contains(Path.GetExtension(path));

    /// <summary>Formats Windows only reads with an extra codec installed: these get the fallback decoder (and thumbnails from it).</summary>
    public static bool NeedsCodec(string path)
    {
        var ext = Path.GetExtension(path);
        return Raw.Contains(ext) || Heif.Contains(ext) || ext.Equals(".jxl", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>At most two of these big decodes at once (they use a lot of memory and every core).</summary>
    static readonly SemaphoreSlim Gate = new(2, 2);

    /// <summary>
    /// Windows' own thumbnail, but only a real one (with no codec Windows would hand back the file type's icon).
    /// Must run on an STA thread. Null when Windows has none.
    /// </summary>
    public static BitmapSource? ShellThumbnailOnly(string path, int px)
    {
        var item = Shell.CreateItem(path);
        if (item is null) return null;
        try
        {
            if (item is not IShellItemImageFactory f) return null;
            if (f.GetImage(new SIZE { cx = px, cy = px }, SIIGBF.THUMBNAILONLY | SIIGBF.BIGGERSIZEOK, out var hbm) != 0 || hbm == IntPtr.Zero) return null;
            try { return Shell.HBitmapToSource(hbm); }
            finally { Native.DeleteObject(hbm); }
        }
        catch { return null; }
        finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(item); }
    }

    /// <summary>
    /// Decodes with ImageMagick, at most <paramref name="maxPx"/> on the longer side (0 = full size), the right way up.
    /// Null when it can't (or when ImageMagick isn't part of this app).
    /// </summary>
    public static BitmapSource? Decode(string path, int maxPx, bool preferPreview = false)
    {
        Gate.Wait();
        try { return DecodeCore(path, maxPx, preferPreview); }
        catch (Exception ex) { Log.Info("Fallback decoder (" + Path.GetExtension(path) + "): " + ex.Message); return null; } // also: native library missing
        finally { Gate.Release(); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static BitmapSource? DecodeCore(string path, int maxPx, bool preferPreview)
    {
        bool raw = IsRaw(path), heif = Heif.Contains(Path.GetExtension(path)), jxl = Path.GetExtension(path).Equals(".jxl", StringComparison.OrdinalIgnoreCase);
        // A RAW file's embedded preview (a full-size JPEG the camera made) is far quicker than developing the RAW.
        if (raw && preferPreview && (EmbeddedJpeg(path, maxPx) ?? RawPreview(path, maxPx)) is { } preview) return preview;
        var settings = new MagickReadSettings();
        if (raw) settings.SetDefines(new DngReadDefines { UseCameraWhiteBalance = true });
        using var img = new MagickImage(path, settings);
        // HEIF/AVIF (libheif) and JPEG XL (libjxl) come out upright already, and LibRaw turns RAW files itself; only other
        // formats still carry an orientation note to follow.
        if (!raw && !heif && !jxl) img.AutoOrient();
        if (maxPx > 0 && Math.Max(img.Width, img.Height) > maxPx) img.Thumbnail(new MagickGeometry((uint)maxPx, (uint)maxPx));
        return ToBitmap(img);
    }

    /// <summary>The JPEG preview inside a RAW file, decoded by Windows, scaled and turned upright. Null if there's none.</summary>
    static BitmapSource? RawPreview(string path, int maxPx)
    {
        try
        {
            var settings = new MagickReadSettings();
            settings.SetDefines(new DngReadDefines { ReadThumbnail = true });
            using var img = new MagickImage();
            img.Ping(path, settings);
            var bytes = img.GetProfile("dng:thumbnail")?.ToByteArray();
            if (bytes is null || bytes.Length < 1024) return null;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.StreamSource = new MemoryStream(bytes);
            if (maxPx > 0) bi.DecodePixelWidth = maxPx;
            bi.EndInit();
            bi.Freeze();
            // The preview is stored the way the sensor saw it: the RAW's own orientation note turns it.
            int o = 1;
            try { if (img.GetExifProfile()?.GetValue(ExifTag.Orientation) is { } ov) o = (int)ov.Value; } catch { }
            return PhotoLibrary.UprightPublic(bi, o);
        }
        catch { return null; }
    }

    /// <summary>
    /// The biggest JPEG preview stored in the first megabytes of a RAW file (most cameras keep a full-size one there),
    /// decoded by Windows and turned upright. Needs no codec at all. Null if there's none.
    /// </summary>
    static BitmapSource? EmbeddedJpeg(string path, int maxPx)
    {
        try
        {
            byte[] data;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                data = new byte[(int)Math.Min(fs.Length, 12L * 1024 * 1024)];
                int total = 0, r;
                while (total < data.Length && (r = fs.Read(data, total, data.Length - total)) > 0) total += r;
                if (total < data.Length) Array.Resize(ref data, total);
            }
            (int at, int px) best = (-1, 0);
            var span = data.AsSpan();
            for (int i = span.IndexOf((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]); i >= 0 && i < data.Length - 4;)
            {
                try
                {
                    var dec = new JpegBitmapDecoder(new MemoryStream(data, i, data.Length - i, writable: false), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                    int size = dec.Frames[0].PixelWidth * dec.Frames[0].PixelHeight;
                    if (size > best.px) best = (i, size);
                }
                catch { }
                int next = span[(i + 3)..].IndexOf((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]);
                i = next < 0 ? -1 : i + 3 + next;
            }
            if (best.at < 0 || best.px < 320 * 240) return null;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.StreamSource = new MemoryStream(data, best.at, data.Length - best.at, writable: false);
            if (maxPx > 0) bi.DecodePixelWidth = maxPx;
            bi.EndInit();
            bi.Freeze();
            return PhotoLibrary.UprightPublic(bi, TiffOrientation(data));
        }
        catch { return null; }
    }

    /// <summary>The orientation note (tag 0x0112) in the first folder of a TIFF-based RAW file (CR2, NEF, ARW, DNG, ORF, PEF…). 1 if none.</summary>
    public static int TiffOrientation(byte[] d)
    {
        if (d.Length < 16) return 1;
        bool le = d[0] == 'I' && d[1] == 'I', be = d[0] == 'M' && d[1] == 'M';
        if (!le && !be) return 1;
        int U16(int o) => le ? d[o] | d[o + 1] << 8 : d[o] << 8 | d[o + 1];
        long U32(int o) => le ? (uint)(d[o] | d[o + 1] << 8 | d[o + 2] << 16 | d[o + 3] << 24) : (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
        long ifd = U32(4);
        if (ifd <= 0 || ifd + 2 > d.Length) return 1;
        int count = U16((int)ifd);
        for (int k = 0; k < count; k++)
        {
            int e = (int)ifd + 2 + k * 12;
            if (e + 12 > d.Length) break;
            if (U16(e) == 0x0112) { int v = U16(e + 8); return v is >= 1 and <= 8 ? v : 1; }
        }
        return 1;
    }

    static BitmapSource ToBitmap(MagickImage img)
    {
        if (img.ColorSpace is ColorSpace.CMYK or ColorSpace.Gray or ColorSpace.LinearGray) img.ColorSpace = ColorSpace.sRGB;
        int w = (int)img.Width, h = (int)img.Height;
        using var pixels = img.GetPixelsUnsafe();
        var bytes = pixels.ToByteArray(PixelMapping.BGRA) ?? throw new InvalidOperationException("No pixels");
        var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bytes, w * 4);
        src.Freeze();
        return src;
    }

    /// <summary>Size, camera and date from ImageMagick (for formats Windows can't read the details of).</summary>
    public static (int w, int h, string? camera, DateTime? taken)? Info(string path)
    {
        try { return InfoCore(path); }
        catch { return null; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (int w, int h, string? camera, DateTime? taken)? InfoCore(string path)
    {
        using var img = new MagickImage();
        img.Ping(path);
        string? camera = null;
        DateTime? taken = null;
        if (img.GetExifProfile() is { } exif)
        {
            var make = exif.GetValue(ExifTag.Make)?.Value?.Trim() ?? "";
            var model = exif.GetValue(ExifTag.Model)?.Value?.Trim() ?? "";
            camera = model.StartsWith(make, StringComparison.OrdinalIgnoreCase) || make.Length == 0 ? model : $"{make} {model}";
            if (string.IsNullOrWhiteSpace(camera)) camera = null;
            var d = exif.GetValue(ExifTag.DateTimeOriginal)?.Value;
            if (d is not null && DateTime.TryParseExact(d.Trim(), "yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t)) taken = t;
        }
        return ((int)img.Width, (int)img.Height, camera, taken);
    }
}
