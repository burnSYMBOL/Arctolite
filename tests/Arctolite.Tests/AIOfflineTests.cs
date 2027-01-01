using System.Buffers.Binary;
using System.Text;
using Arctolite.Core.Apps.AI;
using Arctolite.Core.Apps.AI.Offline;
using Arctolite.Core.Apps.AI.Tools;

namespace Arctolite.Tests;

/// <summary>
/// Writes small ZIM files (the openZIM layout: header, MIME list, directory entries, path pointers, cluster pointers,
/// uncompressed and Zstandard clusters, MD5 checksum) so the reader can be tested without a download.
/// </summary>
static class TinyZim
{
    public sealed record Item(char Ns, string Path, string Title, string Mime, string? Content, string? RedirectTo = null);

    public static string Write(string path, IEnumerable<Item> items, bool zstd = true, bool listing = true)
    {
        var list = items.ToList();
        var mimes = list.Where(i => i.RedirectTo is null).Select(i => i.Mime).Distinct().ToList();
        if (listing) mimes.Add("application/octet-stream+zimlisting");
        // Sorted by namespace and path (byte order); the listing entry is added before sorting.
        var all = list.Select(i => i).ToList();
        if (listing) all.Add(new Item('X', "listing/titleOrdered/v1", "", "application/octet-stream+zimlisting", ""));
        all = all.OrderBy(i => i.Ns).ThenBy(i => Encoding.UTF8.GetBytes(i.Path), ByteComparer.Instance).ToList();
        int Index(char ns, string p) => all.FindIndex(i => i.Ns == ns && i.Path == p);
        // The listing: articles (non-redirect C entries with HTML) in title order.
        var articles = all.Select((it, idx) => (it, idx)).Where(x => x.it.Ns == 'C' && x.it.RedirectTo is null && x.it.Mime == "text/html")
            .OrderBy(x => Encoding.UTF8.GetBytes(x.it.Title.Length > 0 ? x.it.Title : x.it.Path), ByteComparer.Instance).Select(x => x.idx).ToList();
        var listingBytes = new byte[articles.Count * 4];
        for (int i = 0; i < articles.Count; i++) BinaryPrimitives.WriteUInt32LittleEndian(listingBytes.AsSpan(i * 4), (uint)articles[i]);

        // Clusters: 0 = HTML (zstd or plain), 1 = everything else (plain).
        var c0 = new List<byte[]>(); var c1 = new List<byte[]>();
        var where = new Dictionary<int, (int Cluster, int Blob)>();
        for (int i = 0; i < all.Count; i++)
        {
            var it = all[i];
            if (it.RedirectTo is not null) continue;
            var bytes = it.Ns == 'X' ? listingBytes : Encoding.UTF8.GetBytes(it.Content ?? "");
            if (it.Mime == "text/html") { where[i] = (0, c0.Count); c0.Add(bytes); }
            else { where[i] = (1, c1.Count); c1.Add(bytes); }
        }
        byte[] Cluster(List<byte[]> blobs, bool compress)
        {
            using var body = new MemoryStream();
            uint off = (uint)(4 * (blobs.Count + 1));
            var w = new BinaryWriter(body);
            foreach (var b in blobs) { w.Write(off); off += (uint)b.Length; }
            w.Write(off);
            foreach (var b in blobs) w.Write(b);
            var raw = body.ToArray();
            if (!compress) return new byte[] { 1 }.Concat(raw).ToArray();
            using var comp = new ZstdSharp.Compressor(3);
            return new byte[] { 5 }.Concat(comp.Wrap(raw).ToArray()).ToArray();
        }
        var clusters = new[] { Cluster(c0, zstd), Cluster(c1, false) };

        using var ms = new MemoryStream();
        var bw = new BinaryWriter(ms);
        bw.Write(new byte[80]); // header, filled in at the end
        long mimePos = ms.Position;
        foreach (var m in mimes) { bw.Write(Encoding.UTF8.GetBytes(m)); bw.Write((byte)0); }
        bw.Write((byte)0);
        var direntPos = new long[all.Count];
        for (int i = 0; i < all.Count; i++)
        {
            var it = all[i];
            direntPos[i] = ms.Position;
            if (it.RedirectTo is not null)
            {
                bw.Write((ushort)0xFFFF); bw.Write((byte)0); bw.Write((byte)it.Ns); bw.Write(0u);
                bw.Write((uint)Index('C', it.RedirectTo));
            }
            else
            {
                bw.Write((ushort)mimes.IndexOf(it.Mime)); bw.Write((byte)0); bw.Write((byte)it.Ns); bw.Write(0u);
                bw.Write((uint)where[i].Cluster); bw.Write((uint)where[i].Blob);
            }
            bw.Write(Encoding.UTF8.GetBytes(it.Path)); bw.Write((byte)0);
            bw.Write(Encoding.UTF8.GetBytes(it.Title)); bw.Write((byte)0);
        }
        long pathPtrPos = ms.Position;
        foreach (var p in direntPos) bw.Write((ulong)p);
        long clusterPtrPos = ms.Position;
        long cpos = clusterPtrPos + 8 * clusters.Length;
        foreach (var c in clusters) { bw.Write((ulong)cpos); cpos += c.Length; }
        foreach (var c in clusters) bw.Write(c);
        long checksumPos = ms.Position;
        int main = Index('C', list.First(i => i.Ns == 'C' && i.RedirectTo is null).Path);
        ms.Position = 0;
        bw.Write(ZimArchive.Magic); bw.Write((ushort)6); bw.Write((ushort)1); bw.Write(new byte[16]);
        bw.Write((uint)all.Count); bw.Write((uint)clusters.Length);
        bw.Write((ulong)pathPtrPos); bw.Write(ulong.MaxValue); bw.Write((ulong)clusterPtrPos); bw.Write((ulong)mimePos);
        bw.Write((uint)main); bw.Write(uint.MaxValue); bw.Write((ulong)checksumPos);
        ms.Position = ms.Length;
        bw.Write(System.Security.Cryptography.MD5.HashData(ms.ToArray()));
        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }

