namespace Arctolite.Core.Apps.Calculator;

/// <summary>Operators between two numbers.</summary>
public enum CalcOp
{
    Add, Subtract, Multiply, Divide,
    /// <summary>xʸ.</summary>
    Power,
    /// <summary>x ʸ√ y: the y-th root of x.</summary>
    Root,
    /// <summary>x logᵧ y: the logarithm of x to base y.</summary>
    LogBase,
    /// <summary>x EE y: x × 10ʸ.</summary>
    EE,
}

/// <summary>Functions of the number on the display (applied straight away, like on an iPhone).</summary>
public enum CalcFunc
{
    Square, Cube, Exp, Pow10, Pow2, Sqrt, Cbrt, Reciprocal, Ln, Log10, Log2, Factorial,
    Sin, Cos, Tan, Asin, Acos, Atan, Sinh, Cosh, Tanh, Asinh, Acosh, Atanh, Abs,
}

/// <summary>The maths behind the calculator: exact where it can be, tidy doubles where it can't.</summary>
public static class CalcMath
{
    /// <summary>How tightly an operator binds: + − (1) under × ÷ (2) under powers, roots and EE (3).</summary>
    public static int Precedence(CalcOp op) => op switch
    {
        CalcOp.Add or CalcOp.Subtract => 1,
        CalcOp.Multiply or CalcOp.Divide => 2,
        _ => 3,
    };

    /// <summary>2^3^2 is 2^(3^2) = 512: powers group from the right.</summary>
    public static bool RightAssociative(CalcOp op) => op == CalcOp.Power;

    public static string Symbol(CalcOp op) => op switch
    {
        CalcOp.Add => "+", CalcOp.Subtract => "−", CalcOp.Multiply => "×", CalcOp.Divide => "÷",
        CalcOp.Power => "^", CalcOp.Root => "ʸ√", CalcOp.LogBase => "log base", CalcOp.EE => "E", _ => "?",
    };

    public static CalcValue Apply(CalcOp op, CalcValue a, CalcValue b) => op switch
    {
        CalcOp.Add => a + b,
        CalcOp.Subtract => a - b,
        CalcOp.Multiply => a * b,
        CalcOp.Divide => a / b,
        CalcOp.Power => Pow(a, b),
        CalcOp.Root => Root(a, b),
        CalcOp.LogBase => LogBase(a, b),
        CalcOp.EE => a * Pow(10, b),
        _ => throw new CalcException("Error"),
    };

    /// <summary>
    /// Rounds a double from a function to a short exact decimal when it's clearly meant to be one: sin 30° is 0.5,
    /// log 1000 is 3, asin 0.5 is 30°. Anything else stays a double.
    /// </summary>
    public static CalcValue Tidy(double f)
    {
        if (double.IsNaN(f)) throw new CalcException("Error");
        if (double.IsInfinity(f)) throw new CalcException("Overflow");
        if (Math.Abs(f) < 1e-15) return CalcValue.Zero;
        if (Math.Abs(f) < 1e15 && Math.Abs(f) > 1e-9)
        {
            int digits = 12 - (int)Math.Floor(Math.Log10(Math.Abs(f))) - 1;
            if (digits is >= 0 and <= 15)
            {
                double r = Math.Round(f, digits);
                if (Math.Abs(r - f) <= Math.Abs(f) * 4e-15)
                {
                    try { return CalcValue.Exact(Math.Round((decimal)r, digits)); } catch (OverflowException) { }
                }
            }
        }
        return CalcValue.Approx(f);
    }

