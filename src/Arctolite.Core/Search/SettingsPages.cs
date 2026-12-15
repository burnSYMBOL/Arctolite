namespace Arctolite.Core.Search;

/// <summary>A Windows Settings page that search can open directly.</summary>
public sealed record SettingsPage(string Name, string Uri, string Group, string[] Keywords);

/// <summary>
/// The Windows 11 Settings pages (ms-settings: links) with friendly names and the words people use for them,
/// so "bluetooth", "wallpaper" or "dark mode" in search lead straight to the right page.
/// </summary>
public static class SettingsPages
{
    static SettingsPage P(string name, string uri, string group, params string[] keywords) => new(name, "ms-settings:" + uri, group, keywords);

    public static readonly IReadOnlyList<SettingsPage> All = new[]
    {
        P("Display", "display", "System", "screen", "resolution", "scale", "brightness", "monitor", "hdr", "night light", "orientation", "rotate"),
        P("Night light", "nightlight", "System", "blue light", "warm", "eye strain"),
        P("Sound", "sound", "System", "audio", "volume", "speakers", "microphone", "output", "input"),
        P("Volume mixer", "apps-volume", "System", "app volume", "sound mixer"),
        P("Notifications", "notifications", "System", "alerts", "focus", "do not disturb", "dnd"),
        P("Focus", "quiethours", "System", "focus assist", "do not disturb", "quiet hours"),
        P("Power & battery", "powersleep", "System", "battery", "sleep", "power mode", "energy saver", "screen timeout"),
        P("Battery saver", "batterysaver", "System", "energy saver", "battery"),
        P("Storage", "storagesense", "System", "disk", "space", "storage sense", "cleanup", "drive"),
        P("Nearby sharing", "crossdevice", "System", "share", "nearby"),
        P("Multitasking", "multitasking", "System", "snap", "windows", "virtual desktops", "alt tab"),
        P("Activation", "activation", "System", "product key", "license", "windows edition"),
        P("Troubleshoot", "troubleshoot", "System", "fix", "problems", "repair"),
        P("Recovery", "recovery", "System", "reset this pc", "restore", "advanced startup"),
        P("Projecting to this PC", "project", "System", "miracast", "wireless display"),
        P("Remote Desktop", "remotedesktop", "System", "rdp", "remote"),
        P("Clipboard", "clipboard", "System", "copy", "paste", "clipboard history"),
        P("About", "about", "System", "pc name", "rename pc", "specs", "system info", "device specifications", "version"),
        P("Bluetooth & devices", "bluetooth", "Bluetooth & devices", "bluetooth", "pair", "headphones", "devices", "airpods"),
        P("Printers & scanners", "printers", "Bluetooth & devices", "printer", "scanner", "print"),
        P("Mouse", "mousetouchpad", "Bluetooth & devices", "pointer", "scroll", "cursor speed"),
        P("Touchpad", "devices-touchpad", "Bluetooth & devices", "trackpad", "gestures", "precision touchpad"),
        P("Touch", "devices-touch", "Bluetooth & devices", "touch screen", "touch gestures"),
        P("Pen & Windows Ink", "pen", "Bluetooth & devices", "stylus", "ink"),
        P("AutoPlay", "autoplay", "Bluetooth & devices", "usb", "removable"),
        P("Cameras", "camera", "Bluetooth & devices", "webcam"),
        P("Wi-Fi", "network-wifi", "Network & internet", "wifi", "wireless", "wlan", "hotspot"),
        P("Network & internet", "network", "Network & internet", "internet", "network", "connection", "ip"),
        P("Ethernet", "network-ethernet", "Network & internet", "lan", "cable", "wired"),
        P("VPN", "network-vpn", "Network & internet", "vpn"),
        P("Mobile hotspot", "network-mobilehotspot", "Network & internet", "hotspot", "tethering", "share internet"),
        P("Airplane mode", "network-airplanemode", "Network & internet", "flight mode", "airplane"),
        P("Proxy", "network-proxy", "Network & internet", "proxy"),
        P("Data usage", "datausage", "Network & internet", "data", "metered"),
        P("Personalization", "personalization", "Personalization", "theme", "appearance"),
        P("Background", "personalization-background", "Personalization", "wallpaper", "desktop background", "picture", "slideshow"),
        P("Colors", "personalization-colors", "Personalization", "dark mode", "light mode", "accent color", "transparency", "theme color"),
        P("Themes", "themes", "Personalization", "theme", "cursor", "sounds"),
        P("Lock screen", "lockscreen", "Personalization", "lock screen", "spotlight"),
        P("Start", "personalization-start", "Personalization", "start menu", "recommended"),
        P("Taskbar", "taskbar", "Personalization", "taskbar", "system tray", "widgets button"),
        P("Fonts", "fonts", "Personalization", "font", "typeface"),
        P("Installed apps", "appsfeatures", "Apps", "uninstall", "programs", "apps", "remove app"),
        P("Default apps", "defaultapps", "Apps", "default browser", "open with", "file associations"),
        P("Startup apps", "startupapps", "Apps", "startup", "launch at login", "boot"),
        P("Optional features", "optionalfeatures", "Apps", "features", "add feature"),
        P("Offline maps", "maps", "Apps", "maps"),
        P("Video playback", "videoplayback", "Apps", "hdr video", "video"),
        P("Your info", "yourinfo", "Accounts", "account", "microsoft account", "profile picture"),
        P("Sign-in options", "signinoptions", "Accounts", "password", "pin", "windows hello", "face", "fingerprint", "login"),
        P("Email & accounts", "emailandaccounts", "Accounts", "email", "accounts"),
        P("Family & other users", "otherusers", "Accounts", "users", "family", "add user"),
        P("Windows backup", "backup", "Accounts", "backup", "onedrive"),
        P("Date & time", "dateandtime", "Time & language", "clock", "time zone", "date", "time"),
        P("Language & region", "regionlanguage", "Time & language", "language", "region", "keyboard layout", "locale"),
        P("Typing", "typing", "Time & language", "autocorrect", "spell", "touch keyboard", "text suggestions"),
        P("Speech", "speech", "Time & language", "voice", "speech recognition"),
        P("Gaming", "gaming", "Gaming", "game mode", "xbox game bar", "captures"),
        P("Game Mode", "gaming-gamemode", "Gaming", "game mode", "performance"),
        P("Game Bar", "gaming-gamebar", "Gaming", "xbox", "game bar", "win g"),
        P("Captures", "gaming-gamedvr", "Gaming", "recording", "screenshots", "clips"),
        P("Accessibility", "easeofaccess", "Accessibility", "ease of access", "a11y"),
        P("Text size", "easeofaccess-display", "Accessibility", "bigger text", "font size", "zoom"),
        P("Magnifier", "easeofaccess-magnifier", "Accessibility", "zoom", "magnify"),
        P("Narrator", "easeofaccess-narrator", "Accessibility", "screen reader", "voice"),
        P("Contrast themes", "easeofaccess-highcontrast", "Accessibility", "high contrast"),
        P("Color filters", "easeofaccess-colorfilter", "Accessibility", "color blind", "grayscale"),
        P("Mouse pointer and touch", "easeofaccess-mousepointer", "Accessibility", "cursor size", "pointer size"),
        P("Keyboard (accessibility)", "easeofaccess-keyboard", "Accessibility", "sticky keys", "on-screen keyboard", "filter keys"),
        P("Captions", "easeofaccess-closedcaptioning", "Accessibility", "subtitles", "live captions"),
        P("Privacy & security", "privacy", "Privacy & security", "privacy", "permissions"),
        P("Windows Security", "windowsdefender", "Privacy & security", "defender", "antivirus", "virus", "firewall"),
        P("Find my device", "findmydevice", "Privacy & security", "lost", "locate"),
        P("Location", "privacy-location", "Privacy & security", "gps", "location services"),
        P("Camera permissions", "privacy-webcam", "Privacy & security", "webcam access", "camera access"),
        P("Microphone permissions", "privacy-microphone", "Privacy & security", "mic access", "microphone access"),
        P("For developers", "developers", "Privacy & security", "developer mode", "sudo", "dev drive"),
        P("Windows Update", "windowsupdate", "Windows Update", "update", "updates", "patch", "upgrade", "check for updates"),
        P("Update history", "windowsupdate-history", "Windows Update", "installed updates"),
        P("Advanced update options", "windowsupdate-options", "Windows Update", "active hours", "optional updates"),
        P("Delivery Optimization", "delivery-optimization", "Windows Update", "bandwidth", "download limit"),
    };

