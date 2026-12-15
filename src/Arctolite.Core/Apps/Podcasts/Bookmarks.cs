using System.Globalization;

namespace Arctolite.Core.Apps.Podcasts;

/// <summary>A moment in an episode you want to come back to, with an optional note.</summary>
public sealed class Bookmark
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string EpisodeId { get; set; } = "";
    public string PodcastId { get; set; } = "";
    /// <summary>Seconds into the episode.</summary>
    public double Position { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset Created { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Kept so the list reads well even before the library has loaded (or after the feed renamed it).</summary>
    public string EpisodeTitle { get; set; } = "";
    public string ShowTitle { get; set; } = "";
}

/// <summary>
/// Arctolite Podcasts' bookmarks (bookmarks.json): add at the playing moment (pressing B twice within a few seconds
/// doesn't make two), edit the note or the time, delete, and list them per episode, per show or all together.
/// </summary>
public sealed class BookmarkList
{
    /// <summary>A new bookmark this close to an existing one in the same episode is the same bookmark.</summary>
    public const double SameMomentSeconds = 3;

    public List<Bookmark> Items { get; set; } = new();

    public (Bookmark bookmark, bool added) Add(string episodeId, string podcastId, double position, string episodeTitle, string showTitle, string? note = null, DateTimeOffset? now = null)
    {
        position = double.IsFinite(position) ? Math.Max(0, position) : 0;
        var near = Items.FirstOrDefault(b => b.EpisodeId == episodeId && Math.Abs(b.Position - position) < SameMomentSeconds);
        if (near is not null)
        {
            if (!string.IsNullOrWhiteSpace(note)) near.Note = note.Trim();
            return (near, false);
        }
        var b = new Bookmark
        {
            EpisodeId = episodeId, PodcastId = podcastId, Position = position, EpisodeTitle = episodeTitle, ShowTitle = showTitle,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), Created = now ?? DateTimeOffset.UtcNow,
        };
        Items.Add(b);
        return (b, true);
    }

    public Bookmark? Get(string id) => Items.FirstOrDefault(b => b.Id == id);

    public bool Update(string id, string? note, double? position = null)
    {
        if (Get(id) is not { } b) return false;
        b.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (position is { } p && double.IsFinite(p)) b.Position = Math.Max(0, p);
        return true;
    }

    public bool Remove(string id) => Items.RemoveAll(b => b.Id == id) > 0;

    /// <summary>Puts a deleted bookmark back (Undo).</summary>
    public void Restore(Bookmark b) { if (Get(b.Id) is null) Items.Add(b); }

    /// <summary>One episode's bookmarks, in the order they come in the episode.</summary>
    public IReadOnlyList<Bookmark> ForEpisode(string episodeId) => Items.Where(b => b.EpisodeId == episodeId).OrderBy(b => b.Position).ToList();

    /// <summary>A show's bookmarks (or all of them, for null): grouped by episode, the most recently bookmarked episode first.</summary>
    public IReadOnlyList<(string episodeId, IReadOnlyList<Bookmark> bookmarks)> Grouped(string? podcastId = null) =>
        Items.Where(b => podcastId is null || b.PodcastId == podcastId)
            .GroupBy(b => b.EpisodeId)
            .OrderByDescending(g => g.Max(b => b.Created))
            .Select(g => (g.Key, (IReadOnlyList<Bookmark>)g.OrderBy(b => b.Position).ToList()))
            .ToList();

    public int CountFor(string? podcastId = null) => podcastId is null ? Items.Count : Items.Count(b => b.PodcastId == podcastId);

    /// <summary>Unfollowing a show takes its bookmarks with it.</summary>
    public int RemoveShow(string podcastId) => Items.RemoveAll(b => b.PodcastId == podcastId);

    /// <summary>Bookmarks whose note, episode or show contain the words.</summary>
    public IReadOnlyList<Bookmark> Search(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Items.Where(b => words.All(w =>
                (b.Note ?? "").Contains(w, StringComparison.CurrentCultureIgnoreCase) || b.EpisodeTitle.Contains(w, StringComparison.CurrentCultureIgnoreCase) || b.ShowTitle.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderByDescending(b => b.Created).ToList();
    }

    /// <summary>"1:02:03", "62:03", "3:05", "45" (seconds), or null when it isn't a time.</summary>
    public static double? ParseClock(string text)
    {
        var parts = text.Trim().Split(':');
        if (parts.Length is < 1 or > 3) return null;
        double total = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0) return null;
            if (i > 0 && v >= 60) return null;
            total = total * 60 + v;
        }
        return total;
    }
}
