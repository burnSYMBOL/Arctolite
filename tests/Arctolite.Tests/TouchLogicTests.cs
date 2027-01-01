using Arctolite.UI;

namespace Arctolite.Tests;

public class PressHoldTrackerTests
{
    [Fact]
    public void StillFingerFiresOnceAfterHoldTime()
    {
        var t = new PressHoldTracker(500, 10);
        t.Down(100, 100, 0);
        Assert.False(t.Tick(499));
        Assert.True(t.Tick(500));
        Assert.False(t.Tick(900)); // only once
        Assert.Equal(PressHoldState.Held, t.State);
        Assert.Equal(PressHoldEnd.Held, t.Up());
        Assert.Equal(PressHoldState.Idle, t.State);
    }

    [Fact]
    public void QuickLiftIsATap()
    {
        var t = new PressHoldTracker();
        t.Down(10, 10, 1000);
        Assert.False(t.Move(14, 13)); // within the slop
        Assert.False(t.Tick(1200));
        Assert.Equal(PressHoldEnd.Tap, t.Up());
    }

    [Fact]
    public void MovingPastSlopCancelsAndNeverFires()
    {
        var t = new PressHoldTracker(500, 10);
        t.Down(0, 0, 0);
        Assert.True(t.Move(8, 8)); // 11.3 px
        Assert.False(t.Move(30, 30)); // already cancelled
        Assert.False(t.Tick(2000));
        Assert.Equal(PressHoldEnd.Cancelled, t.Up());
    }

    [Fact]
    public void CancelAndSecondDownAreHandled()
    {
        var t = new PressHoldTracker();
        Assert.Equal(PressHoldEnd.None, t.Up());
        t.Down(0, 0, 0);
        t.Down(50, 50, 400); // a second finger doesn't restart the press
        Assert.True(t.Tick(500));
        t.Up();
        t.Down(0, 0, 1000);
        t.Cancel();
        Assert.False(t.Tick(5000));
        Assert.Equal(PressHoldEnd.Cancelled, t.Up());
        t.Down(0, 0, 6000); // ready again
        Assert.True(t.Tick(6500));
    }
}

public class WheelScrollTests
{
    [Fact]
    public void WheelOverSidewaysStripScrollsSideways()
    {
        // Wheel down (negative delta) shows what's to the right.
        var d = WheelScroll.Vertical(-120, false, 0, 400, 0, insideVerticalList: false);
        Assert.Equal(WheelAction.Sideways, d.Action);
        Assert.Equal(120, d.Offset);
        d = WheelScroll.Vertical(120, false, 200, 400, 0, false);
        Assert.Equal(80, d.Offset);
    }

    [Fact]
    public void AtTheEndTheWheelGoesOn()
    {
        Assert.Equal(WheelAction.Default, WheelScroll.Vertical(-120, false, 400, 400, 0, false).Action);
        Assert.Equal(WheelAction.Default, WheelScroll.Vertical(120, false, 0, 400, 0, false).Action);
        // Partly past the end: clamps.
        Assert.Equal(400, WheelScroll.Vertical(-120, false, 350, 400, 0, false).Offset);
    }

    [Fact]
    public void StripInsideTheChatLeavesTheWheelToTheChat()
    {
        Assert.Equal(WheelAction.Outer, WheelScroll.Vertical(-120, false, 0, 400, 0, insideVerticalList: true).Action);
        // ...but Shift+wheel still scrolls it sideways.
        var d = WheelScroll.Vertical(-120, true, 0, 400, 0, insideVerticalList: true);
        Assert.Equal(WheelAction.Sideways, d.Action);
        Assert.Equal(120, d.Offset);
    }

    [Fact]
    public void VerticalListsAndNonScrollingAreasAreLeftAlone()
    {
        Assert.Equal(WheelAction.Default, WheelScroll.Vertical(-120, false, 0, 0, 900, false).Action);
        Assert.Equal(WheelAction.Default, WheelScroll.Vertical(-120, false, 0, 300, 900, false).Action); // 2-D: vertical first
        Assert.Equal(WheelAction.Default, WheelScroll.Vertical(-120, true, 0, 0, 900, false).Action); // Shift, nothing sideways
        Assert.Equal(WheelAction.Default, WheelScroll.Vertical(0, true, 0, 300, 0, false).Action);
    }

    [Fact]
    public void WheelOverAnInnerVerticalListIsTheListsOwn()
    {
        // Files' column view: the columns strip scrolls sideways, each column up and down; the wheel over a column scrolls it.
        Assert.Equal(WheelAction.Default, WheelScroll.Vertical(-120, false, 0, 800, 0, false, overInnerVerticalList: true).Action);
        Assert.Equal(WheelAction.Default, WheelScroll.Vertical(-120, false, 0, 800, 0, true, overInnerVerticalList: true).Action);
        // Shift+wheel still moves the columns sideways.
        var d = WheelScroll.Vertical(-120, true, 0, 800, 0, false, overInnerVerticalList: true);
        Assert.Equal(WheelAction.Sideways, d.Action);
        Assert.Equal(120, d.Offset);
        // Between the columns (no inner list under the pointer): sideways as before.
        Assert.Equal(WheelAction.Sideways, WheelScroll.Vertical(-120, false, 0, 800, 0, false).Action);
    }

    [Fact]
    public void HorizontalWheelFollowsTheSwipe()
    {
        Assert.Equal(30, WheelScroll.Horizontal(30, 0, 500));
        Assert.Equal(470, WheelScroll.Horizontal(-30, 500, 500));
        Assert.Equal(500, WheelScroll.Horizontal(120, 450, 500));
        Assert.Null(WheelScroll.Horizontal(30, 500, 500)); // already at the right end: a parent may have it
        Assert.Null(WheelScroll.Horizontal(-30, 0, 500));
        Assert.Null(WheelScroll.Horizontal(30, 0, 0));
    }

    [Fact]
    public void MessageParamsAreSigned()
    {
        short neg = -120;
        long wParam = (long)(ushort)neg << 16;
        Assert.Equal(-120, WheelScroll.DeltaFromWParam(wParam));
        Assert.Equal(240, WheelScroll.DeltaFromWParam(240L << 16 | 0x0008));
        short y = -50, x = -1200;
        long lParam = ((long)(ushort)y << 16) | (ushort)x;
        Assert.Equal((-1200, -50), WheelScroll.PointFromLParam(lParam));
        Assert.Equal((800, 600), WheelScroll.PointFromLParam(600L << 16 | 800));
    }

    [Fact]
    public void ComposerFoldsChipsOnNarrowWindows()
    {
        Assert.True(ComposerChipLayout.Compact(340));
        Assert.False(ComposerChipLayout.Compact(760));
        Assert.False(ComposerChipLayout.Compact(0)); // not laid out yet
    }
}
