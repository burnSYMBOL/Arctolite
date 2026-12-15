using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Arctolite.Core.Apps.AI;

/// <summary>How a provider's attempt went.</summary>
public enum SearchOutcome { Ok, TooFew, Irrelevant, Empty, Captcha, Consent, RateLimited, JsRequired, Unsupported, Error, Timeout, NotInstalled, CoolingDown, Offline }

public sealed record ProviderResult(IReadOnlyList<SearchHit> Hits, SearchOutcome Outcome, string? Detail = null, TimeSpan? RetryAfter = null);

/// <summary>One provider tried during a search (for the step list and diagnostics).</summary>
public sealed record SearchAttempt(SearchProviderKind Provider, SearchOutcome Outcome, int Hits, int Accepted, TimeSpan Elapsed, string? Detail);

/// <summary>Everything a search needs to know about the user's choices.</summary>
public sealed record SearchContext(bool SafeSearch, string Region)
{
    /// <summary>"us-en" style region from settings, or from the PC's language.</summary>
    public static string RegionFrom(string? setting)
    {
        if (!string.IsNullOrWhiteSpace(setting)) return setting.Trim().ToLowerInvariant();
        var c = CultureInfo.CurrentUICulture;
        var parts = c.Name.Split('-');
        return parts.Length >= 2 ? $"{parts[^1].ToLowerInvariant()}-{parts[0].ToLowerInvariant()}" : "us-en";
    }
    /// <summary>Only results from this period (providers that support a date filter apply it).</summary>
    public TimeRange Time { get; init; }
    public string Country => Region.Split('-')[0];
    public string Language => Region.Split('-') is { Length: > 1 } p ? p[1] : "en";
}

public interface ISearchProvider
{
    SearchProviderKind Kind { get; }
    /// <summary>False when it needs something that isn't there (an external tool that isn't installed).</summary>
    bool IsAvailable { get; }
    /// <summary>Shortest gap between two requests to this provider (politeness).</summary>
    TimeSpan MinInterval { get; }
    Task<ProviderResult> SearchAsync(string query, int max, SearchContext ctx, CancellationToken ct);
}

/// <summary>
/// A search engine's ordinary HTML result page, fetched like a browser would (honest browser User-Agent, no
/// JavaScript, cookies kept in memory for this session only) and parsed by <see cref="SearchParsers"/>.
/// </summary>
public sealed class HtmlSearchProvider : ISearchProvider
{
    public const string BrowserUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/142.0.0.0 Safari/537.36";
    readonly HttpClient _http;
    public SearchProviderKind Kind { get; }
    public bool IsAvailable => true;
    public TimeSpan MinInterval => Kind == SearchProviderKind.Google ? TimeSpan.FromSeconds(2) : TimeSpan.FromSeconds(1);

    public HtmlSearchProvider(SearchProviderKind kind, HttpClient http) { Kind = kind; _http = http; }

