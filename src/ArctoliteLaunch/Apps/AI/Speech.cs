using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Speech;
using Arctolite.Services;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// One file of an optional speech component, pinned by size and SHA-256. <see cref="Unzip"/>: a zip unpacked into the
/// speech folder; <see cref="Extract"/> (3.7) unpacks it some other way instead (a NuGet package's DLLs, a .tar.bz2).
/// </summary>
internal sealed record SpeechFile(string Name, string Url, long Size, string Sha256, bool Unzip, Action<string>? Extract = null);

/// <summary>An optional speech component (downloaded the first time it's used).</summary>
internal sealed record SpeechComponent(string Key, string Title, SpeechFile[] Files, string ReadyFile)
{
    public long Size => Files.Sum(f => f.Size);
    public bool IsReady => File.Exists(Path.Combine(SpeechAssets.Dir, ReadyFile));
}

/// <summary>
/// A Piper voice the settings offer, with its licence as its model card states it. <see cref="Commercial"/> is false
/// when the voice (or the voice it was fine-tuned from) may only be used privately or for research.
/// </summary>
internal sealed record PiperVoice(string Key, string Name, string Accent, string Gender, string License, bool Commercial,
    long OnnxSize, string OnnxSha, long JsonSize, string JsonSha, string Path, string Locale = "en_US", string Quality = "medium");

/// <summary>
/// The speech add-ons: Vosk (speech to text, x64) with its small English model, and Piper (text to speech) with a few
/// English voices. Downloaded on demand into %LOCALAPPDATA%\Arctolite\AI\speech, resumed after an interruption and
/// checked against the SHA-256 pinned here before they're used. (Windows' own voices need no download at all: see
/// <see cref="WindowsVoices"/>.)
/// </summary>
internal static class SpeechAssets
{
    public static string Dir
    {
        get
        {
            var d = System.IO.Path.Combine(AppHost.DataDir(AIApp.Info), "speech");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }
    }

    /// <summary>
    /// rhasspy/piper-voices at 2026-10-30, before the voices were retrained for Piper 1.5: the November 2026 retrains of
    /// amy, ryan and alan have multi-character phonemes in their id map and make Piper 2023.11.14-2 (the build
    /// downloaded below) stop with "Phonemes must be one codepoint". The voices offered (in every language) are listed,
    /// with why some were left out, in <see cref="VoiceCatalog"/>, shared with Arctolite Bible and Translate.
    /// </summary>
    public const string VoicesRevision = VoiceCatalog.Revision;

    public static readonly SpeechComponent VoskRuntime = new("vosk", "Vosk speech recognition", new[]
    {
        new SpeechFile("vosk-win64-0.3.45.zip", "https://github.com/alphacep/vosk-api/releases/download/v0.3.45/vosk-win64-0.3.45.zip", 14_882_445, "f1dcc9cca460630f81ea8f71794f69c80bed6556d2a4e6237b5785e1d2dff34b", true),
    }, @"vosk-win64-0.3.45\libvosk.dll");

    public static readonly SpeechComponent VoskModel = new("vosk-model", "English speech model", new[]
    {
        new SpeechFile("vosk-model-small-en-us-0.15.zip", "https://alphacephei.com/vosk/models/vosk-model-small-en-us-0.15.zip", 41_205_931, "30f26242c4eb449f948e42cb302dd7a686cb29a3423a8367f99ff41780942498", true),
    }, @"vosk-model-small-en-us-0.15\am\final.mdl");

    public static readonly SpeechComponent Piper = new("piper", "Piper text to speech", new[]
    {
        new SpeechFile("piper_windows_amd64.zip", "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip", 22_477_236, "f3c58906402b24f3a96d92145f58acba6d86c9b5db896d207f78dc80811efcea", true),
    }, @"piper\piper.exe");

    /// <summary>
    /// Every natural voice (<see cref="VoiceCatalog.All"/>, all languages). The first is the default: public domain,
    /// trained from scratch, fine for any use.
    /// </summary>
    public static readonly IReadOnlyList<PiperVoice> VoiceList = VoiceCatalog.All
        .Select(v => new PiperVoice(v.Key, v.Name, v.Accent, v.Gender, v.License, v.Commercial, v.OnnxSize, v.OnnxSha, v.JsonSize, v.JsonSha, v.Path, v.Locale, v.Quality))
        .ToList();

    public static PiperVoice FindVoice(string? key) => VoiceList.FirstOrDefault(v => v.Key == key) ?? VoiceList[0];

    /// <summary>Files carry the pinned revision in their name, so a voice from an older pin is never mistaken for this one.</summary>
    static string FileBase(PiperVoice v) => $"{VoiceCatalog.FileSafe(v.Key)}.{VoicesRevision[..8]}";

    public static SpeechComponent Voice(string key)
    {
        var v = FindVoice(key);
        var b = FileBase(v);
        var nv = VoiceCatalog.Find(v.Key)!;
        return new SpeechComponent("voice-" + VoiceCatalog.FileSafe(v.Key), "Voice: " + v.Name, new[]
        {
            new SpeechFile(b + ".onnx", VoiceCatalog.OnnxUrl(nv), v.OnnxSize, v.OnnxSha, false),
            new SpeechFile(b + ".onnx.json", VoiceCatalog.JsonUrl(nv), v.JsonSize, v.JsonSha, false),
        }, b + ".onnx.json");
    }

