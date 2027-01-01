using System.Net;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.AI.Tools;

namespace Arctolite.Tests;

/// <summary>
/// "/key bare input" through <see cref="ToolRouter.RunAsync"/> (the path the engine uses): only that tool runs, and it
/// answers about the input given, with the recorded fixtures standing in for the services.
/// </summary>
[Collection("tool-http")]
public class AIToolForcedTests
{
    static (ToolRouter Router, ToolContext Ctx, List<string> Urls) Setup()
    {
        ToolCache.Clear();
        ToolHttp.Reset();
        var urls = new List<string>();
        var h = new FakeHandler();
        HttpResponseMessage Recorded(HttpRequestMessage r, string body) { lock (urls) urls.Add(r.RequestUri!.AbsoluteUri); return ToolFixtures.Text(body); }
        HttpResponseMessage F(HttpRequestMessage r, string file, string type = "application/json") { lock (urls) urls.Add(r.RequestUri!.AbsoluteUri); return ToolFixtures.Text(ToolFixtures.Read(file), type); }
        h.Routes["geocoding-api.open-meteo.com"] = r => F(r, "openmeteo_geocode.json");
        h.Routes["api.open-meteo.com"] = r => F(r, "openmeteo_forecast.json");
        h.Routes["air-quality-api.open-meteo.com"] = r => F(r, "openmeteo_air.json");
        h.Routes["api.frankfurter.app"] = r => F(r, "frankfurter.json");
        h.Routes["en.wikipedia.org"] = r => F(r, "wikipedia.json");
        h.Routes["api.dictionaryapi.dev"] = r => F(r, "dictionary.json");
        h.Routes["openlibrary.org"] = r => F(r, "openlibrary.json");
        h.Routes["api.openalex.org"] = r => F(r, "openalex.json");
        h.Routes["export.arxiv.org"] = r => F(r, "arxiv.xml", "application/atom+xml");
        h.Routes["api.crossref.org"] = r => F(r, "crossref.json");
        h.Routes["api.github.com"] = r => r.RequestUri!.AbsolutePath.StartsWith("/search/")
            ? Recorded(r, "{\"items\":[{\"full_name\":\"someone/editor\",\"html_url\":\"https://github.com/someone/editor\",\"stargazers_count\":42,\"language\":\"C#\",\"pushed_at\":\"2026-11-01T00:00:00Z\",\"description\":\"A markdown editor\"}]}")
            : F(r, r.RequestUri!.AbsolutePath.EndsWith("/releases/latest") ? "github_release.json" : "github_repo.json");
        h.Routes["pypi.org"] = r => F(r, "pypi.json");
        h.Routes["registry.npmjs.org"] = r => F(r, "npm.json");
        h.Routes["api.npmjs.org"] = r => F(r, "npm_downloads.json");
        h.Routes["earthquake.usgs.gov"] = r => F(r, "usgs.json");
        h.Routes["images-api.nasa.gov"] = r => F(r, "nasa.json");
        h.Routes["nominatim.openstreetmap.org"] = r => F(r, "nominatim.json");
        h.Routes["query.wikidata.org"] = r => F(r, "wikidata_country.json");
        h.Routes["date.nager.at"] = r => F(r, "nager.json");
        h.Routes["fred.stlouisfed.org"] = r => F(r, "fred_unrate.csv", "text/csv");
        h.Routes["api.worldbank.org"] = r => F(r, "worldbank.json");
        h.Routes["query1.finance.yahoo.com"] = r => F(r, r.RequestUri!.AbsolutePath.Contains("/search") ? "yahoo_search.json" : "yahoo_chart.json");
        h.Routes["feeds.arstechnica.com"] = r => F(r, "bbc_world.xml", "application/rss+xml");
        h.Routes["www.theverge.com"] = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        h.Routes["www.wikipedia.org"] = r => F(r, "site.html", "text/html");
        h.Routes["api.ipify.org"] = _ => ToolFixtures.Text("{\"ip\":\"8.8.8.8\"}");
        h.Routes["ipwho.is"] = r => F(r, "ipwho.json");
        var http = new HttpClient(h);
        var router = new ToolRouter(BuiltInTools.Create().Select(t => t is SiteMetadataTool ? new SiteMetadataTool(http) : t)) { Limit = TimeSpan.FromSeconds(20) };
        var settings = new AISettings { HomePlace = "London", EnabledOptionalTools = { "stocks", "ip" } };
        return (router, ToolFixtures.Context(http, settings), urls);
    }