    public HttpRequestMessage BuildRequest(string query, SearchContext ctx)
    {
        string q = Uri.EscapeDataString(query);
        HttpRequestMessage req;
        switch (Kind)
        {
            case SearchProviderKind.Google:
                req = new(HttpMethod.Get, $"https://www.google.com/search?q={q}&hl={ctx.Language}&gl={ctx.Country}&num=10&safe={(ctx.SafeSearch ? "active" : "off")}&ie=UTF-8");
                break;
            case SearchProviderKind.DuckDuckGo:
                req = new(HttpMethod.Post, "https://html.duckduckgo.com/html/")
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["q"] = query, ["b"] = "", ["kl"] = ctx.Region, ["kp"] = ctx.SafeSearch ? "-1" : "-2" }),
                };
                req.Headers.Referrer = new Uri("https://html.duckduckgo.com/");
                break;
            case SearchProviderKind.Bing:
                req = new(HttpMethod.Get, $"https://www.bing.com/search?q={q}&setlang={ctx.Language}&cc={ctx.Country.ToUpperInvariant()}&adlt={(ctx.SafeSearch ? "moderate" : "off")}");
                break;
            case SearchProviderKind.Brave:
                req = new(HttpMethod.Get, $"https://search.brave.com/search?q={q}&source=web");
                req.Headers.Add("Cookie", $"safesearch={(ctx.SafeSearch ? "moderate" : "off")}; country={ctx.Country}; useLocation=0");
                break;
            case SearchProviderKind.Startpage:
                req = new(HttpMethod.Get, $"https://www.startpage.com/sp/search?query={q}&cat=web&language={(ctx.Language == "en" ? "english" : ctx.Language)}&qadf={(ctx.SafeSearch ? "moderate" : "none")}");
                break;
            case SearchProviderKind.Yahoo:
                req = new(HttpMethod.Get, $"https://search.yahoo.com/search?p={q}&ei=UTF-8&vm={(ctx.SafeSearch ? "r" : "p")}");
                break;
            case SearchProviderKind.Yandex:
                req = new(HttpMethod.Get, $"https://yandex.com/search/site/?text={q}&web=1&searchid={YandexSearchId}&lr=84");
                break;
            default: throw new NotSupportedException(Kind.ToString());
        }
        if (ctx.Time != TimeRange.Any) req.RequestUri = WithTime(req.RequestUri!, ctx.Time);
        if (Kind == SearchProviderKind.DuckDuckGo && ctx.Time != TimeRange.Any)
            req.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["q"] = query, ["b"] = "", ["kl"] = ctx.Region, ["kp"] = ctx.SafeSearch ? "-1" : "-2", ["df"] = TimeLetter(ctx.Time) });
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        req.Headers.TryAddWithoutValidation("Accept-Language", $"{ctx.Language}-{ctx.Country.ToUpperInvariant()},{ctx.Language};q=0.9");
        return req;
    }

    /// <summary>"d", "w", "m" or "y".</summary>
    public static string TimeLetter(TimeRange t) => t switch { TimeRange.Day => "d", TimeRange.Week => "w", TimeRange.Month => "m", TimeRange.Year => "y", _ => "" };

    /// <summary>Each engine's own date filter on its result address (DuckDuckGo's goes in the form instead).</summary>
    Uri WithTime(Uri u, TimeRange t)
    {
        var l = TimeLetter(t);
        string extra = Kind switch
        {
            SearchProviderKind.Google => "&tbs=qdr:" + l,
            SearchProviderKind.Bing => "&filters=" + Uri.EscapeDataString(t switch { TimeRange.Day => "ex1:\"ez1\"", TimeRange.Week => "ex1:\"ez2\"", TimeRange.Month => "ex1:\"ez3\"", _ => "ex1:\"ez5_" + (DateTime.UtcNow.AddYears(-1) - DateTime.UnixEpoch).Days + "_" + (DateTime.UtcNow - DateTime.UnixEpoch).Days + "\"" }),
            SearchProviderKind.Brave => "&tf=p" + l,
            SearchProviderKind.Startpage => "&with_date=" + l,
            SearchProviderKind.Yahoo => "&btf=" + l,
            SearchProviderKind.Yandex => t switch { TimeRange.Day => "&within=77", TimeRange.Week => "&within=1", TimeRange.Month => "&within=2", _ => "" },
            _ => "",
        };
        return extra.Length == 0 ? u : new Uri(u.AbsoluteUri + extra);
    }

    static readonly int YandexSearchId = Random.Shared.Next(1_000_000, 9_999_999);

    public async Task<ProviderResult> SearchAsync(string query, int max, SearchContext ctx, CancellationToken ct)
    {
        using var req = BuildRequest(query, ctx);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        int status = (int)resp.StatusCode;
        var finalUri = resp.RequestMessage?.RequestUri;
        TimeSpan? retry = resp.Headers.RetryAfter?.Delta ?? (resp.Headers.RetryAfter?.Date is { } d ? d - DateTimeOffset.UtcNow : null);
        string html = await PageReader.ReadTextAsync(resp, 3 * 1024 * 1024, ct).ConfigureAwait(false);
        var hits = status is >= 200 and < 300 ? await Task.Run(() => SearchParsers.Parse(Kind, html, max), ct).ConfigureAwait(false) : new List<SearchHit>();
        var block = SearchParsers.DetectBlock(status, finalUri, html, hits.Count);
        var outcome = block switch
        {
            SearchBlock.Captcha => SearchOutcome.Captcha,
            SearchBlock.Consent => SearchOutcome.Consent,
            SearchBlock.RateLimited => SearchOutcome.RateLimited,
            SearchBlock.JsRequired => SearchOutcome.JsRequired,
            SearchBlock.Unsupported => SearchOutcome.Unsupported,
            _ => status is >= 200 and < 300 ? (hits.Count == 0 ? SearchOutcome.Empty : SearchOutcome.Ok) : SearchOutcome.Error,
        };
        return new ProviderResult(outcome is SearchOutcome.Ok ? hits : Array.Empty<SearchHit>(), outcome, outcome == SearchOutcome.Error ? $"HTTP {status}" : null, retry);
    }
}

