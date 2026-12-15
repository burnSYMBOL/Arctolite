namespace Arctolite.Core.Apps.Center;

/// <summary>How much of Arctolite Center's width a tile takes: a quarter, half, or all of it.</summary>
public enum CenterTileSize { Small = 1, Medium = 2, Wide = 4 }

/// <summary>One tile in Arctolite Center (its kind is a <see cref="CenterTiles"/> key).</summary>
public sealed class CenterTile
{
    public string Kind { get; set; } = "";
    public CenterTileSize Size { get; set; } = CenterTileSize.Medium;

    public CenterTile() { }
    public CenterTile(string kind, CenterTileSize size) { Kind = kind; Size = size; }
}

/// <summary>Arctolite Center's tiles in order (center.json in the data folder).</summary>
public sealed class CenterLayout
{
    /// <summary>
    /// 2: Ask AI (island) and Share text were added (older layouts get them at the end once).
    /// 3 (3.15): the "Ask Arctolite AI" tile (type or speak) was retired: the AI island tile does the same, so older
    /// layouts lose it once.
    /// </summary>
    public const int CurrentVersion = 3;
    public int Version { get; set; } = CurrentVersion;
    public List<CenterTile> Tiles { get; set; } = new();
}

/// <summary>What a tile kind is and which sizes it comes in (the first is the size it's added at).</summary>
public sealed record CenterTileInfo(string Kind, string Name, string Glyph, IReadOnlyList<CenterTileSize> Sizes, string Description);

/// <summary>Every tile Arctolite Center offers.</summary>
public static class CenterTiles
{
    public const string WiFi = "wifi", Bluetooth = "bluetooth", Airplane = "airplane", Mute = "mute", Rotation = "rotation",
        Keyboard = "keyboard", NightLight = "nightlight", Focus = "focus", BatterySaver = "batterysaver",
        Battery = "battery", Network = "network", Brightness = "brightness", Volume = "volume", Output = "output",
        Mixer = "mixer", NowPlaying = "nowplaying", AI = "ai", Capture = "capture", Windows = "windows", Lock = "lock", Settings = "settings",
        Island = "island", Share = "share";

    const CenterTileSize S = CenterTileSize.Small, M = CenterTileSize.Medium, W = CenterTileSize.Wide;

    public static readonly IReadOnlyList<CenterTileInfo> All = new CenterTileInfo[]
    {
        new(WiFi, "Wi-Fi", "", new[] { M, S, W }, "On and off, and the networks around you"),
        new(Bluetooth, "Bluetooth", "", new[] { M, S, W }, "On and off, and your paired devices"),
        new(Airplane, "Airplane mode", "", new[] { S, M }, "Every radio off at once"),
        new(Mute, "Mute", "", new[] { S, M }, "Sound on and off"),
        new(Rotation, "Rotation lock", "", new[] { S, M }, "Keep the screen the way it is"),
        new(Keyboard, "Keyboard", "", new[] { S, M }, "Show or hide the touch keyboard"),
        new(NightLight, "Night light", "", new[] { S, M }, "Warmer colours at night (Settings)"),
        new(Focus, "Focus", "", new[] { S, M }, "Do not disturb (Settings)"),
        new(BatterySaver, "Battery saver", "", new[] { S, M }, "Battery saver (Settings)"),
        new(Battery, "Battery", "", new[] { M, W }, "Charge and time left"),
        new(Network, "Network", "", new[] { M, W }, "What you're connected to"),
        new(Brightness, "Brightness", "", new[] { W }, "A slider for each screen"),
        new(Volume, "Volume", "", new[] { W }, "Master volume and mute"),
        new(Output, "Sound output", "", new[] { W, M }, "Speakers, headphones, Bluetooth…"),
        new(Mixer, "Volume mixer", "", new[] { M, W }, "Each app's volume"),
        new(NowPlaying, "Now playing", "", new[] { W, M }, "What's playing in any app"),
        new(AI, "Ask Arctolite AI", "", new[] { W, M }, "Ask by typing or speaking, and chat"),
        new(Island, "Ask AI (island)", "\uE99A", new[] { M, S }, "A small pill at the top of the screen that answers while you keep working"),
        new(Share, "Share text", "\uE72D", new[] { M, S }, "Send the clipboard to your own rentry.co address, to open on another computer"),
        new(Capture, "Screenshot and recording", "", new[] { S, M }, "Snip the screen, or record it"),
        new(Windows, "Windows", "", new[] { S, M }, "Every open window"),
        new(Lock, "Lock", "", new[] { S, M }, "Lock the PC"),
        new(Settings, "Windows Settings", "", new[] { S, M }, "Open Settings"),
    };

