namespace Arctolite.Core.Settings;

/// <summary>The icon shown for a Bluetooth device. <see cref="Auto"/> = the kind Windows' name suggests. Saved: only append.</summary>
public enum BtIcon { Auto, Headphones, Earbuds, Mouse, Keyboard, Controller, Phone, Watch, Speaker, Pen, Generic }

/// <summary>The colour of the charge level. Automatic: green above 50 %, amber 20–50 %, red under 20 %.</summary>
public enum BtLevelColor { Automatic, Accent, Green, Custom }

/// <summary>How each device's level is drawn.</summary>
public enum BtStyle { Ring, HorizontalBar, VerticalBar, Percentage }

/// <summary>Large (big rings/bars with names) or compact (more devices, smaller).</summary>
public enum BtLayout { Large, Compact }

/// <summary>The tone a level is drawn in (the UI turns it into a colour).</summary>
public enum BtTone { Green, Amber, Red, Accent, Custom }

/// <summary>One device the Bluetooth batteries widget has seen, with what you chose for it.</summary>
public sealed class BtDeviceOption
{
    /// <summary>The device's own name as Windows reports it (how it's recognised again).</summary>
    public string Key { get; set; } = "";
    /// <summary>Your name for it; null = its own name.</summary>
    public string? Label { get; set; }
    public BtIcon Icon { get; set; }
    public bool Hidden { get; set; }
}

/// <summary>The Bluetooth batteries widget's own settings (per widget). The list order is the order shown.</summary>
public sealed class BluetoothWidgetOptions
{
    public List<BtDeviceOption> Devices { get; set; } = new();
    public BtLevelColor Color { get; set; }
    /// <summary>"#AARRGGBB" when <see cref="Color"/> is Custom.</summary>
    public string? CustomColor { get; set; }
    public BtStyle Style { get; set; }
    public BtLayout Layout { get; set; }
    /// <summary>Device names on the widget (3.10; on by default). Off: a minimalist look, just each device's icon and level.</summary>
    public bool ShowNames { get; set; } = true;
}

/// <summary>A device to draw: its name on screen, its icon and level.</summary>
public sealed record BtShown(string Key, string Label, BtIcon Icon, int Percent);

/// <summary>The Bluetooth batteries widget's rules (pure, unit-tested).</summary>
public static class BluetoothWidget
{
    public const int MaxDevices = 32, MaxLabel = 40;

    /// <summary>Automatic colour: green above 50 %, amber from 20 to 50 %, red under 20 %.</summary>
    public static BtTone Tone(int percent, BtLevelColor mode) => mode switch
    {
        BtLevelColor.Accent => BtTone.Accent,
        BtLevelColor.Green => BtTone.Green,
        BtLevelColor.Custom => BtTone.Custom,
        _ => percent > 50 ? BtTone.Green : percent >= 20 ? BtTone.Amber : BtTone.Red,
    };

    /// <summary>
    /// Adds devices seen now that aren't remembered yet (at the end, in the order seen). Returns whether anything was
    /// added. Remembered devices that aren't connected stay, so their name and icon survive.
    /// </summary>
    public static bool Remember(BluetoothWidgetOptions o, IEnumerable<string> seen)
    {
        bool added = false;
        foreach (var k in seen)
        {
            if (string.IsNullOrWhiteSpace(k) || o.Devices.Count >= MaxDevices) continue;
            if (Find(o, k) is not null) continue;
            o.Devices.Add(new BtDeviceOption { Key = k });
            added = true;
        }
        return added;
    }

    static BtDeviceOption? Find(BluetoothWidgetOptions? o, string key) =>
        o?.Devices.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// What to show: connected devices in your order (remembered ones first, by the list; new ones after them in
    /// scan order), without the hidden ones, with your names and icons.
    /// </summary>
    public static List<BtShown> Arrange(IReadOnlyList<(string name, int percent)> connected, BluetoothWidgetOptions? o)
    {
        var result = new List<(int rank, int seen, BtShown shown)>();
        for (int i = 0; i < connected.Count; i++)
        {
            var (name, pct) = connected[i];
            var opt = Find(o, name);
            if (opt is { Hidden: true }) continue;
            int rank = opt is null ? int.MaxValue : o!.Devices.IndexOf(opt);
            result.Add((rank, i, new BtShown(name, DisplayName(opt, name), opt?.Icon ?? BtIcon.Auto, Math.Clamp(pct, 0, 100))));
        }
        return result.OrderBy(r => r.rank).ThenBy(r => r.seen).Select(r => r.shown).ToList();
    }

