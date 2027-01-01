using System.Globalization;
using Arctolite.Core.Apps.Calculator;
using Xunit;

public class PhysicalConstantsTests
{
    static double V(string symbol) => PhysicalConstants.All.Single(c => c.Symbol == symbol).Number.ToDouble();
    static void Near(double want, double got) => Assert.True(Math.Abs(got / want - 1) < 2e-10, $"{want} {got}");

    [Fact]
    public void They_fit_together()
    {
        double c = V("c"), h = V("h"), e = V("e"), k = V("k"), n = V("Nᴀ"), me = V("mₑ"), a = V("α");
        Near(h / (2 * Math.PI), V("ħ")); Near(n * k, V("R")); Near(n * e, V("F")); Near(h / (2 * e), V("Φ₀")); Near(2 * Math.Pow(Math.PI, 5) * Math.Pow(k, 4) / (15 * h * h * h * c * c), V("σ")); Near(h * c / (k * 4.965114231744276), V("b")); Near(V("R") * 273.15 / V("atm"), V("Vₘ"));
        Near(1 / (V("ε₀") * c * c), V("μ₀")); Near(e * V("ħ") / (2 * me), V("μʙ")); Assert.True(Math.Abs(a * a * me * c / (2 * h) / V("R∞") - 1) < 2e-9); Assert.True(Math.Abs(V("ħ") / (me * c * a) / V("a₀") - 1) < 2e-9);
    }

    [Fact]
    public void Each_can_be_written_into_a_sum()
    {
        foreach (var c in PhysicalConstants.All)
        {
            var v = NoteMath.Calculate("2 × " + CalcFormat.Format(c.Number, 16, false), new NoteContext(), out _); Assert.True(v is not null, c.Name); Near(2 * c.Number.ToDouble(), v!.Bare.ToDouble());
            Assert.Equal(c.Number.ToDouble(), double.Parse(c.Value, CultureInfo.InvariantCulture), 1e-12 * c.Number.ToDouble());
        }
    }

    [Fact]
    public void Found_by_name_or_sign()
    {
        Assert.Equal("Planck constant", PhysicalConstants.Find("h")[0].Name); Assert.Equal("Gravitational constant", PhysicalConstants.Find("G")[0].Name); Assert.Equal(3, PhysicalConstants.Find("mass").Count(c => c.Name.EndsWith(" mass"))); Assert.Empty(PhysicalConstants.Find("zzz"));
        Assert.Equal("6.62607015 × 10⁻³⁴", PhysicalConstants.Find("h")[0].Written); Assert.Equal("299792458", PhysicalConstants.Find("c")[0].Written);
    }
}
