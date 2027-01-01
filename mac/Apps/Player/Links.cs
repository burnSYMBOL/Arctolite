using System.Text;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using Arctolite.Services;

namespace Arctolite.UI.Player;

/// <summary>What a link turned out to be: the address VLC plays, and what goes with it.</summary>
internal sealed record Stream(string Url, string Title = "", bool AudioOnly = false, string? Sound = null, string? Agent = null, string? Referer = null, IReadOnlyList<(string Name, string Url)>? Subtitles = null) { public DateTime At { get; } = DateTime.UtcNow; }

/// <summary>A link that can't be played, with words for the person.</summary>
internal sealed class LinkException(string message, bool needsTool = false) : Exception(message) { public bool NeedsTool { get; } = needsTool; }

/// <summary>
/// Links: a film, song, HLS or DASH stream or radio station at an address plays as it is. A web page (YouTube and the like)
/// is handed to yt-dlp if this Mac has it; it's never downloaded or installed from here. Only the address itself is asked,
/// nothing else is sent or written down.
/// </summary>
internal static class Links
{
    public static bool Is(string? s) => s is not null && (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Host.Length > 0;
    /// <summary>A file that's there, or a link.</summary>
    public static bool There(string s) => Is(s) || File.Exists(s);
    /// <summary>What somebody typed or pasted, as an address ("example.com/film.mp4" too); null when it isn't one.</summary>
    public static string? Clean(string text)
    {
        text = text.Trim().Trim('<', '>', '"', '“', '”'); if (text.Length is 0 or > 4000 || text.Any(char.IsWhiteSpace)) return null; if (Is(text)) return text;
        return !text.Contains("://") && text.Contains('.') && !text.StartsWith('/') && Is("https://" + text) ? "https://" + text : null;
    }
    static readonly Dictionary<string, string> Titles = new();
    public static void Named(string link, string title) { if (title.Trim() is { Length: > 0 } t) lock (Titles) Titles[link] = t; }
    /// <summary>A file's or link's name for the screen.</summary>
    public static string Name(string path)
    {
        if (!Is(path)) return Path.GetFileNameWithoutExtension(path); lock (Titles) if (Titles.TryGetValue(path, out var t)) return t;
        var u = new Uri(path); var last = Uri.UnescapeDataString(u.Segments[^1]).Trim('/'); return last.Length > 0 && Path.GetFileNameWithoutExtension(last) is { Length: > 2 } n ? n : u.Host;
    }

    static readonly HttpClient Web = new(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 8, ConnectTimeout = TimeSpan.FromSeconds(12), UseCookies = false }) { Timeout = TimeSpan.FromSeconds(20) };
    static readonly string[] Lists = ["audio/x-scpls", "audio/x-mpegurl", "audio/mpegurl", "application/x-mpegurl", "application/vnd.apple.mpegurl", "application/pls+xml"];

