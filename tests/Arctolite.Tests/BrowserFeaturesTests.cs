using System.Globalization;
using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;
using Microsoft.Data.Sqlite;

namespace Arctolite.Tests;

public class BrowserOmniboxTests
{
    static readonly DateTime Now = new(2026, 12, 8, 12, 0, 0);

    [Theory]
    [InlineData("example.com", true)]
    [InlineData("https://x.y/z", true)]
    [InlineData("localhost:3000", true)]
    [InlineData("192.168.1.1", true)]
    [InlineData("weather tomorrow", false)]
    [InlineData("3.14", false)]
    [InlineData("hello", false)]
    [InlineData("about:blank", true)]
    public void LooksLikeUrl(string text, bool url) => Assert.Equal(url, Omnibox.LooksLikeUrl(text));

    [Fact]
    public void Resolve_AddressesKeywordsAndSearch()
    {
        Assert.Equal("https://example.com", Omnibox.Resolve("example.com", SearchEngine.Google));
        Assert.Equal("http://localhost:3000", Omnibox.Resolve("localhost:3000", SearchEngine.Google));
        Assert.Equal("https://duckduckgo.com/?q=red%20pandas", Omnibox.Resolve("red pandas", SearchEngine.DuckDuckGo));
        Assert.Equal("https://www.youtube.com/results?search_query=cats%20piano", Omnibox.Resolve("yt cats piano", SearchEngine.Google));
        // A keyword alone is just a search for that word.
        Assert.StartsWith("https://www.google.com/search?q=yt", Omnibox.Resolve("yt", SearchEngine.Google));
    }

    [Fact]
    public void Rank_SitePrefixBeatsTitleWord_AndEveryWordMustMatch()
    {
        var c = new[]
        {
            new OmniCandidate("Some blog about github tricks", "https://blog.example.com/gh", 30, Now.AddDays(-1), false),
            new OmniCandidate("GitHub", "https://github.com/", 3, Now.AddDays(-2), false),
            new OmniCandidate("Unrelated", "https://news.example.org/", 50, Now, false),
        };
        var r = Omnibox.Rank("git", c, Now);
        Assert.Equal("https://github.com/", r[0].Url);
        Assert.DoesNotContain(r, m => m.Url.Contains("news"));
        Assert.Empty(Omnibox.Rank("git zebra", c, Now));
    }

    [Fact]
    public void Rank_FrecencyBookmarksAndOpenTabs()
    {
        var c = new[]
        {
            new OmniCandidate("Docs A", "https://docs.a.com/", 1, Now.AddDays(-200), false),
            new OmniCandidate("Docs B", "https://docs.b.com/", 40, Now.AddHours(-2), false),
        };
        Assert.Equal("https://docs.b.com/", Omnibox.Rank("docs", c, Now)[0].Url);
        var withTab = c.Append(new OmniCandidate("Docs A", "https://docs.a.com/", 0, default, false, TabKey: "t1")).ToList();
        var r = Omnibox.Rank("docs", withTab, Now);
        Assert.Contains(r, m => m.Kind == OmniKind.OpenTab && m.TabKey == "t1");
        var bm = Omnibox.Rank("docs a", new[] { new OmniCandidate("Docs A", "https://docs.a.com/", 1, Now, true) }, Now);
        Assert.Equal(OmniKind.Bookmark, bm[0].Kind);
    }

    [Fact]
    public void InlineCompletion_HostThenFullAddress()
    {
        var top = new OmniMatch(OmniKind.History, "GitHub", "https://github.com/arctolite/app", 5);
        Assert.Equal("github.com/", Omnibox.InlineCompletion("git", top));
        Assert.Equal("github.com/arctolite/app", Omnibox.InlineCompletion("github.com/a", top));
        Assert.Equal("www.github.com/", Omnibox.InlineCompletion("www.git", top));
        Assert.Null(Omnibox.InlineCompletion("git", top, deleting: true));
        Assert.Null(Omnibox.InlineCompletion("hub", top));
        Assert.Null(Omnibox.InlineCompletion("git hub", top));
        Assert.Null(Omnibox.InlineCompletion("git", top with { Kind = OmniKind.Search }));
    }

