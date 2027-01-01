using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Calculator;

/// <summary>One line's outcome: an answer, or why there is none (both null: nothing to work out).</summary>
public sealed record NoteResult(NoteValue? Value, string? Error, string? Name = null, bool Heading = false, bool IsTotal = false);

/// <summary>A whole notepad sheet: works every line out from the top, with variables and totals.</summary>
public static partial class NoteSheet
{
    [GeneratedRegex(@"^\s*(\p{L}[\p{L}\p{N}_ ]{0,60}?)\s*([+\-−*×/÷]?=)\s*(.*)$")] private static partial Regex Assign();
    [GeneratedRegex(@"(?i)\bline\s?(\d+)\b")] private static partial Regex LineRefs();
    static readonly HashSet<string> Taken = new(StringComparer.OrdinalIgnoreCase) { "pi", "e", "sum", "total", "average", "avg", "today", "now", "tomorrow", "yesterday", "line", "previous", "prev", "ans", "in", "to", "of", "on", "off", "as", "per", "plus", "minus", "times", "count", "median", "grand total" };

    public static IReadOnlyList<NoteResult> Work(string text, CurrencyRates? rates = null, DateTime? now = null, bool radians = false, bool? monthFirst = null)
    {
        var lines = text.Replace("\r", "").Split('\n'); var done = new List<NoteResult>(lines.Length); var ops = new NoteOps(rates);
        NoteValue Total(string what)
        {
            if (what == "previous") { for (int i = done.Count - 1; i >= 0; i--) if (done[i].Value is { } v) return v; throw new NoteException("There is no answer above this line"); }
            // The block above: up to an empty line, a heading or the last total. A grand total takes everything that isn't a total itself.
            var l = new List<NoteValue>(); for (int i = done.Count - 1; i >= 0; i--) { var r = done[i]; bool grand = what == "grand total"; if (!grand && (r.Heading || r.IsTotal || lines[i].Trim().Length == 0)) { if (l.Count > 0 || r.IsTotal || r.Heading) break; continue; } if (!r.IsTotal && r.Value is { Kind: NoteKind.Number } v) l.Add(v); }
            l.Reverse(); return NoteMath.Combine(ops, l, what == "grand total" ? "sum" : what);
        }
        var c = new NoteContext { Rates = rates, Now = now ?? DateTime.Now, Radians = radians, MonthFirst = monthFirst ?? CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern.StartsWith("M", StringComparison.OrdinalIgnoreCase), Total = Total, Line = n => n >= 1 && n <= done.Count ? done[n - 1].Value ?? throw new NoteException($"Line {n} has no answer") : throw new NoteException(n == done.Count + 1 ? "A line can't use its own answer" : $"Line {n} isn't above this one") };
        foreach (var raw in lines)
        {
            var line = raw.Trim(); if (line.StartsWith('#')) { done.Add(new(null, null, Heading: true)); continue; } if (line.Length == 0) { done.Add(new(null, null)); continue; }
            string? name = null, sum = line; string op = "=";
            if (Assign().Match(line) is { Success: true } m && !Taken.Contains(m.Groups[1].Value.Trim()) && m.Groups[3].Value.Trim().Length > 0) { name = Spaces(m.Groups[1].Value); op = m.Groups[2].Value; sum = m.Groups[3].Value; }
            try
            {
                var v = NoteMath.Evaluate(sum, c);
                if (name is not null && v is not null && op.Length > 1) { var was = c.Variables.TryGetValue(name, out var w) ? w : throw new NoteException($"There is no \"{name}\" above this line"); v = op[0] switch { '+' => ops.Add(was, v), '-' or '−' => ops.Add(was, v, true), '*' or '×' => ops.Multiply(was, v), _ => ops.Divide(was, v) }; }
                if (v is not null) _ = NoteFormat.Text(v); // (what can't be written says so here)
                if (name is not null && v is not null) c.Variables[name] = v; done.Add(new(v, null, name, IsTotal: v is not null && TotalLine().IsMatch(sum)));
            }
            catch (Exception e) when (e is NoteException or CalcException) { if (name is not null) c.Variables.Remove(name); done.Add(new(null, e.Message == "Error" ? "That has no answer" : e.Message == "Overflow" ? "That is too big" : e.Message, name)); }
            catch (OverflowException) { done.Add(new(null, "That is too big", name)); }
        }
        return done;
    }
    static string Spaces(string s) => string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    [GeneratedRegex(@"(?i)^\s*([^\d:]*:\s*)?(sum|total|subtotal|grand total|average|avg|mean|median|count|min|max|minimum|maximum)\b(?!\s*\()|^\s*(sum|total|subtotal|grand total|average)\s*:\s*$")] private static partial Regex TotalLine();

    /// <summary>
    /// After lines were added or taken out above them, "line 5" should still mean the same line. Gives the text with its
    /// references moved along (or the same text when there is nothing to move).
    /// </summary>
    public static string MoveReferences(string before, string after)
    {
        var a = before.Replace("\r", "").Split('\n'); var b = after.Replace("\r", "").Split('\n'); int by = b.Length - a.Length; if (by == 0 || !LineRefs().IsMatch(after)) return after;
        int same = 0; while (same < a.Length && same < b.Length && a[same] == b[same]) same++; int tail = 0; while (tail < a.Length - same && tail < b.Length - same && a[^(tail + 1)] == b[^(tail + 1)]) tail++;
        int from = a.Length - tail; // lines after this one (counted from 0) moved
        // A line broken in two: its number goes with the half that has the sum in it.
        if (by > 0 && same < a.Length && from == same + 1) { int at = same; while (at < same + by && b[at].Trim() is var t && (t.Length == 0 || t[0] == '#' || t.StartsWith("//"))) at++; if (at > same) for (int i = b.Length - tail; i < b.Length; i++) b[i] = LineRefs().Replace(b[i], m => m.Groups[1].Value == (same + 1).ToString(CultureInfo.InvariantCulture) ? m.Value[..^m.Groups[1].Length] + "\u0001" + (at + 1).ToString(CultureInfo.InvariantCulture) : m.Value); }
        for (int i = b.Length - tail; i < b.Length; i++) b[i] = LineRefs().Replace(b[i], m => int.TryParse(m.Groups[1].Value, out var n) && n > from ? m.Value[..^m.Groups[1].Length] + (n + by).ToString(CultureInfo.InvariantCulture) : m.Value);
        return string.Join('\n', b).Replace("\u0001", "");
    }

    /// <summary>The sheet as text with its answers ("3 × 4 = 12"), for sharing.</summary>
    public static string WithAnswers(string text, IReadOnlyList<NoteResult> results, int? places = null)
    {
        var lines = text.Replace("\r", "").Split('\n'); return string.Join('\n', lines.Select((l, i) => i < results.Count && results[i].Value is { } v ? $"{l.TrimEnd().TrimEnd('=').TrimEnd()} = {NoteFormat.Text(v, places)}" : l));
    }
}
