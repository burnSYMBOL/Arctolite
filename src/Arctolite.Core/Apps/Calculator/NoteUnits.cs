namespace Arctolite.Core.Apps.Calculator;

/// <summary>What a unit measures: powers of length, mass, time, temperature, data, angle and money.</summary>
public readonly record struct Dims(int L = 0, int M = 0, int T = 0, int K = 0, int B = 0, int A = 0, int C = 0)
{
    public static Dims operator +(Dims a, Dims b) => new(a.L + b.L, a.M + b.M, a.T + b.T, a.K + b.K, a.B + b.B, a.A + b.A, a.C + b.C);
    public static Dims operator *(Dims a, int n) => new(a.L * n, a.M * n, a.T * n, a.K * n, a.B * n, a.A * n, a.C * n);
    public bool None => this == default;
}

/// <summary>A unit the notepad knows. <see cref="Factor"/> is its size in the SI unit of its <see cref="Dims"/> (money: worked out from the rates).</summary>
public sealed record NoteUnit(string Category, string Id, string Symbol, decimal Factor, decimal Offset, Dims Dims)
{
    /// <summary>"km/h" is km · h⁻¹: what it falls apart into when multiplied, and how many of that it is.</summary>
    public (NoteUnit Unit, int Exp)[]? Parts { get; init; }
    public decimal PartsScale { get; init; } = 1;
    public bool IsCurrency => Category == "currency";
}

/// <summary>The names people write for units, and which unit each means.</summary>
public static class NoteUnits
{
    static readonly Dictionary<string, NoteUnit> ById = new(), Exact = new(StringComparer.Ordinal), Loose = new(StringComparer.OrdinalIgnoreCase), Money = new(StringComparer.Ordinal);
    /// <summary>The most words one name has ("miles per hour").</summary>
    public const int MaxWords = 4;

    static Dims Of(string category) => category switch
    {
        "length" => new(1), "area" => new(2), "volume" => new(3), "mass" => new(M: 1), "temperature" => new(K: 1), "speed" => new(1, T: -1), "time" => new(T: 1), "data" => new(B: 1),
        "energy" => new(2, 1, -2), "pressure" => new(-1, 1, -2), "power" => new(2, 1, -3), "fuel" => new(-2), "angle" => new(A: 1), "datarate" => new(B: 1, T: -1), "frequency" => new(T: -1), "force" => new(1, 1, -2), _ => default,
    };
    static decimal Scale(string category) => category switch { "volume" => 0.001m, "fuel" => 1000000m, _ => 1 };

