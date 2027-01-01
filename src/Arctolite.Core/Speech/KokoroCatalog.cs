using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Speech;

// NO UI here: compiled into the tests.

/// <summary>
/// One of Kokoro's voices ("af_heart" → Heart, American English, female). <see cref="Sid"/> is its speaker id in the
/// sherpa-onnx package (kokoro-multi-lang-v1_0); <see cref="Grade"/> is the grade on Kokoro's voice list (hexgrad's
/// VOICES.md: how much and how clean its training audio was).
/// </summary>
public sealed record KokoroVoice(string Key, string Name, int Sid, string Locale, string Gender, string Grade)
{
    public string Id => VoiceOption.KokoroId(Key);
    public string Language => Locale.Split('_')[0];
    /// <summary>"en-US".</summary>
    public string Tag => Locale.Replace('_', '-');
    public string Accent => Locale == "en_GB" ? "British English" : "US English";
    public bool British => Locale == "en_GB";
    /// <summary>"US English, female · HD · grade A".</summary>
    public string Describe() => $"{Accent}, {Gender} · HD · grade {Grade}";
}

/// <summary>
/// Kokoro-82M (Apache-2.0, hexgrad) — "Natural HD" voices that run on this PC through sherpa-onnx (Apache-2.0,
/// k2-fsa). One download (the sherpa-onnx package of the model, 366 MB) holds every voice: each is a speaker id. Only
/// the English voices are offered (Kokoro's other languages need extra text rules sherpa-onnx 2 doesn't have).
/// <para>
/// The engine is the official NuGet build of sherpa-onnx (<see cref="RuntimeVersion"/>): the managed wrapper ships in
/// Arctolite, and the native part (sherpa-onnx-c-api.dll and onnxruntime.dll, for x64 or ARM64) is downloaded with
/// the model, straight from nuget.org. sherpa-onnx 2 reads English through the package's lexicons only (espeak-ng is
/// no longer used, so the package's espeak-ng-data folder — GPL-3 data — is not even downloaded); words a lexicon lacks
/// are spelled into words it has first (<see cref="KokoroText"/>).
/// </para>
/// Sizes and SHA-256s were read from Hugging Face's and nuget.org's records and checked against the downloaded files.
/// </summary>
public static class KokoroCatalog
{
    public const string ModelFolder = "kokoro-multi-lang-v1_0";

    /// <summary>
    /// 3.22.4: the package's files one by one, from Hugging Face at a fixed revision, whose content can't change. Before,
    /// they came as one archive from sherpa-onnx's release page; the publisher replaced it on 2026-12-26, and every new
    /// download failed its integrity check. Only the files used are fetched (no Chinese rules, no espeak-ng data).
    /// </summary>
    public const string ModelRevision = "8da34122463e59320677a45b8b86ff182ba07c82";

    /// <summary>The model comes last: while it isn't there, the voices don't count as downloaded.</summary>
    public static readonly IReadOnlyList<(string Name, long Size, string Sha)> ModelFiles = new[]
    {
        ("LICENSE", 11_358L, "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30"),
        ("tokens.txt", 687L, "6ebb6bb288f20f3ae8d004d3c2ca27697da27c037d75e81a60e2a6a663f95425"),
        ("lexicon-us-en.txt", 5_956_885L, "7daaab53a181be9885b853a8582bf1838186317e5dadacbcef9c426d6fa0da14"),
        ("lexicon-gb-en.txt", 6_366_635L, "c4cbb37316f62210dff52718a7afcaae24f50c032cc75ab47ae67b831d1049e7"),
        ("voices.bin", 28_200_960L, "1c5a5b983d3d50d8586d437a51f3faa2da7919ce76a013c081e65671a3447c29"),
        ("model.onnx", 325_560_556L, "b40f62b166ac8164b0627ef48a0b358eda0985e272fb03ef5252e7206305da11"),
    };

    public static string ModelUrl(string file) => $"https://huggingface.co/csukuangfj/kokoro-multi-lang-v1_0/resolve/{ModelRevision}/{file}";
    public static long ModelSize => ModelFiles.Sum(f => f.Size);

    public const string RuntimeVersion = "2.0.3";
    public const string RuntimeFolder = "sherpa-onnx-" + RuntimeVersion;

