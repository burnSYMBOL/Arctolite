using System.Diagnostics;
using Arctolite.Core.Apps.Almanac;
using Arctolite.Core.Apps.Weather;
using Arctolite.UI.Apps.Weather;
using SkiaSharp;

/// <summary>
/// Draws Core's WeatherScene frames with the app's own Skia renderer (SkySkia.cs, linked), full-window like the app:
/// a title bar, the header and translucent cards over the sky (their top edges are the rain's ledges), and times
/// frames at the app's reduced resolutions.
/// </summary>
static class SkyScenes
{
    const int W = 1280, H = 860;

    public static void RenderAll(string outDir, string root)
    {
        MoonTexture? tex;
        using (var bmp = SKBitmap.Decode(Path.Combine(root, "assets", "moon", "moon-lroc-2k.jpg")))
        {
            var px = bmp.Copy(SKColorType.Bgra8888);
            tex = new MoonTexture(px.Bytes, px.Width, px.Height, px.RowBytes, 4, bgr: true);
        }
        var cases = new (string name, int code, double cloud, double precip, DayPart part, double sun, double wind, double moon, double seconds, double scroll)[]
        {
            ("clear-day", 0, 0, 0, DayPart.Day, 0.8, 8, double.NaN, 3, 0),
            ("partly-cloudy-day", 2, 45, 0, DayPart.Day, 0.6, 15, double.NaN, 3, 0),
            ("partly-cloudy-day-scrolled", 2, 45, 0, DayPart.Day, 0.6, 15, double.NaN, 3, 420),
            ("clear-night-meteor", 0, 0, 0, DayPart.Night, -0.7, 5, 0.62, -1, 0),
            ("partly-cloudy-night", 2, 50, 0, DayPart.Night, -0.6, 10, 0.9, 3, 0),
            ("dusk", 1, 20, 0, DayPart.Dusk, 0.02, 10, double.NaN, 3, 0),
            ("dawn", 2, 40, 0, DayPart.Dawn, -0.03, 8, double.NaN, 3, 0),
            ("overcast-day", 3, 100, 0, DayPart.Day, 0.5, 20, double.NaN, 3, 0),
            ("light-rain-day", 61, 100, 0.4, DayPart.Day, 0.5, 10, double.NaN, 3, 0),
            ("rain-day", 63, 100, 3.2, DayPart.Day, 0.5, 25, double.NaN, 3, 0),
            ("heavy-rain-gale-night", 65, 100, 12, DayPart.Night, -0.5, 55, double.NaN, 3, 0),
            ("drizzle", 53, 95, 0.4, DayPart.Day, 0.5, 10, double.NaN, 3, 0),
            ("snow-day", 73, 100, 0.8, DayPart.Day, 0.4, 12, double.NaN, 6, 0),
            ("heavy-snow-night", 75, 100, 2, DayPart.Night, -0.4, 30, double.NaN, 6, 0),
            ("thunder", 95, 100, 8, DayPart.Day, 0.5, 30, double.NaN, -2, 0),
            ("thunder-night", 95, 100, 8, DayPart.Night, -0.5, 30, double.NaN, -2, 0),
            ("fog", 45, 90, 0, DayPart.Day, 0.4, 5, double.NaN, 3, 0),
            ("fog-night", 45, 90, 0, DayPart.Night, -0.4, 5, double.NaN, 3, 0),
        };
        using var renderer = new SkySkiaRenderer();
        renderer.Moon = (pixels, illum, limb) =>
        {
            var px = MoonRender.Render(tex, pixels, new MoonRender.Request(illum, limb, 0, false), out int size);
            return (px, size);
        };
        var ledges = Cards().Select(c => ((double)c.Left + 20, (double)c.Right - 20, (double)c.Top)).ToList();
        foreach (var c in cases)
        {
            var spec = new SkySpec(WeatherCodes.Visual(c.code, c.cloud, c.precip), c.part, c.sun, c.wind, 250, c.moon, true);
            var scene = new WeatherScene(spec, W, H, seed: 7) { Parallax = c.scroll };
            scene.SetLedges(ledges.Select(l => (l.Item1, l.Item2, l.Item3 - c.scroll)));
            double secs = c.seconds;
            if (secs == -1) { while (!scene.MeteorActive && scene.Time < 60) scene.Step(1 / 60.0); for (int i = 0; i < 12; i++) scene.Step(1 / 60.0); }
            else if (secs == -2) { while (!scene.StrikeActive && scene.Time < 60) scene.Step(1 / 60.0); scene.Step(0.03); }
            else for (double t = 0; t < secs; t += 1 / 60.0) scene.Step(1 / 60.0);
            var frame = new SkyFrame();
            scene.Draw(frame);
            Save(renderer, frame, Path.Combine(outDir, $"sky-{c.name}.png"), c.scroll);
        }
        Time(renderer, outDir);
    }

