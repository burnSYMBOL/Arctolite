using System.Text.RegularExpressions;

namespace Arctolite.UI.Apps.Notes;

/// <summary>What a line of a list is made of: "  - [ ] milk".</summary>
readonly record struct ListLine(string Indent, string Mark, string Box, int Length, string Rest)
{
    public bool Numbered => Mark.Length > 1 && char.IsDigit(Mark[0]);
}

/// <summary>Lists, quotes and other line marks of Markdown, as text in and text out.</summary>
static partial class NoteLists
{
    [GeneratedRegex(@"^(\s*)([-*+]|\d{1,9}[.)])(\s+)(\[[ xX]\]\s+)?(.*)$")] private static partial Regex Item();
    [GeneratedRegex(@"^(\s*)((?:>\s?)+)(.*)$")] private static partial Regex Quote();
    [GeneratedRegex(@"^\s{0,3}([-*_])(\s*\1){2,}\s*$")] private static partial Regex Rule();
    public static ListLine? Read(string line)
    {
        if (Rule().IsMatch(line)) return null; var m = Item().Match(line); if (m.Success) return new(m.Groups[1].Value, m.Groups[2].Value, m.Groups[4].Value, m.Groups[5].Index, m.Groups[5].Value);
        // "- [ ]" with nothing after it.
        return null;
    }

    /// <summary>What Return does at <paramref name="at"/> in a list or quote line: the text to put in, or (empty item) how much of the line's start goes and what replaces it. Null: an ordinary line.</summary>
    public static (string? Insert, int Remove, string With)? Return(string line, int at)
    {
        if (Read(line) is { } l) { if (at < l.Length) return null; if (l.Rest.Trim().Length == 0) return (null, line.Length, l.Indent.Length >= 2 ? l.Indent[..^2] + line[l.Indent.Length..] : l.Indent.StartsWith('\t') ? l.Indent[1..] + line[l.Indent.Length..] : ""); return ("\n" + l.Indent + Next(l.Mark) + " " + (l.Box.Length > 0 ? "[ ] " : ""), 0, ""); }
        if (Quote().Match(line) is { Success: true } q && at >= q.Groups[3].Index) return q.Groups[3].Value.Trim().Length == 0 ? (null, line.Length, "") : ("\n" + q.Groups[1].Value + q.Groups[2].Value, 0, ""); return null;
    }
    static string Next(string mark) => char.IsDigit(mark[0]) && int.TryParse(mark[..^1], out int n) ? n + 1 + mark[^1..] : mark;
    /// <summary>The numbers after a new item count on. Gives the lines to change.</summary>
    public static string? Renumber(string line, string indent, ref int next) { if (Read(line) is not { Numbered: true } l || l.Indent != indent) return null; var s = l.Indent + next++ + l.Mark[^1..] + line[(l.Indent.Length + l.Mark.Length)..]; return s; }

    public enum Mark { None, Bullet, Number, Check, Quote, H1, H2, H3 }
    /// <summary>The mark a line has now.</summary>
    public static Mark Of(string line) => Read(line) is { } l ? l.Box.Length > 0 ? Mark.Check : l.Numbered ? Mark.Number : Mark.Bullet : NoteLook.Heading().Match(line) is { Success: true } h ? h.Groups[1].Length switch { 1 => Mark.H1, 2 => Mark.H2, 3 => Mark.H3, _ => Mark.None } : Quote().IsMatch(line) ? Mark.Quote : Mark.None;
    /// <summary>Gives lines a mark, or takes it away when all of them have it already. Empty lines among others stay as they are.</summary>
    public static List<string> Set(IReadOnlyList<string> lines, Mark mark)
    {
        var real = lines.Where(l => l.Trim().Length > 0).ToList(); bool off = real.Count > 0 && real.All(l => Of(l) == mark), one = lines.Count == 1; int n = 1; return lines.Select(l =>
        {
            if (l.Trim().Length == 0 && !one) return l; var indent = l[..(l.Length - l.TrimStart().Length)]; var rest = l.TrimStart(); if (Read(l) is { } i) rest = i.Rest; else if (NoteLook.Heading().Match(l + " ") is { Success: true } h) rest = l[Math.Min(l.Length, h.Length)..].TrimStart(); else if (Quote().Match(l) is { Success: true } q) rest = q.Groups[3].Value; if (off || mark == Mark.None) return indent + rest;
            return mark switch { Mark.Bullet => indent + "- " + rest, Mark.Number => indent + n++ + ". " + rest, Mark.Check => indent + "- [ ] " + rest, Mark.Quote => "> " + rest, Mark.H1 => "# " + rest, Mark.H2 => "## " + rest, Mark.H3 => "### " + rest, _ => l };
        }).ToList();
    }
}
