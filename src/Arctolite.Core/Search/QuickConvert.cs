using System.Globalization;
using System.Text.RegularExpressions;

namespace Arctolite.Core.Search;

/// <summary>A converted amount, ready to show ("5 km = 3.107 miles").</summary>
public sealed record Conversion(double Amount, string FromUnit, double Result, string ToUnit, string Category)
{
    public string Text(CultureInfo? c = null) => $"{MathExpression.Format(Amount, c)} {FromUnit} = {MathExpression.Format(Math.Round(Result, Math.Abs(Result) < 1 ? 6 : 4), c)} {ToUnit}";
    public string ResultText(CultureInfo? c = null) => $"{MathExpression.Format(Math.Round(Result, Math.Abs(Result) < 1 ? 6 : 4), c)} {ToUnit}";
}

/// <summary>
/// Unit conversions typed into search: "5 km in miles", "72 f to c", "3.5 gb in mb", "60 mph to km/h", "2 cups to ml".
/// Length, mass, temperature, volume, speed and data size. Units are matched by their common names and symbols.
/// </summary>
public static partial class UnitConverter
{
    sealed record Unit(string Category, string Display, double Factor, double Offset = 0);

    // Factor converts to the category's base unit (m, kg, K-like via offset, L, m/s, byte).
    // In registration order: a case-insensitive match takes the first one ("mb" = megabytes, "Mb" exactly = megabits).
    static readonly List<(string Name, Unit Unit)> Units = new();

    static void Add(string cat, string display, double factor, params string[] names) => Add(cat, display, factor, 0, names);
    static void Add(string cat, string display, double factor, double offset, params string[] names)
    {
        var u = new Unit(cat, display, factor, offset);
        foreach (var n in names.Prepend(display)) Units.Add((n, u));
    }

