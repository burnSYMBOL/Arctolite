using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Arctolite.Core.Discovery;
using Arctolite.Core.Models;
using Arctolite.Platform;
using Microsoft.Win32;

namespace Arctolite.Services.Discovery;

internal static class KnownFolders
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHGetKnownFolderPath(ref Guid rfid, uint flags, IntPtr token, out IntPtr path);

    /// <summary>Expands "{KNOWNFOLDERID}\rest\of\path" (how the Apps folder names many Win32 apps) to a real path.</summary>
    public static string? Expand(string parsing)
    {
        if (!parsing.StartsWith('{')) return null;
        int close = parsing.IndexOf('}');
        if (close < 0 || !Guid.TryParse(parsing[..(close + 1)], out var id)) return null;
        if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) != 0) return null;
        try
        {
            var root = Marshal.PtrToStringUni(p);
            return root is null ? null : root + parsing[(close + 1)..];
        }
        finally { Marshal.FreeCoTaskMem(p); }
    }
}

/// <summary>The Windows "Apps" folder (shell:AppsFolder): every Start-menu app, Win32 and Store/UWP/MSIX alike, already de-duplicated by Windows.</summary>
internal static class AppsFolderScanner
{
    public static List<AppEntry> Scan()
    {
        var list = new List<AppEntry>();
        foreach (var item in Shell.Children("shell:AppsFolder"))
        {
            try
            {
                var name = Shell.DisplayName(item, SIGDN.NORMALDISPLAY);
                var parsing = Shell.DisplayName(item, SIGDN.PARENTRELATIVEPARSING);
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(parsing)) continue;
                var pfn = Shell.GetString(item, Shell.PKEY_AppUserModel_PackageFamilyName);
                var installPath = Shell.GetString(item, Shell.PKEY_AppUserModel_PackageInstallPath);
                var target = Shell.GetString(item, Shell.PKEY_Link_TargetParsingPath);
                var args = Shell.GetString(item, Shell.PKEY_Link_Arguments);
                bool packaged = !string.IsNullOrEmpty(pfn) || (parsing.Contains('!') && !parsing.Contains('\\'));

                target ??= KnownFolders.Expand(parsing);
                if (target is null && parsing.Length > 3 && parsing[1] == ':' && File.Exists(parsing)) target = parsing;

                if (!packaged && AppClassifier.IsJunk(name, target)) continue;
                if (name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) continue;

                string? exe = target is not null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(target) ? target : null;
                DateTime? installed = null;
                try
                {
                    if (packaged && installPath is not null && Directory.Exists(installPath)) installed = Directory.GetCreationTime(installPath);
                    else if (exe is not null) installed = File.GetCreationTime(exe);
                }
                catch { }

                list.Add(new AppEntry
                {
                    Id = "shell:" + parsing,
                    Name = name.Trim(),
                    Kind = EntryKind.ShellApp,
                    Target = parsing,
                    Arguments = args,
                    ExecutablePath = exe,
                    IsPackaged = packaged,
                    PackageFamilyName = pfn,
                    InstallPath = packaged ? installPath : null,
                    Publisher = exe is null ? null : SafeCompany(exe),
                    InstalledAt = installed,
                    Source = packaged ? "Store" : "StartMenu",
                });
            }
            catch (Exception ex) { Log.Warn("Apps folder item skipped: " + ex.Message); }
            finally { Marshal.ReleaseComObject(item); }
        }
        return list;
    }

    internal static string? SafeCompany(string exe)
    {
        try
        {
            var c = FileVersionInfo.GetVersionInfo(exe).CompanyName?.Trim();
            return string.IsNullOrEmpty(c) ? null : c;
        }
        catch { return null; }
    }
}

/// <summary>Start-menu .lnk files for the current user and all users. Used for categories, install dates and as a fallback source.</summary>
internal static class StartMenuScanner
{
    public sealed record LinkHit(string LinkPath, string Name, Shell.LinkInfo Info, string? Folder, DateTime Created);

    public static List<LinkHit> Scan()
    {
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
        };
        var hits = new List<LinkHit>();
        foreach (var root in roots.Where(Directory.Exists))
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 }); }
            catch { continue; }
            foreach (var f in files)
            {
                var info = Shell.ReadLink(f);
                if (info is null) continue;
                var rel = Path.GetRelativePath(root, Path.GetDirectoryName(f)!);
                string? folder = rel == "." ? null : rel.Split(Path.DirectorySeparatorChar)[0];
                DateTime created;
                try { created = File.GetCreationTime(f); } catch { created = DateTime.MinValue; }
                hits.Add(new LinkHit(f, Path.GetFileNameWithoutExtension(f), info, folder, created));
            }
        }
        return hits;
    }
}

