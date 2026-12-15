using System.Diagnostics;
using Arctolite.Core.Install;
using Microsoft.Win32;

namespace Arctolite.Services;

/// <summary>
/// Removes what <see cref="ArctoliteFootprint"/> lists. Folders in use while Arctolite runs (WebView2 profiles, the
/// media engine, open logs) are removed after it has exited: <see cref="RunAfterExit"/> (from Program.Main, once the
/// windows are closed and have saved) deletes what it can, and a short cmd script finishes the rest a few seconds
/// later, then removes the program folder (uninstall) or starts Arctolite fresh (Reset everything).
/// </summary>
public static class DataReset
{
    public static FootprintRoots Roots() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Path.GetTempPath(),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        Storage.IsPortable ? Storage.DataDir : null,
        Storage.IsPortable ? PortableAppsRoot() : null);

    /// <summary>
    /// A pre-3.8 portable copy still keeps its apps' data in the shared %LOCALAPPDATA%\Arctolite: that folder is only
    /// this copy's to delete when no installed Arctolite on this PC uses it too (else its notes and mail would go).
    /// </summary>
    static string? PortableAppsRoot()
    {
        try
        {
            var root = Path.GetFullPath(Storage.AppsRoot);
            bool shared = !root.StartsWith(Path.GetFullPath(Storage.DataDir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
            if (shared && (File.Exists(Storage.InstalledExe) || File.Exists(Storage.OldInstalledExe))) return null;
            return root;
        }
        catch { return null; }
    }

    /// <summary>The whole footprint on this PC (pure: nothing is touched).</summary>
    public static List<FootprintItem> Catalog()
    {
        var types = DefaultAppRegistration.Types();
        return ArctoliteFootprint.All(Roots(), ArctoliteApps.All.Select(a => a.Pascal),
            DefaultApps.KeysToRemove(types), DefaultApps.RegisteredNamesToRemove(), DefaultApps.ProgIdsToRemove(types));
    }

    /// <summary>Is it there? (Disk and registry: call off the UI thread.)</summary>
    public static bool Exists(FootprintItem i)
    {
        try
        {
            switch (i.Kind)
            {
                case FootprintKind.Folder: return Directory.Exists(i.Path);
                case FootprintKind.TempPrefix: return TempMatches(i).Any();
                case FootprintKind.RegistryKey: using (var k = Registry.CurrentUser.OpenSubKey(i.Path)) return k is not null;
                case FootprintKind.RegistryValue: using (var k = Registry.CurrentUser.OpenSubKey(i.Path)) return k?.GetValueNames().Contains(i.Name, StringComparer.OrdinalIgnoreCase) == true;
                case FootprintKind.RegistryKeyPrefix: using (var k = Registry.CurrentUser.OpenSubKey(i.Path)) return k?.GetSubKeyNames().Any(n => n.StartsWith(i.Name!, StringComparison.OrdinalIgnoreCase)) == true;
                default: return true;
            }
        }
        catch { return false; }
    }

    static IEnumerable<string> TempMatches(FootprintItem i)
    {
        var dir = Path.GetDirectoryName(i.Path);
        var prefix = Path.GetFileName(i.Path);
        if (dir is null || !Directory.Exists(dir)) return Enumerable.Empty<string>();
        return Directory.EnumerateDirectories(dir, prefix + "*");
    }

    /// <summary>The confirmation's lines for these items (only what's there). Off the UI thread.</summary>
    public static Task<List<string>> DescribeAsync(IEnumerable<FootprintItem> items) => Task.Run(() => ArctoliteFootprint.Describe(items.ToList(), Exists));

    /// <summary>Removes the registry parts now (they're never in use) and returns the folders to delete.</summary>
    public static List<string> RemoveNow(IEnumerable<FootprintItem> items)
    {
        var folders = new List<string>();
        var roots = Roots();
        foreach (var i in items)
        {
            try
            {
                switch (i.Kind)
                {
                    case FootprintKind.Folder:
                        if (ArctoliteFootprint.IsSafeFolder(i.Path, roots)) folders.Add(i.Path);
                        break;
                    case FootprintKind.TempPrefix:
                        folders.AddRange(TempMatches(i).Where(d => ArctoliteFootprint.IsSafeFolder(d, roots)));
                        break;
                    case FootprintKind.RegistryKey:
                        Registry.CurrentUser.DeleteSubKeyTree(i.Path, false);
                        break;
                    case FootprintKind.RegistryValue:
                        using (var k = Registry.CurrentUser.OpenSubKey(i.Path, writable: true)) k?.DeleteValue(i.Name!, false);
                        break;
                    case FootprintKind.RegistryKeyPrefix:
                        using (var k = Registry.CurrentUser.OpenSubKey(i.Path, writable: true))
                            if (k is not null)
                                foreach (var n in k.GetSubKeyNames().Where(n => n.StartsWith(i.Name!, StringComparison.OrdinalIgnoreCase)))
                                    try { k.DeleteSubKeyTree(n, false); } catch { }
                        break;
                    case FootprintKind.OpenWithValues:
                        RemoveOpenWith(i.Name!);
                        break;
                    case FootprintKind.ScheduledNotifications:
                        RemoveScheduledNotifications();
                        break;
                }
            }
            catch (Exception ex) { Log.Warn($"Removing {i.Path} {i.Name}: " + ex.Message); }
        }
        return folders;
    }

    static void RemoveOpenWith(string progId)
    {
        using var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes");
        if (classes is null) return;
        foreach (var ext in classes.GetSubKeyNames().Where(n => n.StartsWith('.')))
        {
            try
            {
                using var owp = classes.OpenSubKey(ext + @"\OpenWithProgids", writable: true);
                if (owp?.GetValueNames().Contains(progId, StringComparer.OrdinalIgnoreCase) == true) owp.DeleteValue(progId, false);
                // The class default Arctolite set for a type nothing else opened (DefaultAppRegistration, 3.16).
                using var ek = classes.OpenSubKey(ext, writable: true);
                if (ek?.GetValue("") is string cur && cur.Equals(progId, StringComparison.OrdinalIgnoreCase)) ek.DeleteValue("", false);
            }
            catch { }
        }
    }

    static void RemoveScheduledNotifications()
    {
        foreach (var app in ArctoliteApps.All)
        {
            try
            {
                var notifier = Windows.UI.Notifications.ToastNotificationManager.CreateToastNotifier(app.AppUserModelId);
                foreach (var t in notifier.GetScheduledToastNotifications()) notifier.RemoveFromSchedule(t);
            }
            catch { }
        }
    }

    /// <summary>Deletes the folders, file by file, retrying files in use until <paramref name="within"/>. Returns what's left.</summary>
    public static List<string> DeleteFolders(IEnumerable<string> folders, TimeSpan within)
    {
        var left = folders.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
        var until = DateTime.UtcNow + within;
        while (left.Count > 0)
        {
            foreach (var d in left.ToList())
            {
                try { DeleteTree(d); } catch { }
                if (!Directory.Exists(d)) left.Remove(d);
            }
            if (left.Count == 0 || DateTime.UtcNow > until) break;
            Thread.Sleep(400);
        }
        return left;
    }

    /// <summary>
    /// Deletes a folder's contents and the folder, never following a symbolic link or junction: a link (the folder
    /// itself or anything inside it) is removed as a link, so nothing outside the folder is ever touched.
    /// </summary>
    static void DeleteTree(string dir)
    {
        var info = new DirectoryInfo(dir);
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) { info.Delete(false); return; }
        foreach (var e in info.EnumerateFileSystemInfos())
        {
            try
            {
                if (e is DirectoryInfo sub)
                {
                    if (sub.Attributes.HasFlag(FileAttributes.ReparsePoint)) sub.Delete(false); // the link only
                    else DeleteTree(sub.FullName);
                }
                else { e.Attributes = FileAttributes.Normal; e.Delete(); }
            }
            catch { }
        }
        info.Delete(false);
    }

    /// <summary>What to do once the app has exited (set by Uninstall or Reset everything).</summary>
    public sealed record ExitPlan(List<FootprintItem> Items, bool RemoveProgramFolder, bool Relaunch);

    public static ExitPlan? AfterExit { get; set; }

    /// <summary>
    /// Program.Main, after the app has shut down: removes the plan's items, hands anything still in use to a
    /// cleanup script, and removes the program folder or starts Arctolite again.
    /// </summary>
    public static void RunAfterExit()
    {
        if (AfterExit is not { } plan) return;
        AfterExit = null;
        Log.ErrorsEnabled = false; // nothing may write (and re-create) the data folder from here on
        Log.VerboseEnabled = false;
        Finish(plan.Items, plan.RemoveProgramFolder, plan.Relaunch ? Storage.ExePath : null);
    }

    /// <summary>The fresh copy waits for this one to have exited (it still holds the single-instance lock).</summary>
    static string RelaunchArgs => $"--after {Environment.ProcessId} --show";

    /// <summary>Removes <paramref name="items"/> now, as far as possible, and schedules the rest.</summary>
    public static void Finish(List<FootprintItem> items, bool removeProgramFolder, string? relaunchExe)
    {
        var folders = RemoveNow(items);
        var left = DeleteFolders(folders, TimeSpan.FromSeconds(6));
        string? program = removeProgramFolder && Storage.IsInstalledCopy ? Storage.InstallDir : null;
        if (left.Count == 0 && program is null)
        {
            if (relaunchExe is not null) try { Process.Start(new ProcessStartInfo(relaunchExe, RelaunchArgs) { UseShellExecute = true }); } catch { }
            return;
        }
        try
        {
            var script = Path.Combine(Path.GetTempPath(), $"arctolite-cleanup-{Guid.NewGuid():N}.cmd");
            File.WriteAllText(script, ArctoliteFootprint.CleanupScript(left, program, relaunchExe, relaunchExe is null ? null : RelaunchArgs));
            // /s /c ""path"": cmd strips exactly the outer pair, so a path with spaces or & ( ) ^ still runs; /d skips
            // any AutoRun. Started in %TEMP% so the cmd window doesn't hold the program folder open.
            Process.Start(new ProcessStartInfo("cmd.exe", $"/d /s /c \"\"{script}\"\"")
            {
                CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetTempPath(),
            });
        }
        catch { }
    }
}
