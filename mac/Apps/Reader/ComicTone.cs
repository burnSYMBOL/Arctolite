using Avalonia.Platform;

namespace Arctolite.UI.Apps.Reader;

/// <summary>How a comic's pictures are touched up on screen (the files stay as they are): 0 is "as drawn", everything from -1 to 1; sharpness from 0.</summary>
public readonly record struct ComicTone(double Light, double Contrast, double Colour, double Sharp, bool Paper)
{
    public bool None => this == default;
    /// <summary>The picture touched up; the one given is disposed of when there was something to do.</summary>
    internal unsafe Bitmap Apply(Bitmap b)
    {
        if (None) return b; int w = b.PixelSize.Width, h = b.PixelSize.Height; var to = new WriteableBitmap(b.PixelSize, b.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var f = to.Lock())
        {
            b.CopyPixels(new PixelRect(0, 0, w, h), f.Address, f.RowBytes * h, f.RowBytes); if (b.Format == PixelFormat.Rgba8888) for (int y = 0; y < h; y++) { byte* p = (byte*)f.Address + y * f.RowBytes; for (int x = 0; x < w; x++, p += 4) (p[0], p[2]) = (p[2], p[0]); }
            Work((byte*)f.Address, w, h, f.RowBytes);
        }
        b.Dispose(); return to;
    }
    internal unsafe void Work(byte* at, int w, int h, int stride)
    {
        // Yellowed, faded paper: what most of the page's light parts look like becomes white, the darkest ink black.
        double[] lo = [0, 0, 0], hi = [255, 255, 255];
        if (Paper) { var n = new int[3][]; for (int c = 0; c < 3; c++) n[c] = new int[256]; int count = 0; for (int y = 0; y < h; y += 4) { byte* p = at + y * stride; for (int x = 0; x < w; x += 4, count++) for (int c = 0; c < 3; c++) n[c][p[x * 4 + c]]++; } for (int c = 0; c < 3; c++) { int sum = 0, i = 0; for (; i < 120 && sum < count * 0.01; i++) sum += n[c][i]; lo[c] = Math.Max(0, i - 1); sum = 0; for (i = 255; i > 140 && sum < count * 0.12; i--) sum += n[c][i]; hi[c] = Math.Min(255, i + 1); } }
        double k = Contrast >= 0 ? 1 + Contrast * 1.2 : 1 + Contrast * 0.7, g = Math.Pow(2, -Light); var map = new byte[3 * 256]; for (int c = 0; c < 3; c++) for (int v = 0; v < 256; v++) { double x = Math.Clamp((v - lo[c]) / Math.Max(1, hi[c] - lo[c]), 0, 1); x = Math.Pow(x, g); x = (x - 0.5) * k + 0.5; map[c * 256 + v] = (byte)Math.Clamp(Math.Round(x * 255), 0, 255); }
        int sat = (int)Math.Round((1 + Colour) * 256); bool grey = sat != 256; var self = this;
        Parallel.For(0, Math.Max(1, h / 64 + 1), part => { fixed (byte* m = map) for (int y = part * 64; y < Math.Min(h, part * 64 + 64); y++) { byte* p = at + y * stride; for (int x = 0; x < w; x++, p += 4) { int b = m[p[0]], gr = m[256 + p[1]], r = m[512 + p[2]]; if (grey) { int l = (b * 29 + gr * 150 + r * 77) >> 8; b = Cap(l + ((b - l) * sat >> 8)); gr = Cap(l + ((gr - l) * sat >> 8)); r = Cap(l + ((r - l) * sat >> 8)); } p[0] = (byte)b; p[1] = (byte)gr; p[2] = (byte)r; } } });
        if (Sharp <= 0.01 || w < 3 || h < 3) return;
        // Sharper: what differs from the pixels around is made to differ more.
        int s = (int)Math.Round(Sharp * 90); var above = new byte[w * 4]; var here = new byte[w * 4]; new Span<byte>(at, w * 4).CopyTo(here);
        for (int y = 1; y < h - 1; y++) { (above, here) = (here, above); byte* p = at + y * stride; new Span<byte>(p, w * 4).CopyTo(here); byte* below = p + stride; for (int x = 4; x < w * 4 - 4; x++) { if ((x & 3) == 3) continue; int v = here[x], around = here[x - 4] + here[x + 4] + above[x] + below[x]; p[x] = (byte)Cap(v + ((v * 4 - around) * s >> 8)); } }
    }
    static int Cap(int v) => v < 0 ? 0 : v > 255 ? 255 : v;
}