    sealed class ByteComparer : IComparer<byte[]>
    {
        public static readonly ByteComparer Instance = new();
        public int Compare(byte[]? a, byte[]? b) => a.AsSpan().SequenceCompareTo(b);
    }

    public static string Html(string title, string body) => $"<html><head><title>{title}</title></head><body><h1>{title}</h1>{body}</body></html>";

    /// <summary>A little encyclopedia: crocodiles, the American Revolutionary War, black holes, Black, Peru, Lima.</summary>
    public static string Encyclopedia(string folder, bool zstd = true)
    {
        Directory.CreateDirectory(folder);
        return Write(Path.Combine(folder, "wikipedia_en_top_mini_2026-09.zim"), new[]
        {
            new Item('C', "Crocodile", "Crocodile", "text/html", Html("Crocodile", "<p>Crocodiles are large semiaquatic reptiles that live throughout the tropics in Africa, Asia, the Americas and Australia.</p><h2>References</h2><p>Junk.</p>")),
            new Item('C', "Crocodiles", "Crocodiles", "", null, RedirectTo: "Crocodile"),
            new Item('C', "American_Revolutionary_War", "American Revolutionary War", "text/html", Html("American Revolutionary War", "<p>The American Revolutionary War (19 April 1775 – 3 September 1783) was an armed conflict that won the Thirteen Colonies independence from Great Britain.</p>")),
            new Item('C', "War", "War", "text/html", Html("War", "<p>War is an armed conflict between the armed forces of states.</p>")),
            new Item('C', "Black_hole", "Black hole", "text/html", Html("Black hole", "<p>A black hole is a region of spacetime where gravity is so strong that nothing can escape.</p>")),
            new Item('C', "Black", "Black", "text/html", Html("Black", "<p>Black is the darkest colour.</p>")),
            new Item('C', "Lima", "Lima", "text/html", Html("Lima", "<p>Lima is the capital and largest city of Peru.</p>")),
            new Item('C', "Peru", "Peru", "text/html", Html("Peru", "<p>Peru is a country in western South America. Its capital is Lima.</p>")),
            new Item('M', "Title", "", "text/plain", "Best of Wikipedia"),
            new Item('M', "Date", "", "text/plain", "2026-09-14"),
            new Item('M', "Language", "", "text/plain", "eng"),
        }, zstd);
    }
}

