using Arctolite.Core.Icons;

namespace Arctolite.Tests;

/// <summary>3.18: icon cache keys (source + last write + size + DPI) and LRU eviction.</summary>
public class IconDiskCacheTests
{
    const string Key = @"app1|C:\Apps\a.exe||638000000000000000";

    [Fact]
    public void Full_name_is_the_old_name()
    {
        Assert.Equal(IconDiskCache.Hash(Key) + ".png", IconDiskCache.FullName(Key));
        Assert.Equal(28, IconDiskCache.FullName(Key).Length);
    }

    [Fact]
    public void Sized_names_differ_by_size_dpi_and_source_change()
    {
        var a = IconDiskCache.SizedName(Key, 96, 96);
        Assert.Equal(a, IconDiskCache.SizedName(Key, 96, 96));
        Assert.NotEqual(a, IconDiskCache.SizedName(Key, 104, 96));
        Assert.NotEqual(a, IconDiskCache.SizedName(Key, 96, 144));
        Assert.NotEqual(a, IconDiskCache.SizedName(Key.Replace("638000000000000000", "638000000000000001"), 96, 96)); // the exe changed
        Assert.EndsWith(".96.png", a);
        Assert.NotEqual(IconDiskCache.FullName(Key), a);
    }

    [Theory]
    [InlineData(72, 1.0, 96)]    // 72 × 1.25 = 90 → 96
    [InlineData(72, 1.5, 136)]   // 135 → 136
    [InlineData(60, 1.25, 96)]   // 93.75 → 94 → 96
    [InlineData(96, 2.0, 0)]     // 240 ≥ 85 % of 256: use the full one
    [InlineData(0, 1.0, 0)]      // size unknown
    public void Pixels_round_up_with_headroom(double dips, double scale, int px) => Assert.Equal(px, IconDiskCache.Pixels(dips, scale));

    static IconDiskCache.Entry E(string n, int kb, int day) => new(n, kb * 1024L, new DateTime(2026, 1, day));

    [Fact]
    public void Nothing_evicted_within_budget()
    {
        var files = new[] { E("a", 10, 1), E("b", 10, 2) };
        Assert.Empty(IconDiskCache.Evict(files, new HashSet<string>(), max: 30 * 1024, target: 20 * 1024));
    }

    [Fact]
    public void Least_recently_used_go_first_down_to_target()
    {
        var files = new[] { E("new", 10, 9), E("old", 10, 1), E("mid", 10, 5), E("older", 10, 2) };
        var gone = IconDiskCache.Evict(files, new HashSet<string>(), max: 30 * 1024, target: 20 * 1024);
        Assert.Equal(new[] { "old", "older" }, gone);
    }

    [Fact]
    public void Icons_used_this_session_are_never_evicted()
    {
        var files = new[] { E("old", 10, 1), E("older", 10, 2), E("new", 10, 9) };
        var gone = IconDiskCache.Evict(files, new HashSet<string> { "old" }, max: 20 * 1024, target: 10 * 1024);
        Assert.Equal(new[] { "older", "new" }, gone);
    }
}
