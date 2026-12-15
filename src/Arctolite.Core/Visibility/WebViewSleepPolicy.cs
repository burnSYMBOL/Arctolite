namespace Arctolite.Core.Visibility;

/// <summary>
/// 3.18 memory: what a WebView2 host (Browser, Mail's message body, News, Reader, Maps, Weather, Notes' PDF view) does
/// while nobody can see it. Unseen at once: memory target Low (Edge trims caches; nothing stops). Unseen for
/// <see cref="SuspendAfter"/>: suspended (scripts and timers stop, memory can be paged out; it wakes instantly when
/// seen) — but never while it plays audio, downloads, or the host says it's busy (a page loading, a translation).
/// Seen again: resumed and back to Normal. Compatibility rendering keeps everything running (the 3.16.3 path).
/// </summary>
public static class WebViewSleepPolicy
{
    public static readonly TimeSpan SuspendAfter = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The unseen time before suspending on this PC: <see cref="SuspendAfter"/> scaled by the device class
    /// (<see cref="Settings.DeviceProfile.IdleUnloadScale"/>: half on a Light PC, so memory comes back sooner).
    /// </summary>
    public static TimeSpan CurrentSuspendAfter => SuspendAfterFor(Settings.DeviceProfile.IdleUnloadScale);

    public static TimeSpan SuspendAfterFor(double scale) =>
        double.IsFinite(scale) && scale > 0 && scale < 1 ? TimeSpan.FromTicks((long)(SuspendAfter.Ticks * Math.Max(scale, 0.25))) : SuspendAfter;

    public enum Rest { Normal, Low, Suspend }

    public static Rest Decide(bool seen, TimeSpan unseenFor, bool playingAudio, bool downloading, bool busy, bool compatibility, TimeSpan? suspendAfter = null)
    {
        if (seen || compatibility) return Rest.Normal;
        if (unseenFor < (suspendAfter ?? SuspendAfter) || playingAudio || downloading || busy) return Rest.Low;
        return Rest.Suspend;
    }
}