/// <summary>The ZIM reader and the offline Wikipedia search.</summary>
public class AIZimTests
{
    static string Temp() => Path.Combine(Path.GetTempPath(), "arct-zim-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reads_entries_redirects_metadata_and_zstd_or_plain_clusters(bool zstd)
    {
        var dir = Temp();
        var path = TinyZim.Encyclopedia(dir, zstd);
        using var z = new ZimArchive(path);
        Assert.Equal(6, z.MajorVersion);
        Assert.Equal('C', z.ContentNamespace);
        Assert.True(z.HasTitleIndex); // X/listing/titleOrdered/v1, as Kiwix ships
        Assert.Equal("Best of Wikipedia", z.Metadata("Title"));
        var croc = z.FindByPath('C', "Crocodile")!;
        Assert.Equal("text/html", croc.MimeType);
        Assert.Contains("semiaquatic reptiles", z.ReadText(croc));
        var redirect = z.FindByPath('C', "Crocodiles")!;
        Assert.True(redirect.IsRedirect);
        Assert.Equal("Crocodile", z.Resolve(redirect).Path);
        Assert.Equal("American Revolutionary War", z.FindByTitle("American Revolutionary War")!.Title);
        Assert.Null(z.FindByTitle("american revolutionary war")); // titles are case-sensitive
        Assert.Equal(new[] { "Black", "Black hole" }, z.TitlesStartingWith("Black").Select(e => e.Title));
        Assert.Null(z.FindByPath('C', "Nothing"));
        Assert.Equal("Crocodile", z.MainEntry()!.Title);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Refuses_files_that_arent_zim()
    {
        var dir = Temp();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "x.zim");
        File.WriteAllBytes(path, new byte[200]);
        Assert.Throws<InvalidDataException>(() => new ZimArchive(path));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void A_damaged_header_is_a_clear_error_and_the_file_is_released()
    {
        var dir = Temp();
        var path = TinyZim.Encyclopedia(dir);
        var bytes = File.ReadAllBytes(path);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(24), uint.MaxValue); // entry count beyond int
        File.WriteAllBytes(path, bytes);
        Assert.Throws<InvalidDataException>(() => new ZimArchive(path));
        File.Delete(path); // not left open (Windows would refuse)
        Directory.Delete(dir, true);
    }

    [Fact]
    public void A_cluster_with_offsets_past_its_end_is_reported_not_crashed()
    {
        var dir = Temp();
        var path = TinyZim.Encyclopedia(dir, zstd: false);
        var bytes = File.ReadAllBytes(path);
        // Cluster 0 (HTML, uncompressed): its first offset (the size of the offset list) made huge.
        long clusterPtr = (long)BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(48));
        long c0 = (long)BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan((int)clusterPtr));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan((int)c0 + 1), 0x7FFFFFF0);
        File.WriteAllBytes(path, bytes);
        using (var z = new ZimArchive(path))
            Assert.Throws<InvalidDataException>(() => z.ReadBlob(z.FindByPath('C', "Crocodile")!));
        using (var wiki = new OfflineWikipedia(path))
            Assert.Empty(wiki.Search("what is a crocodile?"));
        Directory.Delete(dir, true);
    }

    [Theory]
    [InlineData("what is a crocodile?", "Crocodile")]
    [InlineData("when was the American Revolutionary War?", "American Revolutionary War")]
    [InlineData("tell me about black holes", "Black hole")]
    [InlineData("Crocodiles", "Crocodile")]
    [InlineData("What's the capital of Peru?", "Peru")] // (the real file also has a "Capital of Peru" redirect to Lima)
    public void Finds_the_article_for_a_question(string question, string title)
    {
        var dir = Temp();
        using var wiki = new OfflineWikipedia(TinyZim.Encyclopedia(dir));
        var found = wiki.Search(question);
        Assert.NotEmpty(found);
        Assert.Equal(title, found[0].Title);
        Assert.DoesNotContain("Junk", found[0].Text); // the references section is cut
        // "Black" adds nothing next to "Black hole"; "War" nothing next to the war itself.
        Assert.DoesNotContain(found, a => a.Title is "Black" or "War");
        wiki.Dispose();
        Directory.Delete(dir, true);
    }

    [Fact]
    public void Ignores_questions_it_has_nothing_for_and_caches_its_title_list()
    {
        var dir = Temp();
        var path = TinyZim.Encyclopedia(dir);
        using (var wiki = new OfflineWikipedia(path))
        {
            Assert.Empty(wiki.Search("Say that again in five words."));
            Assert.Empty(wiki.Search("how do I bake sourdough bread"));
            Assert.True(wiki.TitleCount >= 8);
        }
        Assert.True(File.Exists(Path.Combine(dir, "wikipedia_en_top_mini_2026-09.titles")));
        using (var again = new OfflineWikipedia(path)) Assert.Equal("Crocodile", again.Search("crocodile facts")[0].Title);
        Directory.Delete(dir, true);
    }

    [Theory]
    [InlineData("when was the American Revolutionary War?", "American Revolutionary War")]
    [InlineData("what is a crocodile", "crocodile")]
    [InlineData("Who was Ada Lovelace?", "Ada Lovelace")]
    [InlineData("when did World War II start?", "World War II")]
    public void Reads_the_topic_of_a_question(string q, string topic) => Assert.Equal(topic, OfflineWikipedia.Topic(q));

    [Fact]
    public void Kiwix_listing_and_sha256_files_are_read()
    {
        var html = "<a href=\"wikipedia_en_top_mini_2026-06.zim\">x</a> <a href=\"wikipedia_en_top_mini_2026-09.zim\">x</a> <a href=\"wikipedia_en_top_nopic_2026-10.zim\">x</a>";
        Assert.Equal("wikipedia_en_top_mini_2026-09.zim", OfflinePacks.NewestInListing(html, "wikipedia_en_top_mini_"));
        Assert.Null(OfflinePacks.NewestInListing(html, "wikipedia_en_all_mini_"));
        Assert.Equal("9e75b5f03b4ff61864772d811bd9715c9cdc27a429229abb779aaa3cc3aa8e05",
            OfflinePacks.ParseSha256("9E75B5F03B4FF61864772D811BD9715C9CDC27A429229ABB779AAA3CC3AA8E05  wikipedia_en_top_mini_2026-09.zim\n"));
        Assert.Null(OfflinePacks.ParseSha256("<html>not found</html>"));
    }

    [Fact]
    public void Packs_are_pinned_and_found_on_disk()
    {
        foreach (var p in OfflinePacks.All.Where(p => p.Kind == OfflinePackKind.Encyclopedia))
        {
            Assert.NotNull(p.File);
            Assert.StartsWith(OfflinePacks.KiwixFolder, p.File!.Url);
            Assert.StartsWith(p.KiwixPrefix!, p.File.Name);
            Assert.Matches("^[0-9a-f]{64}$", p.File.Sha256);
            Assert.Equal(p.Size, p.File.Size);
        }
        var dir = Temp();
        var top = OfflinePacks.Find("wiki-top")!;
        Assert.False(OfflinePacks.IsInstalled(dir, top));
        TinyZim.Encyclopedia(dir);
        Assert.True(OfflinePacks.IsInstalled(dir, top));
        Assert.True(OfflinePacks.BytesOnDisk(dir, top) > 0);
        Assert.True(OfflinePacks.Delete(dir, top));
        Assert.False(OfflinePacks.IsInstalled(dir, top));
        Directory.Delete(dir, true);
    }
}

