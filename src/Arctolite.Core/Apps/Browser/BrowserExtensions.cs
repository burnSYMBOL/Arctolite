using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Browser;

/// <summary>
/// One extension Arctolite Browser installed: the engine's id, the unpacked folder it runs from, where it came from, and
/// two flags of ours. Saved in extensions.json (property names are on users' disks: add, don't rename).
/// </summary>
public sealed class ExtensionIndexEntry
{
    public string Id { get; set; } = "";
    public string Folder { get; set; } = "";
    public string? StoreId { get; set; }
    public bool Edge { get; set; }
    /// <summary>Also runs in private tabs (their throwaway profile gets it too). On by default, as the user asked.</summary>
    public bool AllowPrivate { get; set; } = true;
    /// <summary>
    /// Last known on/off state in the normal profile (the engine keeps the real one). Mirrored here so a private
    /// session opened before any normal tab knows which extensions to load.
    /// </summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// The extension index and the decisions around it: which extensions a private session loads, and whether it needs the
/// throwaway profile at all. (No WPF or WebView2 here: unit-tested.)
/// </summary>
public static class ExtensionIndex
{
    public static List<ExtensionIndexEntry> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var list = JsonSerializer.Deserialize<List<ExtensionIndexEntry>>(json) ?? new();
            list.RemoveAll(e => e is null || string.IsNullOrEmpty(e.Id));
            return list;
        }
        catch (JsonException) { return new(); }
    }

    public static string Serialize(IEnumerable<ExtensionIndexEntry> list) => JsonSerializer.Serialize(list);

    /// <summary>
    /// The folders a private session loads: extensions that are on and allowed in private tabs, with a folder of ours
    /// (an extension added another way has none to load from). Each folder once.
    /// </summary>
    public static IReadOnlyList<string> PrivateFolders(IEnumerable<ExtensionIndexEntry> list, Func<string, bool>? folderExists = null) =>
        list.Where(e => e.Enabled && e.AllowPrivate && !string.IsNullOrWhiteSpace(e.Folder) && (folderExists?.Invoke(e.Folder) ?? true))
            .Select(e => e.Folder)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// A private session uses a throwaway (deleted afterwards) profile only when it has extensions to run; otherwise it
    /// stays a true InPrivate session, which never writes anything to disk.
    /// </summary>
    public static bool UseThrowawayProfile(IEnumerable<ExtensionIndexEntry> list, Func<string, bool>? folderExists = null) =>
        PrivateFolders(list, folderExists).Count > 0;

    /// <summary>Whether an extension (by engine id) may run in private tabs (unknown ones: no, there's nothing of ours to load).</summary>
    public static bool AllowsPrivate(IEnumerable<ExtensionIndexEntry> list, string id) =>
        list.FirstOrDefault(e => e.Id == id) is { } e && e.AllowPrivate && !string.IsNullOrWhiteSpace(e.Folder);

    /// <summary>Sets a flag on the entry with that id; false when there's no such entry.</summary>
    public static bool Set(List<ExtensionIndexEntry> list, string id, bool? allowPrivate = null, bool? enabled = null)
    {
        var e = list.FirstOrDefault(x => x.Id == id);
        if (e is null) return false;
        if (allowPrivate is { } a) e.AllowPrivate = a;
        if (enabled is { } en) e.Enabled = en;
        return true;
    }
}

/// <summary>Chrome Web Store / Edge Add-ons links.</summary>
public static class StoreLinks
{
    /// <summary>A Chrome Web Store or Edge Add-ons link (or a bare 32-letter id): which store, and the id.</summary>
    public static (string id, bool edge)? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        var m = Regex.Match(text, @"(?<![a-p])([a-p]{32})(?![a-p])");
        if (!m.Success) return null;
        bool edge = text.Contains("microsoftedge.microsoft.com", StringComparison.OrdinalIgnoreCase);
        return (m.Groups[1].Value, edge);
    }
}

