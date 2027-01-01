namespace Arctolite.Core.Apps.Photos;

/// <summary>One ready-made look. Everything is 0 at rest; the tints are added to the dark and the light parts.</summary>
public sealed record PhotoFilter(string Key, string Name)
{
    public float Saturation, Contrast, Brightness, Fade, Warmth;
    /// <summary>Black and white, mixed from these parts of red, green and blue.</summary>
    public (float R, float G, float B)? Mono;
    public (float R, float G, float B) Dark, Light;
}

/// <summary>
/// The editor's newer half: filters, levels and curves, sharpness, definition, noise and vignette. Sizes (how wide a
/// sharpened edge is…) are parts of the picture's longer side, so the small preview looks like the saved picture. Pure
/// managed code, on any thread; besides the pixels it needs one copy of them and a little per processor.
/// </summary>
public static class PhotoLook
{
    public static readonly IReadOnlyList<PhotoFilter> Filters =
    [
        new("vivid", "Vivid") { Saturation = 0.28f, Contrast = 0.35f },
        new("warm", "Vivid Warm") { Saturation = 0.24f, Contrast = 0.32f, Warmth = 0.09f },
        new("cool", "Vivid Cool") { Saturation = 0.24f, Contrast = 0.32f, Warmth = -0.09f },
        new("dramatic", "Dramatic") { Saturation = -0.28f, Contrast = 0.75f, Brightness = -0.08f, Dark = (-0.02f, 0f, 0.03f) },
        new("golden", "Golden") { Saturation = 0.08f, Contrast = 0.2f, Warmth = 0.13f, Dark = (0.03f, 0.01f, -0.02f), Light = (0.03f, 0.015f, -0.03f) },
        new("film", "Film") { Saturation = -0.12f, Contrast = 0.22f, Fade = 0.06f, Dark = (-0.01f, 0.015f, 0.03f), Light = (0.03f, 0.015f, -0.02f) },
        new("faded", "Faded") { Saturation = -0.25f, Contrast = -0.12f, Fade = 0.12f, Brightness = 0.06f },
        new("teal", "Teal & Orange") { Saturation = 0.12f, Contrast = 0.3f, Dark = (-0.05f, 0.015f, 0.05f), Light = (0.05f, 0.01f, -0.05f) },
        new("soft", "Soft") { Saturation = -0.06f, Contrast = -0.2f, Brightness = 0.12f, Warmth = 0.03f },
        new("night", "Night") { Saturation = -0.2f, Contrast = 0.3f, Brightness = -0.18f, Warmth = -0.1f, Dark = (-0.02f, 0f, 0.05f) },
        new("mono", "Mono") { Mono = (0.30f, 0.59f, 0.11f), Contrast = 0.12f },
        new("silver", "Silver") { Mono = (0.35f, 0.5f, 0.15f), Contrast = -0.1f, Fade = 0.07f, Brightness = 0.08f },
        new("noir", "Noir") { Mono = (0.45f, 0.45f, 0.10f), Contrast = 0.95f, Brightness = -0.06f },
        new("sepia", "Sepia") { Mono = (0.35f, 0.5f, 0.15f), Contrast = 0.1f, Fade = 0.03f, Dark = (0.05f, 0.015f, -0.03f), Light = (0.05f, 0.01f, -0.09f) },
    ];
    public static PhotoFilter? Find(string? key) => key is null ? null : Filters.FirstOrDefault(f => f.Key == key);

    /// <param name="vignette">False while the crop is still being chosen: the corners aren't known yet.</param>
    public static void Apply(byte[] px, int w, int h, EditRecipe r, bool vignette, CancellationToken ct = default)
    {
        Tones(px, r, ct); Detail(px, w, h, r, ct); if (vignette && Math.Abs(r.Vignette) > 0.01) Corners(px, w, h, (float)(r.Vignette / 100), ct);
    }

    static byte B(float v) => (byte)(v <= 0 ? 0 : v >= 1 ? 255 : (int)(v * 255 + 0.5f));
    static void Rows(int n, CancellationToken ct, Action<int, int> run)
    {
        int parts = Math.Clamp(n / 32, 1, Environment.ProcessorCount * 4); Parallel.For(0, parts, new ParallelOptions { CancellationToken = ct }, i => run((int)((long)n * i / parts), (int)((long)n * (i + 1) / parts)));
    }

