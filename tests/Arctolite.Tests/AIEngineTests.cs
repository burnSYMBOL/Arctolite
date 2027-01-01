using System.IO.Compression;
using System.Net;
using System.Text;
using Arctolite.Core.Apps.AI;

namespace Arctolite.Tests;

static class AIFixtures
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "AI", name));
}

/// <summary>A clock tests can move.</summary>
sealed class ManualTime : TimeProvider
{
    public DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}

public class AITextTests
{
    [Fact]
    public void Terms_drop_stop_words_and_match_simple_inflections()
    {
        var t = AIText.Terms("What is the latest stable version of .NET and when was it released?");
        Assert.Equal(new[] { "latest", "stabl", "version", "net", "releas" }, t);
        Assert.Equal(AIText.Stem("release"), AIText.Stem("releases"));
        Assert.Equal(AIText.Stem("release"), AIText.Stem("released"));
        Assert.Equal("9.0.1", AIText.Terms("version 9.0.1")[1]);
        Assert.Equal("librar" + "y", AIText.Stem("libraries"));
    }

    [Fact]
    public void Sentences_respect_abbreviations_and_lines()
    {
        var s = AIText.Sentences("Dr. Smith arrived at 9 a.m. today. It rained, e.g. a lot. Then it stopped!\n- A list item\nLast line");
        Assert.Equal("Dr. Smith arrived at 9 a.m. today.", s[0]);
        Assert.Equal("It rained, e.g. a lot.", s[1]);
        Assert.Equal("Then it stopped!", s[2]);
        Assert.Equal("- A list item", s[3]);
        Assert.Equal("Last line", s[4]);
    }

    [Fact]
    public void Passages_hold_two_to_four_sentences()
    {
        var text = string.Join(" ", Enumerable.Range(1, 30).Select(i => $"Sentence number {i} talks about lighthouses and the keepers who lived there for years."));
        var ps = AIText.Passages(3, text);
        Assert.True(ps.Count >= 7);
        Assert.All(ps, p => Assert.Equal(3, p.Source));
        Assert.All(ps, p => Assert.InRange(AIText.Sentences(p.Text).Count, 1, 4));
        Assert.Equal(Enumerable.Range(0, ps.Count), ps.Select(p => p.Index));
        // A huge "sentence" (a table dump) is cut on words.
        var big = AIText.Passages(1, string.Join(" ", Enumerable.Repeat("word", 1000)));
        Assert.All(big, p => Assert.True(AIText.CountWords(p.Text) <= 140 * 2));
    }

    [Fact]
    public void Token_estimate_is_pessimistic_but_close()
    {
        var english = "The lighthouse on Skerry Point was kept by a family of three, who climbed its steps every evening.";
        int est = AIText.EstimateTokens(english);
        Assert.InRange(est, 22, 40); // Gemma: about 22 tokens
        Assert.True(AIText.EstimateTokens(AIText.TruncateTokens(string.Concat(Enumerable.Repeat(english + " ", 50)), 100)) <= 110);
    }
}

public class Bm25Tests
{
    [Fact]
    public void Ranks_the_matching_document_first()
    {
        var docs = new[]
        {
            "The cat sat on the mat.",
            ".NET 11 was released on November 10, 2026 as the latest version.",
            "Release notes mention many fixes in version 9.",
            "Lighthouses guide ships at night.",
        };
        var bm = new Bm25(docs);
        var scores = bm.ScoreAll("When was the latest .NET version released?");
        Assert.Equal(1, Array.IndexOf(scores, scores.Max()));
        Assert.Equal(0, scores[3]);
        Assert.True(bm.Idf("net") > bm.Idf("version"));
    }

    [Fact]
    public void Select_gives_each_source_its_best_passage_and_stays_in_budget()
    {
        var passages = new List<Passage>();
        for (int s = 1; s <= 3; s++)
            for (int i = 0; i < 10; i++)
                passages.Add(new Passage(s, i, i == 4 ? $"Source {s} says the keeper lit the lighthouse lamp every evening at dusk." : $"Unrelated filler text number {i} about something else entirely, cooking and gardens."));
        var chosen = Bm25.Select(passages, "Who lit the lighthouse lamp?", tokenBudget: 120);
        Assert.Equal(new[] { 1, 2, 3 }, chosen.Where(c => c.Passage.Index == 4).Select(c => c.Passage.Source));
        Assert.True(chosen.Sum(c => AIText.EstimateTokens(c.Passage.Text) + 2) <= 120);
        // Grouped by source, in page order.
        Assert.Equal(chosen.OrderBy(c => c.Passage.Source).ThenBy(c => c.Passage.Index), chosen);
    }

    [Fact]
    public void Select_respects_the_per_source_limit()
    {
        var passages = Enumerable.Range(0, 20).Select(i => new Passage(1, i, $"lighthouse lamp keeper story part {i}")).ToList();
        Assert.Equal(4, Bm25.Select(passages, "lighthouse lamp", 10_000, perSource: 4).Count);
    }
}

public class SearchParserTests
{
    [Fact]
    public void DuckDuckGo_html_page()
    {
        var hits = SearchParsers.DuckDuckGo(AIFixtures.Read("duckduckgo.html"));
        Assert.Equal(10, hits.Count);
        Assert.Equal("https://dotnet.microsoft.com/en-us/download/dotnet", hits[0].Url);
        Assert.Contains(".NET", hits[0].Title);
        Assert.False(string.IsNullOrEmpty(hits[0].Snippet));
        Assert.Equal(Enumerable.Range(1, 10), hits.Select(h => h.Rank));
        Assert.All(hits, h => Assert.DoesNotContain("duckduckgo.com", h.Url));
    }

    [Fact]
    public void DuckDuckGo_lite_page()
    {
        var hits = SearchParsers.DuckDuckGo(AIFixtures.Read("duckduckgo_lite.html"));
        Assert.True(hits.Count >= 8);
        Assert.Equal("https://dotnet.microsoft.com/en-us/download/dotnet", hits[0].Url);
        Assert.Contains("Official .NET downloads", hits[0].Snippet);
    }

    [Fact]
    public void Bing_page_unwraps_click_links()
    {
        var hits = SearchParsers.Bing(AIFixtures.Read("bing.html"));
        Assert.Equal(10, hits.Count);
        Assert.All(hits, h => Assert.StartsWith("http", h.Url));
        Assert.All(hits, h => Assert.DoesNotContain("bing.com/ck", h.Url));
        Assert.Contains(hits, h => h.Url.Contains("foxnews.com"));
        Assert.Equal("https://example.com/a?b=1", SearchParsers.UnwrapBing("https://www.bing.com/ck/a?!&&p=abc&u=a1" + Convert.ToBase64String(Encoding.UTF8.GetBytes("https://example.com/a?b=1")).TrimEnd('=').Replace('+', '-').Replace('/', '_') + "&ntb=1"));
    }

