namespace Arctolite.Core.Install;

/// <summary>What kind of thing a footprint item is (how it's found and removed).</summary>
public enum FootprintKind
{
    /// <summary>A folder (deleted with everything in it).</summary>
    Folder,
    /// <summary>Folders in %TEMP% whose name starts with <see cref="FootprintItem.Path"/>'s file name.</summary>
    TempPrefix,
    /// <summary>An HKCU registry key (with its subkeys).</summary>
    RegistryKey,
    /// <summary>Every HKCU key directly under <see cref="FootprintItem.Path"/> whose name starts with <see cref="FootprintItem.Name"/>.</summary>
    RegistryKeyPrefix,
    /// <summary>An HKCU registry value (<see cref="FootprintItem.Name"/> in key <see cref="FootprintItem.Path"/>).</summary>
    RegistryValue,
    /// <summary>The ProgID's entry in every Software\Classes\.ext\OpenWithProgids (<see cref="FootprintItem.Name"/> = ProgID).</summary>
    OpenWithValues,
    /// <summary>Alarms, timers, reminders and event alerts handed to Windows ahead of time.</summary>
    ScheduledNotifications,
}

/// <summary>
/// Data: settings and app data (uninstall with "delete my settings", and Reset everything). Documents: things you
/// made (voice memos, screenshots) — only when you tick them. System: Windows integration removed by uninstall.
/// </summary>
public enum FootprintScope { Data, Documents, System }

/// <summary>One place Arctolite keeps something, with the words the uninstall list shows for it.</summary>
public sealed record FootprintItem(FootprintKind Kind, FootprintScope Scope, string Label, string Path, string? Name = null);

/// <summary>
/// The folders the footprint is worked out from (all absolute). PortableData when running portable (then only it, and
/// PortableApps when a pre-3.8 portable copy still keeps the apps' data in %LOCALAPPDATA%\Arctolite, are this copy's:
/// an installed copy's folders on the same PC are left alone).
/// </summary>
public sealed record FootprintRoots(string LocalAppData, string Temp, string Documents, string Pictures, string? PortableData = null, string? PortableApps = null);

/// <summary>
/// Every place Arctolite (and the names it had before: LaunchGlass, Glass …, Arctolite Home, the separate 2.x apps)
/// stores anything for this user, in one list. Uninstall › "also delete my settings and data" and Settings ›
/// Advanced › Reset everything both remove from it, so nothing is left to come back — the weather places, Player's
/// history, browser data (WebView2 profiles live inside the apps' folders), caches, logs, notifications and links.
/// Documents you made are kept unless you tick them.
/// </summary>
public static class ArctoliteFootprint
{
    /// <summary>The launcher's data folder id (kept from before 3.0) and the older LaunchGlass.</summary>
    public const string DataId = "ArctoliteLaunch", AppsDataFolder = "Arctolite", LegacyId = "LaunchGlass", HomeId = "ArctoliteHome";

    /// <summary>Names the apps had before the rename to Arctolite ("Glass Files" → %LOCALAPPDATA%\GlassFiles).</summary>
    public static readonly string[] LegacyGlassFolders = { "GlassHome", "GlassFiles", "GlassPlayer", "GlassPhotos", "GlassBrowser", "GlassCenter", "GlassEdges" };

