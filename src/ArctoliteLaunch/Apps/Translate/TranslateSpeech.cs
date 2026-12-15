using Arctolite.Core.Apps.Translate;
using Arctolite.Services;
using Arctolite.Core.Speech;
using Arctolite.UI.Apps.AI;
using Arctolite.UI.Voices;

namespace Arctolite.UI.Apps.Translate;

/// <summary>
/// Speech for Arctolite Translate: reading aloud through the shared voices (<see cref="VoiceLibrary"/>) — the voice
/// chosen for the language in Translate's settings, else a downloaded natural (Piper) voice for it, else a Windows
/// voice — and listening with Vosk (a downloaded model per language, fully offline, x64) or Windows speech
/// recognition in that language. Used by both the Translate tab and Conversation mode.
/// </summary>
sealed class TranslateVoice : IDisposable
{
    readonly VoicePlayer _player = new();
    object? _owner;

    public TranslateVoice()
    {
        // The player forgets its owner before it says it's done: report the one this reading was for.
        _player.SpeakingChanged += on => SpeakingChanged?.Invoke(on, on ? _player.Owner : _owner);
        _player.Failed += msg => Log.Info("Translate speech: " + msg);
    }

    /// <summary>Reading started (true) or ended (false), with what's being read.</summary>
    public event Action<bool, object?>? SpeakingChanged;
    public bool IsSpeaking => _player.IsSpeaking;
    public object? Owner => IsSpeaking ? _owner : null;

    /// <summary>The installed Windows voice for a language (null when there's none).</summary>
    public static WindowsVoice? WindowsVoiceFor(string code)
    {
        var tags = TranslateLanguages.RankSpeechTags(WindowsVoices.All.Select(v => v.Language).Distinct(), code).ToList();
        return tags.Count == 0 ? null : WindowsVoices.All.First(v => v.Language.Equals(tags[0], StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The voice that reads a language now (null when this PC has none for it).</summary>
    public static VoiceOption? VoiceFor(string code) => VoiceLibrary.Resolve(TranslateLanguages.SpeechTag(code), TranslateApp.Settings.Voices);

    public static bool CanSpeak(string code) => VoiceFor(code) is not null;

    /// <summary>
    /// A natural voice to offer for a language: when there's no voice at all, or only a Windows voice that isn't
    /// natural and the user hasn't been asked about this language yet (null otherwise).
    /// </summary>
    public static NaturalVoice? Offer(string code, bool onlyWhenSilent)
    {
        var tag = TranslateLanguages.SpeechTag(code);
        var now = VoiceFor(code);
        if (now is { Downloadable: true } or { Natural: true }) return null;
        if (now is not null && (onlyWhenSilent || TranslateApp.Settings.NaturalVoiceOffered.Contains(VoiceLibrary.LanguageKey(tag)))) return null;
        return VoiceLibrary.Upgrade(tag);
    }

    /// <summary>Reads <paramref name="text"/> aloud in <paramref name="code"/>. Returns a message when there's no voice for it.</summary>
    public string? Speak(string text, string code, object owner)
    {
        Stop();
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (VoiceFor(code) is not { } voice)
            return VoiceCatalog.Suggest(TranslateLanguages.SpeechTag(code)) is { } v
                ? $"There's no {TranslateLanguages.Name(code)} voice on this PC yet. Download {v.Name}, a natural {TranslateLanguages.Name(code)} voice ({VoiceLibrary.Size(VoiceLibrary.DownloadSize(v.Key))})."
                : $"There's no {TranslateLanguages.Name(code)} voice on this PC. Add one in Windows Settings › Time & language › Speech (Manage voices).";
        _owner = owner;
        _player.Use(voice, TranslateApp.Settings.SpeechRate);
        _player.SpeakAll(text, owner);
        return null;
    }

    public void Stop() => _player.Stop();

    public void Dispose() => _player.Dispose();

    // ───────── listening ─────────

    static IReadOnlyList<string>? _recognizerTags;

    /// <summary>The languages Windows' dictation is installed for on this PC ("de-DE", …).</summary>
    public static IReadOnlyList<string> RecognizerTags
    {
        get
        {
            if (_recognizerTags is not null) return _recognizerTags;
            try { _recognizerTags = Windows.Media.SpeechRecognition.SpeechRecognizer.SupportedTopicLanguages.Select(l => l.LanguageTag).ToList(); }
            catch (Exception ex) { Log.Info("Speech recognition languages: " + ex.Message); _recognizerTags = Array.Empty<string>(); }
            return _recognizerTags;
        }
    }

    static bool VoskOffered(string code) => code == TranslateLanguages.Pivot || VoskModels.For(code) is not null;

    /// <summary>
    /// English listens with the shared Accurate speech recognition (Parakeet or Whisper) when that's the choice and
    /// Translate isn't set to Windows; the other languages keep their Vosk models (the Accurate models are English only).
    /// </summary>
    public static bool UsesAccurate(string code) => code == TranslateLanguages.Pivot && TranslateApp.Settings.Listen != ListenPreference.Windows
        && SpeechRecognition.Effective == Arctolite.Core.Speech.SpeechEngine.Accurate;

    static bool VoskReady(string code) => UsesAccurate(code) ? SpeechRecognition.Ready(Arctolite.Core.Speech.SpeechEngine.Accurate) : SpeechAssets.VoskRuntime.IsReady &&
        (code == TranslateLanguages.Pivot ? SpeechAssets.VoskModel.IsReady : TranslateApp.Store.VoskReady(code));

    /// <summary>How this PC would listen to a language right now.</summary>
    public static ListenEngine ListenerFor(string code) => ConversationLogic.ChooseListener(TranslateApp.Settings.Listen,
        TranslateLanguages.RankSpeechTags(RecognizerTags, code).Any(), SpeechAssets.VoskSupported || UsesAccurate(code), VoskReady(code), VoskOffered(code));

    /// <summary>The download that would let this PC listen to a language (Vosk and its model), in bytes.</summary>
    public static long SpeechDownloadSize(string code)
    {
        if (UsesAccurate(code)) return SpeechRecognition.DownloadSize(Arctolite.Core.Speech.SpeechEngine.Accurate);
        long n = SpeechAssets.VoskRuntime.IsReady ? 0 : SpeechAssets.VoskRuntime.Size;
        if (code == TranslateLanguages.Pivot) return n + (SpeechAssets.VoskModel.IsReady ? 0 : SpeechAssets.VoskModel.Size);
        return n + (VoskModels.For(code) is { } m && !TranslateApp.Store.VoskReady(code) ? m.Size : 0);
    }

    /// <summary>A listener for one turn in <paramref name="code"/> (null when this PC can't listen to it yet).</summary>
    public static IDictation? Dictation(string code) => ListenerFor(code) switch
    {
        ListenEngine.Vosk when UsesAccurate(code) => new SherpaDictation(SpeechRecognition.Model),
        ListenEngine.Vosk => new VoskDictation(code == TranslateLanguages.Pivot ? null : TranslateApp.Store.VoskModelDir(code)),
        ListenEngine.Windows => new WindowsDictation(TranslateLanguages.RankSpeechTags(RecognizerTags, code).First()),
        _ => null,
    };
}
