using Arctolite.Core.Visibility;

namespace Arctolite.Tests;

public class WindowListModelTests
{
    sealed record W(string Title, string Exe);

    static WindowListModel<W> Make(params (long h, string t, bool top)[] z)
    {
        var m = new WindowListModel<W>();
        m.Reset(z.Select(x => (x.h, new W(x.t, "a.exe"), x.top)));
        return m;
    }

    static string Order(WindowListModel<W> m) => string.Join(",", m.Snapshot().Select(w => w.Title));

    [Fact]
    public void Reset_KeepsEnumWindowsOrder_AndReportsOnlyRealChanges()
    {
        var m = Make((1, "a", false), (2, "b", false), (3, "c", false));
        Assert.Equal("a,b,c", Order(m));
        long v = m.Version;
        Assert.False(m.Reset(new[] { (1L, new W("a", "a.exe"), false), (2L, new W("b", "a.exe"), false), (3L, new W("c", "a.exe"), false) }));
        Assert.Equal(v, m.Version);
        Assert.True(m.Reset(new[] { (2L, new W("b", "a.exe"), false), (1L, new W("a", "a.exe"), false) }));
        Assert.Equal("b,a", Order(m));
        Assert.True(m.Version > v);
    }

    [Fact]
    public void Reset_IgnoresDuplicateHandles()
    {
        var m = new WindowListModel<W>();
        m.Reset(new[] { (1L, new W("a", "x"), false), (1L, new W("a2", "x"), false) });
        Assert.Equal("a", Order(m));
    }

    [Fact]
    public void Foreground_MovesToFront_WithinItsBand()
    {
        var m = Make((9, "pip", true), (1, "a", false), (2, "b", false), (3, "c", false));
        Assert.Equal(WindowListAction.ChangedAndEvaluate, m.Note(WinChange.Foreground, 3));
        Assert.Equal("pip,c,a,b", Order(m)); // always-on-top stays first, as in EnumWindows
        Assert.Equal(WindowListAction.Evaluate, m.Note(WinChange.Foreground, 3)); // already in front: no reorder
        Assert.Equal(WindowListAction.Evaluate, m.Note(WinChange.Foreground, 42)); // unknown: look at it
        Assert.Equal("pip,c,a,b", Order(m));
    }

    [Fact]
    public void Destroyed_RemovesAtOnce_UnknownIsNoop()
    {
        var m = Make((1, "a", false), (2, "b", false));
        Assert.Equal(WindowListAction.Changed, m.Note(WinChange.Destroyed, 1));
        Assert.Equal("b", Order(m));
        Assert.Equal(WindowListAction.None, m.Note(WinChange.Destroyed, 77));
    }

    [Theory]
    [InlineData(WinChange.Created)]
    [InlineData(WinChange.Shown)]
    [InlineData(WinChange.Hidden)]
    [InlineData(WinChange.NameChanged)]
    [InlineData(WinChange.Cloaked)]
    [InlineData(WinChange.Uncloaked)]
    [InlineData(WinChange.MinimizeStart)]
    [InlineData(WinChange.MinimizeEnd)]
    public void OtherChanges_AskForAReevaluation_WithoutTouchingTheList(WinChange c)
    {
        var m = Make((1, "a", false), (2, "b", false));
        long v = m.Version;
        Assert.Equal(WindowListAction.Evaluate, m.Note(c, 2));
        Assert.Equal(v, m.Version);
    }

    [Fact]
    public void Set_AddsNewWindowsInFront_UpdatesAndRemoves()
    {
        var m = Make((9, "pip", true), (1, "a", false));
        Assert.True(m.Set(5, new W("new", "n.exe")));
        Assert.Equal("pip,new,a", Order(m));
        long v = m.Version;
        Assert.False(m.Set(5, new W("new", "n.exe"))); // same values: no change
        Assert.Equal(v, m.Version);
        Assert.True(m.Set(5, new W("renamed", "n.exe"))); // title change keeps position
        Assert.Equal("pip,renamed,a", Order(m));
        Assert.True(m.Set(5, null)); // hidden / cloaked / untitled → not listed
        Assert.Equal("pip,a", Order(m));
        Assert.False(m.Set(5, null));
    }

    [Fact]
    public void Set_TopmostChange_MovesBetweenBands()
    {
        var m = Make((1, "a", false), (2, "b", false));
        Assert.True(m.Set(2, new W("b", "a.exe"), topmost: true));
        Assert.Equal("b,a", Order(m));
        Assert.True(m.Set(2, new W("b", "a.exe"), topmost: false));
        Assert.Equal("b,a", Order(m)); // front of the normal band
        m.Touch(1);
        Assert.Equal("a,b", Order(m));
    }

