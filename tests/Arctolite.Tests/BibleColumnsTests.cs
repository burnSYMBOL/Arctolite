using Arctolite.Core.Apps.Bible;

namespace Arctolite.Tests;

public class BibleColumnsTests
{
    [Fact]
    public void Count_follows_the_setting_and_the_window()
    {
        // Auto: one in portrait, two in a landscape window, three only when very wide.
        Assert.Equal(1, BibleColumns.Count(0, 800, 1200, 21, false));
        Assert.Equal(2, BibleColumns.Count(0, 1500, 900, 21, false));
        Assert.Equal(3, BibleColumns.Count(0, 2600, 1300, 21, false));
        // Asked for: honoured while the columns fit.
        Assert.Equal(1, BibleColumns.Count(1, 2600, 1300, 21, false));
        Assert.Equal(3, BibleColumns.Count(3, 1500, 900, 21, false));
        Assert.Equal(2, BibleColumns.Count(3, 800, 900, 21, false));
        Assert.Equal(1, BibleColumns.Count(2, 400, 900, 21, false));
        // Side by side translations need twice the room per column.
        Assert.Equal(1, BibleColumns.Count(0, 1100, 700, 21, true));
        Assert.Equal(2, BibleColumns.Count(0, 1800, 900, 21, true));
        // Bigger text, fewer columns.
        Assert.Equal(1, BibleColumns.Count(3, 900, 600, 40, false));
    }

    [Fact]
    public void A_short_chapter_is_one_balanced_block()
    {
        var h = Enumerable.Repeat(50.0, 10).ToList();
        var blocks = BibleColumns.Split(h, 2, 1000);
        Assert.Single(blocks);
        Assert.Equal(2, blocks[0].Count);
        Assert.Equal(5, blocks[0][0].Count);
        Assert.Equal(5, blocks[0][1].Count);
        Assert.Equal(Enumerable.Range(0, 10), blocks[0].SelectMany(c => c));
    }

    [Fact]
    public void A_long_chapter_fills_screen_high_blocks_in_order()
    {
        var h = Enumerable.Repeat(100.0, 25).ToList();
        var blocks = BibleColumns.Split(h, 2, 500);
        // 5 per column, 10 per block: two full blocks, then 5 left balanced over two columns.
        Assert.Equal(3, blocks.Count);
        Assert.All(blocks.Take(2), b => Assert.All(b, c => Assert.Equal(5, c.Count)));
        Assert.Equal(new[] { 3, 2 }, blocks[2].Select(c => c.Count));
        Assert.Equal(Enumerable.Range(0, 25), blocks.SelectMany(b => b).SelectMany(c => c));
        // Every column fits the page.
        Assert.All(blocks.SelectMany(b => b), c => Assert.True(c.Sum(i => h[i]) <= 500));
    }

    [Fact]
    public void A_unit_taller_than_the_page_gets_its_own_column()
    {
        var h = new List<double> { 100, 900, 100, 100 };
        var blocks = BibleColumns.Split(h, 3, 500);
        var cols = blocks.SelectMany(b => b).ToList();
        Assert.Contains(cols, c => c.SequenceEqual(new[] { 1 }));
        Assert.Equal(Enumerable.Range(0, 4), cols.SelectMany(c => c));
    }

    [Fact]
    public void Single_column_and_empty()
    {
        Assert.Empty(BibleColumns.Split(new List<double>(), 2, 500));
        var one = BibleColumns.Split(new List<double> { 10, 10, 10 }, 1, 500);
        Assert.Single(one);
        Assert.Single(one[0]);
    }

    [Fact]
    public void Paragraph_height_is_shared_by_length()
    {
        var r = BibleColumns.ShareHeight(90, new[] { 10, 20, 0 });
        Assert.Equal(90, r.Sum(), 6);
        Assert.True(r[1] > r[0] && r[0] > r[2]);
    }
}
