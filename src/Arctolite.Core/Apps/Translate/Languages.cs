using System.Globalization;

namespace Arctolite.Core.Apps.Translate;

/// <summary>
/// A language Arctolite Translate knows about. <see cref="Code"/> is the code Mozilla's translation models use (BCP-47:
/// "de", "zh-Hans", "nb"); <see cref="SpeechTag"/> is the tag to ask Windows for voices and speech recognition in that
/// language ("de-DE", "zh-CN", "nb-NO"); <see cref="Script"/> is the writing system the detector expects.
/// </summary>
public sealed record TranslateLanguage(string Code, string Name, string Native, string SpeechTag, LanguageScript Script);

/// <summary>The writing systems the language detector tells apart.</summary>
public enum LanguageScript { Latin, Cyrillic, Greek, Arabic, Hebrew, Devanagari, Bengali, Gujarati, Kannada, Malayalam, Tamil, Telugu, Thai, Han, Japanese, Hangul }

public static class TranslateLanguages
{
    /// <summary>English: every translation goes to or from it, or through it (de → en → fr). Needs no download.</summary>
    public const string Pivot = "en";

    /// <summary>
    /// Every language Firefox's translation models cover (December 2026), in English alphabetical order. The model list
    /// decides which of them can actually be downloaded: a language missing here still works, named by its code.
    /// </summary>
    public static readonly IReadOnlyList<TranslateLanguage> All = new TranslateLanguage[]
    {
        new("af", "Afrikaans", "Afrikaans", "af-ZA", LanguageScript.Latin),
        new("sq", "Albanian", "Shqip", "sq-AL", LanguageScript.Latin),
        new("ar", "Arabic", "العربية", "ar-SA", LanguageScript.Arabic),
        new("az", "Azerbaijani", "Azərbaycan", "az-Latn-AZ", LanguageScript.Latin),
        new("eu", "Basque", "Euskara", "eu-ES", LanguageScript.Latin),
        new("be", "Belarusian", "Беларуская", "be-BY", LanguageScript.Cyrillic),
        new("bn", "Bengali", "বাংলা", "bn-IN", LanguageScript.Bengali),
        new("bs", "Bosnian", "Bosanski", "bs-Latn-BA", LanguageScript.Latin),
        new("bg", "Bulgarian", "Български", "bg-BG", LanguageScript.Cyrillic),
        new("ca", "Catalan", "Català", "ca-ES", LanguageScript.Latin),
        new("zh-Hans", "Chinese (Simplified)", "中文（简体）", "zh-CN", LanguageScript.Han),
        new("zh-Hant", "Chinese (Traditional)", "中文（繁體）", "zh-TW", LanguageScript.Han),
        new("hr", "Croatian", "Hrvatski", "hr-HR", LanguageScript.Latin),
        new("cs", "Czech", "Čeština", "cs-CZ", LanguageScript.Latin),
        new("da", "Danish", "Dansk", "da-DK", LanguageScript.Latin),
        new("nl", "Dutch", "Nederlands", "nl-NL", LanguageScript.Latin),
        new("en", "English", "English", "en-US", LanguageScript.Latin),
        new("et", "Estonian", "Eesti", "et-EE", LanguageScript.Latin),
        new("tl", "Filipino", "Filipino", "fil-PH", LanguageScript.Latin),
        new("fi", "Finnish", "Suomi", "fi-FI", LanguageScript.Latin),
        new("fr", "French", "Français", "fr-FR", LanguageScript.Latin),
        new("gl", "Galician", "Galego", "gl-ES", LanguageScript.Latin),
        new("de", "German", "Deutsch", "de-DE", LanguageScript.Latin),
        new("el", "Greek", "Ελληνικά", "el-GR", LanguageScript.Greek),
        new("gu", "Gujarati", "ગુજરાતી", "gu-IN", LanguageScript.Gujarati),
        new("he", "Hebrew", "עברית", "he-IL", LanguageScript.Hebrew),
        new("hi", "Hindi", "हिन्दी", "hi-IN", LanguageScript.Devanagari),
        new("hu", "Hungarian", "Magyar", "hu-HU", LanguageScript.Latin),
        new("is", "Icelandic", "Íslenska", "is-IS", LanguageScript.Latin),
        new("id", "Indonesian", "Bahasa Indonesia", "id-ID", LanguageScript.Latin),
        new("it", "Italian", "Italiano", "it-IT", LanguageScript.Latin),
        new("ja", "Japanese", "日本語", "ja-JP", LanguageScript.Japanese),
        new("kn", "Kannada", "ಕನ್ನಡ", "kn-IN", LanguageScript.Kannada),
        new("ko", "Korean", "한국어", "ko-KR", LanguageScript.Hangul),
        new("lv", "Latvian", "Latviešu", "lv-LV", LanguageScript.Latin),
        new("lt", "Lithuanian", "Lietuvių", "lt-LT", LanguageScript.Latin),
        new("ms", "Malay", "Bahasa Melayu", "ms-MY", LanguageScript.Latin),
        new("ml", "Malayalam", "മലയാളം", "ml-IN", LanguageScript.Malayalam),
        new("mt", "Maltese", "Malti", "mt-MT", LanguageScript.Latin),
        new("mr", "Marathi", "मराठी", "mr-IN", LanguageScript.Devanagari),
        new("nb", "Norwegian Bokmål", "Norsk bokmål", "nb-NO", LanguageScript.Latin),
        new("nn", "Norwegian Nynorsk", "Norsk nynorsk", "nn-NO", LanguageScript.Latin),
        new("fa", "Persian", "فارسی", "fa-IR", LanguageScript.Arabic),
        new("pl", "Polish", "Polski", "pl-PL", LanguageScript.Latin),
        new("pt", "Portuguese", "Português", "pt-BR", LanguageScript.Latin),
        new("ro", "Romanian", "Română", "ro-RO", LanguageScript.Latin),
        new("ru", "Russian", "Русский", "ru-RU", LanguageScript.Cyrillic),
        new("sr", "Serbian", "Српски", "sr-Cyrl-RS", LanguageScript.Cyrillic),
        new("sk", "Slovak", "Slovenčina", "sk-SK", LanguageScript.Latin),
        new("sl", "Slovenian", "Slovenščina", "sl-SI", LanguageScript.Latin),
        new("es", "Spanish", "Español", "es-ES", LanguageScript.Latin),
        new("sv", "Swedish", "Svenska", "sv-SE", LanguageScript.Latin),
        new("ta", "Tamil", "தமிழ்", "ta-IN", LanguageScript.Tamil),
        new("te", "Telugu", "తెలుగు", "te-IN", LanguageScript.Telugu),
        new("th", "Thai", "ไทย", "th-TH", LanguageScript.Thai),
        new("tr", "Turkish", "Türkçe", "tr-TR", LanguageScript.Latin),
        new("uk", "Ukrainian", "Українська", "uk-UA", LanguageScript.Cyrillic),
        new("ur", "Urdu", "اردو", "ur-PK", LanguageScript.Arabic),
        new("ug", "Uyghur", "ئۇيغۇرچە", "ug-CN", LanguageScript.Arabic),
        new("vi", "Vietnamese", "Tiếng Việt", "vi-VN", LanguageScript.Latin),
    };

