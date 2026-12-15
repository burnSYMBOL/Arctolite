using System.ComponentModel;
using System.Runtime.CompilerServices;
using Arctolite.Core.Layout;
using Arctolite.Core.Models;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.Services.AppManager;
using Arctolite.Services.Discovery;

namespace Arctolite.ViewModels;

/// <summary>
/// Home-screen state and commands (MVVM view-model). Views render from it and call its commands; it owns the
/// layout engine, undo/redo history, edit mode and usage tracking, and persists through <see cref="DataService"/>.
/// </summary>
public sealed class LauncherViewModel : INotifyPropertyChanged
{
    public DataService Data { get; }
    public AppLibrary Library { get; }
    public IconService Icons { get; }
    public LaunchService Launcher { get; }
    public LayoutHistory History { get; } = new();

    public LayoutEngine Engine { get; private set; }
    public bool IsPortrait { get; private set; }
    bool _editing;
    int _currentPage;

    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>The layout changed; <c>animate</c> says whether tiles should glide to their new places.</summary>
    public event Action<bool>? LayoutChanged;
    public event Action<string, string?, Action?>? Toast;

    public LauncherViewModel(DataService data, AppLibrary library, IconService icons, LaunchService launcher)
    {
        Data = data; Library = library; Icons = icons; Launcher = launcher;
        Engine = new LayoutEngine(CurrentDoc(), 28, Settings.Layout.AutoAlign);
        Library.Changed += () =>
        {
            if (SyncWithLibrary()) LayoutChanged?.Invoke(true);
            else LayoutChanged?.Invoke(false);
        };
    }

    AppSettings Settings => Data.Settings;

    public bool Editing
    {
        get => _editing;
        set
        {
            if (_editing == value) return;
            _editing = value;
            if (!value)
            {
                if (Settings.Layout.CleanupEmptyPages) { Engine.RemoveEmptyPages(); CurrentPage = Math.Min(CurrentPage, Engine.PageCount - 1); }
                Engine.Normalize();
                SaveLayout();
                LayoutChanged?.Invoke(true);
            }
            OnChanged();
        }
    }

    public int CurrentPage
    {
        get => _currentPage;
        set { var v = Math.Clamp(value, 0, Math.Max(0, Engine.PageCount - 1)); if (_currentPage == v) return; _currentPage = v; OnChanged(); }
    }

    void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    LayoutDoc CurrentDoc()
    {
        var store = Data.Layout;
        if (IsPortrait && Settings.Layout.SeparatePortraitLayout)
            return store.Portrait ??= store.Landscape.DeepClone();
        return store.Landscape;
    }

    /// <summary>Called whenever the page size or grid settings change.</summary>
    public void ConfigureGrid(bool portrait, int capacity)
    {
        bool docChanged = portrait != IsPortrait;
        IsPortrait = portrait;
        var doc = CurrentDoc();
        if (!ReferenceEquals(doc, Engine.Doc) || docChanged)
        {
            Engine = new LayoutEngine(doc, capacity, Settings.Layout.AutoAlign);
            History.Clear();
        }
        Engine.AutoAlign = Settings.Layout.AutoAlign;
        Engine.SetCapacity(capacity);
        Engine.Normalize();
        SyncWithLibrary();
        CurrentPage = Math.Min(CurrentPage, Engine.PageCount - 1);
    }

    public bool SyncWithLibrary()
    {
        if (Library.Count == 0) return false; // first scan not finished yet: don't wipe the layout
        SyncDock();
        bool changed = Engine.Sync(Library.KeepAppIds().ToList(), Library.HomeAppIds().ToList());
        changed |= ApplyArctoliteHome();
        if (Settings.Layout.HomeMode == HomeContents.Manual)
        {
            // In "only apps I add" mode the layout is the source of truth: an add request is consumed once placed,
            // so undoing an add (or removing the tile) doesn't bring the app back.
            // With a separate portrait layout, an add is only consumed once it's in both orientations.
            var store = Data.Layout;
            HashSet<string>? other = null;
            if (Settings.Layout.SeparatePortraitLayout && store.Portrait is not null)
                other = new HashSet<string>((IsPortrait ? store.Landscape : store.Portrait).AllAppIds(), StringComparer.OrdinalIgnoreCase);
            bool consumed = false;
            foreach (var id in Engine.Doc.AllAppIds())
                if ((other is null || other.Contains(id)) && Data.User.Find(id) is { AddedToHome: true } o) { o.AddedToHome = false; consumed = true; }
            if (consumed) Data.UserUpdated();
        }
        if (changed) SaveLayout();
        return changed;
    }

    /// <summary>
    /// The layout and user data were replaced under it (the tutorial put Home back): the next rebuild picks up the
    /// restored layout (ConfigureGrid sees a new document), names and icons are re-read, and undo starts afresh.
    /// </summary>
    public void DataReplaced(IEnumerable<string> iconsChanged)
    {
        foreach (var id in iconsChanged) Icons.Invalidate(id);
        History.Clear();
        Library.RefreshFromUserData();
        LayoutChanged?.Invoke(false);
        DockChanged?.Invoke();
        OnChanged(nameof(CanUndo));
    }

    public void SaveLayout()
    {
        if (IsPortrait && Settings.Layout.SeparatePortraitLayout) Data.Layout.Portrait = Engine.Doc;
        else Data.Layout.Landscape = Engine.Doc;
        Data.LayoutUpdated();
    }

