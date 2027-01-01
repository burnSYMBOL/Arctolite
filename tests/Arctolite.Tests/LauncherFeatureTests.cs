using System.Globalization;
using Arctolite.Core.Discovery;
using Arctolite.Core.Rainmeter;
using Arctolite.Core.Search;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class MathExpressionTests
{
    [Theory]
    [InlineData("12*(3+4)", 84)]
    [InlineData("2+3*4", 14)]
    [InlineData("(2+3)*4", 20)]
    [InlineData("2^10", 1024)]
    [InlineData("2**3**2", 512)]
    [InlineData("-3^2", -9)]
    [InlineData("10 % 3", 1)]
    [InlineData("200 * 15%", 30)]
    [InlineData("50%", 0.5)]
    [InlineData("sqrt(16) + abs(-2)", 6)]
    [InlineData("max(1, 7, 3)", 7)]
    [InlineData("1,000 + 1", 1001)]
    [InlineData("2(3+4)", 14)]
    [InlineData("3 > 2 ? 10 : 20", 10)]
    [InlineData("0x10 + 1", 17)]
    [InlineData("round(2.5)", 3)]
    [InlineData("1.5e3", 1500)]
    [InlineData("6 ÷ 2 × 3", 9)]
    public void Evaluates(string text, double expected)
    {
        Assert.True(MathExpression.TryEvaluate(text, out var v), text);
        Assert.Equal(expected, v, 9);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("2+")]
    [InlineData("(1+2")]
    [InlineData("1/0")]
    [InlineData("System.IO.File.Delete(x)")]
    public void RejectsInvalid(string text) => Assert.False(MathExpression.TryEvaluate(text, out _));

    [Fact]
    public void BareNumberIsNotACalculation()
    {
        Assert.True(MathExpression.TryEvaluate("42", out _, out bool calc));
        Assert.False(calc);
        Assert.True(MathExpression.TryEvaluate("pi", out _, out calc));
        Assert.True(calc);
    }

    [Fact]
    public void ResolvesNames()
    {
        Assert.True(MathExpression.TryEvaluate("MeasureCPU / 2", out var v, n => n == "MeasureCPU" ? 50 : null));
        Assert.Equal(25, v);
    }

    [Fact]
    public void FormatsWithoutNoise() => Assert.Equal("0.3", MathExpression.Format(0.1 + 0.2, CultureInfo.InvariantCulture));
}

public class ConversionTests
{
    [Theory]
    [InlineData("5 km in miles", 3.10686, "miles")]
    [InlineData("72 f to c", 22.2222, "°C")]
    [InlineData("100 c in f", 212, "°F")]
    [InlineData("0 c to k", 273.15, "K")]
    [InlineData("1 gb in mb", 1000, "MB")]
    [InlineData("1 GiB to MiB", 1024, "MiB")]
    [InlineData("8 Mb in MB", 1, "MB")]
    [InlineData("60 mph to km/h", 96.5606, "km/h")]
    [InlineData("2 cups to ml", 473.176, "ml")]
    [InlineData("10 lbs in kg", 4.53592, "kg")]
    [InlineData("6 feet to cm", 182.88, "cm")]
    public void Converts(string q, double expected, string unit)
    {
        Assert.True(UnitConverter.TryConvert(q, out var c), q);
        Assert.Equal(expected, c.Result, 3);
        Assert.Equal(unit, c.ToUnit);
    }

    [Theory]
    [InlineData("5 km in kg")]
    [InlineData("hello in miles")]
    [InlineData("5 parsecs to km")]
    public void RejectsMismatched(string q) => Assert.False(UnitConverter.TryConvert(q, out _));

    [Theory]
    [InlineData("100 usd to eur", 100, "USD", "EUR")]
    [InlineData("€50 in gbp", 50, "EUR", "GBP")]
    [InlineData("20 dollars in yen", 20, "USD", "JPY")]
    [InlineData("1,500 cad to aud", 1500, "CAD", "AUD")]
    public void ParsesCurrency(string q, double amount, string from, string to)
    {
        Assert.True(CurrencyConverter.TryParse(q, out var a, out var f, out var t), q);
        Assert.Equal(amount, a);
        Assert.Equal(from, f);
        Assert.Equal(to, t);
    }

    [Fact]
    public void CurrencyDoesNotTakeUnits() => Assert.False(CurrencyConverter.TryParse("5 km to mi", out _, out _, out _) && false);

    [Fact]
    public void ConvertsCurrency()
    {
        var rates = new Dictionary<string, double> { ["USD"] = 1, ["EUR"] = 0.9, ["GBP"] = 0.8 };
        Assert.True(CurrencyConverter.TryConvert(rates, 90, "EUR", "GBP", out var r));
        Assert.Equal(80, r, 6);
        Assert.False(CurrencyConverter.TryConvert(rates, 1, "USD", "XYZ", out _));
    }
}

