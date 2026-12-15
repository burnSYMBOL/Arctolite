namespace Arctolite.Core.Visibility;

/// <summary>
/// What is known about one window right now (plain values, so the "can anybody see it?" decision is unit-testable).
/// Every fact defaults to "visible": when Windows can't tell us something, we keep animating (the 3.16.3 behaviour).
/// </summary>
public sealed record PresenceFacts
{
    /// <summary>The window is shown (WPF <c>IsVisible</c>, and opacity above zero).</summary>
    public bool Shown { get; init; } = true;
    public bool Minimized { get; init; }
    /// <summary>DWM cloaked it: it's on another virtual desktop, or the shell is hiding it (DWMWA_CLOAKED).</summary>
    public bool Cloaked { get; init; }
    /// <summary>Opaque windows above it cover every pixel of it.</summary>
    public bool Covered { get; init; }
    /// <summary>The console display is off (GUID_CONSOLE_DISPLAY_STATE = 0). Dimmed still counts as on.</summary>
    public bool DisplayOff { get; init; }
    /// <summary>The Windows session is locked (or switched away from: remote disconnect, fast user switching).</summary>
    public bool SessionLocked { get; init; }
    /// <summary>Settings › Advanced › Compatibility rendering: never pause anything (the 3.16.3 path).</summary>
    public bool Compatibility { get; init; }
}

/// <summary>The visible-or-not decision for a window (no WPF, no Win32).</summary>
public static class PresencePolicy
{
    public const string HiddenReason = "hidden";
    public const string MinimizedReason = "minimised";
    public const string CloakedReason = "on another desktop";
    public const string CoveredReason = "covered by other windows";
    public const string DisplayOffReason = "the display is off";
    public const string LockedReason = "the PC is locked";

    /// <summary>Why nobody can see the window, or null when it can be seen (or Compatibility rendering is on).</summary>
    public static string? WhyUnseen(PresenceFacts f) =>
        f.Compatibility ? null
        : f.SessionLocked ? LockedReason
        : f.DisplayOff ? DisplayOffReason
        : !f.Shown ? HiddenReason
        : f.Minimized ? MinimizedReason
        : f.Cloaked ? CloakedReason
        : f.Covered ? CoveredReason
        : null;

    public static bool IsSeen(PresenceFacts f) => WhyUnseen(f) is null;

    /// <summary>
    /// Whether an element's visuals should be driven: it's loaded, its own <c>IsVisible</c> is true and its window is seen.
    /// </summary>
    public static bool ShouldRun(bool loaded, bool elementVisible, bool windowSeen) => loaded && elementVisible && windowSeen;
}

/// <summary>An integer screen rectangle (left/top inclusive, right/bottom exclusive).</summary>
public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public bool IsEmpty => Right <= Left || Bottom <= Top;
    public ScreenRect Intersect(ScreenRect o) => new(Math.Max(Left, o.Left), Math.Max(Top, o.Top), Math.Min(Right, o.Right), Math.Min(Bottom, o.Bottom));
}

/// <summary>Whether a window is fully covered by the windows above it (cheap rectangle subtraction).</summary>
public static class CoverGeometry
{
    /// <summary>The most windows above ours that a check looks at; past that we say "not covered" (keep animating).</summary>
    public const int MaxWindows = 64;
    /// <summary>The most uncovered pieces tracked; past that we say "not covered".</summary>
    public const int MaxPieces = 256;

    /// <summary>
    /// Whether a window above ours can hide it: shown, not minimised, not cloaked, not see-through. Layered windows
    /// (per-pixel alpha, like Arctolite's own glass windows) and click-through windows never count, so a translucent
    /// overlay never pauses what's under it.
    /// </summary>
    public static bool Occludes(bool visible, bool minimized, bool cloaked, bool layered, bool transparent) =>
        visible && !minimized && !cloaked && !layered && !transparent;

    /// <summary>
    /// True when <paramref name="occluders"/> together cover every pixel of <paramref name="target"/>. Conservative: an
    /// empty target, too many windows or too many fragments answer false.
    /// </summary>
    public static bool FullyCovered(ScreenRect target, IEnumerable<ScreenRect> occluders)
    {
        if (target.IsEmpty) return false;
        var pieces = new List<ScreenRect> { target };
        int n = 0;
        foreach (var o in occluders)
        {
            if (++n > MaxWindows) return false;
            if (o.IsEmpty) continue;
            var next = new List<ScreenRect>(pieces.Count + 4);
            foreach (var p in pieces) Subtract(p, o, next);
            pieces = next;
            if (pieces.Count == 0) return true;
            if (pieces.Count > MaxPieces) return false;
        }
        return pieces.Count == 0;
    }

    /// <summary>Adds the parts of <paramref name="a"/> outside <paramref name="b"/> (up to four rectangles).</summary>
    public static void Subtract(ScreenRect a, ScreenRect b, List<ScreenRect> into)
    {
        var i = a.Intersect(b);
        if (i.IsEmpty) { into.Add(a); return; }
        if (a.Top < i.Top) into.Add(new(a.Left, a.Top, a.Right, i.Top));
        if (i.Bottom < a.Bottom) into.Add(new(a.Left, i.Bottom, a.Right, a.Bottom));
        if (a.Left < i.Left) into.Add(new(a.Left, i.Top, i.Left, i.Bottom));
        if (i.Right < a.Right) into.Add(new(i.Right, i.Top, a.Right, i.Bottom));
    }
}

/// <summary>
/// Keeps "is it running?" for a paused timer or frame loop: what the code wants and whether it's seen are separate, so
/// resuming never starts something the code had stopped, and code that starts it while unseen doesn't run it.
/// </summary>
public sealed class RunLatch
{
    bool _wanted, _seen = true;

    public bool Wanted => _wanted;
    public bool Seen => _seen;
    public bool Running => _wanted && _seen;

    /// <summary>Sets what the code wants; returns true when <see cref="Running"/> changed.</summary>
    public bool Want(bool on) { bool was = Running; _wanted = on; return was != Running; }

    /// <summary>Sets whether it's seen; returns true when <see cref="Running"/> changed.</summary>
    public bool SetSeen(bool on) { bool was = Running; _seen = on; return was != Running; }

    /// <summary>True when this change is a resume (paused only because it was unseen, now seen): time to catch up.</summary>
    public bool IsResume(bool wasSeen) => !wasSeen && _seen && _wanted;
}
