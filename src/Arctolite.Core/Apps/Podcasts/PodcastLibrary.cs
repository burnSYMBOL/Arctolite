using Arctolite.Core.Apps.News;

namespace Arctolite.Core.Apps.Podcasts;

/// <summary>Merging a freshly downloaded feed into what's stored, sorting and filtering episodes.</summary>
public static class PodcastLibrary
{
    /// <summary>Episodes kept per show (downloaded, started and unplayed-new ones are always kept on top).</summary>
    public const int DefaultKeep = 1000;
    /// <summary>Longest show notes stored (very long notes are cut; the episode's page has the rest).</summary>
    public const int MaxNotes = 60_000;

    /// <summary>
    /// Adds the feed's new episodes to <paramref name="stored"/> (updating changed ones without touching your place,
    /// played mark or download), updates the show's details and returns how many episodes were new. On the first
    /// fetch (<paramref name="firstFetch"/>) nothing is marked new except the newest episode.
    /// </summary>
    public static int Merge(Podcast show, List<Episode> stored, ParsedPodcast feed, DateTimeOffset now, bool firstFetch, int keep = DefaultKeep)
    {
        if (feed.Title.Length > 0) show.Title = feed.Title;
        show.Author = feed.Author ?? show.Author;
        show.Description = feed.Description ?? show.Description;
        show.ArtworkUrl = feed.Image ?? show.ArtworkUrl;
        show.Link = feed.Link ?? show.Link;
        if (feed.Categories.Count > 0) show.Categories = feed.Categories.Take(6).ToList();
        if (firstFetch && feed.Serial) show.NewestFirst = false;

        var byId = new Dictionary<string, Episode>();
        foreach (var e in stored) byId.TryAdd(e.Id, e);
        // Ids include the feed's address: when a show moves (itunes:new-feed-url) its episodes are still found by guid,
        // instead of every one coming back as a new episode beside the played and downloaded ones.
        var byGuid = new Dictionary<string, Episode>(StringComparer.Ordinal);
        foreach (var e in stored) if (!string.IsNullOrEmpty(e.Guid)) byGuid.TryAdd(e.Guid, e);
        int added = 0, order = 0;
        var fresh = new List<Episode>();
        foreach (var it in feed.Episodes)
        {
            var id = EpisodeId(show.FeedUrl, it.Guid);
            var notes = it.Notes is { Length: > MaxNotes } n ? n[..MaxNotes] : it.Notes;
            var summary = HtmlText.ToPlain(notes, 240);
            if (byId.TryGetValue(id, out var ex) || !string.IsNullOrEmpty(it.Guid) && byGuid.TryGetValue(it.Guid, out ex))
            {
                ex.Title = it.Title;
                ex.AudioUrl = it.AudioUrl.Length > 0 ? it.AudioUrl : ex.AudioUrl;
                ex.AudioType = it.AudioType ?? ex.AudioType;
                if (it.AudioBytes > 0) ex.AudioBytes = it.AudioBytes;
                if (it.Duration > 0 && (ex.Duration <= 0 || ex.File is null)) ex.Duration = it.Duration;
                ex.Notes = notes ?? ex.Notes;
                ex.Summary = summary.Length > 0 ? summary : ex.Summary;
                ex.Link = it.Link ?? ex.Link;
                ex.Image = it.Image ?? ex.Image;
                ex.Season = it.Season ?? ex.Season;
                ex.Number = it.Number ?? ex.Number;
                ex.EpisodeType = it.EpisodeType ?? ex.EpisodeType;
                ex.Explicit = it.Explicit;
                ex.ChaptersUrl = it.ChaptersUrl ?? ex.ChaptersUrl;
                ex.TranscriptUrl = it.TranscriptUrl ?? ex.TranscriptUrl;
                ex.TranscriptType = it.TranscriptType ?? ex.TranscriptType;
                if (it.Published is { } pub && pub <= now.AddDays(2)) ex.Published = pub;
                order++;
                continue;
            }
            var e = new Episode
            {
                Id = id, PodcastId = show.Id, Guid = it.Guid, Title = it.Title,
                // Items without dates keep the feed's order: newest first, a second apart.
                Published = it.Published is { } p && p <= now.AddDays(2) ? p : now.AddSeconds(-order),
                Duration = it.Duration, AudioUrl = it.AudioUrl, AudioType = it.AudioType, AudioBytes = it.AudioBytes,
                Notes = notes, Summary = summary, Link = it.Link, Image = it.Image, Season = it.Season, Number = it.Number,
                EpisodeType = it.EpisodeType, Explicit = it.Explicit, ChaptersUrl = it.ChaptersUrl,
                TranscriptUrl = it.TranscriptUrl, TranscriptType = it.TranscriptType, Fetched = now,
            };
            order++;
            stored.Add(e);
            byId[id] = e;
            fresh.Add(e);
            added++;
        }
        if (firstFetch)
        {
            foreach (var e in fresh) e.IsNew = false;
            if (fresh.OrderByDescending(e => e.Published).FirstOrDefault() is { } newest) newest.IsNew = true;
        }
        else foreach (var e in fresh) e.IsNew = true;
        Trim(stored, keep);
        show.NewCount = stored.Count(e => e.IsNew);
        return firstFetch ? 0 : added;
    }

    /// <summary>A short, stable id for an episode within its show.</summary>
    public static string EpisodeId(string feedUrl, string guid) => FeedParser.Key(feedUrl, guid);

    /// <summary>Keeps the newest <paramref name="keep"/> episodes plus every downloaded, started or new one.</summary>
    public static void Trim(List<Episode> stored, int keep)
    {
        stored.Sort((x, y) => y.Published.CompareTo(x.Published));
        int kept = 0;
        stored.RemoveAll(e =>
        {
            if (e.File is not null || e.IsNew || (e.Position > 0 && !e.Played)) return false;
            return ++kept > keep;
        });
    }

    /// <summary>The show's episodes in its display order.</summary>
    public static IEnumerable<Episode> Ordered(IEnumerable<Episode> episodes, bool newestFirst) =>
        newestFirst ? episodes.OrderByDescending(e => e.Published) : episodes.OrderBy(e => e.Published);

    /// <summary>Started but not finished, most recently played first (the "Continue listening" row).</summary>
    public static IEnumerable<Episode> InProgress(IEnumerable<Episode> episodes) =>
        episodes.Where(e => !e.Played && e.Position > 5).OrderByDescending(e => e.LastPlayed ?? e.Published);

    /// <summary>Every new, unplayed episode across shows, newest first (the "New" list).</summary>
    public static IEnumerable<Episode> Latest(IEnumerable<Episode> episodes, int max) =>
        episodes.Where(e => !e.Played).OrderByDescending(e => e.Published).Take(max);

    /// <summary>Matches a search: every word in the title or summary.</summary>
    public static bool Matches(Episode e, string query)
    {
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!(e.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase) || e.Summary.Contains(word, StringComparison.CurrentCultureIgnoreCase))) return false;
        return true;
    }

    /// <summary>"S2 · E14 · Bonus" style label (empty when the feed doesn't number its episodes).</summary>
    public static string Label(Episode e)
    {
        var parts = new List<string>();
        if (e.Season is { } s) parts.Add("S" + s);
        if (e.Number is { } n) parts.Add("E" + n);
        if (e.EpisodeType is "trailer") parts.Add("Trailer");
        else if (e.EpisodeType is "bonus") parts.Add("Bonus");
        return string.Join(" · ", parts);
    }
}