    // ───────── levels, curves and filter ─────────

    static void Tones(byte[] px, EditRecipe r, CancellationToken ct)
    {
        var f = r.FilterLess < 100 ? Find(r.Filter) : null; bool curves = r.Curve is not null || r.CurveRed is not null || r.CurveGreen is not null || r.CurveBlue is not null || Math.Abs(r.BlackPoint) > 0.01 || Math.Abs(r.WhitePoint) > 0.01; if (f is null && !curves) return;
        float b0 = (float)(r.BlackPoint / 100), w0 = (float)(r.WhitePoint / 100), in0 = Math.Max(0, b0) * 0.3f, in1 = 1 - Math.Max(0, w0) * 0.3f, out0 = Math.Max(0, -b0) * 0.25f, out1 = 1 - Math.Max(0, -w0) * 0.25f; float Level(float v) => out0 + Math.Clamp((v - in0) / (in1 - in0), 0, 1) * (out1 - out0);
        var master = ToneCurves.Lut(r.Curve); float[] Channel(string? own) { var c = ToneCurves.Lut(own); return Enumerable.Range(0, 256).Select(i => At(c, At(master, Level(i / 255f)))).ToArray(); }
        float[] lr = Channel(r.CurveRed), lg = Channel(r.CurveGreen), lb = Channel(r.CurveBlue); if (f is null) { var (br, bg, bb) = (lr.Select(B).ToArray(), lg.Select(B).ToArray(), lb.Select(B).ToArray()); Rows(px.Length / 4, ct, (a, z) => { for (int i = a * 4; i < z * 4; i += 4) { px[i] = bb[px[i]]; px[i + 1] = bg[px[i + 1]]; px[i + 2] = br[px[i + 2]]; } }); return; }
        var tone = PhotoEdit.ToneCurve(f.Brightness, f.Contrast) ?? [0, 1]; float k = 1 - (float)(r.FilterLess / 100), sat = 1 + f.Saturation, wr = 1 + f.Warmth, wb = 1 - f.Warmth, fade = f.Fade; var (dr, dg, db) = f.Dark; var (hr, hg, hb) = f.Light;
        Rows(px.Length / 4, ct, (a, z) =>
        {
            for (int i = a * 4; i < z * 4; i += 4)
            {
                float b = lb[px[i]], g = lg[px[i + 1]], q = lr[px[i + 2]], x, y, v;
                if (f.Mono is { } m) x = y = v = At(tone, q * m.R + g * m.G + b * m.B);
                else { x = At(tone, q * wr); y = At(tone, g); v = At(tone, b * wb); float l0 = 0.2126f * x + 0.7152f * y + 0.0722f * v; x = l0 + (x - l0) * sat; y = l0 + (y - l0) * sat; v = l0 + (v - l0) * sat; }
                float l = Math.Clamp(0.2126f * x + 0.7152f * y + 0.0722f * v, 0, 1), s = (1 - l) * (1 - l), t = l * l; x = fade + (x + dr * s + hr * t) * (1 - fade); y = fade + (y + dg * s + hg * t) * (1 - fade); v = fade + (v + db * s + hb * t) * (1 - fade);
                px[i] = B(b + (v - b) * k); px[i + 1] = B(g + (y - g) * k); px[i + 2] = B(q + (x - q) * k);
            }
        });
    }
    static float At(float[] lut, float v) { if (v <= 0) return lut[0]; if (v >= 1) return lut[^1]; float f = v * (lut.Length - 1); int i = (int)f; return lut[i] + (lut[i + 1] - lut[i]) * (f - i); }

    // ───────── sharpness, definition, noise ─────────