    public static string DisplayName(BtDeviceOption? opt, string key) =>
        string.IsNullOrWhiteSpace(opt?.Label) ? key : opt!.Label!.Trim();

    /// <summary>Your name for a device: trimmed and capped; empty (or the same as its own name) = its own name.</summary>
    public static string? CleanLabel(string? label, string key)
    {
        var t = (label ?? "").Trim();
        if (t.Length == 0 || t == key) return null;
        return t.Length > MaxLabel ? t[..MaxLabel] : t;
    }

    /// <summary>Moves a device up (-1) or down (+1) the list. Returns whether it moved.</summary>
    public static bool Move(BluetoothWidgetOptions o, string key, int delta)
    {
        var d = Find(o, key);
        if (d is null) return false;
        int at = o.Devices.IndexOf(d), to = Math.Clamp(at + delta, 0, o.Devices.Count - 1);
        if (to == at) return false;
        o.Devices.RemoveAt(at);
        o.Devices.Insert(to, d);
        return true;
    }

    /// <summary>How many devices fit in a size and layout (compact fits more).</summary>
    public static int Capacity(WidgetSize size, BtLayout layout, BtStyle style) => (size, layout) switch
    {
        (WidgetSize.Small, BtLayout.Large) => style is BtStyle.HorizontalBar or BtStyle.VerticalBar ? 3 : 4,
        (WidgetSize.Small, _) => 4,
        (WidgetSize.Medium, BtLayout.Large) => style == BtStyle.HorizontalBar ? 2 : 4,
        (WidgetSize.Medium, _) => style == BtStyle.HorizontalBar ? 4 : 6,
        (_, BtLayout.Large) => 6,
        _ => 10,
    };

    /// <summary>
    /// Whether devices are drawn as rows (icon or ring, name, level) rather than tiles: horizontal bars always; rings
    /// and percentages in the large size when names are shown. Without names a row would be mostly empty, so the large
    /// size uses tiles (icon and level only) instead.
    /// </summary>
    public static bool UsesRows(WidgetSize size, BluetoothWidgetOptions o) =>
        o.Style == BtStyle.HorizontalBar || (size == WidgetSize.Large && o.Style != BtStyle.VerticalBar && o.ShowNames);

    /// <summary>The tile grid (rows, columns) for <paramref name="n"/> devices drawn as tiles.</summary>
    public static (int rows, int cols) TileGrid(WidgetSize size, int n, BtLayout layout, BtStyle style)
    {
        n = Math.Max(1, n);
        bool compact = layout == BtLayout.Compact;
        if (style == BtStyle.VerticalBar)
            return size == WidgetSize.Large && compact && n > 5 ? (2, (n + 1) / 2) : (1, n);
        return size switch
        {
            WidgetSize.Small => n == 1 ? (1, 1) : n == 2 ? (1, 2) : (2, 2),
            WidgetSize.Medium => compact && n > 3 ? (2, 3) : (1, n),
            _ => n == 1 ? (1, 1) : n == 2 ? (1, 2) : n <= 4 ? (2, 2) : n <= 6 ? (2, 3) : n <= 9 ? (3, 3) : (3, 4),
        };
    }

    /// <summary>Repairs settings read from disk (unknown numbers, too many devices, long names, bad colours).</summary>
    public static void Sanitize(BluetoothWidgetOptions o)
    {
        o.Devices ??= new();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        o.Devices = o.Devices.Where(d => d is not null && !string.IsNullOrWhiteSpace(d.Key) && d.Key.Length <= 256 && seen.Add(d.Key)).Take(MaxDevices).ToList();
        foreach (var d in o.Devices)
        {
            d.Label = CleanLabel(d.Label, d.Key);
            if (!Enum.IsDefined(d.Icon)) d.Icon = BtIcon.Auto;
        }
        if (!Enum.IsDefined(o.Color)) o.Color = BtLevelColor.Automatic;
        if (!Enum.IsDefined(o.Style)) o.Style = BtStyle.Ring;
        if (!Enum.IsDefined(o.Layout)) o.Layout = BtLayout.Large;
        if (o.CustomColor is not null && !SettingsSanitizer.IsColor(o.CustomColor)) o.CustomColor = null;
        if (o.Color == BtLevelColor.Custom && o.CustomColor is null) o.Color = BtLevelColor.Automatic;
    }
}
