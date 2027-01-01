using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI;

/// <summary>A model page on Hugging Face with files llama.cpp can run.</summary>
public sealed record FoundRepo(string Id, string Commit, string Licence, string LicenceUrl, long Downloads, int Likes, DateTimeOffset? Updated, bool Gated, long Parameters, int Context, string Architecture, bool Thinks, bool Tools)
{
    public string Author => Id.Split('/')[0];
    public string Name => Id[(Id.IndexOf('/') + 1)..];
    public string Page => "https://huggingface.co/" + Id;
}

/// <summary>One downloadable version of it: the same model, packed smaller or larger.</summary>
public sealed record FoundFile(string Path, long Size, string Sha256, string Packing, bool Vision);

/// <summary>
/// Looks for GGUF models on Hugging Face, only when the person asks to: the words they typed go there, nothing else.
/// Sizes and SHA-256 come from the site's own list, so a download is checked like the catalogue's.
/// </summary>
public static partial class ModelSearch
{
    const string Site = "https://huggingface.co/";
    /// <summary>What was said about a model by its maker can be anything: only plain short words are shown.</summary>
    static string Plain(string? s, int most = 80) { s = new string((s ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim(); return s.Length > most ? s[..most] + "…" : s; }

    /// <summary>Two that pack the well-known new models soon after they appear (the popular list; a search looks everywhere).</summary>
    static readonly string[] Packers = ["lmstudio-community", "ggml-org"];
    public static string SearchUrl(string words, string? author = null) => Site + "api/models?filter=gguf&limit=30&direction=-1&sort=" + (author is null ? "downloads" : "trendingScore&author=" + author) + (string.IsNullOrWhiteSpace(words) ? "" : "&search=" + Uri.EscapeDataString(words.Trim()))
        + string.Concat(new[] { "sha", "downloads", "likes", "gated", "cardData", "lastModified", "gguf", "pipeline_tag" }.Select(x => "&expand[]=" + x));

    static async Task<JsonDocument> Get(HttpClient http, string url, CancellationToken ct)
    {
        using var req = NetworkLogHandler.Tag(new HttpRequestMessage(HttpMethod.Get, url), "models"); req.Headers.TryAddWithoutValidation("User-Agent", Tools.ToolHttp.UserAgent);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct); limit.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            using var r = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if ((int)r.StatusCode == 429) throw new IOException("Hugging Face asks for a pause. Try again in a few minutes."); if ((int)r.StatusCode is 401 or 403) throw new IOException("This model can only be downloaded with an account on Hugging Face."); if (!r.IsSuccessStatusCode) throw new IOException($"Hugging Face didn't answer as expected ({(int)r.StatusCode}).");
            await using var s = await r.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false); using var m = new MemoryStream(); var b = new byte[1 << 16]; int n;
            while ((n = await s.ReadAsync(b, limit.Token).ConfigureAwait(false)) > 0) { m.Write(b, 0, n); if (m.Length > 24 << 20) throw new IOException("Hugging Face's answer is too long."); }
            m.Position = 0; return JsonDocument.Parse(m);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("Hugging Face didn't answer in time."); }
        catch (HttpRequestException e) { throw new IOException(e.Message.Contains("offline") ? e.Message : "Hugging Face can't be reached. Is this Mac online?", e); }
        catch (JsonException e) { throw new IOException("Hugging Face's answer couldn't be read.", e); }
    }

    /// <summary>Models for some words (none: what's popular right now).</summary>
    public static async Task<IReadOnlyList<FoundRepo>> FindAsync(HttpClient http, string words, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(words)) { using var d = await Get(http, SearchUrl(words), ct).ConfigureAwait(false); return ReadRepos(d.RootElement); }
        var all = new List<FoundRepo>(); foreach (var a in Packers) { using var d = await Get(http, SearchUrl("", a), ct).ConfigureAwait(false); all.AddRange(ReadRepos(d.RootElement)); }
        return all.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    public static IReadOnlyList<FoundRepo> ReadRepos(JsonElement a)
    {
        var l = new List<FoundRepo>(); if (a.ValueKind != JsonValueKind.Array) return l;
        foreach (var e in a.EnumerateArray())
        {
            static JsonElement? P(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? v : null; static string S(JsonElement? v) => v is { ValueKind: JsonValueKind.String } s ? s.GetString()! : ""; static long N(JsonElement? v) => v is { ValueKind: JsonValueKind.Number } n && n.TryGetInt64(out var x) ? x : 0;
            var id = S(P(e, "id")); if (!IdRx().IsMatch(id)) continue; var kind = S(P(e, "pipeline_tag")); if (kind.Length > 0 && kind is not ("text-generation" or "image-text-to-text" or "any-to-any" or "text2text-generation" or "conversational" or "question-answering" or "audio-text-to-text" or "translation")) continue;
            var card = P(e, "cardData") ?? default; var gguf = P(e, "gguf") ?? default; var arch = S(P(gguf, "architecture")); if (arch.Contains("bert", StringComparison.OrdinalIgnoreCase) || arch.Contains("embed", StringComparison.OrdinalIgnoreCase) || id.Contains("rerank", StringComparison.OrdinalIgnoreCase) || arch is "clip" or "t5encoder" or "flux" or "sd3") continue;
            var licence = S(P(card, "license")); if (licence is "other" or "") licence = S(P(card, "license_name")) is { Length: > 0 } n ? n : licence; var link = S(P(card, "license_link")); var chat = S(P(gguf, "chat_template")); var sha = S(P(e, "sha"));
            l.Add(new(id, ShaRx().IsMatch(sha) ? sha : "main", licence.Length == 0 || licence == "other" ? "Not stated: see its page" : Plain(licence, 50), Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme == "https" ? u.AbsoluteUri : Site + id, N(P(e, "downloads")), (int)N(P(e, "likes")),
                DateTimeOffset.TryParse(S(P(e, "lastModified")), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null, P(e, "gated") is { } g && g.ValueKind != JsonValueKind.False, N(P(gguf, "total")), (int)Math.Min(int.MaxValue, N(P(gguf, "context_length"))), Plain(arch, 30), chat.Contains("enable_thinking"), chat.Contains("tools")));
        }
        return l;
    }

    /// <summary>Its files, smallest first; a vision part (mmproj) is marked as such.</summary>
    public static async Task<IReadOnlyList<FoundFile>> FilesAsync(HttpClient http, FoundRepo r, CancellationToken ct) { using var d = await Get(http, $"{Site}api/models/{r.Id}/tree/{r.Commit}?recursive=true", ct).ConfigureAwait(false); return ReadFiles(d.RootElement); }

    public static IReadOnlyList<FoundFile> ReadFiles(JsonElement a)
    {
        var l = new List<FoundFile>(); if (a.ValueKind != JsonValueKind.Array) return l;
        foreach (var e in a.EnumerateArray())
        {
            if (!e.TryGetProperty("path", out var p) || p.GetString() is not { } path || !path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) || path.Contains("..") || PartRx().IsMatch(path)) continue; // in several parts: too large for a Mac anyway
            if (!e.TryGetProperty("lfs", out var f) || !f.TryGetProperty("oid", out var o) || o.GetString() is not { Length: 64 } sha || !sha.All(char.IsAsciiHexDigit) || !e.TryGetProperty("size", out var z) || !z.TryGetInt64(out var size) || size < 1_000_000) continue;
            var name = Path.GetFileName(path); bool vision = name.Contains("mmproj", StringComparison.OrdinalIgnoreCase); if (!vision && ExtraRx().IsMatch(name)) continue; l.Add(new(path, size, sha.ToLowerInvariant(), PackRx().Match(name) is { Success: true } m ? m.Value.ToUpperInvariant() : "", vision));
        }
        return l.OrderBy(f => f.Size).ToList();
    }

    /// <summary>The version to take on this Mac: Q4_K_M or the nearest to it, the largest that still fits comfortably.</summary>
    public static FoundFile? Best(IReadOnlyList<FoundFile> files, long ram)
    {
        var own = files.Where(f => !f.Vision && f.Size < ram * 0.55).ToList(); int Rank(FoundFile f) => f.Packing switch { "Q4_K_M" => 0, "Q4_K_XL" or "UD-Q4_K_XL" or "Q4_0" => 1, "Q5_K_M" or "Q4_K_S" => 2, "Q5_K_S" or "Q4_K_L" or "IQ4_XS" or "IQ4_NL" => 3, "Q6_K" or "Q3_K_M" or "Q3_K_L" => 4, "Q8_0" => 5, _ => 6 };
        return own.OrderBy(Rank).ThenByDescending(f => f.Size).FirstOrDefault() ?? files.Where(f => !f.Vision).OrderBy(f => f.Size).FirstOrDefault();
    }

    /// <summary>How a packing reads for people.</summary>
    public static string Quality(string packing) => packing switch { _ when packing.Contains("Q2") || packing.Contains("IQ1") => "smallest, weakest", _ when packing.Contains("Q3") => "small, a bit weaker", _ when packing.Contains("Q4") => "the usual balance", _ when packing.Contains("Q5") => "a bit better, larger", _ when packing.Contains("Q6") => "nearly full quality", _ when packing.Contains("Q8") => "full quality, large", _ when packing.Contains("F16") || packing.Contains("F32") || packing.Contains("BF16") => "unpacked, very large", _ => "" };

    /// <summary>As an entry for the list of models, kept with the app's other ones.</summary>
    public static AIModelInfo ToModel(FoundRepo r, FoundFile f, FoundFile? vision)
    {
        double b = r.Parameters > 0 ? Math.Round(r.Parameters / 1e9, 1) : Math.Round(f.Size / 0.6e9, 1); string safe = r.Id.Replace('/', '_'); AIAsset A(FoundFile x) => new(safe + "_" + Path.GetFileName(x.Path), $"{Site}{r.Id}/resolve/{r.Commit}/{string.Join('/', x.Path.Split('/').Select(Uri.EscapeDataString))}", x.Size, x.Sha256, "models");
        var name = Regex.Replace(r.Name, @"[-_. ]?gguf$", "", RegexOptions.IgnoreCase).Replace('_', ' ').Replace('-', ' ');
        return new("hf:" + r.Id + "/" + f.Path, Plain(name, 48) + (f.Packing.Length > 0 ? " " + f.Packing : ""), $"Found on Hugging Face, by {r.Author}.", A(f), vision is null ? null : A(vision), ModelCatalog.RamFor(f.Size, b), r.Thinks ? ThinkingSupport.Optional : ThinkingSupport.None, r.Licence, r.LicenceUrl, r.Context > 0 ? Math.Clamp(r.Context, 2048, 131072) : 32768) { Family = "Found by you", ParamsB = b, Tools = r.Tools ? ToolCalling.Good : ToolCalling.Basic, ChatOnly = b < 1 };
    }

    [GeneratedRegex(@"^[A-Za-z0-9][\w.-]{0,95}/[\w.-]{1,96}$")] private static partial Regex IdRx();
    [GeneratedRegex(@"^[0-9a-f]{40}$")] private static partial Regex ShaRx();
    [GeneratedRegex(@"-\d{5}-of-\d{5}\.gguf$", RegexOptions.IgnoreCase)] private static partial Regex PartRx();
    [GeneratedRegex(@"(^|[-_.])(imatrix|mtp|draft|dflash|vocab|adapter|lora)([-_.]|$)", RegexOptions.IgnoreCase)] private static partial Regex ExtraRx();
    [GeneratedRegex(@"(UD-)?(IQ\d_[A-Z0-9_]+|Q\d(_[A-Z0-9]+)*|BF16|F16|F32)(?=[.-]|$)", RegexOptions.IgnoreCase)] private static partial Regex PackRx();
}