    static UnitConverter()
    {
        // Length (metres)
        Add("Length", "mm", 0.001, "millimeter", "millimeters", "millimetre", "millimetres");
        Add("Length", "cm", 0.01, "centimeter", "centimeters", "centimetre", "centimetres");
        Add("Length", "m", 1, "meter", "meters", "metre", "metres");
        Add("Length", "km", 1000, "kilometer", "kilometers", "kilometre", "kilometres", "kms");
        Add("Length", "in", 0.0254, "inch", "inches", "\"");
        Add("Length", "ft", 0.3048, "foot", "feet", "'");
        Add("Length", "yd", 0.9144, "yard", "yards");
        Add("Length", "miles", 1609.344, "mi", "mile");
        Add("Length", "nmi", 1852, "nautical mile", "nautical miles");
        // Mass (kilograms)
        Add("Mass", "mg", 1e-6, "milligram", "milligrams");
        Add("Mass", "g", 0.001, "gram", "grams", "gr");
        Add("Mass", "kg", 1, "kilogram", "kilograms", "kilo", "kilos", "kgs");
        Add("Mass", "t", 1000, "tonne", "tonnes", "metric ton", "metric tons");
        Add("Mass", "oz", 0.028349523125, "ounce", "ounces");
        Add("Mass", "lb", 0.45359237, "lbs", "pound", "pounds");
        Add("Mass", "st", 6.35029318, "stone", "stones");
        // Temperature (Kelvin; value = (x + offset) * factor)
        Add("Temperature", "°C", 1, 273.15, "c", "celsius", "centigrade", "degc", "deg c", "°c");
        Add("Temperature", "°F", 5.0 / 9, 459.67, "f", "fahrenheit", "degf", "deg f", "°f");
        Add("Temperature", "K", 1, 0, "k", "kelvin", "kelvins");
        // Volume (litres)
        Add("Volume", "ml", 0.001, "milliliter", "milliliters", "millilitre", "millilitres");
        Add("Volume", "cl", 0.01, "centiliter", "centiliters", "centilitre", "centilitres");
        Add("Volume", "l", 1, "liter", "liters", "litre", "litres");
        Add("Volume", "m³", 1000, "m3", "cubic meter", "cubic meters", "cubic metre", "cubic metres");
        Add("Volume", "tsp", 0.00492892159375, "teaspoon", "teaspoons");
        Add("Volume", "tbsp", 0.01478676478125, "tablespoon", "tablespoons");
        Add("Volume", "fl oz", 0.0295735295625, "floz", "fluid ounce", "fluid ounces");
        Add("Volume", "cups", 0.2365882365, "cup");
        Add("Volume", "pt", 0.473176473, "pint", "pints");
        Add("Volume", "qt", 0.946352946, "quart", "quarts");
        Add("Volume", "gal", 3.785411784, "gallon", "gallons", "us gal");
        Add("Volume", "imp gal", 4.54609, "imperial gallon", "imperial gallons", "uk gallon", "uk gallons");
        // Speed (m/s)
        Add("Speed", "m/s", 1, "mps", "meters per second", "metres per second");
        Add("Speed", "km/h", 1 / 3.6, "kmh", "kph", "kmph", "kilometers per hour", "kilometres per hour");
        Add("Speed", "mph", 0.44704, "miles per hour", "mi/h");
        Add("Speed", "knots", 0.514444444, "kn", "kt", "knot");
        Add("Speed", "ft/s", 0.3048, "fps", "feet per second");
        // Data size (bytes; KB/MB/GB are decimal like Windows Explorer shows... binary KiB/MiB/GiB too)
        Add("Data", "bit", 0.125, "bits", "b");
        Add("Data", "B", 1, "byte", "bytes");
        Add("Data", "KB", 1e3, "kilobyte", "kilobytes", "kb");
        Add("Data", "MB", 1e6, "megabyte", "megabytes", "mb");
        Add("Data", "GB", 1e9, "gigabyte", "gigabytes", "gb");
        Add("Data", "TB", 1e12, "terabyte", "terabytes", "tb");
        Add("Data", "PB", 1e15, "petabyte", "petabytes", "pb");
        Add("Data", "KiB", 1024, "kibibyte", "kibibytes", "kib");
        Add("Data", "MiB", 1048576, "mebibyte", "mebibytes", "mib");
        Add("Data", "GiB", 1073741824, "gibibyte", "gibibytes", "gib");
        Add("Data", "TiB", 1099511627776, "tebibyte", "tebibytes", "tib");
        Add("Data", "Kb", 125, "kilobit", "kilobits", "kbit");
        Add("Data", "Mb", 125000, "megabit", "megabits", "mbit");
        Add("Data", "Gb", 1.25e8, "gigabit", "gigabits", "gbit");
    }

