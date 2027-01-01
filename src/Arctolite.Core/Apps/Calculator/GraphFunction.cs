using System.Globalization;

namespace Arctolite.Core.Apps.Calculator;

/// <summary>A function of x for the graph: "x^2 − 3", "y = 2sin(x)", "|x|", "e^(-x²)". Quick enough for thousands of points.</summary>
public sealed class GraphFunction
{
    readonly Func<double, double> _f; GraphFunction(Func<double, double> f, string text) { _f = f; Text = text; }
    public string Text { get; }
    /// <summary>The value at x; NaN where there is none.</summary>
    public double At(double x) => _f(x);

    string _s = ""; int _i; bool _deg;
    GraphFunction() { _f = _ => 0; Text = ""; }

    /// <summary>Reads a function; null (and why) when it can't be read.</summary>
    public static GraphFunction? Read(string text, out string? error, bool degrees = false)
    {
        error = null; var s = text.Trim(); int eq = s.IndexOf('='); if (eq >= 0) { var left = s[..eq].Replace(" ", "").ToLowerInvariant(); if (left.Length == 0 || left == "y" || left.EndsWith("(x)")) s = s[(eq + 1)..]; else { error = "Write it as y = …"; return null; } }
        s = s.ToLowerInvariant().Replace('−', '-').Replace('–', '-').Replace('×', '*').Replace('·', '*').Replace('÷', '/').Replace("**", "^").Replace(" ", ""); if (s.Length == 0) { error = "Type a function of x"; return null; }
        var p = new GraphFunction { _s = s, _deg = degrees }; var f = p.Sum(); if (f is null || p._i < s.Length) { error = p._i < s.Length ? $"\"{s[p._i..Math.Min(s.Length, p._i + 12)]}\" isn't understood" : "The function isn't finished"; return null; } return new(f, text);
    }
    char C => _i < _s.Length ? _s[_i] : '\0'; bool Eat(char c) { if (C != c) return false; _i++; return true; }
    Func<double, double>? Sum() { var a = Product(); if (a is null) return null; while (C is '+' or '-') { bool m = _s[_i++] == '-'; if (Product() is not { } b) return null; var l = a; a = m ? x => l(x) - b(x) : x => l(x) + b(x); } return a; }
    Func<double, double>? Product()
    {
        var a = Unary(); if (a is null) return null;
        while (true)
        {
            if (Eat('*')) { if (Unary() is not { } b) return null; var l = a; a = x => l(x) * b(x); } else if (Eat('/')) { if (Unary() is not { } b) return null; var l = a; a = x => l(x) / b(x); }
            else if (C is '(' or 'π' or '√' or '∛' || char.IsAsciiLetter(C) || char.IsAsciiDigit(C) || C == '|' && _bars == 0) { if (Power() is not { } b) return null; var l = a; a = x => l(x) * b(x); } else return a;
        }
    }
    Func<double, double>? Unary() { if (Eat('-')) return Unary() is { } a ? x => -a(x) : null; if (Eat('+')) return Unary(); return Power(); }
    Func<double, double>? Power()
    {
        var a = Atom(); if (a is null) return null;
        while (true) { if (Eat('²')) { var l = a; a = x => l(x) * l(x); } else if (Eat('³')) { var l = a; a = x => l(x) * l(x) * l(x); } else if (Eat('!')) { var l = a; a = x => Fact(l(x)); } else if (Eat('%')) { var l = a; a = x => l(x) / 100; } else break; }
        if (Eat('^')) { if (Unary() is not { } b) return null; var l = a; return x => Pow(l(x), b(x)); } return a;
    }
    static double Fact(double v) => v < 0 && v == Math.Floor(v) ? double.NaN : CalcMath.Gamma(v + 1);
    static double Pow(double a, double b) { if (a < 0 && b != Math.Floor(b)) { double inv = 1 / b, r = Math.Round(inv); if (Math.Abs(inv - r) < 1e-9 && Math.Abs(r) % 2 == 1) return -Math.Pow(-a, b); } return Math.Pow(a, b); }
    int _bars;
    Func<double, double>? Atom()
    {
        if (Eat('(')) { int bars = _bars; _bars = 0; var a = Sum(); _bars = bars; return a is null || !Eat(')') && _i < _s.Length ? null : a; }
        if (Eat('|')) { _bars++; var a = Sum(); _bars--; return a is null || !Eat('|') ? null : x => Math.Abs(a(x)); }
        if (char.IsAsciiDigit(C) || C is '.' or ',') { int from = _i; while (char.IsAsciiDigit(C) || C is '.' || C == ',' && _i + 1 < _s.Length && char.IsAsciiDigit(_s[_i + 1])) _i++; if (!double.TryParse(_s[from.._i].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null; return _ => n; }
        if (Eat('π')) return _ => Math.PI; if (Eat('√')) return Power() is { } r ? x => Math.Sqrt(r(x)) : null; if (Eat('∛')) return Power() is { } r3 ? x => Math.Cbrt(r3(x)) : null;
        int start = _i; while (char.IsAsciiLetter(C)) _i++; var w = _s[start.._i]; if (w.StartsWith("log") && C is '1' or '2') { if (_s.AsSpan(_i).StartsWith("10(")) { _i += 2; } else if (_s.AsSpan(_i).StartsWith("2(")) { _i++; w = "log2"; } }
        while (w.Length > 0) // the longest name that's known: "xsin" is x · sin
        {
            if (w == "x") return x => x; if (w == "e") return _ => Math.E; if (w == "pi") return _ => Math.PI; double k = _deg ? Math.PI / 180 : 1;
            if (w is "min" or "max" or "mod" && C == '(') { _i++; if (Sum() is not { } a || !(Eat(';') || Eat(',')) || Sum() is not { } b || !Eat(')') && _i < _s.Length) return null; return w == "min" ? x => Math.Min(a(x), b(x)) : w == "max" ? x => Math.Max(a(x), b(x)) : x => { double p = a(x), q = b(x); return p - q * Math.Floor(p / q); }; }
            Func<double, double>? f = w switch
            {
                "sin" => v => Math.Sin(v * k), "cos" => v => Math.Cos(v * k), "tan" => v => Math.Abs(Math.Cos(v * k)) < 1e-12 ? double.NaN : Math.Tan(v * k), "cot" => v => 1 / Math.Tan(v * k), "sec" => v => 1 / Math.Cos(v * k), "csc" => v => 1 / Math.Sin(v * k), "asin" or "arcsin" => v => Math.Asin(v) / k, "acos" or "arccos" => v => Math.Acos(v) / k, "atan" or "arctan" => v => Math.Atan(v) / k,
                "sinh" => Math.Sinh, "cosh" => Math.Cosh, "tanh" => Math.Tanh, "ln" => Math.Log, "log" => Math.Log10, "log2" => Math.Log2, "sqrt" => Math.Sqrt, "cbrt" => Math.Cbrt, "exp" => Math.Exp, "abs" => Math.Abs, "floor" => Math.Floor, "ceil" => Math.Ceiling, "round" => v => Math.Round(v, MidpointRounding.AwayFromZero), "sign" => v => double.IsNaN(v) ? v : Math.Sign(v), _ => null,
            };
            if (f is not null) { var a = C == '(' ? Atom() : Power(); return a is null ? null : x => f(a(x)); }
            w = w[..^1]; _i--;
        }
        return null;
    }

    // ───────── points worth knowing ─────────

    public enum Mark { Zero, Low, High, Crossing }
    public readonly record struct Spot(Mark Kind, double X, double Y);
    const int Steps = 1500;
    static double Clean(double v, double scale) { double r = Math.Round(v, Math.Clamp(9 - (int)Math.Ceiling(Math.Log10(Math.Max(1e-9, scale))), 0, 12)); return r == 0 ? 0 : r; }
    /// <summary>Where the curve crosses zero and where it turns, between two x.</summary>
    public List<Spot> Spots(double from, double to)
    {
        var l = new List<Spot>(); double d = (to - from) / Steps, tiny = Math.Abs(to - from) * 1e-9; foreach (var x in Zeros(_f, from, to)) l.Add(new(Mark.Zero, Clean(x, to - from), 0));
        for (int i = 1; i < Steps && l.Count < 60; i++)
        {
            double x = from + i * d, a = _f(x - d), b = _f(x), c = _f(x + d); if (!double.IsFinite(a + b + c)) continue; bool high = b > a && b >= c, low = b < a && b <= c; if (!high && !low) continue;
            double p = x - d, q = x + d; for (int n = 0; n < 80; n++) { double m1 = p + (q - p) / 3, m2 = q - (q - p) / 3; if (_f(m1) < _f(m2) == low) q = m2; else p = m1; }
            double at = (p + q) / 2, y = _f(at); if (!double.IsFinite(y) || Math.Abs(y) > Math.Max(Math.Abs(a), Math.Abs(c)) * 50 + 50) continue; l.Add(new(low ? Mark.Low : Mark.High, Clean(Math.Abs(at) < tiny ? 0 : at, (to - from) * 1000), Clean(y, Math.Max(1, Math.Abs(y)))));
        }
        return l;
    }
    public static List<Spot> Crossings(GraphFunction a, GraphFunction b, double from, double to) => Zeros(x => a._f(x) - b._f(x), from, to).Select(x => new Spot(Mark.Crossing, Clean(x, to - from), Clean(a._f(x), 1))).ToList();
    static List<double> Zeros(Func<double, double> f, double from, double to)
    {
        var l = new List<double>(); double d = (to - from) / Steps, was = f(from), size = 0; if (was == 0) l.Add(from);
        for (int i = 1; i <= Steps && l.Count < 40; i++)
        {
            double x = from + i * d, y = f(x); size = Math.Max(size, double.IsFinite(y) ? Math.Abs(y) : 0);
            if (y == 0) { if (l.Count == 0 || Math.Abs(l[^1] - x) > d * 1.5) l.Add(x); else if (was == 0) return []; /* it lies on the axis */ }
            else if (double.IsFinite(was) && double.IsFinite(y) && was != 0 && was > 0 != y > 0) { double p = x - d, q = x, fp = was; for (int n = 0; n < 80; n++) { double m = (p + q) / 2, v = f(m); if (v == 0) { p = q = m; break; } if (v > 0 == fp > 0) p = m; else q = m; } double z = (p + q) / 2, fz = Math.Abs(f(z)); if (fz <= Math.Min(Math.Abs(was), Math.Abs(y)) + 1e-9) l.Add(z); /* (not a jump, as tan has) */ }
            was = y;
        }
        return l;
    }
}
