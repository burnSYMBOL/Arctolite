using System.Diagnostics;
using System.Text.Json;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.AI.Tools;
using Arctolite.Core.Apps.Weather;
using Arctolite.UI.Apps.AI.Suite;
using Xunit;

namespace Arctolite.Tests;

/// <summary>The 2.2 final pass: licence credits on cards and pictures, and small tool fixes.</summary>
[Collection("tool-http")]
public class AIFinalPassTests
{
    static (FakeHandler Handler, ToolContext Ctx) Fake(AISettings? s = null)
    {
        ToolCache.Clear();
        ToolHttp.Reset();
        var h = new FakeHandler();
        h.Routes["geocoding-api.open-meteo.com"] = _ => ToolFixtures.Text(ToolFixtures.Read("openmeteo_geocode.json"));
        return (h, ToolFixtures.Context(new HttpClient(h), s));
    }

    [Fact]
    public async Task Weather_cards_credit_open_meteo_with_a_link()
    {
        var (h, ctx) = Fake();
        h.Routes["api.open-meteo.com"] = _ => ToolFixtures.Text(ToolFixtures.Read("openmeteo_forecast.json"));
        var w = await ToolFixtures.Run(new WeatherTool(), "weather in Paris tomorrow", ctx);
        Assert.Contains("[Weather data by Open-Meteo.com](https://open-meteo.com/) (CC BY 4.0)", w.Markdown);

        var f = new Forecast { Temp = 4.2, Code = 61 };
        var mine = HomeWeatherTool.Describe(new WeatherLocation { Id = "p1", Name = "Leeds" }, f, false);
        Assert.Contains(ForecastParser.AttributionMarkdown, mine.Markdown);
    }