    /// <summary>Piper reads "model.onnx.json" next to "model.onnx".</summary>
    public static string VoiceModelPath(string key) => System.IO.Path.Combine(Dir, FileBase(FindVoice(key)) + ".onnx");

    /// <summary>
    /// Deletes one downloaded voice (stop whatever is reading with it first: Windows won't delete a file Piper has open).
    /// True when it's gone.
    /// </summary>
    public static bool DeleteVoice(string key)
    {
        if (VoiceCatalog.Find(key) is null) return false;
        var b = FileBase(FindVoice(key));
        bool ok = true;
        foreach (var name in new[] { b + ".onnx", b + ".onnx.json", b + ".onnx.part", b + ".onnx.json.part" })
        {
            try { var f = System.IO.Path.Combine(Dir, name); if (File.Exists(f)) File.Delete(f); }
            catch (Exception ex) { ok = false; Log.Warn("Voice delete: " + ex.Message); }
        }
        return ok;
    }

    /// <summary>
    /// Voices saved by earlier versions under their bare names (en_US-amy-medium.onnx: some of those were the
    /// retrained ones Piper can't read). Removed so they don't take up space.
    /// </summary>
    public static void RemoveStaleVoices()
    {
        try
        {
            var keep = VoiceList.SelectMany(v => new[] { FileBase(v) + ".onnx", FileBase(v) + ".onnx.json" }).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(Dir, "*.onnx*"))
            {
                var name = System.IO.Path.GetFileName(f);
                if (keep.Contains(name) || name.EndsWith(".part", StringComparison.OrdinalIgnoreCase) && keep.Contains(name[..^5])) continue;
                if (name.StartsWith("en_", StringComparison.Ordinal)) File.Delete(f);
            }
        }
        catch (Exception ex) { Log.Warn("Speech cleanup: " + ex.Message); }
    }

    // ───────── Kokoro (Natural HD voices, 3.7) ─────────

    /// <summary>"win-x64" or "win-arm64" (null on a processor sherpa-onnx has no Windows build for).</summary>
    public static string? KokoroRid => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 => "win-x64",
        Architecture.Arm64 => "win-arm64",
        _ => null,
    };

    public static bool KokoroSupported => KokoroRid is not null;

    /// <summary>sherpa-onnx's native runtime for this processor (from nuget.org: a zip; only its two DLLs are kept).</summary>
    public static readonly SpeechComponent? SherpaRuntime = KokoroRid is { } rid && KokoroCatalog.Runtime(rid) is { } rt
        ? new("sherpa-onnx", "sherpa-onnx speech engine", new[]
        {
            new SpeechFile($"sherpa-onnx.runtime.{rid}.{KokoroCatalog.RuntimeVersion}.nupkg", rt.Url, rt.Size, rt.Sha, false, nupkg => UnpackNuget(nupkg, rid)),
        }, Path.Combine(KokoroCatalog.RuntimeFolder, "sherpa-onnx-c-api.dll"))
        : null;

    /// <summary>The Kokoro model (every HD voice): a .tar.bz2 of which only <see cref="KokoroCatalog.ModelFiles"/> are kept.</summary>
    public static readonly SpeechComponent KokoroModel = new("kokoro", "Natural HD voices (Kokoro)", new[]
    {
        new SpeechFile(KokoroCatalog.ModelFolder + ".tar.bz2", KokoroCatalog.ModelUrl, KokoroCatalog.ModelSize, KokoroCatalog.ModelSha, false, UnpackKokoro),
    }, Path.Combine(KokoroCatalog.ModelFolder, "model.onnx"));

    public static string KokoroDir => Path.Combine(Dir, KokoroCatalog.ModelFolder);
    public static string SherpaDir => Path.Combine(Dir, KokoroCatalog.RuntimeFolder);

    /// <summary>What Kokoro needs: the engine and the model.</summary>
    public static IReadOnlyList<SpeechComponent> KokoroParts => SherpaRuntime is { } r ? new[] { r, KokoroModel } : new[] { KokoroModel };

    public static bool KokoroReady => SherpaRuntime is { IsReady: true } && KokoroModel.IsReady;

    public static long KokoroDownloadSize => KokoroParts.Where(p => !p.IsReady).Sum(p => p.Size);

    static void UnpackNuget(string nupkg, string rid)
    {
        var tmp = Path.Combine(Dir, "_unpack-sherpa");
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        using (var zip = ZipFile.OpenRead(nupkg))
            foreach (var e in zip.Entries)
            {
                // Only runtimes/<rid>/native/*.dll; names are taken from the entry's last part, so nothing lands outside tmp.
                if (!e.FullName.StartsWith($"runtimes/{rid}/native/", StringComparison.OrdinalIgnoreCase) || !e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                e.ExtractToFile(Path.Combine(tmp, e.Name), true);
            }
        if (!File.Exists(Path.Combine(tmp, "sherpa-onnx-c-api.dll")) || !File.Exists(Path.Combine(tmp, "onnxruntime.dll")))
            throw new InvalidDataException("The sherpa-onnx package didn't have its DLLs.");
        if (Directory.Exists(SherpaDir)) Directory.Delete(SherpaDir, true);
        Directory.Move(tmp, SherpaDir);
    }

    static void UnpackKokoro(string archive)
    {
        var tmp = Path.Combine(Dir, "_unpack-kokoro");
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        var wanted = KokoroCatalog.ModelFiles.ToHashSet(StringComparer.Ordinal);
        using (var file = File.OpenRead(archive))
        using (var bz = new ICSharpCode.SharpZipLib.BZip2.BZip2InputStream(file))
        using (var tar = new System.Formats.Tar.TarReader(bz))
        {
            while (tar.GetNextEntry() is { } e)
            {
                // Only the files named in the catalog, straight under the package folder (espeak-ng data and the
                // Chinese rules are skipped); the name is checked, so nothing lands outside tmp.
                var parts = e.Name.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (e.EntryType is not (System.Formats.Tar.TarEntryType.RegularFile or System.Formats.Tar.TarEntryType.V7RegularFile)) continue;
                if (parts.Length != 2 || parts[0] != KokoroCatalog.ModelFolder || !wanted.Contains(parts[1])) continue;
                e.ExtractToFile(Path.Combine(tmp, parts[1]), true);
            }
        }
        if (wanted.Any(n => !File.Exists(Path.Combine(tmp, n)))) throw new InvalidDataException("The Kokoro package is missing files.");
        if (Directory.Exists(KokoroDir)) Directory.Delete(KokoroDir, true);
        Directory.Move(tmp, KokoroDir);
    }

    // ───────── Accurate speech recognition (sherpa-onnx, 3.10) ─────────

    /// <summary>sherpa-onnx has a build for this processor (x64 and ARM64; it also runs the Kokoro voices).</summary>
    public static bool AccurateSupported => SherpaRuntime is not null;

    /// <summary>Silero VAD: where speech starts and pauses (shared by every Accurate model).</summary>
    public static readonly SpeechComponent SileroVad = new("silero-vad", "Voice detection (Silero VAD)", new[]
    {
        new SpeechFile(AsrCatalog.VadName, AsrCatalog.VadUrl, AsrCatalog.VadSize, AsrCatalog.VadSha256, false),
    }, AsrCatalog.VadName);

    public static string VadPath => Path.Combine(Dir, AsrCatalog.VadName);

    /// <summary>One speech model: a .tar.bz2 of which only the model's files are kept, in its own folder.</summary>
    public static SpeechComponent AsrModelPart(AsrModel m) => new("asr-" + m.Key, "Speech recognition: " + m.Name, new[]
    {
        new SpeechFile(m.Folder + ".tar.bz2", m.Url, m.Size, m.Sha256, false, a => UnpackAsr(a, m)),
    }, Path.Combine(m.Folder, m.Files[^1]));

    public static string AsrDir(AsrModel m) => Path.Combine(Dir, m.Folder);

    /// <summary>What Accurate recognition with this model needs: the engine (shared with Kokoro), the VAD and the model.</summary>
    public static IReadOnlyList<SpeechComponent> AccurateParts(AsrModel m) =>
        SherpaRuntime is { } r ? new[] { r, SileroVad, AsrModelPart(m) } : Array.Empty<SpeechComponent>();

    public static bool AccurateReady(AsrModel m) => AccurateSupported && AccurateParts(m).All(p => p.IsReady);

    static void UnpackAsr(string archive, AsrModel m)
    {
        var tmp = Path.Combine(Dir, "_unpack-asr");
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        try
        {
            // Only the model's own files, straight under its folder (test recordings and fp32 copies are skipped); the
            // names are checked in AsrCatalog.Keep, so nothing lands outside tmp.
            using var file = File.OpenRead(archive);
            using var bz = new ICSharpCode.SharpZipLib.BZip2.BZip2InputStream(file);
            AsrCatalog.ExtractModel(bz, m, tmp);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn($"Speech model unpack ({m.Url}): " + ex);
            // A broken archive is downloaded again next time rather than unpacked again.
            try { File.Delete(archive); } catch { }
            throw;
        }
        var dir = AsrDir(m);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.Move(tmp, dir);
    }

    /// <summary>Deletes one Accurate speech model (let go of it first). True when it's gone.</summary>
    public static bool DeleteAsr(AsrModel m)
    {
        try { SherpaAsr.UnloadUnused(); if (Directory.Exists(AsrDir(m))) Directory.Delete(AsrDir(m), true); return true; }
        catch (Exception ex) { Log.Warn("Speech model delete: " + ex.Message); return false; }
    }

    /// <summary>Deletes the Kokoro model (the engine's DLLs stay while loaded). True when it's gone.</summary>
    public static bool DeleteKokoro()
    {
        try { if (Directory.Exists(KokoroDir)) Directory.Delete(KokoroDir, true); return true; }
        catch (Exception ex) { Log.Warn("Kokoro delete: " + ex.Message); return false; }
    }

    /// <summary>Vosk ships for x64 only; on ARM64 Windows' own dictation is used instead.</summary>
    public static bool VoskSupported => RuntimeInformation.ProcessArchitecture == Architecture.X64;

    static readonly HttpClient Http = MakeHttp();
    static readonly SemaphoreSlim Gate = new(1, 1);

    static HttpClient MakeHttp()
    {
        // Redirects are followed by hand (SendFollowingAsync), so a failure names the host it happened at.
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.None, PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(Arctolite.Core.Apps.AI.Tools.ToolHttp.UserAgent);
        return h;
    }

    /// <summary>Downloads, checks and unpacks whatever of the components is missing.</summary>
    public static async Task EnsureAsync(IReadOnlyList<SpeechComponent> parts, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            try { File.Delete(Path.Combine(Dir, PendingMarker)); } catch { }
            var todo = parts.Where(p => !p.IsReady).ToList();
            long total = todo.Sum(p => p.Size), before = 0;
            foreach (var part in todo)
            {
                foreach (var f in part.Files)
                {
                    long b = before;
                    var dest = Path.Combine(Dir, f.Name);
                    await DownloadAsync(f, dest, new Progress<long>(n => progress?.Report(new DownloadProgress(part.Title, b + n, total))), ct).ConfigureAwait(false);
                    before += f.Size;
                    if (f.Extract is not null) { f.Extract(dest); try { File.Delete(dest); } catch { } }
                    else if (f.Unzip) Unpack(dest, part.Key);
                }
            }
        }
        finally { Gate.Release(); }
    }

    static async Task DownloadAsync(SpeechFile f, string dest, IProgress<long> progress, CancellationToken ct)
    {
        if (File.Exists(dest) && new FileInfo(dest).Length == f.Size && await HashOk(dest, f.Sha256, ct).ConfigureAwait(false)) return;
        var part = dest + ".part";
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > f.Size) { File.Delete(part); have = 0; }
        if (have < f.Size)
        {
            using var resp = await SendFollowingAsync(f, have, ct).ConfigureAwait(false);
            bool resumed = have > 0 && resp.StatusCode == System.Net.HttpStatusCode.PartialContent;
            if (!resumed) have = 0;
            await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (var output = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
            {
                var buf = new byte[1 << 16];
                long done = have;
                int n;
                var last = Stopwatch.StartNew();
                while (true)
                {
                    try { n = await input.ReadAsync(buf, ct).ConfigureAwait(false); }
                    catch (Exception ex) when (ex is IOException or HttpRequestException && !ct.IsCancellationRequested)
                    {
                        // Cut off part-way: what arrived is kept, and the next try resumes from there.
                        var at = resp.RequestMessage?.RequestUri?.Host ?? new Uri(f.Url).Host;
                        Log.Warn($"Speech download: {f.Url} broke off at {at} after {done} bytes: {ex.Message}");
                        throw new SpeechDownloadException(SpeechDownload.Describe(f.Name, f.Url, at, null, ex.Message), f.Url, at, null, ex);
                    }
                    if (n <= 0) break;
                    await output.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    done += n;
                    if (last.ElapsedMilliseconds > 120) { progress.Report(done); last.Restart(); }
                    if (done > f.Size + 1024) throw new InvalidDataException($"{f.Name} is bigger than expected.");
                }
                progress.Report(done);
            }
        }
        if (!await HashOk(part, f.Sha256, ct).ConfigureAwait(false))
        {
            File.Delete(part);
            Log.Warn($"Speech download: {f.Url} failed its SHA-256 check (expected {f.Sha256}).");
            throw new InvalidDataException($"{f.Name} didn't pass its integrity check (SHA-256). Try again. Address: {f.Url}");
        }
        File.Move(part, dest, true);
    }

    /// <summary>
    /// GET (from byte <paramref name="from"/>) following redirects by hand, https only. Any failure is a
    /// <see cref="SpeechDownloadException"/> naming the address and the host it failed at, and is logged.
    /// </summary>
    static async Task<HttpResponseMessage> SendFollowingAsync(SpeechFile f, long from, CancellationToken ct)
    {
        var url = new Uri(f.Url);
        for (int hop = 0; ; hop++)
        {
            HttpResponseMessage resp;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                if (from > 0) req.Headers.Range = new RangeHeaderValue(from, null);
                resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                var detail = (ex.InnerException ?? ex).Message;
                var msg = SpeechDownload.Describe(f.Name, f.Url, url.Host, null, detail);
                Log.Warn($"Speech download: {f.Url} failed at {url}: {ex}");
                throw new SpeechDownloadException(msg, f.Url, url.Host, null, ex);
            }
            int code = (int)resp.StatusCode;
            if (code is >= 300 and < 400 && code != 304)
            {
                var next = SpeechDownload.Next(url, resp.Headers.Location);
                resp.Dispose();
                if (next is null || hop >= SpeechDownload.MaxRedirects)
                {
                    Log.Warn($"Speech download: {f.Url}: bad or too many redirects at {url.Host}");
                    throw new SpeechDownloadException(SpeechDownload.Describe(f.Name, f.Url, url.Host, code, null), f.Url, url.Host, code);
                }
                url = next;
                continue;
            }
            if (!resp.IsSuccessStatusCode)
            {
                resp.Dispose();
                Log.Warn($"Speech download: {f.Url}: HTTP {code} at {url.Host} ({url.GetLeftPart(UriPartial.Path)})");
                throw new SpeechDownloadException(SpeechDownload.Describe(f.Name, f.Url, url.Host, code, null), f.Url, url.Host, code);
            }
            return resp;
        }
    }

    static async Task<bool> HashOk(string path, string sha, CancellationToken ct)
    {
        await using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);
        var h = await SHA256.HashDataAsync(s, ct).ConfigureAwait(false);
        return Convert.ToHexString(h).Equals(sha, StringComparison.OrdinalIgnoreCase);
    }

    static void Unpack(string zip, string key)
    {
        var tmp = Path.Combine(Dir, "_unpack-" + key);
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        ZipFile.ExtractToDirectory(zip, tmp, true); // refuses entries that would land outside tmp
        foreach (var d in Directory.GetDirectories(tmp))
        {
            var target = Path.Combine(Dir, Path.GetFileName(d));
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(d, target);
        }
        foreach (var file in Directory.GetFiles(tmp)) File.Move(file, Path.Combine(Dir, Path.GetFileName(file)), true);
        Directory.Delete(tmp, true);
        try { File.Delete(zip); } catch { }
    }

    /// <summary>Removes every downloaded speech file.</summary>
    const string VoskFolder = "vosk-win64-0.3.45", PendingMarker = "delete-vosk-runtime";

    /// <summary>
    /// Removes every downloaded speech file. Stop listening and reading aloud first. Vosk's DLLs can't be removed
    /// while they're loaded in this process: they're left and removed the next time the app opens (returns false then).
    /// </summary>
    public static bool DeleteAll()
    {
        bool all = true;
        var dir = Dir;
        SherpaAsr.UnloadUnused();
        foreach (var entry in Directory.EnumerateFileSystemEntries(dir).ToList())
        {
            var name = Path.GetFileName(entry);
            if (name == VoskFolder && VoskDictation.LibraryLoaded) { all = false; continue; }
            if (name == KokoroCatalog.RuntimeFolder && SherpaNative.Loaded) { all = false; continue; }
            try
            {
                if (Directory.Exists(entry)) Directory.Delete(entry, true);
                else File.Delete(entry);
            }
            catch (Exception ex) { all = false; Log.Warn("Speech delete: " + ex.Message); }
        }
        if (!all && VoskDictation.LibraryLoaded)
            try { File.WriteAllText(Path.Combine(dir, PendingMarker), ""); } catch { }
        return all;
    }

    /// <summary>Finishes a "delete speech files" that had to leave Vosk's DLLs behind (call before Vosk is loaded).</summary>
    public static void FinishPendingDelete()
    {
        try
        {
            var marker = Path.Combine(Dir, PendingMarker);
            if (!File.Exists(marker) || VoskDictation.LibraryLoaded) return;
            var vosk = Path.Combine(Dir, VoskFolder);
            if (Directory.Exists(vosk)) Directory.Delete(vosk, true);
            File.Delete(marker);
        }
        catch (Exception ex) { Log.Warn("Speech delete: " + ex.Message); }
    }

    public static long BytesOnDisk()
    {
        try { return new DirectoryInfo(Dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); } catch { return 0; }
    }
}