    [GeneratedRegex(@"^\s*(?<n>[-+]?\d[\d,_]*(?:\.\d+)?|[-+]?\.\d+)\s*(?<from>[a-zA-Z°'""/³ .]+?)\s+(?:to|in|into|as|=|->|→)\s+(?<to>[a-zA-Z°'""/³ .]+?)\s*\??\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Query();

    /// <summary>Parses "amount unit to unit". Case matters only where it must (Mb megabit vs MB megabyte).</summary>
    public static bool TryConvert(string text, out Conversion result)
    {
        result = null!;
        var m = Query().Match(text ?? "");
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups["n"].Value.Replace(",", "").Replace("_", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount)) return false;
        var from = Find(m.Groups["from"].Value);
        var to = Find(m.Groups["to"].Value);
        if (from is null || to is null || from.Category != to.Category) return false;
        double baseValue = (amount + from.Offset) * from.Factor;
        double value = baseValue / to.Factor - to.Offset;
        result = new Conversion(amount, from.Display, value, to.Display, from.Category);
        return true;
    }

    static Unit? Find(string raw)
    {
        var s = raw.Trim().TrimEnd('.').Trim();
        if (s.StartsWith("degrees ", StringComparison.OrdinalIgnoreCase)) s = s[8..];
        if (s.StartsWith("deg ", StringComparison.OrdinalIgnoreCase)) s = s[4..];
        if (s.Length == 0) return null;
        foreach (var (n, u) in Units) if (string.Equals(n, s, StringComparison.Ordinal)) return u;
        foreach (var (n, u) in Units) if (string.Equals(n, s, StringComparison.OrdinalIgnoreCase)) return u;
        if (s.StartsWith('°')) foreach (var (n, u) in Units) if (u.Category == "Temperature" && string.Equals(n, s[1..], StringComparison.OrdinalIgnoreCase)) return u;
        return null;
    }
}

/// <summary>
/// Currency questions typed into search: "100 usd to eur", "€50 in gbp", "20 dollars in yen". Rates are passed in
/// (per 1 USD, as open.er-api.com returns them), so this stays testable and offline.
/// </summary>
public static partial class CurrencyConverter
{
    static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["$"] = "USD", ["dollar"] = "USD", ["dollars"] = "USD", ["us dollars"] = "USD", ["bucks"] = "USD",
        ["€"] = "EUR", ["euro"] = "EUR", ["euros"] = "EUR",
        ["£"] = "GBP", ["pound sterling"] = "GBP", ["pounds sterling"] = "GBP", ["quid"] = "GBP", ["sterling"] = "GBP",
        ["¥"] = "JPY", ["yen"] = "JPY",
        ["yuan"] = "CNY", ["rmb"] = "CNY", ["renminbi"] = "CNY",
        ["₹"] = "INR", ["rupee"] = "INR", ["rupees"] = "INR",
        ["₩"] = "KRW", ["won"] = "KRW",
        ["₽"] = "RUB", ["ruble"] = "RUB", ["rubles"] = "RUB", ["rouble"] = "RUB", ["roubles"] = "RUB",
        ["₺"] = "TRY", ["lira"] = "TRY",
        ["franc"] = "CHF", ["francs"] = "CHF", ["swiss francs"] = "CHF",
        ["peso"] = "MXN", ["pesos"] = "MXN",
        ["real"] = "BRL", ["reais"] = "BRL",
        ["krona"] = "SEK", ["kronor"] = "SEK", ["krone"] = "NOK", ["kroner"] = "NOK",
        ["zloty"] = "PLN", ["rand"] = "ZAR", ["bitcoin"] = "BTC",
        ["canadian dollars"] = "CAD", ["australian dollars"] = "AUD", ["hong kong dollars"] = "HKD", ["singapore dollars"] = "SGD", ["new zealand dollars"] = "NZD",
    };

    [GeneratedRegex(@"^\s*(?<pre>[$€£¥₹₩₽₺])?\s*(?<n>\d[\d,_]*(?:\.\d+)?|\.\d+)\s*(?<from>[a-zA-Z$€£¥₹₩₽₺ ]*?)\s+(?:to|in|into|as|=|->|→)\s+(?<to>[a-zA-Z$€£¥₹₩₽₺ ]+?)\s*\??\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Query();

    /// <summary>Recognises the shape of a currency question (without rates), so it can be answered once rates load.</summary>
    public static bool TryParse(string text, out double amount, out string from, out string to)
    {
        amount = 0; from = to = "";
        var m = Query().Match(text ?? "");
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups["n"].Value.Replace(",", "").Replace("_", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out amount)) return false;
        var f = m.Groups["pre"].Success && m.Groups["pre"].Value.Length > 0 ? m.Groups["pre"].Value : m.Groups["from"].Value;
        if (m.Groups["pre"].Value.Length > 0 && m.Groups["from"].Value.Trim().Length > 0) f = m.Groups["from"].Value; // "$5 cad to usd"
        var a = Code(f);
        var b = Code(m.Groups["to"].Value);
        if (a is null || b is null || a == b) return false;
        from = a; to = b;
        return true;
    }

    static string? Code(string raw)
    {
        var s = raw.Trim();
        if (s.Length == 0) return null;
        if (Names.TryGetValue(s, out var c)) return c;
        if (s.Length == 3 && s.All(char.IsLetter)) return s.ToUpperInvariant();
        return null;
    }

    /// <summary>Converts with rates given per 1 unit of the base currency. False when either code isn't in the table.</summary>
    public static bool TryConvert(IReadOnlyDictionary<string, double> ratesPerBase, double amount, string from, string to, out double result)
    {
        result = 0;
        if (!ratesPerBase.TryGetValue(from, out var rf) || !ratesPerBase.TryGetValue(to, out var rt) || rf <= 0 || rt <= 0) return false;
        result = amount / rf * rt;
        return true;
    }
}
