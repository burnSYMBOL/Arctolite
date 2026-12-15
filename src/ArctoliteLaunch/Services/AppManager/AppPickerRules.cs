namespace Arctolite.Services.AppManager;

// Pure logic (no WPF), unit-tested on any machine: Arctolite's "Choose your apps" rules (which built-in apps appear on
// Home, in search and in the dock).

public enum PickerKind
{
    None,
    /// <summary>First run: every app, all ticked.</summary>
    Full,
    /// <summary>Apps added by an update that haven't been offered yet ("8 new Arctolite apps"), ticked.</summary>
    NewApps,
}

/// <summary>
/// Arctolite's "Choose your apps": which built-in apps appear on Home, in search and in the dock. Every app is
/// still built in; an unticked one is just hidden until it's ticked again.
/// <para>State (in layout.json): <c>OfferedApps</c> = apps the person has had the choice for; <c>HiddenApps</c> =
/// those they unticked; <c>SeededApps</c> (older versions) = apps already put on Home once.</para>
/// </summary>
public static class AppPickerRules
{
    /// <summary>
    /// Upgrading from a version without the picker: the apps it already put on Home count as offered (and stay as they
    /// are), so only apps added since then are offered — with the "New apps" picker. Returns true when it changed
    /// anything.
    /// </summary>
    public static bool Migrate(ICollection<string> offered, IEnumerable<string> seeded, IEnumerable<string> allKeys)
    {
        if (offered.Count > 0) return false;
        var all = allKeys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool changed = false;
        foreach (var k in seeded.Where(all.Contains).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            offered.Add(k.ToLowerInvariant());
            changed = true;
        }
        return changed;
    }

    /// <summary>Which picker (if any) is due, and for which apps.</summary>
    public static (PickerKind kind, List<string> keys) Pending(IEnumerable<string> allKeys, IReadOnlyCollection<string> offered)
    {
        var all = allKeys.ToList();
        var fresh = all.Where(k => !offered.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
        if (fresh.Count == 0) return (PickerKind.None, fresh);
        return offered.Count == 0 ? (PickerKind.Full, all) : (PickerKind.NewApps, fresh);
    }

    /// <summary>What starts ticked: every app the first time and for new apps; otherwise what's shown today.</summary>
    public static bool DefaultTicked(string key, PickerKind kind, IReadOnlyCollection<string> hidden) =>
        kind != PickerKind.None || !hidden.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Saves an answer: every app on the picker is now offered; unticked ones are hidden, ticked ones shown. Apps that
    /// weren't on the picker keep their state.
    /// </summary>
    public static void Apply(IEnumerable<string> shown, IEnumerable<string> ticked, List<string> offered, List<string> hidden)
    {
        var on = ticked.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var k in shown.Select(k => k.ToLowerInvariant()))
        {
            if (!offered.Contains(k, StringComparer.OrdinalIgnoreCase)) offered.Add(k);
            hidden.RemoveAll(h => string.Equals(h, k, StringComparison.OrdinalIgnoreCase));
            if (!on.Contains(k)) hidden.Add(k);
        }
    }

    /// <summary>
    /// Whether the app's Home shortcut should be created now: chosen (offered, not hidden) and not put on Home before
    /// (removing it by hand keeps it removed). An app not yet offered waits for the picker instead of appearing.
    /// </summary>
    public static bool ShouldSeed(string key, IReadOnlyCollection<string> offered, IReadOnlyCollection<string> hidden, IReadOnlyCollection<string> seeded) =>
        offered.Contains(key, StringComparer.OrdinalIgnoreCase) && !hidden.Contains(key, StringComparer.OrdinalIgnoreCase) && !seeded.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Hidden apps have no Home tile, search entry or dock spot.</summary>
    public static bool IsVisible(string key, IReadOnlyCollection<string> hidden) => !hidden.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>"Continue with 21 apps" / "Continue without apps" / for new apps "Add 6 apps".</summary>
    public static string ContinueText(PickerKind kind, int ticked, int total) => kind switch
    {
        PickerKind.NewApps => ticked == 0 ? "Not now" : ticked == 1 ? "Add 1 app" : $"Add {ticked} apps",
        _ => ticked == 0 ? "Continue without apps" : ticked == total ? $"Continue with all {total} apps" : ticked == 1 ? "Continue with 1 app" : $"Continue with {ticked} apps",
    };
}