    static void Detail(byte[] px, int w, int h, EditRecipe r, CancellationToken ct)
    {
        float sharp = (float)(r.Sharpen / 100), def = (float)(r.Definition / 100), noise = (float)(r.Noise / 100); if (sharp < 0.001f && Math.Abs(def) < 0.001f && noise < 0.001f || w < 4 || h < 4) return;
        double side = Math.Max(w, h); float sigma = (float)Math.Clamp(side / 2800, 0.7, 6); int kr = (int)Math.Ceiling(sigma * 2.5); var kernel = Enumerable.Range(-kr, 2 * kr + 1).Select(i => MathF.Exp(-i * i / (2 * sigma * sigma))).ToArray(); float ks = kernel.Sum(); for (int i = 0; i < kernel.Length; i++) kernel[i] /= ks;
        int nr = noise > 0 ? (int)Math.Clamp(Math.Round(side / 1400), 1, 10) : 0, cr = nr * 2, margin = Math.Max(kr, 2 * cr) + 1; float eps = noise * noise * 0.012f + noise * 0.0008f; var (low, lw, lh) = Math.Abs(def) > 0.001f ? Broad(px, w, h) : (null, 0, 0);
        var src = sharp > 0 || noise > 0 ? (byte[])px.Clone() : px; int strip = Math.Max(64, margin), strips = (h + strip - 1) / strip;
        Parallel.For(0, strips, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Environment.ProcessorCount }, n =>
        {
            int y0 = n * strip, y1 = Math.Min(h, y0 + strip), a = Math.Max(0, y0 - margin), z = Math.Min(h, y1 + margin), rows = z - a, len = rows * w; var Y = new float[len]; for (int i = 0, p = a * w * 4; i < len; i++, p += 4) Y[i] = (0.2126f * src[p + 2] + 0.7152f * src[p + 1] + 0.0722f * src[p]) / 255f;
            float[]? clean = null, blue = null, red = null, blur = null;
            if (noise > 0)
            {
                // Smooths what is flat and leaves edges (a "guided filter": the picture steers its own blur); colour specks more than light ones.
                var U = new float[len]; var V = new float[len]; for (int i = 0, p = a * w * 4; i < len; i++, p += 4) { U[i] = src[p] / 255f - Y[i]; V[i] = src[p + 2] / 255f - Y[i]; } var tmp = new float[len]; clean = Guided(Y, Y, w, rows, nr, eps, tmp); blue = Guided(Y, U, w, rows, cr, eps * 2, tmp); red = Guided(Y, V, w, rows, cr, eps * 2, tmp);
            }
            var L = clean ?? Y;
            if (sharp > 0)
            {
                blur = new float[len]; var t = new float[len]; for (int y = 0; y < rows; y++) for (int x = 0; x < w; x++) { float s = 0; int o = y * w; if (x >= kr && x < w - kr) for (int k = -kr; k <= kr; k++) s += L[o + x + k] * kernel[k + kr]; else for (int k = -kr; k <= kr; k++) s += L[o + Math.Clamp(x + k, 0, w - 1)] * kernel[k + kr]; t[o + x] = s; }
                for (int y = y0 - a; y < y1 - a; y++) for (int k = -kr; k <= kr; k++) { int from = Math.Clamp(y + k, 0, rows - 1) * w, to = y * w; float f = kernel[k + kr]; for (int x = 0; x < w; x++) blur[to + x] += t[from + x] * f; }
            }
            for (int y = y0; y < y1; y++)
            {
                int o = (y - a) * w, p = y * w * 4; float ly = lh > 0 ? Math.Clamp((y + 0.5f) * lh / h - 0.5f, 0, lh - 1) : 0; int l0 = (int)ly, l1 = Math.Min(l0 + 1, Math.Max(0, lh - 1)); float fy = ly - l0;
                for (int x = 0; x < w; x++, p += 4)
                {
                    float was = Y[o + x], l = L[o + x], add = 0;
                    if (blur is not null) { float d = l - blur[o + x], m = Math.Abs(d); d = m < 0.006f ? d * m / 0.006f : d; add += Math.Clamp(d * sharp * 2.2f, -0.28f, 0.28f); }
                    if (low is not null) { float lx = Math.Clamp((x + 0.5f) * lw / w - 0.5f, 0, lw - 1); int x0 = (int)lx, x1 = Math.Min(x0 + 1, lw - 1); float fx = lx - x0, wide = (low[l0 * lw + x0] * (1 - fx) + low[l0 * lw + x1] * fx) * (1 - fy) + (low[l1 * lw + x0] * (1 - fx) + low[l1 * lw + x1] * fx) * fy, mid = 1 - (2 * l - 1) * (2 * l - 1); add += Math.Clamp((l - wide) * def * 0.8f * mid, -0.3f, 0.3f); }
                    if (blue is not null) { px[p] = B(l + blue[o + x] + add); px[p + 2] = B(l + red![o + x] + add); px[p + 1] = B((l - 0.2126f * (l + red[o + x]) - 0.0722f * (l + blue[o + x])) / 0.7152f + add); }
                    else { add += l - was; px[p] = B(px[p] / 255f + add); px[p + 1] = B(px[p + 1] / 255f + add); px[p + 2] = B(px[p + 2] / 255f + add); }
                }
            }
        });
    }

    /// <summary>The picture's light, very small and soft: what <c>Definition</c> measures against.</summary>
    static (float[] L, int W, int H) Broad(byte[] px, int w, int h)
    {
        double k = Math.Min(1, 320.0 / Math.Max(w, h)); int lw = Math.Max(2, (int)(w * k)), lh = Math.Max(2, (int)(h * k)); var l = new float[lw * lh];
        Parallel.For(0, lh, y => { int y0 = (int)((long)y * h / lh), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * h / lh)), sy = Math.Max(1, (y1 - y0) / 6); for (int x = 0; x < lw; x++) { int x0 = (int)((long)x * w / lw), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * w / lw)), sx = Math.Max(1, (x1 - x0) / 6), n = 0; float s = 0; for (int j = y0; j < y1; j += sy) for (int i = x0; i < x1; i += sx) { int p = (j * w + i) * 4; s += 0.2126f * px[p + 2] + 0.7152f * px[p + 1] + 0.0722f * px[p]; n++; } l[y * lw + x] = s / n / 255f; } });
        var t = new float[l.Length]; int r = Math.Max(1, Math.Max(lw, lh) / 60); Box(l, t, lw, lh, r); Box(t, l, lw, lh, r); return (l, lw, lh);
    }

    static float[] Guided(float[] guide, float[] v, int w, int h, int r, float eps, float[] tmp)
    {
        int n = guide.Length; var mi = new float[n]; var mv = new float[n]; var iv = new float[n]; var ii = new float[n]; Box(guide, mi, w, h, r); if (ReferenceEquals(guide, v)) mi.CopyTo(mv, 0); else Box(v, mv, w, h, r);
        for (int i = 0; i < n; i++) tmp[i] = guide[i] * v[i]; Box(tmp, iv, w, h, r); if (ReferenceEquals(guide, v)) iv.CopyTo(ii, 0); else { for (int i = 0; i < n; i++) tmp[i] = guide[i] * guide[i]; Box(tmp, ii, w, h, r); }
        for (int i = 0; i < n; i++) { float a = (iv[i] - mi[i] * mv[i]) / (ii[i] - mi[i] * mi[i] + eps); iv[i] = a; ii[i] = mv[i] - a * mi[i]; } Box(iv, mi, w, h, r); Box(ii, mv, w, h, r); for (int i = 0; i < n; i++) mi[i] = mi[i] * guide[i] + mv[i]; return mi;
    }
    /// <summary>The mean of the (2r+1)² around each place; at the borders of what is there.</summary>
    static void Box(float[] src, float[] dst, int w, int h, int r)
    {
        var row = new float[w * h]; for (int y = 0; y < h; y++) { int o = y * w; double s = 0; int n = 0; for (int x = 0; x < Math.Min(r, w); x++) { s += src[o + x]; n++; } for (int x = 0; x < w; x++) { if (x + r < w) { s += src[o + x + r]; n++; } if (x - r - 1 >= 0) { s -= src[o + x - r - 1]; n--; } row[o + x] = (float)(s / n); } }
        var sum = new double[w]; int c = 0; for (int y = 0; y < Math.Min(r, h); y++) { for (int x = 0; x < w; x++) sum[x] += row[y * w + x]; c++; } for (int y = 0; y < h; y++) { if (y + r < h) { for (int x = 0; x < w; x++) sum[x] += row[(y + r) * w + x]; c++; } if (y - r - 1 >= 0) { for (int x = 0; x < w; x++) sum[x] -= row[(y - r - 1) * w + x]; c--; } int o = y * w; for (int x = 0; x < w; x++) dst[o + x] = (float)(sum[x] / c); }
    }

    static void Corners(byte[] px, int w, int h, float amount, CancellationToken ct) => Rows(h, ct, (a, z) =>
    {
        for (int y = a; y < z; y++)
        {
            float v = (y + 0.5f) / h * 2 - 1; for (int x = 0, i = y * w * 4; x < w; x++, i += 4)
            {
                float u = (x + 0.5f) / w * 2 - 1, d = MathF.Sqrt((u * u + v * v) / 2), t = Math.Clamp((d - 0.35f) / 0.65f, 0, 1); t = t * t * (3 - 2 * t) * Math.Abs(amount); if (t < 0.002f) continue;
                if (amount > 0) { float k = 1 - 0.85f * t; px[i] = (byte)(px[i] * k + 0.5f); px[i + 1] = (byte)(px[i + 1] * k + 0.5f); px[i + 2] = (byte)(px[i + 2] * k + 0.5f); } else { float k = 0.8f * t, al = px[i + 3]; px[i] = (byte)(px[i] + (al - px[i]) * k); px[i + 1] = (byte)(px[i + 1] + (al - px[i + 1]) * k); px[i + 2] = (byte)(px[i + 2] + (al - px[i + 2]) * k); }
            }
        }
    });

    // ───────── one click ─────────

    /// <summary>
    /// Light and colour that suit the picture, as ordinary slider values that can be changed afterwards: black and white
    /// where they belong, the middle neither dark nor pale, a cast taken back a little.
    /// </summary>
    public static EditRecipe Auto(byte[] px, EditRecipe keep)
    {
        var hist = new int[256]; long n = 0; double r = 0, g = 0, b = 0, sat = 0; int grey = 0; int step = Math.Max(1, px.Length / 4 / 200_000) * 4;
        for (int i = 0; i + 3 < px.Length; i += step)
        {
            if (px[i + 3] < 128) continue; int R = px[i + 2], G = px[i + 1], B = px[i], mx = Math.Max(R, Math.Max(G, B)), mn = Math.Min(R, Math.Min(G, B)); hist[(int)(0.2126 * R + 0.7152 * G + 0.0722 * B)]++; n++; sat += mx == 0 ? 0 : (mx - mn) / (double)mx; if (mx - mn < 60 && mx is > 60 and < 235) { r += R; g += G; b += B; grey++; }
        }
        if (n == 0) return keep; double P(double part) { long want = (long)(n * part), c = 0; for (int i = 0; i < 256; i++) if ((c += hist[i]) >= want) return i / 255.0; return 1; }
        double lo = P(0.004), mid = P(0.5), hi = P(0.996), dark = P(0.2), light = P(0.8); double bp = Math.Clamp(lo / 0.3 * 80, 0, 60), wp = Math.Clamp((1 - hi) / 0.3 * 80, 0, 70), l0 = bp / 100 * 0.3, l1 = 1 - wp / 100 * 0.3; double m = Math.Clamp((mid - l0) / (l1 - l0), 0.02, 0.98);
        // The brightness slider is a gamma: the one that takes the middle most of the way to 0.46.
        double want = m + (0.46 - m) * 0.55, gamma = Math.Log(want) / Math.Log(m), br = gamma < 1 ? (1 / gamma - 1) / 0.9 : (1 - gamma) / 0.9; double warm = 0, tint = 0; if (grey > n / 20) { var (w1, t1) = Neutral(r / grey, g / grey, b / grey); warm = w1 * 0.35; tint = t1 * 0.35; } sat /= n;
        static double R1(double v, double most) => Math.Round(Math.Clamp(v, -most, most));
        return keep with { Exposure = 0, Brightness = R1(br * 100, 45), Contrast = R1((0.55 - (light - dark)) * 40, 18) is var c0 and > 0 ? c0 : 0, Shadows = dark < 0.16 ? R1((0.16 - dark) * 220, 30) : 0, Highlights = light > 0.86 ? R1((0.86 - light) * 200, 28) : 0, Saturation = 0, Vibrance = R1((0.42 - sat) * 60 + 6, 24) is var v0 and > 0 ? v0 : 0, Warmth = R1(warm, 25), Tint = R1(tint, 20), BlackPoint = R1(bp, 60), WhitePoint = R1(wp, 70) };
    }

    /// <summary>The warmth and tint that make this colour (0–255) grey: the white balance picker.</summary>
    public static (double Warmth, double Tint) Neutral(double r, double g, double b)
    {
        static double L(double v) { v = Math.Clamp(v / 255, 0.002, 1); return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); } double R = L(r), G = L(g), B = L(b), q = B / R, w = Math.Clamp((q - 1) / (0.2 * (q + 1)), -1, 1), x = (R * (1 + 0.2 * w) + B * (1 - 0.2 * w)) / 2, t = G >= x ? (G - x) / (0.15 * G) : (G - x) / (0.05 * x + 0.15 * G); return (Math.Round(w * 100), Math.Round(Math.Clamp(t, -1, 1) * 100));
    }
}

