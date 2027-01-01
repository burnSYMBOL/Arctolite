using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Arctolite.UI.Apps.AI;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// Speech for Arctolite Translate: reading aloud with macOS' own voices — the one chosen for the language, else the best
/// one on this Mac — and listening with Apple's recognition, only in languages whose model is on this Mac (nothing said is
/// ever sent). Used by the Translate tab and Conversation mode. Arctolite AI's speech files do the work.
/// </summary>
sealed class TranslateVoice : IDisposable
{
    object? _owner; Speaker? _s;
    // (Made with the first reading: Apple's speech classes aren't loaded before that.)
    Speaker _speaker { get { if (_s is null) { _s = SpeechIO.Speaker; _s.SpeakingChanged += OnSpeaking; } return _s; } }

    void OnSpeaking(bool on) { if (_owner is not { } o) return; if (!on) _owner = null; SpeakingChanged?.Invoke(on, o); }

    /// <summary>Reading started (true) or ended (false), with what's being read.</summary>
    public event Action<bool, object?>? SpeakingChanged;
    public bool IsSpeaking => _owner is not null && _speaker.IsSpeaking;
    public object? Owner => IsSpeaking ? _owner : null;

    // ───────── what this Mac can say and hear ─────────

    static IReadOnlyList<MacVoice> _voices = []; static IReadOnlyList<HeardLanguage> _heard = []; static Task? _looking;
    /// <summary>The voices and the languages are known (asking macOS takes about half a second, so it's done once, on the side).</summary>
    public static bool Known { get; private set; }
    /// <summary>What's known changed (UI thread).</summary>
    public static event Action? KnownChanged;
    /// <summary>Asks macOS which voices and recognition languages are here; again only with <paramref name="again"/> (after System Settings were open).</summary>
    public static Task LookAsync(bool again = false)
    {
        if (_looking is { IsCompleted: false } busy) return busy; if (Known && !again) return Task.CompletedTask; return _looking = Look();
        static async Task Look()
        {
            try { var s = SpeechIO.System; var v = await s.ReadVoicesAsync(); var h = await s.LanguagesAsync(); bool changed = !Known || !v.SequenceEqual(_voices) || !h.SequenceEqual(_heard); _voices = v; _heard = h; Known = true; if (changed) KnownChanged?.Invoke(); }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { Log.Warn("Speech library: " + ex.Message); }
        }
    }
    internal static void Forget() { _voices = []; _heard = []; Known = false; _looking = null; }

    /// <summary>The voices for a language, the best first.</summary>
    public static List<MacVoice> VoicesFor(string code)
    {
        var tag = TranslateLanguages.SpeechTag(code); static bool Plain(MacVoice v) => v.Id.Contains(".eloquence.", StringComparison.Ordinal) || v.Id.Contains("speech.synthesis.voice", StringComparison.Ordinal);
        return _voices.Where(v => TranslateLanguages.SpeechMatches(v.Language, code)).OrderBy(Plain).ThenByDescending(v => v.Quality).ThenByDescending(v => v.Language.Equals(tag, StringComparison.OrdinalIgnoreCase)).ThenBy(v => v.Name, StringComparer.CurrentCulture).ToList();
    }
    /// <summary>The voice that reads a language (null when this Mac has none for it): the chosen one, else macOS' own choice among the best.</summary>
    public static MacVoice? VoiceFor(string code)
    {
        var all = VoicesFor(code); if (all.Count == 0) return null; if (TranslateApp.Settings.Voices.GetValueOrDefault(code) is { } id && all.FirstOrDefault(v => v.Id == id) is { } chosen) return chosen;
        var usual = SpeechIO.System.UsualVoice(TranslateLanguages.SpeechTag(code)); return all.FirstOrDefault(v => v.Id == usual && v.Quality == all[0].Quality) ?? all[0];
    }
    public static bool CanSpeak(string code) => VoiceFor(code) is not null;
    /// <summary>"Anna · Premium".</summary>
    public static string Label(MacVoice v) => v.Name.Split(" (")[0] + (SpeechNames.Quality(v.Quality) is { Length: > 0 } q ? " · " + q : "");

