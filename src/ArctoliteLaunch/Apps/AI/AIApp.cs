using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Arctolite.UI.Apps.AI.Suite;
using Arctolite.UI.Apps.Calendar;

namespace Arctolite.UI.Apps.AI;

/// <summary>The window's own choices (the engine's are in <see cref="AISettings"/>).</summary>
public sealed class AIWindowPrefs : ITextLookSettings
{
    public string Look { get; set; } = "Auto";
    public bool HistoryOpen { get; set; } = true;
    /// <summary>The Piper voice (natural voices), used when <see cref="VoiceChosen"/>. The default is Joe (recommended for English).</summary>
    public string Voice { get; set; } = "en_US-joe-medium";
    public double SpeechSpeed { get; set; } = 1.0;
    /// <summary>
    /// "Windows" (built-in voices, the default: nothing to download), "Piper" (natural voices, downloaded) or "Kokoro"
    /// (Natural HD voices, one download for all, 3.7).
    /// </summary>
    public string VoiceEngine { get; set; } = "Windows";
    /// <summary>The Kokoro voice ("af_heart"), used when <see cref="VoiceEngine"/> is "Kokoro" (3.7).</summary>
    public string KokoroVoice { get; set; } = "af_heart";
    /// <summary>The Windows voice's id ("" = Windows' default voice).</summary>
    public string WindowsVoice { get; set; } = "";
    /// <summary>Windows voices only: 0.5–1.5.</summary>
    public double SpeechPitch { get; set; } = 1.0;
    /// <summary>Read every answer aloud while it's written.</summary>
    public bool AutoReadAnswers { get; set; }
    /// <summary>Voice chat: the silence that ends a question (ms).</summary>
    public int VoiceChatPauseMs { get; set; } = 800;
    /// <summary>Voice chat: talking over the answer stops it (for headphones; off because speakers echo).</summary>
    public bool InterruptByTalking { get; set; }
    /// <summary>Listen for "Hey Arctolite" while the window is open.</summary>
    public bool WakePhrase { get; set; }
    /// <summary>Send the question as soon as dictation ends (instead of leaving it in the box to check).</summary>
    public bool SendAfterDictation { get; set; }
    /// <summary>Show cited sites' own icons (fetched from each site's /favicon.ico). Off: letter badges, nothing extra online.</summary>
    public bool ShowSiteIcons { get; set; }

    // ---- added in 2.2 (missing in older window.json files: these defaults apply)
    /// <summary>The composer's prompt presets. Null = the built-in ones (nothing changed yet).</summary>
    public List<PromptPreset>? Presets { get; set; }
    /// <summary>Where new questions search, and over what time (the composer's defaults).</summary>
    public SearchFocus DefaultFocus { get; set; } = SearchFocus.Web;
    public TimeRange DefaultTime { get; set; } = TimeRange.Any;
    /// <summary>Gemma's terms were shown and accepted (the first-run download, or before downloading Gemma 3 4B).</summary>
    public bool GemmaTermsAccepted { get; set; }
    /// <summary>Gemma 3 4B: download its vision part too.</summary>
    public bool IncludeVision { get; set; } = true;
    /// <summary>Ask for Windows Hello or the app-lock PIN when the window opens and after it's been in the background.</summary>
    public bool LockEnabled { get; set; }
    /// <summary>Minutes in the background before it locks again (0 = as soon as you leave it).</summary>
    public int LockAfterMinutes { get; set; } = 5;
    /// <summary>The settings section shown last.</summary>
    public string SettingsSection { get; set; } = "models";

    // ---- added in 3.1
    /// <summary>Models: list the large ones (20B+ or over 12 GB) too. They can always be downloaded and used.</summary>
    public bool ShowLargeModels { get; set; }
    /// <summary>Models (3.3): list the "Chat only" and "Limited" (no tools) ones too. They can always be downloaded and used.</summary>
    public bool ShowBasicModels { get; set; }

