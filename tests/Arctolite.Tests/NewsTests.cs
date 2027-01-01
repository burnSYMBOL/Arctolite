using Arctolite.Core.Apps.News;

namespace Arctolite.Tests;

public class FeedAddressTests
{
    [Theory]
    [InlineData("@veritasium", "https://www.youtube.com/@veritasium")]
    [InlineData("https://www.youtube.com/@veritasium/videos", "https://www.youtube.com/@veritasium")]
    [InlineData("youtube.com/channel/UCabcdefghijklmnopqrstuv/about", "https://www.youtube.com/feeds/videos.xml?channel_id=UCabcdefghijklmnopqrstuv")]
    [InlineData("https://m.youtube.com/playlist?list=PL1234567890abc", "https://www.youtube.com/feeds/videos.xml?playlist_id=PL1234567890abc")]
    [InlineData("@anna@social.example", "https://social.example/@anna.rss")]
    [InlineData("https://old.reddit.com/r/space/top", "https://www.reddit.com/r/space/.rss")]
    [InlineData("https://bsky.app/profile/a.example", "https://bsky.app/profile/a.example/rss")]
    [InlineData("github.com/dotnet/runtime", "https://github.com/dotnet/runtime/releases.atom")]
    [InlineData("theverge.com", "https://theverge.com")]
    [InlineData("feed:https://a.example/x", "https://a.example/x")]
    public void Known_places_become_feeds(string typed, string feed) { Assert.True(FeedAddresses.IsAddress(typed)); Assert.Equal(feed, FeedAddresses.Resolve(typed)); }

    [Theory] [InlineData("space news")] [InlineData("gardening")] [InlineData("")] [InlineData("what is this.")]
    public void Words_are_not_addresses(string typed) => Assert.False(FeedAddresses.IsAddress(typed));

    [Fact]
    public void YouTube_pages_and_words()
    {
        var page = new Uri("https://www.youtube.com/@x");
        Assert.Equal("https://www.youtube.com/feeds/videos.xml?channel_id=UCabcdefghijklmnopqrstuv", FeedAddresses.InYouTubePage("{\"externalId\":\"UCabcdefghijklmnopqrstuv\"}", page));
        Assert.Null(FeedAddresses.InYouTubePage("{\"externalId\":\"UCabcdefghijklmnopqrstuv\"}", new Uri("https://evil.example/")));
        const string xml = "<feed xmlns:yt='http://www.youtube.com/xml/schemas/2015' xmlns:media='http://search.yahoo.com/mrss/' xmlns='http://www.w3.org/2005/Atom'><title>C</title><entry><id>yt:video:abc</id><title>V</title><link rel='alternate' href='https://www.youtube.com/watch?v=abc'/><published>2026-01-01T00:00:00+00:00</published><media:group><media:title>V</media:title><media:thumbnail url='https://i.ytimg.com/vi/abc/hq.jpg'/><media:description>One &lt;b&gt;\nTwo\n\nThree</media:description></media:group></entry></feed>";
        var at = new Uri("https://www.youtube.com/feeds/videos.xml?channel_id=x"); var f = FeedParser.Parse(xml, at); FeedAddresses.AddVideoText(f, xml, at);
        Assert.Equal("<p>One &lt;b&gt;<br>Two</p><p>Three</p>", Assert.Single(f.Items).Content);
        Assert.Equal("abc", FeedAddresses.VideoId(f.Items[0].Link)); Assert.Null(FeedAddresses.VideoId("https://example.com/watch?v=abc"));
    }
}

