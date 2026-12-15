using Arctolite.Services;
using Arctolite.Services.AppManager;

namespace Arctolite.UI.AppManager;

/// <summary>
/// Arctolite's "Choose your apps" picker: first run, "New apps" after an update, and again from Settings or the
/// "Arctolite Apps" tile.
/// </summary>
public static class ArctoliteAppChoice
{
    /// <summary>The "Arctolite Apps" tile older versions could put on Home: it opens "Choose your apps".</summary>
    public const string StoreTileId = "custom:arctoliteapps";

    /// <summary>
    /// Which built-in apps appear on Home, in search and in the dock. <paramref name="kind"/> Full =
    /// first run (all apps, all ticked); NewApps = apps added by an update (ticked); None = reopened from Settings (all
    /// apps, ticked as they are now, each with an Open button). Returns false when it was dismissed.
    /// </summary>
    public static async Task<bool> ShowLaunchPicker(ILauncherHost host, PickerKind kind, IReadOnlyList<string> keys)
    {
        var items = Items(host, kind, keys);
        var apps = items.Select(i => i.App).ToList();
        if (apps.Count == 0) return false;
        var opts = kind switch
        {
            PickerKind.Full => new PickerOptions("Choose your apps",
                $"Every Arctolite app is built into {Brand.Name}. Pick the ones you want on Home, in search and in the dock — the rest stay out of the way, and you can add them any time in Settings › Application management.",
                kind, (n, total) => AppPickerRules.ContinueText(kind, n, total)),
            PickerKind.NewApps => new PickerOptions(apps.Count == 1 ? "A new Arctolite app" : $"{apps.Count} new Arctolite apps",
                apps.Count == 1 ? $"{Brand.Name} now includes {apps[0].Name}. Add it to Home?" : $"{Brand.Name} now includes these apps. Untick any you don't want on Home; you can change this any time in Settings.",
                kind, (n, total) => AppPickerRules.ContinueText(kind, n, total), FullScreen: apps.Count > 6),
            _ => new PickerOptions("Choose Arctolite apps",
                "Ticked apps appear on Home, in search and in the dock. Unticked apps are still built in: open them here with ↗.",
                kind, (n, _) => n == 1 ? "Show 1 app" : $"Show {n} apps", LaterText: "Cancel", Open: a => OpenBuiltIn(host, a)),
        };
        var ticked = await AppPickerSheet.Show(host, items, opts);
        if (ticked is null)
        {
            // Dismissing the "New apps" prompt counts as "not now"; the first-run picker can't be dismissed.
            if (kind == PickerKind.NewApps) ticked = new HashSet<string>();
            else return false;
        }
        Apply(host, apps.Select(a => a.Key).ToList(), ticked);
        int hiddenNow = apps.Count - ticked.Count;
        if (kind == PickerKind.NewApps && ticked.Count > 0) host.Toast(ticked.Count == 1 ? "Added 1 app to Home" : $"Added {ticked.Count} apps to Home");
        else if (kind == PickerKind.None) host.Toast(hiddenNow == 0 ? "Every Arctolite app is on Home and in search" : $"{ticked.Count} Arctolite apps shown, {hiddenNow} hidden");
        return true;
    }

    /// <summary>
    /// The picker's tiles for <paramref name="keys"/>: on first run and for new apps every one is ticked; reopened
    /// (<see cref="PickerKind.None"/>), ticked = has its Home shortcut now (one removed by hand shows unticked, so it
    /// isn't brought back).
    /// </summary>
    public static List<PickerItem> Items(ILauncherHost host, PickerKind kind, IReadOnlyList<string> keys)
    {
        var hidden = host.Vm.Data.Layout.HiddenApps;
        var entries = host.Vm.Data.User.CustomEntries;
        var apps = keys.Select(k => ArctoliteApps.All.FirstOrDefault(a => a.Key == k)).OfType<ArctoliteAppInfo>().ToList();
        bool Ticked(ArctoliteAppInfo a) => kind == PickerKind.None ? AppPickerRules.IsVisible(a.Key, hidden) && entries.Any(c => c.Id == a.ShortcutId) : AppPickerRules.DefaultTicked(a.Key, kind, hidden);
        return apps.Select(a => new PickerItem(a, Ticked(a), Note: kind == PickerKind.NewApps ? "New" : null)).ToList();
    }

    /// <summary>Saves an answer: ticked apps get their Home shortcut (back), unticked ones are hidden.</summary>
    public static void Apply(ILauncherHost host, IReadOnlyCollection<string> shown, IReadOnlyCollection<string> ticked) =>
        host.Vm.ApplyArctoliteChoice(shown, ticked, PinService.PinTarget);

    /// <summary>Opens a built-in app whether or not it's shown on Home.</summary>
    public static void OpenBuiltIn(ILauncherHost host, ArctoliteAppInfo app)
    {
        try
        {
            switch (app.Key)
            {
                case "files": host.OpenArctoliteFiles(null); break;
                case "player": host.OpenArctolitePlayer(null); break;
                case "photos": host.OpenArctolitePhotos(null); break;
                case "browser": host.OpenArctoliteBrowser(null); break;
                default: if (ArctoliteApps.Openers.TryGetValue(app.Key, out var open)) open(null); break;
            }
        }
        catch (Exception ex) { Log.Error(app.Name, ex); host.Toast($"{app.Name} couldn't be opened: {ex.Message}"); }
    }
}