/// <summary>Speech to text: listens until a pause (or <see cref="Stop"/>) and returns what was said.</summary>
internal interface IDictation
{
    /// <summary>Live text while listening (raised on any thread).</summary>
    event Action<string>? Partial;
    /// <summary>The microphone level 0..1 (raised on any thread, about 10 times a second).</summary>
    event Action<double>? Level;
    /// <summary>Push to talk: keep listening through pauses until <see cref="Stop"/> (set before listening).</summary>
    bool Hold { get; set; }
    Task<string> ListenAsync(CancellationToken ct);
    /// <summary>Stops listening and keeps what was heard.</summary>
    void Stop();
}

/// <summary>
/// Vosk (offline, x64) fed from the microphone through WinMM's waveIn: 16 kHz, mono, 16-bit. Everything runs on its
/// own thread; it stops after about 1.5 s of silence once you've spoken, 8 s if nothing is said, or after a minute
/// (<see cref="VadSettings.Dictation"/>); in <see cref="Hold"/> mode only <see cref="Stop"/> ends it.
/// </summary>
internal sealed class VoskDictation : IDictation
{
    public event Action<string>? Partial;
    public event Action<double>? Level;
    public bool Hold { get; set; }
    volatile bool _stop;
    readonly string? _modelDir;

    /// <param name="modelDir">Another Vosk model's folder (Arctolite Translate's languages); null for the English one.</param>
    public VoskDictation(string? modelDir = null) => _modelDir = modelDir;

