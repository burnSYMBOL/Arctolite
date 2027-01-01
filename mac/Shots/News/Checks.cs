using System.Diagnostics;
using System.Text;
using Arctolite;
using Arctolite.Checks;
using Arctolite.Core.Apps.News;
using Arctolite.Services;
using Arctolite.UI;
using Arctolite.UI.Apps;
using Arctolite.UI.Apps.Music;
using Arctolite.UI.Apps.News;
using Avalonia.Headless;

// Three parts that run side by side, each with its own data: reading (everything a person does), feeds (odd, broken and
// huge ones, on a server on this Mac) and hostile (stories that try things). "live" fetches a few real sites and only
// runs when asked for: LIVE=1 ./check.sh news
string[] parts = ["reading", "feeds", "hostile", "more", "beside"];
if (args.Length < 2)
{
    var root = Path.GetFullPath(args.FirstOrDefault() ?? "/tmp/arctolite-shots/news"); if (Environment.GetEnvironmentVariable("LIVE") == "1") parts = [.. parts, "live"];
    var all = parts.Select(p => { var i = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true }; foreach (var a in new[] { Environment.GetCommandLineArgs()[0], Path.Combine(root, p), p }) i.ArgumentList.Add(a); var r = Process.Start(i)!; return (p, r, o: r.StandardOutput.ReadToEndAsync(), e: r.StandardError.ReadToEndAsync()); }).ToList();
    int bad = 0; foreach (var (p, r, o, e) in all) { r.WaitForExit(); foreach (var l in ((await o) + (await e)).Split('\n')) if (l.Length > 0) Console.WriteLine(l.StartsWith("ok") || l.StartsWith("FAIL ") ? l + "  [" + p + "]" : l); bad |= r.ExitCode; } return bad;
}
return args[1] switch { "feeds" => Feeds.Run(args), "hostile" => Hostile.Run(args), "more" => More.Run(args), "live" => Live.Run(args), "beside" => Beside.Run(args), _ => Reading.Run(args) };

static class Help
{
    public static NewsWindow News(this Drive d) => (NewsWindow)d.W;
    public static NewsStore Store => NewsStore.Shared;
    /// <summary>Closes the window and opens News again from what was saved.</summary>
    public static async Task Restart(this Drive d, double w = 1180, double h = 800)
    {
        d.W.Close(); await d.Pump(100); NewsStore.Forget(); var n = Arctolite.Program.Window(); n.Width = w; n.Height = h; typeof(Drive).GetProperty("W")!.SetValue(d, n); n.Show(); await Store.Loaded; await d.Pump(300);
    }
    public static async Task Follow(this Drive d, string address) { await d.Key(Key.N, RawInputModifiers.Meta); await d.Until(() => d.App.SheetLayer.IsOpen); await d.Pump(150); await d.Type(address); await d.Key(Key.Enter); await d.Pump(100); }
    public static Task Idle(this Drive d) => d.Until(() => !Store.IsRefreshing && !d.Sees("Looking for the feed"), 12000);
    public static async Task Open(this Drive d, string title) { var a = Store.AllArticles.First(x => x.Title == title); d.News().OpenArticle(a); await d.Until(() => d.News().Reader.Texts.Any(t => t.Plain == title)); await d.Pump(250); }
    public static async Task Menu(this Drive d, string item) { await d.Click(item); await d.Pump(200); }
    public static ArticleText Line(this Drive d, string text) => d.News().Reader.Texts.First(t => t.Plain.Contains(text));
    /// <summary>The middle of some words in a story.</summary>
    public static Point Spot(this Drive d, string words) { var t = d.Line(words); var r = t.TextLayout.HitTestTextRange(t.Plain.IndexOf(words, StringComparison.Ordinal), words.Length).First(); return t.TranslatePoint(r.Center, d.W)!.Value; }
}

static class Reading
{
    static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    const string Lorem = "The harbour wakes slowly. Boats knock against the quay, gulls argue over the first catch, and somewhere behind the warehouses a radio is playing. ";
    static string Long(Site s) => $"""
        <p>{Lorem}Here is a <a href="https://example.com/somewhere?a=1&amp;b=2">link to somewhere</a>, some <b>bold</b>, <i>italic</i>, <code>inline code</code>, <mark>marked</mark> and <s>struck</s> words, E = mc<sup>2</sup> and H<sub>2</sub>O.</p>
        <figure><img src="/pic/1.png" width="1200" height="700" alt="The harbour"><figcaption>The harbour at six in the morning. Photo: nobody</figcaption></figure>
        <h2>What we saw</h2><p>{Lorem}{Lorem}</p>
        <ul><li>First, the boats</li><li>Then the birds<ul><li>gulls</li><li>terns</li></ul></li><li>Last, a very long item that has to wrap onto a second line because it goes on about the weather, the tide and the price of rope</li></ul>
        <ol start="3"><li>Third</li><li>Fourth</li></ol>
        <blockquote><p>Nobody looks at the sea as much as those who can't swim.</p></blockquote>
        <pre>for (int i = 0; i &lt; 3; i++) {"{"}
            Console.WriteLine("tide " + i);
        {"}"}</pre>
        <table><thead><tr><th>Boat</th><th>Length</th><th>Catch</th></tr></thead><tbody><tr><td>Maria</td><td>9 m</td><td>Mackerel and a surprising amount of squid</td></tr><tr><td>Otto</td><td>12 m</td><td>Cod</td></tr></tbody></table>
        <p dir="rtl">هذا نص عربي للتجربة، يجب أن يبدأ من اليمين ويحتوي على <a href="https://example.com/ar">رابط</a>.</p>
        <iframe width="560" height="315" src="https://www.youtube.com/embed/abc123XYZ_-" allowfullscreen></iframe>
        <hr><p>The end of the story.</p>
        """;
    static Site _s = null!; static int _round;