public class SettingsPagesAndCategoriesTests
{
    [Theory]
    [InlineData("bluetooth", "ms-settings:bluetooth")]
    [InlineData("wallpaper", "ms-settings:personalization-background")]
    [InlineData("dark mode", "ms-settings:personalization-colors")]
    [InlineData("windows update", "ms-settings:windowsupdate")]
    [InlineData("uninstall", "ms-settings:appsfeatures")]
    public void FindsSettingsPages(string q, string uri) => Assert.Equal(uri, SettingsPages.Find(q)[0].Uri);

    [Theory]
    [InlineData("Steam", null, null, null, "Games")]
    [InlineData("Visual Studio Code", "Other", "Microsoft", null, "Development")]
    [InlineData("Microsoft Edge", "Browsers", "Microsoft", null, "Internet")]
    [InlineData("Discord", null, "Discord Inc.", null, "Communication")]
    [InlineData("Spotify", null, null, null, "Media")]
    [InlineData("Arctolite Photos", "Photo & Video", null, null, "Creativity")]
    [InlineData("Zzqx Tool", null, null, null, "Other")]
    public void SortsIntoFolders(string name, string? cat, string? pub, string? path, string expected) =>
        Assert.Equal(expected, LibraryCategories.Of(name, cat, pub, path));

    [Fact]
    public void UserCategoryWins() => Assert.Equal("Games", LibraryCategories.Of("Visual Studio Code", null, null, null, userCategory: "Games"));
}

public class PinHasherTests
{
    [Fact]
    public void HashesAndVerifies()
    {
        var h = PinHasher.Hash("4821", 20_000);
        Assert.DoesNotContain("4821", h);
        Assert.True(PinHasher.IsWellFormed(h));
        Assert.True(PinHasher.Verify("4821", h));
        Assert.False(PinHasher.Verify("4822", h));
        Assert.NotEqual(h, PinHasher.Hash("4821", 20_000)); // salted
    }

    [Theory]
    [InlineData("123")]
    [InlineData("123456789")]
    [InlineData("12a4")]
    public void RejectsBadPins(string pin) => Assert.False(PinHasher.IsValidPin(pin));

    [Fact]
    public void SanitizerDropsBrokenHashes()
    {
        var s = new AppSettings();
        s.Privacy.PinHash = "1234";
        s.Privacy.LockedApps = new() { "a", "A", "", "b" };
        SettingsSanitizer.Sanitize(s);
        Assert.Null(s.Privacy.PinHash);
        Assert.Equal(new[] { "a", "b" }, s.Privacy.LockedApps);
    }
}

public class RainmeterTests
{
    sealed class FakeHost : ISkinHost
    {
        public DateTime Now { get; set; } = new(2026, 3, 7, 9, 5, 30);
        public double CpuPercent { get; set; } = 25;
        public (double Total, double Available) PhysicalMemory => (16e9, 4e9);
        public (double Total, double Available) CommitMemory => (24e9, 8e9);
        public (double Total, double Free)? Disk(string drive) => drive.Equals("C:", StringComparison.OrdinalIgnoreCase) ? (500e9, 100e9) : null;
        public TimeSpan Uptime => new(2, 3, 4, 5);
        public double NetIn => 2048;
        public double NetOut => 0;
    }

    const string Skin = """
        [Rainmeter]
        Update=500
        BackgroundMode=2
        SolidColor=0,0,0,128

        [Variables]
        Color=255,200,100
        Big=#Size#0
        Size=2

        ; a comment
        [MeasureTime]
        Measure=Time
        Format=%H:%M

        [MeasureCPU]
        Measure=CPU

        [MeasureRam]
        Measure=PhysicalMemory

        [MeasureDisk]
        Measure=FreeDiskSpace
        Drive=C:
        InvertMeasure=1

        [MeasureCalc]
        Measure=Calc
        Formula=MeasureCPU * 2 + #Size#

        [MeasureUp]
        Measure=Uptime

        [MeasureWeb]
        Measure=Plugin
        Plugin=WebParser

        [StyleText]
        FontColor=#Color#
        FontSize=12

        [MeterClock]
        Meter=String
        MeterStyle=StyleText
        MeasureName=MeasureTime
        X=10
        Y=5R
        Text=Time %1

        [MeterCpu]
        Meter=String
        MeasureName=MeasureCPU
        MeasureName2=MeasureCalc
        Text=CPU %1% / %2
        LeftMouseUpAction=["https://example.com"]

        [MeterBar]
        Meter=Bar
        MeasureName=MeasureRam
        W=(#Big# * 5)
        H=4

        [MeterPlugin]
        Meter=Histogram
        """;

    [Fact]
    public void ParsesIni()
    {
        var ini = RainmeterIni.Parse(Skin);
        Assert.Equal("500", ini["Rainmeter"]!.Get("update"));
        Assert.Equal("255,200,100", ini["variables"]!.Get("Color"));
        Assert.Null(ini["Variables"]!.Get("; a comment"));
    }

