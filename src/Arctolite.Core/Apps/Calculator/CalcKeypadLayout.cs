namespace Arctolite.Core.Apps.Calculator;

/// <summary>
/// How the calculator window lays itself out for its size: the scientific or basic keypad, whether the history tape
/// docks beside it, and how wide the keypad column may grow. Worked out again on every resize and on every switch
/// between Calculator and Converter, so coming back from the converter always gets the layout the window size wants.
/// </summary>
public static class CalcKeypadLayout
{
    /// <summary>The docked history tape's width.</summary>
    public const double HistoryWidth = 320;
    /// <summary>The history docks beside the keys from this window width (narrower: it floats over them).</summary>
    public const double DockHistoryMinWidth = 820;
    /// <summary>The automatic layout goes scientific from this width, on a window wider than it is tall (× this).</summary>
    public const double ScientificMinWidth = 700, ScientificAspect = 1.15;

    /// <param name="Scientific">The scientific keypad (else the basic one).</param>
    /// <param name="HistoryDocked">The history sits beside the keys.</param>
    /// <param name="MaxWidth">The widest the display + keypad column may be (the basic keypad stays a comfortable column;
    /// the converter has no limit).</param>
    public readonly record struct Decision(bool Scientific, bool HistoryDocked, double MaxWidth);

    /// <param name="width">The window body's width.</param>
    /// <param name="height">The window body's height.</param>
    /// <param name="converter">The converter is showing (it always uses the basic keypad).</param>
    /// <param name="forcedScientific">null: automatic; true/false: the keypad chosen in the menu.</param>
    /// <param name="showHistory">The history tape is open.</param>
    public static Decision Decide(double width, double height, bool converter, bool? forcedScientific, bool showHistory)
    {
        bool docked = showHistory && width >= DockHistoryMinWidth;
        double w = width - (docked ? HistoryWidth : 0);
        bool sci = !converter && (forcedScientific ?? (w >= ScientificMinWidth && w > height * ScientificAspect));
        // The converter lays itself out across the whole window (CalcConverterLayout); the basic calculator stays a column.
        double max = sci || converter ? double.PositiveInfinity : Math.Max(400, height * 0.72);
        return new Decision(sci, docked, max);
    }
}