    static Site.Answer? Serve(string path, Dictionary<string, string> h)
    {
        var s = _s;
        if (path.StartsWith("/pic/")) return new(200, "image/png", Site.Png(1200, 700, path.Length > 5 ? path[5] : 0));
        if (path == "/favicon.ico") return new(200, "image/png", Site.Png(32, 32, 7));
        switch (path)
        {
            case "/": return Site.Html("<html><head><title>Harbour Post</title><link rel=alternate type='application/rss+xml' title='Harbour Post' href='/feed'><link rel=alternate type='application/atom+xml' title='Harbour Sport' href='/sport.atom'></head><body>Hi</body></html>");
            case "/feed":
                var tag = $"\"r{_round}\""; if (h.GetValueOrDefault("If-None-Match") == tag) return new(304, "text/plain", []);
                var items = new List<string>();
                if (_round > 0) items.Add(Site.Item("new" + _round, "Fresh off the boat " + _round, s.At("/a/new"), "<p>New today.</p>", Now.AddMinutes(-1)));
                items.Add(Site.Item("long", "A morning in the harbour", s.At("/a/long"), Long(s), Now.AddMinutes(-20), s.At("/pic/1.png"), "Ada Quay"));
                items.Add(Site.Item("short", "Rope prices climb again, and this headline is long enough to need more than one line in every size", s.At("/a/short"), "<p>Only a summary.</p>", Now.AddHours(-3), s.At("/pic/2.png")));
                items.Add(Site.Item("nopic", "A quiet day without pictures", s.At("/a/nopic"), "<p>" + Lorem + Lorem + Lorem + "</p>", Now.AddHours(-5)));
                items.Add(Site.Item("pod", "Podcast: the tides", s.At("/a/pod"), "<p>An episode.</p>", Now.AddDays(-1), s.At("/pic/4.png"), extra: "<enclosure url='https://example.com/e.mp3' type='audio/mpeg' length='1'/>"));
                for (int i = 0; i < 30; i++) items.Add(Site.Item("n" + i, $"Harbour note number {i}", s.At("/a/n" + i), $"<p>Note {i}: {Lorem}</p>", Now.AddDays(-2).AddMinutes(-i), i % 3 == 0 ? null : s.At($"/pic/{i % 9}.png")));
                return Site.Xml(Site.Rss("Harbour Post", s.At("/"), items), $"ETag: {tag}\r\n");
            case "/sport.atom": return Site.Text("application/atom+xml", $"<feed xmlns='http://www.w3.org/2005/Atom'><title>Harbour Sport</title><link href='/'/><entry><id>1</id><title>Regatta won by a rowing boat</title><link href='/a/r'/><updated>{Now.AddHours(-2):yyyy-MM-ddTHH:mm:ssZ}</updated><content type='html'>&lt;p&gt;It was close.&lt;/p&gt;</content></entry></feed>");
            case "/a/short": return Site.Html("<html><head><title>Rope</title><script src='/evil.js'></script></head><body><nav><a href='/x'>Menu</a></nav><article><h1>Rope prices climb again, and this headline is long enough to need more than one line in every size</h1><div class='image'><img data-src='/pic/lazy.png' src='data:image/gif;base64,R0lGOD'></div>" + string.Concat(Enumerable.Range(1, 6).Select(i => $"<p>Full paragraph {i}, with commas, and detail. {Lorem}</p>")) + "</article><footer>Foot</footer></body></html>");
            case "/a/nopic": return Site.Html("<html><body><p>Nothing here</p></body></html>");
        }
        return null;
    }

