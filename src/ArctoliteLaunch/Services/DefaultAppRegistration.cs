using System.Diagnostics;
using System.Runtime.InteropServices;
using Arctolite.Core.Install;
using Microsoft.Win32;

namespace Arctolite.Services;

/// <summary>
/// Registers Arctolite with Windows' Default apps (HKCU, see <see cref="DefaultApps"/>): written on install and first
/// run, repaired at every start (an update or a moved exe), removed on uninstall. Windows doesn't let an app make
/// itself the default, so Settings › Default apps opens Windows' page for Arctolite and shows what's default now.
/// </summary>
public static class DefaultAppRegistration
{
    public static IReadOnlyList<DefaultAppType> Types() =>
        DefaultApps.Types(PhotoLibrary.ImageExtensions, PlayerEngine.VideoExtensions, UI.Apps.Music.MusicLibrary.Extensions);

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr a, IntPtr b);

    /// <summary>Writes (or repairs) the registration for <paramref name="exe"/>. Off the UI thread. True when anything changed.</summary>
    public static bool Ensure(string exe)
    {
        if (Storage.IsPortable) return false; // a portable copy leaves Windows alone
        try
        {
            string icon = (AppIdentity.EnsureIconFile() ?? exe) + ",0";
            bool changed = false;
            foreach (var w in DefaultApps.Plan(exe, icon, Types()))
            {
                using var k = Registry.CurrentUser.CreateSubKey(w.Key);
                if (w.Name is null) continue;
                // OpenWithProgids entries are empty values of type None, like Windows' own.
                bool none = w.Key.EndsWith(@"\OpenWithProgids", StringComparison.OrdinalIgnoreCase);
                var cur = k.GetValue(w.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (none) { if (!k.GetValueNames().Contains(w.Name, StringComparer.OrdinalIgnoreCase)) { k.SetValue(w.Name, Array.Empty<byte>(), RegistryValueKind.None); changed = true; } continue; }
                if (cur is string s && s == w.Value) continue;
                k.SetValue(w.Name, w.Value ?? "");
                changed = true;
            }
            changed |= ApplyClassDefaults();
            if (changed)
            {
                SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
                Log.Note("Default apps registration written for " + exe);
            }
            return changed;
        }
        catch (Exception ex) { Log.Warn("Default apps registration: " + ex.Message); return false; }
    }

    /// <summary>Windows' current choice (UserChoice ProgId) for ".pdf" or "https"; null when none was made.</summary>
    public static string? CurrentChoice(string extOrProtocol)
    {
        try
        {
            var key = extOrProtocol.StartsWith('.')
                ? $@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{extOrProtocol}\UserChoice"
                : $@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\{extOrProtocol}\UserChoice";
            using var k = Registry.CurrentUser.OpenSubKey(key);
            if (k?.GetValue("ProgId") is string p) return p;
            // Windows 11 24H2+ keeps the newest choice here too.
            using var k2 = Registry.CurrentUser.OpenSubKey(key + "Latest");
            return k2?.GetValue("ProgId") as string ?? (k2?.OpenSubKey("ProgId")?.GetValue("ProgId") as string);
        }
        catch { return null; }
    }

    /// <summary>Each type with (how many of its checked extensions/links open in Arctolite, of how many). Off the UI thread.</summary>
    public static List<(DefaultAppType type, int ours, int total)> Statuses() =>
        Types().Select(t => { var (o, n) = DefaultApps.Status(t, CurrentChoice); return (t, o, n); }).ToList();

    /// <summary>Every type with what opens each of its extensions and links now (<see cref="DefaultAppStatus"/>). Off the UI thread.</summary>
    public static List<TypeStatus> DetailedStatuses()
    {
        var types = Types();
        var cache = new Dictionary<string, AssociationProbe>(StringComparer.OrdinalIgnoreCase);
        AssociationProbe P(string key) => cache.TryGetValue(key, out var p) ? p : cache[key] = Probe(key);
        return types.Select(t => DefaultAppStatus.Of(t, P, types)).ToList();
    }

    /// <summary>What the registry says about ".epub" or "https" (Windows' choice, class defaults, Open with entries).</summary>
    public static AssociationProbe Probe(string key)
    {
        var choice = CurrentChoice(key);
        try
        {
            if (!key.StartsWith('.'))
            {
                using var cmd = Registry.ClassesRoot.OpenSubKey(key + @"\shell\open\command");
                return new AssociationProbe(choice, ProtocolHandler: cmd?.GetValue("") is string c && c.Length > 0);
            }
            var openWith = OpenWith(Registry.CurrentUser, key).Concat(OpenWith(Registry.LocalMachine, key))
                .Distinct(StringComparer.OrdinalIgnoreCase).Where(ProgIdExists).ToList();
            return new AssociationProbe(choice, ClassDefault(Registry.CurrentUser, key), ClassDefault(Registry.LocalMachine, key), openWith);
        }
        catch { return new AssociationProbe(choice); }
    }

    static string? ClassDefault(RegistryKey hive, string ext)
    {
        try
        {
            using var k = hive.OpenSubKey(@"Software\Classes\" + ext);
            return k?.GetValue("") is string s && s.Length > 0 && ProgIdExists(s) ? s : null;
        }
        catch { return null; }
    }

    static IEnumerable<string> OpenWith(RegistryKey hive, string ext)
    {
        try
        {
            using var k = hive.OpenSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids");
            return k?.GetValueNames().Where(n => n.Length > 0).ToList() ?? new List<string>();
        }
        catch { return Array.Empty<string>(); }
    }

    static bool ProgIdExists(string progId)
    {
        try { using var k = Registry.ClassesRoot.OpenSubKey(progId); return k is not null; }
        catch { return false; }
    }

    /// <summary>
    /// The allowed part of "automatic": an extension nothing else opens gets Arctolite as its per-user class default
    /// (Windows would offer only Arctolite anyway), and gives it back once another app turns up for it. Windows'
    /// protected choice (UserChoice) is never written. True when anything changed.
    /// </summary>
    static bool ApplyClassDefaults()
    {
        var types = Types();
        var (claim, release) = DefaultAppStatus.ClassDefaults(types, Probe);
        bool changed = false;
        foreach (var w in claim)
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(w.Key);
                // Only an empty default (or one of ours) is replaced: a value naming another app's ProgID, even one
                // that's missing right now (being reinstalled), stays that app's.
                if (k.GetValue("") is string cur && cur.Length > 0 && !DefaultAppStatus.IsOurProgId(cur, types)) continue;
                if (k.GetValue("") is string same && same.Equals(w.Value, StringComparison.OrdinalIgnoreCase)) continue;
                k.SetValue("", w.Value ?? "");
                changed = true;
            }
            catch (Exception ex) { Log.Warn($"Default apps: claim {w.Key}: " + ex.Message); }
        }
        foreach (var ext in release)
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext, writable: true);
                if (k?.GetValue("") is string cur && DefaultAppStatus.IsOurProgId(cur, types)) { k.DeleteValue("", false); changed = true; }
            }
            catch (Exception ex) { Log.Warn($"Default apps: release {ext}: " + ex.Message); }
        }
        if (claim.Count + release.Count > 0) Log.Note($"Default apps: opens {claim.Count} unclaimed type(s) by itself, gave back {release.Count}");
        return changed;
    }

    /// <summary>Windows' Default apps page for Arctolite (choose it per type there, or "Set default").</summary>
    public static void OpenWindowsPage() => OpenWindowsPage(DefaultApps.SettingsUri);

    /// <summary>Windows' Default apps page for one registered app (<see cref="AppGroup.SettingsUri"/>).</summary>
    public static void OpenWindowsPage(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch { try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); } catch { } }
    }
}
