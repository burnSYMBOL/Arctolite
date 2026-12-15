using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Arctolite.Core.Apps.Memos;

// NO UI here: compiled into the tests.

/// <summary>A recognised word with its time in the recording (seconds) and its speaker (1, 2; 0 when not guessed).</summary>
public sealed class TranscriptWord
{
    [JsonPropertyName("w")] public string Word { get; set; } = "";
    [JsonPropertyName("s")] public double Start { get; set; }
    [JsonPropertyName("e")] public double End { get; set; }
    [JsonPropertyName("p")] public int Speaker { get; set; }
}

/// <summary>A memo's word-timed transcript (saved beside memos.json, one file per memo).</summary>
public sealed class MemoTranscript
{
    public int Version { get; set; } = 1;
    public List<TranscriptWord> Words { get; set; } = new();
    /// <summary>How many speakers were guessed (1 when the voices couldn't be told apart).</summary>
    public int Speakers { get; set; } = 1;
}

/// <summary>Reading Vosk's results with word times ("result": [{ "word", "start", "end", "conf" }]).</summary>
public static class VoskWords
{
    public static List<TranscriptWord> Parse(string json)
    {
        var list = new List<TranscriptWord>();
        try
        {
            using var d = JsonDocument.Parse(json);
            if (!d.RootElement.TryGetProperty("result", out var r) || r.ValueKind != JsonValueKind.Array) return list;
            foreach (var w in r.EnumerateArray())
            {
                var word = w.TryGetProperty("word", out var x) ? x.GetString() ?? "" : "";
                if (word.Length == 0 || word == "[unk]") continue;
                list.Add(new TranscriptWord
                {
                    Word = word,
                    Start = w.TryGetProperty("start", out var s) ? s.GetDouble() : 0,
                    End = w.TryGetProperty("end", out var e) ? e.GetDouble() : 0,
                });
            }
        }
        catch (JsonException) { }
        return list;
    }
}

/// <summary>Loudness and zero crossings of 10 ms frames of 16-bit mono audio (for guessing speakers).</summary>
public sealed class AudioFeatures
{
    public const int FramesPerSecond = 100;
    readonly int _frame;
    readonly List<float> _rms = new(), _zcr = new();
    double _sum;
    int _n, _crossings;
    short _last;

    public AudioFeatures(int sampleRate = 16000) => _frame = Math.Max(1, sampleRate / FramesPerSecond);

    public IReadOnlyList<float> Rms => _rms;
    public IReadOnlyList<float> Zcr => _zcr;

    /// <summary>Adds little-endian 16-bit samples (any number; frames carry over between calls).</summary>
    public void Add(ReadOnlySpan<byte> pcm16)
    {
        for (int i = 0; i + 1 < pcm16.Length; i += 2)
        {
            short v = (short)(pcm16[i] | (pcm16[i + 1] << 8));
            double f = v / 32768.0;
            _sum += f * f;
            if ((v >= 0) != (_last >= 0)) _crossings++;
            _last = v;
            if (++_n == _frame)
            {
                _rms.Add((float)Math.Sqrt(_sum / _n));
                _zcr.Add(_crossings / (float)_n);
                _sum = 0; _n = 0; _crossings = 0;
            }
        }
    }
}

/// <summary>
/// A simple guess at who's speaking, without a speaker model: the words are cut into turns at pauses, each turn is
/// described by how loud it is and how bright the voice sounds (zero crossings), and the turns are split into two
/// groups. If the groups aren't clearly different, or one is tiny, everyone is "Speaker 1". This is approximate (two
/// similar voices, or one voice moving about, fool it), and the app says so.
/// </summary>
public static class Diarizer
{
    public const double TurnPause = 0.7;
    /// <summary>The smallest difference in mean log loudness (about 1.4×) or zero-crossing rate that counts as another voice.</summary>
    public const double MinLoudnessGap = 0.35, MinBrightnessGap = 0.03;