    static NoteUnits()
    {
        foreach (var c in UnitsPlus.All)
            foreach (var u in c.Units)
            {
                bool per = c.Id == "fuel" && UnitsPlus.PerDistance(u);
                var n = new NoteUnit(c.Id, u.Id, u.Symbol, per ? 0.00000001m : u.Factor * Scale(c.Id), u.Offset, per ? new(2) : Of(c.Id)); ById[c.Id + ":" + u.Id] = n;
                Exact.TryAdd(u.Symbol, n);
                // "Meters" → meters, meter, metres, metre; "Gallons (UK)" keeps only its own aliases below.
                if (u.Name.Contains('(')) continue; var name = u.Name.ToLowerInvariant();
                foreach (var s in new[] { name, name.EndsWith('s') ? name[..^1] : name }) { Loose.TryAdd(s, n); if (s.Contains("meter")) Loose.TryAdd(s.Replace("meter", "metre"), n); if (s.Contains("liter")) Loose.TryAdd(s.Replace("liter", "litre"), n); }
            }
        void A(string id, string names) { var u = ById[id]; foreach (var n in names.Split(',', StringSplitOptions.TrimEntries)) if (n.Any(char.IsUpper)) Exact[n] = u; else { Exact[n] = u; Loose[n] = u; } }
        A("length:um", "um,µm,μm,micron,microns"); A("length:in", "inch,inches"); A("length:ft", "foot,feet"); A("length:mi", "mile,miles"); A("length:nmi", "nautical mile,nautical miles");
        foreach (var (a, l) in new[] { ("m2", "m"), ("mm2", "mm"), ("cm2", "cm"), ("km2", "km"), ("in2", "in"), ("ft2", "ft"), ("yd2", "yd"), ("mi2", "mi") }) A("area:" + a, $"{a},{l}²,sq {l},sq{l},{l}^2");
        A("area:ft2", "square foot,square feet,sqft"); A("area:in2", "square inch,square inches"); A("area:ha", "hectare,hectares"); A("area:ac", "acre,acres");
        A("volume:l", "l,L,ltr"); A("volume:ml", "ml,cc"); A("volume:m3", "m3,cbm"); A("volume:cm3", "cm3,ccm"); A("volume:tsp", "teaspoon,teaspoons"); A("volume:tbsp", "tablespoon,tablespoons"); A("volume:floz", "fl oz,floz,fluid ounce,fluid ounces"); A("volume:cup", "cups,cup");
        A("volume:pt", "pint,pints"); A("volume:qt", "quart,quarts"); A("volume:gal", "gallon,gallons,us gallons"); A("volume:galuk", "gal uk,uk gallon,uk gallons,imperial gallons"); A("volume:in3", "in3,cubic inch,cubic inches"); A("volume:ft3", "ft3,cu ft,cubic foot,cubic feet");
        A("mass:kg", "kilo,kilos,kgs"); A("mass:t", "metric ton,metric tons,tonne,tonnes"); A("mass:lb", "lbs,pound,pounds"); A("mass:oz", "ounce,ounces"); A("mass:st", "stone,stones"); A("mass:ton", "ton,tons,short ton,short tons"); A("mass:ct", "carat,carats");
        A("temperature:c", "°C,° C,degrees celsius,degrees c,celsius,centigrade,C"); A("temperature:f", "°F,° F,degrees fahrenheit,degrees f,fahrenheit,F"); A("temperature:k", "K,kelvins"); A("temperature:r", "°R");
        A("speed:ms", "m/s,mps,meter per second,metre per second"); A("speed:kmh", "km/h,kmh,kph,kilometer per hour,kilometre per hour"); A("speed:mph", "mph,mi/h,mile per hour"); A("speed:kn", "kn,knot,knots,kt,kts"); A("speed:fts", "ft/s,fps,foot per second");
        A("time:s", "sec,secs,second,seconds"); A("time:us", "us,µs,μs"); A("time:ms", "ms,msec"); A("time:min", "min,mins,minute,minutes"); A("time:h", "h,hr,hrs,hour,hours"); A("time:d", "day,days"); A("time:wk", "week,weeks,wks"); A("time:mo", "month,months,mos"); A("time:yr", "year,years,yrs");
        A("data:B", "B"); A("data:kB", "KB,kb"); A("data:MB", "mb"); A("data:GB", "gb"); A("data:TB", "tb"); A("data:PB", "pb");
        A("energy:kj", "kj"); A("energy:wh", "wh"); A("energy:kwh", "kwh"); A("energy:cal", "calorie,calories"); A("energy:kcal", "kilocalorie,food calories"); A("energy:btu", "btu,btus"); A("energy:ftlb", "ft lb,foot pound");
        A("pressure:pa", "pa"); A("pressure:kpa", "kpa"); A("pressure:bar", "bars"); A("pressure:atm", "atmosphere"); A("pressure:mmhg", "mmhg"); A("pressure:inhg", "inhg");
        A("power:w", "w"); A("power:kw", "kw"); A("power:hp", "horsepower,bhp"); A("power:ps", "ps"); A("power:btuh", "btu/h"); A("power:kcalh", "kcal/h");
        A("fuel:kml", "km/l,kmpl"); A("fuel:l100km", "L/100km,l/100km,l/100 km,liters per 100 km,litres per 100 km"); A("fuel:mpg", "mpg"); A("fuel:mpguk", "mpg uk,uk mpg");
        A("angle:deg", "deg,degs,degree,degrees"); A("angle:rad", "rads"); A("angle:grad", "grad,grads"); A("angle:turn", "revolution,revolutions");
        A("datarate:bps", "bps,bit/s"); A("datarate:kbps", "kbps,kbit/s"); A("datarate:mbps", "mbps,mbit/s"); A("datarate:gbps", "gbps,gbit/s"); A("datarate:Bs", "B/s"); A("datarate:kBs", "kB/s,KB/s"); A("datarate:MBs", "MB/s"); A("datarate:GBs", "GB/s");
        A("frequency:hz", "hz"); A("frequency:khz", "khz"); A("frequency:mhz", "mhz"); A("frequency:ghz", "ghz");
        Exact["m"] = ById["length:m"]; Exact["M"] = ById["length:m"]; Exact.Remove("M"); // 3M is three million
        void P(string id, decimal scale, params (string Id, int Exp)[] parts) => ById[id] = ById[id] with { Parts = parts.Select(p => (ById[p.Id], p.Exp)).ToArray(), PartsScale = scale };
        P("area:m2", 1, ("length:m", 2)); P("area:mm2", 1, ("length:mm", 2)); P("area:cm2", 1, ("length:cm", 2)); P("area:km2", 1, ("length:km", 2)); P("area:in2", 1, ("length:in", 2)); P("area:ft2", 1, ("length:ft", 2)); P("area:yd2", 1, ("length:yd", 2)); P("area:mi2", 1, ("length:mi", 2));
        P("volume:m3", 1, ("length:m", 3)); P("volume:cm3", 1, ("length:cm", 3)); P("volume:in3", 1, ("length:in", 3)); P("volume:ft3", 1, ("length:ft", 3));
        P("speed:ms", 1, ("length:m", 1), ("time:s", -1)); P("speed:kmh", 1, ("length:km", 1), ("time:h", -1)); P("speed:mph", 1, ("length:mi", 1), ("time:h", -1)); P("speed:kn", 1, ("length:nmi", 1), ("time:h", -1)); P("speed:fts", 1, ("length:ft", 1), ("time:s", -1));
        P("fuel:kml", 1, ("length:km", 1), ("volume:l", -1)); P("fuel:l100km", 0.01m, ("volume:l", 1), ("length:km", -1)); P("fuel:mpg", 1, ("length:mi", 1), ("volume:gal", -1)); P("fuel:mpguk", 1, ("length:mi", 1), ("volume:galuk", -1));
        P("datarate:Bs", 1, ("data:B", 1), ("time:s", -1)); P("datarate:kBs", 1, ("data:kB", 1), ("time:s", -1)); P("datarate:MBs", 1, ("data:MB", 1), ("time:s", -1)); P("datarate:GBs", 1, ("data:GB", 1), ("time:s", -1)); P("datarate:MiBs", 1, ("data:MiB", 1), ("time:s", -1));
        P("datarate:bps", 1, ("data:bit", 1), ("time:s", -1)); P("datarate:kbps", 1000, ("data:bit", 1), ("time:s", -1)); P("datarate:mbps", 1000000, ("data:bit", 1), ("time:s", -1)); P("datarate:gbps", 1000000000, ("data:bit", 1), ("time:s", -1));
        // (Records were replaced by copies that know their parts: point the names at those.)
        foreach (var d in new[] { Exact, Loose }) foreach (var k in d.Keys.ToList()) d[k] = ById[d[k].Category + ":" + d[k].Id];
        foreach (var (s, c) in new[] { ("$", "USD"), ("US$", "USD"), ("€", "EUR"), ("£", "GBP"), ("¥", "JPY"), ("₹", "INR"), ("₩", "KRW"), ("₽", "RUB"), ("₺", "TRY"), ("₪", "ILS"), ("₫", "VND"), ("฿", "THB"), ("₴", "UAH"), ("C$", "CAD"), ("CA$", "CAD"), ("A$", "AUD"), ("AU$", "AUD"), ("NZ$", "NZD"), ("HK$", "HKD"), ("S$", "SGD"), ("R$", "BRL"), ("MX$", "MXN"), ("zł", "PLN"), ("Kč", "CZK"),
            ("dollar", "USD"), ("dollars", "USD"), ("bucks", "USD"), ("euro", "EUR"), ("euros", "EUR"), ("yen", "JPY"), ("yuan", "CNY"), ("rupees", "INR"), ("rupee", "INR"), ("franken", "CHF"), ("swiss francs", "CHF"), ("british pounds", "GBP"), ("pounds sterling", "GBP"), ("sterling", "GBP"), ("canadian dollars", "CAD"), ("australian dollars", "AUD"), ("pesos", "MXN"), ("won", "KRW"), ("zloty", "PLN") }) Money[s] = Currency(c);
    }

