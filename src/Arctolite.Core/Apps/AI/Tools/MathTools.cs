using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.Calculator;

namespace Arctolite.Core.Apps.AI.Tools;

/// <summary>Number reading shared by the maths tools.</summary>
public static partial class Amounts
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [GeneratedRegex(@"^[$€£¥]?\s*(-?\d[\d,]*(?:\.\d+)?|-?\.\d+)\s*(k|m|mn|b|bn|thousand|million|billion|grand)?$", RegexOptions.IgnoreCase)]
    private static partial Regex AmountRegex();

    /// <summary>"$300k" → 300000, "1,234.5" → 1234.5, "2 million" → 2000000. Null when it isn't a number.</summary>
    public static decimal? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var m = AmountRegex().Match(s.Trim());
        if (!m.Success || !decimal.TryParse(Invariant(m.Groups[1].Value), NumberStyles.Number, Inv, out var d)) return null;
        return m.Groups[2].Value.ToLowerInvariant() switch
        {
            "k" or "thousand" or "grand" => d * 1000,
            "m" or "mn" or "million" => d * 1_000_000,
            "b" or "bn" or "billion" => d * 1_000_000_000,
            _ => d,
        };
    }

    /// <summary>
    /// A typed number in invariant form: "1,234.5" → "1234.5", "1.234,5" → "1234.5", "2,5" → "2.5" (a comma not followed
    /// by exactly three digits can't be a thousands separator), "1,500" → "1500" — or "1.5" where the user's decimal
    /// separator is a comma (de-DE, fr-FR…). "1.000.000" is a million there too.
    /// </summary>
    public static string Invariant(string n)
    {
        bool commaDecimal = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator == ",";
        int dot = n.LastIndexOf('.'), comma = n.LastIndexOf(',');
        if (comma < 0) return commaDecimal && n.IndexOf('.') != dot ? n.Replace(".", "") : n;
        if (dot > comma || comma == n.Length - 1) return n.Replace(",", "");
        if (dot >= 0) return n[..comma].Replace(".", "").Replace(",", "") + "." + n[(comma + 1)..];
        if (n.IndexOf(',') == comma && (commaDecimal || n.Length - comma - 1 != 3)) return n.Replace(',', '.');
        return n.Replace(",", "");
    }

    public const string Number = @"[$€£¥]?\s*-?(?:\d[\d,]*(?:\.\d+)?|\.\d+)(?:\s*(?:k|m|bn|thousand|million|billion|grand)\b)?";

    public static string Show(decimal d, int decimals = 2) => Math.Round(d, decimals, MidpointRounding.AwayFromZero).ToString("#,0." + new string('#', decimals), Inv);
    public static string Money(decimal d) => Math.Round(d, 2, MidpointRounding.AwayFromZero).ToString("#,0.00", Inv);
}

// ==================================================================================================== calculator

/// <summary>Arithmetic: "2 + 3 × 4", "what is 15 * (4 - 1)", "sqrt(2)^2", "2^64", "12 plus 7 times 3".</summary>
public sealed partial class CalculatorTool : AITool
{
    public override string Key => "calc";
    public override string Name => "Calculator";
    public override string Category => "Math";
    public override string Description => "Works out arithmetic exactly (decimal), with powers, roots, percentages and functions.";
    public override string Example => "what is 17.5% of 240 + 3^4";
    public override string Busy => "Calculating…";

    [GeneratedRegex(@"^(?:please\s+)?(?:what(?:'s|\s+is|s)|whats|calculate|calc|compute|evaluate|work out|how much is|solve|=)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Lead();
    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*(?:percent|%)\s+of\b", RegexOptions.IgnoreCase)] private static partial Regex PercentOf();
    [GeneratedRegex(@"(?<=[\d)\s])x(?=\s*[\d(])", RegexOptions.IgnoreCase)] private static partial Regex TimesX();
    [GeneratedRegex(@"^[\d\s+\-*/^().,%!πe√∛²³×÷−·]*$|^[\d\s+\-*/^().,%!πe√∛²³×÷−·a-z]*$")] private static partial Regex Allowed();
    [GeneratedRegex(@"[a-z]+")] private static partial Regex Words();
    [GeneratedRegex(@"\d[\d.,]*\d")] private static partial Regex Digits();
    [GeneratedRegex(@"^\d{4}-\d{1,2}-\d{1,2}$|^\d{1,2}[/.-]\d{1,2}[/.-]\d{2,4}$|^\(?\d{3}\)?[\s-]\d{3}-\d{4}$|^\d{3}-\d{4}$|^\d+\.\d+\.\d+")] private static partial Regex NotMath();

    static readonly HashSet<string> Known = new() { "sin", "cos", "tan", "asin", "acos", "atan", "arcsin", "arccos", "arctan", "sinh", "cosh", "tanh", "asinh", "acosh", "atanh", "ln", "log", "log10", "log2", "sqrt", "cbrt", "exp", "abs", "pi", "e", "mod" };

    /// <summary>The expression to evaluate, or null when the question isn't plain arithmetic.</summary>
    public static string? Expression(string question, out bool explicitAsk)
    {
        var s = question.Trim().TrimEnd('?', '!').Trim().Replace('’', '\'');
        explicitAsk = false;
        var lead = Lead().Match(s);
        if (lead.Success) { s = s[lead.Length..]; explicitAsk = true; }
        s = s.Trim().TrimEnd('=', '?').Trim().ToLowerInvariant();
        if (s.Length == 0 || s.Length > 300) return null;
        s = PercentOf().Replace(s, "$1% *");
        s = s.Replace("multiplied by", "*").Replace("divided by", "/").Replace("to the power of", "^").Replace("raised to", "^")
            .Replace("square root of", "sqrt ").Replace("cube root of", "cbrt ").Replace("squared", "^2").Replace("cubed", "^3")
            .Replace(" plus ", " + ").Replace(" minus ", " - ").Replace(" times ", " * ").Replace(" over ", " / ").Replace(" mod ", " mod ");
        s = TimesX().Replace(s, "*");
        if (NotMath().IsMatch(s)) return null;
        // Decimal commas ("1,5 + 2") and grouping as the user writes them; the evaluator reads every comma as grouping.
        s = Digits().Replace(s, m => Amounts.Invariant(m.Value));
        if (!s.Any(char.IsDigit) || !Allowed().IsMatch(s)) return null;
        foreach (Match w in Words().Matches(s))
            if (!Known.Contains(w.Value)) return null;
        // Something to work out: an operator between things, or a function / postfix.
        bool op = Regex.IsMatch(s, @"[\d)πe]\s*[+\-*/^×÷−·]\s*[\d(πe√∛a-z.]") || Regex.IsMatch(s, @"[a-z√∛!²³%]");
        if (!op) return null;
        return s;
    }

    public override double Match(string question)
    {
        if (question.Length > 300) return 0;
        var e = Expression(question, out var asked);
        if (e is null) return 0;
        return Evaluate(e) is null ? 0 : asked ? 0.95 : 0.9;
    }

    /// <summary>The value, with "a mod b" worked out in decimal (the evaluator has no mod).</summary>
    static CalcValue? Evaluate(string e)
    {
        var parts = e.Split(" mod ");
        if (parts.Length == 1) return Evaluator.TryEvaluate(e);
        if (parts.Length != 2) return null;
        if (Evaluator.TryEvaluate(parts[0])?.ToDecimal() is not { } a || Evaluator.TryEvaluate(parts[1])?.ToDecimal() is not { } b || b == 0) return null;
        var r = a % b;
        if (r != 0 && (r < 0) != (b < 0)) r += b;
        return CalcValue.Exact(r);
    }

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var e = Expression(question, out _);
        if (e is null) return Task.FromResult<ToolOutput?>(null);
        CalcValue v;
        try
        {
            if (e.Contains(" mod ")) v = Evaluate(e) ?? throw new CalcException("Can't work that out");
            else v = Evaluator.Evaluate(e);
        }
        catch (CalcException ex) { return Task.FromResult<ToolOutput?>(Instant("Calculator", Pretty(e) + ": " + ex.Message)); }
        catch (Exception ex) when (ex is OverflowException or DivideByZeroException) { return Task.FromResult<ToolOutput?>(Instant("Calculator", Pretty(e) + ": can't be worked out (" + ex.Message + ")")); }
        var result = CalcFormat.Format(v);
        var shown = Pretty(e);
        return Task.FromResult<ToolOutput?>(Instant("Calculator", shown + " = " + result, $"{shown} =\n\n**{result}**"));
    }

    static string Pretty(string e) => Regex.Replace(e.Replace("*", " × ").Replace("/", " ÷ "), @"\s+", " ").Replace("( ", "(").Replace(" )", ")").Trim();
}

// ==================================================================================================== scientific

/// <summary>Number theory and statistics: primes, factors, gcd/lcm, combinations, mean/median/σ, log base n, roots.</summary>
public sealed partial class ScientificTool : AITool
{
    public override string Key => "sci";
    public override string Name => "Scientific calculator";
    public override string Category => "Math";
    public override string Description => "Primes and factors, gcd and lcm, combinations, factorials, logs in any base, roots, and statistics of a list (mean, median, standard deviation).";
    public override string Example => "standard deviation of 4, 8, 15, 16, 23, 42";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : input;
    public override string Busy => "Calculating…";

