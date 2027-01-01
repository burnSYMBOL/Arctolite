using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Services;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// How a text in another script sounds, in Latin letters ("kyou wa", "nǐhǎo", "spasibo"). Japanese and Chinese are read word
/// by word by macOS' own word splitter, so a character gets the sound it has in that word; Korean, Hindi and others go through
/// macOS' transliteration; Cyrillic and Greek are spelled the way travel books do. Offline. Arabic, Hebrew, Persian, Urdu and
/// Thai are left out: their vowels or tones aren't in what macOS gives, and a wrong pronunciation is worse than none.
/// </summary>
static partial class Latin
{
    const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation"; const int Most = 1500;
    [StructLayout(LayoutKind.Sequential)] struct Span { public nint At, Length; }
    [LibraryImport(CF)] private static partial nint CFStringTokenizerCreate(nint alloc, nint text, Span range, nuint options, nint locale);
    [LibraryImport(CF)] private static partial nuint CFStringTokenizerAdvanceToNextToken(nint t);
    [LibraryImport(CF)] private static partial Span CFStringTokenizerGetCurrentTokenRange(nint t);
    [LibraryImport(CF)] private static partial nint CFStringTokenizerCopyCurrentTokenAttribute(nint t, nuint which);
    [LibraryImport(CF)] private static partial nint CFLocaleCreate(nint alloc, nint name);
    [LibraryImport(CF)] private static partial byte CFStringTransform(nint text, nint range, nint how, byte back);
    [LibraryImport(CF)] private static partial void CFRelease(nint o);

    static string Main(string lang) => lang.Split('-', '_')[0].ToLowerInvariant();
    public static bool Has(string lang) => Main(lang) is "ja" or "zh" or "ko" or "ru" or "uk" or "be" or "bg" or "sr" or "mk" or "el" or "ka" or "hy" or "hi" or "mr" or "ne" or "bn" or "gu" or "pa" or "ta" or "te" or "kn" or "ml";
    static bool Foreign(string s) => s.Any(c => char.IsLetter(c) && c > 'ɏ' && c is not (>= 'Ḁ' and <= 'ỿ'));

    /// <summary>Null when the language is written in Latin letters already, or can't be read well.</summary>
    public static string? Of(string text, string lang)
    {
        if (!Has(lang) || !Foreign(text)) return null; bool cut = text.Length > Most; if (cut) { int n = char.IsHighSurrogate(text[Most - 1]) ? Most - 1 : Most; text = text[..n]; }
        try
        {
            var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim().Length == 0 ? "" : Line(l.Trim(), lang)); var s = string.Join("\n", lines).Trim(); return s.Length == 0 ? null : cut ? s + " …" : s;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }
    static string Line(string l, string lang) => Main(lang) switch { "ja" => Words(l, "ja", true), "zh" => Words(l, lang.Contains("Hant", StringComparison.OrdinalIgnoreCase) || lang.EndsWith("TW", StringComparison.OrdinalIgnoreCase) ? "zh-Hant" : "zh-Hans", false), "ru" or "uk" or "be" or "bg" => Cyrillic(l, Main(lang)), "el" => Greek(l), _ => Plain(l) };

    /// <summary>macOS' own "anything to Latin letters".</summary>
    static string Plain(string s) => Mac.Pool(() => { var m = Mac.Send(Mac.C("NSMutableString"), Mac.S("stringWithString:"), Mac.Str(s)); return CFStringTransform(m, 0, Mac.Str("Any-Latin"), 0) != 0 ? Mac.Text(m) : s; });

