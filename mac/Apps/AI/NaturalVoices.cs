using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Speech;
using Arctolite.Services;
using SherpaOnnx;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// The voices Arctolite offers on Windows, on the Mac: Kokoro's HD voices (one download for all 28) and Piper's natural
/// voices (one each, in many languages). Both are spoken by sherpa-onnx, on this Mac only. Nothing of it comes with the app:
/// its engine and eSpeak's pronunciation data are fetched with the first voice, into Arctolite AI's own folder.
/// Everything is pinned by size and SHA-256 and comes from addresses whose content can't change (Hugging Face at a fixed
/// revision, NuGet), except eSpeak's data, which has only ever been published as a release file.
/// </summary>
internal static class NaturalVoices
{
    // ───────── what there is to download ─────────

    const string EngineVersion = "1.13.8", KokoroRevision = "8da34122463e59320677a45b8b86ff182ba07c82", KokoroBase = "https://huggingface.co/csukuangfj/kokoro-multi-lang-v1_0/resolve/" + KokoroRevision + "/";
    static readonly AIAsset EngineFile = new("speech-engine.zip", $"https://api.nuget.org/v3-flatcontainer/org.k2fsa.sherpa.onnx.runtime.osx-arm64/{EngineVersion}/org.k2fsa.sherpa.onnx.runtime.osx-arm64.{EngineVersion}.nupkg", 9_824_946, "ce4c79d88f1a0aa0fe877f6acbfa4204842eeefc79750707b2fdd8b1e6a90bf8", "speech");
    static readonly AIAsset SoundsFile = new("espeak-ng-data.tar.bz2", "https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/espeak-ng-data.tar.bz2", 7_252_012, "4135ccf82e1f40613491c0874d4945ae9e9c7840933d8e25a6f9e003d9ebf533", "speech");
    static AIAsset K(string name, long size, string sha) => new(name, KokoroBase + name, size, sha, "speech");
    /// <summary>The model last: with it there, all of them are.</summary>
    static readonly AIAsset[] KokoroFiles =
    [
        K("LICENSE", 11_358, "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30"), K("tokens.txt", 687, "6ebb6bb288f20f3ae8d004d3c2ca27697da27c037d75e81a60e2a6a663f95425"),
        K("lexicon-us-en.txt", 5_956_885, "7daaab53a181be9885b853a8582bf1838186317e5dadacbcef9c426d6fa0da14"), K("lexicon-gb-en.txt", 6_366_635, "c4cbb37316f62210dff52718a7afcaae24f50c032cc75ab47ae67b831d1049e7"),
        K("voices.bin", 28_200_960, "1c5a5b983d3d50d8586d437a51f3faa2da7919ce76a013c081e65671a3447c29"), K("model.onnx", 325_560_556, "b40f62b166ac8164b0627ef48a0b358eda0985e272fb03ef5252e7206305da11"),
    ];

    public static string Dir => Path.Combine(AppHost.DataDir(AIApp.Info), "speech");
    static string EngineDir => Path.Combine(Dir, "engine-" + EngineVersion);
    static string SoundsDir => Path.Combine(Dir, "espeak-ng-data");
    static string KokoroDir => Path.Combine(Dir, "kokoro-" + KokoroRevision[..8]);
    static string PiperFile(NaturalVoice v) => Path.Combine(Dir, VoiceCatalog.FileSafe(v.Key) + "." + VoiceCatalog.Revision[..8] + ".onnx");
    static string TokensOf(string onnx) => onnx + ".tokens.txt";

    static bool EngineHere => File.Exists(Path.Combine(EngineDir, "libsherpa-onnx-c-api.dylib")) && Directory.Exists(SoundsDir);
    /// <summary>One download has every HD voice in it.</summary>
    public const string HdKey = "kokoro";
    public static bool HdHere => EngineHere && File.Exists(Path.Combine(KokoroDir, "model.onnx"));
    public static bool Has(NaturalVoice v) => EngineHere && File.Exists(PiperFile(v));
    static long EngineSize => (File.Exists(Path.Combine(EngineDir, "libsherpa-onnx-c-api.dylib")) ? 0 : EngineFile.Size) + (Directory.Exists(SoundsDir) ? 0 : SoundsFile.Size);
    public static long HdSize => EngineSize + KokoroFiles.Sum(f => f.Size);
    public static long SizeOf(NaturalVoice v) => EngineSize + v.Size;

