namespace Arctolite.Core.Install;

/// <summary>Why a copy of Arctolite.exe runs portable (or doesn't).</summary>
public enum PortableTrigger
{
    /// <summary>Not portable: settings in %LOCALAPPDATA%, may install itself and register with Windows.</summary>
    None,
    /// <summary>A "portable.txt" (or "portable", or Explorer's "portable.txt.txt") file beside the exe.</summary>
    MarkerFile,
    /// <summary>The older "ArctoliteLaunch.portable" marker beside the exe.</summary>
    LegacyMarkerFile,
    /// <summary>An "ArctoliteLaunchData" folder already beside the exe (a portable copy that has run before).</summary>
    DataFolder,
    /// <summary>The exe's own name says so: "Arctolite-Portable.exe", "ArctolitePortable (1).exe"…</summary>
    ExeName,
}

/// <summary>
/// Portable mode, worked out from the files beside the exe and the exe's name (pure: the file system is passed in, so
/// it's unit-tested on any OS). A portable copy keeps every setting and all app data in the data folder beside the exe,
/// never installs itself and never registers with Windows (startup, shortcuts, default apps, Open with), so it runs
/// from a USB drive. The release's portable zip ships Arctolite.exe with <see cref="MarkerFile"/> beside it; renaming
/// the exe to anything containing "portable" also works when only the exe is copied.
/// </summary>
public static class PortableMode
{
    /// <summary>The id of the data folder (kept from before 3.0).</summary>
    public const string DataId = ExeNames.OldLauncher;
    /// <summary>The marker the portable zip ships beside Arctolite.exe.</summary>
    public const string MarkerFile = "portable.txt";
    /// <summary>Other spellings people end up with in Explorer (extensions hidden): "portable", "portable.txt.txt".</summary>
    public static readonly string[] MarkerAliases = { MarkerFile, "portable", "portable.txt.txt" };
    /// <summary>The marker up to 3.7 ("ArctoliteLaunch.portable"), still honoured.</summary>
    public const string LegacyMarkerFile = DataId + ".portable";
    /// <summary>The data folder beside a portable exe: "ArctoliteLaunchData".</summary>
    public const string DataFolderName = DataId + "Data";
    /// <summary>The apps' folder inside a portable data folder (what %LOCALAPPDATA%\Arctolite is for an installed copy).</summary>
    public const string AppsFolderName = "Apps";
    /// <summary>The apps' data folder name under %LOCALAPPDATA% for a non-portable copy.</summary>
    public const string LocalAppsFolderName = "Arctolite";

    /// <summary>True when the exe's file name asks for portable mode ("Arctolite-Portable.exe", "arctoliteportable.exe").</summary>
    public static bool IsPortableExeName(string? exeFileName)
    {
        if (string.IsNullOrWhiteSpace(exeFileName)) return false;
        var name = exeFileName.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.Contains("portable", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Why the exe in <paramref name="exeDir"/> named <paramref name="exeFileName"/> runs portable. The installed copy
    /// (<paramref name="installDir"/>, %LOCALAPPDATA%\Programs\ArctoliteLaunch) is never portable, whatever sits beside it.
    /// </summary>
    public static PortableTrigger Detect(string exeDir, string? exeFileName, Func<string, bool> fileExists, Func<string, bool> dirExists, string? installDir = null)
    {
        if (string.IsNullOrWhiteSpace(exeDir)) return PortableTrigger.None;
        if (!string.IsNullOrWhiteSpace(installDir) && SameDir(exeDir, installDir!)) return PortableTrigger.None;
        bool Has(string f) { try { return fileExists(Path.Combine(exeDir, f)); } catch { return false; } }
        if (MarkerAliases.Any(Has)) return PortableTrigger.MarkerFile;
        if (Has(LegacyMarkerFile)) return PortableTrigger.LegacyMarkerFile;
        try { if (dirExists(Path.Combine(exeDir, DataFolderName))) return PortableTrigger.DataFolder; } catch { }
        return IsPortableExeName(exeFileName) ? PortableTrigger.ExeName : PortableTrigger.None;
    }

    /// <summary>Is the folder a portable copy's (any trigger; used to leave other portable copies alone)?</summary>
    public static bool IsPortableDir(string? dir, string? exeFileName, Func<string, bool> fileExists, Func<string, bool> dirExists, string? installDir = null) =>
        dir is not null && Detect(dir, exeFileName, fileExists, dirExists, installDir) != PortableTrigger.None;

    /// <summary>Where settings live: the folder beside a portable exe, else %LOCALAPPDATA%\ArctoliteLaunch.</summary>
    public static string DataDir(bool portable, string exeDir, string localAppData) =>
        portable ? Path.Combine(exeDir, DataFolderName) : Path.Combine(localAppData, DataId);

    /// <summary>
    /// Where the built-in apps keep their data (notes, mail, browser profiles, AI chats…). Installed or not portable:
    /// %LOCALAPPDATA%\Arctolite. Portable: <paramref name="dataDir"/>\Apps, so everything travels with the exe — except
    /// a portable copy that ran before 3.8 (its settings exist but no Apps folder yet), which keeps using
    /// %LOCALAPPDATA%\Arctolite so its notes and mail don't disappear.
    /// </summary>
    public static string AppsRoot(bool portable, string dataDir, string localAppData, Func<string, bool> fileExists, Func<string, bool> dirExists)
    {
        var local = Path.Combine(localAppData, LocalAppsFolderName);
        if (!portable) return local;
        var beside = Path.Combine(dataDir, AppsFolderName);
        try
        {
            if (dirExists(beside)) return beside;
            if (fileExists(Path.Combine(dataDir, "settings.json"))) return local; // portable from before 3.8
        }
        catch { }
        return beside;
    }

    /// <summary>
    /// Turns off what a portable copy must never do (start at sign-in, Start menu shortcut, the taskbar pin guide and its
    /// prompt), whatever an earlier installed copy's settings said. True when anything changed.
    /// </summary>
    public static bool Restrict(Arctolite.Core.Settings.AppSettings s)
    {
        bool changed = s.Startup.LaunchAtLogin || s.General.StartMenuShortcut || s.General.PendingTaskbarPin || !s.General.PinPromptDone;
        s.Startup.LaunchAtLogin = false;
        s.General.StartMenuShortcut = false;
        s.General.PendingTaskbarPin = false;
        s.General.PinPromptDone = true;
        return changed;
    }

    static bool SameDir(string a, string b)
    {
        static string N(string p) => p.Replace('/', '\\').TrimEnd('\\');
        return string.Equals(N(a), N(b), StringComparison.OrdinalIgnoreCase);
    }
}
