using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace Arctolite.Services.Browser;

/// <summary>
/// Free translation for Arctolite Browser, through Google Translate:
///  • Whole pages open through Google's translation proxy (translate.goog). It works on any page and needs no script inside the page (so sites' content-security rules can't block it), and links
///    you follow stay translated. Signed-in pages show their signed-out version there.
///  • A selection is sent to the free endpoint the Translate widget uses and shown in a small sheet.
/// </summary>
public static class Translator
{
    /// <summary>For the checks: answers instead of the internet (set before the first translation).</summary>
    internal static HttpMessageHandler? Wire { get; set; }
    static HttpClient? _http; static HttpClient Http => _http ??= new(Wire ?? new SocketsHttpHandler()) { Timeout = TimeSpan.FromSeconds(12) };

    /// <summary>Common languages for the setting (Google's codes).</summary>
    public static readonly (string code, string name)[] Languages =
    {
        ("en", "English"), ("es", "Español"), ("fr", "Français"), ("de", "Deutsch"), ("it", "Italiano"), ("pt", "Português"), ("nl", "Nederlands"),
        ("sv", "Svenska"), ("da", "Dansk"), ("no", "Norsk"), ("fi", "Suomi"), ("pl", "Polski"), ("cs", "Čeština"), ("hu", "Magyar"), ("ro", "Română"),
        ("el", "Ελληνικά"), ("tr", "Türkçe"), ("ru", "Русский"), ("uk", "Українська"), ("ar", "العربية"), ("he", "עברית"), ("hi", "हिन्दी"),
        ("th", "ไทย"), ("vi", "Tiếng Việt"), ("id", "Bahasa Indonesia"), ("ja", "日本語"), ("ko", "한국어"), ("zh-CN", "中文（简体）"), ("zh-TW", "中文（繁體）"),
    };

    /// <summary>The language to translate to: the setting, or this Mac's language.</summary>
    public static string Target(string setting) => setting.Length > 0 ? setting : FromCulture(CultureInfo.CurrentUICulture);

    /// <summary>Google's code for a language of the Mac's (Chinese keeps its script: zh-CN or zh-TW).</summary>
    public static string FromCulture(CultureInfo c)
    {
        var two = c.TwoLetterISOLanguageName;
        if (two == "zh") return c.Name.Contains("Hant", StringComparison.OrdinalIgnoreCase) || c.Name.EndsWith("TW", StringComparison.OrdinalIgnoreCase) || c.Name.EndsWith("HK", StringComparison.OrdinalIgnoreCase) || c.Name.EndsWith("MO", StringComparison.OrdinalIgnoreCase) ? "zh-TW" : "zh-CN";
        if (two == "nb" || two == "nn") return "no";
        return two is "iv" or "" ? "en" : two;
    }

    public static string NameOf(string code)
    {
        foreach (var (c, n) in Languages) if (c.Equals(code, StringComparison.OrdinalIgnoreCase)) return n;
        try { return CultureInfo.GetCultureInfo(code).NativeName; } catch { return code; }
    }

    /// <summary>The address of a page translated by Google's proxy.</summary>
    public static string PageUrl(string url, string lang) =>
        $"https://translate.google.com/translate?sl=auto&tl={Uri.EscapeDataString(lang)}&hl={Uri.EscapeDataString(lang)}&u={Uri.EscapeDataString(url)}";

    /// <summary>This address is a page shown through Google's translation proxy.</summary>
    public static bool IsTranslated(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Host.EndsWith(".translate.goog", StringComparison.OrdinalIgnoreCase) ||
        u.Host.Equals("translate.google.com", StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.StartsWith("/translate", StringComparison.Ordinal));

    /// <summary>
    /// The original address of a translate.goog page: "www-example-com.translate.goog" is www.example.com (a single
    /// dash was a dot, a double dash a dash) and Google's own _x_tr_ settings are dropped. Null if it isn't one.
    /// </summary>
    public static string? OriginalUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !u.Host.EndsWith(".translate.goog", StringComparison.OrdinalIgnoreCase)) return null;
        var label = u.Host[..^".translate.goog".Length];
        var host = label.Replace("--", "\u0001").Replace('-', '.').Replace('\u0001', '-');
        var query = string.Join("&", u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("_x_tr_", StringComparison.Ordinal)));
        return $"https://{host}{u.AbsolutePath}{(query.Length > 0 ? "?" + query : "")}{u.Fragment}";
    }

    /// <summary>Translates a piece of text. Null (with a reason) when the service can't be reached.</summary>
    public static async Task<(string? text, string? from, string? problem)> TextAsync(string text, string lang, CancellationToken ct = default)
    {
        text = text.Trim();
        if (text.Length == 0) return (null, null, "Nothing to translate.");
        if (text.Length > 5000) text = text[..5000];
        try
        {
            const string endpoint = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&dt=t";
            HttpResponseMessage response;
            var q = Uri.EscapeDataString(text);
            if (q.Length < 1800) response = await Http.GetAsync($"{endpoint}&tl={Uri.EscapeDataString(lang)}&q={q}", ct);
            else response = await Http.PostAsync($"{endpoint}&tl={Uri.EscapeDataString(lang)}", new FormUrlEncodedContent(new Dictionary<string, string> { ["q"] = text }), ct);
            using (response)
            {
                if ((int)response.StatusCode == 429) return (null, null, "The translation service is busy. Try again in a minute.");
                if (!response.IsSuccessStatusCode) return (null, null, $"The translation service said no ({(int)response.StatusCode}).");
                var (result, from) = Parse(await response.Content.ReadAsStringAsync(ct));
                return result is null ? (null, null, "The translation came back empty.") : (result, from, null);
            }
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return (null, null, "The translation service didn't answer. Check your connection."); }
        catch (HttpRequestException) { return (null, null, "Couldn't reach the translation service. Check your connection."); }
        catch (Exception ex) { return (null, null, "Couldn't translate it: " + ex.Message); }
    }

    /// <summary>
    /// Reads the endpoint's answer: [[["translated","original",…],…], null, "detected language", …]. The text comes in
    /// sentence pieces, joined back together.
    /// </summary>
    public static (string? text, string? from) Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0 || root[0].ValueKind != JsonValueKind.Array) return (null, null);
            var sb = new System.Text.StringBuilder();
            foreach (var piece in root[0].EnumerateArray())
                if (piece.ValueKind == JsonValueKind.Array && piece.GetArrayLength() > 0 && piece[0].ValueKind == JsonValueKind.String) sb.Append(piece[0].GetString());
            string? from = root.GetArrayLength() > 2 && root[2].ValueKind == JsonValueKind.String ? root[2].GetString() : null;
            var text = sb.ToString();
            return (text.Length > 0 ? text : null, from);
        }
        catch { return (null, null); }
    }
}