/// <summary>Shortcuts and programs on the user's and the public desktop.</summary>
internal static class DesktopScanner
{
    public static List<AppEntry> Scan()
    {
        var list = new List<AppEntry>();
        var dirs = new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) };
        foreach (var dir in dirs.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)))
        {
            foreach (var f in SafeFiles(dir))
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                var name = Path.GetFileNameWithoutExtension(f);
                if (ext == ".lnk")
                {
                    var info = Shell.ReadLink(f);
                    if (info?.Target is null || !info.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (AppClassifier.IsJunk(name, info.Target)) continue;
                    list.Add(new AppEntry
                    {
                        Id = "desktop:" + f.ToLowerInvariant(), Name = name, Kind = EntryKind.Executable, Target = f,
                        ExecutablePath = info.Target, WorkingDirectory = info.WorkingDirectory, Source = "Desktop",
                        Publisher = File.Exists(info.Target) ? AppsFolderScanner.SafeCompany(info.Target) : null,
                        InstalledAt = SafeCreated(f),
                    });
                }
                else if (ext == ".url")
                {
                    var (url, icon) = ReadUrlFile(f);
                    if (url is null || url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new AppEntry { Id = "desktop:" + f.ToLowerInvariant(), Name = name, Kind = EntryKind.Uri, Target = url, IconSource = icon, Source = "Desktop", InstalledAt = SafeCreated(f) });
                }
                else if (ext == ".exe" && !AppClassifier.IsHelperExecutable(f))
                {
                    list.Add(new AppEntry { Id = "desktop:" + f.ToLowerInvariant(), Name = name, Kind = EntryKind.Executable, Target = f, ExecutablePath = f, Source = "Desktop", InstalledAt = SafeCreated(f) });
                }
            }
        }
        return list;
    }

    static IEnumerable<string> SafeFiles(string dir)
    {
        try { return Directory.GetFiles(dir); } catch { return Array.Empty<string>(); }
    }

    static DateTime? SafeCreated(string f) { try { return File.GetCreationTime(f); } catch { return null; } }

    public static (string? url, string? icon) ReadUrlFile(string path)
    {
        string? url = null, icon = null;
        try
        {
            foreach (var line in File.ReadLines(path).Take(50))
            {
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) url = line[4..].Trim();
                else if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase)) icon = line[9..].Trim();
            }
        }
        catch { }
        return (url, icon);
    }
}

/// <summary>Installed Steam games (from the Steam library manifests).</summary>
internal static class SteamScanner
{
    static readonly HashSet<string> Tools = new() { "228980", "1070560", "1391110", "1628350", "1493710", "1826330", "2180100", "1161040", "961940" };

