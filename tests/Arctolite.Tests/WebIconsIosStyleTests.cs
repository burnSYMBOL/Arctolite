using Arctolite.Core.Icons;

namespace Arctolite.Tests;

/// <summary>
/// "Use iOS-style icons for Arctolite apps": every app gets an icon from iOS Icon Gallery's real list (a December 2026
/// copy of /search/data.json, trimmed to the icons these names find), exact equivalents first, curated stand-ins
/// otherwise; the person's own per-app choices are never replaced; turning it off restores only what it put there.
/// </summary>
public class WebIconsIosStyleTests
{
    static List<GalleryEntry> RealList() => WebIcons.ParseGalleryIndex(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "WebIcons", "iosicongallery-data-2026-12.json")));

    [Fact]
    public void Every_app_gets_an_icon_from_the_real_gallery_list()
    {
        var all = RealList();
        Assert.True(all.Count > 200);
        Assert.Equal(27, WebIcons.IosStyleKeys.Count); // 3.11: + Assist (drawn Settings; Shortcuts from the gallery as a stand-in)
        foreach (var key in WebIcons.IosStyleKeys)
        {
            var m = WebIcons.AutoMatch(all, key);
            Assert.True(m is not null, "no icon for " + key);
        }
    }

    [Theory]
    [InlineData("browser", "safari-2025-10-20", false)]
    [InlineData("music", "apple-music-2025-10-20", false)]
    [InlineData("player", "apple-tv-2025-11-04", false)]
    [InlineData("reader", "apple-books-2025-10-20", false)]
    [InlineData("calculator", "calculator-2017-10-10", false)]
    [InlineData("whiteboard", "freeform-2026-04-27", false)]
    [InlineData("translate", "translate-2025-10-27", false)]
    [InlineData("edges", "shortcuts-2025-10-20", false)]
    [InlineData("podcasts", "apple-podcasts-2025-10-20", false)]
    [InlineData("news", "apple-news-2025-10-20", false)]
    [InlineData("messages", "messages-2025-10-20", false)]
    [InlineData("maps", "apple-maps-2025-10-20", false)]
    [InlineData("mail", "mail-2025-10-20", false)]
    [InlineData("clock", "clock-2025-10-20", false)]
    [InlineData("weather", "weather-2025-10-20", false)]
    [InlineData("camera", "camera-2025-10-20", false)]
    [InlineData("photos", "photos-2025-10-20", false)]
    [InlineData("files", "files-2025-10-20", false)]
    [InlineData("notes", "notes-2025-10-20", false)]
    [InlineData("reminders", "reminders-2025-10-20", false)]
    [InlineData("calendar", "calendar-2025-10-20", false)]
    [InlineData("ai", "image-playground-2025-10-27", false)] // no ChatGPT in the gallery: Apple's Image Playground
    [InlineData("almanac", "moon-current-moon-phase-2019-09-24", false)]
    [InlineData("bible", "bible-2019-08-06", false)]
    [InlineData("memos", "music-memos-2016-01-22", true)] // no Voice Memos in the gallery
    [InlineData("center", "home-2025-10-20", true)] // no Control Center or Settings
    public void Picks_the_expected_icon(string key, string id, bool fallback)
    {
        var m = WebIcons.AutoMatch(RealList(), key)!;
        Assert.Equal(id, m.Entry.Id);
        Assert.Equal(fallback, m.IsFallback);
    }

    [Fact]
    public void Curated_fallbacks_that_exist_today_match_exactly()
    {
        // Each stand-in that the December 2026 list has must be found at full score (not "Calculator 17 - Math Solver").
        var all = RealList();
        foreach (var q in new[] { "Calcbot", "Music Memos", "Voice Recorder & Audio Editor", "Petey", "iTranslate Voice", "Sky Guide", "SkyView", "Tips", "Home", "Controller for HomeKit", "Gmail", "Google Maps", "Overcast", "Reeder", "Bear", "Hello Weather", "Fantastical Calendar", "Clear", "Notability", "Chrome", "Infuse Pro", "iBooks", "Spotify" })
        {
            var hit = WebIcons.Search(all, q, 1).FirstOrDefault();
            Assert.True(hit is not null && WebIcons.Score(hit, q) >= 95, "not in the list: " + q);
        }
        // Names wished for but not in the gallery today: nothing close enough is picked instead.
        foreach (var q in new[] { "YouVersion Bible", "ChatGPT", "Google Translate", "Voice Memos", "Control Center", "Lunar" })
            Assert.True(WebIcons.Search(all, q, 1).FirstOrDefault() is not { } h || WebIcons.Score(h, q) < 95, q);
    }

    [Fact]
    public void Without_an_exact_or_curated_match_nothing_is_picked()
    {
        var all = new List<GalleryEntry> { new("calculator-17-2026", "Calculator 17 - Math Solver", null, "AI APPS SRL", "2026-06-03", null) };
        Assert.Null(WebIcons.AutoMatch(all, "calculator"));
        Assert.Null(WebIcons.AutoMatch(all, "unknown"));
        Assert.Empty(WebIcons.Fallbacks("unknown"));
    }

    static GalleryEntry Safari => new("safari-2025-10-20", "Safari", null, "Apple", "2025-10-20", null);

    [Fact]
    public void Own_choices_are_kept_and_auto_icons_restored()
    {
        var store = new WebIconStore();
        store.Credits["custom:glassbrowser"] = new WebIconCredit { AppId = "custom:glassbrowser", File = @"C:\d\WebIcons\b.png", PageUrl = Safari.PageUrl, Auto = true };
        store.Credits["custom:arctolitemusic"] = new WebIconCredit { AppId = "custom:arctolitemusic", File = @"C:\d\WebIcons\m.png", PageUrl = "x", Auto = false };

        // No custom icon yet: apply. The switch's own icon, same page: already done. Another page: apply (an update).
        Assert.Equal(WebIcons.IosStyleStep.Apply, WebIcons.PlanIosStyle(store, "custom:arctolitenotes", null, Safari));
        Assert.Equal(WebIcons.IosStyleStep.AlreadyDone, WebIcons.PlanIosStyle(store, "custom:glassbrowser", @"C:\d\WebIcons\b.png", Safari));
        // A picture the person chose, an icon they searched for: kept.
        Assert.Equal(WebIcons.IosStyleStep.KeepOwnChoice, WebIcons.PlanIosStyle(store, "custom:arctolitenotes", @"C:\pics\mine.png", Safari));
        Assert.Equal(WebIcons.IosStyleStep.KeepOwnChoice, WebIcons.PlanIosStyle(store, "custom:arctolitemusic", @"C:\d\WebIcons\m.png", Safari));
        // Given its Arctolite icon back by hand while on: left alone.
        store.IosStyleExcluded.Add("custom:arctoliteclock");
        Assert.Equal(WebIcons.IosStyleStep.Excluded, WebIcons.PlanIosStyle(store, "custom:arctoliteclock", null, Safari));

        var current = new Dictionary<string, string?> { ["custom:glassbrowser"] = @"C:\d\WebIcons\b.png", ["custom:arctolitemusic"] = @"C:\d\WebIcons\m.png" };
        Assert.Equal(new[] { "custom:glassbrowser" }, WebIcons.IosStyleToRestore(store, id => current.GetValueOrDefault(id)));
        // Replaced since by the person's own picture: not the switch's any more, so not restored.
        current["custom:glassbrowser"] = @"C:\pics\mine.png";
        Assert.Empty(WebIcons.IosStyleToRestore(store, id => current.GetValueOrDefault(id)));
    }

    [Fact]
    public void Store_keeps_the_switch_and_exclusions()
    {
        var s = new WebIconStore { IosStyle = true };
        s.IosStyleExcluded.Add("custom:arctoliteclock");
        s.Credits["a"] = new WebIconCredit { AppId = "a", Auto = true };
        var back = WebIconStore.Parse(s.Serialize());
        Assert.True(back.IosStyle);
        Assert.Contains("CUSTOM:arctoliteclock", back.IosStyleExcluded); // case-insensitive
        Assert.True(back.Credits["a"].Auto);
        // An older webicons.json (no such fields) reads as off.
        var old = WebIconStore.Parse("{\"NoticeAccepted\":true,\"Credits\":{}}");
        Assert.False(old.IosStyle);
        Assert.Empty(old.IosStyleExcluded);
    }
}