    public static CalcValue Pow(CalcValue a, CalcValue b)
    {
        if (b.IsZero) return CalcValue.One;
        if (b.IsInteger && a.IsExact && Math.Abs(b.ToDouble()) <= 4096)
        {
            long n = (long)Math.Abs(b.ToDouble());
            try
            {
                decimal result = 1, x = a.ToDecimal()!.Value;
                while (n > 0)
                {
                    if ((n & 1) == 1) result *= x;
                    n >>= 1;
                    if (n > 0) x *= x;
                }
                if (result != 0 && Math.Abs(result) >= 1e-15m)
                    return b.IsNegative ? CalcValue.One / CalcValue.Exact(result) : CalcValue.Exact(result);
            }
            catch (OverflowException) { }
        }
        double x2 = a.ToDouble(), y = b.ToDouble();
        if (x2 == 0 && y < 0) throw new CalcException("Can't divide by zero");
        if (x2 < 0 && !b.IsInteger)
        {
            // An odd root of a negative number is fine: (−8)^(1/3) = −2.
            double inv = 1 / y;
            if (Math.Abs(inv - Math.Round(inv)) < 1e-9 && Math.Abs(Math.Round(inv)) % 2 == 1) return Tidy(-Math.Pow(-x2, y));
            throw new CalcException("Error");
        }
        return Tidy(Math.Pow(x2, y));
    }

    /// <summary>The n-th root of x (an odd root of a negative number is negative).</summary>
    public static CalcValue Root(CalcValue x, CalcValue n)
    {
        if (n.IsZero) throw new CalcException("Error");
        double xd = x.ToDouble(), nd = n.ToDouble();
        bool oddInteger = n.IsInteger && Math.Abs(nd) % 2 == 1;
        if (xd < 0 && !oddInteger) throw new CalcException("Error");
        double r = nd == 2 ? Math.Sqrt(xd) : nd == 3 ? Math.Cbrt(xd) : Math.Sign(xd) * Math.Pow(Math.Abs(xd), 1 / nd);
        // Snap to an exact answer when one exists: √144 = 12, ∛0.001 = 0.1.
        if (x.IsExact && n.IsInteger && Math.Abs(nd) <= 64 && double.IsFinite(r))
        {
            for (int digits = 0; digits <= 10; digits++)
            {
                double c = Math.Round(r, digits);
                if (Math.Abs(c - r) > Math.Abs(r) * 1e-12 + 1e-15) continue;
                try
                {
                    var exact = CalcValue.Exact((decimal)c);
                    if (Pow(exact, n) == x) return exact;
                }
                catch (Exception e) when (e is OverflowException or CalcException) { }
                break;
            }
        }
        return Tidy(r);
    }

    public static CalcValue LogBase(CalcValue x, CalcValue b)
    {
        double xd = x.ToDouble(), bd = b.ToDouble();
        if (xd <= 0 || bd <= 0 || bd == 1) throw new CalcException("Error");
        return Tidy(Math.Log(xd) / Math.Log(bd));
    }

    /// <summary>x! for whole numbers (exact up to 27!, then a double up to 170!) and Γ(x + 1) for the rest.</summary>
    public static CalcValue Factorial(CalcValue x)
    {
        double xd = x.ToDouble();
        if (x.IsInteger)
        {
            if (xd < 0) throw new CalcException("Error");
            if (xd > 170) throw new CalcException("Overflow");
            int n = (int)xd;
            decimal d = 1;
            int i = 2;
            try { for (; i <= n; i++) d *= i; return CalcValue.Exact(d); }
            catch (OverflowException)
            {
                double f = (double)d;
                for (; i <= n; i++) f *= i;
                return CalcValue.Approx(f);
            }
        }
        return Tidy(Gamma(xd + 1));
    }

    /// <summary>The gamma function (Lanczos approximation, about 15 digits).</summary>
    public static double Gamma(double z)
    {
        if (z < 0.5) return Math.PI / (Math.Sin(Math.PI * z) * Gamma(1 - z));
        double[] g =
        {
            0.99999999999980993, 676.5203681218851, -1259.1392167224028, 771.32342877765313, -176.61502916214059,
            12.507343278686905, -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7,
        };
        z -= 1;
        double a = g[0], t = z + 7.5;
        for (int i = 1; i < 9; i++) a += g[i] / (z + i);
        return Math.Sqrt(2 * Math.PI) * Math.Pow(t, z + 0.5) * Math.Exp(-t) * a;
    }

