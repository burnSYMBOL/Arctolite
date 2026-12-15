using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

namespace Arctolite.Services;

/// <summary>
/// Animated WebP pictures (Windows' own WebP support only shows their first frame). Decoded with Skia, one composed
/// frame at a time, within the same memory budget as animated GIFs.
/// </summary>
public static class WebPFrames
{
    /// <summary>The frames and their delays (ms), or null when it isn't animated or can't be read.</summary>
    public static (List<BitmapSource> frames, List<int> delays)? Read(string path, int maxFrames = 600)
    {
        try { return Decode(path, maxFrames); }
        catch (Exception ex) { Log.Info("Animated WebP: " + ex.Message); return null; } // includes Skia missing from this app
    }

    /// <summary>A still WebP that Windows can't read (no WebP extension): its first frame.</summary>
    public static BitmapSource? First(string path)
    {
        try { return DecodeFirst(path); }
        catch (Exception ex) { Log.Info("WebP: " + ex.Message); return null; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (List<BitmapSource>, List<int>)? Decode(string path, int maxFrames)
    {
        using var codec = SKCodec.Create(path);
        if (codec is null || codec.FrameCount < 2) return null;
        int w = codec.Info.Width, h = codec.Info.Height;
        if (w <= 0 || h <= 0) return null;
        var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        var infos = codec.FrameInfo;
        long budget = 400L * 1024 * 1024, perFrame = (long)w * h * 4;
        var frames = new List<BitmapSource>();
        var delays = new List<int>();
        using var bmp = new SKBitmap(info);
        for (int i = 0; i < Math.Min(codec.FrameCount, maxFrames); i++)
        {
            if ((frames.Count + 1) * perFrame > budget) break; // a very long or huge animation plays its first part
            int required = i < infos.Length ? infos[i].RequiredFrame : -1;
            // Start from the frame this one is drawn over (already composed), or from clear.
            if (required >= 0 && required < frames.Count)
                frames[required].CopyPixels(new Int32Rect(0, 0, w, h), bmp.GetPixels(), bmp.ByteCount, bmp.RowBytes);
            else bmp.Erase(SKColors.Transparent);
            var result = codec.GetPixels(info, bmp.GetPixels(), new SKCodecOptions(i, required));
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) break;
            var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, bmp.GetPixels(), bmp.ByteCount, bmp.RowBytes);
            src.Freeze();
            frames.Add(src);
            int d = i < infos.Length ? infos[i].Duration : 100;
            delays.Add(d <= 10 ? 100 : Math.Max(20, d));
        }
        return frames.Count >= 2 ? (frames, delays) : null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static BitmapSource? DecodeFirst(string path)
    {
        using var codec = SKCodec.Create(path);
        if (codec is null) return null;
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bmp = new SKBitmap(info);
        var r = codec.GetPixels(info, bmp.GetPixels());
        if (r is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return null;
        var src = BitmapSource.Create(info.Width, info.Height, 96, 96, PixelFormats.Pbgra32, null, bmp.GetPixels(), bmp.ByteCount, bmp.RowBytes);
        src.Freeze();
        return src;
    }
}
