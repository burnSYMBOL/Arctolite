using Arctolite.Core.Settings;

namespace Arctolite.Tests;

public class V39WidgetTests
{
    // ───────── clock faces ─────────

    [Fact]
    public void Every_clock_face_is_in_the_catalogue_once_with_a_name()
    {
        foreach (var f in Enum.GetValues<ClockFace>())
            Assert.Single(ClockFaces.All, s => s.Id == f);
        Assert.Equal(ClockFaces.All.Count, ClockFaces.All.Select(s => s.Name).Distinct().Count());
        Assert.All(ClockFaces.All, s => Assert.False(string.IsNullOrWhiteSpace(s.Name)));
        Assert.Equal(ClockFace.Classic, ClockFaces.All[0].Id); // the old face is the default and first
        Assert.True(ClockFaces.DarkFaces.Count() >= 7);
        Assert.Contains(ClockFaces.All, s => s.Id == ClockFace.OledBlack && s.Dial == "#FF000000"); // true black for OLED
    }

    [Fact]
    public void Clock_face_colours_parse_and_ink_reads_on_the_dial()
    {
        foreach (var s in ClockFaces.All)
        {
            foreach (var c in new[] { s.Dial, s.Ink, s.MinorInk, s.Rim, s.Seconds, s.DialEdge ?? s.Dial })
                Assert.True(SettingsSanitizer.IsColor(c), $"{s.Name}: {c}");
            if (s.Translucent) continue;
            Assert.True(ClockFaces.Contrast(s.Ink, s.Dial) >= 7, $"{s.Name}: hands must read on the dial");
            if (s.Dark) Assert.True(ClockFaces.Luminance(s.Dial) < 0.03, $"{s.Name} should be dark");
            else Assert.True(ClockFaces.Luminance(s.Dial) > 0.7, $"{s.Name} should be light");
        }
    }

    [Fact]
    public void Second_hand_choice_follows_the_face_unless_picked()
    {
        var classic = ClockFaces.Get(ClockFace.Classic);
        var oled = ClockFaces.Get(ClockFace.OledBlack);
        Assert.Equal((true, true), ClockFaces.Seconds(classic, SecondHand.Auto)); // as before 3.9: the accent
        Assert.Equal((true, false), ClockFaces.Seconds(oled, SecondHand.Auto));
        Assert.Equal((false, false), ClockFaces.Seconds(oled, SecondHand.Off));
        Assert.Equal((true, true), ClockFaces.Seconds(oled, SecondHand.Accent));
        Assert.Equal((true, false), ClockFaces.Seconds(classic, SecondHand.FaceColor));
        Assert.Same(ClockFaces.All[0], ClockFaces.Get((ClockFace)999));
    }

    [Theory]
    [InlineData(12, DialNumerals.Roman, "XII")]
    [InlineData(4, DialNumerals.Roman, "IIII")]
    [InlineData(9, DialNumerals.Roman, "IX")]
    [InlineData(3, DialNumerals.Quarters, "3")]
    [InlineData(4, DialNumerals.Quarters, "")]
    [InlineData(7, DialNumerals.Arabic, "7")]
    [InlineData(0, DialNumerals.Arabic, "12")]
    [InlineData(5, DialNumerals.None, "")]
    public void Dial_numerals(int hour, DialNumerals style, string expected) => Assert.Equal(expected, ClockFaces.Numeral(hour, style));

    [Fact]
    public void Hand_angles()
    {
        var (h, m, s) = ClockFaces.Angles(new DateTime(2026, 1, 1, 15, 30, 45));
        Assert.Equal(105, h, 3);
        Assert.Equal(184.5, m, 3);
        Assert.Equal(270, s, 3);
    }

    [Fact]
    public void Sanitizer_repairs_clock_face_and_second_hand()
    {
        var s = new AppSettings();
        var c = WidgetItem.Make(WidgetKind.Clock, WidgetSize.Small, WidgetSide.Left);
        c.ClockFace = (ClockFace)77; c.SecondHand = (SecondHand)9;
        var ok = WidgetItem.Make(WidgetKind.Clock, WidgetSize.Small, WidgetSide.Left);
        ok.ClockFace = ClockFace.RailwayDark; ok.SecondHand = SecondHand.Accent;
        s.Widgets.Items.AddRange(new[] { c, ok });
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(ClockFace.Classic, c.ClockFace);
        Assert.Equal(SecondHand.Auto, c.SecondHand);
        Assert.Equal(ClockFace.RailwayDark, ok.ClockFace);
        Assert.Equal(SecondHand.Accent, ok.SecondHand);
    }

