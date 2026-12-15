using Arctolite.Core.Apps.AI;
using Arctolite.Core.Speech;
using Arctolite.UI.Apps.AI;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Arctolite.UI.Voices;

/// <summary>
/// One reader that speaks with any voice: a natural (Piper) voice or a Windows voice, switched with <see cref="Use"/>
/// before a reading. It is an <see cref="ISpeaker"/> (Arctolite AI's speech queue), so sentences stream in the same
/// way everywhere; its events come from whichever voice is in use. Create and use it on the UI thread.
/// </summary>
internal sealed class VoicePlayer : ISpeaker
{
    WindowsSpeaker? _windows;
    PiperSpeaker? _piper;
    KokoroSpeaker? _kokoro;
    ISpeaker? _current;

    public event Action<bool>? SpeakingChanged;
    public event Action<SpeechProgress?>? Progress;
    public event Action<string>? Failed;

    /// <summary>The voice the next reading uses.</summary>
    public VoiceOption? Voice { get; private set; }
    public bool IsSpeaking => _current?.IsSpeaking == true;
    public object? Owner => _current?.Owner;
    public SpeechProgress? Current => _current?.Current;

    /// <summary>Chooses the voice (and speed: 1 = normal) for the next reading. Stops a reading in the other voice.</summary>
    public void Use(VoiceOption voice, double rate, double pitch = 1)
    {
        ISpeaker next;
        if (voice.Kind == VoiceKind.Piper)
        {
            var p = _piper ??= Hook(new PiperSpeaker());
            p.Configure(voice.Key, rate);
            next = p;
        }
        else if (voice.Kind == VoiceKind.Kokoro)
        {
            var k = _kokoro ??= Hook(new KokoroSpeaker());
            k.Configure(voice.Key, rate);
            next = k;
        }
        else
        {
            var w = _windows ??= Hook(new WindowsSpeaker());
            w.Configure(voice.Key, rate, pitch);
            next = w;
        }
        var old = _current;
        _current = next;
        Voice = voice;
        if (old is not null && !ReferenceEquals(old, next)) old.Stop(); // its "stopped" isn't this reader's any more
    }

    T Hook<T>(T s) where T : ISpeaker
    {
        s.SpeakingChanged += on => { if (ReferenceEquals(s, _current)) SpeakingChanged?.Invoke(on); };
        s.Progress += p => { if (ReferenceEquals(s, _current)) Progress?.Invoke(p); };
        s.Failed += m => { if (ReferenceEquals(s, _current)) Failed?.Invoke(m); };
        return s;
    }

    ISpeaker Speaker()
    {
        if (_current is not null) return _current;
        // Nothing chosen: Windows' default voice.
        _current = _windows ??= Hook(new WindowsSpeaker());
        return _current;
    }

    public void Begin(object? owner) => Speaker().Begin(owner);
    public void Enqueue(SpokenSentence sentence) => _current?.Enqueue(sentence);
    public void EndOfText() => _current?.EndOfText();
    public void Stop() { _windows?.Stop(); _piper?.Stop(); _kokoro?.Stop(); }

    public async Task StopAsync()
    {
        _windows?.Stop();
        _kokoro?.Stop();
        if (_piper is not null) await _piper.StopAsync();
    }

    /// <summary>Reads a short text (a sample) with a voice.</summary>
    public void Say(VoiceOption voice, string text, double rate, object? owner = null)
    {
        Use(voice, rate);
        this.SpeakAll(text, owner ?? this);
    }

    public void Dispose()
    {
        _windows?.Dispose();
        _piper?.Dispose();
        _kokoro?.Dispose();
        _windows = null;
        _piper = null;
        _kokoro = null;
        _current = null;
    }
}

/// <summary>Plays a natural voice's sample recording from Hugging Face before it's downloaded (streamed, not saved).</summary>
internal static class VoiceSample
{
    static MediaPlayer? _player;
    static string? _playing;

    /// <summary>The voice whose sample is playing (null when none).</summary>
    public static string? Playing => _playing;
    public static event Action? Changed;

    public static void Play(NaturalVoice v) => Play(v.Key, VoiceCatalog.SampleUrl(v));

    /// <summary>Plays a sample recording (<paramref name="key"/> is what <see cref="Playing"/> reports while it plays).</summary>
    public static void Play(string key, string url)
    {
        Stop();
        try
        {
            var p = _player ??= MakePlayer();
            p.Source = MediaSource.CreateFromUri(new Uri(url));
            p.Play();
            _playing = key;
        }
        catch (Exception ex) { Arctolite.Services.Log.Info("Voice sample: " + ex.Message); _playing = null; }
        Changed?.Invoke();
    }

    static MediaPlayer MakePlayer()
    {
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var p = new MediaPlayer { AutoPlay = false, AudioCategory = MediaPlayerAudioCategory.Speech };
        p.CommandManager.IsEnabled = false;
        // 3.19: let go of the audio output as soon as a sample ends (it was kept open until the next one).
        p.MediaEnded += (_, _) => ui.BeginInvoke(() => { _playing = null; try { p.Source = null; } catch { } Changed?.Invoke(); });
        p.MediaFailed += (_, e) => ui.BeginInvoke(() => { Arctolite.Services.Log.Info("Voice sample: " + e.ErrorMessage); _playing = null; Changed?.Invoke(); });
        return p;
    }

    public static void Stop()
    {
        if (_player is null || _playing is null) return;
        try { _player.Pause(); _player.Source = null; } catch { }
        _playing = null;
        Changed?.Invoke();
    }
}