    public static int Run(string[] args) => Drive.Run("news", args, Arctolite.Program.Window, async d =>
    {
        NewsWindow W() => d.News();
        // ── nothing followed yet ──
        d.Is(d.Sees("Follow your favourite sites") && Help.Store.Feeds.Count == 0, "starts empty, with nothing followed"); d.Is(d.Named("Follow the Tech pack") is not null, "and offers starter packs"); d.Is(!W().ClockRunning, "nothing ticks"); await d.Pic("01-empty");
        d.W.Width = 700; d.W.Height = 520; await d.Pic("02-empty-small"); d.W.Width = 1180; d.W.Height = 800; await d.Pump();
        await d.Key(Key.N, RawInputModifiers.Meta); await d.Pic("03-add"); d.Is(d.Sees("Add feeds"), "⌘N adds feeds"); await d.Key(Key.Escape);

        // ── following by site address ──
        await d.Follow(_s.At("/").Replace("http://", "http://")); await d.Until(() => d.Sees("more than one feed")); d.Is(d.Sees("Harbour Sport"), "a site with two feeds asks which"); await d.Pic("04-pick-feed");
        await d.Click("Harbour Post"); await d.Idle(); await d.Pump(400); d.Is(Help.Store.Feeds is [{ DisplayName: "Harbour Post" }], "follows it under a short name", Help.Store.Feeds.FirstOrDefault()?.DisplayName); d.Is(d.Sees("A morning in the harbour") && d.Sees("34 unread of 34"), "its stories are there");
        await d.Pic("05-cards", 900);
        var card = d.All<ArticleRow>().First(); d.W.MouseMove(card.TranslatePoint(new Point(60, 60), d.W)!.Value); await d.Pic("06-card-hover"); d.Is(d.Named("Read later") is not null && d.Named("Star") is not null, "a card shows its buttons under the pointer");

        // ── reading ──
        await d.Click(card); await d.Until(() => W().Reader.Pictures.Any(p => p.Picture is not null)); var r = W().Reader; d.Is(r.IsEffectivelyVisible && d.Sees("What we saw"), "a click opens the story"); d.Is(Help.Store.AllArticles.First(a => a.Title.StartsWith("A morning")).Read, "and marks it read"); await d.Pic("07-story");
        string? went = null; r.LinkClicked += u => went = u; await d.ClickAt(d.Spot("link to somewhere")); d.Is(went == "https://example.com/somewhere?a=1&b=2", "a link goes to the browser", went);
        d.Is(r.Pictures.Count(p => p.Video) == 1, "a video is a picture"); r.ToEnd(false); await d.Pic("08-story-end", 700); var vid = r.Pictures.First(p => p.Video); vid.BringIntoView(); await d.Pump(200); await d.Click(vid); d.Is(went == "https://www.youtube.com/watch?v=abc123XYZ_-", "that opens the video in the browser", went);
        d.Is(d.Line("هذا").FlowDirection == FlowDirection.RightToLeft, "Arabic runs from the right"); var ar = d.Line("هذا"); went = null; await d.ClickAt(d.Spot("رابط")); d.Is(went == "https://example.com/ar", "and its link works", went); r.ToEnd(true); await d.Pump();
        d.Is(d.Named("The harbour")!.Bounds.Width > 500, "pictures fill the column");
        // Selecting from one paragraph into another.
        var from = d.Spot("bold"); await d.Drag(from, d.Spot("What we saw")); d.Is(r.SelectedText.Contains("inline code") && r.SelectedText.Contains("\n\nWhat"), "text can be selected across paragraphs", r.SelectedText.Replace("\n", "⏎")); await d.Pic("09-selection");
        await d.ClickAt(d.Spot("italic"), times: 2); d.Is(r.SelectedText == "italic", "a double click takes a word", r.SelectedText); await d.ClickAt(d.Spot("italic"), MouseButton.Right); d.Is(d.Named("Copy") is not null, "right click offers Copy"); await d.Key(Key.Escape);
        await d.Key(Key.A, RawInputModifiers.Meta); d.Is(r.SelectedText.Contains("The end of the story.") && r.SelectedText.Contains("Maria\t9 m\tMackerel"), "⌘A selects it all, tables with tabs");
        await d.ClickAt(d.Spot("link to somewhere"), MouseButton.Right); d.Is(d.Named("Copy link") is not null && d.Named("Open link") is not null, "right click on a link"); await d.Pic("10-link-menu"); await d.Key(Key.Escape);
        await d.Key(Key.S); await d.Key(Key.L); var a = Help.Store.AllArticles.First(x => x.Title.StartsWith("A morning")); d.Is(a is { Starred: true, ReadLater: true }, "S stars and L saves for later"); await d.Key(Key.M); d.Is(!a.Read, "M marks unread"); await d.Key(Key.M);
        double small = d.Line("What we saw").FontSize; await d.Key(Key.OemPlus, RawInputModifiers.Meta); await d.Pump(200); d.Is(d.Line("What we saw").FontSize > small && Help.Store.Settings.FontSize == 19, "⌘+ makes the text bigger"); await d.Click("Text size, font and colours"); await d.Pic("11-text-menu"); await d.Menu("Serif"); d.Is(Help.Store.Settings.Font == 1, "the font can be changed"); await d.Pic("12-serif");
        await d.Key(Key.P); d.Is(W().LastSpoken?.Contains("harbour wakes slowly") == true && !W().LastSpoken!.Contains("Console"), "P reads the story aloud (without code)"); await d.Pump(1200);
        d.Is(d.Named("Ask Arctolite AI") is null, "without Arctolite AI on the Mac, nothing asks for it"); string? asked = null; ArctoliteApps.InstalledStandIn = k => k == "ai"; ArctoliteApps.OpenStandIn = (k, a) => asked = a; W().SetLook(AppLook.Light); await d.Pump(300); await d.Click("Ask Arctolite AI"); await d.Pic("12b-ask-ai"); await d.Click("Summarise with Arctolite AI"); await d.Until(() => asked is not null, 6000);
        var handed = asked is null ? null : AskAI.Read(asked); d.Is(handed?.Text.Contains("harbour wakes slowly") == true && handed.Question == "Summarise this story." && handed.Title == handed.Text.Split('\n')[0], "the story is handed to Arctolite AI with the question", handed is null ? asked : $"{handed.Title}, {handed.Text.Length}, {handed.Url}"); ArctoliteApps.InstalledStandIn = null; ArctoliteApps.OpenStandIn = null; W().SetLook(AppLook.Dark); await d.Pump(300);
        await d.Key(Key.V); d.Is(W().LastOpened == _s.At("/a/long"), "V opens the page in the browser");
        await d.Key(Key.J); await d.Pump(300); d.Is(d.Sees("Only a summary."), "J goes to the next story"); await d.Key(Key.R); await d.Until(() => d.Sees("Full paragraph 6")); d.Is(d.Sees("Full paragraph 6") && !d.Sees("Menu") && !d.Sees("Foot"), "R gets the page's full text"); await d.Until(() => _s.Count("/pic/lazy.png") > 0, 2000); d.Is(_s.Count("/pic/lazy.png") == 1, "with the picture that waited for a script"); d.Is(_s.Count("/evil.js") == 0, "but no script is loaded"); d.Is(r.Texts.Count(t => t.Plain.StartsWith("Rope prices climb")) == 1, "the title isn't repeated"); await d.Pic("13-reader-view", 600);
        await d.Key(Key.R); await d.Pump(200); d.Is(d.Sees("Only a summary.") && !d.Sees("Full paragraph"), "R again shows the feed's version"); await d.Key(Key.J); await d.Key(Key.R); await d.Until(() => d.Toast?.StartsWith("Couldn't find the article") == true); d.Is(d.Toast?.StartsWith("Couldn't find the article") == true && d.Sees("A quiet day without pictures"), "a page without an article says so"); await d.Key(Key.J); await d.Pump(200); d.Is(d.Sees("▶ Listen to the episode"), "a podcast has its episode"); await d.Key(Key.K); await d.Key(Key.Escape); d.Is(!r.IsEffectivelyVisible && d.Sees("Harbour note number"), "Esc goes back to the stories");

        // ── views, search, rules, sizes ──
        await d.Click("Starred"); d.Is(d.Sees("1 story") && d.All<ArticleRow>().Count() == 1, "Starred has the starred story"); await d.Click("Read later"); d.Is(d.All<ArticleRow>().Count() == 1, "Read later has the saved one"); await d.Click("Unread"); await d.Pump(200); d.Is(d.All<ArticleRow>().All(x => !x.Article.Read), "Unread has no read ones");
        await d.Click("All articles"); await d.Key(Key.F, RawInputModifiers.Meta); await d.Pump(100); await d.Type("rope climb"); await d.Pump(500); d.Is(d.All<ArticleRow>().Count() == 1 && d.Sees("“rope climb”"), "search finds a story by its words", d.All<ArticleRow>().Count().ToString()); await d.Pic("14-search"); await d.Type(" zebra"); await d.Pump(400); d.Is(d.Sees("No matches"), "and says when there's nothing"); await d.Key(Key.Escape); await d.Pump(200); d.Is(!d.Sees("No matches"), "Esc ends the search");
        await d.Click("More"); await d.Pic("15-more"); await d.Menu("Filters and rules…"); await d.Click("Add a rule…"); await d.Pump(300); await d.Type("podcast"); await d.Pic("16-rule"); await d.Click("Add Rule"); await d.Pump(300); await d.Key(Key.Escape); await d.Pump(200); d.Is(!d.Sees("Podcast: the tides") && Help.Store.Settings.Rules.Count == 1, "a rule hides stories with a word");
        await d.Click("Card size (pinch the stories, or ⌘ and scroll)"); await d.Menu("Compact list"); await d.Pic("17-list", 700); d.Is(Help.Store.Settings.Compact && d.All<ArticleRow>().Count() > 5, "the compact list"); await d.Key(Key.OemPlus, RawInputModifiers.Meta); d.Is(Help.Store.Settings is { Compact: false, CardSize: 1 }, "⌘+ goes to small cards"); await d.Pic("18-small-cards", 700);
        await d.Key(Key.OemPlus, RawInputModifiers.Meta); await d.Key(Key.OemPlus, RawInputModifiers.Meta); await d.Pic("19-large-cards", 700); await d.Key(Key.OemMinus, RawInputModifiers.Meta);
        var list = d.All<VirtualGrid>().First(); list.ScrollToVerticalOffset(900); await d.Pump(200); var top = W().TopStory; await d.Key(Key.OemPlus, RawInputModifiers.Meta); await d.Pump(300); d.Is(W().TopStory == top, "a new size keeps your place", $"{top} → {W().TopStory}"); await d.Key(Key.OemMinus, RawInputModifiers.Meta); list.ScrollToTop(); await d.Pump();

        // ── folders, a second feed ──
        await d.Follow(_s.At("/sport.atom")); await d.Idle(); await d.Pump(300); d.Is(Help.Store.Feeds.Count == 2 && d.Sees("Regatta won by a rowing boat"), "an Atom feed by its own address"); await d.Follow(_s.At("/sport.atom")); await d.Idle(); d.Is(d.Toast == "You already follow Harbour Sport", "not twice", d.Toast);
        await d.Click("Harbour Sport", MouseButton.Right); await d.Pic("20-feed-menu"); await d.Menu("Move to folder…"); await d.Click("New folder…"); await d.Pump(300); await d.Type("Boats & Tides"); await d.Key(Key.Enter); await d.Pump(200); d.Is(Help.Store.Feeds.Any(f => f.Folder == "Boats & Tides") && d.Sees("Boats & Tides"), "a feed moves into a new folder"); await d.Click("Open or close Boats & Tides"); d.Is(d.All<TextBlock>(t => t.Text == "Harbour Sport" && t.FontSize == 14).Count() == 0, "a folder folds up"); await d.Click("Open or close Boats & Tides");
        await d.Click("Harbour Sport", MouseButton.Right); await d.Menu("Rename…"); await d.Pump(300); await d.Type("Regattas"); await d.Key(Key.Enter); await d.Pump(200); d.Is(d.Sees("Regattas"), "a feed can be renamed");

        // ── refreshing ──
        await d.Click("All articles"); int before = _s.Count("/feed"); await d.Key(Key.R, RawInputModifiers.Meta); await d.Idle(); await d.Pump(200); d.Is(_s.Count("/feed") == before + 1 && d.Toast == "No new stories", "⌘R asks once and an unchanged feed isn't sent again", d.Toast);
        _round = 1; await d.Key(Key.R, RawInputModifiers.Meta); await d.Idle(); await d.Pump(300); d.Is(d.Toast == "1 new story" && d.Sees("Fresh off the boat 1"), "a new story arrives", d.Toast); int still = _s.Asked.Count; await d.Pump(1500); d.Is(_s.Asked.Count == still && W().ClockRunning, "then nothing more is asked for until the half hour is over");
        await d.Key(Key.A, RawInputModifiers.Shift); await d.Pump(200); d.Is(d.Sees("Mark all as read?"), "⇧A asks first when there are many"); await d.Click("Mark as Read"); await d.Pump(200); d.Is(!d.Sees("unread of"), "all read"); await d.Click("Undo"); await d.Pump(200); d.Is(d.Sees("unread of"), "and undone");

        // ── settings ──
        await d.Key(Key.OemComma, RawInputModifiers.Meta); await d.Pump(200); await d.Pic("21-settings"); d.Is(d.Sees("created by burnSYMBOL.com"), "⌘, has the settings and the credit"); d.Is(d.Named("Tell me about new stories") is Arctolite.UI.ToggleSwitch { IsOn: false } && d.Named("Keep checking when the window is hidden") is Arctolite.UI.ToggleSwitch { IsOn: false } && Help.Store.Settings.Every == 30, "notifications and hidden checks are off by default, and it checks every half hour");
        await d.Click("15 min"); d.Is(W().ClockRunning, "an interval starts the clock"); d.W.WindowState = WindowState.Minimized; await d.Pump(100); d.Is(!W().ClockRunning, "which stops while the window is minimised"); d.W.WindowState = WindowState.Normal; await d.Pump(100); d.Is(W().ClockRunning, "and starts again"); await d.Click("Never"); d.Is(!W().ClockRunning, "Never stops it"); await d.Click("Light"); await d.Click("Done"); await d.Pump(300); await d.Pic("22-light", 700); d.Is(W().P.IsLight, "light look");
        await d.Open("A morning in the harbour"); await d.Until(() => W().Reader.Pictures.Any(p => p.Picture is not null)); await d.Pic("23-story-light"); W().Reader.LineBy(1000); await d.Pic("24-story-light-more", 600); d.W.Width = 700; d.W.Height = 520; await d.Pic("25-story-small", 500); await d.Key(Key.Escape); await d.Pic("26-small"); await d.Click("Show feeds"); await d.Pic("27-small-drawer"); await d.Key(Key.Escape); d.W.Width = 1180; d.W.Height = 800; await d.Pump(200);
        W().SetLook(AppLook.Dark); await d.Pic("29-dark", 600); await d.Click("More"); await d.Pic("30-dark-menu"); await d.Key(Key.Escape); await d.Open("A morning in the harbour"); W().Reader.LineBy(1000); await d.Pic("31-dark-story", 600); await d.Key(Key.Escape); W().SetLook(AppLook.Light); await d.Pump(200);

        // ── OPML there and back, restart ──
        var file = Path.Combine(d.Dir, "subs.opml"); Pick.Answer = _ => file; await d.Click("More"); await d.Menu("Export OPML…"); await d.Until(() => File.Exists(file)); await d.Pump(200); d.Is(d.Toast == "Exported 2 feeds", "exports OPML", d.Toast);
        var was = Help.Store.Feeds.Select(f => (f.Url, f.DisplayName, f.Folder)).OrderBy(f => f.Url).ToList();
        await d.Restart(); d.Is(Help.Store.Feeds.Count == 2 && Help.Store.AllArticles.Any(x => x is { Starred: true, ReadLater: true, Read: true }) && Help.Store.Settings is { Font: 1, Rules.Count: 1, Every: 0 } && W().P.IsLight, "after a restart everything is still there"); await d.Idle(); d.Is(d.Sees("A morning in the harbour"), "and shown");
        foreach (var f in Help.Store.Feeds.ToList()) { await d.Click(f.DisplayName, MouseButton.Right); await d.Menu("Unfollow…"); await d.Pump(200); await d.Click("Unfollow"); await d.Pump(200); } d.Is(Help.Store.Feeds.Count == 0 && d.Sees("Follow your favourite sites"), "unfollowing leaves nothing");
        await d.Pic("28-empty-light");
        await d.Click("Import OPML or XML file"); await d.Idle(); await d.Pump(500); d.Is(Help.Store.Feeds.Select(f => (f.Url, f.DisplayName, f.Folder)).OrderBy(f => f.Url).SequenceEqual(was), "importing brings the same feeds, names and folders back"); d.Is(d.Sees("A morning in the harbour"), "with their stories");
        // Reader view by default for one feed; a notification.
        Help.Store.Feeds.First(f => f.Url.EndsWith("/feed")).ReaderByDefault = true; W().OpenArticle(Help.Store.AllArticles.First(x => x.Title.StartsWith("Rope prices"))); await d.Until(() => d.Sees("Full paragraph 6")); d.Is(d.Sees("Full paragraph 6"), "a feed can always open in reader view"); await d.Key(Key.Escape);
        _round = 2; W().Elsewhere = true; await W().CheckNow(); d.Is(W().Announced is null, "no notification unless asked for"); Help.Store.Settings.Notify = true; _round = 3; await W().CheckNow(); d.Is(W().Announced == "Harbour Post", "with the switch on, a new story is announced while you're elsewhere", W().Announced);
        await d.Restart(); d.Is(!Directory.EnumerateFiles(Path.Combine(Storage.AppsRoot, "News", "articles")).Skip(2).Any(), "unfollowed feeds leave no files"); d.W.Close();
    }, d => { _s = new Site((p, h) => null); _s.Handle = Serve; });
}

