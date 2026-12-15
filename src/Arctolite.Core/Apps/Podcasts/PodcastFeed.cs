using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Arctolite.Core.Apps.News;

namespace Arctolite.Core.Apps.Podcasts;

/// <summary>A show as its feed describes it.</summary>
public sealed class ParsedPodcast
{
    public string Title { get; set; } = "";
    public string? Author { get; set; }
    public string? Description { get; set; }
    public string? Image { get; set; }
    public string? Link { get; set; }
    public List<string> Categories { get; } = new();
    public bool Explicit { get; set; }
    /// <summary>itunes:type "serial": episodes are meant to be heard oldest first.</summary>
    public bool Serial { get; set; }
    /// <summary>Podcasting 2.0 podcast:guid.</summary>
    public string? PodcastGuid { get; set; }
    /// <summary>Podcasting 2.0 podcast:funding links (title, url).</summary>
    public List<(string Title, string Url)> Funding { get; } = new();
    /// <summary>itunes:new-feed-url: the show moved.</summary>
    public string? NewFeedUrl { get; set; }
    public List<ParsedEpisode> Episodes { get; } = new();
}

/// <summary>One episode as its feed item describes it.</summary>
public sealed class ParsedEpisode
{
    public string Guid { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTimeOffset? Published { get; set; }
    public double Duration { get; set; }
    public string AudioUrl { get; set; } = "";
    public string? AudioType { get; set; }
    public long AudioBytes { get; set; }
    public string? Notes { get; set; }
    public string? Link { get; set; }
    public string? Image { get; set; }
    public int? Season { get; set; }
    public int? Number { get; set; }
    public string? EpisodeType { get; set; }
    public bool Explicit { get; set; }
    public string? ChaptersUrl { get; set; }
    public string? TranscriptUrl { get; set; }
    public string? TranscriptType { get; set; }
}

/// <summary>
/// Reads podcast RSS: RSS 2.0 with Apple's iTunes tags (itunes:duration, image, episode, season, episodeType,
/// explicit, type, new-feed-url) and Podcasting 2.0 tags (podcast:chapters, transcript, guid, funding, season,
/// episode). Items without audio are skipped. Atom and JSON feeds go through Arctolite News' <see cref="FeedParser"/>
/// and keep their items that have an audio enclosure.
/// </summary>
public static partial class PodcastFeed
{
    static readonly XNamespace Itunes = "http://www.itunes.com/dtds/podcast-1.0.dtd";
    /// <summary>Podcasting 2.0: the current namespace address and the GitHub one many feeds still declare.</summary>
    static readonly XNamespace[] PodNs = { "https://podcastindex.org/namespace/1.0", "https://github.com/Podcastindex-org/podcast-namespace/blob/main/docs/1.0.md" };
    static readonly XNamespace Content = "http://purl.org/rss/1.0/modules/content/";
    static readonly XNamespace Media = "http://search.yahoo.com/mrss/";
    static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";

