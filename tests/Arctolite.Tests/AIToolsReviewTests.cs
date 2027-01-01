using System.Diagnostics;
using System.Globalization;
using System.Text;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.AI.Tools;

namespace Arctolite.Tests;

/// <summary>Review fixes for the built-in tools: cultures, DST, ReDoS on forced long input, local file access.</summary>
[Collection("tool-http")]
public class AIToolsReviewTests
{
    static T InCulture<T>(string name, Func<T> f)
    {
        var (c, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
        try { return f(); }
        finally { CultureInfo.CurrentCulture = c; CultureInfo.CurrentUICulture = ui; }
    }

    static ToolOutput RunIn(string culture, IAITool tool, string q, ToolContext? ctx = null) =>
        InCulture(culture, () => tool.RunAsync(q, ctx ?? ToolFixtures.Context(), CancellationToken.None).GetAwaiter().GetResult()) ?? throw new Xunit.Sdk.XunitException("no output for " + q);

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("en-US")]
    public void Decimal_comma_is_not_read_as_thousands(string culture)
    {
        Assert.Contains("= 3.5", RunIn(culture, new CalculatorTool(), "what is 1,5 + 2").Text);
        Assert.Contains("= 2,500 g", RunIn(culture, new UnitConvertTool(), "convert 2,5 kg to g").Text);
        Assert.Contains("= 0.375", RunIn(culture, new PercentTool(), "15% of 2,5").Text);
        Assert.Contains("= 1,235", RunIn(culture, new CalculatorTool(), "what is 1,234.5 + 0.5").Text);
    }

    [Fact]
    public void Thousands_grouping_still_works()
    {
        Assert.Contains("= 1,235", RunIn("en-US", new CalculatorTool(), "what is 1,234 + 1").Text);
        Assert.Equal("1000000", InCulture("de-DE", () => Amounts.Invariant("1.000.000")));
        Assert.Equal("1234.5", InCulture("de-DE", () => Amounts.Invariant("1.234,5")));
        Assert.Equal("1.500", InCulture("de-DE", () => Amounts.Invariant("1,500")));
        Assert.Equal("1500", InCulture("en-US", () => Amounts.Invariant("1,500")));
    }

    [Fact]
    public void Bmi_reads_decimal_commas()
    {
        var o = RunIn("de-DE", new BmiTool(), "bmi 72,5 kg 1,78 m");
        Assert.Contains("BMI 22,9", o.Text);
    }

    [Fact]
    public async Task Currency_amount_with_decimal_comma()
    {
        ToolCache.Clear(); ToolHttp.Reset();
        var h = new FakeHandler();
        h.Routes["api.frankfurter.app"] = _ => ToolFixtures.Text(ToolFixtures.Read("frankfurter.json"));
        var ctx = ToolFixtures.Context(new HttpClient(h));
        var (c, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var o = await ToolFixtures.Run(new CurrencyTool(), "2,5 usd to eur", ctx);
            Assert.StartsWith("2.5 USD =", o.Text);
        }
        finally { CultureInfo.CurrentCulture = c; CultureInfo.CurrentUICulture = ui; }
    }

    [Theory]
    [InlineData("de-DE", "12,5", 12.5)]
    [InlineData("de-DE", "1.234,5", 1234.5)]
    [InlineData("fr-FR", "1\u202F234,5", 1234.5)]
    [InlineData("fr-FR", "1\u00A0234,5 €", 1234.5)]
    [InlineData("en-US", "1,234.5", 1234.5)]
    [InlineData("en-US", "$1,234", 1234)]
    public void Csv_numbers_in_local_formats(string culture, string cell, double expected)
    {
        Assert.True(InCulture(culture, () => (DataTable.TryNumber(cell, out var v), v)) is (true, var got) && Math.Abs(got - expected) < 1e-9, cell);
    }

    [Fact]
    public void Time_difference_card_keeps_am_pm_in_any_culture()
    {
        var o = RunIn("ja-JP", new TimeZoneTool(), "time difference between Paris and Tokyo");
        Assert.Contains("4:00 PM", o.Markdown);
        Assert.DoesNotContain("午", o.Markdown);
    }

    [Fact]
    public void Sun_and_age_dates_are_english_in_any_culture()
    {
        var o = RunIn("de-DE", new DateTool(), "how old is someone born on 1990-05-12");
        Assert.DoesNotContain("Samstag", o.Markdown + o.Text);
        Assert.DoesNotContain("Dienstag", o.Markdown + o.Text);
        Assert.Contains("(Wednesday)", o.Markdown); // next birthday, 12 May 2027
    }

