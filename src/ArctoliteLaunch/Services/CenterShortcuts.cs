using System.Windows;
using System.Windows.Shell;
using Arctolite.Platform;

namespace Arctolite.Services;

/// <summary>
/// One-click ways to Arctolite Center outside the launcher:
///  • a "Arctolite Center" shortcut (Start menu and desktop) with its own app ID, so pinning it gives Arctolite Center its
///    own taskbar button;
///  • tasks in Arctolite Launch's taskbar right-click menu (jump list): Arctolite Center, window switcher, settings.
/// Both start Arctolite Launch with an argument, which the running copy handles instantly.
/// </summary>
public static class GlassCenterShortcuts
{
    public const string AppId = $"{Brand.Id}.GlassCenter";
    const string LinkName = "Arctolite Center.lnk";
    static string StartLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", LinkName);
    static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), LinkName);

    public static bool Exists => File.Exists(StartLink) || File.Exists(DesktopLink);

    /// <summary>Creates the Start menu and desktop shortcuts. Returns the desktop shortcut's path (to show it), or null.</summary>
    public static string? Create()
    {
        if (Storage.IsPortable) return null; // a portable copy adds no shortcuts
        try
        {
            var exe = PinService.PinTarget;
            var icon = AppIdentity.EnsureIconFile();
            Shell.CreateLink(StartLink, exe, "--center", Path.GetDirectoryName(exe), "Brightness, sound, Wi-Fi, Bluetooth and media", icon, AppId);
            Shell.CreateLink(DesktopLink, exe, "--center", Path.GetDirectoryName(exe), "Brightness, sound, Wi-Fi, Bluetooth and media", icon, AppId);
            return DesktopLink;
        }
        catch (Exception ex) { Log.Error("Arctolite Center shortcut", ex); return null; }
    }

    public static void Remove()
    {
        foreach (var p in new[] { StartLink, DesktopLink }) { try { if (File.Exists(p)) File.Delete(p); } catch { } }
    }

    /// <summary>Right-click Arctolite Launch on the taskbar: Arctolite Center, Open windows, Settings.</summary>
    public static void ApplyJumpList(Application app)
    {
        try
        {
            var exe = PinService.PinTarget;
            var icon = AppIdentity.EnsureIconFile();
            var list = new JumpList();
            JumpTask Task(string title, string args, string desc) => new()
            {
                Title = title, Arguments = args, Description = desc, ApplicationPath = exe,
                IconResourcePath = icon ?? exe, IconResourceIndex = 0, WorkingDirectory = Path.GetDirectoryName(exe),
            };
            list.JumpItems.Add(Task("Arctolite Center", "--center", "Brightness, sound, Wi-Fi, Bluetooth and media"));
            list.JumpItems.Add(Task("Open windows", "--windows", "Switch between windows with live previews"));
            if (Brand.HasCompanions)
            {
                list.JumpItems.Add(Task("Arctolite Files", "--files", "Touch-friendly files: copy, move and paste, with two panes when you want them"));
                list.JumpItems.Add(Task("Arctolite Player", "--player", "Play any video or song, with big touch controls"));
                list.JumpItems.Add(Task("Arctolite Photos", "--photos", "Your photos like on an iPhone: pinch to zoom, swipe through"));
                list.JumpItems.Add(Task("Arctolite Browser", "--browser", "The web like Safari on an iPhone"));
            }
            list.JumpItems.Add(Task("Settings", "--settings", $"{Brand.Name} settings"));
            list.ShowFrequentCategory = false;
            list.ShowRecentCategory = false;
            JumpList.SetJumpList(app, list);
            list.Apply();
        }
        catch (Exception ex) { Log.Warn("Jump list: " + ex.Message); }
    }
}