    /// <summary>The downloaded voices, as the Mac's others are listed.</summary>
    public static IEnumerable<MacVoice> Here()
    {
        if (!EngineHere) yield break; int n = 1;
        if (HdHere) foreach (var k in KokoroCatalog.All) yield return new MacVoice(k.Id, k.Name, k.Tag, 4, n++);
        foreach (var v in VoiceCatalog.All) if (Has(v)) yield return new MacVoice(VoiceOption.PiperId(v.Key), v.Name, v.Tag, 3, VoiceCatalog.IsRecommended(v) ? 1 : v.High ? 2 : 3);
    }

    // ───────── downloading ─────────

    public sealed class Download { public double Part; internal readonly CancellationTokenSource Stop = new(); }
    static readonly Dictionary<string, Download> Running = []; static readonly SemaphoreSlim One = new(1, 1);
    public static Download? Loading(string key) => Running.GetValueOrDefault(key);
    public static void Cancel(string key) => Loading(key)?.Stop.Cancel();
    /// <summary>A download began, moved on or ended, or a voice was deleted (UI thread).</summary>
    public static event Action? Changed;

    static HttpClient? _http;
    /// <summary>(The checks put their own in here.)</summary>
    internal static HttpClient Http { get => _http ??= new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15), PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20) }) { Timeout = Timeout.InfiniteTimeSpan }; set => _http = value; }

    public static Task<bool> GetHd() => Get(HdKey, async (fetch, stop) =>
    {
        var to = KokoroDir; Directory.CreateDirectory(to); foreach (var f in KokoroFiles) { var at = Path.Combine(to, f.Name); if (!File.Exists(at) || new FileInfo(at).Length != f.Size) await fetch(f, at); }
    }, HdSize);

    public static Task<bool> Get(NaturalVoice v) => Get(v.Key, async (fetch, stop) =>
    {
        var to = PiperFile(v); var facts = to + ".json"; var raw = to + ".raw";
        await fetch(new AIAsset(v.Key + ".json", VoiceCatalog.JsonUrl(v), v.JsonSize, v.JsonSha, "speech"), facts); await fetch(new AIAsset(v.Key, VoiceCatalog.OnnxUrl(v), v.OnnxSize, v.OnnxSha, "speech"), raw);
        await Task.Run(() => Fit(raw, facts, to), stop);
    }, SizeOf(v));

    /// <summary>True when it's all there, false when cancelled; throws when it fails. What arrived is kept, so the next try goes on from there.</summary>
    static async Task<bool> Get(string key, Func<Func<AIAsset, string, Task>, CancellationToken, Task> rest, long total)
    {
        if (Running.ContainsKey(key)) return false; var d = Running[key] = new Download(); Changed?.Invoke(); long done = 0; var stop = d.Stop.Token;
        async Task Fetch(AIAsset f, string to)
        {
            long before = done; await AIDownloads.DownloadAsync(Http, f, to, new Progress<DownloadProgress>(p => { var now = Math.Clamp((before + p.Done) / (double)Math.Max(1, total), 0, 1); if (now - d.Part < 0.004) return; d.Part = now; Changed?.Invoke(); }), f.Name, stop); done += f.Size;
        }
        try
        {
            await One.WaitAsync(stop);
            try
            {
                Directory.CreateDirectory(Dir);
                if (!File.Exists(Path.Combine(EngineDir, "libsherpa-onnx-c-api.dylib"))) { var zip = Path.Combine(Dir, EngineFile.Name); await Fetch(EngineFile, zip); await Task.Run(() => UnpackEngine(zip), stop); }
                if (!Directory.Exists(SoundsDir)) { var tar = Path.Combine(Dir, SoundsFile.Name); await Fetch(SoundsFile, tar); await Task.Run(() => UnpackSounds(tar), stop); }
                await rest(Fetch, stop); return true;
            }
            finally { One.Release(); }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return false; }
        finally { Running.Remove(key); Changed?.Invoke(); }
    }

    static void UnpackEngine(string zip)
    {
        var tmp = EngineDir + ".new"; if (Directory.Exists(tmp)) Directory.Delete(tmp, true); Directory.CreateDirectory(tmp);
        using (var z = ZipFile.OpenRead(zip)) foreach (var name in new[] { "libonnxruntime.dylib", "libsherpa-onnx-c-api.dylib" }) (z.GetEntry("runtimes/osx-arm64/native/" + name) ?? throw new InvalidDataException("The speech engine's package is incomplete.")).ExtractToFile(Path.Combine(tmp, name));
        if (Directory.Exists(EngineDir)) Directory.Delete(EngineDir, true); Directory.Move(tmp, EngineDir); File.Delete(zip);
    }
    static void UnpackSounds(string archive)
    {
        var tmp = Path.Combine(Dir, "espeak.new"); if (Directory.Exists(tmp)) Directory.Delete(tmp, true); Directory.CreateDirectory(tmp);
        using (var p = Process.Start(new ProcessStartInfo("/usr/bin/tar", ["-xjf", archive, "-C", tmp, "espeak-ng-data"]) { UseShellExecute = false, RedirectStandardError = true })!) { var said = p.StandardError.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) throw new InvalidDataException("The pronunciation files couldn't be unpacked: " + said.Trim()); }
        Directory.Move(Path.Combine(tmp, "espeak-ng-data"), SoundsDir); Directory.Delete(tmp, true); File.Delete(archive);
    }

    /// <summary>
    /// Piper's voice file made ready for sherpa-onnx: it reads a few facts from inside the model (in Piper they're in the
    /// .json beside it), and the list of sounds from a text file. In this format further entries may simply follow at the end.
    /// </summary>
    internal static void Fit(string raw, string facts, string to)
    {
        using (var j = JsonDocument.Parse(File.ReadAllBytes(facts)))
        {
            var r = j.RootElement; File.WriteAllLines(TokensOf(to), r.GetProperty("phoneme_id_map").EnumerateObject().Select(p => p.Name + " " + p.Value[0].GetInt32()));
            using var f = new FileStream(raw, FileMode.Append);
            void Put(string key, string value) { byte[] m = [.. Text(1, key), .. Text(2, value)]; f.Write([14 << 3 | 2, (byte)m.Length, .. m]); }
            static byte[] Text(int field, string s) { var b = Encoding.UTF8.GetBytes(s); return [(byte)(field << 3 | 2), (byte)b.Length, .. b]; }
            Put("model_type", "vits"); Put("comment", "piper"); Put("language", "-"); Put("voice", r.GetProperty("espeak").GetProperty("voice").GetString()!); Put("has_espeak", "1");
            Put("n_speakers", r.GetProperty("num_speakers").GetInt32().ToString()); Put("sample_rate", r.GetProperty("audio").GetProperty("sample_rate").GetInt32().ToString());
        }
        File.Move(raw, to, true); File.Delete(facts);
    }

    public static async Task DeleteHd() { await LetGo(); await Task.Run(() => { if (Directory.Exists(KokoroDir)) Directory.Delete(KokoroDir, true); }); Changed?.Invoke(); }
    public static async Task Delete(NaturalVoice v) { await LetGo(); await Task.Run(() => { var f = PiperFile(v); File.Delete(f); File.Delete(TokensOf(f)); }); Changed?.Invoke(); }

    // ───────── speaking ─────────

    static readonly SemaphoreSlim Gate = new(1, 1); static OfflineTts? _voice; static string _loaded = ""; static Timer? _idle; static bool _linked, _closing;

    /// <summary>A sentence as a WAV. <paramref name="stop"/>: nobody wants it any more (null then). The model stays in memory for three minutes after the last one.</summary>
    public static Task<byte[]?> Speak(string id, string text, double speed, Func<bool> stop) => Task.Run(async () =>
    {
        await Gate.WaitAsync();
        try
        {
            _idle?.Dispose(); _idle = null; if (stop() || _closing) return null; int speaker = 0; float pace = (float)Math.Clamp(speed, 0.5, 2);
            if (KokoroCatalog.FromId(id) is { } k) { if (!HdHere) throw new FileNotFoundException("The HD voices aren't downloaded."); foreach (var f in KokoroFiles) Whole(Path.Combine(KokoroDir, f.Name), f.Size, f.Size); Load(HdKey + (k.British ? " gb" : " us"), c => Hd(c, k.British)); speaker = k.Sid; text = KokoroText.Prepare(text); }
            else if (VoiceCatalog.Find(id[VoiceOption.PiperPrefix.Length..]) is { } v) { if (!Has(v)) throw new FileNotFoundException(v.Name + " isn't downloaded."); Whole(PiperFile(v), v.OnnxSize + 1, v.OnnxSize + 1000); Load(id, c => Piper(c, v)); }
            else throw new ArgumentException("Unknown voice " + id);
            if (!text.Any(char.IsLetterOrDigit)) return Wav([], _voice!.SampleRate); // a line of signs: nothing to say
            var a = _voice!.Generate(text, pace, speaker); try { return stop() ? null : Wav(a.Samples, a.SampleRate); } finally { a.Dispose(); }
        }
        finally { _idle = new Timer(_ => _ = LetGo(), null, SpeechIdle.ModelIdle, Timeout.InfiniteTimeSpan); Gate.Release(); }
    });

    /// <summary>The engine ends the whole program over a model that's cut short, so that's looked at before.</summary>
    static void Whole(string file, long least, long most) { var l = new FileInfo(file); if (!l.Exists || l.Length < least || l.Length > most) throw new InvalidDataException("This voice's files are damaged. Delete it and download it again."); }

    // (The library's settings are values: each step hands them on.)
    static void Load(string what, Func<OfflineTtsConfig, OfflineTtsConfig> set)
    {
        if (_voice is not null && _loaded == what) return; _voice?.Dispose(); _voice = null; Link();
        var c = new OfflineTtsConfig(); c.Model.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4); c.Model.Provider = "cpu"; c.MaxNumSentences = 1; c = set(c);
        var t = new OfflineTts(c); if (Made(t).Handle == 0) { GC.SuppressFinalize(t); throw new InvalidDataException("This voice's files are damaged. Delete it and download it again."); } _voice = t; _loaded = what;
    }
    /// <summary>Empty when the engine couldn't open the voice: asking it anything would then end the program.</summary>
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "_handle")] static extern ref HandleRef Made(OfflineTts t);
    static OfflineTtsConfig Hd(OfflineTtsConfig c, bool british) { c.Model.Kokoro.Model = Path.Combine(KokoroDir, "model.onnx"); c.Model.Kokoro.Voices = Path.Combine(KokoroDir, "voices.bin"); c.Model.Kokoro.Tokens = Path.Combine(KokoroDir, "tokens.txt"); c.Model.Kokoro.Lexicon = Path.Combine(KokoroDir, british ? "lexicon-gb-en.txt" : "lexicon-us-en.txt"); c.Model.Kokoro.DataDir = SoundsDir; return c; }
    static OfflineTtsConfig Piper(OfflineTtsConfig c, NaturalVoice v) { var f = PiperFile(v); c.Model.Vits.Model = f; c.Model.Vits.Tokens = TokensOf(f); c.Model.Vits.DataDir = SoundsDir; return c; }

    static void Link()
    {
        if (_linked) return; var dir = EngineDir; NativeLibrary.Load(Path.Combine(dir, "libonnxruntime.dylib")); var own = NativeLibrary.Load(Path.Combine(dir, "libsherpa-onnx-c-api.dylib"));
        NativeLibrary.SetDllImportResolver(typeof(OfflineTts).Assembly, (name, _, _) => name.Contains("sherpa-onnx", StringComparison.Ordinal) ? own : 0); _linked = true;
    }

    static async Task LetGo() { await Gate.WaitAsync(); try { _idle?.Dispose(); _idle = null; _voice?.Dispose(); _voice = null; _loaded = ""; } finally { Gate.Release(); } }
    /// <summary>In memory now (for the checks).</summary>
    internal static bool InMemory => _voice is not null;
    /// <summary>The program ends: a sentence being made is waited for, so the engine isn't pulled away under it.</summary>
    public static void Close() { _closing = true; if (Gate.Wait(3000)) { _idle?.Dispose(); _voice?.Dispose(); _voice = null; } }

    internal static byte[] Wav(float[] samples, int rate)
    {
        var m = new MemoryStream(44 + samples.Length * 2); var w = new BinaryWriter(m); w.Write("RIFF"u8); w.Write(36 + samples.Length * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(samples.Length * 2); foreach (var s in samples) w.Write((short)Math.Clamp(s * 32767f, -32768f, 32767f)); w.Flush(); return m.ToArray();
    }

    /// <summary>A short recording of a voice that isn't here yet.</summary>
    public static async Task<byte[]> Sample(string url) { using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20)); var b = await Http.GetByteArrayAsync(url, stop.Token); return b; }
}