/// <summary>The offline tools: places, the periodic table, eclipses, sunrise without a home place, and routing with the internet off.</summary>
public class AIOfflineToolTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 5, 15, 0, 0, TimeSpan.FromHours(-5));
    static ToolContext Offline(string? folder = null, string home = "") =>
        new(new HttpClient(new FakeHandler()), new AISettings { Offline = true, HomePlace = home }, Now, false) { Culture = "en-US", OfflineFolder = folder };

    [Theory]
    [InlineData("Ohio", 40.3, -82.8, "America/New_York")]
    [InlineData("Paris", 48.857, 2.352, "Europe/Paris")]
    [InlineData("Japan", 35.676, 139.65, "Asia/Tokyo")]
    [InlineData("Georgia", 32.7, -83.4, "America/New_York")]
    [InlineData("New York", 40.713, -74.006, "America/New_York")]
    [InlineData("Washington State", 47.4, -120.5, "America/Los_Angeles")]
    [InlineData("Queensland", -22.0, 145.0, "Australia/Brisbane")]
    public void Built_in_places(string name, double lat, double lon, string tz)
    {
        var p = Gazetteer.Find(name)!;
        Assert.Equal(lat, p.Latitude, 2);
        Assert.Equal(lon, p.Longitude, 2);
        Assert.Equal(tz, p.TimeZone);
    }

    [Fact]
    public void Georgia_is_the_country_outside_the_US_and_unknown_places_are_null()
    {
        Assert.Equal("Asia/Tbilisi", Gazetteer.Find("Georgia", null, "en-GB")!.TimeZone);
        Assert.Null(Gazetteer.Find("Xyzzyville"));
    }

    [Fact]
    public void The_places_pack_finds_towns_with_state_hints()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arct-geo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string Row(int id, string name, double lat, double lon, string cc, string admin, long pop, string tz) =>
            string.Join('\t', id, name, name, "", lat.ToString(System.Globalization.CultureInfo.InvariantCulture), lon.ToString(System.Globalization.CultureInfo.InvariantCulture), "P", "PPL", cc, "", admin, "", "", "", pop, "", "", tz, "2026-01-01");
        File.WriteAllLines(Path.Combine(dir, Gazetteer.CitiesFile), new[]
        {
            Row(1, "Columbus", 39.96, -83.0, "US", "OH", 905000, "America/New_York"),
            Row(2, "Columbus", 32.46, -84.99, "US", "GA", 206000, "America/New_York"),
            Row(3, "Springfield", 39.8, -89.64, "US", "IL", 114000, "America/Chicago"),
        });
        File.WriteAllLines(Path.Combine(dir, Gazetteer.Admin1File), new[] { "US.OH\tOhio\tOhio\t5165418", "US.GA\tGeorgia\tGeorgia\t4197000", "US.IL\tIllinois\tIllinois\t4896861" });
        Assert.True(Gazetteer.PackInstalled(dir));
        Assert.Equal(3, Gazetteer.PackCount(dir));
        Assert.Equal(39.96, Gazetteer.Find("Columbus", dir)!.Latitude, 2); // most populous
        Assert.Equal(32.46, Gazetteer.Find("Columbus, GA", dir)!.Latitude, 2);
        Assert.Equal(32.46, Gazetteer.Find("Columbus, Georgia", dir)!.Latitude, 2);
        var oh = Gazetteer.Find("Columbus, Ohio", dir)!;
        Assert.Equal("Columbus, Ohio, United States", oh.Label);
        Assert.Equal("geonames", oh.Lookup);
        Assert.Equal("America/Chicago", Gazetteer.Find("Springfield", dir)!.TimeZone);
        Gazetteer.Forget(dir);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void A_time_zone_stands_for_a_city()
    {
        var ny = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Eastern Standard Time" : "America/New_York");
        Assert.Equal("New York", Gazetteer.ForTimeZone(ny)!.Name);
        var indy = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "US Eastern Standard Time" : "America/Indiana/Indianapolis");
        Assert.Equal("Indianapolis", Gazetteer.ForTimeZone(indy)!.Name);
        // A zone without a city of its own name: one with the same rules.
        var custom = TimeZoneInfo.CreateCustomTimeZone("Somewhere/Else", TimeSpan.FromHours(9), "Else", "Else");
        Assert.Equal("Asia/Tokyo", Gazetteer.ForTimeZone(custom)!.TimeZone);
        Assert.NotNull(Gazetteer.ForTimeZone(TimeZoneInfo.Local));
    }

    [Theory]
    [InlineData("What's the atomic number of iron?", 26)]
    [InlineData("atomic mass of carbon", 6)]
    [InlineData("which element has atomic number 79", 79)]
    [InlineData("what is the chemical symbol for sodium", 11)]
    [InlineData("what is Fe", 26)]
    [InlineData("tell me about the element neon", 10)]
    public void Elements(string q, int z)
    {
        Assert.Equal(z, ElementTool.Find(q)?.Number);
        Assert.True(new ElementTool().Match(q) >= 0.9);
    }

    [Theory]
    [InlineData("I love ironing shirts")]
    [InlineData("what is a crocodile")]
    [InlineData("lead the team to victory")]
    public void Not_elements(string q) => Assert.Equal(0, new ElementTool().Match(q));

    [Fact]
    public void The_periodic_table_is_complete()
    {
        Assert.Equal(118, PeriodicTable.All.Count);
        Assert.Equal(Enumerable.Range(1, 118), PeriodicTable.All.Select(e => e.Number));
        Assert.Equal(118, PeriodicTable.All.Select(e => e.Symbol).Distinct().Count());
        Assert.Equal("Og", PeriodicTable.Number(118)!.Symbol);
        Assert.Equal("Liquid", PeriodicTable.Name("mercury")!.State);
        Assert.Equal(13, PeriodicTable.Name("aluminum")!.Number);
    }

    [Fact]
    public async Task Iron_card()
    {
        var o = await ToolFixtures.Run(new ElementTool(), "What's the atomic number of iron?", Offline());
        Assert.True(o.Instant);
        Assert.Contains("atomic number **26**", o.Markdown);
        Assert.Contains("55.845", o.Text);
    }

    [Fact]
    public async Task Next_solar_eclipse_visible_in_Ohio()
    {
        var o = await ToolFixtures.Run(new EclipseTool(), "When is the next solar eclipse visible in Ohio?", Offline());
        Assert.True(o.Instant);
        // The 26 Jan 2028 annular eclipse is a small partial at sunrise in Ohio; 14 Jan 2029 a big partial (NASA: N. America).
        Assert.Contains("Next solar eclipse: Wednesday 26 January 2028", o.Markdown);
        Assert.Contains("14 Jan 2029 (Partial)", o.Markdown);
        Assert.DoesNotContain("lunar", o.Markdown, StringComparison.OrdinalIgnoreCase);
        var total = await ToolFixtures.Run(new EclipseTool(), "When is the next total solar eclipse in Ohio?", Offline());
        Assert.Contains("14 September 2099", total.Markdown); // the next total eclipse over central Ohio
    }

    [Fact]
    public async Task Eclipses_without_a_place_and_lunar_ones_from_a_city()
    {
        var o = await ToolFixtures.Run(new EclipseTool(), "next eclipse", Offline());
        Assert.Contains("6 Feb 2027 | Annular solar eclipse", o.Markdown);
        var lunar = await ToolFixtures.Run(new EclipseTool(), "When is the next lunar eclipse visible from Tokyo?", Offline());
        Assert.Contains("Next lunar eclipse", lunar.Markdown);
        Assert.Null(await new EclipseTool().RunAsync("next eclipse visible in Xyzzyville", Offline(), CancellationToken.None));
        Assert.Equal("Ohio", EclipseTool.PlaceOf("When is the next solar eclipse visible in Ohio?"));
        Assert.Equal("London", EclipseTool.PlaceOf("next eclipse seen from London"));
        Assert.Null(EclipseTool.PlaceOf("eclipses in 2027"));
    }

    [Fact]
    public async Task Sunrise_offline_uses_the_home_place_or_the_time_zone()
    {
        var o = await ToolFixtures.Run(new SunTool(), "What time is sunrise tomorrow in Ohio?", Offline());
        Assert.Contains("Ohio", o.Markdown);
        Assert.Contains("Sunday 6 December", o.Markdown);
        var home = await ToolFixtures.Run(new SunTool(), "What time is sunrise tomorrow?", Offline(home: "Paris"));
        Assert.Contains("Paris", home.Markdown);
        Assert.False(new SunTool().UsesInternet);
        if (Gazetteer.ForTimeZone(TimeZoneInfo.Local) is { } local)
        {
            var tz = await ToolFixtures.Run(new SunTool(), "What time is sunrise tomorrow?", Offline());
            Assert.Contains(local.Name, tz.Markdown);
            Assert.Contains("time zone", tz.Markdown);
        }
    }

    [Theory]
    [InlineData("When is the next solar eclipse visible in Ohio?", "eclipse")]
    [InlineData("What time is sunrise tomorrow in Ohio?", "sun")]
    [InlineData("How many days until Christmas?", "date")]
    [InlineData("Convert 12 miles to kilometers.", "convert")]
    [InlineData("What's the atomic number of iron?", "element")]
    [InlineData("what is the moon phase tonight", "moon")]
    public void Offline_questions_go_to_offline_tools(string q, string key)
    {
        var router = new ToolRouter();
        var chosen = router.Choose(q, new AISettings { Offline = true });
        Assert.NotEmpty(chosen);
        Assert.Equal(key, chosen[0].Tool.Key);
        Assert.All(chosen, c => Assert.False(c.Tool.UsesInternet));
    }

    [Fact]
    public void Sunrise_without_a_place_still_matches_when_the_time_zone_has_a_city()
    {
        var chosen = new ToolRouter().Choose("What time is sunrise tomorrow?", new AISettings { Offline = true });
        if (Gazetteer.ForTimeZone(TimeZoneInfo.Local) is not null) Assert.Equal("sun", chosen.FirstOrDefault().Tool?.Key);
    }
}

