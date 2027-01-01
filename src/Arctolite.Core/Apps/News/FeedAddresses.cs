using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Arctolite.Core.Apps.News;

/// <summary>
/// Addresses people know (a YouTube channel, a subreddit, someone on Mastodon or Bluesky, a GitHub project) turned into
/// the address of their feed. Nothing is asked for online here.
/// </summary>
public static partial class FeedAddresses
{
    [GeneratedRegex(@"^@([\w.-]+)@([\w-]+(?:\.[\w-]+)+)$")] private static partial Regex Fediverse();
    [GeneratedRegex(@"^@[\w.\-]{2,}$")] private static partial Regex Handle();
    [GeneratedRegex(@"""(?:channelId|externalId)""\s*:\s*""(UC[\w-]{22})""")] private static partial Regex ChannelId();

    /// <summary>What was typed is an address (or a name like @someone), not words to search for.</summary>
    public static bool IsAddress(string input)
    {
        input = input.Trim();
        if (input.Contains("://") || input.StartsWith("feed:", StringComparison.OrdinalIgnoreCase)) return true;
        if (input.Length == 0 || input.Any(char.IsWhiteSpace)) return false;
        if (input.StartsWith('@')) return Fediverse().IsMatch(input) || Handle().IsMatch(input);
        int dot = input.IndexOf('.');
        return dot > 0 && dot < input.Length - 1 || input.StartsWith("localhost", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The address to ask instead of the one typed (the same when nothing better is known).</summary>
    public static string Resolve(string input)
    {
        input = input.Trim();
        if (Fediverse().Match(input) is { Success: true } f) return $"https://{f.Groups[2].Value}/@{f.Groups[1].Value}.rss";
        if (Handle().IsMatch(input)) return "https://www.youtube.com/" + input;
        var url = Opml.Normalize(input);
        if (!url.Contains("://")) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return url;
        var host = u.Host.ToLowerInvariant();
        foreach (var www in new[] { "www.", "m.", "old.", "new." }) if (host.StartsWith(www, StringComparison.Ordinal)) { host = host[www.Length..]; break; }
        var p = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        switch (host)
        {
            case "youtube.com":
                if (Query(u, "list") is { Length: > 10 } list && !list.StartsWith("RD", StringComparison.Ordinal)) return "https://www.youtube.com/feeds/videos.xml?playlist_id=" + list;
                if (p is ["channel", var id, ..] && id.StartsWith("UC", StringComparison.Ordinal)) return YouTubeChannel(id);
                // …/@someone/videos and the like: the channel's own page names its feed.
                if (p is [['@', ..] who, _, ..]) return "https://www.youtube.com/" + who;
                break;
            case "reddit.com" when p is ["r" or "user" or "u", var name, ..] && !u.AbsolutePath.EndsWith(".rss", StringComparison.OrdinalIgnoreCase) && !p.Contains("comments"):
                return $"https://www.reddit.com/{(p[0] == "u" ? "user" : p[0])}/{name}/.rss";
            case "bsky.app" when p is ["profile", var person]: return $"https://bsky.app/profile/{person}/rss";
            case "github.com" when p is [var owner, var repo] && owner is not ("orgs" or "topics" or "settings" or "features" or "sponsors") && !repo.EndsWith(".atom", StringComparison.Ordinal): return $"https://github.com/{owner}/{repo}/releases.atom";
            case "github.com" when p is [var owner2, var repo2, "releases" or "tags" or "commits"]: return $"https://github.com/{owner2}/{repo2}/{p[2]}.atom";
        }
        return url;
    }

    static string? Query(Uri u, string name) => u.Query.TrimStart('?').Split('&').Select(x => x.Split('=', 2)).FirstOrDefault(x => x.Length == 2 && x[0] == name)?[1];
    static string YouTubeChannel(string id) => "https://www.youtube.com/feeds/videos.xml?channel_id=" + id;
    static bool YouTube(Uri? u) => u is not null && (u.Host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>The feed of the channel a YouTube page is about (null: another site, or no channel on it).</summary>
    public static string? InYouTubePage(string html, Uri page) => YouTube(page) && ChannelId().Match(html) is { Success: true } m ? YouTubeChannel(m.Groups[1].Value) : null;

    /// <summary>YouTube keeps a video's words where other feeds don't look: gives them to the stories that have none.</summary>
    public static void AddVideoText(ParsedFeed feed, string xml, Uri? address)
    {
        if (!YouTube(address)) return;
        XDocument doc; try { doc = XDocument.Parse(xml.TrimStart('\uFEFF', ' ', '\n', '\r')); } catch (System.Xml.XmlException) { return; }
        XNamespace atom = "http://www.w3.org/2005/Atom", media = "http://search.yahoo.com/mrss/";
        var words = new Dictionary<string, string>();
        foreach (var e in doc.Descendants(atom + "entry")) if ((string?)e.Element(atom + "id") is { } id && e.Descendants(media + "description").FirstOrDefault()?.Value is { Length: > 0 } t) words[id] = t;
        foreach (var i in feed.Items)
            if (string.IsNullOrEmpty(i.Content) && string.IsNullOrEmpty(i.Summary) && words.TryGetValue(i.Id, out var t)) i.Content = "<p>" + HtmlText.Escape(t.Trim()).Replace("\r", "").Replace("\n\n", "</p><p>").Replace("\n", "<br>") + "</p>";
    }

    /// <summary>The video a YouTube address shows (null: none).</summary>
    public static string? VideoId(string? link) => link is not null && Uri.TryCreate(link, UriKind.Absolute, out var u)
        ? u.Host.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase) ? u.AbsolutePath.Trim('/') : YouTube(u) ? Query(u, "v") ?? (u.AbsolutePath.StartsWith("/shorts/", StringComparison.Ordinal) ? u.AbsolutePath[8..] : null) : null : null;
}
