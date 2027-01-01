using Arctolite.Services;

namespace Arctolite.UI;

/// <summary>Which app is in front, so the bar can come over it and give the keyboard back.</summary>
public static class Front
{
    static nint Workspace { get { Mac.Load("AppKit"); return Mac.Send(Mac.C("NSWorkspace"), Mac.S("sharedWorkspace")); } }
    static nint Me => Mac.Send(Mac.C("NSApplication"), Mac.S("sharedApplication"));
    public static int App() => Mac.Quiet ? 0 : Mac.Pool(() => { var a = Mac.Send(Workspace, Mac.S("frontmostApplication")); return a == 0 ? 0 : (int)Mac.Send(a, Mac.S("processIdentifier")); });
    public static void Back(int app)
    {
        if (Mac.Quiet || app <= 0 || app == Environment.ProcessId) return;
        Mac.Pool(() =>
        {
            var a = Mac.Send(Mac.C("NSRunningApplication"), Mac.S("runningApplicationWithProcessIdentifier:"), app); if (a == 0) return 0; var yield = Mac.S("yieldActivationToApplication:"); // macOS 14 and later: one app hands over to the next
            if ((byte)Mac.Send(Me, Mac.S("respondsToSelector:"), yield) != 0) Mac.Send(Me, yield, a); return Mac.Send(a, Mac.S("activateWithOptions:"), 0);
        });
    }
    /// <summary>Over every app, on the desktop you're on and beside full-screen windows; its shadow is drawn, not macOS'.</summary>
    public static void Float(Window w)
    {
        if (Mac.Quiet || w.TryGetPlatformHandle()?.Handle is not { } h || h == 0) return;
        Mac.Pool(() => { Mac.Send(h, Mac.S("setCollectionBehavior:"), 1 | 1 << 8); return Mac.Send(h, Mac.S("setHasShadow:"), 0); });
    }
    /// <summary>With a window: an ordinary app in the Dock. Without one: only the menu bar item.</summary>
    public static void InDock(bool on) { if (!Mac.Quiet) Mac.Pool(() => Mac.Send(Me, Mac.S("setActivationPolicy:"), on ? 0 : 1)); }
    /// <summary>What the Dock icon's badge shows (also in the checks); null: none.</summary>
    public static string? Shown { get; private set; }
    /// <summary>The small red number on the Dock icon ("3"); null or "" takes it away.</summary>
    public static void Badge(string? text)
    {
        if (text == "") text = null; if (text == Shown) return; Shown = text; if (Mac.Quiet) return;
        Mac.Pool(() => Mac.Send(Mac.Send(Me, Mac.S("dockTile")), Mac.S("setBadgeLabel:"), text is null ? 0 : Mac.Str(text)));
    }
}
