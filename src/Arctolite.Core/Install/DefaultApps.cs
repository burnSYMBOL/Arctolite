namespace Arctolite.Core.Install;

/// <summary>One kind of file or link Arctolite can open by default: its ProgID, the app switch and what it covers.</summary>
public sealed record DefaultAppType(string ProgId, string AppKey, string AppName, string TypeName, string Label,
    IReadOnlyList<string> Extensions, IReadOnlyList<string> Protocols)
{
    /// <summary>The app's command-line switch ("--reader").</summary>
    public string Switch => "--" + AppKey;
    /// <summary>The shell open command Windows runs: <c>"Arctolite.exe" --reader "%1"</c>.</summary>
    public string Command(string exe) => $"\"{exe}\" {Switch} \"%1\"";
}

/// <summary>A registry value to write under HKCU (Value null = a key only; Name "" = the key's default value).</summary>
public sealed record RegistryWrite(string Key, string? Name, string? Value);

/// <summary>
/// Arctolite in Windows' Default apps (per user, HKCU, no admin): one registered app "Arctolite" whose Capabilities
/// list every file type and link it opens (Settings › Apps › Default apps › Arctolite), plus a StartMenuInternet entry
/// so Arctolite Browser is offered as a web browser. Windows never lets an app make itself the default: the user
/// confirms each type on that page (<see cref="SettingsUri"/>). Windows' choice is read from UserChoice.
/// </summary>
public static class DefaultApps
{
    /// <summary>The name in HKCU\Software\RegisteredApplications (no space: the Settings link needs no escaping).</summary>
    public const string RegisteredName = "Arctolite";
    public const string CapabilitiesKey = @"Software\Arctolite\Capabilities";
    public const string AppKey = @"Software\Arctolite";
    /// <summary>The browser's StartMenuInternet entry and its registered name.</summary>
    public const string BrowserClientKey = @"Software\Clients\StartMenuInternet\Arctolite";
    public const string BrowserRegisteredName = "Arctolite Browser";
    public const string RegisteredApplicationsKey = @"Software\RegisteredApplications";
    public const string SettingsUri = "ms-settings:defaultapps?registeredAppUser=" + RegisteredName;

    /// <summary>ProgIDs earlier versions registered (Open with for Player and Photos; the old Glass apps): removed on uninstall.</summary>
    public static readonly string[] LegacyProgIds = { "ArctolitePlayer.Media", "ArctolitePhotos.Image", "GlassPhotos.Image", "GlassPlayer.Media" };
    public static readonly string[] LegacyAppKeys = { @"Software\ArctolitePlayer", @"Software\ArctolitePhotos" };
    public static readonly string[] LegacyRegisteredNames = { "ArctolitePlayer", "ArctolitePhotos" };

    public static readonly string[] HtmlExtensions = { ".htm", ".html", ".shtml", ".xht", ".xhtml", ".mht", ".mhtml" };
    public static readonly string[] TextExtensions = { ".txt", ".md", ".markdown", ".log", ".ini", ".csv", ".json", ".xml", ".yaml", ".yml" };
    public static readonly string[] ComicExtensions = { ".cbz", ".cbr", ".cb7", ".cbt" };
    public static readonly string[] EbookExtensions = { ".epub", ".mobi", ".azw3", ".azw", ".fb2", ".fbz", ".prc" };

