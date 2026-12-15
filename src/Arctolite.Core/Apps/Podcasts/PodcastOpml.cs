using Arctolite.Core.Apps.News;

namespace Arctolite.Core.Apps.Podcasts;

/// <summary>
/// Moving subscriptions in and out: OPML (the file Apple Podcasts, Pocket Casts, Overcast, Podbean and AntennaPod
/// export) through Arctolite News' <see cref="Opml"/> reader and writer, and feed addresses pasted as text.
/// </summary>
public static class PodcastOpml
{
    public static string Export(IEnumerable<Podcast> shows) =>
        Opml.Write(shows.Select(p => new OpmlFeed(p.FeedUrl, p.Title, p.Link, null)), "Arctolite Podcasts subscriptions");

    /// <summary>The feeds in an OPML file, or the addresses in pasted text; already-followed ones are left out.</summary>
    public static List<OpmlFeed> Import(string text, IEnumerable<string> existingFeeds)
    {
        var have = new HashSet<string>(existingFeeds.Select(Key), StringComparer.OrdinalIgnoreCase);
        List<OpmlFeed> found;
        if (text.Contains("<opml", StringComparison.OrdinalIgnoreCase)) found = Opml.Parse(text);
        else found = Opml.UrlsInText(text).Select(u => new OpmlFeed(u, null, null, null)).ToList();
        return found.Where(f => have.Add(Key(f.Url))).ToList();
    }

    /// <summary>A comparison key for a feed address (scheme, "www." and a trailing slash ignored).</summary>
    public static string Key(string url)
    {
        var u = url.Trim();
        if (u.StartsWith("feed://", StringComparison.OrdinalIgnoreCase)) u = "http://" + u[7..];
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri)) return u.ToLowerInvariant();
        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        return (host + uri.PathAndQuery.TrimEnd('/')).ToLowerInvariant();
    }

    /// <summary>A feed address typed by hand: adds https:// and turns feed:// and podcast:// into http(s).</summary>
    public static string? NormaliseTyped(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return null;
        foreach (var scheme in new[] { "feed://", "podcast://", "pcast://", "itpc://" })
            if (t.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) { t = "https://" + t[scheme.Length..]; break; }
        if (t.StartsWith("feed:", StringComparison.OrdinalIgnoreCase)) t = t[5..];
        if (!t.Contains("://")) t = "https://" + t;
        return Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host.Contains('.') ? u.AbsoluteUri : null;
    }
}
