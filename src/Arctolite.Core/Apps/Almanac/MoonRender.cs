namespace Arctolite.Core.Apps.Almanac;

/// <summary>
/// A lunar colour map in equirectangular projection (longitude −180°…+180° left to right with 0° in the middle,
/// latitude +90° at the top), with a box-filtered mip chain so small moons don't sparkle. The app ships NASA's
/// Scientific Visualization Studio "CGI Moon Kit" LRO colour map (public domain), downscaled to 2048 × 1024.
/// </summary>
public sealed class MoonTexture
{
    readonly List<(int W, int H, float[] Rgb)> _levels = new();
    readonly List<(int W, int H, float[] H8)> _heights = new();

    /// <summary>The elevation map's range: one 8-bit step in kilometres (the kit's ldem_3_8bit spans about −9 … +10.8 km).</summary>
    public const double HeightKmPerStep = 19.9 / 255;
    /// <summary>The Moon's radius in kilometres.</summary>
    public const double RadiusKm = 1737.4;

    /// <summary>An elevation map is loaded (relief shading near the terminator).</summary>
    public bool HasRelief => _heights.Count > 0;

    /// <summary>Adds the elevation map (equirectangular, same layout as the colour map; any single channel is read).</summary>
    public void SetRelief(byte[] pixels, int width, int height, int stride, int bytesPerPixel)
    {
        if (width < 2 || height < 2 || pixels.Length < stride * (height - 1) + width * bytesPerPixel) throw new ArgumentException("Bad moon relief");
        _heights.Clear();
        var h8 = new float[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                h8[y * width + x] = pixels[y * stride + x * bytesPerPixel] * (float)HeightKmPerStep;
        _heights.Add((width, height, h8));
        while (_heights[^1].W >= 64)
        {
            var (w, h, src) = _heights[^1];
            int w2 = w / 2, h2 = h / 2;
            var dst = new float[w2 * h2];
            for (int y = 0; y < h2; y++)
                for (int x = 0; x < w2; x++)
                    dst[y * w2 + x] = 0.25f * (src[(2 * y) * w + 2 * x] + src[(2 * y) * w + 2 * x + 1] + src[(2 * y + 1) * w + 2 * x] + src[(2 * y + 1) * w + 2 * x + 1]);
            _heights.Add((w2, h2, dst));
        }
    }

    /// <summary>The relief level for a disc this many pixels across, and its texel size in radians.</summary>
    public int ReliefLevelFor(double discPixels, out double texelRadians)
    {
        int level = 0;
        double across = _heights[0].W / 2.0;
        while (level < _heights.Count - 1 && across / 2 >= discPixels) { across /= 2; level++; }
        texelRadians = 2 * Math.PI / _heights[level].W;
        return level;
    }

    /// <summary>Elevation in km at a latitude/longitude (radians), bilinear.</summary>
    public double Elevation(int level, double lat, double lon)
    {
        var (w, h, px) = _heights[level];
        double u = (lon / (2 * Math.PI) + 0.5) * w - 0.5;
        double v = (0.5 - lat / Math.PI) * h - 0.5;
        int x0 = (int)Math.Floor(u), y0 = (int)Math.Floor(v);
        double fx = u - x0, fy = v - y0;
        int xa = ((x0 % w) + w) % w, xb = (xa + 1) % w;
        int ya = Math.Clamp(y0, 0, h - 1), yb = Math.Clamp(y0 + 1, 0, h - 1);
        return px[ya * w + xa] * (1 - fx) * (1 - fy) + px[ya * w + xb] * fx * (1 - fy) + px[yb * w + xa] * (1 - fx) * fy + px[yb * w + xb] * fx * fy;
    }

    /// <param name="pixels">Pixel rows, top to bottom.</param>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="stride">Bytes per row.</param>
    /// <param name="bytesPerPixel">3 or 4.</param>
    /// <param name="bgr">Blue first (Windows' BGR/BGRA) rather than red first.</param>
    public MoonTexture(byte[] pixels, int width, int height, int stride, int bytesPerPixel, bool bgr)
    {
        if (width < 2 || height < 2 || pixels.Length < stride * (height - 1) + width * bytesPerPixel) throw new ArgumentException("Bad moon texture");
        var rgb = new float[width * height * 3];
        int ri = bgr ? 2 : 0, bi = bgr ? 0 : 2;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int s = y * stride + x * bytesPerPixel, d = (y * width + x) * 3;
                rgb[d] = SrgbToLinear(pixels[s + ri]);
                rgb[d + 1] = SrgbToLinear(pixels[s + 1]);
                rgb[d + 2] = SrgbToLinear(pixels[s + bi]);
            }
        _levels.Add((width, height, rgb));
        while (_levels[^1].W >= 64)
        {
            var (w, h, src) = _levels[^1];
            int w2 = w / 2, h2 = h / 2;
            var dst = new float[w2 * h2 * 3];
            for (int y = 0; y < h2; y++)
                for (int x = 0; x < w2; x++)
                    for (int c = 0; c < 3; c++)
                        dst[(y * w2 + x) * 3 + c] = 0.25f * (src[((2 * y) * w + 2 * x) * 3 + c] + src[((2 * y) * w + 2 * x + 1) * 3 + c]
                            + src[((2 * y + 1) * w + 2 * x) * 3 + c] + src[((2 * y + 1) * w + 2 * x + 1) * 3 + c]);
            _levels.Add((w2, h2, dst));
        }
    }

