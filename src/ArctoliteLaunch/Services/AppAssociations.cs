using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Arctolite.Services;

/// <summary>
/// Lets Windows offer one of our apps for a set of file types (like an installer would): it appears in "Open with"
/// and in Settings › Apps › Default apps, where Windows asks you to confirm it as the default (apps aren't allowed
/// to take over file types silently). Per user, no administrator rights.
/// </summary>
public sealed record AppAssociations(string ProgId, string AppKey, string AppName, string RegisteredName, string TypeName, string Description, Func<IEnumerable<string>> Extensions)
{
    public static readonly AppAssociations Player = new("ArctolitePlayer.Media", @"Software\ArctolitePlayer", "Arctolite Player", "ArctolitePlayer",
        "Video or music (Arctolite Player)", "Plays every video and song, with big touch controls.", () => PlayerEngine.AllExtensions);

    public static readonly AppAssociations Photos = new("ArctolitePhotos.Image", @"Software\ArctolitePhotos", "Arctolite Photos", "ArctolitePhotos",
        "Picture (Arctolite Photos)", "Your photos, like on an iPhone: pinch to zoom, swipe through, favorites and albums.", () => PhotoLibrary.ImageExtensions);

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr a, IntPtr b);

    /// <param name="exe">The program to run.</param>
    /// <param name="argsBeforeFile">Arguments before the file (Arctolite Launch needs "--player" / "--photos").</param>
    public bool Register(string exe, string argsBeforeFile, string? iconFile)
    {
        if (Storage.IsPortable) return false; // a portable copy leaves Windows' file types alone
        try
        {
            string command = $"\"{exe}\" {(argsBeforeFile.Length > 0 ? argsBeforeFile + " " : "")}\"%1\"";
            using (var prog = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId))
            {
                prog.SetValue("", TypeName);
                prog.SetValue("FriendlyTypeName", TypeName);
                using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue("", (iconFile ?? exe) + ",0");
                // The name "Open with" shows (otherwise Windows would show the exe's name, e.g. Arctolite Launch).
                using (var app = prog.CreateSubKey("Application"))
                {
                    app.SetValue("ApplicationName", AppName);
                    app.SetValue("ApplicationIcon", (iconFile ?? exe) + ",0");
                    app.SetValue("ApplicationDescription", Description);
                }
                using (var open = prog.CreateSubKey(@"shell\open")) open.SetValue("FriendlyAppName", AppName);
                using var cmd = prog.CreateSubKey(@"shell\open\command");
                cmd.SetValue("", command);
            }
            using (var caps = Registry.CurrentUser.CreateSubKey(AppKey + @"\Capabilities"))
            {
                caps.SetValue("ApplicationName", AppName);
                caps.SetValue("ApplicationDescription", Description);
                using var fa = caps.CreateSubKey("FileAssociations");
                foreach (var ext in Extensions()) fa.SetValue(ext, ProgId);
            }
            // The registered name has no space, so the Default apps link needs no escaping.
            using (var reg = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications")) reg.SetValue(RegisteredName, AppKey + @"\Capabilities");
            foreach (var ext in Extensions())
                using (var owp = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids")) owp.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
            SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
            return true;
        }
        catch (Exception ex) { Log.Warn(AppName + " file types: " + ex.Message); return false; }
    }

    /// <summary>
    /// Puts the app in Explorer's right-click "Open with" for its file types, without changing any defaults. Runs at
    /// every start; it leaves the entry alone when it already points at another Arctolite.exe that still exists (e.g. a
    /// portable copy), and takes it over from a moved or deleted copy and from the exes 3.0 replaced
    /// (ArctoliteLaunch.exe, ArctolitePlayer.exe, ArctolitePhotos.exe).
    /// </summary>
    public void EnsureOpenWith(string exe, string argsBeforeFile, string? iconFile)
    {
        if (Storage.IsPortable) return;
        try
        {
            string? current;
            using (var cmd = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ProgId}\shell\open\command")) current = cmd?.GetValue("") as string;
            bool appNamed;
            using (var app = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ProgId}\Application")) appNamed = app?.GetValue("ApplicationName") is string;
            string want = $"\"{exe}\" {(argsBeforeFile.Length > 0 ? argsBeforeFile + " " : "")}\"%1\"";
            if (string.Equals(current, want, StringComparison.OrdinalIgnoreCase) && appNamed && HasAllTypes()) return;
            if (current is not null && !current.Contains(exe, StringComparison.OrdinalIgnoreCase))
            {
                // Another copy owns it: keep it if that program is still there.
                var other = current.StartsWith('"') ? current[1..Math.Max(1, current.IndexOf('"', 1))] : current.Split(' ')[0];
                if (File.Exists(other) && !Arctolite.Core.Install.ExeNames.StartsRetiredExe(current, LaunchUpgrade.RetiredAppExeNames)) return;
            }
            Register(exe, argsBeforeFile, iconFile);
        }
        catch (Exception ex) { Log.Info(AppName + " open with: " + ex.Message); }
    }

    /// <summary>
    /// The file type still starts an exe 3.0 replaced (ArctoliteLaunch.exe, or the app's own exe): point it at
    /// <paramref name="exe"/> (Windows' default-app choice is tied to the file-type name, so it carries over).
    /// </summary>
    public void RepointIfRetired(string exe, string argsBeforeFile, IEnumerable<string> retiredAppExes)
    {
        try
        {
            using var cmd = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ProgId}\shell\open\command", writable: true);
            if (cmd?.GetValue("") is not string current || !Arctolite.Core.Install.ExeNames.StartsRetiredExe(current, retiredAppExes)) return;
            cmd.SetValue("", $"\"{exe}\" {argsBeforeFile} \"%1\"");
            using var icon = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ProgId}\DefaultIcon", writable: true);
            if (icon?.GetValue("") is string i && Arctolite.Core.Install.ExeNames.StartsRetiredExe(i.Split(',')[0], retiredAppExes)) icon.SetValue("", exe + ",0");
            SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
            Log.Note($"{AppName}: file types now open {Brand.Name}");
        }
        catch (Exception ex) { Log.Warn(AppName + " file types: " + ex.Message); }
    }

    bool HasAllTypes()
    {
        foreach (var ext in Extensions())
        {
            using var k = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}\OpenWithProgids");
            if (k?.GetValue(ProgId) is null && !(k?.GetValueNames().Contains(ProgId) ?? false)) return false;
        }
        return true;
    }

    /// <summary>Windows' Default apps page for this app (choose it there for each type, or "Set default").</summary>
    public void OpenDefaultAppsSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=" + RegisteredName) { UseShellExecute = true }); }
        catch { try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); } catch { } }
    }
}
