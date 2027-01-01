using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.News;
using Arctolite.Services;

namespace Arctolite.UI.Apps.News;

/// <summary>
/// Downloads feeds and pages politely: compressed, with conditional requests, and a readable error. Web addresses
/// only, no cookies, with limits on size and time. A site can't send News to this Mac or the home network (a redirect
/// or a picture at 192.168.…), except to an address you follow yourself.
/// </summary>
public static partial class FeedClient
{
    public sealed record Result(ParsedFeed? Feed, bool NotModified, string? ETag, string? LastModified);

    /// <summary>The longest a whole download may take.</summary>
    internal static TimeSpan Limit { get; set; } = TimeSpan.FromSeconds(30);
    const int MaxPage = 12 * 1024 * 1024;

    static readonly HashSet<string> Trusted = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Lets an address you typed or follow be on the local network.</summary>
    public static void Trust(string url) { if (Uri.TryCreate(url, UriKind.Absolute, out var u)) lock (Trusted) Trusted.Add(u.IdnHost); }

    static readonly HttpClient Http = Create();
    // A static constructor, not an initialiser: old character sets are there before anything is decoded.
    static FeedClient() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    static HttpClient Create()
    {
        var h = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 8,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20),
            ConnectTimeout = TimeSpan.FromSeconds(10),
            ConnectCallback = Connect,
        }) { Timeout = Timeout.InfiniteTimeSpan };
        // Some sites refuse unknown clients: look like a browser, and say who we are.
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15 ArctoliteNews/1.0");
        h.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en;q=0.9,*;q=0.5");
        return h;
    }

    /// <summary>Connects to the address the name really has, after looking whether it's a public one.</summary>
    static async ValueTask<Stream> Connect(SocketsHttpConnectionContext c, CancellationToken ct)
    {
        var host = c.DnsEndPoint.Host;
        bool ok; lock (Trusted) ok = Trusted.Contains(host);
        // The Mac's own proxy, if one is set, may well be on this Mac.
        ok |= c.InitialRequestMessage.RequestUri is { } to && HttpClient.DefaultProxy.GetProxy(to)?.IdnHost == host;
        var all = IPAddress.TryParse(host.Trim('[', ']'), out var ip) ? [ip] : await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        var use = ok ? all : all.Where(a => !NetGuard.IsBlocked(a)).ToArray();
        if (use.Length == 0) throw new HttpRequestException("that address is on your own network");
        var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try { await s.ConnectAsync(use, c.DnsEndPoint.Port, ct).ConfigureAwait(false); return new NetworkStream(s, true); }
        catch { s.Dispose(); throw; }
    }

    static async Task<T> Send<T>(HttpRequestMessage req, Func<HttpResponseMessage, CancellationToken, Task<T>> read, CancellationToken ct, bool keys = false)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit);
        var asked = req.RequestUri!; if (keys) req.Headers.Authorization = FeedKeys.Ready(asked); // (.NET leaves it out when a site redirects)
        var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
        try
        {
            if (keys && resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                // The page that asks gets its own site's name and password, and only on the site that was asked for.
                var at = resp.RequestMessage?.RequestUri ?? asked; bool sent = req.Headers.Authorization is not null; var key = sent || !string.Equals(at.IdnHost, asked.IdnHost, StringComparison.OrdinalIgnoreCase) ? null : await Task.Run(() => FeedKeys.Find(at), limit.Token).ConfigureAwait(false);
                if (key is null) throw new NeedsKeyException(at, sent);
                using var again = new HttpRequestMessage(HttpMethod.Get, at); foreach (var h in req.Headers) again.Headers.TryAddWithoutValidation(h.Key, h.Value); again.Headers.Authorization = key; resp.Dispose();
                resp = await Http.SendAsync(again, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false); if (resp.StatusCode == HttpStatusCode.Unauthorized) throw new NeedsKeyException(at, true);
            }
            return await read(resp, limit.Token).ConfigureAwait(false);
        }
        finally { resp.Dispose(); }
    }

    /// <summary>Downloads text from an address (a web page or feed), decoding it in the right character set.</summary>
    public static async Task<(string text, Uri final)> GetText(string url, CancellationToken ct = default, string? agent = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Web(url)); if (agent is not null) req.Headers.TryAddWithoutValidation("User-Agent", agent);
        req.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        return await Send(req, async (resp, t) =>
        {
            resp.EnsureSuccessStatusCode();
            var bytes = await ReadCapped(resp, MaxPage, t).ConfigureAwait(false);
            return (Decode(bytes, resp.Content.Headers.ContentType?.CharSet), resp.RequestMessage?.RequestUri ?? new Uri(url));
        }, ct, keys: true).ConfigureAwait(false);
    }

    /// <summary>Downloads a feed. "Not modified" when the server says nothing changed since <paramref name="etag"/>/<paramref name="lastModified"/>.</summary>
    public static async Task<Result> Fetch(string url, string? etag, string? lastModified, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Web(url));
        req.Headers.Accept.ParseAdd("application/rss+xml, application/atom+xml, application/feed+json, application/xml;q=0.9, text/xml;q=0.9, */*;q=0.5");
        if (!string.IsNullOrEmpty(etag)) req.Headers.TryAddWithoutValidation("If-None-Match", etag);
        if (!string.IsNullOrEmpty(lastModified)) req.Headers.TryAddWithoutValidation("If-Modified-Since", lastModified);
        return await Send(req, async (resp, t) =>
        {
            if (resp.StatusCode == HttpStatusCode.NotModified) return new Result(null, true, etag, lastModified);
            resp.EnsureSuccessStatusCode();
            var bytes = await ReadCapped(resp, MaxPage, t).ConfigureAwait(false);
            var feed = await Task.Run(() => { var text = Decode(bytes, resp.Content.Headers.ContentType?.CharSet); var at = resp.RequestMessage?.RequestUri ?? new Uri(url); var f = FeedParser.Parse(text, at); FeedAddresses.AddVideoText(f, text, at); return f; }, t).ConfigureAwait(false);
            return new Result(feed, false, resp.Headers.ETag?.ToString(), resp.Content.Headers.LastModified?.ToString("r"));
        }, ct, keys: true).ConfigureAwait(false);
    }

    /// <summary>A picture's bytes, or null when there isn't one.</summary>
    public static async Task<byte[]?> GetPicture(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, Web(url));
        req.Headers.Accept.ParseAdd("image/avif,image/webp,image/png,image/*;q=0.8");
        return await Send(req, async (resp, t) => resp.IsSuccessStatusCode ? await ReadCapped(resp, 15_000_000, t).ConfigureAwait(false) : null, ct).ConfigureAwait(false);
    }

    static Uri Web(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u : throw new FormatException("That isn't a web address.");

    static async Task<byte[]> ReadCapped(HttpResponseMessage resp, int max, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength > max) throw new InvalidDataException("This page is too big.");
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > max) throw new InvalidDataException("This page is too big.");
        }
        return ms.ToArray();
    }

    [GeneratedRegex(@"encoding\s*=\s*[""']([A-Za-z0-9._-]+)[""']")] private static partial Regex XmlEncoding();
    [GeneratedRegex(@"<meta[^>]+charset\s*=\s*[""']?([A-Za-z0-9._-]+)", RegexOptions.IgnoreCase)] private static partial Regex MetaCharset();

    static Encoding? EncodingFor(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        try { return Encoding.GetEncoding(name.Trim('"', '\'', ' ')); } catch (ArgumentException) { return null; }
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

    /// <summary>
    /// Finds the feed for what you typed: a feed address works as is; a website is searched for its feed links
    /// (and the usual /feed, /rss addresses). Returns the choices (more than one when a site has several).
    /// </summary>
    public static async Task<List<(string url, string title, ParsedFeed? feed)>> Discover(string input, CancellationToken ct = default)
    {
        var url = FeedAddresses.Resolve(input);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0) throw new FormatException("That isn't a web address.");
        Trust(url);
        var (text, final) = await GetText(uri.AbsoluteUri, ct).ConfigureAwait(false);
        return await Task.Run(async () =>
        {
            if (FeedParser.LooksLikeFeed(text))
            {
                var feed = FeedParser.Parse(text, final); FeedAddresses.AddVideoText(feed, text, final);
                return new List<(string, string, ParsedFeed?)> { (final.AbsoluteUri, feed.Title, feed) };
            }
            var list = Readability.DiscoverFeeds(text, final).Select(f => (f.Url, f.Title ?? "", (ParsedFeed?)null)).ToList();
            if (list.Count > 0) return list;
            if (FeedAddresses.InYouTubePage(text, final) is { } channel) return [(channel, "", null)];
            foreach (var guess in Readability.GuessFeedUrls(final))
            {
                try
                {
                    var (t, gFinal) = await GetText(guess, ct).ConfigureAwait(false);
                    if (!FeedParser.LooksLikeFeed(t)) continue;
                    var feed = FeedParser.Parse(t, gFinal);
                    return [(gFinal.AbsoluteUri, feed.Title, feed)];
                }
                catch (Exception) when (!ct.IsCancellationRequested) { }
            }
            throw new NotAFeedException("Couldn't find a feed on that site.");
        }, ct).ConfigureAwait(false);
    }

    public const string NeedsKey = "This feed asks for a name and password.";
    public static string Friendly(Exception ex) => ex switch
    {
        NeedsKeyException => NeedsKey,
        HttpRequestException { StatusCode: { } code } => code switch
        {
            HttpStatusCode.NotFound or HttpStatusCode.Gone => "The feed isn't there any more (" + (int)code + ").",
            HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => "The site refused the request (" + (int)code + ").",
            HttpStatusCode.TooManyRequests => "The site asked to slow down; trying again later.",
            _ => "The site answered " + (int)code + ".",
        },
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } or HttpRequestException { InnerException: SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } } => "There's no such site, or this Mac is offline.",
        HttpRequestException { InnerException: SocketException } => "Couldn't connect to the site.",
        HttpRequestException h => "Couldn't connect: " + (h.InnerException ?? h).Message.TrimEnd('.') + ".",
        OperationCanceledException or TimeoutException => "The site took too long to answer.",
        _ => ex.Message,
    };
}

