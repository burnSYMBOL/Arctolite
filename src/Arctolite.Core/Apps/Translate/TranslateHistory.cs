namespace Arctolite.Core.Apps.Translate;

/// <summary>One saved translation.</summary>
public sealed class HistoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Source { get; set; } = "";
    public string Result { get; set; } = "";
    public DateTime When { get; set; }
    public bool Favourite { get; set; }
}

/// <summary>
/// Recent translations and favourites (history.json). Typing "Hel", "Hello", "Hello there" makes one entry, not
/// three: a new text that extends or trims the latest one (same languages, within a minute) replaces it. The same
/// text again moves to the top. Favourites are kept however long the history gets.
/// </summary>
public sealed class TranslateHistory
{
    public const int MaxRecent = 200;
    public const int MaxText = 5000;
    public static readonly TimeSpan MergeWindow = TimeSpan.FromMinutes(1);

    public List<HistoryEntry> Entries { get; set; } = new();

    public IEnumerable<HistoryEntry> Favourites => Entries.Where(e => e.Favourite);

    /// <summary>Whether <paramref name="next"/> is still the same thought as <paramref name="prev"/> (typed on, or corrected).</summary>
    public static bool SameThought(HistoryEntry prev, string from, string to, string source, DateTime now)
    {
        if (prev.From != from || prev.To != to || now - prev.When > MergeWindow) return false;
        var a = prev.Source.Trim();
        var b = source.Trim();
        return a.Length > 0 && b.Length > 0 && (b.StartsWith(a, StringComparison.Ordinal) || a.StartsWith(b, StringComparison.Ordinal));
    }

    /// <summary>Records a translation and returns its entry (null for empty text).</summary>
    public HistoryEntry? Add(string from, string to, string source, string result, DateTime now)
    {
        source = Clip(source.Trim());
        result = Clip(result.Trim());
        if (source.Length == 0 || result.Length == 0) return null;

        var same = Entries.FirstOrDefault(e => e.From == from && e.To == to && e.Source == source);
        if (same is not null)
        {
            Entries.Remove(same);
            same.Result = result;
            same.When = now;
            Entries.Insert(0, same);
            return same;
        }
        if (Entries.Count > 0 && !Entries[0].Favourite && SameThought(Entries[0], from, to, source, now))
        {
            var e = Entries[0];
            e.Source = source;
            e.Result = result;
            e.When = now;
            return e;
        }
        var entry = new HistoryEntry { From = from, To = to, Source = source, Result = result, When = now };
        Entries.Insert(0, entry);
        Trim();
        return entry;
    }

    /// <summary>Drops the oldest non-favourites beyond <see cref="MaxRecent"/>.</summary>
    public void Trim()
    {
        int kept = 0;
        Entries.RemoveAll(e => !e.Favourite && ++kept > MaxRecent);
    }

    public bool ToggleFavourite(string id)
    {
        var e = Entries.FirstOrDefault(x => x.Id == id);
        if (e is null) return false;
        e.Favourite = !e.Favourite;
        if (!e.Favourite) Trim();
        return e.Favourite;
    }

    public void Remove(string id) => Entries.RemoveAll(e => e.Id == id);

    /// <summary>Clears the history; favourites stay unless <paramref name="favouritesToo"/>.</summary>
    public void Clear(bool favouritesToo = false) => Entries.RemoveAll(e => favouritesToo || !e.Favourite);

    /// <summary>Entries whose text (either side) contains every word of <paramref name="query"/>.</summary>
    public IEnumerable<HistoryEntry> Search(string? query, bool favouritesOnly = false)
    {
        var list = favouritesOnly ? Favourites : Entries;
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return list;
        return list.Where(e => words.All(w => e.Source.Contains(w, StringComparison.CurrentCultureIgnoreCase) || e.Result.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
    }

    static string Clip(string s) => s.Length > MaxText ? s[..MaxText] : s;
}