    [Fact]
    public void Moon_phase_times_follow_daylight_saving_changes()
    {
        // From before the autumn clock change, a phase after it is shown in the offset it will have then.
        var local = TimeZoneInfo.Local;
        var nowUtc = new DateTime(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
        var now = new DateTimeOffset(nowUtc).ToOffset(local.GetUtcOffset(nowUtc));
        var ctx = ToolFixtures.Context() with { Now = now };
        var o = new MoonTool().RunAsync("when is the next full moon", ctx, CancellationToken.None).GetAwaiter().GetResult()!;
        foreach (var phase in Enum.GetValues<Astro.Phase>())
        {
            var t = Astro.Next(phase, nowUtc);
            Assert.Contains(TimeZoneInfo.ConvertTimeFromUtc(t, local).ToString("ddd d MMM yyyy, HH:mm", CultureInfo.InvariantCulture), o.Markdown);
        }
    }

    [Fact]
    public void Loan_and_bmi_numbers_are_invariant()
    {
        var o = RunIn("de-DE", new LoanTool(), "mortgage payment on $350k at 6.5% for 30 years");
        Assert.Contains("6.5% a year", o.Text);
        Assert.Contains("30 years (360 payments)", o.Text);
    }

    // ------------------------------------------------------------------ local files

    [Fact]
    public async Task Hash_refuses_device_files()
    {
        if (OperatingSystem.IsWindows()) return;
        var o = await new HashTool().RunAsync("sha256 of /dev/zero", ToolFixtures.Context(), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(o);
        Assert.DoesNotContain("bytes)", o!.Text); // hashed as the text "/dev/zero", not read from the device
        Assert.Null(HashTool.LocalFile("/dev/zero"));
        Assert.Null(HashTool.LocalFile("/dev/urandom"));
    }

    [Fact]
    public void Hash_refuses_network_and_device_paths()
    {
        Assert.Null(HashTool.LocalFile(@"\\attacker.example\share\file.txt"));
        Assert.Null(HashTool.LocalFile(@"\\.\PhysicalDrive0"));
        Assert.Null(HashTool.LocalFile(@"\\?\C:\Windows\win.ini"));
        Assert.Null(HashTool.LocalFile("//attacker.example/share/file.txt"));
    }

    [Fact]
    public async Task Hash_still_reads_an_ordinary_file()
    {
        var path = Path.Combine(Path.GetTempPath(), "arctolite-hash-" + Guid.NewGuid().ToString("N") + ".txt");
        await File.WriteAllTextAsync(path, "hello");
        try
        {
            var o = await ToolFixtures.Run(new HashTool(), "sha256 of " + path);
            Assert.Contains("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", o.Text);
            Assert.Contains("(5 bytes)", o.Text);
        }
        finally { File.Delete(path); }
    }

    // ------------------------------------------------------------------ long forced input (ReDoS)

    public static IEnumerable<object[]> LongInputs() => new (string Tool, string Prefix, string Repeat)[]
    {
        ("sci", "standard deviation of 4, 8, 15, 16, 23, 42 ", "1  "),
        ("loan", "", " "),
        ("roman", "", "1 "),
        ("site", "", "1."),
        ("quake", "", "in "),
        ("place", "how far is Paris from Berlin ", "1 "),
    }.Select(x => new object[] { x.Tool, x.Prefix, x.Repeat });

    [Theory]
    [MemberData(nameof(LongInputs))]
    public async Task Forced_tools_stay_fast_on_long_input(string key, string prefix, string repeat)
    {
        ToolCache.Clear(); ToolHttp.Reset();
        var tool = BuiltInTools.Create().First(t => t.Key == key);
        var sb = new StringBuilder(prefix);
        while (sb.Length < 50_000) sb.Append(repeat);
        sb.Append("!x?");
        var sw = Stopwatch.StartNew();
        var run = Task.Run(async () => { try { await tool.RunAsync(sb.ToString(), ToolFixtures.Context(), CancellationToken.None); } catch (Exception) { } });
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(sw.ElapsedMilliseconds < 1000, $"{key} took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Place_finder_stays_fast_on_long_input()
    {
        // Weather, air quality, sunrise and earthquakes read the place with this pattern.
        var sw = Stopwatch.StartNew();
        Places.PlaceIn(string.Concat(Enumerable.Repeat("1 ", 25_000)) + "!x?");
        Places.PlaceIn(string.Concat(Enumerable.Repeat("in ", 17_000)) + "!x?");
        Assert.True(sw.ElapsedMilliseconds < 300, $"{sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Statistics_list_with_extra_spaces_is_fast_and_right()
    {
        var sb = new StringBuilder("mean of ");
        for (int i = 0; i < 499; i++) sb.Append("1   ");
        sb.Append("x");
        var sw = Stopwatch.StartNew();
        new ScientificTool().Match(sb.ToString());
        Assert.True(sw.ElapsedMilliseconds < 500, $"{sw.ElapsedMilliseconds} ms");
        Assert.Contains("Mean of 3 values =\n\n**2**", RunIn("en-US", new ScientificTool(), "mean of 1  2 ,  3").Markdown);
    }
}
