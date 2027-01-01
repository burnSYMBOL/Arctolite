using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.AI.Tools;

namespace Arctolite.Tests;

static class ToolFixtures
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tools", name));

    public static readonly DateTimeOffset Now = new(2026, 12, 5, 15, 0, 0, TimeSpan.Zero);

    public static ToolContext Context(HttpClient? http = null, AISettings? settings = null, IReadOnlyList<AIDocument>? docs = null) =>
        new(http ?? new HttpClient(new FakeHandler()), settings ?? new AISettings { HomePlace = "London" }, Now, false) { Culture = "en-GB", Documents = docs };

    public static HttpResponseMessage Text(string body, string type = "application/json") => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, type) };

    public static async Task<ToolOutput> Run(IAITool tool, string question, ToolContext? ctx = null)
    {
        var o = await tool.RunAsync(question, ctx ?? Context(), CancellationToken.None);
        Assert.NotNull(o);
        return o!;
    }
}

/// <summary>Which tool a question goes to (and that ordinary questions go to none).</summary>
public class AIToolMatchingTests
{
    static readonly ToolRouter Router = new();
    static readonly AISettings All = new() { HomePlace = "London", EnabledOptionalTools = { "stocks", "ip" } };

    public static IEnumerable<object[]> Positives() => new (string Key, string Q)[]
    {
        ("calc", "2 + 3 * 4"), ("calc", "what is 15 * (4 - 1)?"), ("calc", "sqrt(2)^2"), ("calc", "12 plus 7 times 3"), ("calc", "2^64"), ("calc", "17 mod 5"),
        ("sci", "is 97 prime"), ("sci", "prime factors of 360"), ("sci", "gcd of 12 and 18"), ("sci", "10 choose 3"), ("sci", "mean of 1, 2, 3, 4"), ("sci", "log base 2 of 1024"), ("sci", "square root of 144"),
        ("convert", "convert 5 km to miles"), ("convert", "how many cups in a gallon"), ("convert", "100 f to c"), ("convert", "72 degrees fahrenheit in celsius"), ("convert", "3.5 GB to MB"),
        ("percent", "what is 15% of 80"), ("percent", "what percent is 12 of 50"), ("percent", "percentage change from 50 to 75"), ("percent", "18% tip on $64.50 split 3 ways"), ("percent", "80 + 20%"),
        ("loan", "mortgage payment on $350k at 6.5% for 30 years"), ("loan", "compound interest on 1000 at 5% for 10 years"),
        ("bmi", "bmi 72 kg 178 cm"), ("bmi", "what is my bmi at 180 lb and 5'11"),
        ("roman", "1994 in roman numerals"), ("roman", "what is MCMXCIV in numbers"),
        ("random", "roll 3d6"), ("random", "flip a coin"), ("random", "random number between 1 and 100"), ("random", "pick one: pizza, tacos, sushi"),
        ("currency", "convert 100 usd to eur"), ("currency", "50 pounds in dollars"), ("currency", "exchange rate usd to jpy"), ("currency", "€20 to gbp"),
        ("date", "how many days until christmas"), ("date", "what day of the week was July 4, 1776"), ("date", "3 weeks from today"), ("date", "days between 2026-01-01 and 2026-03-01"),
        ("date", "how old is someone born on 1990-05-12"), ("date", "what's today's date"), ("date", "is 2028 a leap year"), ("date", "add 10 business days to 2026-12-01"),
        ("time", "what time is it in Tokyo"), ("time", "3pm EST in Tokyo"), ("time", "time difference between Paris and Los Angeles"), ("time", "what time is it"),
        ("holiday", "public holidays in Germany 2027"), ("holiday", "is today a bank holiday in the UK"), ("holiday", "next public holiday"),
        ("weather", "weather in Paris tomorrow"), ("weather", "will it rain tomorrow"), ("weather", "what's the forecast for this weekend"), ("weather", "do I need an umbrella today"),
        ("air", "air quality in Delhi"), ("air", "what's the AQI today"),
        ("sun", "sunset in Lisbon"), ("sun", "when does the sun rise tomorrow"),
        ("moon", "moon phase"), ("moon", "when is the next full moon"),
        ("quake", "recent earthquakes"), ("quake", "earthquakes near Japan this week"),
        ("nasa", "nasa images of the crab nebula"), ("nasa", "hubble photos of saturn"),
        ("research", "research papers on CRISPR gene editing"), ("research", "studies on intermittent fasting"),
        ("arxiv", "latest arxiv papers on diffusion models"),
        ("cite", "cite doi 10.1038/nature14539"), ("cite", "bibtex for 10.1145/3292500.3330701"),
        ("wiki", "wikipedia Ada Lovelace"), ("wiki", "who is Ada Lovelace"),
        ("define", "define serendipity"), ("define", "synonyms for happy"), ("define", "what does ephemeral mean"),
        ("books", "books by Ursula K. Le Guin"), ("books", "who wrote the book Dune"), ("books", "isbn 9780441013593"),
        ("news", "latest tech news"), ("news", "today's headlines"), ("news", "read this feed https://example.com/feed.xml"),
        ("place", "how far is Paris from Berlin"), ("place", "coordinates of the Eiffel Tower"), ("place", "where is Machu Picchu"),
        ("country", "capital of Australia"), ("country", "what currency does Japan use"), ("country", "population of Brazil"),
        ("econ", "US unemployment rate"), ("econ", "GDP of Japan"), ("econ", "inflation rate in Germany"), ("econ", "current fed funds rate"),
        ("stocks", "stock price of AAPL"), ("stocks", "$TSLA"),
        ("hash", "sha256 of hello world"), ("hash", "md5 hash of: password123"),
        ("uuid", "generate a uuid"), ("uuid", "5 uuids"), ("uuid", "new guid"),
        ("password", "generate a strong password"), ("password", "make me a 6 word passphrase"), ("password", "generate a 16 character password without symbols"),
        ("encode", "base64 encode hello world"), ("encode", "decode base64 aGVsbG8="), ("encode", "url encode: a b&c"), ("encode", "decode this jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMiLCJleHAiOjE3MDAwMDAwMDB9.sig"),
        ("json", "format this json: {\"a\":1}"), ("json", "{\"a\": [1, 2, 3]}"), ("json", "minify json {\n  \"a\": 1\n}"),
        ("text", "uppercase: hello there"), ("text", "count the words in: one two three"), ("text", "slugify Hello World!"), ("text", "convert to snake case: Hello World"),
        ("qr", "qr code for https://example.com"), ("qr", "make a qr code of hello"),
        ("color", "#ff8800 to rgb"), ("color", "rgb(0, 128, 255) to hex"), ("color", "hsl(210, 50%, 40%)"),
        ("base", "255 in hex"), ("base", "0xff to decimal"), ("base", "1010 binary to decimal"),
        ("github", "github repo dotnet/runtime"), ("github", "search github for markdown editor"),
        ("pypi", "pypi requests"), ("pypi", "pip install numpy"),
        ("npm", "npm package react"), ("npm", "npm install lodash"),
        ("site", "metadata for https://www.wikipedia.org"), ("site", "what is the title of https://example.com"),
        ("ip", "what is my ip"), ("ip", "where is ip 8.8.8.8"),
    }.Select(x => new object[] { x.Key, x.Q });

