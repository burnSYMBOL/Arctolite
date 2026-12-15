namespace Arctolite.Core.Settings;

/// <summary>
/// The analog clock widget's face (3.9). Saved as a number: only append. <see cref="Classic"/> (0) is the white face
/// every clock had before, so old settings files keep it.
/// </summary>
public enum ClockFace
{
    Classic,
    MinimalDark,
    OledBlack,
    ClassicBlack,
    ChronographDark,
    NeonAccent,
    RomanDark,
    RailwayDark,
    Glass,
    LightNumerals,
    Paper,
}

/// <summary>The clock's second hand: the face's own choice, off, the face's own colour, or the accent colour.</summary>
public enum SecondHand { Auto, Off, FaceColor, Accent }

/// <summary>Numbers on the dial.</summary>
public enum DialNumerals { None, Quarters, Arabic, Roman }

/// <summary>How the hour and minute hands are drawn.</summary>
public enum HandShape { Classic, Thin, Baton, Railway }

/// <summary>
/// One clock face, as data (no WPF): colours are "#AARRGGBB". The widget draws it; tests check the dark faces really
/// are dark, the ink reads on the dial and every face has a name.
/// </summary>
public sealed record ClockFaceSpec(
    ClockFace Id,
    string Name,
    bool Dark,
    string Dial,
    string? DialEdge,      // a second dial colour (gradient to the edge), null = flat
    string Ink,            // hands, major ticks and numerals
    string MinorInk,       // minute ticks
    string Rim,            // a ring round the dial ("#00000000" = none)
    string Seconds,        // the second hand's own colour (used when it isn't the accent)
    DialNumerals Numerals,
    HandShape Hands,
    bool MinuteTicks,
    bool Luminous,         // a soft glow on the hands (OLED / neon)
    bool AccentInk,        // ticks and rim in the accent colour (neon)
    bool SubDials,         // chronograph: two small sub-dials
    bool AccentSecondsByDefault,
    bool Translucent);     // glass: the dial lets the card show through

/// <summary>The catalogue of clock faces and the small rules around them (pure, unit-tested).</summary>
public static class ClockFaces
{
    public static readonly IReadOnlyList<ClockFaceSpec> All = new ClockFaceSpec[]
    {
        new(ClockFace.Classic, "Classic", false, "#F2FFFFFF", null, "#FF1C1C1E", "#FF8E8E93", "#00000000", "#FFFF9500",
            DialNumerals.None, HandShape.Classic, false, false, false, false, true, false),
        new(ClockFace.LightNumerals, "Light numerals", false, "#FFFFFFFF", "#FFECECF0", "#FF1C1C1E", "#FFAEAEB2", "#FFD1D1D6", "#FFFF3B30",
            DialNumerals.Arabic, HandShape.Classic, true, false, false, false, false, false),
        new(ClockFace.Paper, "Paper", false, "#FFF4EFE6", null, "#FF3A3530", "#FFB5AC9F", "#00000000", "#FFC0392B",
            DialNumerals.Quarters, HandShape.Thin, false, false, false, false, false, false),
        new(ClockFace.Glass, "Glass", false, "#33FFFFFF", "#10FFFFFF", "#FFFFFFFF", "#99FFFFFF", "#66FFFFFF", "#FFFFFFFF",
            DialNumerals.Quarters, HandShape.Thin, false, true, false, false, true, true),
        new(ClockFace.MinimalDark, "Minimal dark", true, "#FF1C1C1E", null, "#FFF2F2F7", "#FF48484A", "#00000000", "#FFFF9F0A",
            DialNumerals.None, HandShape.Thin, false, false, false, false, false, false),
        new(ClockFace.OledBlack, "OLED black", true, "#FF000000", null, "#FFEFFFF9", "#FF2C2C2E", "#00000000", "#FF64FFDA",
            DialNumerals.None, HandShape.Thin, true, true, false, false, false, false),
        new(ClockFace.ClassicBlack, "Classic black", true, "#FF101012", "#FF050506", "#FFFFFFFF", "#FF636366", "#FF2C2C2E", "#FFFF453A",
            DialNumerals.Arabic, HandShape.Classic, true, false, false, false, false, false),
        new(ClockFace.ChronographDark, "Chronograph", true, "#FF15181D", "#FF0A0C0F", "#FFE5E5EA", "#FF5A5F66", "#FF3A3F46", "#FFFF9F0A",
            DialNumerals.Quarters, HandShape.Baton, true, false, false, true, false, false),
        new(ClockFace.NeonAccent, "Neon", true, "#FF05060A", null, "#FFFFFFFF", "#FF3A3A44", "#FF15CEEB", "#FF15CEEB",
            DialNumerals.None, HandShape.Thin, true, true, true, false, true, false),
        new(ClockFace.RomanDark, "Roman dark", true, "#FF1B1712", "#FF0E0B08", "#FFE9D8B4", "#FF5C513F", "#FF8A7650", "#FFE9D8B4",
            DialNumerals.Roman, HandShape.Classic, true, false, false, false, false, false),
        new(ClockFace.RailwayDark, "Railway", true, "#FF0B0B0C", null, "#FFFFFFFF", "#FFBDBDC2", "#00000000", "#FFFF2D20",
            DialNumerals.None, HandShape.Railway, true, false, false, false, false, false),
    };

    /// <summary>The face's spec (unknown numbers fall back to <see cref="ClockFace.Classic"/>).</summary>
    public static ClockFaceSpec Get(ClockFace f) => All.FirstOrDefault(s => s.Id == f) ?? All[0];

    /// <summary>The faces in picker order: light ones first, then the dark and OLED ones.</summary>
    public static IEnumerable<ClockFaceSpec> Light => All.Where(s => !s.Dark);
    public static IEnumerable<ClockFaceSpec> DarkFaces => All.Where(s => s.Dark);

    /// <summary>Whether a second hand is drawn, and in the accent colour, for this face and choice.</summary>
    public static (bool show, bool accent) Seconds(ClockFaceSpec face, SecondHand choice) => choice switch
    {
        SecondHand.Off => (false, false),
        SecondHand.FaceColor => (true, false),
        SecondHand.Accent => (true, true),
        _ => (true, face.AccentSecondsByDefault),
    };

    /// <summary>The label for an hour position (1–12) in the given numeral style; empty where none is drawn.</summary>
    public static string Numeral(int hour, DialNumerals style)
    {
        hour = ((hour - 1) % 12 + 12) % 12 + 1;
        return style switch
        {
            DialNumerals.Arabic => hour.ToString(System.Globalization.CultureInfo.InvariantCulture),
            DialNumerals.Quarters => hour % 3 == 0 ? hour.ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
            DialNumerals.Roman => Roman[hour - 1],
            _ => "",
        };
    }

    // Clock dials traditionally use IIII for four.
    static readonly string[] Roman = { "I", "II", "III", "IIII", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII" };

    /// <summary>Hand angles in degrees (clockwise from 12): hour, minute, second.</summary>
    public static (double hour, double minute, double second) Angles(DateTime t) =>
        ((t.Hour % 12 + t.Minute / 60.0) * 30, (t.Minute + t.Second / 60.0) * 6, t.Second * 6);

    /// <summary>Relative luminance (WCAG) of "#AARRGGBB"/"#RRGGBB", 0–1.</summary>
    public static double Luminance(string hex)
    {
        if (!Tints.ColorMath.TryParseHex(hex, out var c)) return 0;
        static double Ch(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
    }

    /// <summary>WCAG contrast ratio between two colours (1–21).</summary>
    public static double Contrast(string a, string b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }
}