    /// <summary>Applies a layout edit with undo support.</summary>
    public void Mutate(Func<LayoutEngine, bool> edit, bool animate = true, HistoryEffect? effect = null)
    {
        var before = Engine.Doc.DeepClone();
        if (!edit(Engine)) return;
        History.Record(before, effect);
        SaveLayout();
        LayoutChanged?.Invoke(animate);
        OnChanged(nameof(CanUndo));
    }

    /// <summary>Records a snapshot taken before a multi-step interaction (such as a drag) once it finished.</summary>
    public void Commit(LayoutDoc before)
    {
        History.Record(before);
        SaveLayout();
        OnChanged(nameof(CanUndo));
    }

    public bool CanUndo => History.CanUndo;
    public bool CanRedo => History.CanRedo;

    public void Undo()
    {
        var d = History.Undo(Engine.Doc, out var fx);
        if (d is null) return;
        fx?.Undo();
        Engine.Replace(d);
        SaveLayout();
        CurrentPage = Math.Min(CurrentPage, Engine.PageCount - 1);
        LayoutChanged?.Invoke(true);
    }

    public void Redo()
    {
        var d = History.Redo(Engine.Doc, out var fx);
        if (d is null) return;
        fx?.Redo();
        Engine.Replace(d);
        SaveLayout();
        CurrentPage = Math.Min(CurrentPage, Engine.PageCount - 1);
        LayoutChanged?.Invoke(true);
    }

    /// <summary>Fills every empty space on Home (icons keep their order). Undo is offered.</summary>
    /// <param name="before">The layout to go back to on Undo (default: as it is now).</param>
    /// <param name="message">Toast text (null: no toast, for automatic packing after a grid change).</param>
    public void FillGaps(LayoutDoc? before = null, string? message = "Empty spaces filled", Action? undoExtra = null)
    {
        before ??= Engine.Doc.DeepClone();
        var order = string.Join("|", Engine.Doc.Pages.Select(p => string.Join(",", p.Tiles.OrderBy(t => t.Slot).Select(t => t.Id))));
        Engine.Pack();
        var after = string.Join("|", Engine.Doc.Pages.Select(p => string.Join(",", p.Tiles.OrderBy(t => t.Slot).Select(t => t.Id))));
        if (order == after && undoExtra is null) { if (message is not null) Toast?.Invoke("Every page is already full", null, null); return; }
        History.Record(before);
        SaveLayout();
        CurrentPage = Math.Min(CurrentPage, Engine.PageCount - 1);
        LayoutChanged?.Invoke(true);
        OnChanged(nameof(CanUndo));
        if (message is null) return;
        var snapshot = before;
        Toast?.Invoke(message, "Undo", () =>
        {
            undoExtra?.Invoke();
            Engine.Replace(snapshot.DeepClone());
            SaveLayout();
            CurrentPage = Math.Min(CurrentPage, Engine.PageCount - 1);
            LayoutChanged?.Invoke(true);
        });
    }

    public void Sort(SortMode mode)
    {
        if (mode == SortMode.Manual) return;
        Mutate(e =>
        {
            var ordered = LayoutSorter.Sort(e.AllTilesInOrder(), mode, id =>
            {
                var app = Library.Get(id);
                var o = Data.User.Find(id);
                return new SortInfo(app is null ? id : Library.DisplayName(app), app is null ? "Other" : Library.CategoryOf(app),
                    app?.InstalledAt ?? o?.FirstSeen, o?.LastLaunched, o?.LaunchCount ?? 0);
            });
            e.ApplyOrder(ordered);
            return true;
        });
        Settings.Advanced.LastSort = mode;
        Data.SettingsUpdated();
        CurrentPage = 0;
    }

    // ───────── app actions ─────────

    public LaunchResult Launch(string appId, bool admin = false)
    {
        var app = Library.Get(appId);
        if (app is null) return new LaunchResult(false, "This app is no longer installed.");
        var r = Launcher.Launch(app, admin);
        if (r.Ok && Settings.Search.TrackUsage)
        {
            var o = Data.User.Get(appId);
            o.LaunchCount++;
            o.LastLaunched = DateTime.Now;
            Data.UserUpdated();
        }
        return r;
    }

    /// <summary>Counts a launch that didn't go through <see cref="Launch"/> (the built-in Arctolite Browser).</summary>
    public void RecordLaunch(string appId)
    {
        if (!Settings.Search.TrackUsage) return;
        var o = Data.User.Get(appId);
        o.LaunchCount++;
        o.LastLaunched = DateTime.Now;
        Data.UserUpdated();
    }

    public void Rename(string appId, string? name)
    {
        var o = Data.User.Get(appId);
        o.CustomName = string.IsNullOrWhiteSpace(name) || name.Trim() == Library.Get(appId)?.Name ? null : name.Trim();
        Data.UserUpdated();
        Library.RebuildSearch();
        LayoutChanged?.Invoke(false);
    }

    /// <summary>Sets (or with null, resets) an app's own icon. <paramref name="asIs"/>: show it exactly as drawn (no shape); null keeps the current choice.</summary>
    public void SetCustomIcon(string appId, string? path, bool? asIs = null)
    {
        var o = Data.User.Get(appId);
        o.CustomIconPath = path;
        o.CustomIconAsIs = path is not null && (asIs ?? o.CustomIconAsIs);
        Icons.Invalidate(appId);
        Data.UserUpdated();
        LayoutChanged?.Invoke(false);
        DockChanged?.Invoke(); // the dock redraws its icons (and their plates) too
    }