    [Theory]
    [MemberData(nameof(Positives))]
    public void Question_goes_to_its_tool(string key, string question)
    {
        var chosen = Router.Choose(question, All);
        Assert.True(chosen.Count > 0 && chosen[0].Tool.Key == key, $"\"{question}\" → [{string.Join(", ", chosen.Select(c => $"{c.Tool.Key} {c.Score:0.00}"))}], expected {key}");
    }

    public static IEnumerable<object[]> Ordinary() => new[]
    {
        "who won the world cup", "explain photosynthesis", "how do I bake sourdough bread", "write a poem about autumn", "what's the best laptop for students",
        "summarize the french revolution", "how does a car engine work", "why is the sky blue", "Hello?", "thanks!", "can you help me with my essay",
        "what should I cook tonight", "translate good morning into Spanish", "tell me a joke", "how do I reset my password", "what is the meaning of life",
        "how do vaccines work", "compare iPhone and Android", "what happened in 1969", "give me ideas for a birthday party", "how do earthquakes happen",
        "why do we have time zones", "what causes inflation", "how to cite a website in APA", "is coffee bad for you", "I feel under the weather",
        "my weather app is broken", "climate change effects", "how to generate electricity at home", "write a python function to sort a list",
        "what is a uuid", "how does base64 work", "what's the difference between sha256 and md5", "plan a trip to Japan", "best books of 2025?",
        "is it 2024 or 2025", "call me at 555-1234", "the meeting is 2026-03-01", "version 3.11.2 release notes", "9/11 memorial",
    }.Select(q => new object[] { q });

    [Theory]
    [MemberData(nameof(Ordinary))]
    public void Ordinary_questions_match_nothing_but_maybe_wikipedia(string question)
    {
        var chosen = Router.Choose(question, All);
        Assert.True(chosen.All(c => c.Tool.Key == "wiki"), $"\"{question}\" → [{string.Join(", ", chosen.Select(c => $"{c.Tool.Key} {c.Score:0.00}"))}]");
    }

    [Fact]
    public void Every_tool_has_its_facts_and_a_unique_key()
    {
        var tools = BuiltInTools.Create();
        Assert.True(tools.Count >= 45);
        Assert.Equal(tools.Count, tools.Select(t => t.Key).Distinct().Count());
        foreach (var t in tools)
        {
            Assert.Matches("^[a-z][a-z0-9]{1,11}$", t.Key);
            Assert.False(string.IsNullOrWhiteSpace(t.Name));
            Assert.Contains(t.Category, new[] { "Math", "Time", "Weather", "Reference", "Science", "Developer", "Text", "Data", "Places", "Money", "Suite" });
            Assert.False(string.IsNullOrWhiteSpace(t.Description));
            Assert.False(string.IsNullOrWhiteSpace(t.Example));
        }
        Assert.False(tools.Single(t => t.Key == "stocks").OnByDefault);
        Assert.False(tools.Single(t => t.Key == "ip").OnByDefault);
        Assert.Equal(2, tools.Count(t => !t.OnByDefault));
    }

    [Fact]
    public void Each_tool_example_goes_to_that_tool()
    {
        foreach (var t in BuiltInTools.Create().Where(t => t is not TableTool))
        {
            var chosen = Router.Choose(t.Example, All);
            Assert.True(chosen.Count > 0 && chosen[0].Tool.Key == t.Key, $"{t.Key}: \"{t.Example}\" → [{string.Join(", ", chosen.Select(c => c.Tool.Key))}]");
        }
    }

    [Fact]
    public void Matching_is_fast()
    {
        var questions = Positives().Select(p => (string)p[1]).Concat(Ordinary().Select(p => (string)p[0])).ToList();
        foreach (var q in questions) Router.Choose(q, All); // warm up
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 3; i++)
            foreach (var q in questions) Router.Choose(q, All);
        var perQuestion = sw.Elapsed.TotalMilliseconds / (questions.Count * 3);
        Assert.True(perQuestion < 2, $"{perQuestion:0.00} ms per question");
    }

    [Fact]
    public void Weather_without_a_place_or_home_is_left_to_the_suite()
    {
        var noHome = new AISettings();
        Assert.Empty(Router.Choose("will it rain tomorrow", noHome));
        Assert.Equal("weather", Router.Choose("will it rain in Oslo tomorrow", noHome)[0].Tool.Key);
        Assert.Equal("weather", Router.Choose("will it rain tomorrow", new AISettings { HomePlace = "Oslo" })[0].Tool.Key);
    }

    [Fact]
    public void Places_are_read_out_of_questions()
    {
        Assert.Equal("Paris", Places.PlaceIn("weather in Paris tomorrow"));
        Assert.Equal("New York", Places.PlaceIn("what's the forecast for New York this weekend?"));
        Assert.Equal("Rio de Janeiro", Places.PlaceIn("will it rain in Rio de Janeiro"));
        Assert.Null(Places.PlaceIn("weather for the next few days"));
        Assert.Null(Places.PlaceIn("will it rain in the morning"));
        Assert.Equal(("JP", "Japan"), Places.FindCountry("population of Japan"));
        Assert.Null(Places.FindCountry("tell us a story"));
        Assert.Equal("US", Places.FindCountry("the US unemployment rate")!.Value.Code);
    }
}

/// <summary>The computational tools' answers (no network).</summary>
public class AIToolInstantTests
{
    static async Task<ToolOutput> Ask(IAITool tool, string q)
    {
        var o = await ToolFixtures.Run(tool, q);
        Assert.True(o.Instant, tool.Key + " should answer instantly");
        Assert.Equal(tool.Key, o.ToolKey);
        return o;
    }

    [Theory]
    [InlineData("2 + 3 * 4", "= 14")]
    [InlineData("what is 0.1 + 0.2", "= 0.3")]
    [InlineData("12 plus 7 times 3", "= 33")]
    [InlineData("2^10", "= 1,024")]
    [InlineData("17 mod 5", "= 2")]
    [InlineData("-7 mod 3", "= 2")]
    [InlineData("10 / 4", "= 2.5")]
    public async Task Calculator(string q, string expected) => Assert.Contains(expected, (await Ask(new CalculatorTool(), q)).Text);

    [Theory]
    [InlineData("is 97 prime", "97 is a prime")]
    [InlineData("is 91 prime", "not a prime number (7 × 13)")]
    [InlineData("prime factors of 360", "2^3 × 3^2 × 5")]
    [InlineData("gcd of 12 and 18", "= 6")]
    [InlineData("lcm of 4 and 6", "= 12")]
    [InlineData("10 choose 3", "= 120")]
    [InlineData("factorial of 25", "15511210043330985984000000")]
    [InlineData("log base 2 of 1024", "= 10")]
    [InlineData("square root of 144", "= 12")]
    [InlineData("20th fibonacci number", "F(20) = 6765")]
    [InlineData("median of 3, 1, 4, 1, 5", "Median: 3")]
    [InlineData("standard deviation of 2, 4, 4, 4, 5, 5, 7, 9", "Standard deviation (population): 2")]
    public async Task Scientific(string q, string expected) => Assert.Contains(expected, (await Ask(new ScientificTool(), q)).Text);

