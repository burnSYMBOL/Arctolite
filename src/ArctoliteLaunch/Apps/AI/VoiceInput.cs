using System.Text;
using Arctolite.Core.Apps.AI;
using Arctolite.Services;
using Windows.Media.SpeechRecognition;

namespace Arctolite.UI.Apps.AI;

/// <summary>What a voice chat listener does with the microphone.</summary>
internal enum ListenMode
{
    /// <summary>Waiting for a question; an utterance ends after the set pause.</summary>
    Listen,
    /// <summary>The assistant is thinking or talking: audio is ignored, except to notice someone talking over it when
    /// barge-in is on.</summary>
    Speaking,
    /// <summary>Microphone muted by the user (still open, nothing is used).</summary>
    Muted,
}

/// <summary>
/// The microphone for voice chat: listens continuously and hands over each finished utterance. Events are raised on
/// any thread.
/// </summary>
internal interface IVoiceListener : IDisposable
{
    event Action<double>? Level;
    event Action<string>? Partial;
    event Action<string>? Utterance;
    event Action? SpeechStarted;
    event Action? BargeIn;
    event Action<string>? Failed;
    ListenMode Mode { get; set; }
    bool BargeInEnabled { get; set; }
    Task StartAsync(CancellationToken ct);
    /// <summary>The user says they're done (tapped the orb): end the utterance now.</summary>
    void EndUtteranceNow();
    /// <summary>Lets go of the microphone (and the speech model).</summary>
    Task StopAsync();
}

/// <summary>
/// Voice chat on x64: Vosk on its own thread fed from waveIn in 100 ms frames, with <see cref="VoiceActivityDetector"/>
/// (RMS plus Vosk's partial results) deciding when a question ends.
/// </summary>
internal sealed class VoskListener : IVoiceListener
{
    public event Action<double>? Level;
    public event Action<string>? Partial;
    public event Action<string>? Utterance;
    public event Action? SpeechStarted;
    public event Action? BargeIn;
    public event Action<string>? Failed;

    readonly VadSettings _vad;
    volatile ListenMode _mode = ListenMode.Listen;
    volatile bool _stop, _endNow;
    Task? _run;

    public VoskListener(VadSettings vad) => _vad = vad;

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
                Log.Warn("Voice chat listener: " + ex);
                if (!ready.TrySetException(ex)) Failed?.Invoke(ex.Message);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        return ready.Task.WaitAsync(ct);
    }

    void Run(TaskCompletionSource ready)
    {
        var model = VoskApi.Acquire();
        try
        {
            var rec = VoskApi.RecognizerNew(model, 16000f);
            if (rec == IntPtr.Zero) throw new InvalidOperationException("Speech recognition couldn't start.");
            try
            {
                using var mic = new WaveIn(16000, 3200);
                mic.Start();
                ready.TrySetResult();
                var vad = new VoiceActivityDetector(_vad);
                var text = new StringBuilder();
                string lastPartial = "";
                var last = ListenMode.Listen;
                bool barged = false;
                while (!_stop)
                {
                    var chunk = mic.Read(250);
                    if (chunk is null) continue;
                    var mode = _mode;
                    if (mode != last)
                    {
                        // Coming back to listening after a barge-in keeps what was already heard of the interruption.
                        if (!(mode == ListenMode.Listen && barged)) { VoskApi.Reset(rec); text.Clear(); lastPartial = ""; }
                        vad.Reset(bargeIn: mode == ListenMode.Speaking);
                        if (mode == ListenMode.Listen && barged) { vad.Feed(0, 1, wordsChanged: true); }
                        barged = false;
                        last = mode;
                    }
                    if (mode == ListenMode.Muted) { Level?.Invoke(0); continue; }
                    double rms = VoiceActivityDetector.Rms(chunk);
                    Level?.Invoke(VoiceActivityDetector.Level(rms));
                    int ms = chunk.Length / 32;

                    if (mode == ListenMode.Speaking)
                    {
                        if (!BargeInEnabled) continue;
                        VoskApi.AcceptWaveform(rec, chunk, chunk.Length); // keep the start of what's said over it
                        if (!barged && vad.Feed(rms, ms) == VadEvent.BargeIn) { barged = true; BargeIn?.Invoke(); }
                        continue;
                    }

                    bool words = false;
                    if (VoskApi.AcceptWaveform(rec, chunk, chunk.Length) != 0)
                    {
                        var t = VoskApi.Field(VoskApi.Result(rec), "text");
                        if (t.Length > 0) { if (text.Length > 0) text.Append(' '); text.Append(t); words = true; }
                        lastPartial = "";
                        if (words) Partial?.Invoke(text.ToString());
                    }
                    else
                    {
                        var p = VoskApi.Field(VoskApi.PartialResult(rec), "partial");
                        if (p != lastPartial)
                        {
                            words = p.Length > 0;
                            lastPartial = p;
                            Partial?.Invoke(text.Length == 0 ? p : p.Length == 0 ? text.ToString() : text + " " + p);
                        }
                    }
                    var e = vad.Feed(rms, ms, words);
                    if (e == VadEvent.SpeechStarted) SpeechStarted?.Invoke();
                    if (e == VadEvent.EndOfSpeech || _endNow)
                    {
                        _endNow = false;
                        var fin = VoskApi.Field(VoskApi.FinalResult(rec), "text"); // also resets the recogniser
                        if (fin.Length > 0) { if (text.Length > 0) text.Append(' '); text.Append(fin); }
                        var said = text.ToString().Trim();
                        text.Clear();
                        lastPartial = "";
                        vad.Reset();
                        // Vosk's small model hears "the" or "huh" in noise: a lone filler word is dropped.
                        if (said.Length > 0 && !Filler.Contains(said)) Utterance?.Invoke(said);
                    }
                }
                mic.Stop();
            }
            finally { VoskApi.RecognizerFree(rec); }
        }
        finally { VoskApi.Release(now: true); }
    }

    static readonly HashSet<string> Filler = new(StringComparer.OrdinalIgnoreCase) { "the", "a", "huh", "uh", "um", "hm", "hmm", "mm", "oh", "ah", "eh", "and", "but", "i", "it", "in" };

    public void EndUtteranceNow() => _endNow = true;

    public async Task StopAsync()
    {
        _stop = true;
        if (_run is { } r) { try { await r.WaitAsync(TimeSpan.FromSeconds(3)); } catch { } }
    }

    public void Dispose() => _stop = true;
}