    const string N = @"(-?\d[\d,]*(?:\.\d+)?)";
    [GeneratedRegex(@"^(?:is\s+)?(\d{1,19})\s+(?:a\s+)?prime(?:\s+number)?$|^is\s+(\d{1,19})\s+prime")] private static partial Regex IsPrime();
    [GeneratedRegex(@"prime\s+factori[sz]ation\s+of\s+(\d{1,19})|(?:prime\s+)?factors\s+of\s+(\d{1,19})|factori[sz]e\s+(\d{1,19})")] private static partial Regex Factors();
    [GeneratedRegex(@"\b(gcd|gcf|hcf|greatest common (?:divisor|factor)|highest common factor|lcm|least common multiple|lowest common multiple)\s*(?:of\s*)?\(?\s*((?:\d+\s*(?:,|and|\s)\s*)+\d+)\s*\)?")] private static partial Regex GcdLcm();
    [GeneratedRegex(@"(\d{1,4})\s*(?:choose|c|ncr)\s*(\d{1,4})\b|\bncr\s*\(?\s*(\d{1,4})\s*,\s*(\d{1,4})|combinations of (\d{1,4}) (?:items |things )?(?:taken |choose )?(\d{1,4})")] private static partial Regex Choose();
    [GeneratedRegex(@"(\d{1,4})\s*(?:p|npr)\s*(\d{1,4})\b|\bnpr\s*\(?\s*(\d{1,4})\s*,\s*(\d{1,4})|permutations of (\d{1,4}) (?:items |things )?(?:taken )?(\d{1,4})")] private static partial Regex Permute();
    [GeneratedRegex(@"factorial of (\d{1,3})|^(\d{1,3})\s*factorial$")] private static partial Regex Fact();
    [GeneratedRegex(@"\b(mean|average|avg|median|mode|range|standard deviation|std dev|stdev|sd|variance|sum|total|product|min(?:imum)?|max(?:imum)?|statistics|stats)\s+(?:of|for)\s*:?\s*\(?((?:-?\d+(?:\.\d+)?(?:\s*(?:[,;]|and)\s*|\s+)){1,500}-?\d+(?:\.\d+)?)\s*\)?$")] private static partial Regex Stats();
    [GeneratedRegex(@"\blog(?:arithm)?\s*(?:base\s*|_)" + N + @"\s*(?:of\s*)?" + N + @"|\blog\s+of\s+" + N + @"\s+(?:to\s+)?base\s+" + N)] private static partial Regex LogBase();
    [GeneratedRegex(@"(square|cube|\d+(?:st|nd|rd|th))\s+root\s+of\s+" + N)] private static partial Regex Root();
    [GeneratedRegex(@"(\d{1,4})(?:st|nd|rd|th)?\s+fibonacci(?:\s+number)?|fibonacci(?:\s+number)?\s+(\d{1,4})")] private static partial Regex Fib();

    static string Norm(string q) => ToolText.StripLead(ToolText.Norm(q), "what is", "what's", "whats", "find", "calculate", "compute", "the", "give me", "work out");

    public override double Match(string question)
    {
        var s = Norm(question);
        if (s.Length > 4000) return 0;
        if (IsPrime().IsMatch(s) || Factors().IsMatch(s) || GcdLcm().IsMatch(s) || Choose().IsMatch(s) && (s.Contains("choose") || s.Contains("ncr") || s.Contains("combination"))
            || Permute().IsMatch(s) && (s.Contains("npr") || s.Contains("permutation")) || Fact().IsMatch(s) || LogBase().IsMatch(s) || Root().IsMatch(s) || Fib().IsMatch(s))
            return 0.92;
        if (Stats().Match(s) is { Success: true } m && Numbers(m.Groups[2].Value).Count >= 2) return 0.92;
        return 0;
    }

    static List<decimal> Numbers(string s) => Regex.Matches(s, @"-?\d+(?:\.\d+)?").Select(m => decimal.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();

    public override async Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (question.Length > 4000) return null;
        if (Run(Norm(question)) is { } r) return r;
        // "/sci sin(30)": a plain expression, worked out like the calculator but answered as this tool.
        if (ctx.Forced && await new CalculatorTool().RunAsync(question, ctx, ct).ConfigureAwait(false) is { } calc)
            return calc with { ToolKey = Key, Title = Name };
        return null;
    }

