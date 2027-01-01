using System.Globalization;

namespace Arctolite.Core.Apps.Photos;

/// <summary>
/// What is mended on the original itself, before turning and cropping: spots (covered with a good part nearby, its light and
/// colour matched all round so no edge shows), red eyes, and lines that run together (perspective).
/// </summary>
public static class PhotoRepair
{
    // ───────── how they are kept: numbers in text ─────────

    public static List<double[]> List(string? text, int size) => (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Take(400).Select(p => p.Split(',').Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : double.NaN).ToArray()).Where(a => a.Length == size && a.All(double.IsFinite) && a[0] is >= 0 and <= 1 && a[1] is >= 0 and <= 1 && a[2] is > 0 and <= 0.25).ToList();
    public static string? Text(IEnumerable<double[]> list) { var s = string.Join(';', list.Select(a => string.Join(',', a.Select(v => v.ToString("0.#####", CultureInfo.InvariantCulture))))); return s.Length == 0 ? null : s; }
    public static string? Clean(string? text, int size) => text is null ? null : Text(List(text, size));

    /// <summary>A copy of the picture with everything mended.</summary>
    public static byte[] Apply(byte[] bgra, int w, int h, EditRecipe r, CancellationToken ct = default)
    {
        byte[] px = bgra; if (r.Spots is not null || r.RedEyes is not null) { px = (byte[])bgra.Clone(); double side = Math.Max(w, h); foreach (var s in List(r.Spots, 5)) { ct.ThrowIfCancellationRequested(); Heal(px, w, h, s[0] * w, s[1] * h, s[2] * side, s[3] * side, s[4] * side); } foreach (var e in List(r.RedEyes, 3)) RedEye(px, w, h, e[0] * w, e[1] * h, e[2] * side); }
        return r.HasPerspective ? Warp(px, w, h, r, ct) : px;
    }

    // ───────── spots ─────────

    const int Around = 48;
    /// <summary>The colour at a place, over a few pixels so that grain doesn't steer the match.</summary>
    static (float B, float G, float R) Mean(byte[] px, int w, int h, double x, double y, int r)
    {
        int x0 = Math.Clamp((int)x - r, 0, w - 1), x1 = Math.Clamp((int)x + r, 0, w - 1), y0 = Math.Clamp((int)y - r, 0, h - 1), y1 = Math.Clamp((int)y + r, 0, h - 1), n = 0; float a = 0, b = 0, c = 0; for (int j = y0; j <= y1; j++) for (int i = x0; i <= x1; i++) { int p = (j * w + i) * 4; a += px[p]; b += px[p + 1]; c += px[p + 2]; n++; } return (a / n, b / n, c / n);
    }

    /// <summary>Where to take the good part from (a way from the spot, in pixels): around the edge it looks like the spot's surroundings, and it is calm inside.</summary>
    public static (double Dx, double Dy) FindSource(byte[] px, int w, int h, double x, double y, double r)
    {
        int soft = Math.Max(0, (int)(r / 12)); (double, double) best = (r * 2.3, 0); double least = double.MaxValue; var ring = Enumerable.Range(0, 24).Select(i => (X: Math.Cos(i * Math.PI / 12), Y: Math.Sin(i * Math.PI / 12))).ToArray(); var edge = ring.Select(c => Mean(px, w, h, x + c.X * r * 1.15, y + c.Y * r * 1.15, soft)).ToArray();
        foreach (var far in new[] { 2.2, 2.8, 3.6, 4.8 }) for (int k = 0; k < 24; k++)
        {
            double dx = Math.Cos(k * Math.PI / 12) * r * far, dy = Math.Sin(k * Math.PI / 12) * r * far; if (x + dx - r * 1.2 < 0 || y + dy - r * 1.2 < 0 || x + dx + r * 1.2 >= w || y + dy + r * 1.2 >= h) continue; double sb = 0, sg = 0, sr = 0; var d = new (double B, double G, double R)[24];
            for (int i = 0; i < 24; i++) { var c = Mean(px, w, h, x + dx + ring[i].X * r * 1.15, y + dy + ring[i].Y * r * 1.15, soft); d[i] = (edge[i].B - c.B, edge[i].G - c.G, edge[i].R - c.R); sb += d[i].B; sg += d[i].G; sr += d[i].R; } sb /= 24; sg /= 24; sr /= 24;
            double cost = 0; for (int i = 0; i < 24; i++) cost += Sq(d[i].B - sb) + Sq(d[i].G - sg) + Sq(d[i].R - sr); cost += (Sq(sb) + Sq(sg) + Sq(sr)) * 4; // the same shape round the edge first, then the same colour
            var mid = Mean(px, w, h, x + dx, y + dy, soft); var rim = Mean(px, w, h, x + dx + r * 0.6, y + dy, soft); var rim2 = Mean(px, w, h, x + dx - r * 0.6, y + dy, soft); cost += 6 * (Sq(mid.G - (rim.G + rim2.G) / 2) + Sq(mid.R - (rim.R + rim2.R) / 2)); cost *= 1 + far * 0.04; if (cost < least) { least = cost; best = (dx, dy); }
        }
        return best;
    }
    static double Sq(double v) => v * v;