    [Fact]
    public void Old_settings_without_a_face_load_the_classic_face()
    {
        var json = """{"Kind":4,"Size":0,"Side":0}""";
        var item = System.Text.Json.JsonSerializer.Deserialize<WidgetItem>(json)!;
        Assert.Equal(ClockFace.Classic, item.ClockFace);
        Assert.Equal(SecondHand.Auto, item.SecondHand);
        Assert.Null(item.Bluetooth);
    }

    // ───────── Bluetooth batteries ─────────

    [Theory]
    [InlineData(100, BtTone.Green)]
    [InlineData(51, BtTone.Green)]
    [InlineData(50, BtTone.Amber)]
    [InlineData(20, BtTone.Amber)]
    [InlineData(19, BtTone.Red)]
    [InlineData(0, BtTone.Red)]
    public void Automatic_level_colour(int pct, BtTone tone) => Assert.Equal(tone, BluetoothWidget.Tone(pct, BtLevelColor.Automatic));

    [Fact]
    public void Fixed_level_colours_ignore_the_level()
    {
        Assert.Equal(BtTone.Accent, BluetoothWidget.Tone(5, BtLevelColor.Accent));
        Assert.Equal(BtTone.Green, BluetoothWidget.Tone(5, BtLevelColor.Green));
        Assert.Equal(BtTone.Custom, BluetoothWidget.Tone(90, BtLevelColor.Custom));
    }

    [Fact]
    public void Arrange_applies_order_names_icons_and_hides()
    {
        var o = new BluetoothWidgetOptions();
        o.Devices.Add(new BtDeviceOption { Key = "MX Master 3", Label = "Work mouse", Icon = BtIcon.Mouse });
        o.Devices.Add(new BtDeviceOption { Key = "Xbox Controller", Hidden = true });
        o.Devices.Add(new BtDeviceOption { Key = "WH-1000XM4", Icon = BtIcon.Headphones });
        var connected = new List<(string, int)> { ("WH-1000XM4", 80), ("Galaxy Buds", 40), ("xbox controller", 10), ("MX Master 3", 120) };
        var shown = BluetoothWidget.Arrange(connected, o);
        Assert.Equal(new[] { "Work mouse", "WH-1000XM4", "Galaxy Buds" }, shown.Select(s => s.Label));
        Assert.Equal(BtIcon.Mouse, shown[0].Icon);
        Assert.Equal(100, shown[0].Percent); // clamped
        Assert.Equal(BtIcon.Auto, shown[2].Icon); // not configured: the device's own
        Assert.Equal(4, BluetoothWidget.Arrange(connected, null).Count);
    }

    [Fact]
    public void Remember_adds_new_devices_once_and_keeps_old_ones()
    {
        var o = new BluetoothWidgetOptions();
        o.Devices.Add(new BtDeviceOption { Key = "Old Keyboard", Label = "Keys" });
        Assert.True(BluetoothWidget.Remember(o, new[] { "Pixel Buds", "old keyboard", "" }));
        Assert.Equal(new[] { "Old Keyboard", "Pixel Buds" }, o.Devices.Select(d => d.Key));
        Assert.False(BluetoothWidget.Remember(o, new[] { "Pixel Buds" }));
        Assert.Equal("Keys", o.Devices[0].Label);
    }

    [Fact]
    public void Move_and_rename_devices()
    {
        var o = new BluetoothWidgetOptions();
        BluetoothWidget.Remember(o, new[] { "A", "B", "C" });
        Assert.True(BluetoothWidget.Move(o, "C", -1));
        Assert.Equal("ACB", string.Concat(o.Devices.Select(d => d.Key)));
        Assert.False(BluetoothWidget.Move(o, "A", -1));
        Assert.False(BluetoothWidget.Move(o, "nope", 1));
        Assert.Null(BluetoothWidget.CleanLabel("   ", "A"));
        Assert.Null(BluetoothWidget.CleanLabel("A", "A"));
        Assert.Equal("Left bud", BluetoothWidget.CleanLabel("  Left bud ", "A"));
        Assert.Equal(BluetoothWidget.MaxLabel, BluetoothWidget.CleanLabel(new string('x', 99), "A")!.Length);
        Assert.Equal("A", BluetoothWidget.DisplayName(null, "A"));
    }

    [Fact]
    public void Capacity_fits_more_when_compact()
    {
        foreach (var size in Enum.GetValues<WidgetSize>())
            foreach (var style in Enum.GetValues<BtStyle>())
                Assert.True(BluetoothWidget.Capacity(size, BtLayout.Compact, style) >= BluetoothWidget.Capacity(size, BtLayout.Large, style));
        Assert.True(BluetoothWidget.Capacity(WidgetSize.Large, BtLayout.Compact, BtStyle.Ring) > BluetoothWidget.Capacity(WidgetSize.Small, BtLayout.Large, BtStyle.Ring));
    }

