using System.Text;
using Arctolite.Core.Apps.Podcasts;

namespace Arctolite.Tests;

public class PodcastsTests
{
    const string Feed = """
        <?xml version="1.0" encoding="UTF-8"?>
        <rss version="2.0" xmlns:itunes="http://www.itunes.com/dtds/podcast-1.0.dtd" xmlns:podcast="https://podcastindex.org/namespace/1.0"
             xmlns:content="http://purl.org/rss/1.0/modules/content/" xmlns:atom="http://www.w3.org/2005/Atom">
          <channel>
            <title>Test &amp; Show</title>
            <link>https://example.com/show</link>
            <description>Plain description</description>
            <itunes:summary>&lt;p&gt;A show about &lt;b&gt;tests&lt;/b&gt;.&lt;/p&gt;</itunes:summary>
            <itunes:author>Jane Host</itunes:author>
            <itunes:image href="https://example.com/art.jpg"/>
            <itunes:type>serial</itunes:type>
            <itunes:explicit>false</itunes:explicit>
            <itunes:category text="Technology"><itunes:category text="Software How-To"/></itunes:category>
            <itunes:category text="Education"/>
            <podcast:guid>c8f6e2a1-0000-5000-8000-000000000000</podcast:guid>
            <podcast:funding url="https://example.com/support">Support us</podcast:funding>
            <podcast:liveItem status="live"><title>Live now</title><enclosure url="https://example.com/live.mp3" type="audio/mpeg"/></podcast:liveItem>
            <item>
              <title>Episode 2: Second</title>
              <itunes:title>Second</itunes:title>
              <guid isPermaLink="false">ep-2</guid>
              <pubDate>Fri, 04 Dec 2026 20:45:40 +0000</pubDate>
              <enclosure url="https://cdn.example.com/ep2.mp3?x=1&amp;y=2" length="12345678" type="audio/mpeg"/>
              <itunes:duration>1:02:03</itunes:duration>
              <itunes:season>2</itunes:season>
              <itunes:episode>14</itunes:episode>
              <itunes:episodeType>bonus</itunes:episodeType>
              <itunes:explicit>yes</itunes:explicit>
              <itunes:image href="https://example.com/ep2.jpg"/>
              <description>Short</description>
              <content:encoded><![CDATA[<p>Long <a href="https://example.com/link">notes</a> 12:34 topic</p>]]></content:encoded>
              <podcast:chapters url="https://example.com/ep2-chapters.json" type="application/json+chapters"/>
              <podcast:transcript url="https://example.com/ep2.json" type="application/json"/>
              <podcast:transcript url="https://example.com/ep2.vtt" type="text/vtt"/>
            </item>
            <item>
              <title>Episode 1</title>
              <guid>ep-1</guid>
              <pubDate>Tue, 10 Nov 2026 04:00:00 GMT</pubDate>
              <enclosure url="/media/ep1.m4a" length="" type="audio/x-m4a"/>
              <itunes:duration>3723</itunes:duration>
              <description>First &amp;nbsp; one</description>
            </item>
            <item>
              <title>Blog post without audio</title>
              <guid>post-1</guid>
            </item>
            <item>
              <title>Video episode</title>
              <guid>ep-v</guid>
              <enclosure url="https://example.com/v.mp4" type="video/mp4"/>
              <itunes:duration>62:03</itunes:duration>
            </item>
          </channel>
        </rss>
        """;

    static ParsedPodcast Parsed() => PodcastFeed.Parse(Encoding.UTF8.GetBytes(Feed), new Uri("https://example.com/feed.xml"));

    [Fact]
    public void Feed_reads_channel_itunes_and_podcast_tags()
    {
        var p = Parsed();
        Assert.Equal("Test & Show", p.Title);
        Assert.Equal("Jane Host", p.Author);
        Assert.Equal("https://example.com/art.jpg", p.Image);
        Assert.Equal("A show about tests.", p.Description);
        Assert.True(p.Serial);
        Assert.False(p.Explicit);
        Assert.Equal(new[] { "Technology", "Software How-To", "Education" }, p.Categories);
        Assert.Equal("c8f6e2a1-0000-5000-8000-000000000000", p.PodcastGuid);
        Assert.Single(p.Funding);
        Assert.Equal("Support us", p.Funding[0].Title);
    }