public class FeedParserTests
{
    const string Rss2 = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE rss PUBLIC "-//Netscape Communications//DTD RSS 0.91//EN" "http://my.netscape.com/publish/formats/rss-0.91.dtd">
        <rss version="2.0" xmlns:content="http://purl.org/rss/1.0/modules/content/" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:media="http://search.yahoo.com/mrss/">
          <channel>
            <title>Example &amp; Co</title>
            <link>https://example.com/</link>
            <description>Stories</description>
            <item>
              <title>First &lt;b&gt;story&lt;/b&gt;</title>
              <link>/posts/1</link>
              <guid isPermaLink="false">abc-1</guid>
              <pubDate>Tue, 10 Jun 2003 04:00:00 GMT</pubDate>
              <description>&lt;p&gt;Hello &lt;img src="https://example.com/a.jpg"&gt; world&lt;/p&gt;</description>
              <content:encoded><![CDATA[<p>Full <strong>text</strong></p>]]></content:encoded>
              <dc:creator>Anna</dc:creator>
              <category>Tech</category>
            </item>
            <item>
              <title>Second</title>
              <guid>https://example.com/posts/2</guid>
              <pubDate>Wed, 11 Jun 2003 09:30:00 +0200</pubDate>
              <media:thumbnail url="https://example.com/thumb.png" />
              <enclosure url="https://example.com/ep.mp3" type="audio/mpeg" length="1" />
            </item>
          </channel>
        </rss>
        """;

    [Fact]
    public void Reads_rss2_with_content_dates_and_pictures()
    {
        var f = FeedParser.Parse(Rss2, new Uri("https://example.com/feed"));
        Assert.Equal(FeedKind.Rss, f.Kind);
        Assert.Equal("Example & Co", f.Title);
        Assert.Equal(2, f.Items.Count);
        var a = f.Items[0];
        Assert.Equal("First story", a.Title);
        Assert.Equal("https://example.com/posts/1", a.Link);
        Assert.Equal("abc-1", a.Id);
        Assert.Equal("Anna", a.Author);
        Assert.Equal(new DateTimeOffset(2003, 6, 10, 4, 0, 0, TimeSpan.Zero), a.Published);
        Assert.Contains("<strong>text</strong>", a.Content);
        Assert.Equal("https://example.com/a.jpg", a.Image);
        Assert.Contains("Tech", a.Categories);
        var b = f.Items[1];
        Assert.Equal("https://example.com/posts/2", b.Link); // permalink guid
        Assert.Equal(new DateTimeOffset(2003, 6, 11, 7, 30, 0, TimeSpan.Zero), b.Published!.Value.ToUniversalTime());
        Assert.Equal("https://example.com/thumb.png", b.Image);
        Assert.Equal("audio/mpeg", b.EnclosureType);
    }

    [Fact]
    public void Reads_atom_with_xhtml_and_relative_links()
    {
        const string atom = """
            <?xml version="1.0" encoding="utf-8"?>
            <feed xmlns="http://www.w3.org/2005/Atom" xml:base="https://blog.example.org/">
              <title type="text">A blog</title>
              <link href="https://blog.example.org/" rel="alternate"/>
              <link href="https://blog.example.org/atom.xml" rel="self"/>
              <author><name>Ben</name></author>
              <entry>
                <title type="html">Tom &amp;amp; Jerry</title>
                <link href="2026/hello" />
                <id>tag:blog.example.org,2026:1</id>
                <updated>2026-01-02T03:04:05Z</updated>
                <published>2026-01-01T10:00:00+01:00</published>
                <content type="xhtml"><div xmlns="http://www.w3.org/1999/xhtml"><p>Hi <em>there</em></p></div></content>
              </entry>
            </feed>
            """;
        var f = FeedParser.Parse(atom);
        Assert.Equal(FeedKind.Atom, f.Kind);
        Assert.Equal("A blog", f.Title);
        Assert.Equal("https://blog.example.org/", f.SiteUrl);
        var e = Assert.Single(f.Items);
        Assert.Equal("Tom & Jerry", e.Title);
        Assert.Equal("https://blog.example.org/2026/hello", e.Link);
        Assert.Equal("Ben", e.Author);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero), e.Published!.Value.ToUniversalTime());
        Assert.Contains("<em>there</em>", e.Content);
        Assert.DoesNotContain("xmlns", e.Content);
    }

    [Fact]
    public void Reads_rss1_rdf()
    {
        const string rdf = """
            <?xml version="1.0"?>
            <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#" xmlns="http://purl.org/rss/1.0/" xmlns:dc="http://purl.org/dc/elements/1.1/">
              <channel rdf:about="https://news.example.net/">
                <title>RDF news</title>
                <link>https://news.example.net/</link>
              </channel>
              <item rdf:about="https://news.example.net/a">
                <title>Item A</title>
                <link>https://news.example.net/a</link>
                <dc:date>2025-05-06T07:08:09Z</dc:date>
                <description>Text A</description>
              </item>
            </rdf:RDF>
            """;
        var f = FeedParser.Parse(rdf);
        Assert.Equal(FeedKind.Rdf, f.Kind);
        Assert.Equal("RDF news", f.Title);
        var i = Assert.Single(f.Items);
        Assert.Equal("Item A", i.Title);
        Assert.Equal("https://news.example.net/a", i.Id);
        Assert.Equal(2025, i.Published!.Value.Year);
    }

    [Fact]
    public void Reads_rss091_without_dates()
    {
        const string rss = """
            <rss version="0.91"><channel><title>Old</title><link>http://old.example.com</link>
            <item><title>One</title><link>http://old.example.com/1</link><description>First &nbsp; one</description></item>
            </channel></rss>
            """;
        var f = FeedParser.Parse(rss);
        var i = Assert.Single(f.Items);
        Assert.Null(i.Published);
        Assert.Equal("http://old.example.com/1", i.Id);
    }

    [Fact]
    public void Reads_json_feed()
    {
        const string json = """
            {
              "version": "https://jsonfeed.org/version/1.1",
              "title": "JSON blog",
              "home_page_url": "https://j.example.com/",
              "authors": [{ "name": "Cara" }],
              "items": [
                { "id": "1", "url": "https://j.example.com/1", "title": "Hello", "content_text": "Line one\n\nLine two", "date_published": "2024-02-03T04:05:06-05:00", "image": "https://j.example.com/1.png", "tags": ["x"] },
                { "id": "2", "content_html": "<p>No title here, just words</p>" }
              ]
            }
            """;
        var f = FeedParser.Parse(json);
        Assert.Equal(FeedKind.Json, f.Kind);
        Assert.Equal(2, f.Items.Count);
        Assert.Equal("Cara", f.Items[0].Author);
        Assert.Contains("<p>Line one</p>", f.Items[0].Content);
        Assert.Equal("https://j.example.com/1.png", f.Items[0].Image);
        Assert.Equal("No title here, just words", f.Items[1].Title);
    }

    [Fact]
    public void Html_page_is_not_a_feed()
    {
        Assert.False(FeedParser.LooksLikeFeed("<!doctype html><html><head><title>x</title></head></html>"));
        Assert.True(FeedParser.LooksLikeFeed("  <?xml version=\"1.0\"?><rss version=\"2.0\">"));
        Assert.Throws<NotAFeedException>(() => FeedParser.Parse("<html><body>hi</body></html>"));
    }

    [Theory]
    [InlineData("Mon, 02 Jan 2006 15:04:05 -0700", 2006, 1, 2, 22)]
    [InlineData("2 Jan 2006 15:04:05 EST", 2006, 1, 2, 20)]
    [InlineData("Mon, 2 Jan 2006 15:04 +0000", 2006, 1, 2, 15)]
    [InlineData("2006-01-02T15:04:05.123Z", 2006, 1, 2, 15)]
    [InlineData("2006-01-02", 2006, 1, 2, 0)]
    [InlineData("Thurs, 05 Jan 2006 10:00:00 GMT", 2006, 1, 5, 10)]
    public void Parses_dates(string text, int y, int m, int d, int utcHour)
    {
        var date = FeedParser.ParseDate(text);
        Assert.NotNull(date);
        var u = date!.Value.ToUniversalTime();
        Assert.Equal((y, m, d, utcHour), (u.Year, u.Month, u.Day, u.Hour));
    }
}

public class HtmlTests
{
    [Fact]
    public void Sanitizer_removes_scripts_handlers_and_bad_links()
    {
        var html = """<p onclick="evil()">Hi <a href="javascript:alert(1)">x</a> <a href="/rel">r</a><script>alert(1)</script><iframe src="https://x"></iframe><img src="x.png" onerror="evil()"><a href=" java&#09;script:alert(1)">y</a></p>""";
        var clean = HtmlSanitizer.Clean(html, new SanitizeOptions { BaseUri = new Uri("https://site.example/a/") });
        Assert.DoesNotContain("onclick", clean);
        Assert.DoesNotContain("javascript", clean);
        Assert.DoesNotContain("script", clean.Replace("noscript", ""));
        Assert.DoesNotContain("iframe", clean);
        Assert.DoesNotContain("onerror", clean);
        Assert.Contains("href=\"https://site.example/rel\"", clean);
        Assert.Contains("src=\"https://site.example/a/x.png\"", clean);
    }

    [Fact]
    public void Sanitizer_keeps_mail_styles_but_not_css_scripts()
    {
        var html = "<html><head><style>p{color:red} .x{background:url(javascript:alert(1))}</style></head><body><table bgcolor=\"#fff\" width=600><tr><td style=\"padding:4px\">Cell</td></tr></table></body></html>";
        var clean = HtmlSanitizer.Clean(html, SanitizeOptions.Mail);
        Assert.Contains("<style>p{color:red}", clean);
        Assert.DoesNotContain("javascript", clean);
        Assert.Contains("bgcolor=\"#fff\"", clean);
        Assert.Contains("style=\"padding:4px\"", clean);
        Assert.DoesNotContain("<html", clean);
    }

    [Fact]
    public void Parser_copes_with_unclosed_tags()
    {
        var root = HtmlDom.Parse("<ul><li>One<li>Two</ul><p>A<p>B");
        Assert.Equal(2, root.Elements("li").Count());
        Assert.Equal(2, root.Elements("p").Count());
        Assert.Equal("One Two A B", root.InnerText());
    }

    [Fact]
    public void Plain_text_preview()
    {
        Assert.Equal("Hello world & more", HtmlText.ToPlain("<p>Hello <b>world</b></p><script>x()</script> &amp; more"));
        Assert.Equal("abc…", HtmlText.ToPlain("abcdef", 3));
    }

    [Fact]
    public void Discovers_feed_links_and_meta()
    {
        const string page = """
            <html><head><title>Site</title>
            <meta property="og:image" content="/img/share.jpg">
            <link rel="alternate" type="application/rss+xml" title="Posts" href="/feed.xml">
            <link rel="alternate" type="application/atom+xml" href="https://site.example/atom">
            <link rel="alternate" type="text/html" hreflang="fr" href="/fr">
            </head><body></body></html>
            """;
        var feeds = Readability.DiscoverFeeds(page, new Uri("https://site.example/blog/"));
        Assert.Equal(new[] { "https://site.example/feed.xml", "https://site.example/atom" }, feeds.Select(f => f.Url).ToArray());
        var meta = Readability.ReadMeta(HtmlDom.Parse(page), new Uri("https://site.example/blog/"));
        Assert.Equal("https://site.example/img/share.jpg", meta.Image);
    }

    [Fact]
    public void Reader_view_finds_the_article()
    {
        var para = string.Join(" ", Enumerable.Repeat("This is a sentence of the real article, with commas, and plenty of words.", 4));
        var page = $"""
            <html><head><title>Story</title></head><body>
            <nav><a href="/">Home</a><a href="/about">About</a></nav>
            <div class="sidebar"><p>Subscribe to our newsletter for more great content every day, it's free.</p></div>
            <div id="main-content" class="post-body">
              <h1>Story</h1>
              <p>{para}</p><p>{para}</p><p>{para}</p>
              <div class="share"><a href="/s1">Share</a> <a href="/s2">Tweet</a></div>
            </div>
            <div class="comments"><p>Great post! I really enjoyed reading it, thanks for sharing this.</p></div>
            <footer>© Site</footer>
            </body></html>
            """;
        var r = Readability.Extract(page, new Uri("https://site.example/story"));
        Assert.NotNull(r);
        Assert.Equal("Story", r!.Title);
        Assert.Contains("real article", r.Html);
        Assert.DoesNotContain("newsletter", r.Html);
        Assert.DoesNotContain("Great post", r.Html);
        Assert.DoesNotContain("Tweet", r.Html);
        Assert.True(r.Words > 100);
    }
}

public class OpmlTests
{
    [Fact]
    public void Imports_nested_outlines_with_folders()
    {
        const string opml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <opml version="1.0">
              <head><title>Subs</title></head>
              <body>
                <outline text="Loose" type="rss" xmlUrl="https://a.example/feed" htmlUrl="https://a.example"/>
                <outline text="Tech" title="Tech">
                  <outline text="B" title="B blog" type="rss" xmlUrl="https://b.example/rss"/>
                  <outline text="Deeper">
                    <outline text="C" type="rss" xmlUrl="feed://c.example/atom.xml"/>
                  </outline>
                </outline>
                <outline text="Dupe" type="rss" xmlUrl="https://a.example/feed"/>
              </body>
            </opml>
            """;
        var feeds = Opml.Parse(opml);
        Assert.Equal(3, feeds.Count);
        Assert.Null(feeds[0].Folder);
        Assert.Equal("Tech", feeds[1].Folder);
        Assert.Equal("B blog", feeds[1].Title);
        Assert.Equal("Deeper", feeds[2].Folder);
        Assert.Equal("https://c.example/atom.xml", feeds[2].Url);
    }

    [Fact]
    public void Export_round_trips()
    {
        var feeds = new[] { new OpmlFeed("https://a.example/feed", "A & B", "https://a.example", null), new OpmlFeed("https://b.example/rss", "B", null, "Tech") };
        var back = Opml.Parse(Opml.Write(feeds));
        Assert.Equal(feeds.Select(f => (f.Url, f.Title, f.Folder)), back.Select(f => (f.Url, f.Title, f.Folder)));
    }

    [Fact]
    public void Not_opml_throws()
    {
        Assert.Throws<FormatException>(() => Opml.Parse("hello"));
    }

    [Fact]
    public void Finds_urls_in_pasted_text()
    {
        var urls = Opml.UrlsInText("https://a.example/feed\nCheck www.b.example/rss, and feed://c.example/x\nd.example\nnot a url\nhttps://a.example/feed");
        Assert.Equal(new[] { "https://a.example/feed", "https://www.b.example/rss", "https://c.example/x", "https://d.example/" }, urls.ToArray());
    }
}

