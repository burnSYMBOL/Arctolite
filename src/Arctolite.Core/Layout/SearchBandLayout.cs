namespace Arctolite.Core.Layout;

/// <summary>Where the top bar's search goes: centred over the app grid's icons and exactly as wide as them.</summary>
public static class SearchBandLayout
{
    /// <summary>
    /// The search bar's left edge and width for icons spanning <paramref name="bandLeft"/>..<paramref name="bandRight"/>,
    /// with the bar's other items ending at <paramref name="leftEnd"/> (left group) and starting at
    /// <paramref name="rightStart"/> (right group). When they'd overlap it, it narrows evenly on both sides so it stays
    /// centred on the grid; only when there's hardly any room there does it centre in the free room instead.
    /// </summary>
    public static (double X, double Width) Place(double bandLeft, double bandRight, double leftEnd, double rightStart, double gap = 16, double minWidth = 160)
    {
        double c = (bandLeft + bandRight) / 2, half = Math.Max(0, (bandRight - bandLeft) / 2);
        double room = Math.Min(c - leftEnd, rightStart - c) - gap;
        if (room >= Math.Min(half, 120)) half = Math.Min(half, room);
        else
        {
            c = (leftEnd + rightStart) / 2;
            half = Math.Min(half, (rightStart - leftEnd) / 2 - gap);
        }
        half = Math.Max(minWidth / 2, half);
        return (c - half, half * 2);
    }

    /// <summary>
    /// 3.8, Home with no widgets on the right (the default): the search bar fills the bar's free room, from just right
    /// of the left group's last item (the Center button by default) to just left of the right group's first item (the
    /// Wi-Fi/status icons), instead of following the icon grid. With hardly any room it keeps <paramref name="minWidth"/>,
    /// centred in what there is.
    /// </summary>
    public static (double X, double Width) Fill(double leftEnd, double rightStart, double gap = 12, double minWidth = 160)
    {
        double x = leftEnd + gap, w = rightStart - gap - x;
        if (w >= minWidth) return (x, w);
        double c = (leftEnd + rightStart) / 2;
        return (c - minWidth / 2, minWidth);
    }

    /// <summary>Which placement the bar uses: filling the free room when no widgets are on the right, else over the grid.</summary>
    public static (double X, double Width) For(bool hasRightWidgets, double bandLeft, double bandRight, double leftEnd, double rightStart) =>
        hasRightWidgets ? Place(bandLeft, bandRight, leftEnd, rightStart) : Fill(leftEnd, rightStart);
}
