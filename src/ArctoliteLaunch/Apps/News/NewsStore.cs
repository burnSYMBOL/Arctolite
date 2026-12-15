using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arctolite.Core.Apps.News;
using Arctolite.Services;

namespace Arctolite.UI.Apps.News;

/// <summary>Arctolite News's settings.</summary>
public sealed class NewsSettings : ITextLookSettings
{
    public string Look { get; set; } = "Auto";
    /// <summary>Compact list instead of magazine cards.</summary>
    public bool Compact { get; set; }
    /// <summary>Card size when not a list: 1 Small, 2 Medium, 3 Large, 4 Extra large (0: not chosen, Medium). See CardSizes.</summary>
    public int CardSize { get; set; }
    /// <summary>Stories you scroll past are marked read.</summary>
    public bool MarkReadOnScroll { get; set; }
    /// <summary>Opening a story marks it read.</summary>
    public bool MarkReadOnOpen { get; set; } = true;
    /// <summary>
    /// Tapping a story opens its page in Arctolite Browser (a new tab with "‹ News" to come back); false: the
    /// built-in reader view. Stories without a web page always use the reader view.
    /// </summary>
    public bool OpenInBrowser { get; set; } = true;
    /// <summary>Refresh every N minutes while the app is open (0: only when you ask).</summary>
    public int RefreshMinutes { get; set; } = 30;
    /// <summary>Reader text size (px).</summary>
    public double FontSize { get; set; } = 18;
    /// <summary>Oldest first in lists.</summary>
    public bool OldestFirst { get; set; }
    /// <summary>Hide stories you've read in feed and folder lists.</summary>
    public bool UnreadOnly { get; set; }
    public List<NewsRule> Rules { get; set; } = new();
    /// <summary>Folders that are folded shut in the sidebar.</summary>
    public List<string> Collapsed { get; set; } = new();
    /// <summary>Folders you made that don't have feeds yet (so they don't vanish).</summary>
    public List<string> Folders { get; set; } = new();
}

/// <summary>
/// Your subscriptions and their stories, shared by every News window in this process. Stories are kept per feed
/// (articles\&lt;feed&gt;.json), so saving after a refresh only writes the feeds that changed.
/// </summary>
public sealed class NewsStore
{
    static NewsStore? _shared;
    public static NewsStore Shared => _shared ??= new NewsStore();

    static readonly string[] Files = { "settings.json", "subscriptions.json", "articles*" };
    (long, int) _fingerprint;
    bool _retired;

    /// <summary>
    /// Called before a News window opens: when no News window is open here and ArctoliteNews.exe (or Arctolite
    /// Launch) has saved since we loaded, the files are read again so their newer data isn't overwritten.
    /// </summary>
    public static void RefreshIfStale()
    {
        if (_shared is not { } s || !DataFingerprint.NoWindowsOpen(Info) || s.IsRefreshing) return;
        if (DataFingerprint.Of(Info, Files) == s._fingerprint) return;
        s._retired = true; // late saves from the old copy are dropped
        s._saveTimer.Stop();
        _shared = new NewsStore();
    }

    public NewsSettings Settings { get; }
    public List<Subscription> Feeds { get; }
    readonly Dictionary<string, List<Article>> _articles = new();
    readonly HashSet<string> _dirty = new();
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    bool _feedsDirty, _settingsDirty;
    int _refreshing;

    /// <summary>Something changed (stories, marks, feeds): windows refresh their lists.</summary>
    public event Action? Changed;
    /// <summary>Refreshing started or finished.</summary>
    public event Action? RefreshStateChanged;
    public bool IsRefreshing => _refreshing > 0;

    static ArctoliteAppInfo Info => NewsApp.Info;
    static string ArticleDir => Path.Combine(AppHost.DataDir(Info), "articles");