    /// <summary>sherpa-onnx's native runtime for a Windows processor ("win-x64", "win-arm64"): the NuGet package (a zip).</summary>
    public static (string Url, long Size, string Sha)? Runtime(string rid) => rid switch
    {
        "win-x64" => ($"https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.win-x64/{RuntimeVersion}/org.k2fsa.sherpa.onnx.runtime.win-x64.{RuntimeVersion}.nupkg",
            8_691_737, "81700a55c167e09500ee0f528bfc333e97f052faffe58bc8be78779ad90dc3cf"),
        "win-arm64" => ($"https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.win-arm64/{RuntimeVersion}/org.k2fsa.sherpa.onnx.runtime.win-arm64.{RuntimeVersion}.nupkg",
            8_276_701, "a7cc90b3365da66eb2cbf9d7249d7fe170a60b85329ceba3f19099307039589d"),
        _ => null,
    };

    /// <summary>A sample recording on Hugging Face (hexgrad/Kokoro-82M, pinned): only Heart has one; the others are heard after the download.</summary>
    public const string SampleRevision = "f3ff3571791e39611d31c381e3a41a3af07b4987";

    public static string? SampleUrl(KokoroVoice v) => v.Key == "af_heart"
        ? $"https://huggingface.co/hexgrad/Kokoro-82M/resolve/{SampleRevision}/samples/af_heart_0.wav"
        : null;

    /// <summary>The English voices, best graded first (American, then British). Speaker ids are kokoro-multi-lang-v1_0's.</summary>
    public static IReadOnlyList<KokoroVoice> All { get; } = new KokoroVoice[]
    {
        new("af_heart", "Heart", 3, "en_US", "female", "A"),
        new("af_bella", "Bella", 2, "en_US", "female", "A-"),
        new("af_nicole", "Nicole", 6, "en_US", "female", "B-"),
        new("am_michael", "Michael", 16, "en_US", "male", "C+"),
        new("am_fenrir", "Fenrir", 14, "en_US", "male", "C+"),
        new("am_puck", "Puck", 18, "en_US", "male", "C+"),
        new("af_aoede", "Aoede", 1, "en_US", "female", "C+"),
        new("af_kore", "Kore", 5, "en_US", "female", "C+"),
        new("af_sarah", "Sarah", 9, "en_US", "female", "C+"),
        new("af_alloy", "Alloy", 0, "en_US", "female", "C"),
        new("af_nova", "Nova", 7, "en_US", "female", "C"),
        new("af_sky", "Sky", 10, "en_US", "female", "C-"),
        new("am_echo", "Echo", 12, "en_US", "male", "D"),
        new("am_eric", "Eric", 13, "en_US", "male", "D"),
        new("am_liam", "Liam", 15, "en_US", "male", "D"),
        new("am_onyx", "Onyx", 17, "en_US", "male", "D"),
        new("af_jessica", "Jessica", 4, "en_US", "female", "D"),
        new("af_river", "River", 8, "en_US", "female", "D"),
        new("am_santa", "Santa", 19, "en_US", "male", "D-"),
        new("am_adam", "Adam", 11, "en_US", "male", "F+"),
        new("bf_emma", "Emma", 21, "en_GB", "female", "B-"),
        new("bf_isabella", "Isabella", 22, "en_GB", "female", "C"),
        new("bm_fable", "Fable", 25, "en_GB", "male", "C"),
        new("bm_george", "George", 26, "en_GB", "male", "C"),
        new("bm_lewis", "Lewis", 27, "en_GB", "male", "D+"),
        new("bf_alice", "Alice", 20, "en_GB", "female", "D"),
        new("bf_lily", "Lily", 23, "en_GB", "female", "D"),
        new("bm_daniel", "Daniel", 24, "en_GB", "male", "D"),
    };

    /// <summary>Marked "Recommended": the best-graded American voices.</summary>
    public static bool IsRecommended(KokoroVoice v) => v.Key is "af_heart" or "af_bella";

    public static KokoroVoice? Find(string? key) => key is null ? null : All.FirstOrDefault(v => v.Key == key);

    /// <summary>The voice for an id ("kokoro:af_heart"); null for any other id.</summary>
    public static KokoroVoice? FromId(string? id) =>
        id is not null && id.StartsWith(VoiceOption.KokoroPrefix, StringComparison.Ordinal) ? Find(id[VoiceOption.KokoroPrefix.Length..]) : null;

