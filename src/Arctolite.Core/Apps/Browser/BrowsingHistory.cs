using System.Globalization;

namespace Arctolite.Core.Apps.Browser;

/// <summary>The time ranges Clear browsing data offers (Chrome's). Saved as a number: only append.</summary>
public enum ClearRange { LastHour, Last24Hours, Last7Days, Last4Weeks, AllTime }

/// <summary>What Clear browsing data clears.</summary>
[Flags]
public enum ClearKinds
{
    None = 0,
    History = 1,
    Cookies = 2,
    Cache = 4,
    SiteData = 8,
    DownloadsList = 16,
    Passwords = 32,
    Autofill = 64,
    SitePermissions = 128,
}

/// <summary>
/// The history page and Clear browsing data: searching history, grouping it by day (Today, Yesterday, then dates),
/// and the time ranges to clear. Works on any entry type through selectors, so the app's own records stay as they are.
/// </summary>
public static class BrowsingHistory
{
    /// <summary>The first moment a range covers (DateTime.MinValue for all time).</summary>
    public static DateTime Since(ClearRange range, DateTime now) => range switch
    {
        ClearRange.LastHour => now.AddHours(-1),
        ClearRange.Last24Hours => now.AddDays(-1),
        ClearRange.Last7Days => now.AddDays(-7),
        ClearRange.Last4Weeks => now.AddDays(-28),
        _ => DateTime.MinValue,
    };

    public static string RangeName(ClearRange r) => r switch
    {
        ClearRange.LastHour => "Last hour",
        ClearRange.Last24Hours => "Last 24 hours",
        ClearRange.Last7Days => "Last 7 days",
        ClearRange.Last4Weeks => "Last 4 weeks",
        _ => "All time",
    };

    /// <summary>Every word has to be in the title or the address (case doesn't matter).</summary>
    public static bool Matches(string title, string url, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        foreach (var w in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!(title ?? "").Contains(w, StringComparison.OrdinalIgnoreCase) && !(url ?? "").Contains(w, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>Newest first, in days: "Today", "Yesterday", then the date ("Monday 7 December 2026").</summary>
    public static List<(string label, List<T> items)> GroupByDay<T>(IEnumerable<T> items, Func<T, DateTime> when, DateTime now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return items.OrderByDescending(when).GroupBy(x => when(x).Date).Select(g => (DayLabel(g.Key, now, culture), g.ToList())).ToList();
    }

    public static string DayLabel(DateTime day, DateTime now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var d = day.Date;
        if (d == now.Date) return "Today";
        if (d == now.Date.AddDays(-1)) return "Yesterday";
        return d.ToString(d.Year == now.Year ? "dddd d MMMM" : "dddd d MMMM yyyy", culture);
    }

    /// <summary>How many entries a clear would remove (for the dialog's summary).</summary>
    public static int CountIn<T>(IEnumerable<T> items, Func<T, DateTime> when, ClearRange range, DateTime now)
    {
        var since = Since(range, now);
        return items.Count(x => when(x) >= since);
    }

    /// <summary>Removes the entries in the range; returns how many went.</summary>
    public static int RemoveIn<T>(List<T> items, Func<T, DateTime> when, ClearRange range, DateTime now)
    {
        var since = Since(range, now);
        return items.RemoveAll(x => when(x) >= since);
    }

    /// <summary>Visits per address (history keeps one entry per visit), for the address bar's ranking.</summary>
    public static Dictionary<string, (int visits, DateTime last, string title)> Tally<T>(IEnumerable<T> items, Func<T, string> url, Func<T, string> title, Func<T, DateTime> when)
    {
        var d = new Dictionary<string, (int, DateTime, string)>(StringComparer.Ordinal);
        foreach (var x in items)
        {
            var u = url(x);
            if (d.TryGetValue(u, out var v)) d[u] = (v.Item1 + 1, when(x) > v.Item2 ? when(x) : v.Item2, when(x) > v.Item2 && title(x).Length > 0 ? title(x) : v.Item3);
            else d[u] = (1, when(x), title(x));
        }
        return d;
    }
}
