using System.Text.RegularExpressions;

namespace Arctolite.Core.Apps.News;

/// <summary>
/// Short, friendly names for feeds. A feed with no title (or one whose title is just its address) is named after
/// its site: "feed.pcgamer.com/feed.rss" → "PC Gamer", "feeds.bbci.co.uk" → "BBC", "example.org" → "example".
/// </summary>
public static partial class FeedNames
{
    /// <summary>Second-level labels used under country domains: "co.uk", "com.au", "ne.jp"…</summary>
    static readonly HashSet<string> SecondLevel = new(StringComparer.OrdinalIgnoreCase)
    {
        "co", "com", "org", "net", "ac", "gov", "edu", "ne", "or", "go", "gv", "nic", "ltd", "plc", "sch", "nhs", "police", "mil", "gob", "nom", "info", "biz", "web", "asn", "id",
    };

    /// <summary>Two-part endings that aren't "second-level + country" but are suffixes all the same.</summary>
    static readonly HashSet<string> MultiPartSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.io", "blogspot.com", "wordpress.com", "substack.com", "medium.com", "tumblr.com", "netlify.app", "pages.dev", "vercel.app", "bearblog.dev", "micro.blog",
    };

    /// <summary>Hosts that carry many sites: the name is in the path ("feeds.feedburner.com/ign/all" → "ign").</summary>
    static readonly HashSet<string> PathHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "feedburner.com", "feedblitz.com", "feedpress.me", "rsshub.app",
    };

    /// <summary>How well-known sites write their own names (keyed by the domain's main label).</summary>
    static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["9to5mac"] = "9to5Mac", ["9to5google"] = "9to5Google", ["9to5toys"] = "9to5Toys", ["electrek"] = "Electrek",
        ["abcnews"] = "ABC News", ["abc"] = "ABC", ["bbci"] = "BBC", ["bbc"] = "BBC", ["cnn"] = "CNN", ["cbsnews"] = "CBS News",
        ["nbcnews"] = "NBC News", ["npr"] = "NPR", ["nytimes"] = "The New York Times", ["washingtonpost"] = "The Washington Post",
        ["theguardian"] = "The Guardian", ["guardian"] = "The Guardian", ["aljazeera"] = "Al Jazeera", ["foxnews"] = "Fox News",
        ["skynews"] = "Sky News", ["dw"] = "DW", ["pbs"] = "PBS", ["cbc"] = "CBC", ["reuters"] = "Reuters", ["apnews"] = "AP News",
        ["theverge"] = "The Verge", ["arstechnica"] = "Ars Technica", ["techcrunch"] = "TechCrunch", ["engadget"] = "Engadget",
        ["wired"] = "Wired", ["hnrss"] = "Hacker News", ["ycombinator"] = "Hacker News", ["gizmodo"] = "Gizmodo",
        ["technologyreview"] = "MIT Technology Review", ["theregister"] = "The Register", ["tomshardware"] = "Tom's Hardware",
        ["zdnet"] = "ZDNET", ["cnet"] = "CNET", ["androidauthority"] = "Android Authority", ["androidpolice"] = "Android Police",
        ["xda-developers"] = "XDA", ["macrumors"] = "MacRumors", ["appleinsider"] = "AppleInsider", ["daringfireball"] = "Daring Fireball",
        ["sixcolors"] = "Six Colors", ["macstories"] = "MacStories", ["apple"] = "Apple", ["macworld"] = "Macworld", ["slashgear"] = "SlashGear",
        ["ign"] = "IGN", ["polygon"] = "Polygon", ["kotaku"] = "Kotaku", ["eurogamer"] = "Eurogamer", ["rockpapershotgun"] = "Rock Paper Shotgun",
        ["pcgamer"] = "PC Gamer", ["gamespot"] = "GameSpot", ["nintendolife"] = "Nintendo Life", ["pushsquare"] = "Push Square",
        ["videogameschronicle"] = "VGC", ["destructoid"] = "Destructoid", ["gamesradar"] = "GamesRadar+",
        ["nasa"] = "NASA", ["sciencedaily"] = "ScienceDaily", ["quantamagazine"] = "Quanta Magazine", ["newscientist"] = "New Scientist",
        ["nature"] = "Nature", ["phys"] = "Phys.org", ["space"] = "Space.com", ["scientificamerican"] = "Scientific American",
        ["sciam"] = "Scientific American", ["livescience"] = "Live Science",
        ["espn"] = "ESPN", ["skysports"] = "Sky Sports", ["cbssports"] = "CBS Sports", ["yahoo"] = "Yahoo", ["autosport"] = "Autosport",
        ["cnbc"] = "CNBC", ["marketwatch"] = "MarketWatch", ["dowjones"] = "MarketWatch", ["ft"] = "Financial Times", ["economist"] = "The Economist",
        ["bloomberg"] = "Bloomberg", ["fortune"] = "Fortune", ["businessinsider"] = "Business Insider", ["fastcompany"] = "Fast Company",
        ["variety"] = "Variety", ["hollywoodreporter"] = "The Hollywood Reporter", ["deadline"] = "Deadline", ["rollingstone"] = "Rolling Stone",
        ["pitchfork"] = "Pitchfork", ["indiewire"] = "IndieWire", ["screenrant"] = "Screen Rant", ["theatlantic"] = "The Atlantic",
        ["newyorker"] = "The New Yorker", ["vox"] = "Vox", ["lifehacker"] = "Lifehacker", ["smashingmagazine"] = "Smashing Magazine",
        ["dezeen"] = "Dezeen", ["thisiscolossal"] = "Colossal", ["css-tricks"] = "CSS-Tricks", ["alistapart"] = "A List Apart",
        ["reddit"] = "Reddit", ["youtube"] = "YouTube", ["medium"] = "Medium", ["github"] = "GitHub", ["stackoverflow"] = "Stack Overflow",
    };

    /// <summary>Titles that are really just "a feed" and say nothing about whose.</summary>
    static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    {
        "rss", "feed", "rss feed", "atom", "atom feed", "news feed", "untitled", "untitled feed", "home", "latest", "all", "posts", "index", "rss 2.0",
    };

    [GeneratedRegex(@"^(?:[a-z][a-z0-9+.-]*://)?[\w-]+(?:\.[\w-]+)+(?::\d+)?(?:/\S*)?$", RegexOptions.IgnoreCase)] private static partial Regex AddressLike();

    /// <summary>True when a title is missing, generic ("RSS") or just an address ("feed.pcgamer.com/feed.rss").</summary>
    public static bool IsPoorTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return true;
        var t = title.Trim();
        return Generic.Contains(t) || (!t.Contains(' ') && AddressLike().IsMatch(t));
    }

    /// <summary>The name to show for a feed: its own title when it's a good one, otherwise one made from its address.</summary>
    public static string Display(string? title, string? url, string? siteUrl = null)
    {
        if (!IsPoorTitle(title)) return title!.Trim();
        var fromUrl = FromUrl(url) ?? FromUrl(siteUrl);
        if (fromUrl is not null) return fromUrl;
        // An address-looking title with no usable URL: name it after the title itself.
        return FromUrl(title) ?? (string.IsNullOrWhiteSpace(title) ? "Feed" : title.Trim());
    }

    public static string Display(Subscription s) => Display(s.Title, s.Url, s.SiteUrl);

    /// <summary>A short site name from an address (null when it has no web host).</summary>
    public static string? FromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var u = url.Trim();
        if (u.StartsWith("feed:", StringComparison.OrdinalIgnoreCase)) u = Opml.Normalize(u);
        if (!u.Contains("://")) u = "https://" + u;
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host) || uri.HostNameType != UriHostNameType.Dns) return null;
        return FromHost(uri.Host, uri.AbsolutePath);
    }

    /// <summary>"feeds.bbci.co.uk" → "BBC"; "feed.pcgamer.com" → "PC Gamer"; "blog.example.com.au" → "example".</summary>
    public static string FromHost(string host, string? path = null)
    {
        var labels = host.Trim().TrimEnd('.').ToLowerInvariant().Split('.', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (labels.Count == 0) return host;
        // Hosts that carry many sites: the first path segment is the name.
        if (labels.Count >= 2 && PathHosts.Contains(labels[^2] + "." + labels[^1]) && path is not null)
        {
            var seg = path.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (!string.IsNullOrEmpty(seg)) return Pretty(Uri.UnescapeDataString(seg));
        }
        // Drop the public suffix: "com", "co.uk", "com.au", "github.io".
        int suffix = 1;
        if (labels.Count >= 3 && MultiPartSuffixes.Contains(labels[^2] + "." + labels[^1])) suffix = 2;
        else if (labels.Count >= 3 && labels[^1].Length == 2 && SecondLevel.Contains(labels[^2])) suffix = 2;
        if (labels.Count <= suffix) return Pretty(labels[0]);
        var rest = labels.Take(labels.Count - suffix).ToList();
        // A hosted blog ("someone.github.io", "someone.substack.com") is named after its owner.
        if (suffix == 2 && MultiPartSuffixes.Contains(labels[^2] + "." + labels[^1])) return Pretty(rest[^1]);
        // The site is the label just before the suffix: subdomains ("www.", "feeds.", "rss.", "rssfeeds.") drop away.
        return Pretty(rest[^1]);
    }

    static string Pretty(string label) => Known.TryGetValue(label, out var name) ? name : label;
}