    [Fact]
    public void Yahoo_page_unwraps_redirects()
    {
        var hits = SearchParsers.Yahoo(AIFixtures.Read("yahoo.html"));
        Assert.True(hits.Count >= 7);
        Assert.Equal("https://dotnet.microsoft.com/en-us/download/dotnet", hits[0].Url);
        Assert.Equal("Browse all .NET versions to download | .NET", hits[0].Title);
        Assert.Contains("end of life", hits[0].Snippet);
        Assert.All(hits, h => Assert.DoesNotContain("r.search.yahoo.com", h.Url));
    }

    [Fact]
    public void Yandex_site_search_page()
    {
        var hits = SearchParsers.Yandex(AIFixtures.Read("yandex_site.html"));
        Assert.True(hits.Count >= 5);
        Assert.DoesNotContain(hits, h => h.Url.StartsWith("https://www.google.com/?"));
        Assert.All(hits, h => Assert.False(string.IsNullOrEmpty(h.Title)));
    }

    [Fact]
    public void Google_page_skips_ads_duplicates_and_own_links()
    {
        var hits = SearchParsers.Google(AIFixtures.Read("google_results.html"));
        Assert.Equal(new[] { "https://ai.google.dev/gemma/docs/core", "https://huggingface.co/google/gemma-3-1b-it", "https://developers.googleblog.com/en/introducing-gemma3/" }, hits.Select(h => h.Url));
        Assert.Contains("32K", hits[0].Snippet);
        Assert.Equal("https://example.com/x", SearchParsers.UnwrapGoogle("/url?q=https://example.com/x&sa=U"));
    }

    [Fact]
    public void Startpage_page_skips_ads()
    {
        var hits = SearchParsers.Startpage(AIFixtures.Read("startpage_results.html"));
        Assert.Equal(2, hits.Count);
        Assert.Equal("Okapi BM25 - Wikipedia", hits[0].Title);
        Assert.Contains("ranking function", hits[0].Snippet);
    }

    [Fact]
    public void Brave_cloaked_links_are_not_used()
    {
        Assert.Empty(SearchParsers.Brave(AIFixtures.Read("brave_cloaked.html")));
        var plain = """<div id="results"><div class="snippet" data-type="web"><a href="https://example.org/page"><div class="title">Example page</div></a><div class="generic-snippet"><div class="content">An example snippet.</div></div></div></div>""";
        var hits = SearchParsers.Brave(plain);
        Assert.Equal("https://example.org/page", Assert.Single(hits).Url);
        Assert.Equal("An example snippet.", hits[0].Snippet);
    }

    [Fact]
    public void Url_unwrapping()
    {
        Assert.Equal("https://example.com/a b", SearchParsers.UnwrapDuckDuckGo("//duckduckgo.com/l/?uddg=https%3A%2F%2Fexample.com%2Fa%20b&rut=x"));
        Assert.Equal("https://dotnet.microsoft.com/en-us/download/dotnet", SearchParsers.UnwrapYahoo("https://r.search.yahoo.com/_ylt=A;_ylu=B/RV=2/RE=1/RO=10/RU=https%3a%2f%2fdotnet.microsoft.com%2fen-us%2fdownload%2fdotnet/RK=2/RS=x-"));
        Assert.Null(SearchParsers.CleanUrl("https://www.google.com/search?q=x"));
        Assert.Null(SearchParsers.CleanUrl("javascript:alert(1)"));
        Assert.Equal("https://developers.google.com/maps", SearchParsers.CleanUrl("https://developers.google.com/maps#intro"));
    }

    [Theory]
    [InlineData("google_js_required.html", SearchBlock.JsRequired)]
    [InlineData("google_unsupported.html", SearchBlock.Unsupported)]
    [InlineData("bing_challenge.html", SearchBlock.Captcha)]
    [InlineData("startpage_anubis.html", SearchBlock.JsRequired)]
    public void Block_pages_are_recognised(string fixture, SearchBlock expected)
    {
        var html = AIFixtures.Read(fixture);
        Assert.Empty(SearchParsers.Parse(SearchParsers.Parse(html).Title?.Contains("Startpage") == true ? SearchProviderKind.Startpage : SearchProviderKind.Google, html));
        Assert.Equal(expected, SearchParsers.DetectBlock(200, null, html, 0));
    }

    [Fact]
    public void Block_signals_from_status_and_address()
    {
        Assert.Equal(SearchBlock.RateLimited, SearchParsers.DetectBlock(429, null, "", 0));
        Assert.Equal(SearchBlock.Captcha, SearchParsers.DetectBlock(200, new Uri("https://yandex.com/showcaptchafast?d=1"), "<html></html>", 0));
        Assert.Equal(SearchBlock.Captcha, SearchParsers.DetectBlock(200, new Uri("https://www.google.com/sorry/index?continue=x"), "", 0));
        Assert.Equal(SearchBlock.Consent, SearchParsers.DetectBlock(200, new Uri("https://consent.google.com/ml?continue=x"), "", 0));
        Assert.Equal(SearchBlock.Consent, SearchParsers.DetectBlock(200, null, "<h1>Before you continue to Google</h1>", 0));
        // Real results that merely mention a captcha are results.
        Assert.Equal(SearchBlock.None, SearchParsers.DetectBlock(200, new Uri("https://html.duckduckgo.com/html/"), "how to solve a captcha", 5));
        Assert.Equal(SearchBlock.None, SearchParsers.DetectBlock(200, null, AIFixtures.Read("duckduckgo.html"), 10));
    }

    [Fact]
    public void External_tool_json_is_read_leniently()
    {
        var websearch = """[{"url":"https://a.example/x","title":"A","snippet":"first","domain":"a.example","provider":"duckduckgo"},{"url":"https://b.example/","title":"B","snippet":null}]""";
        var hits = ExternalSearchProvider.ParseJsonHits(SearchProviderKind.WebSearchRs, websearch, 10);
        Assert.Equal(new[] { "https://a.example/x", "https://b.example/" }, hits.Select(h => h.Url));
        Assert.Equal("first", hits[0].Snippet);
        var donsetch = """{"ok":true,"meta":{"confidence":"high"},"results":[{"id":"S1","title":"One","url":"https://one.example/","snippet":"s1"},{"id":"S2","title":"Two","link":"https://two.example/p"}]}""";
        hits = ExternalSearchProvider.ParseJsonHits(SearchProviderKind.DonSeTch, "stats: 2 engines\n" + donsetch, 10);
        Assert.Equal(new[] { "https://one.example/", "https://two.example/p" }, hits.Select(h => h.Url));
        Assert.All(hits, h => Assert.Equal(SearchProviderKind.DonSeTch, h.Provider));
        Assert.Empty(ExternalSearchProvider.ParseJsonHits(SearchProviderKind.DonSeTch, "not json", 10));
        var args = new ExternalSearchProvider(SearchProviderKind.DonSeTch, () => "").Arguments("q", 5);
        Assert.Equal(new[] { "search", "q", "--json", "-q", "--max-results", "5" }, args);
        // A query can't turn into an option.
        Assert.Equal("rm-rf tips", new ExternalSearchProvider(SearchProviderKind.WebSearchRs, () => "").Arguments("--rm-rf tips", 5)[0]);
    }
}