    /// <summary>%TEMP% folders the apps make (some with a process or random suffix).</summary>
    public static readonly string[] TempPrefixes = { "Arctolite Files", "ArctoliteMail", "ArctoliteAI", "ArctolitePhotos", "Arctolite-search-", "ArctoliteMessages-name-", "arctolite-python-", "arctolite-cleanup-" };

    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + DataId;
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>
    /// The whole footprint. <paramref name="appPascals"/> are the apps' folder names (Weather, Player…);
    /// <paramref name="defaultAppKeys"/>, <paramref name="registeredNames"/> and <paramref name="progIds"/> come from
    /// <see cref="DefaultApps"/>.
    /// </summary>
    public static List<FootprintItem> All(FootprintRoots r, IEnumerable<string> appPascals,
        IEnumerable<string> defaultAppKeys, IEnumerable<string> registeredNames, IEnumerable<string> progIds)
    {
        var list = new List<FootprintItem>();
        string L(string name) => Path.Combine(r.LocalAppData, name);
        void Data(string label, string path) => list.Add(new(FootprintKind.Folder, FootprintScope.Data, label, path));

        if (!string.IsNullOrWhiteSpace(r.PortableData))
        {
            // Portable: only this copy's own folders (an installed Arctolite on this PC keeps its settings and data).
            Data("Settings and app data kept beside the portable Arctolite.exe", r.PortableData!);
            if (!string.IsNullOrWhiteSpace(r.PortableApps) && !IsInside(r.PortableApps!, r.PortableData!))
                Data("The apps' data: notes, mail, weather places, calendars, browser data, AI chats and caches", r.PortableApps!);
        }
        else
        {
            Data("Arctolite's settings, Home layout, backups, logs, caches and Player's history", L(DataId));
            Data("The apps' data: notes, mail, weather places, calendars, browser data, AI chats and caches", L(AppsDataFolder));
            Data("Settings from when Arctolite was called LaunchGlass", L(LegacyId));
            Data("Arctolite Home's settings (an earlier version)", L(HomeId));
            foreach (var p in appPascals.Where(IsPlainName).Distinct(StringComparer.OrdinalIgnoreCase))
                Data($"Arctolite {p}'s data from an earlier version", L("Arctolite" + p));
            foreach (var g in LegacyGlassFolders)
                Data($"{g[..5]} {g[5..]}'s data from an earlier version", L(g));
        }
        foreach (var t in TempPrefixes)
            list.Add(new(FootprintKind.TempPrefix, FootprintScope.Data, "Temporary files", Path.Combine(r.Temp, t)));

        list.Add(new(FootprintKind.Folder, FootprintScope.Documents, "Your voice memos (Documents › Arctolite Voice Memos)", Path.Combine(r.Documents, "Arctolite Voice Memos")));
        list.Add(new(FootprintKind.Folder, FootprintScope.Documents, "Player's screenshots (Pictures › Arctolite)", Path.Combine(r.Pictures, AppsDataFolder)));

        void Sys(FootprintKind k, string label, string path, string? name = null) => list.Add(new(k, FootprintScope.System, label, path, name));
        Sys(FootprintKind.RegistryKey, "Its entry in Settings › Apps", UninstallKey);
        Sys(FootprintKind.RegistryKey, "LaunchGlass's entry in Settings › Apps", @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + LegacyId);
        Sys(FootprintKind.RegistryValue, "Start when you sign in", RunKey, DataId);
        Sys(FootprintKind.RegistryValue, "LaunchGlass's start at sign-in", RunKey, LegacyId);
        Sys(FootprintKind.RegistryKeyPrefix, "The apps' links (arctolite-clock: and others)", @"Software\Classes", "arctolite-");
        Sys(FootprintKind.RegistryKeyPrefix, "The apps' notification names", @"Software\Classes\AppUserModelId", "Arctolite.");
        Sys(FootprintKind.RegistryKeyPrefix, "Arctolite's notification name", @"Software\Classes\AppUserModelId", DataId + ".");
        foreach (var k in defaultAppKeys.Distinct(StringComparer.OrdinalIgnoreCase))
            Sys(FootprintKind.RegistryKey, "Default apps and Open with registration", k);
        foreach (var n in registeredNames.Distinct(StringComparer.OrdinalIgnoreCase))
            Sys(FootprintKind.RegistryValue, "Default apps registration", DefaultApps.RegisteredApplicationsKey, n);
        foreach (var p in progIds.Distinct(StringComparer.OrdinalIgnoreCase))
            Sys(FootprintKind.OpenWithValues, "Open with entries", @"Software\Classes", p);
        Sys(FootprintKind.ScheduledNotifications, "Waiting alarms, timers, reminders and event alerts", "");
        return list;
    }

    /// <summary>
    /// Where "Export my data" looks, from the same roots the uninstall list uses: this copy's launcher data folder
    /// (portable: beside the exe) and its apps' data folder. <paramref name="appsRoot"/> is the folder the apps use
    /// right now (Storage.AppsRoot): a portable copy that shares %LOCALAPPDATA%\Arctolite with an installed one still
    /// exports from it, though it would never delete it.
    /// </summary>
    public static ExportRoots ExportRoots(FootprintRoots r, string? appsRoot = null) => new(
        !string.IsNullOrWhiteSpace(r.PortableData) ? r.PortableData! : Path.Combine(r.LocalAppData, DataId),
        !string.IsNullOrWhiteSpace(appsRoot) ? appsRoot! : !string.IsNullOrWhiteSpace(r.PortableApps) ? r.PortableApps! : Path.Combine(r.LocalAppData, AppsDataFolder),
        r.Documents, r.Pictures);

