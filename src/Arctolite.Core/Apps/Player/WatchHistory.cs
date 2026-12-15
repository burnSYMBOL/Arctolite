using Arctolite.Core.Settings;

namespace Arctolite.Core.Apps.Player;

/// <summary>One card in "Continue watching": a video you stopped part-way, or the next episode of a show you finished one of.</summary>
public sealed record ContinueItem(string Path, long PositionMs, long LengthMs, DateTime Used, bool IsNextEpisode)
{
    /// <summary>How far in (0..1); 0 when the length isn't known.</summary>
    public double Fraction => LengthMs > 0 ? Math.Clamp(PositionMs / (double)LengthMs, 0, 1) : 0;
}

/// <summary>
/// Arctolite Player's memory of what you watched: resume positions (kept in <see cref="PlayerSettings.Positions"/>,
/// keyed "path|size|date"), watched marks (<see cref="PlayerSettings.Watched"/>, keyed by lower-case path) and the
/// "Continue watching" row built from them.
/// </summary>
public static class WatchHistory
{
    /// <summary>A video counts as watched from this far in (credits rarely need watching).</summary>
    public const double WatchedAt = 0.92;
    public const int MaxWatched = 5000;

    public static string WatchedKey(string path) => (path ?? "").ToLowerInvariant();

    /// <summary>The (lower-case) path at the front of a resume key ("path|size|date", or the older plain path).</summary>
    public static string PathOfKey(string key)
    {
        int bar = key.IndexOf('|');
        return bar < 0 ? key : key[..bar];
    }

    public static bool IsWatched(PlayerSettings s, string path) => s.Watched.ContainsKey(WatchedKey(path));

    public static void SetWatched(PlayerSettings s, string path, bool watched, DateTime now)
    {
        var key = WatchedKey(path);
        if (watched)
        {
            s.Watched[key] = now;
            // A watched video has nothing to resume.
            foreach (var k in s.Positions.Keys.Where(k => PathOfKey(k).Equals(key, StringComparison.OrdinalIgnoreCase)).ToList()) s.Positions.Remove(k);
            if (s.Watched.Count > MaxWatched + 100)
                foreach (var old in s.Watched.OrderByDescending(p => p.Value).Skip(MaxWatched).Select(p => p.Key).ToList()) s.Watched.Remove(old);
        }
        else s.Watched.Remove(key);
    }

    /// <summary>The saved spot for a path (any size/date), newest first, or null.</summary>
    public static PlayPosition? PositionFor(PlayerSettings s, string path)
    {
        var key = WatchedKey(path);
        return s.Positions.Where(p => p.Value is not null && PathOfKey(p.Key).Equals(key, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Value).OrderByDescending(p => p.Used).FirstOrDefault();
    }

    /// <summary>Progress (0..1) for a library tile: 1 when watched, the saved spot when there's one, else 0.</summary>
    public static double Progress(PlayerSettings s, string path)
    {
        if (IsWatched(s, path)) return 1;
        return PositionFor(s, path) is { LengthMs: > 0 } p ? Math.Clamp(p.Ms / (double)p.LengthMs, 0, 1) : 0;
    }

    /// <summary>
    /// "Continue watching": videos stopped part-way (newest first, files that still exist), then for shows whose
    /// latest episode you finished, the next episode (when <paramref name="nextEpisodeOf"/> finds one you haven't
    /// watched or started). Slow callbacks (file checks, folder listings): call it off the UI thread.
    /// </summary>
    public static List<ContinueItem> ContinueWatching(PlayerSettings s, Func<string, bool> exists, Func<string, string?>? nextEpisodeOf = null, int max = 20, int recentWatched = 30)
    {
        var items = new List<ContinueItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, p) in s.Positions.Where(kv => kv.Value is not null).OrderByDescending(kv => kv.Value.Used).Select(kv => (kv.Key, kv.Value)))
        {
            var path = string.IsNullOrEmpty(p.Path) ? PathOfKey(key) : p.Path;
            if (!seen.Add(path) || IsWatched(s, path)) continue;
            if (p.LengthMs > 0 && p.Ms >= p.LengthMs * WatchedAt) continue;
            if (!exists(path)) continue;
            items.Add(new ContinueItem(path, p.Ms, p.LengthMs, p.Used, false));
            if (items.Count >= max) return items;
        }
        if (nextEpisodeOf is null) return items;
        var shows = new HashSet<string>(items.Select(i => EpisodeParser.Parse(i.Path)?.ShowKey).OfType<string>().Where(k => k.Length > 0));
        foreach (var (path, when) in s.Watched.OrderByDescending(kv => kv.Value).Take(recentWatched).Select(kv => (kv.Key, kv.Value)))
        {
            if (EpisodeParser.Parse(path) is not { } ep || ep.ShowKey.Length == 0 || !shows.Add(ep.ShowKey)) continue; // only the latest episode of each show
            string? next;
            try { next = nextEpisodeOf(path); } catch { next = null; }
            if (next is null || !seen.Add(next) || IsWatched(s, next) || PositionFor(s, next) is not null) continue;
            items.Add(new ContinueItem(next, 0, 0, when, true));
            if (items.Count >= max) break;
        }
        return items.OrderByDescending(i => i.Used).ToList();
    }
}
