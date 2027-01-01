using Arctolite.Core.Settings;

namespace Arctolite.Tests;

/// <summary>The setup's "Put these on my Home screen" choice holds for good: scans only ever add to the App Library.</summary>
public class HomeAdmissionTests
{
    static LayoutSettings Manual(bool newAppsToHome = true) => new() { HomeMode = HomeContents.Manual, NewAppsToHome = newAppsToHome };

    [Fact]
    public void Nothing_ticked_at_setup_means_only_apps_you_add()
    {
        var (mode, sources, rebuild) = HomeAdmission.FromSetupChoice(Array.Empty<string>(), HomeContents.AllApps, null, homeHasDiscoveredApps: true);
        Assert.Equal(HomeContents.Manual, mode);
        Assert.Null(sources);
        Assert.True(rebuild);
    }

    [Fact]
    public void Nothing_ticked_still_clears_a_home_that_was_filled_while_already_manual()
    {
        // Already "only apps I add" (an earlier run), but the first scan put apps there: Home is cleared anyway.
        Assert.True(HomeAdmission.FromSetupChoice(Array.Empty<string>(), HomeContents.Manual, null, homeHasDiscoveredApps: true).rebuild);
        Assert.False(HomeAdmission.FromSetupChoice(Array.Empty<string>(), HomeContents.Manual, null, homeHasDiscoveredApps: false).rebuild);
    }

    [Fact]
    public void Some_sources_ticked_filter_all_my_apps()
    {
        var (mode, sources, rebuild) = HomeAdmission.FromSetupChoice(new[] { HomeSource.Store }, HomeContents.AllApps, null, true);
        Assert.Equal(HomeContents.AllApps, mode);
        Assert.Equal(new[] { HomeSource.Store }, sources);
        Assert.True(rebuild);
        // Everything ticked = no filter; unchanged from the defaults = no rebuild.
        var all = HomeAdmission.FromSetupChoice(HomeSource.All, HomeContents.AllApps, null, true);
        Assert.Null(all.sources);
        Assert.False(all.rebuild);
    }

    [Fact]
    public void Manual_mode_never_admits_discovered_apps()
    {
        var l = Manual();
        foreach (var src in new[] { "StartMenu", "Store", "Desktop", "Steam", "Epic", "Portable", "AppPaths", "" })
            Assert.False(HomeAdmission.BelongsOnHome(l, src, false, false, false, false, addedToHome: false));
        // Only what you added yourself.
        Assert.True(HomeAdmission.BelongsOnHome(l, "StartMenu", false, false, false, false, addedToHome: true));
    }

    static readonly DateTime Setup = new(2026, 12, 1, 12, 0, 0);
    static NewAppContext Installed(int inScan = 1, DateTime? at = null) => new(SetupDone: true, InBaseline: false, NewInThisScan: inScan, InstalledAt: at ?? Setup.AddDays(2), SetupAt: Setup);
    static NewAppContext AlreadyHere => new(SetupDone: true, InBaseline: true, NewInThisScan: 1, SetupAt: Setup);

    [Fact]
    public void Newly_installed_apps_go_to_home_even_in_manual_mode_by_default()
    {
        Assert.True(new LayoutSettings().NewAppsToHome); // on by default
        Assert.Equal(NewAppPlacement.AddToHome, HomeAdmission.ForNewApp(Manual(), Installed()));
        Assert.Equal(NewAppPlacement.AddToHome, HomeAdmission.ForNewApp(new LayoutSettings(), Installed()));
        // "All my apps" from only some sources: a new install still goes to Home.
        Assert.Equal(NewAppPlacement.AddToHome, HomeAdmission.ForNewApp(new LayoutSettings { HomeSources = new() { HomeSource.Store } }, Installed()));
    }

    [Fact]
    public void Switch_off_keeps_new_installs_off_home()
    {
        Assert.Equal(NewAppPlacement.LibraryOnly, HomeAdmission.ForNewApp(Manual(newAppsToHome: false), Installed()));
        Assert.Equal(NewAppPlacement.KeepOffHome, HomeAdmission.ForNewApp(new LayoutSettings { NewAppsToHome = false }, Installed()));
    }

