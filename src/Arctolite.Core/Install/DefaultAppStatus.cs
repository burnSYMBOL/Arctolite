namespace Arctolite.Core.Install;

/// <summary>What opens one extension or link now.</summary>
public enum DefaultHandler
{
    /// <summary>You chose Arctolite (Windows' UserChoice).</summary>
    Arctolite,
    /// <summary>No choice was made and nothing else handles it: Windows opens it in Arctolite by itself.</summary>
    ArctoliteAutomatic,
    /// <summary>Another app (chosen, or that app's own registration).</summary>
    OtherApp,
    /// <summary>No choice and several apps could open it: Windows asks the first time.</summary>
    WindowsAsks,
}

/// <summary>
/// What the registry says about one extension (".epub") or link ("https"), read by the platform side.
/// <paramref name="UserChoice"/>: Windows' protected choice (UserChoice / UserChoiceLatest ProgId).
/// <paramref name="UserClassDefault"/>, <paramref name="MachineClassDefault"/>: HKCU / HKLM Software\Classes\.ext's
/// default value (only when that ProgID exists). <paramref name="OpenWith"/>: the ProgIDs in its OpenWithProgids
/// (existing ones, ours included). <paramref name="ProtocolHandler"/>: a link's own handler exists (HKCR\https\shell).
/// </summary>
public sealed record AssociationProbe(string? UserChoice, string? UserClassDefault = null, string? MachineClassDefault = null,
    IReadOnlyList<string>? OpenWith = null, bool ProtocolHandler = false)
{
    public static readonly AssociationProbe None = new((string?)null);
}

/// <summary>One extension or link of a type, and what opens it.</summary>
public sealed record KeyStatus(string Key, DefaultHandler Handler)
{
    public bool IsOurs => Handler is DefaultHandler.Arctolite or DefaultHandler.ArctoliteAutomatic;
    public bool IsLink => !Key.StartsWith('.');
    /// <summary>How it's shown: ".epub", or "https:" for a link.</summary>
    public string Display => DefaultAppStatus.KeyText(Key);
}

/// <summary>A type's extensions and links with what opens each.</summary>
public sealed record TypeStatus(DefaultAppType Type, IReadOnlyList<KeyStatus> Keys)
{
    public int Ours => Keys.Count(k => k.IsOurs);
    public int Total => Keys.Count;
    public bool AllOurs => Total > 0 && Ours == Total;
    public IReadOnlyList<KeyStatus> Remaining => Keys.Where(k => !k.IsOurs).ToList();
}