    NewsStore()
    {
        Settings = AppHost.Load<NewsSettings>(Info);
        Feeds = AppHost.Load<List<Subscription>>(Info, "subscriptions.json");
        Feeds.RemoveAll(f => string.IsNullOrWhiteSpace(f.Url));
        foreach (var f in Feeds)
        {
            var list = AppHost.Load<List<Article>>(Info, Path.Combine("articles", f.Id + ".json"));
            _articles[f.Id] = list;
        }
        _saveTimer.Tick += (_, _) => SaveNow();
        _fingerprint = DataFingerprint.Of(Info, Files);
        // Old cached pictures (two weeks).
        Platform.Eco.Run(RemoteImages.Prune, Core.Power.EcoWork.Compaction);
    }

    public IEnumerable<Article> AllArticles => _articles.Values.SelectMany(a => a);
    public List<Article> ArticlesOf(string feedId) => _articles.TryGetValue(feedId, out var l) ? l : _articles[feedId] = new List<Article>();
    public Subscription? Feed(string id) => Feeds.FirstOrDefault(f => f.Id == id);

    public IEnumerable<string> FolderNames =>
        Feeds.Select(f => f.Folder).Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f!).Concat(Settings.Folders)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase);

    public bool Hidden(Article a) => Settings.Rules.Count > 0 && NewsMerge.IsHidden(a, Settings.Rules);

    public int UnreadCount(string feedId) => ArticlesOf(feedId).Count(a => !a.Read && !Hidden(a));

    // ───────── saving ─────────

    public void MarkDirty(string? feedId = null, bool feeds = false, bool settings = false)
    {
        if (feedId is not null) _dirty.Add(feedId);
        _feedsDirty |= feeds;
        _settingsDirty |= settings;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Marks changed: save soon and tell the windows.</summary>
    public void Touch(string? feedId = null, bool feeds = false, bool settings = false)
    {
        MarkDirty(feedId, feeds, settings);
        Changed?.Invoke();
    }

    public void SaveNow()
    {
        _saveTimer.Stop();
        if (_retired) return;
        try { Directory.CreateDirectory(ArticleDir); } catch { }
        if (_settingsDirty) { AppHost.Save(Info, Settings); _settingsDirty = false; }
        if (_feedsDirty) { AppHost.Save(Info, Feeds, "subscriptions.json"); _feedsDirty = false; }
        foreach (var id in _dirty.ToList())
        {
            if (Feeds.Any(f => f.Id == id)) AppHost.Save(Info, ArticlesOf(id), Path.Combine("articles", id + ".json"));
            else try { File.Delete(Path.Combine(ArticleDir, id + ".json")); } catch { }
        }
        _dirty.Clear();
        _fingerprint = DataFingerprint.Of(Info, Files);
    }

    // ───────── subscriptions ─────────

    public Subscription? FindByUrl(string url) => Feeds.FirstOrDefault(f => string.Equals(f.Url.TrimEnd('/'), url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds a feed whose address is known to work (with its first stories).</summary>
    public Subscription Add(string url, string? title, string? folder, ParsedFeed? parsed, string? etag = null, string? lastModified = null)
    {
        var existing = FindByUrl(url);
        if (existing is not null) return existing;
        var sub = new Subscription { Url = url, Title = title ?? "", Folder = string.IsNullOrWhiteSpace(folder) ? null : folder, ETag = etag, LastModified = lastModified };
        Feeds.Add(sub);
        var list = ArticlesOf(sub.Id);
        if (parsed is not null)
        {
            NewsMerge.Merge(sub, list, parsed, Settings.Rules, DateTimeOffset.UtcNow);
            sub.LastChecked = DateTimeOffset.UtcNow;
        }
        // No title of its own: the list shows a short name made from the address (see Subscription.DisplayName).
        Touch(sub.Id, feeds: true);
        return sub;
    }

    /// <summary>
    /// Shows the stories of a feed saved as a file that doesn't say where it lives online. Importing the same file
    /// again updates it.
    /// </summary>
    public Subscription AddLocal(string fileName, ParsedFeed feed)
    {
        var url = Subscription.LocalScheme + Uri.EscapeDataString(fileName.ToLowerInvariant());
        var sub = FindByUrl(url);
        if (sub is null)
        {
            var title = string.IsNullOrWhiteSpace(feed.Title) ? Path.GetFileNameWithoutExtension(fileName) : feed.Title;
            sub = new Subscription { Url = url, Title = title, SiteUrl = feed.SiteUrl };
            Feeds.Add(sub);
        }
        NewsMerge.Merge(sub, ArticlesOf(sub.Id), feed, Settings.Rules, DateTimeOffset.UtcNow);
        sub.LastChecked = DateTimeOffset.UtcNow;
        sub.Error = null;
        Touch(sub.Id, feeds: true);
        return sub;
    }

    public void Remove(Subscription sub)
    {
        Feeds.Remove(sub);
        _articles.Remove(sub.Id);
        Touch(sub.Id, feeds: true);
    }

    // ───────── refreshing ─────────

    /// <summary>Refreshes every feed (six at a time). Returns how many new stories arrived.</summary>
    public async Task<int> RefreshAll(CancellationToken ct = default) => await Refresh(Feeds.ToList(), ct);

    public async Task<int> Refresh(IReadOnlyList<Subscription> feeds, CancellationToken ct = default)
    {
        // Feeds imported from a file have nothing to download.
        feeds = feeds.Where(f => !f.IsLocal).ToList();
        if (feeds.Count == 0) return 0;
        _refreshing++;
        RefreshStateChanged?.Invoke();
        int added = 0;
        try
        {
            using var gate = new SemaphoreSlim(6);
            var tasks = feeds.Select(async sub =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    var r = await FeedClient.Fetch(sub.Url, sub.ETag, sub.LastModified, ct);
                    // Back on the UI thread (the await resumes there): merge and mark.
                    if (Feed(sub.Id) is null) return; // unfollowed while it was downloading
                    sub.LastChecked = DateTimeOffset.UtcNow;
                    sub.Error = null;
                    if (r.NotModified) return;
                    sub.ETag = r.ETag;
                    sub.LastModified = r.LastModified;
                    var parsed = r.Feed ?? throw new NotAFeedException("This address doesn't have a feed any more.");
                    if (r.FinalUrl is { } moved && r.Permanent && FindByUrl(moved) is null) sub.Url = moved;
                    added += NewsMerge.Merge(sub, ArticlesOf(sub.Id), parsed, Settings.Rules, DateTimeOffset.UtcNow);
                    MarkDirty(sub.Id);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    sub.Error = FeedClient.Friendly(ex);
                    Log.Info($"News refresh {sub.Url}: {ex.Message}");
                }
                finally { gate.Release(); }
            });
            await Task.WhenAll(tasks);
        }
        finally
        {
            _refreshing--;
            MarkDirty(feeds: true);
            RefreshStateChanged?.Invoke();
            Changed?.Invoke();
        }
        return added;
    }
}

