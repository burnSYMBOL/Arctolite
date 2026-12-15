using System.ComponentModel;
using System.Diagnostics;
using Arctolite.Core.Discovery;
using Arctolite.Core.Models;
using Arctolite.Platform;
using Microsoft.Win32;

namespace Arctolite.Services;

public sealed record LaunchResult(bool Ok, string? Error = null, bool Cancelled = false);

/// <summary>Starts apps and shortcuts, and implements the per-app shell actions (file location, properties, uninstall).</summary>
public sealed class LaunchService
{
    public LaunchResult Launch(AppEntry e, bool asAdmin = false)
    {
        try
        {
            if (e.IsCustom && !ShortcutValidator.TryValidate(e, out var why)) return new(false, why);
            if (asAdmin)
            {
                if (!CanRunAsAdmin(e)) return new(false, "This app can't be started as administrator.");
                var file = e.Kind == EntryKind.ShellApp ? e.ExecutablePath! : e.Target;
                return Start(new ProcessStartInfo(file, e.Arguments ?? "") { UseShellExecute = true, Verb = "runas", WorkingDirectory = WorkDir(e, file) });
            }

            switch (e.Kind)
            {
                case EntryKind.ShellApp:
                    return Start(new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + e.Target) { UseShellExecute = true });

                case EntryKind.Executable:
                case EntryKind.File:
                case EntryKind.Folder:
                case EntryKind.NetworkLocation:
                    if (!e.Target.StartsWith(@"\\") && !File.Exists(e.Target) && !Directory.Exists(e.Target))
                        return new(false, $"\"{e.Name}\" can't be found. It may have been moved or uninstalled.");
                    return Start(new ProcessStartInfo(e.Target, e.Arguments ?? "") { UseShellExecute = true, WorkingDirectory = WorkDir(e, e.Target) });

                case EntryKind.Script:
                    if (!File.Exists(e.Target)) return new(false, "The script file can't be found.");
                    if (e.Target.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
                    {
                        // Runs under the user's PowerShell execution policy; Arctolite Launch never bypasses it.
                        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = true, WorkingDirectory = WorkDir(e, e.Target) };
                        psi.ArgumentList.Add("-NoProfile");
                        psi.ArgumentList.Add("-File");
                        psi.ArgumentList.Add(e.Target);
                        psi.UseShellExecute = false;
                        if (!string.IsNullOrWhiteSpace(e.Arguments)) foreach (var a in SplitArgs(e.Arguments)) psi.ArgumentList.Add(a);
                        return Start(psi);
                    }
                    return Start(new ProcessStartInfo(e.Target, e.Arguments ?? "") { UseShellExecute = true, WorkingDirectory = WorkDir(e, e.Target) });

                case EntryKind.Website:
                case EntryKind.Uri:
                    return Start(new ProcessStartInfo(e.Target) { UseShellExecute = true });

                case EntryKind.WebApp:
                    var edge = FindEdge();
                    if (edge is null) return Start(new ProcessStartInfo(e.Target) { UseShellExecute = true });
                    var wpsi = new ProcessStartInfo(edge) { UseShellExecute = false };
                    wpsi.ArgumentList.Add("--app=" + e.Target);
                    return Start(wpsi);

                case EntryKind.ControlPanel:
                    if (e.Target.StartsWith("control", StringComparison.OrdinalIgnoreCase))
                    {
                        var rest = e.Target.Length > 7 ? e.Target[7..].TrimStart('.', 'e', 'x', 'E', 'X').Trim() : "";
                        return Start(new ProcessStartInfo("control.exe", rest) { UseShellExecute = true });
                    }
                    return Start(new ProcessStartInfo(e.Target) { UseShellExecute = true });

                case EntryKind.RemoteDesktop:
                    if (e.Target.EndsWith(".rdp", StringComparison.OrdinalIgnoreCase))
                        return Start(new ProcessStartInfo(e.Target) { UseShellExecute = true });
                    var rpsi = new ProcessStartInfo("mstsc.exe") { UseShellExecute = false };
                    rpsi.ArgumentList.Add("/v:" + e.Target);
                    return Start(rpsi);
            }
            return new(false, "Unknown shortcut type.");
        }
        catch (Exception ex)
        {
            Log.Error("Launch failed for " + e.Id, ex);
            return new(false, ex.Message);
        }
    }

    static LaunchResult Start(ProcessStartInfo psi)
    {
        try
        {
            Process.Start(psi)?.Dispose();
            return new(true);
        }
        catch (Win32Exception w) when (w.NativeErrorCode == 1223) // the user said No to UAC
        {
            return new(false, null, Cancelled: true);
        }
        catch (Win32Exception w)
        {
            return new(false, w.Message);
        }
    }

    static string WorkDir(AppEntry e, string file)
    {
        if (!string.IsNullOrEmpty(e.WorkingDirectory) && Directory.Exists(e.WorkingDirectory)) return e.WorkingDirectory;
        try { return Path.GetDirectoryName(file) ?? ""; } catch { return ""; }
    }

    static IEnumerable<string> SplitArgs(string s)
    {
        var cur = new System.Text.StringBuilder();
        bool q = false;
        foreach (var c in s)
        {
            if (c == '"') { q = !q; continue; }
            if (c == ' ' && !q) { if (cur.Length > 0) { yield return cur.ToString(); cur.Clear(); } continue; }
            cur.Append(c);
        }
        if (cur.Length > 0) yield return cur.ToString();
    }

    static string? FindEdge()
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var k = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe");
                if (k?.GetValue(null) is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
            }
            catch { }
        }
        return null;
    }

    public static bool CanRunAsAdmin(AppEntry e) =>
        !e.IsPackaged && e.Kind switch
        {
            EntryKind.ShellApp => e.ExecutablePath is not null,
            EntryKind.Executable or EntryKind.Script => true,
            _ => false,
        };

    public static string? FileLocation(AppEntry e) => e.Kind switch
    {
        EntryKind.ShellApp => e.ExecutablePath,
        EntryKind.Executable or EntryKind.File or EntryKind.Script or EntryKind.Folder => e.Target,
        _ => e.ExecutablePath,
    };

    public bool OpenFileLocation(AppEntry e)
    {
        var path = FileLocation(e);
        if (path is null || (!File.Exists(path) && !Directory.Exists(path))) return false;
        Shell.OpenFolderAndSelect(path);
        return true;
    }

    public bool ShowProperties(AppEntry e, IntPtr owner)
    {
        if (e.IsPackaged)
        {
            Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
            return true;
        }
        var path = FileLocation(e);
        if (path is null) return false;
        return Native.SHObjectProperties(owner, Native.SHOP_FILEPATH, path, null);
    }

    public static bool CanUninstall(AppEntry e) => e.IsPackaged || !string.IsNullOrWhiteSpace(e.UninstallCommand);

    /// <summary>Starts the app's own uninstaller (Win32) or opens Installed apps (Store apps). The caller confirms first.</summary>
    public LaunchResult Uninstall(AppEntry e)
    {
        if (e.IsPackaged || string.IsNullOrWhiteSpace(e.UninstallCommand))
            return Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true });
        var cmd = e.UninstallCommand.Trim();
        string file, args;
        if (cmd.StartsWith('"'))
        {
            int end = cmd.IndexOf('"', 1);
            file = cmd[1..end];
            args = cmd[(end + 1)..].Trim();
        }
        else if (cmd.StartsWith("MsiExec", StringComparison.OrdinalIgnoreCase))
        {
            int sp = cmd.IndexOf(' ');
            file = sp > 0 ? cmd[..sp] : cmd;
            args = sp > 0 ? cmd[(sp + 1)..] : "";
        }
        else
        {
            int exe = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            file = exe > 0 ? cmd[..(exe + 4)] : cmd;
            args = exe > 0 ? cmd[(exe + 4)..].Trim() : "";
        }
        return Start(new ProcessStartInfo(file, args) { UseShellExecute = true });
    }

    public void OpenUri(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Error("Open failed: " + uri, ex); }
    }
}
