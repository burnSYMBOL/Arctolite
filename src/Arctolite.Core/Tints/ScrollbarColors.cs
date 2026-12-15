using System.Globalization;

namespace Arctolite.Core.Tints;

/// <summary>The three app looks a scroll bar has to sit on.</summary>
public enum ScrollbarSurface { Light, Dark, Oled }

/// <summary>
/// 3.16.2: the modern thin scroll bar's colours for an app look (no WPF, unit-tested): the WPF bar's thumb colour
/// (its template draws it at 38 % / 60 % on hover / 75 % dragging) and the same bar as CSS for web pages
/// (<c>::-webkit-scrollbar</c> in WebView2), so a message body's bar matches the window's. The track is always clear,
/// so on OLED black it is black; the thumb there is a dimmer grey than on Dark so it stays subtle.
/// </summary>
public static class ScrollbarColors
{
    /// <summary>The thumb's opacity at rest, under the pointer and while dragged (as the WPF template).</summary>
    public const double Rest = 0.38, Hover = 0.6, Drag = 0.75;

    /// <summary>The thumb's colour (before its opacity) on <paramref name="surface"/>.</summary>
    public static Rgb Thumb(ScrollbarSurface surface) => surface switch
    {
        ScrollbarSurface.Light => new Rgb(0x1C, 0x1C, 0x1E),
        ScrollbarSurface.Oled => new Rgb(0x9A, 0x9A, 0xA0),
        _ => new Rgb(0xFF, 0xFF, 0xFF),
    };

    /// <summary>
    /// CSS for a web page's scroll bars: thin, rounded, no arrows, clear track; it widens under the pointer.
    /// <paramref name="gutter"/> (#RRGGBB) paints the page's canvas, so the strip under the bar matches the app
    /// (a white "paper" e-mail on OLED black gets a black strip, not a white one); null leaves the page's own.
    /// </summary>
    public static string Css(ScrollbarSurface surface, string? gutter = null)
    {
        var t = Thumb(surface);
        string Rgba(double a) => string.Create(CultureInfo.InvariantCulture, $"rgba({t.R},{t.G},{t.B},{a:0.##})");
        var css = "::-webkit-scrollbar{width:12px;height:12px;background:transparent}"
            + "::-webkit-scrollbar-track,::-webkit-scrollbar-corner{background:transparent}"
            + "::-webkit-scrollbar-button{display:none;width:0;height:0}"
            + $"::-webkit-scrollbar-thumb{{background-color:{Rgba(Rest)};border-radius:6px;border:3px solid transparent;background-clip:content-box;min-height:40px;min-width:40px}}"
            + $"::-webkit-scrollbar-thumb:hover{{background-color:{Rgba(Hover)};border-width:1.5px}}"
            + $"::-webkit-scrollbar-thumb:active{{background-color:{Rgba(Drag)};border-width:1.5px}}";
        if (gutter is not null && ColorMath.TryParseHex(gutter, out var g))
            css += $"html{{background:{ColorMath.ToHex(g)}}}body{{min-height:100vh;box-sizing:border-box}}";
        return css;
    }
}
