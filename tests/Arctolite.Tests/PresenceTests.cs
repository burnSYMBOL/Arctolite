using Arctolite.Core.Visibility;
using Xunit;

namespace Arctolite.Tests;

public class PresenceTests
{
    static readonly PresenceFacts Normal = new();

    [Fact]
    public void A_normal_window_is_seen()
    {
        Assert.True(PresencePolicy.IsSeen(Normal));
        Assert.Null(PresencePolicy.WhyUnseen(Normal));
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("minimised")]
    [InlineData("cloaked")]
    [InlineData("covered")]
    [InlineData("display")]
    [InlineData("locked")]
    public void Each_reason_hides_the_window(string what)
    {
        var f = what switch
        {
            "hidden" => Normal with { Shown = false },
            "minimised" => Normal with { Minimized = true },
            "cloaked" => Normal with { Cloaked = true },
            "covered" => Normal with { Covered = true },
            "display" => Normal with { DisplayOff = true },
            _ => Normal with { SessionLocked = true },
        };
        Assert.False(PresencePolicy.IsSeen(f));
        Assert.NotNull(PresencePolicy.WhyUnseen(f));
    }

    [Fact]
    public void Compatibility_rendering_never_pauses()
    {
        var f = new PresenceFacts { Shown = false, Minimized = true, Cloaked = true, Covered = true, DisplayOff = true, SessionLocked = true, Compatibility = true };
        Assert.True(PresencePolicy.IsSeen(f));
    }

    [Fact]
    public void Lock_and_display_win_over_window_reasons()
    {
        Assert.Equal(PresencePolicy.LockedReason, PresencePolicy.WhyUnseen(new() { SessionLocked = true, Minimized = true }));
        Assert.Equal(PresencePolicy.DisplayOffReason, PresencePolicy.WhyUnseen(new() { DisplayOff = true, Covered = true }));
    }

    [Fact]
    public void Elements_run_only_when_loaded_visible_and_seen()
    {
        Assert.True(PresencePolicy.ShouldRun(true, true, true));
        Assert.False(PresencePolicy.ShouldRun(false, true, true));
        Assert.False(PresencePolicy.ShouldRun(true, false, true));
        Assert.False(PresencePolicy.ShouldRun(true, true, false));
    }

    static readonly ScreenRect Win = new(100, 100, 500, 400);

    [Fact]
    public void One_big_window_covers()
    {
        Assert.True(CoverGeometry.FullyCovered(Win, [new(0, 0, 1920, 1080)]));
        Assert.True(CoverGeometry.FullyCovered(Win, [new(100, 100, 500, 400)]));
    }

    [Fact]
    public void A_sliver_left_uncovered_is_seen()
    {
        Assert.False(CoverGeometry.FullyCovered(Win, [new(101, 100, 500, 400)]));
        Assert.False(CoverGeometry.FullyCovered(Win, [new(100, 100, 500, 399)]));
        Assert.False(CoverGeometry.FullyCovered(Win, []));
    }

    [Fact]
    public void Several_windows_together_cover()
    {
        // Left half, right half split in top and bottom quarters.
        ScreenRect[] parts = [new(0, 0, 300, 1000), new(300, 0, 600, 250), new(290, 250, 700, 1000)];
        Assert.True(CoverGeometry.FullyCovered(Win, parts));
        Assert.False(CoverGeometry.FullyCovered(Win, parts[..2]));
    }

    [Fact]
    public void A_hole_in_the_middle_is_seen()
    {
        ScreenRect[] ring = [new(0, 0, 1000, 200), new(0, 300, 1000, 1000), new(0, 0, 250, 1000), new(260, 0, 1000, 1000)];
        Assert.False(CoverGeometry.FullyCovered(Win, ring));
    }

    [Fact]
    public void Empty_target_and_too_many_windows_say_not_covered()
    {
        Assert.False(CoverGeometry.FullyCovered(new(0, 0, 0, 0), [new(0, 0, 10, 10)]));
        var many = Enumerable.Range(0, CoverGeometry.MaxWindows + 1).Select(_ => new ScreenRect(0, 0, 1, 1)).Append(new(0, 0, 9999, 9999));
        Assert.False(CoverGeometry.FullyCovered(Win, many));
    }

    [Fact]
    public void Subtract_leaves_the_outside_pieces()
    {
        var into = new List<ScreenRect>();
        CoverGeometry.Subtract(new(0, 0, 10, 10), new(2, 2, 8, 8), into);
        Assert.Equal(4, into.Count);
        Assert.Equal(100 - 36, into.Sum(r => (r.Right - r.Left) * (r.Bottom - r.Top)));
        into.Clear();
        CoverGeometry.Subtract(new(0, 0, 10, 10), new(20, 20, 30, 30), into);
        Assert.Single(into);
    }

    [Theory]
    [InlineData(true, false, false, false, false, true)]
    [InlineData(false, false, false, false, false, false)]
    [InlineData(true, true, false, false, false, false)]
    [InlineData(true, false, true, false, false, false)]
    [InlineData(true, false, false, true, false, false)]
    [InlineData(true, false, false, false, true, false)]
    public void Only_opaque_shown_windows_occlude(bool visible, bool min, bool cloaked, bool layered, bool transparent, bool expect) =>
        Assert.Equal(expect, CoverGeometry.Occludes(visible, min, cloaked, layered, transparent));

    [Fact]
    public void Latch_resumes_only_what_the_code_wanted()
    {
        var l = new RunLatch();
        Assert.False(l.Running);
        Assert.True(l.Want(true));
        Assert.True(l.Running);
        Assert.True(l.SetSeen(false));
        Assert.False(l.Running);
        Assert.False(l.Want(true));          // started while unseen: still paused
        Assert.True(l.SetSeen(true));
        Assert.True(l.IsResume(wasSeen: false));
        Assert.True(l.Running);

        l.SetSeen(false);
        l.Want(false);                        // the code stopped it while hidden
        Assert.False(l.SetSeen(true));        // so showing doesn't start it
        Assert.False(l.Running);
        Assert.False(l.IsResume(wasSeen: false));
    }
}