    static void Heal(byte[] px, int w, int h, double cx, double cy, double r, double dx, double dy)
    {
        if (r < 0.6) return; int x0 = Math.Max(0, (int)Math.Floor(cx - r)), x1 = Math.Min(w - 1, (int)Math.Ceiling(cx + r)), y0 = Math.Max(0, (int)Math.Floor(cy - r)), y1 = Math.Min(h - 1, (int)Math.Ceiling(cy + r)), bw = x1 - x0 + 1, bh = y1 - y0 + 1; if (bw <= 0 || bh <= 0) return; int ix = (int)Math.Round(dx), iy = (int)Math.Round(dy), soft = Math.Max(0, (int)(r / 14));
        var patch = new byte[bw * bh * 4]; for (int y = 0; y < bh; y++) for (int x = 0; x < bw; x++) Buffer.BlockCopy(px, (Math.Clamp(y + y0 + iy, 0, h - 1) * w + Math.Clamp(x + x0 + ix, 0, w - 1)) * 4, patch, (y * bw + x) * 4, 4);
        var at = new (float X, float Y, float B, float G, float R)[Around]; for (int i = 0; i < Around; i++) { double a = i * 2 * Math.PI / Around, ex = cx + Math.Cos(a) * r * 1.04, ey = cy + Math.Sin(a) * r * 1.04; var t = Mean(px, w, h, ex, ey, soft); var s = Mean(px, w, h, ex + ix, ey + iy, soft); at[i] = ((float)ex, (float)ey, t.B - s.B, t.G - s.G, t.R - s.R); }
        var dst = px; float rr = (float)r; Parallel.For(0, bh, y =>
        {
            for (int x = 0; x < bw; x++)
            {
                float X = x + x0 + 0.5f, Y = y + y0 + 0.5f, d = MathF.Sqrt((X - (float)cx) * (X - (float)cx) + (Y - (float)cy) * (Y - (float)cy)); if (d >= rr) continue; float k = Math.Clamp((rr - d) / Math.Max(1, rr * 0.18f), 0, 1), W = 0, b = 0, g = 0, q = 0;
                foreach (ref readonly var e in at.AsSpan()) { float ux = X - e.X, uy = Y - e.Y, u = 1 / (ux * ux + uy * uy + 0.5f); u *= MathF.Sqrt(u); W += u; b += u * e.B; g += u * e.G; q += u * e.R; } int o = ((y + y0) * w + x + x0) * 4, p = (y * bw + x) * 4;
                dst[o] = Mix(dst[o], patch[p] + b / W, k); dst[o + 1] = Mix(dst[o + 1], patch[p + 1] + g / W, k); dst[o + 2] = Mix(dst[o + 2], patch[p + 2] + q / W, k);
            }
        });
    }
    static byte Mix(byte a, float b, float k) => (byte)Math.Clamp(a + (Math.Clamp(b, 0, 255) - a) * k + 0.5f, 0, 255);

