using System.Diagnostics;
using Arctolite.Core.Install;
using Arctolite.Platform;
using Microsoft.Win32;

namespace Arctolite.Services;

/// <summary>An earlier separate copy found on this PC, and what of it can be removed.</summary>
public sealed record FoundLegacy(LegacyInstall Install, bool HasFiles, bool HasUninstallEntry, IReadOnlyList<string> Shortcuts)
{
    public string Name => Install.Name;
}

/// <summary>
/// The separate copies earlier versions installed that Arctolite 3.0 makes redundant: the 2.4/2.5 single apps that
/// Arctolite Home's app manager put in %LOCALAPPDATA%\Programs\Arctolite\&lt;App&gt; (each with an Apps &amp; features
/// entry and a Start menu shortcut), and Arctolite Home itself (%LOCALAPPDATA%\Programs\ArctoliteHome). On the first
/// run of 3.0 Arctolite offers once to remove them. Only what is verifiably that install is touched (the exact
/// folder, shortcuts that start its exe, the entry whose location is that folder); every app's data stays, and so
/// does Arctolite Home's.
/// </summary>
public static class LegacyApps
{
    static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly LegacyLayout Layout = new(LocalAppData);
    static IEnumerable<(string key, string pascal, string name)> Apps => ArctoliteApps.All.Select(a => (a.Key, a.Pascal, a.Name));
    static IEnumerable<string> Pascals => ArctoliteApps.All.Select(a => a.Pascal);
    const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static string StartPrograms => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs");
    static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    // ───────── the one-time offer ─────────

    static string OfferedMarker => Path.Combine(Storage.DataDir, "legacy-apps-offered-3.0");

    /// <summary>The offer was shown (or there was nothing to offer) once already.</summary>
    public static bool Offered => File.Exists(OfferedMarker);

    public static void MarkOffered()
    {
        try { Directory.CreateDirectory(Storage.DataDir); File.WriteAllText(OfferedMarker, Storage.Version); } catch { }
    }

    // ───────── finding them ─────────

    /// <summary>The earlier copies on this PC (files, entry or shortcut still there). Off the UI thread: registry, disk, shortcuts.</summary>
    public static List<FoundLegacy> Detect()
    {
        var found = new List<FoundLegacy>();
        if (Storage.IsPortable) return found;
        foreach (var c in Layout.Candidates(Apps))
        {
            try
            {
                bool files = Layout.IsRemovableFolder(c.Folder, Pascals) && (File.Exists(c.Exe) || Directory.Exists(c.Folder));
                bool entry = UninstallEntryIsIts(c);
                var links = ShortcutsTo(c);
                if (files || entry || links.Count > 0) found.Add(new FoundLegacy(c, files, entry, links));
            }
            catch (Exception ex) { Log.Warn($"Looking for {c.Name}: " + ex.Message); }
        }
        return found;
    }

