using Arctolite.Core.Apps.Calculator;

namespace Arctolite.Tests;

/// <summary>The Mac calculator's notepad: one line at a time, then whole sheets.</summary>
public class NotepadMathTests
{
    static readonly CurrencyRates Rates = CurrencyRates.Parse("""{"result":"success","time_last_update_unix":1798700000,"rates":{"USD":1,"EUR":0.9,"GBP":0.8,"JPY":150,"CHF":0.88,"XOF":600}}""")!;
    static readonly DateTime Now = new(2026, 12, 31, 14, 30, 0); // a Thursday
    static string One(string line, CurrencyRates? rates = null) { var r = NoteSheet.Work(line, rates ?? Rates, Now, monthFirst: true)[0]; return r.Error is { } e ? "! " + e : r.Value is { } v ? NoteFormat.Text(v) : ""; }

    [Theory]
    // exact decimals, precedence
    [InlineData("0.1+0.2", "0.3")] [InlineData("1.1*1.1", "1.21")] [InlineData("2+3*4", "14")] [InlineData("(2+3)×4", "20")] [InlineData("2^3^2", "512")] [InlineData("-2^2", "-4")] [InlineData("(-2)^2", "4")] [InlineData("2^-1", "0.5")]
    [InlineData("10/4", "2.5")] [InlineData("1/3*3", "1")] [InlineData("10 - 2 - 3", "5")] [InlineData("100/10/2", "5")] [InlineData("5!", "120")] [InlineData("2π", "6.28318530718")] [InlineData("3(4+1)", "15")] [InlineData("(1+2)(3+4)", "21")]
    [InlineData("√16 + ∛27", "7")] [InlineData("sqrt(2)^2", "2")] [InlineData("1,234.5 + 0.5", "1,235")] [InlineData("1.234,50 + 0,5", "1,235")] [InlineData("2,5 * 2", "5")] [InlineData("1.5e3", "1,500")] [InlineData("12 ÷ 5 =", "2.4")] [InlineData("10 mod 3", "1")] [InlineData("-7 mod 3", "2")]
    [InlineData("2 + 3 × 4 − 1", "13")] [InlineData("3 x 4", "12")] [InlineData("3x4", "12")] [InlineData("0xFF + 1", "256")] [InlineData("0b101", "5")] [InlineData("20k", "20,000")] [InlineData("3M / 2", "1,500,000")] [InlineData("2 million", "2,000,000")] [InlineData("2 dozen", "24")]
    [InlineData("8 divided by 2", "4")] [InlineData("3 times 4 plus 1", "13")] [InlineData("5 squared", "25")] [InlineData("2 to the power of 10", "1,024")] [InlineData("square root of 81", "9")] [InlineData("what is 5 + 5?", "10")] [InlineData("1/0", "! Can't divide by zero")]
    // functions
    [InlineData("sin(30)", "0.5")] [InlineData("sin(30°)", "0.5")] [InlineData("cos(3.14159265358979 rad)", "-1")] [InlineData("round(2.567, 1)", "2.6")] [InlineData("round(2.5)", "3")] [InlineData("floor(-2.5)", "-3")] [InlineData("ceil(2.1)", "3")] [InlineData("max(1, 5, 3)", "5")] [InlineData("min(3 km, 500 m)", "500 m")]
    [InlineData("sum(1,2,3)", "6")] [InlineData("avg(2;4)", "3")] [InlineData("log(1000)", "3")] [InlineData("ln(e)", "1")] [InlineData("gcd(12, 18)", "6")] [InlineData("lcm(4, 6)", "12")] [InlineData("abs(-5 km)", "5 km")] [InlineData("root(27, 3)", "3")]
    public void Sums(string line, string want) => Assert.Equal(want, One(line));

