using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace Arctolite.Services;

/// <summary>
/// Sharper icons. Windows often hands back a big empty canvas with a small (32–48 px) icon in it, which looks blurry
/// once it's shown large. This trims the empty space, enlarges the icon with a Catmull-Rom (bicubic) resampler, then
/// sharpens it (unsharp mask) and firms up its soft edges, so it reads crisply at Home's icon sizes. Store apps get
/// their large logo straight from their package instead (it's sharp, and has no Windows accent-colour square).
/// </summary>
public static class IconUpscaler
{
    const int Size = 256;

    /// <summary>The icon trimmed and, if it was small, enlarged and sharpened, centred in a 256 px square.</summary>
    /// <param name="sharpen">False for pictures that are already sharp (Store logos): only trimmed and enlarged.</param>
    public static BitmapSource Sharpen(BitmapSource source, bool sharpen = true)
    {
        BitmapSource s = source.Format == PixelFormats.Pbgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        int w = s.PixelWidth, h = s.PixelHeight;
        if (w < 8 || h < 8 || w > 2048 || h > 2048) return source;
        var px = new byte[w * h * 4];
        s.CopyPixels(px, w * 4, 0);

        // The visible content.
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (px[(y * w + x) * 4 + 3] > (sharpen ? 16 : 40)) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        if (x1 < 0) return source;
        int cw = x1 - x0 + 1, ch = y1 - y0 + 1, content = Math.Max(cw, ch);
        // Already big and sharp (a real 256 px icon), or a speck: keep it exactly as it is.
        if (content >= 176 || content < 12) return source;

        // Crop to a square around the content, with a little transparent room for its soft edge.
        const int pad = 3;
        int side = content + pad * 2;
        int sx = x0 - (side - cw) / 2, sy = y0 - (side - ch) / 2;
        var crop = new float[side * side * 4];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                int ox = sx + x, oy = sy + y;
                if (ox < 0 || oy < 0 || ox >= w || oy >= h) continue;
                int i = (oy * w + ox) * 4, o = (y * side + x) * 4;
                for (int c = 0; c < 4; c++) crop[o + c] = px[i + c] / 255f;
            }

        // Enlarge to fill most of the square (Windows' own large icons keep a small margin). Nearly-big icons grow a
        // little less, so sizes don't jump between an icon that's 175 px and one that's 176 px.
        double contentTarget = content <= 120 ? 228 : 228 + (176 - 228) * (content - 120) / 56.0;
        int target = Math.Clamp((int)Math.Round(contentTarget * side / (double)content), 16, 250);
        var big = Resize(crop, side, side, target, target);
        double factor = target / (double)side;
        // Sharpen colour and coverage together (premultiplied), so outlines get crisper without coloured fringes.
        if (sharpen) Unsharp(big, target, target, radius: Math.Clamp(factor * 0.35, 0.7, 1.6), amount: 0.6);