    /// <summary>
    /// 3.15: tiles no longer offered (not in the default layout, not in Add tiles): "Ask Arctolite AI" (type or speak)
    /// duplicated the AI island tile. Its kind stays known so its code still builds and a layout that has it still works.
    /// </summary>
    public static readonly IReadOnlyList<string> Retired = new[] { AI };

    public static bool IsRetired(string? kind) => kind is not null && Retired.Contains(kind);

    public static CenterTileInfo? Get(string? kind) => kind is null ? null : All.FirstOrDefault(t => t.Kind == kind);

    /// <summary>The layout a new user starts with (the same things Arctolite Center always had).</summary>
    public static CenterLayout Default() => new()
    {
        Tiles =
        {
            new(Battery, M), new(Network, M),
            new(WiFi, M), new(Bluetooth, M),
            new(Airplane, S), new(Mute, S), new(Rotation, S), new(Keyboard, S),
            new(Brightness, W), new(Volume, W), new(Output, W), new(Mixer, M),
            new(NowPlaying, W),
            new(Capture, S), new(Windows, S), new(Lock, S), new(Settings, S),
            new(Island, M), new(Share, M),
        },
    };
}

/// <summary>A tile's spot on the grid: its row, first column and width in columns.</summary>
public readonly record struct TilePlacement(int Index, int Row, int Column, int Span);

/// <summary>Editing, repairing and laying out Arctolite Center's tiles (pure).</summary>
public static class CenterLayoutLogic
{
    public const int Columns = 4;

    /// <summary>Known tiles only, each once, at a size it comes in. Empty or missing: the default layout.</summary>
    public static CenterLayout Repair(CenterLayout? layout)
    {
        if (layout?.Tiles is null) return CenterTiles.Default();
        var seen = new HashSet<string>();
        var tiles = new List<CenterTile>();
        foreach (var t in layout.Tiles)
        {
            if (t is null || CenterTiles.Get(t.Kind) is not { } info || !seen.Add(t.Kind)) continue;
            tiles.Add(new CenterTile(t.Kind, info.Sizes.Contains(t.Size) ? t.Size : info.Sizes[0]));
        }
        // A layout saved before version 2 gets the tiles that came with it, once (removing them later sticks).
        if (layout.Version < 2)
            foreach (var kind in new[] { CenterTiles.Island, CenterTiles.Share })
                if (seen.Add(kind)) tiles.Add(new CenterTile(kind, CenterTiles.Get(kind)!.Sizes[0]));
        // A layout saved before version 3 loses the retired tiles, once (the AI island tile stays).
        if (layout.Version < 3) tiles.RemoveAll(t => CenterTiles.IsRetired(t.Kind));
        return new CenterLayout { Version = CenterLayout.CurrentVersion, Tiles = tiles };
    }

    /// <summary>The tiles that aren't in the layout yet (in catalogue order).</summary>
    public static List<CenterTileInfo> Available(CenterLayout layout) =>
        CenterTiles.All.Where(i => !CenterTiles.IsRetired(i.Kind) && layout.Tiles.All(t => t.Kind != i.Kind)).ToList();

    /// <summary>Adds a tile at its first size (at <paramref name="at"/>, or the end). False if unknown or already there.</summary>
    public static bool Add(CenterLayout layout, string kind, int? at = null)
    {
        if (CenterTiles.Get(kind) is not { } info || CenterTiles.IsRetired(kind) || layout.Tiles.Any(t => t.Kind == kind)) return false;
        int i = at is { } a ? Math.Clamp(a, 0, layout.Tiles.Count) : layout.Tiles.Count;
        layout.Tiles.Insert(i, new CenterTile(kind, info.Sizes[0]));
        return true;
    }

    public static bool Remove(CenterLayout layout, int index)
    {
        if (index < 0 || index >= layout.Tiles.Count) return false;
        layout.Tiles.RemoveAt(index);
        return true;
    }

