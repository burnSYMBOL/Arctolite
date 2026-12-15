using Arctolite.Core.Models;
using Arctolite.Core.Persistence;
using Arctolite.Core.Settings;

namespace Arctolite.Services;

/// <summary>
/// Owns all persisted state: settings, layout, user data (custom shortcuts, overrides, usage) and the discovery cache.
/// Saves are debounced and atomic; a dated snapshot is kept in Backups once per day.
/// </summary>
public sealed class DataService
{
    readonly JsonStore<AppSettings> _settingsStore = new(Storage.SettingsFile, Migrations.MigrateSettings);
    readonly JsonStore<LayoutStore> _layoutStore = new(Storage.LayoutFile, Migrations.MigrateLayout);
    readonly JsonStore<UserData> _userStore = new(Storage.UserDataFile, Migrations.MigrateUserData);
    readonly JsonStore<LibraryCache> _libraryStore = new(Storage.LibraryFile);
    readonly Debouncer _saveSettings = new(TimeSpan.FromMilliseconds(400));
    readonly Debouncer _saveLayout = new(TimeSpan.FromMilliseconds(400));
    readonly Debouncer _saveUser = new(TimeSpan.FromMilliseconds(800));

    public AppSettings Settings { get; private set; } = new();
    public LayoutStore Layout { get; private set; } = new();
    public UserData User { get; private set; } = new();
    public LibraryCache Library { get; private set; } = new();

    /// <summary>Non-empty when a file had to be recovered on load; shown once to the user.</summary>
    public List<string> RecoveryNotes { get; } = new();

    /// <summary>Raised after any settings change (live preview hooks into this).</summary>
    public event Action? SettingsChanged;

    public void Load()
    {
        Storage.EnsureDirectories();
        var (s, so) = _settingsStore.Load();
        Settings = SettingsSanitizer.Sanitize(s);
        if (Storage.IsPortable) Arctolite.Core.Install.PortableMode.Restrict(Settings); // never starts at sign-in, no shortcuts or pin prompts
        Note("settings", so);
        var (l, lo) = _layoutStore.Load();
        Layout = l; Layout.Landscape ??= new LayoutDoc(); Layout.Dock ??= new();
        Note("home screen layout", lo);
        var (u, uo) = _userStore.Load();
        User = u;
        User.Apps = new Dictionary<string, AppOverride>(User.Apps ?? new(), StringComparer.OrdinalIgnoreCase);
        User.CustomEntries ??= new(); User.PortableFolders ??= new(); User.RecentSearches ??= new();
        Note("shortcuts and preferences", uo);
        var (lib, _) = _libraryStore.Load();
        Library = lib;
        Log.ErrorsEnabled = Settings.Advanced.ErrorLogging;
        Log.VerboseEnabled = Settings.Advanced.VerboseLogging;
        Arctolite.UI.CompositedWindow.Compatibility = Settings.Advanced.CompatibilityRendering;
    }

    void Note(string what, LoadOutcome o)
    {
        if (o == LoadOutcome.RecoveredFromBackup) RecoveryNotes.Add($"Your {what} file was damaged and was restored from the automatic backup.");
        if (o == LoadOutcome.ResetToDefaults) RecoveryNotes.Add($"Your {what} file was damaged and has been reset. The damaged copy was kept in the data folder.");
    }

    /// <summary>Call after mutating <see cref="Settings"/>. Applies immediately (live) and saves shortly after.</summary>
    public void SettingsUpdated()
    {
        SettingsSanitizer.Sanitize(Settings);
        Log.ErrorsEnabled = Settings.Advanced.ErrorLogging;
        Log.VerboseEnabled = Settings.Advanced.VerboseLogging;
        Arctolite.UI.CompositedWindow.Compatibility = Settings.Advanced.CompatibilityRendering;
        SettingsChanged?.Invoke();
        _saveSettings.Run(() => Safe(() => _settingsStore.Save(Settings)));
    }

