using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Arctolite.Checks;

/// <summary>A small web server on this Mac with made-up sites and feeds, good and bad. Remembers what it was asked for.</summary>
sealed class Site
{
    public sealed record Answer(int Status, string Type, byte[] Body, string Headers = "", int DelayMs = 0, bool Drip = false);
    readonly TcpListener _l; public int Port { get; } readonly List<string> _asked = new(); public Func<string, Dictionary<string, string>, Answer?> Handle;
    public Site(Func<string, Dictionary<string, string>, Answer?> handle) { Handle = handle; _l = new TcpListener(IPAddress.Loopback, 0); _l.Start(); Port = ((IPEndPoint)_l.LocalEndpoint).Port; _ = Task.Run(async () => { while (true) { var c = await _l.AcceptTcpClientAsync(); _ = Task.Run(() => Serve(c)); } }); }
    public string At(string path) => $"http://localhost:{Port}{path}";
    /// <summary>The paths asked for so far.</summary>
    public List<string> Asked { get { lock (_asked) return _asked.ToList(); } }
    public int Count(string path) => Asked.Count(p => p == path);

    async Task Serve(TcpClient c)
    {
        using (c)
            try
            {
                var s = c.GetStream(); var r = new StreamReader(s, Encoding.Latin1); var first = await r.ReadLineAsync(); if (first is null) return; var path = first.Split(' ')[1];
                var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); while (await r.ReadLineAsync() is { Length: > 0 } line) h[line[..line.IndexOf(':')]] = line[(line.IndexOf(':') + 1)..].Trim();
                lock (_asked) _asked.Add(path); var a = Handle(path, h) ?? new Answer(404, "text/plain", "no"u8.ToArray()); if (a.DelayMs > 0) await Task.Delay(a.DelayMs);
                await s.WriteAsync(Encoding.Latin1.GetBytes($"HTTP/1.1 {a.Status} X\r\nContent-Type: {a.Type}\r\nConnection: close\r\n{a.Headers}{(a.Drip || a.Status == 304 ? "" : $"Content-Length: {a.Body.Length}\r\n")}\r\n"));
                if (a.Drip) { for (int i = 0; i < 200; i++) { await s.WriteAsync("<!-- -->"u8.ToArray()); await Task.Delay(300); } } else await s.WriteAsync(a.Body);
            }
            catch (IOException) { } catch (SocketException) { }
    }

    public static Answer Text(string type, string text, string headers = "", int delay = 0) => new(200, type, Encoding.UTF8.GetBytes(text), headers, delay);
    public static Answer Html(string text) => Text("text/html; charset=utf-8", text);
    public static Answer Xml(string text, string headers = "") => Text("application/rss+xml", text, headers);
    public static Answer To(string url, int status = 302) => new(status, "text/plain", [], $"Location: {url}\r\n");

    /// <summary>A PNG with soft hills in a colour of its own.</summary>
    public static byte[] Png(int w, int h, int seed)
    {
        var raw = new byte[(w * 3 + 1) * h]; double hue = seed * 0.61803 % 1;
        for (int y = 0, i = 0; y < h; y++) { i++; for (int x = 0; x < w; x++) { double hill = 0.55 + 0.12 * Math.Sin(x * 6.0 / w + seed) + 0.06 * Math.Sin(x * 17.0 / w + seed * 2), v = y < hill * h ? 0.95 - 0.4 * y / h : 0.45 - 0.25 * y / h; for (int k = 0; k < 3; k++) raw[i++] = (byte)(255 * Math.Clamp(v * (0.65 + 0.35 * Math.Cos(6.283 * (hue + k / 3.0))), 0, 1)); } }
        using var o = new MemoryStream(); o.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string t, byte[] d) { var b = Encoding.ASCII.GetBytes(t).Concat(d).ToArray(); o.Write(Big(d.Length)); o.Write(b); o.Write(Big((int)Crc(b))); }
        static byte[] Big(int v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
        static uint Crc(byte[] d) { uint c = ~0u; foreach (var b in d) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1; } return ~c; }
        Chunk("IHDR", [.. Big(w), .. Big(h), 8, 2, 0, 0, 0]); using (var z = new MemoryStream()) { using (var f = new ZLibStream(z, CompressionLevel.Fastest, true)) f.Write(raw); Chunk("IDAT", z.ToArray()); } Chunk("IEND", []); return o.ToArray();
    }

    public static string X(string s) => WebUtility.HtmlEncode(s);
    public static string Rss(string title, string site, IEnumerable<string> items) => $"<?xml version=\"1.0\" encoding=\"utf-8\"?><rss version=\"2.0\" xmlns:content=\"http://purl.org/rss/1.0/modules/content/\" xmlns:media=\"http://search.yahoo.com/mrss/\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><channel><title>{X(title)}</title><link>{site}</link>{string.Concat(items)}</channel></rss>";
    public static string Item(string id, string title, string link, string html, DateTimeOffset? when = null, string? image = null, string author = "", string extra = "") =>
        $"<item><guid isPermaLink=\"false\">{id}</guid><title>{X(title)}</title><link>{X(link)}</link><description>{X(html)}</description>{(when is { } w ? $"<pubDate>{w.UtcDateTime:r}</pubDate>" : "")}{(image is null ? "" : $"<media:thumbnail url=\"{X(image)}\"/>")}{(author == "" ? "" : $"<dc:creator>{X(author)}</dc:creator>")}{extra}</item>";
}