    public static List<AppEntry> Scan()
    {
        var list = new List<AppEntry>();
        string? steam = null;
        try { steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string; } catch { }
        if (string.IsNullOrEmpty(steam) || !Directory.Exists(steam)) return list;
        steam = steam.Replace('/', '\\');
        var libraries = new List<string> { steam };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        try
        {
            if (File.Exists(vdf))
            {
                var root = VdfNode.Parse(File.ReadAllText(vdf)).Child("libraryfolders");
                if (root is not null)
                    foreach (var lib in root.Children.Values)
                        if (lib["path"] is { } p) libraries.Add(p.Replace("\\\\", "\\"));
            }
        }
        catch (Exception ex) { Log.Warn("Steam library list unreadable: " + ex.Message); }

        foreach (var lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in SafeFiles(apps, "appmanifest_*.acf"))
            {
                try
                {
                    var state = VdfNode.Parse(File.ReadAllText(acf)).Child("AppState");
                    var id = state?["appid"]; var name = state?["name"];
                    if (id is null || name is null || Tools.Contains(id)) continue;
                    if (name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Steamworks", StringComparison.OrdinalIgnoreCase) || name.EndsWith(" SDK", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Dedicated Server", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new AppEntry
                    {
                        Id = "steam:" + id, Name = name, Kind = EntryKind.Uri, Target = "steam://rungameid/" + id,
                        Source = "Steam", Category = "Games", Publisher = "Steam", IconSource = FindSteamIcon(steam, id),
                        InstalledAt = File.GetCreationTime(acf),
                    });
                }
                catch { }
            }
        }
        return list;
    }

    static string? FindSteamIcon(string steam, string id)
    {
        var cache = Path.Combine(steam, "appcache", "librarycache");
        foreach (var candidate in new[] { Path.Combine(cache, id + "_icon.jpg"), Path.Combine(cache, id + "_library_600x900.jpg"), Path.Combine(cache, id + "_header.jpg") })
            if (File.Exists(candidate)) return candidate;
        var dir = Path.Combine(cache, id);
        if (Directory.Exists(dir))
        {
            // Newer Steam keeps per-app folders; the small square icon is the one file named by its hash.
            var files = SafeFiles(dir, "*.jpg");
            var hashIcon = files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Length == 40);
            if (hashIcon is not null) return hashIcon;
            var lib = files.FirstOrDefault(f => Path.GetFileName(f).StartsWith("library_600x900", StringComparison.OrdinalIgnoreCase));
            if (lib is not null) return lib;
        }
        return null;
    }

    static string[] SafeFiles(string dir, string pattern) { try { return Directory.GetFiles(dir, pattern); } catch { return Array.Empty<string>(); } }
}

/// <summary>Installed Epic Games Store titles (from the launcher's manifests).</summary>
internal static class EpicScanner
{
    public static List<AppEntry> Scan()
    {
        var list = new List<AppEntry>();
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) return list;
        string[] files;
        try { files = Directory.GetFiles(dir, "*.item"); } catch { return list; }
        foreach (var f in files)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(f));
                var r = doc.RootElement;
                string? S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                var name = S("DisplayName"); var appName = S("AppName"); var ns = S("CatalogNamespace"); var item = S("CatalogItemId");
                var loc = S("InstallLocation"); var exe = S("LaunchExecutable");
                if (name is null || appName is null) continue;
                if (r.TryGetProperty("bIsApplication", out var isApp) && isApp.ValueKind == JsonValueKind.False) continue;
                var exePath = loc is not null && exe is not null ? Path.Combine(loc, exe) : null;
                var uri = ns is not null && item is not null
                    ? $"com.epicgames.launcher://apps/{Uri.EscapeDataString(ns)}%3A{Uri.EscapeDataString(item)}%3A{Uri.EscapeDataString(appName)}?action=launch&silent=true"
                    : $"com.epicgames.launcher://apps/{Uri.EscapeDataString(appName)}?action=launch&silent=true";
                list.Add(new AppEntry
                {
                    Id = "epic:" + appName, Name = name, Kind = EntryKind.Uri, Target = uri, Source = "Epic", Category = "Games",
                    Publisher = "Epic Games", ExecutablePath = exePath is not null && File.Exists(exePath) ? exePath : null,
                    IconSource = exePath is not null && File.Exists(exePath) ? exePath : null, InstalledAt = File.GetCreationTime(f),
                });
            }
            catch { }
        }
        return list;
    }
}

/// <summary>Your taskbar pins (3.9): the shortcuts Windows keeps in "Quick Launch\User Pinned" (TaskBar and the implicit ones).</summary>
internal static class TaskbarScanner
{
    public static List<AppEntry> Scan()
    {
        var list = new List<AppEntry>();
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned");
        foreach (var sub in new[] { "TaskBar", "ImplicitAppShortcuts" })
        {
            var dir = Path.Combine(root, sub);
            if (!Directory.Exists(dir)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 2 }).ToList(); }
            catch { continue; }
            foreach (var f in files)
            {
                try
                {
                    var info = Shell.ReadLink(f);
                    // Store apps pinned to the taskbar have no exe target: the Apps folder already lists them.
                    if (info?.Target is null || !info.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(info.Target)) continue;
                    var name = Path.GetFileNameWithoutExtension(f);
                    if (AppClassifier.IsJunk(name, info.Target)) continue;
                    DateTime? created = null;
                    try { created = File.GetCreationTime(f); } catch { }
                    list.Add(new AppEntry
                    {
                        Id = "taskbar:" + f.ToLowerInvariant(), Name = name, Kind = EntryKind.Executable, Target = f,
                        ExecutablePath = info.Target, WorkingDirectory = info.WorkingDirectory, Source = "Taskbar", LibraryOnly = true,
                        Publisher = AppsFolderScanner.SafeCompany(info.Target), InstalledAt = created,
                    });
                }
                catch (Exception ex) { Log.Warn("Taskbar pin skipped: " + ex.Message); }
            }
        }
        return list;
    }
}