    [Fact]
    public void ParseSuggestions_OpenSearchAndBing()
    {
        Assert.Equal(new[] { "weather", "weather radar" }, Omnibox.ParseSuggestions("[\"weath\",[\"weather\",\"weather radar\"],[],{}]"));
        Assert.Equal(new[] { "weather", "weathertech" }, Omnibox.ParseSuggestions("{\"AS\":{\"Query\":\"w\",\"Results\":[{\"Type\":\"AS\",\"Suggests\":[{\"Txt\":\"weather\"},{\"Txt\":\"weathertech\"}]}]}}"));
        Assert.Empty(Omnibox.ParseSuggestions("not json"));
        Assert.Empty(Omnibox.ParseSuggestions("{}"));
    }

    [Fact]
    public void PasteAndGo()
    {
        Assert.Equal("https://example.com/a", Omnibox.PasteAndGo("  https://example.com/a \r\n", SearchEngine.Google));
        Assert.Null(Omnibox.PasteAndGo("   ", SearchEngine.Google));
        Assert.StartsWith("https://www.bing.com/search?q=", Omnibox.PasteAndGo("two\nlines", SearchEngine.Bing));
    }
}

public class BrowserBookmarkImportTests
{
    const string ChromeJson = """
    {
      "checksum": "x", "version": 1,
      "roots": {
        "bookmark_bar": { "type": "folder", "name": "Bookmarks bar", "children": [
          { "type": "url", "name": "Example", "url": "https://example.com/", "date_added": "13300000000000000" },
          { "type": "folder", "name": "News", "children": [ { "type": "url", "name": "BBC", "url": "https://bbc.co.uk/" } ] },
          { "type": "url", "name": "Bad", "url": "javascript:alert(1)" }
        ]},
        "other": { "type": "folder", "name": "Other bookmarks", "children": [ { "type": "url", "name": "", "url": "https://other.example/" } ] },
        "synced": { "type": "folder", "name": "Mobile bookmarks", "children": [] }
      }
    }
    """;

    [Fact]
    public void ChromeJson_FoldersAndBar()
    {
        var list = BookmarkImport.ParseChromeJson(ChromeJson);
        Assert.Equal(3, list.Count);
        Assert.Contains(list, b => b.Url == "https://example.com/" && b.Folder == "" && b.Added.Year == 2022);
        Assert.Contains(list, b => b.Url == "https://bbc.co.uk/" && b.Folder == "News");
        Assert.Contains(list, b => b.Url == "https://other.example/" && b.Folder == "Other bookmarks" && b.Title == "https://other.example/");
    }

    const string FirefoxHtml = """
    <!DOCTYPE NETSCAPE-Bookmark-file-1>
    <META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=UTF-8">
    <TITLE>Bookmarks</TITLE>
    <H1>Bookmarks Menu</H1>
    <DL><p>
        <DT><A HREF="https://menu.example/" ADD_DATE="1700000000">Menu &amp; item</A>
        <DT><H3 ADD_DATE="1" PERSONAL_TOOLBAR_FOLDER="true">Bookmarks Toolbar</H3>
        <DL><p>
            <DT><A HREF="https://toolbar.example/">On the bar</A>
            <DT><H3>Work</H3>
            <DL><p>
                <DT><A HREF="https://work.example/a?x=1&amp;y=2" ICON="data:image/png;base64,AAA">Work <b>A</b></A>
            </DL><p>
        </DL><p>
        <DT><H3>Recipes</H3>
        <DL><p>
            <DT><A HREF="https://food.example/">Pasta</A>
            <DT><A HREF="place:sort=8">Smart folder</A>
        </DL><p>
    </DL>
    """;

    [Fact]
    public void NetscapeHtml_FirefoxExport()
    {
        var list = BookmarkImport.ParseNetscapeHtml(FirefoxHtml);
        Assert.Equal(4, list.Count);
        Assert.Contains(list, b => b.Url == "https://menu.example/" && b.Title == "Menu & item" && b.Folder == "" && b.Added.Year == 2023);
        Assert.Contains(list, b => b.Url == "https://toolbar.example/" && b.Folder == "");
        Assert.Contains(list, b => b.Url == "https://work.example/a?x=1&y=2" && b.Folder == "Work" && b.Title == "Work A");
        Assert.Contains(list, b => b.Url == "https://food.example/" && b.Folder == "Recipes");
    }

