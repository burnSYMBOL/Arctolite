using System.Globalization;

namespace Arctolite.Core.Search.Universal;

/// <summary>
/// The arguments search results hand to the apps' openers, so a result opens the app at that item. They use the
/// apps' notification address scheme ("arctolite-&lt;app&gt;:…"), which the openers already read.
/// </summary>
public static class AppLinks
{
    static string Esc(string s) => Uri.EscapeDataString(s ?? "");
    static string Scheme(string app) => "arctolite-" + app + ":";

    /// <summary>A cached mail message: "arctolite-mail:message/&lt;account&gt;/&lt;uid&gt;/&lt;folder&gt;".</summary>
    public static string Mail(string accountId, string folder, uint uid) =>
        Scheme("mail") + "message/" + Esc(accountId) + "/" + uid.ToString(CultureInfo.InvariantCulture) + "/" + Esc(folder);

    public static bool TryParseMail(string? arg, out string accountId, out string folder, out uint uid)
    {
        accountId = folder = ""; uid = 0;
        var prefix = Scheme("mail") + "message/";
        if (arg is null || !arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var parts = arg[prefix.Length..].Split('/', 3);
        if (parts.Length != 3 || !uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uid)) return false;
        accountId = Uri.UnescapeDataString(parts[0]);
        folder = Uri.UnescapeDataString(parts[2]);
        return accountId.Length > 0 && folder.Length > 0;
    }

    /// <summary>A Messages conversation (the format Messages' notifications already use).</summary>
    public static string MessagesThread(string deviceId, long threadId) =>
        Scheme("messages") + "thread/" + Esc(deviceId) + "/" + threadId.ToString(CultureInfo.InvariantCulture);

    /// <summary>A calendar event at one of its times (the format Calendar's alerts already use).</summary>
    public static string CalendarEvent(string uid, DateTime start) =>
        Scheme("calendar") + "event/" + Esc(uid) + "?t=" + start.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);

    /// <summary>A reminder, shown in its list.</summary>
    public static string Reminder(string id) => Scheme("reminders") + "show/" + Esc(id);

    /// <summary>A Bible passage ("read/John%203%3A16").</summary>
    public static string Bible(string reference) => "read/" + Esc(reference);

    /// <summary>An Arctolite AI conversation.</summary>
    public static string AIConversation(long id) => Scheme("ai") + "conversation/" + id.ToString(CultureInfo.InvariantCulture);

    public static bool TryParseAIConversation(string? arg, out long id)
    {
        id = 0;
        var prefix = Scheme("ai") + "conversation/";
        return arg is not null && arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && long.TryParse(arg[prefix.Length..].Trim('/'), NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }
}
