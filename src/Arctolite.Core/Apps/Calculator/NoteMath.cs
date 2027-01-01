using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.Calculator;

/// <summary>What a line may refer to: variables, the lines above, today, the exchange rates.</summary>
public sealed class NoteContext
{
    public Dictionary<string, NoteValue> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>"sum", "average", "count", "min", "max", "median", "previous" of the lines above.</summary>
    public Func<string, NoteValue>? Total { get; init; }
    /// <summary>The answer of line n.</summary>
    public Func<int, NoteValue>? Line { get; init; }
    public CurrencyRates? Rates { get; init; }
    public DateTime Now { get; init; } = DateTime.Now;
    public bool Radians { get; init; }
    /// <summary>12/31/2026 (true) or 31/12/2026.</summary>
    public bool MonthFirst { get; init; } = CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern.StartsWith("M", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Reads one line of the notepad: sums with ordinary words around them ("Hotel 3 nights × 120 €"), units, money, percentages
/// ("200 + 10%", "20% off $50", "15 as % of 60"), days ("today + 3 weeks", "days until 24 Dec"), functions and variables.
/// Precedence as everywhere: brackets, powers, × ÷, + −.
/// </summary>
public sealed partial class NoteMath
{
    delegate NoteValue Ev();
    enum K { Num, Word, Op, Date }
    readonly record struct Tok(K Kind, string T, CalcValue N, NoteValue? D, bool Glued) { public bool Is(string op) => Kind == K.Op && T == op; public bool W(params string[] any) => Kind == K.Word && any.Contains(T, StringComparer.OrdinalIgnoreCase); }

    readonly NoteContext _c; readonly NoteOps _o; List<Tok> _t = []; int _i; bool _totals;
    NoteMath(NoteContext c) { _c = c; _o = new(c.Rates); }

    /// <summary>The answer of a line, null when there's nothing in it to work out. <see cref="NoteException"/> or <see cref="CalcException"/> when there is but it has no answer.</summary>
    public static NoteValue? Evaluate(string line, NoteContext c) => new NoteMath(c).Run(Tidy(line));

    /// <summary>A whole sum and nothing but a sum (no words left out), for the calculator: null when it isn't one or has no answer.</summary>
    public static NoteValue? Calculate(string sum, NoteContext c, out string? error)
    {
        error = null; var m = new NoteMath(c) { _totals = false }; m._t = m.Lex(Tidy(sum)); if (m._t.Count == 0) return null; m._i = 0;
        if (m.Conv() is not { } e || m._i < m._t.Count) return null;
        try { return e(); } catch (Exception x) when (x is NoteException or CalcException) { error = x.Message; return null; } catch (OverflowException) { error = "That is too big"; return null; }
    }
    /// <summary>A line without its comment, heading mark, trailing "=" or "what is".</summary>
    static string Tidy(string s)
    {
        s = s.Trim(); int at = s.IndexOf("//", StringComparison.Ordinal); if (at >= 0 && !(at > 0 && s[at - 1] == ':')) s = s[..at]; if (s.StartsWith('#')) return "";
        s = Quoted().Replace(s, " "); s = Ask().Replace(s, ""); return s.Trim().TrimEnd('=', '?', ' ');
    }
    [GeneratedRegex("(?<!\\d)\"[^\"]*\"")] private static partial Regex Quoted();
    [GeneratedRegex(@"^\s*(what('s|’s| is| are)|how much (is|are)|calculate|compute|work out)\s+(?!%|percent)", RegexOptions.IgnoreCase)] private static partial Regex Ask();
    [GeneratedRegex(@"^\s*([^\d:=]*\p{L}[^:=]*):(\s+|$)")] private static partial Regex Label();

    NoteValue? Run(string s)
    {
        if (s.Length == 0) return null;
        if (Label().Match(s) is { Success: true } m) { var rest = s[m.Length..]; if (rest.Trim().Length == 0) { rest = m.Groups[1].Value; if (!Totals.ContainsKey(rest.Trim())) return null; } s = rest; }
        var all = Lex(s); if (all.Count == 0) return null; _totals = true; _t = all;
        if (Whole() is { } whole) return whole();
        // Then without the words nobody here knows ("nights", "people")…
        _totals = false; var kept = all.Where((t, i) => t.Kind != K.Word || Known(all, i)).ToList(); if (!kept.Any(Counts)) return null;
        if (kept.Count < all.Count) { _t = kept; if (Whole() is { } w) return w(); }
        // …and last the part of the line that makes most sense: money before units before plain numbers, the later before the earlier.
        _t = kept; Ev? best = null; int score = -1;
        for (int from = 0; from < kept.Count; from++)
        {
            if (from > 0 && kept[from - 1] is { Kind: K.Op, T: "-" } && kept[from].Glued && (from == 1 || kept[from - 2].Kind != K.Num)) continue; // "−5" is found from its sign
            _i = from; if (Conv() is not { } e || _i == from) continue; var part = kept.GetRange(from, _i - from); if (!part.Any(Counts)) continue;
            int n = part.Count(t => t.Kind == K.Num) * 10 + (part.Any(t => t.Kind == K.Date || t.Kind == K.Word && Variable(t.T)) ? 5 : 0) + (part.Any(t => t.Kind is K.Word or K.Op && NoteUnits.Find(t.T, HasRate) is { IsCurrency: true }) ? 100 : 0) + (part.Any(t => t.Kind == K.Word && NoteUnits.Find(t.T, HasRate) is not null) ? 5 : 0);
            if (n >= score) { score = n; best = e; }
        }
        return best?.Invoke();
        bool Counts(Tok t) => t.Kind == K.Num || t.Kind == K.Word && (Variable(t.T) || LineRef(t.T));
        Ev? Whole() { _i = 0; return Conv() is { } e && _i == _t.Count ? e : null; }
    }
    bool HasRate(string code) => _c.Rates?.Has(code) == true;
    bool Variable(string w) => _c.Variables.ContainsKey(w) || _c.Variables.Keys.Any(k => k.StartsWith(w + " ", StringComparison.OrdinalIgnoreCase));
    static bool LineRef(string w) => w.StartsWith("line", StringComparison.OrdinalIgnoreCase) && w.Length > 4 && w[4..].All(char.IsAsciiDigit);
    static readonly HashSet<string> Words = new(StringComparer.OrdinalIgnoreCase) { "plus", "minus", "times", "multiplied", "divided", "by", "mod", "of", "on", "off", "in", "to", "as", "into", "is", "what", "per", "percent", "squared", "cubed", "until", "till", "since", "between", "from", "after", "before", "ago", "pi", "e", "half", "third", "quarter", "million", "billion", "thousand", "trillion", "dozen", "rounded", "nearest", "decimals", "digits", "hex", "binary", "octal", "fraction", "line", "previous", "prev", "ans" };
    bool Known(List<Tok> t, int i)
    {
        var w = t[i].T; if (Words.Contains(w) || Functions.Contains(w) || Variable(w) || LineRef(w) || NoteUnits.Find(w, HasRate) is not null) return true;
        for (int n = 2; n <= NoteUnits.MaxWords; n++) for (int s = Math.Max(0, i - n + 1); s <= i && s + n <= t.Count; s++) if (t.Skip(s).Take(n).All(x => x.Kind == K.Word) && NoteUnits.Find(string.Join(' ', t.Skip(s).Take(n).Select(x => x.T))) is not null) return true;
        return _c.Variables.Keys.Any(k => k.Contains(' ') && k.Split(' ').Contains(w, StringComparer.OrdinalIgnoreCase));
    }

    // ───────── words, numbers and signs ─────────

    const string Months = "jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sept?(?:ember)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?";
    [GeneratedRegex(@"\G(\d{4})-(\d{1,2})-(\d{1,2})(?!\d)")] private static partial Regex Iso();
    [GeneratedRegex(@"\G(\d{1,2})\.(\d{1,2})\.(\d{4})(?!\d)")] private static partial Regex Dotted();
    [GeneratedRegex(@"\G(\d{1,2})/(\d{1,2})/(\d{4})(?!\d)")] private static partial Regex Slashed();
    [GeneratedRegex(@"\G(\d{1,2})(?:st|nd|rd|th|\.)?\s+(?:of\s+)?(" + Months + @")\.?(?!\p{L})(?:,?\s+(\d{4})(?!\d|\s*[€$£¥%×*]))?", RegexOptions.IgnoreCase)] private static partial Regex DayMonth();
    [GeneratedRegex(@"\G(" + Months + @")\.?\s+(\d{1,2})(?:st|nd|rd|th)?(?![\d.,]*\d)(?!\s*[€$£¥%×*/])(?:,?\s+(\d{4})(?!\d))?", RegexOptions.IgnoreCase)] private static partial Regex MonthDay();
    [GeneratedRegex(@"\G(" + Months + @")\.?\s+(\d{4})(?!\d)", RegexOptions.IgnoreCase)] private static partial Regex MonthYear();
    [GeneratedRegex(@"\G(\d{1,2})(?::(\d{2}))(?::(\d{2}))?\s*(am|pm|a\.m\.|p\.m\.)?(?![\p{L}\d:])", RegexOptions.IgnoreCase)] private static partial Regex Time();
    [GeneratedRegex(@"\G(\d{1,2})\s*(am|pm)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Hour();
    [GeneratedRegex(@"\G(?:(next|last|this)\s+)?(monday|tuesday|wednesday|thursday|friday|saturday|sunday)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Weekday();
    [GeneratedRegex(@"\G(next|last)\s+(week|month|year)(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Near();
    [GeneratedRegex(@"\G\d{1,3}(?:\.\d{3})+,\d+(?!\d)|\G\d{1,3}(?:\.\d{3}){2,}(?![\d.])")] private static partial Regex European();
    [GeneratedRegex(@"\Gl\s*/\s*100\s*km(?!\p{L})", RegexOptions.IgnoreCase)] private static partial Regex Per100();
    [GeneratedRegex(@"\G(?:US|CA|AU|NZ|HK|MX|C|A|S|R)\$")] private static partial Regex Dollar();

    static int Month(string s) => Array.IndexOf(["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"], s[..3].ToLowerInvariant()) + 1;
    static NoteValue? Day(int y, int m, int d) => y is >= 1 and <= 9999 && m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m) ? NoteValue.Day(new(y, m, d)) : null;

    /// <summary>Days written without a year: "until" one means the next, "since" the last.</summary>
    readonly HashSet<DateTime> _yearless = [];
    /// <summary>A day or a time of day at this place in the text, and how long it is.</summary>
    (NoteValue V, int Length)? ReadDay(string s, int i)
    {
        int I(Group g) => int.Parse(g.Value, CultureInfo.InvariantCulture); int year = _c.Now.Year; Match m; NoteValue? v = null; int len = 0;
        bool digit = char.IsAsciiDigit(s[i]);
        if (digit)
        {
            if ((m = Iso().Match(s, i)).Success) v = Day(I(m.Groups[1]), I(m.Groups[2]), I(m.Groups[3])); else if ((m = Dotted().Match(s, i)).Success) v = Day(I(m.Groups[3]), I(m.Groups[2]), I(m.Groups[1]));
            else if ((m = Slashed().Match(s, i)).Success) { int a = I(m.Groups[1]), b = I(m.Groups[2]); bool first = _c.MonthFirst ? a <= 12 : b > 12; v = Day(I(m.Groups[3]), first ? a : b, first ? b : a); }
            else if ((m = DayMonth().Match(s, i)).Success) { v = Day(m.Groups[3].Success ? I(m.Groups[3]) : year, Month(m.Groups[2].Value), I(m.Groups[1])); if (!m.Groups[3].Success && v is not null) _yearless.Add(v.Date); }
        }
        else if ((m = MonthDay().Match(s, i)).Success) { v = Day(m.Groups[3].Success ? I(m.Groups[3]) : year, Month(m.Groups[1].Value), I(m.Groups[2])); if (!m.Groups[3].Success && v is not null) _yearless.Add(v.Date); } else if ((m = MonthYear().Match(s, i)).Success) v = Day(I(m.Groups[2]), Month(m.Groups[1].Value), 1);
        else if ((m = Weekday().Match(s, i)).Success)
        {
            var want = Enum.Parse<DayOfWeek>(m.Groups[2].Value, true); int ahead = ((int)want - (int)_c.Now.DayOfWeek + 7) % 7; if (m.Groups[1].Value.ToLowerInvariant() is var w && w == "last") ahead = ahead == 0 ? -7 : ahead - 7; else if (ahead == 0 && w == "next") ahead = 7; v = NoteValue.Day(_c.Now.Date.AddDays(ahead));
        }
        else if ((m = Near().Match(s, i)).Success) { int n = m.Groups[1].Value.Equals("last", StringComparison.OrdinalIgnoreCase) ? -1 : 1; v = NoteValue.Day(m.Groups[2].Value.ToLowerInvariant() switch { "week" => _c.Now.Date.AddDays(7 * n), "month" => _c.Now.Date.AddMonths(n), _ => _c.Now.Date.AddYears(n) }); }
        else foreach (var (w, d) in new[] { ("today", 0), ("tomorrow", 1), ("yesterday", -1), ("now", 0) }) if (string.Compare(s, i, w, 0, w.Length, StringComparison.OrdinalIgnoreCase) == 0 && (i + w.Length == s.Length || !char.IsLetterOrDigit(s[i + w.Length]))) return (w == "now" ? NoteValue.Day(_c.Now, true) : NoteValue.Day(_c.Now.Date.AddDays(d)), w.Length);
        if (v is not null) { len = m.Length; int j = i + len; if (s.AsSpan(j).StartsWith(" at ", StringComparison.OrdinalIgnoreCase)) j += 4; else if (j < s.Length && s[j] is ' ' or 'T') j++; else j = -1; if (j > 0 && j < s.Length && ReadTime(s, j) is { } t) return (v with { Date = v.Date.Date + t.T, HasTime = true }, j + t.Length - i); return (v, len); }
        return digit && ReadTime(s, i) is { } u ? (NoteValue.Clock(_c.Now.Date + u.T), u.Length) : null;
    }
    static (TimeSpan T, int Length)? ReadTime(string s, int i)
    {
        var m = Time().Match(s, i); int h, min = 0, sec = 0; string ap;
        if (m.Success) { h = int.Parse(m.Groups[1].Value); min = int.Parse(m.Groups[2].Value); sec = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0; ap = m.Groups[4].Value; } else if ((m = Hour().Match(s, i)).Success) { h = int.Parse(m.Groups[1].Value); ap = m.Groups[2].Value; } else return null;
        if (ap.Length > 0) { if (h is < 1 or > 12) return null; h = h % 12 + (ap[0] is 'p' or 'P' ? 12 : 0); }
        return h < 24 && min < 60 && sec < 60 ? (new(h, min, sec), m.Length) : null;
    }

    List<Tok> Lex(string s)
    {
        var l = new List<Tok>(); int i = 0, depth = 0; var calls = new Stack<int>(); bool Letter(char c) => char.IsLetter(c) && c is not ('π' or 'ʸ') || c is '_' or '°' or 'µ' or 'μ';
        while (i < s.Length)
        {
            var c = s[i]; bool glued = i > 0 && !char.IsWhiteSpace(s[i - 1]); if (char.IsWhiteSpace(c)) { i++; continue; }
            if (!(glued && i > 0 && (char.IsLetterOrDigit(s[i - 1]) || s[i - 1] == '.')) && (char.IsAsciiDigit(c) || char.IsLetter(c)) && ReadDay(s, i) is { } day) { l.Add(new(K.Date, s.Substring(i, day.Length), 0, day.V, glued)); i += day.Length; continue; }
            if (char.IsAsciiDigit(c) || c == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1])) { l.Add(new(K.Num, "", Number(s, ref i, calls.Count > 0 && calls.Peek() == depth), null, glued)); continue; }
            if (Dollar().Match(s, i) is { Success: true } dl && !(glued && char.IsLetter(s[i - 1]))) { l.Add(new(K.Word, dl.Value, 0, null, glued)); i += dl.Length; continue; }
            if (Letter(c))
            {
                if (Per100().Match(s, i) is { Success: true } p) { l.Add(new(K.Word, "L/100km", 0, null, glued)); i += p.Length; continue; }
                int from = i; while (i < s.Length && (Letter(s[i]) || char.IsAsciiDigit(s[i]) || s[i] == '’' && i + 1 < s.Length && char.IsLetter(s[i + 1]) || s[i] == '\'' && i + 1 < s.Length && char.IsLetter(s[i + 1]))) i++; var w = s[from..i];
                if (i + 1 < s.Length && s[i] == '/' && s[i + 1] is 's' or 'h' && (i + 2 == s.Length || !char.IsLetterOrDigit(s[i + 2]) && s[i + 2] is not ('²' or '³' or '^')) && NoteUnits.Find(s[from..(i + 2)]) is not null) { i += 2; w = s[from..i]; } // Mbit/s, km/h
                // "3 x 4", "3x4", "3 m x 2 m": times, unless there is a variable called x.
                if (w[0] is 'x' or 'X' && l.Count > 0 && !_c.Variables.ContainsKey("x")) { int n = i; while (n < s.Length && s[n] == ' ') n++; if (w.Length == 1 && n < s.Length && (char.IsAsciiDigit(s[n]) || s[n] is '.' or '(' or '$' or '€' or '£') || w.Length > 1 && w.Skip(1).All(char.IsAsciiDigit) && l[^1].Kind == K.Num) { l.Add(new(K.Op, "*", 0, null, glued)); if (w.Length > 1) i = from + 1; continue; } }
                // "2.5e" and "5km" have been read as number and word; "sin30" is sin 30.
                if (NoteUnits.Find(w) is null && !_c.Variables.ContainsKey(w) && w.TrimEnd("0123456789".ToCharArray()) is var name && name.Length < w.Length && Functions.Contains(name) && !Functions.Contains(w)) { i = from + name.Length; w = name; }
                l.Add(new(K.Word, w, 0, null, glued)); continue;
            }
            if (c == '\'' && glued && l.Count > 0 && l[^1].Kind == K.Num) { l.Add(new(K.Word, "ft", 0, null, true)); i++; continue; } if (c == '"' && glued && l.Count > 0 && l[^1].Kind == K.Num) { l.Add(new(K.Word, "in", 0, null, true)); i++; continue; }
            if (NoteUnits.Find(c.ToString()) is { IsCurrency: true }) { l.Add(new(K.Word, c.ToString(), 0, null, glued)); i++; continue; }
            var op = c switch { '−' or '–' or '—' => "-", '×' or '·' or '∗' or '⋅' => "*", '÷' or '∕' => "/", '→' or '➜' => "→", ';' => ",", '[' => "(", ']' => ")", _ => c.ToString() }; if (c == '*' && i + 1 < s.Length && s[i + 1] == '*') { op = "^"; i++; } if (s.AsSpan(i).StartsWith("ʸ√")) { op = "root"; i++; } if (op == "-" && i + 1 < s.Length && s[i + 1] == '>') { op = "→"; i++; }
            if (op == "(") { depth++; if (l.Count > 0 && l[^1].Kind == K.Word && Functions.Contains(l[^1].T)) calls.Push(depth); } else if (op == ")") { if (calls.Count > 0 && calls.Peek() == depth) calls.Pop(); depth--; }
            l.Add(new(K.Op, op, 0, null, glued)); i++;
        }
        return l;
    }
    static CalcValue Number(string s, ref int i, bool inCall)
    {
        int from = i; if (European().Match(s, i) is { Success: true } eu && !inCall) { i += eu.Length; return CalcValue.TryParseInvariant(eu.Value.Replace(".", "").Replace(',', '.')) ?? 0; }
        if (s[i] == '0' && i + 2 < s.Length && char.ToLowerInvariant(s[i + 1]) is var b && b is 'x' or 'b' or 'o')
        {
            int radix = b == 'x' ? 16 : b == 'b' ? 2 : 8, j = i + 2; ulong v = 0; while (j < s.Length && (s[j] == '_' || Digit(s[j]) is var d && d >= 0 && d < radix && v <= (ulong.MaxValue >> 5))) { if (s[j] != '_') v = v * (ulong)radix + (ulong)Digit(s[j]); j++; }
            if (j > i + 2) { i = j; return CalcValue.Exact(v); }
        }
        var t = new System.Text.StringBuilder(); bool point = false;
        while (i < s.Length)
        {
            var c = s[i]; if (char.IsAsciiDigit(c)) { t.Append(c); i++; continue; }
            int digits = 0; while (i + 1 + digits < s.Length && char.IsAsciiDigit(s[i + 1 + digits])) digits++;
            if (c is '\u00a0' or '\u202f' or '\u2009' or '\'' or '’' && digits == 3 && !point) { i++; continue; }
            if (c == ',' && !inCall && digits > 0) { if (digits == 3 && !point && t.Length is > 0 && t.ToString() != "0") { i++; continue; } if (point) break; point = true; t.Append('.'); i++; continue; }
            if (c == '.' && !point && (digits > 0 || i + 1 == s.Length || !char.IsLetter(s[i + 1]))) { point = true; if (digits > 0) t.Append('.'); i++; continue; }
            break;
        }
        // 1.5e3, 2e-4; "3e" alone is 3 × e. Then 20k, 3M, 2bn.
        if (i + 1 < s.Length && s[i] is 'e' or 'E' && (char.IsAsciiDigit(s[i + 1]) || s[i + 1] is '+' or '-' or '−' && i + 2 < s.Length && char.IsAsciiDigit(s[i + 2]))) { t.Append('e').Append(s[i + 1] == '−' ? '-' : s[i + 1]); i += 2; while (i < s.Length && char.IsAsciiDigit(s[i])) t.Append(s[i++]); }
        var n = CalcValue.TryParseInvariant(t.Length == 0 ? "0" : t.ToString()) ?? throw new CalcException("That is too big"); bool Ends(int at) => at >= s.Length || !char.IsLetterOrDigit(s[at]) && s[at] is not ('/' or '²' or '³' or '°');
        if (i < s.Length) { if (s[i] == 'k' && Ends(i + 1)) { i++; return n * 1000; } if (s[i] == 'M' && Ends(i + 1)) { i++; return n * 1000000; } if (s.AsSpan(i).StartsWith("bn") && Ends(i + 2)) { i += 2; return n * 1000000000; } }
        return n;
        static int Digit(char c) => c is >= '0' and <= '9' ? c - '0' : char.ToLowerInvariant(c) is >= 'a' and <= 'f' and var x ? x - 'a' + 10 : -1;
    }

    // ───────── the line ─────────

    Tok Now => _i < _t.Count ? _t[_i] : new(K.Op, "", 0, null, false); Tok Ahead(int n) => _i + n < _t.Count ? _t[_i + n] : new(K.Op, "", 0, null, false);
    bool Eat(string op) { if (!Now.Is(op)) return false; _i++; return true; }
    bool EatW(params string[] w) { if (!Now.W(w)) return false; _i++; return true; }
    static bool Pct(Tok t) => t.Is("%") || t.W("percent", "percentage");
    static CalcValue Ratio(NoteValue v) => v.IsDay ? throw new NoteException("Dates don't have a percentage") : v.Bare;
    /// <summary>a ÷ b as a plain number, for "what % of": the same kind of thing on both sides.</summary>
    NoteValue Share(NoteValue a, NoteValue b, Func<CalcValue, CalcValue> then) { var q = _o.Divide(a, b); if (q.Units.Length > 0) throw new NoteException($"{NoteFormat.UnitText(a.Units)} and {NoteFormat.UnitText(b.Units)} don't go together"); return NoteValue.Percent(UnitsPlus.Tidy(then(q.Bare) * 100)); }
    static CalcValue Left(string how, CalcValue p) => how switch { "on" => CalcValue.One + p, "off" => CalcValue.One - p, _ => p };
    static Func<CalcValue, CalcValue> Part(string how) => how switch { "on" => q => q - 1, "off" => q => CalcValue.One - q, _ => q => q };

    /// <summary>A sum, then what it should be shown as ("in miles", "as %", "rounded to 2 decimals").</summary>
    Ev? Conv()
    {
        Ev? e;
        // what % of 50 is 20
        if (Now.W("what") && Pct(Ahead(1)) && Ahead(2).W("of", "on", "off")) { var how = Ahead(2).T.ToLowerInvariant(); _i += 3; if (Sum() is not { } b || !EatW("is") || Sum() is not { } a) return null; return () => Share(a(), b(), Part(how)); }
        // from A to B; between A and B
        if (Now.W("from") && Ahead(1).Kind == K.Date) { _i++; if (Sum() is not { } a || !EatW("to", "until", "till") || Sum() is not { } b) return null; e = () => Gap(a(), b()); }
        else { e = Sum(); if (e is null) return null; }
        var left = e;
        if (Now.W("as") && (Pct(Ahead(1)) && Ahead(2).W("of", "on", "off") || Ahead(1).W("a") && Pct(Ahead(2)) && Ahead(3).W("of", "on", "off"))) { _i += Ahead(1).W("a") ? 3 : 2; var how = Now.T.ToLowerInvariant(); _i++; if (Sum() is not { } b) return null; e = () => Share(left(), b(), Part(how)); }
        else if (Now.W("is") && Ahead(1).W("what") && Pct(Ahead(2)) && Ahead(3).W("of", "on", "off")) { var how = Ahead(3).T.ToLowerInvariant(); _i += 4; if (Sum() is not { } b) return null; e = () => Share(left(), b(), Part(how)); }
        else if (Now.W("is") && Ahead(1).Kind == K.Num && Pct(Ahead(2)) && Ahead(3).W("of", "on", "off") && Ahead(4).W("what")) { var p = Ahead(1).N / 100; var how = Ahead(3).T.ToLowerInvariant(); _i += 5; e = () => _o.Divide(left(), NoteValue.Number(Left(how, p))) with { }; }
        else if (Now.W("to", "→"))
        {
            // 50 to 75 as % (how much more); Monday to Friday
            int back = _i; _i++;
            if (Sum() is { } b && (Now.W("as", "in") && Pct(Ahead(1)) || Now.W("is") && Ahead(1).W("what") && Pct(Ahead(2)))) { _i += Now.W("is") ? 3 : 2; e = () => { var a = left(); return Share(_o.Add(b(), a, true), a, q => q); }; } else { _i = back; if (Now.W("to") && _t.Skip(back + 1).Any(t => t.Kind == K.Date)) { _i++; if (Sum() is { } day) { e = () => { var a = left(); return a.IsDay ? Gap(a, day()) : throw new NoteException("That can't become a date"); }; } else _i = back; } }
        }
        while (true) { var before = e; if (Shown(before) is { } more) { e = more; continue; } return e; }
    }
    /// <summary>"22:00 to 6:00" is 8 hours, over midnight.</summary>
    static NoteValue Gap(NoteValue a, NoteValue b) { if (!a.IsDay || !b.IsDay) throw new NoteException("Two dates are needed for that"); if (a.Kind == NoteKind.Clock && b.Kind == NoteKind.Clock && b.Date < a.Date) b = b with { Date = b.Date.AddDays(1) }; return NoteOps.Between(a, b); }

    Ev? Shown(Ev v)
    {
        int back = _i; bool round = EatW("rounded", "round"); if (round) { if (EatW("up")) return () => Rounded(v(), 0, true); if (EatW("down")) return () => Rounded(v(), 0, false); if (!Now.W("to") || !(Ahead(1).Kind == K.Num || Ahead(1).W("nearest", "the"))) return () => Rounded(v(), 0, null); }
        if (!EatW("in", "to", "as", "into") && !Eat("→")) { _i = back; return null; } EatW("the", "a", "an");
        if (EatW("nearest")) { if (Now.Kind != K.Num) { _i = back; return null; } var step = Now.N; _i++; return () => { var a = v(); return a with { N = UnitsPlus.Tidy(Rounded(a with { N = a.N / step }, 0, null).N * step) }; }; }
        if (Now.Kind == K.Num && Now.N.IsInteger && Ahead(1).W("decimals", "decimal", "dp", "places", "digits", "digit")) { int n = (int)Math.Clamp(Now.N.ToDouble(), 0, 15); _i += 2; EatW("places", "place", "digits"); return () => Rounded(v(), n, null) with { Places = n }; }
        NoteForm? form = Now.W("hex", "hexadecimal") ? NoteForm.Hex : Now.W("binary", "bin") ? NoteForm.Binary : Now.W("octal", "oct") ? NoteForm.Octal : Now.W("fraction") ? NoteForm.Fraction : Now.W("scientific") ? NoteForm.Scientific : Now.W("decimal", "number") ? NoteForm.Plain : Now.W("time", "hms") ? NoteForm.Span : null;
        if (form is { } f) { _i++; EatW("notation"); return () => { var a = v(); if (a.IsDay) throw new NoteException("A date can't be shown that way"); if (f == NoteForm.Span && a.Units is not [{ Exp: 1, Unit.Category: "time" }]) throw new NoteException("Only a length of time can be shown that way"); if (a.Kind == NoteKind.Percent) a = NoteValue.Number(a.Bare); return a with { Form = f, Places = null }; }; }
        if (Pct(Now)) { _i++; return () => { var a = v(); return a.Kind == NoteKind.Percent ? a : a.IsPlain ? NoteValue.Percent(UnitsPlus.Tidy(a.N * 100)) : throw new NoteException("Only a plain number can become a percentage"); }; }
        if (UnitTerms() is not { } to) { _i = back; return null; }
        // "in h min": hours and minutes.
        if (to is [{ Exp: 1, Unit.Category: "time" }] && (Now.W("and") && Unit(1) is { Category: "time" } || Unit(0) is { Category: "time" })) { EatW("and"); while (Unit(0) is { Category: "time" }) _i++; return () => _o.Convert(v(), to) with { Form = NoteForm.Span }; }
        return () => _o.Convert(v(), to);
        NoteUnit? Unit(int n) => Ahead(n).Kind == K.Word ? NoteUnits.Find(Ahead(n).T) : null;
    }
    static NoteValue Rounded(NoteValue v, int places, bool? up)
    {
        if (v.IsDay) throw new NoteException("A date can't be rounded"); if (v.N.ToDecimal() is not { } d) return v; decimal k = 1; for (int i = 0; i < places; i++) k *= 10;
        try { return v with { N = up switch { true => Math.Ceiling(d * k) / k, false => Math.Floor(d * k) / k, _ => Math.Round(d, Math.Min(places, 28), MidpointRounding.AwayFromZero) }, Form = NoteForm.Plain }; } catch (OverflowException) { return v; }
    }

    // ───────── units after a number ─────────

    NoteUnit? UnitHere(out int words)
    {
        words = 0; if (Now.Kind != K.Word) return null;
        for (int n = Math.Min(NoteUnits.MaxWords, _t.Count - _i); n >= 1; n--) { bool all = true; for (int j = 0; j < n; j++) all &= Ahead(j).Kind == K.Word; if (!all) continue; var name = n == 1 ? Now.T : string.Join(' ', Enumerable.Range(0, n).Select(j => Ahead(j).T)); if (NoteUnits.Find(name, HasRate) is { } u) { words = n; return u; } }
        return null;
    }
    NoteTerm? Term_(int sign)
    {
        if (UnitHere(out var n) is not { } u || sign < 0 && u.IsCurrency && Ahead(n).Kind == K.Num) return null; _i += n; int e = 1; if (Eat("²") || EatW("squared")) e = 2; else if (Eat("³") || EatW("cubed")) e = 3; else if (Now.Is("^") && Ahead(1).Kind == K.Num && Ahead(1).N.IsInteger) { e = (int)Math.Clamp(Ahead(1).N.ToDouble(), 1, 9); _i += 2; }
        return new NoteTerm(u, e * sign);
    }
    /// <summary>"km", "m²", "€/m²", "$ per hour", or null (and nothing read).</summary>
    NoteTerm[]? UnitTerms()
    {
        if (Term_(1) is not { } first) return null; var l = new List<NoteTerm> { first };
        while (true)
        {
            int back = _i; bool per = Eat("/") || EatW("per"); if (!per && Now.W("a", "an") && Ahead(1).Kind == K.Word && NoteUnits.Find(Ahead(1).T) is { Category: "time" or "length" or "mass" }) { _i++; per = true; }
            if (per && !(Now.Kind == K.Word && Variable(Now.T)) && Term_(-1) is { } t) { l.Add(t); continue; } _i = back; break;
        }
        if (l.Count == 1 && l[0].Exp == 1) return [.. l]; var n = CalcValue.One; var m = _o.Multiply(new(NoteKind.Number, 1, [.. l]), NoteValue.Number(1)); return m.N.Equals(CalcValue.One) ? m.Units : [.. l];
    }

    // ───────── + − × ÷ ^ ─────────

    Ev? Sum()
    {
        var v = Product(); if (v is null) return null;
        while (true)
        {
            int back = _i; bool plus = Eat("+") || EatW("plus"), minus = !plus && (Eat("-") || EatW("minus")); if (!plus && !minus) return v;
            var a = v; if (Product() is not { } b) { _i = back; return v; } v = () => _o.Add(a(), b(), minus);
        }
    }
    Ev? Product()
    {
        int start = _i; var v = Unary(); if (v is null) return null; bool simple = _i == start + 1 && _t[start].Kind == K.Num;
        while (true)
        {
            int back = _i; var a = v; Func<NoteValue, NoteValue, NoteValue>? op = null;
            if (Eat("*") || EatW("times") || Now.W("multiplied") && Ahead(1).W("by") && (_i += 2) > 0) op = _o.Multiply; else if (Eat("/") || EatW("per") || Now.W("divided") && Ahead(1).W("by") && (_i += 2) > 0) op = _o.Divide; else if (EatW("mod")) op = _o.Mod;
            else if (Now.W("of", "on", "off") && !Now.W("of") | !simple) { var how = Now.T.ToLowerInvariant(); _i++; op = (x, y) => x.Kind == NoteKind.Percent ? y.IsDay ? throw new NoteException("Dates don't have a percentage") : y with { N = UnitsPlus.Tidy(y.N * Left(how, x.N / 100)), Form = NoteForm.Plain } : how == "of" ? _o.Multiply(x, y) : throw new NoteException($"\"{how}\" needs a percentage before it"); }
            else if (Now.Is("(") || Now.Is("√") || Now.Is("∛") || Now.Is("π") || Now.Kind == K.Word && (Now.W("pi") || Functions.Contains(Now.T) && Ahead(1).Is("(") || VariableHere() > 0)) op = _o.Multiply;
            if (op is null) return v; simple = false; if (Unary() is not { } b) { _i = back; return v; } v = () => op(a(), b());
        }
    }
    Ev? Unary()
    {
        int back = _i; if (Eat("-")) { if (Unary() is { } v) return () => { var a = v(); return a.IsDay ? throw new NoteException("A date can't be negative") : a with { N = a.N.Negate() }; }; _i = back; return null; }
        if (Eat("+")) { if (Unary() is { } v) return v; _i = back; return null; }
        return Compound();
    }
    /// <summary>"5 ft 10 in", "1 h 30 min": amounts side by side of the same kind are one.</summary>
    Ev? Compound()
    {
        var v = Power(out var kind); if (v is null) return null;
        while (kind is not null && Now.Kind == K.Num)
        {
            int back = _i; var a = v; if (Power(out var more) is not { } b || more is null || more != kind) { _i = back; break; } bool time = kind == "time"; v = () => { var s = _o.Add(a(), b()); return time ? s with { Form = NoteForm.Span } : s; };
        }
        return v;
    }
    Ev? Power(out string? unit)
    {
        var v = Postfix(out unit); if (v is null) return null; int back = _i;
        if (Eat("^") || Now.W("to") && Ahead(1).W("the") && Ahead(2).W("power") && (_i += Ahead(3).W("of") ? 4 : 3) > 0) { unit = null; var a = v; if (Unary() is { } b) return () => _o.Power(a(), b()); _i = back; }
        if (Eat("root")) { unit = null; var a = v; if (Unary() is { } b) return () => NoteValue.Number(CalcMath.Root(Plain(a()), Plain(b()))); _i = back; }
        if (Now.W("log") && Ahead(1).W("base")) { _i += 2; var a = v; if (Unary() is { } b) return () => NoteValue.Number(CalcMath.LogBase(Plain(a()), Plain(b()))); _i = back; }
        if (Now.W("E") && Now.T == "E") { _i++; var a = v; if (Unary() is { } b) return () => NoteValue.Number(CalcMath.Apply(CalcOp.EE, Plain(a()), Plain(b()))); _i = back; }
        return v;
    }
    static CalcValue Plain(NoteValue v) => v.IsDay || v.Units.Length > 0 ? throw new NoteException("That only works with plain numbers") : v.Bare;

    static readonly Dictionary<string, decimal> Big = new(StringComparer.OrdinalIgnoreCase) { ["thousand"] = 1000, ["million"] = 1000000, ["mln"] = 1000000, ["billion"] = 1000000000, ["trillion"] = 1000000000000, ["dozen"] = 12 };
    Ev? Postfix(out string? unit)
    {
        unit = null; int start = _i; var v = Primary(out bool number); if (v is null) return null;
        while (true)
        {
            var a = v;
            if (Eat("!")) { v = () => NoteValue.Number(CalcMath.Factorial(Plain(a()))); continue; }
            if (Pct(Now) && !Now.W("percentage")) { _i++; number = false; v = () => { var x = a(); return x.IsPlain ? NoteValue.Percent(x.N) : x.IsDay || x.Kind == NoteKind.Percent ? throw new NoteException("A percentage needs a plain number") : x with { N = x.N / 100 }; }; continue; }
            if (Eat("²") || EatW("squared")) { v = () => _o.Power(a(), NoteValue.Number(2)); continue; } if (Eat("³") || EatW("cubed")) { v = () => _o.Power(a(), NoteValue.Number(3)); continue; }
            if (Now.Kind == K.Word && Big.TryGetValue(Now.T, out var big)) { _i++; v = () => _o.Multiply(a(), NoteValue.Number(big)); continue; }
            if (number && unit is null && !(Now.Kind == K.Word && Variable(Now.T)) && Now.Kind == K.Word)
            {
                // "5 in cm" is five inches; "20 in hex" is not.
                if (Now.W("in") && !(Now.Glued && _t[_i - 1].Kind == K.Num))
                {
                    var next = Ahead(1); bool inch = next.Kind == K.Word && next.W("in", "to", "as", "into") || next.Kind == K.Word && NoteUnits.Find(next.T) is { Category: "length" } || next.Is("→") || next.Is("*") || next.Is("/") || next.Is("+") || next.Is("-") || next.Is(")") || next.Is("²") || next.Is("^") || next is { Kind: K.Op, T: "" } && _t.Count == _i + 1;
                    if (!inch) return v; if (NoteUnits.Find(next.T) is { Category: "length" } && next.Kind == K.Word && !next.W("in")) { var inches = NoteUnits.Get("length", "in"); _i++; unit = "length"; _t = [.. _t]; _t.Insert(_i, new(K.Word, "to", 0, null, false)); return () => _o.Convert(a(), [new(inches, 1)]); }
                }
                if (UnitTerms() is { } u) { unit = u is [{ Exp: 1 }] ? u[0].Unit.Category : ""; v = () => { var x = a(); return x.Units.Length > 0 ? throw new NoteException("That has a unit already") : _o.Convert(x with { Kind = NoteKind.Number }, u); }; var q = v; if (When(q) is { } w) { unit = null; return w; } continue; }
            }
            return v;
        }
    }
    /// <summary>"3 weeks ago", "2 days from now", "10 days before 24 Dec".</summary>
    Ev? When(Ev amount)
    {
        int back = _i; NoteValue Now0(bool time) => time ? NoteValue.Day(_c.Now, true) : NoteValue.Day(_c.Now.Date); bool Short(NoteValue v) => v.Units is [{ Unit.Id: "h" or "min" or "s" }];
        if (EatW("ago")) return () => { var a = amount(); return _o.Add(Now0(Short(a)), a, true); };
        if (Now.W("from", "after", "before") && (Ahead(1).Kind == K.Date || Ahead(1).Kind == K.Word && Variable(Ahead(1).T))) { bool minus = Now.W("before"); _i++; if (Primary(out _) is { } d) return () => _o.Add(d(), amount(), minus); _i = back; }
        return null;
    }
    static NoteValue Need(NoteValue v) => v.IsDay ? v : throw new NoteException("A date is needed there");

    int VariableHere() { if (Now.Kind != K.Word) return 0; for (int n = Math.Min(6, _t.Count - _i); n >= 1; n--) { bool all = true; for (int j = 0; j < n; j++) all &= Ahead(j).Kind is K.Word or K.Num; if (all && _c.Variables.ContainsKey(n == 1 ? Now.T : string.Join(' ', Enumerable.Range(0, n).Select(j => Ahead(j).Kind == K.Num ? Ahead(j).N.ToString() : Ahead(j).T)))) return n; } return 0; }

    Ev? Primary(out bool number)
    {
        number = false; var t = Now;
        if (t.Kind == K.Num) { _i++; number = true; return () => NoteValue.Number(t.N); }
        if (t.Kind == K.Date) { _i++; return () => t.D!; }
        if (t.Kind == K.Op)
        {
            switch (t.T)
            {
                case "(": { int back = _i; _i++; if (Conv() is not { } e) { _i = back; return null; } if (!Eat(")") && _i < _t.Count) { _i = back; return null; } number = true; return e; }
                case "π": _i++; number = true; return () => NoteValue.Number(CalcMath.Pi);
                case "√" or "∛": { _i++; var root = t.T == "√" ? 2 : 3; if (Postfix(out _) is not { } e) { _i--; return null; } return () => NoteValue.Number(CalcMath.Root(Plain(e()), root)); }
                default: return null;
            }
        }
        if (VariableHere() is > 0 and var n) { var name = string.Join(' ', Enumerable.Range(0, n).Select(j => Ahead(j).Kind == K.Num ? Ahead(j).N.ToString() : Ahead(j).T)); _i += n; number = true; return () => _c.Variables[name]; }
        // Money before its amount: "$20", "USD 20", "€3M".
        if (NoteUnits.Find(t.T, HasRate) is { IsCurrency: true } money && Ahead(1).Kind == K.Num)
        {
            var amount = Ahead(1).N; _i += 2; while (Now.Kind == K.Word && Big.TryGetValue(Now.T, out var big)) { amount *= big; _i++; } var per = new List<NoteTerm> { new(money, 1) };
            while (true) { int back = _i; bool p = Eat("/") || EatW("per"); if (!p && Now.W("a", "an") && Ahead(1).Kind == K.Word && NoteUnits.Find(Ahead(1).T) is { Category: "time" }) { _i++; p = true; } if (p && !(Now.Kind == K.Word && Variable(Now.T)) && Term_(-1) is { } term) { per.Add(term); continue; } _i = back; break; }
            NoteTerm[] units = [.. per]; return () => new(NoteKind.Number, amount, units);
        }
        if (t.W("half", "third", "quarter") && Ahead(1).W("of")) { _i++; return () => NoteValue.Number(CalcValue.One / (t.W("half") ? 2 : t.W("third") ? 3 : 4)); } if (t.W("a") && Ahead(1).W("half", "third", "quarter")) { _i++; return Primary(out number); }
        if (t.W("pi")) { _i++; number = true; return () => NoteValue.Number(CalcMath.Pi); } if (t.T == "e") { _i++; return () => NoteValue.Number(CalcMath.E); }
        // Words for the lines above.
        if (t.W("line") && Ahead(1).Kind == K.Num && _c.Line is { } line) { int at = (int)Math.Clamp(Ahead(1).N.ToDouble(), 0, int.MaxValue); _i += 2; number = true; return () => line(at); } if (LineRef(t.T) && _c.Line is { } l2 && int.TryParse(t.T[4..], out var at2)) { _i++; number = true; return () => l2(at2); }
        if (t.W("previous", "prev", "ans") && _c.Total is { } prev) { _i++; number = true; return () => prev("previous"); }
        if (_totals && _c.Total is { } total && !Ahead(1).Is("(")) { if (t.W("grand") && Ahead(1).W("total")) { _i += 2; return () => total("grand total"); } if (Totals.TryGetValue(t.T, out var what)) { _i++; number = true; return () => total(what); } }
        // days until 24 Dec, weeks between A and B, workdays from A to B
        bool work = t.W("workdays", "weekdays") || t.W("business", "working", "work") && Ahead(1).W("days"); int skip = work && !t.W("workdays", "weekdays") ? 2 : 1;
        if ((work || NoteUnits.Find(t.T) is { Category: "time" }) && Ahead(skip).W("until", "till", "to", "since", "between", "from"))
        {
            int back = _i; var u = work ? null : NoteUnits.Find(t.T)!; var how = Ahead(skip).T.ToLowerInvariant(); _i += skip + 1; Ev from, to; Ev today = () => u is { Id: "h" or "min" or "s" } ? NoteValue.Day(_c.Now, true) : NoteValue.Day(_c.Now.Date);
            if (Sum() is not { } a) { _i = back; return null; }
            if (how is "between" or "from") { if (!EatW("and", "to", "until", "till") || Sum() is not { } b) { _i = back; return null; } from = a; to = b; } else if (how == "since") { from = a; to = today; } else { from = today; to = a; }
            return () => { NoteValue x = Need(from()), y = Need(to()); if (how is "until" or "till" or "to" && y.Date < x.Date && _yearless.Contains(y.Date)) y = y with { Date = y.Date.AddYears(1) }; if (how == "since" && x.Date > y.Date && _yearless.Contains(x.Date)) x = x with { Date = x.Date.AddYears(-1) }; return u is null ? NoteOps.Workdays(x, y) : _o.BetweenIn(x, y, u); };
        }
        return Function();
    }
    static readonly Dictionary<string, string> Totals = new(StringComparer.OrdinalIgnoreCase) { ["sum"] = "sum", ["total"] = "sum", ["subtotal"] = "sum", ["average"] = "average", ["avg"] = "average", ["mean"] = "average", ["median"] = "median", ["count"] = "count", ["minimum"] = "min", ["maximum"] = "max", ["max"] = "max", ["min"] = "min", ["grand total"] = "grand total" };

    // ───────── functions ─────────

    static readonly Dictionary<string, CalcFunc> One = new(StringComparer.OrdinalIgnoreCase)
    {
        ["asin"] = CalcFunc.Asin, ["acos"] = CalcFunc.Acos, ["atan"] = CalcFunc.Atan, ["arcsin"] = CalcFunc.Asin, ["arccos"] = CalcFunc.Acos, ["arctan"] = CalcFunc.Atan, ["sinh"] = CalcFunc.Sinh, ["cosh"] = CalcFunc.Cosh, ["tanh"] = CalcFunc.Tanh, ["asinh"] = CalcFunc.Asinh, ["acosh"] = CalcFunc.Acosh, ["atanh"] = CalcFunc.Atanh,
        ["ln"] = CalcFunc.Ln, ["log"] = CalcFunc.Log10, ["log10"] = CalcFunc.Log10, ["log2"] = CalcFunc.Log2, ["sqrt"] = CalcFunc.Sqrt, ["cbrt"] = CalcFunc.Cbrt, ["exp"] = CalcFunc.Exp, ["fact"] = CalcFunc.Factorial, ["factorial"] = CalcFunc.Factorial,
    };
    static readonly HashSet<string> Functions = new(One.Keys, StringComparer.OrdinalIgnoreCase) { "sin", "cos", "tan", "abs", "round", "floor", "ceil", "min", "max", "sum", "avg", "average", "root", "gcd", "lcm", "sign", "mod", "median" };
    Ev? Function()
    {
        var t = Now; if (t.Kind != K.Word) return null; int back = _i; var name = t.T.ToLowerInvariant();
        if (name == "square" && Ahead(1).W("root")) { _i += 2; EatW("of"); if (Unary() is { } q) return () => NoteValue.Number(CalcMath.Root(Plain(q()), 2)); _i = back; return null; }
        if (name == "cube" && Ahead(1).W("root")) { _i += 2; EatW("of"); if (Unary() is { } q) return () => NoteValue.Number(CalcMath.Root(Plain(q()), 3)); _i = back; return null; }
        if (!Functions.Contains(name)) return null; _i++; var args = new List<Ev>();
        if (Eat("(")) { while (true) { if (Conv() is not { } a) { _i = back; return null; } args.Add(a); if (Eat(",")) continue; if (Eat(")") || _i >= _t.Count) break; _i = back; return null; } }
        else { if (name is "min" or "max" or "sum" or "avg" or "average" or "median" or "root" or "mod" or "gcd" or "lcm" or "sign") { _i = back; return null; } EatW("of"); if (Power(out _) is not { } a) { _i = back; return null; } args.Add(a); }
        int want = name switch { "round" => 2, "root" or "mod" => 2, "min" or "max" or "sum" or "avg" or "average" or "median" or "gcd" or "lcm" => 999, _ => 1 }; if (args.Count > want || name is "root" or "mod" && args.Count != 2) { _i = back; return null; }
        return () => Apply(name, [.. args.Select(a => a())]);
    }
    NoteValue Apply(string f, NoteValue[] a)
    {
        var x = a[0];
        switch (f)
        {
            case "sin" or "cos" or "tan":
                {
                    bool rad = _c.Radians; if (x.Units.Length > 0) { x = _o.Convert(x, [new(NoteUnits.Get("angle", "deg"), 1)]) with { Units = NoteValue.None }; rad = false; }
                    return NoteValue.Number(CalcMath.Apply(f == "sin" ? CalcFunc.Sin : f == "cos" ? CalcFunc.Cos : CalcFunc.Tan, Plain(x), rad));
                }
            case "abs": return x.IsDay ? throw new NoteException("That only works with numbers") : x with { N = x.N.Abs() };
            case "sign": return NoteValue.Number(x.N.Sign);
            case "floor": return Rounded(x, 0, false); case "ceil": return Rounded(x, 0, true); case "round": return Rounded(x, a.Length > 1 ? (int)Math.Clamp(Plain(a[1]).ToDouble(), 0, 15) : 0, null);
            case "min": return a.Aggregate((p, q) => _o.Compare(p, q) <= 0 ? p : q); case "max": return a.Aggregate((p, q) => _o.Compare(p, q) >= 0 ? p : q);
            case "sum": return Many(a, "sum"); case "avg" or "average": return Many(a, "average"); case "median": return Many(a, "median");
            case "root": return NoteValue.Number(CalcMath.Root(Plain(a[0]), Plain(a[1]))); case "mod": return _o.Mod(a[0], a[1]);
            case "gcd" or "lcm": { long G(long p, long q) => q == 0 ? Math.Abs(p) : G(q, p % q); long L(NoteValue v) => Plain(v) is { IsInteger: true } n && Math.Abs(n.ToDouble()) < 1e15 ? (long)n.ToDouble() : throw new NoteException("That only works with whole numbers"); return NoteValue.Number(CalcValue.Exact(a.Select(L).Aggregate((p, q) => f == "gcd" ? G(p, q) : p == 0 || q == 0 ? 0 : Math.Abs(checked(p / G(p, q) * q))))); }
        }
        return NoteValue.Number(CalcMath.Apply(One[f], Plain(x), _c.Radians));
    }
    NoteValue Many(NoteValue[] a, string what) => Combine(_o, a, what);
    /// <summary>The sum, average, middle… of several answers.</summary>
    public static NoteValue Combine(NoteOps o, IReadOnlyList<NoteValue> a, string what)
    {
        if (what == "count") return NoteValue.Number(a.Count); if (a.Count == 0) return NoteValue.Number(0);
        switch (what)
        {
            case "min": return a.Aggregate((p, q) => o.Compare(p, q) <= 0 ? p : q); case "max": return a.Aggregate((p, q) => o.Compare(p, q) >= 0 ? p : q);
            case "median": { var l = a.ToList(); l.Sort(o.Compare); return l.Count % 2 == 1 ? l[l.Count / 2] : o.Divide(o.Add(l[l.Count / 2 - 1], l[l.Count / 2]), NoteValue.Number(2)); }
            default: { var s = a.Aggregate((p, q) => o.Add(p, q)); return what == "average" ? o.Divide(s, NoteValue.Number(a.Count)) : s; }
        }
    }
}
