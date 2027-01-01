namespace Arctolite.Core.Apps.Calculator;

/// <summary>
/// The kinds of units the Mac's converter and notepad know besides <see cref="Units"/>' own: power, force, angles, frequency,
/// data rates and fuel. Fuel is the odd one: litres per 100 km falls when miles per gallon rises, so those convert through
/// one another's reciprocal.
/// </summary>
public static class UnitsPlus
{
    static Unit U(string id, string name, string symbol, decimal factor) => new(id, name, symbol, factor);

    /// <summary>Litres used per distance (true) rather than distance per litre.</summary>
    public static bool PerDistance(Unit fuel) => fuel.Id is "l100km";

    public static readonly IReadOnlyList<UnitCategory> More = new UnitCategory[]
    {
        new("power", "Power", new[]
        {
            U("w", "Watts", "W", 1), U("mw", "Milliwatts", "mW", 0.001m), U("kw", "Kilowatts", "kW", 1000), U("mgw", "Megawatts", "MW", 1000000),
            U("hp", "Horsepower (mechanical)", "hp", 745.69987158227022m), U("ps", "Horsepower (metric)", "PS", 735.49875m), U("btuh", "BTU per hour", "BTU/h", 1055.05585262m / 3600m),
            U("kcalh", "Kilocalories per hour", "kcal/h", 4184m / 3600m),
        }, "kw", "hp"),
        // The base is kilometers per liter; "l100km" is how many liters for 100 km (its factor is only used through ConvertFuel).
        new("fuel", "Fuel", new[]
        {
            U("kml", "Kilometers per liter", "km/L", 1), U("l100km", "Liters per 100 km", "L/100 km", 100), U("mpg", "Miles per gallon (US)", "mpg", 1.609344m / 3.785411784m),
            U("mpguk", "Miles per gallon (UK)", "mpg UK", 1.609344m / 4.54609m),
        }, "l100km", "mpg"),
        new("angle", "Angle", new[]
        {
            U("deg", "Degrees", "°", 1), U("rad", "Radians", "rad", 57.295779513082320876798154814m), U("grad", "Gradians", "gon", 0.9m), U("arcmin", "Arcminutes", "′", 1m / 60m),
            U("arcsec", "Arcseconds", "″", 1m / 3600m), U("turn", "Turns", "turn", 360), U("mrad", "Milliradians", "mrad", 0.0572957795130823208767981548m),
        }, "deg", "rad"),
        new("datarate", "Data rate", new[]
        {
            U("bps", "Bits per second", "bit/s", 0.125m), U("kbps", "Kilobits per second", "kbit/s", 125), U("mbps", "Megabits per second", "Mbit/s", 125000), U("gbps", "Gigabits per second", "Gbit/s", 125000000),
            U("Bs", "Bytes per second", "B/s", 1), U("kBs", "Kilobytes per second", "kB/s", 1000), U("MBs", "Megabytes per second", "MB/s", 1000000), U("GBs", "Gigabytes per second", "GB/s", 1000000000),
            U("MiBs", "Mebibytes per second", "MiB/s", 1048576),
        }, "mbps", "MBs"),
        new("frequency", "Frequency", new[]
        {
            U("hz", "Hertz", "Hz", 1), U("khz", "Kilohertz", "kHz", 1000), U("mhz", "Megahertz", "MHz", 1000000), U("ghz", "Gigahertz", "GHz", 1000000000), U("rpm", "Revolutions per minute", "rpm", 1m / 60m),
        }, "ghz", "mhz"),
        new("force", "Force", new[]
        {
            U("n", "Newtons", "N", 1), U("kn", "Kilonewtons", "kN", 1000), U("lbf", "Pounds-force", "lbf", 4.4482216152605m), U("kgf", "Kilograms-force", "kgf", 9.80665m), U("dyn", "Dynes", "dyn", 0.00001m),
        }, "n", "lbf"),
    };

    /// <summary>Every kind, in the order shown.</summary>
    public static readonly IReadOnlyList<UnitCategory> All = [.. Units.Categories, .. More];
    public static UnitCategory? Category(string? id) => All.FirstOrDefault(c => c.Id == id);

    /// <summary>Converts between two units of one kind.</summary>
    public static CalcValue Convert(CalcValue value, string category, Unit from, Unit to)
    {
        if (from.Id == to.Id) return value;
        if (category != "fuel")
        {
            // Electronvolts in kilowatt-hours: too small for decimal's 28 places.
            var r = Units.Convert(value, from, to); return from.Offset == 0 && to.Offset == 0 && (Math.Abs(r.ToDouble()) < 1e-12 || Math.Abs(value.ToDouble()) * (double)from.Factor < 1e-12) ? CalcValue.Approx(value.ToDouble() * (double)from.Factor / (double)to.Factor) : r;
        }
        if (PerDistance(from) == PerDistance(to)) return Tidy(value * from.Factor / to.Factor);
        // km/L = 100 ÷ (L/100 km), and the other way round.
        if (value.IsZero) throw new CalcException("Can't divide by zero");
        return PerDistance(from) ? Tidy(CalcValue.Exact(100) / value / to.Factor) : Tidy(CalcValue.Exact(100) / (value * from.Factor));
    }

    /// <summary>Takes off the last of decimal's 28 digits, where factors such as 1/60 leave dust.</summary>
    internal static CalcValue Tidy(CalcValue v) => v.IsExact ? CalcValue.Exact(Units.RoundSignificant(v.ToDecimal()!.Value, 20)) : CalcMath.Tidy(v.ToDouble());
}
