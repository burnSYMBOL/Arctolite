namespace Arctolite.Core.Apps.AI;

/// <summary>How voice activity is judged (all times in milliseconds of audio, not wall-clock time).</summary>
public sealed record VadSettings
{
    /// <summary>Silence after speech that ends an utterance (voice chat: 0.8 s; dictation: 1.5 s).</summary>
    public int SilenceMs { get; init; } = 800;
    /// <summary>Voiced audio needed before it counts as speech (coughs and clicks are shorter).</summary>
    public int MinSpeechMs { get; init; } = 200;
    /// <summary>Give up when nothing is said for this long (0 = wait for ever).</summary>
    public int NoSpeechTimeoutMs { get; init; }
    /// <summary>An utterance ends after this long however it goes on (0 = no limit).</summary>
    public int MaxUtteranceMs { get; init; } = 30_000;
    /// <summary>The lowest level that counts as a voice (16-bit RMS), whatever the room's noise.</summary>
    public double MinThreshold { get; init; } = 420;
    /// <summary>A voice is this many times louder than the room's noise floor.</summary>
    public double NoiseFactor { get; init; } = 2.8;
    /// <summary>Frames at the start used to learn the noise floor.</summary>
    public int CalibrationFrames { get; init; } = 3;
    /// <summary>Barge-in (talking over the voice) needs this many times the noise floor…</summary>
    public double BargeInFactor { get; init; } = 4.5;
    /// <summary>…held for this long.</summary>
    public int BargeInMs { get; init; } = 350;

    public static VadSettings VoiceChat(int silenceMs) => new() { SilenceMs = Math.Clamp(silenceMs, 300, 4000) };
    public static VadSettings Dictation => new() { SilenceMs = 1500, NoSpeechTimeoutMs = 8000, MaxUtteranceMs = 60_000 };
    /// <summary>Push to talk: only releasing the button ends it.</summary>
    public static VadSettings Hold => new() { SilenceMs = int.MaxValue, NoSpeechTimeoutMs = 0, MaxUtteranceMs = 120_000 };
}

public enum VadEvent { None, SpeechStarted, EndOfSpeech, NoSpeech, BargeIn }

/// <summary>
/// End-of-speech detection from the microphone level (RMS per frame) plus the recogniser's partial results: speech
/// starts after <see cref="VadSettings.MinSpeechMs"/> of voice (or as soon as words are recognised) and ends after
/// <see cref="VadSettings.SilenceMs"/> without either. The noise floor is learnt at the start and follows the room
/// slowly while nobody speaks. In <see cref="BargeInMode"/> it only watches for someone talking over the voice
/// (louder and longer than normal speech detection, so a cough doesn't interrupt). Not thread-safe; feed it from the
/// audio thread.
/// </summary>
public sealed class VoiceActivityDetector
{
    VadSettings _s;
    int _frames;
    double _noise;
    int _voicedMs, _silenceMs, _elapsedMs, _utteranceMs, _bargeMs;
    bool _speaking;
    readonly Queue<(double rms, int ms)> _window = new();
    int _windowMs;
    const int WindowMs = 1500;

    public VoiceActivityDetector(VadSettings? settings = null) => _s = settings ?? new VadSettings();

    public VadSettings Settings { get => _s; set => _s = value; }
    public bool InSpeech => _speaking;
    public double NoiseFloor => _noise;
    /// <summary>Only report <see cref="VadEvent.BargeIn"/> (while the assistant is speaking).</summary>
    public bool BargeInMode { get; private set; }

    public double Threshold => Math.Max(_s.MinThreshold, _noise * _s.NoiseFactor);
    double BargeThreshold => Math.Max(_s.MinThreshold * 2.5, _noise * _s.BargeInFactor);

    /// <summary>Starts a new utterance (keeps the learnt noise floor).</summary>
    public void Reset(bool bargeIn = false)
    {
        BargeInMode = bargeIn;
        _voicedMs = _silenceMs = _elapsedMs = _utteranceMs = _bargeMs = 0;
        _speaking = false;
    }

    /// <summary>
    /// One frame of audio: its RMS level (16-bit scale), its length, and whether the recogniser's words changed
    /// during it (Vosk's partial result grew).
    /// </summary>
    public VadEvent Feed(double rms, int frameMs, bool wordsChanged = false)
    {
        if (frameMs <= 0) return VadEvent.None;
        if (_frames < _s.CalibrationFrames)
        {
            // The first frames teach the noise floor (a loud start doesn't: clamp it).
            _noise = (_noise * _frames + Math.Min(rms, _s.MinThreshold / _s.NoiseFactor * 2)) / (_frames + 1);
            _frames++;
        }
        _elapsedMs += frameMs;

        if (BargeInMode)
        {
            if (rms > BargeThreshold) { _bargeMs += frameMs; if (_bargeMs >= _s.BargeInMs) { _bargeMs = 0; return VadEvent.BargeIn; } }
            else _bargeMs = Math.Max(0, _bargeMs - frameMs);
            return VadEvent.None;
        }

        // Minimum statistics: the quietest frame of the last 1.5 s is the room (speech always has gaps). The floor
        // falls quickly and rises slowly, so a fan or traffic that starts later stops counting as a voice.
        _window.Enqueue((rms, frameMs));
        _windowMs += frameMs;
        while (_windowMs > WindowMs && _window.Count > 1) _windowMs -= _window.Dequeue().ms;
        double quietest = _window.Min(w => w.rms);
        _noise += (quietest - _noise) * (quietest > _noise ? 0.05 : 0.3);

        bool voiced = rms > Threshold;

        if (!_speaking)
        {
            _voicedMs = voiced ? _voicedMs + frameMs : Math.Max(0, _voicedMs - frameMs / 2);
            if (_voicedMs >= _s.MinSpeechMs || wordsChanged)
            {
                _speaking = true;
                _silenceMs = 0;
                _utteranceMs = _voicedMs;
                return VadEvent.SpeechStarted;
            }
            if (_s.NoSpeechTimeoutMs > 0 && _elapsedMs >= _s.NoSpeechTimeoutMs) return VadEvent.NoSpeech;
            return VadEvent.None;
        }

        _utteranceMs += frameMs;
        _silenceMs = voiced || wordsChanged ? 0 : _silenceMs + frameMs;
        if (_silenceMs >= _s.SilenceMs || _s.MaxUtteranceMs > 0 && _utteranceMs >= _s.MaxUtteranceMs)
        {
            _speaking = false;
            _voicedMs = _silenceMs = _utteranceMs = 0;
            return VadEvent.EndOfSpeech;
        }
        return VadEvent.None;
    }

    /// <summary>RMS of 16-bit little-endian mono PCM.</summary>
    public static double Rms(ReadOnlySpan<byte> pcm)
    {
        int n = pcm.Length / 2;
        if (n == 0) return 0;
        double sum = 0;
        for (int i = 0; i < n; i++) { short s = (short)(pcm[2 * i] | pcm[2 * i + 1] << 8); sum += s * (double)s; }
        return Math.Sqrt(sum / n);
    }

    /// <summary>A level 0..1 for meters and the voice chat orb (roughly logarithmic, like hearing).</summary>
    public static double Level(double rms) => rms <= 50 ? 0 : Math.Clamp(Math.Log10(rms / 50) / Math.Log10(8000 / 50.0), 0, 1);
}
