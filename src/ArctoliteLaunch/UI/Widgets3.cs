using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Arctolite.Core.Rainmeter;
using Arctolite.Core.Settings;
using Arctolite.Services;
using ShapePath = System.Windows.Shapes.Path;

namespace Arctolite.UI;

/// <summary>Shared drawing for the newer widgets.</summary>
static class WidgetArt
{
    /// <summary>A progress ring (0–1) around a glyph, like the iOS Batteries widget.</summary>
    public static Grid Ring(double d, double fraction, Brush color, UIElement? center, double thickness = 6)
    {
        var g = new Grid { Width = d, Height = d };
        g.Children.Add(new Ellipse { Stroke = Theme.Track, StrokeThickness = thickness });
        var arc = new ShapePath { StrokeThickness = thickness, Stroke = color, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        double f = Math.Clamp(fraction, 0, 1);
        if (f > 0.004)
        {
            double r = d / 2 - thickness / 2, a = Math.Min(359.9, f * 360) * Math.PI / 180;
            arc.Data = new PathGeometry(new[] { new PathFigure(new Point(d / 2, thickness / 2), new[] { new ArcSegment(new Point(d / 2 + r * Math.Sin(a), d / 2 - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true) }, false) });
        }
        g.Children.Add(arc);
        if (center is FrameworkElement fe) { fe.HorizontalAlignment = HorizontalAlignment.Center; fe.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(fe); }
        return g;
    }

    public static SolidColorBrush BatteryColor(int pct) => pct <= 20 ? new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)) : pct <= 40 ? new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x0A)) : new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58));
}

// ───────────────────────────── Bluetooth batteries ─────────────────────────────

/// <summary>Bluetooth batteries drawing shared by the widget and its customize sheet: device icons, level bars and colours.</summary>
static class BtArt
{
    /// <summary>Every icon you can pick, in picker order, with its name.</summary>
    public static readonly (BtIcon icon, string name)[] Icons =
    {
        (BtIcon.Auto, "Device's own"), (BtIcon.Headphones, "Headphones"), (BtIcon.Earbuds, "Earbuds"), (BtIcon.Mouse, "Mouse"),
        (BtIcon.Keyboard, "Keyboard"), (BtIcon.Controller, "Controller"), (BtIcon.Phone, "Phone"), (BtIcon.Watch, "Watch"),
        (BtIcon.Speaker, "Speaker"), (BtIcon.Pen, "Pen"), (BtIcon.Generic, "Bluetooth"),
    };

    // Earbuds and a watch aren't in every version of the icon font, so they're drawn (24 × 24 outlines).
    static readonly Geometry EarbudsShape = Geometry.Parse("M 3.5,7.5 A 3.5,3.5 0 1 1 10.5,7.5 A 3.5,3.5 0 1 1 3.5,7.5 Z M 9.2,10 L 9.2,20 M 13.5,7.5 A 3.5,3.5 0 1 1 20.5,7.5 A 3.5,3.5 0 1 1 13.5,7.5 Z M 14.8,10 L 14.8,20");
    static readonly Geometry WatchShape = Geometry.Parse("M 8,5 H 16 A 2,2 0 0 1 18,7 V 17 A 2,2 0 0 1 16,19 H 8 A 2,2 0 0 1 6,17 V 7 A 2,2 0 0 1 8,5 Z M 9,5 V 2 H 15 V 5 M 9,19 V 22 H 15 V 19 M 12,9 V 12 L 14,13.5");

    /// <summary>The icon for a device: the one picked, or (Auto) the kind its name suggests.</summary>
    public static UIElement Icon(BtIcon icon, BluetoothBatteries.DeviceKind auto, double size, Brush fg)
    {
        Geometry? shape = icon switch { BtIcon.Earbuds => EarbudsShape, BtIcon.Watch => WatchShape, _ => null };
        if (shape is not null)
        {
            var path = new ShapePath { Data = shape, Stroke = fg, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 24, Height = 24 };
            return new Viewbox { Width = size, Height = size, Child = path, IsHitTestVisible = false };
        }
        string glyph = icon switch
        {
            BtIcon.Headphones => BluetoothBatteries.Glyph(BluetoothBatteries.DeviceKind.Headphones),
            BtIcon.Mouse => BluetoothBatteries.Glyph(BluetoothBatteries.DeviceKind.Mouse),
            BtIcon.Keyboard => BluetoothBatteries.Glyph(BluetoothBatteries.DeviceKind.Keyboard),
            BtIcon.Controller => BluetoothBatteries.Glyph(BluetoothBatteries.DeviceKind.Controller),
            BtIcon.Phone => BluetoothBatteries.Glyph(BluetoothBatteries.DeviceKind.Phone),
            BtIcon.Speaker => BluetoothBatteries.Glyph(BluetoothBatteries.DeviceKind.Speaker),
            BtIcon.Pen => BluetoothBatteries.Glyph(BluetoothBatteries.DeviceKind.Pen),
            BtIcon.Generic => Glyph.Bluetooth,
            _ => BluetoothBatteries.Glyph(auto),
        };
        var t = Ui.Icon(glyph, size, fg);
        t.TextAlignment = TextAlignment.Center;
        return t;
    }

