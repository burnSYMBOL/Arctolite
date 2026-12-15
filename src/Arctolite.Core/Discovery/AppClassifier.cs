using System.Text.RegularExpressions;

namespace Arctolite.Core.Discovery;

/// <summary>Decides which discovered items are real apps, and guesses categories.</summary>
public static partial class AppClassifier
{
    [GeneratedRegex(@"\b(uninstall|uninstaller|deinstall|remove)\b", RegexOptions.IgnoreCase)]
    private static partial Regex UninstallName();

    [GeneratedRegex(@"\b(readme|read me|release notes|documentation|user guide|manual|license|eula|help|website|web site|homepage|support|changelog|what's new|online)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DocName();

    [GeneratedRegex(@"^(unins\d*|uninstall.*|setup|install(er)?|update(r)?|.*crash.*|.*report(er)?|.*helper|vc_?redist.*|dxsetup|dotnet.*install.*|.*elevat.*|.*service|.*svc|.*daemon|.*agent|.*_x64_setup|squirrel|createdump|.*notifier)\.exe$", RegexOptions.IgnoreCase)]
    private static partial Regex HelperExe();

    static readonly HashSet<string> DocExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".txt", ".rtf", ".pdf", ".chm", ".hlp", ".htm", ".html", ".md", ".log", ".ini", ".xml", ".json", ".doc", ".docx", ".nfo" };

    /// <summary>True for uninstallers, readmes, help files, "visit website" links and similar Start-menu clutter.</summary>
    public static bool IsJunk(string name, string? target)
    {
        if (string.IsNullOrWhiteSpace(name)) return true;
        if (UninstallName().IsMatch(name)) return true;
        if (DocName().IsMatch(name)) return true;
        if (!string.IsNullOrEmpty(target))
        {
            var file = SafeFileName(target);
            if (file.Length > 0 && HelperExe().IsMatch(file)) return true;
            var ext = SafeExt(target);
            if (DocExtensions.Contains(ext)) return true;
            if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return true; // vendor web links in the Start menu
        }
        return false;
    }

    /// <summary>Executables inside portable-app folders that are clearly not the app itself.</summary>
    public static bool IsHelperExecutable(string path) => HelperExe().IsMatch(SafeFileName(path));

    static string SafeFileName(string p)
    {
        p = p.Trim().Trim('"');
        int i = p.LastIndexOfAny(new[] { '\\', '/' });
        return i >= 0 ? p[(i + 1)..] : p;
    }

    static string SafeExt(string p)
    {
        var f = SafeFileName(p);
        int i = f.LastIndexOf('.');
        return i >= 0 ? f[i..] : "";
    }

    static readonly (string Category, string[] Keywords)[] Rules =
    {
        ("Games", new[] { "steam", "epic games", "xbox", "game", "minecraft", "battle.net", "ubisoft", "ea app", "gog galaxy", "riot", "roblox", "solitaire", "playnite" }),
        ("Browsers", new[] { "edge", "chrome", "firefox", "opera", "brave", "vivaldi", "browser", "arc", "zen" }),
        ("Communication", new[] { "teams", "outlook", "mail", "skype", "discord", "slack", "zoom", "whatsapp", "telegram", "signal", "messenger", "thunderbird", "phone link" }),
        ("Office", new[] { "word", "excel", "powerpoint", "onenote", "office", "access", "publisher", "libreoffice", "acrobat", "pdf", "notion", "obsidian", "evernote", "calendar", "to do", "todo" }),
        ("Creative", new[] { "photoshop", "illustrator", "premiere", "after effects", "lightroom", "gimp", "inkscape", "blender", "krita", "paint", "davinci", "figma", "affinity", "clipchamp", "photos", "snipping", "obs studio", "audacity", "capcut" }),
        ("Development", new[] { "visual studio", "code", "terminal", "powershell", "git", "python", "node", "android studio", "unity", "unreal", "jetbrains", "rider", "intellij", "pycharm", "docker", "wsl", "ubuntu", "postman", "sql", "dev home", "command prompt" }),
        ("Media", new[] { "spotify", "music", "media player", "vlc", "netflix", "prime video", "disney", "movies", "tv", "itunes", "plex", "youtube", "podcast", "groove" }),
        ("System", new[] { "settings", "control panel", "task manager", "file explorer", "explorer", "registry", "device manager", "disk", "windows tools", "security", "defender", "backup", "recovery", "system", "remote desktop", "snipping tool", "calculator", "clock", "notepad", "character map", "magnifier", "narrator", "on-screen keyboard", "quick assist", "get help", "tips" }),
        ("Utilities", new[] { "7-zip", "winrar", "zip", "everything", "powertoys", "ccleaner", "rufus", "keepass", "bitwarden", "1password", "onedrive", "dropbox", "google drive", "teamviewer", "anydesk", "vpn" }),
    };

    /// <summary>Best-effort category from the app name, publisher and the Start-menu folder it lives in.</summary>
    public static string GuessCategory(string name, string? publisher, string? startMenuFolder, string? source)
    {
        if (source is "Steam" or "Epic") return "Games";
        var hay = $" {name} {publisher} {startMenuFolder} ".ToLowerInvariant();
        foreach (var (cat, keys) in Rules)
            foreach (var k in keys)
                if (hay.Contains(' ' + k + ' ') || hay.Contains(' ' + k) && k.Length >= 5)
                    return cat;
        if (!string.IsNullOrWhiteSpace(startMenuFolder) && !startMenuFolder.Equals("Programs", StringComparison.OrdinalIgnoreCase))
            return startMenuFolder.Trim();
        return "Other";
    }
}
