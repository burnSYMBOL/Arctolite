namespace Arctolite.Services;

/// <summary>
/// Something a swipe, gesture, the floating button, the radial menu or Arctolite Center can do: open an app, show the
/// on-screen keyboard, start dictation, take a screenshot, start a screen recording, lock the PC…
/// </summary>
/// <param name="Key">Stable id saved in settings ("app:music", "keyboard.show", "record.toggle").</param>
/// <param name="Name">What the user sees ("Show keyboard").</param>
/// <param name="Category">"Apps", "Input", "Capture", "System", "Media", "Windows".</param>
/// <param name="Glyph">A Segoe Fluent Icons character (or "" when <see cref="Icon"/> is used).</param>
/// <param name="Run">Runs it on the UI thread.</param>
public sealed record SystemAction(string Key, string Name, string Category, string Glyph, Action Run)
{
    /// <summary>Whether it can run on this PC right now (e.g. dictation needs a microphone).</summary>
    public Func<bool>? IsAvailable { get; init; }
    /// <summary>An app's icon key (<see cref="ArctoliteAppInfo.Key"/>) to show instead of the glyph.</summary>
    public string? AppKey { get; init; }
}

/// <summary>
/// The shared list of <see cref="SystemAction"/>s. Features register theirs at start-up (Arctolite Edges' keyboard and
/// dictation, the screen recorder, …) and everything that triggers actions — edge handles, gestures, the floating
/// button, the radial menu, Arctolite Center — offers this list, so a new action shows up everywhere at once.
/// Every Arctolite app is registered as "app:&lt;key&gt;" automatically. Use from the UI thread.
/// </summary>
public static class SystemActions
{
    static readonly List<SystemAction> Items = new();
    static bool _appsAdded;

    /// <summary>Raised when an action is added or replaced.</summary>
    public static event Action? Changed;

    /// <summary>Adds an action, replacing one with the same key.</summary>
    public static void Register(SystemAction action)
    {
        EnsureApps();
        Items.RemoveAll(a => a.Key == action.Key);
        Items.Add(action);
        Changed?.Invoke();
    }

    public static IReadOnlyList<SystemAction> All
    {
        get { EnsureApps(); return Items.ToList(); }
    }

    public static SystemAction? Get(string key)
    {
        EnsureApps();
        return Items.FirstOrDefault(a => a.Key == key);
    }

    /// <summary>An action ran (from an edge handle, a gesture, Assist, Orbit…): the interactive tutorial notices.</summary>
    public static event Action<string>? Ran;

    /// <summary>Runs an action by key; false when it doesn't exist or isn't available. Never throws.</summary>
    public static bool Run(string key)
    {
        var a = Get(key);
        if (a is null || a.IsAvailable?.Invoke() == false) return false;
        try { a.Run(); }
        catch (Exception ex) { Log.Warn($"Action {key}: " + ex.Message); return false; }
        try { Ran?.Invoke(key); } catch (Exception ex) { Log.Warn("Action ran: " + ex.Message); }
        return true;
    }

    static void EnsureApps()
    {
        if (_appsAdded) return;
        _appsAdded = true;
        foreach (var app in ArctoliteApps.All)
        {
            if (!ArctoliteApps.Openers.TryGetValue(app.Key, out var open)) continue;
            Items.Add(new SystemAction("app:" + app.Key, app.Name, "Apps", "", () => open(null)) { AppKey = app.Key });
        }
    }
}

/// <summary>
/// Settings pages that features contribute to the Arctolite Edges hub (keyboard, dictation, handwriting, screen
/// recording…), and start-up hooks for resident features (edge handles, the floating button, the text-field helper).
/// Features register from a static Init() that their owner calls; the Edges hub lists the pages, and Arctolite
/// Arctolite calls <see cref="StartAll"/> once when it's idle.
/// </summary>
public static class FeatureHub
{
    public sealed record Page(string Key, string Title, string Glyph, string Blurb, Func<System.Windows.FrameworkElement> Build);

    static readonly List<Page> Pages_ = new();
    static readonly List<(string Key, Action Start, Action Stop)> Resident = new();
    static bool _started;
    /// <summary>Started ahead of <see cref="StartAll"/> by <see cref="StartEarly"/> (not started twice).</summary>
    static readonly HashSet<string> Early = new();

    public static IReadOnlyList<Page> Pages => Pages_.ToList();

    public static void AddPage(Page page) { Pages_.RemoveAll(p => p.Key == page.Key); Pages_.Add(page); }

    /// <summary>A resident feature: started by <see cref="StartAll"/> (or right away when that already ran).</summary>
    public static void AddResident(string key, Action start, Action stop)
    {
        Resident.RemoveAll(r => r.Key == key);
        Resident.Add((key, start, stop));
        if (_started) Safe(key, start);
    }

    public static void StartAll()
    {
        if (_started) return;
        _started = true;
        foreach (var r in Resident.ToList()) if (!Early.Contains(r.Key)) Safe(r.Key, r.Start);
    }

    /// <summary>
    /// 3.18: starts just these residents now (the edge handles, right after Home's first frame); the rest wait for
    /// <see cref="StartAll"/>, which won't start these again.
    /// </summary>
    public static void StartEarly(params string[] keys)
    {
        if (_started) return;
        foreach (var r in Resident.ToList())
            if (keys.Contains(r.Key) && Early.Add(r.Key)) Safe(r.Key, r.Start);
    }

    public static void StopAll()
    {
        foreach (var r in Resident.ToList()) Safe(r.Key, r.Stop);
        _started = false;
        Early.Clear();
    }

    static void Safe(string key, Action a)
    {
        try { a(); } catch (Exception ex) { Log.Warn($"Feature {key}: " + ex.Message); }
    }
}