    /// <summary>The level's colour (own brushes; the accent is the shared live one, assigned as a plain value).</summary>
    public static Brush LevelBrush(BtTone tone, string? custom) => tone switch
    {
        BtTone.Accent => Theme.AccentBrush,
        BtTone.Custom => new SolidColorBrush(Theme.Parse(custom, Color.FromRgb(0x30, 0xD1, 0x58))),
        BtTone.Amber => new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)),
        BtTone.Red => new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)),
        _ => new SolidColorBrush(Color.FromRgb(0x30, 0xD1, 0x58)),
    };

    /// <summary>A rounded level bar (0–1), filling left to right or bottom to top. Star sizes do the maths, so it fits any size.</summary>
    public static Grid Bar(double fraction, Brush fill, bool vertical)
    {
        double f = Math.Clamp(fraction, 0, 1);
        var g = new Grid { ClipToBounds = true };
        var track = new Border { Background = Theme.Track, CornerRadius = new CornerRadius(5) };
        var level = new Border { Background = fill, CornerRadius = new CornerRadius(5) };
        if (vertical)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1 - f, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Math.Max(f, 0.0001), GridUnitType.Star) });
            Grid.SetRowSpan(track, 2);
            Grid.SetRow(level, 1);
        }
        else
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(f, 0.0001), GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - f, GridUnitType.Star) });
            Grid.SetColumnSpan(track, 2);
        }
        g.Children.Add(track);
        g.Children.Add(level);
        return g;
    }
}

/// <summary>
/// iOS's Batteries widget for Bluetooth: the charge of connected headphones, mice, keyboards and controllers. Each
/// widget keeps its own choices (<see cref="BluetoothWidgetOptions"/>): names, icons, order, hidden devices, the level's
/// colour, ring / bar / percentage style, a large or compact layout and whether names show (3.10). Checks every minute while it's on screen.
/// </summary>
public sealed class BluetoothBatteryWidget : WidgetView
{
    static IReadOnlyList<BluetoothBattery>? _last;
    static DateTime _lastScan;
    static Task? _scanning;

    public BluetoothBatteryWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    /// <summary>The devices found by the last scan (null = not scanned yet).</summary>
    internal static IReadOnlyList<BluetoothBattery>? LastScan => _last;

    IReadOnlyList<BluetoothBattery>? _builtWith;

    /// <summary>Inner width and height of the card for each size (the card has 14 px padding).</summary>
    static (double w, double h) Inner(WidgetSize size) => size switch
    {
        WidgetSize.Small => (WidgetManager.Unit - 28, WidgetManager.Unit - 28),
        WidgetSize.Medium => (WidgetManager.ColumnWidth - 28, WidgetManager.Unit - 28),
        _ => (WidgetManager.ColumnWidth - 28, WidgetManager.ColumnWidth - 28),
    };

