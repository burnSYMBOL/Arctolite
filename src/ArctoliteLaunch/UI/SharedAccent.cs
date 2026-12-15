using System.IO;
using System.Windows;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.UI.Apps;

namespace Arctolite.UI;

/// <summary>
/// Arctolite Launch's accent choice, shared with every standalone Arctolite app through
/// %LOCALAPPDATA%\Arctolite\accent.json (2.5 kept it in frosted.json, which is still read when there's no accent.json).
/// The default is black (#000000) since 3.11; Arctolite blue (#15CEEB) before.
/// </summary>
public static class SharedAccent
{
    static string Dir => Arctolite.Services.Storage.AppsRoot; // %LOCALAPPDATA%\Arctolite, or next to the exe for a portable copy
    static string FilePath => Path.Combine(Dir, "accent.json");
    static string OldFile => Path.Combine(Dir, "frosted.json");

    /// <summary>The saved choice; null when the file exists but can't be read right now (another app is replacing it).</summary>
    static AccentPrefs? TryRead()
    {
        for (int i = 0; ; i++)
        {
            try
            {
                if (File.Exists(FilePath)) return Looks.ReadAccent(File.ReadAllText(FilePath));
                return File.Exists(OldFile) ? Looks.ReadAccent(File.ReadAllText(OldFile)) : new AccentPrefs();
            }
            catch (Exception) when (i < 3) { Thread.Sleep(15); }
            catch { return null; }
        }
    }

    /// <summary>Arctolite Launch: publishes its accent choice so every standalone Arctolite app uses the same colour.</summary>
    public static void Save(GeneralSettings g)
    {
        var want = new AccentPrefs(g.AccentMode.ToString(), g.AccentColor);
        if (File.Exists(FilePath) && TryRead() == want) return;
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(tmp, Looks.WriteAccent(want));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) { Log.Warn("Shared accent: " + ex.Message); }
    }

    /// <summary>
    /// A standalone app: takes Arctolite Launch's accent choice (if it saved one) before <see cref="Theme.Apply"/>, and
    /// follows later changes to it.
    /// </summary>
    public static void Load(GeneralSettings g)
    {
        Apply(TryRead(), g);
        Watch();
    }

    static void Apply(AccentPrefs? p, GeneralSettings g)
    {
        if (p is null) return;
        if (p.AccentMode is not null && Enum.TryParse<AccentMode>(p.AccentMode, true, out var m) && Enum.IsDefined(m)) g.AccentMode = m;
        if (p.AccentColor is not null) g.AccentColor = p.AccentColor;
    }

    static FileSystemWatcher? _watcher;

    /// <summary>Arctolite Launch changed the accent: this app's colours follow (on the UI thread).</summary>
    static void Watch()
    {
        if (_watcher is not null) return;
        try
        {
            Directory.CreateDirectory(Dir);
            _watcher = new FileSystemWatcher(Dir, "accent.json") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
            void Reload() => Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (TryRead() is not { } p || Theme.Last is not { } all) return;
                var before = (all.General.AccentMode, all.General.AccentColor);
                Apply(p, all.General);
                if (before != (all.General.AccentMode, all.General.AccentColor)) Theme.Apply(all);
            });
            _watcher.Changed += (_, _) => Reload();
            _watcher.Created += (_, _) => Reload();
            _watcher.Renamed += (_, _) => Reload();
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.Warn("Shared accent watcher: " + ex.Message); }
    }
}