    // ---- added in 3.2
    /// <summary>
    /// The voice settings above were picked in Arctolite AI itself. False (the default, also for older files):
    /// Automatic — the natural voice shared by every app (downloaded in AI, Bible, Translate…), else a Windows voice.
    /// </summary>
    public bool VoiceChosen { get; set; }
    /// <summary>Tell me when an answer is ready: "Auto" (when it took a while or the window is in the background), "Always" or "Off".</summary>
    public string NotifyWhenDone { get; set; } = "Auto";
    /// <summary>With the notice, a sound.</summary>
    public bool NotifySound { get; set; } = true;
}

/// <summary>
/// Arctolite AI: a private AI that runs on this PC (llama.cpp with Gemma 3 1B), with optional web search and
/// clickable citations. One engine per process, shared by the window; it's shut down when the window closes.
/// </summary>
public static class AIApp
{
    public static ArctoliteAppInfo Info => ArctoliteApps.Get("ai");

    static IAIEngine? _engine;
    static AISettings? _settings;
    static AIWindowPrefs? _prefs;
    static AIWindow? _window;

    /// <summary>The settings (older files load too: anything missing gets its default, see <see cref="AISettingsMigration"/>).</summary>
    internal static AISettings Settings => _settings ??= LoadSettings();

    static AISettings LoadSettings()
    {
        var loaded = AppHost.Load<AISettings>(Info, "settings.json");
        bool hadKey = !string.IsNullOrWhiteSpace(loaded?.LocalApiKey);
        var s = AISettingsMigration.Fix(loaded);
        // The local API's key was just made (it's on, but the file had none): save it now, or other apps given this key
        // stop working at the next start, when another one would be made.
        if (s.LocalApi && !hadKey)
            try { AppHost.Save(Info, s, "settings.json"); } catch (Exception ex) { Log.Warn("AI settings: " + ex.Message); }
        return s;
    }
    internal static AIWindowPrefs Prefs => _prefs ??= FixPrefs(AppHost.Load<AIWindowPrefs>(Info, "window.json"));

    static AIWindowPrefs FixPrefs(AIWindowPrefs p)
    {
        if (p.Presets is not null) p.Presets = PromptPresets.Effective(p.Presets).ToList();
        if (p.LockAfterMinutes < 0) p.LockAfterMinutes = 0;
        if (!Enum.IsDefined(p.DefaultFocus)) p.DefaultFocus = SearchFocus.Web;
        if (!Enum.IsDefined(p.DefaultTime)) p.DefaultTime = TimeRange.Any;
        p.SettingsSection ??= "models";
        p.Look ??= "Auto";
        return p;
    }

    internal static IAIEngine Engine => _engine ??= MakeEngine();

    /// <summary>The engine with the suite tools (calendar, reminders, mail, notes, feeds, weather here, music, quick add).</summary>
    static IAIEngine MakeEngine()
    {
        var e = AIEngineFactory.Make(AppHost.DataDir(Info), Settings);
        SuiteTools.NowPlaying ??= Arctolite.UI.Apps.Music.MusicApp.NowPlaying;
        AppRequests.PhotoSource ??= PhotoIndex;
        foreach (var tool in SuiteTools.Create())
            if (!e.Tools.Any(t => t.Key == tool.Key))
                try { e.AddTool(tool); } catch (Exception ex) { Log.Warn("AI tool " + tool.Key + ": " + ex.Message); }
        return e;
    }

    static (DateTime At, List<(string Path, DateTime Date)> Items)? _photos;

    /// <summary>"Find my photos…": the Photos library (Pictures, OneDrive Pictures), scanned like Photos does; kept 5 minutes.</summary>
    static IEnumerable<(string Path, DateTime Date)> PhotoIndex(CancellationToken ct)
    {
        if (_photos is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(5)) return c.Items;
        var items = PhotoLibrary.Scan(PhotoLibrary.Roots(Array.Empty<string>()), ct, 40_000).Where(p => !p.IsVideo).Select(p => (p.Path, p.Date)).ToList();
        if (!ct.IsCancellationRequested) _photos = (DateTime.UtcNow, items);
        return items;
    }

