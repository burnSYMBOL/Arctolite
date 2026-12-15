using Arctolite.Core.Settings;
using Arctolite.UI;
using Arctolite.UI.Apps.AI;
using Arctolite.UI.Apps.AI.Suite;

namespace Arctolite.Services;

/// <summary>
/// What switching "Use AI features" (<see cref="AIGate"/>) does across Arctolite besides hiding buttons, which each
/// place checks for itself: off stops the model (llama-server), closes Arctolite AI, the quick-ask bar and the AI
/// island, and stops the background briefing, watched topics and the AI shortcuts; on starts the background again.
/// The launcher adds its part (the AI tile on Home and in the App Library). Subscribed once, on the UI thread.
/// </summary>
internal static class FeatureGateEffects
{
    static bool _wired;

    public static void Wire()
    {
        if (_wired) return;
        _wired = true;
        AIGate.Changed += OnAIChanged;
    }

    static void OnAIChanged(bool on)
    {
        Log.Note(on ? "AI features switched on" : "AI features switched off");
        if (on)
        {
            try { SuiteBackground.Start(); } catch (Exception ex) { Log.Warn("Arctolite AI background: " + ex.Message); }
            try { AIIsland.ApplyGate(); } catch (Exception ex) { Log.Warn("AI island: " + ex.Message); }
            return;
        }
        try { AIIsland.ApplyGate(); } catch (Exception ex) { Log.Warn("AI island: " + ex.Message); }
        try { SuiteBackground.Stop(); } catch (Exception ex) { Log.Warn("Arctolite AI background: " + ex.Message); }
        try { AIApp.ShutDownForGate(); } catch (Exception ex) { Log.Warn("Stopping Arctolite AI: " + ex.Message); }
    }
}