    ToolOutput? Run(string s)
    {
        Match m;
        if ((m = IsPrime().Match(s)).Success)
        {
            var n = ulong.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, CultureInfo.InvariantCulture);
            bool p = IsPrimeNumber(n);
            var f = p || n < 2 ? "" : " (" + string.Join(" × ", Factorize(n)) + ")";
            return Instant("Prime check", $"{n:#,0} is {(p ? "" : "not ")}a prime number{f}.", $"**{n:#,0}** is {(p ? "" : "**not** ")}a prime number{f}.");
        }
        if ((m = Factors().Match(s)).Success)
        {
            var n = ulong.Parse(new[] { m.Groups[1], m.Groups[2], m.Groups[3] }.First(g => g.Success).Value, CultureInfo.InvariantCulture);
            if (n < 2) return Instant("Prime factors", $"{n} has no prime factors.");
            var fs = Factorize(n);
            var grouped = string.Join(" × ", fs.GroupBy(x => x).Select(g => g.Count() > 1 ? $"{g.Key}^{g.Count()}" : g.Key.ToString(CultureInfo.InvariantCulture)));
            return Instant("Prime factors", $"{n:#,0} = {grouped}", $"{n:#,0} =\n\n**{grouped}**");
        }
        if ((m = GcdLcm().Match(s)).Success)
        {
            var nums = Regex.Matches(m.Groups[2].Value, @"\d+").Select(x => BigInteger.Parse(x.Value, CultureInfo.InvariantCulture)).ToList();
            bool lcm = m.Groups[1].Value.Contains('l') && !m.Groups[1].Value.StartsWith("highest") || m.Groups[1].Value.Contains("multiple");
            var r = nums.Aggregate((a, b) => lcm ? (a == 0 || b == 0 ? 0 : BigInteger.Abs(a * b) / BigInteger.GreatestCommonDivisor(a, b)) : BigInteger.GreatestCommonDivisor(a, b));
            var label = lcm ? "Least common multiple" : "Greatest common divisor";
            return Instant(label, $"{label} of {string.Join(", ", nums)} = {r}", $"{label} of {string.Join(", ", nums)} =\n\n**{r}**");
        }
        if ((m = Fact().Match(s)).Success)
        {
            int n = int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, CultureInfo.InvariantCulture);
            BigInteger f = 1;
            for (int i = 2; i <= n; i++) f *= i;
            var txt = f.ToString(CultureInfo.InvariantCulture);
            return Instant("Factorial", $"{n}! = {txt}", $"{n}! =\n\n**{(txt.Length > 60 ? txt[..1] + "." + txt[1..12] + "e" + (txt.Length - 1) : f.ToString("#,0", CultureInfo.InvariantCulture))}**" + (txt.Length > 60 ? $"\n\n({txt.Length} digits)" : ""));
        }
        if ((m = Choose().Match(s)).Success && (s.Contains("choose") || s.Contains("ncr") || s.Contains("combination")))
        {
            var g = Pair(m);
            var r = Binomial(g.N, g.K);
            return Instant("Combinations", $"{g.N} choose {g.K} = {r}", $"C({g.N}, {g.K}) =\n\n**{r:#,0}**");
        }
        if ((m = Permute().Match(s)).Success)
        {
            var g = Pair(m);
            BigInteger r = g.K > g.N ? 0 : 1;
            for (int i = g.N - g.K + 1; i <= g.N && g.K <= g.N; i++) r *= i;
            return Instant("Permutations", $"P({g.N}, {g.K}) = {r}", $"P({g.N}, {g.K}) =\n\n**{r:#,0}**");
        }
        if ((m = Fib().Match(s)).Success)
        {
            int n = int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, CultureInfo.InvariantCulture);
            BigInteger a = 0, b = 1;
            for (int i = 0; i < n; i++) (a, b) = (b, a + b);
            return Instant("Fibonacci", $"F({n}) = {a}", $"F({n}) =\n\n**{a:#,0}**");
        }
        if ((m = LogBase().Match(s)).Success)
        {
            double b, x;
            if (m.Groups[1].Success) { b = D(m.Groups[1].Value); x = D(m.Groups[2].Value); }
            else { x = D(m.Groups[3].Value); b = D(m.Groups[4].Value); }
            var v = CalcMath.LogBase(CalcValue.Approx(x), CalcValue.Approx(b));
            var r = CalcFormat.Format(v);
            return Instant("Logarithm", $"log base {b} of {x} = {r}", $"log{Sub(b)}({x}) =\n\n**{r}**");
        }
        if ((m = Root().Match(s)).Success)
        {
            int n = m.Groups[1].Value switch { "square" => 2, "cube" => 3, var o => int.Parse(Regex.Match(o, @"\d+").Value, CultureInfo.InvariantCulture) };
            var x = CalcValue.TryParseInvariant(m.Groups[2].Value.Replace(",", ""));
            if (x is null || n < 2) return null;
            var r = CalcFormat.Format(CalcMath.Root(x.Value, n));
            var name = n == 2 ? "Square root" : n == 3 ? "Cube root" : n + "th root";
            return Instant(name, $"{name} of {m.Groups[2].Value} = {r}", $"{(n == 2 ? "√" : n == 3 ? "∛" : $"{n}√")}{m.Groups[2].Value} =\n\n**{r}**");
        }
        if ((m = Stats().Match(s)).Success)
        {
            var xs = Numbers(m.Groups[2].Value);
            if (xs.Count < 1) return null;
            return StatsOutput(m.Groups[1].Value, xs);
        }
        return null;
    }

    ToolOutput StatsOutput(string what, List<decimal> xs)
    {
        var sorted = xs.OrderBy(x => x).ToList();
        decimal sum = xs.Sum(), mean = sum / xs.Count;
        decimal median = sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
        double varPop = xs.Sum(x => Math.Pow((double)(x - mean), 2)) / xs.Count;
        double varSample = xs.Count > 1 ? xs.Sum(x => Math.Pow((double)(x - mean), 2)) / (xs.Count - 1) : 0;
        var modeGroups = xs.GroupBy(x => x).OrderByDescending(g => g.Count()).ToList();
        string mode = modeGroups[0].Count() == 1 ? "none (every value appears once)" : string.Join(", ", modeGroups.Where(g => g.Count() == modeGroups[0].Count()).Select(g => Amounts.Show(g.Key, 6)));
        decimal product = 1;
        try { foreach (var x in xs) product *= x; } catch (OverflowException) { product = 0; }
        var rows = new List<(string, string)>
        {
            ("Count", xs.Count.ToString(CultureInfo.InvariantCulture)), ("Sum", Amounts.Show(sum, 6)), ("Mean", Amounts.Show(mean, 6)), ("Median", Amounts.Show(median, 6)),
            ("Mode", mode), ("Min", Amounts.Show(sorted[0], 6)), ("Max", Amounts.Show(sorted[^1], 6)), ("Range", Amounts.Show(sorted[^1] - sorted[0], 6)),
            ("Standard deviation (population)", ToolText.Num(Math.Sqrt(varPop), 6)), ("Standard deviation (sample)", ToolText.Num(Math.Sqrt(varSample), 6)),
            ("Variance (population)", ToolText.Num(varPop, 6)), ("Variance (sample)", ToolText.Num(varSample, 6)),
        };
        string key = what switch
        {
            "mean" or "average" or "avg" => "Mean", "median" => "Median", "mode" => "Mode", "range" => "Range", "sum" or "total" => "Sum",
            "min" or "minimum" => "Min", "max" or "maximum" => "Max", "variance" => "Variance (sample)", "product" => "Product",
            "standard deviation" or "std dev" or "stdev" or "sd" => "Standard deviation (sample)", _ => "",
        };
        if (key == "Product") rows.Insert(2, ("Product", product == 0 && xs.All(x => x != 0) ? "too large" : Amounts.Show(product, 6)));
        var headline = key.Length > 0 ? rows.First(r => r.Item1 == key) : default;
        var md = (headline.Item1 is not null ? $"{headline.Item1} of {xs.Count} values =\n\n**{headline.Item2}**\n\n" : "") + ToolText.Table(rows, "Statistic", "Value");
        return Instant("Statistics", ToolText.Lines(rows), md);
    }

    static (int N, int K) Pair(Match m)
    {
        var gs = m.Groups.Cast<Group>().Skip(1).Where(g => g.Success).ToList();
        return (int.Parse(gs[0].Value, CultureInfo.InvariantCulture), int.Parse(gs[1].Value, CultureInfo.InvariantCulture));
    }

    static double D(string s) => double.Parse(s.Replace(",", ""), CultureInfo.InvariantCulture);
    static string Sub(double b) => string.Concat(b.ToString(CultureInfo.InvariantCulture).Select(c => c is >= '0' and <= '9' ? (char)('₀' + (c - '0')) : c));

    public static BigInteger Binomial(int n, int k)
    {
        if (k < 0 || k > n) return 0;
        k = Math.Min(k, n - k);
        BigInteger r = 1;
        for (int i = 1; i <= k; i++) r = r * (n - k + i) / i;
        return r;
    }

    public static bool IsPrimeNumber(ulong n)
    {
        if (n < 2) return false;
        foreach (ulong p in new ulong[] { 2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37 })
        {
            if (n == p) return true;
            if (n % p == 0) return false;
        }
        // Deterministic Miller–Rabin for 64-bit numbers.
        ulong d = n - 1; int r = 0;
        while (d % 2 == 0) { d /= 2; r++; }
        foreach (ulong a in new ulong[] { 2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37 })
        {
            var x = (ulong)BigInteger.ModPow(a, d, n);
            if (x == 1 || x == n - 1) continue;
            bool comp = true;
            for (int i = 1; i < r; i++)
            {
                x = (ulong)((UInt128)x * x % n);
                if (x == n - 1) { comp = false; break; }
            }
            if (comp) return false;
        }
        return true;
    }

    /// <summary>Prime factors in order (trial division, then Pollard's rho for big leftovers).</summary>
    public static List<ulong> Factorize(ulong n)
    {
        var fs = new List<ulong>();
        foreach (ulong p in new ulong[] { 2, 3, 5 })
            while (n % p == 0) { fs.Add(p); n /= p; }
        for (ulong p = 7; p * p <= n && p < 100_000; p += 2)
            while (n % p == 0) { fs.Add(p); n /= p; }
        if (n > 1) Rho(n, fs);
        fs.Sort();
        return fs;
    }

    static void Rho(ulong n, List<ulong> fs)
    {
        if (n == 1) return;
        if (IsPrimeNumber(n)) { fs.Add(n); return; }
        for (ulong c = 1; ; c++)
        {
            ulong x = 2, y = 2, d = 1;
            ulong F(ulong v) => (ulong)(((UInt128)v * v + c) % n);
            while (d == 1)
            {
                x = F(x); y = F(F(y));
                d = (ulong)BigInteger.GreatestCommonDivisor(x > y ? x - y : y - x, n);
            }
            if (d != n) { Rho(d, fs); Rho(n / d, fs); return; }
        }
    }
}

// ==================================================================================================== units

/// <summary>Unit conversion through the calculator's <see cref="Units"/>: "5 km to miles", "how many cups in a gallon".</summary>
public sealed partial class UnitConvertTool : AITool
{
    public override string Key => "convert";
    public override string Name => "Unit converter";
    public override string Category => "Math";
    public override string Description => "Converts length, area, volume, mass, temperature, speed, time, data, energy and pressure.";
    public override string Example => "convert 5 km to miles";
    public override string Busy => "Converting…";

    static readonly Dictionary<string, List<(UnitCategory Cat, Unit Unit)>> Aliases = BuildAliases();

