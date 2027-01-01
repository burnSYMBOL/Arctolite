using System.Text;
using System.Text.Json;
using Arctolite;
using Arctolite.Checks;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Music;
using Arctolite.UI.Apps.News;
using Avalonia.Headless;

/// <summary>What came with 1.2: Today, keys in the list, sharing, episodes, names and words instead of addresses, page colours, find, sync.</summary>
static class More
{
    static Site _s = null!; static readonly DateTimeOffset Now = DateTimeOffset.UtcNow; static int _busy;

    /// <summary>A WAV of a soft tone.</summary>
    static byte[] Tone(int seconds)
    {
        int rate = 8000, n = rate * seconds * 2; using var m = new MemoryStream(); using var w = new BinaryWriter(m); w.Write("RIFF"u8); w.Write(36 + n); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n);
        for (int i = 0; i < n / 2; i++) w.Write((short)(Math.Sin(i * 0.3) * 3000)); return m.ToArray();
    }
    static readonly byte[] Episode = Tone(120);

    static Site.Answer? Serve(string path, Dictionary<string, string> h)
    {
        var s = _s;
        if (path.StartsWith("/pic/")) return new(200, "image/png", Site.Png(600, 350, path[5]));
        if (path == "/feed")
        {
            var today = DateTime.Now.TimeOfDay.TotalMinutes; var items = new List<string>();
            for (int i = 0; i < 12; i++) items.Add(Site.Item("t" + i, $"Today's story {i}", s.At("/a/" + i), $"<p>Words about the harbour, number {i}. The harbour is quiet.</p><p>And the harbour again.</p>", Now.AddMinutes(-Math.Min(today - 1, i + 1))));
            items.Add(Site.Item("ep", "Episode one: the tides", s.At("/a/ep"), "<p>A talk about tides.</p>", Now.AddDays(-1.2), s.At("/pic/3.png"), extra: $"<enclosure url='{s.At("/ep.wav")}' type='audio/x-wav' length='{Episode.Length}'/>"));
            items.Add(Site.Item("bad", "Episode two: silence", s.At("/a/bad"), "<p>This one is broken.</p>", Now.AddDays(-1.3), extra: $"<enclosure url='{s.At("/none.mp3")}' type='audio/mpeg' length='1'/>"));
            for (int i = 0; i < 20; i++) items.Add(Site.Item("o" + i, $"Old story {i}", s.At("/o/" + i), $"<p>Old {i}.</p>", Now.AddDays(-3).AddMinutes(-i), i % 2 == 0 ? s.At($"/pic/{i % 9}.png") : null));
            return Site.Xml(Site.Rss("Harbour Post", s.At("/"), items));
        }
        if (path == "/ep.wav")
        {
            if (h.GetValueOrDefault("Range") is { } r && r.StartsWith("bytes=")) { var p = r[6..].Split('-'); int a = int.Parse(p[0]), b = p[1] == "" ? Episode.Length - 1 : Math.Min(int.Parse(p[1]), Episode.Length - 1); return new(206, "audio/wav", Episode[a..(b + 1)], $"Accept-Ranges: bytes\r\nContent-Range: bytes {a}-{b}/{Episode.Length}\r\n"); }
            return new(200, "audio/wav", Episode, "Accept-Ranges: bytes\r\n");
        }
        if (path == "/gulls") return Site.Xml(Site.Rss("Gull Weekly", s.At("/"), [Site.Item("1", "Gulls are back", s.At("/g"), "<p>They are.</p>", Now)]));
        if (path.StartsWith("/wiki"))
        {
            if (path.Contains("list=search")) { _busy++; return new(200, "application/json", "{\"error\":{\"code\":\"busy\"}}"u8.ToArray()); }
            if (path.Contains("wbsearchentities")) return Site.Text("application/json", path.Contains("nothingatall") ? """{"search":[]}""" : """{"search":[{"id":"Q1"},{"id":"Q2"},{"id":"Q3"},{"id":"evil/../x"}]}""");
            return Site.Text("application/json", $$"""{"entities":{"Q1":{"labels":{"en":{"value":"Gull Weekly"} },"descriptions":{"en":{"value":"magazine about gulls"} },"claims":{"P1019":[{"rank":"normal","mainsnak":{"datavalue":{"value":"{{s.At("/gulls")}}"} } }]} },"Q2":{"labels":{"en":{"value":"Gull Bay"} },"descriptions":{"en":{"value":"town in Canada"} },"claims":{"P856":[{"rank":"normal","mainsnak":{"datavalue":{"value":"https://bay.example"} } }]} },"Q3":{"labels":{},"claims":{} } } }""");
        }
        return null;
    }

    public static int Run(string[] args) => Drive.Run("news", args, Arctolite.Program.Window, async d =>
    {
        NewsWindow W() => d.News(); var S = Help.Store; Article A(string t) => Help.Store.AllArticles.First(a => a.Title == t); FeedSearch.At = _s.At("/wiki");
        await d.Follow(_s.At("/feed")); await d.Idle(); await d.Pump(400); d.Is(S.AllArticles.Count() == 34 && W().ClockRunning, "the first feed starts the half-hour clock");

        // ── Today ──
        await d.Click("Today"); await d.Pump(200); d.Is(d.Sees("12 unread of 12") && !d.Sees("Old story 0"), "Today has today's stories only"); await d.Pic("01-today");

        // ── the keys in the list ──
        await d.Click("Card size (pinch the stories, or ⌘ and scroll)"); await d.Menu("Compact list"); await d.Pump(200);
        await d.Key(Key.Down); d.Is(W().Chosen == "Today's story 0", "an arrow key chooses the first story", W().Chosen); await d.Key(Key.Down); await d.Key(Key.Down); d.Is(W().Chosen == "Today's story 2" && d.All<ArticleRow>().Single(r => r.Chosen).Article.Title == "Today's story 2", "and goes down", W().Chosen); await d.Pic("02-chosen");
        await d.Key(Key.S); d.Is(A("Today's story 2").Starred, "S stars the chosen one"); await d.Key(Key.L); await d.Key(Key.M); d.Is(A("Today's story 2") is { ReadLater: true, Read: true }, "L and M too");
        await d.Key(Key.End); d.Is(W().Chosen == "Today's story 11" && d.All<ArticleRow>().Any(r => r.Chosen), "End goes to the last, in view"); await d.Key(Key.Home); await d.Key(Key.Enter); await d.Pump(250); d.Is(W().Reader.IsEffectivelyVisible && d.Sees("number 0."), "Return opens it"); await d.Key(Key.Escape); d.Is(W().Chosen == "Today's story 0", "Escape comes back to it");
        await d.Key(Key.Down); await d.Key(Key.Space); await d.Pump(250); d.Is(d.Sees("number 1."), "so does the space bar"); await d.Key(Key.Space); await d.Pump(250); d.Is(d.Sees("number 3."), "in a short story, space goes on to the next unread one (2 is read)"); await d.Key(Key.Escape); d.Is(W().Chosen == "Today's story 3", "the list follows", W().Chosen);
        await d.Click("All articles"); await d.Click("Card size (pinch the stories, or ⌘ and scroll)"); await d.Menu("Small cards"); await d.Pump(300); await d.Key(Key.Home); int cols = d.All<VirtualGrid>().First().Columns; await d.Key(Key.Down); d.Is(cols > 1 && W().Chosen == $"Today's story {cols}", "in cards, down goes a row down", $"{cols}: {W().Chosen}"); await d.Key(Key.Right); d.Is(W().Chosen == $"Today's story {cols + 1}", "and right one along"); await d.Pic("03-chosen-card");

        // ── above and below ──
        var six = d.All<ArticleRow>().First(r => r.Article.Title == "Today's story 5"); await d.Click(six, MouseButton.Right); await d.Pump(150); await d.Pic("04-story-menu"); await d.Menu("Mark all above as read"); d.Is(Enumerable.Range(0, 5).All(i => A($"Today's story {i}").Read) && !A("Today's story 5").Read && !A("Today's story 6").Read, "everything above is read, the story itself and below aren't"); await d.Click("Undo"); await d.Pump(150); d.Is(!A("Today's story 4").Read && A("Today's story 0").Read, "Undo brings back what was unread");
        await d.Click(d.All<ArticleRow>().First(r => r.Article.Title == "Today's story 5"), MouseButton.Right); await d.Menu("Mark all below as read"); d.Is(A("Old story 19").Read && A("Today's story 6").Read && !A("Today's story 5").Read, "and below"); await d.Click("Undo");

        // ── sharing ──
        IReadOnlyList<string>? shared = null; ShareMenu.StandIn = x => { shared = x; return true; }; await d.Open("Today's story 5"); await d.Click("Share this story"); d.Is(shared is ["Today's story 5", var url] && url == _s.At("/a/5"), "Share gives the title and the address", string.Join(" | ", shared ?? []));
        ShareMenu.StandIn = _ => false; await d.Click("Share this story"); d.Is(d.Toast?.Contains("link was copied") == true, "when the Mac can't share, the link is copied", d.Toast); ShareMenu.StandIn = null;

        // ── words in the story ──
        await d.Key(Key.F, RawInputModifiers.Meta); await d.Pump(150); await d.Type("harbour"); await d.Pump(150); d.Is(d.Sees("1 of 3") && W().Reader.SelectedText == "harbour", "⌘F finds words in the story", W().Reader.SelectedText); await d.Pic("05-find"); await d.Key(Key.Enter); d.Is(d.Sees("2 of 3"), "Return goes to the next"); await d.Click("Previous place"); d.Is(d.Sees("1 of 3"), "and back"); await d.Type("zz"); await d.Pump(100); d.Is(d.Sees("Not in this story"), "or says it isn't there"); await d.Key(Key.Escape); d.Is(W().Reader.IsEffectivelyVisible && !d.Sees("Not in this story"), "Escape closes find, not the story");

        // ── how stories look ──
        await d.Click("Text size, font and colours"); await d.Menu("Page colour, spacing and width…"); await d.Click("Paper"); await d.Click("Wide"); S.Settings.Lines = 2; await d.Pump(100); await d.Pic("06-look"); double before = d.Line("Words about").LineHeight; await d.Click("Done"); await d.Pump(300); d.Is(W().Reader.Background is SolidColorBrush { Color: { R: 0xF6, B: 0xDC } } && d.Line("Words about").LineHeight > before && S.Settings.Width == 2, "stories on paper, wide and with more space"); await d.Pic("07-paper");
        S.Settings.Page = 4; await d.Key(Key.J); await d.Pump(250); d.Is(W().Reader.Background is SolidColorBrush { Color: { R: 0, G: 0, B: 0 } }, "black is really black"); await d.Pic("08-black"); S.Settings.Page = 0; S.Settings.Lines = S.Settings.Width = 1; await d.Key(Key.Escape);

        // ── episodes ──
        await d.Open("Episode one: the tides"); string? went = null; await d.Click("Listen to the episode"); await d.Until(() => { W().Sound.Tick(); return W().Sound.Position > 0.3; }, 15000); d.Is(W().Sound is { Playing: true, Position: > 0.3 } && Math.Abs(W().Sound.Length - 120) < 1, "an episode plays inside News", $"{W().Sound.Position:0.0} of {W().Sound.Length:0.0} {W().Sound.Problem}"); await d.Pump(700); d.Is(d.Sees("of 2:00"), "the bar shows how far"); await d.Pic("09-episode");
        await d.Click("Forward 30 seconds"); await d.Until(() => W().Sound.Position > 29, 5000); d.Is(W().Sound.Position is > 29 and < 40, "30 seconds on", W().Sound.Position.ToString("0.0")); await d.Click("Back 15 seconds"); await d.Until(() => W().Sound.Position < 25, 5000); d.Is(W().Sound.Position is > 13 and < 25, "15 back", W().Sound.Position.ToString("0.0")); await d.Click("Speed"); await d.Menu("1.5×"); d.Is(S.Settings.SoundSpeed == 1.5 && W().Sound.Playing, "faster");
        await d.Key(Key.Escape); await d.Pump(200); d.Is(W().Sound.Playing && d.Named("Pause the episode") is not null, "it goes on while you look at the list"); await d.Pic("10-episode-list"); d.W.Width = 640; d.W.Height = 520; await d.Pump(200); await d.Pic("11-episode-small"); d.Is(d.Small() == "", "every button is big enough", d.Small()); d.W.Width = 1180; d.W.Height = 800;
        await d.Pump(300); await d.Click("Pause the episode"); await d.Pump(400); double stood = W().Sound.Position; await d.Pump(700); d.Is(!W().Sound.Playing && Math.Abs(W().Sound.Position - stood) < 0.3, "pause", $"{stood:0.0} {W().Sound.Position:0.0} {W().Sound.Playing}"); await d.Pic("11b-paused"); await d.Click("Stop and close the player"); await d.Pump(150); await d.Pic("11c-closed"); d.Is(W().Heard is null && S.Settings.HeardTo.Count == 1 && d.Named("Play the episode") is null, "closing remembers the place", $"{W().Heard?.Title} {S.Settings.HeardTo.Count} {stood}"); W().PlaySound(A("Episode one: the tides")); await d.Until(() => { W().Sound.Tick(); return W().Sound.Position > stood - 2 && W().Sound.Ready; }, 8000); await d.Pump(700); d.Is(W().Sound.Position >= stood - 2 && W().Sound.Position < stood + 8, "and it goes on there", $"{stood:0} → {W().Sound.Position:0}");
        W().PlaySound(A("Episode two: silence")); await d.Until(() => d.Toast?.Contains("couldn't be played") == true, 12000); d.Is(d.Toast?.Contains("couldn't be played") == true && W().Heard is null, "a broken episode says so", d.Toast); d.Is(!d.All<Border>().Any(b => b.IsEffectivelyVisible && b.Height == 62), "and the bar goes away"); await d.Pic("12-broken"); _ = went;

        // ── words instead of an address ──
        int asked = _s.Asked.Count; await d.Follow("space"); await d.Pump(300); d.Is(d.Sees("Find feeds") && d.Named("Follow Space.com") is not null && _s.Asked.Count == asked, "words search the popular feeds, without asking anyone"); await d.Pic("13-search"); await d.Key(Key.A, RawInputModifiers.Meta); await d.Type("gull"); await d.Pump(200); d.Is(d.Sees("None of the popular feeds"), "none fits: it says so"); await d.Click("Search the internet for more"); await d.Until(() => d.Sees("Gull Weekly"), 6000); d.Is(d.Sees("Gull Weekly") && !d.Sees("Gull Bay") && _busy == 1, "Wikidata knows a magazine (a town isn't offered), also while its search is busy"); await d.Pic("14-found");
        await d.Click("Follow Gull Weekly"); await d.Idle(); await d.Pump(300); d.Is(d.Sees("Gulls are back"), "and it's followed"); await d.Follow("nothingatall"); await d.Pump(200); await d.Click("Search the internet for more"); await d.Until(() => d.Sees("Nothing found."), 6000); d.Is(d.Sees("Nothing found."), "nothing found says what else to try"); await d.Key(Key.Escape); FeedSearch.At = "http://127.0.0.1:1/"; await d.Follow("offline words"); await d.Pump(200); await d.Click("Search the internet for more"); await d.Until(() => d.Sees("didn't work"), 8000); d.Is(d.Sees("didn't work") && d.Named("Try again") is not null, "no internet: it says so and can try again"); await d.Key(Key.Escape);

        // ── YouTube ──
        var yt = S.Add("https://www.youtube.com/feeds/videos.xml?channel_id=UC0000000000000000000000", "Boats on video", null, new ParsedFeed { Title = "Boats on video", Items = { new ParsedItem { Id = "yt:video:abc123XYZ_-", Title = "Launching a boat", Link = "https://www.youtube.com/watch?v=abc123XYZ_-", Content = "<p>We launch it.</p>", Published = Now } } }); await d.Open("Launching a boat"); d.Is(W().Reader.Pictures.Count(p => p.Video) == 1 && d.Sees("We launch it."), "a video from a channel stands above its words"); await d.Pic("15-video"); await d.Key(Key.Escape); S.Remove(yt);

        // ── the Dock's number, quiet feeds ──
        await d.Key(Key.OemComma, RawInputModifiers.Meta); await d.Pump(200); d.Is(W().DockText == "", "no number on the Dock icon unless asked for"); d.Named("Unread stories on the Dock icon")!.BringIntoView(); await d.Pump(150); await d.Click("Unread stories on the Dock icon"); await d.Pump(150); await d.Pic("16-settings"); d.Is(W().DockText == S.AllArticles.Count(a => !a.Read).ToString(), "with the switch on, it counts", W().DockText); await d.Click("Done"); await d.Pump(150); await d.Click("All articles"); await d.Click(d.All<ArticleRow>().First(r => !r.Article.Read), MouseButton.Right); await d.Menu("Mark as read"); d.Is(W().DockText == S.AllArticles.Count(a => !a.Read).ToString(), "and follows", W().DockText);

        // ── the same on two Macs ──
        var cloud = Path.Combine(Storage.UserFolder("iCloud"), "Drive"); Directory.CreateDirectory(cloud); await d.Click("More"); await d.Menu("Same on all your Macs…"); await d.Pic("17-sync"); await d.Click("Use iCloud Drive"); await d.Until(() => d.Toast?.StartsWith("Synced") == true); var dir = Path.Combine(cloud, "Arctolite News"); var mine = Directory.GetFiles(dir).Single(); d.Is(d.Toast?.StartsWith("Synced") == true, "sync writes one file into iCloud Drive", Path.GetFileName(mine));
        SyncFile File_(string f) => JsonSerializer.Deserialize<SyncFile>(File.ReadAllText(f), AppHost.Json)!; var here = File_(mine); d.Is(here.Feeds.Count == 2 && here.Marks[A("Today's story 2").Id].B == 7 && !here.Marks.ContainsKey(A("Old story 3").Id), "with the feeds and only the marks you made");
        // Another Mac: read one, unstarred another, follows one more, moved a feed to a folder; it hasn't heard of the newest changes here.
        long later = DateTimeOffset.UtcNow.AddSeconds(5).ToUnixTimeMilliseconds(); var gull = S.FindByUrl(_s.At("/gulls"))!; S.Remove(gull); await d.Pump(50);
        var other = new SyncFile(); other.Marks[A("Old story 3").Id] = new SyncMark { B = 1, T = later }; other.Marks[A("Today's story 2").Id] = new SyncMark { B = 1, T = later }; other.Marks[A("Today's story 0").Id] = new SyncMark { B = 0, T = 5 }; other.Feeds[_s.At("/feed")] = new SyncFeed { Title = "Harbour", Folder = "Boats", T = later }; other.Feeds["https://gone.example/feed"] = new SyncFeed { Title = "Gone", Gone = true, T = later };
        File.WriteAllText(Path.Combine(dir, "Arctolite News sync other.json"), JsonSerializer.Serialize(other, AppHost.Json)); File.WriteAllText(Path.Combine(dir, "Arctolite News sync third.json"), "{\"Marks\": {\"x\""); await S.Sync.LookIfNewer(); await d.Pump(200);
        d.Is(A("Old story 3").Read && A("Today's story 2") is { Read: true, Starred: false, ReadLater: false } && A("Today's story 0").Read, "newer marks from the other Mac count, older ones don't, and an unfinished file is no trouble"); d.Is(S.FindByUrl(_s.At("/feed")) is { Folder: "Boats", DisplayName: "Harbour" } && S.Feeds.Count == 1, "its folder and name too"); here = File_(mine); d.Is(here.Feeds[_s.At("/gulls")].Gone && here.Marks[A("Old story 3").Id].T == later, "and what was unfollowed here is told");
        other.Feeds[_s.At("/gulls")] = new SyncFeed { Title = "Gull Weekly", T = later + 1000 }; File.WriteAllText(Path.Combine(dir, "Arctolite News sync other.json"), JsonSerializer.Serialize(other, AppHost.Json)); await S.Sync.LookIfNewer(); await d.Idle(); await d.Pump(300); d.Is(S.FindByUrl(_s.At("/gulls")) is { } g2 && S.ArticlesOf(g2.Id).Count == 1, "a feed followed there comes here, with its stories"); int files = Directory.GetFiles(dir).Length; var stamp = File.GetLastWriteTimeUtc(mine); await S.Sync.Run(); await S.Sync.LookIfNewer(); d.Is(File.GetLastWriteTimeUtc(mine) == stamp, "nothing new: nothing is written");
        W().ToggleStar(A("Old story 5")); await d.Restart(); d.Is(File_(mine).Marks[A("Old story 5").Id].B == 2 && A("Old story 3").Read, "closing the window sends the last changes"); await d.Idle(); Directory.Move(dir, dir + "-away"); await Help.Store.Sync.Run(); d.Is(Help.Store.Sync.Problem?.Contains("isn't there") == true && Help.Store.Feeds.Count == 2, "a missing folder harms nothing", Help.Store.Sync.Problem); await d.Click("More"); await d.Menu("Same on all your Macs…"); d.Is(d.Sees("It isn't working"), "and the sheet says so"); await d.Pic("18-sync-problem"); await d.Click("Stop syncing on this Mac"); d.Is(Help.Store.Settings.SyncFolder is null && Help.Store.Feeds.Count == 2, "it can be stopped; the feeds stay"); d.W.Close();
    }, _ => { _s = new Site((_, _) => null); _s.Handle = Serve; });
}