/// <summary>Serves canned responses by host.</summary>
sealed class FakeHandler : HttpMessageHandler
{
    public readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> Routes = new(StringComparer.OrdinalIgnoreCase);
    public readonly List<string> Requests = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        lock (Requests) Requests.Add(request.RequestUri!.Host);
        var resp = Routes.TryGetValue(request.RequestUri!.Host, out var f) ? f(request) : new HttpResponseMessage(HttpStatusCode.NotFound);
        resp.RequestMessage ??= request;
        return Task.FromResult(resp);
    }

    public static HttpResponseMessage Html(string html, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(html, Encoding.UTF8, "text/html") };
}

public class SearchFallbackTests
{
    static (WebSearcher, AIStore, FakeHandler, ManualTime) Setup()
    {
        var time = new ManualTime();
        var store = new AIStore(":memory:", time);
        var handler = new FakeHandler();
        var http = new HttpClient(handler);
        var providers = new ISearchProvider[]
        {
            new HtmlSearchProvider(SearchProviderKind.Google, http), new HtmlSearchProvider(SearchProviderKind.DuckDuckGo, http),
            new HtmlSearchProvider(SearchProviderKind.Bing, http), new HtmlSearchProvider(SearchProviderKind.Yahoo, http),
        };
        return (new WebSearcher(store, providers, time) { HedgeDelay = TimeSpan.FromSeconds(30) }, store, handler, time);
    }

    static readonly SearchContext Ctx = new(true, "us-en");
    const string Q = "latest stable version of .NET release date";

    [Fact]
    public async Task Falls_back_from_a_javascript_wall_and_cools_the_provider_down()
    {
        var (searcher, store, handler, time) = Setup();
        handler.Routes["www.google.com"] = _ => FakeHandler.Html(AIFixtures.Read("google_js_required.html"));
        handler.Routes["html.duckduckgo.com"] = _ => FakeHandler.Html(AIFixtures.Read("duckduckgo.html"));
        var tried = new List<SearchProviderKind>();
        var batches = new List<IReadOnlyList<SearchHit>>();
        var order = new[] { SearchProviderKind.Google, SearchProviderKind.DuckDuckGo, SearchProviderKind.Bing };
        var r = await searcher.SearchAsync(Q, 5, order, Ctx, tried.Add, batches.Add, CancellationToken.None);

        Assert.Equal(5, r.Hits.Count);
        Assert.All(r.Hits, h => Assert.Equal(SearchProviderKind.DuckDuckGo, h.Provider));
        Assert.Equal(new[] { SearchProviderKind.Google, SearchProviderKind.DuckDuckGo }, tried);
        Assert.Equal(SearchOutcome.JsRequired, r.Attempts[0].Outcome);
        Assert.Equal(SearchOutcome.Ok, r.Attempts[1].Outcome);
        Assert.Single(batches);
        var b = store.GetBackoff(SearchProviderKind.Google);
        Assert.NotNull(b);
        Assert.Equal(time.Now + TimeSpan.FromMinutes(30), b!.Until);
        Assert.DoesNotContain("www.bing.com", handler.Requests);

        // Next search: Google is skipped while cooling down; DuckDuckGo answers.
        tried.Clear();
        r = await searcher.SearchAsync(Q, 5, order, Ctx, tried.Add, null, CancellationToken.None);
        Assert.Equal(new[] { SearchProviderKind.DuckDuckGo }, tried);
        Assert.Equal(SearchOutcome.CoolingDown, r.Attempts[0].Outcome);

        // A second wall after the cool-down doubles it.
        time.Now += TimeSpan.FromMinutes(31);
        await searcher.SearchAsync(Q, 5, order, Ctx, null, null, CancellationToken.None);
        b = store.GetBackoff(SearchProviderKind.Google)!;
        Assert.Equal(2, b.Failures);
        Assert.Equal(time.Now + TimeSpan.FromMinutes(60), b.Until);
    }

    [Fact]
    public async Task Rate_limits_and_irrelevant_results_fall_back_and_combine()
    {
        var (searcher, store, handler, _) = Setup();
        handler.Routes["www.google.com"] = _ => FakeHandler.Html("slow down", (HttpStatusCode)429);
        // Bing's page from an automated visitor: real results, but about something else.
        handler.Routes["www.bing.com"] = _ => FakeHandler.Html(AIFixtures.Read("bing.html"));
        handler.Routes["search.yahoo.com"] = _ => FakeHandler.Html(AIFixtures.Read("yahoo.html"));
        var order = new[] { SearchProviderKind.Google, SearchProviderKind.Bing, SearchProviderKind.Yahoo };
        var r = await searcher.SearchAsync(Q, 5, order, Ctx, null, null, CancellationToken.None);
        Assert.Equal(new[] { SearchOutcome.RateLimited, SearchOutcome.Irrelevant, SearchOutcome.Ok }, r.Attempts.Select(a => a.Outcome));
        Assert.Equal(5, r.Hits.Count);
        Assert.Equal(SearchProviderKind.Yahoo, r.Hits[0].Provider);
        Assert.Equal("RateLimited", store.GetBackoff(SearchProviderKind.Google)!.Reason);
        Assert.Null(store.GetBackoff(SearchProviderKind.Bing));
    }

    [Fact]
    public async Task Too_few_results_are_topped_up_from_the_next_provider_without_duplicates()
    {
        var (searcher, _, handler, _) = Setup();
        handler.Routes["www.google.com"] = _ => FakeHandler.Html(AIFixtures.Read("google_results.html"));
        handler.Routes["html.duckduckgo.com"] = _ => FakeHandler.Html("""
            <div class="result"><a class="result__a" href="https://ai.google.dev/gemma/docs/core/">Gemma 3 model overview</a><div class="result__snippet">Gemma 3 context window sizes.</div></div>
            <div class="result"><a class="result__a" href="https://example.org/gemma-context">Gemma 3 context length explained</a><div class="result__snippet">1B has 32K context.</div></div>
            """);
        var r = await searcher.SearchAsync("gemma 3 context length", 5, new[] { SearchProviderKind.Google, SearchProviderKind.DuckDuckGo }, Ctx, null, null, CancellationToken.None);
        Assert.Equal(SearchOutcome.Ok, r.Attempts[0].Outcome);
        Assert.Equal(4, r.Hits.Count); // 3 from Google + 1 new from DuckDuckGo (the other is the same page)
        Assert.Equal(new[] { 1, 2, 3, 4 }, r.Hits.Select(h => h.Rank));
        Assert.Equal("https://example.org/gemma-context", r.Hits[3].Url);
    }

    [Fact]
    public void Dedupe_and_relevance()
    {
        Assert.Equal(WebSearcher.DedupeKey("https://www.example.com/a/"), WebSearcher.DedupeKey("http://example.com/a?utm=1"));
        Assert.NotEqual(WebSearcher.DedupeKey("https://www.youtube.com/watch?v=1"), WebSearcher.DedupeKey("https://www.youtube.com/watch?v=2"));
        var terms = AIText.Terms(Q);
        Assert.True(WebSearcher.IsRelevant(new SearchHit(".NET releases and support", "https://learn.microsoft.com/x", "", SearchProviderKind.Bing, 1), terms));
        Assert.False(WebSearcher.IsRelevant(new SearchHit("Fox News - Breaking News", "https://www.foxnews.com/", "Latest headlines", SearchProviderKind.Bing, 1), terms));
    }

