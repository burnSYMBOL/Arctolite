using Arctolite.Core.Apps.Almanac;
using SkiaSharp;

var outDir = args.Length > 0 ? args[0] : "sky-preview";
Directory.CreateDirectory(outDir);
var root = AppContext.BaseDirectory;
while (root is not null && !File.Exists(Path.Combine(root, "Arctolite.slnx"))) root = Path.GetDirectoryName(root);
root ??= Directory.GetCurrentDirectory();

// ── The Moon ──
using (var bmp = SKBitmap.Decode(Path.Combine(root, "assets", "moon", "moon-lroc-2k.jpg")))
{
    var px = bmp.Copy(SKColorType.Bgra8888);
    var tex = new MoonTexture(px.Bytes, px.Width, px.Height, px.RowBytes, 4, bgr: true);
    using (var hb = SKBitmap.Decode(Path.Combine(root, "assets", "moon", "moon-ldem-1k.jpg")))
    {
        var hp = hb.Copy(SKColorType.Bgra8888);
        tex.SetRelief(hp.Bytes, hp.Width, hp.Height, hp.RowBytes, 4);
    }
    var cases = new (string name, double illum, double limb, double north, int size)[]
    {
        ("full", 1.0, 270, 0, 460), ("waxing-gibbous", 0.78, 270, 0, 460), ("first-quarter", 0.5, 270, 0, 460),
        ("waxing-crescent", 0.18, 270, 0, 460), ("new", 0.0, 270, 0, 460), ("waning-crescent", 0.12, 90, 0, 460),
        ("tilted-gibbous", 0.66, 235, -30, 460), ("small-quarter", 0.5, 270, 0, 40), ("tiny-full", 1, 270, 0, 28),
    };
    foreach (var (name, illum, limb, north, size) in cases)
    {
        var rgba = MoonRender.Render(tex, size, new MoonRender.Request(illum, limb, north, size > 60), out int s);
        Save(rgba, s, Path.Combine(outDir, $"moon-{name}.png"), new SKColor(0x10, 0x14, 0x1C));
    }
}

SkyScenes.RenderAll(outDir, root);

static void Save(byte[] bgraPremul, int size, string path, SKColor bg)
{
    using var src = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
    System.Runtime.InteropServices.Marshal.Copy(bgraPremul, 0, src.GetPixels(), bgraPremul.Length);
    using var surface = SKSurface.Create(new SKImageInfo(size, size));
    surface.Canvas.Clear(bg);
    surface.Canvas.DrawBitmap(src, 0, 0);
    using var img = surface.Snapshot();
    using var data = img.Encode(SKEncodedImageFormat.Png, 90);
    File.WriteAllBytes(path, data.ToArray());
    Console.WriteLine(path);
}

