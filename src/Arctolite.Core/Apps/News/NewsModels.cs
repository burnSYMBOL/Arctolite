namespace Arctolite.Core.Apps.News;

/// <summary>A feed you follow.</summary>
public sealed class Subscription
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    /// <summary>The feed's address (RSS, Atom or JSON Feed).</summary>
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>The website the feed belongs to.</summary>
    public string? SiteUrl { get; set; }
    /// <summary>The folder it's in (null: none).</summary>
    public string? Folder { get; set; }
    public string? IconUrl { get; set; }
    /// <summary>Remembered from the last download so unchanged feeds aren't downloaded again (conditional GET).</summary>
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
    public DateTimeOffset? LastChecked { get; set; }
    /// <summary>Why the last refresh failed (null when it worked).</summary>
    public string? Error { get; set; }
    public DateTimeOffset Added { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Open this feed's stories in reader view (the page's own text) instead of the feed's summary.</summary>
    public bool ReaderByDefault { get; set; }

    /// <summary>Addresses of feeds imported from a file that has no web address (never refreshed).</summary>
    public const string LocalScheme = "local:";
    /// <summary>Stories imported from a saved feed file: there's nothing to download.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool IsLocal => Url.StartsWith(LocalScheme, StringComparison.OrdinalIgnoreCase);
    /// <summary>The short name to show (see <see cref="FeedNames.Display(string?, string?, string?)"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string DisplayName => FeedNames.Display(Title, IsLocal ? null : Url, SiteUrl);
}

/// <summary>A story from a feed, with your read / star / read-later marks.</summary>
public sealed class Article
{
    /// <summary>Stable key (see <see cref="FeedParser.Key"/>).</summary>
    public string Id { get; set; } = "";
    public string FeedId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Link { get; set; }
    public string? Author { get; set; }
    public DateTimeOffset Published { get; set; }
    public DateTimeOffset Fetched { get; set; }
    /// <summary>A plain-text preview (about 300 characters).</summary>
    public string Preview { get; set; } = "";
    /// <summary>The feed's HTML for the story (full content when the feed has it). Cleaned when shown.</summary>
    public string? Html { get; set; }
    public string? Image { get; set; }
    public string? EnclosureUrl { get; set; }
    public string? EnclosureType { get; set; }
    public List<string>? Tags { get; set; }
    public bool Read { get; set; }
    public bool Starred { get; set; }
    public bool ReadLater { get; set; }
}

public enum RuleAction { Hide, MarkRead, Star }
public enum RuleField { Anywhere, Title, Author }

/// <summary>A filter: stories whose title (or text, or author) contain a word are hidden, marked read or starred.</summary>
public sealed class NewsRule
{
    public string Keyword { get; set; } = "";
    public RuleField Field { get; set; } = RuleField.Anywhere;
    public RuleAction Action { get; set; } = RuleAction.Hide;
    /// <summary>Only this feed (null: every feed).</summary>
    public string? FeedId { get; set; }
    public bool Enabled { get; set; } = true;

    public bool Matches(Article a)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(Keyword)) return false;
        if (FeedId is not null && FeedId != a.FeedId) return false;
        var k = Keyword.Trim();
        bool In(string? s) => s?.Contains(k, StringComparison.CurrentCultureIgnoreCase) == true;
        return Field switch
        {
            RuleField.Title => In(a.Title),
            RuleField.Author => In(a.Author),
            _ => In(a.Title) || In(a.Preview) || In(a.Author) || a.Tags?.Any(In) == true,
        };
    }

    public string Describe() => $"{Action switch { RuleAction.MarkRead => "Mark read", RuleAction.Star => "Star", _ => "Hide" }} stories with “{Keyword}”" +
        Field switch { RuleField.Title => " in the title", RuleField.Author => " as the author", _ => "" };
}

/// <summary>Merging a freshly downloaded feed into what's stored, and the filters.</summary>
public static class NewsMerge
{
    /// <summary>How many stories are kept per feed (starred and read-later ones are always kept on top of these).</summary>
    public const int DefaultKeep = 250;
    const int MaxHtml = 200_000;

