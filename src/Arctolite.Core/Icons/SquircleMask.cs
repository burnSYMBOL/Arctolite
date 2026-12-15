namespace Arctolite.Core.Icons;

/// <summary>
/// App Store artwork is a full square; iOS shows it in a squircle. This cuts the same superellipse (|x|^5 + |y|^5 ≤ 1,
/// the shape Arctolite's own squircle icons use) out of a picture, with smooth (4 × 4 sampled) edges.
/// Pixels are straight (not premultiplied) BGRA, row after row.
/// </summary>
public static class SquircleMask
{
    /// <summary>All four corners are opaque: a square picture that needs the iOS shape (one that already has it is left alone).</summary>
    public static bool HasOpaqueCorners(byte[] bgra, int w, int h)
    {
        if (w < 4 || h < 4 || bgra.Length < w * h * 4) return false;
        int A(int x, int y) => bgra[(y * w + x) * 4 + 3];
        return A(0, 0) > 250 && A(w - 1, 0) > 250 && A(0, h - 1) > 250 && A(w - 1, h - 1) > 250;
    }

    /// <summary>How much of pixel (x, y) of a size × size square is inside the squircle, 0 to 1.</summary>
    public static double Coverage(int size, int x, int y, double n = 5)
    {
        const int S = 4;
        double a = size / 2.0;
        int inside = 0;
        for (int sy = 0; sy < S; sy++)
            for (int sx = 0; sx < S; sx++)
            {
                double px = (x + (sx + 0.5) / S - a) / a, py = (y + (sy + 0.5) / S - a) / a;
                if (Math.Pow(Math.Abs(px), n) + Math.Pow(Math.Abs(py), n) <= 1) inside++;
            }
        return inside / (double)(S * S);
    }

    /// <summary>Cuts the squircle out of a square picture in place (alpha multiplied by the coverage).</summary>
    public static void Apply(byte[] bgra, int size)
    {
        if (bgra.Length < size * size * 4) throw new ArgumentException("Too few pixels.", nameof(bgra));
        // Only the corners can be outside: the squircle reaches every edge's middle.
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double c = Coverage(size, x, y);
                if (c >= 1) continue;
                int i = (y * size + x) * 4 + 3;
                bgra[i] = (byte)Math.Round(bgra[i] * c);
            }
    }
}
