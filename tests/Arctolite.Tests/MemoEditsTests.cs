using Arctolite.Core.Apps.Memos;
using Xunit;

namespace Arctolite.Tests;

public class MemoEditsTests
{
    static MemoTranscript Said(params (string W, double S, double E, int P)[] w) => new() { Speakers = w.Select(x => x.P).Distinct().Count(), Words = w.Select(x => new TranscriptWord { Word = x.W, Start = x.S, End = x.E, Speaker = x.P }).ToList() };
    static readonly MemoTranscript T = Said(("one", 1, 1.4, 1), ("two", 3, 3.4, 1), ("three", 5, 5.4, 2), ("four", 8, 8.4, 2));

    [Fact] public void Trimming_keeps_and_shifts_the_words()
    {
        var t = MemoEdits.Words(T, MemoEdits.Trim(2.5, 6)); Assert.Equal(["two", "three"], t.Words.Select(w => w.Word)); Assert.Equal(0.5, t.Words[0].Start, 6); Assert.Equal(2.9, t.Words[1].End, 6); Assert.Equal(2, t.Speakers);
        var one = MemoEdits.Words(T, MemoEdits.Trim(4, 9)); Assert.Equal(1, one.Speakers); Assert.All(one.Words, w => Assert.Equal(1, w.Speaker));
    }
    [Fact] public void Deleting_a_part_closes_the_gap()
    {
        var p = MemoEdits.Delete(2.5, 6, 10); Assert.Equal(6.5, MemoEdits.Length(p), 6); var t = MemoEdits.Words(T, p); Assert.Equal(["one", "four"], t.Words.Select(w => w.Word)); Assert.Equal(4.5, t.Words[1].Start, 6); Assert.Null(MemoEdits.Where(p, 4)); Assert.Equal(1, MemoEdits.Where(p, 1));
    }
    [Fact] public void Recording_on_and_over()
    {
        var on = MemoEdits.Replace(10, 3, 10); Assert.Equal(2, on.Count); Assert.Equal(13, MemoEdits.Length(on), 6); Assert.Equal(4, MemoEdits.Words(T, on).Words.Count);
        var over = MemoEdits.Replace(2, 2, 10); Assert.Equal(10, MemoEdits.Length(over), 6); Assert.Equal(["one", "three", "four"], MemoEdits.Words(T, over).Words.Select(w => w.Word));
        var past = MemoEdits.Replace(9, 4, 10); Assert.Equal(13, MemoEdits.Length(past), 6); Assert.Equal(2, past.Count);
    }
    [Fact] public void Marks_and_the_waveform_go_along()
    {
        var m = MemoEdits.Markers([new() { At = 1, Name = "a" }, new() { At = 7, Name = "b" }], MemoEdits.Trim(5, 9)); Assert.Equal("b", Assert.Single(m!).Name); Assert.Equal(2, m![0].At, 6); Assert.Null(MemoEdits.Markers([new() { At = 1 }], MemoEdits.Trim(5, 9)));
        var old = Enumerable.Range(0, 100).Select(i => i / 100f).ToArray(); var p = MemoEdits.Peaks(old, [9, 9], [MemoPiece.Old(0, 1), MemoPiece.New(1), MemoPiece.Old(2, 5)], 10); Assert.Equal(42, p.Length); Assert.Equal(9, p[10]); Assert.Equal(.2f, p[12]);
    }
    [Fact] public void Subtitles_have_numbers_times_and_short_lines()
    {
        var s = TranscriptSubtitles.Srt(T.Words, true); Assert.StartsWith("1\n00:00:01,000 --> 00:00:02,000\nSpeaker 1: one\n\n2\n", s); Assert.Contains("4\n00:00:08,000", s);
        var many = Enumerable.Range(0, 200).Select(i => new TranscriptWord { Word = "word" + i, Start = 3600 + i * .3, End = 3600 + i * .3 + .25, Speaker = 1 }).ToList(); var l = TranscriptSubtitles.Srt(many, false); Assert.Contains("01:00:0", l); Assert.All(l.Split('\n'), x => Assert.True(x.Length <= 50, x)); Assert.Contains("word199", l); Assert.Equal("", TranscriptSubtitles.Srt([], false));
    }
    [Fact] public void Corrected_text_keeps_the_times()
    {
        var w = MemoEdits.Correct(T.Words, "One too, three and four"); Assert.Equal(["One", "too,", "three", "and", "four"], w.Select(x => x.Word)); Assert.Equal(3, w[1].Start, 6); Assert.Equal(5, w[2].Start, 6); Assert.InRange(w[3].Start, 5.3, 8); Assert.Equal(8, w[4].Start, 6); Assert.Equal(2, w[4].Speaker);
        Assert.Empty(MemoEdits.Correct(T.Words, " ")); Assert.Equal(3, MemoEdits.Correct([], "all new words").Count); Assert.Equal(4, MemoEdits.Correct(T.Words, "a b c d").Count);
    }
    [Fact] public void The_plan_cleans_like_the_whole()
    {
        const int rate = 8000; var s = new float[rate * 20]; var r = new Random(3); for (int i = 0; i < s.Length; i++) s[i] = (float)((r.NextDouble() - .5) * .01 + (i / rate % 4 < 2 ? .2 * Math.Sin(i * .3) : 0));
        var plan = new EnhancePlan(rate); for (int i = 0; i < s.Length; i += 777) plan.Add(s.AsSpan(i, Math.Min(777, s.Length - i))); var g = plan.Gains(); var whole = Enhance.Process(s, rate); Assert.Equal(1000, g.Length);
        for (int f = 5; f < 990; f += 7) { double a = 0, b = 0; for (int i = f * 160; i < f * 160 + 160; i++) { a += Math.Abs(s[i] * g[f]); b += Math.Abs(whole[i]); } Assert.InRange(a / b, .97, 1.03); }
        Assert.Empty(new EnhancePlan(rate).Gains());
    }
}
