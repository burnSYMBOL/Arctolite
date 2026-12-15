using System.Globalization;

namespace Arctolite.Core.Tints;

/// <summary>An sRGB colour, 0–255 per channel.</summary>
public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>Hue 0–360 (degrees), saturation and value 0–1.</summary>
public readonly record struct Hsv(double H, double S, double V);

/// <summary>
/// The colour picker's arithmetic (no WPF, unit-tested): HSV ↔ RGB, "#RRGGBB" parsing and formatting, the recent
/// colours list, and the flowing multi-colour gradients the accent swatches show.
/// </summary>
public static class ColorMath
{
    // ───────── HSV ↔ RGB ─────────

    public static Rgb ToRgb(Hsv c)
    {
        double h = Wrap(c.H), s = Clamp01(c.S), v = Clamp01(c.V);
        double chroma = v * s;
        double hp = h / 60.0;
        double x = chroma * (1 - Math.Abs(hp % 2 - 1));
        (double r, double g, double b) = (int)Math.Floor(hp) switch
        {
            0 => (chroma, x, 0.0),
            1 => (x, chroma, 0.0),
            2 => (0.0, chroma, x),
            3 => (0.0, x, chroma),
            4 => (x, 0.0, chroma),
            _ => (chroma, 0.0, x),
        };
        double m = v - chroma;
        return new Rgb(Byte(r + m), Byte(g + m), Byte(b + m));
    }

    /// <summary>RGB to HSV. A grey has hue 0 and saturation 0; black has saturation 0.</summary>
    public static Hsv ToHsv(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        return new Hsv(Wrap(h), max <= 0 ? 0 : d / max, max);
    }

    /// <summary>
    /// The hue to keep showing when a colour has none of its own (a grey or black): the picker's hue slider shouldn't
    /// jump to red when someone drags saturation or value down to zero.
    /// </summary>
    public static Hsv ToHsv(Rgb c, double keepHue)
    {
        var h = ToHsv(c);
        return h.S <= 0 || h.V <= 0 ? h with { H = Wrap(keepHue) } : h;
    }

    // ───────── hex ─────────

    /// <summary>
    /// Reads "#RRGGBB", "RRGGBB", "#RGB" or "#AARRGGBB" (the alpha is ignored), with spaces around allowed.
    /// </summary>
    public static bool TryParseHex(string? text, out Rgb color)
    {
        color = default;
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t)) return false;
        if (t[0] == '#') t = t[1..];
        if (t.Length == 3) t = string.Concat(t.Select(ch => new string(ch, 2)));
        else if (t.Length == 8) t = t[2..];
        if (t.Length != 6) return false;
        if (!int.TryParse(t, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int v)) return false;
        color = new Rgb((byte)(v >> 16 & 0xFF), (byte)(v >> 8 & 0xFF), (byte)(v & 0xFF));
        return true;
    }

    /// <summary>"#RRGGBB" (upper case): what people type and see.</summary>
    public static string ToHex(Rgb c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>"#FFRRGGBB": how accent colours are saved in the settings.</summary>
    public static string ToArgbHex(Rgb c) => $"#FF{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>True when two saved colours are the same colour ("#FF007AFF" and "#007aff" are).</summary>
    public static bool SameColor(string? a, string? b) => TryParseHex(a, out var x) && TryParseHex(b, out var y) && x == y;

    // ───────── recent colours ─────────

    public const int MaxRecent = 10;

    /// <summary>Puts <paramref name="hex"/> first (as "#RRGGBB"), drops the same colour further down and anything unreadable, keeps <see cref="MaxRecent"/>.</summary>
    public static List<string> AddRecent(IEnumerable<string>? recent, string hex, int max = MaxRecent)
    {
        var list = new List<string>();
        if (TryParseHex(hex, out var first)) list.Add(ToHex(first));
        foreach (var r in recent ?? Enumerable.Empty<string>())
        {
            if (!TryParseHex(r, out var c)) continue;
            var h = ToHex(c);
            if (!list.Contains(h, StringComparer.OrdinalIgnoreCase)) list.Add(h);
        }
        return list.Take(Math.Max(0, max)).ToList();
    }

    // ───────── flowing gradients ─────────

    /// <summary>A Gemini-like flow: blue, violet, pink, then a warm coral, and back to blue (so it loops seamlessly).</summary>
    public static readonly IReadOnlyList<Rgb> Aurora = new[]
    {
        new Rgb(0x42, 0x85, 0xF4), new Rgb(0x9B, 0x72, 0xCB), new Rgb(0xD9, 0x65, 0x70), new Rgb(0xF2, 0x99, 0x4A), new Rgb(0x42, 0x85, 0xF4),
    };

    /// <summary>
    /// A swatch's own flowing gradient: its colour drifting a little either way round the hue wheel (and a touch
    /// lighter), then back to itself, so each swatch still reads as its colour while it shimmers. Greys stay grey.
    /// </summary>
    public static IReadOnlyList<Rgb> Flow(Rgb c, double spread = 38)
    {
        var h = ToHsv(c);
        if (h.S < 0.08) return new[] { c, ToRgb(h with { V = Math.Min(1, h.V + 0.18) }), c };
        return new[]
        {
            c,
            ToRgb(h with { H = h.H + spread, S = Math.Max(0.35, h.S * 0.9) }),
            ToRgb(h with { H = h.H + spread * 0.3, V = Math.Min(1, h.V + 0.15), S = h.S * 0.8 }),
            ToRgb(h with { H = h.H - spread, S = Math.Min(1, h.S * 1.05) }),
            c,
        };
    }

    // ───────── helpers ─────────

    static double Wrap(double h)
    {
        if (!double.IsFinite(h)) return 0;
        h %= 360;
        return h < 0 ? h + 360 : h;
    }

    static double Clamp01(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0;
    static byte Byte(double v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);
}
