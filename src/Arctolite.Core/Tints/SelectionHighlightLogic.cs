using Arctolite.Core.Settings;

namespace Arctolite.Core.Tints;

/// <summary>What a selected app's highlight actually draws right now.</summary>
public enum SelectionLook
{
    /// <summary>Nothing.</summary>
    None,
    /// <summary>The AI island's glow round the icon (UI/AccentGlow.cs).</summary>
    Glow,
    /// <summary>A white (Theme.Focus) outline: high contrast's own focus colour there.</summary>
    WhiteOutline,
    /// <summary>An outline in the accent colour.</summary>
    AccentOutline,
}

/// <summary>
/// 3.15: the "Selected app highlight" choice (Settings › Appearance) turned into what's drawn (no WPF, unit-tested).
/// Glow is the default; it falls back to the white outline whenever the accent glow can't show (switched off, high
/// contrast, Arctolite's animations off), so a selected app is never invisible unless you picked None. High contrast
/// always gets the system focus outline, whatever was picked, so keyboard users can see where they are.
/// </summary>
public static class SelectionHighlightLogic
{
    /// <summary>The choices in the order the picker shows them, with their names.</summary>
    public static readonly IReadOnlyList<(SelectionHighlight Value, string Name)> Choices = new[]
    {
        (SelectionHighlight.Glow, "Glow"), (SelectionHighlight.White, "White outline"),
        (SelectionHighlight.Accent, "Accent outline"), (SelectionHighlight.None, "None"),
    };

    /// <summary>What a selected app shows for <paramref name="choice"/>.</summary>
    /// <param name="glowShows">The accent glow can show right now (its mode isn't None).</param>
    /// <param name="highContrast">High contrast is on: the system focus outline, always.</param>
    public static SelectionLook Resolve(SelectionHighlight choice, bool glowShows, bool highContrast)
    {
        if (highContrast) return SelectionLook.WhiteOutline;
        return choice switch
        {
            SelectionHighlight.None => SelectionLook.None,
            SelectionHighlight.White => SelectionLook.WhiteOutline,
            SelectionHighlight.Accent => SelectionLook.AccentOutline,
            _ => glowShows ? SelectionLook.Glow : SelectionLook.WhiteOutline,
        };
    }

    /// <summary>How far outside the icon the outline sits (its outer edge), in DIPs.</summary>
    public const double OutlineOffset = 6;

    /// <summary>The outline's thickness: 3 with "Thicker focus outline" (Accessibility), else 2.</summary>
    public static double OutlineThickness(bool thick) => thick ? 3 : 2;

    /// <summary>
    /// Where the outline's stroke runs (its centre line), as an inflation of the icon's rectangle and its corner radius,
    /// so the stroke's outer edge is <see cref="OutlineOffset"/> outside the icon (as the 3.14 ring was).
    /// </summary>
    public static (double Inflate, double Radius) OutlinePath(double iconRadius, double thickness)
    {
        if (!double.IsFinite(iconRadius) || iconRadius < 0) iconRadius = 0;
        if (!double.IsFinite(thickness) || thickness <= 0) thickness = 2;
        double d = OutlineOffset - thickness / 2;
        return (d, iconRadius + d);
    }
}
