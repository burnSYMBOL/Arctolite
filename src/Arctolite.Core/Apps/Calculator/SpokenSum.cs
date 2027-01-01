using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Calculator;

/// <summary>Turns a sum as it's said ("what's twenty five times four and a half", "two hundred plus ten percent") into one with digits.</summary>
public static partial class SpokenSum
{
    static readonly Dictionary<string, int> Small = new()
    {
        ["zero"] = 0, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14, ["fifteen"] = 15, ["sixteen"] = 16, ["seventeen"] = 17, ["eighteen"] = 18, ["nineteen"] = 19,
        ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["fourty"] = 40, ["fifty"] = 50, ["sixty"] = 60, ["seventy"] = 70, ["eighty"] = 80, ["ninety"] = 90,
    };
    static readonly Dictionary<string, decimal> Scale = new() { ["thousand"] = 1000, ["million"] = 1000000, ["billion"] = 1000000000 };
    [GeneratedRegex(@"\p{L}+|\d[\d.,]*|\S")] private static partial Regex Parts();
    [GeneratedRegex(@"^\s*(hey\s+\w+\s*,?\s*)?(what('s|’s| is| does)|how much (is|are)|calculate|compute|work out|please|tell me)\s+", RegexOptions.IgnoreCase)] private static partial Regex Lead();

    public static string ToSum(string said)
    {
        var s = said.Trim(); while (Lead().Match(s) is { Success: true, Length: > 0 } m) s = s[m.Length..]; s = Regex.Replace(s, @"[?!.]+\s*$|\b(equals?|make|makes|come to|please)\s*[?.]*\s*$", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"(?i)\bopen (?:bracket|parenthesis)\b", "("); s = Regex.Replace(s, @"(?i)\bclose (?:bracket|parenthesis)\b", ")"); s = Regex.Replace(s, @"(?i)\bper\s?cent\b", "%"); s = Regex.Replace(s, @"(?i)\b(?:multiplied by|multiply by)\b", "×"); s = Regex.Replace(s, @"(?i)\b(?:divided by|divide by|over)\b", "÷"); s = Regex.Replace(s, @"(?i)\b(?:to the power(?: of)?|raised to(?: the)?)\b", "^"); s = Regex.Replace(s, "-(?=\\p{L})", " ");
        var words = Parts().Matches(s).Select(x => x.Value).ToList(); var o = new List<string>(); int i = 0;
        while (i < words.Count)
        {
            var w = words[i].ToLowerInvariant(); if (ReadNumber(words, ref i) is { } n) { o.Add(n.ToString(CultureInfo.InvariantCulture)); continue; } i++;
            o.Add(w switch { "times" or "x" => "×", "plus" or "add" or "added" => "+", "minus" or "less" or "subtract" => "−", "point" => ".", _ => words[i - 1] });
        }
        return string.Join(' ', o).Replace("( ", "(").Replace(" )", ")").Replace(" %", "%").Replace("$ ", "$").Replace("€ ", "€").Replace("£ ", "£");
    }

    static decimal? ReadNumber(List<string> w, ref int i)
    {
        int at = i; decimal total = 0, now = 0; bool any = false; string L(int n) => n < w.Count ? w[n].ToLowerInvariant() : ""; bool Num(int n) => Small.ContainsKey(L(n));
        if (L(at) is "a" or "an" && (L(at + 1) == "hundred" || Scale.ContainsKey(L(at + 1)))) { now = 1; at++; any = true; }
        bool digits = false; if (!any && decimal.TryParse(L(at).Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var typed)) { if (!(L(at + 1) == "hundred" || Scale.ContainsKey(L(at + 1)) || L(at + 1) == "and" && L(at + 2) == "a" && L(at + 3) == "half")) return null; now = typed; at++; any = digits = true; }
        while (at < w.Count)
        {
            var x = L(at);
            if (Small.TryGetValue(x, out var v)) { if (any && (now % 100 != 0 && !(now % 10 == 0 && now % 100 >= 20 && v < 10))) break; now += v; any = true; at++; }
            else if (x == "hundred" && any) { now = (now == 0 ? 1 : now) * 100; at++; } else if (Scale.TryGetValue(x, out var k) && any) { total += (now == 0 ? 1 : now) * k; now = 0; at++; }
            else if (x == "and" && any && !digits | total + now >= 100 && Num(at + 1) && (now % 100 == 0 && now != 0 || now == 0 && total != 0)) at++; else break;
        }
        if (!any) { if (L(at) is "half" && L(at + 1) != "of") { i = at + 1; return 0.5m; } if (L(at) == "point" && Num(at + 1)) any = true; else return null; }
        if (L(at) == "point" && Num(at + 1)) { at++; decimal place = 0.1m; while (Small.TryGetValue(L(at), out var d) && d < 10) { now += d * place; place /= 10; at++; } }
        if (L(at) == "and" && L(at + 1) == "a" && L(at + 2) is "half" or "quarter") { now += L(at + 2) == "half" ? 0.5m : 0.25m; at += 3; }
        i = at; return total + now;
    }
}