/// <summary>Downloads feeds and pages politely: compressed, with conditional requests, and a readable error.</summary>
public static partial class FeedClient
{
    public sealed record Result(ParsedFeed? Feed, bool NotModified, string? ETag, string? LastModified, string? FinalUrl, bool Permanent);

    static readonly HttpClient Http = Create();

    static HttpClient Create()
    {
        var h = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 8,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(10),
        }) { Timeout = TimeSpan.FromSeconds(25) };
        // Some sites refuse unknown clients: look like a browser, and say who we are.
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 ArctoliteNews/1.0");
        h.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en;q=0.9,*;q=0.5");
        return h;
    }

    public static HttpClient Client => Http;

    /// <summary>Downloads text from an address (a web page or feed), decoding it in the right character set.</summary>
    public static async Task<(string text, string? contentType, Uri final)> GetText(string url, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var bytes = await ReadCapped(resp, ct).ConfigureAwait(false);
        return (Decode(bytes, resp.Content.Headers.ContentType?.CharSet), resp.Content.Headers.ContentType?.MediaType, resp.RequestMessage?.RequestUri ?? new Uri(url));
    }

    /// <summary>Downloads a feed. "Not modified" when the server says nothing changed since <paramref name="etag"/>/<paramref name="lastModified"/>.</summary>
    public static async Task<Result> Fetch(string url, string? etag, string? lastModified, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.ParseAdd("application/rss+xml, application/atom+xml, application/feed+json, application/xml;q=0.9, text/xml;q=0.9, */*;q=0.5");
        if (!string.IsNullOrEmpty(etag)) req.Headers.TryAddWithoutValidation("If-None-Match", etag);
        if (!string.IsNullOrEmpty(lastModified)) req.Headers.TryAddWithoutValidation("If-Modified-Since", lastModified);
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.NotModified) return new Result(null, true, etag, lastModified, null, false);
        resp.EnsureSuccessStatusCode();
        var bytes = await ReadCapped(resp, ct).ConfigureAwait(false);
        var text = Decode(bytes, resp.Content.Headers.ContentType?.CharSet);
        var final = resp.RequestMessage?.RequestUri;
        var feed = await Platform.Eco.Run(() => FeedParser.Parse(text, final ?? new Uri(url)), Core.Power.EcoWork.Refresh, ct).ConfigureAwait(false);
        string? newTag = resp.Headers.ETag?.ToString();
        string? newMod = resp.Content.Headers.LastModified?.ToString("r");
        return new Result(feed, false, newTag, newMod, final?.AbsoluteUri != url ? final?.AbsoluteUri : null, false);
    }

    static async Task<byte[]> ReadCapped(HttpResponseMessage resp, CancellationToken ct)
    {
        const int Max = 12 * 1024 * 1024;
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > Max) throw new InvalidDataException("This page is too big.");
        }
        return ms.ToArray();
    }

    [GeneratedRegex(@"encoding\s*=\s*[""']([A-Za-z0-9._-]+)[""']")] private static partial Regex XmlEncoding();
    [GeneratedRegex(@"<meta[^>]+charset\s*=\s*[""']?([A-Za-z0-9._-]+)", RegexOptions.IgnoreCase)] private static partial Regex MetaCharset();

    static Encoding? EncodingFor(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        try { return Encoding.GetEncoding(name.Trim('"', '\'', ' ')); } catch { return null; }
    }

    /// <summary>Byte order mark, then the server's charset, then the XML declaration or meta tag, else UTF-8.</summary>
    public static string Decode(byte[] bytes, string? charset)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        var enc = EncodingFor(charset);
        if (enc is null)
        {
            var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 1024));
            var m = XmlEncoding().Match(head);
            if (!m.Success) m = MetaCharset().Match(head);
            enc = m.Success ? EncodingFor(m.Groups[1].Value) : null;
        }
        return (enc ?? Encoding.UTF8).GetString(bytes);
    }

    static FeedClient()
    {
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { }
    }

    /// <summary>
    /// Finds the feed for what you typed: a feed address works as is; a website is searched for its feed links
    /// (and the usual /feed, /rss addresses). Returns the choices (more than one when a site has several).
    /// </summary>
    public static async Task<List<(string url, string title, ParsedFeed? feed)>> Discover(string input, CancellationToken ct = default)
    {
        var url = Opml.Normalize(input.Trim());
        if (!url.Contains("://")) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new FormatException("That isn't a web address.");
        var (text, _, final) = await GetText(uri.AbsoluteUri, ct);
        if (FeedParser.LooksLikeFeed(text))
        {
            var feed = FeedParser.Parse(text, final);
            return new() { (final.AbsoluteUri, feed.Title, feed) };
        }
        var found = await Task.Run(() => Readability.DiscoverFeeds(text, final), ct);
        var list = found.Select(f => (f.Url, f.Title ?? "", (ParsedFeed?)null)).ToList();
        if (list.Count > 0) return list;
        foreach (var guess in Readability.GuessFeedUrls(final))
        {
            try
            {
                var (t, _, gFinal) = await GetText(guess, ct);
                if (!FeedParser.LooksLikeFeed(t)) continue;
                var feed = FeedParser.Parse(t, gFinal);
                return new() { (gFinal.AbsoluteUri, feed.Title, feed) };
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
        }
        throw new NotAFeedException("Couldn't find a feed on that site.");
    }

    public static string Friendly(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } code } => code switch
        {
            HttpStatusCode.NotFound or HttpStatusCode.Gone => "The feed isn't there any more (" + (int)code + ").",
            HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => "The site refused the request (" + (int)code + ").",
            HttpStatusCode.TooManyRequests => "The site asked to slow down; trying again later.",
            _ => "The site answered " + (int)code + ".",
        },
        HttpRequestException h => "Couldn't connect" + (h.InnerException is { } inner ? ": " + inner.Message : "."),
        TaskCanceledException or TimeoutException => "The site took too long to answer.",
        NotAFeedException n => n.Message,
        FormatException f => f.Message,
        _ => ex.Message,
    };
}