    /// <summary>The voices for a language ("en", "en-GB"): the region asked for first, then by grade (the list's order).</summary>
    public static IEnumerable<KokoroVoice> ForLanguage(string language)
    {
        var (lang, region) = VoiceCatalog.Split(language);
        if (lang != "en") return Enumerable.Empty<KokoroVoice>();
        return All.OrderBy(v => region.Length > 0 && v.Locale.EndsWith("_" + region, StringComparison.OrdinalIgnoreCase) ? 0 : 1);
    }

    /// <summary>The voice a language starts with once Kokoro is downloaded (Heart; Emma for British English).</summary>
    public static KokoroVoice? Default(string language)
    {
        var (lang, region) = VoiceCatalog.Split(language);
        if (lang != "en") return null;
        return Find(region == "GB" ? "bf_emma" : "af_heart");
    }

    /// <summary>The sample sentence (Kokoro reads short ones poorly, so a little longer than Piper's).</summary>
    public static string SampleText(KokoroVoice v) =>
        $"Hello! I'm {v.Name}, one of the HD voices. This is how reading aloud will sound on this PC.";

    /// <summary>Whether sherpa-onnx ships a Windows build for this processor ("X64", "Arm64").</summary>
    public static bool Supported(string processArchitecture) => processArchitecture is "X64" or "Arm64";
}

