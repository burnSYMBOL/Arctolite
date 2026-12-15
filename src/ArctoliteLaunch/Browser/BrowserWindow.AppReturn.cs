using System.Windows;
using System.Windows.Automation;
using Arctolite.Services;

namespace Arctolite.UI.Browser;

/// <summary>
/// The way back to the Arctolite app that opened a page (News opens a story in a new tab): a "‹ News" pill in the
/// browser's bar, and Back on the tab's first page, take you there.
/// </summary>
/// <param name="Label">The app's short name on the pill ("News").</param>
/// <param name="Back">Brings the app back to the front (where you were in it).</param>
public sealed record BrowserReturn(string Label, Action Back);

public sealed partial class BrowserWindow
{
    static (string Url, BrowserReturn Back, DateTime At)? _expectedReturn;

    /// <summary>
    /// An app is about to open <paramref name="url"/> in the browser (through the launcher): the tab that opens it gets
    /// a way back to the app. Call just before opening; it's forgotten if no tab opens that address soon.
    /// </summary>
    public static void ExpectReturn(string url, BrowserReturn back) => _expectedReturn = (url, back, DateTime.UtcNow);

    /// <summary>The way back for a tab opening <paramref name="url"/>, when an app asked for one (once).</summary>
    static BrowserReturn? TakeReturn(string? url)
    {
        if (_expectedReturn is not { } e || url is null) return null;
        if ((DateTime.UtcNow - e.At).TotalSeconds > 30) { _expectedReturn = null; return null; }
        if (!string.Equals(e.Url, url, StringComparison.Ordinal)) return null;
        _expectedReturn = null;
        return e.Back;
    }

    GlassButton? _returnPill;

    /// <summary>The "‹ News" pill at the left of the bar (only on tabs an app opened).</summary>
    GlassButton ReturnPill()
    {
        if (_returnPill is not null) return _returnPill;
        var b = new GlassButton(Glyph.ChevronLeft, "", accent: true, glyphSize: 14)
        {
            Height = 42, MinHeight = 42, MinWidth = 42, Padding = new Thickness(10, 0, 14, 0), CornerRadius = new CornerRadius(21),
            Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
        };
        b.Click += ReturnToApp;
        _left.Children.Insert(0, b);
        return _returnPill = b;
    }

    /// <summary>Shows the pill for the current tab (called with the rest of the bar).</summary>
    void UpdateReturnPill()
    {
        var back = _cur?.Return;
        if (back is null && _returnPill is null) return;
        var pill = ReturnPill();
        pill.Visibility = back is null ? Visibility.Collapsed : Visibility.Visible;
        if (back is null) return;
        pill.Text = back.Label;
        AutomationProperties.SetName(pill, "Back to " + back.Label);
        pill.ToolTip = "Back to " + back.Label + " (closes this tab)";
    }

    /// <summary>
    /// Done reading: back to the app that opened this tab, where you were. The tab closes (it was only opened for
    /// that page), and so does the browser window when that was its only tab.
    /// </summary>
    bool _closingWindow;

    void ReturnToApp()
    {
        if (_cur is not { Return: { } back } t) return;
        try { back.Back(); }
        catch (Exception ex) { Log.Warn("Browser: going back to " + back.Label + ": " + ex.Message); }
        bool last = _tabs.Count == 1;
        _closingWindow = last; // the window closes too: no blank tab to replace it
        CloseTab(t);
        if (last) { ArctoliteWindows.HandOff(); Close(); } // going to News, not the launcher
    }
}
