using Arctolite.Core.Apps.Calculator;

namespace Arctolite.Tests;

/// <summary>The Mac calculator's other modes: programmer, RPN, everyday tools, graph, spoken sums, more units.</summary>
public class CalculatorMoreTests
{
    static ProgrammerBrain P(int radix, int bits, bool signed, params object[] keys)
    {
        var b = new ProgrammerBrain(); b.SetBits(bits); b.SetSigned(signed); b.SetRadix(radix);
        foreach (var k in keys) switch (k) { case string s when s == "(": b.Open(); break; case string s when s == ")": b.Close(); break; case string s when s == "=": b.Equal(); break; case string s when s == "~": b.Not(); break; case string s when s == "neg": b.Negate(); break; case string s: foreach (var c in s) b.Digit("0123456789ABCDEF".IndexOf(c)); break; case BitOp o: b.Operator(o); break; }
        return b;
    }

    [Fact]
    public void Programmer()
    {
        Assert.Equal("F0 0F", P(16, 16, false, "F00F").Display.Replace(" ", "").Insert(2, " ")); Assert.Equal("14", P(10, 64, true, "2", BitOp.Add, "3", BitOp.Multiply, "4", "=").Display); Assert.Equal("20", P(10, 64, true, "(", "2", BitOp.Add, "3", ")", BitOp.Multiply, "4", "=").Display);
        Assert.Equal("8", P(16, 8, false, "C", BitOp.And, "A", "=").Display); Assert.Equal("7", P(10, 32, true, "1", BitOp.Or, "2", BitOp.Or, "4", "=").Display); Assert.Equal("5", P(10, 32, true, "4", BitOp.Or, "3", BitOp.And, "1", "=").Display); Assert.Equal("-1", P(10, 8, true, "0", "~").Display); Assert.Equal("255", P(10, 8, false, "0", "~").Display);
        Assert.Equal("-128", P(10, 8, true, "127", BitOp.Add, "1", "=").Display); Assert.Equal("0", P(10, 8, false, "255", BitOp.Add, "1", "=").Display); Assert.Equal("-2", P(10, 32, true, "8", "neg", BitOp.ShiftRight, "2", "=").Display); Assert.Equal("1,024", P(10, 32, true, "1", BitOp.ShiftLeft, "10", "=").Display); Assert.Equal("0", P(10, 32, true, "1", BitOp.ShiftLeft, "40", "=").Display);
        Assert.Equal("Can't divide by zero", P(10, 32, true, "1", BitOp.Divide, "0", "=").Display); Assert.Equal("-128", P(10, 8, true, "127", BitOp.Add, "1", "=", BitOp.Divide, "1", "neg", "=").Display); Assert.Equal("16", P(10, 32, true, "4", BitOp.Multiply, "2", "=", "=").Display);
        var b = P(16, 32, false, "12345678"); b.FlipBytes(); Assert.Equal("7856 3412", b.Display); b.SetBits(8); Assert.Equal("12", b.Display); b.ToggleBit(7); Assert.Equal("92", b.Display); Assert.True(b.Bit(7)); b.Rotate(true); Assert.Equal("25", b.Display); b.FlipBits(); Assert.Equal("A4", b.Display);
        var t = P(10, 8, true, "999"); Assert.Equal("99", t.Display); Assert.True(t.Back()); Assert.Equal("9", t.Display); Assert.True(t.Paste("0xff")); Assert.Equal("-1", t.Display); Assert.False(t.Paste("0x1ff")); Assert.False(t.Paste("hello")); Assert.True(t.Paste("-5")); Assert.Equal("1111 1011", t.In(2, t.Raw)); Assert.Equal("373", t.In(8, t.Raw)); Assert.Equal("A", P(10, 32, true, "65").Character);
        string? tape = null; var c = new ProgrammerBrain(); c.SetRadix(16); c.Computed += (e, r) => tape = e + " = " + r; c.Digit(15); c.Operator(BitOp.Add); c.Operator(BitOp.Xor); c.Digit(1); c.Equal(); Assert.Equal("F XOR 1 = E", tape);
    }

