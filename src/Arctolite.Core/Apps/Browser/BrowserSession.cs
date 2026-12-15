using Arctolite.Core.Settings;

namespace Arctolite.Core.Apps.Browser;

/// <summary>What a new window (or pop-up) request becomes.</summary>
public enum NewWindowAction { Tab, BackgroundTab, PopupWindow, Blocked }

/// <summary>
/// Start-up and windows: which tabs come back when the browser opens (Chrome's "On start-up": continue where you
/// left off, a new tab, the home page or pages of your own), whether to offer to restore after a crash, and the
/// pop-up rules for window.open (a tab, a small window for sized pop-ups such as sign-in, or blocked when no click
/// asked for it).
/// </summary>
public static class BrowserSession
{
    /// <summary>The addresses to open at start (not counting pinned tabs, which always come back).</summary>
    /// <returns>restore: bring back last time's tabs; open: addresses to open after them.</returns>
    public static (bool restore, List<string> open) Startup(BrowserStartup mode, IReadOnlyList<string> pages, string homePage)
    {
        return mode switch
        {
            BrowserStartup.Continue => (true, new()),
            BrowserStartup.HomePage => (false, new() { homePage }),
            BrowserStartup.Pages => (false, pages.Where(p => Uri.TryCreate(p, UriKind.Absolute, out var u) && u.Scheme is "http" or "https").Take(20).ToList()),
            _ => (false, new()),
        };
    }

    /// <summary>
    /// Offer "Restore tabs?" when the last session didn't close cleanly (the app or PC stopped) and its tabs weren't
    /// brought back anyway, and there's something to bring back.
    /// </summary>
    public static bool OfferCrashRestore(bool lastSessionOpen, bool restoredAnyway, int savedTabs) => lastSessionOpen && !restoredAnyway && savedTabs > 0;

    /// <summary>
    /// A page asked for a new window. A click with a modifier or a normal link target opens a tab; window.open with a
    /// size (sign-in, payment and chat pop-ups) gets a small window so the page that opened it keeps working; a pop-up
    /// no click asked for is blocked when the blocker is on (unless the site is allowed).
    /// </summary>
    public static NewWindowAction ForNewWindow(bool userInitiated, bool hasSize, bool hasPosition, bool blockPopups, bool siteAllowed, bool background = false)
    {
        if (!userInitiated && blockPopups && !siteAllowed) return NewWindowAction.Blocked;
        if (hasSize || hasPosition) return NewWindowAction.PopupWindow;
        return background ? NewWindowAction.BackgroundTab : NewWindowAction.Tab;
    }

    /// <summary>A pop-up window's size: what the page asked for, kept on screen and at least usable.</summary>
    public static (double w, double h) PopupSize(uint askedW, uint askedH, double screenW, double screenH)
    {
        double w = askedW == 0 ? 500 : askedW, h = askedH == 0 ? 600 : askedH;
        return (Math.Clamp(w, 320, Math.Max(320, screenW - 40)), Math.Clamp(h, 240, Math.Max(240, screenH - 40)));
    }

    /// <summary>Host key for the pop-up allow list ("www." dropped).</summary>
    public static string HostKey(string? url) => SiteZoom.Key(url);
}
