using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Arctolite.Core.Apps.News;

public enum FeedKind { Rss, Rdf, Atom, Json }

/// <summary>One story in a feed, as read from the feed (before it's stored).</summary>
public sealed class ParsedItem
{
    /// <summary>The feed's own id (guid/id) or, failing that, the link or title.</summary>
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Link { get; set; }
    public string? Author { get; set; }
    public DateTimeOffset? Published { get; set; }
    /// <summary>The short description (HTML or text).</summary>
    public string? Summary { get; set; }
    /// <summary>The full content, when the feed carries it (HTML).</summary>
    public string? Content { get; set; }
    public string? Image { get; set; }
    public string? EnclosureUrl { get; set; }
    public string? EnclosureType { get; set; }
    public List<string> Categories { get; } = new();
}

/// <summary>A whole feed as read from RSS, RDF, Atom or JSON Feed.</summary>
public sealed class ParsedFeed
{
    public FeedKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string? SiteUrl { get; set; }
    public string? Description { get; set; }
    public string? IconUrl { get; set; }
    /// <summary>The feed's own address, when it says (atom:link rel="self"): how a saved .xml file is followed.</summary>
    public string? SelfUrl { get; set; }
    public List<ParsedItem> Items { get; } = new();
}

/// <summary>The text wasn't a feed (it may be a web page: look for its feed links).</summary>
public sealed class NotAFeedException(string message) : Exception(message);

/// <summary>
/// Reads RSS 0.9x / 2.0, RSS 1.0 (RDF), Atom 0.3 / 1.0 and JSON Feed 1.x, forgiving the usual mistakes (missing
/// dates, odd date formats, HTML in titles, relative links, DOCTYPEs, stray whitespace before the XML declaration).
/// </summary>
public static partial class FeedParser
{
    static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";
    static readonly XNamespace Atom03 = "http://purl.org/atom/ns#";
    static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    static readonly XNamespace Rss1 = "http://purl.org/rss/1.0/";
    static readonly XNamespace Rss09 = "http://my.netscape.com/rdf/simple/0.9/";
    static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    static readonly XNamespace Content = "http://purl.org/rss/1.0/modules/content/";
    static readonly XNamespace Media = "http://search.yahoo.com/mrss/";
    static readonly XNamespace Itunes = "http://www.itunes.com/dtds/podcast-1.0.dtd";

    /// <summary>True when the text looks like a feed rather than a web page.</summary>
    public static bool LooksLikeFeed(string text)
    {
        var head = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (head.StartsWith('{')) return head.Contains("jsonfeed.org", StringComparison.OrdinalIgnoreCase);
        head = head.Length > 2000 ? head[..2000] : head;
        return Regex.IsMatch(head, @"<(rss|feed|rdf:RDF|RDF)[\s>]", RegexOptions.IgnoreCase);
    }

    /// <summary>Reads a feed. Throws <see cref="NotAFeedException"/> for anything else.</summary>
    public static ParsedFeed Parse(string text, Uri? feedUri = null)
    {
        var trimmed = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n', '\0');
        if (trimmed.StartsWith('{')) return ParseJson(trimmed, feedUri);
        XDocument doc;
        try { doc = LoadXml(trimmed); }
        catch (XmlException ex) { throw new NotAFeedException("This isn't a feed (" + ex.Message + ")"); }
        var root = doc.Root ?? throw new NotAFeedException("This feed is empty.");
        var feed = root.Name.LocalName.ToLowerInvariant() switch
        {
            "rss" => ParseRss(root, feedUri),
            "rdf" => ParseRdf(root, feedUri),
            "feed" => ParseAtom(root, feedUri),
            _ => throw new NotAFeedException("This page isn't a feed."),
        };
        foreach (var item in feed.Items) Finish(item, feed, feedUri);
        return feed;
    }