    static Dictionary<string, List<(UnitCategory, Unit)>> BuildAliases()
    {
        var map = new Dictionary<string, List<(UnitCategory, Unit)>>(StringComparer.Ordinal);
        void Add(string alias, string cat, string id)
        {
            var c = Units.Category(cat)!;
            var u = c.Find(id)!;
            alias = alias.ToLowerInvariant();
            if (!map.TryGetValue(alias, out var list)) map[alias] = list = new();
            if (!list.Any(x => x.Item2 == u)) list.Add((c, u));
        }
        foreach (var c in Units.Categories)
            foreach (var u in c.Units)
            {
                var name = u.Name.ToLowerInvariant();
                var plain = Regex.Replace(name, @"\s*\(.*\)", "");
                Add(plain, c.Id, u.Id);
                if (plain.EndsWith('s')) Add(plain[..^1], c.Id, u.Id);
                if (u.Symbol.Length > 0 && c.Id != "data") Add(u.Symbol, c.Id, u.Id);
                Add(u.Id, c.Id, u.Id);
            }
        foreach (var u in Units.Category("data")!.Units) { Add(u.Symbol, "data", u.Id); }
        var extra = new (string, string, string)[]
        {
            ("metre", "length", "m"), ("metres", "length", "m"), ("meter", "length", "m"), ("kilometre", "length", "km"), ("kilometres", "length", "km"),
            ("kms", "length", "km"), ("centimetre", "length", "cm"), ("centimetres", "length", "cm"), ("millimetre", "length", "mm"), ("millimetres", "length", "mm"),
            ("foot", "length", "ft"), ("feet", "length", "ft"), ("inch", "length", "in"), ("inches", "length", "in"), ("\"", "length", "in"), ("'", "length", "ft"),
            ("yard", "length", "yd"), ("yards", "length", "yd"), ("mile", "length", "mi"), ("miles", "length", "mi"), ("nautical mile", "length", "nmi"), ("micron", "length", "um"), ("microns", "length", "um"),
            ("sq m", "area", "m2"), ("sqm", "area", "m2"), ("square metre", "area", "m2"), ("square metres", "area", "m2"), ("sq ft", "area", "ft2"), ("sqft", "area", "ft2"),
            ("square foot", "area", "ft2"), ("square feet", "area", "ft2"), ("sq km", "area", "km2"), ("square kilometre", "area", "km2"), ("square kilometres", "area", "km2"), ("sq mi", "area", "mi2"),
            ("acre", "area", "ac"), ("hectare", "area", "ha"), ("square inch", "area", "in2"), ("square inches", "area", "in2"), ("square yard", "area", "yd2"),
            ("litre", "volume", "l"), ("litres", "volume", "l"), ("liter", "volume", "l"), ("millilitre", "volume", "ml"), ("millilitres", "volume", "ml"), ("milliliter", "volume", "ml"),
            ("gallon", "volume", "gal"), ("gallons", "volume", "gal"), ("us gallon", "volume", "gal"), ("uk gallon", "volume", "galuk"), ("imperial gallon", "volume", "galuk"), ("imperial gallons", "volume", "galuk"),
            ("cup", "volume", "cup"), ("cups", "volume", "cup"), ("pint", "volume", "pt"), ("pints", "volume", "pt"), ("quart", "volume", "qt"), ("quarts", "volume", "qt"),
            ("tablespoon", "volume", "tbsp"), ("tablespoons", "volume", "tbsp"), ("teaspoon", "volume", "tsp"), ("teaspoons", "volume", "tsp"), ("fluid ounce", "volume", "floz"),
            ("fluid ounces", "volume", "floz"), ("fl oz", "volume", "floz"), ("cubic metre", "volume", "m3"), ("cubic meter", "volume", "m3"), ("cc", "volume", "cm3"), ("cubic foot", "volume", "ft3"), ("cubic feet", "volume", "ft3"),
            ("gram", "mass", "g"), ("grams", "mass", "g"), ("gramme", "mass", "g"), ("kilo", "mass", "kg"), ("kilos", "mass", "kg"), ("kilogramme", "mass", "kg"), ("kgs", "mass", "kg"),
            ("pound", "mass", "lb"), ("pounds", "mass", "lb"), ("lbs", "mass", "lb"), ("ounce", "mass", "oz"), ("ounces", "mass", "oz"), ("stone", "mass", "st"),
            ("tonne", "mass", "t"), ("tonnes", "mass", "t"), ("metric ton", "mass", "t"), ("metric tons", "mass", "t"), ("ton", "mass", "ton"), ("tons", "mass", "ton"), ("carat", "mass", "ct"), ("milligram", "mass", "mg"), ("milligrams", "mass", "mg"),
            ("celsius", "temperature", "c"), ("centigrade", "temperature", "c"), ("°c", "temperature", "c"), ("c", "temperature", "c"), ("fahrenheit", "temperature", "f"), ("°f", "temperature", "f"),
            ("f", "temperature", "f"), ("kelvin", "temperature", "k"), ("k", "temperature", "k"), ("rankine", "temperature", "r"),
            ("mph", "speed", "mph"), ("miles per hour", "speed", "mph"), ("kph", "speed", "kmh"), ("km/h", "speed", "kmh"), ("kmh", "speed", "kmh"), ("kilometres per hour", "speed", "kmh"),
            ("kilometers per hour", "speed", "kmh"), ("m/s", "speed", "ms"), ("metres per second", "speed", "ms"), ("meters per second", "speed", "ms"), ("knot", "speed", "kn"), ("knots", "speed", "kn"), ("ft/s", "speed", "fts"),
            ("second", "time", "s"), ("seconds", "time", "s"), ("sec", "time", "s"), ("secs", "time", "s"), ("minute", "time", "min"), ("minutes", "time", "min"), ("mins", "time", "min"),
            ("hour", "time", "h"), ("hours", "time", "h"), ("hr", "time", "h"), ("hrs", "time", "h"), ("day", "time", "d"), ("days", "time", "d"), ("week", "time", "wk"), ("weeks", "time", "wk"),
            ("month", "time", "mo"), ("months", "time", "mo"), ("year", "time", "yr"), ("years", "time", "yr"), ("millisecond", "time", "ms"), ("milliseconds", "time", "ms"),
            ("byte", "data", "B"), ("bytes", "data", "B"), ("bit", "data", "bit"), ("bits", "data", "bit"), ("kilobyte", "data", "kB"), ("kilobytes", "data", "kB"), ("kb", "data", "kB"),
            ("megabyte", "data", "MB"), ("megabytes", "data", "MB"), ("mb", "data", "MB"), ("gigabyte", "data", "GB"), ("gigabytes", "data", "GB"), ("gb", "data", "GB"),
            ("terabyte", "data", "TB"), ("terabytes", "data", "TB"), ("tb", "data", "TB"), ("kib", "data", "KiB"), ("mib", "data", "MiB"), ("gib", "data", "GiB"), ("tib", "data", "TiB"), ("pb", "data", "PB"),
            ("joule", "energy", "j"), ("joules", "energy", "j"), ("calorie", "energy", "cal"), ("calories", "energy", "kcal"), ("kilocalorie", "energy", "kcal"), ("kilocalories", "energy", "kcal"),
            ("kwh", "energy", "kwh"), ("kilowatt hour", "energy", "kwh"), ("kilowatt hours", "energy", "kwh"), ("btu", "energy", "btu"), ("btus", "energy", "btu"), ("ev", "energy", "ev"),
            ("psi", "pressure", "psi"), ("bar", "pressure", "bar"), ("bars", "pressure", "bar"), ("atmosphere", "pressure", "atm"), ("atmospheres", "pressure", "atm"), ("atm", "pressure", "atm"),
            ("pascal", "pressure", "pa"), ("pascals", "pressure", "pa"), ("kpa", "pressure", "kpa"), ("hpa", "pressure", "pa"), ("mmhg", "pressure", "mmhg"), ("inhg", "pressure", "inhg"), ("torr", "pressure", "torr"),
        };
        foreach (var (a, c, u) in extra) Add(a, c, u);
        return map;
    }

    const string UnitWords = @"[a-zA-Z°µ/²³'"" ]{1,30}?";
    [GeneratedRegex(@"^(?:please\s+)?(?:convert\s+|change\s+|what(?:'s|\s+is)\s+|how\s+(?:much|many)\s+is\s+|how\s+(?:much|many)\s+are\s+)?(?<n>-?\d[\d,]*(?:\.\d+)?|-?\.\d+|a|an|one)\s*(?<from>" + UnitWords + @")\s+(?:to|in|into|as|in\s+to|=|equals?\s+how\s+many)\s+(?<to>" + UnitWords + @")$", RegexOptions.IgnoreCase)]
    private static partial Regex Direct();
    [GeneratedRegex(@"^how\s+many\s+(?<to>" + UnitWords + @")\s+(?:are\s+)?(?:there\s+)?(?:in|per|to)\s+(?:a|an|one|(?<n>-?\d[\d,]*(?:\.\d+)?))?\s*(?<from>" + UnitWords + @")$", RegexOptions.IgnoreCase)]
    private static partial Regex HowMany();

    record Parsed(decimal Amount, UnitCategory Cat, Unit From, Unit To);

    static Parsed? Parse(string question)
    {
        var s = question.Trim().TrimEnd('?', '.', '!').Trim().Replace('’', '\'');
        var m = Direct().Match(s);
        if (!m.Success) m = HowMany().Match(s);
        if (!m.Success) return null;
        decimal amount = 1;
        var n = m.Groups["n"].Value;
        if (n.Length > 0 && n is not ("a" or "an" or "one") && !decimal.TryParse(Amounts.Invariant(n), NumberStyles.Number, CultureInfo.InvariantCulture, out amount)) return null;
        var from = Lookup(m.Groups["from"].Value);
        var to = Lookup(m.Groups["to"].Value);
        if (from is null || to is null) return null;
        foreach (var f in from)
            foreach (var t in to)
                if (f.Cat.Id == t.Cat.Id) return new Parsed(amount, f.Cat, f.Unit, t.Unit);
        return null;
    }

