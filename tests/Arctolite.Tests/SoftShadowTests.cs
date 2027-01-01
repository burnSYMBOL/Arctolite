using Arctolite.Core.Tints;
using Xunit;

namespace Arctolite.Tests;

/// <summary>The sheets' drawn drop shadow (UI/SoftShadow.cs) and the accent clock's real-time step (3.16.1 setup glow fix).</summary>
public class SoftShadowTests
{
    [Theory]
    [InlineData(40, 0.45)]
    [InlineData(40, 0.18)]
    [InlineData(24, 0.6)]
    public void Stacked_layers_follow_a_blurred_edge(double blur, double opacity)
    {
        var layers = SoftShadowLogic.Layers(blur, opacity);
        double s = SoftShadowLogic.Sigma(blur);
        for (double x = -2 * s; x <= 2.5 * s; x += 0.5)
            Assert.InRange(SoftShadowLogic.Stacked(layers, x) - SoftShadowLogic.At(x, blur, opacity), -0.04, 0.04);
        Assert.Equal(opacity, SoftShadowLogic.Stacked(layers, -5 * s), 3); // full shadow well inside
        Assert.Equal(0, SoftShadowLogic.Stacked(layers, 3.5 * s), 3);       // nothing far outside
    }

    [Fact]
    public void Shadow_is_half_strength_at_the_edge_and_fades_outwards()
    {
        Assert.Equal(0.225, SoftShadowLogic.At(0, 40, 0.45), 3);
        Assert.True(SoftShadowLogic.At(10, 40, 0.45) < SoftShadowLogic.At(0, 40, 0.45));
        Assert.True(SoftShadowLogic.At(-10, 40, 0.45) > SoftShadowLogic.At(0, 40, 0.45));
    }

    [Fact]
    public void Layers_are_few_and_valid_for_odd_inputs()
    {
        foreach (var (blur, op) in new[] { (40.0, 0.45), (0.0, 0.5), (double.NaN, double.NaN), (500.0, 2.0) })
        {
            var layers = SoftShadowLogic.Layers(blur, op);
            Assert.NotEmpty(layers);
            Assert.True(layers.Length <= 250);
            Assert.All(layers, l => Assert.InRange(l.Alpha, 0, 1));
            for (int i = 1; i < layers.Length; i++) Assert.True(layers[i].Inflate < layers[i - 1].Inflate); // outermost first
        }
        Assert.InRange(SoftShadowLogic.Layers(40, 0.45).Length, 10, 30); // a sheet's shadow: a couple of dozen fills
    }

    [Theory]
    [InlineData(0.033, 0.033)]
    [InlineData(0.15, 0.15)]   // a starved clock (a tick every 150 ms) still moves in real time: choppier, never slower
    [InlineData(0.2, 0.2)]
    [InlineData(5, AccentRunPolicy.MaxTickStep)] // one very late tick doesn't jump
    [InlineData(-1, 0)]
    [InlineData(double.NaN, 0)]
    public void Clock_steps_in_real_time_up_to_a_cap(double elapsed, double step) =>
        Assert.Equal(step, AccentRunPolicy.TickStep(elapsed), 6);
}
