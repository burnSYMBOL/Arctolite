using Arctolite.Core.Apps.AI;
using System.Runtime.InteropServices;
using System.Text.Json;
using Arctolite.Core.Apps.Memos;
using Arctolite.Services;
using Arctolite.UI.Apps.AI;

namespace Arctolite.UI.Apps.Memos;

/// <summary>
/// "Transcribe": offline speech to text with the Vosk engine and English model that Arctolite AI downloads for voice
/// input. Uses AI's public hooks only (<see cref="SpeechAssets"/> to see whether it's installed, <see cref="VoskApi"/>
/// to share the loaded model); nothing is downloaded from here. The recording is decoded to 16 kHz mono and fed to
/// the recogniser in half-second blocks on a background thread, asking for each word's time (so tapping a word
/// plays from there) while the loudness and brightness of each 10 ms are measured for a guess at the speakers.
/// </summary>
public static class MemoTranscriber
{
    /// <summary>
    /// Accurate speech recognition (sherpa-onnx, the shared choice's model) when it's downloaded, else Vosk when that is:
    /// Accurate is preferred unless Fast is the chosen engine. Null when neither is on this PC.
    /// </summary>
    static Arctolite.Core.Speech.SpeechEngine? Engine
    {
        get
        {
            try
            {
                bool accurate = SpeechAssets.AccurateReady(SpeechRecognition.Model);
                bool fast = SpeechAssets.VoskSupported && SpeechAssets.VoskRuntime.IsReady && SpeechAssets.VoskModel.IsReady;
                if (SpeechRecognition.S.Engine == Arctolite.Core.Speech.SpeechEngine.Fast && fast) return Arctolite.Core.Speech.SpeechEngine.Fast;
                if (accurate) return Arctolite.Core.Speech.SpeechEngine.Accurate;
                return fast ? Arctolite.Core.Speech.SpeechEngine.Fast : null;
            }
            catch { return null; }
        }
    }

    /// <summary>An offline speech engine is downloaded (Accurate or Fast, shared with Arctolite AI).</summary>
    public static bool Available => Engine is not null;

    public const string Unavailable = "Transcription uses the offline speech recognition shared with Arctolite AI. Choose Accurate (or Fast) in Arctolite AI's speech settings and speak once to download it.";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void SetWordsFn(IntPtr rec, int on);
    static SetWordsFn? _setWords;
    static bool _lookedUp;

    /// <summary>vosk_recognizer_set_words from the already loaded engine (looked up once; null if it isn't there).</summary>
    static SetWordsFn? SetWords()
    {
        if (_lookedUp) return _setWords;
        _lookedUp = true;
        try
        {
            var lib = Directory.EnumerateFiles(SpeechAssets.Dir, "libvosk.dll", SearchOption.AllDirectories).FirstOrDefault();
            if (lib is not null && NativeLibrary.TryLoad(lib, out var h) && NativeLibrary.TryGetExport(h, "vosk_recognizer_set_words", out var fn))
                _setWords = Marshal.GetDelegateForFunctionPointer<SetWordsFn>(fn);
        }
        catch (Exception ex) { Log.Info("Vosk word times: " + ex.Message); }
        return _setWords;
    }

    /// <summary>The recording's text (English). <paramref name="progress"/> gets 0..1.</summary>
    public static async Task<string> TranscribeAsync(string path, IProgress<double>? progress, CancellationToken ct)
    {
        var t = await TranscribeWordsAsync(path, progress, ct);
        return TranscriptText.Plain(t.Words, false);
    }

    /// <summary>The recording's words with their times and a guess at the speakers.</summary>
    public static Task<MemoTranscript> TranscribeWordsAsync(string path, IProgress<double>? progress, CancellationToken ct) =>
        MemoAudio.WithWav(path, 16000, wav =>
        {
            var fmt = Wav.Header(wav);
            if (fmt.Bits != 16 || fmt.Channels != 1 || fmt.SampleRate != 16000) throw new InvalidOperationException("The recording couldn't be prepared for transcription.");
            if (Engine == Arctolite.Core.Speech.SpeechEngine.Accurate) return TranscribeAccurate(wav, fmt.DataLength, fmt.Duration, progress, ct);
            var model = VoskApi.Acquire();
            try
            {
                var rec = VoskApi.RecognizerNew(model, 16000f);
                if (rec == IntPtr.Zero) throw new InvalidOperationException("Speech recognition couldn't start.");
                try
                {
                    var set = SetWords();
                    set?.Invoke(rec, 1);
                    var words = new List<TranscriptWord>();
                    var texts = new List<string>();
                    void Add(string json)
                    {
                        var w = VoskWords.Parse(json);
                        if (w.Count > 0) words.AddRange(w);
                        else if (VoskApi.Field(json, "text") is { Length: > 0 } t) texts.Add(t); // no word times (older engine)
                    }
                    var features = new AudioFeatures(16000);
                    var buf = new byte[16000]; // half a second
                    long done = 0;
                    int n;
                    while ((n = wav.Read(buf, 0, (int)Math.Min(buf.Length, fmt.DataLength - done))) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        done += n;
                        features.Add(buf.AsSpan(0, n));
                        if (VoskApi.AcceptWaveform(rec, buf, n) != 0) Add(VoskApi.Result(rec));
                        progress?.Report(fmt.DataLength > 0 ? done / (double)fmt.DataLength : 0);
                        if (done >= fmt.DataLength) break;
                    }
                    Add(VoskApi.FinalResult(rec));
                    if (words.Count == 0 && texts.Count > 0)
                    {
                        // No times: the words spread evenly over the recording, so tapping still lands near.
                        var all = string.Join(' ', texts).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        double len = fmt.Duration, step = len / Math.Max(1, all.Length);
                        for (int i = 0; i < all.Length; i++) words.Add(new TranscriptWord { Word = all[i], Start = i * step, End = (i + 1) * step });
                    }
                    int speakers = Diarizer.Label(words, features.Rms, features.Zcr);
                    return new MemoTranscript { Words = words, Speakers = speakers };
                }
                finally { VoskApi.RecognizerFree(rec); }
            }
            finally { VoskApi.Release(); }
        }, ct);

