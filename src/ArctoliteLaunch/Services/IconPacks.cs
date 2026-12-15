using Arctolite.Core.Models;
using Arctolite.ViewModels;

namespace Arctolite.Services;

/// <summary>
/// Icon packs: a folder of pictures named like the apps ("Google Chrome.png") or their programs ("chrome.png").
/// Names match ignoring case, spaces and punctuation; the folder and one level of subfolders are looked through.
/// </summary>
public static class IconPacks
{
    static readonly string[] Extensions = { ".png", ".ico", ".webp", ".gif", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff" };

    static string Key(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Every picture in the pack by its simplified name (PNG wins over other types for the same name).</summary>
    public static Dictionary<string, string> Index(string folder)
    {
        var map = new Dictionary<string, string>();
        try
        {
            var files = Directory.EnumerateFiles(folder, "*.*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true })
                .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .OrderBy(f => Path.GetExtension(f).Equals(".png", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .Take(5000);
            foreach (var f in files)
            {
                var k = Key(Path.GetFileNameWithoutExtension(f));
                if (k.Length > 0) map.TryAdd(k, f);
            }
        }
        catch (Exception ex) { Log.Info("Icon pack: " + ex.Message); }
        return map;
    }

    /// <summary>The pack's picture for an app: its shown name, its original name, then its program's file name.</summary>
    public static string? Match(Dictionary<string, string> pack, AppEntry app, string displayName)
    {
        foreach (var candidate in new[] { displayName, app.Name, Path.GetFileNameWithoutExtension(app.ExecutablePath ?? ""), Path.GetFileNameWithoutExtension(app.Kind == EntryKind.Executable ? app.Target : "") })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            if (pack.TryGetValue(Key(candidate), out var f)) return f;
        }
        return null;
    }

    /// <summary>Gives every listed app with a picture in the pack that picture (kept as drawn). Returns how many changed.</summary>
    public static int Apply(LauncherViewModel vm, string folder, IEnumerable<string> appIds)
    {
        var pack = Index(folder);
        if (pack.Count == 0) return 0;
        int n = 0;
        (string id, string path)? last = null;
        foreach (var id in appIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            if (vm.Library.Get(id) is not { } app) continue;
            if (Match(pack, app, vm.Library.DisplayName(app)) is not { } file) continue;
            var copy = vm.Icons.ImportCustomIcon(file);
            if (copy is null) continue;
            var o = vm.Data.User.Get(id);
            o.CustomIconPath = copy;
            o.CustomIconAsIs = true;
            vm.Icons.Invalidate(id);
            last = (id, copy);
            n++;
        }
        if (last is { } l) vm.SetCustomIcon(l.id, l.path, asIs: true); // saves once and redraws Home and the dock once
        return n;
    }

    /// <summary>The apps on Home (folders too) and in the dock.</summary>
    public static IEnumerable<string> HomeAndDock(LauncherViewModel vm) =>
        vm.Engine.Doc.AllAppIds().Concat(vm.Dock.Where(d => !LauncherViewModel.IsStack(d)));
}
