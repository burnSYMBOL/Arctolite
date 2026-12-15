namespace Arctolite.Core.Apps.Messages;

/// <summary>
/// The app's own marks on conversations. Phone Link's store is never written to, so pinning, read marks and hiding
/// live in the app's settings, keyed by <see cref="ConversationLogic.Key"/>.
/// </summary>
public interface IConversationMarks
{
    /// <summary>Pinned conversations, in the order they were pinned.</summary>
    List<string> Pinned { get; }
    /// <summary>Hidden conversations: the time (UTC ticks) of their last message when hidden. A newer message brings one back.</summary>
    Dictionary<string, long> Hidden { get; }
    /// <summary>Read up to (UTC ticks): received messages up to this time count as read here even if the phone hasn't read them.</summary>
    Dictionary<string, long> ReadUpTo { get; }
    /// <summary>Marked unread by hand (until opened).</summary>
    HashSet<string> MarkedUnread { get; }
}

/// <summary>The conversation list's rules: order, pins, hiding, unread counts and search.</summary>
public static class ConversationLogic
{
    /// <summary>"deviceId/threadId": the same thread id means different things on different phones.</summary>
    public static string Key(string deviceId, long threadId) => deviceId + "/" + threadId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static bool IsHidden(IConversationMarks marks, string key, DateTime lastTimeUtc) =>
        marks.Hidden.TryGetValue(key, out var at) && lastTimeUtc.Ticks <= at;

    /// <summary>Unread here: received, not read on the phone, newer than the app's read mark; or marked unread by hand.</summary>
    public static int Unread(IConversationMarks marks, string key, IEnumerable<PhoneMessage> messages)
    {
        long mark = marks.ReadUpTo.TryGetValue(key, out var r) ? r : long.MinValue;
        int n = messages.Count(m => m.Direction == MessageDirection.Received && !m.Read && m.Time.Ticks > mark);
        return n == 0 && marks.MarkedUnread.Contains(key) ? 1 : n;
    }

    /// <summary>Opening a conversation reads it: everything up to its newest message.</summary>
    public static void MarkRead(IConversationMarks marks, string key, DateTime lastTimeUtc)
    {
        marks.MarkedUnread.Remove(key);
        if (!marks.ReadUpTo.TryGetValue(key, out var r) || r < lastTimeUtc.Ticks) marks.ReadUpTo[key] = lastTimeUtc.Ticks;
    }

    public static void MarkUnread(IConversationMarks marks, string key) => marks.MarkedUnread.Add(key);

    public static void Hide(IConversationMarks marks, string key, DateTime lastTimeUtc)
    {
        marks.Hidden[key] = lastTimeUtc.Ticks;
        marks.Pinned.Remove(key);
    }

    public static void TogglePin(IConversationMarks marks, string key)
    {
        if (!marks.Pinned.Remove(key)) marks.Pinned.Add(key);
    }

    /// <summary>Pinned ones (in pin order) and the rest (newest first), without hidden ones (unless asked) and filtered by a search.</summary>
    public static (List<PhoneConversation> Pinned, List<PhoneConversation> Others) Arrange(
        IReadOnlyList<PhoneConversation> all, string deviceId, IConversationMarks marks, string? query, bool showHidden = false)
    {
        var visible = all.Where(c => showHidden || !IsHidden(marks, Key(deviceId, c.ThreadId), c.LastTime)).Where(c => Matches(c, query)).ToList();
        var pinned = marks.Pinned
            .Select(k => visible.FirstOrDefault(c => Key(deviceId, c.ThreadId) == k))
            .Where(c => c is not null).Select(c => c!).ToList();
        var others = visible.Except(pinned).OrderByDescending(c => c.LastTime).ThenByDescending(c => c.ThreadId).ToList();
        return (pinned, others);
    }

    /// <summary>A search matches the name, the number (any way it's written) or the last message.</summary>
    public static bool Matches(PhoneConversation c, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var q = query.Trim();
        if (c.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)) return true;
        if (c.Preview.Contains(q, StringComparison.CurrentCultureIgnoreCase)) return true;
        var qd = PhoneNumbers.Digits(q);
        if (qd.Length >= 3 && qd.Length * 2 >= q.Count(char.IsLetterOrDigit) && c.Addresses.Any(a => PhoneNumbers.Digits(a).Contains(qd))) return true;
        return c.Addresses.Any(a => a.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The messages to announce after a refresh: received ones newer than what the last read had, that this app hasn't
    /// announced yet. Nothing on the first read (that's history, not news).
    /// </summary>
    public static List<PhoneMessage> NewIncoming(DateTime? previousNewestUtc, IEnumerable<PhoneMessage> messages, ISet<string> announced)
    {
        if (previousNewestUtc is not { } since) return new();
        var fresh = messages.Where(m => m.Direction == MessageDirection.Received && m.Time > since && !m.Read && !announced.Contains(m.Key)).OrderBy(m => m.Time).ToList();
        foreach (var m in fresh) announced.Add(m.Key);
        return fresh;
    }
}
