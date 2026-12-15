namespace Arctolite.Core.Apps.Notes;

/// <summary>Editor line helpers with no UI in them (so they can be tested): comment toggling and indent reading.</summary>
public static class LineTools
{
    /// <summary>
    /// Comments or uncomments lines like Sublime's Ctrl+/: when every non-blank line already starts with the token they're
    /// uncommented, otherwise they all get the token at the smallest indent (blank lines are left alone).
    /// </summary>
    public static string[] ToggleLineComment(IReadOnlyList<string> lines, string token)
    {
        var result = lines.ToArray();
        var nonBlank = lines.Where(l => l.Trim().Length > 0).ToList();
        if (nonBlank.Count == 0) return result;
        bool allCommented = nonBlank.All(l => l.TrimStart().StartsWith(token, StringComparison.Ordinal));
        if (allCommented)
        {
            for (int i = 0; i < result.Length; i++)
            {
                var l = result[i];
                int at = l.Length - l.TrimStart().Length;
                if (l.Trim().Length == 0 || !l.AsSpan(at).StartsWith(token, StringComparison.Ordinal)) continue;
                int cut = token.Length;
                if (at + cut < l.Length && l[at + cut] == ' ') cut++;
                result[i] = l.Remove(at, cut);
            }
        }
        else
        {
            int indent = nonBlank.Min(l => l.Length - l.TrimStart().Length);
            for (int i = 0; i < result.Length; i++)
                if (result[i].Trim().Length > 0) result[i] = result[i].Insert(indent, token + " ");
        }
        return result;
    }

    /// <summary>Wraps or unwraps text in a block comment (for languages without line comments, like HTML and CSS).</summary>
    public static string ToggleBlockComment(string text, string open, string close)
    {
        var t = text.Trim();
        if (t.StartsWith(open, StringComparison.Ordinal) && t.EndsWith(close, StringComparison.Ordinal) && t.Length >= open.Length + close.Length)
        {
            int lead = text.Length - text.TrimStart().Length, trail = text.Length - text.TrimEnd().Length;
            var inner = t[open.Length..^close.Length];
            if (inner.StartsWith(' ')) inner = inner[1..];
            if (inner.EndsWith(' ')) inner = inner[..^1];
            return text[..lead] + inner + text[(text.Length - trail)..];
        }
        return open + " " + text + " " + close;
    }

    /// <summary>How many columns of indentation a line starts with (a tab counts as <paramref name="tabSize"/>).</summary>
    public static int IndentColumns(string line, int tabSize)
    {
        int col = 0;
        foreach (var c in line)
        {
            if (c == ' ') col++;
            else if (c == '\t') col += tabSize - col % tabSize;
            else break;
        }
        return col;
    }

    /// <summary>
    /// Parses a Goto Line entry: "120", "120:8" or ":120" give (line, column); anything else gives null.
    /// </summary>
    public static (int line, int column)? ParseLineColumn(string text)
    {
        var t = text.Trim().TrimStart(':');
        var parts = t.Split(':', ',');
        if (parts.Length == 0 || !int.TryParse(parts[0], out int line) || line < 1) return null;
        int col = 1;
        if (parts.Length > 1 && !(int.TryParse(parts[1], out col) && col >= 1)) col = 1;
        return (line, col);
    }
}
