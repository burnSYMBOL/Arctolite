using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

/// <summary>3.20.1: the customisable browser toolbar and hiding the tab strip while scrolling.</summary>
public class BrowserToolbarTests
{
    static string Zone(List<ToolbarSlot> l, ToolbarZone z) => string.Join(",", ToolbarLayout.InZone(l, z).Select(s => s.Id));
    static string Shown(List<ToolbarSlot> l, ToolbarZone z) => string.Join(",", ToolbarLayout.Shown(l, z));

    [Fact]
    public void Defaults_ReproduceThe320Bar()
    {
        var d = ToolbarLayout.Defaults();
        Assert.Equal("back,forward,tabs", Shown(d, ToolbarZone.Left));
        Assert.Equal("menu", Shown(d, ToolbarZone.AddressStart));
        Assert.Equal("keyboard,pip,star,zoom,reload", Shown(d, ToolbarZone.AddressEnd));
        Assert.Equal("extbar,passwords,moon,downloads,extensions,share,library", Shown(d, ToolbarZone.Right));
        Assert.False(ToolbarLayout.IsShown(d, ToolbarLayout.Home));
        Assert.True(ToolbarLayout.IsDefault(d));
        Assert.Equal(ToolbarLayout.Catalog.Count, d.Select(s => s.Id).Distinct().Count());
    }

    [Fact]
    public void Migration_NoSavedLayoutGivesDefaults()
    {
        Assert.True(ToolbarLayout.IsDefault(ToolbarLayout.Sanitize(null)));
        Assert.True(ToolbarLayout.IsDefault(ToolbarLayout.Sanitize(new List<ToolbarSlot>())));
        // Settings from before 3.20.1 (no Toolbar property) come out of the sanitizer with the default bar.
        var b = new BrowserSettings { Toolbar = null! };
        SettingsSanitizer.SanitizeBrowserFeatures(b, _ => true);
        Assert.True(ToolbarLayout.IsDefault(b.Toolbar));
        Assert.True(b.HideTabsWhileScrolling);
    }

    [Fact]
    public void Sanitize_DropsUnknownAndDuplicatesAndKeepsMenu()
    {
        var saved = new List<ToolbarSlot?>
        {
            new() { Id = "rocket", Zone = ToolbarZone.Left },
            new() { Id = "reload", Zone = ToolbarZone.Left },
            new() { Id = "reload", Zone = ToolbarZone.Right },
            null,
            new() { Id = "menu", Zone = ToolbarZone.Right, Visible = false },
            new() { Id = "share", Zone = (ToolbarZone)42 },
        };
        var l = ToolbarLayout.Sanitize(saved);
        Assert.DoesNotContain(l, s => s.Id == "rocket");
        Assert.Single(l, s => s.Id == "reload");
        Assert.Equal(ToolbarZone.Left, l.Single(s => s.Id == "reload").Zone);
        var menu = l.Single(s => s.Id == "menu");
        Assert.True(menu.Visible); // never hidden: the way to every other setting
        Assert.Equal(ToolbarZone.Right, menu.Zone);
        Assert.Equal(ToolbarZone.Right, l.Single(s => s.Id == "share").Zone); // unknown zone → its default
        Assert.Equal(ToolbarLayout.Catalog.Count, l.Count);
    }

    [Fact]
    public void Sanitize_NewItemsGoToTheirDefaultSpot()
    {
        // A layout saved by a version that didn't have Home, Translate, Reader or AI, with the user's own order.
        var old = ToolbarLayout.Defaults().Where(s => s.Id is not ("home" or "translate" or "reader" or "ai")).ToList();
        old = ToolbarLayout.Move(old, "share", ToolbarZone.Left, 0);
        var l = ToolbarLayout.Sanitize(old);
        Assert.Equal("share,back,forward,tabs,home", Zone(l, ToolbarZone.Left)); // after its default neighbour (tabs)
        Assert.Equal("translate,reader,keyboard,pip,star,zoom,reload", Zone(l, ToolbarZone.AddressEnd)); // before its follower
        Assert.Equal("extbar,passwords,moon,downloads,extensions,ai,library", Zone(l, ToolbarZone.Right)); // share moved: after extensions
        Assert.False(l.Single(s => s.Id == "ai").Visible); // new items take their default visibility
        // A neighbour the user moved away: the new item still lands in its default zone.
        var moved = ToolbarLayout.Move(ToolbarLayout.Defaults().Where(s => s.Id != "home").ToList(), "tabs", ToolbarZone.Right, 99);
        var l2 = ToolbarLayout.Sanitize(moved);
        Assert.Equal(ToolbarZone.Left, l2.Single(s => s.Id == "home").Zone);
        Assert.Equal("back,forward,home", Zone(l2, ToolbarZone.Left));
    }

