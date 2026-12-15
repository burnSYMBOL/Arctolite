namespace Arctolite.Core.Speech;

/// <summary>
/// 3.18: the offline speech models (sherpa-onnx Parakeet/Whisper, Vosk, Kokoro, Piper's process) load on first use and
/// are let go after <see cref="ModelIdle"/> with no listening or speaking. Never while something listens or speaks
/// (users &gt; 0 or busy). Opening the island or pointing at a mic button warms the recogniser so it's ready when you
/// start talking; a warm that's never used is let go after the same idle time.
/// </summary>
public static class SpeechIdle
{
    /// <summary>How long an unused speech model stays in memory.</summary>
    public static readonly TimeSpan ModelIdle = TimeSpan.FromMinutes(3);

    /// <summary>
    /// The idle time in use on this PC: <see cref="ModelIdle"/> scaled by the device class
    /// (<see cref="Settings.DeviceProfile.IdleUnloadScale"/>: half on a Light PC).
    /// </summary>
    public static TimeSpan Current => Scaled(Settings.DeviceProfile.IdleUnloadScale);

    /// <summary><see cref="ModelIdle"/> × <paramref name="scale"/> (only ever shortened, never below a quarter).</summary>
    public static TimeSpan Scaled(double scale) =>
        double.IsFinite(scale) && scale > 0 && scale < 1 ? TimeSpan.FromTicks((long)(ModelIdle.Ticks * Math.Max(scale, 0.25))) : ModelIdle;

    /// <summary>Whether an idle timer that fired may release the model now.</summary>
    public static bool ShouldRelease(int users, bool busy, DateTimeOffset lastUse, DateTimeOffset now, TimeSpan? idle = null) =>
        users <= 0 && !busy && now - lastUse >= (idle ?? ModelIdle) - TimeSpan.FromMilliseconds(50);

    /// <summary>When to look again after a timer fired too early (or something was busy).</summary>
    public static TimeSpan Recheck(DateTimeOffset lastUse, DateTimeOffset now, TimeSpan? idle = null)
    {
        var left = lastUse + (idle ?? ModelIdle) - now;
        return left < TimeSpan.FromSeconds(5) ? TimeSpan.FromSeconds(5) : left;
    }

    /// <summary>A warm is worth doing: the model isn't loaded, its files are there, and no warm is already running.</summary>
    public static bool ShouldWarm(bool loaded, bool ready, bool warming, bool micAllowed) => !loaded && ready && !warming && micAllowed;
}
