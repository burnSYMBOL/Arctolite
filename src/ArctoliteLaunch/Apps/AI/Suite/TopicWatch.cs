using System.Text.RegularExpressions;

namespace Arctolite.UI.Apps.AI.Suite;

// NO WPF in this file: it's compiled into the tests too.

/// <summary>A topic the user watches: searched on the web every <see cref="IntervalHours"/>, and they're told when new pages turn up.</summary>
public sealed class WatchedTopic
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Query { get; set; } = "";
    public int IntervalHours { get; set; } = 24;
    public DateTime Added { get; set; } = DateTime.UtcNow;
    public DateTime? LastRunUtc { get; set; }
    /// <summary>Normalised addresses already seen (the newest 300).</summary>
    public List<string> Seen { get; set; } = new();
    /// <summary>New results found by the last run (title and address), shown in the list until the topic is opened.</summary>
    public List<WatchHit> LastNew { get; set; } = new();
    public string? LastProblem { get; set; }
}

public sealed record WatchHit(string Title, string Url);

/// <summary>Watched topics (topics.json in Arctolite AI's data folder) and the comparison of each run with the last.</summary>
public static class TopicWatch
{
    public const int MaxTopics = 20;
    const int Remember = 300;

    public static string FilePath(SuiteData data) => Path.Combine(data.AIDir, "topics.json");
    public static List<WatchedTopic> Load(SuiteData data) => SuiteData.ReadJson<List<WatchedTopic>>(FilePath(data)) ?? new();
    public static void Save(SuiteData data, List<WatchedTopic> topics) => SuiteFile.Write(FilePath(data), topics);

    public static bool IsDue(WatchedTopic t, DateTime utcNow) => t.LastRunUtc is not { } last || utcNow - last >= TimeSpan.FromHours(Math.Clamp(t.IntervalHours, 1, 24 * 30));

    static readonly Regex Tracking = new(@"^(?:utm_\w+|fbclid|gclid|mc_cid|mc_eid|ref|ref_src|igshid|si)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>An address reduced to what identifies the page (no "www.", fragment, tracking parameters or trailing slash).</summary>
    public static string Normalize(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return url.Trim().ToLowerInvariant();
        var host = u.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        if (host.StartsWith("m.", StringComparison.Ordinal)) host = host[2..];
        var path = u.AbsolutePath.TrimEnd('/');
        var query = string.Join("&", u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !Tracking.IsMatch(p.Split('=')[0])).OrderBy(p => p, StringComparer.Ordinal));
        return host + path + (query.Length > 0 ? "?" + query : "");
    }

    /// <summary>
    /// Records a run: returns the results not seen before. The first run of a topic only learns what's there (nothing
    /// is "new" yet), so adding a topic never notifies straight away, even when its first check found nothing.
    /// </summary>
    public static List<WatchHit> Update(WatchedTopic t, IEnumerable<WatchHit> results, DateTime utcNow)
    {
        // Nothing seen yet = the first run that found anything (an earlier run may have failed and still set LastRunUtc).
        bool first = t.Seen.Count == 0;
        var seen = t.Seen.ToHashSet(StringComparer.Ordinal);
        var fresh = new List<WatchHit>();
        var keys = new List<string>();
        foreach (var r in results)
        {
            var k = Normalize(r.Url);
            if (keys.Contains(k)) continue;
            keys.Add(k);
            if (!seen.Contains(k)) fresh.Add(r);
        }
        t.Seen = keys.Concat(t.Seen.Where(s => !keys.Contains(s))).Take(Remember).ToList();
        t.LastRunUtc = utcNow;
        t.LastProblem = null;
        if (first) return new();
        if (fresh.Count > 0) t.LastNew = fresh.Take(10).ToList();
        return fresh;
    }

    /// <summary>"3 new results for “Mars landing”".</summary>
    public static string NotificationText(WatchedTopic t, int count) => count == 1 ? $"1 new result for “{t.Query}”" : $"{count} new results for “{t.Query}”";
}
