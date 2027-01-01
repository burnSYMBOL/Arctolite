using Arctolite.Core.Apps.Browser;
using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class BrowserTabStripTests
{
    sealed class T(string name, bool pinned = false, string group = "", bool isPrivate = false)
    {
        public string Name = name;
        public bool Pinned = pinned, Private = isPrivate;
        public string Group = group;
        public override string ToString() => Name;
    }

    static string Names(IEnumerable<T> l) => string.Join(",", l.Select(t => t.Name));

    [Fact]
    public void Layout_SharesRoomThenShrinksToMinimumAndScrolls()
    {
        var wide = TabStripLayout.Measure(1000, 0, 2, touch: false);
        Assert.Equal(TabStripLayout.MaxTab, wide.TabWidth);
        Assert.False(wide.Overflow);
        var mid = TabStripLayout.Measure(1000, 2, 8, touch: false);
        Assert.InRange(mid.TabWidth, TabStripLayout.MinTab(false), TabStripLayout.MaxTab);
        Assert.False(mid.Overflow);
        var many = TabStripLayout.Measure(1000, 0, 40, touch: false);
        Assert.Equal(TabStripLayout.MinTab(false), many.TabWidth);
        Assert.True(many.Overflow);
        Assert.True(TabStripLayout.MinTab(true) > TabStripLayout.MinTab(false));
        Assert.True(TabStripLayout.StripHeight(true) > TabStripLayout.StripHeight(false));
        Assert.True(TabStripLayout.PinnedTab(true) >= 48);
    }

    [Fact]
    public void Layout_ScrollToShow()
    {
        Assert.Equal(100, TabStripLayout.ScrollToShow(100, 500, 200, 100));
        Assert.Equal(50, TabStripLayout.ScrollToShow(100, 500, 50, 100));
        Assert.Equal(300, TabStripLayout.ScrollToShow(0, 500, 700, 100));
    }

    [Fact]
    public void Shown_PrivateAlways_OthersByGroup()
    {
        Assert.True(TabOrder.Shown(true, "", "Work"));
        Assert.True(TabOrder.Shown(false, "Work", "Work"));
        Assert.False(TabOrder.Shown(false, "Work", ""));
    }

    [Fact]
    public void Move_ReordersShownTabs_KeepsHiddenAndPinnedBlocks()
    {
        var p1 = new T("p1", true); var p2 = new T("p2", true);
        var a = new T("a"); var hidden = new T("h", group: "Work"); var b = new T("b"); var c = new T("c");
        var all = new List<T> { p1, p2, a, hidden, b, c };
        Func<T, bool> shown = t => TabOrder.Shown(t.Private, t.Group, "");
        Func<T, bool> pinned = t => t.Pinned;

        Assert.True(TabOrder.Move(all, c, 2, shown, pinned)); // c to the front of the unpinned tabs
        Assert.Equal("p1,p2,c,a,h,b", Names(all));
        Assert.False(TabOrder.Move(all, c, 0, shown, pinned)); // can't pass the pinned tabs (already first after them)
        Assert.Equal("p1,p2,c,a,h,b", Names(all));
        Assert.True(TabOrder.Move(all, c, 99, shown, pinned)); // to the end
        Assert.Equal("p1,p2,a,h,b,c", Names(all));
        Assert.True(TabOrder.Move(all, p1, 5, shown, pinned)); // pinned stays among the pinned
        Assert.Equal("p2,p1,a,h,b,c", Names(all));
        Assert.False(TabOrder.Move(all, hidden, 0, shown, pinned)); // not in the strip
        Assert.False(TabOrder.Move(all, a, 2, shown, pinned)); // already there
    }

    [Fact]
    public void InsertAfter_PinnedAnchorGoesAfterPinnedBlock()
    {
        var p1 = new T("p1", true); var p2 = new T("p2", true); var a = new T("a"); var b = new T("b");
        var all = new List<T> { p1, p2, a, b };
        Assert.Equal(2, TabOrder.InsertIndexAfter(all, p1, t => t.Pinned));
        Assert.Equal(3, TabOrder.InsertIndexAfter(all, a, t => t.Pinned));
        Assert.Equal(4, TabOrder.InsertIndexAfter(all, b, t => t.Pinned));
        Assert.Equal(4, TabOrder.InsertIndexAfter(all, new T("x"), t => t.Pinned));
    }

    [Fact]
    public void Cycle_And_Digits()
    {
        Assert.Equal(1, TabOrder.Cycle(0, 3, 1));
        Assert.Equal(0, TabOrder.Cycle(2, 3, 1));
        Assert.Equal(2, TabOrder.Cycle(0, 3, -1));
        Assert.Equal(-1, TabOrder.Cycle(0, 0, 1));
        Assert.Equal(0, TabOrder.DigitTarget(1, 3));
        Assert.Equal(2, TabOrder.DigitTarget(3, 3));
        Assert.Equal(-1, TabOrder.DigitTarget(5, 3));
        Assert.Equal(2, TabOrder.DigitTarget(9, 3));
        Assert.Equal(11, TabOrder.DigitTarget(9, 12));
        Assert.Equal(7, TabOrder.DigitTarget(8, 12));
        Assert.Equal(-1, TabOrder.DigitTarget(1, 0));
    }

    [Fact]
    public void CloseOthersAndToTheRight_SparePinned()
    {
        var p = new T("p", true); var a = new T("a"); var b = new T("b"); var c = new T("c");
        var shown = new List<T> { p, a, b, c };
        Assert.Equal("a,c", Names(TabOrder.Others(shown, b, t => t.Pinned)));
        Assert.Equal("c", Names(TabOrder.ToTheRight(shown, b, t => t.Pinned)));
        Assert.Equal("a,b,c", Names(TabOrder.ToTheRight(shown, p, t => t.Pinned)));
        Assert.Empty(TabOrder.ToTheRight(shown, c, t => t.Pinned));
    }

    [Fact]
    public void ReopenIndex_OldPlaceBehindPinned()
    {
        Assert.Equal(5, TabOrder.ReopenIndex(-1, 5, 1));
        Assert.Equal(3, TabOrder.ReopenIndex(3, 5, 1));
        Assert.Equal(2, TabOrder.ReopenIndex(0, 5, 2));
        Assert.Equal(5, TabOrder.ReopenIndex(40, 5, 0));
    }

    [Fact]
    public void Shortcuts_MapLikeChrome()
    {
        Assert.Equal(TabCommand.NewTab, TabShortcuts.Map(TabKey.T, true, false, false).Command);
        Assert.Equal(TabCommand.ReopenClosed, TabShortcuts.Map(TabKey.T, true, true, false).Command);
        Assert.Equal(TabCommand.CloseTab, TabShortcuts.Map(TabKey.W, true, false, false).Command);
        Assert.Equal(TabCommand.CloseTab, TabShortcuts.Map(TabKey.F4, true, false, false).Command);
        Assert.Equal(TabCommand.Next, TabShortcuts.Map(TabKey.Tab, true, false, false).Command);
        Assert.Equal(TabCommand.Previous, TabShortcuts.Map(TabKey.Tab, true, true, false).Command);
        Assert.Equal(TabCommand.Previous, TabShortcuts.Map(TabKey.PageUp, true, false, false).Command);
        Assert.Equal(TabCommand.Next, TabShortcuts.Map(TabKey.PageDown, true, false, false).Command);
        Assert.Equal(TabCommand.MoveLeft, TabShortcuts.Map(TabKey.PageUp, true, true, false).Command);
        Assert.Equal(TabCommand.MoveRight, TabShortcuts.Map(TabKey.PageDown, true, true, false).Command);
        Assert.Equal((TabCommand.GoTo, 1), TabShortcuts.Map(TabKey.D1, true, false, false));
        Assert.Equal((TabCommand.GoTo, 9), TabShortcuts.Map(TabKey.D9, true, false, false));
        Assert.Equal(TabCommand.None, TabShortcuts.Map(TabKey.T, false, false, false).Command);
        Assert.Equal(TabCommand.None, TabShortcuts.Map(TabKey.T, true, false, true).Command);
        Assert.Equal(TabCommand.None, TabShortcuts.Map(TabKey.Other, true, false, false).Command);
    }

    [Fact]
    public void Thumbs_InvalidatedWhenTheAddressChanges_NotForFragments()
    {
        Assert.True(TabThumbPolicy.Matches("https://Example.com/a?x=1", "https://example.com/a?x=1#top"));
        Assert.False(TabThumbPolicy.Matches("https://example.com/a", "https://example.com/b"));
        Assert.False(TabThumbPolicy.Matches(null, "https://example.com/"));
        Assert.False(TabThumbPolicy.Matches("", ""));
        Assert.True(TabThumbPolicy.InvalidateOnNavigation("https://a.com/", "https://b.com/"));
        Assert.False(TabThumbPolicy.InvalidateOnNavigation("https://a.com/p", "https://a.com/p#s"));
        Assert.True(TabThumbPolicy.InvalidateOnNavigation(null, "https://a.com/"));
    }

    [Fact]
    public void Thumbs_ThrottledSkippedWhenHiddenFreshOnDemand()
    {
        var now = new DateTime(2026, 1, 1, 12, 0, 0);
        Assert.Equal(TabThumbPolicy.Decision.Now, TabThumbPolicy.When(ThumbReason.Loaded, now, now.AddSeconds(-5), true, false, false, false).Decision);
        var later = TabThumbPolicy.When(ThumbReason.PageChanged, now, now.AddMilliseconds(-300), true, false, false, false);
        Assert.Equal(TabThumbPolicy.Decision.Later, later.Decision);
        Assert.Equal(TimeSpan.FromMilliseconds(700), later.Wait);
        Assert.Equal(TabThumbPolicy.Decision.Skip, TabThumbPolicy.When(ThumbReason.Loaded, now, DateTime.MinValue, false, false, false, false).Decision);
        Assert.Equal(TabThumbPolicy.Decision.Skip, TabThumbPolicy.When(ThumbReason.Overview, now, DateTime.MinValue, true, true, false, false).Decision);
        Assert.Equal(TabThumbPolicy.Decision.Skip, TabThumbPolicy.When(ThumbReason.Overview, now, DateTime.MinValue, true, false, true, false).Decision);
        Assert.Equal(TabThumbPolicy.Decision.Skip, TabThumbPolicy.When(ThumbReason.Preview, now, DateTime.MinValue, true, false, false, true).Decision);
        Assert.Equal(TabThumbPolicy.Decision.Now, TabThumbPolicy.When(ThumbReason.Overview, now, now.AddMilliseconds(-400), true, false, false, false).Decision);
        Assert.Equal(TabThumbPolicy.Decision.Skip, TabThumbPolicy.When(ThumbReason.Deactivated, now, now.AddMilliseconds(-100), true, false, false, false).Decision);
        Assert.Equal(TimeSpan.FromMilliseconds(800), TabThumbPolicy.Delay(ThumbReason.Loaded));
        Assert.Equal(TimeSpan.Zero, TabThumbPolicy.Delay(ThumbReason.Deactivated));
    }

    [Fact]
    public void Thumbs_BlankCaptureFromASwitchIsDropped()
    {
        int w = 32, h = 20, stride = w * 4;
        var flat = new byte[stride * h];
        for (int i = 0; i < flat.Length; i++) flat[i] = 255;
        Assert.True(TabThumbPolicy.LooksBlank(flat, stride, w, h));
        var page = (byte[])flat.Clone();
        for (int y = 0; y < h; y++) for (int x = 0; x < w / 2; x++) { int o = y * stride + x * 4; page[o] = 20; page[o + 1] = 40; page[o + 2] = 200; }
        Assert.False(TabThumbPolicy.LooksBlank(page, stride, w, h));
        Assert.False(TabThumbPolicy.Keep(ThumbReason.Deactivated, blank: true));
        Assert.True(TabThumbPolicy.Keep(ThumbReason.Loaded, blank: true)); // a white page is a white page
        Assert.True(TabThumbPolicy.Keep(ThumbReason.Deactivated, blank: false));
    }

    [Fact]
    public void Thumbs_CropTopCentreInCardShape()
    {
        Assert.Equal((400, 0, 800, 1000), TabThumbPolicy.Crop(1600, 1000));
        Assert.Equal((0, 0, 400, 500), TabThumbPolicy.Crop(400, 900));
        Assert.Equal((0, 0, 0, 0), TabThumbPolicy.Crop(0, 10));
    }

    [Fact]
    public void History_FollowsNewBackForwardAndReplace()
    {
        var h = new TabHistory();
        h.Navigated("a", TabHistory.Kind.New);
        h.Navigated("b", TabHistory.Kind.New);
        h.Navigated("c", TabHistory.Kind.New);
        Assert.Equal(new[] { "a", "b" }, h.Back);
        h.Navigated("b", TabHistory.Kind.BackOrForward);
        Assert.Equal("b", h.Current);
        Assert.Equal(new[] { "a" }, h.Back);
        h.Navigated("c", TabHistory.Kind.BackOrForward);
        Assert.Equal("c", h.Current);
        h.Navigated("b", TabHistory.Kind.Unknown); // pushState back (popstate)
        h.Navigated("d", TabHistory.Kind.New);     // forward entries go
        Assert.Equal(new[] { "a", "b" }, h.Back);
        h.Navigated("d", TabHistory.Kind.Reload);
        Assert.Equal(new[] { "a", "b" }, h.Back);
        h.Replaced("e");
        Assert.Equal("e", h.Current);
        Assert.Equal(new[] { "a", "b" }, h.Back);
        for (int i = 0; i < 40; i++) h.Navigated("p" + i, TabHistory.Kind.New);
        Assert.Equal(TabHistory.MaxBack, h.Back.Count);
        Assert.Equal(TabHistory.MaxBack, TabHistory.Combine(Enumerable.Range(0, 15).Select(i => "r" + i), h.Back).Count);
        Assert.Equal(new[] { "r", "x" }, TabHistory.Combine(new[] { "r" }, new[] { "x" }));
    }

    [Fact]
    public void Settings_TabLayoutAndSavedHistorySanitized()
    {
        var s = new AppSettings();
        Assert.Equal(BrowserTabLayout.Strip, s.Browser.TabLayout);
        s.Browser.TabLayout = (BrowserTabLayout)42;
        s.Browser.MutedSites = new() { " YouTube.com ", "youtube.com", "" };
        s.Browser.RecentlyClosed = new() { new SavedTab { Url = "https://a.com/", Position = 5000, BackUrls = new() { "javascript:alert(1)", "https://b.com/" } } };
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(BrowserTabLayout.Strip, s.Browser.TabLayout);
        Assert.Equal(new[] { "youtube.com" }, s.Browser.MutedSites);
        Assert.Equal(1000, s.Browser.RecentlyClosed[0].Position);
        Assert.Equal(new[] { "https://b.com/" }, s.Browser.RecentlyClosed[0].BackUrls);
    }
}
