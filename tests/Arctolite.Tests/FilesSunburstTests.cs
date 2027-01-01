using Arctolite.Core.Files;

namespace Arctolite.Tests;

public class SunburstTests
{
    static StorageNode N(string name, long size, params StorageNode[] kids)
    {
        var n = new StorageNode { Name = name, Path = name, IsFolder = kids.Length > 0, Size = size };
        foreach (var k in kids) { k.Parent = n; n.Children.Add(k); }
        return n;
    }

    [Fact]
    public void Slices_share_the_circle_by_size_and_nest()
    {
        var root = N("root", 400, N("big", 300, N("a", 150), N("b", 150)), N("small", 100));
        var segs = Sunburst.Layout(root);
        var big = segs.Single(s => s.Node.Name == "big");
        Assert.Equal((1, 0.0, 270.0), (big.Ring, big.Start, big.Sweep));
        var small = segs.Single(s => s.Node.Name == "small");
        Assert.Equal(270, small.Start, 6);
        var b = segs.Single(s => s.Node.Name == "b");
        Assert.Equal((2, 135.0, 135.0), (b.Ring, b.Start, b.Sweep));
    }

    [Fact]
    public void Thin_slices_and_deep_rings_are_left_out()
    {
        var root = N("root", 100_000, N("huge", 99_999, N("deep", 99_999, N("deeper", 99_999, N("deepest", 99_999, N("x", 99_999))))), N("tiny", 1));
        var segs = Sunburst.Layout(root, rings: 3);
        Assert.DoesNotContain(segs, s => s.Node.Name == "tiny");
        Assert.Equal(3, segs.Max(s => s.Ring));
    }

    [Fact]
    public void Angles_and_hit_testing()
    {
        Assert.Equal(0, Sunburst.AngleOf(0, -10), 6);   // straight up
        Assert.Equal(90, Sunburst.AngleOf(10, 0), 6);   // right
        Assert.Equal(180, Sunburst.AngleOf(0, 10), 6);  // down
        Assert.Equal(270, Sunburst.AngleOf(-10, 0), 6); // left
        var (x, y) = Sunburst.Point(100, 100, 50, 90);
        Assert.Equal((150.0, 100.0), (Math.Round(x, 6), Math.Round(y, 6)));

        var root = N("root", 400, N("big", 300, N("a", 150), N("b", 150)), N("small", 100));
        var segs = Sunburst.Layout(root);
        Assert.Equal(0, Sunburst.RingAt(20, 40, 30, 4));
        Assert.Equal(-1, Sunburst.RingAt(200, 40, 30, 4));
        Assert.Equal("big", Sunburst.HitTest(segs, 50, 0, 40, 30, 4)?.Node.Name);        // ring 1, right (90°)
        Assert.Equal("small", Sunburst.HitTest(segs, -50, -10, 40, 30, 4)?.Node.Name);   // ring 1, upper left (~281°)
        Assert.Equal("b", Sunburst.HitTest(segs, 10, 80, 40, 30, 4)?.Node.Name);         // ring 2, lower (~173°)
        Assert.Null(Sunburst.HitTest(segs, -80, -10, 40, 30, 4));                         // ring 2 above "small": nothing
    }
}
