using System.IO;
using Arctolite.Core.Settings;
using Arctolite.UI.Apps;

namespace Arctolite.Services;

/// <summary>
/// Applies one look (Light, Dark, OLED black or Match Windows) to the launcher and every Arctolite app: the launcher's
/// settings, each app's saved settings file, the settings of apps open right now (so their next save keeps it), and
/// look.json, which an app that has never been opened starts from. Each app can still pick its own look afterwards.
/// </summary>
public static class AllAppLooks
{
    static readonly List<WeakReference<object>> Live = new();
    static readonly object Gate = new();
    static AppLook? _default;
    static bool _defaultRead;

    static string Root => Storage.AppsRoot;
    static string DefaultPath => Path.Combine(Root, "look.json");

    /// <summary>
    /// Called by <see cref="AppHost.Load{T}"/> for every settings object it hands out. <paramref name="fresh"/>: there
    /// was no file, so the app starts with the look chosen for every app (if one was).
    /// </summary>
    public static void Loaded(object? settings, bool fresh)
    {
        if (settings is not (IAppLookSettings or ITextLookSettings)) return;
        try
        {
            if (fresh && Default is { } look) LookForAll.ApplyTo(settings, look);
            lock (Gate)
            {
                Live.RemoveAll(w => !w.TryGetTarget(out _));
                Live.Add(new WeakReference<object>(settings));
            }
        }
        catch (Exception ex) { Log.Warn("App look: " + ex.Message); }
    }

    /// <summary>The look chosen for every app, or null (never chosen).</summary>
    public static AppLook? Default
    {
        get
        {
            lock (Gate)
            {
                if (!_defaultRead)
                {
                    _defaultRead = true;
                    try { _default = File.Exists(DefaultPath) ? LookForAll.ReadDefault(File.ReadAllText(DefaultPath)) : null; }
                    catch (Exception ex) { Log.Warn("look.json: " + ex.Message); }
                }
                return _default;
            }
        }
    }

    /// <summary>
    /// Sets <paramref name="look"/> everywhere. The caller saves the launcher's settings (<see cref="DataService.SettingsUpdated"/>).
    /// Open apps keep drawing their old look until they're reopened (their saved look is already the new one).
    /// </summary>
    public static void Apply(AppSettings s, AppLook look)
    {
        look = Looks.Normalize(look);
        LookForAll.ApplyToLauncher(s, look);
        lock (Gate)
        {
            _default = look;
            _defaultRead = true;
            foreach (var w in Live)
                if (w.TryGetTarget(out var o)) LookForAll.ApplyTo(o, look);
        }
        try
        {
            Directory.CreateDirectory(Root);
            WriteSafely(DefaultPath, LookForAll.WriteDefault(look));
        }
        catch (Exception ex) { Log.Warn("look.json: " + ex.Message); }
        foreach (var app in ArctoliteApps.All)
        {
            var dir = Path.Combine(Root, app.Pascal);
            if (!Directory.Exists(dir)) continue;
            string[] files;
            try { files = Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly); }
            catch (Exception ex) { Log.Warn($"{app.Name} look: " + ex.Message); continue; }
            foreach (var f in files)
            {
                try
                {
                    // Settings files are small; libraries, caches and histories aren't (and have no look).
                    if (new FileInfo(f).Length > 256 * 1024) continue;
                    var changed = LookForAll.ApplyToJson(File.ReadAllText(f), look);
                    if (changed is not null) WriteSafely(f, changed);
                }
                catch (Exception ex) { Log.Warn($"{app.Name} look ({Path.GetFileName(f)}): " + ex.Message); }
            }
        }
    }

    static void WriteSafely(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, true);
    }
}