    /// <summary>The page's cards (as the app lays them out at this width), in view units.</summary>
    static IEnumerable<SKRect> Cards()
    {
        float left = (W - 760) / 2f + 22, right = W - left;
        yield return new SKRect(left, 380, right, 540);   // hourly
        yield return new SKRect(left, 556, right, 980);   // ten days
    }

    static void Save(SkySkiaRenderer r, SkyFrame f, string path, double scroll)
    {
        using var surface = SKSurface.Create(new SKImageInfo(W, H, SKColorType.Bgra8888, SKAlphaType.Premul));
        var cv = surface.Canvas;
        r.Render(cv, f, W, H, 1);
        // The page over the sky: title bar, header, translucent cards (WeatherCards.CardFill at its sky-dependent alpha).
        double luma = (SkyPalette.Luma(f.Top) + SkyPalette.Luma(f.Mid)) / 2;
        byte cardAlpha = (byte)Math.Round(255 * SkyReadability.CardAlpha(luma));
        using var title = new SKFont(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), 30);
        using var place = new SKFont(SKTypeface.Default, 32);
        using var big = new SKFont(SKTypeface.Default, 96);
        using var mid = new SKFont(SKTypeface.Default, 20);
        using var small = new SKFont(SKTypeface.Default, 15);
        using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var sub = new SKPaint { IsAntialias = true, Color = new SKColor(255, 255, 255, 0xB8) };
        cv.DrawText("Weather", 24, 46, SKTextAlign.Left, title, white);
        cv.Save();
        cv.Translate(0, -(float)scroll);
        cv.DrawText("Springfield", W / 2f, 130, SKTextAlign.Center, place, white);
        cv.DrawText("21°", W / 2f + 10, 230, SKTextAlign.Center, big, white);
        cv.DrawText("Mostly cloudy", W / 2f, 266, SKTextAlign.Center, mid, white);
        cv.DrawText("H:24°  L:12°", W / 2f, 296, SKTextAlign.Center, mid, white);
        using var fill = new SKPaint { IsAntialias = true, Color = new SKColor(0x0A, 0x14, 0x28, cardAlpha) };
        using var line = new SKPaint { IsAntialias = true, Color = new SKColor(255, 255, 255, 0x28), Style = SKPaintStyle.Stroke };
        foreach (var c in Cards())
        {
            cv.DrawRoundRect(c, 20, 20, fill);
            cv.DrawRoundRect(c, 20, 20, line);
            cv.DrawText("48-HOUR FORECAST", c.Left + 16, c.Top + 28, SKTextAlign.Left, small, sub);
            cv.DrawText("Rain until 4 pm, then clearing. Gusts up to 40 km/h.", c.Left + 16, c.Top + 58, SKTextAlign.Left, small, white);
            for (int i = 0; i < 9; i++) cv.DrawText($"{14 + i}°", c.Left + 40 + i * 76, c.Top + 120, SKTextAlign.Center, mid, white);
        }
        cv.Restore();
        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        File.WriteAllBytes(path, data.ToArray());
        Console.WriteLine(path);
    }

    /// <summary>Times frames of the heaviest skies at the app's render sizes (sprites cached, as when running).</summary>
    static void Time(SkySkiaRenderer r, string outDir)
    {
        var lines = new List<string>();
        foreach (var (name, code, part, sun, wind) in new[] { ("heavy rain + gale", 65, DayPart.Night, -0.5, 55.0), ("heavy snow", 75, DayPart.Day, 0.4, 30.0), ("thunderstorm", 95, DayPart.Day, 0.5, 30.0), ("partly cloudy", 2, DayPart.Day, 0.6, 15.0), ("clear night", 0, DayPart.Night, -0.7, 5.0) })
            foreach (var (vw, vh, q) in new[] { (1920, 1080, 0.6f), (1920, 1080, 1f), (2560, 1440, 0.5f) })
            {
                var spec = new SkySpec(WeatherCodes.Visual(code, double.NaN, 4), part, sun, wind, 250, part == DayPart.Night ? 0.6 : double.NaN, true);
                var scene = new WeatherScene(spec, vw, vh, seed: 3);
                var f = new SkyFrame();
                int pw = (int)(vw * q), ph = (int)(vh * q);
                using var surface = SKSurface.Create(new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Premul));
                for (int i = 0; i < 20; i++) { scene.Step(1 / 60.0); scene.Draw(f); r.Render(surface.Canvas, f, vw, vh, q); }
                var sw = Stopwatch.StartNew();
                const int n = 120;
                for (int i = 0; i < n; i++) { scene.Step(1 / 60.0); scene.Draw(f); r.Render(surface.Canvas, f, vw, vh, q); }
                lines.Add($"{name,-18} {vw}x{vh} at {q:0.0} ({pw}x{ph} px): {sw.Elapsed.TotalMilliseconds / n:0.0} ms/frame, {f.Shapes.Count} shapes");
            }
        File.WriteAllLines(Path.Combine(outDir, "timing.txt"), lines);
        foreach (var l in lines) Console.WriteLine(l);
    }
}