    /// <summary>Saves settings without re-applying them (typing in a sticky note shouldn't redraw Home).</summary>
    public void SaveSettingsQuietly() => _saveSettings.Run(() => Safe(() => _settingsStore.Save(Settings)));

    public void LayoutUpdated() => _saveLayout.Run(() => Safe(() => { _layoutStore.Save(Layout); DailySnapshot(); }));
    public void UserUpdated() => _saveUser.Run(() => Safe(() => _userStore.Save(User)));
    public void SaveLibrary(LibraryCache cache) { Library = cache; Task.Run(() => Safe(() => _libraryStore.Save(cache))); }

    public void FlushAll()
    {
        _saveSettings.Flush(); _saveLayout.Flush(); _saveUser.Flush();
    }

    static void Safe(Action a)
    {
        try { a(); }
        catch (Exception ex) { Log.Error("Saving failed", ex); }
    }

    void DailySnapshot()
    {
        var file = Path.Combine(Storage.BackupDir, $"auto-{DateTime.Now:yyyy-MM-dd}.lgbackup");
        if (File.Exists(file)) return;
        File.WriteAllText(file, ExportJson());
        foreach (var old in new DirectoryInfo(Storage.BackupDir).GetFiles("auto-*.lgbackup").OrderByDescending(f => f.Name).Skip(10))
            old.Delete();
    }

    public string ExportJson() => BackupBundle.Export(Settings, Layout, User, Storage.Version);

    public bool Import(string json, out string message)
    {
        if (!BackupBundle.TryImport(json, out var b, out message)) return false;
        // Keep a safety copy of the current state first.
        Safe(() => File.WriteAllText(Path.Combine(Storage.BackupDir, $"before-import-{DateTime.Now:yyyyMMdd-HHmmss}.lgbackup"), ExportJson()));
        Settings = b!.Settings;
        Layout = b.Layout;
        Layout.Dock ??= new();
        User = b.UserData;
        SaveAllNow();
        SettingsChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// The interactive tutorial puts Home back as it was before the tour (Core TutorialRestore decides what): each part
    /// given replaces the current one and is saved shortly after (at start-up and exit everything is saved anyway). The launcher then redraws (see LauncherWindow.Tutorial.cs).
    /// </summary>
    public void ReplaceForTutorial(AppSettings? settings, LayoutStore? layout, UserData? user)
    {
        if (settings is not null) Settings = SettingsSanitizer.Sanitize(settings);
        if (layout is not null) { Layout = layout; Layout.Landscape ??= new LayoutDoc(); Layout.Dock ??= new(); }
        if (user is not null)
        {
            User = user;
            User.Apps = new Dictionary<string, AppOverride>(User.Apps ?? new(), StringComparer.OrdinalIgnoreCase);
            User.CustomEntries ??= new(); User.PortableFolders ??= new(); User.RecentSearches ??= new();
        }
        // Saved shortly after, off the UI thread (the "tutorial in progress" file is only deleted after that).
        if (settings is not null) _saveSettings.Run(() => Safe(() => _settingsStore.Save(Settings)));
        if (layout is not null) _saveLayout.Run(() => Safe(() => _layoutStore.Save(Layout)));
        if (user is not null) _saveUser.Run(() => Safe(() => _userStore.Save(User)));
        if (settings is not null) SettingsChanged?.Invoke();
    }

    public void ResetSettings()
    {
        var firstRun = Settings.General.FirstRunDone;
        bool introSeen = Settings.General.IntroSeen, introOffered = Settings.General.IntroOffered;
        Settings = SettingsSanitizer.Sanitize(new AppSettings());
        Settings.General.FirstRunDone = firstRun;
        // Already set up: resetting settings doesn't bring the "See what's new?" offer back.
        Settings.General.IntroSeen = introSeen;
        Settings.General.IntroOffered = introOffered;
        SaveAllNow();
        SettingsChanged?.Invoke();
    }

    public void SaveAllNow()
    {
        Safe(() => _settingsStore.Save(Settings));
        Safe(() => _layoutStore.Save(Layout));
        Safe(() => _userStore.Save(User));
    }
}