/// <summary>
/// Voice chat on ARM64 (no Vosk build): Windows' continuous dictation. Windows decides where an utterance ends
/// (its end-silence timeout is set to the same pause). It gives no level, so the orb follows its hypotheses.
/// Needs "Online speech recognition" on in Windows Settings.
/// </summary>
internal sealed class WindowsListener : IVoiceListener
{
    public event Action<double>? Level;
    public event Action<string>? Partial;
    public event Action<string>? Utterance;
    public event Action? SpeechStarted;
    public event Action? BargeIn;
    public event Action<string>? Failed;

    readonly int _silenceMs;
    SpeechRecognizer? _rec;
    ListenMode _mode = ListenMode.Listen;
    bool _paused, _stopping, _heard;

    public WindowsListener(int silenceMs) => _silenceMs = silenceMs;

    public bool BargeInEnabled { get; set; }

    public ListenMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            _heard = false;
            // Without barge-in nothing needs to hear the assistant: pause, so it can't transcribe its own voice.
            bool pause = value == ListenMode.Muted || value == ListenMode.Speaking && !BargeInEnabled;
            _ = SetPaused(pause);
        }
    }

    async Task SetPaused(bool pause)
    {
        var s = _rec?.ContinuousRecognitionSession;
        if (s is null || pause == _paused) return;
        _paused = pause;
        try { if (pause) await s.PauseAsync(); else s.Resume(); }
        catch (Exception ex) { Log.Warn("Voice chat pause: " + ex.Message); }
    }

    public async Task StartAsync(CancellationToken ct)
    {
        Arctolite.Core.Settings.MicrophoneGate.ThrowIfOff();
        var rec = _rec = new SpeechRecognizer();
        rec.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.Dictation, "dictation"));
        try
        {
            var compiled = await rec.CompileConstraintsAsync().AsTask(ct);
            if (compiled.Status != SpeechRecognitionResultStatus.Success) throw new InvalidOperationException("Windows speech recognition isn't available: " + compiled.Status);
            rec.Timeouts.EndSilenceTimeout = TimeSpan.FromMilliseconds(Math.Clamp(_silenceMs, 300, 4000));
            rec.Timeouts.InitialSilenceTimeout = TimeSpan.FromHours(1);
            rec.ContinuousRecognitionSession.AutoStopSilenceTimeout = TimeSpan.FromHours(12);
            rec.HypothesisGenerated += (_, e) =>
            {
                if (_mode == ListenMode.Speaking && BargeInEnabled) { BargeIn?.Invoke(); return; }
                if (_mode != ListenMode.Listen) return;
                if (!_heard) { _heard = true; SpeechStarted?.Invoke(); }
                Level?.Invoke(0.55 + Random.Shared.NextDouble() * 0.35);
                Partial?.Invoke(e.Hypothesis.Text);
            };
            rec.ContinuousRecognitionSession.ResultGenerated += (_, e) =>
            {
                if (_mode != ListenMode.Listen) return;
                _heard = false;
                Level?.Invoke(0);
                if (e.Result.Status == SpeechRecognitionResultStatus.Success && e.Result.Confidence != SpeechRecognitionConfidence.Rejected)
                    Utterance?.Invoke(e.Result.Text);
            };
            rec.ContinuousRecognitionSession.Completed += (_, e) =>
            {
                if (_stopping) return;
                if (e.Status != SpeechRecognitionResultStatus.Success) Failed?.Invoke("Listening stopped: " + e.Status);
            };
            await rec.ContinuousRecognitionSession.StartAsync().AsTask(ct);
        }
        catch (Exception ex) when ((uint)ex.HResult == 0x80045509)
        {
            throw new InvalidOperationException(WindowsSpeech.PrivacyMessage);
        }
    }

    public void EndUtteranceNow()
    {
        // No "end now" in the API: stopping the session hands over what was heard; then listen again.
        var s = _rec?.ContinuousRecognitionSession;
        if (s is null) return;
        _ = Task.Run(async () =>
        {
            try
            {
                _stopping = true;
                await s.StopAsync();
                _stopping = false;
                await s.StartAsync();
            }
            catch (Exception ex) { _stopping = false; Log.Warn("Voice chat restart: " + ex.Message); }
        });
    }

    public async Task StopAsync()
    {
        _stopping = true;
        var rec = _rec;
        _rec = null;
        if (rec is null) return;
        try { await rec.ContinuousRecognitionSession.CancelAsync(); } catch { }
        rec.Dispose();
    }

    public void Dispose() { _stopping = true; _rec?.Dispose(); _rec = null; }
}

