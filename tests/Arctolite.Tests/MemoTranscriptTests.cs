using Arctolite.Core.Apps.Memos;

namespace Arctolite.Tests;

public class MemoTranscriptTests
{
    [Fact]
    public void Vosk_word_results_are_read()
    {
        var json = """{"result":[{"conf":1.0,"end":1.02,"start":0.6,"word":"hello"},{"conf":0.9,"end":1.5,"start":1.1,"word":"there"},{"conf":0.5,"end":2,"start":1.6,"word":"[unk]"}],"text":"hello there"}""";
        var w = VoskWords.Parse(json);
        Assert.Equal(2, w.Count);
        Assert.Equal("hello", w[0].Word);
        Assert.Equal(0.6, w[0].Start, 6);
        Assert.Equal(1.5, w[1].End, 6);
        Assert.Empty(VoskWords.Parse("""{"text":"no times"}"""));
        Assert.Empty(VoskWords.Parse("not json"));
    }

    [Fact]
    public void Features_are_measured_in_10ms_frames_across_calls()
    {
        var f = new AudioFeatures(16000);
        // 0.025 s of a loud square wave flipping every sample, in two pieces: two whole frames.
        var pcm = new byte[400 * 2];
        for (int i = 0; i < 400; i++) { short v = (short)(i % 2 == 0 ? 16000 : -16000); pcm[2 * i] = (byte)v; pcm[2 * i + 1] = (byte)(v >> 8); }
        f.Add(pcm.AsSpan(0, 250));
        f.Add(pcm.AsSpan(250));
        Assert.Equal(2, f.Rms.Count);
        Assert.Equal(16000 / 32768.0, f.Rms[0], 3);
        Assert.True(f.Zcr[1] > 0.9);
    }

    static List<TranscriptWord> Words(params (string w, double s, double e)[] list) => list.Select(x => new TranscriptWord { Word = x.w, Start = x.s, End = x.e }).ToList();

    /// <summary>Frames for turns: (start, end, loudness, zero-crossing rate).</summary>
    static (float[] rms, float[] zcr) Frames(double seconds, params (double s, double e, float rms, float zcr)[] turns)
    {
        int n = (int)(seconds * 100);
        var rms = new float[n];
        var zcr = new float[n];
        foreach (var t in turns)
            for (int i = (int)(t.s * 100); i < Math.Min(n, (int)(t.e * 100)); i++) { rms[i] = t.rms; zcr[i] = t.zcr; }
        return (rms, zcr);
    }

    [Fact]
    public void Two_different_voices_taking_turns_are_two_speakers()
    {
        var words = Words(("hi", 0.1, 0.5), ("there", 0.6, 1.0), ("hello", 2.0, 2.5), ("back", 2.6, 3.0), ("how", 4.2, 4.5), ("are", 4.6, 4.9), ("fine", 6.0, 6.6));
        var (rms, zcr) = Frames(7, (0.1, 1.0, 0.30f, 0.05f), (2.0, 3.0, 0.05f, 0.25f), (4.2, 4.9, 0.32f, 0.06f), (6.0, 6.6, 0.06f, 0.24f));
        Assert.Equal(2, Diarizer.Label(words, rms, zcr));
        Assert.Equal(new[] { 1, 1, 2, 2, 1, 1, 2 }, words.Select(w => w.Speaker));
        var turns = TranscriptText.Turns(words);
        Assert.Equal(4, turns.Count);
        Assert.Equal((2, 2, 3), turns[1]);
        Assert.StartsWith("Speaker 1: Hi there.\nSpeaker 2: Hello back.", TranscriptText.Plain(words, true));
    }

    [Fact]
    public void One_voice_is_one_speaker()
    {
        var words = Words(("one", 0.1, 0.5), ("two", 1.5, 2.0), ("three", 3.0, 3.5), ("four", 4.5, 5.0));
        var (rms, zcr) = Frames(6, (0.1, 0.5, 0.20f, 0.10f), (1.5, 2.0, 0.21f, 0.11f), (3.0, 3.5, 0.19f, 0.10f), (4.5, 5.0, 0.20f, 0.105f));
        // Small natural wobbles in one voice aren't a second speaker.
        Assert.Equal(1, Diarizer.Label(words, rms, zcr));
        Assert.All(words, w => Assert.Equal(1, w.Speaker));
        // No pauses at all: one turn, one speaker.
        var flow = Words(("a", 0, 0.3), ("b", 0.4, 0.7), ("c", 0.8, 1.1));
        Assert.Equal(1, Diarizer.Label(flow, rms, zcr));
        Assert.All(flow, w => Assert.Equal(1, w.Speaker));
        // One short interjection isn't enough of a share to be a second speaker.
        var mostly = Words(("long", 0, 9.5), ("hm", 10.5, 10.7));
        var (r2, z2) = Frames(11, (0, 9.5, 0.3f, 0.05f), (10.5, 10.7, 0.05f, 0.3f));
        Assert.Equal(1, Diarizer.Label(mostly, r2, z2));
        Assert.Equal(1, Diarizer.Label(new List<TranscriptWord>(), r2, z2));
    }

    [Fact]
    public void Text_helpers()
    {
        var words = Words(("so", 0, 0.2), ("i", 0.3, 0.4), ("think", 0.5, 0.8), ("i'm", 0.9, 1.0), ("done", 1.1, 1.4));
        Assert.Equal("So I think I'm done.", TranscriptText.Plain(words, false));
        Assert.Equal(-1, TranscriptText.WordAt(words, -0.1));
        Assert.Equal(0, TranscriptText.WordAt(words, 0.1));
        Assert.Equal(2, TranscriptText.WordAt(words, 0.6));
        Assert.Equal(4, TranscriptText.WordAt(words, 99));
        Assert.Equal("Already done.", TranscriptText.Sentence("already done."));
        Assert.Equal("", TranscriptText.Sentence("  "));
        var snip = TranscriptText.Snippet("we talked about the quarterly budget and then went for lunch at noon", "budget", 12);
        Assert.Equal("…the quarterly budget and then went…", snip);
        Assert.Null(TranscriptText.Snippet("nothing here", "budget"));
        Assert.Null(TranscriptText.Snippet(null, "x"));
    }
}
