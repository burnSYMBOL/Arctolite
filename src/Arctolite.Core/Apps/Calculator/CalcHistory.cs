using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Calculator;

/// <summary>
/// The history tape's search: a calculation matches when its expression or answer contains what you type, whatever
/// the symbols ("x", "*" and "×" are the same, so are "-" and "−", "/" and "÷"), spaces and digit grouping ("1,234" finds
/// 1234). Several words must all match.
/// </summary>
public static class CalcHistory
{
    public const int MaxItems = 500;

    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var raw in s.ToLowerInvariant())
        {
            char c = raw switch
            {
                '×' or '·' or '∗' => '*',
                'x' => '*',
                '−' or '–' or '—' => '-',
                '÷' or '∕' => '/',
                _ => raw,
            };
            if (char.IsWhiteSpace(c) || c is ' ' or ' ' or '\'' or '_') continue;
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>The digits of a number without grouping (both "," and "." grouping are dropped when the other is the decimal point).</summary>
    static string Ungrouped(string s, CultureInfo culture)
    {
        var group = culture.NumberFormat.NumberGroupSeparator;
        var t = s;
        if (group.Length > 0) t = t.Replace(group, "");
        return t.Replace(",", culture.NumberFormat.NumberDecimalSeparator == "," ? "," : "");
    }

    public static bool Matches(string expression, string answer, string query, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (string.IsNullOrWhiteSpace(query)) return true;
        var hay = Normalize(expression) + "=" + Normalize(answer) + "=" + Normalize(Ungrouped(answer, culture)) + "=" + Normalize(Ungrouped(expression, culture));
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var w = Normalize(word);
            if (w.Length == 0) continue;
            if (!hay.Contains(w, StringComparison.Ordinal) && !hay.Contains(Normalize(Ungrouped(word, culture)), StringComparison.Ordinal)) return false;
        }
        return true;
    }

    public static IReadOnlyList<T> Filter<T>(IEnumerable<T> items, Func<T, string> expression, Func<T, string> answer, string query, CultureInfo? culture = null) =>
        items.Where(i => Matches(expression(i), answer(i), query, culture)).ToList();
}