public class NewsMergeTests
{
    static ParsedFeed Feed(params (string id, string title, DateTimeOffset? date)[] items)
    {
        var f = new ParsedFeed { Title = "T" };
        foreach (var (id, title, date) in items) f.Items.Add(new ParsedItem { Id = id, Title = title, Published = date, Summary = "<p>" + title + " text</p>" });
        return f;
    }

    [Fact]
    public void Merge_adds_new_keeps_marks_and_applies_rules()
    {
        var sub = new Subscription { Url = "https://x.example/feed" };
        var stored = new List<Article>();
        var now = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var rules = new List<NewsRule> { new() { Keyword = "sponsored", Action = RuleAction.MarkRead }, new() { Keyword = "crypto", Action = RuleAction.Hide } };
        int added = NewsMerge.Merge(sub, stored, Feed(("1", "Hello", now.AddHours(-1)), ("2", "Sponsored post", now.AddHours(-2)), ("3", "Crypto news", null)), rules, now);
        Assert.Equal(3, added);
        Assert.Equal("T", sub.Title);
        Assert.True(stored.Single(a => a.Title == "Sponsored post").Read);
        Assert.True(NewsMerge.IsHidden(stored.Single(a => a.Title == "Crypto news"), rules));
        stored.Single(a => a.Title == "Hello").Starred = true;
        added = NewsMerge.Merge(sub, stored, Feed(("1", "Hello (updated)", now.AddHours(-1)), ("4", "New", now)), rules, now.AddHours(1));
        Assert.Equal(1, added);
        Assert.Equal(4, stored.Count);
        var hello = stored.Single(a => a.Title.StartsWith("Hello"));
        Assert.True(hello.Starred);
        Assert.Equal("Hello (updated)", hello.Title);
        Assert.Equal("New", stored[0].Title); // newest first
    }