    public void ToggleFavorite(string appId)
    {
        var o = Data.User.Get(appId);
        o.Favorite = !o.Favorite;
        Data.UserUpdated();
        Library.RebuildSearch();
        Toast?.Invoke(o.Favorite ? "Added to favorites" : "Removed from favorites", null, null);
    }

    public void Hide(string appId)
    {
        var before = Engine.Doc.DeepClone();
        var o = Data.User.Get(appId);
        o.Hidden = true;
        Data.UserUpdated();
        Engine.RemoveAppEverywhere(appId);
        Engine.Normalize();
        History.Record(before);
        SaveLayout();
        Library.RebuildSearch();
        LayoutChanged?.Invoke(true);
        Toast?.Invoke($"{Library.DisplayName(appId)} is hidden", "Undo", () => Unhide(appId, before));
    }

    void Unhide(string appId, LayoutDoc? restore)
    {
        Data.User.Get(appId).Hidden = false;
        Data.UserUpdated();
        if (restore is not null) Engine.Replace(restore);
        else Engine.PlaceApp(appId);
        SaveLayout();
        Library.RebuildSearch();
        LayoutChanged?.Invoke(true);
    }

    public void Unhide(string appId) => Unhide(appId, null);

    /// <summary>Removes the icon from the home screen. Discovered apps stay searchable; custom shortcuts are deleted.</summary>
    public void RemoveFromHome(string appId)
    {
        var app = Library.Get(appId);
        if (app is null) return;
        var before = Engine.Doc.DeepClone();
        Engine.RemoveAppEverywhere(appId);
        Engine.Normalize();
        History.Record(before);
        if (app.IsCustom)
        {
            var entry = Data.User.CustomEntries.FirstOrDefault(c => c.Id == appId);
            Data.User.CustomEntries.RemoveAll(c => c.Id == appId);
            Data.UserUpdated();
            SaveLayout();
            Library.RefreshFromUserData();
            Toast?.Invoke($"Shortcut \"{app.Name}\" removed", "Undo", () =>
            {
                if (entry is not null) Data.User.CustomEntries.Add(entry);
                Data.UserUpdated();
                Library.RefreshFromUserData();
                Engine.Replace(before);
                SaveLayout();
                LayoutChanged?.Invoke(true);
            });
        }
        else
        {
            var o = Data.User.Get(appId);
            o.RemovedFromHome = true;
            o.AddedToHome = false;
            Data.UserUpdated();
            SaveLayout();
            Toast?.Invoke($"Removed from Home. {Library.DisplayName(app)} is still in search.", "Undo", () =>
            {
                o.RemovedFromHome = false;
                Data.UserUpdated();
                Engine.Replace(before);
                SaveLayout();
                LayoutChanged?.Invoke(true);
            });
        }
        LayoutChanged?.Invoke(true);
    }

    record struct Flags(bool Removed, bool Hidden, bool Added);

    Dictionary<string, Flags> SnapshotFlags(IEnumerable<string>? ids = null) =>
        (ids ?? Data.User.Apps.Keys.ToList()).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(id => id, id => Data.User.Find(id) is { } o ? new Flags(o.RemovedFromHome, o.Hidden, o.AddedToHome) : default, StringComparer.OrdinalIgnoreCase);

    void RestoreFlags(Dictionary<string, Flags> flags)
    {
        foreach (var (id, f) in flags)
        {
            var o = Data.User.Get(id);
            o.RemovedFromHome = f.Removed; o.Hidden = f.Hidden; o.AddedToHome = f.Added;
        }
        Data.UserUpdated();
        Library.RebuildSearch();
    }

    public void AddToHome(string appId) => AddManyToHome(new[] { appId });

    public bool IsOnHome(string appId) => Engine.FindApp(appId) is not null;

    /// <summary>Home holds a discovered app (not a shortcut you added or an Arctolite app's tile).</summary>
    public bool HomeHasDiscoveredApps() => Engine.Doc.AllAppIds().Any(id => Library.Get(id) is { IsCustom: false });

    /// <summary>Adds apps (one undo step, one toast). Fills the current page first, then later pages.</summary>
    public void AddManyToHome(IReadOnlyList<string> appIds)
    {
        if (appIds.Count == 0) return;
        var before = SnapshotFlags(appIds);
        foreach (var id in appIds) { var o = Data.User.Get(id); o.RemovedFromHome = false; o.Hidden = false; o.AddedToHome = true; }
        var after = SnapshotFlags(appIds);
        Data.UserUpdated();
        var fx = new HistoryEffect(() => RestoreFlags(before), () => RestoreFlags(after));
        int firstPage = -1;
        bool placed = false;
        Mutate(e =>
        {
            foreach (var id in appIds)
            {
                if (e.FindApp(id) is not null) continue;
                int page = Math.Clamp(CurrentPage, 0, e.PageCount - 1);
                var tile = e.Page(page).Tiles.Count < e.Capacity ? e.PlaceApp(id, page, e.Capacity - 1) : e.PlaceApp(id);
                placed = true;
                if (firstPage < 0 && e.FindTile(tile.Id) is { } hit) firstPage = hit.Page;
            }
            if (placed) e.Normalize();
            return placed;
        }, effect: fx);
        Library.RebuildSearch();
        if (!placed) { LayoutChanged?.Invoke(true); return; }
        if (firstPage >= 0) CurrentPage = firstPage;
        var label = appIds.Count == 1 ? Library.DisplayName(appIds[0]) : $"{appIds.Count} apps";
        Toast?.Invoke($"Added {label} to Home", "Undo", () => { if (ReferenceEquals(History.TopEffect, fx)) Undo(); });
    }

