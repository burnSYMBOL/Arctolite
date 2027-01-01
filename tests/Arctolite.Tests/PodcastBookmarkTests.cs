using Arctolite.Core.Apps.Podcasts;

namespace Arctolite.Tests;

public class PodcastBookmarkTests
{
    [Fact]
    public void Add_DoesNotDuplicateTheSameMoment()
    {
        var l = new BookmarkList();
        var (a, added) = l.Add("e1", "p1", 100, "Ep", "Show");
        Assert.True(added);
        var (b, again) = l.Add("e1", "p1", 101.5, "Ep", "Show", "a note");
        Assert.False(again);
        Assert.Same(a, b);
        Assert.Equal("a note", a.Note);
        Assert.True(l.Add("e1", "p1", 200, "Ep", "Show").added);
        Assert.True(l.Add("e2", "p1", 100, "Ep2", "Show").added);
        Assert.Equal(3, l.Items.Count);
    }

    [Fact]
    public void Lists_PerEpisodeAndShow()
    {
        var l = new BookmarkList();
        var t = DateTimeOffset.UtcNow;
        l.Add("e1", "p1", 300, "Ep1", "S1", now: t);
        l.Add("e1", "p1", 10, "Ep1", "S1", now: t.AddMinutes(1));
        l.Add("e2", "p1", 5, "Ep2", "S1", now: t.AddMinutes(5));
        l.Add("e3", "p2", 5, "Ep3", "S2", now: t.AddMinutes(2));
        Assert.Equal(new[] { 10.0, 300.0 }, l.ForEpisode("e1").Select(b => b.Position));
        var show = l.Grouped("p1");
        Assert.Equal(new[] { "e2", "e1" }, show.Select(g => g.episodeId));
        Assert.Equal(3, l.Grouped().Count);
        Assert.Equal(3, l.CountFor("p1"));
        Assert.Equal(1, l.RemoveShow("p2"));
        Assert.Equal(3, l.CountFor());
    }

    [Fact]
    public void EditDeleteRestoreAndSearch()
    {
        var l = new BookmarkList();
        var (b, _) = l.Add("e1", "p1", 60, "Interview", "Tech Show");
        Assert.True(l.Update(b.Id, "  great quote ", 75));
        Assert.Equal("great quote", b.Note);
        Assert.Equal(75, b.Position);
        Assert.Single(l.Search("quote"));
        Assert.Single(l.Search("tech interview"));
        Assert.Empty(l.Search("cooking"));
        Assert.True(l.Remove(b.Id));
        Assert.Empty(l.Items);
        l.Restore(b);
        Assert.Single(l.Items);
        Assert.True(l.Update(b.Id, "   "));
        Assert.Null(b.Note);
    }

    [Theory]
    [InlineData("1:02:03", 3723)]
    [InlineData("62:03", 3723)]
    [InlineData("3:05", 185)]
    [InlineData("45", 45)]
    public void ParseClock_Reads(string text, double seconds) => Assert.Equal(seconds, BookmarkList.ParseClock(text));

    [Theory]
    [InlineData("1:75")]
    [InlineData("abc")]
    [InlineData("1:2:3:4")]
    [InlineData("-5")]
    public void ParseClock_Rejects(string text) => Assert.Null(BookmarkList.ParseClock(text));
}