    /// <summary>The best matching pages for a query (names first, then keywords), up to <paramref name="max"/>.</summary>
    public static IReadOnlyList<SettingsPage> Find(string query, int max = 4)
    {
        var q = SearchIndex.Normalize(query);
        if (q.Length < 2) return Array.Empty<SettingsPage>();
        var scored = new List<(SettingsPage page, int score)>();
        foreach (var p in All)
        {
            var name = SearchIndex.Normalize(p.Name);
            int s = 0;
            if (name == q) s = 100;
            else if (name.StartsWith(q, StringComparison.Ordinal)) s = 90;
            else if (name.Split(' ').Any(w => w.StartsWith(q, StringComparison.Ordinal))) s = 80;
            foreach (var k in p.Keywords)
            {
                var kn = SearchIndex.Normalize(k);
                if (kn == q) s = Math.Max(s, 85);
                else if (q.Length >= 3 && kn.StartsWith(q, StringComparison.Ordinal)) s = Math.Max(s, 70);
                else if (q.Length >= 4 && kn.Contains(q, StringComparison.Ordinal)) s = Math.Max(s, 55);
                else if (q.Length >= 4 && q.Contains(kn, StringComparison.Ordinal) && kn.Length >= 4) s = Math.Max(s, 50); // "change wallpaper"
            }
            if (s > 0) scored.Add((p, s));
        }
        return scored.OrderByDescending(x => x.score).ThenBy(x => x.page.Name.Length).Take(max).Select(x => x.page).ToList();
    }
}
