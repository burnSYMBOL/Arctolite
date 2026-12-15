using System.Net;
using System.Net.Sockets;

namespace Arctolite.Core.Apps.AI;

/// <summary>
/// Keeps result-page downloads on the public internet: a search result (or a redirect it sends) can't make the engine
/// fetch from this PC (loopback), the local network, link-local / cloud metadata addresses (169.254.169.254) or other
/// reserved ranges. Checked on the address actually connected to (in the socket connect callback), so a hostname that
/// resolves to a private address — or a redirect to one — is refused too.
/// </summary>
public static class NetGuard
{
    /// <summary>Whether an address must not be fetched from.</summary>
    public static bool IsBlocked(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            Span<byte> b = stackalloc byte[4];
            ip.TryWriteBytes(b, out _);
            return b[0] switch
            {
                0 or 10 or 127 => true,                          // "this network", private, loopback
                100 when (b[1] & 0xC0) == 64 => true,              // 100.64.0.0/10 carrier-grade NAT
                169 when b[1] == 254 => true,                       // link-local, cloud metadata
                172 when (b[1] & 0xF0) == 16 => true,               // 172.16.0.0/12
                192 when b[1] == 168 => true,                       // 192.168.0.0/16
                192 when b[1] == 0 && b[2] is 0 or 2 => true,       // IETF protocol assignments, TEST-NET-1
                198 when b[1] is 18 or 19 => true,                  // benchmarking
                198 when b[1] == 51 && b[2] == 100 => true,         // TEST-NET-2
                203 when b[1] == 0 && b[2] == 113 => true,          // TEST-NET-3
                >= 224 => true,                                     // multicast, reserved, broadcast
                _ => false,
            };
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IPv6Loopback.Equals(ip) || IPAddress.IPv6Any.Equals(ip)) return true;
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast) return true;
            Span<byte> b = stackalloc byte[16];
            ip.TryWriteBytes(b, out _);
            if ((b[0] & 0xFE) == 0xFC) return true; // fc00::/7 unique local
            // 64:ff9b::/96 (NAT64) and ::a.b.c.d (IPv4-compatible) carry an IPv4 address: judge that.
            bool nat64 = b[0] == 0 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b && b[4..12].IndexOfAnyExcept((byte)0) < 0;
            bool compat = b[..12].IndexOfAnyExcept((byte)0) < 0;
            if (nat64 || compat) return IsBlocked(new IPAddress(b[12..]));
            // 2002::/16 (6to4) embeds an IPv4 address in bytes 2–5.
            if (b[0] == 0x20 && b[1] == 0x02) return IsBlocked(new IPAddress(b[2..6]));
            return false;
        }
        return true;
    }

    /// <summary>
    /// A quick check before fetching an address the user typed: http(s) only, and not a local name or a blocked
    /// literal address ("localhost", "printer.local", "http://192.168.1.1/"). Names are still checked on connect.
    /// </summary>
    public static bool IsPublicUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return false;
        var host = u.IdnHost.ToLowerInvariant().Trim('[', ']');
        if (host.Length == 0 || !host.Contains('.') && !host.Contains(':')) return false; // "localhost", "intranet"
        foreach (var suffix in new[] { ".localhost", ".local", ".internal", ".lan", ".home.arpa", ".localdomain", ".corp", ".intranet" })
            if (host.EndsWith(suffix, StringComparison.Ordinal)) return false;
        if (IPAddress.TryParse(host, out var ip) && IsBlocked(ip)) return false;
        return true;
    }

    /// <summary>Resolves the host and connects to its first public address; refuses when it only has blocked ones.</summary>
    public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host;
        IPAddress[] addresses = IPAddress.TryParse(host.Trim('[', ']'), out var literal)
            ? new[] { literal }
            : await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
        var allowed = addresses.Where(a => !IsBlocked(a)).ToArray();
        if (allowed.Length == 0)
            throw new HttpRequestException(HttpRequestError.ConnectionError, $"{host} is a local or private address; Arctolite AI only reads public web pages.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, ct).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The HttpClient for reading result pages: no cookies, decompression, HTTP/2, pooled connections, redirects
    /// followed, every connection checked by <see cref="ConnectAsync"/>. It connects directly (no system proxy), since
    /// a proxy would hide where the connection really goes.
    /// </summary>
    public static HttpClient CreatePageClient() => new(CreatePageHandler())
    {
        Timeout = TimeSpan.FromSeconds(30),
        DefaultRequestVersion = HttpVersion.Version20,
        DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
    };

    /// <summary>The handler under <see cref="CreatePageClient"/> (to wrap, e.g. with the network log).</summary>
    public static SocketsHttpHandler CreatePageHandler() => new()
    {
        AutomaticDecompression = DecompressionMethods.All,
        UseCookies = false,
        UseProxy = false,
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 6,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(90),
        MaxConnectionsPerServer = 6,
        EnableMultipleHttp2Connections = true,
        ConnectCallback = ConnectAsync,
    };
}