    /// <summary>
    /// Starts the home screen over: <paramref name="blank"/> = empty (you add apps yourself),
    /// otherwise every app, alphabetically. Undo (toast or edit bar) restores the old layout, mode and app choices.
    /// </summary>
    /// <param name="sourcesBefore">The Home sources before the caller changed them (so Undo puts them back).</param>
    public void ResetHome(bool blank, List<string>? sourcesBefore = null, bool sourcesChanged = false)
    {
        var oldSources = sourcesChanged ? sourcesBefore?.ToList() : Settings.Layout.HomeSources?.ToList();
        var newSources = Settings.Layout.HomeSources?.ToList();
        var store = Data.Layout;
        bool separate = Settings.Layout.SeparatePortraitLayout;
        var before = Engine.Doc.DeepClone();
        var oldMode = Settings.Layout.HomeMode;
        var oldFlags = SnapshotFlags();
        var otherBefore = separate ? (IsPortrait ? store.Landscape.DeepClone() : store.Portrait?.DeepClone()) : null;
        foreach (var o in Data.User.Apps.Values) { o.AddedToHome = false; o.RemovedFromHome = false; }
        var newMode = blank ? HomeContents.Manual : HomeContents.AllApps;
        Settings.Layout.HomeMode = newMode;
        var newFlags = SnapshotFlags();
        // The other orientation starts over too (rebuilt the next time the screen rotates).
        if (separate) { if (IsPortrait) store.Landscape = new LayoutDoc(); else store.Portrait = null; }
        Data.UserUpdated();
        Data.SettingsUpdated();
        var fx = new HistoryEffect(
            () =>
            {
                RestoreFlags(oldFlags);
                Settings.Layout.HomeSources = oldSources?.ToList();
                if (separate) { if (IsPortrait) store.Landscape = otherBefore ?? new LayoutDoc(); else store.Portrait = otherBefore; }
                if (Settings.Layout.HomeMode != oldMode) { Settings.Layout.HomeMode = oldMode; Data.SettingsUpdated(); }
            },
            () =>
            {
                RestoreFlags(newFlags);
                Settings.Layout.HomeSources = newSources?.ToList();
                if (separate) { if (IsPortrait) store.Landscape = new LayoutDoc(); else store.Portrait = null; }
                if (Settings.Layout.HomeMode != newMode) { Settings.Layout.HomeMode = newMode; Data.SettingsUpdated(); }
            });
        Engine.Replace(new LayoutDoc());
        SyncWithLibrary();
        Engine.Normalize();
        History.Record(before, fx);
        SaveLayout();
        CurrentPage = 0;
        LayoutChanged?.Invoke(true);
        OnChanged(nameof(CanUndo));
        Toast?.Invoke(blank ? "Home screen cleared. Tap + to add apps." : $"Home screen rebuilt with all {Library.HomeAppIds().Count()} apps", "Undo",
            () => { if (ReferenceEquals(History.TopEffect, fx)) Undo(); });
    }

    /// <summary>Switches between "all apps" and "only apps I add" without losing what's on Home now.</summary>
    public void SetHomeMode(HomeContents mode)
    {
        if (Settings.Layout.HomeMode == mode) return;
        Settings.Layout.HomeMode = mode;
        Data.UserUpdated();
        Data.SettingsUpdated();
        if (SyncWithLibrary()) LayoutChanged?.Invoke(true);
    }

    public AppEntry AddCustom(AppEntry entry, int page = -1)
    {
        entry.Id = string.IsNullOrEmpty(entry.Id) || !entry.Id.StartsWith("custom:") ? "custom:" + Guid.NewGuid().ToString("N") : entry.Id;
        entry.IsCustom = true;
        entry.Source = "Custom";
        Data.User.CustomEntries.RemoveAll(c => c.Id == entry.Id);
        Data.User.CustomEntries.Add(entry);
        Data.UserUpdated();
        Library.RefreshFromUserData();
        if (Engine.FindApp(entry.Id) is null)
            Mutate(e => { e.PlaceApp(entry.Id, page, page >= 0 ? e.Capacity - 1 : -1); return true; });
        if (ApplyArctoliteHome()) { SaveLayout(); LayoutChanged?.Invoke(true); } // an Arctolite tile takes its alphabetical place on page 1
        Icons.Invalidate(entry.Id);
        return entry;
    }

    public void Duplicate(string appId)
    {
        var app = Library.Get(appId);
        if (app is null) return;
        var copy = app.Clone();
        copy.Id = "custom:" + Guid.NewGuid().ToString("N");
        copy.Name = Library.DisplayName(app) + " (copy)";
        copy.LibraryOnly = false;
        var hit = Engine.FindApp(appId);
        AddCustom(copy);
        if (hit is not null && Engine.FindApp(copy.Id) is { } c && !hit.Value.Tile.IsFolder)
            Mutate(e => e.MoveTile(c.Tile.Id, hit.Value.Page, hit.Value.Tile.Slot + 1));
    }

