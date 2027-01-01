using System.Text.Json;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>The window's own choices (the engine's are in <see cref="AISettings"/>).</summary>
public sealed class AIWindowPrefs : IAppLookSettings
{
    public AppLook Look { get; set; } = AppLook.Auto;
    public bool HistoryOpen { get; set; } = true;
    /// <summary>Show cited sites' own icons (fetched from each site's /favicon.ico). Off: letter badges, nothing extra online.</summary>
    public bool ShowSiteIcons { get; set; }
    /// <summary>The composer's prompt presets. Null = the built-in ones (nothing changed yet).</summary>
    public List<PromptPreset>? Presets { get; set; }
    /// <summary>Where new questions search, and over what time (the composer's defaults).</summary>
    public SearchFocus DefaultFocus { get; set; } = SearchFocus.Web;
    public TimeRange DefaultTime { get; set; } = TimeRange.Any;
    /// <summary>Gemma's terms were shown and accepted (before downloading a Gemma 3 model).</summary>
    public bool GemmaTermsAccepted { get; set; }
    /// <summary>Download a model's vision part with it.</summary>
    public bool IncludeVision { get; set; }
    /// <summary>Ask for Touch ID or the Mac's password when the window opens and after it's been in the background.</summary>
    public bool LockEnabled { get; set; }
    /// <summary>Minutes in the background before it locks again (0 = as soon as you leave it).</summary>
    public int LockAfterMinutes { get; set; } = 5;
    /// <summary>The settings section shown last.</summary>
    public string SettingsSection { get; set; } = "models";
    /// <summary>Models: list the large ones (20B+ or over 12 GB) too.</summary>
    public bool ShowLargeModels { get; set; }
    /// <summary>Models: list the "Chat only" and "Limited" (no tools) ones too.</summary>
    public bool ShowBasicModels { get; set; }

    // ---- speech
    /// <summary>The voice that reads (its id); "" = the best one for each answer's language.</summary>
    public string Voice { get; set; } = "";
    public double SpeechSpeed { get; set; } = 1;
    public double SpeechPitch { get; set; } = 1;
    /// <summary>Every answer is read aloud while it's written.</summary>
    public bool AutoReadAnswers { get; set; }
    /// <summary>The language questions are spoken in ("de-DE"); "" = the Mac's.</summary>
    public string SpeakLanguage { get; set; } = "";
    /// <summary>A dictated question is sent after the pause.</summary>
    public bool SendAfterDictation { get; set; }
    public int DictationPauseMs { get; set; } = 1500;
    public int VoiceChatPauseMs { get; set; } = 800;
    public bool InterruptByTalking { get; set; } = true;

    // ---- the quick-ask bar
    public bool QuickAsk { get; set; } = true;
    /// <summary>Its shortcut: a key code and the keys held with it, as Carbon counts them (<see cref="QuickKeys"/>).</summary>
    public int QuickKey { get; set; } = QuickKeys.Usual.Code;
    public int QuickMods { get; set; } = QuickKeys.Usual.Mods;
    public string QuickKeyName { get; set; } = "";
    /// <summary>Closing the window leaves a menu bar item, and the bar works on.</summary>
    public bool StayInMenuBar { get; set; }
    /// <summary>The bar was used, so closing the window asks once whether it should go on working.</summary>
    public bool QuickUsed { get; set; }
    public bool CloseAsked { get; set; }
}

/// <summary>
/// Arctolite AI: a private AI that runs on this Mac (llama.cpp with Gemma 4), with optional web search and clickable
/// citations. One engine for the whole app; it stops when the window closes.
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
        MacEngine.Prepare(); FoundModels.Join(); // before the settings are looked over: one of them may be the model in use
        if (!File.Exists(Path.Combine(AppHost.DataDir(Info), "settings.json"))) return AISettingsMigration.Fix(MacEngine.Defaults());
        var loaded = AppHost.Load<AISettings>(Info, "settings.json");
        bool hadKey = !string.IsNullOrWhiteSpace(loaded.LocalApiKey);
        var s = AISettingsMigration.Fix(loaded);
        // The local API's key was just made (it's on, but the file had none): save it now, or other apps given this key stop working.
        if (s.LocalApi && !hadKey) AppHost.Save(Info, s, "settings.json");
        return s;
    }
    internal static AIWindowPrefs Prefs => _prefs ??= FixPrefs(AppHost.Load<AIWindowPrefs>(Info, "window.json"));

    static AIWindowPrefs FixPrefs(AIWindowPrefs p)
    {
        if (p.Presets is not null) p.Presets = PromptPresets.Effective(p.Presets).ToList();
        if (p.LockAfterMinutes < 0) p.LockAfterMinutes = 0;
        if (!Enum.IsDefined(p.DefaultFocus)) p.DefaultFocus = SearchFocus.Web;
        if (!Enum.IsDefined(p.DefaultTime)) p.DefaultTime = TimeRange.Any;
        p.SettingsSection ??= "models"; p.Voice ??= ""; p.SpeakLanguage ??= ""; p.QuickKeyName ??= "";
        if (!(p.SpeechSpeed is >= 0.8 and <= 2)) p.SpeechSpeed = 1;
        if (!(p.SpeechPitch is >= 0.6 and <= 1.5)) p.SpeechPitch = 1;
        p.DictationPauseMs = Math.Clamp(p.DictationPauseMs, 600, 5000); p.VoiceChatPauseMs = Math.Clamp(p.VoiceChatPauseMs, 300, 4000);
        return p;
    }

    /// <summary>Made when it's first needed. The quick-ask bar uses this same one, and holds it (<see cref="IAIEngine.HoldLoaded"/>) while in use.</summary>
    internal static IAIEngine Engine => _engine ??= MacEngine.Make(AppHost.DataDir(Info), Settings);
    internal static AIWindow? Window => _window;

    internal static Window MakeWindow()
    {
        MacEngine.Prepare();
        var w = _window = new AIWindow();
        w.Closed += (_, _) => { if (_window == w) _window = null; ToolServers.CloseAll(); ShutDownEngine(); };
        return w;
    }

    /// <summary>Brings the window to the front, also from the menu bar.</summary>
    internal static void ShowWindow()
    {
        if (_window is not { } w) return;
        if (!w.IsVisible) { Front.InDock(true); w.Show(); }
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    internal static void SaveSettings(AISettings s) { _settings = AISettingsMigration.Fix(s); AppHost.Save(Info, _settings, "settings.json"); }
    internal static void SavePrefs() => AppHost.Save(Info, Prefs, "window.json");
    /// <summary>A copy to edit in the settings sheet (applied when it closes).</summary>
    internal static AISettings Clone(AISettings s) => JsonSerializer.Deserialize<AISettings>(JsonSerializer.Serialize(s)) ?? new AISettings();

    static readonly Lock Ending = new();
    /// <summary>Stops llama-server and closes the store. On a worker thread, so it can't wait for the window; twice does nothing.</summary>
    internal static void ShutDownEngine()
    {
        IAIEngine? e; lock (Ending) { e = _engine; _engine = null; }
        if (e is null) return;
        try { Task.Run(async () => await e.DisposeAsync()).Wait(TimeSpan.FromSeconds(4)); }
        catch (AggregateException ex) { Log.Warn("AI engine shutdown: " + ex.GetBaseException().Message); }
    }
    /// <summary>For the checks: as if the app had been started again.</summary>
    internal static void Forget() { ShutDownEngine(); _settings = null; _prefs = null; _window = null; AIMemory.Forget(); AIProjects.Forget(); ToolServers.Forget(); FoundModels.Forget(); }
}
