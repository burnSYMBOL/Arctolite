using Arctolite.Core.Apps.Calculator;

namespace Arctolite.Tests;

public class CalculatorEngineTests
{
    static string Eval(string s, bool rad = false) => CalcFormat.Format(Evaluator.Evaluate(s, rad));

    [Theory]
    [InlineData("0.1+0.2", "0.3")]
    [InlineData("2+3×4", "14")]
    [InlineData("2+3*4", "14")]
    [InlineData("(2+3)*4", "20")]
    [InlineData("2^3^2", "512")]
    [InlineData("-2^2", "-4")]
    [InlineData("2^-1", "0.5")]
    [InlineData("10/4", "2.5")]
    [InlineData("1/3*3", "1")]
    [InlineData("5!", "120")]
    [InlineData("50%", "0.5")]
    [InlineData("√16+∛27", "7")]
    [InlineData("sqrt(2)^2", "2")]
    [InlineData("sin(30)", "0.5")]
    [InlineData("cos(60)+tan(45)", "1.5")]
    [InlineData("sin(180)", "0")]
    [InlineData("asin(0.5)", "30")]
    [InlineData("log(1000)", "3")]
    [InlineData("ln(e)", "1")]
    [InlineData("2π", "6.28318530717959")]
    [InlineData("3(4+1)", "15")]
    [InlineData("1.5e3", "1,500")]
    [InlineData("1,234.5 + 0.5", "1,235")]
    [InlineData("0.1×3", "0.3")]
    [InlineData("1 − 0.9", "0.1")]
    public void Evaluates_expressions(string expr, string expected) => Assert.Equal(expected, Eval(expr));

    [Fact]
    public void Radians_mode()
    {
        Assert.Equal("0", Eval("sin(0)", rad: true));
        Assert.Equal("1", Eval("sin(pi/2)", rad: true));
    }

    [Theory]
    [InlineData("1/0")]
    [InlineData("ln(0)")]
    [InlineData("tan(90)")]
    [InlineData("(-4)^0.5")]
    [InlineData("asin(2)")]
    [InlineData("2+")]
    [InlineData("200!")]
    public void Errors(string expr) => Assert.Null(Evaluator.TryEvaluate(expr));

    [Fact]
    public void Factorial_overflows_from_decimal_to_double()
    {
        var f27 = CalcMath.Factorial(27);
        Assert.True(f27.IsExact);
        var f30 = CalcMath.Factorial(30);
        Assert.False(f30.IsExact);
        Assert.Equal(2.652528598121910e32, f30.ToDouble(), 1e18);
        Assert.Equal("2.65252859812e32", CalcFormat.Format(f30));
        Assert.Equal(52.3428, CalcMath.Factorial(CalcValue.Exact(4.5m)).ToDouble(), 3); // Γ(5.5)
    }

    [Fact]
    public void Odd_roots_of_negatives()
    {
        Assert.Equal("-2", CalcFormat.Format(CalcMath.Root(-8, 3)));
        Assert.Equal("12", CalcFormat.Format(CalcMath.Root(144, 2)));
        Assert.True(CalcMath.Root(144, 2).IsExact);
    }

    [Fact]
    public void Formatting()
    {
        Assert.Equal("1,234,567.89", CalcFormat.Format(1234567.89m));
        Assert.Equal("0", CalcFormat.Format(CalcValue.Zero));
        Assert.Equal("1e20", CalcFormat.Format(CalcValue.Exact(100000000000000000000m)));
        Assert.Equal("1e-9", CalcFormat.Format(CalcValue.Exact(0.000000001m)));
        Assert.Equal("0.333333333333", CalcFormat.Format(CalcValue.One / 3, 12));
        Assert.Equal("1,234.50", CalcFormat.FormatEntry("1234.50"));
        Assert.Equal("-0.", CalcFormat.FormatEntry("-0."));
    }

    [Theory]
    [InlineData("1,234.5", "1234.5")]
    [InlineData("1.234,5", "1234.5")]
    [InlineData("1,5", "1.5")]
    [InlineData("$ 20", "20")]
    [InlineData("−12", "-12")]
    public void Parses_pasted_numbers(string text, string expected) => Assert.Equal(expected, CalcFormat.ParseNumber(text)!.Value.ToString());

