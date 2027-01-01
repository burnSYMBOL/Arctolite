namespace Arctolite.Core.Apps.Photos;

/// <summary>
/// Bakes an <see cref="EditRecipe"/> into pixels: 32-bit BGRA (premultiplied or straight alpha both work — alpha is only
/// carried). Pure managed code, safe on any thread; the editor runs it on a screen-sized copy for the live preview and
/// on the full picture when saving.
/// </summary>
public static class PhotoEdit
{
    /// <summary>The whole recipe: repairs, geometry, light and colour, then filter, curves and detail.</summary>
    public static (byte[] pixels, int w, int h) Render(byte[] bgra, int w, int h, EditRecipe recipe, CancellationToken ct = default)
    {
        // Repairs work on a copy of their own, which then needs no second copy below.
        var from = recipe.HasRepairs ? PhotoRepair.Apply(bgra, w, h, recipe, ct) : bgra;
        var (px, ow, oh) = recipe.HasGeometry ? Geometry(from, w, h, recipe, ct) : (ReferenceEquals(from, bgra) ? (byte[])bgra.Clone() : from, w, h);
        if (recipe.HasColour) Adjust(px, recipe, ct);
        if (recipe.HasLook) PhotoLook.Apply(px, ow, oh, recipe, true, ct);
        return (px, ow, oh);
    }

    // ───────── geometry ─────────

    /// <summary>
    /// Flip, quarter turns, straighten and crop. Each output pixel is looked up in the original (bilinear), so a
    /// straightened picture stays smooth; without straightening every pixel lands exactly on an original one.
    /// </summary>
    public static (byte[] pixels, int w, int h) Geometry(byte[] src, int w, int h, EditRecipe r, CancellationToken ct = default)
    {
        var (tw, th) = r.TurnedSize(w, h);
        var (ow, oh) = r.OutputSize(w, h);
        var dst = new byte[ow * oh * 4];
        var c = r.Crop;
        double sx = c.W * tw / ow, sy = c.H * th / oh;
        double a = -r.Straighten * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        double cx = tw / 2.0, cy = th / 2.0;
        int turns = r.Turns;
        bool flip = r.FlipH, straight = Math.Abs(r.Straighten) > 1e-6;
        var po = new ParallelOptions { CancellationToken = ct };
        Parallel.For(0, oh, po, j =>
        {
            int row = j * ow * 4;
            for (int i = 0; i < ow; i++)
            {
                // A point in the straightened frame…
                double px = c.X * tw + (i + 0.5) * sx, py = c.Y * th + (j + 0.5) * sy;
                // …back to the turned picture…
                if (straight)
                {
                    double dx = px - cx, dy = py - cy;
                    px = dx * cos - dy * sin + cx;
                    py = dx * sin + dy * cos + cy;
                }
                // …back through the quarter turns (the inverse of a clockwise turn)…
                double x, y;
                switch (turns)
                {
                    case 1: x = py; y = h - px; break;
                    case 2: x = w - px; y = h - py; break;
                    case 3: x = w - py; y = px; break;
                    default: x = px; y = py; break;
                }
                // …and the flip.
                if (flip) x = w - x;
                Sample(src, w, h, x - 0.5, y - 0.5, dst, row + i * 4);
            }
        });
        return (dst, ow, oh);
    }

    internal static void Sample(byte[] src, int w, int h, double x, double y, byte[] dst, int at)
    {
        x = Math.Clamp(x, 0, w - 1);
        y = Math.Clamp(y, 0, h - 1);
        int x0 = (int)x, y0 = (int)y;
        double fx = x - x0, fy = y - y0;
        if (fx < 1e-6 && fy < 1e-6)
        {
            Buffer.BlockCopy(src, (y0 * w + x0) * 4, dst, at, 4);
            return;
        }
        int x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
        int i00 = (y0 * w + x0) * 4, i10 = (y0 * w + x1) * 4, i01 = (y1 * w + x0) * 4, i11 = (y1 * w + x1) * 4;
        double w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;
        for (int k = 0; k < 4; k++)
            dst[at + k] = (byte)Math.Clamp((int)Math.Round(src[i00 + k] * w00 + src[i10 + k] * w10 + src[i01 + k] * w01 + src[i11 + k] * w11), 0, 255);
    }

    // ───────── light and colour ─────────

