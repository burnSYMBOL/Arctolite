using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Center;

/// <summary>A paste site Arctolite Center's Share tile knows about, and whether it can be used.</summary>
/// <param name="Supported">False: a documented way to make a paste at a custom address (without a key) wasn't found, or the site's terms or robots.txt don't allow programs.</param>
public sealed record PasteServiceInfo(string Id, string Name, string Host, bool Supported, string Note);

/// <summary>
/// The paste sites considered for Share. Only rentry.co has a documented, keyless API with custom addresses and edit
/// codes (https://github.com/radude/rentry). The others were checked (December 2026) and left out; see the notes.
/// </summary>
public static class PasteServices
{
    public const string Rentry = "rentry";

    public static readonly IReadOnlyList<PasteServiceInfo> All = new PasteServiceInfo[]
    {
        new(Rentry, "rentry.co", "rentry.co", true,
            "Documented API (/api/new, /api/edit) with custom addresses and edit codes, no key. About 10 new pages a minute per IP."),
        new("pasteto", "paste.to", "paste.to", false,
            "A PrivateBin server: pastes are encrypted in the browser and get random addresses (no custom address), and its robots.txt disallows all programs."),
        new("fluffle", "fluffle.cc", "fluffle.cc", false,
            "No public API is documented, and the site sits behind a bot check."),
        new("yasosu", "yaso.su", "yaso.su", false,
            "No public API is documented, and its robots.txt disallows programs everywhere except the home and about pages."),
    };

    public static PasteServiceInfo? Get(string? id) => All.FirstOrDefault(s => s.Id == id);
    public static IEnumerable<PasteServiceInfo> Usable => All.Where(s => s.Supported);
}

/// <summary>Share tile settings (in Arctolite Center's settings file). The edit code isn't here: it's kept encrypted (DPAPI).</summary>
public sealed class ShareSettings
{
    public string Service { get; set; } = PasteServices.Rentry;
    /// <summary>The custom address, e.g. "ryan-laptop" for rentry.co/ryan-laptop. Empty: not set up yet.</summary>
    public string Slug { get; set; } = "";
    /// <summary>Put the text in a code block, so it shows (and copies) exactly as sent instead of as Markdown.</summary>
    public bool Exact { get; set; } = true;
    /// <summary>The user has read that pastes are public to anyone who knows the address.</summary>
    public bool Agreed { get; set; }
    /// <summary>The last address shared to (shown with its QR code when the sheet opens).</summary>
    public string? LastUrl { get; set; }
    public DateTime? LastSharedUtc { get; set; }
}

/// <summary>Custom addresses (slugs), edit codes and the text sent (pure).</summary>
public static partial class PasteShareText
{
    /// <summary>rentry.co refuses more than this.</summary>
    public const int MaxChars = 200_000;
    public const int MinSlug = 2, MaxSlug = 100;

    [GeneratedRegex("^[A-Za-z0-9_-]+$")] private static partial Regex SlugChars();

    /// <summary>Why the address can't be used (null when it's fine). rentry.co: 2–100 letters, digits, _ or -.</summary>
    public static string? SlugProblem(string? slug)
    {
        slug = slug?.Trim() ?? "";
        if (slug.Length == 0) return "Choose an address first.";
        if (slug.Length < MinSlug) return "The address needs at least 2 characters.";
        if (slug.Length > MaxSlug) return "The address can be at most 100 characters.";
        if (!SlugChars().IsMatch(slug)) return "Use only letters, digits, - and _ in the address.";
        return null;
    }

    /// <summary>A suggested address from the PC's name ("RYAN-LAPTOP" → "ryan-laptop-k3"), with a short random end so it's unlikely to be taken.</summary>
    public static string SuggestSlug(string? machineName, string? suffix = null)
    {
        var sb = new StringBuilder();
        foreach (var c in (machineName ?? "").ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var name = sb.ToString().Trim('-');
        if (name.Length < 2) name = "my-pc";
        if (name.Length > 40) name = name[..40].TrimEnd('-');
        suffix ??= Random(4);
        return name + "-" + suffix;
    }

    const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789"; // no 0/o, 1/l/i

    static string Random(int n)
    {
        var sb = new StringBuilder(n);
        for (int i = 0; i < n; i++) sb.Append(Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);
        return sb.ToString();
    }

    /// <summary>A strong edit code (rentry.co refuses weak ones): four groups of five random characters, about 98 bits.</summary>
    public static string NewEditCode() => string.Join("-", Enumerable.Range(0, 4).Select(_ => Random(5)));

    /// <summary>
    /// The page's text. <paramref name="exact"/>: in a fenced code block (the fence longer than any run of backticks in
    /// the text), so it shows and copies exactly as sent; otherwise as Markdown.
    /// </summary>
    public static string Body(string text, bool exact)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (!exact) return text;
        int longest = 0, run = 0;
        foreach (var c in text) { run = c == '`' ? run + 1 : 0; longest = Math.Max(longest, run); }
        var fence = new string('`', Math.Max(3, longest + 1));
        return fence + "\n" + text.TrimEnd('\n') + "\n" + fence;
    }
}