    [Fact]
    public void Paste_rejects_words() => Assert.Null(CalcFormat.ParseNumber("hello"));
}

public class CalculatorBrainTests
{
    /// <summary>Presses keys: digits, . + - * / = % ( ) n (±) c (clear) and ^.</summary>
    static CalculatorBrain Press(string keys, CalculatorBrain? b = null)
    {
        b ??= new CalculatorBrain();
        foreach (var k in keys)
        {
            switch (k)
            {
                case >= '0' and <= '9': b.Digit(k - '0'); break;
                case '.': b.Point(); break;
                case '+': b.Binary(CalcOp.Add); break;
                case '-': b.Binary(CalcOp.Subtract); break;
                case '*': b.Binary(CalcOp.Multiply); break;
                case '/': b.Binary(CalcOp.Divide); break;
                case '^': b.Binary(CalcOp.Power); break;
                case '=': b.Equals(); break;
                case '%': b.Percent(); break;
                case '(': b.OpenParen(); break;
                case ')': b.CloseParen(); break;
                case 'n': b.ToggleSign(); break;
                case 'c': b.Clear(); break;
                case '<': b.Back(); break;
            }
        }
        return b;
    }

    [Theory]
    [InlineData("0.1+0.2=", "0.3")]
    [InlineData("2+3*4=", "14")]
    [InlineData("2*3+4=", "10")]
    [InlineData("2^3^2=", "512")]
    [InlineData("2+3==", "8")]
    [InlineData("2+3*4==", "56")]
    [InlineData("5*=", "25")]
    [InlineData("200+10%=", "220")]
    [InlineData("200-10%=", "180")]
    [InlineData("50*10%=", "5")]
    [InlineData("25%", "0.25")]
    [InlineData("(2+3)*4=", "20")]
    [InlineData("2(3+4)=", "14")]
    [InlineData("2*(3+4=", "14")]
    [InlineData("12n+2=", "-10")]
    [InlineData("123<<", "1")]
    [InlineData("1234567", "1,234,567")]
    [InlineData("2+-3=", "-1")]
    [InlineData("9/0=", "Can't divide by zero")]
    [InlineData("10/4=", "2.5")]
    [InlineData("1/3=*3=", "1")]
    public void Key_sequences(string keys, string display) => Assert.Equal(display, Press(keys).Display);

    [Fact]
    public void Shows_running_results_like_an_iphone()
    {
        var b = Press("2+3*");
        Assert.Equal("3", b.Display); // × binds tighter, so 2 + 3 isn't worked out yet
        Press("4+", b);
        Assert.Equal("14", b.Display);
        Assert.Equal(CalcOp.Add, b.HighlightedOp);
    }

    [Fact]
    public void Clear_then_all_clear()
    {
        var b = Press("12+34");
        Assert.False(b.ShowsAllClear);
        b.Clear();
        Assert.True(b.ShowsAllClear);
        Assert.Equal("0", b.Display);
        Press("5=", b);
        Assert.Equal("17", b.Display); // 12 + 5: C only cleared the 34
        b.Clear();
        Assert.Equal("0", b.Display);
        Assert.Equal("", b.Expression);
    }

    [Fact]
    public void Error_recovers_on_next_digit()
    {
        var b = Press("1/0=");
        Assert.True(b.IsError);
        Press("7", b);
        Assert.False(b.IsError);
        Assert.Equal("7", b.Display);
    }

    [Fact]
    public void Functions_apply_straight_away()
    {
        var b = Press("9");
        b.Apply(CalcFunc.Sqrt);
        Assert.Equal("3", b.Display);
        b = Press("3");
        b.Apply(CalcFunc.Square);
        Press("+1=", b);
        Assert.Equal("10", b.Display);
        b = Press("30");
        b.Apply(CalcFunc.Sin);
        Assert.Equal("0.5", b.Display);
        b.Radians = true;
        b.Enter(0);
        b.Apply(CalcFunc.Cos);
        Assert.Equal("1", b.Display);
    }