    [Fact]
    public void Move_ReordersWithinAndBetweenZones()
    {
        var d = ToolbarLayout.Defaults();
        var a = ToolbarLayout.Move(d, "reload", ToolbarZone.Left, 2);
        Assert.Equal("back,forward,reload,tabs,home", Zone(a, ToolbarZone.Left));
        Assert.Equal("translate,reader,keyboard,pip,star,zoom", Zone(a, ToolbarZone.AddressEnd));
        var b = ToolbarLayout.Move(a, "back", ToolbarZone.Left, 99);
        Assert.Equal("forward,reload,tabs,home,back", Zone(b, ToolbarZone.Left));
        var c = ToolbarLayout.Move(b, "back", ToolbarZone.Left, -5);
        Assert.Equal("back,forward,reload,tabs,home", Zone(c, ToolbarZone.Left));
        // Into an empty zone, and the menu can move (it just can't hide).
        var e = ToolbarLayout.Move(d, "menu", ToolbarZone.Right, 99);
        Assert.Equal("", Zone(e, ToolbarZone.AddressStart));
        Assert.EndsWith(",menu", Zone(e, ToolbarZone.Right));
        var f = ToolbarLayout.Move(e, "star", ToolbarZone.AddressStart, 0);
        Assert.Equal("star", Zone(f, ToolbarZone.AddressStart));
        // Unknown ids change nothing; the input isn't modified.
        Assert.Equal(Zone(d, ToolbarZone.Left), Zone(ToolbarLayout.Move(d, "nope", ToolbarZone.Right, 0), ToolbarZone.Left));
        Assert.True(ToolbarLayout.IsDefault(d));
        Assert.False(ToolbarLayout.IsDefault(a));
    }

    [Fact]
    public void SetVisible_HidesAnythingButTheMenu()
    {
        var d = ToolbarLayout.Defaults();
        var a = ToolbarLayout.SetVisible(d, "share", false);
        Assert.False(ToolbarLayout.IsShown(a, "share"));
        Assert.DoesNotContain("share", Shown(a, ToolbarZone.Right).Split(','));
        Assert.Contains("share", Zone(a, ToolbarZone.Right).Split(',')); // still listed (to show it again)
        Assert.True(ToolbarLayout.IsShown(ToolbarLayout.SetVisible(d, "menu", false), "menu"));
        Assert.True(ToolbarLayout.IsShown(ToolbarLayout.SetVisible(d, "home", true), "home"));
        Assert.True(ToolbarLayout.IsShown(d, "share")); // input untouched
    }

    [Fact]
    public void ScrollAutoHide_HysteresisAndJitter()
    {
        var h = new ScrollAutoHide();
        Assert.False(h.Hidden);
        Assert.False(h.Feed(20, 300));
        Assert.False(h.Feed(2, 302)); // jitter: ignored, but the 20 px so far still count
        Assert.True(h.Feed(30, 332)); // 50 px down: hides
        Assert.True(h.Hidden);
        Assert.False(h.Feed(40, 372)); // already hidden
        Assert.False(h.Feed(-10, 362)); // a small scroll up isn't enough
        Assert.False(h.Feed(5, 367)); // a little down again resets the upward distance
        Assert.False(h.Feed(-20, 347));
        Assert.True(h.Feed(-10, 337)); // 30 px up in a row: shows
        Assert.False(h.Hidden);
        // Jitter alone never hides.
        for (int i = 0; i < 100; i++) Assert.False(h.Feed(i % 2 == 0 ? 2.5 : -2.5, 400));
        Assert.False(h.Hidden);
    }

    [Fact]
    public void ScrollAutoHide_TopOfThePageAlwaysShows()
    {
        var h = new ScrollAutoHide();
        h.Feed(100, 100);
        Assert.True(h.Hidden);
        Assert.True(h.Feed(-1, 0)); // back at the top, even by a tiny step
        Assert.False(h.Hidden);
        Assert.False(h.Feed(60, 4)); // a bounce at the very top never hides
        Assert.True(h.Feed(60, 80));
        Assert.True(h.Reset());
        Assert.False(h.Hidden);
        Assert.False(h.Feed(double.NaN, 500));
    }

    [Theory]
    [InlineData("{\"t\":\"scrolldir\",\"d\":120,\"y\":900}", true, 120, 900)]
    [InlineData("{\"d\":-30,\"y\":0,\"t\":\"scrolldir\"}", true, -30, 0)]
    [InlineData("{\"t\":\"scrolldir\",\"d\":1e300,\"y\":-5}", true, 1_000_000, 0)]
    [InlineData("{\"x\":\"scrolldir\",\"d\":120,\"y\":900}", false, 0, 0)] // not our message
    [InlineData("{\"t\":\"scrolldir\",\"d\":\"120\",\"y\":900}", false, 0, 0)] // a string
    [InlineData("{\"t\":\"scrolldir\",\"d\":120}", false, 0, 0)] // no y
    [InlineData("{\"t\":\"scrolldir\",\"d\":1,\"y\":2,\"more\":3}", false, 0, 0)] // extra fields
    [InlineData("\"scrolldir\"", false, 0, 0)] // a string message
    [InlineData("[\"scrolldir\",1,2]", false, 0, 0)]
    [InlineData("{\"t\":\"scrolldir\",", false, 0, 0)] // broken JSON
    [InlineData(null, false, 0, 0)]
    public void ScrollAutoHide_ReadsOnlyItsOwnReport(string? json, bool ok, double d, double y)
    {
        Assert.Equal(ok, ScrollAutoHide.TryReadReport(json, out var rd, out var ry));
        Assert.Equal(d, rd);
        Assert.Equal(y, ry);
    }

    [Fact]
    public void ScrollAutoHide_IgnoresLongMessages()
    {
        var json = "{\"t\":\"scrolldir\",\"d\":1,\"y\":2" + new string(' ', 200) + "}";
        Assert.False(ScrollAutoHide.TryReadReport(json, out _, out _));
    }
}