    [Fact]
    public void NetscapeHtml_RoundTrip()
    {
        var items = new List<ImportedBookmark>
        {
            new("Fav <1>", "https://a.example/?q=1&r=2", "", new DateTime(2025, 1, 2, 3, 4, 5)),
            new("Deep", "https://b.example/", "Work / Projects", default),
            new("Top folder", "https://c.example/", "Work", default),
        };
        var html = BookmarkImport.ExportNetscapeHtml(items);
        Assert.Contains("PERSONAL_TOOLBAR_FOLDER", html);
        var back = BookmarkImport.ParseNetscapeHtml(html);
        Assert.Equal(3, back.Count);
        Assert.Contains(back, b => b.Title == "Fav <1>" && b.Url == "https://a.example/?q=1&r=2" && b.Folder == "" && b.Added == new DateTime(2025, 1, 2, 3, 4, 5));
        Assert.Contains(back, b => b.Url == "https://b.example/" && b.Folder == "Work / Projects");
        Assert.Contains(back, b => b.Url == "https://c.example/" && b.Folder == "Work");
    }

    [Fact]
    public void NewOnes_SkipsDuplicatesAndCanNest()
    {
        var have = new[] { new ImportedBookmark("A", "https://a/", "", default) };
        var incoming = new[] { new ImportedBookmark("A", "https://a/", "", default), new ImportedBookmark("B", "https://b/", "X", default) };
        Assert.Single(BookmarkImport.NewOnes(have, incoming));
        var nested = BookmarkImport.NewOnes(have, incoming, "Imported from Chrome");
        Assert.Equal(2, nested.Count);
        Assert.Contains(nested, b => b.Folder == "Imported from Chrome / X");
    }

