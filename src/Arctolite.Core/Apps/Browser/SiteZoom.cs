namespace Arctolite.Core.Apps.Browser;

/// <summary>
/// Page zoom Chrome's way: fixed steps (25 % … 500 %) for Ctrl + / Ctrl −, remembered per site (by host, "www."
/// dropped) so a site opens at the zoom you left it; 100 % (or the default) isn't stored.
/// </summary>
public static class SiteZoom
{
    public static readonly double[] Steps = { 0.25, 0.33, 0.5, 0.67, 0.75, 0.8, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0, 5.0 };
    public const double Min = 0.25, Max = 5.0;

    /// <summary>The next step up or down from the current factor (a factor between steps goes to the nearest one beyond it).</summary>
    public static double Next(double current, bool up)
    {
        if (up) { foreach (var s in Steps) if (s > current + 0.001) return s; return Max; }
        for (int i = Steps.Length - 1; i >= 0; i--) if (Steps[i] < current - 0.001) return Steps[i];
        return Min;
    }

    /// <summary>The key a site's zoom is kept under: its host, lower case, without "www."; "" for non-web pages.</summary>
    public static string Key(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.Host.Length == 0) return "";
        var h = u.Host.ToLowerInvariant();
        return h.StartsWith("www.", StringComparison.Ordinal) ? h[4..] : h;
    }

    /// <summary>The zoom a page opens at: its site's, else the default.</summary>
    public static double For(IReadOnlyDictionary<string, double> sites, string? url, double defaultZoom = 1.0)
    {
        var k = Key(url);
        return k.Length > 0 && sites.TryGetValue(k, out var z) ? Clamp(z) : Clamp(defaultZoom);
    }

    /// <summary>Remembers a site's zoom (the default removes it). Returns false for pages that aren't websites.</summary>
    public static bool Remember(Dictionary<string, double> sites, string? url, double zoom, double defaultZoom = 1.0)
    {
        var k = Key(url);
        if (k.Length == 0) return false;
        zoom = Clamp(zoom);
        if (Math.Abs(zoom - Clamp(defaultZoom)) < 0.005) sites.Remove(k);
        else sites[k] = Math.Round(zoom, 2);
        return true;
    }

    public static double Clamp(double z) => double.IsFinite(z) ? Math.Clamp(z, Min, Max) : 1.0;

    /// <summary>"125 %" (rounded).</summary>
    public static string Label(double z) => $"{Math.Round(z * 100):0} %";

    /// <summary>Repairs a loaded table: valid keys and values, at most 1000 sites.</summary>
    public static Dictionary<string, double> Sanitize(Dictionary<string, double>? sites) =>
        (sites ?? new()).Where(p => !string.IsNullOrWhiteSpace(p.Key) && p.Key.Length < 256 && double.IsFinite(p.Value) && Math.Abs(p.Value - 1) > 0.005)
            .Take(1000).ToDictionary(p => p.Key.Trim().ToLowerInvariant(), p => Clamp(p.Value));
}
