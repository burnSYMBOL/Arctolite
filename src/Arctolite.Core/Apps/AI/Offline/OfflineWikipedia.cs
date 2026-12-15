using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI.Offline;

/// <summary>An article found in the offline encyclopedia.</summary>
public sealed record OfflineArticle(string Title, string Path, string Text, double Score);

/// <summary>
/// Looks things up in a downloaded Kiwix Wikipedia (a <see cref="ZimArchive"/>): the question's topic is tried as an
/// exact title first ("what is a crocodile" → Crocodile), then a small local search over every article title (each
/// title word → titles; titles whose words the question covers best win, redirects included, so "Revolutionary War"
/// finds American Revolutionary War). The title list is built once and cached next to the file. Article HTML becomes
/// plain text for the model, cited as "Offline Wikipedia".
/// </summary>
public sealed partial class OfflineWikipedia : IDisposable
{
    readonly ZimArchive _zim;
    readonly string _cachePath;
    readonly object _gate = new();
    string[]? _titles;   // title i
    int[]? _entries;     // entry index of title i
    Dictionary<string, int[]>? _words;

    public OfflineWikipedia(string zimPath, string? cacheFolder = null)
    {
        _zim = new ZimArchive(zimPath);
        var folder = cacheFolder ?? Path.GetDirectoryName(zimPath)!;
        _cachePath = Path.Combine(folder, Path.GetFileNameWithoutExtension(zimPath) + ".titles");
        try
        {
            Name = _zim.Metadata("Title") ?? Path.GetFileNameWithoutExtension(zimPath);
            Date = _zim.Metadata("Date");
            Language = _zim.Metadata("Language");
        }
        catch (Exception ex)
        {
            // Release the file (Windows would otherwise keep it locked) and report a damaged file as such.
            _zim.Dispose();
            if (ex is IOException or InvalidDataException or NotSupportedException) throw;
            throw new InvalidDataException("The ZIM file is damaged.", ex);
        }
    }

    /// <summary>Files with more entries than this get exact-title lookups only (Wikipedia "all": ~20 million entries).</summary>
    public const int MaxIndexedEntries = 3_000_000;

    public ZimArchive Archive => _zim;
    public string Name { get; }
    public string? Date { get; }
    public string? Language { get; }
    /// <summary>How many titles (articles and redirects) the search knows (0 until the first search).</summary>
    public int TitleCount => _titles?.Length ?? 0;

    // ───────── the title list ─────────

