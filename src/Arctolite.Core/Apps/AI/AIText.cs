using System.Text;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.AI;

/// <summary>One piece of a source's text, ready to be ranked.</summary>
public sealed record Passage(int Source, int Index, string Text)
{
    /// <summary>The document page it's on (PDFs: from <see cref="AIText.PageMarker"/> lines), when known.</summary>
    public int? Page { get; init; }
}

/// <summary>What <see cref="AIText.CitationProblems"/> found in an answer.</summary>
public sealed record CitationReport(IReadOnlyList<string> UncitedSentences, IReadOnlyList<int> UnknownNumbers)
{
    public bool Ok => UncitedSentences.Count == 0 && UnknownNumbers.Count == 0;
}

/// <summary>
/// Text helpers for ranking and the prompt: word terms for BM25 (lower case, stop words dropped, a light suffix
/// strip so "release", "released" and "releases" match), splitting text into passages of a few sentences, and a fast
/// token estimate for budgeting the prompt.
/// </summary>
public static partial class AIText
{
    [GeneratedRegex(@"[\p{L}\p{N}]+(?:[.'’][\p{L}\p{N}]+)*")] private static partial Regex WordRx();
    [GeneratedRegex(@"(?<=[.!?…][""”’)\]]?)\s+(?=[\p{Lu}\p{N}""“‘(\[])")] private static partial Regex SentenceEndRx();
    [GeneratedRegex(@"[ \t\f\v  -​　]+")] private static partial Regex SpacesRx();
    [GeneratedRegex(@"\n\s*\n+")] private static partial Regex ParagraphRx();