    [Theory]
    [InlineData("200 + 10%", "220")] [InlineData("200 - 10%", "180")] [InlineData("200 × 10%", "20")] [InlineData("200 / 10%", "2,000")] [InlineData("10%", "10%")] [InlineData("10% + 5%", "15%")] [InlineData("50% × 50%", "25%")] [InlineData("10% of 200", "20")] [InlineData("10% on 200", "220")] [InlineData("10% off 200", "180")]
    [InlineData("20% off $50", "$40.00")] [InlineData("8% on €100", "€108.00")] [InlineData("5 + 10% of 200", "25")] [InlineData("100 + 5% + 5%", "110.25")] [InlineData("20 as a % of 50", "40%")] [InlineData("75 as % on 50", "50%")] [InlineData("40 as % off 50", "20%")] [InlineData("20 is what % of 50", "40%")]
    [InlineData("what % of 50 is 20", "40%")] [InlineData("20 is 10% of what", "200")] [InlineData("220 is 10% on what", "200")] [InlineData("180 is 10% off what", "200")] [InlineData("50 to 75 as %", "50%")] [InlineData("50 to 40 is what %", "-20%")] [InlineData("0.25 as %", "25%")] [InlineData("half of 90", "45")] [InlineData("1/3 of 90", "30")] [InlineData("a quarter of 2 km", "0.5 km")]
    [InlineData("$20 as % of $80", "25%")] [InlineData("500 m as % of 2 km", "25%")] [InlineData("5 kg as % of 2 km", "! kg and km don't go together")] [InlineData("sqrt(50%) ", "0.707106781187")]
    public void Percentages(string line, string want) => Assert.Equal(want, One(line));

    [Theory]
    [InlineData("5 km in miles", "3.10685596119 mi")] [InlineData("5 km + 300 m", "5.3 km")] [InlineData("1 m - 20 cm", "0.8 m")] [InlineData("12 inches to cm", "30.48 cm")] [InlineData("5 in cm", "12.7 cm")] [InlineData("5 in in cm", "12.7 cm")] [InlineData("5 in + 2 in", "7 in")] [InlineData("20 °C in °F", "68 °F")] [InlineData("212 F to C", "100 °C")] [InlineData("20 celsius in fahrenheit", "68 °F")] [InlineData("300 K in °C", "26.85 °C")] [InlineData("20 °C + 5 °C", "25 °C")]
    [InlineData("5 ft 10 in in cm", "177.8 cm")] [InlineData("5'10\" in cm", "177.8 cm")] [InlineData("5 feet and 3 inches in m", "1.6002 m")] [InlineData("1 h 30 min", "1 h 30 min")] [InlineData("1 h 30 min + 45 min", "2 h 15 min")] [InlineData("90 min in h", "1.5 h")] [InlineData("5400 s in h and min", "1 h 30 min")] [InlineData("90 min as time", "1 h 30 min")]
    [InlineData("3 m × 4 m", "12 m²")] [InlineData("3 m x 4 m", "12 m²")] [InlineData("2 m × 3 m × 4 m", "24 m³")] [InlineData("20 m² / 4 m", "5 m")] [InlineData("2 m × 50 cm", "1 m²")] [InlineData("(5 cm)^2", "25 cm²")] [InlineData("12 m² in sq ft", "129.166925001 ft²")] [InlineData("1 acre in m2", "4,046.8564224 m²")]
    [InlineData("100 km / 2 h", "50 km/h")] [InlineData("60 mph × 2 h", "120 mi")] [InlineData("60 km/h × 30 min", "30 km")] [InlineData("100 km/h in mph", "62.1371192237 mph")] [InlineData("10 m/s in km/h", "36 km/h")] [InlineData("300 km / 100 km/h", "3 h")] [InlineData("3 km per hour * 2 hours", "6 km")] [InlineData("10 km / 2 km", "5")]
    [InlineData("8 L/100km in mpg", "29.4018229167 mpg")] [InlineData("30 mpg in L/100 km", "7.84048611111 L/100 km")] [InlineData("500 km × 8 L/100km", "40 L")] [InlineData("2 kW × 3 h", "6 kWh")] [InlineData("100 W × 24 h in kWh", "2.4 kWh")] [InlineData("100 hp in kW", "74.5699871582 kW")] [InlineData("1 GB / 100 Mbit/s in s", "80 s")] [InlineData("700 MB / 10 MB/s", "70 s")] [InlineData("1 GiB in MB", "1,073.741824 MB")]
    [InlineData("180° in rad", "3.14159265359 rad")] [InlineData("2.4 GHz in MHz", "2,400 MHz")] [InlineData("70 kg + 5 lb in kg", "72.26796185 kg")] [InlineData("2 cups in ml", "473.176473 mL")] [InlineData("1 kg + 1 m", "! kg and m don't go together")] [InlineData("5 km in kg", "! km can't become kg")] [InlineData("5 km + 3", "8 km")] [InlineData("3 × 20 km/h", "60 km/h")] [InlineData("10 kg × 9.81 m/s² ", "98.1 N")]
    [InlineData("5 mW in W", "0.005 W")] [InlineData("5 MW in kW", "5,000 kW")] [InlineData("255 in hex", "0xFF")] [InlineData("10 in binary", "0b1010")] [InlineData("0xFF in decimal", "255")] [InlineData("0.125 as fraction", "1/8")] [InlineData("3.14159 to 2 decimals", "3.14")] [InlineData("2 to 2 decimals", "2.00")] [InlineData("17 to nearest 5", "15")] [InlineData("$12.30 rounded", "$12.00")] [InlineData("12.3 rounded up", "13")] [InlineData("1234.5 in scientific", "1.2345e3")]
    public void Units_and_conversions(string line, string want) => Assert.Equal(want, One(line));