    protected override UIElement Build(WidgetSize size)
    {
        _builtWith = _last;
        var list = _last ?? Array.Empty<BluetoothBattery>();
        if (_last is null) ScanSoon();
        var o = Item.Bluetooth ?? new BluetoothWidgetOptions();
        var shown = BluetoothWidget.Arrange(list.Select(b => (b.Name, b.Percent)).ToList(), o);
        if (shown.Count == 0)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var icon = Ui.Icon(Glyph.Bluetooth, size == WidgetSize.Small ? 30 : 36, Theme.SubText);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            sp.Children.Add(icon);
            var t = Ui.Text(_last is null ? "Looking for devices…" : list.Count > 0 ? "All devices hidden" : "No Bluetooth devices with a battery", 13, Theme.SubText, wrap: true);
            t.TextAlignment = TextAlignment.Center;
            t.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(t);
            AutomationProperties.SetName(this, "Bluetooth batteries: " + t.Text);
            return sp;
        }
        AutomationProperties.SetName(this, "Bluetooth batteries: " + string.Join(", ", shown.Select(b => $"{b.Label} {b.Percent}%")));
        var kinds = new Dictionary<string, BluetoothBatteries.DeviceKind>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in list) kinds.TryAdd(b.Name, b.Kind); // two devices can share a name
        var art = new Art(o, kinds);
        int cap = BluetoothWidget.Capacity(size, o.Layout, o.Style);
        var items = shown.Take(cap).ToList();
        bool compact = o.Layout == BtLayout.Compact;
        var (w, h) = Inner(size);

        // Rows: horizontal bars always; rings and percentages in the large size.
        // (Without names, large rings and percentages are tiles: icon and level only.)
        bool rows = BluetoothWidget.UsesRows(size, o);
        if (rows)
        {
            int cols = size == WidgetSize.Large && compact && o.Style != BtStyle.HorizontalBar ? 2 : 1;
            int perCol = (int)Math.Ceiling(items.Count / (double)cols);
            int slots = Math.Max(perCol, size == WidgetSize.Small ? 3 : 2);
            double rowH = Math.Min(size == WidgetSize.Large ? (compact ? 48 : 44) : 46, h / slots - 4);
            bool names = size != WidgetSize.Small && o.ShowNames;
            var grid = new UniformGrid { Columns = cols, Rows = perCol, VerticalAlignment = items.Count <= 2 ? VerticalAlignment.Center : VerticalAlignment.Stretch };
            // UniformGrid fills across first: put the devices in column order.
            var cells = new UIElement[cols * perCol];
            for (int i = 0; i < items.Count; i++) cells[(i % perCol) * cols + i / perCol] = art.Row(items[i], rowH, names, cols == 2);
            foreach (var c in cells) grid.Children.Add(c ?? new Border());
            return grid;
        }

        // Tiles: rings, vertical bars or percentages in a grid.
        int n = items.Count;
        (int r, int c) dims = BluetoothWidget.TileGrid(size, n, o.Layout, o.Style);
        double cellW = w / dims.c, cellH = h / dims.r;
        bool pctBelow = cellH >= 64;
        var tiles = new UniformGrid { Rows = dims.r, Columns = dims.c };
        foreach (var b in items) tiles.Children.Add(art.Tile(b, cellW, cellH, pctBelow, compact));
        return tiles;
    }

    /// <summary>Draws one device in the widget's chosen style and colour.</summary>
    sealed class Art(BluetoothWidgetOptions o, IReadOnlyDictionary<string, BluetoothBatteries.DeviceKind> kinds)
    {
        public Brush Level(int pct) => BtArt.LevelBrush(BluetoothWidget.Tone(pct, o.Color), o.CustomColor);

        UIElement Icon(BtShown b, double size, Brush? fg = null) =>
            BtArt.Icon(b.Icon, kinds.TryGetValue(b.Key, out var k) ? k : BluetoothBatteries.KindOf(b.Key), size, fg ?? Theme.Text);

        static TextBlock Pct(int pct, double size, Brush? fg = null)
        {
            var t = Ui.Text(pct + "%", size, fg ?? Theme.Text, FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        /// <summary>A device as a tile: a ring, a tall bar or a big percentage, with the level under it.</summary>
        public FrameworkElement Tile(BtShown b, double cellW, double cellH, bool pctBelow, bool compact)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            double textH = pctBelow ? 22 : 0;
            switch (o.Style)
            {
                case BtStyle.VerticalBar:
                {
                    double barH = Math.Max(24, cellH - 28 - textH), barW = Math.Clamp(cellW * 0.34, 10, 26);
                    var bar = BtArt.Bar(b.Percent / 100.0, Level(b.Percent), vertical: true);
                    bar.Width = barW; bar.Height = barH; bar.HorizontalAlignment = HorizontalAlignment.Center;
                    sp.Children.Add(bar);
                    var ic = Icon(b, Math.Min(20, cellW * 0.42));
                    if (ic is FrameworkElement fe) { fe.HorizontalAlignment = HorizontalAlignment.Center; fe.Margin = new Thickness(0, 6, 0, 0); }
                    sp.Children.Add(ic);
                    if (pctBelow) sp.Children.Add(Pct(b.Percent, 13));
                    break;
                }
                case BtStyle.Percentage:
                {
                    double big = Math.Clamp(Math.Min(cellW, cellH) * 0.26, 14, 34);
                    var ic = Icon(b, big * 0.8, Theme.SubText);
                    if (ic is FrameworkElement fe) fe.HorizontalAlignment = HorizontalAlignment.Center;
                    sp.Children.Add(ic);
                    var t = Pct(b.Percent, big, Level(b.Percent));
                    t.Margin = new Thickness(0, 4, 0, 0);
                    sp.Children.Add(t);
                    break;
                }
                default:
                {
                    double d = Math.Min(cellW * 0.82, (cellH - textH) * 0.88);
                    // Compact: the number inside the ring (more fit); large: the device's icon inside.
                    UIElement center = compact ? Pct(b.Percent, Math.Max(10, d * 0.26)) : Icon(b, d * 0.36);
                    var ring = WidgetArt.Ring(d, b.Percent / 100.0, Level(b.Percent), center, Math.Max(4, d / 11));
                    ring.HorizontalAlignment = HorizontalAlignment.Center;
                    sp.Children.Add(ring);
                    if (pctBelow && !compact) { var t = Pct(b.Percent, 14); t.Margin = new Thickness(0, 5, 0, 0); sp.Children.Add(t); }
                    break;
                }
            }
            sp.ToolTip = $"{b.Label}: {b.Percent}%";
            return sp;
        }

        /// <summary>A device as a row: ring / icon, name (and bar), level.</summary>
        public FrameworkElement Row(BtShown b, double h, bool names, bool narrow)
        {
            var r = new DockPanel { Height = h, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, narrow ? 6 : 0, 2) };
            double fs = Math.Clamp(h * 0.36, 12, 16);
            UIElement lead = o.Style == BtStyle.Ring
                ? WidgetArt.Ring(h - 6, b.Percent / 100.0, Level(b.Percent), Icon(b, (h - 6) * 0.38), Math.Max(3, (h - 6) / 11))
                : Icon(b, Math.Min(20, h * 0.5));
            if (lead is FrameworkElement lf) { lf.VerticalAlignment = VerticalAlignment.Center; lf.Margin = new Thickness(0, 0, 10, 0); if (o.Style != BtStyle.Ring) lf.Width = Math.Min(22, h * 0.55); }
            DockPanel.SetDock(lead, Dock.Left);
            r.Children.Add(lead);
            var pct = Pct(b.Percent, o.Style == BtStyle.Percentage ? fs + 2 : fs, o.Style == BtStyle.Percentage ? Level(b.Percent) : Theme.Text);
            pct.Margin = new Thickness(8, 0, 0, 0);
            pct.MinWidth = 40;
            pct.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(pct, Dock.Right);
            r.Children.Add(pct);
            if (o.Style == BtStyle.HorizontalBar)
            {
                var col = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                if (names && h >= 40)
                {
                    var name = T(b.Label, fs - 1, Theme.Text);
                    name.Margin = new Thickness(0, 0, 0, 4);
                    col.Children.Add(name);
                }
                var bar = BtArt.Bar(b.Percent / 100.0, Level(b.Percent), vertical: false);
                bar.Height = h >= 40 ? 9 : 7;
                col.Children.Add(bar);
                if (names && h < 40)
                {
                    // Compact rows: a short name to the left of the bar.
                    var name = T(b.Label, 12.5, Theme.SubText);
                    name.Width = 84; name.VerticalAlignment = VerticalAlignment.Center; name.Margin = new Thickness(0, 0, 8, 0);
                    DockPanel.SetDock(name, Dock.Left);
                    r.Children.Add(name);
                }
                r.Children.Add(col);
            }
            else
            {
                var name = T(names ? b.Label : "", fs, Theme.Text); // names off: the row is just ring / icon and level
                name.VerticalAlignment = VerticalAlignment.Center;
                r.Children.Add(name);
            }
            r.ToolTip = $"{b.Label}: {b.Percent}%";
            return r;
        }
    }

    public override void Tick(DateTime now)
    {
        if (!Arctolite.Services.StartupWork.Settled) return; // 3.18: the first scan waits until start-up has settled
        if (now - _lastScan > TimeSpan.FromSeconds(60)) Scan();
        else if (!ReferenceEquals(_builtWith, _last)) Refresh(); // another Bluetooth widget's scan finished
    }

    bool _scanQueued;

    /// <summary>3.18: the first scan (a Bluetooth device query) waits until Home's start-up work has settled.</summary>
    void ScanSoon()
    {
        if (Arctolite.Services.StartupWork.Settled) { Scan(); return; }
        if (_scanQueued) return;
        _scanQueued = true;
        Arctolite.Services.StartupWork.Add("Bluetooth widget", Arctolite.Core.Startup.StartupStage.Idle, () => { _scanQueued = false; Scan(); });
    }

    void Scan()
    {
        if (_scanning is { IsCompleted: false }) return;
        _lastScan = DateTime.Now;
        _scanning = Task.Run(BluetoothBatteries.ScanAsync).ContinueWith(t =>
        {
            if (t.Status != TaskStatus.RanToCompletion) return;
            var changed = _last is null || !_last.SequenceEqual(t.Result);
            _last = t.Result;
            if (changed) Dispatcher.BeginInvoke(Refresh);
        }, TaskScheduler.Default);
    }

    public override IEnumerable<(string glyph, string text, Action act)> Extras()
    {
        yield return (Glyph.Refresh, "Check now", () => { _lastScan = default; Scan(); });
        yield return (Glyph.Bluetooth, "Bluetooth settings", () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); } catch { } });
    }
}

