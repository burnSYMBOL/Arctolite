using Arctolite.Core.Apps.Edges;
using Arctolite.Platform;
using Arctolite.Services;
using K = Arctolite.UI.Apps.Edges.EdgesWin32;

namespace Arctolite.UI.Apps.Edges;

/// <summary>
/// Per-app edge gestures at run time: which app is in front, and the "cmd:…" (in-app command) and "keys:…"
/// (keyboard shortcut) actions, registered with <see cref="SystemActions"/> so every picker offers them.
/// </summary>
internal static class EdgesAppActions
{
    public const string CategoryInApps = "In apps", CategoryKeys = "Keys";

    static bool _done;

    public static void Register()
    {
        if (_done) return;
        _done = true;
        foreach (var c in AppCommandIds.All)
        {
            var id = c.Id;
            SystemActions.Register(new SystemAction(AppActionKeys.Command(id), c.Name, CategoryInApps, Glyph(id), () => RunCommand(id)));
        }
        foreach (var (combo, name) in KeyCombo.Presets) Ensure(AppActionKeys.Keys(combo), name);
    }

    /// <summary>Registers a "keys:…" action the first time it's seen (typed by the user, or from imported settings).</summary>
    public static bool Ensure(string? key, string? name = null)
    {
        if (!AppActionKeys.TryKeys(key, out var combo)) return false;
        var normal = AppActionKeys.Keys(combo.Text);
        if (SystemActions.Get(normal) is null)
            SystemActions.Register(new SystemAction(normal, name ?? "Press " + combo.Text, CategoryKeys, "", () => K.Chord(combo.Keys.ToArray())));
        if (normal != key && SystemActions.Get(key!) is null)
            SystemActions.Register(new SystemAction(key!, name ?? "Press " + combo.Text, CategoryKeys, "", () => K.Chord(combo.Keys.ToArray())));
        return true;
    }

    static string Glyph(string id) => id switch
    {
        AppCommandIds.PageNext or AppCommandIds.PhotoNext or AppCommandIds.Forward => "",
        AppCommandIds.PagePrevious or AppCommandIds.PhotoPrevious or AppCommandIds.Back => "",
        AppCommandIds.SeekForward => "",
        AppCommandIds.SeekBack => "",
        AppCommandIds.TrackNext => "",
        AppCommandIds.TrackPrevious => "",
        AppCommandIds.PlayPause => "",
        _ => "",
    };

    /// <summary>Runs an in-app command in the window in front: the Arctolite app's own, else the command's keys.</summary>
    public static void RunCommand(string id)
    {
        var hwnd = K.Foreground();
        if (K.IsOwn(hwnd) && AppCommands.TryRun(AppCommands.WindowFor(hwnd), id)) return;
        if (AppCommandIds.Get(id) is { } info && KeyCombo.Parse(info.FallbackKeys) is { } combo) K.Chord(combo.Keys.ToArray());
    }

    static ForegroundApp? _last;
    static IntPtr _lastHwnd;
    static DateTime _lastAt;

    /// <summary>The app in front (remembered for half a second: a swipe's live label asks many times).</summary>
    public static ForegroundApp? Foreground()
    {
        var hwnd = K.Foreground();
        if (hwnd == _lastHwnd && (DateTime.UtcNow - _lastAt).TotalMilliseconds < 500) return _last;
        _lastHwnd = hwnd;
        _lastAt = DateTime.UtcNow;
        return _last = Describe(hwnd);
    }

    public static ForegroundApp? Describe(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || K.IsShell(hwnd)) return null;
        try
        {
            if (K.IsOwn(hwnd))
            {
                var key = AppCommands.AppKeyOf(AppCommands.WindowFor(hwnd));
                return key is null ? ForegroundApp.FromExe(Storage.ExePath) : ForegroundApp.FromArctolite(key, Storage.ExePath);
            }
            int pid = K.ProcessIdOf(hwnd);
            if (pid == 0) return null;
            var (path, name) = AudioSessions.ProcessInfo(pid);
            return ForegroundApp.FromExe(path ?? name);
        }
        catch (Exception ex) { Log.Info("Edges: foreground app: " + ex.Message); return null; }
    }

    /// <summary>What a handle gesture does right now: the app in front's own action (Edges › In apps), else the handle's.</summary>
    public static string? ActionFor(EdgesConfig c, HandleConfig h, EdgeGesture g)
    {
        var app = AppGestures.Resolve(c.Apps, c.Apps.Enabled ? Foreground() : null, h.Side, g);
        return app ?? h.ActionFor(g);
    }
}