/// <summary>Curves through a few points, never turning back between them.</summary>
public static class ToneCurves
{
    public static readonly (int X, int Y)[] Straight = [(0, 0), (255, 255)];
    public static List<(int X, int Y)> Points(string? curve)
    {
        var l = new SortedDictionary<int, int>(); foreach (var p in (curve ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Take(16)) { var a = p.Split(','); if (a.Length == 2 && int.TryParse(a[0], out var x) && int.TryParse(a[1], out var y)) l[Math.Clamp(x, 0, 255)] = Math.Clamp(y, 0, 255); }
        return l.Count < 2 ? [.. Straight] : l.Select(p => (p.Key, p.Value)).ToList();
    }
    /// <summary>The text to keep; null for the straight line.</summary>
    public static string? Text(IEnumerable<(int X, int Y)> points) { var l = points.ToList(); return l.All(p => p.X == p.Y) && l.Count >= 2 && l[0].X == 0 && l[^1].X == 255 ? null : string.Join(';', l.Select(p => $"{p.X},{p.Y}")); }
    public static string? Clean(string? curve) => curve is null ? null : Text(Points(curve));

    public static float[] Lut(string? curve)
    {
        var lut = new float[256]; if (curve is null) { for (int i = 0; i < 256; i++) lut[i] = i / 255f; return lut; } var p = Points(curve); int n = p.Count; var d = new double[n - 1]; var m = new double[n]; for (int i = 0; i < n - 1; i++) d[i] = (double)(p[i + 1].Y - p[i].Y) / (p[i + 1].X - p[i].X);
        m[0] = d[0]; m[^1] = d[^1]; for (int i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) / 2; for (int i = 0; i < n - 1; i++) { if (d[i] == 0) { m[i] = m[i + 1] = 0; continue; } double a = m[i] / d[i], b = m[i + 1] / d[i], s = a * a + b * b; if (s > 9) { double t = 3 / Math.Sqrt(s); m[i] = t * a * d[i]; m[i + 1] = t * b * d[i]; } }
        int k = 0; for (int x = 0; x < 256; x++) { double y; if (x <= p[0].X) y = p[0].Y; else if (x >= p[^1].X) y = p[^1].Y; else { while (x > p[k + 1].X) k++; double h = p[k + 1].X - p[k].X, t = (x - p[k].X) / h, t2 = t * t, t3 = t2 * t; y = (2 * t3 - 3 * t2 + 1) * p[k].Y + (t3 - 2 * t2 + t) * h * m[k] + (-2 * t3 + 3 * t2) * p[k + 1].Y + (t3 - t2) * h * m[k + 1]; } lut[x] = (float)Math.Clamp(y / 255, 0, 1); }
        return lut;
    }
}