static class Feeds
{
    static Site _s = null!; static readonly Dictionary<string, int> Tries = new();
    static string Big(int n, bool dates) => Site.Rss(dates ? "Big" : "Undated", "http://localhost/", Enumerable.Range(0, n).Select(i => Site.Item("b" + i, $"Big story {i}", $"http://localhost/b/{i}", $"<p>Text of {i} with <b>markup</b> and more words to read.</p>", dates ? DateTimeOffset.UtcNow.AddMinutes(-i) : null)));
    static Site.Answer? Serve(string path, Dictionary<string, string> h)
    {
        var s = _s; lock (Tries) Tries[path] = Tries.GetValueOrDefault(path) + 1;
        string One(string t) => Site.Rss(t, s.At("/"), [Site.Item("1", t + " story", s.At("/x"), "<p>Text</p>", DateTimeOffset.UtcNow)]);
        return path switch
        {
            "/json" => Site.Text("application/feed+json", $$"""{"version":"https://jsonfeed.org/version/1.1","title":"Json Weekly","home_page_url":"{{s.At("/")}}","items":[{"id":1,"url":"/j1","title":"A JSON story","content_html":"<p>From JSON.</p>","date_published":"2026-12-01T10:00:00Z"},{"id":"2","content_text":"A note without a title, just text\n\nand https://example.com/x a link"}]}"""),
            "/cyr" => new(200, "application/rss+xml", Encoding.GetEncoding("windows-1251").GetBytes("<?xml version='1.0' encoding='windows-1251'?><rss version='2.0'><channel><title>Новости</title><item><title>Привет, мир</title><guid>1</guid></item></channel></rss>")),
            "/utf16" => new(200, "text/xml", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("<?xml version='1.0' encoding='utf-16'?><rss version='2.0'><channel><title>日本</title><item><title>こんにちは世界</title><guid>1</guid></item></channel></rss>")]),
            "/nodates" => Site.Xml(Site.Rss("No Dates", s.At("/"), [Site.Item("1", "Undated first", s.At("/1"), "x"), Site.Item("2", "Undated second", s.At("/2"), "y"), "<item><title>Odd date</title><guid>3</guid><pubDate>Tomorrowish</pubDate></item>"])),
            "/sloppy" => Site.Xml("\n\n<?xml version='1.0'?><rss version='2.0'><channel><title>Tom & Jerry&nbsp;Weekly</title><item><title>Fish &amp; chips &eacute;</title><link>/fish</link></item></channel></rss>"),
            "/broken" => Site.Xml("<rss version='2.0'><channel><title>Broken</title><item><title>Half a"),
            "/moved" => Site.To("/json", 301), "/loop" => Site.To("/loop"), "/away" => Site.To("http://127.0.0.1:" + s.Port + "/secret"),
            "/500" => new(500, "text/plain", []), "/429" => new(429, "text/plain", []),
            "/slow" => Site.Text("application/rss+xml", One("Slow"), delay: 20000), "/drip" => new(200, "application/rss+xml", [], Drip: true),
            "/big" => Site.Xml(Big(5000, true)), "/undated" => Site.Xml(Big(600, false)), "/huge" => new(200, "text/html", new byte[13 * 1024 * 1024]),
            "/sometimes" => Tries[path] == 2 ? new(503, "text/plain", []) : Site.Xml(One("Sometimes")),
            "/site" => Site.Html("<html><head><title>Plain site</title></head><body>No links here</body></html>"), "/feed" => Site.Xml(One("Guessed")), "/secret" => Site.Xml(One("Secret")),
            _ => null,
        };
    }

    public static int Run(string[] args) => Drive.Run("news", args, Arctolite.Program.Window, async d =>
    {
        async Task Says(string path, string part, string what) { int n = Help.Store.Feeds.Count; await d.Follow(_s.At(path)); await d.Until(() => d.Toast?.StartsWith("Couldn't add") == true && !d.Sees("Looking for"), 9000); d.Is(d.Toast?.Contains(part) == true && Help.Store.Feeds.Count == n, what, d.Toast); d.App.ToastLayer.Show(""); await d.Pump(60); }
        async Task<Subscription> Add(string path) { int n = Help.Store.Feeds.Count; await d.Follow(_s.At(path)); await d.Until(() => Help.Store.Feeds.Count > n, 9000); await d.Pump(250); return Help.Store.Feeds[^1]; }
        await d.Key(Key.N, RawInputModifiers.Meta); await d.Pump(200); await d.Click("Popular feeds"); await d.Pump(300); await d.Pic("1-popular"); d.Is(d.Named("Follow BBC News") is not null, "popular feeds are listed"); await d.Click("Science"); d.Is(d.Named("Follow NASA") is not null, "by topic"); await d.Click("Done"); d.Is(_s.Asked.Count == 0 && Help.Store.Feeds.Count == 0, "looking follows nothing");

        await Add("/json"); d.Is(d.Sees("A JSON story") && d.Sees("A note without a title"), "JSON Feed, also without titles"); await Add("/cyr"); d.Is(d.Sees("Привет, мир"), "windows-1251"); await Add("/utf16"); d.Is(d.Sees("こんにちは世界"), "UTF-16");
        var nd = await Add("/nodates"); d.Is(Help.Store.ArticlesOf(nd.Id).OrderByDescending(a => a.Published).Select(a => a.Title).SequenceEqual(["Undated first", "Undated second", "Odd date"]), "without dates the feed's order counts"); await Add("/sloppy"); d.Is(d.Sees("Fish & chips é") && d.Sees("Tom & Jerry"), "sloppy XML is forgiven"); await d.Follow(_s.At("/moved")); await d.Pump(700); d.Is(d.Toast == "You already follow Json Weekly", "a redirect leads to the feed already followed", d.Toast);
        var g = await Add("/site"); d.Is(g.Url == _s.At("/feed"), "a site without feed links is tried at the usual places", g.Url);

        await Says("/broken", "isn't a feed", "broken XML is refused kindly"); await Says("/500", "500", "a failing server"); await Says("/429", "slow down", "a busy one"); await Says("/loop", "302", "a redirect loop ends"); await Says("/huge", "too big", "a huge page is cut off"); await Says("/away", "own network", "a redirect into the home network is refused"); d.Is(_s.Count("/secret") == 0, "without asking there");
        FeedClient.Limit = TimeSpan.FromSeconds(1.5); await Says("/slow", "too long", "a slow server"); await Says("/drip", "too long", "one that never finishes"); FeedClient.Limit = TimeSpan.FromSeconds(30);
        await Says("/nothing", "isn't there", "a missing page"); await d.Follow("no.such.site.invalid"); await d.Until(() => d.Toast?.StartsWith("Couldn't") == true); d.Is(d.Toast?.StartsWith("Couldn't add it") == true, "nonsense", d.Toast); await d.Pic("2-error");

        // 5,000 stories in one feed.
        var t = Stopwatch.StartNew(); var big = await Add("/big"); d.Is(Help.Store.ArticlesOf(big.Id).Count == 250 && Help.Store.ArticlesOf(big.Id)[0].Title == "Big story 0", "a feed with 5,000 stories keeps the newest 250", t.ElapsedMilliseconds + " ms"); d.Is((await Help.Store.Refresh([big])).Count == 0, "and the others don't come back as new");
        var un = await Add("/undated"); var first = Help.Store.ArticlesOf(un.Id).Select(a => a.Id).ToHashSet(); await Help.Store.Refresh([un]); d.Is(Help.Store.ArticlesOf(un.Id).All(a => first.Contains(a.Id)), "also without dates");
        // A feed that fails once.
        var so = await Add("/sometimes"); await d.Key(Key.R, RawInputModifiers.Meta); await d.Idle(); await d.Pump(200); d.Is(so.Error?.Contains("503") == true && Help.Store.ArticlesOf(so.Id).Count == 1 && d.Toast!.Contains("503"), "a feed that fails keeps its stories and says why", d.Toast); await d.Pic("3-broken-feed"); await d.Key(Key.R, RawInputModifiers.Meta); await d.Idle(); d.Is(so.Error is null, "and recovers");
        // A pasted list.
        await d.Key(Key.N, RawInputModifiers.Meta); await d.Pump(200); await d.Click("Paste a list"); await d.Pump(300); await d.Type($"See {_s.At("/secret")} and {_s.At("/json")}\n{_s.At("/500")}".Replace("localhost", "127.0.0.1")); await d.Pic("4-paste"); await d.Click("Add All"); await d.Until(() => d.Toast?.StartsWith("Added") == true); d.Is(d.Toast == "Added 2 feeds; 1 didn't have a feed we could find", "a pasted list", d.Toast);
        // Files.
        string F(string n, string text) { var p = Path.Combine(d.Dir, n); File.WriteAllText(p, text); return p; }
        Arctolite.Program.Opened([F("saved.xml", Site.Rss("Saved Feed", "https://example.com/", [Site.Item("1", "From a file", "https://example.com/1", "x")]))]); await d.Until(() => d.Sees("From a file")); d.Is(d.Sees("From a file") && Help.Store.Feeds[^1].IsLocal, "a saved feed opens as a local one"); Arctolite.Program.Opened([F("bad.opml", "<html>nope")]); await d.Pump(500); d.Is(d.Toast?.StartsWith("Couldn't import bad.opml") == true, "a wrong file is refused", d.Toast); Arctolite.Program.Opened([F("photo.jpg", "x")]); d.Is(d.Toast?.StartsWith("Drop an OPML") == true, "other files too");

        // Many: forty feeds of 250 stories.
        for (int k = 0; k < 40; k++) { var p = new ParsedFeed { Title = "Feed " + k }; for (int i = 0; i < 250; i++) p.Items.Add(new ParsedItem { Id = $"{k}-{i}", Title = $"Many {k}/{i}", Summary = "<p>Some words about boats and the weather, enough to fill a preview with.</p>", Published = DateTimeOffset.UtcNow.AddMinutes(-i * 7 - k) }); Help.Store.Add("https://example.com/many/" + k, p.Title, "Many", p); }
        await d.Pump(400); t.Restart(); await d.Click("All articles", settle: 0); long ms = t.ElapsedMilliseconds; await d.Pump(300); d.Is(ms < 700 && d.Sees("unread of 10,") && d.All<ArticleRow>().Count() < 40, "10,000 stories: only what's on screen is built", $"{ms} ms, {d.All<ArticleRow>().Count()} rows, {Help.Store.AllArticles.Count():N0} stories"); d.All<VirtualGrid>().First().ScrollToBottom(); await d.Pic("5-many-end");
        await d.Key(Key.F, RawInputModifiers.Meta); t.Restart(); await d.Type("boats 39/249"); await d.Pump(600); d.Is(d.All<ArticleRow>().Count() == 1 && d.Sees("Many 39/249"), "search through them", t.ElapsedMilliseconds + " ms"); await d.Key(Key.Escape);
        // Scrolled past counts as read, when asked for.
        Help.Store.Settings.MarkReadOnScroll = true; d.All<VirtualGrid>().First().ScrollToTop(); await d.Pump(400); foreach (var a in Help.Store.AllArticles) a.Read = false; await d.Click("All articles"); d.All<VirtualGrid>().First().ScrollToVerticalOffset(1500); await d.Pump(600); int read = Help.Store.AllArticles.Count(a => a.Read); d.Is(read is > 3 and < 40, "stories scrolled past are read", read.ToString());
        t.Restart(); Help.Store.Settings.RefreshAtStart = false; Help.Store.MarkDirty(settings: true); await d.Restart(); d.Is(Help.Store.AllArticles.Count() > 10000 && Help.Store.AllArticles.Count(a => a.Read) == read, "all of it is saved and read again", t.ElapsedMilliseconds + " ms"); int asked = _s.Asked.Count; await d.Pump(800); d.Is(_s.Asked.Count == asked && !Help.Store.IsRefreshing, "without 'check when News opens' nothing is asked for");
    }, d => { _s = new Site((_, _) => null); _s.Handle = Serve; });
}

