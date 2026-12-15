namespace Arctolite.Core.Models;

/// <summary>What kind of thing a launcher entry points at. Drives how it is launched.</summary>
public enum EntryKind
{
    /// <summary>An item from the Windows Apps folder (Start menu Win32 apps and Store/UWP/MSIX apps). Target = shell parsing name.</summary>
    ShellApp,
    /// <summary>A plain executable or shortcut file. Target = full path.</summary>
    Executable,
    Website,
    WebApp,
    File,
    Folder,
    Script,
    /// <summary>Any URI handled by Windows (ms-settings:, steam://, com.epicgames.launcher://, ...).</summary>
    Uri,
    ControlPanel,
    RemoteDesktop,
    NetworkLocation,
}

/// <summary>A launchable item. Discovered entries are rebuilt on each scan; custom entries live in user data.</summary>
public sealed class AppEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public EntryKind Kind { get; set; }
    public string Target { get; set; } = "";
    public string? Arguments { get; set; }
    public string? WorkingDirectory { get; set; }
    /// <summary>Resolved executable on disk when known (used for "run as administrator", "open file location", search by exe name).</summary>
    public string? ExecutablePath { get; set; }
    public string? Publisher { get; set; }
    public string? Category { get; set; }
    public string Source { get; set; } = "";
    public bool IsPackaged { get; set; }
    public string? PackageFamilyName { get; set; }
    /// <summary>Store apps: where the package is installed (its logos are read from there).</summary>
    public string? InstallPath { get; set; }
    public DateTime? InstalledAt { get; set; }
    /// <summary>Discovered but not shown on the home screen unless the user adds it (e.g. App Paths registry entries).</summary>
    public bool LibraryOnly { get; set; }
    /// <summary>Optional uninstall command (Win32 apps found in the Uninstall registry).</summary>
    public string? UninstallCommand { get; set; }
    /// <summary>Optional explicit icon source (file path, optionally ",index"), used when the target itself has no good icon.</summary>
    public string? IconSource { get; set; }
    public bool IsCustom { get; set; }
    /// <summary>Found in the Start menu (or elsewhere) and also as a desktop shortcut.</summary>
    public bool AlsoOnDesktop { get; set; }
    /// <summary>3.9: the exe's file description (version info), which helps sort it into an App Library folder.</summary>
    public string? Description { get; set; }
    /// <summary>3.9: the Start menu folder its shortcut is in ("Windows Accessories", "Microsoft Office Tools"…), if any.</summary>
    public string? StartMenuFolder { get; set; }

    public AppEntry Clone() => (AppEntry)MemberwiseClone();

    public string ExecutableFileName =>
        string.IsNullOrEmpty(ExecutablePath) ? "" : System.IO.Path.GetFileName(ExecutablePath);
}

/// <summary>Per-app user customisation and statistics, keyed by <see cref="AppEntry.Id"/>.</summary>
public sealed class AppOverride
{
    public string? CustomName { get; set; }
    public string? CustomIconPath { get; set; }
    /// <summary>Show the custom icon exactly as drawn (transparent PNGs keep their shape: no squircle, plate or clip).</summary>
    public bool CustomIconAsIs { get; set; }
    public string? Category { get; set; }
    public List<string> Tags { get; set; } = new();
    public List<string> Aliases { get; set; } = new();
    /// <summary>Hidden everywhere (home screen and search).</summary>
    public bool Hidden { get; set; }
    /// <summary>Removed from the home screen but still searchable and listed in the library.</summary>
    public bool RemovedFromHome { get; set; }
    /// <summary>The user explicitly put a library-only app (e.g. from App Paths) on the home screen.</summary>
    public bool AddedToHome { get; set; }
    public bool Favorite { get; set; }
    public int LaunchCount { get; set; }
    public DateTime? LastLaunched { get; set; }
    public DateTime? FirstSeen { get; set; }

    public bool IsEmpty =>
        CustomName is null && CustomIconPath is null && !CustomIconAsIs && Category is null && Tags.Count == 0 && Aliases.Count == 0 &&
        !Hidden && !RemovedFromHome && !AddedToHome && !Favorite && LaunchCount == 0 && LastLaunched is null && FirstSeen is null;
}

/// <summary>Everything the user owns that is not a setting or the layout.</summary>
public sealed class UserData
{
    public int Version { get; set; } = 1;
    public Dictionary<string, AppOverride> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<AppEntry> CustomEntries { get; set; } = new();
    public List<string> PortableFolders { get; set; } = new();
    public List<string> RecentSearches { get; set; } = new();
    /// <summary>
    /// 3.16: the apps known when setup finished ("Get started"), so a later scan can tell a newly installed program
    /// (which "Add newly installed apps to Home" puts on Home) from one that was already here. Null before 3.16.
    /// </summary>
    public List<string>? KnownAtSetup { get; set; }
    /// <summary>When setup finished (with <see cref="KnownAtSetup"/>).</summary>
    public DateTime? SetupAt { get; set; }

    public AppOverride Get(string id)
    {
        if (!Apps.TryGetValue(id, out var o)) { o = new AppOverride(); Apps[id] = o; }
        return o;
    }

    public AppOverride? Find(string id) => Apps.TryGetValue(id, out var o) ? o : null;
}

/// <summary>Discovery cache so the launcher can draw instantly at startup before the rescan completes.</summary>
public sealed class LibraryCache
{
    public int Version { get; set; } = 1;
    public DateTime ScannedAt { get; set; }
    public List<AppEntry> Entries { get; set; } = new();
}