    /// <summary>Sets each word's speaker (1 or 2) and returns how many speakers were found.</summary>
    public static int Label(IList<TranscriptWord> words, IReadOnlyList<float> rms, IReadOnlyList<float> zcr, int framesPerSecond = AudioFeatures.FramesPerSecond)
    {
        foreach (var w in words) w.Speaker = 1;
        if (words.Count == 0) return 1;
        // Turns: runs of words without a long pause.
        var turns = new List<(int first, int last)>();
        int start = 0;
        for (int i = 1; i <= words.Count; i++)
            if (i == words.Count || words[i].Start - words[i - 1].End > TurnPause) { turns.Add((start, i - 1)); start = i; }
        if (turns.Count < 2) return 1;

        // Each turn: mean log loudness and zero-crossing rate of its voiced frames.
        var feats = new List<(double e, double z, double dur)>();
        foreach (var (f, l) in turns)
        {
            int a = (int)Math.Floor(words[f].Start * framesPerSecond), b = (int)Math.Ceiling(words[l].End * framesPerSecond);
            a = Math.Clamp(a, 0, rms.Count); b = Math.Clamp(b, a, rms.Count);
            double peak = 0;
            for (int i = a; i < b; i++) peak = Math.Max(peak, rms[i]);
            double se = 0, sz = 0;
            int n = 0;
            for (int i = a; i < b; i++)
            {
                if (rms[i] < peak * 0.25 || rms[i] <= 1e-5) continue; // only the voiced frames
                se += Math.Log(rms[i]);
                sz += zcr[i];
                n++;
            }
            feats.Add(n == 0 ? (double.NaN, double.NaN, 0) : (se / n, sz / n, words[l].End - words[f].Start));
        }
        var ok = feats.Select((x, i) => (x, i)).Where(t => !double.IsNaN(t.x.e)).ToList();
        if (ok.Count < 2) return 1;

        // Standardise both features, then two groups (k-means seeded with the extremes of the first principal direction).
        double me = ok.Average(t => t.x.e), mz = ok.Average(t => t.x.z);
        double sdE = Math.Sqrt(ok.Average(t => (t.x.e - me) * (t.x.e - me))), sdZ = Math.Sqrt(ok.Average(t => (t.x.z - mz) * (t.x.z - mz)));
        if (sdE < 1e-9 && sdZ < 1e-9) return 1;
        var pts = ok.Select(t => (x: sdE < 1e-9 ? 0 : (t.x.e - me) / sdE, y: sdZ < 1e-9 ? 0 : (t.x.z - mz) / sdZ, t.i, t.x.dur)).ToList();
        var c1 = pts.OrderBy(p => p.x + p.y).First();
        var c2 = pts.OrderBy(p => p.x + p.y).Last();
        (double x, double y) k1 = (c1.x, c1.y), k2 = (c2.x, c2.y);
        var group = new int[pts.Count];
        for (int iter = 0; iter < 20; iter++)
        {
            bool moved = false;
            for (int i = 0; i < pts.Count; i++)
            {
                double d1 = Sq(pts[i].x - k1.x) + Sq(pts[i].y - k1.y), d2 = Sq(pts[i].x - k2.x) + Sq(pts[i].y - k2.y);
                int g = d1 <= d2 ? 0 : 1;
                if (g != group[i]) { group[i] = g; moved = true; }
            }
            var g1 = pts.Where((_, i) => group[i] == 0).ToList();
            var g2 = pts.Where((_, i) => group[i] == 1).ToList();
            if (g1.Count == 0 || g2.Count == 0) return 1;
            k1 = (g1.Average(p => p.x), g1.Average(p => p.y));
            k2 = (g2.Average(p => p.x), g2.Average(p => p.y));
            if (!moved && iter > 0) break;
        }
        // Clearly apart, and each group speaks for a fair share of the time.
        double sep = Math.Sqrt(Sq(k1.x - k2.x) + Sq(k1.y - k2.y));
        double total = pts.Sum(p => p.dur), share1 = pts.Where((_, i) => group[i] == 0).Sum(p => p.dur) / Math.Max(1e-9, total);
        if (sep < 1.5 || share1 < 0.12 || share1 > 0.88) return 1;
        // …and really different, not just slightly (standardising makes small wobbles in one voice look big).
        double e1 = pts.Where((_, i) => group[i] == 0).Average(p => ok[pts.IndexOf(p)].x.e), e2 = pts.Where((_, i) => group[i] == 1).Average(p => ok[pts.IndexOf(p)].x.e);
        double z1 = pts.Where((_, i) => group[i] == 0).Average(p => ok[pts.IndexOf(p)].x.z), z2 = pts.Where((_, i) => group[i] == 1).Average(p => ok[pts.IndexOf(p)].x.z);
        if (Math.Abs(e1 - e2) < MinLoudnessGap && Math.Abs(z1 - z2) < MinBrightnessGap) return 1;

        // Speaker 1 is whoever speaks first; turns without a voice measure join the turn before.
        var turnGroup = new int[turns.Count];
        Array.Fill(turnGroup, -1);
        for (int i = 0; i < pts.Count; i++) turnGroup[pts[i].i] = group[i];
        for (int t = 0; t < turns.Count; t++) if (turnGroup[t] < 0) turnGroup[t] = t > 0 ? turnGroup[t - 1] : 0;
        int firstGroup = turnGroup[0];
        for (int t = 0; t < turns.Count; t++)
        {
            int speaker = turnGroup[t] == firstGroup ? 1 : 2;
            for (int w = turns[t].first; w <= turns[t].last; w++) words[w].Speaker = speaker;
        }
        return 2;
    }