    static void RedEye(byte[] px, int w, int h, double cx, double cy, double r)
    {
        int x0 = Math.Max(0, (int)(cx - r)), x1 = Math.Min(w - 1, (int)(cx + r)), y0 = Math.Max(0, (int)(cy - r)), y1 = Math.Min(h - 1, (int)(cy + r));
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
        {
            double d = Math.Sqrt(Sq(x - cx) + Sq(y - cy)); if (d >= r) continue; int p = (y * w + x) * 4; float b = px[p], g = px[p + 1], q = px[p + 2], other = Math.Max(g, b), red = Math.Clamp((q - other * 1.25f) / 45f, 0, 1) * (float)Math.Clamp((r - d) / Math.Max(1, r * 0.15), 0, 1); if (red <= 0) continue; float dark = (g + b) / 2 * 0.8f; px[p + 2] = Mix(px[p + 2], dark, red); px[p + 1] = Mix(px[p + 1], dark, red); px[p] = Mix(px[p], dark, red);
        }
    }

    // ───────── perspective ─────────

    const double Most = 0.25;
    static (double X, double Y, double S) K(EditRecipe r) { double x = r.PerspectiveX / 100 * Most, y = r.PerspectiveY / 100 * Most; return (x, y, 1 - Math.Abs(x) - Math.Abs(y)); }
    /// <summary>Where a place of the mended picture (0–1) is in the original.</summary>
    public static (double X, double Y) ToOriginal(EditRecipe r, double x, double y) { var (kx, ky, s) = K(r); double u = x * 2 - 1, v = y * 2 - 1, k = s / (1 + kx * u + ky * v); return ((u * k + 1) / 2, (v * k + 1) / 2); }
    public static (double X, double Y) FromOriginal(EditRecipe r, double x, double y) { var (kx, ky, s) = K(r); double a = x * 2 - 1, b = y * 2 - 1, k = 1 / (s - kx * a - ky * b); return ((a * k + 1) / 2, (b * k + 1) / 2); }

    static byte[] Warp(byte[] src, int w, int h, EditRecipe r, CancellationToken ct)
    {
        var dst = new byte[src.Length]; Parallel.For(0, h, new ParallelOptions { CancellationToken = ct }, y => { for (int x = 0; x < w; x++) { var (u, v) = ToOriginal(r, (x + 0.5) / w, (y + 0.5) / h); PhotoEdit.Sample(src, w, h, u * w - 0.5, v * h - 0.5, dst, (y * w + x) * 4); } }); return dst;
    }

    /// <summary>Where a place of the finished picture (0–1) is on the original (0–1), for clicks on what is seen; w × h: the original's size.</summary>
    public static (double X, double Y) Source(EditRecipe r, double w, double h, double u, double v)
    {
        double tw = r.Turns % 2 == 1 ? h : w, th = r.Turns % 2 == 1 ? w : h, px = (r.Crop.X + u * r.Crop.W) * tw, py = (r.Crop.Y + v * r.Crop.H) * th, a = -r.Straighten * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a), dx = px - tw / 2, dy = py - th / 2; px = dx * cos - dy * sin + tw / 2; py = dx * sin + dy * cos + th / 2;
        var (x, y) = r.Turns switch { 1 => (py, h - px), 2 => (w - px, h - py), 3 => (w - py, px), _ => (px, py) }; if (r.FlipH) x = w - x; return ToOriginal(r, x / w, y / h);
    }

    /// <summary>As seen on screen (after turns and flip) ↔ along the original's own sides.</summary>
    public static (double H, double V) OnScreen(EditRecipe r) { double x = r.FlipH ? -r.PerspectiveX : r.PerspectiveX, y = r.PerspectiveY; for (int i = 0; i < r.Turns; i++) (x, y) = (-y, x); return (x, y); }
    public static EditRecipe WithScreen(EditRecipe r, double h, double v) { for (int i = 0; i < r.Turns; i++) (h, v) = (v, -h); return r with { PerspectiveX = (r.FlipH ? -h : h) + 0.0, PerspectiveY = v + 0.0 }; }
}