// ───────────────────────────── Countdown ─────────────────────────────

/// <summary>Counts down to the days that matter ("Vacation — 12 days"). Large shows several; edit them from the widget's menu.</summary>
public sealed class CountdownWidget : WidgetView
{
    public CountdownWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    List<CountdownItem> Items => Item.Countdowns ?? new List<CountdownItem>();
    int _lastMinute = -1;

    static Brush Accent => Theme.AccentBrush; // the shared, live accent

    /// <summary>"12 days", "3 hours", "Today", "2 days ago".</summary>
    static (string big, string unit) Left(DateTime when, DateTime now)
    {
        var span = when - now;
        if (span.TotalSeconds <= 0)
        {
            if (when.Date == now.Date) return ("Today", "");
            int ago = (int)(now.Date - when.Date).TotalDays;
            return (ago.ToString(CultureInfo.CurrentCulture), ago == 1 ? "day ago" : "days ago");
        }
        int days = (int)(when.Date - now.Date).TotalDays;
        if (days >= 1 && when.TimeOfDay == TimeSpan.Zero || days >= 2) return (days.ToString(CultureInfo.CurrentCulture), days == 1 ? "day" : "days");
        if (span.TotalHours >= 1) { int h = (int)Math.Floor(span.TotalHours); return (h.ToString(CultureInfo.CurrentCulture), h == 1 ? "hour" : "hours"); }
        int mins = Math.Max(1, (int)Math.Ceiling(span.TotalMinutes));
        return (mins.ToString(CultureInfo.CurrentCulture), mins == 1 ? "minute" : "minutes");
    }

