namespace Arctolite.Core.Apps.Calculator;

/// <summary>
/// One unit: how many of the category's base unit it is. Temperatures also shift: base (kelvin) = (value + Offset) × Factor.
/// </summary>
public sealed record Unit(string Id, string Name, string Symbol, decimal Factor, decimal Offset = 0)
{
    public decimal ToBase(decimal v) => (v + Offset) * Factor;
    public decimal FromBase(decimal b) => b / Factor - Offset;
}

/// <summary>A kind of measurement (length, mass …) and its units, the first being the base.</summary>
public sealed record UnitCategory(string Id, string Name, IReadOnlyList<Unit> Units, string DefaultFrom, string DefaultTo)
{
    public Unit? Find(string? id) => Units.FirstOrDefault(u => u.Id == id);
}

/// <summary>Every unit conversion the calculator offers (currency is separate: see <see cref="CurrencyRates"/>).</summary>
public static class Units
{
    static Unit U(string id, string name, string symbol, decimal factor, decimal offset = 0) => new(id, name, symbol, factor, offset);

    public static readonly IReadOnlyList<UnitCategory> Categories = new UnitCategory[]
    {
        new("length", "Length", new[]
        {
            U("m", "Meters", "m", 1), U("mm", "Millimeters", "mm", 0.001m), U("cm", "Centimeters", "cm", 0.01m),
            U("km", "Kilometers", "km", 1000), U("um", "Micrometers", "µm", 0.000001m), U("in", "Inches", "in", 0.0254m),
            U("ft", "Feet", "ft", 0.3048m), U("yd", "Yards", "yd", 0.9144m), U("mi", "Miles", "mi", 1609.344m),
            U("nmi", "Nautical miles", "nmi", 1852),
        }, "km", "mi"),
        new("area", "Area", new[]
        {
            U("m2", "Square meters", "m²", 1), U("mm2", "Square millimeters", "mm²", 0.000001m), U("cm2", "Square centimeters", "cm²", 0.0001m),
            U("km2", "Square kilometers", "km²", 1000000), U("ha", "Hectares", "ha", 10000), U("in2", "Square inches", "in²", 0.00064516m),
            U("ft2", "Square feet", "ft²", 0.09290304m), U("yd2", "Square yards", "yd²", 0.83612736m), U("ac", "Acres", "ac", 4046.8564224m),
            U("mi2", "Square miles", "mi²", 2589988.110336m),
        }, "m2", "ft2"),
        new("volume", "Volume", new[]
        {
            U("l", "Liters", "L", 1), U("ml", "Milliliters", "mL", 0.001m), U("m3", "Cubic meters", "m³", 1000),
            U("cm3", "Cubic centimeters", "cm³", 0.001m), U("tsp", "Teaspoons (US)", "tsp", 0.00492892159375m),
            U("tbsp", "Tablespoons (US)", "tbsp", 0.01478676478125m), U("floz", "Fluid ounces (US)", "fl oz", 0.0295735295625m),
            U("cup", "Cups (US)", "cup", 0.2365882365m), U("pt", "Pints (US)", "pt", 0.473176473m), U("qt", "Quarts (US)", "qt", 0.946352946m),
            U("gal", "Gallons (US)", "gal", 3.785411784m), U("galuk", "Gallons (UK)", "gal UK", 4.54609m),
            U("in3", "Cubic inches", "in³", 0.016387064m), U("ft3", "Cubic feet", "ft³", 28.316846592m),
        }, "l", "gal"),
        new("mass", "Mass", new[]
        {
            U("kg", "Kilograms", "kg", 1), U("mg", "Milligrams", "mg", 0.000001m), U("g", "Grams", "g", 0.001m),
            U("t", "Tonnes", "t", 1000), U("oz", "Ounces", "oz", 0.028349523125m), U("lb", "Pounds", "lb", 0.45359237m),
            U("st", "Stones", "st", 6.35029318m), U("ton", "Short tons (US)", "ton", 907.18474m), U("ct", "Carats", "ct", 0.0002m),
        }, "kg", "lb"),
        new("temperature", "Temperature", new[]
        {
            U("c", "Celsius", "°C", 1, 273.15m), U("f", "Fahrenheit", "°F", 5m / 9m, 459.67m), U("k", "Kelvin", "K", 1),
            U("r", "Rankine", "°R", 5m / 9m),
        }, "c", "f"),
        new("speed", "Speed", new[]
        {
            U("ms", "Meters per second", "m/s", 1), U("kmh", "Kilometers per hour", "km/h", 1000m / 3600m),
            U("mph", "Miles per hour", "mph", 0.44704m), U("kn", "Knots", "kn", 1852m / 3600m), U("fts", "Feet per second", "ft/s", 0.3048m),
        }, "kmh", "mph"),
        new("time", "Time", new[]
        {
            U("s", "Seconds", "s", 1), U("ns", "Nanoseconds", "ns", 0.000000001m), U("us", "Microseconds", "µs", 0.000001m),
            U("ms", "Milliseconds", "ms", 0.001m), U("min", "Minutes", "min", 60), U("h", "Hours", "h", 3600), U("d", "Days", "d", 86400),
            U("wk", "Weeks", "wk", 604800), U("mo", "Months (average)", "mo", 2629746), U("yr", "Years (average)", "yr", 31556952),
        }, "h", "min"),
        new("data", "Data", new[]
        {
            U("B", "Bytes", "B", 1), U("bit", "Bits", "bit", 0.125m), U("kB", "Kilobytes", "kB", 1000), U("MB", "Megabytes", "MB", 1000000),
            U("GB", "Gigabytes", "GB", 1000000000), U("TB", "Terabytes", "TB", 1000000000000), U("PB", "Petabytes", "PB", 1000000000000000),
            U("KiB", "Kibibytes", "KiB", 1024), U("MiB", "Mebibytes", "MiB", 1048576), U("GiB", "Gibibytes", "GiB", 1073741824),
            U("TiB", "Tebibytes", "TiB", 1099511627776),
        }, "GB", "MB"),
        new("energy", "Energy", new[]
        {
            U("j", "Joules", "J", 1), U("kj", "Kilojoules", "kJ", 1000), U("cal", "Calories", "cal", 4.184m),
            U("kcal", "Kilocalories", "kcal", 4184), U("wh", "Watt-hours", "Wh", 3600), U("kwh", "Kilowatt-hours", "kWh", 3600000),
            U("ev", "Electronvolts", "eV", 1.602176634e-19m), U("btu", "BTU", "BTU", 1055.05585262m), U("ftlb", "Foot-pounds", "ft·lbf", 1.3558179483314004m),
        }, "kcal", "kj"),
        new("pressure", "Pressure", new[]
        {
            U("pa", "Pascals", "Pa", 1), U("kpa", "Kilopascals", "kPa", 1000), U("bar", "Bar", "bar", 100000), U("atm", "Atmospheres", "atm", 101325),
            U("psi", "Pounds per square inch", "psi", 6894.757293168m), U("mmhg", "Millimeters of mercury", "mmHg", 133.322387415m),
            U("inhg", "Inches of mercury", "inHg", 3386.389m), U("torr", "Torr", "Torr", 101325m / 760m),
        }, "bar", "psi"),
    };