    [Fact]
    public void Primes_and_factors_handle_big_numbers()
    {
        Assert.True(ScientificTool.IsPrimeNumber(18446744073709551557UL));
        Assert.False(ScientificTool.IsPrimeNumber(18446744073709551555UL));
        Assert.Equal(new ulong[] { 4294967291, 4294967291 }, ScientificTool.Factorize(4294967291UL * 4294967291UL));
    }

    [Theory]
    [InlineData("convert 5 km to miles", "= 3.106855961 mi")]
    [InlineData("100 f to c", "= 37.77777778 °C")]
    [InlineData("212 °F in celsius", "= 100 °C")]
    [InlineData("how many cups in a gallon", "= 16 cup")]
    [InlineData("3.5 GB to MB", "= 3,500 MB")]
    [InlineData("10 pounds to kg", "4.5359237 kg")]
    [InlineData("60 mph to km/h", "96.56064 km/h")]
    public async Task Unit_conversion(string q, string expected) => Assert.Contains(expected, (await Ask(new UnitConvertTool(), q)).Text);

    [Theory]
    [InlineData("what is 15% of 80", "= 12")]
    [InlineData("what percent is 12 of 50", "is 24% of 50")]
    [InlineData("percentage change from 50 to 75", "50% increase")]
    [InlineData("80 + 20%", "= 96")]
    [InlineData("200 minus 15%", "= 170")]
    [InlineData("18% tip on $64.50 split 3 ways", "25.37 each for 3")]
    public async Task Percentages(string q, string expected) => Assert.Contains(expected, (await Ask(new PercentTool(), q)).Text);

    [Fact]
    public async Task Loans_and_interest()
    {
        Assert.Contains("Monthly payment: 2,212.24", (await Ask(new LoanTool(), "mortgage payment on $350k at 6.5% for 30 years")).Text);
        Assert.Contains("Final amount: 1,628.89", (await Ask(new LoanTool(), "compound interest on 1000 at 5% for 10 years")).Text);
        Assert.Contains("Final amount: 1,500.00", (await Ask(new LoanTool(), "simple interest on 1000 at 5% for 10 years")).Text);
    }

    [Fact]
    public async Task Bmi_bases_roman_and_colours()
    {
        Assert.Contains("BMI 22.7 (healthy weight)", (await Ask(new BmiTool(), "bmi 72 kg 178 cm")).Text);
        Assert.Contains("Hexadecimal: 0xFF", (await Ask(new NumberBaseTool(), "255 in hex")).Text);
        Assert.Contains("Decimal: 10", (await Ask(new NumberBaseTool(), "1010 binary to decimal")).Text);
        Assert.Contains("= MCMXCIV", (await Ask(new RomanTool(), "1994 in roman numerals")).Text);
        Assert.Contains("MMXXIV = 2024", (await Ask(new RomanTool(), "what is MMXXIV in numbers")).Text);
        Assert.Null(RomanTool.FromRoman("IIII"));
        var c = await Ask(new ColorTool(), "#ff8800 to rgb");
        Assert.Contains("rgb(255, 136, 0)", c.Text);
        Assert.Contains("hsl(32, 100%, 50%)", c.Text);
        Assert.NotNull(c.Png);
        Assert.Contains("#0080FF", (await Ask(new ColorTool(), "rgb(0, 128, 255) to hex")).Text);
    }

    [Fact]
    public async Task Dates()
    {
        var t = new DateTool();
        Assert.Contains("20 days", (await Ask(t, "how many days until christmas")).Text);
        Assert.Contains("Thursday", (await Ask(t, "what day of the week was July 4, 1776")).Text);
        Assert.Contains("Saturday, 26 December 2026", (await Ask(t, "3 weeks from today")).Text);
        Assert.Contains("59 days", (await Ask(t, "days between 2026-01-01 and 2026-03-01")).Text);
        Assert.Contains("36 years old", (await Ask(t, "how old is someone born on 1990-05-12")).Text);
        Assert.Contains("Tuesday, 15 December 2026", (await Ask(t, "add 10 business days to 2026-12-01")).Text);
        Assert.Contains("2028 is a leap year", (await Ask(t, "is 2028 a leap year")).Text);
        Assert.Contains("Saturday, 5 December 2026", (await Ask(t, "what's today's date")).Text);
        Assert.Equal(new DateTime(2027, 3, 28), DateWords.Easter(2027));
        Assert.Equal(new DateTime(2026, 12, 11), DateWords.Parse("next friday", new DateTime(2026, 12, 5)));
    }

    [Fact]
    public async Task World_clock()
    {
        var t = new TimeZoneTool();
        Assert.Contains("12:00 AM (00:00) on Sunday, 6 December 2026 in Tokyo", (await Ask(t, "what time is it in Tokyo")).Text);
        Assert.Contains("is 5:00 AM (05:00) (next day) in Tokyo", (await Ask(t, "3pm EST in Tokyo")).Text);
        Assert.Contains("Paris is 9 hours ahead of Los Angeles", (await Ask(t, "time difference between Paris and Los Angeles")).Text);
        Assert.Contains("UTC+5:45", (await Ask(t, "what time is it in Kathmandu")).Text);
        Assert.Equal(TimeSpan.FromHours(15.5), TimeZoneTool.ParseClock("3:30 pm"));
    }

