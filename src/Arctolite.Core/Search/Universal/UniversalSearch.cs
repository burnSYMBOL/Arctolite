using System.Text;

namespace Arctolite.Core.Search.Universal;

/// <summary>
/// One hit from an app's own data (a note, a message, an event…). <see cref="AppKey"/> and <see cref="Argument"/>
/// open it: the launcher hands the argument to that app's opener, which shows the item itself.
/// </summary>
/// <param name="Title">The big line (a note's title, a mail's subject).</param>
/// <param name="Subtitle">The second line (sender and a snippet, the folder, the date).</param>
/// <param name="IconKey">What kind of thing it is ("note", "mail", "message", "event", "chat", "reminder", "verse", "file", "folder").</param>
/// <param name="AppKey">The Arctolite app that opens it ("notes", "mail"… or "files" for a file).</param>
/// <param name="Argument">The deep link for the app's opener (a path, "arctolite-mail:message/…").</param>
/// <param name="Score">Higher is better; comparable across providers (see <see cref="SearchText.Score"/>).</param>
/// <param name="When">When it was written, sent or happens (for ties and recency).</param>
public sealed record SearchResult(string Title, string? Subtitle, string IconKey, string AppKey, string? Argument, double Score, DateTime? When = null);

/// <summary>What was typed, split into normalised words (accents and case folded).</summary>
public sealed class SearchQuery
{
    public string Text { get; }
    public string Normalized { get; }
    public IReadOnlyList<string> Terms { get; }
    /// <summary>Results wanted per provider.</summary>
    public int Max { get; init; } = 5;
    public DateTime Now { get; init; } = DateTime.Now;

    public SearchQuery(string text)
    {
        Text = (text ?? "").Trim();
        Normalized = SearchIndex.Normalize(Text);
        Terms = Normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct().Take(8).ToArray();
    }

    /// <summary>Too short to search app content (one letter matches everything).</summary>
    public bool TooShort => Normalized.Replace(" ", "").Length < 2;
}

/// <summary>
/// Searches one app's stored data. Providers run on a background thread, must honour the token, and must never
/// write to the app's files (read-only, or a private copy).
/// </summary>
public interface ISearchProvider
{
    /// <summary>Stable id, also the Settings toggle's key ("notes", "mail", "messages", "calendar", "ai", "reminders", "bible", "files").</summary>
    string Key { get; }
    /// <summary>The section heading ("Notes", "Mail").</summary>
    string Title { get; }
    /// <summary>The app whose data it searches (hidden or locked apps are left out).</summary>
    string AppKey { get; }
    Task<IReadOnlyList<SearchResult>> SearchAsync(SearchQuery query, CancellationToken ct);
}

/// <summary>One provider's results, best first.</summary>
public sealed record SearchGroup(string Key, string Title, string AppKey, IReadOnlyList<SearchResult> Results)
{
    public double Best => Results.Count == 0 ? 0 : Results.Max(r => r.Score);
}

/// <summary>
/// Runs the providers side by side off the UI thread. Each provider's group is reported as soon as it's ready
/// (incremental), nothing is reported after cancellation, and a slow or failing provider is cut off on its own
/// without holding the others up.
/// </summary>
public sealed class UniversalSearch
{
    readonly IReadOnlyList<ISearchProvider> _providers;
    public UniversalSearch(IEnumerable<ISearchProvider> providers) => _providers = providers.ToList();

    public IReadOnlyList<ISearchProvider> Providers => _providers;

    /// <summary>Time each provider gets before it's left out of this query.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Searches every provider <paramref name="include"/> allows. <paramref name="onGroup"/> runs on a worker thread
    /// once per provider that found something. Completes when all are done (or cancelled). Errors are passed to
    /// <paramref name="onError"/> and otherwise ignored.
    /// </summary>
    public async Task RunAsync(SearchQuery query, Func<ISearchProvider, bool> include, Action<SearchGroup> onGroup, CancellationToken ct, Action<ISearchProvider, Exception>? onError = null)
    {
        if (query.TooShort) return;
        var tasks = _providers.Where(include).Select(p => Task.Run(async () =>
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);
            try
            {
                var found = await p.SearchAsync(query, cts.Token).ConfigureAwait(false);
                if (ct.IsCancellationRequested || found.Count == 0) return;
                var top = Rank(found, query.Max);
                if (!ct.IsCancellationRequested) onGroup(new SearchGroup(p.Key, p.Title, p.AppKey, top));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { onError?.Invoke(p, ex); }
        }, CancellationToken.None)).ToList();
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>Best first: score, then the newest.</summary>
    public static IReadOnlyList<SearchResult> Rank(IEnumerable<SearchResult> results, int max) =>
        results.Where(r => r.Score > 0)
            .OrderByDescending(r => r.Score)
            .ThenByDescending(r => r.When ?? DateTime.MinValue)
            .Take(Math.Max(1, max)).ToList();

