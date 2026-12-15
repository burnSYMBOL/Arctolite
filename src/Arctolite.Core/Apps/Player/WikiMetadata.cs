using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Player;

/// <summary>What Wikipedia knows about a film or show: its article title, year, one-line description and a free picture.</summary>
public sealed class WikiMatch
{
    public string Title { get; set; } = "";
    public int? Year { get; set; }
    public string Description { get; set; } = "";
    /// <summary>A freely licensed thumbnail (Wikimedia Commons), or "" when the article has none.</summary>
    public string ThumbUrl { get; set; } = "";
    public string WikidataId { get; set; } = "";
    /// <summary>The local copy of the thumbnail, once downloaded.</summary>
    public string PosterFile { get; set; } = "";
    public DateTime Fetched { get; set; }
    /// <summary>Searched, nothing suitable found (asked again after <see cref="WikiMetadata.RetryNotFoundAfter"/>).</summary>
    public bool NotFound { get; set; }
}

/// <summary>
/// Optional, opt-in titles, years and pictures for the library from Wikipedia (keyless). It follows Wikimedia's API
/// etiquette: a descriptive User-Agent, one request at a time at most once a second, results cached on disk
/// (a found title for 90 days, a miss for 30), and only freely licensed pictures (pilicense=free: Commons).
/// </summary>
public sealed class WikiMetadata
{
    public const string UserAgent = "ArctolitePlayer/3.5 (+https://github.com/arctolite; library titles and posters)";
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan RefreshAfter = TimeSpan.FromDays(90), RetryNotFoundAfter = TimeSpan.FromDays(30);
    const long MaxPictureBytes = 3_000_000;

    static readonly Regex YearIn = new(@"(?<![0-9])(19[0-9]\d|20[0-4]\d)(?![0-9])", RegexOptions.CultureInvariant);
    static readonly Regex Paren = new(@"\s*\([^)]*\)\s*$", RegexOptions.CultureInvariant);

    readonly string _cacheFile, _posterDir;
    readonly HttpClient _http;
    readonly SemaphoreSlim _one = new(1, 1);
    readonly Dictionary<string, WikiMatch> _cache;
    DateTime _last = DateTime.MinValue;
    readonly Func<DateTime> _now;

    public WikiMetadata(string folder, HttpClient? http = null, Func<DateTime>? now = null)
    {
        _cacheFile = Path.Combine(folder, "player-wiki.json");
        _posterDir = Path.Combine(folder, "player-posters");
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _now = now ?? (() => DateTime.UtcNow);
        _cache = Load(_cacheFile);
    }

    public static string CacheKey(string title, int? year, bool show) => (show ? "show|" : "movie|") + EpisodeParser.ShowKey(title) + "|" + (year?.ToString(CultureInfo.InvariantCulture) ?? "");

    /// <summary>The cached answer (found or not), without going online.</summary>
    public WikiMatch? Cached(string title, int? year, bool show)
    {
        lock (_cache) return _cache.TryGetValue(CacheKey(title, year, show), out var m) ? m : null;
    }

    /// <summary>The search for a title: "Blade Runner 1982 film" or "Fargo television series".</summary>
    public static string SearchUrl(string title, int? year, bool show)
    {
        var q = title + (year is { } y ? " " + y.ToString(CultureInfo.InvariantCulture) : "") + (show ? " television series" : " film");
        return "https://en.wikipedia.org/w/api.php?action=query&format=json&formatversion=2&prop=pageimages%7Cpageprops%7Cdescription"
               + "&piprop=thumbnail&pithumbsize=400&pilicense=free&ppprop=wikibase_item&generator=search&gsrlimit=6&redirects=1&gsrsearch="
               + Uri.EscapeDataString(q);
    }