    [Fact]
    public void Moon_phases_and_sun_times_are_accurate()
    {
        // Full moon 23 April 2024 23:49 UTC; new moon (total eclipse) 8 April 2024 18:21 UTC.
        var full = Astro.Next(Astro.Phase.Full, new DateTime(2024, 4, 15, 0, 0, 0, DateTimeKind.Utc));
        Assert.True(Math.Abs((full - new DateTime(2024, 4, 23, 23, 49, 0, DateTimeKind.Utc)).TotalMinutes) < 10, full.ToString("o"));
        var nw = Astro.Next(Astro.Phase.New, new DateTime(2024, 4, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.True(Math.Abs((nw - new DateTime(2024, 4, 8, 18, 21, 0, DateTimeKind.Utc)).TotalMinutes) < 10, nw.ToString("o"));
        Assert.Equal("Full moon", Astro.Moon(new DateTime(2024, 4, 23, 23, 0, 0, DateTimeKind.Utc)).Name);
        // Paris, 21 June 2024: sunrise 03:47 UTC, sunset 19:58 UTC.
        var sun = Astro.Sun(new DateOnly(2024, 6, 21), 48.8566, 2.3522);
        Assert.True(Math.Abs((sun.Rise!.Value - new DateTime(2024, 6, 21, 3, 47, 0, DateTimeKind.Utc)).TotalMinutes) < 3, sun.Rise.ToString());
        Assert.True(Math.Abs((sun.Set!.Value - new DateTime(2024, 6, 21, 19, 58, 0, DateTimeKind.Utc)).TotalMinutes) < 3, sun.Set.ToString());
        // Polar night in Tromsø in December.
        Assert.Null(Astro.Sun(new DateOnly(2024, 12, 21), 69.65, 18.96).Rise);
    }

    [Fact]
    public async Task Sun_and_moon_tools()
    {
        var moon = await Ask(new MoonTool(), "when is the next full moon");
        Assert.Contains("Next full moon", moon.Text);
        // A saved home place with coordinates needs no lookup.
        var ctx = ToolFixtures.Context(settings: new AISettings { HomePlace = "Paris|48.8566|2.3522" });
        var sun = await ToolFixtures.Run(new SunTool(), "when is sunset", ctx);
        Assert.Contains("Sunset:", sun.Text);
    }

    [Fact]
    public async Task Hashes()
    {
        var o = await Ask(new HashTool(), "sha256 of hello world");
        Assert.Contains("b94d27b9934d3e08a52e52d7da7dabfac484efe37a5380ee9088f7ace2efcde9", o.Text);
        Assert.Contains("5d41402abc4b2a76b9719d911017c592", (await Ask(new HashTool(), "md5 of hello")).Text);
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "hello world");
            var f = await Ask(new HashTool(), $"sha256 of \"{file}\"");
            Assert.Contains("b94d27b9934d3e08a52e52d7da7dabfac484efe37a5380ee9088f7ace2efcde9", f.Text);
            Assert.Contains("11 bytes", f.Text);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task Uuids_and_passwords()
    {
        var u = await Ask(new UuidTool(), "generate 5 uuids");
        Assert.Equal(5, Regex.Matches(u.Text, "[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}").Count);
        var v7 = await Ask(new UuidTool(), "uuid v7");
        Assert.Equal('7', Guid.Parse(v7.Text.Trim()).ToString()[14]);
        var p = await Ask(new PasswordTool(), "generate a 16 character password without symbols");
        Assert.Matches("^[A-Za-z0-9]{16}$", p.Text.Trim());
        var pp = await Ask(new PasswordTool(), "make me a 6 word passphrase");
        Assert.Equal(6, pp.Text.Trim().Split('-').Length);
        var pin = await Ask(new PasswordTool(), "generate a 4 digit pin");
        Assert.Matches("^[0-9]{4}$", pin.Text.Trim());
        Assert.True(PasswordTool.WordList.Length >= 900);
        Assert.Equal(PasswordTool.WordList.Length, PasswordTool.WordList.Distinct().Count());
    }

    [Fact]
    public async Task Encoding_and_decoding()
    {
        var e = new EncodeTool();
        Assert.Equal("aGVsbG8gd29ybGQ=", (await Ask(e, "base64 encode hello world")).Text);
        Assert.Equal("hello world", (await Ask(e, "decode base64 aGVsbG8gd29ybGQ=")).Text);
        Assert.Equal("a%20b%26c", (await Ask(e, "url encode: a b&c")).Text);
        Assert.Equal("<b>", (await Ask(e, "html decode &lt;b&gt;")).Text);
        Assert.Equal("68656c6c6f", (await Ask(e, "hex encode hello")).Text);
        Assert.Equal("uryyb", (await Ask(e, "rot13 encode hello")).Text);
        var jwt = await Ask(e, "decode this jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMiLCJleHAiOjE3MDAwMDAwMDB9.sig");
        Assert.Contains("\"sub\": \"123\"", jwt.Text);
        Assert.Contains("Expires: 2023-11-14 22:13:20 UTC", jwt.Text);
        Assert.Contains("**not** verified", jwt.Markdown);
    }

    [Fact]
    public async Task Json_and_text()
    {
        var j = await Ask(new JsonTool(), "format this json: {\"a\":1,\"b\":[1,2]}");
        Assert.Contains("\"a\": 1,", j.Text);
        Assert.Contains("{\"a\":1}", (await Ask(new JsonTool(), "minify json {\n  \"a\": 1\n}")).Text);
        var bad = await Ask(new JsonTool(), "validate json {\"a\": }");
        Assert.Contains("Invalid JSON", bad.Text);
        var t = new TextTool();
        Assert.Equal("HELLO THERE", (await Ask(t, "uppercase: hello there")).Text);
        Assert.Contains("Words: 3", (await Ask(t, "count the words in: one two three")).Text);
        Assert.Equal("hello-world-cafe", (await Ask(t, "slugify Hello World Café!")).Text);
        Assert.Equal("hello_world", (await Ask(t, "convert to snake case: Hello World")).Text);
        Assert.Equal("helloWorldAgain", (await Ask(t, "camel case: hello world again")).Text);
        Assert.Equal("a\nb\nc", (await Ask(t, "sort lines:\nc\na\nb")).Text);
        Assert.Equal("a\nb", (await Ask(t, "remove duplicate lines:\na\nb\na")).Text);
        Assert.Equal("olleh", (await Ask(t, "reverse: hello")).Text);
    }

    [Fact]
    public async Task Dice_coins_and_picks()
    {
        var r = new RandomTool();
        for (int i = 0; i < 20; i++)
        {
            var d = await Ask(r, "roll 2d6");
            var total = int.Parse(Regex.Match(d.Text, @": (\d+)").Groups[1].Value);
            Assert.InRange(total, 2, 12);
            var n = await Ask(r, "random number between 5 and 7");
            Assert.InRange(int.Parse(Regex.Match(n.Text, @": (-?\d+)$").Groups[1].Value), 5, 7);
        }
        Assert.Matches("^(Heads|Tails)$", (await Ask(r, "flip a coin")).Text);
        Assert.Matches("Picked: (pizza|tacos|sushi) ", (await Ask(r, "pick one: pizza, tacos, sushi")).Text);
    }

    [Fact]
    public async Task Qr_code_is_a_valid_png_that_decodes_back()
    {
        var o = await Ask(new QrTool(), "qr code for https://example.com/?q=arctolite");
        Assert.NotNull(o.Png);
        var png = o.Png!;
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        Assert.True(png.Length < 256 * 1024);
        var (w, h, gray) = DecodeGrayPng(png);
        var source = new ZXing.RGBLuminanceSource(gray, w, h, ZXing.RGBLuminanceSource.BitmapFormat.Gray8);
        var result = new ZXing.QrCode.QRCodeReader().decode(new ZXing.BinaryBitmap(new ZXing.Common.HybridBinarizer(source)));
        Assert.NotNull(result);
        Assert.Equal("https://example.com/?q=arctolite", result.Text);

        var wifi = await Ask(new QrTool(), "make a qr code for my wifi network: Home password: s3cret");
        Assert.Contains("Wi-Fi network Home", wifi.Text);
    }

    /// <summary>Reads back the PNGs <see cref="Png"/> writes (8-bit grey, filter 0) and checks every chunk's CRC.</summary>
    static (int W, int H, byte[] Gray) DecodeGrayPng(byte[] png)
    {
        int pos = 8, w = 0, h = 0;
        var idat = new MemoryStream();
        while (pos < png.Length)
        {
            int len = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos));
            var type = Encoding.ASCII.GetString(png, pos + 4, 4);
            var data = png.AsSpan(pos + 8, len);
            uint crc = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos + 8 + len));
            Assert.Equal(crc, Png.Crc32(data, Png.Crc32(png.AsSpan(pos + 4, 4))) ^ 0xFFFFFFFFu);
            if (type == "IHDR") { w = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data); h = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data[4..]); Assert.Equal(0, data[9]); }
            if (type == "IDAT") idat.Write(data);
            pos += 12 + len;
        }
        idat.Position = 0;
        using var z = new System.IO.Compression.ZLibStream(idat, System.IO.Compression.CompressionMode.Decompress);
        var raw = new MemoryStream();
        z.CopyTo(raw);
        var bytes = raw.ToArray();
        var gray = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            Assert.Equal(0, bytes[y * (w + 1)]);
            Array.Copy(bytes, y * (w + 1) + 1, gray, y * w, w);
        }
        return (w, h, gray);
    }
}