    public static async Task<Stream> Find(string link, int height, CancellationToken stop, int depth = 0)
    {
        HttpResponseMessage r;
        try { using var ask = new HttpRequestMessage(HttpMethod.Get, link); ask.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Macintosh)"); ask.Headers.TryAddWithoutValidation("Accept", "*/*"); r = await Web.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop); }
        catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.InvalidResponse or HttpRequestError.ResponseEnded) { return new(link, AudioOnly: true); } // an old radio server ("ICY 200 OK"): VLC speaks that
        catch (HttpRequestException e) { throw new LinkException(e.HttpRequestError switch { HttpRequestError.NameResolutionError => $"“{new Uri(link).Host}” couldn't be found. Check the address and your connection.", HttpRequestError.SecureConnectionError => "A safe connection to that site couldn't be made.", _ => $"“{new Uri(link).Host}” didn't answer." }); }
        catch (TaskCanceledException) when (!stop.IsCancellationRequested) { throw new LinkException($"“{new Uri(link).Host}” took too long to answer."); }
        using (r)
        {
            var kind = r.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? ""; var at = r.RequestMessage?.RequestUri?.AbsoluteUri ?? link; var ext = Path.GetExtension(new Uri(at).AbsolutePath).ToLowerInvariant();
            if (!r.IsSuccessStatusCode) { if (kind == "text/html" && Ytdlp.Find() is not null && depth == 0) return await Ytdlp.Ask(link, height, stop); int c = (int)r.StatusCode; throw new LinkException(c is 404 or 410 ? "There's nothing at that address any more." : c is 401 or 403 ? "That site doesn't let anybody play this without signing in." : $"The site answered with an error ({c})."); }
            string station = r.Headers.TryGetValues("icy-name", out var n) ? n.First() : ""; bool list = Lists.Contains(kind) || ext is ".pls" or ".m3u" or ".m3u8";
            if (list)
            {
                var text = await Start(r, stop); if (text.Contains("#EXT-X-", StringComparison.Ordinal)) return new(at);
                var inside = text.Split('\n').Select(l => l.Trim()).Select(l => l.StartsWith("File", StringComparison.OrdinalIgnoreCase) && l.IndexOf('=') is > 0 and var eq ? l[(eq + 1)..].Trim() : l).FirstOrDefault(Is);
                if (inside is null || depth > 2) throw new LinkException("That list has nothing to play in it."); var title = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("Title1=", StringComparison.OrdinalIgnoreCase))?[7..] ?? "";
                var found = await Find(inside, height, stop, depth + 1); return found.Title.Length == 0 ? found with { Title = title } : found;
            }
            if (kind is "text/html" or "application/xhtml+xml") return await Ytdlp.Ask(link, height, stop);
            if (kind.StartsWith("image/") || kind is "application/pdf" or "application/zip") throw new LinkException("That's not a video or a song.");
            // A radio station: VLC's older reader also hears what it says it's playing (it can't do https).
            if (station.Length > 0 && r.Content.Headers.ContentLength is null && at.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return new("icyx" + at[4..], station, true);
            return new(at, station, kind.StartsWith("audio/") || PlayerEngine.IsAudio("x" + ext));
        }
    }

    /// <summary>The first part of an answer (a list is short; a stream never ends).</summary>
    static async Task<string> Start(HttpResponseMessage r, CancellationToken stop)
    {
        await using var s = await r.Content.ReadAsStreamAsync(stop); var b = new byte[256 * 1024]; int n = 0; while (n < b.Length) { int got = await s.ReadAsync(b.AsMemory(n), stop); if (got == 0) break; n += got; } return Encoding.UTF8.GetString(b, 0, n);
    }
}

/// <summary>yt-dlp, a free program that finds the video in a web page. Only if it's already on this Mac.</summary>
internal static class Ytdlp
{
    /// <summary>For the checks: a stand-in program ("" for none).</summary>
    internal static string? StandIn { get; set; }
    static readonly string[] Places = ["/opt/homebrew/bin/yt-dlp", "/usr/local/bin/yt-dlp", "/opt/local/bin/yt-dlp", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/bin/yt-dlp")];
    public static string? Find() => StandIn is not null || Mac.Quiet ? (StandIn is { Length: > 0 } s ? s : null) : Places.FirstOrDefault(File.Exists);

    public static async Task<Stream> Ask(string page, int height, CancellationToken stop)
    {
        var tool = Find() ?? throw new LinkException("That's a web page, not a video by itself.", needsTool: true); string top = height > 0 ? $"[height<={height}]" : "";
        var i = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false }; i.Environment["PATH"] = "/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin";
        foreach (var a in new[] { "-J", "--no-playlist", "--playlist-items", "1", "--no-warnings", "-f", $"bv*{top}[vcodec^=avc1]+ba[ext=m4a]/bv*{top}+ba/b{top}/b", "--", page }) i.ArgumentList.Add(a);
        using var p = Process.Start(i) ?? throw new LinkException("yt-dlp couldn't be started."); using var both = CancellationTokenSource.CreateLinkedTokenSource(stop); both.CancelAfter(60_000);
        var text = p.StandardOutput.ReadToEndAsync(both.Token); var wrong = p.StandardError.ReadToEndAsync(both.Token);
        try { await p.WaitForExitAsync(both.Token); await text; await wrong; } catch (OperationCanceledException) { try { p.Kill(true); } catch (InvalidOperationException) { } if (stop.IsCancellationRequested) throw; throw new LinkException("The page took too long to open."); }
        if (p.ExitCode != 0) { var why = wrong.Result.Split('\n').LastOrDefault(l => l.StartsWith("ERROR:"))?[6..].Trim() ?? ""; if (why.IndexOf("]") is > 0 and var c) why = why[(c + 1)..].Trim(); if (why.Length > 180) why = why[..180] + "…"; throw new LinkException("No video could be opened on that page" + (why.Length > 0 ? ": " + why : ". yt-dlp may be out of date: “brew upgrade yt-dlp” brings the newest.")); }
        try { return Read(text.Result); } catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { throw new LinkException("No video was found on that page."); }
    }

    internal static Stream Read(string json)
    {
        using var d = JsonDocument.Parse(json); var r = d.RootElement; if (r.TryGetProperty("entries", out var all) && all.ValueKind == JsonValueKind.Array) r = all.EnumerateArray().First(x => x.ValueKind == JsonValueKind.Object);
        static string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        JsonElement picture = r, sound = default; if (r.TryGetProperty("requested_formats", out var f) && f.ValueKind == JsonValueKind.Array && f.GetArrayLength() > 0) { picture = f[0]; if (f.GetArrayLength() > 1) sound = f[1]; } else if (S(r, "url").Length == 0 && r.TryGetProperty("requested_downloads", out var q) && q.GetArrayLength() > 0) picture = q[0];
        var url = S(picture, "url"); if (!Links.Is(url)) throw new KeyNotFoundException(); string? H(string n) => picture.TryGetProperty("http_headers", out var h) && S(h, n) is { Length: > 0 } v && !v.Contains('\n') ? v : null; var subs = new List<(string, string)>();
        if (r.TryGetProperty("subtitles", out var l) && l.ValueKind == JsonValueKind.Object) foreach (var lang in l.EnumerateObject()) { if (lang.Value.ValueKind != JsonValueKind.Array || lang.Name == "live_chat") continue; foreach (var x in lang.Value.EnumerateArray()) if (S(x, "ext") is "vtt" or "srt" && Links.Is(S(x, "url"))) { subs.Add((S(x, "name") is { Length: > 0 } n ? n : lang.Name, S(x, "url"))); break; } if (subs.Count == 40) break; }
        return new(url, S(r, "title"), S(picture, "vcodec") == "none", sound.ValueKind == JsonValueKind.Object && Links.Is(S(sound, "url")) ? S(sound, "url") : null, H("User-Agent"), H("Referer"), subs);
    }
}