    [Fact]
    public void Cool_down_grows_exponentially_and_is_capped()
    {
        Assert.Equal(TimeSpan.FromMinutes(15), WebSearcher.BaseCooldown(SearchOutcome.Captcha));
        Assert.Null(WebSearcher.BaseCooldown(SearchOutcome.Irrelevant));
        Assert.Null(WebSearcher.BaseCooldown(SearchOutcome.Ok));
    }
}

public class ExtractionTests
{
    [Fact]
    public void Article_text_without_boilerplate()
    {
        var page = ContentExtractor.Extract(AIFixtures.Read("article.html"), new Uri("https://coastal.example/news/lighthouse"));
        Assert.Equal("Lighthouse keepers of the north", page.Title);
        Assert.Equal("Coastal Times", page.SiteName);
        Assert.Equal("2026-03-14", page.Date);
        Assert.Contains("climbed its 140 steps", page.Text);
        Assert.Contains("Margaret Hall", page.Text);
        Assert.Contains("- Height: 37 metres", page.Text);
        Assert.Contains("1872 | Light first lit", page.Text);
        Assert.Contains("Automation arrives", page.Text);
        foreach (var junk in new[] { "cookies", "Sport", "Tweet", "Most read", "Great article", "All rights reserved", "tracking", "Ferry timetable" })
            Assert.DoesNotContain(junk, page.Text);
    }

    [Fact]
    public void Falls_back_to_paragraphs_then_description()
    {
        var bare = "<html><head><meta name='description' content='Only a description here.'></head><body><div>Hi</div></body></html>";
        Assert.Equal("Only a description here.", ContentExtractor.Extract(bare).Text);
        Assert.Equal("2026-11-10", ContentExtractor.DateFromUrl(new Uri("https://x.example/articles/2026/11/10/net-11-ships.aspx")));
        Assert.Null(ContentExtractor.DateFromUrl(new Uri("https://x.example/a/b")));
    }

    [Fact]
    public void Charset_from_header_meta_or_bom()
    {
        var latin = Encoding.Latin1.GetBytes("<meta charset=\"windows-1252\"><p>café £</p>");
        Assert.Contains("café £", PageReader.Decode(latin, null));
        Assert.Contains("café", PageReader.Decode(Encoding.Latin1.GetBytes("café"), "ISO-8859-1"));
        Assert.Equal("é", PageReader.Decode(new byte[] { 0xEF, 0xBB, 0xBF, 0xC3, 0xA9 }, "windows-1252"));
        Assert.Equal("é", PageReader.Decode(new byte[] { 0xC3, 0xA9 }, null));
    }

    [Fact]
    public async Task Page_reader_skips_non_text_and_caches_pages()
    {
        var handler = new FakeHandler();
        handler.Routes["coastal.example"] = _ => FakeHandler.Html(AIFixtures.Read("article.html"));
        handler.Routes["img.example"] = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[10]) { Headers = { ContentType = new("image/png") } } };
        using var store = new AIStore(":memory:");
        var reader = new PageReader(new HttpClient(handler), store);
        var page = await reader.ReadAsync("https://coastal.example/news/lighthouse", CancellationToken.None);
        Assert.NotNull(page);
        Assert.False(page!.FromCache);
        Assert.Equal("html", page.Kind);
        var again = await reader.ReadAsync("https://coastal.example/news/lighthouse", CancellationToken.None);
        Assert.True(again!.FromCache);
        Assert.Single(handler.Requests, "coastal.example");
        Assert.Null(await reader.ReadAsync("https://img.example/a.png", CancellationToken.None));
    }
}