/// <summary>The offline answer path: no network → offline Wikipedia as the source, the model told it's offline.</summary>
public class AIOfflineEngineTests
{
    [Fact]
    public async Task With_no_network_the_answer_uses_offline_Wikipedia_and_says_so()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        TinyZim.Encyclopedia(OfflinePacks.Folder(fake.DataDir));
        var settings = fake.Settings();
        await using var e = new AIEngine(fake.DataDir, settings) { NetworkAvailable = () => false };
        Assert.True(e.IsOffline);
        Assert.True(e.IsOfflinePackInstalled("wiki-top"));
        Assert.Equal("Best of Wikipedia (2026-09-14)", e.OfflineEncyclopedia);
        var events = new List<AIEvent>();
        await foreach (var ev in e.AskAsync(0, "what is a crocodile?", new AskOptions(true), CancellationToken.None)) events.Add(ev);
        var sources = events.OfType<AISourcesFound>().Single().Sources;
        Assert.Equal("Crocodile — Offline Wikipedia", sources[0].Title);
        Assert.Equal(AIEngine.OfflineSite, sources[0].Site);
        Assert.Contains(events.OfType<AIStep>(), s => s.Text.Contains("offline Wikipedia"));
        Assert.Contains("answering offline", fake.ChatRequests.Last());
        Assert.Contains("semiaquatic", fake.ChatRequests.Last());
        Assert.StartsWith(AIEngine.OfflinePrefix, string.Concat(events.OfType<AIToken>().Select(t => t.Text)));
        Assert.Empty(e.NetworkLog);
    }

    [Fact]
    public async Task Instant_tool_answers_offline_say_so_and_downloads_are_refused_while_offline()
    {
        if (!FakeLlama.Supported) return;
        await using var fake = new FakeLlama();
        var settings = fake.Settings();
        settings.Offline = true;
        await using var e = new AIEngine(fake.DataDir, settings);
        var events = new List<AIEvent>();
        await foreach (var ev in e.AskAsync(0, "Convert 12 miles to kilometers.", new AskOptions(true), CancellationToken.None)) events.Add(ev);
        Assert.Contains(events.OfType<AIStep>(), s => s.Stage == "offline");
        Assert.Contains("19.312128 km", events.OfType<AIToolResult>().Single().Output.Markdown);
        await Assert.ThrowsAsync<InvalidOperationException>(() => e.DownloadOfflinePackAsync("places", null, CancellationToken.None));
        Assert.False(e.DeleteOfflinePack("wiki-top"));
    }

    [Fact]
    public void BuiltInPlacesAreListedOnceWithCoordinatesAndZones()
    {
        var all = Gazetteer.BuiltInPlaces();
        Assert.True(all.Count > 200);
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(all, p => { Assert.InRange(p.Latitude, -90, 90); Assert.InRange(p.Longitude, -180, 180); Assert.NotNull(p.TimeZone); });
        Assert.Contains(all, p => p.Name == "Tokyo"); Assert.Contains(all, p => p.Name == "Ohio");
    }
}
