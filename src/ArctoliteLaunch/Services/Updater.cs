using System.Diagnostics;

using Arctolite.Platform;

namespace Arctolite.Services;

/// <summary>
/// Updating = opening a newer Arctolite exe (Arctolite.exe; up to 2.5 ArctoliteLaunch.exe). No uninstall needed: the new copy closes the running one, installs
/// itself over the installed copy (keeping shortcuts, startup and all settings) and starts it.
/// </summary>
public static class Updater
{
    public static Version ThisVersion { get; } = Parse(Storage.Version) ?? new Version(1, 0, 0);

    public static Version? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Split('+')[0].Trim();
        return Version.TryParse(s, out var v) ? new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build)) : null;
    }

    public static bool IsNewer(Version a, Version b) => a.CompareTo(b) > 0;

    /// <summary>
    /// The Arctolite version inside an exe. Builds made on a Mac have no Windows version stamp, so this reads the
    /// single-file bundle's manifest (stored uncompressed near the end: "Arctolite/3.0.0", or "ArctoliteLaunch/2.5.1"
    /// in ArctoliteLaunch.exe up to 2.5) — which every build has, including 1.0.0. A Windows version stamp is used
    /// when present.
    /// </summary>
    public static Version? VersionOf(string exe)
    {
        try
        {
            using var fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long len = fs.Length, start = Math.Max(0, len - 4 * 1024 * 1024);
            fs.Position = start;
            var buf = new byte[len - start];
            fs.ReadExactly(buf);
            if (Arctolite.Core.Install.ExeNames.VersionInBundleText(System.Text.Encoding.UTF8.GetString(buf)) is { } v) return Parse(v);
        }
        catch { }
        try
        {
            var fvi = FileVersionInfo.GetVersionInfo(exe);
            if (fvi.ProductName?.Contains($"{Brand.Name}", StringComparison.OrdinalIgnoreCase) == true)
                return Parse(fvi.ProductVersion) ?? Parse(fvi.FileVersion);
        }
        catch { }
        return null;
    }

    /// <summary>
    /// The running Arctolite this copy would hand over to: same user session, Arctolite.exe or the old ArctoliteLaunch.exe
    /// (not ArctoliteFiles.exe or another Arctolite* exe, not a setup program), not a portable copy (those run separately). Only an unambiguous single match counts — with several
    /// candidates nothing is closed, so the wrong copy can never be shut down.
    /// </summary>
    public static (Process process, string path, Version version)? FindRunningCopy()
    {
        int self = Environment.ProcessId, session = Process.GetCurrentProcess().SessionId;
        var found = new List<(Process process, string path, Version version)>();
        foreach (var p in Process.GetProcesses())
        {
            bool keep = false;
            try
            {
                if (p.Id != self && p.SessionId == session && Arctolite.Core.Install.ExeNames.IsLauncherProcess(p.ProcessName)
                    && p.MainModule?.FileName is { } path
                    && !IsPortableExe(path) && VersionOf(path) is { } v)
                {
                    found.Add((p, path, v));
                    keep = true;
                }
            }
            catch { /* access denied (e.g. elevated): skip */ }
            if (!keep) p.Dispose();
        }
        if (found.Count == 1) return found[0];
        foreach (var f in found) f.process.Dispose();
        return null;
    }

    /// <summary>A portable copy (marker, data folder or name; <see cref="Arctolite.Core.Install.PortableMode"/>): those run separately.</summary>
    static bool IsPortableExe(string path) =>
        Arctolite.Core.Install.PortableMode.IsPortableDir(Path.GetDirectoryName(path), Path.GetFileName(path), File.Exists, Directory.Exists, Storage.InstallDir);

    /// <summary>
    /// Runs before the app starts. Returns an exit code when this process should stop (it started or updated the
    /// installed copy), or null to carry on normally.
    /// </summary>
    public static int? HandleInstalledCopy(string[] args, SingleInstance instance)
    {
        try
        {
            if (Storage.IsInstalledCopy || Storage.IsPortable) return null;
            // Up to 2.5 the installed copy was ArctoliteLaunch.exe: Arctolite.exe takes its place (LaunchUpgrade).
            bool oldOnly = !File.Exists(Storage.InstalledExe) && File.Exists(Storage.OldInstalledExe);
            if (!oldOnly && !File.Exists(Storage.InstalledExe)) return null;
            if (args.Any(a => a.Equals("--no-redirect", StringComparison.OrdinalIgnoreCase))) return null;
            var installed = VersionOf(oldOnly ? Storage.OldInstalledExe : Storage.InstalledExe) ?? new Version(0, 0, 0);
            if (oldOnly || IsNewer(ThisVersion, installed))
            {
                Log.Note($"Updating the installed copy from {installed} to {ThisVersion}");
                var err = InstallerService.Install(InstallerService.HasDesktopShortcut, InstallerService.HasStartMenuShortcut, StartupService.IsEnabled());
                if (err is not null)
                {
                    // 3.21.3: says plainly what happens now and what to do.
                    Native.MessageBox(IntPtr.Zero, $"{Brand.Name} couldn't install version {ThisVersion} over version {installed}:\n\n" + err
                        + $"\n\nVersion {ThisVersion} will run this time from where you opened it, with all your settings. Version {installed} stays installed. "
                        + $"To try the update again, close {Brand.Name} and open this file again in a minute (a restart of the PC frees anything still holding the old version).",
                        $"{Brand.Name} update", 0x30);
                    return null;
                }
                LaunchUpgrade.TakeOver(); // ArctoliteLaunch.exe → Arctolite.exe: shortcuts, pins, links, the old exe
            }
            // Start the installed copy (now up to date) and step aside.
            instance.Dispose();
            Process.Start(new ProcessStartInfo(Storage.InstalledExe, "--show") { UseShellExecute = true, WorkingDirectory = Storage.InstallDir });
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error("Update check failed", ex);
            return null;
        }
    }
}
