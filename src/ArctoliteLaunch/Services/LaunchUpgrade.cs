using System.Diagnostics;
using Arctolite.Core.Install;
using Arctolite.Platform;
using Microsoft.Win32;

namespace Arctolite.Services;

/// <summary>
/// Arctolite 3.0 is Arctolite.exe; up to 2.5 the installed copy was ArctoliteLaunch.exe (same folder,
/// %LOCALAPPDATA%\Programs\ArctoliteLaunch). Opening the new exe installs Arctolite.exe there (Updater), then
/// <see cref="TakeOver"/> moves everything that started the old exe over to it — the startup entry, Start menu and
/// desktop shortcuts, taskbar pins (the launcher's and each app's), the apps' "arctolite-…:" links that notifications
/// open, Open-with file types and the single-app uninstall entries — and removes ArctoliteLaunch.exe once it has
/// exited. Every step is safe to repeat; <see cref="StartBackgroundTidy"/> finishes anything that couldn't be done
/// at once (the old exe still running, a shortcut in use).
/// </summary>
public static class LaunchUpgrade
{
    static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static string PinnedRoot => Path.Combine(AppData, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned");
    static string StartPrograms => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs");
    static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    /// <summary>Every exe that 3.0 replaces: ArctoliteLaunch.exe, ArctoliteHome.exe and each app's own exe.</summary>
    public static IReadOnlyList<string> RetiredAppExeNames { get; } = ArctoliteApps.All.Select(a => a.ExeName).ToList();

    /// <summary>
    /// Right after Arctolite.exe was installed beside ArctoliteLaunch.exe (the main thread, STA): repoint everything,
    /// replace the old shortcuts and remove the old exe.
    /// </summary>
    public static void TakeOver()
    {
        try
        {
            var oldExe = Storage.OldInstalledExe;
            var newExe = Storage.InstalledExe;
            if (!File.Exists(newExe)) return;
            Log.Note($"{Brand.Name} {Storage.Version}: taking over from {Brand.OldExeName}.exe");
            WaitForExit(oldExe, TimeSpan.FromSeconds(8));
            Repoint(oldExe, newExe);
            ReplaceOldShortcuts(oldExe, newExe);
            RemoveOldExe(oldExe);
        }
        catch (Exception ex) { Log.Error("Taking over from the old exe", ex); }
    }

    /// <summary>
    /// The installed Arctolite.exe at start-up: a little later, on a background STA thread, finishes the move from
    /// ArctoliteLaunch.exe if anything was left, and points the apps' links and file types that still start a removed
    /// exe at this one. Cheap when there's nothing to do.
    /// </summary>
    public static void StartBackgroundTidy()
    {
        if (Storage.IsPortable || !Storage.IsInstalledCopy) return;
        var t = new Thread(() =>
        {
            try
            {
                Thread.Sleep(TimeSpan.FromSeconds(20));
                Tidy();
            }
            catch (Exception ex) { Log.Warn("Tidy: " + ex.Message); }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Arctolite tidy" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    static void Tidy()
    {
        var oldExe = Storage.OldInstalledExe;
        var self = Storage.ExePath;
        if (File.Exists(oldExe) || File.Exists(oldExe + ".old"))
        {
            Repoint(oldExe, self);
            ReplaceOldShortcuts(oldExe, self);
            if (!IsRunning(oldExe)) RemoveOldExe(oldExe);
        }
        try { if (File.Exists(Storage.InstalledExe + ".old")) File.Delete(Storage.InstalledExe + ".old"); } catch { }
        RepointRetiredRegistrations(self);
    }

    /// <summary>Everything that started <paramref name="oldExe"/> now starts <paramref name="newExe"/>.</summary>
    public static void Repoint(string oldExe, string newExe, string? newArgs = null)
    {
        RetargetLinks(oldExe, newExe, newArgs);
        // Start at sign-in.
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (run?.GetValue(Brand.Id) is string cmd && ExeNames.Repoint(cmd, oldExe, newExe) is { } moved) run.SetValue(Brand.Id, moved);
        }
        catch (Exception ex) { Log.Warn("Startup entry: " + ex.Message); }
        // The single-app uninstall entries an older Arctolite Launch's app manager wrote ("ArctoliteLaunch.exe --uninstall-app music").
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall", writable: true);
            if (root is not null)
                foreach (var name in root.GetSubKeyNames().Where(n => n.StartsWith("Arctolite.", StringComparison.OrdinalIgnoreCase)))
                {
                    using var k = root.OpenSubKey(name, writable: true);
                    if (k is null) continue;
                    foreach (var value in new[] { "UninstallString", "QuietUninstallString" })
                        if (k.GetValue(value) is string cmd && ExeNames.Repoint(cmd, oldExe, newExe) is { } moved) k.SetValue(value, moved);
                }
        }
        catch (Exception ex) { Log.Warn("Uninstall entries: " + ex.Message); }
        RepointRetiredRegistrations(newExe);
    }

    /// <summary>
    /// The apps' "arctolite-clock:" links (what notifications and the reading-plan reminders open, even with Arctolite
    /// closed) and the Player / Photos file types: any that still start a removed exe (ArctoliteLaunch.exe,
    /// ArctoliteClock.exe…) now start Arctolite.exe with the app's switch.
    /// </summary>
    public static void RepointRetiredRegistrations(string exe)
    {
        try
        {
            foreach (var app in ArctoliteApps.All)
            {
                var scheme = @"Software\Classes\arctolite-" + app.Key;
                using var cmd = Registry.CurrentUser.OpenSubKey(scheme + @"\shell\open\command", writable: true);
                if (cmd?.GetValue("") is not string current || !ExeNames.StartsRetiredExe(current, RetiredAppExeNames)) continue;
                cmd.SetValue("", ExeNames.ProtocolCommand(exe, app.Arg));
                using var icon = Registry.CurrentUser.CreateSubKey(scheme + @"\DefaultIcon");
                icon.SetValue("", $"\"{exe}\",0");
                Log.Note($"{app.Name}: its links now open {Brand.Name}");
            }
        }
        catch (Exception ex) { Log.Warn("App links: " + ex.Message); }
        AppAssociations.Player.RepointIfRetired(exe, "--player", RetiredAppExeNames);
        AppAssociations.Photos.RepointIfRetired(exe, "--photos", RetiredAppExeNames);
    }

    /// <summary>Taskbar pins (the launcher's and each app's), Start menu and desktop shortcuts that start the old exe.</summary>
    static void RetargetLinks(string oldExe, string newExe, string? newArgs)
    {
        foreach (var lnk in Links())
        {
            try
            {
                var target = Shell.ReadLink(lnk)?.Target;
                if (target is null || !string.Equals(target, oldExe, StringComparison.OrdinalIgnoreCase)) continue;
                if (Shell.RetargetLink(lnk, oldExe, newExe, newArgs)) Log.Note("Shortcut now starts " + Path.GetFileName(newExe) + ": " + lnk);
            }
            catch (Exception ex) { Log.Warn("Shortcut " + lnk + ": " + ex.Message); }
        }
    }

    /// <summary>The shortcuts that can start an Arctolite exe: taskbar pins, the Start menu (two levels) and the desktop.</summary>
    public static IEnumerable<string> Links()
    {
        var list = new List<string>();
        void Add(string dir, SearchOption depth)
        {
            try { if (Directory.Exists(dir)) list.AddRange(Directory.EnumerateFiles(dir, "*.lnk", depth)); } catch { }
        }
        Add(Path.Combine(PinnedRoot, "TaskBar"), SearchOption.TopDirectoryOnly);
        Add(Path.Combine(PinnedRoot, "ImplicitAppShortcuts"), SearchOption.AllDirectories);
        Add(StartPrograms, SearchOption.TopDirectoryOnly);
        try { if (Directory.Exists(StartPrograms)) foreach (var d in Directory.EnumerateDirectories(StartPrograms)) Add(d, SearchOption.TopDirectoryOnly); } catch { }
        Add(Desktop, SearchOption.TopDirectoryOnly);
        return list;
    }

    /// <summary>"Arctolite Launch.lnk" in the Start menu and on the desktop: gone once "Arctolite.lnk" is there.</summary>
    static void ReplaceOldShortcuts(string oldExe, string newExe)
    {
        foreach (var (oldLink, newLink) in new[]
        {
            (InstallerService.OldStartMenuLink, InstallerService.StartMenuLinkPath),
            (InstallerService.OldDesktopLink, Path.Combine(Desktop, Brand.Name + ".lnk")),
        })
        {
            try
            {
                if (!File.Exists(oldLink) || !File.Exists(newLink)) continue;
                var t = Shell.ReadLink(oldLink)?.Target;
                if (t is null || string.Equals(t, oldExe, StringComparison.OrdinalIgnoreCase) || string.Equals(t, newExe, StringComparison.OrdinalIgnoreCase))
                    File.Delete(oldLink);
            }
            catch (Exception ex) { Log.Warn("Old shortcut: " + ex.Message); }
        }
    }

    static bool IsRunning(string exe)
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            using (p)
            {
                try { if (p.Id != Environment.ProcessId && string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) return true; }
                catch { return true; } // can't tell (elevated): assume it runs
            }
        }
        return false;
    }

    static void WaitForExit(string exe, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (IsRunning(exe) && DateTime.UtcNow < until) Thread.Sleep(250);
    }

    /// <summary>Deletes the old exe; while it still runs it's renamed out of the way and deleted at a later start.</summary>
    static void RemoveOldExe(string oldExe)
    {
        try { if (File.Exists(oldExe + ".old")) File.Delete(oldExe + ".old"); } catch { }
        if (!File.Exists(oldExe)) return;
        try { File.Delete(oldExe); Log.Note($"Removed {oldExe}"); return; }
        catch { }
        try { File.Move(oldExe, oldExe + ".old", true); } catch (Exception ex) { Log.Warn("Old exe: " + ex.Message); }
    }
}