    static List<(UnitCategory Cat, Unit Unit)>? Lookup(string word)
    {
        var w = word.Trim().ToLowerInvariant();
        w = Regex.Replace(w, @"^(?:degrees?|deg)\s+", "°").Replace("° ", "°");
        if (w is "°c" or "°f" or "°k") { }
        else if (w.StartsWith('°') && w.Length > 1) w = w[1..];
        if (Aliases.TryGetValue(w, out var list)) return list;
        // "Data" symbols keep their case.
        if (Aliases.TryGetValue(word.Trim(), out list)) return list;
        if (w.EndsWith('s') && Aliases.TryGetValue(w[..^1], out list)) return list;
        return null;
    }

    public override double Match(string question) => question.Length < 160 && Parse(question) is not null ? 0.93 : 0;

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var p = Parse(question);
        if (p is null) return Task.FromResult<ToolOutput?>(null);
        CalcValue r;
        try { r = Units.Convert(CalcValue.Exact(p.Amount), p.From, p.To); }
        catch (CalcException) { return Task.FromResult<ToolOutput?>(null); }
        var value = CalcFormat.Format(r.ToDecimal() is { } d ? CalcValue.Exact(Units.RoundSignificant(d, 10)) : r);
        var a = Amounts.Show(p.Amount, 10);
        var text = $"{a} {p.From.Symbol} = {value} {p.To.Symbol}";
        var md = $"{a} {p.From.Name.ToLowerInvariant()} =\n\n**{value} {p.To.Symbol}**\n\n{p.Cat.Name}: 1 {p.From.Symbol} = {CalcFormat.Format(Units.Convert(CalcValue.One, p.From, p.To))} {p.To.Symbol}";
        if (p.Cat.Id == "temperature") md = $"{a} {p.From.Symbol} =\n\n**{value} {p.To.Symbol}**";
        return Task.FromResult<ToolOutput?>(Instant("Unit conversion", text, md));
    }
}

// ==================================================================================================== percentages

/// <summary>Percentages and tips: "15% of 80", "what percent is 12 of 50", "change from 50 to 75", "18% tip on 64.50 split 3 ways".</summary>
public sealed partial class PercentTool : AITool
{
    public override string Key => "percent";
    public override string Name => "Percentages & tips";
    public override string Category => "Math";
    public override string Description => "Percent of a number, what percent one number is of another, percentage change, adding or taking off a percentage, tips and splitting a bill.";
    public override string Example => "18% tip on $64.50 split 3 ways";
    public override string? AsQuestion(string input) => null;
    public override string Busy => "Calculating…";

    const string A = Amounts.Number;
    const string P = @"(-?\d+(?:\.\d+)?)\s*(?:%|percent|per\s*cent)";
    [GeneratedRegex(@"^(?:what(?:'s|\s+is)\s+|calculate\s+)?" + P + @"\s+of\s+(" + A + ")$", RegexOptions.IgnoreCase)] private static partial Regex Of();
    [GeneratedRegex(@"^(?:what\s+percent(?:age)?\s+(?:of\s+(?<b>" + A + @")\s+)?is\s+(?<a>" + A + @")(?:\s+(?:of|out\s+of)\s+(?<b2>" + A + @"))?|(?<a>" + A + @")\s+is\s+what\s+percent(?:age)?\s+of\s+(?<b2>" + A + @")|(?<a>" + A + @")\s+(?:out\s+of|of|/)\s+(?<b2>" + A + @")\s+(?:as\s+a|in)\s+percent(?:age)?)$", RegexOptions.IgnoreCase)] private static partial Regex WhatPercent();
    [GeneratedRegex(@"percent(?:age)?\s+(?:change|increase|decrease|difference)\s+(?:from|between)\s+(?<a>" + A + @")\s+(?:to|and)\s+(?<b>" + A + ")$", RegexOptions.IgnoreCase)] private static partial Regex Change();
    [GeneratedRegex(@"^(?:what\s+is\s+)?(?<a>" + A + @")\s*(?<op>\+|-|plus|minus|increased\s+by|decreased\s+by|reduced\s+by|less|with|after|off)\s*" + P + @"(?:\s+(?:off|discount|tax|vat))?$|^(?:add|take|take\s+off|subtract)\s+" + P + @"\s+(?<op2>to|from|off)\s+(?<a2>" + A + ")$", RegexOptions.IgnoreCase)] private static partial Regex Adjust();
    [GeneratedRegex(@"(?:(?<p>\d+(?:\.\d+)?)\s*%?\s*(?:percent\s+)?tip\s+(?:on|for)\s+(?<a>" + A + @")|tip\s+(?:of\s+)?(?<p>\d+(?:\.\d+)?)\s*%\s+(?:on|for)\s+(?<a>" + A + @")|tip\s+(?:on|for)\s+(?:a\s+)?(?<a>" + A + @")(?:\s+bill)?(?:\s+at\s+(?<p>\d+(?:\.\d+)?)\s*%)?)(?:.*?(?:split|divided|shared)\s+(?:between\s+|among\s+|by\s+)?(?<n>\d+)(?:\s+(?:ways|people|persons))?)?", RegexOptions.IgnoreCase)] private static partial Regex Tip();

    public override double Match(string question)
    {
        var s = Clean(question);
        if (s.Length > 200) return 0;
        return Of().IsMatch(s) || WhatPercent().IsMatch(s) || Change().IsMatch(s) || Adjust().IsMatch(s) || Tip().IsMatch(s) ? 0.96 : 0; // above the calculator: "15% of 80" reads better as a percentage
    }

    static string Clean(string q) => Regex.Replace(q.Trim().TrimEnd('?', '.', '!', '=').Trim(), @"\s+", " ");
    static decimal Amt(string s) => Amounts.Parse(s) ?? throw new FormatException();
    static decimal Pct(string s) => decimal.Parse(s, CultureInfo.InvariantCulture);

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var s = Clean(question);
        try { return Task.FromResult(Run(s)); }
        catch (Exception ex) when (ex is FormatException or OverflowException or DivideByZeroException) { return Task.FromResult<ToolOutput?>(null); }
    }

    ToolOutput? Run(string s)
    {
        Match m;
        if ((m = Tip().Match(s)).Success)
        {
            var bill = Amt(m.Groups["a"].Value);
            var p = m.Groups["p"].Success ? Pct(m.Groups["p"].Value) : 0;
            var rows = new List<(string, string)>();
            var pcts = p > 0 ? new[] { p } : new decimal[] { 15, 18, 20 };
            int n = m.Groups["n"].Success ? Math.Max(1, int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture)) : 1;
            foreach (var pc in pcts)
            {
                var tip = bill * pc / 100;
                rows.Add(($"{Amounts.Show(pc)}% tip", Amounts.Money(tip) + "  (total " + Amounts.Money(bill + tip) + (n > 1 ? $", {Amounts.Money((bill + tip) / n)} each for {n}" : "") + ")"));
            }
            var head = p > 0 ? $"Tip: **{Amounts.Money(bill * p / 100)}** · Total: **{Amounts.Money(bill * (1 + p / 100))}**" + (n > 1 ? $" · Each ({n}): **{Amounts.Money(bill * (1 + p / 100) / n)}**" : "") + "\n\n" : "";
            return Instant("Tip", $"Bill {Amounts.Money(bill)}\n" + ToolText.Lines(rows), head + ToolText.Table(rows, "Bill " + Amounts.Money(bill), ""));
        }
        if ((m = Of().Match(s)).Success)
        {
            var p = Pct(m.Groups[1].Value); var a = Amt(m.Groups[2].Value);
            var r = a * p / 100;
            return Instant("Percentage", $"{Amounts.Show(p, 4)}% of {Amounts.Show(a, 4)} = {Amounts.Show(r, 6)}", $"{Amounts.Show(p, 4)}% of {Amounts.Show(a, 4)} =\n\n**{Amounts.Show(r, 6)}**");
        }
        if ((m = WhatPercent().Match(s)).Success)
        {
            var a = Amt(m.Groups["a"].Value);
            var bs = m.Groups["b"].Success ? m.Groups["b"].Value : m.Groups["b2"].Value;
            if (bs.Length == 0) return null;
            var b = Amt(bs);
            if (b == 0) return null;
            var r = a / b * 100;
            return Instant("Percentage", $"{Amounts.Show(a, 4)} is {Amounts.Show(r, 4)}% of {Amounts.Show(b, 4)}", $"{Amounts.Show(a, 4)} is\n\n**{Amounts.Show(r, 4)}%**\n\nof {Amounts.Show(b, 4)}");
        }
        if ((m = Change().Match(s)).Success)
        {
            var a = Amt(m.Groups["a"].Value); var b = Amt(m.Groups["b"].Value);
            if (a == 0) return Instant("Percentage change", "A change from 0 can't be expressed as a percentage.");
            var r = (b - a) / Math.Abs(a) * 100;
            var word = r >= 0 ? "increase" : "decrease";
            return Instant("Percentage change", $"From {Amounts.Show(a, 4)} to {Amounts.Show(b, 4)} is a {Amounts.Show(Math.Abs(r), 4)}% {word} ({(b - a >= 0 ? "+" : "")}{Amounts.Show(b - a, 4)})",
                $"From {Amounts.Show(a, 4)} to {Amounts.Show(b, 4)}:\n\n**{(r >= 0 ? "+" : "−")}{Amounts.Show(Math.Abs(r), 4)}%** ({word})");
        }
        if ((m = Adjust().Match(s)).Success)
        {
            bool second = m.Groups["a2"].Success;
            var a = Amt(second ? m.Groups["a2"].Value : m.Groups["a"].Value);
            var p = Pct(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
            var op = (second ? m.Groups["op2"].Value : m.Groups["op"].Value).ToLowerInvariant();
            bool minus = op is "-" or "minus" or "less" or "off" or "from" || op.StartsWith("decreased") || op.StartsWith("reduced") || s.Contains(" off", StringComparison.OrdinalIgnoreCase) || s.StartsWith("take", StringComparison.OrdinalIgnoreCase) || s.StartsWith("subtract", StringComparison.OrdinalIgnoreCase);
            var r = minus ? a * (1 - p / 100) : a * (1 + p / 100);
            var label = $"{Amounts.Show(a, 4)} {(minus ? "−" : "+")} {Amounts.Show(p, 4)}%";
            return Instant("Percentage", $"{label} = {Amounts.Show(r, 6)} ({(minus ? "−" : "+")}{Amounts.Show(Math.Abs(r - a), 6)})", $"{label} =\n\n**{Amounts.Show(r, 6)}**\n\n({(minus ? "−" : "+")}{Amounts.Show(Math.Abs(r - a), 6)})");
        }
        return null;
    }
}

