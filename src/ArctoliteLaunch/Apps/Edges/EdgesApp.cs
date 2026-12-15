using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Arctolite.Core.Apps.Edges;
using Arctolite.Services;
using Microsoft.Win32;

namespace Arctolite.UI.Apps.Edges;

/// <summary>The Edges hub window's own settings (hub.json): its look.</summary>
public sealed class EdgesHubSettings : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
}

/// <summary>
/// Arctolite Edges: edge handles with swipes and gestures, Arctolite Gestures (draw a letter or shape), the floating
/// Assist button and the Orbit radial menu, plus the settings pages other features add (keyboard, dictation,
/// handwriting, screen recording). The overlays run inside Arctolite (from 3.0 the only exe: whichever process gets
/// the overlay lock first shows them, so an older separate ArctoliteEdges.exe still running doesn't double them).
/// Settings live in settings.json, which is reloaded when it changes on disk.
/// </summary>
public static class EdgesApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("edges");

    // ───────── settings ─────────

    static EdgesConfig? _config;
    static string? _lastWritten;
    static FileSystemWatcher? _watcher;
    static DispatcherTimer? _reload, _saveSoon;

    /// <summary>Raised (UI thread) after the settings changed: saved here, or changed by the other process.</summary>
    public static event Action? ConfigChanged;
    /// <summary>Raised when the settings were replaced from disk (the other process, or an import): editors redraw.</summary>
    public static event Action? ConfigReloaded;

    static string ConfigPath => Path.Combine(AppHost.DataDir(Info), "settings.json");

    public static EdgesConfig Config
    {
        get
        {
            if (_config is null) { _config = Read(); Watch(); }
            return _config;
        }
    }

    static EdgesConfig Read()
    {
        string? json = null;
        try { if (File.Exists(ConfigPath)) json = File.ReadAllText(ConfigPath); }
        catch (Exception ex) { Log.Warn("Edges settings: " + ex.Message); }
        var notes = new List<string>();
        var c = EdgesConfigStore.Parse(json, notes);
        if (notes.Count > 0) Log.Note("Arctolite Edges settings: " + string.Join("; ", notes));
        _lastWritten = json;
        // An older file was migrated: write it back once, so the migration doesn't run again at every start.
        if (json is not null && EdgesConfigStore.FileVersion(json) is >= 0 and var v && v < EdgesConfig.CurrentVersion)
        {
            try
            {
                var text = EdgesConfigStore.Serialize(c);
                var tmp = ConfigPath + ".tmp";
                File.WriteAllText(tmp, text);
                File.Move(tmp, ConfigPath, true);
                _lastWritten = text;
            }
            catch (Exception ex) { Log.Warn("Edges settings: " + ex.Message); }
        }
        return c;
    }

    /// <summary>Writes the settings and tells the overlays.</summary>
    public static void Save()
    {
        _saveSoon?.Stop();
        Write();
        ConfigChanged?.Invoke();
    }

    /// <summary>Writes the settings without telling anyone (the Assist button remembering where it was dropped).</summary>
    internal static void SaveQuietly() => Write();

    /// <summary>Saves a moment later, so a slider being dragged doesn't write the file on every step.</summary>
    internal static void SaveSoon()
    {
        if (_saveSoon is null)
        {
            _saveSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            _saveSoon.Tick += (_, _) => Save();
        }
        _saveSoon.Stop();
        _saveSoon.Start();
    }

    static void Write()
    {
        try
        {
            var text = EdgesConfigStore.Serialize(Config);
            var tmp = ConfigPath + ".tmp";
            File.WriteAllText(tmp, text);
            File.Move(tmp, ConfigPath, true);
            _lastWritten = text;
        }
        catch (Exception ex) { Log.Warn("Edges settings: " + ex.Message); }
    }

    /// <summary>Replaces the settings (import, reset) and tells everyone.</summary>
    internal static void Replace(EdgesConfig c)
    {
        _config = c;
        Save();
        ConfigReloaded?.Invoke();
    }

    /// <summary>The settings file changed on disk (an import, another process): reload (event-driven, no polling).</summary>
    static void Watch()
    {
        if (_watcher is not null || Application.Current is null) return;
        try
        {
            var dispatcher = Application.Current.Dispatcher;
            var reload = _reload = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
            reload.Tick += (_, _) => { reload.Stop(); ReloadIfChanged(); };
            _watcher = new FileSystemWatcher(AppHost.DataDir(Info), "settings.json") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            void Poke() => dispatcher.BeginInvoke(() => { reload.Stop(); reload.Start(); });
            _watcher.Changed += (_, _) => Poke();
            _watcher.Created += (_, _) => Poke();
            _watcher.Renamed += (_, _) => Poke();
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.Warn("Edges settings watcher: " + ex.Message); }
    }

    static void ReloadIfChanged()
    {
        string? text;
        try { text = File.Exists(ConfigPath) ? File.ReadAllText(ConfigPath) : null; }
        catch { return; } // being written: another change event follows
        if (text is null || text == _lastWritten) return;
        _config = EdgesConfigStore.Parse(text);
        _lastWritten = text;
        ConfigChanged?.Invoke();
        ConfigReloaded?.Invoke();
    }

    // ───────── start-up ─────────

    static bool _init;

    /// <summary>
    /// Registers Edges' actions, the input and recording features, and the resident overlays with
    /// <see cref="FeatureHub"/> (safe to call again). Doesn't start anything by itself.
    /// </summary>
    public static void Init()
    {
        if (_init) return;
        _init = true;
        try { EdgesSystemActions.Register(); } catch (Exception ex) { Log.Warn("Edges actions: " + ex.Message); }
        try { Input.InputFeatures.Init(); } catch (Exception ex) { Log.Warn("Edges input features: " + ex.Message); }
        try { Recording.ScreenRecorder.Init(); } catch (Exception ex) { Log.Warn("Edges screen recording: " + ex.Message); }
        try { Translate.ScreenTranslate.Register(); } catch (Exception ex) { Log.Warn("Translate screen action: " + ex.Message); }
        try { AIIsland.Init(); } catch (Exception ex) { Log.Warn("AI island action: " + ex.Message); }
        FeatureHub.AddResident("edges", EdgesService.Start, EdgesService.Stop);
    }

    /// <summary>
    /// A resident part that must run in only one process (the text-field chip, the keyboard's auto-show, the recording
    /// hotkey): it starts when FeatureHub starts it AND this process owns the overlays, and stops when either ends. With
    /// two processes running Edges (an older separate copy), only the overlay owner runs it (no doubled chips or
    /// keyboards, no "hotkey already used" in the other one), and it moves over when the owner exits.
    /// </summary>
    internal static void AddOwnedResident(string key, Action start, Action stop)
    {
        bool wanted = false, running = false;
        void Sync()
        {
            bool want = wanted && EdgesService.Current?.IsRunning == true;
            if (want == running) return;
            running = want;
            try { if (want) start(); else stop(); }
            catch (Exception ex) { Log.Warn($"Feature {key}: " + ex.Message); }
        }
        EdgesService.StateChanged += Sync;
        FeatureHub.AddResident(key, () => { wanted = true; Sync(); }, () => { wanted = false; Sync(); });
    }

    /// <summary>Starts every resident feature (handles, Assist, Orbit's hotkey and the other features' parts).</summary>
    static void StartResident()
    {
        Init();
        FeatureHub.StartAll();
        HookExit();
    }

    static void HookExit()
    {
        if (Application.Current is { } app && !_exitHooked)
        {
            _exitHooked = true;
            app.Exit += (_, _) => FeatureHub.StopAll();
        }
    }

    static bool _exitHooked;

    /// <summary>Arctolite Launch: whether the launcher is on screen (Edges hides while it is, if set).</summary>
    public static Func<bool>? LauncherVisible { get; private set; }
    /// <summary>
    /// Arctolite Launch calls this when its home is shown: the Assist button (if on) is raised above it again. Safe to
    /// call any time, from the UI thread.
    /// </summary>
    public static void LauncherShown()
    {
        try { EdgesService.Current?.LauncherShown(); } catch (Exception ex) { Log.Warn("Edges: launcher shown: " + ex.Message); }
    }

    /// <summary>
    /// A handle's look changed in the settings (a slider moving): the running handles show it at once, before the
    /// settings are saved. <paramref name="previewInteraction"/> briefly shows the interaction opacity on the bar.
    /// (With an older separate ArctoliteEdges.exe owning the overlays, the saved file still carries it over.)
    /// </summary>
    internal static void LookChanged(HandleConfig h, bool previewInteraction = false)
    {
        try { EdgesService.Current?.ApplyLookLive(h, previewInteraction); } catch (Exception ex) { Log.Warn("Edges: live look: " + ex.Message); }
    }

    /// <summary>Whether the Assist button is switched on (for a Launch tile showing its state; toggle with the "edges.assist" action).</summary>
    public static bool AssistOn => Config.Enabled && Config.Assist.Enabled;

    /// <summary>Arctolite Launch: opens Arctolite Center in this process.</summary>
    public static Action? OpenCenterHook { get; private set; }
    /// <summary>Arctolite Launch: shows the launcher in this process.</summary>
    public static Action? ShowLauncherHook { get; private set; }

    /// <summary>Arctolite Launch: opens Arctolite's own Task view (the window switcher) in this process.</summary>
    public static Action? OpenSwitcherHook { get; private set; }
    /// <summary>Arctolite Launch: whether Arctolite Center is open (the top and bottom bands step aside for it).</summary>
    public static Func<bool>? CenterOpen { get; private set; }

    /// <summary>Arctolite Launch: Arctolite Center opened or closed.</summary>
    public static void CenterChanged()
    {
        try { EdgesService.Current?.UpdateVisibility(); } catch (Exception ex) { Log.Warn("Edges: Center changed: " + ex.Message); }
    }

    /// <summary>
    /// Whether an Edges band covers this edge (Edges is running, on, and has a handle there): the launcher's own
    /// Arctolite Center tab and open-windows pill then give way to it.
    /// </summary>
    public static bool OwnsEdge(EdgeSide side)
    {
        try { return EdgesService.Current?.IsRunning == true && EdgeVisibility.EdgesOwnsSide(Config, true, side); }
        catch { return false; }
    }

    /// <summary>Raised (UI thread) when the overlays started or stopped, or the settings changed (the launcher re-places its own edge panels).</summary>
    public static event Action? OverlaysChanged;

    static bool _overlayEventsHooked;

    /// <summary>Called once by Arctolite Launch when it's idle after start-up: runs Edges inside the launcher.</summary>
    /// <param name="later">
    /// 3.18: given, only the edge handles start now and the other resident features (and Messages' listener, which the
    /// launcher then starts itself) are handed to it to run a moment later; null starts everything at once (as before).
    /// </param>
    public static void StartInLaunch(Func<bool> launcherVisible, Action openCenter, Action showLauncher, Action? openSwitcher = null, Func<bool>? centerOpen = null, Action<Action>? later = null)
    {
        LauncherVisible = launcherVisible;
        OpenCenterHook = openCenter;
        ShowLauncherHook = showLauncher;
        OpenSwitcherHook = openSwitcher;
        CenterOpen = centerOpen;
        if (!_overlayEventsHooked)
        {
            _overlayEventsHooked = true;
            EdgesService.StateChanged += () => OverlaysChanged?.Invoke();
            ConfigChanged += () => OverlaysChanged?.Invoke();
        }
        if (later is null)
        {
            // Other apps' background parts that live in Arctolite Launch (new-message notifications).
            try { Messages.MessagesApp.Init(); } catch (Exception ex) { Log.Warn("Messages notifications: " + ex.Message); }
            StartResident();
            return;
        }
        // The handles (and gestures) now; everything else FeatureHub runs after Home's first frame has settled.
        Init();
        HookExit();
        FeatureHub.StartEarly("edges");
        later(FeatureHub.StartAll);
    }

    static EdgesWindow? _hub;

    /// <summary>The argument that opens the Edges window on its Assist page (the Assist tile).</summary>
    public const string AssistSection = "assist";

    /// <summary>
    /// Opens the Edges window (the handles themselves run whenever Arctolite runs). <paramref name="arg"/> may name a
    /// page to show ("assist", "gestures", "orbit"…).
    /// </summary>
    public static void Open(string? arg)
    {
        // 3.18 review: opened before start-up got to Edges: its handles and extras (hotkeys, keyboard…) start now.
        StartupWork.RunNow("Edges handles");
        StartupWork.RunNow("Edges extras");
        Init();
        var section = arg?.Trim().TrimStart('-').ToLowerInvariant();
        if (_hub is { IsLoaded: true })
        {
            if (_hub.WindowState == WindowState.Minimized) _hub.WindowState = WindowState.Normal;
            if (!string.IsNullOrEmpty(section)) _hub.ShowSection(section);
            _hub.Activate();
            return;
        }
        _hub = new EdgesWindow();
        if (!string.IsNullOrEmpty(section)) _hub.ShowSection(section);
        _hub.Closed += (_, _) => _hub = null;
        _hub.Show();
        _hub.Activate();
    }

    /// <summary>Opens a Windows tool or page the user asked for.</summary>
    internal static void Shell(string target, string? args = null)
    {
        try { Process.Start(new ProcessStartInfo(target, args ?? "") { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Warn($"Edges: open {target}: " + ex.Message); }
    }
}
