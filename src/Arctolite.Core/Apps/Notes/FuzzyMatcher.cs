namespace Arctolite.Core.Apps.Notes;

/// <summary>
/// Sublime-style fuzzy matching for Goto Anything and the Command Palette: every typed character must appear in
/// order (case doesn't matter), and matches score higher when they're consecutive, start a word or path part, or sit
/// in the file name rather than its folder.
/// </summary>
public static class FuzzyMatcher
{
    /// <summary>
    /// Scores <paramref name="candidate"/> against <paramref name="query"/>: null when it doesn't match, higher is
    /// better. <paramref name="positions"/> gets the matched character indexes (for bold highlighting).
    /// </summary>
    public static int? Score(string query, string candidate, out int[] positions)
    {
        positions = Array.Empty<int>();
        query = query.Replace(" ", "");
        if (query.Length == 0) return 0;
        if (query.Length > candidate.Length) return null;

        // The file-name part starts after the last slash: matches there count extra.
        int nameStart = Math.Max(candidate.LastIndexOf('\\'), candidate.LastIndexOf('/')) + 1;

        // Greedy from the right end of the name first gives poor results; instead try each start position of the first
        // character and keep the best-scoring alignment (queries are short, so this stays fast).
        int best = int.MinValue;
        int[]? bestPos = null;
        var pos = new int[query.Length];
        for (int start = 0; start < candidate.Length; start++)
        {
            if (char.ToLowerInvariant(candidate[start]) != char.ToLowerInvariant(query[0])) continue;
            pos[0] = start;
            int qi = 1, ci = start + 1;
            while (qi < query.Length && ci < candidate.Length)
            {
                if (char.ToLowerInvariant(candidate[ci]) == char.ToLowerInvariant(query[qi])) pos[qi++] = ci;
                ci++;
            }
            if (qi < query.Length) break; // later starts can't match either
            int s = Rate(query, candidate, pos, nameStart);
            if (s > best) { best = s; bestPos = (int[])pos.Clone(); }
        }
        if (bestPos is null) return null;
        positions = bestPos;
        return best;
    }

    static int Rate(string query, string candidate, int[] pos, int nameStart)
    {
        int score = 0;
        for (int i = 0; i < pos.Length; i++)
        {
            int p = pos[i];
            score += 10;
            if (i > 0 && pos[i - 1] == p - 1) score += 15;              // consecutive
            if (p == 0 || IsBoundary(candidate, p)) score += 20;         // word / path start
            if (p >= nameStart) score += 8;                              // in the file name
            if (candidate[p] == query[i]) score += 1;                    // exact case
        }
        score -= (pos[^1] - pos[0]) / 2;                                 // spread out
        score -= candidate.Length / 8;                                   // prefer short names
        if (pos[0] == nameStart) score += 25;                            // name starts with the query
        return score;
    }

    static bool IsBoundary(string s, int i)
    {
        char prev = s[i - 1], c = s[i];
        if (prev is '\\' or '/' or '_' or '-' or ' ' or '.') return true;
        return char.IsLower(prev) && char.IsUpper(c);
    }

    /// <summary>Filters and sorts items by score (stable for equal scores); everything, unchanged, for an empty query.</summary>
    public static List<(T item, int[] positions)> Filter<T>(IEnumerable<T> items, string query, Func<T, string> text, int max = 200)
    {
        var results = new List<(T item, int score, int order, int[] positions)>();
        int order = 0;
        foreach (var it in items)
        {
            var sc = Score(query, text(it), out var p);
            if (sc is { } s) results.Add((it, s, order, p));
            order++;
        }
        if (!string.IsNullOrWhiteSpace(query)) results.Sort((a, b) => b.score != a.score ? b.score.CompareTo(a.score) : a.order.CompareTo(b.order));
        return results.Take(max).Select(r => (r.item, r.positions)).ToList();
    }
}