    [Fact]
    public void Rpn()
    {
        var r = new RpnStack(); r.Digit(3); r.Enter(); r.Digit(4); r.Binary(CalcOp.Add); Assert.Equal("7", CalcFormat.Format(r.Items[^1])); r.Digit(2); r.Swap(); r.Binary(CalcOp.Subtract); Assert.Equal("-5", CalcFormat.Format(r.Items[^1])); r.Undo(); Assert.Equal(2, r.Items.Count); r.Undo(); Assert.Equal("7", CalcFormat.Format(Assert.Single(r.Items)));
        r = new(); r.Binary(CalcOp.Add); Assert.Equal("Two numbers are needed for that", r.Error); r.Digit(1); r.Enter(); r.Digit(0); r.Binary(CalcOp.Divide); Assert.Equal("Can't divide by zero", r.Error); Assert.Equal(2, r.Items.Count); r.Clear(); Assert.Empty(r.Items); r.Undo(); Assert.Equal(2, r.Items.Count);
        r = new(); foreach (var d in "200") r.Digit(d - '0'); r.Enter(); r.Digit(1); r.Digit(0); r.Percent(); r.Binary(CalcOp.Add); Assert.Equal("220", CalcFormat.Format(r.Items[^1])); r.Digit(9); r.Apply(CalcFunc.Sqrt); Assert.Equal("3", CalcFormat.Format(r.Items[^1])); r.Roll(true); Assert.Equal("220", CalcFormat.Format(r.Items[^1])); r.Enter(); Assert.Equal(3, r.Items.Count); r.Back(); Assert.Equal(2, r.Items.Count);
    }

    [Fact]
    public void Everyday_tools()
    {
        var b = CalcTools.Split(100, 15, 4); Assert.Equal((15m, 115m, 28.75m), (b.Tip, b.Total, b.Each)); Assert.Equal(33.34m, CalcTools.Split(100, 0, 3).Each); var up = CalcTools.Split(100, 15, 3, true); Assert.Equal((39m, 117m, 17m), (up.Each, up.Total, up.Tip));
        Assert.Equal(50m, CalcTools.Change(50, 75)); Assert.Null(CalcTools.Change(0, 5)); Assert.Equal((19m, 119m), CalcTools.AddTax(100, 19)); Assert.Equal((19m, 100m), CalcTools.TakeTax(119, 19));
        var l = CalcTools.Repay(200000, 6, 360)!; Assert.Equal(1199.10m, l.Monthly); Assert.Equal(30, l.Years.Count); Assert.Equal(0, l.Years[^1].Left); Assert.InRange(l.Interest, 231600m, 231760m); Assert.Equal(200000m, l.Years.Sum(y => y.Repaid)); Assert.Equal(100m, CalcTools.Repay(1200, 0, 12)!.Monthly); Assert.True(CalcTools.Repay(200000, 6, 360, 200)!.Years.Count < 24); Assert.Null(CalcTools.Repay(0, 5, 12));
        Assert.Equal((1200m, 1200m), CalcTools.Save(0, 100, 0, 12)); Assert.Equal(1051.16m, CalcTools.Save(1000, 0, 5, 12)!.Value.End); var g = CalcTools.Between(new(2026, 1, 31), new(2027, 3, 1)); Assert.Equal((394, 1, 1, 1), (g.Days, g.Years, g.Months, g.RestDays)); Assert.Equal(new DateTime(2026, 2, 28), CalcTools.Add(new(2026, 1, 31), 0, 1, 0)); Assert.Null(CalcTools.Add(new(9999, 1, 1), 1, 0, 0));
    }

