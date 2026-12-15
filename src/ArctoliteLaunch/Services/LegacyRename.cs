using System.Diagnostics;

namespace Arctolite.Services;

/// <summary>
/// The apps used to be called LaunchGlass, Glass Home, Glass Files, Glass Player, Glass Photos and Glass Browser. The
/// first time a renamed app starts it takes over the old one's settings, and the launchers remove the old installed
/// copy (its Start menu entry, startup entry and Apps registration) so there aren't two launchers.
/// Runs before anything else touches the data folder.
/// </summary>
public static class LegacyRename
{
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>What the old installed copy had, so the new one is installed the same way.</summary>
    public sealed record OldInstall(bool DesktopShortcut, bool StartMenuShortcut, bool StartAtLogin);

    /// <summary>
    /// For the launcher. Returns how the old copy was installed when it was
    /// replaced just now (the caller installs the new one the same way), or null.
    /// </summary>
    public static OldInstall? MigrateLauncher()
    {
        try
        {
            var exeDir = Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "";
            // Portable copy: the old data folder beside the exe.
            MoveDir(Path.Combine(exeDir, Brand.LegacyId + "Data"), Path.Combine(exeDir, Brand.Id + "Data"));
            if (File.Exists(Path.Combine(exeDir, Brand.LegacyId + ".portable")) && !File.Exists(Path.Combine(exeDir, Brand.Id + ".portable")))
                try { File.Move(Path.Combine(exeDir, Brand.LegacyId + ".portable"), Path.Combine(exeDir, Brand.Id + ".portable")); } catch { }

            var oldData = Path.Combine(Local, Brand.LegacyId);
            var newData = Path.Combine(Local, Brand.Id);
            // Only the settings decide whether this already happened: another Arctolite app may have created the new
            // folder for its log first.
            if (!Directory.Exists(oldData) || File.Exists(Path.Combine(newData, "settings.json")) || File.Exists(Path.Combine(newData, "layout.json"))) return null;

            // The old installed copy uninstalls itself (closing it if it's running) but keeps its settings, which
            // then move here. Remember how it was set up first, so the new one is installed the same way.
            var oldExe = Path.Combine(Local, "Programs", Brand.LegacyId, Brand.LegacyId + ".exe");
            OldInstall? old = null;
            if (File.Exists(oldExe) && !string.Equals(oldExe, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            {
                old = new OldInstall(
                    File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), LegacyName + ".lnk")),
                    File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", LegacyName + ".lnk")),
                    RunKeyHas(Brand.LegacyId));
                try
                {
                    using var p = Process.Start(new ProcessStartInfo(oldExe, "--uninstall --quiet") { UseShellExecute = false, CreateNoWindow = true });
                    p?.WaitForExit(20000);
                }
                catch { }
            }
            // An old copy still running from elsewhere (e.g. Downloads) would keep writing its folder.
            foreach (var p in Process.GetProcessesByName(Brand.LegacyId))
                try { using (p) { p.CloseMainWindow(); if (!p.WaitForExit(3000)) p.Kill(); } } catch { }
            MoveDir(oldData, newData);
            ResetPinPrompt(Path.Combine(newData, "settings.json"));
            return old;
        }
        catch { return null; }
    }

    const string LegacyName = "LaunchGlass";

    static bool RunKeyHas(string name)
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            return k?.GetValue(name) is string;
        }
        catch { return false; }
    }

    /// <summary>The old taskbar pin pointed at the old exe: offer to pin the new one once.</summary>
    static void ResetPinPrompt(string settingsFile)
    {
        try
        {
            if (!File.Exists(settingsFile)) return;
            var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(settingsFile));
            if (root?["General"] is System.Text.Json.Nodes.JsonObject general)
            {
                general["PinPromptDone"] = false;
                File.WriteAllText(settingsFile, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch { }
    }

    /// <summary>
    /// Pictures, videos and music made to open with the old built-in Glass Photos / Glass Player keep Windows' choice
    /// (it's tied to the old file-type name) — that name now starts the new app instead of the removed old exe.
    /// </summary>
    public static void RepointOldFileTypes(string exe)
    {
        foreach (var (progId, arg) in new[] { ("GlassPhotos.Image", "--photos"), ("GlassPlayer.Media", "--player") })
        {
            try
            {
                using var cmd = Microsoft.Win32.Registry.CurrentUser.OpenSubKey($@"Software\Classes\{progId}\shell\open\command", writable: true);
                if (cmd?.GetValue("") is not string current) continue;
                // Only the ones that pointed at the old LaunchGlass (not a separate Glass Photos exe that still exists).
                if (!current.Contains(@"\LaunchGlass\LaunchGlass.exe", StringComparison.OrdinalIgnoreCase)) continue;
                cmd.SetValue("", $"\"{exe}\" {arg} \"%1\"");
                using var icon = Microsoft.Win32.Registry.CurrentUser.OpenSubKey($@"Software\Classes\{progId}\DefaultIcon", writable: true);
                icon?.SetValue("", exe + ",0");
            }
            catch { }
        }
    }

    /// <summary>For an Arctolite app on its own: its old settings folder (e.g. %LOCALAPPDATA%\GlassBrowser).</summary>
    public static void MigrateApp(string oldName, string newName)
    {
        try { MoveDir(Path.Combine(Local, oldName), Path.Combine(Local, newName)); } catch { }
    }

    static void MoveDir(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        if (!Directory.Exists(to))
        {
            try { Directory.Move(from, to); return; }
            catch { }
        }
        // In use or on another drive: copy instead (the old folder stays behind).
        try
        {
            foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
            Directory.CreateDirectory(to);
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                try { File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)), false); } catch { }
        }
        catch { }
    }
}