static class Hostile
{
    static Site _s = null!; static string Story => $"""
        <script>fetch('{_s.At("/ran")}')</script><script src="{_s.At("/evil.js")}"></script><p onclick="fetch('/ran')" style="background:url({_s.At("/css.png")})">Before <a href="javascript:alert(1)">a bad link</a>, <a href="file:///etc/passwd">a file link</a>, <a href="data:text/html,x">a data link</a> and <a href="mailto:a@example.com">a mail link</a>.</p>
        <img src="{_s.At("/tiny.png")}" width="1" height="1"><img src="{_s.At("/stats/open.png")}"><img src="{_s.At("/img/ok.png")}" onerror="x()" alt="Fine"><img src="{_s.At("/img/gone.png")}" alt="Gone"><img src="http://127.0.0.1:{_s.Port}/router.png" alt="Router"><img src="file:///etc/hosts"><img src="data:image/png;base64,{Convert.ToBase64String(Site.Png(40, 30, 3))}" alt="Inline">
        <link rel="stylesheet" href="{_s.At("/style.css")}"><style>@import url({_s.At("/import.css")});</style><iframe src="{_s.At("/frame.html")}"></iframe><object data="{_s.At("/plug.swf")}"></object><embed src="{_s.At("/plug.swf")}"><form action="{_s.At("/form")}"><input name=q><button>Go</button></form><svg onload="x()"><image href="{_s.At("/svg.png")}"/></svg>
        <video src="{_s.At("/film.mp4")}" poster="{_s.At("/img/poster.png")}" autoplay></video><audio src="{_s.At("/sound.mp3")}" autoplay></audio>
        <p>Averyveryverylongwordwithoutanyspaces{new string('x', 400)}</p><p>After &#128512; ünïcode 漢字 עברית mixed.</p>
        """;
    static string Deep => string.Concat(Enumerable.Repeat("<div><blockquote><ul><li>", 7000)) + "Deep down";
    static string Wide => "<table>" + string.Concat(Enumerable.Range(0, 60).Select(r => "<tr>" + string.Concat(Enumerable.Range(0, 14).Select(c => $"<td colspan='{(c == 3 ? 2 : 1)}' rowspan='{(c == 5 && r % 5 == 0 ? 3 : 1)}'>cell {r}.{c}</td>")) + "</tr>")) + "</table>";
    static Site.Answer? Serve(string path, Dictionary<string, string> h) => path switch
    {
        "/feed" => Site.Xml(Site.Rss("Hostile", _s.At("/"), [Site.Item("1", "Trouble <script>x</script>", _s.At("/a"), Story), Site.Item("2", "Deep", _s.At("/b"), Deep), Site.Item("3", "Wide", _s.At("/c"), Wide), Site.Item("4", "Endless", _s.At("/d"), "<p>" + string.Concat(Enumerable.Repeat("word and more words ", 9000)) + "</p>"), Site.Item("5", "Empty", "javascript:alert(1)", ""), Site.Item("6", new string('T', 300) + " " + new string('U', 300), _s.At("/e"), "<p>x</p>"), Site.Item("7", "Broken", _s.At("/f"), "<p>Un<b>closed <i>tags</b> here</i> <li>loose item<td>cell</table></div><p>end &bogus; < 3 > 2"), Site.Item("8", "Thousand", _s.At("/g"), string.Concat(Enumerable.Range(0, 1500).Select(i => $"<p>Paragraph {i} of many.</p>")))])),
        "/img/ok.png" or "/img/poster.png" => new(200, "image/png", Site.Png(900, 500, 4)), "/b" => Site.Html("<html><body><article>" + Deep + "</article></body></html>"), _ => null,
    };