    [Fact]
    public void IncrementalUpdates_MatchAFreshEnumeration()
    {
        // Simulated desktop: windows open, get titles, activate, minimise to another desktop (cloak), close.
        var m = Make((1, "Mail", false), (2, "Notes", false));
        m.Note(WinChange.Created, 3); m.Set(3, null);               // created without a title: not listed yet
        m.Note(WinChange.NameChanged, 3); m.Set(3, new W("Browser", "a.exe"));
        m.Note(WinChange.Foreground, 3);
        m.Note(WinChange.Foreground, 2);
        m.Note(WinChange.Cloaked, 1); m.Set(1, null);
        m.Note(WinChange.Destroyed, 3);
        // What EnumWindows would now give: Notes on top, Mail cloaked (skipped), Browser gone.
        var fresh = new WindowListModel<W>();
        fresh.Reset(new[] { (2L, new W("Notes", "a.exe"), false) });
        Assert.Equal(Order(fresh), Order(m));
        Assert.False(m.Reset(new[] { (2L, new W("Notes", "a.exe"), false) })); // a safety resync finds nothing to fix
    }

    [Fact]
    public void Classify_OnlyWholeWindows()
    {
        Assert.Equal(WinChange.Created, WinEventIds.Classify(WinEventIds.EVENT_OBJECT_CREATE, 0, 0));
        Assert.Equal(WinChange.Destroyed, WinEventIds.Classify(WinEventIds.EVENT_OBJECT_DESTROY, 0, 0));
        Assert.Equal(WinChange.NameChanged, WinEventIds.Classify(WinEventIds.EVENT_OBJECT_NAMECHANGE, 0, 0));
        Assert.Equal(WinChange.Foreground, WinEventIds.Classify(WinEventIds.EVENT_SYSTEM_FOREGROUND, 0, 0));
        Assert.Equal(WinChange.Uncloaked, WinEventIds.Classify(WinEventIds.EVENT_OBJECT_UNCLOAKED, 0, 0));
        Assert.Null(WinEventIds.Classify(WinEventIds.EVENT_OBJECT_NAMECHANGE, -4 /* OBJID_CLIENT */, 0));
        Assert.Null(WinEventIds.Classify(WinEventIds.EVENT_OBJECT_NAMECHANGE, 0, 7)); // a child element
        Assert.Null(WinEventIds.Classify(WinEventIds.EVENT_OBJECT_LOCATIONCHANGE, 0, 0));
    }
}

public class BurstCoalescerTests
{
    [Fact]
    public void Burst_BecomesOneBatch_DueAfterQuiet()
    {
        var c = new BurstCoalescer<long>(100, 400);
        Assert.Null(c.DueAt);
        Assert.Equal(100, c.Add(1, 0));
        Assert.Equal(130, c.Add(2, 30));
        Assert.Equal(150, c.Add(1, 50)); // duplicate: once in the batch
        Assert.False(c.IsDue(149));
        Assert.Empty(c.TakeIfDue(149));
        Assert.True(c.IsDue(150));
        Assert.Equal(new long[] { 1, 2 }, c.TakeIfDue(150));
        Assert.Equal(0, c.Pending);
        Assert.Null(c.DueAt);
    }

    [Fact]
    public void SteadyStream_StillFlushesByMaxDelay()
    {
        var c = new BurstCoalescer<int>(100, 400);
        long due = 0;
        for (int t = 0; t <= 1000; t += 50) { due = c.Add(t % 3, t); if (t >= 400) break; }
        Assert.Equal(400, due); // capped at first + max delay, although events keep coming
        Assert.True(c.IsDue(400));
        var batch = c.TakeIfDue(400);
        Assert.Equal(new[] { 0, 2, 1 }, batch);
        // The next item starts a new burst.
        Assert.Equal(510, c.Add(5, 410));
    }

    [Fact]
    public void TakeAll_DrainsEvenIfNotDue()
    {
        var c = new BurstCoalescer<string>(1000, 5000);
        c.Add("a", 0); c.Add("b", 1);
        Assert.Equal(new[] { "a", "b" }, c.TakeAll());
        Assert.Empty(c.TakeAll());
    }

    [Fact]
    public void StormOf500Events_IsOneBatchOfDistinctWindows()
    {
        var c = new BurstCoalescer<long>(120, 450);
        for (int i = 0; i < 500; i++) c.Add(i % 7, i / 10); // 500 events in 50 ms over 7 windows
        Assert.False(c.IsDue(100));
        var batch = c.TakeIfDue(169);
        Assert.Equal(7, batch.Count);
    }
}

public class ProcessWatchLogicTests
{
    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.YourPhone_1\PhoneExperienceHost.exe", true)]
    [InlineData(@"c:\x\phoneexperiencehost.EXE", true)]
    [InlineData(@"C:\x\YourPhone.exe", true)]
    [InlineData(@"C:\x\YourPhoneServer.exe", false)]
    [InlineData(@"PhoneExperienceHost", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void Matches_ByFileName(string? path, bool expected)
        => Assert.Equal(expected, ProcessWatchLogic.Matches(path, new[] { "PhoneExperienceHost", "YourPhone" }));

    [Fact]
    public void RescanInterval_RareOnlyWhileExitIsSignalled()
    {
        var idle = TimeSpan.FromSeconds(15);
        Assert.Equal(idle, ProcessWatchLogic.RescanInterval(running: false, exitSignalled: true, idle));
        Assert.Equal(idle, ProcessWatchLogic.RescanInterval(running: true, exitSignalled: false, idle));
        Assert.True(ProcessWatchLogic.RescanInterval(running: true, exitSignalled: true, idle) >= TimeSpan.FromMinutes(5));
    }
}
