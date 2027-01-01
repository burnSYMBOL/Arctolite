using System.Globalization;
using System.Text;
using Arctolite.Core.Settings;
using Arctolite.Services;
using Arctolite.Services.Browser;

namespace Arctolite.Tests;

public class MotionPhotoTests
{
    static byte[] Xmp(string body) => Encoding.Latin1.GetBytes("\xFF\xD8\xFF\xE1....http://ns.adobe.com/xap/1.0/\0<x:xmpmeta>" + body + "</x:xmpmeta>");

    [Fact]
    public void Google_container_item_gives_the_video_at_the_end()
    {
        var head = Xmp("""<Camera:MotionPhoto>1</Camera:MotionPhoto><Container:Directory><rdf:Seq><rdf:li><Container:Item Item:Mime="image/jpeg" Item:Semantic="Primary" Item:Length="0" Item:Padding="0"/></rdf:li><rdf:li><Container:Item Item:Mime="video/mp4" Item:Semantic="MotionPhoto" Item:Length="2500000"/></rdf:li></rdf:Seq></Container:Directory>""");
        Assert.Equal(4_000_000 - 2_500_000, MotionPhoto.OffsetFromXmp(head, 4_000_000));
    }

    [Fact]
    public void Old_micro_video_offset_counts_from_the_end()
    {
        Assert.Equal(1_000_000, MotionPhoto.OffsetFromXmp(Xmp("""GCamera:MicroVideo="1" GCamera:MicroVideoVersion="1" GCamera:MicroVideoOffset="2000000" """), 3_000_000));
        Assert.Equal(1_000_000, MotionPhoto.OffsetFromXmp(Xmp("<GCamera:MicroVideoOffset>2000000</GCamera:MicroVideoOffset>"), 3_000_000));
    }

    [Fact]
    public void Plain_photos_and_nonsense_have_no_motion()
    {
        Assert.Equal(0, MotionPhoto.OffsetFromXmp(Xmp("<dc:title>Holiday</dc:title>"), 3_000_000));
        Assert.Equal(0, MotionPhoto.OffsetFromXmp(Xmp("""GCamera:MicroVideoOffset="9000000" """), 3_000_000)); // bigger than the file
        Assert.Equal(0, MotionPhoto.OffsetFromXmp(Array.Empty<byte>(), 0));
    }

    [Fact]
    public void Samsung_marker_is_found()
    {
        var data = Encoding.ASCII.GetBytes("jpegjpegjpegMotionPhoto_Data....ftypmp42");
        Assert.Equal(12 + 16, MotionPhoto.SamsungMarker(data));
        Assert.Equal(0, MotionPhoto.SamsungMarker(Encoding.ASCII.GetBytes("nothing here")));
    }