    static XDocument LoadXml(string text)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, CheckCharacters = false, IgnoreProcessingInstructions = true };
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), settings);
            return XDocument.Load(reader);
        }
        catch (XmlException)
        {
            // Common breakage: HTML entities (&nbsp;) the XML doesn't declare, and bare ampersands.
            var fixedText = FixEntities(text);
            using var reader = XmlReader.Create(new StringReader(fixedText), settings);
            return XDocument.Load(reader);
        }
    }

    [GeneratedRegex(@"&(?!(?:amp|lt|gt|quot|apos|#\d+|#x[0-9a-fA-F]+);)([a-zA-Z][a-zA-Z0-9]*;)?")] private static partial Regex LooseAmp();

    static string FixEntities(string text) => LooseAmp().Replace(text, m =>
    {
        if (m.Groups[1].Success)
        {
            var decoded = System.Net.WebUtility.HtmlDecode(m.Value);
            if (decoded != m.Value) return string.Concat(decoded.Select(ch => $"&#{(int)ch};"));
        }
        return "&amp;" + m.Groups[1].Value;
    });

    // ───────── RSS 0.9x / 2.0 ─────────

    static ParsedFeed ParseRss(XElement rss, Uri? feedUri)
    {
        var channel = rss.Element("channel") ?? rss.Elements().FirstOrDefault(e => e.Name.LocalName == "channel") ?? throw new NotAFeedException("This RSS feed has no channel.");
        var feed = new ParsedFeed
        {
            Kind = FeedKind.Rss,
            Title = Plain(Val(channel, "title")),
            SiteUrl = Val(channel, "link")?.Trim(),
            Description = Val(channel, "description"),
            IconUrl = channel.Element("image")?.Element("url")?.Value.Trim() ?? channel.Element(Itunes + "image")?.Attribute("href")?.Value,
        };
        if (string.IsNullOrEmpty(feed.SiteUrl)) feed.SiteUrl = channel.Elements(Atom + "link").FirstOrDefault(l => (string?)l.Attribute("rel") is null or "alternate")?.Attribute("href")?.Value;
        feed.SelfUrl = channel.Elements().Where(l => l.Name.LocalName == "link" && (string?)l.Attribute("rel") == "self").Select(l => ((string?)l.Attribute("href"))?.Trim()).FirstOrDefault(h => !string.IsNullOrEmpty(h));
        // Items normally sit in the channel; some old feeds put them beside it.
        foreach (var it in channel.Elements().Concat(rss.Elements()).Where(e => e.Name.LocalName == "item"))
        {
            var item = new ParsedItem
            {
                Title = Plain(Val(it, "title")),
                Link = Val(it, "link")?.Trim(),
                Summary = Val(it, "description"),
                Content = it.Element(Content + "encoded")?.Value,
                Author = Val(it, "author") ?? it.Element(Dc + "creator")?.Value ?? it.Element(Itunes + "author")?.Value,
                Published = ParseDate(Val(it, "pubDate") ?? it.Element(Dc + "date")?.Value ?? Val(it, "date")),
            };
            var guid = it.Element("guid");
            item.Id = guid?.Value.Trim() ?? "";
            if (string.IsNullOrEmpty(item.Link) && guid is not null && (string?)guid.Attribute("isPermaLink") != "false" && guid.Value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                item.Link = guid.Value.Trim();
            if (string.IsNullOrEmpty(item.Link)) item.Link = it.Elements(Atom + "link").FirstOrDefault()?.Attribute("href")?.Value;
            var enc = it.Element("enclosure");
            if (enc is not null) { item.EnclosureUrl = (string?)enc.Attribute("url"); item.EnclosureType = (string?)enc.Attribute("type"); }
            foreach (var c in it.Elements("category")) if (c.Value.Trim() is { Length: > 0 } cat) item.Categories.Add(cat);
            item.Image = MediaImage(it);
            feed.Items.Add(item);
        }
        return feed;
    }

    // ───────── RSS 0.90 / 1.0 (RDF) ─────────

    static ParsedFeed ParseRdf(XElement rdf, Uri? feedUri)
    {
        XElement? Child(XElement e, string name) => e.Element(Rss1 + name) ?? e.Element(Rss09 + name) ?? e.Elements().FirstOrDefault(x => x.Name.LocalName == name);
        var channel = Child(rdf, "channel");
        var feed = new ParsedFeed
        {
            Kind = FeedKind.Rdf,
            Title = Plain(channel is null ? "" : Child(channel, "title")?.Value),
            SiteUrl = channel is null ? null : Child(channel, "link")?.Value.Trim(),
            Description = channel is null ? null : Child(channel, "description")?.Value,
        };
        foreach (var it in rdf.Elements().Where(e => e.Name.LocalName == "item"))
        {
            var item = new ParsedItem
            {
                Id = (string?)it.Attribute(Rdf + "about") ?? "",
                Title = Plain(Child(it, "title")?.Value),
                Link = Child(it, "link")?.Value.Trim(),
                Summary = Child(it, "description")?.Value,
                Content = it.Element(Content + "encoded")?.Value,
                Author = it.Element(Dc + "creator")?.Value,
                Published = ParseDate(it.Element(Dc + "date")?.Value),
            };
            foreach (var c in it.Elements(Dc + "subject")) if (c.Value.Trim() is { Length: > 0 } cat) item.Categories.Add(cat);
            item.Image = MediaImage(it);
            feed.Items.Add(item);
        }
        return feed;
    }

    // ───────── Atom ─────────

    static ParsedFeed ParseAtom(XElement root, Uri? feedUri)
    {
        XNamespace ns = root.Name.Namespace == Atom03 ? Atom03 : root.Name.Namespace;
        XElement? E(XElement e, string name) => e.Element(ns + name) ?? e.Elements().FirstOrDefault(x => x.Name.LocalName == name);
        string? Link(XElement e, string rel)
        {
            foreach (var l in e.Elements().Where(x => x.Name.LocalName == "link"))
            {
                var r = (string?)l.Attribute("rel") ?? "alternate";
                if (r == rel) return (string?)l.Attribute("href");
            }
            return null;
        }
        var feedBase = Base(root, feedUri);
        var feed = new ParsedFeed
        {
            Kind = FeedKind.Atom,
            Title = Plain(AtomText(E(root, "title"))),
            SiteUrl = Resolve(Link(root, "alternate"), feedBase),
            Description = AtomText(E(root, "subtitle") ?? E(root, "tagline")),
            IconUrl = Resolve(E(root, "icon")?.Value.Trim() ?? E(root, "logo")?.Value.Trim(), feedBase),
            SelfUrl = Resolve(Link(root, "self"), feedBase),
        };
        foreach (var entry in root.Elements().Where(x => x.Name.LocalName == "entry"))
        {
            var b = Base(entry, feedBase);
            var item = new ParsedItem
            {
                Id = E(entry, "id")?.Value.Trim() ?? "",
                Title = Plain(AtomText(E(entry, "title"))),
                Link = Resolve(Link(entry, "alternate") ?? entry.Elements().FirstOrDefault(x => x.Name.LocalName == "link")?.Attribute("href")?.Value, b),
                Summary = AtomText(E(entry, "summary")),
                Content = AtomText(E(entry, "content")),
                Author = E(entry, "author") is { } a ? (E(a, "name")?.Value ?? a.Value).Trim() : E(root, "author") is { } fa ? (E(fa, "name")?.Value ?? fa.Value).Trim() : null,
                Published = ParseDate(E(entry, "published")?.Value ?? E(entry, "issued")?.Value ?? E(entry, "updated")?.Value ?? E(entry, "modified")?.Value),
            };
            var enc = Link(entry, "enclosure");
            if (enc is not null)
            {
                item.EnclosureUrl = Resolve(enc, b);
                item.EnclosureType = entry.Elements().Where(x => x.Name.LocalName == "link" && (string?)x.Attribute("rel") == "enclosure").Select(x => (string?)x.Attribute("type")).FirstOrDefault();
            }
            foreach (var c in entry.Elements().Where(x => x.Name.LocalName == "category"))
                if (((string?)c.Attribute("label") ?? (string?)c.Attribute("term"))?.Trim() is { Length: > 0 } cat) item.Categories.Add(cat);
            item.Image = MediaImage(entry);
            feed.Items.Add(item);
        }
        return feed;
    }

    static Uri? Base(XElement e, Uri? parent)
    {
        var xb = (string?)e.Attribute(XNamespace.Xml + "base");
        if (xb is null) return parent;
        return parent is null ? (Uri.TryCreate(xb, UriKind.Absolute, out var a) ? a : null) : (Uri.TryCreate(parent, xb, out var r) ? r : parent);
    }

    /// <summary>Atom text constructs: type="xhtml" holds markup as XML, the others hold (escaped) text or HTML.</summary>
    static string? AtomText(XElement? e)
    {
        if (e is null) return null;
        var type = (string?)e.Attribute("type");
        if (type == "xhtml")
        {
            var div = e.Elements().FirstOrDefault();
            var inner = div is null ? e.Nodes() : div.Nodes();
            return string.Concat(inner.Select(n => n.ToString(SaveOptions.DisableFormatting)))
                .Replace(" xmlns=\"http://www.w3.org/1999/xhtml\"", "");
        }
        if (type == "text") return HtmlText.Escape(e.Value);
        return e.Value;
    }

    // ───────── JSON Feed ─────────

    static ParsedFeed ParseJson(string text, Uri? feedUri)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException ex) { throw new NotAFeedException("This isn't a feed (" + ex.Message + ")"); }
        using (doc)
        {
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
                throw new NotAFeedException("This JSON isn't a JSON Feed.");
            static string? S(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number => v.GetRawText(),
                _ => null,
            } : null;
            static string? AuthorOf(JsonElement e)
            {
                if (e.TryGetProperty("authors", out var list) && list.ValueKind == JsonValueKind.Array)
                    foreach (var a in list.EnumerateArray()) if (S(a, "name") is { } n) return n;
                return e.TryGetProperty("author", out var au) ? S(au, "name") : null;
            }
            var feed = new ParsedFeed
            {
                Kind = FeedKind.Json,
                Title = Plain(S(r, "title")),
                SiteUrl = S(r, "home_page_url"),
                Description = S(r, "description"),
                IconUrl = S(r, "favicon") ?? S(r, "icon"),
            };
            var feedAuthor = AuthorOf(r);
            foreach (var it in items.EnumerateArray())
            {
                if (it.ValueKind != JsonValueKind.Object) continue;
                var item = new ParsedItem
                {
                    Id = S(it, "id") ?? "",
                    Title = Plain(S(it, "title")),
                    Link = S(it, "url") ?? S(it, "external_url"),
                    Summary = S(it, "summary"),
                    Content = S(it, "content_html") ?? (S(it, "content_text") is { } t ? HtmlText.PlainToHtml(t) : null),
                    Image = S(it, "image") ?? S(it, "banner_image"),
                    Author = AuthorOf(it) ?? feedAuthor,
                    Published = ParseDate(S(it, "date_published") ?? S(it, "date_modified")),
                };
                if (it.TryGetProperty("attachments", out var att) && att.ValueKind == JsonValueKind.Array)
                    foreach (var a in att.EnumerateArray())
                    {
                        item.EnclosureUrl ??= S(a, "url");
                        item.EnclosureType ??= S(a, "mime_type");
                    }
                if (it.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array)
                    foreach (var tg in tags.EnumerateArray()) if (tg.ValueKind == JsonValueKind.String && tg.GetString() is { Length: > 0 } s) item.Categories.Add(s);
                feed.Items.Add(item);
            }
            foreach (var item in feed.Items) Finish(item, feed, feedUri);
            return feed;
        }
    }

    // ───────── shared ─────────

    static string? Val(XElement parent, string name) =>
        (parent.Element(name) ?? parent.Elements().FirstOrDefault(e => e.Name.LocalName == name && e.Name.Namespace == XNamespace.None))?.Value;

    /// <summary>Titles sometimes carry HTML or entities: show them as plain text.</summary>
    static string Plain(string? s) => string.IsNullOrWhiteSpace(s) ? "" : HtmlText.ToPlain(s);

    static string? Resolve(string? url, Uri? baseUri)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        if (Uri.TryCreate(url, UriKind.Absolute, out var abs) && abs.Scheme is "http" or "https") return abs.AbsoluteUri;
        if (baseUri is not null && Uri.TryCreate(baseUri, url, out var rel)) return rel.AbsoluteUri;
        return url;
    }

    /// <summary>media:thumbnail, media:content (pictures), media:group, itunes:image.</summary>
    static string? MediaImage(XElement it)
    {
        var thumb = it.Descendants(Media + "thumbnail").Select(t => (string?)t.Attribute("url")).FirstOrDefault(u => !string.IsNullOrEmpty(u));
        if (thumb is not null) return thumb;
        foreach (var mc in it.Descendants(Media + "content"))
        {
            var url = (string?)mc.Attribute("url");
            var medium = (string?)mc.Attribute("medium");
            var type = (string?)mc.Attribute("type");
            if (url is not null && (medium == "image" || type?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true || (medium is null && type is null && Regex.IsMatch(url, @"\.(jpe?g|png|webp|gif|avif)(\?|$)", RegexOptions.IgnoreCase))))
                return url;
        }
        return (string?)it.Element(Itunes + "image")?.Attribute("href");
    }

    [GeneratedRegex(@"<img[^>]+src\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase)] private static partial Regex ImgRx();

    /// <summary>Fills in what's missing: absolute links, a picture from the content or enclosure, a stable id.</summary>
    static void Finish(ParsedItem item, ParsedFeed feed, Uri? feedUri)
    {
        Uri? baseUri = Uri.TryCreate(feed.SiteUrl, UriKind.Absolute, out var site) ? site : feedUri;
        item.Link = Resolve(item.Link, baseUri);
        item.EnclosureUrl = Resolve(item.EnclosureUrl, baseUri);
        if (item.Image is null && item.EnclosureUrl is not null && (item.EnclosureType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true ||
            item.EnclosureType is null && Regex.IsMatch(item.EnclosureUrl, @"\.(jpe?g|png|webp|gif)(\?|$)", RegexOptions.IgnoreCase)))
            item.Image = item.EnclosureUrl;
        if (item.Image is null)
        {
            var m = ImgRx().Match((item.Content ?? "") + " " + (item.Summary ?? ""));
            if (m.Success)
            {
                var src = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
                // Skip tracking pixels and feed-flare buttons.
                if (!Regex.IsMatch(src, @"feedburner|pixel|tracker|/stats?/|\.gif(\?|$)|1x1|doubleclick|feeds\.feedblitz", RegexOptions.IgnoreCase)) item.Image = src;
            }
        }
        item.Image = item.Image is null ? null : HtmlSanitizer.SafeUrl(item.Image, baseUri, image: true);
        if (item.Image?.StartsWith("data:", StringComparison.OrdinalIgnoreCase) == true) item.Image = null;
        if (string.IsNullOrWhiteSpace(item.Title))
        {
            var text = HtmlText.ToPlain(item.Summary ?? item.Content, 90);
            item.Title = text.Length > 0 ? text : "(untitled)";
        }
        if (string.IsNullOrWhiteSpace(item.Id)) item.Id = item.Link ?? item.Title + "|" + item.Published?.ToUnixTimeSeconds();
    }

    /// <summary>A short, stable key for an item within its feed (used as its storage id).</summary>
    public static string Key(string feedUrl, string itemId)
    {
        var bytes = SHA1.HashData(Encoding.UTF8.GetBytes(feedUrl + "\n" + itemId));
        return Convert.ToHexString(bytes, 0, 10).ToLowerInvariant();
    }

    // ───────── dates ─────────

    static readonly string[] Formats =
    {
        "ddd, d MMM yyyy HH:mm:ss zzz", "ddd, d MMM yyyy HH:mm zzz", "d MMM yyyy HH:mm:ss zzz", "d MMM yyyy HH:mm zzz",
        "ddd, d MMM yy HH:mm:ss zzz", "ddd, d MMM yyyy HH:mm:ss", "ddd, d MMMM yyyy HH:mm:ss zzz", "ddd, dd MMM yyyy HH:mm:ss zzz",
        "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mmK", "yyyy-MM-dd HH:mm:ssK", "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd", "yyyy-MM", "yyyy",
    };

    static readonly Dictionary<string, string> Zones = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UT"] = "+00:00", ["UTC"] = "+00:00", ["GMT"] = "+00:00", ["Z"] = "+00:00",
        ["EST"] = "-05:00", ["EDT"] = "-04:00", ["CST"] = "-06:00", ["CDT"] = "-05:00",
        ["MST"] = "-07:00", ["MDT"] = "-06:00", ["PST"] = "-08:00", ["PDT"] = "-07:00",
        ["BST"] = "+01:00", ["CET"] = "+01:00", ["CEST"] = "+02:00", ["EET"] = "+02:00", ["EEST"] = "+03:00",
        ["IST"] = "+05:30", ["JST"] = "+09:00", ["AEST"] = "+10:00", ["AEDT"] = "+11:00", ["NZST"] = "+12:00",
    };

    [GeneratedRegex(@"\s([A-Za-z]{1,5})$")] private static partial Regex ZoneName();
    [GeneratedRegex(@"\s([+-])(\d{2}):?(\d{2})$")] private static partial Regex ZoneOffset();

    /// <summary>RFC 822 (with the usual variations), ISO 8601 / RFC 3339 and a few other formats; null if unreadable.</summary>
    public static DateTimeOffset? ParseDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = HtmlText.Collapse(s);
        // "Tue, 10 Jun 2003 04:00:00 GMT" → "+00:00"; "+0000" → "+00:00"
        var zn = ZoneName().Match(s);
        if (zn.Success && Zones.TryGetValue(zn.Groups[1].Value, out var off)) s = s[..zn.Index] + " " + off;
        else if (zn.Success && zn.Groups[1].Value.Length == 1) s = s[..zn.Index] + " +00:00"; // military zones: treat as UTC
        var zo = ZoneOffset().Match(s);
        if (zo.Success) s = s[..zo.Index] + $" {zo.Groups[1].Value}{zo.Groups[2].Value}:{zo.Groups[3].Value}";
        // Day names are sometimes wrong or misspelt: drop them.
        var noDay = Regex.Replace(s, @"^[A-Za-z]{2,9},?\s+", "");
        foreach (var candidate in new[] { s, noDay })
        {
            if (DateTimeOffset.TryParseExact(candidate, Formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out var d)) return d;
            var noDayFormats = Formats.Where(f => f.StartsWith("ddd, ", StringComparison.Ordinal)).Select(f => f[5..]).ToArray();
            if (DateTimeOffset.TryParseExact(candidate, noDayFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out d)) return d;
        }
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out var any)) return any;
        return null;
    }
}
