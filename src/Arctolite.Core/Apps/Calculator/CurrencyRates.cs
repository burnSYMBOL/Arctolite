using System.Text.Json;

namespace Arctolite.Core.Apps.Calculator;

/// <summary>
/// Exchange rates against the US dollar, as published once a day by open.er-api.com (free, no key). The calculator
/// keeps the last download for 24 hours and works offline with it after that, saying how old it is.
/// </summary>
public sealed class CurrencyRates
{
    public const string Url = "https://open.er-api.com/v6/latest/USD";
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    /// <summary>Units of each currency per US dollar ("EUR" → 0.92).</summary>
    public IReadOnlyDictionary<string, decimal> Rates { get; }
    /// <summary>When the publisher last updated the rates.</summary>
    public DateTimeOffset Updated { get; }

    public CurrencyRates(IReadOnlyDictionary<string, decimal> rates, DateTimeOffset updated) { Rates = rates; Updated = updated; }

    /// <summary>Reads the service's JSON (null when it's not a successful, usable answer).</summary>
    public static CurrencyRates? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("result", out var result) && result.GetString() != "success") return null;
            if (!root.TryGetProperty("rates", out var rates) || rates.ValueKind != JsonValueKind.Object) return null;
            var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in rates.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetDecimal(out var r) && r > 0) map[p.Name.ToUpperInvariant()] = r;
            if (map.Count == 0) return null;
            map["USD"] = 1;
            var updated = root.TryGetProperty("time_last_update_unix", out var t) && t.TryGetInt64(out var unix)
                ? DateTimeOffset.FromUnixTimeSeconds(unix) : DateTimeOffset.UtcNow;
            return new CurrencyRates(map, updated);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>True when rates downloaded at <paramref name="fetched"/> should be downloaded again.</summary>
    public static bool IsStale(DateTimeOffset fetched, DateTimeOffset now) => now - fetched >= MaxAge || fetched > now + TimeSpan.FromMinutes(5);

    public bool Has(string code) => Rates.ContainsKey(code);

    /// <summary>Converts an amount between two currencies (through the dollar).</summary>
    public CalcValue Convert(CalcValue amount, string from, string to)
    {
        if (!Rates.TryGetValue(from, out var f) || !Rates.TryGetValue(to, out var t)) throw new CalcException("Unknown currency");
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return amount;
        return amount / CalcValue.Exact(f) * CalcValue.Exact(t);
    }

    /// <summary>The currencies in a sensible order: the well-known ones first, then the rest A–Z.</summary>
    public IReadOnlyList<string> Codes =>
        Popular.Where(Rates.ContainsKey).Concat(Rates.Keys.Where(k => !Popular.Contains(k)).OrderBy(k => k, StringComparer.Ordinal)).ToList();

    static readonly string[] Popular = { "USD", "EUR", "GBP", "JPY", "CNY", "CAD", "AUD", "CHF", "INR", "MXN", "BRL", "KRW", "SEK", "NOK", "DKK", "PLN", "NZD", "SGD", "HKD", "ZAR", "TRY" };

    /// <summary>English names for common currency codes (others show just the code).</summary>
    public static string Name(string code) => Names.TryGetValue(code, out var n) ? n : code;

    static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["USD"] = "US Dollar", ["EUR"] = "Euro", ["GBP"] = "British Pound", ["JPY"] = "Japanese Yen", ["CNY"] = "Chinese Yuan",
        ["CAD"] = "Canadian Dollar", ["AUD"] = "Australian Dollar", ["CHF"] = "Swiss Franc", ["INR"] = "Indian Rupee",
        ["MXN"] = "Mexican Peso", ["BRL"] = "Brazilian Real", ["KRW"] = "South Korean Won", ["SEK"] = "Swedish Krona",
        ["NOK"] = "Norwegian Krone", ["DKK"] = "Danish Krone", ["PLN"] = "Polish Złoty", ["NZD"] = "New Zealand Dollar",
        ["SGD"] = "Singapore Dollar", ["HKD"] = "Hong Kong Dollar", ["ZAR"] = "South African Rand", ["TRY"] = "Turkish Lira",
        ["RUB"] = "Russian Ruble", ["AED"] = "UAE Dirham", ["SAR"] = "Saudi Riyal", ["THB"] = "Thai Baht", ["IDR"] = "Indonesian Rupiah",
        ["MYR"] = "Malaysian Ringgit", ["PHP"] = "Philippine Peso", ["VND"] = "Vietnamese Dong", ["CZK"] = "Czech Koruna",
        ["HUF"] = "Hungarian Forint", ["ILS"] = "Israeli Shekel", ["ARS"] = "Argentine Peso", ["CLP"] = "Chilean Peso",
        ["COP"] = "Colombian Peso", ["EGP"] = "Egyptian Pound", ["NGN"] = "Nigerian Naira", ["PKR"] = "Pakistani Rupee",
        ["TWD"] = "New Taiwan Dollar", ["UAH"] = "Ukrainian Hryvnia", ["RON"] = "Romanian Leu", ["ISK"] = "Icelandic Króna",
        ["KES"] = "Kenyan Shilling", ["MAD"] = "Moroccan Dirham", ["PEN"] = "Peruvian Sol", ["QAR"] = "Qatari Riyal",
        ["KWD"] = "Kuwaiti Dinar", ["BGN"] = "Bulgarian Lev", ["BDT"] = "Bangladeshi Taka",
    };
}
