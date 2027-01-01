namespace Arctolite.Core.Apps.Calculator;

/// <summary>A constant of nature: its value as a plain number, in SI units.</summary>
public sealed record PhysicalConstant(string Group, string Name, string Symbol, string Value, string Unit, bool Exact)
{
    public CalcValue Number => CalcValue.TryParseInvariant(Value)!.Value;
    /// <summary>"6.62607015 × 10⁻³⁴": how it stands in a book (with a point, whatever the region).</summary>
    public string Written { get { int e = Value.IndexOf('e'); return e < 0 ? Value : Value[..e] + " × 10" + string.Concat(Value[(e + 1)..].Select(c => c == '-' ? '⁻' : "⁰¹²³⁴⁵⁶⁷⁸⁹"[c - '0'])); } }
}

/// <summary>The constants of physics and chemistry, as CODATA 2022 (NIST) gives them. What follows exactly from exact ones is worked out to 15 digits.</summary>
public static class PhysicalConstants
{
    const string U = "Everyday", Q = "Atoms and quanta", H = "Heat and chemistry", E = "Electricity";
    public static readonly IReadOnlyList<PhysicalConstant> All =
    [
        new(U, "Speed of light", "c", "299792458", "m/s", true), new(U, "Gravitational constant", "G", "6.67430e-11", "m³/(kg·s²)", false), new(U, "Standard gravity", "g", "9.80665", "m/s²", true), new(U, "Standard atmosphere", "atm", "101325", "Pa", true),
        new(Q, "Planck constant", "h", "6.62607015e-34", "J·s", true), new(Q, "Reduced Planck constant", "ħ", "1.05457181764616e-34", "J·s", true), new(Q, "Electron mass", "mₑ", "9.1093837139e-31", "kg", false), new(Q, "Proton mass", "mₚ", "1.67262192595e-27", "kg", false), new(Q, "Neutron mass", "mₙ", "1.67492750056e-27", "kg", false), new(Q, "Atomic mass unit", "u", "1.66053906892e-27", "kg", false), new(Q, "Bohr radius", "a₀", "5.29177210544e-11", "m", false), new(Q, "Rydberg constant", "R∞", "10973731.568157", "1/m", false), new(Q, "Fine-structure constant", "α", "7.2973525643e-3", "", false),
        new(H, "Avogadro constant", "Nᴀ", "6.02214076e23", "1/mol", true), new(H, "Boltzmann constant", "k", "1.380649e-23", "J/K", true), new(H, "Gas constant", "R", "8.31446261815324", "J/(mol·K)", true), new(H, "Stefan–Boltzmann constant", "σ", "5.67037441918443e-8", "W/(m²·K⁴)", true), new(H, "Wien's displacement constant", "b", "2.89777195518517e-3", "m·K", true), new(H, "Molar volume of a gas (0 °C, 1 atm)", "Vₘ", "0.0224139695450141", "m³/mol", true),
        new(E, "Elementary charge", "e", "1.602176634e-19", "C", true), new(E, "Electron volt", "eV", "1.602176634e-19", "J", true), new(E, "Faraday constant", "F", "96485.3321233100", "C/mol", true), new(E, "Vacuum permittivity", "ε₀", "8.8541878188e-12", "F/m", false), new(E, "Vacuum permeability", "μ₀", "1.25663706127e-6", "N/A²", false), new(E, "Magnetic flux quantum", "Φ₀", "2.06783384846193e-15", "Wb", true), new(E, "Bohr magneton", "μʙ", "9.2740100657e-24", "J/T", false),
    ];
    /// <summary>Those whose name, sign or unit has every word; a sign alone comes first.</summary>
    public static IReadOnlyList<PhysicalConstant> Find(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); if (words.Length == 0) return All;
        return [.. All.Where(c => words.All(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || c.Group.Contains(w, StringComparison.OrdinalIgnoreCase) || c.Symbol.Equals(w, StringComparison.OrdinalIgnoreCase) || c.Unit.Equals(w, StringComparison.OrdinalIgnoreCase))).OrderBy(c => c.Symbol == text.Trim() ? 0 : 1)];
    }
}
