using System.Runtime.InteropServices;
using System.Text;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Speech;
using Arctolite.Services;
using SherpaOnnx;

namespace Arctolite.UI.Apps.AI;

/// <summary>
/// sherpa-onnx's native DLLs, downloaded into the speech folder (<see cref="SpeechAssets.SherpaRuntime"/>) and shared by
/// the Kokoro HD voices and Accurate speech recognition: onnxruntime.dll is loaded first by its full path (so Windows'
/// own onnxruntime.dll in System32 is never picked up), then sherpa-onnx-c-api.dll, and the managed wrapper's imports
/// are pointed at it (a resolver can only be set once per assembly, so only here).
/// </summary>
internal static class SherpaNative
{
    static readonly object Lock = new();
    static IntPtr _api;

    /// <summary>The DLLs are loaded in this process (they can't be deleted until it ends).</summary>
    public static bool Loaded => _api != IntPtr.Zero;

    public static void Load()
    {
        lock (Lock)
        {
            if (_api != IntPtr.Zero) return;
            var dir = SpeechAssets.SherpaDir;
            NativeLibrary.Load(Path.Combine(dir, "onnxruntime.dll"));
            var api = NativeLibrary.Load(Path.Combine(dir, "sherpa-onnx-c-api.dll"));
            NativeLibrary.SetDllImportResolver(typeof(OfflineTts).Assembly,
                (name, _, _) => name.Contains("sherpa-onnx-c-api", StringComparison.OrdinalIgnoreCase) ? _api : IntPtr.Zero);
            _api = api;
        }
    }

    /// <summary>
    /// sherpa-onnx takes paths as ANSI strings: a folder with characters outside the code page (a user name like "Zoë")
    /// is passed as its short 8.3 name instead.
    /// </summary>
    public static string NativePath(string path)
    {
        if (path.All(c => c < 128)) return path;
        var sb = new StringBuilder(1024);
        uint n = GetShortPathName(path, sb, (uint)sb.Capacity);
        return n > 0 && n < sb.Capacity ? sb.ToString() : path;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetShortPathNameW")]
    static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint size);
}

/// <summary>What a model heard in a stretch of audio: the text, and its tokens with their start times (seconds).</summary>
internal sealed record AsrResult(string Text, string[] Tokens, float[] Times);

/// <summary>
/// The Accurate speech recognition models, loaded on first use and shared by everything that listens (pair
/// <see cref="Acquire"/> with <see cref="AsrHandle.Dispose"/>); a model nobody uses is let go after a minute. Decoding
/// one model is serialised. Call off the UI thread (loading takes 0.5–2 s).
/// </summary>
internal static class SherpaAsr
{
    sealed class Loaded { public required OfflineRecognizer Rec; public int Users; public Timer? Idle; public readonly object Gate = new(); }

    static readonly object Lock = new();
    static readonly Dictionary<string, Loaded> Models = new();

    public static AsrHandle Acquire(AsrModel m)
    {
        if (!SpeechAssets.AccurateReady(m)) throw new InvalidOperationException("Speech recognition isn't downloaded yet.");
        lock (Lock)
        {
            if (!Models.TryGetValue(m.Key, out var l))
            {
                SherpaNative.Load();
                l = new Loaded { Rec = Create(m) };
                Models[m.Key] = l;
            }
            l.Idle?.Dispose();
            l.Idle = null;
            l.Users++;
            return new AsrHandle(m, l.Rec, l.Gate, () => Release(m.Key));
        }
    }

    static void Release(string key)
    {
        lock (Lock)
        {
            if (!Models.TryGetValue(key, out var l)) return;
            if (--l.Users > 0) return;
            l.Idle?.Dispose();
            l.Idle = new Timer(_ =>
            {
                lock (Lock)
                {
                    if (l.Users > 0 || !Models.TryGetValue(key, out var now) || now != l) return;
                    Models.Remove(key);
                    l.Idle?.Dispose();
                    lock (l.Gate) { try { l.Rec.Dispose(); } catch (Exception ex) { Log.Warn("Speech model release: " + ex.Message); } }
                }
            }, null, Arctolite.Core.Speech.SpeechIdle.Current, Timeout.InfiniteTimeSpan); // 3.18: 3 idle minutes (was 1)
        }
    }

    static int _warming;

