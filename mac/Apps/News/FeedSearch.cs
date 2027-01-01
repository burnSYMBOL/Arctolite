using Arctolite.Services;
using System.Text.Json;
using Arctolite.Core.Apps.News;

namespace Arctolite.UI.Apps.News;

/// <summary>A site that a search found. Feed: its feed's address when that's known, else the site is asked for it.</summary>
public sealed record FoundSite(string Name, string What, string Address, bool IsFeed);

/// <summary>
/// Finds sites by name or topic: first among the popular feeds that come with News, then (only when asked) in Wikidata,
/// Wikipedia's open list of things in the world, which knows the websites and feeds of papers, magazines, blogs and
/// podcasts. Free, no account, public domain (CC0). Only the words you search for are sent, only when you ask.
/// </summary>
static class FeedSearch
{
    /// <summary>Where Wikidata is (the checks have their own).</summary>
    internal static string At { get; set; } = "https://www.wikidata.org/w/api.php";
    static readonly Dictionary<string, List<FoundSite>> Known = new(StringComparer.CurrentCultureIgnoreCase); // asked once per session

    /// <summary>The popular feeds a search matches: every word in the name, the blurb or the topic.</summary>
    public static List<(PopularFeeds.Feed Feed, string Topic)> Here(string words)
    {
        var all = words.Split(' ', StringSplitOptions.RemoveEmptyEntries); if (all.Length == 0) return [];
        return PopularFeeds.All.SelectMany(c => c.Feeds.Select(f => (f, c.Name))).Where(x => all.All(w => (x.f.Name + " " + x.f.Blurb + " " + x.Name).Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderByDescending(x => x.f.Name.StartsWith(words, StringComparison.CurrentCultureIgnoreCase)).DistinctBy(x => x.f.Url).Take(12).ToList();
    }

    public static async Task<List<FoundSite>> Online(string words, CancellationToken ct = default)
    {
        words = words.Trim(); if (Known.TryGetValue(words, out var had)) return had;
        var q = Uri.EscapeDataString(words);
        var ids = new List<string>();
        using (var byName = await Ask($"action=wbsearchentities&format=json&language=en&uselang=en&limit=20&search={q}", ct)) if (byName.RootElement.TryGetProperty("search", out var hits)) ids.AddRange(hits.EnumerateArray().Select(x => x.GetProperty("id").GetString()!));
        // By words anywhere, only things with a feed: finds topics ("gardening") too. Often busy: then the names will do.
        try { using var byWord = await Ask($"action=query&list=search&format=json&srlimit=15&srsearch={q}%20haswbstatement%3AP1019", ct); if (byWord.RootElement.TryGetProperty("query", out var r) && r.TryGetProperty("search", out var more)) ids.AddRange(more.EnumerateArray().Select(x => x.GetProperty("title").GetString()!)); }
        catch (Exception e) when (e is HttpRequestException or JsonException or TimeoutException or OperationCanceledException && !ct.IsCancellationRequested) { Log.Info("Feed search: " + e.Message); }
        ids = ids.Where(i => i.Length > 1 && i[0] == 'Q' && i.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0).Distinct().Take(35).ToList();
        var found = new List<(FoundSite Site, int Score)>();
        if (ids.Count > 0)
        {
            using var things = await Ask($"action=wbgetentities&format=json&props=labels%7Cdescriptions%7Cclaims&languages=en%7Cmul&ids={string.Join("%7C", ids)}", ct);
            if (things.RootElement.TryGetProperty("entities", out var all))
                foreach (var id in ids)
                    if (all.TryGetProperty(id, out var e) && Read(e) is { } s) found.Add((s, (s.IsFeed ? 4 : 0) + (Reads(s.What) ? 3 : 0) + (s.Name.Contains(words, StringComparison.CurrentCultureIgnoreCase) ? 2 : 0) + (s.Name.Equals(words, StringComparison.CurrentCultureIgnoreCase) ? 3 : 0)));
        }
        var list = found.Where(f => f.Site.IsFeed || Reads(f.Site.What) || f.Score >= 5).OrderByDescending(f => f.Score).Select(f => f.Site).DistinctBy(s => s.Address.TrimEnd('/')).Take(15).ToList();
        return Known[words] = list;
    }

    /// <summary>Wikidata asks programs to say plainly what they are.</summary>
    static async Task<JsonDocument> Ask(string query, CancellationToken ct) => JsonDocument.Parse((await FeedClient.GetText(At + "?" + query, ct, "ArctoliteNews/1.2 (feed reader for macOS)")).text);

    /// <summary>Something one could follow: a paper, a blog, a podcast…</summary>
    static bool Reads(string what) => new[] { "news", "magazine", "website", "blog", "podcast", "journal", "newspaper", "broadcast", "publication", "periodical", "webcomic", "comic", "media", "online", "youtube", "agency", "radio", "television" }.Any(w => what.Contains(w, StringComparison.OrdinalIgnoreCase));

    static FoundSite? Read(JsonElement e)
    {
        string Words(string part) { if (e.TryGetProperty(part, out var p) && p.ValueKind == JsonValueKind.Object) foreach (var l in new[] { "en", "mul" }) if (p.TryGetProperty(l, out var v)) return v.GetProperty("value").GetString() ?? ""; return ""; }
        string? Claim(string prop)
        {
            if (!e.TryGetProperty("claims", out var c) || c.ValueKind != JsonValueKind.Object || !c.TryGetProperty(prop, out var all)) return null; string? best = null;
            foreach (var x in all.EnumerateArray())
            {
                var rank = x.TryGetProperty("rank", out var r) ? r.GetString() : null; if (rank == "deprecated" || x.TryGetProperty("qualifiers", out var q) && q.ValueKind == JsonValueKind.Object && q.TryGetProperty("P582", out _)) continue; // no longer so
                if (!x.TryGetProperty("mainsnak", out var m) || !m.TryGetProperty("datavalue", out var d) || d.GetProperty("value") is not { ValueKind: JsonValueKind.String } v || !Uri.TryCreate(v.GetString(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) continue;
                if (rank == "preferred") return u.AbsoluteUri; best ??= u.AbsoluteUri;
            }
            return best;
        }
        var name = Words("labels"); if (name.Length == 0) return null;
        return Claim("P1019") is { } feed ? new(name, Words("descriptions"), feed, true) : Claim("P856") is { } site ? new(name, Words("descriptions"), site, false) : null;
    }
}