    public static UnitCategory? Category(string? id) => Categories.FirstOrDefault(c => c.Id == id);

    /// <summary>Converts between two units of one category. Throws <see cref="CalcException"/> when it doesn't fit.</summary>
    public static CalcValue Convert(CalcValue value, Unit from, Unit to)
    {
        if (from.Id == to.Id) return value;
        if (value.ToDecimal() is { } d)
        {
            try
            {
                var r = to.FromBase(from.ToBase(d));
                // Factors such as 5/9 aren't exact: tidy the last of decimal's 28 digits (212 °F is exactly 100 °C).
                return CalcValue.Exact(RoundSignificant(r, 20));
            }
            catch (OverflowException) { }
        }
        double v = value.ToDouble();
        double b = (v + (double)from.Offset) * (double)from.Factor;
        return CalcValue.Approx(b / (double)to.Factor - (double)to.Offset);
    }

    /// <summary>Rounds to a number of significant digits (decimal keeps the rest of its 28 digits otherwise).</summary>
    public static decimal RoundSignificant(decimal d, int digits)
    {
        if (d == 0) return 0;
        int exp = (int)Math.Floor(Math.Log10((double)Math.Abs(d)));
        int places = digits - 1 - exp;
        if (places < 0 || places > 28) return d;
        return Math.Round(d, places, MidpointRounding.AwayFromZero) / 1.000000000000000000000000000m;
    }
}
