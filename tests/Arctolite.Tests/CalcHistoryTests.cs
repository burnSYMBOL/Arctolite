using System.Globalization;
using Arctolite.Core.Apps.Calculator;

namespace Arctolite.Tests;

public class CalcHistoryTests
{
    static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    [Theory]
    [InlineData("12 × 3", "36", "12*3", true)]
    [InlineData("12 × 3", "36", "12x3", true)]
    [InlineData("12 × 3", "36", "= 36", true)] // "= 36": the answer
    [InlineData("12 × 3", "36", "36", true)]
    [InlineData("100 − 1", "99", "100-1", true)]
    [InlineData("1,000 + 234", "1,234", "1234", true)]
    [InlineData("sin(30)", "0.5", "sin", true)]
    [InlineData("sin(30)", "0.5", "cos", false)]
    [InlineData("2 + 2", "4", "2 4", true)]
    [InlineData("2 + 2", "4", "2 5", false)]
    [InlineData("8 ÷ 2", "4", "8/2", true)]
    [InlineData("anything", "1", "", true)]
    public void Matches(string expr, string answer, string query, bool expected) =>
        Assert.Equal(expected, CalcHistory.Matches(expr, answer, query, En));

    [Fact]
    public void Filter_KeepsOrder()
    {
        var items = new[] { ("1+1", "2"), ("2+2", "4"), ("3+1", "4") };
        var r = CalcHistory.Filter(items, i => i.Item1, i => i.Item2, "4", En);
        Assert.Equal(new[] { ("2+2", "4"), ("3+1", "4") }, r);
    }

    [Fact]
    public void ReusingACalculation_KeepsItInTheNextExpression()
    {
        var brain = new CalculatorBrain();
        string? expr = null;
        CalcValue? answer = null;
        brain.Computed += (e, v) => { expr = e; answer = v; };
        brain.Enter(36, "(12 × 3)");
        brain.Binary(CalcOp.Add);
        brain.Digit(4);
        brain.Equals();
        Assert.NotNull(expr);
        Assert.Contains("(12 × 3)", expr);
        Assert.Equal(40m, answer!.Value.ToDecimal());
    }
}
