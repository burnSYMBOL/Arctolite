using System.Windows;
using Arctolite.Core.Apps.AI;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// 3.18 memory: the model is let go after the idle time (Settings › AI › "Free memory when the AI is idle"). While this
/// window is in front (active, not minimised) or voice chat runs it holds the model; typing, the mic button and voice
/// chat warm it, so a model that was unloaded loads again while you're still typing or speaking. No visible change:
/// the status pill says "Asleep" as before when it's unloaded, and the next question loads it as before.
/// </summary>
internal sealed partial class AIWindow
{
    IDisposable? _inUseHold, _voiceHold;
    DateTime _lastWarm;

    void InitIdle()
    {
        Activated += (_, _) => { UpdateInUseHold(); if (PreloadWanted) WarmModel(); };
        Deactivated += (_, _) => UpdateInUseHold();
        StateChanged += (_, _) => UpdateInUseHold();
        IsVisibleChanged += (_, _) => UpdateInUseHold();
        Closed += (_, _) =>
        {
            _inUseHold?.Dispose(); _inUseHold = null;
            _voiceHold?.Dispose(); _voiceHold = null;
        };
    }

    void UpdateInUseHold()
    {
        bool inUse = IsActive && IsVisible && WindowState != WindowState.Minimized;
        if (inUse && _inUseHold is null) _inUseHold = SafeHold("window");
        else if (!inUse && _inUseHold is { } h) { _inUseHold = null; h.Dispose(); }
    }

    /// <summary>Voice chat holds the model for as long as it runs (it's never unloaded mid-conversation).</summary>
    void HoldForVoice(bool on)
    {
        if (on && _voiceHold is null) _voiceHold = SafeHold("voice chat");
        else if (!on && _voiceHold is { } h) { _voiceHold = null; h.Dispose(); }
    }

    IDisposable? SafeHold(string why)
    {
        try { return _engine.HoldLoaded(why); }
        catch (Exception ex) { Arctolite.Services.Log.Info("AI hold: " + ex.Message); return null; }
    }

    /// <summary>Typing, the mic or voice chat began: load the model now if it was unloaded (at most every few seconds).</summary>
    void WarmModel()
    {
        if (!Arctolite.Core.Settings.AIGate.Enabled || _locked) return;
        var now = DateTime.UtcNow;
        if (now - _lastWarm < TimeSpan.FromSeconds(5)) return;
        _lastWarm = now;
        try { if (_engine.IsInstalled) _engine.Warm(); }
        catch (Exception ex) { Arctolite.Services.Log.Info("AI warm: " + ex.Message); }
    }

    /// <summary>The mic button is about to be used: the speech model and the AI model start loading now.</summary>
    void WarmForMic()
    {
        if (!Arctolite.Core.Settings.MicrophoneGate.Enabled || _locked) return;
        SpeechRecognition.Warm(SpeechRecognition.Effective);
        WarmModel();
    }
}
