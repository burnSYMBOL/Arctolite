namespace Arctolite.Core.Notifications;

/// <summary>
/// How much a notification may interrupt. Saved in notifications.json: only append.
/// Passive: history only (no banner). Normal: banner. TimeSensitive: banner that stays longer (due reminders, event
/// alerts). Critical: alarms, timers and extreme weather — still shown during Do not disturb (if allowed in Settings).
/// </summary>
public enum NotificationPriority { Passive = 0, Normal = 1, TimeSensitive = 2, Critical = 3 }

/// <summary>Where a notification came from. Saved: only append.</summary>
public enum NotificationSource { Arctolite = 0, Windows = 1 }

/// <summary>
/// One notification in Arctolite's Notification Center (the hub's history, notifications.json). Built by an app
/// (directly, or parsed from the toast XML it hands to Windows) or mirrored from a Windows notification when the user
/// opted in. Property names are on users' disks: add, don't rename.
/// </summary>
public sealed class HubNotification
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>The Arctolite app key ("mail", "clock"…), or "win:&lt;AppUserModelID&gt;" for a mirrored Windows notification.</summary>
    public string App { get; set; } = "";
    /// <summary>The app's name as shown ("Arctolite Mail", "Phone Link").</summary>
    public string AppName { get; set; } = "";
    /// <summary>What kind of notification within the app ("message", "download", "alert"…), for future per-kind switches.</summary>
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    /// <summary>What tapping it opens: an Arctolite address ("arctolite-mail:…") handed to the app, or empty.</summary>
    public string Link { get; set; } = "";
    /// <summary>A newer notification with the same app and tag replaces this one (one per conversation, per download…).</summary>
    public string Tag { get; set; } = "";
    public DateTime TimeUtc { get; set; } = DateTime.UtcNow;
    public NotificationPriority Priority { get; set; } = NotificationPriority.Normal;
    public NotificationSource Source { get; set; } = NotificationSource.Arctolite;
    /// <summary>Private content: banners over other apps and the history show only the title ("New message").</summary>
    public bool Sensitive { get; set; }

    public HubNotification Clone() => (HubNotification)MemberwiseClone();
}

/// <summary>The saved history (notifications.json in the data folder), newest first.</summary>
public sealed class NotificationHistoryData
{
    public List<HubNotification> Items { get; set; } = new();
}
