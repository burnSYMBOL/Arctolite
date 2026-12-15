namespace Arctolite.Core.Apps.AI;

/// <summary>How <see cref="UtteranceSegmenter"/> cuts the microphone's audio (milliseconds of audio).</summary>
public sealed record SegmenterSettings
{
    /// <summary>Silence after speech that ends the utterance (int.MaxValue: only Stop ends it, push to talk).</summary>
    public int SilenceMs { get; init; } = 1500;
    /// <summary>A shorter pause inside speech: what was said up to it is recognised and kept (a "piece").</summary>
    public int PauseMs { get; init; } = 450;
    /// <summary>Speech needed before it counts (the VAD's frames, so a click doesn't start an utterance).</summary>
    public int MinSpeechMs { get; init; } = 120;
    /// <summary>Give up when nothing is said for this long (0 = wait for ever).</summary>
    public int NoSpeechTimeoutMs { get; init; }
    /// <summary>An utterance ends after this long however it goes on (0 = no limit).</summary>
    public int MaxUtteranceMs { get; init; }
    /// <summary>A piece is cut here even without a pause (the models read up to ~30 s well).</summary>
    public int MaxPieceMs { get; init; } = 20_000;
    /// <summary>Audio kept before the VAD noticed speech (its first syllable is otherwise clipped).</summary>
    public int PreRollMs { get; init; } = 300;
    /// <summary>Audio kept after the speech in a piece (the last consonant).</summary>
    public int PostRollMs { get; init; } = 200;
    /// <summary>Re-read the piece being spoken this often for live text (0 = no live text).</summary>
    public int PartialEveryMs { get; init; }

    /// <summary>The same timings the Vosk path uses (<see cref="VadSettings"/>), with or without live text.</summary>
    public static SegmenterSettings From(VadSettings v, bool liveText) => new()
    {
        SilenceMs = v.SilenceMs,
        NoSpeechTimeoutMs = v.NoSpeechTimeoutMs,
        MaxUtteranceMs = v.MaxUtteranceMs,
        PauseMs = Math.Min(450, v.SilenceMs),
        PartialEveryMs = liveText ? 700 : 0,
    };
}

[Flags]
public enum SegmentEvents
{
    None = 0,
    SpeechStarted = 1,
    /// <summary>A piece is finished: recognise <see cref="UtteranceSegmenter.LastPiece"/> and keep its text.</summary>
    Piece = 2,
    /// <summary>Time for live text: recognise <see cref="UtteranceSegmenter.OpenPiece"/> (thrown away later).</summary>
    Partial = 4,
    EndOfSpeech = 8,
    NoSpeech = 16,
}

/// <summary>
/// Cuts microphone audio for an offline recogniser (one that reads a finished stretch of audio, like Parakeet or
/// Whisper) from a voice activity detector's yes/no per frame: an utterance starts after <see cref="SegmenterSettings.MinSpeechMs"/>
/// of speech and ends after <see cref="SegmenterSettings.SilenceMs"/> of silence; inside it, every shorter pause closes
/// a "piece" that's recognised once and kept, so a long dictation never re-reads what's done and live text only re-reads
/// the piece being spoken. Positions are milliseconds since the session started (the caller keeps the audio). Pure;
/// feed it from the audio thread.
/// </summary>
public sealed class UtteranceSegmenter
{
    SegmenterSettings _s;
    long _pos, _committed, _pieceStart, _utteranceBegin, _lastPartial;
    int _voicedMs, _silenceMs, _utteranceMs;
    bool _speaking, _pieceOpen;

    public UtteranceSegmenter(SegmenterSettings? settings = null) => _s = settings ?? new SegmenterSettings();

    public SegmenterSettings Settings { get => _s; set => _s = value; }
    public long PositionMs => _pos;
    public bool InSpeech => _speaking;
    /// <summary>The piece just finished (set with <see cref="SegmentEvents.Piece"/>).</summary>
    public (long From, long To) LastPiece { get; private set; }
    /// <summary>The piece being spoken (start with pre-roll → now), when there is one.</summary>
    public (long From, long To)? OpenPiece => _pieceOpen ? (_pieceStart, _pos) : null;
    /// <summary>Audio before this is no longer needed (every piece before it is recognised).</summary>
    public long KeepFromMs => _pieceOpen ? _pieceStart : Math.Max(_committed, _pos - _s.PreRollMs - _s.MinSpeechMs - 100);

    /// <summary>Starts listening for a new utterance (voice chat: after a question was handed over).</summary>
    public void Reset()
    {
        _speaking = _pieceOpen = false;
        _voicedMs = _silenceMs = _utteranceMs = 0;
        _utteranceBegin = _lastPartial = _pos;
        _committed = Math.Max(_committed, _pos);
    }

