using Arctolite.Core.Apps.AI;

namespace Arctolite.UI.Apps.AI;

internal enum ListenMode
{
    /// <summary>A question is being listened to.</summary>
    Listen,
    /// <summary>The answer is thought up or read: only somebody talking over it matters.</summary>
    Answering,
}

/// <summary>
/// Listens for questions: the words while they're spoken, and the whole question once there's a pause. Voice chat and
/// dictation use it. Driven by the microphone's own sound (no timer runs), all on the UI thread.
/// </summary>
internal sealed class Listener
{
    readonly IEar _ear; readonly VoiceActivityDetector _vad; HeardText _heard = new(); ListenMode _mode; bool _changed, _finishing, _trying, _keep, _open, _nothingYet = true; int _tryMs, _waitMs, _retries; readonly DispatcherTimer _late = new() { Interval = TimeSpan.FromSeconds(2.5) };

    public Listener(IEar ear, VadSettings pauses)
    {
        _ear = ear; _vad = new(pauses with { MinThreshold = 300 });
        _late.Tick += (_, _) => Finished(); // the last words never came: what was heard so far
    }

    /// <summary>Talking over the answer stops it (only where the Mac's own voice can be taken out of the microphone).</summary>
    public bool BargeIn { get; set; }
    /// <summary>What the Mac itself is saying.</summary>
    public Func<string> Saying { get; set; } = () => "";
    public event Action<double>? Level;
    public event Action<string>? Partial;
    /// <summary>A whole question ("" when nothing was understood).</summary>
    public event Action<string>? Utterance;
    public event Action? TalkedOver;
    /// <summary>Nobody said anything for as long as was given.</summary>
    public event Action? Silence;
    public event Action<SpeechTrouble>? Failed;

    public async Task OpenAsync(string language, bool cancelEcho)
    {
        _ear.Level += OnLevel; _ear.Words += OnWords; _ear.Nothing += OnNothing; _ear.Broken += OnBroken; _open = true;
        try { await _ear.OpenAsync(language, cancelEcho); } catch { Unhook(); throw; }
        if (!_open) await _ear.CloseAsync(); // closed while it was opening
    }
    void Unhook() { _open = false; _late.Stop(); _ear.Level -= OnLevel; _ear.Words -= OnWords; _ear.Nothing -= OnNothing; _ear.Broken -= OnBroken; }
    public Task CloseAsync() { if (!_open) return Task.CompletedTask; Unhook(); return _ear.CloseAsync(); }

    public void SetMode(ListenMode m)
    {
        _late.Stop(); _finishing = _trying = false; _mode = m; _waitMs = 0;
        if (m == ListenMode.Answering) { _keep = false; _ear.Drop(); _vad.Reset(bargeIn: true); return; }
        _vad.Reset();
        if (_keep) { _keep = false; _changed = true; return; } // talked over: those words are the start of the question
        _waitMs = !_nothingYet && !_ear.CancelsEcho ? 350 : 0; _nothingYet = false; // the end of the Mac's own voice is still in the air
        if (_waitMs == 0) Start();
    }
    void Start() { _heard = new(); _changed = false; _ear.Listen(); }

    /// <summary>That was the question, without waiting for a pause.</summary>
    public void EndNow() { if (_mode == ListenMode.Listen && !_finishing) Finish(); }
    void Finish() { if (_waitMs > 0) { _waitMs = 0; Finished(); return; } _finishing = true; _late.Start(); _ear.Finish(); }
    void Finished() { _late.Stop(); _finishing = false; _ear.Drop(); Utterance?.Invoke(_heard.Text.Trim()); }

    void OnLevel(double rms, int ms)
    {
        if (_mode == ListenMode.Answering)
        {
            if (!BargeIn || !_ear.CancelsEcho) return;
            if (_trying) { _tryMs += ms; if (_tryMs > 1800) { _trying = false; _ear.Drop(); _vad.Reset(bargeIn: true); } return; }
            if (_vad.Feed(rms, ms) == VadEvent.BargeIn) { _trying = true; _tryMs = 0; Start(); } // a voice, or a door: the words tell
            return;
        }
        Level?.Invoke(rms > Math.Max(90, _vad.NoiseFloor * 1.7) ? VoiceActivityDetector.Level(rms) : 0); // the room itself is no voice
        if (_finishing) return;
        if (_waitMs > 0) { _waitMs -= ms; if (_waitMs <= 0) { _waitMs = 0; Start(); } return; }
        var changed = _changed; _changed = false;
        switch (_vad.Feed(rms, ms, changed))
        {
            case VadEvent.EndOfSpeech: Finish(); break;
            case VadEvent.NoSpeech: Silence?.Invoke(); break;
        }
    }

    void OnWords(EarWords w)
    {
        var before = _heard.Text; var text = _heard.Feed(w.Text, w.PartEnds); if (text != before) _changed = true; _retries = 0;
        if (_mode == ListenMode.Answering)
        {
            if (_trying && Echo.SomeoneElse(text, Saying())) { _trying = false; _keep = true; TalkedOver?.Invoke(); }
            if (_mode == ListenMode.Answering) return;
        }
        if (text != before) Partial?.Invoke(text);
        if (!w.Final) return;
        if (_finishing) { Finished(); return; }
        _heard.Feed("", true); _ear.Listen(); // it ended by itself: on with the same question
    }

    void OnNothing(string error)
    {
        if (_mode == ListenMode.Answering) { _trying = false; _vad.Reset(bargeIn: true); return; }
        var t = SpeechTrouble.From(error);
        if (_finishing && (t.Passes || _heard.Text.Length > 0)) { Finished(); return; }
        if (t.Passes && ++_retries <= 40) { _ear.Listen(); return; } // it gives up after a while without a word; so does the count below, with the microphone
        Failed?.Invoke(t);
    }
    void OnBroken(string why) => Failed?.Invoke(new SpeechTrouble("The microphone went away", why));
}