    [Theory]
    [InlineData("$20 + $5.50", "$25.50")] [InlineData("20 € in USD", "$22.22")] [InlineData("$20 in EUR", "€18.00")] [InlineData("20 USD to CHF", "17.60 CHF")] [InlineData("€90 + $100", "€180.00")] [InlineData("$30/hour × 4 hours", "$120.00")] [InlineData("$30 an hour × 90 min", "$45.00")] [InlineData("20 €/m² × 30 m²", "€600.00")] [InlineData("0.30 €/kWh × 2 kW × 3 h", "€1.80")] [InlineData("$1200 per month × 12 months", "$14,400.00")]
    [InlineData("€100 / 3", "€33.33")] [InlineData("-$20", "-$20.00")] [InlineData("$3M", "$3,000,000.00")] [InlineData("1000 yen in dollars", "$6.67")] [InlineData("100 XOF in USD", "$0.17")] [InlineData("$100 / $25", "4")] [InlineData("$60 per 3 hours", "$20.00/h")] [InlineData("€0.002 × 1", "€0.002")]
    public void Money(string line, string want) => Assert.Equal(want, One(line));

    [Fact]
    public void Money_without_rates_works_until_two_currencies_meet()
    {
        string At(string s) { var r = NoteSheet.Work(s, null, Now)[0]; return r.Error ?? NoteFormat.Text(r.Value!); }
        Assert.Equal("€25.00", At("€20 + €5")); Assert.Equal("€80.00", At("€20/h × 4 h")); Assert.Equal("Exchange rates are needed for this", At("€20 in USD"));
    }

    [Theory]
    [InlineData("today", "2026-12-31")] [InlineData("today + 3 weeks", "2027-01-21")] [InlineData("tomorrow + 1 month", "2027-02-01")] [InlineData("31 Jan 2026 + 1 month", "2026-02-28")] [InlineData("Dec 24, 2026 - 10 days", "2026-12-14")] [InlineData("2026-03-05 + 90 days", "2026-06-03")] [InlineData("3/5/2026 + 1 year", "2027-03-05")] [InlineData("5.3.2026 + 1 day", "2026-03-06")] [InlineData("3 weeks ago", "2026-12-10")] [InlineData("2 days from now", "2027-01-02")]
    [InlineData("10 days before 24 Dec 2026", "2026-12-14")] [InlineData("2 weeks after March 1 2026", "2026-03-15")] [InlineData("next friday", "2027-01-01")] [InlineData("last monday", "2026-12-28")] [InlineData("today + 5", "2027-01-05")] [InlineData("May 5th 2027", "2027-05-05")]
    public void Days(string line, string want) { var r = NoteSheet.Work(line, null, Now, monthFirst: true)[0]; Assert.Null(r.Error); Assert.Equal(want, r.Value!.Date.ToString("yyyy-MM-dd")); }

    [Theory]
    [InlineData("24 Dec 2026 - 1 Dec 2026", "23 d")] [InlineData("days until 5 Jan 2027", "5 d")] [InlineData("days until 24 Dec", "358 d")] [InlineData("days until Jan 5", "5 d")] [InlineData("days since 24 Dec", "7 d")] [InlineData("weeks until 14 Jan 2027", "2 wk")] [InlineData("days since 24 Dec 2026", "7 d")] [InlineData("days between 1 Jan 2026 and 31 Dec 2026", "364 d")] [InlineData("months between 15 Jan 2026 and 15 Apr 2026", "3 mo")] [InlineData("from 1 Mar 2026 to 1 Apr 2026", "31 d")] [InlineData("1 Mar 2026 to 1 Apr 2026", "31 d")] [InlineData("1 Mar 2026 to 1 Apr 2026 in weeks", "4.42857142857 wk")]
    [InlineData("workdays between 1 Dec 2026 and 31 Dec 2026", "22 d")] [InlineData("business days until 7 Jan 2027", "5 d")] [InlineData("17:00 - 9:30", "7 h 30 min")] [InlineData("9:30 + 45 min", "10:15")] [InlineData("3:30 pm + 2 h", "17:30")] [InlineData("22:00 to 6:00", "8 h")] [InlineData("from 9 am to 5:30 pm", "8 h 30 min")] [InlineData("(17:00 - 9:30) × $20/h", "$150.00")] [InlineData("hours until 1 Jan 2027", "9.5 h")] [InlineData("today + today", "! Two dates can't be added")] [InlineData("days until 5 km", "! A date is needed there")]
    [InlineData("2026-12-31 14:00 + 30 h", "Fri 1 Jan 2027, 20:00")]
    public void Times(string line, string want) => Assert.Equal(want, One(line));