public class DocumentReaderTests
{
    static MemoryStream Zip(params (string Name, string Xml)[] parts)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, xml) in parts)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void Reads_word_paragraphs_tables_and_title()
    {
        const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var doc = $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document xmlns:w="{W}"><w:body>
              <w:p><w:r><w:t>Quarterly report</w:t></w:r></w:p>
              <w:p><w:r><w:t xml:space="preserve">Sales rose </w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t>12%</w:t></w:r><w:r><w:tab/><w:t>overall.</w:t></w:r></w:p>
              <w:tbl><w:tr><w:tc><w:p><w:r><w:t>Region</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Sales</w:t></w:r></w:p></w:tc></w:tr>
                     <w:tr><w:tc><w:p><w:r><w:t>North</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>40</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
            </w:body></w:document>
            """;
        var core = """<cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title>Q3 Report</dc:title></cp:coreProperties>""";
        var (text, title) = DocumentReader.ReadDocx(Zip(("word/document.xml", doc), ("docProps/core.xml", core)));
        Assert.Equal("Q3 Report", title);
        var lines = AIText.Tidy(text).Split('\n');
        Assert.Equal("Quarterly report", lines[0]);
        Assert.Equal("Sales rose 12% overall.", lines[1]);
        Assert.Contains("Region | Sales |", lines);
        Assert.Contains("North | 40 |", lines);
    }

    [Fact]
    public void Reads_excel_sheets_with_shared_and_inline_strings()
    {
        const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var wb = $"""<workbook xmlns="{S}" xmlns:r="{R}"><sheets><sheet name="Budget" sheetId="1" r:id="rId1"/></sheets></workbook>""";
        var rels = """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="worksheet" Target="worksheets/sheet1.xml"/></Relationships>""";
        var shared = $"""<sst xmlns="{S}"><si><t>Item</t></si><si><r><t>Co</t></r><r><t>st</t></r></si><si><t>Rent</t><rPh><t>ignored</t></rPh></si></sst>""";
        var sheet = $"""
            <worksheet xmlns="{S}"><sheetData>
              <row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c></row>
              <row r="2"><c r="A2" t="s"><v>2</v></c><c r="B2"><v>1200.5</v></c><c r="C2" t="b"><v>1</v></c></row>
              <row r="3"><c r="A3" t="inlineStr"><is><t>Food</t></is></c><c r="B3"><f>SUM(1,2)</f><v>300</v></c></row>
            </sheetData></worksheet>
            """;
        var text = DocumentReader.ReadXlsx(Zip(("xl/workbook.xml", wb), ("xl/_rels/workbook.xml.rels", rels), ("xl/sharedStrings.xml", shared), ("xl/worksheets/sheet1.xml", sheet)));
        Assert.Equal("## Budget\nItem | Cost\nRent | 1200.5 | TRUE\nFood | 300\n\n", text);
    }

    [Fact]
    public void Reads_files_by_extension_and_returns_null_on_failure()
    {
        var dir = Directory.CreateTempSubdirectory("ai-docs").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "notes.md"), "# Notes\n\nThe meeting is on Tuesday.");
            var md = DocumentReader.Read(Path.Combine(dir, "notes.md"))!;
            Assert.Equal("notes", md.Title);
            Assert.Contains("Tuesday", md.Text);
            File.WriteAllText(Path.Combine(dir, "page.html"), AIFixtures.Read("article.html"));
            var html = DocumentReader.Read(Path.Combine(dir, "page.html"))!;
            Assert.Equal("Lighthouse keepers of the north", html.Title);
            File.WriteAllText(Path.Combine(dir, "bad.docx"), "not a zip");
            Assert.Null(DocumentReader.Read(Path.Combine(dir, "bad.docx")));
            Assert.Null(DocumentReader.Read(Path.Combine(dir, "missing.txt")));
            Assert.Equal("Hello\nWorld", AIText.Tidy(DocumentReader.StripRtf(@"{\rtf1\ansi{\fonttbl\f0 Arial;}\f0 Hello\par World}")));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class LlamaProtocolTests
{
    [Fact]
    public async Task Sse_reader_handles_comments_crlf_split_data_and_done()
    {
        var raw = ": keep-alive\r\n\r\ndata: {\"choices\":[{\"delta\":{\"content\":\"Hel\"}}]}\r\n\r\nevent: x\ndata: {\"choices\":[{\"delta\":\n" +
                  "data: {\"content\":\"lo\"}}]}\n\ndata: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":12,\"completion_tokens\":2},\"timings\":{\"predicted_per_second\":42.5}}\n\ndata: [DONE]\n\n";
        var items = new List<string>();
        await foreach (var d in Sse.ReadDataAsync(new MemoryStream(Encoding.UTF8.GetBytes(raw)), CancellationToken.None)) items.Add(d);
        Assert.Equal(4, items.Count);
        Assert.Equal("[DONE]", items[3]);
        var chunks = items.Take(3).Select(LlamaServer.ParseChunk).ToList();
        Assert.Equal("Hel", chunks[0]!.Text);
        Assert.Equal("lo", chunks[1]!.Text);
        Assert.Equal("stop", chunks[2]!.FinishReason);
        Assert.Equal(12, chunks[2]!.PromptTokens);
        Assert.Equal(2, chunks[2]!.AnswerTokens);
        Assert.Equal(42.5, chunks[2]!.TokensPerSecond);
        Assert.Equal("boom", LlamaServer.ParseChunk("{\"error\":{\"message\":\"boom\"}}")!.Error);
        Assert.Null(LlamaServer.ParseChunk("not json"));
        // timings without usage
        var t = LlamaServer.ParseChunk("{\"choices\":[],\"timings\":{\"prompt_n\":100,\"predicted_n\":7}}")!;
        Assert.Equal((100, 7), (t.PromptTokens!.Value, t.AnswerTokens!.Value));
    }

    [Fact]
    public void Request_and_arguments()
    {
        var json = LlamaServer.ChatRequestJson(new[] { new ChatMessage("system", "s"), new ChatMessage("user", "q \"x\"") }, 300, 0.4);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("stream").GetBoolean());
        Assert.Equal(300, doc.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.Equal("q \"x\"", doc.RootElement.GetProperty("messages")[1].GetProperty("content").GetString());
        var args = new LlamaOptions("llama-server", "m.gguf", 4096, 4, false).Arguments(1234);
        string Arg(string flag) => args[args.ToList().IndexOf(flag) + 1];
        Assert.Equal("127.0.0.1", Arg("--host"));
        Assert.Equal("4096", Arg("-c"));
        Assert.Equal("4", Arg("-t"));
        Assert.Equal("0", Arg("-ngl"));
        Assert.DoesNotContain("--api-key", args); // passed in LLAMA_API_KEY instead
        Assert.True(LlamaServer.LooksLikeBindFailure("main: couldn't bind HTTP server socket, hostname: 127.0.0.1, port: 5000"));
        Assert.False(LlamaServer.LooksLikeBindFailure("error loading model"));
        Assert.Contains("--jinja", args);
        Assert.DoesNotContain("--no-mmap", args);
        Assert.Equal("99", Arg2(new LlamaOptions("x", "m", 4096, 4, true).Arguments(1), "-ngl"));
        static string Arg2(IReadOnlyList<string> a, string f) => a[a.ToList().IndexOf(f) + 1];
        Assert.InRange(LlamaOptions.AutoThreads(), 1, 8);
    }

    [Fact]
    public void Downloads_are_pinned_for_each_platform()
    {
        Assert.Equal("llama-b13002-bin-win-cpu-x64.zip", AIDownloads.RuntimeFor(System.Runtime.InteropServices.Architecture.X64, true, false, false, false)!.Name);
        Assert.Equal("llama-b13002-bin-win-vulkan-arm64.zip", AIDownloads.RuntimeFor(System.Runtime.InteropServices.Architecture.Arm64, true, false, false, true)!.Name);
        Assert.Equal("llama-b13002-bin-macos-arm64.tar.gz", AIDownloads.RuntimeFor(System.Runtime.InteropServices.Architecture.Arm64, false, true, false, true)!.Name);
        Assert.Null(AIDownloads.RuntimeFor(System.Runtime.InteropServices.Architecture.X86, true, false, false, false));
        Assert.All(AIDownloads.Runtimes.Values.Append(AIDownloads.Model), a => Assert.Matches("^[0-9a-f]{64}$", a.Sha256));
        Assert.Equal(806_058_240, AIDownloads.Model.Size);
        Assert.True(AIDownloads.Needed("llama-server.exe"));
        Assert.True(AIDownloads.Needed("llama-b13002/llama-server"));
        Assert.True(AIDownloads.Needed("ggml-cpu-haswell.dll"));
        Assert.True(AIDownloads.Needed("llama-server-impl.dll"));
        Assert.False(AIDownloads.Needed("llama-cli-impl.dll"));
        Assert.False(AIDownloads.Needed("llama-bench.exe"));
        Assert.True(AIDownloads.Needed("llama-b13002/libggml-base.1.dylib"));
        Assert.Equal("https://ai.google.dev/gemma/terms", AIEngine.GemmaTermsUrl);
        Assert.Equal(AIDownloads.Model.Size + AIDownloads.RuntimeFor(false)!.Size, AIEngine.DownloadSizeBytes(new AISettings()));
    }

    [Fact]
    public async Task Download_resumes_and_verifies()
    {
        var content = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("0123456789", 1000)));
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content));
        var asset = new AIAsset("f.bin", "https://dl.example/f.bin", content.Length, sha, "x");
        var handler = new FakeHandler();
        long? rangeFrom = null;
        handler.Routes["dl.example"] = req =>
        {
            rangeFrom = req.Headers.Range?.Ranges.First().From;
            int from = (int)(rangeFrom ?? 0);
            var r = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(content[from..]) };
            return r;
        };
        var dir = Directory.CreateTempSubdirectory("ai-dl").FullName;
        try
        {
            var dest = Path.Combine(dir, "f.bin");
            File.WriteAllBytes(dest + ".part", content[..4000]);
            var reports = new List<DownloadProgress>();
            await AIDownloads.DownloadAsync(new HttpClient(handler), asset, dest, new SyncProgress(reports.Add), "file", CancellationToken.None);
            Assert.Equal(4000, rangeFrom);
            Assert.Equal(content, File.ReadAllBytes(dest));
            Assert.False(File.Exists(dest + ".part"));
            Assert.Equal(content.Length, reports[^1].Done);

            var bad = asset with { Sha256 = new string('0', 64) };
            File.Delete(dest);
            await Assert.ThrowsAsync<InvalidDataException>(() => AIDownloads.DownloadAsync(new HttpClient(handler), bad, dest, null, "file", CancellationToken.None));
            Assert.False(File.Exists(dest));
            Assert.False(File.Exists(dest + ".part"));
        }
        finally { Directory.Delete(dir, true); }
    }

    sealed class SyncProgress(Action<DownloadProgress> a) : IProgress<DownloadProgress> { public void Report(DownloadProgress v) => a(v); }
}

public class PromptTests
{
    static AIMessage M(string role, string text) => new(0, role, text, Array.Empty<AISource>(), DateTimeOffset.UtcNow);

    [Fact]
    public void Prompt_fits_the_context_with_long_sources()
    {
        var settings = new AISettings();
        var longText = string.Join(" ", Enumerable.Range(0, 3000).Select(i => $"Fact {i}: the lighthouse lamp was lit at dusk by the keeper."));
        var sources = Enumerable.Range(1, 5).Select(i => new SourceText(i, $"Source {i}", $"https://s{i}.example/", $"s{i}.example", i == 1 ? "2026-01-01" : null, longText, "snippet")).ToList();
        var history = new[] { M("user", "Earlier question?"), M("assistant", string.Concat(Enumerable.Repeat("A long earlier answer. ", 200))) };
        var p = PromptBuilder.Build("Who lit the lighthouse lamp?", sources, history, settings, new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero));
        Assert.True(p.EstimatedTokens <= settings.ContextSize - settings.MaxAnswerTokens, $"{p.EstimatedTokens} tokens");
        Assert.True(p.SourceTokens > 1500, $"only {p.SourceTokens} tokens of sources");
        Assert.Equal(new[] { "system", "user", "assistant", "user" }, p.Messages.Select(m => m.Role));
        var last = p.Messages[^1].Content;
        Assert.Contains("[1] Source 1 — s1.example (2026-01-01)", last);
        Assert.Contains("[5] Source 5", last);
        Assert.Contains("Question: Who lit the lighthouse lamp?", last);
        Assert.Contains("Friday 4 December 2026", p.Messages[0].Content);
        Assert.Contains("[1]", p.Messages[0].Content);
        Assert.True(AIText.EstimateTokens(p.Messages[2].Content) <= 240);
    }

    [Fact]
    public void Without_sources_it_is_plain_chat()
    {
        var p = PromptBuilder.Build("Hello?", Array.Empty<SourceText>(), Array.Empty<AIMessage>(), new AISettings { SystemPrompt = "Be cheerful." }, DateTimeOffset.UtcNow);
        Assert.Equal(2, p.Messages.Count);
        Assert.Equal("Hello?", p.Messages[1].Content);
        // 3.19: the custom prompt ends the fixed part; only the date follows it.
        Assert.Contains("\n\nBe cheerful.\nToday is ", p.Messages[0].Content);
        Assert.DoesNotContain("sources", p.Messages[0].Content);
    }

    [Fact]
    public void History_alternates_and_keeps_the_newest_turns()
    {
        var msgs = new List<AIMessage> { M("assistant", "orphan"), M("user", "q1"), M("assistant", "a1"), M("user", "q2"), M("user", "q2 again"), M("assistant", "a2") };
        for (int i = 3; i < 10; i++) { msgs.Add(M("user", "q" + i)); msgs.Add(M("assistant", "a" + i)); }
        var h = PromptBuilder.History(msgs);
        Assert.Equal(8, h.Count);
        Assert.Equal("user", h[0].Role);
        Assert.Equal("a9", h[^1].Content);
        for (int i = 1; i < h.Count; i++) Assert.NotEqual(h[i - 1].Role, h[i].Role);
    }
}

public class AIStoreTests
{
    [Fact]
    public void Conversations_messages_and_full_text_search()
    {
        using var store = new AIStore(":memory:");
        var a = store.CreateConversation("Lighthouses");
        var b = store.CreateConversation("Recipes");
        store.AddMessage(a, "user", "Who kept the lighthouse on Skerry Point?");
        store.AddMessage(a, "assistant", "Margaret Hall kept it for 31 years [1].", new[] { new AISource(1, "Coastal Times", "https://c.example/", "c.example", null) });
        store.AddMessage(b, "user", "How do I bake sourdough bread?");
        var msgs = store.Messages(a);
        Assert.Equal(2, msgs.Count);
        Assert.Equal("https://c.example/", Assert.Single(msgs[1].Sources).Url);
        Assert.Empty(msgs[0].Sources);

        var found = store.Search("margaret kep");
        Assert.Equal(a, Assert.Single(found).Conversation.Id);
        Assert.Contains("Margaret", found[0].Snippet);
        Assert.Empty(store.Search("\" OR NEAR( *"));
        Assert.Equal(b, Assert.Single(store.Search("sourdough")).Conversation.Id);

        store.SetPinned(b, true);
        store.Rename(a, "Skerry Point");
        var list = store.Conversations();
        Assert.Equal(b, list[0].Id);
        Assert.Equal("Skerry Point", list.Single(c => c.Id == a).Title);

        store.Delete(a);
        Assert.Empty(store.Search("margaret"));
        Assert.Empty(store.Messages(a));
        store.DeleteAll();
        Assert.Empty(store.Conversations());
        Assert.Empty(store.Search("sourdough"));
    }

    [Fact]
    public void Documents_are_searchable()
    {
        using var store = new AIStore(":memory:");
        store.IndexDocument(new AIDocument("/docs/report.docx", "Q3 Report", "Sales rose 12% in the north region."));
        store.IndexDocument(new AIDocument("/docs/notes.md", "Notes", "Meeting on Tuesday about the lighthouse museum."));
        store.IndexDocument(new AIDocument("/docs/report.docx", "Q3 Report", "Sales rose 15% in the north region.")); // replaced
        var m = Assert.Single(store.SearchDocuments("north sales"));
        Assert.Equal("/docs/report.docx", m.Path);
        Assert.Contains("15%", m.Snippet);
        Assert.Equal("Notes", Assert.Single(store.SearchDocuments("museum")).Title);
        store.RemoveDocument("/docs/notes.md");
        Assert.Empty(store.SearchDocuments("museum"));
    }

    [Fact]
    public void Caches_expire_and_the_page_cache_is_trimmed()
    {
        var time = new ManualTime();
        using var store = new AIStore(":memory:", time) { MaxPageCacheBytes = 1000 };
        var hits = new[] { new SearchHit("T", "https://a.example/", "s", SearchProviderKind.DuckDuckGo, 1) };
        store.PutSearch("k", "q", hits);
        Assert.Equal("https://a.example/", store.GetSearch("k", TimeSpan.FromHours(24))![0].Url);
        time.Now += TimeSpan.FromHours(25);
        Assert.Null(store.GetSearch("k", TimeSpan.FromHours(24)));

        for (int i = 0; i < 6; i++)
        {
            store.PutPage(new CachedPage($"https://p{i}.example/", "t", "s", null, new string('x', 300), "html", time.Now));
            time.Now += TimeSpan.FromMinutes(1);
        }
        Assert.NotNull(store.GetPage("https://p0.example/", TimeSpan.FromDays(1)));
        store.PruneCache(TimeSpan.FromDays(7));
        Assert.True(store.PageCacheBytes() <= 1000);
        Assert.Null(store.GetPage("https://p0.example/", TimeSpan.FromDays(1))); // oldest went first
        Assert.NotNull(store.GetPage("https://p5.example/", TimeSpan.FromDays(1)));
        store.ClearCache();
        Assert.Equal(0, store.PageCacheBytes());
    }

    [Fact]
    public async Task Store_is_safe_from_many_threads()
    {
        using var store = new AIStore(":memory:");
        var c = store.CreateConversation("Busy");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(t => Task.Run(() =>
        {
            for (int i = 0; i < 25; i++)
            {
                store.AddMessage(c, "user", $"thread {t} message {i}");
                store.Search("message");
                store.Conversations();
            }
        })));
        Assert.Equal(200, store.Messages(c).Count);
    }

    [Fact]
    public void Back_off_round_trips()
    {
        using var store = new AIStore(":memory:");
        var until = new DateTimeOffset(2026, 12, 4, 13, 0, 0, TimeSpan.Zero);
        store.SetBackoff(new ProviderBackoff(SearchProviderKind.Yandex, until, 3, "Captcha"));
        Assert.Equal(new ProviderBackoff(SearchProviderKind.Yandex, until, 3, "Captcha"), store.GetBackoff(SearchProviderKind.Yandex));
        Assert.Single(store.Backoffs());
        store.ClearBackoff(SearchProviderKind.Yandex);
        Assert.Null(store.GetBackoff(SearchProviderKind.Yandex));
    }
}

public class AIEngineSmokeTests
{
    [Fact]
    public async Task Not_installed_engine_reports_and_fails_cleanly()
    {
        var dir = Directory.CreateTempSubdirectory("ai-engine").FullName;
        try
        {
            await using var engine = new AIEngine(dir, new AISettings(), new HttpClient(new FakeHandler()), Array.Empty<ISearchProvider>());
            Assert.False(engine.IsInstalled);
            Assert.Equal(AIState.NotInstalled, engine.Status.State);
            long created = 0;
            engine.ConversationCreated += id => created = id;
            var events = new List<AIEvent>();
            await foreach (var e in engine.AskAsync(0, "Hello?", new AskOptions(WebSearch: false), CancellationToken.None)) events.Add(e);
            Assert.IsType<AIFailed>(events[^1]);
            Assert.NotEqual(0, created);
            Assert.Equal("Hello?", Assert.Single(engine.Store.Messages(created)).Text);
            var u = engine.Usage();
            Assert.Equal(0, u.ModelProcessBytes);
            Assert.True(u.SystemTotalBytes > 0);
        }
        finally { Directory.Delete(dir, true); }
    }
}


public class AIRobustnessTests
{
    static readonly SearchContext Ctx = new(true, "us-en");

    sealed class ThrowingHandler(Func<HttpRequestMessage, Exception?> fail, FakeHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            fail(request) is { } ex ? Task.FromException<HttpResponseMessage>(ex) : base.SendAsync(request, ct);
    }

    static WebSearcher Searcher(AIStore store, HttpClient http, ManualTime time, params SearchProviderKind[] kinds) =>
        new(store, kinds.Select(k => (ISearchProvider)new HtmlSearchProvider(k, http)), time) { HedgeDelay = TimeSpan.FromSeconds(30) };

    [Fact]
    public async Task Offline_does_not_put_providers_on_cool_down()
    {
        var time = new ManualTime();
        using var store = new AIStore(":memory:", time);
        var http = new HttpClient(new ThrowingHandler(_ => new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known."), new FakeHandler()));
        var searcher = Searcher(store, http, time, SearchProviderKind.Google, SearchProviderKind.DuckDuckGo, SearchProviderKind.Bing);
        var r = await searcher.SearchAsync("dotnet release", 5, new[] { SearchProviderKind.Google, SearchProviderKind.DuckDuckGo, SearchProviderKind.Bing }, Ctx, null, null, CancellationToken.None);
        Assert.Empty(r.Hits);
        Assert.All(r.Attempts, a => Assert.Equal(SearchOutcome.Offline, a.Outcome));
        Assert.Empty(store.Backoffs());

        // Plain errors with every provider failing (e.g. a captive portal) don't count either.
        http = new HttpClient(new ThrowingHandler(_ => new HttpRequestException("reset"), new FakeHandler()));
        searcher = Searcher(store, http, time, SearchProviderKind.Google, SearchProviderKind.DuckDuckGo);
        r = await searcher.SearchAsync("dotnet release", 5, new[] { SearchProviderKind.Google, SearchProviderKind.DuckDuckGo }, Ctx, null, null, CancellationToken.None);
        Assert.All(r.Attempts, a => Assert.Equal(SearchOutcome.Error, a.Outcome));
        Assert.Empty(store.Backoffs());
    }

    [Fact]
    public async Task Errors_count_when_another_provider_answers_and_are_capped_at_five_minutes()
    {
        var time = new ManualTime();
        using var store = new AIStore(":memory:", time);
        var fake = new FakeHandler();
        fake.Routes["html.duckduckgo.com"] = _ => FakeHandler.Html(AIFixtures.Read("duckduckgo.html"));
        fake.Routes["www.google.com"] = _ => FakeHandler.Html("oops", HttpStatusCode.InternalServerError);
        var searcher = Searcher(store, new HttpClient(fake), time, SearchProviderKind.Google, SearchProviderKind.DuckDuckGo);
        var order = new[] { SearchProviderKind.Google, SearchProviderKind.DuckDuckGo };
        for (int i = 0; i < 12; i++)
        {
            await searcher.SearchAsync("latest stable version of .NET release date", 5, order, Ctx, null, null, CancellationToken.None);
            var b = store.GetBackoff(SearchProviderKind.Google)!;
            Assert.True(b.Until - time.Now <= TimeSpan.FromMinutes(5));
            time.Now = b.Until + TimeSpan.FromSeconds(1);
        }
        Assert.Equal(12, store.GetBackoff(SearchProviderKind.Google)!.Failures);
    }

    [Fact]
    public async Task When_every_provider_is_cooling_down_the_soonest_one_is_tried()
    {
        var time = new ManualTime();
        using var store = new AIStore(":memory:", time);
        var fake = new FakeHandler();
        fake.Routes["html.duckduckgo.com"] = _ => FakeHandler.Html(AIFixtures.Read("duckduckgo.html"));
        store.SetBackoff(new ProviderBackoff(SearchProviderKind.Google, time.Now + TimeSpan.FromHours(5), 4, "Captcha"));
        store.SetBackoff(new ProviderBackoff(SearchProviderKind.DuckDuckGo, time.Now + TimeSpan.FromMinutes(3), 1, "Timeout"));
        var searcher = Searcher(store, new HttpClient(fake), time, SearchProviderKind.Google, SearchProviderKind.DuckDuckGo);
        var tried = new List<SearchProviderKind>();
        var r = await searcher.SearchAsync("latest stable version of .NET release date", 5, new[] { SearchProviderKind.Google, SearchProviderKind.DuckDuckGo }, Ctx, tried.Add, null, CancellationToken.None);
        Assert.Equal(new[] { SearchProviderKind.DuckDuckGo }, tried);
        Assert.Equal(5, r.Hits.Count);
        Assert.Null(store.GetBackoff(SearchProviderKind.DuckDuckGo)); // it worked: cool-down cleared
        store.ClearCache();
        Assert.Empty(store.Backoffs());
    }

    [Fact]
    public async Task A_broken_page_is_skipped_not_fatal()
    {
        var fake = new FakeHandler();
        fake.Routes["ok.example"] = _ => FakeHandler.Html(AIFixtures.Read("article.html"));
        fake.Routes["gzip.example"] = _ =>
        {
            var c = new ByteArrayContent(new byte[] { 1, 2, 3, 4, 5 }) { Headers = { ContentType = new("text/html") } };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new ThrowingStream()) { Headers = { ContentType = new("text/html") } } };
        };
        var http = new HttpClient(new ThrowingHandler(r => r.RequestUri!.Host == "brotli.example" ? new InvalidOperationException("brotli") : null, fake));
        var store = new AIStore(":memory:");
        var reader = new PageReader(http, store);
        Assert.Null(await reader.ReadAsync("https://gzip.example/", CancellationToken.None));
        Assert.Null(await reader.ReadAsync("https://brotli.example/", CancellationToken.None));
        store.Dispose(); // the cache now throws on every call
        var page = await reader.ReadAsync("https://ok.example/", CancellationToken.None, useCache: false);
        Assert.NotNull(page);
        Assert.Contains("Margaret Hall", page!.Text);
    }

    sealed class ThrowingStream : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw new InvalidDataException("The archive entry was compressed using an unsupported compression method.");
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => throw new InvalidDataException("bad gzip");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => throw new InvalidDataException("bad gzip");
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.20.0.1", true)]
    [InlineData("192.168.1.10", true)]
    [InlineData("169.254.169.254", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("224.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("fd00::1", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("::ffff:192.168.0.1", true)]
    [InlineData("64:ff9b::a9fe:a9fe", true)]
    [InlineData("2002:c0a8:0101::1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("100.128.0.1", false)]
    [InlineData("2606:4700:4700::1111", false)]
    [InlineData("::ffff:1.1.1.1", false)]
    public void Private_and_local_addresses_are_blocked(string ip, bool blocked) =>
        Assert.Equal(blocked, NetGuard.IsBlocked(IPAddress.Parse(ip)));

    [Fact]
    public async Task Page_client_refuses_local_addresses()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            using var http = NetGuard.CreatePageClient();
            var ex = await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync($"http://127.0.0.1:{port}/"));
            Assert.Contains("local or private", ex.Message + ex.InnerException?.Message);
            await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync($"http://localhost:{port}/"));
            Assert.Null(await new PageReader(http).ReadAsync($"http://127.0.0.1:{port}/admin", CancellationToken.None));
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public void Pdf_bombs_are_refused_before_parsing()
    {
        static byte[] Pdf(int inflated)
        {
            using var ms = new MemoryStream();
            ms.Write("%PDF-1.4\n1 0 obj << /Filter /FlateDecode >>\nstream\n"u8);
            using (var z = new System.IO.Compression.ZLibStream(ms, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true))
                z.Write(new byte[inflated]);
            ms.Write("\nendstream\nendobj\n%%EOF"u8);
            return ms.ToArray();
        }
        var bomb = Pdf(20 * 1024 * 1024);
        Assert.True(bomb.Length < 100_000);
        Assert.False(PageReader.PdfInflatesWithin(bomb, PageReader.WebPdfInflateLimit / 4));
        Assert.Null(PageReader.FromPdf("https://x.example/a.pdf", bomb, inflateLimit: 1024 * 1024));
        Assert.True(PageReader.PdfInflatesWithin(Pdf(1000), 1024 * 1024));
    }

    [Fact]
    public void Source_budget_survives_long_answers_on_a_small_context()
    {
        var settings = new AISettings { ContextSize = 2048, MaxAnswerTokens = 1536 };
        var text = string.Join(" ", Enumerable.Range(0, 500).Select(i => $"Fact {i}: the lighthouse lamp was lit at dusk by the keeper."));
        var sources = Enumerable.Range(1, 5).Select(i => new SourceText(i, $"Source {i}", $"https://s{i}.example/", $"s{i}.example", null, text, null)).ToList();
        var history = Enumerable.Range(0, 8).Select(i => new AIMessage(i, i % 2 == 0 ? "user" : "assistant", string.Concat(Enumerable.Repeat("Earlier words here. ", 60)), Array.Empty<AISource>(), DateTimeOffset.UtcNow)).ToList();
        var p = PromptBuilder.Build("Who lit the lighthouse lamp?", sources, history, settings, DateTimeOffset.UtcNow);
        Assert.True(p.PassagesUsed >= 3, $"{p.PassagesUsed} passages");
        Assert.True(p.EstimatedTokens <= settings.ContextSize - PromptBuilder.AnswerReserve(2048, 1536), $"{p.EstimatedTokens} tokens");
        Assert.Equal(682, PromptBuilder.AnswerReserve(2048, 1536));
    }

    [Fact]
    public void Messages_remember_web_search_and_attached_documents()
    {
        using var store = new AIStore(":memory:");
        var c = store.CreateConversation("Docs");
        store.AddMessage(c, "user", "Summarise these", web: false, documents: new[] { "/a/report.docx", "/a/sheet.xlsx" });
        store.AddMessage(c, "assistant", "Done [1].", web: false, documents: new[] { "/a/report.docx", "/a/sheet.xlsx" });
        store.AddMessage(c, "user", "And the news?", web: true);
        var m = store.Messages(c);
        Assert.Equal(new[] { "/a/report.docx", "/a/sheet.xlsx" }, m[0].DocumentPaths);
        Assert.False(m[0].WebSearch);
        Assert.True(m[2].WebSearch);
        Assert.Empty(m[2].DocumentPaths);
    }

    [Fact]
    public void Oversized_documents_are_not_read()
    {
        var dir = Directory.CreateTempSubdirectory("ai-big").FullName;
        try
        {
            var path = Path.Combine(dir, "huge.txt");
            using (var fs = File.Create(path)) fs.SetLength(DocumentReader.MaxFileBytes + 1);
            Assert.Null(DocumentReader.Read(path));
            File.WriteAllText(Path.Combine(dir, "long.txt"), new string('a', 100) + " " + string.Concat(Enumerable.Repeat("word ", 600_000)));
            Assert.Equal(DocumentReader.MaxChars, DocumentReader.Read(Path.Combine(dir, "long.txt"))!.Text.Length);
        }
        finally { Directory.Delete(dir, true); }
    }
}
