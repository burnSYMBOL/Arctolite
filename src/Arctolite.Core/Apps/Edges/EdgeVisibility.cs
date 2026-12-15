namespace Arctolite.Core.Apps.Edges;

/// <summary>When an edge handle steps aside (pure, so it can be tested).</summary>
public static class EdgeVisibility
{
    /// <summary>
    /// A handle is hidden only while the session is locked, Edges is switched off, the launcher is open and the user
    /// asked for handles to hide then (off by default), or a game runs in exclusive full screen on its monitor and the
    /// handle is set to step aside for that (off by default). Arctolite's home and its full-screen app windows never
    /// count as full screen: <paramref name="exclusiveFullScreenHere"/> is only true for exclusive (Direct3D)
    /// full-screen games and presentations of other programs.
    /// </summary>
    public static bool HandleHidden(bool locked, bool edgesOn, bool hideWhileLauncherOpen, bool launcherVisible, bool autoHideFullScreen, bool exclusiveFullScreenHere) =>
        HiddenReason(locked, edgesOn, hideWhileLauncherOpen, launcherVisible, autoHideFullScreen, exclusiveFullScreenHere, centerOpenOverBand: false) is not null;

    /// <summary>
    /// Why a handle is hidden (for the log), or null when it shows. <paramref name="centerOpenOverBand"/>: a top or
    /// bottom band while Arctolite Center is open (it has its own controls there).
    /// </summary>
    public static string? HiddenReason(bool locked, bool edgesOn, bool hideWhileLauncherOpen, bool launcherVisible, bool autoHideFullScreen, bool exclusiveFullScreenHere, bool centerOpenOverBand)
    {
        if (locked) return "the PC is locked";
        if (!edgesOn) return "Edges is switched off";
        if (hideWhileLauncherOpen && launcherVisible) return "the launcher is open and \"Hide handles while Arctolite is open\" is on";
        if (autoHideFullScreen && exclusiveFullScreenHere) return "a game or presentation is in exclusive full screen and the handle is set to hide then";
        if (centerOpenOverBand) return "Arctolite Center is open";
        return null;
    }

    /// <summary>
    /// Whether the classic Arctolite Center tab / open-windows pill (the launcher's own edge panels) should give way to
    /// an Edges band on that edge: Edges runs, is on, and has an enabled handle on that side.
    /// </summary>
    public static bool EdgesOwnsSide(EdgesConfig? c, bool running, EdgeSide side) =>
        running && c is { Enabled: true } && c.Handles.Any(h => h is { Enabled: true } && h.Side == side);
}
