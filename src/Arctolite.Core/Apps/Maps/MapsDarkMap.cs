using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Maps;

/// <summary>
/// "Dark map (approximation)" for Google Maps' website, which has no dark map on the desktop: in a dark look, a CSS
/// filter (invert(0.9) hue-rotate(180deg)) on the map canvas only (<c>#scene</c>, Google's map widget; never the side
/// panel, photos or thumbnails), and never while the canvas shows imagery (satellite, Street View, photos), which an
/// inverted filter would turn into negatives. The page script (<see cref="Script"/>) re-checks the address as Google
/// changes it in place, using the same <see cref="ImageryPattern"/> as <see cref="IsImagery"/>.
/// The OpenStreetMap map doesn't need it: it uses OpenFreeMap's real dark style.
/// </summary>
public static class MapsDarkMap
{
    /// <summary>The filter, as asked for: a softened invert with the hues turned back.</summary>
    public const string Filter = "invert(0.9) hue-rotate(180deg)";

    /// <summary>
    /// Addresses whose canvas is imagery: Street View and photos (<c>,3a,</c> in the view, <c>!1e2</c> in data),
    /// satellite (<c>!1e3</c> in data, or the view in metres across, <c>,1234m</c>), and the documented
    /// <c>map_action=pano</c> / <c>basemap=satellite</c> addresses before Google rewrites them. Written to work in both
    /// .NET and JavaScript regular expressions.
    /// </summary>
    public const string ImageryPattern = @",3a,|!1e2|!1e3|map_action=pano|basemap=satellite|@-?\d+(?:\.\d+)?,-?\d+(?:\.\d+)?,\d+(?:\.\d+)?m";

    static readonly Regex Imagery = new(ImageryPattern, RegexOptions.CultureInvariant);

    /// <summary>True when the address shows satellite, Street View or photo imagery (no dark filter there).</summary>
    public static bool IsImagery(string? url) => !string.IsNullOrEmpty(url) && Imagery.IsMatch(url);

    /// <summary>Whether the page should get the dark filter at all (it still skips imagery itself).</summary>
    public static bool Wanted(bool darkScheme, bool setting, bool openStreetMap) => darkScheme && setting && !openStreetMap;

    /// <summary>True when the filter is on for this address right now.</summary>
    public static bool Applies(bool darkScheme, bool setting, bool openStreetMap, string? url) =>
        Wanted(darkScheme, setting, openStreetMap) && !IsImagery(url);

    /// <summary>
    /// The page script: keeps a style element with the filter on <c>#scene</c> while <paramref name="on"/> and the
    /// address isn't imagery; checks again whenever Google changes the address (history) and every 400 ms.
    /// <c>window.__arctoliteDarkMap(bool)</c> turns it on or off live.
    /// </summary>
    public static string Script(bool on) =>
        "(() => {\n" +
        "  if (!/(^|\\.)google\\./.test(location.hostname)) return;\n" +
        "  const RX = new RegExp(" + JsonSerializer.Serialize(ImageryPattern) + ");\n" +
        "  const CSS = '#scene, .widget-scene { filter: " + Filter + " !important; }';\n" +
        "  let on = " + (on ? "true" : "false") + ";\n" +
        "  function apply() {\n" +
        "    try {\n" +
        "      const want = on && !RX.test(location.href);\n" +
        "      let el = document.getElementById('arctolite-dark-map');\n" +
        "      if (want && !el) { el = document.createElement('style'); el.id = 'arctolite-dark-map'; el.textContent = CSS; (document.head || document.documentElement).appendChild(el); }\n" +
        "      else if (!want && el) el.remove();\n" +
        // A strict style-src CSP would block the style element: set the filter through the CSSOM too (CSP allows that).
        "      for (const n of document.querySelectorAll('#scene, .widget-scene')) {\n" +
        "        if (want) { if (!n.dataset.arctoliteDark) { n.dataset.arctoliteDark = '1'; n.style.setProperty('filter', '" + Filter + "', 'important'); } }\n" +
        "        else if (n.dataset.arctoliteDark) { delete n.dataset.arctoliteDark; n.style.removeProperty('filter'); }\n" +
        "      }\n" +
        "    } catch (e) { }\n" +
        "  }\n" +
        "  window.__arctoliteDarkMap = v => { on = !!v; apply(); };\n" +
        "  if (!window.__arctoliteDarkMapHooked) {\n" +
        "    window.__arctoliteDarkMapHooked = true;\n" +
        "    for (const k of ['pushState', 'replaceState']) {\n" +
        "      const f = history[k];\n" +
        "      history[k] = function () { const r = f.apply(this, arguments); try { apply(); } catch (e) { } return r; };\n" +
        "    }\n" +
        "    window.addEventListener('popstate', () => apply());\n" +
        "    document.addEventListener('DOMContentLoaded', () => apply());\n" +
        "    setInterval(() => apply(), 400);\n" +
        "  }\n" +
        "  apply();\n" +
        "})();";

    /// <summary>Turns the filter on or off in the page now (after <see cref="Script"/> ran there).</summary>
    public static string SetScript(bool on) => "window.__arctoliteDarkMap && window.__arctoliteDarkMap(" + (on ? "true" : "false") + ");";
}
