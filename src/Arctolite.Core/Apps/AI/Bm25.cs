namespace Arctolite.Core.Apps.AI;

/// <summary>A passage with its BM25 score against the question.</summary>
public sealed record ScoredPassage(Passage Passage, double Score);

/// <summary>
/// Okapi BM25 over a small set of passages (built per question; a few hundred passages at most, so everything is in
/// memory and takes well under a millisecond per passage).
/// </summary>
public sealed class Bm25
{
    readonly List<Dictionary<string, int>> _tf = new();
    readonly List<int> _len = new();
    readonly Dictionary<string, int> _df = new(StringComparer.Ordinal);
    readonly double _avgLen;
    public double K1 { get; init; } = 1.2;
    public double B { get; init; } = 0.75;
    public int Count => _len.Count;

    public Bm25(IEnumerable<string> documents)
    {
        foreach (var doc in documents)
        {
            var terms = AIText.Terms(doc);
            var tf = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in terms) tf[t] = tf.TryGetValue(t, out var n) ? n + 1 : 1;
            foreach (var t in tf.Keys) _df[t] = _df.TryGetValue(t, out var n) ? n + 1 : 1;
            _tf.Add(tf);
            _len.Add(terms.Count);
        }
        _avgLen = _len.Count == 0 ? 1 : Math.Max(1, _len.Average());
    }

    /// <summary>Inverse document frequency (the "plus" variant, never negative).</summary>
    public double Idf(string term)
    {
        int n = _df.TryGetValue(term, out var d) ? d : 0;
        return Math.Log(1 + (Count - n + 0.5) / (n + 0.5));
    }

    /// <summary>The score of document <paramref name="i"/> for the query terms (repeated query terms count once).</summary>
    public double Score(int i, IReadOnlyCollection<string> queryTerms)
    {
        var tf = _tf[i];
        double len = _len[i], s = 0;
        foreach (var q in queryTerms.Distinct())
        {
            if (!tf.TryGetValue(q, out var f)) continue;
            s += Idf(q) * f * (K1 + 1) / (f + K1 * (1 - B + B * len / _avgLen));
        }
        return s;
    }

    public double[] ScoreAll(string query)
    {
        var q = AIText.Terms(query);
        var scores = new double[Count];
        for (int i = 0; i < Count; i++) scores[i] = Score(i, q);
        return scores;
    }

    /// <summary>
    /// Ranks every passage of every source against the question and picks what goes in the prompt: each source's best
    /// passage first (so every source that has anything relevant can be cited), then the best remaining passages
    /// overall, at most <paramref name="perSource"/> per source, until <paramref name="tokenBudget"/> is used. A small
    /// prior favours sources the search engine ranked higher and the start of a page (where the summary usually is).
    /// The result is grouped by source and kept in page order, so each source block reads naturally.
    /// </summary>
    public static List<ScoredPassage> Select(IReadOnlyList<Passage> passages, string question, int tokenBudget, int perSource = 4, int tokensPerPassageOverhead = 2)
    {
        if (passages.Count == 0 || tokenBudget <= 0) return new();
        var bm = new Bm25(passages.Select(p => p.Text));
        var raw = bm.ScoreAll(question);
        double max = raw.Length == 0 ? 0 : raw.Max();
        var scored = new List<ScoredPassage>(passages.Count);
        for (int i = 0; i < passages.Count; i++)
        {
            var p = passages[i];
            double prior = 1.0 / (1 + 0.08 * p.Source) * (p.Index == 0 ? 1.08 : p.Index < 3 ? 1.03 : 1.0);
            double s = raw[i] * prior;
            // With no overlap at all (the question shares no words with the page), the first passage still counts a
            // little so a source that matched in the search engine's eyes isn't empty.
            if (raw[i] == 0 && max > 0) s = p.Index == 0 ? 0.01 * prior : 0;
            if (max == 0) s = p.Index switch { 0 => 0.3, 1 => 0.2, _ => 0.1 } * prior;
            scored.Add(new ScoredPassage(p, s));
        }

        var chosen = new List<ScoredPassage>();
        var perCount = new Dictionary<int, int>();
        int used = 0;
        bool TryAdd(ScoredPassage sp)
        {
            int cost = AIText.EstimateTokens(sp.Passage.Text) + tokensPerPassageOverhead;
            if (used + cost > tokenBudget) return false;
            if (perCount.TryGetValue(sp.Passage.Source, out var c) && c >= perSource) return false;
            chosen.Add(sp);
            perCount[sp.Passage.Source] = c + 1;
            used += cost;
            return true;
        }

        // 1) Every source's best passage, best sources first.
        foreach (var best in scored.Where(s => s.Score > 0).GroupBy(s => s.Passage.Source).Select(g => g.MaxBy(s => s.Score)!).OrderByDescending(s => s.Score))
            TryAdd(best);
        // 2) The best of the rest.
        foreach (var sp in scored.Where(s => s.Score > 0 && !chosen.Contains(s)).OrderByDescending(s => s.Score))
        {
            if (used >= tokenBudget - 8) break;
            TryAdd(sp);
        }
        return chosen.OrderBy(s => s.Passage.Source).ThenBy(s => s.Passage.Index).ToList();
    }
}