    /// <summary>One frame: its length and whether the VAD hears speech in it.</summary>
    public SegmentEvents Feed(int frameMs, bool speech)
    {
        if (frameMs <= 0) return SegmentEvents.None;
        _pos += frameMs;
        var ev = SegmentEvents.None;
        if (!_speaking)
        {
            _voicedMs = speech ? _voicedMs + frameMs : 0;
            if (_voicedMs >= _s.MinSpeechMs)
            {
                _speaking = true;
                _silenceMs = 0;
                _utteranceMs = _voicedMs;
                Open(_pos - _voicedMs);
                return SegmentEvents.SpeechStarted;
            }
            if (_s.NoSpeechTimeoutMs > 0 && _pos - _utteranceBegin >= _s.NoSpeechTimeoutMs) return SegmentEvents.NoSpeech;
            return SegmentEvents.None;
        }

        _utteranceMs += frameMs;
        if (speech)
        {
            _silenceMs = 0;
            if (!_pieceOpen) Open(_pos - frameMs);
        }
        else _silenceMs += frameMs;

        if (_pieceOpen && _silenceMs >= _s.PauseMs) ev |= Close(Math.Min(_pos, _pos - _silenceMs + _s.PostRollMs));
        else if (_pieceOpen && _s.MaxPieceMs > 0 && _pos - _pieceStart >= _s.MaxPieceMs)
        {
            ev |= Close(_pos);
            Open(_pos, preRoll: false);
        }
        else if (_pieceOpen && _s.PartialEveryMs > 0 && _pos - _lastPartial >= _s.PartialEveryMs)
        {
            _lastPartial = _pos;
            ev |= SegmentEvents.Partial;
        }

        bool tooLong = _s.MaxUtteranceMs > 0 && _utteranceMs >= _s.MaxUtteranceMs;
        if (_silenceMs >= _s.SilenceMs || tooLong)
        {
            if (_pieceOpen) ev |= Close(_pos);
            _speaking = false;
            _voicedMs = _silenceMs = _utteranceMs = 0;
            _utteranceBegin = _pos;
            ev |= SegmentEvents.EndOfSpeech;
        }
        return ev;
    }

    /// <summary>Stop (or let go of push to talk): the piece being spoken, if any, is finished now.</summary>
    public (long From, long To)? Finish()
    {
        if (!_pieceOpen) return null;
        Close(_pos);
        _speaking = false;
        return LastPiece;
    }

    void Open(long at, bool preRoll = true)
    {
        _pieceOpen = true;
        _pieceStart = Math.Max(_committed, preRoll ? at - _s.PreRollMs : at);
        _pieceStart = Math.Max(0, _pieceStart);
        _lastPartial = _pos;
    }

    SegmentEvents Close(long to)
    {
        _pieceOpen = false;
        to = Math.Max(to, _pieceStart);
        LastPiece = (_pieceStart, to);
        _committed = to;
        return SegmentEvents.Piece;
    }
}

/// <summary>Joins recognised pieces into one text (pure).</summary>
public static class PieceText
{
    /// <summary>The kept pieces plus the live one, separated by single spaces.</summary>
    public static string Join(IEnumerable<string> pieces, string? live = null)
    {
        var parts = pieces.Append(live ?? "").Select(p => p.Trim()).Where(p => p.Length > 0);
        return string.Join(' ', parts);
    }

    /// <summary>
    /// Whisper (and, rarely, any model) "hears" a stock phrase in breath or noise: a piece that's only one of these, or
    /// only punctuation, is dropped.
    /// </summary>
    public static bool IsNoise(string text)
    {
        var t = text.Trim().Trim('.', '!', '?', ',', ' ', '-', '…').ToLowerInvariant();
        return t.Length == 0 || Hallucinations.Contains(t);
    }

    static readonly HashSet<string> Hallucinations = new(StringComparer.Ordinal)
    {
        "you", "thank you", "thanks for watching", "thank you for watching", "bye", "uh", "um", "hmm", "mm", "huh", "[blank_audio]", "(silence)", "[music]",
    };

    /// <summary>
    /// Word times from a transducer's tokens (SentencePiece pieces: a leading space or "▁" starts a word) and their start
    /// times in seconds within the piece. <paramref name="offset"/>: where the piece starts in the recording;
    /// <paramref name="end"/>: where it ends (the last word's end).
    /// </summary>
    public static List<(string Word, double Start, double End)> Words(IReadOnlyList<string> tokens, IReadOnlyList<float> times, double offset, double end)
    {
        var words = new List<(string Word, double Start, double End)>();
        var cur = new System.Text.StringBuilder();
        double start = 0;
        int n = Math.Min(tokens.Count, times.Count);
        for (int i = 0; i < n; i++)
        {
            var tok = tokens[i].Replace('▁', ' ');
            bool starts = tok.StartsWith(' ') || cur.Length == 0;
            if (starts && cur.Length > 0)
            {
                words.Add((cur.ToString(), start, offset + times[i]));
                cur.Clear();
            }
            if (cur.Length == 0) start = offset + times[i];
            cur.Append(tok.Trim());
        }
        if (cur.Length > 0) words.Add((cur.ToString(), start, Math.Max(start, end)));
        return words.Where(w => w.Word.Length > 0).ToList();
    }
}