    public void RecordSearch(string query)
    {
        if (!Settings.Search.KeepHistory || string.IsNullOrWhiteSpace(query)) return;
        var list = Data.User.RecentSearches;
        list.RemoveAll(q => string.Equals(q, query, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, query.Trim());
        if (list.Count > 10) list.RemoveRange(10, list.Count - 10);
        Data.UserUpdated();
    }

    public void ShowToast(string message, string? action = null, Action? callback = null) => Toast?.Invoke(message, action, callback);

    // ───────────────────────────── dock ─────────────────────────────

    public IReadOnlyList<string> Dock => Data.Layout.Dock;
    public event Action? DockChanged;
    public bool IsInDock(string appId) => Data.Layout.Dock.Contains(appId, StringComparer.OrdinalIgnoreCase);
    public const int DockMax = 40;

    /// <summary>Drops uninstalled/hidden apps from the dock and fills it with starter apps the first time.</summary>
    void SyncDock()
    {
        var dock = Data.Layout.Dock;
        int before = dock.Count;
        // Folder stacks stay even if their folder is briefly unavailable (USB drive, offline share): no disk access here.
        dock.RemoveAll(id => !IsStack(id) && (Library.Get(id) is null || Library.IsHidden(id)));
        bool changed = dock.Count != before;
        if (!Data.Layout.DockStacksSeeded)
        {
            Data.Layout.DockStacksSeeded = true;
            if (ExplorerLocations.Downloads is { } dl && Directory.Exists(dl) && !dock.Any(IsStack)) dock.Add(StackId(dl));
            changed = true;
        }
        var store = Data.Layout;
        store.DockAutoAdded ??= new();
        bool wasSeeded = store.DockSeeded;
        if (!store.DockSeeded)
        {
            store.DockSeeded = true;
            foreach (var id in StarterDockApps())
                if (!dock.Contains(id, StringComparer.OrdinalIgnoreCase) && dock.Count < 7)
                {
                    dock.Add(id);
                    if (!IsCustomDockItem(id)) store.DockAutoAdded.Add(id);
                }
            changed = true;
        }
        // The Home choice holds for the dock too: with "only apps I add", starter apps (browsers, Mail…) put there
        // before the choice was made come out again (often the first scan finished while the intro was showing).
        // Apps you added to the dock yourself stay.
        var drop = DockSeeding.AutoAddedToRemove(Settings.Layout, dock, store.DockAutoAdded, IsCustomDockItem, OnHome);
        if (!store.DockAdmissionMigrated)
        {
            // Once (3.8): docks filled before the starter apps were recorded.
            store.DockAdmissionMigrated = true;
            if (wasSeeded && store.DockAutoAdded.Count == 0)
                drop.AddRange(DockSeeding.LegacyAutoSeeded(Settings.Layout, dock, id => IsCustomDockItem(id) ? null : Library.DisplayName(id), OnHome,
                    id => Data.User.Find(id)?.Favorite == true));
            changed = true;
        }
        if (drop.Count > 0)
        {
            dock.RemoveAll(id => drop.Contains(id, StringComparer.OrdinalIgnoreCase));
            store.DockAutoAdded.RemoveAll(id => drop.Contains(id, StringComparer.OrdinalIgnoreCase));
            Log.Note($"Dock: {drop.Count} starter app(s) removed (Home is \"only apps I add\")");
            changed = true;
        }
        if (changed) { Data.LayoutUpdated(); DockChanged?.Invoke(); }
    }

    bool OnHome(string appId) => Engine.FindApp(appId) is not null;

    /// <summary>Arctolite's own apps, custom shortcuts and folder stacks: never part of the starter-app rules.</summary>
    bool IsCustomDockItem(string id) => IsStack(id) || id.StartsWith("custom:", StringComparison.OrdinalIgnoreCase) || Library.Get(id)?.IsCustom == true;

    IEnumerable<string> StarterDockApps()
    {
        // Only what the Home choice allows: in "only apps I add" mode no discovered apps at all.
        var home = new HashSet<string>(Library.HomeAppIds(), StringComparer.OrdinalIgnoreCase);
        var apps = Library.SearchableApps().Where(a => DockSeeding.MaySeed(Settings.Layout, IsCustomDockItem(a.Id), home.Contains(a.Id))).ToList();
        foreach (var a in apps.Where(a => Data.User.Find(a.Id)?.Favorite == true).Take(4)) yield return a.Id;
        foreach (var a in apps.Select(a => (a, o: Data.User.Find(a.Id))).Where(x => x.o?.LaunchCount > 0).OrderByDescending(x => x.o!.LaunchCount).Take(4)) yield return a.a.Id;
        foreach (var name in DockSeeding.WellKnown)
            if (apps.FirstOrDefault(a => string.Equals(Library.DisplayName(a), name, StringComparison.OrdinalIgnoreCase)) is { } hit) yield return hit.Id;
    }

    // Folder stacks live in the dock list as "stack:<path>".
    public static bool IsStack(string id) => id.StartsWith("stack:", StringComparison.OrdinalIgnoreCase);
    public static string StackPath(string id) => id[6..];
    public static string StackId(string path) => "stack:" + Path.TrimEndingDirectorySeparator(path); // keeps "C:\\" intact

    public void AddDockStack(string path)
    {
        if (!Directory.Exists(path)) { Toast?.Invoke("That folder can't be found.", null, null); return; }
        var id = StackId(path);
        if (IsInDock(id)) { Toast?.Invoke("That folder is already in the dock", null, null); return; }
        AddToDock(id);
    }

    /// <summary>The last few apps you opened that aren't already in the dock (for the dock's recent section).</summary>
    public List<string> RecentDockApps(int count = 3) => Data.User.Apps
        .Where(kv => kv.Value.LastLaunched is not null && !kv.Value.Hidden && !IsInDock(kv.Key) && Library.Get(kv.Key) is not null)
        .OrderByDescending(kv => kv.Value.LastLaunched).Take(count).Select(kv => kv.Key).ToList();

    public const string BrowserShortcutId = "custom:glassbrowser";

    /// <summary>
    /// The Arctolite apps chosen in "Choose your apps" get a shortcut on Home (Arctolite Browser also goes in the dock);
    /// each opens the app built into this exe. Later starts only keep their targets pointing at this copy of the app:
    /// one you removed stays removed. An app added by an update waits for the "New apps" picker instead of appearing
    /// by itself, and an unticked app has no shortcut at all.
    /// </summary>
    public void EnsureArctoliteShortcuts(string exe)
    {
        var store = Data.Layout;
        var seeded = store.SeededApps;
        if (store.BrowserSeeded && !seeded.Contains("browser")) seeded.Add("browser");
        bool layoutChanged = AppPickerRules.Migrate(store.OfferedApps, seeded, ArctoliteApps.All.Select(a => a.Key));
        bool removed = false;
        _addingArctoliteTiles++;
        try
        {
            foreach (var app in ArctoliteApps.All)
            {
                var existing = Data.User.CustomEntries.FirstOrDefault(c => c.Id == app.ShortcutId);
                if (!AppPickerRules.IsVisible(app.Key, store.HiddenApps))
                {
                    if (existing is not null || IsInDock(app.ShortcutId)) { RemoveArctoliteShortcut(app); removed = true; }
                    continue;
                }
                string? icon = null;
                try { icon = AppHost.IconFile(app); } catch { }
                icon ??= existing?.IconSource; // a failed icon write never takes the icon away
                // A rename to the old "A-Files" (copied from the tile up to 3.3) goes with it: the tile is just "Files" now.
                if (Data.User.Find(app.ShortcutId) is { CustomName: { } cn } o && string.Equals(cn, app.OldLabel, StringComparison.Ordinal))
                {
                    o.CustomName = null;
                    Data.UserUpdated();
                    removed = true;
                }
                if (existing is not null && (existing.Target != exe || existing.IconSource != icon || existing.Arguments != app.Arg || existing.Name != app.ShortLabel))
                {
                    if (existing.Name != app.ShortLabel) removed = true; // renamed ("A-Player" became "Player" in 3.4): search and tiles refresh below
                    existing.Target = exe; existing.ExecutablePath = exe; existing.IconSource = icon; existing.Arguments = app.Arg; existing.Name = app.ShortLabel;
                    Data.UserUpdated();
                    Icons.Invalidate(app.ShortcutId);
                }
                if (!AppPickerRules.ShouldSeed(app.Key, store.OfferedApps, store.HiddenApps, seeded)) continue;
                seeded.Add(app.Key);
                layoutChanged = true;
                if (existing is null) AddArctoliteShortcut(app, exe, icon);
            }
            if (SyncEdgesExtras(exe)) layoutChanged = true;
        }
        finally { _addingArctoliteTiles--; }
        if (ApplyArctoliteHome()) { removed = true; layoutChanged = true; }
        if (removed) { SaveLayout(); Library.RefreshFromUserData(); LayoutChanged?.Invoke(true); }
        if (!layoutChanged && !removed) return;
        store.BrowserSeeded = true;
        Data.LayoutUpdated();
        DockChanged?.Invoke();
    }

    void AddArctoliteShortcut(ArctoliteAppInfo app, string target, string? icon, string? args = null)
    {
        AddCustom(new AppEntry { Id = app.ShortcutId, Name = app.ShortLabel, Kind = EntryKind.Executable, Target = target, ExecutablePath = target, Arguments = args ?? app.Arg, IconSource = icon, Category = app.Category });
        if (app.Key == "browser")
        {
            var dock = Data.Layout.Dock;
            if (!dock.Contains(app.ShortcutId) && dock.Count < DockMax) { int firstStack = dock.FindIndex(IsStack); dock.Insert(firstStack < 0 ? dock.Count : firstStack, app.ShortcutId); }
        }
    }

    /// <summary>Takes an Arctolite app's shortcut off Home, out of search and out of the dock (no toast).</summary>
    void RemoveArctoliteShortcut(ArctoliteAppInfo app) => RemoveArctoliteTile(app.ShortcutId);

    void RemoveArctoliteTile(string id)
    {
        Engine.RemoveAppEverywhere(id);
        Engine.Normalize();
        // Shown again later: it takes its alphabetical place on page 1 again.
        ArctoliteHome.Forget(Data.Layout.Landscape, id);
        if (Data.Layout.Portrait is { } portrait) ArctoliteHome.Forget(portrait, id);
        Data.User.CustomEntries.RemoveAll(c => c.Id == id);
        Data.Layout.Dock.RemoveAll(d => string.Equals(d, id, StringComparison.OrdinalIgnoreCase));
        Data.UserUpdated();
        Icons.Invalidate(id);
    }

    /// <summary>Arctolite tiles are being added several at once (they take their places on page 1 after the last one).</summary>
    int _addingArctoliteTiles;

    /// <summary>
    /// Arctolite Center and the Assist switch get Home tiles (Center, Assist) while Arctolite Edges is shown,
    /// once each (removing one by hand sticks); unticking Edges takes them away too. Returns true when anything changed.
    /// </summary>
    bool SyncEdgesExtras(string exe)
    {
        var store = Data.Layout;
        var edges = ArctoliteApps.Get("edges");
        bool edgesOn = Data.User.CustomEntries.Any(c => c.Id == edges.ShortcutId);
        bool changed = false;
        foreach (var x in ArctoliteApps.Extras)
        {
            var existing = Data.User.CustomEntries.FirstOrDefault(c => c.Id == x.Id);
            if (!edgesOn)
            {
                if (existing is not null || IsInDock(x.Id)) { RemoveArctoliteTile(x.Id); changed = true; }
                if (store.SeededApps.Remove(x.Key)) changed = true; // Edges shown again: they come back with it
                continue;
            }
            string? icon = null;
            try { icon = AppHost.IconFile(edges); } catch { }
            icon ??= existing?.IconSource;
            if (existing is not null)
            {
                if (existing.Target != exe || existing.Arguments != x.Arg || existing.Name != x.Label || existing.IconSource != icon)
                {
                    bool renamed = existing.Name != x.Label; // "A-Center" became "Center" in 3.4
                    existing.Target = exe; existing.ExecutablePath = exe; existing.Arguments = x.Arg; existing.Name = x.Label; existing.IconSource = icon;
                    Data.UserUpdated();
                    Icons.Invalidate(x.Id);
                    if (renamed) { Library.RefreshFromUserData(); changed = true; }
                }
                continue;
            }
            if (store.SeededApps.Contains(x.Key)) continue;
            store.SeededApps.Add(x.Key);
            AddCustom(new AppEntry { Id = x.Id, Name = x.Label, Kind = EntryKind.Executable, Target = exe, ExecutablePath = exe, Arguments = x.Arg, IconSource = icon, Category = "Utilities" });
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// The Arctolite tiles on Home sit at the start of page 1 in alphabetical order (see <see cref="ArctoliteHome"/>):
    /// all of them once (dissolving the folders older versions made), then each newly added one. True when the layout changed.
    /// </summary>
    public bool ApplyArctoliteHome()
    {
        if (_addingArctoliteTiles > 0) return false; // several at once: placed together when they're all there
        var apps = new List<ArctoliteHomeApp>();
        foreach (var a in ArctoliteApps.All)
            if (Library.Get(a.ShortcutId) is not null) apps.Add(new ArctoliteHomeApp(a.ShortcutId, a.Key, Current(Library.DisplayName(a.ShortcutId), a.OldLabel, a.ShortLabel)));
        foreach (var x in ArctoliteApps.Extras)
            if (Library.Get(x.Id) is not null) apps.Add(new ArctoliteHomeApp(x.Id, x.Key, Current(Library.DisplayName(x.Id), "A-" + x.Label, x.Label)));
        return ArctoliteHome.Apply(Engine, apps);
        // The name it's sorted by: yours if you renamed it, never the pre-3.4 "A-Files" (not renamed yet on this start).
        static string Current(string shown, string old, string label) => string.Equals(shown, old, StringComparison.Ordinal) ? label : shown;
    }

    /// <summary>Which "Choose your apps" picker is due (after bringing an older layout's choices along).</summary>
    public (PickerKind kind, List<string> keys) ArctolitePickerPending()
    {
        var store = Data.Layout;
        if (store.BrowserSeeded && !store.SeededApps.Contains("browser")) store.SeededApps.Add("browser");
        if (AppPickerRules.Migrate(store.OfferedApps, store.SeededApps, ArctoliteApps.All.Select(a => a.Key))) Data.LayoutUpdated();
        return AppPickerRules.Pending(ArctoliteApps.All.Select(a => a.Key), store.OfferedApps);
    }

    /// <summary>
    /// Saves a "Choose your apps" answer: ticked apps get their Home shortcut (back), unticked ones lose their tile,
    /// search entry and dock spot. Apps not on the picker are left alone.
    /// </summary>
    public void ApplyArctoliteChoice(IReadOnlyCollection<string> shown, IReadOnlyCollection<string> ticked, string exe)
    {
        var store = Data.Layout;
        AppPickerRules.Apply(shown, ticked, store.OfferedApps, store.HiddenApps);
        var on = ticked.ToHashSet(StringComparer.OrdinalIgnoreCase);
        int added = 0;
        _addingArctoliteTiles++;
        try
        {
            foreach (var key in shown)
            {
                var app = ArctoliteApps.All.FirstOrDefault(a => a.Key == key);
                if (app is null) continue;
                bool has = Data.User.CustomEntries.Any(c => c.Id == app.ShortcutId);
                if (on.Contains(key))
                {
                    if (!store.SeededApps.Contains(key)) store.SeededApps.Add(key);
                    if (has) continue;
                    string? icon = null;
                    try { icon = AppHost.IconFile(app); } catch { }
                    AddArctoliteShortcut(app, exe, icon);
                    added++;
                }
                else if (has || IsInDock(app.ShortcutId)) RemoveArctoliteShortcut(app);
            }
            SyncEdgesExtras(exe);
        }
        finally { _addingArctoliteTiles--; }
        ApplyArctoliteHome();
        store.BrowserSeeded = true;
        SaveLayout();
        Data.LayoutUpdated();
        Library.RefreshFromUserData();
        LayoutChanged?.Invoke(true);
        DockChanged?.Invoke();
        Log.Note($"Choose your apps: {on.Count} of {shown.Count} shown ({added} added)");
    }

    public void AddToDock(string appId, int index = -1)
    {
        var dock = Data.Layout.Dock;
        int old = dock.FindIndex(d => string.Equals(d, appId, StringComparison.OrdinalIgnoreCase));
        if (old >= 0) { dock.RemoveAt(old); if (index > old) index--; }
        else if (dock.Count >= DockMax) { Toast?.Invoke($"The dock holds up to {DockMax} apps. Remove one first.", null, null); return; }
        if (index < 0 || index > dock.Count) dock.Add(appId); else dock.Insert(index, appId);
        if (old < 0) (Data.Layout.DockAutoAdded ??= new()).RemoveAll(d => string.Equals(d, appId, StringComparison.OrdinalIgnoreCase)); // yours now
        Data.LayoutUpdated();
        DockChanged?.Invoke();
        if (old < 0) Toast?.Invoke($"{DockName(appId)} added to the dock", null, null);
    }

    public void RemoveFromDock(string appId)
    {
        var dock = Data.Layout.Dock;
        int i = dock.FindIndex(d => string.Equals(d, appId, StringComparison.OrdinalIgnoreCase));
        if (i < 0) return;
        dock.RemoveAt(i);
        Data.LayoutUpdated();
        DockChanged?.Invoke();
        Toast?.Invoke($"{DockName(appId)} removed from the dock", "Undo", () => { if (!IsInDock(appId)) { dock.Insert(Math.Min(i, dock.Count), appId); Data.LayoutUpdated(); DockChanged?.Invoke(); } });
    }

    /// <summary>Applies a new order for the apps the dock shows; anything it couldn't show keeps its place at the end.</summary>
    public void ReorderDock(IReadOnlyList<string> visibleOrder)
    {
        var dock = Data.Layout.Dock;
        var rest = dock.Where(d => !visibleOrder.Contains(d, StringComparer.OrdinalIgnoreCase)).ToList();
        var next = visibleOrder.Concat(rest).ToList();
        if (next.SequenceEqual(dock, StringComparer.OrdinalIgnoreCase)) return;
        dock.Clear();
        dock.AddRange(next);
        Data.LayoutUpdated();
        DockChanged?.Invoke();
    }

    public string DockName(string id) => IsStack(id) ? (Path.GetFileName(StackPath(id)) is { Length: > 0 } n ? n : StackPath(id)) : Library.DisplayName(id);

    public void MoveInDock(string appId, int newIndex)
    {
        var dock = Data.Layout.Dock;
        int old = dock.FindIndex(d => string.Equals(d, appId, StringComparison.OrdinalIgnoreCase));
        if (old < 0) return;
        newIndex = Math.Clamp(newIndex, 0, dock.Count - 1);
        if (old == newIndex) return;
        dock.RemoveAt(old);
        dock.Insert(newIndex, appId);
        Data.LayoutUpdated();
        DockChanged?.Invoke();
    }

    // ───────────────────────────── smart folders ─────────────────────────────

    public sealed record SmartKind(string Kind, string Name, string Glyph, string Description);

    public IReadOnlyList<SmartKind> SmartKinds()
    {
        var list = new List<SmartKind>
        {
            new("new", "Recently added", UI.Glyph.Download, "Apps installed in the last 30 days"),
            new("recent", "Recently used", UI.Glyph.History, "The apps you opened last"),
            new("most", "Most used", UI.Glyph.StarFill, "Your most-opened apps"),
            new("favorites", "Favorites", UI.Glyph.Star, "Apps you marked as favorites"),
        };
        foreach (var c in Library.SearchableApps().Select(a => Library.CategoryOf(a)).Where(c => c != "Other").Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c))
            list.Add(new("category:" + c, c, UI.Glyph.Folder, $"Every app in {c}"));
        return list;
    }

    /// <summary>The apps a folder shows: stored apps for a normal folder, computed ones for a smart folder.</summary>
    public IReadOnlyList<string> FolderApps(FolderModel f)
    {
        if (!f.IsSmart) return f.AppIds;
        var apps = Library.SearchableApps().Select(a => (a, o: Data.User.Find(a.Id)));
        const int Max = 36;
        var kind = f.Smart!;
        IEnumerable<string> ids = kind switch
        {
            "new" => apps.Where(x => x.o?.FirstSeen is { } d && (DateTime.Now - d).TotalDays <= 30)
                         .OrderByDescending(x => x.o!.FirstSeen).Select(x => x.a.Id),
            "recent" => apps.Where(x => x.o?.LastLaunched is not null).OrderByDescending(x => x.o!.LastLaunched).Select(x => x.a.Id),
            "most" => apps.Where(x => x.o?.LaunchCount > 0).OrderByDescending(x => x.o!.LaunchCount).Select(x => x.a.Id),
            "favorites" => apps.Where(x => x.o?.Favorite == true).OrderBy(x => Library.DisplayName(x.a), StringComparer.CurrentCultureIgnoreCase).Select(x => x.a.Id),
            _ when kind.StartsWith("category:", StringComparison.Ordinal) =>
                apps.Where(x => string.Equals(Library.CategoryOf(x.a), kind[9..], StringComparison.OrdinalIgnoreCase))
                    .OrderBy(x => Library.DisplayName(x.a), StringComparer.CurrentCultureIgnoreCase).Select(x => x.a.Id),
            _ => Enumerable.Empty<string>(),
        };
        return ids.Take(Max).ToList();
    }

    public void AddSmartFolder(SmartKind kind)
    {
        Mutate(e =>
        {
            int page = Math.Clamp(CurrentPage, 0, e.PageCount - 1);
            e.InsertTile(TileModel.ForSmartFolder(kind.Kind, kind.Name), page, e.Capacity - 1);
            e.Normalize();
            return true;
        });
        Toast?.Invoke($"Smart folder \"{kind.Name}\" added. It fills itself.", null, null);
    }

    /// <summary>An app's category ("Productivity"…), which names a folder made by dropping one app on another; null when unknown.</summary>
    public string? CategoryFor(string appId) => Library.Get(appId) is { } a ? Library.CategoryOf(a) : null;
}
