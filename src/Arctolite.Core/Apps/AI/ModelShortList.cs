namespace Arctolite.Core.Apps.AI;

/// <summary>
/// The collapsed model list (the intro's AI page and Arctolite AI's Models sheet): only Gemma 3 1B (the default), plus
/// any model that is picked, in use, downloaded or downloading, so nobody has to scroll past 50-odd models unless they
/// want to. "Show all models (N)" expands it; a search always looks through every model.
/// </summary>
public static class ModelShortList
{
    /// <summary>
    /// True when <paramref name="key"/> stays in the collapsed list: the default model, the picked/in-use one
    /// (<paramref name="selectedKey"/>), or one <paramref name="keep"/> says to keep (downloaded or downloading).
    /// </summary>
    public static bool Keeps(string key, string? selectedKey, Func<string, bool>? keep = null, string defaultKey = ModelCatalog.DefaultKey) =>
        string.Equals(key, defaultKey, StringComparison.OrdinalIgnoreCase)
        || (!string.IsNullOrEmpty(selectedKey) && string.Equals(key, selectedKey, StringComparison.OrdinalIgnoreCase))
        || (keep?.Invoke(key) ?? false);

    /// <summary>
    /// The models to list, in catalogue order. Expanded, or with a search typed: every model that
    /// <paramref name="matches"/> (all of them when there's no matcher). Collapsed with no search: just the
    /// <see cref="Keeps"/> ones.
    /// </summary>
    public static IReadOnlyList<T> Visible<T>(IEnumerable<T> all, Func<T, string> keyOf, bool expanded, string? query, string? selectedKey,
        Func<string, bool>? keep = null, Func<T, string, bool>? matches = null, string defaultKey = ModelCatalog.DefaultKey)
    {
        var q = (query ?? "").Trim();
        if (expanded || q.Length > 0)
            return all.Where(m => q.Length == 0 || matches is null || matches(m, q)).ToList();
        return all.Where(m => Keeps(keyOf(m), selectedKey, keep, defaultKey)).ToList();
    }

    /// <summary>True when the list is collapsed: no search, not expanded (the expander shows then).</summary>
    public static bool Collapsed(bool expanded, string? query) => !expanded && string.IsNullOrWhiteSpace(query);

    /// <summary>The expander's words: "Show all models (54)" collapsed, "Show fewer models" expanded.</summary>
    public static string ExpanderText(bool expanded, int total) => expanded ? "Show fewer models" : $"Show all models ({total})";
}