    static readonly Dictionary<string, NoteUnit> Codes = new();
    /// <summary>A currency by its code.</summary>
    public static NoteUnit Currency(string code) { lock (Codes) return Codes.TryGetValue(code, out var u) ? u : Codes[code] = new("currency", code, code, 1, 0, new(C: 1)); }
    static readonly HashSet<string> LowerCodes = ["usd", "eur", "gbp", "jpy", "cny", "cad", "aud", "chf", "inr", "mxn", "brl", "krw", "sek", "nok", "dkk", "pln", "nzd", "sgd", "hkd", "zar", "czk", "huf", "ils", "thb"];
    public static NoteUnit Get(string category, string id) => ById[category + ":" + id];
    public static IEnumerable<NoteUnit> Every => ById.Values;

    /// <summary>What a name means as a unit, or null. Capitals count where they matter (mW and MW, MB and Mb); otherwise they don't.</summary>
    /// <param name="known">Currency codes the rates have, besides the well-known ones.</param>
    public static NoteUnit? Find(string name, Func<string, bool>? known = null)
    {
        if (Exact.TryGetValue(name, out var u) || Money.TryGetValue(name, out u)) return u;
        if (name.Length == 3 && name.All(char.IsAsciiLetter)) { var up = name.ToUpperInvariant(); if (name == up ? CurrencyRates.Name(up) != up || known?.Invoke(up) == true : LowerCodes.Contains(name)) return Currency(up); }
        if (name.Length > 1 && Loose.TryGetValue(name, out u)) return u;
        return name.Length > 1 && Money.TryGetValue(name.ToLowerInvariant(), out u) ? u : null;
    }

    /// <summary>The sign put before an amount ("€"), or null: then the code goes after it.</summary>
    public static string? Sign(string code) => code switch { "USD" => "$", "EUR" => "€", "GBP" => "£", "JPY" => "¥", "INR" => "₹", "KRW" => "₩", "ILS" => "₪", "VND" => "₫", "THB" => "฿", "TRY" => "₺", "UAH" => "₴", "CAD" => "C$", "AUD" => "A$", "NZD" => "NZ$", "HKD" => "HK$", "SGD" => "S$", "BRL" => "R$", "MXN" => "MX$", _ => null };
}