    /// <summary>Groups in the order to show: the one with the best hit first.</summary>
    public static IReadOnlyList<SearchGroup> Order(IEnumerable<SearchGroup> groups) =>
        groups.OrderByDescending(g => g.Best).ThenBy(g => g.Title, StringComparer.Ordinal).ToList();
}

/// <summary>Scoring and snippets shared by the providers, so their scores compare.</summary>
public static class SearchText
{
    /// <summary>
    /// How well a title and body match: 0 when a word is missing from both. A title that is the query scores
    /// highest, then one starting with it, then titles with every word (at word starts better), then bodies.
    /// Up to 10 more for something recent (fading over about a month), and for words that start words.
    /// </summary>
    public static double Score(SearchQuery q, string? title, string? body = null, DateTime? when = null, DateTime? now = null)
    {
        if (q.Terms.Count == 0) return 0;
        var t = SearchIndex.Normalize(title ?? "");
        var b = body is null ? "" : SearchIndex.Normalize(body);
        double score;
        if (t.Length > 0 && t == q.Normalized) score = 100;
        else if (t.Length > 0 && t.StartsWith(q.Normalized, StringComparison.Ordinal)) score = 85;
        else if (q.Terms.All(w => t.Contains(w, StringComparison.Ordinal)))
            score = 60 + 4 * q.Terms.Count(w => StartsWord(t, w)) + (t.Contains(q.Normalized, StringComparison.Ordinal) ? 8 : 0);
        else if (q.Terms.All(w => t.Contains(w, StringComparison.Ordinal) || b.Contains(w, StringComparison.Ordinal)))
            score = 30 + 3 * q.Terms.Count(w => t.Contains(w, StringComparison.Ordinal)) + 2 * q.Terms.Count(w => StartsWord(b, w))
                + (b.Contains(q.Normalized, StringComparison.Ordinal) ? 6 : 0);
        else return 0;
        if (when is { } w2)
        {
            var days = Math.Abs(((now ?? q.Now) - w2).TotalDays);
            score += 10 * Math.Exp(-days / 30);
        }
        return score;
    }

    static bool StartsWord(string text, string word)
    {
        for (int i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.Ordinal))
            if (i == 0 || text[i - 1] == ' ') return true;
        return false;
    }

    /// <summary>
    /// A one-line extract of <paramref name="text"/> around the first word of the query found in it (about
    /// <paramref name="width"/> characters, with "…" where it was cut), or its start when none is found.
    /// </summary>
    public static string Snippet(string? text, SearchQuery q, int width = 90)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var flat = Collapse(text, 20_000);
        int at = -1;
        foreach (var w in q.Terms)
        {
            int i = IndexOfFolded(flat, w);
            if (i >= 0 && (at < 0 || i < at)) at = i;
        }
        if (at < 0 || flat.Length <= width) return flat.Length <= width ? flat : flat[..width].TrimEnd() + "…";
        int start = Math.Max(0, at - width / 3);
        // Start at a word.
        if (start > 0) { int sp = flat.LastIndexOf(' ', start); start = sp >= 0 && start - sp < 15 ? sp + 1 : start; }
        int end = Math.Min(flat.Length, start + width);
        var s = flat[start..end].Trim();
        return (start > 0 ? "…" : "") + s + (end < flat.Length ? "…" : "");
    }

    /// <summary>Whitespace (new lines, tabs) collapsed to single spaces, at most <paramref name="max"/> characters.</summary>
    public static string Collapse(string text, int max = int.MaxValue)
    {
        var sb = new StringBuilder(Math.Min(text.Length, max));
        bool space = false;
        foreach (var ch in text)
        {
            if (sb.Length >= max) break;
            if (char.IsWhiteSpace(ch) || char.IsControl(ch)) { if (!space && sb.Length > 0) { sb.Append(' '); space = true; } }
            else { sb.Append(ch); space = false; }
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Where a normalised word starts in <paramref name="text"/>, ignoring case and accents (-1: not found).</summary>
    public static int IndexOfFolded(string text, string word) =>
        System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace);
}
