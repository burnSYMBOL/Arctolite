namespace Arctolite.Core.Tints;

/// <summary>
/// How a very dark accent (black, the default since 3.11) stays exactly the colour chosen yet still shows up.
/// <para>
/// Why black used to look dark grey: accent buttons were painted with the liquid-glass sheen (a white highlight over
/// their top half) and a white rim on top of the accent, which lifts #000000 to a visible grey. A dark accent now gets
/// neither: its fill is drawn exactly as chosen. On a dark or OLED background a black button would then vanish, so it
/// gets a thin light outline instead of a lighter colour; its soft highlight (selected rows, chips) is a light wash
/// rather than black on black. Text on it is white (<see cref="AccentMotion.WhiteTextFor"/> already says so).
/// </para>
/// </summary>
public static class AccentContrast
{
    /// <summary>Below this luma an accent counts as dark (black, near-black greys, very deep navy).</summary>
    public const double DarkLuma = 0.1;
    /// <summary>The outline's alpha on a dark background: white at 25% (rgba(255,255,255,0.25)).</summary>
    public const byte OutlineAlpha = 0x40;
    /// <summary>The normal soft accent's alpha (a tint of the accent).</summary>
    public const byte SoftAlpha = 0x48;
    /// <summary>The soft highlight of a dark accent on a dark background: white at about 16%.</summary>
    public const byte DarkSoftAlpha = 0x2A;

    static readonly Rgb White = new(255, 255, 255);

    /// <summary>The backgrounds accent ink is judged against: the dark look's surface and the light look's.</summary>
    public static readonly Rgb DarkSurface = new(0x1C, 0x1C, 0x1E), LightSurface = new(0xF2, 0xF2, 0xF7);
    /// <summary>What accent ink becomes when the accent doesn't stand out: near-white on dark, near-black on light.</summary>
    public static readonly Rgb InkOnDark = new(0xF2, 0xF2, 0xF7), InkOnLight = new(0x1C, 0x1C, 0x1E);
    /// <summary>
    /// The least contrast accent ink keeps the accent at. Deliberately below WCAG's 3:1: the bright iOS-style accents
    /// (orange, green, Arctolite blue: about 1.7 – 2.2 on the light look) stay the colour people picked, while colours
    /// that all but vanish (black or deep navy on dark: about 1.2; yellow or white on light) are swapped.
    /// </summary>
    public const double MinInkContrast = 1.6;

    /// <summary>WCAG relative luminance (sRGB, linearised).</summary>
    public static double RelativeLuminance(Rgb c)
    {
        static double L(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }

    /// <summary>WCAG contrast ratio between two colours (1 – 21).</summary>
    public static double ContrastRatio(Rgb a, Rgb b)
    {
        double x = RelativeLuminance(a), y = RelativeLuminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>
    /// The colour for accent-coloured text, glyphs, links and thin lines (accent "ink") on a dark or light background:
    /// the accent itself when it stands out there (at least <see cref="MinInkContrast"/>), otherwise near-white on dark
    /// and near-black on light. Accent fills don't use this: they keep the accent exactly (with an outline if needed).
    /// </summary>
    public static Rgb Ink(Rgb accent, bool darkBackground)
    {
        var bg = darkBackground ? DarkSurface : LightSurface;
        if (ContrastRatio(accent, bg) >= MinInkContrast) return accent;
        return darkBackground ? InkOnDark : InkOnLight;
    }

    /// <summary>The contrast accent-coloured <em>text</em> keeps against its background (WCAG's 3:1 for large/UI text).</summary>
    public const double MinTextContrast = 3.0;
    /// <summary>The backgrounds readable accent text is judged against: the dark looks' surface and white light-look cards.</summary>
    public static readonly Rgb TextDarkSurface = DarkSurface, TextLightSurface = White;
    /// <summary>Below this spread between the largest and smallest channel an accent has no real hue (black, greys, white).</summary>
    public const int GreySpread = 24;

    /// <summary>
    /// A readable accent for text, links, icons and labels on <paramref name="background"/> (3.20.1): the accent itself
    /// when it already reaches <paramref name="minContrast"/> there; otherwise the same hue made lighter (dark
    /// background) or darker (light background) just until it does. Accents without a hue (black, greys, white) become
    /// the theme's text colour (<see cref="InkOnDark"/> / <see cref="InkOnLight"/>) instead of a muddy grey, so a black
    /// accent on the OLED or dark look never writes black on black.
    /// </summary>
    public static Rgb Readable(Rgb accent, Rgb background, double minContrast = MinTextContrast)
    {
        if (ContrastRatio(accent, background) >= minContrast) return accent;
        bool darkBg = RelativeLuminance(background) < 0.18;
        var fallback = darkBg ? InkOnDark : InkOnLight;
        int spread = Math.Max(accent.R, Math.Max(accent.G, accent.B)) - Math.Min(accent.R, Math.Min(accent.G, accent.B));
        if (spread < GreySpread) return fallback;
        // Mixing toward white (or black) scales every channel's distance from it equally, so the hue stays the same.
        for (int step = 1; step <= 20; step++)
        {
            double t = step / 20.0;
            var c = darkBg
                ? new Rgb(Mix(accent.R, 255, t), Mix(accent.G, 255, t), Mix(accent.B, 255, t))
                : new Rgb(Mix(accent.R, 0, t), Mix(accent.G, 0, t), Mix(accent.B, 0, t));
            if (ContrastRatio(c, background) >= minContrast) return c;
        }
        return fallback;
    }

    /// <summary><see cref="Readable(Rgb, Rgb, double)"/> on the dark looks' surface or a light-look card.</summary>
    public static Rgb ReadableText(Rgb accent, bool darkBackground) =>
        Readable(accent, darkBackground ? TextDarkSurface : TextLightSurface);

    static byte Mix(byte from, byte to, double t) => (byte)Math.Round(from + (to - from) * t);

    /// <summary>True for an accent too dark to take the glass sheen and rim without turning grey.</summary>
    public static bool IsDark(Rgb accent) => AccentMotion.Luma(accent) < DarkLuma;

    /// <summary>Accent fills are painted plain (no sheen or rim), so the chosen colour shows exactly.</summary>
    public static bool PlainFill(Rgb accent) => IsDark(accent);

    /// <summary>A dark accent on a dark (or OLED black) background needs an outline to be told apart from it.</summary>
    public static bool NeedsOutline(Rgb accent, bool darkBackground) => darkBackground && IsDark(accent);

    /// <summary>
    /// The soft accent (selection washes, highlighted chips): the accent at <see cref="SoftAlpha"/>, or for a dark accent
    /// on a dark background a light wash (black at 28% on black shows nothing).
    /// </summary>
    public static (Rgb Color, byte Alpha) Soft(Rgb accent, bool darkBackground) =>
        NeedsOutline(accent, darkBackground) ? (White, DarkSoftAlpha) : (accent, SoftAlpha);
}
