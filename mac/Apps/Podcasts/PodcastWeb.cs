using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Podcasts;

/// <summary>
/// The podcast hosts' web: feeds, pictures, chapters and episodes, web addresses only, without cookies and with limits.
/// A feed can't send the app to this Mac or the home network (an episode or a redirect at 192.168.…), except to an
/// address you follow yourself. Checked on the address really connected to, as Arctolite News does.
/// </summary>
static class PodcastWeb
{
    // Some hosts refuse unknown clients: look like a browser, and say who we are.
    public const string Agent = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15 ArctolitePodcasts/1.0";
    /// <summary>The checks: Apple's directory is a made-up one on this Mac.</summary>
    internal static Func<string, string>? Reroute { get; set; }
    static readonly HashSet<string> Trusted = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Lets an address you typed or follow be on the local network ("localhost", 192.168.…); a public name must stay public.</summary>
    public static void Trust(string url) { if (!NetGuard.IsPublicUrl(url) && Uri.TryCreate(url, UriKind.Absolute, out var u)) lock (Trusted) Trusted.Add(u.IdnHost); }

    public static readonly HttpClient Http = Create();
    static HttpClient Create()
    {
        var h = new HttpClient(new SignInHandler(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5), PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20), ConnectTimeout = TimeSpan.FromSeconds(20), ConnectCallback = Connect })) { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(Agent); return h;
    }
    static async ValueTask<Stream> Connect(SocketsHttpConnectionContext c, CancellationToken ct)
    {
        var host = c.DnsEndPoint.Host; bool ok; lock (Trusted) ok = Trusted.Contains(host);
        ok |= c.InitialRequestMessage.RequestUri is { } to && HttpClient.DefaultProxy.GetProxy(to)?.IdnHost == host; // the Mac's own proxy, if one is set, may well be on this Mac
        var all = IPAddress.TryParse(host.Trim('[', ']'), out var ip) ? [ip] : await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        var use = ok ? all : all.Where(a => !NetGuard.IsBlocked(a)).ToArray(); if (use.Length == 0) throw new HttpRequestException("That address is on your own network.");
        var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try { await s.ConnectAsync(use, c.DnsEndPoint.Port, ct).ConfigureAwait(false); return new NetworkStream(s, true); } catch { s.Dispose(); throw; }
    }

    public static async Task<byte[]> ReadCapped(HttpResponseMessage resp, int max, string tooBig, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength > max) throw new InvalidDataException(tooBig);
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false); using var ms = new MemoryStream(); var buf = new byte[81920]; int n;
        while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0) { ms.Write(buf, 0, n); if (ms.Length > max) throw new InvalidDataException(tooBig); }
        return ms.ToArray();
    }

    /// <summary>
    /// Where an episode really is: follows its redirects (podcasts often have several, for counting) with the checks above, so
    /// that Apple's player, which does its own downloading, gets an address known to be a public one that answers.
    /// </summary>
    public static async Task<string> PlayableAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) throw new FormatException("its address isn't a web address.");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25)); using var req = new HttpRequestMessage(HttpMethod.Get, u);
        // Only the headers are read. No range is asked for: some hosts sign it into the final address, which then plays badly.
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token); resp.EnsureSuccessStatusCode();
        return (resp.RequestMessage?.RequestUri ?? u).AbsoluteUri;
    }

    public const string Locked = "It asks for a name and password, or doesn't accept the ones it got.";
    /// <summary>What went wrong, for people.</summary>
    public static string Kind(Exception e) => e switch
    {
        OperationCanceledException => "It took too long to answer.",
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => Locked,
        HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Gone } => "It isn't there any more.",
        HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "The server asks to slow down. Try again later.",
        HttpRequestException { StatusCode: { } c } => $"The server answered {(int)c}.",
        HttpRequestException { InnerException: SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData or SocketError.NetworkUnreachable or SocketError.NetworkDown } } => "It couldn't be reached. Are you online?",
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } or SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.TryAgain or SocketError.NetworkUnreachable } => "It couldn't be reached. Are you online?",
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "A secure connection to it wasn't possible.",
        HttpRequestException { InnerException: SocketException } => "The connection didn't work.",
        _ => e.Message,
    };
}

/// <summary>Opening web addresses from feeds in the usual browser; only when clicked.</summary>
static class WebLinks { public static void Open(string? url) { if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto") Mac.OpenUrl(u.AbsoluteUri); } }
