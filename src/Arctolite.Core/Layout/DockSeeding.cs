using Arctolite.Core.Settings;

namespace Arctolite.Core.Layout;

/// <summary>
/// The dock's one-time starter fill follows the Home choice (3.8): with "only apps I add" (setup with nothing ticked)
/// it never puts discovered apps (browsers, Mail, Spotify…) in the dock, and starter apps it put there before that
/// choice was made come out again. Apps you put in the dock yourself, Arctolite's own apps and folder stacks stay.
/// </summary>
public static class DockSeeding
{
    /// <summary>Well-known apps the starter fill looks for (by name).</summary>
    public static readonly string[] WellKnown =
        { "File Explorer", "Microsoft Edge", "Google Chrome", "Firefox", "Brave", "Outlook", "Mail", "Spotify", "Photos", "Microsoft Store", "Settings", "Terminal" };

    /// <summary>
    /// Whether the starter fill may put an app in the dock: Arctolite's own apps and custom shortcuts always; a
    /// discovered app only in "all my apps" mode and when the Home choice lets it on Home.
    /// </summary>
    public static bool MaySeed(LayoutSettings layout, bool isCustom, bool belongsOnHome) =>
        isCustom || (layout.HomeMode != HomeContents.Manual && belongsOnHome);

    /// <summary>
    /// Starter apps to take out of the dock now: in "only apps I add" mode, the discovered apps the starter fill added
    /// (<paramref name="autoAdded"/>) unless they're on Home (you put them there yourself).
    /// </summary>
    public static List<string> AutoAddedToRemove(LayoutSettings layout, IReadOnlyList<string> dock, IReadOnlyCollection<string> autoAdded,
        Func<string, bool> isCustom, Func<string, bool> onHome)
    {
        if (layout.HomeMode != HomeContents.Manual || autoAdded.Count == 0) return new();
        var auto = new HashSet<string>(autoAdded, StringComparer.OrdinalIgnoreCase);
        return dock.Where(id => auto.Contains(id) && !isCustom(id) && !onHome(id)).ToList();
    }

    /// <summary>
    /// Once, for a dock filled before 3.8 recorded what it added: in "only apps I add" mode, discovered apps in the dock
    /// that the starter fill would have picked (a well-known name), that aren't on Home or marked favourite. Returns
    /// nothing in "all my apps" mode. <paramref name="displayName"/> is null for Arctolite's own apps, custom
    /// shortcuts and folder stacks (never touched).
    /// </summary>
    public static List<string> LegacyAutoSeeded(LayoutSettings layout, IReadOnlyList<string> dock, Func<string, string?> displayName,
        Func<string, bool> onHome, Func<string, bool> favorite)
    {
        if (layout.HomeMode != HomeContents.Manual) return new();
        return dock.Where(id => displayName(id) is { } name && WellKnown.Contains(name, StringComparer.OrdinalIgnoreCase) && !onHome(id) && !favorite(id)).ToList();
    }
}