    [Theory]
    [InlineData("Lunch 12 + 8", "20")] [InlineData("Hotel: 3 nights × 120 €", "€360.00")] [InlineData("Hotel 3 nights × 120 €", "€360.00")] [InlineData("2 nights in Rome 240 €", "€240.00")] [InlineData("Drinks on Friday 30 €", "€30.00")] [InlineData("Groceries for 3 people 45", "45")] [InlineData("Paid $45 for 3 people", "$45.00")] [InlineData("Dinner in Rome: 2 people × 30 € each", "€60.00")] [InlineData("Cup of coffee 3 €", "€3.00")]
    [InlineData("100 widgets (blue)", "100")] [InlineData("Just some words", "")] [InlineData("Total cost of the house", "")] [InlineData("Meeting on Friday", "")] [InlineData("", "")] [InlineData("# Trip 2027", "")] [InlineData("// 5 + 5", "")] [InlineData("5 + 5 // ten", "10")] [InlineData("\"3 rooms\" 200", "200")] [InlineData("iPhone15 999 $", "$999.00")] [InlineData("5 +", "5")] [InlineData("(5 + 3", "8")] [InlineData("March 20 €", "€20.00")] [InlineData("see https://example.com/5", "5")]
    [InlineData("Rent for May 300", "300")] [InlineData("Flour 2 kg", "2 kg")] [InlineData("It's a lovely day", "")] [InlineData("Temperature -5", "-5")]
    public void Words_around_sums(string line, string want) => Assert.Equal(want, One(line));

    static string[] Sheet(string text) => NoteSheet.Work(text, Rates, Now).Select(r => r.Error is { } e ? "! " + e : r.Value is { } v ? NoteFormat.Text(v) : "").ToArray();

    [Fact]
    public void Variables_and_totals()
    {
        Assert.Equal(["$1,200.00", "$80.00", "$1,280.00", "", "3", "$426.67"], Sheet("rent = $1200\npower: $80\ntotal\n\npeople = 3\nline 3 / people"));
        Assert.Equal(["5", "3", "15", "6", "21"], Sheet("price = 5\ntax rate = 3\nprice × tax rate\nprice += 1\nprev + 15"));
        Assert.Equal(["10", "20", "15", "30"], Sheet("10\n20\naverage\ngrand total")); Assert.Equal(["1", "2", "3", "", "4", "5", "9", "12"], Sheet("1\n2\nsum\n\n4\n5\nsubtotal\ngrand total"));
        Assert.Equal(["", "2", "4", "3", "", "7", "7"], Sheet("# Food\n2\n4\naverage\n# Travel\n7\nTotal:")); Assert.Equal(["3 km", "500 m", "3.5 km"], Sheet("3 km\n500 m\nsum")); Assert.Equal(["3 km", "5 kg", "! km and kg don't go together"], Sheet("3 km\n5 kg\nsum"));
        Assert.Equal(["7", "3", "1", "3", "3"], Sheet("7\n3\n1\ncount\nline 2")); Assert.Equal(["7", "3", "1", "3"], Sheet("7\n3\n1\nmedian")); Assert.Equal(["10", "14", "20"], Sheet("x = 10\nx + 4\n2x"));
    }

    [Fact]
    public void Lines_that_cannot_be_answered_say_why()
    {
        Assert.Equal("! Line 5 isn't above this one", Sheet("line 5")[0]); Assert.Equal("! A line can't use its own answer", Sheet("line 1")[0]); Assert.Equal("! Line 1 has no answer", Sheet("hello\nline 1")[1]); Assert.Equal("! There is no answer above this line", Sheet("prev × 2")[0]); Assert.Equal("! There is no \"cost\" above this line", Sheet("cost += 2")[0]); Assert.Equal("! That is too big", Sheet("10^400")[0]);
    }