/// <summary>Names of the throwaway profiles private sessions with extensions use.</summary>
public static class PrivateProfiles
{
    public const string Prefix = "ArctolitePrivate-";

    /// <summary>A fresh name per session (a deleted profile's name can't be reused until the engine has removed it).</summary>
    public static string NewName(Guid id) => Prefix + id.ToString("N")[..12];

    /// <summary>One of ours (a leftover from a session that ended abruptly is deleted at the next start).</summary>
    public static bool IsOurs(string? folderOrProfileName) =>
        folderOrProfileName is { } n && n.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && n.Length > Prefix.Length
        && n[Prefix.Length..].All(char.IsAsciiHexDigit);
}

/// <summary>Password managers Arctolite knows how to help.</summary>
public enum PasswordManagerKind { None, Bitwarden, ICloudPasswords }

/// <summary>The extensions offered with one tap, and the ones that get extra help.</summary>
public static class KnownExtensions
{
    public const string BitwardenId = "nngceckbapebfimnlniiiahkandclblb";
    public const string ICloudPasswordsId = "pejdijmoenmkgeppbflobdenhhabjlaj";
    /// <summary>The iCloud Passwords extension's native messaging host (installed by iCloud for Windows).</summary>
    public const string ICloudHost = "com.apple.passwordmanager";
    /// <summary>iCloud for Windows in the Microsoft Store.</summary>
    public const string ICloudStoreUrl = "ms-windows-store://pdp/?ProductId=9PKTQ5699M62";

    public sealed record Suggestion(string Name, string Id, string What);

    /// <summary>Chrome Web Store ids (verified against the store).</summary>
    public static readonly IReadOnlyList<Suggestion> Suggested = new Suggestion[]
    {
        new("AdGuard AdBlocker", "bgnkhhnnamicmpeenaelnjfhikgbkllg", "Blocks ads and trackers"),
        new("Bitwarden", BitwardenId, "Password manager: sign in with your Bitwarden account"),
        new("Dark Reader", "eimadpbcbfnmbkopoojfekhnkhdbieeh", "Dark mode for every website"),
        new("Enhancer for YouTube", "ponfpcnoihfmfllpaingbgckeeldkhle", "More controls and options for YouTube"),
        new("iCloud Passwords", ICloudPasswordsId, "Your iCloud Keychain passwords (needs iCloud for Windows)"),
        new("Tampermonkey", "dhdgffkkebhmkfjojejmpbldmpobfkfo", "User scripts manager"),
        new("uBlock Origin Lite", "ddkjiahejlhfcafbddmgiahcphecmpfh", "Light, efficient content blocker"),
    };

    /// <summary>Which password manager an installed extension is: by store id, engine id (the same with the store key) or name.</summary>
    public static PasswordManagerKind PasswordManager(string? id, string? name, string? storeId)
    {
        bool Is(string known) => string.Equals(storeId, known, StringComparison.OrdinalIgnoreCase) || string.Equals(id, known, StringComparison.OrdinalIgnoreCase);
        if (Is(BitwardenId)) return PasswordManagerKind.Bitwarden;
        if (Is(ICloudPasswordsId)) return PasswordManagerKind.ICloudPasswords;
        var n = new string((name ?? "").Where(char.IsLetter).ToArray()).ToLowerInvariant();
        if (n.StartsWith("bitwarden")) return PasswordManagerKind.Bitwarden;
        if (n == "icloudpasswords") return PasswordManagerKind.ICloudPasswords;
        return PasswordManagerKind.None;
    }
}

/// <summary>A keyboard shortcut from an extension's manifest ("Ctrl+Shift+L").</summary>
public sealed record ExtensionShortcut(string Command, bool Ctrl, bool Shift, bool Alt, string Key);