    [Fact]
    public async Task Wikipedia_and_dictionary_cards_name_their_licences()
    {
        var (h, ctx) = Fake();
        h.Routes["en.wikipedia.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("wikipedia.json"));
        h.Routes["api.dictionaryapi.dev"] = _ => ToolFixtures.Text(ToolFixtures.Read("dictionary.json"));
        var w = await ToolFixtures.Run(new WikipediaTool(), "who is Ada Lovelace", ctx);
        Assert.Contains("Text from Wikipedia, [CC BY-SA 4.0]", w.Markdown);
        var d = await ToolFixtures.Run(new DictionaryTool(), "define serendipity", ctx);
        Assert.Contains("Wiktionary", d.Markdown);
        Assert.Contains("CC BY-SA", d.Markdown);
    }

    [Fact]
    public async Task Sun_card_credits_the_place_lookup_it_used()
    {
        var (h, ctx) = Fake();
        var viaOpenMeteo = await ToolFixtures.Run(new SunTool(), "sunset in Paris", ctx);
        Assert.Contains("Open-Meteo.com", viaOpenMeteo.Markdown);
        Assert.Contains("GeoNames", viaOpenMeteo.Markdown);

        // Open-Meteo finds nothing: Nominatim (OpenStreetMap) does.
        (h, ctx) = Fake();
        h.Routes["geocoding-api.open-meteo.com"] = _ => ToolFixtures.Text("{}");
        h.Routes["nominatim.openstreetmap.org"] = _ => ToolFixtures.Text("""[{"lat":"48.85","lon":"2.35","name":"Paris","display_name":"Paris, France","address":{"country_code":"fr","country":"France"}}]""");
        var viaOsm = await ToolFixtures.Run(new SunTool(), "sunset in Paris", ctx);
        Assert.Contains("© [OpenStreetMap contributors]", viaOsm.Markdown);

        // Coordinates typed in need no lookup and get no credit.
        var typed = await ToolFixtures.Run(new SunTool(), "when is sunset", ToolFixtures.Context(settings: new AISettings { HomePlace = "Paris|48.8566|2.3522" }));
        Assert.DoesNotContain("Place lookup", typed.Markdown);
    }

    [Fact]
    public void Stack_exchange_sources_carry_their_licence()
    {
        Assert.Equal("Stack Exchange, CC BY-SA · How do I…", FocusSources.WithCredit("https://stackoverflow.com/questions/1/x", "How do I…"));
        Assert.Equal("Stack Exchange, CC BY-SA", FocusSources.WithCredit("https://superuser.com/q/2", null));
        Assert.StartsWith("Stack Exchange", FocusSources.WithCredit("https://unix.stackexchange.com/questions/3", "x"));
        Assert.Equal("x", FocusSources.WithCredit("https://example.com/stackoverflow.com", "x"));
        Assert.Equal("x", FocusSources.WithCredit("https://notstackoverflow.com/q/1", "x"));
        var once = FocusSources.WithCredit("https://stackoverflow.com/q/1", "x");
        Assert.Equal(once, FocusSources.WithCredit("https://stackoverflow.com/q/1", once));
    }

    [Fact]
    public void Picture_credits_from_commons_and_openverse()
    {
        const string commons = """
        {"query":{"pages":[{"index":1,"title":"File:Owl_in_a_tree.jpg","imageinfo":[{"url":"https://upload.wikimedia.org/a/owl.jpg","thumburl":"https://upload.wikimedia.org/a/330px-owl.jpg",
          "descriptionurl":"https://commons.wikimedia.org/wiki/File:Owl_in_a_tree.jpg","width":800,"height":600,"mime":"image/jpeg",
          "extmetadata":{"Artist":{"value":"<a href=\"//commons.wikimedia.org/wiki/User:Jane\">Jane Doe</a>"},"LicenseShortName":{"value":"CC BY-SA 4.0"}}}]},
          {"index":2,"title":"File:Bare.png","imageinfo":[{"url":"https://upload.wikimedia.org/b.png","thumburl":"https://upload.wikimedia.org/tb.png","descriptionurl":"https://commons.wikimedia.org/wiki/File:Bare.png","width":1,"height":1,"mime":"image/png"}]}]}}
        """;
        var c = FocusSources.ParseCommons(commons);
        Assert.Equal("Jane Doe · CC BY-SA 4.0 (via Wikimedia Commons)", c[0].Credit);
        Assert.Null(c[1].Credit);
        Assert.Contains("extmetadata", FocusSources.CommonsUrl("owl", 3));

        var o = FocusSources.ParseOpenverse(SearchFixtures.Read("openverse.json"));
        Assert.Equal("TomNatt · CC BY-NC 2.0 (via Openverse)", o[0].Credit);
        Assert.Equal("CC0 1.0", FocusSources.OpenverseLicence("cc0", "1.0"));
        Assert.Equal("Public Domain Mark", FocusSources.OpenverseLicence("pdm", "1.0"));
    }

    [Fact]
    public void Saved_pictures_without_a_credit_still_load_and_new_ones_keep_it()
    {
        var old = JsonSerializer.Deserialize<ImageHit>("""{"Title":"Owl","ImageUrl":"https://a/o.jpg","ThumbnailUrl":"https://a/t.jpg","PageUrl":"https://a/p","Width":4,"Height":3}""")!;
        Assert.Equal("Owl", old.Title);
        Assert.Null(old.Credit);
        var hit = new ImageHit("Owl", "https://a/o.jpg", "https://a/t.jpg", "https://a/p", 4, 3) { Credit = "Jane · CC BY 4.0" };
        var back = JsonSerializer.Deserialize<ImageHit>(JsonSerializer.Serialize(hit))!;
        Assert.Equal(hit, back);
        var extras = JsonSerializer.Deserialize<MessageExtras>("""{"Images":[{"Title":"Owl","ImageUrl":"u","ThumbnailUrl":"t","PageUrl":"p","Width":1,"Height":1}]}""")!;
        Assert.Null(Assert.Single(extras.Images!).Credit);
    }

    [Theory]
    [InlineData("where is ip 2001:db8::1 located", "2001:db8::1")]
    [InlineData("ip lookup ::1", "::1")]
    [InlineData("whois ip 2606:4700:4700::1111?", "2606:4700:4700::1111")]
    [InlineData("ip lookup 2001:0db8:85a3:0000:0000:8a2e:0370:7334", "2001:0db8:85a3:0000:0000:8a2e:0370:7334")]
    [InlineData("where is ip 8.8.8.8", "8.8.8.8")]
    public void Ip_tool_finds_compressed_ipv6(string q, string ip)
    {
        Assert.Equal(ip, IpTool.FindAddress(q));
        Assert.True(new IpTool().Match(q) > 0.5);
    }

    [Theory]
    [InlineData("meet at 10:30:00 where")]
    [InlineData("std::vector location")]
    [InlineData("foo::bar ip")]
    public void Ip_tool_ignores_things_that_are_not_addresses(string q) => Assert.Null(IpTool.FindAddress(q));

    [Fact]
    public async Task Ip_tool_says_a_local_ipv6_address_is_not_public()
    {
        var o = await ToolFixtures.Run(new IpTool(), "ip lookup ::1");
        Assert.Contains("private, local or reserved", o.Text);
    }

    [Theory]
    [InlineData("how many days until christmas 0")]
    [InlineData("christmas 0")]
    [InlineData("what day of the week is christmas 0")]
    [InlineData("days between christmas 0 and christmas 99999")]
    [InlineData("how many days until easter 0")]
    public async Task Date_tool_does_not_throw_on_year_zero(string q)
    {
        var t = new DateTool();
        _ = t.Match(q);
        _ = await t.RunAsync(q, ToolFixtures.Context(), CancellationToken.None);
        _ = DateWords.Parse(q, DateTime.Today);
    }

    [Fact]
    public async Task Hash_tool_refuses_fifos_and_devices_without_opening_them()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Directory.CreateTempSubdirectory("hash").FullName;
        try
        {
            var fifo = Path.Combine(dir, "pipe");
            Process.Start("mkfifo", fifo)!.WaitForExit();
            Assert.True(File.Exists(fifo));
            Assert.False(HashTool.IsRegularFile(fifo));
            // Opening a FIFO with no writer would block forever: the tool must answer at once.
            var run = new HashTool().RunAsync("sha256 of " + fifo, ToolFixtures.Context(), CancellationToken.None);
            var o = await run.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains("isn't an ordinary file", o!.Text);

            // A link to a FIFO is refused too.
            var link = Path.Combine(dir, "link");
            File.CreateSymbolicLink(link, fifo);
            Assert.False(HashTool.IsRegularFile(link));

            var file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "hello");
            Assert.True(HashTool.IsRegularFile(file));
            Assert.False(HashTool.IsRegularFile(dir));
            Assert.False(HashTool.IsRegularFile("/dev/null"));
            Assert.Contains("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", (await ToolFixtures.Run(new HashTool(), "sha256 of " + file)).Text);
        }
        finally { Directory.Delete(dir, true); }
    }
}