/// <summary>The internet tools against recorded answers (Fixtures/tools), through a fake HttpMessageHandler.</summary>
[Collection("tool-http")]
public class AIToolParserTests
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
    public async Task Weather_and_air_quality()
    {
        var (h, ctx) = Fake();
        h.Routes["api.open-meteo.com"] = _ => ToolFixtures.Text(ToolFixtures.Read("openmeteo_forecast.json"));
        h.Routes["air-quality-api.open-meteo.com"] = _ => ToolFixtures.Text(ToolFixtures.Read("openmeteo_air.json"));
        var w = await ToolFixtures.Run(new WeatherTool(), "weather in Paris tomorrow", ctx);
        Assert.False(w.Instant);
        Assert.StartsWith("Weather for Paris, Île-de-France", w.Text);
        Assert.Contains("Tomorrow:", w.Text);
        Assert.Contains("°C", w.Text);
        Assert.StartsWith("https://open-meteo.com/", w.Url);
        Assert.True(w.Text.Length <= ToolText.MaxChars + 1);
        var a = await ToolFixtures.Run(new AirQualityTool(), "air quality in Paris", ctx);
        Assert.Contains("US AQI:", a.Text);
        Assert.Contains(h.Requests, r => r == "geocoding-api.open-meteo.com");
        // The UA goes with every request.
        var ua = new List<string>();
        h.Routes["api.open-meteo.com"] = r => { ua.Add(r.Headers.UserAgent.ToString()); return ToolFixtures.Text(ToolFixtures.Read("openmeteo_forecast.json")); };
        await ToolFixtures.Run(new WeatherTool(), "weather in Paris", ctx);
        Assert.Equal(ToolHttp.UserAgent, Assert.Single(ua));
    }

    [Fact]
    public void Geocoding_prefers_the_named_country()
    {
        var json = ToolFixtures.Read("openmeteo_geocode.json");
        Assert.Equal("FR", Places.ParseOpenMeteo(json)!.CountryCode);
        var us = Places.ParseOpenMeteo(json, "United States");
        Assert.Equal("US", us!.CountryCode);
        Assert.Equal("Europe/Paris", Places.ParseOpenMeteo(json)!.TimeZone);
        Assert.Equal(48.85, Places.TryCoordinates("Home|48.85|2.35")!.Latitude);
    }

    [Fact]
    public async Task Currency_uses_frankfurter()
    {
        var (h, ctx) = Fake();
        h.Routes["api.frankfurter.app"] = _ => ToolFixtures.Text(ToolFixtures.Read("frankfurter.json"));
        var o = await ToolFixtures.Run(new CurrencyTool(), "convert 100 usd to eur", ctx);
        Assert.True(o.Instant);
        Assert.Matches(@"^100 USD = \d+\.\d\d EUR", o.Text);
        Assert.Contains("European Central Bank", o.Text);
        Assert.Equal("GBP", CurrencyTool.Code("pounds"));
    }

    [Fact]
    public async Task Wikipedia_dictionary_and_books()
    {
        var (h, ctx) = Fake();
        h.Routes["en.wikipedia.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("wikipedia.json"));
        h.Routes["api.dictionaryapi.dev"] = _ => ToolFixtures.Text(ToolFixtures.Read("dictionary.json"));
        h.Routes["openlibrary.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("openlibrary.json"));
        var w = await ToolFixtures.Run(new WikipediaTool(), "who is Ada Lovelace", ctx);
        Assert.Contains("Ada Lovelace", w.Title);
        Assert.Equal("https://en.wikipedia.org/wiki/Ada_Lovelace", w.Url);
        Assert.Contains("mathematician", w.Text);
        Assert.Equal(("Ada Lovelace", 0.6), WikipediaTool.Topic("Who was Ada Lovelace?"));
        var d = await ToolFixtures.Run(new DictionaryTool(), "define serendipity", ctx);
        Assert.Contains("(noun)", d.Text);
        var b = await ToolFixtures.Run(new BooksTool(), "books by Ursula K. Le Guin", ctx);
        Assert.Contains("The Left Hand of Darkness", b.Text);
        Assert.StartsWith("https://openlibrary.org/works/", b.Url);
    }

    [Fact]
    public async Task Research_arxiv_and_citations()
    {
        var (h, ctx) = Fake();
        h.Routes["api.openalex.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("openalex.json"));
        h.Routes["export.arxiv.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("arxiv.xml"), "application/atom+xml");
        h.Routes["api.crossref.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("crossref.json"));
        var r = await ToolFixtures.Run(new ResearchTool(), "research papers on CRISPR gene editing", ctx);
        Assert.Contains("CRISPR", r.Text);
        Assert.Contains("cited", r.Text);
        Assert.Equal("the quick fox", ResearchTool.Abstract(System.Text.Json.JsonDocument.Parse("{\"quick\":[1],\"the\":[0],\"fox\":[2]}").RootElement));
        var a = await ToolFixtures.Run(new ArxivTool(), "arxiv papers on diffusion models", ctx);
        Assert.Contains("https://arxiv.org/abs/", a.Text);
        var c = await ToolFixtures.Run(new CitationTool(), "cite doi 10.1038/nature14539", ctx);
        Assert.True(c.Instant);
        Assert.Contains("LeCun, Y., Bengio, Y., & Hinton, G. (2015). Deep learning. *Nature*, *521*(7553), 436–444. https://doi.org/10.1038/nature14539", c.Markdown);
        Assert.Contains("@article{lecun2015deep", c.Markdown);
        var mla = await ToolFixtures.Run(new CitationTool(), "cite 10.1038/nature14539 in MLA", ctx);
        Assert.Contains("LeCun, Yann, et al. “Deep learning.” *Nature*, vol. 521, no. 7553, 2015, pp. 436–444", mla.Markdown);
    }

    [Fact]
    public async Task Developer_registries()
    {
        var (h, ctx) = Fake();
        h.Routes["api.github.com"] = r => ToolFixtures.Text(ToolFixtures.Read(r.RequestUri!.AbsolutePath.EndsWith("/releases/latest") ? "github_release.json" : "github_repo.json"));
        h.Routes["pypi.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("pypi.json"));
        h.Routes["registry.npmjs.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("npm.json"));
        h.Routes["api.npmjs.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("npm_downloads.json"));
        var g = await ToolFixtures.Run(new GitHubTool(), "github repo dotnet/runtime", ctx);
        Assert.Contains("GitHub repository dotnet/runtime", g.Text);
        Assert.Contains("Latest release: v", g.Text);
        Assert.Contains("Licence: MIT", g.Text);
        var p = await ToolFixtures.Run(new PyPiTool(), "pypi requests", ctx);
        Assert.Contains("Python package requests", p.Text);
        Assert.Contains("Latest version:", p.Text);
        var n = await ToolFixtures.Run(new NpmTool(), "npm package react", ctx);
        Assert.Contains("Weekly downloads:", n.Text);
        Assert.Equal("https://www.npmjs.com/package/react", n.Url);
        // A rate limit backs the host off: no further requests until it's over.
        h.Routes["api.github.com"] = _ => new HttpResponseMessage(HttpStatusCode.Forbidden) { Headers = { { "X-RateLimit-Remaining", "0" }, { "X-RateLimit-Reset", DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds().ToString() } } };
        ToolCache.Clear();
        await Assert.ThrowsAsync<ToolBackoffException>(() => new GitHubTool().RunAsync("github repo a/b", ctx, CancellationToken.None));
        Assert.True(ToolHttp.CoolingDown("api.github.com", DateTimeOffset.UtcNow.AddMinutes(20)));
        int before = h.Requests.Count;
        await Assert.ThrowsAsync<ToolBackoffException>(() => new GitHubTool().RunAsync("github repo c/d", ctx, CancellationToken.None));
        Assert.Equal(before, h.Requests.Count);
        ToolHttp.Reset();
    }

    [Fact]
    public async Task Earthquakes_nasa_and_places()
    {
        var (h, ctx) = Fake();
        h.Routes["earthquake.usgs.gov"] = _ => ToolFixtures.Text(ToolFixtures.Read("usgs.json"));
        h.Routes["images-api.nasa.gov"] = _ => ToolFixtures.Text(ToolFixtures.Read("nasa.json"));
        h.Routes["nominatim.openstreetmap.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("nominatim.json"));
        var q = await ToolFixtures.Run(new EarthquakeTool(), "recent earthquakes", ctx);
        Assert.Matches(@"M\d\.\d ", q.Text);
        Assert.Contains("earthquake.usgs.gov", q.Markdown);
        var n = await ToolFixtures.Run(new NasaTool(), "nasa images of the crab nebula", ctx);
        Assert.Contains("https://images.nasa.gov/details/", n.Text);
        Assert.Contains("![", n.Markdown);
        var p = await ToolFixtures.Run(new PlaceTool(), "where is Machu Picchu", ctx);
        Assert.Contains("Peru", p.Text);
        Assert.StartsWith("https://www.openstreetmap.org/", p.Url);
        Assert.InRange(PlaceTool.Km(48.8566, 2.3522, 52.52, 13.405), 870, 885);
    }

    [Fact]
    public async Task Nominatim_is_throttled_to_one_request_a_second()
    {
        var (h, ctx) = Fake();
        var times = new List<DateTimeOffset>();
        h.Routes["nominatim.openstreetmap.org"] = _ => { lock (times) times.Add(DateTimeOffset.UtcNow); return ToolFixtures.Text(ToolFixtures.Read("nominatim.json")); };
        await Task.WhenAll(Places.NominatimAsync("alpha place", 1, ctx, CancellationToken.None), Places.NominatimAsync("beta place", 1, ctx, CancellationToken.None));
        Assert.Equal(2, times.Count);
        Assert.True((times.Max() - times.Min()).TotalMilliseconds >= 1000);
        // Cached: asking again sends nothing.
        await Places.NominatimAsync("alpha place", 1, ctx, CancellationToken.None);
        Assert.Equal(2, times.Count);
    }

    [Fact]
    public async Task Countries_holidays_and_economy()
    {
        var (h, ctx) = Fake();
        h.Routes["query.wikidata.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("wikidata_country.json"));
        h.Routes["date.nager.at"] = r => r.RequestUri!.AbsolutePath.EndsWith("/2026/DE") ? ToolFixtures.Text(ToolFixtures.Read("nager.json")) : new HttpResponseMessage(HttpStatusCode.NotFound);
        h.Routes["fred.stlouisfed.org"] = r => ToolFixtures.Text(ToolFixtures.Read(r.RequestUri!.Query.Contains("UNRATE") ? "fred_unrate.csv" : "fred_cpi.csv"), "text/csv");
        h.Routes["api.worldbank.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("worldbank.json"));
        var c = await ToolFixtures.Run(new CountryTool(), "capital of Australia", ctx);
        Assert.Contains("Capital: Canberra", c.Text);
        Assert.Contains("Australian dollar (AUD)", c.Text);
        Assert.Contains("Calling code: +61", c.Text);
        var hol = await ToolFixtures.Run(new HolidayTool(), "is christmas a public holiday in Germany", ctx);
        Assert.Contains("Yes — Friday 25 December 2026 is Christmas Day in Germany", hol.Text);
        var list = await ToolFixtures.Run(new HolidayTool(), "public holidays in Germany 2026", ctx);
        Assert.Contains("Thu 1 Jan 2026: New Year's Day", list.Text);
        var u = await ToolFixtures.Run(new EconomyTool(), "US unemployment rate", ctx);
        Assert.Matches(@"United States — Unemployment rate: \d+\.\d+%", u.Text);
        Assert.Equal("https://fred.stlouisfed.org/series/UNRATE", u.Url);
        var inf = await ToolFixtures.Run(new EconomyTool(), "US inflation rate", ctx);
        Assert.Contains("year over year", inf.Text);
        var gdp = await ToolFixtures.Run(new EconomyTool(), "GDP of Japan", ctx);
        Assert.Matches(@"Japan — GDP \(current US\$\): \$\d\.\d\d trillion", gdp.Text);
        Assert.Equal(new DateTime(1948, 1, 1), EconomyTool.ParseFred(ToolFixtures.Read("fred_unrate.csv"))[0].Date);
    }

    [Fact]
    public async Task Stocks_news_site_and_ip()
    {
        var (h, ctx) = Fake();
        h.Routes["query1.finance.yahoo.com"] = r => ToolFixtures.Text(ToolFixtures.Read(r.RequestUri!.AbsolutePath.Contains("/search") ? "yahoo_search.json" : "yahoo_chart.json"));
        h.Routes["feeds.bbci.co.uk"] = _ => ToolFixtures.Text(ToolFixtures.Read("bbc_world.xml"), "application/rss+xml");
        h.Routes["feeds.npr.org"] = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        h.Routes["www.wikipedia.org"] = _ => ToolFixtures.Text(ToolFixtures.Read("site.html"), "text/html");
        h.Routes["api.ipify.org"] = _ => ToolFixtures.Text("{\"ip\":\"8.8.8.8\"}");
        h.Routes["ipwho.is"] = _ => ToolFixtures.Text(ToolFixtures.Read("ipwho.json"));
        var s = await ToolFixtures.Run(new StockTool(), "stock price of apple", ctx);
        Assert.Contains("Apple Inc. (AAPL): Price: 345.87 USD", s.Text);
        Assert.Contains("Change: -0.28% today", s.Text);
        Assert.Contains("not investment advice", s.Markdown);
        Assert.Contains("delayed", s.Text);
        Assert.Equal("AAPL", StockTool.SymbolFromSearch(ToolFixtures.Read("yahoo_search.json")));
        // An unknown company name goes through Yahoo's search first.
        Assert.Contains("(AAPL)", (await ToolFixtures.Run(new StockTool(), "stock price of Cupertino Fruit Co", ctx)).Text);
        // query1 refusing (401) backs it off and falls back to query2; both failing gives null, silently.
        h.Routes["query1.finance.yahoo.com"] = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        h.Routes["query2.finance.yahoo.com"] = _ => ToolFixtures.Text(ToolFixtures.Read("yahoo_chart.json"));
        Assert.Contains("(AAPL)", (await ToolFixtures.Run(new StockTool(), "$AAPL", ctx)).Text);
        Assert.True(ToolHttp.CoolingDown("query1.finance.yahoo.com", DateTimeOffset.UtcNow));
        h.Routes["query2.finance.yahoo.com"] = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        Assert.Null(await new StockTool().RunAsync("$MSFT", ctx, CancellationToken.None));
        ToolHttp.Reset();
        var n = await ToolFixtures.Run(new NewsTool(), "world news", ctx);
        Assert.Contains("BBC News – World", n.Text);
        Assert.Contains("1. ", n.Markdown);
        var site = await ToolFixtures.Run(new SiteMetadataTool(new HttpClient(h)), "metadata for https://www.wikipedia.org", ctx);
        Assert.Contains("Title: Wikipedia", site.Text);
        Assert.Contains("og:title:", site.Text);
        var ip = await ToolFixtures.Run(new IpTool(), "what is my ip", ctx);
        Assert.Contains("Your public IP address", ip.Text);
        Assert.Contains("8.8.8.8", ip.Text);
        var priv = await ToolFixtures.Run(new IpTool(), "where is ip 192.168.1.10", ctx);
        Assert.Contains("private", priv.Text);
    }

    [Fact]
    public async Task Csv_and_spreadsheet_analysis()
    {
        var csv = "Region,Product,Sales,Units\nNorth,Apples,\"1,200.50\",10\nSouth,Pears,800,8\nNorth,Pears,300,3\nEast,Apples,450.25,5\n";
        var doc = new AIDocument("/tmp/sales.csv", "sales.csv", csv);
        var docs = new[] { doc };
        var router = new ToolRouter();
        Assert.Equal("csv", router.Choose("total sales by region", new AISettings(), docs)[0].Tool.Key);
        Assert.Empty(router.Choose("total sales by region", new AISettings()));
        var ctx = ToolFixtures.Context(docs: docs);
        var g = await ToolFixtures.Run(new CsvTool(), "total sales by region", ctx);
        Assert.Contains("North: 1,500.5 (2 rows)", g.Text);
        var avg = await ToolFixtures.Run(new CsvTool(), "average units per product", ctx);
        Assert.Contains("Apples: 7.5", avg.Text);
        var stats = await ToolFixtures.Run(new CsvTool(), "what's the max of sales", ctx);
        Assert.Contains("Sales: count 4, sum 2,750.75", stats.Text);
        Assert.Contains("max 1,200.5 (Region North)", stats.Text);
        var top = await ToolFixtures.Run(new CsvTool(), "most common product", ctx);
        Assert.Contains("Apples (2)", top.Text);

        // An .xlsx with a gap in row 3 (cells are read by reference, so columns stay aligned).
        var path = Path.Combine(Path.GetTempPath(), "arctolite-tools-test.xlsx");
        try
        {
            File.WriteAllBytes(path, MakeXlsx());
            var xdoc = new AIDocument(path, "scores.xlsx", "");
            var x = await ToolFixtures.Run(new SpreadsheetTool(), "average of the score column", ToolFixtures.Context(docs: new[] { xdoc }));
            Assert.Contains("Score: count 3, sum 255, average 85", x.Text);
            var t = DataTable.ReadXlsx(File.OpenRead(path))!;
            Assert.Equal(new[] { "Name", "Team", "Score" }, t.Columns);
            Assert.Equal("", t.Cell(1, 1));
            Assert.Equal("80", t.Cell(1, 2));
        }
        finally { File.Delete(path); }
        Assert.Equal(28, DataTable.ColumnIndex("AB12"));
    }

    static byte[] MakeXlsx()
    {
        var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            void Add(string name, string xml) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(xml); }
            const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Add("xl/workbook.xml", $"<workbook xmlns=\"{S}\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Scores\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Add("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            Add("xl/sharedStrings.xml", $"<sst xmlns=\"{S}\"><si><t>Name</t></si><si><t>Team</t></si><si><t>Score</t></si><si><t>Ann</t></si><si><t>Red</t></si><si><t>Bob</t></si><si><t>Cy</t></si></sst>");
            Add("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{S}\"><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"s\"><v>1</v></c><c r=\"C1\" t=\"s\"><v>2</v></c></row>" +
                "<row r=\"2\"><c r=\"A2\" t=\"s\"><v>3</v></c><c r=\"B2\" t=\"s\"><v>4</v></c><c r=\"C2\"><v>90</v></c></row>" +
                "<row r=\"3\"><c r=\"A3\" t=\"s\"><v>5</v></c><c r=\"C3\"><v>80</v></c></row>" +
                "<row r=\"4\"><c r=\"A4\" t=\"s\"><v>6</v></c><c r=\"B4\" t=\"s\"><v>4</v></c><c r=\"C4\"><v>85</v></c></row>" +
                "</sheetData></worksheet>");
        }
        return ms.ToArray();
    }
}

/// <summary>Picking, limits, timeouts, forced tools and the engine's hooks.</summary>
public class AIToolRouterTests
{
    sealed class FakeTool(string key, double score, Func<CancellationToken, Task<ToolOutput?>> run, bool internet = false, bool onByDefault = true) : IAITool
    {
        public string Key => key;
        public string Name => key + " tool";
        public string Category => "Suite";
        public string Description => "test";
        public string Example => key;
        public bool UsesInternet => internet;
        public bool OnByDefault => onByDefault;
        public int Runs;
        public string? LastQuestion;
        public double Match(string question) => question.Contains("go") ? score : 0;
        public Task<ToolOutput?> RunAsync(string question, ToolContext ctx, CancellationToken ct) { Interlocked.Increment(ref Runs); LastQuestion = question; return run(ct); }
    }

    static Func<CancellationToken, Task<ToolOutput?>> Says(string key, bool instant = false) => _ => Task.FromResult<ToolOutput?>(new ToolOutput(key, key, key + " says hi", Instant: instant));

    static ToolContext Ctx(AISettings? s = null) => ToolFixtures.Context(settings: s ?? new AISettings());

    [Fact]
    public async Task Runs_the_best_three_in_parallel_and_reports_steps()
    {
        var tools = Enumerable.Range(0, 5).Select(i => new FakeTool("t" + i, 0.5 + i * 0.1, Says("t" + i))).ToList();
        var router = new ToolRouter(tools);
        var steps = new List<AIEvent>();
        var run = await router.RunAsync("go", null, Ctx(), steps.Add, CancellationToken.None);
        Assert.Equal(new[] { "t4", "t3", "t2" }, run.Outputs.Select(o => o.ToolKey));
        Assert.Equal(3, steps.OfType<AIStep>().Count(s => s.Stage == "tool"));
        Assert.Equal(0, tools[0].Runs);
        Assert.Equal("go", run.Question);
    }

    [Fact]
    public async Task Slow_and_failing_tools_are_skipped()
    {
        var slow = new FakeTool("slow", 0.9, async ct => { await Task.Delay(TimeSpan.FromSeconds(30), ct); return new ToolOutput("slow", "", ""); });
        var bad = new FakeTool("bad", 0.8, _ => throw new InvalidOperationException("boom"));
        var good = new FakeTool("good", 0.7, Says("good"));
        var logged = new List<string>();
        var router = new ToolRouter(new IAITool[] { slow, bad, good }) { Limit = TimeSpan.FromMilliseconds(300), Log = logged.Add };
        var sw = Stopwatch.StartNew();
        var run = await router.RunAsync("go", null, Ctx(), null, CancellationToken.None);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Equal("good", Assert.Single(run.Outputs).ToolKey);
        Assert.Contains(logged, l => l.StartsWith("bad: boom"));
    }

    [Fact]
    public async Task Slash_commands_and_forced_tools()
    {
        var a = new FakeTool("alpha", 0.9, Says("alpha"));
        var b = new FakeTool("beta", 0, Says("beta"));
        var router = new ToolRouter(new IAITool[] { a, b });
        var run = await router.RunAsync("/beta tell me", null, Ctx(), null, CancellationToken.None);
        Assert.Equal("beta", run.Outputs[0].ToolKey);
        Assert.Equal("tell me", b.LastQuestion);
        Assert.Equal("tell me", run.Question);
        Assert.Same(b, run.Forced);
        // Forced through the options: the question is unchanged and only the forced tool runs.
        var run2 = await router.RunAsync("go on", "beta", Ctx(), null, CancellationToken.None);
        Assert.Equal(new[] { "beta" }, run2.Outputs.Select(o => o.ToolKey));
        Assert.Equal("go on", run2.Question);
        // Unknown "commands" are just text.
        Assert.Null(router.ParseCommand("/etc/hosts is where").Tool);
        Assert.Equal("/nope go", (await router.RunAsync("/nope go", null, Ctx(), null, CancellationToken.None)).Question);
        // "/beta" alone: the question becomes the tool's name.
        Assert.Equal("beta tool", (await router.RunAsync("/beta", null, Ctx(), null, CancellationToken.None)).Question);
        // A forced tool runs even when tools are off, but never one needing the internet while offline.
        var net = new FakeTool("net", 0.9, Says("net"), internet: true);
        var r2 = new ToolRouter(new IAITool[] { net });
        Assert.Empty((await r2.RunAsync("/net go", null, Ctx(new AISettings { Offline = true }), null, CancellationToken.None)).Outputs);
        Assert.Single((await r2.RunAsync("/net go", null, Ctx(new AISettings { ToolsEnabled = false }), null, CancellationToken.None)).Outputs);
    }

    [Fact]
    public void Settings_switch_tools_on_and_off()
    {
        var net = new FakeTool("net", 0.9, Says("net"), internet: true);
        var opt = new FakeTool("opt", 0.8, Says("opt"), onByDefault: false);
        var plain = new FakeTool("plain", 0.7, Says("plain"));
        var router = new ToolRouter(new IAITool[] { net, opt, plain });
        Assert.Equal(new[] { "net", "plain" }, router.Choose("go", new AISettings()).Select(c => c.Tool.Key));
        Assert.Equal(new[] { "net", "opt", "plain" }, router.Choose("go", new AISettings { EnabledOptionalTools = { "opt" } }).Select(c => c.Tool.Key));
        Assert.Equal(new[] { "plain" }, router.Choose("go", new AISettings { Offline = true }).Select(c => c.Tool.Key));
        Assert.Equal(new[] { "plain" }, router.Choose("go", new AISettings { DisabledTools = { "net" } }).Select(c => c.Tool.Key));
        Assert.Empty(router.Choose("go", new AISettings { ToolsEnabled = false }));
        Assert.Empty(router.Choose("stop", new AISettings()));
    }

    [Fact]
    public async Task An_instant_best_answer_stands_alone_and_weak_matches_drop_beside_a_strong_one()
    {
        var instant = new FakeTool("calc2", 0.95, Says("calc2", instant: true));
        var other = new FakeTool("other", 0.7, Says("other"));
        var weak = new FakeTool("weak", 0.55, Says("weak"));
        var router = new ToolRouter(new IAITool[] { weak, other, instant });
        Assert.Equal(new[] { "calc2", "other" }, router.Choose("go", new AISettings()).Select(c => c.Tool.Key));
        var run = await router.RunAsync("go", null, Ctx(), null, CancellationToken.None);
        Assert.Equal("calc2", Assert.Single(run.Outputs).ToolKey);
        Assert.NotNull(run.Instant);
    }

    [Fact]
    public void Added_tools_replace_ones_with_the_same_key()
    {
        var router = new ToolRouter();
        int before = router.Tools.Count;
        router.Add(new FakeTool("mytool", 0.9, Says("mytool")));
        router.Add(new FakeTool("calc", 0.9, Says("calc")));
        Assert.Equal(before + 1, router.Tools.Count);
        Assert.IsNotType<CalculatorTool>(router.Find("/calc"));
    }

    [Fact]
    public async Task Engine_answers_instantly_from_a_tool_without_a_model()
    {
        var dir = Directory.CreateTempSubdirectory("ai-tools").FullName;
        try
        {
            await using var engine = new AIEngine(dir, new AISettings(), new HttpClient(new FakeHandler()), Array.Empty<ISearchProvider>());
            IAIEngine api = engine;
            Assert.Contains(api.Tools, t => t.Key == "calc");
            Assert.False(api.IsToolEnabled(api.Tools.Single(t => t.Key == "ip")));
            Assert.True(api.IsToolEnabled(api.Tools.Single(t => t.Key == "weather")));
            api.AddTool(new FakeTool("suite1", 0.9, Says("suite1")));
            Assert.Contains(api.Tools, t => t.Key == "suite1");

            var events = new List<AIEvent>();
            await foreach (var e in engine.AskAsync(0, "what is 6 * 7?", new AskOptions(WebSearch: false), CancellationToken.None)) events.Add(e);
            var result = Assert.Single(events.OfType<AIToolResult>());
            Assert.Contains("= 42", result.Output.Text);
            Assert.IsType<AIDone>(events[^1]);
            Assert.Contains(events.OfType<AIStep>(), s => s.Stage == "tool");

            events.Clear();
            await foreach (var e in engine.AskAsync(0, "/uuid", new AskOptions(WebSearch: false), CancellationToken.None)) events.Add(e);
            Assert.Equal("uuid", Assert.Single(events.OfType<AIToolResult>()).Output.ToolKey);
        }
        finally { Directory.Delete(dir, true); }
    }
}