    [Fact]
    public void References_follow_their_lines()
    {
        Assert.Equal("new\n1\n2\nline 3 + line 2", NoteSheet.MoveReferences("1\n2\nline 2 + line 1", "new\n1\n2\nline 2 + line 1")); Assert.Equal("1\n2\nline 1\nnew", NoteSheet.MoveReferences("1\n2\nline 1", "1\n2\nline 1\nnew")); Assert.Equal("2\nline 1", NoteSheet.MoveReferences("1\n2\nline 2", "2\nline 2"));
        Assert.Equal("Rent 5 = 5\nhello\n5 + 5 = 10", NoteSheet.WithAnswers("Rent 5\nhello\n5 + 5 =", NoteSheet.Work("Rent 5\nhello\n5 + 5 =", null, Now)));
    }

    /// <summary>What the calculator writes on its tape can be read again as a sum.</summary>
    [Fact]
    public void The_calculators_own_sums_can_be_edited()
    {
        string Back(Action<CalculatorBrain> keys) { var b = new CalculatorBrain(); string e = ""; CalcValue v = 0; b.Computed += (x, r) => (e, v) = (x, r); keys(b); b.Equals(); var got = NoteMath.Calculate(e, new NoteContext(), out var err); Assert.True(got is not null, e + " → " + err); Assert.Equal(CalcFormat.Format(v), CalcFormat.Format(got!.Bare)); return e; }
        Back(b => { b.Digit(2); b.Binary(CalcOp.Add); b.Digit(3); b.Binary(CalcOp.Multiply); b.Digit(4); }); Assert.Equal("200 + 10%", Back(b => { b.Digits("200"); b.Binary(CalcOp.Add); b.Digits("10"); b.Percent(); }));
        Back(b => { b.Digit(8); b.Binary(CalcOp.Root); b.Digit(3); }); Back(b => { b.Digit(8); b.Binary(CalcOp.LogBase); b.Digit(2); }); Back(b => { b.Digit(8); b.Binary(CalcOp.EE); b.Digit(2); }); Back(b => { b.OpenParen(); b.Digit(8); b.Binary(CalcOp.Add); b.Digit(2); b.CloseParen(); b.Apply(CalcFunc.Square); b.Binary(CalcOp.Add); b.Digit(1); });
        foreach (var f in Enum.GetValues<CalcFunc>()) { if (f == CalcFunc.Acosh) continue; Back(b => { b.Point(); b.Digit(5); b.Apply(f); b.Binary(CalcOp.Add); b.Digit(1); }); }
        Back(b => { b.Digit(5); b.ToggleSign(); b.Binary(CalcOp.Multiply); b.Enter(CalcMath.Pi, "π"); });
    }

    [Theory]
    [InlineData("2+", false)] [InlineData("hello", false)] [InlineData("3 apples", false)] [InlineData("12*(3+4)", true)] [InlineData("$20", true)] [InlineData("sin(30) + √16", true)] [InlineData("200+10%", true)]
    public void The_calculator_takes_only_whole_sums(string s, bool ok) => Assert.Equal(ok, NoteMath.Calculate(s, new NoteContext(), out _) is not null);

    [Fact]
    public void Long_sheets_are_quick()
    {
        var text = string.Join('\n', Enumerable.Range(0, 1000).Select(i => i % 10 == 9 ? "sum" : $"Item {i} for {i % 7} people on Friday {i} € + 5%")); var t = System.Diagnostics.Stopwatch.StartNew(); NoteSheet.Work(text, Rates, Now); t.Restart(); var r = NoteSheet.Work(text, Rates, Now); Assert.Equal(1000, r.Count); Assert.True(t.ElapsedMilliseconds < 1500, t.ElapsedMilliseconds + " ms");
    }

    [Theory]
    [InlineData("a = 5\nline 1 × 2", "\na = 5\nline 1 × 2", "\na = 5\nline 2 × 2")]
    [InlineData("# Ta = 5\nline 1 × 2", "# T\na = 5\nline 1 × 2", "# T\na = 5\nline 2 × 2")]
    [InlineData("a = 5\nline 1 × 2", "a = 5\n\nline 1 × 2", "a = 5\n\nline 1 × 2")]
    [InlineData("1\n2\nline 1 + line 2", "1\n9\n2\nline 1 + line 2", "1\n9\n2\nline 1 + line 3")]
    public void Breaking_a_line_keeps_the_references(string before, string after, string want) => Assert.Equal(want, NoteSheet.MoveReferences(before, after));
}
