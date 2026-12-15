using System.Globalization;

namespace Arctolite.Core.Search;

/// <summary>
/// A small, safe arithmetic evaluator (no code is ever compiled or run): numbers, + - * / %, powers (^ and **),
/// parentheses, unary minus, comparisons, &amp;&amp; ||, the ternary "a ? b : c", constants (pi, e) and common functions
/// (sqrt, sin, cos, tan, asin, acos, atan, abs, round, floor, ceil, trunc, frac, sgn, ln, log, exp, min, max, clamp,
/// rad, deg). Unknown names are asked of an optional resolver (Rainmeter measures and variables); anything else
/// fails to parse instead of guessing.
/// </summary>
public sealed class MathExpression
{
    readonly string _s;
    int _i;
    readonly Func<string, double?>? _resolve;
    /// <summary>True when the expression used a function, operator or constant (so "42" alone isn't a "calculation").</summary>
    bool _didWork;

    MathExpression(string s, Func<string, double?>? resolve) { _s = s; _resolve = resolve; }

    /// <summary>Evaluates an expression. Returns false for anything that isn't a complete, valid expression.</summary>
    public static bool TryEvaluate(string text, out double value, Func<string, double?>? resolve = null) =>
        TryEvaluate(text, out value, out _, resolve);

    /// <summary>As above; <paramref name="isCalculation"/> is false for a bare number such as "42".</summary>
    public static bool TryEvaluate(string text, out double value, out bool isCalculation, Func<string, double?>? resolve = null)
    {
        value = 0; isCalculation = false;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 400) return false;
        var p = new MathExpression(Clean(text), resolve);
        try
        {
            p.Skip();
            value = p.Ternary();
            p.Skip();
            if (p._i != p._s.Length) return false;
            isCalculation = p._didWork;
            return !double.IsNaN(value);
        }
        catch (FormatException) { return false; }
        catch (OverflowException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>Friendly symbols people type or paste: ×, ÷, −, and thousands separators like "1,000" (only when unambiguous).</summary>
    static string Clean(string t) => t.Replace('×', '*').Replace('÷', '/').Replace('−', '-').Replace('–', '-').Trim().TrimEnd('=').Trim();

    void Skip() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }

    bool Eat(string op)
    {
        Skip();
        if (string.CompareOrdinal(_s, _i, op, 0, op.Length) != 0) return false;
        _i += op.Length;
        Skip();
        return true;
    }

    char Peek() { Skip(); return _i < _s.Length ? _s[_i] : '\0'; }

    double Ternary()
    {
        var c = Or();
        if (Eat("?"))
        {
            _didWork = true;
            var a = Ternary();
            if (!Eat(":")) throw new FormatException();
            var b = Ternary();
            return c != 0 ? a : b;
        }
        return c;
    }

    double Or()
    {
        var a = And();
        while (true)
        {
            if (Eat("||")) { _didWork = true; var b = And(); a = a != 0 || b != 0 ? 1 : 0; }
            else return a;
        }
    }

    double And()
    {
        var a = Compare();
        while (true)
        {
            if (Eat("&&")) { _didWork = true; var b = Compare(); a = a != 0 && b != 0 ? 1 : 0; }
            else return a;
        }
    }

    double Compare()
    {
        var a = Add();
        while (true)
        {
            if (Eat("==") || EatSingleEquals()) { _didWork = true; a = a == Add() ? 1 : 0; }
            else if (Eat("!=") || Eat("<>")) { _didWork = true; a = a != Add() ? 1 : 0; }
            else if (Eat("<=")) { _didWork = true; a = a <= Add() ? 1 : 0; }
            else if (Eat(">=")) { _didWork = true; a = a >= Add() ? 1 : 0; }
            else if (Eat("<")) { _didWork = true; a = a < Add() ? 1 : 0; }
            else if (Eat(">")) { _didWork = true; a = a > Add() ? 1 : 0; }
            else return a;
        }
    }

    bool EatSingleEquals()
    {
        Skip();
        if (_i < _s.Length && _s[_i] == '=' && (_i + 1 >= _s.Length || _s[_i + 1] != '=')) { _i++; Skip(); return true; }
        return false;
    }

