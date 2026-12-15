namespace Arctolite.Core.Files;

// NO UI here: compiled into the tests.

/// <summary>One choice of a file picker's type list: "Books" with "*.epub;*.pdf".</summary>
public sealed record PickerFilter(string Label, IReadOnlyList<string> Patterns)
{
    /// <summary>"*.*" or "*": every file.</summary>
    public bool IsAll => Patterns.Count == 0 || Patterns.Any(p => p is "*.*" or "*");

    /// <summary>The first plain extension (".epub"), or null for "All files" and patterns without one.</summary>
    public string? FirstExtension => Patterns.Select(PickerFilters.ExtensionOf).FirstOrDefault(e => e is not null);

    /// <summary>A short name for a chip: the label without its "(*.epub;*.pdf)" part.</summary>
    public string ShortLabel
    {
        get
        {
            var l = Label;
            int i = l.LastIndexOf('(');
            if (i > 0 && l.TrimEnd().EndsWith(')')) l = l[..i];
            l = l.Trim();
            return l.Length == 0 ? string.Join(", ", Patterns) : l;
        }
    }

    public bool Matches(string fileName) => IsAll || Patterns.Any(p => PickerFilters.Matches(fileName, p));
}

/// <summary>
/// The Windows file-dialog filter strings ("Books (*.epub;*.pdf)|*.epub;*.pdf|All files|*.*") that Arctolite's own
/// file picker understands too: parsing, matching names and adding the extension a saved file should get.
/// </summary>
public static class PickerFilters
{
    /// <summary>The choices of a filter string, in order (empty for null or blank: every file).</summary>
    public static List<PickerFilter> Parse(string? filter)
    {
        var list = new List<PickerFilter>();
        if (string.IsNullOrWhiteSpace(filter)) return list;
        var parts = filter.Split('|');
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            var patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            list.Add(new PickerFilter(parts[i].Trim(), patterns));
        }
        // A lone pattern with no label ("*.txt").
        if (parts.Length == 1) list.Add(new PickerFilter(parts[0].Trim(), parts[0].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
        return list;
    }

    /// <summary>The extension of a pattern like "*.epub" (".epub"); null for "*.*", "*" or anything with wildcards after the dot.</summary>
    public static string? ExtensionOf(string pattern)
    {
        var p = pattern.Trim();
        int dot = p.LastIndexOf('.');
        if (dot < 0 || dot == p.Length - 1) return null;
        var ext = p[dot..];
        return ext.IndexOfAny(new[] { '*', '?' }) >= 0 ? null : ext.ToLowerInvariant();
    }

    /// <summary>A file name against one wildcard pattern (* and ?), ignoring case: "a.user.js" matches "*.user.js".</summary>
    public static bool Matches(string fileName, string pattern)
    {
        if (pattern is "*" or "*.*") return true;
        return Wild(fileName.AsSpan(), pattern.AsSpan());

        static bool Wild(ReadOnlySpan<char> s, ReadOnlySpan<char> p)
        {
            int si = 0, pi = 0, star = -1, mark = 0;
            while (si < s.Length)
            {
                if (pi < p.Length && (p[pi] == '?' || char.ToLowerInvariant(p[pi]) == char.ToLowerInvariant(s[si]))) { si++; pi++; }
                else if (pi < p.Length && p[pi] == '*') { star = pi++; mark = si; }
                else if (star >= 0) { pi = star + 1; si = ++mark; }
                else return false;
            }
            while (pi < p.Length && p[pi] == '*') pi++;
            return pi == p.Length;
        }
    }

    /// <summary>
    /// The name a saved file gets: unchanged when it already ends in one of the chosen type's extensions (or the type
    /// is "All files" and it has an extension), else with the type's first extension (or <paramref name="defaultExt"/>) added.
    /// </summary>
    public static string EnsureExtension(string name, PickerFilter? filter, string? defaultExt)
    {
        name = name.Trim();
        if (name.Length == 0) return name;
        var def = string.IsNullOrWhiteSpace(defaultExt) ? null : (defaultExt.StartsWith('.') ? defaultExt : "." + defaultExt);
        if (filter is not null && !filter.IsAll)
        {
            if (filter.Matches(name)) return name;
            var ext = filter.FirstExtension ?? def;
            return ext is null ? name : name + ext;
        }
        if (Path.HasExtension(name) && !name.EndsWith('.')) return name;
        return def is null ? name : name.TrimEnd('.') + def;
    }

    /// <summary>
    /// A typed save name that's safe as a file name: trimmed, no characters Windows refuses (they become "-"), not a
    /// reserved device name. Empty when nothing usable is left.
    /// </summary>
    public static string CleanFileName(string name)
    {
        var bad = new HashSet<char>("<>:\"/\\|?*");
        var chars = name.Trim().Select(c => c < 32 || bad.Contains(c) ? '-' : c).ToArray();
        var s = new string(chars).Trim().TrimEnd('.', ' ');
        var stem = s.Contains('.') ? s[..s.IndexOf('.')] : s;
        string[] reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
        if (reserved.Contains(stem.ToUpperInvariant())) s = "_" + s;
        return s;
    }
}