    /// <summary>What uninstalling removes: Windows integration always; settings and data when asked; documents only when ticked.</summary>
    public static List<FootprintItem> ForUninstall(IEnumerable<FootprintItem> all, bool deleteData, bool deleteDocuments) =>
        all.Where(i => i.Scope == FootprintScope.System || (deleteData && i.Scope == FootprintScope.Data) || (deleteData && deleteDocuments && i.Scope == FootprintScope.Documents)).ToList();

    /// <summary>What Reset everything removes: all settings and data (documents only when ticked). Arctolite stays installed.</summary>
    public static List<FootprintItem> ForReset(IEnumerable<FootprintItem> all, bool deleteDocuments) =>
        all.Where(i => i.Scope == FootprintScope.Data || (deleteDocuments && i.Scope == FootprintScope.Documents)).ToList();

    /// <summary>The lines the confirmation shows: one per label, in order, for items that are actually there.</summary>
    public static List<string> Describe(IEnumerable<FootprintItem> items, Func<FootprintItem, bool> exists) =>
        items.Where(exists).Select(i => i.Label).Distinct().ToList();

    static bool IsInside(string path, string folder)
    {
        string N(string p) => p.Replace('/', '\\').TrimEnd('\\') + "\\";
        return N(path).StartsWith(N(folder), StringComparison.OrdinalIgnoreCase);
    }

    static bool IsPlainName(string s) => s.Length > 0 && s.All(char.IsAsciiLetterOrDigit);

    /// <summary>
    /// The guard every folder deletion goes through: only a folder directly inside one of the roots (never a root
    /// itself, never "..", never a drive), whose name is one of Arctolite's own (Arctolite…, LaunchGlass, Glass…, the
    /// temp prefixes), or exactly the portable data folder.
    /// </summary>
    public static bool IsSafeFolder(string path, FootprintRoots r)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return false;
        if (path.Replace('\\', '/').Split('/').Any(p => p == "..")) return false;
        string Norm(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
        string full;
        try { full = Norm(path); } catch { return false; }
        if (!string.IsNullOrWhiteSpace(r.PortableData) && string.Equals(full, Norm(r.PortableData!), StringComparison.OrdinalIgnoreCase))
            return Path.GetFileName(full).EndsWith("Data", StringComparison.OrdinalIgnoreCase);
        var parent = Path.GetDirectoryName(full);
        if (parent is null) return false;
        bool underRoot = new[] { r.LocalAppData, r.Temp, r.Documents, r.Pictures }
            .Where(x => !string.IsNullOrWhiteSpace(x) && Path.IsPathRooted(x))
            .Any(x => string.Equals(Norm(x), parent, StringComparison.OrdinalIgnoreCase));
        if (!underRoot) return false;
        var name = Path.GetFileName(full);
        return name.StartsWith("Arctolite", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("arctolite-", StringComparison.OrdinalIgnoreCase)
            || name.Equals(LegacyId, StringComparison.OrdinalIgnoreCase)
            || LegacyGlassFolders.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A cmd script that finishes the job after Arctolite has exited (WebView2 and the media engine keep some files
    /// open until then): waits, removes the folders that are left (twice, a few seconds apart), optionally the
    /// program folder, optionally starts Arctolite again, and deletes itself. Paths are quoted and % is escaped.
    /// </summary>
    public static string CleanupScript(IEnumerable<string> folders, string? programFolder, string? relaunchExe, string? relaunchArgs = null)
    {
        static string Q(string p) => "\"" + p.Replace("%", "%%").Replace("\"", "") + "\"";
        var dirs = folders.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("@echo off");
        // The script is written as UTF-8: without this, cmd reads it in the OEM code page and a path with a
        // non-ASCII character (a user name like "Zoë") would be wrong.
        sb.AppendLine("chcp 65001 > nul");
        for (int pass = 0; pass < 2; pass++)
        {
            sb.AppendLine("ping 127.0.0.1 -n 4 > nul");
            foreach (var d in dirs) sb.AppendLine($"if exist {Q(d)} rmdir /s /q {Q(d)}");
            if (programFolder is not null) sb.AppendLine($"if exist {Q(programFolder)} rmdir /s /q {Q(programFolder)}");
        }
        if (relaunchExe is not null) sb.AppendLine($"start \"\" {Q(relaunchExe)}{(string.IsNullOrEmpty(relaunchArgs) ? "" : " " + relaunchArgs)}");
        sb.AppendLine("(goto) 2>nul & del \"%~f0\"");
        return sb.ToString();
    }
}