    [Fact]
    public void Feed_reads_episodes_and_skips_items_without_audio()
    {
        var p = Parsed();
        Assert.Equal(3, p.Episodes.Count); // the post without audio and the liveItem are left out
        var e2 = p.Episodes[0];
        Assert.Equal("Second", e2.Title);
        Assert.Equal("ep-2", e2.Guid);
        Assert.Equal("https://cdn.example.com/ep2.mp3?x=1&y=2", e2.AudioUrl);
        Assert.Equal(12345678, e2.AudioBytes);
        Assert.Equal(3723, e2.Duration);
        Assert.Equal(2, e2.Season);
        Assert.Equal(14, e2.Number);
        Assert.Equal("bonus", e2.EpisodeType);
        Assert.True(e2.Explicit);
        Assert.Equal("https://example.com/ep2.jpg", e2.Image);
        Assert.Contains("<a href", e2.Notes); // content:encoded wins over the short description
        Assert.Equal("https://example.com/ep2-chapters.json", e2.ChaptersUrl);
        Assert.Equal("https://example.com/ep2.vtt", e2.TranscriptUrl);
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 20, 45, 40, TimeSpan.Zero), e2.Published);

        var e1 = p.Episodes[1];
        Assert.Equal("https://example.com/media/ep1.m4a", e1.AudioUrl); // relative enclosure resolved
        Assert.Equal(0, e1.AudioBytes);
        Assert.Equal(3723, e1.Duration);
        Assert.Equal(3723, p.Episodes[2].Duration); // "62:03"
    }

    [Theory]
    [InlineData("3723", 3723)]
    [InlineData("3723.5", 3723.5)]
    [InlineData("62:03", 3723)]
    [InlineData("01:02:03", 3723)]
    [InlineData(" 1:02:03.5 ", 3723.5)]
    [InlineData("45 min", 2700)]
    [InlineData("", 0)]
    [InlineData("abc", 0)]
    [InlineData("-5", 0)]
    public void Durations(string text, double seconds) => Assert.Equal(seconds, PodcastFeed.ParseDuration(text), 3);

    [Fact]
    public void Feed_with_broken_entities_and_latin1_still_parses()
    {
        var xml = "<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><rss xmlns:itunes=\"http://www.itunes.com/dtds/podcast-1.0.dtd\"><channel><title>Café &nbsp;Talk & more</title>" +
                  "<item><title>One</title><enclosure url=\"https://e.com/1.mp3\" type=\"audio/mpeg\"/></item></channel></rss>";
        var bytes = Encoding.Latin1.GetBytes(xml);
        var p = PodcastFeed.Parse(bytes);
        Assert.Equal("Café Talk & more", p.Title);
        Assert.Single(p.Episodes);
    }

    [Fact]
    public void Atom_feeds_fall_back_to_the_news_parser()
    {
        var atom = """
            <feed xmlns="http://www.w3.org/2005/Atom"><title>Atom cast</title>
              <entry><id>a1</id><title>Ep</title><updated>2026-12-01T10:00:00Z</updated>
                <link rel="enclosure" type="audio/mpeg" href="https://e.com/a1.mp3"/></entry>
              <entry><id>a2</id><title>Text only</title><updated>2026-12-02T10:00:00Z</updated></entry>
            </feed>
            """;
        var p = PodcastFeed.Parse(atom);
        Assert.Equal("Atom cast", p.Title);
        Assert.Single(p.Episodes);
        Assert.Equal("https://e.com/a1.mp3", p.Episodes[0].AudioUrl);
    }

    [Fact]
    public void Podcasting20_tags_under_the_older_github_namespace()
    {
        var xml = Feed.Replace("https://podcastindex.org/namespace/1.0", "https://github.com/Podcastindex-org/podcast-namespace/blob/main/docs/1.0.md");
        var p = PodcastFeed.Parse(xml);
        Assert.Equal("https://example.com/ep2-chapters.json", p.Episodes[0].ChaptersUrl);
        Assert.Equal("c8f6e2a1-0000-5000-8000-000000000000", p.PodcastGuid);
    }

    [Fact]
    public void Not_a_feed_throws()
    {
        Assert.Throws<Arctolite.Core.Apps.News.NotAFeedException>(() => PodcastFeed.Parse("<html><body>hi</body></html>"));
    }

    [Fact]
    public void Merge_marks_new_episodes_and_keeps_your_place()
    {
        var show = new Podcast { FeedUrl = "https://example.com/feed.xml" };
        var stored = new List<Episode>();
        var now = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        int added = PodcastLibrary.Merge(show, stored, Parsed(), now, firstFetch: true);
        Assert.Equal(0, added); // first fetch: nothing counts as "new" except the newest
        Assert.Equal(3, stored.Count);
        Assert.Equal(1, show.NewCount);
        Assert.False(show.NewestFirst); // serial show: oldest first
        Assert.Equal("Test & Show", show.Title);

        var second = stored.Single(e => e.Guid == "ep-2");
        second.Position = 600;
        second.IsNew = false;
        // A new episode arrives.
        var xml = Feed.Replace("<item>\n      <title>Episode 2", "<item><title>Three</title><guid>ep-3</guid><pubDate>Sat, 05 Dec 2026 08:00:00 +0000</pubDate><enclosure url=\"https://e.com/3.mp3\" type=\"audio/mpeg\"/></item>\n    <item>\n      <title>Episode 2");
        var feed2 = PodcastFeed.Parse(xml);
        Assert.Equal(4, feed2.Episodes.Count);
        added = PodcastLibrary.Merge(show, stored, feed2, now, firstFetch: false);
        Assert.Equal(1, added);
        Assert.Equal(4, stored.Count);
        Assert.Equal(600, stored.Single(e => e.Guid == "ep-2").Position);
        Assert.True(stored.Single(e => e.Guid == "ep-3").IsNew);
        Assert.Equal(stored.Single(e => e.Guid == "ep-2").Id, PodcastLibrary.EpisodeId(show.FeedUrl, "ep-2"));
    }

    [Fact]
    public void Merge_after_the_feed_moved_keeps_the_same_episodes()
    {
        var show = new Podcast { FeedUrl = "https://old.example.com/feed.xml" };
        var stored = new List<Episode>();
        var now = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        PodcastLibrary.Merge(show, stored, Parsed(), now, firstFetch: true);
        var ep2 = stored.Single(e => e.Guid == "ep-2");
        ep2.Played = true;
        ep2.File = "C:\\x.mp3";
        var oldId = ep2.Id;
        // itunes:new-feed-url: the store switches the address before merging.
        show.FeedUrl = "https://new.example.com/rss";
        int added = PodcastLibrary.Merge(show, stored, Parsed(), now, firstFetch: false);
        Assert.Equal(0, added);
        Assert.Equal(3, stored.Count);
        Assert.Equal(oldId, stored.Single(e => e.Guid == "ep-2").Id);
        Assert.True(stored.Single(e => e.Guid == "ep-2").Played);
        Assert.Equal(1, show.NewCount);
    }

    [Fact]
    public void Trim_keeps_downloads_started_and_new()
    {
        var now = DateTimeOffset.UtcNow;
        var list = Enumerable.Range(0, 10).Select(i => new Episode { Id = "e" + i, Published = now.AddDays(-i) }).ToList();
        list[8].File = "x.mp3";
        list[9].Position = 100;
        PodcastLibrary.Trim(list, 3);
        Assert.Equal(new[] { "e0", "e1", "e2", "e8", "e9" }, list.Select(e => e.Id));
    }

    [Fact]
    public void Labels_and_search()
    {
        var e = new Episode { Title = "The Battle of Issus", Summary = "Alexander and Darius", Season = 2, Number = 5, EpisodeType = "trailer" };
        Assert.Equal("S2 · E5 · Trailer", PodcastLibrary.Label(e));
        Assert.True(PodcastLibrary.Matches(e, "issus alexander"));
        Assert.False(PodcastLibrary.Matches(e, "rome"));
    }

    // ───────── OPML ─────────

    [Fact]
    public void Opml_round_trip_and_dedupe()
    {
        var shows = new[]
        {
            new Podcast { FeedUrl = "https://feeds.example.com/a.xml", Title = "A & B", Link = "https://a.example.com" },
            new Podcast { FeedUrl = "https://feeds.example.com/b.xml", Title = "Show B" },
        };
        var opml = PodcastOpml.Export(shows);
        Assert.Contains("Arctolite Podcasts subscriptions", opml);
        var back = PodcastOpml.Import(opml, Array.Empty<string>());
        Assert.Equal(2, back.Count);
        Assert.Equal("A & B", back[0].Title);
        // Already followed (different scheme / www / trailing slash) is skipped.
        var again = PodcastOpml.Import(opml, new[] { "http://www.feeds.example.com/a.xml/" });
        Assert.Single(again);
        Assert.Equal("https://feeds.example.com/b.xml", again[0].Url);
    }

    [Fact]
    public void Opml_import_from_pasted_text_and_typed_addresses()
    {
        var found = PodcastOpml.Import("Try https://feeds.example.com/x.rss and https://feeds.example.com/x.rss again", Array.Empty<string>());
        Assert.Single(found);
        Assert.Equal("https://feeds.example.com/podcast.xml", PodcastOpml.NormaliseTyped("feed://feeds.example.com/podcast.xml"));
        Assert.Equal("https://feeds.example.com/podcast.xml", PodcastOpml.NormaliseTyped("podcast://feeds.example.com/podcast.xml"));
        Assert.Equal("https://example.com/rss", PodcastOpml.NormaliseTyped("example.com/rss"));
        Assert.Null(PodcastOpml.NormaliseTyped("not a url"));
    }

    // ───────── directory ─────────

    [Fact]
    public void Itunes_search_results()
    {
        var json = """
            {"resultCount":3,"results":[
             {"wrapperType":"track","kind":"podcast","collectionId":173001861,"collectionName":"Dan Carlin's Hardcore History","artistName":"Dan Carlin",
              "feedUrl":"https://feeds.feedburner.com/dancarlin/history?format=xml","artworkUrl600":"https://is1-ssl.mzstatic.com/a/600x600bb.jpg","primaryGenreName":"History","trackCount":15},
             {"wrapperType":"track","kind":"podcast","collectionId":2,"collectionName":"No feed"},
             {"wrapperType":"track","kind":"podcast","collectionId":3,"collectionName":"Other","artistName":"X","feedUrl":"https://x.example/rss","artworkUrl100":"https://a/100x100bb.jpg"}]}
            """;
        var r = PodcastDirectory.ParseSearch(json);
        Assert.Equal(2, r.Count);
        Assert.Equal(173001861, r[0].Id);
        Assert.Equal("https://feeds.feedburner.com/dancarlin/history?format=xml", r[0].FeedUrl);
        Assert.Equal("History", r[0].Genre);
        Assert.Equal(15, r[0].EpisodeCount);
        Assert.Contains("term=hardcore%20history", PodcastDirectory.SearchUrl("hardcore history"));
        Assert.Contains("media=podcast", PodcastDirectory.SearchUrl("x"));
        Assert.Equal("https://itunes.apple.com/lookup?entity=podcast&id=42", PodcastDirectory.LookupUrl(42));
    }

    [Fact]
    public void Top_charts_both_shapes()
    {
        var modern = """
            {"feed":{"title":"Top Shows","results":[
              {"artistName":"The New York Times","id":"1200361736","name":"The Daily","kind":"podcasts",
               "artworkUrl100":"https://is1-ssl.mzstatic.com/image/thumb/x/100x100bb.png",
               "genres":[{"genreId":"1489","name":"News"}],"url":"https://podcasts.apple.com/us/podcast/the-daily/id1200361736"}]}}
            """;
        var top = PodcastDirectory.ParseTop(modern);
        Assert.Single(top);
        Assert.Equal(1200361736, top[0].Id);
        Assert.Equal("The Daily", top[0].Title);
        Assert.Equal("News", top[0].Genre);
        Assert.Equal("https://is1-ssl.mzstatic.com/image/thumb/x/600x600bb.jpg", top[0].Artwork);
        Assert.Null(top[0].FeedUrl);

        var legacy = """
            {"feed":{"entry":[{"im:name":{"label":"The Daily"},"im:image":[{"label":"https://a/55x55bb.png"},{"label":"https://a/170x170bb.png"}],
              "im:artist":{"label":"The New York Times"},"id":{"label":"https://podcasts.apple.com/x","attributes":{"im:id":"1200361736"}},
              "category":{"attributes":{"im:id":"1526","label":"Daily News"}}}]}}
            """;
        var old = PodcastDirectory.ParseLegacyTop(legacy);
        Assert.Single(old);
        Assert.Equal(1200361736, old[0].Id);
        Assert.Equal("https://a/600x600bb.jpg", old[0].Artwork);
        Assert.Equal("Daily News", old[0].Genre);
        Assert.Equal("https://rss.applemarketingtools.com/api/v2/gb/podcasts/top/25/podcasts.json", PodcastDirectory.TopUrl("gb"));
        Assert.Equal("US", PodcastDirectory.Country("United States"));
        Assert.Equal("https://itunes.apple.com/us/rss/toppodcasts/limit=25/json", PodcastDirectory.LegacyTopUrl());
        Assert.Equal("https://itunes.apple.com/de/rss/toppodcasts/limit=100/genre=1303/json", PodcastDirectory.LegacyTopUrl("de", 100, 1303));
        Assert.Equal(PodcastDirectory.Categories.Count, PodcastDirectory.Categories.Select(c => c.Id).Distinct().Count());
    }

    // ───────── chapters ─────────

    [Fact]
    public void Json_chapters()
    {
        var json = """
            {"version":"1.2.0","chapters":[
              {"startTime":120.5,"title":"Second","img":"https://e.com/2.jpg"},
              {"startTime":0,"title":"Intro"},
              {"startTime":60,"title":"Art only","toc":false},
              {"startTime":"5:00","title":"Third","url":"https://e.com"},
              {"title":"No start"}]}
            """;
        var c = Chapters.ParseJson(json);
        Assert.Equal(new[] { "Intro", "Second", "Third" }, c.Select(x => x.Title));
        Assert.Equal(300, c[2].Start);
        Assert.Equal("https://e.com/2.jpg", c[1].Image);
        Assert.Equal(-1, Chapters.IndexAt(Array.Empty<Chapter>(), 10));
        Assert.Equal(0, Chapters.IndexAt(c, 100));
        Assert.Equal(1, Chapters.IndexAt(c, 120.4));
        Assert.Equal(2, Chapters.IndexAt(c, 4000));
    }

    static byte[] Frame(string id, byte[] body, bool v4)
    {
        var size = body.Length;
        var h = Encoding.ASCII.GetBytes(id).Concat(v4
            ? new[] { (byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F) }
            : new[] { (byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size }).Concat(new byte[2]);
        return h.Concat(body).ToArray();
    }

    static byte[] BE(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };

    static byte[] Chap(string element, uint start, uint end, string title, bool v4, byte enc = 3)
    {
        var tb = enc == 1 ? new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes(title)).ToArray() : Encoding.UTF8.GetBytes(title);
        var tit2 = Frame("TIT2", new[] { enc }.Concat(tb).ToArray(), v4);
        var body = Encoding.ASCII.GetBytes(element).Concat(new byte[] { 0 }).Concat(BE(start)).Concat(BE(end)).Concat(BE(uint.MaxValue)).Concat(BE(uint.MaxValue)).Concat(tit2).ToArray();
        return Frame("CHAP", body, v4);
    }

    static byte[] Tag(bool v4, params byte[][] frames)
    {
        var all = frames.SelectMany(f => f).Concat(new byte[20]).ToArray(); // padding
        int size = all.Length;
        var header = new byte[] { (byte)'I', (byte)'D', (byte)'3', (byte)(v4 ? 4 : 3), 0, 0, (byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F) };
        return header.Concat(all).Concat(new byte[] { 0xFF, 0xFB, 0x90, 0x00 }).ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Id3_chap_frames(bool v4)
    {
        var tit = Frame("TIT2", new byte[] { 3 }.Concat(Encoding.UTF8.GetBytes("Episode title")).ToArray(), v4);
        var data = Tag(v4, tit, Chap("ch1", 65_000, 120_000, "Café talk", v4), Chap("ch0", 0, 65_000, "Opening", v4, enc: 1));
        var c = Chapters.ParseId3(data);
        Assert.Equal(2, c.Count);
        Assert.Equal("Opening", c[0].Title);
        Assert.Equal(0, c[0].Start);
        Assert.Equal("Café talk", c[1].Title);
        Assert.Equal(65, c[1].Start);
        Assert.Equal(120, c[1].End);
        Assert.Equal(data.Length - 4, Chapters.Id3Length(data));
    }

    [Fact]
    public void Id3_without_tag_or_cut_off()
    {
        Assert.Empty(Chapters.ParseId3(new byte[] { 0xFF, 0xFB, 0x90, 0 }));
        var data = Tag(false, Chap("c", 0, 1000, "A", false));
        Assert.Empty(Chapters.ParseId3(data.AsSpan(0, 20)));
    }

    // ───────── playback ─────────

    [Fact]
    public void Resume_positions()
    {
        Assert.Equal(0, Playback.ResumeAt(5, 3600, false)); // hardly started
        Assert.Equal(597, Playback.ResumeAt(600, 3600, false)); // backs up 3 s
        Assert.Equal(0, Playback.ResumeAt(3590, 3600, false)); // finished
        Assert.Equal(0, Playback.ResumeAt(600, 3600, true)); // played
        Assert.Equal(597, Playback.ResumeAt(600, 0, false)); // unknown length
        Assert.True(Playback.IsFinished(3560, 3600));
        Assert.False(Playback.IsFinished(3000, 3600));
        Assert.True(Playback.IsFinished(59, 60)); // short clips: 10% slack
        Assert.False(Playback.IsFinished(100, 0));
    }

    [Fact]
    public void Skips_and_speeds()
    {
        Assert.Equal(0, Playback.Skip(10, -Playback.SkipBack, 100));
        Assert.Equal(99.5, Playback.Skip(90, Playback.SkipForward, 100));
        Assert.Equal(130, Playback.Skip(100, 30, 0));
        Assert.Equal(1.1, Playback.NextSpeed(1.0));
        Assert.Equal(0.5, Playback.NextSpeed(3.0));
        Assert.Equal(3.0, Playback.ClampSpeed(5));
        Assert.Equal(0.5, Playback.ClampSpeed(0.1));
        Assert.Equal(1.0, Playback.ClampSpeed(double.NaN));
        Assert.Equal("1.5×", Playback.SpeedLabel(1.5));
        Assert.Equal("1×", Playback.SpeedLabel(1));
        Assert.Equal(1800, Playback.Remaining(0, 3600, 2));
        Assert.Equal("1:02:03", Playback.Clock(3723.9));
        Assert.Equal("4:05", Playback.Clock(245));
        Assert.Equal("1 hr 2 min", Playback.Length(3723));
        Assert.Equal("45 min", Playback.Length(2700));
        Assert.Equal("40 min left", Playback.LengthOrLeft(300, 2700));
    }

    [Fact]
    public void Sleep_timer()
    {
        var t = new SleepTimer();
        var now = new DateTimeOffset(2026, 12, 5, 22, 0, 0, TimeSpan.Zero);
        t.Start(15, now);
        Assert.True(t.IsOn);
        Assert.False(t.Due(now.AddMinutes(14), false));
        Assert.Equal("Stops in 1:00", t.Label(now.AddMinutes(14)));
        Assert.Equal(0.5, t.FadeFactor(now.AddMinutes(15).AddSeconds(-5)), 3);
        Assert.True(t.Due(now.AddMinutes(15), false));
        Assert.False(t.IsOn);
        t.Start(0, now);
        Assert.False(t.Due(now.AddHours(3), false));
        Assert.True(t.Due(now.AddHours(3), true));
    }

    [Fact]
    public void Up_next_queue()
    {
        var q = new UpNextQueue(new[] { "a", "b", "a" });
        Assert.Equal(new[] { "a", "b" }, q.Items);
        q.Add("c");
        q.Add("b");
        q.PlayNext("c");
        Assert.Equal(new[] { "c", "a", "b" }, q.Items);
        q.Move(0, 2);
        Assert.Equal(new[] { "a", "b", "c" }, q.Items);
        Assert.Equal("b", q.Next(id => id != "a")); // "a" no longer exists
        q.Started("c");
        Assert.Equal(0, q.Count);
        Assert.Null(q.Next());
    }

    // ───────── downloads ─────────

    [Fact]
    public void Auto_download_picks_and_evictions()
    {
        var now = DateTimeOffset.UtcNow;
        var eps = Enumerable.Range(0, 6).Select(i => new Episode { Id = "e" + i, Published = now.AddDays(-i), AudioUrl = "https://e.com/" + i + ".mp3" }).ToList();
        eps[0].Played = true;
        eps[1].File = "x";
        var picks = DownloadPlanner.AutoPicks(eps, 3, new HashSet<string> { "e2" });
        Assert.Empty(picks); // newest three: played, downloaded, deleted by you
        picks = DownloadPlanner.AutoPicks(eps, 4);
        Assert.Equal(new[] { "e2", "e3" }, picks.Select(e => e.Id));
        Assert.Empty(DownloadPlanner.AutoPicks(eps, 0));

        var downloads = eps.Select((e, i) => (e, 100L)).ToList();
        eps[4].Played = true; eps[4].LastPlayed = now.AddDays(-10);
        eps[0].LastPlayed = now.AddDays(-1);
        var gone = DownloadPlanner.Evictions(downloads, 350, new HashSet<string> { "e5" });
        // 600 bytes, limit 350: three go. Played first (oldest played first), then the oldest unplayed (e5 is kept).
        Assert.Equal(new[] { "e4", "e0", "e3" }, gone.Select(e => e.Id));
        Assert.Empty(DownloadPlanner.Evictions(downloads, 1000, new HashSet<string>()));
    }

    [Fact]
    public void Download_file_names()
    {
        var e = new Episode { Id = "abcdef123", Title = "What? A \"quote\" / slash:", Published = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero), AudioUrl = "https://e.com/file?id=3", AudioType = "audio/x-m4a" };
        Assert.Equal("2026-12-04 What A quote slash [abcdef].m4a", DownloadPlanner.FileName(e));
        Assert.Equal(".mp3", DownloadPlanner.Extension("https://e.com/a.MP3?x", null));
        Assert.Equal("1.5 GB", DownloadPlanner.Size(1610612736).Replace(',', '.'));
    }

    // ───────── show notes ─────────

    [Fact]
    public void Show_notes_blocks_links_and_timestamps()
    {
        var html = "<p>Hello <b>bold</b> and <a href=\"https://e.com\">a link</a>.</p><script>alert(1)</script>" +
                   "<ul><li>00:00 Intro</li><li>1:02:03 Late</li><li>99:99 not a time</li></ul><h2>Links</h2><p>Line<br>two <a href=\"javascript:alert(1)\">x</a></p>";
        var blocks = ShowNotes.Parse(html, duration: 4000);
        Assert.Equal(NoteBlockKind.Paragraph, blocks[0].Kind);
        Assert.Contains(blocks[0].Spans, s => s.Text == "bold" && s.Bold);
        Assert.Contains(blocks[0].Spans, s => s.Text == "a link" && s.Link == "https://e.com/" || s.Link == "https://e.com");
        Assert.DoesNotContain(blocks.SelectMany(b => b.Spans), s => s.Text.Contains("alert"));
        var items = blocks.Where(b => b.Kind == NoteBlockKind.ListItem).ToList();
        Assert.Equal(3, items.Count);
        Assert.Equal(0, items[0].Spans[0].Seek);
        Assert.Equal(3723, items[1].Spans[0].Seek);
        Assert.DoesNotContain(items[2].Spans, s => s.Seek is not null);
        Assert.Contains(blocks, b => b.Kind == NoteBlockKind.Heading && b.Spans[0].Text == "Links");
        var last = blocks[^1];
        Assert.Contains("\n", string.Concat(last.Spans.Select(s => s.Text)));
        Assert.DoesNotContain(last.Spans, s => s.Link?.StartsWith("javascript") == true);
        Assert.StartsWith("Hello bold and a link.", ShowNotes.ToText(blocks));
    }

    [Fact]
    public void Show_notes_from_plain_text_and_stamps_past_the_end()
    {
        var blocks = ShowNotes.Parse("First line\n\nSee https://e.com/x at 10:00\n\n50:00 too late", duration: 1200);
        Assert.Equal(3, blocks.Count);
        Assert.Contains(blocks[1].Spans, s => s.Link is not null);
        Assert.Contains(blocks[1].Spans, s => s.Seek == 600);
        Assert.DoesNotContain(blocks[2].Spans, s => s.Seek is not null);
        Assert.Equal(3723, ShowNotes.ParseStamp("1:02:03"));
        Assert.Null(ShowNotes.ParseStamp("hello"));
    }
}
