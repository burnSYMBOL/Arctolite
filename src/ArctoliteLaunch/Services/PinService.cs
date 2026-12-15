using System.Runtime.InteropServices;
using Arctolite.Platform;

namespace Arctolite.Services;

/// <summary>
/// Taskbar and Start menu presence. Windows doesn't let ordinary desktop apps pin themselves silently, so:
///  • Start menu: a shortcut in the user's Start menu Programs folder (shows under All apps and in Start search);
///  • Taskbar: ask Windows through TaskbarManager where it's allowed; otherwise a guide window walks the user through
///    the one right-click it takes, and detects when the pin appears.
/// </summary>
public static class PinService
{
    static string PinnedDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");

    /// <summary>The exe a pin should point at: the installed copy when there is one (a portable copy: always itself).</summary>
    public static string PinTarget => !Storage.IsPortable && File.Exists(Storage.InstalledExe) ? Storage.InstalledExe : Storage.ExePath;

    public static bool IsInStartMenu => InstallerService.HasStartMenuShortcut;

    public static void AddToStartMenu(bool on) => InstallerService.SetShortcut(InstallerService.StartMenuLinkPath, on, PinTarget);

    /// <summary>True when a taskbar pin points at Arctolite Launch (installed or this copy).</summary>
    public static bool IsPinnedToTaskbar()
    {
        try
        {
            if (!Directory.Exists(PinnedDir)) return false;
            foreach (var lnk in Directory.EnumerateFiles(PinnedDir, "*.lnk"))
            {
                var t = Shell.ReadLink(lnk)?.Target;
                if (t is null) continue;
                if (string.Equals(t, Storage.ExePath, StringComparison.OrdinalIgnoreCase) || string.Equals(t, Storage.InstalledExe, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch (Exception ex) { Log.Warn("Pin check: " + ex.Message); }
        return false;
    }

    /// <summary>
    /// Taskbar pins made before Arctolite Launch had its own app ID would show as a second button next to the running
    /// app. Give them the app ID so pin and window are one button again. Cheap; runs once at startup.
    /// </summary>
    public static void RepairPins()
    {
        try
        {
            if (!Directory.Exists(PinnedDir)) return;
            foreach (var lnk in Directory.EnumerateFiles(PinnedDir, "*.lnk"))
            {
                var t = Shell.ReadLink(lnk)?.Target;
                if (t is null) continue;
                if (string.Equals(t, Storage.ExePath, StringComparison.OrdinalIgnoreCase) || string.Equals(t, Storage.InstalledExe, StringComparison.OrdinalIgnoreCase))
                    Shell.SetLinkAppId(lnk, AppIdentity.AppId);
            }
        }
        catch (Exception ex) { Log.Warn("Pin repair: " + ex.Message); }
    }

    /// <summary>
    /// Asks Windows to pin Arctolite Launch (shows Windows' own confirmation). Returns true/false for the user's answer, or
    /// null when Windows doesn't offer this to the app (the common case for unpackaged apps): use the guide instead.
    /// </summary>
    public static async Task<bool?> TryRequestTaskbarPinAsync()
    {
        if (Storage.IsPortable) return false; // a portable copy doesn't pin itself
        try
        {
            if (!Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.UI.Shell.TaskbarManager")) return null;
            var tm = Windows.UI.Shell.TaskbarManager.GetDefault();
            if (tm is null || !tm.IsSupported || !tm.IsPinningAllowed) return null;
            if (await tm.IsCurrentAppPinnedAsync()) return true;
            return await tm.RequestPinCurrentAppAsync();
        }
        catch (Exception ex)
        {
            Log.Info("TaskbarManager unavailable: " + ex.Message);
            return null;
        }
    }

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    /// <summary>Opens the Start menu (presses the Windows key).</summary>
    public static void OpenStartMenu()
    {
        const byte VK_LWIN = 0x5B; const uint KEYUP = 0x2;
        keybd_event(VK_LWIN, 0, 0, UIntPtr.Zero);
        keybd_event(VK_LWIN, 0, KEYUP, UIntPtr.Zero);
    }
}