    [Fact]
    public void Trim_keeps_starred()
    {
        var list = Enumerable.Range(0, 10).Select(i => new Article { Id = i.ToString(), Published = DateTimeOffset.UnixEpoch.AddDays(i), Starred = i == 0 }).ToList();
        NewsMerge.Trim(list, 3);
        Assert.Equal(new[] { "9", "8", "7", "0" }, list.Select(a => a.Id).ToArray());
    }

    [Fact]
    public void Search_needs_every_word()
    {
        var a = new Article { Title = "Rust 2.0 released", Preview = "The compiler is faster" };
        Assert.True(NewsMerge.MatchesSearch(a, "rust faster"));
        Assert.False(NewsMerge.MatchesSearch(a, "rust slower"));
        Assert.True(NewsMerge.MatchesSearch(a, "hn", "HN Front"));
    }

    [Fact]
    public void Popular_feeds_are_well_formed()
    {
        Assert.True(PopularFeeds.Every.Count() >= 60);
        Assert.Equal(PopularFeeds.Every.Count(), PopularFeeds.Every.Select(f => f.Url.ToLowerInvariant()).Distinct().Count());
        foreach (var c in PopularFeeds.All)
        {
            Assert.NotEmpty(c.Feeds);
            foreach (var f in c.Feeds)
            {
                Assert.True(Uri.TryCreate(f.Url, UriKind.Absolute, out var u) && u.Scheme == "https", f.Url);
                Assert.False(string.IsNullOrWhiteSpace(f.Name));
            }
        }
        foreach (var name in new[] { "News", "Tech", "Apple", "Gaming", "Science", "Sports", "Business", "Entertainment" })
            Assert.Contains(PopularFeeds.All, c => c.Name == name);
    }
}