// ==================================================================================================== loans

/// <summary>Loan / mortgage payments and compound or simple interest.</summary>
public sealed partial class LoanTool : AITool
{
    public override string Key => "loan";
    public override string Name => "Loan & interest";
    public override string Category => "Money";
    public override string Description => "Monthly loan or mortgage payments, total interest, and compound or simple interest growth.";
    public override string Example => "mortgage payment on $350k at 6.5% for 30 years";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "loan payment on " + input;
    public override string Busy => "Calculating…";

    const string A = Amounts.Number;
    [GeneratedRegex(@"(?:loan|mortgage|car\s+loan|payment|repayment|monthly\s+payment)s?\b.*?(?<a>" + A + @")\s*(?:loan|mortgage)?\s*(?:at|@|with|,)\s*(?:an?\s+)?(?:interest\s+(?:rate\s+)?(?:of\s+)?)?(?<r>\d+(?:\.\d+)?)\s*%(?:\s*(?:apr|interest|a\s+year|per\s+year|annual(?:ly)?))?\s*(?:for|over|,)\s*(?<n>\d+(?:\.\d+)?)\s*(?<u>years?|yrs?|months?|mos?)", RegexOptions.IgnoreCase)] private static partial Regex Loan();
    [GeneratedRegex(@"(?<kind>compound|simple)\s+interest\b.*?(?<a>" + A + @")\s*(?:at|@|with)\s*(?<r>\d+(?:\.\d+)?)\s*%.*?(?:for|over)\s*(?<n>\d+(?:\.\d+)?)\s*(?<u>years?|yrs?|months?)(?:.*?compounded\s+(?<f>daily|monthly|quarterly|annually|yearly|weekly))?", RegexOptions.IgnoreCase)] private static partial Regex Interest();
    [GeneratedRegex(@"(?<a>" + A + @")\s*(?:invested\s+)?at\s*(?<r>\d+(?:\.\d+)?)\s*%\s*(?:a\s+year\s+|per\s+year\s+|annually\s+|interest\s+)?(?:for|over|after)\s*(?<n>\d+(?:\.\d+)?)\s*(?<u>years?|yrs?)(?:.*?compounded\s+(?<f>daily|monthly|quarterly|annually|yearly|weekly))?", RegexOptions.IgnoreCase)] private static partial Regex Grow();

    public override double Match(string question)
    {
        if (question.Length > 250) return 0;
        if (Loan().IsMatch(question) || Interest().IsMatch(question)) return 0.95;
        if (Grow().IsMatch(question) && Regex.IsMatch(question, @"\b(invest|interest|grow|worth|saving|deposit|compound)", RegexOptions.IgnoreCase)) return 0.9;
        return 0;
    }

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (question.Length > 250) return Task.FromResult<ToolOutput?>(null); // forced with long text: the patterns backtrack badly
        try { return Task.FromResult(Run(question)); }
        catch (Exception ex) when (ex is FormatException or OverflowException) { return Task.FromResult<ToolOutput?>(null); }
    }

    static double Years(Match m) => double.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) / (m.Groups["u"].Value.StartsWith("m", StringComparison.OrdinalIgnoreCase) ? 12 : 1);

    ToolOutput? Run(string q)
    {
        var m = Interest().Match(q);
        if (!m.Success) m = Grow().Match(q);
        if (m.Success && !Loan().IsMatch(q))
        {
            double p = (double)(Amounts.Parse(m.Groups["a"].Value) ?? 0), r = double.Parse(m.Groups["r"].Value, CultureInfo.InvariantCulture) / 100, t = Years(m);
            bool simple = m.Groups["kind"].Value.Equals("simple", StringComparison.OrdinalIgnoreCase);
            int f = m.Groups["f"].Value.ToLowerInvariant() switch { "daily" => 365, "weekly" => 52, "monthly" => 12, "quarterly" => 4, _ => 1 };
            double total = simple ? p * (1 + r * t) : p * Math.Pow(1 + r / f, f * t);
            var how = simple ? "simple interest" : "compounded " + (f switch { 365 => "daily", 52 => "weekly", 12 => "monthly", 4 => "quarterly", _ => "yearly" });
            var rows = new List<(string, string)> { ("Starting amount", Money(p)), ("Rate", I($"{r * 100:0.###}% a year, {how}")), ("Time", I($"{t:0.##} years")), ("Interest earned", Money(total - p)), ("Final amount", Money(total)) };
            return Instant("Interest", ToolText.Lines(rows), I($"After {t:0.##} years: **{Money(total)}** (interest {Money(total - p)})\n\n") + ToolText.Table(rows, "", ""));
        }
        m = Loan().Match(q);
        if (!m.Success) return null;
        double principal = (double)(Amounts.Parse(m.Groups["a"].Value) ?? 0), rate = double.Parse(m.Groups["r"].Value, CultureInfo.InvariantCulture) / 100 / 12;
        int months = (int)Math.Round(Years(m) * 12);
        if (principal <= 0 || months <= 0) return null;
        double pay = rate == 0 ? principal / months : principal * rate / (1 - Math.Pow(1 + rate, -months));
        var lrows = new List<(string, string)>
        {
            ("Loan", Money(principal)), ("Rate", I($"{rate * 1200:0.###}% a year")), ("Term", I($"{months / 12.0:0.##} years ({months} payments)")),
            ("Monthly payment", Money(pay)), ("Total paid", Money(pay * months)), ("Total interest", Money(pay * months - principal)),
        };
        return Instant("Loan payment", ToolText.Lines(lrows), $"Monthly payment: **{Money(pay)}**\n\n" + ToolText.Table(lrows, "", "") + "\n\nFixed-rate, monthly payments; taxes, insurance and fees not included.");
    }

    static string Money(double d) => d.ToString("#,0.00", CultureInfo.InvariantCulture);
    static string I(FormattableString s) => FormattableString.Invariant(s);
}

// ==================================================================================================== BMI

public sealed partial class BmiTool : AITool
{
    public override string Key => "bmi";
    public override string Name => "BMI";
    public override string Category => "Math";
    public override string Description => "Body mass index from weight and height (kg/cm or lb/ft-in), with the WHO category.";
    public override string Example => "bmi 72 kg 178 cm";
    public override string? AsQuestion(string input) => input.Length == 0 ? null : "bmi " + input;
    public override string Busy => "Calculating…";