    double Add()
    {
        var a = Mul();
        while (true)
        {
            if (Eat("+")) { _didWork = true; a += Mul(); }
            else if (Peek() == '-') { _i++; _didWork = true; a -= Mul(); }
            else return a;
        }
    }

    double Mul()
    {
        var a = Unary();
        while (true)
        {
            Skip();
            if (_i + 1 < _s.Length && _s[_i] == '*' && _s[_i + 1] == '*') return a; // handled by Power
            if (Eat("*")) { _didWork = true; a *= Unary(); }
            else if (Eat("/")) { _didWork = true; var b = Unary(); if (b == 0) throw new InvalidOperationException(); a /= b; }
            else if (Eat("%")) { _didWork = true; var b = Unary(); if (b == 0) throw new InvalidOperationException(); a %= b; }
            else if (Peek() == '(') { _didWork = true; a *= Unary(); } // implicit: 2(3+4)
            else return a;
        }
    }

    double Unary()
    {
        if (Eat("-")) { _didWork = true; return -Unary(); }
        if (Eat("+")) return Unary();
        if (Eat("!")) { _didWork = true; return Unary() == 0 ? 1 : 0; }
        return Power();
    }

    double Power()
    {
        var a = Postfix();
        if (Eat("**") || Eat("^"))
        {
            _didWork = true;
            var b = Unary(); // right-associative, and 2^-1 works
            var r = Math.Pow(a, b);
            if (double.IsInfinity(r)) throw new OverflowException();
            return r;
        }
        return a;
    }

    double Postfix()
    {
        var a = Primary();
        // "50%" alone (or "200 * 15%") means a percentage when nothing follows that could be an operand.
        Skip();
        if (_i < _s.Length && _s[_i] == '%')
        {
            int save = _i;
            _i++;
            Skip();
            if (_i >= _s.Length || _s[_i] is ')' or '+' or '-' or '*' or '/' or '^' or ',' or '?' or ':') { _didWork = true; return a / 100; }
            _i = save;
        }
        return a;
    }

    double Primary()
    {
        Skip();
        if (_i >= _s.Length) throw new FormatException();
        char c = _s[_i];
        if (c == '(')
        {
            _i++;
            var v = Ternary();
            if (!Eat(")")) throw new FormatException();
            return v;
        }
        if (char.IsDigit(c) || c == '.') return Number();
        if (char.IsLetter(c) || c == '_' || c == '#' || c == '[')
        {
            var name = Identifier();
            if (Peek() == '(' && Functions.ContainsKey(name.ToLowerInvariant()))
            {
                _i++;
                var args = new List<double>();
                if (!Eat(")"))
                {
                    do args.Add(Ternary()); while (Eat(","));
                    if (!Eat(")")) throw new FormatException();
                }
                _didWork = true;
                return Functions[name.ToLowerInvariant()](args.ToArray());
            }
            switch (name.ToLowerInvariant())
            {
                case "pi": _didWork = true; return Math.PI;
                case "e": _didWork = true; return Math.E;
                case "tau": _didWork = true; return Math.Tau;
            }
            if (_resolve?.Invoke(name) is { } r) { _didWork = true; return r; }
            throw new FormatException();
        }
        throw new FormatException();
    }

    string Identifier()
    {
        int start = _i;
        if (_s[_i] == '[')
        {
            // Rainmeter section variables: [MeasureName]
            int end = _s.IndexOf(']', _i);
            if (end < 0) throw new FormatException();
            _i = end + 1;
            return _s[(start + 1)..end];
        }
        while (_i < _s.Length && (char.IsLetterOrDigit(_s[_i]) || _s[_i] is '_' or '#' or '.')) _i++;
        return _s[start.._i];
    }