    [Fact]
    public void Sanitizer_repairs_bluetooth_options()
    {
        var s = new AppSettings();
        var w = WidgetItem.Make(WidgetKind.BluetoothBattery, WidgetSize.Medium, WidgetSide.Left);
        w.Bluetooth = new BluetoothWidgetOptions
        {
            Color = BtLevelColor.Custom, CustomColor = "not a colour", Style = (BtStyle)42, Layout = (BtLayout)5,
            Devices = new() { new() { Key = "A", Icon = (BtIcon)99, Label = "  " }, new() { Key = "a" }, null!, new() { Key = " " }, new() { Key = "B", Label = new string('y', 80) } },
        };
        s.Widgets.Items.Add(w);
        SettingsSanitizer.Sanitize(s);
        var o = w.Bluetooth!;
        Assert.Equal(BtLevelColor.Automatic, o.Color); // custom without a valid colour
        Assert.Null(o.CustomColor);
        Assert.Equal(BtStyle.Ring, o.Style);
        Assert.Equal(BtLayout.Large, o.Layout);
        Assert.Equal(new[] { "A", "B" }, o.Devices.Select(d => d.Key));
        Assert.Equal(BtIcon.Auto, o.Devices[0].Icon);
        Assert.Null(o.Devices[0].Label);
        Assert.Equal(BluetoothWidget.MaxLabel, o.Devices[1].Label!.Length);

        w.Bluetooth = new BluetoothWidgetOptions { Color = BtLevelColor.Custom, CustomColor = "#FF112233" };
        SettingsSanitizer.Sanitize(s);
        Assert.Equal(BtLevelColor.Custom, w.Bluetooth.Color);
        Assert.Equal("#FF112233", w.Bluetooth.CustomColor);
    }

    [Fact]
    public void Bluetooth_options_round_trip_through_json()
    {
        var w = WidgetItem.Make(WidgetKind.BluetoothBattery, WidgetSize.Large, WidgetSide.Right);
        w.Bluetooth = new BluetoothWidgetOptions { Style = BtStyle.VerticalBar, Layout = BtLayout.Compact, Color = BtLevelColor.Green };
        w.Bluetooth.Devices.Add(new BtDeviceOption { Key = "Buds", Label = "My buds", Icon = BtIcon.Earbuds, Hidden = true });
        var back = System.Text.Json.JsonSerializer.Deserialize<WidgetItem>(System.Text.Json.JsonSerializer.Serialize(w))!;
        Assert.Equal(BtStyle.VerticalBar, back.Bluetooth!.Style);
        Assert.Equal(BtLayout.Compact, back.Bluetooth.Layout);
        Assert.Equal(BtLevelColor.Green, back.Bluetooth.Color);
        var d = Assert.Single(back.Bluetooth.Devices);
        Assert.Equal(("Buds", "My buds", BtIcon.Earbuds, true), (d.Key, d.Label, d.Icon, d.Hidden));
    }

    // ───────── widget columns ─────────

    [Fact]
    public void Keep_apps_centred_is_off_by_default_and_survives_the_sanitizer()
    {
        var s = new AppSettings();
        Assert.False(s.Widgets.KeepAppsCentered);
        SettingsSanitizer.Sanitize(s);
        Assert.False(s.Widgets.KeepAppsCentered);
        var fromOldFile = System.Text.Json.JsonSerializer.Deserialize<WidgetSettings>("{}")!;
        Assert.False(fromOldFile.KeepAppsCentered);
        s.Widgets.KeepAppsCentered = true; // picked by hand: kept
        SettingsSanitizer.Sanitize(s);
        Assert.True(s.Widgets.KeepAppsCentered);
    }

    [Fact]
    public void No_right_widgets_reserves_no_right_column_unless_centring_is_picked()
    {
        var (l, r, fl, fr) = WidgetDefaults.ColumnSpace(340, 0, twoColumns: true, keepCentered: false);
        Assert.Equal((340d, 0d, 0d, 340d), (l, r, fl, fr)); // the apps fill the right side
        (l, r, _, _) = WidgetDefaults.ColumnSpace(340, 0, twoColumns: true, keepCentered: true);
        Assert.Equal((340d, 340d), (l, r)); // explicit opt-in: room kept on both sides
        Assert.Equal((0d, 0d, 0d, 0d), WidgetDefaults.ColumnSpace(0, 0, true, true));
        Assert.Equal((340d, 0d, 0d, 0d), WidgetDefaults.ColumnSpace(340, 0, false, true));
    }
}
