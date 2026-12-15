namespace Arctolite.Core.Settings;

/// <summary>A global on/off switch that says when it changes (one per process; set from the launcher's settings).</summary>
public sealed class FeatureSwitch
{
    public FeatureSwitch(bool initial = true) => Enabled = initial;

    public bool Enabled { get; private set; }

    /// <summary>Raised with the new value, only when it really changed (on the thread that set it: the UI thread).</summary>
    public event Action<bool>? Changed;

    /// <summary>Sets the value; true when it changed.</summary>
    public bool Set(bool on)
    {
        if (on == Enabled) return false;
        Enabled = on;
        Changed?.Invoke(on);
        return true;
    }
}

/// <summary>Thrown by every microphone capture path while "Microphone" is off in Settings › Privacy.</summary>
public sealed class MicrophoneOffException() : InvalidOperationException(MicrophoneGate.OffMessage);

/// <summary>
/// Settings › Privacy › "Microphone" (<see cref="GeneralSettings.MicrophoneEnabled"/>): when off, no Arctolite app opens
/// a capture device. Every capture primitive (waveIn, Windows speech recognition, AudioGraph, the camera's audio)
/// checks <see cref="ThrowIfOff"/> or <see cref="Enabled"/> before it opens the microphone.
/// </summary>
public static class MicrophoneGate
{
    public const string OffMessage = "Microphone is off in Settings";
    public const string OffDetail = "Microphone is off in Settings › Privacy. Turn it on there to speak or record.";

    static readonly FeatureSwitch Switch = new(true);

    public static bool Enabled => Switch.Enabled;

    public static event Action<bool>? Changed { add => Switch.Changed += value; remove => Switch.Changed -= value; }

    /// <summary>Takes the saved choice; true when it changed.</summary>
    public static bool Apply(GeneralSettings g) => Switch.Set(g.MicrophoneEnabled);

    public static bool Set(bool on) => Switch.Set(on);

    /// <summary>Call right before opening a capture device.</summary>
    public static void ThrowIfOff()
    {
        if (!Switch.Enabled) throw new MicrophoneOffException();
    }

    /// <summary>A camera recording: sound only when it was wanted and the microphone is allowed.</summary>
    public static bool AllowAudio(bool wanted) => FeatureGateRules.AllowAudio(wanted, Switch.Enabled);
}

/// <summary>
/// "Use AI features" (<see cref="GeneralSettings.AIEnabled"/>, Settings › General and the intro): when off, Arctolite AI's
/// tile, every Ask AI button and menu item, Send to › Ask AI, the AI island and its Center tiles and shortcut, the
/// quick-ask shortcuts, search answers that need the model, the background briefing and watched topics are gone,
/// and llama-server is stopped. Turning it back on brings them all back.
/// </summary>
public static class AIGate
{
    public const string AppKey = "ai";
    public const string ShortcutId = "custom:arctoliteai";
    public const string OffMessage = "AI features are off in Settings";

    static readonly FeatureSwitch Switch = new(true);

    public static bool Enabled => Switch.Enabled;

    public static event Action<bool>? Changed { add => Switch.Changed += value; remove => Switch.Changed -= value; }

    /// <summary>Takes the saved choice; true when it changed.</summary>
    public static bool Apply(GeneralSettings g) => Switch.Set(g.AIEnabled);

    public static bool Set(bool on) => Switch.Set(on);

    public static bool AppAllowed(string? appKey) => FeatureGateRules.AppAllowed(appKey, Switch.Enabled);
    public static bool EntryAllowed(string? id) => FeatureGateRules.EntryAllowed(id, Switch.Enabled);
    public static bool CenterTileAllowed(string? kind) => FeatureGateRules.CenterTileAllowed(kind, Switch.Enabled);
    public static bool SendTargetAllowed(string? key) => FeatureGateRules.SendTargetAllowed(key, Switch.Enabled);
    public static bool HotkeyActive(bool hotkeySetting) => FeatureGateRules.HotkeyActive(hotkeySetting, Switch.Enabled);
}

/// <summary>The gates' decisions as pure functions (tested).</summary>
public static class FeatureGateRules
{
    /// <summary>The Center tiles that are AI features: the Ask AI tile and the AI island.</summary>
    public static readonly IReadOnlyList<string> AICenterTiles = new[] { "ai", "island" };

    /// <summary>Send to targets that are AI features ("ai.ask", and any later "ai.*").</summary>
    public static bool IsAISendTarget(string? key) => key is not null && key.StartsWith("ai.", StringComparison.OrdinalIgnoreCase);

    public static bool AppAllowed(string? appKey, bool aiEnabled) => aiEnabled || !string.Equals(appKey, AIGate.AppKey, StringComparison.OrdinalIgnoreCase);

    public static bool EntryAllowed(string? id, bool aiEnabled) => aiEnabled || !string.Equals(id, AIGate.ShortcutId, StringComparison.OrdinalIgnoreCase);

    public static bool CenterTileAllowed(string? kind, bool aiEnabled) =>
        aiEnabled || kind is null || !AICenterTiles.Contains(kind, StringComparer.OrdinalIgnoreCase);

    public static bool SendTargetAllowed(string? key, bool aiEnabled) => aiEnabled || !IsAISendTarget(key);

    public static bool HotkeyActive(bool hotkeySetting, bool aiEnabled) => hotkeySetting && aiEnabled;

    public static bool AllowAudio(bool wanted, bool micEnabled) => wanted && micEnabled;

    /// <summary>
    /// The AI tile coming back after AI was turned on again: it's put back on Home unless you hid it or removed it
    /// from Home yourself (or it was never there).
    /// </summary>
    public static bool RestoreAITile(bool entryExists, bool hidden, bool removedFromHome) => entryExists && !hidden && !removedFromHome;
}