/// <summary>Things read from an extension's manifest.json.</summary>
public static class ExtensionManifest
{
    /// <summary>The extension asks for native messaging (talking to a Windows app), as a required permission.</summary>
    public static bool DeclaresNativeMessaging(string manifestJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(manifestJson);
            return doc.RootElement.TryGetProperty("permissions", out var p) && p.ValueKind == JsonValueKind.Array
                && p.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && x.GetString() == "nativeMessaging");
        }
        catch (JsonException) { return false; }
    }

    /// <summary>
    /// The keyboard shortcuts its commands suggest, for Windows ("windows", else "default"). Commands without a key are
    /// left out. WebView2 has no browser UI to run them, so Arctolite maps the useful ones itself.
    /// </summary>
    public static IReadOnlyList<ExtensionShortcut> Shortcuts(string manifestJson)
    {
        var list = new List<ExtensionShortcut>();
        try
        {
            using var doc = JsonDocument.Parse(manifestJson);
            if (!doc.RootElement.TryGetProperty("commands", out var cmds) || cmds.ValueKind != JsonValueKind.Object) return list;
            foreach (var c in cmds.EnumerateObject())
            {
                if (c.Value.ValueKind != JsonValueKind.Object || !c.Value.TryGetProperty("suggested_key", out var sk)) continue;
                string? key = null;
                if (sk.ValueKind == JsonValueKind.String) key = sk.GetString();
                else if (sk.ValueKind == JsonValueKind.Object)
                {
                    if (sk.TryGetProperty("windows", out var w) && w.ValueKind == JsonValueKind.String) key = w.GetString();
                    else if (sk.TryGetProperty("default", out var d) && d.ValueKind == JsonValueKind.String) key = d.GetString();
                }
                if (ParseShortcut(c.Name, key) is { } s) list.Add(s);
            }
        }
        catch (JsonException) { }
        return list;
    }

    /// <summary>"Ctrl+Shift+L" → the parts; null for anything Chrome wouldn't accept (needs Ctrl or Alt, one key).</summary>
    public static ExtensionShortcut? ParseShortcut(string command, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        bool ctrl = false, shift = false, alt = false;
        string? key = null;
        foreach (var raw in text.Split('+'))
        {
            var part = raw.Trim();
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "command" or "macctrl": ctrl = true; break;
                case "shift": shift = true; break;
                case "alt": alt = true; break;
                default:
                    if (key is not null || part.Length == 0) return null;
                    key = part.Length == 1 ? part.ToUpperInvariant() : part;
                    break;
            }
        }
        if (key is null || !(ctrl || alt)) return null;
        return new ExtensionShortcut(command, ctrl, shift, alt, key);
    }

    /// <summary>
    /// What a shortcut does in Arctolite: commands that open the extension's panel (its own "_execute_action", and
    /// Bitwarden's "autofill_login", whose panel lists this site's logins with Fill buttons). Null: not handled.
    /// </summary>
    public static bool OpensPanel(string command, PasswordManagerKind kind) =>
        command is "_execute_action" or "_execute_browser_action" or "_execute_page_action"
        || (kind == PasswordManagerKind.Bitwarden && command == "autofill_login");
}

/// <summary>Sizes for an extension's toolbar panel, like Chrome's (it sizes the popup to its page, within limits).</summary>
public static class PopupSizing
{
    public const double MinWidth = 200, MaxWidth = 800, MinHeight = 120, MaxHeight = 600;

    public static (double w, double h) Fit(double contentWidth, double contentHeight, double screenWidth, double screenHeight)
    {
        double w = double.IsFinite(contentWidth) ? contentWidth : MinWidth;
        double h = double.IsFinite(contentHeight) ? contentHeight : MinHeight;
        w = Math.Clamp(w, MinWidth, Math.Max(MinWidth, Math.Min(MaxWidth, screenWidth - 16)));
        h = Math.Clamp(h, MinHeight, Math.Max(MinHeight, Math.Min(MaxHeight, screenHeight - 16)));
        return (Math.Ceiling(w), Math.Ceiling(h));
    }
}
