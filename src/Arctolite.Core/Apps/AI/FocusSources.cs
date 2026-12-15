using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace Arctolite.Core.Apps.AI;

/// <summary>A result from a keyless API (OpenAlex, arXiv, Stack Exchange, Wikipedia): the hit, plus its text when the API gave it.</summary>
public sealed record FocusHit(SearchHit Hit, string? Text, string? Date);

/// <summary>
/// The focus modes' own sources — keyless public APIs, each asked once per question with an honest User-Agent and
/// its published limits respected (Stack Exchange's "backoff" is obeyed; nothing here gets past a login wall, a
/// bot check or a missing key: such a source is just skipped). Also the special page readers (YouTube transcripts,
/// Reddit threads, Stack Overflow questions, Wikipedia articles) and the picture searches (Wikimedia Commons,
/// Openverse). Parsing is separate from fetching so it can be tested with saved responses.
/// </summary>
public static partial class FocusSources
{
    /// <summary>The provider recorded on API results (not a search engine; never in the provider order).</summary>
    public const SearchProviderKind ApiProvider = (SearchProviderKind)100;
    public const string ApiUserAgent = "ArctoliteAI/2.2 (local desktop assistant; keyless)";

    /// <summary>Sites the Code focus searches.</summary>
    public static readonly string[] CodeSites = { "stackoverflow.com", "github.com", "developer.mozilla.org", "learn.microsoft.com", "docs.python.org" };

    /// <summary>The query sent to the search engines for a focus (null: the focus doesn't use them).</summary>
    public static string? ProviderQuery(string question, SearchFocus focus) => focus switch
    {
        SearchFocus.Web => question,
        SearchFocus.News => Regex.IsMatch(question, @"\bnews\b", RegexOptions.IgnoreCase) ? question : question + " news",
        SearchFocus.Reddit => question + " site:reddit.com",
        SearchFocus.YouTube => question + " site:youtube.com",
        SearchFocus.Code => question + " " + string.Join(" OR ", CodeSites.Select(s => "site:" + s)),
        _ => null,
    };

    /// <summary>Whether a hit belongs in the focus (results from elsewhere that an engine slipped in are dropped).</summary>
    public static bool FitsFocus(string url, SearchFocus focus) => focus switch
    {
        SearchFocus.Reddit => WebSearcher.OnSite(url, "reddit.com") && url.Contains("/comments/", StringComparison.Ordinal),
        SearchFocus.YouTube => YouTubeId(url) is not null,
        SearchFocus.Code => WebSearcher.OnAnySite(url, CodeSites),
        _ => true,
    };