    [Fact]
    public void Embedded_video_is_found_and_copied_out()
    {
        var dir = Path.Combine(Path.GetTempPath(), "arctolite-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var video = new byte[] { 0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2' }.Concat(new byte[500]).ToArray();
            var head = Xmp($"""<Container:Item Item:Mime="video/mp4" Item:Semantic="MotionPhoto" Item:Length="{video.Length}"/>""");
            var picture = head.Concat(new byte[3000]).Concat(video).ToArray();
            var file = Path.Combine(dir, "PXL_1.MP.jpg");
            File.WriteAllBytes(file, picture);
            Assert.Equal(picture.Length - video.Length, MotionPhoto.EmbeddedOffset(file));
            var copied = MotionPhoto.VideoFor(file);
            Assert.NotNull(copied);
            Assert.Equal(video, File.ReadAllBytes(copied!));

            // An iPhone Live Photo: the .MOV next to it.
            var heic = Path.Combine(dir, "IMG_0001.HEIC");
            File.WriteAllBytes(heic, new byte[100]);
            File.WriteAllBytes(Path.Combine(dir, "IMG_0001.MOV"), new byte[10]);
            Assert.EndsWith("IMG_0001.MOV", MotionPhoto.PairedVideo(heic), StringComparison.OrdinalIgnoreCase);
            Assert.False(MotionPhoto.CanHaveMotion(Path.Combine(dir, "a.png")));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

public class TranslatorTests
{
    [Fact]
    public void Answer_pieces_are_joined_and_language_read()
    {
        var (text, from) = Translator.Parse("""[[["Hallo Welt. ","Hello world. ",null,null,10],["Wie geht's?","How are you?",null,null,10]],null,"en",null,null,null,1]""");
        Assert.Equal("Hallo Welt. Wie geht's?", text);
        Assert.Equal("en", from);
        Assert.Equal((null, null), Translator.Parse("<html>blocked</html>"));
        Assert.Equal((null, null), Translator.Parse("[]"));
    }

    [Fact]
    public void Proxy_addresses_round_trip()
    {
        var url = Translator.PageUrl("https://www.example.com/a b?x=1", "de");
        Assert.StartsWith("https://translate.google.com/translate?sl=auto&tl=de", url);
        Assert.Contains("u=https%3A%2F%2Fwww.example.com", url);
        Assert.True(Translator.IsTranslated(url));
        Assert.True(Translator.IsTranslated("https://www-my--site-com.translate.goog/page?_x_tr_sl=auto&_x_tr_tl=de&q=1"));
        Assert.False(Translator.IsTranslated("https://www.example.com/"));
        Assert.Equal("https://www.my-site.com/page?q=1", Translator.OriginalUrl("https://www-my--site-com.translate.goog/page?_x_tr_sl=auto&_x_tr_tl=de&q=1"));
        Assert.Null(Translator.OriginalUrl("https://www.example.com/"));
    }

    [Fact]
    public void Windows_language_maps_to_google_codes()
    {
        Assert.Equal("de", Translator.FromCulture(CultureInfo.GetCultureInfo("de-AT")));
        Assert.Equal("zh-TW", Translator.FromCulture(CultureInfo.GetCultureInfo("zh-Hant-TW")));
        Assert.Equal("zh-CN", Translator.FromCulture(CultureInfo.GetCultureInfo("zh-CN")));
        Assert.Equal("no", Translator.FromCulture(CultureInfo.GetCultureInfo("nb-NO")));
        Assert.Equal("en", Translator.FromCulture(CultureInfo.InvariantCulture));
        Assert.Equal("fr", Translator.Target("fr"));
    }
}

public class TabRuleTests
{
    [Fact]
    public void Tabs_sleep_then_unload()
    {
        Assert.Equal(TabRules.Rest.Awake, TabRules.SleepState(TimeSpan.FromMinutes(10), 30, false, false, false));
        Assert.Equal(TabRules.Rest.Suspend, TabRules.SleepState(TimeSpan.FromMinutes(31), 30, false, false, false));
        Assert.Equal(TabRules.Rest.Discard, TabRules.SleepState(TimeSpan.FromMinutes(91), 30, false, false, false));
        // Private tabs would lose everything: frozen only. Playing or loading tabs and "never" stay awake.
        Assert.Equal(TabRules.Rest.Suspend, TabRules.SleepState(TimeSpan.FromHours(5), 30, false, true, false));
        Assert.Equal(TabRules.Rest.Awake, TabRules.SleepState(TimeSpan.FromHours(5), 30, true, false, false));
        Assert.Equal(TabRules.Rest.Awake, TabRules.SleepState(TimeSpan.FromHours(5), 30, false, false, true));
        Assert.Equal(TabRules.Rest.Awake, TabRules.SleepState(TimeSpan.FromDays(5), 0, false, false, false));
    }

    [Fact]
    public void Old_tabs_close_unless_pinned_or_showing()
    {
        var now = new DateTime(2026, 12, 4, 12, 0, 0);
        Assert.True(TabRules.ShouldClose(now.AddDays(-2), now, CloseOldTabs.AfterOneDay, false, false));
        Assert.False(TabRules.ShouldClose(now.AddHours(-20), now, CloseOldTabs.AfterOneDay, false, false));
        Assert.False(TabRules.ShouldClose(now.AddDays(-2), now, CloseOldTabs.AfterOneDay, true, false));
        Assert.False(TabRules.ShouldClose(now.AddDays(-2), now, CloseOldTabs.AfterOneDay, false, true));
        Assert.False(TabRules.ShouldClose(now.AddYears(-2), now, CloseOldTabs.Never, false, false));
        Assert.True(TabRules.ShouldClose(now.AddDays(-31), now, CloseOldTabs.AfterOneMonth, false, false));
    }
}

public class PhotosBrowserSettingsTests
{
    [Fact]
    public void Browser_tab_and_download_settings_are_repaired()
    {
        var s = new AppSettings();
        s.Browser.SleepTabsMinutes = -5;
        s.Browser.CloseTabsAfter = (CloseOldTabs)42;
        s.Browser.TranslateTo = "not a language!";
        s.Browser.DownloadFolder = "relative\\folder";
        s.Browser.TabGroups = new() { " Work ", "work", "", "Holiday" };
        s.Browser.CurrentGroup = "Gone";
        s.Browser.Tabs = new()
        {
            new SavedTab { Url = "https://a.example/", Group = "Work", Pinned = true, LastUsed = DateTime.Now.AddYears(5) },
            new SavedTab { Url = "javascript:alert(1)" },
            new SavedTab { Url = "https://b.example/", Group = "Deleted group" },
        };
        s.Browser.RecentlyClosed = Enumerable.Range(0, 40).Select(i => new SavedTab { Url = $"https://c{i}.example/", Pinned = true }).ToList();
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(0, s.Browser.SleepTabsMinutes);
        Assert.Equal(CloseOldTabs.Never, s.Browser.CloseTabsAfter);
        Assert.Equal("", s.Browser.TranslateTo);
        Assert.Equal("", s.Browser.DownloadFolder);
        Assert.Equal(new[] { "Work", "Holiday" }, s.Browser.TabGroups);
        Assert.Equal("", s.Browser.CurrentGroup);
        Assert.Equal(2, s.Browser.Tabs.Count);
        Assert.Equal("Work", s.Browser.Tabs[0].Group);
        Assert.True(s.Browser.Tabs[0].LastUsed <= DateTime.Now);
        Assert.Equal("", s.Browser.Tabs[1].Group);
        Assert.Equal(25, s.Browser.RecentlyClosed.Count);
        Assert.All(s.Browser.RecentlyClosed, t => Assert.False(t.Pinned));

        s.Browser.TranslateTo = "zh-TW";
        s.Browser.SleepTabsMinutes = 99999;
        SettingsSanitizer.Sanitize(s);
        Assert.Equal("zh-TW", s.Browser.TranslateTo);
        Assert.Equal(1440, s.Browser.SleepTabsMinutes);
    }

    [Fact]
    public void Photos_compare_setting_defaults_on()
    {
        var s = new AppSettings();
        SettingsSanitizer.Sanitize(s);
        Assert.True(s.Photos.CompareLinked);
    }
}
