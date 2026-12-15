using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Arctolite.UI.Player;

/// <summary>One subtitle file found on OpenSubtitles.com.</summary>
public sealed record SubtitleResult(long FileId, string FileName, string Language, string Release, int Downloads, bool HashMatch,
    bool HearingImpaired, bool MachineTranslated, string? Title);

/// <summary>
/// OpenSubtitles.com's REST API (v1): search by the file's "movie hash" and by name, then download. Every request
/// needs the user's own free API key; an account (optional) raises the number of downloads a day.
/// Docs: https://opensubtitles.stoplight.io/docs/opensubtitles-api
/// </summary>
public static class OpenSubtitles
{
    const string Api = "https://api.opensubtitles.com/api/v1/";
    const string Agent = "ArctolitePlayer v1.3"; // OpenSubtitles asks for "AppName vVersion"
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    public sealed class ApiException(string message) : Exception(message);

    /// <summary>
    /// OpenSubtitles' movie hash: the file size plus the sum of the first and last 64 KB read as 64-bit numbers.
    /// Matches the exact video file (same release), whatever its name. Null for files under 128 KB or unreadable ones.
    /// </summary>
    public static string? MovieHash(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long size = f.Length;
            const int chunk = 65536;
            if (size < chunk * 2) return null;
            ulong hash = (ulong)size;
            var buf = new byte[chunk];
            void Add()
            {
                int read = 0;
                while (read < chunk) { int n = f.Read(buf, read, chunk - read); if (n <= 0) throw new EndOfStreamException(); read += n; }
                for (int i = 0; i < chunk; i += 8) unchecked { hash += BitConverter.ToUInt64(buf, i); }
            }
            Add();
            f.Seek(size - chunk, SeekOrigin.Begin);
            Add();
            return hash.ToString("x16", CultureInfo.InvariantCulture);
        }
        catch { return null; }
    }

    /// <summary>A file name made into a search: "The.Show.S01E02.1080p.mkv" → "the show s01e02 1080p".</summary>
    public static string QueryFromFileName(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path).Replace('.', ' ').Replace('_', ' ');
        return string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
    }

    static HttpRequestMessage Request(HttpMethod method, string url, string key, string? token)
    {
        var r = new HttpRequestMessage(method, url);
        r.Headers.TryAddWithoutValidation("Api-Key", key);
        r.Headers.TryAddWithoutValidation("User-Agent", Agent);
        r.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (!string.IsNullOrEmpty(token)) r.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        return r;
    }

    static async Task<JsonDocument> Send(HttpRequestMessage r, CancellationToken ct)
    {
        using var resp = await Http.SendAsync(r, ct).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        JsonDocument? doc = null;
        try { doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text); } catch { }
        if (resp.IsSuccessStatusCode && doc is not null) return doc;
        string? msg = null;
        if (doc is not null)
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) msg = m.GetString();
            else if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Array && e.GetArrayLength() > 0) msg = e[0].ToString();
            doc.Dispose();
        }
        throw new ApiException((int)resp.StatusCode switch
        {
            401 or 403 => "OpenSubtitles didn't accept the API key" + (msg is null ? "." : ": " + msg),
            406 or 429 => msg ?? "That's the most downloads for today. Sign in to an OpenSubtitles account for more.",
            _ => msg ?? $"OpenSubtitles answered {(int)resp.StatusCode}.",
        });
    }

    /// <summary>Signs in to an account: a token (for more downloads) and the server to download from.</summary>
    public static async Task<(string token, string? baseUrl)> LoginAsync(string key, string user, string password, CancellationToken ct = default)
    {
        using var r = Request(HttpMethod.Post, Api + "login", key, null);
        r.Content = new StringContent(JsonSerializer.Serialize(new { username = user, password }), Encoding.UTF8, "application/json");
        using var doc = await Send(r, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        var token = root.TryGetProperty("token", out var t) ? t.GetString() : null;
        if (string.IsNullOrEmpty(token)) throw new ApiException("Couldn't sign in to OpenSubtitles.");
        string? baseUrl = root.TryGetProperty("base_url", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
        return (token, baseUrl);
    }

    /// <summary>Searches by movie hash (exact file) and by name; exact matches first, then the most downloaded.</summary>
    public static async Task<List<SubtitleResult>> SearchAsync(string key, string? token, string? hash, string query, IReadOnlyList<string> languages, CancellationToken ct = default)
    {
        var langs = string.Join(",", languages.Select(l => l.ToLowerInvariant()).OrderBy(l => l, StringComparer.Ordinal));
        var found = new Dictionary<long, SubtitleResult>();
        // Parameters in alphabetical order and lower case (OpenSubtitles redirects other forms).
        if (hash is not null) await SearchOnce($"subtitles?languages={langs}&moviehash={hash}").ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(query)) await SearchOnce($"subtitles?languages={langs}&query={Uri.EscapeDataString(query.ToLowerInvariant())}").ConfigureAwait(false);
        return found.Values.OrderByDescending(r => r.HashMatch).ThenBy(r => r.MachineTranslated).ThenByDescending(r => r.Downloads).Take(60).ToList();

        async Task SearchOnce(string path)
        {
            using var r = Request(HttpMethod.Get, Api + path, key, token);
            using var doc = await Send(r, ct).ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return;
            foreach (var item in data.EnumerateArray())
            {
                if (!item.TryGetProperty("attributes", out var a)) continue;
                string Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                bool Bool(string name) => a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
                int downloads = a.TryGetProperty("download_count", out var dc) && dc.TryGetInt32(out var d) ? d : 0;
                string? title = a.TryGetProperty("feature_details", out var fd) ? Str(fd, "movie_name") is { Length: > 0 } mn ? mn : Str(fd, "title") : null;
                if (!a.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array) continue;
                foreach (var file in files.EnumerateArray())
                {
                    if (!file.TryGetProperty("file_id", out var fid) || !fid.TryGetInt64(out var id) || found.ContainsKey(id)) continue;
                    found[id] = new SubtitleResult(id, Str(file, "file_name"), Str(a, "language"), Str(a, "release"), downloads,
                        Bool("moviehash_match"), Bool("hearing_impaired"), Bool("machine_translated") || Bool("ai_translated"), title);
                }
            }
        }
    }

    /// <summary>Asks for a download link; also how many downloads are left today.</summary>
    public static async Task<(string link, string fileName, int remaining)> DownloadLinkAsync(string key, string? token, string? baseUrl, long fileId, CancellationToken ct = default)
    {
        var api = string.IsNullOrWhiteSpace(baseUrl) ? Api : $"https://{baseUrl.Trim().TrimEnd('/').Replace("https://", "", StringComparison.OrdinalIgnoreCase)}/api/v1/";
        using var r = Request(HttpMethod.Post, api + "download", key, token);
        r.Content = new StringContent(JsonSerializer.Serialize(new { file_id = fileId }), Encoding.UTF8, "application/json");
        using var doc = await Send(r, ct).ConfigureAwait(false);
        var root = doc.RootElement;
        var link = root.TryGetProperty("link", out var l) ? l.GetString() : null;
        if (string.IsNullOrEmpty(link) || !Uri.TryCreate(link, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
            throw new ApiException(root.TryGetProperty("message", out var m) ? m.GetString() ?? "No download link." : "No download link.");
        var name = root.TryGetProperty("file_name", out var fnEl) && fnEl.ValueKind == JsonValueKind.String ? fnEl.GetString() ?? "" : "";
        int remaining = root.TryGetProperty("remaining", out var rem) && rem.TryGetInt32(out var n) ? n : -1;
        return (link, name, remaining);
    }

    /// <summary>The subtitle file itself (at most 10 MB).</summary>
    public static async Task<byte[]> FetchAsync(string link, CancellationToken ct = default)
    {
        using var r = new HttpRequestMessage(HttpMethod.Get, link);
        r.Headers.TryAddWithoutValidation("User-Agent", Agent);
        using var resp = await Http.SendAsync(r, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        if (resp.Content.Headers.ContentLength > 10_000_000) throw new ApiException("That subtitle file is too big.");
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (bytes.Length > 10_000_000) throw new ApiException("That subtitle file is too big.");
        return bytes;
    }

    // ───────── the account password, encrypted for this Windows user (DPAPI) ─────────

    [StructLayout(LayoutKind.Sequential)]
    struct DataBlob { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref DataBlob dataIn, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob dataOut);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref DataBlob dataOut);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr mem);

    static byte[]? Dpapi(byte[] data, bool protect)
    {
        var input = new DataBlob { cbData = data.Length, pbData = Marshal.AllocHGlobal(Math.Max(1, data.Length)) };
        var output = new DataBlob();
        try
        {
            Marshal.Copy(data, 0, input.pbData, data.Length);
            const int UiForbidden = 0x1;
            bool ok = protect ? CryptProtectData(ref input, "Arctolite Player", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output)
                              : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, ref output);
            if (!ok || output.pbData == IntPtr.Zero) return null;
            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, output.cbData);
            return result;
        }
        catch { return null; }
        finally
        {
            Marshal.FreeHGlobal(input.pbData);
            if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
        }
    }

    public static string Protect(string password) =>
        password.Length == 0 ? "" : Dpapi(Encoding.UTF8.GetBytes(password), protect: true) is { } b ? Convert.ToBase64String(b) : "";

    public static string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        try { return Dpapi(Convert.FromBase64String(stored), protect: false) is { } b ? Encoding.UTF8.GetString(b) : ""; }
        catch { return ""; }
    }
}
