using System.Reflection;
using System.Runtime.InteropServices;
using Arctolite.Platform;

namespace Arctolite.Services;

/// <summary>
/// How Windows recognises Arctolite Launch on the taskbar. One app ID ties the running window, the Start menu shortcut
/// and a taskbar pin together, and the window's "relaunch" properties give a pin the right name, icon and target.
/// (Exes built on a Mac carry no icon of their own, so the icon is written out as a file and referenced instead.)
/// </summary>
public static class AppIdentity
{
    public const string AppId = $"{Brand.Id}.Launcher";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellPropertyStore store);

    static readonly PROPERTYKEY RelaunchCommand = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", 2);
    static readonly PROPERTYKEY RelaunchIcon = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", 3);
    static readonly PROPERTYKEY RelaunchName = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", 4);

    /// <summary>Arctolite Launch's icon as a file (in the per-user data folder).</summary>
    public static string IconFile => Path.Combine(Storage.DataDir, "Arctolite.ico");

    public static void SetForProcess()
    {
        try { SetCurrentProcessExplicitAppUserModelID(AppId); } catch (Exception ex) { Log.Warn("App ID: " + ex.Message); }
    }

    public static string? EnsureIconFile()
    {
        try
        {
            using var src = Assembly.GetExecutingAssembly().GetManifestResourceStream("Arctolite.ico");
            if (src is null) return File.Exists(IconFile) ? IconFile : null;
            if (File.Exists(IconFile) && new FileInfo(IconFile).Length == src.Length) return IconFile; // up to date
            Directory.CreateDirectory(Storage.DataDir);
            using (var dst = File.Create(IconFile + ".tmp")) src.CopyTo(dst);
            File.Move(IconFile + ".tmp", IconFile, true);
            return IconFile;
        }
        catch (Exception ex) { Log.Warn("Icon file: " + ex.Message); return File.Exists(IconFile) ? IconFile : null; }
    }

    /// <summary>Gives a window Arctolite Launch's taskbar identity: pinning it pins the installed Arctolite Launch, with its icon.</summary>
    public static void ApplyToWindow(IntPtr hwnd) => ApplyToWindow(hwnd, AppId, $"{Brand.Name}", null);

    /// <summary>
    /// A window with its own taskbar button (Arctolite Files): its own app ID, and a pin that relaunches Arctolite Launch with
    /// <paramref name="args"/>.
    /// </summary>
    public static void ApplyToWindow(IntPtr hwnd, string appId, string name, string? args)
    {
        // An Arctolite app opened inside Arctolite Launch (Files, Player …) shows and pins with its own icon.
        string? icon = null;
        if (args is not null && ArctoliteApps.All.FirstOrDefault(a => a.Arg == args) is { } app)
            try { icon = AppHost.IconFile(app); } catch { }
        ApplyToWindowRaw(hwnd, appId, name, $"\"{PinService.PinTarget}\"" + (args is null ? "" : " " + args), icon ?? EnsureIconFile());
    }

    /// <summary>Taskbar identity with an explicit relaunch command and icon file (used by the standalone Arctolite Files exe).</summary>
    public static void ApplyToWindowRaw(IntPtr hwnd, string appId, string name, string command, string? iconFile)
    {
        IShellPropertyStore? store = null;
        try
        {
            var iid = typeof(IShellPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out store) != 0 || store is null) return;
            ShellProps.SetString(store, RelaunchCommand, command);
            ShellProps.SetString(store, RelaunchName, name);
            if (iconFile is not null) ShellProps.SetString(store, RelaunchIcon, iconFile + ",0");
            ShellProps.SetString(store, Shell.PKEY_AppUserModel_ID, appId);
        }
        catch (Exception ex) { Log.Warn("Window identity: " + ex.Message); }
        finally { if (store is not null) Marshal.ReleaseComObject(store); }
    }
}