    [GeneratedRegex(@"\b(bmi|body\s+mass\s+index)\b", RegexOptions.IgnoreCase)] private static partial Regex Word();
    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(kg|kgs|kilos?|kilograms?|lbs?|pounds?|st|stones?)\b", RegexOptions.IgnoreCase)] private static partial Regex Weight();
    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(cm|centimet(?:er|re)s?|m|met(?:er|re)s?)\b(?!\s*(?:kg|lb))|(\d)\s*(?:'|ft|feet|foot)\s*(\d{1,2}(?:[.,]\d+)?)?\s*(?:""|in|inches)?", RegexOptions.IgnoreCase)] private static partial Regex Height();

    public override double Match(string question) => Word().IsMatch(question) && Weight().IsMatch(question) && Height().IsMatch(question) ? 0.95 : 0;

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var w = Weight().Match(question); var h = Height().Match(question.Replace(w.Value, " "));
        if (!w.Success || !h.Success) return Task.FromResult<ToolOutput?>(null);
        double kg = double.Parse(w.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        var wu = w.Groups[2].Value.ToLowerInvariant();
        if (wu.StartsWith("lb") || wu.StartsWith("pound")) kg *= 0.45359237;
        else if (wu.StartsWith("st")) kg *= 6.35029318;
        double m;
        if (h.Groups[1].Success)
        {
            m = double.Parse(h.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            if (h.Groups[2].Value.StartsWith("c", StringComparison.OrdinalIgnoreCase)) m /= 100;
        }
        else
        {
            m = (int.Parse(h.Groups[3].Value, CultureInfo.InvariantCulture) * 12 + (h.Groups[4].Success ? double.Parse(h.Groups[4].Value.Replace(',', '.'), CultureInfo.InvariantCulture) : 0)) * 0.0254;
        }
        if (m < 0.5 || m > 2.8 || kg < 2 || kg > 700) return Task.FromResult<ToolOutput?>(null);
        double bmi = kg / (m * m);
        string cat = bmi < 18.5 ? "underweight" : bmi < 25 ? "healthy weight" : bmi < 30 ? "overweight" : "obesity";
        double lo = 18.5 * m * m, hi = 24.9 * m * m;
        var text = $"BMI {bmi:0.0} ({cat}) for {kg:0.#} kg and {m * 100:0} cm. Healthy range for this height: {lo:0.#}–{hi:0.#} kg.";
        return Task.FromResult<ToolOutput?>(Instant("BMI", text, $"BMI **{bmi:0.0}** — {cat}\n\n{kg:0.#} kg, {m * 100:0} cm · healthy range for this height {lo:0.#}–{hi:0.#} kg\n\nBMI is a rough screening measure, not a diagnosis."));
    }
}

// ==================================================================================================== number bases

public sealed partial class NumberBaseTool : AITool
{
    public override string Key => "base";
    public override string Name => "Number bases";
    public override string Category => "Developer";
    public override string Description => "Converts whole numbers between decimal, hexadecimal, binary and octal (and any base 2–36).";
    public override string Example => "255 in hex";
    public override string? AsQuestion(string input) => Regex.IsMatch(input, @"^\d{1,30}$") ? input + " to hex" : Regex.IsMatch(input, @"^[01]{2,64}$") ? input + " binary to decimal" : null;
    public override string Busy => "Converting…";

    [GeneratedRegex(@"^(?:convert\s+|what\s+is\s+)?(?<v>0x[0-9a-f]+|0b[01]+|0o[0-7]+|[0-9a-f]+)\s*(?:(?:in\s+|from\s+)?(?<from>hex(?:adecimal)?|binary|bin|octal|oct|decimal|dec|base\s*\d{1,2}))?\s+(?:to|in|into|as)\s+(?<to>hex(?:adecimal)?|binary|bin|octal|oct|decimal|dec|base\s*\d{1,2})$", RegexOptions.IgnoreCase)] private static partial Regex Convert();
    [GeneratedRegex(@"^(?:what\s+is\s+)?(?<v>0x[0-9a-f]+|0b[01]+|0o[0-7]+)(?:\s+in\s+decimal)?$", RegexOptions.IgnoreCase)] private static partial Regex Prefixed();

    public override double Match(string question)
    {
        var s = ToolText.Norm(question);
        if (s.Length > 120) return 0;
        if (Convert().Match(s) is { Success: true } m && Parse(m) is not null) return 0.93;
        return Prefixed().IsMatch(s) ? 0.9 : 0;
    }

    static int BaseOf(string w) => w.ToLowerInvariant() switch
    {
        var x when x.StartsWith("hex") => 16, "binary" or "bin" => 2, "octal" or "oct" => 8, "decimal" or "dec" or "" => 10,
        var x => int.TryParse(Regex.Match(x, @"\d+").Value, out var b) && b is >= 2 and <= 36 ? b : -1,
    };

    static (BigInteger Value, int To)? Parse(Match m)
    {
        var v = m.Groups["v"].Value.ToLowerInvariant();
        int from = m.Groups["from"].Success ? BaseOf(m.Groups["from"].Value) : 10;
        if (v.StartsWith("0x")) { from = 16; v = v[2..]; }
        else if (v.StartsWith("0b")) { from = 2; v = v[2..]; }
        else if (v.StartsWith("0o")) { from = 8; v = v[2..]; }
        int to = m.Groups["to"].Success ? BaseOf(m.Groups["to"].Value) : 10;
        if (from < 0 || to < 0 || v.Length > 64) return null;
        BigInteger r = 0;
        foreach (var c in v)
        {
            int d = c is >= '0' and <= '9' ? c - '0' : c is >= 'a' and <= 'z' ? c - 'a' + 10 : 99;
            if (d >= from) return null;
            r = r * from + d;
        }
        return (r, to);
    }

    public static string ToBase(BigInteger v, int b)
    {
        if (v == 0) return "0";
        var sb = new StringBuilder();
        bool neg = v < 0; v = BigInteger.Abs(v);
        while (v > 0) { int d = (int)(v % b); sb.Insert(0, (char)(d < 10 ? '0' + d : 'A' + d - 10)); v /= b; }
        return (neg ? "-" : "") + sb;
    }

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var s = ToolText.Norm(question);
        var m = Convert().Match(s);
        if (!m.Success) m = Prefixed().Match(s);
        if (!m.Success || Parse(m) is not { } p) return Task.FromResult<ToolOutput?>(null);
        var rows = new List<(string, string)> { ("Decimal", p.Value.ToString("#,0", CultureInfo.InvariantCulture)), ("Hexadecimal", "0x" + ToBase(p.Value, 16)), ("Binary", "0b" + ToBase(p.Value, 2)), ("Octal", "0o" + ToBase(p.Value, 8)) };
        if (p.To is not (2 or 8 or 10 or 16)) rows.Insert(0, ($"Base {p.To}", ToBase(p.Value, p.To)));
        var main = ToBase(p.Value, p.To);
        return Task.FromResult<ToolOutput?>(Instant("Number bases", ToolText.Lines(rows), $"**{main}**{(p.To == 10 ? "" : $" (base {p.To})")}\n\n" + ToolText.Table(rows, "Base", "Value")));
    }
}

// ==================================================================================================== roman numerals

public sealed partial class RomanTool : AITool
{
    public override string Key => "roman";
    public override string Name => "Roman numerals";
    public override string Category => "Math";
    public override string Description => "Converts numbers to Roman numerals (1–3999) and back.";
    public override string Example => "1994 in roman numerals";
    public override string? AsQuestion(string input) => Regex.IsMatch(input, @"^\d{1,4}$") ? input + " in roman numerals" : Regex.IsMatch(input, @"^[mdclxvi]{1,15}$", RegexOptions.IgnoreCase) ? input.ToUpperInvariant() + " in numbers" : null;
    public override string Busy => "Converting…";

    [GeneratedRegex(@"\b(\d{1,4})\b.*\broman|\broman\s+numerals?\s+(?:for|of)\s+(\d{1,4})\b", RegexOptions.IgnoreCase)] private static partial Regex ToRoman();
    [GeneratedRegex(@"\b([MDCLXVI]{2,15})\b")] private static partial Regex RomanToken();

    public override double Match(string question)
    {
        if (question.Length > 120) return 0;
        if (ToRoman().Match(question) is { Success: true } m && int.TryParse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, out var n) && n is >= 1 and <= 3999) return 0.95;
        var r = RomanToken().Match(question);
        if (r.Success && FromRoman(r.Value) is not null)
        {
            var low = question.ToLowerInvariant();
            if (low.Contains("roman") || low.Contains("in numbers") || low.Contains("to number") || low.Contains("in arabic") || low.Contains("as a number") || low.Contains("what year is") || low.Contains("in decimal")) return 0.95;
            if (Regex.IsMatch(question.Trim().TrimEnd('?'), @"^(?:what\s+is\s+|what's\s+)?[MDCLXVI]{2,15}$")) return 0.8;
        }
        return 0;
    }

