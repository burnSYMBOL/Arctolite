using Arctolite.Core.Icons;

namespace Arctolite.Tests;

/// <summary>
/// Icons pinned to one known AppIcons.co page (Voice Memos, YouVersion's Bible): read with the same page
/// parser from saved copies of the real pages (December 2026), chosen ahead of the gallery, and the Change icon
/// sheet's "Use the iOS icon" bookkeeping.
/// </summary>
public class WebIconsPinnedTests
{
    static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "WebIcons", name));

    static List<GalleryEntry> RealList() => WebIcons.ParseGalleryIndex(Fixture("iosicongallery-data-2026-12.json"));

    [Theory]
    [InlineData("memos", "155142", "Voice Memos", "Apple Distribution International", "voice.memosCalistoga")]
    [InlineData("bible", "43708", "Bible", "Life.Church", "056ab913-556d-62ee-f37c-ffa38c4ee733")]
    public void Pinned_pages_are_read_from_the_saved_page(string key, string id, string name, string developer, string imagePart)
    {
        var pin = WebIcons.Pinned(key)!;
        Assert.Equal(IconSite.AppIconsCo, pin.Site);
        Assert.True(WebIcons.TryParseIconPageUrl(pin.PageUrl, out var site, out var pageId));
        Assert.Equal(IconSite.AppIconsCo, site);
        Assert.Equal(id, pageId);
        Assert.Equal(WebIcons.IconPageUrl(IconSite.AppIconsCo, id), pin.PageUrl);

        var page = WebIcons.ParseIconPage(pin.Site, Fixture($"appicons-icon-{id}.html"), pin.PageUrl)!;
        Assert.Equal(name, page.Name);
        Assert.Equal(developer, page.Developer);
        Assert.Equal(pin.PageUrl, page.PageUrl);
        Assert.Contains(imagePart, page.ImageUrl);
        Assert.EndsWith("/512x512bb.png", page.ImageUrl); // the lossless picture, not the page's JPEG
        Assert.True(WebIcons.IsAllowedImageUrl(page.ImageUrl));
    }

    [Theory]
    [InlineData("memos", "https://appicons.co/icons/155142", "Voice Memos")]
    [InlineData("bible", "https://appicons.co/icons/43708", "Bible")]
    public void A_pinned_icon_wins_over_the_gallery(string key, string pageUrl, string name)
    {
        var c = WebIcons.Choose(RealList(), key)!;
        Assert.NotNull(c.Pin);
        Assert.Null(c.Gallery);
        Assert.Equal(IconSite.AppIconsCo, c.Site);
        Assert.Equal(pageUrl, c.PageUrl);
        Assert.Equal(name, c.Name);
        Assert.False(c.IsFallback);
        // Also without the gallery's list (offline, or not loaded yet).
        Assert.Equal(pageUrl, WebIcons.Choose(Array.Empty<GalleryEntry>(), key)!.PageUrl);
    }

    [Theory]
    [InlineData("browser", "safari-2025-10-20", false)]
    [InlineData("almanac", "moon-current-moon-phase-2019-09-24", false)] // Night Sky has no AppIcons.co page
    [InlineData("center", "home-2025-10-20", true)] // Settings / Control Center aren't App Store apps
    [InlineData("ai", "image-playground-2025-10-27", false)] // 3.11: Apple's Image Playground, no more ChatGPT pin
    public void Other_apps_still_come_from_the_gallery(string key, string id, bool fallback)
    {
        Assert.Null(WebIcons.Pinned(key));
        var c = WebIcons.Choose(RealList(), key)!;
        Assert.Null(c.Pin);
        Assert.Equal(id, c.Gallery!.Id);
        Assert.Equal(c.Gallery.PageUrl, c.PageUrl);
        Assert.Equal(IconSite.IosIconGallery, c.Site);
        Assert.Equal(fallback, c.IsFallback);
    }

    [Theory]
    [InlineData("calendar", DrawnKind.Calendar, "Calendar")] // the live date: a downloaded picture would be stuck on one day
    [InlineData("assist", DrawnKind.Settings, "Settings")] // iOS's Settings isn't on the App Store or in the gallery
    public void Calendar_and_Assist_are_drawn_on_this_pc(string key, DrawnKind kind, string name)
    {
        foreach (var list in new[] { RealList(), new List<GalleryEntry>() })
        {
            var c = WebIcons.Choose(list, key)!;
            Assert.Equal(kind, c.Drawn!.Kind);
            Assert.Null(c.Gallery);
            Assert.Null(c.Pin);
            Assert.Equal(IconSite.Arctolite, c.Site);
            Assert.Equal(name, c.Name);
            Assert.Equal("arctolite:drawn/" + kind.ToString().ToLowerInvariant(), c.PageUrl);
            Assert.False(WebIcons.IsAllowedImageUrl(c.PageUrl)); // never fetched
        }
        Assert.Contains(key, WebIcons.IosStyleKeys);
        Assert.Null(WebIcons.Drawn("edges"));
        Assert.Null(WebIcons.Drawn("center")); // Center keeps Home
        Assert.Null(WebIcons.Pinned("ai"));
    }

    [Fact]
    public void Every_app_still_gets_an_icon()
    {
        var all = RealList();
        foreach (var key in WebIcons.IosStyleKeys) Assert.True(WebIcons.Choose(all, key) is not null, key);
        Assert.Null(WebIcons.Choose(all, "unknown"));
    }

    [Fact]
    public void Music_Memos_put_there_earlier_is_replaced_by_Voice_Memos()
    {
        var store = new WebIconStore { IosStyle = true };
        store.Credits["custom:arctolitememos"] = new WebIconCredit { AppId = "custom:arctolitememos", PageUrl = "https://www.iosicongallery.com/icons/music-memos-2016-01-22/", File = @"C:\d\WebIcons\m.png", Auto = true };
        var pin = WebIcons.Pinned("memos")!;
        Assert.Equal(WebIcons.IosStyleStep.Apply, WebIcons.PlanIosStyle(store, "custom:arctolitememos", @"C:\d\WebIcons\m.png", pin.PageUrl));
        store.Credits["custom:arctolitememos"].PageUrl = pin.PageUrl;
        Assert.Equal(WebIcons.IosStyleStep.AlreadyDone, WebIcons.PlanIosStyle(store, "custom:arctolitememos", @"C:\d\WebIcons\m.png", pin.PageUrl));
    }

    [Fact]
    public void ShowsIcon_needs_the_same_page_and_the_file_still_in_use()
    {
        var store = new WebIconStore();
        const string url = "https://appicons.co/icons/155142";
        store.Credits["a"] = new WebIconCredit { AppId = "a", PageUrl = url, File = @"C:\d\WebIcons\a.png" };
        Assert.True(WebIcons.ShowsIcon(store, "a", @"C:\d\WebIcons\a.png", url));
        Assert.False(WebIcons.ShowsIcon(store, "a", @"C:\pics\mine.png", url));
        Assert.False(WebIcons.ShowsIcon(store, "a", null, url));
        Assert.False(WebIcons.ShowsIcon(store, "a", @"C:\d\WebIcons\a.png", "https://appicons.co/icons/1"));
        Assert.False(WebIcons.ShowsIcon(store, "b", @"C:\d\WebIcons\a.png", url));
    }

    [Fact]
    public void Use_the_iOS_icon_for_one_app_follows_the_switch()
    {
        // Switch off: the person's own choice for that app (the switch never touches it).
        var off = new WebIconStore();
        Assert.False(WebIcons.UseIosIconForOne(off, "custom:arctolitenotes"));
        // Switch on: the switch's icon again, and the app is no longer one of its exceptions.
        var on = new WebIconStore { IosStyle = true };
        on.IosStyleExcluded.Add("custom:arctolitenotes");
        Assert.True(WebIcons.UseIosIconForOne(on, "custom:arctolitenotes"));
        Assert.DoesNotContain("custom:arctolitenotes", on.IosStyleExcluded);
    }

    [Fact]
    public void Choice_line_names_the_icon_and_its_maker()
    {
        Assert.Equal("Voice Memos · Apple", WebIcons.Choose(RealList(), "memos")!.Line);
        Assert.Equal("Safari · Apple", WebIcons.Choose(RealList(), "browser")!.Line.Split(" · designed")[0]);
    }
}