/// <summary>Pictures from the web for story cards, cached on disk (two weeks) and decoded small, off the UI thread.</summary>
public static class RemoteImages
{
    static string Dir => Path.Combine(AppHost.DataDir(NewsApp.Info), "images");
    static readonly SemaphoreSlim Gate = new(6);
    static readonly Dictionary<string, WeakReference<BitmapSource>> Memory = new();

    static string FileFor(string url) => Path.Combine(Dir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant()[..24]);

    /// <summary>The picture (decoded to about <paramref name="width"/> pixels wide), or null when it can't be had.</summary>
    public static async Task<BitmapSource?> Load(string url, int width, HttpClient? client = null, CancellationToken ct = default)
    {
        lock (Memory) if (Memory.TryGetValue(url + "|" + width, out var w) && w.TryGetTarget(out var hit)) return hit;
        var file = FileFor(url);
        await Gate.WaitAsync(ct);
        try
        {
            byte[]? bytes = null;
            if (File.Exists(file)) bytes = await File.ReadAllBytesAsync(file, ct);
            else
            {
                using var resp = await (client ?? FeedClient.Client).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!resp.IsSuccessStatusCode) return null;
                if (resp.Content.Headers.ContentLength is > 15_000_000) return null;
                bytes = await resp.Content.ReadAsByteArrayAsync(ct);
                Directory.CreateDirectory(Dir);
                await File.WriteAllBytesAsync(file, bytes, ct);
            }
            var bmp = await Task.Run(() => Decode(bytes, width), ct);
            if (bmp is not null) lock (Memory) Memory[url + "|" + width] = new WeakReference<BitmapSource>(bmp);
            return bmp;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Info("Picture " + url + ": " + ex.Message); return null; }
        catch (OperationCanceledException) { return null; }
        finally { Gate.Release(); }
    }

    static BitmapSource? Decode(byte[] bytes, int width)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.StreamSource = new MemoryStream(bytes);
            if (width > 0) bmp.DecodePixelWidth = width;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; } // WebP/AVIF that Windows can't decode, broken files
    }

    /// <summary>Deletes cached pictures older than two weeks.</summary>
    public static void Prune()
    {
        try
        {
            if (!Directory.Exists(Dir)) return;
            var cutoff = DateTime.UtcNow.AddDays(-14);
            foreach (var f in Directory.EnumerateFiles(Dir))
                if (File.GetLastWriteTimeUtc(f) < cutoff) try { File.Delete(f); } catch { }
        }
        catch { }
    }
}