    /// <summary>The engine if it exists in this process (never makes one).</summary>
    internal static IAIEngine? ExistingEngine => _engine;

    /// <summary>The engine when its model is loaded and idle (Spotlight answers never load the model themselves).</summary>
    internal static IAIEngine? ReadyEngine => _engine is { Status.State: AIState.Ready } e ? e : null;

    /// <summary>The open window, if any.</summary>
    internal static AIWindow? Window => _window;

    /// <summary>
    /// Shuts the engine down when nothing uses it any more (no window, no quick-ask bar). The quick-ask bar and the
    /// morning briefing call this when they're done, so a model they loaded doesn't stay in memory.
    /// </summary>
    internal static void ReleaseEngineIfUnused()
    {
        if (_window is not null || QuickAskBar.InUse || _engine is null) return;
        ShutDownEngine();
    }

    internal static void SaveSettings(AISettings s)
    {
        _settings = AISettingsMigration.Fix(s);
        AppHost.Save(Info, s, "settings.json");
    }

    internal static void SavePrefs() => AppHost.Save(Info, Prefs, "window.json");

    /// <summary>A copy to edit in the settings sheet (applied when it closes).</summary>
    internal static AISettings Clone(AISettings s) => JsonSerializer.Deserialize<AISettings>(JsonSerializer.Serialize(s)) ?? new AISettings();

    /// <summary>
    /// Opens the window (or brings it forward). The argument is one of <see cref="AIArgument"/>'s formats: "ask:",
    /// "url:", "file:", "image:", "translate:", "text:", "briefing", "voice", a document path, or a toast's
    /// "arctolite-ai:…" address.
    /// </summary>
    public static void Open(string? arg)
    {
        // "Use AI features" is off in Settings: Arctolite AI doesn't open (from a link, a shortcut, a menu or a toast).
        if (!Arctolite.Core.Settings.AIGate.Enabled) { Log.Note("Arctolite AI not opened: " + Arctolite.Core.Settings.AIGate.OffMessage); return; }
        if (_window is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            if (!string.IsNullOrWhiteSpace(arg)) existing.HandleArgument(arg);
            return;
        }
        var w = new AIWindow();
        _window = w;
        w.Closed += (_, _) =>
        {
            if (_window == w) _window = null;
            if (QuickAskBar.InUse) return; // the quick-ask bar still uses the model
            ShutDownEngine();
        };
        bool hasArg = !string.IsNullOrWhiteSpace(arg);
        w.Loaded += (_, _) => w.SuiteOpened(hasArg);
        w.Show();
        w.Activate();
        if (hasArg) w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => w.HandleArgument(arg!));
    }

    /// <summary>Opens the window on a stored conversation (the quick-ask bar's "Open in Arctolite AI").</summary>
    internal static void OpenConversation(long id)
    {
        Open(null);
        if (_window is { } w) w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => w.ShowConversation(id));
    }

    /// <summary>
    /// "Use AI features" was switched off: the window closes, the quick-ask bar goes and llama-server is stopped
    /// (chats and settings stay on disk for when it's switched back on).
    /// </summary>
    internal static void ShutDownForGate()
    {
        try { _window?.Close(); } catch (Exception ex) { Log.Warn("Closing Arctolite AI: " + ex.Message); }
        _window = null;
        QuickAskBar.HideForGate();
        ShutDownEngine();
    }

    /// <summary>Stops llama-server and closes the store. Runs on a worker thread so it can't deadlock the UI.</summary>
    static void ShutDownEngine()
    {
        var e = _engine;
        _engine = null;
        if (e is null) return;
        try { Task.Run(async () => await e.DisposeAsync()).Wait(TimeSpan.FromSeconds(4)); }
        catch (Exception ex) { Log.Warn("AI engine shutdown: " + ex.Message); }
    }

    internal static AppLook ParseLook(string? s) => Looks.Parse(s);
    /// <summary>The window's look (a saved Frosted or Gray, no longer offered, is "match Windows").</summary>
    internal static AppLook StartLook() { Looks.Migrate(Prefs); return ParseLook(Prefs.Look); }
}
