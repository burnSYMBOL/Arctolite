using System.Diagnostics;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.AI.Tools;

// Each built-in tool once, against the live services (or the questions given on the command line).
var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };
// "offline": the internet tools off (as with no Wi-Fi) and the offline questions instead.
bool offline = args is ["offline"];
var settings = new AISettings { HomePlace = offline ? "" : "London", EnabledOptionalTools = { "stocks", "ip" }, Offline = offline };
var router = new ToolRouter { Limit = TimeSpan.FromSeconds(15), Log = m => Console.WriteLine("    ! " + m) };
var ctx = new ToolContext(http, settings, DateTimeOffset.Now, false) { Culture = "en-US" };

// "forced": every "/key bare input" command, through the same path the engine uses (ToolRouter.RunAsync with the command).
var questions = args is ["forced"] ? Smoke.Forced : offline ? Smoke.Offline.Select(q => q.Question).ToArray() : args.Length > 0 ? args : Smoke.Questions.Select(q => q.Question).ToArray();
var results = new List<(string Key, bool Ok, string Note)>();
foreach (var q in questions)
{
    var expected = Smoke.Questions.Concat(Smoke.Offline).FirstOrDefault(x => x.Question == q).Key ?? (q.StartsWith('/') ? q[1..].Split(' ')[0] : null);
    var sw = Stopwatch.StartNew();
    var (cmd, rest) = router.ParseCommand(q);
    var chosen = router.Choose(cmd is null ? q : rest, settings, null, cmd);
    Console.WriteLine($"\n=== {q}\n    {(cmd is null ? "matched" : "forced")}: {string.Join(", ", chosen.Select(c => $"{c.Tool.Key} {c.Score:0.00}"))}{(cmd is null ? "" : $" ← \"{ToolRouter.ForcedQuestion(cmd, rest)}\"")}");
    var run = await router.RunAsync(q, null, ctx, e => { }, CancellationToken.None);
    foreach (var o in run.Outputs)
    {
        Console.WriteLine($"--- [{o.ToolKey}] {o.Title}{(o.Instant ? " (instant)" : "")}{(o.Url is null ? "" : " <" + o.Url + ">")}{(o.Png is null ? "" : $" PNG {o.Png.Length} bytes")}");
        Console.WriteLine(Indent(o.Markdown ?? o.Text));
        if (o.Markdown is not null && o.Text != o.Markdown) Console.WriteLine("    [text " + o.Text.Length + " chars] " + o.Text.Replace("\n", " ⏎ ")[..Math.Min(300, o.Text.Length)]);
    }
    if (expected is not null)
    {
        bool ok = run.Outputs.Any(o => o.ToolKey == expected);
        results.Add((expected, ok, $"{sw.ElapsedMilliseconds} ms"));
    }
}
if (results.Count > 0)
{
    Console.WriteLine("\n==== Summary");
    foreach (var r in results) Console.WriteLine($"{(r.Ok ? "OK  " : "FAIL")} {r.Key,-10} {r.Note}");
}

static string Indent(string s) => string.Join("\n", s.Split('\n').Take(40).Select(l => "    " + l));

static class Smoke
{
    public static readonly string[] Forced =
    {
        "/wiki Ada Lovelace", "/define serendipity", "/books Dune", "/country Japan", "/place Eiffel Tower", "/econ unemployment", "/nasa moon landing",
        "/research climate change", "/time Tokyo", "/roman 2026", "/random dice", "/hash hello", "/qr hello", "/github dotnet/runtime", "/pypi requests",
        "/npm react", "/encode base64 hello", "/weather Paris", "/sun Tokyo", "/sci sin(30)", "/air Delhi", "/quake Japan", "/arxiv transformers",
        "/cite Deep learning LeCun", "/news tech", "/holiday Germany", "/stocks AAPL", "/currency 100 usd eur", "/date christmas", "/moon", "/uuid", "/password",
        "/text hello world", "/json {\"a\":1}", "/color #336699", "/base 255", "/calc 2+2", "/convert 5 km to miles", "/percent 15% of 80", "/site example.com",
        "/ip", "/bmi 70 kg 175 cm", "/loan 200000 at 5% for 30 years",
    };

    public static readonly (string Key, string Question)[] Offline =
    {
        ("eclipse", "When is the next solar eclipse visible in Ohio?"),
        ("sun", "What time is sunrise tomorrow?"),
        ("date", "How many days until Christmas?"),
        ("convert", "Convert 12 miles to kilometers."),
        ("element", "What's the atomic number of iron?"),
        ("moon", "When is the next full moon?"),
        ("eclipse", "next lunar eclipse visible from Tokyo"),
        ("sun", "sunset in Columbus, Ohio"),
    };

    public static readonly (string Key, string Question)[] Questions =
    {
        ("weather", "weather in Paris tomorrow"),
        ("air", "air quality in Delhi"),
        ("sun", "sunset in Lisbon"),
        ("currency", "convert 100 usd to eur"),
        ("wiki", "wikipedia Ada Lovelace"),
        ("define", "define serendipity"),
        ("research", "research papers on CRISPR gene editing"),
        ("arxiv", "arxiv papers on diffusion models"),
        ("cite", "cite doi 10.1038/nature14539"),
        ("books", "books by Ursula K. Le Guin"),
        ("github", "github repo dotnet/runtime"),
        ("pypi", "pypi package requests"),
        ("npm", "npm package react"),
        ("quake", "recent earthquakes"),
        ("nasa", "nasa images of the crab nebula"),
        ("place", "where is Machu Picchu"),
        ("country", "capital of Australia"),
        ("holiday", "public holidays in Germany"),
        ("econ", "US unemployment rate"),
        ("econ", "GDP of Japan"),
        ("stocks", "stock price of AAPL"),
        ("news", "latest tech news"),
        ("site", "metadata for https://www.wikipedia.org"),
        ("ip", "what is my ip"),
        ("time", "what time is it in Kathmandu"),
    };
}
