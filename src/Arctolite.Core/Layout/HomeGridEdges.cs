namespace Arctolite.Core.Layout;

/// <summary>
/// The app grid's side margins on Home (3.8). The grid always lays out across the whole page area between the widget
/// columns, so adding, removing, moving or resizing widgets on either side reflows the columns at once (no more
/// "extra columns" bolted onto a grid sized for a centred area). Next to a widget column the margin is the widgets'
/// own icon gap instead of the grid's full side margin, so the apps sit close to the widgets.
/// </summary>
public static class HomeGridEdges
{
    /// <param name="gridMargin">The grid's side margin (Settings › Layout), used on a side without widget space.</param>
    /// <param name="leftReserved">Widget space is kept on the left (the page area starts after it).</param>
    /// <param name="rightReserved">Widget space is kept on the right.</param>
    /// <param name="iconGap">Wanted space between a widget column and the apps (WidgetSettings.IconGap).</param>
    /// <param name="leftInnerGap">Space the left column already leaves inside its own width (its trailing gap).</param>
    /// <param name="rightInnerGap">The same for the right column.</param>
    public static (double Left, double Right) Margins(double gridMargin, bool leftReserved, bool rightReserved, double iconGap,
        double leftInnerGap = 0, double rightInnerGap = 0)
    {
        gridMargin = double.IsFinite(gridMargin) ? Math.Max(0, gridMargin) : 0;
        iconGap = double.IsFinite(iconGap) ? Math.Max(0, iconGap) : 0;
        double l = leftReserved ? Math.Max(0, iconGap - Math.Max(0, leftInnerGap)) : gridMargin;
        double r = rightReserved ? Math.Max(0, iconGap - Math.Max(0, rightInnerGap)) : gridMargin;
        return (l, r);
    }
}
