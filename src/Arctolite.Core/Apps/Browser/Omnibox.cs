using System.Text.Json;
using Arctolite.Core.Settings;

namespace Arctolite.Core.Apps.Browser;

/// <summary>What an address-bar suggestion is.</summary>
public enum OmniKind { Search, Url, History, Bookmark, OpenTab, Suggestion, Keyword }

/// <summary>Something the address bar could suggest: a page from history or bookmarks, or an open tab.</summary>
/// <param name="TabKey">An open tab's key (for "Switch to tab"); null for history and bookmarks.</param>
public sealed record OmniCandidate(string Title, string Url, int Visits, DateTime LastVisit, bool Bookmarked, string? TabKey = null);

/// <summary>One suggestion row, best first.</summary>
public sealed record OmniMatch(OmniKind Kind, string Title, string Url, double Score, string? TabKey = null);

/// <summary>A search shortcut typed before the words ("yt cats", "w Paris").</summary>
public sealed record SearchKeyword(string Keyword, string Name, string Template);

/// <summary>
/// Arctolite Browser's address bar ("omnibox") logic, Chrome's way: what the text is (address, search, keyword
/// search), which pages from history, bookmarks and open tabs match and in which order (match quality × frecency),
/// inline autocomplete, and the search engines' suggestion URLs and replies. Pure, so it's tested without WPF.
/// </summary>
public static class Omnibox
{
    /// <summary>Built-in search shortcuts: type the keyword, a space, then the words.</summary>
    public static readonly IReadOnlyList<SearchKeyword> Keywords = new SearchKeyword[]
    {
        new("g", "Google", "https://www.google.com/search?q={q}"),
        new("b", "Bing", "https://www.bing.com/search?q={q}"),
        new("ddg", "DuckDuckGo", "https://duckduckgo.com/?q={q}"),
        new("brave", "Brave Search", "https://search.brave.com/search?q={q}"),
        new("yt", "YouTube", "https://www.youtube.com/results?search_query={q}"),
        new("w", "Wikipedia", "https://en.wikipedia.org/wiki/Special:Search?search={q}"),
        new("gh", "GitHub", "https://github.com/search?q={q}"),
        new("maps", "OpenStreetMap", "https://www.openstreetmap.org/search?query={q}"),
        new("img", "Google Images", "https://www.google.com/search?tbm=isch&q={q}"),
        new("news", "Google News", "https://news.google.com/search?q={q}"),
    };

    public static string EngineName(SearchEngine e) => e switch
    {
        SearchEngine.Bing => "Bing",
        SearchEngine.DuckDuckGo => "DuckDuckGo",
        SearchEngine.Brave => "Brave Search",
        _ => "Google",
    };

    /// <summary>The engine's results page for these words.</summary>
    public static string SearchUrl(SearchEngine e, string q) => e switch
    {
        SearchEngine.Bing => "https://www.bing.com/search?q=",
        SearchEngine.DuckDuckGo => "https://duckduckgo.com/?q=",
        SearchEngine.Brave => "https://search.brave.com/search?q=",
        _ => "https://www.google.com/search?q=",
    } + Uri.EscapeDataString(q);

    /// <summary>The engine's free suggestion endpoint (only used when the user turned search suggestions on).</summary>
    public static string SuggestUrl(SearchEngine e, string q)
    {
        var x = Uri.EscapeDataString(q);
        return e switch
        {
            SearchEngine.Bing => "https://api.bing.com/qsonhs.aspx?type=cb&q=" + x,
            SearchEngine.DuckDuckGo => "https://duckduckgo.com/ac/?type=list&q=" + x,
            SearchEngine.Brave => "https://search.brave.com/api/suggest?q=" + x,
            _ => "https://suggestqueries.google.com/complete/search?client=firefox&q=" + x,
        };
    }

