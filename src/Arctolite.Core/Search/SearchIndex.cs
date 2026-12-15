using System.Globalization;
using System.Text;

namespace Arctolite.Core.Search;

/// <summary>Searchable facts about one app.</summary>
public sealed record SearchDoc(
    string Id,
    string Name,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Tags,
    string? Category,
    string? ExecutableName,
    string? Publisher,
    int LaunchCount,
    DateTime? LastLaunched,
    bool Favorite);

public sealed record SearchHit(string Id, double Score, string MatchedOn);

/// <summary>
/// In-memory fuzzy search. Ranking (highest first): exact name, name prefix, word prefix, initials,
/// substring, typo-tolerant word match (Damerau-Levenshtein), ordered-subsequence. Aliases count like the name;
/// tags, category, executable name and publisher count at a lower weight. Usage nudges ties upward.
/// </summary>
public sealed class SearchIndex
{
    sealed record Prepared(SearchDoc Doc, string Name, string[] NameWords, string Initials, string[] Aliases, string[] Secondary);

    List<Prepared> _docs = new();

    public int Count => _docs.Count;

    public void Rebuild(IEnumerable<SearchDoc> docs)
    {
        _docs = docs.Select(d =>
        {
            var name = Normalize(d.Name);
            var words = SplitWords(d.Name);
            var secondary = d.Tags.Select(Normalize)
                .Concat(new[] { d.Category, d.ExecutableName is null ? null : Path.GetFileNameWithoutExtension(d.ExecutableName), d.Publisher }
                    .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => Normalize(s!)))
                .ToArray();
            return new Prepared(d, name, words, string.Concat(words.Select(w => w[0])), d.Aliases.Select(Normalize).ToArray(), secondary);
        }).ToList();
    }

    public IReadOnlyList<SearchHit> Search(string query, int max = 60)
    {
        var q = Normalize(query);
        if (q.Length == 0) return Array.Empty<SearchHit>();
        var hits = new List<SearchHit>();
        foreach (var p in _docs)
        {
            double best = ScoreText(q, p.Name, p.NameWords, p.Initials);
            string on = "name";
            foreach (var a in p.Aliases)
            {
                var s = ScoreText(q, a, SplitWords(a), "") * 0.98;
                if (s > best) { best = s; on = "alias"; }
            }
            foreach (var sec in p.Secondary)
            {
                var s = ScoreText(q, sec, SplitWords(sec), "") * 0.6;
                if (s > best) { best = s; on = "detail"; }
            }
            if (best <= 0) continue;
            best += Math.Log(1 + p.Doc.LaunchCount) * 12;
            if (p.Doc.LastLaunched is { } ll)
            {
                var days = (DateTime.UtcNow - ll.ToUniversalTime()).TotalDays;
                if (days < 30) best += (30 - days) * 0.8;
            }
            if (p.Doc.Favorite) best += 25;
            hits.Add(new SearchHit(p.Doc.Id, best, on));
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Id, StringComparer.Ordinal).Take(max).ToList();
    }

    static double ScoreText(string q, string text, string[] words, string initials)
    {
        if (text.Length == 0) return 0;
        if (text == q) return 1000;
        if (text.StartsWith(q, StringComparison.Ordinal)) return 900 - Math.Min(100, text.Length - q.Length);
        foreach (var w in words)
            if (w.StartsWith(q, StringComparison.Ordinal)) return 800 - Math.Min(100, w.Length - q.Length);
        if (initials.Length >= 2 && q.Length >= 2 && initials.StartsWith(q, StringComparison.Ordinal)) return 700;
        int idx = text.IndexOf(q, StringComparison.Ordinal);
        if (idx >= 0) return 600 - Math.Min(100, idx);

        // Typo tolerance against each word (and the whole name), comparing with a same-length prefix too.
        if (q.Length >= 3)
        {
            int allowed = q.Length >= 7 ? 2 : 1;
            int bestD = int.MaxValue;
            foreach (var w in words.Append(text))
            {
                bestD = Math.Min(bestD, Distance(q, w));
                if (w.Length > q.Length) bestD = Math.Min(bestD, Distance(q, w[..q.Length]) + 0);
            }
            if (bestD <= allowed) return 450 - bestD * 80;
        }

        // Ordered subsequence ("vsc" -> "visual studio code"), scored by compactness.
        int ti = 0, first = -1, last = -1;
        foreach (var c in q)
        {
            while (ti < text.Length && text[ti] != c) ti++;
            if (ti == text.Length) return 0;
            if (first < 0) first = ti;
            last = ti++;
        }
        double span = last - first + 1;
        return q.Length >= 2 ? 200 + 100 * (q.Length / span) : 0;
    }

    /// <summary>Optimal string alignment (Damerau-Levenshtein with adjacent transpositions).</summary>
    public static int Distance(string a, string b)
    {
        if (a == b) return 0;
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }

    /// <summary>Lower-case, strip accents, collapse punctuation to spaces.</summary>
    public static string Normalize(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var formD = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        bool space = false;
        foreach (var ch in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) { sb.Append(char.ToLowerInvariant(ch)); space = false; }
            else if (!space && sb.Length > 0) { sb.Append(' '); space = true; }
        }
        return sb.ToString().Trim();
    }

    static string[] SplitWords(string s)
    {
        // Split on spaces and camelCase boundaries ("OneDrive" -> "one", "drive").
        var parts = new List<string>();
        var sb = new StringBuilder();
        char prev = ' ';
        foreach (var ch in s)
        {
            bool boundary = !char.IsLetterOrDigit(ch) || (char.IsUpper(ch) && char.IsLower(prev));
            if (boundary && sb.Length > 0) { parts.Add(Normalize(sb.ToString())); sb.Clear(); }
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            prev = ch;
        }
        if (sb.Length > 0) parts.Add(Normalize(sb.ToString()));
        return parts.Where(p => p.Length > 0).Distinct().ToArray();
    }
}