    /// <summary>
    /// Every type Arctolite offers, in the order Settings › Default apps lists them. The picture, video and music
    /// lists come from the apps (Photos, Player, Music) so they stay the same as what those apps open.
    /// </summary>
    public static IReadOnlyList<DefaultAppType> Types(IEnumerable<string> images, IEnumerable<string> videos, IEnumerable<string> audio) => new DefaultAppType[]
    {
        new("Arctolite.Browser.HTML", "browser", "Arctolite Browser", "Web page (Arctolite Browser)", "Web links and pages", HtmlExtensions, new[] { "http", "https" }),
        new("Arctolite.PDF", "reader", "Arctolite Reader", "PDF document (Arctolite Reader)", "PDF documents", new[] { ".pdf" }, Array.Empty<string>()),
        new("Arctolite.EPUB", "reader", "Arctolite Reader", "E-book (Arctolite Reader)", "E-books (EPUB and others)", EbookExtensions, Array.Empty<string>()),
        new("Arctolite.CBZ", "reader", "Arctolite Reader", "Comic book (Arctolite Reader)", "Comic books (CBZ, CBR)", ComicExtensions, Array.Empty<string>()),
        new("Arctolite.Image", "photos", "Arctolite Photos", "Picture (Arctolite Photos)", "Pictures", Clean(images), Array.Empty<string>()),
        new("Arctolite.Video", "player", "Arctolite Player", "Video (Arctolite Player)", "Videos", Clean(videos), Array.Empty<string>()),
        new("Arctolite.Audio", "music", "Arctolite Music", "Song (Arctolite Music)", "Music", Clean(audio).Except(Clean(videos)).ToArray(), Array.Empty<string>()),
        new("Arctolite.Text", "notes", "Arctolite Notes", "Text file (Arctolite Notes)", "Text files", TextExtensions, Array.Empty<string>()),
        new("Arctolite.Calendar", "calendar", "Arctolite Calendar", "Calendar (Arctolite Calendar)", "Calendar files (.ics)", new[] { ".ics" }, new[] { "webcal" }),
        new("Arctolite.Mail", "mail", "Arctolite Mail", "Email message (Arctolite Mail)", "Email (.eml and mailto links)", new[] { ".eml" }, new[] { "mailto" }),
    };

    static string[] Clean(IEnumerable<string> exts) => exts.Select(e => e.Trim().ToLowerInvariant()).Where(e => e.Length > 1 && e[0] == '.').Distinct().ToArray();

    /// <summary>
    /// Every registry value that registers Arctolite with Default apps. <paramref name="icon"/> is "path,index" (or
    /// just the exe). Safe to write again at every start (repairs a moved exe after an update).
    /// </summary>
    public static List<RegistryWrite> Plan(string exe, string icon, IReadOnlyList<DefaultAppType> types)
    {
        var w = new List<RegistryWrite>();
        void Set(string key, string? name, string? value) => w.Add(new RegistryWrite(key, name, value));
        foreach (var t in types)
        {
            var k = @"Software\Classes\" + t.ProgId;
            Set(k, "", t.TypeName);
            Set(k, "FriendlyTypeName", t.TypeName);
            if (t.Protocols.Count > 0) Set(k, "URL Protocol", "");
            Set(k + @"\DefaultIcon", "", icon);
            Set(k + @"\Application", "ApplicationName", t.AppName);
            Set(k + @"\Application", "ApplicationIcon", icon);
            Set(k + @"\Application", "ApplicationCompany", "Arctolite");
            Set(k + @"\shell\open", "FriendlyAppName", t.AppName);
            Set(k + @"\shell\open\command", "", t.Command(exe));
            foreach (var ext in t.Extensions) Set($@"Software\Classes\{ext}\OpenWithProgids", t.ProgId, "");
        }
        Set(AppKey, "", "Arctolite");
        Set(CapabilitiesKey, "ApplicationName", "Arctolite");
        Set(CapabilitiesKey, "ApplicationDescription", "Arctolite's apps: Browser, Reader, Photos, Player, Music, Notes, Calendar and Mail.");
        Set(CapabilitiesKey, "ApplicationIcon", icon);
        foreach (var t in types)
        {
            foreach (var ext in t.Extensions) Set(CapabilitiesKey + @"\FileAssociations", ext, t.ProgId);
            foreach (var p in t.Protocols) Set(CapabilitiesKey + @"\URLAssociations", p, t.ProgId);
        }
        Set(RegisteredApplicationsKey, RegisteredName, CapabilitiesKey);

        // 3.16: each app on its own as well ("Arctolite Reader" with just its types), so Settings › Default apps can
        // open Windows' page for one app, where Windows 11 24H2+ has a "Set default" button for all of its types.
        // The browser already has its own (StartMenuInternet, below).
        foreach (var g in DefaultAppStatus.Groups(types).Where(g => g.AppKey != "browser"))
        {
            var cap = PerAppCapabilitiesKey(g.AppKey);
            Set(cap, "ApplicationName", g.AppName);
            Set(cap, "ApplicationDescription", $"{g.AppName}, one of Arctolite's apps.");
            Set(cap, "ApplicationIcon", icon);
            foreach (var t in g.Types)
            {
                foreach (var ext in t.Extensions) Set(cap + @"\FileAssociations", ext, t.ProgId);
                foreach (var p in t.Protocols) Set(cap + @"\URLAssociations", p, t.ProgId);
            }
            Set(RegisteredApplicationsKey, g.RegisteredName, cap);
        }

        // Arctolite Browser as a web browser (Default apps › Web browser, and the browser list).
        var browser = types.FirstOrDefault(t => t.AppKey == "browser");
        if (browser is not null)
        {
            var c = BrowserClientKey;
            Set(c, "", BrowserRegisteredName);
            Set(c + @"\DefaultIcon", "", icon);
            Set(c + @"\shell\open\command", "", $"\"{exe}\" --browser");
            Set(c + @"\Capabilities", "ApplicationName", BrowserRegisteredName);
            Set(c + @"\Capabilities", "ApplicationDescription", "The web like Safari on an iPhone, with extensions.");
            Set(c + @"\Capabilities", "ApplicationIcon", icon);
            Set(c + @"\Capabilities\StartMenu", "StartMenuInternet", "Arctolite");
            foreach (var ext in browser.Extensions) Set(c + @"\Capabilities\FileAssociations", ext, browser.ProgId);
            foreach (var p in browser.Protocols) Set(c + @"\Capabilities\URLAssociations", p, browser.ProgId);
            Set(RegisteredApplicationsKey, BrowserRegisteredName, c + @"\Capabilities");
        }
        return w;
    }