    /// <summary>
    /// Accurate transcription: Silero VAD cuts the recording at pauses (pieces of up to 20 s), each piece is recognised
    /// once with its tokens' times (Parakeet; Whisper's words are spread over their piece).
    /// </summary>
    static MemoTranscript TranscribeAccurate(Stream wav, long dataLength, double duration, IProgress<double>? progress, CancellationToken ct)
    {
        using var asr = SherpaAsr.Acquire(SpeechRecognition.Model);
        using var vad = SherpaAsr.NewVad();
        var seg = new UtteranceSegmenter(new SegmenterSettings { SilenceMs = int.MaxValue, PauseMs = 500, MinSpeechMs = 120, MaxPieceMs = 20_000, PreRollMs = 300, PostRollMs = 200 });
        var audio = new PcmBuffer();
        var words = new List<TranscriptWord>();
        var features = new AudioFeatures(16000);
        void Piece((long From, long To) r)
        {
            var res = asr.Decode(audio.Slice(r.From, r.To));
            if (PieceText.IsNoise(res.Text)) return;
            double from = r.From / 1000.0, to = Math.Min(duration, r.To / 1000.0);
            var w = res.Tokens.Length > 0 && res.Tokens.Length == res.Times.Length ? PieceText.Words(res.Tokens, res.Times, from, to) : new();
            if (w.Count == 0)
            {
                var all = res.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                double step = (to - from) / Math.Max(1, all.Length);
                for (int i = 0; i < all.Length; i++) words.Add(new TranscriptWord { Word = all[i], Start = from + i * step, End = from + (i + 1) * step });
            }
            else foreach (var (word, start, end) in w) words.Add(new TranscriptWord { Word = word, Start = start, End = end });
        }
        var buf = new byte[3200]; // 100 ms
        long done = 0;
        int n;
        while ((n = wav.Read(buf, 0, (int)Math.Min(buf.Length, dataLength - done))) > 0)
        {
            ct.ThrowIfCancellationRequested();
            done += n;
            features.Add(buf.AsSpan(0, n));
            var samples = PcmBuffer.FromPcm16(buf.AsSpan(0, n & ~1));
            audio.Append(samples);
            vad.AcceptWaveform(samples);
            bool speech = vad.IsSpeechDetected();
            while (!vad.IsEmpty()) vad.Pop();
            if (seg.Feed(samples.Length / 16, speech).HasFlag(SegmentEvents.Piece)) Piece(seg.LastPiece);
            audio.DropBefore(seg.KeepFromMs - 1000);
            progress?.Report(dataLength > 0 ? done / (double)dataLength : 0);
            if (done >= dataLength) break;
        }
        if (seg.Finish() is { } last) Piece(last);
        int speakers = Diarizer.Label(words, features.Rms, features.Zcr);
        return new MemoTranscript { Words = words, Speakers = speakers };
    }

    // ───────── saved transcripts ─────────

    static string Dir
    {
        get
        {
            var d = Path.Combine(AppHost.DataDir(MemosApp.Info), "Transcripts");
            try { Directory.CreateDirectory(d); } catch { }
            return d;
        }
    }

    static string FileOf(Memo m) => Path.Combine(Dir, m.Id + ".json");

    public static MemoTranscript? Load(Memo m)
    {
        try
        {
            var f = FileOf(m);
            return File.Exists(f) ? JsonSerializer.Deserialize<MemoTranscript>(File.ReadAllText(f)) : null;
        }
        catch (Exception ex) { Log.Info("Memo transcript: " + ex.Message); return null; }
    }

    public static void Save(Memo m, MemoTranscript t)
    {
        try { File.WriteAllText(FileOf(m), JsonSerializer.Serialize(t)); }
        catch (Exception ex) { Log.Info("Memo transcript save: " + ex.Message); }
    }

    public static void Delete(Memo m) { try { File.Delete(FileOf(m)); } catch { } }

    public static void Copy(Memo from, Memo to) { try { if (File.Exists(FileOf(from))) File.Copy(FileOf(from), FileOf(to), true); } catch { } }
}