    static bool UninstallEntryIsIts(LegacyInstall c)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(UninstallRoot + c.UninstallKey);
            if (k is null) return false;
            return LegacyLayout.UninstallEntryMatches(c, k.GetValue("InstallLocation") as string, k.GetValue("UninstallString") as string);
        }
        catch { return false; }
    }

    /// <summary>Its Start menu and desktop shortcuts: only the ones that start its exe.</summary>
    static List<string> ShortcutsTo(LegacyInstall c)
    {
        var names = new List<string> { c.LinkName };
        if (c.Kind == LegacyKind.Home) names.Add("Arctolite Center (Arctolite Home).lnk");
        var list = new List<string>();
        foreach (var dir in new[] { StartPrograms, Desktop })
            foreach (var n in names)
            {
                var lnk = Path.Combine(dir, n);
                if (File.Exists(lnk) && LegacyLayout.IsExpectedExe(c, Shell.ReadLink(lnk)?.Target)) list.Add(lnk);
            }
        return list;
    }

    // ───────── removing them ─────────

    /// <summary>
    /// Removes one earlier copy: closes it, retargets taskbar pins to Arctolite (with the app's switch), deletes its
    /// shortcuts, Apps &amp; features entry, startup entry and install folder, and points its links and file types at
    /// Arctolite. Its data stays. Returns null when done, or what couldn't be removed. Off the UI thread (STA).
    /// </summary>
    public static string? Remove(FoundLegacy f)
    {
        var c = f.Install;
        var exe = c.Exe;
        var self = PinService.PinTarget;
        string? problem = null;
        try
        {
            Close(exe);
            // Pins and other shortcuts that start it now start Arctolite (the app's switch, so the pin opens that app).
            var app = c.Kind == LegacyKind.App ? ArctoliteApps.All.FirstOrDefault(a => a.Key == c.Key) : null;
            foreach (var lnk in f.Shortcuts) TryDeleteFile(lnk);
            LaunchUpgrade.Repoint(exe, self, app?.Arg ?? "");

            if (f.HasUninstallEntry)
                try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRoot + c.UninstallKey, false); } catch (Exception ex) { Log.Warn($"{c.Name} entry: " + ex.Message); }

            using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
            {
                foreach (var name in new[] { "ArctoliteHome", "ArctoliteEdges" })
                {
                    if (run?.GetValue(name) is not string cmd || !LegacyLayout.IsExpectedExe(c, ExeNames.CommandExe(cmd))) continue;
                    run.DeleteValue(name, false);
                    // Edges (or Home) started at sign-in: Arctolite does now, so the edge handles still appear then.
                    if (Storage.IsInstalledCopy && !StartupService.IsEnabled()) StartupService.Set(true);
                }
            }

            if (c.Kind == LegacyKind.Home) RepointUninstallEntriesFromHome(exe, self);

            if (f.HasFiles && Layout.IsRemovableFolder(c.Folder, Pascals))
            {
                try { if (Directory.Exists(c.Folder)) Directory.Delete(c.Folder, true); }
                catch (Exception ex)
                {
                    Log.Warn($"{c.Name} folder: " + ex.Message);
                    problem = $"{c.Name}'s folder is still in use ({c.Folder}). Restart the PC, then delete it.";
                }
            }
            Log.Note($"Removed the separate {c.Name} (its data stays)");
        }
        catch (Exception ex)
        {
            Log.Error($"Removing {c.Name}", ex);
            problem = $"{c.Name} couldn't be removed completely: {ex.Message}";
        }
        return problem;
    }

    /// <summary>Single-app entries that Arctolite Home would have uninstalled now go through Arctolite.exe.</summary>
    static void RepointUninstallEntriesFromHome(string homeExe, string self)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(UninstallRoot.TrimEnd('\\'), writable: true);
            if (root is null) return;
            foreach (var name in root.GetSubKeyNames().Where(n => n.StartsWith("Arctolite.", StringComparison.OrdinalIgnoreCase)))
            {
                using var k = root.OpenSubKey(name, writable: true);
                if (k is null) continue;
                foreach (var value in new[] { "UninstallString", "QuietUninstallString" })
                    if (k.GetValue(value) is string cmd && ExeNames.Repoint(cmd, homeExe, self) is { } moved) k.SetValue(value, moved);
            }
        }
        catch (Exception ex) { Log.Warn("Uninstall entries: " + ex.Message); }
    }

    /// <summary>Asks the copy at <paramref name="exe"/> to close, then ends it (only processes started from that exe).</summary>
    static void Close(string exe)
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            using (p)
            {
                try
                {
                    if (p.Id == Environment.ProcessId || !string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase)) continue;
                    p.CloseMainWindow();
                    if (!p.WaitForExit(4000)) { p.Kill(); p.WaitForExit(3000); }
                }
                catch (Exception ex) { Log.Warn($"Closing {exe}: " + ex.Message); }
            }
        }
    }

    static void TryDeleteFile(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (Exception ex) { Log.Warn("Shortcut: " + ex.Message); } }

    /// <summary>
    /// "Arctolite.exe --uninstall-app music [--quiet]": Settings › Apps › Uninstall on a single app an earlier
    /// Arctolite Home or Arctolite Launch installed. Removes that separate copy only; its data stays (Arctolite uses it).
    /// </summary>
    public static int RunUninstallCommand(string[] args)
    {
        int i = Array.FindIndex(args, a => a.Equals("--uninstall-app", StringComparison.OrdinalIgnoreCase));
        var key = i >= 0 && i + 1 < args.Length ? args[i + 1].ToLowerInvariant() : "";
        var found = Detect().FirstOrDefault(f => f.Install.Kind == LegacyKind.App && f.Install.Key == key);
        var name = ArctoliteApps.All.FirstOrDefault(a => a.Key == key)?.Name ?? "This app";
        bool quiet = args.Any(a => a.Equals("--quiet", StringComparison.OrdinalIgnoreCase));
        if (found is null)
        {
            // Nothing left of it: just drop a stale entry for that key.
            if (ArctoliteApps.All.FirstOrDefault(a => a.Key == key) is { } app)
                try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRoot + "Arctolite." + app.Pascal, false); } catch { }
            return 0;
        }
        if (!quiet)
        {
            int answer = Native.MessageBox(IntPtr.Zero,
                $"Remove the separate copy of {name}?\n\n{name} stays built into {Brand.Name}, with all its data.",
                $"Uninstall {name}", 0x1 /*MB_OKCANCEL*/ | 0x20);
            if (answer != 1) return 1;
        }
        var err = Remove(found);
        if (!quiet) Native.MessageBox(IntPtr.Zero, err ?? $"The separate copy of {name} has been removed. It's still in {Brand.Name}.", name, err is null ? 0x40u : 0x30u);
        return err is null ? 0 : 1;
    }
}
