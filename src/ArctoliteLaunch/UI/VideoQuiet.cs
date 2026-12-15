namespace Arctolite.UI;

/// <summary>
/// 3.22 (3.22.1: more reasons): when Arctolite's motion holds still. While <see cref="On"/>:
/// <list type="bullet">
/// <item>the accent animation's flowing gradient is painted once and stays (same colours, no flow), so it no longer
/// repaints every accent-coloured control in every window 30 times a second;</item>
/// <item>every accent glow, in every window, stands still (same look, no turning or breathing).</item>
/// </list>
/// It holds while a video plays in Arctolite Player (Player › Smooth video; a moving wallpaper also pauses then,
/// <see cref="VideoPlaying"/>), while a busy screen is open (many glowing controls at once, such as a settings menu:
/// Appearance › Calm busy screens, on by default), or always (Appearance › Keep the accent and glow still).
/// The look is kept: only the motion stops, and it comes back the moment nothing holds it.
/// </summary>
internal static class VideoQuiet
{
    static readonly Dictionary<object, string> Holders = new();
    static bool _always;

    /// <summary>The motion holds still (for any reason).</summary>
    public static bool On => _always || Holders.Count > 0;

    /// <summary>A video plays in Arctolite Player with Smooth video on (the wallpaper pauses too).</summary>
    public static bool VideoPlaying => Holders.ContainsValue("video");

    /// <summary>Raised (UI thread) when <see cref="On"/> or <see cref="VideoPlaying"/> changes.</summary>
    public static event Action? Changed;

    /// <summary>Appearance › Keep the accent and glow still.</summary>
    public static bool Always
    {
        get => _always;
        set { if (_always == value) return; var before = Snapshot(); _always = value; After(before); }
    }

    /// <summary>Holds (or lets go) for <paramref name="owner"/>: "video" (a Player window) or "busy" (a crowded window).</summary>
    public static void Set(object owner, bool on, string reason = "video")
    {
        var before = Snapshot();
        if (on) Holders[owner] = reason; else Holders.Remove(owner);
        After(before);
    }

    /// <summary>Whether <paramref name="owner"/> holds for <paramref name="reason"/>.</summary>
    public static bool Holds(object owner, string reason) => Holders.TryGetValue(owner, out var r) && r == reason;

    static (bool on, bool video) Snapshot() => (On, VideoPlaying);

    static void After((bool on, bool video) before)
    {
        if (before == Snapshot()) return;
        if (before.on != On)
            Services.Log.Note("Motion: " + (On ? "the accent and glows hold still (" + Why() + ")" : "the accent and glows move again"));
        try { Changed?.Invoke(); } catch (Exception ex) { Services.Log.Note("Motion listener: " + ex.Message); }
        try { AccentFx.Refresh(); } catch { }
    }

    static string Why()
    {
        if (_always) return "Keep the accent and glow still";
        if (VideoPlaying) return "a video is playing";
        return "a busy screen is open";
    }
}