    static HttpRequestMessage Get(string url, string purpose, string accept = "application/json")
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", ApiUserAgent);
        req.Headers.TryAddWithoutValidation("Accept", accept);
        return NetworkLogHandler.Tag(req, purpose);
    }

    static async Task<string?> GetStringAsync(HttpClient http, string url, string purpose, CancellationToken ct, string accept = "application/json", string? userAgent = null)
    {
        using var req = Get(url, purpose, accept);
        if (userAgent is not null) { req.Headers.Remove("User-Agent"); req.Headers.TryAddWithoutValidation("User-Agent", userAgent); }
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;
        return await PageReader.ReadTextAsync(resp, 4 * 1024 * 1024, ct).ConfigureAwait(false);
    }

    static string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static long Num(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    static SearchHit Hit(string title, string url, string snippet, int rank) => new(SearchParsers.Collapse(title), url, snippet, ApiProvider, rank);

    // ---------------------------------------------------------------- Academic: OpenAlex + arXiv

    public static string OpenAlexUrl(string q, int n, TimeRange time)
    {
        var url = $"https://api.openalex.org/works?search={Uri.EscapeDataString(q)}&per-page={n}&select=id,title,doi,publication_date,publication_year,abstract_inverted_index,primary_location,open_access";
        if (Since(time) is { } since) url += "&filter=from_publication_date:" + since.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return url;
    }

    /// <summary>OpenAlex works → hits (the abstract, rebuilt from its inverted index, is the snippet and the fallback text).</summary>
    public static List<FocusHit> ParseOpenAlex(string json)
    {
        var list = new List<FocusHit>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results)) return list;
        foreach (var w in results.EnumerateArray())
        {
            var title = Str(w, "title");
            if (title.Length == 0) continue;
            string url = Str(w, "doi");
            if (w.TryGetProperty("open_access", out var oa) && Str(oa, "oa_url") is { Length: > 0 } oaUrl && !oaUrl.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) url = oaUrl;
            if (url.Length == 0 && w.TryGetProperty("primary_location", out var loc) && loc.ValueKind == JsonValueKind.Object) url = Str(loc, "landing_page_url");
            if (url.Length == 0) url = Str(w, "id");
            if (!url.StartsWith("http", StringComparison.Ordinal)) continue;
            var abs = w.TryGetProperty("abstract_inverted_index", out var inv) ? Abstract(inv) : "";
            var date = Str(w, "publication_date");
            list.Add(new FocusHit(Hit(title, url, Clip(abs, 2000), list.Count + 1), abs.Length > 0 ? abs : null, date.Length > 0 ? date : null));
        }
        return list;
    }

    /// <summary>{"word": [positions…]} → the text in order.</summary>
    public static string Abstract(JsonElement inverted)
    {
        if (inverted.ValueKind != JsonValueKind.Object) return "";
        var words = new SortedDictionary<int, string>();
        foreach (var p in inverted.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Array)
                foreach (var pos in p.Value.EnumerateArray())
                    if (pos.TryGetInt32(out var i) && i >= 0 && i < 20_000) words[i] = p.Name;
        return string.Join(' ', words.Values);
    }

    public static string ArxivUrl(string q, int n)
    {
        var terms = AIText.Keywords(q, 6);
        var query = terms.Count == 0 ? "all:" + Uri.EscapeDataString(q) : string.Join("+AND+", terms.Select(t => "all:" + Uri.EscapeDataString(t)));
        return $"https://export.arxiv.org/api/query?search_query={query}&start=0&max_results={n}&sortBy=relevance";
    }

    const string Atom = "http://www.w3.org/2005/Atom";

    /// <summary>arXiv's Atom feed → hits (abstract page links; the summary is the text).</summary>
    public static List<FocusHit> ParseArxiv(string xml)
    {
        var list = new List<FocusHit>();
        using var r = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        string? title = null, summary = null, link = null, date = null;
        bool inEntry = false;
        while (r.Read())
        {
            if (r.NodeType == XmlNodeType.Element && r.NamespaceURI == Atom)
            {
                switch (r.LocalName)
                {
                    case "entry": inEntry = true; title = summary = link = date = null; break;
                    case "title" when inEntry: title = SearchParsers.Collapse(r.ReadElementContentAsString()); continue;
                    case "summary" when inEntry: summary = SearchParsers.Collapse(r.ReadElementContentAsString()); continue;
                    case "published" when inEntry: date = ContentExtractor.NormalizeDate(r.ReadElementContentAsString()); continue;
                    case "id" when inEntry: link ??= r.ReadElementContentAsString().Trim(); continue;
                    case "link" when inEntry && r.GetAttribute("rel") == "alternate": link = r.GetAttribute("href"); break;
                }
            }
            else if (r.NodeType == XmlNodeType.EndElement && r.LocalName == "entry" && r.NamespaceURI == Atom)
            {
                inEntry = false;
                if (title is { Length: > 0 } && link is not null && link.StartsWith("http", StringComparison.Ordinal))
                {
                    link = link.Replace("http://arxiv.org", "https://arxiv.org");
                    list.Add(new FocusHit(Hit(title, link, Clip(summary ?? "", 2000), list.Count + 1), summary, date));
                }
            }
        }
        return list;
    }

    /// <summary>OpenAlex and arXiv together (alternating, so both kinds show up), without duplicates.</summary>
    public static async Task<List<FocusHit>> AcademicAsync(HttpClient http, string q, int n, TimeRange time, CancellationToken ct)
    {
        var openAlex = Safe(async () => ParseOpenAlex(await GetStringAsync(http, OpenAlexUrl(q, n, time), "search", ct).ConfigureAwait(false) ?? "{}"));
        var arxiv = Safe(async () => ParseArxiv(await GetStringAsync(http, ArxivUrl(q, n), "search", ct, "application/atom+xml").ConfigureAwait(false) ?? "<feed xmlns='http://www.w3.org/2005/Atom'/>"));
        var a = await openAlex.ConfigureAwait(false);
        var b = await arxiv.ConfigureAwait(false);
        if (Since(time) is { } since) b = b.Where(h => h.Date is null || string.CompareOrdinal(h.Date, since.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) >= 0).ToList();
        var merged = new List<FocusHit>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; merged.Count < n && (i < a.Count || i < b.Count); i++)
            foreach (var h in new[] { i < a.Count ? a[i] : null, i < b.Count ? b[i] : null })
                if (h is not null && merged.Count < n && seen.Add(SearchParsers.Collapse(h.Hit.Title).ToLowerInvariant()))
                    merged.Add(h with { Hit = h.Hit with { Rank = merged.Count + 1 } });
        return merged;
    }

    static async Task<List<FocusHit>> Safe(Func<Task<List<FocusHit>>> f)
    {
        try { return await f().ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or XmlException or IOException or TaskCanceledException or InvalidOperationException) { return new(); }
    }

    // ---------------------------------------------------------------- Code: Stack Exchange

    static DateTimeOffset _seBackoffUntil;

    /// <summary>The credit Stack Exchange's licence asks for, shown with the source.</summary>
    public const string StackExchangeCredit = "Stack Exchange, CC BY-SA";

    /// <summary>Whether the address is a Stack Exchange network site (Stack Overflow, Super User, *.stackexchange.com…).</summary>
    public static bool IsStackExchange(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && PageReader.SiteOf(u.AbsoluteUri).ToLowerInvariant() is var h
            && (h is "stackexchange.com" or "stackoverflow.com" or "superuser.com" or "serverfault.com" or "askubuntu.com" or "mathoverflow.net"
                || h.EndsWith(".stackexchange.com", StringComparison.Ordinal) || h.EndsWith(".stackoverflow.com", StringComparison.Ordinal));

    /// <summary>A source's snippet with the Stack Exchange credit in front when the source is one of its sites (other sources unchanged).</summary>
    public static string? WithCredit(string url, string? snippet) =>
        !IsStackExchange(url) || snippet?.StartsWith(StackExchangeCredit, StringComparison.Ordinal) == true ? snippet
        : string.IsNullOrWhiteSpace(snippet) ? StackExchangeCredit : StackExchangeCredit + " · " + snippet;

    static readonly HashSet<string> LanguageTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "python", "c#", "javascript", "typescript", "java", "c++", "rust", "go", "golang", "php", "ruby", "kotlin", "swift", "sql", "bash", "powershell", "css", "html", "wpf", ".net", "dotnet", "react", "linq",
    };

    /// <summary>The question's key words (a programming language among them becomes a tag); answered questions only.</summary>
    public static string StackExchangeSearchUrl(string q, int n)
    {
        var words = AIText.Keywords(q, 10);
        var tag = Regex.Matches(q, @"[\w#+.]+").Select(m => m.Value.ToLowerInvariant()).FirstOrDefault(LanguageTags.Contains);
        if (tag == "golang") tag = "go";
        if (tag is "dotnet") tag = ".net";
        var rest = words.Where(w => !string.Equals(w, tag, StringComparison.OrdinalIgnoreCase) && !(tag == "c#" && w == "c")).ToList();
        var query = rest.Count > 0 ? string.Join(' ', rest) : q;
        return $"https://api.stackexchange.com/2.3/search/advanced?order=desc&sort=relevance&q={Uri.EscapeDataString(query)}{(tag is null ? "" : "&tagged=" + Uri.EscapeDataString(tag))}&answers=1&site=stackoverflow&pagesize={n}&filter=withbody";
    }

    public static string StackExchangeAnswersUrl(IEnumerable<long> ids) =>
        $"https://api.stackexchange.com/2.3/questions/{string.Join(';', ids)}/answers?order=desc&sort=votes&site=stackoverflow&pagesize=30&filter=withbody";

    /// <summary>Questions → (id, hit, question text); remembers the API's "backoff" (seconds) so the next call waits.</summary>
    public static List<(long Id, FocusHit Hit)> ParseStackQuestions(string json)
    {
        var list = new List<(long, FocusHit)>();
        using var doc = JsonDocument.Parse(json);
        NoteBackoff(doc.RootElement);
        if (!doc.RootElement.TryGetProperty("items", out var items)) return list;
        foreach (var q in items.EnumerateArray())
        {
            var link = Str(q, "link");
            var title = WebUtility.HtmlDecode(Str(q, "title"));
            if (link.Length == 0 || title.Length == 0) continue;
            var body = ContentExtractor.PlainText(Str(q, "body"));
            var date = Num(q, "creation_date") is > 0 and var t ? DateTimeOffset.FromUnixTimeSeconds(t).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
            var text = $"Question ({Num(q, "score")} votes): {title}\n{body}";
            list.Add((Num(q, "question_id"), new FocusHit(Hit(title, link, Clip(SearchParsers.Collapse(body), 300), list.Count + 1), text, date)));
        }
        return list;
    }

    /// <summary>Answers → question id → the best answer's text (accepted first, then by votes).</summary>
    public static Dictionary<long, string> ParseStackAnswers(string json)
    {
        var map = new Dictionary<long, (bool Accepted, long Score, string Text)>();
        using var doc = JsonDocument.Parse(json);
        NoteBackoff(doc.RootElement);
        if (doc.RootElement.TryGetProperty("items", out var items))
            foreach (var a in items.EnumerateArray())
            {
                long qid = Num(a, "question_id");
                bool accepted = a.TryGetProperty("is_accepted", out var acc) && acc.ValueKind == JsonValueKind.True;
                long score = Num(a, "score");
                if (map.TryGetValue(qid, out var cur) && (cur.Accepted && !accepted || cur.Accepted == accepted && cur.Score >= score)) continue;
                map[qid] = (accepted, score, ContentExtractor.PlainText(Str(a, "body")));
            }
        return map.ToDictionary(kv => kv.Key, kv => $"{(kv.Value.Accepted ? "Accepted answer" : "Top answer")} ({kv.Value.Score} votes):\n{kv.Value.Text}");
    }

    static void NoteBackoff(JsonElement root)
    {
        if (Num(root, "backoff") is > 0 and var secs) _seBackoffUntil = DateTimeOffset.UtcNow.AddSeconds(Math.Min(secs, 3600));
        if (Num(root, "quota_remaining") is var left && root.TryGetProperty("quota_remaining", out _) && left <= 5) _seBackoffUntil = DateTimeOffset.UtcNow.AddHours(1);
    }

    /// <summary>Stack Overflow questions with their best answers, in two calls (or none while the API asked us to back off).</summary>
    public static async Task<List<FocusHit>> StackOverflowAsync(HttpClient http, string q, int n, CancellationToken ct)
    {
        if (DateTimeOffset.UtcNow < _seBackoffUntil) return new();
        try
        {
            var json = await GetStringAsync(http, StackExchangeSearchUrl(q, n), "search", ct).ConfigureAwait(false);
            if (json is null) return new();
            var questions = ParseStackQuestions(json);
            if (questions.Count == 0 || DateTimeOffset.UtcNow < _seBackoffUntil) return questions.Select(x => x.Hit).ToList();
            var answers = ParseStackAnswers(await GetStringAsync(http, StackExchangeAnswersUrl(questions.Select(x => x.Id)), "search", ct).ConfigureAwait(false) ?? "{}");
            return questions.Select(x => answers.TryGetValue(x.Id, out var a) ? x.Hit with { Text = x.Hit.Text + "\n\n" + a } : x.Hit).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or TaskCanceledException) { return new(); }
    }

    [GeneratedRegex(@"stackoverflow\.com/(?:questions|q)/(\d+)")] private static partial Regex StackIdRx();

    // ---------------------------------------------------------------- Wikipedia

    public static string WikiLanguage(string region) => region.Split('-') is { Length: > 1 } p && p[1].Length is 2 or 3 && p[1].All(char.IsLetter) ? p[1] : "en";

    public static string WikipediaSearchUrl(string q, int n, string lang) =>
        $"https://{lang}.wikipedia.org/w/api.php?action=query&list=search&srsearch={Uri.EscapeDataString(q)}&srlimit={n}&srprop=snippet|timestamp&format=json&formatversion=2";

    public static List<FocusHit> ParseWikipediaSearch(string json, string lang)
    {
        var list = new List<FocusHit>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("search", out var items)) return list;
        foreach (var s in items.EnumerateArray())
        {
            var title = Str(s, "title");
            if (title.Length == 0) continue;
            var url = $"https://{lang}.wikipedia.org/wiki/{Uri.EscapeDataString(title.Replace(' ', '_')).Replace("%2F", "/")}";
            var snippet = SearchParsers.Collapse(WebUtility.HtmlDecode(Regex.Replace(Str(s, "snippet"), "<[^>]+>", "")));
            list.Add(new FocusHit(Hit(title + " — Wikipedia", url, snippet, list.Count + 1), null, ContentExtractor.NormalizeDate(Str(s, "timestamp"))));
        }
        return list;
    }

    public static async Task<List<FocusHit>> WikipediaAsync(HttpClient http, string q, int n, string lang, CancellationToken ct)
    {
        try { return ParseWikipediaSearch(await GetStringAsync(http, WikipediaSearchUrl(q, n, lang), "search", ct).ConfigureAwait(false) ?? "{}", lang); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or TaskCanceledException) { return new(); }
    }

    public static string WikipediaExtractUrl(string host, string title) =>
        $"https://{host}/w/api.php?action=query&prop=extracts&explaintext=1&exsectionformat=plain&redirects=1&titles={Uri.EscapeDataString(title)}&format=json&formatversion=2";

    /// <summary>The article's plain text from the extracts API (title, text).</summary>
    public static (string Title, string Text)? ParseWikipediaExtract(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("pages", out var pages)) return null;
        foreach (var p in pages.EnumerateArray())
        {
            var text = Str(p, "extract");
            if (text.Length > 0) return (Str(p, "title"), text);
        }
        return null;
    }

    // ---------------------------------------------------------------- Reddit

    /// <summary>"https://www.reddit.com/r/x/comments/abc/title/" → the thread's .json address on old.reddit.com (null if it isn't a thread).</summary>
    public static string? RedditJsonUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !WebSearcher.OnSite(url, "reddit.com")) return null;
        var m = Regex.Match(u.AbsolutePath, @"^(/r/[^/]+/comments/[a-z0-9]+)(/[^/]*)?", RegexOptions.IgnoreCase);
        return m.Success ? $"https://old.reddit.com{m.Groups[1].Value}/.json?limit=40&sort=top&raw_json=1" : null;
    }

    /// <summary>A thread's JSON → title, post and the top comments (by score) as text.</summary>
    public static PageContent? ParseRedditThread(string url, string json, int maxComments = 8)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() < 1) return null;
        var post = doc.RootElement[0].GetProperty("data").GetProperty("children")[0].GetProperty("data");
        var title = Str(post, "title");
        var sub = Str(post, "subreddit_name_prefixed");
        var sb = new StringBuilder();
        sb.Append(title).Append('\n');
        if (Str(post, "selftext") is { Length: > 0 } self) sb.Append(self.Trim()).Append('\n');
        else if (Str(post, "url") is { Length: > 0 } link && !link.Contains("reddit.com", StringComparison.Ordinal)) sb.Append("Link: ").Append(link).Append('\n');
        var comments = new List<(long Score, string Author, string Body)>();
        if (doc.RootElement.GetArrayLength() > 1)
            foreach (var c in doc.RootElement[1].GetProperty("data").GetProperty("children").EnumerateArray())
            {
                if (Str(c, "kind") != "t1") continue;
                var d = c.GetProperty("data");
                var body = Str(d, "body");
                if (body.Length == 0 || body is "[deleted]" or "[removed]" || Str(d, "distinguished") == "moderator" && Num(d, "stickied") != 0) continue;
                comments.Add((Num(d, "score"), Str(d, "author"), body.Trim()));
            }
        foreach (var c in comments.OrderByDescending(c => c.Score).Take(maxComments))
            sb.Append("\nComment (").Append(c.Score).Append(" points): ").Append(c.Body).Append('\n');
        var created = Num(post, "created_utc");
        var date = created > 0 ? DateTimeOffset.FromUnixTimeSeconds(created).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
        return new PageContent(url, title, sub.Length > 0 ? sub : "reddit.com", date, AIText.Tidy(sb.ToString()), "reddit", false);
    }

    // ---------------------------------------------------------------- YouTube

    [GeneratedRegex(@"^(?:www\.|m\.|music\.)?youtube\.com$|^youtu\.be$", RegexOptions.IgnoreCase)] private static partial Regex YouTubeHostRx();

    /// <summary>The video id of a watch, shorts or youtu.be address (null for channels, playlists…).</summary>
    public static string? YouTubeId(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !YouTubeHostRx().IsMatch(u.Host)) return null;
        string? id = null;
        if (u.Host.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase)) id = u.AbsolutePath.Trim('/');
        else if (u.AbsolutePath == "/watch") id = System.Web.HttpUtility.ParseQueryString(u.Query)["v"];
        else if (Regex.Match(u.AbsolutePath, @"^/(?:shorts|embed|live)/([\w-]{11})") is { Success: true } m) id = m.Groups[1].Value;
        return id is not null && Regex.IsMatch(id, @"^[\w-]{11}$") ? id : null;
    }

    /// <summary>The JSON object assigned to <c>ytInitialPlayerResponse</c> in a watch page (braces matched, strings respected).</summary>
    public static string? PlayerResponseJson(string html)
    {
        int i = html.IndexOf("ytInitialPlayerResponse", StringComparison.Ordinal);
        while (i >= 0)
        {
            int start = html.IndexOf('{', i);
            int eq = html.IndexOf('=', i);
            if (start > 0 && eq > 0 && eq < start && start - eq < 4)
            {
                int depth = 0;
                bool inStr = false;
                for (int j = start; j < html.Length; j++)
                {
                    char c = html[j];
                    if (inStr)
                    {
                        if (c == '\\') j++;
                        else if (c == '"') inStr = false;
                        continue;
                    }
                    if (c == '"') inStr = true;
                    else if (c == '{') depth++;
                    else if (c == '}' && --depth == 0) return html[start..(j + 1)];
                }
                return null;
            }
            i = html.IndexOf("ytInitialPlayerResponse", i + 10, StringComparison.Ordinal);
        }
        return null;
    }

    public sealed record VideoInfo(string Title, string Channel, string Description, string? Date, string? CaptionUrl);

    public static VideoInfo? ParseWatchPage(string html)
    {
        var json = PlayerResponseJson(html);
        if (json is null) return null;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("videoDetails", out var details)) return null;
        string? date = null;
        if (root.TryGetProperty("microformat", out var mf) && mf.TryGetProperty("playerMicroformatRenderer", out var pm))
            date = ContentExtractor.NormalizeDate(Str(pm, "publishDate"));
        string? caption = null;
        if (root.TryGetProperty("captions", out var caps) && caps.TryGetProperty("playerCaptionsTracklistRenderer", out var tl) && tl.TryGetProperty("captionTracks", out var tracks))
        {
            // Prefer English, then a human-made track, then the first.
            var all = tracks.EnumerateArray().Select(t => (Url: Str(t, "baseUrl"), Lang: Str(t, "languageCode"), Asr: Str(t, "kind") == "asr")).Where(t => t.Url.StartsWith("https://", StringComparison.Ordinal)).ToList();
            var pick = all.OrderByDescending(t => t.Lang.StartsWith("en", StringComparison.Ordinal)).ThenBy(t => t.Asr).FirstOrDefault();
            caption = pick.Url;
        }
        return new VideoInfo(Str(details, "title"), Str(details, "author"), Str(details, "shortDescription"), date, caption);
    }

    /// <summary>A timedtext transcript (the &lt;text&gt; or srv3 &lt;p&gt; format) as plain text.</summary>
    public static string ParseTimedText(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return "";
        var sb = new StringBuilder();
        // Linear time: unclosed tags in a long response made the backtracking (.*?)</\1> form quadratic.
        foreach (Match m in Regex.Matches(xml, @"<text\b[^>]*>(.*?)</text>|<p\b[^>]*>(.*?)</p>", RegexOptions.Singleline | RegexOptions.NonBacktracking))
        {
            var t = WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, "<[^>]+>", ""));
            t = WebUtility.HtmlDecode(t).Replace('\n', ' ').Trim(); // double-encoded in the old format
            if (t.Length == 0) continue;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(t);
        }
        // Sentence-ish lines so passages split sensibly.
        return Regex.Replace(sb.ToString(), @"([.!?])\s+", "$1\n");
    }

    // ---------------------------------------------------------------- special page readers

    /// <summary>Whether <see cref="ReadSpecialAsync"/> has a route for this address.</summary>
    public static bool HasSpecialReader(string url) =>
        YouTubeId(url) is not null || RedditJsonUrl(url) is not null || StackIdRx().IsMatch(url)
        || (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.EndsWith(".wikipedia.org", StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.StartsWith("/wiki/", StringComparison.Ordinal));

    /// <summary>Whether reading the HTML is worth trying when the special route fails (not for script-only Reddit and YouTube pages).</summary>
    public static bool HtmlFallbackUseful(string url) => YouTubeId(url) is null && RedditJsonUrl(url) is null;

    /// <summary>
    /// Reads a page that has a better route than its HTML: a YouTube video (its transcript, else its description), a
    /// Reddit thread (old.reddit.com's JSON), a Stack Overflow question (the API) or a Wikipedia article (the
    /// extracts API). Null when the address isn't one of those — or when that route is closed (a login wall, an
    /// empty transcript without a description): the caller then reads the page normally or uses the snippet.
    /// </summary>
    public static async Task<PageContent?> ReadSpecialAsync(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            if (YouTubeId(url) is { } vid) return await ReadYouTubeAsync(http, url, vid, ct).ConfigureAwait(false);
            if (RedditJsonUrl(url) is { } rj)
            {
                using var req = Get(rj, "page");
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                // Reddit sends unauthenticated JSON to a login page now and then: that's a closed door, not something to work around.
                if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentType?.MediaType?.Contains("json") != true) return null;
                var json = await PageReader.ReadTextAsync(resp, 4 * 1024 * 1024, ct).ConfigureAwait(false);
                return ParseRedditThread(url, json);
            }
            if (StackIdRx().Match(url) is { Success: true } so && DateTimeOffset.UtcNow >= _seBackoffUntil)
            {
                long id = long.Parse(so.Groups[1].Value, CultureInfo.InvariantCulture);
                var qj = await GetStringAsync(http, $"https://api.stackexchange.com/2.3/questions/{id}?site=stackoverflow&filter=withbody", "page", ct).ConfigureAwait(false);
                if (qj is null) return null;
                var q = ParseStackQuestions(qj);
                if (q.Count == 0) return null;
                var aj = DateTimeOffset.UtcNow >= _seBackoffUntil ? await GetStringAsync(http, StackExchangeAnswersUrl(new[] { id }), "page", ct).ConfigureAwait(false) : null;
                var answer = aj is null ? null : ParseStackAnswers(aj).GetValueOrDefault(id);
                var hit = q[0].Hit;
                return new PageContent(url, hit.Hit.Title, "stackoverflow.com", hit.Date, AIText.Tidy(hit.Text + (answer is null ? "" : "\n\n" + answer)), "api", false);
            }
            if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.EndsWith(".wikipedia.org", StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.StartsWith("/wiki/", StringComparison.Ordinal))
            {
                var title = Uri.UnescapeDataString(u.AbsolutePath[6..]).Replace('_', ' ');
                if (title.Contains(':')) return null; // Special:, File:, Talk: pages
                var host = u.Host.Replace(".m.wikipedia.org", ".wikipedia.org");
                var json = await GetStringAsync(http, WikipediaExtractUrl(host, title), "page", ct).ConfigureAwait(false);
                if (json is null || ParseWikipediaExtract(json) is not { } x) return null;
                return new PageContent(url, x.Title, host, null, AIText.Tidy(x.Text), "api", false);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or FormatException) { return null; }
        return null;
    }

    static async Task<PageContent?> ReadYouTubeAsync(HttpClient http, string url, string id, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://www.youtube.com/watch?v={id}&hl=en");
        req.Headers.TryAddWithoutValidation("User-Agent", HtmlSearchProvider.BrowserUserAgent);
        req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.8");
        using var resp = await http.SendAsync(NetworkLogHandler.Tag(req, "page"), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        // A consent page (EU) or a bot check isn't a watch page: give up rather than click through it.
        if (!resp.IsSuccessStatusCode || resp.RequestMessage?.RequestUri?.Host.StartsWith("consent.", StringComparison.Ordinal) == true) return null;
        var html = await PageReader.ReadTextAsync(resp, 3 * 1024 * 1024, ct).ConfigureAwait(false);
        var info = await Task.Run(() => ParseWatchPage(html), ct).ConfigureAwait(false);
        if (info is null) return null;
        string transcript = "";
        if (info.CaptionUrl is { } cap && Uri.TryCreate(cap, UriKind.Absolute, out var cu) && cu.Host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var treq = new HttpRequestMessage(HttpMethod.Get, cap);
                treq.Headers.TryAddWithoutValidation("User-Agent", HtmlSearchProvider.BrowserUserAgent);
                using var tresp = await http.SendAsync(NetworkLogHandler.Tag(treq, "page"), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                // An empty body means YouTube wants a token only its own player can make: the description has to do.
                if (tresp.IsSuccessStatusCode) transcript = ParseTimedText(await PageReader.ReadTextAsync(tresp, 3 * 1024 * 1024, ct).ConfigureAwait(false));
            }
            catch (HttpRequestException) { }
        }
        var sb = new StringBuilder();
        sb.Append(info.Title).Append('\n');
        if (info.Channel.Length > 0) sb.Append("Channel: ").Append(info.Channel).Append('\n');
        if (info.Description.Length > 0) sb.Append("Description: ").Append(info.Description.Trim()).Append('\n');
        if (transcript.Length > 0) sb.Append("\nTranscript:\n").Append(transcript).Append('\n');
        if (info.Description.Length == 0 && transcript.Length == 0) return null;
        return new PageContent(url, info.Title, "youtube.com", info.Date, AIText.Tidy(sb.ToString()), transcript.Length > 0 ? "transcript" : "video", false);
    }

    // ---------------------------------------------------------------- pictures

    public static string CommonsUrl(string q, int n) =>
        $"https://commons.wikimedia.org/w/api.php?action=query&generator=search&gsrnamespace=6&gsrsearch={Uri.EscapeDataString(q + " filetype:bitmap")}&gsrlimit={n}&prop=imageinfo&iiprop=url|size|mime|extmetadata&iiextmetadatafilter=Artist|LicenseShortName&iiurlwidth=320&format=json&formatversion=2";

    public static List<ImageHit> ParseCommons(string json)
    {
        var list = new List<(int Index, ImageHit Hit)>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("pages", out var pages)) return new();
        foreach (var p in pages.EnumerateArray())
        {
            if (!p.TryGetProperty("imageinfo", out var infos) || infos.GetArrayLength() == 0) continue;
            var ii = infos[0];
            var mime = Str(ii, "mime");
            if (mime.Length > 0 && mime is not ("image/jpeg" or "image/png" or "image/gif" or "image/webp")) continue;
            var title = Str(p, "title");
            if (title.StartsWith("File:", StringComparison.Ordinal)) title = title[5..];
            title = Regex.Replace(title, @"\.(jpe?g|png|gif|webp|tiff?)$", "", RegexOptions.IgnoreCase).Replace('_', ' ');
            var thumb = Str(ii, "thumburl");
            var full = Str(ii, "url");
            if (thumb.Length == 0 || full.Length == 0) continue;
            string Meta(string key) => ii.TryGetProperty("extmetadata", out var em) && em.ValueKind == JsonValueKind.Object && em.TryGetProperty(key, out var f) && f.ValueKind == JsonValueKind.Object
                ? SearchParsers.Collapse(ContentExtractor.PlainText(Str(f, "value"))) : "";
            list.Add(((int)Num(p, "index"), new ImageHit(title, full, thumb, Str(ii, "descriptionurl"), (int)Num(ii, "width"), (int)Num(ii, "height"))
            {
                Credit = Credit(Meta("Artist"), Meta("LicenseShortName"), "Wikimedia Commons"),
            }));
        }
        return list.OrderBy(x => x.Index).Select(x => x.Hit).ToList();
    }

    /// <summary>"Artist · Licence (via Site)"; null when neither the artist nor the licence is known.</summary>
    static string? Credit(string artist, string licence, string via)
    {
        artist = Clip(artist.Trim(), 80);
        licence = licence.Trim();
        if (artist.Length == 0 && licence.Length == 0) return null;
        return string.Join(" · ", new[] { artist, licence }.Where(x => x.Length > 0)) + " (via " + via + ")";
    }

    /// <summary>Openverse's licence code and version ("by-sa", "4.0") as people write it ("CC BY-SA 4.0").</summary>
    public static string OpenverseLicence(string code, string version)
    {
        code = code.Trim().ToLowerInvariant();
        if (code.Length == 0) return "";
        var name = code switch { "cc0" => "CC0", "pdm" => "Public Domain Mark", _ => "CC " + code.ToUpperInvariant() };
        return version.Trim() is { Length: > 0 } v && code != "pdm" ? name + " " + v : name;
    }

    public static string OpenverseUrl(string q, int n) => $"https://api.openverse.org/v1/images/?q={Uri.EscapeDataString(q)}&page_size={n}&mature=false";

    public static List<ImageHit> ParseOpenverse(string json)
    {
        var list = new List<ImageHit>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results)) return list;
        foreach (var r in results.EnumerateArray())
        {
            var url = Str(r, "url");
            var thumb = Str(r, "thumbnail");
            if (url.Length == 0) continue;
            list.Add(new ImageHit(Str(r, "title"), url, thumb.Length > 0 ? thumb : url, Str(r, "foreign_landing_url") is { Length: > 0 } l ? l : url, (int)Num(r, "width"), (int)Num(r, "height"))
            {
                Credit = Credit(Str(r, "creator"), OpenverseLicence(Str(r, "license"), Str(r, "license_version")), "Openverse"),
            });
        }
        return list;
    }

    /// <summary>
    /// A few pictures for a question: Wikimedia Commons first (no daily limit), Openverse to fill up. Titles must share
    /// a word with the question. Only addresses are returned — nothing is downloaded here.
    /// </summary>
    public static async Task<List<ImageHit>> ImagesAsync(HttpClient http, string question, int n, CancellationToken ct)
    {
        var words = AIText.Keywords(question, 5);
        if (words.Count == 0) return new();
        var q = string.Join(' ', words);
        var stems = words.Select(AIText.Stem).ToHashSet(StringComparer.Ordinal);
        // Two of the question's words in the title (one for a one-word topic): a single shared word brings in
        // pictures of something else entirely ("NET Tram Depot" for ".NET 10").
        int need = Math.Min(2, stems.Count);
        bool Relevant(ImageHit h) => AIText.Terms(h.Title).Distinct().Count(stems.Contains) >= need;
        var found = new List<ImageHit>();
        try
        {
            if (await GetStringAsync(http, CommonsUrl(q, n * 2), "image", ct).ConfigureAwait(false) is { } cj)
                found.AddRange(ParseCommons(cj).Where(Relevant));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or TaskCanceledException) { }
        if (found.Count < n)
        {
            try
            {
                if (await GetStringAsync(http, OpenverseUrl(q, n * 2), "image", ct).ConfigureAwait(false) is { } oj)
                    found.AddRange(ParseOpenverse(oj).Where(Relevant).Where(h => found.All(f => f.ImageUrl != h.ImageUrl)));
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or TaskCanceledException) { }
        }
        return found.Take(n).ToList();
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>The first day of a time range (null for Any).</summary>
    public static DateTime? Since(TimeRange t, DateTime? now = null)
    {
        var d = (now ?? DateTime.UtcNow).Date;
        return t switch
        {
            TimeRange.Day => d.AddDays(-1),
            TimeRange.Week => d.AddDays(-7),
            TimeRange.Month => d.AddMonths(-1),
            TimeRange.Year => d.AddYears(-1),
            _ => null,
        };
    }

    /// <summary>Whether a "yyyy-MM-dd" date is inside the range (unknown dates are).</summary>
    public static bool InRange(string? date, TimeRange t, DateTime? now = null)
    {
        if (t == TimeRange.Any || string.IsNullOrEmpty(date) || Since(t, now) is not { } since) return true;
        if (!DateTime.TryParseExact(date.Length >= 10 ? date[..10] : date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)) return true;
        return d >= since.AddDays(-1); // a day's grace for time zones
    }

    static string Clip(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd() + "…";
}