public enum PasteStatus { Ok, NotFound, Invalid, WrongCode, Taken, RateLimited, Locked, Unavailable, Failed }

/// <summary>What a paste site said. <paramref name="Url"/>: the page's address on success.</summary>
public sealed record PasteResult(PasteStatus Status, string Message, string? Url = null, string? CaptchaUrl = null)
{
    public bool Ok => Status == PasteStatus.Ok;
}

/// <summary>A share that finished: the result, the edit code now in use (keep it), and whether the page was new.</summary>
public sealed record ShareOutcome(PasteResult Result, string? EditCode, bool Created);

/// <summary>rentry.co's API (https://github.com/radude/rentry#usage-api): request building and response parsing (pure).</summary>
public static partial class RentryApi
{
    public const string Base = "https://rentry.co";

    public static string PageUrl(string slug) => Base + "/" + slug.Trim();

    /// <summary>POST /api/new: a page at a custom address with an edit code.</summary>
    public static (string Url, List<KeyValuePair<string, string>> Form) NewRequest(string slug, string editCode, string text) =>
        (Base + "/api/new", new()
        {
            new("url", slug.Trim()),
            new("edit_code", editCode),
            new("text", text),
        });

    /// <summary>POST /api/edit/[url]: the page's text replaced, its metadata kept (upsert).</summary>
    public static (string Url, List<KeyValuePair<string, string>> Form) EditRequest(string slug, string editCode, string text) =>
        (Base + "/api/edit/" + Uri.EscapeDataString(slug.Trim()), new()
        {
            new("edit_code", editCode),
            new("text", text),
            new("update_mode", "upsert"),
        });

    [GeneratedRegex(@"already|taken|exists|in use|not available", RegexOptions.IgnoreCase)] private static partial Regex TakenWords();
    [GeneratedRegex(@"invalid (edit|modify) code", RegexOptions.IgnoreCase)] private static partial Regex WrongCodeWords();

    /// <summary>
    /// The JSON every endpoint answers with (always HTTP 200; the real status is the body's "status" string):
    /// 200 ok, 400 invalid (details in "errors"), 403, 404 no such page, 429 rate limit or captcha ("captcha_url"), 503.
    /// </summary>
    public static PasteResult Parse(string json, string slug, bool creating)
    {
        JsonElement root;
        try { root = JsonDocument.Parse(json).RootElement; }
        catch (JsonException) { return new(PasteStatus.Failed, "rentry.co sent an answer that couldn't be read."); }
        if (root.ValueKind != JsonValueKind.Object) return new(PasteStatus.Failed, "rentry.co sent an answer that couldn't be read.");
        string Str(string name) => root.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            _ => "",
        } : "";
        var status = Str("status");
        var content = Str("content").Trim();
        var errors = Str("errors").Trim();
        var captcha = Str("captcha_url");
        var errorCode = Str("error_code");
        switch (status)
        {
            case "200":
                var url = Str("url");
                if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) url = PageUrl(slug);
                return new(PasteStatus.Ok, creating ? "Shared to a new page." : "Updated.", url);
            case "404":
                return new(PasteStatus.NotFound, $"rentry.co/{slug} doesn't exist yet.");
            case "429" when captcha.Length > 0:
                return new(PasteStatus.Locked, $"rentry.co/{slug} is locked for up to an hour after wrong edit codes. Open {captcha} in your browser to unlock it.", CaptchaUrl: captcha);
            case "429":
                return new(PasteStatus.RateLimited, "rentry.co asked to slow down. Try again in a minute.");
            case "503":
                return new(PasteStatus.Unavailable, "rentry.co is unavailable right now. Try again later.");
            case "403":
                return new(PasteStatus.Failed, "rentry.co refused: " + (content.Length > 0 ? content : "access denied") + ".");
            case "400":
                var all = content + " " + errors;
                if (WrongCodeWords().IsMatch(all))
                    return new(PasteStatus.WrongCode, $"The edit code for rentry.co/{slug} isn't right. Enter the right one in Share settings (three wrong tries lock the page for an hour).", CaptchaUrl: captcha.Length > 0 ? captcha : null);
                if (creating && TakenWords().IsMatch(all))
                    return new(PasteStatus.Taken, $"rentry.co/{slug} already belongs to someone. Pick another address, or enter its edit code if it's yours.");
                if (errorCode == "edit_code_too_weak")
                    return new(PasteStatus.Invalid, "rentry.co says the edit code is too weak. Use a longer one.");
                return new(PasteStatus.Invalid, "rentry.co didn't accept that: " + Tidy(content.Length > 0 && content != "Invalid data" ? content : errors));
            default:
                return new(PasteStatus.Failed, "rentry.co answered something unexpected" + (content.Length > 0 ? ": " + Tidy(content) : "."));
        }
    }

    static string Tidy(string s)
    {
        s = s.Replace("This field is required.", "").Trim();
        if (s.Length == 0) return "something was missing.";
        if (s.Length > 240) s = s[..240] + "…";
        return s;
    }
}

