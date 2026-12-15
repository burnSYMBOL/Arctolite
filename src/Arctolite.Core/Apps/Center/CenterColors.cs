using System.Globalization;
using Arctolite.Core.Settings;
using Arctolite.Core.Tints;

namespace Arctolite.Core.Apps.Center;

/// <summary>Arctolite Center's panel background. Saved: only append.</summary>
public enum CenterPanelFill { FollowLook, Custom }

/// <summary>Tile, text or track colours: the look's own (Light/Dark/OLED and the accent), or yours. Saved: only append.</summary>
public enum CenterColorSource { FollowLook, Custom }

/// <summary>The filled part of the brightness and volume sliders. Saved: only append.</summary>
public enum CenterSliderFill { Accent, Custom, Gradient, Animated }

/// <summary>
/// 3.12: Arctolite Center's own colours (Settings › Control Center › Colours), like Samsung's quick panel: the panel
/// background (the look's, or a colour with opacity and frost), tiles on and off, their icons and text, the sliders'
/// track and fill (accent, a colour, a gradient, or animated with the accent animations and palettes) and the corner
/// radius. Saved in center-colors.json; <see cref="CenterColorsRules.Sanitize"/> repairs it after every load.
/// Colours are "#AARRGGBB" (or "#RRGGBB").
/// </summary>
public sealed class CenterColors
{
    public const int CurrentVersion = 1;
    public int Version { get; set; } = CurrentVersion;
    /// <summary>The preset last applied (just a label: any change afterwards makes it "Custom").</summary>
    public string Preset { get; set; } = CenterColorPresets.Default;

    public CenterPanelFill Panel { get; set; } = CenterPanelFill.FollowLook;
    public string PanelColor { get; set; } = "#FF1C1C1E";
    /// <summary>0.3–1: how solid the custom panel is.</summary>
    public double PanelOpacity { get; set; } = 0.92;
    /// <summary>0–1: frosted glass. Above 0 the panel blurs what's behind it (Windows 11's acrylic) and gets milkier.</summary>
    public double Frost { get; set; }

    public CenterColorSource Tiles { get; set; } = CenterColorSource.FollowLook;
    public string TileOff { get; set; } = "#FF2C2C2E";
    public string TileOn { get; set; } = "#FF0A84FF";
    public string IconOff { get; set; } = "#FFFFFFFF";
    public string TextOff { get; set; } = "#FFFFFFFF";
    public string IconOn { get; set; } = "#FFFFFFFF";
    public string TextOn { get; set; } = "#FFFFFFFF";

    public CenterSliderFill Slider { get; set; } = CenterSliderFill.Accent;
    public string SliderColor { get; set; } = "#FF0A84FF";
    /// <summary>The gradient's second colour (it runs from <see cref="SliderColor"/> to this).</summary>
    public string SliderColor2 { get; set; } = "#FFBF5AF2";
    public AccentAnimation SliderAnimation { get; set; } = AccentAnimation.Wave;
    public AccentPalette SliderPalette { get; set; } = AccentPalette.Gemini;
    public List<string> SliderCustomPalette { get; set; } = new();
    public CenterColorSource Track { get; set; } = CenterColorSource.FollowLook;
    public string TrackColor { get; set; } = "#40FFFFFF";

    /// <summary>The panel's corner radius (tiles follow in proportion, see <see cref="CenterColorsRules.TileRadius"/>).</summary>
    public double CornerRadius { get; set; } = CenterColorsRules.DefaultRadius;

    public CenterColors Clone()
    {
        var c = (CenterColors)MemberwiseClone();
        c.SliderCustomPalette = new List<string>(SliderCustomPalette);
        return c;
    }

    /// <summary>Nothing differs from the look (Center paints exactly as before 3.12).</summary>
    public bool FollowsLook => Panel == CenterPanelFill.FollowLook && Tiles == CenterColorSource.FollowLook && Track == CenterColorSource.FollowLook
        && Slider == CenterSliderFill.Accent && Math.Abs(CornerRadius - CenterColorsRules.DefaultRadius) < 0.01;
}

/// <summary>A colour with its alpha, parsed from "#AARRGGBB" / "#RRGGBB".</summary>
public readonly record struct Argb(byte A, byte R, byte G, byte B)
{
    public Rgb Rgb => new(R, G, B);
    public string Hex => $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}

/// <summary>Repairs and reads <see cref="CenterColors"/> (pure, unit-tested).</summary>
public static class CenterColorsRules
{
    public const double DefaultRadius = 26, MinRadius = 6, MaxRadius = 40, MinOpacity = 0.3;