/// <summary>Windows application registration databases: App Paths (extra programs) and the Uninstall keys (publisher, install date, uninstaller).</summary>
internal static class RegistryScanner
{
    public sealed record UninstallInfo(string DisplayName, string? Publisher, string? InstallLocation, string? UninstallString, string? DisplayIcon, DateTime? InstallDate);

    public static List<AppEntry> ScanAppPaths()
    {
        var list = new List<AppEntry>();
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths");
                if (key is null) continue;
                foreach (var sub in key.GetSubKeyNames())
                {
                    try
                    {
                        using var k = key.OpenSubKey(sub);
                        var path = (k?.GetValue(null) as string)?.Trim('"');
                        if (string.IsNullOrEmpty(path)) continue;
                        path = Environment.ExpandEnvironmentVariables(path);
                        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path) || AppClassifier.IsHelperExecutable(path)) continue;
                        var fvi = FileVersionInfo.GetVersionInfo(path);
                        var name = string.IsNullOrWhiteSpace(fvi.FileDescription) ? Path.GetFileNameWithoutExtension(path) : fvi.FileDescription.Trim();
                        list.Add(new AppEntry
                        {
                            Id = "apppath:" + path.ToLowerInvariant(), Name = name, Kind = EntryKind.Executable, Target = path, ExecutablePath = path,
                            Publisher = fvi.CompanyName, Source = "AppPaths", LibraryOnly = true, InstalledAt = File.GetCreationTime(path),
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }
        return list;
    }

    public static List<UninstallInfo> ScanUninstall()
    {
        var list = new List<UninstallInfo>();
        var keys = new (RegistryKey hive, string path)[]
        {
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
        };
        foreach (var (hive, path) in keys)
        {
            try
            {
                using var key = hive.OpenSubKey(path);
                if (key is null) continue;
                foreach (var sub in key.GetSubKeyNames())
                {
                    try
                    {
                        using var k = key.OpenSubKey(sub);
                        if (k is null) continue;
                        var name = k.GetValue("DisplayName") as string;
                        if (string.IsNullOrWhiteSpace(name) || (k.GetValue("SystemComponent") is int sc && sc == 1)) continue;
                        DateTime? date = null;
                        if (k.GetValue("InstallDate") is string d && d.Length == 8 &&
                            DateTime.TryParseExact(d, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var dt)) date = dt;
                        list.Add(new UninstallInfo(name, k.GetValue("Publisher") as string, (k.GetValue("InstallLocation") as string)?.Trim('"'),
                            k.GetValue("UninstallString") as string, (k.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim('"'), date));
                    }
                    catch { }
                }
            }
            catch { }
        }
        return list;
    }
}

/// <summary>User-selected portable application folders.</summary>
internal static class PortableScanner
{
    public static List<AppEntry> Scan(IEnumerable<string> folders)
    {
        var list = new List<AppEntry>();
        foreach (var root in folders.Where(Directory.Exists))
        {
            IEnumerable<string> exes;
            try { exes = Directory.EnumerateFiles(root, "*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true }); }
            catch { continue; }
            foreach (var exe in exes.Take(500))
            {
                if (AppClassifier.IsHelperExecutable(exe)) continue;
                string name;
                try
                {
                    var fvi = FileVersionInfo.GetVersionInfo(exe);
                    name = string.IsNullOrWhiteSpace(fvi.ProductName) ? Path.GetFileNameWithoutExtension(exe) : fvi.ProductName!.Trim();
                }
                catch { name = Path.GetFileNameWithoutExtension(exe); }
                list.Add(new AppEntry
                {
                    Id = "portable:" + exe.ToLowerInvariant(), Name = name, Kind = EntryKind.Executable, Target = exe, ExecutablePath = exe,
                    WorkingDirectory = Path.GetDirectoryName(exe), Source = "Portable", Publisher = AppsFolderScanner.SafeCompany(exe),
                    InstalledAt = File.GetCreationTime(exe),
                });
            }
        }
        return list;
    }
}
