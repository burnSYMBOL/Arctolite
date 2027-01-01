using System.Globalization;
using System.Text.Json;

namespace Arctolite.Core.Apps.Podcasts;

/// <summary>A show found in Apple's podcast directory (search or top charts).</summary>
public sealed record DirectoryShow(long Id, string Title, string Author, string? FeedUrl, string? Artwork, string? Genre, int EpisodeCount = 0, string? PageUrl = null);

/// <summary>
/// Apple's public podcast directory, which needs no key: the iTunes Search API (search and lookup by id) and the
/// top-charts feed (Apple's marketing-tools RSS, with the older iTunes RSS feed as a fallback). The charts don't
/// carry feed addresses, so a chart show is looked up by id when you open it.
/// </summary>
public static class PodcastDirectory
{
    public static string SearchUrl(string term, string country = "US", int limit = 50) =>
        "https://itunes.apple.com/search?media=podcast&entity=podcast&limit=" + Math.Clamp(limit, 1, 200) +
        "&country=" + Uri.EscapeDataString(Country(country)) + "&term=" + Uri.EscapeDataString(term.Trim());

    public static string LookupUrl(long id) => "https://itunes.apple.com/lookup?entity=podcast&id=" + id.ToString(CultureInfo.InvariantCulture);

    public static string TopUrl(string country = "US", int count = 25) =>
        $"https://rss.applemarketingtools.com/api/v2/{Country(country).ToLowerInvariant()}/podcasts/top/{(count <= 10 ? 10 : count <= 25 ? 25 : 50)}/podcasts.json";

    /// <summary>The older iTunes RSS chart (same shows, different shape), used when the first one fails.</summary>
    /// <param name="genre">One of <see cref="Categories"/>; 0: all of them.</param>
    public static string LegacyTopUrl(string country = "US", int count = 25, int genre = 0) =>
        $"https://itunes.apple.com/{Country(country).ToLowerInvariant()}/rss/toppodcasts/limit={Math.Clamp(count, 1, 100)}{(genre > 0 ? "/genre=" + genre.ToString(CultureInfo.InvariantCulture) : "")}/json";

    /// <summary>Apple's podcast categories, which have a chart each.</summary>
    public static readonly IReadOnlyList<(int Id, string Name)> Categories =
    [
        (1303, "Comedy"), (1489, "News"), (1488, "True Crime"), (1324, "Society & Culture"), (1545, "Sports"), (1321, "Business"), (1304, "Education"), (1512, "Health & Fitness"), (1487, "History"), (1309, "TV & Film"),
        (1301, "Arts"), (1533, "Science"), (1318, "Technology"), (1483, "Fiction"), (1310, "Music"), (1305, "Kids & Family"), (1502, "Leisure"), (1314, "Religion & Spirituality"), (1511, "Government"),
    ];

    /// <summary>A two-letter country code (the region's, else US).</summary>
    public static string Country(string? c) => c is { Length: 2 } && c.All(char.IsAsciiLetter) ? c.ToUpperInvariant() : "US";

    /// <summary>Results of a search or lookup (only podcasts with a feed address).</summary>
    public static List<DirectoryShow> ParseSearch(string json)
    {
        var list = new List<DirectoryShow>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in results.EnumerateArray())
        {
            if (Str(r, "kind") is { } kind && kind != "podcast") continue;
            if (Str(r, "wrapperType") is { } wt && wt != "track") continue;
            var feed = Str(r, "feedUrl");
            if (string.IsNullOrWhiteSpace(feed)) continue;
            long id = r.TryGetProperty("collectionId", out var cid) && cid.TryGetInt64(out var v) ? v : 0;
            int count = r.TryGetProperty("trackCount", out var tc) && tc.TryGetInt32(out var n) ? n : 0;
            list.Add(new DirectoryShow(id, Str(r, "collectionName") ?? Str(r, "trackName") ?? "Podcast", Str(r, "artistName") ?? "", feed,
                Str(r, "artworkUrl600") ?? Str(r, "artworkUrl100"), Str(r, "primaryGenreName"), count, Str(r, "collectionViewUrl")));
        }
        return list;
    }

    /// <summary>Apple's marketing-tools chart (feed.results[]).</summary>
    public static List<DirectoryShow> ParseTop(string json)
    {
        var list = new List<DirectoryShow>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("feed", out var feed) || !feed.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in results.EnumerateArray())
        {
            if (!long.TryParse(Str(r, "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
            string? genre = null;
            if (r.TryGetProperty("genres", out var g) && g.ValueKind == JsonValueKind.Array)
                genre = g.EnumerateArray().Select(x => Str(x, "name")).FirstOrDefault(x => x is not null && x != "Podcasts");
            list.Add(new DirectoryShow(id, Str(r, "name") ?? "Podcast", Str(r, "artistName") ?? "", null, BiggerArt(Str(r, "artworkUrl100")), genre, 0, Str(r, "url")));
        }
        return list;
    }

    /// <summary>The older iTunes RSS chart (feed.entry[] with "label" values).</summary>
    public static List<DirectoryShow> ParseLegacyTop(string json)
    {
        var list = new List<DirectoryShow>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("feed", out var feed) || !feed.TryGetProperty("entry", out var entries)) return list;
        IEnumerable<JsonElement> items = entries.ValueKind == JsonValueKind.Array ? entries.EnumerateArray() : new[] { entries };
        foreach (var e in items)
        {
            string? Label(string name) => e.TryGetProperty(name, out var x) && x.ValueKind == JsonValueKind.Object ? Str(x, "label") : null;
            string? idText = e.TryGetProperty("id", out var idEl) && idEl.TryGetProperty("attributes", out var at) ? Str(at, "im:id") : null;
            if (!long.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
            string? art = null;
            if (e.TryGetProperty("im:image", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
                art = imgs.EnumerateArray().Select(x => Str(x, "label")).LastOrDefault(x => x is not null);
            string? genre = e.TryGetProperty("category", out var cat) && cat.TryGetProperty("attributes", out var ca) ? Str(ca, "label") : null;
            string? page = e.TryGetProperty("link", out var link) && link.ValueKind == JsonValueKind.Object && link.TryGetProperty("attributes", out var la) ? Str(la, "href") : null;
            list.Add(new DirectoryShow(id, Label("im:name") ?? "Podcast", Label("im:artist") ?? "", null, BiggerArt(art), genre, 0, page));
        }
        return list;
    }

    /// <summary>Apple's artwork addresses end in a size ("100x100bb.png"): ask for 600 px instead.</summary>
    public static string? BiggerArt(string? url, int px = 600)
    {
        if (string.IsNullOrEmpty(url)) return url;
        return System.Text.RegularExpressions.Regex.Replace(url, @"/\d{2,4}x\d{2,4}(bb|cc|sr)?\.(png|jpg|jpeg|webp)$", $"/{px}x{px}bb.jpg");
    }

    static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        } : null;
}
