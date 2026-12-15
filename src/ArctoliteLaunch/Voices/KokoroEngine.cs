using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Speech;
using Arctolite.Services;
using Arctolite.UI.Apps.AI;
using SherpaOnnx;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Arctolite.UI.Voices;

/// <summary>
/// Kokoro's "Natural HD" voices, in this process through sherpa-onnx (one engine shared by every app). The native DLLs
/// are the ones downloaded into the speech folder (<see cref="SpeechAssets.SherpaRuntime"/>): onnxruntime.dll is loaded
/// first by its full path (so Windows' own onnxruntime.dll in System32 is never picked up), then sherpa-onnx-c-api.dll,
/// and the managed wrapper's imports are pointed at it. The model (about 330 MB in memory) is loaded on first use and let
/// go after two idle minutes. Synthesis is serialised and always off the UI thread.
/// </summary>
internal static class KokoroEngine
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    static OfflineTts? _tts;
    static bool _british;
    static HashSet<string>? _words;
    static bool _britishWords;
    static Timer? _idle;

    /// <summary>The engine's DLLs are loaded in this process (they can't be deleted until it ends).</summary>
    public static bool LibraryLoaded => SherpaNative.Loaded;

    static void LoadLibraries() => SherpaNative.Load();

    static string NativePath(string path) => SherpaNative.NativePath(path);

    static OfflineTts Engine(bool british)
    {
        if (_tts is not null && _british == british) return _tts;
        _tts?.Dispose();
        _tts = null;
        LoadLibraries();
        var dir = SpeechAssets.KokoroDir;
        var c = new OfflineTtsConfig();
        c.Model.Kokoro.Model = NativePath(Path.Combine(dir, "model.onnx"));
        c.Model.Kokoro.Voices = NativePath(Path.Combine(dir, "voices.bin"));
        c.Model.Kokoro.Tokens = NativePath(Path.Combine(dir, "tokens.txt"));
        c.Model.Kokoro.Lexicon = NativePath(Path.Combine(dir, british ? "lexicon-gb-en.txt" : "lexicon-us-en.txt"));
        c.Model.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        c.Model.Provider = "cpu";
        c.MaxNumSentences = 1;
        var tts = new OfflineTts(c);
        if (tts.SampleRate <= 0) { tts.Dispose(); throw new InvalidOperationException("The HD voices couldn't load (the files may be damaged: delete and download them again)."); }
        _tts = tts;
        _british = british;
        return tts;
    }

    /// <summary>Whether a lower-case word is in the voice's lexicon (read once; the first part of each line).</summary>
    static Func<string, bool> Known(bool british)
    {
        if (_words is null || _britishWords != british)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var line in File.ReadLines(Path.Combine(SpeechAssets.KokoroDir, british ? "lexicon-gb-en.txt" : "lexicon-us-en.txt")))
            {
                int sp = line.IndexOf(' ');
                if (sp > 0) set.Add(line[..sp]);
            }
            _words = set;
            _britishWords = british;
        }
        var words = _words;
        return w => words.Contains(w);
    }

    /// <summary>One sentence as a 16-bit WAV (call off the UI thread).</summary>
    public static async Task<byte[]> SynthesizeAsync(KokoroVoice voice, string text, double speed, CancellationToken ct)
    {
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _idle?.Dispose();
            _idle = null;
            ct.ThrowIfCancellationRequested();
            var tts = Engine(voice.British);
            var prepared = KokoroText.Prepare(text, Known(voice.British));
            if (string.IsNullOrWhiteSpace(prepared)) prepared = ".";
            var audio = tts.Generate(prepared, (float)Math.Clamp(speed, 0.5, 2.0), voice.Sid);
            try { return Wav(audio.Samples, audio.SampleRate); }
            finally { audio.Dispose(); }
        }
        finally
        {
            _idle = new Timer(_ => _ = ReleaseIfIdleAsync(), null, SpeechIdle.Current, Timeout.InfiniteTimeSpan); // 3.18: 3 idle minutes
            Gate.Release();
        }
    }

    /// <summary>Readers speaking now (a long sentence can play past the idle time): the model is never let go under them.</summary>
    static int _speaking;
    public static void SpeakingChanged(bool on) { if (on) Interlocked.Increment(ref _speaking); else if (Interlocked.Decrement(ref _speaking) < 0) Interlocked.Exchange(ref _speaking, 0); }

    static async Task ReleaseIfIdleAsync()
    {
        if (Volatile.Read(ref _speaking) > 0)
        {
            await Gate.WaitAsync().ConfigureAwait(false);
            try { _idle?.Dispose(); _idle = new Timer(_ => _ = ReleaseIfIdleAsync(), null, SpeechIdle.Current, Timeout.InfiniteTimeSpan); }
            finally { Gate.Release(); }
            return;
        }
        await ReleaseAsync().ConfigureAwait(false);
    }

    /// <summary>Lets go of the model (memory) when nothing is reading.</summary>
    public static async Task ReleaseAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try { _tts?.Dispose(); _tts = null; _words = null; }
        catch (Exception ex) { Log.Warn("Kokoro release: " + ex.Message); }
        finally { Gate.Release(); }
    }

    static byte[] Wav(float[] samples, int rate)
    {
        using var ms = new MemoryStream(44 + samples.Length * 2);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + samples.Length * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(samples.Length * 2);
        foreach (var s in samples) w.Write((short)Math.Clamp(s * 32767f, -32768f, 32767f));
        w.Flush();
        return ms.ToArray();
    }
}

/// <summary>Reads with a Kokoro voice (one sentence synthesised ahead while the last plays).</summary>
internal sealed class KokoroSpeaker : QueuedSpeaker
{
    KokoroVoice _voice = KokoroCatalog.All[0];
    double _speed = 1;
    bool _counted;

    public KokoroSpeaker()
    {
        // 3.18: the shared model is never let go while this reader speaks.
        SpeakingChanged += on => { if (on == _counted) return; _counted = on; KokoroEngine.SpeakingChanged(on); };
    }

    public override void Dispose()
    {
        if (_counted) { _counted = false; KokoroEngine.SpeakingChanged(false); }
        base.Dispose();
    }

    public void Configure(string key, double speed)
    {
        _voice = KokoroCatalog.Find(key) ?? KokoroCatalog.All[0];
        _speed = speed;
    }

    protected override async Task<Prepared> PrepareAsync(SpokenSentence sentence, CancellationToken ct)
    {
        if (!SpeechAssets.KokoroReady) throw new InvalidOperationException("The HD voices aren't downloaded.");
        var voice = _voice;
        var wav = await Task.Run(() => KokoroEngine.SynthesizeAsync(voice, sentence.Text, _speed, ct), ct);
        var stream = new MemoryStream(wav).AsRandomAccessStream();
        var source = MediaSource.CreateFromStream(stream, "audio/wav");
        return new Prepared { Sentence = sentence, Item = new MediaPlaybackItem(source), Cleanup = () => { source.Dispose(); stream.Dispose(); } };
    }
}