/// <summary>Listens for "Hey Arctolite" while the AI window is open (raised on any thread).</summary>
internal interface IWakeListener : IDisposable
{
    event Action? Woke;
    event Action<string>? Failed;
    Task StartAsync();
    Task StopAsync();
}

/// <summary>
/// The wake phrase on x64: a Vosk recogniser that only knows the phrase and "[unk]", which costs a few percent of
/// one core. Never runs while dictation or voice chat has the microphone.
/// </summary>
internal sealed class VoskWakeListener : IWakeListener
{
    public event Action? Woke;
    public event Action<string>? Failed;
    volatile bool _stop;
    Task? _run;

    public Task StartAsync()
    {
        _stop = false;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _run = Task.Factory.StartNew(() =>
        {
            try { Run(ready); }
            catch (Exception ex)
            {
                Log.Warn("Wake phrase: " + ex.Message);
                if (!ready.TrySetException(ex)) Failed?.Invoke(ex.Message);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        return ready.Task;
    }

    void Run(TaskCompletionSource ready)
    {
        var model = VoskApi.Acquire();
        try
        {
            var rec = VoskApi.RecognizerNewGrammar(model, 16000f, WakePhrase.VoskGrammar);
            if (rec == IntPtr.Zero) throw new InvalidOperationException("The wake phrase couldn't start.");
            try
            {
                using var mic = new WaveIn(16000, 3200);
                mic.Start();
                ready.TrySetResult();
                while (!_stop)
                {
                    var chunk = mic.Read(250);
                    if (chunk is null) continue;
                    if (VoskApi.AcceptWaveform(rec, chunk, chunk.Length) != 0)
                    {
                        if (WakePhrase.Matches(VoskApi.Field(VoskApi.Result(rec), "text"))) { Woke?.Invoke(); VoskApi.Reset(rec); }
                    }
                }
                mic.Stop();
            }
            finally { VoskApi.RecognizerFree(rec); }
        }
        finally { VoskApi.Release(); }
    }

    public async Task StopAsync()
    {
        _stop = true;
        if (_run is { } r) { try { await r.WaitAsync(TimeSpan.FromSeconds(3)); } catch { } }
    }

    public void Dispose() => _stop = true;
}

/// <summary>
/// The wake phrase on ARM64: Windows' recognizer with a list of just the phrase, which runs on the device (a list
/// constraint doesn't need online speech recognition).
/// </summary>
internal sealed class WindowsWakeListener : IWakeListener
{
    public event Action? Woke;
    public event Action<string>? Failed;
    SpeechRecognizer? _rec;
    bool _stopping;

    public async Task StartAsync()
    {
        Arctolite.Core.Settings.MicrophoneGate.ThrowIfOff();
        var rec = _rec = new SpeechRecognizer();
        rec.Constraints.Add(new SpeechRecognitionListConstraint(WakePhrase.WindowsPhrases, "wake"));
        var compiled = await rec.CompileConstraintsAsync();
        if (compiled.Status != SpeechRecognitionResultStatus.Success) throw new InvalidOperationException("Windows speech recognition isn't available: " + compiled.Status);
        rec.ContinuousRecognitionSession.AutoStopSilenceTimeout = TimeSpan.FromHours(12);
        rec.ContinuousRecognitionSession.ResultGenerated += (_, e) =>
        {
            if (e.Result.Status == SpeechRecognitionResultStatus.Success && e.Result.Confidence is SpeechRecognitionConfidence.High or SpeechRecognitionConfidence.Medium
                && WakePhrase.Matches(e.Result.Text)) Woke?.Invoke();
        };
        rec.ContinuousRecognitionSession.Completed += (_, e) => { if (!_stopping && e.Status != SpeechRecognitionResultStatus.Success) Failed?.Invoke("The wake phrase stopped: " + e.Status); };
        await rec.ContinuousRecognitionSession.StartAsync();
    }

    public async Task StopAsync()
    {
        _stopping = true;
        var rec = _rec;
        _rec = null;
        if (rec is null) return;
        try { await rec.ContinuousRecognitionSession.CancelAsync(); } catch { }
        rec.Dispose();
    }

    public void Dispose() { _stopping = true; _rec?.Dispose(); _rec = null; }
}
