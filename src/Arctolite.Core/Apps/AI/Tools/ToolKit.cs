using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>
/// The usual shape of a built-in tool: fixed facts plus <see cref="Match"/> and <see cref="RunAsync"/>.
/// <see cref="Busy"/> is the step shown while it runs ("Checking the weather…").
/// </summary>
public abstract class AITool : IAITool
{
    public abstract string Key { get; }
    public abstract string Name { get; }
    public abstract string Category { get; }
    public abstract string Description { get; }
    public abstract string Example { get; }
    public virtual bool UsesInternet => false;
    public virtual bool OnByDefault => true;
    /// <summary>What the step line says while it runs.</summary>
    public virtual string Busy => "Using " + Name.ToLowerInvariant() + "…";
    public abstract double Match(string question);
    public abstract Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct);

    /// <summary>
    /// For "/key input" when the input alone isn't a question this tool recognises: the input phrased the way the tool
    /// reads it ("Paris" → "weather in Paris"). Null = pass the input unchanged.
    /// </summary>
    public virtual string? AsQuestion(string input) => null;

    /// <summary>An instant answer (no model): the card is the whole answer.</summary>
    protected ToolOutput Instant(string title, string text, string? markdown = null, string? url = null) =>
        new(Key, title, ToolText.Clip(text), markdown ?? text, url, Instant: true);

    /// <summary>A source for the model: compact facts plus a card.</summary>
    protected ToolOutput Source(string title, string text, string markdown, string? url) =>
        new(Key, title, ToolText.Clip(text), markdown, url);

    public override string ToString() => Key;
}

/// <summary>
/// Tools whose match depends on more than the words: the attached documents (CSV, spreadsheets) or the settings
/// (weather without a named place only counts when a home place is set). The router calls this instead of <see cref="IAITool.Match"/>.
/// </summary>
public interface IContextMatch
{
    double Match(string question, AISettings settings, IReadOnlyList<AIDocument>? documents);
}

/// <summary>A provider asked us to slow down (429) or is cooling off after one.</summary>
public sealed class ToolBackoffException(string host) : Exception(host + " asked us to slow down; trying again later.");

/// <summary>
/// HTTP for tools: a descriptive User-Agent on every request, a size cap, and per-host back-off after 429 / 503 /
/// GitHub's rate-limit 403 (honouring Retry-After and X-RateLimit-Reset).
/// </summary>
public static class ToolHttp
{
    public const string UserAgent = "ArctoliteAI/2.2 (+https://github.com/arctolite)";
    const int MaxBytes = 4 * 1024 * 1024;
    static readonly ConcurrentDictionary<string, DateTimeOffset> Backoff = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Forgets every back-off (tests).</summary>
    public static void Reset() => Backoff.Clear();

    /// <summary>Stops requests to a host for a while (a tool saw it refuse us).</summary>
    public static void BackOff(string host, TimeSpan time) => Backoff[host] = DateTimeOffset.UtcNow + time;

    public static bool CoolingDown(string host, DateTimeOffset now) => Backoff.TryGetValue(host, out var until) && until > now;

    /// <summary>The body, or null for 404 / 410 (not found). Throws for other failures (the router skips the tool).</summary>
    public static async Task<string?> GetStringAsync(ToolContext ctx, string url, CancellationToken ct, string accept = "application/json", IEnumerable<(string, string)>? headers = null)
    {
        var uri = new Uri(url);
        if (CoolingDown(uri.Host, DateTimeOffset.UtcNow)) throw new ToolBackoffException(uri.Host);
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.TryAddWithoutValidation("Accept", accept);
        if (headers is not null) foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, v);
        using var resp = await ctx.Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
        if (resp.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable
            || resp.StatusCode == HttpStatusCode.Forbidden && resp.Headers.TryGetValues("X-RateLimit-Remaining", out var rem) && rem.FirstOrDefault() == "0")
        {
            Backoff[uri.Host] = DateTimeOffset.UtcNow + RetryAfter(resp);
            throw new ToolBackoffException(uri.Host);
        }
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[16384];
        int n;
        while ((n = await stream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > MaxBytes) break;
        }
        var charset = resp.Content.Headers.ContentType?.CharSet;
        Encoding enc = Encoding.UTF8;
        try { if (!string.IsNullOrEmpty(charset)) enc = Encoding.GetEncoding(charset.Trim('"')); } catch (ArgumentException) { }
        return enc.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    public static async Task<JsonDocument?> GetJsonAsync(ToolContext ctx, string url, CancellationToken ct, IEnumerable<(string, string)>? headers = null)
    {
        var s = await GetStringAsync(ctx, url, ct, "application/json", headers).ConfigureAwait(false);
        if (s is null) return null;
        try { return JsonDocument.Parse(s); }
        catch (JsonException) { return null; }
    }

    static TimeSpan RetryAfter(HttpResponseMessage resp)
    {
        if (resp.Headers.RetryAfter is RetryConditionHeaderValue ra)
        {
            if (ra.Delta is { } d) return Clamp(d);
            if (ra.Date is { } at) return Clamp(at - DateTimeOffset.UtcNow);
        }
        if (resp.Headers.TryGetValues("X-RateLimit-Reset", out var reset) && long.TryParse(reset.FirstOrDefault(), out var unix))
            return Clamp(DateTimeOffset.FromUnixTimeSeconds(unix) - DateTimeOffset.UtcNow);
        return TimeSpan.FromMinutes(2);
    }

