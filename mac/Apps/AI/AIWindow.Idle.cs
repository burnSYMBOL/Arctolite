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
    IDisposable? _inUseHold;
    DateTime _lastWarm;

    void InitIdle()
    {
        Activated += (_, _) => { UpdateInUseHold(); if (PreloadWanted) WarmModel(); UpdateUsageTimer(); };
        Deactivated += (_, _) => { UpdateInUseHold(); UpdateUsageTimer(); };
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) UpdateInUseHold(); };
        Closed += (_, _) => { _inUseHold?.Dispose(); _inUseHold = null; };
    }

    void UpdateInUseHold()
    {
        bool inUse = IsActive && IsVisible && WindowState != WindowState.Minimized;
        if (inUse && _inUseHold is null) _inUseHold = SafeHold("window");
        else if (!inUse && _inUseHold is { } h) { _inUseHold = null; h.Dispose(); }
    }

    IDisposable? SafeHold(string why)
    {
        try { return _engine.HoldLoaded(why); }
        catch (Exception ex) { Arctolite.Services.Log.Info("AI hold: " + ex.Message); return null; }
    }

    /// <summary>Typing, the mic or voice chat began: load the model now if it was unloaded (at most every few seconds).</summary>
    void WarmModel()
    {
        if (_locked) return;
        var now = DateTime.UtcNow;
        if (now - _lastWarm < TimeSpan.FromSeconds(5)) return;
        _lastWarm = now;
        try { if (_engine.IsInstalled) _engine.Warm(); }
        catch (Exception ex) { Arctolite.Services.Log.Info("AI warm: " + ex.Message); }
    }
}