    /// <summary>Moves a tile to another position (the others close up).</summary>
    public static bool Move(CenterLayout layout, int from, int to)
    {
        if (from < 0 || from >= layout.Tiles.Count) return false;
        to = Math.Clamp(to, 0, layout.Tiles.Count - 1);
        if (from == to) return false;
        var t = layout.Tiles[from];
        layout.Tiles.RemoveAt(from);
        layout.Tiles.Insert(to, t);
        return true;
    }

    /// <summary>The next size the tile comes in (smallest to widest, then round again). False when it has only one.</summary>
    public static bool CycleSize(CenterLayout layout, int index)
    {
        if (index < 0 || index >= layout.Tiles.Count) return false;
        var t = layout.Tiles[index];
        if (CenterTiles.Get(t.Kind) is not { } info || info.Sizes.Count < 2) return false;
        var sizes = info.Sizes.OrderBy(s => (int)s).ToList();
        int i = sizes.IndexOf(t.Size);
        t.Size = sizes[(i + 1) % sizes.Count];
        return true;
    }

    /// <summary>Rows of tiles, left to right; a tile that doesn't fit what's left of a row starts the next one.</summary>
    public static List<TilePlacement> Place(IReadOnlyList<CenterTile> tiles, int columns = Columns)
    {
        var list = new List<TilePlacement>();
        int row = 0, col = 0;
        for (int i = 0; i < tiles.Count; i++)
        {
            int span = Math.Clamp((int)tiles[i].Size, 1, columns);
            if (col + span > columns) { row++; col = 0; }
            list.Add(new TilePlacement(i, row, col, span));
            col += span;
            if (col >= columns) { row++; col = 0; }
        }
        return list;
    }
}

/// <summary>
/// How big Arctolite Center is on a given screen (all in device-independent pixels): the panel's width, the most it may
/// be tall, how many grid columns the tiles use and how tall a small tile is. <see cref="CenterPanelLayout.Fit"/> also
/// says how it was chosen and whether everything fits without scrolling.
/// </summary>
public readonly record struct CenterPanelMetrics(double Width, double MaxHeight, int Columns, double TileHeight, double FontScale, bool Narrow)
{
    /// <summary>The user's text size (Accessibility), on top of <see cref="FontScale"/>.</summary>
    public double TextScale { get; init; } = 1;
    /// <summary>Show "Swipe up or tap outside to close" under the tiles (left out when space is tight).</summary>
    public bool ShowHint { get; init; } = true;
    /// <summary>The estimated height of the whole panel (header, tiles, hint, padding).</summary>
    public double ContentHeight { get; init; }
    /// <summary>Even the most compact plan doesn't fit: the panel scrolls (a safety net for absurd layouts).</summary>
    public bool NeedsScroll { get; init; }
    /// <summary>Which plan this is (0 = base). The window may ask for a later plan when the real panel still overflows.</summary>
    public int Step { get; init; }
    /// <summary>How many plans there were (the last one is the most compact).</summary>
    public int Steps { get; init; } = 1;

    /// <summary>The width a tile row gets inside the card (minus its padding and rim).</summary>
    public double InnerWidth => Math.Max(0, Width - CenterPanelLayout.CardPaddingX - CenterPanelLayout.Rim * 2);
    /// <summary>A one-column tile's own width (minus the margin around each tile).</summary>
    public double ColumnTileWidth => Math.Max(0, InnerWidth / Math.Max(1, Columns) - CenterPanelLayout.TileMargin);
    /// <summary>Scales a design size (a font, an icon, a button) by <see cref="FontScale"/>.</summary>
    public double Scale(double size) => Math.Round(size * FontScale * 2, MidpointRounding.AwayFromZero) / 2;

    /// <summary>A text line's height for a design font size (scaled, with the user's text size).</summary>
    public double Line(double size) => size * FontScale * TextScale * 1.34;
    /// <summary>A half- or full-width tile (icon left, title and state right; Wi-Fi, Bluetooth, battery, …), without margins.</summary>
    public double CardHeight => Math.Ceiling(Math.Max(48, 14 + Line(13) + Line(11)));
    /// <summary>One slider row (brightness, volume): the round icon button and a thin slider.</summary>
    public double SliderHeight => Math.Ceiling(Math.Max(40, 36 * FontScale));
    /// <summary>The round buttons in tiles (chevrons, media controls).</summary>
    public double ButtonSize => Math.Ceiling(Math.Max(36, 34 * FontScale));
    /// <summary>The header: time and battery, and the round Edit / launcher / settings buttons.</summary>
    public double HeaderHeight => Math.Ceiling(Math.Max(40 * FontScale, Line(22) + Line(12))) + CenterPanelLayout.HeaderGap;
    public double HintHeight => Math.Ceiling(Line(11)) + 8;
    /// <summary>How tall the AI tile's last answer may be in the panel (three lines; the full chat is a tap away).</summary>
    public double AnswerHeight => Math.Ceiling(Line(13) * 3);
}