    /// <summary>Applies a one-number function. <paramref name="radians"/> decides how angles are read and given.</summary>
    public static CalcValue Apply(CalcFunc f, CalcValue x, bool radians)
    {
        double v = x.ToDouble();
        double ToRad(double a) => radians ? a : a * Math.PI / 180;
        CalcValue FromRad(double a) => Tidy(radians ? a : a * 180 / Math.PI);
        switch (f)
        {
            case CalcFunc.Square: return x * x;
            case CalcFunc.Cube: return x * x * x;
            case CalcFunc.Exp: return Tidy(Math.Exp(v));
            case CalcFunc.Pow10: return Pow(10, x);
            case CalcFunc.Pow2: return Pow(2, x);
            case CalcFunc.Sqrt: return Root(x, 2);
            case CalcFunc.Cbrt: return Root(x, 3);
            case CalcFunc.Reciprocal: return CalcValue.One / x;
            case CalcFunc.Ln: if (v <= 0) throw new CalcException("Error"); return Tidy(Math.Log(v));
            case CalcFunc.Log10: if (v <= 0) throw new CalcException("Error"); return Tidy(Math.Log10(v));
            case CalcFunc.Log2: if (v <= 0) throw new CalcException("Error"); return Tidy(Math.Log2(v));
            case CalcFunc.Factorial: return Factorial(x);
            case CalcFunc.Abs: return x.Abs();
            case CalcFunc.Sin:
            case CalcFunc.Cos:
            case CalcFunc.Tan:
                {
                    if (!radians && Degrees(x) is { } deg)
                    {
                        // Exact answers at the quarter turns: sin 180° is 0, not 1.2e-16; tan 90° has no answer.
                        if (deg % 90 == 0)
                        {
                            int q = (int)(deg / 90) % 4;
                            int sin = q switch { 1 => 1, 3 => -1, _ => 0 }, cos = q switch { 0 => 1, 2 => -1, _ => 0 };
                            return f switch
                            {
                                CalcFunc.Sin => sin,
                                CalcFunc.Cos => cos,
                                _ => cos == 0 ? throw new CalcException("Error") : (CalcValue)(sin / cos),
                            };
                        }
                        v = (double)deg;
                    }
                    double r = ToRad(v);
                    return Tidy(f == CalcFunc.Sin ? Math.Sin(r) : f == CalcFunc.Cos ? Math.Cos(r) : Math.Tan(r));
                }
            case CalcFunc.Asin: if (Math.Abs(v) > 1) throw new CalcException("Error"); return FromRad(Math.Asin(v));
            case CalcFunc.Acos: if (Math.Abs(v) > 1) throw new CalcException("Error"); return FromRad(Math.Acos(v));
            case CalcFunc.Atan: return FromRad(Math.Atan(v));
            case CalcFunc.Sinh: return Tidy(Math.Sinh(v));
            case CalcFunc.Cosh: return Tidy(Math.Cosh(v));
            case CalcFunc.Tanh: return Tidy(Math.Tanh(v));
            case CalcFunc.Asinh: return Tidy(Math.Asinh(v));
            case CalcFunc.Acosh: if (v < 1) throw new CalcException("Error"); return Tidy(Math.Acosh(v));
            case CalcFunc.Atanh: if (Math.Abs(v) >= 1) throw new CalcException("Error"); return Tidy(Math.Atanh(v));
        }
        throw new CalcException("Error");
    }

    /// <summary>An angle in degrees brought into 0 ≤ a &lt; 360 exactly (null when it doesn't fit a decimal).</summary>
    static decimal? Degrees(CalcValue x)
    {
        if (x.ToDecimal() is not { } d) return null;
        d %= 360;
        if (d < 0) d += 360;
        return d;
    }

    /// <summary>A random number from 0 up to 1.</summary>
    public static CalcValue Random() => CalcValue.Approx(System.Random.Shared.NextDouble());

    public static readonly CalcValue Pi = CalcValue.Approx(Math.PI);
    public static readonly CalcValue E = CalcValue.Approx(Math.E);
}