    static double Sq(double v) => v * v;
}

/// <summary>Turning word lists into text: sentences for search and copying, turns for the transcript view.</summary>
public static class TranscriptText
{
    /// <summary>Runs of words by the same speaker.</summary>
    public static List<(int Speaker, int First, int Last)> Turns(IReadOnlyList<TranscriptWord> words)
    {
        var list = new List<(int, int, int)>();
        int start = 0;
        for (int i = 1; i <= words.Count; i++)
            if (i == words.Count || words[i].Speaker != words[start].Speaker) { list.Add((words[start].Speaker, start, i - 1)); start = i; }
        return list;
    }

    /// <summary>
    /// The transcript as text: each turn a capitalised sentence with a full stop, "Speaker 1:" in front when there
    /// were two speakers. (Vosk gives lower-case words without punctuation.)
    /// </summary>
    public static string Plain(IReadOnlyList<TranscriptWord> words, bool speakers)
    {
        var sb = new StringBuilder();
        foreach (var (spk, a, b) in Turns(words))
        {
            if (sb.Length > 0) sb.Append(speakers ? "\n" : " ");
            if (speakers) sb.Append("Speaker ").Append(spk).Append(": ");
            sb.Append(Sentence(string.Join(' ', Enumerable.Range(a, b - a + 1).Select(i => words[i].Word))));
        }
        return sb.ToString();
    }

    public static string Sentence(string s)
    {
        s = s.Trim();
        if (s.Length == 0) return "";
        s = (" " + s + " ").Replace(" i ", " I ").Replace(" i'", " I'").Trim();
        s = char.ToUpper(s[0]) + s[1..];
        return s.EndsWith('.') || s.EndsWith('?') || s.EndsWith('!') ? s : s + ".";
    }

    /// <summary>The word being said at <paramref name="time"/> (the last one started), or -1 before the first.</summary>
    public static int WordAt(IReadOnlyList<TranscriptWord> words, double time)
    {
        int lo = 0, hi = words.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (words[mid].Start <= time + 1e-6) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found;
    }

    /// <summary>A few words around the first place <paramref name="query"/> appears (for search results), or null.</summary>
    public static string? Snippet(string? text, string query, int around = 40)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(query)) return null;
        int i = text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase);
        if (i < 0) return null;
        int a = Math.Max(0, i - around), b = Math.Min(text.Length, i + query.Length + around);
        while (a > 0 && !char.IsWhiteSpace(text[a - 1])) a--;
        while (b < text.Length && !char.IsWhiteSpace(text[b])) b++;
        return (a > 0 ? "…" : "") + text[a..b].Replace('\n', ' ').Trim() + (b < text.Length ? "…" : "");
    }
}
