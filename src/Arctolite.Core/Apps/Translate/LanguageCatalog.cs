using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Translate;

/// <summary>
/// One downloadable file from Mozilla's Remote Settings: where it is (relative to the attachments server), its size and
/// its SHA-256 as the record states them. Every download is checked against both before it's used.
/// </summary>
public sealed record RemoteFile(string Name, string FileType, string Location, long Size, string Sha256);

/// <summary>
/// The files for one direction of one language pair (de → en): the model and its vocabulary (one shared "vocab", or a
/// "srcvocab" + "trgvocab" pair for Chinese and Japanese). <see cref="Version"/> is the model's release.
/// </summary>
public sealed record PairModel(string From, string To, string Version, IReadOnlyList<RemoteFile> Files)
{
    /// <summary>"deen": the folder name, as Firefox writes pairs.</summary>
    public string Key => From + To;
    public long Size => Files.Sum(f => f.Size);
    public RemoteFile? File(string type) => Files.FirstOrDefault(f => f.FileType == type);

    /// <summary>The matrix-multiply setting Bergamot needs for this model file (Firefox's rule: 8-bit models end "intgemm8.bin").</summary>
    public string GemmPrecision => File("model")?.Name.EndsWith("intgemm8.bin", StringComparison.Ordinal) == true ? "int8shiftAll" : "int8shiftAlphaAll";

    /// <summary>A model and a vocabulary: enough for Bergamot to load it.</summary>
    public bool Complete => File("model") is not null && (File("vocab") is not null || File("srcvocab") is not null && File("trgvocab") is not null);
}

/// <summary>
/// Firefox Translations' engine and models as Firefox itself finds them: the Remote Settings collections
/// "translations-wasm" and "translations-models" on firefox.settings.services.mozilla.com, with the files on the
/// attachments CDN. Mozilla's newer "-v2" collections hold zstd-compressed files for Bergamot 4.x, which WebView2 can't
/// unpack without another library; the original collections are still published and kept up to date.
/// </summary>
public static class RemoteSettings
{
    public const string Server = "https://firefox.settings.services.mozilla.com/v1/";
    public const string ModelsCollection = "translations-models";
    public const string WasmCollection = "translations-wasm";
    /// <summary>Used when the server's capabilities can't be read (it's what they say in December 2026).</summary>
    public const string DefaultAttachmentsBase = "https://firefox-settings-attachments.cdn.mozilla.net/";

    /// <summary>Who's asking, so Mozilla can tell this app apart from Firefox.</summary>
    public const string UserAgent = "ArctoliteTranslate/1.0 (offline translator for Windows; Firefox Translations models via Remote Settings)";

    public static string RecordsUrl(string collection) => Server + "buckets/main/collections/" + collection + "/records";