    static TimeSpan Clamp(TimeSpan t) => t < TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : t > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : t;

    public static string Q(string s) => Uri.EscapeDataString(s);
}

/// <summary>Results that rarely change (places, countries, holidays), kept in memory for the session.</summary>
public static class ToolCache
{
    static readonly ConcurrentDictionary<string, (DateTimeOffset Until, object? Value)> Items = new(StringComparer.OrdinalIgnoreCase);
    const int MaxItems = 2000;

    public static void Clear() => Items.Clear();

    /// <summary>The cached value, or <paramref name="load"/>'s (cached when not null).</summary>
    public static async Task<T?> GetAsync<T>(string key, TimeSpan ttl, Func<Task<T?>> load) where T : class
    {
        var now = DateTimeOffset.UtcNow;
        if (Items.TryGetValue(key, out var hit) && hit.Until > now) return hit.Value as T;
        var v = await load().ConfigureAwait(false);
        if (v is not null)
        {
            if (Items.Count > MaxItems) Items.Clear();
            Items[key] = (now + ttl, v);
        }
        return v;
    }
}

/// <summary>Small helpers for reading questions and writing answers.</summary>
public static class ToolText
{
    /// <summary>About 350 tokens: what one tool may hand the model.</summary>
    public const int MaxChars = 1400;

    public static string Clip(string s, int max = MaxChars)
    {
        s = s.Trim();
        if (s.Length <= max) return s;
        int cut = s.LastIndexOfAny(new[] { '\n', '.', ' ' }, max - 1);
        return s[..(cut > max / 2 ? cut : max)].TrimEnd() + "…";
    }

    /// <summary>The question without its "?" and wrapping spaces, lower case.</summary>
    public static string Norm(string q) => q.Trim().TrimEnd('?', '!', '.', ' ').Replace('’', '\'').ToLowerInvariant();

    public static string Num(double v, int decimals = 2) =>
        double.IsFinite(v) ? Math.Round(v, decimals).ToString("#,0." + new string('#', Math.Max(0, decimals)), CultureInfo.InvariantCulture) : "—";

    public static string Num(decimal v, int decimals = 4) =>
        Math.Round(v, decimals).ToString("#,0." + new string('#', Math.Max(0, decimals)), CultureInfo.InvariantCulture);

    /// <summary>Escapes Markdown table cells.</summary>
    public static string Cell(string? s) => (s ?? "").Replace("|", "\\|").Replace("\n", " ").Replace("\r", "");

    /// <summary>A two-column Markdown table.</summary>
    public static string Table(IEnumerable<(string Key, string Value)> rows, string left = "", string right = "")
    {
        var sb = new StringBuilder();
        sb.Append("| ").Append(left).Append(" | ").Append(right).Append(" |\n|---|---|\n");
        foreach (var (k, v) in rows) sb.Append("| ").Append(Cell(k)).Append(" | ").Append(Cell(v)).Append(" |\n");
        return sb.ToString();
    }

    /// <summary>Plain "Key: value" lines for the model.</summary>
    public static string Lines(IEnumerable<(string Key, string Value)> rows) =>
        string.Join("\n", rows.Where(r => !string.IsNullOrWhiteSpace(r.Value)).Select(r => r.Key + ": " + r.Value));

    /// <summary>Text wrapped in a code block (with a longer fence when the text has one).</summary>
    public static string Code(string text, string lang = "")
    {
        var fence = text.Contains("```") ? "````" : "```";
        return fence + lang + "\n" + text + "\n" + fence;
    }

    /// <summary>Plain text from a bit of HTML (Wikipedia snippets, descriptions).</summary>
    public static string StripTags(string? html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        var sb = new StringBuilder(html.Length);
        bool tag = false;
        foreach (var c in html)
        {
            if (c == '<') tag = true;
            else if (c == '>') { tag = false; sb.Append(' '); }
            else if (!tag) sb.Append(c);
        }
        return System.Text.RegularExpressions.Regex.Replace(WebUtility.HtmlDecode(sb.ToString()), @"\s+", " ").Trim();
    }

    /// <summary>Removes a leading phrase like "what is", "calculate", "please" (each tried once, in order).</summary>
    public static string StripLead(string s, params string[] leads)
    {
        s = s.Trim();
        bool again = true;
        while (again)
        {
            again = false;
            foreach (var l in leads)
                if (s.StartsWith(l + " ", StringComparison.OrdinalIgnoreCase) || s.Equals(l, StringComparison.OrdinalIgnoreCase))
                {
                    s = s[l.Length..].TrimStart(' ', ':', ',');
                    again = true;
                }
        }
        return s;
    }

    public static string Plural(long n, string one, string? many = null) => n.ToString("#,0", CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many ?? one + "s");

    public static string Language(string culture)
    {
        var dash = culture.IndexOf('-');
        var lang = (dash > 0 ? culture[..dash] : culture).ToLowerInvariant();
        return lang.Length is 2 or 3 ? lang : "en";
    }

    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        } : null;

    public static double Dbl(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble()
        : e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var s) && s.ValueKind == JsonValueKind.String && double.TryParse(s.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d
        : double.NaN;

    public static JsonElement Prop(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;

    public static IEnumerable<JsonElement> Items(this JsonElement e) =>
        e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : Enumerable.Empty<JsonElement>();

    public static IEnumerable<JsonElement> Items(this JsonElement e, string name) => e.Prop(name).Items();
}