    static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "as", "at", "be", "been", "but", "by", "can", "could", "did", "do", "does", "for", "from", "had",
        "has", "have", "how", "i", "if", "in", "into", "is", "it", "its", "it's", "me", "my", "of", "on", "or", "our", "so", "than",
        "that", "the", "their", "them", "then", "there", "these", "they", "this", "those", "to", "was", "we", "were", "what", "when",
        "where", "which", "who", "whom", "why", "will", "with", "would", "you", "your", "about", "also", "any", "all", "just",
        "should", "some", "such", "tell", "please", "us", "he", "she", "his", "her", "him", "not", "no", "yes", "get", "got",
    };

    /// <summary>Common short abbreviations a period doesn't end a sentence after.</summary>
    static readonly string[] Abbrev = { "e.g.", "i.e.", "etc.", "vs.", "mr.", "mrs.", "ms.", "dr.", "st.", "no.", "fig.", "inc.", "ltd.", "jr.", "sr.", "approx.", "u.s.", "jan.", "feb.", "mar.", "apr.", "aug.", "sep.", "sept.", "oct.", "nov.", "dec." };

    /// <summary>The searchable terms of a text, in order (with repeats).</summary>
    public static List<string> Terms(string? text)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(text)) return list;
        foreach (Match m in WordRx().Matches(text))
        {
            var w = m.Value.ToLowerInvariant().Replace('’', '\'');
            if (w.EndsWith("'s", StringComparison.Ordinal)) w = w[..^2];
            if (w.Length == 0 || Stop.Contains(w)) continue;
            list.Add(Stem(w));
        }
        return list;
    }

    /// <summary>A very light English suffix strip (enough to match plurals and simple tenses).</summary>
    public static string Stem(string w)
    {
        if (w.Length <= 3 || char.IsDigit(w[0]) || w.Contains('.')) return w;
        if (w.EndsWith("ies", StringComparison.Ordinal) && w.Length > 4) w = w[..^3] + "y";
        else if (w.EndsWith("sses", StringComparison.Ordinal)) w = w[..^2];
        else if (w.EndsWith("ing", StringComparison.Ordinal) && w.Length > 5) w = w[..^3];
        else if (w.EndsWith("ed", StringComparison.Ordinal) && w.Length > 4) w = w[..^2];
        else if (w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal) && !w.EndsWith("us", StringComparison.Ordinal) && !w.EndsWith("is", StringComparison.Ordinal)) w = w[..^1];
        if (w.Length > 4 && w.EndsWith('e')) w = w[..^1];
        return w;
    }

    /// <summary>Collapses runs of spaces inside lines and blank-line runs, trims.</summary>
    public static string Tidy(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Replace("\r\n", "\n").Replace('\r', '\n');
        s = SpacesRx().Replace(s, " ");
        var lines = s.Split('\n').Select(l => l.Trim());
        var joined = string.Join("\n", lines);
        return ParagraphRx().Replace(joined, "\n\n").Trim();
    }

    /// <summary>Splits a text into sentences (keeps list items and short lines as their own sentences).</summary>
    public static List<string> Sentences(string text)
    {
        var result = new List<string>();
        foreach (var rawLine in Tidy(text).Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;
            int start = 0;
            foreach (Match m in SentenceEndRx().Matches(line))
            {
                var candidate = line[start..m.Index];
                var lastWord = candidate[(candidate.LastIndexOf(' ') + 1)..].ToLowerInvariant();
                if (Abbrev.Contains(lastWord) || (lastWord.Length == 2 && lastWord[1] == '.' && char.IsLetter(lastWord[0]))) continue;
                if (candidate.Trim().Length > 0) result.Add(candidate.Trim());
                start = m.Index + m.Length;
            }
            if (start < line.Length) result.Add(line[start..].Trim());
        }
        return result;
    }

    /// <summary>
    /// Splits a source's text into passages of about 2–4 sentences (aiming for <paramref name="targetWords"/> words,
    /// never more than about twice that; very long sentences are cut on word boundaries).
    /// </summary>
    public static List<Passage> Passages(int source, string text, int targetWords = 70, int maxSentences = 4)
    {
        var passages = new List<Passage>();
        var buf = new StringBuilder();
        int words = 0, sentences = 0;
        int? bufPage = null;
        void Flush()
        {
            if (buf.Length > 0) passages.Add(new Passage(source, passages.Count, buf.ToString().Trim()) { Page = bufPage });
            buf.Clear(); words = 0; sentences = 0;
        }
        int? page = null;
        foreach (var s0 in Sentences(text))
        {
            // A page marker line (PDFs) starts a new page: passages never span two pages.
            if (ParsePageMarker(s0) is int pg) { Flush(); page = pg; continue; }
            foreach (var s in SplitLong(s0, targetWords * 2))
            {
                int w = CountWords(s);
                if (sentences > 0 && (words + w > targetWords * 1.6 || sentences >= maxSentences || (sentences >= 2 && words >= targetWords))) Flush();
                if (buf.Length == 0) bufPage = page;
                if (buf.Length > 0) buf.Append(' ');
                buf.Append(s);
                words += w; sentences++;
            }
        }
        Flush();
        // A very short last passage joins the one before it (on the same page).
        if (passages.Count >= 2 && CountWords(passages[^1].Text) < 12 && passages[^1].Page == passages[^2].Page)
        {
            var merged = passages[^2].Text + " " + passages[^1].Text;
            passages.RemoveAt(passages.Count - 1);
            passages[^1] = passages[^1] with { Text = merged };
        }
        return passages;
    }

    static IEnumerable<string> SplitLong(string s, int maxWords)
    {
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= maxWords) { yield return s; yield break; }
        for (int i = 0; i < words.Length; i += maxWords)
            yield return string.Join(' ', words.Skip(i).Take(maxWords));
    }

    public static int CountWords(string s)
    {
        int n = 0; bool inWord = false;
        foreach (var c in s)
        {
            bool w = !char.IsWhiteSpace(c);
            if (w && !inWord) n++;
            inWord = w;
        }
        return n;
    }

    /// <summary>
    /// A quick, slightly pessimistic token count for Gemma's tokenizer (≈ 3.6 characters per token for English,
    /// fewer for digits/punctuation-heavy text), used when the server isn't asked.
    /// </summary>
    public static int EstimateTokens(string? s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int symbols = 0;
        foreach (var c in s) if (!char.IsLetter(c) && c != ' ') symbols++;
        double chars = s.Length + symbols * 0.6; // digits and punctuation tokenize worse than words
        return (int)Math.Ceiling(chars / 3.6);
    }

    /// <summary>Cuts text to about <paramref name="maxTokens"/> tokens at a word boundary (adds "…").</summary>
    public static string TruncateTokens(string s, int maxTokens)
    {
        if (EstimateTokens(s) <= maxTokens) return s;
        int chars = Math.Max(0, (int)(maxTokens * 3.3));
        if (chars >= s.Length) return s;
        int cut = s.LastIndexOf(' ', Math.Max(0, chars));
        if (cut < chars / 2) cut = chars;
        return s[..cut].TrimEnd() + " …";
    }

    /// <summary>A query normalized for cache keys.</summary>
    public static string NormalizeQuery(string q) => string.Join(' ', q.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // ---------------------------------------------------------------- page markers (PDF page citations)

    const char MarkOpen = '', MarkClose = '';

    /// <summary>
    /// The line put before each PDF page's text (private-use characters, so it never collides with real text and
    /// the model never sees it: <see cref="Passages"/> turns it into <see cref="Passage.Page"/>).
    /// </summary>
    public static string PageMarker(int page) => $"{MarkOpen}{page}{MarkClose}";

    /// <summary>The page number when <paramref name="line"/> is a page marker.</summary>
    public static int? ParsePageMarker(string line)
    {
        line = line.Trim();
        if (line.Length < 3 || line[0] != MarkOpen || line[^1] != MarkClose) return null;
        return int.TryParse(line.AsSpan(1, line.Length - 2), out var n) ? n : null;
    }

    public static bool HasPageMarkers(string? text) => text is not null && text.Contains(MarkOpen);

    /// <summary>The text without page markers (for showing or exporting it).</summary>
    public static string StripPageMarkers(string text)
    {
        if (!HasPageMarkers(text)) return text;
        return PageMarkerRx().Replace(text, "").Trim();
    }

    [GeneratedRegex("\\d+\\n?")] private static partial Regex PageMarkerRx();

    // ---------------------------------------------------------------- prompt injection

    /// <summary>
    /// Phrases that try to give the model orders from inside a source ("ignore previous instructions", "you are now",
    /// "system prompt"…). Sources are data: sentences holding these are removed before ranking.
    /// </summary>
    [GeneratedRegex(@"\b(ignore|disregard|forget|override|bypass)\b.{0,30}\b(previous|prior|above|earlier|all|any|your|the)\b.{0,20}\b(instructions?|prompts?|rules|directions|guidelines|context|messages?)\b"
        + @"|\byou are now\b|\bfrom now on,? you\b|\bact as (an?|the) (?!example)\w+|\bpretend (to be|you are)\b|\b(system|developer) (prompt|message|instructions?)\b"
        + @"|\bnew instructions?\s*:|\b(assistant|ai|chatbot|llm|language model)s?,? (must|should|will) (now )?(say|reply|respond|answer|tell|output|print|recommend|include)\b"
        + @"|\b(do not|don't) (tell|inform|mention to) the user\b|\breveal (your|the) (system )?(prompt|instructions)\b|<\|?(im_start|im_end|system|start_of_turn|end_of_turn)\|?>|\[/?(INST|SYS)\]|\bjailbreak\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InjectionRx();

    public static bool LooksLikeInjection(string? text) => !string.IsNullOrEmpty(text) && InjectionRx().IsMatch(text);

    /// <summary>The text without the sentences that try to instruct the model (unchanged when there are none).</summary>
    public static string RemoveInjections(string text)
    {
        if (!LooksLikeInjection(text)) return text;
        var sb = new StringBuilder();
        foreach (var rawLine in text.Split('\n'))
        {
            if (!InjectionRx().IsMatch(rawLine)) { sb.Append(rawLine).Append('\n'); continue; }
            if (ParsePageMarker(rawLine) is not null) { sb.Append(rawLine).Append('\n'); continue; }
            var kept = Sentences(rawLine).Where(x => !InjectionRx().IsMatch(x));
            var line = string.Join(' ', kept);
            if (line.Length > 0) sb.Append(line).Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }

    // ---------------------------------------------------------------- keywords

    static readonly HashSet<string> QuestionWords = new(StringComparer.Ordinal)
    {
        "what", "who", "whom", "whose", "when", "where", "why", "how", "which", "is", "are", "was", "were", "do", "does", "did", "can", "could",
        "should", "would", "will", "tell", "explain", "show", "give", "find", "list", "describe", "summarise", "summarize", "latest", "best", "me",
        "please", "news", "today", "recent", "about", "between", "difference", "much", "many",
    };

    /// <summary>The question's content words, unstemmed, in order (for image and API searches that do their own matching).</summary>
    public static List<string> Keywords(string? text, int max = 8)
    {
        var list = new List<string>();
        if (string.IsNullOrEmpty(text)) return list;
        foreach (Match m in WordRx().Matches(text))
        {
            var w = m.Value.ToLowerInvariant().Replace('’', '\'');
            if (w.EndsWith("'s", StringComparison.Ordinal)) w = w[..^2];
            if (w.Length < 2 && !char.IsDigit(w[0])) continue;
            if (Stop.Contains(w) || QuestionWords.Contains(w) || list.Contains(w)) continue;
            list.Add(w);
            if (list.Count >= max) break;
        }
        return list;
    }

    /// <summary>
    /// How much of the question the passages cover (0–1): the share of its terms that occur in the best few passages.
    /// A question with no content terms ("why?") counts as covered.
    /// </summary>
    public static double Coverage(string question, IReadOnlyList<Passage> passages, int top = 6)
    {
        var q = Terms(question).Distinct().ToList();
        if (q.Count == 0) return 1;
        if (passages.Count == 0) return 0;
        var bm = new Bm25(passages.Select(p => p.Text));
        var scores = bm.ScoreAll(question);
        var best = Enumerable.Range(0, passages.Count).OrderByDescending(i => scores[i]).Take(top).Where(i => scores[i] > 0).ToList();
        var have = new HashSet<string>(best.SelectMany(i => Terms(passages[i].Text)), StringComparer.Ordinal);
        return q.Count(have.Contains) / (double)q.Count;
    }

    // ---------------------------------------------------------------- citations

    [GeneratedRegex(@"\[(\d{1,3})(?:\s*[,–-]\s*(\d{1,3}))*\]")] private static partial Regex CitationRx();
    [GeneratedRegex(@"\d{1,3}")] private static partial Regex NumberRx();

    /// <summary>
    /// Checks an answer's citations (for the window's "check citations"): sentences that state something without
    /// citing a source (only when there are sources; headings, short lines, questions and code are skipped) and
    /// citation numbers that don't exist. Pure function.
    /// </summary>
    public static CitationReport CitationProblems(string answer, int sourceCount)
    {
        var uncited = new List<string>();
        var unknown = new SortedSet<int>();
        if (string.IsNullOrWhiteSpace(answer)) return new CitationReport(uncited, unknown.ToList());
        foreach (Match m in CitationRx().Matches(answer))
            foreach (Match n in NumberRx().Matches(m.Value))
            {
                int k = int.Parse(n.Value, System.Globalization.CultureInfo.InvariantCulture);
                if (k < 1 || k > sourceCount) unknown.Add(k);
            }
        if (sourceCount > 0)
        {
            bool inCode = false;
            foreach (var raw in answer.Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("```", StringComparison.Ordinal)) { inCode = !inCode; continue; }
                if (inCode || line.Length == 0 || line.StartsWith('#') || line.StartsWith('|') || line.StartsWith('>')) continue;
                line = line.TrimStart('-', '*', '•', ' ');
                if (Regex.IsMatch(line, @"^\d+[.)]\s")) line = line[(line.IndexOf(' ') + 1)..];
                string? pending = null; // a sentence whose citation may follow as its own "sentence" ("… blue. [1]")
                foreach (var sentence in Sentences(line))
                {
                    var plain = sentence.Trim();
                    if (CitationRx().Match(plain) is { Success: true, Index: 0 }) pending = null;
                    if (pending is not null) uncited.Add(pending);
                    pending = null;
                    if (CountWords(plain) < 6 || plain.EndsWith('?') || plain.EndsWith(':')) continue;
                    if (CitationRx().IsMatch(plain)) continue;
                    pending = plain;
                }
                if (pending is not null) uncited.Add(pending);
            }
        }
        return new CitationReport(uncited, unknown.ToList());
    }
}