    IEnumerable<CountdownItem> Upcoming(DateTime now) => Items.OrderBy(c => c.When < now.Date ? 1 : 0).ThenBy(c => c.When < now.Date ? -c.When.Ticks : c.When.Ticks);

    protected override UIElement Build(WidgetSize size)
    {
        var now = DateTime.Now;
        _lastMinute = now.Minute;
        var list = Upcoming(now).ToList();
        if (list.Count == 0)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(T("COUNTDOWN", 11, Accent, FontWeights.Bold));
            var t = Ui.Text("Touch and hold to add a day to count down to.", 13, Theme.SubText, wrap: true);
            t.Margin = new Thickness(0, 6, 0, 10);
            sp.Children.Add(t);
            var add = new GlassButton(Glyph.Add, "Add", glyphSize: 14) { HorizontalAlignment = HorizontalAlignment.Left, MinHeight = 40 };
            add.Click += () => _ = Edit(null);
            sp.Children.Add(add);
            return sp;
        }
        AutomationProperties.SetName(this, "Countdown: " + string.Join(", ", list.Select(c => { var (b, u) = Left(c.When, now); return $"{c.Title} {b} {u}"; })));
        if (size == WidgetSize.Large)
        {
            var rows = new StackPanel();
            rows.Children.Add(T("COUNTDOWNS", 11, Accent, FontWeights.Bold));
            foreach (var c in list.Take(5))
            {
                var (big, unit) = Left(c.When, now);
                var r = new DockPanel { Margin = new Thickness(0, 10, 0, 0), Background = Brushes.Transparent };
                var num = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var n = T(big, 26, Theme.Text, FontWeights.SemiBold);
                n.FontFamily = Theme.DisplayFont;
                num.Children.Add(n);
                var u = T(" " + unit, 13, Theme.SubText);
                u.VerticalAlignment = VerticalAlignment.Bottom;
                u.Margin = new Thickness(0, 0, 0, 5);
                num.Children.Add(u);
                DockPanel.SetDock(num, Dock.Right);
                r.Children.Add(num);
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(T(c.Title.Length == 0 ? "Countdown" : c.Title, 16, Theme.Text, FontWeights.SemiBold));
                text.Children.Add(T(When(c.When), 12.5, Theme.SubText));
                r.Children.Add(text);
                rows.Children.Add(r);
            }
            return rows;
        }
        var first = list[0];
        var (b1, u1) = Left(first.When, now);
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(T((first.Title.Length == 0 ? "Countdown" : first.Title).ToUpper(CultureInfo.CurrentCulture), 11.5, Accent, FontWeights.Bold));
        var bigRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        var bn = T(b1, size == WidgetSize.Small ? 40 : 48, Theme.Text, FontWeights.SemiBold);
        bn.FontFamily = Theme.DisplayFont;
        bigRow.Children.Add(bn);
        var bu = T(" " + u1, 15, Theme.SubText);
        bu.VerticalAlignment = VerticalAlignment.Bottom;
        bu.Margin = new Thickness(0, 0, 0, 9);
        bigRow.Children.Add(bu);
        s.Children.Add(bigRow);
        s.Children.Add(T(When(first.When), 12.5, Theme.SubText));
        if (size == WidgetSize.Medium && list.Count > 1)
        {
            var next = list[1];
            var (b2, u2) = Left(next.When, now);
            var nt = T($"Then {next.Title}: {b2} {u2}", 12.5, Theme.SubText);
            nt.Margin = new Thickness(0, 6, 0, 0);
            s.Children.Add(nt);
        }
        return s;
    }

    static string When(DateTime d) => d.TimeOfDay == TimeSpan.Zero ? d.ToString("ddd d MMM yyyy", CultureInfo.CurrentCulture) : d.ToString("ddd d MMM yyyy, t", CultureInfo.CurrentCulture);

    public override void Tick(DateTime now)
    {
        if (now.Minute != _lastMinute) Refresh(); // the numbers change at most once a minute
    }

    public override IEnumerable<(string glyph, string text, Action act)> Extras()
    {
        yield return (Glyph.Add, "Add a countdown…", () => _ = Edit(null));
        foreach (var c in Items.Take(12).ToList())
        {
            var item = c;
            yield return (Glyph.Edit, $"Edit “{(c.Title.Length == 0 ? "Countdown" : c.Title)}”…", () => _ = Edit(item));
        }
    }

    /// <summary>A sheet for one countdown: its title, the date (typed, or quick picks) and an optional time.</summary>
    async Task Edit(CountdownItem? existing)
    {
        var result = await Env.Sheets.Show<(string title, DateTime when, bool delete)?>(done =>
        {
            var s = new StackPanel();
            s.Children.Add(SheetHost.Header(existing is null ? "New countdown" : "Edit countdown"));
            var title = new GlassTextBox("Title, e.g. Vacation", existing?.Title ?? "", 17) { Margin = new Thickness(0, 0, 0, 10) };
            s.Children.Add(title);
            var start = existing?.When ?? DateTime.Today.AddDays(14);
            var date = new GlassTextBox("Date", start.ToString("d", CultureInfo.CurrentCulture), 17) { Margin = new Thickness(0, 0, 0, 8) };
            s.Children.Add(date);
            var quick = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var (label, days) in new[] { ("In a week", 7), ("2 weeks", 14), ("A month", 30), ("100 days", 100), ("New Year", -1) })
            {
                var b = new GlassButton(null, label) { MinHeight = 40, Margin = new Thickness(0, 0, 6, 6) };
                b.Click += () => date.Text = (days < 0 ? new DateTime(DateTime.Today.Year + 1, 1, 1) : DateTime.Today.AddDays(days)).ToString("d", CultureInfo.CurrentCulture);
                quick.Children.Add(b);
            }
            s.Children.Add(quick);
            var time = new GlassTextBox("Time (optional), e.g. 18:30", existing is not null && existing.When.TimeOfDay != TimeSpan.Zero ? existing.When.ToString("t", CultureInfo.CurrentCulture) : "", 17) { Margin = new Thickness(0, 0, 0, 8) };
            s.Children.Add(time);
            var preview = Ui.Text("", 13.5, Theme.SubText, wrap: true);
            s.Children.Add(preview);
            DateTime? Parse()
            {
                if (!DateTime.TryParse(date.Text.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var d)) return null;
                d = d.Date;
                if (time.Text.Trim().Length > 0)
                {
                    if (!DateTime.TryParse(time.Text.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out var t)) return null;
                    d += t.TimeOfDay;
                }
                return d;
            }
            void Update() { var d = Parse(); preview.Text = d is { } v ? When(v) : "Type a date like " + DateTime.Today.AddDays(30).ToString("d", CultureInfo.CurrentCulture) + " (and a time if you like)."; preview.Foreground = d is null ? Theme.Danger : Theme.SubText; }
            date.Box.TextChanged += (_, _) => Update();
            time.Box.TextChanged += (_, _) => Update();
            Update();
            var buttons = new List<GlassButton>();
            if (existing is not null) { var del = new GlassButton(Glyph.Delete, "Delete", danger: true); del.Click += () => done((existing.Title, existing.When, true)); buttons.Add(del); }
            var cancel = new GlassButton(null, "Cancel");
            cancel.Click += () => done(null);
            buttons.Add(cancel);
            var save = new GlassButton(null, "Save", accent: true);
            save.Click += () => { if (Parse() is { } d) done((title.Text.Trim(), d, false)); else Update(); };
            buttons.Add(save);
            s.Children.Add(SheetHost.Buttons(buttons.ToArray()));
            title.Loaded += (_, _) => title.Box.Focus();
            return s;
        }, 520);
        if (result is not { } r) return;
        // Saving replaces the settings' lists, so the live item is looked up by id.
        var live = W.Items.FirstOrDefault(x => x.Id == Item.Id);
        if (live is null) return;
        live.Countdowns ??= new List<CountdownItem>();
        int at = existing is null ? -1 : live.Countdowns.FindIndex(c => c.Title == existing.Title && c.When == existing.When);
        if (r.delete) { if (at >= 0) live.Countdowns.RemoveAt(at); }
        else if (at >= 0) { live.Countdowns[at].Title = r.title; live.Countdowns[at].When = r.when; }
        else if (live.Countdowns.Count < 12) live.Countdowns.Add(new CountdownItem { Title = r.title, When = r.when });
        Env.Save();
        Item = live;
        Refresh();
    }
}