    /// <summary>
    /// Adds the feed's new stories to <paramref name="stored"/> (updating changed ones without touching your marks),
    /// applies mark-read / star rules to new stories, trims old ones and returns how many were new.
    /// </summary>
    public static int Merge(Subscription sub, List<Article> stored, ParsedFeed feed, IReadOnlyList<NewsRule> rules, DateTimeOffset now, int keep = DefaultKeep)
    {
        if (string.IsNullOrWhiteSpace(sub.Title) && feed.Title.Length > 0) sub.Title = feed.Title;
        if (string.IsNullOrEmpty(sub.SiteUrl)) sub.SiteUrl = feed.SiteUrl;
        if (string.IsNullOrEmpty(sub.IconUrl)) sub.IconUrl = feed.IconUrl;
        var byId = stored.ToDictionary(a => a.Id);
        int added = 0;
        // Items without dates keep the feed's order: newest first, a second apart.
        int order = 0;
        foreach (var it in feed.Items)
        {
            var id = FeedParser.Key(sub.Url, it.Id);
            var html = it.Content ?? it.Summary;
            if (html is { Length: > MaxHtml }) html = html[..MaxHtml];
            var preview = HtmlText.ToPlain(it.Summary ?? it.Content, 300);
            if (byId.TryGetValue(id, out var existing))
            {
                existing.Title = it.Title;
                existing.Link = it.Link ?? existing.Link;
                existing.Html = html ?? existing.Html;
                existing.Preview = preview.Length > 0 ? preview : existing.Preview;
                existing.Image = it.Image ?? existing.Image;
                existing.Author = it.Author ?? existing.Author;
                order++;
                continue;
            }
            var a = new Article
            {
                Id = id, FeedId = sub.Id, Title = it.Title, Link = it.Link, Author = it.Author,
                Published = it.Published is { } p && p <= now.AddDays(2) ? p : now.AddSeconds(-order),
                Fetched = now, Preview = preview, Html = html, Image = it.Image,
                EnclosureUrl = it.EnclosureUrl, EnclosureType = it.EnclosureType,
                Tags = it.Categories.Count > 0 ? it.Categories.Take(8).ToList() : null,
            };
            order++;
            foreach (var r in rules)
                if (r.Matches(a))
                {
                    if (r.Action == RuleAction.MarkRead) a.Read = true;
                    else if (r.Action == RuleAction.Star) a.Starred = true;
                }
            stored.Add(a);
            byId[id] = a;
            added++;
        }
        Trim(stored, keep);
        return added;
    }

    /// <summary>Keeps the newest <paramref name="keep"/> stories plus every starred or read-later one.</summary>
    public static void Trim(List<Article> stored, int keep)
    {
        stored.Sort((x, y) => y.Published.CompareTo(x.Published));
        int kept = 0;
        stored.RemoveAll(a =>
        {
            if (a.Starred || a.ReadLater) return false;
            return ++kept > keep;
        });
    }

    /// <summary>Hidden by a "hide" rule.</summary>
    public static bool IsHidden(Article a, IReadOnlyList<NewsRule> rules) => rules.Any(r => r.Action == RuleAction.Hide && r.Matches(a));

    /// <summary>Matches a search: every word must appear in the title, preview, author or feed name.</summary>
    public static bool MatchesSearch(Article a, string query, string? feedTitle = null)
    {
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            bool In(string? s) => s?.Contains(word, StringComparison.CurrentCultureIgnoreCase) == true;
            if (!(In(a.Title) || In(a.Preview) || In(a.Author) || In(feedTitle))) return false;
        }
        return true;
    }
}

/// <summary>A one-tap list of well-known public feeds, by topic (every address checked to serve a live feed).</summary>
public static class PopularFeeds
{
    public sealed record Feed(string Name, string Url, string Blurb);
    public sealed record Category(string Name, string Glyph, IReadOnlyList<Feed> Feeds);

