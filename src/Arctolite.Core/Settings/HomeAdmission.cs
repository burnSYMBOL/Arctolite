namespace Arctolite.Core.Settings;

/// <summary>What a library scan does with an app it sees for the first time.</summary>
public enum NewAppPlacement
{
    /// <summary>Nothing extra: it's in the App Library and search; Home follows <see cref="HomeAdmission.BelongsOnHome"/>.</summary>
    LibraryOnly,
    /// <summary>Asked for on Home ("only apps I add" with new apps going to Home — never set by a scan any more).</summary>
    AddToHome,
    /// <summary>Kept off Home in "all my apps" mode (new apps don't go to Home): a notice offers Add to Home instead.</summary>
    KeepOffHome,
}

/// <summary>What a scan knows about an app it found for the first time (see <see cref="HomeAdmission.IsNewSinceSetup"/>).</summary>
/// <param name="SetupDone">Setup ("Get started") has been finished.</param>
/// <param name="InBaseline">The app was known when setup finished.</param>
/// <param name="NewInThisScan">How many apps this scan found for the first time.</param>
/// <param name="InstalledAt">Its install date, when the scan knows one.</param>
/// <param name="SetupAt">When setup finished (null: before 3.16, no baseline).</param>
public readonly record struct NewAppContext(bool SetupDone, bool InBaseline, int NewInThisScan, DateTime? InstalledAt = null, DateTime? SetupAt = null);

/// <summary>
/// The one rule for which discovered apps go on the Home screen, so the choice made at setup ("Put these on my Home
/// screen": Start menu apps, Store apps, desktop, games, or nothing) holds for good: later scans and restarts never put
/// anything on Home that choice left out. Apps installed after setup follow "Add newly installed apps to Home" (on by
/// default). Everything is always in the App Library and search.
/// </summary>
public static class HomeAdmission
{
    /// <summary>
    /// Whether an app belongs on Home right now. <paramref name="source"/> is its discovery source ("StartMenu",
    /// "Store", "Desktop", "Steam", "Custom"…); custom shortcuts (added by hand, Arctolite's own) aren't filtered.
    /// </summary>
    public static bool BelongsOnHome(LayoutSettings layout, string? source, bool libraryOnly, bool alsoOnDesktop,
        bool hidden, bool removedFromHome, bool addedToHome)
    {
        if (hidden || removedFromHome) return false;
        // "Only apps I add" (setup with nothing ticked, or Start over › Empty): only what you put there yourself.
        if (layout.HomeMode == HomeContents.Manual) return addedToHome;
        if (addedToHome) return true;
        if (libraryOnly) return false;
        // "All my apps" from only some places (Start menu, Store, desktop, games).
        var only = layout.HomeSources;
        if (only is null || HomeSource.Of(source ?? "") is not { } group) return true;
        return only.Contains(group) || (alsoOnDesktop && only.Contains(HomeSource.Desktop));
    }

    /// <summary>
    /// A scan found an app that wasn't there before (installed since, or found for the first time). With "Add newly
    /// installed apps to Home" on (the default) an app that's really new since setup goes to Home — the next free
    /// spot on the last page — whatever Home holds otherwise ("only apps I add", or only some sources). Apps that were
    /// already on this PC at setup never do (<see cref="IsNewSinceSetup"/>), so a rescan that suddenly finds many apps
    /// (a Start menu that wasn't ready, a restart after an interrupted scan) can't fill a Home you chose to keep empty.
    /// Otherwise: "only apps I add" keeps it in the App Library; "all my apps" with the switch off keeps it off Home.
    /// </summary>
    public static NewAppPlacement ForNewApp(LayoutSettings layout, NewAppContext app)
    {
        if (layout.NewAppsToHome && IsNewSinceSetup(app)) return NewAppPlacement.AddToHome;
        if (layout.HomeMode == HomeContents.Manual) return NewAppPlacement.LibraryOnly;
        return layout.NewAppsToHome ? NewAppPlacement.LibraryOnly : NewAppPlacement.KeepOffHome;
    }

    /// <summary>More newly found apps than this in one scan is a catch-up (a scan that missed them), not installs.</summary>
    public const int MaxNewAppsPerScan = 20;

    /// <summary>Installed this long before setup = it was already here (found late), not a new install.</summary>
    public static readonly TimeSpan InstalledBeforeSetupSlack = TimeSpan.FromHours(1);

    /// <summary>
    /// Whether an app a scan found for the first time was installed after setup: setup is done, it isn't in the
    /// baseline of apps known at setup, the scan didn't find a suspicious flood of "new" apps, and its install date
    /// (when known) isn't from before setup.
    /// </summary>
    public static bool IsNewSinceSetup(NewAppContext app)
    {
        if (!app.SetupDone || app.InBaseline) return false;
        if (app.NewInThisScan > MaxNewAppsPerScan) return false;
        if (app.InstalledAt is { } inst && app.SetupAt is { } setup && inst < setup - InstalledBeforeSetupSlack) return false;
        return true;
    }

    /// <summary>
    /// Someone who finished setup before 3.16 has no baseline: rather than treat every app a scan finds as new, the
    /// apps here at the first 3.16 scan become the baseline (only programs installed after that go to Home).
    /// </summary>
    public static bool NeedsUpgradeBaseline(bool setupDone, IReadOnlyCollection<string>? knownAtSetup) => setupDone && knownAtSetup is null;

    /// <summary>The baseline saved at setup: every app known then (discovered apps; Arctolite's own and custom ones don't matter).</summary>
    public static List<string> Baseline(IEnumerable<string> knownAppIds) =>
        knownAppIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// The setup sheet's "Get started": the Home sources ticked (empty = nothing). Returns the mode and source filter
    /// to save, and whether Home must be rebuilt now (always when it holds apps the choice leaves out).
    /// </summary>
    public static (HomeContents mode, List<string>? sources, bool rebuild) FromSetupChoice(IReadOnlyCollection<string> ticked,
        HomeContents currentMode, List<string>? currentSources, bool homeHasDiscoveredApps)
    {
        var chosen = HomeSource.All.Where(ticked.Contains).ToList();
        if (chosen.Count == 0)
            return (HomeContents.Manual, null, currentMode != HomeContents.Manual || homeHasDiscoveredApps);
        var wanted = chosen.Count == HomeSource.All.Length ? null : chosen;
        bool same = currentMode == HomeContents.AllApps
            && (wanted is null ? currentSources is null : currentSources is { } cur && cur.Count == wanted.Count && cur.All(wanted.Contains));
        return (HomeContents.AllApps, wanted, !same);
    }
}
