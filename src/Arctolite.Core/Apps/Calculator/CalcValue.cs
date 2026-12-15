using System.Globalization;

namespace Arctolite.Core.Apps.Calculator;

/// <summary>Thrown when a calculation has no answer (dividing by zero, the root of a negative number, too big).</summary>
public sealed class CalcException(string message) : Exception(message);

/// <summary>
/// A calculator number. It stays an exact decimal as long as it can (so 0.1 + 0.2 is 0.3, not 0.30000000000000004)
/// and becomes a double only when it has to: for sines, logarithms and roots, or when it grows past decimal's range
/// (about 7.9 × 10²⁸).
/// </summary>
public readonly struct CalcValue : IEquatable<CalcValue>
{
    readonly decimal _d;
    readonly double _f;

    /// <summary>True when the value is an exact decimal; false when it's a double.</summary>
    public bool IsExact { get; }

    CalcValue(decimal d) { _d = d; _f = 0; IsExact = true; }
    CalcValue(double f) { _d = 0; _f = f; IsExact = false; }

    public static readonly CalcValue Zero = new(0m);
    public static readonly CalcValue One = new(1m);

    public static CalcValue Exact(decimal d) => new(d);

    /// <summary>
    /// A double result. It's checked (no infinity or NaN: <see cref="CalcException"/>), and whole numbers that fit
    /// become exact again (2¹⁰ = 1024 exactly).
    /// </summary>
    public static CalcValue Approx(double f)
    {
        if (double.IsNaN(f)) throw new CalcException("Error");
        if (double.IsInfinity(f)) throw new CalcException("Overflow");
        if (f == Math.Floor(f) && Math.Abs(f) < 1e15) return new((decimal)f);
        return new(f);
    }

    public static implicit operator CalcValue(decimal d) => new(d);
    public static implicit operator CalcValue(int i) => new((decimal)i);

    public double ToDouble() => IsExact ? (double)_d : _f;

    /// <summary>The value as a decimal, or null when it doesn't fit (too big or too small for decimal).</summary>
    public decimal? ToDecimal()
    {
        if (IsExact) return _d;
        if (Math.Abs(_f) >= 7.9e28) return null;
        try { return (decimal)_f; } catch (OverflowException) { return null; }
    }

    public bool IsZero => IsExact ? _d == 0 : _f == 0;
    public bool IsNegative => IsExact ? _d < 0 : _f < 0;
    public int Sign => IsExact ? Math.Sign(_d) : Math.Sign(_f);

    /// <summary>True for whole numbers (3, −12, 4.0).</summary>
    public bool IsInteger => IsExact ? _d == decimal.Truncate(_d) : _f == Math.Floor(_f);

    public CalcValue Negate() => IsExact ? new(-_d) : new(-_f);
    public CalcValue Abs() => IsExact ? new(Math.Abs(_d)) : new(Math.Abs(_f));

    public static CalcValue operator +(CalcValue a, CalcValue b)
    {
        if (a.IsExact && b.IsExact) { try { return new(a._d + b._d); } catch (OverflowException) { } }
        double x = a.ToDouble(), y = b.ToDouble(), r = x + y;
        // Cancellation: 2.0000000000000004 − 2 is really 0, not 4.4e-16.
        if (r != 0 && Math.Abs(r) < Math.Max(Math.Abs(x), Math.Abs(y)) * 1e-14) r = 0;
        return Approx(r);
    }

    public static CalcValue operator -(CalcValue a, CalcValue b) => a + b.Negate();

    public static CalcValue operator *(CalcValue a, CalcValue b)
    {
        if (a.IsExact && b.IsExact) { try { return Small(a._d * b._d) ? Approx(a.ToDouble() * b.ToDouble()) : new(a._d * b._d); } catch (OverflowException) { } }
        return Approx(a.ToDouble() * b.ToDouble());
    }

    public static CalcValue operator /(CalcValue a, CalcValue b)
    {
        if (b.IsZero) throw new CalcException("Can't divide by zero");
        if (a.IsExact && b.IsExact && !a.IsZero) { try { var q = a._d / b._d; if (!Small(q)) return new(q); } catch (OverflowException) { } }
        return Approx(a.ToDouble() / b.ToDouble());
    }

    /// <summary>Too close to zero for decimal to keep enough digits (it has 28 places after the point): use a double.</summary>
    static bool Small(decimal d) => d != 0 ? Math.Abs(d) < 1e-15m : false;

    public bool Equals(CalcValue other) => IsExact && other.IsExact ? _d == other._d : ToDouble().Equals(other.ToDouble());
    public override bool Equals(object? obj) => obj is CalcValue v && Equals(v);
    public override int GetHashCode() => ToDouble().GetHashCode();
    public static bool operator ==(CalcValue a, CalcValue b) => a.Equals(b);
    public static bool operator !=(CalcValue a, CalcValue b) => !a.Equals(b);

    /// <summary>A plain machine-readable form ("0.3", "1.5E+30") for saving and debugging.</summary>
    public override string ToString() => IsExact ? _d.ToString(CultureInfo.InvariantCulture) : _f.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Reads a value saved with <see cref="ToString"/>.</summary>
    public static CalcValue? TryParseInvariant(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && !s.Contains('E') && !s.Contains('e')) return new(d);
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && double.IsFinite(f))
        {
            if (Math.Abs(f) < 7.9e28 && Math.Abs(f) > 1e-20 && decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return new(d);
            return Approx(f);
        }
        return null;
    }
}
