using SkiaSharp;
using static IconGen.Symbols;

namespace IconGen;

/// <summary>A flat paint for one chunk of a symbol: one solid colour, no gradient or shading.</summary>
public sealed record Material(SKColor Color)
{
    public static Material Of(uint rgb) => new(Palette.C(rgb));
    public static readonly Material Yellow = Of(0xFFC400);
    public static readonly Material Gold = Of(0xFFC400);
    public static readonly Material Orange = Of(0xFF9100);
    public static readonly Material Red = Of(0xFF1744);
    public static readonly Material Cyan = Of(0x18FFFF);
}

/// <summary>One chunk of an app's symbol (Symbols' 256 box) and its paint; null = white.</summary>
public sealed record Part(SKPath Path, Material? Paint = null);

/// <summary>
/// Each app's colour (4.0, flat): one solid, vivid Material-style tile colour, a hue of its own so neighbours on
/// the 9-wide sheet never match. The symbol is flat white, plus one flat accent where it helps recognition
/// (a yellow folder, a red map pin).
/// </summary>
public sealed record Palette(SKColor Tile)
{
    public static SKColor C(uint rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    static Palette P(uint tile) => new(C(tile));

    /// <summary>The symbol's white.</summary>
    public Material White => new(SKColors.White);
    /// <summary>A flat pale tint of the tile, for a symbol's back layer (the bubble behind, the card behind).</summary>
    public Material Pale => new(Mix(SKColors.White, Tile, 0.38f));
    /// <summary>A flat deeper shade of the tile (clock hands).</summary>
    public Material Deep => new(Mix(Tile, SKColors.Black, 0.35f));

    public static SKColor Mix(SKColor a, SKColor b, float t) => new(
        (byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t), (byte)(a.Alpha + (b.Alpha - a.Alpha) * t));

    /// <summary>The brand colour (Launch's tile, the A badge's letter) and its aurora accent.</summary>
    public static readonly SKColor Brand = C(0x2979FF), BrandAccent = C(0x1DE9B6);

    public static Palette For(string app) => app switch
    {
        "Launch" => new(Brand),
        "Home" => P(0xFF8F00),
        "Files" => P(0x651FFF),
        "Player" => P(0xF50057),
        "Photos" => P(0x00BFA5),
        "Browser" => P(0x2962FF),
        "Music" => P(0xFF1744),
        "Notes" => P(0xFFAB00),
        "Reader" => P(0x00C853),
        "Calendar" => P(0xFF3D00),
        "Calculator" => P(0x37474F),
        "Weather" => P(0x00B0FF),
        "Camera" => P(0xD500F9),
        "Clock" => P(0x3D5AFE),
        "Mail" => P(0x00B8D4),
        "News" => P(0xFF6D00),
        "Reminders" => P(0x64DD17),
        "Whiteboard" => P(0xF500A0),
        "AI" => P(0x7C4DFF),
        "Maps" => P(0x00A884),
        "Messages" => P(0x00D25B),
        "Podcasts" => P(0x6200EA),
        "Memos" => P(0xFF5252),
        "Translate" => P(0x304FFE),
        "Bible" => P(0xC2185B),
        "Almanac" => P(0x311B92),
        "Edges" => P(0x0097A7),
        _ => throw new ArgumentException(app),
    };

    /// <summary>The app's symbol as coloured parts (drawn in order; a later part sits on top). <paramref name="b"/> = stroke boldness.</summary>
    public static Part[] Parts(string app, float b)
    {
        var pal = For(app);
        return app switch
        {
            "Home" => [new(HouseBody(b)), new(Inset(HomeWindows(), 3), Material.Yellow)],
            "Files" => [new(Folder(), Material.Yellow)],
            "Photos" => [new(PictureHills()), new(PictureSun(), Material.Yellow)],
            "Weather" => [new(Minus(WeatherSun(b), WeatherHalo()), Material.Yellow), new(WeatherCloud())],
            "Calculator" => [new(Symbols.Calculator(b), Material.Orange)],
            "Clock" => [new(Circle(128, 128, 80)),
                new(Union(Circle(128, 128, 10), S(Group(L(128, 128, 128, 82), L(128, 128, 162, 146)), 13 * b)), new(pal.Tile))],
            "Camera" => [new(CameraBody()), new(CameraLens(), Material.Cyan)],
            "Maps" => [new(Minus(MapsSheetCut(b), MapsPinHalo())), new(MapsPin(), Material.Red)],
            "Messages" => [new(Minus(MessagesBack(), MessagesHalo()), pal.Pale), new(MessagesFront())],
            "Translate" => [new(Minus(Minus(TranslateBackCard(), R(100, 96, 132, 132, 36)), TranslateWen(b)), pal.Pale), new(Minus(TranslateFrontCard(), TranslateA(b)))],
            "Bible" => [new(Minus(BibleCover(), BibleCross())), new(BibleRibbon(), Material.Gold)],
            "Almanac" => [new(AlmanacMoon(), Material.Yellow), new(Union(AlmanacStar(), AlmanacStarSmall()))],
            "AI" => [new(Symbols.P(AIBig)), new(Symbols.P(AISmall), Material.Yellow)],
            _ => [new(Symbols.For(app, b))],
        };
    }

    /// <summary>Shrinks every closed shape of <paramref name="p"/> by <paramref name="d"/> units (so a filling sits inside its hole).</summary>
    static SKPath Inset(SKPath p, float d)
    {
        using var stroke = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = d * 2, IsAntialias = true };
        var ring = new SKPath();
        stroke.GetFillPath(p, ring);
        return Minus(p, ring);
    }
}
