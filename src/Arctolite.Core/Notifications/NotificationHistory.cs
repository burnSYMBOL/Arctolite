namespace Arctolite.Core.Notifications;

/// <summary>What adding a notification to the history did.</summary>
public enum HistoryAdd
{
    Added,
    /// <summary>It replaced an older one with the same app and tag.</summary>
    Replaced,
    /// <summary>The same app, title and text arrived moments ago: dropped (no second banner).</summary>
    Duplicate,
}

/// <summary>One app's notifications in the column, newest first.</summary>
public sealed record NotificationGroup(string App, string AppName, IReadOnlyList<HubNotification> Items)
{
    public DateTime LatestUtc => Items.Count > 0 ? Items[0].TimeUtc : DateTime.MinValue;
}

/// <summary>
/// The history's rules (pure, unit-tested): newest first, capped at the setting's size, a tag replaces, repeats within a
/// short window are dropped, and grouping per app for Notification Center. Items persist until dismissed or trimmed.
/// </summary>
public static class NotificationHistory
{
    /// <summary>The same notification again within this time is a repeat (two code paths announcing one thing).</summary>
    public static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(90);

    public static HistoryAdd Add(List<HubNotification> items, HubNotification n, int max)
    {
        var result = HistoryAdd.Added;
        if (n.Tag.Length > 0)
        {
            int removed = items.RemoveAll(x => Same(x.App, n.App) && x.Tag == n.Tag);
            if (removed > 0) result = HistoryAdd.Replaced;
        }
        else if (items.Any(x => Same(x.App, n.App) && x.Title == n.Title && x.Body == n.Body && (n.TimeUtc - x.TimeUtc).Duration() < DuplicateWindow))
            return HistoryAdd.Duplicate;
        // Newest first (an out-of-order time — a mirrored Windows notification — goes where it belongs).
        int at = items.FindIndex(x => x.TimeUtc <= n.TimeUtc);
        if (at < 0) items.Add(n); else items.Insert(at, n);
        Trim(items, max);
        return result;
    }

    public static void Trim(List<HubNotification> items, int max)
    {
        if (max < 1) max = 1;
        if (items.Count > max) items.RemoveRange(max, items.Count - max);
    }

    public static bool Dismiss(List<HubNotification> items, string id) => items.RemoveAll(x => x.Id == id) > 0;

    public static int DismissApp(List<HubNotification> items, string app) => items.RemoveAll(x => Same(x.App, app));

    /// <summary>Removes notifications with that app and tag (the thing they were about was dealt with).</summary>
    public static int Withdraw(List<HubNotification> items, string app, string tag) => items.RemoveAll(x => Same(x.App, app) && x.Tag == tag);

