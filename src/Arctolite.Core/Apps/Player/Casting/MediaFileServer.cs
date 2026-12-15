using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Arctolite.Core.Apps.Player.Casting;

/// <summary>
/// A tiny HTTP server that lets a TV on the LAN fetch one file: only at "/&lt;random token&gt;/&lt;name&gt;" (anything else
/// is 404), GET and HEAD, byte ranges for seeking, DLNA streaming headers. It's a raw socket server rather than
/// HttpListener because HttpListener needs an administrator's URL reservation to listen beyond localhost.
/// Windows Firewall may ask once to allow Arctolite on private networks.
/// </summary>
public sealed class MediaFileServer : IDisposable
{
    readonly TcpListener _listener;
    readonly CancellationTokenSource _cts = new();
    readonly string _file;
    public string Token { get; }
    public string Mime { get; }
    public int Port { get; }
    public string PathAndQuery { get; }

    public MediaFileServer(string file, IPAddress? bind = null, int port = 0)
    {
        _file = file;
        Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        Mime = MimeFor(file);
        var name = Uri.EscapeDataString(SafeName(Path.GetFileName(file)));
        PathAndQuery = "/" + Token + "/" + name;
        _listener = new TcpListener(bind ?? IPAddress.Any, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoop();
    }

    /// <summary>The URL a device reaches the file at, through this PC's <paramref name="host"/> address.</summary>
    public string UrlFor(IPAddress host) => $"http://{host}:{Port.ToString(CultureInfo.InvariantCulture)}{PathAndQuery}";

    static string SafeName(string n)
    {
        var s = new string(n.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray());
        return s.Length == 0 ? "video" : s;
    }

    public static string MimeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp4" or ".m4v" => "video/mp4",
        ".mkv" => "video/x-matroska",
        ".webm" => "video/webm",
        ".avi" => "video/x-msvideo",
        ".mov" => "video/quicktime",
        ".wmv" => "video/x-ms-wmv",
        ".ts" or ".m2ts" or ".mts" => "video/mp2t",
        ".mpg" or ".mpeg" or ".vob" => "video/mpeg",
        ".3gp" => "video/3gpp",
        ".flv" => "video/x-flv",
        ".mp3" => "audio/mpeg",
        ".m4a" or ".aac" => "audio/mp4",
        ".flac" => "audio/flac",
        ".wav" => "audio/wav",
        ".ogg" or ".oga" or ".opus" => "audio/ogg",
        ".wma" => "audio/x-ms-wma",
        _ => "application/octet-stream",
    };

    /// <summary>A Range header ("bytes=a-b", "bytes=a-", "bytes=-n") as an inclusive start/end, or null for the whole file; (-1,-1) when unsatisfiable.</summary>
    public static (long start, long end)? ParseRange(string? header, long length)
    {
        if (string.IsNullOrWhiteSpace(header) || !header.Trim().StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return null;
        var spec = header.Trim()[6..].Split(',')[0].Trim();
        int dash = spec.IndexOf('-');
        if (dash < 0) return null;
        var a = spec[..dash].Trim(); var b = spec[(dash + 1)..].Trim();
        long start, end;
        if (a.Length == 0)
        {
            if (!long.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var suffix) || suffix <= 0) return (-1, -1);
            start = Math.Max(0, length - suffix); end = length - 1;
        }
        else
        {
            if (!long.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out start)) return null;
            end = b.Length == 0 ? length - 1 : long.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var e) ? Math.Min(e, length - 1) : -1;
        }
        if (start >= length || end < start) return (-1, -1);
        return (start, end);
    }

    async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false); }
            catch { return; }
            _ = Task.Run(() => Serve(client));
        }
    }

    async Task Serve(TcpClient client)
    {
        using var _ = client;
        client.NoDelay = true;
        try
        {
            var stream = client.GetStream();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var head = await ReadHead(stream, timeout.Token).ConfigureAwait(false);
            if (head is null) return;
            var lines = head.Split("\r\n");
            var first = lines[0].Split(' ');
            if (first.Length < 2) return;
            string method = first[0].ToUpperInvariant(), target = first[1];
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in lines.Skip(1)) { int c = l.IndexOf(':'); if (c > 0) headers[l[..c].Trim()] = l[(c + 1)..].Trim(); }
            int q = target.IndexOf('?');
            if (q >= 0) target = target[..q];
            if (method is not ("GET" or "HEAD")) { await Write(stream, "405 Method Not Allowed", 0, null, null).ConfigureAwait(false); return; }
            if (!string.Equals(target, PathAndQuery, StringComparison.Ordinal)) { await Write(stream, "404 Not Found", 0, null, null).ConfigureAwait(false); return; }

            await using var fs = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, useAsync: true);
            long len = fs.Length;
            var range = ParseRange(headers.GetValueOrDefault("Range"), len);
            if (range is (-1, -1)) { await Write(stream, "416 Range Not Satisfiable", 0, null, $"Content-Range: bytes */{len}\r\n").ConfigureAwait(false); return; }
            long start = range?.start ?? 0, end = range?.end ?? len - 1, count = Math.Max(0, end - start + 1);
            var extra = new StringBuilder("Accept-Ranges: bytes\r\ntransferMode.dlna.org: Streaming\r\ncontentFeatures.dlna.org: ")
                .Append(DlnaControl.DlnaFlags(Mime)).Append("\r\n");
            if (range is not null) extra.Append("Content-Range: bytes ").Append(start).Append('-').Append(end).Append('/').Append(len).Append("\r\n");
            await Write(stream, range is null ? "200 OK" : "206 Partial Content", count, Mime, extra.ToString()).ConfigureAwait(false);
            if (method == "HEAD" || count == 0) return;
            fs.Position = start;
            var buf = new byte[1 << 16];
            long left = count;
            while (left > 0 && !_cts.IsCancellationRequested)
            {
                int n = await fs.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, left)), _cts.Token).ConfigureAwait(false);
                if (n <= 0) break;
                await stream.WriteAsync(buf.AsMemory(0, n), _cts.Token).ConfigureAwait(false);
                left -= n;
            }
        }
        catch { } // the TV closed the connection (it does that when seeking): nothing to do
    }

    static async Task<string?> ReadHead(NetworkStream s, CancellationToken ct)
    {
        var buf = new byte[8192];
        int used = 0;
        while (used < buf.Length)
        {
            int n = await s.ReadAsync(buf.AsMemory(used), ct).ConfigureAwait(false);
            if (n <= 0) return null;
            used += n;
            var text = Encoding.ASCII.GetString(buf, 0, used);
            int end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end >= 0) return text[..end];
        }
        return null; // headers too long
    }

    static Task Write(NetworkStream s, string status, long length, string? mime, string? extra)
    {
        var sb = new StringBuilder("HTTP/1.1 ").Append(status).Append("\r\nServer: ArctolitePlayer/3.5 UPnP/1.0 DLNADOC/1.50\r\nConnection: close\r\n")
            .Append("Content-Length: ").Append(length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        if (mime is not null) sb.Append("Content-Type: ").Append(mime).Append("\r\n");
        if (extra is not null) sb.Append(extra);
        sb.Append("\r\n");
        var bytes = Encoding.ASCII.GetBytes(sb.ToString());
        return s.WriteAsync(bytes, 0, bytes.Length);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
    }
}