    /// <summary>
    /// 3.18: loads <paramref name="m"/> in the background (the island opened, the pointer is on a mic button) so the
    /// first words aren't lost to the 0.5–2 s load. Unused, it's let go after the idle time like any other release.
    /// </summary>
    public static void Warm(AsrModel m)
    {
        bool loaded;
        lock (Lock) loaded = Models.ContainsKey(m.Key);
        if (!Arctolite.Core.Speech.SpeechIdle.ShouldWarm(loaded, SpeechAssets.AccurateReady(m), Volatile.Read(ref _warming) != 0, Arctolite.Core.Settings.MicrophoneGate.Enabled)) return;
        if (Interlocked.Exchange(ref _warming, 1) != 0) return;
        _ = Task.Run(() =>
        {
            try { using var h = Acquire(m); }
            catch (Exception ex) { Log.Info("Speech warm: " + ex.Message); }
            finally { Volatile.Write(ref _warming, 0); }
        });
    }

    /// <summary>Lets go of every model nobody is using now (before deleting the files).</summary>
    public static void UnloadUnused()
    {
        lock (Lock)
        {
            foreach (var (key, l) in Models.ToList())
            {
                if (l.Users > 0) continue;
                l.Idle?.Dispose();
                Models.Remove(key);
                lock (l.Gate) { try { l.Rec.Dispose(); } catch { } }
            }
        }
    }

    public static bool InUse { get { lock (Lock) return Models.Values.Any(l => l.Users > 0); } }

    static OfflineRecognizer Create(AsrModel m)
    {
        var dir = SpeechAssets.AsrDir(m);
        string P(string name) => SherpaNative.NativePath(Path.Combine(dir, name));
        var c = new OfflineRecognizerConfig();
        c.FeatConfig.SampleRate = 16000;
        c.FeatConfig.FeatureDim = 80;
        c.DecodingMethod = "greedy_search";
        // The configs are structs: change a copy and put it back.
        var mc = c.ModelConfig;
        mc.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        mc.Provider = "cpu";
        mc.Debug = 0;
        switch (m.Kind)
        {
            case AsrKind.NemoTransducer:
                var t = mc.Transducer;
                t.Encoder = P(m.Files[0]);
                t.Decoder = P(m.Files[1]);
                t.Joiner = P(m.Files[2]);
                mc.Transducer = t;
                mc.Tokens = P(m.Files[3]);
                mc.ModelType = "nemo_transducer";
                break;
            case AsrKind.Whisper:
                var w = mc.Whisper;
                w.Encoder = P(m.Files[0]);
                w.Decoder = P(m.Files[1]);
                w.Language = "en";
                w.Task = "transcribe";
                w.TailPaddings = -1;
                mc.Whisper = w;
                mc.Tokens = P(m.Files[2]);
                break;
        }
        c.ModelConfig = mc;
        return new OfflineRecognizer(c);
    }

    /// <summary>Silero VAD for one listening session (small: a fresh one each time).</summary>
    public static SherpaOnnx.VoiceActivityDetector NewVad()
    {
        SherpaNative.Load();
        var vc = new VadModelConfig();
        var sv = vc.SileroVad;
        sv.Model = SherpaNative.NativePath(SpeechAssets.VadPath);
        sv.Threshold = 0.5f;
        // Quick to say yes and no: UtteranceSegmenter does the pauses and the end of speech.
        sv.MinSilenceDuration = 0.1f;
        sv.MinSpeechDuration = 0.1f;
        sv.WindowSize = 512;
        sv.MaxSpeechDuration = 30;
        vc.SileroVad = sv;
        vc.SampleRate = 16000;
        vc.NumThreads = 1;
        vc.Provider = "cpu";
        return new SherpaOnnx.VoiceActivityDetector(vc, 30);
    }
}

/// <summary>One user's hold on a loaded model.</summary>
internal sealed class AsrHandle : IDisposable
{
    readonly OfflineRecognizer _rec;
    readonly object _gate;
    Action? _release;
    public AsrModel Model { get; }

    public AsrHandle(AsrModel model, OfflineRecognizer rec, object gate, Action release)
    {
        Model = model;
        _rec = rec;
        _gate = gate;
        _release = release;
    }