    /// <summary>Builds (or loads) the title list. Called by the first search; call early to warm up.</summary>
    public void EnsureIndex()
    {
        if (_words is not null) return;
        lock (_gate)
        {
            if (_words is not null) return;
            var titles = new List<string>();
            var entries = new List<int>();
            if (!TryLoadCache(titles, entries))
            {
                foreach (var e in _zim.ContentEntries())
                {
                    if (!(e.IsRedirect || e.IsArticle)) continue;
                    titles.Add(e.Title);
                    entries.Add(e.Index);
                }
                SaveCache(titles, entries);
            }
            var words = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int i = 0; i < titles.Count; i++)
                foreach (var w in Words(titles[i]).Distinct())
                {
                    if (!words.TryGetValue(w, out var list)) words[w] = list = new List<int>();
                    list.Add(i);
                }
            _titles = titles.ToArray();
            _entries = entries.ToArray();
            _words = words.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
        }
    }

    bool TryLoadCache(List<string> titles, List<int> entries)
    {
        try
        {
            if (!File.Exists(_cachePath)) return false;
            using var r = new StreamReader(_cachePath, Encoding.UTF8);
            // First line: the ZIM's size and entry count, so a different file with the same name isn't trusted.
            if (r.ReadLine() != $"{_zim.FileSize}:{_zim.EntryCount}") return false;
            string? line;
            while ((line = r.ReadLine()) is not null)
            {
                int tab = line.IndexOf('\t');
                if (tab <= 0 || !int.TryParse(line.AsSpan(0, tab), out var idx)) return false;
                entries.Add(idx);
                titles.Add(line[(tab + 1)..]);
            }
            return titles.Count > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { titles.Clear(); entries.Clear(); return false; }
    }

    void SaveCache(List<string> titles, List<int> entries)
    {
        try
        {
            var tmp = _cachePath + ".tmp";
            using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
            {
                w.WriteLine($"{_zim.FileSize}:{_zim.EntryCount}");
                for (int i = 0; i < titles.Count; i++) { w.Write(entries[i]); w.Write('\t'); w.WriteLine(titles[i].Replace('\n', ' ').Replace('\r', ' ')); }
            }
            File.Move(tmp, _cachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ───────── words ─────────

    static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "is", "was", "were", "are", "be", "been", "being", "what", "who", "whom", "whose", "when", "where", "which", "why", "how", "does", "do",
        "did", "of", "in", "on", "at", "to", "for", "about", "tell", "me", "please", "explain", "describe", "define", "definition", "meaning", "happen", "happened",
        "start", "started", "begin", "began", "end", "ended", "can", "could", "you", "i", "my", "it", "its", "and", "or", "with", "from", "by", "as", "that", "this",
        "there", "many", "much", "some", "any", "info", "information", "facts", "fact", "know", "give", "show", "find", "look", "up", "wikipedia", "wiki", "article",
        "s", "t", "was", "has", "have", "had", "like", "kind", "type", "sort", "called", "named", "mean", "means", "us", "we", "our", "your", "into", "than", "then",
        "also", "just", "so", "very", "really", "did", "doing", "made", "make", "if", "would", "should", "will", "shall", "may", "might", "out", "over", "under",
    };

    [GeneratedRegex(@"[\p{L}\p{N}]+")] private static partial Regex WordRx();

    /// <summary>Lower-case words of a text, without accents' case differences ("Ōtsu" → "ōtsu").</summary>
    public static IEnumerable<string> Words(string text)
    {
        foreach (Match m in WordRx().Matches(text)) yield return m.Value.ToLowerInvariant();
    }

    /// <summary>The words that say what a question is about (question words and fillers dropped; plurals also tried singular).</summary>
    public static List<string> KeyWords(string question)
    {
        var list = new List<string>();
        foreach (var w in Words(question))
            if (!Stop.Contains(w) && (w.Length > 1 || char.IsDigit(w[0])) && !list.Contains(w)) list.Add(w);
        return list;
    }

    static string Singular(string w) =>
        w.Length > 4 && w.EndsWith("ies", StringComparison.Ordinal) ? w[..^3] + "y"
        : w.Length > 4 && (w.EndsWith("ses", StringComparison.Ordinal) || w.EndsWith("xes", StringComparison.Ordinal) || w.EndsWith("ches", StringComparison.Ordinal) || w.EndsWith("shes", StringComparison.Ordinal)) ? w[..^2]
        : w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal) ? w[..^1] : w;

    // ───────── search ─────────

    [GeneratedRegex(@"^\s*(?:(?:what|who|where|when|which|how)(?:'s|\s+(?:is|was|were|are|did|does|do))?\s+(?:an?\s+|the\s+)?|tell\s+me\s+(?:more\s+)?about\s+(?:an?\s+|the\s+)?|explain\s+(?:an?\s+|the\s+)?|define\s+(?:an?\s+|the\s+)?|describe\s+(?:an?\s+|the\s+)?)(?<t>.+?)\s*(?:\b(?:start|begin|end|happen|take\s+place|fought|founded|born|die|invented|discovered|located|made|mean|work|used\s+for))?\s*[?.!]*\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TopicRx();

    /// <summary>The topic of a "what is / who was / when was …" question ("when was the American Revolutionary War?" → "American Revolutionary War").</summary>
    public static string? Topic(string question)
    {
        var m = TopicRx().Match(question.Trim());
        if (!m.Success) return null;
        var t = m.Groups["t"].Value.Trim().Trim('"', '\'', '“', '”').Trim();
        return t.Length is >= 2 and <= 80 ? t : null;
    }

    static IEnumerable<string> Variants(string topic)
    {
        yield return topic;
        if (topic.Length > 0) yield return char.ToUpperInvariant(topic[0]) + topic[1..];
        var words = topic.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        yield return string.Join(' ', words.Select(w => w.Length > 3 || words.Length == 1 ? char.ToUpperInvariant(w[0]) + w[1..] : w));
        yield return string.Join(' ', words.Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
        var lower = topic.ToLowerInvariant();
        if (lower.Length > 0) yield return char.ToUpperInvariant(lower[0]) + lower[1..];
        if (Singular(lower) is var single && single != lower && single.Length > 0) yield return char.ToUpperInvariant(single[0]) + single[1..];
    }

    /// <summary>
    /// The best articles for a question (at most <paramref name="max"/>), with their plain text (up to
    /// <paramref name="maxChars"/> each). Empty when nothing matches well enough to be worth showing the model.
    /// </summary>
    public IReadOnlyList<OfflineArticle> Search(string question, int max = 2, int maxChars = 6000)
    {
        var found = new List<(ZimEntry Entry, double Score)>();
        var seen = new HashSet<int>();
        void Add(ZimEntry? e, double score)
        {
            if (e is null || !e.IsArticle || !seen.Add(e.Index)) return;
            if (e.Title.EndsWith("(disambiguation)", StringComparison.Ordinal)) return;
            found.Add((e, score));
        }

        // 1. The topic as an exact title.
        if (Topic(question) is { } topic)
            foreach (var v in Variants(topic).Distinct())
                if (_zim.FindByTitle(v) is { } hit) { Add(hit, 10); break; }

        // 2. The local title search (not on the very big files: their title list wouldn't fit in memory comfortably).
        var keys = KeyWords(question);
        if (keys.Count > 0 && keys.Count <= 12 && _zim.EntryCount <= MaxIndexedEntries)
        {
            EnsureIndex();
            var qWords = new HashSet<string>(keys.Concat(keys.Select(Singular)), StringComparer.Ordinal);
            var counts = new Dictionary<int, int>();
            foreach (var k in qWords)
                if (_words!.TryGetValue(k, out var ids) && ids.Length < 200_000)
                    foreach (var id in ids) counts[id] = counts.TryGetValue(id, out var c) ? c + 1 : 1;
            var lowerQ = " " + string.Join(' ', Words(question)) + " ";
            var scored = new List<(int Id, double Score)>();
            foreach (var (id, hits) in counts)
            {
                var tw = Words(_titles![id]).ToList();
                if (tw.Count == 0) continue;
                int covered = tw.Count(w => qWords.Contains(w) || qWords.Contains(Singular(w)) || Stop.Contains(w));
                double coverage = covered / (double)tw.Count;           // how much of the title the question names
                if (coverage < 0.5) continue;
                double recall = hits / (double)keys.Count;               // how much of the question the title covers
                if (recall < 0.5) continue;
                double score = coverage * 2 + recall * 3 + Math.Min(hits, 4) * 0.5;
                if (lowerQ.Contains(" " + string.Join(' ', tw) + " ", StringComparison.Ordinal)) score += 2; // the title as a phrase
                if (coverage < 1) score -= 1.5;
                if (_titles[id].StartsWith("List of", StringComparison.Ordinal)) score -= 2;
                scored.Add((id, score));
            }
            foreach (var (id, score) in scored.OrderByDescending(x => x.Score).ThenBy(x => _titles![x.Id].Length).Take(max * 4))
            {
                if (score < 5.5) break;
                // "Black" adds nothing next to "Black hole": skip titles whose words a better hit already has.
                var words = Words(_titles![id]).ToHashSet();
                if (found.Any(f => words.IsSubsetOf(Words(f.Entry.Title)))) continue;
                try { Add(_zim.Resolve(_zim.Entry(_entries![id])), score); } catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException) { }
            }
        }

        var result = new List<OfflineArticle>();
        foreach (var (e, score) in found.OrderByDescending(f => f.Score).Take(max))
        {
            try
            {
                var html = _zim.ReadText(e);
                if (html is null) continue;
                var text = ArticleText(html, maxChars);
                if (text.Length < 40) continue;
                result.Add(new OfflineArticle(e.Title, e.Path, text, score));
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or ArgumentException or OverflowException) { }
        }
        return result;
    }

    /// <summary>An article's readable text: the title, then paragraphs (no navigation, references or styles).</summary>
    public static string ArticleText(string html, int maxChars = 6000)
    {
        var text = ContentExtractor.PlainText(html, maxChars * 2);
        // Kiwix pages end with a licence footer and "References"; keep the body.
        foreach (var cut in new[] { "\nReferences\n", "\nNotes\n", "\nExternal links\n", "\nSee also\n" })
        {
            int i = text.IndexOf(cut, StringComparison.Ordinal);
            if (i > 20) text = text[..i];
        }
        text = Regex.Replace(text, @"\[\d+\]", "");
        text = Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
        return text.Length > maxChars ? text[..text.LastIndexOf(' ', maxChars - 1)].TrimEnd() + "…" : text;
    }

    public void Dispose() => _zim.Dispose();
}
