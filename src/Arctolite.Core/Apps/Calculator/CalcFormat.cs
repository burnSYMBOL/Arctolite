using System.Globalization;
using System.Text;

namespace Arctolite.Core.Apps.Calculator;

/// <summary>Turns calculator numbers into display text ("1,234.5", "1.5e20") and reads typed or pasted numbers back.</summary>
public static class CalcFormat
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// Display text with up to <paramref name="maxDigits"/> significant digits, thousands separators and no trailing
    /// zeros. Very large or very small numbers switch to scientific notation like an iPhone ("1.2345e20").
    /// </summary>
    public static string Format(CalcValue v, int maxDigits = 16, bool grouping = true)
    {
        maxDigits = Math.Clamp(maxDigits, 6, 20);
        if (v.IsZero) return "0";
        double f = v.ToDouble();
        int exp = (int)Math.Floor(Math.Log10(Math.Abs(f)));
        // Doubles only carry ~15 good digits.
        int digits = v.IsExact ? maxDigits : Math.Min(maxDigits, 15);
        if (v.ToDecimal() is { } d && exp < maxDigits && exp >= -8)
        {
            // Round in decimal, then check the rounding didn't carry into a new digit (9.99… → 10).
            int places = Math.Clamp(digits - 1 - exp, 0, 28);
            var r = Math.Round(d, places, MidpointRounding.AwayFromZero);
            if (r == 0) return "0";
            var text = r.ToString(grouping ? "#,0.############################" : "0.############################", Inv);
            if (CountDigits(text) <= maxDigits + 1) return text;
        }
        return Scientific(f, Math.Min(digits, 12));
    }

    static int CountDigits(string s) => s.Count(char.IsDigit);

    /// <summary>"1.2345e20" with up to <paramref name="digits"/> significant digits.</summary>
    public static string Scientific(double f, int digits = 10)
    {
        var s = f.ToString("E" + Math.Max(0, digits - 1), Inv); // 1.234500000E+020
        int e = s.IndexOf('E');
        var mant = s[..e];
        if (mant.Contains('.')) mant = mant.TrimEnd('0').TrimEnd('.');
        int exp = int.Parse(s[(e + 1)..], Inv);
        return mant + "e" + exp.ToString(Inv);
    }

    /// <summary>
    /// What's being typed, with thousands separators added to the whole part ("1234.50" → "1,234.50"), keeping a
    /// trailing point or zeros exactly as typed.
    /// </summary>
    public static string FormatEntry(string entry)
    {
        if (string.IsNullOrEmpty(entry)) return "0";
        bool neg = entry.StartsWith('-');
        var body = neg ? entry[1..] : entry;
        int dot = body.IndexOf('.');
        var whole = dot < 0 ? body : body[..dot];
        var rest = dot < 0 ? "" : body[dot..];
        var sb = new StringBuilder();
        for (int i = 0; i < whole.Length; i++)
        {
            if (i > 0 && (whole.Length - i) % 3 == 0) sb.Append(',');
            sb.Append(whole[i]);
        }
        if (sb.Length == 0) sb.Append('0');
        return (neg ? "-" : "") + sb + rest;
    }

    /// <summary>
    /// Reads a number someone pasted or typed: "1,234.5", "1 234,5", "−12", "1.5e3", "$20". Null when it isn't one
    /// plain number.
    /// </summary>
    public static CalcValue? ParseNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = new StringBuilder();
        foreach (var c in text.Trim())
        {
            if (c is ' ' or ' ' or ' ' or '_' or '\'' or '$' or '€' or '£' or '¥') continue;
            s.Append(c switch { '−' or '–' => '-', _ => c });
        }
        var t = s.ToString();
        if (t.Length == 0) return null;
        int commas = t.Count(c => c == ','), dots = t.Count(c => c == '.');
        if (commas > 0 && dots > 0)
        {
            // Whichever comes last is the decimal point: "1,234.5" or "1.234,5".
            if (t.LastIndexOf(',') > t.LastIndexOf('.')) t = t.Replace(".", "").Replace(',', '.');
            else t = t.Replace(",", "");
        }
        else if (commas == 1)
        {
            // "1,234" is a thousand; "1,5" is one and a half.
            int after = t.Length - t.IndexOf(',') - 1;
            t = after == 3 && !t.StartsWith("0,") && !t.StartsWith("-0,") ? t.Replace(",", "") : t.Replace(',', '.');
        }
        else if (commas > 1) t = t.Replace(",", "");
        else if (dots > 1) t = t.Replace(".", ""); // "1.234.567"
        foreach (var c in t)
            if (!(char.IsAsciiDigit(c) || c is '.' or '-' or '+' or 'e' or 'E')) return null;
        return CalcValue.TryParseInvariant(t);
    }
}
