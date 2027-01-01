using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Memos;

// NO UI here: compiled into the tests.

/// <summary>One stretch of an edited recording: from the old one (where it began there), or new sound (null).</summary>
public readonly record struct MemoPiece(double? From, double Length)
{
    public static MemoPiece Old(double from, double to) => new(from, Math.Max(0, to - from));
    public static MemoPiece New(double length) => new(null, Math.Max(0, length));
}

/// <summary>
/// An edit as a list of stretches (trimmed, cut in the middle, recorded on, replaced), and what goes with the sound: the
/// transcript's words, the marks and the waveform move along, so none of them is lost.
/// </summary>
public static class MemoEdits
{
    public static List<MemoPiece> Trim(double a, double b) => [MemoPiece.Old(a, b)];
    public static List<MemoPiece> Delete(double a, double b, double length) => Tidy([MemoPiece.Old(0, a), MemoPiece.Old(b, length)]);
    /// <summary>New sound at a place, over what was there (at the end: added).</summary>
    public static List<MemoPiece> Replace(double at, double added, double length) => Tidy([MemoPiece.Old(0, Math.Min(at, length)), MemoPiece.New(added), MemoPiece.Old(Math.Min(length, at + added), length)]);
    static List<MemoPiece> Tidy(List<MemoPiece> p) { p.RemoveAll(x => x.Length < 0.02); return p; }
    public static double Length(IReadOnlyList<MemoPiece> p) => p.Sum(x => x.Length);

    /// <summary>Where a moment of the old recording is in the new one (null: it's gone).</summary>
    public static double? Where(IReadOnlyList<MemoPiece> pieces, double at)
    {
        double start = 0; foreach (var p in pieces) { if (p.From is { } f && at >= f - 1e-6 && at <= f + p.Length + 1e-6) return start + Math.Clamp(at - f, 0, p.Length); start += p.Length; } return null;
    }

    /// <summary>The words that are still there, at their new times.</summary>
    public static MemoTranscript Words(MemoTranscript t, IReadOnlyList<MemoPiece> pieces)
    {
        var o = new MemoTranscript { Version = t.Version }; double start = 0;
        foreach (var p in pieces)
        {
            if (p.From is { } f) foreach (var w in t.Words) if ((w.Start + w.End) / 2 is var mid && mid >= f && mid < f + p.Length) o.Words.Add(new TranscriptWord { Word = w.Word, Speaker = w.Speaker, Start = start + Math.Max(0, w.Start - f), End = start + Math.Min(p.Length, w.End - f) });
            start += p.Length;
        }
        var who = o.Words.Select(w => w.Speaker).Where(s => s > 0).Distinct().ToList(); o.Speakers = Math.Max(1, who.Count);
        if (who.Count == 1) foreach (var w in o.Words) w.Speaker = 1; return o;
    }

    public static List<MemoMarker>? Markers(IReadOnlyList<MemoMarker>? m, IReadOnlyList<MemoPiece> pieces)
    {
        var l = m?.Select(x => (x, At: Where(pieces, x.At))).Where(x => x.At is not null).Select(x => new MemoMarker { At = x.At!.Value, Name = x.x.Name }).OrderBy(x => x.At).ToList(); return l is { Count: > 0 } ? l : null;
    }

    public static float[] Peaks(float[] old, float[] added, IReadOnlyList<MemoPiece> pieces, int perSecond = Waveform.PerSecond)
    {
        var o = new List<float>(); foreach (var p in pieces) if (p.From is { } f) { int a = Math.Clamp((int)Math.Round(f * perSecond), 0, old.Length); o.AddRange(old.AsSpan(a, Math.Clamp((int)Math.Round(p.Length * perSecond), 0, old.Length - a))); } else o.AddRange(added); return o.ToArray();
    }

    /// <summary>
    /// The text was corrected by hand: words that stayed keep their times, new ones share the time of what they stand in
    /// for (or squeeze in between their neighbours).
    /// </summary>
    public static List<TranscriptWord> Correct(IReadOnlyList<TranscriptWord> words, string text)
    {
        var now = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries); int n = words.Count, m = now.Length; var o = new List<TranscriptWord>(m); if (m == 0) return o;
        static string Key(string w) => w.Trim('.', ',', '?', '!', ';', ':', '…', '"', '“', '”').ToLowerInvariant();
        var a = words.Select(w => Key(w.Word)).ToArray(); var b = now.Select(Key).ToArray(); var pair = new int[m]; Array.Fill(pair, -1);
        // What's the same at both ends, then the longest common words between (the usual way of comparing texts).
        int head = 0; while (head < n && head < m && a[head] == b[head]) { pair[head] = head; head++; } int tail = 0; while (tail < n - head && tail < m - head && a[n - 1 - tail] == b[m - 1 - tail]) { pair[m - 1 - tail] = n - 1 - tail; tail++; }
        int p = n - head - tail, q = m - head - tail;
        if ((long)p * q is > 0 and < 25_000_000)
        {
            var l = new int[p + 1, q + 1]; for (int i = p - 1; i >= 0; i--) for (int j = q - 1; j >= 0; j--) l[i, j] = a[head + i] == b[head + j] ? l[i + 1, j + 1] + 1 : Math.Max(l[i + 1, j], l[i, j + 1]);
            for (int i = 0, j = 0; i < p && j < q;) if (a[head + i] == b[head + j]) pair[head + j++] = head + i++; else if (l[i + 1, j] >= l[i, j + 1]) i++; else j++;
        }
        for (int j = 0; j < m;)
        {
            if (pair[j] is >= 0 and var k) { var w = words[k]; o.Add(new TranscriptWord { Word = now[j++], Start = w.Start, End = w.End, Speaker = w.Speaker }); continue; }
            int e = j; while (e < m && pair[e] < 0) e++; int before = j > 0 ? pair[j - 1] : -1, after = e < m ? pair[e] : n; double from, to; int who;
            if (after - before > 1) { from = words[before + 1].Start; to = words[after - 1].End; who = words[before + 1].Speaker; }
            else { from = before >= 0 ? words[before].End : 0; to = after < n ? words[after].Start : from + 0.3 * (e - j); who = before >= 0 ? words[before].Speaker : after < n ? words[after].Speaker : 1; }
            double step = Math.Max(0, to - from) / (e - j); for (int i = 0; j < e; i++, j++) o.Add(new TranscriptWord { Word = now[j], Start = from + i * step, End = from + (i + 1) * step, Speaker = who });
        }
        return o;
    }
}