    /// <summary>Reads a feed from its bytes (the XML declaration's encoding is honoured).</summary>
    public static ParsedPodcast Parse(byte[] data, Uri? feedUri = null)
    {
        XDocument? doc = null;
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(data), Settings);
            doc = XDocument.Load(reader);
        }
        catch (XmlException) { }
        if (doc is not null) return FromDocument(doc, null, feedUri);
        return Parse(Decode(data), feedUri);
    }

    /// <summary>Reads a feed from text. Throws <see cref="NotAFeedException"/> when it isn't one.</summary>
    public static ParsedPodcast Parse(string text, Uri? feedUri = null)
    {
        var trimmed = text.TrimStart('﻿', ' ', '\t', '\r', '\n', '\0');
        if (trimmed.StartsWith('{')) return FromNews(FeedParser.Parse(trimmed, feedUri));
        XDocument doc;
        try { doc = Load(trimmed); }
        catch (XmlException ex) { throw new NotAFeedException("This isn't a podcast feed (" + ex.Message + ")"); }
        return FromDocument(doc, trimmed, feedUri);
    }

    static readonly XmlReaderSettings Settings = new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, CheckCharacters = false, IgnoreProcessingInstructions = true };

    static XDocument Load(string text)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), Settings);
            return XDocument.Load(reader);
        }
        catch (XmlException)
        {
            using var reader = XmlReader.Create(new StringReader(FixEntities(text)), Settings);
            return XDocument.Load(reader);
        }
    }

    /// <summary>Text from bytes: a BOM or the XML declaration's encoding, else UTF-8.</summary>
    public static string Decode(byte[] data)
    {
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) return Encoding.Unicode.GetString(data, 2, data.Length - 2);
        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
        var head = Encoding.ASCII.GetString(data, 0, Math.Min(data.Length, 200));
        var m = Regex.Match(head, "encoding=[\"']([A-Za-z0-9_\\-]+)[\"']");
        if (m.Success && !m.Groups[1].Value.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                return Encoding.GetEncoding(m.Groups[1].Value).GetString(data);
            }
            catch { }
        }
        return new UTF8Encoding(false).GetString(data).TrimStart('﻿');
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

    static ParsedPodcast FromDocument(XDocument doc, string? text, Uri? feedUri)
    {
        var root = doc.Root ?? throw new NotAFeedException("This feed is empty.");
        if (!root.Name.LocalName.Equals("rss", StringComparison.OrdinalIgnoreCase))
        {
            if (root.Name.LocalName is "feed" or "RDF") return FromNews(FeedParser.Parse(text ?? doc.ToString(), feedUri));
            throw new NotAFeedException("This page isn't a podcast feed.");
        }
        var ch = root.Elements().FirstOrDefault(e => e.Name.LocalName == "channel") ?? throw new NotAFeedException("This RSS feed has no channel.");
        var p = new ParsedPodcast
        {
            Title = Plain(Val(ch, "title")),
            Author = NullIfEmpty(Plain(ch.Element(Itunes + "author")?.Value ?? ch.Element(Itunes + "owner")?.Element(Itunes + "name")?.Value ?? Val(ch, "managingEditor"))),
            Link = Val(ch, "link")?.Trim() is { Length: > 0 } l ? l : ch.Elements(Atom + "link").FirstOrDefault(x => (string?)x.Attribute("rel") is null or "alternate")?.Attribute("href")?.Value,
            Image = Abs(ch.Element(Itunes + "image")?.Attribute("href")?.Value ?? ch.Element("image")?.Element("url")?.Value, feedUri),
            Explicit = IsYes(ch.Element(Itunes + "explicit")?.Value),
            Serial = string.Equals(ch.Element(Itunes + "type")?.Value.Trim(), "serial", StringComparison.OrdinalIgnoreCase),
            PodcastGuid = NullIfEmpty(Pod(ch, "guid")?.Value.Trim()),
            NewFeedUrl = NullIfEmpty(ch.Element(Itunes + "new-feed-url")?.Value.Trim()),
        };
        var desc = ch.Element(Itunes + "summary")?.Value ?? Val(ch, "description") ?? ch.Element(Itunes + "subtitle")?.Value;
        p.Description = NullIfEmpty(HtmlText.ToPlain(desc, 4000));
        foreach (var c in ch.Elements(Itunes + "category"))
        {
            AddCategory(p, c.Attribute("text")?.Value);
            foreach (var sub in c.Elements(Itunes + "category")) AddCategory(p, sub.Attribute("text")?.Value);
        }
        foreach (var f in PodAll(ch, "funding"))
            if (f.Attribute("url")?.Value is { Length: > 0 } fu) p.Funding.Add((NullIfEmpty(Plain(f.Value)) ?? "Support the show", fu));

        int order = 0;
        foreach (var it in ch.Elements().Where(e => e.Name.LocalName == "item" && e.Name.Namespace == XNamespace.None))
        {
            order++;
            var audio = Enclosure(it, feedUri);
            if (audio is null) continue;
            var e = new ParsedEpisode
            {
                Title = Plain(it.Element(Itunes + "title")?.Value is { Length: > 0 } t && t.Trim().Length > 0 ? t : Val(it, "title")),
                Link = Val(it, "link")?.Trim(),
                Published = FeedParser.ParseDate(Val(it, "pubDate") ?? it.Elements().FirstOrDefault(x => x.Name.LocalName == "date")?.Value),
                Duration = ParseDuration(it.Element(Itunes + "duration")?.Value),
                AudioUrl = audio.Value.url,
                AudioType = audio.Value.type,
                AudioBytes = audio.Value.length,
                Image = Abs(it.Element(Itunes + "image")?.Attribute("href")?.Value ?? it.Element(Media + "thumbnail")?.Attribute("url")?.Value, feedUri),
                Season = Int(it.Element(Itunes + "season")?.Value) ?? Int(Pod(it, "season")?.Value),
                Number = Int(it.Element(Itunes + "episode")?.Value) ?? Int(Pod(it, "episode")?.Value),
                EpisodeType = NullIfEmpty(it.Element(Itunes + "episodeType")?.Value.Trim().ToLowerInvariant()),
                Explicit = IsYes(it.Element(Itunes + "explicit")?.Value),
            };
            // Show notes: the richest HTML the item has.
            var notes = new[] { it.Element(Content + "encoded")?.Value, Val(it, "description"), it.Element(Itunes + "summary")?.Value, it.Element(Itunes + "subtitle")?.Value }
                .Where(s => !string.IsNullOrWhiteSpace(s)).OrderByDescending(s => s!.Length).FirstOrDefault();
            e.Notes = notes?.Trim();
            if (Pod(it, "chapters") is { } chap && chap.Attribute("url")?.Value is { Length: > 0 } cu)
            {
                var type = chap.Attribute("type")?.Value ?? "";
                if (type.Length == 0 || type.Contains("json", StringComparison.OrdinalIgnoreCase)) e.ChaptersUrl = Abs(cu, feedUri);
            }
            // Transcripts: prefer a format we can show as text (SRT / VTT / plain / HTML), never JSON-only if others exist.
            var transcripts = PodAll(it, "transcript").Select(x => (url: x.Attribute("url")?.Value, type: x.Attribute("type")?.Value ?? "")).Where(x => !string.IsNullOrEmpty(x.url)).ToList();
            var tr = transcripts.OrderBy(x => TranscriptRank(x.type)).FirstOrDefault();
            if (tr.url is not null) { e.TranscriptUrl = Abs(tr.url, feedUri); e.TranscriptType = tr.type; }
            var guid = it.Element("guid")?.Value.Trim();
            e.Guid = !string.IsNullOrEmpty(guid) ? guid : !string.IsNullOrEmpty(e.AudioUrl) ? e.AudioUrl : e.Title + "|" + order;
            if (string.IsNullOrWhiteSpace(e.Title)) e.Title = HtmlText.ToPlain(e.Notes, 90) is { Length: > 0 } s ? s : "Episode";
            p.Episodes.Add(e);
        }
        if (p.Title.Length == 0) p.Title = feedUri?.Host ?? "Podcast";
        return p;
    }

    static int TranscriptRank(string type) => type.ToLowerInvariant() switch
    {
        var t when t.Contains("vtt") => 0,
        var t when t.Contains("srt") => 1,
        var t when t.Contains("plain") => 2,
        var t when t.Contains("html") => 3,
        _ => 4,
    };

    static void AddCategory(ParsedPodcast p, string? c)
    {
        if (string.IsNullOrWhiteSpace(c)) return;
        c = System.Net.WebUtility.HtmlDecode(c.Trim());
        if (!p.Categories.Contains(c, StringComparer.OrdinalIgnoreCase)) p.Categories.Add(c);
    }

    static (string url, string? type, long length)? Enclosure(XElement it, Uri? feedUri)
    {
        foreach (var enc in it.Elements("enclosure"))
        {
            var url = enc.Attribute("url")?.Value.Trim();
            if (string.IsNullOrEmpty(url)) continue;
            var type = enc.Attribute("type")?.Value.Trim();
            if (type is { Length: > 0 } && !IsPlayable(type, url)) continue;
            long.TryParse(enc.Attribute("length")?.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var len);
            return (Abs(url, feedUri) ?? url, NullIfEmpty(type), Math.Max(0, len));
        }
        // Some feeds only have media:content.
        foreach (var mc in it.Descendants(Media + "content"))
        {
            var url = mc.Attribute("url")?.Value.Trim();
            var type = mc.Attribute("type")?.Value ?? "";
            if (!string.IsNullOrEmpty(url) && IsPlayable(type, url))
            {
                long.TryParse(mc.Attribute("fileSize")?.Value, out var len);
                return (Abs(url, feedUri) ?? url, NullIfEmpty(type), Math.Max(0, len));
            }
        }
        return null;
    }

    /// <summary>Audio (or a video podcast's file, which Windows plays as sound too).</summary>
    public static bool IsPlayable(string? type, string url)
    {
        if (!string.IsNullOrWhiteSpace(type))
        {
            var t = type.ToLowerInvariant();
            if (t.StartsWith("audio/") || t.StartsWith("video/")) return true;
            if (t is "application/octet-stream" or "binary/octet-stream" or "application/x-mpegurl") return LooksLikeAudioUrl(url);
            return false;
        }
        return LooksLikeAudioUrl(url);
    }

    static bool LooksLikeAudioUrl(string url)
    {
        var path = url.Split('?', '#')[0].ToLowerInvariant();
        return path.EndsWith(".mp3") || path.EndsWith(".m4a") || path.EndsWith(".aac") || path.EndsWith(".mp4") || path.EndsWith(".ogg") || path.EndsWith(".opus") || path.EndsWith(".wav") || path.EndsWith(".flac") || path.EndsWith(".m4v");
    }

    static ParsedPodcast FromNews(ParsedFeed f)
    {
        var p = new ParsedPodcast { Title = f.Title, Description = NullIfEmpty(HtmlText.ToPlain(f.Description, 4000)), Image = f.IconUrl, Link = f.SiteUrl };
        foreach (var it in f.Items)
        {
            if (string.IsNullOrEmpty(it.EnclosureUrl) || !IsPlayable(it.EnclosureType, it.EnclosureUrl)) continue;
            p.Episodes.Add(new ParsedEpisode
            {
                Guid = it.Id, Title = it.Title, Published = it.Published, AudioUrl = it.EnclosureUrl, AudioType = it.EnclosureType,
                Notes = it.Content ?? it.Summary, Link = it.Link, Image = it.Image,
            });
        }
        return p;
    }

    /// <summary>
    /// itunes:duration: "3723", "3723.5", "62:03", "1:02:03" (and the occasional "1:02:03.250" or "45 min") in seconds;
    /// 0 when unreadable.
    /// </summary>
    public static double ParseDuration(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        s = s.Trim();
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var secs)) return secs >= 0 && secs < 1e7 ? secs : 0;
        var parts = s.Split(':');
        if (parts.Length is 2 or 3)
        {
            double total = 0;
            foreach (var part in parts)
            {
                if (!double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0) return 0;
                total = total * 60 + v;
            }
            return total;
        }
        var m = Regex.Match(s, @"^(\d+)\s*(min|mins|minutes|m)\b", RegexOptions.IgnoreCase);
        if (m.Success) return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 60;
        return 0;
    }

    static XElement? Pod(XElement e, string local) => PodAll(e, local).FirstOrDefault();
    static IEnumerable<XElement> PodAll(XElement e, string local) => e.Elements().Where(x => x.Name.LocalName == local && PodNs.Contains(x.Name.Namespace));

    static bool IsYes(string? v) => v?.Trim().ToLowerInvariant() is "yes" or "true" or "explicit";

    static int? Int(string? v) => int.TryParse(v?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : null;

    static string? Val(XElement e, string local) => e.Elements().FirstOrDefault(x => x.Name.LocalName == local && x.Name.Namespace == XNamespace.None)?.Value;

    static string Plain(string? s) => s is null ? "" : HtmlText.ToPlain(s);

    static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    static string? Abs(string? url, Uri? baseUri)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https") return u.AbsoluteUri;
        if (baseUri is not null && Uri.TryCreate(baseUri, url, out var r) && r.Scheme is "http" or "https") return r.AbsoluteUri;
        return Uri.TryCreate(url, UriKind.Absolute, out _) ? null : null;
    }
}
