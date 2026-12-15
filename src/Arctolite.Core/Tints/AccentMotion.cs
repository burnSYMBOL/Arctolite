using Arctolite.Core.Settings;

namespace Arctolite.Core.Tints;

/// <summary>
/// The animated accent's arithmetic (no WPF, unit-tested): the curated palettes, how each animation moves through its
/// palette over time (one solid colour for the shared accent brush), how a gradient sweeps across a surface, and how a
/// moving colour is kept readable under the text drawn on it.
/// </summary>
public static class AccentMotion
{
    public const double MinSpeed = 0.25, MaxSpeed = 3;
    public const int MinCustom = 2, MaxCustom = 5;

    static Rgb H(uint rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>The curated palettes (Accent and Custom are built from your colours, see <see cref="Palette"/>).</summary>
    public static readonly IReadOnlyDictionary<AccentPalette, IReadOnlyList<Rgb>> Curated = new Dictionary<AccentPalette, IReadOnlyList<Rgb>>
    {
        [AccentPalette.Gemini] = new[] { H(0x4285F4), H(0x9B72CB), H(0xD96570), H(0x7B8CF0) },
        [AccentPalette.Aurora] = new[] { H(0x00C9A7), H(0x3FA9F5), H(0x845EC2), H(0x2EE6A8) },
        [AccentPalette.Sunset] = new[] { H(0xFF5E62), H(0xFF9966), H(0xF9546B), H(0xC33764) },
        [AccentPalette.Ocean] = new[] { H(0x0077B6), H(0x00B4D8), H(0x48CAE4), H(0x023E8A) },
        [AccentPalette.Neon] = new[] { H(0xFF00E5), H(0x00F0FF), H(0x7CFF00), H(0xFF3D00) },
        [AccentPalette.Forest] = new[] { H(0x2D6A4F), H(0x52B788), H(0x95D5B2), H(0x40916C) },
        [AccentPalette.Candy] = new[] { H(0xFF6FB5), H(0xB388FF), H(0x6EC6FF), H(0xFF8A80) },
        [AccentPalette.Fire] = new[] { H(0xD00000), H(0xE85D04), H(0xFFBA08), H(0xDC2F02) },
        [AccentPalette.Ice] = new[] { H(0xA8DADC), H(0x7FB7E6), H(0xE0FBFC), H(0x5E9ED6) },
        [AccentPalette.Pastel] = new[] { H(0xFFADAD), H(0xFFD6A5), H(0xCAFFBF), H(0x9BF6FF), H(0xBDB2FF) },
    };

    /// <summary>Gemini, Sunset and Ocean are ready-made looks: a flowing wave in their own palette.</summary>
    public static (AccentAnimation Style, AccentPalette? Palette) Resolve(AccentAnimation a) => a switch
    {
        AccentAnimation.Gemini => (AccentAnimation.Wave, AccentPalette.Gemini),
        AccentAnimation.Sunset => (AccentAnimation.Wave, AccentPalette.Sunset),
        AccentAnimation.Ocean => (AccentAnimation.Wave, AccentPalette.Ocean),
        _ => (a, null),
    };

    /// <summary>True for the ready-made looks that bring their own palette (the palette choice doesn't apply).</summary>
    public static bool HasOwnPalette(AccentAnimation a) => Resolve(a).Palette is not null || a == AccentAnimation.Rainbow;

    /// <summary>
    /// The colours for a palette choice. Accent: your accent with a lighter and a deeper shade of it. Custom: your
    /// 2–5 picked colours (shades of the accent until at least two are picked).
    /// </summary>
    public static IReadOnlyList<Rgb> Palette(AccentPalette p, Rgb accent, IReadOnlyList<string>? custom = null)
    {
        if (p == AccentPalette.Custom)
        {
            var list = (custom ?? Array.Empty<string>()).Select(x => ColorMath.TryParseHex(x, out var c) ? (Rgb?)c : null).OfType<Rgb>().Take(MaxCustom).ToList();
            if (list.Count >= MinCustom) return list;
            if (list.Count == 1) accent = list[0];
            p = AccentPalette.Accent;
        }
        if (Curated.TryGetValue(p, out var curated)) return curated;
        var h = ColorMath.ToHsv(accent);
        if (h.S < 0.08) return new[] { accent, ColorMath.ToRgb(h with { V = Math.Min(1, h.V + 0.25) }), ColorMath.ToRgb(h with { V = h.V * 0.7 }) };
        return new[]
        {
            accent,
            ColorMath.ToRgb(h with { S = h.S * 0.55, V = Math.Min(1, h.V + 0.2) }),
            ColorMath.ToRgb(h with { H = h.H + 18, S = Math.Min(1, h.S * 1.05) }),
            ColorMath.ToRgb(h with { V = h.V * 0.72 }),
        };
    }

    /// <summary>The palette an animation actually uses (the ready-made looks bring their own).</summary>
    public static IReadOnlyList<Rgb> PaletteFor(AccentAnimation a, AccentPalette p, Rgb accent, IReadOnlyList<string>? custom = null) =>
        Palette(Resolve(a).Palette ?? p, accent, custom);

    /// <summary>A saved custom palette, cleaned: valid colours only ("#AARRGGBB"), at most five.</summary>
    public static List<string> CleanPalette(IEnumerable<string>? colors) =>
        (colors ?? Array.Empty<string>()).Select(x => ColorMath.TryParseHex(x, out var c) ? ColorMath.ToArgbHex(c) : null).OfType<string>().Take(MaxCustom).ToList();

    /// <summary>Seconds one cycle takes at normal speed.</summary>
    public static double Cycle(AccentAnimation a) => Resolve(a).Style switch
    {
        AccentAnimation.Rainbow => 12,
        AccentAnimation.Wave => 9,
        AccentAnimation.Pulse => 1.8,
        AccentAnimation.Breathe => 5,
        AccentAnimation.Aurora => 16,
        AccentAnimation.Shimmer => 3.2,
        AccentAnimation.Heartbeat => 1.4,
        AccentAnimation.Flicker => 4,
        _ => 1,
    };

    // ───────── colour helpers ─────────

    public static double Luma(Rgb c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    public static Rgb Lerp(Rgb a, Rgb b, double t)
    {
        t = double.IsFinite(t) ? Math.Clamp(t, 0, 1) : 0;
        static byte L(byte x, byte y, double t) => (byte)Math.Clamp((int)Math.Round(x + (y - x) * t), 0, 255);
        return new Rgb(L(a.R, b.R, t), L(a.G, b.G, t), L(a.B, b.B, t));
    }

    static readonly Rgb White = new(255, 255, 255);
    static Rgb Lighten(Rgb c, double t) => Lerp(c, White, t);

    static double Frac(double x) => double.IsFinite(x) ? x - Math.Floor(x) : 0;

    /// <summary>
    /// A point on a looping walk through the palette: u = 0 is the first colour, each colour gets an equal share of the
    /// loop, and the last blends smoothly back into the first (cosine easing, so it never jumps).
    /// </summary>
    public static Rgb Sample(IReadOnlyList<Rgb> palette, double u)
    {
        if (palette.Count == 0) return White;
        if (palette.Count == 1) return palette[0];
        double x = Frac(u) * palette.Count;
        int i = (int)Math.Floor(x) % palette.Count;
        double t = x - Math.Floor(x);
        t = 0.5 - 0.5 * Math.Cos(Math.PI * t);
        return Lerp(palette[i], palette[(i + 1) % palette.Count], t);
    }

    // ───────── over time ─────────

    /// <summary>
    /// The one solid colour an animation shows <paramref name="seconds"/> into it (already scaled by speed): what the
    /// shared accent brush is set to. Off is the accent itself.
    /// </summary>
    public static Rgb Solid(AccentAnimation a, IReadOnlyList<Rgb> palette, Rgb accent, double seconds)
    {
        var style = Resolve(a).Style;
        if (style == AccentAnimation.Off || !double.IsFinite(seconds)) return accent;
        if (palette.Count == 0) palette = new[] { accent };
        double cycle = Cycle(style), phase = Frac(seconds / cycle);
        int n = palette.Count;
        switch (style)
        {
            case AccentAnimation.Rainbow:
            {
                var h = ColorMath.ToHsv(accent);
                return ColorMath.ToRgb(new Hsv(h.H + phase * 360, Math.Max(0.7, h.S), Math.Max(0.9, h.V)));
            }
            case AccentAnimation.Wave:
                return Sample(palette, phase);
            case AccentAnimation.Aurora:
                // A slow drift with a gentle back-and-forth sway on top, like curtains of light.
                return Sample(palette, phase + 0.06 * Math.Sin(2 * Math.PI * phase * 3));
            case AccentAnimation.Pulse:
            {
                // A beat per cycle: each beat flashes brighter and moves on to the next colour, then settles.
                long beat = (long)Math.Floor(seconds / cycle);
                var c = palette[(int)(((beat % n) + n) % n)];
                return Lighten(c, 0.5 * Math.Exp(-5 * phase));
            }
            case AccentAnimation.Breathe:
            {
                // Slow brighten and dim (a sine), while drifting very slowly through the palette.
                double env = 0.5 - 0.5 * Math.Cos(2 * Math.PI * phase);
                var c = Sample(palette, seconds / (cycle * n * 2));
                var h = ColorMath.ToHsv(c);
                return ColorMath.ToRgb(h with { V = h.V * (0.62 + 0.38 * env) });
            }
            case AccentAnimation.Shimmer:
            {
                // Mostly the first colour, slowly turning, with a quick bright glint once a cycle.
                var c = Sample(palette, seconds / (cycle * n * 3));
                double glint = Math.Pow(Math.Max(0, Math.Sin(2 * Math.PI * phase)), 12);
                return Lighten(c, 0.55 * glint);
            }
            case AccentAnimation.Heartbeat:
            {
                // Lub-dub: two quick beats, then rest.
                static double Bump(double x, double at) => Math.Exp(-Math.Pow((x - at) / 0.05, 2));
                double env = Bump(phase, 0.1) + 0.7 * Bump(phase, 0.3);
                var c = Sample(palette, seconds / (cycle * n * 4));
                return Lighten(c, 0.45 * Math.Min(1, env));
            }
            case AccentAnimation.Flicker:
            {
                // A candle: irregular (but smooth, never strobing) wavering between the first two colours.
                double t = seconds;
                double v = 0.5 + 0.22 * Math.Sin(2.3 * t) + 0.16 * Math.Sin(5.7 * t + 1.3) + 0.12 * Math.Sin(9.1 * t + 2.1);
                return Lerp(palette[0], palette[1 % n], Math.Clamp(v, 0, 1));
            }
            default:
                return accent;
        }
    }

    /// <summary>
    /// The colour at position <paramref name="x"/> (0 – 1) across a gradient surface: a wave flows across it, Rainbow
    /// spreads part of the colour wheel over it, Shimmer sweeps a bright band across, and the others ripple from one
    /// side to the other. Off is the accent everywhere.
    /// </summary>
    public static Rgb At(AccentAnimation a, IReadOnlyList<Rgb> palette, Rgb accent, double seconds, double x)
    {
        var style = Resolve(a).Style;
        if (style == AccentAnimation.Off || !double.IsFinite(seconds)) return accent;
        if (palette.Count == 0) palette = new[] { accent };
        x = double.IsFinite(x) ? Math.Clamp(x, 0, 1) : 0;
        double cycle = Cycle(style), phase = Frac(seconds / cycle);
        switch (style)
        {
            case AccentAnimation.Rainbow:
            {
                var h = ColorMath.ToHsv(accent);
                return ColorMath.ToRgb(new Hsv(h.H + (phase - x / 3) * 360, Math.Max(0.7, h.S), Math.Max(0.9, h.V)));
            }
            case AccentAnimation.Wave:
                return Sample(palette, phase - x * 0.5);
            case AccentAnimation.Aurora:
                return Sample(palette, phase - x * 0.35 + 0.06 * Math.Sin(2 * Math.PI * (phase * 3 + x)));
            case AccentAnimation.Shimmer:
            {
                var c = Sample(palette, seconds / (cycle * palette.Count * 3) - x * 0.25);
                double band = phase * 1.8 - 0.4; // the glint crosses from just before the left edge to past the right
                double glint = Math.Exp(-Math.Pow((x - band) / 0.12, 2));
                return Lighten(c, 0.6 * glint);
            }
            default:
                // Pulse, Breathe, Heartbeat, Flicker: the same colour, rippling across (the far side a little behind).
                return Solid(style, palette, accent, seconds - x * cycle * 0.2);
        }
    }

    // ───────── readability ─────────

    /// <summary>
    /// The text colour for a moving accent: white unless the palette is light on average (then black), decided once per
    /// palette so the text never flips while the colour moves.
    /// </summary>
    public static bool WhiteTextFor(AccentAnimation a, IReadOnlyList<Rgb> palette, Rgb accent)
    {
        if (Resolve(a).Style == AccentAnimation.Off) return Luma(accent) <= 0.6;
        if (Resolve(a).Style == AccentAnimation.Rainbow) return true;
        return palette.Count == 0 || palette.Average(Luma) <= 0.6;
    }

    /// <summary>
    /// Keeps a moving colour readable under its text: with white text it's darkened (keeping its hue) until its luma is
    /// at most 0.6; with black text it's lightened until its luma is at least 0.5.
    /// </summary>
    public static Rgb Readable(Rgb c, bool whiteText)
    {
        double l = Luma(c);
        if (whiteText)
        {
            if (l <= 0.6) return c;
            double k = 0.6 / l;
            return new Rgb((byte)Math.Floor(c.R * k), (byte)Math.Floor(c.G * k), (byte)Math.Floor(c.B * k));
        }
        if (l >= 0.5) return c;
        // Mix toward white: luma rises linearly with the mix.
        double t = (0.5 - l) / (1 - l);
        var r = Lerp(c, White, t);
        return Luma(r) >= 0.5 ? r : Lerp(c, White, Math.Min(1, t + 0.01));
    }

    public static double ClampSpeed(double s) => double.IsFinite(s) ? Math.Clamp(s, MinSpeed, MaxSpeed) : 1;

    /// <summary>
    /// 3.17: whether an animation's colours change over time at all (so the accent clock has something to tick). Off:
    /// never. Wave, Aurora and Flicker only walk between palette colours, so with one colour (or all the same) they're
    /// still. Rainbow, Pulse, Breathe, Shimmer and Heartbeat change brightness or hue on their own, so they always move.
    /// </summary>
    public static bool MovesOverTime(AccentAnimation a, IReadOnlyList<Rgb>? palette)
    {
        switch (Resolve(a).Style)
        {
            case AccentAnimation.Wave:
            case AccentAnimation.Aurora:
                return palette is { Count: >= 2 } && palette.Distinct().Count() > 1;
            case AccentAnimation.Flicker:
                return palette is { Count: >= 2 } && palette[0] != palette[1];
            case AccentAnimation.Rainbow:
            case AccentAnimation.Pulse:
            case AccentAnimation.Breathe:
            case AccentAnimation.Shimmer:
            case AccentAnimation.Heartbeat:
                return true;
            default:
                return false; // Off (and anything unknown) is the plain accent
        }
    }
}
