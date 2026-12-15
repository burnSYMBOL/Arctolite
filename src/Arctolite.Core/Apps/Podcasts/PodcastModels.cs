namespace Arctolite.Core.Apps.Podcasts;

/// <summary>A show you follow.</summary>
public sealed class Podcast
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    /// <summary>The RSS feed's address.</summary>
    public string FeedUrl { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Author { get; set; }
    /// <summary>Plain-text description (the show's page).</summary>
    public string? Description { get; set; }
    public string? ArtworkUrl { get; set; }
    /// <summary>The show's website.</summary>
    public string? Link { get; set; }
    public List<string> Categories { get; set; } = new();
    /// <summary>The Apple Podcasts id when it was found in the directory (null for feeds added by address).</summary>
    public long? ItunesId { get; set; }
    /// <summary>Remembered from the last download so unchanged feeds aren't downloaded again (conditional GET).</summary>
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
    public DateTimeOffset? LastChecked { get; set; }
    /// <summary>Why the last refresh failed (null when it worked).</summary>
    public string? Error { get; set; }
    public DateTimeOffset Added { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Episodes that arrived since you last opened the show (the badge on its artwork).</summary>
    public int NewCount { get; set; }
    /// <summary>Download the newest episodes automatically (with the app's auto-download setting).</summary>
    public bool AutoDownload { get; set; } = true;
    /// <summary>Per-show playback speed (null: the app's default).</summary>
    public double? Speed { get; set; }
    /// <summary>Episode list order: newest first (false: oldest first, for serial shows).</summary>
    public bool NewestFirst { get; set; } = true;
}

/// <summary>One episode, with where you are in it and whether it's downloaded.</summary>
public sealed class Episode
{
    /// <summary>Stable key within the show (a hash of the feed address and the item's guid).</summary>
    public string Id { get; set; } = "";
    public string PodcastId { get; set; } = "";
    public string Guid { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTimeOffset Published { get; set; }
    /// <summary>Length from the feed (0 when it doesn't say; corrected from the file once played).</summary>
    public double Duration { get; set; }
    public string AudioUrl { get; set; } = "";
    public string? AudioType { get; set; }
    public long AudioBytes { get; set; }
    /// <summary>The show notes (HTML as the feed has it; cleaned when shown).</summary>
    public string? Notes { get; set; }
    /// <summary>The short plain-text summary for lists.</summary>
    public string Summary { get; set; } = "";
    public string? Link { get; set; }
    public string? Image { get; set; }
    public int? Season { get; set; }
    public int? Number { get; set; }
    /// <summary>full, trailer or bonus.</summary>
    public string? EpisodeType { get; set; }
    public bool Explicit { get; set; }
    /// <summary>Podcasting 2.0 chapters (a JSON file).</summary>
    public string? ChaptersUrl { get; set; }
    public string? TranscriptUrl { get; set; }
    public string? TranscriptType { get; set; }
    /// <summary>Seconds listened (resume point).</summary>
    public double Position { get; set; }
    public bool Played { get; set; }
    public DateTimeOffset? LastPlayed { get; set; }
    /// <summary>Arrived with the latest refresh and not opened yet.</summary>
    public bool IsNew { get; set; }
    /// <summary>The downloaded file (null when it streams).</summary>
    public string? File { get; set; }
    public DateTimeOffset? Downloaded { get; set; }
    public DateTimeOffset Fetched { get; set; }
}

/// <summary>One chapter: where it starts, its title and (optionally) a picture and a link.</summary>
public sealed record Chapter(double Start, string Title, string? Image = null, string? Url = null, double? End = null);
