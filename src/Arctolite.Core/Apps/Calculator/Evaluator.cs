using System.Globalization;

namespace Arctolite.Core.Apps.Calculator;

/// <summary>
/// Works out a typed or pasted expression such as "2 + 3 × 4", "(1+2)^2", "sin(30) + √16", "5!", "2π" or "50%".
/// Usual precedence: brackets, then powers (2^3^2 = 2^9), then × ÷, then + −; a number next to a bracket, constant
/// or function multiplies ("2π", "3(4+1)").
/// </summary>
public sealed class Evaluator
{
    readonly string _s;
    readonly bool _radians;
    int _i;

    Evaluator(string s, bool radians) { _s = s; _radians = radians; }

    /// <summary>The answer, or <see cref="CalcException"/> when the expression can't be worked out.</summary>
    public static CalcValue Evaluate(string expression, bool radians = false)
    {
        var e = new Evaluator(Normalize(expression), radians);
        var v = e.Expr();
        e.Skip();
        if (e._i < e._s.Length) throw new CalcException("Unexpected '" + e._s[e._i] + "'");
        return v;
    }

    /// <summary>Like <see cref="Evaluate"/> but null instead of an exception.</summary>
    public static CalcValue? TryEvaluate(string expression, bool radians = false)
    {
        try { return Evaluate(expression, radians); }
        catch (CalcException) { return null; }
    }

    static string Normalize(string s) => s
        .Replace('−', '-').Replace('–', '-').Replace('×', '*').Replace('·', '*').Replace('÷', '/')
        .Replace("**", "^").Replace(' ', ' ').ToLowerInvariant();

    void Skip() { while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++; }
    char Peek() { Skip(); return _i < _s.Length ? _s[_i] : '\0'; }
    bool Eat(char c) { if (Peek() != c) return false; _i++; return true; }

    CalcValue Expr()
    {
        var v = Term();
        while (true)
        {
            if (Eat('+')) v += Term();
            else if (Eat('-')) v -= Term();
            else return v;
        }
    }

    CalcValue Term()
    {
        var v = Unary();
        while (true)
        {
            if (Eat('*')) v *= Unary();
            else if (Eat('/')) v /= Unary();
            else if (StartsOperand()) v *= Unary(); // implicit: 2π, 3(4+1), 2sin(30)
            else return v;
        }
    }

    bool StartsOperand()
    {
        var c = Peek();
        return c == '(' || c == 'π' || c == '√' || c == '∛' || char.IsAsciiLetter(c) && !_s.AsSpan(_i).StartsWith("e+") && !_s.AsSpan(_i).StartsWith("e-");
    }

    CalcValue Unary()
    {
        if (Eat('-')) return Unary().Negate();
        if (Eat('+')) return Unary();
        return Power();
    }

    CalcValue Power()
    {
        var v = Postfix();
        if (Eat('^')) return CalcMath.Pow(v, Unary()); // right-associative: Unary → Power again
        return v;
    }

    CalcValue Postfix()
    {
        var v = Primary();
        while (true)
        {
            if (Eat('!')) v = CalcMath.Factorial(v);
            else if (Eat('%')) v /= 100;
            else if (Eat('²')) v *= v;
            else if (Eat('³')) v = v * v * v;
            else return v;
        }
    }

    static readonly Dictionary<string, CalcFunc> Functions = new()
    {
        ["sin"] = CalcFunc.Sin, ["cos"] = CalcFunc.Cos, ["tan"] = CalcFunc.Tan,
        ["asin"] = CalcFunc.Asin, ["acos"] = CalcFunc.Acos, ["atan"] = CalcFunc.Atan,
        ["arcsin"] = CalcFunc.Asin, ["arccos"] = CalcFunc.Acos, ["arctan"] = CalcFunc.Atan,
        ["sinh"] = CalcFunc.Sinh, ["cosh"] = CalcFunc.Cosh, ["tanh"] = CalcFunc.Tanh,
        ["asinh"] = CalcFunc.Asinh, ["acosh"] = CalcFunc.Acosh, ["atanh"] = CalcFunc.Atanh,
        ["ln"] = CalcFunc.Ln, ["log"] = CalcFunc.Log10, ["log10"] = CalcFunc.Log10, ["log2"] = CalcFunc.Log2,
        ["sqrt"] = CalcFunc.Sqrt, ["cbrt"] = CalcFunc.Cbrt, ["exp"] = CalcFunc.Exp, ["abs"] = CalcFunc.Abs,
    };

    CalcValue Primary()
    {
        var c = Peek();
        if (c == '(')
        {
            _i++;
            var v = Expr();
            Eat(')'); // a missing closing bracket at the end is forgiven, like on a calculator
            return v;
        }
        if (char.IsAsciiDigit(c) || c == '.') return Number();
        if (c == 'π') { _i++; return CalcMath.Pi; }
        if (c == '√') { _i++; return CalcMath.Root(Postfix(), 2); }
        if (c == '∛') { _i++; return CalcMath.Root(Postfix(), 3); }
        if (char.IsAsciiLetter(c))
        {
            int start = _i;
            while (_i < _s.Length && (char.IsAsciiLetterOrDigit(_s[_i]))) _i++;
            var word = _s[start.._i];
            // Longest known name first: "log2" before "log", "sinh" before "sin".
            while (word.Length > 0 && !Functions.ContainsKey(word) && word is not ("pi" or "e"))
            {
                word = word[..^1];
                _i--;
            }
            if (word == "pi") return CalcMath.Pi;
            if (word == "e") return CalcMath.E;
            if (word.Length == 0) throw new CalcException("Unknown name");
            var arg = Postfix();
            return CalcMath.Apply(Functions[word], arg, _radians);
        }
        throw new CalcException(c == '\0' ? "Incomplete" : "Unexpected '" + c + "'");
    }

    CalcValue Number()
    {
        int start = _i;
        while (_i < _s.Length && (char.IsAsciiDigit(_s[_i]) || _s[_i] is '.' or ',')) _i++;
        // Exponent: 1.5e3, 2e-4 (but "2e" alone is 2 × e).
        if (_i + 1 < _s.Length && _s[_i] == 'e' && (char.IsAsciiDigit(_s[_i + 1]) || (_s[_i + 1] is '+' or '-' && _i + 2 < _s.Length && char.IsAsciiDigit(_s[_i + 2]))))
        {
            _i += 2;
            while (_i < _s.Length && char.IsAsciiDigit(_s[_i])) _i++;
        }
        var text = _s[start.._i].Replace(",", "");
        return CalcValue.TryParseInvariant(text) ?? throw new CalcException("Bad number");
    }

    /// <summary>The digits of a value without separators, for building expressions ("1234.5", "1.5E+30").</summary>
    public static string Plain(CalcValue v) => v.IsExact ? v.ToDecimal()!.Value.ToString(CultureInfo.InvariantCulture) : v.ToDouble().ToString("R", CultureInfo.InvariantCulture);
}
