namespace Arctolite.Core.Discovery;

/// <summary>
/// The App Library's smart folders (3.9): every app lands in one of eleven categories, from a category you set, the
/// words in its name (known apps), its exe's description, the category discovery gave it or its Start menu folder
/// ("Windows Accessories", "Microsoft Office Tools"…), then its publisher and install folder.
/// </summary>
public static class LibraryCategories
{
    public const string Productivity = "Productivity", Internet = "Internet", Media = "Media", Games = "Games", Creativity = "Creativity",
        Development = "Development", Utilities = "Utilities", System = "System", Communication = "Communication", Education = "Education",
        Other = "Other";

    /// <summary>The order the folders appear in.</summary>
    public static readonly string[] Order = { Productivity, Internet, Communication, Media, Games, Creativity, Development, Education, Utilities, System, Other };

    // Category names from elsewhere (AppClassifier, Arctolite apps, Store genres, Start menu folders, 3.8's folder
    // names a user may have picked: Social, Entertainment, Developer Tools) mapped onto the folders.
    static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Games"] = Games, ["Game"] = Games, ["Gaming"] = Games,
        ["Browsers"] = Internet, ["Internet"] = Internet, ["Web"] = Internet, ["Network"] = Internet, ["Networking"] = Internet,
        ["Communication"] = Communication, ["Communications"] = Communication, ["Social"] = Communication, ["Social networking"] = Communication,
        ["Chat"] = Communication, ["Mail"] = Communication, ["Email"] = Communication,
        ["Office"] = Productivity, ["Productivity"] = Productivity, ["Business"] = Productivity, ["Microsoft Office"] = Productivity,
        ["Microsoft Office Tools"] = Productivity, ["Personal finance"] = Productivity, ["Finance"] = Productivity,
        ["Education"] = Education, ["Books & Reference"] = Education, ["Reference"] = Education, ["Kids & family"] = Education, ["Learning"] = Education,
        ["Creative"] = Creativity, ["Creativity"] = Creativity, ["Photo & Video"] = Creativity, ["Graphics"] = Creativity, ["Design"] = Creativity, ["Photo"] = Creativity,
        ["Development"] = Development, ["Developer tools"] = Development, ["Programming"] = Development,
        ["Windows PowerShell"] = Development, ["Visual Studio"] = Development,
        ["Media"] = Media, ["Entertainment"] = Media, ["Music"] = Media, ["News"] = Media, ["News & weather"] = Media, ["Video"] = Media, ["Multimedia"] = Media,
        ["System"] = System, ["Windows Tools"] = System, ["Administrative Tools"] = System, ["Windows Administrative Tools"] = System,
        ["Accessibility"] = System, ["Windows Ease of Access"] = System, ["System Tools"] = System, ["Windows System"] = System, ["Maintenance"] = System,
        ["Utilities"] = Utilities, ["Utilities & tools"] = Utilities, ["Tools"] = Utilities, ["Weather"] = Utilities, ["Security"] = Utilities,
        ["Accessories"] = Utilities, ["Windows Accessories"] = Utilities,
    };

    // Known apps and telling words, checked in this order (whole words in the name first).
    static readonly (string Category, string[] Words)[] Rules =
    {
        (Games, new[] { "steam", "epic games", "xbox", "game", "games", "minecraft", "battle.net", "ubisoft", "ubisoft connect", "ea app", "gog", "gog galaxy", "riot", "roblox", "solitaire", "playnite", "emulator", "retroarch", "dolphin", "nintendo", "playstation", "itch", "heroic", "lutris", "pcsx2", "rpcs3", "ryujinx", "mahjong", "chess", "minesweeper" }),
        (Development, new[] { "visual studio", "code", "vs code", "vscode", "terminal", "powershell", "git", "github", "gitkraken", "python", "node", "node.js", "android studio", "unity", "unity hub", "unreal", "jetbrains", "rider", "intellij", "pycharm", "webstorm", "clion", "goland", "datagrip", "docker", "wsl", "ubuntu", "debian", "postman", "insomnia", "sql", "dev home", "command prompt", "cmd", "notepad++", "sublime", "sublime text", "cursor", "windsurf", "putty", "winscp", "wireshark", "matlab", "rstudio", "anaconda", "jupyter", "eclipse", "netbeans", "xampp", "arduino", "godot", "developer" }),
        (Internet, new[] { "edge", "chrome", "chromium", "firefox", "opera", "opera gx", "brave", "vivaldi", "browser", "tor", "waterfox", "librewolf", "floorp", "filezilla", "qbittorrent", "utorrent", "bittorrent", "transmission", "download manager", "ftp", "internet" }),
        (Communication, new[] { "teams", "outlook", "mail", "email", "skype", "discord", "slack", "zoom", "whatsapp", "telegram", "signal", "messenger", "messages", "thunderbird", "phone link", "facebook", "instagram", "twitter", "reddit", "mastodon", "webex", "viber", "wechat", "mailbird", "em client", "people", "chat" }),
        (Productivity, new[] { "word", "excel", "powerpoint", "onenote", "office", "access", "publisher", "visio", "libreoffice", "openoffice", "writer", "calc", "impress", "acrobat", "pdf", "notion", "obsidian", "evernote", "calendar", "to do", "todo", "notes", "sticky notes", "reader", "kindle", "onedrive", "dropbox", "google drive", "trello", "todoist", "reminders", "ai", "copilot", "chatgpt", "claude", "wps", "foxit", "sumatra", "joplin", "logseq", "quicken" }),
        (Creativity, new[] { "photoshop", "illustrator", "premiere", "after effects", "lightroom", "indesign", "gimp", "inkscape", "blender", "krita", "paint", "paint.net", "davinci", "resolve", "figma", "affinity", "clipchamp", "photos", "camera", "obs", "obs studio", "audacity", "capcut", "canva", "fl studio", "ableton", "reaper", "cubase", "whiteboard", "sketch", "3d", "handbrake", "shotcut", "kdenlive", "darktable", "rawtherapee", "snipping tool" }),
        (Media, new[] { "spotify", "music", "media player", "player", "vlc", "mpc-hc", "mpv", "potplayer", "netflix", "prime video", "disney", "movies", "tv", "itunes", "plex", "youtube", "podcast", "podcasts", "groove", "twitch", "kodi", "jellyfin", "emby", "hulu", "crunchyroll", "news", "audible", "foobar2000", "musicbee", "aimp", "winamp", "tidal", "deezer", "apple music", "apple tv", "radio" }),
        (Education, new[] { "duolingo", "anki", "khan", "geogebra", "scratch", "mathematica", "wolfram", "encyclopedia", "dictionary", "thesaurus", "bible", "almanac", "translate", "learn", "learning", "education", "school", "classroom", "typing", "tutor", "language", "stellarium", "celestia", "google earth", "moodle", "quizlet", "rosetta" }),
        (System, new[] { "settings", "control panel", "task manager", "file explorer", "explorer", "registry", "registry editor", "device manager", "disk", "windows tools", "defender", "windows security", "backup", "recovery", "system", "remote desktop", "event viewer", "services", "magnifier", "narrator", "on-screen keyboard", "quick assist", "get help", "tips", "driver", "nvidia", "geforce", "amd software", "radeon", "intel", "realtek", "bios", "resource monitor", "performance monitor", "computer management", "disk cleanup", "defragment", "odbc", "msconfig", "microsoft store", "windows", "center", "edges" }),
        (Utilities, new[] { "7-zip", "winrar", "zip", "everything", "powertoys", "ccleaner", "rufus", "keepass", "keepassxc", "bitwarden", "1password", "lastpass", "teamviewer", "anydesk", "vpn", "calculator", "clock", "alarms", "notepad", "snipping", "sharex", "greenshot", "files", "file manager", "weather", "translator", "maps", "voice recorder", "voice memos", "sound recorder", "cpu-z", "gpu-z", "hwinfo", "hwmonitor", "afterburner", "crystaldiskinfo", "crystaldiskmark", "malwarebytes", "antivirus", "norton", "mcafee", "avast", "kaspersky", "bleachbit", "revo", "treesize", "windirstat", "autohotkey", "rainmeter", "f.lux", "logitech", "corsair", "razer", "steelseries", "character map", "scanner", "utility", "utilities" }),
    };

    /// <summary>The library folder for an app.</summary>
    /// <param name="category">The category discovery gave it (may be a Start menu folder name).</param>
    /// <param name="userCategory">A category the user set (always wins when it's one of ours or a known name).</param>
    /// <param name="description">The exe's file description (version info), e.g. "Firefox" or "Paint.NET".</param>
    /// <param name="startMenuFolder">The Start menu folder its shortcut lives in, if any.</param>
    public static string Of(string name, string? category, string? publisher, string? path, string? userCategory = null, string? source = null,
        string? description = null, string? startMenuFolder = null)
    {
        if (!string.IsNullOrWhiteSpace(userCategory))
        {
            if (Order.Contains(userCategory, StringComparer.OrdinalIgnoreCase)) return Order.First(o => o.Equals(userCategory, StringComparison.OrdinalIgnoreCase));
            if (Known.TryGetValue(userCategory.Trim(), out var u)) return u;
            if (userCategory.Trim().Equals("Developer Tools", StringComparison.OrdinalIgnoreCase)) return Development;
        }
        if (source is "Steam" or "Epic") return Games;
        // Words in the name decide first ("Visual Studio Code" is a developer tool even if Windows calls it Other),
        // then the exe's own description ("Mozilla Firefox" for firefox.exe).
        var hay = " " + Normalize(name) + " ";
        if (Whole(hay) is { } byName) return byName;
        if (!string.IsNullOrWhiteSpace(description) && Whole(" " + Normalize(description) + " ") is { } byDesc) return byDesc;
        foreach (var known in new[] { category, startMenuFolder })
        {
            if (string.IsNullOrWhiteSpace(known)) continue;
            if (Known.TryGetValue(known.Trim(), out var k)) return k;
            if (known.Trim().Equals("Developer Tools", StringComparison.OrdinalIgnoreCase)) return Development;
        }
        // Then publisher, the folders it's installed in and the Start menu folder (partial words allowed for longer
        // keywords). Generic folders ("Program Files", "AppData") are left out: they say nothing about the app.
        var more = " " + Normalize(publisher ?? "") + " " + Normalize(PathWords(path)) + " " + Normalize(startMenuFolder ?? "") + " ";
        foreach (var (cat, words) in Rules)
            foreach (var w in words)
                if (more.Contains(" " + w + " ", StringComparison.Ordinal) || w.Length >= 6 && more.Contains(w, StringComparison.Ordinal)) return cat;
        foreach (var (cat, words) in Rules)
            foreach (var w in words)
                if (w.Length >= 5 && hay.Contains(w, StringComparison.Ordinal)) return cat;
        // A category we don't know by name: its words may still tell ("Adobe Creative Cloud" … "Creative").
        if (!string.IsNullOrWhiteSpace(category) && Whole(" " + Normalize(category) + " ") is { } byCat) return byCat;
        return Other;
    }

    static readonly HashSet<string> GenericFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "program files", "program files (x86)", "programdata", "users", "appdata", "local", "roaming", "programs", "windowsapps",
        "bin", "app", "apps", "current", "common files", "shell:appsfolder", "x64", "x86", "launcher",
    };

    /// <summary>The telling folder names in a path (not the drive, user name, generic folders or the file's extension).</summary>
    internal static string PathWords(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        var parts = path.Trim().Trim('"').Split('\\', '/', StringSplitOptions.RemoveEmptyEntries).ToList();
        var keep = new List<string>();
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (i == 0 && p.EndsWith(':')) continue;
            if (GenericFolders.Contains(p)) { if (p.Equals("users", StringComparison.OrdinalIgnoreCase)) i++; continue; }
            if (i == parts.Count - 1) p = Path.GetFileNameWithoutExtension(p);
            keep.Add(p);
        }
        return string.Join(' ', keep);
    }

    static string? Whole(string hay)
    {
        foreach (var (cat, words) in Rules)
            foreach (var w in words)
                if (hay.Contains(" " + w + " ", StringComparison.Ordinal)) return cat;
        return null;
    }

    static string Normalize(string s)
    {
        var chars = s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c is '+' or '-' or '.' ? c : ' ').ToArray();
        return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
