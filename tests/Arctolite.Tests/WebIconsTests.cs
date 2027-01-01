using Arctolite.Core.Icons;

namespace Arctolite.Tests;

/// <summary>Icons from iOS Icon Gallery and AppIcons.co: addresses, icon pages (saved copies), the gallery's search list.</summary>
public class WebIconsTests
{
    static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "WebIcons", name));

    [Theory]
    [InlineData("https://appicons.co/icons/155186", IconSite.AppIconsCo, "155186")]
    [InlineData("https://appicons.co/zh-cn/icons/155186", IconSite.AppIconsCo, "155186")]
    [InlineData("https://appicons.co/icons/155186?ref=x#top", IconSite.AppIconsCo, "155186")]
    [InlineData("https://www.iosicongallery.com/icons/safari-2025-10-20/", IconSite.IosIconGallery, "safari-2025-10-20")]
    [InlineData("https://iosicongallery.com/icons/snapchat-2026-10-04", IconSite.IosIconGallery, "snapchat-2026-10-04")]
    [InlineData("https://www.iosicongallery.com/icons/%C2%B5browser-watch-web-browser-2026-06-23/", IconSite.IosIconGallery, "µbrowser-watch-web-browser-2026-06-23")]
    public void Recognises_icon_pages(string url, IconSite site, string id)
    {
        Assert.True(WebIcons.TryParseIconPageUrl(url, out var s, out var i));
        Assert.Equal(site, s);
        Assert.Equal(id, i);
    }

    [Theory]
    [InlineData("https://appicons.co/")]
    [InlineData("https://appicons.co/icons/all")]
    [InlineData("https://appicons.co/icons/all?page=2")]
    [InlineData("https://appicons.co/ai-icons")]
    [InlineData("http://appicons.co/icons/155186")]
    [InlineData("https://www.iosicongallery.com/")]
    [InlineData("https://www.iosicongallery.com/search/")]
    [InlineData("https://www.iosicongallery.com/designers/matthew-skiles/")]
    [InlineData("https://www.iosicongallery.com/icons/")]
    [InlineData("https://evil.example/icons/155186")]
    [InlineData("not a url")]
    [InlineData(null)]
    public void Other_pages_are_not_icon_pages(string? url) => Assert.False(WebIcons.TryParseIconPageUrl(url, out _, out _));

    [Fact]
    public void Builds_addresses()
    {
        Assert.Equal("https://appicons.co/icons/155186", WebIcons.IconPageUrl(IconSite.AppIconsCo, "155186"));
        Assert.Equal("https://www.iosicongallery.com/icons/safari-2025-10-20/", WebIcons.IconPageUrl(IconSite.IosIconGallery, "safari-2025-10-20"));
        Assert.Equal("https://cdn.jim-nielsen.com/.netlify/images?url=/icongallery/ios/safari-2025-10-20/1024.png&w=512", WebIcons.GalleryImageUrl("safari-2025-10-20"));
        Assert.Equal("https://cdn.jim-nielsen.com/icongallery/ios/safari-2025-10-20/1024.png", WebIcons.GalleryImageUrl("safari-2025-10-20", 1024));
        // Round trip.
        Assert.True(WebIcons.TryParseIconPageUrl(WebIcons.IconPageUrl(IconSite.IosIconGallery, "safari-2025-10-20"), out _, out var id));
        Assert.Equal("safari-2025-10-20", id);
    }

    [Fact]
    public void App_store_artwork_is_asked_for_as_png()
    {
        const string jpg = "https://is1-ssl.mzstatic.com/image/thumb/Purple221/v4/8b/f2/6a/x/AppIcon-0-85-220.png/512x512bb.jpg";
        Assert.Equal("https://is1-ssl.mzstatic.com/image/thumb/Purple221/v4/8b/f2/6a/x/AppIcon-0-85-220.png/512x512bb.png", WebIcons.AppStoreImage(jpg));
        Assert.Equal("https://example.com/a.jpg", WebIcons.AppStoreImage("https://example.com/a.jpg"));
    }

    [Theory]
    [InlineData("https://cdn.jim-nielsen.com/icongallery/ios/safari-2025-10-20/1024.png", true)]
    [InlineData("https://cdn.jim-nielsen.com/.netlify/images?url=/icongallery/ios/safari-2025-10-20/1024.png&w=512", true)]
    [InlineData("https://is1-ssl.mzstatic.com/image/thumb/Purple221/v4/a/AppIcon.png/512x512bb.png", true)]
    [InlineData("https://is5-ssl.mzstatic.com/image/thumb/Purple221/v4/a/AppIcon.png/512x512bb.jpg", true)]
    [InlineData("http://cdn.jim-nielsen.com/icongallery/ios/safari/1024.png", false)]
    [InlineData("https://cdn.jim-nielsen.com/other/thing.png", false)]
    [InlineData("https://cdn.jim-nielsen.com:8443/icongallery/ios/x/1024.png", false)]
    [InlineData("https://evil.mzstatic.com.example/image/thumb/x.png", false)]
    [InlineData("https://appicons.co/icons/155186/opengraph-image", false)]
    [InlineData("file:///C:/Windows/win.ini", false)]
    public void Downloads_only_from_the_sites_image_servers(string url, bool ok) => Assert.Equal(ok, WebIcons.IsAllowedImageUrl(url));

    [Fact]
    public void Reads_an_appicons_page()
    {
        var p = WebIcons.ParseIconPage(IconSite.AppIconsCo, Fixture("appicons-icon-155186.html"), "https://appicons.co/icons/155186");
        Assert.NotNull(p);
        Assert.Equal("Spotify: Music and Podcasts", p!.Name);
        Assert.Equal("Spotify", p.Developer);
        Assert.Null(p.Designer);
        // The main picture (img#icon), not one of the "more like this" ones, as a PNG.
        Assert.Equal("https://is1-ssl.mzstatic.com/image/thumb/Purple221/v4/8b/f2/6a/8bf26ab9-3ced-cb5c-a2b3-19f65e7f5cc6/AppIcon-0-0-1x_U007epad-0-1-0-0-85-220.png/512x512bb.png", p.ImageUrl);
        Assert.True(WebIcons.IsAllowedImageUrl(p.ImageUrl));
    }

    [Fact]
    public void Reads_a_gallery_page_with_its_designer()
    {
        var url = "https://www.iosicongallery.com/icons/check-the-weather-2026-10-22/";
        var p = WebIcons.ParseIconPage(IconSite.IosIconGallery, Fixture("iosicongallery-icon-check-the-weather.html"), url);
        Assert.NotNull(p);
        Assert.Equal("Check the Weather", p!.Name);
        Assert.Equal("Matthew Skiles", p.Designer);
        Assert.Equal("Cross Forward Consulting, LLC", p.Developer);
        Assert.Equal(WebIcons.GalleryImageUrl("check-the-weather-2026-10-22"), p.ImageUrl);
    }

    [Fact]
    public void Reads_a_gallery_page_without_a_designer()
    {
        var p = WebIcons.ParseIconPage(IconSite.IosIconGallery, Fixture("iosicongallery-icon-snapchat.html"), "https://www.iosicongallery.com/icons/snapchat-2026-10-04/");
        Assert.NotNull(p);
        Assert.Equal("Snapchat", p!.Name);
        Assert.Null(p.Designer);
        Assert.Equal("Snap, Inc.", p.Developer);
        Assert.Contains("/icongallery/ios/snapchat-2026-10-04/1024.png", p.ImageUrl);
    }

    [Fact]
    public void Pages_without_an_icon_give_nothing()
    {
        Assert.Null(WebIcons.ParseIconPage(IconSite.AppIconsCo, "<html><body><img src='https://evil.example/x.png' id='icon'></body></html>", "https://appicons.co/icons/1"));
        Assert.Null(WebIcons.ParseIconPage(IconSite.IosIconGallery, "<html><head><title>Search</title></head></html>", "https://www.iosicongallery.com/search/"));
        Assert.Null(WebIcons.ParseIconPage(IconSite.IosIconGallery, "", "https://www.iosicongallery.com/icons/x/"));
    }

    static List<GalleryEntry> Index() => WebIcons.ParseGalleryIndex(Fixture("iosicongallery-search-data.json"));

    [Fact]
    public void Reads_the_gallery_search_list()
    {
        var all = Index();
        Assert.True(all.Count > 20);
        var safari = all.First(e => e.Name == "Safari");
        Assert.Equal("Apple", safari.Developer);
        Assert.StartsWith("https://www.iosicongallery.com/icons/safari-", safari.PageUrl);
        Assert.Empty(WebIcons.ParseGalleryIndex("{not json"));
        Assert.Empty(WebIcons.ParseGalleryIndex("{\"a\":1}"));
        Assert.Single(WebIcons.ParseGalleryIndex("[{\"id\":\"x-2020\",\"name\":\"X\"},{\"id\":\"\",\"name\":\"Y\"},{\"name\":\"Z\"},5]"));
    }

    [Fact]
    public void Search_puts_the_closest_name_and_apples_newest_first()
    {
        var all = Index();
        var safari = WebIcons.Search(all, "Safari");
        Assert.Equal("Safari", safari[0].Name);
        Assert.Equal("Safari", safari[1].Name);
        Assert.True(string.CompareOrdinal(safari[0].Date, safari[1].Date) > 0); // newest first
        Assert.Equal("ChangeTheHeaders for Safari", safari[2].Name);

        Assert.Equal("Spotify: Music and Podcasts", WebIcons.Search(all, "spotify")[0].Name);
        Assert.Equal("Apple Music", WebIcons.Search(all, "Music")[0].Name); // "Apple Music" beats the "Music …" apps
        Assert.Equal("Gmail - Email by Google", WebIcons.Search(all, "Gmail")[0].Name);
        Assert.Empty(WebIcons.Search(all, "   "));
        Assert.Empty(WebIcons.Search(all, "zzzz no such app"));
    }

    [Fact]
    public void The_ios_look_picks_apples_apps()
    {
        var all = Index();
        Assert.Equal("Safari", WebIcons.BestMatch(all, "browser")!.Name);
        Assert.Equal("Apple Music", WebIcons.BestMatch(all, "music")!.Name);
        Assert.Equal("Apple TV", WebIcons.BestMatch(all, "player")!.Name);
        Assert.Equal("Apple Books", WebIcons.BestMatch(all, "reader")!.Name);
        var weather = WebIcons.BestMatch(all, "weather")!;
        Assert.Equal("Weather", weather.Name);
        Assert.Equal("Apple", weather.Developer);
        Assert.Equal("Apple", WebIcons.BestMatch(all, "camera")!.Developer); // not Final Cut Camera
        // Not close enough: left for the person to search.
        Assert.Null(WebIcons.BestMatch(all, "calculator"));
        Assert.Null(WebIcons.BestMatch(all, "bible"));
        Assert.Null(WebIcons.BestMatch(all, "unknown-app"));
    }

    [Fact]
    public void Every_arctolite_app_has_a_suggestion()
    {
        foreach (var key in new[] { "files", "player", "photos", "browser", "music", "notes", "reader", "calendar", "calculator", "weather", "camera", "clock", "mail", "news", "reminders", "whiteboard", "ai", "maps", "messages", "podcasts", "translate", "memos", "bible", "almanac", "edges", "center", "assist" })
            Assert.NotEmpty(WebIcons.Suggestions(key));
        Assert.Equal("Image Playground", WebIcons.SuggestedQuery("ai", "AI")); // 3.11: not ChatGPT
        Assert.Equal("Settings", WebIcons.SuggestedQuery("assist", "Assist"));
        Assert.Equal("Safari", WebIcons.SuggestedQuery("browser", "Browser"));
        Assert.Contains("Spotify", WebIcons.Suggestions("music"));
        Assert.Equal("Thing", WebIcons.SuggestedQuery("thing", "Thing"));
    }

    [Fact]
    public void Prefill_script_escapes_the_search()
    {
        var js = WebIcons.PrefillSearchScript(IconSite.IosIconGallery, "a'b\"</script>");
        Assert.Contains("#js-search-input", js);
        Assert.Contains("\"a\\u0027b\\u0022\\u003C/script\\u003E\"", js);
        Assert.Contains("input[type=search]", WebIcons.PrefillSearchScript(IconSite.AppIconsCo, "Safari"));
    }

    [Fact]
    public void Only_the_two_sites_open_in_app()
    {
        Assert.True(WebIcons.IsSiteAddress("https://appicons.co/icons/1"));
        Assert.True(WebIcons.IsSiteAddress("https://www.iosicongallery.com/search/"));
        Assert.False(WebIcons.IsSiteAddress("https://apps.apple.com/us/app/x/id1"));
        Assert.False(WebIcons.IsSiteAddress("http://appicons.co/"));
    }

    [Fact]
    public void Pacer_spaces_requests_at_least_a_second_apart()
    {
        var t = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        var p = new RequestPacer(TimeSpan.FromSeconds(1.1), () => t);
        Assert.Equal(TimeSpan.Zero, p.Reserve());
        Assert.Equal(TimeSpan.FromSeconds(1.1), p.Reserve());
        Assert.Equal(TimeSpan.FromSeconds(2.2), p.Reserve());
        t = t.AddSeconds(10);
        Assert.Equal(TimeSpan.Zero, p.Reserve());
        Assert.True(WebIcons.MinInterval >= TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Credits_round_trip_and_bad_files_start_empty()
    {
        var s = new WebIconStore { NoticeAccepted = true };
        s.Credits["custom:glassbrowser"] = new WebIconCredit { AppId = "custom:glassbrowser", Site = IconSite.IosIconGallery, IconName = "Safari", Developer = "Apple", PageUrl = "https://www.iosicongallery.com/icons/safari-2025-10-20/", File = "x.png" };
        var back = WebIconStore.Parse(s.Serialize());
        Assert.True(back.NoticeAccepted);
        Assert.Equal("Safari", back.Credits["CUSTOM:GLASSBROWSER"].IconName);
        Assert.Equal("Safari · Apple · iOS Icon Gallery", back.Credits["custom:glassbrowser"].Line);
        Assert.Contains("\"IosIconGallery\"", s.Serialize());
        Assert.False(WebIconStore.Parse("garbage").NoticeAccepted);
        Assert.Empty(WebIconStore.Parse(null).Credits);
        Assert.Equal("custom-arctolitemusic", WebIcons.FileKey("custom:arctolitemusic"));
        Assert.Equal("app", WebIcons.FileKey("::"));
    }

    [Fact]
    public void Square_artwork_gets_the_ios_shape()
    {
        const int n = 64;
        var px = Enumerable.Repeat((byte)255, n * n * 4).ToArray();
        Assert.True(SquircleMask.HasOpaqueCorners(px, n, n));
        SquircleMask.Apply(px, n);
        Assert.Equal(0, px[3]);                               // corner cut away
        Assert.Equal(255, px[((n / 2) * n + n / 2) * 4 + 3]); // middle untouched
        Assert.Equal(255, px[((n / 2) * n + 0) * 4 + 3]);     // the shape reaches the edge's middle
        Assert.Equal(255, px[((n / 2) * n + n / 2) * 4]);     // colour kept
        Assert.False(SquircleMask.HasOpaqueCorners(px, n, n)); // done once
        Assert.InRange(SquircleMask.Coverage(n, 3, 3), 0.0, 0.99);
    }
}