    static readonly Dictionary<string, TranslateLanguage> ByCode = All.ToDictionary(l => l.Code, StringComparer.OrdinalIgnoreCase);

    public static TranslateLanguage? Find(string? code) => code is not null && ByCode.TryGetValue(code, out var l) ? l : null;

    /// <summary>The English name ("German"), or the code itself for a language this list doesn't know.</summary>
    public static string Name(string code) => Find(code)?.Name ?? code;

    /// <summary>The tag for Windows speech in this language ("de-DE"); the code itself when unknown.</summary>
    public static string SpeechTag(string code) => Find(code)?.SpeechTag ?? code;

    /// <summary>
    /// The model code for a Windows language: "de-AT" → "de", "zh-TW" / "zh-Hant-HK" → "zh-Hant", "zh-CN" → "zh-Hans",
    /// "nn-NO" → "nn", "no" → "nb", "fil" → "tl". English for anything empty or invariant.
    /// </summary>
    public static string FromTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return Pivot;
        var t = tag.Trim().Replace('_', '-');
        var lang = t.Split('-')[0].ToLowerInvariant();
        switch (lang)
        {
            case "zh":
                bool trad = t.Contains("Hant", StringComparison.OrdinalIgnoreCase) || t.EndsWith("-TW", StringComparison.OrdinalIgnoreCase)
                    || t.EndsWith("-HK", StringComparison.OrdinalIgnoreCase) || t.EndsWith("-MO", StringComparison.OrdinalIgnoreCase);
                return trad ? "zh-Hant" : "zh-Hans";
            case "no": return "nb";
            case "fil": return "tl";
            case "iv" or "": return Pivot;
            default: return lang;
        }
    }

    public static string FromCulture(CultureInfo c) => FromTag(c.Name);

    /// <summary>Whether a Windows voice or recogniser language ("de-AT", "zh-Hant-TW") speaks this model language.</summary>
    public static bool SpeechMatches(string voiceLanguage, string code) => FromTag(voiceLanguage).Equals(code, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Orders voice languages for a model language: the exact <see cref="TranslateLanguage.SpeechTag"/> first, then the
    /// other regions of the same language. Ones that don't speak it are dropped.
    /// </summary>
    public static IEnumerable<string> RankSpeechTags(IEnumerable<string> available, string code)
    {
        var want = SpeechTag(code);
        return available.Where(a => SpeechMatches(a, code))
            .OrderBy(a => a.Equals(want, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(a => a, StringComparer.OrdinalIgnoreCase);
    }
}