    public static readonly IReadOnlyList<Category> All = new Category[]
    {
        new("News", "\uE909", new Feed[]
        {
            new("BBC News", "https://feeds.bbci.co.uk/news/rss.xml", "Top stories from the BBC"),
            new("BBC News – World", "https://feeds.bbci.co.uk/news/world/rss.xml", "World news from the BBC"),
            new("ABC News", "https://abcnews.go.com/abcnews/topstories", "Top US stories"),
            new("CBS News", "https://www.cbsnews.com/latest/rss/main", "Latest US news"),
            new("NBC News", "https://feeds.nbcnews.com/nbcnews/public/news", "Top US stories"),
            new("NPR News", "https://feeds.npr.org/1001/rss.xml", "National Public Radio"),
            new("The New York Times", "https://rss.nytimes.com/services/xml/rss/nyt/HomePage.xml", "Home page stories"),
            new("The Washington Post – World", "https://feeds.washingtonpost.com/rss/world", "World news"),
            new("Fox News", "https://moxie.foxnews.com/google-publisher/latest.xml", "Latest stories"),
            new("Al Jazeera", "https://www.aljazeera.com/xml/rss/all.xml", "Global news"),
            new("Sky News – World", "https://feeds.skynews.com/feeds/rss/world.xml", "World news from Sky"),
            new("DW", "https://rss.dw.com/rdf/rss-en-all", "Deutsche Welle in English"),
            new("ABC News (Australia)", "https://www.abc.net.au/news/feed/51120/rss.xml", "Top Australian stories"),
            new("CBC News", "https://www.cbc.ca/webfeed/rss/rss-topstories", "Top Canadian stories"),
            new("PBS NewsHour", "https://www.pbs.org/newshour/feeds/rss/headlines", "Headlines"),
        }),
        new("Tech", "\uE7F4", new Feed[]
        {
            new("The Verge", "https://www.theverge.com/rss/index.xml", "Tech, science and culture"),
            new("Ars Technica", "https://feeds.arstechnica.com/arstechnica/index", "In-depth tech news"),
            new("TechCrunch", "https://techcrunch.com/feed/", "Startups and the industry"),
            new("Engadget", "https://www.engadget.com/rss.xml", "Gadgets and reviews"),
            new("Wired", "https://www.wired.com/feed/rss", "Technology and culture"),
            new("Hacker News", "https://hnrss.org/frontpage", "The front page"),
            new("Gizmodo", "https://gizmodo.com/feed", "Gadgets, science and more"),
            new("MIT Technology Review", "https://www.technologyreview.com/feed/", "Emerging technology"),
            new("The Register", "https://www.theregister.com/headlines.atom", "Enterprise tech news"),
            new("Tom's Hardware", "https://www.tomshardware.com/feeds/all", "PC hardware"),
            new("CNET", "https://www.cnet.com/rss/news/", "Tech news"),
            new("ZDNET", "https://www.zdnet.com/news/rss.xml", "Business technology"),
            new("Android Authority", "https://www.androidauthority.com/feed/", "Android news and reviews"),
            new("Android Police", "https://www.androidpolice.com/feed/", "Android news"),
            new("9to5Google", "https://9to5google.com/feed/", "Google and Android"),
            new("XDA", "https://www.xda-developers.com/feed/", "Phones, PCs and tinkering"),
        }),
        new("Apple", "\uE8EA", new Feed[]
        {
            new("9to5Mac", "https://9to5mac.com/feed/", "Apple news all day"),
            new("MacRumors", "https://feeds.macrumors.com/MacRumors-All", "Apple news and rumours"),
            new("AppleInsider", "https://appleinsider.com/rss/news/", "Apple news and reviews"),
            new("Daring Fireball", "https://daringfireball.net/feeds/main", "John Gruber on Apple"),
            new("Six Colors", "https://sixcolors.com/feed/", "Jason Snell on Apple"),
            new("MacStories", "https://www.macstories.net/feed/", "Apps and Apple"),
            new("Macworld", "https://www.macworld.com/feed", "Mac, iPhone and iPad"),
            new("Apple Newsroom", "https://www.apple.com/newsroom/rss-feed.rss", "Apple's own announcements"),
        }),
        new("Gaming", "\uE7FC", new Feed[]
        {
            new("IGN", "https://feeds.feedburner.com/ign/all", "Games, film and TV"),
            new("Polygon", "https://www.polygon.com/rss/index.xml", "Games and culture"),
            new("Kotaku", "https://kotaku.com/rss", "Gaming news"),
            new("PC Gamer", "https://www.pcgamer.com/rss/", "PC gaming"),
            new("GameSpot", "https://www.gamespot.com/feeds/mashup/", "News and reviews"),
            new("Eurogamer", "https://www.eurogamer.net/feed", "Games news and reviews"),
            new("Rock Paper Shotgun", "https://www.rockpapershotgun.com/feed", "PC gaming"),
            new("Nintendo Life", "https://www.nintendolife.com/feeds/latest", "All things Nintendo"),
            new("Push Square", "https://www.pushsquare.com/feeds/latest", "PlayStation news"),
            new("VGC", "https://www.videogameschronicle.com/feed/", "Video Games Chronicle"),
            new("Destructoid", "https://www.destructoid.com/feed/", "Gaming news"),
            new("GamesRadar+", "https://www.gamesradar.com/feeds/all", "Games, film and TV"),
        }),
        new("Science", "\uE9D9", new Feed[]
        {
            new("NASA", "https://www.nasa.gov/news-release/feed/", "NASA news releases"),
            new("ScienceDaily", "https://www.sciencedaily.com/rss/all.xml", "Latest research news"),
            new("Quanta Magazine", "https://www.quantamagazine.org/feed/", "Maths, physics and biology"),
            new("Nature", "https://www.nature.com/nature.rss", "The journal Nature"),
            new("Phys.org", "https://phys.org/rss-feed/", "Science and technology news"),
            new("Space.com", "https://www.space.com/feeds/all", "Space and astronomy"),
            new("Scientific American", "https://www.scientificamerican.com/platform/syndication/rss/", "Science news"),
            new("Live Science", "https://www.livescience.com/feeds/all", "Science news"),
        }),
        new("Sports", "\uE805", new Feed[]
        {
            new("BBC Sport", "https://feeds.bbci.co.uk/sport/rss.xml", "Top sport stories"),
            new("Sky Sports", "https://www.skysports.com/rss/12040", "Sports news"),
            new("CBS Sports", "https://www.cbssports.com/rss/headlines/", "US sports headlines"),
            new("Yahoo Sports", "https://sports.yahoo.com/rss/", "Sports news"),
            new("Autosport", "https://www.autosport.com/rss/feed/all", "F1 and motorsport"),
        }),
        new("Business", "\uE821", new Feed[]
        {
            new("CNBC", "https://search.cnbc.com/rs/search/combinedcms/view.xml?partnerId=wrss01&id=100003114", "Top business news"),
            new("MarketWatch", "https://feeds.content.dowjones.io/public/rss/mw_topstories", "Markets and money"),
            new("Bloomberg Markets", "https://feeds.bloomberg.com/markets/news.rss", "Markets news"),
            new("Financial Times", "https://www.ft.com/rss/home", "Headlines (some stories need a subscription)"),
            new("The Economist – Finance", "https://www.economist.com/finance-and-economics/rss.xml", "Finance and economics"),
            new("Fortune", "https://fortune.com/feed/", "Business news"),
            new("Business Insider", "https://feeds.businessinsider.com/custom/all", "Business and tech"),
            new("Fast Company", "https://www.fastcompany.com/latest/rss", "Business and design"),
        }),
        new("Entertainment", "\uE8B2", new Feed[]
        {
            new("Variety", "https://variety.com/feed/", "Film, TV and music"),
            new("The Hollywood Reporter", "https://www.hollywoodreporter.com/feed/", "Entertainment news"),
            new("Deadline", "https://deadline.com/feed/", "Hollywood news"),
            new("Rolling Stone", "https://www.rollingstone.com/feed/", "Music and culture"),
            new("Pitchfork", "https://pitchfork.com/feed/feed-news/rss", "Music news"),
            new("IndieWire", "https://www.indiewire.com/feed/", "Film and TV"),
            new("Screen Rant", "https://screenrant.com/feed/", "Movies and TV"),
        }),
        new("Culture & design", "\uE790", new Feed[]
        {
            new("The Atlantic", "https://www.theatlantic.com/feed/all/", "Ideas and culture"),
            new("The New Yorker", "https://www.newyorker.com/feed/everything", "Everything from the magazine"),
            new("Vox", "https://www.vox.com/rss/index.xml", "Explanatory journalism"),
            new("Lifehacker", "https://lifehacker.com/feed/rss", "Tips and tech"),
            new("Smashing Magazine", "https://www.smashingmagazine.com/feed/", "Web design and development"),
            new("Dezeen", "https://www.dezeen.com/feed/", "Architecture and design"),
            new("Colossal", "https://www.thisiscolossal.com/feed/", "Art and visual culture"),
        }),
    };

    /// <summary>Every popular feed once (for counting and lookups).</summary>
    public static IEnumerable<Feed> Every => All.SelectMany(c => c.Feeds);
}