/// <summary>Responsive sizing for Arctolite Center (pure maths, so it's tested on any OS).</summary>
public static class CenterPanelLayout
{
    public const double MinWidth = 360, MaxWidth = 640, MaxNarrowWidth = 720, LandscapeShare = 0.34;
    /// <summary>When the tiles don't fit, the panel may grow up to this share of a landscape screen's width.</summary>
    public const double MaxWideShare = 0.70;
    /// <summary>Under this width (DIPs) a screen counts as small: the panel may use all of it.</summary>
    public const double SmallScreenWidth = 800;
    /// <summary>Space kept free at each side of the screen, and above and below the panel.</summary>
    public const double SideGutter = 12, TopGap = 10, BottomGap = 10;
    /// <summary>The card's left + right and top + bottom padding, its rim, and the margin around every tile (4 each side).</summary>
    public const double CardPaddingX = 32, CardPaddingY = 26, Rim = 1.2, TileMargin = 8, HeaderGap = 8;
    /// <summary>Below this a quarter tile is too small to read or hit.</summary>
    public const double MinQuarterTile = 64;
    /// <summary>With more columns, a column is no wider than this (so tiles stay compact instead of growing).</summary>
    public const double WideQuarterTile = 84;
    public const double MinTileHeight = 56, MaxTileHeight = 84, MinPanelHeight = 240;
    /// <summary>A quarter tile this wide is drawn at the design sizes (scale 1).</summary>
    public const double DesignQuarterTile = 76;
    /// <summary>Room kept free under the estimate (text metrics differ a little between fonts and machines).</summary>
    public const double FitSlack = 12;
    public const double MinFontScale = 0.9, MaxFontScale = 1.25, MinShrinkScale = 0.8;
    /// <summary>The column counts tried in turn when the tiles don't fit.</summary>
    public static readonly int[] ColumnSteps = { 4, 5, 6, 8 };

    /// <summary>A work area in physical pixels → device-independent pixels at <paramref name="dpiScale"/> (1 = 96 dpi).</summary>
    public static (double Width, double Height) ToDip(double widthPx, double heightPx, double dpiScale)
    {
        if (!(dpiScale > 0) || double.IsInfinity(dpiScale)) dpiScale = 1;
        return (Math.Max(0, widthPx) / dpiScale, Math.Max(0, heightPx) / dpiScale);
    }

    static (double W, double H) Sane(double workWidth, double workHeight)
    {
        if (!(workWidth > 0) || double.IsInfinity(workWidth)) workWidth = 1280;
        if (!(workHeight > 0) || double.IsInfinity(workHeight)) workHeight = 720;
        return (workWidth, workHeight);
    }

    static double MaxHeightFor(double workHeight) => Math.Floor(Math.Max(Math.Min(MinPanelHeight, workHeight), workHeight - TopGap - BottomGap));

    static double QuarterFor(double width, int columns) => Math.Max(0, width - CardPaddingX - Rim * 2) / columns - TileMargin;
    static double WidthFor(double quarter, int columns) => Math.Ceiling((quarter + TileMargin) * columns + CardPaddingX + Rim * 2);

    static CenterPanelMetrics Make(double width, double maxHeight, int columns, double fontScale, bool narrow, double textScale)
    {
        var m = new CenterPanelMetrics(width, maxHeight, columns, 0, fontScale, narrow) { TextScale = textScale };
        // A small tile: the icon, then its label (room for two lines; it shrinks to fit, then wraps between words).
        double tile = Math.Ceiling(10 + 18 * fontScale * 1.34 + 3 + 2 * m.Line(11));
        return m with { TileHeight = Math.Max(MinTileHeight * Math.Min(1, fontScale), tile) };
    }

