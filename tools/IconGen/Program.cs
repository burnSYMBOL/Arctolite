using IconGen;
using SkiaSharp;

// Renders every Arctolite app's icon and GitHub banner. Run from anywhere inside the repo:
//   dotnet run --project tools/IconGen [-- --preview <dir>] [--only-preview] [--apps Launch,Music]
// Writes assets/apps/Arctolite<App>.ico (16–256 px, each size drawn at its own size), assets/apps/png/Arctolite<App>.png
// (512 px), assets/Arctolite.ico and assets/Arctolite.png (the Launch icon, embedded by ArctoliteLaunch),
// docs/github/svg/<app>-hero.svg, docs/github/svg/arctolite-hero.svg and the contact sheet docs/design/icons-sheet.png
// (every icon at 256 px and at 48/32/24/16 px, on light, dark and a busy photo-like backdrop).
// --preview writes to <dir>: sheet.png (the same contact sheet) and zoom.png (16–48 px enlarged 4× pixel for pixel).

var root = Directory.GetCurrentDirectory();
while (!File.Exists(Path.Combine(root, "Arctolite.slnx"))) root = Path.GetDirectoryName(root) ?? throw new Exception("Run inside the Arctolite repo.");

string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
var apps = Arg("--apps")?.Split(',') ?? Symbols.Apps;

if (!args.Contains("--only-preview"))
{
    var icoDir = Path.Combine(root, "assets", "apps");
    var pngDir = Path.Combine(icoDir, "png");
    var svgDir = Path.Combine(root, "docs", "github", "svg");
    Directory.CreateDirectory(pngDir);
    Directory.CreateDirectory(svgDir);

    foreach (var app in apps)
    {
        var ico = Render.Ico(app, Sizes.Ico);
        File.WriteAllBytes(Path.Combine(icoDir, $"Arctolite{app}.ico"), ico);
        using (var img = Render.Icon(app, 512)) File.WriteAllBytes(Path.Combine(pngDir, $"Arctolite{app}.png"), Render.Png(img));
        if (app == "Launch")
        {
            File.WriteAllBytes(Path.Combine(root, "assets", "Arctolite.ico"), ico);
            using var img = Render.Icon(app, 256);
            File.WriteAllBytes(Path.Combine(root, "assets", "Arctolite.png"), Render.Png(img));
        }
    }
    foreach (var a in Svg.Apps) File.WriteAllText(Path.Combine(svgDir, $"{a.Id.ToLowerInvariant()}-hero.svg"), Svg.Hero(a));
    File.WriteAllText(Path.Combine(svgDir, "arctolite-hero.svg"), Svg.Suite());
    if (Arg("--apps") is null) Preview.Sheet(apps, Path.Combine(root, "docs", "design", "icons-sheet.png"));
    Console.WriteLine($"Icons: {icoDir}\nSVGs: {svgDir}");
}

if (Arg("--preview") is { } dir)
{
    Directory.CreateDirectory(dir);
    Preview.Sheet(apps, Path.Combine(dir, "sheet.png"));
    Preview.Zoom(apps, Path.Combine(dir, "zoom.png"));
    Preview.Smalls(apps, Path.Combine(dir, "smalls.png"));
    Console.WriteLine("Preview: " + dir);
}

static class Sizes
{
    public static readonly int[] Ico = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];
}

static class Preview
{
    static readonly SKColor Light = new(0xF4, 0xF5, 0xF8), Dark = new(0x16, 0x17, 0x1C), Busy = SKColors.Transparent;

