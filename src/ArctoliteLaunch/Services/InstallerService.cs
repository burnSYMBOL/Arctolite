using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using Arctolite.Core.Install;
using Arctolite.Platform;
using Microsoft.Win32;

namespace Arctolite.Services;

/// <summary>
/// Per-user installer built into the exe: copies itself to %LOCALAPPDATA%\Programs\ArctoliteLaunch\Arctolite.exe, creates
/// Start menu (and optionally desktop) shortcuts, registers in Settings › Apps for a clean uninstall. No admin rights
/// needed. Upgrading = installing a newer exe over the old one; settings in %LOCALAPPDATA%\ArctoliteLaunch are untouched.
/// (The folder, the Apps entry's key and the startup entry keep the id "ArctoliteLaunch" from before 3.0.)
/// </summary>
public static class InstallerService
{
    const string UninstallKey = $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{Brand.Id}";

    static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", $"{Brand.Name}.lnk");
    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{Brand.Name}.lnk");
    /// <summary>The shortcuts' name up to 2.5 ("Arctolite Launch.lnk"), replaced by "Arctolite.lnk".</summary>
    public const string OldLinkName = "Arctolite Launch.lnk";
    public static string OldStartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", OldLinkName);
    public static string OldDesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), OldLinkName);

    public static bool IsInstalled => File.Exists(Storage.InstalledExe);
    public static bool HasDesktopShortcut => File.Exists(DesktopLink) || File.Exists(OldDesktopLink);
    public static bool HasStartMenuShortcut => File.Exists(StartMenuLink) || File.Exists(OldStartMenuLink);
    public static string StartMenuLinkPath => StartMenuLink;

    public static string? Install(bool desktopShortcut, bool startMenuShortcut, bool launchAtLogin)
    {
        if (Storage.IsPortable) return $"This is a portable {Brand.Name}: it doesn't install itself. Remove portable.txt beside it to install.";
        try
        {
            Directory.CreateDirectory(Storage.InstallDir);
            if (!Storage.IsInstalledCopy) ReplaceInstalledExe();
            SetShortcut(StartMenuLink, startMenuShortcut, Storage.InstalledExe);
            SetShortcut(DesktopLink, desktopShortcut, Storage.InstalledExe);
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", $"{Brand.Name}");
                k.SetValue("DisplayVersion", Storage.Version);
                k.SetValue("Publisher", $"{Brand.Name}");
                k.SetValue("DisplayIcon", Storage.InstalledExe + ",0");
                k.SetValue("InstallLocation", Storage.InstallDir);
                k.SetValue("UninstallString", $"\"{Storage.InstalledExe}\" --uninstall");
                k.SetValue("QuietUninstallString", $"\"{Storage.InstalledExe}\" --uninstall --quiet");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("EstimatedSize", (int)(new FileInfo(Storage.InstalledExe).Length / 1024), RegistryValueKind.DWord);
            }
            DefaultAppRegistration.Ensure(Storage.InstalledExe); // Settings › Apps › Default apps › Arctolite
            if (launchAtLogin)
            {
                using var run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                run.SetValue($"{Brand.Id}", $"\"{Storage.InstalledExe}\" --startup");
            }
            return null;
        }
        catch (Exception ex)
        {
            Log.Error("Install failed", ex);
            return ex.Message;
        }
    }

    /// <summary>
    /// 3.21.3: puts this exe in place of the installed one. The installed exe is renamed out of the way first (Windows
    /// allows renaming a running exe). Before 3.21.3 it was always renamed to "Arctolite.exe.old", overwriting the .old
    /// of the update before, and when that one was still in use (a leftover process from that version, or antivirus
    /// scanning it) Windows said "access denied" and the update gave up. Now: a fresh name when the old one is taken,
    /// leftovers deleted where possible, a few retries for files that are only busy for a moment (antivirus checking
    /// the new copy), and the installed exe put back if the swap fails halfway.
    /// </summary>
    static void ReplaceInstalledExe()
    {
        var target = Storage.InstalledExe;
        var tmp = target + ".new";
        CleanLeftovers(target);
        Retry("copy the new version", () => File.Copy(Storage.ExePath, tmp, true));
        string? moved = null;
        if (File.Exists(target))
        {
            var old = target + ".old";
            if (File.Exists(old)) { try { File.Delete(old); } catch { old = $"{target}.old-{DateTime.Now:yyyyMMddHHmmss}"; } }
            var oldName = old;
            Retry("move the installed version aside", () => File.Move(target, oldName, true));
            moved = oldName;
        }
        try { Retry("put the new version in place", () => File.Move(tmp, target, true)); }
        catch
        {
            // Never leave no installed exe behind: the previous one goes back.
            if (moved is not null && !File.Exists(target)) try { File.Move(moved, target); } catch (Exception ex) { Log.Error("Putting the installed version back", ex); }
            throw;
        }
    }

    /// <summary>Earlier updates' leftovers (Arctolite.exe.old, .old-…, .new) that nothing uses any more.</summary>
    static void CleanLeftovers(string target)
    {
        try
        {
            var dir = Path.GetDirectoryName(target);
            if (dir is null || !Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir, Path.GetFileName(target) + ".old*"))
                try { File.Delete(f); } catch { } // still running: kept, a fresh name is used instead
        }
        catch { }
    }

    /// <summary>Tries a file step up to 8 times over about 4 s (antivirus and indexers hold new files briefly).</summary>
    static void Retry(string what, Action step)
    {
        for (int i = 1; ; i++)
        {
            try { step(); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && i < 8)
            {
                Log.Note($"Install: couldn't {what} yet ({ex.GetType().Name}); trying again");
                Thread.Sleep(500);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"Windows wouldn't let {Brand.Name} {what} ({ex.Message})", ex);
            }
        }
    }

    /// <summary>Creates or deletes a shortcut. Does nothing in a portable copy (it never adds shortcuts, and those there belong to an installed copy).</summary>
    public static void SetShortcut(string path, bool present, string target)
    {
        if (Storage.IsPortable) return;
        try
        {
            if (present) Shell.CreateLink(path, target, null, Path.GetDirectoryName(target), $"Open {Brand.Name}", AppIdentity.EnsureIconFile(), AppIdentity.AppId);
            else if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) { Log.Error("Shortcut change failed", ex); }
    }

    public static void SetDesktopShortcut(bool on) => SetShortcut(DesktopLink, on, Storage.ExePath);
    public static void SetStartMenuShortcut(bool on) => SetShortcut(StartMenuLink, on, Storage.ExePath);

    /// <summary>
    /// Removes shortcuts and everything <see cref="ArctoliteFootprint"/> lists as Windows integration (startup entry,
    /// Apps entry, Default apps and Open with registration, links, notification names, waiting notifications), plus
    /// all settings and data when <paramref name="removeUserData"/> (documents only with <paramref name="removeDocuments"/>),
    /// then the program folder. <paramref name="deferred"/>: called from the running app — folders in use are removed
    /// after it exits (<see cref="DataReset.RunAfterExit"/>); otherwise (the separate --uninstall process) right away.
    /// </summary>
    public static void Uninstall(bool removeUserData, bool systemEntries = true, bool removeDocuments = false, bool deferred = false)
    {
        if (systemEntries)
        {
            try { SetShortcut(StartMenuLink, false, ""); } catch { }
            try { SetShortcut(DesktopLink, false, ""); } catch { }
            try { if (File.Exists(OldStartMenuLink)) File.Delete(OldStartMenuLink); } catch { }
            try { if (File.Exists(OldDesktopLink)) File.Delete(OldDesktopLink); } catch { }
            GlassCenterShortcuts.Remove();
            StartupService.Set(false);
        }
        var items = ArctoliteFootprint.ForUninstall(DataReset.Catalog(), removeUserData, removeDocuments)
            .Where(i => systemEntries || i.Scope != FootprintScope.System).ToList();
        if (removeUserData) Log.Note("Uninstall: removing settings and data" + (removeDocuments ? " and documents" : ""));
        if (removeUserData) { Log.ErrorsEnabled = false; Log.VerboseEnabled = false; } // nothing may write (and re-create) the data folder from here on
        if (deferred)
        {
            // Windows integration goes now (it's never in use); the folders once every window has closed and saved.
            DataReset.RemoveNow(items.Where(i => i.Scope == FootprintScope.System));
            DataReset.AfterExit = new DataReset.ExitPlan(items.Where(i => i.Scope != FootprintScope.System).ToList(), RemoveProgramFolder: true, Relaunch: false);
        }
        else DataReset.Finish(items, removeProgramFolder: true, relaunchExe: null);
    }
}

/// <summary>Optional update check against a GitHub repository's latest release. Off by default; nothing else is sent.</summary>
public static class UpdateService
{
    public sealed record UpdateInfo(string Version, string Url, string Notes);

    public static async Task<(UpdateInfo? info, string message)> CheckAsync(string repo)
    {
        if (string.IsNullOrWhiteSpace(repo)) return (null, "No update source is set. Add a GitHub repository (owner/name) in Advanced settings.");
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"{Brand.Id}-UpdateCheck");
            var json = await http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest");
            using var doc = JsonDocument.Parse(json);
            var tag = doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V') ?? "";
            var url = doc.RootElement.GetProperty("html_url").GetString() ?? "";
            var notes = doc.RootElement.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            if (Version.TryParse(tag, out var remote) && Version.TryParse(Storage.Version, out var local) && remote > local)
                return (new UpdateInfo(tag, url, notes), $"{Brand.Name} {tag} is available.");
            return (null, $"You're up to date (version {Storage.Version}).");
        }
        catch (Exception ex)
        {
            return (null, "Couldn't check for updates: " + ex.Message);
        }
    }
}