    [Fact]
    public void History_records_expressions()
    {
        var b = new CalculatorBrain();
        var log = new List<(string, string)>();
        b.Computed += (e, v) => log.Add((e, CalcFormat.Format(v)));
        Press("2+3*4=", b);
        Assert.Equal(("2 + 3 × 4", "14"), log[0]);
        Assert.Equal("2 + 3 × 4 =", b.Expression);
        Press("=", b);
        Assert.Equal(("14 × 4", "56"), log[1]);
    }

    [Fact]
    public void Memory_keys()
    {
        var b = Press("5");
        b.MemoryAdd();
        Press("3", b);
        b.MemoryAdd();
        b.MemorySubtract();
        Press("+", b);
        b.MemoryRecall();
        Press("=", b);
        Assert.Equal("8", b.Display);
        b.MemoryClear();
        Assert.Null(b.Memory);
    }

    [Fact]
    public void Entry_limit()
    {
        var b = new CalculatorBrain { EntryLimit = 9 };
        Press("12345678901", b);
        Assert.Equal("123,456,789", b.Display);
    }
}

public class UnitConversionTests
{
    static decimal Conv(string cat, decimal v, string from, string to)
    {
        var c = Units.Category(cat)!;
        return Math.Round(Units.Convert(v, c.Find(from)!, c.Find(to)!).ToDecimal()!.Value, 9);
    }

    [Fact]
    public void Temperatures()
    {
        Assert.Equal(100m, Conv("temperature", 212, "f", "c"));
        Assert.Equal(32m, Conv("temperature", 0, "c", "f"));
        Assert.Equal(-40m, Conv("temperature", -40, "c", "f"));
        Assert.Equal(273.15m, Conv("temperature", 0, "c", "k"));
        Assert.Equal(98.6m, Conv("temperature", 37, "c", "f"));
    }

    [Fact]
    public void Lengths_and_more()
    {
        Assert.Equal(1.609344m, Conv("length", 1, "mi", "km"));
        Assert.Equal(12m, Conv("length", 1, "ft", "in"));
        Assert.Equal(100m, Conv("speed", 360, "kmh", "ms"));
        Assert.Equal(1024m, Conv("data", 1, "MiB", "KiB"));
        Assert.Equal(1m, Conv("energy", 3600, "kj", "kwh"));
        Assert.Equal(1.01325m, Conv("pressure", 1, "atm", "bar"));
        Assert.Equal(2.204622622m, Conv("mass", 1, "kg", "lb"));
        Assert.Equal(1440m, Conv("time", 1, "d", "min"));
        Assert.Equal(10000m, Conv("area", 1, "ha", "m2"));
        Assert.Equal(3.785411784m, Conv("volume", 1, "gal", "l"));
    }

    [Fact]
    public void Every_category_has_its_defaults()
    {
        foreach (var c in Units.Categories)
        {
            Assert.NotNull(c.Find(c.DefaultFrom));
            Assert.NotNull(c.Find(c.DefaultTo));
            Assert.Equal(c.Units.Count, c.Units.Select(u => u.Id).Distinct().Count());
        }
    }

    const string Json = """
        {"result":"success","provider":"https://www.exchangerate-api.com","time_last_update_unix":1764806551,
         "base_code":"USD","rates":{"USD":1,"EUR":0.8,"GBP":0.5,"JPY":150.25}}
        """;

    [Fact]
    public void Currency_json()
    {
        var r = CurrencyRates.Parse(Json)!;
        Assert.Equal(4, r.Rates.Count);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1764806551), r.Updated);
        Assert.Equal("80", CalcFormat.Format(r.Convert(100, "USD", "EUR")));
        Assert.Equal("62.5", CalcFormat.Format(r.Convert(100, "EUR", "GBP")));
        Assert.Equal("USD", r.Codes[0]);
        Assert.Null(CurrencyRates.Parse("""{"result":"error","error-type":"invalid-key"}"""));
        Assert.Null(CurrencyRates.Parse("not json"));
    }

    [Fact]
    public void Currency_cache_age()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.False(CurrencyRates.IsStale(now.AddHours(-23), now));
        Assert.True(CurrencyRates.IsStale(now.AddHours(-25), now));
    }
}