    public void Stop() => _stop = true;

    public Task<string> ListenAsync(CancellationToken ct)
    {
        _stop = false;
        return Task.Factory.StartNew(() => Run(ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    string Run(CancellationToken ct)
    {
        var model = _modelDir is null ? VoskApi.Acquire() : VoskApi.AcquireModel(_modelDir);
        try
        {
            var rec = VoskApi.RecognizerNew(model, 16000f);
            if (rec == IntPtr.Zero) throw new InvalidOperationException("Speech recognition couldn't start.");
            var text = new StringBuilder();
            try
            {
                using var mic = new WaveIn(16000, 3200); // 100 ms buffers
                mic.Start();
                var vad = new VoiceActivityDetector(Hold ? VadSettings.Hold : VadSettings.Dictation);
                string lastPartial = "";
                while (!ct.IsCancellationRequested && !_stop)
                {
                    var chunk = mic.Read(250);
                    if (chunk is null) continue;
                    double rms = VoiceActivityDetector.Rms(chunk);
                    Level?.Invoke(VoiceActivityDetector.Level(rms));
                    bool words = false;
                    if (VoskApi.AcceptWaveform(rec, chunk, chunk.Length) != 0)
                    {
                        var t = VoskApi.Field(VoskApi.Result(rec), "text");
                        if (t.Length > 0) { if (text.Length > 0) text.Append(' '); text.Append(t); words = true; }
                        lastPartial = "";
                        Partial?.Invoke(text.ToString());
                    }
                    else
                    {
                        var p = VoskApi.Field(VoskApi.PartialResult(rec), "partial");
                        if (p != lastPartial) { words = p.Length > 0; lastPartial = p; }
                        Partial?.Invoke(text.Length == 0 ? p : p.Length == 0 ? text.ToString() : text + " " + p);
                    }
                    var e = vad.Feed(rms, chunk.Length / 32, words);
                    if (e is VadEvent.EndOfSpeech or VadEvent.NoSpeech) break;
                }
                mic.Stop();
                ct.ThrowIfCancellationRequested();
                var fin = VoskApi.Field(VoskApi.FinalResult(rec), "text");
                if (fin.Length > 0) { if (text.Length > 0) text.Append(' '); text.Append(fin); }
                return text.ToString();
            }
            finally { VoskApi.RecognizerFree(rec); }
        }
        finally { if (_modelDir is null) VoskApi.Release(); else VoskApi.ReleaseModel(_modelDir); }
    }

    /// <summary>Frees the speech model now if nothing is using it (the DLL stays loaded until the app closes).</summary>
    public static void Unload() { try { VoskApi.FreeModelIfUnused(); } catch { } }

    /// <summary>libvosk.dll is loaded in this process (it stays loaded until the app closes).</summary>
    public static bool LibraryLoaded => VoskApi.Loaded;
}

/// <summary>
/// Vosk's C API, loaded from the downloaded folder the first time it's needed. The model (about 100 MB of memory) is
/// shared by dictation, voice chat and the wake phrase: <see cref="Acquire"/> loads it, <see cref="Release"/> frees it
/// a minute after the last user lets go (or at once with <c>now</c>), so it isn't held while speech isn't used.
/// </summary>
internal static class VoskApi
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void SetLogLevelFn(int level);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr ModelNewFn([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void FreeFn(IntPtr p);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr RecognizerNewFn(IntPtr model, float rate);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr RecognizerNewGrmFn(IntPtr model, float rate, [MarshalAs(UnmanagedType.LPUTF8Str)] string grammar);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AcceptFn(IntPtr rec, byte[] data, int length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr ResultFn(IntPtr rec);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void ResetFn(IntPtr rec);

    static readonly object Lock = new();
    static IntPtr _model;
    static int _users;
    static Timer? _freeLater;
    static ModelNewFn? _modelNew;
    static FreeFn? _modelFree, _recFree;
    static RecognizerNewFn? _recNew;
    static RecognizerNewGrmFn? _recNewGrm;
    static AcceptFn? _accept;
    static ResultFn? _result, _partial, _final;
    static ResetFn? _reset;

    public static bool Loaded => _accept is not null;

    static void Load()
    {
        if (_accept is not null) return;
        var dir = Path.Combine(SpeechAssets.Dir, "vosk-win64-0.3.45");
        // Its MinGW runtime first, so libvosk finds it whatever the DLL search order.
        foreach (var dep in new[] { "libwinpthread-1.dll", "libgcc_s_seh-1.dll", "libstdc++-6.dll" })
        {
            var p = Path.Combine(dir, dep);
            if (File.Exists(p)) NativeLibrary.Load(p);
        }
        var lib = NativeLibrary.Load(Path.Combine(dir, "libvosk.dll"));
        T F<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, name));
        F<SetLogLevelFn>("vosk_set_log_level")(-1);
        _modelNew = F<ModelNewFn>("vosk_model_new");
        _modelFree = F<FreeFn>("vosk_model_free");
        _recNew = F<RecognizerNewFn>("vosk_recognizer_new");
        _recNewGrm = F<RecognizerNewGrmFn>("vosk_recognizer_new_grm");
        _recFree = F<FreeFn>("vosk_recognizer_free");
        _result = F<ResultFn>("vosk_recognizer_result");
        _partial = F<ResultFn>("vosk_recognizer_partial_result");
        _final = F<ResultFn>("vosk_recognizer_final_result");
        _reset = F<ResetFn>("vosk_recognizer_reset");
        _accept = F<AcceptFn>("vosk_recognizer_accept_waveform");
    }

    /// <summary>The model, loaded if needed (about a second). Pair every call with <see cref="Release"/>.</summary>
    public static IntPtr Acquire()
    {
        lock (Lock)
        {
            _freeLater?.Dispose();
            _freeLater = null;
            Load();
            if (_model == IntPtr.Zero)
            {
                var path = Path.Combine(SpeechAssets.Dir, "vosk-model-small-en-us-0.15");
                // Kaldi opens files with narrow (ANSI) paths: use the short 8.3 path when the profile name isn't ASCII.
                if (path.Any(c => c > 127)) path = ShortPath(path);
                _model = _modelNew!(path);
                if (_model == IntPtr.Zero) throw new InvalidOperationException("The speech model couldn't be loaded. Delete the speech files in Settings and try again.");
            }
            _users++;
            return _model;
        }
    }

    /// <summary>Lets go of the model: freed when nobody uses it, at once (<paramref name="now"/>) or after a minute.</summary>
    public static void Release(bool now = false)
    {
        lock (Lock)
        {
            if (_users > 0) _users--;
            if (_users > 0) return;
            _freeLater?.Dispose();
            _freeLater = null;
            if (now) FreeModelLocked();
            else _freeLater = new Timer(_ => { lock (Lock) { if (_users == 0) FreeModelLocked(); } }, null, Arctolite.Core.Speech.SpeechIdle.Current, Timeout.InfiniteTimeSpan); // 3.18: 3 min
        }
    }

    static int _warming;

    /// <summary>3.18: loads the English model in the background before you speak; let go after the idle time if unused.</summary>
    public static void Warm()
    {
        bool loaded;
        lock (Lock) loaded = _model != IntPtr.Zero;
        bool ready = SpeechAssets.VoskSupported && SpeechAssets.VoskRuntime.IsReady && SpeechAssets.VoskModel.IsReady;
        if (!Arctolite.Core.Speech.SpeechIdle.ShouldWarm(loaded, ready, Volatile.Read(ref _warming) != 0, Arctolite.Core.Settings.MicrophoneGate.Enabled)) return;
        if (Interlocked.Exchange(ref _warming, 1) != 0) return;
        _ = Task.Run(() =>
        {
            try { Acquire(); Release(); }
            catch (Exception ex) { Log.Info("Vosk warm: " + ex.Message); }
            finally { Volatile.Write(ref _warming, 0); }
        });
    }

    static readonly Dictionary<string, (IntPtr model, int users)> Others = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Another language's model (Arctolite Translate), loaded from its folder if needed. Pair every call with
    /// <see cref="ReleaseModel"/>; it's freed as soon as nobody uses it.
    /// </summary>
    public static IntPtr AcquireModel(string dir)
    {
        lock (Lock)
        {
            Load();
            if (Others.TryGetValue(dir, out var have)) { Others[dir] = (have.model, have.users + 1); return have.model; }
            var path = dir.Any(c => c > 127) ? ShortPath(dir) : dir;
            var m = _modelNew!(path);
            if (m == IntPtr.Zero) throw new InvalidOperationException("The speech model couldn't be loaded. Download it again.");
            Others[dir] = (m, 1);
            return m;
        }
    }

    public static void ReleaseModel(string dir)
    {
        lock (Lock)
        {
            if (!Others.TryGetValue(dir, out var have)) return;
            if (have.users > 1) { Others[dir] = (have.model, have.users - 1); return; }
            Others.Remove(dir);
            _modelFree?.Invoke(have.model);
        }
    }

    public static void FreeModelIfUnused()
    {
        lock (Lock) { if (_users == 0) FreeModelLocked(); }
    }

    static void FreeModelLocked()
    {
        _freeLater?.Dispose();
        _freeLater = null;
        if (_model != IntPtr.Zero && _modelFree is not null) { _modelFree(_model); _model = IntPtr.Zero; }
    }

    public static IntPtr RecognizerNew(IntPtr model, float rate) => _recNew!(model, rate);
    /// <summary>A recogniser that only knows these phrases (a JSON array; "[unk]" catches everything else). Cheap.</summary>
    public static IntPtr RecognizerNewGrammar(IntPtr model, float rate, string grammarJson) => _recNewGrm!(model, rate, grammarJson);
    public static void RecognizerFree(IntPtr r) => _recFree?.Invoke(r);
    public static void Reset(IntPtr r) => _reset?.Invoke(r);
    public static int AcceptWaveform(IntPtr r, byte[] d, int n) => _accept!(r, d, n);
    public static string Result(IntPtr r) => Marshal.PtrToStringUTF8(_result!(r)) ?? "";
    public static string PartialResult(IntPtr r) => Marshal.PtrToStringUTF8(_partial!(r)) ?? "";
    public static string FinalResult(IntPtr r) => Marshal.PtrToStringUTF8(_final!(r)) ?? "";

    public static string Field(string json, string name)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.TryGetProperty(name, out var v) ? (v.GetString() ?? "").Trim() : "";
        }
        catch { return ""; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetShortPathNameW(string longPath, StringBuilder shortPath, uint size);

    static string ShortPath(string p)
    {
        var sb = new StringBuilder(1024);
        return GetShortPathNameW(p, sb, (uint)sb.Capacity) > 0 ? sb.ToString() : p;
    }
}

/// <summary>The microphone through WinMM (waveIn) with an event callback and a ring of buffers.</summary>
internal sealed class WaveIn : IDisposable
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }

    [StructLayout(LayoutKind.Sequential)]
    struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }

    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, uint device, ref WAVEFORMATEX fmt, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInStop(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);
    [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();

    const uint WAVE_MAPPER = 0xFFFFFFFF, CALLBACK_EVENT = 0x00050000, WHDR_DONE = 1;
    static readonly uint HdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
    static readonly int FlagsAt = (int)Marshal.OffsetOf<WAVEHDR>(nameof(WAVEHDR.dwFlags));
    static readonly int RecordedAt = (int)Marshal.OffsetOf<WAVEHDR>(nameof(WAVEHDR.dwBytesRecorded));

    readonly AutoResetEvent _event = new(false);
    readonly IntPtr[] _hdrs = new IntPtr[6];
    readonly IntPtr[] _data = new IntPtr[6];
    readonly int _bytes;
    IntPtr _h;
    int _next;
    bool _started;

    public WaveIn(int rate, int bufferBytes)
    {
        _bytes = bufferBytes;
        Arctolite.Core.Settings.MicrophoneGate.ThrowIfOff(); // Settings › Privacy › Microphone (every Vosk path comes through here)
        if (waveInGetNumDevs() == 0) throw new InvalidOperationException("No microphone was found.");
        var fmt = new WAVEFORMATEX { wFormatTag = 1, nChannels = 1, nSamplesPerSec = (uint)rate, wBitsPerSample = 16, nBlockAlign = 2, nAvgBytesPerSec = (uint)rate * 2 };
        int r = waveInOpen(out _h, WAVE_MAPPER, ref fmt, _event.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT);
        if (r != 0) throw new InvalidOperationException(r == 4 ? "The microphone is in use by another app." : $"The microphone couldn't be opened (error {r}). Check Settings › Privacy & security › Microphone.");
        for (int i = 0; i < _hdrs.Length; i++)
        {
            _data[i] = Marshal.AllocHGlobal(_bytes);
            _hdrs[i] = Marshal.AllocHGlobal((int)HdrSize);
            Marshal.StructureToPtr(new WAVEHDR { lpData = _data[i], dwBufferLength = (uint)_bytes }, _hdrs[i], false);
            waveInPrepareHeader(_h, _hdrs[i], HdrSize);
            waveInAddBuffer(_h, _hdrs[i], HdrSize);
        }
    }

    IDisposable? _busy; // 3.19: the microphone is open (dictation, voice chat): no efficiency mode

    public void Start() { if (!_started) { _started = true; _busy ??= Arctolite.Core.Power.Busy.Enter("microphone"); waveInStart(_h); } }

    /// <summary>The next filled buffer, or null when none arrived within the timeout.</summary>
    public byte[]? Read(int timeoutMs)
    {
        var hdr = _hdrs[_next];
        if ((Marshal.ReadInt32(hdr, FlagsAt) & WHDR_DONE) == 0)
        {
            _event.WaitOne(timeoutMs);
            if ((Marshal.ReadInt32(hdr, FlagsAt) & WHDR_DONE) == 0) return null;
        }
        int n = Math.Clamp(Marshal.ReadInt32(hdr, RecordedAt), 0, _bytes);
        var buf = new byte[n];
        Marshal.Copy(_data[_next], buf, 0, n);
        Marshal.WriteInt32(hdr, FlagsAt, Marshal.ReadInt32(hdr, FlagsAt) & ~(int)WHDR_DONE);
        waveInAddBuffer(_h, hdr, HdrSize);
        _next = (_next + 1) % _hdrs.Length;
        return buf;
    }

    public void Stop() { if (_started) { _started = false; waveInStop(_h); } _busy?.Dispose(); _busy = null; }

    public void Dispose()
    {
        _busy?.Dispose();
        _busy = null;
        if (_h == IntPtr.Zero) return;
        waveInReset(_h);
        for (int i = 0; i < _hdrs.Length; i++)
        {
            if (_hdrs[i] == IntPtr.Zero) continue;
            waveInUnprepareHeader(_h, _hdrs[i], HdrSize);
        }
        waveInClose(_h);
        _h = IntPtr.Zero;
        for (int i = 0; i < _hdrs.Length; i++)
        {
            if (_hdrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(_hdrs[i]);
            if (_data[i] != IntPtr.Zero) Marshal.FreeHGlobal(_data[i]);
            _hdrs[i] = _data[i] = IntPtr.Zero;
        }
        _event.Dispose();
    }
}

/// <summary>
/// Windows' own dictation (used on ARM64, where there's no Vosk build). Windows' dictation grammar needs "Online
/// speech recognition" on in Windows Settings, so this is the one speech path that isn't fully on this PC.
/// </summary>
internal sealed class WindowsDictation : IDictation
{
    public event Action<string>? Partial;
#pragma warning disable CS0067 // no level meter from Windows' recognizer
    public event Action<double>? Level;
#pragma warning restore CS0067
    public bool Hold { get; set; }
    Windows.Foundation.IAsyncOperation<Windows.Media.SpeechRecognition.SpeechRecognitionResult>? _op;
    Windows.Media.SpeechRecognition.SpeechRecognizer? _rec;
    readonly string? _language;

    /// <param name="language">A speech language tag ("de-DE", Arctolite Translate); null for Windows' speech language.</param>
    public WindowsDictation(string? language = null) => _language = language;

    public void Stop()
    {
        try { _ = _rec?.StopRecognitionAsync(); } catch { }
    }

    public async Task<string> ListenAsync(CancellationToken ct)
    {
        Arctolite.Core.Settings.MicrophoneGate.ThrowIfOff();
        using var rec = _language is null ? new Windows.Media.SpeechRecognition.SpeechRecognizer() : new Windows.Media.SpeechRecognition.SpeechRecognizer(new Windows.Globalization.Language(_language));
        _rec = rec;
        try
        {
            rec.Constraints.Add(new Windows.Media.SpeechRecognition.SpeechRecognitionTopicConstraint(Windows.Media.SpeechRecognition.SpeechRecognitionScenario.Dictation, "dictation"));
            var compiled = await rec.CompileConstraintsAsync();
            if (compiled.Status != Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.Success)
                throw new InvalidOperationException("Windows speech recognition isn't available: " + compiled.Status);
            // Push to talk keeps going through pauses until the button is let go (Stop).
            rec.Timeouts.EndSilenceTimeout = Hold ? TimeSpan.FromSeconds(8) : TimeSpan.FromSeconds(1.2);
            rec.Timeouts.InitialSilenceTimeout = Hold ? TimeSpan.FromSeconds(30) : TimeSpan.FromSeconds(8);
            rec.HypothesisGenerated += (_, e) => Partial?.Invoke(e.Hypothesis.Text);
            _op = rec.RecognizeAsync();
            using var reg = ct.Register(() => { try { _op?.Cancel(); } catch { } });
            var result = await _op;
            return result.Status == Windows.Media.SpeechRecognition.SpeechRecognitionResultStatus.Success ? result.Text : "";
        }
        catch (Exception ex) when ((uint)ex.HResult == 0x80045509)
        {
            throw new InvalidOperationException(WindowsSpeech.PrivacyMessage);
        }
        finally { _rec = null; _op = null; }
    }
}

internal static class WindowsSpeech
{
    public const string PrivacyMessage = "Turn on Online speech recognition in Windows Settings › Privacy & security › Speech to use dictation on this PC.";
}