    double Number()
    {
        int start = _i;
        // Hex (0x1F) and binary (0b101), as Rainmeter allows.
        if (_s[_i] == '0' && _i + 1 < _s.Length && (_s[_i + 1] is 'x' or 'X'))
        {
            _i += 2;
            int hs = _i;
            while (_i < _s.Length && Uri.IsHexDigit(_s[_i])) _i++;
            if (_i == hs) throw new FormatException();
            return Convert.ToInt64(_s[hs.._i], 16);
        }
        while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.' || _s[_i] == '_' || ThousandsComma(_i))) _i++;
        if (_i < _s.Length && (_s[_i] is 'e' or 'E') && _i + 1 < _s.Length && (char.IsDigit(_s[_i + 1]) || (_s[_i + 1] is '+' or '-') && _i + 2 < _s.Length && char.IsDigit(_s[_i + 2])))
        {
            _i += 2;
            while (_i < _s.Length && char.IsDigit(_s[_i])) _i++;
        }
        var text = _s[start.._i].Replace("_", "").Replace(",", "");
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) throw new FormatException();
        return v;
    }

    /// <summary>"1,000,000": a comma followed by exactly three digits (and then no further digit) is a thousands separator.</summary>
    bool ThousandsComma(int i)
    {
        if (_s[i] != ',' || i == 0 || !char.IsDigit(_s[i - 1])) return false;
        for (int k = 1; k <= 3; k++) if (i + k >= _s.Length || !char.IsDigit(_s[i + k])) return false;
        return i + 4 >= _s.Length || !char.IsDigit(_s[i + 4]);
    }

    static double Need(double[] a, int n) => a.Length == n ? a[0] : throw new FormatException();

    static readonly Dictionary<string, Func<double[], double>> Functions = new()
    {
        ["sqrt"] = a => Math.Sqrt(Need(a, 1)),
        ["abs"] = a => Math.Abs(Need(a, 1)),
        ["sin"] = a => Math.Sin(Need(a, 1)),
        ["cos"] = a => Math.Cos(Need(a, 1)),
        ["tan"] = a => Math.Tan(Need(a, 1)),
        ["asin"] = a => Math.Asin(Need(a, 1)),
        ["acos"] = a => Math.Acos(Need(a, 1)),
        ["atan"] = a => Math.Atan(Need(a, 1)),
        ["atan2"] = a => a.Length == 2 ? Math.Atan2(a[0], a[1]) : throw new FormatException(),
        ["ln"] = a => Math.Log(Need(a, 1)),
        ["log"] = a => a.Length == 2 ? Math.Log(a[0], a[1]) : Math.Log10(Need(a, 1)),
        ["exp"] = a => Math.Exp(Need(a, 1)),
        ["round"] = a => a.Length == 2 ? Math.Round(a[0], Math.Clamp((int)a[1], 0, 15), MidpointRounding.AwayFromZero) : Math.Round(Need(a, 1), MidpointRounding.AwayFromZero),
        ["floor"] = a => Math.Floor(Need(a, 1)),
        ["ceil"] = a => Math.Ceiling(Need(a, 1)),
        ["trunc"] = a => Math.Truncate(Need(a, 1)),
        ["frac"] = a => { var v = Need(a, 1); return v - Math.Truncate(v); },
        ["sgn"] = a => Math.Sign(Need(a, 1)),
        ["min"] = a => a.Length >= 1 ? a.Min() : throw new FormatException(),
        ["max"] = a => a.Length >= 1 ? a.Max() : throw new FormatException(),
        ["clamp"] = a => a.Length == 3 ? Math.Clamp(a[0], Math.Min(a[1], a[2]), Math.Max(a[1], a[2])) : throw new FormatException(),
        ["rad"] = a => Need(a, 1) * Math.PI / 180,
        ["deg"] = a => Need(a, 1) * 180 / Math.PI,
    };

    /// <summary>A result as people expect to read it: up to 10 significant decimals, no "E+" for ordinary sizes.</summary>
    public static string Format(double v, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (double.IsInfinity(v) || double.IsNaN(v)) return v.ToString(culture);
        double a = Math.Abs(v);
        if (a != 0 && (a >= 1e15 || a < 1e-9)) return v.ToString("0.#########E+0", culture);
        var r = Math.Round(v, 10);
        return r.ToString(a >= 1000 ? "#,0.##########" : "0.##########", culture);
    }
}