    public int Width => _levels[0].W;
    public int Height => _levels[0].H;
    public int Levels => _levels.Count;

    /// <summary>The level whose texels are about one per output pixel for a disc this many pixels across.</summary>
    public int LevelFor(double discPixels)
    {
        // The visible hemisphere spans half the map's width across the disc.
        double texelsAcross = Width / 2.0;
        int level = 0;
        while (level < _levels.Count - 1 && texelsAcross / 2 >= discPixels) { texelsAcross /= 2; level++; }
        return level;
    }

    /// <summary>Linear RGB at a selenographic latitude/longitude (radians), bilinear, wrapping in longitude.</summary>
    public void Sample(int level, double lat, double lon, out float r, out float g, out float b)
    {
        var (w, h, px) = _levels[level];
        double u = (lon / (2 * Math.PI) + 0.5) * w - 0.5;
        double v = (0.5 - lat / Math.PI) * h - 0.5;
        int x0 = (int)Math.Floor(u), y0 = (int)Math.Floor(v);
        float fx = (float)(u - x0), fy = (float)(v - y0);
        int xa = ((x0 % w) + w) % w, xb = (xa + 1) % w;
        int ya = Math.Clamp(y0, 0, h - 1), yb = Math.Clamp(y0 + 1, 0, h - 1);
        int i00 = (ya * w + xa) * 3, i10 = (ya * w + xb) * 3, i01 = (yb * w + xa) * 3, i11 = (yb * w + xb) * 3;
        float w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;
        r = px[i00] * w00 + px[i10] * w10 + px[i01] * w01 + px[i11] * w11;
        g = px[i00 + 1] * w00 + px[i10 + 1] * w10 + px[i01 + 1] * w01 + px[i11 + 1] * w11;
        b = px[i00 + 2] * w00 + px[i10 + 2] * w10 + px[i01 + 2] * w01 + px[i11 + 2] * w11;
    }

    static readonly float[] ToLinear = Enumerable.Range(0, 256).Select(i =>
    {
        double c = i / 255.0;
        return (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
    }).ToArray();

    static float SrgbToLinear(byte v) => ToLinear[v];
}

/// <summary>
/// Renders a photographic Moon: the colour map wrapped on a sphere seen face-on (the mean near side, no libration),
/// turned so its north points where the sky puts it, lit from the Sun's direction for the phase (the lit fraction and
/// the bright limb's position angle from the Meeus engine) with the lunar-Lambert photometric law (the full Moon is
/// nearly flat, a crescent darkens towards the terminator, with gentle limb darkening), a softened terminator, faint
/// bluish earthshine on the night side (strongest near new moon) and an optional soft glow. Pure managed code, so it
/// runs off the UI thread and is the same on every platform; returns premultiplied BGRA.
/// </summary>
public static class MoonRender
{
    /// <summary>The glow's reach beyond the disc, as a fraction of the radius (the image is this much bigger each side).</summary>
    public const double GlowMargin = 0.16;

    /// <summary>What to draw.</summary>
    /// <param name="Illumination">The lit fraction, 0–1.</param>
    /// <param name="LimbAngle">The bright limb's direction, degrees counter-clockwise from up on screen.</param>
    /// <param name="NorthAngle">Where the Moon's north points on screen, degrees counter-clockwise from up.</param>
    /// <param name="Glow">Draw the soft halo (the image then has <see cref="GlowMargin"/> around the disc).</param>
    public readonly record struct Request(double Illumination, double LimbAngle, double NorthAngle, bool Glow)
    {
        /// <summary>The same request rounded to the cache's steps (0.5 % lit, 2° of angle): renders are reused per step.</summary>
        public Request Quantized() => new(Math.Round(Math.Clamp(Illumination, 0, 1) * 200) / 200,
            Q(LimbAngle), Q(NorthAngle), Glow);

        static double Q(double a) { a = ((a % 360) + 360) % 360; return Math.Round(a / 2) * 2 % 360; }
    }

