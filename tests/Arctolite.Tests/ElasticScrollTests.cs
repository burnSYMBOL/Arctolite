using Arctolite.Core.Layout;
using Xunit;

namespace Arctolite.Tests;

public class ElasticScrollTests
{
    [Fact]
    public void Small_movements_are_not_a_scroll_yet()
    {
        Assert.Equal(PanAxis.Undecided, ElasticScroll.Decide(3, 5));
        Assert.Equal(PanAxis.Undecided, ElasticScroll.Decide(7.9, -7.9));
        Assert.Equal(PanAxis.Vertical, ElasticScroll.Decide(2, -9));
        Assert.Equal(PanAxis.Horizontal, ElasticScroll.Decide(-14, 6)); // Home's page swipe / promoted to the widget
        Assert.Equal(PanAxis.Undecided, ElasticScroll.Decide(double.NaN, 40));
    }

    [Fact]
    public void Rubber_band_resists_more_the_further_it_goes()
    {
        double d = 600;
        double a = ElasticScroll.Rubber(50, d), b = ElasticScroll.Rubber(100, d), c = ElasticScroll.Rubber(1000, d);
        Assert.InRange(a, 20, 50);
        Assert.True(b > a && b - a < a);   // less extra for the second 50
        Assert.True(c < d);                 // never reaches the viewport size
        Assert.Equal(-a, ElasticScroll.Rubber(-50, d), 6);
        Assert.Equal(0, ElasticScroll.Rubber(0, d));
    }

    [Fact]
    public void Display_is_raw_inside_and_rubber_or_clamped_outside()
    {
        Assert.Equal(120, ElasticScroll.Display(120, 400, 600, elastic: true));
        Assert.True(ElasticScroll.Display(-80, 400, 600, true) is < 0 and > -80);
        Assert.True(ElasticScroll.Display(480, 400, 600, true) is > 400 and < 480);
        // Reduce motion: no bounce, just a stop at the ends.
        Assert.Equal(0, ElasticScroll.Display(-80, 400, 600, elastic: false));
        Assert.Equal(400, ElasticScroll.Display(480, 400, 600, elastic: false));
        // Content that fits: max 0, still rubber-bands only when elastic.
        Assert.Equal(0, ElasticScroll.Display(30, 0, 600, false));
    }

    [Fact]
    public void Fling_stops_inside_or_bounces_at_the_ends()
    {
        var (t, hit) = ElasticScroll.Fling(100, 300, 1000);
        Assert.False(hit);
        Assert.Equal(100 + 300 * ElasticScroll.FlingTau, t, 6);
        Assert.Equal((1000d, true), ElasticScroll.Fling(900, 3000, 1000));
        Assert.Equal((0d, true), ElasticScroll.Fling(50, -3000, 1000));
        // Released while pulled past an end: springs back there.
        Assert.Equal((0d, true), ElasticScroll.Fling(-40, 0, 1000));
        Assert.Equal((1000d, true), ElasticScroll.Fling(1030, 0, 1000));
        Assert.Equal((200d, false), ElasticScroll.Fling(200, 0, 1000));
    }

    [Fact]
    public void Wheel_down_scrolls_towards_the_end()
    {
        Assert.Equal(48, ElasticScroll.WheelDelta(-120), 6);
        Assert.Equal(-24, ElasticScroll.WheelDelta(60), 6);
    }

    [Fact]
    public void Edges_fade_only_where_content_is_cut_off()
    {
        Assert.Equal((false, true), ElasticScroll.Clipped(0, 300));
        Assert.Equal((true, true), ElasticScroll.Clipped(150, 300));
        Assert.Equal((true, false), ElasticScroll.Clipped(300, 300));
        Assert.Equal((false, false), ElasticScroll.Clipped(0, 0));
    }

    [Fact]
    public void Widget_layer_keeps_clear_of_the_bottom_window_bar_only()
    {
        Assert.Equal(48, WidgetColumnSpace.Base(48));
        Assert.Equal(WidgetColumnSpace.MinBottom, WidgetColumnSpace.Base(0));
        Assert.Equal(WidgetColumnSpace.MinBottom, WidgetColumnSpace.Base(double.NaN));
    }