public class FeedNameTests
{
    [Theory]
    [InlineData("https://feed.pcgamer.com/feed.rss", "PC Gamer")]
    [InlineData("https://feeds.bbci.co.uk/news/rss.xml", "BBC")]
    [InlineData("https://9to5mac.com/feed/", "9to5Mac")]
    [InlineData("https://www.example.com/rss", "example")]
    [InlineData("https://rssfeeds.example.co.uk/x", "example")]
    [InlineData("https://www.abc.net.au/news/feed/51120/rss.xml", "ABC")]
    [InlineData("https://news.somepaper.com.au/rss", "somepaper")]
    [InlineData("http://rss.nytimes.com/services/xml/rss/nyt/HomePage.xml", "The New York Times")]
    [InlineData("https://feeds.feedburner.com/ign/all", "IGN")]
    [InlineData("https://someone.github.io/feed.xml", "someone")]
    [InlineData("feed://blog.unknownsite.org/atom", "unknownsite")]
    [InlineData("feed.pcgamer.com/feed.rss", "PC Gamer")]
    public void Names_from_addresses(string url, string expected) => Assert.Equal(expected, FeedNames.FromUrl(url));

    [Theory]
    [InlineData("", "https://feed.pcgamer.com/feed.rss", "PC Gamer")]
    [InlineData("feed.pcgamer.com/feed.rss", "https://feed.pcgamer.com/feed.rss", "PC Gamer")]
    [InlineData("https://www.example.com/feed", "https://www.example.com/feed", "example")]
    [InlineData("RSS", "https://www.example.com/feed", "example")]
    [InlineData("  Polygon  ", "https://www.polygon.com/rss/index.xml", "Polygon")]
    [InlineData("BBC News - World", "https://feeds.bbci.co.uk/news/world/rss.xml", "BBC News - World")]
    [InlineData("Daring Fireball", "https://daringfireball.net/feeds/main", "Daring Fireball")]
    [InlineData("", "local:saved.xml", "Feed")]
    public void Display_keeps_good_titles(string title, string url, string expected) => Assert.Equal(expected, FeedNames.Display(title, url));