    [Fact]
    public void Apps_that_were_here_at_setup_never_go_to_home_in_manual_mode()
    {
        // A rescan after a restart (Start menu not ready the first time) finds apps that were already installed.
        Assert.Equal(NewAppPlacement.LibraryOnly, HomeAdmission.ForNewApp(Manual(), AlreadyHere));
        Assert.Equal(NewAppPlacement.LibraryOnly, HomeAdmission.ForNewApp(Manual(), Installed(at: Setup.AddDays(-30))));
        Assert.Equal(NewAppPlacement.LibraryOnly, HomeAdmission.ForNewApp(Manual(), Installed(inScan: HomeAdmission.MaxNewAppsPerScan + 1)));
        Assert.Equal(NewAppPlacement.LibraryOnly, HomeAdmission.ForNewApp(Manual(), Installed() with { SetupDone = false }));
        // "All my apps": the source filter decides for those, as before.
        Assert.Equal(NewAppPlacement.LibraryOnly, HomeAdmission.ForNewApp(new LayoutSettings(), AlreadyHere));
        Assert.Equal(NewAppPlacement.KeepOffHome, HomeAdmission.ForNewApp(new LayoutSettings { NewAppsToHome = false }, AlreadyHere));
    }

    [Fact]
    public void New_since_setup_rules()
    {
        Assert.True(HomeAdmission.IsNewSinceSetup(Installed()));
        Assert.True(HomeAdmission.IsNewSinceSetup(Installed(inScan: HomeAdmission.MaxNewAppsPerScan)));
        // Unknown install date, or a shortcut made just around setup: still new.
        Assert.True(HomeAdmission.IsNewSinceSetup(Installed() with { InstalledAt = null }));
        Assert.True(HomeAdmission.IsNewSinceSetup(Installed(at: Setup.AddMinutes(-10))));
        // Upgraded from before 3.16 (no baseline): first-seen apps after the update count as new.
        Assert.True(HomeAdmission.IsNewSinceSetup(new NewAppContext(true, false, 1, Setup, null)));
        Assert.False(HomeAdmission.IsNewSinceSetup(AlreadyHere));
        Assert.False(HomeAdmission.IsNewSinceSetup(Installed(at: Setup.AddHours(-2))));
    }

    [Fact]
    public void Baseline_is_distinct_and_skips_blanks()
    {
        var b = HomeAdmission.Baseline(new[] { "a", "A", "", " ", "b" });
        Assert.Equal(new[] { "a", "b" }, b);
    }

    [Fact]
    public void Unticking_start_menu_apps_leaves_every_program_off_home()
    {
        var l = new LayoutSettings { HomeSources = new() { HomeSource.Store } };
        Assert.True(HomeAdmission.BelongsOnHome(l, "Store", false, false, false, false, false));
        Assert.False(HomeAdmission.BelongsOnHome(l, "StartMenu", false, false, false, false, false));
        Assert.False(HomeAdmission.BelongsOnHome(l, "Portable", false, false, false, false, false));
        // Sources without a name of their own (older caches) count as Start menu programs, not "always".
        Assert.False(HomeAdmission.BelongsOnHome(l, "", false, false, false, false, false));
        Assert.False(HomeAdmission.BelongsOnHome(l, "Steam", false, false, false, false, false));
        // Shortcuts you made yourself (and Arctolite's own tiles) aren't filtered.
        Assert.True(HomeAdmission.BelongsOnHome(l, "Custom", false, false, false, false, false));
        // A Start menu program that's also on the desktop comes in with "Desktop shortcuts".
        var desk = new LayoutSettings { HomeSources = new() { HomeSource.Desktop } };
        Assert.True(HomeAdmission.BelongsOnHome(desk, "StartMenu", false, alsoOnDesktop: true, false, false, false));
    }

    [Fact]
    public void Removed_hidden_and_library_only_apps_stay_off()
    {
        var l = new LayoutSettings();
        Assert.False(HomeAdmission.BelongsOnHome(l, "StartMenu", false, false, hidden: true, false, false));
        Assert.False(HomeAdmission.BelongsOnHome(l, "StartMenu", false, false, false, removedFromHome: true, false));
        Assert.False(HomeAdmission.BelongsOnHome(l, "AppPaths", libraryOnly: true, false, false, false, false));
        Assert.True(HomeAdmission.BelongsOnHome(l, "AppPaths", libraryOnly: true, false, false, false, addedToHome: true));
    }

    [Fact]
    public void Users_who_set_up_before_3_16_get_a_baseline_instead_of_a_flood()
    {
        Assert.True(HomeAdmission.NeedsUpgradeBaseline(setupDone: true, knownAtSetup: null));
        Assert.False(HomeAdmission.NeedsUpgradeBaseline(setupDone: true, knownAtSetup: new List<string>()));
        Assert.False(HomeAdmission.NeedsUpgradeBaseline(setupDone: false, knownAtSetup: null)); // setup sets it
        // Apps in that baseline never go to Home by themselves, whatever the switch says.
        var l = new LayoutSettings { HomeMode = HomeContents.Manual, NewAppsToHome = true };
        Assert.Equal(NewAppPlacement.LibraryOnly, HomeAdmission.ForNewApp(l, new NewAppContext(true, InBaseline: true, 3)));
    }
}