    public static IEnumerable<object[]> Commands() => new (string Command, string Key, string Expect, string? Url)[]
    {
        ("/wiki Ada Lovelace", "wiki", "Ada Lovelace", "gsrsearch=Ada%20Lovelace"),
        ("/define serendipity", "define", "serendipity", "/entries/en/serendipity"),
        ("/books Dune", "books", "Open Library", "q=Dune"),
        ("/country Australia", "country", "Capital: Canberra", "%22AU%22"),
        ("/place Eiffel Tower", "place", "Machu Picchu", "q=Eiffel%20Tower"),
        ("/place Paris to Berlin", "place", "great-circle", "name=Berlin"),
        ("/econ unemployment", "econ", "Unemployment rate", "id=UNRATE"),
        ("/econ gdp Japan", "econ", "Japan — GDP", "/country/JP/"),
        ("/nasa moon landing", "nasa", "NASA Image and Video Library", "q=moon%20landing"),
        ("/research climate change", "research", "Research on \"climate change\"", "search=climate%20change"),
        ("/arxiv transformers", "arxiv", "arXiv", "all%3Atransformers"),
        ("/cite Deep learning", "cite", "LeCun", "query.bibliographic=Deep%20learning"),
        ("/time Tokyo", "time", "in Tokyo", null),
        ("/roman 2026", "roman", "2026 = MMXXVI", null),
        ("/roman xiv", "roman", "XIV = 14", null),
        ("/random dice", "random", "Rolled 1d6", null),
        ("/random coin", "random", "", null),
        ("/random 1-6", "random", "between 1 and 6", null),
        ("/hash hello", "hash", "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", null),
        ("/qr hello", "qr", "QR code for: hello", null),
        ("/github dotnet/runtime", "github", "GitHub repository dotnet/runtime", "/repos/dotnet/runtime"),
        ("/github markdown editor", "github", "GitHub repositories for \"markdown editor\"", "q=markdown%20editor"),
        ("/pypi requests", "pypi", "Python package requests", "/pypi/requests/json"),
        ("/npm react", "npm", "npm package react", "/react/latest"),
        ("/encode base64 hello", "encode", "aGVsbG8=", null),
        ("/encode base64 decode aGVsbG8=", "encode", "hello", null),
        ("/encode hello", "encode", "aGVsbG8=", null),
        ("/weather Paris", "weather", "Weather for Paris", "name=Paris"),
        ("/weather Paris tomorrow", "weather", "Tomorrow:", "name=Paris"),
        ("/air Paris", "air", "Air quality in Paris", "name=Paris"),
        ("/sun Tokyo", "sun", "Sunrise:", "name=Tokyo"),
        ("/sci sin(30)", "sci", "= 0.5", null),
        ("/quake Japan", "quake", "near", "2.5_week"),
        ("/news tech", "news", "Tech news", "arstechnica"),
        ("/holiday Germany", "holiday", "public holidays in Germany", "/DE"),
        ("/stocks AAPL", "stocks", "(AAPL)", "/chart/AAPL"),
        ("/stocks Cupertino Fruit", "stocks", "(AAPL)", "/search"),
        ("/currency 100 usd eur", "currency", "100 USD =", "from=USD"),
        ("/date 2026-12-25", "date", "20 days", null),
        ("/date christmas", "date", "20 days", null),
        ("/moon", "moon", "Next full moon", null),
        ("/uuid", "uuid", "-4", null),
        ("/password", "password", "", null),
        ("/text hello world", "text", "Words: 2", null),
        ("/json {\"a\":1}", "json", "\"a\": 1", null),
        ("/color #336699", "color", "rgb(51, 102, 153)", null),
        ("/base 255", "base", "Hexadecimal: 0xFF", null),
        ("/calc 2+2", "calc", "= 4", null),
        ("/convert 5 km to miles", "convert", "mi", null),
        ("/percent 15% of 80", "percent", "= 12", null),
        ("/loan 200000 at 5% for 30 years", "loan", "Monthly payment: 1,073.64", null),
        ("/bmi 70 kg 175 cm", "bmi", "BMI 22.9", null),
        ("/site www.wikipedia.org", "site", "Title: Wikipedia", null),
        ("/ip", "ip", "8.8.8.8", "ipwho.is/8.8.8.8"),
        ("/ip 8.8.8.8", "ip", "8.8.8.8", "ipwho.is/8.8.8.8"),
    }.Select(x => new object?[] { x.Command, x.Key, x.Expect, x.Url }!);

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task Slash_command_runs_only_that_tool_on_the_bare_input(string command, string key, string expect, string? url)
    {
        var (router, ctx, urls) = Setup();
        var run = await router.RunAsync(command, null, ctx, null, CancellationToken.None);
        var o = Assert.Single(run.Outputs);
        Assert.Equal(key, o.ToolKey);
        Assert.Equal(key, run.Forced?.Key);
        Assert.Contains(expect, o.Text);
        if (url is not null) Assert.Contains(urls, u => u.Contains(url, StringComparison.Ordinal));
        // The place named, never the home place.
        Assert.DoesNotContain(urls, u => u.Contains("name=London", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AskOptions_ForcedTool_behaves_like_the_slash_command()
    {
        var (router, ctx, urls) = Setup();
        var run = await router.RunAsync("Ada Lovelace", "wiki", ctx, null, CancellationToken.None);
        Assert.Equal("wiki", Assert.Single(run.Outputs).ToolKey);
        Assert.Equal("Ada Lovelace", run.Question);
        // Only the forced tool, even when another would match the text.
        var calc = await router.RunAsync("2 + 2", "roman", ctx, null, CancellationToken.None);
        Assert.All(calc.Outputs, o => Assert.Equal("roman", o.ToolKey));
        Assert.Single(router.Choose("2 + 2", ctx.Settings, null, router.Find("roman")));
    }

    [Fact]
    public void Inputs_the_tool_reads_already_pass_unchanged()
    {
        var router = new ToolRouter();
        Assert.Equal("weather in Oslo tomorrow", ToolRouter.ForcedQuestion(router.Find("weather")!, "weather in Oslo tomorrow"));
        Assert.Equal("weather in Oslo", ToolRouter.ForcedQuestion(router.Find("weather")!, "Oslo"));
        Assert.Equal("weather tomorrow", ToolRouter.ForcedQuestion(router.Find("weather")!, "tomorrow"));
        Assert.Equal("5 km to miles", ToolRouter.ForcedQuestion(router.Find("convert")!, "5 km to miles"));
        Assert.Equal("Paris", Places.ForcedPlace("Paris tomorrow"));
        Assert.Null(Places.ForcedPlace("this weekend"));
    }
}