    [Fact]
    public void Poor_titles()
    {
        Assert.True(FeedNames.IsPoorTitle(null));
        Assert.True(FeedNames.IsPoorTitle("feeds.bbci.co.uk"));
        Assert.True(FeedNames.IsPoorTitle("http://x.example/feed"));
        Assert.False(FeedNames.IsPoorTitle("Phys news"));
        Assert.False(FeedNames.IsPoorTitle("The Verge"));
    }

    [Fact]
    public void Subscription_display_name()
    {
        var s = new Subscription { Url = "https://feed.pcgamer.com/feed.rss", Title = "feed.pcgamer.com" };
        Assert.Equal("PC Gamer", s.DisplayName);
        Assert.False(s.IsLocal);
        Assert.True(new Subscription { Url = "local:abc.xml" }.IsLocal);
    }
}

public class NewsImportTests
{
    [Fact]
    public void Opml_file_gives_its_subscriptions()
    {
        var r = Opml.ReadImport("""
            <?xml version="1.0"?><opml version="1.0"><head><title>x</title></head><body>
            <outline text="Tech"><outline type="rss" text="A" xmlUrl="https://a.example/feed"/></outline>
            <outline type="rss" text="B" xmlUrl="https://b.example/rss"/></body></opml>
            """);
        Assert.Null(r.LocalFeed);
        Assert.Equal(2, r.Feeds.Count);
        Assert.Equal("Tech", r.Feeds[0].Folder);
    }

