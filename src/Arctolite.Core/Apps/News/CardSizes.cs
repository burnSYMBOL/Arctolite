namespace Arctolite.Core.Apps.News;

// NO UI here: compiled into the tests.

/// <summary>One step of the feed's size scale: the compact list, or cards of a size.</summary>
/// <param name="MinWidth">The narrowest a card may be (columns are as many as fit at this width).</param>
public sealed record CardSize(string Name, bool List, double MinWidth, double ImageHeight, double TitleSize, double PreviewSize, int TitleLines, int PreviewLines);

/// <summary>
/// Arctolite News's feed sizes, smallest to largest: List (compact rows), Small, Medium, Large and Extra large cards.
/// Pinching the feed (fingers on the screen or a touchpad, or Ctrl + wheel) moves along this scale one step at a
/// time, the same gesture that zooms Maps; the toolbar's size button picks one directly.
/// </summary>
public static class CardSizes
{
    public static readonly IReadOnlyList<CardSize> All = new[]
    {
        new CardSize("List", true, 0, 72, 16, 14, 2, 1),
        new CardSize("Small", false, 240, 120, 16, 14, 3, 2),
        new CardSize("Medium", false, 320, 180, 18, 15, 3, 3),
        new CardSize("Large", false, 440, 250, 21, 16, 3, 3),
        new CardSize("Extra large", false, 620, 340, 25, 17, 3, 4),
    };

    /// <summary>Medium cards: the size before there was a choice.</summary>
    public const int Default = 2;

    /// <summary>The step to show for the saved settings (the old "compact list" switch is the List step).</summary>
    public static int Index(bool compact, int cardSize) => compact ? 0 : Math.Clamp(cardSize <= 0 ? Default : cardSize, 1, All.Count - 1);

    public static int Clamp(int index) => Math.Clamp(index, 0, All.Count - 1);

    /// <summary>Columns of cards across <paramref name="width"/> (at least one; the list has one).</summary>
    public static int Columns(int index, double width)
    {
        var s = All[Clamp(index)];
        if (s.List || width <= 0) return 1;
        return Math.Max(1, (int)(width / s.MinWidth));
    }

    /// <summary>
    /// Adds a pinch's scale (or a wheel's) to what's gathered so far and says how many steps to move: one step for
    /// every 25 % of spreading (or pinching in by as much). <paramref name="gathered"/> keeps the remainder.
    /// </summary>
    public static int Steps(ref double gathered, double scale, double perStep = 1.25)
    {
        if (!(scale > 0) || !double.IsFinite(scale)) return 0;
        gathered *= scale;
        int steps = 0;
        while (gathered >= perStep) { gathered /= perStep; steps++; }
        while (gathered <= 1 / perStep) { gathered *= perStep; steps--; }
        return steps;
    }
}
