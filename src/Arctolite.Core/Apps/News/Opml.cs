using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Arctolite.Core.Apps.News;

/// <summary>One subscription in an OPML file (folder is the enclosing outline's title, if any).</summary>
public sealed record OpmlFeed(string Url, string? Title, string? SiteUrl, string? Folder);

/// <summary>What an imported file held: subscriptions to add, or (for a saved feed with no address) its stories.</summary>
public sealed record NewsImport(List<OpmlFeed> Feeds, ParsedFeed? LocalFeed);

/// <summary>
/// OPML: the file every feed reader (Inoreader, Feedly, NetNewsWire, Reeder…) exports subscriptions to. Nested folders
/// are flattened to their nearest named folder.
/// </summary>
public static partial class Opml
{
    /// <summary>Reads the subscriptions in an OPML file. Throws <see cref="FormatException"/> when it isn't OPML.</summary>
    public static List<OpmlFeed> Parse(string text)
    {
        XDocument doc;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, CheckCharacters = false };
            using var reader = XmlReader.Create(new StringReader(text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t')), settings);
            doc = XDocument.Load(reader);
        }
        catch (XmlException ex) { throw new FormatException("This file isn't OPML: " + ex.Message); }
        if (doc.Root is not { } root || !root.Name.LocalName.Equals("opml", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("This file isn't OPML or a feed.");
        var body = root.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("body", StringComparison.OrdinalIgnoreCase))
                   ?? throw new FormatException("This file isn't OPML (it has no body).");
        var list = new List<OpmlFeed>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(XElement parent, string? folder)
        {
            foreach (var o in parent.Elements().Where(e => e.Name.LocalName.Equals("outline", StringComparison.OrdinalIgnoreCase)))
            {
                string? A(string name) => o.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
                var url = A("xmlUrl") ?? A("url");
                var title = A("title") ?? A("text");
                if (!string.IsNullOrEmpty(url) && (A("type") is null or "rss" or "atom" or "json" or "feed" or "RSS" || o.Attribute("xmlUrl") is not null))
                {
                    if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "feed" && seen.Add(u.AbsoluteUri))
                        list.Add(new OpmlFeed(Normalize(u.AbsoluteUri), title, A("htmlUrl"), folder));
                }
                else Walk(o, string.IsNullOrWhiteSpace(title) ? folder : title);
            }
        }
        Walk(body, null);
        return list;
    }

    /// <summary>
    /// Reads a file someone wants to import: an OPML subscription list, or a single RSS / Atom / JSON feed saved as a
    /// file. A saved feed that names its own address (atom:link rel="self") becomes a subscription; one that doesn't
    /// is returned as <see cref="NewsImport.LocalFeed"/> so its stories can be shown as they are.
    /// Throws <see cref="FormatException"/> for anything else.
    /// </summary>
    public static NewsImport ReadImport(string text)
    {
        var head = text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t', '\0');
        var start = head.Length > 4000 ? head[..4000] : head;
        if (Regex.IsMatch(start, @"<opml[\s>]", RegexOptions.IgnoreCase)) return new NewsImport(Parse(text), null);
        if (FeedParser.LooksLikeFeed(head))
        {
            ParsedFeed feed;
            try { feed = FeedParser.Parse(head); }
            catch (NotAFeedException ex) { throw new FormatException(ex.Message); }
            if (feed.SelfUrl is { } self && Uri.TryCreate(Normalize(self), UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
                return new NewsImport(new List<OpmlFeed> { new(u.AbsoluteUri, string.IsNullOrWhiteSpace(feed.Title) ? null : feed.Title, feed.SiteUrl, null) }, null);
            return new NewsImport(new List<OpmlFeed>(), feed);
        }
        // Not obviously either: let the OPML reader say what's wrong.
        return new NewsImport(Parse(text), null);
    }

    /// <summary>Writes subscriptions as OPML 2.0, grouped by folder.</summary>
    public static string Write(IEnumerable<OpmlFeed> feeds, string title = "Arctolite News subscriptions")
    {
        var body = new XElement("body");
        foreach (var group in feeds.GroupBy(f => f.Folder ?? "").OrderBy(g => g.Key.Length == 0 ? 0 : 1).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            var items = group.Select(f =>
            {
                var o = new XElement("outline", new XAttribute("type", "rss"), new XAttribute("text", f.Title ?? f.Url), new XAttribute("title", f.Title ?? f.Url), new XAttribute("xmlUrl", f.Url));
                if (!string.IsNullOrEmpty(f.SiteUrl)) o.Add(new XAttribute("htmlUrl", f.SiteUrl));
                return o;
            });
            if (group.Key.Length == 0) body.Add(items);
            else body.Add(new XElement("outline", new XAttribute("text", group.Key), new XAttribute("title", group.Key), items));
        }
        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XElement("opml", new XAttribute("version", "2.0"),
                new XElement("head", new XElement("title", title), new XElement("dateCreated", DateTimeOffset.UtcNow.ToString("r"))),
                body));
        using var sw = new Utf8StringWriter();
        doc.Save(sw);
        return sw.ToString();
    }

    sealed class Utf8StringWriter : StringWriter { public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8; }

    /// <summary>"feed://example.com/rss" → "https://example.com/rss".</summary>
    public static string Normalize(string url)
    {
        url = url.Trim();
        if (url.StartsWith("feed://", StringComparison.OrdinalIgnoreCase)) url = "https://" + url[7..];
        else if (url.StartsWith("feed:", StringComparison.OrdinalIgnoreCase)) url = url[5..];
        return url;
    }

    [GeneratedRegex(@"(?:(?:https?|feed)://|www\.)[^\s<>""',;]+", RegexOptions.IgnoreCase)] private static partial Regex UrlRx();

    /// <summary>
    /// The web addresses in pasted text (one per line, or mixed in with other words); bare "example.com" lines count
    /// too. Duplicates are dropped, order kept.
    /// </summary>
    public static List<string> UrlsInText(string text)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string u)
        {
            u = u.TrimEnd('.', ')', ']', '>');
            if (u.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) u = "https://" + u;
            u = Normalize(u);
            if (Uri.TryCreate(u, UriKind.Absolute, out var abs) && abs.Scheme is "http" or "https" && abs.Host.Contains('.') && seen.Add(abs.AbsoluteUri))
                list.Add(abs.AbsoluteUri);
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var matches = UrlRx().Matches(line);
            if (matches.Count > 0) { foreach (Match m in matches) Add(m.Value); continue; }
            // A bare domain or path on its own line: "example.com/feed".
            if (!line.Contains(' ') && Regex.IsMatch(line, @"^[a-z0-9-]+(\.[a-z0-9-]+)+(/\S*)?$", RegexOptions.IgnoreCase)) Add("https://" + line);
        }
        return list;
    }
}