/// <summary>
/// An optional command-line search tool the user installed (DonSeTch: <c>donsetch search "q" --json</c>;
/// websearch-rs: <c>websearch "q" --format json</c>). Found at the path in settings or on PATH; JSON output is read
/// leniently (any array of objects with a url/link and a title).
/// </summary>
public sealed class ExternalSearchProvider : ISearchProvider
{
    readonly Func<string> _configuredPath;
    string? _resolved;
    DateTime _resolvedAt;
    public SearchProviderKind Kind { get; }
    public TimeSpan MinInterval => TimeSpan.FromMilliseconds(500);
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(12);

    public ExternalSearchProvider(SearchProviderKind kind, Func<string> configuredPath)
    {
        if (kind is not (SearchProviderKind.DonSeTch or SearchProviderKind.WebSearchRs)) throw new ArgumentException("Not an external tool", nameof(kind));
        Kind = kind;
        _configuredPath = configuredPath;
    }

    string ToolName => Kind == SearchProviderKind.DonSeTch ? "donsetch" : "websearch";

    public string? ExecutablePath
    {
        get
        {
            if (_resolved is not null && DateTime.UtcNow - _resolvedAt < TimeSpan.FromMinutes(1)) return _resolved.Length == 0 ? null : _resolved;
            _resolved = FindExecutable(_configuredPath(), ToolName) ?? "";
            _resolvedAt = DateTime.UtcNow;
            return _resolved.Length == 0 ? null : _resolved;
        }
    }

    public bool IsAvailable => ExecutablePath is not null;