/// <summary>
/// Shares text to one fixed rentry.co address: updates the page with the edit code it has, makes the page when it
/// doesn't exist yet (with a new strong edit code), and never guesses codes (three wrong ones lock a page for an hour).
/// Requests are spaced at least <see cref="MinInterval"/> apart and stop for a minute after a rate-limit answer.
/// Safe to call from any thread (one share at a time).
/// </summary>
public sealed class PasteClient
{
    readonly HttpClient _http;
    readonly Func<DateTime> _now;
    readonly SemaphoreSlim _gate = new(1, 1);
    DateTime _last = DateTime.MinValue, _blockedUntil = DateTime.MinValue;

    /// <summary>rentry.co allows about 10 new pages a minute per IP: one request every 6 s at most stays well under.</summary>
    public TimeSpan MinInterval { get; init; } = TimeSpan.FromSeconds(6);
    public TimeSpan RateLimitPause { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>Waits between requests (tests replace it).</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    public PasteClient(HttpClient http, Func<DateTime>? now = null)
    {
        _http = http;
        _now = now ?? (() => DateTime.UtcNow);
    }

    public async Task<ShareOutcome> ShareAsync(string slug, string? editCode, string text, CancellationToken ct = default)
    {
        slug = slug.Trim();
        if (PasteShareText.SlugProblem(slug) is { } bad) return new(new(PasteStatus.Invalid, bad), editCode, false);
        if (string.IsNullOrWhiteSpace(text)) return new(new(PasteStatus.Invalid, "There's no text to share."), editCode, false);
        if (text.Length > PasteShareText.MaxChars) return new(new(PasteStatus.Invalid, $"That's too long to share ({text.Length:N0} characters; rentry.co takes up to {PasteShareText.MaxChars:N0})."), editCode, false);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var wait = _blockedUntil - _now();
            if (wait > TimeSpan.Zero)
                return new(new(PasteStatus.RateLimited, $"rentry.co asked to slow down. Try again in {Math.Ceiling(wait.TotalSeconds)} s."), editCode, false);
            if (!string.IsNullOrEmpty(editCode))
            {
                var (url, form) = RentryApi.EditRequest(slug, editCode, text);
                var r = await Post(url, form, slug, creating: false, ct).ConfigureAwait(false);
                if (r.Status != PasteStatus.NotFound) return new(r, editCode, false);
                // Not there (deleted, or never made): make it with the same code.
                var (nu, nf) = RentryApi.NewRequest(slug, editCode, text);
                var n = await Post(nu, nf, slug, creating: true, ct).ConfigureAwait(false);
                return new(n, editCode, n.Ok);
            }
            var code = PasteShareText.NewEditCode();
            var (u, f) = RentryApi.NewRequest(slug, code, text);
            var made = await Post(u, f, slug, creating: true, ct).ConfigureAwait(false);
            return made.Ok ? new(made, code, true) : new(made, null, false);
        }
        finally { _gate.Release(); }
    }

    async Task<PasteResult> Post(string url, List<KeyValuePair<string, string>> form, string slug, bool creating, CancellationToken ct)
    {
        var gap = _last + MinInterval - _now();
        if (gap > TimeSpan.Zero) await Delay(gap, ct).ConfigureAwait(false);
        _last = _now();
        string body;
        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var resp = await _http.PostAsync(url, content, ct).ConfigureAwait(false);
            if ((int)resp.StatusCode == 429) { _blockedUntil = _now() + RateLimitPause; return new(PasteStatus.RateLimited, "rentry.co asked to slow down. Try again in a minute."); }
            if ((int)resp.StatusCode >= 500) return new(PasteStatus.Unavailable, $"rentry.co is unavailable right now (HTTP {(int)resp.StatusCode}). Try again later.");
            body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return new(PasteStatus.Unavailable, "rentry.co didn't answer in time. Check the connection and try again."); }
        catch (HttpRequestException ex) { return new(PasteStatus.Unavailable, "Couldn't reach rentry.co: " + ex.Message); }
        var r = RentryApi.Parse(body, slug, creating);
        if (r.Status == PasteStatus.RateLimited) _blockedUntil = _now() + RateLimitPause;
        return r;
    }
}