    /// <summary>The attachments base URL from the server's root document ("capabilities.attachments.base_url").</summary>
    public static string? AttachmentsBase(string serverRootJson)
    {
        try
        {
            using var d = JsonDocument.Parse(serverRootJson);
            if (d.RootElement.TryGetProperty("capabilities", out var c) && c.TryGetProperty("attachments", out var a)
                && a.TryGetProperty("base_url", out var b) && b.GetString() is { Length: > 0 } s
                && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
                return s.EndsWith('/') ? s : s + "/";
        }
        catch (JsonException) { }
        return null;
    }

    /// <summary>
    /// A file's full address. The location must be a plain relative path (no scheme, no "..", no leading slash), so a
    /// record can only ever point inside the attachments server.
    /// </summary>
    public static string? FileUrl(string attachmentsBase, string location)
    {
        if (string.IsNullOrWhiteSpace(location) || location.StartsWith('/') || location.Contains("..") || location.Contains(':') || location.Contains('\\')) return null;
        return attachmentsBase.TrimEnd('/') + "/" + location;
    }
}

/// <summary>Mozilla version strings ("2.1", "1.0a1"): numbers compare as numbers, "a" marks an earlier pre-release.</summary>
public readonly record struct ModelVersion(int Major, int Minor, bool PreRelease, int PreNumber) : IComparable<ModelVersion>
{
    static readonly Regex Shape = new(@"^(\d+)\.(\d+)(?:a(\d*))?$", RegexOptions.CultureInvariant);

    public static ModelVersion? Parse(string? s)
    {
        var m = Shape.Match(s?.Trim() ?? "");
        if (!m.Success) return null;
        return new ModelVersion(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
            m.Groups[3].Success, m.Groups[3].Success && m.Groups[3].Value.Length > 0 ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : 0);
    }

    public int CompareTo(ModelVersion o)
    {
        int c = Major.CompareTo(o.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(o.Minor);
        if (c != 0) return c;
        if (PreRelease != o.PreRelease) return PreRelease ? -1 : 1; // 1.0a1 < 1.0
        return PreNumber.CompareTo(o.PreNumber);
    }
}

/// <summary>
/// Remote Settings' filter_expression for desktop Firefox on the release channel. Only the shapes the translation
/// collections use are understood (clauses of env.channel / env.appinfo.OS compared with == or != to a quoted value,
/// joined with || or &amp;&amp;); anything else is treated as "not for us", so an unknown rule never lets a test model in.
/// </summary>
public static class FilterExpression
{
    static readonly Regex Clause = new(@"^\s*(env\.channel|env\.appinfo\.OS)\s*(==|!=)\s*'([^']*)'\s*$", RegexOptions.CultureInvariant);

    public static bool Allows(string? expression, string channel = "release", string os = "WINNT")
    {
        if (string.IsNullOrWhiteSpace(expression)) return true;
        if (expression.Contains("||") && expression.Contains("&&")) return false;
        bool any = expression.Contains("||");
        var parts = expression.Split(any ? "||" : "&&");
        bool result = !any;
        foreach (var p in parts)
        {
            var m = Clause.Match(p);
            if (!m.Success) return false;
            var actual = m.Groups[1].Value == "env.channel" ? channel : os;
            bool v = (actual == m.Groups[3].Value) == (m.Groups[2].Value == "==");
            result = any ? result || v : result && v;
        }
        return result;
    }
}

/// <summary>The Bergamot engine build Arctolite Translate is pinned to.</summary>
public static class EnginePins
{
    /// <summary>bergamot-translator v0.6.0 (Firefox 141–144's engine, "3.0" in translations-wasm). MPL-2.0.</summary>
    public const string WasmName = "bergamot-translator";
    public const string WasmVersion = "3.0";
    public const string WasmSha256 = "a3a89d9ad0a4ed8f27bf3e403701b23f5709816f6376438503f2fa5b0182c2dc";
    public const long WasmSize = 4_960_506;
    /// <summary>Where the record pointed in December 2026 (used when the record list can't be read).</summary>
    public const string WasmLocation = "main-workspace/translations-wasm/05082c31-aee8-4249-9e01-c1865afd7520.wasm";

    /// <summary>
    /// The JavaScript half of the same build (Emscripten's loader), from Firefox 143's source
    /// (toolkit/components/translations/bergamot-translator/bergamot-translator.js at tag FIREFOX_143_0_RELEASE). MPL-2.0.
    /// </summary>
    public const string GlueSha256 = "972fa0450146fe06f4006a2ba56e8c4834403e27873cfe47fb3ba85aa7b9b082";
    public const long GlueSize = 99_827;
    public static readonly IReadOnlyList<string> GlueUrls = new[]
    {
        "https://raw.githubusercontent.com/mozilla-firefox/firefox/d5c80ed4452060187727f00a12568df547813979/toolkit/components/translations/bergamot-translator/bergamot-translator.js",
        "https://hg-edge.mozilla.org/releases/mozilla-release/raw-file/FIREFOX_143_0_RELEASE/toolkit/components/translations/bergamot-translator/bergamot-translator.js",
    };

    /// <summary>The model releases this engine runs (Firefox 143: LANGUAGE_MODEL_MAJOR_VERSION_MIN 1, MAX 2).</summary>
    public const int ModelMajorMin = 1, ModelMajorMax = 2;

    /// <summary>
    /// The engine file from the translations-wasm records: the one whose SHA-256 is pinned here (never just "the newest",
    /// so a new engine can't arrive untested). Falls back to the known location when the list doesn't have it.
    /// </summary>
    public static RemoteFile WasmFile(string? wasmRecordsJson)
    {
        if (wasmRecordsJson is not null)
        {
            try
            {
                using var d = JsonDocument.Parse(wasmRecordsJson);
                if (d.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                    foreach (var r in data.EnumerateArray())
                        if (LanguageCatalog.Attachment(r) is { } f && f.Sha256.Equals(WasmSha256, StringComparison.OrdinalIgnoreCase) && f.Size == WasmSize)
                            return f with { FileType = "wasm" };
            }
            catch (JsonException) { }
        }
        return new RemoteFile("bergamot-translator.wasm", "wasm", WasmLocation, WasmSize, WasmSha256);
    }
}

/// <summary>
/// The translation-models record list worked out the way Firefox 143 does it: records whose filter is for release
/// desktop Firefox, model releases 1.x–2.x, the newest release of each file, then for each pair only the files from
/// the same release as its model. Lexical shortlists ("lex") are left out, as Firefox does by default
/// (browser.translations.useLexicalShortlist = false): they're smaller to run but cost quality.
/// </summary>
public sealed class LanguageCatalog
{
    public static readonly IReadOnlySet<string> UsedFileTypes = new HashSet<string> { "model", "vocab", "srcvocab", "trgvocab" };

    readonly Dictionary<(string, string), PairModel> _pairs;

    LanguageCatalog(Dictionary<(string, string), PairModel> pairs) => _pairs = pairs;

    public static LanguageCatalog Empty { get; } = new(new());

    public IReadOnlyCollection<PairModel> Pairs => _pairs.Values;
    public bool IsEmpty => _pairs.Count == 0;

    public PairModel? Pair(string from, string to) => _pairs.TryGetValue((from, to), out var p) ? p : null;

    /// <summary>Languages that can be translated from (have a xx → en model), English included.</summary>
    public IEnumerable<string> Sources => _pairs.Keys.Where(k => k.Item2 == TranslateLanguages.Pivot).Select(k => k.Item1).Append(TranslateLanguages.Pivot).Distinct();

    /// <summary>Languages that can be translated into (have an en → xx model), English included.</summary>
    public IEnumerable<string> Targets => _pairs.Keys.Where(k => k.Item1 == TranslateLanguages.Pivot).Select(k => k.Item2).Append(TranslateLanguages.Pivot).Distinct();

    /// <summary>Every language in either direction (English first, then by English name).</summary>
    public IReadOnlyList<string> Languages => Sources.Union(Targets)
        .OrderBy(c => c == TranslateLanguages.Pivot ? 0 : 1).ThenBy(TranslateLanguages.Name, StringComparer.CurrentCulture).ToList();

    /// <summary>
    /// What downloading a language gets: its models both ways with English (either may be missing: Maltese only
    /// translates into English). English itself has none.
    /// </summary>
    public IReadOnlyList<PairModel> PackFor(string code)
    {
        if (code == TranslateLanguages.Pivot) return Array.Empty<PairModel>();
        var list = new List<PairModel>(2);
        if (Pair(code, TranslateLanguages.Pivot) is { } a) list.Add(a);
        if (Pair(TranslateLanguages.Pivot, code) is { } b) list.Add(b);
        return list;
    }

    public long PackSize(string code) => PackFor(code).Sum(p => p.Size);

    /// <summary>This catalog plus pairs it doesn't list (downloaded models that the list no longer has, or no list at all).</summary>
    public LanguageCatalog With(IEnumerable<PairModel> extra)
    {
        var d = new Dictionary<(string, string), PairModel>(_pairs);
        foreach (var p in extra) d.TryAdd((p.From, p.To), p);
        return new LanguageCatalog(d);
    }

    /// <summary>Reads the attachment of one record (null when it's missing or malformed).</summary>
    internal static RemoteFile? Attachment(JsonElement r)
    {
        if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("attachment", out var a) || a.ValueKind != JsonValueKind.Object) return null;
        string? Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var hash = Str(a, "hash");
        var loc = Str(a, "location");
        var name = Str(r, "name") ?? Str(a, "filename");
        if (hash is null || !Regex.IsMatch(hash, "^[0-9a-fA-F]{64}$") || loc is null || name is null) return null;
        if (!a.TryGetProperty("size", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt64(out var size) || size <= 0) return null;
        return new RemoteFile(name, Str(r, "fileType") ?? "", loc, size, hash.ToLowerInvariant());
    }

    /// <summary>Builds the catalog from the "translations-models" records answer ({"data": [...]}).</summary>
    public static LanguageCatalog Parse(string recordsJson, string channel = "release", string os = "WINNT")
    {
        using var d = JsonDocument.Parse(recordsJson);
        if (!d.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new FormatException("The model list has no records.");

        // The newest usable release of each file of each pair.
        var best = new Dictionary<(string from, string to, string name), (ModelVersion v, string version, RemoteFile f)>();
        foreach (var r in data.EnumerateArray())
        {
            string? Str(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var from = Str("fromLang");
            var to = Str("toLang");
            var version = Str("version");
            if (from is null || to is null || from == to || ModelVersion.Parse(version) is not { } v) continue;
            if (v.Major < EnginePins.ModelMajorMin || v.Major > EnginePins.ModelMajorMax) continue;
            if (r.TryGetProperty("variant", out var variant) && variant.ValueKind == JsonValueKind.String && variant.GetString()!.Length > 0) continue;
            if (!FilterExpression.Allows(Str("filter_expression"), channel, os)) continue;
            if (Attachment(r) is not { } f || !UsedFileTypes.Contains(f.FileType)) continue;
            var key = (from, to, f.Name);
            if (!best.TryGetValue(key, out var cur) || cur.v.CompareTo(v) < 0) best[key] = (v, version!, f);
        }

        var pairs = new Dictionary<(string, string), PairModel>();
        foreach (var g in best.GroupBy(b => (b.Key.from, b.Key.to)))
        {
            var models = g.Where(x => x.Value.f.FileType == "model").ToList();
            if (models.Count == 0) continue;
            var top = models.MaxBy(x => x.Value.v).Value;
            var files = g.Where(x => x.Value.v.CompareTo(top.v) == 0).Select(x => x.Value.f)
                .OrderBy(f => f.FileType, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal).ToList();
            var pm = new PairModel(g.Key.from, g.Key.to, top.version, files);
            // Firefox only offers pairs that reach English (every model does, today): anything else can't pivot.
            if (pm.Complete && (pm.From == TranslateLanguages.Pivot || pm.To == TranslateLanguages.Pivot)) pairs[(pm.From, pm.To)] = pm;
        }
        return new LanguageCatalog(pairs);
    }
}
