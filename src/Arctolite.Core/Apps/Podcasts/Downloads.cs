using System.Text;

namespace Arctolite.Core.Apps.Podcasts;

/// <summary>Which episodes to download automatically, which downloads to delete for space, and file names.</summary>
public static class DownloadPlanner
{
    /// <summary>
    /// The newest <paramref name="newest"/> unplayed episodes of a show that aren't downloaded yet (and haven't been
    /// downloaded and deleted by you: <paramref name="skip"/>), newest first.
    /// </summary>
    public static List<Episode> AutoPicks(IEnumerable<Episode> showEpisodes, int newest, ISet<string>? skip = null) =>
        newest <= 0 ? new() :
        showEpisodes.OrderByDescending(e => e.Published).Take(newest)
            .Where(e => !e.Played && e.File is null && !string.IsNullOrEmpty(e.AudioUrl) && (skip is null || !skip.Contains(e.Id)))
            .ToList();

    /// <summary>
    /// Downloads to delete so everything fits in <paramref name="limitBytes"/>: played ones first (oldest played
    /// first), then the oldest unplayed ones; never the ones in <paramref name="keep"/> (playing, Up Next).
    /// </summary>
    public static List<Episode> Evictions(IEnumerable<(Episode episode, long bytes)> downloads, long limitBytes, ISet<string> keep)
    {
        var list = downloads.ToList();
        long total = list.Sum(d => d.bytes);
        var result = new List<Episode>();
        if (limitBytes <= 0 || total <= limitBytes) return result;
        var order = list.Where(d => !keep.Contains(d.episode.Id))
            .OrderBy(d => d.episode.Played ? 0 : 1)
            .ThenBy(d => d.episode.Played ? (d.episode.LastPlayed ?? d.episode.Published) : d.episode.Published);
        foreach (var d in order)
        {
            if (total <= limitBytes) break;
            result.Add(d.episode);
            total -= d.bytes;
        }
        return result;
    }

    /// <summary>Played downloads older than <paramref name="days"/> days (auto-delete played episodes).</summary>
    public static List<Episode> PlayedToRemove(IEnumerable<Episode> episodes, DateTimeOffset now, int days, ISet<string> keep) =>
        days < 0 ? new() : episodes.Where(e => e.File is not null && e.Played && !keep.Contains(e.Id) && (e.LastPlayed ?? e.Published) <= now.AddDays(-days)).ToList();

    /// <summary>A file name for an episode: "2026-12-04 Episode title.mp3" made safe for Windows.</summary>
    public static string FileName(Episode e)
    {
        var ext = Extension(e.AudioUrl, e.AudioType);
        var title = Safe(e.Title);
        if (title.Length > 80) title = title[..80].TrimEnd();
        return $"{e.Published:yyyy-MM-dd} {title} [{e.Id[..Math.Min(6, e.Id.Length)]}]{ext}";
    }

    /// <summary>A folder name for a show.</summary>
    public static string FolderName(Podcast p)
    {
        var t = Safe(p.Title);
        if (t.Length > 60) t = t[..60].TrimEnd();
        return t.Length == 0 ? p.Id : t;
    }

    public static string Extension(string url, string? type)
    {
        var path = url.Split('?', '#')[0];
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".mp3" or ".m4a" or ".aac" or ".mp4" or ".ogg" or ".opus" or ".wav" or ".flac" or ".m4v") return ext;
        return type?.ToLowerInvariant() switch
        {
            "audio/mp4" or "audio/x-m4a" or "audio/m4a" => ".m4a",
            "audio/aac" => ".aac",
            "audio/ogg" => ".ogg",
            "audio/opus" => ".opus",
            "video/mp4" => ".mp4",
            "audio/x-wav" or "audio/wav" => ".wav",
            "audio/flac" => ".flac",
            _ => ".mp3",
        };
    }

    static string Safe(string s)
    {
        var bad = new HashSet<char>("<>:\"/\\|?*");
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(c < 32 || bad.Contains(c) ? ' ' : c);
        var r = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim().TrimEnd('.');
        return r;
    }

    /// <summary>"1.2 GB", "340 MB".</summary>
    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0", System.Globalization.CultureInfo.CurrentCulture) + " MB",
        >= 1L << 10 => (bytes / 1024.0).ToString("0", System.Globalization.CultureInfo.CurrentCulture) + " KB",
        _ => bytes + " B",
    };
}