/// <summary>Pictures from the web, cached on disk (two weeks) and decoded small, off the UI thread.</summary>
public static class RemoteImages
{
    static string Dir => Path.Combine(AppHost.DataDir(NewsApp.Info), "images");
    static readonly SemaphoreSlim Gate = new(6);
    static readonly Dictionary<string, WeakReference<Bitmap>> Memory = new();

    static string FileFor(string url) => Path.Combine(Dir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant()[..24]);

    /// <summary>The picture if it's still in memory.</summary>
    public static Bitmap? Ready(string url, int px) { lock (Memory) return Memory.TryGetValue(url + "|" + px, out var w) && w.TryGetTarget(out var hit) ? hit : null; }

    /// <summary>The picture (at most <paramref name="px"/> pixels on its long side), or null when it can't be had.</summary>
    public static async Task<Bitmap?> Load(string url, int px, CancellationToken ct = default)
    {
        if (Ready(url, px) is { } hit) return hit;
        try
        {
            if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = url.IndexOf(',');
                if (comma < 0 || !url[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return null;
                return await Task.Run(() => Ui.Decode(Convert.FromBase64String(url[(comma + 1)..])), ct);
            }
            await Gate.WaitAsync(ct);
            try
            {
                var bmp = await Task.Run(async () =>
                {
                    var file = FileFor(url);
                    if (File.Exists(file)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
                    else if (await FeedClient.GetPicture(url, ct).ConfigureAwait(false) is { Length: > 0 } bytes) Storage.Put(file, bytes);
                    else return null;
                    return Ui.Decode(file, px);
                }, ct);
                if (bmp is not null) lock (Memory)
                {
                    if (Memory.Count > 2000) foreach (var k in Memory.Where(m => !m.Value.TryGetTarget(out _)).Select(m => m.Key).ToList()) Memory.Remove(k);
                    Memory[url + "|" + px] = new WeakReference<Bitmap>(bmp);
                }
                return bmp;
            }
            finally { Gate.Release(); }
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) { Log.Info("Picture: " + ex.Message); return null; }
    }

    /// <summary>Deletes cached pictures not used for two weeks.</summary>
    public static void Prune()
    {
        try
        {
            if (!Directory.Exists(Dir)) return;
            var cutoff = DateTime.UtcNow.AddDays(-14);
            foreach (var f in Directory.EnumerateFiles(Dir)) if (File.GetLastWriteTimeUtc(f) < cutoff) File.Delete(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info("News pictures: " + e.Message); }
    }
}