    static readonly float[] ToLinear = Enumerable.Range(0, 256).Select(i =>
    {
        double v = i / 255.0;
        return (float)(v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4));
    }).ToArray();

    const int EncodeSteps = 4096;
    static readonly float[] ToGamma = Enumerable.Range(0, EncodeSteps + 1).Select(i =>
    {
        double v = (double)i / EncodeSteps;
        return (float)(v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055);
    }).ToArray();

    static float Encode(float lin) => lin <= 0 ? 0 : lin >= 1 ? 1 : ToGamma[(int)(lin * EncodeSteps + 0.5f)];

    /// <summary>
    /// The light and colour sliders, in place. Exposure and white balance (warmth, tint) work on linear light; brightness,
    /// contrast, highlights, shadows, saturation and vibrance on the picture as you see it.
    /// </summary>
    public static void Adjust(byte[] bgra, EditRecipe r, CancellationToken ct = default)
    {
        if (!r.HasColour) return;
        float gain = (float)Math.Pow(2, r.Exposure);
        float warm = (float)(r.Warmth / 100), tint = (float)(r.Tint / 100);
        float gr = gain * (1 + 0.20f * warm), gg = gain * (1 - 0.15f * tint), gb = gain * (1 - 0.20f * warm);
        if (tint < 0) { gr *= 1 + 0.05f * tint; gb *= 1 + 0.05f * tint; }
        var tone = ToneCurve(r.Brightness / 100, r.Contrast / 100);
        float hi = (float)(r.Highlights / 100), sh = (float)(r.Shadows / 100);
        float sat = (float)(r.Saturation / 100), vib = (float)(r.Vibrance / 100);
        bool linearStep = Math.Abs(gain - 1) > 1e-4 || warm != 0 || tint != 0;
        int pixels = bgra.Length / 4;
        int chunk = Math.Max(4096, pixels / (Environment.ProcessorCount * 4));
        var po = new ParallelOptions { CancellationToken = ct };
        Parallel.For(0, (pixels + chunk - 1) / chunk, po, n =>
        {
            int end = Math.Min(pixels, (n + 1) * chunk);
            for (int p = n * chunk; p < end; p++)
            {
                int at = p * 4;
                float b, g, rr;
                if (linearStep)
                {
                    b = Encode(ToLinear[bgra[at]] * gb);
                    g = Encode(ToLinear[bgra[at + 1]] * gg);
                    rr = Encode(ToLinear[bgra[at + 2]] * gr);
                }
                else { b = bgra[at] / 255f; g = bgra[at + 1] / 255f; rr = bgra[at + 2] / 255f; }
                if (tone is not null) { b = Curve(tone, b); g = Curve(tone, g); rr = Curve(tone, rr); }
                if (hi != 0 || sh != 0)
                {
                    float l = 0.2126f * rr + 0.7152f * g + 0.0722f * b;
                    float ms = Math.Clamp(1 - l / 0.55f, 0, 1); ms *= ms;
                    float mh = Math.Clamp((l - 0.45f) / 0.55f, 0, 1); mh *= mh;
                    float d = sh * 0.35f * ms + hi * 0.35f * mh;
                    b += d; g += d; rr += d;
                }
                if (sat != 0 || vib != 0)
                {
                    float l = 0.2126f * rr + 0.7152f * g + 0.0722f * b;
                    float mx = Math.Max(rr, Math.Max(g, b)), mn = Math.Min(rr, Math.Min(g, b));
                    float s = Math.Clamp(mx - mn, 0, 1);
                    float f = 1 + sat + vib * (1 - s) * (1 - s);
                    if (f < 0) f = 0;
                    b = l + (b - l) * f; g = l + (g - l) * f; rr = l + (rr - l) * f;
                }
                bgra[at] = ToByte(b);
                bgra[at + 1] = ToByte(g);
                bgra[at + 2] = ToByte(rr);
            }
        });
    }

    static byte ToByte(float v) => (byte)(v <= 0 ? 0 : v >= 1 ? 255 : (int)(v * 255 + 0.5f));

    static float Curve(float[] lut, float v)
    {
        if (v <= 0) return lut[0];
        if (v >= 1) return lut[^1];
        float f = v * (lut.Length - 1);
        int i = (int)f;
        float t = f - i;
        return lut[i] + (lut[Math.Min(i + 1, lut.Length - 1)] - lut[i]) * t;
    }

    /// <summary>Brightness (a midtone lift or dip, ends fixed) then contrast (an S curve about the middle), as a lookup table; null when both are zero.</summary>
    public static float[]? ToneCurve(double brightness, double contrast)
    {
        if (Math.Abs(brightness) < 1e-4 && Math.Abs(contrast) < 1e-4) return null;
        var lut = new float[1025];
        double gamma = brightness >= 0 ? 1 / (1 + 0.9 * brightness) : 1 - 0.9 * brightness;
        for (int i = 0; i < lut.Length; i++)
        {
            double v = (double)i / (lut.Length - 1);
            v = Math.Pow(v, gamma);
            if (contrast > 0)
            {
                double s = v * v * (3 - 2 * v); // smoothstep: steeper in the middle
                v += (s - v) * contrast; // at most the full smoothstep, so the curve never turns back
            }
            else if (contrast < 0) v = 0.5 + (v - 0.5) * (1 + contrast * 0.75);
            lut[i] = (float)Math.Clamp(v, 0, 1);
        }
        return lut;
    }
}