    /// <summary>
    /// The base panel for a work area (in DIPs), before looking at the tiles. Landscape: 34% of the width, between 360
    /// and 640. Portrait or narrow (under 720 wide): nearly the whole width (up to 720). Never wider than the screen minus
    /// a gutter each side; as tall as the screen allows.
    /// </summary>
    public static CenterPanelMetrics Compute(double workWidth, double workHeight, double textScale = 1)
    {
        (workWidth, workHeight) = Sane(workWidth, workHeight);
        double fit = Math.Max(1, workWidth - SideGutter * 2);
        bool narrow = workHeight > workWidth || workWidth < MinWidth * 2;
        double width = narrow
            ? Math.Min(fit, MaxNarrowWidth)
            : Math.Clamp(workWidth * LandscapeShare, MinWidth, MaxWidth);
        width = Math.Floor(Math.Min(width, fit));
        double quarter = QuarterFor(width, 4);
        int columns = quarter >= MinQuarterTile ? 4 : 2;
        double fontScale = Math.Round(Math.Clamp(quarter / DesignQuarterTile, MinFontScale, MaxFontScale), 3);
        return Make(width, MaxHeightFor(workHeight), columns, fontScale, narrow, NormalTextScale(textScale));
    }

    static double NormalTextScale(double t) => t > 0 && !double.IsInfinity(t) ? Math.Clamp(t, 0.75, 2) : 1;

    /// <summary>
    /// The plans tried in order: the base panel; then more columns (5, 6, 8) on a wider panel with compact columns (up to
    /// 70% of a landscape screen, or all of a small or portrait one); last, smaller tiles (down to a readable minimum).
    /// </summary>
    public static List<CenterPanelMetrics> Plans(double workWidth, double workHeight, double textScale = 1)
    {
        (workWidth, workHeight) = Sane(workWidth, workHeight);
        var b = Compute(workWidth, workHeight, textScale);
        var plans = new List<CenterPanelMetrics> { b };
        double fit = Math.Floor(Math.Max(1, workWidth - SideGutter * 2));
        double maxWide = b.Narrow || workWidth < SmallScreenWidth ? fit : Math.Floor(Math.Min(fit, Math.Max(b.Width, workWidth * MaxWideShare)));
        double baseQuarter = QuarterFor(b.Width, 4);
        double target = Math.Clamp(baseQuarter, MinQuarterTile, WideQuarterTile);
        foreach (int c in ColumnSteps)
        {
            if (c <= b.Columns) continue;
            double width = Math.Min(maxWide, Math.Max(b.Width, WidthFor(target, c)));
            double quarter = QuarterFor(width, c);
            if (quarter < MinQuarterTile) continue;
            double fs = Math.Round(Math.Clamp(quarter / DesignQuarterTile, MinFontScale, MaxFontScale), 3);
            plans.Add(Make(width, b.MaxHeight, c, fs, b.Narrow, b.TextScale));
        }
        // Last resort: the widest plan with smaller tiles and text.
        var last = plans[^1];
        for (double fs = Math.Round(last.FontScale - 0.05, 2); fs > MinShrinkScale + 0.01; fs = Math.Round(fs - 0.05, 2))
            plans.Add(Make(last.Width, last.MaxHeight, last.Columns, fs, last.Narrow, last.TextScale));
        if (last.FontScale > MinShrinkScale) plans.Add(Make(last.Width, last.MaxHeight, last.Columns, MinShrinkScale, last.Narrow, last.TextScale));
        for (int i = 0; i < plans.Count; i++) plans[i] = plans[i] with { Step = i, Steps = plans.Count };
        return plans;
    }

    /// <summary>
    /// The panel for these tiles on this work area: the first plan (see <see cref="Plans"/>) whose estimated height fits
    /// the screen with no scrolling, starting at <paramref name="fromStep"/>. If none does, the most compact plan with
    /// <see cref="CenterPanelMetrics.NeedsScroll"/> set.
    /// </summary>
    public static CenterPanelMetrics Fit(double workWidth, double workHeight, IReadOnlyList<CenterTile> tiles,
        double textScale = 1, int brightnessScreens = 1, int fromStep = 0)
    {
        var plans = Plans(workWidth, workHeight, textScale);
        for (int i = Math.Clamp(fromStep, 0, plans.Count - 1); i < plans.Count; i++)
        {
            var p = plans[i];
            double room = p.MaxHeight - FitSlack;
            double withHint = EstimateHeight(tiles, p, brightnessScreens, hint: true);
            if (withHint <= room) return p with { ContentHeight = withHint, ShowHint = true };
            double without = EstimateHeight(tiles, p, brightnessScreens, hint: false);
            if (without <= room) return p with { ContentHeight = without, ShowHint = false };
        }
        var lastPlan = plans[^1];
        return lastPlan with { ContentHeight = EstimateHeight(tiles, lastPlan, brightnessScreens, hint: false), ShowHint = false, NeedsScroll = true };
    }