    /// <summary>Grouped by app, the app with the newest notification first; within a group newest first.</summary>
    public static List<NotificationGroup> Groups(IEnumerable<HubNotification> items) =>
        items.GroupBy(x => x.App, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var list = g.OrderByDescending(x => x.TimeUtc).ToList();
                var name = list.Select(x => x.AppName).FirstOrDefault(n => n.Length > 0) ?? g.Key;
                return new NotificationGroup(g.Key, name, list);
            })
            .OrderByDescending(g => g.LatestUtc)
            .ToList();

    /// <summary>Drops broken entries from a loaded file and sorts it newest first.</summary>
    public static void Repair(NotificationHistoryData data, int max)
    {
        data.Items = (data.Items ?? new()).Where(x => x is not null && x.App.Length > 0 && (x.Title.Length > 0 || x.Body.Length > 0))
            .GroupBy(x => x.Id).Select(g => g.First())
            .OrderByDescending(x => x.TimeUtc).ToList();
        foreach (var x in data.Items)
            if (x.TimeUtc.Kind != DateTimeKind.Utc) x.TimeUtc = DateTime.SpecifyKind(x.TimeUtc, DateTimeKind.Utc);
        Trim(data.Items, max);
    }

    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>"now", "5m", "2h", "Yesterday", or a date — the time beside a notification.</summary>
    public static string Age(DateTime timeUtc, DateTime nowUtc, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var d = nowUtc - timeUtc;
        if (d < TimeSpan.FromMinutes(1)) return "now";
        if (d < TimeSpan.FromHours(1)) return $"{(int)d.TotalMinutes}m ago";
        var local = TimeZoneInfo.ConvertTimeFromUtc(timeUtc, zone);
        var today = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone).Date;
        if (local.Date == today) return $"{(int)d.TotalHours}h ago";
        if (local.Date == today.AddDays(-1)) return "Yesterday";
        return local.ToString(local.Year == today.Year ? "d MMM" : "d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// The banners on screen (pure, unit-tested): at most <see cref="MaxVisible"/> stacked, newest on top; more wait in a
/// queue; one with the same app and tag as a visible one updates it in place; each leaves after its time unless held.
/// </summary>
public sealed class BannerQueue
{
    public const int MaxVisible = 3;
    readonly List<(HubNotification N, DateTime Until)> _visible = new();
    readonly Queue<HubNotification> _waiting = new();

    public IReadOnlyList<HubNotification> Visible => _visible.Select(v => v.N).ToList();
    public int Waiting => _waiting.Count;

    /// <summary>How long a banner stays: Normal the setting, TimeSensitive twice that, Critical a minute.</summary>
    public static TimeSpan Lifetime(HubNotification n, int normalSeconds) => n.Priority switch
    {
        NotificationPriority.Critical => TimeSpan.FromSeconds(60),
        NotificationPriority.TimeSensitive => TimeSpan.FromSeconds(normalSeconds * 2),
        _ => TimeSpan.FromSeconds(normalSeconds),
    };

    /// <summary>Adds a banner. True when the visible stack changed (else it waits).</summary>
    public bool Push(HubNotification n, DateTime nowUtc, int normalSeconds)
    {
        int same = _visible.FindIndex(v => v.N.Tag.Length > 0 && v.N.Tag == n.Tag && string.Equals(v.N.App, n.App, StringComparison.OrdinalIgnoreCase));
        if (same >= 0) _visible.RemoveAt(same);
        if (_visible.Count >= MaxVisible)
        {
            _waiting.Enqueue(n);
            return same >= 0;
        }
        _visible.Insert(0, (n, nowUtc + Lifetime(n, normalSeconds)));
        return true;
    }

    /// <summary>Removes one (swiped away, ×, or tapped); a waiting banner takes its place. True when it was there.</summary>
    public bool Remove(string id, DateTime nowUtc, int normalSeconds)
    {
        if (_visible.RemoveAll(v => v.N.Id == id) == 0) return false;
        Refill(nowUtc, normalSeconds);
        return true;
    }

    /// <summary>Banners whose time is up leave (unless <paramref name="held"/>: the pointer is on them). True when any left.</summary>
    public bool Expire(DateTime nowUtc, int normalSeconds, bool held = false)
    {
        if (held) return false;
        int n = _visible.RemoveAll(v => v.Until <= nowUtc);
        if (n == 0) return false;
        Refill(nowUtc, normalSeconds);
        return true;
    }

    /// <summary>Held for a while (the pointer rested on them): their time starts again when let go.</summary>
    public void Extend(DateTime nowUtc, int normalSeconds)
    {
        for (int i = 0; i < _visible.Count; i++)
            _visible[i] = (_visible[i].N, Max(_visible[i].Until, nowUtc + TimeSpan.FromSeconds(2)));
    }

    public void Clear() { _visible.Clear(); _waiting.Clear(); }

    void Refill(DateTime nowUtc, int normalSeconds)
    {
        while (_visible.Count < MaxVisible && _waiting.Count > 0)
        {
            var n = _waiting.Dequeue();
            _visible.Add((n, nowUtc + Lifetime(n, normalSeconds)));
        }
    }

    static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}