    [Fact]
    public void Saved_rss_with_self_link_is_followed()
    {
        var r = Opml.ReadImport("""
            <?xml version="1.0"?><rss version="2.0" xmlns:atom="http://www.w3.org/2005/Atom"><channel>
            <title>Example</title><link>https://example.com/</link>
            <atom:link href="https://example.com/feed.xml" rel="self" type="application/rss+xml"/>
            <item><title>One</title><link>https://example.com/1</link></item></channel></rss>
            """);
        Assert.Null(r.LocalFeed);
        var f = Assert.Single(r.Feeds);
        Assert.Equal("https://example.com/feed.xml", f.Url);
        Assert.Equal("Example", f.Title);
    }

    [Fact]
    public void Saved_atom_with_self_link_is_followed()
    {
        var r = Opml.ReadImport("""
            <feed xmlns="http://www.w3.org/2005/Atom"><title>A</title><link rel="self" href="https://a.example/atom.xml"/>
            <entry><id>1</id><title>x</title></entry></feed>
            """);
        Assert.Equal("https://a.example/atom.xml", Assert.Single(r.Feeds).Url);
    }

    [Fact]
    public void Saved_feed_without_address_is_local()
    {
        var r = Opml.ReadImport("""
            <rss version="2.0"><channel><title>Offline</title>
            <item><title>One</title><guid>1</guid></item><item><title>Two</title><guid>2</guid></item></channel></rss>
            """);
        Assert.Empty(r.Feeds);
        Assert.NotNull(r.LocalFeed);
        Assert.Equal(2, r.LocalFeed!.Items.Count);
        Assert.Equal("Offline", r.LocalFeed.Title);
    }

    [Fact]
    public void Other_xml_is_rejected()
    {
        Assert.Throws<FormatException>(() => Opml.ReadImport("<html><body>hi</body></html>"));
        Assert.Throws<FormatException>(() => Opml.ReadImport("not xml"));
    }
}

