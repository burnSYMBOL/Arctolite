using Arctolite.Core.Settings;

namespace Arctolite.Tests;

/// <summary>3.10 Home: Bluetooth names option, adding a widget already customised.</summary>
public class V310HomeTests
{
    // ───────── Bluetooth batteries: show device names ─────────

    [Fact]
    public void Device_names_show_by_default_and_in_older_files()
    {
        Assert.True(new BluetoothWidgetOptions().ShowNames);
        var old = System.Text.Json.JsonSerializer.Deserialize<BluetoothWidgetOptions>("{\"Style\":1,\"Layout\":0}")!;
        Assert.True(old.ShowNames);
        BluetoothWidget.Sanitize(old);
        Assert.True(old.ShowNames);
    }

    [Fact]
    public void Hidden_names_round_trip_and_survive_the_sanitizer()
    {
        var w = WidgetItem.Make(WidgetKind.BluetoothBattery, WidgetSize.Large, WidgetSide.Right);
        w.Bluetooth = new BluetoothWidgetOptions { ShowNames = false };
        var back = System.Text.Json.JsonSerializer.Deserialize<WidgetItem>(System.Text.Json.JsonSerializer.Serialize(w))!;
        Assert.False(back.Bluetooth!.ShowNames);
        BluetoothWidget.Sanitize(back.Bluetooth);
        Assert.False(back.Bluetooth.ShowNames);
    }

    [Fact]
    public void Without_names_large_rings_and_percentages_become_tiles()
    {
        var named = new BluetoothWidgetOptions { Style = BtStyle.Ring };
        var bare = new BluetoothWidgetOptions { Style = BtStyle.Ring, ShowNames = false };
        Assert.True(BluetoothWidget.UsesRows(WidgetSize.Large, named));
        Assert.False(BluetoothWidget.UsesRows(WidgetSize.Large, bare));
        bare.Style = named.Style = BtStyle.Percentage;
        Assert.True(BluetoothWidget.UsesRows(WidgetSize.Large, named));
        Assert.False(BluetoothWidget.UsesRows(WidgetSize.Large, bare));
        // Bars stay rows (icon, bar, level), vertical bars stay tiles, small and wide rings stay tiles.
        bare.Style = BtStyle.HorizontalBar;
        Assert.True(BluetoothWidget.UsesRows(WidgetSize.Medium, bare));
        bare.Style = BtStyle.VerticalBar;
        Assert.False(BluetoothWidget.UsesRows(WidgetSize.Large, bare));
        Assert.False(BluetoothWidget.UsesRows(WidgetSize.Small, new BluetoothWidgetOptions()));
        Assert.False(BluetoothWidget.UsesRows(WidgetSize.Medium, new BluetoothWidgetOptions()));
    }

    [Fact]
    public void Tile_grid_holds_every_device_the_size_can_show()
    {
        foreach (var size in new[] { WidgetSize.Small, WidgetSize.Medium, WidgetSize.Large })
            foreach (var layout in new[] { BtLayout.Large, BtLayout.Compact })
                foreach (var style in new[] { BtStyle.Ring, BtStyle.Percentage, BtStyle.VerticalBar })
                    for (int n = 1; n <= BluetoothWidget.Capacity(size, layout, style); n++)
                    {
                        var (r, c) = BluetoothWidget.TileGrid(size, n, layout, style);
                        Assert.True(r * c >= n, $"{size} {layout} {style} n={n}: {r}x{c}");
                    }
        // The sizes before 3.10 are unchanged.
        Assert.Equal((2, 2), BluetoothWidget.TileGrid(WidgetSize.Small, 4, BtLayout.Large, BtStyle.Ring));
        Assert.Equal((1, 3), BluetoothWidget.TileGrid(WidgetSize.Medium, 3, BtLayout.Compact, BtStyle.Ring));
        Assert.Equal((2, 3), BluetoothWidget.TileGrid(WidgetSize.Medium, 5, BtLayout.Compact, BtStyle.Ring));
        Assert.Equal((2, 4), BluetoothWidget.TileGrid(WidgetSize.Large, 7, BtLayout.Compact, BtStyle.VerticalBar));
        Assert.Equal((1, 2), BluetoothWidget.TileGrid(WidgetSize.Large, 2, BtLayout.Large, BtStyle.Ring));
    }
}
