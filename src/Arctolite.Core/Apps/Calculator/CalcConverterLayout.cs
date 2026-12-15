namespace Arctolite.Core.Apps.Calculator;

/// <summary>
/// How the converter (Calculator → Convert) uses the window. Landscape: the categories as a wide grid of chips over the
/// "from" and "to" panels side by side, with the keypad as a full-height column at the right; nothing is a fixed narrow
/// column. Portrait: the categories grid, the two rows stacked, the keypad below; when the grid would crowd out the
/// two rows (a small portrait window), a single full-width "category" button that opens the list instead. The chips are
/// always wide enough for the longest category name ("Temperature") at the chosen font; only on an absurdly narrow
/// window does the label wrap onto two lines (never trimmed).
/// </summary>
public static class CalcConverterLayout
{
    /// <summary>Gap between chips, padding inside a chip (each side), the margins around the converter.</summary>
    public const double ChipGap = 8, ChipPadding = 16, SideMargin = 18, KeypadGap = 16;
    /// <summary>Landscape from this width when the window is wider than it is tall (× this).</summary>
    public const double LandscapeMinWidth = 760, LandscapeAspect = 1.1;
    /// <summary>The "from" and "to" panels sit side by side from this width of the converter area.</summary>
    public const double SideBySideMinWidth = 600;
    /// <summary>The keypad never takes more than this share of the width in landscape.</summary>
    public const double KeypadMaxShare = 0.42;

    /// <param name="Landscape">The keypad sits at the right, full height.</param>
    /// <param name="ConverterWidth">The categories + panels area's width.</param>
    /// <param name="KeypadWidth">The keypad column's width (landscape; in portrait it is the converter width).</param>
    /// <param name="CategoryColumns">Chips per row (all chips equal width, the grid fills <see cref="ConverterWidth"/>).</param>
    /// <param name="CategoryRows">Rows of chips.</param>
    /// <param name="ChipWidth">Each chip's width.</param>
    /// <param name="ChipHeight">Each chip's height.</param>
    /// <param name="ChipFontSize">The chips' label size.</param>
    /// <param name="ChipWraps">The label may wrap onto two lines (only when even one chip per row can't fit it).</param>
    /// <param name="PanelsSideBySide">"From" and "to" side by side (else stacked).</param>
    /// <param name="CategoriesAsMenu">One full-width button naming the category (it opens the list) instead of the grid.</param>
    public readonly record struct Decision(bool Landscape, double ConverterWidth, double KeypadWidth, int CategoryColumns, int CategoryRows,
        double ChipWidth, double ChipHeight, double ChipFontSize, bool ChipWraps, bool PanelsSideBySide, bool CategoriesAsMenu);

    /// <summary>In portrait the converter gets this share of the height (the keypad the rest).</summary>
    public const double PortraitTopShare = 1.25 / 3.45;
    /// <summary>The categories grid may take at most this share of the portrait converter's height.</summary>
    public const double PortraitGridMaxShare = 0.45;

    /// <param name="width">The converter's width (the window body less a docked history tape).</param>
    /// <param name="height">The window body's height.</param>
    /// <param name="categories">How many categories (Currency included).</param>
    /// <param name="longestLabelEm">The widest category label's width at a font size of 1 (measured by the UI).</param>
    /// <param name="baseFont">The chips' normal font size (already scaled by the user's text size).</param>
    public static Decision Decide(double width, double height, int categories, double longestLabelEm, double baseFont)
    {
        categories = Math.Max(1, categories);
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        bool landscape = width >= LandscapeMinWidth && width > height * LandscapeAspect;

        double keypad, area;
        if (landscape)
        {
            // Square cells on the 4 × 5 basic keypad: as wide as 4/5 of the usable height, up to the share cap.
            double usable = Math.Max(200, height - 20);
            keypad = Math.Clamp(usable * 0.8, 300, width * KeypadMaxShare);
            area = width - keypad - SideMargin - KeypadGap - 14; // 14: the keypad's own right margin
        }
        else
        {
            area = width - 2 * SideMargin;
            keypad = area;
        }
        area = Math.Max(120, area);

        // Bigger chips (and labels) on big windows; a little more compact in portrait, where height is scarce.
        double chipH = landscape ? Math.Clamp(height * 0.058, 44, 64) : Math.Clamp(height * 0.04, 40, 56);
        double font = baseFont * Math.Clamp(chipH / 44, 1, landscape ? 1.3 : 1.2);

        double Need(double f) => longestLabelEm * f + 2 * ChipPadding;
        // Shrink the label (to 80 % of normal at most) before wrapping it.
        while (Need(font) > area && font > baseFont * 0.8) font = Math.Max(baseFont * 0.8, font - 0.5);
        bool wraps = Need(font) > area;
        if (wraps) chipH = Math.Max(chipH, font * 2.6 + 8);

        int cols = (int)Math.Floor((area + ChipGap) / (Math.Min(Need(font), area) + ChipGap));
        cols = Math.Clamp(cols, 1, categories);
        int rows = (int)Math.Ceiling(categories / (double)cols);
        cols = (int)Math.Ceiling(categories / (double)rows); // balance the rows (4 + 4 + 3, not 5 + 5 + 1)
        double chipW = (area - ChipGap * (cols - 1)) / cols;

        bool side = area >= SideBySideMinWidth;
        double gridH = rows * (chipH + ChipGap) + 12;
        bool menu = !landscape && gridH > height * PortraitTopShare * PortraitGridMaxShare;
        return new Decision(landscape, area, keypad, cols, rows, chipW, chipH, font, wraps, side, menu);
    }

    /// <summary>The label fits on one line in a chip of this decision.</summary>
    public static bool LabelFits(Decision d, double labelEm) => labelEm * d.ChipFontSize + 2 * ChipPadding <= d.ChipWidth + 0.01;
}