    // A 1920 x 1000 area; a small centred dock 760..1160, top at 900; left column 10..340, right column 1580..1910.
    static readonly LayoutBox SmallDock = new(760, 900, 1160, 990);

    [Fact]
    public void Column_beside_a_small_dock_runs_to_the_bottom()
    {
        Assert.Equal(0, WidgetColumnSpace.BottomInset(10, 340, 1000, new[] { SmallDock }));
        Assert.Equal(0, WidgetColumnSpace.BottomInset(1580, 1910, 1000, new[] { SmallDock }));
    }

    [Fact]
    public void Column_over_the_dock_stops_a_gap_above_it()
    {
        var wide = new LayoutBox(200, 900, 1720, 990);
        Assert.Equal(1000 - 900 + WidgetColumnSpace.Gap, WidgetColumnSpace.BottomInset(10, 340, 1000, new[] { wide }));
        Assert.Equal(1000 - 900 + 5, WidgetColumnSpace.BottomInset(10, 340, 1000, new[] { wide }, gap: 5));
    }

    [Fact]
    public void Near_misses_count_within_the_gap_only()
    {
        // Dock starts 8 px right of the column: within the 12 px gap, so the column stops.
        Assert.Equal(112, WidgetColumnSpace.BottomInset(10, 340, 1000, new[] { new LayoutBox(348, 900, 900, 990) }));
        // Exactly the gap away: clear.
        Assert.Equal(0, WidgetColumnSpace.BottomInset(10, 340, 1000, new[] { new LayoutBox(352, 900, 900, 990) }));
        // From the left side too.
        Assert.Equal(112, WidgetColumnSpace.BottomInset(1580, 1910, 1000, new[] { new LayoutBox(1000, 900, 1570, 990) }));
        Assert.Equal(0, WidgetColumnSpace.BottomInset(1580, 1910, 1000, new[] { new LayoutBox(1000, 900, 1568, 990) }));
    }

    [Fact]
    public void The_highest_overlapping_obstacle_wins()
    {
        var dock = new LayoutBox(100, 900, 1800, 990);
        var search = new LayoutBox(300, 820, 1600, 880); // above the dock
        var farSearch = new LayoutBox(800, 700, 1100, 760); // higher still, but only in the middle
        var all = new[] { dock, search, farSearch };
        Assert.Equal(1000 - 820 + 12, WidgetColumnSpace.BottomInset(10, 340, 1000, all));
        Assert.Equal(1000 - 900 + 12, WidgetColumnSpace.BottomInset(10, 200, 1000, all));
        Assert.Equal(0, WidgetColumnSpace.BottomInset(10, 80, 1000, all));
    }

    [Fact]
    public void Bad_or_outside_obstacles_are_ignored_and_the_result_is_clamped()
    {
        var bad = new[]
        {
            new LayoutBox(double.NaN, 900, 400, 990), new LayoutBox(0, 900, 0, 990), // not finite / empty
            new LayoutBox(0, 1000, 400, 1060), // wholly below the area (the window bar)
        };
        Assert.Equal(0, WidgetColumnSpace.BottomInset(10, 340, 1000, bad));
        Assert.Equal(0, WidgetColumnSpace.BottomInset(10, 340, 1000, null));
        Assert.Equal(0, WidgetColumnSpace.BottomInset(10, 340, 1000, Array.Empty<LayoutBox>()));
        // A column with no width, or no area: nothing to keep clear.
        Assert.Equal(0, WidgetColumnSpace.BottomInset(340, 340, 1000, new[] { SmallDock }));
        Assert.Equal(0, WidgetColumnSpace.BottomInset(760, 900, 0, new[] { SmallDock }));
        // An obstacle reaching above the area: the column gets no height, never a negative one.
        Assert.Equal(1000, WidgetColumnSpace.BottomInset(10, 340, 1000, new[] { new LayoutBox(0, -50, 400, 990) }));
    }

    [Fact]
    public void Small_changes_are_not_applied()
    {
        Assert.False(WidgetColumnSpace.Changed(112, 112.3));
        Assert.True(WidgetColumnSpace.Changed(112, 0));
        Assert.True(WidgetColumnSpace.Changed(double.NaN, 0));
        Assert.False(WidgetColumnSpace.Changed(double.NaN, double.NaN));
    }
}