    /// <summary>The tool at <paramref name="configured"/> (a file or a folder) or on PATH; prefers a real .exe over an npm .cmd shim.</summary>
    public static string? FindExecutable(string? configured, string name)
    {
        var exts = OperatingSystem.IsWindows() ? new[] { ".exe", ".cmd", ".bat", "" } : new[] { "" };
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var p = Environment.ExpandEnvironmentVariables(configured.Trim().Trim('"'));
            if (File.Exists(p)) return PreferExe(p, name);
            if (Directory.Exists(p))
                foreach (var e in exts) if (File.Exists(Path.Combine(p, name + e))) return PreferExe(Path.Combine(p, name + e), name);
        }
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (OperatingSystem.IsWindows())
        {
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo", "bin"));
        }
        else
        {
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo", "bin"));
            dirs.Add("/opt/homebrew/bin");
            dirs.Add("/usr/local/bin");
        }
        foreach (var dir in dirs)
            foreach (var e in exts)
            {
                try
                {
                    var f = Path.Combine(dir.Trim('"'), name + e);
                    if (File.Exists(f)) return PreferExe(f, name);
                }
                catch (ArgumentException) { }
            }
        return null;
    }

    /// <summary>An npm shim (donsetch.cmd) runs through cmd.exe; when the real binary sits in node_modules, use that instead.</summary>
    static string PreferExe(string path, string name)
    {
        if (!path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)) return path;
        try
        {
            var pkg = Path.Combine(Path.GetDirectoryName(path)!, "node_modules", name);
            if (Directory.Exists(pkg))
            {
                var exe = Directory.EnumerateFiles(pkg, name + ".exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true }).FirstOrDefault();
                if (exe is not null) return exe;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return path;
    }

    /// <summary>The command line. A query starting with "-" would be read as an option, so leading dashes are dropped.</summary>
    public IReadOnlyList<string> Arguments(string query, int max)
    {
        query = query.TrimStart('-', '\u2010', '\u2011', '\u2012', '\u2013', '\u2014', '\u2212', ' ', '\t');
        if (query.Length == 0) query = "?";
        return ArgumentsFor(query, max);
    }

    IReadOnlyList<string> ArgumentsFor(string query, int max) => Kind == SearchProviderKind.DonSeTch
        ? new[] { "search", query, "--json", "-q", "--max-results", Math.Clamp(max, 1, 12).ToString(CultureInfo.InvariantCulture) }
        : new[] { query, "--format", "json", "--max-results", Math.Clamp(max, 1, 20).ToString(CultureInfo.InvariantCulture) };

    public async Task<ProviderResult> SearchAsync(string query, int max, SearchContext ctx, CancellationToken ct)
    {
        var exe = ExecutablePath;
        if (exe is null) return new ProviderResult(Array.Empty<SearchHit>(), SearchOutcome.NotInstalled);
        // A .cmd shim goes through cmd.exe, which treats & | < > ^ % ! " specially: keep the query to plain characters.
        if (exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            query = new string(query.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '.' or ',' or '?' or '\'' or ':' or '/' or '+').ToArray());
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = false,
            UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var a in Arguments(query, max)) psi.ArgumentList.Add(a);
        psi.Environment["NO_COLOR"] = "1";
        psi.Environment["DONSETCH_NO_SPONSOR"] = "1";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        using var p = new Process { StartInfo = psi };
        try { p.Start(); }
        catch (Exception ex) { return new ProviderResult(Array.Empty<SearchHit>(), SearchOutcome.Error, ex.Message); }
        var outTask = p.StandardOutput.ReadToEndAsync(timeout.Token);
        var errTask = p.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await p.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var stdout = await outTask.ConfigureAwait(false);
            var hits = ParseJsonHits(Kind, stdout, max);
            if (hits.Count == 0)
            {
                var err = (await errTask.ConfigureAwait(false)).Trim();
                if (err.Contains("rate", StringComparison.OrdinalIgnoreCase) && err.Contains("limit", StringComparison.OrdinalIgnoreCase))
                    return new ProviderResult(hits, SearchOutcome.RateLimited, Short(err));
                return new ProviderResult(hits, p.ExitCode == 0 ? SearchOutcome.Empty : SearchOutcome.Error, Short(err.Length > 0 ? err : "exit " + p.ExitCode));
            }
            return new ProviderResult(hits, SearchOutcome.Ok);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            if (ct.IsCancellationRequested) throw;
            return new ProviderResult(Array.Empty<SearchHit>(), SearchOutcome.Timeout);
        }
    }

    static string Short(string s) => s.Length <= 200 ? s : s[..200] + "…";

    /// <summary>Finds result objects anywhere in the tool's JSON (lenient about the exact shape).</summary>
    public static List<SearchHit> ParseJsonHits(SearchProviderKind kind, string json, int max)
    {
        var list = new List<SearchHit>();
        if (string.IsNullOrWhiteSpace(json)) return list;
        json = json.Trim();
        // DonSeTch can print a "[meta] {…}" line before Markdown; --json prints one JSON envelope. Find the JSON start.
        int start = json.IndexOfAny(new[] { '{', '[' });
        if (start < 0) return list;
        try
        {
            using var doc = JsonDocument.Parse(json[start..], new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            Walk(doc.RootElement, 0);
        }
        catch (JsonException)
        {
            // JSON lines: one object per line.
            foreach (var line in json.Split('\n'))
            {
                var l = line.Trim();
                if (!l.StartsWith('{')) continue;
                try { using var d = JsonDocument.Parse(l); Walk(d.RootElement, 0); } catch (JsonException) { }
            }
        }
        return list;

        void Walk(JsonElement e, int depth)
        {
            if (depth > 8 || list.Count >= max) return;
            if (e.ValueKind == JsonValueKind.Array) { foreach (var x in e.EnumerateArray()) Walk(x, depth + 1); return; }
            if (e.ValueKind != JsonValueKind.Object) return;
            string? url = Str(e, "url", "link", "href", "uri");
            string? title = Str(e, "title", "name");
            if (url is not null && title is not null && SearchParsers.CleanUrl(url) is { } clean)
            {
                if (!list.Any(h => h.Url == clean))
                    list.Add(new SearchHit(SearchParsers.Collapse(title), clean, SearchParsers.Collapse(Str(e, "snippet", "description", "body", "content", "text", "summary") ?? ""), kind, list.Count + 1));
                return;
            }
            foreach (var prop in e.EnumerateObject())
                if (prop.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object) Walk(prop.Value, depth + 1);
        }

        static string? Str(JsonElement e, params string[] names)
        {
            foreach (var n in names)
                if (e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s) return s;
            return null;
        }
    }
}