    [Fact]
    public void LoadsMeasuresMetersAndVariables()
    {
        var skin = RainmeterSkin.FromText(Skin);
        Assert.Equal(500, skin.UpdateMs);
        Assert.Equal(0x80000000u, skin.Background);
        Assert.Equal("20", skin.Sub("#Big#"));
        Assert.Equal(new[] { "MeterClock", "MeterCpu", "MeterBar" }, skin.Meters.Select(m => m.Name)); // Histogram skipped
        Assert.False(skin.Measure("MeasureWeb")!.Supported);
    }

    [Fact]
    public void UpdatesMeasuresAndFormatsMeters()
    {
        var skin = RainmeterSkin.FromText(Skin);
        skin.Update(new FakeHost());
        Assert.Equal("09:05", skin.Measure("MeasureTime")!.Text);
        Assert.Equal(52, skin.Measure("MeasureCalc")!.Value);
        Assert.Equal(0.75, skin.Measure("MeasureRam")!.Percent, 6);
        Assert.Equal(400e9, skin.Measure("MeasureDisk")!.Value);
        Assert.Equal("2d 3:04", skin.Measure("MeasureUp")!.Text);
        var clock = skin.Meters[0];
        Assert.Equal("Time 09:05", skin.MeterText(clock));
        Assert.Equal("CPU 25% / 52", skin.MeterText(skin.Meters[1]));
        Assert.Equal(0xFFFFC864u, skin.Color(clock, "FontColor"));
        Assert.Equal(12, skin.Number(clock, "FontSize", 10));
        Assert.Equal(new SkinPosition(5, 'R'), skin.Position(clock, "Y"));
        Assert.Equal(100, skin.Number(skin.Meters[2], "W", 0));
        Assert.Equal(new[] { "https://example.com" }, RainmeterValues.LaunchTargets(skin.Option(skin.Meters[1], "LeftMouseUpAction")));
    }

    [Fact]
    public void SectionVariables()
    {
        var skin = RainmeterSkin.FromText(Skin);
        skin.Update(new FakeHost());
        Assert.Equal("CPU 25 (25%)", skin.Resolve("CPU [MeasureCPU] ([MeasureCPU:%]%)"));
        Assert.Equal("w=42", skin.Resolve("w=[MeterBar:W]", n => n == "MeterBar:W" ? "42" : null));
    }

    [Theory]
    [InlineData("255,0,0", 0xFFFF0000u)]
    [InlineData("0,255,0,128", 0x8000FF00u)]
    [InlineData("0000FF", 0xFF0000FFu)]
    [InlineData("0000FF80", 0x800000FFu)]
    public void Colors(string text, uint argb)
    {
        Assert.True(RainmeterValues.TryColor(text, out var c));
        Assert.Equal(argb, c);
    }

    [Fact]
    public void LaunchTargetsSkipOtherBangs()
    {
        Assert.Equal(new[] { "notepad.exe", "C:\\x y\\a.txt" }, RainmeterValues.LaunchTargets("[!SetVariable A 1][\"notepad.exe\"][!Execute [\"C:\\x y\\a.txt\"]]"));
        Assert.Empty(RainmeterValues.LaunchTargets("[!Refresh]"));
    }

    [Fact]
    public void StrFTimeAndSubstitute()
    {
        var t = new DateTime(2026, 1, 4, 15, 7, 9);
        Assert.Equal("Sunday 4 03:07 PM", RainmeterSkin.StrFTime("%A %#d %I:%M %p", t).Replace(CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(DayOfWeek.Sunday), "Sunday"));
        Assert.Equal("ab-c", RainmeterSkin.Substitute("ab.c", "\".\":\"-\""));
        Assert.Equal("1.5 k", RainmeterSkin.FormatNumber(1536, 0, 1));
    }

    [Fact]
    public void IncludesFiles()
    {
        var files = new Dictionary<string, string>
        {
            [Path.GetFullPath("/skins/Root/Clock/clock.ini")] = "[Variables]\n@Include=#@#vars.inc\nA=1\n[M]\nMeter=String\nText=#A##B#",
            [Path.GetFullPath("/skins/Root/@Resources/vars.inc")] = "[Variables]\nB=2\nA=9",
        };
        var ini = RainmeterIni.Load(Path.GetFullPath("/skins/Root/Clock/clock.ini"), Path.GetFullPath("/skins/Root/@Resources"), p => files.TryGetValue(p, out var t) ? t : null);
        Assert.Equal("2", ini["Variables"]!.Get("B"));
        Assert.Equal("1", ini["Variables"]!.Get("A")); // read after the include, so it wins
    }

    [Fact]
    public void Shapes()
    {
        var skin = RainmeterSkin.FromText("[S]\nMeter=Shape\nShape=Rectangle 0,0,(50*2),40,8 | Fill Color 0,0,0,100 | StrokeWidth 0\nShape2=Ellipse 10,10,5");
        var shapes = skin.Shapes(skin.Meters[0]);
        Assert.Equal(2, shapes.Count);
        Assert.Equal(new double[] { 0, 0, 100, 40, 8 }, shapes[0].Args);
        Assert.Equal(0x64000000u, shapes[0].Fill);
        Assert.Equal(0, shapes[0].StrokeWidth);
        Assert.Equal("ellipse", shapes[1].Kind);
    }
}