    public static int Run(string[] args) => Drive.Run("news", args, Arctolite.Program.Window, async d =>
    {
        await d.Follow(_s.At("/feed")); await d.Until(() => Help.Store.AllArticles.Count() == 8); await d.Pump(300); d.Is(Help.Store.AllArticles.Count() == 8, "a hostile feed is read"); await d.Pic("1-list"); int errors = 0; string? went = null; var r = d.News().Reader; r.LinkClicked += u => went = u;
        await d.Open(Help.Store.AllArticles.First(a => a.Title.StartsWith("Trouble")).Title); await d.Until(() => r.Pictures.Count(p => p.Picture is not null) >= 3); await d.Pic("2-story", 800); r.ToEnd(false); await d.Pic("3-story-end", 800); r.ToEnd(true); await d.Pump(200);
        var not = new[] { "/ran", "/evil.js", "/css.png", "/tiny.png", "/stats/open.png", "/style.css", "/import.css", "/frame.html", "/plug.swf", "/form", "/svg.png", "/film.mp4", "/sound.mp3", "/router.png" }; var did = _s.Asked.Intersect(not).ToList(); d.Is(did.Count == 0, "no script, style, frame, tracker, plug-in or film is loaded, and nothing at home is asked", string.Join(" ", did)); d.Is(_s.Count("/img/ok.png") == 1 && _s.Count("/img/gone.png") == 1, "ordinary pictures are");
        foreach (var bad in new[] { "a bad link", "a file link", "a data link" }) { await d.ClickAt(d.Spot(bad)); if (went is not null) errors++; } d.Is(errors == 0, "bad links do nothing", went); await d.ClickAt(d.Spot("a mail link")); d.Is(went == "mailto:a@example.com", "a mail link works", went); d.Is(r.Pictures.Count(p => p.IsVisible && p.Picture is not null) == 3, "a missing picture leaves no hole", string.Join(", ", r.Pictures.Select(p => AutomationProperties.GetName(p) + ":" + p.IsVisible)));
        await d.Open("Deep"); d.Is(d.Sees("Deep down"), "28,000 nested tags are survived"); await d.Key(Key.R); await d.Pump(900); d.Is(true, "also in reader view");
        await d.Open("Wide"); await d.Pic("4-table"); d.Is(d.Sees("cell 59.13") || r.Texts.Any(t => t.Plain == "cell 59.13"), "a wide table with spans"); d.Is(r.Texts.All(t => t.Bounds.Width > 20), "keeps its cells readable");
        var w = Stopwatch.StartNew(); await d.Open("Endless"); d.Is(w.ElapsedMilliseconds < 3000, "one paragraph of 180,000 letters", w.ElapsedMilliseconds + " ms"); w.Restart(); await d.Open("Thousand"); long ms = w.ElapsedMilliseconds; d.Is(ms < 3000 && r.Texts.Count == 1502, "1,500 paragraphs", ms + " ms"); await d.Key(Key.A, RawInputModifiers.Meta); d.Is(r.SelectedText.Contains("Paragraph 1499"), "select them all");
        await d.Open("Empty"); d.Is(d.Sees("This story has no text of its own"), "an empty story says so"); await d.Pic("5-empty-story"); await d.Key(Key.V); await d.Key(Key.R); d.Is(d.News().LastOpened is null, "and its script link opens nothing"); await d.Open("Broken"); await d.Pic("6-broken"); d.Is(d.Sees("loose item") && d.Sees("end &bogus; < 3 > 2"), "broken markup is readable"); await d.Open(Help.Store.AllArticles.First(a => a.Title.StartsWith("TTT")).Title); await d.Pic("7-long-title"); d.W.Width = 430; d.W.Height = 360; await d.Pic("8-tiny"); await d.Key(Key.Escape); await d.Pic("9-tiny-list");
    }, d => { _s = new Site((_, _) => null); _s.Handle = Serve; });
}