    /// <summary>The image's side in pixels for a disc of this diameter.</summary>
    public static int ImageSize(int discPixels, bool glow) => glow ? (int)Math.Ceiling(discPixels * (1 + 2 * GlowMargin)) : discPixels;

    /// <summary>Renders the Moon into a square premultiplied-BGRA image of <see cref="ImageSize"/> pixels.</summary>
    public static byte[] Render(MoonTexture tex, int discPixels, Request q, out int size)
    {
        size = ImageSize(discPixels, q.Glow);
        var outPx = new byte[size * size * 4];
        double r = discPixels / 2.0, c = size / 2.0;
        int level = tex.LevelFor(discPixels);
        int hLevel = 0;
        double hStep = 0;
        bool relief = tex.HasRelief && discPixels >= 48;
        if (relief) hLevel = tex.ReliefLevelFor(discPixels, out hStep);
        // Relief is exaggerated (the real slopes at this scale are a few degrees) so the terminator shows its craters.
        const double ReliefGain = 5;

        double k = Math.Clamp(q.Illumination, 0, 1);
        double phase = Math.Acos(Math.Clamp(2 * k - 1, -1, 1)); // Sun–Moon–Earth angle
        double th = q.LimbAngle * Math.PI / 180;
        // Screen frame: X right, Y up, Z towards the viewer. The bright limb's direction on screen and the Sun from there.
        double bx = -Math.Sin(th), by = Math.Cos(th);
        double sx = Math.Sin(phase) * bx, sy = Math.Sin(phase) * by, sz = Math.Cos(phase);
        double nA = q.NorthAngle * Math.PI / 180, cn = Math.Cos(nA), sn = Math.Sin(nA);

        // Lunar-Lambert: the Lommel–Seeliger share falls with phase angle (after McEwen 1991): ~1 at full, ~0.3 at
        // quarter, ~0 for a thin crescent (which then darkens towards the terminator like a matte ball).
        double deg = phase * 180 / Math.PI;
        double L = Math.Pow(Math.Clamp(1 - deg / 125, 0, 1), 1.4);
        // The real Moon dims a lot away from full; a photographer exposes for it, so only a little of that shows.
        double phaseGain = 0.85 + 0.15 * Math.Pow(Math.Cos(phase / 2), 2);
        // Earthshine: the Earth is "full" when the Moon is new. A small fraction of daylight, slightly blue.
        double earth = 0.006 + 0.02 * Math.Pow(1 - k, 2);
        const double exposure = 1.75; // the map's albedo is dark; bring the highlands up to a bright grey, not white

        for (int py = 0; py < size; py++)
        {
            for (int px = 0; px < size; px++)
            {
                double X = (px + 0.5 - c) / r, Y = -(py + 0.5 - c) / r;
                double d2 = X * X + Y * Y, d = Math.Sqrt(d2);
                int o = (py * size + px) * 4;
                // Anti-aliased rim: coverage of this pixel by the disc.
                double cover = Math.Clamp((1 - d) * r + 0.5, 0, 1);
                double cr = 0, cg = 0, cb = 0;
                if (cover > 0)
                {
                    double Xs = X, Ys = Y;
                    if (d > 1) { Xs /= d; Ys /= d; }
                    double Z = Math.Sqrt(Math.Max(0, 1 - Xs * Xs - Ys * Ys));
                    // Into the Moon's own frame (turn the screen by −north): xm east, ym north, Z to Earth.
                    double xm = Xs * cn + Ys * sn, ym = -Xs * sn + Ys * cn;
                    double lat = Math.Asin(Math.Clamp(ym, -1, 1)), lon = Math.Atan2(xm, Z);
                    tex.Sample(level, lat, lon, out float tr, out float tg, out float tb);

                    double mu0 = Xs * sx + Ys * sy + Z * sz; // cos incidence (smooth sphere)
                    double mu = Math.Max(Z, 0.02);           // cos emission
                    // Relief only where the smooth surface is lit or just past the terminator (peaks catching the
                    // light), and fading out towards the limb, where it's foreshortened away.
                    if (relief && mu0 > -0.12 && Z > 0.02)
                    {
                        // The surface normal tilted by the local slopes (central differences on the elevation map).
                        double cl = Math.Max(Math.Cos(lat), 0.1);
                        double dE = (tex.Elevation(hLevel, lat, lon + hStep) - tex.Elevation(hLevel, lat, lon - hStep)) / (2 * hStep * cl * MoonTexture.RadiusKm);
                        double dN = (tex.Elevation(hLevel, lat + hStep, lon) - tex.Elevation(hLevel, lat - hStep, lon)) / (2 * hStep * MoonTexture.RadiusKm);
                        double fade = ReliefGain * SmoothStep(0.02, 0.3, Z);
                        dE *= fade; dN *= fade;
                        double sl = Math.Sin(lat), so = Math.Sin(lon), co = Math.Cos(lon), cla = Math.Cos(lat);
                        // Moon frame: position, east and north tangents.
                        double nx = cla * so - dE * co - dN * (-sl * so);
                        double ny = sl - dN * cla;
                        double nz = cla * co - dE * (-so) - dN * (-sl * co);
                        double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        nx /= nl; ny /= nl; nz /= nl;
                        // Back to the screen frame.
                        double Xn = nx * cn - ny * sn, Yn = nx * sn + ny * cn;
                        mu0 = Math.Min(Xn * sx + Yn * sy + nz * sz, mu0 + 0.35);
                    }
                    // A softened terminator (ragged where the relief catches the light; never a clean cut-out).
                    double soft = SmoothStep(-0.03, 0.08, mu0);
                    double m0 = Math.Max(mu0, 0);
                    double ls = m0 > 0 ? 2 * m0 / (m0 + mu) : 0;
                    double shade = ((1 - L) * m0 + L * ls) * phaseGain * soft;
                    // Gentle limb darkening towards the edge (and its slight warm cast).
                    double limb = 0.86 + 0.14 * Math.Sqrt(Z);
                    double day = shade * limb * exposure;
                    double night = earth * Math.Pow(Z, 0.6) * (1 - soft);

                    // Moon colour: the map's own hue, softened (the real Moon looks warm grey), plus blue earthshine.
                    double grey = 0.2126 * tr + 0.7152 * tg + 0.0722 * tb;
                    double sat = 0.55;
                    double mr = grey + (tr - grey) * sat, mg = grey + (tg - grey) * sat, mb = grey + (tb - grey) * sat;
                    cr = mr * (day * 1.03 + night * 0.82);
                    cg = mg * (day * 1.0 + night * 0.92);
                    cb = mb * (day * 0.94 + night * 1.15);
                    // A faint floor so the night side reads as a disc against the dark UI.
                    double floor = 0.0035 * (1 - soft);
                    cr += floor; cg += floor; cb += floor * 1.2;
                }

                // Glow: a soft halo, brighter for a fuller Moon.
                double ga = 0;
                if (q.Glow && cover < 1 && d > 0)
                {
                    double t = Math.Max(0, (d - 1) / GlowMargin);
                    // Brightest beside the lit limb (a point just inside the rim: is it in sunlight?).
                    double litRim = SmoothStep(-0.1, 0.25, 0.954 * (X / d * sx + Y / d * sy) + 0.3 * sz);
                    if (t < 1) { double f = 1 - t; ga = 0.24 * (0.25 + 0.75 * k) * (0.12 + 0.88 * litRim) * f * f * Math.Exp(-3 * t); }
                }

                // Tone map (soft shoulder) and back to sRGB; composite the glow under the disc's coverage.
                double R = ToSrgb(Shoulder(cr)), G = ToSrgb(Shoulder(cg)), B = ToSrgb(Shoulder(cb));
                double a = cover + (1 - cover) * ga;
                if (a <= 0) continue;
                double gr = 0.93 * ga * (1 - cover), gg = 0.94 * ga * (1 - cover), gb = 1.0 * ga * (1 - cover);
                outPx[o] = ToByte(B * cover + gb);
                outPx[o + 1] = ToByte(G * cover + gg);
                outPx[o + 2] = ToByte(R * cover + gr);
                outPx[o + 3] = ToByte(a);
            }
        }
        return outPx;
    }

    static double SmoothStep(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    static double Shoulder(double x) => x <= 0.8 ? x : 0.8 + 0.2 * (1 - Math.Exp(-(x - 0.8) / 0.2));

    static double ToSrgb(double c)
    {
        c = Math.Clamp(c, 0, 1);
        return c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
    }

    static byte ToByte(double v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);

    /// <summary>The lit fraction of a rendered image's disc: the share of disc pixels clearly brighter than earthshine (for tests).</summary>
    public static double LitShare(byte[] bgra, int size, int discPixels)
    {
        double r = discPixels / 2.0, c = size / 2.0;
        int lit = 0, all = 0;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double X = (x + 0.5 - c) / r, Y = (y + 0.5 - c) / r;
                if (X * X + Y * Y > 0.9) continue;
                all++;
                int o = (y * size + x) * 4;
                if (bgra[o + 2] > 60) lit++;
            }
        return all == 0 ? 0 : lit / (double)all;
    }
}
