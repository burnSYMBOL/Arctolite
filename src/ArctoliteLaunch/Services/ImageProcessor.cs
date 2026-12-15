using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Arctolite.Services;

/// <summary>
/// CPU wallpaper processing done once per settings change on a background thread (never per frame):
/// decode at a reduced size, 3-pass box blur (≈ Gaussian), then brightness / contrast / saturation.
/// The result is a small frozen bitmap the GPU scales up — cheap to draw and battery-friendly.
/// </summary>
public static class ImageProcessor
{
    public sealed record Params(double Blur, double Brightness, double Contrast, double Saturation);

    public static BitmapSource? Process(string path, int targetWidthPx, Params p)
    {
        try
        {
            // Blurred images don't need full resolution: work at a fraction proportional to the blur.
            double k = p.Blur <= 0 ? 1 : 1 + p.Blur / 10.0;
            int workW = Math.Max(160, (int)(targetWidthPx / k));

            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bi.UriSource = new Uri(path);
            bi.DecodePixelWidth = workW;
            bi.EndInit();
            bi.Freeze();
            return Process(bi, targetWidthPx, p);
        }
        catch (Exception ex)
        {
            Log.Warn("Wallpaper decode failed: " + ex.Message);
            return null;
        }
    }

    public static BitmapSource Process(BitmapSource src, int targetWidthPx, Params p)
    {
        BitmapSource conv = src.Format == PixelFormats.Bgra32 ? src : new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        conv.CopyPixels(px, stride, 0);

        if (p.Blur > 0)
        {
            int r = Math.Max(1, (int)Math.Round(p.Blur * 0.45 * w / Math.Max(1, targetWidthPx)));
            for (int pass = 0; pass < 3; pass++)
            {
                BoxH(px, w, h, r);
                BoxV(px, w, h, r);
            }
        }

        bool adjust = Math.Abs(p.Brightness - 1) > 0.001 || Math.Abs(p.Contrast - 1) > 0.001 || Math.Abs(p.Saturation - 1) > 0.001;
        if (adjust)
        {
            var lut = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                double v = i / 255.0;
                v = (v - 0.5) * p.Contrast + 0.5;
                v *= p.Brightness;
                lut[i] = (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);
            }
            double s = p.Saturation;
            for (int i = 0; i < px.Length; i += 4)
            {
                double b = px[i], g = px[i + 1], rr = px[i + 2];
                double l = 0.2126 * rr + 0.7152 * g + 0.0722 * b;
                b = l + (b - l) * s; g = l + (g - l) * s; rr = l + (rr - l) * s;
                px[i] = lut[Math.Clamp((int)b, 0, 255)];
                px[i + 1] = lut[Math.Clamp((int)g, 0, 255)];
                px[i + 2] = lut[Math.Clamp((int)rr, 0, 255)];
                px[i + 3] = 255;
            }
        }

        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, stride);
        result.Freeze();
        return result;
    }

    static void BoxH(byte[] px, int w, int h, int r)
    {
        int div = r * 2 + 1;
        Parallel.For(0, h, y =>
        {
            int row = y * w * 4;
            var tmp = new byte[w * 4];
            for (int c = 0; c < 4; c++)
            {
                int sum = 0;
                for (int i = -r; i <= r; i++) sum += px[row + Math.Clamp(i, 0, w - 1) * 4 + c];
                for (int x = 0; x < w; x++)
                {
                    tmp[x * 4 + c] = (byte)(sum / div);
                    int add = Math.Min(x + r + 1, w - 1), sub = Math.Max(x - r, 0);
                    sum += px[row + add * 4 + c] - px[row + sub * 4 + c];
                }
            }
            Buffer.BlockCopy(tmp, 0, px, row, w * 4);
        });
    }

    static void BoxV(byte[] px, int w, int h, int r)
    {
        int div = r * 2 + 1, stride = w * 4;
        Parallel.For(0, w, x =>
        {
            var tmp = new byte[h * 4];
            for (int c = 0; c < 4; c++)
            {
                int sum = 0;
                for (int i = -r; i <= r; i++) sum += px[Math.Clamp(i, 0, h - 1) * stride + x * 4 + c];
                for (int y = 0; y < h; y++)
                {
                    tmp[y * 4 + c] = (byte)(sum / div);
                    int add = Math.Min(y + r + 1, h - 1), sub = Math.Max(y - r, 0);
                    sum += px[add * stride + x * 4 + c] - px[sub * stride + x * 4 + c];
                }
            }
            for (int y = 0; y < h; y++)
            {
                int o = y * stride + x * 4;
                px[o] = tmp[y * 4]; px[o + 1] = tmp[y * 4 + 1]; px[o + 2] = tmp[y * 4 + 2]; px[o + 3] = tmp[y * 4 + 3];
            }
        });
    }
}