/// <summary>
/// Gets text ready for Kokoro: sherpa-onnx 2 skips any word its English lexicon lacks, numbers included, so numbers,
/// symbols and unknown words are turned into words it knows first ("3rd" → "third", "$5" → "five dollars",
/// "USB" → "U S B").
/// </summary>
public static class KokoroText
{
    static readonly string[] Ones = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
        "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen" };
    static readonly string[] Tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };

    /// <summary>A whole number in words ("1234" → "one thousand two hundred thirty four"), up to the trillions.</summary>
    public static string Number(long n)
    {
        if (n < 0) return "minus " + Number(-n);
        if (n < 20) return Ones[n];
        if (n < 100) return Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : "");
        if (n < 1000) return Ones[n / 100] + " hundred" + (n % 100 > 0 ? " " + Number(n % 100) : "");
        (long size, string name)[] big = { (1_000_000_000_000, "trillion"), (1_000_000_000, "billion"), (1_000_000, "million"), (1000, "thousand") };
        foreach (var (size, name) in big)
            if (n >= size) return Number(n / size) + " " + name + (n % size > 0 ? " " + Number(n % size) : "");
        return n.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>A year as it's said ("1999" → "nineteen ninety nine", "2026" → "twenty twenty six", "2005" → "two thousand five").</summary>
    public static string Year(int y)
    {
        if (y % 1000 < 10 && y / 1000 == 2) return Number(y); // 2000–2009
        int hi = y / 100, lo = y % 100;
        if (lo == 0) return Number(hi) + " hundred";
        return Number(hi) + " " + (lo < 10 ? "oh " + Ones[lo] : Number(lo));
    }

    /// <summary>"third" for 3, "twenty first" for 21.</summary>
    public static string Ordinal(long n)
    {
        var words = Number(n);
        int cut = words.LastIndexOf(' ');
        string head = cut < 0 ? "" : words[..(cut + 1)], last = cut < 0 ? words : words[(cut + 1)..];
        last = last switch
        {
            "one" => "first", "two" => "second", "three" => "third", "five" => "fifth", "eight" => "eighth", "nine" => "ninth", "twelve" => "twelfth",
            _ when last.EndsWith('y') => last[..^1] + "ieth",
            _ => last + "th",
        };
        return head + last;
    }

    static readonly Regex Token = new(@"(?<money>[$£€]\d[\d,]*(\.\d+)?)|(?<num>\d[\d,]*(\.\d+)?)(?<ord>st|nd|rd|th)?(?<pct>%)?|(?<word>[\p{L}][\p{L}'’\-]*)|(?<sym>[&+=@#°])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static readonly Regex Spaces = new(@"[ \t]{2,}", RegexOptions.Compiled);
    static readonly Regex Tidy = new(@" ([,.;:!?)\]])", RegexOptions.Compiled);

    /// <param name="known">Whether a lower-case word is in the voice's lexicon (null = assume every word is).</param>
    public static string Prepare(string text, Func<string, bool>? known = null)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var said = Token.Replace(text, m =>
        {
            if (m.Groups["money"].Success)
            {
                var g = m.Groups["money"].Value;
                string unit = g[0] switch { '£' => "pounds", '€' => "euros", _ => "dollars" };
                var amount = g[1..].Replace(",", "");
                var parts = amount.Split('.');
                string s = long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var whole) ? Number(whole) : parts[0];
                if (whole == 1) unit = unit[..^1];
                s += " " + unit;
                if (parts.Length > 1 && parts[1].Length == 2 && int.TryParse(parts[1], out var cents) && cents > 0)
                    s += " and " + Number(cents) + (cents == 1 ? " cent" : " cents");
                return " " + s + " ";
            }
            if (m.Groups["num"].Success) return " " + SayNumber(m.Groups["num"].Value, m.Groups["ord"].Success, m.Groups["pct"].Success) + " ";
            if (m.Groups["sym"].Success)
                return m.Value switch { "&" => " and ", "+" => " plus ", "=" => " equals ", "@" => " at ", "#" => " number ", "°" => " degrees ", _ => " " };
            var word = m.Value.Replace('’', '\'');
            return known is null ? word : Word(word, known);
        });
        return Tidy.Replace(Spaces.Replace(said, " "), "$1").Trim();
    }

    static string SayNumber(string digits, bool ordinal, bool percent)
    {
        var clean = digits.Replace(",", "");
        var parts = clean.Split('.');
        if (!long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n) || parts[0].Length > 15)
            return string.Join(" ", clean.Where(char.IsDigit).Select(c => Ones[c - '0']));
        string s;
        if (ordinal) s = Ordinal(n);
        else if (parts.Length == 1 && !digits.Contains(',') && parts[0].Length == 4 && n is >= 1100 and <= 2099 && !percent) s = Year((int)n);
        else s = Number(n);
        if (parts.Length > 1) s += " point " + string.Join(" ", parts[1].Select(c => Ones[c - '0']));
        if (percent) s += " percent";
        return s;
    }

    /// <summary>A word the lexicon may lack: kept when known; else its pieces, or its letters.</summary>
    static string Word(string word, Func<string, bool> known)
    {
        var lower = word.ToLowerInvariant();
        if (known(lower)) return word;
        // Possessives and contractions the lexicon lacks: the word itself ("Joe's" → "Joe").
        foreach (var tail in new[] { "'s", "'" })
            if (lower.EndsWith(tail, StringComparison.Ordinal) && known(lower[..^tail.Length])) return word[..^tail.Length];
        if (word.Contains('-'))
            return string.Join(" ", word.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(p => Word(p, known)));
        // An acronym: its letters ("USB" → "U S B").
        if (word.Length <= 5 && word.All(char.IsUpper)) return string.Join(" ", word.Select(c => c.ToString()));
        // camelCase pieces ("YouTube" → "You Tube").
        var camel = Regex.Split(word, @"(?<=\p{Ll})(?=\p{Lu})");
        if (camel.Length > 1 && camel.All(p => known(p.ToLowerInvariant()))) return string.Join(" ", camel);
        // Known pieces, longest first ("arctolite" → "arc to lite").
        if (Pieces(lower, known) is { } pieces) return string.Join(" ", pieces);
        return word.Length <= 3 ? string.Join(" ", word.Select(c => c.ToString())) : word;
    }

    /// <summary>The word as the fewest known pieces of 2+ letters (null when it can't be).</summary>
    public static IReadOnlyList<string>? Pieces(string word, Func<string, bool> known)
    {
        if (word.Length < 4 || word.Length > 30 || !word.All(char.IsLetter)) return null;
        int n = word.Length;
        var best = new int[n + 1];
        var from = new int[n + 1];
        Array.Fill(best, int.MaxValue);
        best[0] = 0;
        for (int end = 2; end <= n; end++)
            for (int start = Math.Max(0, end - 15); start <= end - 2; start++)
            {
                if (best[start] == int.MaxValue || best[start] + 1 >= best[end]) continue;
                if (!known(word[start..end])) continue;
                best[end] = best[start] + 1;
                from[end] = start;
            }
        if (best[n] == int.MaxValue || best[n] > Math.Max(2, n / 3)) return null;
        var list = new List<string>();
        for (int at = n; at > 0; at = from[at]) list.Add(word[from[at]..at]);
        list.Reverse();
        return list;
    }
}