    // ── Japanese and Chinese
    /// <summary>Endings that belong to the word before them.</summary>
    static readonly HashSet<string> Endings = ["て", "た", "ます", "まし", "ませ", "ん", "ない", "なかっ", "たい", "ちゃ", "てる", "れる", "られる", "せる", "させる"];
    static string Words(string s, string lang, bool ja) => Mac.Pool(() =>
    {
        var o = new StringBuilder(); nint name = CFLocaleCreate(0, Mac.Str(lang)), t = CFStringTokenizerCreate(0, Mac.Str(s), new Span { At = 0, Length = s.Length }, 0, name); int end = 0; string before = "";
        if (t == 0) { if (name != 0) CFRelease(name); return Plain(s); }
        try
        {
            while (CFStringTokenizerAdvanceToNextToken(t) != 0)
            {
                var r = CFStringTokenizerGetCurrentTokenRange(t); int at = (int)r.At; if (at < end || at + r.Length > s.Length) break; var word = s.Substring(at, (int)r.Length); if (at > end) { Marks(o, s[end..at]); before = ""; } end = at + word.Length;
                var a = CFStringTokenizerCopyCurrentTokenAttribute(t, 1 << 16); string says = a == 0 ? "" : Mac.Text(a); if (a != 0) CFRelease(a); if (says.Length == 0 || !Foreign(word)) says = Foreign(word) ? Plain(word) : word;
                if (ja)
                {
                    says = word switch { "は" => "wa", "へ" => "e", "を" => "o", "私" => "watashi", "こんにちは" => "konnichiwa", "こんばんは" => "konbanwa", _ => says }; says = says.Replace("n'n", "nn");
                    bool joins = before.Length > 0 && (Endings.Contains(word) || word is "だ" or "で" && before.EndsWith('ん') && o.Length > 1 && before.Length > 1);
                    if (o.Length > 4 && o.ToString(o.Length - 4, 4) == "~tsu" && before.Length > 0) { o.Length -= 4; if (says.Length > 0 && char.IsAsciiLetter(says[0])) o.Append(says.StartsWith("ch") ? 't' : says[0]); joins = true; }
                    if (joins) { o.Append(says); before = word; continue; }
                }
                if (o.Length > 0 && !char.IsWhiteSpace(o[^1]) && !"(“‘".Contains(o[^1])) o.Append(' '); o.Append(says); before = word;
            }
        }
        finally { CFRelease(t); if (name != 0) CFRelease(name); }
        Marks(o, s[end..]); return Spaces().Replace(o.Replace("~tsu", "").ToString(), " ").Trim();
    });
    static void Marks(StringBuilder o, string s)
    {
        foreach (var c in s.EnumerateRunes()) o.Append(c.Value switch { '。' or '．' or '｡' => ". ", '、' or '，' or '､' => ", ", '！' => "! ", '？' => "? ", '：' => ": ", '；' => "; ", '「' or '『' or '《' => " “", '」' or '』' or '》' => "” ", '（' => " (", '）' => ") ", '・' or 0x3000 => " ", '〜' or '～' => "~", _ => c.ToString() });
    }
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    // ── Cyrillic and Greek
    static readonly Dictionary<char, string> Letters = Map("а a б b в v г g д d е e ж zh з z и i й y к k л l м m н n о o п p р r с s т t у u ф f х kh ц ts ч ch ш sh щ shch ы y э e ю yu я ya ё yo ь ' ъ ' і i ї yi є ye ґ g ў w"),
        Ukrainian = Map("г h и y й i ь '"), Bulgarian = Map("щ sht ъ a х h ь y"), Belarusian = Map("г h"),
        Hellenic = Map("α a β v γ g δ d ε e ζ z η i θ th ι i κ k λ l μ m ν n ξ x ο o π p ρ r σ s ς s τ t υ y φ f χ ch ψ ps ω o");
    static Dictionary<char, string> Map(string s) { var p = s.Split(' '); var d = new Dictionary<char, string>(); for (int i = 0; i + 1 < p.Length; i += 2) d[p[i][0]] = p[i + 1]; return d; }
    /// <summary>"Ж" alone or before small letters is "Zh", in capitals "ZH".</summary>
    static string Case(string l, bool big, bool next) => !big || l.Length == 0 ? l : next ? l.ToUpperInvariant() : char.ToUpperInvariant(l[0]) + l[1..];
    static readonly string[] HardG = ["много", "дорого", "строго", "убого"];
    static string Cyrillic(string s, string lang)
    {
        var own = lang switch { "uk" => Ukrainian, "bg" => Bulgarian, "be" => Belarusian, _ => null }; var o = new StringBuilder(); s = s.Normalize(NormalizationForm.FormC);
        for (int i = 0; i < s.Length; i++)
        {
            char c = char.ToLowerInvariant(s[i]), was = i == 0 ? ' ' : char.ToLowerInvariant(s[i - 1]); string? l = null; if (own is null || !own.TryGetValue(c, out l)) Letters.TryGetValue(c, out l); if (l is null) { if (c != '\u0301') o.Append(s[i]); continue; }
            if (c == 'е' && lang is ("ru" or "be")) { if (!char.IsLetter(was) || "аеёиоуыэюяьъў".Contains(was)) l = "ye"; } if (c == 'й' && lang == "uk" && !char.IsLetter(was)) l = "y"; if (c == 'ь' && lang == "bg" && !(i + 1 < s.Length && char.ToLowerInvariant(s[i + 1]) == 'о')) l = "";
            if (lang == "ru" && c == 'г' && was is ('о' or 'е') && i + 1 < s.Length && char.ToLowerInvariant(s[i + 1]) == 'о' && (i + 2 == s.Length || !char.IsLetter(s[i + 2])) && !HardG.Any(w => s[..(i + 2)].EndsWith(w, StringComparison.OrdinalIgnoreCase))) l = "v"; // "его", "нового": written g, said v
            o.Append(Case(l, char.IsUpper(s[i]), i + 1 < s.Length && char.IsUpper(s[i + 1]) || i > 0 && char.IsUpper(s[i - 1]) && (i + 1 == s.Length || !char.IsLetter(s[i + 1]))));
        }
        return o.ToString();
    }
    static string Greek(string s)
    {
        s = s.Normalize(NormalizationForm.FormD); var o = new StringBuilder(); var u = new List<(char C, bool Big, bool Accent, bool Apart)>(); foreach (var c in s) { if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) { if (u.Count > 0) { var x = u[^1]; u[^1] = (x.C, x.Big, x.Accent || c == '\u0301', x.Apart || c == '\u0308'); } } else u.Add((char.ToLowerInvariant(c), char.IsUpper(c), false, false)); }
        for (int i = 0; i < u.Count; i++)
        {
            var (c, big, accent, _) = u[i]; if (!Hellenic.TryGetValue(c, out var l)) { o.Append(c is ';' ? "?" : c is '·' ? ";" : big ? char.ToUpperInvariant(c).ToString() : c.ToString()); continue; } char next = i + 1 < u.Count ? u[i + 1].C : ' '; bool first = i == 0 || !Hellenic.ContainsKey(u[i - 1].C), caps = i + 1 < u.Count && u[i + 1].Big;
            if (!accent && i + 1 < u.Count && !u[i + 1].Apart)
            {
                string? two = (c, next) switch { ('ο', 'υ') => "ou", ('α', 'ι') => "e", ('ε', 'ι') or ('ο', 'ι') or ('υ', 'ι') => "i", ('α', 'υ') or ('ε', 'υ') => (c == 'α' ? "a" : "e") + (i + 2 < u.Count && "αεηιουωβγδζλμνρ".Contains(u[i + 2].C) ? "v" : "f"), ('μ', 'π') => first ? "b" : "mb", ('ν', 'τ') => first ? "d" : "nd", ('γ', 'γ') => "ng", ('γ', 'κ') => first ? "g" : "ng", ('γ', 'χ') => "nch", _ => null };
                if (two is not null) { if (u[i + 1].Accent) two = Stress(two); o.Append(Case(two, big, caps)); i++; continue; }
            }
            o.Append(Case(accent ? Stress(l) : l, big, caps));
        }
        return o.ToString().Normalize(NormalizationForm.FormC);
    }
    static string Stress(string l) { int v = l.LastIndexOfAny(['a', 'e', 'i', 'o', 'u', 'y']); return v < 0 ? l : l.Insert(v + 1, "\u0301"); }

    /// <summary>The packaged program asks it too: what macOS says must arrive.</summary>
    internal static bool Check() => Of("今日は", "ja") == "kyou wa" && Of("银行", "zh") == "yínháng" && Of("Спасибо", "ru") == "Spasibo" && Of("안녕", "ko") == "annyeong" && Of("hola", "es") is null;
}