    /// <summary>A flat backdrop, or (Busy) a photo-like one: a sunset gradient with blurred, colourful blobs and grain.</summary>
    static void Backdrop(SKCanvas c, SKColor bg, SKRect r)
    {
        if (bg != Busy) { using var p = new SKPaint { Color = bg }; c.DrawRect(r, p); return; }
        c.Save(); c.ClipRect(r);
        using (var g = new SKPaint { Shader = SKShader.CreateLinearGradient(new(r.Left, r.Top), new(r.Right, r.Bottom),
                   [new SKColor(0x1E, 0x3C, 0x72), new SKColor(0xE0, 0x7A, 0x5F), new SKColor(0xF2, 0xCC, 0x8F), new SKColor(0x3D, 0x5A, 0x40)], null, SKShaderTileMode.Clamp) })
            c.DrawRect(r, g);
        var rnd = new Random(5);
        SKColor[] cols = [new(0xFF, 0xFF, 0xFF, 0xB0), new(0x10, 0x20, 0x10, 0xC0), new(0x2E, 0x8B, 0x57, 0xB0), new(0x87, 0xCE, 0xEB, 0xC0), new(0x8B, 0x45, 0x13, 0xB0), new(0xFF, 0xD7, 0x00, 0x90)];
        for (int i = 0; i < (int)(r.Width * r.Height / 9000); i++)
        {
            using var p = new SKPaint { IsAntialias = true, Color = cols[rnd.Next(cols.Length)], MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6 + rnd.Next(18)) };
            c.DrawCircle(r.Left + rnd.Next((int)r.Width), r.Top + rnd.Next((int)r.Height), 10 + rnd.Next(70), p);
        }
        using (var n = new SKPaint { Shader = SKShader.CreatePerlinNoiseFractalNoise(0.8f, 0.8f, 2, 3), Color = SKColors.White.WithAlpha(50), BlendMode = SKBlendMode.Overlay })
            c.DrawRect(r, n);
        c.Restore();
    }
    const int Cols = 9, Gap = 28;

    /// <summary>The contact sheet: all icons at 256 px on light, then on dark, then rows of 48/32/24/16 px on each.</summary>
    public static void Sheet(string[] apps, string file)
    {
        int rows = (apps.Length + Cols - 1) / Cols;
        int w = Cols * (256 + Gap) + Gap;
        int bigH = rows * (256 + Gap) + Gap;
        int[] small = [48, 32, 24, 16];
        int smallStep = Math.Max(48 + 16, (w - Gap) / apps.Length);
        int smallH = small.Sum(s => s + 18) + Gap;
        int h = 3 * bigH + 3 * smallH;
        using var surface = SKSurface.Create(new SKImageInfo(w, h));
        var c = surface.Canvas;
        float y = 0;
        foreach (var bg in new[] { Light, Dark, Busy })
        {
            Backdrop(c, bg, new SKRect(0, y, w, y + bigH));
            for (int i = 0; i < apps.Length; i++)
            {
                using var img = Render.Icon(apps[i], 256);
                c.DrawImage(img, Gap + i % Cols * (256 + Gap), y + Gap + i / Cols * (256 + Gap));
            }
            y += bigH;
        }
        foreach (var bg in new[] { Light, Dark, Busy })
        {
            Backdrop(c, bg, new SKRect(0, y, w, y + smallH));
            float sy = y + Gap / 2f;
            foreach (var s in small)
            {
                for (int i = 0; i < apps.Length; i++)
                {
                    using var img = Render.Icon(apps[i], s);
                    c.DrawImage(img, Gap / 2 + i * smallStep + (smallStep - s) / 2, sy);
                }
                sy += s + 18;
            }
            y += smallH;
        }
        using var snap = surface.Snapshot();
        File.WriteAllBytes(file, Render.Png(snap));
    }

    /// <summary>48/32/24/16 px rows on light, dark and busy, enlarged 2× pixel for pixel (for checking legibility).</summary>
    public static void Smalls(string[] apps, string file)
    {
        int[] sizes = [48, 32, 24, 16];
        const int z = 2, step = 56;
        int w = (apps.Length + 1) / 2 * step * z + 16, bandH = sizes.Sum(s => s + 8) + 8;
        using var surface = SKSurface.Create(new SKImageInfo(w, 6 * bandH * z));
        var c = surface.Canvas;
        int half = (apps.Length + 1) / 2;
        float y = 0;
        foreach (var bg in new[] { Light, Dark, Busy })
            for (int part = 0; part < 2; part++)
            {
                Backdrop(c, bg, new SKRect(0, y, w, y + bandH * z));
                float sy = y + 8;
                foreach (var s in sizes)
                {
                    for (int i = part * half, j = 0; i < Math.Min(apps.Length, (part + 1) * half); i++, j++)
                    {
                        using var img = Render.Icon(apps[i], s);
                        c.DrawImage(img, new SKRect(0, 0, s, s), SKRect.Create(8 + j * step * z, sy, s * z, s * z), new SKSamplingOptions(SKFilterMode.Nearest));
                    }
                    sy += (s + 8) * z;
                }
                y += bandH * z;
            }
        using var snap = surface.Snapshot();
        File.WriteAllBytes(file, Render.Png(snap));
    }

    /// <summary>16–48 px enlarged 4× pixel for pixel (nearest neighbour), light and dark halves.</summary>
    public static void Zoom(string[] apps, string file)
    {
        int[] sizes = [48, 32, 24, 16];
        const int z = 4, g = 8;
        int rowW = sizes.Sum(s => s * z + g) + g;
        int rowH = 48 * z + g;
        using var surface = SKSurface.Create(new SKImageInfo(rowW * 2, rowH * apps.Length + g));
        var c = surface.Canvas;
        using (var l = new SKPaint { Color = Light }) c.DrawRect(0, 0, rowW, rowH * apps.Length + g, l);
        using (var d = new SKPaint { Color = Dark }) c.DrawRect(rowW, 0, rowW, rowH * apps.Length + g, d);
        using var nearest = new SKPaint { IsAntialias = false };
        for (int r = 0; r < apps.Length; r++)
            for (int half = 0; half < 2; half++)
            {
                float x = half * rowW + g;
                foreach (var s in sizes)
                {
                    using var img = Render.Icon(apps[r], s);
                    c.DrawImage(img, new SKRect(0, 0, s, s), new SKRect(x, g + r * rowH, x + s * z, g + r * rowH + s * z), new SKSamplingOptions(SKFilterMode.Nearest), nearest);
                    x += s * z + g;
                }
            }
        using var snap = surface.Snapshot();
        File.WriteAllBytes(file, Render.Png(snap));
    }
}