public class NewsCardSizeTests
{
    [Fact]
    public void Old_settings_map_onto_the_size_scale()
    {
        Assert.Equal(0, CardSizes.Index(compact: true, cardSize: 3)); // the compact list stays a list
        Assert.Equal(CardSizes.Default, CardSizes.Index(false, 0)); // never chosen: Medium, as before
        Assert.Equal("Medium", CardSizes.All[CardSizes.Default].Name);
        Assert.Equal(4, CardSizes.Index(false, 9));
        Assert.Equal(0, CardSizes.Clamp(-3));
        Assert.Equal(CardSizes.All.Count - 1, CardSizes.Clamp(99));
    }

    [Fact]
    public void Bigger_cards_mean_fewer_columns()
    {
        double w = 1400;
        var cols = Enumerable.Range(1, CardSizes.All.Count - 1).Select(i => CardSizes.Columns(i, w)).ToList();
        Assert.Equal(cols.OrderByDescending(c => c), cols);
        Assert.Equal(4, CardSizes.Columns(2, w)); // Medium: 320 px columns, as before
        Assert.Equal(1, CardSizes.Columns(0, w)); // the list
        Assert.Equal(1, CardSizes.Columns(4, 500)); // never fewer than one
        Assert.True(CardSizes.All.Skip(1).Zip(CardSizes.All.Skip(2)).All(p => p.First.ImageHeight < p.Second.ImageHeight && p.First.TitleSize <= p.Second.TitleSize));
    }

    [Fact]
    public void Pinch_moves_one_step_for_each_quarter_spread()
    {
        double g = 1;
        Assert.Equal(0, CardSizes.Steps(ref g, 1.1));
        Assert.Equal(0, CardSizes.Steps(ref g, 1.1));
        Assert.Equal(1, CardSizes.Steps(ref g, 1.1)); // 1.331 ≥ 1.25: one step, the rest kept
        Assert.InRange(g, 1.06, 1.07);
        g = 1;
        Assert.Equal(-2, CardSizes.Steps(ref g, 0.6)); // pinching well in: two steps smaller
        g = 1;
        Assert.Equal(0, CardSizes.Steps(ref g, double.NaN));
        Assert.Equal(0, CardSizes.Steps(ref g, 0));
        // Ctrl + wheel: one notch (120) is one step.
        g = 1;
        Assert.Equal(1, CardSizes.Steps(ref g, Math.Pow(1.25, 120 / 120.0)));
        g = 1;
        Assert.Equal(-1, CardSizes.Steps(ref g, Math.Pow(1.25, -120 / 120.0)));
    }

    /// <summary>The Mac's reader (careful): a story split over many boxes beside a sidebar stays whole; Windows' way is unchanged.</summary>
    [Fact]
    public void CarefulReaderKeepsSplitStoriesWhole()
    {
        string P(int i) => $"<div data-block='text'><div><p>Paragraph {i} of the story says something that is long enough to count, with a comma.</p></div></div>";
        var page = "<body><div class='ContainerWithSidebarWrapper'><main><article><span class='visually-hidden'>Image source, </span><div><img src='/a.jpg'></div>" + string.Concat(Enumerable.Range(1, 9).Select(P)) + "</article></main><div class='sidebar'><p>Something else to read, which is long enough to be counted as a sentence too.</p></div></div></body>";
        var r = Readability.Extract(page, new Uri("https://example.com/x"), careful: true);
        Assert.NotNull(r);
        for (int i = 1; i <= 9; i++) Assert.Contains($"Paragraph {i} ", r.Html);
        Assert.Contains("https://example.com/a.jpg", r.Html);
        Assert.DoesNotContain("Something else", r.Html);
        Assert.DoesNotContain("Image source", r.Html);
        Assert.Null(Readability.Extract(page, new Uri("https://example.com/x")));
    }
}
