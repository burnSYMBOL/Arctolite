using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Arctolite.Core.Apps.AI;

namespace Arctolite.Core.Apps.Translate;

/// <summary>
/// Downloads one file to a path: resumes a ".part" left by an earlier try (HTTP Range), refuses anything bigger than
/// expected, checks the size and SHA-256, and only then moves it into place. A file that fails is deleted. Several
/// addresses can be given for the same file (the next is tried when one can't be reached).
/// </summary>
public static class TranslateDownloads
{
    public static async Task FetchAsync(HttpClient http, IReadOnlyList<string> urls, long size, string sha256, string destination, IProgress<long>? progress, CancellationToken ct)
    {
        if (File.Exists(destination) && new FileInfo(destination).Length == size && (await Sha256Async(destination, ct).ConfigureAwait(false)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
        {
            progress?.Report(size);
            return;
        }
        Exception? last = null;
        foreach (var url in urls)
        {
            try { await FetchOneAsync(http, url, size, sha256, destination, progress, ct).ConfigureAwait(false); return; }
            catch (OperationCanceledException) { throw; }
            catch (InvalidDataException) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or IOException) { last = ex; }
        }
        throw last ?? new IOException("No address to download from.");
    }

    static async Task FetchOneAsync(HttpClient http, string url, long size, string sha256, string destination, IProgress<long>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var part = destination + ".part";
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > size) { File.Delete(part); have = 0; }
        if (have < size)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", RemoteSettings.UserAgent);
            if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            if (have > 0 && resp.StatusCode != System.Net.HttpStatusCode.PartialContent) have = 0; // the server ignored the range
            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
            var buf = new byte[1 << 17];
            long done = have, reported = 0;
            int r;
            progress?.Report(done);
            while ((r = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                done += r;
                if (done > size) { dst.Close(); File.Delete(part); throw new InvalidDataException(Path.GetFileName(destination) + " is bigger than expected; it was deleted."); }
                await dst.WriteAsync(buf.AsMemory(0, r), ct).ConfigureAwait(false);
                if (done - reported >= 1 << 19 || done == size) { reported = done; progress?.Report(done); }
            }
        }
        if (new FileInfo(part).Length != size) throw new IOException(Path.GetFileName(destination) + ": the download stopped early. Try again.");
        var hash = await Sha256Async(part, ct).ConfigureAwait(false);
        if (!hash.Equals(sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(part);
            throw new InvalidDataException(Path.GetFileName(destination) + " didn't pass its integrity check (SHA-256); it was deleted. Try again.");
        }
        File.Move(part, destination, overwrite: true);
    }

    public static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false));
    }
}

/// <summary>What's written next to a downloaded pair once every file passed its check.</summary>
public sealed record InstalledPair(string From, string To, string Version, List<RemoteFile> Files, DateTimeOffset Installed)
{
    public string Key => From + To;
    public PairModel AsModel() => new(From, To, Version, Files);
}

/// <summary>
/// The engine, the language models and the speech models on disk (%LOCALAPPDATA%\Arctolite\Translate):
/// <c>engine\</c> holds the pinned Bergamot build, <c>models\deen\</c> one folder per pair with a <c>ready.json</c>
/// written last (a folder without one is an unfinished download), <c>catalog\</c> the last model list so the app
/// knows what exists while offline.
/// </summary>
public sealed class ModelStore
{
    public string Root { get; }
    public ModelStore(string root) { Root = root; }

    public string EngineDir => Path.Combine(Root, "engine");
    public string ModelsDir => Path.Combine(Root, "models");
    public string CatalogDir => Path.Combine(Root, "catalog");
    public string WasmPath => Path.Combine(EngineDir, "bergamot-translator.wasm");
    public string GluePath => Path.Combine(EngineDir, "bergamot-translator.js");
    public string PairDir(string key) => Path.Combine(ModelsDir, SafeKey(key));