    public static string Roman(int n)
    {
        var map = new (int, string)[] { (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") };
        var sb = new StringBuilder();
        foreach (var (v, s) in map) while (n >= v) { sb.Append(s); n -= v; }
        return sb.ToString();
    }

    /// <summary>The value of a well-formed numeral (null for "IIII", "VX"…).</summary>
    public static int? FromRoman(string s)
    {
        int total = 0, prev = 0;
        for (int i = s.Length - 1; i >= 0; i--)
        {
            int v = s[i] switch { 'I' => 1, 'V' => 5, 'X' => 10, 'L' => 50, 'C' => 100, 'D' => 500, 'M' => 1000, _ => 0 };
            if (v == 0) return null;
            total += v < prev ? -v : v;
            prev = Math.Max(prev, v);
        }
        return total is > 0 and < 4000 && Roman(total) == s ? total : null;
    }

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        if (question.Length > 120) return Task.FromResult<ToolOutput?>(null); // "\d….*roman" is quadratic on long text
        var r = RomanToken().Match(question);
        if (r.Success && FromRoman(r.Value) is { } v && !(ToRoman().IsMatch(question) && !Regex.IsMatch(question, @"\b(in numbers|to number|as a number|in arabic|in decimal|what year)", RegexOptions.IgnoreCase) && Regex.IsMatch(question, @"\d")))
            return Task.FromResult<ToolOutput?>(Instant("Roman numerals", $"{r.Value} = {v}", $"{r.Value} =\n\n**{v}**"));
        var m = ToRoman().Match(question);
        if (m.Success && int.TryParse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, out var n) && n is >= 1 and <= 3999)
            return Task.FromResult<ToolOutput?>(Instant("Roman numerals", $"{n} = {Roman(n)}", $"{n} =\n\n**{Roman(n)}**"));
        return Task.FromResult<ToolOutput?>(null);
    }
}

// ==================================================================================================== random

public sealed partial class RandomTool : AITool
{
    public override string Key => "random";
    public override string Name => "Random & dice";
    public override string Category => "Math";
    public override string Description => "Rolls dice (2d6, d20), flips coins, picks random numbers or one item from a list — with a cryptographically secure generator.";
    public override string Example => "roll 3d6";
    public override string? AsQuestion(string input) => input.ToLowerInvariant() switch
    {
        "" => "random number between 1 and 100",
        "dice" or "die" or "a die" or "a dice" => "roll a die",
        "coin" or "a coin" or "coins" => "flip a coin",
        var x when Regex.IsMatch(x, @"^\d{0,3}d\d{1,4}") => "roll " + x,
        var x when Regex.Match(x, @"^(-?\d{1,15})\s*(?:-|to|and|,|\s)\s*(-?\d{1,15})$") is { Success: true } r => $"random number between {r.Groups[1].Value} and {r.Groups[2].Value}",
        var x when Regex.IsMatch(x, @"^\d{1,15}$") => "random number between 1 and " + x,
        var x when x.Contains(',') || x.Contains(" or ") => "pick one: " + input,
        _ => null,
    };
    public override string Busy => "Rolling…";

    [GeneratedRegex(@"\b(?:roll|throw)\s+(?:a\s+|an?\s+|one\s+|(?<n>\d{1,3})\s+)?(?:(?<n2>\d{1,3})?d(?<s>\d{1,4})|(?:six-sided\s+)?(?<dice>dice|die))(?:\s*(?<mod>[+-]\s*\d{1,4}))?|^(?<n3>\d{1,3})?d(?<s2>\d{1,4})(?:\s*(?<mod2>[+-]\s*\d{1,4}))?$", RegexOptions.IgnoreCase)] private static partial Regex Dice();
    [GeneratedRegex(@"\b(?:flip|toss)\s+(?:a\s+|(?<n>\d{1,3})\s+)?coins?\b|^heads\s+or\s+tails$|\bcoin\s+(?:flip|toss)\b", RegexOptions.IgnoreCase)] private static partial Regex Coin();
    [GeneratedRegex(@"\b(?:random|pick\s+a)\s+(?:whole\s+)?(?:number|integer)\s+(?:between|from)\s+(?<a>-?\d{1,15})\s+(?:and|to|-)\s+(?<b>-?\d{1,15})|\brandom\s+number\b(?!.*\bgenerator\b.*\b(?:how|work|works)\b)", RegexOptions.IgnoreCase)] private static partial Regex Number();
    [GeneratedRegex(@"^(?:randomly\s+)?(?:pick|choose|select)\s+(?:one|a\s+random\s+one|one\s+at\s+random|randomly)\s*(?:from|of|between|among)?\s*:?\s*(?<list>.+)$|^(?:randomly\s+)(?:pick|choose|select)\s+(?:between|from|among)\s+(?<list>.+)$", RegexOptions.IgnoreCase)] private static partial Regex Pick();

    public override double Match(string question)
    {
        var s = ToolText.Norm(question);
        if (s.Length > 300) return 0;
        if (Dice().IsMatch(s) || Coin().IsMatch(s)) return 0.95;
        if (Number().IsMatch(s) && !s.Contains("generator") && !s.Contains("how does")) return 0.9;
        if (Pick().Match(s) is { Success: true } p && Items(p.Groups["list"].Value).Count >= 2) return 0.9;
        return 0;
    }

    static List<string> Items(string list) => Regex.Split(list, @"\s*(?:,|;|\bor\b|\band\b|/)\s*").Select(x => x.Trim().Trim('"', '\'')).Where(x => x.Length > 0).ToList();

    public override Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct)
    {
        var s = ToolText.Norm(question);
        Match m;
        if ((m = Dice().Match(s)).Success)
        {
            int n = int.TryParse(m.Groups["n"].Value, out var a) ? a : int.TryParse(m.Groups["n2"].Value, out a) ? a : int.TryParse(m.Groups["n3"].Value, out a) ? a : 1;
            int sides = int.TryParse(m.Groups["s"].Value, out var b) ? b : int.TryParse(m.Groups["s2"].Value, out b) ? b : 6;
            n = Math.Clamp(n, 1, 100); sides = Math.Clamp(sides, 2, 1000);
            var modText = (m.Groups["mod"].Success ? m.Groups["mod"].Value : m.Groups["mod2"].Value).Replace(" ", "");
            int mod = int.TryParse(modText, out var md) ? md : 0;
            var rolls = Enumerable.Range(0, n).Select(_ => RandomNumberGenerator.GetInt32(1, sides + 1)).ToList();
            int total = rolls.Sum() + mod;
            var label = $"{n}d{sides}{(mod != 0 ? modText : "")}";
            var detail = n > 1 || mod != 0 ? $" ({string.Join(" + ", rolls)}{(mod != 0 ? " " + (mod > 0 ? "+ " : "− ") + Math.Abs(mod) : "")})" : "";
            return Task.FromResult<ToolOutput?>(Instant("Dice", $"Rolled {label}: {total}{detail}", $"🎲 {label}\n\n**{total}**{detail}"));
        }
        if ((m = Coin().Match(s)).Success)
        {
            int n = Math.Clamp(int.TryParse(m.Groups["n"].Value, out var a) ? a : 1, 1, 100);
            var flips = Enumerable.Range(0, n).Select(_ => RandomNumberGenerator.GetInt32(2) == 0 ? "Heads" : "Tails").ToList();
            var md = n == 1 ? $"**{flips[0]}**" : $"**{flips.Count(f => f == "Heads")} heads, {flips.Count(f => f == "Tails")} tails**\n\n{string.Join(", ", flips)}";
            return Task.FromResult<ToolOutput?>(Instant("Coin", string.Join(", ", flips), md));
        }
        if ((m = Pick().Match(s)).Success && Items(Pick().Match(question.Trim().TrimEnd('?', '.')).Groups["list"].Value) is { Count: >= 2 } items)
        {
            var choice = items[RandomNumberGenerator.GetInt32(items.Count)];
            return Task.FromResult<ToolOutput?>(Instant("Random pick", $"Picked: {choice} (from {string.Join(", ", items)})", $"**{choice}**\n\n(picked at random from {items.Count})"));
        }
        if ((m = Number().Match(s)).Success)
        {
            long lo = 1, hi = 100;
            if (m.Groups["a"].Success) { lo = long.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture); hi = long.Parse(m.Groups["b"].Value, CultureInfo.InvariantCulture); }
            if (lo > hi) (lo, hi) = (hi, lo);
            var r = lo + (long)(RandomUInt64() % (ulong)(hi - lo + 1));
            return Task.FromResult<ToolOutput?>(Instant("Random number", $"Random number between {lo} and {hi}: {r}", $"**{r}**\n\n(between {lo:#,0} and {hi:#,0})"));
        }
        return Task.FromResult<ToolOutput?>(null);
    }

    static ulong RandomUInt64() { Span<byte> b = stackalloc byte[8]; RandomNumberGenerator.Fill(b); return BitConverter.ToUInt64(b); }
}