    /// <summary>The recognition language for a language ("de-DE"), null when its model isn't on this Mac. In the Mac's own region first.</summary>
    public static string? HeardAs(string code) => TranslateLanguages.RankSpeechTags(_heard.Where(h => h.Here).Select(h => h.Id).OrderByDescending(t => t == SpeechNames.Mine), code) is var r && TranslateLanguages.SpeechMatches(SpeechNames.Mine, code) && r.Contains(SpeechNames.Mine) ? SpeechNames.Mine : r.FirstOrDefault();
    /// <summary>Apple can recognise this language, once macOS has downloaded its model.</summary>
    public static bool CouldHear(string code) => _heard.Any(h => TranslateLanguages.SpeechMatches(h.Id, code));

    // ───────── reading aloud ─────────

    /// <summary>Reads <paramref name="text"/> aloud in <paramref name="code"/>. Returns a message when there's no voice for it.</summary>
    public string? Speak(string text, string code, object owner, MacVoice? with = null)
    {
        Stop();
        if (string.IsNullOrWhiteSpace(text)) return null;
        if ((with ?? VoiceFor(code)) is not { } voice) return $"This Mac has no {TranslateLanguages.Name(code)} voice yet. macOS may offer one in System Settings › Accessibility › Spoken Content.";
        _owner = owner; AIApp.Prefs.SpeechSpeed = TranslateApp.Settings.SpeechRate;
        _speaker.SpeakAll(text, owner, voice.Id);
        return null;
    }
    public void Stop() { if (_owner is not null) _speaker.Stop(); }
    public void Dispose() { Stop(); if (_s is not null) _s.SpeakingChanged -= OnSpeaking; }

    // ───────── listening ─────────

    /// <summary>A listener for one turn in <paramref name="code"/>. Asks macOS for the microphone the first time; throws a <see cref="SpeechTrouble"/> in this app's words when something's missing.</summary>
    public static async Task<Dictation> DictationAsync(string code)
    {
        await LookAsync(); var s = SpeechIO.System; var name = TranslateLanguages.Name(code);
        if (HeardAs(code) is not { } tag || !await Task.Run(() => s.OnThisMac(tag)))
            throw CouldHear(code) ? new SpeechTrouble($"{name} isn't on this Mac yet", $"Translate only recognises speech on this Mac, and macOS hasn't downloaded {name} for that. Turn on Dictation in System Settings › Keyboard and add {name} there; macOS then downloads it. Until then you can type.", SpeechTrouble.Dictation)
                : new SpeechTrouble($"This Mac can't listen in {name}", $"macOS has no speech recognition for {name}. Type instead.");
        if ((s.Recognition is Access.NotAsked ? await s.AskAsync(false) : s.Recognition) != Access.Yes) throw new SpeechTrouble("Speech recognition is off for Translate", "Your words are recognised on this Mac and never sent anywhere. Switch Arctolite Translate on under Privacy & Security › Speech Recognition.", SpeechTrouble.Recognition);
        if ((s.Microphone is Access.NotAsked ? await s.AskAsync(true) : s.Microphone) != Access.Yes) throw new SpeechTrouble("The microphone is off for Translate", "macOS asks each app once. To speak, switch Arctolite Translate on under Privacy & Security › Microphone. It only listens after you click a microphone.", SpeechTrouble.Microphone);
        return new Dictation(tag);
    }
}

/// <summary>Listens once: until there's a pause, nobody says anything, or it's stopped. UI thread.</summary>
sealed class Dictation(string tag)
{
    Listener? _l; readonly TaskCompletionSource<string> _done = new(TaskCreationOptions.RunContinuationsAsynchronously); bool _stopped;
    /// <summary>The microphone is open.</summary>
    public event Action? Listening; public event Action<string>? Partial;
    public async Task<string> ListenAsync()
    {
        if (_stopped) return "";
        var l = _l = new Listener(SpeechIO.System.Ear, VadSettings.Dictation with { SilenceMs = 1200, NoSpeechTimeoutMs = 8000 });
        l.Partial += p => Partial?.Invoke(p); l.Utterance += t => _done.TrySetResult(t); l.Silence += () => _done.TrySetResult(""); l.Failed += t => _done.TrySetException(t);
        await l.OpenAsync(tag, cancelEcho: false);
        try { if (!_stopped) { l.SetMode(ListenMode.Listen); Listening?.Invoke(); } else _done.TrySetResult(""); return (await _done.Task).Trim(); } finally { await l.CloseAsync(); }
    }
    /// <summary>That was all: what was heard so far is the answer.</summary>
    public void Stop() { if (_stopped) return; _stopped = true; _l?.EndNow(); }
    /// <summary>Nobody wants the answer any more: the microphone closes right away.</summary>
    public void Drop() { _stopped = true; _done.TrySetResult(""); }
}
