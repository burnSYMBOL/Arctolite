using System.Diagnostics;
using Arctolite.Core.Discovery;
using Arctolite.Core.Models;
using Arctolite.Core.Search;

namespace Arctolite.Services.Discovery;

/// <summary>
/// Merges every discovery source into one de-duplicated catalogue, applies user overrides, keeps the search index
/// fresh and watches the Start menu / desktop for installs and uninstalls.
/// </summary>
public sealed class AppLibrary : IDisposable
{
    readonly DataService _data;
    readonly StaWorker _sta;
    readonly List<FileSystemWatcher> _watchers = new();
    readonly Debouncer _rescanSoon = new(TimeSpan.FromSeconds(3));
    Dictionary<string, AppEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    bool _scanning;

    public SearchIndex Search { get; } = new();
    public DateTime LastScan { get; private set; }
    /// <summary>3.18: start-up queued the first scan for after Home's first frame (showing Home doesn't start another).</summary>
    public bool StartupScanPending { get; set; }
    public TimeSpan LastScanDuration { get; private set; }

    /// <summary>Raised on the UI thread after the catalogue changes.</summary>
    public event Action? Changed;

    public AppLibrary(DataService data, StaWorker sta)
    {
        _data = data;
        _sta = sta;
        // Show the cached catalogue instantly; a fresh scan follows.
        // Arctolite's own shortcut is never a tile (a cached one from an earlier version goes now, not at the next scan).
        foreach (var e in data.Library.Entries) if (!IsArctoliteItself(e)) _entries[e.Id] = e;
        AddCustomEntries(_entries);
        RebuildSearch();
    }

    public IEnumerable<AppEntry> All => _entries.Values;
    public AppEntry? Get(string id) => _entries.TryGetValue(id, out var e) ? e : null;
    public int Count => _entries.Count;

    public string DisplayName(AppEntry e) => _data.User.Find(e.Id)?.CustomName ?? e.Name;
    public string DisplayName(string id) => Get(id) is { } e ? DisplayName(e) : id;

    public string CategoryOf(AppEntry e) =>
        _data.User.Find(e.Id)?.Category ?? e.Category ?? AppClassifier.GuessCategory(e.Name, e.Publisher, null, e.Source);

    public bool IsHidden(string id) => _data.User.Find(id)?.Hidden == true;

    /// <summary>
    /// Apps that belong on the home screen. All-apps mode: everything not hidden/removed (library-only apps only when
    /// added). Manual mode: only apps waiting to be added (the layout itself is the truth).
    /// </summary>
    public IEnumerable<string> HomeAppIds() => _entries.Values
        .Where(e =>
        {
            var o = _data.User.Find(e.Id);
            return Core.Settings.HomeAdmission.BelongsOnHome(_data.Settings.Layout, e.Source, e.LibraryOnly, e.AlsoOnDesktop,
                o?.Hidden == true, o?.RemovedFromHome == true, o?.AddedToHome == true);
        })
        .OrderBy(e => DisplayName(e), StringComparer.CurrentCultureIgnoreCase)
        .Select(e => e.Id);

    /// <summary>Apps allowed to stay on the home screen once placed: installed, not hidden, not removed.</summary>
    public IEnumerable<string> KeepAppIds() => _entries.Values
        .Where(e => { var o = _data.User.Find(e.Id); return o?.Hidden != true && o?.RemovedFromHome != true; })
        .Select(e => e.Id);

    /// <summary>Raised (UI thread) with apps installed since the last scan. They were already added to Home or not per settings.</summary>
    public event Action<List<string>>? NewAppsInstalled;

    /// <summary>Searchable apps: everything except hidden ones.</summary>
    public IEnumerable<AppEntry> SearchableApps() => _entries.Values.Where(e => !IsHidden(e.Id));

    HashSet<string> _sameNamed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// An Arctolite app that shares its name with another app here ("Photos" and Windows' Photos): search and the App
    /// Library add a small "Arctolite" tag to tell them apart (Home tiles don't).
    /// </summary>
    public bool NeedsArctoliteTag(string id) => _sameNamed.Contains(id);

