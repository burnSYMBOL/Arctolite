using System.Diagnostics;
using System.Runtime.InteropServices;
using Arctolite.Core.Apps.Browser;
using Arctolite.Platform;

namespace Arctolite.Services.Browser;

/// <summary>
/// iCloud for Windows' "iCloud Passwords" app: found in the Start menu's apps (shell:AppsFolder, read on an STA thread),
/// opened for the user so they can copy a login into the page. Arctolite never sees, keeps or types the password.
/// </summary>
public static class ICloudPasswordsApp
{
    static string? _appId; // cached once found (not when missing: it may be installed later)

    /// <summary>iCloud for Windows is installed: its password helper is registered, or its Passwords app is in Start.</summary>
    public static Task<bool> InstalledAsync() => Task.Run(() => NativeBridge.HostInstalled(KnownExtensions.ICloudHost) || FindAppId() is not null);

    /// <summary>Opens iCloud Passwords; without iCloud for Windows, its Microsoft Store page. False when neither opened.</summary>
    public static async Task<bool> OpenAsync()
    {
        var id = await Task.Run(FindAppId);
        try
        {
            if (id is not null) { Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + id) { UseShellExecute = false }); return true; }
            Process.Start(new ProcessStartInfo(KnownExtensions.ICloudStoreUrl) { UseShellExecute = true });
            return false;
        }
        catch (Exception ex) { Log.Info("iCloud Passwords: " + ex.Message); return false; }
    }

    /// <summary>The Apps-folder id of "iCloud Passwords" (cached), looked up on a short-lived STA thread (shell COM rule).</summary>
    static string? FindAppId()
    {
        if (_appId is not null) return _appId;
        string? found = null;
        var th = new Thread(() =>
        {
            try
            {
                foreach (var item in Shell.Children("shell:AppsFolder"))
                {
                    try
                    {
                        var name = Shell.DisplayName(item, SIGDN.NORMALDISPLAY);
                        if (found is null && name is not null && name.Replace(" ", "").Equals("iCloudPasswords", StringComparison.OrdinalIgnoreCase))
                            found = Shell.DisplayName(item, SIGDN.PARENTRELATIVEPARSING);
                    }
                    finally { Marshal.ReleaseComObject(item); }
                }
            }
            catch (Exception ex) { Log.Info("iCloud Passwords lookup: " + ex.Message); }
        }) { IsBackground = true, Name = "iCloud Passwords lookup" };
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join(TimeSpan.FromSeconds(10));
        _appId = found;
        return found;
    }
}