/// <summary>A transcript as subtitles (.srt): lines of a readable length with their times.</summary>
public static class TranscriptSubtitles
{
    public static string Srt(IReadOnlyList<TranscriptWord> words, bool speakers, double end = double.MaxValue)
    {
        var b = new StringBuilder(); int n = 0;
        foreach (var (first, last) in Lines(words))
        {
            double to = Math.Max(words[last].End, words[first].Start + 1); if (last + 1 < words.Count) to = Math.Min(to, Math.Max(words[first].Start + 0.1, words[last + 1].Start)); to = Math.Min(to, Math.Max(end, words[first].Start + 0.1));
            var text = string.Join(' ', Enumerable.Range(first, last - first + 1).Select(i => words[i].Word)); if (text.Length > 42) { int cut = text.LastIndexOf(' ', Math.Min(text.Length - 1, text.Length / 2 + 8)); if (cut > 0) text = text[..cut] + "\n" + text[(cut + 1)..]; }
            b.Append(++n).Append('\n').Append(Time(words[first].Start)).Append(" --> ").Append(Time(to)).Append('\n').Append(speakers ? $"Speaker {words[first].Speaker}: " : "").Append(text).Append("\n\n");
        }
        return b.ToString();
    }
    /// <summary>Broken at the end of a sentence, a pause, another speaker, or when it gets long.</summary>
    static IEnumerable<(int First, int Last)> Lines(IReadOnlyList<TranscriptWord> w)
    {
        int first = 0, length = 0; for (int i = 0; i < w.Count; i++) { length += w[i].Word.Length + 1; if (i + 1 < w.Count && w[i + 1].Speaker == w[i].Speaker && w[i + 1].Start - w[i].End < 0.8 && w[i + 1].End - w[first].Start < 6 && length + w[i + 1].Word.Length < 80 && !(length > 20 && w[i].Word.Length > 0 && ".?!".Contains(w[i].Word[^1]))) continue; yield return (first, i); first = i + 1; length = 0; }
    }
    static string Time(double s) { var t = TimeSpan.FromMilliseconds(Math.Round(Math.Max(0, s) * 1000)); return string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}"); }
}

/// <summary>
/// <see cref="Enhance"/> for recordings of any length: the sound is only listened to once (a loudness and a highest point for
/// every 20 ms are kept), and comes out as how loud each of those is to be played.
/// </summary>
public sealed class EnhancePlan(int sampleRate)
{
    public const int PerSecond = 50; readonly int _frame = Math.Max(1, sampleRate / PerSecond); readonly List<float> _rms = new(), _peak = new(); double _sum; float _most; int _n;
    public void Add(ReadOnlySpan<float> s) { foreach (var v in s) { _sum += v * (double)v; _most = Math.Max(_most, Math.Abs(v)); if (++_n == _frame) End(); } }
    void End() { _rms.Add((float)Math.Sqrt(_sum / Math.Max(1, _n))); _peak.Add(_most); _sum = 0; _most = 0; _n = 0; }
    public float[] Gains(double targetPeak = 0.89, double gateReduction = 0.15)
    {
        if (_n > 0) End(); var g = new float[_rms.Count]; if (g.Length == 0) return g; Array.Fill(g, 1f); var sorted = _rms.ToArray(); Array.Sort(sorted); double floor = sorted[Math.Min(sorted.Length - 1, sorted.Length / 10)], loud = sorted[Math.Min(sorted.Length - 1, sorted.Length * 9 / 10)];
        if (loud > floor * 3 && loud > 1e-4) { double open = floor * 2.5, gain = 1; for (int i = 0; i < g.Length; i++) { double want = _rms[i] >= open ? 1 : gateReduction; gain += (want - gain) * (want > gain ? 0.5 : 0.08); g[i] = (float)gain; } }
        double most = 0; for (int i = 0; i < g.Length; i++) most = Math.Max(most, _peak[i] * g[i]); if (most > 1e-4) { double all = Math.Min(targetPeak / most, 20); for (int i = 0; i < g.Length; i++) g[i] = (float)(g[i] * all); } return g;
    }
}
