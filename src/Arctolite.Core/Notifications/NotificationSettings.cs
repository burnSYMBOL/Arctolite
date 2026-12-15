namespace Arctolite.Core.Notifications;

/// <summary>Where banners appear. Saved: only append.</summary>
public enum BannerScope { InArctolite = 0, Everywhere = 1 }

/// <summary>When an Arctolite notification also goes to Windows (Action Center / a Windows toast). Saved: only append.</summary>
public enum WindowsToastMode
{
    /// <summary>Only when the user isn't in Arctolite (or banners are off): the banner is enough while they are.</summary>
    WhenAway = 0,
    Always = 1,
    /// <summary>Never, except alarms and timers (Critical), which Windows must ring even when Arctolite is closed.</summary>
    Never = 2,
}

/// <summary>Which side of Arctolite Center the notification column opens on. Saved: only append.</summary>
public enum ColumnSide { Left = 0, Right = 1, Off = 2 }

/// <summary>
/// Settings › Notifications (notification-settings.json in the data folder). Property names and enum numbers are on
/// users' disks: add, don't rename. <see cref="NotificationSettingsRules.Sanitize"/> runs after every load.
/// </summary>
public sealed class NotificationSettings
{
    /// <summary>In-app banners at the top of the screen.</summary>
    public bool Banners { get; set; } = true;
    public BannerScope BannerScope { get; set; } = BannerScope.InArctolite;
    public WindowsToastMode WindowsToasts { get; set; } = WindowsToastMode.WhenAway;
    /// <summary>How long a normal banner stays (seconds).</summary>
    public int BannerSeconds { get; set; } = 5;

    /// <summary>Arctolite's own Do not disturb: history only, no banners or toasts (except Critical, if allowed).</summary>
    public bool DoNotDisturb { get; set; }
    /// <summary>Do not disturb ends at this time (null: until switched off).</summary>
    public DateTime? DoNotDisturbUntilUtc { get; set; }
    /// <summary>Also stay quiet while Windows says so (presentation, full-screen game, quiet time, locked).</summary>
    public bool RespectWindowsQuiet { get; set; } = true;
    /// <summary>Alarms, timers and extreme alerts still show a banner during Do not disturb.</summary>
    public bool CriticalBreaksThrough { get; set; } = true;

    /// <summary>How many notifications the history keeps.</summary>
    public int HistoryMax { get; set; } = 200;
    /// <summary>The notification column beside Arctolite Center.</summary>
    public ColumnSide Column { get; set; } = ColumnSide.Left;

    /// <summary>Per-app switches (app key → on). Missing: the catalog default.</summary>
    public Dictionary<string, bool> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Arctolite Mail: show the sender and subject (off: "New message" only).</summary>
    public bool MailShowContent { get; set; } = true;
    /// <summary>Arctolite News: one digest notification per check instead of one per story.</summary>
    public bool NewsDigest { get; set; } = true;

    /// <summary>
    /// Opt-in: show other apps' Windows notifications (Phone Link, Teams…) in Arctolite. Needs package identity and
    /// Windows' own permission prompt; off by default and nothing is read until both are given.
    /// </summary>
    public bool MirrorWindows { get; set; }
    /// <summary>Windows apps (AppUserModelIDs) the user muted in the mirror.</summary>
    public List<string> MirrorMuted { get; set; } = new();

    /// <summary>Unused since 3.12 (the pill was removed: Live Activities show only in the notification column). Kept so saved files still load.</summary>
    public bool LivePill { get; set; } = true;
    /// <summary>Unused since 3.12 (Live Activities no longer show on Home). Kept so saved files still load.</summary>
    public bool LiveOnHome { get; set; } = true;
}

/// <summary>One app's notifications as offered in Settings › Notifications.</summary>
public sealed record NotificationAppInfo(string Key, string Label, string What, bool DefaultOn);

/// <summary>Every Arctolite app that notifies, what about, and whether it's on by default (the important ones are).</summary>
public static class NotificationCatalog
{
    public static readonly IReadOnlyList<NotificationAppInfo> Apps = new NotificationAppInfo[]
    {
        new("calendar", "Calendar", "Event alerts", true),
        new("reminders", "Reminders", "Reminders when they're due", true),
        new("clock", "Clock", "Alarms and timers", true),
        new("mail", "Mail", "New messages (sender and subject)", true),
        new("messages", "Messages", "New texts from your phone (Phone Link)", true),
        new("weather", "Weather", "Severe weather alerts", true),
        new("ai", "AI", "Answers ready, briefings, watched topics and model downloads", true),
        new("memos", "Voice Memos", "Transcriptions finished", true),
        new("translate", "Translate", "Language packs and voices downloaded", true),
        new("podcasts", "Podcasts", "New episodes and finished downloads", true),
        new("files", "Files", "Copies, moves and archive extraction finished", true),
        new("maps", "Maps", "Offline map areas downloaded", true),
        new("edges", "Edges", "Screen recordings saved", true),
        new("bible", "Bible", "Verse of the day and reading-plan reminders", true),
        new("news", "News", "New stories from the sites and topics you follow", false),
        new("player", "Player", "Casting ended and downloads finished", false),
        new("almanac", "Almanac", "Eclipses, meteor shower peaks and full and new moons", false),
    };

    public static NotificationAppInfo? Get(string key) => Apps.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>A Windows app mirrored into Arctolite ("win:&lt;AppUserModelID&gt;").</summary>
    public static bool IsWindowsApp(string key) => key.StartsWith("win:", StringComparison.OrdinalIgnoreCase);

    /// <summary>Is this app's notifications on? (Its switch, else the catalog default; mirrored apps: the mirror and its mute list.)</summary>
    public static bool Enabled(NotificationSettings s, string app)
    {
        if (IsWindowsApp(app))
            return s.MirrorWindows && !s.MirrorMuted.Any(m => string.Equals(m, app[4..], StringComparison.OrdinalIgnoreCase));
        if (s.Apps.TryGetValue(app, out var on)) return on;
        return Get(app)?.DefaultOn ?? true;
    }
}

/// <summary>Repairs a loaded <see cref="NotificationSettings"/> (hand-edited or from an older/newer version).</summary>
public static class NotificationSettingsRules
{
    public const int MinHistory = 20, MaxHistory = 1000;

    public static void Sanitize(NotificationSettings s)
    {
        if (!Enum.IsDefined(s.BannerScope)) s.BannerScope = BannerScope.InArctolite;
        if (!Enum.IsDefined(s.WindowsToasts)) s.WindowsToasts = WindowsToastMode.WhenAway;
        if (!Enum.IsDefined(s.Column)) s.Column = ColumnSide.Left;
        s.BannerSeconds = Math.Clamp(s.BannerSeconds, 2, 30);
        s.HistoryMax = Math.Clamp(s.HistoryMax, MinHistory, MaxHistory);
        // JSON gives a case-sensitive dictionary: make it case-insensitive again, dropping blanks.
        var apps = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in s.Apps ?? new()) if (!string.IsNullOrWhiteSpace(k)) apps[k.Trim()] = v;
        s.Apps = apps;
        s.MirrorMuted = (s.MirrorMuted ?? new()).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (s.DoNotDisturbUntilUtc is { } until && until.Kind != DateTimeKind.Utc) s.DoNotDisturbUntilUtc = DateTime.SpecifyKind(until, DateTimeKind.Utc);
    }
}