/// <summary>
/// Runs a search across the providers in the user's order with automatic fallback: a provider that errors, shows a
/// CAPTCHA, consent or JavaScript wall, rate-limits, or returns too few relevant results is followed by the next one.
/// Blocking providers are put on an exponentially growing cool-down (persisted, so a restart doesn't hammer them
/// again); a slow provider is "hedged" by starting the next one after a short delay. Accepted results (relevant to the
/// question, organic, one per page) are reported as soon as each provider answers so pages can start downloading.
/// </summary>
public sealed partial class WebSearcher
{
    readonly AIStore _store;
    readonly IReadOnlyDictionary<SearchProviderKind, ISearchProvider> _providers;
    readonly TimeProvider _time;
    readonly Dictionary<SearchProviderKind, DateTimeOffset> _lastRequest = new();
    readonly SemaphoreSlim _politeGate = new(1, 1);

    /// <summary>How long to wait for a provider before also asking the next one.</summary>
    public TimeSpan HedgeDelay { get; init; } = TimeSpan.FromSeconds(2.5);
    /// <summary>Longest a single provider may take.</summary>
    public TimeSpan ProviderTimeout { get; init; } = TimeSpan.FromSeconds(6);

    public WebSearcher(AIStore store, IEnumerable<ISearchProvider> providers, TimeProvider? time = null)
    {
        _store = store;
        _providers = providers.ToDictionary(p => p.Kind);
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The standard providers: the seven HTML engines plus the two optional command-line tools.</summary>
    public static IEnumerable<ISearchProvider> DefaultProviders(HttpClient http, Func<AISettings> settings)
    {
        foreach (var k in new[] { SearchProviderKind.Google, SearchProviderKind.DuckDuckGo, SearchProviderKind.Bing, SearchProviderKind.Brave, SearchProviderKind.Startpage, SearchProviderKind.Yahoo, SearchProviderKind.Yandex })
            yield return new HtmlSearchProvider(k, http);
        yield return new ExternalSearchProvider(SearchProviderKind.DonSeTch, () => settings().DonSeTchPath);
        yield return new ExternalSearchProvider(SearchProviderKind.WebSearchRs, () => settings().WebSearchRsPath);
    }

    public sealed record Result(IReadOnlyList<SearchHit> Hits, IReadOnlyList<SearchAttempt> Attempts);

    /// <summary>
    /// Searches until <paramref name="want"/> relevant results are found or every provider was tried.
    /// <paramref name="onTrying"/> is called as each provider starts; <paramref name="onAccepted"/> with each newly
    /// accepted batch (in final order; numbering continues across batches).
    /// </summary>
    public async Task<Result> SearchAsync(string query, int want, IReadOnlyList<SearchProviderKind> order, SearchContext ctx,
        Action<SearchProviderKind>? onTrying, Action<IReadOnlyList<SearchHit>>? onAccepted, CancellationToken ct, Func<SearchHit, bool>? keep = null)
    {
        // Relevance is judged on the question's own words, not on operators like site: or OR.
        var relevanceQuery = SiteOperatorRx().Replace(query, " ");
        var accepted = new List<SearchHit>();
        var attempts = new List<SearchAttempt>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queryTerms = AIText.Terms(relevanceQuery).Distinct().ToList();
        var queue = new Queue<SearchProviderKind>(order.Distinct());
        var running = new List<(SearchProviderKind Kind, Task<ProviderResult> Task, long Started)>();
        using var stopAll = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var cooling = new List<(ISearchProvider Provider, DateTimeOffset Until)>();
        bool triedCooling = false;
        // Errors and timeouts only count against a provider when the network evidently works (another provider
        // answered); otherwise being offline would put every provider on a long cool-down.
        var softFailures = new List<(SearchProviderKind Kind, SearchOutcome Outcome)>();
        bool networkWorks = false;

        void Start(ISearchProvider provider)
        {
            onTrying?.Invoke(provider.Kind);
            running.Add((provider.Kind, RunProvider(provider, query, Math.Max(want * 2, 10), ctx, stopAll.Token), _time.GetTimestamp()));
        }

        bool StartNext()
        {
            while (queue.Count > 0)
            {
                var kind = queue.Dequeue();
                if (!_providers.TryGetValue(kind, out var provider)) continue;
                if (!provider.IsAvailable) { attempts.Add(new(kind, SearchOutcome.NotInstalled, 0, 0, TimeSpan.Zero, null)); continue; }
                var backoff = _store.GetBackoff(kind);
                if (backoff is not null && backoff.Until > _time.GetUtcNow())
                {
                    attempts.Add(new(kind, SearchOutcome.CoolingDown, 0, 0, TimeSpan.Zero, $"until {backoff.Until:u} ({backoff.Reason})"));
                    cooling.Add((provider, backoff.Until));
                    continue;
                }
                Start(provider);
                return true;
            }
            // Nothing left and still no results: rather than give up, try the provider whose cool-down ends soonest (once).
            if (!triedCooling && cooling.Count > 0 && accepted.Count == 0)
            {
                triedCooling = true;
                Start(cooling.MinBy(c => c.Until).Provider);
                return true;
            }
            return false;
        }

        StartNext();
        while (running.Count > 0 && accepted.Count < want)
        {
            var tasks = running.Select(r => (Task)r.Task).ToList();
            Task? hedge = queue.Count > 0 ? Task.Delay(HedgeDelay, _time, stopAll.Token) : null;
            if (hedge is not null) tasks.Add(hedge);
            var done = await Task.WhenAny(tasks).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (done == hedge)
            {
                StartNext();
                continue;
            }
            int idx = running.FindIndex(r => r.Task == done);
            var (kind, task, started) = running[idx];
            running.RemoveAt(idx);
            var res = await task.ConfigureAwait(false);
            var elapsed = _time.GetElapsedTime(started);

            // Accept relevant, new pages in the provider's order.
            var batch = new List<SearchHit>();
            int relevant = 0;
            foreach (var h in res.Hits)
            {
                if (keep is not null && !keep(h)) continue;
                if (!IsRelevant(h, queryTerms)) continue;
                relevant++;
                if (accepted.Count + batch.Count >= want) continue;
                if (!seen.Add(DedupeKey(h.Url))) continue;
                batch.Add(h with { Rank = accepted.Count + batch.Count + 1 });
            }
            var outcome = res.Outcome;
            if (outcome == SearchOutcome.Ok && relevant == 0) outcome = SearchOutcome.Irrelevant;
            else if (outcome == SearchOutcome.Ok && relevant < Math.Min(3, want)) outcome = SearchOutcome.TooFew;
            attempts.Add(new(kind, outcome, res.Hits.Count, batch.Count, elapsed, res.Detail));
            if (outcome is SearchOutcome.Error or SearchOutcome.Timeout) softFailures.Add((kind, outcome));
            else if (outcome != SearchOutcome.Offline)
            {
                networkWorks = true;
                UpdateBackoff(kind, outcome, res.RetryAfter);
            }
            if (batch.Count > 0)
            {
                accepted.AddRange(batch);
                onAccepted?.Invoke(batch);
            }
            if (accepted.Count >= want) break;
            // Not enough yet: fall back right away (a hedged provider may already be running too).
            if (running.Count == 0 || outcome != SearchOutcome.Ok) StartNext();
        }
        stopAll.Cancel(); // hedged providers still running aren't needed any more
        foreach (var r in running)
        {
            try { await r.Task.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
        if (networkWorks)
            foreach (var (k, o) in softFailures) UpdateBackoff(k, o, null);
        return new Result(accepted, attempts);
    }

    async Task<ProviderResult> RunProvider(ISearchProvider provider, string query, int max, SearchContext ctx, CancellationToken ct)
    {
        try
        {
            await WaitPoliteAsync(provider, ct).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ProviderTimeout);
            try { return await provider.SearchAsync(query, max, ctx, timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new ProviderResult(Array.Empty<SearchHit>(), SearchOutcome.Timeout); }
        }
        catch (OperationCanceledException) { return new ProviderResult(Array.Empty<SearchHit>(), SearchOutcome.Timeout, "cancelled"); }
        catch (HttpRequestException ex) when (IsNetworkDown(ex)) { return new ProviderResult(Array.Empty<SearchHit>(), SearchOutcome.Offline, ex.Message); }
        catch (HttpRequestException ex) { return new ProviderResult(Array.Empty<SearchHit>(), ex.StatusCode == HttpStatusCode.TooManyRequests ? SearchOutcome.RateLimited : SearchOutcome.Error, ex.Message); }
        catch (Exception ex) { return new ProviderResult(Array.Empty<SearchHit>(), SearchOutcome.Error, ex.Message); }
    }

    /// <summary>Name lookup or connection failures: this PC is offline (or the network is), not the provider's fault.</summary>
    public static bool IsNetworkDown(HttpRequestException ex)
    {
        if (ex.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError) return true;
        for (Exception? e = ex.InnerException; e is not null; e = e.InnerException)
            if (e is System.Net.Sockets.SocketException se && se.SocketErrorCode is System.Net.Sockets.SocketError.HostNotFound or System.Net.Sockets.SocketError.TryAgain
                or System.Net.Sockets.SocketError.NetworkUnreachable or System.Net.Sockets.SocketError.NetworkDown or System.Net.Sockets.SocketError.HostUnreachable
                or System.Net.Sockets.SocketError.ConnectionRefused or System.Net.Sockets.SocketError.NoData)
                return true;
        return false;
    }

    /// <summary>Keeps at least the provider's <see cref="ISearchProvider.MinInterval"/> between our requests to it.</summary>
    async Task WaitPoliteAsync(ISearchProvider provider, CancellationToken ct)
    {
        TimeSpan wait;
        await _politeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            var next = _lastRequest.TryGetValue(provider.Kind, out var last) ? last + provider.MinInterval : now;
            wait = next > now ? next - now : TimeSpan.Zero;
            if (wait > provider.MinInterval) wait = provider.MinInterval; // the clock moved back
            _lastRequest[provider.Kind] = now + wait;
        }
        finally { _politeGate.Release(); }
        if (wait > TimeSpan.Zero) await Task.Delay(wait, _time, ct).ConfigureAwait(false);
    }

    /// <summary>Base cool-down per outcome; doubled for each further failure in a row (capped at a day).</summary>
    public static TimeSpan? BaseCooldown(SearchOutcome o) => o switch
    {
        SearchOutcome.RateLimited => TimeSpan.FromMinutes(2),
        SearchOutcome.Captcha => TimeSpan.FromMinutes(15),
        SearchOutcome.Consent => TimeSpan.FromMinutes(30),
        SearchOutcome.JsRequired => TimeSpan.FromMinutes(30),
        SearchOutcome.Unsupported => TimeSpan.FromHours(1),
        SearchOutcome.Error or SearchOutcome.Timeout => TimeSpan.FromSeconds(30),
        _ => null,
    };

    void UpdateBackoff(SearchProviderKind kind, SearchOutcome outcome, TimeSpan? retryAfter)
    {
        if (outcome is SearchOutcome.Ok or SearchOutcome.TooFew or SearchOutcome.Irrelevant or SearchOutcome.Empty)
        {
            // It answered (an empty or off-topic page is still an answer, not a block).
            try { _store.SetProviderSuccess(kind, _time.GetUtcNow()); } catch (Exception) { }
        }
        if (outcome is SearchOutcome.Ok or SearchOutcome.TooFew)
        {
            if (_store.GetBackoff(kind) is not null) _store.ClearBackoff(kind);
            return;
        }
        var baseDelay = BaseCooldown(outcome);
        if (baseDelay is null) return;
        var prev = _store.GetBackoff(kind);
        int failures = (prev?.Failures ?? 0) + 1;
        // Blocks (CAPTCHA, 429, walls) may grow to a day; plain errors and timeouts to five minutes.
        var cap = outcome is SearchOutcome.Error or SearchOutcome.Timeout ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(24);
        var delay = TimeSpan.FromTicks(Math.Min(cap.Ticks, baseDelay.Value.Ticks * (1L << Math.Min(failures - 1, 16))));
        if (retryAfter is { } ra && ra > delay) delay = ra < TimeSpan.FromHours(24) ? ra : TimeSpan.FromHours(24);
        _store.SetBackoff(new ProviderBackoff(kind, _time.GetUtcNow() + delay, failures, outcome.ToString()));
    }

    /// <summary>
    /// A result counts as relevant when its title, snippet or address share enough of the question's words (about a
    /// quarter, at least one). Engines that serve unrelated results to automated visitors are caught this way.
    /// </summary>
    public static bool IsRelevant(SearchHit hit, IReadOnlyList<string> queryTerms)
    {
        if (queryTerms.Count == 0) return true;
        var terms = new HashSet<string>(AIText.Terms(hit.Title + " " + hit.Snippet + " " + UrlWords(hit.Url)), StringComparer.Ordinal);
        int match = queryTerms.Count(terms.Contains);
        int need = Math.Max(1, (int)Math.Ceiling(queryTerms.Count * 0.25));
        return match >= need;
    }

    static string UrlWords(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? (u.Host + " " + u.AbsolutePath).Replace('/', ' ').Replace('-', ' ').Replace('_', ' ') : "";

    /// <summary>Host (without "www.") plus path (without a trailing slash): two links to the same page count once.</summary>
    public static string DedupeKey(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url;
        var host = u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
        var path = u.AbsolutePath.TrimEnd('/');
        if (host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase) && u.AbsolutePath == "/watch") path += u.Query; // each video is its own page
        return (host + path).ToLowerInvariant();
    }

    /// <summary>The search cache key: the normalised question plus the providers and filters that shape the results.</summary>
    public static string CacheKey(string query, IEnumerable<SearchProviderKind> order, SearchContext ctx, int want) =>
        $"{AIText.NormalizeQuery(query)}|{string.Join(',', order)}|{(ctx.SafeSearch ? 1 : 0)}|{ctx.Region}|{want}" + (ctx.Time == TimeRange.Any ? "" : "|" + ctx.Time);

    [System.Text.RegularExpressions.GeneratedRegex(@"\(?-?site:\S+\)?|\bOR\b")] private static partial System.Text.RegularExpressions.Regex SiteOperatorRx();

    /// <summary>Whether <paramref name="url"/> is on <paramref name="site"/> ("example.com" or a subdomain of it; "example.com/docs" limits the path too).</summary>
    public static bool OnSite(string url, string site)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        site = site.Trim().ToLowerInvariant();
        if (site.StartsWith("http://", StringComparison.Ordinal) || site.StartsWith("https://", StringComparison.Ordinal)) site = site[(site.IndexOf("//", StringComparison.Ordinal) + 2)..];
        if (site.StartsWith("www.", StringComparison.Ordinal)) site = site[4..];
        site = site.TrimEnd('/');
        if (site.Length == 0) return false;
        string path = "";
        int slash = site.IndexOf('/');
        if (slash > 0) { path = site[slash..]; site = site[..slash]; }
        var host = u.Host.ToLowerInvariant();
        if (host != site && !host.EndsWith("." + site, StringComparison.Ordinal)) return false;
        return path.Length == 0 || u.AbsolutePath.StartsWith(path, StringComparison.OrdinalIgnoreCase);
    }

    public static bool OnAnySite(string url, IEnumerable<string>? sites) => sites is not null && sites.Any(s => !string.IsNullOrWhiteSpace(s) && OnSite(url, s));
}
