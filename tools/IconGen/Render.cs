using SkiaSharp;

namespace IconGen;

/// <summary>
/// Draws the icons (5.0, see <see cref="Objects"/>): a realistic object on a fully transparent background with a soft
/// drop shadow. 40 px and up use the full drawing; 16–32 px use the simplified one, a touch larger, with a thin dark
/// contour instead of the drop shadow so they read on any wallpaper.
/// </summary>
static class Render
{
    public static bool IsLauncher(string app) => app is "Launch" or "Home";

    public static SKImage Icon(string app, int px) => px <= 32 ? Small(app, px) : Full(app, px);

    /// <summary>The icon (the objects have no separate symbol any more; kept for the GitHub banners).</summary>
    public static SKImage Bare(string app, int px) => Full(app, px);

    /// <summary>Identity: the banners draw the whole picture.</summary>
    public static SKMatrix SymbolMatrix(string app) => SKMatrix.Identity;

    /// <summary>A rounded square (the banners' frame helper).</summary>
    public static SKPath Shape(float at, float size)
    {
        var p = new SKPath();
        p.AddRoundRect(new SKRect(at, at, at + size, at + size), size * 0.235f, size * 0.235f);
        return p;
    }

    static SKImage Full(string app, int px)
    {
        float k = px / 256f;
        using var surface = SKSurface.Create(new SKImageInfo(px, px, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        c.Scale(k);
        // Room for the shadow: the object fills ~92% of the box, a little above centre.
        c.Translate(128, 124); c.Scale(0.92f); c.Translate(-128, -128);
        using var layer = new SKPaint { ImageFilter = SKImageFilter.CreateDropShadow(0, 5 * k, 5 * k, 5 * k, new SKColor(0, 0, 0, 0x48)) };
        c.SaveLayer(layer);
        new Objects(c, small: false).Draw(app);
        c.Restore();
        return surface.Snapshot();
    }

    static readonly Dictionary<string, SKRect> Bounds = new();

    /// <summary>Where the simplified drawing actually puts paint (alpha &gt; 10%), in the 256 box.</summary>
    static SKRect SmallBounds(string app)
    {
        if (Bounds.TryGetValue(app, out var r)) return r;
        using var bmp = new SKBitmap(new SKImageInfo(256, 256, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var cv = new SKCanvas(bmp)) { cv.Clear(SKColors.Transparent); new Objects(cv, small: true).Draw(app); }
        int x0 = 256, y0 = 256, x1 = -1, y1 = -1;
        for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
                if (bmp.GetPixel(x, y).Alpha > 26) { x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y); }
        return Bounds[app] = new SKRect(x0, y0, x1 + 1, y1 + 1);
    }

    static SKImage Small(string app, int px)
    {
        float k = px / 256f;
        // Draw the simplified object, then lay it over a 1 px dark contour of its own silhouette.
        using var obj = SKSurface.Create(new SKImageInfo(px, px, SKColorType.Rgba8888, SKAlphaType.Premul));
        var o = obj.Canvas;
        o.Clear(SKColors.Transparent);
        // Fill the frame: the simplified object's own bounds, scaled so its longer side spans all but the contour's pixel.
        var b = SmallBounds(app);
        float fit = (px - 2f) / Math.Max(b.Width, b.Height);
        o.Translate(px / 2f, px / 2f); o.Scale(fit); o.Translate(-b.MidX, -b.MidY);
        new Objects(o, small: true).Draw(app);
        using var img = obj.Snapshot();

        using var surface = SKSurface.Create(new SKImageInfo(px, px, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        using var contour = new SKPaint
        {
            ImageFilter = SKImageFilter.CreateColorFilter(SKColorFilter.CreateBlendMode(new SKColor(0x10, 0x14, 0x20, 0x8C), SKBlendMode.SrcIn), SKImageFilter.CreateDilate(1, 1)),
        };
        c.DrawImage(img, 0, 0, contour);
        c.DrawImage(img, 0, 0);
        return surface.Snapshot();
    }

    // ------------------------------------------------------------------ encoding

    public static byte[] Png(SKImage img) { using var d = img.Encode(SKEncodedImageFormat.Png, 100); return d.ToArray(); }
    public static byte[] Webp(SKImage img, int quality = 90) { using var d = img.Encode(SKEncodedImageFormat.Webp, quality); return d.ToArray(); }

    /// <summary>Straight (un-premultiplied) BGRA pixels, top row first.</summary>
    static byte[] Bgra(SKImage img)
    {
        var info = new SKImageInfo(img.Width, img.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var bmp = new SKBitmap(info);
        using (var pm = bmp.PeekPixels()) img.ReadPixels(pm, 0, 0);
        return bmp.Bytes;
    }

    /// <summary>A classic 32-bit DIB icon frame (BITMAPINFOHEADER, bottom-up BGRA, then a 1-bit AND mask).</summary>
    static byte[] Dib(SKImage img)
    {
        int w = img.Width, h = img.Height;
        var px = Bgra(img);
        int maskStride = ((w + 31) / 32) * 4;
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write(40); bw.Write(w); bw.Write(h * 2); bw.Write((short)1); bw.Write((short)32);
        bw.Write(0); bw.Write(w * h * 4 + maskStride * h); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
        for (int y = h - 1; y >= 0; y--) bw.Write(px, y * w * 4, w * 4);
        for (int y = h - 1; y >= 0; y--)
        {
            var row = new byte[maskStride];
            for (int x = 0; x < w; x++)
                if (px[(y * w + x) * 4 + 3] == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
            bw.Write(row);
        }
        return ms.ToArray();
    }

    /// <summary>
    /// An .ico with every size drawn at its own size: up to 48 px as classic DIB frames (what Explorer and the
    /// taskbar render best), 64 px and up PNG-compressed.
    /// </summary>
    public static byte[] Ico(string app, int[] sizes)
    {
        var frames = sizes.Select(s => { using var img = Icon(app, s); return (s, data: s >= 64 ? Png(img) : Dib(img)); }).ToList();
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write((short)0); bw.Write((short)1); bw.Write((short)frames.Count);
        int offset = 6 + 16 * frames.Count;
        foreach (var (s, data) in frames)
        {
            bw.Write((byte)(s % 256)); bw.Write((byte)(s % 256)); bw.Write((byte)0); bw.Write((byte)0);
            bw.Write((short)1); bw.Write((short)32); bw.Write(data.Length); bw.Write(offset);
            offset += data.Length;
        }
        foreach (var (_, data) in frames) bw.Write(data);
        return ms.ToArray();
    }
}