    /// <summary>Recognises 16 kHz mono audio (−1..1).</summary>
    public AsrResult Decode(float[] samples)
    {
        if (samples.Length < 1600) return new AsrResult("", Array.Empty<string>(), Array.Empty<float>()); // under 0.1 s
        lock (_gate)
        {
            if (_release is null) throw new ObjectDisposedException(nameof(AsrHandle));
            using var s = _rec.CreateStream();
            s.AcceptWaveform(16000, samples);
            _rec.Decode(s);
            var r = s.Result;
            return new AsrResult((r.Text ?? "").Trim(), r.Tokens ?? Array.Empty<string>(), r.Timestamps ?? Array.Empty<float>());
        }
    }

    public void Dispose()
    {
        var r = Interlocked.Exchange(ref _release, null);
        r?.Invoke();
    }
}

/// <summary>16 kHz mono audio kept from a point on (older audio is dropped as it's no longer needed).</summary>
internal sealed class PcmBuffer
{
    float[] _data = new float[16000 * 10];
    int _count;
    long _startSample;

    public long EndMs => (_startSample + _count) / 16;

    public void Append(ReadOnlySpan<float> s)
    {
        if (_count + s.Length > _data.Length) Array.Resize(ref _data, Math.Max(_data.Length * 2, _count + s.Length));
        s.CopyTo(_data.AsSpan(_count));
        _count += s.Length;
    }

    /// <summary>A copy of [from, to) in milliseconds (clipped to what's kept).</summary>
    public float[] Slice(long fromMs, long toMs)
    {
        long a = Math.Clamp(fromMs * 16 - _startSample, 0, _count), b = Math.Clamp(toMs * 16 - _startSample, 0, _count);
        return b > a ? _data.AsSpan((int)a, (int)(b - a)).ToArray() : Array.Empty<float>();
    }

    /// <summary>Drops audio before <paramref name="ms"/> (cheap: only moves once a few seconds can go).</summary>
    public void DropBefore(long ms)
    {
        long drop = ms * 16 - _startSample;
        if (drop < 16000 * 4) return;
        drop = Math.Min(drop, _count);
        Array.Copy(_data, drop, _data, 0, _count - drop);
        _count -= (int)drop;
        _startSample += drop;
    }

    public static float[] FromPcm16(ReadOnlySpan<byte> pcm)
    {
        var f = new float[pcm.Length / 2];
        for (int i = 0; i < f.Length; i++) f[i] = (short)(pcm[2 * i] | pcm[2 * i + 1] << 8) / 32768f;
        return f;
    }
}

/// <summary>
/// One listening session with an Accurate model: audio in (from any thread, in order), Silero VAD says where speech is,
/// <see cref="UtteranceSegmenter"/> cuts it into pieces at pauses, and each piece is recognised once on a worker (never
/// on the audio thread) while live text re-reads only the piece being spoken. The model may still be loading when
/// audio starts: everything waits for it, so nothing said in the first second is lost.
/// </summary>
internal sealed class SherpaSession : IDisposable
{
    readonly Task<AsrHandle> _asr;
    readonly SherpaOnnx.VoiceActivityDetector _vad;
    readonly UtteranceSegmenter _seg;
    readonly PcmBuffer _audio = new();
    readonly List<string> _pieces = new();
    Task _work;
    int _utterance;

    /// <summary>The current utterance's text so far (kept pieces plus live text; raised on a worker thread).</summary>
    public event Action<string>? Partial;
    /// <summary>A finished utterance (listener mode, raised on a worker thread).</summary>
    public event Action<string>? Utterance;

    public SherpaSession(AsrModel model, SegmenterSettings settings)
    {
        _vad = SherpaAsr.NewVad();
        _seg = new UtteranceSegmenter(settings);
        _asr = Task.Run(() => SherpaAsr.Acquire(model));
        _work = _asr;
    }

    public UtteranceSegmenter Segmenter => _seg;

    /// <summary>The model loaded (or failed): awaits it, so a broken model shows up as an error at once.</summary>
    public Task Ready => _asr;

    /// <summary>One block of 16-bit PCM from the microphone. Returns what the segmenter saw.</summary>
    public SegmentEvents Feed(byte[] pcm) => Feed(PcmBuffer.FromPcm16(pcm));