    /// <summary>
    /// Reads a suggestion reply: the OpenSearch array (["q", ["a", "b"]]) Google, DuckDuckGo and Brave send, or Bing's
    /// {"AS":{"Results":[{"Suggests":[{"Txt":…}]}]}}. Anything else gives no suggestions.
    /// </summary>
    public static List<string> ParseSuggestions(string json, int max = 6)
    {
        var list = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind == JsonValueKind.Array && r.GetArrayLength() >= 2 && r[1].ValueKind == JsonValueKind.Array)
            {
                foreach (var s in r[1].EnumerateArray()) if (s.ValueKind == JsonValueKind.String) list.Add(s.GetString()!);
            }
            else if (r.ValueKind == JsonValueKind.Object && r.TryGetProperty("AS", out var a) && a.TryGetProperty("Results", out var res) && res.ValueKind == JsonValueKind.Array)
            {
                foreach (var g in res.EnumerateArray())
                    if (g.TryGetProperty("Suggests", out var sg) && sg.ValueKind == JsonValueKind.Array)
                        foreach (var s in sg.EnumerateArray())
                            if (s.TryGetProperty("Txt", out var t) && t.ValueKind == JsonValueKind.String) list.Add(t.GetString()!);
            }
        }
        catch (JsonException) { }
        return list.Select(s => s.Trim()).Where(s => s.Length is > 0 and <= 200).Distinct(StringComparer.OrdinalIgnoreCase).Take(max).ToList();
    }

    /// <summary>True when the text is an address rather than words to search for.</summary>
    public static bool LooksLikeUrl(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return false;
        if (Uri.TryCreate(text, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "file" or "edge" or "about" or "view-source" or "chrome-extension") return true;
        if (text.Contains(' ')) return false;
        if (text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        // 192.168.1.1 or 10.0.0.2:8080
        var hostPart = text.Split('/', '?', '#')[0];
        if (System.Net.IPAddress.TryParse(hostPart.Split(':')[0], out _) && hostPart.Count(c => c == '.') == 3) return true;
        int dot = hostPart.LastIndexOf('.');
        if (dot <= 0 || dot == hostPart.Length - 1) return false;
        var tld = hostPart[(dot + 1)..].Split(':')[0];
        return tld.Length >= 2 && tld.All(char.IsLetter);
    }

    /// <summary>The address to open for typed text: a URL as is, "example.com" with https, else null (search it).</summary>
    public static string? ToUrl(string text)
    {
        text = text.Trim();
        if (!LooksLikeUrl(text)) return null;
        if (Uri.TryCreate(text, UriKind.Absolute, out var u) && u.Scheme.Length > 1 && (text.Contains("://") || u.Scheme is "about" or "view-source" or "edge")) return text;
        bool local = text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || System.Net.IPAddress.TryParse(text.Split('/', ':')[0], out _);
        return (local ? "http://" : "https://") + text;
    }

    /// <summary>"yt cats" → YouTube's results for cats (and the shortcut used); null when the first word isn't a keyword.</summary>
    public static (string url, SearchKeyword keyword)? ResolveKeyword(string text, IEnumerable<SearchKeyword>? keywords = null)
    {
        text = text.TrimStart();
        int sp = text.IndexOf(' ');
        if (sp <= 0) return null;
        var word = text[..sp];
        var rest = text[(sp + 1)..].Trim();
        if (rest.Length == 0) return null;
        var k = (keywords ?? Keywords).FirstOrDefault(x => x.Keyword.Equals(word, StringComparison.OrdinalIgnoreCase));
        return k is null ? null : (k.Template.Replace("{q}", Uri.EscapeDataString(rest)), k);
    }

    /// <summary>What a typed line opens: a keyword search, an address, or the default engine's search.</summary>
    public static string Resolve(string text, SearchEngine engine, IEnumerable<SearchKeyword>? keywords = null)
    {
        text = text.Trim();
        if (ResolveKeyword(text, keywords) is { } k) return k.url;
        return ToUrl(text) ?? SearchUrl(engine, text);
    }

    /// <summary>"https://www.example.com/a" → "example.com/a" (how addresses are compared and completed).</summary>
    public static string Strip(string url)
    {
        var s = url.Trim();
        int i = s.IndexOf("://", StringComparison.Ordinal);
        if (i > 0 && i < 12) s = s[(i + 3)..];
        if (s.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) s = s[4..];
        return s;
    }

    /// <summary>
    /// History, bookmarks and open tabs that match, best first. A match at the start of the site's name beats one at the
    /// start of a word in the title, which beats one anywhere; frequent and recent pages, bookmarks and open tabs rise.
    /// Every typed word has to match (title or address).
    /// </summary>
    public static List<OmniMatch> Rank(string input, IEnumerable<OmniCandidate> candidates, DateTime now, int max = 8)
    {
        var text = input.Trim();
        if (text.Length == 0) return new();
        var words = text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var best = new Dictionary<string, OmniMatch>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in candidates)
        {
            if (string.IsNullOrEmpty(c.Url)) continue;
            double s = MatchScore(words, text.ToLowerInvariant(), c);
            if (s <= 0) continue;
            double days = Math.Max(0, (now - c.LastVisit).TotalDays);
            double recency = c.LastVisit == default ? 0.4 : days < 1 ? 1 : days < 7 ? 0.85 : days < 30 ? 0.65 : days < 90 ? 0.5 : 0.35;
            double freq = 1 + Math.Log2(1 + Math.Max(0, c.Visits)) * 0.35;
            double score = s * freq * (0.6 + recency * 0.4);
            if (c.Bookmarked) score += 0.35;
            if (c.TabKey is not null) score += 0.25;
            var kind = c.TabKey is not null ? OmniKind.OpenTab : c.Bookmarked ? OmniKind.Bookmark : OmniKind.History;
            var key = (kind == OmniKind.OpenTab ? "tab:" : "") + Strip(c.Url).TrimEnd('/');
            var m = new OmniMatch(kind, c.Title, c.Url, score, c.TabKey);
            if (!best.TryGetValue(key, out var old) || old.Score < score) best[key] = m;
        }
        return best.Values.OrderByDescending(m => m.Score).ThenBy(m => m.Url.Length).Take(max).ToList();
    }

    static double MatchScore(string[] words, string whole, OmniCandidate c)
    {
        var url = Strip(c.Url).ToLowerInvariant();
        var title = (c.Title ?? "").ToLowerInvariant();
        double total = 0;
        if (url.StartsWith(whole, StringComparison.Ordinal)) total += 3; // "git" → github.com
        foreach (var w in words)
        {
            double s = 0;
            if (url.StartsWith(w, StringComparison.Ordinal)) s = 2;
            else if (WordStart(url, w)) s = 1.2;
            else if (WordStart(title, w)) s = 1;
            else if (url.Contains(w, StringComparison.Ordinal) || title.Contains(w, StringComparison.Ordinal)) s = 0.4;
            if (s == 0) return 0; // every word must match
            total += s;
        }
        return total;
    }

    static bool WordStart(string hay, string w)
    {
        for (int i = hay.IndexOf(w, StringComparison.Ordinal); i >= 0; i = hay.IndexOf(w, i + 1, StringComparison.Ordinal))
            if (i == 0 || !char.IsLetterOrDigit(hay[i - 1])) return true;
        return false;
    }

    /// <summary>
    /// Inline autocomplete: the text to show with the untyped part selected, or null. Only when the typed text (no spaces)
    /// is the start of the best page's address — completed to its site ("git" → "github.com/") or, past the site, to its
    /// address — and that page is a bookmark, an open tab or visited at least twice. Never while deleting.
    /// </summary>
    public static string? InlineCompletion(string typed, OmniMatch? top, bool deleting = false)
    {
        if (deleting || top is null || typed.Length == 0 || typed.Contains(' ')) return null;
        if (top.Kind is not (OmniKind.History or OmniKind.Bookmark or OmniKind.OpenTab)) return null;
        var full = Strip(top.Url);
        var typedStripped = Strip(typed);
        if (typedStripped.Length == 0 || !full.StartsWith(typedStripped, StringComparison.OrdinalIgnoreCase)) return null;
        int slash = full.IndexOf('/');
        var host = slash < 0 ? full + "/" : full[..(slash + 1)];
        var target = typedStripped.Length < host.Length ? host : full;
        if (target.Length <= typedStripped.Length) return null;
        // Keep what was typed (case, "www." or a scheme), add the rest.
        return typed + target[typedStripped.Length..];
    }

    /// <summary>Paste and go: what the clipboard text would open (null for empty or multi-line junk).</summary>
    public static string? PasteAndGo(string? clip, SearchEngine engine)
    {
        if (string.IsNullOrWhiteSpace(clip)) return null;
        var t = clip.Trim().Replace("\r", " ").Replace("\n", " ");
        if (t.Length > 2000) return null;
        return Resolve(t, engine);
    }
}
