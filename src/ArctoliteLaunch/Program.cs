using System.Diagnostics;
using Arctolite.Platform;
using Arctolite.Services;

namespace Arctolite;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        StartupWork.WatchAssemblyLoads(); // 3.18: which libraries load in the first minute (logged once, see App)
        // 3.18: background QoS hooks for Core (EcoQoS for indexing, llama-server between requests). No work at all here.
        Platform.Eco.Install();
        // A portable copy keeps the apps' data beside the exe: Arctolite AI's suite tools read it there too.
        if (Storage.AppsRoot != UI.Apps.AI.Suite.SuiteData.Default.Root) UI.Apps.AI.Suite.SuiteData.Default = new(Storage.AppsRoot);
        // Started by an "arctolite-…:" address (a toast, or a web page): nothing but that address and its app switch.
        args = UI.Apps.AI.Suite.AIArgument.LinkCommandLine(args);
        // Opened by Windows as a default app or from "Open with" without a switch (a file, folder or link): the
        // switch of the app that opens it goes in front ("C:\a.pdf" → "--reader C:\a.pdf").
        try { args = Arctolite.Core.Install.DefaultApps.Normalize(args, DefaultAppRegistration.Types(), Directory.Exists); } catch { }
        // Settings › Apps › Uninstall on a separate single app an earlier version installed (no launcher window).
        if (args.Any(a => a.Equals("--uninstall-app", StringComparison.OrdinalIgnoreCase)))
            return LegacyApps.RunUninstallCommand(args);
        LegacyRename.OldInstall? replaced = null;
        if (!args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase))) replaced = LegacyRename.MigrateLauncher();
        if (args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
            return RunUninstall(quiet: args.Any(a => a.Equals("--quiet", StringComparison.OrdinalIgnoreCase)));

        AppIdentity.SetForProcess(); // before any window: one taskbar identity for Arctolite
        // Restarted in safe mode by a copy whose window stopped responding: let that copy finish exiting first.
        int afterAt = Array.FindIndex(args, a => a.Equals("--after", StringComparison.OrdinalIgnoreCase));
        if (afterAt >= 0 && afterAt + 1 < args.Length && int.TryParse(args[afterAt + 1], out var afterPid))
            try { using var old = System.Diagnostics.Process.GetProcessById(afterPid); old.WaitForExit(15000); } catch { }
        var instance = new SingleInstance();
        try
        {
            if (!instance.IsFirst)
            {
                // A newer Arctolite Launch was opened while an older one runs: take over (that's how updating works —
                // just open the new exe). Otherwise hand our command line to the running copy.
                var running = Updater.FindRunningCopy();
                using var runningProcess = running?.process;
                if (running is not null && !Storage.IsPortable && IsFrozen(running.Value.process))
                {
                    // The running copy's window has stopped answering, so it can't show itself or exit when asked: end it.
                    Log.Note($"The running copy ({running.Value.version}) isn't responding: ending it and starting fresh");
                    try { running.Value.process.Kill(); running.Value.process.WaitForExit(5000); } catch (Exception ex) { Log.Error("Ending the frozen copy", ex); }
                    instance.Dispose();
                    instance = new SingleInstance();
                    if (!instance.IsFirst) { instance.SendToFirst(args); return 0; }
                }
                else if (running is null || Storage.IsPortable || !Updater.IsNewer(Updater.ThisVersion, running.Value.version))
                {
                    if (instance.SendToFirst(args)) return 0;
                    if (running is null || Storage.IsPortable) return 0;
                    // A copy that's still starting only listens a few seconds in (a slow first start, a double tap,
                    // several files opened at once): wait for it rather than end a healthy copy.
                    if (SendOnceListening(instance, args, running.Value.process)) return 0;
                    // Nobody is listening (a copy that failed while starting and has no window): end it and start here.
                    Log.Note($"The running copy ({running.Value.version}) isn't listening: ending it and starting fresh");
                    try { running.Value.process.Kill(); running.Value.process.WaitForExit(5000); } catch (Exception ex) { Log.Error("Ending the stuck copy", ex); }
                    instance.Dispose();
                    instance = new SingleInstance();
                    if (!instance.IsFirst) { instance.SendToFirst(args); return 0; }
                }
                else
                {
                Log.Note($"Updating: {running.Value.version} is running, this is {Updater.ThisVersion}");
                instance.SendToFirst(new[] { "--exit" }); // understood by every version
                if (!running.Value.process.WaitForExit(10000))
                {
                    // Didn't exit when asked (it may be stuck): end it, so the newer copy can take over.
                    Log.Note("The running copy didn't exit when asked: ending it");
                    try { running.Value.process.Kill(); running.Value.process.WaitForExit(5000); } catch (Exception ex) { Log.Error("Ending the old copy", ex); }
                }
                instance.Dispose();
                instance = new SingleInstance();
                if (!instance.IsFirst) { instance.SendToFirst(args); return 0; }
                }
            }

            // "--exit" (the classic uninstaller, a script) with no copy running: nothing to close, so don't start one.
            if (args.Any(a => a.Equals("--exit", StringComparison.OrdinalIgnoreCase))) return 0;

            // Replaced an installed LaunchGlass / Glass Home just now: install this copy the same way (shortcuts, start at
            // sign-in), so the installed copy takes over below — instead of running on from Downloads.
            if (replaced is not null && !Storage.IsPortable && !Storage.IsInstalledCopy)
            {
                if (InstallerService.Install(replaced.DesktopShortcut, replaced.StartMenuShortcut, replaced.StartAtLogin) is null)
                    LegacyRename.RepointOldFileTypes(Storage.InstalledExe);
            }

            // An installed copy exists and this one runs from somewhere else (e.g. Downloads):
            // newer → update the installed copy and start it; same or older → just start the installed one.
            if (Updater.HandleInstalledCopy(args, instance) is { } exitCode) return exitCode;

            LaunchUpgrade.StartBackgroundTidy(); // finishes replacing ArctoliteLaunch.exe if anything was left
            var app = new App(instance, args);
            int code = app.Run();
            UI.Player.PlayerWindow.WaitForCleanup(TimeSpan.FromSeconds(4)); // an Arctolite Player window may still be stopping VLC
            // Uninstall with "delete my settings and data", or Reset everything: now that every window has closed
            // (and saved), remove the data folders — the rest goes a few seconds later, once nothing holds them.
            try { DataReset.RunAfterExit(); } catch { }
            return code;
        }
        finally { instance.Dispose(); }
    }

    /// <summary>Called by Windows Settings › Apps › Uninstall (registered UninstallString).</summary>
    static int RunUninstall(bool quiet)
    {
        int answer = 6; // IDYES = keep settings
        if (!quiet)
        {
            answer = Native.MessageBox(IntPtr.Zero,
                $"Uninstall {Brand.Name}?\n\nYes — uninstall and keep your settings\nNo — uninstall and delete your settings" + " and all the Arctolite apps' data (notes, mail, weather places, Player's history, browser data, caches). Your voice memos in Documents are kept." + $"\nCancel — keep {Brand.Name}",
                $"Uninstall {Brand.Name}", 0x3 /*MB_YESNOCANCEL*/ | 0x20 /*MB_ICONQUESTION*/);
            if (answer == 2) return 1; // IDCANCEL
            if (answer == 7 && !ExportBeforeUninstall()) return 1; // IDNO: offer a zip of their content first
        }
        using (var instance = new SingleInstance())
        {
            if (!instance.IsFirst) instance.SendToFirst(new[] { "--exit" });
        }
        Thread.Sleep(800);
        foreach (var p in Process.GetProcessesByName(Brand.ExeName).Concat(Process.GetProcessesByName(Brand.OldExeName)).Where(p => p.Id != Environment.ProcessId))
        {
            try { if (!p.WaitForExit(2000)) p.Kill(); } catch { }
        }
        InstallerService.Uninstall(removeUserData: answer == 7 /*IDNO*/);
        if (!quiet) Native.MessageBox(IntPtr.Zero, $"{Brand.Name} has been removed.", $"{Brand.Name}", 0x40);
        return 0;
    }

    /// <summary>
    /// Windows Settings › Apps › Uninstall, deleting data: offers "Export my data" to the Desktop first (no window of
    /// our own here, so it runs right in this small process). False: the person cancelled the uninstall.
    /// </summary>
    static bool ExportBeforeUninstall()
    {
        int a = Native.MessageBox(IntPtr.Zero,
            "Export your data to the Desktop first?\n\nA zip with your notes, voice memos and transcripts, boards, highlights, calendars, reminders, saved places, podcasts, feeds and bookmarks (not caches, models or passwords). Locked notes stay encrypted.\n\nYes — export, then uninstall\nNo — uninstall without exporting\nCancel — keep " + Brand.Name,
            $"Uninstall {Brand.Name}", 0x3 /*MB_YESNOCANCEL*/ | 0x20 /*MB_ICONQUESTION*/);
        if (a == 2) return false;
        if (a != 6) return true;
        string? partial = null;
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            // Everyday formats only (boards as PNG and PDF, edited photos as JPG …), drawn on a thread of their own.
            using var renderer = new Arctolite.UI.DataExportRenderer();
            var plan = Arctolite.Core.Install.DataExport.Plan(Arctolite.Core.Install.ArctoliteFootprint.ExportRoots(DataReset.Roots(), Storage.AppsRoot), null, renderer);
            var target = Path.Combine(desktop, Arctolite.Core.Install.DataExport.DefaultFileName(DateTime.Now));
            for (int i = 2; File.Exists(target); i++) target = Path.Combine(desktop, Path.GetFileNameWithoutExtension(Arctolite.Core.Install.DataExport.DefaultFileName(DateTime.Now)) + $" ({i}).zip");
            partial = target + ".partial";
            using (var fs = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                Arctolite.Core.Install.DataExport.Write(plan, fs, DateTime.Now, Storage.Version);
            File.Move(partial, target);
            Native.MessageBox(IntPtr.Zero, $"Your data was saved to the Desktop:\n{Path.GetFileName(target)}", Brand.Name, 0x40);
            return true;
        }
        catch (Exception ex)
        {
            try { if (partial is not null) File.Delete(partial); } catch { }
            // Couldn't export: don't delete anything without asking again.
            return Native.MessageBox(IntPtr.Zero, $"Your data couldn't be exported ({ex.Message}).\n\nUninstall and delete it anyway?", $"Uninstall {Brand.Name}", 0x4 /*MB_YESNO*/ | 0x30 /*MB_ICONWARNING*/) == 6;
        }
    }

    /// <summary>
    /// Keeps trying to hand <paramref name="args"/> to a running copy that started less than 45 s ago (it may still be
    /// starting). False once it has exited or is older than that without listening.
    /// </summary>
    static bool SendOnceListening(SingleInstance instance, string[] args, System.Diagnostics.Process running)
    {
        try
        {
            while (!running.HasExited && DateTime.Now - running.StartTime < TimeSpan.FromSeconds(45))
            {
                Thread.Sleep(1000);
                if (instance.SendToFirst(args)) return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// The running copy has had a window that hasn't answered Windows for a while (not just busy for a moment): checked
    /// twice, two seconds apart.
    /// </summary>
    static bool IsFrozen(System.Diagnostics.Process p)
    {
        try
        {
            if (p.HasExited || p.MainWindowHandle == IntPtr.Zero) return false;
            if (p.Responding) return false;
            Thread.Sleep(2000);
            p.Refresh();
            return !p.HasExited && !p.Responding;
        }
        catch { return false; }
    }
}