// ───────────────────────────── Rainmeter ─────────────────────────────

/// <summary>
/// A Rainmeter skin on Home: pick a skin's .ini (from Documents\Rainmeter\Skins or anywhere) and it's drawn here,
/// scaled to fit the widget, with its measures (time, CPU, memory, disks, network, uptime, calc, strings) updating live.
/// </summary>
public sealed class RainmeterWidget : WidgetView
{
    RainmeterView? _view;
    string? _loaded;

    public RainmeterWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    static string SkinsFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Rainmeter", "Skins");

    protected override UIElement Build(WidgetSize size)
    {
        var path = Item.SkinPath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            _view = null;
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var t = Ui.Text(string.IsNullOrEmpty(path) ? "Show a Rainmeter skin here" : "The skin file can't be found", 13.5, Theme.SubText, wrap: true);
            t.TextAlignment = TextAlignment.Center;
            sp.Children.Add(t);
            var pick = new GlassButton(Glyph.FolderOpen, "Choose skin…", glyphSize: 14) { Margin = new Thickness(0, 10, 0, 0), MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Center };
            pick.Click += Choose;
            sp.Children.Add(pick);
            return sp;
        }
        try
        {
            if (_view is null || _loaded != path)
            {
                var skin = RainmeterSkin.Load(path, builtIns: BuiltIns());
                _view = new RainmeterView(skin);
                _loaded = path;
            }
            else if (_view.Parent is Decorator d) d.Child = null;
            AutomationProperties.SetName(this, "Rainmeter skin " + System.IO.Path.GetFileNameWithoutExtension(path));
            return new Viewbox { Child = _view, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both };
        }
        catch (Exception ex)
        {
            Log.Warn("Rainmeter skin: " + ex.Message);
            return Ui.Text("This skin couldn't be read.", 13.5, Theme.SubText, wrap: true);
        }
    }

    /// <summary>Rainmeter's built-in variables that skins use for sizes and places.</summary>
    static Dictionary<string, string> BuiltIns()
    {
        var area = SystemParameters.WorkArea;
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SCREENAREAWIDTH"] = ((int)SystemParameters.PrimaryScreenWidth).ToString(CultureInfo.InvariantCulture),
            ["SCREENAREAHEIGHT"] = ((int)SystemParameters.PrimaryScreenHeight).ToString(CultureInfo.InvariantCulture),
            ["WORKAREAWIDTH"] = ((int)area.Width).ToString(CultureInfo.InvariantCulture),
            ["WORKAREAHEIGHT"] = ((int)area.Height).ToString(CultureInfo.InvariantCulture),
            ["WORKAREAX"] = ((int)area.X).ToString(CultureInfo.InvariantCulture),
            ["WORKAREAY"] = ((int)area.Y).ToString(CultureInfo.InvariantCulture),
            ["PROGRAMPATH"] = AppContext.BaseDirectory,
            ["SETTINGSPATH"] = Storage.DataDir + System.IO.Path.DirectorySeparatorChar,
            ["CRLF"] = "\n",
        };
    }

    void Choose()
    {
        var dlg = new Arctolite.UI.ArctolitePicker.OpenFileDialog
        {
            Title = "Choose a Rainmeter skin (.ini)",
            Filter = "Rainmeter skins|*.ini",
            InitialDirectory = Directory.Exists(SkinsFolder) ? SkinsFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            CheckFileExists = true,
        };
        if (dlg.ShowDialog(Env.Owner()) != true) return;
        var live = W.Items.FirstOrDefault(x => x.Id == Item.Id);
        if (live is null) return;
        live.SkinPath = dlg.FileName;
        Item = live;
        _view = null;
        Env.Save();
        Refresh();
    }

    public override IEnumerable<(string glyph, string text, Action act)> Extras()
    {
        yield return (Glyph.FolderOpen, Item.SkinPath is null ? "Choose a skin…" : "Choose another skin…", Choose);
        if (Item.SkinPath is { } p && File.Exists(p))
            yield return (Glyph.Refresh, "Reload the skin", () => { _view = null; Refresh(); });
        if (Directory.Exists(SkinsFolder))
            yield return (Glyph.Folder, "Open the Skins folder", () => { FileOps.Open(SkinsFolder, out _); });
    }

    public override void Removed() => _view = null;
}

