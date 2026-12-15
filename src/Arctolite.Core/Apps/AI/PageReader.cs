using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Arctolite.Core.Apps.AI;

/// <summary>A web page's readable text.</summary>
public sealed record PageContent(string Url, string Title, string Site, string? Date, string Text, string Kind, bool FromCache);

/// <summary>
/// Downloads result pages (many at once) and turns them into text: per-request timeout, size cap, automatic
/// decompression (in the handler), charset from the header, a BOM or &lt;meta charset&gt;, redirects followed, HTML
/// through <see cref="ContentExtractor"/>, PDFs through PdfPig, plain text as is, everything else skipped. Results
/// are cached in the store by address.
/// </summary>
public sealed partial class PageReader
{
    readonly HttpClient _http;
    readonly AIStore? _store;
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(6);
    public long MaxHtmlBytes { get; init; } = 2 * 1024 * 1024;
    /// <summary>Web PDFs bigger than this are skipped (they're only readable whole).</summary>
    public long MaxPdfBytes { get; init; } = 2 * 1024 * 1024;
    public int MaxPdfPages { get; init; } = 20;
    /// <summary>Longest text kept from one page.</summary>
    public int MaxPageChars { get; init; } = 100_000;
    public TimeSpan CacheAge { get; set; } = TimeSpan.FromHours(24);

    static PageReader()
    {
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch (InvalidOperationException) { }
    }

    public PageReader(HttpClient http, AIStore? store = null) { _http = http; _store = store; }

    public static string SiteOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? (u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host) : url;