    public void RebuildSearch()
    {
        var apps = SearchableApps().ToList();
        var others = apps.Where(e => ArctoliteApps.Describe(e.Id) is null).Select(DisplayName).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        _sameNamed = apps.Where(e => ArctoliteApps.Describe(e.Id) is not null && others.Contains(DisplayName(e))).Select(e => e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Search.Rebuild(apps.Select(e =>
        {
            var o = _data.User.Find(e.Id);
            var aliases = o?.Aliases ?? new List<string>();
            // Arctolite apps are labelled "Player": "Arctolite Player" and the old "A-Player" still find them.
            var arc = ArctoliteApps.AliasesFor(e.Id).ToList();
            if (arc.Count > 0) aliases = aliases.Concat(arc).ToList();
            return new SearchDoc(e.Id, DisplayName(e), aliases, o?.Tags ?? new List<string>(), CategoryOf(e),
                e.ExecutableFileName, e.Publisher, _data.Settings.Search.TrackUsage ? o?.LaunchCount ?? 0 : 0, o?.LastLaunched, o?.Favorite ?? false);
        }));
    }

    /// <summary>Arctolite.exe itself (its Start menu or desktop shortcut, an old ArctoliteLaunch.exe): left out of the library.</summary>
    static bool IsArctoliteItself(AppEntry e)
    {
        if (e.IsCustom || !Arctolite.Core.Install.ExeNames.IsLauncherEntry(
            e.ExecutablePath ?? (e.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? e.Target : null), e.Arguments, e.Id)) return false;
        // Desktop and Start-menu .lnk entries don't carry the shortcut's arguments: one that passes some (Arctolite
        // Center's "--center" shortcut) is an Arctolite app, not Arctolite itself.
        if (string.IsNullOrWhiteSpace(e.Arguments) && e.Target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            try { if (!string.IsNullOrWhiteSpace(Arctolite.Platform.Shell.ReadLink(e.Target)?.Arguments)) return false; }
            catch { }
        }
        return true;
    }

    void AddCustomEntries(Dictionary<string, AppEntry> into)
    {
        foreach (var c in _data.User.CustomEntries)
        {
            if (!Arctolite.Core.Settings.AIGate.EntryAllowed(c.Id)) continue; // "Use AI features" is off: no Arctolite AI tile anywhere
            c.IsCustom = true;
            c.Source = "Custom";
            into[c.Id] = c;
        }
    }

    /// <summary>Call after custom shortcuts or overrides change.</summary>
    public void RefreshFromUserData()
    {
        foreach (var id in _entries.Where(kv => kv.Value.IsCustom).Select(kv => kv.Key).ToList()) _entries.Remove(id);
        AddCustomEntries(_entries);
        RebuildSearch();
        Changed?.Invoke();
    }

    /// <summary>Full rescan on the background STA thread. Safe to call repeatedly.</summary>
    public async Task RescanAsync()
    {
        if (_scanning) return;
        _scanning = true;
        var sw = Stopwatch.StartNew();
        try
        {
            var portable = _data.User.PortableFolders.ToList();
            var found = await _sta.Run(() => ScanAll(portable));
            var next = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            // Separate copies of the built-in apps (installed by earlier versions) already have the built-in app's
            // tile: their Start menu shortcuts mustn't add a second one.
            var separate = new Arctolite.Core.Install.LegacyLayout(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            foreach (var e in found)
            {
                var exe = e.ExecutablePath ?? (e.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? e.Target : null);
                // Nor may Arctolite's own shortcut (Start menu, desktop): a tile that opens Arctolite from inside it is pointless.
                if (!separate.IsSeparateAppCopy(exe) && !IsArctoliteItself(e)) next[e.Id] = e;
            }
            AddCustomEntries(next);

            var now = DateTime.Now;
            bool firstScan = _data.Library.Entries.Count == 0;
            var fresh = new List<string>();
            foreach (var e in next.Values)
            {
                if (e.IsCustom)
                {
                    // Built-in Arctolite apps and added shortcuts get a first-seen time too (App Library › Recently added).
                    if (_data.User.Find(e.Id) is not { FirstSeen: not null }) _data.User.Get(e.Id).FirstSeen = firstScan ? (e.InstalledAt ?? now) : now;
                    continue;
                }
                var o = _data.User.Get(e.Id);
                if (o.FirstSeen is not null) continue;
                o.FirstSeen = firstScan ? (e.InstalledAt ?? now) : now;
                if (firstScan || e.LibraryOnly || _entries.ContainsKey(e.Id)) continue;
                fresh.Add(e.Id);
            }
            // Newly found apps: the App Library always; Home when "Add newly installed apps to Home" is on and they
            // were installed after setup (not in the baseline saved then), else as the setup choice allows.
            bool setupFinished = _data.Settings.General.FirstRunDone;
            if (Core.Settings.HomeAdmission.NeedsUpgradeBaseline(setupFinished, _data.User.KnownAtSetup))
            {
                // Setup was finished before 3.16: what's here now is the baseline (nothing found now floods Home).
                _data.User.KnownAtSetup = Core.Settings.HomeAdmission.Baseline(next.Values.Where(e => !e.IsCustom).Select(e => e.Id));
                _data.User.SetupAt = now;
            }
            if (fresh.Count > 0)
            {
                var baseline = _data.User.KnownAtSetup is { } known ? new HashSet<string>(known, StringComparer.OrdinalIgnoreCase) : null;
                foreach (var id in fresh)
                {
                    var o = _data.User.Get(id);
                    var ctx = new Core.Settings.NewAppContext(setupFinished, baseline?.Contains(id) == true, fresh.Count, next[id].InstalledAt, _data.User.SetupAt);
                    switch (Core.Settings.HomeAdmission.ForNewApp(_data.Settings.Layout, ctx))
                    {
                        case Core.Settings.NewAppPlacement.AddToHome: o.AddedToHome = true; break;
                        case Core.Settings.NewAppPlacement.KeepOffHome: o.RemovedFromHome = true; break;
                    }
                }
            }
            // Drop empty overrides for apps that no longer exist.
            foreach (var stale in _data.User.Apps.Where(kv => !next.ContainsKey(kv.Key) && kv.Value.IsEmpty).Select(kv => kv.Key).ToList())
                _data.User.Apps.Remove(stale);

            _entries = next;
            LastScan = DateTime.Now;
            LastScanDuration = sw.Elapsed;
            _data.SaveLibrary(new LibraryCache { ScannedAt = LastScan, Entries = next.Values.Where(e => !e.IsCustom).ToList() });
            _data.UserUpdated();
            RebuildSearch();
            Log.Info($"Library scan: {next.Count} apps in {sw.ElapsedMilliseconds} ms");
            Changed?.Invoke();
            if (fresh.Count > 0 && fresh.Count <= 20) NewAppsInstalled?.Invoke(fresh);
        }
        catch (Exception ex)
        {
            Log.Error("Library scan failed", ex);
        }
        finally { _scanning = false; }
    }

    static List<AppEntry> ScanAll(List<string> portableFolders)
    {
        var result = new List<AppEntry>();
        List<AppEntry> apps;
        try { apps = AppsFolderScanner.Scan(); }
        catch (Exception ex) { Log.Error("Apps folder scan failed", ex); apps = new(); }

        var links = Safe(StartMenuScanner.Scan);
        var uninstall = Safe(RegistryScanner.ScanUninstall);

        // Index apps by executable and by name for de-duplication.
        var byExe = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in apps)
        {
            if (a.ExecutablePath is { } x) byExe.TryAdd(x, a);
            byName.TryAdd(SearchIndex.Normalize(a.Name), a);
        }

        // Start-menu links: annotate the matching Apps-folder entry (category, install date); add any the Apps folder missed.
        foreach (var l in links)
        {
            if (AppClassifier.IsJunk(l.Name, l.Info.Target)) continue;
            AppEntry? match = null;
            if (l.Info.Target is { } t) byExe.TryGetValue(t, out match);
            match ??= byName.GetValueOrDefault(SearchIndex.Normalize(l.Name));
            if (match is not null)
            {
                match.Category ??= l.Folder is null ? null : AppClassifier.GuessCategory(match.Name, match.Publisher, l.Folder, match.Source);
                match.StartMenuFolder ??= l.Folder;
                if (l.Created > DateTime.MinValue && (match.InstalledAt is null || l.Created < match.InstalledAt)) match.InstalledAt = l.Created;
                match.WorkingDirectory ??= l.Info.WorkingDirectory;
                continue;
            }
            if (l.Info.Target is null || !File.Exists(l.Info.Target)) continue;
            var e = new AppEntry
            {
                Id = "lnk:" + l.LinkPath.ToLowerInvariant(), Name = l.Name, Kind = EntryKind.Executable, Target = l.LinkPath,
                ExecutablePath = l.Info.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? l.Info.Target : null,
                WorkingDirectory = l.Info.WorkingDirectory, Source = "StartMenu", InstalledAt = l.Created,
                Category = AppClassifier.GuessCategory(l.Name, null, l.Folder, "StartMenu"), StartMenuFolder = l.Folder,
            };
            apps.Add(e);
            if (e.ExecutablePath is { } ex) byExe.TryAdd(ex, e);
            byName.TryAdd(SearchIndex.Normalize(e.Name), e);
        }
        result.AddRange(apps);

        void AddUnique(IEnumerable<AppEntry> source)
        {
            foreach (var e in source)
            {
                bool desktop = e.Source == "Desktop";
                if (e.ExecutablePath is { } x && byExe.TryGetValue(x, out var sameExe)) { if (desktop) sameExe.AlsoOnDesktop = true; continue; }
                var key = SearchIndex.Normalize(e.Name);
                if (byName.TryGetValue(key, out var existing) && (existing.ExecutablePath is null || e.ExecutablePath is null || existing.Kind == e.Kind)) { if (desktop) existing.AlsoOnDesktop = true; continue; }
                if (result.Any(r => r.Kind == EntryKind.Uri && string.Equals(r.Target, e.Target, StringComparison.OrdinalIgnoreCase))) continue;
                result.Add(e);
                if (e.ExecutablePath is { } p) byExe.TryAdd(p, e);
                byName.TryAdd(key, e);
            }
        }

        // Game stores first so their nicer entries win over Steam/Epic .url duplicates in the Start menu.
        var games = Safe(SteamScanner.Scan).Concat(Safe(EpicScanner.Scan)).ToList();
        foreach (var g in games)
        {
            // Replace Start-menu internet shortcuts that point at the same game.
            var dup = result.FirstOrDefault(r => SearchIndex.Normalize(r.Name) == SearchIndex.Normalize(g.Name) && r.ExecutablePath is null && !r.IsPackaged);
            if (dup is not null) { result.Remove(dup); byName.Remove(SearchIndex.Normalize(dup.Name)); }
        }
        AddUnique(games);
        AddUnique(Safe(DesktopScanner.Scan));
        AddUnique(Safe(TaskbarScanner.Scan)); // 3.9: taskbar pins (library only, like App Paths)
        AddUnique(Safe(() => PortableScanner.Scan(portableFolders)));
        AddUnique(Safe(RegistryScanner.ScanAppPaths));

        // Uninstall registry: publisher, install date and the uninstall command for Win32 apps.
        foreach (var e in result.Where(r => r.ExecutablePath is not null && !r.IsPackaged))
        {
            var dir = Path.GetDirectoryName(e.ExecutablePath!) ?? "";
            var u = uninstall.FirstOrDefault(x => !string.IsNullOrEmpty(x.InstallLocation) && dir.StartsWith(x.InstallLocation!.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                 ?? uninstall.FirstOrDefault(x => x.DisplayIcon is not null && string.Equals(x.DisplayIcon, e.ExecutablePath, StringComparison.OrdinalIgnoreCase));
            if (u is null) continue;
            e.Publisher ??= u.Publisher;
            e.UninstallCommand ??= u.UninstallString;
            if (u.InstallDate is { } d && (e.InstalledAt is null || d < e.InstalledAt)) e.InstalledAt = d;
        }

        foreach (var e in result)
        {
            e.Category ??= AppClassifier.GuessCategory(e.Name, e.Publisher, null, e.Source);
            // The exe's own description and company help the App Library's folders (3.9).
            if (e.ExecutablePath is { } exe && !e.IsPackaged && (e.Description is null || e.Publisher is null))
            {
                try
                {
                    var fvi = FileVersionInfo.GetVersionInfo(exe);
                    if (!string.IsNullOrWhiteSpace(fvi.FileDescription)) e.Description ??= fvi.FileDescription.Trim();
                    if (!string.IsNullOrWhiteSpace(fvi.CompanyName)) e.Publisher ??= fvi.CompanyName.Trim();
                }
                catch { }
            }
        }
        return result;
    }

    static List<T> Safe<T>(Func<List<T>> f)
    {
        try { return f(); }
        catch (Exception ex) { Log.Error("Discovery source failed", ex); return new List<T>(); }
    }

    /// <summary>Watches Start-menu and desktop folders so installs/uninstalls show up without a manual refresh.</summary>
    public void StartWatching()
    {
        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            // Taskbar pins (3.9).
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned"),
        };
        foreach (var d in dirs.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var w = new FileSystemWatcher(d) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
                FileSystemEventHandler h = (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => _rescanSoon.Run(() => _ = RescanAsync()));
                w.Created += h; w.Deleted += h; w.Renamed += (s, e) => h(s, e);
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex) { Log.Warn("Cannot watch " + d + ": " + ex.Message); }
        }
    }

    public void Dispose()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
    }
}