    static string SafeKey(string key) => new(key.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').ToArray());

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    // ───────── what's here ─────────

    public bool EngineReady => Ok(WasmPath, EnginePins.WasmSize) && Ok(GluePath, EnginePins.GlueSize);
    static bool Ok(string path, long size) { try { return new FileInfo(path) is { Exists: true } f && f.Length == size; } catch { return false; } }

    /// <summary>A downloaded pair (null when it isn't, or a file has gone missing).</summary>
    public InstalledPair? Installed(string key)
    {
        try
        {
            var dir = PairDir(key);
            var manifest = Path.Combine(dir, "ready.json");
            if (!File.Exists(manifest)) return null;
            var p = JsonSerializer.Deserialize<InstalledPair>(File.ReadAllText(manifest), Json);
            if (p is null || p.Key != key || p.Files.Count == 0) return null;
            foreach (var f in p.Files) if (!Ok(Path.Combine(dir, SafeName(f.Name)), f.Size)) return null;
            return p;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public bool IsInstalled(PairModel p) => Installed(p.Key) is not null;

    public IEnumerable<InstalledPair> AllInstalled()
    {
        if (!Directory.Exists(ModelsDir)) yield break;
        foreach (var d in Directory.EnumerateDirectories(ModelsDir))
            if (Installed(Path.GetFileName(d)) is { } p) yield return p;
    }

    /// <summary>A language counts as downloaded when every model the catalog has for it (both ways with English) is here.</summary>
    public bool LanguageInstalled(LanguageCatalog catalog, string code)
    {
        if (code == TranslateLanguages.Pivot) return true;
        var pack = catalog.PackFor(code);
        if (pack.Count == 0) return Installed(code + TranslateLanguages.Pivot) is not null || Installed(TranslateLanguages.Pivot + code) is not null;
        return pack.All(IsInstalled);
    }

    /// <summary>A newer release of a downloaded language's models is in the catalog.</summary>
    public bool UpdateAvailable(LanguageCatalog catalog, string code) =>
        catalog.PackFor(code).Any(p => Installed(p.Key) is { } have && have.Version != p.Version);

    public long BytesOnDisk(string? key = null)
    {
        try
        {
            var dir = key is null ? Root : PairDir(key);
            return Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
        }
        catch { return 0; }
    }

    /// <summary>A record's file name as saved (path characters removed, so a record can't write outside its folder).</summary>
    public static string SafeName(string name) => new(Path.GetFileName(name).Where(c => c is not ('/' or '\\' or ':')).ToArray());

    /// <summary>The path a pair's file is loaded from.</summary>
    public string FilePath(InstalledPair p, RemoteFile f) => Path.Combine(PairDir(p.Key), SafeName(f.Name));

    // ───────── downloading ─────────

    /// <summary>Downloads Bergamot (pinned by hash) if it isn't here.</summary>
    public async Task EnsureEngineAsync(HttpClient http, string attachmentsBase, string? wasmRecordsJson, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var wasm = EnginePins.WasmFile(wasmRecordsJson);
        var url = RemoteSettings.FileUrl(attachmentsBase, wasm.Location) ?? RemoteSettings.FileUrl(RemoteSettings.DefaultAttachmentsBase, EnginePins.WasmLocation)!;
        long total = EnginePins.WasmSize + EnginePins.GlueSize;
        await TranslateDownloads.FetchAsync(http, new[] { url }, EnginePins.WasmSize, EnginePins.WasmSha256, WasmPath,
            new Progress<long>(n => progress?.Report(new DownloadProgress("Translation engine", n, total))), ct).ConfigureAwait(false);
        await TranslateDownloads.FetchAsync(http, EnginePins.GlueUrls, EnginePins.GlueSize, EnginePins.GlueSha256, GluePath,
            new Progress<long>(n => progress?.Report(new DownloadProgress("Translation engine", EnginePins.WasmSize + n, total))), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads a language (its models both ways with English): each file is checked against the record's SHA-256,
    /// then ready.json is written, then files from an older release are removed.
    /// </summary>
    public async Task DownloadLanguageAsync(HttpClient http, LanguageCatalog catalog, string attachmentsBase, string code, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var pack = catalog.PackFor(code).Where(p => Installed(p.Key) is not { } have || have.Version != p.Version).ToList();
        long total = pack.Sum(p => p.Size), before = 0;
        var what = TranslateLanguages.Name(code);
        foreach (var pair in pack)
        {
            var dir = PairDir(pair.Key);
            Directory.CreateDirectory(dir);
            foreach (var f in pair.Files)
            {
                var url = RemoteSettings.FileUrl(attachmentsBase, f.Location) ?? throw new InvalidDataException("The model list has a bad address for " + f.Name + ".");
                long b = before;
                await TranslateDownloads.FetchAsync(http, new[] { url }, f.Size, f.Sha256, Path.Combine(dir, SafeName(f.Name)),
                    new Progress<long>(n => progress?.Report(new DownloadProgress(what, b + n, total))), ct).ConfigureAwait(false);
                before += f.Size;
            }
            var installed = new InstalledPair(pair.From, pair.To, pair.Version, pair.Files.ToList(), DateTimeOffset.Now);
            var tmp = Path.Combine(dir, "ready.json.tmp");
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(installed, Json), ct).ConfigureAwait(false);
            File.Move(tmp, Path.Combine(dir, "ready.json"), true);
            var keep = pair.Files.Select(f => SafeName(f.Name)).Append("ready.json").ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var old in Directory.EnumerateFiles(dir))
                if (!keep.Contains(Path.GetFileName(old))) { try { File.Delete(old); } catch { } }
        }
    }

    /// <summary>Removes a language's models (both directions). English has none.</summary>
    public void DeleteLanguage(string code)
    {
        if (code == TranslateLanguages.Pivot) return;
        foreach (var key in new[] { code + TranslateLanguages.Pivot, TranslateLanguages.Pivot + code })
        {
            var dir = PairDir(key);
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>The downloaded languages (from the pair folders, so this works with no model list at all).</summary>
    public IReadOnlyList<string> InstalledLanguages() => AllInstalled()
        .Select(p => p.From == TranslateLanguages.Pivot ? p.To : p.From).Distinct().OrderBy(TranslateLanguages.Name, StringComparer.CurrentCulture).ToList();

    // ───────── Vosk speech models (conversation mode) ─────────

    public string SpeechDir => Path.Combine(Root, "speech");
    string VoskFolder(string code) => Path.Combine(SpeechDir, SafeKey(code));

    /// <summary>The unpacked model folder for a language (the one Vosk opens), or null when it isn't downloaded.</summary>
    public string? VoskModelDir(string code)
    {
        if (VoskModels.For(code) is not { } m) return null;
        var dir = Path.Combine(VoskFolder(code), m.Name);
        return File.Exists(Path.Combine(VoskFolder(code), "ready.txt")) && Directory.Exists(dir) ? dir : null;
    }

    public bool VoskReady(string code) => VoskModelDir(code) is not null;

    /// <summary>Downloads a language's Vosk model (checked by its pinned SHA-256) and unpacks it.</summary>
    public async Task DownloadVoskAsync(HttpClient http, VoskLanguageModel m, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (VoskReady(m.Code)) return;
        Directory.CreateDirectory(SpeechDir);
        var zip = Path.Combine(SpeechDir, m.Name + ".zip");
        await TranslateDownloads.FetchAsync(http, new[] { m.Url }, m.Size, m.Sha256, zip,
            new Progress<long>(n => progress?.Report(new DownloadProgress(TranslateLanguages.Name(m.Code) + " speech", n, m.Size))), ct).ConfigureAwait(false);
        await Task.Run(() =>
        {
            var tmp = Path.Combine(SpeechDir, "_unpack-" + SafeKey(m.Code));
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            System.IO.Compression.ZipFile.ExtractToDirectory(zip, tmp, true); // refuses entries outside tmp
            var dirs = Directory.GetDirectories(tmp);
            // The model's folder: named after the zip, or the only folder in it.
            var top = dirs.FirstOrDefault(d => Path.GetFileName(d).Equals(m.Name, StringComparison.OrdinalIgnoreCase))
                ?? (dirs.Length == 1 ? dirs[0] : throw new InvalidDataException(m.Name + ".zip doesn't contain the model folder."));
            var target = VoskFolder(m.Code);
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.CreateDirectory(target);
            Directory.Move(top, Path.Combine(target, m.Name));
            File.WriteAllText(Path.Combine(target, "ready.txt"), m.Name + " " + m.Sha256);
            Directory.Delete(tmp, true);
            File.Delete(zip);
        }, ct).ConfigureAwait(false);
    }

    public void DeleteVosk(string code)
    {
        try { if (Directory.Exists(VoskFolder(code))) Directory.Delete(VoskFolder(code), true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ───────── the model list, cached ─────────

    public string CatalogFile => Path.Combine(CatalogDir, "translations-models.json");
    public string WasmRecordsFile => Path.Combine(CatalogDir, "translations-wasm.json");
    public string ServerFile => Path.Combine(CatalogDir, "server.json");

    public DateTime CatalogFetched => File.Exists(CatalogFile) ? File.GetLastWriteTimeUtc(CatalogFile) : DateTime.MinValue;

    /// <summary>The cached catalog plus whatever is installed (so a pair that's since been withdrawn still works).</summary>
    public LanguageCatalog LoadCatalog()
    {
        LanguageCatalog c = LanguageCatalog.Empty;
        try { if (File.Exists(CatalogFile)) c = LanguageCatalog.Parse(File.ReadAllText(CatalogFile)); }
        catch (Exception ex) when (ex is IOException or JsonException or FormatException) { }
        return c.With(AllInstalled().Select(p => p.AsModel()));
    }

    public string AttachmentsBase()
    {
        try { if (File.Exists(ServerFile) && RemoteSettings.AttachmentsBase(File.ReadAllText(ServerFile)) is { } b) return b; } catch (IOException) { }
        return RemoteSettings.DefaultAttachmentsBase;
    }

    public string? WasmRecords() { try { return File.Exists(WasmRecordsFile) ? File.ReadAllText(WasmRecordsFile) : null; } catch (IOException) { return null; } }

    /// <summary>Fetches the server's attachment address and both record lists, checks they parse, then saves them.</summary>
    public async Task<LanguageCatalog> RefreshCatalogAsync(HttpClient http, CancellationToken ct)
    {
        async Task<string> Get(string url)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", RemoteSettings.UserAgent);
            req.Headers.Accept.ParseAdd("application/json");
            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        var server = await Get(RemoteSettings.Server).ConfigureAwait(false);
        var models = await Get(RemoteSettings.RecordsUrl(RemoteSettings.ModelsCollection)).ConfigureAwait(false);
        var wasm = await Get(RemoteSettings.RecordsUrl(RemoteSettings.WasmCollection)).ConfigureAwait(false);
        var catalog = LanguageCatalog.Parse(models); // throws on nonsense, before anything is saved
        if (catalog.IsEmpty) throw new InvalidDataException("The model list is empty.");
        Directory.CreateDirectory(CatalogDir);
        foreach (var (file, text) in new[] { (ServerFile, server), (CatalogFile, models), (WasmRecordsFile, wasm) })
        {
            await File.WriteAllTextAsync(file + ".tmp", text, ct).ConfigureAwait(false);
            File.Move(file + ".tmp", file, true);
        }
        return catalog.With(AllInstalled().Select(p => p.AsModel()));
    }
}
