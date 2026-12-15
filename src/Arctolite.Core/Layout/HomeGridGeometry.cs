using Arctolite.Core.Settings;

namespace Arctolite.Core.Layout;

/// <summary>The Home grid's size and place on a page, as plain numbers (the WPF <c>GridMetrics</c> copies them).</summary>
public readonly record struct GridGeometry(int Cols, int Rows, double Icon, double TileW, double TileH, double HSpacing, double VSpacing,
    double OriginX, double OriginY, double LabelH, int LabelLines, double LabelFontScale)
{
    public double ContentW => Cols * TileW + (Cols - 1) * HSpacing;
    public double ContentH => Rows * TileH + (Rows - 1) * VSpacing;
}

/// <summary>
/// The Home grid's geometry (3.9). Columns are automatic unless you set a column count yourself
/// (<see cref="LayoutSettings.FixedColumns"/>) or turned on the full automatic grid: as many columns as fit between the
/// side margins at the current icon size and spacing, so the width a missing widget column leaves is filled with apps
/// instead of becoming a wide margin that pushes the grid off-centre. The grid is centred between its margins, so the
/// gap to a widget column and the gap to the screen edge are equal.
/// </summary>
public static class HomeGridGeometry
{
    /// <summary>Columns follow the width (the full automatic grid, or no column count set by hand).</summary>
    public static bool AutoColumns(LayoutSettings l) => l.AutoGrid || !l.FixedColumns;

    /// <summary>How many tiles of this width fit across, with this spacing between them (at least one).</summary>
    public static int Fit(double avail, double tile, double spacing) =>
        tile <= 0 ? 1 : Math.Max(1, (int)Math.Floor((avail + spacing) / (tile + spacing) + 1e-9));

    /// <param name="w">Page area width (the screen minus the widget space).</param>
    /// <param name="h">Page area height.</param>
    /// <param name="marginLeft">Left margin (negative: <see cref="LayoutSettings.MarginHorizontal"/>); next to widgets it's the icon gap (<see cref="HomeGridEdges"/>).</param>
    public static GridGeometry Compute(double w, double h, LayoutSettings l, bool portrait, double fontScale, double minTarget,
        double iconOverride = 0, double marginLeft = -1, double marginRight = -1)
    {
        double icon = iconOverride > 0 ? iconOverride : l.IconSize;
        // Wrapped names get room for up to LabelLines lines (1.22 line height each).
        int lines = l.WrapLabels ? Math.Clamp(l.LabelLines, 1, 3) : 1;
        double LabelHeight(int n, double fs) => l.ShowLabels ? Math.Ceiling(l.LabelSize * fontScale * fs * (n == 1 ? 1.45 : n * 1.24 + 0.15)) + 6 : 0;
        int labelLines = lines;
        double labelFs = 1;
        double labelH = LabelHeight(lines, 1);
        double hs = l.HorizontalSpacing, vs = l.VerticalSpacing;
        double mL = marginLeft >= 0 ? marginLeft : l.MarginHorizontal, mR = marginRight >= 0 ? marginRight : l.MarginHorizontal;
        double availW = Math.Max(100, w - mL - mR), availH = Math.Max(100, h - 2 * l.MarginVertical);

        double TileW(double ic) => Math.Max(Math.Max(ic + 12, ic * 1.22), minTarget);
        double TileH(double ic) => Math.Max(ic + 10 + labelH, minTarget);

        bool autoCols = AutoColumns(l);
        int cols = autoCols ? Fit(availW, TileW(icon), hs) : (portrait ? l.PortraitColumns : l.LandscapeColumns);
        int rows = l.AutoGrid ? Fit(availH, TileH(icon), vs) : (portrait ? l.PortraitRows : l.LandscapeRows);
        cols = Math.Max(1, cols); rows = Math.Max(1, rows);

        // Automatic scaling: when the grid doesn't fit, shrink icons and spacing until it does. Labels can't shrink
        // with them, so the fit is searched (a plain ratio would leave tall rows spilling up under the top bar).
        double ContentW(double ic, double sp) => cols * TileW(ic) + (cols - 1) * sp;
        double ContentH(double ic, double sp) => rows * TileH(ic) + (rows - 1) * sp;
        bool Fits(double sc) => ContentW(icon * sc, hs * sc) <= availW && ContentH(icon * sc, vs * sc) <= availH;
        if (!Fits(1))
        {
            // Too tall even with small icons (many rows): names keep wrapping, but in fewer lines and slightly smaller
            // text, before ever being cut to one line ("Get start…").
            bool TallEnough() => ContentH(icon * 0.4, vs * 0.4) <= availH; // only height decides the name lines
            if (!TallEnough() && labelH > 0 && lines > 1)
            {
                foreach (var (n, fs) in new[] { (Math.Min(lines, 2), 1.0), (2, 0.88), (2, 0.78), (1, 1.0) })
                {
                    labelLines = n; labelFs = fs; labelH = LabelHeight(n, fs);
                    if (TallEnough()) break;
                }
            }
            double lo = 0.1, hi = 1;
            for (int i = 0; i < 24; i++) { double mid = (lo + hi) / 2; if (Fits(mid)) lo = mid; else hi = mid; }
            icon *= lo; hs *= lo; vs *= lo;
            // Smaller icons leave room across: automatic columns use it (rows decided the size, not the width).
            if (autoCols) cols = Fit(availW, Math.Floor(TileW(Math.Floor(icon))), hs);
        }
        double ic = Math.Floor(icon);
        double tileW = Math.Floor(TileW(ic)), tileH = Math.Floor(TileH(ic));
        double contentW = cols * tileW + (cols - 1) * hs;
        double contentH = rows * tileH + (rows - 1) * vs;
        // Centred between the side margins (the same as centred in the page when both are the grid's own margin).
        double originX = Math.Max(0, Math.Round(mL + (w - mL - mR - contentW) / 2));
        double originY = l.GridAlignment switch
        {
            GridAlignment.Top => l.MarginVertical,
            GridAlignment.Bottom => Math.Max(l.MarginVertical, h - l.MarginVertical - contentH),
            _ => Math.Round((h - contentH) / 2),
        };
        // Never above the page (where the top bar and search are).
        originY = Math.Max(Math.Min(l.MarginVertical, Math.Max(0, (h - contentH) / 2)), originY);
        return new GridGeometry(cols, rows, ic, tileW, tileH, hs, vs, originX, originY, labelH, labelLines, labelFs);
    }
}