    [Fact]
    public void FirefoxPlaces_BookmarksAndHistory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ffplaces-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var db = Path.Combine(dir, "places.sqlite");
        try
        {
            using (var c = new SqliteConnection($"Data Source={db};Pooling=False"))
            {
                c.Open();
                var cmd = c.CreateCommand();
                long micro = new DateTimeOffset(2024, 5, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1000;
                cmd.CommandText = $"""
                    CREATE TABLE moz_places (id INTEGER PRIMARY KEY, url TEXT, title TEXT, visit_count INTEGER, hidden INTEGER DEFAULT 0, last_visit_date INTEGER);
                    CREATE TABLE moz_bookmarks (id INTEGER PRIMARY KEY, type INTEGER, fk INTEGER, parent INTEGER, position INTEGER, title TEXT, dateAdded INTEGER, guid TEXT);
                    INSERT INTO moz_places VALUES (1,'https://toolbar.example/','Toolbar page',5,0,{micro}), (2,'https://deep.example/','Deep',1,0,{micro - 1000}), (3,'place:x','q',0,0,0), (4,'https://tagged.example/','T',0,0,0);
                    INSERT INTO moz_bookmarks VALUES (1,2,NULL,0,0,'','0','root________'), (2,2,NULL,1,0,'toolbar',0,'toolbar_____'), (3,2,NULL,1,1,'menu',0,'menu________'),
                      (4,2,NULL,1,2,'tags',0,'tags________'), (5,2,NULL,3,0,'Work',0,'abc'), (10,1,1,2,0,'On bar',{micro},'b1'), (11,1,2,5,0,'In work',{micro},'b2'), (12,1,4,4,0,'tagged',{micro},'b3');
                    """;
                cmd.ExecuteNonQuery();
            }
            var bm = BookmarkImport.ReadFirefoxBookmarks(db);
            Assert.Equal(2, bm.Count);
            Assert.Contains(bm, b => b.Url == "https://toolbar.example/" && b.Folder == "" && b.Title == "On bar" && b.Added.Year == 2024);
            Assert.Contains(bm, b => b.Url == "https://deep.example/" && b.Folder == "Bookmarks menu / Work");
            var hist = BookmarkImport.ReadFirefoxHistory(db);
            Assert.Equal(2, hist.Count);
            Assert.Equal("https://toolbar.example/", hist[0].Url);
            Assert.Equal(5, hist[0].Visits);
        }
        finally { SqliteConnection.ClearAllPools(); try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ChromeHistory_AndProfiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "chromeprof-" + Guid.NewGuid().ToString("N"));
        var local = Path.Combine(root, "Local");
        var roaming = Path.Combine(root, "Roaming");
        var userData = Path.Combine(local, "Google", "Chrome", "User Data");
        var def = Path.Combine(userData, "Default");
        Directory.CreateDirectory(def);
        Directory.CreateDirectory(Path.Combine(userData, "Profile 2"));
        File.WriteAllText(Path.Combine(userData, "Local State"), "{\"profile\":{\"info_cache\":{\"Default\":{\"name\":\"Me\"},\"Profile 2\":{\"name\":\"Work\"}}}}");
        File.WriteAllText(Path.Combine(def, "Bookmarks"), ChromeJson);
        File.WriteAllText(Path.Combine(userData, "Profile 2", "Bookmarks"), ChromeJson);
        var ff = Path.Combine(roaming, "Mozilla", "Firefox", "Profiles", "abcd.default-release");
        Directory.CreateDirectory(ff);
        File.WriteAllText(Path.Combine(ff, "places.sqlite"), "");
        var hist = Path.Combine(def, "History");
        try
        {
            using (var c = new SqliteConnection($"Data Source={hist};Pooling=False"))
            {
                c.Open();
                var cmd = c.CreateCommand();
                cmd.CommandText = "CREATE TABLE urls (id INTEGER PRIMARY KEY, url TEXT, title TEXT, visit_count INTEGER, typed_count INTEGER, last_visit_time INTEGER, hidden INTEGER);" +
                                  "INSERT INTO urls VALUES (1,'https://a.example/','A',7,1,13300000000000000,0),(2,'https://b.example/','B',1,0,13200000000000000,0),(3,'chrome://settings','S',1,0,13300000000000001,0);";
                cmd.ExecuteNonQuery();
            }
            var h = BookmarkImport.ReadChromeHistory(hist);
            Assert.Equal(new[] { "https://a.example/", "https://b.example/" }, h.Select(x => x.Url));
            Assert.Equal(7, h[0].Visits);

            var profiles = BookmarkImport.FindProfiles(local, roaming);
            Assert.Contains(profiles, p => p.Browser == "Google Chrome" && p.Profile == "Me" && p.HistoryFile is not null);
            Assert.Contains(profiles, p => p.Browser == "Google Chrome" && p.Profile == "Work" && p.HistoryFile is null);
            Assert.Contains(profiles, p => p.Browser == "Firefox" && p.Profile == "default-release" && p.Firefox);
        }
        finally { SqliteConnection.ClearAllPools(); try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void ChromeTime()
    {
        Assert.Equal(default, BookmarkImport.FromChromeTime(0));
        Assert.Equal(2022, BookmarkImport.FromChromeTime(13300000000000000).Year);
        Assert.Equal(default, BookmarkImport.FromChromeTime(long.MaxValue));
    }
}

public class BrowserSitePermissionTests
{
    [Fact]
    public void Origin_Normalised()
    {
        Assert.Equal("https://meet.example.com", SitePermissions.Origin("HTTPS://Meet.Example.com:443/room?x"));
        Assert.Equal("http://localhost:8080", SitePermissions.Origin("http://localhost:8080/"));
        Assert.Equal("", SitePermissions.Origin("file:///c:/x.html"));
    }

    [Fact]
    public void Decide_SiteThenDefaultThenBuiltIn()
    {
        var rules = new List<SitePermissionRule>();
        Assert.Equal(PermissionState.Ask, SitePermissions.Decide(rules, "https://a.com", "camera"));
        Assert.Equal(PermissionState.Allow, SitePermissions.Decide(rules, "https://a.com", "autoplay"));
        SitePermissions.Set(rules, "*", "notifications", PermissionState.Block);
        Assert.Equal(PermissionState.Block, SitePermissions.Decide(rules, "https://a.com", "notifications"));
        SitePermissions.Set(rules, "https://a.com", "notifications", PermissionState.Allow);
        Assert.Equal(PermissionState.Allow, SitePermissions.Decide(rules, "https://a.com", "notifications"));
        Assert.Equal(PermissionState.Block, SitePermissions.Decide(rules, "https://b.com", "notifications"));
        // Ask forgets the site's rule.
        SitePermissions.Set(rules, "https://a.com", "notifications", PermissionState.Ask);
        Assert.Single(rules);
    }

    [Fact]
    public void Decide_PrivateMicGateAndInsecure()
    {
        var rules = new List<SitePermissionRule>();
        SitePermissions.Set(rules, "https://a.com", "camera", PermissionState.Allow);
        SitePermissions.Set(rules, "https://a.com", "location", PermissionState.Block);
        Assert.Equal(PermissionState.Ask, SitePermissions.Decide(rules, "https://a.com", "camera", isPrivate: true));
        Assert.Equal(PermissionState.Block, SitePermissions.Decide(rules, "https://a.com", "location", isPrivate: true));
        SitePermissions.Set(rules, "https://a.com", "microphone", PermissionState.Allow);
        Assert.Equal(PermissionState.Block, SitePermissions.Decide(rules, "https://a.com", "microphone", microphoneAllowed: false));
        Assert.Equal(PermissionState.Block, SitePermissions.Decide(rules, "http://plain.example", "camera"));
        Assert.Equal(PermissionState.Ask, SitePermissions.Decide(rules, "http://localhost:3000", "camera"));
    }

    [Fact]
    public void Engine_KindsMapAndSanitize()
    {
        Assert.Equal("location", SitePermissions.FromEngine("Geolocation"));
        Assert.Null(SitePermissions.FromEngine("UnknownPermission"));
        var clean = SitePermissions.Sanitize(new()
        {
            new() { Origin = "https://a.com", Kind = "camera", State = PermissionState.Allow },
            new() { Origin = "https://a.com", Kind = "camera", State = PermissionState.Block },
            new() { Origin = "nonsense", Kind = "camera", State = PermissionState.Allow },
            new() { Origin = "https://a.com", Kind = "teleport", State = PermissionState.Allow },
            new() { Origin = "https://a.com", Kind = "location", State = PermissionState.Ask },
            new() { Origin = "*", Kind = "notifications", State = PermissionState.Block },
        });
        Assert.Equal(2, clean.Count);
        Assert.Equal(PermissionState.Block, clean.Single(r => r.Kind == "camera").State);
        Assert.Contains("wants to use your camera", SitePermissions.Question("https://www.a.com", "camera"));
    }
}

public class BrowserZoomHistorySessionTests
{
    [Fact]
    public void Zoom_StepsAndPerSite()
    {
        Assert.Equal(1.1, SiteZoom.Next(1.0, up: true));
        Assert.Equal(0.9, SiteZoom.Next(1.0, up: false));
        Assert.Equal(1.25, SiteZoom.Next(1.12, up: true));
        Assert.Equal(5.0, SiteZoom.Next(5.0, up: true));
        Assert.Equal(0.25, SiteZoom.Next(0.25, up: false));
        var sites = new Dictionary<string, double>();
        Assert.True(SiteZoom.Remember(sites, "https://www.Example.com/a", 1.5));
        Assert.Equal(1.5, SiteZoom.For(sites, "https://example.com/other"));
        Assert.Equal(1.0, SiteZoom.For(sites, "https://else.com/"));
        Assert.Equal(1.25, SiteZoom.For(sites, "https://else.com/", 1.25));
        SiteZoom.Remember(sites, "https://example.com/", 1.0);
        Assert.Empty(sites);
        Assert.False(SiteZoom.Remember(sites, "about:blank", 2));
        Assert.Single(SiteZoom.Sanitize(new() { ["a.com"] = 99, ["b.com"] = 1.0, [""] = 2, ["c.com"] = double.NaN }));
    }

    [Fact]
    public void History_RangesGroupingSearch()
    {
        var now = new DateTime(2026, 12, 8, 12, 0, 0);
        var items = new List<(string t, string u, DateTime w)>
        {
            ("A", "https://a/", now.AddMinutes(-10)),
            ("B", "https://b/", now.AddHours(-5)),
            ("C", "https://c/", now.AddDays(-1)),
            ("D", "https://d/", now.AddDays(-10)),
            ("E", "https://e/", now.AddDays(-400)),
        };
        Assert.Equal(1, BrowsingHistory.CountIn(items, x => x.w, ClearRange.LastHour, now));
        Assert.Equal(3, BrowsingHistory.CountIn(items, x => x.w, ClearRange.Last24Hours, now));
        Assert.Equal(5, BrowsingHistory.CountIn(items, x => x.w, ClearRange.AllTime, now));
        var groups = BrowsingHistory.GroupByDay(items, x => x.w, now, CultureInfo.InvariantCulture);
        Assert.Equal("Today", groups[0].label);
        Assert.Equal(2, groups[0].items.Count);
        Assert.Equal("Yesterday", groups[1].label);
        Assert.Contains("2025", groups[^1].label);
        Assert.True(BrowsingHistory.Matches("Red Pandas", "https://zoo/", "red zoo"));
        Assert.False(BrowsingHistory.Matches("Red Pandas", "https://zoo/", "blue"));
        var list = items.ToList();
        Assert.Equal(4, BrowsingHistory.RemoveIn(list, x => x.w, ClearRange.Last4Weeks, now));
        Assert.Single(list);
        var tally = BrowsingHistory.Tally(new[] { ("x", "https://a/", now.AddDays(-1)), ("Newest", "https://a/", now) }, x => x.Item2, x => x.Item1, x => x.Item3);
        Assert.Equal((2, now, "Newest"), tally["https://a/"]);
    }

    [Fact]
    public void Startup_AndCrashRestore()
    {
        Assert.True(BrowserSession.Startup(BrowserStartup.Continue, new List<string>(), "https://h/").restore);
        Assert.Equal(new[] { "https://h/" }, BrowserSession.Startup(BrowserStartup.HomePage, new List<string>(), "https://h/").open);
        Assert.Equal(new[] { "https://p/" }, BrowserSession.Startup(BrowserStartup.Pages, new List<string> { "https://p/", "javascript:x" }, "https://h/").open);
        var nt = BrowserSession.Startup(BrowserStartup.NewTab, new List<string>(), "https://h/");
        Assert.False(nt.restore);
        Assert.Empty(nt.open);
        Assert.True(BrowserSession.OfferCrashRestore(lastSessionOpen: true, restoredAnyway: false, savedTabs: 3));
        Assert.False(BrowserSession.OfferCrashRestore(true, true, 3));
        Assert.False(BrowserSession.OfferCrashRestore(false, false, 3));
        Assert.False(BrowserSession.OfferCrashRestore(true, false, 0));
    }

    [Fact]
    public void Startup_MigratedFromRestoreTabs()
    {
        var s = new AppSettings();
        s.Browser.RestoreTabs = false;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(BrowserStartup.NewTab, s.Browser.Startup);
        Assert.True(s.Browser.StartupMigrated);
        s.Browser.Startup = BrowserStartup.Continue;
        SettingsSanitizer.Sanitize(s);
        Assert.True(s.Browser.RestoreTabs);
        Assert.False(s.Browser.SavePasswords);
        Assert.True(s.Browser.AutofillForms);
        Assert.False(s.Browser.SearchSuggestions);
    }

    [Fact]
    public void Popups()
    {
        Assert.Equal(NewWindowAction.Blocked, BrowserSession.ForNewWindow(false, false, false, blockPopups: true, siteAllowed: false));
        Assert.Equal(NewWindowAction.Tab, BrowserSession.ForNewWindow(false, false, false, blockPopups: true, siteAllowed: true));
        Assert.Equal(NewWindowAction.Tab, BrowserSession.ForNewWindow(false, false, false, blockPopups: false, siteAllowed: false));
        Assert.Equal(NewWindowAction.PopupWindow, BrowserSession.ForNewWindow(true, true, false, true, false));
        Assert.Equal(NewWindowAction.Tab, BrowserSession.ForNewWindow(true, false, false, true, false));
        var (w, h) = BrowserSession.PopupSize(5000, 10, 1920, 1080);
        Assert.Equal(1880, w);
        Assert.Equal(240, h);
    }

    [Fact]
    public void Shortcuts_TableHasNoClashes()
    {
        Assert.Equal("hardReload", BrowserShortcuts.Match("R", BrowserShortcuts.Mods.Ctrl | BrowserShortcuts.Mods.Shift));
        Assert.Equal("reload", BrowserShortcuts.Match("R", BrowserShortcuts.Mods.Ctrl));
        Assert.Equal("zoomReset", BrowserShortcuts.Match("D0", BrowserShortcuts.Mods.Ctrl));
        Assert.Null(BrowserShortcuts.Match("T", BrowserShortcuts.Mods.Ctrl)); // tabs are handled elsewhere
        Assert.Null(BrowserShortcuts.Match("J", BrowserShortcuts.Mods.Ctrl)); // downloads too
        var dupes = BrowserShortcuts.All.GroupBy(s => (s.Key, s.Mods)).Where(g => g.Count() > 1).ToList();
        Assert.Empty(dupes);
    }

    [Fact]
    public void Shortcuts_HelpListsTabAndDownloadKeys_WithoutHandlingThemTwice()
    {
        var all = BrowserShortcuts.Elsewhere.Concat(BrowserShortcuts.All).GroupBy(s => (s.Key, s.Mods)).Where(g => g.Count() > 1).ToList();
        Assert.Empty(all); // one owner per key
        foreach (var s in BrowserShortcuts.Elsewhere) Assert.Null(BrowserShortcuts.Match(s.Key, s.Mods));
        var help = BrowserShortcuts.Help().Select(h => h.action).ToList();
        foreach (var a in new[] { "newTab", "closeTab", "reopenTab", "nextTab", "downloads", "find", "devTools", "history", "bookmark", "newWindow", "address" })
            Assert.Contains(a, help);
        // Every tab key in the help is one TabShortcuts answers.
        foreach (var s in BrowserShortcuts.Elsewhere)
        {
            if (!Enum.TryParse<TabKey>(s.Key, out var k)) continue;
            var (cmd, _) = TabShortcuts.Map(k, s.Mods.HasFlag(BrowserShortcuts.Mods.Ctrl), s.Mods.HasFlag(BrowserShortcuts.Mods.Shift), s.Mods.HasFlag(BrowserShortcuts.Mods.Alt));
            if (s.Action is "newPrivateTab") Assert.Equal(TabCommand.None, cmd);
            else Assert.NotEqual(TabCommand.None, cmd);
        }
    }
}

public class BrowserReaderViewTests
{
    [Fact]
    public void Extract_FindsArticleAndCleans()
    {
        var para = string.Join("", Enumerable.Range(0, 12).Select(i => $"<p>Paragraph {i} has plenty of words, commas, and sentences so it scores well for the reader view, which is the point.</p>"));
        var html = $"""
            <html><head><title>Fallback</title><meta property="og:title" content="The Real Title"><meta name="author" content="Ada"></head>
            <body><nav><a href="/">Home</a><a href="/x">X</a></nav>
            <div class="sidebar"><p>Sidebar text that is long enough to count but should lose, lose, lose to the article.</p></div>
            <div class="post-content" id="main">{para}
              <p>A <a href="/rel?a=1">relative link</a>, a <a href="javascript:alert(1)">bad link</a> and <img src="/i.png" onerror="x()"> a picture.</p>
              <script>alert(1)</script><iframe src="https://ads/"></iframe>
              <div onclick="evil()" style="color:red">Wrapped text</div>
            </div><footer>Footer</footer></body></html>
            """;
        var a = ReaderView.Extract(html, "https://www.example.com/story/1");
        Assert.NotNull(a);
        Assert.Equal("The Real Title", a!.Title);
        Assert.Equal("Ada", a.Byline);
        Assert.Equal("example.com", a.Site);
        Assert.Contains("Paragraph 11", a.Html);
        Assert.DoesNotContain("Sidebar", a.Html);
        Assert.DoesNotContain("<script", a.Html);
        Assert.DoesNotContain("iframe", a.Html);
        Assert.DoesNotContain("onerror", a.Html);
        Assert.DoesNotContain("onclick", a.Html);
        Assert.DoesNotContain("javascript:", a.Html);
        Assert.Contains("href=\"https://www.example.com/rel?a=1\"", a.Html);
        Assert.Contains("src=\"https://www.example.com/i.png\"", a.Html);
        Assert.Contains("Wrapped text", a.Html);
        Assert.True(a.Minutes >= 1);
    }

    [Fact]
    public void Extract_TooShortIsNull()
    {
        Assert.Null(ReaderView.Extract("<html><body><p>Just a login form.</p></body></html>", "https://x/"));
        Assert.Null(ReaderView.Extract("", "https://x/"));
    }

    [Fact]
    public void Absolute_OnlyWeb()
    {
        Assert.Null(ReaderView.Absolute("javascript:x", new Uri("https://a/"), false));
        Assert.Null(ReaderView.Absolute("data:image/png;base64,AA", new Uri("https://a/"), false));
        Assert.Equal("https://a/b", ReaderView.Absolute("b", new Uri("https://a/"), false));
    }
}