    /// <summary>
    /// The best page from a search answer: a film (or TV series) whose article title matches the name, in the right
    /// year when one is known. Null when none fits (so a wrong picture is never shown).
    /// </summary>
    public static WikiMatch? Pick(string json, string title, int? year, bool show)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("pages", out var pages) || pages.ValueKind != JsonValueKind.Array) return null;
        var want = EpisodeParser.ShowKey(title);
        WikiMatch? best = null;
        int bestIndex = int.MaxValue;
        foreach (var p in pages.EnumerateArray())
        {
            var t = p.TryGetProperty("title", out var tt) ? tt.GetString() ?? "" : "";
            var desc = p.TryGetProperty("description", out var dd) ? dd.GetString() ?? "" : "";
            int index = p.TryGetProperty("index", out var ii) && ii.TryGetInt32(out var iv) ? iv : 100;
            var d = desc.ToLowerInvariant();
            bool kind = show ? (d.Contains("television") || d.Contains("tv series") || d.Contains("web series") || d.Contains("sitcom") || d.Contains("anime series") || d.Contains("miniseries"))
                             : (d.Contains("film") || d.Contains("movie")) && !d.Contains("series") && !d.Contains("franchise");
            if (!kind) continue;
            if (EpisodeParser.ShowKey(Paren.Replace(t, "")) != want) continue;
            var yearMatch = YearIn.Match(desc);
            int? pageYear = yearMatch.Success ? int.Parse(yearMatch.Value, CultureInfo.InvariantCulture) : null;
            if (year is { } y && pageYear is { } py && Math.Abs(py - y) > (show ? 30 : 1)) continue; // films: same year (±1 for release dates)
            if (index >= bestIndex) continue;
            bestIndex = index;
            best = new WikiMatch
            {
                Title = Paren.Replace(t, ""), Year = pageYear, Description = desc,
                ThumbUrl = p.TryGetProperty("thumbnail", out var th) && th.TryGetProperty("source", out var src) ? src.GetString() ?? "" : "",
                WikidataId = p.TryGetProperty("pageprops", out var pp) && pp.TryGetProperty("wikibase_item", out var wi) ? wi.GetString() ?? "" : "",
            };
        }
        return best;
    }

    /// <summary>
    /// The cached answer, or (when it's missing or old) asks Wikipedia and downloads the free picture. Calls are
    /// queued one at a time, at most one a second. Returns null when nothing fits or the network fails.
    /// </summary>
    public async Task<WikiMatch?> LookUpAsync(string title, int? year, bool show, CancellationToken ct = default)
    {
        var key = CacheKey(title, year, show);
        if (Fresh(Cached(title, year, show)) is { } hit) return hit.NotFound ? null : hit;
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Fresh(Cached(title, year, show)) is { } again) return again.NotFound ? null : again;
            await Throttle(ct).ConfigureAwait(false);
            string json;
            try { json = await Get(SearchUrl(title, year, show), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch { return null; } // offline: ask again next time
            var m = Pick(json, title, year, show) ?? new WikiMatch { NotFound = true };
            m.Fetched = _now();
            if (!m.NotFound && m.ThumbUrl.Length > 0 && Uri.TryCreate(m.ThumbUrl, UriKind.Absolute, out var u) && u.Scheme == "https" && u.Host.EndsWith(".wikimedia.org", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    await Throttle(ct).ConfigureAwait(false);
                    var file = Path.Combine(_posterDir, Hash(m.ThumbUrl) + ".jpg");
                    if (!File.Exists(file))
                    {
                        using var req = new HttpRequestMessage(HttpMethod.Get, m.ThumbUrl);
                        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                        res.EnsureSuccessStatusCode();
                        if (res.Content.Headers.ContentLength is > MaxPictureBytes) throw new InvalidDataException("picture too big");
                        var bytes = await res.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                        if (bytes.Length > MaxPictureBytes) throw new InvalidDataException("picture too big");
                        Directory.CreateDirectory(_posterDir);
                        await File.WriteAllBytesAsync(file, bytes, ct).ConfigureAwait(false);
                    }
                    m.PosterFile = file;
                }
                catch (OperationCanceledException) { throw; }
                catch { m.PosterFile = ""; }
            }
            lock (_cache) _cache[key] = m;
            Save();
            return m.NotFound ? null : m;
        }
        finally { _one.Release(); }
    }

    WikiMatch? Fresh(WikiMatch? m)
    {
        if (m is null) return null;
        var age = _now() - m.Fetched;
        return age < (m.NotFound ? RetryNotFoundAfter : RefreshAfter) ? m : null;
    }

    async Task Throttle(CancellationToken ct)
    {
        var wait = _last + MinInterval - _now();
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct).ConfigureAwait(false);
        _last = _now();
    }

    async Task<string> Get(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Api-User-Agent", UserAgent);
        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if ((int)res.StatusCode == 429) throw new HttpRequestException("rate limited");
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..20].ToLowerInvariant();

    static Dictionary<string, WikiMatch> Load(string file)
    {
        try { if (File.Exists(file)) return JsonSerializer.Deserialize<Dictionary<string, WikiMatch>>(File.ReadAllText(file)) ?? new(); }
        catch { }
        return new();
    }

    void Save()
    {
        try
        {
            string json;
            lock (_cache) json = JsonSerializer.Serialize(_cache);
            Directory.CreateDirectory(Path.GetDirectoryName(_cacheFile)!);
            var tmp = _cacheFile + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _cacheFile, true);
        }
        catch { }
    }

    /// <summary>Deletes the cache and the downloaded pictures (Settings › "Forget downloaded posters").</summary>
    public void Clear()
    {
        lock (_cache) _cache.Clear();
        try { File.Delete(_cacheFile); } catch { }
        try { if (Directory.Exists(_posterDir)) Directory.Delete(_posterDir, true); } catch { }
    }
}
