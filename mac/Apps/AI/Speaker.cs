using Arctolite.Core.Apps.AI;

namespace Arctolite.UI.Apps.AI;

/// <summary>What's being read aloud right now: whose text, the sentence, and the word in it (-1: not known).</summary>
internal sealed record SpeechProgress(object Owner, SpokenSentence Sentence, int WordStart, int WordLength);

/// <summary>
/// Reads answers aloud, sentence by sentence: a finished one, or one that's still being written. UI thread only. The voice
/// goes by the text's language unless one was chosen for it.
/// </summary>
internal sealed class Speaker
{
    readonly ISpeechSystem _mac; readonly Queue<SpokenSentence> _waiting = new(); readonly Dictionary<long, SpokenSentence> _given = [];
    long _number; string? _voice; bool _more; string _saidBefore = "";
    public Speaker(ISpeechSystem mac) { _mac = mac; mac.Told += OnTold; }

    public bool IsSpeaking { get; private set; }
    public object? Owner { get; private set; }
    public SpeechProgress? Current { get; private set; }
    public event Action<bool>? SpeakingChanged;
    public event Action<SpeechProgress?>? Progress;
    /// <summary>What the Mac is saying or has just said (to tell its own voice from the user's).</summary>
    public string NowSaying => IsSpeaking ? _saidBefore + " " + Current?.Sentence.Text : "";

    /// <summary>Starts reading for this owner; sentences follow.</summary>
    public void Begin(object owner)
    {
        Stop(); Owner = owner; _more = true; IsSpeaking = true; SpeakingChanged?.Invoke(true);
    }
    public void Enqueue(SpokenSentence s) { if (!IsSpeaking) return; _waiting.Enqueue(s); Give(); }
    /// <summary>No more sentences will come.</summary>
    public void EndOfText() { _more = false; if (IsSpeaking && _waiting.Count == 0 && _given.Count == 0) End(); }
    public void SpeakAll(string markdown, object owner, string? voice = null)
    {
        Begin(owner); if (voice is not null) _voice = voice; var s = new SentenceStream();
        foreach (var x in s.Append(markdown).Concat(s.Complete()).ToList()) _waiting.Enqueue(x);
        if (_voice is null && _waiting.Count > 0) Choose(string.Join(' ', _waiting.Take(6).Select(x => x.Text)));
        _more = false; Give(); if (_given.Count == 0) End();
    }
    /// <summary>Plays a voice's sample recording.</summary>
    public void Play(byte[] sound, object owner) { Begin(owner); _more = false; var n = ++_number; _given[n] = new SpokenSentence(0, "", 0, 0); _mac.Play(n, sound); }
    public void Stop() { if (!IsSpeaking) return; _waiting.Clear(); _given.Clear(); End(); }

    void End()
    {
        _mac.Hush(); // also when all is said: nothing keeps the Mac's sound open
        _voice = null; _saidBefore = ""; IsSpeaking = false; Current = null; Owner = null; Progress?.Invoke(null); SpeakingChanged?.Invoke(false);
    }

    void Choose(string text) => _voice = VoiceFor(_mac, text)?.Id ?? "";
    internal static MacVoice? VoiceFor(ISpeechSystem mac, string text) => VoicePick.For(text.Length < 12 ? "" : mac.LanguageOf(text), AIApp.Prefs.Voice, SpeechNames.Mine, mac.Voices, mac.UsualVoice);

    /// <summary>Two at a time: no gap between sentences, and stopping or another voice takes hold at once.</summary>
    void Give()
    {
        while (_given.Count < 2 && _waiting.TryDequeue(out var s))
        {
            if (_voice is null) Choose(s.Text);
            var n = ++_number; _given[n] = s; _mac.Say(n, s.Text, _voice!, AIApp.Prefs.SpeechSpeed, AIApp.Prefs.SpeechPitch);
        }
    }

    void OnTold(Spoken what, long n, int start, int length)
    {
        if (!IsSpeaking || !_given.TryGetValue(n, out var s)) return; // from before it was stopped
        if (what == Spoken.Done)
        {
            _given.Remove(n); _saidBefore = s.Text; Give();
            if (_given.Count == 0 && _waiting.Count == 0) { if (!_more) End(); else { Current = null; Progress?.Invoke(null); } } // else: waits for the next sentence to be written
            return;
        }
        Current = new SpeechProgress(Owner!, s, start, length); Progress?.Invoke(Current);
    }
}
