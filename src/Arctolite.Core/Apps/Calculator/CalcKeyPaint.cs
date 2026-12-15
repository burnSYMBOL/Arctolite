using Arctolite.Core.Tints;

namespace Arctolite.Core.Apps.Calculator;

/// <summary>The "Button colour" setting: the operator keys (÷ × − + =).</summary>
public enum CalcKeyColour
{
    /// <summary>iOS orange (#FF9F0A) with white text: the default since 3.15.</summary>
    Orange,
    /// <summary>Arctolite's shared accent colour (live; 3.3 – 3.14 always used it).</summary>
    Accent,
    /// <summary>A colour of your own (<c>CalculatorSettings.KeyCustomColour</c>).</summary>
    Custom,
}

/// <summary>
/// The operator keys' colour, pure so it's tested. Orange is the default (like the iPhone's); 3.3 – 3.14 had no setting
/// and always used the accent, so an older settings file (no <c>KeyColour</c>) reads as Orange: everyone moves to
/// orange once and can pick Accent or a custom colour in the menu.
/// </summary>
public static class CalcKeyPaint
{
    public static readonly Rgb Orange = new(0xFF, 0x9F, 0x0A);
    public const string OrangeHex = "#FFFF9F0A";
    public const CalcKeyColour Default = CalcKeyColour.Orange;

    /// <summary>The fixed fill for the setting, or null for the live accent. A missing or broken custom colour is orange.</summary>
    public static Rgb? Fill(CalcKeyColour choice, string? custom) => choice switch
    {
        CalcKeyColour.Accent => null,
        CalcKeyColour.Custom => ColorMath.TryParseHex(custom, out var c) ? c : Orange,
        _ => Orange,
    };

    /// <summary>White text on the key, like the iPhone's orange keys; black only on very light colours (yellow, white).</summary>
    public static bool WhiteText(Rgb fill) => (0.2126 * fill.R + 0.7152 * fill.G + 0.0722 * fill.B) / 255.0 <= 0.72;

    /// <summary>The menu's name for the setting.</summary>
    public static string Label(CalcKeyColour c) => c switch
    {
        CalcKeyColour.Accent => "Accent colour",
        CalcKeyColour.Custom => "Custom",
        _ => "Orange (default)",
    };
}