    public static bool TryParse(string? text, out Argb c)
    {
        c = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().TrimStart('#');
        if (s.Length == 6) s = "FF" + s;
        if (s.Length != 8 || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        c = new Argb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public static Argb Parse(string? text, Argb fallback) => TryParse(text, out var c) ? c : fallback;

    static string Fix(string? hex, string fallback) => TryParse(hex, out var c) ? c.Hex : fallback;

    static double Clamp(double v, double lo, double hi, double fallback) => double.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;

    static T Defined<T>(T v, T fallback) where T : struct, Enum => Enum.IsDefined(v) ? v : fallback;

    /// <summary>Repairs a loaded (or imported) file: valid colours, enums and ranges; never null lists.</summary>
    public static CenterColors Sanitize(CenterColors? c)
    {
        c ??= new CenterColors();
        var d = new CenterColors();
        c.Version = CenterColors.CurrentVersion;
        c.Preset = CenterColorPresets.Names.Contains(c.Preset ?? "") || c.Preset == CenterColorPresets.Custom ? c.Preset! : CenterColorPresets.Custom;
        c.Panel = Defined(c.Panel, d.Panel);
        c.Tiles = Defined(c.Tiles, d.Tiles);
        c.Track = Defined(c.Track, d.Track);
        c.Slider = Defined(c.Slider, d.Slider);
        c.SliderAnimation = Defined(c.SliderAnimation, d.SliderAnimation);
        if (c.SliderAnimation == AccentAnimation.Off) c.SliderAnimation = AccentAnimation.Wave; // "animated" with no motion is just a colour
        c.SliderPalette = Defined(c.SliderPalette, d.SliderPalette);
        c.SliderCustomPalette = AccentMotion.CleanPalette(c.SliderCustomPalette);
        c.PanelColor = Fix(c.PanelColor, d.PanelColor);
        c.TileOff = Fix(c.TileOff, d.TileOff);
        c.TileOn = Fix(c.TileOn, d.TileOn);
        c.IconOff = Fix(c.IconOff, d.IconOff);
        c.TextOff = Fix(c.TextOff, d.TextOff);
        c.IconOn = Fix(c.IconOn, d.IconOn);
        c.TextOn = Fix(c.TextOn, d.TextOn);
        c.SliderColor = Fix(c.SliderColor, d.SliderColor);
        c.SliderColor2 = Fix(c.SliderColor2, d.SliderColor2);
        c.TrackColor = Fix(c.TrackColor, d.TrackColor);
        c.PanelOpacity = Clamp(c.PanelOpacity, MinOpacity, 1, d.PanelOpacity);
        c.Frost = Clamp(c.Frost, 0, 1, 0);
        c.CornerRadius = Clamp(c.CornerRadius, MinRadius, MaxRadius, DefaultRadius);
        return c;
    }

    /// <summary>The tiles' corner radius for a panel radius (16 at the default 26, in proportion, 4–28).</summary>
    public static double TileRadius(double panelRadius) =>
        Math.Round(Math.Clamp((double.IsFinite(panelRadius) ? panelRadius : DefaultRadius) * 16 / DefaultRadius, 4, 28), 1);

    /// <summary>
    /// The custom panel's fill: its colour at the chosen opacity, milkier with frost (blended a little toward white on a
    /// dark colour, toward grey on a light one), never fully transparent.
    /// </summary>
    public static Argb PanelFill(CenterColors c)
    {
        var p = Parse(c.PanelColor, new Argb(255, 0x1C, 0x1C, 0x1E));
        double frost = Clamp(c.Frost, 0, 1, 0);
        var milk = AccentMotion.Luma(p.Rgb) < 0.5 ? new Rgb(255, 255, 255) : new Rgb(200, 200, 205);
        var rgb = AccentMotion.Lerp(p.Rgb, milk, frost * 0.18);
        double alpha = Clamp(c.PanelOpacity, MinOpacity, 1, 0.92) * (p.A / 255.0);
        return new Argb((byte)Math.Round(Math.Clamp(alpha, MinOpacity, 1) * 255), rgb.R, rgb.G, rgb.B);
    }

    /// <summary>Text drawn on the panel itself (the time, labels): white on a dark panel, near-black on a light one.</summary>
    public static Argb PanelText(Argb panel, bool sub = false)
    {
        bool dark = AccentMotion.Luma(panel.Rgb) < 0.55;
        return dark ? new Argb(sub ? (byte)0xB3 : (byte)0xFF, 255, 255, 255) : new Argb(sub ? (byte)0x99 : (byte)0xF0, 0x12, 0x12, 0x14);
    }

    /// <summary>Whether the panel should blur what's behind it (Windows 11 acrylic): frosted and see-through.</summary>
    public static bool WantsBlur(CenterColors c) => c.Panel == CenterPanelFill.Custom && c.Frost > 0.001 && PanelFill(c).A < 255;

    /// <summary>
    /// The colours a slider fill walks through: a solid colour (one entry), a gradient (two), or the animation's palette
    /// (<see cref="AccentMotion.PaletteFor"/> with the chosen palette, or the animation's own).
    /// </summary>
    public static IReadOnlyList<Rgb> SliderColors(CenterColors c, Rgb accent) => c.Slider switch
    {
        CenterSliderFill.Custom => new[] { Parse(c.SliderColor, default).Rgb },
        CenterSliderFill.Gradient => new[] { Parse(c.SliderColor, default).Rgb, Parse(c.SliderColor2, default).Rgb },
        CenterSliderFill.Animated => AccentMotion.PaletteFor(c.SliderAnimation, c.SliderPalette, accent, c.SliderCustomPalette),
        _ => new[] { accent },
    };
}

/// <summary>Ready-made colour sets for Arctolite Center.</summary>
public static class CenterColorPresets
{
    public const string Default = "Default", Samsung = "One UI", IOS = "iOS", Oled = "OLED", Neon = "Neon", Pastel = "Pastel", Custom = "Custom";
    public static readonly IReadOnlyList<string> Names = new[] { Default, Samsung, IOS, Oled, Neon, Pastel };

    /// <summary>A preset's colours (unknown names give Default).</summary>
    public static CenterColors Get(string name)
    {
        var c = name switch
        {
            Samsung => new CenterColors
            {
                // One UI's quick panel: a frosted charcoal sheet, rounder tiles, a bright blue for what's on.
                Panel = CenterPanelFill.Custom, PanelColor = "#FF1F2024", PanelOpacity = 0.86, Frost = 0.6,
                Tiles = CenterColorSource.Custom, TileOff = "#FF34363C", TileOn = "#FF3E91FF", IconOff = "#FFE8EAED", TextOff = "#FFE8EAED", IconOn = "#FFFFFFFF", TextOn = "#FFFFFFFF",
                Slider = CenterSliderFill.Custom, SliderColor = "#FF3E91FF", Track = CenterColorSource.Custom, TrackColor = "#FF45474D", CornerRadius = 32,
            },
            IOS => new CenterColors
            {
                // Control Center: dark glass, white tiles when on with a blue glyph, white slider fill.
                Panel = CenterPanelFill.Custom, PanelColor = "#FF1C1C1E", PanelOpacity = 0.72, Frost = 0.85,
                Tiles = CenterColorSource.Custom, TileOff = "#FF3A3A3C", TileOn = "#FFFFFFFF", IconOff = "#FFFFFFFF", TextOff = "#FFFFFFFF", IconOn = "#FF0A84FF", TextOn = "#FF000000",
                Slider = CenterSliderFill.Custom, SliderColor = "#FFFFFFFF", Track = CenterColorSource.Custom, TrackColor = "#FF5A5A5E", CornerRadius = 28,
            },
            Oled => new CenterColors
            {
                Panel = CenterPanelFill.Custom, PanelColor = "#FF000000", PanelOpacity = 1,
                Tiles = CenterColorSource.Custom, TileOff = "#FF141414", TileOn = "#FFFFFFFF", IconOff = "#FFFFFFFF", TextOff = "#FFE0E0E0", IconOn = "#FF000000", TextOn = "#FF000000",
                Slider = CenterSliderFill.Custom, SliderColor = "#FFFFFFFF", Track = CenterColorSource.Custom, TrackColor = "#FF262626", CornerRadius = 24,
            },
            Neon => new CenterColors
            {
                Panel = CenterPanelFill.Custom, PanelColor = "#FF0B0B16", PanelOpacity = 0.94, Frost = 0.2,
                Tiles = CenterColorSource.Custom, TileOff = "#FF1B1430", TileOn = "#FFFF00E5", IconOff = "#FF00F0FF", TextOff = "#FFE6E6FF", IconOn = "#FF0B0B16", TextOn = "#FF0B0B16",
                Slider = CenterSliderFill.Animated, SliderAnimation = AccentAnimation.Wave, SliderPalette = AccentPalette.Neon,
                Track = CenterColorSource.Custom, TrackColor = "#FF2A1F44", CornerRadius = 22,
            },
            Pastel => new CenterColors
            {
                Panel = CenterPanelFill.Custom, PanelColor = "#FFFFF7FB", PanelOpacity = 0.95, Frost = 0.3,
                Tiles = CenterColorSource.Custom, TileOff = "#FFFFE4EE", TileOn = "#FFBDB2FF", IconOff = "#FF4A4458", TextOff = "#FF3A3A4A", IconOn = "#FF2B2440", TextOn = "#FF2B2440",
                Slider = CenterSliderFill.Gradient, SliderColor = "#FFFFADAD", SliderColor2 = "#FF9BF6FF", Track = CenterColorSource.Custom, TrackColor = "#FFF0D9E5", CornerRadius = 32,
            },
            _ => new CenterColors(),
        };
        c.Preset = Names.Contains(name) ? name : Default;
        return CenterColorsRules.Sanitize(c);
    }
}
