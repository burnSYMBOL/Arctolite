namespace Arctolite.Core.Apps.AI;

/// <summary>
/// 3.18: when llama-server (1–4 GB of model in memory) is stopped because nobody uses the AI. Settings › AI ›
/// "Free memory when the AI is idle", After: 2 / 5 / 15 / 30 min / Never (default 5). Never while an answer streams,
/// voice chat runs, a tool runs or an AI window/island/quick-ask bar is in use (holds), and never with the local API
/// on (other apps on this PC call llama-server directly and couldn't restart it). The next question restarts it
/// transparently; opening the island or starting to type/speak warms it so the load overlaps with input.
/// </summary>
public static class AIIdlePolicy
{
    /// <summary>The choices offered (minutes; 0 = Never).</summary>
    public static readonly int[] Choices = { 2, 5, 15, 30, 0 };
    public static readonly string[] Labels = { "2 min", "5 min", "15 min", "30 min", "Never" };
    public const int DefaultMinutes = 5;

    /// <summary>
    /// The idle time before unloading, or null for never. On a Light PC (<see cref="Settings.DeviceProfile.IdleUnloadScale"/>)
    /// the default time is shortened; a time the user picked (<see cref="AISettings.IdleUnloadChosen"/>, or anything
    /// other than the default) is kept exactly as chosen.
    /// </summary>
    public static TimeSpan? UnloadAfter(AISettings s) => UnloadAfter(s, Settings.DeviceProfile.IdleUnloadScale);

    /// <summary><see cref="UnloadAfter(AISettings)"/> with an explicit device scale (tests).</summary>
    public static TimeSpan? UnloadAfter(AISettings s, double deviceScale)
    {
        if (s.KeepModelLoaded || s.LocalApi) return null;
        var minutes = TimeSpan.FromMinutes(Math.Clamp(s.IdleUnloadMinutes, 1, 24 * 60));
        bool isDefault = !s.IdleUnloadChosen && s.IdleUnloadMinutes == DefaultMinutes;
        if (isDefault && double.IsFinite(deviceScale) && deviceScale > 0 && deviceScale < 1)
            minutes = TimeSpan.FromTicks((long)(minutes.Ticks * Math.Max(deviceScale, 0.25)));
        return minutes;
    }

    /// <summary>The chip shown for the settings (index into <see cref="Choices"/>).</summary>
    public static int ChoiceIndex(AISettings s)
    {
        if (s.KeepModelLoaded) return Choices.Length - 1;
        int best = 0;
        for (int i = 0; i < Choices.Length - 1; i++)
            if (Math.Abs(Choices[i] - s.IdleUnloadMinutes) < Math.Abs(Choices[best] - s.IdleUnloadMinutes)) best = i;
        return best;
    }

    /// <summary>Applies a chip: 0 = Never (keep loaded).</summary>
    public static void Choose(AISettings s, int minutes)
    {
        s.IdleUnloadChosen = true; // the user's own choice: never scaled by the device class
        if (minutes <= 0) { s.KeepModelLoaded = true; return; }
        s.KeepModelLoaded = false;
        s.IdleUnloadMinutes = minutes;
    }

    /// <summary>What the idle check decides now.</summary>
    public enum Decision { Keep, Unload, Wait }

    /// <summary>
    /// The idle check: <see cref="Decision.Unload"/> once the model has run unused for the idle time with nothing
    /// holding it; <see cref="Decision.Wait"/> (check again at <paramref name="due"/>) while it's still within the idle
    /// time; <see cref="Decision.Keep"/> when it never unloads or something holds it (the hold's release re-arms).
    /// </summary>
    public static Decision Decide(AISettings s, bool running, bool answering, int holds, DateTimeOffset lastUse, DateTimeOffset now, out DateTimeOffset due)
    {
        due = DateTimeOffset.MaxValue;
        if (!running || UnloadAfter(s) is not { } idle) return Decision.Keep;
        if (holds > 0) return Decision.Keep;
        due = lastUse + idle;
        if (answering) { due = now + idle; return Decision.Wait; }
        return now >= due ? Decision.Unload : Decision.Wait;
    }

    /// <summary>
    /// One-time move to the 3.18 default (unload after 5 idle minutes) for settings still on the old default ("keep the
    /// model loaded", 15 minutes). A choice the user made (keep loaded off, or another time) stays.
    /// </summary>
    public static bool Migrate(AISettings s)
    {
        if (s.IdleUnloadMigrated) return false;
        s.IdleUnloadMigrated = true;
        if (s.KeepModelLoaded && s.IdleUnloadMinutes == 15)
        {
            s.KeepModelLoaded = false;
            s.IdleUnloadMinutes = DefaultMinutes;
        }
        return true;
    }
}