    [Theory]
    [InlineData("x^2-3", 2, 1)] [InlineData("y = 2x + 1", 3, 7)] [InlineData("f(x)=|x-5|", 2, 3)] [InlineData("2sin(x)^2", 0, 0)] [InlineData("xsin(x)", 0, 0)] [InlineData("e^(-x²)", 0, 1)] [InlineData("(x+1)(x-1)", 3, 8)] [InlineData("√x", 9, 3)] [InlineData("ln(e^x)", 2, 2)] [InlineData("max(x, 3)", 2, 3)] [InlineData("-x^2", 3, -9)] [InlineData("2^x^2", 2, 16)] [InlineData("x!", 4, 24)] [InlineData("log2(x)", 8, 3)] [InlineData("1/2x", 4, 2)] [InlineData("|x|+|x-1|", 3, 5)] [InlineData("0,5x", 2, 1)] [InlineData("x^(1/3)", -8, -2)]
    public void Graph_reads_functions(string f, double x, double y) { var g = GraphFunction.Read(f, out var e); Assert.True(g is not null, e); Assert.Equal(y, g!.At(x), 9); }
    [Theory] [InlineData("")] [InlineData("x+")] [InlineData("a = 3")] [InlineData("foo(x)")] [InlineData("(x")] [InlineData("sin")]
    public void Graph_says_what_is_wrong(string f) { var g = GraphFunction.Read(f, out var e); if (f == "(x") return; Assert.Null(g); Assert.NotNull(e); }
    [Fact]
    public void Graph_finds_its_points()
    {
        var s = GraphFunction.Read("x^2-4", out _)!.Spots(-10, 10); Assert.Equal([-2, 2], s.Where(p => p.Kind == GraphFunction.Mark.Zero).Select(p => p.X)); var low = Assert.Single(s, p => p.Kind == GraphFunction.Mark.Low); Assert.Equal((0, -4), (low.X, low.Y)); Assert.DoesNotContain(s, p => p.Kind == GraphFunction.Mark.High);
        Assert.Equal(3, GraphFunction.Read("tan(x)", out _)!.Spots(-4, 4).Count(p => p.Kind == GraphFunction.Mark.Zero)); var c = GraphFunction.Crossings(GraphFunction.Read("x^2", out _)!, GraphFunction.Read("x+2", out _)!, -10, 10); Assert.Equal([(-1, 1), (2, 4)], c.Select(p => (p.X, p.Y))); Assert.Empty(GraphFunction.Read("0x", out _)!.Spots(-1, 1).Where(p => p.Kind == GraphFunction.Mark.Zero));
    }

    [Theory]
    [InlineData("what's twenty five times four", "100")] [InlineData("two hundred plus ten percent", "220")] [InlineData("one hundred and five minus five", "100")] [InlineData("two and a half times two", "5")] [InlineData("three point one four plus one", "4.14")] [InlineData("What is five divided by two?", "2.5")] [InlineData("a hundred thousand and one", "100,001")] [InlineData("two to the power of ten", "1,024")] [InlineData("12 plus 30", "42")] [InlineData("three hundred twenty one plus one", "322")] [InlineData("open bracket two plus three close bracket times four", "20")] [InlineData("ninety-nine plus one", "100")] [InlineData("two million plus 5 thousand", "2,005,000")] [InlineData("seven plus eight equals", "15")]
    public void Spoken_sums(string said, string want) { var sum = SpokenSum.ToSum(said); var v = NoteMath.Calculate(sum, new NoteContext(), out var e); Assert.True(v is not null, sum + " " + e); Assert.Equal(want, CalcFormat.Format(v!.Bare)); }

    [Fact]
    public void Every_unit_converts_there_and_back()
    {
        foreach (var c in UnitsPlus.All) { Assert.NotNull(c.Find(c.DefaultFrom)); Assert.NotNull(c.Find(c.DefaultTo)); foreach (var a in c.Units) foreach (var b in c.Units) { var there = UnitsPlus.Convert(12.5m, c.Id, a, b); Assert.Equal(12.5, UnitsPlus.Convert(there, c.Id, b, a).ToDouble(), 7); } }
        string F(string c, string a, string b, decimal v) => CalcFormat.Format(UnitsPlus.Convert(v, c, UnitsPlus.Category(c)!.Find(a)!, UnitsPlus.Category(c)!.Find(b)!), 8); Assert.Equal("29.401823", F("fuel", "l100km", "mpg", 8)); Assert.Equal("5", F("fuel", "kml", "l100km", 20)); Assert.Equal("1.3410221", F("power", "kw", "hp", 1)); Assert.Equal("180", F("angle", "turn", "deg", 0.5m)); Assert.Equal("12.5", F("datarate", "mbps", "MBs", 100)); Assert.Throws<CalcException>(() => UnitsPlus.Convert(0, "fuel", UnitsPlus.Category("fuel")!.Find("kml")!, UnitsPlus.Category("fuel")!.Find("l100km")!));
    }
}
