using System.Runtime.InteropServices;
using Arctolite.Core.Files;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Arctolite.Services;

/// <summary>
/// Arctolite Files' cloud folders: finds OneDrive (personal and work), Google Drive, Dropbox, iCloud Drive, Box and any
/// other Windows cloud-files sync root on this PC, reads a file's sync state with the Windows cloud files API
/// (cldapi: pinned / in sync), and pins or frees up files ("Always keep on this device" / "Free up space") the way
/// File Explorer and <c>attrib +P / +U</c> do, by setting the pinned / unpinned attributes the provider acts on.
/// Everything here touches the disk or registry: call it in the background.
/// </summary>
public static class CloudSync
{
    public static List<CloudFolder> Detect()
    {
        var found = new List<CloudFolder>();
        void Try(Action a) { try { a(); } catch (Exception ex) { Log.Info("Cloud folders: " + ex.Message); } }

        // OneDrive's own accounts (names like "OneDrive - Contoso").
        Try(() =>
        {
            using var accounts = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts");
            if (accounts is null) return;
            foreach (var name in accounts.GetSubKeyNames())
            {
                using var acc = accounts.OpenSubKey(name);
                if (acc?.GetValue("UserFolder") is not string folder || !Directory.Exists(folder)) continue;
                bool work = name.StartsWith("Business", StringComparison.OrdinalIgnoreCase);
                var display = acc.GetValue("DisplayName") as string;
                found.Add(new CloudFolder(work ? (string.IsNullOrWhiteSpace(display) ? "OneDrive (work or school)" : "OneDrive - " + display) : "OneDrive", folder,
                    work ? CloudProvider.OneDriveWork : CloudProvider.OneDrive, true));
            }
        });
        foreach (var (env, work) in new[] { ("OneDriveConsumer", false), ("OneDriveCommercial", true), ("OneDrive", false) })
            Try(() =>
            {
                if (Environment.GetEnvironmentVariable(env) is { Length: > 0 } p && Directory.Exists(p))
                    found.Add(new CloudFolder(work ? "OneDrive (work or school)" : "OneDrive", p, work ? CloudProvider.OneDriveWork : CloudProvider.OneDrive, true));
            });

        // Every cloud-files sync root registered for this user (Google Drive in mirror mode, Dropbox, iCloud, Box, Nextcloud…).
        Try(() =>
        {
            var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
            using var roots = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager");
            if (roots is null || sid is null) return;
            foreach (var id in roots.GetSubKeyNames())
            {
                using var users = roots.OpenSubKey(id + @"\UserSyncRoots");
                if (users?.GetValue(sid) is not string path || !Directory.Exists(path)) continue;
                var (provider, name) = CloudFolders.FromSyncRootId(id);
                found.Add(new CloudFolder(name, path, provider, true));
            }
        });

        // Dropbox (also when it isn't a sync root).
        foreach (var dir in new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData })
            Try(() =>
            {
                var info = Path.Combine(Environment.GetFolderPath(dir), "Dropbox", "info.json");
                if (File.Exists(info)) found.AddRange(CloudFolders.ParseDropboxInfo(File.ReadAllText(info)).Where(f => Directory.Exists(f.Path)));
            });

        // Google Drive for desktop's own drive (G: "Google Drive"), and the older folders.
        Try(() =>
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady || !string.Equals(d.VolumeLabel, "Google Drive", StringComparison.OrdinalIgnoreCase)) continue;
                    var my = Path.Combine(d.RootDirectory.FullName, "My Drive");
                    found.Add(new CloudFolder("Google Drive", Directory.Exists(my) ? my : d.RootDirectory.FullName, CloudProvider.GoogleDrive, false));
                }
                catch { }
            }
        });
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var (folder, name, provider) in new[] { ("Google Drive", "Google Drive", CloudProvider.GoogleDrive), ("My Drive", "Google Drive", CloudProvider.GoogleDrive), ("iCloudDrive", "iCloud Drive", CloudProvider.ICloud), ("Box", "Box", CloudProvider.Box) })
            Try(() => { var p = Path.Combine(home, folder); if (Directory.Exists(p)) found.Add(new CloudFolder(name, p, provider, false)); });

        return CloudFolders.Merge(found);
    }

    // ───────── per-file state (cloud files API) ─────────

    [DllImport("cldapi.dll")] static extern int CfGetPlaceholderInfo(SafeFileHandle handle, int infoClass, byte[] buffer, uint length, out uint returned);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    static bool _noCldApi;

    /// <summary>
    /// The placeholder's pin state (0 unspecified, 1 pinned, 2 unpinned, 3 excluded, 4 inherit) and whether it's in
    /// sync (1) or not (0); null when it isn't a cloud file or the API isn't there. Never downloads the file.
    /// </summary>
    public static (int pin, int inSync)? PlaceholderInfo(string path)
    {
        if (_noCldApi) return null;
        const uint FILE_READ_ATTRIBUTES = 0x80, SHARE_ALL = 7, OPEN_EXISTING = 3, FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        try
        {
            using var h = CreateFile(path, FILE_READ_ATTRIBUTES, SHARE_ALL, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
            if (h.IsInvalid) return null;
            var buf = new byte[1024];
            int hr = CfGetPlaceholderInfo(h, 0 /* CF_PLACEHOLDER_INFO_BASIC */, buf, (uint)buf.Length, out _);
            const int ERROR_MORE_DATA = unchecked((int)0x800700EA);
            if (hr != 0 && hr != ERROR_MORE_DATA) return null;
            return (BitConverter.ToInt32(buf, 0), BitConverter.ToInt32(buf, 4));
        }
        catch (DllNotFoundException) { _noCldApi = true; return null; }
        catch (EntryPointNotFoundException) { _noCldApi = true; return null; }
        catch { return null; }
    }

    /// <summary>
    /// "Always keep on this device" (true) or "Free up space" (false) for files and folders (everything inside a
    /// folder too). The provider then downloads or frees the files in its own time. Returns how many were changed.
    /// </summary>
    public static int SetPin(IReadOnlyList<string> paths, bool keep, CancellationToken ct)
    {
        int changed = 0;
        void One(string p)
        {
            try
            {
                var a = File.GetAttributes(p);
                var b = CloudFolders.WithPin(a, keep);
                if (a != b) { File.SetAttributes(p, b); changed++; }
            }
            catch (Exception ex) { Log.Info("Cloud pin: " + ex.Message); }
        }
        foreach (var p in paths)
        {
            ct.ThrowIfCancellationRequested();
            One(p);
            if (!Directory.Exists(p)) continue;
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
            int n = 0;
            foreach (var e in Directory.EnumerateFileSystemEntries(p, "*", opts))
            {
                if ((++n & 63) == 0) ct.ThrowIfCancellationRequested();
                One(e);
                if (n > 200_000) break;
            }
        }
        return changed;
    }
}
