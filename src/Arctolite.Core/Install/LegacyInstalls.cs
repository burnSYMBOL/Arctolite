using System.Text.RegularExpressions;

namespace Arctolite.Core.Install;

// Pure logic (no WPF, no registry), unit-tested on any machine: Arctolite 3.0 is one exe, Arctolite.exe. These rules
// recognise what earlier versions left on the PC — Arctolite Launch's ArctoliteLaunch.exe, the single-app copies Arctolite
// Home's app manager installed (2.4/2.5), and Arctolite Home itself — and decide what may safely be removed.

/// <summary>The exe names and install folders Arctolite has used.</summary>
public static class ExeNames
{
    /// <summary>Arctolite 3.0 and later: Arctolite.exe.</summary>
    public const string Current = "Arctolite";
    /// <summary>Arctolite Launch (up to 2.5): ArctoliteLaunch.exe. Also the id of the data and install folders.</summary>
    public const string OldLauncher = "ArctoliteLaunch";
    /// <summary>Arctolite Home (2.x): ArctoliteHome.exe.</summary>
    public const string Home = "ArctoliteHome";

    /// <summary>
    /// A running Arctolite this copy hands over to (or takes over from): "Arctolite", the release downloads
    /// ("Arctolite-x64", "Arctolite-ARM64") and renamed downloads ("Arctolite (1)") — "Arctolite" alone or followed by "-", " ", "_" or "(",
    /// so not ArctoliteFiles or ArctoliteHome — or the old "ArctoliteLaunch" ("ArctoliteLaunch (1)").
    /// </summary>
    public static bool IsLauncherProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        var n = processName.Trim();
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        if (n.Contains("setup", StringComparison.OrdinalIgnoreCase)) return false;
        if (n.StartsWith(OldLauncher, StringComparison.OrdinalIgnoreCase)) return true;
        return n.StartsWith(Current, StringComparison.OrdinalIgnoreCase) && (n.Length == Current.Length || n[Current.Length] is '-' or ' ' or '_' or '(');
    }

    /// <summary>
    /// The launcher version inside a single-file exe built on a Mac (no Windows version stamp): the bundle's manifest
    /// holds "Arctolite/3.0.0" (3.0 and later) or "ArctoliteLaunch/2.5.1" (earlier). The last match wins. Other names
    /// (Arctolite.Core/…, ArctoliteFiles/…) don't count.
    /// </summary>
    public static string? VersionInBundleText(string text)
    {
        var m = BundleVersion.Matches(text);
        return m.Count > 0 ? m[^1].Groups[1].Value : null;
    }

    static readonly Regex BundleVersion = new("\"(?:Arctolite|ArctoliteLaunch)/(\\d+\\.\\d+\\.\\d+)\"", RegexOptions.CultureInvariant);

    /// <summary>The exe a registry command line starts: "C:\x\ArctoliteClock.exe" "%1" → C:\x\ArctoliteClock.exe.</summary>
    public static string? CommandExe(string? command)
    {
        var c = command?.Trim();
        if (string.IsNullOrEmpty(c)) return null;
        if (c[0] == '"')
        {
            int end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end] : null;
        }
        int exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? c[..(exe + 4)] : c.Split(' ')[0];
    }

    /// <summary>The file name of the exe in a command line, without folder and ".exe" ("ArctoliteClock"), or null.</summary>
    public static string? CommandExeName(string? command)
    {
        var exe = CommandExe(command);
        if (string.IsNullOrEmpty(exe)) return null;
        var name = exe.Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    /// <summary>
    /// True when a command line starts an exe that no longer exists in 3.0: ArctoliteLaunch.exe, ArctoliteHome.exe or
    /// one app's own exe (ArctoliteClock.exe…, given as <paramref name="appExeNames"/>). Arctolite.exe isn't one.
    /// </summary>
    public static bool StartsRetiredExe(string? command, IEnumerable<string> appExeNames)
    {
        var name = CommandExeName(command);
        if (name is null) return false;
        if (name.Equals(OldLauncher, StringComparison.OrdinalIgnoreCase) || name.Equals(Home, StringComparison.OrdinalIgnoreCase)) return true;
        return appExeNames.Any(a => name.Equals(a, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// An app-library entry that is Arctolite itself (its Start menu or desktop shortcut, a pinned Arctolite.exe, a
    /// renamed download, or the old ArctoliteLaunch.exe / ArctoliteHome.exe): a tile that would only open Arctolite from
    /// inside Arctolite, so the library, Home and search leave it out. <paramref name="id"/> is the entry's id
    /// ("shell:ArctoliteLaunch" for the Apps-folder entry of Arctolite's own AppUserModelID). An entry that passes
    /// arguments (e.g. "--music") isn't Arctolite itself.
    /// </summary>
    public static bool IsLauncherEntry(string? exePath, string? arguments, string? id = null)
    {
        if (!string.IsNullOrWhiteSpace(arguments)) return false;
        if (id is not null && (id.Equals("shell:" + OldLauncher, StringComparison.OrdinalIgnoreCase) || id.Equals("shell:LaunchGlass", StringComparison.OrdinalIgnoreCase)))
            return true;
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        var name = exePath.Trim().Trim('"').Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        name = name[..^4];
        return name.Equals(Home, StringComparison.OrdinalIgnoreCase) || IsLauncherProcess(name);
    }

    /// <summary>"arctolite-clock:" toasts and links: "C:\…\Arctolite.exe" --clock "%1".</summary>
    public static string ProtocolCommand(string exe, string appArg) => $"\"{exe}\" {appArg} \"%1\"";

    /// <summary>
    /// A command line pointed at the old exe, rewritten for the new one with everything after the exe kept
    /// ("C:\L\ArctoliteLaunch.exe" --uninstall-app music → "C:\L\Arctolite.exe" --uninstall-app music). Null when it
    /// doesn't start <paramref name="oldExe"/>.
    /// </summary>
    public static string? Repoint(string? command, string oldExe, string newExe)
    {
        var exe = CommandExe(command);
        if (exe is null || !string.Equals(exe, oldExe, StringComparison.OrdinalIgnoreCase)) return null;
        var c = command!.Trim();
        var rest = c[0] == '"' ? c[(exe.Length + 2)..] : c[exe.Length..];
        return $"\"{newExe}\"{rest}";
    }
}

/// <summary>What kind of earlier install this is.</summary>
public enum LegacyKind
{
    /// <summary>One Arctolite app on its own (ArctoliteMusic.exe), installed by Arctolite Home's app manager.</summary>
    App,
    /// <summary>Arctolite Home, the launcher on its own.</summary>
    Home,
}

/// <summary>An earlier Arctolite install that may be on this PC (whether it is, the caller checks).</summary>
public sealed record LegacyInstall(LegacyKind Kind, string Key, string Name, string Folder, string Exe, string UninstallKey)
{
    /// <summary>Its Start menu shortcut's file name ("Arctolite Music.lnk").</summary>
    public string LinkName => Name + ".lnk";
}

/// <summary>
/// Where 2.x put the single-app copies and Arctolite Home, and the one rule for removing them: only a folder that is
/// exactly one of those install folders (never the data folders, never Programs\Arctolite itself, never anything
/// elsewhere) and only the exe with the expected name inside it.
/// </summary>
public sealed class LegacyLayout
{
    readonly string _local;

    /// <param name="localAppData">%LOCALAPPDATA%.</param>
    public LegacyLayout(string localAppData) => _local = localAppData ?? "";

    bool Usable => !string.IsNullOrWhiteSpace(_local) && Path.IsPathFullyQualified(_local);

    /// <summary>%LOCALAPPDATA%\Programs\Arctolite: where Arctolite Home's app manager put each app.</summary>
    public string AppsRoot => Path.Combine(_local, "Programs", "Arctolite");
    /// <summary>%LOCALAPPDATA%\Programs\ArctoliteHome</summary>
    public string HomeFolder => Path.Combine(_local, "Programs", ExeNames.Home);
    /// <summary>%LOCALAPPDATA%\Programs\ArctoliteLaunch: Arctolite's own install folder (3.0 keeps it).</summary>
    public string LauncherFolder => Path.Combine(_local, "Programs", ExeNames.OldLauncher);
    /// <summary>The old launcher exe in Arctolite's install folder.</summary>
    public string OldLauncherExe => Path.Combine(LauncherFolder, ExeNames.OldLauncher + ".exe");

    /// <summary>Every earlier install that could be here: each app (key, Pascal name, display name) and Arctolite Home.</summary>
    public List<LegacyInstall> Candidates(IEnumerable<(string key, string pascal, string name)> apps)
    {
        var list = new List<LegacyInstall>();
        if (!Usable) return list;
        foreach (var (key, pascal, name) in apps)
        {
            if (!IsPlainName(pascal)) continue;
            var dir = Path.Combine(AppsRoot, pascal);
            list.Add(new LegacyInstall(LegacyKind.App, key, name, dir, Path.Combine(dir, "Arctolite" + pascal + ".exe"), "Arctolite." + pascal));
        }
        list.Add(new LegacyInstall(LegacyKind.Home, "home", "Arctolite Home", HomeFolder, Path.Combine(HomeFolder, ExeNames.Home + ".exe"), ExeNames.Home));
        return list;
    }

    static bool IsPlainName(string s) => s.Length > 0 && s.All(char.IsAsciiLetterOrDigit);

    /// <summary>
    /// True only for exactly an install folder of an earlier single app (Programs\Arctolite\&lt;App&gt;, one of
    /// <paramref name="pascalNames"/>) or Arctolite Home (Programs\ArctoliteHome). Never the data folders
    /// (%LOCALAPPDATA%\Arctolite\…, %LOCALAPPDATA%\ArctoliteHome), Programs\Arctolite itself, Arctolite's own folder,
    /// anything with "..", or anything when %LOCALAPPDATA% isn't a real absolute path.
    /// </summary>
    public bool IsRemovableFolder(string? dir, IEnumerable<string> pascalNames)
    {
        if (!Usable || string.IsNullOrWhiteSpace(dir) || !Path.IsPathFullyQualified(dir)) return false;
        if (dir.Replace('\\', '/').Split('/').Any(p => p == "..")) return false;
        string Norm(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
        string full;
        try { full = Norm(dir); } catch { return false; }
        if (string.Equals(full, Norm(HomeFolder), StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var pascal in pascalNames)
            if (IsPlainName(pascal) && string.Equals(full, Norm(Path.Combine(AppsRoot, pascal)), StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>
    /// True for an exe inside Programs\Arctolite (a separate copy of a built-in app): its Start menu shortcut mustn't
    /// add a second tile next to the built-in one.
    /// </summary>
    public bool IsSeparateAppCopy(string? exe)
    {
        if (!Usable || string.IsNullOrWhiteSpace(exe) || !Path.IsPathFullyQualified(exe)) return false;
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppsRoot)) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(exe).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>True when <paramref name="exe"/> is the expected exe of that install, inside its folder.</summary>
    public static bool IsExpectedExe(LegacyInstall install, string? exe)
    {
        if (string.IsNullOrWhiteSpace(exe) || !Path.IsPathFullyQualified(exe)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(exe), Path.GetFullPath(install.Exe), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>
    /// Whether an Apps &amp; features entry belongs to that install: its InstallLocation is that folder, or (entries
    /// written without one) its uninstall command starts that install's exe or names its key with --uninstall-app.
    /// </summary>
    public static bool UninstallEntryMatches(LegacyInstall install, string? installLocation, string? uninstallString)
    {
        if (!string.IsNullOrWhiteSpace(installLocation))
        {
            try
            {
                return Path.IsPathFullyQualified(installLocation) && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(installLocation)),
                    Path.TrimEndingDirectorySeparator(Path.GetFullPath(install.Folder)), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
        if (IsExpectedExe(install, ExeNames.CommandExe(uninstallString))) return true;
        if (install.Kind == LegacyKind.App && uninstallString is not null)
        {
            var name = ExeNames.CommandExeName(uninstallString);
            bool byManager = name is not null && (name.Equals(ExeNames.Home, StringComparison.OrdinalIgnoreCase) || name.Equals(ExeNames.OldLauncher, StringComparison.OrdinalIgnoreCase) || name.Equals(ExeNames.Current, StringComparison.OrdinalIgnoreCase));
            return byManager && Regex.IsMatch(uninstallString, @"--uninstall-app\s+" + Regex.Escape(install.Key) + @"(\s|$)", RegexOptions.IgnoreCase);
        }
        return false;
    }

    /// <summary>"Arctolite Music, Arctolite Notes and Arctolite Home" for the offer's text.</summary>
    public static string ListText(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };
}