    /// <summary>The page's text, from the cache or the web; null when it can't be read (or isn't text). <paramref name="save"/> false (private chats) leaves the cache untouched.</summary>
    public async Task<PageContent?> ReadAsync(string url, CancellationToken ct, bool useCache = true, bool save = true)
    {
        if (useCache && _store?.GetPage(url, CacheAge) is { } cached)
            return new PageContent(url, cached.Title, cached.Site, cached.Date, cached.Text, cached.Kind, true);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", HtmlSearchProvider.BrowserUserAgent);
            req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/pdf;q=0.9,text/plain;q=0.8,*/*;q=0.5");
            req.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.8");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var finalUrl = resp.RequestMessage?.RequestUri ?? new Uri(url);
            var type = resp.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
            bool pdf = type == "application/pdf" || (type is "" or "application/octet-stream" && finalUrl.AbsolutePath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
            bool html = type is "text/html" or "application/xhtml+xml" or "" || type.EndsWith("+xml", StringComparison.Ordinal) && type.Contains("html");
            bool plain = type is "text/plain" or "text/markdown";
            if (!pdf && !html && !plain) return null;

            PageContent? page;
            if (pdf)
            {
                var bytes = await ReadBytesAsync(resp, MaxPdfBytes, timeout.Token).ConfigureAwait(false);
                if (bytes is null) return null; // too big to read whole
                var token = timeout.Token;
                page = await Task.Run(() => FromPdf(url, bytes, MaxPdfPages, MaxPageChars, WebPdfInflateLimit, token), token).ConfigureAwait(false);
            }
            else
            {
                var text = await ReadTextAsync(resp, MaxHtmlBytes, timeout.Token).ConfigureAwait(false);
                if (plain)
                    page = new PageContent(url, Path.GetFileName(finalUrl.AbsolutePath), SiteOf(finalUrl.AbsoluteUri), null, AIText.Tidy(text), "text", false);
                else
                {
                    var x = await Task.Run(() => ContentExtractor.Extract(text, finalUrl), timeout.Token).ConfigureAwait(false);
                    // A bot check or JavaScript wall ("making sure you're not a bot", proof-of-work pages) isn't the page.
                    if (x.Text.Length < 1500 && SearchParsers.DetectBlock((int)resp.StatusCode, finalUrl, text, 0) is SearchBlock.Captcha or SearchBlock.JsRequired) return null;
                    page = new PageContent(url, x.Title, x.SiteName ?? SiteOf(finalUrl.AbsoluteUri), x.Date, x.Text, "html", false);
                }
            }
            if (page is not null && page.Text.Length > MaxPageChars) page = page with { Text = page.Text[..MaxPageChars] };
            if (save && page is not null && page.Text.Length >= 80)
            {
                try { _store?.PutPage(new CachedPage(url, page.Title, page.Site, page.Date, page.Text, page.Kind, DateTimeOffset.UtcNow)); }
                catch (Exception) { /* a full or locked cache never costs the answer this page */ }
            }
            return page;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return null; } // out of time for reading: the page is skipped
        catch (Exception) { return null; } // slow, broken (bad gzip/brotli, odd HTML), blocked or unreadable: skip this page only
    }

    /// <summary>A web PDF may inflate to at most this much (all its compressed streams together).</summary>
    public const long WebPdfInflateLimit = 48L * 1024 * 1024;

    public static PageContent? FromPdf(string url, byte[] bytes, int maxPages = 40, int maxChars = 200_000, long inflateLimit = 256L * 1024 * 1024, CancellationToken ct = default, TimeSpan? timeLimit = null)
    {
        try
        {
            // PdfPig inflates streams without a limit and can't be cancelled mid-page: check the compressed streams
            // first so a "zip bomb" PDF can't exhaust memory.
            if (!PdfInflatesWithin(bytes, inflateLimit)) return null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var limit = timeLimit ?? TimeSpan.FromSeconds(8);
            using var pdf = PdfDocument.Open(bytes, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
            var sb = new StringBuilder();
            int n = Math.Min(pdf.NumberOfPages, maxPages);
            for (int i = 1; i <= n; i++)
            {
                if (ct.IsCancellationRequested || clock.Elapsed > limit) break;
                try
                {
                    var page = pdf.GetPage(i);
                    string t;
                    try { t = ContentOrderTextExtractor.GetText(page); }
                    catch (Exception) { t = page.Text; }
                    // Each page starts with a marker line, so passages (and citations) know their page.
                    sb.Append(AIText.PageMarker(i)).Append('\n').AppendLine(t).AppendLine();
                }
                catch (Exception) { /* one bad page doesn't stop the rest */ }
                if (sb.Length >= maxChars) break;
            }
            if (sb.Length > maxChars) sb.Length = maxChars;
            string title = "";
            try { title = pdf.Information.Title ?? ""; } catch (Exception) { }
            if (string.IsNullOrWhiteSpace(title)) title = Uri.TryCreate(url, UriKind.Absolute, out var u) ? Uri.UnescapeDataString(Path.GetFileName(u.AbsolutePath)) : Path.GetFileName(url);
            return new PageContent(url, title.Trim(), SiteOf(url), null, AIText.Tidy(sb.ToString()), "pdf", false);
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// Whether every Flate-compressed stream in a PDF inflates to less than <paramref name="limit"/> bytes in total
    /// (streams that don't inflate cleanly are left to PdfPig; each stream is only decompressed up to the limit).
    /// </summary>
    public static bool PdfInflatesWithin(byte[] pdf, long limit)
    {
        long total = 0;
        var buf = new byte[81920];
        int pos = 0;
        var span = pdf.AsSpan();
        ReadOnlySpan<byte> streamWord = "stream"u8;
        while (pos < pdf.Length)
        {
            int rel = span[pos..].IndexOf(streamWord);
            if (rel < 0) break;
            int start = pos + rel + streamWord.Length;
            pos = start;
            if (start >= 9 && span[(start - 9)..start].SequenceEqual("endstream"u8)) continue;
            if (start < pdf.Length && pdf[start] == '\r') start++;
            if (start < pdf.Length && pdf[start] == '\n') start++;
            if (start + 2 > pdf.Length) break;
            // zlib header: 0x78 then a check byte; anything else isn't a Flate stream we can measure.
            if (pdf[start] != 0x78) continue;
            try
            {
                using var z = new System.IO.Compression.ZLibStream(new MemoryStream(pdf, start, pdf.Length - start, false), System.IO.Compression.CompressionMode.Decompress);
                int r;
                while ((r = z.Read(buf, 0, buf.Length)) > 0)
                {
                    total += r;
                    if (total > limit) return false;
                }
            }
            catch (InvalidDataException) { }
            catch (IOException) { }
        }
        return true;
    }

    /// <summary>Reads at most <paramref name="max"/> bytes; null when the body is bigger.</summary>
    static async Task<byte[]?> ReadBytesAsync(HttpResponseMessage resp, long max, CancellationToken ct)
    {
        if (resp.Content.Headers.ContentLength is long len && len > max) return null;
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int r;
        while ((r = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            ms.Write(buf, 0, r);
            if (ms.Length > max) return null;
        }
        return ms.ToArray();
    }

    /// <summary>Reads up to <paramref name="max"/> bytes of a text response (the rest is ignored) and decodes it with the right charset.</summary>
    public static async Task<string> ReadTextAsync(HttpResponseMessage resp, long max, CancellationToken ct)
    {
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[Math.Min(max, resp.Content.Headers.ContentLength is long l && l > 0 ? l : 256 * 1024)];
        int total = 0;
        while (total < max)
        {
            if (total == buffer.Length) Array.Resize(ref buffer, (int)Math.Min(max, buffer.Length * 2L));
            int r = await s.ReadAsync(buffer.AsMemory(total, buffer.Length - total), ct).ConfigureAwait(false);
            if (r == 0) break;
            total += r;
        }
        return Decode(buffer.AsSpan(0, total), resp.Content.Headers.ContentType?.CharSet);
    }

    [GeneratedRegex(@"<meta[^>]+charset\s*=\s*[""']?\s*([\w:.-]+)", RegexOptions.IgnoreCase)] private static partial Regex MetaCharset();

    public static string Decode(ReadOnlySpan<byte> bytes, string? headerCharset)
    {
        // A byte-order mark wins, then the header, then <meta charset> in the first few KB, then UTF-8.
        if (bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) return Encoding.UTF8.GetString(bytes[3..]);
        if (bytes.StartsWith(new byte[] { 0xFF, 0xFE })) return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.StartsWith(new byte[] { 0xFE, 0xFF })) return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        var enc = EncodingFor(headerCharset);
        if (enc is null)
        {
            var head = Encoding.ASCII.GetString(bytes[..Math.Min(bytes.Length, 4096)]);
            var m = MetaCharset().Match(head);
            if (m.Success) enc = EncodingFor(m.Groups[1].Value);
        }
        return (enc ?? Encoding.UTF8).GetString(bytes);
    }

    static Encoding? EncodingFor(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim().Trim('"', '\'');
        // Browsers treat these labels as windows-1252.
        if (name.Equals("iso-8859-1", StringComparison.OrdinalIgnoreCase) || name.Equals("latin1", StringComparison.OrdinalIgnoreCase) || name.Equals("us-ascii", StringComparison.OrdinalIgnoreCase)) name = "windows-1252";
        try { return Encoding.GetEncoding(name); }
        catch (ArgumentException) { return null; }
    }
}