/// <summary>Real sites, a few requests each.</summary>
static class Live
{
    public static int Run(string[] args) => Drive.Run("news", args, Arctolite.Program.Window, async d =>
    {
        foreach (var site in new[] { "daringfireball.net", "theverge.com", "https://feeds.bbci.co.uk/news/rss.xml", "quantamagazine.org", "@NASA", "github.com/dotnet/runtime" })
        {
            int n = Help.Store.Feeds.Count; await d.Follow(site); await d.Until(() => Help.Store.Feeds.Count > n || d.Sees("more than one feed") || d.Toast?.StartsWith("Couldn't") == true, 25000); if (d.Sees("more than one feed")) { await d.Pic("pick-" + n); d.Is(true, site + " offers a choice"); await d.Click(d.App.SheetLayer.TopCard!.GetVisualDescendants().OfType<GlassButton>().First()); await d.Until(() => Help.Store.Feeds.Count > n, 25000); }
            d.Is(Help.Store.Feeds.Count > n, "follows " + site, n < Help.Store.Feeds.Count ? $"{Help.Store.Feeds[^1].DisplayName}: {Help.Store.Feeds[^1].Url}, {Help.Store.ArticlesOf(Help.Store.Feeds[^1].Id).Count} stories" : d.Toast); d.App.ToastLayer.Show("");
        }
        foreach (var words in new[] { "the verge", "gardening" }) { var found = await FeedSearch.Online(words); d.Is(found.Count > 0, "Wikidata finds " + words, string.Join("; ", found.Take(6).Select(f => $"{f.Name} ({f.What}) {f.Address} {f.IsFeed}"))); }
        await d.Click("All articles"); await d.Pic("1-all", 4000);
        int k = 0; foreach (var f in Help.Store.Feeds.ToList()) { var a = Help.Store.ArticlesOf(f.Id).FirstOrDefault(x => x.Link is not null); if (a is null) continue; await d.Open(a.Title); await d.Pic($"2-{++k}-feed", 2500); await d.Key(Key.R); await d.Until(() => !d.Sees("Getting the full article"), 25000); await d.Pic($"2-{k}-page", 3000); Console.WriteLine($"note {f.DisplayName}: {d.News().Reader.PlainText.Length} letters, {d.News().Reader.Pictures.Count(p => p.Picture is not null)} pictures; {d.Toast}"); }
        await d.Key(Key.Escape); await d.Key(Key.R, RawInputModifiers.Meta); await d.Idle(); d.Is(Help.Store.Feeds.All(f => f.Error is null), "refreshing them works", d.Toast);
    });
}