    /// <summary>The panel's height for these tiles: padding, header, every grid row (its tallest tile) and the hint.</summary>
    public static double EstimateHeight(IReadOnlyList<CenterTile> tiles, CenterPanelMetrics m, int brightnessScreens = 1, bool hint = true)
    {
        double h = CardPaddingY + Rim * 2 + m.HeaderHeight;
        var rows = new Dictionary<int, double>();
        foreach (var p in CenterLayoutLogic.Place(tiles, m.Columns))
        {
            double t = TileHeight(tiles[p.Index], m, brightnessScreens);
            rows[p.Row] = rows.TryGetValue(p.Row, out var r) ? Math.Max(r, t) : t;
        }
        h += rows.Values.Sum();
        if (tiles.Count == 0) h += 40;
        if (hint) h += m.HintHeight;
        return Math.Ceiling(h);
    }

    /// <summary>A tile's height on the grid, margins included (what the window builds it at).</summary>
    public static double TileHeight(CenterTile tile, CenterPanelMetrics m, int brightnessScreens = 1)
    {
        bool wide = tile.Size == CenterTileSize.Wide;
        double small = m.TileHeight + TileMargin, card = m.CardHeight + TileMargin;
        switch (tile.Kind)
        {
            case CenterTiles.Brightness:
            {
                int n = Math.Clamp(brightnessScreens, 1, 4);
                return TileMargin + n * m.SliderHeight + (n > 1 ? n * Math.Ceiling(m.Line(11) + 2) : 0);
            }
            case CenterTiles.Volume: return TileMargin + m.SliderHeight;
            case CenterTiles.Output: return wide ? TileMargin + m.SliderHeight : card;
            case CenterTiles.NowPlaying: return MediaHeight(m, wide) + TileMargin;
            case CenterTiles.Mixer: return wide ? TileMargin + m.ButtonSize + 3 * MixerRowHeight(m) : card;
            case CenterTiles.AI: return wide ? TileMargin + 44 + 6 + m.AnswerHeight + 6 + 40 : card;
            case CenterTiles.Capture: return small;
            default:
                return tile.Size == CenterTileSize.Small ? small : card;
        }
    }

    /// <summary>The now-playing card (padding included): artwork and controls, or title and a seek bar when wide.</summary>
    public static double MediaHeight(CenterPanelMetrics m, bool wide) =>
        Math.Ceiling(16 + (wide ? Math.Max(Math.Max(48 * m.FontScale, m.ButtonSize), m.Line(13) + 4 + 32) : Math.Max(Math.Max(40 * m.FontScale, m.ButtonSize), m.Line(13) + m.Line(12))));

    /// <summary>One app in the wide volume mixer tile: its name, then a slider.</summary>
    public static double MixerRowHeight(CenterPanelMetrics m) => Math.Ceiling(8 + m.Line(13) + m.SliderHeight);

    /// <summary>
    /// A font size that fits the widest word of a label into <paramref name="available"/> (it then wraps between words,
    /// never mid-word and never cut off): the design size if it fits, else smaller, down to <paramref name="minSize"/>.
    /// </summary>
    public static double FitFontSize(double baseSize, double minSize, double widestWordAtBase, double available)
    {
        if (minSize > baseSize) minSize = baseSize;
        if (!(widestWordAtBase > 0) || !(available > 0) || double.IsInfinity(available) || widestWordAtBase <= available) return baseSize;
        double size = Math.Floor(baseSize * available / widestWordAtBase * 2) / 2; // half-point steps
        return Math.Max(minSize, size);
    }

    /// <summary>The words of a label (what may not be broken across lines).</summary>
    public static IEnumerable<string> Words(string? text) =>
        string.IsNullOrEmpty(text) ? Array.Empty<string>() : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>How tall a list inside the panel may be: what it'd like, but no more than about half the panel.</summary>
    public static double ListMaxHeight(double preferred, double panelMaxHeight) =>
        Math.Max(120, Math.Min(preferred, panelMaxHeight * 0.55));
}