    /// <summary>Keys removed on uninstall (whole trees) — the OpenWithProgids values are removed per ProgID.</summary>
    public static IEnumerable<string> KeysToRemove(IReadOnlyList<DefaultAppType> types) =>
        types.Select(t => @"Software\Classes\" + t.ProgId).Distinct()
            .Concat(LegacyProgIds.Select(p => @"Software\Classes\" + p))
            .Concat(new[] { AppKey, BrowserClientKey })
            .Concat(LegacyAppKeys);

    /// <summary>The RegisteredApplications values removed on uninstall.</summary>
    public static IEnumerable<string> RegisteredNamesToRemove() => new[] { RegisteredName, BrowserRegisteredName }
        .Concat(PerAppKeys.Select(PerAppRegisteredName)).Concat(LegacyRegisteredNames);

    /// <summary>The apps that get their own entry in Default apps (besides "Arctolite" and "Arctolite Browser").</summary>
    public static readonly string[] PerAppKeys = { "reader", "photos", "player", "music", "notes", "calendar", "mail" };

    /// <summary>One app's registered name ("Arctolite.Reader": no space, so its Settings link needs no escaping).</summary>
    public static string PerAppRegisteredName(string appKey) => "Arctolite." + Pascal(appKey);

    /// <summary>Where one app's capabilities live (under <see cref="AppKey"/>, so uninstall removes them with it).</summary>
    public static string PerAppCapabilitiesKey(string appKey) => AppKey + @"\Apps\" + Pascal(appKey) + @"\Capabilities";

    /// <summary>Windows' Default apps page for one registered app (choose it per type there, or "Set default" on 24H2+).</summary>
    public static string SettingsUriFor(string registeredName) => "ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(registeredName);

    static string Pascal(string key) => key.Length == 0 ? key : char.ToUpperInvariant(key[0]) + key[1..];

    /// <summary>All ProgIDs (current and older) whose OpenWithProgids values are removed on uninstall.</summary>
    public static IEnumerable<string> ProgIdsToRemove(IReadOnlyList<DefaultAppType> types) => types.Select(t => t.ProgId).Concat(LegacyProgIds).Distinct();

    /// <summary>
    /// Whether Windows' choice (the ProgId in UserChoice of an extension or link) is Arctolite: the type's own ProgID,
    /// or one an earlier version registered for the same app (Player's and Photos' Open with entries).
    /// </summary>
    public static bool IsArctoliteChoice(string? userChoiceProgId, DefaultAppType type)
    {
        if (string.IsNullOrWhiteSpace(userChoiceProgId)) return false;
        if (string.Equals(userChoiceProgId, type.ProgId, StringComparison.OrdinalIgnoreCase)) return true;
        return type.AppKey switch
        {
            "photos" => userChoiceProgId.Equals("ArctolitePhotos.Image", StringComparison.OrdinalIgnoreCase) || userChoiceProgId.Equals("GlassPhotos.Image", StringComparison.OrdinalIgnoreCase),
            "player" or "music" => userChoiceProgId.Equals("ArctolitePlayer.Media", StringComparison.OrdinalIgnoreCase) || userChoiceProgId.Equals("GlassPlayer.Media", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    /// <summary>
    /// The type's status from Windows' choices: (how many of its extensions/links Arctolite is the default for, out
    /// of how many have been checked). <paramref name="choice"/> gives UserChoice's ProgId for ".pdf" or "https".
    /// The representative ones are checked (the first few), since a type can list dozens of extensions.
    /// </summary>
    public static (int ours, int total) Status(DefaultAppType type, Func<string, string?> choice, int sample = 4)
    {
        var keys = type.Protocols.Concat(type.Extensions.Take(sample)).ToList();
        int ours = keys.Count(k => IsArctoliteChoice(choice(k), type));
        return (ours, keys.Count);
    }

    /// <summary>
    /// A command line Windows (or "Open with") passed without an app switch: a file, folder or link. Returns the
    /// switch that opens it ("--reader"), or null when nothing here handles it. Folders open in Arctolite Files.
    /// </summary>
    public static string? SwitchFor(string arg, IReadOnlyList<DefaultAppType> types, Func<string, bool>? isDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(arg) || arg.StartsWith("--", StringComparison.Ordinal)) return null;
        int colon = arg.IndexOf(':');
        if (colon > 1 && Uri.TryCreate(arg, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            var scheme = uri.Scheme.ToLowerInvariant();
            return types.FirstOrDefault(t => t.Protocols.Contains(scheme))?.Switch;
        }
        if (isDirectory?.Invoke(arg) == true) return "--files";
        var ext = Path.GetExtension(arg).ToLowerInvariant();
        if (ext.Length == 0) return null;
        return types.FirstOrDefault(t => t.Extensions.Contains(ext))?.Switch;
    }

    /// <summary>
    /// The command line as the app router expects it: a bare file/link from Windows gets its app's switch in front
    /// ("Arctolite.exe C:\a.pdf" → "--reader C:\a.pdf"; several videos → "--player a b"). Anything with a switch is
    /// left as it is.
    /// </summary>
    public static string[] Normalize(string[] args, IReadOnlyList<DefaultAppType> types, Func<string, bool>? isDirectory = null)
    {
        if (args.Length == 0 || args.Any(a => a.StartsWith("--", StringComparison.Ordinal))) return args;
        var sw = SwitchFor(args[0], types, isDirectory);
        if (sw is null) return args;
        return sw == "--player" ? new[] { sw }.Concat(args).ToArray() : new[] { sw, args[0] };
    }

    /// <summary>What Arctolite Browser opens for an argument: links as they are, a local page as a file:/// address.</summary>
    public static string BrowserTarget(string arg)
    {
        if (Uri.TryCreate(arg, UriKind.Absolute, out var u) && !u.IsFile) return arg;
        if (Path.IsPathFullyQualified(arg) || arg.StartsWith(@"\\", StringComparison.Ordinal))
            try { return new Uri(arg).AbsoluteUri; } catch { }
        return arg;
    }
}
