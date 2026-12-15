using System.Xml.Linq;

namespace Arctolite.Core.Notifications;

/// <summary>What the hub knows about the moment a notification arrives.</summary>
/// <param name="InArctolite">The window in front belongs to Arctolite (launcher, an app, Center).</param>
/// <param name="WindowsQuiet">Windows says not to disturb (presentation, full-screen game, quiet time, locked).</param>
public readonly record struct HubContext(bool InArctolite, bool WindowsQuiet, DateTime NowUtc);

/// <summary>What happens to one notification: kept in the history, shown as a banner, handed to Windows as a toast.</summary>
public readonly record struct HubDelivery(bool Record, bool Banner, bool WindowsToast)
{
    public static readonly HubDelivery Nothing = new(false, false, false);
}

/// <summary>
/// The hub's decisions (pure, unit-tested): per-app switches, Do not disturb (Arctolite's own and Windows'), banner
/// scope, and when Windows still gets the toast (alarms always; otherwise per <see cref="WindowsToastMode"/>).
/// </summary>
public static class NotificationPolicy
{
    /// <summary>Arctolite's Do not disturb is on now (switched on, and its end time — if any — not passed).</summary>
    public static bool DndActive(NotificationSettings s, DateTime nowUtc) =>
        s.DoNotDisturb && (s.DoNotDisturbUntilUtc is not { } until || until > nowUtc);

    /// <summary>Quiet now: Arctolite's Do not disturb, or Windows' quiet state when that's respected.</summary>
    public static bool Quiet(NotificationSettings s, HubContext c) => DndActive(s, c.NowUtc) || (s.RespectWindowsQuiet && c.WindowsQuiet);

    public static HubDelivery Decide(HubNotification n, NotificationSettings s, HubContext c)
    {
        bool critical = n.Priority == NotificationPriority.Critical;
        // An app switched off stays quiet — except alarms and timers (Critical), which must always ring.
        if (!critical && !NotificationCatalog.Enabled(s, n.App)) return HubDelivery.Nothing;
        bool quiet = Quiet(s, c);
        bool breaks = critical && s.CriticalBreaksThrough;

        bool banner = s.Banners && n.Priority != NotificationPriority.Passive
            && (c.InArctolite || s.BannerScope == BannerScope.Everywhere)
            && (!quiet || breaks);

        bool toast;
        if (n.Source == NotificationSource.Windows) toast = false; // Windows showed it already
        else if (critical) toast = true; // alarms and timers must ring even with Arctolite closed or in the background
        else if (DndActive(s, c.NowUtc)) toast = false; // Arctolite's DND covers its Windows toasts too
        else toast = s.WindowsToasts switch
        {
            WindowsToastMode.Always => true,
            WindowsToastMode.Never => false,
            _ => !banner || !c.InArctolite, // the banner is enough while the user is in Arctolite
        };
        // Windows' quiet state: Windows itself holds its toasts back (to Action Center), so nothing to do here.
        return new HubDelivery(true, banner, toast);
    }

    /// <summary>
    /// Windows' SHQueryUserNotificationState value → quiet? (1 not present/locked, 2 busy, 3 full-screen Direct3D,
    /// 4 presentation mode, 6 quiet time after setup are quiet; 5 accepts notifications, 7 a Store app full screen.)
    /// </summary>
    public static bool IsWindowsQuiet(int qunsState) => qunsState is 1 or 2 or 3 or 4 or 6;
}

/// <summary>Reads the title, body, address and urgency out of the toast XML Arctolite's apps already build.</summary>
public static class ToastText
{
    public sealed record Parsed(string Title, string Body, string Launch, NotificationPriority Priority);

    public static Parsed Parse(string xml)
    {
        try
        {
            var doc = XDocument.Parse(xml);
            var root = doc.Root!;
            var texts = root.Descendants("text").Where(t => t.Parent?.Name.LocalName == "binding").Select(t => t.Value.Trim()).Where(t => t.Length > 0).ToList();
            string title = texts.FirstOrDefault() ?? "";
            string body = string.Join("\n", texts.Skip(1));
            string launch = (string?)root.Attribute("launch") ?? "";
            var priority = ((string?)root.Attribute("scenario") ?? "").ToLowerInvariant() switch
            {
                "alarm" or "incomingcall" or "urgent" => NotificationPriority.Critical,
                "reminder" => NotificationPriority.TimeSensitive,
                _ => NotificationPriority.Normal,
            };
            return new Parsed(title, body, launch, priority);
        }
        catch { return new Parsed("", "", "", NotificationPriority.Normal); }
    }

    /// <summary>A simple toast (title, body, protocol address) for apps that didn't build their own XML.</summary>
    public static string Build(string title, string body, string link, bool silent = false)
    {
        static string X(string s) => System.Security.SecurityElement.Escape(s) ?? "";
        var launch = link.Length > 0 ? $" activationType=\"protocol\" launch=\"{X(link)}\"" : "";
        return $"<toast{launch}><visual><binding template=\"ToastGeneric\"><text>{X(title)}</text>"
            + (body.Length > 0 ? $"<text>{X(body)}</text>" : "") + "</binding></visual>"
            + (silent ? "<audio silent=\"true\"/>" : "") + "</toast>";
    }
}

/// <summary>Privacy wording for notifications that may show private content.</summary>
public static class NotificationPrivacy
{
    /// <summary>A mail notification: "Sender" / "Subject", or "Arctolite Mail" / "New message" when content is hidden.</summary>
    public static (string Title, string Body) Mail(string sender, string subject, int count, bool showContent)
    {
        if (!showContent) return ("Mail", count > 1 ? $"{count} new messages" : "New message");
        sender = string.IsNullOrWhiteSpace(sender) ? "New message" : sender.Trim();
        subject = string.IsNullOrWhiteSpace(subject) ? "(no subject)" : subject.Trim();
        if (subject.Length > 160) subject = subject[..160] + "…";
        return count > 1 ? (sender, $"{subject}  (+{count - 1} more)") : (sender, subject);
    }

    /// <summary>The text a banner or history row shows: the title only for sensitive content when asked to hide it.</summary>
    public static string VisibleBody(HubNotification n, bool hideSensitive) => n.Sensitive && hideSensitive ? "" : n.Body;
}

/// <summary>Several new things in one notification ("3 new stories" + the first headlines).</summary>
public static class NotificationDigest
{
    /// <summary>
    /// (title, body) for new items, each (source, headline): "The Verge" / "Headline" for one, else "5 new stories" /
    /// up to three "Source: headline" lines and "and 2 more".
    /// </summary>
    public static (string Title, string Body) Stories(IReadOnlyList<(string Source, string Headline)> items, string noun = "story", string plural = "stories")
    {
        if (items.Count == 0) return ("", "");
        if (items.Count == 1) return (items[0].Source, items[0].Headline);
        var lines = items.Take(3).Select(i => i.Source.Length > 0 ? $"{i.Source}: {i.Headline}" : i.Headline).ToList();
        if (items.Count > 3) lines.Add($"and {items.Count - 3} more");
        return ($"{items.Count} new {(items.Count == 1 ? noun : plural)}", string.Join("\n", lines));
    }
}