// ───────────────────────────── Windows Widgets ─────────────────────────────

/// <summary>
/// Windows 11's own Widgets board can't be hosted inside another app (there's no public API for third-party hosts),
/// so this is a shortcut to it: tap to open the board (as Win+W does).
/// </summary>
public sealed class WindowsWidgetsWidget : WidgetView
{
    public WindowsWidgetsWidget(WidgetManager m, WidgetItem item) : base(m, item) { }

    protected override UIElement Build(WidgetSize size)
    {
        var b = new GlassButton("", size == WidgetSize.Small ? null : "Open Widgets", glyphSize: size == WidgetSize.Small ? 34 : 22)
        {
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
        };
        b.Click += Open;
        AutomationProperties.SetName(b, "Open the Windows Widgets board");
        if (size == WidgetSize.Small) return b;
        var sp = new DockPanel();
        var t = Ui.Text("Windows Widgets: news, weather, sports and more, on Windows' own board.", 12.5, Theme.SubText, wrap: true);
        DockPanel.SetDock(t, Dock.Bottom);
        sp.Children.Add(t);
        sp.Children.Add(b);
        return sp;
    }

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    void Open()
    {
        Env.HideLauncher?.Invoke();
        // Win+W: the documented way to open the board.
        Dispatcher.BeginInvoke(() =>
        {
            const byte LWin = 0x5B, W = 0x57;
            const uint Up = 0x0002;
            keybd_event(LWin, 0, 0, UIntPtr.Zero);
            keybd_event(W, 0, 0, UIntPtr.Zero);
            keybd_event(W, 0, Up, UIntPtr.Zero);
            keybd_event(LWin, 0, Up, UIntPtr.Zero);
        }, System.Windows.Threading.DispatcherPriority.Background);
    }
}