    public SegmentEvents Feed(float[] samples)
    {
        _audio.Append(samples);
        _vad.AcceptWaveform(samples);
        bool speech = _vad.IsSpeechDetected();
        while (!_vad.IsEmpty()) _vad.Pop(); // its own segments aren't used
        var ev = _seg.Feed(samples.Length / 16, speech);
        if (ev.HasFlag(SegmentEvents.Piece)) Recognise(_seg.LastPiece, keep: true);
        else if (ev.HasFlag(SegmentEvents.Partial) && _seg.OpenPiece is { } open && _work.IsCompleted) Recognise(open, keep: false);
        _audio.DropBefore(_seg.KeepFromMs - 1000);
        return ev;
    }

    void Recognise((long From, long To) range, bool keep)
    {
        var samples = _audio.Slice(range.From, range.To);
        int utterance = _utterance;
        Chain(asr =>
        {
            var text = asr.Decode(samples).Text;
            if (utterance != _utterance) return;
            if (keep) { if (!PieceText.IsNoise(text)) _pieces.Add(text); Partial?.Invoke(PieceText.Join(_pieces)); }
            else if (!PieceText.IsNoise(text)) Partial?.Invoke(PieceText.Join(_pieces, text));
        });
    }

    void Chain(Action<AsrHandle> job)
    {
        _work = _work.ContinueWith(_ =>
        {
            if (!_asr.IsCompletedSuccessfully) return;
            try { job(_asr.Result); }
            catch (Exception ex) { Log.Warn("Speech recognition: " + ex.Message); }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>
    /// Listener mode: the utterance ended (or the user said so): hand its text to <see cref="Utterance"/> once every
    /// piece is recognised, and start listening for the next.
    /// </summary>
    public void EndUtterance()
    {
        if (_seg.Finish() is { } last) Recognise(last, keep: true);
        Chain(_ =>
        {
            var said = PieceText.Join(_pieces);
            _pieces.Clear();
            if (said.Length > 0) Utterance?.Invoke(said);
        });
        _seg.Reset();
    }

    /// <summary>Forgets whatever was being said (voice chat: the assistant started talking).</summary>
    public void Discard()
    {
        _seg.Reset();
        Interlocked.Increment(ref _utterance);
        Chain(_ => _pieces.Clear());
    }

    /// <summary>Dictation: stop now and return everything heard (waits for the last pieces).</summary>
    public async Task<string> FinishAsync()
    {
        if (_seg.Finish() is { } last) Recognise(last, keep: true);
        await _asr.ConfigureAwait(false); // a model that couldn't load is an error, not "nothing heard"
        await _work.ConfigureAwait(false);
        return PieceText.Join(_pieces);
    }

    public void Dispose()
    {
        try { _vad.Dispose(); } catch { }
        _ = _work.ContinueWith(_ => { if (_asr.IsCompletedSuccessfully) _asr.Result.Dispose(); }, TaskScheduler.Default);
    }
}

/// <summary>
/// Accurate dictation (sherpa-onnx, x64 and ARM64) from the microphone through waveIn: stops after the same pauses as
/// Vosk (<see cref="VadSettings.Dictation"/>), or only on <see cref="Stop"/> in <see cref="Hold"/> mode. Models fast
/// enough for it show the words while you speak; the others show what's done at each pause.
/// </summary>
internal sealed class SherpaDictation : IDictation
{
    public event Action<string>? Partial;
    public event Action<double>? Level;
    public bool Hold { get; set; }
    volatile bool _stop;
    readonly AsrModel _model;

    public SherpaDictation(AsrModel model) => _model = model;

    public void Stop() => _stop = true;

    public Task<string> ListenAsync(CancellationToken ct)
    {
        _stop = false;
        return Task.Factory.StartNew(() => Run(ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
    }

    async Task<string> Run(CancellationToken ct)
    {
        using var session = new SherpaSession(_model, SegmenterSettings.From(Hold ? VadSettings.Hold : VadSettings.Dictation, _model.LiveText));
        session.Partial += p => Partial?.Invoke(p);
        using (var mic = new WaveIn(16000, 3200)) // 100 ms buffers
        {
            mic.Start();
            while (!ct.IsCancellationRequested && !_stop)
            {
                if (session.Ready.IsFaulted) break;
                var chunk = mic.Read(250);
                if (chunk is null) continue;
                Level?.Invoke(Core.Apps.AI.VoiceActivityDetector.Level(Core.Apps.AI.VoiceActivityDetector.Rms(chunk)));
                var e = session.Feed(chunk);
                if (e.HasFlag(SegmentEvents.EndOfSpeech) || e.HasFlag(SegmentEvents.NoSpeech)) break;
            }
            mic.Stop();
        }
        ct.ThrowIfCancellationRequested();
        return await session.FinishAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// Voice chat and Edges dictation with an Accurate model: listens continuously and hands over each finished utterance
/// (Silero VAD and the pause setting decide where it ends). Barge-in (talking over the voice) uses the same loudness
/// rule as the Vosk listener.
/// </summary>
internal sealed class SherpaListener : IVoiceListener
{
    public event Action<double>? Level;
    public event Action<string>? Partial;
    public event Action<string>? Utterance;
    public event Action? SpeechStarted;
    public event Action? BargeIn;
    public event Action<string>? Failed;

    readonly AsrModel _model;
    readonly VadSettings _vad;
    volatile ListenMode _mode = ListenMode.Listen;
    volatile bool _stop, _endNow;
    Task? _run;

    public SherpaListener(AsrModel model, VadSettings vad)
    {
        _model = model;
        _vad = vad;
    }

    public ListenMode Mode { get => _mode; set => _mode = value; }
    public bool BargeInEnabled { get; set; }

    public Task StartAsync(CancellationToken ct)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _run = Task.Factory.StartNew(() =>
        {
            try { Run(ready); }
            catch (Exception ex)
            {
                Log.Warn("Speech listener: " + ex);
                if (!ready.TrySetException(ex)) Failed?.Invoke(ex.Message);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        return ready.Task.WaitAsync(ct);
    }

    static readonly HashSet<string> Filler = new(StringComparer.OrdinalIgnoreCase) { "the", "a", "huh", "uh", "um", "hm", "hmm", "mm", "oh", "ah", "eh" };

    void Run(TaskCompletionSource ready)
    {
        using var session = new SherpaSession(_model, SegmenterSettings.From(_vad, _model.LiveText) with { NoSpeechTimeoutMs = 0 });
        session.Partial += p => Partial?.Invoke(p);
        session.Utterance += said =>
        {
            var bare = said.Trim().Trim('.', '!', '?', ',');
            if (bare.Length > 0 && !Filler.Contains(bare)) Utterance?.Invoke(said);
        };
        session.Ready.GetAwaiter().GetResult(); // throws (to StartAsync) when the model can't load
        using var mic = new WaveIn(16000, 3200);
        mic.Start();
        ready.TrySetResult();
        var loud = new Core.Apps.AI.VoiceActivityDetector(_vad);
        var last = ListenMode.Listen;
        bool barged = false;
        while (!_stop)
        {
            var chunk = mic.Read(250);
            if (chunk is null) continue;
            var mode = _mode;
            if (mode != last)
            {
                // Back to listening after a barge-in keeps what was already heard of the interruption.
                if (!(mode == ListenMode.Listen && barged)) session.Discard();
                loud.Reset(bargeIn: mode == ListenMode.Speaking);
                barged = false;
                last = mode;
            }
            if (mode == ListenMode.Muted) { Level?.Invoke(0); continue; }
            double rms = Core.Apps.AI.VoiceActivityDetector.Rms(chunk);
            Level?.Invoke(Core.Apps.AI.VoiceActivityDetector.Level(rms));
            if (mode == ListenMode.Speaking)
            {
                if (!BargeInEnabled) continue;
                session.Feed(chunk); // keep the start of what's said over it
                if (!barged && loud.Feed(rms, chunk.Length / 32) == VadEvent.BargeIn) { barged = true; BargeIn?.Invoke(); }
                continue;
            }
            var e = session.Feed(chunk);
            if (e.HasFlag(SegmentEvents.SpeechStarted)) SpeechStarted?.Invoke();
            if (e.HasFlag(SegmentEvents.EndOfSpeech) || _endNow)
            {
                _endNow = false;
                session.EndUtterance();
            }
        }
        mic.Stop();
    }

    public void EndUtteranceNow() => _endNow = true;

    public async Task StopAsync()
    {
        _stop = true;
        if (_run is { } r) { try { await r.WaitAsync(TimeSpan.FromSeconds(3)); } catch { } }
    }

    public void Dispose() => _stop = true;
}