/// <summary>One Arctolite app and the types it opens, with its own page in Windows' Default apps.</summary>
public sealed record AppGroup(string AppKey, string AppName, string RegisteredName, IReadOnlyList<DefaultAppType> Types)
{
    /// <summary>Windows' Default apps page for just this app.</summary>
    public string SettingsUri => DefaultApps.SettingsUriFor(RegisteredName);
    /// <summary>Every extension and link it opens, in order (".epub", ".mobi"…, "http", "https").</summary>
    public IReadOnlyList<string> Keys => Types.SelectMany(DefaultAppStatus.KeysOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>
/// What's default now, and what Arctolite may do about it. Windows 10/11 protect your default apps (UserChoice is
/// hashed so programs can't forge it): Arctolite never writes it. It does what's allowed: registers every type (see
/// <see cref="DefaultApps.Plan"/>), opens by itself the extensions nothing else handles (the per-user class default,
/// only while no other app claims the type), and leads you through Windows' own page for the rest.
/// </summary>
public static class DefaultAppStatus
{
    /// <summary>Why it can't all happen by itself (shown in Settings › Default apps and the intro).</summary>
    public const string WhyNotAutomatic =
        "Windows 10 and 11 protect your default apps: only you can change them, on Windows' own Settings page, so no program can take over your files. " +
        "Arctolite registers every type below and already opens the ones no other app handles (marked automatic). For the rest, Windows needs you to choose Arctolite.";

    /// <summary>The tip for Windows 11 24H2 and later.</summary>
    public const string SetDefaultTip =
        "Windows 11 (24H2 and later): each app's page has a Set default button at the top that sets all of its types at once.";

    /// <summary>The apps in the order of their first type, each with its types.</summary>
    public static IReadOnlyList<AppGroup> Groups(IReadOnlyList<DefaultAppType> types) => types
        .GroupBy(t => t.AppKey, StringComparer.OrdinalIgnoreCase)
        .Select(g => new AppGroup(g.Key, g.First().AppName,
            g.Key.Equals("browser", StringComparison.OrdinalIgnoreCase) ? DefaultApps.BrowserRegisteredName : DefaultApps.PerAppRegisteredName(g.Key),
            g.ToList()))
        .ToList();

    /// <summary>A type's extensions then its links.</summary>
    public static IEnumerable<string> KeysOf(DefaultAppType t) => t.Extensions.Concat(t.Protocols);

    /// <summary>".epub" stays; a link scheme reads "https:".</summary>
    public static string KeyText(string key) => key.StartsWith('.') ? key : key + ":";

    /// <summary>A type's extensions and links as one line (".epub .mobi .azw3 · links: https: http:").</summary>
    public static string KeysLine(DefaultAppType t)
    {
        var ext = string.Join(" ", t.Extensions);
        var links = string.Join(" ", t.Protocols.Select(KeyText));
        return ext.Length == 0 ? "Links: " + links : links.Length == 0 ? ext : ext + " · links: " + links;
    }

    /// <summary>Any ProgID Arctolite registers (now or in an earlier version).</summary>
    public static bool IsOurProgId(string? progId, IReadOnlyList<DefaultAppType> all) =>
        !string.IsNullOrWhiteSpace(progId) && (all.Any(t => t.ProgId.Equals(progId, StringComparison.OrdinalIgnoreCase))
            || DefaultApps.LegacyProgIds.Contains(progId, StringComparer.OrdinalIgnoreCase));

    static bool Ours(string? progId, DefaultAppType type, IReadOnlyList<DefaultAppType> all) =>
        DefaultApps.IsArctoliteChoice(progId, type) || IsOurProgId(progId, all);

    static IEnumerable<string> Others(AssociationProbe p, IReadOnlyList<DefaultAppType> all) =>
        (p.OpenWith ?? Array.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x) && !IsOurProgId(x, all));

    /// <summary>What opens <paramref name="key"/> (an extension or a link of <paramref name="type"/>) now.</summary>
    public static DefaultHandler Classify(DefaultAppType type, string key, AssociationProbe p, IReadOnlyList<DefaultAppType> all)
    {
        if (!string.IsNullOrWhiteSpace(p.UserChoice))
            return Ours(p.UserChoice, type, all) ? DefaultHandler.Arctolite : DefaultHandler.OtherApp;
        if (!key.StartsWith('.'))
            // A link with no choice: its own handler (Edge for http, Outlook for mailto…), or Windows asks.
            return p.ProtocolHandler ? DefaultHandler.OtherApp : DefaultHandler.WindowsAsks;
        var cls = !string.IsNullOrWhiteSpace(p.UserClassDefault) ? p.UserClassDefault : p.MachineClassDefault;
        if (!string.IsNullOrWhiteSpace(cls))
            return Ours(cls, type, all) ? DefaultHandler.ArctoliteAutomatic : DefaultHandler.OtherApp;
        return Others(p, all).Any() ? DefaultHandler.WindowsAsks : DefaultHandler.ArctoliteAutomatic;
    }

    /// <summary>
    /// Whether Arctolite may make itself the opener of an extension through the per-user class default
    /// (HKCU\Software\Classes\.ext = its ProgID): only when you haven't chosen anything and no other app handles it
    /// at all (no class default, no other Open with entry). That's what Windows does by itself anyway; the class
    /// default just saves the "How do you want to open this?" question. Never for links.
    /// </summary>
    public static bool ShouldClaim(string key, AssociationProbe p, IReadOnlyList<DefaultAppType> all) =>
        key.StartsWith('.') && string.IsNullOrWhiteSpace(p.UserChoice)
        && string.IsNullOrWhiteSpace(p.UserClassDefault) && string.IsNullOrWhiteSpace(p.MachineClassDefault)
        && !Others(p, all).Any();

    /// <summary>
    /// Whether to give back a class default Arctolite set earlier, because another app has since appeared for the
    /// type (its own class default or Open with entry): then Windows asks, as it would have without Arctolite.
    /// </summary>
    public static bool ShouldRelease(string key, AssociationProbe p, IReadOnlyList<DefaultAppType> all) =>
        key.StartsWith('.') && IsOurProgId(p.UserClassDefault, all)
        && ((!string.IsNullOrWhiteSpace(p.MachineClassDefault) && !IsOurProgId(p.MachineClassDefault, all)) || Others(p, all).Any());

    /// <summary>The class defaults to set (claim) and the extensions whose class default to remove (release).</summary>
    public static (List<RegistryWrite> claim, List<string> release) ClassDefaults(IReadOnlyList<DefaultAppType> types, Func<string, AssociationProbe> probe)
    {
        var claim = new List<RegistryWrite>();
        var release = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in types)
            foreach (var ext in t.Extensions)
            {
                if (!seen.Add(ext)) continue; // an extension two types list is decided once (by the first)
                var p = probe(ext);
                if (ShouldClaim(ext, p, types)) claim.Add(new RegistryWrite(@"Software\Classes\" + ext, "", t.ProgId));
                else if (ShouldRelease(ext, p, types)) release.Add(ext);
            }
        return (claim, release);
    }

    /// <summary>Every extension and link of <paramref name="type"/> with what opens it.</summary>
    public static TypeStatus Of(DefaultAppType type, Func<string, AssociationProbe> probe, IReadOnlyList<DefaultAppType> all) =>
        new(type, KeysOf(type).Select(k => new KeyStatus(k, Classify(type, k, probe(k), all))).ToList());

    /// <summary>A short word for one extension's state.</summary>
    public static string Label(DefaultHandler h) => h switch
    {
        DefaultHandler.Arctolite => "Arctolite",
        DefaultHandler.ArctoliteAutomatic => "Arctolite (automatic)",
        DefaultHandler.OtherApp => "Another app",
        _ => "Windows asks",
    };

    /// <summary>A type's status line: "✓ Arctolite", "✓ Arctolite (automatic)", "Another app", "3 of 7 — still to set: .mkv .avi".</summary>
    public static string Describe(TypeStatus s, int listUpTo = 6)
    {
        if (s.Total == 0) return "";
        if (s.AllOurs)
            return s.Keys.All(k => k.Handler == DefaultHandler.ArctoliteAutomatic) ? "✓ " + Label(DefaultHandler.ArctoliteAutomatic) : "✓ Arctolite";
        if (s.Ours == 0)
        {
            var kinds = s.Keys.Select(k => k.Handler).Distinct().ToList();
            return kinds.Count == 1 ? Label(kinds[0]) : "Another app or Windows asks";
        }
        var rest = s.Remaining;
        var list = string.Join(" ", rest.Take(listUpTo).Select(k => k.Display)) + (rest.Count > listUpTo ? $" +{rest.Count - listUpTo}" : "");
        return $"{s.Ours} of {s.Total} — still to set: {list}";
    }

    /// <summary>An app's status line from its types' statuses: "✓ Default for everything" or "5 left to set".</summary>
    public static string DescribeApp(IReadOnlyList<TypeStatus> appTypes)
    {
        int total = appTypes.Sum(s => s.Total), ours = appTypes.Sum(s => s.Ours);
        if (total == 0) return "";
        if (ours == total) return "✓ Opens all of these";
        int left = total - ours;
        return left == 1 ? "1 type left to set" : $"{left} types left to set";
    }

    /// <summary>The overall line above the checklist.</summary>
    public static string Overall(IReadOnlyList<TypeStatus> all)
    {
        int total = all.Sum(s => s.Total), ours = all.Sum(s => s.Ours);
        if (total == 0) return "";
        if (ours == total) return "✓ Everything below opens in Arctolite.";
        return $"{ours} of {total} file types and links open in Arctolite. The ones still to set are highlighted.";
    }

    /// <summary>The apps with anything left to set (the guided "Set all defaults" checklist).</summary>
    public static IReadOnlyList<AppGroup> Remaining(IReadOnlyList<AppGroup> groups, IReadOnlyList<TypeStatus> statuses) =>
        groups.Where(g => g.Types.Any(t => statuses.FirstOrDefault(s => s.Type.ProgId == t.ProgId) is { AllOurs: false, Total: > 0 })).ToList();
}
