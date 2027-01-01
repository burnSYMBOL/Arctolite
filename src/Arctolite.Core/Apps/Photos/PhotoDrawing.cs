using System.Globalization;

namespace Arctolite.Core.Apps.Photos;

public enum InkKind { Pen, Marker, Line, Arrow, Box, Oval, Text }

/// <summary>
/// One thing drawn on a photo. Places are parts (0–1) of the upright original's width and height, so a drawing stays on
/// what it points at when the photo is cropped or turned afterwards. Pen and Marker: the line's points. Line and Arrow: both
/// ends. Box and Oval: the four corners. Text: its top left, and from there one letter's height along the line and down.
/// </summary>
/// <param name="Colour">0xRRGGBB.</param>
/// <param name="Size">How thick, in parts of the original's longer side.</param>
public sealed record Ink(InkKind Kind, int Colour, double Size, IReadOnlyList<(double X, double Y)> Points, string Text = "")
{
    public Ink Moved(double dx, double dy) => this with { Points = Points.Select(p => (p.X + dx, p.Y + dy)).ToList() };
}

/// <summary>What is drawn on a photo, as the edit recipe keeps it: "kind|RRGGBB|size|x y x y…|text;…".</summary>
public static class PhotoDrawing
{
    public const int Most = 300, MostPoints = 2000;
    static string N(double v) => Math.Round(v, 5).ToString("0.#####", CultureInfo.InvariantCulture);

    public static string? Text(IEnumerable<Ink> all)
    {
        var s = string.Join(';', all.Select(i => $"{i.Kind.ToString().ToLowerInvariant()}|{i.Colour & 0xFFFFFF:X6}|{N(i.Size)}|{string.Join(' ', i.Points.Select(p => N(p.X) + " " + N(p.Y)))}|{Uri.EscapeDataString(i.Text)}")); return s.Length == 0 ? null : s;
    }
    /// <summary>Reads it back; what can't be right (a damaged file) is left out.</summary>
    public static List<Ink> List(string? text)
    {
        var l = new List<Ink>(); foreach (var one in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Take(Most))
        {
            var p = one.Split('|'); if (p.Length != 5 || p[0].Length == 0 || !char.IsAsciiLetter(p[0][0]) || !Enum.TryParse<InkKind>(p[0], true, out var kind) || !int.TryParse(p[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var colour) || !double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var size) || !double.IsFinite(size)) continue;
            var n = p[3].Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(MostPoints * 2).Select(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? Math.Clamp(d, -4, 5) : double.NaN).ToList(); if (n.Count < 2 || n.Count % 2 != 0 || n.Any(double.IsNaN)) continue;
            var at = Enumerable.Range(0, n.Count / 2).Select(i => (n[i * 2], n[i * 2 + 1])).ToList(); int need = kind switch { InkKind.Pen or InkKind.Marker => 0, InkKind.Line or InkKind.Arrow => 2, InkKind.Text => 3, _ => 4 }; if (need > 0 && at.Count != need) continue;
            string words; try { words = Uri.UnescapeDataString(p[4]); } catch (UriFormatException) { continue; } if (kind == InkKind.Text && words.Trim().Length == 0) continue; l.Add(new(kind, colour & 0xFFFFFF, Math.Clamp(size, 0.0003, 0.3), at, words.Length > 2000 ? words[..2000] : words));
        }
        return l;
    }
    public static string? Clean(string? text) => text is null ? null : Text(List(text));

    /// <summary>
    /// From places on the original (0–1) to pixels of the finished picture w × h: x = A·u + C·v + E, y = B·u + D·v + F.
    /// (Perspective isn't part of it: a drawing lies on the picture as it was made upright.)
    /// </summary>
    public static (double A, double B, double C, double D, double E, double F) ToPicture(EditRecipe r, double w, double h)
    {
        var flat = r with { PerspectiveX = 0, PerspectiveY = 0 }; var (ow, oh) = flat.OutputSize((int)Math.Round(w), (int)Math.Round(h)); var o = PhotoRepair.Source(flat, w, h, 0, 0); var x = PhotoRepair.Source(flat, w, h, 1, 0); var y = PhotoRepair.Source(flat, w, h, 0, 1);
        double a = x.X - o.X, b = x.Y - o.Y, c = y.X - o.X, d = y.Y - o.Y, det = a * d - b * c; if (Math.Abs(det) < 1e-12) return (ow, 0, 0, oh, 0, 0);
        double ia = d / det, ib = -b / det, ic = -c / det, id = a / det; return (ia * ow, ib * oh, ic * ow, id * oh, -(o.X * ia + o.Y * ic) * ow, -(o.X * ib + o.Y * id) * oh);
    }

    /// <summary>How far a place is from a drawn thing, in parts of the original's longer side (0: on it). For picking one with the mouse.</summary>
    public static double Distance(Ink i, double x, double y, double w, double h)
    {
        double side = Math.Max(w, h), sx = w / side, sy = h / side; var p = i.Points.Select(a => (X: a.X * sx, Y: a.Y * sy)).ToList(); x *= sx; y *= sy;
        double Seg((double X, double Y) a, (double X, double Y) b) { double dx = b.X - a.X, dy = b.Y - a.Y, l = dx * dx + dy * dy, t = l < 1e-12 ? 0 : Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / l, 0, 1); return Math.Sqrt(Math.Pow(x - a.X - t * dx, 2) + Math.Pow(y - a.Y - t * dy, 2)); }
        if (i.Kind == InkKind.Text)
        {
            var lines = i.Text.Split('\n'); double wide = Math.Max(1, lines.Max(l => l.Length) * 0.56), tall = lines.Length * 1.25; var (o, a, d) = (p[0], p[1], p[2]); double ax = a.X - o.X, ay = a.Y - o.Y, dx = d.X - o.X, dy = d.Y - o.Y, det = ax * dy - ay * dx; if (Math.Abs(det) < 1e-12) return 9;
            double u = ((x - o.X) * dy - (y - o.Y) * dx) / det, v = ((y - o.Y) * ax - (x - o.X) * ay) / det, ou = Math.Max(0, Math.Max(-u, u - wide)), ov = Math.Max(0, Math.Max(-v, v - tall)); return Math.Sqrt(ou * ou + ov * ov) * Math.Sqrt(dx * dx + dy * dy);
        }
        double best = double.MaxValue; if (p.Count == 1) best = Seg(p[0], p[0]); for (int k = 1; k < p.Count; k++) best = Math.Min(best, Seg(p[k - 1], p[k])); if (i.Kind is InkKind.Box) best = Math.Min(best, Seg(p[3], p[0]));
        if (i.Kind is InkKind.Oval) { double cx = p.Average(a => a.X), cy = p.Average(a => a.Y); best = double.MaxValue; (double X, double Y) On(double t) { double co = Math.Cos(t), si = Math.Sin(t); return (cx + (p[1].X - p[0].X) / 2 * co + (p[3].X - p[0].X) / 2 * si, cy + (p[1].Y - p[0].Y) / 2 * co + (p[3].Y - p[0].Y) / 2 * si); } for (int k = 0; k < 48; k++) best = Math.Min(best, Seg(On(k * Math.PI / 24), On((k + 1) * Math.PI / 24))); }
        return Math.Max(0, best - i.Size / 2);
    }
}
