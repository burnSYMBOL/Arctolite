namespace Arctolite.Core.Apps.Browser;

/// <summary>What happens when a site asks for something. Saved as a number: only append.</summary>
public enum PermissionState { Ask, Allow, Block }

/// <summary>
/// One remembered decision: a site (an origin like "https://meet.example.com", or "*" for the default every site
/// gets) and what it may do. Kind is a stable word (see <see cref="SitePermissions.Kinds"/>), never an engine number.
/// </summary>
public sealed class SitePermissionRule
{
    public string Origin { get; set; } = "";
    public string Kind { get; set; } = "";
    public PermissionState State { get; set; }
}

/// <summary>
/// Site permissions the Chrome way: camera, microphone, location, notifications… asked once per site, then remembered
/// (Allow / Block), with a default per kind ("*") and Chrome's built-in defaults underneath. Private tabs inherit blocks
/// but never allows, and remember nothing. The microphone is blocked outright while Arctolite's microphone switch is off.
/// </summary>
public static class SitePermissions
{
    /// <summary>The kinds Arctolite shows, in the order Chrome's site settings list them, with names and icons.</summary>
    public static readonly IReadOnlyList<(string kind, string name, string glyph)> Kinds = new[]
    {
        ("location", "Location", ""),
        ("camera", "Camera", ""),
        ("microphone", "Microphone", ""),
        ("notifications", "Notifications", ""),
        ("clipboard", "Clipboard", ""),
        ("sensors", "Motion sensors", ""),
        ("midi", "MIDI devices", ""),
        ("downloads", "Automatic downloads", ""),
        ("files", "File editing", ""),
        ("autoplay", "Sound and autoplay", ""),
        ("fonts", "Fonts on your PC", ""),
        ("windows", "Window management", ""),
    };

    /// <summary>The engine's permission names (WebView2's CoreWebView2PermissionKind) → Arctolite's kinds.</summary>
    public static string? FromEngine(string engineKind) => engineKind switch
    {
        "Microphone" => "microphone",
        "Camera" => "camera",
        "Geolocation" => "location",
        "Notifications" => "notifications",
        "OtherSensors" => "sensors",
        "ClipboardRead" => "clipboard",
        "MultipleAutomaticDownloads" => "downloads",
        "FileReadWrite" => "files",
        "Autoplay" => "autoplay",
        "LocalFonts" => "fonts",
        "MidiSystemExclusiveMessages" => "midi",
        "WindowManagement" => "windows",
        _ => null,
    };

    public static string Name(string kind) => Kinds.FirstOrDefault(k => k.kind == kind).name ?? kind;
    public static string GlyphOf(string kind) => Kinds.FirstOrDefault(k => k.kind == kind).glyph ?? "";

    /// <summary>Chrome's defaults when nothing is set: sensors and autoplay allowed, the rest asked.</summary>
    public static PermissionState BuiltInDefault(string kind) => kind is "sensors" or "autoplay" ? PermissionState.Allow : PermissionState.Ask;

    /// <summary>"HTTPS://Www.Example.com:443/path" → "https://www.example.com" (default ports dropped); "" if not a web origin.</summary>
    public static string Origin(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.Host.Length == 0) return "";
        return u.IsDefaultPort ? $"{u.Scheme}://{u.Host.ToLowerInvariant()}" : $"{u.Scheme}://{u.Host.ToLowerInvariant()}:{u.Port}";
    }

    /// <summary>What the site gets without asking: its own rule, else the default for the kind, else Chrome's default.</summary>
    public static PermissionState Decide(IEnumerable<SitePermissionRule> rules, string origin, string kind, bool isPrivate = false, bool microphoneAllowed = true)
    {
        if (kind == "microphone" && !microphoneAllowed) return PermissionState.Block;
        var list = rules as IList<SitePermissionRule> ?? rules.ToList();
        var site = list.FirstOrDefault(r => r.Kind == kind && string.Equals(r.Origin, origin, StringComparison.OrdinalIgnoreCase));
        var any = list.FirstOrDefault(r => r.Kind == kind && r.Origin == "*");
        var state = site?.State ?? any?.State ?? BuiltInDefault(kind);
        // Private tabs: a site's remembered Allow doesn't carry over (ask again), a Block does.
        if (isPrivate && state == PermissionState.Allow && site is not null) return any?.State == PermissionState.Block ? PermissionState.Block : PermissionState.Ask;
        // Pages that aren't secure can't use powerful features (Chrome's rule): camera, mic, location, notifications, clipboard.
        if (origin.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !IsLocal(origin) && kind is "camera" or "microphone" or "location" or "notifications" or "clipboard" or "midi" or "files" or "fonts" or "windows")
            return PermissionState.Block;
        return state;
    }

    static bool IsLocal(string origin) => Uri.TryCreate(origin, UriKind.Absolute, out var u) && (u.IsLoopback || u.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase));

    /// <summary>Remembers (or, with Ask, forgets) a site's decision.</summary>
    public static void Set(List<SitePermissionRule> rules, string origin, string kind, PermissionState state)
    {
        rules.RemoveAll(r => r.Kind == kind && string.Equals(r.Origin, origin, StringComparison.OrdinalIgnoreCase));
        if (state != PermissionState.Ask || origin == "*") rules.Add(new SitePermissionRule { Origin = origin, Kind = kind, State = state });
    }

    /// <summary>A site's own rules (for the site-info popup).</summary>
    public static List<SitePermissionRule> ForSite(IEnumerable<SitePermissionRule> rules, string origin) =>
        rules.Where(r => string.Equals(r.Origin, origin, StringComparison.OrdinalIgnoreCase)).OrderBy(r => IndexOf(r.Kind)).ToList();

    static int IndexOf(string kind) { for (int i = 0; i < Kinds.Count; i++) if (Kinds[i].kind == kind) return i; return 99; }

    /// <summary>Repairs a loaded list: known kinds, valid origins, one rule per site and kind, at most 2000.</summary>
    public static List<SitePermissionRule> Sanitize(List<SitePermissionRule>? rules)
    {
        var known = Kinds.Select(k => k.kind).ToHashSet();
        return (rules ?? new()).Where(r => r is not null && known.Contains(r.Kind ?? "") && Enum.IsDefined(r.State) && (r.Origin == "*" || Origin(r.Origin) == r.Origin))
            .GroupBy(r => (r.Origin.ToLowerInvariant(), r.Kind)).Select(g => g.Last())
            .Where(r => r.Origin == "*" || r.State != PermissionState.Ask)
            .Take(2000).ToList();
    }

    /// <summary>The question the prompt asks ("meet.example.com wants to use your camera").</summary>
    public static string Question(string origin, string kind)
    {
        var host = Uri.TryCreate(origin, UriKind.Absolute, out var u) ? u.Host : origin;
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];
        return host + kind switch
        {
            "location" => " wants to know your location",
            "camera" => " wants to use your camera",
            "microphone" => " wants to use your microphone",
            "notifications" => " wants to show notifications",
            "clipboard" => " wants to see text and images copied to the clipboard",
            "sensors" => " wants to use your device's motion sensors",
            "midi" => " wants full control of MIDI devices",
            "downloads" => " wants to download multiple files",
            "files" => " wants to edit files on your PC",
            "autoplay" => " wants to play sound",
            "fonts" => " wants to use the fonts on your PC",
            "windows" => " wants to manage windows on all your displays",
            _ => " wants a permission",
        };
    }
}