        var outPx = new byte[Size * Size * 4];
        int off = (Size - target) / 2;
        for (int y = 0; y < target; y++)
            for (int x = 0; x < target; x++)
            {
                int i = (y * target + x) * 4, o = ((y + off) * Size + (x + off)) * 4;
                float a = Math.Clamp(big[i + 3], 0, 1);
                for (int c = 0; c < 3; c++) outPx[o + c] = (byte)(Math.Clamp(big[i + c], 0, a) * 255 + 0.5f);
                outPx[o + 3] = (byte)(a * 255 + 0.5f);
            }
        var result = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Pbgra32, null, outPx, Size * 4);
        result.Freeze();
        return result;
    }

    static float CatmullRom(float t)
    {
        t = Math.Abs(t);
        if (t < 1) return 1.5f * t * t * t - 2.5f * t * t + 1;
        if (t < 2) return -0.5f * t * t * t + 2.5f * t * t - 4 * t + 2;
        return 0;
    }

    /// <summary>Separable bicubic (Catmull-Rom) resampling of premultiplied pixels.</summary>
    static float[] Resize(float[] src, int sw, int sh, int dw, int dh)
    {
        var tmp = new float[dw * sh * 4];
        double sxScale = sw / (double)dw;
        for (int x = 0; x < dw; x++)
        {
            double cx = (x + 0.5) * sxScale - 0.5;
            int ix = (int)Math.Floor(cx);
            for (int y = 0; y < sh; y++)
            {
                float r = 0, g = 0, b = 0, a = 0, wsum = 0;
                for (int k = -1; k <= 2; k++)
                {
                    int xx = Math.Clamp(ix + k, 0, sw - 1);
                    float wgt = CatmullRom((float)(cx - (ix + k)));
                    int i = (y * sw + xx) * 4;
                    r += src[i] * wgt; g += src[i + 1] * wgt; b += src[i + 2] * wgt; a += src[i + 3] * wgt; wsum += wgt;
                }
                int o = (y * dw + x) * 4;
                tmp[o] = r / wsum; tmp[o + 1] = g / wsum; tmp[o + 2] = b / wsum; tmp[o + 3] = a / wsum;
            }
        }
        var dst = new float[dw * dh * 4];
        double syScale = sh / (double)dh;
        for (int y = 0; y < dh; y++)
        {
            double cy = (y + 0.5) * syScale - 0.5;
            int iy = (int)Math.Floor(cy);
            for (int x = 0; x < dw; x++)
            {
                float r = 0, g = 0, b = 0, a = 0, wsum = 0;
                for (int k = -1; k <= 2; k++)
                {
                    int yy = Math.Clamp(iy + k, 0, sh - 1);
                    float wgt = CatmullRom((float)(cy - (iy + k)));
                    int i = (yy * dw + x) * 4;
                    r += tmp[i] * wgt; g += tmp[i + 1] * wgt; b += tmp[i + 2] * wgt; a += tmp[i + 3] * wgt; wsum += wgt;
                }
                int o = (y * dw + x) * 4;
                dst[o] = r / wsum; dst[o + 1] = g / wsum; dst[o + 2] = b / wsum; dst[o + 3] = Math.Clamp(a / wsum, 0, 1);
            }
        }
        return dst;
    }

    /// <summary>Unsharp mask on all four premultiplied channels: adds back the detail that enlarging blurred.</summary>
    static void Unsharp(float[] px, int w, int h, double radius, double amount)
    {
        var blur = (float[])px.Clone();
        Blur(blur, w, h, radius);
        for (int i = 0; i < px.Length; i += 4)
        {
            float a = Math.Clamp(px[i + 3] + (float)amount * (px[i + 3] - blur[i + 3]), 0, 1);
            px[i + 3] = a;
            for (int c = 0; c < 3; c++)
                px[i + c] = Math.Clamp(px[i + c] + (float)amount * (px[i + c] - blur[i + c]), 0, a); // never brighter than its coverage
        }
    }

    static void Blur(float[] px, int w, int h, double sigma)
    {
        int r = Math.Max(1, (int)Math.Ceiling(sigma * 2.5));
        var k = new float[r * 2 + 1];
        float sum = 0;
        for (int i = -r; i <= r; i++) { k[i + r] = (float)Math.Exp(-(i * i) / (2 * sigma * sigma)); sum += k[i + r]; }
        for (int i = 0; i < k.Length; i++) k[i] /= sum;
        var tmp = new float[px.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int c = 0; c < 4; c++)
                {
                    float v = 0;
                    for (int i = -r; i <= r; i++) v += px[(y * w + Math.Clamp(x + i, 0, w - 1)) * 4 + c] * k[i + r];
                    tmp[(y * w + x) * 4 + c] = v;
                }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int c = 0; c < 4; c++)
                {
                    float v = 0;
                    for (int i = -r; i <= r; i++) v += tmp[(Math.Clamp(y + i, 0, h - 1) * w + x) * 4 + c] * k[i + r];
                    px[(y * w + x) * 4 + c] = v;
                }
    }

    /// <summary>Almost all white (a single-colour glyph made for a dark taskbar): unreadable on light backgrounds.</summary>
    public static bool MostlyWhite(BitmapSource b)
    {
        try
        {
            BitmapSource s = b.Format == PixelFormats.Pbgra32 ? b : new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0);
            var px = new byte[s.PixelWidth * s.PixelHeight * 4];
            s.CopyPixels(px, s.PixelWidth * 4, 0);
            double luma = 0; int n = 0;
            for (int i = 0; i < px.Length; i += 16)
            {
                int a = px[i + 3];
                if (a < 128) continue;
                luma += (0.0722 * px[i] + 0.7152 * px[i + 1] + 0.2126 * px[i + 2]) / a;
                n++;
            }
            return n > 0 && luma / n > 0.9;
        }
        catch { return false; }
    }

    // ───────── Store apps: the big logo from the package ─────────

    /// <summary>
    /// A Store app's own large logo without a background square (the "unplated" one Windows uses on the taskbar), from
    /// its package folder. Null when the app has none (Windows' own picture is used then).
    /// </summary>
    public static string? PackageLogo(string installPath, string appUserModelId, bool lightTheme = false)
    {
        try
        {
            var manifest = Path.Combine(installPath, "AppxManifest.xml");
            if (!File.Exists(manifest)) return null;
            var appId = appUserModelId.Contains('!') ? appUserModelId[(appUserModelId.IndexOf('!') + 1)..] : null;
            var doc = XDocument.Load(manifest);
            var app = doc.Descendants().Where(e => e.Name.LocalName == "Application")
                .FirstOrDefault(e => appId is null || string.Equals((string?)e.Attribute("Id"), appId, StringComparison.OrdinalIgnoreCase));
            var ve = app?.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements");
            var logo = (string?)ve?.Attribute("Square44x44Logo");
            if (string.IsNullOrEmpty(logo)) return null;
            var rel = logo.Replace('/', '\\');
            var dir = Path.Combine(installPath, Path.GetDirectoryName(rel) ?? "");
            var stem = Path.GetFileNameWithoutExtension(rel);
            if (!Directory.Exists(dir)) return null;
            // Square44x44Logo.targetsize-256_altform-unplated.png and friends: the biggest unplated one.
            // Qualifiers can be in the file name (Logo.targetsize-256_altform-unplated.png) or in folder names
            // (targetsize-256_altform-unplated\Logo.png). The light-theme variant first on a light theme.
            string? best = null;
            int bestScore = 0;
            foreach (var f in Directory.EnumerateFiles(dir, stem + "*", SearchOption.AllDirectories))
            {
                if (!Path.GetFileNameWithoutExtension(f).StartsWith(stem, StringComparison.OrdinalIgnoreCase)) continue;
                var q = Path.GetRelativePath(dir, f).ToLowerInvariant();
                if (!q.Contains("unplated") || q.Contains("contrast-")) continue;
                bool light = q.Contains("lightunplated");
                var m = System.Text.RegularExpressions.Regex.Match(q, @"targetsize-(\d+)");
                int size = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                if (size < 64) continue;
                int score = size * 2 + (light == lightTheme ? 1 : 0);
                if (score > bestScore) { bestScore = score; best = f; }
            }
            return best;
        }
        catch { return null; }
    }
}
